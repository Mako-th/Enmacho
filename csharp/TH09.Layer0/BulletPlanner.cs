using static TH09.Layer0.Floats;
using Step = TH09.Layer0.BulletCoder.Step;

namespace TH09.Layer0;

/// <summary>記録された座標から弾の向き・速さ・曲がり方を逆算し、<see cref="BulletCoder"/>がblobに書く内容を決める。</summary>
/// <remarks>
/// 使うのは書き込みだけ。逆算の結果はblobに書かれるのでこの計算を変えても既存のblobは読める。
/// 引数の<c>like</c>は曲がり方の記録。同じ種類の弾は同じ曲がり方をすることが多いので前の弾の記録を渡して試す。<c>null</c>ならまっすぐ飛ぶとみなす。
/// 速さが0でないのに座標が前のtickと同じ場合はゲームが止まっていたtickとみなして計算から除く。
/// </remarks>
internal sealed class BulletPlanner(int ticks)
{
    // 計算した座標と記録のずれがこの値以下なら式は合っているとみなして残差だけを書く
    private const double Small = 6e-5;
    private const double Degree = Math.PI / 180;

    private static int LowerBound((float, int)[] a, double v)
    {
        int lo = 0, hi = a.Length;
        while (lo < hi) { int m = (lo + hi) >> 1; if (a[m].Item1 < v) lo = m + 1; else hi = m; }
        return lo;
    }

    private static double Wrap(double a) => Math.IEEERemainder(a, 2 * Math.PI);
    // floatの刻みの半分。記録された座標に含まれる丸め誤差の上限
    private static double Half(float v) => ((double)Float((BitConverter.SingleToUInt32Bits(v) & 0x7FFFFFFF) + 1) - MathF.Abs(v)) * 0.5;
    // floatで表せる隣の値へby個分動かす
    private static float Nudge(float v, int by) => v == 0 && by < 0 ? -Float((uint)-by) : Float(BitConverter.SingleToUInt32Bits(v) + (uint)by);

    // ------------------------------------------------------------------ 1発の弾が出てから消えるまで

    private int _spawnLength;
    // Openで選んだ弾の列。_endはその弾が消えるか別の弾に替わるtick
    private uint[] _x = [], _y = [], _st = [];
    private int _end;

    private void Open(uint[] x, uint[] y, uint[] k, uint[] st, int t)
    {
        (_x, _y, _st) = (x, y, st);
        int e = t + 1;
        while (e < ticks && (x[e] | y[e] | st[e]) != 0 && !Reborn(x, y, k, st, e)) e++;
        _end = e;
    }

    /// <summary>枠の中身がこのtickで別の弾に替わったか。</summary>
    /// <remarks>
    /// 次のどれかなら替わったとみなす。
    /// - 弾源か撃った敵（stateのbit3以上）が変わる
    /// - 出現の演出（2〜4）が始まる
    /// - 消滅の演出（5）から飛行（1）に戻る
    /// - 1tickで30より遠くへ動く
    /// </remarks>
    private static bool Reborn(uint[] x, uint[] y, uint[] k, uint[] st, int t)
    {
        if (st[t] >> 3 != st[t - 1] >> 3) return true;
        uint low = st[t] & 7, was = st[t - 1] & 7;
        if (low is >= 2 and <= 4 && was is < 2 or > 4) return true;
        double dx = (double)Float(x[t]) - Float(x[t - 1]), dy = (double)Float(y[t]) - Float(y[t - 1]);
        return dx * dx + dy * dy > 900 || was == 5 && low == 1;
    }

    private bool Still(int t) => _x[t] == _x[t - 1] && _y[t] == _y[t - 1];
    private (double X, double Y) Moved(int t) => ((double)Float(_x[t]) - Float(_x[t - 1]), (double)Float(_y[t]) - Float(_y[t - 1]));

    // 出現の演出の長さを記録に合わせる。状態が飛行（1）か消滅の演出（5）になったtickで演出を終わらせ、それまでは続ける
    private void Move(ref Motion m, List<Turning>? like, int t)
    {
        if (m.Spawn != 0) m.SpawnTicks = (_st[t] & 7) is 1 or 5 ? m.Age + 1 : int.MaxValue;
        m.Step(like, (_st[t - 1] & 7) == 5);
    }

    /// <summary>tickのtから先の座標を動きの式で計算し、記録と<see cref="Small"/>より大きくずれるまで続ける。</summary>
    /// <param name="most">小さなずれの合計がこのビット数を超えたら打ち切る。</param>
    /// <returns>続いたtick数とその間の小さなずれを書くのに要るビット数の見積もり。</returns>
    private (int Length, int Bits) Try(Motion m, List<Turning>? like, int t, int most = int.MaxValue)
    {
        int bits = 0, u = t;
        for (; u < _end; u++)
        {
            if (Still(u) && Math.Abs(m.Speed) > 0.02) continue;
            Move(ref m, like, u);
            uint gx = Motion.Moved(_x[u - 1], m.Ax, m.Bx), gy = Motion.Moved(_y[u - 1], m.Ay, m.By);
            if (gx == _x[u] && gy == _y[u]) continue;
            if (Math.Abs((double)Float(gx) - Float(_x[u])) > Small || Math.Abs((double)Float(gy) - Float(_y[u])) > Small) break;
            bits += 6 + ColumnCodec.BitLength(ColumnCodec.MissOf(_x[u], gx)) + ColumnCodec.BitLength(ColumnCodec.MissOf(_y[u], gy));
            if (bits > most) break;
        }
        return (u - t, bits);
    }

    // ------------------------------------------------------------------ 移動量からの逆算

    // Fitで求める値を選ぶビット
    // A = 向き
    // S = 速さ
    // W = 1tickごとの回転
    // G = 1tickごとの加速
    private const int A = 1, S = 2, W = 4, G = 8;

