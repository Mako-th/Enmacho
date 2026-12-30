using System.Globalization;
using Microsoft.Data.Sqlite;

namespace TH09.Record;

/// <summary><see cref="SessionDelete"/>と<see cref="ScanResultsClear"/>を台本のとおりに動かし、結果をTSVで出す検査用のコマンド。</summary>
/// <remarks>
/// 台本は1行に1つの命令をタブ区切りで書く。<c>#</c>で始まる行は読まない。Layer 0を使わないときは<c>-</c>を書く。
/// <c>delete</c>、Layer 0、カンマ区切りの<c>session_id</c>: マッチを消す
/// <c>reset</c>、Layer 0、<c>all</c>か<c>scans</c>: reset-allかreset-scansと同じように空にする
/// <c>nextid</c>: 次の<c>session_id</c>を採番する
/// <c>floor</c>、Layer 0: Layer 0にある最大の<c>session_id</c>を読む
/// 実際に消すので、本物の本体DBやLayer 0がある場所は開く前に断る。
/// </remarks>
public static class SessionDeleteDump
{
    public const string Flag = "--session-delete";

    /// <summary>台本でLayer 0を使わないことを表す文字。</summary>
    public const string NoLayer0 = "-";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <param name="dbPath">合成した本体DB。</param>
    /// <returns>
    /// 0 = 台本の最後まで実行した
    /// 1 = 引数か台本の誤り
    /// 3 = 本物の記録がある場所を指定した
    /// 4 = 本体DBの形式番号のため断られた。理由は標準エラーに出す
    /// </returns>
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

        // 途中まで消してから断ることがないように、台本のパスを最初に全部調べる
        foreach (var guard in Guards(dbPath, lines))
        {
            Console.Error.WriteLine(guard);
            return 3;
        }
        if (!File.Exists(dbPath))
        {
            // OpenReadWriteはファイルがなければ作ってしまうので先に調べる
            Console.Error.WriteLine("本体DBがありません: " + dbPath);
            return 1;
        }

        Row(w, "fact", "db", Path.GetFullPath(dbPath));
        Row(w, "fact", "real_main_db", Paths.Default.MainDb);
        Row(w, "fact", "real_layer0_db", Paths.Default.Layer0Db);

        using var db = RecordDb.OpenReadWrite(dbPath);
        // 新しすぎる形式のDBは断り、古い形式のDBは進めてから消す
        try
        {
            SchemaVersion.PrepareWithoutLock(db);
        }
        catch (RecordSchemaException exc)
        {
            Console.Error.WriteLine(exc.Message);
            return 4;
        }
        var conn = db.Connection;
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
                    case "delete":
                        {
                            var layer0 = cells[1] == NoLayer0 ? null : cells[1];
                            var ids = ParseIds(cells.Length > 2 ? cells[2] : "");
                            var logs = new List<string>();
                            var r = SessionDelete.Run(conn, ids, layer0, logs.Add);
                            foreach (var line in logs) Row(w, "log", Num(n), line);
                            Row(w, "result", Num(n),
                                "deleted=" + Join(r.Deleted),
                                "layer0_rows=" + Num(r.Layer0Rows),
                                "floor=" + Num(r.Floor),
                                "seeded=" + (r.Seeded ? "1" : "0"),
                                "tombstoned=" + Join(r.Tombstoned),
                                "without_tombstone=" + Join(r.WithoutTombstone),
                                "running=" + Join(r.Running));
                            break;
                        }
                    case "nextid":
                        Row(w, "nextid", Num(n), Num(Repository.NextSessionId(conn)));
                        break;
                    case "floor":
                        {
                            var warn = new List<string>();
                            var layer0 = cells[1] == NoLayer0 ? null : cells[1];
                            var value = Repository.Layer0SessionFloor(layer0, warn.Add);
                            foreach (var line in warn) Row(w, "log", Num(n), line);
                            Row(w, "floor", Num(n), Num(value));
                            break;
                        }
                    case "reset":
                        {
                            var layer0 = cells[1] == NoLayer0 ? null : cells[1];
                            var all = cells.Length > 2 && cells[2] == "all";
                            var counts = ScanResultsClear.Count(conn, all);
                            Row(w, "counts", Num(n), "session_ids=" + Join(counts.SessionIds),
                                "all=" + (all ? "1" : "0"), "job_rows=" + Num(counts.JobRows),
                                "item_rows=" + Num(counts.ItemRows),
                                "replay_rows=" + Num(counts.ReplayRows),
                                "replay_path_rows=" + Num(counts.ReplayPathRows));
                            var rr = ScanResultsClear.Run(conn, counts, layer0);
                            Row(w, "result", Num(n), "deleted=" + Join(rr.Deleted),
                                "layer0_rows=" + Num(rr.Layer0Rows));
                            break;
                        }
                    default:
                        // 知らない命令を飛ばすと、何も実行しない台本でも検査に合格してしまう
                        Console.Error.WriteLine("知らない命令です（" + n + "行目）: " + verb);
                        return 1;
                }
            }
            catch (Exception exc)
            {
                // 例外も結果として型の名前まで出し、次の命令に進む
                Row(w, "raised", Num(n), exc.GetType().Name,
                    exc.Message.Replace("\n", "\\n", StringComparison.Ordinal));
            }
        }
        Row(w, "end", Num(n));
        return 0;
    }

    /// <summary>本物の記録がある場所を指しているパスごとに断る理由を返す。なければ空。</summary>
    /// <remarks>検査では本物のフォルダの中の存在しない名前を渡す。断れなかったときにも本物のファイルを開かないため。</remarks>
    private static List<string> Guards(string dbPath, List<string[]> lines)
    {
        var bad = new List<string>();
        if (RealDbGuard.IsRealPlace(dbPath))
            bad.Add("本物の記録がある場所は受け付けません（合成のDBを渡してください）: " + dbPath);
        foreach (var cells in lines)
        {
            if (cells.Length < 2) continue;
            if (cells[0] is not ("delete" or "floor" or "reset")) continue;
            if (cells[1] == NoLayer0) continue;
            if (RealDbGuard.IsRealPlace(cells[1]))
                bad.Add("本物の記録がある場所は受け付けません（合成のLayer 0を渡してください）: "
                        + cells[1]);
        }
        return bad;
    }

    private static List<long> ParseIds(string text)
    {
        var ids = new List<long>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
            ids.Add(long.Parse(part.Trim(), NumberStyles.Integer, Inv));
        return ids;
    }

    private static string Join(IReadOnlyList<long> values) =>
        values.Count == 0 ? "" : string.Join(",", values.Select(Num));

    private static string Num(long value) => value.ToString(Inv);

    private static void Row(TextWriter w, params string[] cells) =>
        w.Write(string.Join("\t", cells) + "\n");
}
