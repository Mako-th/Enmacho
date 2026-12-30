using System.Runtime.CompilerServices;
using TH09.Generated;

namespace TH09.Analysis;

public static partial class HitCandidates
{
    /// <summary>当たったものと軌跡の自己検査。合成データだけを使う。<c>null</c>なら合格、文字列なら失敗の理由。</summary>
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ($"母数: 語の表が0行でない（種別{HitTypeJaCount} / 理由{WhyJaCount}"
                      + $" / 敵の幾何{EnemyHowJaCount} / 敵の確定{EnemyIdentifyHowJaCount}"
                      + $" / Ex {ExHowJaCount}）", () =>
        {
            // 0件なら表を読めていない
            if (HitTypeJaCount == 0) return "種別の語が0行";
            if (WhyJaCount == 0) return "理由の文が0行";
            if (EnemyHowJaCount == 0) return "敵の幾何の文が0行";
            if (EnemyIdentifyHowJaCount == 0) return "敵の確定の文が0行";
            return ExHowJaCount == 0 ? "Exの確定の文が0行です（Exの表があるはずです）" : null;
        });

        yield return ("母数: 理由の表に出る鍵が、C# 側の名前とちょうど一致する（片方が古くならないように）", () =>
        {
            var here = new HashSet<string>(
                new[] { WhyResolved, WhyNoExSlots, WhyEnemyNotFound, WhyNoPlayerSide,
                        WhyExNotPorted, WhyLaserNotFound, WhyBulletNoPtr, WhyUnknownType },
                StringComparer.Ordinal);
            var fromTable = new HashSet<string>(WhyJaMap.Keys, StringComparer.Ordinal);
            var missing = fromTable.Except(here).ToList();
            var extra = here.Except(fromTable).ToList();
            if (missing.Count > 0) return "表にあってC# に無い鍵: " + string.Join(",", missing);
            return extra.Count > 0 ? "C# にあって表に無い鍵: " + string.Join(",", extra) : null;
        });

        yield return ("母数: 候補の出し方の鍵が表から引ける（敵の5つ・レーザーの2つ・Exと敵の1つ。鍵のまま返っていない）", () =>
        {
            foreach (var key in new[] { HowEnemy, HowEnemyRanged, HowEnemyHitXy, HowEnemyHitSize, HowEnemyVanished,
                                        HowLaserFan, HowLaserGeometry })
                if (HowJa(key) == key) return $"鍵{key}の文が表から引けない";
            if (ExHowJa(HowExOrEnemy) == HowExOrEnemy) return $"鍵{HowExOrEnemy}の文がExの表から引けない";
            return HowJa("no_such_how") == "no_such_how" ? null : "表に無い鍵を鍵のまま返していない";
        });

        yield return ("衝突の見張り: EX_HOWとENEMY_IDENTIFY_HOWが同じ鍵で違う文を持つ", () =>
        {
            // 2つの表を混ぜるとExの被弾に「敵の枠と一致」という文が出る
            if (!ExHowJaMap.TryGetValue(HowEnemyHitXy, out var ex)) return null;   // 同じ鍵がなければ取り違えは起きない
            if (!EnemyIdentifyHowJaMap.TryGetValue(HowEnemyHitXy, out var foe))
                return $"敵の確定の表に鍵{HowEnemyHitXy}が無い（C# の鍵が表とずれた）";
            if (ex == foe) return "2つの表の文が同じになった（見分けが付かない）";
            // `HowJa`が返すのは敵の表の文
            return HowJa(HowEnemyHitXy) == foe ? null : "HowJa() がExの表を引いている";
        });

        yield return ("合成: 種別の語が4通りとも引ける（読めない種別はnull）", () =>
        {
            var got = new HashSet<string>(StringComparer.Ordinal);
            foreach (HitTypeKind k in Enum.GetValues<HitTypeKind>())
            {
                var ja = TypeJa(k);
                if (ja is null) return $"種別{k}の語がnull";
                if (ja == ((int)k).ToString(System.Globalization.CultureInfo.InvariantCulture))
                    return $"種別{k}が番号のまま返った（表に無い）";
                got.Add(ja);
            }
            if (got.Count != 4) return $"語が{got.Count}通り（4通りのはず）";
            return TypeJa(null) is null ? null : "読めない種別に語が付いた";
        });

        yield return ("否定: 誤った実装（＝表に無い鍵を空文字で返す）なら、resolvedと見分けが付かない", () =>
        {
            // 誤った実装の再現: 表になければ空文字を返す
            string Legacy(string key) => WhyJaMap.TryGetValue(key, out var ja) ? ja : "";
            const string Unknown = "no_such_key";
            if (Legacy(WhyResolved) != "")
                return "誤った実装の再現でresolvedが空にならない ——否定テストが効いていない";
            if (Legacy(Unknown) != "")
                return "誤った実装の再現で表に無い鍵が空にならない ——否定テストが効いていない";
            // 誤った実装では「文が要らない」と「表に足し忘れた」が同じ答えになる
            if (Legacy(WhyResolved) != Legacy(Unknown)) return "誤った実装で見分けが付いてしまう";
            if (WhyJa(WhyResolved) != "") return $"resolvedが空文字でない（{WhyJa(WhyResolved)}）";
            // 表にない鍵はそのまま返るので空文字と区別できる
            return WhyJa(Unknown) == Unknown ? null : $"表に無い鍵が{WhyJa(Unknown)}になった";
        });

        yield return ("母数: 被弾の種別が4通りすべて出る（どれかへ潰れていない）", () =>
        {
            var got = new HashSet<HitTypeKind>();
            for (uint t = 0; t <= 3; t++)
            {
                var one = TypeOf(HitValid | (t << HitTypeShift));
                if (one is null) return $"種別{t}がnullになった";
                got.Add(one.Value);
            }
            return got.Count == 4 ? null : $"種別{got.Count}通り（4通りのはず）";
        });

        yield return ("VALIDが立っていなければ種別はnull（0を「弾」に倒さない）", () =>
        {
            if (TypeOf(0u) is HitTypeKind a) return $"語0が種別{a}になった";
            // 種別のビットが立っていてもVALIDがなければ被弾なし
            return TypeOf(3u << HitTypeShift) is HitTypeKind b ? $"VALID無しが種別{b}になった" : null;
        });

        yield return ("合成: hit_obj_ptr → 弾配列の番号（端数と0はnull）", () =>
        {
            const uint mgr = 0x0A000000u;
            uint Ptr(long n) => (uint)(mgr + BulletArrayBase + n * BulletStride);
            if (BulletSlotOfPtr(Ptr(0), mgr) != 0) return "枠0が解けない";
            if (BulletSlotOfPtr(Ptr(12), mgr) != 12) return "枠12が解けない";
            if (BulletSlotOfPtr(Ptr(0) + 4, mgr) is int bad) return $"端数のポインタが枠{bad}になった";
            if (BulletSlotOfPtr(mgr, mgr) is int neg) return $"配列より手前が枠{neg}になった";
            if (BulletSlotOfPtr(0u, mgr) is not null || BulletSlotOfPtr(Ptr(3), 0u) is not null)
                return "0のポインタ／mgrに枠が付いた";
            int over = AnalysisTables.CoordBulletSlots;
            return BulletSlotOfPtr(Ptr(over), mgr) is int o ? $"枠数を越えた{o}が返った" : null;
        });

        yield return ("合成: 弾の通し番号が、列名の索引と同じ答えになる（別の方法で）", () =>
        {
            int n = 0;
            foreach (var side in new[] { 1, 2 })
            {
                var gs = GlobalBulletSlot(side, 5, CoordRing.SlotCount);
                if (gs is null) return $"側{side}の弾5が引けない";
                var want = $"p{side}_b5";
                if (CoordRing.BaseName(gs.Value) != want)
                    return $"通し番号{gs}の名前{CoordRing.BaseName(gs.Value)} ≠ {want}";
                n++;
            }
            if (GlobalBulletSlot(1, AnalysisTables.CoordBulletSlots, CoordRing.SlotCount) is not null)
                return "弾の枠数を越えた番号が引けてしまう";
            // 被弾窓が記録していない枠は`null`
            return GlobalBulletSlot(2, 5, 1) is null ? (n == 2 ? null : $"母数{n} ≠ 2") : "被弾窓の外の枠が引けた";
        });

        yield return ("合成: 矩形の判定は自機の一辺が「半分」効く（そのままではない）", () =>
        {
            // 半幅10の枠の縁から1.0だけ外。一辺2.0の自機なら半分の1.0でちょうど届く
            if (!CoversRect(11.0, 0.0, 0.0, 0.0, 10.0, 10.0, 2.0)) return "半分が効いていない（届かない）";
            if (CoversRect(11.1, 0.0, 0.0, 0.0, 10.0, 10.0, 2.0)) return "半分より広く効いている";
            return CoversRect(0.0, 0.0, 0.0, 0.0, 10.0, 10.0, 0.0) ? null : "中心が当たらない";
        });

        yield return ("否定: 誤った実装（＝内接楕円で判定する）なら、AABBの角にある被弾を落とす", () =>
        {
            const double hw = 12.0, hh = 12.0, ps = 2.0;
            double cx = hw + ps * 0.5, cy = hh + ps * 0.5;      // 矩形の角ちょうど
            // 誤った実装でも中心は当たることを先に見る。当たらなければ再現が壊れている
            if (!LegacyEllipseCovers(0.0, 0.0, 0.0, 0.0, hw, hh, ps))
                return "誤った実装の再現が中心すら当たらない（否定テストが効いていない）";
            if (LegacyEllipseCovers(cx, cy, 0.0, 0.0, hw, hh, ps))
                return "誤った実装の再現（楕円）が角でも当たった ——否定テストが効いていない";
            return CoversRect(cx, cy, 0.0, 0.0, hw, hh, ps) ? null : "新（AABB）が角で当たらない";
        });

