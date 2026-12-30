using static TH09.Layer0.Floats;

namespace TH09.Layer0;

/// <summary>四則演算だけで計算する三角関数。標準の関数は環境によって結果が変わることがあり、別の環境で書いたblobを読めなくなるので使わない。</summary>
internal static class Trig
{
    public const float Pi = 3.1415927f, TwoPi = 6.2831855f, HalfPi = 1.5707964f;

    /// <summary>角度を±πの範囲に折り返す。ゲームと同じ計算（<c>0x0042AED0</c>）。</summary>
    public static float Wrap(double a)
    {
        // ゲームの計算は24ビット精度なので足し引きのたびにfloatへ丸める
        float f = (float)a;
        for (int i = 0; f > Pi && i <= 16; i++) f = (float)((double)f - TwoPi);
        for (int i = 0; f < -Pi && i <= 16; i++) f = (float)((double)f + TwoPi);
        return f;
    }

    /// <summary>(x, y)の向きの角度。</summary>
    public static double Atan2(double y, double x)
    {
        double ax = x < 0 ? -x : x, ay = y < 0 ? -y : y;
        if (ax + ay == 0) return 0;
        bool steep = ay > ax;
        double q = steep ? ax / ay : ay / ax, shift = 0;
        if (q > 0.41421356237309503) (q, shift) = ((q - 1) / (q + 1), 0.7853981633974483);
        double z = q * q;
        double r = shift + q + q * z * (-3.33329491539e-1 + z * (1.99777106478e-1 + z * (-1.38776856032e-1 + z * 8.05374449538e-2)));
        if (steep) r = 1.5707963267948966 - r;
        if (x < 0) r = 3.141592653589793 - r;
        return y < 0 ? -r : r;
    }

    public static (double Sin, double Cos) SinCos(double a)
    {
        double q = a * 0.6366197723675814;
        int n = (int)(q < 0 ? q - 0.5 : q + 0.5);
        double r = a - n * 1.5707963267948966 - n * 6.123233995736766e-17, z = r * r;
        double s = r + r * z * (-1.66666666666666324348e-01 + z * (8.33333333332248946124e-03 + z * (-1.98412698298579493134e-04
                   + z * (2.75573137070700676789e-06 + z * (-2.50507602534068634195e-08 + z * 1.58969099521155010221e-10)))));
        double c = 1 - 0.5 * z + z * z * (4.16666666666666019037e-02 + z * (-1.38888888888741095749e-03 + z * (2.48015872894767294178e-05
                   + z * (-2.75573143513906633035e-07 + z * (2.08757232129817482790e-09 + z * -1.13596475577881948265e-11)))));
        return (n & 3) switch { 0 => (s, c), 1 => (c, -s), 2 => (-s, -c), _ => (-c, s) };
    }
}

/// <summary>活性化した幽霊の動き（<c>0x004418B0</c>・<c>0x00443C10</c>）。横は毎tick乱数で±0.1まで動く。縦は120tickまで速くなり続け、その後は一定。</summary>
internal static class Sway
{
    // 縦の速度の1tickごとの増え方と上限。2種類ある
    private static readonly (float Step, float Most)[] Kinds = [(-0.008333334f, -1f), (-0.0125f, -1.5f)];
    // 横の移動量。添字は乱数の状態（乱数列の何番目か）
    public static readonly float[] Move = [.. Enumerable.Range(0, 65536).Select(i => (float)((double)Gift.Symmetric(i) * 0.1f))];

    public static float Rise(int kind, int age) => age >= 120 ? Kinds[kind].Most : (float)((double)age * Kinds[kind].Step);
}

/// <summary>おくりものの弾（白弾）の式（<c>0x0040D600</c>・<c>0x0041D540</c>）。</summary>
/// <remarks>引数の<c>i</c>は乱数の状態。乱数列の何番目かで表す（<see cref="RngOrder"/>）。ゲームは続けて乱数を使うので最初の状態が分かればどの値も計算できる。</remarks>
internal static class Gift
{
    // 続く2つの状態をつないだ32ビットの乱数。先の状態が上位
    private static uint Next32(int i) => RngOrder.StateAt[(i + 1) & 0xFFFF] << 16 | RngOrder.StateAt[(i + 2) & 0xFFFF];
    /// <summary>-1〜1の乱数（<c>0x00406200</c>）。</summary>
    public static float Symmetric(int i) => (float)((double)(float)Next32(i) * (1.0 / 2147483648.0) - 1);
    /// <summary>0〜1の乱数（<c>0x00404910</c>）。</summary>
    public static float Unit(int i) => (float)((double)(float)Next32(i) * (1.0 / 4294967296.0));

    /// <summary>送り先のサイドの中の座標での行き先。</summary>
    public static (float X, float Y) Target(int i) => ((float)((double)Symmetric(i) * 136), Unit(i + 2) * 128);

