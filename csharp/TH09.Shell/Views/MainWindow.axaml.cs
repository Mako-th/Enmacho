using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Rendering;
using Avalonia.VisualTree;
using TH09.Shell.Data;
using TH09.Shell.ViewModels;

namespace TH09.Shell.Views;

/// <summary>アプリ本体のウィンドウ。タブ・共通の詳細・上段の操作と配信パネルの開閉を持つ。</summary>
internal partial class MainWindow : Window
{
    private ShellViewModel? _shell;
    private StreamPanelWindow? _streamPanel;

    public MainWindow()
    {
        InitializeComponent();
        // マウスの「戻る」「進む」を一覧などの子が先に処理しないようにTunnelで受ける
        AddHandler(PointerPressedEvent, OnPointerPressedTunnel, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) => AttachStreamPanel();
        Closed += (_, _) => _streamPanel?.Close();
        Closing += OnClosing;
    }

    // 終了の確認を出している間はtrue
    private bool _askingClose;

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (DataContext is not ShellViewModel shell || !AsksBeforeClose(e.IsProgrammatic, e.CloseReason)) return;
        if (shell.Drive.CloseConfirmText is not { } message) return;
        e.Cancel = true;
        if (_askingClose) return;
        _askingClose = true;
        _ = AskThenCloseAsync(message);
    }

    /// <summary>終了の確認が要るかどうか。利用者が閉じたときだけ聞き、自動更新の再起動とOSの終了は止めない。</summary>
    internal static bool AsksBeforeClose(bool programmatic, WindowCloseReason reason)
        => !programmatic && reason == WindowCloseReason.WindowClosing;

    private async Task AskThenCloseAsync(string message)
    {
        bool yes;
        try
        {
            yes = await BuildCloseConfirm(message).ShowDialog<bool>(this);
        }
        catch (Exception ex)
        {
            // 確認を出せないときは閉じる（閉じられなくなるのを防ぐ）
            Data.LogSource.Warn("起動", "終了の確認を出せませんでした: " + Data.LogSource.Describe(ex));
            yes = true;
        }
        _askingClose = false;
        if (yes) Close();
    }

    /// <summary>終了の確認のウィンドウを作る。表示は呼び出し側が行う。</summary>
    internal static Window BuildCloseConfirm(string message)
    {
        var dialog = new Window
        {
            Title = L.T("幻想閻魔帳"),
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            CanMinimize = false,
            CanMaximize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var yes = new Button { Name = "CloseConfirmYes", Content = L.T("はい"), MinWidth = 80 };
        // 誤って閉じないようにEnterも「いいえ」にする
        var no = new Button { Name = "CloseConfirmNo", Content = L.T("いいえ"), MinWidth = 80, IsDefault = true, IsCancel = true };
        yes.Click += (_, _) => dialog.Close(true);
        no.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 20,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Spacing = 10,
                    Children = { yes, no },
                },
            },
        };
        return dialog;
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    /// <summary><see cref="ShellViewModel.IsStreamPanelOpen"/>の変化を受けて配信パネルを開閉する。</summary>
    private void AttachStreamPanel()
    {
        if (_shell is not null) _shell.PropertyChanged -= OnShellPropertyChanged;
        _shell = DataContext as ShellViewModel;
        if (_shell is null) return;
        _shell.PropertyChanged += OnShellPropertyChanged;
    }

    /// <remarks>
    /// 配信パネルが画面の外にある間は右クリックのメニューを出せず、戻せるのは上段のボタンだけになる。
    /// そのため画面の外にあるときに押されたら閉じずに画面の中へ戻す。
    /// </remarks>
    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ShellViewModel.IsStreamPanelOpen) || _shell is null) return;
        if (_shell.IsStreamPanelOpen) { OpenStreamPanel(_shell); return; }
        if (_streamPanel is { IsOffscreen: true } offscreen)
        {
            offscreen.RestoreOnscreen();
            _shell.IsStreamPanelOpen = true;
            return;
        }
        _streamPanel?.Close();
    }

    private void OpenStreamPanel(ShellViewModel shell)
    {
        if (_streamPanel is not null) return;  // もう開いている
        var window = new StreamPanelWindow { DataContext = shell.StreamPanel };
        // ゲームからフォーカスを奪わない。ownerも付けない（付けると本体を最小化したときに一緒に隠れる）
        window.ShowActivated = false;
        window.Closed += (_, _) =>
        {
            _streamPanel = null;
            shell.IsStreamPanelOpen = false;
        };
        _streamPanel = window;
        window.Show();
    }

    private void OnPointerPressedTunnel(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not ShellViewModel shell) return;
        var p = e.GetCurrentPoint(this).Properties;
        if (p.IsXButton1Pressed) { shell.NavigateBack(); e.Handled = true; }
        else if (p.IsXButton2Pressed) { shell.NavigateForward(); e.Handled = true; }
    }

    private void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        // F10 / F11 / F12は描画の遅さを調べる機能で開発者版だけにある。
        // F10: フレーム数などの表示を切り替える。フレーム数が足りていてもカクつくなら原因は描画でなく再生の進め方にある
        if (BuildInfo.IsDev && e.Key == Key.F10)
        {
            // 表示なし → フレーム数 → 描画とレイアウトの時間のグラフ → 描き直した範囲
            RendererDiagnostics.DebugOverlays = RendererDiagnostics.DebugOverlays switch
            {
                RendererDebugOverlays.None => RendererDebugOverlays.Fps,
                RendererDebugOverlays.Fps => RendererDebugOverlays.Fps
                                             | RendererDebugOverlays.RenderTimeGraph
                                             | RendererDebugOverlays.LayoutTimeGraph,
                RendererDebugOverlays.Fps | RendererDebugOverlays.RenderTimeGraph
                    | RendererDebugOverlays.LayoutTimeGraph
                    => RendererDebugOverlays.Fps | RendererDebugOverlays.DirtyRects,
                _ => RendererDebugOverlays.None,
            };
            e.Handled = true;
            return;
        }
        // F11: 盤面、F12: ゲージとシークバーの下のグラフの表示を切り替える（どれの描画が遅いかを調べる）
        if (BuildInfo.IsDev && e.Key is Key.F11 or Key.F12)
        {
            var names = e.Key == Key.F11
                ? new[] { "Board" }
                : ["Gauge", "StripTicks", "StripStrips"];
            int hit = 0;
            foreach (var c in this.GetVisualDescendants().OfType<Control>())
                if (Array.IndexOf(names, c.Name) >= 0) { c.IsVisible = !c.IsVisible; hit++; }
            e.Handled = hit > 0;
            return;
        }
        if (DataContext is not ShellViewModel shell) return;
        // 監視のオン / オフ。このウィンドウが前面にあるときだけ使える
        if (e.Key == DriveControlViewModel.MonitorToggleKey)
        {
            shell.Drive.ToggleMonitorCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Alt)) return;
        if (e.Key == Key.Left) { shell.NavigateBack(); e.Handled = true; }
        else if (e.Key == Key.Right) { shell.NavigateForward(); e.Handled = true; }
    }

    /// <summary>走査の対象のフォルダを追加する。</summary>
    private async void OnAddScanDirectory(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel shell) return;
        shell.Drive.Scan.FolderPickError = "";
        foreach (var path in await PickFoldersAsync(L.T("走査対象フォルダ"), multiple: true))
            shell.Drive.Scan.AddDirectory(path);
    }

    /// <summary>OSのフォルダ選択を開く。ローカルのパスで表せない場所はnullで返す。</summary>
    private async Task<IReadOnlyList<string?>> PickFoldersAsync(string title, bool multiple)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return [];
        try
        {
            var picked = await top.StorageProvider.OpenFolderPickerAsync(
                new FolderPickerOpenOptions { Title = title, AllowMultiple = multiple });
            return picked.Select(folder => folder.TryGetLocalPath()).ToList();
        }
        catch (Exception ex)
        {
            Data.LogSource.Error("起動", "フォルダを選べませんでした: " + ex.Message);
            return [];
        }
    }

    /// <summary>設定の画面でフォルダを選ぶ。ローカルのパスで表せない場所は保存の結果の行で知らせる。</summary>
    private async Task PickSettingsFoldersAsync(ShellViewModel shell, string title, bool multiple,
                                                Action<string> add)
    {
        foreach (var path in await PickFoldersAsync(title, multiple))
        {
            if (path is null)
                shell.Drive.Settings.SaveResultText = L.T(ScanSettingsViewModel.UnusableFolderMessage);
            else add(path);
        }
    }

    /// <summary>走査の終了の画面の「ログのフォルダを開く」。</summary>
    private async void OnOpenLogFolder(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel shell) return;
        await FolderOpener.RevealAsync(TopLevel.GetTopLevel(this), shell.Drive.ScanEndLogFolder);
    }

    /// <summary>走査の終了の画面の「バックアップのフォルダを開く」。</summary>
    private async void OnOpenScanEndBackup(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel shell) return;
        await FolderOpener.RevealAsync(TopLevel.GetTopLevel(this), shell.Drive.ScanEndBackupFolder);
    }

    /// <summary>設定の「ゲームフォルダ」を選ぶ。</summary>
    private async void OnPickGameDir(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel shell) return;
        await PickSettingsFoldersAsync(shell, L.T("ゲームフォルダ（th09.exeのあるフォルダ）"), multiple: false,
                                       shell.Drive.Settings.SetGameDir);
    }

    /// <summary>設定の「追加リプレイの監視フォルダ」を追加する。</summary>
    private async void OnAddExtraReplayDir(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel shell) return;
        await PickSettingsFoldersAsync(shell, L.T("追加リプレイの監視フォルダ"), multiple: true,
                                       shell.Drive.Settings.AddExtraReplayDir);
    }

    /// <summary>設定の「自分のリプレイフォルダ」を追加する。</summary>
    private async void OnAddOwnReplayDir(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel shell) return;
        await PickSettingsFoldersAsync(shell, L.T("自分のリプレイフォルダ"), multiple: true,
                                       shell.Drive.Settings.AddOwnReplayDir);
    }

    /// <summary>いまの画面をPNGにする。</summary>
    /// <remarks>配布するexe（NativeAOT）でもタブとバインディングが動いているかを画像で検証するのに使う。</remarks>
    public byte[] CapturePng()
    {
        var size = new PixelSize(Math.Max(1, (int)Bounds.Width), Math.Max(1, (int)Bounds.Height));
        using var target = new RenderTargetBitmap(size, new Vector(96, 96));
        target.Render(this);
        using var ms = new MemoryStream();
        target.Save(ms, new PngBitmapEncoderOptions());
        return ms.ToArray();
    }
}
