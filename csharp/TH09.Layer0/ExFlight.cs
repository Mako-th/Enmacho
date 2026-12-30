using static TH09.Layer0.Floats;

namespace TH09.Layer0;

/// <summary>Exが相手のサイドへ飛んでいく間の曲線（<c>0x0042AF80</c>）。90tickで行き先に着く。</summary>
/// <remarks>
/// 曲がり方は乱数の状態1つで決まる。行き先も同じ状態から決まることがある（<see cref="Target"/>。<c>0x00441910</c>など）。
/// 計算はゲームと同じ順で行い、足し算と掛け算のたびにfloatへ丸める。末尾の桁までゲームと同じ値にするため。
/// </remarks>
/// <param name="State">乱数の状態。乱数列の何番目かで表す（<see cref="RngOrder"/>）。</param>
/// <param name="EndX">飛んでいる間の座標での行き先。着いた後の座標（<paramref name="LandX"/>）に左のサイドなら160、右のサイドなら480を足した値。</param>
/// <param name="EndY">同じく行き先のy。<paramref name="LandY"/>に16を足した値。</param>
/// <param name="LandX">着いた後の座標での行き先。着いたサイドの中の座標。</param>
/// <param name="From">記録の最初のtickが曲線の何tick目か。被弾窓が始まる前に飛び始めていれば0より大きい。</param>
internal readonly record struct Flight(int State, float StartX, float StartY, float EndX, float EndY, float LandX, float LandY, int From)
{
    public const int Ticks = 90;

    // 曲線の端の接線。長さは0〜192、向きは±π。乱数を4つ使う
    public static (float X, float Y) Tangent(int i)
    {
        float length = Gift.Unit(i) * 192;
        var (sin, cos) = Trig.SinCos((float)((double)Gift.Symmetric(i + 2) * Trig.Pi));
        return ((float)(cos * length), (float)(sin * length));
    }

    /// <summary>着いたサイドの中の座標での行き先。</summary>
    /// <param name="kind">yの範囲。0 = 0〜128、1 = 128〜328。xの式はどのExも同じ。</param>
    public static (float X, float Y) Target(int state, int kind) => ((float)((double)Gift.Symmetric(state + 8) * 136),
        kind == 0 ? Gift.Unit(state + 10) * 128 : (float)((double)(Gift.Unit(state + 10) * 200) + 128));

    /// <summary>曲線の重み。起点・行き先・起点の接線・行き先の接線の順。</summary>
    public static (float A, float B, float C, float D) Weights(int k)
    {
        float s = (float)(k / 90.0), two = s + s, m = s - 1, one = 1 - s;
        return ((float)(1 + two) * m * m, (float)(3 - two) * s * s, one * one * s, m * s * s);
    }

    // 重みを掛けた4つの和。ゲームに合わせてxとyで足す順番を変える
    public static float At(int k, float start, float end, float leave, float land, bool isY)
    {
        var (a, b, c, d) = Weights(k);
        float p = a * start, q = b * end, r = c * leave, t = d * land;
        return isY ? (float)((float)((float)(t + q) + r) + p) : (float)((float)((float)(q + p) + t) + r);
    }

    public float Axis(int k, bool isY)
    {
        var (leave, land) = (Tangent(State), Tangent(State + 4));
        return isY ? At(k, StartY, EndY, leave.Y, land.Y, true) : At(k, StartX, EndX, leave.X, land.X, false);
    }
}

/// <summary>1本の座標の列が曲線の上を飛んでいるかどうかと次が曲線の何tick目かを覚える。</summary>
internal struct Flying
{
    private Flight _on;
    private int _next;
    // _still = ゲームが止まっているとみなしているか、_ahead = 止まっていないときの次の値
    private bool _still, _isY;
    private uint _ahead;

    public bool On { readonly get; private set; }

    public void Start(in Flight f, bool isY)
    {
        (_on, _next, _still, _isY, On) = (f, f.From, false, isY, true);
        Ahead();
    }

    // 着いたtickの値は曲線の値ではなく着いたサイドの中の座標になる
    private void Ahead() => _ahead = BitConverter.SingleToUInt32Bits(_next > Flight.Ticks ? _isY ? _on.LandY : _on.LandX : _on.Axis(_next, _isY));

    /// <summary>次のtickの予測値。止まっている間は同じ値が続くとみなす。</summary>
    public readonly uint Guess(uint last) => _still ? last : _ahead;