        yield return ("合成: 点と線分の距離（端の外は端点までの距離）", () =>
        {
            if (Math.Abs(PointSegmentDistance(5.0, 3.0, 0.0, 0.0, 10.0, 0.0) - 3.0) > 1e-9)
                return "線分の真横で3.0にならない";
            if (Math.Abs(PointSegmentDistance(-4.0, 3.0, 0.0, 0.0, 10.0, 0.0) - 5.0) > 1e-9)
                return "端の外で端点までの距離にならない";
            // 長さ0の線分でも例外にならない
            return Math.Abs(PointSegmentDistance(4.0, 5.0, 1.0, 1.0, 1.0, 1.0) - 5.0) <= 1e-9
                ? null : "長さ0の線分で端点までの距離にならない";
        });

        yield return ("合成: レーザーの線分はpivotが始点（半幅は作成物の表の係数）", () =>
        {
            var it = FakeLaser(0, x: 10.0, y: 20.0, angle: 0.0, tail: 0.0, head: 100.0,
                               width: 8.0, lethal: true);
            var seg = LaserSegmentOf(it);
            if (Math.Abs(seg.X1 - 10.0) > 1e-9 || Math.Abs(seg.Y1 - 20.0) > 1e-9)
                return $"始点 ({seg.X1},{seg.Y1}) がpivotではない";
            if (Math.Abs(seg.X2 - 110.0) > 1e-9) return $"終点{seg.X2} ≠ 110";
            return Math.Abs(seg.Half - 8.0 * AnalysisTables.LaserHalfFactor) < 1e-9
                ? null : $"半幅{seg.Half}が係数を通っていない";
        });

        yield return ("合成: レーザーの候補は致死のものだけ（生存 ≠ 致死）", () =>
        {
            var src = new FakeSource { TickCount = 4 };
            src.Ev.Add(new WindowEvent(1, 1, 1, "life_raw"));
            src.Main(PosXName(1), 1, 0.0);
            src.Main(PosYName(1), 1, 0.0);
            var board = new Board();
            board.Lasers.Add(FakeLaser(700, 0.0, 0.0, 0.0, 0.0, 100.0, 8.0, lethal: true));
            board.Lasers.Add(FakeLaser(701, 0.0, 1.0, 0.0, 0.0, 100.0, 8.0, lethal: false));
            src.Boards[(1, 1)] = board;
            var got = LaserCandidatesOf(src, 1);
            if (got.Count != 1) return $"候補{got.Count}本（1本のはずです。致死でないものを拾っています）";
            return got[0].Slot == 700 ? null : $"候補が枠{got[0].Slot}";
        });

        yield return ("合成: レーザーの候補は主役の起点の時刻で選ぶ（先頭のクイックの時刻ではない）", () =>
        {
            var src = new FakeSource { TickCount = 8 };
            src.Ev.Add(new WindowEvent(1, 1, 1, "quick"));
            src.Ev.Add(new WindowEvent(5, 5, 1, "life_raw"));
            foreach (var t in new[] { 1, 5 })
            {
                src.Main(PosXName(1), t, 0.0);
                src.Main(PosYName(1), t, 0.0);
                var board = new Board();
                board.Lasers.Add(FakeLaser(700 + t, 0.0, 0.0, 0.0, 0.0, 100.0, 8.0, lethal: true));
                src.Boards[(t, 1)] = board;
            }
            var got = LaserCandidatesOf(src, 1);
            return got.Count == 1 && got[0].Slot == 705
                ? null : $"候補の枠 [{string.Join(",", got.Select(r => r.Slot))}]（主役の時刻なら705）";
        });

        yield return ("合成: 後の被弾で決まった弾には、その被弾の番号が付く", () =>
        {
            var src = BulletHit(mgr: 0x0A000000u, n: 7);
            var first = Resolve(src, playerSide: 2.0);
            if (first is null || first.ResolvedSlot is null) return "前提の弾が決まらない";
            if (first.OtherHitNumber is not null) return $"主役で決まったのに番号{first.OtherHitNumber}";
            // 代表の起点（先の被弾）ではアドレスを読めず、30tick後の被弾で読める
            var late = new FakeSource { TickCount = 64 };
            late.Ev.Add(new WindowEvent(5, 5, 1, "life_raw"));
            late.Ev.Add(new WindowEvent(5, 6, 1, Window.TriggerHitKind));
            late.Ev.Add(new WindowEvent(35, 35, 1, "life_raw"));
            late.Main(BulletMgrName(1), 35, 0x0A000000u);
            late.Main(HitKindName(1), 5, HitValid | ((uint)HitTypeKind.Bullet << HitTypeShift));
            late.Main(HitObjPtrName(1), 35, 0x0A000000u + BulletArrayBase + 7 * BulletStride);
            var got = Resolve(late, playerSide: 2.0);
            if (got is null || got.ResolvedSlot is null) return "後の被弾で決まるはずが決まらない";
            if (got.OtherHitNumber != 2) return $"番号{got.OtherHitNumber}（2回目のはず）";
            return got.OtherHitIndex == 35 ? null : $"位置{got.OtherHitIndex}";
        });

        yield return ("合成: 弾の被弾はhit_obj_ptrで確定する（候補は空のまま）", () =>
        {
            var src = BulletHit(mgr: 0x0A000000u, n: 7);
            var got = Resolve(src, playerSide: 2.0);
            if (got is null) return "事象があるのにnull";
            if (got.Type != HitTypeKind.Bullet) return $"種別{got.Type}";
            if (got.Confidence != HitConfidence.Resolved) return $"確度{got.Confidence}";
            if (got.Slots.Count != 0) return $"確定したのに候補が{got.Slots.Count}件";
            var want = GlobalBulletSlot(1, 7, CoordRing.SlotCount);
            return got.ResolvedSlot == want ? null : $"確定した枠{got.ResolvedSlot} ≠ {want}";
        });

        yield return ("合成: ポインタが取れない弾は『決まった』に倒さず理由を返す", () =>
        {
            var src = BulletHit(mgr: 0x0A000000u, n: 7);
            src.Mains.Remove((HitObjPtrName(1), 5));
            var got = Resolve(src, playerSide: 2.0);
            if (got is null) return "事象があるのにnull";
            if (got.Confidence != HitConfidence.Unavailable) return $"確度{got.Confidence}";
            return got.WhyKey == WhyBulletNoPtr ? null : $"理由{got.WhyKey} ≠ {WhyBulletNoPtr}";
        });

        yield return ("合成: 体当たりはhit_x,hit_yの一致で1体に確定する", () =>
        {
            var src = ContactHit(enemyX: 30.0, enemyY: 40.0, hitX: 30.0, hitY: 40.0);
            var got = Resolve(src, playerSide: 2.0);
            if (got is null) return "事象があるのにnull";
            if (got.Type != HitTypeKind.Contact) return $"種別{got.Type}";
            if (got.Confidence != HitConfidence.Resolved) return $"確度{got.Confidence}";
            if (got.ResolvedSlot != ContactEnemySlot) return $"確定した枠{got.ResolvedSlot}";
            // Exの枠を調べていないことが答えに出る
            return got.ExPathChecked ? "Exの処理フローを見ていないのにExPathCheckedが真" : null;
        });

        yield return ("合成: 一致しなければ幾何の候補へ落ちる（確度は『候補』）", () =>
        {
            // `hit_x,hit_y`はどの敵とも一致しないが、自機とは重なっている
            var src = ContactHit(enemyX: 0.0, enemyY: 0.0, hitX: 999.0, hitY: 999.0);
            var got = Resolve(src, playerSide: 2.0);
            if (got is null) return "事象があるのにnull";
            if (got.Confidence != HitConfidence.Guessed) return $"確度{got.Confidence}";
            if (got.Slots.Count != 1 || got.Slots[0] != ContactEnemySlot)
                return $"候補 [{string.Join(",", got.Slots)}]";
            return got.HowKey is HowEnemy or HowEnemyRanged ? null : $"出し方{got.HowKey}";
        });

        yield return ("合成: 自機の一辺を渡さなければ幾何の処理フローは止まる（0件にしない）", () =>
        {
            var src = ContactHit(enemyX: 0.0, enemyY: 0.0, hitX: 999.0, hitY: 999.0);
            var got = Resolve(src, playerSide: null);
            if (got is null) return "事象があるのにnull";
            return got.WhyKey == WhyNoPlayerSide ? null : $"理由{got.WhyKey} ≠ {WhyNoPlayerSide}";
        });

        yield return ("合成: Exサークルは『探していない』を『探したが無い』と混ぜない（Window抜きのエントリ）", () =>
        {
            var src = ContactHit(enemyX: 0.0, enemyY: 0.0, hitX: 999.0, hitY: 999.0);
            // 種別だけをExサークルに変える
            src.Main(HitKindName(1), 5, HitValid | ((uint)HitTypeKind.ExCircle << HitTypeShift));
            // `IHitSource`を渡す形ではExの枠を読めないので調べていないという答えになる
            var got = Resolve(src, playerSide: 2.0);
            if (got is null) return "事象があるのにnull";
            if (got.Type != HitTypeKind.ExCircle) return $"種別{got.Type}";
            if (got.WhyKey != WhyExNotPorted) return $"理由{got.WhyKey} ≠ {WhyExNotPorted}";
            return got.ExPathChecked ? "Exを見ていないのにExPathCheckedが真" : null;
        });

        yield return ("合成: ExIdentifyCoreはring(base) の一致で1枠に確定する（off=0）", () =>
        {
            var atMap = new Dictionary<int, Dictionary<int, ExItem>>
            {
                [10] = new() { [1] = FakeEx(1, 5.0, 5.0, FakeExBox()) },
            };
            Dictionary<int, ExItem> At(int j) => atMap.TryGetValue(j, out var d) ? d : [];
            var got = ExIdentifyCore(10, 5.0, 5.0, At, (_, _, _) => null, (_, _) => null);
            if (got is null) return "一致するのにnull";
            if (got.Slot != 1) return $"確定した枠{got.Slot}";
            return got.How == HowExHit ? null : $"根拠{got.How}";
        });

