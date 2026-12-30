using System.Globalization;
using System.Text;

namespace TH09.Shell.Data;

/// <summary>処理されなかった例外をファイルに書く。</summary>
/// <remarks>
/// 例外を処理済みにはしない。止めずに続けると壊れた状態で動くことになるため。
/// 前の記録が消えないように追記する。大きさの上限とユーザー名を隠す処理は<see cref="TH09.Launch.LogText"/>にある。
/// ほかのログと同じフォルダに置く。利用者がフォルダを1つ送れば済むようにするため。
/// </remarks>
internal static class CrashLog
{
    public const string FileName = TH09.Settings.Paths.CrashLogFileName;

    private static string? _path;

    /// <summary>記録ファイルのパス。決められなければ<c>null</c>になり何も書かない。</summary>
    public static string? Path_
    {
        get
        {
            if (_path is not null) return _path;
            try
            {
                _path = Path.Combine(TH09.Settings.Paths.Default.LogsDir, FileName);
                return _path;
            }
            catch { return null; }
        }
    }

    /// <summary>例外を記録する処理を登録する。ウィンドウを開く前に1回呼ぶ。</summary>
    /// <remarks>
    /// 例外が届く場所は次の3つに分かれているので全部に登録する。
    /// <c>AppDomain.UnhandledException</c>: どこでも処理されなかった例外。この後アプリは終了する
    /// <c>TaskScheduler.UnobservedTaskException</c>: 誰も待っていない<c>Task</c>の中の例外。GCが動くまで届かない
    /// Avaloniaの<c>Dispatcher</c>: UIスレッドの処理の中の例外。被弾窓の描画やウィンドウの移動もここに届く
    /// </remarks>
    public static void Install()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Write("AppDomain", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
            Write("Task", e.Exception);
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
            Write("UIThread", e.Exception);
    }

    /// <summary>例外を1件書く。終了する途中で別の例外を出さないように、書けなくても何もしない。</summary>
    public static void Write(string where, Exception? ex)
    {
        try
        {
            var path = Path_;
            if (path is null) return;
            var sb = new StringBuilder();
            sb.Append("==== ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",
                                                            CultureInfo.InvariantCulture))
              .Append("  [").Append(where).Append("]  v").Append(UpdateNotice.CurrentVersionText).Append(" ====").AppendLine();
            // 例外だけではどの画面で起きたか分からないので直前の操作も書く
            if (!string.IsNullOrEmpty(Doing)) sb.Append("いま何をしていたか: ").AppendLine(Doing);
            sb.AppendLine(ex?.ToString() ?? "（例外そのものが取れなかった）");
            sb.AppendLine();
            TH09.Launch.LogText.Append(path, sb.ToString());
        }
        catch { /* 落ちる途中でさらに落とさない */ }
    }

    /// <summary>直前に何をしていたか。画面が入れておくと例外と一緒に書かれる。</summary>
    public static string Doing { get; set; } = "";
}
