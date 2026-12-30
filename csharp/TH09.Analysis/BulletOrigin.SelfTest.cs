using System.Globalization;
using System.Runtime.CompilerServices;
using TH09.Generated;

namespace TH09.Analysis;

public static partial class BulletOrigin
{
    /// <summary>弾の由来・見た目・色の段の自己検査。合成したデータだけを使う。<c>null</c>なら合格、文字列なら失敗の理由。</summary>
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ($"母数: 弾源の表が0行でない（{SiteCount}個）", () =>
            SiteCount > 0 ? null : "0個。作成物の表を引けていない");

        yield return ($"母数: 由来の日本語の表が0行でない（{LabelCount}語）", () =>
            LabelCount > 0 ? null : "0語。作成物の表を引けていない");

        yield return ($"母数: spriteの呼称の表が0行でない（{SpriteCount}種）", () =>
            SpriteCount > 0 ? null : "0種。作成物の表を引けていない");

        yield return ("母数: 弾源の表に出る鍵が、C# 側の名前とちょうど一致する（片方が古くならないように）", () =>
        {
            var fromTable = new HashSet<string>(Sites.Values, StringComparer.Ordinal);
            var here = new HashSet<string>(
                new[] { OriginEnemy, OriginWhiteBullet, OriginGhostPenalty, OriginBulletItem, OriginEx },
                StringComparer.Ordinal);
            var missing = fromTable.Except(here).ToList();
            var extra = here.Except(fromTable).ToList();
            if (missing.Count > 0) return $"表にあってC# に無い鍵: {string.Join(",", missing)}";
            return extra.Count == 0 ? null : $"C# にあって表に無い鍵: {string.Join(",", extra)}";
        });

        yield return ("母数: 弾源の表のどの鍵にも日本語がある", () =>
        {
            foreach (var key in Sites.Values)
                if (LabelOf(key) is null) return $"鍵{key}に日本語が無い";
            return null;
        });

        yield return ("母数: 弾源IDはどれも由来のビット幅（5ビット）に収まる", () =>
        {
            foreach (var id in Sites.Keys)
                if (id == 0 || (id & AnalysisTables.CoordOriginSiteMask) != id)
                    return $"弾源ID {id}がビット幅に収まらない（0も弾源として載っていてはいけない）";
            return null;
        });

        yield return ("合成: stateのビットから弾源IDと敵の枠番号（+1の戻し）が解ける", () =>
        {
            uint state = Compose(1, siteId: 2, enemyPlus1: 6);
            var p = Parts(state);
            if (p.SiteId != 2) return $"弾源ID {p.SiteId} ≠ 2";
            if (p.Origin != OriginEnemy) return $"由来{p.Origin} ≠ {OriginEnemy}";
            return p.EnemySlot == 5 ? null : $"敵の枠{p.EnemySlot} ≠ 5（+1を戻していない）";
        });

        yield return ("合成: 記録上の +1があるので、枠0は1として入る（0は「記録が無い」）", () =>
        {
            if (Parts(Compose(1, 2, enemyPlus1: 1)).EnemySlot != 0) return "枠0を解けていない";
            return Parts(Compose(1, 2, enemyPlus1: 0)).EnemySlot is null
                ? null : "raw 0を枠 -1として返した";
        });

        yield return ("合成: enemy以外の弾源には敵の枠を入れない（ビットが立っていても無視）", () =>
        {
            // Exの弾源を表から選ぶ
            uint exSite = Sites.First(kv => kv.Value == OriginEx).Key;
            var p = Parts(Compose(1, exSite, enemyPlus1: 9));
            if (p.Origin != OriginEx) return $"由来{p.Origin} ≠ {OriginEx}";
            return p.EnemySlot is null ? null : $"enemyでないのに敵の枠{p.EnemySlot}が入った";
        });

        yield return ("合成: 弾源ID 0は由来なし（『由来が無い』と言い切らない）", () =>
        {
            var p = Parts(1u);
            if (p.SiteId != 0 || p.Origin is not null || p.Label is not null) return "0に由来が付いた";
            return Tier(p.Origin, null) is null ? null : "記録の無い弾が段に落ちた";
        });

