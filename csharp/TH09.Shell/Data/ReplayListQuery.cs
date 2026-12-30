using System.Globalization;
using TH09.Analysis;

namespace TH09.Shell.Data;

/// <summary>リプレイの一覧の絞り込みの条件。nullの項目では絞り込まない。</summary>
/// <param name="OwnOnly">自分のリプレイだけにするか。</param>
/// <param name="AnyCharacter">1Pと2Pのどちらかがこのキャラ。Story / Extraの「キャラ」で使う。</param>
/// <param name="P1Character">1Pのキャラ。Matchで使う。自分がどちら側かは関係しない。</param>
/// <param name="P2Character">2Pのキャラ。使い方は<paramref name="P1Character"/>と同じ。</param>
/// <param name="PlayerName">1Pか2Pの名前がこれと完全に一致するもの。</param>
internal sealed record ReplayListFilter(
    ReplaySection Section,
    bool OwnOnly = false,
    int? Difficulty = null,
    int? AnyCharacter = null,
    int? P1Character = null,
    int? P2Character = null,
    MatchMode? Mode = null,
    string? PlayerName = null);

/// <summary>リプレイタブの一覧を作る。本体DBを読むだけで書き込まない。</summary>
/// <remarks>
/// リプレイ・面・ラウンドを3本のSQLで読み、C#でまとめる。1本にまとめると最後の面と最後のラウンドを取るのに窓関数か相関副問い合わせが要り、SQLが複雑になるため。
/// 絞り込み（<see cref="Filter"/>）と並べ替え（<see cref="Sort"/>）は読み込んだ行に対して行う。
/// </remarks>
internal static class ReplayListQuery
{
    /// <summary>リプレイ1本を1行にする。マッチが2つ以上紐付いていれば番号が最小のものを使い、紐付いている数も返す。</summary>
    public const string SqlReplays = """
        SELECT r.replay_id,
               r.mode,
               r.difficulty,
               r.player_name,
               r.replay_date,
               r.mtime,
               r.p1_char,
               r.p2_char,
               r.p1_name,
               r.p2_name,
               r.is_own,
               r.owner_side,
               (SELECT MIN(sr.session_id) FROM session_replays sr WHERE sr.replay_id = r.replay_id) AS session_id,
               (SELECT COUNT(*)           FROM session_replays sr WHERE sr.replay_id = r.replay_id) AS session_count,
               sm.p1_control,
               sm.p2_control,
               r.decode_status,
               r.source,
               -- 置き場所が2つ以上あれば今の置き場所を優先して1つ選ぶ
               (SELECT full_path FROM replay_paths p WHERE p.replay_id = r.replay_id
                 ORDER BY p.is_current DESC, p.replay_path_id DESC LIMIT 1) AS full_path,
               -- 利用者が手で決めた所有。列は添字で読むので新しい列は最後に足す
               r.own_override,
               -- decoded_jsonはMatchの人とCPUの組み合わせを取り出す元。
               -- 残りの3つは紐付けが同じ対戦かを比べるための値。replaysと列名が重なるので別名を付ける
               r.decoded_json,
               sm.p1_character AS session_p1_character,
               sm.p2_character AS session_p2_character,
               sm.difficulty   AS session_difficulty
          FROM replays r
          LEFT JOIN session_metadata sm
                 ON sm.session_id = (SELECT MIN(sr.session_id) FROM session_replays sr WHERE sr.replay_id = r.replay_id)
         ORDER BY r.replay_id
        """;

    /// <summary>すべてのマッチの面。マッチごとに最後の行を「最後の面」とする。</summary>
    public const string SqlStages = """
        SELECT st.session_id,
               st.stage_record_id,
               st.stage_number,
               st.status,
               st.winner_side,
               st.lives_at_end,
               st.score_at_end
          FROM stages st
         ORDER BY st.session_id, st.stage_number, st.stage_record_id
        """;

