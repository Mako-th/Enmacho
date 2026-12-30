using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using TH09.Analysis;
using TH09.Shell.ViewModels;

namespace TH09.Shell.Views;

// 盤面の描き方の決まり:
// 1. 形は物の種類、線種は当たるか・確定かの区別、太さと大きさは判定の実寸を表す。強調には色と濃さを使う。太さや大きさを変えると判定を誤って伝えるため
// 2. 弾は軸に平行な矩形で描く。ゲームは弾の登録（0x0040F8E0）で半径と角度の両方に0を書くので弾の判定は必ずこの形になる。楕円で描くと四隅での被弾が「当たっていない」ように見える
// 3. 大きい物ほど先に描いて下に置く: 吸霊範囲（最大640ドット）→ 弾消しリング（最大444.5ドット）→ 爆風（最大94.5ドット）→ Ex → 自機の下敷き → 自機ショット → 弾 → 敵 → レーザー → アイテム → 軌跡 → 自機
// 4. 記録がない物は「0個」と区別できないので描かない
// 判定と分類はTH09.Analysisの結果を使い、ここでは計算しない。
// 描く物を増やしたり変えたりしたら凡例（HitWindowViewModel.Legend.cs）も合わせる。

/// <summary>被弾窓の盤面1枚を描くコントロール。</summary>
/// <remarks>
/// tickが変わるたびに全体を描き直す。<c>Render()</c>と<see cref="HitWindowViewModel.CurrentBoard"/>の合計の95パーセンタイルを16.7ms未満に保つ（<see cref="HitWindowBench"/>で測る）。
/// </remarks>
internal sealed class BoardCanvas : Control
{
    public static readonly StyledProperty<HitWindowViewModel?> ModelProperty =
        AvaloniaProperty.Register<BoardCanvas, HitWindowViewModel?>(nameof(Model));

    /// <summary>いま表示している位置（被弾窓の先頭からのtick）。</summary>
    public static readonly StyledProperty<int> TickProperty =
        AvaloniaProperty.Register<BoardCanvas, int>(nameof(Tick));

    /// <summary>テーマ（<c>dark</c> / <c>light</c>）。</summary>
    public static readonly StyledProperty<string> ThemeNameProperty =
        AvaloniaProperty.Register<BoardCanvas, string>(nameof(ThemeName), "dark");

    /// <summary>弾の色の決め方（<c>kind</c> = 種類、<c>origin</c> = 由来）。</summary>
    /// <remarks>描くときは<c>Model</c>の値を読む。このプロパティは設定を切り替えたときに描き直すためにある。</remarks>
    public static readonly StyledProperty<string> ColorByProperty =
        AvaloniaProperty.Register<BoardCanvas, string>(nameof(ColorBy), "origin");

    /// <summary>Exの軌跡の表示（<c>hit</c> = 当たったExだけ、<c>all</c> = すべて、<c>off</c> = なし）。</summary>
    public static readonly StyledProperty<string> ExTrailProperty =
        AvaloniaProperty.Register<BoardCanvas, string>(nameof(ExTrail), "hit");

    /// <summary>被弾窓を読み込むたびに増える番号（<see cref="HitWindowViewModel.Revision"/>）。</summary>
    /// <remarks>
    /// 被弾窓を切り替えても<c>Model</c>は同じオブジェクトのままで、開始位置が同じなら<c>Tick</c>も変わらない。この番号で描き直さないと再生を始めるまで前の盤面が残る。
    /// </remarks>
    public static readonly StyledProperty<int> RevisionProperty =
        AvaloniaProperty.Register<BoardCanvas, int>(nameof(Revision));

