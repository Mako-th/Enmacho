using System.Runtime.CompilerServices;

namespace TH09.Analysis;

/// <summary>座標リングの枠の記録を同じ1つの弾や敵が使っていた区間に分ける。</summary>
/// <remarks>
/// 枠の番号が同じでも同じ弾とは限らない。ゲームは弾を出すとき（<c>0x00412960</c>）に空いた枠を順に探し、最後まで行くと先頭に戻る。消えた弾の枠はすぐ別の弾が使うので番号だけでつなぐと別の弾の軌跡が1本に見える。
/// 区間の先頭のtickは弾が生まれたtickとして使う（<see cref="BulletOrigin.AtBirth(Window, int, int)"/>）。
/// どちらか迷う場合は分ける。つなぎすぎると弾が通っていない所に線を引くが分けすぎても線が途切れるだけで済む。
/// 同じ弾源の同じ種類の弾が消えた弾のすぐ近くに同じ枠で出ると見分けられない（起きていないことは確認していない）。
/// </remarks>
public static class SlotSegments
{
    /// <summary>使用中の枠が1tickでこれ以上動いたら別のものが入ったとみなす距離（ドット）。</summary>
    /// <remarks>弾の速さは最大で9ドット/tick。1tickに動いた距離の分布は10〜20の間が谷になっているのでその下の端にした。</remarks>
    public const double ReuseJump = AnalysisTables.ReuseJump;

    /// <summary>その枠の区間の並び。先頭と末尾のtickはどちらも区間に含む。</summary>
    /// <remarks>
    /// 被弾窓ごとに1度だけ計算して覚える。盤面は1tickずつ描き、弾の枠は数百あるので毎回計算すると重いため。
    /// 画面が捨てた被弾窓がメモリに残らないよう<see cref="ConditionalWeakTable{TKey,TValue}"/>で覚える。
    /// </remarks>
    public static IReadOnlyList<(int Start, int End)> Of(Window w, int slot)
    {
        var cache = CacheOf(w);
        lock (cache)
        {
            if (cache.Segments.TryGetValue(slot, out var got)) return got;
            var made = Compute(slot, w.TickCount,
                               Column(w, CoordRing.ColState(slot)),
                               Column(w, CoordRing.ColKind(slot)),
                               Column(w, CoordRing.ColX(slot)),
                               Column(w, CoordRing.ColY(slot)),
                               IsBullet(w, slot), SideOf(w, slot));
            cache.Segments[slot] = made;
            return made;
        }
    }

    /// <summary>tick <paramref name="i"/>にその枠を使っていた区間。空いていれば<c>null</c>。</summary>
    /// <remarks>画面では当たった弾などと同じ番号の枠に別のものが入っていないかを見分けるのにも使う。</remarks>
    public static (int Start, int End)? At(Window w, int slot, int i)
    {
        foreach (var seg in Of(w, slot))
            if (seg.Start <= i && i <= seg.End) return seg;
        return null;
    }

    /// <summary>列から区間を求める。</summary>
    /// <remarks><paramref name="state"/>がなければ区間は0本。<paramref name="side"/>が<c>null</c>の枠（Exと自機ショット）では座標の跳びを見ない。</remarks>
    public static IReadOnlyList<(int Start, int End)> Compute(
        int slot, int tickCount, uint[]? state, uint[]? kind, uint[]? xs, uint[]? ys,
        bool isBullet, int? side)
    {
        var outList = new List<(int Start, int End)>();
        if (state is null || state.Length == 0) return outList;
        int end = Math.Min(tickCount, state.Length);
        int cur = -1;
        bool prev = false;
        for (int i = 0; i < end; i++)
        {
            // 使用中かはstateで判定する。空いた枠では座標もkindも0に戻るが、kindは使用中の妖精でも0になりうるので判定に使えない
            if (!CoordRing.SlotIsAlive(slot, state[i]))
            {
                if (cur >= 0) outList.Add((cur, i - 1));
                cur = -1;
                prev = false;
                continue;
            }
            if (prev && Reused(i, state, kind, xs, ys, isBullet, side))
            {
                outList.Add((cur, i - 1));
                cur = i;
            }
            else if (cur < 0) cur = i;
            prev = true;
        }
        if (cur >= 0) outList.Add((cur, end - 1));
        return outList;
    }

