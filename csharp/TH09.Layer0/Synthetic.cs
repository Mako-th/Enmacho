namespace TH09.Layer0;

/// <summary>自己検査に使う合成データを作る。実データには出にくい境界の形も入れる。</summary>
/// <remarks>値はfloat・double・整数の四則だけで作る。どのPCでも同じ列になるようにするため。</remarks>
public static class Synthetic
{
    // ColumnCodec.Methodと同じ番号。自己検査はblobに書いてある番号を直接読んで比べる
    public const byte Constant = 0, Words = 1, Changes = 2, Rng = 3, Shown = 4, Position = 5, Linked = 6, Player = 7,
                      Timer = 8, ExPosition = 9, Enemy = 10, Shot = 11, Bullet = 12, Hazard = 13, Blast = 14;

    /// <summary>合成データ1件。</summary>
    /// <param name="Label">検査の結果に出す名前。</param>
    /// <param name="Names">列名。</param>
    /// <param name="Columns">列の値。</param>
    /// <param name="Ticks">tick数。</param>
    /// <param name="Methods">列ごとの期待する方式。想定した処理を通ったかを検証する。ない列は検証しない。</param>
    public sealed record Case(string Label, string[] Names, uint[][] Columns, int Ticks,
                              IReadOnlyDictionary<string, byte> Methods);

    private sealed class Builder(int ticks)
    {
        private readonly List<string> _names = [];
        private readonly List<uint[]> _columns = [];
        private readonly Dictionary<string, byte> _methods = new(StringComparer.Ordinal);

        public int Ticks => ticks;

        public uint[] this[string name] => _columns[_names.IndexOf(name)];

        public void Add(string name, byte method, Func<int, uint> value)
        {
            var c = new uint[ticks];
            for (int t = 0; t < ticks; t++) c[t] = value(t);
            Add(name, method, c);
        }

        public void Add(string name, byte method, uint[] column)
        {
            _names.Add(name);
            _columns.Add(column);
            _methods[name] = method;
        }

        public Case Done(string label) => new(label, [.. _names], [.. _columns], ticks, _methods);
    }

    /// <summary>往復の検査に使う合成データの一覧。</summary>
    public static IEnumerable<Case> All()
    {
        yield return Short("0tick", 0);
        yield return Short("1tick", 1);
        yield return AllConstant();
        yield return SpecialFloats();
        yield return WideRng();
        yield return Blinking();
        yield return BornAtTheLastTick();
        yield return SmallestLinked();
        yield return LinkedFromTheStart();
        yield return HazardWithoutSource();
        yield return HazardWithHole();
        yield return HazardSwapsTheWholeList();
        yield return HazardSkipsManyItems();
        yield return InputAfterPlayer();
        yield return ConstantInput();
        yield return Fixed();
        yield return Window();
        yield return Rules();
        for (uint seed = 1; seed <= 60; seed++) yield return Damaged(seed);
        for (uint seed = 1; seed <= 20; seed++) yield return Mixed(seed);
    }

    /// <summary>列ごとに書く方式と座標・出現位置・状態の予測の分岐をすべて通す列。</summary>
    /// <remarks>自己検査の固定のblobはこのデータと<see cref="Window"/>と<see cref="Rules"/>を1回ずつ符号化したもの。形式の名前を変えたら固定のblobとフィンガープリントを作り直す。</remarks>
    public static Case Fixed()
    {
        var b = new Builder(128);
        AddOwnMoves(b);
        AddFollowers(b);
        AddSameSpeedPairs(b);
        AddRings(b);
        AddRows(b);
        AddSecondLife(b);
        AddSlotAttributes(b);
        AddDriftingCoordinates(b);
        AddPlayers(b);
        AddPlainColumns(b);
        return b.Done("列ごとに書く方式");
    }

    // ------------------------------------------------------------------ 固定の列を作る部品

    // tick bornに出て、movesの移動量で1tickずつ動いて消える座標。
    private static uint[] Path(int ticks, int born, float start, IEnumerable<float> moves)
    {
        var c = new uint[ticks];
        float p = start;
        int t = born;
        c[t] = F(p);
        foreach (float move in moves) c[++t] = F(p += move);
        return c;
    }

    private static IEnumerable<float> Run(float speed, int count) => Enumerable.Repeat(speed, count);

    // 自分の動きだけを使う代わりの予測を通す列。速度を止める・戻す・何倍かにする、の順に切り替える。
    private static void AddOwnMoves(Builder b)
    {
        float[] moves =
        [
            .. Run(1.5f, 8), 0f, .. Run(1.5f, 5), 0.75f, .. Run(0.75f, 4), 2.25f, .. Run(1.5f, 4),
            5.25f, .. Run(3.75f, 4), 6f, 2.25f, .. Run(2.25f, 4), 4.5f, .. Run(3f, 4), .. Run(-3f, 4),
        ];
        b.Add("p1_e1_x", Position, Path(b.Ticks, 0, 40.5f, moves));

        // 一定の角度ずつ曲がり、途中で曲がる角度が変わる。
        var (x, y) = (new uint[b.Ticks], new uint[b.Ticks]);
        float px = 10f, py = 220f, vx = 3f, vy = 0f;
        for (int t = 0; t < 72; t++)
        {
            (x[t], y[t]) = (F(px), F(py));
            var (cos, sin) = t < 40 ? (0.9659258f, 0.25881904f) : (0.8660254f, 0.5f);
            (vx, vy) = (vx * cos - vy * sin, vx * sin + vy * cos);
            px += vx;
            py += vy;
        }
        b.Add("ex1_x", Position, x);
        b.Add("ex1_y", Position, y);

        // 速度が毎tick2.5倍になる（「前後の和 ÷ 真ん中」が2を超える）。
        float speed = 0.05f;
        b.Add("ex2_x", Position, Path(b.Ticks, 0, 3f, Enumerable.Range(0, 8).Select(_ => speed *= 2.5f)));
        // 速い移動と、移動とみなさない大きな飛び。
        b.Add("ex3_x", Position, Path(b.Ticks, 0, -900f, [.. Run(48f, 6), 100f, .. Run(48f, 6), .. Run(63f, 4)]));
    }