    static BoardCanvas()
    {
        AffectsRender<BoardCanvas>(ModelProperty, TickProperty, ThemeNameProperty,
                                   ColorByProperty, ExTrailProperty,
                                   RevisionProperty);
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

    public string ColorBy
    {
        get => GetValue(ColorByProperty);
        set => SetValue(ColorByProperty, value);
    }

    public string ExTrail
    {
        get => GetValue(ExTrailProperty);
        set => SetValue(ExTrailProperty, value);
    }

    public int Revision
    {
        get => GetValue(RevisionProperty);
        set => SetValue(RevisionProperty, value);
    }

    /// <summary>直前に描いた弾の数。計測の報告に出す。</summary>
    public int LastDrawnBullets { get; private set; }
    public int LastDrawnEnemies { get; private set; }
    public int LastDrawnLasers { get; private set; }

    /// <summary>直前に描いた破線の輪（<see cref="MarkRing"/>）の本数。</summary>
    /// <remarks>
    /// 輪が付くのは当たった物・候補・被弾の位置だけなのでtickの選び方によっては0本になる。弾や敵の数では0本に気づけないので輪の入った画像を作るときはこの本数を見る。
    /// </remarks>
    public int LastDrawnRings { get; private set; }

    /// <summary>直前に描いたアイテムの数。アイテムがなかったときもそのサイドの記録がないときも0。区別するには<see cref="FallingItems.At"/>を使う。</summary>
    public int LastDrawnItems { get; private set; }

    /// <summary>直前に描いたアイテムの種類と中心（画素）。<c>--dump-items</c>が座標の変換を検証するために読む。</summary>
    public List<(int Kind, Point Center)> LastItemMarks { get; } = [];

    /// <summary>盤面の座標を画素に変換する倍率（<c>Ss</c>）と原点（<c>Ox</c>、<c>Oy</c>）。</summary>
    /// <remarks>盤面の座標はx = 0が中央、yは下向きが正。<paramref name="w"/>と<paramref name="h"/>はコントロールの大きさで、余白を除いた中に盤の全体が入る倍率にする。</remarks>
    internal static (double Ss, double Ox, double Oy) FieldMap(double w, double h)
    {
        double fw = HitWindowViewModel.FieldX1 - HitWindowViewModel.FieldX0;
        double fh = HitWindowViewModel.FieldY1 - HitWindowViewModel.FieldY0;
        double ss = Math.Min((w - HitWindowViewModel.Pad * 2) / fw,
                             (h - HitWindowViewModel.Pad * 2) / fh);
        return (ss, (w - fw * ss) / 2.0, (h - fh * ss) / 2.0);
    }

    /// <summary>盤面の座標を画素に変換する。</summary>
    internal static Point FieldToPixel(double w, double h, double x, double y)
    {
        var (ss, ox, oy) = FieldMap(w, h);
        return new Point(ox + (x - HitWindowViewModel.FieldX0) * ss, oy + (y - HitWindowViewModel.FieldY0) * ss);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var vm = Model;
        return vm is null ? new Size(0, 0) : new Size(vm.BoardWidth, vm.BoardHeight);
    }

    public override void Render(DrawingContext ctx)
    {
        var vm = Model;
        var win = vm?.Window;
        if (vm is null || win is null) return;
        var T = BoardPalette.Of(ThemeName);
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        var (ss, ox, oy) = FieldMap(w, h);
        if (ss <= 0) return;
        double PX(double x) => ox + (x - HitWindowViewModel.FieldX0) * ss;
        double PY(double y) => oy + (y - HitWindowViewModel.FieldY0) * ss;

        int i = Tick;
        LastDrawnRings = 0;
        ctx.FillRectangle(T.BoardBg, new Rect(0, 0, w, h));


        // ---- 凍結 ----
        // 凍結中は弾や敵が動かないので記録の欠けや不具合に見えないように盤面全体を薄く塗る。
        // 時止めで片方の自機だけが動けるときも弾と敵は両サイドで止まるので両方の盤面を塗る。自機が動けることは文字で示す。
        var freeze = FreezeSpans.Of(win);
        var freezeSpan = FreezeSpans.At(freeze, i);
        if (freezeSpan is not null && vm.Emph != "frame")
            ctx.FillRectangle(T.FreezeTint, new Rect(0, 0, w, h));

        // vm.Eventsには両サイドの起点が入っているのでこの盤面の側の被弾だけを選ぶ。クイックなど被弾でない起点は除く。
        bool hit = vm.Events.Any(e => e.Index == i && e.Side == vm.Side
                                      && !TH09.Analysis.Window.NonHitTriggers.Contains(e.Trigger, StringComparer.Ordinal));
        if (hit && vm.Emph != "frame")
        {
            ctx.FillRectangle(vm.Side == 2 ? T.HitTint2 : T.HitTint1, new Rect(0, 0, w, h));
        }

        // 被弾の薄塗りの上でも見えるように外枠は濃くする
        var frame = new Pen(T.Frame, 1.5);
        ctx.DrawRectangle(null, frame,
            new Rect(PX(HitWindowViewModel.FieldX0) + 0.5, PY(HitWindowViewModel.FieldY0) + 0.5,
                     PX(HitWindowViewModel.FieldX1) - PX(HitWindowViewModel.FieldX0),
                     PY(HitWindowViewModel.FieldY1) - PY(HitWindowViewModel.FieldY0)));
        if (vm.Emph == "frame" && hit)
        {
            ctx.DrawRectangle(null, new Pen(T.Side(vm.Side), 3),
                new Rect(PX(HitWindowViewModel.FieldX0) + 1.5, PY(HitWindowViewModel.FieldY0) + 1.5,
                         PX(HitWindowViewModel.FieldX1) - PX(HitWindowViewModel.FieldX0) - 2,
                         PY(HitWindowViewModel.FieldY1) - PY(HitWindowViewModel.FieldY0) - 2));
        }

        var board = vm.CurrentBoard;
        var self = vm.SelfAt(i);
        double selfSide = vm.SelfSide(i);

        // ここから先は盤の外へ描かない。コントロールには盤の外側に余白（Pad）があり、弾や敵も盤の外にいることがある。
        // 吸霊範囲と弾消しリングは盤より大きくなるので切らないと余白まで広がる。
        var clipRect = new Rect(PX(HitWindowViewModel.FieldX0), PY(HitWindowViewModel.FieldY0),
                                PX(HitWindowViewModel.FieldX1) - PX(HitWindowViewModel.FieldX0),
                                PY(HitWindowViewModel.FieldY1) - PY(HitWindowViewModel.FieldY0));
        using var clip = ctx.PushClip(clipRect);

        // ---- 吸霊範囲 ----
        // 向きが決まらないときは候補の向きを全部重ねて1つの図形にする。1回で塗るので重なった所も濃くならない。
        // 線は実線 = 向きが分かっている、点線 = 分からない。
        var spirit = SpiritField.At(win, i, vm.Side);
        if (spirit is not null)
        {
            var geo = SpiritGeometry(spirit, PX, PY, ss);
            var sideBrush = T.Side(vm.Side);
            ctx.DrawGeometry(T.Fade(sideBrush, BoardPalette.SpiritFillA), null, geo);
            var pen = new Pen(T.Fade(sideBrush, BoardPalette.SpiritLineA), BoardPalette.SpiritW);
            if (!spirit.AngleKnown) pen = new Pen(pen.Brush, BoardPalette.SpiritW)
            { DashStyle = new DashStyle(BoardPalette.ClearRingDash, 0) };
            ctx.DrawGeometry(null, pen, geo);
        }

        // ---- 弾消しリング ----
        // 縁の内側の全部が弾を消す範囲。色はリングを出した側（この盤面の側）の色。
        // 線は実線 = リングのレベルが確定、点線 = レベルが推定。推定でも半径と色は変えない。
        // 弾を消していない間（RingInert）は塗ると「弾を消す範囲」に見えるので縁だけを描く。
        bool inert = RingInert(freeze, vm.Side, i);
        foreach (var r in ClearRings.At(win, i, vm.Side))
        {
            var b = T.Side(vm.Side);
            double rr = r.R * ss;
            var c = new Point(PX(r.X), PY(r.Y));
            if (!inert)
                ctx.DrawEllipse(T.Fade(b, BoardPalette.ClearRingFillA), null, c, rr, rr);
            var rpen = new Pen(T.Fade(b, BoardPalette.ClearRingLineA), BoardPalette.ClearRingW);
            if (!r.Certain)
                rpen = new Pen(rpen.Brush, BoardPalette.ClearRingW)
                { DashStyle = new DashStyle(BoardPalette.ClearRingDash, 0) };
            ctx.DrawEllipse(null, rpen, c, rr, rr);
        }

        // ---- 妖精を倒したときの爆風 ----
        // 消せるのは白弾だけなので白弾の色で描く。
        foreach (var bl in EnemyBlasts.At(win, i, vm.Side))
        {
            var b = T.WhiteBullet;
            double rr = bl.R * ss;
            var c = new Point(PX(bl.X), PY(bl.Y));
            ctx.DrawEllipse(T.Fade(b, BoardPalette.BlastFillA), null, c, rr, rr);
            ctx.DrawEllipse(null, new Pen(T.Fade(b, BoardPalette.BlastLineA), BoardPalette.BlastW), c, rr, rr);
        }

        // ---- Ex ----
        // 描き方は3通り:
        // 1. 判定がある: 実寸の円か矩形を実線で描く
        // 2. 効果だけ（毒霧と弾幕裁判）: 実寸の円か矩形を点線で描き、塗りを薄くする。色の決め方は1と同じ
        // 3. いま判定がない: 灰色の十字を描く。大きさは記号で、実寸ではない
        // 3になるのは判定を持たない種類のEx・判定が出ていない時間（鈴仙のExの飛行中やチルノのExが弧を描いている間）・値が読めないtickの3つ。
        // 判定を持たない種類だけ十字を濃くする。残りの2つは区別しない。
        // 咲夜の残量1のExのように判定を持たない親だけが残ることがある。描き漏れではない。
        var hitEx = vm.HitEx;
        // 当たったExがゲームの値で決まらなかったときはゲームの危険物リストで自機と重なっていたEx（複数ありうる）を同じ見た目で強調する。
        var hazardExList = vm.HitEx is null ? vm.HazardCulpritEx : Array.Empty<(int, (int, int)?)>();
        foreach (var ex in ExItems.At(win, i, vm.Side))
        {
            var effect = ExItems.ColorOf(ex.Name);
            bool isHitEx = (hitEx is { } he && ex.Slot == he.Slot
                            && (he.Span is not { } sp4 || (i >= sp4.Start && i <= sp4.End)))
                          || HazardExAt(hazardExList, ex.Slot, i);
            // ミスティアのC2 / C3が置いたExならそのレベル、それ以外はnull
            int? cardLevel = ExItems.CardLevelOf(ex.ExType);
            IBrush brush = T.ArmedExColor(vm.Side, isHit: isHitEx, ex.FromBoss, cardLevel);
            var dash = effect is not null
                ? new DashStyle(BoardPalette.ClearRingDash, 0) : null;
            double fillA = effect is not null ? BoardPalette.ExEffectFillA : BoardPalette.ExArmFillA;
            double lineA = isHitEx ? BoardPalette.ExHitLineA : BoardPalette.ExArmLineA;
            var pen = new Pen(T.Fade(brush, lineA), BoardPalette.TrailW);
            if (dash is not null) pen = new Pen(pen.Brush, BoardPalette.TrailW) { DashStyle = dash };

            bool isCross = ex.IsCross;
            if (ex.Shape?.Circles is { Count: > 0 } circles)
            {
                foreach (var (cx, cy, cr) in circles)
                {
                    var c = new Point(PX(cx), PY(cy));
                    double rr = cr * ss;
                    ctx.DrawEllipse(T.Fade(brush, fillA), null, c, rr, rr);
                    ctx.DrawEllipse(null, pen, c, rr, rr);
                }
            }
            else if (ex.Shape?.Rect is { } rect)
            {
                // WとHは全幅と全高。ゲームが角度に0を書くので矩形は回転しない
                double hw = rect.W * 0.5 * ss, hh = rect.H * 0.5 * ss;
                var r2 = new Rect(PX(rect.X) - hw, PY(rect.Y) - hh, hw * 2, hh * 2);
                ctx.DrawRectangle(T.Fade(brush, fillA), null, r2);
                ctx.DrawRectangle(null, pen, r2);
            }
            else
            {
                // 濃さは必ずBoardPalette.ExCrossAlphaで決める。--dump-valuesも同じ関数を使うのでここに式を書くと検査の値と実際の絵がずれる。
                double px = PX(ex.X), py = PY(ex.Y), k = BoardPalette.ExCrossPx;
                double crossA = BoardPalette.ExCrossAlpha(ex.HasHitbox);
                var gp = new Pen(T.Fade(T.Dead, crossA), BoardPalette.TrailW);
                ctx.DrawLine(gp, new Point(px - k, py), new Point(px + k, py));
                ctx.DrawLine(gp, new Point(px, py - k), new Point(px, py + k));
            }
            // 当たったExには輪も付ける。中心はEx自身の位置。
            // 輪が判定の外側に出るように円が複数あるとき（咲夜の子は5個）は最大の半径、矩形なら半幅と半高から大きさを決める。
            if (isHitEx && !isCross)
            {
                double hr = 0, vr = 0;
                if (ex.Shape?.Circles is { Count: > 0 } rc)
                {
                    double maxR = 0;
                    foreach (var (_, _, cr2) in rc) maxR = Math.Max(maxR, cr2);
                    hr = vr = maxR * ss;
                }
                else if (ex.Shape?.Rect is { } rr2)
                {
                    hr = rr2.W * 0.5 * ss; vr = rr2.H * 0.5 * ss;
                }
                MarkRing(ctx, T, vm.Side, PX(ex.X), PY(ex.Y), hr, vr);
            }
        }
        // 自機の下敷き。先に描いたリングやExの塗りを地の色で消し、その中に入った自機を見えるようにする。大きさは判定と関係ない。
        // 自機は盤の下端にいることが多いので下敷きを盤の内側に収める。はみ出すと外枠の線が消える。
        if (self is not null)
        {
            double mhx = selfSide * 0.5 * ss + BoardPalette.SelfMatPx;
            double mhy = selfSide * 0.5 * ss + BoardPalette.SelfMatPx;
            double x0 = Math.Max(PX(HitWindowViewModel.FieldX0) + 1, PX(self.Value.X) - mhx);
            double y0 = Math.Max(PY(HitWindowViewModel.FieldY0) + 1, PY(self.Value.Y) - mhy);
            double x1 = Math.Min(PX(HitWindowViewModel.FieldX1) - 1, PX(self.Value.X) + mhx);
            double y1 = Math.Min(PY(HitWindowViewModel.FieldY1) - 1, PY(self.Value.Y) + mhy);
            if (x1 > x0 && y1 > y0) ctx.FillRectangle(T.Bg, new Rect(x0, y0, x1 - x0, y1 - y0));
        }

        // ---- 自機ショット ----
        // 下敷きより後に描く（先に描くと根元が消える）。弾より先に描く（ショットは18×48ドットと大きく、後に描くと弾が隠れる）。
        // 大きさは判定の実寸。最小でも16×16あるので小さいときに広げる処理はない。魔理沙のC1は全高が400ドットを超える。
        // 通常・C1・不明の3つに分け、同じ区分は1つの図形にまとめて1回で塗る。1発ずつ塗ると重なった所が濃くなりすぎる（咲夜の時間停止など）。
        // 命中した後のショットは描かない（PlayerShots.Atが返さない）。
        {
            int selfChar = (int?)vm.MainAt("p" + vm.Side + "_character", i) ?? -1;
            // 0 = 通常、1 = C1、2 = 不明（表にないリリカとルナサなど）。bool?のままだとnullを鍵にしたときにDictionaryが例外を投げる。
            static int ShotKey(bool? c1) => c1 is null ? 2 : (c1.Value ? 1 : 0);
            static bool? ShotC1(int key) => key == 2 ? null : key == 1;
            var buckets = new Dictionary<int, StreamGeometry>();
            var open = new Dictionary<int, StreamGeometryContext>();
            foreach (var s in PlayerShots.At(win, i, vm.Side))
            {
                if (s.Box is not { } box) continue;  // 判定が読めない枠は描かない
                var key = ShotKey(PlayerShots.IsC1(selfChar < 0 ? null : selfChar, s.Parts.Entry));
                if (!buckets.TryGetValue(key, out var geo))
                {
                    geo = new StreamGeometry();
                    buckets[key] = geo;
                    open[key] = geo.Open();
                }
                double hx = box.HalfW * ss, hy = box.HalfH * ss;
                Box(open[key], PX(s.X) - hx, PY(s.Y) - hy, PX(s.X) + hx, PY(s.Y) + hy);
            }
            foreach (var (key, gc) in open) gc.Dispose();
            foreach (var (key, geo) in buckets)
            {
                // 色はこの盤面の側の色が基準。通常・C1・不明の違いはShotBrushが付ける
                var brush = T.ShotBrush(vm.Side, ShotC1(key));
                double a = key == 1 ? BoardPalette.ShotAC1 : BoardPalette.ShotA;
                ctx.DrawGeometry(T.Fade(brush, a), null, geo);
            }
        }

        // ---- 弾 ----
        // 判定の実寸で描く。小さい弾も広げない。
        // 色は設定で選ぶ。種類 = 弾の絵（sprite）ごとの色、由来 = 弾が出現したtickで調べた発射元の色。
        // 由来をいまのtickで調べると撃った敵の枠に別の敵が入ったときに弾の色が変わってしまう。
        // 消せる弾（白弾、sprite = 0）は色を変えずに淡くする。白弾と「おくりもの」の弾は同じではない。ほかの由来の白弾も、白弾でない「おくりもの」の弾もある。
        bool byOrigin = vm.ColorBy == "origin";
        // 当たった弾はここでは描かず、下の軌跡の所で側の色と輪を付けて描く。
        // 軌跡に点がないtickでは同じ枠に別の弾が入っているので普通の弾として描く。
        TrailPoint?[]? culpritPts = null;
        if (vm.CulpritBulletSlot is int culpritSlotForSkip)
            foreach (var t in vm.HitTrails)
                if (t.Slot == culpritSlotForSkip) { culpritPts = t.Points; break; }
        // ゲームの危険物リストで自機と重なっていた弾も同じ扱いにする。複数ありうるので「枠の番号 → 軌跡の点」の表にする。
        Dictionary<int, TrailPoint?[]>? hazardBulletPts = null;
        foreach (var (hs, hk, _) in vm.HazardCulpritTrailSlots)
        {
            if (hk != HitCandidates.HazardMatchKind.Bullet) continue;
            foreach (var t in vm.HitTrails)
                if (t.Slot == hs) { (hazardBulletPts ??= [])[hs] = t.Points; break; }
        }
        foreach (var b in board.Bullets)
        {
            if (b.X is null || b.Y is null) continue;
            if (culpritPts is not null && b.Slot == vm.CulpritBulletSlot
                && i < culpritPts.Length && culpritPts[i] is not null)
                continue;
            if (hazardBulletPts is not null && hazardBulletPts.TryGetValue(b.Slot, out var hbp)
                && i < hbp.Length && hbp[i] is not null)
                continue;
            uint kind = b.Kind ?? 0;
            int sprite = (int)(kind & 0xFFFF);
            var (hx, hy) = vm.BulletHalf(kind);
            IBrush brush;
            if (byOrigin)
            {
                var o = BulletOrigin.AtBirth(win, b.Slot, i);
                brush = T.OriginBrush(o?.Origin, o?.EnemyClass, o?.CardLevel,
                                      o?.BossSub is null ? null : (int)o.BossSub.Value);
            }
            else
            {
                brush = T.BulletSpriteBrush(sprite);
            }
            if (sprite == 0) brush = T.Erasable(brush);
            double rx = hx * ss, ry = hy * ss;
            ctx.FillRectangle(brush, new Rect(PX(b.X.Value) - rx, PY(b.Y.Value) - ry, rx * 2, ry * 2));
        }
        LastDrawnBullets = board.Bullets.Count;

        // ---- 敵 ----
        // 描き方は3通り:
        // 1. 大きさが分かる: 実寸の矩形を実線で描く。最小と最大しか分からないとき（妖精の種類を読めないか、ひまわり妖精で列の先頭の印を読めないとき）は最大の矩形も点線で描く
        // 2. 当たり判定を持たない（c2c3とother）: 記号の大きさの四角を点線と淡い塗りで描く。c2c3はゲームのデータに24×24とあるが、ゲームのどの処理も読まない値なので使わない
        // 3. 大きさが分からない: 記号の大きさの四角を実線で描く。「当たらない」と「分からない」を区別するため2とは別の絵にする
        // 丸で描くとExと見間違えるので四角にする。
        // 当たった敵は側の色にする。枠は使い回されるので枠の番号に加えてその敵がいた区間（Span）の中かも見る。
        var hitFoe = vm.HitEnemy;
        foreach (var e in board.Enemies)
        {
            if (e.X is null || e.Y is null) continue;
            bool foeHit = hitFoe is { } hf && e.Slot == hf.Slot
                          && (hf.Span is not { } sp2 || (i >= sp2.Start && i <= sp2.End));
            // ゲームの危険物リストで自機と重なっていた敵も側の色にする。輪は下の軌跡の所で付ける。
            bool hazardFoeHit = !foeHit
                                && HazardTrailHas(vm.HazardCulpritTrailSlots, e.Slot, HitCandidates.HazardMatchKind.Enemy, i);
            // 活性化した幽霊は色を分ける。当たった敵ならその色を優先する。
            bool ghostActivated = e.EnemyClass == "ghost" && CoordRing.EnemyGhostActivated(e.Kind ?? 0);
            var brush = foeHit || hazardFoeHit ? T.Side(vm.Side)
                      : ghostActivated ? T.GhostActivatedBrush
                      : T.EnemyBrush(e.EnemyClass);
            var box = EnemySize.Of(win, e.Slot, i, e.EnemyClass);
            bool none = box is not null && box.None;
            double hx = BoardPalette.EnemyMarkPx, hy = BoardPalette.EnemyMarkPx;
            if (box is not null && !none) { hx = box.HalfW * ss; hy = box.HalfH * ss; }
            var rect = new Rect(PX(e.X.Value) - hx, PY(e.Y.Value) - hy, hx * 2, hy * 2);
            if (none)
            {
                ctx.FillRectangle(new SolidColorBrush(
                    ((ISolidColorBrush)brush).Color, BoardPalette.EnemyNoHitFillA).ToImmutable(), rect);
                ctx.DrawRectangle(null, new Pen(brush, 1.4)
                { DashStyle = new DashStyle(BoardPalette.ClearRingDash, 0) }, rect);
            }
            else
            {
                ctx.DrawRectangle(null, new Pen(brush, 1.4), rect);
                // 大きさに幅があるときは最大の矩形も描く
                if (box is not null && box.Ranged)
                {
                    double hx2 = box.HalfWMax * ss, hy2 = box.HalfHMax * ss;
                    ctx.DrawRectangle(null, new Pen(brush, 1.4)
                    { DashStyle = new DashStyle(BoardPalette.ClearRingDash, 0) },
                        new Rect(PX(e.X.Value) - hx2, PY(e.Y.Value) - hy2, hx2 * 2, hy2 * 2));
                }
            }
            if (foeHit)
            {
                double rhx = box is not null && !none ? box.HalfWMax * ss : BoardPalette.EnemyMarkPx;
                double rhy = box is not null && !none ? box.HalfHMax * ss : BoardPalette.EnemyMarkPx;
                MarkRing(ctx, T, vm.Side, PX(e.X.Value), PY(e.Y.Value), rhx, rhy);
            }
        }
        LastDrawnEnemies = board.Enemies.Count;

        // ---- レーザー ----
        // 線の太さは判定の幅。致死でないレーザー（予告線）は判定がないので細い点線で描く。
        int laserFoeCharId = (int?)vm.MainAt("p" + (3 - vm.Side) + "_character", i) ?? 0;
        var deadLaserBrush = T.DeadLaserColor(laserFoeCharId);
        foreach (var l in board.Lasers)
        {
            var info = l.Laser;
            if (info is null || l.X is null || l.Y is null) continue;
            var (a, b, half) = LaserSegment(l.X.Value, l.Y.Value, info.Value);
            IPen pen;
            if (info.Value.Lethal)
            {
                // 当たったレーザーは側の色にする。枠は使い回されるのでそのレーザーがいた区間の中かも見る。
                bool isCulprit = vm.HitLaser is { } hl && l.Slot == hl.Slot
                                 && (hl.Span is not { } sp3 || (i >= sp3.Start && i <= sp3.End));
                // ゲームの危険物リストで自機と重なっていたレーザーも側の色にする。
                bool hazardIsCulprit = !isCulprit
                                       && HazardTrailHas(vm.HazardCulpritTrailSlots, l.Slot, HitCandidates.HazardMatchKind.Laser, i);
                // それ以外はレーザーのstateに入っている「撃った敵のsub」で色を分ける。
                // 相手キャラだけで決めるとボスアタックで出た敵のレーザーをExの色で塗ってしまう。
                bool isHit = isCulprit || hazardIsCulprit;
                var laserOrigin = LaserOrigin.Parts(l.State);
                // キャラとsubの組み合わせが表になければUnknown。魔理沙は子の敵が撃ち（BossChild / ExChild）、映姫はボス自身が撃つ（BossDirect）。
                var laserKind = LaserOrigin.Classify(laserFoeCharId, laserOrigin.Sub);
                // ボスの攻撃の番号。色の明度に使う。求め方が種別ごとに違うのでLaserOrigin.AttackSubに任せる。
                // AttackSubAtChildBirthを直接使うと子の敵がいない映姫では必ずnullになる。
                int? attackSub = LaserOrigin.AttackSub(win, vm.Side, l.Slot, laserFoeCharId, laserOrigin, i);
                var laserBrush = T.LaserOriginColor(vm.Side, isHit, laserKind, attackSub, laserFoeCharId);
                double laserA = isHit ? BoardPalette.LaserHitA : BoardPalette.LaserFoeA;
                pen = new Pen(T.Fade(laserBrush, laserA), half * 2 * ss) { LineCap = PenLineCap.Flat };
            }
            else
            {
                pen = new Pen(deadLaserBrush, BoardPalette.DeadLaserPx)
                { DashStyle = new DashStyle([3, 3], 0) };
            }
            ctx.DrawLine(pen, new Point(PX(a.X), PY(a.Y)), new Point(PX(b.X), PY(b.Y)));
        }
        LastDrawnLasers = board.Lasers.Count;

        // ---- 落ちているアイテム ----
        // CPUはアイテムを取りに動くので弾やレーザーに隠れないように後に描く。
        // 札の大きさは記号で、取れる範囲ではない。
        LastDrawnItems = DrawItems(ctx, T, vm, win, i, PX, PY);

        // ---- 軌跡 ----
        // 確定は実線、推定と候補は点線。推定は候補より濃くする。
        // 線種を3つにしても太さ1.4pxの線では見分けられない。太さで分けると実寸で描いている判定の大きさと紛らわしい。
        var ev = vm.Events.FirstOrDefault(e => e.Index == i);
        // 枠の番号からいまのtickでの位置と幅・高さの半分（画素）を求める。弾・レーザー・敵のどの枠でもよい。その枠に何もいなければnull。
        (double X, double Y, double HalfW, double HalfH)? ObjAt(int slot)
        {
            foreach (var bl in board.Bullets)
                if (bl.Slot == slot && bl.X is not null && bl.Y is not null)
                {
                    var (bhx, bhy) = vm.BulletHalf(bl.Kind ?? 0);
                    return (PX(bl.X.Value), PY(bl.Y.Value),
                            Math.Max(1.2, bhx * ss), Math.Max(1.2, bhy * ss));
                }
            foreach (var l in board.Lasers)
                if (l.Slot == slot && l.Laser is { } linfo && l.X is not null && l.Y is not null)
                {
                    var (la, lb, lhalf) = LaserSegment(l.X.Value, l.Y.Value, linfo);
                    double mx = (PX(la.X) + PX(lb.X)) / 2.0, my = (PY(la.Y) + PY(lb.Y)) / 2.0;
                    double lh = lhalf * ss;
                    return (mx, my, lh, lh);
                }
            foreach (var en in board.Enemies)
                if (en.Slot == slot && en.X is not null && en.Y is not null)
                {
                    var ebox = EnemySize.Of(win, en.Slot, i, en.EnemyClass);
                    double ehx = BoardPalette.EnemyMarkPx, ehy = BoardPalette.EnemyMarkPx;
                    if (ebox is not null && !ebox.None) { ehx = ebox.HalfWMax * ss; ehy = ebox.HalfHMax * ss; }
                    return (PX(en.X.Value), PY(en.Y.Value), ehx, ehy);
                }
            return null;
        }

        // 軌跡を1本描く。いまのtickより先は描かない。
        void DrawTrailGeo(TrailPoint?[] pts, IPen pen)
        {
            bool open = false;
            var geo = new StreamGeometry();
            using (var gc = geo.Open())
            {
                int last = Math.Min(i, pts.Length - 1);
                for (int k = 0; k <= last; k++)
                {
                    var pt = pts[k];
                    // その枠にいなかったtickで線を切る
                    if (pt is null) { if (open) { gc.EndFigure(false); open = false; } continue; }
                    // いたが座標が読めないtickは飛ばし、前後の点をつなぐ
                    if (pt.Value.X is null || pt.Value.Y is null) continue;
                    var p2 = new Point(PX(pt.Value.X.Value), PY(pt.Value.Y.Value));
                    if (!open) { gc.BeginFigure(p2, false); open = true; }
                    else gc.LineTo(p2);
                }
                if (open) gc.EndFigure(false);
            }
            ctx.DrawGeometry(null, pen, geo);
        }

        // ---- Exの軌跡 ----
        // 当たったもの以外のEx。数が多く盤面が見づらくなるので既定では描かない。
        if (ExTrailOn("rest"))
        {
            var exPen = new Pen(T.Fade(T.Side(vm.Side), BoardPalette.TrailACand), BoardPalette.TrailW)
            { DashStyle = new DashStyle(BoardPalette.TrailDot, 0) };
            foreach (var pts in vm.ExTrails.Values) DrawTrailGeo(pts, exPen);
        }

        // 当たったEx
        if (ExTrailOn("hit") && vm.HitExTrail is { } hitExPts)
            DrawTrailGeo(hitExPts, new Pen(T.Fade(T.Side(vm.Side), BoardPalette.TrailAFixed), BoardPalette.TrailW));

        // ゲームの危険物リストで自機と重なっていたEx。
        // 上の2つと違って設定にかかわらず描く。設定で消えると当たったと思われるExの軌跡が1本も見えないことがある。
        // HitTrailsにはExを入れられない（TH09.Analysisが例外を投げる）ので別に描く。
        if (vm.HazardCulpritExTrail.Count > 0)
        {
            var hazardExPen = new Pen(T.Fade(T.Side(vm.Side), BoardPalette.TrailAFixed), BoardPalette.TrailW);
            foreach (var (_, pts) in vm.HazardCulpritExTrail) DrawTrailGeo(pts, hazardExPen);
        }

        if (vm.HitTrails.Count > 0)
        {
            {
                foreach (var (slot, pts, fixedOne, est, span) in vm.HitTrails)
                {
                    // 確定は実線で濃く、推定は点線で中間の濃さ、候補は点線で薄くする
                    double alpha = fixedOne ? BoardPalette.TrailAFixed
                                 : est ? BoardPalette.TrailAEst : BoardPalette.TrailACand;
                    var brush = T.Fade(T.Side(vm.Side), alpha);
                    var pen = fixedOne
                        ? new Pen(brush, BoardPalette.TrailW)
                        : new Pen(brush, BoardPalette.TrailW)
                          { DashStyle = new DashStyle(BoardPalette.TrailDot, 0) };
                    DrawTrailGeo(pts, pen);

                    if (!fixedOne)
                    {
                        // 軌跡だけではいまのtickのどれが候補か分からないので候補にも輪を付ける
                        if (Occupies(span, i) && ObjAt(slot) is { } cand)
                            MarkRing(ctx, T, vm.Side, cand.X, cand.Y, cand.HalfW, cand.HalfH, alpha);
                    }
                    else if (vm.CulpritBulletSlot == slot)
                    {
                        // 当たった弾。軌跡のいまのtickの点に描く
                        int lastIdx = Math.Min(i, pts.Length - 1);
                        var cp = lastIdx >= 0 ? pts[lastIdx] : null;
                        if (cp is { X: not null, Y: not null } tp)
                        {
                            double cx = 0, cy = 0;
                            if (vm.CulpritHalf is { } half)
                            {
                                cx = half.HalfW * ss; cy = half.HalfH * ss;
                                ctx.FillRectangle(T.Side(vm.Side),
                                    new Rect(PX(tp.X.Value) - cx, PY(tp.Y.Value) - cy, cx * 2, cy * 2));
                            }
                            // 大きさが分からないときは輪だけになる（cx = cy = 0）
                            MarkRing(ctx, T, vm.Side, PX(tp.X.Value), PY(tp.Y.Value), cx, cy);
                        }
                    }
                    else if (HazardTrailKindOf(vm.HazardCulpritTrailSlots, slot, i) is { } hazardKind)
                    {
                        // ゲームの危険物リストで自機と重なっていた物。敵とレーザーの本体は上で側の色にしてあるので本体を塗るのは弾だけ。
                        if (ObjAt(slot) is { } hzCand)
                        {
                            if (hazardKind == HitCandidates.HazardMatchKind.Bullet)
                                ctx.FillRectangle(T.Side(vm.Side),
                                    new Rect(hzCand.X - hzCand.HalfW, hzCand.Y - hzCand.HalfH,
                                              hzCand.HalfW * 2, hzCand.HalfH * 2));
                            MarkRing(ctx, T, vm.Side, hzCand.X, hzCand.Y, hzCand.HalfW, hzCand.HalfH, alpha);
                        }
                    }
                }

            }
        }

        // 当たった物が確定も候補も1つもないときはゲームが記録した被弾の位置に×を描く。大きさは記号。
        // 描くのは被弾のtickだけ。前から描くとどこで被弾するかが先に分かってしまう。
        // 位置は記録のhit_x / hit_yではなくvm.HitPointを使う。クイックやレーザーなど位置を信用できない被弾窓ではnullになり、凡例とも一致する。
        if (hit && vm.HitHasNoCandidate)
        {
            var hp = vm.HitPoint;
            if (hp is { } p)
            {
                double px = PX(p.X), py = PY(p.Y), k2 = BoardPalette.HitXPx;
                var xp = new Pen(T.Fade(T.Side(vm.Side), BoardPalette.TrailAEst), BoardPalette.TrailW);
                ctx.DrawLine(xp, new Point(px - k2, py - k2), new Point(px + k2, py + k2));
                ctx.DrawLine(xp, new Point(px - k2, py + k2), new Point(px + k2, py - k2));
                // 大きさが分からないので輪は最小の半径にする
                MarkRing(ctx, T, vm.Side, px, py, 0, 0, BoardPalette.TrailAEst);
            }
        }

        // ---- 盤面の文字 ----
        // 「被弾」と凍結の名前は行を分ける。1行に並べると1つの出来事に見える。
        double textX = PX(HitWindowViewModel.FieldX0) + BoardPalette.BoardTextPad;
        double textRoom = w - textX - BoardPalette.BoardTextPad;
        if (hit || freezeSpan is not null)
        {
            double y0 = PY(HitWindowViewModel.FieldY0) + BoardPalette.BoardTextPad;
            if (hit)
            {
                FitText(ctx, L.T("被弾"), textX, y0, textRoom, T.Side(vm.Side));
                y0 += BoardPalette.BoardTextLineH;
            }
            if (freezeSpan is { } fz)
            {
                FitText(ctx, Data.AnalysisLabelText.SpanLabel(win, fz), textX, y0, textRoom, T.Sub);
                // 「自機だけ動ける」などの但し書きは次の行に出す。咲夜どうしの時止めは名前が長く、続けて書くと盤の右端を越える。
                var role = FreezeSpans.Role(fz, vm.Side);
                var note = FreezeSpans.RoleNote(role);
                if (note.Length > 0)
                    FitText(ctx, L.T(note), textX, y0 + BoardPalette.BoardTextLineH, textRoom, T.Sub);
            }
        }
        // 当たった物の候補が1つもなかった理由。上端は「被弾」と凍結の名前が使うので下端に出す
        if (vm.CandidateWhyText is { } why)
            FitText(ctx, L.T("候補なし: {0}", why), textX, h - BoardPalette.BoardTextPad, textRoom, T.Sub, bottom: true);

        // ---- 自機 ----
        // 判定の実寸の正方形で描く。
        // 無敵の間は色を淡くし、輪を2重にする。無敵か分からないtick（InvAtがnull）は無敵でないときと同じ絵になる。
        if (self is not null)
        {
            bool inv = vm.InvAt(i) == true;
            // 自機の位置を示す輪。大きさは画素で固定で、判定とは関係ない。
            var ringPen = new Pen(T.Fade(T.Side(vm.Side), BoardPalette.SelfRingA),
                                  BoardPalette.SelfRingW);
            var at = new Point(PX(self.Value.X), PY(self.Value.Y));
            ctx.DrawEllipse(null, ringPen, at, BoardPalette.SelfRingPx, BoardPalette.SelfRingPx);
            if (inv)
                ctx.DrawEllipse(null, ringPen, at,
                                BoardPalette.SelfRingPx + BoardPalette.InvRingGap,
                                BoardPalette.SelfRingPx + BoardPalette.InvRingGap);

            double hs = selfSide * 0.5 * ss;
            ctx.FillRectangle(inv ? T.Fade(T.Side(vm.Side), BoardPalette.SelfInvA) : T.Side(vm.Side),
                new Rect(PX(self.Value.X) - hs, PY(self.Value.Y) - hs, hs * 2, hs * 2));
        }
    }

    /// <summary>落ちているアイテムを描き、描いた数を返す。そのサイドにアイテムの記録がなければ何も描かずに0を返す。</summary>
    private int DrawItems(DrawingContext ctx, BoardPalette T, HitWindowViewModel vm, TH09.Analysis.Window win, int i,
                          Func<double, double> PX, Func<double, double> PY)
    {
        LastItemMarks.Clear();
        var items = FallingItems.At(win, i, vm.Side);
        if (items is null) return 0;
        foreach (var it in items)
        {
            var c = new Point(PX(it.X), PY(it.Y));
            DrawItemTag(ctx, T, it.Kind, c);
            LastItemMarks.Add((it.Kind, c));
        }
        return items.Count;
    }

    /// <summary>アイテム1個を、種類の文字（G / 弾 / EX / 点）が入った札で描く。</summary>
    private static void DrawItemTag(DrawingContext ctx, BoardPalette T, int kind, Point c)
    {
        var ft = new FormattedText(FallingItems.KindLabel(kind),
            System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold),
            BoardPalette.ItemTagFontPx, T.BoardBg);
        double hw = Math.Max(BoardPalette.ItemTagHalf, ft.Width / 2 + 3);
        var rect = new Rect(c.X - hw, c.Y - BoardPalette.ItemTagHalf, hw * 2, BoardPalette.ItemTagHalf * 2);
        ctx.DrawRectangle(T.ItemBrush(kind), new Pen(T.Frame, BoardPalette.ItemOutlineW), rect, 3, 3);
        ctx.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - ft.Height / 2));
    }

    /// <summary>設定（<see cref="ExTrail"/>）でExの軌跡を描くことになっているか。</summary>
    /// <param name="which"><c>hit</c> = 当たったEx、<c>rest</c> = それ以外のEx。</param>
    private bool ExTrailOn(string which) =>
        ExTrail == "all" || (ExTrail == "hit" && which == "hit");

    /// <summary>この盤面の側が出した弾消しリングが、そのtickに弾を消さない状態か。</summary>
    /// <remarks>
    /// 咲夜の時止めの間、咲夜自身のリングは広がり続けるが弾を消さない。止められた側のリングは普通に弾を消す。
    /// 咲夜どうしの時止めでは「弾を消す」とみなして<c>false</c>を返す。実際に消すかは測っていない。
    /// 区間は全部調べる。<see cref="FreezeSpans.At"/>はいちばん内側の区間だけを返すので時止めの中にカットインがあると時止めを見落とす。
    /// </remarks>
    private static bool RingInert(FreezeResult freeze, int boardSide, int i)
    {
        foreach (var sp in freeze.Spans)
        {
            if (i < sp.Index || i >= sp.Index + sp.Frames) continue;
            if (!string.Equals(sp.Kind, FreezeSpans.KindTimeStop, StringComparison.Ordinal)) continue;
            if (string.Equals(FreezeSpans.Role(sp, boardSide), FreezeSpans.RoleField,
                              StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <summary>吸霊範囲の形を<paramref name="gc"/>に加える。<paramref name="th"/>は向き（ラジアン）。</summary>
    /// <remarks>
    /// <c>Size</c>から読む値は形ごとに違う。違う値を読むと例外になる:
    /// 円・レンズ・花・星: 半径（<c>Radius</c>）
    /// 帯・十字: 半幅（<c>HalfWidth</c>）。長さは盤の端まで
    /// 扇: 開き角の半分（<c>FanAngleHalf</c>）。半径は変わらない
    /// 上方コーン: 幅の係数（<c>ConeWidthFactor</c>）
    /// <c>Shape.Param</c>もその形の<c>Shape.DrawKeys</c>にない名前を渡すと例外になる。
    /// </remarks>
    private static void SpiritPath(StreamGeometryContext gc, SpiritTick t, double th,
                                   Func<double, double> PX, Func<double, double> PY, double ss)
    {
        var s = t.Shape;
        double cx = PX(t.X), cy = PY(t.Y);
        double x0 = PX(HitWindowViewModel.FieldX0), x1 = PX(HitWindowViewModel.FieldX1);
        double y0 = PY(HitWindowViewModel.FieldY0), y1 = PY(HitWindowViewModel.FieldY1);

        switch (s.Name)
        {
            case var n when n == SpiritShapeNames.Circle || n == SpiritShapeNames.CircleUp:
                Circle(gc, cx, cy, t.Size.Radius * ss);
                break;
            case var n when n == SpiritShapeNames.BandV:
                Box(gc, cx - t.Size.HalfWidth * ss, y0, cx + t.Size.HalfWidth * ss, y1);
                break;
            case var n when n == SpiritShapeNames.BandH:
                Box(gc, x0, cy - t.Size.HalfWidth * ss, x1, cy + t.Size.HalfWidth * ss);
                break;
            case var n when n == SpiritShapeNames.Cross:
                // 2つの矩形は同じ回り向きで加える。逆向きにすると重なった所が塗られない
                Box(gc, cx - t.Size.HalfWidth * ss, y0, cx + t.Size.HalfWidth * ss, y1);
                Box(gc, x0, cy - t.Size.HalfWidth * ss, x1, cy + t.Size.HalfWidth * ss);
                break;
            case var n when n == SpiritShapeNames.Fan:
                Fan(gc, cx, cy, s.Param("radius") * ss, th, t.Size.FanAngleHalf);
                break;
            case var n when n == SpiritShapeNames.Lens:
                Lens(gc, cx, cy, t.Size.Radius * ss, s.Param("k"), th);
                break;
            case var n when n == SpiritShapeNames.Flower:
                Flower(gc, cx, cy, t.Size.Radius * ss, s.Param("petal_r") * ss,
                       (int)s.Param("petals"), th);
                break;
            case var n when n == SpiritShapeNames.Star:
                Star(gc, cx, cy, t.Size.Radius * ss, (int)s.Param("points"), s.Param("inner"), th);
                break;
            case var n when n == SpiritShapeNames.ConeUp:
                ConeUp(gc, cx, cy, t.Size.ConeWidthFactor, s.Param("span") * ss,
                       s.Param("min_half") * ss, s.Param("y_gate") * ss, y0);
                break;
            default:
                // 知らない形は円などで代用せず、何も描かない
                break;
        }
    }

    /// <summary>吸霊範囲1個の図形を作る。向きの候補が複数あれば全部重ねる。</summary>
    internal static StreamGeometry SpiritGeometry(SpiritTick t, Func<double, double> PX,
                                                  Func<double, double> PY, double ss)
    {
        var geo = new StreamGeometry();
        using var gc = geo.Open();
        // 既定の塗り方（EvenOdd）では十字の中央や候補どうしの重なりが塗られない
        gc.SetFillRule(FillRule.NonZero);
        foreach (var th in t.Angles.Count > 0 ? t.Angles : [0.0])
            SpiritPath(gc, t, th, PX, PY, ss);
        return geo;
    }

    /// <summary>花の形（中心の円と花びら）を加える。</summary>
    internal static void Flower(StreamGeometryContext gc, double cx, double cy, double r,
                                double petalR, int petals, double th)
    {
        Circle(gc, cx, cy, r);
        Petals(gc, cx, cy, r, petalR, petals, th);
    }

    private static void Circle(StreamGeometryContext gc, double cx, double cy, double r)
    {
        if (r <= 0) return;
        // 円周上の点から始める。ほかの点から始めると余計な直線が入る
        gc.BeginFigure(new Point(cx + r, cy), true);
        gc.ArcTo(new Point(cx - r, cy), new Size(r, r), 0, false, SweepDirection.Clockwise);
        gc.ArcTo(new Point(cx + r, cy), new Size(r, r), 0, false, SweepDirection.Clockwise);
        gc.EndFigure(true);
    }

    private static void Box(StreamGeometryContext gc, double ax, double ay, double bx, double by)
    {
        if (bx <= ax || by <= ay) return;
        gc.BeginFigure(new Point(ax, ay), true);
        gc.LineTo(new Point(bx, ay));
        gc.LineTo(new Point(bx, by));
        gc.LineTo(new Point(ax, by));
        gc.EndFigure(true);
    }

    private static void Fan(StreamGeometryContext gc, double cx, double cy, double r,
                            double th, double half)
    {
        if (r <= 0 || half <= 0) return;
        // 中心から始める。弧の両端との間の直線が扇の辺になる
        gc.BeginFigure(new Point(cx, cy), true);
        int n = Math.Max(2, (int)(half * 2 / 0.1));
        for (int k = 0; k <= n; k++)
        {
            double a = th - half + half * 2 * k / n;
            gc.LineTo(new Point(cx + Math.Cos(a) * r, cy + Math.Sin(a) * r));
        }
        gc.EndFigure(true);
    }

    private static void Lens(StreamGeometryContext gc, double cx, double cy, double r,
                             double k, double th)
    {
        if (r <= 0) return;
        // 中心を向きと直交する方向へ ±k×rずらした2つの円の、重なった部分。輪郭を多角形で近似する。
        double ox = Math.Cos(th + Math.PI / 2) * k * r, oy = Math.Sin(th + Math.PI / 2) * k * r;
        double d = Math.Sqrt(ox * ox + oy * oy);
        if (d >= r) return;  // 交わらない = 描かない
        const int N = 48;
        var up = new List<Point>(N + 1);
        var dn = new List<Point>(N + 1);
        // (ux, uy) = 2つの円の中心を結ぶ向き、(vx, vy) = それに直交する向き。直交する向きに沿って点を並べる。
        double ux = ox / (d == 0 ? 1 : d), uy = oy / (d == 0 ? 1 : d);
        double vx = -uy, vy = ux;
        double halfLen = Math.Sqrt(r * r - d * d);
        for (int j = 0; j <= N; j++)
        {
            double s = -halfLen + halfLen * 2 * j / N;
            // (cx, cy)を通る(vx, vy)向きの線から輪郭までの距離
            double h1 = Math.Sqrt(Math.Max(0, r * r - (s) * (s))) - d;
            if (h1 <= 0) { h1 = 0; }
            up.Add(new Point(cx + vx * s + ux * h1, cy + vy * s + uy * h1));
            dn.Add(new Point(cx + vx * s - ux * h1, cy + vy * s - uy * h1));
        }
        gc.BeginFigure(up[0], true);
        for (int j = 1; j < up.Count; j++) gc.LineTo(up[j]);
        for (int j = dn.Count - 1; j >= 0; j--) gc.LineTo(dn[j]);
        gc.EndFigure(true);
    }

    private static void Petals(StreamGeometryContext gc, double cx, double cy, double r,
                               double petalR, int petals, double th)
    {
        if (petals <= 0 || petalR <= 0) return;
        // 花びらの円の中心は自機からreachの距離に等間隔で並ぶ。
        // ゲームが花びらの中かを調べるのは自機からreachの内側だけ（0x00448005）なので花びらの円をreachの円で切り取った形を弧2本で描く。
        double reach = r + petalR;
        // 自機から見た、花びらの中心と「2つの円の交点」の間の角度
        double half = 2 * Math.Asin(petalR / (2 * reach));
        for (int k = 0; k < petals; k++)
        {
            double a = th + Math.PI * 2 * k / petals;
            var from = new Point(cx + Math.Cos(a - half) * reach, cy + Math.Sin(a - half) * reach);
            var to = new Point(cx + Math.Cos(a + half) * reach, cy + Math.Sin(a + half) * reach);
            gc.BeginFigure(from, true);
            gc.ArcTo(to, new Size(reach, reach), 0, false, SweepDirection.Clockwise);
            gc.ArcTo(from, new Size(petalR, petalR), 0, false, SweepDirection.Clockwise);
            gc.EndFigure(true);
        }
    }

    private static void Star(StreamGeometryContext gc, double cx, double cy, double r,
                             int points, double inner, double th)
    {
        if (points <= 0 || r <= 0 || inner == 0) return;
        // 内側の頂点までの距離はr / inner^2（innerは黄金比）
        double ri = r / (inner * inner);
        gc.BeginFigure(new Point(cx + Math.Cos(th) * r, cy + Math.Sin(th) * r), true);
        for (int k = 0; k < points * 2; k++)
        {
            double a = th + Math.PI * k / points;
            double rad = (k % 2 == 0) ? r : ri;
            gc.LineTo(new Point(cx + Math.Cos(a) * rad, cy + Math.Sin(a) * rad));
        }
        gc.EndFigure(true);
    }

    private static void ConeUp(StreamGeometryContext gc, double cx, double cy,
                               double wFactor, double span, double minHalf, double yGate, double top)
    {
        // 半幅 = max(min_half, w × sqrt(span² − Y²))、Y = 点のy − 自機のy + span。盤の上端から自機のy + y_gateまでの範囲を、多角形で近似する。
        double bottom = cy + yGate;
        if (bottom <= top) return;
        int n = BoardPalette.SpiritConeSteps;
        var left = new List<Point>(n + 1);
        var right = new List<Point>(n + 1);
        for (int k = 0; k <= n; k++)
        {
            double y = bottom + (top - bottom) * k / n;
            double Y = y - cy + span;
            double inside = span * span - Y * Y;
            double half = Math.Max(minHalf, wFactor * Math.Sqrt(Math.Max(0, inside)));
            left.Add(new Point(cx - half, y));
            right.Add(new Point(cx + half, y));
        }
        gc.BeginFigure(left[0], true);
        for (int k = 1; k < left.Count; k++) gc.LineTo(left[k]);
        for (int k = right.Count - 1; k >= 0; k--) gc.LineTo(right[k]);
        gc.EndFigure(true);
    }
    /// <summary>レーザー1本の線分の両端と判定の半幅。</summary>
    /// <remarks>(<paramref name="x"/>, <paramref name="y"/>)は発射した位置。<c>Tail</c>と<c>Head</c>はそこから<c>Angle</c>の向きに測った両端までの距離。</remarks>
    internal static ((double X, double Y) A, (double X, double Y) B, double Half)
        LaserSegment(double x, double y, LaserInfo l)
    {
        double a = l.Angle ?? 0.0, tail = l.Tail ?? 0.0, head = l.Head ?? 0.0;
        double dx = Math.Cos(a), dy = Math.Sin(a);
        return ((x + dx * tail, y + dy * tail), (x + dx * head, y + dy * head),
                (l.Width ?? 0.0) * BoardPalette.LaserHalfFactor);
    }

    /// <summary>当たった物・候補・被弾の位置を示す破線の輪を描く。</summary>
    /// <remarks>
    /// 輪は記号で、判定の大きさではない。半径を「塗りの四隅までの距離 + 3px、最小7px」にして必ず塗りの外側に出す。固定の半径では拡大したときに塗りの中へ入って判定の大きさに見える。
    /// 確定・推定・候補の違いは<paramref name="alpha"/>（濃さ）で示す。
    /// </remarks>
    /// <param name="hx">塗りの幅の半分（画素）。大きさが分からなければ0。</param>
    private void MarkRing(DrawingContext ctx, BoardPalette theme, int side,
                          double px, double py, double hx, double hy,
                          double alpha = BoardPalette.TrailAFixed)
    {
        LastDrawnRings++;
        double r = Math.Max(BoardPalette.MarkRingMinR,
                            Math.Sqrt(hx * hx + hy * hy) + BoardPalette.MarkRingPad);
        var pen = new Pen(theme.Fade(theme.Side(side), alpha), BoardPalette.MarkRingW)
        { DashStyle = new DashStyle(BoardPalette.MarkRingDash, 0) };
        ctx.DrawEllipse(null, pen, new Point(px, py), r, r);
    }

    /// <summary>そのtickに枠<paramref name="slot"/>にいるExが、ゲームの危険物リストで自機と重なっていたExか。</summary>
    private static bool HazardExAt(
        IReadOnlyList<(int Slot, (int Start, int End)? Span)> hazardEx, int slot, int tick)
    {
        foreach (var (s, span) in hazardEx)
            if (s == slot && (span is not { } sp || (tick >= sp.Start && tick <= sp.End)))
                return true;
        return false;
    }

    /// <summary>そのtickに枠<paramref name="slot"/>にいる物が、ゲームの危険物リストで自機と重なっていた<paramref name="kind"/>（弾・敵・レーザー）か。</summary>
    private static bool HazardTrailHas(
        IReadOnlyList<(int Slot, HitCandidates.HazardMatchKind Kind, (int Start, int End)? Span)> hazardTrail,
        int slot, HitCandidates.HazardMatchKind kind, int i)
    {
        foreach (var (s, k, span) in hazardTrail)
            if (s == slot && k == kind && Occupies(span, i)) return true;
        return false;
    }

    /// <summary>そのtickに枠<paramref name="slot"/>にいる物が、ゲームの危険物リストで自機と重なっていた物ならその種別。違えば<c>null</c>。</summary>
    private static HitCandidates.HazardMatchKind? HazardTrailKindOf(
        IReadOnlyList<(int Slot, HitCandidates.HazardMatchKind Kind, (int Start, int End)? Span)> hazardTrail,
        int slot, int i)
    {
        foreach (var (s, k, span) in hazardTrail)
            if (s == slot && Occupies(span, i)) return k;
        return null;
    }

    /// <summary>tick <paramref name="i"/>が、枠に同じ物がいた区間<paramref name="span"/>の中か。区間が分からなければ<c>true</c>。</summary>
    private static bool Occupies((int Start, int End)? span, int i)
        => span is not { } s || (i >= s.Start && i <= s.End);

    /// <summary>盤の上に文字を描く。<paramref name="maxWidth"/>に入らなければ文字を小さくする。</summary>
    /// <remarks>
    /// <see cref="BoardPalette.BoardFontMinPx"/>まで小さくしても入らなければはみ出したまま描く。途中で切るとそこで終わる文に見えて気づけない。
    /// </remarks>
    /// <param name="y"><paramref name="bottom"/>が<c>false</c>なら文字の上端、<c>true</c>なら下端。</param>
    private static void FitText(DrawingContext ctx, string s, double x, double y, double maxWidth,
                                IBrush brush, bool bottom = false)
    {
        var typeface = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
        FormattedText ft = new(s, System.Globalization.CultureInfo.InvariantCulture,
                               FlowDirection.LeftToRight, typeface, BoardPalette.BoardFontPx, brush);
        for (double px = BoardPalette.BoardFontPx; px >= BoardPalette.BoardFontMinPx; px -= 1)
        {
            ft = new FormattedText(s, System.Globalization.CultureInfo.InvariantCulture,
                                   FlowDirection.LeftToRight, typeface, px, brush);
            if (ft.Width <= maxWidth) break;
        }
        ctx.DrawText(ft, new Point(x, bottom ? y - ft.Height : y));
    }
}
