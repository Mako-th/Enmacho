namespace TH09.Analysis;

public static partial class FreezeSpans
{
    /// <summary>自己検査の一覧（<c>SelfTest.cs</c>が実行する）。</summary>
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ("凍結の種別の表が7件ある（母数）", () =>
            KindJa.Count == 7 ? null : $"{KindJa.Count}件（表を引けていない）");
        yield return ("種別の鍵7つが全部その表にある", () =>
        {
            var keys = new[] { KindCutin, KindRoundStart, KindRoundEnd, KindRoundOver,
                               KindBoth, KindTimeStop, KindTimeStopMirror };
            var gone = keys.Where(k => !KindJa.ContainsKey(k)).ToList();
            return gone.Count == 0 ? null : "表に無い鍵: " + string.Join(",", gone);
        });
        yield return ("契機の優先順が3件ある（母数・並び順が意味を持つ）", () =>
            MarkPriority.Length == 3
            && MarkPriority[0] == KindCutin && MarkPriority[^1] == KindRoundStart
                ? null : "優先順: " + string.Join(",", MarkPriority));
        yield return ("役の但し書きが3件ある（母数）", () =>
            RoleNoteJa.Count == 3 ? null : $"{RoleNoteJa.Count}件");
        yield return ("触る主リングの語が20件ある（母数）", () =>
            NeededFields.Length == 20 ? null : $"{NeededFields.Length}件");
        yield return ("警告の文言が空でない（母数）", () =>
            !string.IsNullOrEmpty(WarnStopSides) ? null : "空（作成物を引けていない）");

        // 画面に出る文言は表から取らずに直接書く。表の値どうしを比べると必ず一致して検査にならない。文言を変えたら期待値も直す
        yield return ("カットインの名前", () =>
            Label(KindCutin) == "カットイン" ? null : Label(KindCutin));
        yield return ("時止めの名前は「止めた側」を出す（引数の側とは逆）", () =>
            Label(KindTimeStop, 2) == "1P 時止め" ? null : Label(KindTimeStop, 2));
        yield return ("側が無ければ「?」を出す（黙って側を消さない）", () =>
            Label(KindTimeStop) == "?P 時止め" ? null : Label(KindTimeStop));
        yield return ("否定: 表の %s をそのまま出す誤った実装なら、画面に「%sP 時止め」と出る", () =>
        {
            // 誤った実装: `%s`を置き換えずに返す
            string LegacyLabel(string kind, int? side) =>
                KindJa.TryGetValue(kind, out var ja) ? ja : KindJa[KindBoth];
            var old = LegacyLabel(KindTimeStop, 2);
            if (old != "%sP 時止め")
                return "誤った実装が落ちません（再現が間違っています。実際に出たのは「" + old + "」）";
            var now = Label(KindTimeStop, 2);
            if (now.Contains(SideMark, StringComparison.Ordinal))
                return "本番の実装もプレースホルダを素通ししている: 「" + now + "」";
            return now == "1P 時止め" ? null : "本番の実装の名前が違う: 「" + now + "」";
        });
        yield return ("否定: 側の無い種別にプレースホルダは無い（余計な置換をしていない）", () =>
            KindJa[KindTimeStopMirror].Contains(SideMark, StringComparison.Ordinal)
                ? "ミラーの文言にプレースホルダがある（表が変わった）" : null);
        yield return ("知らない種別は「両サイドが停止」に倒す", () =>
            Label("なにこれ") == "両サイドが停止" ? null : Label("なにこれ"));

        yield return ("欠測は連を切る（`_word_runs()` と同じ）", () =>
        {
            var got = WordRuns(6, i => i == 2 ? (int?)null : (int?)1);
            return got.Count == 2 && got[0] == (0, 2, 1) && got[1] == (3, 3, 1)
                ? null : "連: " + string.Join(" / ", got);
        });
        yield return ("値が変われば連を切る", () =>
        {
            var got = WordRuns(4, i => (int?)(i < 2 ? 1 : 2));
            return got.Count == 2 && got[0] == (0, 2, 1) && got[1] == (2, 2, 2)
                ? null : "連: " + string.Join(" / ", got);
        });