        yield return ($"合成: 表に無いspriteは名前がnull（未観測。母数{SpriteCount}種）", () =>
        {
            int unknown = 0;
            while (Sprites.ContainsKey(unknown)) unknown++;
            var s = SpriteParts(unknown);
            if (s.Name is not null) return $"sprite {unknown}に名前{s.Name}が付いた";
            return !s.Shared ? null : "知らないspriteを「共通弾」と答えた";
        });

        yield return ("合成: 共通弾はSharedが真で持ち主がnull、持ち主つきはその逆", () =>
        {
            var sharedKey = Sprites.Where(kv => kv.Value.Owner < 0).Select(kv => (int?)kv.Key).FirstOrDefault();
            var ownedKey = Sprites.Where(kv => kv.Value.Owner >= 0).Select(kv => (int?)kv.Key).FirstOrDefault();
            if (sharedKey is null || ownedKey is null)
                return "共通弾か持ち主つきが表に1つも無い（母数が足りない）";
            var a = SpriteParts(sharedKey.Value);
            if (!a.Shared || a.Owner is not null) return $"共通弾{sharedKey}がShared={a.Shared} Owner={a.Owner}";
            var b = SpriteParts(ownedKey.Value);
            return !b.Shared && b.Owner == Sprites[ownedKey.Value].Owner
                ? null : $"持ち主つき{ownedKey}がShared={b.Shared} Owner={b.Owner}";
        });

        yield return ("合成: 段の鍵が7通りすべて出る（『その他』へ潰れていない）", () =>
        {
            var want = new HashSet<string>(
                new[] { TierBoss, TierEx, TierCard, TierLily, TierOther, TierWhiteOrigin, TierGhostPenalty },
                StringComparer.Ordinal);
            var got = new HashSet<string>(StringComparer.Ordinal);
            void Add(string? t) { if (t is not null) got.Add(t); }
            Add(Tier(OriginEnemy, AnalysisTables.EnemyClassBoss));
            Add(Tier(OriginEnemy, AnalysisTables.EnemyClassC2C3));
            Add(Tier(OriginEnemy, AnalysisTables.EnemyClassLily));
            Add(Tier(OriginEnemy, AnalysisTables.EnemyClassFairy));
            Add(Tier(OriginEx, null));
            Add(Tier(OriginWhiteBullet, null));
            Add(Tier(OriginGhostPenalty, null));
            Add(Tier(OriginBulletItem, null));
            if (!want.SetEquals(got))
                return $"段{got.Count}種（{string.Join(",", got.OrderBy(x => x, StringComparer.Ordinal))}）";
            // 被弾窓の先頭からいた弾はAtBirthCoreが分類をnullにするのでこの組み合わせになる
            return Tier(OriginEnemy, null) == TierOther ? null : "分類不明のenemyが「その他」に落ちない";
        });

        yield return ("合成: 由来を記録していない弾（origin = null）は段に落ちない", () =>
        {
            foreach (var cls in new string?[] { null, AnalysisTables.EnemyClassBoss, AnalysisTables.EnemyClassLily })
                if (Tier(null, cls) is not null) return $"記録なしが段{Tier(null, cls)}に落ちた";
            return null;
        });

        yield return ("合成: 敵の枠の通し番号が、列名の索引と同じ答えになる（別の方法で）", () =>
        {
            int n = 0;
            foreach (var side in new[] { 1, 2 })
            {
                var gs = GlobalEnemySlot(side, 3, CoordRing.SlotCount);
                if (gs is null) return $"側{side}の敵3が引けない";
                var want = $"p{side}_e3";
                if (CoordRing.BaseName(gs.Value) != want)
                    return $"通し番号{gs}の名前{CoordRing.BaseName(gs.Value)} ≠ {want}";
                n++;
            }
            if (GlobalEnemySlot(1, AnalysisTables.CoordEnemySlots, CoordRing.SlotCount) is not null)
                return "敵の枠数を越えた番号が引けてしまう（由来のビットは8ビット＝最大254）";
            return n == 2 ? null : $"母数{n} ≠ 2";
        });

