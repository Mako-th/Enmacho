using System.Globalization;

namespace TH09.Shell.Data;

/// <summary>統計タブの「定義・根拠」に出す説明の段落。</summary>
/// <remarks>
/// 画面と検査用の出力の両方が使う。12段落目までは検査が期待値（<c>stats_leaf_synth.json</c>）と1段落ずつ比べる。期待値と違ってよいのは列名の言い換えと5段落目だけ。
/// 件数は書かない。データによって変わる件数は<see cref="StatsNotes"/>が出す。
/// </remarks>
internal static class StatsDefinitions
{
    /// <summary>5段落目の「戻る / 進む」の説明。</summary>
    /// <remarks>移動の履歴（<c>StatsNavState</c>）は区分とパスだけを記録し、表示の設定は記録しない。</remarks>
    public const string HistoryParagraph =
        "戻る / 進むの対象は階層（区分とパス）の移動のみです（キャラのチェックなどの表示設定は戻りません）。";

    /// <summary>13段落目の、自己ベストの出典の説明。期待値にはない段落。</summary>
    public const string ExtraSourceNote =
        "「最高最終スコア」「終了スコア最高」「ラウンド最長時間」の3つのカードには出典（実プレイ #… または 走査 #…）を表示しています。"
        + "未走査のリプレイにそのカードより大きい記録がある場合のみ、「未走査リプレイ #… に …」を追記します（最終スコアは下限のため≥が付きます）。";

    /// <summary>14の段落を画面に出す順に返す。</summary>
    /// <param name="p">読み込んだ統計のデータ。1段落目に出す名前と件数に使う。</param>
    public static List<string> All(StatsPayload p)
    {
        var notes = new List<string>();

        // #1: 自分のサイドの判定に使った名前と件数。名前は利用者のデータなので訳さない
        var one = L.T("自分の名前: {0}", p.MyName ?? L.T("不明"));
        one += p.OwnNames.Count > 0
            ? L.T("  ＝ {0}", string.Join(" / ", p.OwnNames.Select(
                  x => x.Name + " " + x.Count.ToString("N0", CultureInfo.InvariantCulture))))
            : L.T("（名前の記録なし）");
        if (p.DroppedNames.Count > 0)
            one += L.T("  相手のサイドにもある表記は判定に使用していません: {0}",
                       string.Join(" / ", p.DroppedNames.Select(
                           x => x.Name + " " + x.Count.ToString("N0", CultureInfo.InvariantCulture))));
        notes.Add(one);

        // #2
        notes.Add(L.T("自分のサイドを特定できないマッチは集計から除外しています。"));

        // #3
        notes.Add(L.T("「仮」と付いた記録は、自分のサイドを特定できないネット対戦の実プレイです。1Pとして集計しています。"));

        // #4
        notes.Add(L.T("表の真上の帯には、絞り込みで1つに決まる値のみを表示します。"));

        // #5
        notes.Add(L.T(HistoryParagraph));

        // #6
        notes.Add(L.T("プレイの最終スコアは、各面の終了スコアの最大値です（面ごとのスコアの合計とは異なります）。"));

        // #7
        notes.Add(L.T("面の内訳では表を2枚に分けています。上は終了スコアと時間、下は区間スコア（その面で稼いだスコア）で、どちらもラウンドごとの値です。"
            + "最短時間にのみ、自己ベストと同じ下限{0}fを適用しています。",
            StatsLeafQuery.MinStageFrames.ToString(CultureInfo.InvariantCulture)));

        // #8
        notes.Add(L.T("クリアボーナスは、面をクリアしたラウンド（最後のラウンド）の行にのみ記録されるため、この列のnは他の列より小さくなります。"
            + "「（CB除く）」の列は、その表の主な列からそのラウンドのクリアボーナスのみを引いた値です。"));

        // #9: 残機の説明は列の吹き出しと同じ文を使う
        notes.Add(L.T("残機は、{0}です（Matchの表には残機の列を表示しません）。", L.T(StatsAggColumns.LivesTip)));

        // #10
        notes.Add(L.T("ローカル対人では相手プレイヤーの名前が記録されないため、相手プレイヤーの段は「（名前なし）」1つになります。"));

        // #11
        notes.Add(L.T("「自サイドボス時間」は、自サイドにボスが出現していた時間です（相手にボスを送った時間ではありません）。"));

        // #12
        notes.Add(L.T("ラウンドごとの時間の列では、時間の記録がないラウンドを「—」と表示します（0とは表示しません）。"
            + "中断・進行中のラウンドには（中断）（進行中）と付けます。"));

        // #13: 期待値にない段落
        notes.Add(L.T(ExtraSourceNote));

        // #14: 期待値にない段落
        notes.Add(L.T("相手キャラで絞り込むと、該当する面のない行は内訳表に表示されないため、内訳表のプレイ数の合計がカードのプレイ回数より少なくなる場合があります。"));

        return notes;
    }
}