    /// <summary>すべてのマッチのラウンド。マッチごとに最後の行を「最後のラウンド」とする。</summary>
    public const string SqlRounds = """
        SELECT ro.session_id,
               ro.stage_record_id,
               ro.round_number,
               ro.duration_frames,
               ro.winner_side,
               ro.lives_1_at_end
          FROM rounds ro
         ORDER BY ro.session_id, ro.round_record_id
        """;

    // replays.modeの値。0 = Story、1 = Extra、2 = Match
    private const int ModeMatch = 2;

    // Story / Extraの最終面。この面に勝って終わると「完走」になる
    private const int FinalStageNumber = 9;

    // session_metadata.p1_control / p2_controlの値。0 = 人、1 = CPU
    private const int ControlCpu = 1;

    /// <summary>マッチの面をまとめた値。</summary>
    internal sealed class StageFold
    {
        public long? MaxScore;
        public int? LastStageNumber;
        public string? LastStageStatus;
        public int? LastStageWinner;
        public double? LastLives;
        public readonly Dictionary<long, int> StageNumberById = [];
    }

    /// <summary>マッチのラウンドをまとめた値。</summary>
    internal sealed class RoundFold
    {
        /// <summary>最後のラウンドの<c>rounds.lives_1_at_end</c>。NULLでも前のラウンドの値は使わない。</summary>
        public double? LastLives;
        public int Won1;
        public int Won2;
        public long TotalFrames;
        public bool AnyFrames;
        public long? LastStageRecordId;
        public int? LastRoundNumber;
        public readonly List<RoundTime> Rounds = [];
    }

