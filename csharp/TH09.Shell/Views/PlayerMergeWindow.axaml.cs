using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using TH09.Shell.ViewModels;

namespace TH09.Shell.Views;

/// <summary>同じ人の別の名前を1つにまとめるウィンドウ。閉じたときの結果は保存できたかどうか。</summary>
internal partial class PlayerMergeWindow : Window
{
    public PlayerMergeWindow() => AvaloniaXamlLoader.Load(this);

    public static Task<bool> AskAsync(Window owner, PlayerMergeViewModel vm)
        => new PlayerMergeWindow { DataContext = vm }.ShowDialog<bool>(owner);

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        // 保存できないときは理由を出してウィンドウを開いたままにする
        if (DataContext is PlayerMergeViewModel vm && vm.TrySave()) Close(true);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
}
