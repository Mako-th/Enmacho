using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TH09.Shell.Data;

namespace TH09.Shell.Views;

/// <summary>起動時に新しいバージョンが見つかったとき、今すぐ更新するかを聞くダイアログ。</summary>
internal static class UpdatePrompt
{
    /// <summary>ダイアログを出して答えを待つ。戻り値: ［はい］が押されたかどうか。×で閉じたときは［いいえ］と同じ。</summary>
    public static Task<bool> AskAsync(Window owner) => Build().ShowDialog<bool>(owner);

    /// <summary>ダイアログを作る。表示はしない。自己検査が同じダイアログを画像に残すときにも使う。</summary>
    public static Window Build()
    {
        var dlg = new Window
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
        var yes = new Button { Content = L.T("はい"), MinWidth = 80, IsDefault = true };
        var no = new Button { Content = L.T("いいえ"), MinWidth = 80, IsCancel = true };
        yes.Click += (_, _) => dlg.Close(true);
        no.Click += (_, _) => dlg.Close(false);
        dlg.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 20,
            Children =
            {
                new TextBlock { Text = L.T(UpdateNotice.PromptMessage), TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 10,
                    Children = { yes, no },
                },
            },
        };
        return dlg;
    }
}