    /// <summary>すべてのリプレイを読む。</summary>
    public static List<ReplayListRow> LoadAll(AnalysisDb db)
    {
        var stages = FoldStages(db);
        var rounds = FoldRounds(db);
        var scanLinks = RecordKinds.ReadScanLinks(db);
        // HiganRToolで修復したコピーがあるリプレイは元の行を出さない。コピーの行に印を付ける
        var fixedPairs = FixedCopyPairs.Read(db);
        var fixedCopies = fixedPairs.Values.ToHashSet();
        var rows = new List<ReplayListRow>();

        TrackerDb.ForEachRow(db, SqlReplays, r =>
        {
            var replayId = r.GetInt64(0);
            if (fixedPairs.ContainsKey(replayId)) return;
            var mode = TrackerDb.Int32OrNull(r, 1);
            var difficulty = TrackerDb.Int32OrNull(r, 2);
            var playerName = TrackerDb.StringOrNull(r, 3);
            var replayDate = TrackerDb.StringOrNull(r, 4);
            var mtime = TrackerDb.StringOrNull(r, 5);
            var p1Char = TrackerDb.Int32OrNull(r, 6);
            var p2Char = TrackerDb.Int32OrNull(r, 7);
            var p1NameRaw = TrackerDb.StringOrNull(r, 8);
            var p2NameRaw = TrackerDb.StringOrNull(r, 9);
            // 添字10のis_ownは読まない。利用者が所有を変えても登録時の判定のまま更新されないため。列を消すと後ろの添字がずれるのでSQLには残す
            var ownerSideRaw = TrackerDb.Int32OrNull(r, 11);
            var sessionId = TrackerDb.Int64OrNull(r, 12);
            var sessionCount = r.GetInt32(13);
            var p1Control = TrackerDb.Int32OrNull(r, 14);
            var p2Control = TrackerDb.Int32OrNull(r, 15);
            var decodeStatus = TrackerDb.StringOrNull(r, 16);
            var source = TrackerDb.StringOrNull(r, 17);
            var fullPath = TrackerDb.StringOrNull(r, 18);
            var ownOverride = TrackerDb.Int32OrNull(r, 19);
            var decodedJson = TrackerDb.StringOrNull(r, 20);
            var sessionP1Char = TrackerDb.Int32OrNull(r, 21);
            var sessionP2Char = TrackerDb.Int32OrNull(r, 22);
            var sessionDifficulty = TrackerDb.Int32OrNull(r, 23);

            var section = mode == ModeMatch ? ReplaySection.Match : ReplaySection.StoryExtra;
            var own = ResolveOwnSide(ownerSideRaw, ownOverride);

            // 別の対戦かもしれないマッチは使わない。時間・分類・ラウンドなどに別の対戦の値を出してしまうため
            var scanLinked = sessionId is long slid
                             && scanLinks.Pairs.Contains((slid, replayId));
            var useSession = sessionId is not null
                             && SessionUsable(scanLinked, section, difficulty, p1Char, p2Char,
                                              sessionDifficulty, sessionP1Char, sessionP2Char);
            if (!useSession) sessionId = null;

            var matchMode = ResolveMatchMode(decodedJson,
                                             useSession ? p1Control : null,
                                             useSession ? p2Control : null);
            var (playedAt, hasTime) = ResolvePlayedAt(replayDate, mtime);
            // 人が操作している側。相手のリプレイで名前をどちら側に出すかを決めるのに使う
            var humanSide = section == ReplaySection.Match ? HumanSideOf(matchMode) : null;

            StageFold? sf = sessionId is long sid && stages.TryGetValue(sid, out var s) ? s : null;
            RoundFold? rf = sessionId is long sid2 && rounds.TryGetValue(sid2, out var f) ? f : null;

            // 到達は面とラウンドで表す。面だけだと同じ面を何回やり直したかが分からない
            var reachStage = ResolveReachStage(sf?.StageNumberById, sf?.LastStageNumber, rf?.LastStageRecordId);

            var isStory = section == ReplaySection.StoryExtra;

            rows.Add(new ReplayListRow
            {
                ReplayId = replayId,
                SessionId = sessionId,
                SessionCount = sessionCount,
                Section = section,
                Mode = mode,
                Difficulty = difficulty,
                PlayedAt = playedAt,
                PlayedAtHasTime = hasTime,
                P1Character = p1Char,
                P2Character = p2Char,
                P1Name = ResolveSideName(section, 1, p1NameRaw, playerName, own,
                                         useSession ? p1Control : null, humanSide),
                P2Name = ResolveSideName(section, 2, p2NameRaw, playerName, own,
                                         useSession ? p2Control : null, humanSide),
                Own = own,
                MatchMode = matchMode,
                FinalScore = isStory ? sf?.MaxScore : null,
                Lives = isStory ? sf?.LastLives : null,
                ReachStage = isStory ? reachStage : null,
                ReachRound = isStory ? rf?.LastRoundNumber : null,
                TotalFrames = rf is not null && rf.AnyFrames ? rf.TotalFrames : null,
                Completed = isStory ? ResolveCompleted(sf) : null,
                Rounds = section == ReplaySection.Match && rf is not null ? rf.Rounds : [],
                // 一覧の列には出さない。右クリックのメニューなどで使う
                DecodeStatus = decodeStatus,
                Source = source,
                FullPath = fullPath,
                OwnOverride = ownOverride,
                // リプレイの一覧なので .rpyは必ずある
                Kind = RecordKinds.Of(scanLinks.Replays.Contains(replayId), hasReplay: true),
                FixedCopy = fixedCopies.Contains(replayId),
            });
        });

        return rows;
    }

    /// <summary>自分がどちら側かを決める。</summary>
    /// <remarks>
    /// 利用者が手で決めた<c>own_override</c>を優先する。なければ登録時に自動で判定した<c>owner_side</c>を使う（<see cref="TH09.Rules.ReplayOwn.Of"/>）。
    /// 自分のリプレイだが側が分からない（3）ときは<see cref="OwnSide.Unknown"/>にする。1Pとみなすと自分の印が間違った側に付くことがある。
    /// </remarks>
    public static OwnSide ResolveOwnSide(int? ownerSide, int? ownOverride = null)
    {
        var (own, side) = TH09.Rules.ReplayOwn.Of(ownOverride, ownerSide);
        if (!own) return OwnSide.None;
        return side is int s ? (OwnSide)s : OwnSide.Unknown;
    }

