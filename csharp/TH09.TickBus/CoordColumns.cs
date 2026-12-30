using System.Buffers.Binary;
using System.Security.Cryptography;

namespace TH09.TickBus;

/// <summary>座標リングのレコードを「1スロットの全tick」の並びに入れ替えて読む。</summary>
/// <remarks>
/// レコードには1tickの全スロットの値が並んでいる。
/// digestは入れ替えた並びから区画ごとに取る。元のバイト列のsha256では区画の位置を取り違えていても同じ値になり、間違いが見つからない。
/// <c>state</c>だけu16なのでu32に広げる。u32として読むと隣のスロットの値が混ざり、しかも正しそうな値に見える。
/// </remarks>
public static class CoordColumns
{
    /// <summary>区画の1スロットの値をtick順に返す。</summary>
    public static uint[] Column(ReadOnlySpan<byte> raw, int count, in (string Name, int Offset, int Slots, bool IsU16) block, int slot)
    {
        if (slot < 0 || slot >= block.Slots)
            throw new TickBusLayoutException($"{block.Name}: 枠{slot}は0..{block.Slots - 1}の外です");
        var outv = new uint[count];
        int stride = CoordLayout.RecordSize;
        for (int t = 0; t < count; t++)
        {
            int at = t * stride + block.Offset + slot * (block.IsU16 ? 2 : 4);
            outv[t] = block.IsU16
                ? BinaryPrimitives.ReadUInt16LittleEndian(raw[at..])
                : BinaryPrimitives.ReadUInt32LittleEndian(raw[at..]);
        }
        return outv;
    }

    /// <summary>区画の名前ごとに、スロット順・tick順に並べた値のsha256を返す。</summary>
    public static Dictionary<string, string> BlockDigests(ReadOnlySpan<byte> raw, int count)
    {
        var outMap = new Dictionary<string, string>(StringComparer.Ordinal);
        int stride = CoordLayout.RecordSize;
        foreach (var block in CoordLayout.ColumnBlocks)
        {
            var buf = new byte[(long)block.Slots * count * 4];
            int w = 0;
            for (int slot = 0; slot < block.Slots; slot++)
            {
                for (int t = 0; t < count; t++)
                {
                    int at = t * stride + block.Offset + slot * (block.IsU16 ? 2 : 4);
                    uint v = block.IsU16
                        ? BinaryPrimitives.ReadUInt16LittleEndian(raw[at..])
                        : BinaryPrimitives.ReadUInt32LittleEndian(raw[at..]);
                    BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(w), v);
                    w += 4;
                }
            }
            outMap[block.Name] = Convert.ToHexStringLower(SHA256.HashData(buf));
        }
        return outMap;
    }

    public static string Sha256Hex(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));
}
