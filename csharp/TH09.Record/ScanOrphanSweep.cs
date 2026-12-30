using System.Globalization;
using Microsoft.Data.Sqlite;

using Cols = TH09.Generated.DbColumns;

namespace TH09.Record;

/// <summary>走査が残した、どのリプレイにも紐付いていない古いマッチを消す。途中で切れたマッチの紐付けも外す。</summary>
/// <remarks>
/// 突合が通らなかったマッチはリプレイに紐付けないので走査し直すたびに紐付けのないマッチが増える。
/// 消すのは次の全部に当てはまるマッチだけ。監視の記録は消さない。
/// 1. 走査が作った（<c>replay_scan_items</c>にある）
/// 2. どのリプレイにも紐付いていない
/// 3. 同じリプレイの基準のマッチより古い。基準は走査で紐付いた最新のマッチ。なければ突合が通らなかった最新のマッチ
/// 突合が通らなかったリプレイも走査済みとして扱う（<see cref="MismatchDone"/>）。そのために紐付けを作ることはしない。作ると統計や履歴が中身の違うマッチをそのリプレイの記録として扱う。
/// </remarks>
public static class ScanOrphanSweep
{
    /// <summary>正常に終わったマッチの<c>sessions.status</c>。</summary>
    public const string CompletedStatus = "completed";

    /// <summary>掃除の計画。</summary>
    /// <param name="Unlink">外す紐付け。走査で付けた紐付けのうちマッチが正常に終わっていないもの。</param>
    /// <param name="OrphanSessionIds">消すマッチ（昇順）。</param>
    public sealed record Plan(IReadOnlyList<(long SessionId, long ReplayId)> Unlink,
                              IReadOnlyList<long> OrphanSessionIds)
    {
        public bool Empty => Unlink.Count == 0 && OrphanSessionIds.Count == 0;
    }

    /// <summary>掃除の結果。</summary>
    public sealed record Result(int Unlinked, SessionDeleteResult Deleted);

    /// <summary>最後まで記録できたが突合が通らなかった走査があり、そのマッチが残っているかどうか。残っていれば走査済みとして扱う。</summary>
    /// <remarks>
    /// マッチを消すと<c>replay_scan_items.session_id</c>が<c>NULL</c>になる。履歴からマッチを消したリプレイをまた走査できるよう<c>NULL</c>の行は数えない。
    /// この掃除は基準のマッチを残すので掃除をしても結果は変わらない。
    /// </remarks>
    public static bool MismatchDone(SqliteConnection c, long replayId)
    {
        ArgumentNullException.ThrowIfNull(c);
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT 1 FROM {Cols.ReplayScanItems.Table}"
                        + $" WHERE {Cols.ReplayScanItems.ReplayId}=$0"
                        + $" AND {Cols.ReplayScanItems.Status}=$1"
                        + $" AND {Cols.ReplayScanItems.VerifyStatus}=$2"
                        + $" AND {Cols.ReplayScanItems.SessionId} IS NOT NULL LIMIT 1";
        cmd.Parameters.AddWithValue("$0", replayId);
        cmd.Parameters.AddWithValue("$1", CaptureStatus.Captured);
        cmd.Parameters.AddWithValue("$2", VerifySession.StatusMismatch);
        return cmd.ExecuteScalar() is not null;
    }

    /// <summary>掃除の計画を作る。DBは変えない。</summary>
    public static Plan MakePlan(SqliteConnection c)
    {
        ArgumentNullException.ThrowIfNull(c);
        // 1. 外す紐付け
        var unlink = new List<(long, long)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = $"SELECT sr.{Cols.SessionReplays.SessionId},sr.{Cols.SessionReplays.ReplayId}"
                            + $" FROM {Cols.SessionReplays.Table} sr"
                            + $" JOIN {Cols.Sessions.Table} s ON s.{Cols.Sessions.SessionId}=sr.{Cols.SessionReplays.SessionId}"
                            + $" WHERE sr.{Cols.SessionReplays.LinkMethod}=$0"
                            + $" AND COALESCE(s.{Cols.Sessions.Status},'')<>$1"
                            + $" ORDER BY sr.{Cols.SessionReplays.SessionId}";
            cmd.Parameters.AddWithValue("$0", ScanLink.Method);
            cmd.Parameters.AddWithValue("$1", CompletedStatus);
            using var r = cmd.ExecuteReader();
            while (r.Read()) unlink.Add((r.GetInt64(0), r.GetInt64(1)));
        }
        var unlinking = unlink.ToHashSet();

