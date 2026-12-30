using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using TH09.Record.Generated;

namespace TH09.Record;

/// <summary>表の1列の定義（<c>PRAGMA table_info</c>の1行）。</summary>
/// <param name="Type">宣言された型。大文字にそろえてある。</param>
/// <param name="Pk">主キーの何番目の列か。主キーでなければ0。</param>
public sealed record ColumnShape(string Name, string Type, int NotNull, string? Default, int Pk);

/// <summary>定義と実際のDBの差。</summary>
/// <param name="Fatal">自動では直らない差。実際のDBだけにある表や列・実際のDBに足りない列・列の型や並びの違い。</param>
/// <param name="Pending">実際のDBに足りない表。監視・走査・リプレイの登録が次にDBを開いたときに作る。</param>
public sealed record ShapeDiff(IReadOnlyList<string> Fatal, IReadOnlyList<string> Pending);

/// <summary>本体DBの表と索引を定義から作り、実際のDBの形を定義と比べる。</summary>
/// <remarks>
/// 定義は<see cref="RecordSchema.Statements"/>。
/// 定義に列を足しても既存のDBの表には足されない。既存のDBに列を足す手順を<see cref="SchemaVersion.Steps"/>にも書く。
/// </remarks>
public static class Schema
{
    /// <summary><see cref="RecordSchema.Statements"/>のSHA-256。<see cref="RecordSchema.Sha256"/>と違っていれば定義とハッシュの片方だけが変わっている。</summary>
    public static string Fingerprint()
    {
        var joined = string.Join("\n", RecordSchema.Statements);
        return Convert.ToHexStringLower(
            System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(joined)));
    }

    /// <summary>定義どおりの表と索引を持つDBを新しく作り、今の形式番号を付ける。</summary>
    /// <param name="path">作るDBのパス。既存のDBを渡すと表が足されることがあるので渡さない。</param>
    public static RecordDb CreateFrom(string path)
    {
        var db = RecordDb.OpenReadWrite(path);
        using var tx = db.Connection.BeginTransaction();
        foreach (var sql in RecordSchema.Statements)
        {
            using var cmd = db.Connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
        using (var stamp = db.Connection.CreateCommand())
        {
            stamp.Transaction = tx;
            stamp.CommandText = "PRAGMA user_version=" + SchemaVersion.Current.ToString(CultureInfo.InvariantCulture);
            stamp.ExecuteNonQuery();
        }
        tx.Commit();
        return db;
    }

    /// <summary>定義どおりの形。メモリ上に一時的なDBを作って調べる。</summary>
    public static Dictionary<string, List<ColumnShape>> ReferenceShapes()
    {
        using var db = CreateFrom(":memory:");
        return Shapes(db);
    }

    /// <summary>足りない表と索引を作る。既にある表は変えない。</summary>
    /// <remarks>列の追加と形式番号の更新は<see cref="SchemaVersion"/>が行う。</remarks>
    public static void EnsureShape(RecordDb db)
    {
        foreach (var sql in RecordSchema.Statements) RecordDb.Exec(db.Connection, IfNotExists(sql));
    }

    /// <summary><c>CREATE</c>文に<c>IF NOT EXISTS</c>を入れる。</summary>
    /// <remarks>SQLiteは<c>sqlite_master</c>に保存するときに<c>IF NOT EXISTS</c>を取り除く。定義の文もその形で書いてあるので実行する前に入れる。定義にあるのは表と普通の索引だけなので、ほかの文は例外にする。</remarks>
    internal static string IfNotExists(string sql)
    {
        foreach (var head in new[] { "CREATE TABLE ", "CREATE INDEX " })
        {
            if (sql.StartsWith(head, StringComparison.Ordinal))
                return head + "IF NOT EXISTS " + sql[head.Length..];
        }
        throw new InvalidDataException("知らない形のDDL: " + sql[..Math.Min(40, sql.Length)]);
    }


    /// <summary>表ごとの列の定義。列は表の中の並び順に入れる。</summary>
    /// <remarks>列の並びが定義と違うと<c>SELECT *</c>の結果を位置で読む処理がエラーなしで別の列を読んでしまう。そのため並びも比べる。</remarks>
    public static Dictionary<string, List<ColumnShape>> Shapes(RecordDb db)
    {
        var map = new Dictionary<string, List<ColumnShape>>(StringComparer.Ordinal);
        foreach (var table in db.TableNames())
        {
            var cols = new List<ColumnShape>();
            using var cmd = db.Connection.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info(\"{table}\")";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                cols.Add(new ColumnShape(
                    r.GetString(1),
                    (r.IsDBNull(2) ? "" : r.GetString(2)).ToUpperInvariant(),
                    r.GetInt32(3),
                    r.IsDBNull(4) ? null : r.GetValue(4).ToString(),
                    r.GetInt32(5)));
            }
            map[table] = cols;
        }
        return map;
    }

    /// <summary>定義どおりの形<paramref name="want"/>と実際のDBの形<paramref name="got"/>を比べる。</summary>
    /// <remarks>列の並びは両方にある列だけで比べる。足りない列があるときに並びの違いとしても数えないため。</remarks>
    public static ShapeDiff Compare(Dictionary<string, List<ColumnShape>> want,
                                    Dictionary<string, List<ColumnShape>> got)
    {
        var fatal = new List<string>();
        var later = new List<string>();

        foreach (var name in got.Keys.Where(k => !want.ContainsKey(k)).OrderBy(x => x, StringComparer.Ordinal))
            fatal.Add($"表 `{name}` が実DBにあるのに、定義元のどこにも `CREATE TABLE` が無い（空から作り直すと欠ける）");
        foreach (var name in want.Keys.Where(k => !got.ContainsKey(k)).OrderBy(x => x, StringComparer.Ordinal))
            later.Add($"表 `{name}` が実DBにまだ無い（次にDBを開けば作られる）");

        foreach (var name in want.Keys.Where(got.ContainsKey).OrderBy(x => x, StringComparer.Ordinal))
        {
            var a = want[name].ToDictionary(c => c.Name, StringComparer.Ordinal);
            var b = got[name].ToDictionary(c => c.Name, StringComparer.Ordinal);
            foreach (var col in b.Keys.Where(k => !a.ContainsKey(k)).OrderBy(x => x, StringComparer.Ordinal))
                fatal.Add($"`{name}.{col}` が実DBにあるのに、定義元のどこにも無い");
            foreach (var col in a.Keys.Where(k => !b.ContainsKey(k)).OrderBy(x => x, StringComparer.Ordinal))
                fatal.Add($"`{name}.{col}` が定義元にあるのに実DBに無く、後から足す仕掛けも無い（新規DBと既存DBで形が変わる）");
            foreach (var col in a.Keys.Where(b.ContainsKey).OrderBy(x => x, StringComparer.Ordinal))
            {
                if (a[col] != b[col])
                    fatal.Add($"`{name}.{col}` の形が違う（定義元{Describe(a[col])} / 実DB {Describe(b[col])}。"
                              + "並びは 型 / NOT NULL / 既定値 / 主キー）");
            }
            var orderA = want[name].Where(c => b.ContainsKey(c.Name)).Select(c => c.Name).ToList();
            var orderB = got[name].Where(c => a.ContainsKey(c.Name)).Select(c => c.Name).ToList();
            if (!orderA.SequenceEqual(orderB, StringComparer.Ordinal))
                fatal.Add($"`{name}` の列の並びが違う（定義元 [{string.Join(", ", orderA)}] / 実DB [{string.Join(", ", orderB)}]）");
        }
        return new ShapeDiff(fatal, later);
    }

    private static string Describe(ColumnShape c) =>
        $"('{c.Type}', {c.NotNull.ToString(CultureInfo.InvariantCulture)}, "
        + $"{(c.Default is null ? "None" : "'" + c.Default + "'")}, {c.Pk.ToString(CultureInfo.InvariantCulture)})";


    /// <summary>表と列の定義をTSVのファイルに書く。改行は<c>\n</c>。文字コードはBOMなしのUTF-8。</summary>
    /// <returns>書いた列の数。</returns>
    public static int WriteShapes(Dictionary<string, List<ColumnShape>> shapes, string path)
    {
        var sb = new StringBuilder();
        sb.Append("# th09-schema-shape-v1\n");
        sb.Append(CultureInfo.InvariantCulture,
                  $"# tables {shapes.Count} / columns {shapes.Sum(kv => kv.Value.Count)}\n");
        sb.Append("@table\tordinal\tname\ttype\tnotnull\tdefault\tpk\n");
        var lines = 0;
        foreach (var table in shapes.Keys.OrderBy(x => x, StringComparer.Ordinal))
        {
            var cols = shapes[table];
            for (var i = 0; i < cols.Count; i++)
            {
                var c = cols[i];
                sb.Append(CultureInfo.InvariantCulture,
                          $"{table}\t{i}\t{c.Name}\t{c.Type}\t{c.NotNull}\t{c.Default ?? "~"}\t{c.Pk}\n");
                lines++;
            }
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        return lines;
    }
}
