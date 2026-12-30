namespace TH09.Layer0;

/// <summary>自機ショットの枠を読み書きする。種類ごとに決まった速さと同時に出るショットどうしの位置のずれから予測する。書くのは外れた分だけ。</summary>
/// <remarks>
/// 1tickごとに前からあるショットを枠の番号順に進めてから新しく出たショットを読み書きする。
/// 書く側と読む側は同じ計算をする。式や順番を変えると書いてあるblobを読めなくなるので<c>ColumnCodec.Encoding</c>の名前も変える。
/// </remarks>
/// <param name="moving">tickごとにゲームが動いていたか。</param>
/// <param name="foes">霊夢のC1が追いかける敵のxとyの列。添字は敵の枠の番号。-1なら使わない。</param>
internal sealed class ShotCoder(uint[][] columns, int ticks, bool[] moving, (int X, int Y)[] foes)
{
    // 移動の予測の数。番号ごとの予測は次のとおり。
    // 0 = 種類と状態ごとに決まった動き
    // 1 = このショットのこれまでの動き
    // 2 = 等速
    // 3 = 加速
    // 4 = 停止
    private const int Ways = 5;

    private readonly BitModels _bits = new(1 << 14), _six = new(64 * 64);
    // ショットの種類ごとに覚えておくもの。
    // _next = 次に出るショットの種類
    // _size = 幅
    // _tall = 高さ
    // _count = 同時に出る数。最初に出た1つの種類ごとに覚える
    private readonly Dictionary<uint, uint> _next = [], _size = [], _tall = [], _count = [];
    // 自機から見て出る位置（種類ごと）
    private readonly Dictionary<uint, (float X, float Y)> _off = [];
    // 1tickの移動量（種類・状態・軸ごと）
    private readonly Dictionary<(uint, uint, int), Step> _habit = [];
    // 最後に出たショットの枠の番号・幅・高さ
    private int _last;
    private uint _w, _h;
    // 出た直後の速さ（種類ごと）
    private readonly Dictionary<uint, double> _fast = [];

    /// <summary>1tickの移動量の範囲。座標はfloatに丸められているので動くたびに矛盾しない範囲まで狭める。矛盾したら作り直す。</summary>
    private struct Step
    {
        public double Low, High;
        public bool Known;
        public readonly double Middle => (Low + High) / 2;
        public void See(uint from, uint to)
        {
            double a = Value(from), b = Value(to);
            double room = (Math.BitIncrement(Math.Abs((float)b)) - Math.Abs((float)b)) / 2.0;
            double low = b - a - room, high = b - a + room;
            if (Known && Math.Max(low, Low) <= Math.Min(high, High)) (Low, High) = (Math.Max(low, Low), Math.Min(high, High));
            else (Low, High, Known) = (low, high, true);
        }
    }

    private struct Shot
    {
        public uint X, Y, Kind, State, W, H;
        // 直前の移動量（X1とY1）とその1つ前の移動量（X2とY2）
        public float X1, Y1, X2, Y2;
        public Step OwnX, OwnY;
        // Age = 動いた回数
        // Since = 今の状態になってからのtick数
        // Way = 次に使う予測の番号（Waysを参照）
        // Miss = 前に予測がすべて外れたときに近かった予測。0 = 0番 / 1 = 3番
        public int Age, Since, Way, Miss;
        // 霊夢のC1の式で敵を追いかけているか
        public bool Homes;
        public float Vx, Vy, Fast;   // 霊夢のC1でゲームが内部に持つ速度（x・y）と速さ
    }

    // 追いかけている相手。0 = いない。それ以外 = (敵の枠の番号 * 2 + 何tick前の位置を追うか) + 1
    private int _target;

    private (float X, float Y)? Target(int id, int t)
    {
        if (id == 0) return null;
        int e = (id - 1) >> 1, u = t - ((id - 1) & 1);
        if (e >= foes.Length || foes[e].X < 0 || u < 0) return null;
        uint x = Of(columns[foes[e].X], u), y = Of(columns[foes[e].Y], u);
        return (x | y) == 0 ? null : (Value(x), Value(y));
    }

