using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Analysis;

namespace TH09.Shell.ViewModels;

/// <summary>右の列の帯グラフ1本。</summary>
/// <remarks><see cref="Values"/>の<c>null</c>は読めなかったtickを表す。0と区別し、線を切って描く。</remarks>
internal sealed class StripSeries
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public required double Lo { get; init; }
    public required double Hi { get; init; }
    public required double[] Marks { get; init; }
    public required double?[] Values { get; init; }
    /// <summary>線を引けない理由。引けるなら<c>null</c>。</summary>
    public string? Note { get; init; }
}

/// <summary>帯グラフの定義。</summary>
internal static class HitWindowStrips
{
    /// <summary>主リングの列をそのまま描く帯の一覧。上限が<c>null</c>なら被弾窓の最大値に合わせて伸縮する。</summary>
    /// <remarks>
    /// 弾数の2本の上限はゲームが持つ弾数の上限に固定する。
    /// <c>bullet_fairy</c>は175（<c>0x00412A28 cmp $0xaf</c>）、<c>bullet_rival</c>は360（<c>0x00412B38 cmp $0x168</c>）。
    /// <c>enemy_total</c>は上限の128まで届かず線が下に潰れるので伸縮にする。
    /// </remarks>
    public static readonly (string Key, string Label, double? Lo, double? Hi, double[] Marks)[] Spec =
    [
        ("gauge", "ゲージ", 0.0, 400.0, [200, 300, 400]),
        ("spell_points", "スペルポイント", 0.0, 999990.0, [100000, 300000, 500000]),
        ("bullet_fairy", "弾幕系の弾数", 0.0, 175.0, [50, 100, 150, 175]),
        ("bullet_rival", "カードアタック系の弾数", 0.0, 360.0, [100, 200, 300, 360]),
        ("enemy_total", "自サイドの敵数", null, null, []),
    ];

    // 記録の列（pN_ex_active）はそのサイドが撃ったExの数。Exは撃った側の相手のサイドに出るのでこの帯には相手の列の値を使う。
    public const string ExCountLabel = "このサイドのEx";
    public const string NoExActive = "この被弾窓にはExの数の記録がありません";

    // 値は0か1なので1の意味を見出しに書く。
    public const string InvincibleLabel = "無敵（1 ＝ 被弾しない）";

    /// <summary>目盛りの値から浮動小数点の誤差を落とす。</summary>
    public static double Tidy(double v) => Math.Round(v, 6);

    /// <summary>上限が伸縮する帯の目盛りを作る。</summary>
    /// <remarks>
    /// 範囲が被弾窓ごとに変わるので両端の値は必ず入れる。
    /// 重なる数字を省くのは、高さが分かる描画側で行う。
    /// </remarks>
    public static double[] AutoMarks(double? lo, double? hi, int want = 3)
    {
        if (lo is null || hi is null) return [];
        double a = lo.Value, b = hi.Value;
        if (!(b > a)) return [Tidy(b)];    // ずっと同じ値でも数字は出す
        double raw = (b - a) / Math.Max(1, want);
        double p = Math.Pow(10.0, Math.Floor(Math.Log10(raw)));
        double step = 10 * p;
        foreach (var s in new[] { 1.0, 2.0, 5.0, 10.0 })
        {
            if (s * p >= raw - 1e-9) { step = s * p; break; }
        }
        // 個数の帯なので両端が整数なら刻みも整数にする
        if (double.IsInteger(a) && double.IsInteger(b)) step = Math.Max(1.0, Math.Round(step));
        var outList = new List<double> { a };
        double v = Math.Ceiling(a / step) * step;
        while (v < b)
        {
            if (v > a + 1e-9) outList.Add(v);
            v += step;
        }
        outList.Add(b);
        return outList.Select(Tidy).ToArray();
    }
}

/// <summary>チャージゲージの上限・目盛り・見出し。</summary>
internal static class HitWindowGauge
{
    /// <summary>ゲージの上限。クイックに必要なゲージの最大値と同じ。</summary>
    public static double Max { get; } = QuickCards.QuickLevelByGauge.Max(x => x.Gauge);

    // 盤面の幅に収まる長さにする。検査が文字のまま比べる。
    public const string LegendJa = "チャージゲージ（上1P / 下2P。数字＝カード / ボスカードのLv）";

    // 1サイドぶんを描くときの見出し。どちらのサイドかは盤の見出しに出る。
    public const string LegendOneJa = "チャージゲージ（数字＝カード / ボスカードのLv）";

    // 同じ値の目盛りに名前が2つ付いたときの区切り。
    public const string MarkJoin = " / ";

    /// <summary>目盛りの値と名前。値の小さい順。</summary>
    /// <remarks>
    /// 通常発動で減る量（<see cref="QuickCards.DropLevel"/>）とクイックに必要な量（<see cref="QuickCards.QuickLevelByGauge"/>）を合わせる。
    /// 同じ値になる2つは1つの目盛りにまとめ、名前は通常発動を先に書く。
    /// </remarks>
    public static (double Value, string Text)[] Marks => _marks ??= BuildMarks(Data.AnalysisLabelText.CardLabel);

    // 名前が表示言語で変わるので言語が決まった後の最初の参照で作る。
    private static (double Value, string Text)[]? _marks;

    /// <summary>目盛りを作る。</summary>
    /// <param name="label">目盛りの名前を返す関数。診断は日本語の名前を返す関数を渡す。</param>
    internal static (double Value, string Text)[] BuildMarks(Func<CardSource, CardLevel, string> label)
    {
        var got = new Dictionary<double, List<string>>();
        void Put(double v, CardSource src, CardLevel lv)
        {
            if (!got.TryGetValue(v, out var list)) got[v] = list = [];
            list.Add(label(src, lv));
        }
        foreach (var (drop, lv) in QuickCards.DropLevel) Put(drop, CardSource.Gauge, lv);
        foreach (var (th, lv) in QuickCards.QuickLevelByGauge) Put(th, CardSource.Quick, lv);
        return got.Keys.OrderBy(x => x)
                  .Select(v => (v, string.Join(MarkJoin, got[v]))).ToArray();
    }
}

/// <summary>両サイドのチャージゲージの1tickぶんの値。<c>null</c>は読めなかったことを表す。</summary>
internal readonly record struct GaugeTick(
    double? Gauge1, double? Gauge2,
    double? Charge1, double? Charge2,
    double? CardLevel1, double? CardLevel2,
    double? BossCardLevel1, double? BossCardLevel2)
{
    /// <summary>1サイドぶんの値を取り出す。</summary>
    public (double? Gauge, double? Charge, double? CardLevel, double? BossCardLevel) Of(int side) =>
        side == 2 ? (Gauge2, Charge2, CardLevel2, BossCardLevel2)
                  : (Gauge1, Charge1, CardLevel1, BossCardLevel1);
}