    // 同じtickに出た物の動きを使う代わりの予測を通す列。どの列も直前の列の動きから1tick分の移動量を作る。
    private static void AddFollowers(Builder b)
    {
        const int born = 1, length = 40;
        (float Start, float Speed, int At)[] plan =
        [
            (-150f, 2f, -1), (-90f, 5f, 8), (-210f, 9f, 12), (30f, 3f, 16), (90f, 7f, 20), (170f, 4f, 24),
        ];
        var made = new List<float[]>();
        for (int k = 0; k < plan.Length; k++)
        {
            var (start, speed, at) = plan[k];
            var p = new float[length];
            p[0] = start;
            for (int i = 1; i < length; i++)
            {
                // 3本目は途中で速度を変える（次の列が同じ割合で変わる）。
                float move = k == 2 && i >= 16 ? speed * 1.25f : speed;
                if (i == at)
                {
                    var m = made[k - 1];
                    float its = m[i] - m[i - 1];
                    move = k switch
                    {
                        1 => its,
                        2 => -its,
                        3 => speed * (its / (m[i - 1] - m[i - 2])),
                        4 => its - (p[i - 1] - m[i - 1]) / 7,
                        _ => its + (p[i - 1] - m[i - 1]),
                    };
                }
                p[i] = p[i - 1] + move;
            }
            made.Add(p);
            b.Add($"p1_b{30 + k}_x", Position, t => t >= born && t < born + length ? F(p[t - born]) : 0);
        }
    }

    // 速さが同じ2つの物。2つ目のyは1tickだけ、速さが同じになる移動量で動く（正と負）。
    private static void AddSameSpeedPairs(Builder b)
    {
        const int born = 2;
        b.Add("p1_b10_x", Position, Path(b.Ticks, born, -100f, Run(3f, 30)));
        b.Add("p1_b10_y", Position, Path(b.Ticks, born, 20f, Run(4f, 30)));
        b.Add("p1_b11_x", Position, Path(b.Ticks, born, -30f, Run(4f, 30)));
        b.Add("p1_b11_y", Position, Path(b.Ticks, born, 90f, [.. Run(10f, 9), 3f, .. Run(10f, 9), -3f, .. Run(10f, 10)]));
    }

    // cosとsinの値（20度・50度・80度・110度）。
    private static readonly (float Cos, float Sin)[] Angles =
    [
        (0.9396926f, 0.34202015f), (0.64278764f, 0.76604444f), (0.17364818f, 0.9848077f), (-0.34202015f, 0.9396926f),
    ];

    // 中心から出る弾。速度の`lead`倍だけずれた所に出る。6tickの間は元の速度、次のtickは`1 + grow`倍、その後は`grow`倍で動く。
    private static void AddBullet(Builder b, string slot, int born, (float X, float Y) center,
                                  (float X, float Y) v, float lead, float grow)
    {
        uint[] Axis(float c, float speed) => Path(b.Ticks, born, c + lead * speed,
            [.. Run(speed, 6), (1 + grow) * speed, .. Run(grow * speed, 14)]);
        b.Add(slot + "_x", Position, Axis(center.X, v.X));
        b.Add(slot + "_y", Position, Axis(center.Y, v.Y));
    }

    // 円に並ぶ弾と等しい角度で並ぶ弾。
    private static void AddRings(Builder b)
    {
        (float X, float Y)[] sameSpeed = [(3f, 4f), (4f, -3f), (-4f, 3f)];
        for (int k = 0; k < sameSpeed.Length; k++)
            AddBullet(b, $"p1_b{k}", 3, (-40f, 150f), sameSpeed[k], -7f, 2f);
        for (int k = 0; k < Angles.Length; k++)
        {
            var v = (4f * Angles[k].Cos, 4f * Angles[k].Sin);
            AddBullet(b, $"p2_b{k}", 4, (60f, 200f), v, -7f, 2f);
        }
        // 次の4つは中心から1tick分だけ先に出る。出現の演出が終わると速さが2.5倍になる
        for (int k = 0; k < Angles.Length; k++)
        {
            var v = (3f * Angles[k].Cos, 3f * Angles[k].Sin);
            AddBullet(b, $"p2_b{4 + k}", 5, (-60f, 300f), v, 1f, 2.5f);
        }
    }

    // 2次式の並び（間隔が同じだけ広がる）と等間隔の並び。
    private static void AddRows(Builder b)
    {
        float[] quadratic = [20f, 28f, 42f, 62f];
        for (int k = 0; k < quadratic.Length; k++)
            b.Add($"p2_e{4 + k}_x", Position, Path(b.Ticks, 6, quadratic[k], Run(2f, 20)));
        float[] even = [80f, 95f, 110f];
        for (int k = 0; k < even.Length; k++)
            b.Add($"p2_e{1 + k}_x", Position, Path(b.Ticks, 7, even[k], Run(1.5f, 20)));
    }

    // 消えた枠にもう一度出る物。ほかに何も出ないtickに、前の物が消えた所の近くへ出る
    private static void AddSecondLife(Builder b)
    {
        b.Add("p2_e0_x", Position, t => t is >= 8 and < 12 ? F(-33f + t) : 0);
        b.Add("p1_e0_x", Position, t => t is >= 10 and < 14 ? F(200f + 2 * (t - 10))
                                        : t is >= 40 and < 50 ? F(206.25f + 2 * (t - 40)) : 0);
    }

