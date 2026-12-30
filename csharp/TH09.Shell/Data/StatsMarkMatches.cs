using System.Globalization;
using TH09.Analysis;

namespace TH09.Shell.Data;

/// <summary>HiganRToolの印に記録された1ラウンド（<c>replay_mark_rounds</c>の1行）。</summary>
/// <remarks>
/// 名前の末尾の1は1P、2は2P。印から読めなかった値は<c>null</c>。
/// Score: 画面に出る値（ゲームの内部の値の10倍）
/// Life: 0〜10。画面には半分にして出す
/// Card: C2とC3の数（<c>c23_N</c>）
/// Boss: リプレイの詳細の「ボス」の列（<c>boss_N</c>）
/// Rev: リプレイの詳細の「リバサ」の列（<c>rev_N</c>）
/// Card・Boss・Revは統計では使わない。
/// </remarks>
internal sealed record MarkMatchRound(int No, int? Frames, int? Winner, int? Life1, int? Life2,
                                      long? Score1, long? Score2,
                                      int? Card1 = null, int? Card2 = null, int? Boss1 = null, int? Boss2 = null,
                                      int? Rev1 = null, int? Rev2 = null);

/// <summary>印から数えて統計に加える1試合。</summary>
/// <param name="ReplayId"><c>replays.replay_id</c>。走査していないリプレイなのでマッチの番号はない。</param>
/// <param name="Side">自分の側（1 = 1P、2 = 2P）。他人の試合なら印を書いた人の側。<paramref name="Peer"/>と<paramref name="Win"/>もこの側から見た値。</param>
/// <param name="HasTime"><paramref name="At"/>に時刻まで入っているか。<c>false</c>なら日付だけ。</param>
/// <param name="IsOwn">自分の試合か。<c>false</c>は「他人リプレイも含める」のときだけ数える。</param>
internal sealed record MarkMatch(long ReplayId, string Peer, int Side, bool Win, DateTime? At, bool HasTime,
                                 int? Difficulty, int? P1Character, int? P2Character,
                                 IReadOnlyList<MarkMatchRound> Rounds, bool IsOwn);

/// <summary>ネット対戦の印が付いたリプレイの本数の内訳。</summary>
/// <remarks>
/// <paramref name="Marks"/>が全体の本数。1本は残りのどれか1つに入る。
/// Counted: 統計に加えた
/// Linked: 走査したマッチがある
/// Duplicate: 同じ試合の別のリプレイを数えた
/// Watch: 観戦
/// Abort: 途中で終わった
/// Draw: 勝者が決まらなかった
/// Other: 役割・結果・側のどれかが想定外の値
/// </remarks>
/// <param name="Error">印を読めなかった理由。読めたときは<c>null</c>。</param>
internal sealed record MarkMatchTally(int Marks, int Counted, int Linked, int Duplicate, int Watch, int Abort,
                                      int Draw, int Other, string? Error = null)
{
    /// <summary>全体から内訳の合計を引いた数。0でなければ振り分けに漏れか重複がある。</summary>
    public int Residual => Marks - (Counted + Linked + Duplicate + Watch + Abort + Draw + Other);

    /// <summary>印を読んでいないときと読めなかったときの値。</summary>
    public static readonly MarkMatchTally None = new(0, 0, 0, 0, 0, 0, 0, 0);
}

internal sealed record MarkMatchSet(IReadOnlyList<MarkMatch> Matches, MarkMatchTally Tally)
{
    public static readonly MarkMatchSet Empty = new([], MarkMatchTally.None);
}

