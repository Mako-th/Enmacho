using System.Globalization;
using System.Text;

namespace TH09.Replay;

/// <summary>検査が書いた台本のとおりに<see cref="ReplayOwner"/>を動かして判定の結果を出すコマンド。</summary>
/// <remarks>
/// 台本はタブ区切り。1列目が行の種類になる。
/// <c>cfg</c>: 設定の組。組の名前・<c>own_player_names</c>があるか・大文字と小文字を区別しないか・部分一致でもよいか
/// <c>ownname</c>: 組に足す「自分の名前」。組の名前・足す名前
/// <c>case</c>: 判定するリプレイ。組の名前・番号・1Pの名前・2Pの名前・名前の欄・パス
/// 読むのは台本だけ。設定ファイル・リプレイ・DBは開かずファイルも作らない。
/// 期待値は検査の側で作る。このコマンドが台本や期待値を作ると判定が間違っていても合格になりうるため。
/// </remarks>
public static class ReplayOwnerDump
{
    public const string Flag = "--dump-replay-owner";

    // 台本と出力の値の書き方。「-」 = 値がない（null）。「=」で始まる = その後ろが値。これで空の文字列（「=」だけ）とnullを区別する
    private const string Absent = "-";
    private const char Present = '=';

    /// <summary>台本を読んで判定した結果をタブ区切りで書く。戻り値はプロセスの終了コード。</summary>
    public static int Run(string scriptPath, TextWriter writer)
    {
        if (!File.Exists(scriptPath))
        {
            Console.Error.WriteLine("台本が見つかりません: " + scriptPath);
            return 1;
        }
        var rows = new List<string[]>();
        foreach (var raw in File.ReadAllLines(scriptPath, Encoding.UTF8))
        {
            var line = raw.TrimEnd('\r', '\n');
            if (line.Length == 0 || line[0] == '#') continue;
            var cells = line.Split('\t');
            for (int i = 0; i < cells.Length; i++) cells[i] = Unesc(cells[i]);
            rows.Add(cells);
        }
        // 0行で成功にすると何も検査していないのに合格に見える
        if (rows.Count == 0)
        {
            Console.Error.WriteLine("台本が0行です。測れていないので中止します。");
            return 1;
        }

        var order = new List<string>();
        var cfgs = new Dictionary<string, Combo>(StringComparer.Ordinal);
        int cases = 0, results = 0;

        // 既定の名前は設定に鍵がない組でしか使われないので検査が直接比べられるように別に出す
        for (int i = 0; i < ReplayOwner.DefaultOwnNames.Length; i++)
            Row(writer, "defname", Num(i), Present + ReplayOwner.DefaultOwnNames[i]);

        foreach (var cells in rows)
        {
            switch (cells[0])
            {
                case "cfg":
                    {
                        var combo = new Combo(
                            OwnNames: cells[2] == "1" ? new List<string>() : null,
                            IgnoreCase: Flag3(cells[3]),
                            Partial: Flag3(cells[4]));
                        cfgs[cells[1]] = combo;
                        order.Add(cells[1]);
                        break;
                    }
                case "ownname":
                    {
                        var combo = cfgs[cells[1]];
                        // own_player_namesがないと書いた組に名前が来たら台本の間違いなので止める
                        if (combo.OwnNames is null)
                            throw new InvalidOperationException("ownの鍵が無い組にownnameが来た: " + cells[1]);
                        combo.OwnNames.Add(Opt(cells[2]) ?? "");
                        break;
                    }
                case "case":
                    cases++;
                    break;
                default:
                    throw new InvalidOperationException("知らない行の種類: " + cells[0]);
            }
        }

        var resolved = new Dictionary<string, (IReadOnlyList<string> Names, bool IgnoreCase, bool Partial)>(
            StringComparer.Ordinal);
        foreach (var key in order)
        {
            var combo = cfgs[key];
            var names = ReplayOwner.OwnNames(combo.OwnNames);
            var (ignoreCase, partial) = ReplayOwner.OwnMatchOptions(combo.IgnoreCase, combo.Partial);
            resolved[key] = (names, ignoreCase, partial);
            Row(writer, "namecount", key, Num(names.Count));
            for (int i = 0; i < names.Count; i++) Row(writer, "names", key, Num(i), Present + names[i]);
            Row(writer, "opts", key, ignoreCase ? "1" : "0", partial ? "1" : "0");
        }

        foreach (var cells in rows)
        {
            if (cells[0] != "case") continue;
            var (names, ignoreCase, partial) = resolved[cells[1]];
            // 登録のときと同じくReplayResultを渡す形で呼ぶ。名前を直接渡す形だと登録で使わない処理を検査することになる
            var decoded = new ReplayResult
            {
                Status = "decoded",
                P1Name = Opt(cells[3]),
                P2Name = Opt(cells[4]),
                Name = Opt(cells[5]),
            };
            var path = Opt(cells[6]);
            int? side = ReplayOwner.OwnerSide(decoded, path, names, ignoreCase, partial);
            string source = ReplayOwner.ReplaySource(path, decoded);
            Row(writer, "res", cells[1], cells[2], side is null ? Absent : Num(side.Value), source);
            results++;
        }
        Row(writer, "end", Num(order.Count), Num(cases), Num(results));
        writer.Flush();
        return 0;
    }

    /// <summary>台本の<c>cfg</c>の1組。<c>null</c>は設定に鍵がないことを表す。</summary>
    private sealed record Combo(List<string>? OwnNames, bool? IgnoreCase, bool? Partial);

    private static string? Opt(string cell) =>
        cell == Absent ? null : cell.Length > 0 && cell[0] == Present ? cell[1..] : cell;

    private static bool? Flag3(string cell) => cell == Absent ? null : cell == "1";

    private static string Num(int v) => v.ToString(CultureInfo.InvariantCulture);

    private static void Row(TextWriter writer, params string[] cells) =>
        writer.Write(string.Join("\t", cells.Select(Esc)) + "\n");

    // TH09.Drive.SlotDump.Escと同じ規則。参照できないのでコピーしてある。検査は両方の出力を同じ関数で元に戻す
    internal static string Esc(string text) =>
        text.Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");

    /// <summary><see cref="Esc"/>を元に戻す。まとめて置き換えると戻した文字をもう一度戻してしまうので1文字ずつ読む。</summary>
    internal static string Unesc(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                char c = text[i + 1];
                if (c == '\\') { sb.Append('\\'); i++; continue; }
                if (c == 'n') { sb.Append('\n'); i++; continue; }
                if (c == 'r') { sb.Append('\r'); i++; continue; }
                if (c == 't') { sb.Append('\t'); i++; continue; }
            }
            sb.Append(text[i]);
        }
        return sb.ToString();
    }
}
