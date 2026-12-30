using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using TH09.Shell.ViewModels;

namespace TH09.Shell.Views;

/// <summary>配信パネルのウィンドウ。開閉は<see cref="MainWindow"/>が行う。</summary>
/// <remarks>開いている間は表示を一定の間隔で更新し、閉じるときに大きさと位置を保存する。</remarks>
internal partial class StreamPanelWindow : Window
{
    /// <summary>表示を更新する間隔（ミリ秒）。</summary>
    private const int RefreshMs = 250;

    private readonly DispatcherTimer _timer;
    private StreamPanelViewModel? _vm;

    // 画面の外へ隠すときの位置。最小化や透明化ではOBSのウィンドウキャプチャに映らなくなるので位置だけを移す
    private static readonly PixelPoint OffscreenPosition = new(-32000, -32000);
    private PixelPoint? _restorePosition;

    /// <summary>画面の外に隠しているかどうか。</summary>
    public bool IsOffscreen => _restorePosition is not null;

    /// <summary>ウィンドウの移動を始める処理。画面を出さない検査では差し替える。</summary>
    internal Action<PointerPressedEventArgs> StartMoveDrag { get; set; }

    public StreamPanelWindow()
    {
        StartMoveDrag = BeginMoveDrag;
        InitializeComponent();
        DataContextChanged += (_, _) => Attach();
        // Escapeを子が先に処理しないようにTunnelで受ける
        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);
        // 本文が処理済みにした押下も受ける。ウィンドウを動かすかはDragsWindowが決める
        this.FindControl<Border>("DragSurface")!
            .AddHandler(PointerPressedEvent, OnDragSurfacePressed, handledEventsToo: true);
        Closing += (_, _) => Remember();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(RefreshMs) };
        _timer.Tick += (_, _) => Refresh();
        Opened += (_, _) =>
        {
            Refresh();
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void Refresh() => (DataContext as StreamPanelViewModel)?.Refresh();

    private void Attach()
    {
        if (_vm is not null)
        {
            _vm.CloseRequested -= Close;
            _vm.ResizeRequested -= OnResizeRequested;
            _vm.HideOffscreenRequested -= OnHideOffscreenRequested;
            _vm.RestoreOnscreenRequested -= OnRestoreOnscreenRequested;
        }
        _vm = DataContext as StreamPanelViewModel;
        if (_vm is null) return;
        _vm.CloseRequested += Close;
        _vm.ResizeRequested += OnResizeRequested;
        _vm.HideOffscreenRequested += OnHideOffscreenRequested;
        _vm.RestoreOnscreenRequested += OnRestoreOnscreenRequested;
        // 大きさは開くときに1度だけ設定する。設定を変えるたびに行うと利用者が変えた大きさが戻ってしまう
        Width = _vm.Options.Width;
        Height = _vm.Options.Height;
        if (_vm.SavedPosition([.. Screens.All.Select(s => s.Bounds)]) is { } saved)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = saved;
        }
    }

    /// <summary>大きさと位置を保存する。画面の外に隠しているときは隠す前の位置を保存する。</summary>
    private void Remember()
    {
        if (_vm is null || WindowState != WindowState.Normal) return;
        _vm.RememberPlacement(ClientSize.Width, ClientSize.Height, _restorePosition ?? Position);
    }

    private void OnResizeRequested(double width, double height)
    {
        Width = width;
        Height = height;
    }

    private void OnHideOffscreenRequested()
    {
        if (_restorePosition is not null) return;
        _restorePosition = Position;
        Position = OffscreenPosition;
    }

    private void OnRestoreOnscreenRequested() => RestoreOnscreen();

    /// <summary>画面の外に隠したウィンドウを元の位置へ戻す。</summary>
    public void RestoreOnscreen()
    {
        if (_restorePosition is not PixelPoint p) return;
        Position = p;
        _restorePosition = null;
    }

    private void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || DataContext is not StreamPanelViewModel vm) return;
        vm.CloseCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>左ボタンのドラッグでウィンドウを動かす。</summary>
    private void OnDragSurfacePressed(object? sender, PointerPressedEventArgs e)
    {
        if (_vm is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (_vm.DragsWindow(e.Handled, e.Source is SelectableTextBlock)) StartMoveDrag(e);
    }
}
