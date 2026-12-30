using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Record;
using TH09.Shell.Data;
using TH09.Settings;

namespace TH09.Shell.ViewModels;

/// <summary>配信パネルの見た目。設定の<c>stream_mode</c>に保存する。</summary>
/// <remarks>隠す項目は別の鍵なので<see cref="StreamPanelViewModel.HiddenItems"/>で持つ。</remarks>
internal sealed record StreamPanelOptions(
    double Width, double Height, double FontScale, string Background, bool Topmost, bool Borderless)
{
    /// <summary>既定値。</summary>
    public static readonly StreamPanelOptions Default =
        new(StreamModeSettings.Default.Width, StreamModeSettings.Default.Height, StreamModeSettings.Default.FontScale,
            StreamModeSettings.Default.Background, StreamModeSettings.Default.Topmost,
            StreamModeSettings.Default.Borderless);
}

/// <summary>背景色の選択肢1つ。</summary>
internal sealed record StreamPanelBackgroundChoice(string Label, string Hex);

/// <summary>配信パネル（別ウィンドウ）のViewModel。進行中のプレイの表示にSB・PB・Target・WRの比較を足した文を出す。</summary>
/// <remarks>
/// 本文は<see cref="LiveRead"/>が本体DBから作る。ウィンドウがタイマーで<see cref="Refresh"/>を呼んで更新する。
/// ウィンドウは直接操作せず、閉じる・大きさを変える・画面外へ動かすといった要求をイベントで伝える。
/// 見た目と隠す項目は右クリックメニューで変えるたびに保存する。同じ値を設定画面も書く。
/// </remarks>
internal sealed partial class StreamPanelViewModel : ObservableObject
{
    private readonly Action<StreamPanelOptions, IReadOnlyList<string>> _save;
    private readonly Func<IReadOnlyList<string>> _readHidden;

    // Refreshの回数。「Now Playing...」の点の数を決める
    private int _frame;

    // 設定から読んだ値を反映している間はtrue。この間に保存すると、変えていないのにRefreshのたびに設定を書き戻してしまう
    private bool _applyingHidden;

    /// <param name="initial">見た目の初期値。</param>
    /// <param name="save">見た目と隠す項目を保存する関数。</param>
    /// <param name="readHidden">隠す項目を読む関数。<c>null</c>なら4項目とも出す。設定をこのクラスから直接読まないので診断では利用者の設定を使わずに表示できる。</param>
    public StreamPanelViewModel(StreamPanelOptions initial,
                                Action<StreamPanelOptions, IReadOnlyList<string>> save,
                                Func<IReadOnlyList<string>>? readHidden = null)
    {
        _save = save;
        _readHidden = readHidden ?? (static () => []);
        Options = initial;
        ApplyHidden(_readHidden());
        // プロパティの初期化子に書くと表示言語が決まる前に訳されることがある
        Text = L.T(PlayLiveQuery.WaitingText);
    }

    /// <summary>現在の見た目。</summary>
    [ObservableProperty]
    public partial StreamPanelOptions Options { get; set; }

    partial void OnOptionsChanged(StreamPanelOptions value)
    {
        OnPropertyChanged(nameof(BackgroundBrush));
        OnPropertyChanged(nameof(WindowDecorations));
        OnPropertyChanged(nameof(FontSize));
    }

    // StreamPanelWindow.axamlの右クリックメニューも同じ定数を使う
    public const string BlackHex = StreamModeSettings.DefaultBackground;
    public const string NavyHex = "#0d1b2a";
    public const string GreenHex = "#00b140";
    public const string MagentaHex = "#b400ff";

    public static readonly IReadOnlyList<StreamPanelBackgroundChoice> Backgrounds =
    [
        new("黒", BlackHex),
        new("濃紺", NavyHex),
        new("緑（クロマキー）", GreenHex),
        new("マゼンタ（クロマキー）", MagentaHex),
    ];

    // ---- 出す項目（SB・PB・Target・WR） ----

    /// <summary>隠す項目の名前。設定の<c>stream_panel_hidden_items</c>に保存する。空なら4項目とも出す。</summary>
    public IReadOnlyList<string> HiddenItems { get; private set; } = [];

