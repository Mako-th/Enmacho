using System.Runtime.CompilerServices;

namespace TH09.Analysis;

/// <summary>被弾窓から盤面に描く自機ショットを取り出し、通常ショットかC1かを判定する。</summary>
/// <remarks>
/// <c>side</c>は撃った側。ショットは撃った側のサイドを飛ぶので盤面でも同じ側に描く。
/// 命中した後の消滅演出に入ったショットは返さない（<see cref="IsDrawable"/>）。
/// C1かどうかは<c>true</c> = C1、<c>false</c> = 通常、<c>null</c> = 不明。リリカとルナサはほかのキャラと違う3つ目の定義表を使っていて<c>0x38</c>バイト単位の位置に合わないので必ず不明になる。
/// 被弾窓ごとの結果は<see cref="ConditionalWeakTable{TKey,TValue}"/>で覚える。普通の辞書だと画面が捨てた被弾窓がメモリに残るため。
/// </remarks>
public static class PlayerShots
{

    /// <summary>ショットの行の見出し。通常ショットの行にも使う。</summary>
    public static string LegendJa => AnalysisTables.ShotLegendJa;

    /// <summary>C1の行の見出し。</summary>
    public static string C1Ja => AnalysisTables.ShotC1JaTrue;

    /// <summary>通常かC1か分からないときの見出し。</summary>
    public static string UnknownJa => AnalysisTables.ShotC1UnknownJa;

    /// <summary>同じ行に大きさの違うショットが入ったときの注記。</summary>
    /// <remarks>途中で大きさが変わるのは魔理沙のC1だがキャラでは見分けず、大きさが2種類以上あるかで決める。</remarks>
    public static string SizeRangeJa => AnalysisTables.ShotSizeRangeJa;

    /// <summary>凡例の行の見出し。<paramref name="c1"/>は<c>true</c> = C1、<c>false</c> = 通常、<c>null</c> = 不明。</summary>
    public static string LegendHeading(bool? c1) =>
        c1 is null ? UnknownJa : (c1.Value ? C1Ja : LegendJa);

    /// <summary>キャラID → C1の定義が始まる位置。ショットの定義表の先頭からのバイト数。</summary>
    private static readonly Dictionary<int, int> C1Entry = BuildC1Entry();

    private static Dictionary<int, int> BuildC1Entry() =>
        Packed.Map(AnalysisTables.ShotC1EntryPacked, nameof(AnalysisTables.ShotC1EntryPacked), int.Parse, int.Parse);

    /// <summary>C1の始まる位置が分かっているキャラの数。0なら表を読めていない。</summary>
    public static int C1EntryCount => C1Entry.Count;

    /// <summary>自機ショットの<c>kind</c>を3つの値に分ける。</summary>
    /// <remarks>ビットの割り当ては<c>native/th09_tickhook/tickbus.h</c>の<c>COORDBUS_SHOT_KIND_*</c>。C1かどうかはキャラごとに境界が違うので<see cref="IsC1"/>で判定する。</remarks>
    public static ShotKindParts KindParts(uint kind) => new(
        kind,
        kind & AnalysisTables.CoordShotKindSpriteMask,
        (kind >> AnalysisTables.CoordShotKindBehavShift) & AnalysisTables.CoordShotKindBehavMask,
        (kind >> AnalysisTables.CoordShotKindEntryShift) & AnalysisTables.CoordShotKindEntryMask);

    /// <summary>記録した判定の大きさ（floatの生ビット）から全幅・全高と半幅・半高を求める。</summary>
    /// <remarks>
    /// 記録は全幅と全高（<c>zPlayerBullet+0x430</c> / <c>+0x434</c>）。ゲームの当たり判定（<c>0x0041F2C2</c>）は両方を0.5倍し、中心に足し引きして矩形にする。DLLは小数の計算をしないので0.5倍もここでする。
    /// 判定の大きさはキャラの定義表からは求められない。魔理沙のC1は撃った後に伸びるため。
    /// </remarks>
    public static ShotBox BoxHalf(uint wBits, uint hBits)
    {
        double w = CoordRing.UnpackF32(wBits), h = CoordRing.UnpackF32(hBits);
        return new ShotBox(w, h, w * 0.5, h * 0.5);
    }