    // 同じ枠のxに合わせて変わる列。xの列からの離れ方を5種類にして、組の数の上限を超えさせる
    private static void AddSlotAttributes(Builder b)
    {
        (int From, int To)[][] lives =
        [
            [(9, 30), (44, 70), (84, 110)],
            [(9, 34), (46, 72), (86, 112)],
        ];
        uint[][] types = [[5, 9, 11], [5, 13, 13]];
        for (int k = 0; k < lives.Length; k++)
        {
            var slot = $"p1_b{20 + k}";
            var mine = lives[k];
            var kinds = types[k];
            int shift = k;
            int Life(int t) => Array.FindIndex(mine, l => t >= l.From && t < l.To);
            int Age(int t) => Life(t) is >= 0 and var n ? t - mine[n].From : -1;
            b.Add(slot + "_x", Position, t => Life(t) >= 0 ? F(-120f + 70 * shift + 1.25f * Age(t)) : 0);
            b.Add(slot + "_y", Position, t => Life(t) >= 0 ? F(60f + 2.5f * Age(t)) : 0);
            b.Add(slot + "_state", Linked, t => Age(t) < 0 ? 0u : Age(t) < 8 ? 1u : 2u);
            b.Add(slot + "_type", Linked, t => Life(t) is >= 0 and var n ? kinds[n] : 0);
            b.Add(slot + "_half_x", Linked, t => Age(t) < 0 ? 0 : F(Age(t) < 8 ? 2f : 4f));
            b.Add(slot + "_half_y", Linked, t => Age(t) < 0 ? 0 : F(Age(t) < 8 + shift ? 2f : 6f));
            // 続けて変わるtickを作る
            b.Add(slot + "_flag", Linked, t => Age(t) is 3 or 5 ? 1u : Age(t) == 4 ? 2u + (uint)Life(t) : 0u);
        }
    }

    // floatに丸めると1tickの移動量が揺れる座標。
    private static void AddDriftingCoordinates(Builder b)
    {
        // 一定の速度。消えてから別の所に出る。
        b.Add("p1_b40_x", Position, t => t is >= 40 and < 50 ? 0 : F(-60f + 1.7f * t + (t >= 50 ? 100f : 0f)));
        b.Add("p1_b40_y", Position, t => t is >= 40 and < 50 ? 0 : F(30f + 0.3f * t));
        // 2次式。
        b.Add("p1_b41_x", Position, t => F(100f + 0.5f * t + 0.03f * t * t));
        b.Add("p1_b41_y", Position, t => F(-50f + 1.1f * t - 0.0213f * t * t));
        b.Add("ex0_x", Position, t => F(300f - 2.3333f * t));
        b.Add("ex0_y", Position, t => t < 5 ? 0 : F(-7.7f + t * 0.1f));
        b.Add("p2_blast0_x", Position, t => F(t < 60 ? 5f : 5f + (t - 60) * 4f));
        b.Add("p2_blast0_y", Position, t => F(t % 30 < 29 ? 64f : 65f));
        // 値が2の累乗をまたぎ、丸めの幅が変わる等速の動き。幅の計算が変わると予測値がずれる。
        b.Add("p2_b40_x", Position, t => F(1.9f + 0.7f * t));
        b.Add("p2_b40_y", Position, t => F(7.9f + 1.37f * t));
    }

    private static void AddPlayers(Builder b)
    {
        // 同じ向きを低速（0x04）ありとなしで押す。
        uint[] keys1 = Keys(b.Ticks, t => t < 20 ? 0x40u : t < 30 ? 0x80u : t < 38 ? 0x44u : t < 46 ? 0x84u
                                        : t < 55 ? 0x54u : t < 60 ? 0x41u : t < 66 ? 0x81u : t < 75 ? 0xA4u
                                        : t < 85 ? 0x50u : 0x40u);
        uint[] keys2 = Keys(b.Ticks, t => (t / 9 % 4) switch { 0 => 0x80u, 1 => 0x20u, 2 => 0x44u, _ => 0x10u });
        var (x1, y1) = Walk(keys1);
        var (x2, y2) = Walk(keys2);
        b.Add("p1_input_replay", Changes, keys1);
        b.Add("p1_pos_x", Player, x1);
        b.Add("p1_pos_y", Player, y1);
        b.Add("p2_pos_x", Player, x2);
        b.Add("p2_pos_y", Player, y2);
        b.Add("p2_input_replay", Changes, keys2);
    }

    // 座標でない列の方式を1つずつ通す。
    private static void AddPlainColumns(Builder b)
    {
        uint state = 0x1234;
        b.Add("rng_state", Rng, t =>
        {
            for (int i = 0; i < t * 3 % 11; i++) state = NextRng(state);
            return state;
        });

        b.Add("const_a", Constant, _ => 0xCAFEBABE);
        b.Add("steps_u32", Changes, t => (uint)(t / 24) * 0x9E3779B9);
        b.Add("steps_var", Changes, t => (uint)(100 + t / 10 * 3));
        uint noise = 0x2545F491;
        b.Add("words", Changes, _ => noise = Next(noise));
        b.Add("delta", Changes, t => (uint)t * 0x12345678);
        b.Add("seq_begin", Changes, t => (uint)(5000 + t * 2 + t % 3));

        // コンボと、コンボと同じtickに決まった量だけ増える得点とゲージ。
        b.Add("p1_current_combo", Changes, t => (uint)(t / 3 + t / 7));
        b.Add("p1_gauge", Changes, t => 0x43000000 + 6554 * b["p1_current_combo"][t]);
        b.Add("p1_score_mirror", Changes, t => 505 * b["p1_current_combo"][Math.Min(t, 100)]);
        // 画面の得点。50tick目からは2tick止まる。
        uint shown = 0, step = 0;
        b.Add("p1_score_raw", Shown, t =>
        {
            uint left = t == 0 ? 0 : b["p1_score_mirror"][t - 1] - shown;
            if (left == 0 || t is 50 or 51) return shown;
            step = Math.Max(step, Math.Max(1, left / 15));
            shown += Math.Min(step, left);
            if (step >= left) step = 0;
            return shown;
        });
        b.Add("os_interrupt_time_lo", Changes, t => (uint)(t / 2 * 10000 + t / 2 * 7 % 13 + (t > 90 ? 1_000_000 : 0)));
    }

