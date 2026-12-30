using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using TH09.Shell.ViewModels;
using TH09.Shell.Views;
using System.Linq;

namespace TH09.Shell;

internal partial class App : Application
{
    /// <summary>診断の<c>--live-probe</c>で再生するマッチと秒数、ウィンドウの大きさと位置。<c>null</c>なら自動再生しない。</summary>
    /// <remarks>本番と同じ<c>StartWithClassicDesktopLifetime</c>で起動してから再生する。<c>AppBuilder.Start()</c>で起動すると「被弾窓だけなら動くのにアプリ本体では動かない」不具合を再現できないため。</remarks>
    public static (long SessionId, int Seconds, int W, int H, int X, int Y)? AutoPlay { get; set; }

    // 実装はDev/App.AutoPlay.csにある。配布版では実装がビルドから外れて呼び出しごと消える
    partial void StartAutoPlay(MainWindow window, ShellViewModel shell);

    /// <summary>自己検査（<c>--selftest</c>）の結果を書くフォルダ。<c>null</c>なら通常の起動。</summary>
    public static string? SelfTestDir { get; set; }

    /// <summary>自己検査のウィンドウの大きさの指定（<c>--selftest-size</c>）。<c>null</c>なら既定の<c>full</c>。</summary>
    public static string? SelfTestSizeSpec { get; set; }

    /// <summary>自己検査のウィンドウの実際の大きさと、その決め方の説明。<c>ShellSelfTest</c>が報告の1行目に書く。</summary>
    public static string? SelfTestSizeNote { get; set; }

    /// <summary>本体DBのパス（<c>--main</c>）。<c>null</c>なら<c>Paths.Default.MainDb</c>を使う。検査が本物の本体DBを開かないように指定する。</summary>
    public static string? MainDbOverride { get; set; }

    /// <summary>Layer 0のパス（<c>--l0</c>）。<c>null</c>なら<see cref="Layer0DbInUse"/>が決める。</summary>
    public static string? Layer0DbOverride { get; set; }

    /// <summary>画面での表示と削除に使うLayer 0のパス。</summary>
    /// <remarks>本体DBだけが差し替えられているときは存在しない名前を返し「Layer 0がない」状態にする。本物のLayer 0とはマッチの番号が対応しないので組み合わせると別の試合を読んだり消したりする。</remarks>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string Layer0DbInUse()
        => Layer0DbOverride
           ?? (MainDbOverride is string main ? main + ".no_layer0" : TH09.Settings.Paths.Default.Layer0Db);

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <summary>起動時に設定ファイルを自動で直した記録をログに書く。子プロセスが先に直した分は子の出力に出る。</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void LogLayoutNotes()
    {
        foreach (var note in TH09.Settings.Paths.LayoutNotes)
        {
            if (note.Warn) Data.LogSource.Warn("起動", note.Text);
            else Data.LogSource.Info("起動", note.Text);
        }
    }

    /// <summary>作りかけで終わった走査のバックアップを消す。</summary>
    /// <remarks>
    /// 完成したバックアップはここでは消さない。1つに絞るのは新しいバックアップを取る走査（<c>ScanBackup.Run</c>）で、起動しただけで消すと戻せるバックアップが減ってしまう。
    /// 走査が書いている途中のバックアップは消えない。最後の書き込みから<see cref="TH09.Record.BackupLayout.StaleGraceMinutes"/>分たったものだけを消すため。
    /// 設定の<see cref="TH09.Settings.ConfigStore.BackupKeepOneKey"/>がオフなら何もしない。失敗してもログに書いて起動を続ける。
    /// </remarks>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void TidyStaleBackups()
    {
        try
        {
            var paths = TH09.Settings.Paths.Default;
            if (!TH09.Settings.ConfigStore.Load(paths.ConfigPath).BackupKeepOne) return;
            var removed = TH09.Record.BackupLayout.TidyStale(
                paths.BackupRoot, DateTime.Now,
                f => Data.LogSource.Info("起動", "未完成のバックアップを消しました: " + f.Path
                                                 + "（" + "ファイル" + f.Files + "個 / " + f.Bytes
                                                 + "B ／ 目印なし）"),
                why => Data.LogSource.Warn("起動", why));
            if (removed.Count > 0)
            {
                Data.LogSource.Info("起動",
                    "バックアップと見做さないもの（未完成）を" + removed.Count + "件片付けました（合計"
                    + removed.Sum(r => r.Bytes) + "B）");
            }
        }
        catch (Exception ex)
        {
            Data.LogSource.Warn("起動", "バックアップの片付けに失敗しました: " + Data.LogSource.Describe(ex));
        }
    }

    /// <summary>前回の新規走査がファイルを入れ替える途中で終わっていれば元に戻す。</summary>
    /// <remarks>
    /// 画面や子プロセスが本体DBを開く前に呼ぶ。開いた後ではファイルを改名できない。監視の子が先に動くと空の本体DBを作ってしまうこともある。
    /// 失敗してもログに書いて起動を続ける。
    /// </remarks>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void RecoverScanSwap()
    {
        try
        {
            TH09.Record.SwapJournal.Recover(TH09.Settings.Paths.Default.Layer0Db,
                                            line => Data.LogSource.Warn("起動", line));
        }
        catch (Exception ex)
        {
            Data.LogSource.Warn("起動", "前回の走査結果の入れ替えの片付けに失敗しました: " + Data.LogSource.Describe(ex));
        }
    }

