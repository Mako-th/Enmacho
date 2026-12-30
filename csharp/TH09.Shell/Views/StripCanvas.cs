using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using TH09.Analysis;
using TH09.Shell.Data;
using TH09.Shell.ViewModels;

namespace TH09.Shell.Views;

// 被弾窓の右の列。シークバーの下の目盛りの行と値の推移のグラフ（帯）を描く。
//
// 横位置は必ずStripXで計算する。別の式を使うと目盛りとグラフの位置がずれる。
// 目盛りの行に描く物: 凍結の区間、カードアタックと被弾の弾消しの点、ゲージ回復の予定、起点（被弾とクイック）の▼と縦線、ラウンドの決着と名前
// 目盛りの行は被弾窓の全tickを調べて組むので被弾窓ごとに1度だけ組んで使い回す（TickRowFor）。

/// <summary><see cref="StripCanvas"/>が描く物。</summary>
internal enum StripCanvasRole
{
    /// <summary>シークバーの下の目盛りの行。</summary>
    Ticks,
    /// <summary>値の推移のグラフ（帯）を縦に並べたもの。</summary>
    Strips,
}

/// <summary>シークバーの下の目盛りの行か、値の推移のグラフを描くコントロール。</summary>
internal sealed class StripCanvas : Control
{
    // グラフ1本の高さ。低くするとゲージの200 / 300 / 400の目盛りの数字が重なる
    public const double StripHeight = 78;
    public const double LabelHeight = 13;
    // 目盛りの数字の最小の間隔。これより近いと重なって読めないので線だけを描いて数字を省く
    public const double MinGap = 9;
    // シークバーのつまみの半径。つまみの中心は両端からこの幅だけ内側までしか動かないので描く範囲も合わせる
    public const double Thumb = 8;

    // グラフの区切り線の太さ。値の線や目盛りの線と見分けられるように太くする
    public const double SepWidth = 1.5;

    // ===== 目盛りの行の寸法（画素）=====

    // 軸の線のy。凍結の区間・点・▼はこの線に重ねて描く
    public const double AxisY = 6.5;
    // 凍結の区間の上端と高さ
    public const double BandY = 3, BandH = 7;
    // 名前の行の上端・1行の高さ・行の間隔。
    // RowGapはRowH + 2より広くする。名前は高さRowH + 2の背景を敷いて描くので狭いと前の行の文字の下端を塗りつぶす。
    public const double RowTop = 12, RowH = 9, RowGap = 12;
    public const double RowFontSize = 9;
    // 名前の行数の上限。0なら上限がなく名前を省かない
    public const int RowMax = 0;
    // 点や▼の名前を右へずらす幅
    public const double LabelDx = 6;
    public const double CardDotR = 3.5;
    // 起点の縦線の濃さ
    public const double EventLineAlpha = 85.0 / 255.0;
    // ラウンドの決着の縦線の濃さ
    public const double DecidedAlpha = 0.55;
    // ▼の幅の半分と上端・下端のy
    public const double MarkHalfW = 4, MarkTop = 1, MarkBottom = 10;
    // 被弾窓を開いていないときの行の高さ
    public const double TicksEmptyHeight = 14;

    // ゲージ回復の予定の横線。軸の上の点と重ならないように軸の少し上に引く
    public const double RecoveryLineY = AxisY - 4.5;
    public const double RecoveryLineWidth = 2;
    public const double RecoveryLineAlpha = 0.75;
    // 予定の終わりに立てる縦線の上端と下端。回復が被弾窓の外になるときは「ここで回復した」と見えるので立てない
    public const double RecoveryMarkTop = AxisY - 7.5, RecoveryMarkBottom = AxisY - 1.5;
    // 回復が消えた予定の破線の刻み
    public static readonly double[] RecoveryDash = [3, 3];

    // 近い起点を1つにまとめる間隔（tick）は、被弾窓の長さをMergeDivで割った値にする。MergeMinより短くなるときはMergeMinにする
    public const int MergeMin = 3, MergeDiv = 60;

    // 名前の濃さの段。左ほど濃い: 被弾、カードアタック、時止め、その他（ボスアタック・リバーサル・50万点のC3）。
    // 先頭の段は▼と同じ側の色にする。色が違うと▼とその名前が別の物に見える。
    public static readonly string[] TickLabelTiers = ["hit", "card", "time_stop", "bonus"];