    /// <summary>ショットがC1か。分からなければ<c>null</c>。</summary>
    /// <remarks>
    /// <paramref name="entry"/>は<see cref="ShotKindParts.Entry"/>。4倍して定義表の先頭からのバイト数に戻し、キャラごとの境界以上ならC1とする。
    /// 次のときは<c>null</c>になる。
    /// <paramref name="entry"/>が0: 位置を記録できなかった。位置0に定義はない
    /// 境界の表にないキャラ: リリカとルナサ
    /// <paramref name="charId"/>が<c>null</c>: 自機のキャラが読めない
    /// </remarks>
    public static bool? IsC1(int? charId, uint entry)
    {
        if (entry == 0 || charId is null) return null;
        if (!C1Entry.TryGetValue(charId.Value, out var boundary)) return null;
        return (long)entry * 4 >= boundary;
    }

    /// <summary>その枠のショットを盤面に描くか。</summary>
    /// <remarks><c>state</c>は0 = 空き、1 = 生存、2 = 命中した後の消滅演出。描くのは1だけ。</remarks>
    public static bool IsDrawable(int slot, uint state) =>
        CoordRing.SlotIsAlive(slot, state) && !CoordRing.SlotIsVanishing(slot, state);

    /// <summary>この被弾窓に自機ショットの枠が記録されているか（座標リングv7以降）。</summary>
    /// <remarks>ショットの有無では判定できない。1発も撃っていない被弾窓もあるため。</remarks>
    public static bool HasShotSlots(Window w) => SlotsOf(w, 1).Count > 0 || SlotsOf(w, 2).Count > 0;

    /// <summary>その側が撃つ自機ショットの枠の番号。</summary>
    /// <remarks>
    /// 枠の名前（<c>p1_s0</c>など）から側と種類を読み取る。
    /// <see cref="Window.SlotsOf"/>にショットを入れない。入れると<see cref="SlotSegments"/>が座標の跳び（<see cref="SlotSegments.ReuseJump"/>）で枠の再利用を判定する。ショットは1フレームに12.0ドット進むので毎tick別のショットとみなされて区間が1tickずつに分かれる。
    /// </remarks>
    public static IReadOnlyList<int> SlotsOf(Window w, int side)
    {
        var cache = Caches.GetValue(w, static _ => new Cache());
        lock (cache)
        {
            if (cache.Sides is null)
            {
                // 表より多い枠を無視するとショットを記録していない被弾窓と同じ結果になり、何も描かれない理由が分からなくなる
                if (w.Meta.SlotCount > CoordRing.SlotCount)
                    throw new InvalidDataException(
                        $"被弾窓のslot_count({w.Meta.SlotCount}) が枠の表({CoordRing.SlotCount})より多い"
                        + "（座標リングのバージョンが違う被弾窓を、今の表で読もうとしている）");
                var made = new List<int>[3] { [], [], [] };
                for (int slot = 0; slot < w.Meta.SlotCount; slot++)
                {
                    var b = CoordRing.BaseName(slot);
                    if (b.Length < 4 || b[0] != 'p' || b[3] != 's') continue;
                    made[b[1] == '1' ? 1 : 2].Add(slot);
                }
                cache.Sides = made;
            }
            return cache.Sides[side];
        }
    }

    /// <summary>tick <paramref name="i"/>に<paramref name="side"/>の側が撃っているショット。命中した後のショットは含まない。</summary>
    /// <remarks>座標が読めないショットは返さない。判定の大きさだけが読めないショットは<see cref="PlayerShot.Box"/>を<c>null</c>にして返す。</remarks>
    public static List<PlayerShot> At(Window w, int i, int side)
    {
        var outList = new List<PlayerShot>();
        foreach (var slot in SlotsOf(w, side))
        {
            var st = w.Raw(CoordRing.ColState(slot), i);
            if (st is null || !IsDrawable(slot, st.Value)) continue;
            double? x = w.Float(CoordRing.ColX(slot), i), y = w.Float(CoordRing.ColY(slot), i);
            if (x is null || y is null) continue;
            var wb = w.Raw(ShotCol(slot, SuffixW), i);
            var hb = w.Raw(ShotCol(slot, SuffixH), i);
            var kind = w.Raw(CoordRing.ColKind(slot), i);
            outList.Add(new PlayerShot
            {
                Slot = slot,
                X = x.Value,
                Y = y.Value,
                Kind = kind,
                State = st.Value,
                // 幅と高さのどちらかが読めなければ大きさは不明とする
                Box = wb is null || hb is null ? null : BoxHalf(wb.Value, hb.Value),
                // kindが読めなければEntryを0にする。通常かC1かは不明になる
                Parts = KindParts(kind ?? 0),
            });
        }
        return outList;
    }

