using System.Globalization;
using Microsoft.Data.Sqlite;
using TH09.Record.Generated;

using Links = TH09.Generated.DbColumns.SessionReplays;

namespace TH09.Record;

/// <summary>同じリプレイに紐付いた古いマッチの扱い。選んだだけでまだ何も変えていない。</summary>
/// <param name="Delete">消すマッチ（<see cref="SessionDelete"/>）。</param>
/// <param name="Keep">ほかのリプレイにも紐付いているので何もせずに残すマッチ（昇順）。消すとほかのリプレイの記録も失う。</param>
/// <param name="Unlink">紐付けだけを外して残すマッチ（<see cref="ScanLink.Detach"/>。昇順）。更新時刻からの推測で紐付いていて同じ試合か分からないもの。</param>
public sealed record SupersededPlan(IReadOnlyList<long> Delete, IReadOnlyList<long> Keep,
                                    IReadOnlyList<long> Unlink)
{
    /// <summary>消すマッチがなく、<see cref="Keep"/>に当たるマッチだけがあるか。</summary>
    public bool KeptOnly => Delete.Count == 0 && Keep.Count > 0;

    /// <summary>同じリプレイに紐付いた古いマッチがないか。</summary>
    public bool Empty => Delete.Count == 0 && Keep.Count == 0 && Unlink.Count == 0;
}

/// <summary>走査で記録したマッチをリプレイに紐付け（<c>session_replays</c>）、同じリプレイの古いマッチを選ぶ。</summary>
/// <remarks>紐付けるのはマッチとリプレイの中身の突合が通ったときだけ。通ったかは呼び出し側（<c>TH09.Drive.ScanOne</c>）が調べる。走査の紐付けは推測の紐付けを上書きするので中身の違うマッチを紐付けると正しい紐付けまで失う。</remarks>
public static class ScanLink
{
    /// <summary>走査で付けた紐付けの確度。中身を突き合わせてあるので更新時刻からの推測（0.65〜0.95）より高い。</summary>
    public const double Confidence = 1.0;

    /// <summary>走査で付けた紐付けの<c>link_method</c>。自己ベストの集計などが走査の紐付けかをこの値で見分ける。</summary>
    public static string Method => RecordLabels.ScanLinkMethod;

    /// <summary>確度の表示（<c>1.0</c>）。</summary>
    public static string ConfidenceText => PyFloat(Confidence);

    /// <summary>小数を文字列にする。<c>ToString("R")</c>は1.0を<c>1</c>にするので<c>.0</c>を足す。</summary>
    private static string PyFloat(double value)
    {
        var s = value.ToString("R", CultureInfo.InvariantCulture);
        return s.Contains('.', StringComparison.Ordinal)
               || s.Contains('E', StringComparison.Ordinal)
               || s.Contains("Infinity", StringComparison.Ordinal)
               || s.Contains("NaN", StringComparison.Ordinal)
            ? s : s + ".0";
    }

    /// <summary>マッチをリプレイに紐付ける。推測で同じ組み合わせが紐付いていれば走査の紐付けに置き換える。</summary>
    /// <param name="conn">書き込める本体DB（<c>ScanLedger.Connection</c>）。</param>
    public static void Link(SqliteConnection conn, long sessionId, long replayId)
    {
        ArgumentNullException.ThrowIfNull(conn);
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"INSERT OR REPLACE INTO {Links.Table}"
            + $"({Links.SessionId},{Links.ReplayId},{Links.LinkConfidence},{Links.LinkMethod})"
            + " VALUES($0,$1,$2,$3)";
        cmd.Parameters.AddWithValue("$0", sessionId);
        cmd.Parameters.AddWithValue("$1", replayId);
        cmd.Parameters.AddWithValue("$2", Confidence);
        cmd.Parameters.AddWithValue("$3", Method);
        cmd.ExecuteNonQuery();
    }

    /// <summary>同じ試合とみなすラウンドの長さの差の上限（フレーム）。</summary>
    /// <remarks>監視と走査はゲームの同じ値を読むので長さは同じになるはず。監視がtickを読み落とした場合の余裕で、実測で決めた値ではない。</remarks>
    public const long SameRoundFrames = 60;