    // 段が1つ下がるごとに減らす彩度の割合。色相は変えないのでどの段でも側が分かる
    public const double TickLabelChromaStep = 0.26;

    // 名前の出どころ → 濃さの段。
    // 鍵はCardEvents.SourceKeyの値とFreezeSpansの種別（time_stop）。hitだけは目盛りのための鍵。spellは50万点のC3。
    public static readonly Dictionary<string, string> TickLabelTierBySrc =
        new(StringComparer.Ordinal)
        {
            ["hit"] = "hit",
            ["gauge"] = "card",
            ["quick"] = "card",
            ["spell"] = "bonus",
            ["time_stop"] = "time_stop",
            ["boss"] = "bonus",
            ["reversal"] = "bonus",
        };

    // 名前を区間の中央ではなく始まりの位置に出す凍結の種別
    public static readonly string[] FreezePointKinds =
        [FreezeSpans.KindRoundStart, FreezeSpans.KindRoundOver, FreezeSpans.KindRoundEnd];

    // ▼に添える名前
    public const string HitMarkJa = "被弾";

    // 凍結の区間の色。盤面の薄塗り（BoardPalette.FreezeTint）と同じ青系で、それより濃くする
    public static readonly (byte R, byte G, byte B, double A) FreezeBandDark = (110, 165, 215, 0.45);
    public static readonly (byte R, byte G, byte B, double A) FreezeBandLight = (60, 110, 170, 0.35);

    public static readonly StyledProperty<HitWindowViewModel?> ModelProperty =
        AvaloniaProperty.Register<StripCanvas, HitWindowViewModel?>(nameof(Model));

    public static readonly StyledProperty<int> TickProperty =
        AvaloniaProperty.Register<StripCanvas, int>(nameof(Tick));

    public static readonly StyledProperty<string> ThemeNameProperty =
        AvaloniaProperty.Register<StripCanvas, string>(nameof(ThemeName), "dark");

    public static readonly StyledProperty<StripCanvasRole> RoleProperty =
        AvaloniaProperty.Register<StripCanvas, StripCanvasRole>(nameof(Role), StripCanvasRole.Strips);

    /// <summary>被弾窓を読み込むたびに増える番号（<see cref="BoardCanvas.Revision"/>と同じ）。目盛りの行の高さも被弾窓ごとに変わるので測り直しにも使う。</summary>
    public static readonly StyledProperty<int> RevisionProperty =
        AvaloniaProperty.Register<StripCanvas, int>(nameof(Revision));

    static StripCanvas()
    {
        AffectsRender<StripCanvas>(ModelProperty, TickProperty, ThemeNameProperty, RoleProperty,
                                   RevisionProperty);
        // Tickは入れない。再生中は毎tick変わるのでそのたびにレイアウトからやり直すことになる
        AffectsMeasure<StripCanvas>(ModelProperty, ThemeNameProperty, RoleProperty, RevisionProperty);
    }

    public StripCanvas()
    {
        // コントロールの外へ描かない。凍結の区間は被弾窓の前から始まることがあり（Indexが負）、隣のコントロールに重なるため
        ClipToBounds = true;
    }

