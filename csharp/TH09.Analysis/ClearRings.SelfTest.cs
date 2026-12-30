using System.Globalization;
using System.Runtime.CompilerServices;

namespace TH09.Analysis;

public static partial class ClearRings
{
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ($"母数（弾消しリングの種別{KindCount} / 名前{Ja.Count}）", () =>
        {
            if (KindCount == 0) return "CLEAR_RING_KINDSが0行。作成物を引けていない";
            if (Ja.Count == 0) return "CLEAR_RING_JAが0行。作成物を引けていない";
            return null;
        });

        yield return ("形の表と名前の表が同じ種別を持っている（片方だけ増えたら落ちる）", () =>
        {
            var noJa = Kinds.Where(k => KindLabel(k) is null).ToList();
            var noShape = Ja.Keys.Where(k => Shape(k) is null).ToList();
            if (noJa.Count > 0) return "名前が無い種別: " + string.Join(",", noJa);
            if (noShape.Count > 0) return "形が無い種別: " + string.Join(",", noShape);
            return null;
        });

        yield return ("爆風が混ざっていない（消せるものが違う ＝ 別の出来事）", () =>
        {
            var bad = Ja.Where(kv => kv.Value.Contains("爆風", StringComparison.Ordinal))
                        .Select(kv => kv.Key).ToList();
            return bad.Count == 0 ? null
                 : "爆風がこの表に入っている: " + string.Join(",", bad)
                   + "（カードアタックは種類を問わず消す / 爆風は白弾だけ。ENEMY_BLAST_* 側へ）";
        });

        yield return ("どの種別も2フレーム以上・広がる（ラウンド終了のリングは表に入れない）", () =>
        {
            foreach (var s in Table)
            {
                if (s.Frames < 1)
                    return $"{s.Kind}はFrames={s.Frames}（1度も描かれません。表の意味が変わった可能性があります）";
                if (s.Dr <= 0)
                    return $"{s.Kind}はDr={s.Dr}（広がらないリング。ラウンド終了の演出が混ざっていないか）";
            }
            return null;
        });

        yield return ("カードのレベルも被弾も、表の鍵に着地する", () =>
        {
            foreach (var lv in new[] { CardLevel.C2, CardLevel.C3, CardLevel.C4 })
                if (Shape(RingKindOf(lv)) is null) return $"{lv}の鍵が表に無い";
            return Shape(KindHit) is null ? "hitの鍵が表に無い" : null;
        });

        yield return ("凡例の文言が空でない（1行に畳んだ見出しと「何で出るか」）", () =>
            !string.IsNullOrEmpty(LegendJa) && !string.IsNullOrEmpty(SourcesJa)
                ? null : "空。凡例に出せない");

        yield return ("読む語がRECORD_FIELDSに在る（綴りを人の目で守らない）", () =>
        {
            var known = new HashSet<string>(TimelineDecode.RecordFields, StringComparer.Ordinal);
            var miss = new[] { 1, 2 }.SelectMany(WordsRead).Where(x => !known.Contains(x)).ToList();
            return miss.Count == 0 ? null : "主リングに無い語を読もうとしている: " + string.Join(",", miss);
        });

        yield return ("表に無い種別はnull（半径0を返さない）", () =>
        {
            if (Shape("no_such_ring") is not null) return "形が返った";
            if (Radius("no_such_ring", 1) is not null) return "半径が返った";
            if (KindLabel("no_such_ring") is not null) return "名前が返った";
            return Shape(null) is null && Radius(null, 1) is null ? null : "nullで落ちるか値が返る";
        });

        yield return ("frameは1起点（出現したframeのr0は誰にも使われない）", () =>
        {
            foreach (var s in Table)
            {
                if (s.Radius(0) is not null) return $"{s.Kind}: frame 0に半径が出た";
                if (s.Radius(-1) is not null) return $"{s.Kind}: 負のframeに半径が出た";
                if (s.Radius(1) != s.R0 + s.Dr) return $"{s.Kind}: 1枚目がr0 + drでない";
            }
            return null;
        });

        yield return ("最後の1枚を越えたらnull（lifeではなくlife − 1で切る）", () =>
        {
            foreach (var s in Table)
            {
                // Framesと比べると実装と同じ式になるので表のLifeから計算する
                int last = s.Life - 1;
                if (s.Radius(last) is null) return $"{s.Kind}: 最後の1枚（life − 1）が描けない";
                if (s.Radius(s.Life) is not null) return $"{s.Kind}: lifeぶん描いている（1枚長い）";
                if (s.Radius(last) != s.Reach) return $"{s.Kind}: 到達半径が最後の1枚と食い違う";
                if (s.Frames != last) return $"{s.Kind}: Frames={s.Frames}（life − 1 ＝ {last}のはず）";
            }
            return null;
        });