    // ショットの枠にだけある列の接尾辞。全幅と全高
    private const string SuffixW = "_w";
    private const string SuffixH = "_h";

    /// <summary>ショットの枠にだけある列の名前。ほかの枠を渡すと例外を出す。</summary>
    private static string ShotCol(int slot, string suffix)
    {
        if (!CoordRing.IsShotSlot(slot))
            throw new ArgumentException($"slot {slot}は自機ショット枠ではありません");
        return CoordRing.BaseName(slot) + suffix;
    }

    private sealed class Cache
    {
        /// <summary>添字は側の番号（1 / 2）。0番は使わない。</summary>
        public List<int>[]? Sides;
    }

    private static readonly ConditionalWeakTable<Window, Cache> Caches = new();

    /// <summary>自己検査の中身。<c>SelfTest.cs</c>が呼ぶ。合成したデータだけを使う。</summary>
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        // 表が空でないこと。件数はラベルに出す
        yield return ($"母数（C1の境界の表{C1Entry.Count}件）", () =>
            C1Entry.Count > 0 ? null : "ShotC1EntryPackedが0行（作成物を引けていない）");

        yield return ("ショットの語が1つも空でない", () =>
        {
            if (string.IsNullOrEmpty(LegendJa)) return "見出しが空";
            if (string.IsNullOrEmpty(C1Ja)) return "C1の語が空";
            if (string.IsNullOrEmpty(UnknownJa)) return "不明の注記が空";
            if (string.IsNullOrEmpty(SizeRangeJa)) return "サイズが範囲のときの注記が空";
            return null;
        });

        yield return ("見出しの3値（通常は『見出しの語』であって『通常の語』ではない）", () =>
        {
            if (!SameText(LegendHeading(false), LegendJa)) return "通常の見出しがLegendJaでない";
            if (!SameText(LegendHeading(true), C1Ja)) return "C1の見出しがC1Jaでない";
            if (!SameText(LegendHeading(null), UnknownJa)) return "不明の見出しがUnknownJaでない";
            return null;
        });

        // 表にある全部のキャラを見る
        yield return ($"境界そのものはC1 / その1つ手前は通常（表の{C1Entry.Count}件を全部）", () =>
        {
            foreach (var (id, boundary) in C1Entry.OrderBy(kv => kv.Key).Select(kv => (kv.Key, kv.Value)))
            {
                if (boundary % 4 != 0) return $"char {id}の境界{boundary}が4の倍数でない（entryは変位 >> 2）";
                uint at = (uint)(boundary / 4);
                if (IsC1(id, at) != true) return $"char {id}: 境界ちょうどがC1にならない";
                if (IsC1(id, at - 1) != false) return $"char {id}: 境界の1つ手前が通常にならない";
            }
            return null;
        });

        yield return ("entryが0なら必ずnull（『運べなかった』を『通常』に倒さない）", () =>
        {
            foreach (var id in C1Entry.Keys)
                if (IsC1(id, 0) is bool got) return $"char {id}で{got}を返した";
            return null;
        });

        yield return ("キャラが分からなければnull", () =>
            IsC1(null, 9999) is bool g ? $"{g}を返した" : null);

        // 境界の表にないキャラ（リリカとルナサ）。番号は書かずに表から求める
        var absent = AbsentCharIds();
        yield return ($"表に無いキャラは必ずnull（推測で倒さない。試したID {absent.Count}件）", () =>
        {
            if (absent.Count == 0) return "表に穴が無い（この検査は何も見ていない）";
            foreach (var id in absent)
                foreach (var entry in new uint[] { 1, 271, 356, 1266, 0xFFF })
                    if (IsC1(id, entry) is bool got)
                        return $"表に無いchar {id} / entry {entry}で{got}を返した";
            return null;
        });