    /// <summary>tick <paramref name="i"/>で枠に別のものが入ったか。1つ前のtickも使用中の場合だけ呼ぶ。</summary>
    /// <remarks>
    /// 次のどれかに当てはまれば別のものとみなす。
    /// 1. 弾の<c>state</c>が5（消滅演出）からほかの値に変わった
    /// 2. 弾源IDが変わった。0は記録がないという意味なのでどちらかが0なら見ない
    /// 3. <c>kind</c>が変わった
    /// 4. 座標が<see cref="ReuseJump"/>以上動いた
    /// 条件1はゲームのコードで確認した。<c>state</c>が5のときの処理（<c>0x00414C64</c>、ジャンプ表は<c>0x00414F84</c>）は演出を進め、終わったら枠を空ける。5から直接<c>state</c>の1〜4に戻ることはない。
    /// 条件2〜4は実測で決めた。
    /// </remarks>
    private static bool Reused(int i, uint[] st, uint[]? kd, uint[]? xs, uint[]? ys,
                               bool isBullet, int? side)
    {
        uint a = st[i - 1], b = st[i];
        if (isBullet)
        {
            const uint m = AnalysisTables.CoordStateAliveMask;
            if ((a & m) == AnalysisTables.CoordBulletStateVanish
                && (b & m) != AnalysisTables.CoordBulletStateVanish) return true;
            uint p = BulletOrigin.SiteId(a), q = BulletOrigin.SiteId(b);
            if (p != 0 && q != 0 && p != q) return true;
        }
        if (kd is not null && i < kd.Length && kd[i - 1] != kd[i]) return true;
        if (side is not null && xs is not null && ys is not null
            && i < xs.Length && i < ys.Length)
        {
            double dx = CoordRing.UnpackF32(xs[i]) - CoordRing.UnpackF32(xs[i - 1]);
            double dy = CoordRing.UnpackF32(ys[i]) - CoordRing.UnpackF32(ys[i - 1]);
            // 座標がNaNなら比較の結果はfalseになり、跳びとはみなさない
            if (Math.Sqrt(dx * dx + dy * dy) >= ReuseJump) return true;
        }
        return false;
    }

    /// <summary>その枠のサイド（1 / 2）。Exと自機ショットの枠は<c>null</c>。</summary>
    /// <remarks>自機ショットにもサイドはあるが<c>null</c>を返す。サイドを返すと座標の跳びを見るようになり、動きの速いショットの区間が1tickずつに分かれるため。</remarks>
    public static int? SideOf(Window w, int slot)
    {
        var cache = CacheOf(w);
        lock (cache) { return Buckets(w, cache).Side.TryGetValue(slot, out var sd) ? sd : null; }
    }

    /// <summary>この被弾窓に記録されている弾の枠か。</summary>
    /// <remarks><c>CoordRing.IsBulletSlot()</c>は今の枠の表で判定する。枠の少ない古い被弾窓では記録されていない枠も弾と答えてしまう。</remarks>
    public static bool IsBullet(Window w, int slot)
    {
        var cache = CacheOf(w);
        lock (cache) { return Buckets(w, cache).Bullets.Contains(slot); }
    }

    private static uint[]? Column(Window w, string name) => w.Cols.Has(name) ? w.Cols[name] : null;

    private sealed class Cache
    {
        public readonly Dictionary<int, IReadOnlyList<(int Start, int End)>> Segments = new();
        public Dictionary<int, int>? Side;
        public HashSet<int>? Bullets;
    }

    private static readonly ConditionalWeakTable<Window, Cache> Caches = new();

    private static Cache CacheOf(Window w) => Caches.GetValue(w, static _ => new Cache());

    private static (Dictionary<int, int> Side, HashSet<int> Bullets) Buckets(Window w, Cache cache)
    {
        if (cache.Side is null || cache.Bullets is null)
        {
            var side = new Dictionary<int, int>();
            var bullets = new HashSet<int>();
            for (int sd = 1; sd <= 2; sd++)
                foreach (var (kind, slots) in w.SlotsOf(sd))
                    foreach (var slot in slots)
                    {
                        side[slot] = sd;
                        if (kind == "bullet") bullets.Add(slot);
                    }
            cache.Side = side;
            cache.Bullets = bullets;
        }
        return (cache.Side, cache.Bullets);
    }

    /// <summary>区間の分け方の自己検査。合成したデータだけを使う。</summary>
    /// <remarks><c>Body</c>は合格なら<c>null</c>、不合格なら理由の文を返す。</remarks>
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        int bulletSlot = AnalysisTables.CoordBaseP1Bullet;

        yield return ("合成: 生き通しの弾枠1つは1区間（合成6tick）", () =>
        {
            var seg = Compute(bulletSlot, 6, [1, 1, 1, 1, 1, 1], null, null, null, true, 1);
            if (seg.Count != 1) return $"区間{seg.Count}本（1本のはず）";
            return seg[0] == (0, 5) ? null : $"区間{seg[0]} ≠ (0, 5)";
        });

        yield return ("合成: 死んだtickで区間が切れる（枠が空く）", () =>
        {
            var seg = Compute(bulletSlot, 5, [1, 1, 0, 1, 1], null, null, null, true, 1);
            if (seg.Count != 2) return $"区間{seg.Count}本（2本のはず）";
            return seg[0] == (0, 1) && seg[1] == (3, 4) ? null : $"区間{seg[0]} / {seg[1]}";
        });

        yield return ("合成: 弾のstate 5 → 1は解放して確保し直した印", () =>
        {
            var st = new uint[] { 1, AnalysisTables.CoordBulletStateVanish, 1, 1 };
            var seg = Compute(bulletSlot, st.Length, st, null, null, null, true, 1);
            if (seg.Count != 2) return $"区間{seg.Count}本（2本のはず）";
            return seg[0] == (0, 1) && seg[1] == (2, 3) ? null : $"区間{seg[0]} / {seg[1]}";
        });

