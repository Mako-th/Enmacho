using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace TH09.Analysis;

/// <summary>被弾窓の解析を検査や計測のために動かすコマンド。使い方は<see cref="Usage"/>。</summary>
/// <remarks>ゲームには触らない。Layer 0と本体DBは読み取り専用で開く（<see cref="AnalysisDb"/>）。</remarks>
public static class Program
{
    private const string Usage = """
        TH09分析・集計。基準値と同じ値を出力します。

          th09_analysis --selftest
              自己検査。合成（実データに無い処理フロー）＋ 否定テスト。DBもゲームも触りません。

          th09_analysis --dump --l0 <layer0.db> --main <tracker.sqlite3> --out <csharp.tsv>
                        [--session N] [--limit N]
              保存済みのhit_window_featuresを、基準側と同じ形式で全部出力します。
              特徴量は1つも計算し直しません（保存済みの値をそのまま出力するだけです）。
              sessions.status='running' のマッチは除外し、除外したことをログに出します。

          th09_analysis --board --corpus <corpus.txt> --out <csharp.tsv>
              corpusに並んだ被弾窓をopen_windowして、盤面（弾・敵・レーザー）を全部出力します。
              DBの場所も対象もcorpus.txtから取る（C# 側で数え直しません）。
              全被弾窓の照合ではopen_windowもboardも1行も通らないので、こちらで見ます。

          th09_analysis --bench --l0 <layer0.db> [--session N --window M] [--n 10]
              被弾窓を開いて盤面が出るまでの時間（出口条件: 最大の実被弾窓でp95 < 500ms、n = 10）。
              --session / --window を省くと、tick数がいちばん多い実被弾窓を自分で選びます。
        """;

    public static int Main(string[] args)
    {
        // 日本語の出力がOSの文字コード（cp932）に左右されないようUTF-8にする
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch (IOException) { }

        var opt = ParseArgs(args);
        if (args.Length == 0 || opt.ContainsKey("help") || opt.ContainsKey("h"))
        {
            Console.WriteLine(Usage);
            return args.Length == 0 ? 1 : 0;
        }

        try
        {
            if (opt.ContainsKey("selftest")) return SelfTest.Run();
            if (opt.ContainsKey("dump")) return RunDump(opt);
            if (opt.ContainsKey("board")) return RunBoard(opt);
            if (opt.ContainsKey("bench")) return RunBench(opt);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"落ちた: {e.GetType().Name}: {e.Message}");
            return 2;
        }