    /// <summary>向き・速さ・回転・加速のうち<paramref name="unknown"/>で選んだ値を1tickごとの移動量から最小二乗法で求める。</summary>
    /// <remarks>
    /// 移動量には座標の丸めの誤差が入る。丸め幅はtickごとに違うので幅の狭いtickほど重みを大きくする。
    /// 最初は数tickだけで解き、合えば範囲を2倍に広げて解き直す。広げた先が大きくずれたら動きが変わったとみなして止める。
    /// </remarks>
    /// <param name="unknown">求める値（A・S・W・Gの組み合わせ）。選ばなかった値は<paramref name="start"/>のまま使う。</param>
    /// <returns>合ったtick数。0なら求められず、<paramref name="start"/>は変わらない。</returns>
    private int Fit(ref Motion start, List<Turning>? like, int t0, int unknown, int most = 128)
    {
        double a = start.Angle, s = start.Speed, w = start.AngleStep, g = start.SpeedStep;
        int good = 0, whole = Math.Min(_end - t0, most);
        Span<double> n = stackalloc double[20];
        Span<double> jx = stackalloc double[4], jy = stackalloc double[4];
        for (int length = Math.Min((unknown & (W | G)) != 0 ? 4 : 2, whole), pass = 0; length > 0;)
        {
            n.Clear();
            // 偏微分に使う値
            // ds: 1 = 最初の速さのまま、0 = 途中で向きと速さが新しい値に変わった（Turning.Turn）
            // dwとdg = 回転と加速を足した回数
            double angle = a, speed = s, turn = w, gain = g, ds = 1, dw = 0, dg = 0;
            int spawn = start.Spawn, age = start.Age, next = start.Next, used = 0;
            bool bad = false;
            for (int u = t0; u < t0 + length; u++)
            {
                if (Still(u) && (Math.Abs(speed) > 0.02 || (unknown & G) != 0)) continue;
                age++;
                if (like is not null)
                    for (; next < like.Count && like[next].Age <= age; next++)
                        if (like[next].Age == age)
                        {
                            if (!like[next].Turn) { var q = like[next]; (gain, turn) = q.IsBrake ? (-speed / q.P, 0.0) : (q.P, q.IsPush ? 0 : q.Q); continue; }
                            (gain, turn) = (0, 0);
                            angle += like[next].P;
                            speed = like[next].Q;
                            ds = 0;
                        }
                double f = 1, px = 0, py = 0;
                jx.Clear(); jy.Clear();
                bool dying = (_st[u - 1] & 7) == 5;
                if (spawn != 0)
                {
                    f = Motion.SlowOf(spawn);
                    Put(jx, jy, angle, speed, f, ds, dw, dg, ref px, ref py);
                    if ((_st[u] & 7) is 1 or 5) spawn = 0; else goto Compare;
                    f = 1;
                }
                if (dying) f = 0.5;
                else { angle += turn; speed += gain; dw++; dg++; }
                Put(jx, jy, angle, speed, f, ds, dw, dg, ref px, ref py);
            Compare:
                used++;
                var (mx, my) = Moved(u);
                double hx = Half(Float(_x[u])) + 6e-8 * Math.Abs(mx) + 1e-9, hy = Half(Float(_y[u])) + 6e-8 * Math.Abs(my) + 1e-9;
                double ex = mx - px, ey = my - py;
                if (pass == 0 && good > 0 && u >= t0 + good && Math.Max(Math.Abs(ex) - 8 * hx, Math.Abs(ey) - 8 * hy) > 2.5e-3 * length / Math.Max(good, 8)) { bad = true; break; }
                Add(n, jx, ex, 1 / (hx * hx));
                Add(n, jy, ey, 1 / (hy * hy));
            }
            if (bad || used == 0) break;
            if (!Answer(n, unknown, out var d)) break;
            if (Math.Abs(d.A) > 1.6 || Math.Abs(d.S) > 20) break;
            (a, s, w, g) = (a + d.A, s + d.S, w + d.W, g + d.G);
            if (++pass < 2) continue;
            good = length;
            pass = 0;
            if (length == whole) break;
            length = Math.Min(length * 2, whole);
        }
        if (good == 0 || !double.IsFinite(a + s + w + g)) return 0;
        if ((unknown & (A | S)) != 0) start.Aim((float)a, (float)s);
        start.Set((float)g, (float)w);
        return good;

        // 移動量にこの動きの分を足し、4つの値で偏微分した値をjxとjyに足す
        static void Put(Span<double> jx, Span<double> jy, double angle, double speed, double f, double ds, double dw, double dg, ref double px, ref double py)
        {
            var (sin, cos) = Trig.SinCos(angle);
            double vx = f * speed * cos, vy = f * speed * sin;
            px += vx; py += vy;
            jx[0] -= vy; jy[0] += vx;
            jx[1] += ds * f * cos; jy[1] += ds * f * sin;
            jx[2] -= dw * vy; jy[2] += dw * vx;
            jx[3] += dg * f * cos; jy[3] += dg * f * sin;
        }
        // 正規方程式（4行 × 5列。最後の列が右辺）に移動量1つ分の式を足す
        static void Add(Span<double> n, Span<double> j, double e, double weight)
        {
            for (int r = 0; r < 4; r++)
            {
                double q = j[r] * weight;
                for (int c = 0; c < 4; c++) n[r * 5 + c] += q * j[c];
                n[r * 5 + 4] += q * e;
            }
        }
    }

    // 正規方程式を解く。選んでいない値と移動量から決まらない値は0にする
    private static bool Answer(Span<double> n, int unknown, out (double A, double S, double W, double G) d)
    {
        d = default;
        for (int r = 0; r < 4; r++)
            if ((unknown >> r & 1) == 0)
            {
                for (int c = 0; c < 5; c++) n[r * 5 + c] = 0;
                for (int q = 0; q < 4; q++) n[q * 5 + r] = 0;
                n[r * 5 + r] = 1;
            }
        for (int p = 0; p < 4; p++)
        {
            double pivot = n[p * 5 + p];
            if (!(pivot > 1e-9)) { pivot = 1; for (int c = 0; c < 5; c++) n[p * 5 + c] = 0; n[p * 5 + p] = 1; }
            for (int r = 0; r < 4; r++)
            {
                if (r == p) continue;
                double f = n[r * 5 + p] / pivot;
                if (f != 0) for (int c = p; c < 5; c++) n[r * 5 + c] -= f * n[p * 5 + c];
            }
        }
        d = (n[4] / n[0], n[9] / n[6], n[14] / n[12], n[19] / n[18]);
        return double.IsFinite(d.A + d.S + d.W + d.G);
    }

    // ------------------------------------------------------------------ 末尾の桁まで合わせる

    /// <summary>まっすぐ飛ぶ弾の向きと速さを末尾の桁まで調整し、計算した座標を記録と一致させる。</summary>
    /// <remarks>
    /// 1. 1tickごとの移動量からx方向とy方向の速度がとりうる範囲を絞り込む
    /// 2. 範囲に入る速さを1つずつ選び、その速さで範囲に入る向きを試す
    /// いまの値よりずれが減る組み合わせがなければ変えない。
    /// </remarks>
    private void Exact(ref Motion best, List<Turning>? like, int t, ref (int Length, int Bits) match)
    {
        if (match.Bits == 0 || Math.Abs(best.Speed) < 0.02) return;
        double lx = -1e9, hx = 1e9, ly = -1e9, hy = 1e9;
        var from0 = best;
        var m = best;
        for (int u = t; u < t + match.Length; u++)
        {
            if (Still(u)) continue;
            bool spawning = m.Spawn != 0;
            double f = Motion.SlowOf(m.Spawn);
            Move(ref m, like, u);
            if (m.SpeedStep != 0 || m.AngleStep != 0 || m.Speed != best.Speed) break;
            if (spawning && m.Spawn == 0) continue;
            if (!spawning) f = (_st[u - 1] & 7) == 5 ? 0.5 : 1;
            Cut(ref lx, ref hx, _x[u - 1], _x[u], f);
            Cut(ref ly, ref hy, _y[u - 1], _y[u], f);
        }
        double cx = (lx + hx) / 2, cy = (ly + hy) / 2;
        if (!(hx - lx < 1e-3) || !(hy - ly < 1e-3)) return;
        // 範囲の中央から外側へ順に速さを試す。中央の近くに小数3桁の切りのよい値があればその値から始める
        double lowest = Math.Sqrt(Near0(lx, hx) + Near0(ly, hy)), highest = Math.Sqrt(Math.Max(lx * lx, hx * hx) + Math.Max(ly * ly, hy * hy));
        float middle = (float)((lowest + highest) / 2), nice = (float)Math.Round((double)middle, 3);
        if (Math.Abs(nice - middle) < (highest - lowest) / 2 + 3e-7) middle = nice;
        double stepS = Nudge(middle, 1) - (double)middle, wx = Half((float)cx), wy = Half((float)cy);
        int most = (int)Math.Min(200, (highest - lowest) / stepS / 2 + 2), tries = 0;
        double a0 = Math.Atan2(cy, cx), sin0 = Math.Sin(a0), cos0 = Math.Cos(a0);
        // ゲームは角度を折り返さずに持つことがあるので1周ずらした値も試す。
        for (int n = 0, lap = 0; n <= 2 * most && tries < 60; lap++, n += lap / 3, lap %= 3)
        {
            float s = Nudge(middle, (n & 1) == 0 ? n / 2 : -(n + 1) / 2);
            double lo = -1, hi = 1;
            Side((lx - wx) / s - cos0, (hx + wx) / s - cos0, -sin0, ref lo, ref hi);
            Side((ly - wy) / s - sin0, (hy + wy) / s - sin0, cos0, ref lo, ref hi);
            if (lo > hi) continue;
            double origin = a0 + (lap == 0 ? 0 : lap == 1 == a0 < 0 ? 2 * Math.PI : -2 * Math.PI);
            float from = (float)(origin + lo), to = (float)(origin + hi);
            from = Nudge(from, from > 0 ? -1 : 1);
            to = Nudge(to, to > 0 ? 1 : -1);
            int left = 4096;   // 値が異常なときは範囲が狭まらないので打ち切る
            for (float a = from; a <= to && tries < 60 && left-- > 0; a = Nudge(a, a > 0 ? 1 : -1))
            {
                var (sin, cos) = Trig.SinCos(a);
                float vx = (float)(cos * s), vy = (float)(sin * s);
                if (vx < lx || vx > hx || vy < ly || vy > hy) continue;
                tries++;
                var c = from0;
                c.Aim(a, s);
                var r = Try(c, like, t);
                if (r.Length > match.Length || r.Length == match.Length && r.Bits < match.Bits) (best, match) = (c, r);
                if (match.Bits == 0) return;
            }
        }

        static double Near0(double l, double h) => l <= 0 && h >= 0 ? 0 : Math.Min(l * l, h * h);
        // 片方の軸の速度の範囲から向きのずれの範囲（lo〜hi）を狭める
        static void Side(double l, double h, double slope, ref double lo, ref double hi)
        {
            if (Math.Abs(slope) < 1e-3) return;
            (double p, double q) = (l / slope, h / slope);
            if (p > q) (p, q) = (q, p);
            if (p - 3e-7 > lo) lo = p - 3e-7;
            if (q + 3e-7 < hi) hi = q + 3e-7;
        }
    }