        yield return ("契機: ゲージ減 / ライフ0 / players 0→1", () =>
        {
            var f = MarkInput();
            var marks = Marks(f);
            if (!marks.TryGetValue(30, out var a) || a != KindCutin) return "ゲージ減が拾えない";
            if (!marks.TryGetValue(50, out var b) || b != KindRoundEnd) return "ライフ0が拾えない";
            if (!marks.TryGetValue(5, out var c) || c != KindRoundStart) return "ラウンド開始が拾えない";
            return null;
        });
        yield return ("同じtickなら、より特定的な契機を採る（決着 > カットイン）", () =>
        {
            var gauge = Const(20, 400.0);
            gauge[10] = 300.0;
            var life = Const(20, 5.0);
            life[10] = 0.0;
            var f = Fake(20, ("p1_gauge", gauge), ("p1_life_raw", life));
            var marks = Marks(f);
            return marks.TryGetValue(10, out var k) && k == KindRoundEnd ? null : "採った種別: " + (marks.TryGetValue(10, out var v) ? v : "なし");
        });
        yield return ("契機は帯の頭から ±2tickまで見る（外れたら「両サイドが停止」）", () =>
        {
            var marks = new SortedDictionary<int, string> { [32] = KindCutin };
            if (BothKind(marks, 30) != KindCutin) return "±2が効いていない";
            return BothKind(marks, 29) == KindBoth ? null : "±3を拾ってしまっている";
        });

        yield return ("時止めの中のカットインが入れ子になる（母数2本）", () =>
        {
            var r = Of(NestInput());
            if (r.Spans.Count != 2) return $"{r.Spans.Count}本（2本のはず）";
            var stop = r.Spans[0];
            var cut = r.Spans[1];
            if (stop.Kind != KindTimeStop || stop.Index != 10 || stop.Frames != 40)
                return $"時止め: {stop.Kind} ({stop.Index},{stop.Frames})";
            if (stop.Side != 2 || stop.Label != "1P 時止め") return $"側: {stop.Side} / {stop.Label}";
            if (cut.Kind != KindCutin || cut.Depth != 1) return $"カットイン: {cut.Kind} depth={cut.Depth}";
            return null;
        });
        yield return ("入れ子はいちばん内側を返す（`At()`）", () =>
        {
            var r = Of(NestInput());
            var inner = At(r, 25);
            var outer = At(r, 12);
            if (inner is null || inner.Value.Kind != KindCutin) return "内側が取れない";
            return outer is not null && outer.Value.Kind == KindTimeStop ? null : "外側が取れない";
        });
        yield return ("否定: 広げない素朴な実装なら、盤面が止まっているのに帯の無いtickが残る", () =>
        {
            var f = NestInput();
            var flags = ValidFlags(f);
            var raw = CutinRuns(f);                       // 誤った実装の再現（広げない）
            if (raw.Count != 1) return $"カットインの連が{raw.Count}本（合成が間違っている）";
            if (raw[0].Start != 20) return $"誤った実装の頭が{raw[0].Start}";
            var grown = Grow(f.TickCount, flags, raw);
            if (grown[0].Start != 19) return $"本番の実装の頭が{grown[0].Start}（VALIDの縁へ広がっていない）";
            return DownOf(flags[19]) != 0 ? null : "tick 19がそもそもVALIDの落ちではない（合成が間違っている）";
        });

        // 時止めとカットインの端が重なる場合。同じ深さの帯は1tickも重ならない
        yield return ("時止めの直後にカットインが続くとき、共有する1tickは時止めが持ち帯は重ならない", () =>
        {
            var r = Of(LinkInput(stop: (10, 29), cut: (31, 40), p1Down: (31, 41), p2Down: (10, 41)));
            return SpanCheck(r, ("time_stop", 10, 21, 0), ("cutin", 31, 10, 0));
        });
        yield return ("カットインの直後に時止めが続くときは、共有する1tickはカットインが持つ", () =>
        {
            var r = Of(LinkInput(stop: (21, 40), cut: (10, 19), p1Down: (10, 20), p2Down: (10, 41)));
            return SpanCheck(r, ("cutin", 10, 11, 0), ("time_stop", 21, 20, 0));
        });
        yield return ("時止めの末尾ちょうどに入れ子のカットインは、位置も深さも変わらない", () =>
        {
            var r = Of(LinkInput(stop: (10, 49), cut: (40, 49), p1Down: (40, 51), p2Down: (10, 51)));
            return SpanCheck(r, ("time_stop", 10, 41, 0), ("cutin", 39, 12, 1));
        });
        yield return ("時止めの先頭ちょうどに入れ子のカットインも、位置も深さも変わらない", () =>
        {
            var r = Of(LinkInput(stop: (10, 39), cut: (10, 19), p1Down: (10, 21), p2Down: (10, 41)));
            return SpanCheck(r, ("time_stop", 10, 31, 0), ("cutin", 10, 11, 1));
        });
        yield return ("カットインどうしが背中合わせでも縁は先に来たほうが取り、重ならない", () =>
        {
            var gs = Const(60, 0.0);
            for (int i = 10; i < 20; i++) gs[i] = AnalysisTables.GsFreezeP1;
            for (int i = 21; i < 31; i++) gs[i] = AnalysisTables.GsFreezeP1;
            var f = Fake(60, ("p1_game_flags", Const(60, 0.0)), ("p2_game_flags", Const(60, 0.0)),
                             ("global_state", gs),
                             ("p1_hit_list_count", HitList(60, (10, 31))),
                             ("p2_hit_list_count", HitList(60, (10, 31))));
            return SpanCheck(Of(f), ("cutin", 10, 11, 0), ("cutin", 21, 10, 0));
        });

