using TH09.Generated;

namespace TH09.Analysis;

public static partial class LaserOrigin
{
    /// <summary>レーザーの由来の自己検査。合成したデータだけを使う。</summary>
    /// <remarks><c>Body</c>は合格なら<c>null</c>、不合格なら理由の文を返す。</remarks>
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ("母数: ビット位置は弾の由来（COORD_ORIGIN_*）と同じ値", () =>
            AnalysisTables.CoordLaserOriginSubShift == AnalysisTables.CoordOriginSiteShift
            && AnalysisTables.CoordLaserOriginSubMask == AnalysisTables.CoordOriginSiteMask
            && AnalysisTables.CoordLaserOriginEnemyShift == AnalysisTables.CoordOriginEnemyShift
            && AnalysisTables.CoordLaserOriginEnemyMask == AnalysisTables.CoordOriginEnemyMask
                ? null : "レーザーの由来のビット位置が弾の由来と食い違いました（作成物の表がずれています）");

        yield return ("合成: stateのビットからsub+1と敵の枠+1（+1の戻し）が解ける", () =>
        {
            uint state = Compose(1, subPlus1: 10, enemyPlus1: 6);
            var p = Parts(state);
            if (p.Sub != 9) return $"sub {p.Sub} ≠ 9（sub+1=10 の戻し）";
            if (p.SubFolded) return "sub 9なのに寄せ扱い（SubFolded）になった";
            return p.EnemySlot == 5 ? null : $"敵の枠{p.EnemySlot} ≠ 5（+1を戻していない）";
        });

        yield return ("合成: 記録上の +1があるので、枠0は1として入る（0は『不明』）", () =>
        {
            if (Parts(Compose(1, subPlus1: 2, enemyPlus1: 1)).EnemySlot != 0) return "枠0を解けていない";
            return Parts(Compose(1, subPlus1: 2, enemyPlus1: 0)).EnemySlot is null
                ? null : "raw 0を枠 -1として返した";
        });

        yield return ("合成: subは寄せ先（マスク一杯）でSubFoldedが立ち、それ未満では立たない", () =>
        {
            var below = Parts(Compose(1, subPlus1: AnalysisTables.CoordLaserOriginSubMask - 1, enemyPlus1: 0));
            if (below.SubFolded) return "寄せ先の1つ手前でSubFoldedが立った";
            var folded = Parts(Compose(1, subPlus1: AnalysisTables.CoordLaserOriginSubMask, enemyPlus1: 0));
            if (!folded.SubFolded) return "寄せ先（マスク一杯）でSubFoldedが立たない";
            return folded.Sub == (int)AnalysisTables.CoordLaserOriginSubMask - 1
                ? null : $"寄せ先のSubが{folded.Sub}（マスク-1のはず）";
        });

        yield return ("合成: 由来のビットが0ならsub・敵の枠とも不明（null）", () =>
        {
            var p = Parts(1u);
            return p.Sub is null && p.EnemySlot is null && !p.SubFolded
                ? null : $"由来なしなのにsub={p.Sub} enemy={p.EnemySlot} folded={p.SubFolded}";
        });

        yield return ("否定: 誤った実装（＝+1を戻さない）なら、枠番号が1つずれる", () =>
        {
            // 誤った実装の再現: 記録した値（枠番号 + 1）から1を引かずに枠番号として使う
            static int? LegacyEnemySlot(uint state) =>
                EnemySlotPlusOne(state) is 0 ? null : (int)EnemySlotPlusOne(state);
            var legacy = LegacyEnemySlot(Compose(1, 2, enemyPlus1: 1));   // 正しくは枠0
            var now = Parts(Compose(1, 2, enemyPlus1: 1)).EnemySlot;
            if (legacy != 1) return $"誤った実装の再現が1を返していません（{legacy}）——否定テストが効いていない";
            return legacy != now ? null : "誤った実装でも本番の実装と同じ枠番号でした（この試験は空振りです）";
        });

        // 以下はAttackSubAtChildBirthの検査。返すのはレーザーを撃った子の敵が生まれたtickのboss_sub

