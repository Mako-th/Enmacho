using System.Globalization;
using Microsoft.Data.Sqlite;
using TH09.Layer0;
using TH09.Record.Generated;

namespace TH09.Record;

/// <summary>Layer 0の生tickを<see cref="StateMachine"/>に流して記録を作り直す。ゲームは動かさない。</summary>
/// <remarks>Layer 0は取り直すと何時間もかかる。書き込みを<c>Mode=ReadOnly</c>と<c>PRAGMA query_only=1</c>の両方で防ぐ。</remarks>
public static class TickReplay
{
    /// <summary>1tickを記録に使ってよいことを表す<c>flags</c>のビット。playersとstatsのポインターが両方とも有効なことを示す。監視も同じ値を使う（<see cref="LiveTickSource.RequiredFlags"/>）。</summary>
    public const uint RequiredFlags = RecordLabels.RequiredFlags;

    /// <summary>Layer 0のレコードから復号する列。<see cref="Snapshot"/>を作るのに要るものだけを挙げる。</summary>
    /// <remarks>要る列がこの一覧にないか、古い<c>record_version</c>のレコードにその列がなければ例外になる。</remarks>
    public static readonly string[] NeededWords =
    [
        "flags", "replay_flag",
        "mode", "difficulty", "stage_index", "field_id", "battle_bgm_id",
        "p1_character", "p2_character", "p1_control", "p2_control", "p1_cpu_level", "p2_cpu_level",
        "round_frames", "completed_rounds", "rounds_required", "p1_wins", "p2_wins",
        "result_state", "result_winner", "pause_used",
        "p1_life_raw", "p2_life_raw", "p1_gauge", "p2_gauge", "p1_lives", "p2_lives",
        "p1_score_mirror", "p2_score_mirror", "p1_max_combo", "p2_max_combo",
        "p1_spell_points", "p2_spell_points",
        "p1_spell_attacks", "p2_spell_attacks", "p1_boss_attacks", "p2_boss_attacks",
        "p1_boss_reversals", "p2_boss_reversals",
        "clear_life_bonus", "clear_max_combo_bonus", "clear_spell_bonus", "clear_boss_bonus",
        "clear_reversal_bonus", "clear_lives_bonus", "clear_total",
        "p1_combo_gauge_cur", "p2_combo_gauge_cur",
        "p1_cpu_dodge_mode", "p2_cpu_dodge_mode",
        "p1_cpu_quick_timer_cur", "p2_cpu_quick_timer_cur",
        "p1_cpu_stand_timer_cur", "p2_cpu_stand_timer_cur",
    ];

    /// <summary>1マッチを流した結果の件数。</summary>
    /// <param name="SessionId">書き込み先の<c>session_id</c>。</param>
    /// <param name="SourceSessionId">読み出したLayer 0の<c>session_id</c>。</param>
    /// <param name="TotalTicks">読んだtickの数。</param>
    /// <param name="KeptTicks"><c>flags</c>が有効で<see cref="StateMachine"/>に渡したtickの数。</param>
    /// <param name="RecordVersions">読んだレコードの<c>record_version</c>（昇順）。</param>
    public sealed record Result(long SessionId, long SourceSessionId, int Segments,
                                long TotalTicks, long KeptTicks, long Events,
                                IReadOnlyList<int> RecordVersions);

