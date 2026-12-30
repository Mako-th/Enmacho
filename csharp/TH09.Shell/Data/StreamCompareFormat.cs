using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>SB / PB / Target / WRの値と差分を配信パネルとプレイタブの行にする。</summary>
/// <remarks>
/// 値は<see cref="TH09.Record.StreamBests"/>が計算する。隠す設定の項目もそちらでは計算し、この型が行にするときに除く。
/// Story / Extraは進行中の面の行を出す。進行中の面がなければ最後の面。面の途中のラウンドの地点も含む。Matchは1地点だけ。
/// 作るのは4項目の行だけ。面や相手の見出しは本文にあるので作らない。
/// 行を本文のどこに入れるかは<c>PlayLiveQuery.Compose</c>が<see cref="PlayInsertBlock"/>の面とラウンドで決める。
/// </remarks>
internal static class StreamCompareFormat
{
    /// <summary>値が未設定か未確定のときの文字。0と区別する。</summary>
    public const string Dash = "—";

    /// <summary>項目名の幅。いちばん長い<c>Target:</c>の7文字。<see cref="TH09.Record.StreamBests.AllKinds"/>に長い名前を足したら広げる。</summary>
    public const int LabelWidth = 7;

    /// <summary>値と差分の間の空白。</summary>
    /// <remarks>項目名・値・差分がいちばん長いとき、1文字なら配信パネルの幅の30桁（<c>PlayLiveQuery.NarrowRuleWidth</c>）にちょうど収まる。2文字だとはみ出す。</remarks>
    public const string Gap = " ";


    /// <summary>出す地点を選ぶ。</summary>
    /// <returns>Story / Extraは選んだ面の行をすべて。Matchは1行。どちらもなければ空。</returns>
    public static IReadOnlyList<StreamSpotRow> PickSpots(StreamPanelView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (view.Match is { } m) return [m];
        if (view.Stages.Count == 0) return [];
        // 進行中の面を探す。Roundがnullの行は面の終了時の地点で、面ごとに1行ある
        long? target = null;
        foreach (var s in view.Stages)
            if (s.Round is null && s.Running) { target = s.Stage; break; }
        target ??= view.Stages[^1].Stage;
        return [.. view.Stages.Where(s => s.Stage == target)];
    }

    /// <summary>選んだ地点を本文に入れるブロックにする。</summary>
    /// <param name="hidden">出さない項目の名前。<c>null</c>なら4項目とも出す。すべて隠すと<see cref="PlayInsertBlock.Lines"/>が空になり本文には何も入らない。</param>
    /// <param name="narrow">配信パネルの幅（30桁）で作るか。<c>true</c>なら出所（<c>走査 #5366</c>）を省く。</param>
    public static IReadOnlyList<PlayInsertBlock> ComposeBlocks(StreamPanelView view,
                                                               IReadOnlyList<string>? hidden = null,
                                                               bool narrow = false)
        => [.. PickSpots(view).Select(
               s => new PlayInsertBlock(s.Stage, s.Round, ComposeItemLines(s, hidden, narrow)))];

    /// <summary>1地点の各項目の行を作る。値と差分の桁はこの地点で出す行の中でそろえる。</summary>
    /// <param name="hidden">出さない項目の名前。<c>null</c>ならすべて出す。</param>
    /// <param name="narrow">配信パネルの幅で作るか（<see cref="ComposeBlocks"/>と同じ）。</param>
    public static IReadOnlyList<PlayTextLine> ComposeItemLines(StreamSpotRow spot,
                                                               IReadOnlyList<string>? hidden = null,
                                                               bool narrow = false)
    {
        ArgumentNullException.ThrowIfNull(spot);
        var asTime = spot.IsTime;
        IReadOnlyList<StreamCompareItem> items;
        if (hidden is null || hidden.Count == 0) items = spot.Items;
        else
        {
            var visible = new HashSet<string>(StreamBests.Visible(hidden), StringComparer.Ordinal);
            items = [.. spot.Items.Where(i => visible.Contains(i.Kind))];
        }
        var valueWidth = 0;
        var deltaWidth = 0;
        foreach (var i in items)
        {
            valueWidth = Math.Max(valueWidth, ValueText(i, asTime).Length);
            deltaWidth = Math.Max(deltaWidth, DeltaText(i, asTime).Length);
        }
        return [.. items.Select(i => ComposeItem(i, asTime, valueWidth, deltaWidth, narrow))];
    }

    private static string ValueText(StreamCompareItem item, bool asTime)
        => item.Value is long v ? (asTime ? ReplayFormat.FineFrames(v) : LiveFormat.Grouped(v)) : Dash;

    private static string DeltaText(StreamCompareItem item, bool asTime)
        => item.Delta is long d ? (asTime ? ReplayFormat.SignedFineFrames(d) : LiveFormat.SignedGrouped(d))
                                : Dash;

    /// <summary>1項目の行を作る。</summary>
    /// <param name="asTime">値がフレーム数か。<c>true</c>（Match）なら<c>01:30.5</c>の形、<c>false</c>ならスコアとして桁区切りで出す。</param>
    /// <param name="valueWidth">値の桁数。足りない分は左に空白を入れる。</param>
    /// <param name="deltaWidth">差分の桁数。足りない分は左に空白を入れる。</param>
    /// <param name="narrow">
    /// 配信パネルの幅で作るか。<c>true</c>なら出所を省く。出所を付けると30桁をはみ出すため。プレイタブは66桁なので付ける。
    /// 別のラウンドの値を使った印（<c>（R2）</c> / <c>（面終了時）</c>）は幅に関係なく出す。印がないと今のラウンドの目標と比べたように見えるため。
    /// </param>
    private static PlayTextLine ComposeItem(StreamCompareItem item, bool asTime,
                                            int valueWidth, int deltaWidth, bool narrow)
    {
        var label = (item.Kind + ":").PadRight(LabelWidth);
        var value = ValueText(item, asTime);
        var delta = DeltaText(item, asTime);
        // 桁をそろえる空白は値や差分と別のスパンにする。PlaySpan.Signedは先頭の + / - で色を決めるので差分の前に空白を付けると色が付かない
        var spans = new List<PlaySpan>
        {
            PlaySpan.Label(label + " "),
            PlaySpan.Body(new string(' ', Math.Max(valueWidth - value.Length, 0))),
            PlaySpan.Value(value),
            PlaySpan.Body(Gap + new string(' ', Math.Max(deltaWidth - delta.Length, 0))),
            PlaySpan.Signed(delta),
        };
        // 出所はマッチの番号まで出す。「（Replay #N）」も付けるのは統計タブだけ
        if (!narrow && item.Source is BestSource src)
            spans.Add(PlaySpan.Label("  " + StatsBestSource.Label(src, includeReplayId: false)));
        // 目標がこのラウンドになく別のラウンドか全体の値を使ったときは、どれを使ったかを出す
        if (item.Fallback)
            spans.Add(PlaySpan.Label(item.UsedRound is long ur ? L.T("（R{0}）", ur)
                                     : asTime ? L.T("（マッチ全体）") : L.T("（面終了時）")));
        return new PlayTextLine(spans);
    }
}
