using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace TH09.Layer0;

/// <summary>Layer 0のDBを読み書きするコマンドラインツール（<c>th09_layer0</c>）。使い方は<see cref="Usage"/>を参照。</summary>
/// <remarks>ゲームには触らない。既にあるDBに書き込むのは<c>--write --append</c>だけで、ほかは読み取り専用で開く。</remarks>
public static class Program
{
    private const string Usage = """
        TH09 Layer 0。基準値と同じ値を出力します。

          th09_layer0 --selftest
              自己検査。合成データ（実データに無い処理フロー）＋ 否定テスト。DBもゲームも触りません。

          th09_layer0 --dump --corpus <corpus.txt> --out <csharp.tsv>
              corpus.txtに並んだセグメント／被弾窓を全部復号して、列のフィンガープリントを書きます。
              対象もDBの場所もcorpus.txtから取ります（C# 側で数え直しません）。

          th09_layer0 --compare --python <python.tsv> --csharp <csharp.tsv> [--report <out.txt>]
              2つの記録を突き合わせます。0件は「一致」ではなくNGです。

          th09_layer0 --write --script <台本> --out <db>
                      --record-version N [--segment-ticks N] [--pending-ticks N]
                      [--append] [--no-verify]
              台本のとおりにLayer 0へセグメントを書き足します（Layer0Writer）。
              行き先は「まだ無いファイル」でなければなりません（--appendのときだけ既存を開きます）。
              --append で開けるのは、このツールが作成したDBだけです（本物のLayer 0は開けません）。
              書いた直後に読み戻します（--no-verifyで外せますが、外すと「黙って空を書いた」が出ません）。

          th09_layer0 --serve --db <db>
              標準入力の1行ごとの頼みに、復号した列を返します。
              読むだけ。標準入力が閉じたら終わります。

          th09_layer0 --recheck --db <db>
              既にあるLayer 0の全セグメントを、書く側と同じ処理フローで読み戻します。
              読むだけ（Mode=ReadOnly ＋ PRAGMA query_only=1）。

          th09_layer0 --dump-columns --db <db> --session <id> [--words a,b,c] --out <columns.txt>
              1マッチの全セグメントを復号し、列の値を番号順につないで書きます（--wordsで列を絞れます）。
              出力は seg / session / col の行（colは 名前・件数・値を空白区切り）。読むだけ。
        """;

    /// <summary>受け付けるオプション。これ以外があれば何もせずに終わる。<c>--out</c>などの打ち間違いを見逃さないため。</summary>
    private static readonly HashSet<string> KnownFlags = new(StringComparer.Ordinal)
    {
        "help", "h", "selftest", "dump", "compare",
        "corpus", "out", "python", "csharp", "report",
        "db",
        "write", "script", "record-version", "segment-ticks", "pending-ticks",
        "append", "no-verify", "recheck", "serve",
        "dump-columns", "session", "words",
    };

    public static int Main(string[] args)
    {
        // 既定のcp932では出せない文字があると例外になる
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch (IOException) { }

        var opt = ParseArgs(args);
        var unknown = opt.Keys.Where(k => !KnownFlags.Contains(k)).ToList();
        if (unknown.Count > 0)
        {
            Console.Error.WriteLine("知らない引数です: " + string.Join(" / ", unknown.Select(u => "--" + u)));
            Console.Error.WriteLine("--help を見てください。");
            return 2;
        }
        if (args.Length == 0 || opt.ContainsKey("help") || opt.ContainsKey("h"))
        {
            Console.WriteLine(Usage);
            return args.Length == 0 ? 1 : 0;
        }

        try
        {
            if (opt.ContainsKey("selftest")) return SelfTest.Run();
            if (opt.ContainsKey("dump")) return RunDump(opt);
            if (opt.ContainsKey("compare")) return RunCompare(opt);
            if (opt.ContainsKey("write")) return RunWrite(opt);
            if (opt.ContainsKey("recheck")) return RunRecheck(opt);
            if (opt.ContainsKey("serve")) return RunServe(opt);
            if (opt.ContainsKey("dump-columns")) return RunDumpColumns(opt);
        }
        catch (Exception e)
        {
            // 例外の種類によらず、理由を出して失敗の終了コードを返す
            Console.Error.WriteLine($"落ちた: {e.GetType().Name}: {e.Message}");
            return 2;
        }

        Console.Error.WriteLine("知らないオプションです。--help を見てください。");
        return 1;
    }