        yield return ("片側だけ落ちた連は帯にしない（バトル開始時の強制移動）", () =>
        {
            var f = Fake(60, ("p1_game_flags", Const(60, 0)), ("p2_game_flags", Const(60, 0)),
                             ("global_state", Const(60, 0)),
                             ("p1_hit_list_count", HitList(60, (10, 30))),
                             ("p2_hit_list_count", HitList(60)));
            var r = Of(f);
            return r.Spans.Count == 0 ? null : "帯: " + string.Join(" / ", r.Spans.Select(s => s.Kind));
        });
        yield return ("長さ1の縁は帯にしないが、長さ5の両側落ちは帯になる", () =>
        {
            var f = Fake(60, ("p1_game_flags", Const(60, 0)), ("p2_game_flags", Const(60, 0)),
                             ("global_state", Const(60, 0)),
                             ("p1_hit_list_count", HitList(60, (10, 11), (20, 25))),
                             ("p2_hit_list_count", HitList(60, (10, 11), (20, 25))));
            var r = Of(f);
            if (r.Spans.Count != 1) return $"{r.Spans.Count}本（1本のはず）";
            return r.Spans[0].Index == 20 && r.Spans[0].Frames == 5 && r.Spans[0].Kind == KindBoth
                ? null : $"({r.Spans[0].Index},{r.Spans[0].Frames},{r.Spans[0].Kind})";
        });

        yield return ("決着していれば `round_frames` の停滞を帯にする", () =>
        {
            var r = Of(RoundOverInput(decided: true));
            if (r.Spans.Count != 1) return $"{r.Spans.Count}本";
            return r.Spans[0].Kind == KindRoundOver && r.Spans[0].Index == 11 && r.Spans[0].Frames == 9
                ? null : $"({r.Spans[0].Index},{r.Spans[0].Frames},{r.Spans[0].Kind})";
        });
        yield return ("決着済みで始まる窓は次のtickが欠測でも「ラウンド終了」の頭が遅れない", () =>
        {
            var rs = Const(60, 1.0);
            rs[1] = null;
            var r = Of(Quiet(60, ("round_frames", Const(60, 100.0)), ("result_state", rs)));
            var over = r.Spans.Where(s => s.Kind == KindRoundOver).ToList();
            return over.Count == 1 && over[0].Index == 1
                ? null : "帯の頭: " + string.Join(" / ", over.Select(s => s.Index));
        });
        yield return ("咲夜同士でなければ、側が決まらない時止めをミラーにしない", () =>
        {
            var gf = Const(60, 0.0);
            for (int i = 10; i < 50; i++) gf[i] = 1.0;
            var cols = new (string, double?[])[] { ("p1_game_flags", gf), ("p2_game_flags", gf),
                ("global_state", Const(60, 0.0)),
                ("p1_hit_list_count", HitList(60)), ("p2_hit_list_count", HitList(60)) };
            var kinds = Of(Fake(60, cols)).Spans.Select(s => s.Kind).ToList();
            if (kinds.Contains(KindTimeStopMirror)) return "ミラーになった";
            if (!kinds.Contains(KindTimeStop)) return "時止めの帯が無い: " + string.Join(" / ", kinds);
            var map = new Dictionary<string, double?[]>(StringComparer.Ordinal);
            foreach (var (name, col) in cols) map[name] = col;
            return Of(new FreezeInput(60, map, sakuyaMirror: true)).Spans.Any(s => s.Kind == KindTimeStopMirror)
                ? null : "咲夜同士でもミラーにならない";
        });
        yield return ("否定: `result_state` を見ない素朴な実装なら、次のラウンドの頭まで帯にする", () =>
        {
            var f = RoundOverInput(decided: false);
            var rf = f.Series("round_frames")!;
            int flat = 0;
            for (int i = 1; i < f.TickCount; i++)
                if (rf[i - 1] is not null && rf[i] is not null && (long)rf[i - 1]!.Value == (long)rf[i]!.Value) flat++;
            if (flat == 0) return "誤った実装が落ちません（停滞が1つもありません。合成が間違っています）";
            return Of(f).Spans.Count == 0 ? null : "本番の実装も決着していない停滞を帯にしている";
        });

