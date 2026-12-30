using System.Globalization;
using Microsoft.Data.Sqlite;
using TH09.Record.Generated;

using Cols = TH09.Generated.DbColumns;

namespace TH09.Record;

/// <summary>リプレイを記録から外した結果。</summary>
/// <param name="Requested">渡された<c>replay_id</c>。重複は除いてある。</param>
/// <param name="Missing"><c>replays</c>に行がなかった<c>replay_id</c>。これらには何もしていない。</param>
/// <param name="ScanSessions">走査で作ったマッチを消した結果。</param>
/// <param name="SharedSessionsKept">走査で作ったマッチのうち消さなかったもの。渡されていない別のリプレイにも走査の紐付けがある。走査のマッチとリプレイは1対1なのでふつうは空。</param>
/// <param name="GuessedLinksDetached">マッチを残して紐付けだけを外した行数。更新時刻からの推測で付けた紐付けのほか、<paramref name="SharedSessionsKept"/>の紐付けも含む。</param>
/// <param name="ScanItemRows">消した走査の作業履歴（<c>replay_scan_items</c>）の行数。</param>
/// <param name="MarkRows">消したHiganRToolの印（<c>replay_marks</c>）の行数。</param>
public sealed record ReplayDeleteResult(
    IReadOnlyList<long> Requested, IReadOnlyList<long> Missing,
    SessionDeleteResult ScanSessions, IReadOnlyList<long> SharedSessionsKept,
    int GuessedLinksDetached, int ScanItemRows, int PathRows, int ReplayRows, int MarkRows = 0);

/// <summary>リプレイを記録から外す。<c>.rpy</c>のファイルは消さない。</summary>
/// <remarks>
/// 1. 走査で作ったマッチを<see cref="SessionDelete.Run"/>でLayer 0のデータごと消す。失敗すると例外になり2には進まない
/// 2. HiganRToolの印・走査の作業履歴・紐付け・置き場所・<c>replays</c>の行を1つのトランザクションで消す
/// 実プレイのマッチは更新時刻から推測して紐付けただけなので消さずに紐付けを外す。
/// 走査の作業履歴（<c>replay_scan_items</c>）も消すのは<c>replay_id</c>が再利用されるため。最大の番号を消すと次に登録したリプレイが同じ番号になり、残った履歴がそのリプレイのものに見える。列が<c>NOT NULL</c>なのでNULLにはできない。
/// 「以後も登録しない」の設定（<c>excluded_replays</c>）はここでは書かない。呼び出し元が先に保存し、保存できたときだけここを呼ぶ。
/// </remarks>
public static class ReplayDelete
{
    /// <summary>リプレイを記録から外す。</summary>
    /// <param name="c">書き込める本体DBの接続。中でトランザクションを開くのでトランザクションの途中の接続は渡さない。</param>
    /// <param name="layer0Path">Layer 0のDB。<c>null</c>ならLayer 0を持たない構成とみなす。</param>
    /// <exception cref="InvalidOperationException">Layer 0の形が違う。本体DBからは何も消していない。</exception>
    public static ReplayDeleteResult Run(SqliteConnection c, IReadOnlyList<long> replayIds, string? layer0Path,
                                         Action<string>? log = null)
        => Core(c, replayIds, layer0Path, log, scanOnly: false);

    /// <summary>走査で作ったマッチと走査の作業履歴だけを消す。リプレイの登録・置き場所・印・推測の紐付けは残す。</summary>
    /// <remarks>
    /// 修復したコピーがある元のリプレイ（<see cref="FixedCopies"/>）に使う。同じ試合が元とコピーの両方で数えられないように元の走査の記録を消す。
    /// 結果の<c>GuessedLinksDetached</c> / <c>PathRows</c> / <c>ReplayRows</c> / <c>MarkRows</c>は常に0。
    /// </remarks>
    public static ReplayDeleteResult RunScanOnly(SqliteConnection c, IReadOnlyList<long> replayIds,
                                                 string? layer0Path, Action<string>? log = null)
        => Core(c, replayIds, layer0Path, log, scanOnly: true);

    private static ReplayDeleteResult Core(SqliteConnection c, IReadOnlyList<long> replayIds, string? layer0Path,
                                           Action<string>? log, bool scanOnly)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(replayIds);
        var say = log ?? (_ => { });
        var requested = replayIds.Distinct().ToList();
        var noSessions = new SessionDeleteResult([], 0, 0, false, [], [], []);
        if (requested.Count == 0)
            return new ReplayDeleteResult([], [], noSessions, [], 0, 0, 0, 0);

        var existing = Existing(c, requested);
        var missing = requested.Where(x => !existing.Contains(x)).ToList();
        if (missing.Count > 0)
            say("[DB] 記録から外す対象のうち、行が無かったreplay_idが" + missing.Count + "件あります: "
                + ScanLink.PyList(missing));
        var target = requested.Where(existing.Contains).ToList();
        if (target.Count == 0)
            return new ReplayDeleteResult(requested, missing, noSessions, [], 0, 0, 0, 0);

        // マッチを消すと紐付けの行も消えるので先に調べる
        var (scanSessions, shared) = ScanOnlySessions(c, target);

