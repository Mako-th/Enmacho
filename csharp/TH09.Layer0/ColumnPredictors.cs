using System.Runtime.CompilerServices;
using static TH09.Layer0.Floats;

namespace TH09.Layer0;

// 書き込みと読み取りで同じ予測をし、残差だけをblobに書く。式を変えると前に書いたblobが読めなくなるのでColumnCodec.Encodingの名前も変える
// 計算に使うのはfloatとdoubleの四則と平方根だけ。ほかの数学関数は実装ごとに結果が違うことがあり、別の環境で書いたblobを読めなくなる

/// <summary>floatのビット列の計算。</summary>
internal static class Floats
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Float(uint bits) => BitConverter.UInt32BitsToSingle(bits);

    /// <summary>1tick前からの移動量。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Move(uint[] c, int t) => (double)Float(c[t]) - Float(c[t - 1]);

    /// <summary>floatに丸めてビット列にする。有限でなければ<paramref name="otherwise"/>。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Bits(double value, uint otherwise)
    {
        float f = (float)value;
        return float.IsFinite(f) ? BitConverter.SingleToUInt32Bits(f) : otherwise;
    }
}

/// <summary>動いている区間に最小二乗法で当てはめた2次か3次の曲線。次の値を予測する。</summary>
/// <remarks>引数の<c>order</c>は係数の数（3 = 2次、4 = 3次）。係数の更新に使う重みは区間の何tick目かだけで決まるので表にしておく。</remarks>
internal struct CurveFit
{
    private const int Most = 96;
    private double _p, _v, _a, _j;   // 1tick先を0としたときの値と1・2・3階の差分
    private int _n;
    // 直前のGuessが返した値
    public uint Said;

    private static readonly double[][] Gains = [Build(3), Build(4)];

    // 重みの表を作る。曲線を差分の形で持つと足し算だけで次のtickへ進められる
    private static double[] Build(int order)
    {
        var gains = new double[Most * 4];
        var c = new double[4, 4];
        for (int i = 0; i < order; i++) c[i, i] = 1e12;
        for (int n = 0; n < Most; n++)
        {
            double s = c[0, 0] + 1;
            var k = new double[4];
            for (int i = 0; i < order; i++) gains[n * 4 + i] = k[i] = c[i, 0] / s;
            var d = new double[4, 4];
            for (int i = 0; i < order; i++) for (int j = 0; j < order; j++) d[i, j] = c[i, j] - k[i] * c[0, j];
            for (int i = 0; i + 1 < order; i++) for (int j = 0; j < order; j++) d[i, j] += d[i + 1, j];
            for (int j = 0; j + 1 < order; j++) for (int i = 0; i < order; i++) d[i, j] += d[i, j + 1];
            for (int i = 0; i < order; i++) for (int j = 0; j < order; j++) c[i, j] = (d[i, j] + d[j, i]) * 0.5;
        }
        // 予測は1tick進めた後に使うので更新する量も1tick進めておく。
        for (int n = 0; n < Most; n++) for (int i = 0; i + 1 < order; i++) gains[n * 4 + i] += gains[n * 4 + i + 1];
        return gains;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Guess(int order, uint last) => Said = _n >= order ? Bits(_p, last) : last;

    /// <summary>値を渡して1tick進める。予測が大きく外れたらそこから新しい区間を始める。</summary>
    public void See(int order, uint value)
    {
        double e = Float(value) - _p, size = Float(value);
        if (_n >= order && !(Math.Abs(e) <= 2e-4 + 4e-7 * Math.Abs(size)) || _n > 0 && !(Math.Abs(e) < 64)) { this = default; e = size; }
        if (_n == 0) { (_p, _n) = (size, 1); return; }
        var g = Gains[order - 3];
        int at = Math.Min(_n, Most - 1) * 4;
        double v = _v + _a, a = _a + _j;
        _p += _v + g[at] * e;
        _v = v + g[at + 1] * e;
        _a = a + g[at + 2] * e;
        _j += g[at + 3] * e;
        _n++;
    }
}

/// <summary>座標の予測。</summary>
/// <remarks>
/// 通常の予測は次の6通りを計算し、直近の残差がいちばん小さいものを使う。
/// - 等速
/// - 直前の3tickからの外挿
/// - 一定の角度ずつ曲がる動き
/// - 当てはめた2次の曲線
/// - 当てはめた3次の曲線
/// - 停止
/// 残差が大きいときは書き込み側が代わりの予測（<see cref="Other"/>）を試し、使った番号をblobに書く。
/// </remarks>
internal struct PositionPredictor
{
    /// <summary>代わりの予測の数。</summary>
    public const int Ways = 15;