        Console.Error.WriteLine("知らないオプションです。--help を見てください。");
        return 1;
    }

    private static int RunDump(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "l0", out var l0Path) || !Require(opt, "out", out var outPath)) return 1;
        if (!Require(opt, "main", out var mainPath)) return 1;
        if (!File.Exists(mainPath))
        {
            // 本体DBがないと記録中のマッチを除外できず、全件を比べたことにならない
            Console.Error.WriteLine($"本体DBが見つかりません: {mainPath}");
            Console.Error.WriteLine("  sessions.statusを見ないとrunningの除外ができないので実行しません。");
            return 1;
        }
        long? session = opt.TryGetValue("session", out var s) && s is not null
            ? long.Parse(s, CultureInfo.InvariantCulture) : null;
        int? limit = opt.TryGetValue("limit", out var l) && l is not null
            ? int.Parse(l, CultureInfo.InvariantCulture) : null;

        using var l0 = new AnalysisDb(l0Path);
        using var main = new AnalysisDb(mainPath);
        var res = ParityDump.Dump(l0, main, outPath, session, limit, Console.Error);
        // 0行は比べられていないだけのことがあるので失敗にする
        return res.ValueLines > 0 ? 0 : 1;
    }

    private static int RunBoard(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "corpus", out var corpusPath) || !Require(opt, "out", out var outPath)) return 1;
        var corpus = TH09.Layer0.Corpus.Load(corpusPath);
        if (corpus.WindowCount == 0)
        {
            Console.Error.WriteLine("corpusに被弾窓が1本もありません。測れていないので中止します。");
            return 1;
        }
        var res = BoardDump.Dump(corpus.DbPath, corpus, outPath, Console.Error);
        return res.Lines > 0 ? 0 : 1;
    }

    private static int RunBench(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "l0", out var l0Path)) return 1;
        int n = opt.TryGetValue("n", out var ns) && ns is not null
            ? int.Parse(ns, CultureInfo.InvariantCulture) : 10;

        using var pick = new AnalysisDb(l0Path);
        long sid, wno;
        if (opt.TryGetValue("session", out var ss) && ss is not null
            && opt.TryGetValue("window", out var ws) && ws is not null)
        {
            sid = long.Parse(ss, CultureInfo.InvariantCulture);
            wno = long.Parse(ws, CultureInfo.InvariantCulture);
        }
        else
        {
            // tick数がいちばん多い被弾窓を選ぶ。同じtick数のものがあっても毎回同じ被弾窓になるように並べる
            using var cmd = pick.Command(
                "SELECT session_id,window_no,tick_count FROM session_hit_windows"
                + " ORDER BY tick_count DESC, session_id, window_no LIMIT 1");
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                Console.Error.WriteLine("被弾窓が1本もありません。測れていないので中止します。");
                return 1;
            }
            sid = r.GetInt64(0); wno = r.GetInt64(1);
        }

        var times = new List<double>();
        int tickCount = 0, slotCount = 0, boardItems = 0, mainCols = 0, coordCols = 0;
        // 最初の1回はファイルの読み込みなどで遅くなるので結果に入れない
        for (int k = -1; k < n; k++)
        {
            // DBは毎回開き直す。同じ接続を使うとキャッシュで速くなり、初めて開くときの時間にならない
            var sw = Stopwatch.StartNew();
            using var db = new AnalysisDb(l0Path);
            var win = HitWindowReader.Open(db, sid, wno)
                      ?? throw new InvalidDataException($"被弾窓が見つかりません: session={sid} window={wno}");
            // PrimaryEventIndexが返すのはtickではなく出来事の番号
            var ev = win.PrimaryEventIndex();
            int tick = ev is null ? 0 : win.Events()[ev.Value].Index;
            var b1 = win.BoardAt(tick, 1);
            var b2 = win.BoardAt(tick, 2);
            sw.Stop();
            if (k < 0)
            {
                tickCount = win.TickCount; slotCount = win.Meta.SlotCount;
                boardItems = b1.Count + b2.Count;
                mainCols = win.Main.Count; coordCols = win.Cols.Count;
                continue;
            }
            times.Add(sw.Elapsed.TotalMilliseconds);
        }

        times.Sort();
        Console.WriteLine($"被弾窓session={sid} window={wno}: {tickCount}tick / {slotCount}枠 /"
                          + $" 座標リング{coordCols}列 / 主リング{mainCols}語");
        Console.WriteLine($"盤面（両サイドあわせて）{boardItems}個を作るところまでを測った");
        Console.WriteLine($"n = {times.Count}（ウォームアップ1回は除きました）");
        Console.WriteLine($"  最小{times[0]:F1}ms / 中央値{Median(times):F1}ms /"
                          + $" p95 {Percentile(times, 0.95):F1}ms / 最大{times[^1]:F1}ms");
        Console.WriteLine("  p95はnearest-rank（n=10 なら10番目＝最大値）。合格の線は500ms");
        var p95 = Percentile(times, 0.95);
        Console.WriteLine(p95 < 500.0 ? "出口条件を満たしている（p95 < 500ms）"
                                      : "出口条件を満たしていない（p95 >= 500ms）");
        return p95 < 500.0 ? 0 : 1;
    }

    private static double Median(List<double> sorted) =>
        sorted.Count % 2 == 1 ? sorted[sorted.Count / 2]
                              : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2.0;

    /// <summary>百分位数。小さいほうから数えた順位で決める（nearest-rank）。</summary>
    private static double Percentile(List<double> sorted, double q)
    {
        if (sorted.Count == 0) throw new InvalidOperationException("母数0では百分位を出せない");
        int rank = (int)Math.Ceiling(q * sorted.Count);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Count - 1)];
    }

    private static Dictionary<string, string?> ParseArgs(string[] args)
    {
        var opt = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (!a.StartsWith("--", StringComparison.Ordinal)) continue;
            var key = a[2..];
            string? val = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)
                ? args[++i] : null;
            opt[key] = val;
        }
        return opt;
    }

    private static bool Require(Dictionary<string, string?> opt, string key, out string value)
    {
        if (opt.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) { value = v; return true; }
        Console.Error.WriteLine($"--{key}が要ります。--help を見てください。");
        value = "";
        return false;
    }
}