        yield return ("否定: 誤った実装（lifeぶん描く）なら最後の1枚が余分に出る", () =>
        {
            // 誤った実装: 寿命が0になったフレームも描く
            static double? Legacy(ClearRingShape s, int f) =>
                f < 1 || f > s.Life ? null : s.R0 + f * s.Dr;
            foreach (var s in Table)
            {
                if (Legacy(s, s.Life) is null)
                    return $"{s.Kind}: 誤った実装の再現が想定の誤りを出していない（否定テストの意味が無い）";
                if (s.Radius(s.Life) is not null)
                    return $"{s.Kind}: 本番の実装もlifeぶん描いている"
                           + "（0x41C95Eで枠が返るフレームの半径は当たり判定に一度も使われない）";
            }
            return null;
        });

        yield return ("否定: 誤った実装（frameを0起点で数える）なら半径が1段小さい", () =>
        {
            if (Shape(KindHit) is not ClearRingShape s) return "hitが表に無い";
            double Legacy(int f) => s.R0 + (f - 1) * s.Dr;
            if (Legacy(1) != s.R0) return "誤った実装の再現が想定の誤りを出していない（否定テストの意味が無い）";
            if (s.Radius(1) != s.R0 + s.Dr) return "本番の実装がr0 + 1*drになっていない";
            return Legacy(1) != s.Radius(1) ? null : "誤った実装と本番の実装が同じ値（drが0の種別を見ている）";
        });

        yield return ("否定: 誤った実装（範囲外に0を返す）なら『描かない』が『半径0で描く』になる", () =>
        {
            double Legacy(string kind, int f) => Radius(kind, f) ?? 0.0;
            if (Legacy(KindHit, 9999) != 0.0 || Legacy("no_such_ring", 1) != 0.0)
                return "誤った実装の再現が想定の誤りを出していない（否定テストの意味が無い）";
            // 誤った実装は2個とも描き、正しい実装はどちらも描かない
            int legacyDrawn = new[] { (KindHit, 9999), ("no_such_ring", 1) }
                              .Count(t => Legacy(t.Item1, t.Item2) >= 0.0);
            int drawn = new[] { (KindHit, 9999), ("no_such_ring", 1) }
                        .Count(t => Radius(t.Item1, t.Item2) is not null);
            if (legacyDrawn != 2) return "誤った実装が2個描かない（再現が違う）";
            return drawn == 0 ? null : $"本番の実装が{drawn}個描いている";
        });

        yield return ("合成: クイックのC2が1枚目から到達半径まで伸びて、その次で消える", () =>
        {
            if (Shape("c2") is not ClearRingShape c2) return "c2が表に無い";
            // Framesを使うと実装と同じ式になるので表のLifeから計算する
            int frames = c2.Life - 1;
            double reach = c2.R0 + frames * c2.Dr;
            int start = 3;
            var sc = Synthetic(n: start + frames + 3, dropAt: start, before: 250.0, after: 0.0);

            var org = sc.Origins(1);
            if (org.Count != 1) return $"起点が{org.Count}件（1件のはず）";
            if (org[0].Index != start) return $"起点が{org[0].Index}（{start}のはず）";
            if (org[0].Kind != "c2") return "種別がc2でない: " + org[0].Kind;
            if (org[0].Source != ClearRingSource.Quick) return "クイックになっていない";

            var at = sc.At(start, 1);
            if (at.Count != 1) return $"発動tickに{at.Count}個（1個のはず）";
            if (at[0].Frame != 1) return $"発動tickのframeが{at[0].Frame}（1のはず）";
            if (at[0].R != c2.R0 + c2.Dr) return "発動tickの半径がr0 + drでない";
            if (at[0].X != 10.0 || at[0].Y != 20.0) return "中心が自機位置でない";
            if (at[0].Pre) return "被弾窓の中の発動がpreになっている";

            var last = sc.At(start + frames - 1, 1);
            if (last.Count != 1) return "最後の1枚が出ていない";
            if (last[0].Frame != frames) return $"最後のframeが{last[0].Frame}（{frames}のはず）";
            if (last[0].R != reach) return $"最後の半径が{last[0].R}（{reach}のはず）";
            if (last[0].Frames != frames) return $"Framesが{last[0].Frames}（{frames}のはず）";
            return sc.At(start + frames, 1).Count == 0 ? null : "lifeぶん描いている（1枚長い）";
        });