    // 座標がfloatに丸められているので速度は範囲（_low〜_high）で持つ。_oldSpeedは速度が変わる前に続いていた速度
    private double _low, _high, _oldSpeed;
    // 直前の移動量、その前の移動量、曲がり方（LearnTurn）
    private double _move, _move2, _turn;
    private bool _hasSpeed, _hasTurn;
    private int _count, _held;
    private uint _last;
    // 予測ごとの残差の移動平均（Learn）
    private int _missSpeed, _missCurve, _missStill, _missTurn;
    private uint _bySpeed, _byCurve, _byTurn;
    private CurveFit _two, _three;
    private int _missTwo, _missThree;

    /// <summary>枠が空かどうか（空なら座標が0）。</summary>
    public readonly bool Empty => _last == 0;

    /// <summary>直前の値。</summary>
    public readonly uint Last => _last;

    /// <summary>枠に物が出たときに呼ぶ。</summary>
    public void Born(uint value)
    {
        this = default;
        _last = value;
        _count = 1;
        _two.See(3, value);
        _three.See(4, value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private readonly uint Moved(double move) => Bits(Float(_last) + move, _last);

    /// <summary>通常の予測。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Guess()
    {
        _bySpeed = _hasSpeed ? Moved((_low + _high) * 0.5) : _last;
        _byCurve = _count >= 3 ? Moved(_move + _move - _move2) : _last;
        _byTurn = _hasTurn ? Moved(_turn * _move - _move2) : _byCurve;
        uint best = _bySpeed;
        int miss = _missSpeed;
        if (_missCurve < miss) { miss = _missCurve; best = _byCurve; }
        if (_missTurn < miss) { miss = _missTurn; best = _byTurn; }
        uint two = _two.Guess(3, _last), three = _three.Guess(4, _last);
        if (_missTwo < miss) { miss = _missTwo; best = two; }
        if (_missThree < miss) { miss = _missThree; best = three; }
        return _missStill < miss ? _last : best;
    }

    /// <summary>代わりの予測。計算できなければ直前の値を返す。</summary>
    /// <remarks>
    /// 0 = 止まる
    /// 1 = 速度が変わる前の速度に戻る
    /// 2 = 速度の半分
    /// 3と4 = 出現の演出が終わるtickの動き（<see cref="See"/>）
    /// 5 = 直前の移動量から前の速度を引いた動き
    /// 6 = 速度の2倍
    /// 7 = 逆向き
    /// 8以降は同じtickに出た物の移動量を使う。
    /// 8 = 同じ
    /// 9 = 逆向き
    /// 10 = 同じ割合で速度が変わる
    /// 11 = 同じ移動量から、直前のtickの座標の差（この物 − 相手の物）の7分の1を引く
    /// 12 = 同じ移動量に、直前のtickの座標の差を足す
    /// 13と14 = 速さが同じとみなしてxの動きからyの動きを求める
    /// </remarks>
    public readonly uint Other(int way, in Mates mates, int t)
    {
        double speed = (_low + _high) * 0.5;
        switch (way)
        {
            case 0: return _last;
            case 1: return Moved(_oldSpeed);
            case 2: return Moved(speed * 0.5);
            case 3: return Moved(speed * 3);
            case 4: return Moved(speed * 3.5);
            case 5: return Moved(_move - _oldSpeed);
            case 6: return Moved(speed * 2);
            case 7: return Moved(-speed);
        }

        // ここから下は同じtickに出た物の動きを使う。なければ1つ前の座標の列を使う
        var m = mates.First ?? mates.Near;
        if (m is null || t < 1 || m[t] == 0 || m[t - 1] == 0) return _last;
        double its = Move(m, t);
        switch (way)
        {
            case 8: return Moved(its);
            case 9: return Moved(-its);
            case 10:
                if (t < 2 || m[t - 2] == 0) return _last;
                double before = Move(m, t - 1);
                return before == 0 ? _last : Moved(speed * (its / before));
            case 11: return Moved(its - ((double)Float(_last) - Float(m[t - 1])) / 7);
            case 12: return Moved(its + (double)Float(_last) - Float(m[t - 1]));
        }

        if (mates.X is not { } x || mates.FirstX is not { } itsX || x[t] == 0 || itsX[t] == 0 || itsX[t - 1] == 0) return _last;
        double vx = Move(x, t), itsVx = Move(itsX, t), rest = its * its + itsVx * itsVx - vx * vx;
        if (!(rest > 0)) return _last;
        double vy = Math.Sqrt(rest);
        return Moved(way == 13 ? vy : -vy);
    }

    /// <summary>実際の値を渡して学習させる。<see cref="Guess"/>の後に必ず1回呼ぶ。</summary>
    /// <param name="way">使った代わりの予測の番号。通常の予測なら負の数。</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void See(uint value, int way)
    {
        Learn(ref _missSpeed, value, _bySpeed);
        Learn(ref _missCurve, value, _byCurve);
        Learn(ref _missTurn, value, _byTurn);
        Learn(ref _missStill, value, _last);
        Learn(ref _missTwo, value, _two.Said);
        Learn(ref _missThree, value, _three.Said);
        _two.See(3, value);
        _three.See(4, value);

        double moved = (double)Float(value) - Float(_last), speed = (_low + _high) * 0.5;
        bool settled = _hasSpeed && _held >= 2;
        if (way is 3 or 4)
        {
            // 出現の演出が終わるtickは演出中の速度と通常の速度の和だけ動く。演出中の速度は通常の0.5倍か0.4倍なので次のtickからの速度は2倍か2.5倍になる
            double times = way == 3 ? 2 : 2.5;
            _low *= times;
            _high *= times;
            if (settled) _oldSpeed = speed;
            _held = 1;
        }
        else if (Narrow(ref _low, ref _high, ref _hasSpeed, value, moved)) _held++;
        else
        {
            if (settled) _oldSpeed = speed;
            _held = 1;
        }

        _hasTurn = _count >= 3 && _move != 0 && LearnTurn((moved + _move2) / _move);
        _move2 = _move;
        _move = moved;
        _last = value;
        if (_count < 3) _count++;
    }

    // 一定の角度ずつ曲がる物は続く3つの移動量の「前後の和 ÷ 真ん中」が一定になる
    private bool LearnTurn(double turn)
    {
        if (!(Math.Abs(turn) <= 4)) return false;
        _turn = _hasTurn ? _turn + (turn - _turn) * 0.25 : turn;
        return true;
    }

    /// <summary>残差のビット数の移動平均を更新する。整数で計算するために拡大した値なので予測どうしの比較にだけ使う。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Learn(ref int miss, uint value, uint guess) =>
        miss += (ColumnCodec.BitLength(ColumnCodec.MissOf(value, guess)) << 4) - (miss >> 2);

    /// <summary>1tickの移動量から速度がとりうる範囲を狭める。座標は丸められているので実際の移動量は丸め幅の半分まで前後にずれうる。</summary>
    /// <returns>それまでの範囲と合えば<c>true</c>。合わなければ範囲を作り直す。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Narrow(ref double low, ref double high, ref bool has, uint value, double moved)
    {
        // 1tickに64を超える変化は移動とみなさない
        if (!(Math.Abs(moved) <= 64)) { has = false; return false; }
        float size = MathF.Abs(Float(value));
        double half = ((double)Float(BitConverter.SingleToUInt32Bits(size) + 1) - size) * 0.5;
        double l = moved - half, h = moved + half;
        if (has && l <= high && h >= low)
        {
            if (l > low) low = l;
            if (h < high) high = h;
            return true;
        }
        low = l;
        high = h;
        has = true;
        return false;
    }
}

/// <summary>空の枠に物が出たときの位置の予測。同じtickに先に出た物から求める。</summary>
/// <remarks>
/// 弾の多くは中心から最初の移動量の7倍だけ手前に置かれる。速度の4倍だけ手前に置かれてから出現の演出の速度（通常の半分）で1回動くため。
/// 円や等間隔に並ぶ弾は前の3つから次が決まる。
/// </remarks>
internal static class BirthPredictor
{
    /// <summary>代わりの予測の数。</summary>
    public const int Ways = 6;

    /// <summary>手がかりがないときの予測値（128.0）。</summary>
    public const uint NoClue = 0x43000000;

    /// <summary>通常の予測。先に出た物の位置、1つ前の座標の列の値、同じ枠に前にいた物の最後の位置の順に探し、最初に見つかったものを返す。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Guess(in Mates mates, int t, uint previousLife)
    {
        if (mates.First is not null) return mates.First[t];
        return mates.Near is not null && mates.Near[t] != 0 ? mates.Near[t] : previousLife;
    }

    /// <summary>代わりの予測。計算できなければ<paramref name="guess"/>を返す。</summary>
    /// <remarks>
    /// 0と1 = 先に出た物と同じ円の上
    /// 2 = 前の2つと等間隔
    /// 3 = 前の3つと等しい角度で並ぶ
    /// 4 = 3と同じで中心から1回だけ動いた位置
    /// 5 = 前の3つからの2次の外挿
    /// </remarks>
    public static uint Other(int way, uint guess, in Mates mates, int t)
    {
        if (mates.First is not { } m1 || t + 1 >= m1.Length || m1[t + 1] == 0) return guess;
        double p1 = Float(m1[t]), v1 = Move(m1, t + 1);
        if (way <= 1)
        {
            // 円の上に並ぶとみなし、xからyを求める。
            if (mates.X is not { } x || mates.FirstX is not { } x1 || x[t] == 0 || x1[t + 1] == 0) return guess;
            double vx = Move(x1, t + 1), centerX = Float(x1[t]) + 7 * vx;
            double dx = Float(x[t]) - centerX, rest = 49 * (vx * vx + v1 * v1) - dx * dx;
            if (!(rest > 0)) return guess;
            double dy = Math.Sqrt(rest);
            return Bits(p1 + 7 * v1 + (way == 0 ? dy : -dy), guess);
        }

        if (mates.Second is not { } m2 || m2[t + 1] == 0) return guess;
        double p2 = Float(m2[t]);
        if (way == 2) return Bits(2 * p1 - p2, guess);

        if (mates.Third is not { } m3 || m3[t + 1] == 0) return guess;
        if (way == 5) return Bits(3 * (p1 - p2) + Float(m3[t]), guess);
        double v2 = Move(m2, t + 1), v3 = Move(m3, t + 1);
        if (v2 == 0) return guess;
        // 等しい角度で並ぶ弾の速度は「前後の和 ÷ 真ん中」が一定になる。
        double v = (v1 + v3) / v2 * v1 - v2;
        return Bits(way == 3 ? p1 + 7 * (v1 - v) : p1 - v1 + v, guess);
    }
}

/// <summary>自機の座標の予測。同じ入力のときの直前の速度で動かし、それまでの最小と最大を壁とみなして止める。</summary>
internal sealed class PlayerPredictor
{
    private struct Motion
    {
        public double Low, High;
        public bool Has, HitsWall;
    }

    // 速度を分けて覚える入力のビット。十字キーの0x10〜0x80、低速の0x04、0x01（メニューの決定と同じキー）
    private const uint MoveKeys = 0xF5;

    private readonly Motion[] _motions = new Motion[256];
    private uint _keys, _last;
    private double _speed;
    private float _min = float.MaxValue, _max = float.MinValue;
    private bool _any;

    public uint Guess(uint input)
    {
        _keys = input & MoveKeys;
        ref var m = ref _motions[_keys];
        _speed = (m.Low + m.High) * 0.5;
        if (!m.Has) return _last;
        float p = (float)(Float(_last) + _speed);
        if (m.HitsWall)
        {
            if (p > _max) p = _max;
            else if (p < _min) p = _min;
        }
        return Bits(p, _last);
    }

    /// <summary>実際の値を渡して学習させる。<see cref="Guess"/>の後に必ず1回呼ぶ。</summary>
    public void See(uint value)
    {
        if (_any)
        {
            ref var m = ref _motions[_keys];
            float b = Float(value);
            double moved = (double)b - Float(_last);
            // 壁に当たって短くなった移動量は速度として覚えない。
            if (m.Has && (b == _max || b == _min) && Math.Abs(moved) < Math.Abs(_speed)) m.HitsWall = true;
            else if (Math.Abs(moved) <= 64) PositionPredictor.Narrow(ref m.Low, ref m.High, ref m.Has, value, moved);
            if (b > _max) _max = b;
            if (b < _min) _min = b;
        }
        _last = value;
        _any = true;
    }
}

/// <summary>乱数の状態が現れる順番。状態は16ビットで、0から始めると65,536回で全部を1度ずつ通って0に戻る。</summary>
/// <remarks>次の状態の式は<c>0x0042AE20</c>。状態を「何番目か」に替えると1tickの差がそのまま抽選の回数になる。</remarks>
internal static class RngOrder
{
    /// <summary>状態 → 何番目か。</summary>
    public static readonly int[] IndexOf = new int[65536];

    /// <summary>何番目か → 状態。</summary>
    public static readonly uint[] StateAt = new uint[65536];

    /// <summary>状態の列を最初の状態から進めた回数の合計に置き換える。</summary>
    public static uint[] Steps(uint[] states)
    {
        var steps = new uint[states.Length];
        uint at = 0;
        for (int t = 0; t < states.Length; t++) steps[t] = at += (uint)IndexOf[states[t]] - at & 0xFFFF;
        return steps;
    }

    static RngOrder()
    {
        uint state = 0;
        for (int i = 0; i < 65536; i++)
        {
            IndexOf[state] = i;
            StateAt[i] = state;
            uint v = ((state ^ 0x9630) - 0x6553) & 0xFFFF;
            state = (v << 2 | v >> 14) & 0xFFFF;
        }
    }
}