    // 1tickの移動量から速度の範囲を狭める。いまの範囲と重ならなければ使わない。fは速度に掛かる割合（演出の間は1より小さい）
    private static void Cut(ref double low, ref double high, uint from, uint to, double f)
    {
        double d = (double)Float(to) - Float(from), half = Half(Float(to)) + (f is 1 or 0.5 ? 0 : Half((float)d));
        double l = (d - half) / f, h = (d + half) / f;
        if (l > high || h < low) return;
        if (l > low) low = l;
        if (h < high) high = h;
    }

    /// <summary>向き・速さ・回転・加速をfloatの刻みで数個分ずつ動かし、ずれを書くビット数がいちばん少ない組み合わせを探す。</summary>
    /// <param name="free">
    /// 動かしてよい値。
    /// bit0 = 向き
    /// bit1 = 速さ
    /// bit2 = 回転
    /// bit3 = 加速
    /// </param>
    /// <param name="bits">渡した値でのずれを書くのに要るビット数を返す関数。再現できるtick数が減るなら<see cref="int.MaxValue"/>を返す。</param>
    private static int Refine(ref float a, ref float s, ref float g, ref float w, int free, Func<float, float, float, float, int> bits)
    {
        int best = bits(a, s, g, w), tries = 0;
        for (bool moved = true; moved && best > 0 && tries < 90;)
        {
            moved = false;
            for (int k = 0; k < 4 && best > 0; k++)
            {
                if ((free >> k & 1) == 0) continue;
                foreach (int by in new[] { 1, -1, 3, -3, 8, -8 })
                {
                    float a1 = a, s1 = s, g1 = g, w1 = w;
                    if (k == 0) a1 = Nudge(a, by); else if (k == 1) s1 = Nudge(s, by); else if (k == 2) w1 = Nudge(w, by); else g1 = Nudge(g, by);
                    int now = bits(a1, s1, g1, w1);
                    tries++;
                    if (now >= best) continue;
                    (a, s, g, w, best, moved) = (a1, s1, g1, w1, now, true);
                    break;
                }
            }
        }
        return best;
    }

    /// <summary>曲がりながら飛ぶ弾の速さを小数3桁の切りのよい値にできるか試し、向きも末尾の桁を動かしてずれを減らす。</summary>
    private void Polish(ref Motion best, List<Turning>? like, int t, ref (int Length, int Bits) match)
    {
        if (match.Bits == 0 || Math.Abs(best.Speed) < 0.02) return;
        var from = best;
        foreach (float s in new[] { (float)Math.Round((double)from.Speed, 3), from.Speed })
        {
            if (Math.Abs(s - from.Speed) > 3e-5) continue;
            var c = from;
            c.Aim(c.Angle, s);
            if (Fit(ref c, like, t, A) == 0) continue;
            float middle = c.Angle;
            for (int n = 0; n <= 16; n++)
            {
                c.Aim(Nudge(middle, (n & 1) == 0 ? n / 2 : -(n + 1) / 2), s);
                var r = Try(c, like, t, match.Bits + 1);
                if (r.Length > match.Length || r.Length == match.Length && r.Bits < match.Bits) (best, match) = (c, r);
                if (match.Bits == 0) return;
            }
        }
    }

    // ------------------------------------------------------------------ 出現したときの位置・向き・速さ

