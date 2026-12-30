using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace TH09.Layer0;

/// <summary>blobの中身を種類ごとのバイト列に分けて書く。似た値が続くほどbrotliでよく縮むので分けている。</summary>
internal sealed class BlobWriter
{
    /// <summary>列ごとの方式（<see cref="ColumnCodec.Method"/>）と、方式によっては予測に使う別の列の番号。</summary>
    public readonly ByteWriter Head = new();

    /// <summary>値が変わらない列の値と、差で書く列の最初の値。</summary>
    public readonly ByteWriter Constants = new();

    /// <summary><c>Words</c> = 予測しない列の値。<c>Varints</c> = 予測が外れた値の差。<c>Lengths</c> = 残差のビット数。</summary>
    public readonly ByteWriter Words = new(), Varints = new(), Lengths = new();
    /// <summary>残差のビット。先頭の1は書かない。</summary>
    public readonly BitWriter Bits = new();

    /// <summary>確率を使って書いた分（レンジコーダー）。これ以上縮まないのでbrotliを通さずにblobの最後に付ける。</summary>
    public readonly RangeEncoder Model = new();

    /// <summary>残差（予測との差）をビット数と残りのビットに分けて書く。</summary>
    public void Miss(uint miss)
    {
        int length = ColumnCodec.BitLength(miss);
        Lengths.Byte((byte)length);
        Bits.Value(miss, length);
    }

    /// <summary>列の数・tick数・各バイト列の長さ・各バイト列の中身をつなぐ。<see cref="BlobReader"/>も同じ順に読む。<see cref="Model"/>は入れない。</summary>
    public ReadOnlySpan<byte> Join(int columns, int ticks)
    {
        ByteWriter[] parts = [Head, Constants, Words, Varints, Lengths, Bits.Finish()];
        var all = new ByteWriter();
        all.Var((uint)columns);
        all.Var((uint)ticks);
        foreach (var p in parts) all.Var((uint)p.Written.Length);
        foreach (var p in parts) all.Add(p.Written);
        return all.Written;
    }
}

/// <summary><see cref="BlobWriter"/>の逆。</summary>
internal ref struct BlobReader
{
    public readonly int Columns, Ticks;
    public ByteReader Head, Constants, Words, Varints, Lengths;
    public BitReader Bits;
    public RangeDecoder Model;

    /// <param name="body">brotliを展開した中身。</param>
    /// <param name="model">brotliの後ろに続く、レンジコーダーで書いた分。</param>
    public BlobReader(ReadOnlySpan<byte> body, ReadOnlySpan<byte> model)
    {
        var r = new ByteReader(body);
        Columns = (int)r.Var();
        Ticks = (int)r.Var();
        Span<int> lengths = stackalloc int[6];
        foreach (ref int length in lengths) length = (int)r.Var();
        Head = new(r.Take(lengths[0]));
        Constants = new(r.Take(lengths[1]));
        Words = new(r.Take(lengths[2]));
        Varints = new(r.Take(lengths[3]));
        Lengths = new(r.Take(lengths[4]));
        Bits = new(r.Take(lengths[5]));
        if (!r.AtEnd) throw new InvalidDataException("blobの後ろが余っています");
        Model = new(model);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Miss() => Bits.Value(Lengths.Byte());

    /// <summary>読み残したバイト列があれば例外を出す。</summary>
    public readonly void RequireEnd()
    {
        if (!Head.AtEnd || !Constants.AtEnd || !Words.AtEnd || !Varints.AtEnd
            || !Lengths.AtEnd || !Bits.AtEnd || !Model.AtEnd)
            throw new InvalidDataException("blobの中身が余っています");
    }
}

internal sealed class ByteWriter
{
    private byte[] _buffer = new byte[1 << 12];
    private int _count;

    public ReadOnlySpan<byte> Written => _buffer.AsSpan(0, _count);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Byte(byte v)
    {
        if (_count == _buffer.Length) Room(1);
        _buffer[_count++] = v;
    }

    /// <summary>7ビットずつ下の桁から書く。</summary>
    public void Var(uint v)
    {
        while (v >= 0x80) { Byte((byte)(v | 0x80)); v >>= 7; }
        Byte((byte)v);
    }

    public void U32(uint v)
    {
        Room(4);
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(_count), v);
        _count += 4;
    }

    public void Add(ReadOnlySpan<byte> bytes)
    {
        Room(bytes.Length);
        bytes.CopyTo(_buffer.AsSpan(_count));
        _count += bytes.Length;
    }

    private void Room(int more)
    {
        if (_count + more > _buffer.Length)
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, checked(_count + more)));
    }
}

internal ref struct ByteReader(ReadOnlySpan<byte> bytes)
{
    private readonly ReadOnlySpan<byte> _bytes = bytes;
    private int _at;

    public readonly bool AtEnd => _at == _bytes.Length;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte Byte() => _bytes[_at++];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Var()
    {
        uint v = 0;
        for (int shift = 0; ; shift += 7)
        {
            byte b = _bytes[_at++];
            v |= (uint)(b & 0x7F) << shift;
            if (b < 0x80) return v;
            if (shift >= 28) throw new InvalidDataException("blobの中の数が長すぎます");
        }
    }

    public uint U32()
    {
        uint v = BinaryPrimitives.ReadUInt32LittleEndian(_bytes[_at..]);
        _at += 4;
        return v;
    }

    public ReadOnlySpan<byte> Take(int count)
    {
        var part = _bytes.Slice(_at, count);
        _at += count;
        return part;
    }
}

/// <summary>ビット数の違う値を詰めて書く。先頭のビットは必ず1なので書かない。32ビットたまるごとに書き出し、先に書いた値ほど下の桁に入る。</summary>
internal sealed class BitWriter
{
    private readonly ByteWriter _bytes = new();
    private ulong _pending;
    private int _pendingBits;

    /// <param name="length"><paramref name="value"/>のビット数。</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Value(uint value, int length)
    {
        if (length <= 1) return;
        _pending |= (ulong)(value & ((1u << (length - 1)) - 1)) << _pendingBits;
        _pendingBits += length - 1;
        if (_pendingBits < 32) return;
        _bytes.U32((uint)_pending);
        _pending >>= 32;
        _pendingBits -= 32;
    }

    /// <summary>残りを書き出す。この後は書けない。</summary>
    public ByteWriter Finish()
    {
        if (_pendingBits > 0) _bytes.U32((uint)_pending);
        return _bytes;
    }
}

/// <summary><see cref="BitWriter"/>の逆。</summary>
internal ref struct BitReader(ReadOnlySpan<byte> bytes)
{
    private ByteReader _bytes = new(bytes);
    private ulong _pending;
    private int _pendingBits;

    /// <summary>最後まで読み終えたか。書き込みでは最後の32ビットの余りを0にするので0でなければ読み残しがある。</summary>
    public readonly bool AtEnd => _bytes.AtEnd && _pending == 0;

    /// <summary><paramref name="length"/>ビットの値を読む。書かれていない先頭の1を足して返す。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Value(int length)
    {
        if (length < 2) return (uint)length;
        if (length > 32) throw new InvalidDataException($"外れの長さが{length}ビットです");
        int bits = length - 1;
        if (_pendingBits < bits)
        {
            _pending |= (ulong)_bytes.U32() << _pendingBits;
            _pendingBits += 32;
        }
        uint v = (uint)(_pending & ((1UL << bits) - 1));
        _pending >>= bits;
        _pendingBits -= bits;
        return 1u << bits | v;
    }
}
