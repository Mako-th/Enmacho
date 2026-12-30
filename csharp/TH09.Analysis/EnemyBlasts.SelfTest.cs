using System.Globalization;
using System.Runtime.CompilerServices;

namespace TH09.Analysis;

public static partial class EnemyBlasts
{
    /// <summary>撃破の爆風の自己検査。<c>null</c> = 合格、文字列 = 不合格の理由。</summary>
    /// <remarks>期待する値は表から読む。表を直したときに検査の数字だけが古くなるのを防ぐため。</remarks>
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ($"母数（増分{ScaleByIndex.Count} / 寿命{LifeByIndex.Count}）", () =>
        {
            if (ScaleByIndex.Count == 0) return "ENEMY_BLAST_SCALEが0行";
            if (LifeByIndex.Count == 0) return "ENEMY_BLAST_LIFEが0行";
            return string.IsNullOrEmpty(Ja) ? "画面に出す名前が空" : null;
        });

        yield return ("増分の表は寿命の表に含まれる（増分だけある種別は形にならない）", () =>
        {
            var orphan = ScaleByIndex.Keys.Where(k => !LifeByIndex.ContainsKey(k))
                                          .OrderBy(k => k).ToList();
            return orphan.Count == 0 ? null
                : "寿命の表に無い種別が増分の表に居る: " + Show(orphan)
                  + "（その種別はShape() がnullになり、増分が誰にも使われない）";
        });

        yield return ("寿命の表の種別はすべて形になる（到達半径も出る）", () =>
        {
            foreach (var idx in LifeByIndex.Keys.OrderBy(k => k))
            {
                var sh = Shape(idx);
                if (sh is null) return $"idx={idx} がnull";
                if (sh.Value.Frames != sh.Value.Life - 1) return $"idx={idx} のFramesがLife-1でない";
                if (!Near(sh.Value.Reach, sh.Value.R0 + sh.Value.Frames * sh.Value.Dr))
                    return $"idx={idx} のReachがR0 + Frames*Drでない";
                if (sh.Value.Wait != AnalysisTables.EnemyBlastWait)
                    return $"idx={idx} のWaitが表と違う";
            }
            return null;
        });

        // 増分は表にない種別でもゲームが決まった値を使うので答えがある。寿命は表にある種別だけを扱う
        yield return ("表の外は 増分が『あり』・寿命が『なし』（この非対称は意図的）", () =>
        {
            int alien = FirstUnknownIndex();
            var dr = Scale(alien);
            if (dr is null) return $"idx={alien} の増分がnull（ゲームは無条件に置く）";
            if (!Near(dr.Value, AnalysisTables.EnemyBlastScaleOther))
                return $"idx={alien} の増分が{dr} ——表の外の値になっていない";
            if (Shape(alien) is not null) return $"idx={alien} に形を返した（出ていないものに答えを用意している）";
            return Radius(alien, AnalysisTables.EnemyBlastWait + 1) is null ? null
                : $"idx={alien} に半径を返した";
        });

        yield return ("種別が読めない被弾窓（null）は増分も形も半径もnull（0に倒さない）", () =>
        {
            if (Scale(null) is not null) return "増分に答えた";
            if (Shape(null) is not null) return "形に答えた";
            return Radius(null, 5) is null && Radius(LifeByIndex.Keys.First(), null) is null
                ? null : "半径に答えた";
        });

        foreach (var idx in LifeByIndex.Keys.OrderBy(k => k))
        {
            var sh = Shape(idx)!.Value;
            yield return ($"idx {idx}: 待機{sh.Wait}Fの間はnull、{sh.Frames}回広がって消える", () =>
            {
                for (int f = 0; f <= sh.Wait; f++)
                    if (Radius(idx, f) is double got)
                        return $"撃破から{f}Fで半径{got}を返した（まだ何も出ていないはず）";
                var first = Radius(idx, sh.Wait + 1);
                if (first is null) return "待機の次のフレームで何も出ない";
                if (!Near(first.Value, sh.R0 + sh.Dr)) return $"1枚目が{first} ≠ {sh.R0 + sh.Dr}";
                var last = Radius(idx, sh.Wait + sh.Frames);
                if (last is null) return "最後のフレームで何も出ない";
                if (!Near(last.Value, sh.Reach)) return $"最後が{last} ≠ 到達半径{sh.Reach}";
                return Radius(idx, sh.Wait + sh.Frames + 1) is null ? null : "寿命を過ぎても消えない";
            });
        }

