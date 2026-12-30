using System.Security.Cryptography;
using TH09.Layer0;
using TH09.Record.Generated;
using TH09.TickBus;

namespace TH09.Record;

/// <summary>被弾窓をLayer 0に保存するときの列の名前。</summary>
/// <remarks>
/// 座標リングの区画（<see cref="CoordLayout.ColumnBlocks"/>）の1つの枠が1列になる。名前は枠の名前と区画の名前をつないだもの（1Pの最初の弾のx座標なら<c>p1_b0_x</c>）。
/// 列は区画ごとにまとめて並べる。枠ごとにx・y・kind・stateを並べるより圧縮後の大きさが小さい。
/// 名前と順番は決まったものから変えてはいけない。<see cref="SelfCheck"/>が列の数とsha256で調べる。
/// </remarks>
public static class CoordColumnNames
{
    /// <summary><c>x</c> / <c>y</c> / <c>kind</c> / <c>state</c>を持つ枠の名前（1,938個）。順番は<see cref="CoordLayout.Slots"/>の説明と同じ。</summary>
    /// <remarks>
    /// <c>pN_b0</c>〜 = 弾
    /// <c>pN_e0</c>〜 = 敵
    /// <c>pN_l0</c>〜 = レーザー
    /// <c>ex0</c>〜 = Ex。1Pと2Pが同じ配列を使い、枠の番号ではどちらのものか分からないので<c>pN_</c>を付けない
    /// <c>pN_s0</c>〜 = 自機ショット
    /// </remarks>
    public static readonly IReadOnlyList<string> SlotBases = MakeSlotBases();

    /// <summary><see cref="SlotBases"/>の中でレーザーが始まる位置。</summary>
    public static readonly int LaserBase = 2 * CoordLayout.SideSlots;

    public static readonly int ExBase = 2 * CoordLayout.SideSlots + CoordLayout.LaserTotal;

    public static readonly int ShotBase =
        2 * CoordLayout.SideSlots + CoordLayout.LaserTotal + CoordLayout.ExSlots;

    /// <summary>爆風の名前（<c>blast0</c>〜<c>blast31</c>）。番号はゲームの配列の番号ではなく、そのtickに作られた順番。</summary>
    public static readonly IReadOnlyList<string> BlastBases =
        [.. Enumerable.Range(0, CoordLayout.BlastSlots).Select(i => "blast" + i.ToString())];

    /// <summary>危険物リスト（当たり判定の候補の一覧）の名前（<c>p1_h0</c>〜<c>p2_h127</c>の256個）。番号はそのtickにリストへ登録された順番。</summary>
    public static readonly IReadOnlyList<string> HitlistBases =
        [.. Enumerable.Range(0, 2).SelectMany(side =>
               Enumerable.Range(0, CoordLayout.HitlistSlots)
                         .Select(i => $"p{side + 1}_h{i}"))];

    /// <summary>区画ごとの列の名前。順番は<see cref="CoordLayout.ColumnBlocks"/>と同じ。</summary>
    public static readonly IReadOnlyList<string[]> Groups = MakeGroups();

    public static readonly IReadOnlyList<string> All = [.. Groups.SelectMany(g => g)];

    /// <summary><see cref="All"/>をLayer 0に書くときの形にしたもの。作るのに時間がかかるので使い回す。</summary>
    public static readonly ColumnList List = new(All);

    /// <summary>座標リングから読んだバイト列を列ごとの値に並べ替える。</summary>
    /// <remarks>
    /// 座標は丸めず、floatのビットのまま入れる。保存するときの<c>quant</c>にも、floatのビットのままであることを表す名前（<see cref="HitWindowConst.QuantRawF32"/>）を渡す。違う名前だと読む側が値を変換してしまい、誤った座標になる。
    /// tickの順に読む。列ごとに読むと離れた場所を飛び飛びに読むことになり、キャッシュが使われず遅い。
    /// u16とu32の読み分けは<see cref="CoordColumns.Column"/>と<see cref="CoordColumns.BlockDigests"/>にもある。変えるときは全部直す。
    /// </remarks>
    public static Dictionary<string, uint[]> WindowColumns(ReadOnlySpan<byte> raw, int count)
    {
        var names = All;
        var cols = new uint[names.Count][];
        for (int i = 0; i < cols.Length; i++) cols[i] = new uint[count];

        int stride = CoordLayout.RecordSize;
        for (int t = 0; t < count; t++)
        {
            int at = 0;
            var rowSpan = raw.Slice(t * stride, stride);
            foreach (var block in CoordLayout.ColumnBlocks)
            {
                for (int slot = 0; slot < block.Slots; slot++)
                {
                    int off = block.Offset + slot * (block.IsU16 ? 2 : 4);
                    cols[at++][t] = block.IsU16
                        ? System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(rowSpan[off..])
                        : System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(rowSpan[off..]);
                }
            }
            if (at != names.Count)
                throw new InvalidDataException(
                    $"区画から出た列が{at}本（名前は{names.Count}本）。区画と名前の並びが1対1ではありません。");
        }

        var outMap = new Dictionary<string, uint[]>(names.Count, StringComparer.Ordinal);
        for (int i = 0; i < names.Count; i++) outMap[names[i]] = cols[i];
        return outMap;
    }

