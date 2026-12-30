using System.Globalization;

namespace TH09.Analysis;

/// <summary>敵1体の当たり判定の大きさ。自機が敵の体に触れたかの判定に使う。値は幅と高さの半分。</summary>
/// <remarks>
/// 敵の大きさは次の3つに分ける。
/// <c>null</c>（この型を作らない） = 大きさが分からない
/// <see cref="None"/>が<c>true</c> = 当たり判定を持たない
/// <see cref="None"/>が<c>false</c> = 大きさが分かっている
/// 判定を持たない敵の大きさを読むと例外になる。0を返すと「大きさ0の判定がある」と取り違えるため。
/// structにすると<c>default</c>が「判定があり大きさ0」になるのでclassにしている。
/// </remarks>
public sealed class EnemyHitbox
{
    private const string WhyNone =
        "当たり判定を持たない枠のサイズを読もうとした（先にNoneを見ること）";

    private readonly double _halfW, _halfH, _halfWMax, _halfHMax;
    private readonly bool _ranged;

    /// <summary>当たり判定を持たない敵。どの敵にもこの1個を使う。</summary>
    public static readonly EnemyHitbox NoHitbox = new();

    private EnemyHitbox() => None = true;

    private EnemyHitbox(double halfW, double halfH, double halfWMax, double halfHMax, bool ranged)
    {
        None = false;
        _halfW = halfW; _halfH = halfH; _halfWMax = halfWMax; _halfHMax = halfHMax;
        _ranged = ranged;
    }

    /// <summary>当たり判定を持たないと分かっているか。</summary>
    public bool None { get; }

    /// <summary>幅の半分。大きさが1つに決まらない敵では最小の値。</summary>
    public double HalfW => Sized(_halfW);

    /// <summary>高さの半分。大きさが1つに決まらない敵では最小の値。</summary>
    public double HalfH => Sized(_halfH);

    /// <summary>幅の半分の最大の値。大きさが1つに決まる敵では<see cref="HalfW"/>と同じ。</summary>
    public double HalfWMax => Sized(_halfWMax);

    /// <summary>高さの半分の最大の値。大きさが1つに決まる敵では<see cref="HalfH"/>と同じ。</summary>
    public double HalfHMax => Sized(_halfHMax);

    /// <summary>大きさが1つに決まらないか（最小と最大が違うか）。</summary>
    /// <remarks>当たった敵を探すときは最小と最大の両方で調べて結果が変わるかを見る。片方だけで調べると違う敵を選ぶことがある。</remarks>
    public bool Ranged => None ? throw new InvalidOperationException(WhyNone) : _ranged;

    /// <summary>敵スクリプトのopcode 77が<c>zEnemy+0x2DBC</c>に書く幅と高さから作る。引数は最小の幅・高さ、最大の幅・高さの順。</summary>
    /// <remarks>最小と最大が違うかは割る前の値で比べる。割った後の値では丸めの誤差と本当の違いを区別できない。</remarks>
    internal static EnemyHitbox FromRaw(double wl, double hl, double wh, double hh) =>
        new(wl / EnemySize.HitboxDiv, hl / EnemySize.HitboxDiv,
            wh / EnemySize.HitboxDiv, hh / EnemySize.HitboxDiv,
            wl != wh || hl != hh);

    private double Sized(double v) => None ? throw new InvalidOperationException(WhyNone) : v;
}

/// <summary>被弾窓の記録から敵の当たり判定の大きさを求める。</summary>
/// <remarks>自機が敵の体に触れたときの判定だけを扱う。自機ショットに対する判定はこの1.5倍あるが被弾の解析では使わない。</remarks>
public static class EnemySize
{
    /// <summary><c>zEnemy+0x2DBC</c>の幅と高さを体当たりの判定の半分の大きさに直すときに割る数。</summary>
    /// <remarks>ゲームは体当たりの判定では1.5で割り（<c>0x0040F5A0</c>）、判定に登録するときに0.5を掛ける（<c>0x0040F949</c>）。</remarks>
    internal const double HitboxDiv = AnalysisTables.EnemyHitboxDiv;

    /// <summary>分類 → 判定の生値<c>((最小w, 最小h), (最大w, 最大h))</c>。</summary>
    private static readonly Dictionary<string, EnemyHitbox> HitboxByClass = BuildHitboxByClass();