        // 2. 1の紐付けを外した後に残る紐付け
        var linkedSessions = new HashSet<long>();
        var scanLinkedMax = new Dictionary<long, long>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = $"SELECT {Cols.SessionReplays.SessionId},{Cols.SessionReplays.ReplayId},"
                            + $"{Cols.SessionReplays.LinkMethod} FROM {Cols.SessionReplays.Table}";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var sid = r.GetInt64(0);
                var rid = r.GetInt64(1);
                if (unlinking.Contains((sid, rid))) continue;
                linkedSessions.Add(sid);
                if (!r.IsDBNull(2) && string.Equals(r.GetString(2), ScanLink.Method, StringComparison.Ordinal))
                    scanLinkedMax[rid] = scanLinkedMax.TryGetValue(rid, out var m) ? Math.Max(m, sid) : sid;
            }
        }

        // 3. 走査が作って今も残っているマッチ
        var items = new List<(long ReplayId, long SessionId, bool MismatchCaptured)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = $"SELECT i.{Cols.ReplayScanItems.ReplayId},i.{Cols.ReplayScanItems.SessionId},"
                            + $"i.{Cols.ReplayScanItems.Status},i.{Cols.ReplayScanItems.VerifyStatus}"
                            + $" FROM {Cols.ReplayScanItems.Table} i"
                            + $" JOIN {Cols.Sessions.Table} s ON s.{Cols.Sessions.SessionId}=i.{Cols.ReplayScanItems.SessionId}"
                            + $" WHERE i.{Cols.ReplayScanItems.SessionId} IS NOT NULL";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var captured = !r.IsDBNull(2)
                               && string.Equals(r.GetString(2), CaptureStatus.Captured, StringComparison.Ordinal);
                var mismatch = !r.IsDBNull(3)
                               && string.Equals(r.GetString(3), VerifySession.StatusMismatch, StringComparison.Ordinal);
                items.Add((r.GetInt64(0), r.GetInt64(1), captured && mismatch));
            }
        }

        // 4. リプレイごとに基準のマッチを決め、それより古いマッチを選ぶ
        var mismatchMax = new Dictionary<long, long>();
        foreach (var (rid, sid, mismatchCaptured) in items)
        {
            if (!mismatchCaptured) continue;
            mismatchMax[rid] = mismatchMax.TryGetValue(rid, out var m) ? Math.Max(m, sid) : sid;
        }
        var orphans = new SortedSet<long>();
        foreach (var (rid, sid, _) in items)
        {
            if (linkedSessions.Contains(sid)) continue;
            long anchor;
            if (scanLinkedMax.TryGetValue(rid, out var linked)) anchor = linked;
            else if (mismatchMax.TryGetValue(rid, out var mm)) anchor = mm;
            else continue;
            if (sid < anchor) orphans.Add(sid);
        }
        return new Plan(unlink, [.. orphans]);
    }

    /// <summary>計画のとおりに紐付けを外してからマッチを消す。</summary>
    /// <param name="c">書き込める本体DB。書き込みのロックを持っている間に呼ぶ。</param>
    /// <param name="layer0Path">Layer 0のDB。<c>null</c>なら本体DBだけから消す（<see cref="SessionDelete.Run"/>と同じ）。</param>
    public static Result Run(SqliteConnection c, Plan plan, string? layer0Path, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(plan);
        var unlinked = 0;
        foreach (var (sid, rid) in plan.Unlink)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"DELETE FROM {Cols.SessionReplays.Table}"
                            + $" WHERE {Cols.SessionReplays.SessionId}=$0 AND {Cols.SessionReplays.ReplayId}=$1"
                            + $" AND {Cols.SessionReplays.LinkMethod}=$2";
            cmd.Parameters.AddWithValue("$0", sid);
            cmd.Parameters.AddWithValue("$1", rid);
            cmd.Parameters.AddWithValue("$2", ScanLink.Method);
            unlinked += cmd.ExecuteNonQuery();
        }
        var deleted = SessionDelete.Run(c, plan.OrphanSessionIds, layer0Path, log);
        return new Result(unlinked, deleted);
    }

    /// <summary>結果を知らせる文。元に戻せない操作なので0本でも表示する。</summary>
    public static string Describe(Result r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return "走査の掃除: 紐付けの無い古いマッチを" + N(r.Deleted.Deleted.Count)
               + "本消し（Layer 0の" + N(r.Deleted.Layer0Rows) + "行）、途中で切れたマッチの紐付けを"
               + N(r.Unlinked) + "本外しました";
    }

    private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);
}