    /// <summary>人が操作している側（1か2）。片側だけがCPUのときに決まる。それ以外はnull。</summary>
    public static int? HumanSideOf(MatchMode mode)
        => TH09.Rules.ReplayStages.HumanSideOf(ModeMatch, mode switch
        {
            MatchMode.HumanVsHuman => TH09.Rules.MatchSides.HumanVsHuman,
            MatchMode.HumanVsCpu => TH09.Rules.MatchSides.HumanVsCpu,
            MatchMode.CpuVsHuman => TH09.Rules.MatchSides.CpuVsHuman,
            MatchMode.CpuVsCpu => TH09.Rules.MatchSides.CpuVsCpu,
            _ => (TH09.Rules.MatchSides?)null,
        });

    /// <summary>紐付いているマッチの値（分類・時間・ラウンドなど）を使ってよいか。</summary>
    /// <remarks>
    /// 走査で付けた紐付け（<see cref="TH09.Record.ScanLink.Method"/>）はそのリプレイを再生して記録したものなので必ず使う。
    /// 更新時刻から推測した紐付け（<c>mtime-nearest-session-end</c>）は別の対戦を指していることがある。難易度と両側のキャラが一致したときだけ使う。<c>session_metadata</c>がなくて比べられないときは使わない。
    /// </remarks>
    public static bool SessionUsable(bool scanLinked, ReplaySection section,
                                     int? replayDifficulty, int? replayP1, int? replayP2,
                                     int? sessionDifficulty, int? sessionP1, int? sessionP2)
    {
        if (scanLinked) return true;
        if (sessionDifficulty is null || sessionP1 is null) return false;
        if (replayDifficulty != sessionDifficulty) return false;
        if (replayP1 != sessionP1) return false;
        // Story / Extraは1Pだけを比べる。マッチ側のp2_characterは相手キャラ。リプレイ側には2Pの値がない
        return section != ReplaySection.Match || replayP2 == sessionP2;
    }

    /// <summary>Matchを人とCPUの組み合わせで分類する。</summary>
    /// <remarks>リプレイ自身の<c>ai</c>（<see cref="TH09.Rules.ReplayStages.MatchAi(string?)"/>）を優先する。復号できていないリプレイではマッチの<c>session_metadata</c>から決める。</remarks>
    public static MatchMode ResolveMatchMode(string? decodedJson, int? p1Control, int? p2Control)
        // MatchSidesはTH09.Rulesにある同じ分類。走査はShellを参照できないので画面用のMatchModeとは別に定義してある
        => TH09.Rules.ReplayStages.MatchSidesOf(decodedJson) is { } sides
               ? sides switch
               {
                   TH09.Rules.MatchSides.HumanVsHuman => MatchMode.HumanVsHuman,
                   TH09.Rules.MatchSides.HumanVsCpu => MatchMode.HumanVsCpu,
                   TH09.Rules.MatchSides.CpuVsHuman => MatchMode.CpuVsHuman,
                   TH09.Rules.MatchSides.CpuVsCpu => MatchMode.CpuVsCpu,
                   _ => MatchMode.Unknown,
               }
               : ResolveMatchMode(p1Control, p2Control);

    /// <summary>操作の種類（0 = 人、1 = CPU）から分類する。どちらかの側が分からなければ<see cref="MatchMode.Unknown"/>。</summary>
    /// <remarks>値はゲームのメニューの選択値（<c>0x004A7EA4</c>）と同じ番号になる。Story / Extraの行は「人対式」になるが、画面にはMatchの行でしか出さない。</remarks>
    public static MatchMode ResolveMatchMode(int? p1Control, int? p2Control)
    {
        if (p1Control is not int c1 || p2Control is not int c2) return MatchMode.Unknown;
        var cpu1 = c1 == ControlCpu;
        var cpu2 = c2 == ControlCpu;
        return (cpu1, cpu2) switch
        {
            (false, false) => MatchMode.HumanVsHuman,
            (false, true) => MatchMode.HumanVsCpu,
            (true, false) => MatchMode.CpuVsHuman,
            (true, true) => MatchMode.CpuVsCpu,
        };
    }

