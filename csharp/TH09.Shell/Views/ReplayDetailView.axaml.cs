using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using TH09.Shell.Data;
using TH09.Shell.ViewModels;

namespace TH09.Shell.Views;

/// <summary>各タブに共通の「リプレイ詳細」のView。</summary>
/// <remarks>
/// 開くフォルダは<see cref="ReplayDetailViewModel.RevealDirectory"/>が決める。
/// ここでは押された行を調べて<see cref="FolderOpener"/>へ渡す。
/// </remarks>
internal partial class ReplayDetailView : UserControl
{
    // 右クリックした行。右クリックでは選択が変わらないので押したときに覚える
    private ReplayFileRow? _contextFile;

    public ReplayDetailView()
    {
        InitializeComponent();
        // ListBoxItemが先に処理するとメニューが出た後にしか届かないのでTunnelで受ける
        AddHandler(PointerPressedEvent, OnPointerPressedTunnel, RoutingStrategies.Tunnel);
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void OnPointerPressedTunnel(object? sender, PointerPressedEventArgs e)
    {
        // 一覧は1回目の押下で詳細を開くのでダブルクリックの2回目がここに届く。ラウンド表が受けると被弾窓まで開くので無視する
        if (e.ClickCount >= 2 && IsInRoundTable(e.Source))
        {
            e.Handled = true;
            return;
        }
        if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return;
        _contextFile = RowUnder(e.Source);
    }

    /// <summary>右クリックのメニュー「エクスプローラーで表示」。</summary>
    private async void OnRevealFileRow(object? sender, RoutedEventArgs e) => await Reveal(_contextFile);

    /// <summary>ファイルの行のダブルクリック。</summary>
    private async void OnFileRowDoubleTapped(object? sender, TappedEventArgs e)
        => await Reveal(RowUnder(e.Source));

    private async Task Reveal(ReplayFileRow? row)
    {
        if (DataContext is not ReplayDetailViewModel vm) return;
        // 開けないときはRevealDirectoryが理由を画面に出してnullを返す
        await FolderOpener.RevealAsync(TopLevel.GetTopLevel(this), vm.RevealDirectory(row));
    }

    /// <summary>押した場所がラウンド表の中かどうか。</summary>
    private static bool IsInRoundTable(object? source)
    {
        for (var c = source as Visual; c is not null; c = c.GetVisualParent())
            if (c is ListBox { Name: "RowsList" }) return true;
        return false;
    }

    /// <summary>押した場所のファイルの行。ファイルの行でなければ<c>null</c>。</summary>
    private static ReplayFileRow? RowUnder(object? source)
    {
        if (source is not Visual v) return null;
        for (var c = v; c is not null; c = c.GetVisualParent())
            if (c is ListBoxItem item) return item.DataContext as ReplayFileRow;
        return null;
    }
}
