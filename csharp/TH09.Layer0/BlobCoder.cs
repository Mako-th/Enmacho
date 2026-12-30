using System.Runtime.CompilerServices;
using static TH09.Layer0.Floats;

namespace TH09.Layer0;

/// <summary>blobの書き込みと読み取りを同じコードで行うためのインターフェース。</summary>
/// <remarks>書き込みでは渡された値を書いてそのまま返す。読み取りでは渡された値を使わず、blobから読んだ値を返す。呼び出し側は渡した値ではなく戻り値を使う。</remarks>
internal interface IBlobCoder
{
    /// <summary>真偽を1つ読み書きする。<paramref name="model"/>は真になる確率で、呼ぶたびに学習して変わる。</summary>
    bool Bit(ref ulong model, bool one);
    /// <summary>6ビットの値を読み書きする。確率は<paramref name="at"/>からの64個を使う。</summary>
    int Six(in BitModels models, int at, int value);

    /// <summary><paramref name="bits"/>ビットの値を確率を使わずに読み書きする。値に偏りがないときに使う。</summary>
    uint Raw(uint value, int bits);
}

internal readonly struct BlobEncoder(BlobWriter to) : IBlobCoder
{
    public bool Bit(ref ulong model, bool one) { to.Model.Bit(ref model, one); return one; }
    public int Six(in BitModels models, int at, int value)
    {
        to.Model.Six(models, at, value); return value;
    }
    public uint Raw(uint value, int bits)
    {
        // BitWriterは値の先頭に1を付けて32ビットまでしか扱えないので2回に分ける
        if (bits > 16) { to.Bits.Value(1u << 16 | value & 0xFFFF, 17); to.Bits.Value(1u << (bits - 16) | value >> 16, bits - 15); }
        else to.Bits.Value(1u << bits | value, bits + 1);
        return value;
    }
}

/// <summary>読み取り用。</summary>
/// <remarks>構造体なので渡した<see cref="BlobReader"/>の読み取り位置は進まない。使い終わったら<see cref="Model"/>と<see cref="Bits"/>を<see cref="BlobReader"/>へ書き戻す。</remarks>
internal ref struct BlobDecoder(RangeDecoder model, BitReader bits) : IBlobCoder
{
    public RangeDecoder Model = model;
    public BitReader Bits = bits;
    public bool Bit(ref ulong model, bool one) => Model.Bit(ref model);
    public int Six(in BitModels models, int at, int value) => Model.Six(models, at);
    public uint Raw(uint value, int bits)
    {
        if (bits <= 16) return Bits.Value(bits + 1) & ((1u << bits) - 1);
        uint low = Bits.Value(17) & 0xFFFF;
        return low | (Bits.Value(bits - 15) & ((1u << (bits - 16)) - 1)) << 16;
    }
}