    /// <summary>霊夢のC1の速度と速さを1tick進める（<c>0x004415E0</c>）。発射から40tick後に敵を追い始める。</summary>
    /// <remarks>
    /// 相手がいれば相手の方へ曲がる。速さは1〜10になる。いなければ向きは変わらず速さが10になるまで上がる。
    /// ゲームと同じ結果にするため計算のたびにfloatへ丸めている。<c>double</c>と<c>float</c>の型変換を消さないこと。
    /// </remarks>
    internal static (float X, float Y, float Fast) Home(float vx, float vy, float fast, float x, float y, (float X, float Y)? target)
    {
        if (target is not { } to)
        {
            if (!(fast < 10)) return (vx, vy, fast);
            float more = (float)((double)fast + 0.33333334f), one = (float)(1.0 / Size(vx, vy)), by = (float)((double)more * one);
            return ((float)((double)by * vx), (float)((double)by * vy), more);
        }
        float dx = (float)((double)to.X - x), dy = (float)((double)to.Y - y);
        float far = (float)((double)Size(dx, dy) / (float)((double)fast * 0.25));
        float near = (float)(1.0 / (far < 1 ? 1 : far));
        float ax = (float)((double)(float)((double)dx * near) + vx), ay = (float)((double)(float)((double)dy * near) + vy), size = Size(ax, ay);
        fast = size > 10 ? 10 : size < 1 ? 1 : size;
        float scale = (float)((double)(float)(1.0 / size) * fast);
        return ((float)((double)scale * ax), (float)((double)scale * ay), fast);
    }

    private static float Size(float x, float y) => (float)Math.Sqrt((float)((double)(float)((double)y * y) + (float)((double)x * x)));

    // 実際の移動と合う相手を順に試して探す。いなければ-1。書くときだけ使う
    private int FindTarget(in Shot q, uint x, uint y, int t)
    {
        for (int id = 0; id <= foes.Length * 2; id++)
        {
            if (id > 0 && Target(id, t) is null) continue;
            var (vx, vy, _) = Home(q.Vx, q.Vy, q.Fast, Value(q.X), Value(q.Y), Target(id, t));
            if (Math.Abs((double)Value(q.X) + vx - Value(x)) < 1e-3 && Math.Abs((double)Value(q.Y) + vy - Value(y)) < 1e-3) return id;
        }
        return -1;
    }

    private static float Value(uint b) => BitConverter.UInt32BitsToSingle(b);
    private static uint Bits(float v) => BitConverter.SingleToUInt32Bits(v);
    // 値が変わらない列は長さ1の配列で渡されることがある
    private static uint Of(uint[] c, int t) => c.Length == 1 ? c[0] : c[t];

    private uint Number<T>(ref T c, int six, uint value) where T : IBlobCoder, allows ref struct
    {
        int length = c.Six(_six, six * 64, ColumnCodec.BitLength(value));
        if (length > 32) throw new InvalidDataException("ショットの数が長すぎます");
        return length < 2 ? (uint)length : 1u << (length - 1) | c.Raw(value & ((1u << (length - 1)) - 1), length - 1);
    }

    private uint Near<T>(ref T c, int six, uint value, uint guess) where T : IBlobCoder, allows ref struct =>
        ColumnCodec.Restore(Number(ref c, six, ColumnCodec.MissOf(value, guess)), guess);

    private static uint At(float from, double step) => step == 0 ? Bits(from) : Bits((float)(from + step));

