using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TH09.Shell.Data;
using TH09.Shell.ViewModels;

namespace TH09.Shell.Views;

/// <summary>「統計」タブのView。スクロールしても残る見出しと階層を移ったときの横位置のリセットを持つ。</summary>
internal partial class StatsTabView : UserControl
{
    /// <summary>階層を移ったときに横位置を0に戻すスクロール領域の名前。</summary>
    /// <remarks>領域は作り直さず表示を切り替えるだけなので戻さないと前の階層の横位置が残る。</remarks>
    private static readonly string[] ScrollHomeTargets = ["GroupsScroll", "MatrixView", "LeafScroll"];

    /// <summary>縦にスクロールしても上に残す見出し（スクロール領域・見出し・表の本体の名前）。</summary>
    /// <remarks>
    /// 見出しはスクロール領域の中に置いたまま、スクロールした分だけ<see cref="Avalonia.Visual.RenderTransform"/>で下へずらす。領域の外に置くと横スクロールで本体とずれる。
    /// <c>LeafScroll</c>は表の本体が自分で縦にスクロールし、見出しは動かないので入れない。
    /// </remarks>
    internal static readonly (string Scroll, string Header, string Body)[] StickyHeaders =
    [
        ("GroupsScroll", "GroupsHeaderBand", "GroupsList"),
        ("GroupsScroll", "GainHeaderBand", "GroupsGainList"),
        ("RecordsScroll", "RecordsHeaderBand", "RecordsList"),
    ];

    private StatsTabViewModel? _vm;