    /// <summary>片側のプレイヤー名を決める。分からなければnull。</summary>
    /// <remarks>
    /// Story / Extraは1Pしかいないので<c>replays.player_name</c>を使う。Matchは次の順で決める。
    /// 1. <c>p1_name</c> / <c>p2_name</c>（adonis2の保存先のフォルダ名<c>A vs B</c>から取った名前）
    /// 2. その側がCPUなら「CPU」
    /// 3. 自分の側なら<c>player_name</c>
    /// 4. 片側だけがCPUで人が操作している側なら<c>player_name</c>
    /// ゲームが保存したMatchのリプレイには名前が1人分しかない。人どうしの対戦で自分の側も分からないとどちらの名前か決められない。
    /// adonis2は<c>player_name</c>に保存時刻（<c>HH:MM:SS</c>）を書く。その形のときは名前として使わない。
    /// </remarks>
    public static string? ResolveSideName(ReplaySection section, int side,
                                          string? sideName, string? playerName,
                                          OwnSide own, int? control, int? humanSide = null)
    {
        var named = Blank(playerName) ? null : (LooksLikeSaveTime(playerName!) ? null : playerName);
        if (section == ReplaySection.StoryExtra) return side == 1 ? named : null;
        if (!Blank(sideName)) return sideName;
        if (control == ControlCpu) return ReplayLabels.CpuName;
        if ((int)own == side) return named;
        if (humanSide == side) return named;
        return null;
    }

    /// <summary>一覧に出す日時を決める。</summary>
    /// <remarks>
    /// <c>replays.replay_date</c>: ゲームが書いた日付。時刻はない
    /// <c>replays.mtime</c>: ファイルの更新時刻。コピーされたファイルではコピーした時刻になっていることがある
    /// 2つの日付の差が1日以内なら<c>mtime</c>を使う。それより離れていれば<c>replay_date</c>を日付だけで出す。1日の差を認めるのはプレイ中に日付が変わることがあるため。
    /// <c>mtime</c>は時差を変換せずに書いてある時刻をそのまま使う。
    /// </remarks>
    public static (DateTime? PlayedAt, bool HasTime) ResolvePlayedAt(string? replayDate, string? mtime)
    {
        var date = ParseReplayDate(replayDate);
        var file = ParseMtime(mtime);

        if (date is DateTime d && file is DateTime m)
        {
            var gap = Math.Abs((m.Date - d.Date).TotalDays);
            return gap <= 1.0 ? (m, true) : (d, false);
        }
        if (date is DateTime only) return (only, false);
        if (file is DateTime f) return (f, true);
        return (null, false);
    }

    /// <summary>ゲームが書く<c>YY/MM/DD</c>を日付にする。読めなければnull。</summary>
    public static DateTime? ParseReplayDate(string? value)
    {
        if (Blank(value)) return null;
        return DateTime.TryParseExact(value, "yy/MM/dd", CultureInfo.InvariantCulture,
                                      DateTimeStyles.None, out var d) ? d : null;
    }