        yield return ("要る列が1本でも無ければ例外にする（黙って帯0本にしない）", () =>
        {
            var all = Quiet(10).Snapshot();
            if (Of(new FreezeInput(10, all)).Spans.Count != 0) return "全部そろった窓に帯が出る（合成が間違っている）";
            foreach (var name in all.Keys)
            {
                var cols = new Dictionary<string, double?[]>(all, StringComparer.Ordinal);
                cols.Remove(name);
                try { Of(new FreezeInput(10, cols)); }
                catch (KeyNotFoundException e) when (e.Message.Contains(name, StringComparison.Ordinal)) { continue; }
                return name + " が無くても例外にならない";
            }
            return all.Count == 5 ? null : $"{all.Count}本（5本のはず）";
        });

        yield return ("役: 止められた側の盤面は自機も止まる / 止めた側は自機だけ動ける", () =>
        {
            var sp = new FreezeSpan(0, 10, KindTimeStop, "1P 時止め", 2, 0, null, null);
            if (Role(sp, 2) != RoleAll) return "止められた側がallになっていない";
            return Role(sp, 1) == RoleField ? null : "止めた側がfieldになっていない";
        });
        yield return ("否定: 「側が無ければall」と読む素朴な実装なら、ミラーで自機が止まる", () =>
        {
            var sp = new FreezeSpan(0, 10, KindTimeStopMirror, "時止め", null, 0, null, null);
            var legacy = sp.Side is null ? RoleAll : RoleField;    // 誤った実装の再現（種別を見ない）
            if (legacy != RoleAll) return "誤った実装が落ちない（再現が間違っている）";
            return Role(sp, 1) == RoleFieldBoth ? null : "本番の実装もミラーをallと言っている";
        });
        yield return ("役の但し書きは表から引く（知らない役は空）", () =>
            RoleNote(RoleFieldBoth) == "（自機は両方とも動ける）" && RoleNote(null) == ""
                ? null : "但し書き: " + RoleNote(RoleFieldBoth));

        yield return ("フラグが片側にしか立たなければ帯に警告が載る", () =>
        {
            var gf1 = Const(30, 0.0);
            for (int i = 10; i < 20; i++) gf1[i] = 1.0;
            var f = Fake(30, ("p1_game_flags", gf1), ("p2_game_flags", Const(30, 0.0)),
                             ("global_state", Const(30, 0.0)),
                             ("p1_hit_list_count", HitList(30)), ("p2_hit_list_count", HitList(30)));
            var r = Of(f);
            if (r.Spans.Count != 1) return $"{r.Spans.Count}本";
            return r.Warnings.Count == 1 && r.Warnings[0] == WarnStopSides
                ? null : "警告: " + string.Join(" / ", r.Warnings);
        });
        yield return ("片側が欠測なだけなら警告を出さない（欠測と食い違いは別）", () =>
        {
            var gf1 = Const(30, 0.0);
            var gf2 = Const(30, 0.0);
            for (int i = 10; i < 20; i++) { gf1[i] = 1.0; gf2[i] = null; }
            var f = Fake(30, ("p1_game_flags", gf1), ("p2_game_flags", gf2),
                             ("global_state", Const(30, 0.0)),
                             ("p1_hit_list_count", HitList(30)), ("p2_hit_list_count", HitList(30)));
            var r = Of(f);
            if (r.Spans.Count != 1) return $"{r.Spans.Count}本（帯そのものは出るはず）";
            return r.Warnings.Count == 0 ? null : "欠測を食い違いに数えている: " + r.Warnings[0];
        });