    /// <summary>当たり判定を持たない分類（C2・C3の敵など）。敵スクリプトが出現時に<c>zEnemy+0x337C</c>のbit4を立てて判定を切り、元に戻さない。</summary>
    private static readonly HashSet<string> NoHitboxClasses =
        new(Packed.Lines(AnalysisTables.EnemyHitboxNonePacked), StringComparer.Ordinal);

    /// <summary>種別インデックスごとの妖精の判定の値。3で割る前の値。bit9が1のときと0のときの順。</summary>
    private static readonly Dictionary<int, (double Lead, double Alone)> FairyRawByIndex =
        BuildFairyRaw();

    /// <summary>bit9で大きさが変わる種別インデックス。</summary>
    private static readonly HashSet<int> FairyLeadMin = BuildFairyLeadMin();

    private static Dictionary<string, EnemyHitbox> BuildHitboxByClass()
    {
        var map = new Dictionary<string, EnemyHitbox>(StringComparer.Ordinal);
        // 列の数が違う行はRowsが例外にする。飛ばすとその分類の敵が「大きさが分からない」になっても気づけない
        foreach (var f in Packed.Rows(AnalysisTables.EnemyHitboxRawPacked, 5, nameof(AnalysisTables.EnemyHitboxRawPacked)))
        {
            map[f[0]] = EnemyHitbox.FromRaw(D(f[1]), D(f[2]), D(f[3]), D(f[4]));
        }
        return map;
    }

    private static Dictionary<int, (double, double)> BuildFairyRaw()
    {
        var map = new Dictionary<int, (double, double)>();
        foreach (var f in Packed.Rows(AnalysisTables.EnemyKindIdxFairyRawPacked, 3, nameof(AnalysisTables.EnemyKindIdxFairyRawPacked)))
        {
            map[I(f[0])] = (D(f[1]), D(f[2]));
        }
        return map;
    }

    private static HashSet<int> BuildFairyLeadMin()
    {
        var set = new HashSet<int>();
        foreach (var line in Packed.Lines(AnalysisTables.EnemyKindIdxFairyLeadMinPacked))
            set.Add(I(line));
        return set;
    }

    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    private static int I(string s) => int.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>敵の分類（<see cref="CoordRing.EnemyClass"/>の戻り値）から大きさを求める。表にない分類は<c>null</c>。</summary>
    /// <remarks>分類が<c>null</c>なら<c>null</c>を返す。妖精などとみなすと分類を調べ忘れていても気づけない。</remarks>
    public static EnemyHitbox? Half(string? enemyClass)
    {
        if (enemyClass is null) return null;
        if (NoHitboxClasses.Contains(enemyClass)) return EnemyHitbox.NoHitbox;
        return HitboxByClass.TryGetValue(enemyClass, out var box) ? box : null;
    }

    /// <summary>敵の<c>kind</c>の列から種別インデックス（<c>zEnemy+0x3368</c>）を取り出す。読めなければ<c>null</c>。</summary>
    /// <remarks>
    /// <c>kind</c>の列のbit16〜23に入っている。妖精では0 = 青、1 = 赤、2 = 緑、3 = ひまわり妖精。
    /// <paramref name="flags"/>には同じtickの<c>coord_flags</c>を渡す。次のときは読めない。
    /// <c>null</c> = <c>coord_flags</c>の列がない（v7以前の被弾窓）
    /// <c>CoordFlagEnemyKindIdx</c>が0 = 種別を記録していない。bit16〜23はいつも0でそのまま読むと全部が青妖精になる
    /// <c>CoordFlagEnemyKindClash</c>が1 = 種別を入れられなかった枠が混ざっている
    /// ゲームは符号付きの8ビットとして読むがこの関数は0〜255のまま返す。記録に出た値は0〜3だけなので大きい値が返れば敵スクリプトが想定外の値を書いたと分かる。
    /// </remarks>
    public static int? KindIndex(uint kind, uint? flags)
    {
        if (flags is null) return null;
        if ((flags.Value & AnalysisTables.CoordFlagEnemyKindIdx) == 0) return null;
        if ((flags.Value & AnalysisTables.CoordFlagEnemyKindClash) != 0) return null;
        return (int)((kind >> AnalysisTables.CoordEnemyKindIdxShift) & AnalysisTables.CoordEnemyKindIdxMask);
    }