        yield return ("合成: 攻撃subは「子の敵」が生まれたtickの値を使う（レーザー自身の誕生ではない）", () =>
        {
            // 実際の記録に出る順番を再現する。
            // tick 2: boss_subが6（s6「自機外し緑レーザー」）の間に子の敵（枠5）が生まれる
            // tick 6: boss_subが2（移動）に変わる。子の敵は生きたまま
            // tick 8: 子の敵がレーザーを撃つ
            // 正しい答えはtick 2の6
            var w = LaserChildWindow(tickCount: 12, side: 1,
                                     laserAliveFrom: 8, laserAliveTo: 11,
                                     enemyLocalSlot: 5, enemyAliveFrom: 2, enemyAliveTo: 11,
                                     bossSub: new Dictionary<int, double> { [2] = 6.0, [6] = 2.0 });
            int laserSlot = AnalysisTables.CoordBaseP1Laser;
            var origin = new LaserOriginParts(SubBossChild, false, 5);
            var got = AttackSubAtChildBirth(w, 1, laserSlot, origin, 8);
            return got == 6 ? null : $"{got}（6のはずです。レーザー自身の誕生tick=8 のboss_sub=2 を読んでいないかチェックしてください）";
        });

        yield return ("否定: レーザー自身の誕生tickで読む誤った実装（AttackSubAtBirth）なら、2を返してしまう", () =>
        {
            var w = LaserChildWindow(tickCount: 12, side: 1,
                                     laserAliveFrom: 8, laserAliveTo: 11,
                                     enemyLocalSlot: 5, enemyAliveFrom: 2, enemyAliveTo: 11,
                                     bossSub: new Dictionary<int, double> { [2] = 6.0, [6] = 2.0 });
            int laserSlot = AnalysisTables.CoordBaseP1Laser;
            // 誤った実装の再現: レーザーが生まれたtickのboss_subを読む
            static int? LegacyAtLaserBirth(Window w2, int side2, int slot2, int i2)
            {
                var seg = SlotSegments.At(w2, slot2, i2);
                int at = seg?.Start ?? i2;
                return w2.MainAt(side2 == 1 ? TickWords.Record.P1BossSub : TickWords.Record.P2BossSub, at)
                    is double av ? (int)av : null;
            }
            var legacy = LegacyAtLaserBirth(w, 1, laserSlot, 8);
            var origin = new LaserOriginParts(SubBossChild, false, 5);
            var now = AttackSubAtChildBirth(w, 1, laserSlot, origin, 8);
            if (legacy != 2) return $"誤った実装の再現が2を返していません（{legacy}）——否定テストが効いていない";
            return legacy != now ? null : "誤った実装でも本番の実装と同じ値でした（この試験は空振りです）";
        });

        yield return ("合成: 由来に子の枠（EnemySlot）が無ければnull（子を辿れない）", () =>
        {
            var w = LaserChildWindow(tickCount: 12, side: 1,
                                     laserAliveFrom: 8, laserAliveTo: 11,
                                     enemyLocalSlot: 5, enemyAliveFrom: 2, enemyAliveTo: 11,
                                     bossSub: new Dictionary<int, double> { [2] = 6.0 });
            int laserSlot = AnalysisTables.CoordBaseP1Laser;
            var origin = new LaserOriginParts(SubBossChild, false, null);   // 子の敵の枠が分からない
            var got = AttackSubAtChildBirth(w, 1, laserSlot, origin, 8);
            return got is null ? null : $"子の枠が無いのに{got}を返した（nullのはず）";
        });

        yield return ("合成: 子の枠の占有区間の頭が被弾窓の外（tick 0）ならnull（嘘の値を運ばない）", () =>
        {
            // 子の敵（枠5）は被弾窓の先頭のtick 0から生きている。実際に生まれたのは被弾窓より前なのでtick 0のboss_subは使えない
            var w = LaserChildWindow(tickCount: 12, side: 1,
                                     laserAliveFrom: 8, laserAliveTo: 11,
                                     enemyLocalSlot: 5, enemyAliveFrom: 0, enemyAliveTo: 11,
                                     bossSub: new Dictionary<int, double> { [0] = 2.0, [6] = 6.0 });
            int laserSlot = AnalysisTables.CoordBaseP1Laser;
            var origin = new LaserOriginParts(SubBossChild, false, 5);
            var got = AttackSubAtChildBirth(w, 1, laserSlot, origin, 8);
            return got is null ? null : $"子が被弾窓の頭からの枠なのに{got}を返した（nullのはず）";
        });

