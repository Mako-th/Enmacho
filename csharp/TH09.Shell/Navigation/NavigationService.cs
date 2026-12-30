using CommunityToolkit.Mvvm.ComponentModel;
using TH09.Shell.ViewModels;

namespace TH09.Shell.Navigation;

/// <summary><see cref="INavigationService"/>の実装。アプリに1つだけ作る。</summary>
/// <remarks>移動するたびに移動前の画面を積み、戻る・進むで積んだ画面に戻す。</remarks>
internal sealed class NavigationService : ObservableObject, INavigationService
{
    /// <summary>ある時点で表示していた画面。</summary>
    /// <param name="Tab">選ばれていたタブ。</param>
    /// <param name="DetailRequest">リプレイの詳細を開いていたときの内容。開いていなければ<c>null</c>。</param>
    private readonly record struct Place(ShellTab? Tab, ReplayDetailRequest? DetailRequest);

    private readonly Stack<Place> _back = new();

    // 戻ったときに、戻る前の画面を積む。別の画面へ新しく移ったら空にする（ブラウザと同じ）
    private readonly Stack<Place> _forward = new();

    private INavigationHost? _host;
    private bool _canGoBack;
    private bool _canGoForward;

    /// <summary>切り替える画面を渡す。<c>ShellViewModel</c>を作った直後に1回だけ呼ぶ。呼ぶ前に移動すると例外になる。</summary>
    public void Attach(INavigationHost host) => _host = host;

    public bool CanGoBack
    {
        get => _canGoBack;
        private set => SetProperty(ref _canGoBack, value);
    }

    public bool CanGoForward
    {
        get => _canGoForward;
        private set => SetProperty(ref _canGoForward, value);
    }

    private void Sync()
    {
        CanGoBack = _back.Count > 0;
        CanGoForward = _forward.Count > 0;
    }

    public void OpenReplayDetail(ReplayDetailRequest request)
    {
        var host = Host();
        _back.Push(Snapshot(host));
        _forward.Clear();
        host.Detail.Show(request);
        host.IsDetailOpen = true;
        Sync();
    }

    public void ShowTab(ShellTab tab)
    {
        var host = Host();
        var target = host.Tabs.FirstOrDefault(t => t.Key == tab)
                     // タブの登録を忘れたときに例外にする。押しても切り替わらないだけでは原因が分かりにくい
                     ?? throw new InvalidOperationException("タブ" + tab + "がTabsに登録されていない");
        Move(host, target);
    }

    public bool TryShowTab(ShellTab tab)
    {
        var host = Host();
        var target = host.Tabs.FirstOrDefault(t => t.Key == tab);
        if (target is null) return false;
        Move(host, target);
        return true;
    }

    /// <summary>タブを表示して履歴に積む。表示中のタブを選び直しただけなら積まない。</summary>
    private void Move(INavigationHost host, TabViewModelBase target)
    {
        if (!host.IsDetailOpen && ReferenceEquals(host.SelectedTab, target)) return;
        _back.Push(Snapshot(host));
        _forward.Clear();
        host.IsDetailOpen = false;
        host.SelectedTab = target;
        Sync();
    }

    public void GoBack()
    {
        if (_back.Count == 0) return;
        var host = Host();
        _forward.Push(Snapshot(host));
        Restore(host, _back.Pop());
        Sync();
    }

    public void GoForward()
    {
        if (_forward.Count == 0) return;
        var host = Host();
        _back.Push(Snapshot(host));
        Restore(host, _forward.Pop());
        Sync();
    }

    /// <summary>積んでおいた画面を表示する。</summary>
    private static void Restore(INavigationHost host, Place place)
    {

        if (place.Tab is ShellTab tab)
        {
            var target = host.Tabs.FirstOrDefault(t => t.Key == tab);
            if (target is not null) host.SelectedTab = target;
        }

        if (place.DetailRequest is ReplayDetailRequest request)
        {
            // 詳細から別の詳細へ移っていた場合も、同じViewModelの内容を入れ替えて戻す
            host.Detail.Show(request);
            host.IsDetailOpen = true;
        }
        else
        {
            host.IsDetailOpen = false;
        }

    }

    private static Place Snapshot(INavigationHost host)
        => new(host.SelectedTab?.Key,
               host.IsDetailOpen ? host.Detail.Request : null);

    private INavigationHost Host()
        => _host ?? throw new InvalidOperationException(
               "NavigationService.Attachがまだ呼ばれていない（シェルの組み立て順が崩れている）");
}
