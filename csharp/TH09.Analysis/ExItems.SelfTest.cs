using System.Globalization;
using System.Runtime.CompilerServices;

namespace TH09.Analysis;

public static partial class ExItems
{
    /// <summary>Exの解析の自己検査。<c>null</c> = 合格、文字列 = 不合格の理由。合成した値と作成済みの表だけを使い、DBもゲームも使わない。</summary>
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ("Exのupdate fpの表が空でない（母数）", () =>
            UpdateFp.Count > 0 ? null : "0件。作成物を引けていない");
        yield return ("判定の形の表はupdate fpと同じ母数（全件ぶん出ている）", () =>
            Hitboxes.Count == UpdateFp.Count
                ? null : $"形{Hitboxes.Count}件 ≠ fp {UpdateFp.Count}件");
        yield return ("判定を持つfpが1つ以上ある（母数）", () =>
            Hitboxes.Values.Count(b => b is not null) > 0 ? null : "0件。12列のほどき方が壊れている");
        yield return ("正式名称・色・説明・ガード・鈴仙の半径・親の表が空でない（母数）", () =>
        {
            var empty = new List<string>();
            if (NamesJa.Count == 0) empty.Add("EX_NAME_JA");
            if (Colors.Count == 0) empty.Add("EX_COLORS");
            if (Notes.Count == 0) empty.Add("EX_NOTE");
            if (HitboxArmTable.Count == 0) empty.Add("EX_HITBOX_ARM");
            if (ReisenRadiusTable.Count == 0) empty.Add("ex_reisen_radius");
            if (ParentTypes.Count == 0) empty.Add("EX_PARENT_TYPES");
            return empty.Count == 0 ? null : "0件の表: " + string.Join(",", empty);
        });

        yield return ("表に無いfpはex_typeも形もnull（未知のtype）", () =>
        {
            var p = KindParts(0xDEADBEEFu);
            if (p.ExType is not null) return "知らないfpにtypeを付けている";
            if (p.Hitbox is not null) return "知らないfpに形を付けている";
            return p.Raw == 0xDEADBEEFu ? null : "生値を残していない";
        });
        yield return ("『表に無い』と『判定を持たない』が形として分かれる", () =>
        {
            var noBox = UpdateFp.Keys.FirstOrDefault(fp => Hitboxes[fp] is null);
            if (noBox == 0) return "判定を持たないfpが1つも無い（表のほどき方が壊れている）";
            bool known = Hitboxes.TryGetValue(noBox, out var b) && b is null;
            bool unknown = !Hitboxes.TryGetValue(0xDEADBEEFu, out _);
            return known && unknown ? null : "2つが同じ答えになっている";
        });
        yield return ("ガードの外の鈴仙の半径はnull（0を返さない）", () =>
        {
            var lo = ReisenRadiusTable.Keys.Min();
            if (ReisenRadius(lo - 1) is not null) return "ガードの下の外で半径が出た";
            if (ReisenRadius(ReisenRadiusTable.Keys.Max() + 1) is not null) return "ガードの上の外で半径が出た";
            return ReisenRadius(lo) is not null ? null : "ガードの中で半径が出ない";
        });
        yield return ("ガードの無いtypeにはガードを掛けない（0に倒さない）", () =>
            HitboxArm(null) is null && HitboxArm(0x7F) is null ? null : "知らないtypeにガードが付いた");
        yield return ("ex_timer_innerは負にもなる（0で止めない）", () =>
            TimerInner(0) == -1 && TimerInner(null) is null ? null : "0で止めている");

        yield return ("gateはinnerで比べる（記録の値で上限+1のtickは出て、+2は出ない）", () =>
        {
            var box = FirstBox(b => b.Kind == "circle" && b.GateHi is not null && b.Trail is null);
            if (box is null) return "gateを持つ円のtypeが表に無い";
            var hi = (uint)box.Value.Box.GateHi!.Value;
            ExShape? Shape(uint t) => ShapeCore(box.Value.Box, box.Value.Type, 0, 0, t, box.Value.Box.R ?? 16.0,
                inFlight: false, still: true, xStill: true, burstPhase: BurstFirst, trailAt: null);
            if (box.Value.Box.Formula == "reisen" && ReisenRadius(TimerInner(hi + 1)) is null)
                return "鈴仙の半径が上限で引けない";
            if (Shape(hi + 1) is null) return $"記録t={hi + 1}で判定が消えた";
            return Shape(hi + 2) is null ? null : $"記録t={hi + 2}でも判定が出た";
        });
        yield return ("発生の最初のtickは位置が未記入（数え直しの0は未記入ではない）", () =>
        {
            int slot = AnalysisTables.CoordBaseEx;
            uint[] st = [0, 1, 1, 1], tm = [9, 0, 1, 0];
            if (!PositionUnwrittenCore(slot, st, tm, 1)) return "空きの次の0が未記入にならない";
            if (PositionUnwrittenCore(slot, st, tm, 2)) return "ex_timer=1が未記入になった";
            return PositionUnwrittenCore(slot, st, tm, 3) ? "生き続けている間の0が未記入になった" : null;
        });
        yield return ("軌跡は撃った側が合うtickだけ残す（枠の使い回しで相手の分を混ぜない）", () =>
        {
            TrailPoint?[] Make() => [new(1, 1), new(2, 2), new(3, 3), new(4, 4)];
            var trail = Make();
            if (!KeepSideCore(trail, [1, 1, 0, 0], 1)) return "合うtickがあるのにfalse";
            if (trail[0] is null || trail[1] is null) return "合うtickを消した";
            if (trail[2] is not null || trail[3] is not null) return "相手のサイドのtickが残った";
            return KeepSideCore(Make(), [0, 0, 0, 0], 1) ? "合うtickが無いのにtrue" : null;
        });

