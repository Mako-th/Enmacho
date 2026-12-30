using TH09.Record.Generated;
using TH09.TickBus;

namespace TH09.Record;

/// <summary>被弾窓の長さの設定に無理があるときの警告を作る。長さの上限の計算は<see cref="HitWindowLengths"/>にある。</summary>
public static class HitWindowWarnings
{
    /// <summary>この長さで記録すると起きる問題を1件ずつ文にして返す。なければ空。</summary>
    /// <remarks>設定できる範囲に入っているかは調べない。範囲に丸めるのは<see cref="HitWindowLengths.Clamp"/>。</remarks>
    /// <param name="maxWindow">近い被弾をまとめた被弾窓1本の生tickの上限。<c>null</c> = <see cref="HitWindowLengths.MaxWindowTicks"/>で計算する。</param>
    public static List<string> Of(int before, int after, int? maxWindow = null)
    {
        int need = HitWindowLengths.HeadRawMax(before) + HitWindowLengths.TailRawMax(after);
        int mw = maxWindow ?? HitWindowLengths.MaxWindowTicks(before, after);
        var outv = new List<string>();
        if (need > HitWindowConst.MaxWindowRawCap)
            outv.Add($"被弾窓1本の要求{need}生tickが絶対の上限{HitWindowConst.MaxWindowRawCap}を"
                     + $"超えています（{HitWindowLengths.Note(before, after, true)}）。"
                     + $"尾が{need - HitWindowConst.MaxWindowRawCap}tickぶん切られます");
        if (mw < need)
            outv.Add($"マージ上限{mw}が被弾窓1本の要求{need}を下回っています。"
                     + "被弾1件だけの被弾窓でも尾が切られます（印はhitsのmerge_capped）");
        // 被弾窓が終わってから先頭が座標リングで上書きされるまでの余裕（tick）
        long grace = CoordLayout.Capacity - CoordRingReader.DefaultMargin - mw;
        if (grace <= 0)
            outv.Add($"被弾窓（{mw}生tick）が座標リング（{CoordLayout.Capacity}tick）を食い切っています。"
                     + "書き手に追い越されて被弾窓を読み戻せません");
        return outv;
    }
}
