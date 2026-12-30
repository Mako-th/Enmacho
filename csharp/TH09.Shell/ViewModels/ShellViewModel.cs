using System.Runtime.Versioning;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Record;
using TH09.Shell.Data;
using TH09.Shell.Navigation;

namespace TH09.Shell.ViewModels;

/// <summary>メインウィンドウのViewModel。タブ・詳細画面・上段・配信パネルの中身を1つずつ持つ。</summary>
/// <remarks>
/// タブどうしは互いを知らない。本体DBの更新の通知や走査中かの問い合わせは<see cref="Create"/>がつなぐ。
/// 画面の移動は<see cref="NavigationService"/>が<see cref="INavigationHost"/>としてのこのクラスを動かして行う。タブを足す手順は<see cref="INavigationService"/>に書いてある。
/// </remarks>
internal sealed partial class ShellViewModel : ObservableObject, INavigationHost, IDisposable
{
    // 子プロセスを管理する。Disposeで動いている子をすべて止める
    private readonly DriveProcessController _driveControl;

    private ShellViewModel(NavigationService navigation, IReadOnlyList<TabViewModelBase> tabs,
                           ReplayDetailViewModel detail, DriveProcessController driveControl,
                           DriveControlViewModel drive, StreamPanelViewModel streamPanel)
    {
        Navigation = navigation;
        Tabs = tabs;
        Detail = detail;
        _driveControl = driveControl;
        Drive = drive;
        StreamPanel = streamPanel;
        SelectedTab = tabs[0];
    }