/// <summary>走査していないリプレイの試合をHiganRToolの印から読んで統計に加える。本体DBは読むだけ。</summary>
/// <remarks>
/// ネット対戦の印（<c>replay_marks.status = 'net'</c>）が付いたリプレイを次の順に調べ、最初に当てはまったものに振り分ける。
/// 1. 役割が<c>play</c>でない（観戦など）: 数えない
/// 2. 結果が<c>abort</c>か<c>draw</c>: 数えない。<c>draw</c>はHiganRToolが勝者を1人に決められなかった試合
/// 3. 結果が<c>win</c> / <c>lose</c>でないか側が1 / 2でない: 数えない
/// 4. 走査したマッチがある（<c>session_replays</c>に行がある）: <c>sessions</c>の行として数えているので数えない
/// 5. 同じ試合の別のリプレイが4に当てはまるか既に数えてある: 数えない
/// 6. 残り: 数える
/// 4はリプレイとマッチの紐付けが推測（<c>mtime-nearest-session-end</c>）のときも当てはめる。同じ試合である見込みが高いため（未確認）。
/// </remarks>
internal static class StatsMarkMatches
{
    private const string Role = "play";
    private const string ResultWin = "win";
    private const string ResultLose = "lose";
    private const string ResultAbort = "abort";
    private const string ResultDraw = "draw";
    private const string RoleWatch = "watch";

    /// <summary>ネット対戦の印が付いたリプレイ。<c>EXISTS</c>の列は走査したマッチがあれば1。</summary>
    public const string SqlMarks = """
        SELECT m.replay_id, m.role, m.result, m.side, m.peer, m.self_name, m.start_utc, m.at_local,
               r.difficulty, r.p1_char, r.p2_char, r.replay_date, r.mtime,
               EXISTS(SELECT 1 FROM session_replays sr WHERE sr.replay_id = m.replay_id),
               r.owner_side, r.own_override
          FROM replay_marks m
          JOIN replays r ON r.replay_id = m.replay_id
         WHERE m.status = $0
         ORDER BY m.replay_id
        """;

    /// <summary>観戦か途中で終わった印が付いたリプレイ。</summary>
    public const string SqlNotCounted = """
        SELECT replay_id FROM replay_marks WHERE status = $0 AND (role = $1 OR result = $2)
        """;

    /// <summary>観戦か途中で終わった試合のリプレイの番号を読む。走査して記録したマッチも統計から外すために使う。読めなければ空を返してログに残す。</summary>
    public static HashSet<long> ReadNotCounted(AnalysisDb db)
    {
        ArgumentNullException.ThrowIfNull(db);
        var ids = new HashSet<long>();
        try
        {
            using var cmd = db.Command(SqlNotCounted, TH09.Record.ReplayMarkFacts.StatusNet, RoleWatch, ResultAbort);
            using var r = cmd.ExecuteReader();
            while (r.Read()) ids.Add(r.GetInt64(0));
        }
        catch (Exception ex)
        {
            LogSource.Warn("統計", "HiganRToolの印を読めませんでした（観戦と中断も数えます）: " + LogSource.Describe(ex));
        }
        return ids;
    }

    /// <summary>すべてのリプレイの印のラウンド。</summary>
    public const string SqlRounds = """
        SELECT replay_id, round_no, frames, winner, life_1, life_2, score_1, score_2,
               c23_1, c23_2, boss_1, boss_2, rev_1, rev_2
          FROM replay_mark_rounds
         ORDER BY replay_id, round_no
        """;

    /// <summary>リプレイ1本の印のラウンド。<see cref="RoundOf"/>で読むので列の順を<see cref="SqlRounds"/>とそろえる。</summary>
    public const string SqlRoundsOf = """
        SELECT replay_id, round_no, frames, winner, life_1, life_2, score_1, score_2,
               c23_1, c23_2, boss_1, boss_2, rev_1, rev_2
          FROM replay_mark_rounds
         WHERE replay_id = $0
         ORDER BY replay_id, round_no
        """;

    private static MarkMatchRound RoundOf(Microsoft.Data.Sqlite.SqliteDataReader r)
        => new(r.GetInt32(1), TrackerDb.Int32OrNull(r, 2), TrackerDb.Int32OrNull(r, 3),
               TrackerDb.Int32OrNull(r, 4), TrackerDb.Int32OrNull(r, 5),
               TrackerDb.Int64OrNull(r, 6), TrackerDb.Int64OrNull(r, 7),
               TrackerDb.Int32OrNull(r, 8), TrackerDb.Int32OrNull(r, 9),
               TrackerDb.Int32OrNull(r, 10), TrackerDb.Int32OrNull(r, 11),
               TrackerDb.Int32OrNull(r, 12), TrackerDb.Int32OrNull(r, 13));

