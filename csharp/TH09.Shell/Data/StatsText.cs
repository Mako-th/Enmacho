namespace TH09.Shell.Data;

/// <summary>統計の列・群・カードの名前と定義の文を画面の言語にする。</summary>
/// <remarks>
/// 名前は日本語のまま<see cref="StatsLeafColumns"/>などの表に入れ、画面に出すときだけこの型を通す。
/// 日本語の名前は<c>EnmaCho.ini</c>に保存する列の並びと非表示の鍵でもある。訳した名前を保存すると言語を変えたときに読めなくなる。
/// 利用者が付けた区切りの名前は、既定の名前と同じときだけ訳される。
/// </remarks>
internal static class StatsText
{
    /// <summary>列の見出しだけ英語を変える名前。設定画面の単位の「スコア」は<c>score</c>、列の見出しは<c>Score</c>。</summary>
    private static readonly string[] ColumnWords = ["スコア"];

    /// <summary>幅の決まった列の見出しなので短い英語にする名前。ほかの場所では<c>Your character</c> / <c>Opponent character</c>と出す。</summary>
    private static readonly string[] ShortWords = ["自キャラ", "相手キャラ"];

    /// <summary>列・群・カードの名前を画面の言語にする。</summary>
    /// <remarks>要約カードには保存用の鍵と画面に出す日本語が違うものがある。<see cref="StatsLeafQuery.CardNames"/>で画面の日本語に直してから訳す。</remarks>
    public static string Word(string ja)
        => StatsLeafQuery.CardNames.TryGetValue(ja, out var card) ? (card.Ctx is null ? L.T(card.Ja) : L.T(card.Ja, ctx: card.Ctx))
         : Array.IndexOf(ColumnWords, ja) >= 0 ? L.T(ja, ctx: "column")
         : Array.IndexOf(ShortWords, ja) >= 0 ? L.T(ja, ctx: "short")
         : L.T(ja);

    /// <summary>ツールチップに出す列の定義を画面の言語にする。</summary>
    /// <remarks>「最短時間」の下限の説明には<see cref="StatsLeafQuery.MinStageFrames"/>の値が入る。英語の表に数を書かなくて済むよう、数を{0}にした文で訳す。</remarks>
    public static string Tip(string ja)
        => ja == StatsAggColumns.GuardTip ? L.T("自己ベストと同じ下限{0}f", StatsLeafQuery.MinStageFrames) : L.T(ja);
}