    /// <summary>落ち始めるときの色。<c>true</c> = ピンク、<c>false</c> = 青。</summary>
    public static bool IsPink(int i) => Next32(i) % 3 == 0;

    /// <summary>ピンクの弾の向き。真下（π/2）を中心に±π/12。青い弾の向きは自機の位置でも変わるのでこの式では求まらない。</summary>
    public static float PinkAngle(int i) => Trig.Wrap((double)(float)((double)Symmetric(i + 2) * 0.2617994f) + Trig.HalfPi);

    /// <summary>元の速さに足す量。</summary>
    public static float SpeedNoise(int i) => (float)((double)Symmetric(i + 4) * 0.4f);

    /// <summary>小さい弾の向き。真下（π/2）を中心に±π/24。</summary>
    public static float SmallAngle(int i) => Trig.Wrap((double)(float)((double)Symmetric(i + 2) * 0.1308997f) + Trig.HalfPi);

    /// <summary>青い弾で自機の方向に足す角度（±π/14）。</summary>
    public static float AimNoise(int i) => (float)((double)Symmetric(i + 2) * 0.22439948f);

    /// <summary>落ち始めの速さ（<c>0x0040D822</c>）。下限は0.8。</summary>
    /// <param name="from">送られる前の元の速さ。</param>
    /// <param name="slow">受けるサイドのキャラによって速さが0.93倍になるかどうか。</param>
    public static float SpeedOf(int i, float from, bool small, bool slow)
    {
        float s = (float)((double)SpeedNoise(i) + from);
        if (slow) s = (float)((double)s * 0.93f);
        if (small) s = (float)((double)s + 0.3f);
        return s < 0.8f ? 0.8f : s;
    }

    /// <summary>送り出してから届くまでのtick数（<c>0x0040D5C9</c>）。</summary>
    public static readonly byte[] Flight = [.. Enumerable.Range(0, 65536).Select(i => { float d = (float)((double)(float)((double)Unit(i + 12) * 100) + 60); int n = (int)d; return (byte)(n < d ? n + 1 : n); })];

    // ポイントで送る弾の元の速さの式（0x0041D638・0x0041DE09）。「内部ランク × 1つ目の値 + 2つ目の値」の式が難易度ごとに2つある
    private static readonly (float, float)[] Formulas = [(.04f, .9f), (.04f, .9f), (.05f, 1.1f), (.05f, 1.1f), (.08f, 1.3f), (.08f, 1.3f), (.11f, 1.3f), (.1f, 1.7f), (.04f, 1.6f), (.08f, 1.5f)];
    private static float Ranked(int difficulty, int second, int rank)
    {
        var (step, start) = Formulas[difficulty * 2 + second];
        return (float)((double)(float)((double)rank * step) + start);
    }

    private static readonly (float Speed, int Difficulty, int Rank)[]?[] Orders = new (float, int, int)[]?[5 * 32 + 1];

    /// <summary>ポイントで送る弾の元の速さの一覧。いまの難易度と内部ランクに近い順に並べるので先頭に近いほど短く書ける。</summary>
    /// <param name="difficulty">難易度。まだ分からなければ-1。</param>
    /// <param name="rank">内部ランク（0〜31）。</param>
    public static (float Speed, int Difficulty, int Rank)[] Order(int difficulty, int rank)
    {
        ref var list = ref Orders[difficulty < 0 ? 160 : difficulty * 32 + rank];
        if (list is not null) return list;
        var made = new List<(float, int, int)>();
        var seen = new HashSet<float>();
        foreach (int d in difficulty < 0 ? new[] { 3, 2, 1, 0, 4 } : new[] { difficulty, 3, 2, 1, 0, 4 })
            for (int n = 0; n < 64; n++)
            {
                int r = rank + ((n & 1) == 0 ? -(n / 2) : (n + 1) / 2);
                if (r is < 0 or > 31) continue;
                for (int second = 0; second < 2; second++)
                {
                    float v = Ranked(d, second, r);
                    if (seen.Add(v)) made.Add((v, d, r));
                }
            }
        return list = [.. made];
    }

    private static (float, int)[] Sorted(Func<int, float> of, Func<int, bool>? only = null) => [.. Enumerable.Range(0, 65536).Where(i => only?.Invoke(i) ?? true).Select(i => (of(i), i)).OrderBy(x => x)];

    /// <summary>行き先のyから乱数の状態を探す表。この表と下の表は値の順に並べてあり、使うのは書き込みだけ。</summary>
    public static readonly (float Y, int At)[] ByY = Sorted(i => Target(i).Y);
    public static readonly (float Angle, int At)[] ByAngle = Sorted(PinkAngle, IsPink), BySmall = Sorted(SmallAngle);
    public static readonly (float Noise, int At)[] ByNoise = Sorted(SpeedNoise, i => !IsPink(i));
}