        yield return ("飛行中は判定が無い（十字になる）", () =>
        {
            var box = FirstBox(b => b.Kind == "circle" && b.R is not null && b.Trail is null
                                    && !b.Still && !b.NotMovingX && b.GateLo is null);
            if (box is null) return "素直な円のtypeが表に無い";
            return ShapeCore(box.Value.Box, box.Value.Type, 0, 0, 200, null,
                             inFlight: true, still: false, xStill: false,
                             burstPhase: BurstNone, trailAt: null) is null
                   ? null : "飛行中に判定が出た";
        });
        yield return ("ガードより前は判定が無い / ガードから先は出る", () =>
        {
            var t = ArmedType();
            if (t is null) return "ガードを持つtypeが表に無い";
            var (fp, exType, arm) = t.Value;
            var box = Hitboxes[fp];
            // 比べるのは記録から1を引いた値なので記録がarmのtickにはまだ判定がない
            var before = ShapeCore(box, exType, 0, 0, (uint)arm, box!.R, false, false, false, BurstNone, null);
            var after = ShapeCore(box, exType, 0, 0, (uint)(arm + 1), box.R, false, false, false, BurstNone, null);
            if (before is not null) return "記録t=arm（inner=arm-1）で判定が出た（位相が1ずれている）";
            return after is not null ? null : "記録t=arm+1 でも判定が出ない";
        });
        yield return ("鈴仙の円はinnerの半径で出る（記録の値では出ない）", () =>
        {
            var box = FirstBox(b => b.Formula == "reisen");
            if (box is null) return "鈴仙が表に無い";
            const uint rec = 10;
            var sh = ShapeCore(box.Value.Box, box.Value.Type, 0, 0, rec, null,
                               inFlight: false, still: true, xStill: false,
                               burstPhase: BurstFirst, trailAt: null);
            if (sh?.Circles is null || sh.Circles.Count != 1) return "円が1つ出ない";
            double got = sh.Circles[0].R;
            if (got != ReisenRadius(TimerInner(rec))) return $"半径{got}がinnerの値と違う";
            return got != ReisenRadius(rec) ? null : "記録の値の半径になっている（1段大きい）";
        });
        yield return ("止まっている区間が2本目（後始末）なら判定は無い / 判別不能も描かない", () =>
        {
            var box = FirstBox(b => b.Formula == "reisen");
            if (box is null) return "鈴仙が表に無い";
            const uint rec = 10;
            ExShape? Try(int phase) => ShapeCore(box.Value.Box, box.Value.Type, 0, 0, rec, null,
                                                 inFlight: false, still: true, xStill: false,
                                                 burstPhase: phase, trailAt: null);
            // ほかの条件は満たしたまま区分だけを変える
            if (Try(BurstFirst) is null) return "炸裂（FIRST）で判定が出ない";
            if (Try(BurstLater) is not null) return "後始末（state 3）に判定が出た（成長を2回描く）";
            return Try(BurstUnknown) is null ? null : "判別できない区間を描いた（推測している）";
        });
        yield return ("AABBは（中心, 中心, 全幅, 全高）で返る", () =>
        {
            var box = FirstBox(b => b.Kind == "aabb");
            if (box is null) return "AABBのtypeが表に無い";
            var sh = ShapeCore(box.Value.Box, null, 3.0, 4.0, 100, null,
                               false, false, xStill: true, BurstNone, null);
            if (sh?.Rect is null) return "矩形が出ない";
            // 飛んでいる途中（xが動く）は判定がない。xStillだけを変える
            if (ShapeCore(box.Value.Box, null, 3.0, 4.0, 100, null,
                          false, false, xStill: false, BurstNone, null) is not null)
                return "xが動いている間（弧）に矩形が出た";
            var r = sh.Rect.Value;
            return r.X == 3.0 && r.Y == 4.0 && r.W == box.Value.Box.W && r.H == box.Value.Box.H
                   ? null : $"矩形が{r}";
        });
        yield return ("LandedXCore: 飛んでいなければ盤内のxで真、盤の外・飛行中は偽", () =>
        {
            double inX = (BoardGeometry.FieldX0 + BoardGeometry.FieldX1) / 2.0;   // 盤面の中央
            if (!LandedXCore(inFlight: false, x: inX)) return "盤内のxなのにfalse";
            if (LandedXCore(inFlight: true, x: inX)) return "飛行中なのにtrue（先に弾いていない）";
            if (LandedXCore(inFlight: false, x: BoardGeometry.FieldX1 + 1.0))
                return "盤の外のxなのにtrue（yは見ないはずだがxは見るはず）";
            // 盤面の端の値も中に含む
            if (!LandedXCore(inFlight: false, x: BoardGeometry.FieldX0))
                return "FieldX0ちょうどがfalse（境界を含んでいない）";
            return LandedXCore(inFlight: false, x: BoardGeometry.FieldX1) ? null : "FieldX1ちょうどがfalse";
        });
        yield return ("LandedXCore: yは見ない（実測でyを足すと正しいものまで弾く）", () =>
        {
            // 着弾した直後の氷柱はyがほぼ0で盤面の上端（FieldY0 = 16）より上にある。yを条件に入れると判定が消えるので引数が増えていないかを見る
            var m = typeof(ExItems).GetMethod(nameof(LandedXCore));
            return m!.GetParameters().Length == 2 ? null : $"引数が{m.GetParameters().Length}個（yが増えている）";
        });
        yield return ("否定: 誤った実装（＝前後差のComputeStill）だと被弾窓の頭（tick 0）が必ず「動いている」に倒れる", () =>
        {
            // 前のtickと比べる誤った実装。ComputeStillは2番目のtickから計算するので先頭はいつもfalseになる
            var marks = new[] { TickStep, TickStep, TickStep };
            var xs = new[] { F(0f), F(0f), F(0f) };
            var legacy = ComputeStill(3, marks, xs, xs);
            if (legacy[0]) return "以前の実装でもtick 0がtrueになった（否定テストが効いていない）";
            // LandedXCoreは前のtickを使わない
            return LandedXCore(inFlight: false, x: 0.0) ? null : "本番の実装でも被弾窓の頭（tick 0相当）で判定が出ない";
        });
        yield return ("咲夜の子は段ぶんの円が出る / 1つも遡れなければnull", () =>
        {
            var box = FirstBox(b => b.Trail is not null && b.Trail.Count > 0);
            if (box is null) return "トレイルを持つtypeが表に無い";
            int arm = HitboxArm(box.Value.Type) ?? 0;
            uint t = (uint)(arm + 1);
            var all = ShapeCore(box.Value.Box, box.Value.Type, 0, 0, t, box.Value.Box.R,
                                false, false, false, BurstNone, back => (back * 1.0, 0.0));
            if (all?.Circles is null || all.Circles.Count != box.Value.Box.Trail!.Count)
                return $"円が{all?.Circles?.Count}個（段は{box.Value.Box.Trail!.Count}個）";
            var none = ShapeCore(box.Value.Box, box.Value.Type, 0, 0, t, box.Value.Box.R,
                                 false, false, false, BurstNone, _ => null);
            return none is null ? null : "1つも遡れないのに形が出た";
        });