    /// <summary>Layer 0を読み取り専用で開く。古い形式なら<see cref="Layer0OldFormatException"/>を投げる。</summary>
    public static SqliteConnection OpenLayer0(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Layer 0のDBがありません: " + path, path);
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false, // Disposeでファイルまで閉じる（-walを残さない）
            // Layer0Schemaの値はinternalで使えないので同じ値の定数を使う
            DefaultTimeout = RecordDb.BusyTimeoutMs / 1000,
        }.ToString();
        var conn = new SqliteConnection(cs);
        try
        {
            conn.Open();
            using var pragma = conn.CreateCommand();
            pragma.CommandText = "PRAGMA query_only=1";
            pragma.ExecuteNonQuery();
            Layer0Format.RequireCurrent(conn);
            return conn;
        }
        catch
        {
            conn.Dispose();
            throw;
        }
    }

    /// <summary>Layer 0にある<c>session_id</c>（昇順）。</summary>
    public static List<long> Sessions(SqliteConnection layer0)
    {
        var ids = new List<long>();
        using var cmd = layer0.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT session_id FROM session_ticks ORDER BY session_id";
        using var r = cmd.ExecuteReader();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    /// <summary>流したtickの秒数を時刻の文字列にする。</summary>
    /// <remarks>レコードに実際の時刻は入っていないので1970-01-01の0時からの経過時間で表す。同じ入力から必ず同じ出力を作るため。24時間を超えても日付は変わらず時の欄が24以上になる。</remarks>
    public static string EpochWall(long sec) =>
        string.Format(CultureInfo.InvariantCulture, "1970-01-01T{0:00}:{1:00}:{2:00}.000+00:00",
                      sec / 3600, sec / 60 % 60, sec % 60);

    /// <summary>1マッチ分の生tickを<see cref="StateMachine"/>に流して<paramref name="sessionId"/>の記録として書く。</summary>
    /// <param name="conn">書き込み先。まとめて確定したいときは呼び出し側がトランザクションを張る。</param>
    /// <param name="layer0"><see cref="OpenLayer0"/>で開いた接続。</param>
    /// <param name="sourceSessionId">読み出すLayer 0の<c>session_id</c>。</param>
    /// <param name="closeStatus">開いたままの面とラウンドに書く<c>status</c>。<c>sessions.status</c>とは別で、最後まで記録できたマッチでも<c>aborted</c>を渡す。</param>
    /// <param name="log">書いたイベントを人が読む1行にして出す先。<c>null</c>なら出さない。</param>
    public static Result ReplayInto(SqliteConnection conn, long sessionId,
                                    SqliteConnection layer0, long sourceSessionId,
                                    string closeStatus = "aborted", Action<string>? log = null)
    {
        var sm = new StateMachine(conn, sessionId, log);
        var only = new HashSet<string>(NeededWords, StringComparer.Ordinal);
        long total = 0, kept = 0;
        Snapshot? last = null;
        var wall = "";
        var versions = new SortedSet<int>();

        var segments = SegmentReader.SegmentsOf(layer0, sourceSessionId);
        foreach (var seg in segments)
        {
            versions.Add(seg.RecordVersion);
            // 0tickのセグメントには復号するデータがない
            if (seg.TickCount == 0) continue;
            var cols = seg.Decode(only);

            // 列は先に1回だけ取り出す。tickごとに名前で探すと遅い
            var w = new Words(cols);
            for (var i = 0; i < seg.TickCount; i++)
            {
                total++;
                if ((w.Flags[i] & RequiredFlags) != RequiredFlags) continue;
                if (kept % 60 == 0) wall = EpochWall(kept / 60);
                var snap = w.Make(i, kept, wall);
                kept++;
                last = snap;
                sm.Process(snap);
            }
        }
        sm.Close(last, closeStatus, wallFallback: EpochWall(0));
        return new Result(sessionId, sourceSessionId, segments.Count, total, kept,
                          sm.EventCount, [.. versions]);
    }

    /// <summary>復号した列を名前で探してフィールドに入れておく。</summary>
    /// <remarks>列がなければ例外になる。0とみなして続けると古いレコードから誤った記録ができてしまう。</remarks>
    private sealed class Words
    {
        private readonly uint[] _mode, _difficulty, _stageIndex, _fieldId, _battleBgmId;
        private readonly uint[] _p1Character, _p2Character, _p1Control, _p2Control, _p1CpuLevel, _p2CpuLevel;
        private readonly uint[] _roundFrames, _completedRounds, _roundsRequired, _p1Wins, _p2Wins;
        private readonly uint[] _resultState, _resultWinner, _pauseUsed;
        private readonly uint[] _p1LifeRaw, _p2LifeRaw, _p1Gauge, _p2Gauge, _p1Lives, _p2Lives;
        private readonly uint[] _p1ScoreMirror, _p2ScoreMirror, _p1MaxCombo, _p2MaxCombo;
        private readonly uint[] _p1SpellPoints, _p2SpellPoints;
        private readonly uint[] _p1SpellAttacks, _p2SpellAttacks, _p1BossAttacks, _p2BossAttacks;
        private readonly uint[] _p1BossReversals, _p2BossReversals;
        private readonly uint[] _clearLife, _clearMaxCombo, _clearSpell, _clearBoss, _clearReversal;
        private readonly uint[] _clearLives, _clearTotal;
        private readonly uint[] _p1ComboGauge, _p2ComboGauge;
        private readonly uint[] _p1Dodge, _p2Dodge, _p1Quick, _p2Quick, _p1Stand, _p2Stand;
        private readonly uint[] _replayFlag;

        public uint[] Flags { get; }

        public Words(TickColumns c)
        {
            Flags = c["flags"]; _replayFlag = c["replay_flag"];
            _mode = c["mode"]; _difficulty = c["difficulty"]; _stageIndex = c["stage_index"];
            _fieldId = c["field_id"]; _battleBgmId = c["battle_bgm_id"];
            _p1Character = c["p1_character"]; _p2Character = c["p2_character"];
            _p1Control = c["p1_control"]; _p2Control = c["p2_control"];
            _p1CpuLevel = c["p1_cpu_level"]; _p2CpuLevel = c["p2_cpu_level"];
            _roundFrames = c["round_frames"]; _completedRounds = c["completed_rounds"];
            _roundsRequired = c["rounds_required"]; _p1Wins = c["p1_wins"]; _p2Wins = c["p2_wins"];
            _resultState = c["result_state"]; _resultWinner = c["result_winner"]; _pauseUsed = c["pause_used"];
            _p1LifeRaw = c["p1_life_raw"]; _p2LifeRaw = c["p2_life_raw"];
            _p1Gauge = c["p1_gauge"]; _p2Gauge = c["p2_gauge"];
            _p1Lives = c["p1_lives"]; _p2Lives = c["p2_lives"];
            _p1ScoreMirror = c["p1_score_mirror"]; _p2ScoreMirror = c["p2_score_mirror"];
            _p1MaxCombo = c["p1_max_combo"]; _p2MaxCombo = c["p2_max_combo"];
            _p1SpellPoints = c["p1_spell_points"]; _p2SpellPoints = c["p2_spell_points"];
            _p1SpellAttacks = c["p1_spell_attacks"]; _p2SpellAttacks = c["p2_spell_attacks"];
            _p1BossAttacks = c["p1_boss_attacks"]; _p2BossAttacks = c["p2_boss_attacks"];
            _p1BossReversals = c["p1_boss_reversals"]; _p2BossReversals = c["p2_boss_reversals"];
            _clearLife = c["clear_life_bonus"]; _clearMaxCombo = c["clear_max_combo_bonus"];
            _clearSpell = c["clear_spell_bonus"]; _clearBoss = c["clear_boss_bonus"];
            _clearReversal = c["clear_reversal_bonus"]; _clearLives = c["clear_lives_bonus"];
            _clearTotal = c["clear_total"];
            _p1ComboGauge = c["p1_combo_gauge_cur"]; _p2ComboGauge = c["p2_combo_gauge_cur"];
            _p1Dodge = c["p1_cpu_dodge_mode"]; _p2Dodge = c["p2_cpu_dodge_mode"];
            _p1Quick = c["p1_cpu_quick_timer_cur"]; _p2Quick = c["p2_cpu_quick_timer_cur"];
            _p1Stand = c["p1_cpu_stand_timer_cur"]; _p2Stand = c["p2_cpu_stand_timer_cur"];
        }

        private static long U(uint v) => v;

        /// <summary>負の値も入る列を符号付きの整数として読む。</summary>
        private static int S(uint v) => unchecked((int)v);

        /// <summary>floatのビット列を数に直す。</summary>
        private static double F(uint v) => BitConverter.UInt32BitsToSingle(v);

        /// <summary>ゲームのメモリのスコアを画面に出るスコアに直す。</summary>
        private static long X10(uint v) => (long)v * 10;

        /// <summary>1tick分の<see cref="Snapshot"/>を作る。</summary>
        /// <param name="kept">使うtickの通し番号（0始まり）。60で割って経過秒数にする。</param>
        /// <param name="wall">時刻の文字列。60tickごとに作り直したものを受け取る。</param>
        public Snapshot Make(int i, long kept, string wall)
        {
            // ReplayManagerが有効で[+0x114]（replay_flag）が1ならリプレイの再生。
            // adonisのネット対戦だったかはレコードに入っていないのでLive Playになる
            var replayActive = (Flags[i] & RecordLabels.FlagReplayMgrValid) != 0 && _replayFlag[i] == 1;
            return new Snapshot
            {
                WallTime = wall,
                Monotonic = kept / 60.0,
                Mode = U(_mode[i]),
                Difficulty = U(_difficulty[i]),
                StageIndex = U(_stageIndex[i]),
                FieldId = U(_fieldId[i]),
                BattleBgmId = U(_battleBgmId[i]),
                P1Character = U(_p1Character[i]),
                P2Character = U(_p2Character[i]),
                P1Control = U(_p1Control[i]),
                P2Control = U(_p2Control[i]),
                P1CpuLevel = U(_p1CpuLevel[i]),
                P2CpuLevel = U(_p2CpuLevel[i]),
                RoundFrames = U(_roundFrames[i]),
                CompletedRounds = U(_completedRounds[i]),
                RoundsRequired = U(_roundsRequired[i]),
                P1Wins = U(_p1Wins[i]),
                P2Wins = U(_p2Wins[i]),
                ResultState = U(_resultState[i]),
                ResultWinner = U(_resultWinner[i]),
                PauseUsed = U(_pauseUsed[i]),
                P1LifeRaw = U(_p1LifeRaw[i]),
                P2LifeRaw = U(_p2LifeRaw[i]),
                P1Gauge = F(_p1Gauge[i]),
                P2Gauge = F(_p2Gauge[i]),
                P1Lives = F(_p1Lives[i]),
                P2Lives = F(_p2Lives[i]),
                // 実際のスコアは+0x08（mirror）。+0x04（raw）は画面に出す値で、数tick遅れて追い付く
                P1Score = X10(_p1ScoreMirror[i]),
                P2Score = X10(_p2ScoreMirror[i]),
                P1MaxCombo = U(_p1MaxCombo[i]),
                P2MaxCombo = U(_p2MaxCombo[i]),
                P1SpellPoints = U(_p1SpellPoints[i]),
                P2SpellPoints = U(_p2SpellPoints[i]),
                P1SpellAttacks = U(_p1SpellAttacks[i]),
                P2SpellAttacks = U(_p2SpellAttacks[i]),
                P1BossAttacks = U(_p1BossAttacks[i]),
                P2BossAttacks = U(_p2BossAttacks[i]),
                P1BossReversals = U(_p1BossReversals[i]),
                P2BossReversals = U(_p2BossReversals[i]),
                ClearLifeBonus = U(_clearLife[i]),
                ClearMaxComboBonus = U(_clearMaxCombo[i]),
                ClearSpellBonus = U(_clearSpell[i]),
                ClearBossBonus = U(_clearBoss[i]),
                ClearReversalBonus = U(_clearReversal[i]),
                ClearLivesBonus = U(_clearLives[i]),
                ClearTotal = U(_clearTotal[i]),
                P1ComboGaugeCur = S(_p1ComboGauge[i]),
                P2ComboGaugeCur = S(_p2ComboGauge[i]),
                P1CpuDodgeMode = S(_p1Dodge[i]),
                P2CpuDodgeMode = S(_p2Dodge[i]),
                P1CpuQuickDisableTimerCur = S(_p1Quick[i]),
                P2CpuQuickDisableTimerCur = S(_p2Quick[i]),
                P1CpuStandstillTimerCur = S(_p1Stand[i]),
                P2CpuStandstillTimerCur = S(_p2Stand[i]),
                ExecutionType = replayActive ? RecordLabels.ExecReplay : RecordLabels.ExecLive,
            };
        }
    }
}
