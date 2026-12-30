namespace TH09.Shell.Views;

/// <summary>画面の部品の寸法とそこから計算するウィンドウの大きさの下限。</summary>
/// <remarks>
/// 幅の下限はいちばん幅の広い被弾窓の画面（左の欄・盤面・右の欄の3列）で決まる。
/// 数値の一部はaxamlにも書いてあるので変えるときは両方を直す。
/// </remarks>
internal static class ShellLayout
{
    // 被弾窓の3列（HitWindowView.axamlのBody）

    /// <summary>左の欄の幅。</summary>
    public const double HitLeftWidth = 436;

    /// <summary>右の欄の幅の下限。</summary>
    public const double HitRightMinWidth = 340;

    /// <summary>盤面と右の欄の間の余白。</summary>
    public const double HitRightGap = 20;

    /// <summary>左の欄と盤面の間の余白。</summary>
    public const double HitLeftGap = HitRightGap;

    /// <summary>盤面の列の余白。</summary>
    public static Avalonia.Thickness BoardLeftMargin => new(HitLeftGap, 0, 0, 0);

    /// <summary>3列の外側の左右の余白の合計。</summary>
    public const double HitBodySideMargin = 18 * 2;

    // 盤面。
    // 1サイド表示では横にスクロールできず、入らない分が切れる。そのため幅の下限は既定の倍率で計算する。
    // 縦はスクロールできるので高さの下限は最小の倍率で計算する（既定の倍率だと縦768の画面にウィンドウが入らない）。

    /// <summary>既定の倍率での盤面の幅。</summary>
    public static double HitBoardDefaultWidth =>
        ViewModels.HitWindowViewModel.BoardWidthAt(ViewModels.HitWindowOptions.ZoomDefault);

    /// <summary>最小の倍率での盤面の高さ。</summary>
    public static double HitBoardMinHeight =>
        ViewModels.HitWindowViewModel.BoardHeightAt(ViewModels.HitWindowOptions.ZoomMin);

    // 上段のボタン列（監視・配信パネル … 走査・設定）。ボタンが切れないように必要な幅をウィンドウの下限に入れる

    /// <summary>上段の左右の余白の合計。</summary>
    public const double DriveBarSideMargin = 10 * 2;

    /// <summary>ボタンの間隔。</summary>
    public const double DriveButtonGap = 8;

    /// <summary>「監視」の幅。いちばん長い「監視: 自動」が入る。</summary>
    public const double DriveMonitorWidth = 128;

    /// <summary>「走査」の幅。</summary>
    public const double DriveScanWidth = 76;

    /// <summary>「リロード」のボタンの幅。</summary>
    public const double DriveReloadWidth = 100;

    /// <summary>「設定」の幅。</summary>
    public const double DriveSettingsWidth = 76;

    /// <summary>「配信パネル」の幅。</summary>
    public const double DriveStreamWidth = 168;

    /// <summary>左の2つのボタンと右の2つのボタンの間の最小の間隔。間に出す文がないときも左右のボタンをくっつけない。</summary>
    public const double DriveButtonGroupGap = 16;

    /// <summary>上段のボタン列に必要な幅。</summary>
    /// <remarks>走査中の表示と直前の結果の文は数えない（結果の文は幅が足りなければ省略される）。</remarks>
    public static double DriveBarButtonsWidth =>
        DriveBarSideMargin + DriveMonitorWidth + DriveStreamWidth
        + DriveReloadWidth + DriveScanWidth + DriveSettingsWidth + DriveButtonGap * 3 + DriveButtonGroupGap;


    /// <summary>走査の画面の幅。左の項目と右の注意書きが並ぶ幅で、<see cref="MainMinWidth"/>以下にする。</summary>
    public const double ScanFormWidth = 1240;

    /// <summary>走査の画面の右に出す注意書きの幅。</summary>
    public const double ScanNoticeWidth = 280;

    /// <summary>縦のスクロールバーの幅（Avaloniaの既定）。</summary>
    public const double ScrollBarWidth = 18;

    /// <summary>被弾窓の3列が既定の倍率で並ぶ幅。</summary>
    public static double HitBodyMinWidth =>
        HitBodySideMargin + HitLeftWidth + HitLeftGap + HitBoardDefaultWidth
        + HitRightGap + HitRightMinWidth + ScrollBarWidth;

    /// <summary>ウィンドウの幅の下限。被弾窓の3列と上段のボタン列の広い方。</summary>
    public static double MainMinWidth => Math.Max(HitBodyMinWidth, DriveBarButtonsWidth);

    /// <summary>ウィンドウの高さの下限。部品が重ならない高さで、入らない分は縦にスクロールする。</summary>
    public static double MainMinHeight => HitBoardMinHeight + HitChromeHeight;

    /// <summary>盤面以外に必要な高さ（ヘッダー・ゲージ・タブの見出し・ウィンドウの枠）。</summary>
    public const double HitChromeHeight = 260;
}
