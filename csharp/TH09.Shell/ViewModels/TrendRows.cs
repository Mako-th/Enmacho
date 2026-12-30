using System.Globalization;
using TH09.Analysis;
using TH09.Shell.Data;

namespace TH09.Shell.ViewModels;

// 「数値の推移」の左の一覧の行と、グラフの上の表。中身はTimelineViewModelが作った折れ線・帯・マーカーなどを並べ直したもの。

/// <summary>左の一覧のチェック1つ。折れ線・帯・マーカーが実装する。</summary>
internal interface ITrendCheck
{
    /// <summary>サイドまで含めた名前。吹き出しと読み上げに使う。</summary>
    string Display { get; }
    int Side { get; }
    /// <summary>件数。折れ線には件数がないので空。</summary>
    string CountText { get; }
    bool IsOn { get; set; }
    Avalonia.Media.IBrush? Swatch { get; }
}

/// <summary>左の一覧の1行。同じ項目の1Pと2Pをまとめたもの。</summary>
internal sealed class TrendPairRow
{
    /// <summary>サイドを除いた名前。</summary>
    public required string Display { get; init; }
    /// <summary>マーカーの形。折れ線と帯では空。</summary>
    public string Glyph { get; init; } = "";
    public bool HasGlyph => Glyph.Length > 0;
    /// <summary>色の見本に使うもの。1Pと2Pで色は同じ。</summary>
    public required ITrendCheck First { get; init; }
    public ITrendCheck? P1 { get; init; }
    public ITrendCheck? P2 { get; init; }
    /// <summary>どちらのサイドにも属さない項目（内部ランクなど）のチェック。1Pか2Pの項目では<c>null</c>。</summary>
    public ITrendCheck? Both { get; init; }

    /// <summary>鍵が同じものを1行にまとめる。行の順は鍵が最初に出てきた順。</summary>
    public static List<TrendPairRow> Of<T>(IEnumerable<T> items, Func<T, string> key, Func<T, string> name,
                                           Func<T, string>? glyph = null) where T : class, ITrendCheck
        => items.GroupBy(key, StringComparer.Ordinal).Select(g => new TrendPairRow
        {
            Display = name(g.First()),
            Glyph = glyph?.Invoke(g.First()) ?? "",
            First = g.First(),
            P1 = g.FirstOrDefault(x => x.Side == 1),
            P2 = g.FirstOrDefault(x => x.Side == 2),
            Both = g.FirstOrDefault(x => x.Side is not (1 or 2)),
        }).ToList();
}

/// <summary>グラフの上の表のマス1つ。</summary>
/// <param name="V">値。</param>
/// <param name="Sub">値に添えるマッチの通算。なければ空。</param>
internal sealed record TrendInfoCell(string V, string Sub)
{
    public static readonly TrendInfoCell None = new(ReplayFormat.Missing, "");
}

/// <summary>グラフの上の表の列1つ。</summary>
internal sealed record TrendInfoColumn(string Header, bool IsNumber, TrendInfoCell P1, TrendInfoCell P2);

/// <summary>グラフの上に出す値。両サイドに共通の値の行と、1P・2Pの値の表。</summary>
internal sealed record TrendInfo(List<KvRow> Common, List<TrendInfoColumn> Columns)
{
    public static readonly TrendInfo Empty = new([], []);
    public bool HasColumns => Columns.Count > 0;

    /// <summary>名前が<c>p1_</c>か<c>p2_</c>で始まる値を表に、ほかの値を共通の行に入れる。順は変えない。知らない項目も出す。</summary>
    public static TrendInfo Of(IEnumerable<(string Field, TimelineLabel Label)> labels)
    {
        var common = new List<KvRow>();
        var order = new List<string>();
        var cells = new Dictionary<(string, int), TrendInfoCell>();
        foreach (var (field, label) in labels)
        {
            int side = FieldDisplay.SideOf(field);
            if (side == 0)
            {
                common.Add(TrendTables.LabelText(field, label));
                continue;
            }
            string b = FieldDisplay.PairBase(field);
            if (!order.Contains(b)) order.Add(b);
            cells[(b, side)] = Cell(field, label);
        }
        return new(common, order.Select(b => new TrendInfoColumn(
            Header(b), b is not ("character" or "control"),
            cells.GetValueOrDefault((b, 1), TrendInfoCell.None),
            cells.GetValueOrDefault((b, 2), TrendInfoCell.None))).ToList());
    }

    /// <summary>マスの値。マッチの通算で数える項目はこのラウンドの回数を出して通算を添える。</summary>
    private static TrendInfoCell Cell(string field, TimelineLabel label)
        => label.IsCumulative
            ? new(label.RoundDelta!.Value.ToString(CultureInfo.InvariantCulture), L.T("通算{0}", label.Total!.Value))
            : new(TrendTables.LabelText(field, label).V, "");

    private static string Header(string b)
    {
        switch (b)
        {
            case "character": return L.T("キャラ");
            case "control": return L.T("操作");
            case "cpu_level": return "CPU Lv";
            case "wins": return L.T("取得R");
            case "lives": return L.T("残機");
        }
        foreach (var (suffix, ja) in TrendTables.CounterSuffixes)
            if (suffix == "_" + b) return L.T(ja);
        return b;
    }
}