    /// <summary>止まっているかどうかが変わったとみなしたときの予測値。</summary>
    public readonly uint Other(uint last) => _still ? _ahead : last;

    /// <summary>実際の値を渡して1tick進める。</summary>
    /// <returns>曲線がまだ続くかどうか。曲線から外れるか行き先に着くと終わる。</returns>
    public bool See(uint value, uint last)
    {
        if (Math.Abs((double)Float(value) - Float(_ahead)) < 1e-3)
        {
            _still = false;
            if (++_next > Flight.Ticks + 1) On = false; else Ahead();
        }
        else if (value == last) _still = true;
        else On = false;
        return On;
    }
}

/// <summary>曲線を読み書きする。乱数の状態と起点は前の曲線との差で書く。</summary>
internal sealed class FlightCoder
{
    private readonly BitModels _bits = new(64), _six = new(64 * 8);
    private readonly Dictionary<(int Column, int Tick), Flight> _started = [];
    private Flight _last;
    private int _lastTick = -1;

    /// <summary>この列でこのtickに始まった曲線。なければ<c>null</c>。</summary>
    public Flight? Started(int column, int tick) => _started.TryGetValue((column, tick), out var f) ? f : null;

    private uint Number<T>(ref T c, int six, uint value) where T : IBlobCoder, allows ref struct
    {
        int length = c.Six(_six, six * 64, ColumnCodec.BitLength(value));
        if (length > 32) throw new InvalidDataException("曲線の数が長すぎます");
        return length < 2 ? (uint)length : 1u << (length - 1) | c.Raw(value & ((1u << (length - 1)) - 1), length - 1);
    }

    private float Near<T>(ref T c, int six, float value, float guess) where T : IBlobCoder, allows ref struct =>
        Float(ColumnCodec.Restore(Number(ref c, six, ColumnCodec.MissOf(BitConverter.SingleToUInt32Bits(value), BitConverter.SingleToUInt32Bits(guess))), BitConverter.SingleToUInt32Bits(guess)));

    /// <summary>Exが出たtickで曲線を飛ぶかどうかと曲線の値を読み書きする。</summary>
    /// <param name="found">書き込みのときに見つけた曲線。なければ<c>null</c>。読み取りでは使わない。</param>
    /// <returns>始まった曲線。曲線を飛ばないExなら<c>null</c>。</returns>
    public Flight? Run<T>(ref T c, int column, int tick, Flight? found) where T : IBlobCoder, allows ref struct
    {
        if (!c.Bit(ref _bits[_lastTick == tick ? 1 : 0], found is not null)) return null;
        var f = found ?? default;
        bool same = _lastTick == tick;
        int from = c.Bit(ref _bits[2], f.From == 0) ? 0 : (int)c.Raw((uint)f.From, 7);
        int state = _last.State + (int)ColumnCodec.UnZigZag(Number(ref c, same ? 0 : 1, ColumnCodec.ZigZag((uint)(short)(f.State - _last.State)))) & 0xFFFF;
        var start = (X: Near(ref c, same ? 2 : 3, f.StartX, _last.StartX), Y: Near(ref c, same ? 2 : 3, f.StartY, _last.StartY));
        bool right = c.Bit(ref _bits[4], f.EndX - f.LandX > 320);
        bool known = c.Bit(ref _bits[5], Way(f) >= 0);
        float landX, landY;
        if (known) (landX, landY) = Flight.Target(state, c.Bit(ref _bits[6], Way(f) == 1) ? 1 : 0);
        else (landX, landY) = (Near(ref c, 4, f.LandX, 0), Near(ref c, 4, f.LandY, 128));
        var made = new Flight(state, start.X, start.Y, (float)((right ? 480.0 : 160.0) + landX), (float)(16.0 + landY), landX, landY, from);
        _started[(column, tick)] = made;
        (_last, _lastTick) = (made, tick);
        return made;
    }

    // 行き先がどちらの式と一致するか（Targetのkind）。どちらとも違えば-1
    private static int Way(in Flight f)
    {
        for (int i = 0; i < 2; i++) if (Flight.Target(f.State, i) == (f.LandX, f.LandY)) return i;
        return -1;
    }
}

