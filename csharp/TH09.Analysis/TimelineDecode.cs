namespace TH09.Analysis;

/// <summary>主リングに記録したビット列を値に直す。</summary>
/// <remarks>列ごとの型と有効ビットは<c>AnalysisTables.DecodeSpecPacked</c>で決まる。</remarks>
public static class TimelineDecode
{
    /// <summary>1つの列の読み方。</summary>
    /// <param name="FlagMask">この列を読めたtickに立つ<c>flags</c>のビット。0なら常に読めたとみなす。</param>
    /// <param name="Kind">型。f = float / s = 符号付き整数 / u = 符号なし整数。</param>
    public readonly record struct Spec(uint FlagMask, char Kind);

    private static readonly Dictionary<string, Spec> Specs = BuildSpecs();

    /// <summary>主リングの列の名前。レコードの中の並び順。</summary>
    public static readonly string[] RecordFields = Packed.Lines(AnalysisTables.RecordFieldsPacked);

    private static Dictionary<string, Spec> BuildSpecs()
    {
        var map = new Dictionary<string, Spec>(StringComparer.Ordinal);
        foreach (var f in Packed.Rows(AnalysisTables.DecodeSpecPacked, 3, nameof(AnalysisTables.DecodeSpecPacked)))
        {
            map[f[0]] = new Spec(uint.Parse(f[1]), f[2] switch
            {
                "f32" => 'f',
                "s32" => 's',
                "u32" => 'u',
                _ => throw new InvalidDataException("知らない種別: " + f[2]),
            });
        }
        return map;
    }

    /// <summary>列の読み方。知らない列なら例外にする。</summary>
    public static Spec SpecOf(string name) =>
        Specs.TryGetValue(name, out var s) ? s
        : throw new KeyNotFoundException($"主リングにそんな語はありません: {name}"
                                         + $"（似た綴り: {Nearest(name)}）");

    private static string Nearest(string name)
    {
        var hits = RecordFields.Where(n => n.Contains(name, StringComparison.Ordinal)
                                        || name.Contains(n, StringComparison.Ordinal)).Take(3).ToList();
        return hits.Count == 0 ? "なし" : string.Join(" / ", hits);
    }

    /// <summary>読み方の表の件数。0なら表を読めていない。</summary>
    public static int SpecCount => Specs.Count;

    /// <summary>1tick分のビット列を値に直す。</summary>
    /// <remarks>
    /// <paramref name="flags"/>の対応するビットが0なら欠測にする。そのとき<paramref name="raw"/>に入っている0はゲームの値ではない。
    /// 符号付きの列では「値なし」を表す<c>-999999</c>も欠測にする。
    /// </remarks>
    public static TickValue Decode(string name, uint raw, uint flags) => Decode(SpecOf(name), raw, flags);

    /// <summary>列の読み方を調べ済みのときに使う。1列をまとめて直すときに速い。</summary>
    public static TickValue Decode(in Spec spec, uint raw, uint flags)
    {
        if (spec.FlagMask != 0 && (flags & spec.FlagMask) == 0) return TickValue.Missing;
        if (spec.Kind == 'f') return TickValue.Float(BitConverter.UInt32BitsToSingle(raw));
        if (spec.Kind == 's')
        {
            int v = unchecked((int)raw);
            return v == AnalysisTables.Sentinel ? TickValue.Missing : TickValue.Int(v);
        }
        return TickValue.Int(raw);
    }
}