        // Centerを見ずに記録した位置へ円を置いていないか
        yield return ("Center=next_tick の枠は、渡した中心ではなくcenterAtの位置に円を置く", () =>
        {
            var box = FirstBox(b => b.Center is not null);
            if (box is null) return "Centerを持つtypeが表に無い";
            if (box.Value.Box.Center != "next_tick") return $"知らないCenter: {box.Value.Box.Center}";
            uint t = (uint)((HitboxArm(box.Value.Type) ?? 0) + 1);
            // 渡す中心（7, 9）とcenterAtが返す位置（41, 43）を別の値にする
            var got = ShapeCore(box.Value.Box, box.Value.Type, 7.0, 9.0, t, box.Value.Box.R,
                                false, false, false, BurstNone, null, () => (41.0, 43.0));
            if (got?.Circles is null || got.Circles.Count != 1) return $"円が{got?.Circles?.Count}個";
            var (cx, cy, _) = got.Circles[0];
            if (Math.Abs(cx - 41.0) > 1e-9 || Math.Abs(cy - 43.0) > 1e-9)
                return $"中心が ({cx}, {cy})（(41, 43) のはずです。記録位置は (7, 9)）";
            var none = ShapeCore(box.Value.Box, box.Value.Type, 7.0, 9.0, t, box.Value.Box.R,
                                 false, false, false, BurstNone, null, () => null);
            return none is null ? null : "中心を出せないのに形が出た";
        });
        yield return ("Centerを持たない枠は、渡した中心のまま", () =>
        {
            var box = FirstBox(b => b.Center is null && b.Kind == "circle"
                                    && b.R is not null && b.Trail is null && !b.Still);
            if (box is null) return "Center無しの単純な円のtypeが表に無い";
            uint t = (uint)((HitboxArm(box.Value.Type) ?? 0) + 1);
            // centerAtを渡してもCenterがない種類では使わない
            var got = ShapeCore(box.Value.Box, box.Value.Type, 7.0, 9.0, t, box.Value.Box.R,
                                false, false, false, BurstNone, null, () => (41.0, 43.0));
            if (got?.Circles is null || got.Circles.Count != 1) return $"円が{got?.Circles?.Count}個";
            var (cx, cy, _) = got.Circles[0];
            return Math.Abs(cx - 7.0) < 1e-9 && Math.Abs(cy - 9.0) < 1e-9
                ? null : $"中心が ({cx}, {cy})（(7, 9) のはず）";
        });