        yield return ("負の進み数でもnull（0を返さない）", () =>
            Radius(LifeByIndex.Keys.First(), -3) is null ? null : "半径を返した");

        int enemySlot = AnalysisTables.CoordBaseP1Enemy;
        uint kindFairy = 0u;                                    // 0は妖精に分類される
        uint flagsOk = AnalysisTables.CoordFlagEnemyKindIdx;
        int sample = LifeByIndex.Keys.OrderBy(k => k).First();

        uint KindOf(int idx, uint extra) =>
            (((uint)idx & AnalysisTables.CoordEnemyKindIdxMask) << AnalysisTables.CoordEnemyKindIdxShift) | extra;

        uint[] Bits2(double a, double b) =>
            [BitConverter.SingleToUInt32Bits((float)a), BitConverter.SingleToUInt32Bits((float)b)];

        yield return ("合成: 盤の中で枠が 生 → 空 になったら起点が1件", () =>
        {
            var got = ComputeOrigins(enemySlot, 2, [1, 0], [KindOf(sample, kindFairy), 0],
                                     Bits2(0, 0), Bits2(200, 200), [flagsOk, flagsOk]);
            if (got.Count != 1) return $"{got.Count}件（1件のはず）";
            if (got[0].Index != 1) return $"index {got[0].Index}（1のはず）";
            if (got[0].Slot != enemySlot) return $"slot {got[0].Slot}";
            return got[0].Idx == sample ? null : $"idx {got[0].Idx} ≠ {sample}";
        });

        yield return ("合成: 盤の外で消えた枠は起点にしない（去っただけかもしれない）", () =>
        {
            var outside = FieldY1 + 1.0;
            var got = ComputeOrigins(enemySlot, 2, [1, 0], [KindOf(sample, kindFairy), 0],
                                     Bits2(0, 0), Bits2(outside, outside), [flagsOk, flagsOk]);
            return got.Count == 0 ? null : $"{got.Count}件（盤外を撃破と読んでいる）";
        });

        yield return ("合成: 座標がNaNなら起点にしない（死んだ枠のゴミfloat）", () =>
        {
            uint nan = BitConverter.SingleToUInt32Bits(float.NaN);
            var got = ComputeOrigins(enemySlot, 2, [1, 0], [KindOf(sample, kindFairy), 0],
                                     [nan, nan], Bits2(200, 200), [flagsOk, flagsOk]);
            return got.Count == 0 ? null : $"{got.Count}件（NaNを盤の中と読んでいる）";
        });

        yield return ("合成: リリーは起点にしない（ゲームが爆風を作らない）", () =>
        {
            var kd = KindOf(sample, AnalysisTables.CoordEnemyLilyBit);
            var got = ComputeOrigins(enemySlot, 2, [1, 0], [kd, 0],
                                     Bits2(0, 0), Bits2(200, 200), [flagsOk, flagsOk]);
            if (got.Count != 0) return $"{got.Count}件（リリーの爆風を描いている）";
            // 起点にならないのは妖精に分類されないためかをチェックする
            return string.Equals(CoordRing.EnemyClass(EnemySize.CatWord(kd)),
                                 AnalysisTables.EnemyClassLily, StringComparison.Ordinal)
                ? null : "リリーが分類でリリーになっていない（この検査は何も見ていない）";
        });

        yield return ("合成: coord_flagsの列が無い被弾窓は1件も出ない（青に倒さない）", () =>
        {
            var got = ComputeOrigins(enemySlot, 2, [1, 0], [KindOf(sample, kindFairy), 0],
                                     Bits2(0, 0), Bits2(200, 200), null);
            return got.Count == 0 ? null : $"{got.Count}件（種別を読めない被弾窓で描いている）";
        });

        yield return ("合成: 区画のビットが落ちているtickも出ない", () =>
        {
            var got = ComputeOrigins(enemySlot, 2, [1, 0], [KindOf(sample, kindFairy), 0],
                                     Bits2(0, 0), Bits2(200, 200), [0u, 0u]);
            return got.Count == 0 ? null : $"{got.Count}件";
        });