        yield return ("合成: リングは撃ったサイドにしか出ない", () =>
        {
            var sc = Synthetic(n: 20, dropAt: 3, before: 250.0, after: 0.0);
            if (sc.At(5, 1).Count != 1) return "1Pに出ていない";
            return sc.At(5, 2).Count == 0 ? null : "2Pのサイドに漏れている";
        });

        yield return ("合成: 被弾窓の頭より前の発動も出る（Pre / Originが負）", () =>
        {
            // ゲージはtick -3まで250でtick -2から0
            var sc = new Scan(CardEvents.FakeExt.Quiet(6, 5)
                .With("p1_gauge", i => i < -2 ? 250.0 : 0.0)
                .With("p1_pos_x", i => i < 0 ? -7.0 : 0.0)
                .With("p1_pos_y", i => i < 0 ? 99.0 : 0.0)
                .With("p1_hit_list_count", _ => HitListValid));

            var org = sc.Origins(1);
            if (org.Count != 1) return $"起点が{org.Count}件（1件のはず）";
            if (org[0].Index != -2) return $"起点が{org[0].Index}（−2のはず）";

            var at = sc.At(0, 1);
            if (at.Count != 1) return $"被弾窓の頭に{at.Count}個（1個のはず）";
            if (!at[0].Pre) return "Preが立っていない（シークバーに点が無いことを画面が言えない）";
            if (at[0].Origin != -2) return $"Originが{at[0].Origin}";
            if (at[0].Frame != 3) return $"frameが{at[0].Frame}（−2..0の3のはず）";
            // 中心は出たtickの自機の位置。被弾窓の中の0.0ではない
            return at[0].X == -7.0 && at[0].Y == 99.0 ? null : "中心が出現tickの位置でない";
        });

        yield return ("合成: スペルポイント由来（ゲージが減らない発動）はリングを1個も作らない", () =>
        {
            var sc = new Scan(CardEvents.FakeExt.Quiet(20, 0)
                .With("p1_gauge", _ => 500.0)
                .With("p1_spell_attacks", i => i < 5 ? 0.0 : 1.0)
                .With("p1_pos_x", _ => 0.0)
                .With("p1_pos_y", _ => 0.0)
                .With("p1_hit_list_count", _ => HitListValid));
            if (sc.Origins(1).Count != 0) return "起点が出ている";
            return sc.At(10, 1).Count == 0 ? null : "盤面に円が出ている";
        });

        yield return ("合成: 被弾リングは『やられを抜けたtick』（被弾tick + 1ではない）", () =>
        {
            const int enter = 2, leave = 7;
            var sc = new Scan(CardEvents.FakeExt.Quiet(20, 0)
                .With("p1_player_state", i => i >= enter && i < leave ? PlayerStateDown : 0.0)
                .With("p1_pos_x", _ => 0.0)
                .With("p1_pos_y", _ => 0.0)
                .With("p1_hit_list_count", _ => HitListValid));

            var org = sc.Origins(1);
            if (org.Count != 1) return $"起点が{org.Count}件（1件のはず）";
            if (org[0].Source != ClearRingSource.Hit) return "被弾になっていない";
            // 被弾のリングには推定で決めるものがない。空文字ではなくnullにする
            if (org[0].Note is not null) return "被弾の起点に注記が付いている: " + org[0].Note;
            var drawn = sc.At(leave, 1);
            if (drawn.Count != 1) return $"被弾のtickに{drawn.Count}個";
            if (drawn[0].Note is not null) return "被弾の円に注記が付いている: " + drawn[0].Note;
            // 誤った実装: 被弾した次のtickに出す
            int legacy = enter + 1;
            if (org[0].Index == legacy) return "誤った実装（被弾tick + 1）と同じ位置に出ている";
            return org[0].Index == leave ? null : $"起点が{org[0].Index}（{leave}のはず）";
        });

        yield return ("否定: 誤った実装（VALIDの欠測を『進んでいない』に倒す）ならリングが伸びない", () =>
        {
            var sc = Synthetic(n: 20, dropAt: 3, before: 250.0, after: 0.0, valid: false);
            bool Legacy(double? v) => v is not null && ((long)v.Value & HitListValid) != 0;
            if (Legacy(null)) return "誤った実装の再現が想定の誤りを出していない（否定テストの意味が無い）";
            var at = sc.At(6, 1);
            if (at.Count != 1) return "欠測のtickでリングが消えている（欠測を止まったと読んでいる）";
            return at[0].Frame == 4 ? null : $"frameが{at[0].Frame}（3..6の4のはず）";
        });