    // ------------------------------------------------------------------ 境界の形

    private static Case Short(string label, int ticks)
    {
        var b = new Builder(ticks);
        foreach (var name in (string[])["p1_b0_x", "p1_b0_y", "p1_b0_state", "p1_h0_x", "p1_h0_y", "p1_input_replay",
                                        "p1_pos_x", "p1_pos_y", "rng_state", "plain"])
            b.Add(name, Constant, _ => 0x41200000);
        return b.Done(label);
    }

    private static Case AllConstant()
    {
        var b = new Builder(50);
        b.Add("p1_b0_x", Constant, _ => 0);
        b.Add("p1_b0_y", Constant, _ => 0xFFFFFFFF);
        b.Add("p1_h0_x", Constant, _ => 0x7FC00000);
        b.Add("p1_h0_y", Constant, _ => 0x80000000);
        b.Add("p1_input_replay", Constant, _ => 0x40);
        b.Add("p1_pos_x", Constant, _ => F(1.5f));
        b.Add("rng_state", Constant, _ => 0x12345678);
        return b.Done("全部の列が不変");
    }

    // NaN（2種）・-0・±無限大・0xFFFFFFFF・非正規化数・最大の有限値・0と1.0。
    private static readonly uint[] Specials =
    [
        0x7FC00000, 0x7F800001, 0x80000000, 0x7F800000, 0xFF800000, 0xFFFFFFFF,
        0x00000001, 0x007FFFFF, 0x807FFFFF, 0x7F7FFFFF, 0, 0x3F800000,
    ];

    private static Case SpecialFloats()
    {
        const int ticks = 200;
        var b = new Builder(ticks);
        Func<int, uint> Pick(int step, int phase) => t => Specials[(t * step + phase) / 3 % Specials.Length];
        b.Add("p1_b0_x", Position, Pick(1, 0));
        b.Add("p1_b0_y", Position, Pick(2, 5));
        b.Add("p1_e0_x", Position, t => t % 7 == 0 ? Specials[t % Specials.Length] : F(10f + t));
        b.Add("p1_e0_y", Position, Pick(3, 1));
        b.Add("p1_h0_x", Position, t => t % 2 == 0 ? b["p1_b0_x"][t] : Specials[(t + 3) % Specials.Length]);
        b.Add("p1_h0_y", Position, t => t % 2 == 0 ? b["p1_b0_y"][t] : Specials[(t + 7) % Specials.Length]);
        b.Add("p1_input_replay", Changes, t => (uint)(0x40 << (t % 2)));
        b.Add("p1_pos_x", Player, Pick(1, 2));
        b.Add("p1_pos_y", Player, t => t % 5 == 0 ? Specials[t / 5 % Specials.Length] : F(100f - t));
        return b.Done("NaN・-0・無限大・非正規化数");
    }

    private static Case WideRng()
    {
        var b = new Builder(64);
        b.Add("rng_state", Changes, t => t % 9 == 0 ? 0x10000u : Next(Next((uint)t + 1)));
        return b.Done("16bitを超えるrng_state");
    }

    private static Case Blinking()
    {
        const int ticks = 300;
        var b = new Builder(ticks);
        // 1tickだけ出て消える所と続けて出る所を混ぜる。
        bool Alive(int t, int period) => t % period != 0 && t % (period + 2) != 1;
        b.Add("p1_b0_x", Position, t => Alive(t, 2) ? F(t * 1.25f) : 0);
        b.Add("p1_b0_y", Position, t => Alive(t, 2) ? F(400f - t) : 0);
        b.Add("p1_b1_x", Position, t => Alive(t, 3) ? F(-t * 0.75f) : 0);
        b.Add("p1_b1_y", Position, t => Alive(t, 3) ? F(t % 40) : 0);
        b.Add("ex0_x", Position, t => Alive(t, 7) ? F(64f + t % 7) : 0);
        b.Add("ex0_y", Position, t => Alive(t, 5) ? F(-64f - t % 5) : 0);
        return b.Done("出現と消滅を繰り返す座標");
    }

    // 出た位置の予測は次のtickの動きも使う。次のtickがない場合を試す
    private static Case BornAtTheLastTick()
    {
        var b = new Builder(12);
        for (int k = 0; k < 4; k++)
        {
            float at = 30f + 17f * k;
            b.Add($"p1_b{k}_x", Position, t => t == 11 ? F(at) : 0);
            b.Add($"p1_b{k}_y", Position, t => t == 11 ? F(at * at) : 0);
        }
        return b.Done("最後のtickで出る座標");
    }

    // xに合わせて変わる列とみなす条件（変わった回数がtick数の1/4以下）を満たす最小の長さ
    private static Case SmallestLinked()
    {
        var b = new Builder(4);
        b.Add("p1_b0_x", Position, t => F(t + 1));
        b.Add("p1_b0_state", Linked, t => t < 1 ? 0u : 7u);
        return b.Done("4tickの状態の列");
    }

    private static Case LinkedFromTheStart()
    {
        var b = new Builder(64);
        b.Add("p1_b0_x", Position, t => F(t + 1));
        // 最初のtickから値があり、次のtickで変わる。
        b.Add("p1_b0_state", Linked, t => t == 0 ? 3u : t < 4 ? 4u + (uint)t : 9u);
        // 毎tick変わる列はxに合わせて変わる列としては書かれない。
        b.Add("p1_b0_type", Changes, t => (uint)(1 + t % 2));
        b.Add("p1_b0_flag", Linked, t => t is 62 or 63 ? 0xFFFFFFFFu - (uint)t : 0x80000000u);
        return b.Done("tick 0から変わる状態の列と、毎tick変わる状態の列");
    }