    public HitWindowViewModel? Model
    {
        get => GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    public int Tick
    {
        get => GetValue(TickProperty);
        set => SetValue(TickProperty, value);
    }

    public string ThemeName
    {
        get => GetValue(ThemeNameProperty);
        set => SetValue(ThemeNameProperty, value);
    }

    public StripCanvasRole Role
    {
        get => GetValue(RoleProperty);
        set => SetValue(RoleProperty, value);
    }

    public int Revision
    {
        get => GetValue(RevisionProperty);
        set => SetValue(RevisionProperty, value);
    }

    /// <remarks>目盛りの行の高さは名前の行数で変わるので先に行を組んでから求める。</remarks>
    protected override Size MeasureOverride(Size availableSize)
    {
        var vm = Model;
        double w = double.IsInfinity(availableSize.Width) ? 520 : availableSize.Width;
        double h;
        if (Role == StripCanvasRole.Ticks)
        {
            h = vm?.Window is null ? TicksEmptyHeight
                                   : TickRowFor(vm, BoardPalette.Of(ThemeName), w).Height;
            _measuredHeight = h;
        }
        else
        {
            h = StripHeight * (vm?.Strips.Count ?? 0) + 4;
        }
        return new Size(w, h);
    }

    // 直前にMeasureOverrideで返した目盛りの行の高さ
    private double _measuredHeight = TicksEmptyHeight;

    // 測り直しを予約してあるか
    private bool _remeasureAsked;

    /// <summary>被弾窓の中の位置<paramref name="n"/>（tick）を横位置（画素）にする。</summary>
    public static double StripX(int n, int total, double width) =>
        Thumb + (total <= 1 ? 0 : (double)n / (total - 1)) * Math.Max(1, width - 2 * Thumb);

    /// <summary>目盛りの数字の文字列。</summary>
    /// <remarks>1万の倍数は短くする（500,000は「50万」）。スペルポイントは6桁ありそのままではグラフに入らない。</remarks>
    public static string StripNum(double v)
    {
        if (Math.Abs(v) >= 10000)
        {
            return v % 10000 == 0
                ? L.Pick(ja: (v / 10000).ToString("0.##", CultureInfo.InvariantCulture) + "万",
                         en: (v / 1000).ToString("0.##", CultureInfo.InvariantCulture) + "K")
                : v.ToString("#,0.##", CultureInfo.InvariantCulture);
        }
        return v % 1 == 0 ? v.ToString("0", CultureInfo.InvariantCulture)
                          : v.ToString("0.0", CultureInfo.InvariantCulture);
    }

    public override void Render(DrawingContext ctx)
    {
        var vm = Model;
        if (vm?.Window is null) return;
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        var T = BoardPalette.Of(ThemeName);
        if (Role == StripCanvasRole.Ticks) RenderTicks(ctx, vm, T, w, h);
        else RenderStrips(ctx, vm, T, w);
    }

    /// <summary>シークバーの下の目盛りの行を描く。</summary>
    /// <remarks>
    /// 名前は最後に描く。下に地の色を敷くので再生位置の縦線が文字に重ならない。
    /// 何をどこに置くかは<see cref="BuildTickRow"/>と<see cref="PlaceRows"/>が決める。
    /// </remarks>
    private void RenderTicks(DrawingContext ctx, HitWindowViewModel vm, BoardPalette T, double w, double h)
    {
        var row = TickRowFor(vm, T, w);
        // 被弾窓が入れ替わってもModelは同じオブジェクトなのでAffectsMeasureでは測り直されないことがある。高さが違っていたら測り直す。
        // 描画中にInvalidateMeasureを呼ぶとInvalidOperationExceptionになる。描き終わった後に呼ぶ。
        if (Math.Abs(row.Height - _measuredHeight) > 0.5 && !_remeasureAsked)
        {
            _remeasureAsked = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                _remeasureAsked = false;
                InvalidateMeasure();
            }, Avalonia.Threading.DispatcherPriority.Loaded);
        }

        int n = row.N;
        double X(int m) => StripX(m, n, w);
        double sep = row.Height - 0.5;

        // 凍結の区間。入れ子になった所は重なって濃くなる
        var band = FreezeBandBrush(T.Light);
        foreach (var b in row.Bands) ctx.FillRectangle(band, new Rect(b.X, BandY, b.W, BandH));

        // 軸
        ctx.DrawLine(new Pen(T.Frame, 1), new Point(X(0), AxisY), new Point(X(n - 1), AxisY));

        // カードアタックと被弾の点。塗りつぶし = 盤面に弾消しリングを描く / 中抜き = 描かない
        foreach (var d in row.Dots)
        {
            var c = new Point(d.X, AxisY);
            if (d.Fill) ctx.DrawEllipse(d.Brush, null, c, CardDotR, CardDotR);
            else ctx.DrawEllipse(null, new Pen(d.Brush, 1.4), c, CardDotR, CardDotR);
        }

        // ゲージ回復の予定。終わりが被弾窓の外になることが多いので点ではなく線で描く
        foreach (var r in row.Recoveries)
        {
            var pen = new Pen(T.Fade(r.Brush, RecoveryLineAlpha), RecoveryLineWidth,
                              r.Dashed ? new DashStyle(RecoveryDash, 0) : null);
            ctx.DrawLine(pen, new Point(r.X0, RecoveryLineY), new Point(r.X1, RecoveryLineY));
            if (r.MarkEnd)
                ctx.DrawLine(new Pen(r.Brush, 1),
                             new Point(r.X1, RecoveryMarkTop), new Point(r.X1, RecoveryMarkBottom));
        }

