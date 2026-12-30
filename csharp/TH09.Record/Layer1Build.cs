using System.Globalization;
using Microsoft.Data.Sqlite;
using TH09.Generated;
using TH09.Layer0;
using TH09.Record.Generated;

using MetricCols = TH09.Generated.DbColumns.RoundMetrics;
using RoundCols = TH09.Generated.DbColumns.Rounds;

namespace TH09.Record;

/// <summary>Layer 1（ラウンドごとの集計。<c>round_metrics</c>表）をLayer 0から作って本体DBに書く。</summary>
/// <remarks>
/// 集計の式は<see cref="RoundMetrics"/>にある。この型は作り直すラウンドを選んで書き込む。
/// <see cref="Run"/>が接続ではなく<see cref="ScanLedger"/>を受け取るのは監視や走査と同時に本体DBへ書かないため。ロックを取れないと<see cref="ScanLedger"/>は作れない。
/// この型の中でロックを取ってはいけない。同じ名前のロックを2回取ることになり、自分自身とぶつかる。
/// </remarks>
public static class Layer1Build
{
    /// <summary>作り直すラウンドと消す行の一覧。</summary>
    /// <param name="Build"><c>session_id</c>から、そのマッチで作るラウンドの<c>round_record_id</c>への対応。</param>
    /// <param name="Fresh"><c>round_metrics</c>に行がないラウンドの数。</param>
    /// <param name="Stale">行はあるが<c>analysis_version</c>が今のバージョンと違うラウンドの数。</param>
    /// <param name="Orphans"><c>rounds</c>から消えたのに<c>round_metrics</c>に残っている行の<c>round_record_id</c>。</param>
    public sealed record BuildPlan(
        IReadOnlyDictionary<long, List<long>> Build,
        int Fresh,
        int Stale,
        IReadOnlyList<long> Orphans)
    {
        public int Total => Build.Values.Sum(v => v.Count);
    }

    /// <summary><see cref="Run"/>の結果。</summary>
    /// <param name="Sessions">処理したマッチの数。<paramref name="Skipped"/>のマッチも含む。Layer 0を開けなかったときは0。</param>
    /// <param name="Rows">書いた行の数。</param>
    /// <param name="Deleted">消した行の数。</param>
    /// <param name="Fresh"><see cref="BuildPlan"/>の値。実際に書いた行の数ではない。</param>
    /// <param name="Stale"><see cref="BuildPlan"/>の値。実際に書いた行の数ではない。</param>
    /// <param name="Skipped">集計を作れなかったマッチとその理由。</param>
    public sealed record Summary(
        int Sessions,
        int Rows,
        int Deleted,
        int Fresh,
        int Stale,
        IReadOnlyList<(long SessionId, string Why)> Skipped,
        double Seconds);


    /// <summary>作り直すラウンドと消す行を選ぶ。DBには書かない。</summary>
    /// <remarks>
    /// 普段は行がないラウンドと<c>analysis_version</c>が違うラウンドだけを選ぶ。<paramref name="onlySession"/>か<paramref name="rebuildAll"/>を指定するとバージョンが合っているラウンドも選ぶ。
    /// 消す行は<paramref name="onlySession"/>で絞らない。マッチごと消えた後ではどのマッチの行だったか分からないため。
    /// </remarks>
    public static BuildPlan Plan(SqliteConnection main, long? onlySession, bool rebuildAll)
    {
        ArgumentNullException.ThrowIfNull(main);
        var build = new Dictionary<long, List<long>>();
        var fresh = 0;
        var stale = 0;

        using (var cmd = main.CreateCommand())
        {
            cmd.CommandText =
                $"SELECT r.{RoundCols.SessionId},r.{RoundCols.RoundRecordId},"
                + $"m.{MetricCols.RoundRecordId} IS NULL,m.{MetricCols.AnalysisVersion}"
                + $" FROM {RoundCols.Table} r LEFT JOIN {MetricCols.Table} m"
                + $" ON m.{MetricCols.RoundRecordId}=r.{RoundCols.RoundRecordId}"
                + (onlySession is null ? "" : $" WHERE r.{RoundCols.SessionId}=$0")
                + $" ORDER BY r.{RoundCols.SessionId},r.{RoundCols.RoundRecordId}";
            if (onlySession is { } sid) cmd.Parameters.AddWithValue("$0", sid);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var sessionId = r.GetInt64(0);
                var roundId = r.GetInt64(1);
                var isNew = r.GetInt64(2) != 0;
                long? version = r.IsDBNull(3) ? null : r.GetInt64(3);
                if (isNew) fresh++;
                else if (version != RecordLabels.RoundMetricsAnalysisVersion) stale++;
                else if (!rebuildAll && onlySession is null) continue;
                if (!build.TryGetValue(sessionId, out var list)) build[sessionId] = list = [];
                list.Add(roundId);
            }
        }