        yield return ("合成: 生き通し／空き通しの枠には起点が無い", () =>
        {
            var kd = KindOf(sample, kindFairy);
            uint y200 = BitConverter.SingleToUInt32Bits(200f);
            var alive = ComputeOrigins(enemySlot, 3, [1, 1, 1], [kd, kd, kd],
                                       [0u, 0u, 0u], [y200, y200, y200],
                                       [flagsOk, flagsOk, flagsOk]);
            if (alive.Count != 0) return $"生き通しで{alive.Count}件";
            var dead = ComputeOrigins(enemySlot, 3, [0, 0, 0], [0, 0, 0],
                                      [0u, 0u, 0u], [0u, 0u, 0u], [flagsOk, flagsOk, flagsOk]);
            return dead.Count == 0 ? null : $"空き通しで{dead.Count}件";
        });

        yield return ("合成: 被弾窓の頭（index 0）は起点にならない（前のtickが無い）", () =>
        {
            var got = ComputeOrigins(enemySlot, 1, [0], [0], [0u], [0u], [flagsOk]);
            return got.Count == 0 ? null : $"{got.Count}件";
        });

        yield return ("VALIDの列が無ければ例外にする（黙って毎tick進めない）", () =>
        {
            var w = WindowCut.Synth(4, new Dictionary<string, TickValue[]>(StringComparer.Ordinal));
            try { AdvanceFlags(w, 1); }
            catch (KeyNotFoundException e) when (e.Message.Contains("p1_hit_list_count", StringComparison.Ordinal))
            { return null; }
            return "例外にならない";
        });

        yield return ("合成: VALIDが落ちているtickは進まない／欠測は進む", () =>
        {
            TickValue[] col = [TickValue.Int(HitlistValid), TickValue.Int(0), TickValue.Missing];
            var adv = ComputeAdvance(3, col);
            if (!adv[0]) return "VALIDが立っているtickで止まっている";
            if (adv[1]) return "VALIDが落ちているtickで進んでいる";
            return adv[2] ? null : "欠測を『止まった』に倒している（読めていないだけ）";
        });

        yield return ("合成: 止まっている間は円が太らない（帯の間の1枚を止める）", () =>
        {
            var sh = Shape(sample)!.Value;
            var origins = new List<EnemyBlastOrigin> { new(0, enemySlot, 0, 0, sample, null, null) };
            // 起点の次の1tickだけ止める。円が消えるのも1tick遅くなる
            int n = sh.Wait + sh.Frames + 4;
            var adv = Enumerable.Repeat(true, n).ToArray();
            adv[1] = false;
            var counts = Accumulate(adv);
            var plain = Accumulate(Enumerable.Repeat(true, n).ToArray());

            int LastTick(int[] c)
            {
                int last = -1;
                for (int i = 0; i < n; i++) if (ComputeAt(origins, c, i).Count > 0) last = i;
                return last;
            }
            int a = LastTick(plain), b = LastTick(counts);
            if (a < 0 || b < 0) return "円が1枚も出ていない（この検査は何も見ていない）";
            return b == a + 1 ? null : $"止めた側の最後が{b}（止めない側は{a}。1tickずれるはず）";
        });

        yield return ("合成: 起点のtickには何も出ない（待機の間）／到達半径まで太る", () =>
        {
            var sh = Shape(sample)!.Value;
            var origins = new List<EnemyBlastOrigin> { new(0, enemySlot, 0, 0, sample, null, null) };
            int n = sh.Wait + sh.Frames + 2;
            var counts = Accumulate(Enumerable.Repeat(true, n).ToArray());
            // 起点のtickを1と数えるので最初のWait個のtickは待機中
            for (int i = 0; i < sh.Wait; i++)
                if (ComputeAt(origins, counts, i).Count != 0)
                    return $"tick {i}（待機中）に円が出た";
            var first = ComputeAt(origins, counts, sh.Wait);
            if (first.Count != 1) return "待機の次のtickに円が出ない";
            // Frameは撃破から数えた進み数で待機も含む
            if (first[0].Frame != sh.Wait + 1) return $"1枚目のFrameが{first[0].Frame}";
            var last = ComputeAt(origins, counts, sh.Wait + sh.Frames - 1);
            if (last.Count != 1) return "最後のtickに円が出ない";
            if (!Near(last[0].R, sh.Reach)) return $"最後の半径{last[0].R} ≠ 到達半径{sh.Reach}";
            return ComputeAt(origins, counts, sh.Wait + sh.Frames).Count == 0 ? null : "消えない";
        });

