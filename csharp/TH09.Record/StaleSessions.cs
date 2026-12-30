using System.Globalization;
using Microsoft.Data.Sqlite;

namespace TH09.Record;

/// <summary>前の書き手が閉じずに終わったマッチ（<c>sessions.status</c>が<c>running</c>）を閉じる。</summary>
/// <remarks>
/// 書き手のロックを取った直後にだけ呼ぶ。ほかに書いているプロセスがないので、残っている<c>running</c>は強制終了などで閉じられなかったマッチだと分かる。
/// ロックなしで呼ぶと監視が記録中のマッチを閉じてしまう。同じプロセスが<see cref="ScanLedger"/>を2回目以降に開くときも、最初に開いた側が記録中かもしれないので呼ばない。
/// 閉じるときの状態は<see cref="CaptureLoop"/>が予期しない終わり方をしたときと同じにする（<see cref="CaptureStatus.Fallback"/>）。
/// 走査の台帳（<c>replay_scan_jobs</c>・<c>replay_scan_items</c>）の<c>running</c>は別の意味なので変えない。
/// </remarks>
public static class StaleSessions
{
    /// <summary>残っている<c>running</c>のマッチをすべて閉じ、その<c>session_id</c>を返す。</summary>
    /// <remarks>DBのエラーで閉じられなければ警告を出して空を返す。片付けに失敗しただけで監視を始められなくなるのを避けるため。残ったマッチは次に書き手が開いたときに閉じる。</remarks>
    public static IReadOnlyList<long> CloseAll(SqliteConnection conn, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(conn);
        try
        {
            var ids = RunningIds(conn);
            if (ids.Count == 0) return ids;
            var (reason, sessionStatus) = CaptureStatus.Fallback;
            // 途中で失敗したときにマッチだけが閉じてラウンドがrunningのまま残らないようにまとめて確定する
            using (var tx = conn.BeginTransaction())
            {
                foreach (var id in ids)
                {
                    var endedAt = LastWrittenAt(conn, tx, id);
                    Exec(conn, tx, "UPDATE rounds SET ended_at=COALESCE(ended_at,$0),status=$1"
                                   + " WHERE session_id=$2 AND status='running'", endedAt, reason, id);
                    Exec(conn, tx, "UPDATE stages SET ended_at=COALESCE(ended_at,$0),status=$1"
                                   + " WHERE session_id=$2 AND status='running'", endedAt, reason, id);
                    Exec(conn, tx, "UPDATE sessions SET ended_at=COALESCE(ended_at,$0),status=$1"
                                   + " WHERE session_id=$2 AND status='running'", endedAt, sessionStatus, id);
                }
                tx.Commit();
            }
            log?.Invoke(MonitorLines.StaleSessionsClosed(ids));
            return ids;
        }
        catch (SqliteException exc)
        {
            log?.Invoke("警告: " + MonitorLines.StaleSessionsHead + "を閉じられませんでした: "
                        + exc.GetType().Name + ": " + exc.Message);
            return [];
        }
    }

    private static List<long> RunningIds(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT session_id FROM sessions WHERE status='running' ORDER BY session_id";
        using var r = cmd.ExecuteReader();
        var ids = new List<long>();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    // 閉じた時刻は分からないのでそのマッチで最後に書かれた時刻を使う。sessions.started_atは必ずあるので値が返る。
    // 時刻の文字列には秒までのものとミリ秒付きのものがある。同じ秒ならミリ秒付きが後に並ぶので文字列のまま比べられる
    private static string LastWrittenAt(SqliteConnection conn, SqliteTransaction tx, long id)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT MAX(t) FROM ("
                          + "SELECT started_at AS t FROM sessions WHERE session_id=$0"
                          + " UNION ALL SELECT MAX(wall_time) FROM events WHERE session_id=$0"
                          + " UNION ALL SELECT MAX(wall_time) FROM clear_bonuses WHERE session_id=$0"
                          + " UNION ALL SELECT MAX(started_at) FROM stages WHERE session_id=$0"
                          + " UNION ALL SELECT MAX(ended_at) FROM stages WHERE session_id=$0"
                          + " UNION ALL SELECT MAX(started_at) FROM rounds WHERE session_id=$0"
                          + " UNION ALL SELECT MAX(ended_at) FROM rounds WHERE session_id=$0)";
        cmd.Parameters.AddWithValue("$0", id);
        return Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) ?? "";
    }

    private static void Exec(SqliteConnection conn, SqliteTransaction tx, string sql,
                             params object[] args)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++)
            cmd.Parameters.AddWithValue("$" + i.ToString(CultureInfo.InvariantCulture), args[i]);
        cmd.ExecuteNonQuery();
    }
}
