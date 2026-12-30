using System.Globalization;
using System.Text;
using TH09.Record.Generated;

namespace TH09.Record;

/// <summary><see cref="RoundMetrics"/>の結果をTSVで出力する診断。Layer 0と本体DBは読むだけで<c>round_metrics</c>には書かない。</summary>
/// <remarks>
/// 1行が1ラウンド。列は<c>session_id</c>・<c>round_record_id</c>・<see cref="RecordLabels.RoundMetricsColumns"/>の列。
/// <c>NULL</c>は空の文字列にし、0は<c>0</c>と書く。
/// </remarks>
public static class RoundMetricsDump
{
    public const string Flag = "--dump-round-metrics";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <param name="w">TSVの出力先。集計した数と見送ったマッチは標準エラーに書く。</param>
    /// <param name="onlySession">このマッチだけを出力する。<c>null</c>なら全部。</param>
    /// <returns>0 = 1行以上出力した、1 = 1行も出力できなかったか本体DBを開けない。</returns>
    public static int Run(TextWriter w, string dbPath, string layer0Path, long? onlySession)
    {
        ArgumentNullException.ThrowIfNull(w);
        using var db = RecordDb.OpenReadOnly(dbPath);
        if (db is null)
        {
            Console.Error.WriteLine("本体DBを読み取り専用で開けません: " + dbPath);
            return 1;
        }
        using var layer0 = TickReplay.OpenLayer0(layer0Path);
        var sessions = onlySession is { } only ? [only] : TickReplay.Sessions(layer0);

        var rowsOut = 0;
        var sessionsOk = 0;
        var dupTotal = 0;
        var unmatchedTotal = 0;
        var skipped = new List<(long SessionId, string Why)>();

        foreach (var sid in sessions)
        {
            var (data, why) = RoundRanges.LoadColumns(layer0, sid);
            if (data is null)
            {
                skipped.Add((sid, why ?? "?"));
                continue;
            }
            sessionsOk++;
            var (idMap, dup) = RoundMetrics.RoundIdMap(db.Connection, sid);
            dupTotal += dup;
            var ranges = RoundRanges.Compute(data);
            // 本体DBにラウンドの行がないマッチ（Layer 0にだけ残っているものなど）は飛ばす
            if (idMap.Count == 0)
            {
                unmatchedTotal += ranges.Count;
                continue;
            }
            foreach (var (key, parts) in ranges.OrderBy(t => t.Parts[0].Start))
            {
                if (!idMap.TryGetValue(key, out var rid))
                {
                    unmatchedTotal++;
                    continue;
                }
                var values = RoundMetrics.BuildRowValues(data, parts);
                WriteRow(w, sid, rid, values);
                rowsOut++;
            }
        }

        foreach (var (sid, why) in skipped)
            Console.Error.WriteLine("session=" + Num(sid) + "を見送り: " + why);
        Console.Error.WriteLine("母数: " + Num(sessions.Count) + "マッチのうち"
                                + Num(sessionsOk) + "マッチから" + Num(rowsOut) + "行"
                                + "（重複round_id " + Num(dupTotal) + "件 / roundsに無い区間"
                                + Num(unmatchedTotal) + "件）");
        return rowsOut > 0 ? 0 : 1;
    }

    private static void WriteRow(TextWriter w, long sessionId, long roundRecordId,
                                 Dictionary<string, object?> values)
    {
        var sb = new StringBuilder();
        sb.Append(Num(sessionId)).Append('\t').Append(Num(roundRecordId));
        foreach (var name in RecordLabels.RoundMetricsColumns)
        {
            sb.Append('\t').Append(Token(values[name]));
        }
        sb.Append('\n');
        w.Write(sb.ToString());
    }

    /// <summary>値をTSVの文字列にする。実数は読み直すと同じ値になる書式（<c>R</c>）で書く。</summary>
    private static string Token(object? v) => v switch
    {
        null => "",
        long l => l.ToString(Inv),
        double d => d.ToString("R", Inv),
        _ => throw new InvalidOperationException("round_metricsに想定外の型: " + v.GetType()),
    };

    private static string Num(long value) => value.ToString(Inv);
}
