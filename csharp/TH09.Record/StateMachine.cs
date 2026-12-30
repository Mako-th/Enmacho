using Microsoft.Data.Sqlite;
using TH09.Record.Generated;

namespace TH09.Record;

/// <summary>2つのtickが同じ1回のプレイのものかを判定する。監視が、読み取れない時間の後に別のプレイへ変わっていないかを見るのに使う。</summary>
/// <remarks>
/// 比べるのはモード・難易度・1Pのキャラだけ。次の値は同じプレイの中でも変わるので見ない。
/// 2Pのキャラ: Storyは面ごとに相手が変わる。読み込みが間に合わず0が入ることもある
/// 面とスコア: コンティニューするとスコアが戻る。コンティニューの前後は1回のプレイとして記録する
/// <see cref="NewGameRule.IsNewGame"/>では代用できない。Storyは面が変わるたびに<c>completed_rounds</c>と勝ち数が0に戻って<c>round_frames</c>も小さくなり、面の始まりがどれも新しいプレイに見えるため。
/// 再戦とExtraのやり直しではこの3つが変わらない。<see cref="RestartRule"/>で判定する。
/// </remarks>
public static class SamePlayRule
{
    /// <summary>別のプレイに変わっていればその理由、続きなら<c>null</c>。<paramref name="prev"/>がなければ比べられないので<c>null</c>。</summary>
    public static string? Broken(Snapshot? prev, Snapshot now)
    {
        ArgumentNullException.ThrowIfNull(now);
        if (prev is null) return null;
        if (now.Mode != prev.Mode)
            return "mode " + Num(prev.Mode) + " → " + Num(now.Mode);
        if (now.Difficulty != prev.Difficulty)
            return "難易度" + Num(prev.Difficulty) + " → " + Num(now.Difficulty);
        if (now.P1Character != prev.P1Character)
            return "1Pキャラ" + Num(prev.P1Character) + " → " + Num(now.P1Character);
        return null;
    }

    private static string Num(long value) =>
        value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>タイトルやメニューに戻らずに次のプレイが始まったかを判定する。Matchの再戦とExtraのやり直しが当たる。監視だけが使う。</summary>
/// <remarks>どちらも次のtickで<c>completed_rounds</c>と勝ち数が0に戻って<c>round_frames</c>が小さくなる。Storyはコンティニューの前後を1回のプレイとして記録するので対象にしない。</remarks>
public static class RestartRule
{
    /// <summary><paramref name="now"/>が次のプレイの始まりならその理由、違えば<c>null</c>。</summary>
    public static string? Restarted(Snapshot? prev, Snapshot now)
    {
        ArgumentNullException.ThrowIfNull(now);
        if (prev is null || now.Mode != prev.Mode) return null;
        if (now.CompletedRounds != 0 || now.CompletedRounds >= prev.CompletedRounds
            || now.RoundFrames >= prev.RoundFrames) return null;
        if (now.Mode == 2) return "再戦";
        // Extraは次の面に進んだときもcompleted_roundsが0に戻る。負けた直後で面が進んでいないときだけやり直しとみなす
        return now.Mode == 1 && prev.P2Wins > 0 && prev.P1Wins == 0 && now.StageIndex <= prev.StageIndex
            ? "Extraのやり直し" : null;
    }
}

/// <summary>tickを順に受け取り、前のtickとの違いからラウンドやイベントを本体DBに記録する。</summary>
/// <remarks>
/// <see cref="Process"/>を1tickずつ呼び、最後に<see cref="Close"/>を呼ぶ。tickは共有メモリから読んだものでもLayer 0から読んだものでもよい。
/// 書く表は<c>stages</c> / <c>rounds</c> / <c>events</c> / <c>clear_bonuses</c> / <c>session_metadata</c>。どれも<c>sessions</c>を外部キーで参照する。<c>sessions</c>の行は呼び出し側が書く。
/// トランザクションは張らない。まとめて確定したいときは呼び出し側が張る。
/// </remarks>
public sealed class StateMachine
{
    private readonly SqliteConnection _c;
    private readonly long _sid;
    private readonly Action<string>? _log;

    private Snapshot? _prev;
    private long _lastGoodFrames;
    private long? _stageId;
    private long? _roundId;
    // 結果画面の内容。次の面に進むかマッチが終わったときに面の完了として書く
    private Payload? _pendingResult;
    private readonly List<PendingHit> _pendingHits = [];

    /// <summary>最後に処理したtick。マッチを閉じるときに<see cref="Close"/>へ渡す。</summary>
    public Snapshot? Prev => _prev;

    /// <summary>書いたイベントの数。</summary>
    public long EventCount { get; private set; }

    /// <summary>書けなかった行があったときの警告の出力先。<c>null</c>なら出さない。</summary>
    public Action<string>? Warn { get; init; }

