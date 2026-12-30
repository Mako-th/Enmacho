using Microsoft.Data.Sqlite;

namespace TH09.Record;

/// <summary>リプレイにHiganRToolのネット対戦の印があるかを調べる。</summary>
/// <remarks>HiganRToolのリプレイも<c>replays.source</c>は<c>Game</c>なのでHiganRToolのネット対戦かどうかはこの印でしか分からない。</remarks>
public static class ReplayMarkNet
{
    /// <summary>印があれば真になるSQLの式を返す。</summary>
    /// <param name="replayIdExpr"><c>replay_id</c>を表すSQLの式（列名やパラメーターの名前）。そのままSQLに埋め込む。</param>
    public static string ExistsSql(string replayIdExpr)
        => "EXISTS(SELECT 1 FROM " + TH09.Generated.DbColumns.ReplayMarks.Table + " mk WHERE mk."
           + TH09.Generated.DbColumns.ReplayMarks.ReplayId + " = " + replayIdExpr + " AND mk."
           + TH09.Generated.DbColumns.ReplayMarks.Status + " = '" + ReplayMarkFacts.StatusNet + "')";

    public static bool IsMarked(SqliteConnection c, long replayId)
    {
        ArgumentNullException.ThrowIfNull(c);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT " + ExistsSql("$0");
        cmd.Parameters.AddWithValue("$0", replayId);
        return Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) != 0;
    }
}