    private static readonly string[] HazardParts = ["x", "y", "pivot_x", "pivot_y", "half_x", "half_y", "radius", "angle"];

    // 危険物のリスト。tickごとのリストを枠の列に並べ替える。1件はHazardPartsの順の8つの値。
    private static void AddHazards(Builder b, string side, int slots, byte method, Func<int, List<uint[]>> list)
    {
        var rows = Enumerable.Range(0, b.Ticks).Select(list).ToArray();
        for (int k = 0; k < slots; k++)
        {
            int slot = k;
            for (int p = 0; p < HazardParts.Length; p++)
            {
                int part = p;
                b.Add($"{side}_h{k}_{HazardParts[p]}", method, t => slot < rows[t].Count ? rows[t][slot][part] : 0);
            }
        }
    }

    private static uint[] Circle(uint x, uint y) => [x, y, x, y, 0, 0, F(4f), 0];

    private static Case HazardWithoutSource()
    {
        var b = new Builder(40);
        AddHazards(b, "p1", 1, Hazard, t => [[F(t + 1f), F(-t), F(t), F(2f), F(3f), F(3f), 0, F(0.5f)]]);
        return b.Done("元の物が無い危険物");
    }

    // 途中に空きがあるリストは危険物としてまとめて書かずに列ごとに書く
    private static Case HazardWithHole()
    {
        var b = new Builder(40);
        AddHazards(b, "p1", 2, 0, t => [t == 20 ? new uint[8] : Circle(F(t + 1f), F(5f - t)), Circle(F(2f * t + 1f), F(t))]);
        var made = b.Done("途中が空いた危険物のリスト");
        return made with { Methods = new Dictionary<string, byte> { ["p1_h0_x"] = Position, ["p1_h1_radius"] = Constant } };
    }

    // 弾bullets個と、tickごとに選んだ弾だけを順に並べた危険物のリスト。
    private static Case ListedHazards(string label, int ticks, int bullets, int slots, Func<int, int, bool> listed)
    {
        var b = new Builder(ticks);
        for (int i = 0; i < bullets; i++)
        {
            float x = 3f * i + 1f, y = 100f + i;
            b.Add($"p1_b{i}_x", Bullet, t => F(x + 0.5f * t));
            b.Add($"p1_b{i}_y", Bullet, t => F(y + t));
            b.Add($"p1_b{i}_kind", Bullet, _ => 2);
            b.Add($"p1_b{i}_state", Bullet, _ => 1);
        }
        AddHazards(b, "p1", slots, Hazard, t => [.. Enumerable.Range(0, bullets).Where(i => listed(t, i)).Take(slots)
                                                      .Select(i => Circle(b[$"p1_b{i}_x"][t], b[$"p1_b{i}_y"][t]))]);
        return b.Done(label);
    }

    private static Case HazardSwapsTheWholeList() =>
        ListedHazards("危険物のリストが毎tick全部入れ替わる", 24, 16, 8, (t, i) => i / 8 == t % 2);

    private static Case HazardSkipsManyItems() =>
        ListedHazards("危険物を63個・64個・66個飛ばす", 12, 70, 70, (t, i) => (t % 6) switch
        {
            1 => i >= 63,
            3 => i >= 64,
            5 => i >= 66,
            _ => true,
        });

    private static Case InputAfterPlayer()
    {
        const int ticks = 200;
        var keys1 = Keys(ticks, t => (t / 13 % 3) switch { 0 => 0x40u, 1 => 0x80u, _ => 0x14u });
        var keys2 = Keys(ticks, t => (t / 7 % 3) switch { 0 => 0x20u, 1 => 0x84u, _ => 0u });
        var (x1, y1) = Walk(keys1);
        var (x2, y2) = Walk(keys2);
        var b = new Builder(ticks);
        b.Add("p1_pos_x", Player, x1);
        b.Add("p1_pos_y", Player, y1);
        b.Add("p2_pos_x", Player, x2);
        b.Add("p2_pos_y", Player, y2);
        b.Add("p2_input_replay", Changes, keys2);
        b.Add("p1_input_replay", Changes, keys1);
        return b.Done("入力の列が自機の座標の後ろ");
    }

    private static Case ConstantInput()
    {
        var b = new Builder(60);
        b.Add("p1_input_replay", Constant, _ => 0x80);
        b.Add("p1_pos_x", Player, t => F(Math.Min(t * 4, 100)));
        b.Add("p1_pos_y", Player, t => F(100 + t % 4));
        return b.Done("入力が不変の自機");
    }

