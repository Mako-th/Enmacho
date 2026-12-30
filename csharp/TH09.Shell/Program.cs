using System.Globalization;
using System.Runtime.Versioning;
using Avalonia;

// アプリ全体をWindows専用と宣言する。宣言しないとWindows専用のTH09.Recordなどを使うすべての行に警告CA1416が出て、本当に直すべき警告が埋もれるため。
// 機能ごとのOperatingSystem.IsWindows()の分岐は残す。Windowsでないときに理由を表示して終わるため。
// TH09.BusHostは参照しない。Tick Busの共有メモリを作るのは子プロセスだけにする。
[assembly: SupportedOSPlatform("windows")]

namespace TH09.Shell;

internal static class Program
{
    /// <summary>アプリの入口。引数がなければウィンドウを開く。</summary>
    /// <remarks>
    /// 開発者版にはウィンドウを開かずに結果を出力する診断と、画面を動かしてPNGと報告を書く自己検査（<c>--selftest &lt;出力先&gt;</c>）がある。
    /// 終了コードは次のとおり。診断がこのほかに返す値は各クラスに書いてある。
    /// 0 = 成功
    /// 2 = 引数が違う
    /// 3 = Windowsでないので動かない
    /// 4 = 別のアプリ本体が既に起動している（<see cref="AlreadyRunningExitCode"/>）
    /// </remarks>
    [STAThread]
    public static int Main(string[] args)
    {
        // コンソールの既定の文字コード（cp932）では日本語が文字化けするのでUTF-8にする。WinExeには普段コンソールがないので、失敗しても続ける
        try { Console.OutputEncoding = System.Text.Encoding.UTF8; }
        catch (IOException) { }

        // 使い方の文に出すexeの名前。開発者版はth09_shell、配布版はEnmaCho
        string exe = Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "th09_shell";

        // --langはどの機能にも付けられるので最初に引数から外す。以降の分岐では考えなくてよい。
        // 引数つきの起動（診断・自己検査・ベンチ）の言語はここで決める。引数のない通常の起動ではStartWindowが決める。
        if (!TakeLangOption(args, out var argsWithoutLang, out var forcedLang, out var langError))
        {
            Console.Error.WriteLine(langError);
            return 2;
        }
        args = argsWithoutLang;
        if (forcedLang is not null || args.Length != 0) InitLanguage(normalStartup: false, forcedLang);

        // 診断・自己検査・撮影は開発者版だけ。配布版ではどの引数も下の「知らない引数」になる

        // ここまでに一致しなかった引数は断る。無視するとウィンドウが開き、指定した機能が動いていないことに気づきにくい（例: --align-checkは--hitwindow-benchの後ろに書く）
        var unknown = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            // 各分岐はcontinueで抜ける。else ifでつなぐと、配布版で先頭の分岐がなくなったときに構文エラーになるため
            if (args[i] is "--help" or "-h" or "/?")
            {
                Console.WriteLine(exe + " — 幻想閻魔帳の画面（東方花映塚のプレイとリプレイの記録・分析）");
                Console.WriteLine();
                Console.WriteLine("  " + exe + "                      ウィンドウを開く（配布版はタブ4枚・開発者版は6枚）");
                Console.WriteLine("  " + exe + " --lang ja|en");
                Console.WriteLine("                                  画面の言語を指定する（どの機能にも付けられる。検査と撮影用）");
                Console.WriteLine("  " + exe + " --help               これ");
                return 0;
            }
            unknown.Add(args[i]);
        }
        if (unknown.Count > 0)
        {
            Console.Error.WriteLine("知らない引数です（ウィンドウは開きません）: " + string.Join(" ", unknown));
            Console.Error.WriteLine("使えるオプションは" + exe + " --help に出ます。");
            return 2;
        }