    /// <summary>結果画面（<c>result_state</c>が2）になった面の数。Matchは1（結果画面が出ないまま終われば0）、Story / Extraは結果画面まで着いた面の数。Storyで負けた結果画面の面も数える。</summary>
    /// <remarks>
    /// <see cref="CaptureHealth.Problem"/>が面の数と比べて、短くても最後まで記録できたマッチをエラーにしないために使う。
    /// コンティニューすると同じ面で結果画面がもう1回出るので、回数ではなく面の番号を数える。
    /// </remarks>
    public int ResultsReached => _resultStages.Count;

    private readonly HashSet<long> _resultStages = [];

    /// <param name="log">書いたイベントを人が読む1行にして出す先。<c>null</c>なら出さない。</param>
    public StateMachine(SqliteConnection conn, long sessionId, Action<string>? log = null)
    {
        _c = conn;
        _sid = sessionId;
        _log = log;
    }


    /// <summary>ゲージが増えるのを待っている被弾。</summary>
    /// <remarks>被弾した側のゲージは被弾から61tick後に増える（ライフが0になった被弾は71tick後）。増える前と後のゲージも記録するので<c>HIT</c>のイベントは待ってから書く。</remarks>
    private sealed class PendingHit
    {
        public required int Side { get; init; }
        public required long RoundFrames { get; init; }
        public required long StageIndex { get; init; }
        public required long CompletedRounds { get; init; }
        public required long LifeRawFrom { get; init; }
        public long LifeRawTo { get; set; }
        public required long GaugeAtHitRaw { get; init; }
        public long? GaugeBeforeBonusRaw { get; set; }
        public long? GaugeAfterBonusRaw { get; set; }
        public required int GaugeBonusFrames { get; init; }
        public bool KuraiC2 { get; set; }
        public required int OppCpuDodgeMode { get; init; }
        public required int OppCpuQuickDisableTimer { get; init; }
        public required int OppCpuStandstillTimer { get; init; }
        public required List<string> DetectedBy { get; init; }

        /// <summary>被弾してからのtick数。</summary>
        public int Age { get; set; }
        /// <summary>増えた後のゲージを読む<see cref="Age"/>。</summary>
        public required int AfterAt { get; init; }
        /// <summary>増える直前のゲージを読む<see cref="Age"/>。</summary>
        public required int BeforeAt { get; init; }
        /// <summary>被弾したtickでのカードアタックとボスアタックの回数の合計。ゲージが増える前にこの数より増えたら喰らいC2とみなす。</summary>
        public required long Attacks0 { get; init; }

        /// <summary><c>HIT</c>のpayloadを作る。鍵の順がそのままJSONに出るので変えない。</summary>
        /// <param name="status"><c>complete</c> = 増えた後のゲージまで読めた。ほかの値は途中で打ち切った理由。</param>
        public Payload ToPayload(string status)
        {
            var p = new Payload()
                .Add("side", (long)Side)
                .Add("round_frames", RoundFrames)
                .Add("stage_index", StageIndex)
                .Add("completed_rounds", CompletedRounds)
                .Add("life_raw_from", LifeRawFrom)
                .Add("life_raw_to", LifeRawTo)
                .Add("gauge_at_hit_raw", GaugeAtHitRaw)
                .Add("gauge_before_bonus_raw", GaugeBeforeBonusRaw)
                .Add("gauge_after_bonus_raw", GaugeAfterBonusRaw)
                .Add("gauge_bonus_frames", (long)GaugeBonusFrames)
                .Add("kurai_c2", KuraiC2)
                .Add("opp_cpu_dodge_mode", (long)OppCpuDodgeMode)
                .Add("opp_cpu_quick_disable_timer", (long)OppCpuQuickDisableTimer)
                .Add("opp_cpu_standstill_timer", (long)OppCpuStandstillTimer)
                .AddStrings("detected_by", DetectedBy)
                // 被弾の原因の候補を入れる欄。今は常に空
                .AddEmptyArray("candidates");
            p.Add("gauge_sample_status", status);
            return p;
        }
    }


    /// <summary>SQLを1文実行する。<paramref name="args"/>は順に<c>$0</c>、<c>$1</c>…へ入る。</summary>
    private int Exec(string sql, params object?[] args)
    {
        using var cmd = _c.CreateCommand();
        cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++)
            cmd.Parameters.AddWithValue("$" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                                        args[i] ?? DBNull.Value);
        return cmd.ExecuteNonQuery();
    }

