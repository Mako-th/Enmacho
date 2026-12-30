namespace TH09.Analysis;

/// <summary>ソースに埋め込んだ表の文字列（<c>AnalysisTables</c>の<c>*Packed</c>）を行と列に分ける。</summary>
/// <remarks>改行が<c>\r\n</c>の場合もあるので行末の<c>\r</c>を取り除く。</remarks>
internal static class Packed
{
    /// <summary>行に分ける。空の行は返さない。</summary>
    public static string[] Lines(string text)
    {
        var raw = text.Split('\n');
        var outList = new List<string>(raw.Length);
        foreach (var line in raw)
        {
            var t = line.TrimEnd('\r');
            if (t.Length > 0) outList.Add(t);
        }
        return outList.ToArray();
    }

    /// <summary>行をタブで列に分ける。列の数が<paramref name="columns"/>と違う行があれば例外を出す。<paramref name="table"/>は例外の文に出す表の名前。</summary>
    public static IEnumerable<string[]> Rows(string text, int columns, string table)
    {
        foreach (var line in Lines(text))
        {
            var f = line.Split('\t');
            if (f.Length != columns)
                throw new InvalidDataException($"{table}の行が{columns}列でない: {line}");
            yield return f;
        }
    }

    /// <summary>2列の表を辞書にする。1列目が鍵。同じ鍵が複数あれば後の行の値になる。</summary>
    public static Dictionary<TKey, TValue> Map<TKey, TValue>(string text, string table,
        Func<string, TKey> key, Func<string, TValue> value) where TKey : notnull
    {
        var map = new Dictionary<TKey, TValue>();
        foreach (var f in Rows(text, 2, table)) map[key(f[0])] = value(f[1]);
        return map;
    }
}
