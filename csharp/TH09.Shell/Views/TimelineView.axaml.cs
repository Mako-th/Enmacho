using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace TH09.Shell.Views;

/// <summary>「数値の推移」の画面。グラフは<see cref="TimelineCanvas"/>が描く。</summary>
internal partial class TimelineView : UserControl
{
    public TimelineView() => InitializeComponent();

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