    /// <summary>敵の<c>kind</c>の列のbit9が1か。妖精の列の先頭に付く印でCPUの注目対象になる。</summary>
    /// <remarks>
    /// bit9は<c>zEnemy+0x3380</c>の値がそのまま入っている部分なので<c>coord_flags</c>がない古い被弾窓でも読める。
    /// 妖精かどうかは調べない。呼び出し側が先に分類を調べる。
    /// </remarks>
    public static bool FairyLead(uint kind) =>
        (CatWord(kind) & AnalysisTables.CoordEnemyFairyLeadBit) != 0;

    /// <summary>敵の<c>kind</c>の列から後から足した種別インデックスを除いて<c>zEnemy+0x3380</c>の値に戻す。</summary>
    /// <remarks>
    /// 種別を記録していないv6以前の被弾窓でも同じ結果になるので分類はいつもこの値で調べる。
    /// <c>CoordFlagEnemyKindClash</c>が1の被弾窓では使わない。bit15以上に元の値が入っていて除くと壊れる。
    /// </remarks>
    public static uint CatWord(uint kind) => kind & AnalysisTables.CoordEnemyKindWordMask;

    /// <summary>種別インデックスとbit9から妖精の大きさを求める。表にない番号は<c>null</c>。</summary>
    /// <remarks>
    /// 妖精だけに使う。幽霊・リリー・ボスの<c>zEnemy+0x3368</c>は別の意味を持つ。
    /// <paramref name="lead"/>は<see cref="FairyLead(uint)"/>の戻り値。この値で大きさが変わるのはひまわり妖精だけ。
    /// <c>true</c> = 小さいほう、<c>false</c> = 大きいほう、<c>null</c>（読めない） = 1つに決めず最小と最大を返す
    /// </remarks>
    public static EnemyHitbox? HalfByIndex(int idx, bool? lead = null)
    {
        if (!FairyRawByIndex.TryGetValue(idx, out var raw)) return null;
        var (lo, hi) = raw;
        if (lead is not null && FairyLeadMin.Contains(idx))
        {
            lo = hi = lead.Value ? lo : hi;
        }
        return EnemyHitbox.FromRaw(lo, lo, hi, hi);
    }

    /// <summary>被弾窓のtick <paramref name="i"/>・枠<paramref name="slot"/>の種別インデックス。読めなければ<c>null</c>。敵の枠かどうかは調べない。</summary>
    public static int? KindIndex(Window w, int slot, int i)
    {
        var kind = w.Raw(CoordRing.ColKind(slot), i);
        return kind is null ? null : KindIndex(kind.Value, w.CoordFlags(i));
    }

    /// <summary>被弾窓のtick <paramref name="i"/>・枠<paramref name="slot"/>のbit9。<c>kind</c>を読めなければ<c>null</c>。</summary>
    public static bool? FairyLead(Window w, int slot, int i)
    {
        var kind = w.Raw(CoordRing.ColKind(slot), i);
        return kind is null ? null : FairyLead(kind.Value);
    }

    /// <summary>分類から敵の大きさを求める。妖精は種別インデックスとbit9も使う。</summary>
    /// <remarks>妖精の種別を読めないか表にない番号なら妖精全体の最小と最大（3で割る前の値で24と36）を返す。青妖精とみなすといちばん小さい大きさに決めてしまう。</remarks>
    public static EnemyHitbox? Of(string? enemyClass, int? kindIndex, bool? lead)
    {
        if (kindIndex is not null
            && string.Equals(enemyClass, AnalysisTables.EnemyClassFairy, StringComparison.Ordinal))
        {
            var byIdx = HalfByIndex(kindIndex.Value, lead);
            if (byIdx is not null) return byIdx;
        }
        return Half(enemyClass);
    }

    /// <summary>被弾窓のtick <paramref name="i"/>・枠<paramref name="slot"/>にいる敵の大きさ。<paramref name="enemyClass"/>には<see cref="BoardItem.EnemyClass"/>を渡す。</summary>
    public static EnemyHitbox? Of(Window w, int slot, int i, string? enemyClass) =>
        Of(enemyClass, KindIndex(w, slot, i), FairyLead(w, slot, i));