        yield return ("否定: 5・6以外に丸めない（子の誕生tickの値をそのまま返す。映姫のsub 3が消えないこと）", () =>
        {
            // 値を5と6に絞らず、読めた値をそのまま返すことを見る。sub 3は映姫の「審判」のレーザーの番号
            var w = LaserChildWindow(tickCount: 12, side: 1,
                                     laserAliveFrom: 8, laserAliveTo: 11,
                                     enemyLocalSlot: 5, enemyAliveFrom: 2, enemyAliveTo: 11,
                                     bossSub: new Dictionary<int, double> { [2] = 3.0 });
            int laserSlot = AnalysisTables.CoordBaseP1Laser;
            var origin = new LaserOriginParts(SubBossChild, false, 5);
            var got = AttackSubAtChildBirth(w, 1, laserSlot, origin, 8);
            return got == 3 ? null : $"{got}（3のはずです。5・6以外をnullへ丸める古いフィルタが戻っていないかチェックしてください）";
        });

        // 以下はClassifyとAttackSubの検査。表にない組み合わせはUnknownになる

        yield return ("Classify: 魔理沙sub 9はBossChild・sub 8はExChild", () =>
        {
            if (Classify(CharMarisa, SubBossChild) != LaserOriginKind.BossChild)
                return "魔理沙sub 9がBossChildにならない";
            return Classify(CharMarisa, SubExChild) == LaserOriginKind.ExChild
                ? null : "魔理沙sub 8がExChildにならない";
        });

        yield return ("Classify: 映姫sub 3はBossDirect（子を介さない審判）", () =>
            Classify(CharEiki, SubBossDirect) == LaserOriginKind.BossDirect
                ? null : "映姫sub 3がBossDirectにならない");

        yield return ("否定: 表に無い組み合わせはUnknownへ落ちる（推測で塗らない）", () =>
        {
            // 表にあるのは魔理沙の8と9、映姫の3だけ
            if (Classify(CharEiki, SubExChild) != LaserOriginKind.Unknown)
                return "映姫sub 8（魔理沙のEx由来の値）がUnknownにならない（表に無いのに拾っている）";
            if (Classify(CharMarisa, SubBossDirect) != LaserOriginKind.Unknown)
                return "魔理沙sub 3（映姫の直接由来の値）がUnknownにならない（表に無いのに拾っている）";
            const int reimu = 0;
            if (Classify(reimu, SubBossChild) != LaserOriginKind.Unknown)
                return "霊夢sub 9がUnknownになりません（16人全称のフィルタになっていないかチェックしてください）";
            return Classify(CharEiki, null) == LaserOriginKind.Unknown
                ? null : "subがnullなのにUnknown以外を返した";
        });

        yield return ("AttackSub: 映姫（BossDirect）は子を辿らず、由来subをそのまま返す", () =>
        {
            // 映姫のレーザーはボス本体が直接撃つので子の敵の枠がない
            var w = LaserChildWindow(tickCount: 12, side: 1,
                                     laserAliveFrom: 2, laserAliveTo: 11,
                                     enemyLocalSlot: 5, enemyAliveFrom: 0, enemyAliveTo: 0,
                                     bossSub: new Dictionary<int, double> { [0] = (double)SubBossDirect });
            int laserSlot = AnalysisTables.CoordBaseP1Laser;
            var origin = new LaserOriginParts(SubBossDirect, false, null);
            var got = AttackSub(w, 1, laserSlot, CharEiki, origin, 2);
            return got == SubBossDirect ? null : $"{got}（{SubBossDirect}のはずです。由来subをそのまま返してください）";
        });

        yield return ("否定: 映姫にAttackSubAtChildBirthを直に流用するとnullになる（子が無いので辿れない）", () =>
        {
            var w = LaserChildWindow(tickCount: 12, side: 1,
                                     laserAliveFrom: 2, laserAliveTo: 11,
                                     enemyLocalSlot: 5, enemyAliveFrom: 0, enemyAliveTo: 0,
                                     bossSub: new Dictionary<int, double> { [0] = (double)SubBossDirect });
            int laserSlot = AnalysisTables.CoordBaseP1Laser;
            var origin = new LaserOriginParts(SubBossDirect, false, null);
            var legacy = AttackSubAtChildBirth(w, 1, laserSlot, origin, 2);
            if (legacy is not null) return $"誤った実装の再現がnullを返していません（{legacy}）——否定テストが効いていない";
            var now = AttackSub(w, 1, laserSlot, CharEiki, origin, 2);
            return legacy != now ? null : "AttackSubAtChildBirthの直の流用でもAttackSubと同じ結果でした（この試験は空振りです）";
        });