        yield return ($"母数（記録の枠{SlotCount} / 接尾辞{BlastSuffixes.Length}）", () =>
        {
            if (SlotCount == 0) return "BLAST_BASESが0行";
            if (BlastSuffixes.Length == 0) return "BLAST_SUFFIXESが0行";
            if (ColXAt < 0 || ColYAt < 0 || ColKindAt < 0 || ColWordAt < 0)
                return "接尾辞を引けない（表の並びが変わった）: " + string.Join(",", BlastSuffixes);
            // 列名が重なると例外にならずに別の枠の値を読む
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (int k = 0; k < SlotCount; k++)
                for (int c = 0; c < BlastSuffixes.Length; c++)
                    if (!names.Add(BlastCol(k, c))) return "列名が重複している: " + BlastCol(k, c);
            return names.Count == SlotCount * BlastSuffixes.Length ? null
                : $"列名が{names.Count}本（{SlotCount} × {BlastSuffixes.Length}のはず）";
        });

        yield return ("母数（凡例の文言2本が空でない）", () =>
        {
            var all = new (string Name, string Text)[]
            {
                ("Ja", Ja), ("NoKindNote", NoKindNote),
            };
            var empty = all.Where(t => string.IsNullOrEmpty(t.Text)).Select(t => t.Name).ToList();
            return empty.Count > 0 ? "空の文言: " + string.Join(",", empty) : null;
        });

        yield return ("爆風の通番は範囲外で落ちる（エラーを出さずに別の枠の列名を返さない）", () =>
        {
            static string? Throws(Func<string> f)
            {
                try { var got = f(); return "落ちずに" + got + "を返した"; }
                catch (ArgumentException) { return null; }
            }
            return Throws(() => BlastCol(-1, ColXAt))
                ?? Throws(() => BlastCol(SlotCount, ColXAt))
                ?? Throws(() => BlastCol(0, BlastSuffixes.Length))
                ?? Throws(() => BlastCol(0, -1));
        });

        yield return ("空きの語（0）と読めない語は爆風ではない", () =>
        {
            if (WordParts(0u) is not null) return "空きの語0を爆風と読んだ";
            if (WordParts(null) is not null) return "nullを爆風と読んだ";
            // 爆風があることを示すビットだけが1の値。ほかの項目が全部0でも爆風として扱う
            var bare = WordParts(AnalysisTables.CoordBlastPresent);
            if (bare is null) return "PRESENTだけの語を空きと読んだ";
            if (bare.Value.EnemySlot is not null) return "枠が0の語で枠番号を答えた";
            return bare.Value.PosOk ? "POS_OKが立っていないのにtrue" : null;
        });

        // 値は検査の中で組み立てる。本番と同じ関数で作るとビットの位置を間違えても結果が合ってしまう
        uint RawWord(uint side0, uint enemyField, uint idxField, bool posOk)
        {
            uint v = AnalysisTables.CoordBlastPresent;
            v |= (side0 & AnalysisTables.CoordBlastSideMask) << AnalysisTables.CoordBlastSideShift;
            v |= (enemyField & AnalysisTables.CoordBlastEnemyMask) << AnalysisTables.CoordBlastEnemyShift;
            v |= (idxField & AnalysisTables.CoordBlastIdxMask) << AnalysisTables.CoordBlastIdxShift;
            if (posOk) v |= AnalysisTables.CoordBlastPosOk;
            return v;
        }

        yield return ("語の区画が混ざらない（サイド / 枠 / 種別 / POS_OKを総当たり）", () =>
        {
            foreach (uint side0 in new uint[] { 0, 1 })
                foreach (uint ef in new uint[] { 1, 2, (uint)AnalysisTables.CoordEnemySlots })
                    foreach (uint idxf in new uint[] { 0, 1, 3, 0xFF })
                        foreach (bool posOk in new[] { true, false })
                        {
                            var got = WordParts(RawWord(side0, ef, idxf, posOk));
                            if (got is null) return "PRESENTが立っているのにnull";
                            var v = got.Value;
                            if (v.Side != (int)side0) return $"サイドが{v.Side}（{side0}のはず）";
                            if (v.Idx != (int)idxf) return $"種別が{v.Idx}（{idxf}のはず）";
                            if (v.PosOk != posOk) return "POS_OKが違う";
                            if (v.EnemySlot is null) return "枠がnullになった";
                        }
            return null;
        });