    /// <summary>盤面の敵1体の大きさ。</summary>
    public static EnemyHitbox? Of(BoardItem o) => Of(o.EnemyClass, o.KindIndex, o.FairyLead);

    /// <summary>敵の大きさの自己検査。<c>null</c> = 合格、文字列 = 不合格の理由。</summary>
    /// <remarks>期待する値は表から読む。表を直したときに検査の数字だけが古くなるのを防ぐため。</remarks>
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ($"母数（分類{HitboxByClass.Count} / 判定なし{NoHitboxClasses.Count}"
                      + $" / 妖精{FairyRawByIndex.Count} / bit9で割れる{FairyLeadMin.Count}）", () =>
        {
            if (HitboxByClass.Count == 0) return "ENEMY_HITBOX_RAWが0行";
            if (NoHitboxClasses.Count == 0) return "ENEMY_HITBOX_NONEが0行";
            if (FairyRawByIndex.Count == 0) return "ENEMY_KIND_IDX_FAIRY_RAWが0行";
            if (FairyLeadMin.Count == 0) return "ENEMY_KIND_IDX_FAIRY_LEAD_MINが0行";
            return null;
        });

        yield return ("「判定なし」の分類が分類の表にも載っていない（判定の有無は1つの表にしか置かない）", () =>
        {
            var both = NoHitboxClasses.Where(HitboxByClass.ContainsKey).ToList();
            return both.Count == 0 ? null : "両方に居る分類: " + string.Join(",", both);
        });

        yield return ("bit9で割れる種別と「幅を持つ種別」が一致する", () =>
        {
            var ranged = FairyRawByIndex.Where(kv => kv.Value.Lead != kv.Value.Alone)
                                        .Select(kv => kv.Key).OrderBy(k => k).ToList();
            var lead = FairyLeadMin.OrderBy(k => k).ToList();
            if (!ranged.SequenceEqual(lead))
                return $"幅を持つ{Show(ranged)} ≠ bit9で割れる{Show(lead)}"
                       + "（幅があるのにbit9で割れない種別は、幅のまま残り続ける）";
            var missing = FairyLeadMin.Where(k => !FairyRawByIndex.ContainsKey(k)).ToList();
            return missing.Count == 0 ? null : "表に無い種別が割れる側に居る: " + Show(missing);
        });

        yield return ("flagsを渡さないと種別インデックスはnull（＝知らない）", () =>
        {
            foreach (var kind in LegacyKinds)
                if (KindIndex(kind, null) is int got)
                    return $"kind=0x{kind:X} で{got}を返した（v7以前の被弾窓では読めないはず）";
            return null;
        });

        yield return ("区画のビットが立っていないtickでもnull（0に倒さない）", () =>
            KindIndex(MakeKind(3, false), 0u) is int g ? $"{g}を返した" : null);

        yield return ("CLASHが立っている被弾窓ではnull（相乗りしていない枠が混ざる）", () =>
        {
            var flags = AnalysisTables.CoordFlagEnemyKindIdx | AnalysisTables.CoordFlagEnemyKindClash;
            return KindIndex(MakeKind(3, false), flags) is int g ? $"{g}を返した" : null;
        });

        yield return ("区画が立っていればbit16-23をそのまま返す（符号を付けない）", () =>
        {
            foreach (var idx in new[] { 0, 1, 3, 0x7F, 0xFF })
            {
                var got = KindIndex(MakeKind(idx, false), AnalysisTables.CoordFlagEnemyKindIdx);
                if (got != idx) return $"idx={idx} が{Show(got)}になった";
            }
            return null;
        });

        yield return ("bit9は相乗りの語（bit16以上）に影響されない", () =>
        {
            // bit16以上に値を入れてもbit9の結果が変わらないか（CatWordの0x7FFFのマスク）
            var decoy = MakeKind((int)AnalysisTables.CoordEnemyFairyLeadBit >> 8, false);
            if (FairyLead(decoy)) return "相乗りの語に釣られてleadになった";
            if (!FairyLead(MakeKind(0, true))) return "bit9が立っているのにleadにならない";
            return null;
        });

