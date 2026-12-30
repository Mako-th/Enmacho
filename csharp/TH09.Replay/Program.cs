using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace TH09.Replay;

/// <summary>リプレイの復号を単独で動かすコマンド（<c>th09_replay</c>）。ゲームにもDBにも触らない。使い方は<c>--help</c>。</summary>
public static class Program
{
    private const string Usage = """
        TH09リプレイ復号。基準と同じdictを出力します。

          th09_replay --selftest [--file <実物の.rpy>]
              自己検査。否定テスト込み（以前の実装のコピー / 1バイト改変 / 母数0）。
              --file を渡すと実物でも以前の実装との差を見ます。

          th09_replay --dump --corpus <corpus.txt> --out <csharp.jsonl>
              corpus.txt（1行1パス）を全数復号してJSONLを書きます。

          th09_replay --compare --python <python.jsonl> --csharp <csharp.jsonl> [--report <out.txt>]
              2つのJSONLを突き合わせます。不一致は1本ずつ理由を出します（除外しません）。
              0件は「一致」ではなくNG。

          th09_replay --cp932-dump <out.tsv>
              cp932の表そのものを出力します（単バイト256通り ＋ 先導×後続の全通り）。
              「名前が読めた」で済ませないためのツール。基準の表と総当たりで比べます。

          th09_replay --decode <file.rpy>
              1本だけ復号してJSONを出します（目視用）。

          th09_replay --higan-mark <file.rpy>
              HiganRToolが末尾に足した印を1本だけ読んで出します（目視用。DBは開きません）。

        """;

    public static int Main(string[] args)
    {
        // コンソールの文字コードがcp932でも日本語の出力で例外が出ないようにする
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch (IOException) { }

        var opt = ParseArgs(args);
        if (args.Length == 0 || opt.ContainsKey("help") || opt.ContainsKey("h"))
        {
            Console.WriteLine(Usage);
            return args.Length == 0 ? 1 : 0;
        }

        if (opt.ContainsKey("selftest"))
            return SelfTest.Run(opt.GetValueOrDefault("file"));

        if (opt.ContainsKey("dump"))
            return RunDump(opt);

        if (opt.ContainsKey("compare"))
            return RunCompare(opt);

        // 検査用。台本に書かれた名前とパスでReplayOwnerの判定を動かす。リプレイもDBも開かない
        if (opt.TryGetValue("dump-replay-owner", out var ownerScript) && ownerScript is not null)
            return ReplayOwnerDump.Run(ownerScript, Console.Out);

        if (opt.TryGetValue("cp932-dump", out var tablePath) && tablePath is not null)
        {
            File.WriteAllLines(tablePath, ReplayDecode.Cp932Table(), new UTF8Encoding(false));
            Console.WriteLine($"cp932の表を書いた → {tablePath}");
            return 0;
        }

        if (opt.TryGetValue("higan-mark", out var markFile) && markFile is not null)
        {
            var mark = HiganMark.ReadFile(markFile);
            Console.WriteLine("status\t" + mark.Status);
            Console.WriteLine("error\t" + (mark.Error ?? "-"));
            Console.WriteLine("version\t" + (mark.Version?.ToString() ?? "-"));
            Console.WriteLine("rounds\t" + mark.Rounds.Count);
            Console.WriteLine("raw\t" + mark.RawBody);
            return 0;
        }

        if (opt.TryGetValue("decode", out var one) && one is not null)
        {
            Console.WriteLine(ParityJson.ResultToJson(ReplayDecode.DecodeReplay(one)));
            return 0;
        }

        Console.Error.WriteLine("知らないオプションです。--help を見てください。");
        return 1;
    }

    private static int RunDump(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "corpus", out var corpusPath) || !Require(opt, "out", out var outPath)) return 1;
        if (!File.Exists(corpusPath))
        {
            Console.Error.WriteLine($"corpusが見つかりません: {corpusPath}");
            return 1;
        }
        var corpus = ParityJson.ReadCorpus(corpusPath);
        // 0本で成功にすると何も比べていないのに問題がないように見える
        if (corpus.Count == 0)
        {
            Console.Error.WriteLine("corpusが0件です。測れていないので中止します。");
            return 1;
        }
        var sw = Stopwatch.StartNew();
        int n = ParityJson.Dump(corpus, outPath);
        sw.Stop();
        Console.WriteLine($"C# 側を書き出した: {n}本 / {sw.Elapsed.TotalSeconds:F1}秒 → {outPath}");
        return 0;
    }

    private static int RunCompare(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "python", out var pyPath) || !Require(opt, "csharp", out var csPath)) return 1;
        foreach (var p in new[] { pyPath, csPath })
        {
            if (File.Exists(p)) continue;
            Console.Error.WriteLine($"JSONLが見つかりません: {p}");
            return 1;
        }
        var rep = ParityCompare.CompareFiles(pyPath!, csPath!);
        Console.WriteLine($"突き合わせ: {rep.Matched} / {rep.Total}本が一致（不一致{rep.Total - rep.Matched}本 / 構造の問題{rep.Problems.Count}件）");
        Console.WriteLine($"復号後バイト列のsha256: {rep.DecodedMatched} / {rep.DecodedCompared}本が一致（基準側が復号できた本だけ）");
        if (rep.Total == 0)
            Console.WriteLine("リプレイが0本です。これは「全部一致」ではなく「測れていない」状態です。");
        // 基準側にdecoded_sha256が1本もなければ復号したバイト列は比べていない
        bool decodedMeasured = rep.Total > 0 && rep.DecodedCompared > 0;
        if (rep.Total > 0 && !decodedMeasured)
            Console.WriteLine("復号後バイト列のsha256を比べた本が0本です。復号の出力は「測れていない」状態です。");

        if (opt.TryGetValue("report", out var reportPath) && reportPath is not null)
        {
            // 画面には20件までしか出さないのでファイルには全部書く
            File.WriteAllLines(reportPath,
                [$"# 突き合わせ{rep.Matched}/{rep.Total}本が一致", .. rep.Problems], new UTF8Encoding(false));
            Console.WriteLine($"詳細を書いた: {reportPath}");
        }
        foreach (var line in rep.Problems.Take(20)) Console.WriteLine("  " + line);
        if (rep.Problems.Count > 20) Console.WriteLine($"  …ほか{rep.Problems.Count - 20}件（--report で全部出る）");

        bool ok = rep.Ok && decodedMeasured && rep.DecodedMatched == rep.DecodedCompared;
        Console.WriteLine(ok ? "OK: 全数一致" : "NG");
        return ok ? 0 : 1;
    }

    private static bool Require(Dictionary<string, string?> opt, string key, [NotNullWhen(true)] out string? value)
    {
        opt.TryGetValue(key, out value);
        if (!string.IsNullOrEmpty(value)) return true;
        Console.Error.WriteLine($"--{key}が要ります。");
        return false;
    }

    /// <summary><c>--key value</c>と<c>--flag</c>の形の引数を読む。値のない鍵は<c>null</c>。鍵の値でもない引数は無視する。</summary>
    private static Dictionary<string, string?> ParseArgs(string[] args)
    {
        var map = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal)) continue;
            var key = args[i][2..];
            string? value = (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                ? args[++i] : null;
            map[key] = value;
        }
        return map;
    }
}