        yield return ("敵の枠0と『不明』を混ぜない（記録の +1を戻すのは1か所）", () =>
        {
            // 記録の0は「枠が分からない」。枠0と答えてはいけない
            if (WordParts(RawWord(0, 0, 0, true))!.Value.EnemySlot is int z)
                return $"記録0を枠{z}と答えた（0を『不明』に使っている）";
            // 枠0を表す記録があるか。記録は枠番号に1を足した値なので1を引き忘れると見つからない
            int? zero = null;
            for (uint ef = 1; ef <= (uint)AnalysisTables.CoordEnemySlots; ef++)
                if (WordParts(RawWord(0, ef, 0, true))!.Value.EnemySlot == 0) { zero = (int)ef; break; }
            if (zero is null) return "枠0になる記録が1つも無い（+1を戻していない）";
            // 最後の枠まで表せるか
            int last = AnalysisTables.CoordEnemySlots - 1;
            var top = WordParts(RawWord(0, (uint)(zero.Value + last), 0, true))!.Value.EnemySlot;
            if (top != last) return $"最後の枠が{top}（{last}のはず）";
            for (int k = 0; k < 4; k++)
            {
                var a = WordParts(RawWord(0, (uint)(zero.Value + k), 0, true))!.Value.EnemySlot;
                if (a != k) return $"記録{zero.Value + k}が枠{a}（{k}のはず）";
            }
            return null;
        });

        // 盤面の中で敵が死ぬ同じ場面を爆風の記録がある被弾窓とない被弾窓で作る。違いは記録があるかだけにする
        const int SynN = 40, SynAt = 10, SynGhostSlot = 7, SynFairySlot = 3;
        // 幽霊の分類のビットのうち、いちばん下の1つ
        const uint GhostCat = AnalysisTables.CoordEnemyGhostMask
                              & (~AnalysisTables.CoordEnemyGhostMask + 1u);
        int recIdx = LifeByIndex.Keys.OrderBy(k => k).Last();

        static uint F32(double v) => BitConverter.SingleToUInt32Bits((float)v);

        Dictionary<string, uint[]> MakeSyn(bool withRecord, uint cat, int idx, double cx, double cy)
        {
            var d = new Dictionary<string, uint[]>(StringComparer.Ordinal);
            uint fl = AnalysisTables.CoordFlagEnemyKindIdx;
            if (withRecord) fl |= AnalysisTables.CoordFlagEnemyBlast;
            d[AnalysisTables.CoordFlagsColumn] = Enumerable.Repeat(fl, SynN).ToArray();

            // 敵の枠。SynAtより前は生存し、SynAtからは空き。爆風の記録がない被弾窓では枠が空いたtickを起点にする
            int es = AnalysisTables.CoordBaseP1Enemy + SynGhostSlot;
            uint kw = cat | (((uint)idx & AnalysisTables.CoordEnemyKindIdxMask)
                             << AnalysisTables.CoordEnemyKindIdxShift);
            d[CoordRing.ColState(es)] = Enumerable.Range(0, SynN).Select(i => i < SynAt ? 1u : 0u).ToArray();
            d[CoordRing.ColKind(es)] = Enumerable.Range(0, SynN).Select(i => i < SynAt ? kw : 0u).ToArray();
            d[CoordRing.ColX(es)] = Enumerable.Range(0, SynN).Select(i => i < SynAt ? F32(20.0) : 0u).ToArray();
            d[CoordRing.ColY(es)] = Enumerable.Range(0, SynN).Select(i => i < SynAt ? F32(200.0) : 0u).ToArray();

            // 爆風の枠。0 = 空き
            for (int k = 0; k < SlotCount; k++)
                for (int c = 0; c < BlastSuffixes.Length; c++)
                    d[BlastCol(k, c)] = new uint[SynN];
            if (withRecord)
            {
                // 同じtickに通番0を2P、通番1を1Pにする。通番の順とサイドをそろえると通番からサイドを決める誤った実装でも合格してしまう
                d[BlastCol(1, ColXAt)][SynAt] = F32(cx);
                d[BlastCol(1, ColYAt)][SynAt] = F32(cy);
                d[BlastCol(1, ColKindAt)][SynAt] = cat;
                d[BlastCol(1, ColWordAt)][SynAt] =
                    RawWord(0, (uint)(SynGhostSlot + AnalysisTables.CoordBlastEnemyBias), (uint)idx, true);
                d[BlastCol(0, ColXAt)][SynAt] = F32(-30.0);
                d[BlastCol(0, ColYAt)][SynAt] = F32(100.0);
                d[BlastCol(0, ColWordAt)][SynAt] =
                    RawWord(1, (uint)(SynFairySlot + AnalysisTables.CoordBlastEnemyBias), 0, true);
            }
            return d;
        }