        foreach (var idx in FairyLeadMin.OrderBy(k => k))
        {
            var (lo, hi) = FairyRawByIndex[idx];
            yield return ($"種別{idx}の{lo:0.#} / {hi:0.#}がbit9で1値に割れる", () =>
            {
                if (lo == hi) return $"表が幅を持っていない（{lo} == {hi}）——この検査は何も見ていない";
                var lead = HalfByIndex(idx, true);
                var alone = HalfByIndex(idx, false);
                var unknown = HalfByIndex(idx, null);
                if (lead is null || alone is null || unknown is null) return "表に無い（null）";
                if (lead.Ranged || alone.Ranged) return "bit9を渡したのに幅が残った";
                if (!Near(lead.HalfW, lo / HitboxDiv)) return $"bit9あり: {lead.HalfW} ≠ {lo / HitboxDiv}";
                if (!Near(alone.HalfW, hi / HitboxDiv)) return $"bit9なし: {alone.HalfW} ≠ {hi / HitboxDiv}";
                if (!unknown.Ranged) return "bit9が読めないのに1値へ倒した";
                if (!Near(unknown.HalfW, lo / HitboxDiv) || !Near(unknown.HalfWMax, hi / HitboxDiv))
                    return $"読めないときの幅が{unknown.HalfW}〜{unknown.HalfWMax}";
                return null;
            });
        }

        yield return ("bit9で割れない種別はleadを渡しても答えが変わらない", () =>
        {
            var plain = FairyRawByIndex.Keys.Where(k => !FairyLeadMin.Contains(k)).OrderBy(k => k).ToList();
            if (plain.Count == 0) return "割れない種別が1つも無い（この検査は何も見ていない）";
            foreach (var idx in plain)
            {
                var a = HalfByIndex(idx, null); var b = HalfByIndex(idx, true); var c = HalfByIndex(idx, false);
                if (a is null || b is null || c is null) return $"idx={idx} がnull";
                if (a.Ranged || b.Ranged || c.Ranged) return $"idx={idx} に幅がある";
                if (!Near(a.HalfW, b.HalfW) || !Near(a.HalfW, c.HalfW))
                    return $"idx={idx} がleadで変わった（{a.HalfW}/{b.HalfW}/{c.HalfW}）";
            }
            return null;
        });

        yield return ("表に無い種別インデックスはnull（知らない）", () =>
        {
            var unknown = Enumerable.Range(0, 256).First(k => !FairyRawByIndex.ContainsKey(k));
            return HalfByIndex(unknown, true) is null ? null : $"idx={unknown} に答えを返した";
        });

        foreach (var cls in NoHitboxClasses.OrderBy(c => c, StringComparer.Ordinal))
        {
            yield return ($"{cls}は「判定なし」で、サイズを読むと落ちる", () =>
            {
                var box = Half(cls);
                if (box is null) return "null（＝知らない）になった —— 判定なしと混ざっている";
                if (!box.None) return "Noneが立っていない";
                try { _ = box.HalfW; return "HalfWが読めてしまった（0を返す形になっている）"; }
                catch (InvalidOperationException) { }
                try { _ = box.Ranged; return "Rangedが読めてしまった"; }
                catch (InvalidOperationException) { }
                return null;
            });
        }

        yield return ("表に無い分類はnull（知らない）——「判定なし」と混ぜない", () =>
        {
            const string cls = "no_such_enemy_class";
            if (Half(cls) is not null) return "答えを返した";
            if (Half(null) is not null) return "分類がnullのときに答えを返した";
            return null;
        });

        yield return ("幅を持つ分類は妖精だけ（分類の表からそのまま）", () =>
        {
            var ranged = HitboxByClass.Where(kv => !kv.Value.None && kv.Value.Ranged)
                                      .Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
            return ranged.SequenceEqual(new[] { AnalysisTables.EnemyClassFairy })
                ? null : "幅を持つ分類: " + string.Join(",", ranged);
        });