        yield return ("合成: 咲夜のトレイルは枠自身のHitbox.Trailだけを見て段前の位置と合わせる", () =>
        {
            var box = FakeExBox(trail: [0, 7]);
            var atMap = new Dictionary<int, Dictionary<int, ExItem>>
            {
                // 今の位置では一致せず、7段前の位置だけが一致する
                [10] = new() { [1] = FakeEx(1, 999.0, 999.0, box) },
                [3] = new() { [1] = FakeEx(1, 1.0, 2.0, box) },     // 7段前のtick
            };
            Dictionary<int, ExItem> At(int j) => atMap.TryGetValue(j, out var d) ? d : [];
            int? TrailTickOf(int slot, int bas, int back) => slot == 1 && bas == 10 && back == 7 ? 3 : null;
            var got = ExIdentifyCore(10, 1.0, 2.0, At, TrailTickOf, (_, _) => null);
            if (got is null) return "一致するのにnull";
            if (got.Slot != 1) return $"確定した枠{got.Slot}";
            return got.How == HowExHitTrail ? null : $"根拠{got.How}（トレイルのはず）";
        });

        yield return ("合成: 文（next_tick）はring(base+1) の一致で「+1tick」に確定する", () =>
        {
            var box = FakeExBox(center: "next_tick");
            var atMap = new Dictionary<int, Dictionary<int, ExItem>>
            {
                [11] = new() { [2] = FakeEx(2, 7.0, 8.0, box) },    // base+1
            };
            Dictionary<int, ExItem> At(int j) => atMap.TryGetValue(j, out var d) ? d : [];
            var got = ExIdentifyCore(10, 7.0, 8.0, At, (_, _, _) => null, (_, _) => null);
            if (got is null) return "一致するのにnull";
            if (got.Slot != 2) return $"確定した枠{got.Slot}";
            return got.How == HowExHitNextTick ? null : $"根拠{got.How}";
        });

        yield return ("合成: MatchExHazardCoreはまずbas（同tick）で探す", () =>
        {
            var atMap = new Dictionary<int, Dictionary<int, ExItem>>
            {
                [10] = new() { [1] = FakeEx(1, 5.0, 5.0, FakeExBox()) },
            };
            Dictionary<int, ExItem> At(int j) => atMap.TryGetValue(j, out var d) ? d : [];
            var got = MatchExHazardCore(10, 5.0, 5.0, At, (_, _, _) => null, (_, _) => null);
            return got is { Kind: HazardMatchKind.Ex, Slot: 1 } ? null : $"対応づけが違う（{got}）";
        });

        yield return ("合成: basに無ければbas-1（実測: 霊夢の陰陽玉）へ落ちて探す", () =>
        {
            // `bas`（10）にはいなくて、1つ前（9）にだけ同じ位置のExがいる
            var atMap = new Dictionary<int, Dictionary<int, ExItem>>
            {
                [9] = new() { [3] = FakeEx(3, -36.3, 380.8, FakeExBox()) },
            };
            Dictionary<int, ExItem> At(int j) => atMap.TryGetValue(j, out var d) ? d : [];
            var got = MatchExHazardCore(10, -36.3, 380.8, At, (_, _, _) => null, (_, _) => null);
            return got is { Kind: HazardMatchKind.Ex, Slot: 3 } ? null : $"対応づけが違う（{got}）";
        });

        yield return ("否定: basだけしか見ないと、bas-1にしか居ないExを見落とす", () =>
        {
            var atMap = new Dictionary<int, Dictionary<int, ExItem>>
            {
                [9] = new() { [3] = FakeEx(3, -36.3, 380.8, FakeExBox()) },
            };
            Dictionary<int, ExItem> At(int j) => atMap.TryGetValue(j, out var d) ? d : [];
            // 誤った実装: `bas`だけで探す。1枠に決まらないときも`null`ではなく`Slot`が`null`の値が返る
            var legacy = ExIdentifyCore(10, -36.3, 380.8, At, (_, _, _) => null, (_, _) => null);
            return legacy?.Slot is null ? null : "誤った実装の呼び方でも見つかってしまい、否定テストとして効いていない";
        });

        yield return ("合成: basとbas-1の両方に居ればbas（主）を優先する", () =>
        {
            var atMap = new Dictionary<int, Dictionary<int, ExItem>>
            {
                [10] = new() { [1] = FakeEx(1, 5.0, 5.0, FakeExBox()) },   // 先に探すtick
                [9] = new() { [2] = FakeEx(2, 5.0, 5.0, FakeExBox()) },    // 後で探すtick（同じ位置）
            };
            Dictionary<int, ExItem> At(int j) => atMap.TryGetValue(j, out var d) ? d : [];
            var got = MatchExHazardCore(10, 5.0, 5.0, At, (_, _, _) => null, (_, _) => null);
            return got is { Slot: 1 } ? null : $"bas-1（副）を優先してしまった（{got}）";
        });

        yield return ("合成: どちらにも無ければnull（嘘の対応づけを返さない）", () =>
        {
            Dictionary<int, ExItem> At(int j) => [];
            return MatchExHazardCore(10, 5.0, 5.0, At, (_, _, _) => null, (_, _) => null) is null
                ? null : "何も無いのに対応づいた";
        });

        yield return ("厳密一致が在れば外挿は走らない（確定済みの枠選択を1件も変えない）", () =>
        {
            // 枠1は記録された位置で一致する。枠2は文のExで3tickとも同じ位置にいるので計算した1tick先の位置でも一致する。
            // 計算まで進むと2枠が一致して1枠に決まらなくなる
            var plain = FakeExBox();
            var next = FakeExBox(center: "next_tick");
            var atMap = new Dictionary<int, Dictionary<int, ExItem>>
            {
                [10] = new() { [1] = FakeEx(1, 5.0, 5.0, plain), [2] = FakeEx(2, 5.0, 5.0, next) },
                [9] = new() { [2] = FakeEx(2, 5.0, 5.0, next) },
                [8] = new() { [2] = FakeEx(2, 5.0, 5.0, next) },
            };
            Dictionary<int, ExItem> At(int j) => atMap.TryGetValue(j, out var d) ? d : [];
            var got = ExIdentifyCore(10, 5.0, 5.0, At, (_, _, _) => null, (slot, i) => (0, 10));
            if (got is null) return "一致するのにnull";
            return got.Slot == 1 ? null : $"確定した枠{got.Slot}（外挿が紛れ込んでNarrowed側に倒れた）";
        });

        yield return ("合成: 外挿は厳密一致が無いときだけ2次で1枠に確定する", () =>
        {
            // 位置が0, 1, 3と進む等加速度の動き。次は6になる
            var next = FakeExBox(center: "next_tick");
            var atMap = new Dictionary<int, Dictionary<int, ExItem>>
            {
                [10] = new() { [2] = FakeEx(2, 3.0, 0.0, next) },
                [9] = new() { [2] = FakeEx(2, 1.0, 0.0, next) },
                [8] = new() { [2] = FakeEx(2, 0.0, 0.0, next) },
            };
            Dictionary<int, ExItem> At(int j) => atMap.TryGetValue(j, out var d) ? d : [];
            var got = ExIdentifyCore(10, 6.0, 0.0, At, (_, _, _) => null, (slot, i) => (0, 10));
            if (got is null) return "外挿で決まるはずがnull";
            if (got.Slot != 2) return $"確定した枠{got.Slot}";
            return got.How == HowExHitNextTickExtrapolated ? null : $"根拠{got.How}（外挿のはず）";
        });

        yield return ("外挿は3tickとも同じ枠でなければしない（枠の使い回しを跨がない）", () =>
        {
            var next = FakeExBox(center: "next_tick");
            var atMap = new Dictionary<int, Dictionary<int, ExItem>>
            {
                [10] = new() { [2] = FakeEx(2, 3.0, 0.0, next) },
                [9] = new() { [2] = FakeEx(2, 1.0, 0.0, next) },
                [8] = new() { [2] = FakeEx(2, 0.0, 0.0, next) },
            };
            Dictionary<int, ExItem> At(int j) => atMap.TryGetValue(j, out var d) ? d : [];
            // 区間がtick 10から始まる（1つ前のtickは別のEx）
            var got = ExIdentifyCore(10, 6.0, 0.0, At, (_, _, _) => null, (slot, i) => (10, 10));
            return got?.Slot is null ? null : $"確定した枠{got.Slot}（区間を跨いで外挿した）";
        });

        yield return ("合成: EffectOnly・判定を持たない枠は位置が一致していても候補にならない", () =>
        {
            var effectOnly = FakeExBox(effectOnly: true);
            var atMap = new Dictionary<int, Dictionary<int, ExItem>>
            {
                [10] = new()
                {
                    [1] = FakeEx(1, 5.0, 5.0, effectOnly),
                    [2] = FakeEx(2, 5.0, 5.0, box: null),   // 判定要素を作らない種類（咲夜の親など）
                },
            };
            Dictionary<int, ExItem> At(int j) => atMap.TryGetValue(j, out var d) ? d : [];
            // 座標だけで選ぶ誤った実装なら2枠とも一致する
            var got = ExIdentifyCore(10, 5.0, 5.0, At, (_, _, _) => null, (_, _) => null);
            return got is { Slot: null, Matched: 0 } ? null
                 : $"候補になった（slot={got?.Slot}, matched={got?.Matched}）——判定を持たない枠を拾っている";
        });

