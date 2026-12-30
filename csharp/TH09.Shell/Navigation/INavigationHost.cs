using TH09.Shell.ViewModels;

namespace TH09.Shell.Navigation;

/// <summary><see cref="NavigationService"/>が切り替える画面。本番の実装は<c>ShellViewModel</c>。</summary>
/// <remarks>
/// タブは作るときに<see cref="NavigationService"/>を必要とし、<c>ShellViewModel</c>は作るときにタブを必要とする。
/// そのため<see cref="NavigationService"/> → タブ → <c>ShellViewModel</c>の順に作り、最後に<see cref="NavigationService.Attach"/>で画面を渡す。
/// </remarks>
internal interface INavigationHost
{
    /// <summary>タブの一覧。画面に並ぶ順。</summary>
    IReadOnlyList<TabViewModelBase> Tabs { get; }

    /// <summary>選ばれているタブ。</summary>
    TabViewModelBase? SelectedTab { get; set; }

    /// <summary>リプレイの詳細のViewModel。すべてのタブで同じ1つを使う。</summary>
    ReplayDetailViewModel Detail { get; }

    /// <summary>リプレイの詳細を表示しているか。表示している間はタブの中身を隠す。</summary>
    bool IsDetailOpen { get; set; }
}