        yield return ("合成: 撃った枠が生きていれば分類とボスのsubまで出る", () =>
        {
            var src = FakeShooter(alive: true, enemyKind: AnalysisTables.CoordEnemyBossMask, bossSub: 7);
            var got = At(src, FakeBulletSlot, 0);
            if (got is null) return "弾枠なのにnullが返った";
            if (got.EnemyClass != AnalysisTables.EnemyClassBoss) return $"分類{got.EnemyClass}";
            if (got.EnemySlot != FakeEnemySlot) return $"敵の通し番号{got.EnemySlot} ≠ {FakeEnemySlot}";
            return got.BossSub == 7 ? null : $"boss_sub {got.BossSub} ≠ 7";
        });

        yield return ("否定: 誤った実装（＝撃った枠の生死を見ずにkindを読む）なら、死んだ枠が「妖精」になる", () =>
        {
            // 誤った実装: 枠が使用中かを調べずにkindを読む。空いた枠の0は妖精になる
            var legacy = CoordRing.EnemyClass(0);
            if (legacy != AnalysisTables.EnemyClassFairy)
                return $"誤った実装でも妖精にならなかった（{legacy}）——否定テストが効いていない";
            var src = FakeShooter(alive: false, enemyKind: 0, bossSub: 7);
            var got = At(src, FakeBulletSlot, 0);
            if (got is null) return "弾枠なのにnullが返った";
            if (got.Origin != OriginEnemy) return $"由来{got.Origin} ≠ {OriginEnemy}（合成が効いていない）";
            if (got.EnemySlot != FakeEnemySlot) return $"敵の通し番号{got.EnemySlot}（枠は指せているはず）";
            if (got.EnemyKind is not null) return $"死んだ枠のkind {got.EnemyKind}を読んだ";
            return got.EnemyClass is null ? null : $"本番の実装でも分類{got.EnemyClass}が付いた（妖精に倒している）";
        });

        yield return ("合成: 記録していない被弾窓でもRecordedが真を名乗らない", () =>
        {
            var src = new FakeSource
            {
                SlotCount = CoordRing.SlotCount,
                Bullets = { FakeBulletSlot },
                Sides = { [FakeBulletSlot] = 1 },
                Origin = false,
                Cols = { [CoordRing.ColState(FakeBulletSlot)] = 1u },   // 弾源ID 0
            };
            var got = At(src, FakeBulletSlot, 0);
            if (got is null) return "弾枠なのにnullが返った";
            if (got.Recorded) return "site_id 0かつ被弾窓に由来が無いのにRecordedが真";
            src.Origin = true;         // 同じ被弾窓のほかの弾に由来が記録されている場合
            var got2 = At(src, FakeBulletSlot, 0);
            return got2 is not null && got2.Recorded ? null : "被弾窓が由来を運んでいるのにRecordedが偽";
        });

        yield return ($"母数: C2とC3が縮退するキャラの表が0行でない（{DegenerateCharCount}人）", () =>
            DegenerateCharCount > 0 ? null : "0人。作成物の表を引けていない");

        yield return ("母数: 敵の分類の数のほどき方（幅も本数も作成物の表から。区画が隣へ漏れない）", () =>
        {
            int bits = AnalysisTables.EnemyClassCountsBits;
            uint mask = (1u << bits) - 1u;
            var one = UnpackClassCounts(mask);            // C2の数だけを最大にする
            if (one.Length != AnalysisTables.EnemyClassCountsFields) return $"区画{one.Length}本";
            if (one[0] != (int)mask) return $"C2の数{one[0]} ≠ {mask}";
            for (int k = 1; k < one.Length; k++) if (one[k] != 0) return $"区画{k}へ漏れた（{one[k]}）";
            var two = UnpackClassCounts(mask << bits);    // C3の数だけを最大にする
            return two[1] == (int)mask && two[0] == 0 ? null : $"区画1を取り違えた（{two[0]}, {two[1]}）";
        });

        yield return ("合成: 縮退しないキャラはenemy_catだけで2 / 3に決まる（数を渡さなくても）", () =>
        {
            int normal = 0;
            while (DegenerateChars.Contains(normal)) normal++;
            if (CardLevelOf(KindOfCat(AnalysisTables.EnemyCatC2), normal, null) != 2) return "C2が2にならない";
            if (CardLevelOf(KindOfCat(AnalysisTables.EnemyCatC3), normal, null) != 3) return "C3が3にならない";
            // 相手のキャラが分からなくてもenemy_catで決まる
            return CardLevelOf(KindOfCat(AnalysisTables.EnemyCatC2), null, null) == 2
                ? null : "キャラ不明のとき列挙の処理フローに落ちていない";
        });