        yield return ("累積で数えたframeが、素朴に数えたものと1件も違わない", () =>
        {
            // 3tickに1回だけリングが進むようにする
            var sc = new Scan(CardEvents.FakeExt.Quiet(40, 0)
                .With("p1_gauge", i => i < 4 ? 250.0 : 0.0)
                .With("p1_pos_x", _ => 0.0)
                .With("p1_pos_y", _ => 0.0)
                .With("p1_hit_list_count", i => i % 3 == 0 ? HitListValid : 0.0));
            var flags = sc.Adv(1);
            int n = 0;
            for (int start = 0; start < 40; start++)
                for (int i = start; i < 40; i++)
                {
                    int naive = 0;                                    // 1tickずつ数える
                    for (int j = start; j <= i; j++) if (flags[j]) naive++;
                    if (sc.FrameOf(1, start, i) != naive)
                        return $"start={start} i={i} で{sc.FrameOf(1, start, i)} ≠ {naive}";
                    n++;
                }
            return n > 0 ? null : "1組も突き合わせていない（母数0）";
        });

        yield return ("被弾窓の外のtickを渡しても落ちない（空を返す）", () =>
        {
            var sc = Synthetic(n: 20, dropAt: 3, before: 250.0, after: 0.0);
            return sc.At(-1, 1).Count == 0 && sc.At(20, 1).Count == 0 && sc.At(999, 1).Count == 0
                ? null : "被弾窓の外に円が出た";
        });

        yield return ("被弾の列が無ければ例外にする（黙って進めも空にもしない）", () =>
        {
            var none = new CardEvents.FakeExt(10, 0);
            foreach (var (name, run) in new (string, Action)[]
                     { ("p1_hit_list_count", () => none.AdvanceFlags(1)),
                       ("p1_player_state", () => none.HitOrigins(1)) })
            {
                try { run(); }
                catch (KeyNotFoundException e) when (e.Message.Contains(name, StringComparison.Ordinal)) { continue; }
                return name + " が無くても例外にならない";
            }
            return null;
        });

        yield return ("中心が読めない発動は描かない（0,0に倒さない）", () =>
        {
            var sc = new Scan(CardEvents.FakeExt.Quiet(20, 0)
                .With("p1_gauge", i => i < 3 ? 250.0 : 0.0)
                .With("p1_hit_list_count", _ => HitListValid));
            if (sc.Origins(1).Count != 1) return "起点が出ていない（中心と起点を混ぜている）";
            return sc.At(5, 1).Count == 0 ? null : "中心が読めないのに円を描いた";
        });

        yield return ($"母数（注記{NoteCatalog.Length}本）", () =>
        {
            if (NoteCatalog.Length == 0) return "0本。作成物を引けていない";
            var empty = NoteCatalog.Where(string.IsNullOrEmpty).Count();
            if (empty > 0) return $"{NoteCatalog.Length}本のうち{empty}本が空。作成物を引けていない";
            // 同じ文が2つあると画面で区別できない
            var dup = NoteCatalog.Length - NoteCatalog.Distinct(StringComparer.Ordinal).Count();
            return dup == 0 ? null : $"同じ字面が{dup}本ある";
        });

        yield return ($"格子{NoteGrid.Length}通り: 確度が落ちた回に注記が無い、を作らせない", () =>
        {
            int rings = 0;
            foreach (var (before, after, boss, spell) in NoteGrid)
            {
                if (QuickCards.OfDrop(before, after, boss, spell) is not CardDrop d) continue;
                if (Shape(RingKindOf(d.Level)) is null) continue;   // 表にない種類は数えない
                rings++;
                bool zero = Math.Abs(after) <= QuickCards.CardZeroTol;
                var note = CardNote(zero, d);
                if (!d.Certain && string.IsNullOrEmpty(note))
                    return $"before={before} after={after} boss={boss} spell={spell}"
                           + "がCertain=false なのに注記が空（推定の理由が画面から消える）";
            }
            // 1件もなければ何も調べていない
            return rings > 0 ? null : $"格子{NoteGrid.Length}通りで1件もリングにならなかった（母数0）";
        });