        yield return ("AttackSub: 魔理沙（BossChild）はいままでどおり子の誕生tickを辿る", () =>
        {
            var w = LaserChildWindow(tickCount: 12, side: 1,
                                     laserAliveFrom: 8, laserAliveTo: 11,
                                     enemyLocalSlot: 5, enemyAliveFrom: 2, enemyAliveTo: 11,
                                     bossSub: new Dictionary<int, double> { [2] = 6.0, [6] = 2.0 });
            int laserSlot = AnalysisTables.CoordBaseP1Laser;
            var origin = new LaserOriginParts(SubBossChild, false, 5);
            var got = AttackSub(w, 1, laserSlot, CharMarisa, origin, 8);
            return got == 6 ? null : $"{got}（6のはずです。AttackSubAtChildBirthと同じ処理フローを通してください）";
        });

        yield return ("AttackSub: Exの子・分からないは攻撃名を出さない種別なのでnull", () =>
        {
            var w = LaserChildWindow(tickCount: 4, side: 1,
                                     laserAliveFrom: 0, laserAliveTo: 3,
                                     enemyLocalSlot: 5, enemyAliveFrom: 0, enemyAliveTo: 3,
                                     bossSub: new Dictionary<int, double> { [0] = 6.0 });
            int laserSlot = AnalysisTables.CoordBaseP1Laser;
            var ex = new LaserOriginParts(SubExChild, false, 5);
            if (AttackSub(w, 1, laserSlot, CharMarisa, ex, 0) is not null) return "Exの子でnullになっていない";
            var unknown = new LaserOriginParts(null, false, null);
            return AttackSub(w, 1, laserSlot, CharMarisa, unknown, 0) is null
                ? null : "分からないでnullになっていない";
        });
    }

    /// <summary><see cref="AttackSubAtChildBirth"/>の検査に使う被弾窓を合成する。入れるのはレーザーの枠1つ、子の敵の枠1つ、<c>p{side}_boss_sub</c>だけ。</summary>
    /// <remarks>
    /// <c>SlotCount</c>は実際の枠の総数にする。0だと<see cref="BulletOrigin.GlobalEnemySlot"/>が子の敵の枠を範囲外とみなす。
    /// <paramref name="bossSub"/>には値が変わるtickだけを渡す。
    /// </remarks>
    private static Window LaserChildWindow(
        int tickCount, int side, int laserAliveFrom, int laserAliveTo,
        int enemyLocalSlot, int enemyAliveFrom, int enemyAliveTo,
        IReadOnlyDictionary<int, double> bossSub)
    {
        var meta = new WindowMeta
        {
            SessionId = 1, WindowNo = 1, FirstSeq = 1000, FirstFrame = null,
            TickCount = tickCount, SlotCount = CoordRing.SlotCount, Quant = "synth", Hits = [], LostTicks = 0,
        };
        // 実際の記録は毎tick値を持つので次に値が変わるtickまで同じ値で埋める。埋めないと間のtickが欠測になりMainAtがnullを返す
        var main = new Dictionary<string, TickValue[]>(StringComparer.Ordinal);
        var subCol = new TickValue[tickCount];
        Array.Fill(subCol, TickValue.Missing);
        double? carry = null;
        for (int i = 0; i < tickCount; i++)
        {
            if (bossSub.TryGetValue(i, out var v)) carry = v;
            if (carry is double c) subCol[i] = TickValue.Float(c);
        }
        main[side == 1 ? "p1_boss_sub" : "p2_boss_sub"] = subCol;

        int laserSlot = side == 1 ? AnalysisTables.CoordBaseP1Laser : AnalysisTables.CoordBaseP2Laser;
        int enemySlot = (side == 1 ? AnalysisTables.CoordBaseP1Enemy : AnalysisTables.CoordBaseP2Enemy) + enemyLocalSlot;
        var raw = new Dictionary<string, uint[]>(StringComparer.Ordinal);

        var laserSt = new uint[tickCount];
        for (int i = laserAliveFrom; i <= laserAliveTo && i < tickCount; i++) laserSt[i] = 1u;
        raw[CoordRing.ColState(laserSlot)] = laserSt;

        var enemySt = new uint[tickCount];
        for (int i = enemyAliveFrom; i <= enemyAliveTo && i < tickCount; i++) enemySt[i] = 1u;
        raw[CoordRing.ColState(enemySlot)] = enemySt;

        // kind・x・yの列は入れない。SlotSegmentsは列がなければその判定をしないので生きている間が1つの区間になる
        return new Window(meta, new WindowColumns(raw), new MainColumns(main), MainColumns.Empty);
    }
}