        yield return ("合成: 弾でない枠にはstate 5の印を掛けない", () =>
        {
            var st = new uint[] { 1, AnalysisTables.CoordBulletStateVanish, 1, 1 };
            // 敵の枠はbit0が1なら使用中なので5も1も使用中。弾の規則を当てはめると区間が分かれる
            var seg = Compute(AnalysisTables.CoordBaseP1Enemy, st.Length, st, null, null, null, false, 1);
            return seg.Count == 1 ? null : $"区間{seg.Count}本（1本のはずです。弾の印が漏れています）";
        });

        yield return ("合成: 弾源IDが変われば別の弾（両方が非0のときだけ）", () =>
        {
            uint s1 = 1u | (1u << AnalysisTables.CoordOriginSiteShift);
            uint s2 = 1u | (2u << AnalysisTables.CoordOriginSiteShift);
            var two = Compute(bulletSlot, 4, [s1, s1, s2, s2], null, null, null, true, 1);
            if (two.Count != 2) return $"弾源が変わったのに区間{two.Count}本";
            // 片方が0（記録がない）なら分けない
            var one = Compute(bulletSlot, 4, [1u, 1u, s2, s2], null, null, null, true, 1);
            return one.Count == 1 ? null : $"site_id 0 → 非0で切れた（区間{one.Count}本）";
        });

        yield return ($"合成: 座標が{ReuseJump}以上跳んだら別のもの（側を持たない枠には掛けない）", () =>
        {
            uint[] xs = [F(0f), F(0f), F((float)ReuseJump), F((float)ReuseJump)];
            uint[] ys = [F(0f), F(0f), F(0f), F(0f)];
            var cut = Compute(bulletSlot, 4, [1, 1, 1, 1], null, xs, ys, true, 1);
            if (cut.Count != 2) return $"跳んだのに区間{cut.Count}本";
            var keep = Compute(bulletSlot, 4, [1, 1, 1, 1], null, xs, ys, true, null);
            return keep.Count == 1 ? null : $"側の無い枠でも跳びで切れた（区間{keep.Count}本）";
        });

        yield return ("合成: 列が無い／空なら区間ゼロ（『1本』を作らない）", () =>
        {
            if (Compute(bulletSlot, 4, null, null, null, null, true, 1).Count != 0) return "列が無いのに区間が出た";
            return Compute(bulletSlot, 4, [], null, null, null, true, 1).Count == 0 ? null : "空の列で区間が出た";
        });

        yield return ("合成: tickCountより列が長くても被弾窓の外へはみ出さない", () =>
        {
            var seg = Compute(bulletSlot, 3, [1, 1, 1, 1, 1], null, null, null, true, 1);
            if (seg.Count != 1) return $"区間{seg.Count}本";
            return seg[0] == (0, 2) ? null : $"区間{seg[0]} ≠ (0, 2)（被弾窓の外まで繋いだ）";
        });

        yield return ("否定: 誤った実装（＝枠の再利用で切らない）なら、誕生tickが被弾窓の頭になってしまう", () =>
        {
            uint[] st = [1, 1, 1, 1, 1, 1];
            uint[] kd = [7, 7, 7, 9, 9, 9];        // kindが変わったので別の弾
            var now = Compute(bulletSlot, st.Length, st, kd, null, null, true, 1);
            var legacy = LegacyAliveRunsOnly(bulletSlot, st.Length, st);
            if (legacy.Count != 1 || legacy[0] != (0, 5))
                return "以前の実装のコピーが『1本に繋がる』になっていない（否定テストが効いていない）";
            if (BirthOf(legacy, 4) != 0)
                return "以前の実装でも誕生tickが被弾窓の頭にならなかった（否定テストが効いていない）";
            if (now.Count != 2) return $"本番の実装は2区間のはず（{now.Count}本）";
            return BirthOf(now, 4) == 3 ? null : $"本番の実装の誕生tick {BirthOf(now, 4)} ≠ 3";
        });
    }

    /// <summary>検査用: floatを生ビットにする。</summary>
    private static uint F(float v) => BitConverter.SingleToUInt32Bits(v);

    /// <summary>検査用: tick <paramref name="i"/>を含む区間の先頭。</summary>
    private static int BirthOf(IReadOnlyList<(int Start, int End)> segs, int i)
    {
        foreach (var s in segs) if (s.Start <= i && i <= s.End) return s.Start;
        return -1;
    }

    /// <summary>誤った実装の再現: 使用中が続く間を1つの区間にし、枠の再利用で分けない。</summary>
    private static List<(int Start, int End)> LegacyAliveRunsOnly(int slot, int n, uint[] st)
    {
        var outList = new List<(int Start, int End)>();
        int cur = -1;
        for (int i = 0; i < n; i++)
        {
            if (CoordRing.SlotIsAlive(slot, st[i])) { if (cur < 0) cur = i; }
            else if (cur >= 0) { outList.Add((cur, i - 1)); cur = -1; }
        }
        if (cur >= 0) outList.Add((cur, n - 1));
        return outList;
    }
}
