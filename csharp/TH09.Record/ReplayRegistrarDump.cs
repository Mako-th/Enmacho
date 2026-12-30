using System.Globalization;

namespace TH09.Record;

/// <summary><see cref="ReplayRegistrar"/>を台本どおりに動かす検査用のコマンド。</summary>
/// <remarks>
/// 台本は<c>csharp/tools/test_replay_registrar.py</c>が書く。タブ区切りで1行に1つの命令。空行と<c>#</c>で始まる行は読み飛ばす。
/// 本体DBに書き込むので本物の記録がある場所は断る。本物のロックの名前も断る。
/// </remarks>
public static class ReplayRegistrarDump
{
    public const string Flag = "--replay-register";

    /// <summary>台本で<c>null</c>を表す文字。空文字とは区別する。</summary>
    public const string Nil = "~";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>台本を実行する。</summary>
    /// <returns>0 = 最後まで実行した、1 = 引数か台本の誤り、3 = 本物の場所かロックの名前を渡された。</returns>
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
        if (RealDbGuard.IsRealPlace(dbPath))
        {
            Console.Error.WriteLine(
                "本物の記録がある場所は受け付けません（合成のDBを渡してください）: " + dbPath);
            return 3;
        }
        foreach (var cells in lines)
        {
            if (cells.Length < 2 || cells[0] != "signal") continue;
            if (!ScanLedger.IsRealLockName(cells[1])) continue;
            Console.Error.WriteLine(
                "検査用の名前しか受け付けません（本物のロックの名前を読むだけでも、"
                + "取り違えて握ったときに動いている監視・走査・watcherを止めてしまう）: " + cells[1]);
            return 3;
        }

        // now <時刻>・owndirs <自分のフォルダ>…・excluded <登録しないsha256>…はOpenに渡すのでどの行にあっても先に読む
        string? fixedNow = null;
        var ownDirs = new List<string>();
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cells in lines)
        {
            if (cells.Length >= 2 && cells[0] == "now") fixedNow = cells[1];
            if (cells.Length >= 2 && cells[0] == "owndirs") ownDirs.AddRange(cells.Skip(1));
            if (cells.Length >= 2 && cells[0] == "excluded") excluded.UnionWith(cells.Skip(1));
        }

        Row(w, "fact", "db", Path.GetFullPath(dbPath));
        Row(w, "fact", "real_main_db", Paths.Default.MainDb);
        Row(w, "fact", "clock", fixedNow ?? "(default)");
        Row(w, "fact", "mtime_link_method", ReplayRegistrar.MtimeLinkMethod);
        Row(w, "fact", "scan_link_method", ScanLink.Method);

        using var registrar = ReplayRegistrar.Open(
            dbPath, fixedNow is null ? null : () => fixedNow,
            ownDirs: ownDirs, excluded: () => excluded);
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
                    case "now":
                    case "owndirs":
                    case "excluded":
                        break;
                    case "register":
                    {
                        var r = registrar.Register(cells[1], Facts(cells, WholeFileSha256Hex(cells[1])));
                        Row(w, "register", Num(n),
                            "replay_id=" + Num(r.ReplayId),
                            "replay_inserted=" + Flag01(r.ReplayInserted),
                            "path_inserted=" + Flag01(r.PathInserted),
                            "source=" + r.Source,
                            "owner_side=" + (r.OwnerSide is null ? Nil : Num(r.OwnerSide.Value)),
                            "is_own=" + (r.IsOwn is null ? Nil : Num(r.IsOwn.Value)),
                            "link=" + LinkText(r.Link),
                            "excluded=" + Flag01(r.Excluded));
                        break;
                    }
                    case "sweep":
                    {
                        var rows = registrar.SweepMissing(cells.Skip(1));
                        Row(w, "sweep", Num(n), "rows=" + Num(rows));
                        break;
                    }
                    case "signal":
                        // signal <ロックの名前>: 走査中の合図が出ているかを読むだけで、合図は出さない
                        Row(w, "signal", Num(n), cells[1],
                            Flag01(ScanLedger.IsSignalled(cells[1])));
                        break;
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

    /// <summary><c>register</c>の行を<see cref="ReplayFacts"/>にする。項目の順番は検査が書く順番と同じにする。</summary>
    private static ReplayFacts Facts(string[] c, string sha256) => new(
        Status: c[2],
        Decoded: c[3] == "1",
        Source: c[4],
        OwnerSideAuto: Int(c, 5),
        Mode: Long(c, 6),
        Difficulty: Long(c, 7),
        PlayerName: Text(c, 8),
        ReplayDate: Text(c, 9),
        P1Char: Long(c, 10),
        P2Char: Long(c, 11),
        P1Name: Text(c, 12),
        P2Name: Text(c, 13),
        DecodedJson: Text(c, 14) ?? "",
        Sha256: sha256);

    /// <summary>ファイル全体のSHA-256。<c>TH09.Replay.ReplayKey</c>と同じ値になる。<c>TH09.Record</c>は<c>TH09.Replay</c>を参照しないのでここで計算する。</summary>
    private static string WholeFileSha256Hex(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                                          1 << 20, FileOptions.SequentialScan);
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream));
    }

    private static string LinkText(ReplayLinkResult? link) =>
        link is null
            ? "none"
            : string.Create(Inv, $"{link.SessionId}/{link.Confidence}/{link.Seconds}/{Flag01(link.Written)}");

    private static string? Text(string[] cells, int index) =>
        index < cells.Length && cells[index] != Nil ? cells[index] : null;

    private static long? Long(string[] cells, int index)
    {
        var t = Text(cells, index);
        return t is null ? null : long.Parse(t, Inv);
    }

    private static int? Int(string[] cells, int index)
    {
        var t = Text(cells, index);
        return t is null ? null : int.Parse(t, Inv);
    }

    private static string Flag01(bool value) => value ? "1" : "0";

    private static string Num(long value) => value.ToString(Inv);

    private static void Row(TextWriter w, params string[] cells) =>
        w.Write(string.Join("\t", cells) + "\n");
}