    /// <summary>タブや上段などを作り、互いをつないで返す。</summary>
    /// <param name="launcher">子プロセスの起動方法。<c>null</c>なら実際に起動する。検査では偽物を渡して<c>th09_drive.exe</c>なしで動かす。</param>
    /// <remarks>タブは作るときに<see cref="NavigationService"/>が要り、<see cref="NavigationService"/>は動かす相手のシェルを後から受け取る。<c>Attach</c>より前に画面を移動すると例外になる。</remarks>
    public static ShellViewModel Create(IDriveProcessLauncher? launcher = null)
    {
        var navigation = new NavigationService();

        // 画面のタブもこの順に並ぶ。配布版には監視とログを入れない
        TabViewModelBase[] tabs =
        [
            new PlayTabViewModel(navigation),
            new HistoryTabViewModel(navigation),
            new ReplayTabViewModel(navigation),
            new StatsTabViewModel(navigation),
        ];

        var detail = new ReplayDetailViewModel(navigation);
        // 被弾窓と数値推移の画面は1つだけ作る。タブごとに作るとLayer 0を何重にも開くことになる
        detail.AttachPanes(new HitWindowViewModel(), new TimelineViewModel());

        // 2つ作ると片方で起動した子がもう片方から見えないので1つだけ作る
        var driveControl = launcher is null
            ? new DriveProcessController()
            : new DriveProcessController(launcher);
        var drive = new DriveControlViewModel(navigation, driveControl);

        // 強制終了された走査はゲームのリプレイを退避したまま残すので起動時に元へ戻す。戻さないと次の走査までゲームの一覧に走査用のリプレイが並ぶ。
        // 自己検査・ベンチ・撮影では実際のゲームのフォルダを変えないように行わない。子を偽物にした診断（--dump-）では呼び出しを検証するので行う
        if (!TestLaunchGuard.Active)
        {
            try
            {
                driveControl.Start(TH09.Launch.LaunchKind.RestoreSlots);
            }
            catch (Exception exc)
            {
                // 戻せなくても起動は続ける。次の走査の開始時にも戻す処理が動く
                LogSource.Warn("起動", "前回の退避の回収を始められません: " + LogSource.Describe(exc));
            }
        }

        // 配信パネルのウィンドウを閉じても中身は残す。Windows以外では設定を読めないので既定値で始める
        var initialStreamOptions = StreamPanelOptions.Default;
        if (OperatingSystem.IsWindows())
            initialStreamOptions = StreamOptionsOf(AppSettingsSource.Current.StreamMode);
        // Refreshのたびに呼ばれるので設定画面で保存した内容が次の更新から反映される
        var streamPanel = NewStreamPanel(
            initialStreamOptions,
            static () => OperatingSystem.IsWindows()
                ? AppSettingsSource.Current.StreamPanelHiddenItems
                : []);

        var shell = new ShellViewModel(navigation, tabs, detail, driveControl, drive, streamPanel);
        navigation.Attach(shell);
        // 本体DBが変わったら自動では更新されない画面を読み直す
        drive.DbUpdated += shell.ReloadForDbUpdate;
        foreach (var play in tabs.OfType<PlayTabViewModel>())
            play.IsMonitorRunning = () => drive.IsMonitorRunning;
        ReloadSettingsOnOpen(drive);
        foreach (var history in tabs.OfType<HistoryTabViewModel>())
            history.DbEdited += () => shell.ReloadForDbUpdate(DbUpdateCause.HistoryEdited);
        // リプレイタブ自身は書き込みの直後に読み直している。統計と詳細画面に伝えるために流す
        foreach (var replay in tabs.OfType<ReplayTabViewModel>())
            replay.DbEdited += () => shell.ReloadForDbUpdate(DbUpdateCause.ReplayEdited);
        // 削除やLayer 0の縮小を走査中と縮小中に断る判定。両方のタブに同じものを渡す。
        // 値ではなく関数を渡すのは、確認を表示している間に走査が始まることがあり実行の直前にも判定するため
        var gate = new DestructiveGate { IsScanRunning = () => drive.IsScanRunning };
        foreach (var history in tabs.OfType<HistoryTabViewModel>())
            history.Gate = gate;
        foreach (var replay in tabs.OfType<ReplayTabViewModel>())
        {
            replay.Gate = gate;
            gate.IsCompacting = () => replay.IsCompacting;
        }
        // Layer 0の縮小（VACUUM）中はほかの接続が書き込めない。監視中は縮小を始めず、縮小中は走査も監視も始めない。
        // 縮小の開始と終了を上段に伝えると、上段はボタンの状態を更新して見送っていた自動監視を始める
        foreach (var replay in tabs.OfType<ReplayTabViewModel>())
        {
            replay.IsMonitorRunning = () => drive.IsMonitorRunning;
            drive.IsLayer0Compacting = () => replay.IsCompacting;
            replay.CompactChanged += drive.OnLayer0CompactChanged;
        }
        // 新規走査は最後にLayer 0のファイルを入れ替えるので新規走査の間は詳細ビューで被弾窓を開けないようにする
        detail.IsNewScanRunning = () => drive.IsNewScanRunning;
        drive.NewScanChanged += detail.OnNewScanChanged;
        // 設定画面で保存した見た目を開いている配信パネルに反映する
        drive.Settings.Adopted += () =>
        {
            if (!OperatingSystem.IsWindows()) return;
            streamPanel.ApplyOptions(StreamOptionsOf(AppSettingsSource.Current.StreamMode));
        };
        return shell;
    }

    /// <summary>設定の<c>stream_mode</c>を配信パネルの見た目に直す。</summary>
    /// <remarks>iniは手で編集できるので、使えない大きさと読めない色は既定値に、範囲外の倍率は範囲内に直す。</remarks>
    [SupportedOSPlatform("windows")]
    internal static StreamPanelOptions StreamOptionsOf(StreamModeSettings sm)
    {
        var d = StreamPanelOptions.Default;
        return new(
            sm.Width > 0 ? sm.Width : d.Width,
            sm.Height > 0 ? sm.Height : d.Height,
            double.IsFinite(sm.FontScale)
                ? Math.Clamp(sm.FontScale, StreamPanelViewModel.MinFontScale, StreamPanelViewModel.MaxFontScale)
                : d.FontScale,
            Avalonia.Media.Color.TryParse(sm.Background, out _) ? sm.Background : d.Background,
            sm.Topmost, sm.Borderless);
    }