        yield return ("合成: 凍結したtickでは段が進まない", () =>
        {
            // 記録したex_timerは0, 1, 1, 2, 3。tick 2で1フレーム凍結する
            var fz = ComputeFrozen(5, AnalysisTables.CoordBaseEx, [1, 1, 1, 1, 1], [0, 1, 1, 2, 3]);
            if (fz.Marks[2] != TickFrozen) return $"tick2が{fz.Marks[2]}（FROZENのはず）";
            if (fz.Steps[4] != 3) return $"段が{fz.Steps[4]}（3のはずです。凍結ぶんが詰まっていません）";
            return fz.LifeHead[4] == 0 ? null : $"一生の頭が{fz.LifeHead[4]}";
        });
        yield return ("合成: ex_timerが飛んだらBREAK（一生を数え直す）", () =>
        {
            var fz = ComputeFrozen(4, AnalysisTables.CoordBaseEx, [1, 1, 1, 1], [1, 2, 0, 1]);
            if (fz.Marks[2] != TickBreak) return $"tick2が{fz.Marks[2]}（BREAKのはず）";
            return fz.LifeHead[3] == 2 ? null : $"一生の頭が{fz.LifeHead[3]}（2のはず）";
        });
        yield return ("遡り切れなければnull（被弾窓の頭に張り付けない）", () =>
        {
            var fz = ComputeFrozen(4, AnalysisTables.CoordBaseEx, [1, 1, 1, 1], [1, 2, 3, 4]);
            if (TrailTickCore(fz, 3, 0) != 3) return "0段前がそのtickでない";
            if (TrailTickCore(fz, 3, 2) != 1) return "2段前が合わない";
            return TrailTickCore(fz, 3, 99) is null ? null : "遡り切れないのにtickを返した";
        });

        yield return ("凍結中は直前の判定を持ち越す（消さない）", () =>
        {
            int[] marks = [TickBreak, TickStep, TickFrozen, TickStep];
            uint[] xs = [F(1f), F(1f), F(1f), F(1f)];
            uint[] ys = [F(2f), F(2f), F(2f), F(2f)];
            var still = ComputeStill(4, marks, xs, ys);
            if (!still[1]) return "止まっているのにfalse";
            return still[2] ? null : "凍結のtickで判定が消えた（持ち越していない）";
        });
        yield return ("合成: 止まった区間が2本あれば1本目が炸裂・2本目が後始末", () =>
        {
            // 止まる → 動く → 止まる。枠はずっと空かない
            bool[] still = [false, true, true, false, true, true];
            uint[] xs = [F(0f), F(0f), F(0f), F(9f), F(9f), F(9f)];
            uint[] ys = [F(0f), F(0f), F(0f), F(0f), F(0f), F(0f)];
            var b = ComputeBurst(6, AnalysisTables.CoordBaseEx, [1, 1, 1, 1, 1, 1], still, xs, ys);
            if (b[1] != BurstFirst) return $"1本目が{b[1]}（FIRSTのはず）";
            return b[4] == BurstLater ? null : $"2本目が{b[4]}（LATERのはず）";
        });
        yield return ("両端が切れている区間はUNKNOWN（描かない）", () =>
        {
            bool[] still = [true, true, true];
            uint[] xs = [F(0f), F(0f), F(0f)];
            var b = ComputeBurst(3, AnalysisTables.CoordBaseEx, [1, 1, 1], still, xs, xs);
            return b[0] == BurstUnknown ? null : $"{b[0]}（UNKNOWNのはず）";
        });

        yield return ("kind / ex_timer / ex_sideのどれかが無い被弾窓は全部『不明』（無補正）", () =>
        {
            var f = ComputeScreenFlags(3, AnalysisTables.CoordBaseEx, [1, 1, 1], null, [1, 2, 3], [0, 0, 0], null);
            return f.All(v => v is null) ? null : "列が無いのに座標系を決めた";
        });
        yield return ("一生ずっと画面座標のtypeは全部『画面』（魔理沙・咲夜の親）", () =>
        {
            var fp = UpdateFp.FirstOrDefault(kv => kv.Value.Name == "marisa").Key;
            if (fp == 0) return "marisaが表に無い";
            var f = ComputeScreenFlags(3, AnalysisTables.CoordBaseEx, [1, 1, 1],
                                       [fp, fp, fp], [1, 2, 3], [0, 0, 0], null);
            return f.All(v => v == true) ? null : "画面座標に倒れていない";
        });

