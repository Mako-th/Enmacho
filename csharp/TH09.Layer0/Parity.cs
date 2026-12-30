using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace TH09.Layer0;

/// <summary>復号した列のフィンガープリントを1行1レコードのファイルに書き、2つのファイルを突き合わせる。</summary>
/// <remarks>
/// 列の値をそのまま書くと数十GBから数百GBになる（計算上）のでSHA-256にする。
/// フィンガープリントだけでは両方とも空のときも一致になる。値の数も書き、0なら不合格にする。
/// 列の値のフィンガープリントは次の順に作る。
/// 1. 列を名前のOrdinal順に並べる
/// 2. 列ごとにUTF-8の列名・0x00・値の数（u64）・値（u32の並び）をつなぐ。数はリトルエンディアン
/// 3. 全部の列をつないだもののSHA-256を取る
/// 列名も入れるので列の入れ替わりや名前の取り違えも見つかる。
/// </remarks>
public static class Parity
{
    public const string Version = "th09-layer0-parity-v1";

    /// <summary>セグメントか被弾窓の1つ分。ファイルの1行になる。</summary>
    /// <param name="Kind">T = セグメント、W = 被弾窓。</param>
    /// <param name="SessionId">マッチの番号。</param>
    /// <param name="No">セグメントか被弾窓の番号。</param>
    /// <param name="TickCount">tick数。</param>
    /// <param name="ColumnCount">列の数。</param>
    /// <param name="Words">全部の列の値の数。</param>
    /// <param name="ColumnDigest"><see cref="Parity.ColumnDigest"/>の値。</param>
    /// <param name="ListDigest"><see cref="Parity.ListDigest"/>の値。</param>
    public readonly record struct Row(string Kind, long SessionId, long No, int TickCount,
                                      int ColumnCount, long Words, string ColumnDigest, string ListDigest)
    {
        public string ToLine() => string.Join('\t',
        [
            Kind,
            SessionId.ToString(CultureInfo.InvariantCulture),
            No.ToString(CultureInfo.InvariantCulture),
            TickCount.ToString(CultureInfo.InvariantCulture),
            ColumnCount.ToString(CultureInfo.InvariantCulture),
            Words.ToString(CultureInfo.InvariantCulture),
            ColumnDigest,
            ListDigest,
        ]);

        public static Row Parse(string line)
        {
            var f = line.Split('\t');
            if (f.Length != 8) throw new InvalidDataException("記録の列数が8ではありません: " + line);
            return new Row(f[0], long.Parse(f[1]), long.Parse(f[2]), int.Parse(f[3]),
                           int.Parse(f[4]), long.Parse(f[5]), f[6], f[7]);
        }

        public string Key => Kind + ":" + SessionId + ":" + No;
    }