        yield return ("合成: 同じ座標に重なった2枠は『決まった』に倒さずNarrowed（matched_slots）で返す", () =>
        {
            var box = FakeExBox();
            var atMap = new Dictionary<int, Dictionary<int, ExItem>>
            {
                [10] = new() { [1] = FakeEx(1, 5.0, 5.0, box), [2] = FakeEx(2, 5.0, 5.0, box) },
            };
            Dictionary<int, ExItem> At(int j) => atMap.TryGetValue(j, out var d) ? d : [];
            var got = ExIdentifyCore(10, 5.0, 5.0, At, (_, _, _) => null, (_, _) => null);
            if (got is null) return "一致するのにnull";
            if (got.Slot is not null) return $"1枠に確定した（{got.Slot}）——原理的に見分けられないはず";
            if (!got.MatchedSlots.OrderBy(x => x).SequenceEqual(new[] { 1, 2 }))
                return $"一致した枠 [{string.Join(",", got.MatchedSlots)}]";
            // 1枠に決まらないときの`How`は常に`hit座標`
            return got.How == HowExHit ? null : $"根拠{got.How}（固定のはず）";
        });

        yield return ("母数: Exの4つの根拠すべてが表から引ける（鍵のまま返っていない）", () =>
        {
            foreach (var key in new[] { HowExHit, HowExHitNextTick, HowExHitNextTickExtrapolated, HowExHitTrail })
                if (ExHowJa(key) == key) return $"鍵{key}の文がExの表から引けない";
            return ExHowJa("no_such_how") == "no_such_how" ? null : "表に無い鍵を鍵のまま返していない";
        });

        yield return ("合成: ResolveはExを敵より先に見る（1枠に決まればResolved）", () =>
        {
            // `hit_x,hit_y`は敵と一致しない値にして、Exの答えが使われるかだけを見る
            var src = ContactHit(enemyX: 0.0, enemyY: 0.0, hitX: 999.0, hitY: 999.0);
            var exId = new ExIdentity(777, HowExHit, 1, [777], 5, "hato");
            var got = ResolveCore(src, null, null, 2.0, DefaultMargin, DefaultSpan, () => exId);
            if (got is null) return "事象があるのにnull";
            if (got.Confidence != HitConfidence.Resolved) return $"確度{got.Confidence}";
            if (got.ResolvedSlot != 777) return $"確定した枠{got.ResolvedSlot}（Exの答えを使っていない）";
            return got.ExPathChecked ? null : "Exを見たのにExPathCheckedが偽";
        });

        yield return ("合成: 両方決まるならExが先（基準の順そのまま。敵を先に見ていない）", () =>
        {
            var src = ContactHit(enemyX: 30.0, enemyY: 40.0, hitX: 30.0, hitY: 40.0);   // 敵も一致する
            var exId = new ExIdentity(777, HowExHit, 1, [777], null, null);
            var got = ResolveCore(src, null, null, 2.0, DefaultMargin, DefaultSpan, () => exId);
            if (got is null) return "事象があるのにnull";
            return got.ResolvedSlot == 777 ? null : $"確定した枠{got.ResolvedSlot}（敵を先に見ている）";
        });

        yield return ("合成: Exが絞れただけならNarrowedを返しHowFromExを立てる", () =>
        {
            var src = ContactHit(enemyX: 0.0, enemyY: 0.0, hitX: 999.0, hitY: 999.0);
            var exId = new ExIdentity(null, HowExHit, 2, [11, 12], null, null);
            var got = ResolveCore(src, null, null, 2.0, DefaultMargin, DefaultSpan, () => exId);
            if (got is null) return "事象があるのにnull";
            if (got.Confidence != HitConfidence.Narrowed) return $"確度{got.Confidence}";
            if (!got.Slots.SequenceEqual(new[] { 11, 12 })) return $"候補 [{string.Join(",", got.Slots)}]";
            return got.HowFromEx ? null : "Ex由来なのにHowFromExが立っていない（表の選択を誤る）";
        });

        yield return ("合成: Exが0件なら敵の確定へ落ちる（Ex → 敵の順で、敵も試す）", () =>
        {
            var src = ContactHit(enemyX: 30.0, enemyY: 40.0, hitX: 30.0, hitY: 40.0);
            var got = ResolveCore(src, null, null, 2.0, DefaultMargin, DefaultSpan, () => null);
            if (got is null) return "事象があるのにnull";
            if (got.Confidence != HitConfidence.Resolved) return $"確度{got.Confidence}";
            if (got.ResolvedSlot != ContactEnemySlot) return $"確定した枠{got.ResolvedSlot}";
            return got.ExPathChecked ? null : "Exを見た（0件）のにExPathCheckedが偽";
        });

        yield return ("合成: 敵で確定したときはHowFromExを立てない（表の選択を誤らせない）", () =>
        {
            var src = ContactHit(enemyX: 30.0, enemyY: 40.0, hitX: 30.0, hitY: 40.0);
            var got = ResolveCore(src, null, null, 2.0, DefaultMargin, DefaultSpan, () => null);
            if (got is null) return "事象があるのにnull";
            return !got.HowFromEx ? null : "敵の確定なのにHowFromExが立った";
        });

        yield return ("合成: 種別が読めない被弾窓（詰みクイックなど）はunknown_type", () =>
        {
            var src = new FakeSource { TickCount = 8 };
            src.Ev.Add(new WindowEvent(3, 3, 1, "quick"));
            var got = Resolve(src, playerSide: 2.0);
            if (got is null) return "事象があるのにnull";
            if (got.Type is not null) return $"種別{got.Type}が付いた";
            return got.WhyKey == WhyUnknownType ? null : $"理由{got.WhyKey}";
        });

        yield return ("合成: 事象が1つも無い被弾窓はnull（『候補0件』にしない）", () =>
            Resolve(new FakeSource { TickCount = 8 }, playerSide: 2.0) is null
                ? null : "事象が無いのに答えが返った");

        // 被弾の位置。座標を読むtickを`hit_kind`のVALIDで選ばなくなったときと、クイック・種別不明・レーザーでも位置を返すようになったときに失敗する
        yield return ("合成: 被弾の位置はhit_kindのVALIDが立つtick（raw+1）から採る", () =>
        {
            var src = new FakeSource { TickCount = 8 };
            src.Ev.Add(new WindowEvent(4, 5, 1, Window.TriggerHitKind));
            // 起点のtickには座標だけを入れ、種別は1つ後のtickに入れる
            src.Main(HitXName(1), 5, 11.0);
            src.Main(HitYName(1), 5, 12.0);
            src.Main(HitKindName(1), 6, HitValid | ((uint)HitTypeKind.Bullet << HitTypeShift));
            src.Main(HitXName(1), 6, 21.0);
            src.Main(HitYName(1), 6, 22.0);
            var got = HitPointOf(src, side: 1);
            if (got is null) return "出せるのにnull";
            return got.Value.At == 6 && got.Value.X == 21.0 && got.Value.Y == 22.0
                ? null : $"rawの座標を拾った（at={got.Value.At} x={got.Value.X}）";
        });

        yield return ("合成: クイックの起点・種別不明・レーザーでは位置を出さない", () =>
        {
            var quick = new FakeSource { TickCount = 8 };
            quick.Ev.Add(new WindowEvent(3, 3, 1, "quick"));
            quick.Main(HitXName(1), 3, 1.0);
            quick.Main(HitYName(1), 3, 1.0);
            if (HitPointOf(quick, side: 1) is not null) return "クイックの起点で出した";
            var unknown = new FakeSource { TickCount = 8 };
            unknown.Ev.Add(new WindowEvent(3, 3, 1, Window.TriggerHitKind));
            unknown.Main(HitXName(1), 3, 1.0);
            unknown.Main(HitYName(1), 3, 1.0);
            if (HitPointOf(unknown, side: 1) is not null) return "種別が読めないのに出した";
            var laser = new FakeSource { TickCount = 8 };
            laser.Ev.Add(new WindowEvent(3, 3, 1, Window.TriggerHitKind));
            laser.Main(HitKindName(1), 3, HitValid | ((uint)HitTypeKind.Laser << HitTypeShift));
            laser.Main(HitXName(1), 3, 1.0);
            laser.Main(HitYName(1), 3, 1.0);
            if (HitPointOf(laser, side: 1) is not null) return "レーザーで出した（位置として信用できない）";
            // 誤った実装: 種別を見ず、起点のtickに`hit_x/y`があれば返す。クイック・種別不明・レーザーの3つとも位置を返してしまう
            static bool Legacy(FakeSource s) =>
                s.MainAt(HitXName(s.Ev[0].Side), s.Ev[0].Raw) is not null
                && s.MainAt(HitYName(s.Ev[0].Side), s.Ev[0].Raw) is not null;
            return Legacy(quick) && Legacy(unknown) && Legacy(laser)
                ? null : "誤った実装の再現が3つとも『出す』になっていない ——否定テストが効いていない";
        });

        yield return ("否定: 誤った実装（＝hit_* の1tick遅れを見ない）なら、1フレームずれた盤面から拾う", () =>
        {
            // `hit_kind`の起点では盤面を1つ前のtickで見る。tick 4に当たった敵、tick 5に別の敵を置くと誤った実装はtick 5の敵を選ぶ
            var src = new FakeSource { TickCount = 8 };
            var e = new WindowEvent(4, 5, 1, Window.TriggerHitKind);
            src.Ev.Add(e);
            foreach (var t in new[] { 3, 4, 5 })
            {
                src.Main(PosXName(1), t, 0.0);
                src.Main(PosYName(1), t, 0.0);
            }
            src.Boards[(4, 1)] = OneEnemy(ContactEnemySlot, 0.0, 0.0);
            src.Boards[(5, 1)] = OneEnemy(ContactEnemySlot + 1, 0.0, 0.0);
            // 前後1tickまで見ると両方の敵が候補に入って差が出ないので0にする
            var now = EnemyCandidatesOf(src, e, 1, 2.0, span: 0);
            var legacy = LegacyRawTickCandidates(src, e, 1, 2.0, span: 0);
            if (legacy.Count != 1 || legacy[0] != ContactEnemySlot + 1)
                return $"誤った実装の再現がrawの盤面を拾っていない（[{string.Join(",", legacy)}]）"
                       + " ——否定テストが効いていない";
            if (now.Slots.Count != 1) return $"本番の実装の候補{now.Slots.Count}件（1件のはず）";
            return now.Slots[0] == ContactEnemySlot
                ? null : $"本番の実装が枠{now.Slots[0]}を拾った（{ContactEnemySlot}のはず）";
        });

