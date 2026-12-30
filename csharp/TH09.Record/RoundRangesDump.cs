using System.Globalization;

namespace TH09.Record;

/// <summary><see cref="RoundRanges"/>の結果をTSVで出力する診断。Layer 0を読むだけ。</summary>
/// <remarks>
/// 1行が1区間。列は<c>session_id / stage_number / round_number / start / end</c>。Matchの<c>stage_number</c>は空欄。
/// 比べやすいよう行の順番は<c>session_id</c>・開始位置・面・ラウンドの順に固定する。
/// </remarks>
public static class RoundRangesDump
{
    public const string Flag = "--dump-round-ranges";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <param name="w">TSVの出力先。集計した数と見送ったマッチは標準エラーに書く。</param>
    /// <param name="onlySession">このマッチだけを出力する。<c>null</c>なら全部。</param>
    /// <returns>0 = 1区間以上出力した、1 = 1区間も作れなかった。</returns>
    public static int Run(TextWriter w, string layer0Path, long? onlySession)
    {
        ArgumentNullException.ThrowIfNull(w);
        using var layer0 = TickReplay.OpenLayer0(layer0Path);
        var sessions = onlySession is { } only ? [only] : TickReplay.Sessions(layer0);

        var entries = new List<RoundRanges.Entry>();
        var skipped = new List<(long SessionId, string Why)>();
        foreach (var s in sessions)
        {
            var (data, why) = RoundRanges.LoadColumns(layer0, s);
            if (data is null)
            {
                skipped.Add((s, why ?? "?"));
                continue;
            }
            entries.AddRange(RoundRanges.Flatten(s, RoundRanges.Compute(data)));
        }

        foreach (var e in entries
                 .OrderBy(e => e.SessionId)
                 .ThenBy(e => e.Start)
                 .ThenBy(e => e.StageNumber ?? -1)
                 .ThenBy(e => e.RoundNumber))
        {
            w.Write(Num(e.SessionId) + "\t" + (e.StageNumber is { } sn ? Num(sn) : "")
                    + "\t" + Num(e.RoundNumber) + "\t" + Num(e.Start) + "\t" + Num(e.Stop) + "\n");
        }

        foreach (var (sid, why) in skipped)
            Console.Error.WriteLine("session=" + Num(sid) + "を見送り: " + why);
        Console.Error.WriteLine("母数: " + Num(sessions.Count) + "マッチのうち"
                                + Num(sessions.Count - skipped.Count) + "マッチから"
                                + Num(entries.Count) + "区間");
        return entries.Count > 0 ? 0 : 1;
    }

    private static string Num(long value) => value.ToString(Inv);
}