        yield return ($"格子{NoteGrid.Length}通り: カードの注記3本が全部1回以上出る（死んだ枝が無い）", () =>
        {
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var (before, after, boss, spell) in NoteGrid)
            {
                if (QuickCards.OfDrop(before, after, boss, spell) is not CardDrop d) continue;
                bool zero = Math.Abs(after) <= QuickCards.CardZeroTol;
                if (CardNote(zero, d) is string note)
                    seen[note] = seen.TryGetValue(note, out var c) ? c + 1 : 1;
            }
            // PreNoteはリングの出たtickで決まり、この組み合わせでは出ない
            var want = NoteCatalog.Where(x => x != PreNote).ToList();
            var missing = want.Where(x => !seen.ContainsKey(x)).ToList();
            if (missing.Count > 0)
                return $"{want.Count}本のうち{missing.Count}本が1度も出ない"
                       + "（CardNoteの枝がQuickCards.OfDropと対になっていない）";
            return null;
        });

        yield return ("合成: 被弾窓の頭より前 ＋ レベルが推定 のとき、注記が2本とも残る", () =>
        {
            // ゲージが300から0に減る。C3のクイックだが境目に近いのでレベルは推定になる
            var sc = new Scan(CardEvents.FakeExt.Quiet(6, 5)
                .With("p1_gauge", i => i < -2 ? 300.0 : 0.0)
                .With("p1_pos_x", _ => 0.0)
                .With("p1_pos_y", _ => 0.0)
                .With("p1_hit_list_count", _ => HitListValid));
            var at = sc.At(0, 1);
            if (at.Count != 1) return $"{at.Count}個（1個のはず）";
            var r = at[0];
            if (!r.Pre) return "Preが立っていない（合成が効いていない）";
            if (r.Certain) return "レベルが推定になっていない（合成が効いていない）";
            if (r.Note is null) return "注記が空（Certain=false なのに理由が無い）";
            if (!r.Note.Contains(PreNote, StringComparison.Ordinal))
                return "被弾窓の頭より前の注記が無い";
            if (!r.Note.Contains(AnalysisTables.QuickLevelNote, StringComparison.Ordinal))
                return "推定の理由が消えている";
            return null;
        });

        yield return ("否定: 誤った実装（被弾窓の頭より前の注記で差し替える）なら推定の理由が消える", () =>
        {
            static string? Legacy(string? note) => PreNote;     // 誤った実装: 足さずに置き換える
            var legacy = Legacy(AnalysisTables.QuickLevelNote);
            if (legacy is not null && legacy.Contains(AnalysisTables.QuickLevelNote, StringComparison.Ordinal))
                return "誤った実装の再現が想定の誤りを出していません（差し替えになっていません。否定テストの意味がありません）";

            var got = JoinPreNote(AnalysisTables.QuickLevelNote);
            if (!got.Contains(PreNote, StringComparison.Ordinal)) return "本番の実装が被弾窓の頭の注記を落とした";
            if (!got.Contains(AnalysisTables.QuickLevelNote, StringComparison.Ordinal))
                return "本番の実装も推定の理由を消している（差し替えになっている）";
            // 理由がないときに区切りの文字だけが残らないこと
            return JoinPreNote(null) == PreNote ? null : "理由が無いのに区切りが付いている";
        });

        yield return ("合成: 全部の円で「Certain=false なのに注記が空」が0件（組み上がった側）", () =>
        {
            var cases = new[]
            {
                Synthetic(n: 60, dropAt: 3, before: 250.0, after: 0.0),
                Synthetic(n: 60, dropAt: 3, before: 300.0, after: 0.0),
                Synthetic(n: 60, dropAt: 3, before: 400.0, after: 100.0),
                new Scan(CardEvents.FakeExt.Quiet(6, 5)
                    .With("p1_gauge", i => i < -2 ? 300.0 : 0.0)
                    .With("p1_pos_x", _ => 0.0).With("p1_pos_y", _ => 0.0)
                    .With("p1_hit_list_count", _ => HitListValid)),
            };
            int n = 0;
            foreach (var sc in cases)
                for (int i = 0; i < 60; i++)
                    for (int side = 1; side <= 2; side++)
                        foreach (var r in sc.At(i, side))
                        {
                            n++;
                            if (!r.Certain && string.IsNullOrEmpty(r.Note))
                                return $"Certain=false なのに注記が空: {r.Kind} origin={r.Origin}";
                            if (r.Pre && (r.Note is null || !r.Note.Contains(PreNote, StringComparison.Ordinal)))
                                return $"Preなのに被弾窓の頭の注記が無い: origin={r.Origin}";
                        }
            return n > 0 ? null : "1個も円が出なかった（母数0）";
        });
    }

    public static int KindCount => Table.Length;
}