        yield return ("合成: 被弾と同じtickに消えた敵は、直前2tickの動きから計算した位置で1体に確定する", () =>
        {
            var got = Resolve(VanishedHit(half: 8.0, kindIndex: 0), playerSide: 2.0);
            if (got is null) return "事象があるのにnull";
            if (got.Confidence != HitConfidence.Resolved) return $"確度{got.Confidence}";
            if (got.ResolvedSlot != ContactEnemySlot) return $"確定した枠{got.ResolvedSlot}";
            if (got.SeenAt != 4) return $"枠にいたtickが{got.SeenAt}（4のはず）";
            var id = EnemyIdentify(VanishedHit(half: 8.0, kindIndex: 0));
            return id?.How == HowEnemyVanished ? null : $"根拠{id?.How}";
        });

        yield return ("合成: 消えるtickに動かなかった敵は、直前の位置で1体に確定する", () =>
        {
            // 計算した位置からは(-2,-3)ずれるが、直前の位置(30,44)とは一致する
            var src = VanishedHit(half: 8.0, kindIndex: 0);
            src.Main(HitXName(1), 5, 30.01);
            src.Main(HitYName(1), 5, 44.01);
            src.HitElements[(5, 1)] = new HazardElement(HazardKind.Aabb, 30.01, 44.01, 8.0, 8.0, 0, 0, 0, 0);
            var got = Resolve(src, playerSide: 2.0);
            return got?.ResolvedSlot == ContactEnemySlot ? null : $"確定した枠{got?.ResolvedSlot}";
        });

        yield return ("否定: 消えた敵の大きさが危険物リストの要素と違えば確定しない", () =>
        {
            // 位置は合うが大きさが合わない。要素は緑妖精の大きさ、消えた敵は青妖精
            var got = Resolve(VanishedHit(half: 32.0 / 3.0, kindIndex: 0), playerSide: 2.0);
            return got is { ResolvedSlot: null } ? null : $"枠{got?.ResolvedSlot}に確定した";
        });

        yield return ("否定: 計算した位置が0.5より離れた敵と、2tick前に別の種類だった枠では確定しない", () =>
        {
            var far = Resolve(VanishedHit(half: 8.0, kindIndex: 0, miss: 0.6), playerSide: 2.0);
            if (far is not { ResolvedSlot: null }) return $"0.6離れた枠{far?.ResolvedSlot}に確定した";
            var other = VanishedHit(half: 8.0, kindIndex: 0);
            other.Boards[(3, 1)].Enemies[0].KindIndex = 1;
            var got = Resolve(other, playerSide: 2.0);
            return got is { ResolvedSlot: null } ? null : "2tick前は別の敵だった枠に確定した";
        });

        yield return ("合成: 同じ位置に重なった敵は、危険物リストの要素の大きさで1体に確定する", () =>
        {
            var src = OverlappedHit(half: 28.0 / 3.0, kindA: 0, kindB: 1);
            var got = Resolve(src, playerSide: 2.0);
            if (got?.ResolvedSlot != ContactEnemySlot + 1) return $"確定した枠{got?.ResolvedSlot}";
            return EnemyIdentify(src)?.How == HowEnemyHitSize ? null : "根拠が大きさになっていない";
        });

        yield return ("否定: 重なった敵の大きさが同じか、危険物リストを読めなければ1体に決めない", () =>
        {
            var same = Resolve(OverlappedHit(half: 8.0, kindA: 0, kindB: 0), playerSide: 2.0);
            if (same is not { ResolvedSlot: null, Slots.Count: 2 }) return $"同じ大きさなのに枠{same?.ResolvedSlot}";
            var none = Resolve(OverlappedHit(half: null, kindA: 0, kindB: 1), playerSide: 2.0);
            return none is { ResolvedSlot: null, Slots.Count: 2 } ? null : $"リストなしで枠{none?.ResolvedSlot}";
        });

        yield return ("合成: Exの2枠と敵が同じ位置なら3つとも候補に入れる", () =>
        {
            var src = ContactHit(enemyX: 30.0, enemyY: 40.0, hitX: 30.0, hitY: 40.0);
            var exId = new ExIdentity(null, HowExHit, 2, [11, 12], null, null);
            var got = ResolveCore(src, null, null, 2.0, DefaultMargin, DefaultSpan, () => exId);
            if (got is null) return "事象があるのにnull";
            if (!got.Slots.SequenceEqual(new[] { 11, 12, ContactEnemySlot })) return $"候補 [{string.Join(",", got.Slots)}]";
            return got.HowKey == HowExOrEnemy && got.HowFromEx ? null : $"根拠{got.HowKey}";
        });

        yield return ("合成: 種類とbit9を読める妖精の推定では大きさに幅がない", () =>
        {
            // 青妖精（半幅8）は届かず、ひまわり妖精（12）は届く位置。種類を読めないと大きさが1つに決まらず、Rangedがtrueになる
            foreach (var (kind, want) in new[] { (0, 0), (3, 1) })
            {
                var src = new FakeSource { TickCount = 4 };
                var e = new WindowEvent(1, 1, 1, "life_raw");
                src.Ev.Add(e);
                src.Main(PosXName(1), 1, 0.0);
                src.Main(PosYName(1), 1, 0.0);
                src.Boards[(1, 1)] = OneEnemy(ContactEnemySlot, 11.0, 0.0);
                src.Boards[(1, 1)].Enemies[0].KindIndex = kind;
                src.Boards[(1, 1)].Enemies[0].FairyLead = false;
                var got = EnemyCandidatesOf(src, e, 1, 0.0, span: 0);
                if (got.Slots.Count != want || got.Ranged) return $"種類{kind}: 候補{got.Slots.Count}件 幅{got.Ranged}";
            }
            return null;
        });

        yield return ("合成: 妖精の幅で答えが変わるときはrangedとsureを分けて返す", () =>
        {
            var box = EnemySize.Half(AnalysisTables.EnemyClassFairy);
            if (box is null || box.None) return "妖精の判定が引けない（母数が足りない）";
            if (!box.Ranged) return "妖精の判定に幅が無い（この検査の前提が崩れている）";
            var src = new FakeSource { TickCount = 4 };
            var e = new WindowEvent(1, 1, 1, "life_raw");
            src.Ev.Add(e);
            src.Main(PosXName(1), 1, 0.0);
            src.Main(PosYName(1), 1, 0.0);
            // 最小では届かず最大なら届く位置に置く。自機の一辺は0にして敵の大きさの幅だけを見る
            double x = (box.HalfW + box.HalfWMax) * 0.5;
            src.Boards[(1, 1)] = OneEnemy(ContactEnemySlot, x, 0.0);
            var got = EnemyCandidatesOf(src, e, 1, 0.0, span: 0);
            if (got.Slots.Count != 1) return $"最大でも候補が{got.Slots.Count}件";
            if (got.SureSlots.Count != 0) return "最小でも当たったことになっている";
            return got.Ranged ? null : "rangedが立っていない（幅で答えが変わっているのに）";
        });

        yield return ("合成: 軌跡はそのtickに居たものの区間だけを繋ぐ（他はnull）", () =>
        {
            // 同じ枠に2つのものが順に入る（0〜2と3〜5）
            var got = TrailCore(6, 5, at: 4, TwoSegments, TickAsPoint);
            for (int i = 0; i <= 2; i++) if (got[i] is not null) return $"tick {i}の別のものが繋がった";
            for (int i = 3; i <= 5; i++) if (got[i] is null) return $"tick {i}が落ちた";
            return got[4]?.X == 4.0 ? null : $"tick 4の位置{got[4]?.X}";
        });

        yield return ("否定: 誤った実装（＝atを見ずに全部繋ぐ）なら、別のものの位置が1本に入る", () =>
        {
            var legacy = TrailCore(6, 5, at: null, TwoSegments, TickAsPoint);
            // 誤った実装の再現が1つ目の区間も返すことを先に見る
            if (legacy[0] is null || legacy[1] is null)
                return "誤った実装の再現が1つ目の区間を描いていない ——否定テストが効いていない";
            // 2つ目のものが入った最初のtick（3）だけは誤った実装でも`null`になる
            if (legacy[3] is not null) return "地続きの継ぎ目で線が切れていない";
            var now = TrailCore(6, 5, at: 4, TwoSegments, TickAsPoint);
            return now[0] is null && now[1] is null ? null : "本番の実装でも別のものが繋がった";
        });

        yield return ("合成: atに何も居なければ全区間を返す（黙って空にしない）", () =>
        {
            var got = TrailCore(6, 5, at: 9, TwoSegments, TickAsPoint);
            int n = got.Count(x => x is not null);
            return n > 0 ? null : "居ないtickを渡したら軌跡が空になった";
        });

        yield return ("合成: 軌跡は被弾窓の外へはみ出さない／長さ0の被弾窓でも落ちない", () =>
        {
            if (TrailCore(6, 99, null, TwoSegments, TickAsPoint).Length != 6) return "被弾窓の外まで伸びた";
            return TrailCore(0, 5, null, TwoSegments, TickAsPoint).Length == 0 ? null : "長さ0の被弾窓で点が出た";
        });

        yield return ("合成: 『居なかった』と『居たが座標が読めない』を混ぜない", () =>
        {
            var got = TrailCore(6, 5, at: 4, TwoSegments, _ => new TrailPoint(null, null));
            if (got[0] is not null) return "居なかったtickが点になった";
            if (got[4] is null) return "居たtickが『居なかった』になった";
            return got[4]!.Value.X is null ? null : "読めなかった座標が値を持った";
        });

