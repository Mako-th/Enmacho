using System.Collections;

namespace TH09.Layer0;

/// <summary>復号した列。ない列を取得しようとすると例外を出す。</summary>
/// <remarks>列はマッチや記録のバージョンによって違う。ない列に既定値を返すと間違いに気づけない。なくてもよい列は先に<see cref="Has"/>で調べること。</remarks>
public sealed class TickColumns : IEnumerable<KeyValuePair<string, uint[]>>
{
    private readonly Dictionary<string, uint[]> _columns;

    internal TickColumns(Dictionary<string, uint[]> columns, int tickCount)
    {
        _columns = columns;
        TickCount = tickCount;
    }

    /// <summary>tick数。列を1本も要求しなかったときも記録の長さが入る。</summary>
    public int TickCount { get; }

    public int Count => _columns.Count;

    public IReadOnlyCollection<string> Names => _columns.Keys;

    /// <summary>全部の列の値の数。0なら比べて一致しても何も検証できていない。</summary>
    public long WordCount => (long)_columns.Count * TickCount;

    /// <summary>列名から列を取得する。</summary>
    /// <exception cref="KeyNotFoundException">その名前の列がない。</exception>
    public uint[] this[string word] =>
        _columns.TryGetValue(word, out var column) ? column : throw new KeyNotFoundException(Explain(word));

    public bool Has(string word) => _columns.ContainsKey(word);

    public IEnumerator<KeyValuePair<string, uint[]>> GetEnumerator() => _columns.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>u32のビット列をfloatに戻す。</summary>
    public static float AsFloat(uint bits) => BitConverter.UInt32BitsToSingle(bits);

    /// <summary>例外の文を作る。綴りの間違いに気づけるように似た列名も入れる（<c>p1_score</c>なら<c>p1_score_raw</c>）。</summary>
    private string Explain(string word)
    {
        var near = _columns.Keys
            .Where(k => k.Contains(word, StringComparison.Ordinal) || word.StartsWith(k, StringComparison.Ordinal))
            .OrderBy(k => k.Length)
            .Take(5)
            .ToArray();
        return $"`{word}`という語はありません（入っているのは{_columns.Count}列）"
               + (near.Length > 0 ? "。近い綴り: " + string.Join(" / ", near) : "");
    }
}