        yield return ($"合成: 縮退キャラは同じtickの数で決める（両方 > 0なら決めない。母数{DegenerateCharCount}人）", () =>
        {
            uint kind = KindOfCat(AnalysisTables.EnemyCatC2);
            foreach (var ch in DegenerateChars)
            {
                if (CardLevelOf(kind, ch, UnpackClassCounts(ComposeCounts(2, 0, 0))) != 2)
                    return $"キャラ{ch}: C2だけ居るのに2にならない";
                if (CardLevelOf(kind, ch, UnpackClassCounts(ComposeCounts(0, 2, 0))) != 3)
                    return $"キャラ{ch}: C3だけ居るのに3にならない";
                // どちらの敵が撃ったかは決まらない
                if (CardLevelOf(kind, ch, UnpackClassCounts(ComposeCounts(9, 1, 0))) is int both)
                    return $"キャラ{ch}: 両方 > 0なのに{both}に倒した";
                if (CardLevelOf(kind, ch, null) is int noCounts)
                    return $"キャラ{ch}: 数を渡していないのに{noCounts}を返した";
            }
            return null;
        });

        yield return ("合成: enemy_catがC2でもC3でもなければnull（0や3を2に倒さない）", () =>
        {
            foreach (uint cat in new uint[] { 0u, AnalysisTables.CoordEnemyCatMask })
            {
                if (cat == AnalysisTables.EnemyCatC2 || cat == AnalysisTables.EnemyCatC3) continue;
                if (CardLevelOf(KindOfCat(cat), null, null) is int got)
                    return $"cat {cat}に レベル{got}が付いた";
            }
            return null;
        });

        yield return ("合成: At() のC2/C3の枝がCardLevelまで埋める（段はcard）", () =>
        {
            // 相手の2PはC2とC3を区別できないキャラ。1PのサイドにいるのはC3だけ4体
            var src = FakeShooter(alive: true, enemyKind: KindOfCat(AnalysisTables.EnemyCatC2), bossSub: 0);
            src.Mains[TickWords.Record.P2Character] = DegenerateChars.First();
            src.Mains[TickWords.Record.P1EnemyClassCounts] = ComposeCounts(0, 4, 0);
            var got = At(src, FakeBulletSlot, 0);
            if (got is null) return "弾枠なのにnullが返った";
            if (got.EnemyClass != AnalysisTables.EnemyClassC2C3) return $"分類{got.EnemyClass}";
            if (got.CardLevel != 3) return $"CardLevel {got.CardLevel} ≠ 3（相手が縮退キャラでC3だけ4体）";
            if (got.BossSub is not null) return $"C2/C3なのにboss_sub {got.BossSub}が入った";
            return Tier(got.Origin, got.EnemyClass) == TierCard ? null : "段がcardにならない";
        });

        yield return ("否定: 誤った実装（＝縮退を見ずにenemy_catだけで決める）なら、縮退キャラで答えが食い違う", () =>
        {
            // 誤った実装: enemy_catだけでレベルを決める
            uint kind = KindOfCat(AnalysisTables.EnemyCatC2);
            int? legacy = LegacyCatOnly(kind);
            if (legacy != 2) return $"誤った実装の再現が列挙だけで2を返していない（{legacy}）——否定テストが効いていない";
            int degen = DegenerateChars.First();
            // C3でもenemy_catがC2と同じになるキャラなので数で決める
            int? now = CardLevelOf(kind, degen, UnpackClassCounts(ComposeCounts(0, 4, 0)));
            if (legacy == now) return $"縮退キャラでも誤った実装と同じ答え（{now}）——否定テストが効いていない";
            if (now != 3) return $"本番の実装{now} ≠ 3";
            // C2とC3を区別できるキャラでは誤った実装と同じ答えになる
            int normal = 0;
            while (DegenerateChars.Contains(normal)) normal++;
            return CardLevelOf(kind, normal, null) == legacy
                ? null : "縮退しないキャラで誤った実装と本番の実装がずれた（列挙の処理フローを通っていない）";
        });