        // ここからは誤った実装を検査の中に作り、その実装では結果が違うことを先にチェックする
        yield return ("否定①: 生のex_timerを使う誤った実装なら鈴仙の円が1段大きい", () =>
        {
            const uint rec = 10;                              // 記録されたex_timer
            var legacy = ReisenRadius(rec);                   // TimerInnerを通さない実装
            var now = ReisenRadius(TimerInner(rec));
            if (legacy is null || now is null) return "どちらかが引けない（標本の選び方が悪い）";
            return legacy.Value > now.Value ? null
                 : $"誤った実装{legacy}が本番の実装{now}より大きくない（否定テストの意味が無い）";
        });
        yield return ("否定②: ガードを掛けない誤った実装なら飛行中の鈴仙に判定が出る", () =>
        {
            var box = FirstBox(b => b.Formula == "reisen");
            if (box is null) return "鈴仙が表に無い";
            uint t = (uint)(box.Value.Box.GateLo!.Value + 5);   // 判定のある時間の中。飛んでいる途中にも通る値
            // 判定のある時間だけを見て、止まっているかを見ない実装
            bool legacyDraws = t >= box.Value.Box.GateLo!.Value && t <= box.Value.Box.GateHi!.Value
                               && ReisenRadius(TimerInner(t)) is not null;
            if (!legacyDraws) return "誤った実装が落ちません（再現が間違っています。否定テストの意味がありません）";
            // 区分は炸裂にしておく。BurstNoneだと区分の条件で判定がなくなり、止まっているかの条件が壊れていても合格してしまう
            var now = ShapeCore(box.Value.Box, box.Value.Type, 0, 0, t, null,
                                inFlight: false, still: false, xStill: false,
                                burstPhase: BurstFirst, trailAt: null);
            return now is null ? null : "本番の実装でも飛行中（止まっていない）に判定が出た";
        });
        yield return ("否定③: typeを見ずにex_variantを読む誤った実装なら幽香以外に変種が付く", () =>
        {
            var yuuka = UpdateFp.FirstOrDefault(kv => Hitboxes[kv.Key]?.RByVariant is not null).Key;
            var other = UpdateFp.FirstOrDefault(kv => Hitboxes[kv.Key]?.RByVariant is null
                                                     && Hitboxes[kv.Key]?.R is not null).Key;
            if (yuuka == 0 || other == 0) return "標本になるtypeが表に無い";
            const uint word = 3;
            int legacy = (int)(word & AnalysisTables.ExVariantMask);   // 種類を見ない実装
            if (legacy != 3) return "誤った実装が落ちない（再現が間違っている）";
            if (VariantOf(other, word) is not null) return "幽香以外に変種が付いた";
            return VariantOf(yuuka, word) == 3 ? null : "幽香で変種が取れない";
        });
        yield return ("否定④: 生のtickで遡る誤った実装なら凍結を跨いだ円が違う位置を掴む", () =>
        {
            // 記録したex_timerは1, 2, 2, 2, 3。途中で2フレーム凍結する
            var fz = ComputeFrozen(5, AnalysisTables.CoordBaseEx, [1, 1, 1, 1, 1], [1, 2, 2, 2, 3]);
            int legacy = 4 - 2;                                // tickの数で2つ戻る実装
            var now = TrailTickCore(fz, 4, 2);
            if (now is null) return "段で遡れない（合成が悪い）";
            return now.Value != legacy ? null
                 : $"誤った実装と本番の実装が同じtick {legacy}（凍結を跨いでいません。否定テストの意味がありません）";
        });

        yield return ("否定⑤: 画面座標のtypeを盤内座標のまま出す誤った実装ならx=632 が盤に出る", () =>
        {
            // 魔理沙（type 2）と咲夜の親（type 3）はいつも画面座標なので直さないと±136の盤面にx = 632で出る
            var fps = UpdateFp.Where(kv => ScreenXyExTypes.Contains(kv.Value.ExType))
                              .Select(kv => kv.Key).ToList();
            if (fps.Count == 0) return "画面座標のtypeが表に無い";
            const float sx = 632f;              // 記録に出たxの上限
            foreach (var fp in fps)
            {
                uint[] st = [1, 1, 1], kd = [fp, fp, fp], tm = [1, 2, 3], sd = [0, 0, 0];
                uint[] xs = [F(sx), F(sx), F(sx)], ys = [F(20f), F(20f), F(20f)];
                var screen = ComputeScreenFlags(3, AnalysisTables.CoordBaseEx, st, kd, tm, sd, xs);
                // 座標を直さない実装
                double legacy = CoordRing.UnpackF32(xs[1]);
                if (Math.Abs(legacy) <= AnalysisTables.ExBoardXLimit)
                    return "誤った実装が落ちません（標本のxが盤に収まっています。否定テストの意味がありません）";
                if (screen[1] != true) return $"fp 0x{fp:X8}を画面座標と見ていない";
                var (bx, _) = BoardXyCore(screen, sd, 1, legacy, 20.0);
                if (bx is null) return "補正が位置を捨てた";
                if (Math.Abs(bx.Value) > AnalysisTables.ExBoardXLimit)
                    return $"fp 0x{fp:X8}がx={bx} のまま盤に出た（2026-08-10の不具合）";
            }
            return null;
        });
        yield return ("否定⑥: boss presetの空を『ボス由来でない』に倒す誤った実装なら鈴仙を取り違える", () =>
        {
            var blank = BossBirthTimer.Where(kv => kv.Value is null).Select(kv => kv.Key).ToList();
            if (blank.Count == 0) return "presetが空の行が表に無い（鈴仙の行が消えている）";
            uint fp = blank[0];
            // 誤った実装: 出現したtickの値が空欄（区別できない種類）でも0とみなし、「分からない」を返さない
            bool LegacyFromBoss(uint kind, uint birthTimer, int bossType)
            {
                int preset = BossBirthTimer.TryGetValue(kind, out var v) ? v ?? 0 : 0;
                return birthTimer == (uint)preset && bossType == AnalysisTables.BossTypeBoss;
            }
            // 鈴仙のExが出現したtickのex_timerは、ボスの攻撃で出たものもキャラのExも1（記録ではすべて1）。この値ではどちらか区別できない
            if (LegacyFromBoss(fp, 1, AnalysisTables.BossTypeBoss) != false)
                return "誤った実装が落ちません（再現が間違っています。否定テストの意味がありません）";
            // 誤った実装はfalse（キャラのEx）と答える。正しい結果はnull（分からない）
            var now = BornFromBoss(fp, 1, AnalysisTables.BossTypeBoss);
            return now is null ? null : $"本番の実装も{now}と答えた（割れないものを言い切っている）";
        });