        yield return ("母数: 敵の候補は『判定が無い』枠を拾わない（知らないとは別）", () =>
        {
            var src = new FakeSource { TickCount = 4 };
            var e = new WindowEvent(1, 1, 1, "life_raw");
            src.Ev.Add(e);
            src.Main(PosXName(1), 1, 0.0);
            src.Main(PosYName(1), 1, 0.0);
            var board = new Board();
            // 判定を持たない分類の敵と、分類を読めない敵。判定を持たない分類は`EnemySize.Half`で調べる
            string[] all = [AnalysisTables.EnemyClassFairy, AnalysisTables.EnemyClassGhost,
                            AnalysisTables.EnemyClassLily, AnalysisTables.EnemyClassBoss,
                            AnalysisTables.EnemyClassC2C3, AnalysisTables.EnemyClassOther];
            var none = all.FirstOrDefault(c => EnemySize.Half(c)?.None == true);
            if (none is null) return "判定を持たないと確定している分類が1つも無い（母数が足りない）";
            board.Enemies.Add(FakeEnemy(ContactEnemySlot, 0.0, 0.0, none));
            board.Enemies.Add(FakeEnemy(ContactEnemySlot + 1, 0.0, 0.0, null));
            src.Boards[(1, 1)] = board;
            var got = EnemyCandidatesOf(src, e, 1, 2.0, span: 0);
            return got.Slots.Count == 0 ? null
                : $"判定なし／分類不明を拾った（[{string.Join(",", got.Slots)}]）";
        });

        yield return ("合成: FindHitKindTickはhit_kindのVALIDが立つ記録を見つける（起点の1tick後）", () =>
        {
            var src = new FakeSource { TickCount = 8 };
            src.Main(HitKindName(1), 6, HitValid | ((uint)HitTypeKind.Bullet << HitTypeShift));
            return FindHitKindTick(src, 1, 5) == 6 ? null : "見つからない／位置が違う";
        });
        yield return ("否定: VALIDが1つも無ければFindHitKindTickはnull", () =>
        {
            var src = new FakeSource { TickCount = 8 };
            src.Main(HitKindName(1), 6, (uint)HitTypeKind.Bullet << HitTypeShift);  // VALIDを立てない
            return FindHitKindTick(src, 1, 5) is null ? null : "VALID無しで見つかった";
        });

        yield return ("合成: FindQuickTickはplayer_stateが0→3に変わる記録を見つける", () =>
        {
            var src = new FakeSource { TickCount = 8 };
            src.Main(TickWords.Record.P1PlayerState, 3, 0u);
            src.Main(TickWords.Record.P1PlayerState, 4, 3u);
            return FindQuickTick(src, 1, 5) == 4 ? null : "見つからない／位置が違う";
        });
        yield return ("否定: 0→3の遷移が無ければFindQuickTickはnull（3のまま／0のままは拾わない）", () =>
        {
            var src = new FakeSource { TickCount = 8 };
            src.Main(TickWords.Record.P1PlayerState, 3, 3u);
            src.Main(TickWords.Record.P1PlayerState, 4, 3u);
            return FindQuickTick(src, 1, 5) is null ? null : "遷移が無いのに見つかった";
        });

        yield return ("合成: MatchOnBoardは軸平行矩形／円を中心の位置で盤面の候補に対応づける", () =>
        {
            var e = new HazardElement(HazardKind.Aabb, 10.0, 20.0, 3, 4, 0, 0, 0, 0);
            var cands = new[]
            {
                new HazardBoardCandidate(HazardMatchKind.Bullet, 5, 999.0, 999.0, null),
                new HazardBoardCandidate(HazardMatchKind.Enemy, 7, 10.0, 20.0, null),
            };
            var got = MatchOnBoard(e, cands);
            return got is { Kind: HazardMatchKind.Enemy, Slot: 7 } ? null : $"対応づけが違う（{got}）";
        });
        yield return ("合成: MatchOnBoardはレーザー（回転矩形）をpivot＋角度で対応づける", () =>
        {
            var e = new HazardElement(HazardKind.Obb, 0, 10, 2, 5, 0, 1.0, 3.0, 4.0);
            var cands = new[]
            {
                // 位置は始点と同じだがレーザーではないので対応しない
                new HazardBoardCandidate(HazardMatchKind.Enemy, 1, 3.0, 4.0, 1.0),
                new HazardBoardCandidate(HazardMatchKind.Laser, 9, 3.0, 4.0, 1.0),
            };
            var got = MatchOnBoard(e, cands);
            return got is { Kind: HazardMatchKind.Laser, Slot: 9 } ? null : $"対応づけが違う（{got}）";
        });
        yield return ("否定: 位置が離れていれば対応づけない（嘘の対応づけを返さない）", () =>
            MatchOnBoard(new HazardElement(HazardKind.Aabb, 10, 20, 1, 1, 0, 0, 0, 0),
                         [new HazardBoardCandidate(HazardMatchKind.Bullet, 5, 999.0, 999.0, null)])
                is null ? null : "離れているのに対応づいた");

        yield return ("合成: HazardListCulprit（被弾）はゲームと同じ記録から要素と重なりを読む", () =>
        {
            var w = HazardCulpritWindow(
                tickCount: 8, side: 1, charId: 0 /* 霊夢hit=2.0 */, bas: 5,
                trigger: Window.TriggerHitKind, triggerRaw: 6, posX: 0.0, posY: 0.0,
                elems: new Dictionary<int, HazardElement>
                {
                    [0] = new HazardElement(HazardKind.Aabb, 0.0, 0.0, 1.0, 1.0, 0, 0, 0, 0),
                });
            var got = HazardListCulprit(w, 1);
            if (got is null) return "答えが出ない";
            if (got.TickIndex != 5) return $"記録の位置{got.TickIndex}（5のはず）";
            if (got.ListIndex != 0) return $"リストの添字{got.ListIndex}（0のはず）";
            return got.OverlapCount == 1 ? null : $"重なりの総数{got.OverlapCount}（1のはず）";
        });
        yield return ("合成: HazardCulprit.Allは重なった全部を持ち、先頭は他の4フィールドと一致する", () =>
        {
            // 要素を2個重ねる。要素0（原点）に対応するものはなく、要素1（1.5, 0）には弾がある。先頭の対応を全部に使い回していれば失敗する
            var w = HazardCulpritWindow(
                tickCount: 8, side: 1, charId: 0 /* 霊夢hit=2.0 */, bas: 5,
                trigger: Window.TriggerHitKind, triggerRaw: 6, posX: 0.0, posY: 0.0,
                elems: new Dictionary<int, HazardElement>
                {
                    [0] = new HazardElement(HazardKind.Aabb, 0.0, 0.0, 1.0, 1.0, 0, 0, 0, 0),
                    [1] = new HazardElement(HazardKind.Aabb, 1.5, 0.0, 1.0, 1.0, 0, 0, 0, 0),
                },
                // 弾は要素1と同じ座標に置く。`State`の1は使用中
                bullet0: (State: 1u, X: 1.5, Y: 0.0));
            var got = HazardListCulprit(w, 1);
            if (got is null) return "答えが出ない";
            if (got.OverlapCount != 2) return $"重なりの総数{got.OverlapCount}（2のはず）";
            if (got.All.Count != 2) return $"Allの件数{got.All.Count}（2のはず）";
            if (got.All[0].ListIndex != 0 || got.All[1].ListIndex != 1)
                return $"Allの順が違う（{got.All[0].ListIndex}, {got.All[1].ListIndex}）";
            if (got.All[0].Match is not null) return "要素0（弾から離れている）が対応づいてしまった";
            if (got.All[1].Match is not { Kind: HazardMatchKind.Bullet }) return "要素1が弾に対応づかない";
            // `All`以外の項目は`All[0]`と同じ値
            if (got.ListIndex != got.All[0].ListIndex) return "ListIndexがAll[0]と食い違う";
            if (!got.Element.Equals(got.All[0].Element)) return "ElementがAll[0]と食い違う";
            if (got.Match != got.All[0].Match) return "MatchがAll[0]と食い違う";
            return null;
        });
        yield return ("否定: 重なりが1件だけならAllも1件（水増ししない）", () =>
        {
            var w = HazardCulpritWindow(
                tickCount: 8, side: 1, charId: 0, bas: 5,
                trigger: Window.TriggerHitKind, triggerRaw: 6, posX: 0.0, posY: 0.0,
                elems: new Dictionary<int, HazardElement>
                {
                    [0] = new HazardElement(HazardKind.Aabb, 0.0, 0.0, 1.0, 1.0, 0, 0, 0, 0),
                });
            var got = HazardListCulprit(w, 1);
            return got?.All.Count == 1 ? null : $"Allの件数{got?.All.Count}（1のはず）";
        });
        yield return ("合成: 被弾窓の同じ位置に重なった2体の妖精は、危険物リストの要素ごとに大きさの合う敵へ対応づく", () =>
        {
            uint Kind(int idx) => (uint)idx << AnalysisTables.CoordEnemyKindIdxShift;
            int blue = ContactEnemySlot, green = ContactEnemySlot + 1;
            var w = HazardCulpritWindow(
                tickCount: 8, side: 1, charId: 0, bas: 5, trigger: Window.TriggerHitKind, triggerRaw: 6, posX: 0.0, posY: 0.0,
                elems: new Dictionary<int, HazardElement>
                {
                    [0] = new(HazardKind.Aabb, 1, 1, 32.0 / 3.0, 32.0 / 3.0, 0, 0, 0, 0),
                    [1] = new(HazardKind.Aabb, 1, 1, 8, 8, 0, 0, 0, 0),
                },
                enemies: [(blue, 5, 1, 1, Kind(0)), (green, 5, 1, 1, Kind(2) | AnalysisTables.CoordEnemyFairyLeadBit)]);
            var board = w.BoardAt(5, 1).Enemies;
            var g = board.Find(o => o.Slot == green);
            if (g is not { KindIndex: 2, FairyLead: true }) return $"盤面の種類{g?.KindIndex} 印{g?.FairyLead}";
            if (WindowHits.For(w).HitElementAt(5, 1) is not { } head || Math.Abs(head.HalfX - 32.0 / 3.0) > 0.001)
                return "最初に重なった要素がリストの先頭ではない";
            var got = HazardListCulprit(w, 1);
            var slots = got is null ? [] : got.All.Select(o => o.Match?.Slot ?? -1).ToList();
            return slots.SequenceEqual(new[] { green, blue }) ? null : $"対応づけ [{string.Join(",", slots)}]";
        });