    // 名前の種類と値の動き方を乱数で組み合わせる。乱数の種が同じなら同じ列になる。
    private static Case Mixed(uint seed)
    {
        uint s = seed * 0x9E3779B9;
        uint Draw(uint n) => (s = Next(s)) % n;
        int ticks = 2 + (int)Draw(150);
        string[] names =
        [
            "p1_b0_x", "p1_b0_y", "p1_b0_state", "p1_b0_type", "p1_b0_half_x",
            "p1_b1_x", "p1_b1_y", "p1_b1_state", "p1_b1_type", "p1_b1_half_x",
            "p1_e0_x", "p1_e0_y", "p1_e0_state", "ex0_x", "ex0_y", "p2_blast0_x", "p2_blast0_y",
            "p1_h0_x", "p1_h0_y", "p1_h1_x", "p1_h1_y", "p1_h2_x", "p1_h2_y", "p2_h1_x", "p2_h1_y",
            "p1_input_replay", "p1_pos_x", "p1_pos_y", "p1_score_raw", "p1_score_mirror", "os_interrupt_time_lo", "rng_state", "a", "b", "c", "d", "p1_half_x", "p1_half_y",
        ];
        var b = new Builder(ticks);
        foreach (var name in names)
        {
            // 状態の列は変わる回数を少なくし、値の種類も絞る。
            bool attribute = name.EndsWith("_state", StringComparison.Ordinal)
                             || name.EndsWith("_type", StringComparison.Ordinal)
                             || name.StartsWith("p1_b", StringComparison.Ordinal)
                             && name.EndsWith("half_x", StringComparison.Ordinal);
            uint kind = attribute ? 8 : Draw(8), start = Draw(1000), step = Draw(9);
            uint v = start;
            float f = start * 0.37f - 180f;
            b.Add(name, 0, t => kind switch
            {
                0 => start,
                1 => t % (step + 2) == 0 ? v += step : v,
                2 => v += step,
                3 => Draw(uint.MaxValue),
                4 => Draw(5) == 0 ? 0 : F(f += step * 0.3f),
                5 => F(f + step * 0.01f * t * t),
                6 => Draw(3) == 0 ? F(f += 100f) : F(f),
                7 => Draw(0x10000),
                _ => Draw(9) == 0 ? v = Draw(4) : v,
            });
        }
        // 危険物の3組は、それぞれ2分の1の確率で弾や敵と同じ座標にする。
        foreach (var (from, to) in ((string, string)[])[("p1_b0", "p1_h0"), ("p1_b1", "p1_h1"), ("p1_e0", "p1_h2")])
        {
            if (Draw(2) != 0) continue;
            b[from + "_x"].CopyTo(b[to + "_x"], 0);
            b[from + "_y"].CopyTo(b[to + "_y"], 0);
        }
        // 方式は乱数で変わるので期待する方式を決めず、往復だけを検査する
        var made = b.Done($"混ぜた列（種{seed}）");
        return made with { Methods = new Dictionary<string, byte>() };
    }

    // ------------------------------------------------------------------ 枠がそろった被弾窓

    /// <summary>敵・弾・レーザー・Ex・自機ショット・危険物・爆風の枠がそろった被弾窓。60tick目から4tickの間はすべてが止まる。</summary>
    public static Case Window()
    {
        const int ticks = 160;
        var b = new Builder(ticks);
        // 止まっているtickを除いて数えた時刻。
        static int Now(int t) => t < 60 ? t : t < 64 ? 59 : t - 4;
        static float At(float from, float speed, int age) { for (int i = 0; i < age; i++) from += speed; return from; }
        void Slot(string slot, byte method, int born, int gone, params (string Part, Func<int, uint> Value)[] parts)
        {
            foreach (var (part, value) in parts)
                b.Add($"{slot}_{part}", method, t => Now(t) >= born && Now(t) < gone && (t < 60 || t > 63 || born < 60) ? value(Now(t) - born) : 0);
        }

        uint state = 0x1234;
        b.Add("rng_state", Rng, t => { for (int i = 0; i < t * 3 % 5; i++) state = NextRng(state); return state; });

        // 敵。1体目と2体目は撃破されて爆風になる。
        (string Side, int No, int Born, int Gone, float X, float Y, float Vx, float Vy)[] enemies =
        [
            ("p1", 0, 3, 90, -60f, 20f, 0.75f, 1.25f), ("p1", 1, 5, 100, 40f, 30f, -0.5f, 1f),
            ("p1", 2, 70, 150, 10f, 40f, 0f, 1.5f), ("p2", 0, 8, 120, 400f, 50f, 1f, 0.5f),
        ];
        foreach (var e in enemies)
            Slot($"{e.Side}_e{e.No}", Enemy, e.Born, e.Gone, ("x", a => F(At(e.X, e.Vx, a))), ("y", a => F(At(e.Y, e.Vy, a))));
        foreach (var e in enemies)
            Slot($"{e.Side}_e{e.No}", Linked, e.Born, e.Gone, ("kind", a => 0x00020010u + (a < 30 ? 0u : 0x100u)));

        // 8方向に広がる弾を3回出す。2回目は出現演出があり、3回目はだんだん速くなる。
        const float d = 0.70710677f;
        (float X, float Y)[] ways = [(1, 0), (d, d), (0, 1), (-d, d), (-1, 0), (-d, -d), (0, -1), (d, -d)];
        for (int k = 0; k < 24; k++)
        {
            int round = k / 8, born = 20 + 30 * round, slot = k;
            var (wx, wy) = ways[k % 8];
            float speed = 1.5f + 0.5f * round;
            float Go(float from, float way, int age)
            {
                float v = speed * way;
                for (int i = 1; i <= age; i++) from += round == 1 && i < 9 ? v * 0.5f : round == 2 ? v * (1f + 0.02f * i) : v;
                return from;
            }
            float cx = At(-60f, 0.75f, born - 3), cy = At(20f, 1.25f, born - 3);
            Slot($"p1_b{slot}", Bullet, born, born + 60,
                 ("x", a => F(Go(cx, wx, a))), ("y", a => F(Go(cy, wy, a))), ("kind", _ => 2u | (uint)round << 16),
                 ("state", a => (round == 1 && a < 9 ? 2u : 1u) | 4u << 3 | 1u << 8));
        }

        // レーザー。伸びてから太くなり、細くなって消える。
        Slot("p1_l0", 0, 30, 110,
             ("x", _ => F(-20f)), ("y", _ => F(60f)), ("kind", _ => 1), ("angle", a => F(1.25f + 0.01f * a)), ("tail", _ => F(0f)),
             ("head", a => F(Math.Min(300f, 6f * a))), ("width", a => F(a < 20 ? 2f : a < 60 ? 12f : 12f - 0.5f * (a - 60))),
             ("phase", a => a < 20 ? 0u : a < 60 ? 1u : 2u), ("gate0", _ => 5), ("gate2", _ => 9));
        Slot("p1_l0", Timer, 30, 110, ("timer", a => (uint)a + 1));

        // 乱数で決まる曲線を飛ぶExと、まっすぐ動くEx。
        var (landX, landY) = Flight.Target(0x1111, 0);
        var flight = new Flight(0x1111, -30f, 90f, 480f + landX, 16f + landY, landX, landY, 0);
        for (int axis = 0; axis < 2; axis++)
        {
            bool isY = axis == 1;
            Slot("ex0", ExPosition, 12, 130, (isY ? "y" : "x", a => a <= Flight.Ticks ? F(flight.Axis(a, isY)) : F(isY ? landY : landX)));
            Slot("ex1", ExPosition, 25, 140, (isY ? "y" : "x", a => F(isY ? 50f + 2f * a : -90f + 1.5f * a)));
        }
        Slot("ex0", 0, 12, 130, ("kind", _ => 3), ("side", a => a <= Flight.Ticks ? 0u : 1u));
        Slot("ex1", 0, 25, 140, ("kind", _ => 4), ("side", _ => 1));
        Slot("ex0", Timer, 12, 130, ("timer", a => (uint)a + 1));
        Slot("ex1", Timer, 25, 140, ("timer", a => (uint)a + 1));

        // 5tickごとに2発ずつ出る自機ショット。敵に当たると遅くなって消える。
        for (int k = 0; k < 8; k++)
        {
            float x = (k & 1) == 0 ? -8f : 8f;
            Slot($"p1_s{k}", Shot, 10 + k / 2 * 5, 40 + k / 2 * 5,
                 ("x", _ => F(x)), ("y", a => F(a < 20 ? 400f - 12f * a : 172f - 1.5f * (a - 19))), ("kind", _ => 7), ("state", a => a < 20 ? 1u : 2u),
                 ("w", a => a < 20 ? F(12f) : F(16f)), ("h", _ => F(24f)));
        }

        // 敵を追いかけるショット。40tickまっすぐ上がってから追いかけ始める。
        var homing = Homing(0.17453294f, 65, age => (b["p1_e2_x"][84 + age], b["p1_e2_y"][84 + age]));
        Slot("p1_s8", Shot, 80, 145,
             ("x", a => F(homing[a].X)), ("y", a => F(homing[a].Y)), ("kind", _ => 9), ("state", _ => 1), ("w", _ => F(10f)), ("h", _ => F(10f)));

        // 危険物のリスト。自機の近くにある物だけが敵 → 弾の順に載る。
        List<uint[]> Near(int t)
        {
            var list = new List<uint[]>();
            void Put(string slot, bool box)
            {
                uint x = b[slot + "_x"][t], y = b[slot + "_y"][t];
                if ((x | y) == 0 || Math.Abs(BitConverter.UInt32BitsToSingle(x)) > 90f) return;
                list.Add(box ? [x, y, x, y, F(8f), F(8f), 0, 0] : Circle(x, y));
            }
            for (int e = 0; e < 3; e++) Put($"p1_e{e}", true);
            for (int k = 0; k < 24; k++) Put($"p1_b{k}", false);
            return t == 100 ? [] : list;
        }
        AddHazards(b, "p1", 18, Hazard, t => [.. Near(t).Take(18)]);

        // 爆風。敵が消えたtickに、その敵が次に進むはずだった位置で起きる。
        foreach (var (part, p) in new[] { "x", "y", "kind", "word" }.Select((n, i) => (n, i)))
            b.Add("blast0_" + part, Blast, t =>
            {
                var dead = Array.FindIndex(enemies, e => e.Side == "p1" && e.No < 2 && Now(t) == e.Gone);
                if (dead < 0) return 0;
                var e = enemies[dead];
                return p switch
                {
                    0 => F(At(e.X, e.Vx, e.Gone - e.Born)),
                    1 => F(At(e.Y, e.Vy, e.Gone - e.Born)),
                    2 => 0x0111,
                    _ => 5u | (uint)(e.No + 1) << 8 | 2u << 16,
                };
            });
        var made = b.Done("枠がそろった被弾窓");
        // 種類や向きなどの列は値の変わり方で方式が決まるので期待する方式を決めない
        return made with { Methods = made.Methods.Where(m => m.Value != 0).ToDictionary() };
    }