        yield return ("座標系の表の母数（原点 / 画面type / 盤内type / 飛行の長さ）", () =>
        {
            var zero = new List<string>();
            if (ScreenOrigin.Count == 0) zero.Add("SCREEN_ORIGIN");
            if (ScreenXyExTypes.Count == 0) zero.Add("SCREEN_XY_EX_TYPES");
            if (BoardXyExTypes.Count == 0) zero.Add("BOARD_XY_EX_TYPES");
            if (ExFlightFrames.Count == 0) zero.Add("EX_FLIGHT_FRAMES");
            if (zero.Count > 0) return "0件の表: " + string.Join(",", zero);
            // 片方のサイドの原点しかないともう片方のサイドのExの座標を直せない
            if (!ScreenOrigin.ContainsKey(1) || !ScreenOrigin.ContainsKey(2))
                return "盤の側1 / 2の原点が揃っていない: " + string.Join(",", ScreenOrigin.Keys);
            return AnalysisTables.ExFlightFramesDefault > 0 ? null : "飛行の既定の長さが0";
        });
        yield return ("ボスの誕生presetの母数と、presetが空の行が在ること", () =>
        {
            if (BossBirthTimer.Count == 0) return "0件。作成物を引けていない";
            int blank = BossBirthTimer.Count(kv => kv.Value is null);
            // 鈴仙はボスの攻撃でも出るが出現したtickのex_timerがキャラのExと同じ1なので空にしてある。埋めてはいけない
            if (blank == 0) return "presetが空の行が1つも無い（鈴仙の行を埋めていないか）";
            return BossBirthTimer.Count - blank > 0 ? null : "presetが全部空（突き合わせられない）";
        });
        yield return ("Exの3列が正しい列名になる（並びを取り違えると値が黙って入れ替わる）", () =>
        {
            if (ExSuffixes.Length <= SuffixVariantIdx)
                return $"接尾辞が{ExSuffixes.Length}本（timer / side / variantが要る）";
            int slot = AnalysisTables.CoordBaseEx;
            var b = CoordRing.BaseName(slot);
            // 期待する列名は表を使わずに書く。表から作ると必ず一致してしまう。取り違えても実在する列なので例外にならず、値だけが入れ替わる
            if (ColTimer(slot) != b + "_timer") return $"timerの列名が{ColTimer(slot)}";
            if (ColSide(slot) != b + "_side") return $"sideの列名が{ColSide(slot)}";
            if (ColVariant(slot) != b + "_variant") return $"variantの列名が{ColVariant(slot)}";
            // 同じ列を2回使っていないか
            return new HashSet<string> { ColTimer(slot), ColSide(slot), ColVariant(slot) }.Count == 3
                ? null : "3列が別の名前になっていない";
        });

        yield return ("ボス由来は3値（表に無いfpはnull / 表に無いキャラはfalse）", () =>
        {
            if (BornFromBoss(0xDEADBEEFu, 91, AnalysisTables.BossTypeBoss) is not null)
                return "未知のfpに答えを出した";
            var notBoss = UpdateFp.Keys.FirstOrDefault(fp => !BossBirthTimer.ContainsKey(fp));
            if (notBoss == 0) return "ボスがExを置かないfpが表に無い";
            if (BornFromBoss(notBoss, 91, AnalysisTables.BossTypeBoss) != false)
                return "誕生タイマーの表に無いfpをfalseと言えていない";
            var withPreset = BossBirthTimer.First(kv => kv.Value is not null);
            uint p = (uint)withPreset.Value!.Value;
            if (BornFromBoss(withPreset.Key, p, AnalysisTables.BossTypeBoss) != true)
                return "presetちょうど ＋ boss_type 3をtrueと言えていない";
            // ex_timerは「以上」ではなく一致で比べる
            if (BornFromBoss(withPreset.Key, p + 1, AnalysisTables.BossTypeBoss) != false)
                return "presetより大きい誕生timerを拾った（`>=` になっている）";
            if (BornFromBoss(withPreset.Key, p, AnalysisTables.BossTypeBoss + 1) != false)
                return "boss_typeを見ていない";
            return BornFromBoss(withPreset.Key, null, 3) is null
                && BornFromBoss(withPreset.Key, p, null) is null
                ? null : "読めない語をfalseに倒している";
        });