/// <summary>1本のExの座標の列で使う曲線。blobに曲線を書くのはxの列だけ。yの列は同じ枠のxの曲線を使う。</summary>
/// <param name="x">同じ枠のxの列の番号。いまの列がxなら-1。</param>
/// <param name="others">同じ枠のyと経過tick数の列。xの列を書き込むときに使う。</param>
internal sealed class Curves(FlightCoder flights, int column, int x, (uint[] Y, uint[] Timer)? others)
{
    public bool IsY => x >= 0;

    public Flight? Write(BlobWriter to, uint[] values, int t)
    {
        if (IsY) return flights.Started(x, t);
        var into = new BlobEncoder(to);
        return flights.Run(ref into, column, t, others is var (y, timer) ? FlightFinder.Find(values, y, t, (int)timer[t] - 1) : null);
    }

    public Flight? Read(ref BlobReader r, int t)
    {
        if (IsY) return flights.Started(x, t);
        var from = new BlobDecoder(r.Model, r.Bits);
        var found = flights.Run(ref from, column, t, null);
        r.Model = from.Model;
        r.Bits = from.Bits;
        return found;
    }
}

/// <summary>座標の列から曲線を逆算する。書き込みだけが使う。</summary>
/// <remarks>
/// 1. 最小二乗法で起点・行き先・2つの接線を求める
/// 2. 接線がいちばん近い乱数の状態を65,536個の中から探す
/// 3. 接線をその状態の値に固定し、起点と行き先を求め直す
/// 4. 行き先を乱数の式の値か着いた後の記録に合わせ、起点は末尾の桁まで合わせる
/// </remarks>
internal static class FlightFinder
{
    // 乱数の状態ごとの2つの接線。起点の接線のxの順に並べて二分探索で探す
    private static readonly (float X, float Y, float X2, float Y2, int At)[] ByLeave =
        [.. Enumerable.Range(0, 65536).Select(i => { var (a, b) = (Flight.Tangent(i), Flight.Tangent(i + 4)); return (a.X, a.Y, b.X, b.Y, i); }).OrderBy(q => q.Item1)];
    private static readonly float[] Leaves = [.. ByLeave.Select(q => q.X)];

    /// <param name="from">最初のtickが曲線の何tick目か。</param>
    /// <returns>見つかった曲線。使えるtickが少ないか、近い状態がなければ<c>null</c>。</returns>
    public static Flight? Find(uint[] x, uint[] y, int t, int from)
    {
        if (from is < 0 or >= Flight.Ticks - 10) return null;
        Span<double> n = stackalloc double[16];
        Span<double> a = stackalloc double[4], b = stackalloc double[4];
        n.Clear(); a.Clear(); b.Clear();
        int k = from, count = 0, e = t;
        double oldX = 0, oldY = 0;
        for (; e < x.Length && k <= Flight.Ticks; e++)
        {
            if ((x[e] | y[e]) == 0) break;
            double px = Float(x[e]), py = Float(y[e]);
            if (e > t && x[e] == x[e - 1] && y[e] == y[e - 1]) continue;
            if (e > t && Math.Abs(px - oldX) + Math.Abs(py - oldY) > 60) break;
            (oldX, oldY) = (px, py);
            var w = Flight.Weights(k++);
            ReadOnlySpan<double> j = [w.A, w.B, w.C, w.D];
            for (int r = 0; r < 4; r++)
            {
                for (int c = 0; c < 4; c++) n[r * 4 + c] += j[r] * j[c];
                a[r] += j[r] * px;
                b[r] += j[r] * py;
            }
            count++;
        }
        if (count < 12 || !Solve(n, a, b)) return null;
        // 求めた接線の誤差の見込み。使えたtickが少ないほど大きくする
        double slack = 0.01 + 0.5 * Math.Pow(12.0 / count, 3), near = double.MaxValue;
        int found = -1, i = Array.BinarySearch(Leaves, (float)(a[2] - slack));
        for (i = i < 0 ? ~i : i; i < 65536 && Leaves[i] < a[2] + slack; i++)
        {
            ref readonly var q = ref ByLeave[i];
            double far = Math.Max(Math.Abs(q.Y - b[2]), Math.Max(Math.Abs(q.X2 - a[3]), Math.Abs(q.Y2 - b[3])) / 6);
            if (far < near) (near, found) = (far, q.At);
        }
        if (found < 0 || near > slack * 3) return null;

        // 接線が決まったので起点と行き先を求め直す
        var (leave, land) = (Flight.Tangent(found), Flight.Tangent(found + 4));
        Span<double> end = stackalloc double[4];
        for (int axis = 0; axis < 2; axis++)
        {
            var c = axis == 0 ? x : y;
            double aa = 0, ab = 0, bb = 0, ra = 0, rb = 0;
            k = from;
            for (int u = t; u < e; u++)
            {
                if (u > t && x[u] == x[u - 1] && y[u] == y[u - 1]) continue;
                var w = Flight.Weights(k++);
                double r = Float(c[u]) - (double)w.C * (axis == 0 ? leave.X : leave.Y) - (double)w.D * (axis == 0 ? land.X : land.Y);
                aa += (double)w.A * w.A; ab += (double)w.A * w.B; bb += (double)w.B * w.B; ra += w.A * r; rb += w.B * r;
            }
            double det = aa * bb - ab * ab;
            if (det < 1e-9) return null;
            (end[axis], end[axis + 2]) = ((ra * bb - rb * ab) / det, (rb * aa - ra * ab) / det);
        }
        double side = end[2] > 320 ? 480 : 160;
        var (landX, landY) = ((float)(end[2] - side), (float)(end[3] - 16));
        for (int way = 0; way < 2; way++)
        {
            var q = Flight.Target(found, way);
            if (Math.Abs(q.X - landX) < 2e-3 + slack && Math.Abs(q.Y - landY) < 2e-3 + slack) { (landX, landY) = q; break; }
        }
        // 着いた後の値の方が正確なので記録にあればそれを使う
        if (k > Flight.Ticks && e < x.Length && Math.Abs(Float(x[e]) - landX) < 1e-3 && Math.Abs(Float(y[e]) - landY) < 1e-3) (landX, landY) = (Float(x[e]), Float(y[e]));
        var f = new Flight(found, (float)end[0], (float)end[1], (float)(side + landX), (float)(16.0 + landY), landX, landY, from);
        return f with { StartX = Best(x, f, t, e, x, y, false), StartY = Best(y, f, t, e, x, y, true) };
    }