    /// <summary>設定画面を開くたびに設定ファイルを読み直すようにする。閉じている間に配信パネルの右クリックメニューが設定を書くため。</summary>
    internal static void ReloadSettingsOnOpen(DriveControlViewModel drive)
        => drive.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DriveControlViewModel.IsSettingsFormOpen) && drive.IsSettingsFormOpen)
                drive.Settings.ReloadCommand.Execute(null);
        };

    /// <summary>配信パネルのViewModelを作る。設定を保存できなかったときの理由がパネルに出るようにつなぐ。</summary>
    internal static StreamPanelViewModel NewStreamPanel(StreamPanelOptions initial,
                                                       Func<IReadOnlyList<string>> readHidden)
    {
        StreamPanelViewModel? panel = null;
        panel = new StreamPanelViewModel(initial, (options, hidden) =>
        {
            var reason = SaveStreamSettings(options, hidden);
            panel!.SaveError = reason is null
                ? null
                : L.T("設定を保存できませんでした。設定ファイルの保存先に書き込めるか確認してください（{0}）。", reason);
        }, readHidden);
        return panel;
    }

    /// <summary>ウィンドウの題名。バージョンは自動更新が比べる値と同じ。</summary>
    public string WindowTitle => L.T("幻想閻魔帳") + " v" + UpdateNotice.CurrentVersionText;

    /// <summary>上段のViewModel。走査・監視・設定を扱う。</summary>
    public DriveControlViewModel Drive { get; }

    // ---- 新しいバージョンのお知らせ ----
    // 調べるのは起動時だけ（App.axaml.cs）。閉じたことは保存しないので次の起動でまた出る。

    /// <summary>新しいバージョンのお知らせを出しているか。</summary>
    [ObservableProperty]
    public partial bool IsUpdateNoticeVisible { get; set; }

    public string UpdateNoticeText => L.Pick(
        ja: Data.UpdateNotice.Message,
        en: "A new version is available. See " + Data.UpdateNotice.UpdateFileName + " for how to update.");

    [RelayCommand]
    private void CloseUpdateNotice() => IsUpdateNoticeVisible = false;

    /// <summary>撮影のためにお知らせの表示を切り替える。通信は行わない。</summary>
    internal void PreviewUpdateNoticeForShot(bool visible) => IsUpdateNoticeVisible = visible;

    /// <summary>配信パネルの中身。ウィンドウを閉じても残る。</summary>
    public StreamPanelViewModel StreamPanel { get; }

    /// <summary>配信パネルのウィンドウを出しているか。この値の変化を受けて<c>MainWindow.axaml.cs</c>がウィンドウを開閉する。</summary>
    [ObservableProperty]
    public partial bool IsStreamPanelOpen { get; set; }

    /// <summary>上段のボタンの文字。開いているかは横の印で示す。</summary>
    public string StreamPanelText => L.T("配信パネル");

    [RelayCommand]
    private void ToggleStreamPanel() => IsStreamPanelOpen = !IsStreamPanelOpen;

    /// <summary>配信パネルの見た目と隠す項目を<c>EnmaCho.ini</c>に保存する。</summary>
    /// <remarks>同じ鍵を設定画面も書く。後から保存した方の値が残る。</remarks>
    /// <param name="options">見た目（<c>stream_mode</c>）。</param>
    /// <param name="hiddenItems">隠す項目（<c>stream_panel_hidden_items</c>）。プレイタブの<c>play_tab_hidden_items</c>とは別。</param>
    /// <returns>保存できなかった理由。保存できたら<c>null</c>。</returns>
    internal static string? SaveStreamSettings(StreamPanelOptions options,
                                               IReadOnlyList<string> hiddenItems)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var current = AppSettingsSource.Current;
        var next = current with
        {
            StreamMode = current.StreamMode with
            {
                Width = (int)Math.Round(options.Width),
                Height = (int)Math.Round(options.Height),
                FontScale = options.FontScale,
                Background = options.Background,
                Topmost = options.Topmost,
                Borderless = options.Borderless,
            },
            StreamPanelHiddenItems = hiddenItems,
        };
        // 書き込むのはcurrentとnextで値が違う鍵だけ。currentを読んだ後に別の画面が保存した鍵は元に戻さない
        var outcome = ConfigStore.Save(AppSettingsSource.ConfigPath, current, next);
        if (outcome.Written)
        {
            AppSettingsSource.Adopt(next);
            return null;
        }
        var reason = outcome.Reason ?? L.T("理由不明");
        LogSource.Error("配信パネル", "設定を保存できませんでした: " + reason);
        return reason;
    }

    /// <summary>本体DBの更新を自動では更新されない画面に伝える。閉じている詳細画面は次に開くときに読み直すので伝えない。</summary>
    internal void ReloadForDbUpdate(DbUpdateCause cause)
    {
        foreach (var tab in Tabs)
            if (tab is IReloadsOnDbUpdate reloadable) reloadable.ReloadOnDbUpdate(cause);
        if (IsDetailOpen) Detail.ReloadOnDbUpdate(cause);
    }

    /// <summary>上段の「リロード」。開いている画面を読み直し、続けて「対象フォルダ」の未登録のリプレイを登録する。</summary>
    /// <remarks>
    /// 登録が終わると<see cref="DbUpdateCause.ImportEnded"/>で全部の画面がもう一度読み直される。登録を始められないとき（走査中・対象のフォルダが空）は読み直しだけになる。
    /// 本体DBがないときは、その理由を出せるタブ自身の読み直しを呼ぶ。
    /// </remarks>
    [RelayCommand]
    private void Reload()
    {
        if (SelectedTab is HistoryTabViewModel history) history.ReloadCommand.Execute(null);
        if (TrackerDb.MainDbExists) ReloadForDbUpdate(DbUpdateCause.ReloadPressed);
        else if (SelectedTab is ReplayTabViewModel replay) replay.ReloadCommand.Execute(null);
        else if (SelectedTab is StatsTabViewModel stats) stats.ReloadCommand.Execute(null);
        Drive.RegisterNewReplays(TrackerDb.MainDbPath);
    }

    /// <summary>動いている子プロセスをすべて止める。ウィンドウを閉じたときに呼ばれる。</summary>
    public void Dispose() => _driveControl.Dispose();

    /// <summary>画面の移動と履歴。</summary>
    public NavigationService Navigation { get; }

    public IReadOnlyList<TabViewModelBase> Tabs { get; }

    /// <summary>リプレイタブ。<c>MainWindow.axaml</c>がウィンドウ全体に重ねる削除の確認を表示するために使う。</summary>
    internal ReplayTabViewModel? ReplayTab => Tabs.OfType<ReplayTabViewModel>().FirstOrDefault();

    [ObservableProperty]
    public partial TabViewModelBase? SelectedTab { get; set; }

    /// <summary>リプレイの詳細画面。どのタブから開いても同じものを使う。</summary>
    public ReplayDetailViewModel Detail { get; }

    /// <summary>詳細画面を出しているか。出している間はタブの中身を隠す。</summary>
    [ObservableProperty]
    public partial bool IsDetailOpen { get; set; }

    // ---- 戻ると進む（マウスのボタンとキー） ----

    /// <summary>1つ前の画面へ戻る。表示中の画面の中で戻れなければアプリ全体の履歴を戻る。</summary>
    /// <remarks>詳細画面を出している間は、隠れているタブの中の履歴は動かさない。</remarks>
    public void NavigateBack()
    {
        if (IsDetailOpen) { if (Detail is IInnerHistory di && di.TryGoBack()) return; }
        else if (SelectedTab is IInnerHistory inner && inner.TryGoBack()) return;
        Navigation.GoBack();
    }

    /// <summary>1つ先の画面へ進む。履歴を選ぶ順は<see cref="NavigateBack"/>と同じ。</summary>
    public void NavigateForward()
    {
        if (IsDetailOpen) { if (Detail is IInnerHistory di && di.TryGoForward()) return; }
        else if (SelectedTab is IInnerHistory inner && inner.TryGoForward()) return;
        Navigation.GoForward();
    }
}