        yield return ("合成: AtBirthCoreは被弾窓の頭（segStart==0）だけ分類をnullに倒す", () =>
        {
            BulletOriginInfo Fresh() => new()
            {
                Origin = OriginEnemy, Label = "敵の弾", SiteId = 2, Recorded = true,
                EnemySlot = FakeEnemySlot, EnemyClass = AnalysisTables.EnemyClassFairy,
                EnemyKind = 123u, CardLevel = 2, BossSub = 4.0,
            };
            var head = AtBirthCore(Fresh(), segStart: 0);
            if (head is null) return "被弾窓の頭でnullが返った（弾自体の由来まで消した）";
            if (head.EnemyClass is not null) return $"被弾窓の頭なのに分類{head.EnemyClass}が残った";
            if (head.EnemyKind is not null) return $"被弾窓の頭なのにEnemyKind {head.EnemyKind}が残った";
            if (head.CardLevel is not null) return $"被弾窓の頭なのにCardLevel {head.CardLevel}が残った";
            if (head.BossSub is not null) return $"被弾窓の頭なのにBossSub {head.BossSub}が残った";
            // 弾のstateから分かるものは消さない
            if (head.Origin != OriginEnemy || head.EnemySlot != FakeEnemySlot || !head.Recorded)
                return "被弾窓の頭で由来（Origin/EnemySlot/Recorded）まで消えた";

            var mid = AtBirthCore(Fresh(), segStart: 5);
            if (mid!.EnemyClass != AnalysisTables.EnemyClassFairy) return "被弾窓の頭でない区間の分類まで消えた";

            var noSeg = AtBirthCore(Fresh(), segStart: null);
            return noSeg!.EnemyClass == AnalysisTables.EnemyClassFairy
                ? null : "区間が引けない（segStart=null）のに分類が消えた（別の話に手を出した）";
        });

        yield return ("否定: 誤った実装（＝被弾窓の頭でも分類をそのまま出す）なら、存在しない分類を騙ったままになる", () =>
        {
            // 誤った実装: segStartを見ずにそのまま返す
            static BulletOriginInfo? LegacyAtBirthCore(BulletOriginInfo? got, int? _) => got;
            var legacy = LegacyAtBirthCore(new BulletOriginInfo
            {
                Origin = OriginEnemy, Label = "敵の弾", SiteId = 2, Recorded = true,
                EnemyClass = AnalysisTables.EnemyClassFairy,
            }, 0);
            if (legacy!.EnemyClass != AnalysisTables.EnemyClassFairy)
                return "誤った実装の再現が分類を残していない——否定テストが効いていない";
            var now = AtBirthCore(new BulletOriginInfo
            {
                Origin = OriginEnemy, Label = "敵の弾", SiteId = 2, Recorded = true,
                EnemyClass = AnalysisTables.EnemyClassFairy,
            }, 0);
            return now!.EnemyClass is null ? null : "本番の実装でも被弾窓の頭の分類が残った（妖精を騙ったまま）";
        });

        yield return ($"母数: 撃った敵を持たない弾源の表が0行でない（{ForcedClassCount}個）", () =>
            ForcedClassCount > 0 ? null : "0個。作成物の表を引けていない");

        yield return ("合成: 撃った敵を持たない弾源（ミスティアの設置物）は敵の枠のビットが立っていてもそれより先に分岐する（優先度）", () =>
        {
            // C2の弾源を表から選ぶ
            uint c2Site = ForcedClass.First(kv => kv.Value.EnemyClass == AnalysisTables.EnemyClassC2C3
                                                && kv.Value.CardLevel == 2).Key;
            // 敵の枠のビットも立てて、弾源IDで決めるほうが先になることを調べる。DLLがこの組み合わせを書くことはない
            var got = At(ForcedSiteOverFairy(c2Site), FakeBulletSlot, 0);
            if (got is null) return "弾枠なのにnullが返った";
            if (got.EnemyClass != AnalysisTables.EnemyClassC2C3) return $"分類{got.EnemyClass} ≠ c2c3";
            if (got.CardLevel != 2) return $"レベル{got.CardLevel} ≠ 2";
            if (got.EnemySlot is not null) return $"撃った敵の枠{got.EnemySlot}を名乗った（本来は無い）";
            return got.EnemyKind is null ? null : $"EnemyKind {got.EnemyKind}を名乗った（本来は無い）";
        });

