using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace TH09.Shell.Views;

/// <summary>子を幅で折り返して並べ、行と行の間に横線を描くパネル。</summary>
/// <remarks>
/// 統計タブの要約カードに使う。1行に収まるときは<c>WrapPanel</c>と同じ配置になり、線も行間の余白も入らない。
/// <c>Panel.Render</c>は継承先で変更できないので線は1pxの<c>Rectangle</c>を<c>VisualChildren</c>に置いて描く。
/// <c>Children</c>には入れない（<c>ItemsControl</c>の項目と混ざるため）。
/// </remarks>
internal sealed class RowRuledWrapPanel : Panel
{
    /// <summary>行と行の間の余白（画素）。線はその中央に引く。</summary>
    public static readonly StyledProperty<double> RowGapProperty =
        AvaloniaProperty.Register<RowRuledWrapPanel, double>(nameof(RowGap), 10);

    /// <summary>横線の色。nullなら線を引かない。</summary>
    public static readonly StyledProperty<IBrush?> RuleBrushProperty =
        AvaloniaProperty.Register<RowRuledWrapPanel, IBrush?>(nameof(RuleBrush));

    static RowRuledWrapPanel()
    {
        AffectsMeasure<RowRuledWrapPanel>(RowGapProperty);
        AffectsArrange<RowRuledWrapPanel>(RuleBrushProperty);
    }

    public double RowGap
    {
        get => GetValue(RowGapProperty);
        set => SetValue(RowGapProperty, value);
    }

    public IBrush? RuleBrush
    {
        get => GetValue(RuleBrushProperty);
        set => SetValue(RuleBrushProperty, value);
    }

    /// <summary>2行目以降の行の上端。</summary>
    private readonly List<double> _rowTops = new();

    /// <summary>行の間の横線。</summary>
    private readonly List<Rectangle> _rules = new();

    /// <summary>子を幅で折り返して行に分ける。</summary>
    private List<(double Top, double Height, int First, int Count)> Rows(double width)
    {
        var rows = new List<(double, double, int, int)>();
        double x = 0, y = 0, rowH = 0;
        int first = 0, count = 0;
        for (int i = 0; i < Children.Count; i++)
        {
            var c = Children[i];
            if (!c.IsVisible) { if (count == 0) first = i + 1; continue; }
            var s = c.DesiredSize;
            if (count > 0 && x + s.Width > width)
            {
                rows.Add((y, rowH, first, count));
                y += rowH + RowGap;
                x = 0; rowH = 0; first = i; count = 0;
            }
            x += s.Width;
            rowH = Math.Max(rowH, s.Height);
            count++;
        }
        if (count > 0) rows.Add((y, rowH, first, count));
        return rows;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var c in Children) c.Measure(availableSize);
        var rows = Rows(availableSize.Width);
        double w = 0, h = 0;
        foreach (var (top, height, first, count) in rows)
        {
            double rw = 0;
            for (int i = first; i < first + count; i++)
                if (Children[i].IsVisible) rw += Children[i].DesiredSize.Width;
            w = Math.Max(w, rw);
            h = top + height;
        }
        return new Size(w, h);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _rowTops.Clear();
        var rows = Rows(finalSize.Width);
        foreach (var (top, height, first, count) in rows)
        {
            if (top > 0) _rowTops.Add(top);
            double x = 0;
            for (int i = first; i < first + count; i++)
            {
                var c = Children[i];
                if (!c.IsVisible) continue;
                var s = c.DesiredSize;
                c.Arrange(new Rect(x, top, s.Width, height));
                x += s.Width;
            }
        }
        ArrangeRules(finalSize.Width);
        return finalSize;
    }

    private void ArrangeRules(double width)
    {
        int want = RuleBrush is null ? 0 : _rowTops.Count;
        while (_rules.Count < want)
        {
            var r = new Rectangle { Height = 1, IsHitTestVisible = false };
            _rules.Add(r);
            VisualChildren.Add(r);
        }
        while (_rules.Count > want)
        {
            var r = _rules[^1];
            _rules.RemoveAt(_rules.Count - 1);
            VisualChildren.Remove(r);
        }
        for (int i = 0; i < want; i++)
        {
            // yを整数にしないと1pxの線がぼやける
            double y = Math.Round(_rowTops[i] - RowGap * 0.5);
            var r = _rules[i];
            r.Fill = RuleBrush;
            r.Measure(new Size(width, 1));
            r.Arrange(new Rect(0, y, width, 1));
        }
    }
}
