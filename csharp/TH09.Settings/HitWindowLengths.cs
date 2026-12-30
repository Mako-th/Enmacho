using System.Globalization;
using TH09.Record.Generated;

namespace TH09.Settings;

/// <summary>被弾窓の長さの上限と、設定値の丸め。</summary>
/// <remarks>
/// 長さの設定は被弾した側の盤面が進んだtick（VALID）だけを数える。カットインや咲夜の時止めの間は盤面が止まり、ゲームのtick（生tick）だけが進む。
/// VALIDの数だけで区切ると停止が続いたときに生tickがいくらでも増えるので、生tickにも上限を設ける。
/// 被弾の後の上限は必ず要る。ラウンドが決着した被弾ではその側の盤面が止まったままになり、VALIDが設定の数に届かない。被弾窓は範囲が決まるまで書けない。
/// 被弾の前の上限に当たることはほとんどない。当たっても被弾窓が短くなるだけで済む。
/// 長さの設定についての警告は<c>TH09.Record</c>の<c>HitWindowWarnings</c>が出す。
/// </remarks>
public static class HitWindowLengths
{
    /// <summary>被弾の前に取る生tickの上限。</summary>
    public static int HeadRawMax(int before) => before * HitWindowConst.HeadRawFactor;

    /// <summary>被弾の後に取る生tickの上限。足している<see cref="HitWindowConst.TailRawSlack"/>はカットイン（32tick）が9回続く分。</summary>
    public static int TailRawMax(int after) => after + HitWindowConst.TailRawSlack;

    /// <summary>近い被弾をまとめた被弾窓1本の生tickの上限。</summary>
    /// <remarks>
    /// 被弾1件の前後の上限の和より小さくしない。小さくすると被弾1件だけの被弾窓でも後ろが切れる。そのため<see cref="HitWindowConst.MaxWindowTicks"/>は最小値として使う。
    /// 例外は<see cref="HitWindowConst.MaxWindowRawCap"/>を超えるとき。このときは<c>HitWindowWarnings</c>が警告する。設定できる長さは最大でも前600と後300で生tickは2,400になり、超えない。
    /// </remarks>
    public static int MaxWindowTicks(int before, int after) =>
        Math.Min(HitWindowConst.MaxWindowRawCap,
                 Math.Max(HitWindowConst.MaxWindowTicks, HeadRawMax(before) + TailRawMax(after)));

    /// <summary>被弾窓の長さをログに出す1行にする。渡された値を丸めずに出す。</summary>
    public static string Note(int before, int after, bool countValid) =>
        "数え方: " + (countValid ? "VALID" : "RAW")
        + "   前 " + before.ToString(CultureInfo.InvariantCulture) + " f"
        + "  /  後 " + after.ToString(CultureInfo.InvariantCulture) + " f";

    /// <summary>設定値を範囲に丸める。<c>null</c>（読めなかった値）は既定値にする。丸めたことを知らせるのは呼び出し側。</summary>
    public static (int Before, int After) Clamp(int? before, int? after) =>
        (One(before, HitWindowConst.WindowBeforeTicks,
             HitWindowConst.WindowBeforeMin, HitWindowConst.WindowBeforeMax),
         One(after, HitWindowConst.WindowAfterTicks,
             HitWindowConst.WindowAfterMin, HitWindowConst.WindowAfterMax));

    private static int One(int? v, int dflt, int lo, int hi) =>
        v is null ? dflt : Math.Max(lo, Math.Min(hi, v.Value));
}