    /// <summary>列の数と順番が決まったものと同じかを調べる。違えば例外を出す。</summary>
    /// <remarks>調べないと11,977本の列が1つずつずれて保存されても例外が出ない。どの値も正しそうに見えるので後からも気づけない。</remarks>
    public static void SelfCheck()
    {
        if (All.Count != HitWindowConst.ColumnNameCount)
            throw new InvalidDataException(
                $"保存する列が{All.Count}本（基準側は{HitWindowConst.ColumnNameCount}本）。");
        var got = Fingerprint();
        if (!string.Equals(got, HitWindowConst.ColumnNamesSha256, StringComparison.Ordinal))
            throw new InvalidDataException(
                $"列名の並びが基準側と違います（こちら{got[..12]}… / あちら{HitWindowConst.ColumnNamesSha256[..12]}…）。");
        var dup = All.GroupBy(x => x, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null)
            throw new InvalidDataException($"列名{dup.Key}が{dup.Count()}本あります（名前で引くので片方が黙って消えます）。");
    }

    /// <summary>列の名前を改行でつないだ文字列のsha256。</summary>
    public static string Fingerprint() =>
        Convert.ToHexStringLower(SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(string.Join("\n", All))));


    private static string[] MakeSlotBases()
    {
        var names = new List<string>(CoordLayout.Slots);
        for (int side = 1; side <= 2; side++)
        {
            for (int i = 0; i < CoordLayout.BulletSlots; i++) names.Add($"p{side}_b{i}");
            for (int i = 0; i < CoordLayout.EnemySlots; i++) names.Add($"p{side}_e{i}");
        }
        for (int side = 1; side <= 2; side++)
            for (int i = 0; i < CoordLayout.LaserSlots; i++) names.Add($"p{side}_l{i}");
        for (int i = 0; i < CoordLayout.ExSlots; i++) names.Add($"ex{i}");
        for (int side = 1; side <= 2; side++)
            for (int i = 0; i < CoordLayout.ShotSlots; i++) names.Add($"p{side}_s{i}");
        if (names.Count != CoordLayout.Slots)
            throw new InvalidDataException($"共有スロットが{names.Count}本（期待{CoordLayout.Slots}本）。");
        return [.. names];
    }

    /// <summary>区画の名前から列の名前の後半を作る。<c>laser_angle</c>は<c>_angle</c>、<c>x</c>は<c>_x</c>になる。</summary>
    private static string SuffixOf(string blockName)
    {
        int us = blockName.IndexOf('_');
        return "_" + (us >= 0 ? blockName[(us + 1)..] : blockName);
    }

    private static string[][] MakeGroups()
    {
        var groups = new List<string[]>();
        foreach (var block in CoordLayout.ColumnBlocks)
        {
            // flagsは枠ごとではなくtickごとに1つ。主リングにも別のflagsがあるので保存するときの名前を変える
            if (string.Equals(block.Name, "flags", StringComparison.Ordinal))
            {
                groups.Add([HitWindowConst.CoordFlagsColumn]);
                continue;
            }
            var suffix = SuffixOf(block.Name);
            IReadOnlyList<string> bases;
            if (block.Name.StartsWith("laser_", StringComparison.Ordinal))
                bases = Span(LaserBase, CoordLayout.LaserTotal);
            else if (block.Name.StartsWith("ex_", StringComparison.Ordinal))
                bases = Span(ExBase, CoordLayout.ExSlots);
            else if (block.Name.StartsWith("shot_", StringComparison.Ordinal))
                bases = Span(ShotBase, CoordLayout.ShotTotal);
            else if (block.Name.StartsWith("blast_", StringComparison.Ordinal))
                bases = BlastBases;
            else if (block.Name.StartsWith("hitlist_", StringComparison.Ordinal))
                bases = HitlistBases;
            else
                bases = SlotBases;
            if (bases.Count != block.Slots)
                throw new InvalidDataException(
                    $"区画{block.Name}は{block.Slots}枠なのに基底名が{bases.Count}本です。");
            groups.Add([.. bases.Select(b => b + suffix)]);
        }
        return [.. groups];
    }

    private static List<string> Span(int from, int count) =>
        [.. SlotBases.Skip(from).Take(count)];
}