        yield return ("否定: 誤った実装（優先度が無く、敵の枠をそのまま読む）なら、ミスティアの設置物の弾も撃った敵（妖精）を読んでしまう", () =>
        {
            uint c2Site = ForcedClass.First(kv => kv.Value.EnemyClass == AnalysisTables.EnemyClassC2C3
                                                && kv.Value.CardLevel == 2).Key;
            var src = ForcedSiteOverFairy(c2Site);
            var parts = Parts(src.Raw(CoordRing.ColState(FakeBulletSlot), 0)!.Value);
            if (parts.EnemySlot != 3) return $"合成の前提が崩れている（EnemySlot {parts.EnemySlot} ≠ 3）——否定テストが効いていない";
            // 誤った実装: 弾源IDで決めずに敵の枠を読む
            var legacy = CoordRing.EnemyClass(src.Raw(CoordRing.ColKind(FakeEnemySlot), 0)!.Value);
            if (legacy != AnalysisTables.EnemyClassFairy)
                return $"誤った実装の再現が妖精を返していない（{legacy}）——否定テストが効いていない";
            var got = At(src, FakeBulletSlot, 0);
            if (got is null) return "弾枠なのにnullが返った";
            return got.EnemyClass != legacy ? null : $"本番の実装も敵の枠を読んで{got.EnemyClass}と答えた（ForcedClassが先に効いていない）";
        });

        yield return ("合成: AtBirthCoreは撃った敵を持たない弾源（ForcedClass）を被弾窓の頭でも消さない", () =>
        {
            uint bossSite = ForcedClass.First(kv => kv.Value.EnemyClass == AnalysisTables.EnemyClassBoss).Key;
            var got = new BulletOriginInfo
            {
                Origin = OriginEnemy, Label = "敵の弾", SiteId = bossSite, Recorded = true,
                EnemyClass = AnalysisTables.EnemyClassBoss,
            };
            var head = AtBirthCore(got, segStart: 0);
            return head!.EnemyClass == AnalysisTables.EnemyClassBoss ? null
                 : $"被弾窓の頭で撃った敵を持たない弾源の分類が消えた（{head.EnemyClass}）";
        });

        yield return ("否定: 誤った実装（ForcedClassを見ずに被弾窓の頭を一律で消す）なら、ミスティアの設置物の分類も消えてしまう", () =>
        {
            static BulletOriginInfo? LegacyAtBirthCore(BulletOriginInfo? g, int? segStart)
            {
                if (g is null || segStart != 0) return g;
                g.EnemyClass = null; g.EnemyKind = null; g.CardLevel = null; g.BossSub = null;
                return g;
            }
            uint bossSite = ForcedClass.First(kv => kv.Value.EnemyClass == AnalysisTables.EnemyClassBoss).Key;
            var legacy = LegacyAtBirthCore(new BulletOriginInfo
            {
                Origin = OriginEnemy, Label = "敵の弾", SiteId = bossSite, Recorded = true,
                EnemyClass = AnalysisTables.EnemyClassBoss,
            }, 0);
            return legacy!.EnemyClass is null ? null : "誤った実装の再現が分類を残している——否定テストが効いていない";
        });

