using System.Globalization;

namespace TH09.Analysis;

/// <summary><see cref="TickValue"/>の値の型。</summary>
public enum TickKind { Missing, Float, Int }

/// <summary>主リングの1つの列の1tick分の値。整数かfloatか欠測。</summary>
/// <remarks>
/// 欠測（<see cref="TickKind.Missing"/>）になるのはDLLがその列をゲームから読めなかったtickか「値なし」を表す<c>-999999</c>が入っていたtick。
/// Tick Busを読む層は<c>-999999</c>を欠測にせずそのまま返す。その値をこの型に入れるときは欠測に直す。直さないと<c>-999999</c>が本当の値として計算に入る。
/// </remarks>
public readonly struct TickValue
{
    private readonly double _float;
    private readonly long _int;
    public TickKind Kind { get; }

    private TickValue(TickKind kind, double f, long i) { Kind = kind; _float = f; _int = i; }

    public static readonly TickValue Missing = new(TickKind.Missing, 0, 0);
    public static TickValue Float(double v) => new(TickKind.Float, v, 0);
    public static TickValue Int(long v) => new(TickKind.Int, 0, v);

    public bool IsMissing => Kind == TickKind.Missing;

    /// <summary>数値として取り出す。欠測なら0で代用せずに例外にする。</summary>
    public double AsDouble => Kind switch
    {
        TickKind.Float => _float,
        TickKind.Int => _int,
        _ => throw new InvalidOperationException("欠測の値を数として読もうとした"),
    };

    /// <summary>整数として取り出す。欠測とfloatの列なら例外にする。</summary>
    public long AsLong => Kind switch
    {
        TickKind.Int => _int,
        TickKind.Float => throw new InvalidOperationException("floatの語を整数として読もうとした"),
        _ => throw new InvalidOperationException("欠測の値を整数として読もうとした"),
    };

    public override string ToString() => Kind switch
    {
        TickKind.Missing => "-",
        TickKind.Float => _float.ToString("R", CultureInfo.InvariantCulture),
        _ => _int.ToString(CultureInfo.InvariantCulture),
    };
}
