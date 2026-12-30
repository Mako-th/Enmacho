using System.Runtime.CompilerServices;

namespace TH09.Layer0;

// 環境によって結果が変わらないように確率は整数だけで計算する。式を変えると書いてあるblobを読めなくなるのでColumnCodec.Encodingの名前も変える。

/// <summary>「はい」になる確率の表。書く側と読む側が同じ順に更新するので確率そのものはblobに書かない。</summary>
/// <remarks>
/// 速く変わる確率と遅く変わる確率を1つずつ持ち、その平均を使う。どちらも65,536分のいくつかで表す。
/// 下の16ビットが遅い方、次の16ビットが速い方、上の32ビットが使った回数。
/// 使った回数が少ないうちはどちらも大きく動かす。
/// </remarks>
internal readonly struct BitModels
{
    // 1回に動かす割合の下限。速い方は1/16、遅い方は1/128
    private const uint Fastest = 65536 >> 4, Slowest = 65536 >> 7;
    private const uint MaxUses = 127;

    /// <summary>1回に動かす割合（65,536分のいくつか）。添字は使った回数。<c>1 ÷ (回数 + 1.6)</c>。</summary>
    private static readonly uint[] Rate = [.. Enumerable.Range(0, (int)MaxUses + 1).Select(n => (uint)(655360 / (10 * n + 16)))];

    private readonly ulong[] _at;

    public BitModels(int count)
    {
        _at = new ulong[count];
        Array.Fill(_at, 0x8000_8000ul);
    }

    public ref ulong this[int i] => ref _at[i];

    /// <summary>今の確率（65,536分のいくつか）。0や1に近すぎると外れたときのビット数が大きくなるので両端を少し空ける。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Of(ulong model) =>
        Math.Clamp((((uint)model >> 16) + ((uint)model & 0xFFFF)) >> 1, 24u, 65536u - 24u);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong Learned(ulong model, bool one)
    {
        uint slow = (uint)model & 0xFFFF, fast = (uint)model >> 16, uses = (uint)(model >> 32);
        uint rate = Rate[uses], fastRate = Math.Max(rate, Fastest), slowRate = Math.Max(rate, Slowest);
        if (one)
        {
            fast += (65535 - fast) * fastRate >> 16;
            slow += (65535 - slow) * slowRate >> 16;
        }
        else
        {
            fast -= fast * fastRate >> 16;
            slow -= slow * slowRate >> 16;
        }
        if (uses < MaxUses) uses++;
        return (ulong)uses << 32 | fast << 16 | slow;
    }
}

/// <summary>確率つきの「はい / いいえ」を圧縮して書く（レンジコーダー）。確率の高い方は1ビットより短くなる。</summary>
internal sealed class RangeEncoder
{
    private byte[] _to = new byte[1 << 14];
    private int _count;
    private ulong _low;
    private uint _range = uint.MaxValue;
    // まだ書いていない1バイト（_held）とその後に続く0xFFも含めた待ちのバイト数（_pending）
    private byte _held;
    private long _pending = 1;

    /// <summary>1つ書き、その結果で確率を更新する。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Bit(ref ulong model, bool one)
    {
        uint bound = (_range >> 16) * BitModels.Of(model);
        if (one) _range = bound;
        else { _low += bound; _range -= bound; }
        model = BitModels.Learned(model, one);
        while (_range < 1u << 24) { _range <<= 8; Shift(); }
    }

    /// <summary>6ビットの値を上の桁から1ビットずつ書く。確率は<paramref name="at"/>からの64個を使い、先に書いた桁ごとに分ける。</summary>
    public void Six(in BitModels models, int at, int value)
    {
        int node = 1;
        for (int b = 5; b >= 0; b--)
        {
            int bit = value >> b & 1;
            Bit(ref models[at + node], bit != 0);
            node = node << 1 | bit;
        }
    }

    // _lowの上の1バイトを取り出す。0xFFの間は後の繰り上がりで値が変わりうるので書かずに数だけ数える
    private void Shift()
    {
        if ((uint)_low < 0xFF000000 || _low >> 32 != 0)
        {
            byte carry = (byte)(_low >> 32), b = _held;
            do
            {
                if (_count == _to.Length) Array.Resize(ref _to, _count * 2);
                _to[_count++] = (byte)(b + carry);
                b = 0xFF;
            } while (--_pending != 0);
            _held = (byte)(_low >> 24);
        }
        _pending++;
        _low = (uint)_low << 8;
    }

    /// <summary>残りを書き出し、全体のバイト列を返す。この後は書けない。</summary>
    public ReadOnlySpan<byte> Finish()
    {
        for (int i = 0; i < 5; i++) Shift();
        return _to.AsSpan(1, _count - 1); // 最初の1バイトは必ず0なので返さない
    }
}

/// <summary><see cref="RangeEncoder"/>の逆。</summary>
internal ref struct RangeDecoder
{
    private readonly ReadOnlySpan<byte> _from;
    private int _at;
    private uint _code, _range;

    public RangeDecoder(ReadOnlySpan<byte> from)
    {
        _from = from;
        _range = uint.MaxValue;
        while (_at < 4) _code = _code << 8 | from[_at++];
    }

    /// <summary>過不足なく読み終えたか。正しく読んだときは残りの値が0になるのでblobが壊れていないかの検査にも使う。</summary>
    public readonly bool AtEnd => _at == _from.Length && _code == 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Bit(ref ulong model)
    {
        uint bound = (_range >> 16) * BitModels.Of(model);
        bool one = _code < bound;
        if (one) _range = bound;
        else { _code -= bound; _range -= bound; }
        model = BitModels.Learned(model, one);
        while (_range < 1u << 24) { _range <<= 8; _code = _code << 8 | _from[_at++]; }
        return one;
    }

    public int Six(in BitModels models, int at)
    {
        int node = 1;
        while (node < 64) node = node << 1 | (Bit(ref models[at + node]) ? 1 : 0);
        return node - 64;
    }
}