    /// <summary>枠に出た弾1発の向き・速さ・曲がり方・起点を逆算し、blobに書く内容を決める。</summary>
    /// <remarks>
    /// 1. 動き出したtickの移動量から向きと速さを見積もる
    /// 2. 曲がり方を決める。次の順に試す
    ///    - まっすぐ
    ///    - 同じ種類の最近の弾と同じ
    ///    - 前に使った加速と回転
    ///    - 移動量から求めた加速と回転
    /// 3. 飛んでいる弾から撃ち出された弾とおくりものの弾は専用の書き方にする
    /// 4. ほかの弾は前の弾と同じ向きと速さで書けるかを試し、書けなければ末尾の桁まで合わせる
    /// 5. 起点を選ぶ（<see cref="Origin"/>）
    /// 動きを式で表せなければ<see cref="BulletPlan.Fitted"/>を<c>false</c>のまま返す。
    /// </remarks>
    /// <param name="programs">この被弾窓で前に使った加速と回転の組。新しい順。</param>
    public BulletPlan Birth(BulletBook book, uint[] x, uint[] y, uint[] k, uint[] st, int t, int spawn, int spawnTicks, int stateGuess, List<(uint Speed, uint Angle)> programs, BulletCoder coder)
    {
        Open(x, y, k, st, t);
        var p = new BulletPlan { Like = BulletBook.Likes, SpeedWay = 3 };
        int life = _end - t - 1;
        // 幽霊の横揺れ（敵の枠だけ）。縦の移動量から出現後のtick数を逆算し、続く3tickが式と合えば揺れとして書く
        if (coder.Sways && life >= 3)
            for (int kind = 0; kind < 2; kind++)
            {
                double up = Moved(t + 1).Y, step = kind == 0 ? -1 / 120.0 : -0.0125, most = kind == 0 ? -1 : -1.5;
                int age = (int)Math.Round(up / step);
                if (age is < 0 or > 120 || !Swings(kind, age, t + 1)) continue;
                return p with { Sway = kind + 1, SwayAge = age };
            }
        _spawnLength = spawnTicks == int.MaxValue ? 15 : spawnTicks;
        if (life < 2) return p;

        // 出てから止まっている弾は動き出したtickの移動量を加速とみなす。動き出す前に消える弾は速さ0で書く
        int moving = t + 1;
        while (moving < _end && Still(moving)) moving++;
        double first, speed;
        if (moving > t + 1)
        {
            if (moving + 2 >= _end)
            {
                return p with { Fitted = true, SpeedWay = book.LastSpeed == 0 ? 0 : 3, Speed = 0, Angle = book.LastAngle };
            }
            var (dx, dy) = Moved(moving);
            first = Math.Atan2(dy, dx);
            speed = 0;
            double size0 = Math.Sqrt(dx * dx + dy * dy);
            var c = new Motion { Angle = (float)first, SpeedStep = (float)size0 };
            c.Aim((float)first, 0);
            c.Set((float)size0, 0);
            if (size0 < 0.3 && Fit(ref c, null, moving, A | W | G) >= 4) first = c.Angle;
        }
        else
        {
            var (dx, dy) = Moved(t + 1);
            first = Math.Atan2(dy, dx);
            speed = Math.Sqrt(dx * dx + dy * dy) / Motion.SlowOf(spawn);
            if (speed > 40) return p;
        }

        Motion best = default;
        (int Length, int Bits) match = (0, 0);
        List<Turning>? like = null;
        var born = new Motion { Spawn = spawn, SpawnTicks = spawnTicks };
        // 曲がり方がlogのとおりだとみなして向きと速さを求め、いまの候補より長く再現できれば入れ替える
        bool Test(List<Turning>? log, int index, int margin, int unknown = A | S)
        {
            var m = born;
            m.Aim((float)first, (float)speed);
            if (speed > 0) Fit(ref m, log, t + 1, unknown);
            m.Set(0, 0);
            var r = Try(m, log, t + 1);
            if (r.Length <= match.Length + margin && !(r.Length == match.Length && r.Bits + 8 < match.Bits)) return false;
            (best, match, like, p.Like) = (m, r, log, index);
            return true;
        }
        Test(null, BulletBook.Likes, 0);
        for (int i = 0; i < book.Recent.Count && match.Length < life; i++)
            if (book.Recent[i].Log.Count > 0) Test(book.Recent[i].Log, i, 3);
        int early = Math.Min(spawn == 0 ? 8 : _spawnLength + 3, life);
        if (match.Length < early && speed > 0)
        {
            // 出た直後から合わない弾は出たときから加速か回転をしているとみなす。被弾窓が始まる前から飛んでいた弾もここに入る
            for (int i = 0; i < Math.Min(programs.Count, 16) && match.Length < life; i++)
                for (int sign = 0; sign < (programs[i].Angle is 0 or >= 0x7F800000 ? 1 : 2); sign++)
                {
                    var start = new Turning(1, false, Float(programs[i].Speed), sign == 0 ? Float(programs[i].Angle) : -Float(programs[i].Angle));
                    if (Test([start], BulletBook.Likes, 3)) (p.Starts, p.Start) = (true, start);
                }
            if (match.Length < early && life >= 4)
            {
                var m = born;
                m.Aim((float)first, (float)speed);
                var (dx, dy) = Moved(t + 3);
                if (spawn == 0) (m.AngleStep, m.SpeedStep) = ((float)(Wrap(Math.Atan2(dy, dx) - first) / 2), (float)((Math.Sqrt(dx * dx + dy * dy) - speed) / 2));
                if (spawn == 0) m.Aim((float)(first - m.AngleStep), (float)(speed - m.SpeedStep));
                else
                {
                    // 出現演出の間は曲がらない。曲がり方は演出が終わった後の動きから見積もる。
                    int u = t + 1;
                    while (u < _end && (_st[u] & 7) == spawn + 1) u++;
                    if (u + 4 < _end)
                    {
                        var (ax, ay) = Moved(u + 1);
                        var (bx, by) = Moved(u + 3);
                        (m.AngleStep, m.SpeedStep) = ((float)(Wrap(Math.Atan2(by, bx) - Math.Atan2(ay, ax)) / 2), (float)((Math.Sqrt(bx * bx + by * by) - Math.Sqrt(ax * ax + ay * ay)) / 2));
                    }
                }
                if (Fit(ref m, null, t + 1, A | S | W | G) >= 4)
                {
                    (first, speed) = (m.Angle, m.Speed);
                    foreach (var start in Nice(new Turning(1, false, m.SpeedStep, m.AngleStep), 0))
                        if (Test([start], BulletBook.Likes, 0)) (p.Starts, p.Start) = (true, start);
                    if (p.Starts && match.Bits > 0 && !p.Start.IsPush && !p.Start.IsBrake)
                    {
                        // 切りのよい値で合わなければ4つの値を末尾の桁まで合わせる。
                        float a = best.Angle, s = best.Speed, g = m.SpeedStep, w = m.AngleStep;
                        int length = match.Length;
                        int bits = Refine(ref a, ref s, ref g, ref w, 15, (a1, s1, g1, w1) =>
                        {
                            var c = born;
                            c.Aim(a1, s1);
                            var z = Try(c, [new Turning(1, false, g1, w1)], t + 1, match.Bits + 1);
                            return z.Length < length ? int.MaxValue : z.Bits;
                        });
                        if (bits < match.Bits - 30)
                        {
                            p.Start = new Turning(1, false, g, w);
                            like = [p.Start];
                            best = born;
                            best.Aim(a, s);
                            match = Try(best, like, t + 1);
                            (first, speed) = (a, s);
                        }
                    }
                }
            }
        }
        if (p.Like < BulletBook.Likes) p.Starts = false;
        if (match.Length < Math.Min(3, life)) return p with { Like = BulletBook.Likes, Starts = false };
        p.Fitted = true;

        List<Turning>? whole = like;
        if (match.Length + 8 <= life && speed + best.Speed != 0) Ahead(born, ref best, ref whole, t + 1, ref match);
        double angle = best.Angle, sp = best.Speed;
        double path = Math.Max(0.05, Math.Abs(sp)) * match.Length;
        // 別の値に替えても座標が合う見込みのある差の上限（向きと速さ）
        double tolA = 1.2e-4 / path + 1e-6, tolS = 1.2e-4 / match.Length + 6e-7;
        // 向きと速さを替えても再現できるtick数が減らず、ずれの増え方が12ビット以内なら採用する
        bool Fits(float a, float s)
        {
            var m = born;
            m.Aim(a, s);
            var r = Try(m, whole, t + 1, match.Bits + 12);
            if (r.Length < match.Length || r.Bits > match.Bits + 12) return false;
            (match, angle, sp) = (r, a, s);
            return true;
        }

        _miss = (a, s) =>
        {
            var m = born;
            m.Aim(a, s);
            var r = Try(m, whole, t + 1, match.Bits + 12);
            return r.Length < match.Length ? int.MaxValue : r.Bits;
        };
        // 飛んでいる弾から撃ち出された弾は元の弾の位置・向き・速さで決まる
        if (spawn == 0)
            for (int from = -1; (from = coder.FindClone(x[t], y[t], (float)angle, tolA, from)) >= 0;)
            {
                var o = coder.CloneOf(from);
                float by = (float)Math.Round(sp - o.Speed, 3);
                if (Math.Abs(o.Speed + (double)by - sp) > tolS + 2e-6 || !Fits(o.Angle, (float)((double)o.Speed + by))) continue;
                return p with { Clone = from + 1, CloneBy = by, Speed = (float)sp, Angle = (float)angle };
            }
        // おくりものの弾の行き先は乱数の状態で決まる。記録から行き先を求め、同じ行き先になる状態を表から探す
        int site = (int)(st[t] >> 3 & 31);
        bool gift = site == 3 && spawn == 2;
        if (gift)
        {
            double cx = Float(x[t]) + 4 * best.Vx, cy = Float(y[t]) + 4 * best.Vy;
            for (int i = LowerBound(Gift.ByY, cy - 2e-4); i < 65536 && Gift.ByY[i].Y < cy + 2e-4; i++)
                if (Math.Abs(Gift.Target(Gift.ByY[i].At).X - cx) < 2e-4) { p.CenterState = Gift.ByY[i].At; p.Center = 2; break; }
        }
        if (gift && p.Center == 2)
        {
            p.Gift = true;
            Exact(ref best, null, t + 1, ref match);
            (angle, sp) = (best.Angle, best.Speed);
            double loose = match.Bits == 0 ? 4e-6 : 1.5e-5;
            Landed(ref p, st[t], k[t], t, angle, sp, Math.Max(tolA, 2e-6), Math.Max(tolS, loose), Fits, coder);
            if (p.Depth != 1) (p.Speed, p.Angle) = ((float)sp, (float)angle);
            return p;
        }
        {
            // 前の弾で使った値なら短く書けるので先に試す。合わなければ末尾の桁まで求める
            bool Known()
            {
                foreach (int way in new[] { 0, 1, 2, 3, 4, 5, 6 })
                {
                    float g = book.AngleGuess(way);
                    if (Math.Abs(Wrap(g - angle)) > tolA) continue;
                    if (Math.Abs(book.LastSpeed - sp) < tolS && Fits(g, book.LastSpeed)) return true;
                    if (Fits(g, (float)sp)) return true;
                }
                return false;
            }
            float nice = (float)Math.Round(sp, 3);
            bool snapped = nice != (float)sp && Math.Abs(nice - sp) < tolS + 2e-6 && Fits((float)angle, nice);
            if (!Known() && !(snapped && match.Bits == 0))
            {
                if (whole is null) Exact(ref best, null, t + 1, ref match);
                else Polish(ref best, whole, t + 1, ref match);
                (angle, sp) = (best.Angle, best.Speed);
            }
            float s = (float)sp;
            if (Math.Abs(book.LastSpeed - s) < tolS && Fits((float)angle, book.LastSpeed)) p.SpeedWay = 0;
            else if (Math.Abs(book.SpeedAfter - s) < tolS && Fits((float)angle, book.SpeedAfter)) p.SpeedWay = 1;
            else
                for (int i = 0; i < book.Speeds.Count; i++)
                    if (Math.Abs(Float(book.Speeds[i]) - s) < tolS && Fits((float)angle, Float(book.Speeds[i]))) { (p.SpeedWay, p.SpeedIndex) = (2, i); break; }
        }
        p.Speed = (float)sp;
        // 向きは前の弾から予測した7通りの値のどれかとの差で書く。差がいちばん短くなるものを選ぶ
        if (p.AngleWay != 7)
        {
            int length = 99;
            for (int way = 0; way < 7; way++)
            {
                float g = book.AngleGuess(way);
                if (Math.Abs(Wrap(g - angle)) < tolA && Fits(g, (float)sp)) { p.AngleWay = way; break; }
                int b = ColumnCodec.BitLength(ColumnCodec.MissOf(BitConverter.SingleToUInt32Bits((float)angle), BitConverter.SingleToUInt32Bits(g)));
                if (b < length) (length, p.AngleWay) = (b, way);
            }
        }
        p.Angle = (float)angle;
        Origin(ref p, book, x[t], y[t], st[t], t, spawn, site, coder);
        return p;
    }

