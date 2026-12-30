using System.Globalization;

namespace TH09.Record;

/// <summary>リプレイの所有の判定と指定、記録から外す操作を台本どおりに動かす検査用のコマンド。</summary>
/// <remarks>
/// 台本は<c>csharp/tools/test_replay_own_verbs.py</c>が書く。タブ区切りで1行に1つの命令。空行と<c>#</c>で始まる行は読み飛ばす。
/// 本体DBと設定に書き込むので本物の本体DB・Layer 0・設定のある場所は断る。
/// </remarks>
public static class ReplayMaintenanceDump
{
    public const string Flag = "--replay-maintenance";

    /// <summary>台本でLayer 0を持たない構成を表す文字。</summary>
    public const string NoLayer0 = "-";

    /// <summary>台本で<c>null</c>を表す文字。空文字とは区別する。</summary>
    public const string Nil = "~";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>台本を実行する。</summary>
    /// <returns>0 = 最後まで実行した、1 = 引数か台本の誤り、3 = 本物の場所を渡された。</returns>
    public static int Run(TextWriter w, string dbPath, string scriptPath)
    {
        ArgumentNullException.ThrowIfNull(w);
        if (!File.Exists(scriptPath))
        {
            Console.Error.WriteLine("台本がありません: " + scriptPath);
            return 1;
        }
        var lines = new List<string[]>();
        foreach (var raw in File.ReadAllLines(scriptPath))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith('#')) continue;
            lines.Add(line.Split('\t'));
        }

        // 途中まで書いてから断ることがないように書き込み先は実行を始める前に全部調べる
        if (ReplayMaintenance.PointsAtRealData(dbPath, null))
        {
            Console.Error.WriteLine("本物の本体DBのフォルダは受け付けません（合成のDBを渡してください）: " + dbPath);
            return 3;
        }
        foreach (var cells in lines)
        {
            if (cells[0] != "delete" || cells.Length < 2 || cells[1] == NoLayer0) continue;
            if (!ReplayMaintenance.PointsAtRealData(dbPath, cells[1])) continue;
            Console.Error.WriteLine("本物のLayer 0のフォルダは受け付けません（合成のLayer 0を渡してください）: "
                                    + cells[1]);
            return 3;
        }
        // ignorecaseとexcludedwatchは渡されたiniを書き換えるので本物の設定のあるフォルダも断る
        foreach (var cells in lines)
        {
            if (cells.Length < 2) continue;
            var cfg = cells[0] is "ignorecase" or "excludedwatch" ? cells[1] : null;
            if (cfg is null || !RealDbGuard.InConfigDir(cfg)) continue;
            Console.Error.WriteLine("本物のEnmaCho.iniのフォルダは受け付けません（合成の設定を渡してください）: " + cfg);
            return 3;
        }
        if (!File.Exists(dbPath))
        {
            // OpenReadWriteはファイルがないと空のDBを作るので先に調べる
            Console.Error.WriteLine("本体DBがありません: " + dbPath);
            return 1;
        }

        Row(w, "fact", "db", Path.GetFullPath(dbPath));
        Row(w, "fact", "real_main_db", Paths.Default.MainDb);
        Row(w, "fact", "real_layer0_db", Paths.Default.Layer0Db);

        var n = 0;
        foreach (var cells in lines)
        {
            n++;
            var verb = cells[0];
            Row(w, "step", Num(n), verb);
            try
            {
                switch (verb)
                {
                    // own <own_override> <owner_side>
                    case "own":
                    {
                        var (own, side) = ReplayOwn.Of(Long(cells, 1), Long(cells, 2));
                        Row(w, "own", Num(n), Show(Long(cells, 1)), Show(Long(cells, 2)),
                            "own=" + (own ? "1" : "0"), "side=" + Show(side));
                        break;
                    }
                    // humanside <mode> <MatchSidesの番号>
                    case "humanside":
                    {
                        var sides = Long(cells, 2) is long s ? (MatchSides?)(MatchSides)(int)s : null;
                        Row(w, "humanside", Num(n), Show(Long(cells, 1)), Show(Long(cells, 2)),
                            "side=" + Show(ReplayStages.HumanSideOf(Long(cells, 1), sides)));
                        break;
                    }
                    // isvalid <own_overrideの値>
                    case "isvalid":
                        Row(w, "isvalid", Num(n), Show(Long(cells, 1)),
                            ReplayOwnership.IsValid(Long(cells, 1) is long iv ? (int)iv : null) ? "1" : "0");
                        break;
                    // setown <replay_id,…> <own_overrideの値>
                    case "setown":
                    {
                        var r = ReplayOwnership.SetOverride(
                            dbPath, Ids(cells[1]), Long(cells, 2) is long v ? (int)v : null);
                        Result(w, n, r);
                        break;
                    }
                    // markown <replay_id,…>
                    case "markown":
                        Result(w, n, ReplayOwnership.MarkOwn(dbPath, Ids(cells[1])));
                        break;
                    // describe <replay_id,…>
                    case "describe":
                    {
                        var d = ReplayMaintenance.Describe(dbPath, Ids(cells[1]));
                        foreach (var r in d.Rows)
                            Row(w, "row", Num(n), "replay_id=" + Num(r.ReplayId), "sha=" + r.Sha256,
                                "paths=" + string.Join("|", r.Paths.Select(p => p.Path + (p.IsCurrent ? "+" : "-"))),
                                "scan_sessions=" + Num(r.ScanSessions), "guessed=" + Num(r.GuessedLinks));
                        Row(w, "describe", Num(n), "rows=" + Num(d.Rows.Count), "missing=" + Join(d.Missing),
                            "scan_sessions=" + Num(d.ScanSessions), "guessed=" + Num(d.GuessedLinks),
                            "path_rows=" + Num(d.PathRows));
                        Row(w, "line", Num(n), ReplayMaintenance.Line(d));
                        break;
                    }
                    // delete <Layer 0のパスか-> <replay_id,…>
                    case "delete":
                    {
                        var layer0 = cells[1] == NoLayer0 ? null : cells[1];
                        var logs = new List<string>();
                        var r = ReplayMaintenance.Delete(dbPath, layer0, Ids(cells[2]), logs.Add);
                        foreach (var line in logs) Row(w, "log", Num(n), line);
                        Row(w, "deleted", Num(n),
                            "requested=" + Join(r.Requested), "missing=" + Join(r.Missing),
                            "sessions=" + Join(r.ScanSessions.Deleted),
                            "layer0_rows=" + Num(r.ScanSessions.Layer0Rows),
                            "shared_kept=" + Join(r.SharedSessionsKept),
                            "links_detached=" + Num(r.GuessedLinksDetached),
                            "scan_items=" + Num(r.ScanItemRows),
                            "paths=" + Num(r.PathRows), "replays=" + Num(r.ReplayRows),
                            "marks=" + Num(r.MarkRows));
                        break;
                    }
                    case "foreign":
                    {
                        using var db = RecordDb.OpenReadOnly(dbPath)
                            ?? throw new FileNotFoundException("本体DBを読み取り専用で開けません: " + dbPath);
                        var ids = Repository.ForeignSessionIds(db.Connection).OrderBy(x => x).ToList();
                        Row(w, "foreign", Num(n), Join(ids));
                        break;
                    }
                    case "underdir":
                        // underdir <フォルダ> <パス>
                        Row(w, "underdir", Num(n), Paths.IsUnderDir(cells[1], cells[2]) ? "1" : "0");
                        break;
                    case "ignorecase":
                    {
                        // ignorecase <EnmaCho.iniのパス> [<差し替えるiniのパス>]
                        // 名前の大文字と小文字を区別するかの設定を読む。差し替えるiniがあれば中身を入れ替えて同じPathsで読み直し、変更が反映されるかを見る
                        // EnmaCho.iniのあるフォルダをexeのフォルダとしてPaths.Resolveに渡すのでほかの名前のiniは使えない
                        var cfg = cells[1];
                        if (!string.Equals(Path.GetFileName(cfg), SettingsFile.DefaultFileName, StringComparison.Ordinal))
                            throw new ArgumentException(SettingsFile.DefaultFileName + "という名前のパスを渡してください: " + cfg);
                        var p = Paths.Resolve(Path.GetDirectoryName(Path.GetFullPath(cfg))!);
                        var first = OwnNameReader.IgnoreCaseFromConfig(p);
                        var second = "-";
                        if (cells.Length > 2)
                        {
                            File.WriteAllBytes(cfg, File.ReadAllBytes(cells[2]));
                            second = OwnNameReader.IgnoreCaseFromConfig(p) ? "1" : "0";
                        }
                        Row(w, "ignorecase", Num(n), "config=" + p.ConfigPath, "first=" + (first ? "1" : "0"),
                            "second=" + second, "own_dirs=" + string.Join("|", p.OwnReplayDirs));
                        break;
                    }
                    case "excludedwatch":
                    {
                        // excludedwatch <ini> [<差し替えるiniのパス>]
                        // 登録しないリプレイの集合を読む。差し替えるiniがあれば中身を入れ替え、変更が反映されるかを見る
                        var watch = ExcludedReplays.Watcher(cells[1]);
                        var a = watch().OrderBy(x => x, StringComparer.Ordinal).ToList();
                        var b = "-";
                        if (cells.Length > 2)
                        {
                            File.WriteAllBytes(cells[1], File.ReadAllBytes(cells[2]));
                            b = string.Join(",", watch().OrderBy(x => x, StringComparer.Ordinal));
                        }
                        Row(w, "excludedwatch", Num(n), "first=" + string.Join(",", a), "second=" + b);
                        break;
                    }
                    case "sideof":
                    {
                        // sideof <own_override> <owner_side> <1Pの名前> <2Pの名前> <大小を区別しない0/1> <自分の名前を;で区切ったもの> <execution_type> <replay_id> [<部分一致0/1>]
                        var names = cells[6] == Nil ? [] : cells[6].Split(';');
                        var (side, own, prov) = SessionSide.Of(
                            Long(cells, 1), Long(cells, 2), Text(cells, 3), Text(cells, 4), names,
                            Long(cells, 8), null, null, null, Text(cells, 7), cells[5] == "1",
                            partial: cells.Length <= 9 || cells[9] != "0");
                        Row(w, "sideof", Num(n), "side=" + Show(side), "own=" + (own ? "1" : "0"),
                            "prov=" + (prov ? "1" : "0"));
                        break;
                    }
                    default:
                        // 読み飛ばすと何も実行していない台本が成功に見えてしまう
                        Console.Error.WriteLine("知らない命令です（" + n + "行目）: " + verb);
                        return 1;
                }
            }
            catch (Exception exc)
            {
                // 例外の型も検査で比べるので止めずに出力する
                Row(w, "raised", Num(n), exc.GetType().Name,
                    exc.Message.Replace("\n", "\\n", StringComparison.Ordinal));
            }
        }
        Row(w, "end", Num(n));
        return 0;
    }

    private static void Result(TextWriter w, int n, ReplayOwnershipResult r) =>
        Row(w, "result", Num(n), "requested=" + Join(r.Requested), "missing=" + Join(r.Missing),
            "changed=" + Num(r.Changed), "unchanged=" + Num(r.Unchanged), "without_side=" + Num(r.WithoutSide));

    private static List<long> Ids(string text)
    {
        var ids = new List<long>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
            ids.Add(long.Parse(part.Trim(), NumberStyles.Integer, Inv));
        return ids;
    }

    private static string? Text(string[] cells, int index) =>
        index < cells.Length && cells[index] != Nil ? cells[index] : null;

    private static long? Long(string[] cells, int index)
    {
        var t = Text(cells, index);
        return t is null ? null : long.Parse(t, NumberStyles.Integer, Inv);
    }

    private static string Show(long? v) => v is null ? Nil : Num(v.Value);

    private static string Join(IReadOnlyList<long> values) =>
        values.Count == 0 ? "" : string.Join(",", values.Select(Num));

    private static string Num(long value) => value.ToString(Inv);

    private static void Row(TextWriter w, params string[] cells) =>
        w.Write(string.Join("\t", cells) + "\n");
}