        yield return ("エントリの振り分け（妖精だけ種別の表／それ以外と読めない被弾窓は分類の表）", () =>
        {
            var fairy = AnalysisTables.EnemyClassFairy;
            var idx = FairyLeadMin.OrderBy(k => k).First();
            var (lo, _) = FairyRawByIndex[idx];

            var got = Of(fairy, idx, true);
            if (got is null || got.Ranged || !Near(got.HalfW, lo / HitboxDiv))
                return "妖精 ＋ 読めた個体で種別の表を引いていない";

            var wide = Of(fairy, null, null);
            var byClass = Half(fairy);
            if (wide is null || byClass is null) return "妖精の分類が表に無い";
            if (!wide.Ranged || !Near(wide.HalfW, byClass.HalfW) || !Near(wide.HalfWMax, byClass.HalfWMax))
                return "読めない被弾窓で分類の幅へ落ちていない（0に倒している疑い）";

            var alien = Enumerable.Range(0, 256).First(k => !FairyRawByIndex.ContainsKey(k));
            var fell = Of(fairy, alien, true);
            if (fell is null || !fell.Ranged) return "表に無い番号で分類の表へ落ちていない";

            // 妖精以外のzEnemy+0x3368は意味が違う。種別の表を使うと幽霊が妖精の大きさになる
            var ghost = Of(AnalysisTables.EnemyClassGhost, idx, true);
            var ghostByClass = Half(AnalysisTables.EnemyClassGhost);
            if (ghost is null || ghostByClass is null) return "幽霊が表に無い";
            if (!Near(ghost.HalfW, ghostByClass.HalfW)) return "幽霊が種別の表を引いた";

            foreach (var cls in NoHitboxClasses)
                if (Of(cls, idx, true) is not { None: true }) return $"{cls}が「判定なし」でなくなった";

            return Of("no_such_enemy_class", idx, true) is null ? null : "知らない分類に答えを返した";
        });

        yield return ("否定: 誤った実装（flagsを見ずにkind>>16）だとv7以前の被弾窓が全部 青妖精 になる", () =>
        {
            // coord_flagsを見ない誤った実装。すべてに0を返さなければ標本が古い被弾窓の値になっていない
            static int LegacyKindIndex(uint kind) =>
                (int)((kind >> AnalysisTables.CoordEnemyKindIdxShift) & AnalysisTables.CoordEnemyKindIdxMask);

            var legacyZero = LegacyKinds.Count(k => LegacyKindIndex(k) == 0);
            if (legacyZero != LegacyKinds.Length)
                return $"誤った実装が{LegacyKinds.Length}本中{legacyZero}本しか0を返さない"
                       + "（この標本はv7以前の被弾窓を模していない ——否定になっていない）";

            var newAnswered = LegacyKinds.Where(k => KindIndex(k, null) is not null).ToList();
            if (newAnswered.Count != 0)
                return $"本番の実装が{newAnswered.Count}本に答えてしまった（誤った実装と同じ嘘をついている）";

            // 妖精ではない敵まで青妖精と答えてしまうことを示す
            var notFairy = LegacyKinds.Count(k =>
                !string.Equals(CoordRing.EnemyClass(k), AnalysisTables.EnemyClassFairy, StringComparison.Ordinal));
            return notFairy > 0 ? null
                : "標本が全部妖精なので「全部が青妖精になる」の害が見えていない";
        });
    }

    /// <summary>種別インデックスを記録していない古い被弾窓の<c>kind</c>の値（bit16〜23が0）。誤った実装が妖精以外も青妖精と答えることを見るため分類をばらけさせてある。</summary>
    private static readonly uint[] LegacyKinds =
    [
        0u,                                          // 空き枠（分類は妖精と出る）
        AnalysisTables.CoordEnemyFairyLeadBit,       // bit9の立った妖精
        AnalysisTables.CoordEnemyLilyBit,            // リリーホワイト
        AnalysisTables.CoordEnemyGhostMask & 0x40u,  // 幽霊（サブ種別1）
        AnalysisTables.CoordEnemyBossMask,           // ボス
    ];

    /// <summary>種別インデックスとbit9を入れた<c>kind</c>の値を作る。</summary>
    private static uint MakeKind(int idx, bool lead) =>
        ((uint)idx & AnalysisTables.CoordEnemyKindIdxMask) << AnalysisTables.CoordEnemyKindIdxShift
        | (lead ? AnalysisTables.CoordEnemyFairyLeadBit : 0u);

    /// <summary>3で割り切れない値があるので誤差を許して比べる。</summary>
    private static bool Near(double a, double b) => Math.Abs(a - b) < 1e-9;

    private static string Show(IEnumerable<int> xs) => "{" + string.Join(",", xs) + "}";

    private static string Show(int? x) => x is null ? "null" : x.Value.ToString(CultureInfo.InvariantCulture);
}
