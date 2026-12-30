namespace TH09.Rules;

/// <summary>Story / Extraの最終スコアを決める。履歴・リプレイ・統計で同じ値になるように共通にしている。</summary>
/// <remarks>スコアは面をまたいで増え続けるので、面ごとの<c>stages.score_at_end</c>の最大が最終スコアになる。最後の面の値が空でも前の面までのスコアが出る。</remarks>
public static class StoryFinalScore
{
    /// <summary>面を1つ読むたびに呼び、それまでの最大を返す。スコアが空の面は無視する。</summary>
    public static long? Fold(long? best, long? stageScoreAtEnd)
        => stageScoreAtEnd is long v && (best is null || v > best) ? v : best;

    /// <summary>スコアのある面が1つもなければ、最後のクリアボーナスの<c>score_after_bonus</c>を使う。履歴だけが使う。</summary>
    public static long? OrBonus(long? best, long? lastBonusScore) => best ?? lastBonusScore;
}