        // 合成した値。実際の記録にない値も入れる
        yield return ("kindの3区画が互いに漏れない（合成）", () =>
        {
            foreach (var (sp, bv, en) in new[] { (0u, 0u, 0u), (2u, 4u, 271u), (4u, 2u, 1266u),
                                                 (AnalysisTables.CoordShotKindSpriteMask,
                                                  AnalysisTables.CoordShotKindBehavMask,
                                                  AnalysisTables.CoordShotKindEntryMask) })
            {
                var p = KindParts(MakeKind(sp, bv, en));
                if (p.Sprite != sp || p.Behav != bv || p.Entry != en)
                    return $"({sp},{bv},{en}) が ({p.Sprite},{p.Behav},{p.Entry}) になった";
            }
            return null;
        });

        yield return ("entryの上に何が乗っていても3区画は釣られない（マスクの検査）", () =>
        {
            uint decoy = MakeKind(2, 4, 271) | 0xFF000000u;
            var p = KindParts(decoy);
            if (p.Sprite != 2 || p.Behav != 4 || p.Entry != 271)
                return $"上位ビットに釣られた（{p.Sprite},{p.Behav},{p.Entry}）";
            return p.Raw == decoy ? null : "Rawが元の語と違う";
        });

        yield return ("判定は全幅・全高で来るので半分にする（合成18×48）", () =>
        {
            var box = BoxHalf(F(18f), F(48f));
            if (box.W != 18.0 || box.H != 48.0) return $"全幅が{box.W}×{box.H}になった";
            return box.HalfW == 9.0 && box.HalfH == 24.0 ? null : $"半幅が{box.HalfW}×{box.HalfH}";
        });

        yield return ("stateは3値。描くのは1だけ（0 ＝ 空き / 2 ＝ 命中後）", () =>
        {
            int slot = AnalysisTables.CoordBaseP1Shot;
            if (IsDrawable(slot, AnalysisTables.CoordShotStateFree)) return "空き枠を描いている";
            if (!IsDrawable(slot, 1)) return "生きている枠を描いていない";
            if (IsDrawable(slot, AnalysisTables.CoordShotStateVanish)) return "命中後の枠を描いている";
            return null;
        });

        // 誤った実装を再現し、その答えが間違っていることを先に見る
        yield return ("否定: 誤った実装（entry == 0を『通常』に倒す）なら、運べなかった枠が通常に化ける", () =>
        {
            if (C1Entry.Count == 0) return "表が空（この検査は何も見ていない）";
            var (id, boundary) = FirstEntry();
            // 誤った実装の再現: entryが0でも不明にせず、そのまま境界と比べる
            bool LegacyIsC1(uint entry) => entry * 4 >= boundary;
            // 0は境界より小さいので通常になってしまう
            if (LegacyIsC1(0)) return "誤った実装の再現が想定の誤りを出していない（0をC1と答えました。この検査は何も見ていません）";
            return IsC1(id, 0) is null ? null : "本番の実装もentry 0を通常／C1に倒している";
        });

        yield return ("否定: 誤った実装（表に無いキャラを共通の境界で引く）なら、リリカ・ルナサがC1に化ける", () =>
        {
            if (absent.Count == 0 || C1Entry.Count == 0) return "表に穴が無い（この検査は何も見ていない）";
            int common = CommonBoundary();
            int id = absent[0];
            uint entry = (uint)(common / 4);
            // 誤った実装の再現: 表にないキャラには表でいちばん多い境界を使う
            bool LegacyIsC1(int charId, uint e) =>
                e * 4 >= (C1Entry.TryGetValue(charId, out var b) ? b : common);
            if (!LegacyIsC1(id, entry))
                return "誤った実装の再現が想定の誤りを出していない（表に無いキャラをC1と答えなかった）";
            return IsC1(id, entry) is null ? null : "本番の実装も表に無いキャラを通常／C1に倒している";
        });

        yield return ("否定: 誤った実装（半幅にせず全幅で描く）なら矩形が2倍になる", () =>
        {
            var box = BoxHalf(F(18f), F(48f));
            double legacyHalfW = CoordRing.UnpackF32(F(18f));   // 誤った実装の再現: 0.5倍しない
            if (legacyHalfW == box.HalfW) return "誤った実装の再現が想定の誤りを出していない（この検査は何も見ていない）";
            return legacyHalfW == box.HalfW * 2 ? null : "本番の実装の半幅が全幅の半分になっていない";
        });