        static Func<string, uint[]?> Col(Dictionary<string, uint[]> d) =>
            n => d.TryGetValue(n, out var v) ? v : null;

        static List<int> Enemies(int side) =>
            Enumerable.Range(side == 1 ? AnalysisTables.CoordBaseP1Enemy
                                       : AnalysisTables.CoordBaseP2Enemy,
                             AnalysisTables.CoordEnemySlots).ToList();

        yield return ("合成v8: 記録された幽霊の爆風が、そのまま起点になる", () =>
        {
            var d = MakeSyn(true, GhostCat, recIdx, 21.5, 201.5);
            var col = Col(d);
            if (!ComputeHasRecord(col)) return "v8の被弾窓を『記録していない』と答えた";
            var got = ComputeOriginsFor(SynN, 1, Enemies(1), col);
            if (got.Count != 1) return $"1Pの爆風が{got.Count}件（1件のはず）";
            var e = got[0];
            if (e.Index != SynAt) return $"tickが{e.Index}（{SynAt}のはず）";
            int want = AnalysisTables.CoordBaseP1Enemy + SynGhostSlot;
            if (e.Slot != want) return $"敵の枠が{e.Slot}（{want}のはずです。+1の戻し忘れを疑います）";
            if (e.Idx != recIdx) return $"種別が{e.Idx}（{recIdx}のはず）";
            if (e.PosOk != true) return $"POS_OKが{e.PosOk}";
            // 中心は記録した値になる。敵の枠に残る最後の位置（20, 200）ではない
            if (!Near(e.X, 21.5) || !Near(e.Y, 201.5))
                return $"中心が{e.X}/{e.Y}（記録した21.5/201.5のはずです。敵枠の位置を読んでいます）";
            if (e.Kind != GhostCat) return $"kindが{e.Kind}（幽霊の{GhostCat}のはず）";
            return null;
        });

        yield return ("合成v8: サイドは語のbit1で分かれる（通番の位置では割れない）", () =>
        {
            var col = Col(MakeSyn(true, GhostCat, recIdx, 21.5, 201.5));
            var a = ComputeOriginsFor(SynN, 1, Enemies(1), col);
            var b = ComputeOriginsFor(SynN, 2, Enemies(2), col);
            if (a.Count != 1 || b.Count != 1) return $"サイドごとの件数が{a.Count} / {b.Count}（1 / 1のはず）";
            int want = AnalysisTables.CoordBaseP2Enemy + SynFairySlot;
            if (b[0].Slot != want) return $"2Pの枠が{b[0].Slot}（{want}のはず）";
            return Near(b[0].X, -30.0) ? null : $"2Pの中心が{b[0].X}（-30.0のはず）";
        });

        yield return ("合成v8: 32枠すべて空きでも『記録している被弾窓』（0個と未記録は別）", () =>
        {
            var d = MakeSyn(true, GhostCat, recIdx, 21.5, 201.5);
            for (int k = 0; k < SlotCount; k++) d[BlastCol(k, ColWordAt)] = new uint[SynN];
            var col = Col(d);
            if (!ComputeHasRecord(col)) return "全部空きにしたら『記録していない被弾窓』になった";
            var a = ComputeOriginsFor(SynN, 1, Enemies(1), col);
            var b = ComputeOriginsFor(SynN, 2, Enemies(2), col);
            return a.Count == 0 && b.Count == 0 ? null : $"{a.Count} / {b.Count}件出た";
        });

        yield return ("合成: 列はあるが区画のビットが無い被弾窓は『未記録』＝推論へ落ちる", () =>
        {
            var d = MakeSyn(true, GhostCat, recIdx, 21.5, 201.5);
            d[AnalysisTables.CoordFlagsColumn] =
                Enumerable.Repeat(AnalysisTables.CoordFlagEnemyKindIdx, SynN).ToArray();
            var col = Col(d);
            if (ComputeHasRecord(col))
                return "フラグが無い被弾窓を『記録している』と答えた"
                       + "（フックが刺さらなかった走行を『爆風0個』と読んでしまう）";
            var got = ComputeOriginsFor(SynN, 1, Enemies(1), col);
            return got.Count == 0 ? null : $"推論へ落ちたのに{got.Count}件出た（幽霊のはず）";
        });

