using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using TH09.Shell.ViewModels;

namespace TH09.Shell.Views;

// 「数値の推移」のグラフの描画。グラフの下にはボスの在場やCPU状態などの区間を示す帯を並べる。
// データの折れ線が罫線や帯に隠れないように次の順番で描く。
// 1. 時間軸の縦線と時刻の文字
// 2. パネルの枠と基準線
// 3. 帯の塗り
// 4. イベントの縦線とマーカー
// 5. データの折れ線
// 6. 縦軸の文字・項目名・帯の名前
// 文字が入る行の高さと左右の余白はFontから計算する。固定値だと文字を大きくしたときに目盛りの文字がグラフや時刻の行と重なるため。
// 凡例は描かない。画面の左の一覧で色が分かるため。

/// <summary>推移グラフの色。</summary>
internal sealed class TrendPalette
{
    /// <summary>サイドの色。1P、2P、どちらのサイドでもない項目の順。</summary>
    public static readonly string[] SideColors = ["#5bc8ff", "#ff8a5b", "#8bd450"];

    /// <summary>ステータスごとの色。7つ目からは先頭の色に戻る。</summary>
    /// <remarks>サイドの色と紛らわしい青と橙は使わない。色覚の違いがあってもステータスの色どうしやサイドの色と見分けが付く色を選んだ。暗い背景とのコントラスト比は4.5以上。</remarks>
    public static readonly string[] StatusColors =
        ["#f2e27a", "#9a78f0", "#d1488c", "#a6f2f2", "#bb6b1b", "#59c0a6"];

    /// <summary>色をステータスで分けるときの2Pの破線（線と隙間の長さ）。1Pは実線。色をプレイヤーで分けるときは2Pも実線。</summary>
    public static readonly double[] SideDash = [6, 4];

    private static readonly Dictionary<string, TrendPalette> Cache = new(StringComparer.Ordinal);

    public static TrendPalette Of(string themeName)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(themeName, out var p))
            {
                p = new TrendPalette(themeName == "light");
                Cache[themeName] = p;
            }
            return p;
        }
    }

    /// <summary>時間軸の縦線と、基準線を決めていない項目の目盛りの線。</summary>
    public IBrush Grid { get; }
    /// <summary>パネルの枠と名前のない基準線。</summary>
    public IBrush Line { get; }
    /// <summary>名前の付いた基準線。</summary>
    public IBrush Rule { get; }
    /// <summary>目盛りや帯の見出しの文字。</summary>
    public IBrush Sub { get; }
    /// <summary>項目名と帯の中に書くCPU状態の名前。</summary>
    public IBrush Fg { get; }

    /// <summary>項目名の背景。グラフの線と重なっても文字を読めるようにする。</summary>
    public IBrush Back { get; }

    private readonly IBrush[] _side;
    private readonly IBrush[] _sideFaint;
    private readonly IBrush[] _status;
    private readonly IBrush[] _statusFaint;

    /// <summary>イベントの縦線と重ねるモードの基準線の不透明度。</summary>
    public const byte FaintAlpha = 0x73;

    private TrendPalette(bool light)
    {
        Grid = Solid(light ? "#e6e8ee" : "#1e2330");
        Line = Solid(light ? "#d8dbe4" : "#272c38");
        Rule = Solid(light ? "#b9bfcc" : "#3a4152");
        Sub = Solid(light ? "#666e80" : "#828a9e");
        Fg = Solid(light ? "#14161c" : "#e7e9f0");
        Back = Faint(light ? "#ffffff" : "#0f1117", 0xb0);
        // 薄い色も最初に作っておく。描くときに_sideなどのIBrushから色を取り出して作ろうとしないこと。
        // ToImmutable()が返すのはImmutableSolidColorBrushなのでSolidColorBrushにキャストするとビルドは通っても描くときにInvalidCastExceptionになる。
        _side = SideColors.Select(Solid).ToArray();
        _sideFaint = SideColors.Select(h => Faint(h, FaintAlpha)).ToArray();
        _status = StatusColors.Select(Solid).ToArray();
        _statusFaint = StatusColors.Select(h => Faint(h, FaintAlpha)).ToArray();
    }

    private static IBrush Solid(string hex) => new SolidColorBrush(Color.Parse(hex)).ToImmutable();

    private static IBrush Faint(string hex, byte alpha)
    {
        var c = Color.Parse(hex);
        return new ImmutableSolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
    }

    private static int StatusIndex(int bi) => ((bi % StatusColors.Length) + StatusColors.Length) % StatusColors.Length;

    /// <summary>ステータスの通し番号 → 色。</summary>
    public IBrush Status(int bi) => _status[StatusIndex(bi)];

    /// <summary>ステータスの通し番号 → 薄い色（重ねるモードの基準線）。</summary>
    public IBrush StatusFaint(int bi) => _statusFaint[StatusIndex(bi)];

    private static int SideIndex(int side) => side == 2 ? 1 : side == 1 ? 0 : 2;

    /// <summary>サイド → 色。</summary>
    public IBrush SideColor(int side) => _side[SideIndex(side)];

    /// <summary>サイド → 薄い色（イベントの縦線）。</summary>
    public IBrush SideFaint(int side) => _sideFaint[SideIndex(side)];

    /// <summary>サイド → 帯の塗り。</summary>
    public static IImmutableBrush BandFill(int side, double alpha)
    {
        var c = side == 2 ? (255, 138, 91) : (91, 200, 255);
        return new ImmutableSolidColorBrush(Color.FromArgb(
            (byte)Math.Round(Math.Min(0.95, alpha) * 255), (byte)c.Item1, (byte)c.Item2, (byte)c.Item3));
    }
}

