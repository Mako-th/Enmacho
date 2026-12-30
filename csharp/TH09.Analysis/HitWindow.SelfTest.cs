using System.Text.Json;

namespace TH09.Analysis;

public static partial class WindowCut
{
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {

        yield return ("合成: 決着の14+57 VALID後で切る（決着20 → index 91まで見せる）", () =>
        {
            var w = DecidedWindow(200, 20, _ => true, [5]);
            var cut = RoundCutIndex(w, 1);
            if (cut != 91) return $"打ち切り位置{cut}（91のはず）";
            return CutTail(w, cut.Value + 1).TickCount == 92 ? null : "長さが92にならない";
        });

        yield return ("否定: 生tickで数える誤った実装なら、決着直後の32tick凍結のぶんだけ早く切る", () =>
        {
            // 決着の直後に32tickの凍結を入れる。凍結中は両側ともVALIDが立たない
            var w = DecidedWindow(200, 20, i => i < 21 || i > 52, [5]);
            var cut = RoundCutIndex(w, 1);
            int legacy = 20 + RoundCutWantTicks;          // 誤った実装＝生tickで数える
            if (legacy != 91) return $"誤った実装の位置{legacy}（91のはずです。合成が狂っています）";
            if (cut != 123) return $"打ち切り位置{cut}（123のはず）";
            return cut != legacy ? null : "誤った実装と同じ位置になった（VALIDを数えていない）";
        });

        yield return ("「無い」と「0」: 猶予に届かない被弾窓は切らない（nullであって0ではない）", () =>
        {
            var w = DecidedWindow(70, 20, _ => true, [5]);
            if (RoundCutIndex(w, 1) is int got) return $"打ち切り位置{got}（届かないのでnullのはず）";
            return ForDisplay(w).TickCount == 70 ? null : "届いていないのに被弾窓が縮んだ";
        });

        yield return ("「無い」と「0」: 被弾窓の頭から既に決着している被弾窓はnull（0に寄せない）", () =>
        {
            var main = NewMain();
            main["result_state"] = IntCol(60, _ => 1);
            main["p1_hit_list_count"] = IntCol(60, _ => AnalysisTables.HitlistValid);
            var w = Synth(60, main, [5]);
            return RoundDecided(w) is null ? null : $"決着{RoundDecided(w)}（言えないはず）";
        });

        yield return ("合成: 事象が1つも無い被弾窓では尻を切らない（側が決まらない）", () =>
        {
            var w = DecidedWindow(200, 20, _ => true);
            return ForDisplay(w).TickCount == 200 ? null : "側が無いのに切った";
        });

        yield return ("合成: ラウンド開始の帯（index 10）の1tick手前で切る", () =>
        {
            var w = RoundStartWindow(60, 10, 5, [40]);
            if (KindIndex(w, FreezeSpans.KindRoundStart) != 10) return "合成の帯がround_startにならない";
            var cut = RoundStartCutIndex(w);
            return cut == 9 ? null : $"切る位置{cut}（9のはず）";
        });

        yield return ("否定: 帯の頭ちょうど（10）で切る誤った実装なら、切った被弾窓で帯の名前が変わる", () =>
        {
            var w = RoundStartWindow(60, 10, 5, [40]);
            // 誤った実装は`players`のビットが0のtickも切り落とす
            var legacy = KindIndex(CutHead(w, 10), FreezeSpans.KindRoundStart);
            if (legacy is not null) return $"誤った実装でもround_startが残った（{legacy}）。合成が狂っている";
            return KindIndex(CutHead(w, 9), FreezeSpans.KindRoundStart) == 1
                   ? null : "1tick手前で切ってもround_startが残らない";
        });

        yield return ("合成: 被弾窓の起点（被弾）より後ろの帯では切らない", () =>
        {
            var w = RoundStartWindow(60, 10, 5, [5]);
            if (KindIndex(w, FreezeSpans.KindRoundStart) != 10) return "合成の帯がround_startにならない";
            return RoundStartCutIndex(w) is null ? null : "被弾より後ろで切った（被弾が消える）";
        });

        yield return ("合成: index 0の帯では切らない（切る所が無い）", () =>
        {
            long v = AnalysisTables.HitlistValid;
            var main = NewMain(60);
            main["flags"] = IntCol(60, i => i < 1 ? 0 : AnalysisTables.FlagPlayersValid);
            main["p1_hit_list_count"] = IntCol(60, i => i < 5 ? 0 : v);
            main["p2_hit_list_count"] = IntCol(60, i => i < 5 ? 0 : v);
            var w = Synth(60, main, [40]);
            if (KindIndex(w, FreezeSpans.KindRoundStart) != 0) return "合成の帯がindex 0に出ない";
            return RoundStartCutIndex(w) is null ? null : "index 0の帯で切った";
        });

        yield return ("合成: 頭を切ると事象の位置がfirst_seq経由で追随する（40 → 31）", () =>
        {
            var w = RoundStartWindow(60, 10, 5, [40]);
            var cut = CutHead(w, 9);
            if (cut.Meta.FirstSeq != w.Meta.FirstSeq + 9) return "first_seqが動いていない";
            if (cut.TickCount != 51) return $"長さ{cut.TickCount}（51のはず）";
            return cut.Events()[0].Index == 31 ? null : $"事象{cut.Events()[0].Index}（31のはず）";
        });

        yield return ("否定: 列だけずらしてfirst_seqを直さない誤った実装なら、事象が9tickずれる", () =>
        {
            var w = RoundStartWindow(60, 10, 5, [40]);
            var legacy = new Window(w.Meta.Shifted(w.Meta.FirstSeq, 51, null),
                                    w.Cols.Slice(9), w.Main.Slice(9), MainColumns.Empty);
            return legacy.Events()[0].Index == 40 ? null : "誤った実装が40を返さない（合成が狂っている）";
        });

        yield return ("否定: 頭を切ってPreを残す誤った実装なら、前のラウンドの発動が今の被弾窓の起点に出る", () =>
        {
            var main = NewMain();
            main["p1_gauge"] = FloatCol(20, _ => 400.0);
            var pre = NewMain();
            // 被弾窓の1tick前で400 → 200（前のラウンドのC3）
            pre["p1_gauge"] = FloatCol(4, i => i == 3 ? 200.0 : 400.0);
            var w = Synth(20, main, [10], pre);
            if (w.PreCount != 4) return "合成のPreが4tick無い";

            var kept = new Window(w.Meta.Shifted(w.Meta.FirstSeq + 1, 19, null),
                                  w.Cols.Slice(1), w.Main.Slice(1), w.Pre);
            var keptCards = CardEvents.For(kept).Cards();
            if (keptCards.Count != 1) return $"誤った実装の起点{keptCards.Count}件（1件のはずです。合成が狂っています）";
            if (keptCards[0].Index >= 0) return "誤った実装の起点が被弾窓の中に出た（合成が狂っている）";

            var cut = CutHead(w, 1);
            if (cut.PreCount != 0) return "Preを捨てていない";
            int n = CardEvents.For(cut).Cards().Count;
            return n == 0 ? null : $"頭を切った被弾窓に前のラウンドの起点が{n}件残った";
        });

        yield return ("否定: 尻を先に切る誤った実装なら、頭のラウンド開始が被弾窓の外へ落ちて切れなくなる", () =>
        {
            // 決着はindex 20、ラウンド開始の帯はindex 100、被弾はindex 150
            var w = RoundStartWindow(300, 100, 5, [150], decidedAt: 20);

            var tail = RoundCutIndex(w, 1);
            if (tail != 91) return $"尻の位置{tail}（91のはずです。合成が狂っています）";
            var tailFirst = CutTail(w, tail.Value + 1);
            var h = RoundStartCutIndex(tailFirst);
            var legacy = h is > 0 ? CutHead(tailFirst, h.Value) : tailFirst;
            if (legacy.TickCount != 92) return $"誤った実装の長さ{legacy.TickCount}（92のはず）";

            var got = ForDisplay(w);
            if (got.TickCount != 201) return $"長さ{got.TickCount}（201のはず）";
            if (got.Meta.FirstSeq != w.Meta.FirstSeq + 99) return "頭が99tick落ちていない";
            return got.TickCount != legacy.TickCount ? null : "誤った実装と同じ答えになった（順が効いていない）";
        });
    }
}