    // 霊夢のC1の位置。leanは真上からの傾き（ラジアン）。targetがnullなら追いかける相手がいない
    private static (float X, float Y)[] Homing(float lean, int count, Func<int, (uint X, uint Y)>? target)
    {
        var path = new (float X, float Y)[count];
        var (sin, cos) = Trig.SinCos(lean - Trig.HalfPi);
        var (vx, vy, fast) = ((float)(cos * 0.5), (float)(sin * 0.5), 0.5f);
        path[0] = (0f, 400f);
        for (int i = 1; i < count; i++)
        {
            var (x, y) = path[i - 1];
            if (i > 40) (vx, vy, fast) = ShotCoder.Home(vx, vy, fast, x, y, target is null ? null : target(i) is var (tx, ty) ? (Float(tx), Float(ty)) : null);
            path[i] = ((float)((double)x + vx), (float)((double)y + vy));
        }
        return path;
        static float Float(uint v) => BitConverter.UInt32BitsToSingle(v);
    }

    /// <summary>敵が1体もいない被弾窓。おくりものの弾、上限の128件に達する危険物、追いかける相手がいない霊夢のC1の処理を通す。</summary>
    public static Case Rules()
    {
        const int ticks = 90, crowd = 130;
        var b = new Builder(ticks);
        for (int k = 0; k < crowd; k++)
        {
            float x = -48f + k % 13 * 8, y = 300f + k / 13 * 9, vx = 0.125f * (k % 5) - 0.3125f, vy = 0.0625f * (k % 3 - 1);
            b.Add($"p1_b{k}_x", Bullet, t => F(x + vx * t));
            b.Add($"p1_b{k}_y", Bullet, t => F(y + vy * t));
            b.Add($"p1_b{k}_kind", Bullet, _ => 2u | 6u << 16);
            b.Add($"p1_b{k}_state", Bullet, _ => 1u | 9u << 3);
        }
        AddHazards(b, "p1", 128, Hazard, t => [.. Enumerable.Range(0, 128).Select(k => new[] { b[$"p1_b{k}_x"][t], b[$"p1_b{k}_y"][t], 0u, 0u, F(2f), F(2f), 0u, 0u })]);

        // 2発ずつ落ちてくるおくりものの弾。ピンク・青・小弾の3種類がある。2Pのサイドでは遅くなる。
        for (int k = 0; k < 20; k++)
        {
            bool slow = k >= 10, small = k % 5 == 4;
            int born = 6 + k % 10 / 2 * 9, land = 4000 + 700 * (k % 10 / 2) + 6 * (k % 2), sent = 100 + 14 * k;
            bool pink = Gift.IsPink(land);
            var (cx, cy) = Gift.Target(sent);
            float angle = small ? Gift.SmallAngle(land) : pink ? Gift.PinkAngle(land) : Trig.Wrap(Trig.Atan2(400.0 - cy, 10.0 - cx) + Gift.AimNoise(land));
            var m = new Motion { Spawn = 2, SpawnTicks = 15 };
            m.Aim(angle, Gift.SpeedOf(land, (float)((double)(float)(10 * (double)0.11f) + 1.3f), small, slow));
            var columns = Enumerable.Range(0, 4).Select(_ => new uint[ticks]).ToArray();
            uint px = BulletCoder.From(cx, m.Vx, 2, true), py = BulletCoder.From(cy, m.Vy, 2, true);
            for (int t = born; t < ticks; t++)
            {
                if (t > born) { m.Step(null); (px, py) = (Motion.Moved(px, m.Ax, m.Bx), Motion.Moved(py, m.Ay, m.By)); }
                (columns[0][t], columns[1][t], columns[2][t], columns[3][t]) = (px, py, (small ? 3u : 0u) | (pink ? 3u : 5u) << 16, (m.Spawn == 0 ? 1u : 3u) | 3u << 3);
            }
            string slot = slow ? $"p2_b{k - 10}" : $"p1_b{crowd + k}";
            foreach (var (part, i) in new[] { "x", "y", "kind", "state" }.Select((n, i) => (n, i))) b.Add($"{slot}_{part}", Bullet, columns[i]);
        }

        for (int k = 0; k < 2; k++)
        {
            var path = Homing(k == 0 ? -0.17453294f : 0.34906587f, 70, null);
            foreach (var (part, value) in new (string, Func<int, uint>)[] { ("x", a => F(path[a].X)), ("y", a => F(path[a].Y)), ("kind", _ => 9), ("state", _ => 1), ("w", _ => F(10f)), ("h", _ => F(10f)) })
                b.Add($"p1_s{k}_{part}", Shot, t => t >= 5 && t < 75 ? value(t - 5) : 0);
        }

        b.Add("ex0_x", ExPosition, t => F(-90f + 1.5f * t));
        b.Add("ex0_y", ExPosition, t => F(50f + 2f * t));
        b.Add("ex0_kind", Constant, _ => 4);
        b.Add("ex0_side", Constant, _ => 1);
        b.Add("ex0_timer", Timer, t => (uint)t + 1);
        return b.Done("敵が居ない被弾窓");
    }