    /// <summary>同じリプレイに紐付いた古いマッチを消す・残す・紐付けだけ外すに分ける。DBは変えない。</summary>
    /// <remarks>
    /// 新しいマッチを記録して突合も通ってから呼ぶ。先に古いマッチを消すと走査が途中で失敗したときに記録が残らない。
    /// 走査で紐付いたマッチ: 消す。ほかのリプレイにも紐付いていれば残す
    /// 推測で紐付いたマッチ: 新しいマッチと同じ試合だと分かったときだけ消す。分からないときと、別のリプレイの走査で作ったマッチのときは紐付けだけを外す
    /// </remarks>
    /// <param name="conn">本体DB。読むだけ。</param>
    /// <param name="replayId">今回走査したリプレイ。</param>
    /// <param name="keepSessionId">今回記録したマッチ。</param>
    public static SupersededPlan Superseded(SqliteConnection conn, long replayId, long keepSessionId)
    {
        ArgumentNullException.ThrowIfNull(conn);
        var old = new List<(long Session, bool Scan)>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"SELECT {Links.SessionId},{Links.LinkMethod} FROM {Links.Table}"
                            + $" WHERE {Links.ReplayId}=$0 AND {Links.SessionId}<>$1";
            cmd.Parameters.AddWithValue("$0", replayId);
            cmd.Parameters.AddWithValue("$1", keepSessionId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                old.Add((r.GetInt64(0),
                         !r.IsDBNull(1) && string.Equals(r.GetString(1), Method, StringComparison.Ordinal)));
        }

        var delete = new List<long>();
        var keep = new List<long>();
        var unlink = new List<long>();
        foreach (var (sid, scan) in old)
        {
            if (scan)
                (LinkedElsewhere(conn, sid, replayId, scanOnly: false) ? keep : delete).Add(sid);
            else if (!LinkedElsewhere(conn, sid, replayId, scanOnly: true) && SameMatch(conn, sid, keepSessionId))
                delete.Add(sid);
            else
                unlink.Add(sid);
        }
        keep.Sort();
        unlink.Sort();
        return new SupersededPlan(delete, keep, unlink);
    }