        yield return ("合成: 鈴仙はpresetの処理フローでは割れない（BornFromBossはいまもnull）", () =>
        {
            // 鈴仙はReisenBossGroupで調べるのでBornFromBossの結果はnullのままでよい
            return BornFromBoss(AnalysisTables.ExReisenUpdateFp, 1, AnalysisTables.BossTypeBoss) is null
                ? null : "presetの処理フローが鈴仙を言い切ってしまっている";
        });
        yield return ("合成: ちょうど1個 ＝ キャラのEx（false）", () =>
        {
            var one = new List<(uint X, uint Y)> { (100u, 200u) };
            return ReisenBossGroup(one) == false ? null : "1個をfalseと言えていない";
        });
        yield return ("合成: ちょうど3個・座標が完全一致 ＝ ボスの3way（true）", () =>
        {
            var three = new List<(uint X, uint Y)> { (100u, 200u), (100u, 200u), (100u, 200u) };
            return ReisenBossGroup(three) == true ? null : "3個・一致をtrueと言えていない";
        });
        yield return ("合成: 2個だけ・4個・3個だが座標が1つずれる ＝ null（押し切らない）", () =>
        {
            var two = new List<(uint X, uint Y)> { (100u, 200u), (100u, 200u) };
            if (ReisenBossGroup(two) is not null) return "2個を言い切ってしまっている";
            var four = new List<(uint X, uint Y)>
                { (100u, 200u), (100u, 200u), (100u, 200u), (100u, 200u) };
            if (ReisenBossGroup(four) is not null) return "4個を言い切ってしまっている";
            // 1個だけyが1違う
            var mismatched = new List<(uint X, uint Y)> { (100u, 200u), (100u, 200u), (100u, 201u) };
            return ReisenBossGroup(mismatched) is null
                ? null : "座標が1つずれてもtrueと言えてしまっている";
        });
        yield return ("否定: 個数を見ず座標一致だけで判定する誤った実装なら、2個一致をtrueと言ってしまう", () =>
        {
            // 個数を見ず、座標が同じかだけで決める実装
            bool? LegacyGroup(IReadOnlyList<(uint X, uint Y)> g) =>
                g.Count >= 2 && g.All(p => p == g[0]);
            var two = new List<(uint X, uint Y)> { (100u, 200u), (100u, 200u) };
            if (LegacyGroup(two) != true) return "誤った実装が落ちません（再現が間違っています。否定テストの意味がありません）";
            return ReisenBossGroup(two) is null
                ? null : "本番の実装も2個一致を言い切ってしまっている（個数を見ていない）";
        });

        yield return ("合成: 種類番号の記録があれば被弾窓より前に出たExもボスの攻撃かが決まる", () =>
        {
            // 調べるのはtick 1。Exは被弾窓の先頭からいるので出現したtickが分からず推定では必ずnullになる
            foreach (var (type, want) in new (int, bool)[]
                     { (0x00, false), (0x01, true), (0x05, false), (0x0A, true), (0x0E, false), (0x16, true),
                       (0x10, false), (0x17, true), (0x12, false), (0x18, true), (0x06, false), (0x0B, true),
                       (0x0C, true), (0x07, false), (0x08, false), (0x09, false) })
            {
                var w = ExWindow(AnalysisTables.ExReisenUpdateFp, (uint)(type + 1) << 16);
                if (FromBoss(w, AnalysisTables.CoordBaseEx, 1, 1) is not bool got) return $"type 0x{type:X2}がnull";
                if (got != want) return $"type 0x{type:X2}が{got}";
            }
            return null;
        });
        yield return ("合成: 種類番号の記録がなければ今までの推定のまま（先頭から続くExはnull）", () =>
        {
            var w = ExWindow(AnalysisTables.ExReisenUpdateFp, 3u);
            return FromBoss(w, AnalysisTables.CoordBaseEx, 1, 1) is null ? null : "記録がないのに言い切った";
        });
        yield return ("合成: 枠が空いているtickは種類番号があってもnull", () =>
        {
            var w = ExWindow(AnalysisTables.ExReisenUpdateFp, 2u << 16, aliveTo: 0);
            return FromBoss(w, AnalysisTables.CoordBaseEx, 1, 1) is null ? null : "空き枠に答えを出した";
        });
        yield return ("種類番号と変種が互いに混ざらない（番号0は「記録なし」と別）", () =>
        {
            var yuuka = UpdateFp.First(kv => Hitboxes[kv.Key]?.RByVariant is not null).Key;
            uint word = (0x11u + 1) << 16 | 3u;
            if (VariantOf(yuuka, word) != 3) return $"変種が{VariantOf(yuuka, word)}（3の想定）";
            if (SpawnTypeOf(word) != 0x11) return $"番号が{SpawnTypeOf(word)}（0x11の想定）";
            if (SpawnTypeOf(1u << 16) != 0) return "番号0（霊夢のEx）が取れない";
            return SpawnTypeOf(3u) is null && SpawnTypeOf(null) is null ? null : "記録がないのに番号が出た";
        });

