using Method = TH09.Layer0.ColumnCodec.Method;

namespace TH09.Layer0;

/// <summary>被弾窓の枠の列を物の種類ごとにまとめて読み書きする（敵・自機ショット・弾・危険物・爆風）。</summary>
/// <remarks>
/// <see cref="Before"/>（敵と自機ショット）→ ほかの列 → <see cref="After"/>（弾・危険物・爆風）の順に呼ぶ。
/// 後の種類は前の種類の値から予測する。書き込みと読み取りで順番が違うと元の値に戻せない。
/// </remarks>
/// <param name="methods">列ごとの方式。枠をまとめて読み書きするかどうかはこの値で決まる。</param>
internal sealed class WindowCoder(SlotLayout layout, uint[][] columns, int ticks, Method[] methods, bool writing)
{
    // 敵の揺れから求めた乱数表の位置（tickごと）。弾の予測にも使う。分からないtickはint.MinValue
    private readonly int[] _trail = BulletCoder.Unknown(ticks);
    // [サイド][種類]。種類は0 = 敵、1 = 弾。消えた物がそのまま進んでいた場合の位置。危険物と爆風の予測に使う
    private readonly List<(int Tick, int Slot, uint X, uint Y)>[][] _ghosts = [[[], []], [[], []]];
    private bool[] _moving = [];

    private SlotLayout.Slot[] Used(SlotLayout.Slot[] slots, Method method) => [.. slots.Where(s => methods[s.Columns[SlotLayout.X]] == method)];

    /// <summary>敵と自機ショットを読み書きする。</summary>
    public void Before<T>(ref T c, SlotEvents events) where T : IBlobCoder, allows ref struct
    {
        var enemies = new List<BulletSide>();
        var numbers = new List<int[]>();
        var all = new List<uint[]>(columns);
        for (int side = 0; side < 2; side++)
        {
            var used = Used(layout.Enemies[side], Method.Enemy);
            if (used.Length == 0) continue;
            // BulletCoderには種類と状態の列も要る。敵の値は弾と意味が違うので代わりの列を渡す。種類は全部0で状態は敵がいるtickだけ1
            int[] kinds = new int[used.Length], states = new int[used.Length];
            for (int i = 0; i < used.Length; i++)
            {
                var there = new uint[ticks];
                var (x, y) = (columns[used[i].Columns[SlotLayout.X]], columns[used[i].Columns[SlotLayout.Y]]);
                if (writing) for (int t = 0; t < ticks; t++) there[t] = (x[t] | y[t]) != 0 ? 1u : 0;
                (kinds[i], states[i]) = (all.Count, all.Count + 1);
                all.Add(new uint[ticks]);
                all.Add(there);
            }
            enemies.Add(new BulletSide(side, Part(used, SlotLayout.X), Part(used, SlotLayout.Y), kinds, states) { Events = [.. used.Select(_ => new byte[ticks])] });
            numbers.Add([.. used.Select(s => s.Number)]);
        }
        if (enemies.Count > 0)
            new BulletCoder([.. all], ticks, Nowhere, [], _trail).Run(ref c, enemies, writing ? new BulletPlanner(ticks) : null);
        foreach (var (side, number) in enemies.Zip(numbers))
        {
            for (int s = 0; s < side.X.Length; s++) events.Adopt(side.X[s], side.Events![s]);
            Remember(side, number, 0);
        }

        _moving = TimerCoder.Moving(enemies, ticks);
        Timers = new TimerCoder(_moving);
        for (int side = 0; side < 2; side++)
            if (Used(layout.Shots[side], Method.Shot) is { Length: > 0 } shots)
                new ShotCoder(columns, ticks, _moving, [.. layout.EnemyAt[side].Select(e => e.X >= 0 && methods[e.X] == Method.Enemy ? e : (-1, -1))])
                    .Run(ref c, [.. shots.Select(s => s.Columns)], writing);
    }

    /// <summary>レーザーとExの経過tick数を読み書きするもの。</summary>
    /// <remarks>ゲームが止まっていたtickを敵の動きから調べて作るので<see cref="Before"/>の後に使う。</remarks>
    public TimerCoder Timers { get; private set; } = new([]);

