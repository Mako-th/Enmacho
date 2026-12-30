using Avalonia;
using Avalonia.Controls;

namespace TH09.Shell.Data;

/// <summary>検査・自己検査・撮影のウィンドウを利用者の画面の外に表示する。</summary>
/// <remarks>
/// 画面より大きいウィンドウは先に<c>Window.Position</c>を画面の外にしておいても、最初に表示した瞬間にWindowsが(0,0)へ戻す。そのため次の順に表示する。
/// 1. <see cref="PrepareForGrowth"/>で画面に収まる大きさにする
/// 2. <c>Show()</c>で画面の外に表示する
/// 3. <see cref="Settle(Window)"/>で位置を安定させる
/// 4. <see cref="GrowAfterShow"/>で実際の大きさに広げる
/// 位置が変わったら<see cref="Pin"/>が元に戻すが、それでも一瞬だけ画面に出ることがある。Windowsが位置を直すタイミングとの競合と推定している（未確認）。
/// 位置を戻す処理はUIスレッドがウィンドウメッセージを処理している間しか動かない。<c>SetupWithoutStarting()</c>で動く検査では<see cref="Settle(Window)"/>を呼んで処理させる。
/// 環境変数<see cref="ShowEnvVar"/>を<c>1</c>にすると画面の中に表示する。どちらでも前面にはしない（<c>ShowActivated=false</c>）。
/// </remarks>
internal static class OffscreenWindow
{
    /// <summary>画面の外の座標。</summary>
    public static readonly PixelPoint Offscreen = new(-32000, -32000);

    /// <summary>最初に表示するときの幅。どの画面にも収まる大きさにする。</summary>
    /// <remarks>ウィンドウの<c>MinWidth</c>か<c>MinHeight</c>のほうが大きければAvaloniaがその大きさにする。</remarks>
    public const int SafeShowWidth = 640;

    /// <summary>最初に表示するときの高さ。</summary>
    public const int SafeShowHeight = 480;

    /// <summary>値が<c>1</c>ならウィンドウを画面の中に表示する環境変数。</summary>
    public const string ShowEnvVar = "TH09_SHOW_TEST_WINDOWS";

    public static bool ShowOnScreen
        => Environment.GetEnvironmentVariable(ShowEnvVar) == "1";

    /// <summary>ウィンドウを前面にせず画面の外に表示するように設定する。<c>Show()</c>の前に呼ぶ。</summary>
    /// <remarks>画面より大きいウィンドウには<see cref="PrepareForGrowth"/>を使う。</remarks>
    public static void Prepare(Window window)
    {
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        if (ShowOnScreen) return;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = Offscreen;
        Pin(window, Offscreen);
    }

    /// <summary>ウィンドウを閉じるまで、位置が変わるたびに<paramref name="target"/>へ戻す。</summary>
    /// <remarks>外すと画面に出る回数がはっきり増える。付けても0にはならない（理由は調べていない）。</remarks>
    private static void Pin(Window window, PixelPoint target)
    {
        void OnPositionChanged(object? sender, PixelPointEventArgs e)
        {
            if (e.Point != target) window.Position = target;
        }
        window.PositionChanged += OnPositionChanged;
        window.Closed += (_, _) => window.PositionChanged -= OnPositionChanged;
    }

    /// <summary>画面より大きいウィンドウを画面の外に表示するように設定する。<c>Show()</c>の前に呼ぶ。</summary>
    /// <remarks>
    /// 実際の大きさはここで指定せず、表示した後に<see cref="GrowAfterShow"/>で指定する。
    /// <see cref="ShowOnScreen"/>のときは小さくしない。
    /// </remarks>
    public static void PrepareForGrowth(Window window)
    {
        if (!ShowOnScreen)
        {
            window.Width = SafeShowWidth;
            window.Height = SafeShowHeight;
        }
        Prepare(window);
    }

    /// <summary>画面の外に表示したウィンドウを実際の大きさに広げる。<c>Show()</c>と<see cref="Settle(Window)"/>の後に呼ぶ。</summary>
    public static void GrowAfterShow(Window window, double width, double height)
    {
        window.Width = width;
        window.Height = height;
        Settle(window);
    }

    /// <summary>UIスレッドのメッセージを処理して、ウィンドウの位置と中身を安定させる。<c>Show()</c>の後と中身を大きく変えた後に呼ぶ。<see cref="ShowOnScreen"/>のときは何もしない。</summary>
    public static void Settle(Window window)
    {
        if (ShowOnScreen) return;
        // 位置を戻しながら約120ms（8回×15ms）続ける。これより長くしても画面に出る回数は0にならない
        for (var i = 0; i < 8; i++)
        {
            window.Position = Offscreen;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            System.Threading.Thread.Sleep(15);
        }
    }

    /// <summary>指定した位置に置いてメッセージを処理する。<c>--live-probe</c>の<c>--at-x</c> / <c>--at-y</c>のように位置を指定したウィンドウに使う。</summary>
    /// <remarks>呼び出し側が位置を決めているので<see cref="ShowOnScreen"/>は見ない。</remarks>
    public static void Settle(Window window, PixelPoint position)
    {
        window.Position = position;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }
}