        yield return ($"母数: Ex枠自体がC2/C3の設置物と分かるtypeの表が0行でない（{CardLevelTypeCount} type）", () =>
            CardLevelTypeCount > 0 ? null : "0件。作成物の表を引けていない");
        yield return ("合成: type 7はC2（レベル2）、type 8・9はC3（レベル3）", () =>
        {
            var c2Types = CardLevelTable.Where(kv => kv.Value == 2).Select(kv => kv.Key).ToList();
            var c3Types = CardLevelTable.Where(kv => kv.Value == 3).Select(kv => kv.Key).ToList();
            if (c2Types.Count != 1) return $"C2（レベル2）のtypeが{c2Types.Count}件（1件の想定）";
            if (c3Types.Count != 2) return $"C3（レベル3）のtypeが{c3Types.Count}件（2件の想定。2個spawnするので）";
            if (CardLevelOf(c2Types[0]) != 2) return "CardLevelOfがC2を2と言わない";
            return c3Types.All(t => CardLevelOf(t) == 3) ? null : "CardLevelOfがC3を3と言わない";
        });
        yield return ("合成: ボスの設置物（type 0x0B/0x0C）はここに乗らない（BornFromBossが別に見分ける）", () =>
        {
            // ボスの攻撃で出る種類とC2・C3の設置物の種類が重なっていないか
            var bossTypes = BossBirthTimer.Keys
                .Where(fp => UpdateFp.ContainsKey(fp))
                .Select(fp => UpdateFp[fp].ExType).ToList();
            if (bossTypes.Count == 0) return "ボス由来のtypeが表に無い（母数が足りない）";
            foreach (var t in bossTypes)
                if (CardLevelOf(t) is not null) return $"ボスのtype {t:X}がCardLevelOfに乗った（役割が混ざった）";
            return null;
        });
        yield return ("否定: 表に無いtype（未知）はCardLevelOfがnull（推測で付けない）", () =>
        {
            int unknown = 0;
            while (CardLevelTable.ContainsKey(unknown)) unknown++;
            return CardLevelOf(unknown) is null && CardLevelOf(null) is null
                ? null : "未知のtype / nullにレベルが付いた";
        });
    }

    private static (ExHitbox Box, int? Type)? FirstBox(Func<ExHitbox, bool> pred)
    {
        foreach (var (fp, box) in Hitboxes)
            if (box is not null && pred(box))
                return (box, UpdateFp.TryGetValue(fp, out var e) ? e.ExType : null);
        return null;
    }

    /// <summary>先頭のEx枠に1個だけExがいる3tickの被弾窓。Exは先頭のtickから<paramref name="aliveTo"/>までいる。</summary>
    private static Window ExWindow(uint fp, uint variantWord, int aliveTo = 2)
    {
        const int n = 3;
        int slot = AnalysisTables.CoordBaseEx;
        var meta = new WindowMeta
        {
            SessionId = 1, WindowNo = 1, FirstSeq = 1000, FirstFrame = null,
            TickCount = n, SlotCount = CoordRing.SlotCount, Quant = "synth", Hits = [], LostTicks = 0,
        };
        uint[] Fill(uint v) => Enumerable.Repeat(v, n).ToArray();
        var raw = new Dictionary<string, uint[]>(StringComparer.Ordinal)
        {
            [CoordRing.ColState(slot)] = Enumerable.Range(0, n).Select(i => i <= aliveTo ? 1u : 0u).ToArray(),
            [CoordRing.ColKind(slot)] = Fill(fp),
            [ColTimer(slot)] = [5u, 6u, 7u],
            [ColSide(slot)] = Fill(1u),
            [ColVariant(slot)] = Fill(variantWord),
        };
        return new Window(meta, new WindowColumns(raw), MainColumns.Empty, MainColumns.Empty);
    }

    private static (uint Fp, int ExType, int Arm)? ArmedType()
    {
        foreach (var (fp, ent) in UpdateFp)
        {
            if (Hitboxes[fp] is not { } box || box.Kind != "circle" || box.R is null) continue;
            if (box.Still || box.NotMovingX || box.Trail is not null || box.GateLo is not null) continue;
            if (HitboxArmTable.TryGetValue(ent.ExType, out var arm)) return (fp, ent.ExType, arm);
        }
        return null;
    }

    private static uint F(float v) => BitConverter.SingleToUInt32Bits(v);
}