        yield return ("否定: 誤った実装（生死だけ見て消滅演出を見ない）なら命中後のショットが残る", () =>
        {
            int slot = AnalysisTables.CoordBaseP1Shot;
            // 誤った実装の再現: 空きかどうかだけを見る。state 2も描いてしまう
            bool LegacyDrawable(uint state) => CoordRing.SlotIsAlive(slot, state);
            if (!LegacyDrawable(AnalysisTables.CoordShotStateVanish))
                return "誤った実装の再現が想定の誤りを出していません（命中後を落としています。この検査は何も見ていません）";
            return IsDrawable(slot, AnalysisTables.CoordShotStateVanish) ? "本番の実装も命中後を描いている" : null;
        });

        yield return ("ショット以外の枠の列名を求めたら落ちる（エラーを出さずに別の枠を読ませない）", () =>
        {
            try
            {
                ShotCol(AnalysisTables.CoordBaseP1Bullet, SuffixW);
                return "弾枠で列名が返ってきた";
            }
            catch (ArgumentException) { return null; }
        });
    }

    /// <summary>検査用: 3つの値から<c>kind</c>を作る。</summary>
    private static uint MakeKind(uint sprite, uint behav, uint entry) =>
        (sprite & AnalysisTables.CoordShotKindSpriteMask)
        | ((behav & AnalysisTables.CoordShotKindBehavMask) << AnalysisTables.CoordShotKindBehavShift)
        | ((entry & AnalysisTables.CoordShotKindEntryMask) << AnalysisTables.CoordShotKindEntryShift);

    /// <summary>検査用: floatを生ビットにする。</summary>
    private static uint F(float v) => BitConverter.SingleToUInt32Bits(v);

    /// <summary>検査用: C1の境界の表にないキャラID。表の番号の抜け（リリカ）と、いちばん大きい番号の次（ルナサ）。</summary>
    private static List<int> AbsentCharIds()
    {
        var outList = new List<int>();
        if (C1Entry.Count == 0) return outList;
        int max = C1Entry.Keys.Max();
        for (int id = 0; id <= max + 1; id++)
            if (!C1Entry.ContainsKey(id)) outList.Add(id);
        return outList;
    }

    /// <summary>検査用: 表でいちばん多い境界。</summary>
    private static int CommonBoundary() =>
        C1Entry.Values.GroupBy(v => v).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;

    /// <summary>検査用: キャラIDがいちばん小さいキャラとその境界。</summary>
    private static (int Id, int Boundary) FirstEntry()
    {
        var kv = C1Entry.OrderBy(x => x.Key).First();
        return (kv.Key, kv.Value);
    }

    private static bool SameText(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);
}

/// <summary>自機ショットの<c>kind</c>を分けた値。</summary>
/// <remarks>
/// <c>Raw</c>: 分ける前の値
/// <c>Sprite</c>: スプライト番号（<c>zPlayerBullet+0x46C</c>）。実測で出るのは3種類
/// <c>Behav</c>: 命中したときの動き（<c>+0x464</c>）。0 = 消える、2と3 = 貫通、4 = 消えて追加の演出が出る。3は実際の記録にない
/// <c>Entry</c>: ショットの定義の位置。定義表の先頭からのバイト数を4で割った値。0 = 不明
/// </remarks>
public readonly record struct ShotKindParts(uint Raw, uint Sprite, uint Behav, uint Entry);

/// <summary>自機ショットの当たり判定（矩形）の大きさ。盤面は半幅・半高で描き、凡例には全幅・全高を書く。</summary>
public readonly record struct ShotBox(double W, double H, double HalfW, double HalfH);

/// <summary>あるtickの自機ショット1発。</summary>
public sealed class PlayerShot
{
    public required int Slot { get; init; }
    public required double X { get; init; }
    public required double Y { get; init; }
    /// <summary>記録された<c>kind</c>そのまま。読めなければ<c>null</c>。</summary>
    public required uint? Kind { get; init; }
    /// <summary>記録された<c>state</c>。描くショットだけを返すので常に1（生存）。</summary>
    public required uint State { get; init; }
    /// <summary>当たり判定の大きさ。読めなければ<c>null</c>。</summary>
    public required ShotBox? Box { get; init; }
    /// <summary><see cref="Kind"/>を分けた値。<see cref="Kind"/>が<c>null</c>なら全部0。</summary>
    public required ShotKindParts Parts { get; init; }
}