    /// <summary>弾の起点を先に読み書きした座標の中から選ぶ。</summary>
    /// <remarks>
    /// 結果は<see cref="BulletPlan.Center"/>に入れる。
    /// 0 = 見つからない
    /// 1 = 同じ種類の直前の弾の起点
    /// 2 = 乱数の状態で決まる行き先
    /// 3 = 直前の弾の起点
    /// 4 = 撃った敵の位置
    /// 5 = 1tick前の撃った敵の位置
    /// 6 = Exの位置
    /// 7 = 1tick前のExの位置
    /// 出たtickに弾が1回動くかどうかで起点からの距離が変わるので両方を試して<see cref="BulletPlan.Waited"/>に入れる。
    /// </remarks>
    private void Origin(ref BulletPlan p, BulletBook book, uint x, uint y, uint state, int t, int spawn, int site, BulletCoder coder)
    {
        var m = new Motion();
        m.Aim(p.Angle, p.Speed);
        int gift = p.Center, best = int.MaxValue;
        bool usual = _waits[site], waits = usual;
        p.Center = 0;
        p.Waited = usual;
        foreach (bool waited in new[] { usual, !usual })
            foreach (int way in new[] { 4, 5, 1, 3, 2, 6, 7 })
            {
                if (way == 2 && gift != 2) continue;
                if (way >= 6 && best == 0) continue;
                int ex = 0;
                (float X, float Y)? o = way switch { 6 or 7 => coder.FindEx(x, y, m.Vx, m.Vy, spawn, waited, t, way - 6, out ex), 1 => book.Last is { } l ? (l.CenterX, l.CenterY) : null, 3 => coder.LastBullet is { } l ? (l.CenterX, l.CenterY) : null, 2 => Gift.Target(p.CenterState), _ => coder.Shooter(state, t, way - 4) };
                if (o is not { } from) continue;
                uint gx = BulletCoder.From(from.X, m.Vx, spawn, waited), gy = BulletCoder.From(from.Y, m.Vy, spawn, waited);
                if (Math.Abs((double)Float(gx) - Float(x)) > 2e-4 || Math.Abs((double)Float(gy) - Float(y)) > 2e-4) continue;
                int bits = gx == x && gy == y ? 0 : 8 + ColumnCodec.BitLength(ColumnCodec.MissOf(x, gx)) + ColumnCodec.BitLength(ColumnCodec.MissOf(y, gy));
                // 起点の番号のほかに書くものがあればそのビット数も足して比べる
                if (way == 2) bits += 16;
                if (waited != usual) bits += 10;
                if (bits < best) p.ExSlot = ex;
                if (bits < best) (best, p.Center, p.Waited, waits) = (bits, way, waited, waited);
            }
        _waits[site] = waits;
    }

    /// <summary>まっすぐ飛んだ後に曲がり始めるtickと曲がり方を求める。最初の向きと速さは曲がった後の動きも含めて決め直す。</summary>
    private void Ahead(Motion born, ref Motion best, ref List<Turning>? like, int t, ref (int Length, int Bits) match)
    {
        var m = best;
        int at = t + match.Length;
        for (int u = t; u < at; u++) if (!Still(u) || Math.Abs(m.Speed) <= 0.02) Move(ref m, like, u);
        if (at + 6 >= _end || Still(at)) return;
        var q = m;
        q.Set(0, 0);
        if (Fit(ref q, null, at, W | G) < 4) return;
        foreach (var e in Nice(new Turning(m.Age + 1, false, q.SpeedStep, q.AngleStep), m.Speed))
        {
            List<Turning> log = like is null ? [e] : [.. like.Where(z => z.Age <= m.Age), e];
            var c = born;
            c.Aim(best.Angle, best.Speed);
            var r = Try(c, log, t);
            if (r.Length < match.Length + 6) continue;
            Polish(ref c, log, t, ref r);
            if (r.Length > match.Length + 3 || r.Length + 3 >= match.Length && r.Bits < match.Bits) (best, match, like) = (c, r, log);
        }
    }