        // ラウンドの決着。被弾窓がここで終わる理由を示す。印がないと記録が途切れたように見える
        if (row.Decided is double dx)
            ctx.DrawLine(new Pen(T.Fade(T.Frame, DecidedAlpha), 1),
                         new Point(dx, 0), new Point(dx, RowTop));

        // 目盛りの行とグラフの境目
        ctx.DrawLine(new Pen(T.Dead, 1), new Point(X(0), sep), new Point(X(n - 1), sep));

        // 起点ごとの薄い縦線
        foreach (var e in row.EventLines)
            ctx.DrawLine(new Pen(e.Brush, 1), new Point(e.X, 0), new Point(e.X, RowTop));

        // まとめた起点の▼と縦線
        foreach (var m in row.Marks)
        {
            ctx.DrawLine(new Pen(m.Brush, 1),
                         new Point(Math.Round(m.X) + 0.5, 0), new Point(Math.Round(m.X) + 0.5, RowTop));
            var g = new StreamGeometry();
            using (var gc = g.Open())
            {
                gc.BeginFigure(new Point(m.X - MarkHalfW, MarkTop), true);
                gc.LineTo(new Point(m.X + MarkHalfW, MarkTop));
                gc.LineTo(new Point(m.X, MarkBottom));
                gc.EndFigure(true);
            }
            ctx.DrawGeometry(m.Brush, null, g);
        }

        // 再生位置
        double cx = Math.Round(X(vm.TickIndex)) + 0.5;
        ctx.DrawLine(new Pen(T.Frame, 1), new Point(cx, 0), new Point(cx, row.Height));

