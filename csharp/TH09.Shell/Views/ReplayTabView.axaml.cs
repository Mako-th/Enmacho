using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using TH09.Shell.Data;
using TH09.Shell.ViewModels;

namespace TH09.Shell.Views;

/// <summary>「リプレイ」タブのView。</summary>
/// <remarks>
/// 絞り込み・並べ替え・詳細を開く判断は<see cref="ViewModels.ReplayTabViewModel"/>が持つ。
/// ここではマウスを押したときの状態をViewModelへ渡し、右クリックのメニューからフォルダを開く。
/// </remarks>
internal partial class ReplayTabView : UserControl
{
    public ReplayTabView()
    {
        InitializeComponent();
        ListAnchor.Attach(this.FindControl<ListBox>("RowsList")!, row => (row as ReplayListRow)?.ReplayId);
        // 行のListBoxItemが先に処理すると選択が変わった後にしか届かないのでTunnelで受ける
        AddHandler(PointerPressedEvent, OnPointerPressedTunnel, RoutingStrategies.Tunnel);
        // 離したときに戻さないと次に普通に選んでも詳細が開かない。子が処理済みにしても届くようにTunnelで受ける
        AddHandler(PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel);
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void OnPointerPressedTunnel(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not ReplayTabViewModel vm) return;
        var props = e.GetCurrentPoint(this).Properties;
        vm.ContextHeld = props.IsRightButtonPressed;
        // 行の左端のチェックを押しても行が選択されるので詳細を開かないようにViewModelへ知らせる
        vm.CheckHeld = props.IsLeftButtonPressed && IsOnCheckBox(e.Source);
    }

    private static bool IsOnCheckBox(object? source)
        => source is Visual v && (v is CheckBox || v.FindAncestorOfType<CheckBox>() is not null);

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (DataContext is ReplayTabViewModel vm)
        {
            vm.ContextHeld = false;
            vm.CheckHeld = false;
        }
    }

    /// <summary>右クリックのメニュー「エクスプローラーで表示」。</summary>
    /// <remarks>
    /// 置き場所が2か所以上あるときは子項目のClickも親へ伝わってここに届く。
    /// 押した項目の<c>DataContext</c>が<see cref="RevealChoice"/>なら選んだ置き場所を開く。
    /// </remarks>
    private async void OnRevealReplayRow(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ReplayTabViewModel vm) return;
        var chosen = e.Source is Control { DataContext: RevealChoice choice } ? choice.Directory : null;
        // 開けないときはRevealDirectoryが理由を画面に出してnullを返す
        await FolderOpener.RevealAsync(TopLevel.GetTopLevel(this), vm.RevealDirectory(vm.ContextRow, chosen));
    }
}