        yield return ("合成: 同じ大きさの2体が同じ位置に重なっていたら、2つの要素を別々の敵へ割り当てる", () =>
        {
            int a = ContactEnemySlot, b = ContactEnemySlot + 1;
            var el = new HazardElement(HazardKind.Aabb, 1, 1, 8, 8, 0, 0, 0, 0);
            var w = HazardCulpritWindow(
                tickCount: 8, side: 1, charId: 0, bas: 5, trigger: Window.TriggerHitKind, triggerRaw: 6, posX: 0.0, posY: 0.0,
                elems: new Dictionary<int, HazardElement> { [0] = el, [1] = el },
                enemies: [(a, 5, 1, 1, 0u), (b, 5, 1, 1, 0u)]);
            var slots = HazardListCulprit(w, 1)?.All.Select(o => o.Match?.Slot ?? -1).Order().ToList() ?? [];
            return slots.SequenceEqual(new[] { a, b }) ? null : $"対応づけ [{string.Join(",", slots)}]";
        });

        yield return ("合成: 被弾窓で同じtickに消えた敵へも対応づき、枠にいたtickが入る", () =>
        {
            int slot = ContactEnemySlot;
            var w = HazardCulpritWindow(
                tickCount: 8, side: 1, charId: 0, bas: 5, trigger: Window.TriggerHitKind, triggerRaw: 6, posX: 0.0, posY: 0.0,
                elems: new Dictionary<int, HazardElement> { [0] = new(HazardKind.Aabb, 1, 1, 8, 8, 0, 0, 0, 0) },
                enemies: [(slot, 3, 1, -9, 0u), (slot, 4, 1, -4, 0u)]);
            var m = HazardListCulprit(w, 1)?.Match;
            return m is { Kind: HazardMatchKind.Enemy, SeenAt: 4 } && m.Value.Slot == slot ? null : $"対応づけ {m}";
        });

        yield return ("合成: HazardListCulprit（クイック）はplayer_state 0→3の記録から読む", () =>
        {
            var w = HazardCulpritWindow(
                tickCount: 8, side: 1, charId: 0, bas: 4,
                trigger: "quick", triggerRaw: 5, posX: 1.0, posY: 1.0,
                elems: new Dictionary<int, HazardElement>
                {
                    [0] = new HazardElement(HazardKind.Circle, 1.0, 1.0, 0, 0, 5.0, 0, 0, 0),
                },
                quickStateAt: 4);
            var got = HazardListCulprit(w, 1);
            return got is { TickIndex: 4, ListIndex: 0, OverlapCount: 1 } ? null : $"答えが違う（{got}）";
        });
        yield return ("否定: 重なりが0件ならHazardListCulpritはnull（嘘の答えを出さない）", () =>
        {
            var w = HazardCulpritWindow(
                tickCount: 8, side: 1, charId: 0, bas: 5,
                trigger: Window.TriggerHitKind, triggerRaw: 6, posX: 0.0, posY: 0.0,
                elems: new Dictionary<int, HazardElement>
                {
                    [0] = new HazardElement(HazardKind.Aabb, 500.0, 500.0, 1.0, 1.0, 0, 0, 0, 0),
                });
            return HazardListCulprit(w, 1) is null ? null : "重ならないのに答えが出た";
        });

        yield return ("合成: 消滅演出中（state 5系）の弾でも盤面の物に対応づく", () =>
        {
            // `Window.BoardAt`は消滅演出中の弾を返さないので盤面から探すと当たった弾が見つからない
            var w = HazardCulpritWindow(
                // 自機も要素と同じ位置に置く。離れていると重なりがなくなり、答えが`null`になる
                tickCount: 8, side: 1, charId: 0, bas: 5,
                trigger: Window.TriggerHitKind, triggerRaw: 6, posX: 30.0, posY: 40.0,
                elems: new Dictionary<int, HazardElement>
                {
                    [0] = new HazardElement(HazardKind.Aabb, 30.0, 40.0, 1.0, 1.0, 0, 0, 0, 0),
                },
                bullet0: (State: AnalysisTables.CoordBulletStateVanish, X: 30.0, Y: 40.0));
            var got = HazardListCulprit(w, 1);
            int wantSlot = AnalysisTables.CoordBaseP1Bullet;
            return got?.Match is { Kind: HazardMatchKind.Bullet, Slot: int s } && s == wantSlot
                ? null : $"対応づけが違う（{got?.Match}）";
        });