        foreach (var L in row.Labels)
        {
            double ly = RowY(L.Row);
            ctx.FillRectangle(T.Bg, new Rect(L.X - 1, ly - 1, L.Text.Width + 2, RowH + 2));
            ctx.DrawText(L.Text, new Point(L.X, ly));
        }
    }

    /// <summary>名前の行<paramref name="r"/>（0始まり）の上端のy。</summary>
    public static double RowY(int r) => RowTop + r * RowGap;

    private void RenderStrips(DrawingContext ctx, HitWindowViewModel vm, BoardPalette T, double w)
    {
        int n = vm.TickCount;
        var axis = new Pen(T.Frame, 1);
        var rule = new Pen(T.Dead, 1);
        var linePen = new Pen(T.Side(vm.Side), 1.3);
        var cursor = new Pen(T.Frame, 1);

        // グラフの区切り線。値の線や目盛りの線を隠さないように先に描く
        var sep = new Pen(T.Frame, SepWidth);
        for (int k = 0; k <= vm.Strips.Count; k++)
        {
            double sy = Math.Round(k * StripHeight) + 0.5;
            ctx.DrawLine(sep, new Point(0, sy), new Point(w, sy));
        }

        for (int k = 0; k < vm.Strips.Count; k++)
        {
            var s = vm.Strips[k];
            double y0 = k * StripHeight + 6 + LabelHeight;
            double y1 = y0 + StripHeight - 14 - LabelHeight;
            double X(int m) => StripX(m, n, w);
            double Y(double v) => y1 - (v - s.Lo) / Math.Max(1e-9, s.Hi - s.Lo) * (y1 - y0);

            ctx.DrawLine(axis, new Point(X(0), y1 + 0.5), new Point(X(n - 1), y1 + 0.5));

            // 線は全部引き、数字だけを間引く
            var ms = s.Marks.Where(m => m >= s.Lo && m <= s.Hi).OrderByDescending(m => m).ToArray();
            foreach (var m in ms)
            {
                double my = Math.Round(Y(m)) + 0.5;
                ctx.DrawLine(rule, new Point(X(0), my), new Point(X(n - 1), my));
            }
            // 数字は両端を先に置き間は入る所だけに置く。上から順に置くと下端の数字が省かれ、グラフが0から始まっているように見える
            var prio = ms.Length > 1
                ? new[] { ms[0], ms[^1] }.Concat(ms).ToArray()
                : ms;
            var taken = new List<double>();
            foreach (var m in prio)
            {
                double ty = Math.Round(Y(m)) + 1.5;
                if (taken.Any(t => Math.Abs(t - ty) < MinGap)) continue;
                taken.Add(ty);
                // 左端にはグラフの名前があるので右端に置く。
                // 目盛りの線の高さに中央を合わせると値が上限のまま続くときに値の線が数字に重なるので線のすぐ下に置く。
                var ft = Text(StripNum(m), 9, T.Sub);
                ctx.DrawText(ft, new Point(X(n - 1) - 2 - ft.Width, ty));
            }

            // 値を読めなかったtickで線を切る
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                bool pen = false;
                for (int m = 0; m < s.Values.Length && m < n; m++)
                {
                    var v = s.Values[m];
                    if (v is null) { if (pen) g.EndFigure(false); pen = false; continue; }
                    var p = new Point(X(m), Y(v.Value));
                    if (!pen) { g.BeginFigure(p, false); pen = true; }
                    else g.LineTo(p);
                }
                if (pen) g.EndFigure(false);
            }
            ctx.DrawGeometry(null, linePen, geo);

            ctx.DrawText(Text(L.T(s.Label), 10, T.Sub), new Point(StripX(0, n, w), y0 - 13));

            // 記録がない列は線ではなく文で示す。0の線を引くと「1個も出なかった」に見える
            if (s.Note is not null)
            {
                ctx.DrawText(Text(s.Note, 9, T.Sub), new Point(StripX(0, n, w), (y0 + y1) / 2 - 6));
            }

            double cx = Math.Round(X(vm.TickIndex)) + 0.5;
            ctx.DrawLine(cursor, new Point(cx, y0), new Point(cx, y1));
        }
    }

    private static FormattedText Text(string s, double size, IBrush brush) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);

    // ===== 目盛りの行を組む =====

    /// <summary>置く場所が決まった名前。</summary>
    /// <param name="Raw">表示する文字列。<see cref="FormattedText"/>からは読み出せないので別に持つ。</param>
    /// <param name="Row">行の番号。0が軸にいちばん近い。</param>
    internal readonly record struct TickLabel(FormattedText Text, string Raw, double X, int Row);

    /// <summary>置く場所を決める前の名前。</summary>
    /// <param name="X2">名前を中央に置く区間の右端。<c>null</c>なら<c>X</c>から左揃えで置く。</param>
    /// <param name="Prio">優先度。同じ位置から始まる名前の並び順と行数の上限を超えたときに残す順に使う。</param>
    internal readonly record struct RawLabel(double X, double? X2, string Text, IBrush Brush, double Prio);

    /// <summary>目盛りの行に描く物。再生位置が変わっても変わらない。</summary>
    internal sealed class TickRow
    {
        public TH09.Analysis.Window Window = default!;
        public int Side, N;
        public double Width, Height;
        public string Theme = "";
        public List<(double X, double W)> Bands = [];
        public List<(double X, bool Fill, IBrush Brush)> Dots = [];
        public List<(double X, IBrush Brush)> EventLines = [];
        public List<(double X, IBrush Brush)> Marks = [];
        // ゲージ回復の予定。Dashed = カードアタックを撃って消えた / MarkEnd = 終わりに縦線を立てる
        public List<(double X0, double X1, bool Dashed, bool MarkEnd, IBrush Brush)> Recoveries = [];
        public List<TickLabel> Labels = [];
        public double? Decided;
    }

    // 直前に組んだ目盛りの行
    private TickRow? _row;

    /// <summary>目盛りの行を返す。被弾窓・側・幅・テーマのどれかが変わったときだけ組み直す。</summary>
    /// <remarks>テーマが変わったときも組み直すのは<see cref="FormattedText"/>が文字の色を持っているため。</remarks>
    private TickRow TickRowFor(HitWindowViewModel vm, BoardPalette T, double w)
    {
        var win = vm.Window!;
        if (_row is not null && ReferenceEquals(_row.Window, win) && _row.Side == vm.Side
            && _row.N == vm.TickCount && Math.Abs(_row.Width - w) < 0.01
            && string.Equals(_row.Theme, ThemeName, StringComparison.Ordinal))
            return _row;
        _row = BuildTickRow(vm, T, w);
        return _row;
    }

    /// <summary>目盛りの行を組む。</summary>
    /// <remarks>
    /// 凍結の区間は<see cref="FreezeSpans"/>、カードアタックは<see cref="CardEvents"/>、被弾の弾消しとゲージ回復は<see cref="GaugeRecovery"/>、決着は<see cref="WindowCut.RoundDecided"/>の結果を使う。
    /// </remarks>
    private TickRow BuildTickRow(HitWindowViewModel vm, BoardPalette T, double w)
    {
        var win = vm.Window!;
        int n = vm.TickCount;
        var row = new TickRow
        {
            Window = win, Side = vm.Side, N = n, Width = w, Theme = ThemeName,
        };
        double X(int m) => StripX(m, n, w);
        var labs = new List<RawLabel>();

        // ---- 凍結の帯 ----
        var freeze = FreezeSpans.Of(win);
        foreach (var sp in freeze.Spans)
        {
            int k0 = sp.Index, k1 = Math.Min(n, sp.Index + sp.Frames) - 1;
            if (k1 < k0) continue;
            row.Bands.Add((X(k0), Math.Max(2, X(k1) - X(k0))));
            // 点の名前が同じ発動を示しているときは区間の名前を出さない
            if (sp.PointNamed) continue;
            // 色は名前が示している側で決める。自機が動けない側（Side）やカットインを受けた側（CutSide）とは違うことがある
            var c = TickLabelBrush(T, sp.LabelSide, sp.LabelSrc);
            // sp.Labelは日本語なので画面の言語で組み直す
            var spanText = AnalysisLabelText.SpanLabel(win, sp);
            if (Array.IndexOf(FreezePointKinds, sp.Kind) >= 0)
            {
                labs.Add(new RawLabel(X(k0) + LabelDx, null, spanText, c, 0.9));
                continue;
            }
            labs.Add(new RawLabel(X(k0), X(k1), spanText, c, sp.Depth > 0 ? 0.5 : 0));
        }

        // ---- カードアタックの点 ----
        var cards = CardEvents.For(win);
        foreach (var e in cards.Cards())
        {
            // 被弾窓より前の発動は描かない。左端に描くとそこで発動したように見える
            if (e.Index < 0) continue;
            var c = TickLabelBrush(T, e.Side, CardEvents.SourceKey(e.Source));
            // 盤面にリングを描かないのはスペルポイントによる発動（50万点のC3）とレベルが決まらない発動
            row.Dots.Add((X(e.Index), e.Source != CardSource.Spell && e.Level is not null, c));
            // その発動が被弾のゲージ回復を消していたら名前にそのことを足す
            string[]? extra = GaugeRecovery.CancelsRecovery(win, e)
                ? [GaugeRecovery.CardNoteRecoveryLostJa] : null;
            labs.Add(new RawLabel(X(e.Index) + LabelDx, null,
                                  CardEvents.SideLabel(e.Side, AnalysisLabelText.CardFullName(cards, e, extra))!, c, 0.6));
        }

        // ---- 被弾の弾消しリングの点 ----
        // 被弾では盤面に必ずリングを描くので塗りつぶす。
        foreach (var e in GaugeRecovery.HitPoints(win))
        {
            row.Dots.Add((X(e.Index), true, T.Side(e.Side)));
            labs.Add(new RawLabel(X(e.Index) + LabelDx, null,
                                  AnalysisLabelText.RingPointLabel(win, e),
                                  TickLabelBrush(T, e.Side, "hit"), 0.7));
        }

        // ---- ゲージ回復の予定 ----
        // 「消えた」の破線にするのは回復までにカードアタックを撃った回（Fired）だけ。撃っていないのに回復しない回もあり、理由は未確認。
        foreach (var e in GaugeRecovery.Events(win))
        {
            int a0 = Math.Max(0, e.Index), b0 = Math.Min(n - 1, e.Due);
            if (b0 < a0) continue;
            row.Recoveries.Add((X(a0), X(b0), e.Fired, !e.Outside, T.Side(e.Side)));
            // 弾消しの点の名前にまとめた回はnullになる
            if (AnalysisLabelText.RecoveryPointLabel(win, e) is string rt)
                labs.Add(new RawLabel(X(a0) + LabelDx, null, rt, TickLabelBrush(T, e.Side, "hit"), 0.55));
        }

        // ---- ラウンドの決着 ----
        if (WindowCut.RoundDecided(win) is int di)
        {
            row.Decided = Math.Round(X(di)) + 0.5;
            // 「ラウンド終了」の凍結があれば同じ名前がほぼ同じ位置に出るので縦線だけにする
            if (!freeze.Spans.Any(s => string.Equals(s.Kind, FreezeSpans.KindRoundOver,
                                                     StringComparison.Ordinal)))
                labs.Add(new RawLabel(row.Decided.Value + LabelDx, null,
                                      AnalysisLabelText.KindLabel(FreezeSpans.KindRoundOver), T.Frame, 0.9));
        }

        // ---- 被弾の縦線と ▼ ----
        foreach (var e in vm.Events)
            row.EventLines.Add((Math.Round(X(e.Index)) + 0.5,
                                T.Fade(T.Side(e.Side), EventLineAlpha)));
        foreach (var g in HitGroups(vm))
        {
            row.Marks.Add((X(g.Index), T.Side(g.Side)));
            // 被弾でない起点（クイック）には名前を出さない。同じtickのカードアタックの点に名前が出る
            if (!g.IsHit) continue;
            labs.Add(new RawLabel(X(g.Index) + LabelDx, null,
                                  CardEvents.SideLabel(g.Side, L.T(HitMarkJa))!,
                                  TickLabelBrush(T, g.Side, "hit"), 1.0));
        }

        row.Labels = PlaceRows(labs, RowMax, w);
        int rows = 1;
        foreach (var L in row.Labels) rows = Math.Max(rows, L.Row + 1);
        row.Height = RowY(rows - 1) + RowH + 3;
        return row;
    }

    /// <summary>同じ側の近い起点を1つにまとめる。</summary>
    /// <remarks>
    /// 1回の被弾に<c>hit_kind</c>と<c>life_raw</c>の2つの起点があるのでまとめないと▼と名前が重なる。
    /// <c>IsHit</c>はまとめた中に被弾の起点が1つでもあるかどうか。
    /// </remarks>
    private static List<(int Index, int Side, bool IsHit)> HitGroups(HitWindowViewModel vm)
    {
        int merge = Math.Max(MergeMin, (int)Math.Round(vm.TickCount / (double)MergeDiv,
                                                       MidpointRounding.AwayFromZero));
        var outv = new List<(int Index, int Side, bool IsHit)>();
        foreach (var e in vm.Events.OrderBy(x => x.Index))
        {
            bool hit = !TH09.Analysis.Window.NonHitTriggers.Contains(e.Trigger, StringComparer.Ordinal);
            // 間に相手側の起点が挟まることがあるので、同じ側で最後のものと比べる
            int last = outv.FindLastIndex(x => x.Side == e.Side);
            if (last >= 0 && e.Index - outv[last].Index <= merge)
            {
                outv[last] = (outv[last].Index, e.Side, outv[last].IsHit || hit);
                continue;
            }
            outv.Add((e.Index, e.Side, hit));
        }
        return outv;
    }

    /// <summary>名前を置く行と横位置を決める。</summary>
    /// <remarks>
    /// 1. 右端からはみ出す名前を左へずらす
    /// 2. 左の名前から順に行を決める。先に置いた名前と重なるときは重なった名前のどれよりも下の行に置く
    /// 左から順に並べるときはずらす前の位置で比べる。ずらした後の位置で比べると右端に集まった名前で「先に起きたものが上」が崩れる。
    /// </remarks>
    /// <param name="rowMax">行数の上限。0なら上限がない。</param>
    internal static List<TickLabel> PlaceRows(List<RawLabel> labs, int rowMax, double width)
    {
        var cand = new List<(RawLabel L, FormattedText T, double X0, double X1, double Ord)>(labs.Count);
        foreach (var L in labs)
        {
            var ft = Text(L.Text, RowFontSize, L.Brush);
            double bw = ft.Width;
            // X2がある名前は区間の中央に置く
            double bas = L.X2 is double x2 ? Math.Max(0, (L.X + x2 - bw) / 2) : L.X;
            double x0 = width > 0 ? Math.Max(0, Math.Min(bas, width - bw - 2)) : bas;
            cand.Add((L, ft, x0, x0 + bw + 4, L.X));
        }
        // 並べ替えにList.Sortを使わない。安定でないので同じ位置で優先度も同じ名前の順番が入れ替わることがある
        static List<(RawLabel L, FormattedText T, double X0, double X1, double Ord)> ByX(
            IEnumerable<(RawLabel L, FormattedText T, double X0, double X1, double Ord)> xs) =>
            xs.OrderBy(c => c.Ord).ThenByDescending(c => c.L.Prio).ToList();

        static (int[] Rows, int Top) Level(
            List<(RawLabel L, FormattedText T, double X0, double X1, double Ord)> items)
        {
            var rows = new int[items.Count];
            int top = 0;
            for (int a = 0; a < items.Count; a++)
            {
                int r = 0;
                for (int b = 0; b < a; b++)
                    if (items[b].X1 > items[a].X0 && rows[b] + 1 > r) r = rows[b] + 1;
                rows[a] = r;
                if (r + 1 > top) top = r + 1;
            }
            return (rows, top);
        }

        var keep = ByX(cand);
        if (rowMax > 0)
        {
            // 優先度の高い名前から入れて行数が上限を超える名前を省く。RowMaxが0の間は通らない
            keep = [];
            foreach (var c in cand.OrderByDescending(x => x.L.Prio).ThenBy(x => x.X0))
            {
                var t = ByX(keep.Append(c));
                if (Level(t).Top <= rowMax) keep = t;
            }
        }
        var lv = Level(keep);
        var outv = new List<TickLabel>(keep.Count);
        for (int k = 0; k < keep.Count; k++)
            outv.Add(new TickLabel(keep[k].T, keep[k].L.Text, keep[k].X0, lv.Rows[k]));
        return outv;
    }

    // ===== 目盛りの色 =====

    private static readonly Dictionary<(bool Light, int Side, string Tier), IBrush> TierBrushes = new();
    private static readonly Dictionary<bool, IBrush> BandBrushes = new();

    /// <summary>凍結の区間を塗るブラシ。</summary>
    internal static IBrush FreezeBandBrush(bool light)
    {
        lock (BandBrushes)
        {
            if (BandBrushes.TryGetValue(light, out var got)) return got;
            var (r, g, b, a) = light ? FreezeBandLight : FreezeBandDark;
            var made = new SolidColorBrush(
                Color.FromArgb((byte)Math.Round(a * 255), r, g, b)).ToImmutable();
            BandBrushes[light] = made;
            return made;
        }
    }

    /// <summary>目盛りの名前と点の色。側の色を基準に、段が下がるほど彩度を下げる。</summary>
    /// <remarks>
    /// 側を示さない名前（ラウンドの開始や決着など）は枠の色にする。
    /// 表にない出どころも枠の色にする。先頭の段の色にすると被弾と同じに見えて表への足し忘れに気づけない。
    /// </remarks>
    internal static IBrush TickLabelBrush(BoardPalette T, int? side, string? src)
    {
        if (side is null || src is null) return T.Frame;
        if (!TickLabelTierBySrc.TryGetValue(src, out var tier)) return T.Frame;
        int rank = Array.IndexOf(TickLabelTiers, tier);
        if (rank < 0) return T.Frame;
        // 先頭の段は側の色をそのまま返す。OKLChに変換して戻すと丸めで▼と違う色になることがある
        if (rank == 0) return T.Side(side.Value);
        var key = (T.Light, side.Value, tier);
        lock (TierBrushes)
        {
            if (TierBrushes.TryGetValue(key, out var got)) return got;
            var c = ((ISolidColorBrush)T.Side(side.Value)).Color;
            // Color.ToString()は使わない。#aarrggbbの8桁を返すのでOklchOfがnullになりどの段も側の色のままになる
            var hex = string.Format(CultureInfo.InvariantCulture, "#{0:x2}{1:x2}{2:x2}",
                                    c.R, c.G, c.B);
            var lch = BoardPalette.OklchOf(hex);
            var made = new SolidColorBrush(Color.Parse(
                lch is null ? hex
                            : BoardPalette.OklchHex(lch.Value.L,
                                                    lch.Value.C * (1.0 - TickLabelChromaStep * rank),
                                                    lch.Value.H))).ToImmutable();
            TierBrushes[key] = made;
            return made;
        }
    }
}