    /// <param name="slots">枠ごとの列の番号。1枠に6本（x・y・種類・状態・幅・高さ）。</param>
    public void Run<T>(ref T c, int[][] slots, bool writing) where T : IBlobCoder, allows ref struct
    {
        int n = slots.Length;
        var all = new Shot[n];
        var alive = new bool[n];
        var row = new uint[n][];
        for (int s = 0; s < n; s++) row[s] = new uint[6];
        Span<uint> gx = stackalloc uint[Ways], gy = stackalloc uint[Ways];
        // quiet = 最後にショットが出てからのtick数
        // gap = その前の間隔
        // pxとpy = 出たショットから求めた自機の位置
        // lead = 前回最初に出たショットの種類
        int quiet = 0, gap = 0;
        float px = 0, py = 0;
        uint lead = 0;
        for (int t = 0; t < ticks; t++)
        {
            bool go = moving[t];
            for (int s = 0; s < n; s++)
            {
                var v = row[s];
                bool now = false;
                if (writing) for (int p = 0; p < 6; p++) now |= (v[p] = Of(columns[slots[s][p]], t)) != 0;
                if (!alive[s]) continue;
                ref var q = ref all[s];
                q.Since++;
                bool stay = now && v[2] == q.Kind && (v[3] == q.State || q.State == 1);

                // 使うのは前に当たった予測。ゲームと一緒にショットも止まるtickでは停止の予測を使う
                uint state = q.State;
                _habit.TryGetValue((q.Kind, state, 0), out var hx);
                _habit.TryGetValue((q.Kind, state, 1), out var hy);
                float x = Value(q.X), y = Value(q.Y);
                Guess(ref q, x, y, hx, hy, gx, gy);
                int use = go || !_frozen ? q.Way : 4;
                var next = q.Homes && use != 4 ? Home(q.Vx, q.Vy, q.Fast, x, y, Target(_target, t)) : (q.Vx, q.Vy, q.Fast);
                if (q.Homes && state == 1) (gx[0], gy[0]) = (Bits((float)((double)x + next.Item1)), Bits((float)((double)y + next.Item2)));
                int edge = OutOf(gx[0], gy[0]);
                int cls = (q.Kind & 7) != 0 ? 1 : 0, two = state == 2 ? 1 : 0;
                int age = state == 2 ? Math.Min(q.Since, 31) : Math.Min(q.Since, 3);
                int ctx = (((two * 2 + cls) * 3 + edge) * Ways + use) * 2 + (go ? 1 : 0);

                bool plain = stay && v[3] == state && v[4] == q.W && v[5] == q.H && v[0] == gx[use] && v[1] == gy[use];
                if (c.Bit(ref _bits[ctx * 32 + age], plain))
                {
                    (v[0], v[1], v[2], v[3], v[4], v[5]) = (gx[use], gy[use], q.Kind, state, q.W, q.H);
                }
                else
                {
                    if (!c.Bit(ref _bits[0x2000 + (two * 3 + edge) * 32 + age], stay))
                    {
                        alive[s] = false;
                        if (!writing) Array.Clear(v);
                        continue;
                    }
                    v[2] = q.Kind;
                    if (c.Bit(ref _bits[0x2100 + two + 2 * cls], v[3] == state)) v[3] = state;
                    else v[3] = c.Bit(ref _bits[0x2110], v[3] == 2) ? 2 : c.Raw(v[3], 32);
                    v[4] = c.Bit(ref _bits[0x2120 + cls], v[4] == q.W) ? q.W : Near(ref c, 0, v[4], q.W);
                    v[5] = c.Bit(ref _bits[0x2130 + cls], v[5] == q.H) ? q.H : Near(ref c, 1, v[5], q.H);
                    if (v[3] != state)
                    {
                        q.Since = 0;
                        // 敵に当たって状態が変わると速さが8分の1になる
                        q.OwnX.Low /= 8;
                        q.OwnX.High /= 8;
                        q.OwnY.Low /= 8;
                        q.OwnY.High /= 8;
                        q.Way = 1;
                        if (!_habit.TryGetValue((q.Kind, v[3], 0), out hx) | !_habit.TryGetValue((q.Kind, v[3], 1), out hy))
                        {
                            hx = new Step { Known = true, Low = q.X1 / 8, High = q.X1 / 8 };
                            hy = new Step { Known = true, Low = q.Y1 / 8, High = q.Y1 / 8 };
                        }
                        Guess(ref q, x, y, hx, hy, gx, gy);
                    }
                    int way = 0, w0 = 0x2200 + (cls * 2 + (v[3] == 2 ? 1 : 0)) * 64 + q.Way * 8;
                    while (way < Ways && !c.Bit(ref _bits[w0 + way], v[0] == gx[way] && v[1] == gy[way])) way++;
                    if (way < Ways)
                    {
                        (v[0], v[1]) = (gx[way], gy[way]);
                        if (!go) _frozen = way == 4;
                        if (way != 4) q.Way = way;
                    }
                    else if (state == 1 && v[3] == 1 && q.Age > 3 && c.Bit(ref _bits[0x2450 + (q.Homes ? 1 : 0)], writing && (_found = FindTarget(Start(ref q), v[0], v[1], t)) >= 0))
                    {
                        // 敵を追いかけ始めたときと相手が変わったとき
                        Start(ref q);
                        _target = (int)Number(ref c, 46, (uint)_found);
                        next = Home(q.Vx, q.Vy, q.Fast, x, y, Target(_target, t));
                        v[0] = Near(ref c, 47, v[0], Bits((float)((double)x + next.Item1)));
                        v[1] = Near(ref c, 47, v[1], Bits((float)((double)y + next.Item2)));
                        q.Homes = true;
                        q.Way = 0;
                    }
                    else
                    {
                        q.Homes = false;
                        // どの予測も外れたので0番と3番のうち近い方との差を書く
                        int near = c.Bit(ref _bits[0x2400 + cls * 4 + q.Miss], writing && Closer(v, gx[0], gy[0], gx[3], gy[3])) ? 0 : 3;
                        q.Miss = near == 0 ? 0 : 1;
                        int six = 2 + (near == 0 ? 0 : 1) + 2 * cls + 4 * (v[3] == 2 ? 1 : 0);
                        v[0] = Near(ref c, six, v[0], gx[near]);
                        // 出て最初の移動なら種類ごとの速さとxの移動量からyの移動量が決まる
                        double fast = _fast.GetValueOrDefault(q.Kind), side = Value(v[0]) - x, rest = fast * fast - side * side;
                        if (q.Age == 0 && fast > 0 && rest >= 0)
                        {
                            bool up = c.Bit(ref _bits[0x2440 + cls], Value(v[1]) <= y);
                            v[1] = Near(ref c, 44, v[1], Bits((float)(y + (up ? -Math.Sqrt(rest) : Math.Sqrt(rest)))));
                        }
                        else v[1] = Near(ref c, six + 8, v[1], gy[near]);
                        double down = Value(v[1]) - y;
                        if (q.Age == 0) _fast[q.Kind] = Speed(Math.Sqrt(side * side + down * down));
                        q.Way = near == 0 && q.Age > 1 ? 1 : near;
                    }
                }
                if (q.Homes && (v[0] != q.X || v[1] != q.Y)) (q.Vx, q.Vy, q.Fast) = next;
                if (v[0] != q.X || v[1] != q.Y)
                {
                    _habit.TryGetValue((q.Kind, v[3], 0), out hx);
                    _habit.TryGetValue((q.Kind, v[3], 1), out hy);
                    hx.See(q.X, v[0]);
                    hy.See(q.Y, v[1]);
                    (_habit[(q.Kind, v[3], 0)], _habit[(q.Kind, v[3], 1)]) = (hx, hy);
                    q.OwnX.See(q.X, v[0]);
                    q.OwnY.See(q.Y, v[1]);
                    (q.X2, q.Y2) = (q.X1, q.Y1);
                    (q.X1, q.Y1) = (Value(v[0]) - x, Value(v[1]) - y);
                    q.Age++;
                }
                (q.X, q.Y, q.State, q.W, q.H) = (v[0], v[1], v[3], v[4], v[5]);
            }

            // このtickに新しく出たショットを枠の番号の小さい順に読み書きする
            int born = 0;
            uint before = lead, first = 0;
            quiet++;
            for (int s = 0; ; s++)
            {
                if (writing) while (s < n && (alive[s] || !Any(row[s]))) s++;
                int left = born == 0 ? 0 : (int)Math.Min(_count.GetValueOrDefault(first), 14) - born;
                int more = born == 0 ? (Math.Min(quiet, 31) * 32 + Math.Min(gap, 31)) * 2 + (go ? 1 : 0) : 2048 + Math.Clamp(left + 1, 0, 7);
                if (!c.Bit(ref _bits[0x2800 + more], s < n)) break;
                int free = 0, at = born == 0 ? 0 : _last + 1;
                for (; at < n; at++)
                    if (!alive[at] && c.Bit(ref _bits[0x2500 + (born == 0 ? 0 : 1) * 8 + Math.Min(free++, 7)], at == s)) break;
                if (at >= n) throw new InvalidDataException("ショットの枠がありません");
                s = _last = at;
                var v = row[s];
                uint link = born == 0 ? before | 1u << 31 : before, kind = _next.GetValueOrDefault(link);
                // 種類のbit12〜23はショットの定義の位置（4バイト単位）。定義は1件が0x38バイトなので0xE000を足すと次の定義になる
                if (c.Bit(ref _bits[0x2520 + (born == 0 ? 0 : 1) + (kind == 0 ? 2 : 0)], v[2] == kind)) v[2] = kind;
                else if (c.Bit(ref _bits[0x2524 + (born == 0 ? 0 : 1)], v[2] == before + 0xE000)) v[2] = before + 0xE000;
                else v[2] = before + ColumnCodec.UnZigZag(Number(ref c, 40 + (born == 0 ? 0 : 1), ColumnCodec.ZigZag(v[2] - before)));
                _next[link] = before = v[2];
                if (born == 0) lead = first = v[2];
                bool sized = _size.TryGetValue(v[2], out uint w);
                uint h = _tall.GetValueOrDefault(v[2]);
                if (!sized) (w, h) = (_w, _h);
                if (c.Bit(ref _bits[0x2528 + (sized ? 1 : 0)], v[3] == 1 && v[4] == w && v[5] == h)) (v[3], v[4], v[5]) = (1, w, h);
                else
                {
                    v[3] = c.Bit(ref _bits[0x252A], v[3] == 1) ? 1 : c.Raw(v[3], 32);
                    v[4] = c.Bit(ref _bits[0x252B], v[4] == w) ? w : Near(ref c, 42, v[4], w);
                    v[5] = c.Bit(ref _bits[0x252C], v[5] == h) ? h : Near(ref c, 43, v[5], h);
                }
                (_w, _h) = (v[4], v[5]);
                (_size[v[2]], _tall[v[2]]) = (v[4], v[5]);

                // 最初の1つの位置から自機の位置を求める。2つ目からは自機の位置に種類ごとのずれを足して予測する
                bool known = _off.TryGetValue(v[2], out var off);
                uint ax = Bits(px + off.X), ay = Bits(py + off.Y);
                int ago = Math.Min(quiet / 4, 3), group = born == 0 ? 0 : known ? 1 : 2;
                int six0 = group == 0 ? 24 + 2 * ago : 16 + 2 * group;
                v[0] = c.Bit(ref _bits[0x2530 + group * 8 + ago], v[0] == ax) ? ax : Near(ref c, six0, v[0], ax);
                v[1] = c.Bit(ref _bits[0x2550 + group * 16 + ago * 2 + (v[0] == ax ? 1 : 0)], v[1] == ay) ? ay : Near(ref c, six0 + 1, v[1], ay);
                if (born == 0) (px, py) = (Value(v[0]) - off.X, Value(v[1]) - off.Y);
                else _off[v[2]] = (Value(v[0]) - px, Value(v[1]) - py);
                if (born == 0 && !known) _off[v[2]] = (0, 0);
                all[s] = new Shot { X = v[0], Y = v[1], Kind = v[2], State = v[3], W = v[4], H = v[5] };
                alive[s] = true;
                born++;
            }
            if (born > 0) { _count[first] = (uint)born; gap = quiet; quiet = 0; }
            if (!writing)
                for (int s = 0; s < n; s++)
                    if (alive[s])
                        for (int p = 0; p < 6; p++) columns[slots[s][p]][t] = row[s][p];
        }
    }

