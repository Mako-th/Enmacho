namespace TH09.Layer0;

/// <summary>枠の物が出てからのtick数の列（レーザーとExの<c>timer</c>）を読み書きする。ゲームが動いているtickごとに1増えると予測し、外れたときだけ差を書く。</summary>
/// <param name="moving">tickごとにゲームが動いていたか。分からなければすべて<c>true</c>。</param>
internal sealed class TimerCoder(bool[] moving)
{
    private readonly BitModels _hit = new(64 * 4), _six = new(3 * 64);
    // 物が出たtickの値の予測。外れたら実際の値に直す
    private uint _first = 1;

    /// <param name="events">同じ枠のxのイベント（<see cref="SlotEvents"/>の番号）。</param>
    public void Run<T>(ref T c, uint[] column, byte[] events) where T : IBlobCoder, allows ref struct
    {
        uint value = 0;
        // 直前の2回の予測が外れたか。bit0が1回前、bit1が2回前
        int before = 0;
        for (int t = 0; t < column.Length; t++)
        {
            int e = events[t] & 63;
            bool born = e >= SlotEvents.Born, away = e is SlotEvents.Empty or SlotEvents.Gone;
            uint guess = born ? _first : away ? 0 : value + (moving[t] ? 1u : 0);
            int kind = born ? 0 : away ? 1 : moving[t] ? 2 : 3;
            if (c.Bit(ref _hit[kind * 4 + before], column[t] == guess)) { value = guess; before &= 1; before <<= 1; }
            else
            {
                value = guess + ColumnCodec.UnZigZag(Number(ref c, born ? 0 : away ? 1 : 2, ColumnCodec.ZigZag(column[t] - guess)));
                before = (before << 1 | 1) & 3;
                if (born) _first = value;
            }
            column[t] = value;
        }
    }

    private uint Number<T>(ref T c, int six, uint value) where T : IBlobCoder, allows ref struct
    {
        int length = c.Six(_six, six * 64, ColumnCodec.BitLength(value));
        if (length > 32) throw new InvalidDataException("tick数の差が長すぎます");
        return length < 2 ? (uint)length : 1u << (length - 1) | c.Raw(value & ((1u << (length - 1)) - 1), length - 1);
    }

    /// <summary>tickごとにゲームが動いていたかを敵の動きから判定する。敵の列がなければ動いていたとみなす。</summary>
    public static bool[] Moving(List<BulletSide> foes, int ticks)
    {
        var moving = new bool[ticks];
        if (foes.Count == 0) { Array.Fill(moving, true); return moving; }
        foreach (int t in foes[0].Live) moving[t] = true;
        return moving;
    }
}
