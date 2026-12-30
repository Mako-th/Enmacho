namespace TH09.Analysis;

/// <summary>記録の項目ごとにリプレイ推移グラフでの表示のしかたを決める。</summary>
/// <remarks>
/// 表示の種類は次の6つ。元の表は<c>TH09_記録項目_表示種別.xlsx</c>。
/// <c>AXIS</c> = 横軸（<c>round_frames</c>だけ）
/// <c>LINE</c> = 折れ線
/// <c>BAND</c> = 帯
/// <c>LABEL</c> = グラフの外に出す値
/// <c>INTERNAL</c> = 描かない。マーカー・帯・値が欠けた区間を決めるのに使う
/// <c>NONE</c> = 表示しない
/// </remarks>
public static class FieldDisplay
{
    private static readonly Dictionary<string, string> Kinds = BuildKinds();
    private static readonly Dictionary<string, double> Scales = BuildScales();

    private static Dictionary<string, string> BuildKinds() =>
        Packed.Map(AnalysisTables.DisplayKindsPacked, nameof(AnalysisTables.DisplayKindsPacked), s => s, s => s);

    private static Dictionary<string, double> BuildScales() =>
        Packed.Map(AnalysisTables.DisplayScalePacked, nameof(AnalysisTables.DisplayScalePacked),
                   s => s, s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>表にある項目の数。</summary>
    public static int Count => Kinds.Count;

    /// <summary>項目の表示の種類。表にない項目は<c>NONE</c>。</summary>
    public static string Kind(string name) => Kinds.TryGetValue(name, out var k) ? k : "NONE";

    /// <summary>指定した表示の種類の項目名を記録の列の順に返す。</summary>
    public static List<string> NamesOf(params string[] kinds)
    {
        var want = new HashSet<string>(kinds, StringComparer.Ordinal);
        return Packed.Rows(AnalysisTables.DisplayKindsPacked, 2, nameof(AnalysisTables.DisplayKindsPacked))
                     .Where(f => want.Contains(f[1]))
                     .Select(f => f[0]).ToList();
    }

    /// <summary>表示するときに掛ける倍率。<c>null</c> = 表にない（そのまま表示する）。記録にはゲームの値がそのまま入っている。</summary>
    public static double? Scale(string name) => Scales.TryGetValue(name, out var s) ? s : null;

    /// <summary>1Pと2Pの項目を同じ系列にまとめるための名前。<c>p1_gauge</c>も<c>p2_gauge</c>も<c>gauge</c>になる。</summary>
    public static string PairBase(string name) =>
        name.Length >= 3 && (name.StartsWith("p1_", StringComparison.Ordinal)
                             || name.StartsWith("p2_", StringComparison.Ordinal))
            ? name[3..] : name;

    public static int SideOf(string name) =>
        name.StartsWith("p1_", StringComparison.Ordinal) ? 1
        : name.StartsWith("p2_", StringComparison.Ordinal) ? 2 : 0;
}