    // Window()の一部を切り出して値を壊した列。予測がすべて外れても元の値に戻ることを検査する
    private static Case Damaged(uint seed)
    {
        uint s = seed * 0x9E3779B9;
        uint Draw(uint n) => (s = Next(s)) % n;
        var from = Window();
        int ticks = 2 + (int)Draw(120), start = (int)Draw((uint)(from.Ticks - ticks));
        uint way = Draw(4);
        var columns = from.Columns.Select(c => c[start..(start + ticks)]).ToArray();
        foreach (var c in columns)
        {
            uint Wild() => Draw(3) == 0 ? Next(s) : Specials[Draw((uint)Specials.Length)];
            if (way == 0) { for (int t = 0; t < ticks; t++) if (Draw(100) == 0) c[t] = Wild(); }
            else if (way == 1) { if (Draw(8) == 0) for (int t = 0; t < ticks; t++) c[t] = Wild(); }
            else if (way == 2) { if (Draw(5) == 0) Array.Reverse(c); }
            else if (Draw(5) == 0) columns[Draw((uint)columns.Length)].CopyTo(c, 0);
        }
        return new($"壊した被弾窓（種{seed}）", from.Names, columns, ticks, new Dictionary<string, byte>());
    }

    private static uint[] Keys(int ticks, Func<int, uint> value)
    {
        var keys = new uint[ticks];
        for (int t = 0; t < ticks; t++) keys[t] = value(t);
        return keys;
    }

    // 十字キーで動き、低速で遅くなり、狭い枠の壁で止まる。
    private static (uint[] X, uint[] Y) Walk(uint[] keys)
    {
        var x = new uint[keys.Length];
        var y = new uint[keys.Length];
        float px = 0f, py = 100f;
        for (int t = 0; t < keys.Length; t++)
        {
            float speed = (keys[t] & 0x04) != 0 ? 1.6f : 4.1f;
            if ((keys[t] & 0x40) != 0) px = Math.Max(px - speed, -50f);
            if ((keys[t] & 0x80) != 0) px = Math.Min(px + speed, 50f);
            if ((keys[t] & 0x10) != 0) py = Math.Max(py - speed, 80f);
            if ((keys[t] & 0x20) != 0) py = Math.Min(py + speed, 130f);
            x[t] = F(px);
            y[t] = F(py);
        }
        return (x, y);
    }

    private static uint F(float value) => BitConverter.SingleToUInt32Bits(value);

    // xorshift32。
    private static uint Next(uint s)
    {
        s ^= s << 13;
        s ^= s >> 17;
        s ^= s << 5;
        return s;
    }

    // ゲームの乱数の次の状態（0x0042AE20）。
    private static uint NextRng(uint state)
    {
        uint v = ((state ^ 0x9630) - 0x6553) & 0xFFFF;
        return (v << 2 | v >> 14) & 0xFFFF;
    }
}