    /// <summary>逆算した加速と回転に近い切りのよい値を候補として順に返す。最後に元の値も返す。</summary>
    /// <remarks>回転がほぼ0なら減速して止まる動きと進む向きへ加速する動きも候補に入れる。</remarks>
    private static IEnumerable<Turning> Nice(Turning e, float speed)
    {
        if (Math.Abs(e.Q) < 4e-6 && Math.Abs(e.P) > 1e-6)
        {
            double n = Math.Round(-speed / (double)e.P);
            if (n is >= 2 and <= 600 && Math.Abs(speed / n + e.P) < 1e-5) yield return e with { P = (float)n, Q = Turning.Brake };
            foreach (float g in Gains(e.P)) yield return e with { P = g, Q = Turning.Push };
        }
        foreach (float g in Gains(e.P)) foreach (float w in Turns(e.Q)) yield return e with { P = g, Q = w };

        static IEnumerable<float> Gains(float g)
        {
            if (Math.Abs(g) < 4e-6) { yield return 0; yield break; }
            foreach (int n in new[] { 1, 10, 60, 120, 30, 90, 100, 180, 240 })
            {
                double r = Math.Round((double)g * n, n == 1 ? 3 : 2);
                if (r != 0 && Math.Abs(r / n - g) < 3e-6) { yield return (float)(r / n); break; }
            }
            yield return g;
        }
        static IEnumerable<float> Turns(float w)
        {
            if (Math.Abs(w) < 4e-6) { yield return 0; yield break; }
            double d = w / Degree, r = Math.Round(d * 4) / 4;
            if (r != 0 && Math.Abs(r - d) < 4e-4) yield return (float)(r * Degree);
            foreach (int n in new[] { 60, 120, 30, 90, 180 })
            {
                double q = Math.Round(d * n);
                if (Math.Abs(q / n - d) < 2e-4) { yield return (float)(q / n * Degree); break; }
            }
            yield return w;
        }
    }

    // 向きと速さを渡すとずれを書くのに要るビット数を返す関数。Birthがいま調べている弾の条件で作る
    private Func<float, float, int> _miss = (_, _) => 0;

    /// <summary>向きと速さの片方を固定し、もう片方をfloatの刻みで前後に動かしてずれがいちばん少ない値を探す。</summary>
    /// <param name="turn"><c>true</c> = 向きを動かす、<c>false</c> = 速さを動かす。</param>
    private float Sharpen(float angle, float speed, bool turn = false)
    {
        float from = turn ? angle : speed, best = from;
        int least = int.MaxValue;
        for (int n = 0; n <= 24 && least > 0; n++)
        {
            float q = n == 0 ? turn ? from : (float)Math.Round((double)from, 3) : Nudge(from, (n & 1) == 0 ? n / 2 : -(n - 1) / 2);
            int bits = Math.Abs(q - from) > 1e-5 ? int.MaxValue : turn ? _miss(q, speed) : _miss(angle, q);
            if (bits < least) (least, best) = (bits, q);
        }
        return best;
    }

    /// <summary>おくりものの弾について落ち始めたときの乱数の状態と送られる前の速さを探す。</summary>
    /// <remarks>
    /// 結果は<see cref="BulletPlan.Depth"/>に入れる。
    /// 0 = 状態が見つからない（向きと速さを値で書く）
    /// 1 = 状態と元の速さの候補が見つかった
    /// 2 = 状態だけ見つかった（元の速さを値で書く）
    /// 小さい弾とピンクの弾は向きが乱数の状態だけで決まるので向きから探す。青い弾の向きは自機の位置でも変わるので速さから探す。
    /// </remarks>
    private void Landed(ref BulletPlan p, uint state, uint kind, int t, double angle, double speed, double tolA, double tolS, Func<float, float, bool> fits, BulletCoder coder)
    {
        int guess = coder.LandGuessFor(t);
        // 乱数の状態の目安との差を書くのに要るビット数。目安がないtickでは比べられないので0
        int Far(int at) { int d = (short)(at - guess); return !coder.Anchored(t) ? 0 : 2 * ColumnCodec.BitLength((uint)(d < 0 ? -2 * d : d)); }
        uint sprite = kind & 0xFFFF;
        bool small = sprite == 3, pink = kind >> 16 == 3;
        double a = angle > Math.PI ? angle - 2 * Math.PI : angle < -Math.PI ? angle + 2 * Math.PI : angle;
        coder.Aimed(p.CenterState);
        var found = new List<(int Cost, int Land, int From, bool Slow)>();
        if (coder.Anchored(t) || small || pink)
            foreach (bool slow in new[] { coder.Slows, !coder.Slows })
                for (int j = 0; j < (small || pink ? 400 : 24) && coder.Sources(t, sprite, j) is { } q; j++)
                {
                    int own = 2 * ColumnCodec.BitLength((uint)j) + (slow == coder.Slows ? 0 : 8);
                    double tol = q.Difficulty < 0 ? Math.Max(tolS, 1.5e-5) : tolS;
                    void Test(int at) { if (Math.Abs(Gift.SpeedOf(at, q.Speed, small, slow) - speed) <= tol) found.Add((own + Far(at), at, j, slow)); }
                    if (small || pink)
                    {
                        var table = small ? Gift.BySmall : Gift.ByAngle;
                        for (int i = LowerBound(table, a - tolA); i < table.Length && table[i].Item1 < a + tolA; i++) Test(table[i].Item2);
                    }
                    // 速さが下限の0.8になっていて元の速さを逆算できない。目安より先で下限を下回る最初の状態を使う
                    else if (speed < 0.8001)
                        for (int d = 0; d < 300; d++) { int at = guess + d & 0xFFFF; if (!Gift.IsPink(at) && Gift.SpeedNoise(at) + q.Speed < 0.8) { Test(at); break; } }
                    else
                    {
                        double noise = (speed / (slow ? 0.93 : 1)) - q.Speed;
                        if (Math.Abs(noise) > 0.401) continue;
                        for (int i = LowerBound(Gift.ByNoise, noise - tol); i < Gift.ByNoise.Length && Gift.ByNoise[i].Noise < noise + tol; i++) if (coder.Close(t, Gift.ByNoise[i].At)) Test(Gift.ByNoise[i].At);
                    }
                }
        found.Sort();
        int least = int.MaxValue;
        foreach (var q in found.Take(8))
        {
            if (q.Cost > 40) break;
            var (known, difficulty, _) = coder.Sources(t, sprite, q.From)!.Value;
            float s = Gift.SpeedOf(q.Land, known, small, q.Slow);
            // 青い弾の向きは値をそのまま書くので速さに合わせて末尾の桁を選び直す
            float way = small ? Gift.SmallAngle(q.Land) : pink ? Gift.PinkAngle(q.Land) : Sharpen((float)angle, s, true);
            int bits = _miss(way, s), nudge = 0;
            if (bits != 0 && difficulty < 0)
            {
                // 相手サイドで消えた弾から逆算した元の速さは末尾の桁がずれていることがある。合う値を探してその差を書く
                float w1 = small || pink ? way : (float)angle, s1 = small || pink ? Sharpen(way, (float)speed) : (float)speed;
                int bits1 = _miss(w1, s1), base0 = (int)BitConverter.SingleToUInt32Bits((float)(((double)s1 - (small ? 0.3f : 0)) / (q.Slow ? 0.93f : 1) - Gift.SpeedNoise(q.Land)));
                if (bits1 < (bits == int.MaxValue ? bits : bits - 8))
                    foreach (int n in new[] { 0, 1, -1, 2, -2, 3, -3 })
                    {
                        if (Gift.SpeedOf(q.Land, Float((uint)(base0 + n)), small, q.Slow) != s1) continue;
                        nudge = base0 + n - (int)BitConverter.SingleToUInt32Bits(known);
                        if (Math.Abs(nudge) < 4000) (way, s, bits) = (w1, s1, bits1); else nudge = 0;
                        break;
                    }
            }
            int whole = bits == int.MaxValue ? bits : bits + q.Cost + (nudge == 0 ? 0 : 2 * ColumnCodec.BitLength((uint)Math.Abs(nudge)));
            if (bits == int.MaxValue || whole >= least) continue;
            least = whole;
            (p.Depth, p.Land, p.From, p.Slow, p.Angle, p.Speed, p.Nudge) = (1, q.Land, q.From, q.Slow, way, s, nudge);
        }
        if (p.Depth == 1) { fits(p.Angle, p.Speed); return; }
        if (p.Depth == 0 && Math.Abs(speed - 0.8) < tolS && fits((float)angle, 0.8f)) speed = 0.8f;
        if (p.Depth == 0 && (small || pink))
        {
            // 元の弾が見つからなくても小さい弾とピンクの弾は落ち始めの乱数の状態が向きから分かる
            var table = small ? Gift.BySmall : Gift.ByAngle;
            int best = int.MaxValue;
            for (int i = LowerBound(table, a - tolA); i < table.Length && table[i].Item1 < a + tolA; i++)
                if (Far(table[i].Item2) < best) (best, p.Land) = (Far(table[i].Item2), table[i].Item2);
            float s = (float)speed, noise = Gift.SpeedNoise(p.Land), way = small ? Gift.SmallAngle(p.Land) : Gift.PinkAngle(p.Land);
            if (s != 0.8f) s = Sharpen(way, s);
            if (best < 30 && s == 0.8f && fits(way, s)) (p.Depth, p.Speed, p.Slow) = (2, s, coder.Slows);
            else if (best < 30 && fits(way, s))
                foreach (int n in new[] { 0, 1, -1, 2, -2 })
                {
                    float from = Nudge((float)(((double)s - (small ? 0.3f : 0)) / (coder.Slows ? 0.93f : 1) - noise), n);
                    if (Gift.SpeedOf(p.Land, from, small, coder.Slows) != s) continue;
                    (p.Depth, p.Base, p.Slow) = (2, from, coder.Slows);
                    break;
                }
        }
    }