    // 計算した値が記録と完全に一致するtickがいちばん多くなるように起点の末尾の桁を選ぶ
    private static float Best(uint[] c, Flight f, int t, int e, uint[] x, uint[] y, bool isY)
    {
        float from = isY ? f.StartY : f.StartX, best = from;
        int most = -1;
        foreach (float q in (ReadOnlySpan<float>)[from, MathF.BitIncrement(from), MathF.BitDecrement(from), MathF.Round(from), MathF.BitIncrement(MathF.BitIncrement(from)), MathF.BitDecrement(MathF.BitDecrement(from))])
        {
            if (Math.Abs(q - from) > 2e-4) continue;
            var g = isY ? f with { StartY = q } : f with { StartX = q };
            int hits = 0, k = f.From;
            for (int u = t; u < e; u++)
            {
                if (u > t && x[u] == x[u - 1] && y[u] == y[u - 1]) continue;
                if (BitConverter.SingleToUInt32Bits(g.Axis(k++, isY)) == c[u]) hits++;
            }
            if (hits > most) (most, best) = (hits, q);
        }
        return most * 3 < (e - t) ? from : best;
    }

    private static bool Solve(Span<double> n, Span<double> a, Span<double> b)
    {
        for (int p = 0; p < 4; p++)
        {
            int q = p;
            for (int r = p; r < 4; r++) if (Math.Abs(n[r * 4 + p]) > Math.Abs(n[q * 4 + p])) q = r;
            if (Math.Abs(n[q * 4 + p]) < 1e-12) return false;
            for (int c = 0; c < 4; c++) (n[p * 4 + c], n[q * 4 + c]) = (n[q * 4 + c], n[p * 4 + c]);
            (a[p], a[q], b[p], b[q]) = (a[q], a[p], b[q], b[p]);
            for (int r = 0; r < 4; r++)
            {
                if (r == p) continue;
                double f = n[r * 4 + p] / n[p * 4 + p];
                for (int c = p; c < 4; c++) n[r * 4 + c] -= f * n[p * 4 + c];
                a[r] -= f * a[p];
                b[r] -= f * b[p];
            }
        }
        for (int p = 0; p < 4; p++) { a[p] /= n[p * 5]; b[p] /= n[p * 5]; }
        return true;
    }
}