        yield return ("否定: Window.BoardAt（消滅演出中を返さない）だけで探すと、この弾を見落とす", () =>
        {
            var w = HazardCulpritWindow(
                tickCount: 8, side: 1, charId: 0, bas: 5,
                trigger: Window.TriggerHitKind, triggerRaw: 6, posX: 0.0, posY: 0.0,
                elems: new Dictionary<int, HazardElement>
                {
                    [0] = new HazardElement(HazardKind.Aabb, 30.0, 40.0, 1.0, 1.0, 0, 0, 0, 0),
                },
                bullet0: (State: AnalysisTables.CoordBulletStateVanish, X: 30.0, Y: 40.0));
            var src = WindowHits.For(w);
            // 誤った実装: 消滅演出中の弾を返さない`Window.BoardAt`から探す
            bool legacyFound = src.BoardAt(5, 1).Bullets.Any(b => b.Slot == AnalysisTables.CoordBaseP1Bullet);
            return !legacyFound ? null : "合成が狂っている（誤った実装でも見えてしまう＝消滅演出中になっていない）";
        });
    }

    /// <summary>危険物リストの検査に使う合成の被弾窓。キャラ・自機の座標・要素は<paramref name="bas"/>のtickだけに入れる。</summary>
    private static Window HazardCulpritWindow(
        int tickCount, int side, int charId, int bas, string trigger, int triggerRaw,
        double posX, double posY, IReadOnlyDictionary<int, HazardElement> elems, int? quickStateAt = null,
        (uint State, double X, double Y)? bullet0 = null,
        IReadOnlyList<(int Slot, int Tick, double X, double Y, uint Kind)>? enemies = null)
    {
        var meta = new WindowMeta
        {
            SessionId = 1, WindowNo = 1, FirstSeq = 1000, FirstFrame = null,
            TickCount = tickCount, SlotCount = enemies is null ? 0 : CoordRing.SlotCount, Quant = "synth",
            Hits = [new HitEvent(1000 + triggerRaw, side, trigger)], LostTicks = 0,
        };
        var main = new Dictionary<string, TickValue[]>(StringComparer.Ordinal);
        TickValue[] Missing() { var c = new TickValue[tickCount]; Array.Fill(c, TickValue.Missing); return c; }
        // 先頭のtickにはキャラの番号を入れない。座標と同じtickから読んでいるかを見るため
        var chCol = Missing(); chCol[bas] = TickValue.Int(charId);
        main[side == 1 ? "p1_character" : "p2_character"] = chCol;
        var posXCol = Missing(); posXCol[bas] = TickValue.Float(posX);
        main[side == 1 ? "p1_pos_x" : "p2_pos_x"] = posXCol;
        var posYCol = Missing(); posYCol[bas] = TickValue.Float(posY);
        main[side == 1 ? "p1_pos_y" : "p2_pos_y"] = posYCol;
        if (trigger == Window.TriggerHitKind)
        {
            var hkCol = Missing();
            hkCol[bas] = TickValue.Int(HitValid | ((uint)HitTypeKind.Bullet << HitTypeShift));
            main[side == 1 ? "p1_hit_kind" : "p2_hit_kind"] = hkCol;
        }
        if (quickStateAt is int qa)
        {
            var stCol = Missing();
            stCol[qa - 1] = TickValue.Int(StateNormal);
            stCol[qa] = TickValue.Int(StateInvincible);
            main[side == 1 ? "p1_player_state" : "p2_player_state"] = stCol;
        }
        var hlCol = Missing();
        hlCol[bas] = TickValue.Int(AnalysisTables.HitlistValid | (uint)elems.Count);
        main[side == 1 ? "p1_hit_list_count" : "p2_hit_list_count"] = hlCol;

        var raw = new Dictionary<string, uint[]>(StringComparer.Ordinal);
        void Put(int i, string suffix, double v)
        {
            var arr = new uint[tickCount];
            arr[bas] = BitConverter.SingleToUInt32Bits((float)v);
            raw["p" + side + "_h" + i + suffix] = arr;
        }
        foreach (var (i, e) in elems)
        {
            Put(i, "_x", e.X); Put(i, "_y", e.Y);
            Put(i, "_half_x", e.HalfX); Put(i, "_half_y", e.HalfY);
            Put(i, "_radius", e.Radius); Put(i, "_angle", e.Angle);
            Put(i, "_pivot_x", e.PivotX); Put(i, "_pivot_y", e.PivotY);
        }
        if (bullet0 is { } b0)
        {
            // 弾の枠0に1発置く
            int slot0 = side == 1 ? AnalysisTables.CoordBaseP1Bullet : AnalysisTables.CoordBaseP2Bullet;
            var stArr = new uint[tickCount]; stArr[bas] = b0.State;
            raw[CoordRing.ColState(slot0)] = stArr;
            var bxArr = new uint[tickCount]; bxArr[bas] = BitConverter.SingleToUInt32Bits((float)b0.X);
            raw[CoordRing.ColX(slot0)] = bxArr;
            var byArr = new uint[tickCount]; byArr[bas] = BitConverter.SingleToUInt32Bits((float)b0.Y);
            raw[CoordRing.ColY(slot0)] = byArr;
        }
        if (enemies is not null)
        {
            var flagArr = new uint[tickCount];
            Array.Fill(flagArr, AnalysisTables.CoordFlagEnemyKindIdx);
            raw[AnalysisTables.CoordFlagsColumn] = flagArr;
            foreach (var (slot, tick, x, y, kind) in enemies)
            {
                uint[] Col(string? name) => raw.TryGetValue(name!, out var c) ? c : raw[name!] = new uint[tickCount];
                Col(CoordRing.ColState(slot))[tick] = 1u;
                Col(CoordRing.ColX(slot))[tick] = BitConverter.SingleToUInt32Bits((float)x);
                Col(CoordRing.ColY(slot))[tick] = BitConverter.SingleToUInt32Bits((float)y);
                Col(CoordRing.ColKind(slot))[tick] = kind;
            }
        }
        return new Window(meta, new WindowColumns(raw), new MainColumns(main), MainColumns.Empty);
    }

    // 合成に使う敵の枠
    private static int ContactEnemySlot => AnalysisTables.CoordBaseP1Enemy + 2;

    /// <summary>誤った実装の再現: 矩形ではなく内接する楕円で判定する。</summary>
    private static bool LegacyEllipseCovers(double px, double py, double cx, double cy,
                                            double halfW, double halfH, double playerSide)
    {
        double rw = halfW + playerSide * 0.5, rh = halfH + playerSide * 0.5;
        if (rw <= 0.0 || rh <= 0.0) return false;
        double dx = (px - cx) / rw, dy = (py - cy) / rh;
        return dx * dx + dy * dy <= 1.0;
    }

    /// <summary>誤った実装の再現: <c>hit_*</c>の1tick遅れを考えず、<see cref="WindowEvent.Raw"/>のtickの盤面を見る。</summary>
    private static List<int> LegacyRawTickCandidates(IHitSource src, WindowEvent e, int side,
                                                     double playerSide, int span)
    {
        var found = new List<int>();
        for (int k = e.Raw - span; k <= e.Raw + span; k++)
        {
            if (k < 0 || k >= src.TickCount) continue;
            var px = src.MainAt(PosXName(side), k);
            var py = src.MainAt(PosYName(side), k);
            if (px is null || py is null) continue;
            foreach (var o in src.BoardAt(k, side).Enemies)
            {
                var box = EnemySize.Half(o.EnemyClass);
                if (box is null || box.None || o.X is null || o.Y is null) continue;
                if (CoversRect(px.Value, py.Value, o.X.Value, o.Y.Value,
                               box.HalfWMax, box.HalfHMax, playerSide) && !found.Contains(o.Slot))
                    found.Add(o.Slot);
            }
        }
        found.Sort();
        return found;
    }

    /// <summary>合成用: 同じ枠に2つのものが順に入った区間（0〜2と3〜5）。</summary>
    private static (int Start, int End)? TwoSegments(int i) =>
        i is >= 0 and <= 2 ? (0, 2) : i is >= 3 and <= 5 ? (3, 5) : null;

    /// <summary>合成用: tickの番号をそのまま位置にする。どのtickの位置を使ったかが分かる。</summary>
    private static TrailPoint TickAsPoint(int i) => new(i, i);

    private static BoardItem FakeLaser(int slot, double x, double y, double angle,
                                       double tail, double head, double width, bool lethal) =>
        new()
        {
            Slot = slot,
            X = x,
            Y = y,
            Kind = 0u,
            State = 1u,
            Laser = new LaserInfo(angle, tail, head, width, 0u, 0u, lethal),
        };

    private static BoardItem FakeEnemy(int slot, double x, double y, string? cls) =>
        new() { Slot = slot, X = x, Y = y, Kind = 0u, State = 1u, EnemyClass = cls };

    private static Board OneEnemy(int slot, double x, double y)
    {
        var board = new Board();
        board.Enemies.Add(FakeEnemy(slot, x, y, AnalysisTables.EnemyClassFairy));
        return board;
    }

    /// <summary>合成用: 弾<paramref name="n"/>に1回当たった被弾窓。</summary>
    private static FakeSource BulletHit(uint mgr, int n)
    {
        var src = new FakeSource { TickCount = 8 };
        src.Ev.Add(new WindowEvent(4, 5, 1, Window.TriggerHitKind));
        src.Main(HitKindName(1), 5, HitValid | ((uint)HitTypeKind.Bullet << HitTypeShift));
        src.Main(BulletMgrName(1), 5, mgr);
        src.Main(HitObjPtrName(1), 5, (uint)(mgr + BulletArrayBase + n * BulletStride));
        return src;
    }

    /// <summary>合成用: 敵に1回体当たりした被弾窓。</summary>
    private static FakeSource ContactHit(double enemyX, double enemyY, double hitX, double hitY)
    {
        var src = new FakeSource { TickCount = 8 };
        src.Ev.Add(new WindowEvent(4, 5, 1, Window.TriggerHitKind));
        src.Main(HitKindName(1), 5, HitValid | ((uint)HitTypeKind.Contact << HitTypeShift));
        src.Main(HitXName(1), 5, hitX);
        src.Main(HitYName(1), 5, hitY);
        foreach (var t in new[] { 3, 4, 5 })
        {
            src.Main(PosXName(1), t, 0.0);
            src.Main(PosYName(1), t, 0.0);
            src.Boards[(t, 1)] = OneEnemy(ContactEnemySlot, enemyX, enemyY);
        }
        return src;
    }

    /// <summary>合成用: 等速で動く妖精が、tick 4までいてtick 5（被弾）で消えた被弾窓。</summary>
    /// <param name="half">危険物リストの要素の半幅。</param>
    /// <param name="kindIndex">妖精の種類の番号。</param>
    /// <param name="miss">被弾の位置を、計算した位置からずらす量。</param>
    private static FakeSource VanishedHit(double half, int kindIndex, double miss = 0.0)
    {
        var src = ContactHit(enemyX: 0.0, enemyY: 0.0, hitX: 32.0 + miss, hitY: 47.0);
        src.Boards.Clear();
        foreach (var (t, x, y) in new[] { (3, 28.0, 41.0), (4, 30.0, 44.0) })
        {
            src.Boards[(t, 1)] = OneEnemy(ContactEnemySlot, x, y);
            src.Boards[(t, 1)].Enemies[0].KindIndex = kindIndex;
        }
        src.HitElements[(5, 1)] = new HazardElement(HazardKind.Aabb, 32.0 + miss, 47.0, half, half, 0, 0, 0, 0);
        return src;
    }

    /// <summary>合成用: 2体の妖精が同じ位置に重なっている被弾窓。<paramref name="half"/>が<c>null</c>なら危険物リストを読めない。</summary>
    private static FakeSource OverlappedHit(double? half, int kindA, int kindB)
    {
        var src = ContactHit(enemyX: 30.0, enemyY: 40.0, hitX: 30.0, hitY: 40.0);
        var board = src.Boards[(5, 1)];
        board.Enemies[0].KindIndex = kindA;
        board.Enemies.Add(FakeEnemy(ContactEnemySlot + 1, 30.0, 40.0, AnalysisTables.EnemyClassFairy));
        board.Enemies[1].KindIndex = kindB;
        if (half is double h) src.HitElements[(5, 1)] = new HazardElement(HazardKind.Aabb, 30.0, 40.0, h, h, 0, 0, 0, 0);
        return src;
    }

    /// <summary>合成用: Exの円の判定。</summary>
    private static ExHitbox FakeExBox(string? center = null, IReadOnlyList<int>? trail = null,
                                      bool effectOnly = false) =>
        new() { Kind = "circle", R = 8.0, Center = center, Trail = trail, EffectOnly = effectOnly };

    /// <summary>合成用: あるtickのEx1個。</summary>
    private static ExItem FakeEx(int slot, double x, double y, ExHitbox? box,
                                 int? exType = null, string? name = null) =>
        new()
        {
            Slot = slot, X = x, Y = y, ExSide = 0, HasHitbox = box is not null, Hitbox = box,
            ExType = exType, Name = name, FromBoss = null,
        };

    /// <summary>検査用の被弾窓の値。入れたものだけを返す。</summary>
    private sealed class FakeSource : IHitSource
    {
        public int TickCount { get; init; }
        public int SlotCount { get; init; } = CoordRing.SlotCount;
        public List<WindowEvent> Ev { get; } = [];
        public IReadOnlyList<WindowEvent> Events => Ev;
        public Dictionary<(string Name, int Tick), double> Mains { get; } = new();
        public Dictionary<(int Tick, int Side), Board> Boards { get; } = new();

        public void Main(string name, int tick, double v) => Mains[(name, tick)] = v;

        public double? MainAt(string name, int i) => Mains.TryGetValue((name, i), out var v) ? v : null;

        public Board BoardAt(int i, int side) => Boards.TryGetValue((i, side), out var b) ? b : new Board();

        public Dictionary<(int Tick, int Side), HazardElement> HitElements { get; } = new();
        public HazardElement? HitElementAt(int i, int side) => HitElements.TryGetValue((i, side), out var e) ? e : null;

        /// <summary><see cref="Window.PrimaryEventIndex"/>と同じ選び方のコピー。食い違っても検査は失敗しない。</summary>
        public int? PrimaryEventIndex(int? side)
        {
            if (Ev.Count == 0) return null;
            var idx = Enumerable.Range(0, Ev.Count).Where(k => side is null || Ev[k].Side == side.Value).ToList();
            if (idx.Count == 0) idx = [.. Enumerable.Range(0, Ev.Count)];
            var real = idx.Where(k => !Window.NonHitTriggers.Contains(Ev[k].Trigger, StringComparer.Ordinal)).ToList();
            return (real.Count > 0 ? real : idx)[0];
        }
    }
}
