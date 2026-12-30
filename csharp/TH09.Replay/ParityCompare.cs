using System.Text;
using System.Text.Json;

namespace TH09.Replay;

/// <summary>同じリプレイを基準の実装（Python）とこの実装（C#）で復号した結果のJSONLを比べる。</summary>
/// <remarks>
/// 鍵の並び順の違いは無視する。片方にしかない鍵は不一致にする。
/// 数値は書かれた文字のまま比べる。<c>10</c>と<c>10.0</c>も不一致になる。
/// 文字列はエスケープを戻してから比べる。基準側はASCII以外を<c>\uXXXX</c>で書くため。
/// <c>error</c>の値は比べない。例外の文は実装ごとに違うため。鍵の有無は比べるので片方だけが復号に失敗したリプレイは不一致になる。
/// 比べた本数が0なら合格にしない。
/// </remarks>
public static class ParityCompare
{
    // 有無だけを比べて値は比べない鍵
    private static readonly string[] IgnoredValueKeys = ["error"];

    public sealed class Report
    {
        public int Total;
        public int Matched;
        // decoded_sha256（復号後のバイト列のハッシュ）を比べた本数と一致した本数。基準側にハッシュがない（復号できなかった）リプレイは数えない。0なら比べていない
        public int DecodedCompared;
        public int DecodedMatched;
        public readonly List<string> Problems = [];
        public bool Ok => Total > 0 && Matched == Total && Problems.Count == 0;
    }

    /// <summary>2つのJSONLファイルを突き合わせる。</summary>
    public static Report CompareFiles(string pythonPath, string csharpPath)
        => CompareLines(File.ReadAllLines(pythonPath, Encoding.UTF8),
                        File.ReadAllLines(csharpPath, Encoding.UTF8));

    /// <summary>JSONLの行どうしを比べる。</summary>
    public static Report CompareLines(IEnumerable<string> pythonLines, IEnumerable<string> csharpLines)
    {
        var rep = new Report();
        var py = Index(pythonLines, "基準側", rep);
        var cs = Index(csharpLines, "csharp", rep);

        foreach (var key in py.Keys)
            if (!cs.ContainsKey(key)) rep.Problems.Add($"C# 側に無い: {key}");
        foreach (var key in cs.Keys)
            if (!py.ContainsKey(key)) rep.Problems.Add($"基準側に無い: {key}");

        foreach (var (key, pdoc) in py)
        {
            if (!cs.TryGetValue(key, out var cdoc)) continue;
            rep.Total++;
            var diffs = new List<string>();
            DiffElement("", pdoc.RootElement, cdoc.RootElement, diffs);
            if (pdoc.RootElement.TryGetProperty("decoded_sha256", out var psha) && psha.ValueKind == JsonValueKind.String)
            {
                rep.DecodedCompared++;
                if (cdoc.RootElement.TryGetProperty("decoded_sha256", out var csha)
                    && csha.ValueKind == JsonValueKind.String
                    && string.Equals(psha.GetString(), csha.GetString(), StringComparison.Ordinal))
                    rep.DecodedMatched++;
            }
            if (diffs.Count == 0) rep.Matched++;
            else rep.Problems.Add($"不一致: {key}\n    " + string.Join("\n    ", diffs.Take(12)));
        }

        foreach (var d in py.Values) d.Dispose();
        foreach (var d in cs.Values) d.Dispose();
        return rep;
    }

    private static Dictionary<string, JsonDocument> Index(IEnumerable<string> lines, string side, Report rep)
    {
        var map = new Dictionary<string, JsonDocument>(StringComparer.Ordinal);
        int n = 0;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            n++;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(line); }
            catch (JsonException e) { rep.Problems.Add($"{side}の{n}行目がJSONとして読めない: {e.Message}"); continue; }
            if (!doc.RootElement.TryGetProperty("path", out var p) || p.ValueKind != JsonValueKind.String)
            {
                rep.Problems.Add($"{side}の{n}行目にpathがない");
                doc.Dispose();
                continue;
            }
            var key = p.GetString()!;
            if (map.ContainsKey(key))
            {
                rep.Problems.Add($"{side}に同じpathが2度出る: {key}");
                doc.Dispose();
                continue;
            }
            map[key] = doc;
        }
        return map;
    }

    /// <summary>2つの値を中までたどって比べる。違いは場所つきで<paramref name="outDiffs"/>に足す。</summary>
    private static void DiffElement(string path, JsonElement a, JsonElement b, List<string> outDiffs)
    {
        if (outDiffs.Count > 200) return;   // 1本のリプレイの違いが多すぎるときは打ち切る
        if (a.ValueKind != b.ValueKind)
        {
            outDiffs.Add($"{Label(path)}: 型が違う 基準={a.ValueKind} csharp={b.ValueKind}");
            return;
        }
        switch (a.ValueKind)
        {
            case JsonValueKind.Object:
                var akeys = a.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
                var bkeys = b.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
                foreach (var k in akeys.Except(bkeys)) outDiffs.Add($"{Label(path)}: C# 側に鍵が無い{k}");
                foreach (var k in bkeys.Except(akeys)) outDiffs.Add($"{Label(path)}: 基準側に鍵が無い{k}");
                foreach (var k in akeys.Intersect(bkeys).OrderBy(s => s, StringComparer.Ordinal))
                {
                    // 鍵の有無は上で比べてある
                    if (IgnoredValueKeys.Contains(k)) continue;
                    DiffElement(path.Length == 0 ? k : path + "." + k, a.GetProperty(k), b.GetProperty(k), outDiffs);
                }
                break;

            case JsonValueKind.Array:
                var av = a.EnumerateArray().ToList();
                var bv = b.EnumerateArray().ToList();
                if (av.Count != bv.Count)
                {
                    outDiffs.Add($"{Label(path)}: 要素数が違う 基準={av.Count} csharp={bv.Count}");
                    break;
                }
                for (int i = 0; i < av.Count; i++)
                    DiffElement($"{path}[{i}]", av[i], bv[i], outDiffs);
                break;

            case JsonValueKind.String:
                if (!string.Equals(a.GetString(), b.GetString(), StringComparison.Ordinal))
                    outDiffs.Add($"{Label(path)}: 基準={Quote(a.GetString())} csharp={Quote(b.GetString())}");
                break;

            case JsonValueKind.Number:
                // 値は整数だけなので書かれた文字のまま比べれば足りる
                if (!string.Equals(a.GetRawText(), b.GetRawText(), StringComparison.Ordinal))
                    outDiffs.Add($"{Label(path)}: 基準={a.GetRawText()} csharp={b.GetRawText()}");
                break;

            default:
                break;   // True / False / Nullは種類が同じなら値も同じ
        }
    }

    private static string Label(string path) => path.Length == 0 ? "（根）" : path;

    private static string Quote(string? s) => s is null ? "null" : "\"" + s.Replace("\"", "\\\"") + "\"";
}