    private long LastRowId()
    {
        using var cmd = _c.CreateCommand();
        cmd.CommandText = "SELECT last_insert_rowid()";
        return Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>イベントを1件書く。</summary>
    /// <param name="gameFrame">イベントが起きた<c>round_frames</c>。<c>HIT</c>のように後から書くイベントで渡す。<c>null</c>なら<paramref name="s"/>の値。</param>
    private void Emit(string eventType, Snapshot s, Payload payload, long? gameFrame = null)
    {
        var text = payload.ToJson();
        var frame = gameFrame ?? s.RoundFrames;
        Exec("INSERT INTO events(session_id,wall_time,event_type,game_frame,side,payload_json)"
             + " VALUES($0,$1,$2,$3,$4,$5)",
             _sid, s.WallTime, eventType, frame, payload.Side, text);
        EventCount++;
        // ログには時刻の部分だけを出す。想定より短い文字列ならそのまま出す
        if (_log is not null)
        {
            var stamp = s.WallTime.Length >= 23 ? s.WallTime[11..23] : s.WallTime;
            _log($"[{stamp}] {eventType}: {text}");
        }
    }

    /// <summary>クリアボーナスを1行書いてそのidを返す。</summary>
    private long SaveClearBonus(Snapshot s, long? winnerSide, long scoreBefore, long scoreAfter)
    {
        // 勝者が分からなければ1Pの勝ちとして書く
        var side = winnerSide is 1 or 2 ? winnerSide!.Value : 1;
        var lifeRaw = side == 1 ? s.P1LifeRaw : s.P2LifeRaw;
        var maxCombo = side == 1 ? s.P1MaxCombo : s.P2MaxCombo;
        var spell = side == 1 ? s.P1SpellAttacks : s.P2SpellAttacks;
        var boss = side == 1 ? s.P1BossAttacks : s.P2BossAttacks;
        var reversal = side == 1 ? s.P1BossReversals : s.P2BossReversals;
        var lives = side == 1 ? s.P1Lives : s.P2Lives;
        Exec("INSERT INTO clear_bonuses("
             + "session_id,wall_time,mode,stage_index,winner_side,life_raw,maximum_combo,"
             + "spell_attack_count,boss_attack_count,boss_reversal_count,remaining_players,"
             + "life_bonus,maximum_combo_bonus,spell_attack_bonus,boss_attack_bonus,"
             + "boss_reversal_bonus,remaining_players_bonus,total_bonus,score_before_bonus,score_after_bonus)"
             + " VALUES($0,$1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17,$18,$19)",
             _sid, s.WallTime, (long)s.Mode, (long)s.StageIndex, side, lifeRaw, maxCombo,
             spell, boss, reversal, lives,
             s.ClearLifeBonus, s.ClearMaxComboBonus, s.ClearSpellBonus, s.ClearBossBonus,
             s.ClearReversalBonus, s.ClearLivesBonus, s.ClearTotal, scoreBefore, scoreAfter);
        return LastRowId();
    }


    /// <summary>前のラウンドが<c>running</c>のまま残っていれば閉じる。</summary>
    /// <remarks>決着を記録しないうちに次のラウンドが始まった場合に備える。tickの取りこぼしのほかに中断や想定外の遷移でも起きる。決着したラウンドは<see cref="FinishRound"/>が<c>completed</c>にしているので変わらない。</remarks>
    private bool CloseStaleRound(Snapshot s, string status = "aborted", string reason = "")
    {
        if (_roundId is null) return false;
        var re = _prev ?? s;
        var frames = re.RoundFrames > 0 ? re.RoundFrames : _lastGoodFrames;
        var n = Exec(
            "UPDATE rounds SET ended_at=COALESCE(ended_at,$0),status=$1,"
            + "duration_frames=COALESCE(duration_frames,$2),"
            + "score_1_at_end=COALESCE(score_1_at_end,$3),score_2_at_end=COALESCE(score_2_at_end,$4),"
            + "life_1_raw_at_end=COALESCE(life_1_raw_at_end,$5),life_2_raw_at_end=COALESCE(life_2_raw_at_end,$6),"
            + "lives_1_at_end=COALESCE(lives_1_at_end,$7),pause_used=$8"
            + " WHERE round_record_id=$9 AND status='running'",
            s.WallTime, status, frames, re.P1Score, re.P2Score, re.P1LifeRaw, re.P2LifeRaw,
            re.P1Lives, re.PauseUsed != 0 ? 1L : 0L, _roundId);
        if (n == 0) return false;
        Emit("ROUND_ABANDONED", s, new Payload()
            .Add("round_record_id", _roundId)
            .Add("status", status)
            .Add("reason", reason)
            .Add("duration_frames", frames)
            .Add("duration", MonitorRules.FmtFrames(frames)));
        return true;
    }

    /// <summary>前の面が<c>running</c>のまま残っていれば閉じる。必要な理由は<see cref="CloseStaleRound"/>と同じ。</summary>
    private bool CloseStaleStage(Snapshot s, string status = "aborted", string reason = "")
    {
        if (_stageId is null) return false;
        var re = _prev ?? s;
        var n = Exec(
            "UPDATE stages SET ended_at=COALESCE(ended_at,$0),status=$1,"
            + "score_at_end=COALESCE(score_at_end,$2),lives_at_end=COALESCE(lives_at_end,$3)"
            + " WHERE stage_record_id=$4 AND status='running'",
            s.WallTime, status, re.P1Score, re.P1Lives, _stageId);
        if (n == 0) return false;
        Emit("STAGE_ABANDONED", s, new Payload()
            .Add("stage_record_id", _stageId)
            .Add("status", status)
            .Add("reason", reason)
            .Add("stage", re.Mode is 0 or 1 ? re.StageIndex + 1 : null));
        return true;
    }

    private void OpenStage(Snapshot s)
    {
        FlushPendingHits(s, "stage_changed");
        CloseStaleRound(s, reason: "次のステージが始まりました");
        CloseStaleStage(s, reason: "次のステージが始まりました");
        long? stageNumber = s.Mode is 0 or 1 ? s.StageIndex + 1 : null;
        Exec("INSERT INTO stages(session_id,stage_number,started_at,status,"
             + "opponent_character,field_id,battle_bgm_id,score_at_start,lives_at_start)"
             + " VALUES($0,$1,$2,$3,$4,$5,$6,$7,$8)",
             _sid, stageNumber, s.WallTime, "running", (long)s.P2Character, (long)s.FieldId,
             MonitorRules.ValidBgmId(s.BattleBgmId) ? s.BattleBgmId : null, s.P1Score, s.P1Lives);
        _stageId = LastRowId();
    }

    private void OpenRound(Snapshot s, long roundNumber)
    {
        FlushPendingHits(s, "round_started");
        CloseStaleRound(s, reason: "次のラウンドが始まりました");
        // 前のラウンドの時間を残さない。残すとtickが進まずに終わったラウンドに前のラウンドの時間が入る
        if (s.RoundFrames == 0) _lastGoodFrames = 0;
        Exec("INSERT INTO rounds(session_id,stage_record_id,round_number,started_at,status,"
             + "score_1_at_start,score_2_at_start,life_1_raw_at_start,life_2_raw_at_start,lives_1_at_start)"
             + " VALUES($0,$1,$2,$3,$4,$5,$6,$7,$8,$9)",
             _sid, _stageId, roundNumber, s.WallTime, "running", s.P1Score, s.P2Score,
             s.P1LifeRaw, s.P2LifeRaw, s.P1Lives);
        _roundId = LastRowId();
    }

    private void FinishRound(Snapshot s, long? winner)
    {
        if (_roundId is null) return;
        // 決着済みの行は書き換えない。次のラウンドの行を作れなかったときに前のラウンドの結果を上書きしないため
        var n = Exec("UPDATE rounds SET ended_at=$0,status='completed',duration_frames=$1,winner_side=$2,"
             + "score_1_at_end=$3,score_2_at_end=$4,life_1_raw_at_end=$5,life_2_raw_at_end=$6,"
             + "lives_1_at_end=$7,pause_used=$8 WHERE round_record_id=$9 AND status='running'",
             s.WallTime, _lastGoodFrames, winner, s.P1Score, s.P2Score, s.P1LifeRaw, s.P2LifeRaw,
             s.P1Lives, s.PauseUsed != 0 ? 1L : 0L, _roundId);
        if (n == 0)
            Warn?.Invoke("警告: 決着済みのラウンドの行は上書きしません（round_record_id="
                         + _roundId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "）。");
    }

    /// <summary>マッチの終わりに、開いたままの面とラウンドを閉じる。</summary>
    /// <param name="s">最後に処理したtick。<c>null</c> = 1tickも処理していない。</param>
    /// <param name="status">開いたままの面とラウンドに書く<c>status</c>。</param>
    /// <param name="wallFallback"><paramref name="s"/>が<c>null</c>のときに終了時刻として書く文字列。このクラスはPCの時計を読まない。</param>
    public void Close(Snapshot? s, string status = "aborted", string wallFallback = "")
    {
        FlushPendingHits(s, "session_closed");
        var wall = s?.WallTime ?? wallFallback;
        if (_pendingResult is not null && _stageId is not null)
        {
            // 面の完了は次の面が始まったときに書く。最後の面には次がないのでマッチを閉じるときに書く。
            // 書かないとStoryの最後の面だけscore_at_endが空のまま残る
            var pr = _pendingResult;
            Exec("UPDATE stages SET ended_at=COALESCE(ended_at,$0),status='completed',"
                 + "score_at_end=COALESCE(score_at_end,$1),lives_at_end=COALESCE(lives_at_end,$2),"
                 + "winner_side=COALESCE(winner_side,$3),clear_bonus_id=COALESCE(clear_bonus_id,$4)"
                 + " WHERE stage_record_id=$5",
                 wall, _pendingExpectedAfter, _pendingLives1, _pendingWinnerSide, _pendingClearBonusId, _stageId);
            if (s is not null)
            {
                var settled = pr.Clone();
                settled.Set("settled_by", "session_close");
                Emit("STAGE_COMPLETED", s, settled);
            }
            _pendingResult = null;
        }
        if (_roundId is not null)
        {
            if (s is null)
            {
                Exec("UPDATE rounds SET ended_at=COALESCE(ended_at,$0),"
                     + "status=CASE WHEN status='running' THEN $1 ELSE status END"
                     + " WHERE round_record_id=$2", wall, status, _roundId);
            }
            else
            {
                Exec("UPDATE rounds SET ended_at=COALESCE(ended_at,$0),"
                     + "status=CASE WHEN status='running' THEN $1 ELSE status END,"
                     + "duration_frames=COALESCE(duration_frames,$2),"
                     + "score_1_at_end=COALESCE(score_1_at_end,$3),score_2_at_end=COALESCE(score_2_at_end,$4),"
                     + "life_1_raw_at_end=COALESCE(life_1_raw_at_end,$5),life_2_raw_at_end=COALESCE(life_2_raw_at_end,$6),"
                     + "lives_1_at_end=COALESCE(lives_1_at_end,$7),"
                     + "pause_used=CASE WHEN status='running' THEN $8 ELSE pause_used END"
                     + " WHERE round_record_id=$9",
                     wall, status, s.RoundFrames > 0 ? s.RoundFrames : _lastGoodFrames, s.P1Score, s.P2Score, s.P1LifeRaw, s.P2LifeRaw,
                     s.P1Lives, s.PauseUsed != 0 ? 1L : 0L, _roundId);
            }
        }
        if (_stageId is not null)
        {
            Exec("UPDATE stages SET ended_at=COALESCE(ended_at,$0),"
                 + "status=CASE WHEN status='running' THEN $1 ELSE status END,"
                 + "score_at_end=COALESCE(score_at_end,$2),lives_at_end=COALESCE(lives_at_end,$3)"
                 + " WHERE stage_record_id=$4",
                 wall, status, s is null ? null : (object)s.P1Score, s is null ? null : (object)s.P1Lives, _stageId);
        }
    }


    /// <summary>前のtickと同じラウンドの中で時間が進んでいるか。</summary>
    /// <remarks>ラウンドの境目での値の変化を被弾と間違えないために使う。境目には<c>round_frames</c>と<c>completed_rounds</c>が変わらず<c>result_state</c>だけが2から0に戻るtickがあるので、<c>result_state</c>も見る。</remarks>
    private static bool RoundIsLive(Snapshot s, Snapshot p) =>
        p.ResultState == 0 && s.RoundFrames >= p.RoundFrames
        && s.CompletedRounds >= p.CompletedRounds
        && s.StageIndex == p.StageIndex;

    /// <summary>このtickで起きた被弾らしい変化の名前。先頭が<c>life_raw</c>（ライフの減少）のときだけ被弾とみなす。</summary>
    /// <remarks>スペルポイントとコンボゲージはコンボが切れただけでも0になる。被弾の判定には使わず補足として記録する。</remarks>
    private static List<string> HitSignals(Snapshot s, Snapshot p, int side)
    {
        var sig = new List<string>();
        if (s.LifeRaw(side) < p.LifeRaw(side)) sig.Add("life_raw");
        if (p.SpellPoints(side) > 0 && s.SpellPoints(side) == 0) sig.Add("spell_points_reset");
        if (MonitorRules.NormalizeComboGauge(p.ComboGaugeCur(side)) > 0
            && MonitorRules.NormalizeComboGauge(s.ComboGaugeCur(side)) == 0) sig.Add("combo_gauge_reset");
        return sig;
    }

    private void OpenHit(Snapshot s, Snapshot p, int side, List<string> signals)
    {
        var lifeTo = s.LifeRaw(side);
        // ゲージが増えるまでのtick数。ライフが0になった被弾だけ長い
        var after = lifeTo == 0 ? RecordLabels.HitGaugeBonusFramesDeath : RecordLabels.HitGaugeBonusFrames;
        var opp = side == 1 ? 2 : 1;
        _pendingHits.Add(new PendingHit
        {
            // HITは遅れて書くのでイベントの並びからはどのラウンドの被弾か分からない。後から割り当てられるように面とラウンドも入れる。
            // completed_roundsは1tick前の値を使う。ライフが0になる被弾では同じtickで1増えるので、そのtickの値では次のラウンドの被弾になってしまう
            Side = side,
            RoundFrames = s.RoundFrames,
            StageIndex = s.StageIndex,
            CompletedRounds = p.CompletedRounds,
            LifeRawFrom = p.LifeRaw(side),
            LifeRawTo = lifeTo,
            GaugeAtHitRaw = MonitorRules.GaugeBits(s.Gauge(side)),
            GaugeBeforeBonusRaw = null,
            GaugeAfterBonusRaw = null,
            GaugeBonusFrames = after,
            KuraiC2 = false,
            // 相手のCPUの状態も1tick前の値を使う。被弾したtickの値は被弾で変わった後なので被弾の原因を調べるのに使えない
            OppCpuDodgeMode = p.CpuDodgeMode(opp),
            OppCpuQuickDisableTimer = p.CpuQuickDisableTimerCur(opp),
            OppCpuStandstillTimer = p.CpuStandstillTimerCur(opp),
            DetectedBy = [.. signals],
            Age = 0,
            AfterAt = after,
            BeforeAt = after - 1,
            Attacks0 = s.AttackTotal(side),
        });
    }

    /// <summary>待っている被弾を1tick進め、増えた後のゲージまで読めたものをイベントに書く。</summary>
    /// <remarks>経過は<c>round_frames</c>ではなくtickで数える。ライフが0になった被弾では<c>round_frames</c>が71進む前に止まるため。</remarks>
    private void AdvancePendingHits(Snapshot s)
    {
        if (_pendingHits.Count == 0) return;
        List<PendingHit>? done = null;
        foreach (var h in _pendingHits)
        {
            h.Age += 1;
            var side = h.Side;
            if (h.Age <= h.BeforeAt && s.AttackTotal(side) > h.Attacks0) h.KuraiC2 = true;
            if (h.GaugeBeforeBonusRaw is null && h.Age >= h.BeforeAt)
                h.GaugeBeforeBonusRaw = MonitorRules.GaugeBits(s.Gauge(side));
            if (h.Age >= h.AfterAt)
            {
                h.GaugeAfterBonusRaw = MonitorRules.GaugeBits(s.Gauge(side));
                (done ??= []).Add(h);
            }
        }
        if (done is null) return;
        foreach (var h in done)
        {
            _pendingHits.Remove(h);
            EmitHit(s, h, "complete");
        }
    }

    /// <summary>待っている被弾を、ゲージが増えるのを待たずにすべてイベントに書く。ラウンドや面が変わるときとマッチを閉じるときに呼ぶ。</summary>
    /// <remarks>ゲージの値は欠けるが被弾したことは記録に残る。<c>gauge_sample_status</c>に理由が入るので集計するときに除ける。</remarks>
    private void FlushPendingHits(Snapshot? s, string reason)
    {
        if (_pendingHits.Count == 0) return;
        var re = s ?? _prev;
        var pending = new List<PendingHit>(_pendingHits);
        _pendingHits.Clear();
        if (re is null) return;
        foreach (var h in pending) EmitHit(re, h, reason);
    }

    private void EmitHit(Snapshot s, PendingHit h, string status) =>
        Emit("HIT", s, h.ToPayload(status), gameFrame: h.RoundFrames);

    private void DetectHits(Snapshot s, Snapshot p)
    {
        if (!RoundIsLive(s, p)) return;
        for (var side = 1; side <= 2; side++)
        {
            var sig = HitSignals(s, p, side);
            if (sig.Count == 0 || sig[0] != "life_raw") continue;
            // 直前の被弾から数tick以内の変化は同じ被弾とみなす
            PendingHit? recent = null;
            foreach (var h in _pendingHits)
                if (h.Side == side && h.Age < RecordLabels.HitClusterTicks) recent = h;
            if (recent is not null)
            {
                recent.LifeRawTo = s.LifeRaw(side);
                foreach (var nm in sig)
                    if (!recent.DetectedBy.Contains(nm)) recent.DetectedBy.Add(nm);
                continue;
            }
            OpenHit(s, p, side, sig);
        }
    }


    // _pendingResultに入れた値のうちstagesの行にも書くもの。payloadから読み直さずに済むように別に持つ
    private long? _pendingExpectedAfter;
    private double? _pendingLives1;
    private long? _pendingWinnerSide;
    private long? _pendingClearBonusId;

    /// <summary>1tick分の状態を処理する。</summary>
    public void Process(Snapshot s)
    {
        if (s.RoundFrames > 0) _lastGoodFrames = s.RoundFrames;
        var bgmValue = MonitorRules.ValidBgmId(s.BattleBgmId) ? s.BattleBgmId : (long?)null;
        var bgmText = bgmValue is not null
            ? MonitorRules.Name(RecordLabels.Bgms, bgmValue.Value)
            : "Loading / Unset";

        if (_prev is null)
        {
            var initialLives = s.P1Lives;
            Exec("INSERT OR REPLACE INTO session_metadata(session_id,game_mode,difficulty,"
                 + "p1_character,p2_character,p1_control,p2_control,p1_cpu_level,p2_cpu_level,"
                 + "initial_lives,initial_life_raw,initial_lives_option_modified,field_id,battle_bgm_id,execution_type)"
                 + " VALUES($0,$1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14)",
                 _sid, (long)s.Mode, (long)s.Difficulty, (long)s.P1Character, (long)s.P2Character,
                 (long)s.P1Control, (long)s.P2Control, (long)s.P1CpuLevel, (long)s.P2CpuLevel,
                 initialLives, s.P1LifeRaw, null, (long)s.FieldId, bgmValue, s.ExecutionType);
            OpenStage(s);
            OpenRound(s, 1);
            Emit("SESSION_STARTED", s, new Payload()
                .Add("mode", MonitorRules.Name(RecordLabels.Modes, s.Mode))
                .Add("difficulty", MonitorRules.Name(RecordLabels.Difficulties, s.Difficulty))
                .Add("execution_type", s.ExecutionType)
                .Add("stage", s.Mode is 0 or 1 ? s.StageIndex + 1 : null)
                .Add("field", MonitorRules.Name(RecordLabels.Fields, s.FieldId))
                .Add("battle_bgm", bgmText)
                .Add("p1", MonitorRules.Char(s.P1Character))
                .Add("p2", MonitorRules.Char(s.P2Character))
                .AddFloat("initial_lives", initialLives)
                .Add("initial_life_raw", s.P1LifeRaw));
            _prev = s;
            return;
        }

        var p = _prev;
        // ラウンドの切り替わりより先に進める。ライフが0になった被弾はラウンドが終わった後にゲージが増える（被弾から71tick後）
        AdvancePendingHits(s);

        if (p.ResultState == 0 && s.ResultState == 1)
        {
            Emit("ROUND_END_STATE", s, new Payload()
                .Add("duration_frames", _lastGoodFrames)
                .Add("duration", MonitorRules.FmtFrames(_lastGoodFrames)));
        }

        if (s.CompletedRounds > p.CompletedRounds)
        {
            long? winner = s.P1Wins > p.P1Wins ? 1 : s.P2Wins > p.P2Wins ? 2 : null;
            FinishRound(s, winner);
            Emit("ROUND_COMPLETED", s, new Payload()
                .Add("side", winner)
                .Add("round_number", s.CompletedRounds)
                .Add("duration_frames", _lastGoodFrames)
                .Add("score_1_before_result", s.P1Score)
                .Add("score_2_before_result", s.P2Score)
                .Add("pause_used", s.PauseUsed != 0));
        }

        if (p.ResultState != 2 && s.ResultState == 2)
        {
            _resultStages.Add((long)s.StageIndex);
            var eventName = s.Mode == 2 ? "MATCH_FINAL" : "STAGE_RESULT_READY";
            long? winnerSide = s.ResultWinner is 0 or 1 ? s.ResultWinner + 1 : null;
            // P1ScoreとP2Scoreのもとの値（+0x08）は結果画面になったtickでクリアボーナスを含んでいる。加わる前のスコアは引いて求める
            var expectedAfter = winnerSide != 2 ? s.P1Score : s.P2Score;
            var scoreBefore = expectedAfter - s.ClearTotal;
            var payload = new Payload()
                .Add("winner_side", winnerSide)
                .Add("field_id", (long)s.FieldId)
                .Add("battle_bgm_id", bgmValue)
                .AddFloat("lives_1", s.P1Lives)
                .Add("life_bonus", s.ClearLifeBonus)
                .Add("maximum_combo_bonus", s.ClearMaxComboBonus)
                .Add("spell_attack_bonus", s.ClearSpellBonus)
                .Add("boss_attack_bonus", s.ClearBossBonus)
                .Add("boss_reversal_bonus", s.ClearReversalBonus)
                .Add("remaining_players_bonus", s.ClearLivesBonus)
                .Add("clear_bonus_total", s.ClearTotal)
                .Add("score_before_bonus", scoreBefore)
                .Add("expected_score_after_bonus", expectedAfter);
            Emit(eventName, s, payload);
            var bonusId = SaveClearBonus(s, winnerSide, scoreBefore, expectedAfter);
            _pendingResult = payload.Clone();
            _pendingResult.Add("clear_bonus_id", bonusId);
            _pendingExpectedAfter = expectedAfter;
            _pendingLives1 = s.P1Lives;
            _pendingWinnerSide = winnerSide;
            _pendingClearBonusId = bonusId;
            if (s.Mode == 2)
            {
                Exec("UPDATE stages SET ended_at=$0,status='completed',score_at_end=$1,lives_at_end=$2,"
                     + "winner_side=$3,clear_bonus_id=$4 WHERE stage_record_id=$5",
                     s.WallTime, expectedAfter, s.P1Lives, winnerSide, bonusId, _stageId);
            }
        }

        var continued = NewGameRule.IsStoryContinue(s.Mode, p.ResultState, s.ResultState, p.RoundFrames,
                                                    s.RoundFrames, p.StageIndex, s.StageIndex, p.P1Wins, p.P2Wins);
        // 負けた結果画面の内容をコンティニューした面の完了として書かない
        if (continued) _pendingResult = null;
        if (continued
            || (p.ResultState == 1 && s.ResultState == 0 && s.RoundFrames < p.RoundFrames
                && s.StageIndex == p.StageIndex
                && MonitorRules.MoreRoundsToPlay(s.Mode, s.P1Wins, s.P2Wins, s.RoundsRequired)))
        {
            OpenRound(s, s.CompletedRounds + 1);
            Emit("ROUND_STARTED", s, new Payload()
                .Add("round_number", s.CompletedRounds + 1)
                .Add("stage", s.Mode is 0 or 1 ? s.StageIndex + 1 : null)
                .AddFloat("lives_1", s.P1Lives));
        }

        if (s.Mode is 0 or 1 && s.StageIndex != p.StageIndex && s.StageIndex is >= 0 and <= 8)
        {
            if (_pendingResult is not null)
            {
                var settled = _pendingResult.Clone();
                settled.Set("completed_stage", p.StageIndex + 1);
                settled.Set("observed_score_after_bonus", s.P1Score);
                Emit("STAGE_COMPLETED", s, settled);
                Exec("UPDATE stages SET ended_at=$0,status='completed',score_at_end=$1,lives_at_end=$2,"
                     + "winner_side=$3,clear_bonus_id=$4 WHERE stage_record_id=$5",
                     s.WallTime, s.P1Score, p.P1Lives, _pendingWinnerSide, _pendingClearBonusId, _stageId);
                _pendingResult = null;
            }
            OpenStage(s);
            OpenRound(s, 1);
            Emit("STAGE_CHANGED", s, new Payload()
                .Add("stage", s.StageIndex + 1)
                .Add("field", MonitorRules.Name(RecordLabels.Fields, s.FieldId))
                .Add("battle_bgm", bgmText));
        }

        if (_stageId is not null && s.P2Character != p.P2Character
            && s.P2Character >= 0 && s.P2Character < RecordLabels.Characters.Length)
        {
            // 面が始まったtickでは相手がまだ読み込まれておらず0のことがある。変わったら書き直す
            Exec("UPDATE stages SET opponent_character=$0 WHERE stage_record_id=$1",
                 (long)s.P2Character, _stageId);
        }

        if (MonitorRules.ValidBgmId(s.BattleBgmId) && s.BattleBgmId != p.BattleBgmId)
        {
            Exec("UPDATE stages SET battle_bgm_id=$0 WHERE stage_record_id=$1",
                 (long)s.BattleBgmId, _stageId);
            Emit("BATTLE_BGM_SELECTED", s, new Payload()
                .Add("battle_bgm_id", (long)s.BattleBgmId)
                .Add("battle_bgm", MonitorRules.Name(RecordLabels.Bgms, s.BattleBgmId))
                .Add("stage", s.Mode is 0 or 1 ? s.StageIndex + 1 : null));
        }

        foreach (var (nowValue, prevValue, etype, side) in CounterEvents(s, p))
        {
            var d = nowValue - prevValue;
            if (d > 0)
            {
                Emit(etype, s, new Payload()
                    .Add("side", (long)side)
                    .Add("delta", d)
                    .Add("value", nowValue));
            }
        }

        if (s.Mode is 0 or 1 && s.P1Lives > p.P1Lives)
        {
            Emit("EXTEND", s, new Payload()
                .Add("side", 1L)
                .AddFloat("from", p.P1Lives)
                .AddFloat("to", s.P1Lives));
        }
        if (s.Mode is 0 or 1 && s.P1Lives >= 0 && s.P1Lives < p.P1Lives)
        {
            // 残機（lives）の減少。ライフ（life_raw）の減少はHITとして記録する
            Emit("LIVES_LOST", s, new Payload()
                .Add("side", 1L)
                .AddFloat("from", p.P1Lives)
                .AddFloat("to", s.P1Lives)
                .Add("stage", s.StageIndex + 1));
        }

        DetectHits(s, p);
        _prev = s;
    }

    /// <summary>増えたらイベントを書く回数の一覧。この順に<c>events</c>の<c>event_id</c>が付くので並べ替えない。</summary>
    private static IEnumerable<(long Now, long Prev, string Type, int Side)> CounterEvents(Snapshot s, Snapshot p)
    {
        yield return (s.P1SpellAttacks, p.P1SpellAttacks, "SPELL_ATTACK", 1);
        yield return (s.P1BossAttacks, p.P1BossAttacks, "BOSS_ATTACK", 1);
        yield return (s.P1BossReversals, p.P1BossReversals, "BOSS_REVERSAL", 1);
        yield return (s.P2SpellAttacks, p.P2SpellAttacks, "SPELL_ATTACK", 2);
        yield return (s.P2BossAttacks, p.P2BossAttacks, "BOSS_ATTACK", 2);
        yield return (s.P2BossReversals, p.P2BossReversals, "BOSS_REVERSAL", 2);
    }
}
