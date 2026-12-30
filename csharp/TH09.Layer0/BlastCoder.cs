namespace TH09.Layer0;

/// <summary>爆風の列を読み書きする。このtickに消えた敵のどれが爆発したかだけを書き、爆風の値は敵から計算する。</summary>
/// <remarks>
/// 爆風の種類は1tick前の敵の種類の下位16ビットのbit0を1にした値。
/// ワードのビットは次のとおり。計算と合わない爆風は値をそのまま書く。
/// bit0: 爆風がある。bit1: サイド（0 = 1P。1 = 2P）。bit2: ゲームが渡した中心座標が敵の座標と一致した
/// bit8〜15: 敵の枠 + 1。bit16〜23: 敵の種類のbit16〜23
/// </remarks>
/// <param name="columns">列の番号ごとの値。読み取りでは戻した値をここに入れる。</param>
/// <param name="slots">爆風の枠ごとの列の番号。x・y・種類・ワードの4つ。</param>
/// <param name="things">サイドごとの敵・弾など。敵（<c>Class</c> = 0）だけを使う。</param>
/// <param name="ghosts">サイドごとの消えた敵。座標は消えたtickも動いたとして求めた位置。</param>
internal sealed class BlastCoder(uint[][] columns, int ticks, int[][] slots, Thing[][] things, List<(int Tick, int Slot, uint X, uint Y)>[] ghosts)
{
    private readonly BitModels _bits = new(256), _six = new(8 * 64);
    private readonly record struct Death(uint X, uint Y, uint Kind, uint Word, int Context);

    // 値が変わらない列は読み取りのときは要素が1つしかない
    private static uint Of(uint[] c, int t) => c.Length == 1 ? c[0] : c[t];

    /// <summary>値をビット数と残りのビットに分けて読み書きする。<paramref name="six"/>はビット数の確率を選ぶ番号。</summary>
    private uint Number<T>(ref T c, int six, uint value) where T : IBlobCoder, allows ref struct
    {
        int length = c.Six(_six, six * 64, ColumnCodec.BitLength(value));
        if (length > 32) throw new InvalidDataException("爆風の数が長すぎます");
        return length < 2 ? (uint)length : 1u << (length - 1) | c.Raw(value & ((1u << (length - 1)) - 1), length - 1);
    }

    /// <summary>予測との差を読み書きして値を返す。</summary>
    private uint Near<T>(ref T c, int six, uint value, uint guess) where T : IBlobCoder, allows ref struct =>
        ColumnCodec.Restore(Number(ref c, six, ColumnCodec.MissOf(value, guess)), guess);

    public void Run<T>(ref T c, bool writing) where T : IBlobCoder, allows ref struct
    {
        var at = new int[2];
        var deaths = new List<Death>();
        var kinds = new int[2][];
        for (int s = 0; s < 2; s++)
        {
            kinds[s] = new int[256];
            Array.Fill(kinds[s], -1);
            foreach (var z in things[s]) if (z.Class == 0) kinds[s][z.Slot] = z.Kind;
        }
        var row = new uint[4];
        for (int t = 0; t < ticks; t++)
        {
            deaths.Clear();
            // このtickに消えた敵ごとに爆発した場合の爆風の値を計算する
            for (int s = 0; s < 2; s++)
                for (var list = ghosts[s]; at[s] < list.Count && list[at[s]].Tick <= t; at[s]++)
                {
                    var g = list[at[s]];
                    uint kind = t > 0 && kinds[s][g.Slot] >= 0 ? Of(columns[kinds[s][g.Slot]], t - 1) : 0;
                    // 0x4DC0のビットが1つもない敵は妖精かリリーホワイト。ほかの敵とは爆発する確率を分けて学習する
                    deaths.Add(new Death(g.X, g.Y, kind & 0xFFFF | 1, (uint)(5 | s << 1 | (g.Slot + 1) << 8) | (kind >> 16 & 0xFF) << 16, (kind & 0x4DC0) != 0 ? 1 : 0));
                }
            int count = 0;
            if (writing) while (count < slots.Length && Of(columns[slots[count][3]], t) != 0) count++;

            // 消えた敵のうち爆発したものを順に選ぶ。敵の順と合わない爆風は後でそのまま書く
            int from = 0, done = 0;
            for (int i = 0; i < deaths.Count; i++)
            {
                var d = deaths[i];
                bool on = writing && done < count && Of(columns[slots[done][3]], t) == d.Word && Of(columns[slots[done][2]], t) == d.Kind;
                if (!c.Bit(ref _bits[d.Context], on)) continue;
                if (done == slots.Length) throw new InvalidDataException("爆風が枠より多くあります");
                if (writing) (row[0], row[1]) = (Of(columns[slots[done][0]], t), Of(columns[slots[done][1]], t));
                if (!c.Bit(ref _bits[8], row[0] == d.X && row[1] == d.Y)) (d, from) = (d with { X = Near(ref c, 0, row[0], d.X), Y = Near(ref c, 1, row[1], d.Y) }, 1);
                if (!writing) (columns[slots[done][0]][t], columns[slots[done][1]][t], columns[slots[done][2]][t], columns[slots[done][3]][t]) = (d.X, d.Y, d.Kind, d.Word);
                done++;
            }
            int rest = count - done;
            if (!c.Bit(ref _bits[16 + (deaths.Count > 0 ? 1 : 0)], rest > 0)) continue;
            rest = (int)Number(ref c, 2, (uint)rest);
            for (; rest > 0; rest--, done++)
            {
                if (done >= slots.Length) throw new InvalidDataException("爆風が枠より多くあります");
                for (int p = 0; p < 4; p++) row[p] = c.Raw(writing ? Of(columns[slots[done][p]], t) : 0, 32);
                if (!writing) for (int p = 0; p < 4; p++) columns[slots[done][p]][t] = row[p];
            }
        }
    }
}
