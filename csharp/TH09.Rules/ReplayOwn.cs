namespace TH09.Rules;

/// <summary>リプレイが自分のものかと、自分が1Pと2Pのどちらかを決める。</summary>
/// <remarks>
/// <c>replays</c>の<c>own_override</c>（利用者が手で決めた値）を使う。<c>NULL</c>なら<c>owner_side</c>（登録時の自動判定）を使う。
/// 値の意味は2列とも同じ。
/// <c>NULL</c> = 未判定 / 0 = 他人 / 1 = 自分（1P） / 2 = 自分（2P） / 3 = 自分だが側は不明
/// <c>is_own</c>の列は使わない。利用者が<c>own_override</c>を変えても更新されないため。
/// </remarks>
public static class ReplayOwn
{
    /// <summary>自分のリプレイだが側は不明。</summary>
    public const int OwnUnknownSide = 3;

    /// <summary>自分のものかと、自分の側（1か2）を返す。側が不明なら<c>Side</c>は<c>null</c>。</summary>
    public static (bool Own, int? Side) Of(long? ownOverride, long? ownerSide)
    {
        var v = ownOverride ?? ownerSide;
        return (v is 1 or 2 or OwnUnknownSide,
                v is 1 or 2 ? (int)v.Value : null);
    }
}