        var sessionResult = scanSessions.Count > 0
            ? SessionDelete.Run(c, scanSessions, layer0Path, say)
            : noSessions;

        // replaysを外部キーで参照している表から先に消す
        int items, links, paths, replays, marks;
        using (var tx = c.BeginTransaction())
        {
            var slots = Slots(target);
            if (scanOnly)
            {
                items = Exec(c, tx, $"DELETE FROM {Cols.ReplayScanItems.Table}"
                                    + $" WHERE {Cols.ReplayScanItems.ReplayId} IN ({slots})", target);
                tx.Commit();
                return new ReplayDeleteResult(requested, missing, sessionResult, shared, 0, items, 0, 0, 0);
            }
            Exec(c, tx, $"DELETE FROM {Cols.ReplayMarkRounds.Table}"
                        + $" WHERE {Cols.ReplayMarkRounds.ReplayId} IN ({slots})", target);
            marks = Exec(c, tx, $"DELETE FROM {Cols.ReplayMarks.Table}"
                                + $" WHERE {Cols.ReplayMarks.ReplayId} IN ({slots})", target);
            items = Exec(c, tx, $"DELETE FROM {Cols.ReplayScanItems.Table}"
                                + $" WHERE {Cols.ReplayScanItems.ReplayId} IN ({slots})", target);
            links = Exec(c, tx, $"DELETE FROM {Cols.SessionReplays.Table}"
                                + $" WHERE {Cols.SessionReplays.ReplayId} IN ({slots})", target);
            paths = Exec(c, tx, $"DELETE FROM {Cols.ReplayPaths.Table}"
                                + $" WHERE {Cols.ReplayPaths.ReplayId} IN ({slots})", target);
            replays = Exec(c, tx, $"DELETE FROM {Cols.Replays.Table}"
                                  + $" WHERE {Cols.Replays.ReplayId} IN ({slots})", target);
            tx.Commit();
        }
        if (shared.Count > 0)
            say("[DB] 注意: 他のリプレイにも走査の紐付きがあるので、マッチ" + ScanLink.PyList(shared)
                + "は消さずに紐付きだけ外しました");
        // 消したマッチの紐付けはSessionDelete.Runが先に消しているのでlinksには入らない
        return new ReplayDeleteResult(requested, missing, sessionResult, shared, links, items, paths, replays, marks);
    }

    private static HashSet<long> Existing(SqliteConnection c, IReadOnlyList<long> ids)
    {
        var found = new HashSet<long>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {Cols.Replays.ReplayId} FROM {Cols.Replays.Table}"
                        + $" WHERE {Cols.Replays.ReplayId} IN ({Slots(ids)})";
        Bind(cmd, ids);
        using var r = cmd.ExecuteReader();
        while (r.Read()) found.Add(r.GetInt64(0));
        return found;
    }

    /// <summary>渡されたリプレイから走査で作ったマッチを、消すものと残すものに分ける。</summary>
    internal static (List<long> Delete, List<long> Shared) ScanOnlySessions(
        SqliteConnection c, IReadOnlyList<long> ids)
    {
        var sessions = new List<long>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = $"SELECT DISTINCT {Cols.SessionReplays.SessionId} FROM {Cols.SessionReplays.Table}"
                            + $" WHERE {Cols.SessionReplays.LinkMethod}=$m"
                            + $" AND {Cols.SessionReplays.ReplayId} IN ({Slots(ids)})"
                            + $" ORDER BY {Cols.SessionReplays.SessionId}";
            cmd.Parameters.AddWithValue("$m", RecordLabels.ScanLinkMethod);
            Bind(cmd, ids);
            using var r = cmd.ExecuteReader();
            while (r.Read()) sessions.Add(r.GetInt64(0));
        }
        var del = new List<long>();
        var shared = new List<long>();
        foreach (var sid in sessions)
        {
            // 渡されていない別のリプレイにも走査の紐付けがあれば残す
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM {Cols.SessionReplays.Table}"
                            + $" WHERE {Cols.SessionReplays.SessionId}=$s AND {Cols.SessionReplays.LinkMethod}=$m"
                            + $" AND {Cols.SessionReplays.ReplayId} NOT IN ({Slots(ids)})";
            cmd.Parameters.AddWithValue("$s", sid);
            cmd.Parameters.AddWithValue("$m", RecordLabels.ScanLinkMethod);
            Bind(cmd, ids);
            (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) == 0 ? del : shared).Add(sid);
        }
        return (del, shared);
    }

    private static string Slots(IReadOnlyList<long> ids)
        => string.Join(",", ids.Select((_, i) => "$i" + i.ToString(CultureInfo.InvariantCulture)));

    private static void Bind(SqliteCommand cmd, IReadOnlyList<long> ids)
    {
        for (var i = 0; i < ids.Count; i++)
            cmd.Parameters.AddWithValue("$i" + i.ToString(CultureInfo.InvariantCulture), ids[i]);
    }

    private static int Exec(SqliteConnection c, SqliteTransaction tx, string sql, IReadOnlyList<long> ids)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        Bind(cmd, ids);
        return cmd.ExecuteNonQuery();
    }
}