/// <summary>推移グラフ本体。</summary>
internal sealed class TimelineCanvas : Control
{
    /// <summary>文字の大きさ。行の高さや左右の余白もこの値から計算する。</summary>
    public const double Font = 11;
    public const double LineWidth = 1.6;
    /// <summary>マーカーの大きさ。マーカーの幅はこの値の2倍以内で高さは1.5倍以内。</summary>
    public const double Marker = 4;
    /// <summary>重ねるモードのグラフの高さ。</summary>
    public const double OverlayPlotH = 420;

    /// <summary>積むモードのパネルの間隔。上下のパネルの目盛りの文字が重ならない幅にする。</summary>
    public const double StackGap = 16;

    /// <summary>積むモードの1パネルの高さ。目盛りの少ないライフは低く、閾値の多いスペルポイントは高くする。</summary>
    public static double StackPanelH(string b) => b switch
    {
        "life_raw" => 75,
        "spell_points" => 150,
        _ => 130,
    };

    public static readonly StyledProperty<TimelineViewModel?> ModelProperty =
        AvaloniaProperty.Register<TimelineCanvas, TimelineViewModel?>(nameof(Model));

    public static readonly StyledProperty<int> RevisionProperty =
        AvaloniaProperty.Register<TimelineCanvas, int>(nameof(Revision));

    public static readonly StyledProperty<string> ThemeNameProperty =
        AvaloniaProperty.Register<TimelineCanvas, string>(nameof(ThemeName), "dark");

    static TimelineCanvas()
    {
        AffectsRender<TimelineCanvas>(ModelProperty, RevisionProperty, ThemeNameProperty);
        AffectsMeasure<TimelineCanvas>(ModelProperty, RevisionProperty);
    }