    /// <summary>SBを出すか。PB・Target・WRと合わせて右クリックメニューのチェックに使う。</summary>
    [ObservableProperty]
    public partial bool ShowSb { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowPb { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowTarget { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowWr { get; set; } = true;

    partial void OnShowSbChanged(bool value) => ItemToggled();

    partial void OnShowPbChanged(bool value) => ItemToggled();

    partial void OnShowTargetChanged(bool value) => ItemToggled();

    partial void OnShowWrChanged(bool value) => ItemToggled();

    /// <summary>項目のチェックが変わったら隠す項目を作り直して保存する。</summary>
    private void ItemToggled()
    {
        if (_applyingHidden) return;
        HiddenItems = [.. StreamBests.AllKinds.Where(k => !IsShown(k))];
        _save(Options, HiddenItems);
    }

    private bool IsShown(string kind) =>
        kind == StreamBests.KindSb ? ShowSb
        : kind == StreamBests.KindPb ? ShowPb
        : kind == StreamBests.KindTarget ? ShowTarget
        : ShowWr;

    /// <summary>設定から読んだ隠す項目をチェックに反映する。知らない名前は無視する。設定から消えるのは次にチェックを変えて保存したとき。</summary>
    private void ApplyHidden(IReadOnlyList<string> hidden)
    {
        var visible = new HashSet<string>(StreamBests.Visible(hidden), StringComparer.Ordinal);
        _applyingHidden = true;
        ShowSb = visible.Contains(StreamBests.KindSb);
        ShowPb = visible.Contains(StreamBests.KindPb);
        ShowTarget = visible.Contains(StreamBests.KindTarget);
        ShowWr = visible.Contains(StreamBests.KindWr);
        _applyingHidden = false;
        HiddenItems = [.. StreamBests.AllKinds.Where(k => !visible.Contains(k))];
    }

    public IBrush BackgroundBrush => new SolidColorBrush(Color.Parse(Options.Background));

    public WindowDecorations WindowDecorations
        => Options.Borderless ? WindowDecorations.None : WindowDecorations.Full;

    /// <summary>本文の文字の大きさ。</summary>
    public double FontSize => 12.0 * Options.FontScale;

    /// <summary>本文。等幅フォントで出す。</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = "";

    /// <summary>本体DBを読めなかった理由。待機中と区別できるように本文とは別に出す。</summary>
    [ObservableProperty]
    public partial string? StatusText { get; set; }

    /// <summary>右クリックで変えた内容を保存できなかった理由。次に保存できたら消える。</summary>
    [ObservableProperty]
    public partial string? SaveError { get; set; }

    /// <summary>本文の上に出すエラーの文。</summary>
    public string BandText => string.Join("\n", new[] { SaveError, StatusText }.Where(t => !string.IsNullOrEmpty(t)));

    public bool HasBand => BandText.Length > 0;

    partial void OnStatusTextChanged(string? value) => BandChanged();

    partial void OnSaveErrorChanged(string? value) => BandChanged();

    private void BandChanged()
    {
        OnPropertyChanged(nameof(BandText));
        OnPropertyChanged(nameof(HasBand));
    }

    // ---- 大きさと位置 ----

    /// <summary>位置を保存する<c>[ui.stream]</c>の名前。大きさは<c>stream_mode</c>に保存する。</summary>
    public const string PlacementSection = "stream";

    /// <summary>前回閉じたときの位置。保存していないか画面の外にあるなら<c>null</c>。</summary>
    public PixelPoint? SavedPosition(IReadOnlyList<PixelRect> screens)
    {
        var map = UiSettings.Load(PlacementSection);
        if (!map.TryGetValue("x", out var xs) || !map.TryGetValue("y", out var ys)) return null;
        if (!int.TryParse(xs, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var x)
            || !int.TryParse(ys, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var y))
            return null;
        // タイトルバーをつかんで動かせるように、左上から少し内側の点が画面の中にあるときだけ使う
        var grip = new PixelPoint(x + 40, y + 10);
        return screens.Any(s => s.Contains(grip)) ? new PixelPoint(x, y) : null;
    }

    /// <summary>閉じるときの大きさと位置を保存する。</summary>
    public void RememberPlacement(double width, double height, PixelPoint position)
    {
        // 診断や自己検査で利用者の設定を書き換えない
        if ((TestLaunchGuard.Active || LogSource.SuppressFileWrites) && !AppSettingsSource.HasRedirected) return;
        var next = Options with { Width = Math.Round(width), Height = Math.Round(height) };
        if (next.Width != Math.Round(Options.Width) || next.Height != Math.Round(Options.Height)) Update(next);
        UiSettings.Save(PlacementSection, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["x"] = position.X.ToString(CultureInfo.InvariantCulture),
            ["y"] = position.Y.ToString(CultureInfo.InvariantCulture),
        });
    }

    /// <summary>左ボタンを押したときにウィンドウを動かすか。</summary>
    /// <remarks>本文の<c>SelectableTextBlock</c>は文字を選択するために押下を処理済みにする。枠なしではタイトルバーがないので本文の上からも動かせるようにする。</remarks>
    /// <param name="handled">押下が子のコントロールで処理済みか。</param>
    /// <param name="onText">押した場所が本文の上か。</param>
    public bool DragsWindow(bool handled, bool onText) => !handled || (onText && Options.Borderless);

    /// <summary>ウィンドウを閉じる要求。</summary>
    public event Action? CloseRequested;

    /// <summary>ウィンドウの幅と高さを変える要求。背景色や文字の大きさを変えただけで手で広げた大きさが戻らないように、大きさが変わるときだけ発生させる。</summary>
    public event Action<double, double>? ResizeRequested;

    /// <summary>ウィンドウを画面の外へ動かす要求。</summary>
    /// <remarks>
    /// 画面に出さずにOBSのウィンドウキャプチャで撮るために使う。最小化や透明化をするとキャプチャに映らない。
    /// 画面の外に出したことは保存しない。保存すると次の起動でウィンドウが見つからなくなる。
    /// </remarks>
    public event Action? HideOffscreenRequested;

    /// <summary>画面の外へ動かしたウィンドウを元の位置へ戻す要求。</summary>
    public event Action? RestoreOnscreenRequested;

    [RelayCommand]
    private void HideOffscreen() => HideOffscreenRequested?.Invoke();

    [RelayCommand]
    private void ShowOnscreen() => RestoreOnscreenRequested?.Invoke();

    /// <summary>大きさを既定値に戻すメニューの文字。</summary>
    public string ResetSizeLabel =>
        L.T("サイズ初期化（{0}x{1}）", (int)StreamPanelOptions.Default.Width,
            (int)StreamPanelOptions.Default.Height);

    /// <summary>本体DBを読み直して本文を更新する。</summary>
    public void Refresh()
    {
        _frame++;
        // 設定画面で変えた隠す項目もここで反映する
        ApplyHidden(_readHidden());
        var read = LiveRead.Load(_frame % 4, narrow: true,
                                 blockLookup: sid => LiveRead.Blocks(sid, HiddenItems, narrow: true));
        StatusText = read.Error;
        if (read.Progress is { } progress) Text = progress.Text;
        else if (read.NoDb) Text = "";
    }

    [RelayCommand]
    private void SetBackground(string hex) => Update(Options with { Background = hex });

    /// <summary>文字の倍率の下限。設定画面の入力の検証でも使う。</summary>
    public const double MinFontScale = 0.6;

    public const double MaxFontScale = 3.0;

    /// <summary>右クリックメニューで1回に変える倍率。掛け算にすると大きいほど変化が広がるので足し引きにする。</summary>
    public const double FontScaleStep = 0.1;

    private static double ClampScale(double v)
        => Math.Max(MinFontScale, Math.Min(MaxFontScale, v));

    /// <summary>倍率を<paramref name="step"/>だけ変える。</summary>
    /// <remarks>
    /// 足した後に丸めないと<c>1.6000000000000001</c>のような値が設定に書かれる。
    /// .NET 11からは<c>double</c>を<c>decimal</c>に変換すると元の2進数の値の桁がすべて残る。そのため丸めの代わりにはならない。
    /// </remarks>
    private static double Shift(double v, double step)
    {
        var cur = ClampScale(double.IsFinite(v) ? v : StreamPanelOptions.Default.FontScale);
        return ClampScale(Math.Round(cur + step, 10));
    }

    [RelayCommand]
    private void EnlargeFont()
        => Update(Options with { FontScale = Shift(Options.FontScale, FontScaleStep) });

    [RelayCommand]
    private void ShrinkFont()
        => Update(Options with { FontScale = Shift(Options.FontScale, -FontScaleStep) });

    [RelayCommand]
    private void ToggleTopmost() => Update(Options with { Topmost = !Options.Topmost });

    [RelayCommand]
    private void ToggleBorderless() => Update(Options with { Borderless = !Options.Borderless });

    [RelayCommand]
    private void ResetSize()
    {
        var next = Options with
        {
            Width = StreamPanelOptions.Default.Width,
            Height = StreamPanelOptions.Default.Height,
        };
        Update(next);
        ResizeRequested?.Invoke(next.Width, next.Height);
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();

    /// <summary>設定画面で保存された見た目を反映する。</summary>
    /// <remarks>保存済みの値なので保存はしない。大きさは変わったときだけウィンドウに伝え、手で変えた大きさを残す。</remarks>
    internal void ApplyOptions(StreamPanelOptions next)
    {
        var resize = next.Width != Options.Width || next.Height != Options.Height;
        Options = next;
        if (resize) ResizeRequested?.Invoke(next.Width, next.Height);
    }

    private void Update(StreamPanelOptions next)
    {
        Options = next;
        _save(next, HiddenItems);
    }
}