        // 二重起動を止める。引数つきの起動（自己検査など）は同時に何本も起動するので対象にしない。
        // 自動更新の後の開き直しも引数なしで、古いアプリが閉じ切る前に始まることがある。その間はSingleInstance.Guardがロックを取り直す。
        Data.SingleInstance? instance = null;
        if (args.Length == 0)
        {
            instance = Data.SingleInstance.Guard(TH09.Settings.Paths.Default, Data.SingleInstance.ShowAlreadyRunning);
            if (instance is null) return AlreadyRunningExitCode;
        }
        // ロックはアプリが終わるまで持ち続ける。途中で手放すと2つ目が起動できてしまう
        try
        {
            return StartWindow(args);
        }
        finally
        {
            instance?.Dispose();
        }
    }

    /// <summary>前の自動更新が途中で止まっていないかを調べ、起動を続けてよいかどうかを返す。</summary>
    /// <remarks><c>false</c>のときは、更新中か、元に戻す処理を起動したか、その起動に失敗して手順を表示した後なので、このアプリは終了する。</remarks>
    private static bool ContinueAfterUpdateCheck()
        => Data.UpdateRecovery.Handle(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar),
                                      Environment.ProcessPath ?? "", Data.SingleInstance.ShowAlreadyRunning,
                                      (dir, exe) => TH09.Launch.DriveLauncher.StartRestore(dir, exe));

    /// <summary>別のアプリ本体が既に起動していたときの終了コード。</summary>
    internal const int AlreadyRunningExitCode = 4;

    private static int StartWindow(string[] args)
    {
        // 異常終了の理由をファイルに残す。ウィンドウを開く途中の例外も残すため最初に登録する
        Data.CrashLog.Install();
        // 未処理の例外をログにも残す。開発者版ではログタブも同じものを呼ぶが、配布版にはログタブがないのでここで呼ぶ。2回目からは何もしない
        Data.LogSource.EnsureStarted();
        // 画面の言語を決める。axamlを読み込むと画面の文字が決まるのでBuildAvaloniaAppより前に行う。下の更新のチェックが出す文にも要る
        if (!L.IsReady) InitLanguage(normalStartup: true, forced: null);
        // 前の更新が途中で止まっていたら、元に戻す処理を起動して終わる。新旧の混ざったDLLを読み込まないよう、ウィンドウを開く前に見る
        if (args.Length == 0 && !ContinueAfterUpdateCheck()) return 0;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>画面の言語を決める。設定とOSの言語を読むのは通常の起動（<paramref name="normalStartup"/>）だけ。</summary>
    private static void InitLanguage(bool normalStartup, Lang? forced)
        => L.Init(L.Decide(normalStartup, forced, () => Data.AppSettingsSource.Current.UiLang,
                           OsLanguage.ReadLangId, L.EnglishReady));


    /// <summary>引数から<c>--lang ja|en</c>を取り除く。</summary>
    /// <remarks>値が<c>ja</c>でも<c>en</c>でもないときと2回指定されたときは受け付けず、<paramref name="error"/>に理由を入れる。</remarks>
    /// <returns>受け付けたかどうか。</returns>
    private static bool TakeLangOption(string[] args, out string[] rest, out Lang? forced, out string error)
    {
        var list = new List<string>(args.Length);
        forced = null;
        error = "";
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != "--lang") { list.Add(args[i]); continue; }
            if (forced is not null)
            {
                error = "--lang は1回だけ指せます。";
                rest = args;
                return false;
            }
            if (i + 1 >= args.Length || L.Parse(args[i + 1]) is not Lang parsed)
            {
                error = "--lang には ja か en を続けてください。";
                rest = args;
                return false;
            }
            forced = parsed;
            i++;
        }
        rest = [.. list];
        return true;
    }

    // Avaloniaのデザイナーとプレビューアもこのメソッドを呼ぶ
    public static AppBuilder BuildAvaloniaApp()
    {
        var b = AppBuilder.Configure<App>()
                          // フォントはOSの既定を使う。Interを埋め込むと日本語の文字がどのフォントで出るかがフォールバック任せになる
                          .UsePlatformDetect()
                          .LogToTrace();
        // 描画の問題の原因を調べるときに環境変数で描画方法を変えられるようにする。指定がなければAvaloniaが選ぶ
        var want = Environment.GetEnvironmentVariable(RenderModeVar);
        RenderModeAsked = string.IsNullOrWhiteSpace(want) ? "auto" : want.Trim().ToLowerInvariant();
        var modes = RenderModesOf(RenderModeAsked);
        // 画面の合成方法も変えられる。Avaloniaの既定はWinUICompositionを最初に試す。
        // WinUICompositionはvsyncに合わせて表示し、redirectionは合わせない。redirectionにするとvsyncが原因かを調べられる。
        var comp = CompositionModesOf(
            Environment.GetEnvironmentVariable(CompositionModeVar)?.Trim().ToLowerInvariant());
        if (modes is not null || comp is not null)
        {
            var opts = new Avalonia.Win32PlatformOptions();
            if (modes is not null) opts.RenderingMode = modes;
            if (comp is not null) opts.CompositionMode = comp;
            b = b.With(opts);
        }
        return b;
    }

    /// <summary>描画方法を指定する環境変数の名前。値は<c>angle</c> / <c>wgl</c> / <c>software</c>。</summary>
    public const string RenderModeVar = "TH09_RENDER";

    /// <summary>画面の合成方法を指定する環境変数の名前。値は<c>winui</c> / <c>dcomp</c> / <c>redirection</c>。</summary>
    public const string CompositionModeVar = "TH09_COMPOSITION";

    /// <summary>環境変数の値を合成方法にする。指定なしと知らない値は<c>null</c>（Avaloniaが選ぶ）。</summary>
    private static IReadOnlyList<Avalonia.Win32CompositionMode>? CompositionModesOf(string? want)
        => want switch
        {
            "winui" => [Avalonia.Win32CompositionMode.WinUIComposition],
            "dcomp" or "directcomposition" =>
                [Avalonia.Win32CompositionMode.DirectComposition],
            "redirection" => [Avalonia.Win32CompositionMode.RedirectionSurface],
            _ => null,
        };

    /// <summary>環境変数で指定された描画方法。再生の計測の記録に書く。</summary>
    /// <remarks>指定がなければ<c>auto</c>。知らない値もそのまま入るが、そのときの描画方法は<c>auto</c>と同じ。</remarks>
    public static string RenderModeAsked { get; private set; } = "auto";

    /// <summary>環境変数の値を描画方法にする。<c>auto</c>と知らない値は<c>null</c>（Avaloniaが選ぶ）。</summary>
    private static IReadOnlyList<Avalonia.Win32RenderingMode>? RenderModesOf(string s) => s switch
    {
        "angle" => [Avalonia.Win32RenderingMode.AngleEgl],
        "wgl" => [Avalonia.Win32RenderingMode.Wgl],
        "software" => [Avalonia.Win32RenderingMode.Software],
        _ => null,
    };
}