    /// <summary>新しいバージョンが見つかったときに、更新の確認か「新しいバージョンがあります」の帯を出す。</summary>
    /// <remarks>
    /// 自動で更新できるとき（<see cref="Data.UpdateLauncher.WhyNotOffer"/>が<c>null</c>）は確認を出す。できないときと［いいえ］のときは帯を出す。
    /// ［はい］なら入れ替え用のexeを起動してからウィンドウを閉じる。閉じると<c>shell.Dispose()</c>が呼ばれて監視と走査の子も止まる。
    /// </remarks>
    private static void OnNewerVersion(ShellViewModel shell, Window window, Data.UpdateNotice.Offer offer)
    {
        Data.LogSource.Info("更新の確認", "新しいバージョンがあります（zip: " + (offer.ZipUrl ?? "無し") + "）");
        if (Data.UpdateLauncher.WhyNotOffer(offer) is { } why)
        {
            Data.LogSource.Info("更新", "帯だけ出します（" + why + "）");
            shell.IsUpdateNoticeVisible = true;
            return;
        }
        // 確認のウィンドウは親のウィンドウが表示されてからでないと出せない
        if (window.IsVisible) _ = AskAndUpdateAsync(shell, window, offer);
        else window.Opened += (_, _) => _ = AskAndUpdateAsync(shell, window, offer);
    }

    private static async Task AskAndUpdateAsync(ShellViewModel shell, Window window, Data.UpdateNotice.Offer offer)
    {
        bool yes = false;
        try { yes = await Views.UpdatePrompt.AskAsync(window); }
        catch (Exception ex)
        {
            Data.LogSource.Warn("更新", "確認を出せませんでした: " + Data.LogSource.Describe(ex));
        }
        Data.LogSource.Info("更新", yes ? "確認で［はい］が押されました" : "確認で［いいえ］（または閉じた）");
        if (!yes || !Data.UpdateLauncher.TryStart(offer))
        {
            shell.IsUpdateNoticeVisible = true;
            return;
        }
        window.Close();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // PathsはWindows専用（CA1416）。ほかのOSではパスがnullのままになり画面に「未設定」と出る
        if (OperatingSystem.IsWindows())
        {
            Data.TrackerDb.MainDbPath = MainDbOverride ?? TH09.Settings.Paths.Default.MainDb;
            // 履歴とリプレイの削除・整理がLayer 0の記録も消すために使う
            Data.TrackerDb.Layer0DbPath = Layer0DbInUse();
            LogLayoutNotes();
            // 診断・自己検査・ベンチでは本物のバックアップを消さない
            if (!Data.TestLaunchGuard.Active && !Data.LogSource.SuppressFileWrites) TidyStaleBackups();
        }

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // 診断・自己検査・ベンチでは本物の記録に触らない
            if (!Data.TestLaunchGuard.Active && AutoPlay is null && SelfTestDir is null && OperatingSystem.IsWindows())
                RecoverScanSwap();
            var shell = ShellViewModel.Create();
            var window = new MainWindow { DataContext = shell };
            desktop.MainWindow = window;
            // ウィンドウを閉じたらアプリが起動した子を全部止める。Jobのkill-on-closeは強制終了なのでアプリが異常終了したときの備えにする
            window.Closed += (_, _) => shell.Dispose();

            // 自己検査と--live-probeも同じShellViewModelを使うので自動監視を許すと本物の監視の子が起動してしまう
            if (SelfTestDir is null && AutoPlay is null)
            {
                // 自動監視より先に呼ぶ。監視の子が起動すると本体DBを作りゲームのフォルダも設定に書くので初回設定が必要か分からなくなる
                shell.Drive.OfferFirstRunDb(Data.TrackerDb.MainDbPath);
                // 設定でオンのときだけ、移動したリプレイなどを一括登録する。これも自動監視より先に始める
                shell.Drive.AutoImportExisting(Data.TrackerDb.MainDbPath);
                shell.Drive.AllowAutoMonitorStart();
                // 前回までの更新が%TEMP%\EnmaCho_update_run_*に残した入れ替え用のexeのコピーを消す
                Data.UpdateLauncher.CleanOldCopies();
                // GitHubのReleasesを1回だけ調べる。終わるのを待たない。失敗や時間切れの例外はUpdateCheckが処理する
                _ = Data.UpdateCheck.RunAsync(Data.UpdateNotice.CurrentVersionText,
                                              offer => OnNewerVersion(shell, window, offer));
            }

            StartAutoPlay(window, shell);

            if (SelfTestDir is not null)
            {
                // 配布版に自己検査はない。何も言わずに通常のウィンドウを開くと検査が動いたように見えるのでエラーで終わる
                Console.Error.WriteLine("--selftestは開発者版だけです（配布版には自己検査のツールが入っていません）。");
                Environment.Exit(2);
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