    /// <summary>ここから3tickの動きが幽霊の横揺れの式（<see cref="Sway"/>）と合うか。</summary>
    /// <remarks>縦の動きが合っても横の移動量が変わらなければ揺れとはみなさない。</remarks>
    private bool Swings(int kind, int age, int t)
    {
        if (t + 3 > _end) return false;
        double wide = 0;
        for (int u = t; u < t + 3; u++)
        {
            var (dx, dy) = Moved(u);
            if (Math.Abs(dx) > 0.1002 || Math.Abs(dy - Sway.Rise(kind, Math.Min(120, age + u - t))) > 5e-5) return false;
            wide = Math.Max(wide, Math.Abs(dx - Moved(t).X));
        }
        return wide > 1e-4;
    }

    // ------------------------------------------------------------------ 飛んでいる途中の変化

    // 弾源の番号ごとの「出たtickにはまだ動かないか」。Originが実際の結果で書き換える
    private readonly bool[] _waits = [.. Enumerable.Range(0, 32).Select(i => i is 3 or 6 or 7 or >= 14 and <= 18)];
    // lengthのtick数を式で続けられたときに節約できるビット数の見積もり。式をやめると予測の学習をやり直すので最初の5tickは大きく見積もる
    private static double Worth(int length) => length * 3.0 + Math.Min(length, 5) * 9;

    // 減速を再開してから止まるまでのtick数の候補。前と同じ値と2tick後の速さの減り方から求めた値を返す
    private IEnumerable<float> Lengths(float speed, float before, int t)
    {
        yield return before;
        if (t + 3 >= _end) yield break;
        var (dx, dy) = Moved(t + 2);
        double less = speed - Math.Sqrt(dx * dx + dy * dy), n = Math.Round(speed / less);
        if (less > 1e-3 && n is > 1 and < 2000 && n != before) yield return (float)n;
    }

    // 前回のNextの弾とtick。_callsは同じtickの中で何回目の呼び出しか、_thenは次の呼び出しで返すイベント
    private Bullet? _bullet;
    private int _tick = -1, _calls;
    private Step? _then;