        yield return ("合成v8: 記録の処理フローは盤の外の爆風も返す（推論のふるいを掛けない）", () =>
        {
            var col = Col(MakeSyn(true, GhostCat, recIdx, 0.0, FieldY1 + 50.0));
            var got = ComputeOriginsFor(SynN, 1, Enemies(1), col);
            if (got.Count != 1) return $"{got.Count}件（盤外でも1件のはず）";
            return Near(got[0].Y, FieldY1 + 50.0) ? null : $"中心が{got[0].Y}";
        });

        yield return ("合成v8: 記録の処理フローは種別を語から取る（coord_flagsのガードを通さない）", () =>
        {
            var d = MakeSyn(true, GhostCat, recIdx, 21.5, 201.5);
            // 爆風のビットだけを残し、種別インデックスを記録していないことにする
            d[AnalysisTables.CoordFlagsColumn] =
                Enumerable.Repeat(AnalysisTables.CoordFlagEnemyBlast, SynN).ToArray();
            var got = ComputeOriginsFor(SynN, 1, Enemies(1), Col(d));
            if (got.Count != 1) return $"{got.Count}件（1件のはず）";
            return got[0].Idx == recIdx ? null : $"種別が{got[0].Idx}（{recIdx}のはず）";
        });

        yield return ("否定: 誤った実装（待機を引かない）なら撃破の直後に円が出る", () =>
        {
            var sh = Shape(sample)!.Value;
            double? LegacyRadius(int f) =>
                f < 1 || f > sh.Frames ? null : sh.R0 + f * sh.Dr;

            if (LegacyRadius(1) is null)
                return "誤った実装が落ちません（再現が間違っています。否定テストの意味がありません）";
            if (Radius(sample, 1) is double got)
                return $"本番の実装も撃破の直後に半径{got}を返した（待機を引いていない）";
            // 円が消えるのも待機の分だけ遅くなる
            return Radius(sample, sh.Wait + sh.Frames) is not null
                   && LegacyRadius(sh.Wait + sh.Frames) is null
                ? null : "待機ぶんの後ろずれが起きていない";
        });

        yield return ("否定: 誤った実装（f <= 0に0を返す）なら『半径0の円』が生まれる", () =>
        {
            var sh = Shape(sample)!.Value;
            double LegacyRadius(int since)
            {
                int f = since - sh.Wait;
                return f < 1 ? 0.0 : sh.R0 + f * sh.Dr;
            }
            if (LegacyRadius(0) != 0.0) return "誤った実装が落ちない（再現が間違っている）";
            return Radius(sample, 0) is null ? null : "本番の実装も待機中に値を返している";
        });

        yield return ("否定: 誤った実装（表の外にlife = idx + 8を当てる）なら出ていない種別に答える", () =>
        {
            int alien = FirstUnknownIndex();
            // 誤った実装: 表を使わず、ゲームの計算（0x0041044C movsblと0x00410451 add $0x8）だけで寿命を求める。
            // ゲームの動作とは合うが記録に出たことのない種別にも寿命を答えてしまう。本番の実装はその種別には答えない
            int LegacyLife(int idx) => idx + 8;
            if (LegacyLife(alien) <= 0) return "誤った実装が落ちない（再現が間違っている）";
            if (Shape(alien) is not null) return $"本番の実装もidx={alien} に形を返した";
            // 表にある種別では寿命が一致するか。一致しなければ誤った実装の作り方が間違っている
            var mismatch = LifeByIndex.Where(kv => LegacyLife(kv.Key) != kv.Value)
                                      .Select(kv => kv.Key).OrderBy(k => k).ToList();
            return mismatch.Count == 0 ? null
                : "表の中で誤った実装と本番の実装の寿命が食い違う: " + Show(mismatch)
                  + "（表か、読み方の前提のどちらかが動いている）";
        });

