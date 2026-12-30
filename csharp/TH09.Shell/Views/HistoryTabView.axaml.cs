using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TH09.Shell.Data;
using TH09.Shell.ViewModels;

namespace TH09.Shell.Views;

/// <summary>「履歴」タブのView。</summary>
/// <remarks>
/// 並べ替えと絞り込みは<see cref="ViewModels.HistoryTabViewModel"/>が持つ。
/// ここではマウスを押したときの修飾キーと右ボタンの状態をViewModelへ渡し、一定の間隔で一覧を更新する。
/// </remarks>
internal partial class HistoryTabView : UserControl
{
    /// <summary>一覧を自動更新する間隔（ミリ秒）。</summary>
    private const int AutoRefreshMs = 2000;

    private readonly DispatcherTimer _autoRefreshTimer;

    public HistoryTabView()
    {
        InitializeComponent();
        ListAnchor.Attach(this.FindControl<ListBox>("RowsList")!, row => (row as HistoryRow)?.SessionId);
        // 行のListBoxItemが先に処理すると選択が変わった後にしか届かないのでTunnelで受ける
        AddHandler(PointerPressedEvent, OnPointerPressedTunnel, RoutingStrategies.Tunnel);
        // 離したときに戻さないと次に普通に選んでも詳細が開かない
        AddHandler(PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel);

        _autoRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(AutoRefreshMs) };
        _autoRefreshTimer.Tick += (_, _) =>
        {
            // ほかのタブや詳細を表示している間はDBを読まない
            if (!IsEffectivelyVisible) return;
            (DataContext as HistoryTabViewModel)?.AutoRefresh();
        };
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _autoRefreshTimer.Start();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        _autoRefreshTimer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnPointerPressedTunnel(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not HistoryTabViewModel vm) return;
        var p = e.GetCurrentPoint(this).Properties;
        // 右クリックでは詳細を開かない（メニューが出る前に画面が変わるため）
        var right = p.IsRightButtonPressed;
        vm.ModifierHeld = right
                          || e.KeyModifiers.HasFlag(KeyModifiers.Control)
                          || e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        // 選択していない行の右クリックはその1行だけを選ぶ。選択済みの行なら複数選択を保つ
        if (right && RowUnder(e.Source) is HistoryRow row) vm.EnsureSelected(row);
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (DataContext is HistoryTabViewModel vm) vm.ModifierHeld = false;
    }

    /// <summary>押した場所の行。行の外なら<c>null</c>。</summary>
    private static HistoryRow? RowUnder(object? source)
    {
        if (source is not Visual v) return null;
        for (var c = v; c is not null; c = c.GetVisualParent())
            if (c is ListBoxItem item) return item.DataContext as HistoryRow;
        return null;
    }
}