        yield return ("合成: 咲夜のボスs6の子（発射台）が撃つ白弾は、送り手が咲夜のときだけボスへ寄せる", () =>
        {
            uint enemySite = Sites.First(kv => kv.Value == OriginEnemy && !ForcedClass.ContainsKey(kv.Key)).Key;
            var src = new FakeSource
            {
                SlotCount = CoordRing.SlotCount,
                Bullets = { FakeBulletSlot },
                Sides = { [FakeBulletSlot] = 1 },
                Origin = true,
                Cols =
                {
                    [CoordRing.ColState(FakeBulletSlot)] = Compose(1, enemySite, 3 + 1),
                    [CoordRing.ColState(FakeEnemySlot)] = 1u,
                    [CoordRing.ColKind(FakeEnemySlot)] = AnalysisTables.CoordEnemyLauncherBit,
                },
                Mains = { [TickWords.Record.P2Character] = AnalysisTables.CharSakuya },
            };
            var got = At(src, FakeBulletSlot, 0);
            if (got is null) return "弾枠なのにnullが返った";
            if (got.EnemyKind != AnalysisTables.CoordEnemyLauncherBit) return $"EnemyKind {got.EnemyKind}が発射台ビットでない";
            return got.EnemyClass == AnalysisTables.EnemyClassBoss ? null : $"分類{got.EnemyClass} ≠ boss";
        });

        yield return ("否定: 送り手が咲夜でなければ同じ規則を当てない（発射台のまま「その他」）", () =>
        {
            var legacy = CoordRing.EnemyClass(AnalysisTables.CoordEnemyLauncherBit);
            if (legacy != AnalysisTables.EnemyClassOther)
                return $"素材の前提が崩れている（enemy_class(発射台ビット) が{legacy} ≠ other）";
            uint enemySite = Sites.First(kv => kv.Value == OriginEnemy && !ForcedClass.ContainsKey(kv.Key)).Key;
            int notSakuya = (AnalysisTables.CharSakuya + 1) % 16;    // 咲夜以外ならどのキャラでもよい
            var src = new FakeSource
            {
                SlotCount = CoordRing.SlotCount,
                Bullets = { FakeBulletSlot },
                Sides = { [FakeBulletSlot] = 1 },
                Origin = true,
                Cols =
                {
                    [CoordRing.ColState(FakeBulletSlot)] = Compose(1, enemySite, 3 + 1),
                    [CoordRing.ColState(FakeEnemySlot)] = 1u,
                    [CoordRing.ColKind(FakeEnemySlot)] = AnalysisTables.CoordEnemyLauncherBit,
                },
                Mains = { [TickWords.Record.P2Character] = notSakuya },
            };
            var got = At(src, FakeBulletSlot, 0);
            return got?.EnemyClass == AnalysisTables.EnemyClassOther ? null
                 : $"咲夜以外なのに分類が{got?.EnemyClass}に変わった（規則を当ててはいけない）";
        });