    /// <summary>式の計算が記録と合わなかったtickでblobに書くイベントを1つ選ぶ。</summary>
    /// <remarks>
    /// <paramref name="gx"/>・<paramref name="gy"/>・<paramref name="gs"/>は式で計算した座標と状態。
    /// <see cref="BulletCoder"/>は返されたイベントを当てて計算し直し、まだ合わなければ同じtickでもう一度呼ぶ。
    /// イベントの候補ごとに「再現できるtick数で節約できるビット数」から「イベントを書くビット数」を引き、いちばん得なものを選ぶ。どれも得でなければ<c>Leave</c>を返し、式での予測をやめる。
    /// </remarks>
    public Step Next(Bullet f, uint[] x, uint[] y, uint[] k, uint[] st, int t, uint gx, uint gy, uint gs, List<(uint Speed, uint Angle)> programs, List<(uint Turn, uint Speed)> turns, BulletCoder coder)
    {
        if (_bullet == f && _tick == t) _calls++; else (_bullet, _tick, _calls, _then) = (f, t, 0, null);
        if ((x[t] | y[t] | k[t] | st[t]) == 0) return Step.Gone;
        int low = (int)(st[t] & 7), was = (int)(f.State & 7);
        if (_calls == 0 && Reborn(x, y, k, st, t)) return Step.Reborn;
        if (st[t] != gs || k[t] != f.Kind)
        {
            if (!f.Fitted) return Step.State;
            if (_calls > 4) return Step.Leave;
            if (f.Now.Spawn != 0)
            {
                if (low == was) return Step.SpawnWait;
                if (low is not (1 or 5)) return Step.Leave;
                // 出現の演出が終わるtickに消え始めることもある。先に演出を終わらせてから状態を直す
                return (gs & 7) == was ? Step.SpawnEnd : Step.State;
            }
            return Step.State;
        }
        if (!f.Fitted) return Step.Miss;
        if (coder.Sways && !f.Paused)
        {
            Open(x, y, k, st, t);
            if (f.Sway > 0) { if (_calls > 0 || Still(t)) return _calls > 0 ? Step.Leave : Step.Pause; return Math.Abs((double)Float(gy) - Float(y[t])) < Small && Math.Abs((double)Float(x[t]) - Float(f.X)) < 0.2 ? Step.Miss : Step.Leave; }
            for (int kind = 0; kind < 2; kind++) if (Swings(kind, 0, t)) return kind == 0 ? Step.Sway1 : Step.Sway2;
        }
        if (_then is { } then) { _then = null; return then; }
        if (f.Paused) return Step.Pause;
        bool still = x[t] == f.X && y[t] == f.Y;
        if (still && Math.Abs(f.Now.Speed) > 0.02) return Step.Pause;
        bool small = Math.Abs((double)Float(gx) - Float(x[t])) < Small && Math.Abs((double)Float(gy) - Float(y[t])) < Small;
        // 小さなずれは残差で済ませる。最近の8tickのうち6回以上ずれていたら動きが変わったとみなして候補を探す
        if (small && !(System.Numerics.BitOperations.PopCount((uint)f.Recent & 255) >= 6 && f.Now.Spawn == 0)) return Step.Miss;
        if (_calls > 3) return Step.Leave;

        Open(x, y, k, st, t);
        var now = f.Now;
        var best = Step.Leave;
        Step? after = null;
        double gain = 0;
        // この動きで続けたときの得を計算し、いまの候補より得なら入れ替える。costはイベントを書くビット数
        void Consider(in Motion m, List<Turning>? like, Step step, double cost, Step? second = null)
        {
            var r = Try(m, like, t);
            double g = Worth(r.Length) - r.Bits - cost + (t + r.Length == _end ? 6 : 0);
            if (r.Length > 0 && g > gain) (gain, best, after) = (g, step, second);
        }
        if (small) gain = Worth(_end - t) - Try(now, f.Like, t).Bits;
        if (f.Like is not null) Consider(now, null, Step.Alone, 5);
        for (int side = 0; side < 2; side++)
        {
            var m = now;
            m.Flip(side == 1);
            Consider(m, f.Like, side == 0 ? Step.FlipX : Step.FlipY, 5);
        }
        double enough = Worth(_end - t) - 20;
        for (int i = 0; i < Math.Min(programs.Count, 24) && gain < enough; i++)
            for (int sign = 0; sign < (programs[i].Angle is 0 or >= 0x7F800000 ? 1 : 2); sign++)
            {
                var m = now;
                var (g, w) = (Float(programs[i].Speed), sign == 0 ? Float(programs[i].Angle) : -Float(programs[i].Angle));
                m.Apply(new Turning(0, false, g, w));
                Consider(m, f.Like, Step.Program(g, w), 6 + 2 * ColumnCodec.BitLength((uint)i));
            }
        for (int i = 0; i < Math.Min(turns.Count, 24) && gain < enough; i++)
            for (int sign = 0; sign < 2; sign++)
            {
                var (p, q) = (sign == 0 ? Float(turns[i].Turn) : -Float(turns[i].Turn), Float(turns[i].Speed));
                var m = now;
                m.Apply(new Turning(0, true, p, q));
                Consider(m, f.Like, Step.Turn(p, q), 7 + 2 * ColumnCodec.BitLength((uint)i));
                if (now.Mode != 2) continue;
                foreach (float n in Lengths(q, now.SpeedStep, t))
                {
                    m = now;
                    m.Apply(new Turning(0, true, p, q, n));
                    Consider(m, f.Like, Step.Turn(p, q, n), 7 + 2 * ColumnCodec.BitLength((uint)i) + (n == now.SpeedStep ? 0 : 12));
                }
            }
        if (gain < enough && _end - t >= 4)
        {
            var m = now;
            var (dx, dy) = Moved(t);
            m.Mode = 0;
            (m.SpeedStep, m.AngleStep) = now.Spawn == 0 && now.Speed != 0 ? ((float)(Math.Sqrt(dx * dx + dy * dy) - now.Speed), (float)Wrap(Math.Atan2(dy, dx) - now.Angle)) : (0, 0);
            if (Math.Abs(m.SpeedStep) < 0.5 && Math.Abs(m.AngleStep) < 0.6 && Fit(ref m, null, t, W | G) >= 4)
                foreach (var e in Nice(new Turning(0, false, m.SpeedStep, m.AngleStep), now.Speed))
                {
                    var c = now;
                    c.Apply(e);
                    Consider(c, f.Like, Step.Program(e.P, e.Q), 74);
                }
        }
        if (gain < enough && now.Spawn == 0)
        {
            // 向きも速さも変わった場合。その後はまっすぐ飛ぶか、同時に加速か回転も始めたかを調べる。
            var (dx, dy) = Moved(t);
            double size = Math.Sqrt(dx * dx + dy * dy), to = Math.Atan2(dy, dx);
            var m = now;
            m.Set(0, 0);
            m.Aim((float)to, (float)size);
            Fit(ref m, null, t, A | S);
            m.Set(0, 0);
            var r = Try(m, f.Like, t);
            Exact(ref m, f.Like, t, ref r);
            Redirect(m, null);
            if (now.Mode == 2) foreach (float n in Lengths(m.Speed, now.SpeedStep, t)) Redirect(m, null, n);
            if (gain < enough && size < 0.3 && Math.Abs(now.Speed) + size < 40) FromRest(to, size);
            if (gain < enough && _end - t >= 5)
            {
                var (ex, ey) = Moved(t + 2);
                double w = Wrap(Math.Atan2(ey, ex) - to) / 2, g = (Math.Sqrt(ex * ex + ey * ey) - size) / 2;
                m = now;
                m.Aim((float)(to - w), (float)(size - g));
                m.Set((float)g, (float)w);
                if (Fit(ref m, null, t, A | S | W | G) >= 4)
                    foreach (var e in Nice(new Turning(0, false, m.SpeedStep, m.AngleStep), m.Speed))
                    {
                        var c = m;
                        if (Math.Abs(c.Speed) < 1e-4) c.Aim(c.Angle, 0);
                        c.Apply(e);
                        var rr = Try(c, f.Like, t);
                        Polish(ref c, f.Like, t, ref rr);
                        Redirect(c, Step.Program(e.P, e.Q));
                    }
            }

            // 止まった状態から新しい向きへ加速し直す場合（咲夜の時止めの後など）。
            void FromRest(double to, double size)
            {
                var m = now;
                m.Set(0, 0);
                m.Aim((float)to, 0);
                m.Set((float)size, 0);
                if (Fit(ref m, null, t, A | G, 256) < 3) return;
                double turn = Wrap((double)m.Angle - now.Angle);
                foreach (var e in Nice(new Turning(0, false, m.SpeedStep, 0), 0))
                {
                    if (e.IsBrake) continue;
                    float p = (float)turn, zero = 0, g = e.P, w = 0;
                    int length = -1;
                    int Miss(float p1, float s1, float g1, float w1)
                    {
                        var c = now;
                        c.Apply(new Turning(0, true, p1, 0));
                        c.Apply(new Turning(0, false, g1, e.Q));
                        var z = Try(c, null, t);
                        if (length < 0) length = z.Length;
                        return z.Length < length ? int.MaxValue : z.Bits;
                    }
                    Refine(ref p, ref zero, ref g, ref w, 1, Miss);
                    var made = now;
                    made.Apply(new Turning(0, true, p, 0));
                    made.Apply(new Turning(0, false, g, e.Q));
                    Consider(made, null, Step.Turn(p, 0), 60, Step.Program(g, e.Q));
                }
            }

            // 向きと速さをmの値に変えるイベントを候補にする。向きの変化は0.25度単位の切りのよい値も試す
            void Redirect(Motion m, Step? second, float again = 0)
            {
                double turn = Wrap((double)m.Angle - now.Angle), round = Math.Round(turn / Degree * 4) / 4 * Degree;
                foreach (double q in new[] { round, turn })
                {
                    if (Math.Abs(q - turn) > 4e-5) continue;
                    var made = now;
                    float to1 = (float)q, s1 = m.Speed, z1 = 0, z2 = 0;
                    if (second is null)
                    {
                        int length = -1;
                        Refine(ref to1, ref s1, ref z1, ref z2, q == round ? 0 : 1, (p1, _, _, _) => { var c = now; c.Apply(new Turning(0, true, p1, m.Speed, again)); var z = Try(c, f.Like, t); if (length < 0) length = z.Length; return z.Length < length ? int.MaxValue : z.Bits; });
                    }
                    made.Apply(new Turning(0, true, to1, m.Speed, again));
                    if (second is { } s) made.Apply(new Turning(0, false, s.P, s.Q));
                    Consider(made, f.Like, Step.Turn(to1, m.Speed, again), second is null ? 60 : 90, second);
                }
            }
        }
        _then = after;
        if (best == Step.Leave && small && gain > 0) return Step.Miss;
        return best;
    }
}