    /// <summary>列の値と名前のフィンガープリント。列の並び順が違うだけなら同じ値になる。</summary>
    public static string ColumnDigest(TickColumns columns)
    {
        using var sha = SHA256.Create();
        var names = columns.Names.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var head = new byte[8];
        foreach (var name in names)
        {
            var col = columns[name];
            var nameBytes = Encoding.UTF8.GetBytes(name);
            sha.TransformBlock(nameBytes, 0, nameBytes.Length, null, 0);
            sha.TransformBlock([0], 0, 1, null, 0);
            BinaryPrimitives.WriteUInt64LittleEndian(head, (ulong)col.LongLength);
            sha.TransformBlock(head, 0, 8, null, 0);
            var raw = new byte[col.Length * 4];
            if (BitConverter.IsLittleEndian) Buffer.BlockCopy(col, 0, raw, 0, raw.Length);
            else for (int i = 0; i < col.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * 4), col[i]);
            sha.TransformBlock(raw, 0, raw.Length, null, 0);
        }
        sha.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
    }

    /// <summary>列名の一覧のフィンガープリント。列の並び順が違えば別の値になる。</summary>
    public static string ListDigest(ColumnList list) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(list.Text))).ToLowerInvariant();

    // ------------------------------------------------------------------ 書く

    public static void WriteRows(string path, IEnumerable<Row> rows, string side, string dbPath,
                                 IEnumerable<string>? notes = null)
    {
        using var w = new StreamWriter(path, false, new UTF8Encoding(false));
        w.WriteLine("# " + Version);
        w.WriteLine("# side=" + side);
        w.WriteLine("# db=" + dbPath);
        foreach (var n in notes ?? []) w.WriteLine("# " + n);
        w.WriteLine("# 列: kind\tsession_id\tno\ttick_count\tcolumns\twords\tcolumn_sha256\tlist_sha256");
        long records = 0, words = 0;
        foreach (var r in rows) { w.WriteLine(r.ToLine()); records++; words += r.Words; }
        w.WriteLine($"# totals records={records} words={words}");
    }

    public static List<Row> ReadRows(string path)
    {
        var rows = new List<Row>();
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            if (line.Length == 0 || line[0] == '#') continue;
            rows.Add(Row.Parse(line));
        }
        return rows;
    }

    // ------------------------------------------------------------------ 突き合わせる

    public sealed class Report
    {
        public int Total;
        public int MatchedColumns;
        public int MatchedLists;
        public long WordsCompared;
        public readonly List<string> Problems = [];
        public bool Ok => Total > 0 && Problems.Count == 0
                          && MatchedColumns == Total && MatchedLists == Total;
    }

    /// <summary>2つの記録を突き合わせる。違いは省かずに全部<see cref="Report.Problems"/>に入れる。</summary>
    /// <param name="python">基準にする記録。</param>
    /// <param name="csharp">比べる記録。</param>
    public static Report Compare(List<Row> python, List<Row> csharp)
    {
        var rep = new Report();
        var byKey = new Dictionary<string, Row>(StringComparer.Ordinal);
        foreach (var r in csharp)
        {
            if (byKey.ContainsKey(r.Key)) { rep.Problems.Add($"C# 側に同じ鍵が2度出ています: {r.Key}"); continue; }
            byKey[r.Key] = r;
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var p in python)
        {
            rep.Total++;
            seen.Add(p.Key);
            if (!byKey.TryGetValue(p.Key, out var c))
            {
                rep.Problems.Add($"{p.Key}: C# 側に無い");
                continue;
            }
            // 値が1つもないレコードはフィンガープリントが同じでも何も比べていないので不合格にする
            if (p.Words == 0 || c.Words == 0)
            {
                rep.Problems.Add($"{p.Key}: 語数が0（基準={p.Words} / csharp={c.Words}）。これは一致ではなく、測れていません");
                continue;
            }
            bool bad = false;
            if (p.TickCount != c.TickCount)
            { rep.Problems.Add($"{p.Key}: tick_countが違う 基準={p.TickCount} csharp={c.TickCount}"); bad = true; }
            if (p.ColumnCount != c.ColumnCount)
            { rep.Problems.Add($"{p.Key}: 列数が違う 基準={p.ColumnCount} csharp={c.ColumnCount}"); bad = true; }
            if (p.Words != c.Words)
            { rep.Problems.Add($"{p.Key}: 語数が違う 基準={p.Words} csharp={c.Words}"); bad = true; }

            if (string.Equals(p.ColumnDigest, c.ColumnDigest, StringComparison.Ordinal)) rep.MatchedColumns++;
            else { rep.Problems.Add($"{p.Key}: 列のフィンガープリントが違う 基準={p.ColumnDigest[..16]}… csharp={c.ColumnDigest[..16]}…"); bad = true; }

            if (string.Equals(p.ListDigest, c.ListDigest, StringComparison.Ordinal)) rep.MatchedLists++;
            else { rep.Problems.Add($"{p.Key}: 列の名前の一覧が違う 基準={p.ListDigest[..16]}… csharp={c.ListDigest[..16]}…"); bad = true; }

            if (!bad) rep.WordsCompared += p.Words;
        }
        foreach (var c in csharp)
        {
            if (!seen.Contains(c.Key)) rep.Problems.Add($"{c.Key}: 基準側に無い");
        }
        return rep;
    }
}