    /// <summary>弾・危険物・爆風を読み書きする。ほかの列がすべてそろってから呼ぶ。</summary>
    public void After<T>(ref T c) where T : IBlobCoder, allows ref struct
    {
        var bullets = new List<BulletSide>();
        var numbers = new List<int[]>();
        for (int side = 0; side < 2; side++)
        {
            var used = Used(layout.Bullets[side], Method.Bullet);
            if (used.Length == 0) continue;
            bullets.Add(new BulletSide(side, Part(used, SlotLayout.X), Part(used, SlotLayout.Y), Part(used, SlotLayout.Kind), Part(used, SlotLayout.State)));
            numbers.Add([.. used.Select(s => s.Number)]);
        }
        if (bullets.Count > 0)
            new BulletCoder(columns, ticks, layout.EnemyAt, layout.ExAt, _trail).Run(ref c, bullets, writing ? new BulletPlanner(ticks) : null);
        foreach (var (side, number) in bullets.Zip(numbers)) Remember(side, number, 1);

        for (int side = 0; side < 2; side++)
            if (Used(layout.Hazards[side], Method.Hazard) is { Length: > 0 } hazards)
                new HazardCoder(columns, ticks).Run(ref c, new HazardSide([.. hazards.Select(s => s.Columns)], layout.Things[side], _ghosts[side]), writing);
        if (Used(layout.Blasts, Method.Blast) is { Length: > 0 } blasts)
            new BlastCoder(columns, ticks, [.. blasts.Select(s => s.Columns)], layout.Things, [_ghosts[0][0], _ghosts[1][0]]).Run(ref c, writing);
    }

    // 敵を読み書きする時点では予測に使えるほかの物の位置がまだない。-1 = その番号の枠がない
    private static readonly (int, int)[][] Nowhere = [[.. Enumerable.Repeat((-1, -1), 256)], [.. Enumerable.Repeat((-1, -1), 256)]];

    private static int[] Part(SlotLayout.Slot[] slots, int part) => [.. slots.Select(s => s.Columns[part])];

    private void Remember(BulletSide side, int[] numbers, int kind) =>
        _ghosts[side.Number][kind].AddRange(side.Ghosts.Select(g => (g.Tick, numbers[g.Slot], g.X, g.Y)));

    // ------------------------------------------------------------------ 書き込みのときに枠ごとの方式を決める

    /// <summary>まとめて書ける枠の列の方式を書き換える。書き込みのときだけ使う。</summary>
    /// <param name="methods">列ごとに選んだ方式。この配列を書き換える。</param>
    public static void Choose(SlotLayout layout, uint[][] columns, int ticks, Method[] methods)
    {
        void All(SlotLayout.Slot s, Method m) { foreach (int i in s.Columns) methods[i] = m; }

        for (int side = 0; side < 2; side++)
        {
            foreach (var s in layout.Bullets[side]) if (methods[s.Columns[SlotLayout.X]] == Method.Position) All(s, Method.Bullet);
            foreach (var s in layout.Enemies[side])
                if (methods[s.Columns[SlotLayout.X]] == Method.Position && methods[s.Columns[SlotLayout.Y]] == Method.Position)
                    methods[s.Columns[SlotLayout.X]] = methods[s.Columns[SlotLayout.Y]] = Method.Enemy;
            foreach (var s in layout.Shots[side]) if (s.Columns.Any(i => methods[i] != Method.Constant)) All(s, Method.Shot);
            List(layout.Hazards[side], Method.Hazard);
        }
        List(layout.Blasts, Method.Blast);
        foreach (var s in layout.Exes)
            if (methods[s.Columns[SlotLayout.X]] == Method.Position && methods[s.Columns[SlotLayout.Y]] == Method.Position)
                methods[s.Columns[SlotLayout.X]] = methods[s.Columns[SlotLayout.Y]] = Method.ExPosition;

        // 危険物と爆風は先頭から詰めて並ぶ前提で書く。途中に空きがあるtickが1つでもあれば列ごとの方式のままにする
        void List(SlotLayout.Slot[] slots, Method method)
        {
            int used = slots.Length;
            while (used > 0 && slots[used - 1].Columns.All(i => methods[i] == Method.Constant && (ticks == 0 || columns[i][0] == 0))) used--;
            if (used == 0) return;
            for (int t = 0; t < ticks; t++)
            {
                bool ended = false;
                for (int s = 0; s < used; s++)
                {
                    var of = slots[s].Columns;
                    // 爆風はワード（4本目の列）が0なら空き。危険物は全部の列が0なら空き
                    bool there = method == Method.Blast ? columns[of[3]][t] != 0 : IsAny(of, t);
                    if (ended ? IsAny(of, t) : !there && IsAny(of, t)) return;
                    ended |= !there;
                }
            }
            for (int s = 0; s < used; s++) All(slots[s], method);
        }

        bool IsAny(int[] of, int t)
        {
            foreach (int i in of) if (columns[i][t] != 0) return true;
            return false;
        }
    }
}