    public TimelineViewModel? Model
    {
        get => GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    /// <summary>グラフの中身が変わるたびにViewModelが1つ増やす番号。変わると高さを計算し直して描き直す。</summary>
    public int Revision
    {
        get => GetValue(RevisionProperty);
        set => SetValue(RevisionProperty, value);
    }

    public string ThemeName
    {
        get => GetValue(ThemeNameProperty);
        set => SetValue(ThemeNameProperty, value);
    }

    /// <summary>直前の描画で折れ線にした点の数。0なら折れ線を1本も描いていない。</summary>
    public int LastDrawnPoints { get; private set; }

    /// <summary>単体モードのパネル1枚の高さ。</summary>
    public static double SoloPlotH => Math.Round(Font * 13);

    /// <summary>単体モードでパネル1枚ごとに足す余白。時刻の行と項目名が入る。</summary>
    public static double SoloGap => LineHeight * 3 + 10;

    /// <summary>単体モードでパネルの上に空ける高さ。項目名を書く。</summary>
    public const double SoloTop = 16;

    /// <summary>単体モードの項目名とパネルの上端の間隔。</summary>
    private const double SoloLabelGap = 6;

    private static double LineHeight => Math.Round(Font * 1.35);

    /// <summary>帯1本の高さ。CPU状態の名前が中に入る高さにする。</summary>
    private static double BandHeight => Math.Round(Font * 1.45);
    private const double BandGap = 3;
    /// <summary>1Pの帯のグループと2Pの帯のグループの間隔。</summary>
    private const double BandGroupGap = 8;

    /// <summary>目盛りの文字とグラフの左端の間隔。</summary>
    private const double AxisGap = 6;
    /// <summary>帯のグループの左に引くサイドの色の縦棒の太さとその右の間隔。</summary>
    private const double BandBar = 3, BandBarGap = 5;
    /// <summary>帯のグループの見出し（「1Pサイド」）と帯の名前の間隔。</summary>
    private const double BandTitleGap = 12;

    /// <summary>マーカーの行の高さ。</summary>
    private const double MarkerLane = Marker * 2;
    /// <summary>グラフの上の余白。マーカーの行が2つ入る。上が1Pで下が2P。</summary>
    private const double PadT = MarkerLane * 2 + 3;

    /// <summary>同じ項目の1Pと2Pの線を上下にずらす幅。同じ値のときに片方の線が隠れないようにする。</summary>
    private const double PairShift = 0.9;

    /// <summary>縦軸に書く文字1つ。</summary>
    private readonly record struct AxisLabel(double V, string Text);

    /// <summary>グラフのパネル1枚。重ねるモードでは全部の項目で1枚。積むモードと単体モードでは項目ごとに1枚。</summary>
    private sealed record Panel(double Y0, double Y1, List<TrendSeries> List)
    {
        public double Y(double v, (double Lo, double Hi) r) => Y1 - (v - r.Lo) / Math.Max(1e-9, r.Hi - r.Lo) * (Y1 - Y0);
    }

    /// <summary>表示する系列を項目ごとにまとめる。同じ項目の1Pと2Pが1つのグループになる。</summary>
    private static List<List<TrendSeries>> ByBase(TimelineViewModel vm)
        => vm.Series.Where(s => s.IsOn).GroupBy(s => s.Base, StringComparer.Ordinal).Select(g => g.ToList()).ToList();

    /// <summary>同じ項目の1Pと2Pに共通の縦の範囲。別々の範囲で描くと同じ高さでも値が違ってしまう。</summary>
    private static (double Lo, double Hi) RangeOf(List<TrendSeries> pair) => (pair.Min(s => s.Lo), pair.Max(s => s.Hi));

    /// <summary>グラフ部分の高さ。積むモードと単体モードでは項目が増えると縦に伸びる。パネル1枚の高さは縮めない。</summary>
    private static double PlotHeight(TimelineViewModel vm)
    {
        if (vm.IsOverlay) return OverlayPlotH;
        var groups = ByBase(vm);
        if (vm.IsSolo) return Math.Max(1, groups.Count) * (SoloPlotH + SoloGap);
        return groups.Count == 0 ? StackPanelH("")
            : groups.Sum(g => StackPanelH(g[0].Base)) + StackGap * (groups.Count - 1);
    }

    private static List<Panel> PanelsOf(TimelineViewModel vm)
    {
        if (vm.IsOverlay) return [new(PadT, PadT + OverlayPlotH, vm.Series.Where(s => s.IsOn).ToList())];
        var panels = new List<Panel>();
        double top = PadT;
        foreach (var g in ByBase(vm))
        {
            if (vm.IsSolo)
            {
                panels.Add(new(top + SoloTop, top + SoloTop + SoloPlotH, g));
                top += SoloPlotH + SoloGap;
            }
            else
            {
                double h = StackPanelH(g[0].Base);
                panels.Add(new(top, top + h, g));
                top += h + StackGap;
            }
        }
        return panels;
    }

    // ---- 縦軸の文字 ----

    /// <summary>左の縦軸に書く文字。</summary>
    /// <remarks>
    /// 文字が重なるときは並びの先にあるものだけが描かれる（<see cref="DrawColumn"/>）。両端の値を必ず読めるように上端と下端を先に入れる。
    /// 値に名前の付いた基準線があれば数の代わりに名前を書く。両端のほかに数を書くのは単体モードだけ。
    /// </remarks>
    private static List<AxisLabel> AxisLabels(List<TrendSeries> pair, bool solo)
    {
        var (lo, hi) = RangeOf(pair);
        var marks = pair[0].Marks;
        string At(double v)
        {
            string? name = marks.FirstOrDefault(m => m.V == v).T;
            return string.IsNullOrEmpty(name) ? Fmt(v) : TrendTables.MarkText(name);
        }
        var list = new List<AxisLabel> { new(hi, At(hi)), new(lo, At(lo)) };
        foreach (var (v, t) in marks)
        {
            if (v <= lo || v >= hi) continue;
            if (t.Length > 0) list.Add(new(v, TrendTables.MarkText(t)));
            else if (solo) list.Add(new(v, Fmt(v)));
        }
        if (solo && marks.Length == 0)
            foreach (var v in NiceTicks(lo, hi)) list.Add(new(v, Fmt(v)));
        return list;
    }

    /// <summary>範囲の内側にあるきりのよい目盛り（両端は含まない）。</summary>
    public static List<double> NiceTicks(double lo, double hi)
    {
        var ticks = new List<double>();
        double span = hi - lo;
        if (!(span > 0) || double.IsInfinity(span)) return ticks;
        double raw = span / 4, unit = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double n = raw / unit;
        double step = unit * (n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10);
        for (double k = Math.Floor(lo / step) + 1; k * step < hi; k++) ticks.Add(k * step);
        return ticks;
    }

    /// <summary>重ねるモードで引く基準線。ライフのように名前のない基準線は引かない。</summary>
    /// <remarks>項目ごとに縦の範囲が違うので縦軸には数を書かず基準線の名前だけを書く。ゲージの名前は左に書く。ほかの項目の名前は右に書く。</remarks>
    private static IEnumerable<(TrendSeries S, double V, string Name, bool Left)> OverlayMarks(TimelineViewModel vm)
        => ByBase(vm).SelectMany(g => g[0].Marks.Where(m => m.T.Length > 0)
            .Select(m => (g[0], m.V, TrendTables.MarkText(m.T), g[0].Base == "gauge")));

    private static double WidestOf(IEnumerable<string> texts)
        => texts.Select(t => Math.Ceiling(Text(t, Font, Brushes.Black).Width)).DefaultIfEmpty(0).Max();

    /// <summary>左の余白。縦軸の文字と帯の見出しのうちいちばん長いものが入る幅にする。</summary>
    private static double LeftPad(TimelineViewModel vm)
    {
        double axis = vm.IsOverlay
            ? WidestOf(OverlayMarks(vm).Where(m => m.Left).Select(m => m.Name))
            : WidestOf(ByBase(vm).SelectMany(g => AxisLabels(g, vm.IsSolo)).Select(l => l.Text));
        var bands = vm.Bands.Where(b => b.IsOn).ToList();
        double band = bands.Count == 0 ? 0
            : BandBar + BandBarGap + WidestOf(bands.Select(b => TrendTables.SideTitle(b.Side)))
              + BandTitleGap + WidestOf(bands.Select(b => b.ShortName));
        return Math.Max(Math.Round(Font * 3), Math.Max(axis, band) + AxisGap + 4);
    }

    private static double RightPad(TimelineViewModel vm)
    {
        double names = vm.IsOverlay ? WidestOf(OverlayMarks(vm).Where(m => !m.Left).Select(m => m.Name)) : 0;
        return names > 0 ? names + AxisGap + 4 : Math.Round(Font * 1.6);
    }

    private static List<List<TrendBandRow>> BandGroups(TimelineViewModel vm)
        => vm.Bands.Where(b => b.IsOn).GroupBy(b => b.Side).Select(g => g.ToList()).ToList();

    private static double BandArea(TimelineViewModel vm)
    {
        var groups = BandGroups(vm);
        return groups.Count == 0 ? 0
            : groups.Sum(g => g.Count * (BandHeight + BandGap)) + (groups.Count - 1) * BandGroupGap;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var vm = Model;
        double w = double.IsInfinity(availableSize.Width) ? 800 : availableSize.Width;
        if (vm is null || !vm.HasRound) return new Size(w, 60);
        return new Size(w, BandTop(vm) + BandArea(vm) + 6);
    }

    /// <summary>帯の上端。グラフとの間に時刻の行が入る。単体モードではパネルごとの余白に時刻の行があるので空けない。</summary>
    private static double BandTop(TimelineViewModel vm)
        => PadT + PlotHeight(vm) + (vm.IsSolo ? 0 : LineHeight + 8);

    public override void Render(DrawingContext ctx)
    {
        LastDrawnPoints = 0;
        var vm = Model;
        if (vm is null || !vm.HasRound) return;
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        var T = TrendPalette.Of(ThemeName);

        double x0 = LeftPad(vm), x1 = Math.Max(x0 + 1, w - RightPad(vm));
        double t0 = vm.T0, t1 = vm.T1;
        double X(double t) => x0 + (t - t0) / Math.Max(1e-9, t1 - t0) * (x1 - x0);

        var panels = PanelsOf(vm);
        double plotBottom = PadT + PlotHeight(vm);
        double bandTop = BandTop(vm), bandArea = BandArea(vm);

        // 時間軸の縦線とイベントの縦線を引く区間（上端と下端）。時刻の文字の行には引かない。timedは時刻の行の上端
        var spans = vm.IsSolo ? panels.Select(p => (p.Y0, p.Y1)).ToList() : [(PadT, plotBottom)];
        var timed = spans.Select(s => s.Item2).ToList();
        if (bandArea > 0) spans.Add((bandTop, bandTop + bandArea - BandGap));

        DrawTimeAxis(ctx, T, t0, t1, X, spans, timed);
        foreach (var p in panels) DrawRules(ctx, vm, T, p, x0, x1);
        DrawBandFills(ctx, vm, T, X, x0, x1, bandTop);
        DrawEvents(ctx, vm, T, X, spans);
        foreach (var p in panels)
            foreach (var pair in p.List.GroupBy(s => s.Base, StringComparer.Ordinal))
            {
                var list = pair.ToList();
                var range = RangeOf(list);
                bool both = list.Any(s => s.Side == 1) && list.Any(s => s.Side == 2);
                foreach (var s in list)
                {
                    double shift = !both ? 0 : s.Side == 1 ? -PairShift : s.Side == 2 ? PairShift : 0;
                    DrawSeries(ctx, vm, T, s, X, v => p.Y(v, range) + shift);
                }
            }
        if (vm.IsOverlay) DrawOverlayNames(ctx, vm, T, panels[0], x0, x1);
        else foreach (var p in panels) DrawPanelNames(ctx, vm, T, p, x0);
        DrawBandNames(ctx, vm, T, X, x0, bandTop);
    }

    /// <summary>時間軸の縦線と時刻の文字。秒はラウンド内のフレーム数を60で割った値で実時間ではない。</summary>
    /// <param name="spans">縦線を引く区間（上端と下端）。</param>
    /// <param name="textTops">時刻の行の上端。単体モードではパネルごとに1つ。</param>
    private static void DrawTimeAxis(DrawingContext ctx, TrendPalette T, double t0, double t1, Func<double, double> X,
                                     List<(double, double)> spans, List<double> textTops)
    {
        double span = t1 - t0;
        double step = span > 120 ? 30 : span > 60 ? 10 : span > 20 ? 5 : 1;
        var pen = new Pen(T.Grid, 1);
        for (double t = Math.Ceiling(t0 / step) * step; t <= t1; t += step)
        {
            double px = Math.Round(X(t)) + 0.5;
            foreach (var (a, b) in spans) ctx.DrawLine(pen, new Point(px, a), new Point(px, b));
            var ft = Text(AxisTime(t), Font, T.Sub);
            foreach (var y in textTops) ctx.DrawText(ft, new Point(px - ft.Width * 0.5, y + 4));
        }
    }

    /// <summary>パネル1枚の枠と基準線。</summary>
    private static void DrawRules(DrawingContext ctx, TimelineViewModel vm, TrendPalette T, Panel p, double x0, double x1)
    {
        void H(IBrush b, double y)
        {
            double yy = Math.Round(y) + 0.5;
            ctx.DrawLine(new Pen(b, 1), new Point(x0, yy), new Point(x1, yy));
        }
        H(T.Line, p.Y1);
        if (vm.IsOverlay)
        {
            foreach (var (s, v, _, _) in OverlayMarks(vm)) H(T.StatusFaint(s.Bi), p.Y(v, (s.Lo, s.Hi)));
            return;
        }
        var range = RangeOf(p.List);
        H(T.Line, p.Y0);
        ctx.DrawLine(new Pen(T.Line, 1), new Point(x0 + 0.5, p.Y0), new Point(x0 + 0.5, p.Y1));
        var marks = p.List[0].Marks;
        foreach (var (v, t) in marks)
            if (v >= range.Lo && v <= range.Hi) H(t.Length > 0 ? T.Rule : T.Line, p.Y(v, range));
        if (vm.IsSolo && marks.Length == 0)
            foreach (var v in NiceTicks(range.Lo, range.Hi)) H(T.Grid, p.Y(v, range));
    }

    /// <summary>折れ線1本。値を読めなかったtick（null）では線を切る。</summary>
    private void DrawSeries(DrawingContext ctx, TimelineViewModel vm, TrendPalette T,
                            TrendSeries s, Func<double, double> X, Func<double, double> Y)
    {
        var brush = vm.ByStatus ? T.Status(s.Bi) : T.SideColor(s.Side);
        var dash = vm.ByStatus && s.Side == 2 ? new DashStyle(TrendPalette.SideDash, 0) : null;
        var pen = new Pen(brush, LineWidth, dash, PenLineCap.Round, PenLineJoin.Round);

        var geo = new StreamGeometry();
        int drawn = 0;
        using (var g = geo.Open())
        {
            bool open = false;
            for (int k = 0; k < s.X.Length; k++)
            {
                if (s.Y[k] is not double v) { if (open) g.EndFigure(false); open = false; continue; }
                var p = new Point(X(s.X[k]), Y(v));
                if (!open) { g.BeginFigure(p, false); open = true; }
                else g.LineTo(p);
                drawn++;
            }
            if (open) g.EndFigure(false);
        }
        ctx.DrawGeometry(null, pen, geo);
        LastDrawnPoints += drawn;
    }

    /// <summary>文字を縦に並べて書く。先に書いた文字と重なるものは書かない。</summary>
    private static void DrawColumn(DrawingContext ctx, IBrush brush, IEnumerable<(double Y, string Text)> labels,
                                   double x, bool rightAligned)
    {
        var placed = new List<double>();
        foreach (var (y, text) in labels)
        {
            if (placed.Any(q => Math.Abs(q - y) < Font + 1)) continue;
            placed.Add(y);
            var ft = Text(text, Font, brush);
            ctx.DrawText(ft, new Point(rightAligned ? x - ft.Width : x, Math.Round(y - ft.Height * 0.5)));
        }
    }

    /// <summary>パネル1枚の縦軸の文字と項目名。</summary>
    private static void DrawPanelNames(DrawingContext ctx, TimelineViewModel vm, TrendPalette T, Panel p, double x0)
    {
        var range = RangeOf(p.List);
        DrawColumn(ctx, T.Sub, AxisLabels(p.List, vm.IsSolo).Select(l => (p.Y(l.V, range), l.Text)), x0 - AxisGap, true);

        // 項目名は積むモードではパネルの中の上端に書く。単体モードではパネルの上に書く
        var name = Text(Heading(p.List[0]), Font + 1, T.Fg);
        double y = vm.IsSolo ? p.Y0 - SoloLabelGap - name.Height : p.Y0 + 3;
        double x = vm.IsSolo ? x0 : x0 + 5;
        if (!vm.IsSolo) ctx.FillRectangle(T.Back, new Rect(x - 3, y, name.Width + 6, name.Height));
        ctx.DrawText(name, new Point(x, y));
    }

    /// <summary>重ねるモードの基準線の名前。グラフの左右の外側に書く。</summary>
    private static void DrawOverlayNames(DrawingContext ctx, TimelineViewModel vm, TrendPalette T, Panel p, double x0, double x1)
    {
        var marks = OverlayMarks(vm).ToList();
        IEnumerable<(double, string)> Side(bool left)
            => marks.Where(m => m.Left == left).Select(m => (p.Y(m.V, (m.S.Lo, m.S.Hi)), m.Name));
        DrawColumn(ctx, T.Sub, Side(true), x0 - AxisGap, true);
        DrawColumn(ctx, T.Sub, Side(false), x1 + AxisGap, false);
    }

    /// <summary>パネルに書く項目名。1枚に1Pと2Pの線を両方描くので1P / 2Pは付けない。</summary>
    public static string Heading(TrendSeries s) => TrendTables.SeriesName(s.NameKey);

    /// <summary>イベントの縦線とグラフの上に置くマーカー。色でサイドを表し、形でイベントの種類を表す。</summary>
    private static void DrawEvents(DrawingContext ctx, TimelineViewModel vm, TrendPalette T,
                                   Func<double, double> X, List<(double, double)> spans)
    {
        foreach (var row in vm.Events)
        {
            if (!row.IsOn) continue;
            var c = T.SideColor(row.Side);
            var faint = new Pen(T.SideFaint(row.Side), 1);
            double lane = row.Side == 2 ? 1 + MarkerLane : 1;
            foreach (var t in row.Event.Times)
            {
                double px = Math.Round(X(t)) + 0.5;
                foreach (var (a, b) in spans) ctx.DrawLine(faint, new Point(px, a), new Point(px, b));
                ctx.DrawGeometry(c, null, Glyph(row.Glyph, px, lane, Marker));
            }
        }
    }

    /// <summary>マーカー1つの形。左の一覧の見本（<see cref="TrendGlyph"/>）にも使う。</summary>
    /// <remarks>
    /// hit（被弾）: 下向きの三角
    /// rev（リバーサル）: 上向きの三角
    /// card（カードアタック）: 四角
    /// boss（ボスアタック）: ひし形
    /// ex（Ex発動）とそれ以外: 丸
    /// </remarks>
    /// <param name="glyph">イベントの種類（<see cref="TH09.Analysis.TimelineEvent.Glyph"/>）。</param>
    /// <param name="px">中心の横の位置。</param>
    /// <param name="lane">上端の縦の位置。</param>
    /// <param name="m">大きさ。グラフでは<see cref="Marker"/>。</param>
    public static StreamGeometry Glyph(string glyph, double px, double lane, double m)
    {
        var geo = new StreamGeometry();
        using var g = geo.Open();
        switch (glyph)
        {
            case "hit":
                g.BeginFigure(new Point(px - m, lane), true);
                g.LineTo(new Point(px + m, lane));
                g.LineTo(new Point(px, lane + m * 1.5));
                break;
            case "rev":
                g.BeginFigure(new Point(px - m, lane + m * 1.5), true);
                g.LineTo(new Point(px + m, lane + m * 1.5));
                g.LineTo(new Point(px, lane));
                break;
            case "card":
                g.BeginFigure(new Point(px - m * 0.75, lane), true);
                g.LineTo(new Point(px + m * 0.75, lane));
                g.LineTo(new Point(px + m * 0.75, lane + m * 1.5));
                g.LineTo(new Point(px - m * 0.75, lane + m * 1.5));
                break;
            case "boss":
                g.BeginFigure(new Point(px, lane), true);
                g.LineTo(new Point(px + m, lane + m * 0.75));
                g.LineTo(new Point(px, lane + m * 1.5));
                g.LineTo(new Point(px - m, lane + m * 0.75));
                break;
            default:
                double r = m * 0.6, cy = lane + m * 0.75;
                g.BeginFigure(new Point(px - r, cy), true);
                g.ArcTo(new Point(px + r, cy), new Size(r, r), 0, false, SweepDirection.Clockwise);
                g.ArcTo(new Point(px - r, cy), new Size(r, r), 0, false, SweepDirection.Clockwise);
                break;
        }
        g.EndFigure(true);
        return geo;
    }

    /// <summary>表示する帯を上から順に返す。1Pのグループの下に2Pのグループが並ぶ。</summary>
    /// <returns>First = グループの先頭の帯か、Rows = グループの帯の本数。</returns>
    private static IEnumerable<(TrendBandRow Row, double Y, bool First, int Rows)> BandRows(TimelineViewModel vm, double top)
    {
        double y = top;
        foreach (var g in BandGroups(vm))
        {
            for (int k = 0; k < g.Count; k++)
            {
                yield return (g[k], y, k == 0, g.Count);
                y += BandHeight + BandGap;
            }
            y += BandGroupGap;
        }
    }

    /// <summary>帯の塗りと帯の下の線。</summary>
    private static void DrawBandFills(DrawingContext ctx, TimelineViewModel vm, TrendPalette T,
                                      Func<double, double> X, double x0, double x1, double top)
    {
        var baseLine = new Pen(T.Line, 1);
        foreach (var (row, y, _, _) in BandRows(vm, top))
        {
            foreach (var run in row.Band.Runs)
            {
                double a = X(run.Start), z = X(run.End);
                // CPU状態の帯は中に名前を書くので文字を読めるように薄く塗る。CPU状態の値が大きいほど濃い
                var fill = TrendPalette.BandFill(row.Side, row.NamesRuns ? 0.28 + 0.07 * run.Value : 0.45 + 0.18 * run.Value);
                double gap = row.NamesRuns && z - a > 3 ? 1 : 0;
                ctx.FillRectangle(fill, new Rect(a, y, Math.Max(1, z - a - gap), BandHeight));
            }
            double yy = Math.Round(y + BandHeight) + 0.5;
            ctx.DrawLine(baseLine, new Point(x0, yy), new Point(x1, yy));
        }
    }

    /// <summary>帯の見出しと名前。CPU状態の帯では区間の中にも状態の名前を書く。幅が足りない区間には書かない。</summary>
    private static void DrawBandNames(DrawingContext ctx, TimelineViewModel vm, TrendPalette T,
                                      Func<double, double> X, double x0, double top)
    {
        double titleX = 0;
        var on = vm.Bands.Where(b => b.IsOn).ToList();
        if (on.Count == 0) return;
        titleX = x0 - AxisGap - WidestOf(on.Select(b => b.ShortName)) - BandTitleGap
                 - WidestOf(on.Select(b => TrendTables.SideTitle(b.Side)));
        foreach (var (row, y, first, rows) in BandRows(vm, top))
        {
            double mid = y + BandHeight * 0.5;
            if (first)
            {
                ctx.FillRectangle(T.SideColor(row.Side),
                    new Rect(titleX - BandBarGap - BandBar, y, BandBar, rows * (BandHeight + BandGap) - BandGap));
                var side = Text(TrendTables.SideTitle(row.Side), Font, T.Sub);
                ctx.DrawText(side, new Point(titleX, mid - side.Height * 0.5));
            }
            var name = Text(row.ShortName, Font, T.Sub);
            ctx.DrawText(name, new Point(x0 - AxisGap - name.Width, mid - name.Height * 0.5));
            if (!row.NamesRuns) continue;
            foreach (var run in row.Band.Runs)
            {
                string word = row.Band.Legend.FirstOrDefault(l => l.Value == run.Value).Text ?? "";
                if (word.Length == 0) continue;
                var ft = Text(L.T(word), Font, T.Fg);
                double a = X(run.Start);
                if (ft.Width + 8 > X(run.End) - a) continue;
                ctx.DrawText(ft, new Point(a + 4, mid - ft.Height * 0.5));
            }
        }
    }

    /// <summary>縦軸の数の書式。1万以上の数は縮める。日本語の画面では万・億を付けて英語の画面ではk・Mを付ける。</summary>
    /// <remarks>端数は丸める。被弾窓の目盛りの<see cref="StripCanvas.StripNum"/>は1万で割り切れる数だけを縮めるので同じ値でも文字が違うことがある。</remarks>
    public static string Fmt(double v)
    {
        double a = Math.Abs(v);
        static string N(double x, string f) => x.ToString(f, CultureInfo.InvariantCulture);
        if (a >= 1e4)
            return L.Pick(ja: a >= 1e8 ? N(v / 1e8, "0.##") + "億" : N(v / 1e4, "0.#") + "万",
                          en: a >= 1e6 ? N(v / 1e6, "0.0") + "M" : N(v / 1e3, "0") + "k");
        return N(Math.Floor(v * 10 + 0.5) / 10, "0.#");
    }

    /// <summary>時間軸の時刻の文字（<c>m:ss</c>）。秒に丸める。</summary>
    /// <remarks>0.1秒まで書く<see cref="TrendTables.Mmss"/>は使わない。文字が長くなって目盛りを読みにくいため。</remarks>
    public static string AxisTime(double sec)
    {
        long t = (long)Math.Floor(sec + 0.5);
        long m = t / 60, r = t - m * 60;
        return m.ToString(CultureInfo.InvariantCulture) + ":"
               + r.ToString("00", CultureInfo.InvariantCulture);
    }

    private static FormattedText Text(string s, double size, IBrush brush) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);
}

/// <summary>左の一覧に出すマーカーの見本。</summary>
internal sealed class TrendGlyph : Control
{
    public static readonly StyledProperty<string> GlyphProperty =
        AvaloniaProperty.Register<TrendGlyph, string>(nameof(Glyph), "");

    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<TrendGlyph, IBrush?>(nameof(Fill));

    static TrendGlyph() => AffectsRender<TrendGlyph>(GlyphProperty, FillProperty);

    public string Glyph
    {
        get => GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
        => new(TimelineCanvas.Marker * 2 + 2, TimelineCanvas.Marker * 1.5 + 2);

    public override void Render(DrawingContext ctx)
    {
        if (Glyph.Length == 0 || Fill is null) return;
        const double m = TimelineCanvas.Marker;
        ctx.DrawGeometry(Fill, null, TimelineCanvas.Glyph(Glyph, Bounds.Width * 0.5, Bounds.Height * 0.5 - m * 0.75, m));
    }
}