    /// <summary>リプレイ1本の印のラウンドを<c>round_no</c>の順に読む。印がなければ空。観戦や途中で終わった試合も返す。</summary>
    public static List<MarkMatchRound> ReadRoundsOf(AnalysisDb db, long replayId)
    {
        ArgumentNullException.ThrowIfNull(db);
        var rounds = new List<MarkMatchRound>();
        using var cmd = db.Command(SqlRoundsOf, replayId);
        using var r = cmd.ExecuteReader();
        while (r.Read()) rounds.Add(RoundOf(r));
        return rounds;
    }

    /// <summary>振り分けの3までに残った印。側・勝敗・名前は自分から見た値。他人の試合なら印を書いた人から見た値。</summary>
    /// <param name="Linked">走査したマッチがあるか。</param>
    /// <param name="Flipped">印を書いたのが相手なので側・勝敗・名前を入れ替えたか。</param>
    private sealed record Candidate(long ReplayId, string Peer, string SelfName, int Side, bool Win,
                                    long? StartUtc, DateTime? At, bool HasTime, int? Difficulty,
                                    int? P1Character, int? P2Character, bool Linked, bool IsOwn, bool Flipped);

    /// <summary>印から数える試合を読む。読めなければ空を返す。理由は<see cref="MarkMatchTally.Error"/>に入れる。</summary>
    public static MarkMatchSet Read(AnalysisDb db)
    {
        ArgumentNullException.ThrowIfNull(db);
        try
        {
            return ReadCore(db);
        }
        catch (Exception ex)
        {
            // 印が読めなくても統計の画面は出す。「0試合だった」と区別できるよう理由を返す
            return new MarkMatchSet([], MarkMatchTally.None with { Error = ex.GetType().Name + ": " + ex.Message });
        }
    }