    /// <summary>時差付きのISO 8601を時差を変換せずに日時にする。読めなければnull。</summary>
    public static DateTime? ParseMtime(string? value)
    {
        if (Blank(value)) return null;
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                                       DateTimeStyles.None, out var o) ? o.DateTime : null;
    }

    /// <summary>到達した面。最後のラウンドの面が分からなければ最後の面にする。</summary>
    /// <param name="stageNumberById">キーが<c>stage_record_id</c>、値が面の番号。</param>
    /// <param name="lastStageNumber">最後の面の番号。</param>
    /// <param name="lastRoundStageRecordId">最後のラウンドの<c>stage_record_id</c>。</param>
    public static int? ResolveReachStage(IReadOnlyDictionary<long, int>? stageNumberById,
                                         int? lastStageNumber, long? lastRoundStageRecordId)
        => lastRoundStageRecordId is long srid && stageNumberById is not null
           && stageNumberById.TryGetValue(srid, out var num) ? num : lastStageNumber;

    /// <summary>最終面に勝って終わったか。面が分からなければnull。</summary>
    private static bool? ResolveCompleted(StageFold? sf)
    {
        if (sf?.LastStageNumber is not int last) return null;
        return last == FinalStageNumber
               && string.Equals(sf.LastStageStatus, "completed", StringComparison.Ordinal)
               && sf.LastStageWinner == 1;
    }

    internal static Dictionary<long, StageFold> FoldStages(AnalysisDb db)
    {
        var map = new Dictionary<long, StageFold>();
        TrackerDb.ForEachRow(db, SqlStages, r =>
        {
            var sid = r.GetInt64(0);
            if (!map.TryGetValue(sid, out var f)) map[sid] = f = new StageFold();
            var stageRecordId = r.GetInt64(1);
            var stageNumber = TrackerDb.Int32OrNull(r, 2);
            var status = TrackerDb.StringOrNull(r, 3);
            var winner = TrackerDb.Int32OrNull(r, 4);
            var lives = TrackerDb.DoubleOrNull(r, 5);
            var score = TrackerDb.Int64OrNull(r, 6);

            if (stageNumber is int n) f.StageNumberById[stageRecordId] = n;
            f.MaxScore = StoryFinalScore.Fold(f.MaxScore, score);
            // 最後に来た行が最後の面なので毎回上書きする。残機がNULLでも前の面の値は残さない
            f.LastStageNumber = stageNumber;
            f.LastStageStatus = status;
            f.LastStageWinner = winner;
            f.LastLives = lives;
        });
        return map;
    }

    internal static Dictionary<long, RoundFold> FoldRounds(AnalysisDb db)
    {
        var map = new Dictionary<long, RoundFold>();
        TrackerDb.ForEachRow(db, SqlRounds, r =>
        {
            var sid = r.GetInt64(0);
            if (!map.TryGetValue(sid, out var f)) map[sid] = f = new RoundFold();
            var stageRecordId = TrackerDb.Int64OrNull(r, 1);
            var roundNumber = TrackerDb.Int32OrNull(r, 2);
            var frames = TrackerDb.Int32OrNull(r, 3);
            var winner = TrackerDb.Int32OrNull(r, 4);

            if (frames is int fr) { f.TotalFrames += fr; f.AnyFrames = true; }
            if (stageRecordId is long srid) f.LastStageRecordId = srid;
            f.LastRoundNumber = roundNumber;
            // 残機はNULLでも上書きする。前のラウンドの値を最後の残機として出さないため
            f.LastLives = TrackerDb.DoubleOrNull(r, 5);
            if (winner == 1) f.Won1++;
            else if (winner == 2) f.Won2++;
            f.Rounds.Add(new RoundTime(frames, winner));
        });
        // 画面で区切りの「/」を出すかを決めるために後ろにラウンドが続くかを入れておく
        foreach (var f in map.Values)
            for (var i = 0; i < f.Rounds.Count - 1; i++)
                f.Rounds[i] = f.Rounds[i] with { HasNext = true };
        return map;
    }

    /// <summary>条件に合う行を並びを変えずに返す。</summary>
    public static List<ReplayListRow> Filter(IEnumerable<ReplayListRow> rows, ReplayListFilter f)
    {
        var outRows = new List<ReplayListRow>();
        foreach (var row in rows)
        {
            if (row.Section != f.Section) continue;
            if (f.OwnOnly && !row.IsOwn) continue;
            if (f.Difficulty is int d && row.Difficulty != d) continue;
            if (f.Mode is MatchMode m && row.MatchMode != m) continue;
            if (f.AnyCharacter is int any && row.P1Character != any && row.P2Character != any) continue;
            // 自分がどちら側かに読み替えずに比べる。読み替えると自分が入っていない他人のリプレイがすべて外れるため
            if (f.P1Character is int p1 && row.P1Character != p1) continue;
            if (f.P2Character is int p2 && row.P2Character != p2) continue;
            if (!Blank(f.PlayerName)
                && !string.Equals(row.P1Name, f.PlayerName, StringComparison.Ordinal)
                && !string.Equals(row.P2Name, f.PlayerName, StringComparison.Ordinal)) continue;
            outRows.Add(row);
        }
        return outRows;
    }

    /// <summary>並べ替える。値がない行は昇順でも降順でも最後に置く。</summary>
    public static void Sort(List<ReplayListRow> rows, ReplaySortKey key, bool descending)
    {
        rows.Sort((a, b) =>
        {
            var c = CompareBy(a, b, key, descending);
            // 同じ値の行の順が並べ替えるたびに変わらないようにreplay_idの降順にする
            return c != 0 ? c : b.ReplayId.CompareTo(a.ReplayId);
        });
    }

    private static int CompareBy(ReplayListRow a, ReplayListRow b, ReplaySortKey key, bool desc) => key switch
    {
        ReplaySortKey.DateTime => Cmp(a.PlayedAt, b.PlayedAt, desc),
        ReplaySortKey.Difficulty => Cmp(a.Difficulty, b.Difficulty, desc),
        // キャラはIDではなく画面で並べる順（ReplayLabels.DisplayOrder）で比べる
        ReplaySortKey.P1Character => Cmp(ReplayLabels.DisplayRank(a.P1Character),
                                         ReplayLabels.DisplayRank(b.P1Character), desc),
        ReplaySortKey.P2Character => Cmp(ReplayLabels.DisplayRank(a.P2Character),
                                         ReplayLabels.DisplayRank(b.P2Character), desc),
        ReplaySortKey.P1Name => CmpText(a.P1Name, b.P1Name, desc),
        ReplaySortKey.P2Name => CmpText(a.P2Name, b.P2Name, desc),
        ReplaySortKey.Score => Cmp(a.FinalScore, b.FinalScore, desc),
        ReplaySortKey.Lives => Cmp(a.Lives, b.Lives, desc),
        ReplaySortKey.Reach => Cmp(a.ReachOrder, b.ReachOrder, desc),
        ReplaySortKey.Time => Cmp(a.TotalFrames, b.TotalFrames, desc),
        ReplaySortKey.Result => Cmp(a.Completed, b.Completed, desc),
        // 自分の側と種別は値がない行がないので列挙の番号の順に並べる
        ReplaySortKey.OwnSide => Cmp<int>((int)a.Own, (int)b.Own, desc),
        ReplaySortKey.Kind => Cmp<int>((int)a.Kind, (int)b.Kind, desc),
        _ => 0,
    };

    internal static int Cmp<T>(T? a, T? b, bool desc) where T : struct, IComparable<T>
    {
        if (a is null) return b is null ? 0 : 1;    // 値がない方は降順でも後ろ
        if (b is null) return -1;
        var c = a.Value.CompareTo(b.Value);
        return desc ? -c : c;
    }

    internal static int CmpText(string? a, string? b, bool desc)
    {
        if (Blank(a)) return Blank(b) ? 0 : 1;
        if (Blank(b)) return -1;
        var c = string.CompareOrdinal(a, b);
        return desc ? -c : c;
    }

    /// <summary>adonis2が名前の代わりに書く保存時刻（<c>HH:MM:SS</c>）の形か。時は1桁でもよい。</summary>
    public static bool LooksLikeSaveTime(string value)
    {
        var i = 0;
        var digits = 0;
        while (i < value.Length && char.IsAsciiDigit(value[i])) { i++; digits++; }
        if (digits is < 1 or > 2) return false;
        for (var group = 0; group < 2; group++)
        {
            if (i >= value.Length || value[i] != ':') return false;
            i++;
            if (i + 1 >= value.Length) return false;
            if (!char.IsAsciiDigit(value[i]) || !char.IsAsciiDigit(value[i + 1])) return false;
            i += 2;
        }
        return i == value.Length;
    }

    private static bool Blank(string? s) => string.IsNullOrWhiteSpace(s);
}