    private static bool Any(uint[] v) => (v[0] | v[1] | v[2] | v[3] | v[4] | v[5]) != 0;

    private static bool Closer(uint[] v, uint ax, uint ay, uint bx, uint by) =>
        ColumnCodec.BitLength(ColumnCodec.MissOf(v[0], ax)) + ColumnCodec.BitLength(ColumnCodec.MissOf(v[1], ay))
        <= ColumnCodec.BitLength(ColumnCodec.MissOf(v[0], bx)) + ColumnCodec.BitLength(ColumnCodec.MissOf(v[1], by));

    // 速さは0.5の倍数のことが多いので近ければその値に丸める
    private static double Speed(double v)
    {
        double near = Math.Floor(v * 2 + 0.5) / 2;
        return Math.Abs(near - v) < 0.0005 ? near : v;
    }

    private int _found;
    private bool _frozen = true;   // ゲームが止まっているtickにショットも止まるか

    // 追いかけ始めるときの速度はそれまでの動きから求める
    private static ref Shot Start(ref Shot q)
    {
        if (!q.Homes) (q.Vx, q.Vy, q.Fast) = ((float)q.OwnX.Middle, (float)q.OwnY.Middle, (float)Speed(Math.Sqrt(q.OwnX.Middle * q.OwnX.Middle + q.OwnY.Middle * q.OwnY.Middle)));
        return ref q;
    }

    // 予測した位置を中央から近い順に0・1・2に分ける。確率を選ぶのに使う
    private static int OutOf(uint x, uint y)
    {
        float a = Math.Abs(Value(x)), b = Value(y);
        return a > 170 || b < -20 || b > 470 ? 2 : a > 150 || b < 0 || b > 448 ? 1 : 0;
    }

    private static void Guess(ref Shot q, float x, float y, in Step hx, in Step hy, Span<uint> gx, Span<uint> gy)
    {
        (gx[4], gy[4]) = (q.X, q.Y);
        (gx[2], gy[2]) = (At(x, q.X1), At(y, q.Y1));
        (gx[0], gy[0]) = hx.Known ? (At(x, hx.Middle), At(y, hy.Middle)) : (gx[2], gy[2]);
        (gx[1], gy[1]) = q.OwnX.Known ? (At(x, q.OwnX.Middle), At(y, q.OwnY.Middle)) : (gx[2], gy[2]);
        (gx[3], gy[3]) = (At(x, 2.0 * q.X1 - q.X2), At(y, 2.0 * q.Y1 - q.Y2));
    }
}
