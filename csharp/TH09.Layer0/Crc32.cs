using System.Buffers.Binary;

namespace TH09.Layer0;

/// <summary>CRC-32（IEEE 802.3の多項式。<c>zlib.crc32</c>と同じ値）。</summary>
/// <remarks>
/// System.IO.Hashingはパッケージの追加が要るので使わない。
/// 被弾窓1本で数十MBを計算するので8バイトずつ表を引く方法（slicing-by-8）にする。
/// </remarks>
public static class Crc32
{
    private static readonly uint[] Table = BuildTable();

    private static uint[] BuildTable()
    {
        var table = new uint[8 * 256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        for (int i = 256; i < table.Length; i++)
        {
            uint c = table[i - 256];
            table[i] = table[c & 0xFF] ^ (c >> 8);
        }
        return table;
    }

    public static uint Compute(ReadOnlySpan<byte> data) => Append(0, data);

    /// <summary><paramref name="crc"/>までのデータの後ろに<paramref name="data"/>をつないだCRC-32（<c>zlib.crc32(data, crc)</c>と同じ）。</summary>
    public static uint Append(uint crc, ReadOnlySpan<byte> data)
    {
        var t = Table;
        uint c = ~crc;
        while (data.Length >= 8)
        {
            uint a = c ^ BinaryPrimitives.ReadUInt32LittleEndian(data);
            uint b = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
            c = t[7 * 256 + (int)(a & 0xFF)] ^ t[6 * 256 + (int)(a >> 8 & 0xFF)]
                ^ t[5 * 256 + (int)(a >> 16 & 0xFF)] ^ t[4 * 256 + (int)(a >> 24)]
                ^ t[3 * 256 + (int)(b & 0xFF)] ^ t[2 * 256 + (int)(b >> 8 & 0xFF)]
                ^ t[256 + (int)(b >> 16 & 0xFF)] ^ t[(int)(b >> 24)];
            data = data[8..];
        }
        foreach (byte b in data) c = t[(c ^ b) & 0xFF] ^ (c >> 8);
        return ~c;
    }
}