    // ------------------------------------------------------------------ 書き足す

    private static int RunWrite(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "script", out var scriptPath) || !Require(opt, "out", out var outPath)) return 1;
        // 既定値を置かない。今の記録のバージョンはtickbus.hで決まり、このプロジェクトからは参照できない
        if (!RequireInt(opt, "record-version", out int recordVersion, min: 0)) return 2;
        if (!OptionalInt(opt, "segment-ticks", Generated.Layer0Schema.CaptureSegmentTicks,
                         out int segmentTicks, min: 1)) return 2;
        if (!OptionalInt(opt, "pending-ticks", Generated.Layer0Schema.PendingTickLimit,
                         out int pendingTicks, min: 0)) return 2;

        var script = Layer0WriteScript.Load(scriptPath);
        var options = new Layer0Writer.Options(
            DbPath: outPath,
            Mode: opt.ContainsKey("append") ? Layer0OpenMode.Append : Layer0OpenMode.Create,
            RecordVersion: recordVersion,
            Fields: script.Fields,
            MaxSegmentTicks: segmentTicks,
            PendingTickLimit: pendingTicks,
            Verify: !opt.ContainsKey("no-verify"));

        Layer0WriteScript.Result ran;
        Layer0Writer.Stats stats;
        using (var writer = Layer0Writer.Open(options, Console.Out))
        {
            ran = Layer0WriteScript.Run(script, writer);
            writer.Flush();
            stats = writer.GetStats();
        }

        Console.WriteLine($"行き先: {outPath}");
        Console.WriteLine($"台本: 列{script.Fields.Count}本 / 語{script.WordCount} / "
                          + $"tick {ran.Ticks}本 / add {ran.Adds}回 / "
                          + $"begin {ran.Begins}回 / break {ran.Breaks}回 / end {ran.Ends}回");
        Console.WriteLine($"書いた: セグメント{stats.Segments}本 / tick {stats.Ticks}本 / "
                          + $"blob {stats.Bytes:N0}B / lost {stats.Lost} / torn {stats.Torn}");
        // 読み戻した本数も出す。失敗0本だけでは1本も読み戻していないときと区別できない
        Console.WriteLine($"読み戻し: {stats.VerifyChecked}本を読み直して"
                          + $"{stats.VerifyFailures}本が失敗"
                          + (options.Verify ? "" : "（--no-verifyなので1本も検証していません）"));
        // 1本も書いていないときは成功にしない
        if (stats.Segments == 0)
        {
            Console.Error.WriteLine("セグメントを1本も書いていません。");
            return 1;
        }
        return stats.VerifyFailures == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ 読み戻す

    private static int RunRecheck(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "db", out var db)) return 1;
        var (checkedCount, failed, declared) = Layer0Writer.Recheck(db, Console.Out);
        Console.WriteLine($"読み戻し: {checkedCount}本のうち{failed}本が読めない"
                          + $"（中身の無い申告セグメント{declared}本は飛ばした）");
        if (checkedCount == 0)
        {
            Console.WriteLine("0本です。これは「全部読めた」ではなく「測れていない」状態です。");
            return 1;
        }
        return failed == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ 要求された列を返す

    private static int RunServe(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "db", out var dbPath)) return 1;
        using var db = new Layer0Reader(dbPath);
        using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var output = new BufferedStream(Console.OpenStandardOutput(), 1 << 16);
        Layer0Serve.Run(db, input, output);
        return 0;
    }

    // ------------------------------------------------------------------ 列の値を書く

    // 1マッチの列の値をテキストに書く。検査が復号した値を読むために使う。
    // 一部のセグメントにしかない列も詰めてつなぐので何tick目の値かがずれる。読む側は列の件数が全tick数と同じかを調べること
    private static int RunDumpColumns(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "db", out var dbPath) || !Require(opt, "out", out var outPath)
            || !Require(opt, "session", out var sessionText)) return 1;
        if (!long.TryParse(sessionText, out var sessionId))
        {
            Console.Error.WriteLine("--sessionは整数で指定してください");
            return 1;
        }
        HashSet<string>? only = opt.TryGetValue("words", out var words) && !string.IsNullOrEmpty(words)
            ? new HashSet<string>(words.Split(','), StringComparer.Ordinal) : null;
        using var db = new Layer0Reader(dbPath);
        var segments = db.SegmentNumbers(sessionId);
        if (segments.Count == 0)
        {
            Console.Error.WriteLine($"マッチ{sessionId}のセグメントがありません。測れていないので中止します。");
            return 1;
        }
        var merged = new SortedDictionary<string, List<uint>>(StringComparer.Ordinal);
        long ticks = 0;
        using var w = new StreamWriter(outPath, false, new UTF8Encoding(false)) { NewLine = "\n" };
        foreach (var no in segments)
        {
            var seg = db.ReadSegment(sessionId, no)!;
            var cols = seg.Decode(only);
            ticks += seg.TickCount;
            w.WriteLine($"seg\t{no}\t{seg.RecordVersion}\t{seg.TickCount}\t{cols.Count}");
            foreach (var kv in cols)
            {
                if (!merged.TryGetValue(kv.Key, out var list)) merged[kv.Key] = list = new List<uint>();
                list.AddRange(kv.Value);
            }
        }
        w.WriteLine($"session\t{sessionId}\t{segments.Count}\t{ticks}\t{merged.Count}");
        foreach (var (name, list) in merged)
            w.WriteLine($"col\t{name}\t{list.Count}\t{string.Join(' ', list)}");
        Console.WriteLine($"列を書き出した: マッチ{sessionId} セグメント{segments.Count}本 / {ticks}tick / {merged.Count}列 → {outPath}");
        return 0;
    }

    // ------------------------------------------------------------------ 復号してフィンガープリントを書く

    private static int RunDump(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "corpus", out var corpusPath) || !Require(opt, "out", out var outPath)) return 1;
        var corpus = Corpus.Load(corpusPath);
        // 0件では何も検証できないので成功にしない
        if (corpus.Items.Count == 0)
        {
            Console.Error.WriteLine("corpusが0件です。測れていないので中止します。");
            return 1;
        }

        var sw = Stopwatch.StartNew();
        using var db = new Layer0Reader(corpus.DbPath);
        var rows = new List<Parity.Row>(corpus.Items.Count);
        long words = 0;
        foreach (var item in corpus.Items)
        {
            rows.Add(item.Kind == Corpus.Kind.Ticks ? DumpSegment(db, item) : DumpWindow(db, item));
            words += rows[^1].Words;
        }
        sw.Stop();

        Parity.WriteRows(outPath, rows, "csharp", corpus.DbPath,
        [
            $"セグメント{corpus.TicksCount}件 / 被弾窓{corpus.WindowCount}件",
            $"かかった時間{sw.Elapsed.TotalSeconds:F1}秒",
        ]);
        Console.WriteLine($"C# 側を書き出した: {rows.Count}件 / {words:N0}語 / {sw.Elapsed.TotalSeconds:F1}秒 → {outPath}");
        Console.WriteLine($"  内訳: session_ticks {corpus.TicksCount}セグメント / session_hit_windows {corpus.WindowCount}被弾窓");
        return 0;
    }

    private static Parity.Row DumpSegment(Layer0Reader db, Corpus.Item item)
    {
        var seg = db.ReadSegment(item.SessionId, item.No)
                  ?? throw new InvalidDataException($"セグメントが見つかりません: {item.SessionId}/{item.No}");
        var cols = seg.Decode();
        return new Parity.Row("T", item.SessionId, item.No, cols.TickCount, cols.Count, cols.WordCount,
                              Parity.ColumnDigest(cols), Parity.ListDigest(seg.Columns));
    }

    private static Parity.Row DumpWindow(Layer0Reader db, Corpus.Item item)
    {
        var win = db.ReadWindow(item.SessionId, item.No)
                  ?? throw new InvalidDataException($"被弾窓が見つかりません: {item.SessionId}/{item.No}");
        var cols = win.Decode();
        return new Parity.Row("W", item.SessionId, item.No, cols.TickCount, cols.Count, cols.WordCount,
                              Parity.ColumnDigest(cols), Parity.ListDigest(win.Columns));
    }

    // ------------------------------------------------------------------ 突き合わせ

    private static int RunCompare(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "python", out var pyPath) || !Require(opt, "csharp", out var csPath)) return 1;
        var py = Parity.ReadRows(pyPath);
        var cs = Parity.ReadRows(csPath);
        var rep = Parity.Compare(py, cs);

        long pyWords = py.Sum(r => r.Words);
        // 「0件のうち0件が一致」と出すと通ったように読めるので別の文にする
        if (rep.Total == 0)
        {
            Console.WriteLine("記録が0件です。これは「全部一致」ではなく「測れていない」状態です。");
        }
        else
        {
            Console.WriteLine($"突き合わせ: {rep.Total}件のうち{rep.MatchedColumns}件で列の値が全語一致");
            Console.WriteLine($"            {rep.Total}件のうち{rep.MatchedLists}件で列の名前の一覧が一致");
            Console.WriteLine($"            比べた語は{rep.WordsCompared:N0}語（基準側の記録に載っている語は{pyWords:N0}語）");
        }

        if (opt.TryGetValue("report", out var reportPath) && reportPath is not null)
        {
            File.WriteAllLines(reportPath,
                [$"# 突き合わせ{rep.MatchedColumns}/{rep.Total}件で列が一致 / {rep.MatchedLists}/{rep.Total}件で列の名前の一覧が一致",
                 $"# 比べた語{rep.WordsCompared}",
                 .. rep.Problems], new UTF8Encoding(false));
            Console.WriteLine($"詳細を書いた: {reportPath}");
        }
        foreach (var line in rep.Problems.Take(20)) Console.WriteLine("  " + line);
        if (rep.Problems.Count > 20) Console.WriteLine($"  …ほか{rep.Problems.Count - 20}件（--report で全部出る）");

        Console.WriteLine(rep.Ok ? "OK: 全数一致" : "NG");
        return rep.Ok ? 0 : 1;
    }

    // ------------------------------------------------------------------ 引数

    private static bool Require(Dictionary<string, string?> opt, string key, [NotNullWhen(true)] out string? value)
    {
        opt.TryGetValue(key, out value);
        if (!string.IsNullOrEmpty(value)) return true;
        Console.Error.WriteLine($"--{key}が要ります。");
        return false;
    }

    /// <summary>必須の整数を読む。省かれたときは既定値を使わずエラーにする。</summary>
    private static bool RequireInt(Dictionary<string, string?> opt, string key, out int value, int min)
    {
        value = 0;
        if (!opt.TryGetValue(key, out var raw) || raw is null)
        {
            Console.Error.WriteLine($"--{key}が要ります。");
            return false;
        }
        if (!int.TryParse(raw, out value) || value < min)
        {
            Console.Error.WriteLine($"--{key}は{min}以上の整数で指定してください");
            return false;
        }
        return true;
    }

    /// <summary>省ける整数を読む。整数として読めない値は<paramref name="fallback"/>にせずエラーにする。</summary>
    private static bool OptionalInt(Dictionary<string, string?> opt, string key, int fallback,
                                    out int value, int min)
    {
        value = fallback;
        if (!opt.TryGetValue(key, out var raw) || raw is null) return true;
        if (!int.TryParse(raw, out value) || value < min)
        {
            Console.Error.WriteLine($"--{key}は{min}以上の整数で指定してください");
            return false;
        }
        return true;
    }

    /// <summary><c>--key value</c>と<c>--flag</c>を読む。値がなければ<c>null</c>。<c>--</c>で始まる文字列は値にできない。</summary>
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