        yield return ("否定: 誤った実装（枠が空いたら全部撃破）なら盤外の離脱まで爆風になる", () =>
        {
            var outside = FieldY1 + 1.0;
            // 枠が空いたかだけを見て、盤面の中かを見ない実装
            bool LegacyIsKill(uint[] st) =>
                CoordRing.SlotIsAlive(enemySlot, st[0]) && !CoordRing.SlotIsAlive(enemySlot, st[1]);
            uint[] state = [1, 0];
            if (!LegacyIsKill(state)) return "誤った実装が落ちない（再現が間違っている）";
            var got = ComputeOrigins(enemySlot, 2, state, [KindOf(sample, kindFairy), 0],
                                     Bits2(0, 0), Bits2(outside, outside), [flagsOk, flagsOk]);
            return got.Count == 0 ? null : "本番の実装も盤外を撃破と読んでいる";
        });

        yield return ("否定: 誤った実装（記録があっても推論へ倒す）ならv8の被弾窓で幽霊の爆風が丸ごと消える", () =>
        {
            // 爆風の記録を見ず、いつも枠が空いたtickを起点にする実装
            List<EnemyBlastOrigin> Legacy(Func<string, uint[]?> c, int side)
            {
                var made = new List<EnemyBlastOrigin>();
                var fl = c(AnalysisTables.CoordFlagsColumn);
                foreach (var slot in Enemies(side))
                    made.AddRange(ComputeOrigins(slot, SynN, c(CoordRing.ColState(slot)),
                                                 c(CoordRing.ColKind(slot)), c(CoordRing.ColX(slot)),
                                                 c(CoordRing.ColY(slot)), fl));
                return made;
            }

            var ghost = Col(MakeSyn(true, GhostCat, recIdx, 21.5, 201.5));
            var legacyGhost = Legacy(ghost, 1);
            if (legacyGhost.Count != 0)
                return $"誤った実装が幽霊を{legacyGhost.Count}件出しました（再現が間違っています。否定の意味がありません）";

            // 同じ場面を妖精にすると1件になる。幽霊で0件になるのは処理が壊れているためではない
            var fairy = Col(MakeSyn(true, 0u, recIdx, 21.5, 201.5));
            var legacyFairy = Legacy(fairy, 1);
            if (legacyFairy.Count != 1)
                return $"誤った実装が妖精を{legacyFairy.Count}件（1件のはずです）"
                       + "——推論の処理フローそのものが死んでいます。この0は『幽霊を落とした』の証拠になりません";

            var got = ComputeOriginsFor(SynN, 1, Enemies(1), ghost);
            if (got.Count != 1) return $"本番の実装が{got.Count}件（1件のはずです。記録の処理フローへ分岐していません）";
            if (got[0].Kind != GhostCat) return "本番の実装が返したのは幽霊ではない";
            // 中心も違う。記録なら21.5、敵の枠の最後の位置なら20.0
            return Near(got[0].X, 21.5) ? null
                : $"中心が{got[0].X}（記録の21.5のはず ——推論の位置を読んでいる）";
        });

        yield return ("否定: 誤った実装（推論の処理フローを消す）ならv7以前の被弾窓が1個も描けなくなる", () =>
        {
            // 爆風の列がない被弾窓
            var d = MakeSyn(false, 0u, recIdx, 0, 0);
            for (int k = 0; k < SlotCount; k++)
                for (int c = 0; c < BlastSuffixes.Length; c++)
                    d.Remove(BlastCol(k, c));
            var col = Col(d);
            if (ComputeHasRecord(col)) return "列が無い被弾窓を『記録している』と答えた";
            // 爆風の記録だけを使う実装
            var legacy = ComputeOriginsRecorded(SynN, 1, col);
            if (legacy.Count != 0)
                return $"誤った実装が{legacy.Count}件出した（再現が間違っている）";
            // 記録がなければ枠が空いたtickを起点にするので1件描ける
            var got = ComputeOriginsFor(SynN, 1, Enemies(1), col);
            return got.Count == 1 ? null
                : $"本番の実装が{got.Count}件（1件のはずです。推論の処理フローが効いていません）";
        });
    }

    /// <summary>寿命の表にない最初の種別。</summary>
    private static int FirstUnknownIndex() =>
        Enumerable.Range(0, 256).First(k => !LifeByIndex.ContainsKey(k));

    /// <summary>増分に小数があるので誤差を許して比べる。</summary>
    private static bool Near(double a, double b) => Math.Abs(a - b) < 1e-9;

    private static string Show(IEnumerable<int> xs) => "{" + string.Join(",", xs) + "}";
}