    public StatsTabView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Rebind();
        HookStickyHeaders();
        HookMergeMenu();
    }

    private void HookStickyHeaders()
    {
        foreach (var scrollName in StickyHeaders.Select(h => h.Scroll).Distinct())
        {
            if (this.FindControl<ScrollViewer>(scrollName) is not { } scroll) continue;
            // ScrollChangedは配置の後まで遅れるのでPropertyChangedで受ける
            scroll.PropertyChanged += (_, e) =>
            {
                if (e.Property == ScrollViewer.OffsetProperty || e.Property == ScrollViewer.ExtentProperty
                    || e.Property == ScrollViewer.ViewportProperty)
                    ApplyStickyHeaders(scroll);
            };
            // 並べ替えや絞り込みで表の高さが変わったとき
            scroll.LayoutUpdated += (_, _) => ApplyStickyHeaders(scroll);
        }
    }

    private void ApplyStickyHeaders(ScrollViewer scroll)
    {
        foreach (var (scrollName, headerName, bodyName) in StickyHeaders)
        {
            if (scrollName != scroll.Name) continue;
            if (this.FindControl<Control>(headerName) is not { } header
                || this.FindControl<Control>(bodyName) is not { } body
                || scroll.Content is not Control content)
                continue;
            // 位置はPaddingの内側から数えるのでPaddingを足す。足さないと見出しの上に隙間が空き、そこに行が見える
            var pad = scroll.Padding.Top;
            var shift = StickyShift(scroll.Offset.Y, TopWithin(header, content) + pad, header.Bounds.Height,
                                    TopWithin(body, content) + pad + body.Bounds.Height);
            // 非表示の見出しは位置が0になり、正しく計算できない
            if (!header.IsVisible) shift = 0;
            if (header.RenderTransform is TranslateTransform t) t.Y = shift;
            else header.RenderTransform = new TranslateTransform(0, shift);
            // 見出しを表の行より手前に描く
            header.ZIndex = 1;
        }
    }

    /// <summary>見出しを下へずらす量。</summary>
    /// <remarks>見出しが領域の上端より上に出た分だけずらす。表が2つ並ぶときに次の表へ重ならないよう、表の終わりで止める。</remarks>
    /// <param name="offsetY">縦のスクロール量。</param>
    /// <param name="headerTop">ずらす前の見出しの上端（スクロール領域の中身の座標）。</param>
    /// <param name="headerHeight">見出しの高さ。</param>
    /// <param name="bodyBottom">表の本体の下端（同じ座標）。</param>
    internal static double StickyShift(double offsetY, double headerTop, double headerHeight, double bodyBottom)
    {
        var shift = Math.Max(0, offsetY - headerTop);
        var room = Math.Max(0, bodyBottom - headerHeight - headerTop);
        return Math.Min(shift, room);
    }

    /// <summary><paramref name="content"/>の中での<paramref name="control"/>の上端。見出しをずらす前の位置が要るので<c>RenderTransform</c>は含めない。</summary>
    private static double TopWithin(Control control, Control content)
    {
        double y = 0;
        Visual? v = control;
        while (v is not null && !ReferenceEquals(v, content))
        {
            y += v.Bounds.Y;
            v = v.GetVisualParent();
        }
        return y;
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    /// <summary>内訳表の相手の行に右クリックのメニューを付ける。</summary>
    private void HookMergeMenu()
    {
        // 右ボタンが押されたことを行の選択より先にViewModelへ知らせる。右クリックで次の段へ進まないようにするため
        AddHandler(PointerPressedEvent,
                   (_, e) =>
                   {
                       if (_vm is not null)
                           _vm.ContextHeld = e.GetCurrentPoint(this).Properties.IsRightButtonPressed;
                   },
                   RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent,
                   (_, _) =>
                   {
                       if (_vm is not null) _vm.ContextHeld = false;
                   },
                   RoutingStrategies.Tunnel);
        AddHandler(ContextRequestedEvent, (_, e) => e.Handled = ShowMergeMenu(e.Source));
    }

    private bool ShowMergeMenu(object? source)
    {
        if (_vm is not { } vm || MergeRowAt(source) is not ({ } row, { } item)) return false;
        BuildMergeMenu(vm, row).ShowAt(item, showAtPointer: true);
        return true;
    }

    /// <summary>押した部品が、まとめるメニューを出す行の中にあればその行のデータと<see cref="ListBoxItem"/>を返す。なければ<c>null</c>。</summary>
    internal static (StatsGroup Row, ListBoxItem Item)? MergeRowAt(object? source)
        => (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)
               is { DataContext: StatsGroup { CanMerge: true } row } item
            ? (row, item) : null;

    internal MenuFlyout BuildMergeMenu(StatsTabViewModel vm, StatsGroup row)
    {
        var menu = new MenuFlyout();
        var open = new MenuItem
        {
            Header = row.PlayerId is null ? L.T("ほかの名前とまとめる…") : L.T("まとめ方を変える…"),
        };
        open.Click += async (_, _) => await MergeAsync(vm, row);
        menu.Items.Add(open);
        if (row.PlayerId is not null)
        {
            var remove = new MenuItem { Header = L.T("まとめを解除") };
            remove.Click += (_, _) => vm.RemoveMerge(row);
            menu.Items.Add(remove);
        }
        return menu;
    }

    private async Task MergeAsync(StatsTabViewModel vm, StatsGroup row)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || vm.CreateMerge(row) is not { } merge) return;
        if (await PlayerMergeWindow.AskAsync(owner, merge)) vm.ReloadAfterMerge();
    }

    private void Rebind()
    {
        if (_vm is not null) _vm.ScrollToHomeRequested -= OnScrollToHomeRequested;
        _vm = DataContext as StatsTabViewModel;
        if (_vm is not null) _vm.ScrollToHomeRequested += OnScrollToHomeRequested;
    }

    private void OnScrollToHomeRequested(object? sender, System.EventArgs e)
        // 差し替えた中身の配置が済む前だと横位置が前の幅で制限されるので後に回す
        => Dispatcher.UIThread.Post(ResetScrollHome, DispatcherPriority.Background);

    private void ResetScrollHome()
    {
        foreach (var name in ScrollHomeTargets)
        {
            if (this.GetLogicalDescendants().OfType<ScrollViewer>()
                    .FirstOrDefault(sv => sv.Name == name) is not { } sv)
                continue;
            // 縦の位置は変えない
            if (sv.Offset.X != 0) sv.Offset = new Vector(0, sv.Offset.Y);
        }
    }
}