        yield return ("カットインの帯に発動の名前が付く（側も源も同じ判断から出る）", () =>
        {
            var r = Of(NamedNestInput());
            if (!r.Named) return "名前を付けにいっていない扱いになっている";
            if (r.Spans.Count != 2) return $"{r.Spans.Count}本（2本のはず）";
            var cut = r.Spans[1];
            if (cut.Kind != KindCutin) return "2本目が" + cut.Kind;
            if (cut.Label != "1P C2") return "名前: " + cut.Label;
            if (cut.LabelSide != 1 || cut.LabelSrc != "gauge")
                return $"側/源: {cut.LabelSide}/{cut.LabelSrc}";
            if (!cut.PointNamed) return "点が出しているのにPointNamedが立っていない";
            // 時止めの名前には`Side`と逆の止めた側が出る
            var stop = r.Spans[0];
            return stop.Label == "1P 時止め" && stop.LabelSide == 1 && stop.LabelSrc == KindTimeStop
                ? null : $"時止め: {stop.Label} / {stop.LabelSide} / {stop.LabelSrc}";
        });
        yield return ("否定: 起点を数えていない被弾窓は「カットイン」のまま（0と混ぜない）", () =>
        {
            var r = Of(NestInput());                       // 同じ値で起点だけを渡していない
            if (r.Named) return "名前を付けにいった扱いになっている";
            var cut = r.Spans[1];
            if (cut.Label != "カットイン") return "名前: " + cut.Label;
            if (cut.LabelSide is not null || cut.PointNamed)
                return "測っていないのに側や印が付いている";
            // 起点を渡すと名前が付くことも調べる。名前をまったく付けない実装でも上の検査は通ってしまうため
            return Of(NamedNestInput()).Spans[1].Label == "1P C2"
                ? null : "起点を渡しても名前が付かない";
        });
        yield return ("ラウンド終了の演出は名前を寄せる（凡例から「カットイン」を消す）", () =>
        {
            var r = Of(RoundEndCutinInput(withCard: false));
            var cuts = r.Spans.Where(s => s.Kind == KindCutin).ToList();
            if (cuts.Count != 1) return $"カットインの帯が{cuts.Count}本（1本のはず）";
            var cut = cuts[0];
            if (cut.Label != "ラウンド終了") return "名前: " + cut.Label;
            if (!cut.PointNamed) return "PointNamedが立っていない";
            // 名前を「ラウンド終了」に変えた帯は攻撃を示していないのでサイドも種類も付かない
            return cut.LabelSide is null && cut.LabelSrc is null
                ? null : $"側/源が付いている: {cut.LabelSide}/{cut.LabelSrc}";
        });
        yield return ("否定: 発動が特定できた帯まで「ラウンド終了」へ寄せる誤った実装", () =>
        {
            // 誤った実装: 攻撃を特定できたかを調べずに近くの決着だけで名前を変える
            var f = RoundEndCutinInput(withCard: true);
            var marks = Marks(f);
            var cuts = Of(f).Spans.Where(s => s.Kind == KindCutin).ToList();
            if (cuts.Count != 1) return $"カットインの帯が{cuts.Count}本（合成が間違っている）";
            if (BothKind(marks, cuts[0].Index) != KindRoundEnd)
                return "誤った実装が落ちません（決着の契機が帯の頭にありません。合成が間違っています）";
            var now = cuts[0].Label;
            return now == "2P C3" ? null : "本番の実装も名前を潰している: " + now;
        });
        yield return ("ミラーの主導を当てる（演出のtickを引く）", () =>
        {
            var f = MirrorLeadInput();
            var r = Of(f);
            var mirs = r.Spans.Where(s => s.Kind == KindTimeStopMirror).ToList();
            if (mirs.Count != 1)
                return "ミラーの帯が" + mirs.Count + "本: "
                       + string.Join(" / ", r.Spans.Select(s => s.Kind));
            var mir = mirs[0];
            if (mir.Lead != 2) return "主導: " + (mir.Lead?.ToString() ?? "なし");
            if (mir.Label != "2P 時止め") return "名前: " + mir.Label;
            return mir.LabelSide == 2 && mir.LabelSrc == KindTimeStop
                ? null : $"側/源: {mir.LabelSide}/{mir.LabelSrc}";
        });
        yield return ("否定: 演出のtickを引かない誤った実装なら、主導が決まらない", () =>
        {
            var f = MirrorLeadInput();
            int head = TimeStopHead(f, MirrorStopAt);
            int raw = head - MirrorCardAt;                 // 誤った実装の再現（演出を引かない）
            int lo = AnalysisTables.TimeStopLeadTicks + AnalysisTables.TimeStopLeadTolLo;
            int hi = AnalysisTables.TimeStopLeadTicks + AnalysisTables.TimeStopLeadTolHi;
            if (raw >= lo && raw <= hi)
                return $"誤った実装が落ちません（引かなくても{raw}で入ります。合成が間違っています）";
            int cut = CutinTicksBetween(f, MirrorCardAt, head);
            if (cut == 0) return "演出のtickが0（合成が間違っている）";
            return TimeStopLead(f, MirrorStopAt) == 2 ? null : "本番の実装も主導を落としている";
        });
        yield return ("候補が2つで同点なら主導を決めない（近いほうがあれば採る）", () =>
        {
            // 発動からの間隔が41と39なので40との差がどちらも1になる
            var tie = Of(MirrorTwoCardInput(41, 39)).Spans
                        .Where(s => s.Kind == KindTimeStopMirror).ToList();
            if (tie.Count != 1) return $"ミラーの帯が{tie.Count}本（合成が間違っている）";
            if (tie[0].Lead is not null) return "同点なのに主導を決めている: " + tie[0].Lead;
            if (tie[0].Label != "時止め") return "名前: " + tie[0].Label;
            // 41（1P）と40（2P）なら近いほうの2Pになる。常に`null`を返す実装や先頭の1Pを返す実装を見つけるための検査
            var near = Of(MirrorTwoCardInput(41, 40)).Spans
                         .Where(s => s.Kind == KindTimeStopMirror).ToList();
            if (near.Count != 1) return $"ミラーの帯が{near.Count}本";
            return near[0].Lead == 2 ? null
                : "近いほうを採っていない: " + (near[0].Lead?.ToString() ?? "なし");
        });
        yield return ("主導が決まらなければ名前に側を出さない（黙って倒さない）", () =>
        {
            var f = MirrorLeadInput(cardAt: null);         // 発動がない
            var mirs = Of(f).Spans.Where(s => s.Kind == KindTimeStopMirror).ToList();
            if (mirs.Count != 1) return $"ミラーの帯が{mirs.Count}本";
            var mir = mirs[0];
            if (mir.Lead is not null) return "主導: " + mir.Lead;
            return mir.Label == "時止め" && mir.LabelSide is null ? null
                : $"{mir.Label} / {mir.LabelSide}";
        });

    }

    private static FreezeInput Fake(int n, params (string Name, double?[] Col)[] cols)
    {
        var map = new Dictionary<string, double?[]>(StringComparer.Ordinal);
        foreach (var (name, col) in cols) map[name] = col;
        return new FreezeInput(n, map);
    }

    /// <summary>帯の計算に必要な5列を「何も止まっていない」値で作る。<paramref name="cols"/>の列で上書きか追加をする。</summary>
    private static FreezeInput Quiet(int n, params (string Name, double?[] Col)[] cols)
    {
        var base5 = new (string, double?[])[]
        {
            ("p1_game_flags", Const(n, 0.0)), ("p2_game_flags", Const(n, 0.0)), ("global_state", Const(n, 0.0)),
            ("p1_hit_list_count", HitList(n)), ("p2_hit_list_count", HitList(n)),
        };
        return Fake(n, base5.Concat(cols).ToArray());
    }

    private static double?[] Const(int n, double v) =>
        Enumerable.Repeat((double?)v, n).ToArray();

    /// <summary><c>pN_hit_list_count</c>の列を作る。<paramref name="down"/>の区間だけVALIDが0になる。</summary>
    private static double?[] HitList(int n, params (int From, int To)[] down)
    {
        var col = new double?[n];
        for (int i = 0; i < n; i++)
            col[i] = down.Any(d => i >= d.From && i < d.To) ? 0.0 : AnalysisTables.HitlistValid;
        return col;
    }

    /// <summary>ラウンド開始（5）・ゲージの減少（30）・ライフ0（50）を1回ずつ入れた値。</summary>
    private static FreezeInput MarkInput()
    {
        var gauge = Const(60, 400.0);
        for (int i = 30; i < 60; i++) gauge[i] = 300.0;
        var life = Const(60, 5.0);
        for (int i = 50; i < 60; i++) life[i] = 0.0;
        var flags = Const(60, 1.0);
        for (int i = 0; i < 5; i++) flags[i] = 0.0;
        return Fake(60, ("p1_gauge", gauge), ("p1_life_raw", life), ("flags", flags));
    }

    /// <summary>時止めの帯（10〜50）の中にカットイン（20〜30）がある値。</summary>
    private static FreezeInput NestInput()
    {
        var gf = Const(60, 0.0);
        for (int i = 10; i < 50; i++) gf[i] = 1.0;
        var gs = Const(60, 0.0);
        for (int i = 20; i < 30; i++) gs[i] = AnalysisTables.GsFreezeP2;
        return Fake(60, ("p1_game_flags", gf), ("p2_game_flags", gf), ("global_state", gs),
                        // 咲夜は1Pで、止まるのは2P。カットインの間は両側が止まる
                        ("p1_hit_list_count", HitList(60, (20, 30))),
                        ("p2_hit_list_count", HitList(60, (10, 50))));
    }

    /// <summary>時止めとカットインの位置を指定して作る60tickの値。</summary>
    /// <remarks>
    /// <paramref name="stop"/>と<paramref name="cut"/>はフラグが立つ区間で終わりのtickも含む。
    /// <paramref name="p1Down"/>と<paramref name="p2Down"/>はVALIDが0になる区間で終わりのtickを含まない。
    /// 時止めのフラグは両サイドに立ち、カットインは1Pのサイドに出る。
    /// </remarks>
    private static FreezeInput LinkInput((int From, int To) stop, (int From, int To) cut,
                                         (int From, int To) p1Down, (int From, int To) p2Down)
    {
        var gf = Const(60, 0.0);
        for (int i = stop.From; i <= stop.To; i++) gf[i] = 1.0;
        var gs = Const(60, 0.0);
        for (int i = cut.From; i <= cut.To; i++) gs[i] = AnalysisTables.GsFreezeP1;
        return Fake(60, ("p1_game_flags", gf), ("p2_game_flags", gf), ("global_state", gs),
                        ("p1_hit_list_count", HitList(60, p1Down)),
                        ("p2_hit_list_count", HitList(60, p2Down)));
    }

    /// <summary>帯が期待どおりで、同じ深さの帯が重なっていないか。問題がなければ<c>null</c>、あれば説明を返す。</summary>
    private static string? SpanCheck(FreezeResult r, params (string Kind, int Start, int Frames, int Depth)[] want)
    {
        string Show(IEnumerable<(string, int, int, int)> xs) =>
            string.Join(" / ", xs.Select(x => $"{x.Item1}({x.Item2},{x.Item3},d{x.Item4})"));
        var got = r.Spans.Select(s => (s.Kind, s.Index, s.Frames, s.Depth)).ToList();
        if (!got.SequenceEqual(want)) return "帯: " + Show(got) + "（期待: " + Show(want) + "）";
        for (int i = 0; i < r.Spans.Count; i++)
            for (int j = i + 1; j < r.Spans.Count; j++)
            {
                var a = r.Spans[i];
                var b = r.Spans[j];
                if (a.Depth == b.Depth && a.Index < b.Index + b.Frames && b.Index < a.Index + a.Frames)
                    return $"同じ深さの帯が重なっている: ({a.Index},{a.Frames}) と ({b.Index},{b.Frames})";
            }
        return null;
    }

    /// <summary><see cref="NestInput"/>にカットインの原因になった1PのC2を足した値。</summary>
    /// <remarks>
    /// 発動は20、帯の頭は19。1tickずれていても結び付くことを調べる。
    /// 止まるのは2Pで撃ったのは1Pなのでサイドを取り違えると名前が変わる。
    /// </remarks>
    private static FreezeInput NamedNestInput()
    {
        var ext = new CardEvents.FakeExt(60, 0)
            .With("p1_gauge", i => i < 20 ? 400.0 : 300.0)      // −100 = 通常のC2
            .With("p1_spell_attacks", i => i < 20 ? 0.0 : 1.0)
            .With("p1_boss_attacks", _ => 0.0);
        var f = NestInput();
        return new FreezeInput(f.TickCount, f.Snapshot(), cards: CardEvents.Of(ext));
    }

    /// <summary>2Pのライフが0になると同時に演出が出る値。</summary>
    /// <remarks><paramref name="withCard"/>は同じtickに2Pのカードアタックも入れるかどうか。入れると攻撃を特定できるので名前を「ラウンド終了」に変えてはいけない。</remarks>
    private static FreezeInput RoundEndCutinInput(bool withCard)
    {
        const int at = 30;
        var gs = Const(60, 0.0);
        for (int i = at; i < at + 10; i++) gs[i] = AnalysisTables.GsFreezeP1;
        var life = Const(60, 3.0);
        for (int i = at; i < 60; i++) life[i] = 0.0;           // 2Pのライフが0 = 決着
        var cols = new Dictionary<string, double?[]>(StringComparer.Ordinal)
        {
            ["p1_game_flags"] = Const(60, 0.0),
            ["p2_game_flags"] = Const(60, 0.0),
            ["global_state"] = gs,
            ["p1_hit_list_count"] = HitList(60),
            ["p2_hit_list_count"] = HitList(60),
            ["p2_life_raw"] = life,
        };
        var ext = new CardEvents.FakeExt(60, 0)
            // 撃つのもライフが0になるのも2Pにする。サイドの違いだけで見分ける実装を通さないため
            .With("p2_gauge", i => withCard && i >= at ? 200.0 : 400.0)
            .With("p2_spell_attacks", i => withCard && i >= at ? 1.0 : 0.0)
            .With("p2_boss_attacks", _ => 0.0);
        if (withCard) cols["p2_gauge"] = ext.ExtSeries("p2_gauge")!;
        return new FreezeInput(60, cols, cards: CardEvents.Of(ext));
    }

    // 咲夜ミラーの合成データで、時止めのフラグ・カードの発動・カットインの演出を置くtick。発動からフラグまでは50tickで間の演出の10tickを引くと40になる
    private const int MirrorStopAt = 60;
    private const int MirrorCardAt = 10;
    private const int MirrorCutinAt = 20;
    private const int MirrorCutinLen = 10;

    /// <summary>咲夜ミラーの時止めの値。フラグが立っても両側のVALIDは1のまま。</summary>
    /// <param name="cardAt">2Pの発動のtick。<c>null</c>なら発動がないので時止めを出した側は決まらない。</param>
    private static FreezeInput MirrorLeadInput(int? cardAt = MirrorCardAt)
    {
        const int n = 120;
        var gf = Const(n, 0.0);
        for (int i = MirrorStopAt; i < MirrorStopAt + 40; i++) gf[i] = AnalysisTables.GfTimeStop;
        var gs = Const(n, 0.0);
        for (int i = MirrorCutinAt; i < MirrorCutinAt + MirrorCutinLen; i++)
            gs[i] = AnalysisTables.GsFreezeP2;
        var cols = new Dictionary<string, double?[]>(StringComparer.Ordinal)
        {
            ["p1_game_flags"] = gf,
            ["p2_game_flags"] = gf,
            ["global_state"] = gs,
            // どちらの自機も止まっていない = 咲夜ミラー
            ["p1_hit_list_count"] = HitList(n),
            ["p2_hit_list_count"] = HitList(n),
        };
        var ext = new CardEvents.FakeExt(n, 0)
            // 撃ったのは2P。フラグは両サイドに立つので発動からしか分からない
            .With("p2_gauge", i => cardAt is int a && i >= a ? 300.0 : 400.0)
            .With("p2_spell_attacks", i => cardAt is int a && i >= a ? 1.0 : 0.0)
            .With("p2_boss_attacks", _ => 0.0)
            .With("p1_game_flags", i => i >= MirrorStopAt && i < MirrorStopAt + 40
                                        ? AnalysisTables.GfTimeStop : 0.0)
            .With("p2_game_flags", i => i >= MirrorStopAt && i < MirrorStopAt + 40
                                        ? AnalysisTables.GfTimeStop : 0.0)
            .With("global_state", i => i >= MirrorCutinAt && i < MirrorCutinAt + MirrorCutinLen
                                       ? AnalysisTables.GsFreezeP2 : 0.0);
        return new FreezeInput(n, cols, sakuyaMirror: true, cards: CardEvents.Of(ext));
    }

    /// <summary>咲夜ミラーで両側が1回ずつカードアタックを撃った値。</summary>
    /// <remarks>
    /// <paramref name="lead1"/>と<paramref name="lead2"/>は1Pと2Pの発動からフラグが立つまでのtick数。間に演出はない。
    /// 発動の一覧では1Pが先に並ぶ。答えが2Pになる値を渡すと、一覧の先頭をそのまま返す誤った実装を見つけられる。
    /// </remarks>
    private static FreezeInput MirrorTwoCardInput(int lead1, int lead2)
    {
        const int n = 120;
        var gf = Const(n, 0.0);
        for (int i = MirrorStopAt; i < MirrorStopAt + 40; i++) gf[i] = AnalysisTables.GfTimeStop;
        var cols = new Dictionary<string, double?[]>(StringComparer.Ordinal)
        {
            ["p1_game_flags"] = gf,
            ["p2_game_flags"] = gf,
            ["global_state"] = Const(n, 0.0),
            ["p1_hit_list_count"] = HitList(n),
            ["p2_hit_list_count"] = HitList(n),
        };
        var ext = new CardEvents.FakeExt(n, 0)
            .With("global_state", _ => 0.0)
            .With("p1_game_flags", i => i >= MirrorStopAt && i < MirrorStopAt + 40
                                        ? AnalysisTables.GfTimeStop : 0.0)
            .With("p2_game_flags", i => i >= MirrorStopAt && i < MirrorStopAt + 40
                                        ? AnalysisTables.GfTimeStop : 0.0);
        foreach (var (side, lead) in new[] { (1, lead1), (2, lead2) })
        {
            int at = MirrorStopAt - lead;
            ext = ext.With($"p{side}_gauge", i => i < at ? 400.0 : 300.0)
                     .With($"p{side}_spell_attacks", i => i < at ? 0.0 : 1.0)
                     .With($"p{side}_boss_attacks", _ => 0.0);
        }
        return new FreezeInput(n, cols, sakuyaMirror: true, cards: CardEvents.Of(ext));
    }

    /// <summary><c>round_frames</c>が11〜19で進まない値。</summary>
    private static FreezeInput RoundOverInput(bool decided)
    {
        var rf = new double?[60];
        for (int i = 0; i < 60; i++) rf[i] = i < 10 ? i : (i < 20 ? 10 : i - 9);
        return Quiet(60, ("round_frames", rf), ("result_state", Const(60, decided ? 1.0 : 0.0)));
    }
}