        yield return ("合成: 発射台ビットが無ければ咲夜でも上書きしない／もとからボスなら送り手を問わずボスのまま", () =>
        {
            uint enemySite = Sites.First(kv => kv.Value == OriginEnemy && !ForcedClass.ContainsKey(kv.Key)).Key;
            FakeSource Make(uint kind, int foeChar) => new()
            {
                SlotCount = CoordRing.SlotCount,
                Bullets = { FakeBulletSlot },
                Sides = { [FakeBulletSlot] = 1 },
                Origin = true,
                Cols =
                {
                    [CoordRing.ColState(FakeBulletSlot)] = Compose(1, enemySite, 3 + 1),
                    [CoordRing.ColState(FakeEnemySlot)] = 1u,
                    [CoordRing.ColKind(FakeEnemySlot)] = kind,
                },
                Mains = { [TickWords.Record.P2Character] = foeChar },
            };
            var noBit = At(Make(0u, AnalysisTables.CharSakuya), FakeBulletSlot, 0);
            if (noBit?.EnemyClass != AnalysisTables.EnemyClassFairy)
                return $"発射台ビットが無いのに分類が{noBit?.EnemyClass}（咲夜でも上書きしてはいけない）";
            uint alreadyBoss = AnalysisTables.CoordEnemyBossMask | AnalysisTables.CoordEnemyLauncherBit;
            int notSakuya = (AnalysisTables.CharSakuya + 1) % 16;
            var already = At(Make(alreadyBoss, notSakuya), FakeBulletSlot, 0);
            return already?.EnemyClass == AnalysisTables.EnemyClassBoss ? null
                 : $"もとからボスなのに分類が{already?.EnemyClass}";
        });
    }

    private static int FakeBulletSlot => AnalysisTables.CoordBaseP1Bullet;
    private static int FakeEnemySlot => AnalysisTables.CoordBaseP1Enemy + 3;

    /// <summary>使用中の弾の<c>state</c>に由来のビットを加える。</summary>
    private static uint Compose(uint alive, uint siteId, uint enemyPlus1) =>
        alive | (siteId << AnalysisTables.CoordOriginSiteShift)
              | (enemyPlus1 << AnalysisTables.CoordOriginEnemyShift);

    /// <summary><c>enemy_cat</c>だけを入れた敵の<c>kind</c>。</summary>
    private static uint KindOfCat(uint cat) => cat << AnalysisTables.CoordEnemyCatShift;

    /// <summary>C2・C3・ボスの数から<c>pN_enemy_class_counts</c>の値を作る。</summary>
    private static uint ComposeCounts(int c2, int c3, int boss)
    {
        int bits = AnalysisTables.EnemyClassCountsBits;
        return (uint)c2 | ((uint)c3 << bits) | ((uint)boss << (2 * bits));
    }

    /// <summary>撃った敵の記録がない弾源<paramref name="site"/>の弾に敵の枠のビットも立て、その枠に妖精を置く。</summary>
    private static FakeSource ForcedSiteOverFairy(uint site) => new()
    {
        SlotCount = CoordRing.SlotCount,
        Bullets = { FakeBulletSlot },
        Sides = { [FakeBulletSlot] = 1 },
        Origin = true,
        Cols =
        {
            [CoordRing.ColState(FakeBulletSlot)] = Compose(1, site, 3 + 1),
            [CoordRing.ColState(FakeEnemySlot)] = 1u,
            [CoordRing.ColKind(FakeEnemySlot)] = 0u,   // 妖精
        },
    };

    /// <summary>誤った実装: C2とC3を区別できないキャラでも<c>enemy_cat</c>だけでレベルを決める。</summary>
    private static int? LegacyCatOnly(uint kind)
    {
        uint cat = ((kind & AnalysisTables.CoordEnemyKindWordMask) >> AnalysisTables.CoordEnemyCatShift)
                   & AnalysisTables.CoordEnemyCatMask;
        return cat == AnalysisTables.EnemyCatC2 ? CardLevel2
             : cat == AnalysisTables.EnemyCatC3 ? CardLevel3 : null;
    }

    /// <summary>1Pの敵3（<c>p1_e3</c>）が撃った弾1発だけの被弾窓。</summary>
    /// <remarks>弾源9〜13も<c>OriginEnemy</c>だが敵の枠を読まないので<c>ForcedClass</c>にない弾源を選ぶ。</remarks>
    private static FakeSource FakeShooter(bool alive, uint enemyKind, double bossSub)
    {
        uint enemySite = Sites.First(kv => kv.Value == OriginEnemy && !ForcedClass.ContainsKey(kv.Key)).Key;
        return new FakeSource
        {
            SlotCount = CoordRing.SlotCount,
            Bullets = { FakeBulletSlot },
            Sides = { [FakeBulletSlot] = 1 },
            Origin = true,
            Cols =
            {
                [CoordRing.ColState(FakeBulletSlot)] = Compose(1, enemySite, 3 + 1),
                [CoordRing.ColState(FakeEnemySlot)] = alive ? 1u : 0u,
                [CoordRing.ColKind(FakeEnemySlot)] = enemyKind,
            },
            Mains = { [TickWords.Record.P1BossSub] = bossSub },
        };
    }

    private sealed class FakeSource : IBulletOriginSource
    {
        public int SlotCount { get; init; }
        public HashSet<int> Bullets { get; } = [];
        public Dictionary<int, int> Sides { get; } = new();
        /// <summary>座標リングの列。どのtickでも同じ値を返す。</summary>
        public Dictionary<string, uint> Cols { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, double> Mains { get; } = new(StringComparer.Ordinal);
        public bool Origin { get; set; }

        public uint? Raw(string name, int i) => Cols.TryGetValue(name, out var v) ? v : null;
        public double? MainAt(string name, int i) => Mains.TryGetValue(name, out var v) ? v : null;
        public bool HasBulletOrigin() => Origin;
        public int? SideOf(int slot) => Sides.TryGetValue(slot, out var sd) ? sd : null;
        public bool IsBulletSlot(int slot) => Bullets.Contains(slot);
    }
}