    /// <summary>マッチがほかのリプレイにも紐付いているか。<paramref name="scanOnly"/>なら走査で付けた紐付けだけを調べる。</summary>
    private static bool LinkedElsewhere(SqliteConnection conn, long sessionId, long replayId, bool scanOnly)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT 1 FROM {Links.Table} WHERE {Links.SessionId}=$0 AND {Links.ReplayId}<>$1"
                        + (scanOnly ? $" AND {Links.LinkMethod}=$2" : "") + " LIMIT 1";
        cmd.Parameters.AddWithValue("$0", sessionId);
        cmd.Parameters.AddWithValue("$1", replayId);
        if (scanOnly) cmd.Parameters.AddWithValue("$2", Method);
        return cmd.ExecuteScalar() is not null;
    }

    /// <summary>2つのマッチが同じ試合かどうか。判断できなければ消さないように<c>false</c>を返す。</summary>
    /// <remarks>
    /// 次の両方に合うときに同じ試合とみなす:
    /// モード・難易度・1Pのキャラが同じ。Matchでは2Pのキャラも同じ
    /// 両方に最後まで記録した（<c>completed</c>）同じ面・同じ番号のラウンドがあり、その全部で勝者が同じで長さの差が<see cref="SameRoundFrames"/>以内
    /// 同じキャラで続けて遊んだ別の試合もあるので共通のラウンドがなければ同じ試合とみなさない。
    /// Matchの面の番号は<c>NULL</c>なのでSQLでは<c>=</c>ではなく<c>IS</c>で比べる。
    /// </remarks>
    private static bool SameMatch(SqliteConnection conn, long left, long right)
    {
        const string rounds = "SELECT st.stage_number stage,r.round_number round,r.winner_side winner,"
                            + "r.duration_frames frames FROM rounds r"
                            + " LEFT JOIN stages st ON st.stage_record_id=r.stage_record_id"
                            + " WHERE r.status='completed' AND r.session_id=";
        const string common = "SELECT 1 FROM (" + rounds + "$0) a JOIN (" + rounds + "$1) b"
                            + " ON a.stage IS b.stage AND a.round=b.round";
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT EXISTS(SELECT 1 FROM session_metadata a JOIN session_metadata b ON b.session_id=$1"
            + " WHERE a.session_id=$0 AND a.game_mode=b.game_mode AND a.difficulty=b.difficulty"
            + " AND a.p1_character=b.p1_character AND (a.game_mode<>2 OR a.p2_character=b.p2_character))"
            + " AND EXISTS(" + common + ")"
            + " AND NOT EXISTS(" + common
            + " WHERE a.winner IS NOT b.winner OR a.frames IS NULL OR b.frames IS NULL"
            + " OR ABS(a.frames-b.frames)>$2)";
        cmd.Parameters.AddWithValue("$0", left);
        cmd.Parameters.AddWithValue("$1", right);
        cmd.Parameters.AddWithValue("$2", SameRoundFrames);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) != 0;
    }

    /// <summary>リプレイとマッチの紐付けを外す。マッチは残す。</summary>
    public static void Detach(SqliteConnection conn, long replayId, IReadOnlyList<long> sessionIds)
    {
        ArgumentNullException.ThrowIfNull(conn);
        ArgumentNullException.ThrowIfNull(sessionIds);
        foreach (var sid in sessionIds)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"DELETE FROM {Links.Table} WHERE {Links.SessionId}=$0 AND {Links.ReplayId}=$1";
            cmd.Parameters.AddWithValue("$0", sid);
            cmd.Parameters.AddWithValue("$1", replayId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>これから消すマッチのネット対戦の情報（<c>session_net_play</c>。名前と席）を残すマッチにコピーする。</summary>
    /// <remarks>リプレイの再生からは席が分からないので消す前に呼ぶ。残すマッチにすでに行があれば変えない。元の行は削除の記録に入れるので移さずにコピーする。</remarks>
    public static void CarryNetPlay(SqliteConnection conn, IReadOnlyList<long> from, long to)
    {
        ArgumentNullException.ThrowIfNull(conn);
        ArgumentNullException.ThrowIfNull(from);
        foreach (var sid in from)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText =
                "INSERT OR IGNORE INTO session_net_play"
                + "(session_id,recorded_at,local_name,remote_name,seat,module_base,read_status)"
                + " SELECT $1,recorded_at,local_name,remote_name,seat,module_base,read_status"
                + " FROM session_net_play WHERE session_id=$0";
            cmd.Parameters.AddWithValue("$0", sid);
            cmd.Parameters.AddWithValue("$1", to);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>1つのマッチに複数のリプレイが紐付いているときに1本に決める副問い合わせ。結果は<c>replay_id</c>。外側のSQLで<c>sessions</c>の別名を<c>s</c>にして使う。</summary>
    /// <remarks>
    /// 1本に決めないと結合したときに行が増えて同じマッチを2回数えてしまう。確度の高い順に選ぶ。同じなら<c>replay_id</c>の小さい方にする。走査の紐付けがあれば必ず選ばれる。
    /// 統計（<c>StatsLeafQuery</c>）にも同じSQLがある。変えるときは両方を直す。
    /// </remarks>
    public const string PrimaryReplaySql =
        "(SELECT x.replay_id FROM session_replays x WHERE x.session_id = s.session_id"
        + " ORDER BY x.link_confidence DESC, x.replay_id LIMIT 1)";

    /// <summary>推測の紐付けだけを外したことを知らせる文。</summary>
    public static string UnlinkedLine(IReadOnlyList<long> sessionIds) =>
        "推測で紐付いていたマッチ" + PyList(sessionIds)
        + "は同じ試合と確かめられないので、記録は残して紐付けだけを外しました";

    /// <summary>ほかのリプレイにも紐付いているマッチを残したことを知らせる文。</summary>
    public static string KeptLine(IReadOnlyList<long> kept) =>
        "古いマッチ" + PyList(kept) + "は別のリプレイにも紐づくので残しました";

    /// <summary>番号の一覧を<c>[7, 9]</c>の形にする。</summary>
    public static string PyList(IReadOnlyList<long> values) =>
        "[" + string.Join(", ", values.Select(v => v.ToString(CultureInfo.InvariantCulture))) + "]";

    /// <summary>番号を小さい順に<c>7, 9</c>の形で並べる。</summary>
    public static string JoinSorted(IReadOnlyList<long> values) =>
        string.Join(", ", values.Order().Select(v => v.ToString(CultureInfo.InvariantCulture)));
}
