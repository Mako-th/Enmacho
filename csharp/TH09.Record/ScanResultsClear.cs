using System.Globalization;
using Microsoft.Data.Sqlite;

using Cols = TH09.Generated.DbColumns;

namespace TH09.Record;

/// <summary>走査の結果だけ、または本体DB全体を空にする（<c>--run reset-scans</c> / <c>--run reset-all</c>）。</summary>
/// <remarks>
/// どちらもマッチを<see cref="SessionDelete.Run"/>で消し、走査の作業履歴（<c>replay_scan_jobs</c> / <c>replay_scan_items</c>）を全部消す。
/// reset-scans: 走査で作ったマッチだけを消す。実プレイの記録とリプレイの登録は残る。消したマッチの分はLayer 0からも消す
/// reset-all: すべてのマッチとリプレイの登録を消す。走査の後で<c>Layer0Swap</c>が新しいLayer 0に入れ替えるのでLayer 0には触らない
/// 元に戻せないので<see cref="Count"/>で数えて<see cref="Describe"/>の行を見せてから<see cref="Run"/>を呼ぶ。
/// </remarks>
public static class ScanResultsClear
{
    /// <summary>消すマッチと、消す行の数。<see cref="Run"/>は対象を選び直さずこの内容で消す。</summary>
    /// <param name="SessionIds">消すマッチ。</param>
    /// <param name="All"><c>true</c> = reset-all、<c>false</c> = reset-scans。</param>
    /// <param name="ReplayRows"><c>replays</c>の行数。reset-scansでは消さないので0。</param>
    /// <param name="ReplayPathRows"><c>replay_paths</c>の行数。reset-scansでは消さないので0。</param>
    public sealed record Counts(IReadOnlyList<long> SessionIds, bool All, long JobRows, long ItemRows,
                                long ReplayRows, long ReplayPathRows);

    /// <summary>消す対象を数える。DBには書き込まない。</summary>
    /// <param name="all"><c>true</c> = reset-all、<c>false</c> = reset-scans。</param>
    public static Counts Count(SqliteConnection c, bool all)
    {
        ArgumentNullException.ThrowIfNull(c);
        var ids = all
            ? AllSessionIds(c)
            : SessionProtection.Scanned(c).ReplayBySession.Keys.Union(UnverifiedScanSessions(c)).Order().ToArray();
        return new Counts(ids, all,
                          RowCount(c, Cols.ReplayScanJobs.Table),
                          RowCount(c, Cols.ReplayScanItems.Table),
                          all ? RowCount(c, Cols.Replays.Table) : 0,
                          all ? RowCount(c, Cols.ReplayPaths.Table) : 0);
    }

    /// <summary>何をどれだけ消すかを利用者に示す1行。</summary>
    public static string Describe(Counts n)
    {
        ArgumentNullException.ThrowIfNull(n);
        var head = n.All ? "実プレイも含め全マッチ" : "走査由来のマッチ";
        var line = "空にします: " + head + N(n.SessionIds.Count) + "本 / 作業履歴"
                 + N(n.JobRows + n.ItemRows) + "件（" + Cols.ReplayScanJobs.Table + " " + N(n.JobRows)
                 + " / " + Cols.ReplayScanItems.Table + " " + N(n.ItemRows) + "）";
        if (n.All)
        {
            line += " / 登録" + N(n.ReplayRows + n.ReplayPathRows) + "件（"
                  + Cols.Replays.Table + " " + N(n.ReplayRows) + " / "
                  + Cols.ReplayPaths.Table + " " + N(n.ReplayPathRows) + "）";
        }
        return line;
    }

    /// <summary>実際に空にする。</summary>
    /// <remarks>
    /// 本体DBの削除は1つのトランザクションで行う。途中で失敗するとマッチも作業履歴も登録も全部残る。マッチだけが消えて作業履歴が残るなどの中途半端な形にしないため。
    /// Layer 0は別のDBなので先に消してコミットする。本体DBで失敗してもマッチの行が残るので、もう一度実行すれば消し終えられる。
    /// </remarks>
    /// <param name="c">書き込める本体DBの接続。書き手のロックを持ってから呼ぶ。</param>
    /// <param name="layer0Path">reset-scansでは現在のLayer 0を渡す。reset-allでは<c>null</c>を渡す。</param>
    public static SessionDeleteResult Run(SqliteConnection c, Counts n, string? layer0Path,
                                          Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(n);
        return SessionDelete.Run(c, n.SessionIds, layer0Path, log, alsoInTransaction: tx =>
        {
            Exec(c, tx, "DELETE FROM " + Cols.ReplayScanItems.Table);
            Exec(c, tx, "DELETE FROM " + Cols.ReplayScanJobs.Table);
            if (n.All)
            {
                // replaysを参照する表から先に消す。残すと参照先のない行になる
                Exec(c, tx, "DELETE FROM " + Cols.ReplayMarkRounds.Table);
                Exec(c, tx, "DELETE FROM " + Cols.ReplayMarks.Table);
                Exec(c, tx, "DELETE FROM " + Cols.ReplayPaths.Table);
                Exec(c, tx, "DELETE FROM " + Cols.Replays.Table);
            }
        });
    }

    /// <summary>走査が作ったマッチのうち、リプレイへの正式な紐付けがないもの（突合がずれた・途中で終わったなど）。</summary>
    /// <remarks>
    /// 更新時刻から推測した紐付け（<see cref="ReplayRegistrar.MtimeLinkMethod"/>）しかないマッチも含む。
    /// 作業履歴に載るのは走査が作ったマッチだけなので実プレイの記録は選ばれない。作業履歴を消すと見分けられなくなるので先に調べる。
    /// </remarks>
    private static IReadOnlyList<long> UnverifiedScanSessions(SqliteConnection c)
    {
        var ids = new List<long>();
        using var cmd = c.CreateCommand();
        cmd.CommandText =
            $"SELECT DISTINCT i.{Cols.ReplayScanItems.SessionId} FROM {Cols.ReplayScanItems.Table} i"
            + $" JOIN {Cols.Sessions.Table} s ON s.{Cols.Sessions.SessionId}=i.{Cols.ReplayScanItems.SessionId}"
            + $" WHERE NOT EXISTS(SELECT 1 FROM {Cols.SessionReplays.Table} l"
            + $" WHERE l.{Cols.SessionReplays.SessionId}=i.{Cols.ReplayScanItems.SessionId}"
            + $" AND l.{Cols.SessionReplays.LinkMethod} IS NOT $0)";
        cmd.Parameters.AddWithValue("$0", ReplayRegistrar.MtimeLinkMethod);
        using var r = cmd.ExecuteReader();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    private static IReadOnlyList<long> AllSessionIds(SqliteConnection c)
    {
        var ids = new List<long>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT " + Cols.Sessions.SessionId + " FROM " + Cols.Sessions.Table
                         + " ORDER BY " + Cols.Sessions.SessionId;
        using var r = cmd.ExecuteReader();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    private static long RowCount(SqliteConnection c, string table)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM " + table;
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void Exec(SqliteConnection c, SqliteTransaction tx, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);
}