        var orphans = new List<long>();
        using (var cmd = main.CreateCommand())
        {
            cmd.CommandText =
                $"SELECT {MetricCols.RoundRecordId} FROM {MetricCols.Table}"
                + $" WHERE {MetricCols.RoundRecordId} NOT IN"
                + $" (SELECT {RoundCols.RoundRecordId} FROM {RoundCols.Table})";
            using var r = cmd.ExecuteReader();
            while (r.Read()) orphans.Add(r.GetInt64(0));
        }
        return new BuildPlan(build, fresh, stale, orphans);
    }

    /// <summary><c>round_metrics</c>の列が<see cref="RecordLabels.RoundMetricsColumns"/>と同じ並びかを調べる。スキーマだけを変えて書く側を直し忘れたまま書き込むのを防ぐ。</summary>
    /// <exception cref="InvalidDataException">列の並びが違う。</exception>
    public static void CheckColumns(SqliteConnection main)
    {
        ArgumentNullException.ThrowIfNull(main);
        var have = new List<string>();
        using (var cmd = main.CreateCommand())
        {
            cmd.CommandText = $"PRAGMA table_info({MetricCols.Table})";
            using var r = cmd.ExecuteReader();
            while (r.Read()) have.Add(r.GetString(1));
        }
        var want = new List<string> { MetricCols.RoundRecordId };
        want.AddRange(RecordLabels.RoundMetricsColumns);
        if (have.SequenceEqual(want, StringComparer.Ordinal)) return;
        throw new InvalidDataException(
            "round_metricsの列がツール側の並びと違います。"
            + "\n  DB   : [" + string.Join(", ", have) + "]"
            + "\n  ツール: [" + string.Join(", ", want) + "]");
    }


    /// <summary>1マッチ分の集計を作って保存する。</summary>
    /// <param name="main">本体DB。</param>
    /// <param name="wanted">書くラウンドの<c>round_record_id</c>。<c>null</c> = 全部。</param>
    /// <returns>書いた行の数と集計を作れなかった理由（作れたら<c>null</c>）。</returns>
    public static (int Rows, string? Why) BuildSession(SqliteConnection main, SqliteConnection layer0,
                                                       long sessionId, IReadOnlySet<long>? wanted,
                                                       Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(main);
        ArgumentNullException.ThrowIfNull(layer0);
        ArgumentNullException.ThrowIfNull(log);

        var (data, why) = RoundRanges.LoadColumns(layer0, sessionId);
        if (data is null) return (0, why ?? "?");
        var (idMap, dup) = RoundMetrics.RoundIdMap(main, sessionId);
        if (dup > 0)
            log($"  注意: session={Num(sessionId)} は（面,ラウンド）が重複しています（{Num(dup)}件）。"
                + "先に見つかった方を使います");
        var ranges = RoundRanges.Compute(data);

        var rows = new List<(long RoundId, Dictionary<string, object?> Values)>();
        var unmatched = 0;
        foreach (var (key, parts) in ranges.OrderBy(t => t.Parts[0].Start))
        {
            if (!idMap.TryGetValue(key, out var rid))
            {
                unmatched++;
                continue;
            }
            if (wanted is not null && !wanted.Contains(rid)) continue;
            rows.Add((rid, RoundMetrics.BuildRowValues(data, parts)));
        }
        if (unmatched > 0)
            log($"  注意: session={Num(sessionId)} はLayer 0から切り出した{Num(unmatched)}ラウンドが"
                + " `rounds` に見つかりません");

        WriteRows(main, rows);
        return (rows.Count, null);
    }

    /// <summary>選んだラウンドの集計を作り直し、ラウンドが消えた行を消す。</summary>
    /// <param name="ledger">ロックを取って開いた本体DB。<see cref="ScanLedger.Open"/>か<see cref="ScanLedger.OpenWithSpareLocks"/>で作る。</param>
    /// <param name="layer0Path">Layer 0のDB。なければ集計を作れないことをログに出して戻る。</param>
    /// <param name="onlySession">作り直すマッチの<c>session_id</c>。<c>null</c> = 全マッチから選ぶ。</param>
    /// <param name="rebuildAll">バージョンが合っているラウンドも作り直すか。</param>
    /// <param name="progressSeconds">進み具合をログに出す間隔（秒）。</param>
    public static Summary Run(ScanLedger ledger, string layer0Path, long? onlySession, bool rebuildAll,
                              Action<string> log, double progressSeconds = 1.0)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(log);
        var main = ledger.Connection;

        CheckColumns(main);
        var todo = Plan(main, onlySession, rebuildAll);
        if (todo.Orphans.Count > 0)
        {
            // SessionDeleteがマッチと一緒にround_metricsの行も消すので通常は0件
            DeleteOrphans(main, todo.Orphans);
            log($"孤児{Num(todo.Orphans.Count)}行を消しました（`rounds` に無いround_record_id）");
        }

        var sessions = todo.Build.Keys.Order().ToList();
        var skipped = new List<(long SessionId, string Why)>();
        if (sessions.Count == 0)
        {
            log("作り直すラウンドはありません（増分更新は何もしませんでした）");
            return new Summary(0, 0, todo.Orphans.Count, todo.Fresh, todo.Stale, skipped, 0.0);
        }
        // Layer 0を読めなくても例外にしない。例外にすると呼び出し元の起動処理まで止まるため
        Summary Unreadable(string message, string why)
        {
            log($"{message}（{Num(sessions.Count)}マッチぶんの集計を作れませんでした）");
            foreach (var sid in sessions) skipped.Add((sid, why));
            return new Summary(0, 0, todo.Orphans.Count, todo.Fresh, todo.Stale, skipped, 0.0);
        }
        if (!File.Exists(layer0Path)) return Unreadable($"Layer 0がありません: {layer0Path}", "Layer 0のDBが無い");

        SqliteConnection opened;
        try
        {
            opened = TickReplay.OpenLayer0(layer0Path);
        }
        catch (Layer0OldFormatException ex)
        {
            return Unreadable(ex.Message, Layer0Format.OldFormatMessage);
        }
        using var layer0 = opened;
        var t0 = DateTime.UtcNow;
        var last = t0;
        var doneSessions = 0;
        var doneRows = 0;
        for (var n = 1; n <= sessions.Count; n++)
        {
            var sid = sessions[n - 1];
            var (rows, why) = BuildSession(main, layer0, sid,
                                           todo.Build[sid].ToHashSet(), log);
            doneSessions++;
            doneRows += rows;
            if (why is not null) skipped.Add((sid, why));
            var now = DateTime.UtcNow;
            if ((now - last).TotalSeconds >= progressSeconds || n == sessions.Count)
            {
                // アプリ本体の上段がこの行を読み取って進み具合を表示する。書く側と読む側の形をそろえるためScanProgressLinesで作る
                log(ScanProgressLines.Layer1Progress(n, sessions.Count, doneRows,
                                                     (now - t0).TotalSeconds));
                last = now;
            }
        }
        var seconds = (DateTime.UtcNow - t0).TotalSeconds;
        if (skipped.Count > 0)
            log($"見送り{Num(skipped.Count)}マッチ（Layer 0が無い等）: "
                + string.Join(", ", skipped.Take(5).Select(s => $"({Num(s.SessionId)}, {s.Why})")));
        log($"完了: {Num(doneSessions)}マッチ / {Num(doneRows)}行 / {Secs(seconds)}秒");
        return new Summary(doneSessions, doneRows, todo.Orphans.Count, todo.Fresh, todo.Stale,
                           skipped, seconds);
    }


    /// <summary>作る・作り直す・消す行の数を表示する（<c>--check</c>）。DBには書かない。</summary>
    /// <remarks>ロックを取らないので監視が動いている間も使える。<c>round_metrics</c>表がまだないDBでは<c>rounds</c>の全件を「作る」と表示する。</remarks>
    /// <returns>0 = 数えた、1 = 本体DBを開けない。</returns>
    public static int RunCheck(TextWriter w, string dbPath, long? onlySession, bool rebuildAll)
    {
        ArgumentNullException.ThrowIfNull(w);
        using var db = RecordDb.OpenReadOnly(dbPath);
        if (db is null)
        {
            Console.Error.WriteLine("本体DBを読み取り専用で開けません: " + dbPath);
            return 1;
        }
        var main = db.Connection;
        if (!HasRoundMetrics(main))
        {
            w.WriteLine("round_metricsがまだありません（アプリか本ツールを1回動かすと移行で作られます）");
            w.WriteLine($"  作る{Num(CountRounds(main))}行 / 作り直す0行 / 消す0行");
            return 0;
        }
        var todo = Plan(main, onlySession, rebuildAll);
        w.WriteLine($"analysis_version={Num(RecordLabels.RoundMetricsAnalysisVersion)}");
        w.WriteLine($"  作る       {Num(todo.Fresh)}行（round_metricsに無いラウンド）");
        w.WriteLine($"  作り直す   {Num(todo.Stale)}行（analysis_versionが違うラウンド）");
        w.WriteLine($"  消す       {Num(todo.Orphans.Count)}行（roundsに無い孤児）");
        w.WriteLine($"  書く合計   {Num(todo.Total)}行 / {Num(todo.Build.Count)}マッチ");
        return 0;
    }


    /// <summary>行をまとめて保存する。同じラウンドの行があれば置き換える。</summary>
    /// <remarks>1マッチ分を1つのトランザクションにする。途中で止めても保存し終えたマッチの分は残る。</remarks>
    private static void WriteRows(SqliteConnection main,
                                  List<(long RoundId, Dictionary<string, object?> Values)> rows)
    {
        if (rows.Count == 0) return;
        var names = RecordLabels.RoundMetricsColumns;
        var sql = $"INSERT OR REPLACE INTO {MetricCols.Table}({MetricCols.RoundRecordId},"
                  + string.Join(",", names) + ") VALUES("
                  + string.Join(",", Enumerable.Range(0, names.Length + 1).Select(i => "$" + Num(i)))
                  + ")";
        using var tx = main.BeginTransaction();
        using var cmd = main.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$0", 0L);
        for (var i = 0; i < names.Length; i++) cmd.Parameters.AddWithValue("$" + Num(i + 1), DBNull.Value);
        cmd.Prepare();
        foreach (var (roundId, values) in rows)
        {
            cmd.Parameters[0].Value = roundId;
            for (var i = 0; i < names.Length; i++)
                cmd.Parameters[i + 1].Value = values[names[i]] ?? DBNull.Value;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static void DeleteOrphans(SqliteConnection main, IReadOnlyList<long> orphans)
    {
        using var tx = main.BeginTransaction();
        using var cmd = main.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"DELETE FROM {MetricCols.Table} WHERE {MetricCols.RoundRecordId}=$0";
        cmd.Parameters.AddWithValue("$0", 0L);
        foreach (var id in orphans)
        {
            cmd.Parameters[0].Value = id;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static bool HasRoundMetrics(SqliteConnection main)
    {
        using var cmd = main.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$0";
        cmd.Parameters.AddWithValue("$0", MetricCols.Table);
        return cmd.ExecuteScalar() is not null;
    }

    private static long CountRounds(SqliteConnection main)
    {
        using var cmd = main.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {RoundCols.Table}";
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static string Num(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Secs(double value) => value.ToString("F1", CultureInfo.InvariantCulture);
}