    private static MarkMatchSet ReadCore(AnalysisDb db)
    {
        int marks = 0, linked = 0, watch = 0, abort = 0, draw = 0, other = 0;
        var eligible = new List<Candidate>();
        using (var cmd = db.Command(SqlMarks, TH09.Record.ReplayMarkFacts.StatusNet))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                marks++;
                var role = TrackerDb.StringOrNull(r, 1);
                var result = TrackerDb.StringOrNull(r, 2);
                var side = TrackerDb.Int32OrNull(r, 3);
                // 役割が書かれていない印はplayとみなす。HiganRToolもplayなら省略する
                if (string.Equals(role, RoleWatch, StringComparison.Ordinal)) { watch++; continue; }
                if (role is not null && !string.Equals(role, Role, StringComparison.Ordinal)) { other++; continue; }
                if (string.Equals(result, ResultAbort, StringComparison.Ordinal)) { abort++; continue; }
                if (string.Equals(result, ResultDraw, StringComparison.Ordinal)) { draw++; continue; }
                var win = string.Equals(result, ResultWin, StringComparison.Ordinal);
                if ((!win && !string.Equals(result, ResultLose, StringComparison.Ordinal)) || side is not (1 or 2))
                {
                    other++;
                    continue;
                }
                var (at, hasTime) = WhenOf(TrackerDb.StringOrNull(r, 7), TrackerDb.StringOrNull(r, 11),
                                           TrackerDb.StringOrNull(r, 12));
                // 自分の側は利用者が手で決めた値（own_override）を使う。なければ登録時の自動判定（owner_side）を使う。
                // 0は他人の試合。側が不明（3）か未判定なら印を書いた人を自分とみなす。
                // 印を書いた側と自分の側が違えば相手が保存したリプレイなので側・勝敗・名前を入れ替える
                var ownerSide = TrackerDb.Int32OrNull(r, 14);
                var ownOverride = TrackerDb.Int32OrNull(r, 15);
                var mySide = TH09.Rules.ReplayOwn.Of(ownOverride, ownerSide).Side;
                var others = (ownOverride ?? ownerSide) == 0;
                var flipped = mySide is int s && s != side.Value;
                var peer = TrackerDb.StringOrNull(r, 4) ?? "";
                var selfName = TrackerDb.StringOrNull(r, 5) ?? "";
                eligible.Add(new Candidate(
                    r.GetInt64(0), flipped ? selfName : peer, flipped ? peer : selfName,
                    flipped ? 3 - side.Value : side.Value, flipped ? !win : win,
                    TrackerDb.Int64OrNull(r, 6), at, hasTime,
                    TrackerDb.Int32OrNull(r, 8), TrackerDb.Int32OrNull(r, 9), TrackerDb.Int32OrNull(r, 10),
                    r.GetInt64(13) != 0, !others, flipped));
            }
        }

        // 同じ試合のリプレイから1本を選ぶ。自分の試合、自分が保存したもの、修復のコピー、replay_idが小さいものの順に優先する。
        // supersededはHiganRToolの修復のコピーが別に登録されている元のリプレイ。コピーを優先するため後に回す
        var superseded = FixedCopyPairs.Read(db).Keys.ToHashSet();
        var kept = new List<Candidate>();
        var duplicate = 0;
        foreach (var group in eligible.GroupBy(SameGameKey))
        {
            var members = group.OrderBy(c => c.IsOwn ? 0 : 1).ThenBy(c => c.Flipped ? 1 : 0)
                               .ThenBy(c => superseded.Contains(c.ReplayId) ? 1 : 0).ThenBy(c => c.ReplayId).ToList();
            var anyLinked = members.Any(c => c.Linked);
            var first = true;
            foreach (var c in members)
            {
                if (c.Linked) { linked++; continue; }
                if (anyLinked || !first) { duplicate++; continue; }
                first = false;
                kept.Add(c);
            }
        }
        kept.Sort((a, b) => a.ReplayId.CompareTo(b.ReplayId));

        var roundsByReplay = new Dictionary<long, List<MarkMatchRound>>();
        var wanted = kept.Select(c => c.ReplayId).ToHashSet();
        TrackerDb.ForEachRow(db, SqlRounds, r =>
        {
            var id = r.GetInt64(0);
            if (!wanted.Contains(id)) return;
            if (!roundsByReplay.TryGetValue(id, out var list)) roundsByReplay[id] = list = [];
            list.Add(RoundOf(r));
        });

        var matches = kept.Select(c => new MarkMatch(
            c.ReplayId, c.Peer, c.Side, c.Win, c.At, c.HasTime, c.Difficulty, c.P1Character, c.P2Character,
            roundsByReplay.TryGetValue(c.ReplayId, out var rs) ? rs : [], c.IsOwn)).ToList();
        return new MarkMatchSet(matches,
            new MarkMatchTally(marks, matches.Count, linked, duplicate, watch, abort, draw, other));
    }

    // 同じ試合なら等しくなる値。開始時刻と2人の名前で決める。
    // 両方の対戦者が保存すると自分と相手の名前が逆になるので名前は順をそろえてから比べる。
    // 開始時刻がない印は同じ試合か判断できないので1本ずつ別の試合とみなす
    private static object SameGameKey(Candidate c)
    {
        if (c.StartUtc is not long s) return c.ReplayId;
        return string.CompareOrdinal(c.SelfName, c.Peer) <= 0 ? (s, c.SelfName, c.Peer) : (s, c.Peer, c.SelfName);
    }

    /// <summary>試合の日時を決める。印の<c>at_local</c>が読めなければリプレイの日付を使う。</summary>
    /// <param name="atLocal">保存した人のPCの時計の日時（<c>YYYY-MM-DDTHH:MM:SS</c>）。タイムゾーンは分からない。</param>
    internal static (DateTime? At, bool HasTime) WhenOf(string? atLocal, string? replayDate, string? mtime)
    {
        if (DateTime.TryParseExact(atLocal, "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture,
                                   DateTimeStyles.None, out var t))
            return (t, true);
        return ReplayListQuery.ResolvePlayedAt(replayDate, mtime);
    }
}
