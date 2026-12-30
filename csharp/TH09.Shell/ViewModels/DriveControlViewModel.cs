using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Launch;
using TH09.Record;
using TH09.Shell.Data;
using TH09.Shell.Navigation;

namespace TH09.Shell.ViewModels;

/// <summary>タブの上に常に表示する上段の操作（監視・Replay保存監視・リプレイの一括登録・走査・設定）と、その確認のウィンドウ。</summary>
/// <remarks>
/// どの操作もアプリ全体に関わるのでタブの中に置かない。タブに入れると切り替えたときに動いている処理が見えなくなる。
/// 監視・登録・走査をするのは子プロセス（<c>th09_drive.exe</c>）。起動と停止は<see cref="DriveProcessController"/>に任せ、このクラスは届いた状態を画面の値に直す。
/// 状態が届くたびに<see cref="Apply"/>が動き、子プロセスが終わったときの処理（再起動・終了のウィンドウ・一覧の読み直し）もそこから始まる。
/// </remarks>
internal sealed partial class DriveControlViewModel : ObservableObject
{
    private const string Category = "起動";

    // ---- 画面に出す文字 ----

    /// <summary>一括登録で何をするかの説明。初回の確認（<see cref="FirstRunDbMessage"/>）に使う。</summary>
    public const string ImportExplainMessage =
        "「対象フォルダ」にある既存の.rpyファイルをすべて読み込んで登録します。\n件数が多いと時間がかかります。";

    public const string MonitorStopConfirmTitle = "監視停止";

    /// <summary>プレイの途中で監視を止めようとしたときの確認の本文。</summary>
    public const string MonitorStopConfirmMessage =
        "プレイ中です。停止しますか？現在のマッチの記録は途中で途切れます。";

    public const string FirstRunDbTitle = "記録用データベース";

    /// <summary>起動したときに本体DBがない場合の確認の本文。</summary>
    /// <remarks>「後で」を選んだときに何が起きるかは書かない。本体DBは走査だけでなく監視も作るのでいつ作られるかを約束できない。</remarks>
    public static readonly string FirstRunDbMessage =
        "記録用のデータベースがまだありません。作成してリプレイを登録しますか？\n\n" + ImportExplainMessage;

    /// <summary>利用者が止めた子プロセスの結果として出す文字。</summary>
    /// <remarks>終了コードは付けない。強制終了した子の終了コードは-1になり、そのまま出すと異常終了に見える。終了コードはログに残る。</remarks>
    public const string StoppedText = "停止しました";

    /// <summary>設定で監視を自動にしているときに「監視」の後ろに出す語。ボタンを押せない理由になる。</summary>
    public const string AutoWord = "自動";

    /// <summary>走査中に「監視」の後ろに出す語。ボタンを押せない理由になる。</summary>
    public const string ScanBlocksMonitorWord = "走査中";

    /// <summary>自動監視の子が異常終了して再起動を待っているときに出す語。回数と間隔は<see cref="AutoMonitorRestart"/>が決める。</summary>
    public const string RestartWord = "再起動します";

    /// <summary>再起動の上限まで異常終了が続いて止まったときに出す語。このときは自動でも「監視」を押せるようになり、押すと再起動の回数を0に戻して起動する（<see cref="ToggleMonitor"/>）。</summary>
    public const string RestartGaveUpWord = "再起動しても異常終了が続いたため停止しました";

    public const string ScanFormTitle = "走査";

    /// <summary>予定のウィンドウの最後に出す文。</summary>
    public const string ScanStopHowMessage = "途中で停止するときは、上段の「停止」を押してください。";

    /// <summary>走査の前のバックアップで空きが足りなかったときの確認の見出し。</summary>
    public const string DropFirstConfirmTitle = "バックアップ空き不足";

    /// <summary>空きが足りなかったときに古いバックアップを先に消してよいかを聞く文。</summary>
    /// <remarks>
    /// <c>{0}</c> = 必要な大きさ、<c>{1}</c> = 空き、<c>{2}</c> = 先に消す件数、<c>{3}</c> = その大きさ。
    /// ふだんは新しいバックアップを取ってから古い方を消す。先に消すと取り終わるまで復元できるバックアップがなくなるので利用者に聞く。
    /// </remarks>
    public const string DropFirstConfirmMessageFormat =
        "バックアップの保存先の空き容量が不足しています（必要{0} ／ 空き{1}）。"
        + "前回のバックアップ（{2}件 / {3}）を先に削除すると保存できます。\n\n先に削除してからバックアップを作成し、走査を開始しますか？\n"
        + "※作成が完了するまでの間、完成したバックアップが1つもない状態になります。";

    /// <summary>監視中に走査を始めるときに確認に足す文。</summary>
    public const string ScanStopsMonitorNote = "監視を停止してから走査します。";

    /// <summary>プレイの記録中ならさらに足す文。</summary>
    public const string ScanStopsMonitorSessionNote = "現在のマッチの記録は途中で途切れます。";

    /// <summary>走査のウィンドウの「対象フォルダ」が空のときに一括登録も走査も始めない理由として出す文。</summary>
    public const string NoFoldersSelectedMessage = "フォルダが指定されていません。";

    /// <summary>「対象フォルダ」に監視先でないフォルダがあるときに一括登録も走査も始めない理由として出す文。<c>{0}</c> = そのフォルダの一覧。</summary>
    /// <remarks>フォルダを足すときにも確認するが（<see cref="ScanSettingsViewModel.OutOfRangeConfirmText"/>）、そこで「はい」を選んだときと、後から「追加の置き場」を外したときはここで止める。</remarks>
    public const string FoldersOutOfRangeMessageFormat =
        "設定の「リプレイのフォルダ」（ゲームフォルダ・ユーザーデータ・追加の置き場）の外にあるフォルダが選択されています: {0}。"
        + "走査のウィンドウで外すか、設定の「基本」タブの「追加の置き場」に登録してください。";

    /// <summary>監視を止められなかったので走査を始めなかったことを伝える文。</summary>
    public const string ScanMonitorStopFailedMessage = "監視を停止できなかったため、走査を開始しませんでした。";

    /// <summary>走査を始める前に監視が終わるのを待っている間の文。</summary>
    public const string ScanWaitsForMonitorNote = "監視の終了を待っています…";

    public const string CloseWhileScanningMessage = "走査中です。閉じると走査が中断されます。閉じますか？";

    public const string CloseWhileRecordingMessage =
        "プレイ中です。閉じますか？現在のマッチの記録は途中で途切れます。";

    private readonly INavigationService navigation;
    private readonly DriveProcessController control;

    // 最後に失敗した操作の理由。空でない間はLastResultTextにこれを出す。次に成功した操作が消す
    private string failureText = "";

    // 自動監視で子プロセスを起動してよいか。本番の起動だけがtrueにする（AllowAutoMonitorStart）。
    // 画像を撮る診断（--align-checkなど）も本物の設定を読んでこのクラスを作るので既定でtrueにすると診断が本物の監視を始めてしまう
    private bool autoStartAllowed;

    // 自動監視が異常終了したときに再起動するかの判断。時計（Clock）とタイマー（RestartScheduler）は診断が差し替える
    private readonly AutoMonitorRestart restart = new();
    private IDisposable? pendingRestart;
    // 監視が動いているのを見たか。trueのまま止まった状態が届いたら終了したと判断し、falseに戻す
    private bool monitorSeenRunning;
    // 再起動の上限まで異常終了が続いて止まっている。自動でも「監視」を押せる
    private bool autoHalted;
    // 自動監視の子を起動できなかった。autoHaltedと同じく「監視」を押せるが、設定を保存したときにも起動を試す
    private bool autoStartFailed;
    // 走査のために止めたか起動を見送った監視があるか。走査が終わったときに自動監視を起動し直す
    private bool stoppedMonitorForScan;
    // 監視が終わるのを待っている走査の設定。監視が終わったら起動する（StartScanAfterMonitor）。待っている間は監視も一括登録も始めない
    private ScanSettings? scanAfterMonitor;
    // Layer 0の縮小中なので自動監視の起動を見送ったか。縮小が終わったら起動する（OnLayer0CompactChanged）。
    // 縮小（VACUUM）の間はほかの接続がLayer 0に書けないので監視が記録できない
    private bool monitorDeferredByCompact;
    // 自動監視の再起動の予定か、再起動をやめたことを伝える文。終了コードの後ろに付ける
    private string restartNote = "";

    // 走査が動いているのを見たか。使い方はmonitorSeenRunningと同じ
    private bool scanSeenRunning;
    // 動いている走査が予定を調べるだけのものか。終わったときに予定のウィンドウに出すか、走査の結果を出すかを分ける
    private bool pendingScanPlan;
    // 最後に起動した走査が予定を調べるだけのものか。その終了コードは上段に出さない（結果は予定のウィンドウに出している）
    private bool lastScanWasPlan;
    // 最後に起動した一括登録が、走査の予定を調べる前の登録か。成功したときの結果は予定のウィンドウに出し、上段には出さない
    private bool lastImportWasForPlan;
    // 最後に始めた走査の設定。空き不足の確認で「はい」を選んだときに同じ設定で始め直す。走査のウィンドウの値はその後に変えられていることがある
    private ScanSettings? lastRealScanSettings;

    /// <summary>本体DBが更新されたので一覧や統計を読み直すように知らせる。UIスレッドで起きる。</summary>
    /// <remarks>
    /// 走査と一括登録: 子プロセスが終わったとき。リプレイ1本ごとに保存しているので途中で止めても失敗しても知らせる。予定を調べるだけの走査は何も書かないので知らせない
    /// 監視: 1回のプレイの記録を閉じたときと、記録をしたことのある子プロセスが終わったとき。記録している途中では知らせない
    /// Replay保存監視: リプレイを1本登録するたび。登録を見送ったときは知らせない
    /// </remarks>
    internal event Action<DbUpdateCause>? DbUpdated;

    // 一括登録が動いているのを見たか。使い方はmonitorSeenRunningと同じ
    private bool importSeenRunning;
    // 監視が記録を開いているのを見たか。閉じた状態が届いたらfalseに戻す
    private bool monitorSessionWasOpen;
    // 今の監視の子プロセスが一度でも記録を開いたか。終わったときにもう1回知らせるために使う
    private bool monitorHadSessionThisRun;
    // 最後に見た登録本数の累計（WatchRegisteredTotal）。増えていたら新しく登録された
    private int watchRegisteredSeen;

    // 受け取る側で例外が出てもApplyの残りの処理（監視の再起動など）を続ける
    private void RaiseDbUpdated(DbUpdateCause cause)
    {
        try
        {
            DbUpdated?.Invoke(cause);
        }
        catch (Exception ex)
        {
            LogSource.Error(Category, DbUpdateCauses.Label(cause) + "を受けた読み直しに失敗しました: "
                                      + LogSource.Describe(ex));
        }
    }

    /// <summary>現在時刻を返す関数。診断が差し替える。</summary>
    internal Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    /// <summary>指定した時間の後に1回だけ処理を呼ぶ関数。戻り値を破棄すると取り消せる。診断が差し替える。</summary>
    internal Func<TimeSpan, Action, IDisposable> RestartScheduler { get; set; }
        = (delay, action) => DispatcherTimer.RunOnce(action, delay);

    public DriveControlViewModel(INavigationService navigation, DriveProcessController control)
    {
        this.navigation = navigation;
        this.control = control;
        control.StateChanged += OnStateChanged;
        // 設定が変わったら自動監視とReplay保存監視を設定に合わせる
        if (OperatingSystem.IsWindows())
        {
            Settings.Adopted += ApplyAutoMonitor;
            Settings.Adopted += ApplyWatchSync;
            // 値ではなく関数を渡す。確認を出した後に走査が始まることがあり、「はい」を押したときにもう一度調べるため
            Settings.Backups.IsScanRunning = () => IsScanRunning;
        }
        FirstRun = new FirstRunSetupViewModel(this);
        IsGameDirRegistered = () => !OperatingSystem.IsWindows()
                                    || !string.IsNullOrWhiteSpace(Settings.GamePaths.ReadGameDir());
        ApplyAutoMonitor();
        Apply(control.Snapshot());
    }

    /// <summary>「監視」のボタンの文字。動いているかは文字ではなく左の印（丸か四角）で示す。</summary>
    [ObservableProperty]
    public partial string MonitorText { get; set; } = NameOf(LaunchKind.Monitor) + ": OFF";

    [ObservableProperty]
    public partial bool IsMonitorRunning { get; set; }

    [ObservableProperty]
    public partial bool IsWatchRunning { get; set; }

    /// <summary>監視がプレイを記録している途中か。アプリ本体はゲームのメモリを読まず、子プロセスの出力から判断する（<see cref="TH09.Record.MonitorLines.SessionMark"/>）。</summary>
    [ObservableProperty]
    public partial bool IsMonitorSessionOpen { get; set; }

    /// <summary>プレイの途中で監視を止めてよいかの確認を出しているか。</summary>
    [ObservableProperty]
    public partial bool IsMonitorStopConfirmOpen { get; set; }

    /// <summary>監視の開始を設定に任せているか（<c>auto_monitor_on_game</c>）。</summary>
    [ObservableProperty]
    public partial bool IsMonitorAuto { get; set; }

    /// <summary>「監視」を押せるか。</summary>
    [ObservableProperty]
    public partial bool CanToggleMonitor { get; set; } = true;

    /// <summary>一括登録を始められるか。一括登録か走査が動いている間は始められない。</summary>
    [ObservableProperty]
    public partial bool CanImport { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsImportBarVisible), nameof(IsScanFormImportVisible))]
    public partial bool IsImportRunning { get; set; }

    /// <summary>一括登録の進み具合と「停止」を上段に出すか。走査のウィンドウを開いている間はその中に同じ表示があるので出さない。</summary>
    public bool IsImportBarVisible => IsImportRunning && !IsScanFormOpen;

    /// <summary>一括登録の進み具合がまだ届いていないときに上段に出す文字。</summary>
    internal const string ImportBarRunningLabel = "一括登録: 実行中";

    /// <summary>一括登録の進み具合がまだ届いていないときに走査のウィンドウに出す文字。</summary>
    internal const string ImportFormRunningLabel = "登録中";

    /// <summary>一括登録の進み具合が届いているか。届くまではバーを出さない。</summary>
    [ObservableProperty]
    public partial bool HasImportProgress { get; set; }

    /// <summary>一括登録のバーの現在の値（本数）。</summary>
    [ObservableProperty]
    public partial int ImportProgressCurrent { get; set; }

    /// <summary>一括登録のバーの最大値（本数）。</summary>
    [ObservableProperty]
    public partial int ImportProgressTotal { get; set; } = 1;

    /// <summary>上段に出す一括登録の進み具合の文字。</summary>
    [ObservableProperty]
    public partial string ImportBarText { get; set; } = "";   // コンストラクターのApplyが入れる

    /// <summary>走査のウィンドウに出す一括登録の進み具合の文字。</summary>
    [ObservableProperty]
    public partial string ImportFormText { get; set; } = "";

    /// <summary>一括登録中に「走査準備」を押せない理由。走査のウィンドウに出す。</summary>
    public const string ImportBlocksScanNote = "リプレイの登録が終了するまで走査を開始できません。";

    public string ImportBlocksScanText => L.T(ImportBlocksScanNote);

    /// <summary>一括登録の進み具合を走査のウィンドウに出すか。予定のウィンドウを開いている間はそちらに出す。</summary>
    public bool IsScanFormImportVisible => IsImportRunning && !IsScanPlanOpen;

    /// <summary>本体DBを作ってよいかの確認を出しているか（<see cref="OfferFirstRunDb"/>）。</summary>
    [ObservableProperty]
    public partial bool IsFirstRunDbOpen { get; set; }

    /// <summary>確認に出す、本体DBを作る場所。</summary>
    [ObservableProperty]
    public partial string FirstRunDbPathText { get; set; } = "";

    /// <summary>上段の1行。失敗した理由か、監視の状況か、終わった子プロセスの結果を出す。</summary>
    /// <remarks>配布版にはログタブがないので失敗の理由と結果はここに出さないと利用者に伝わらない。</remarks>
    [ObservableProperty]
    public partial string LastResultText { get; set; } = "";

    /// <summary>バックアップの空き不足の確認を出しているか。</summary>
    [ObservableProperty]
    public partial bool IsDropFirstConfirmOpen { get; set; }

    /// <summary>バックアップの空き不足の確認の本文。</summary>
    [ObservableProperty]
    public partial string DropFirstConfirmText { get; set; } = "";

    public string DropFirstConfirmHeader => L.T(DropFirstConfirmTitle);

    public string MonitorStopConfirmHeader => L.T(MonitorStopConfirmTitle);

    public string MonitorStopConfirmText => L.T(MonitorStopConfirmMessage);

    public string FirstRunDbHeader => L.T(FirstRunDbTitle);

    /// <summary>本体DBを作ってよいかの確認の本文。</summary>
    public string FirstRunDbText => L.Pick(
        ja: FirstRunDbMessage,
        en: "There is no database for recording yet. Create it and register your replays?\n\n"
            + L.T(ImportExplainMessage));

    // ---- 走査 ---------------------------------------------------------------

    /// <summary>走査のウィンドウで選んだ設定。</summary>
    public ScanSettingsViewModel Scan { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsImportBarVisible))]
    public partial bool IsScanFormOpen { get; set; }

    [ObservableProperty]
    public partial bool IsScanRunning { get; set; }

    /// <summary>「停止」を押した後、走査の子プロセスが後始末をしている間か。この間は「停止」を押せない。</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopScanCommand))]
    public partial bool IsScanStopping { get; set; }

    /// <summary>走査の後始末の間に、進み具合の代わりに出す文字。</summary>
    internal const string ScanStoppingLabel = "走査: 停止中…";

    private bool CanStopScan() => !IsScanStopping;

    /// <summary>走査中はバックアップを消せないので走査が始まるか終わったら消せるかを調べ直す。</summary>
    partial void OnIsScanRunningChanged(bool value)
    {
        if (OperatingSystem.IsWindows()) Settings.Backups.NotifyScanChanged();
    }

    /// <summary>「走査準備」を押せるか。走査か一括登録が動いている間は始められない。</summary>
    [ObservableProperty]
    public partial bool CanStartScan { get; set; } = true;

    /// <summary>上段に出す走査の進み具合の文字。</summary>
    [ObservableProperty]
    public partial string ScanStatusText { get; set; } = ScanRunningText;

    /// <summary>走査の進み具合がまだ届いていないときに出す文字。</summary>
    internal const string ScanRunningLabel = "走査: 実行中";

    private static string ScanRunningText => L.T(ScanRunningLabel);

    /// <summary>走査の進み具合が届いているか。届くまではバーを出さない。</summary>
    [ObservableProperty]
    public partial bool HasScanProgress { get; set; }

    /// <summary>走査のバーの現在の値。走査中は本数、Layer 1の作り直し中はマッチの数。</summary>
    [ObservableProperty]
    public partial int ScanProgressCurrent { get; set; }

    /// <summary>走査のバーの最大値。単位は<see cref="ScanProgressCurrent"/>と同じ。</summary>
    [ObservableProperty]
    public partial int ScanProgressTotal { get; set; } = 1;

    public string ScanFormHeader => L.T(ScanFormTitle);

    // ---- 走査の予定のウィンドウ ----

    /// <summary>「走査準備」を押してから走査が始まるまでの段階。</summary>
    private enum PlanStage
    {
        /// <summary>予定のウィンドウを開いていない。</summary>
        None,
        /// <summary>「対象フォルダ」の未登録のリプレイを登録している。</summary>
        Registering,
        /// <summary>走査の本数と所要時間を調べている。</summary>
        Planning,
        /// <summary>予定か、予定を出せなかった理由を出している。</summary>
        Ready,
    }

    private PlanStage planStage;

    public const string ScanPlanTitle = "走査予定";

    /// <summary>走査の本数と所要時間を調べている間の文。</summary>
    internal const string ScanPlanningLabel = "走査するリプレイを確認中…";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsScanFormImportVisible))]
    public partial bool IsScanPlanOpen { get; set; }

    /// <summary>登録か予定の確認が終わるのを待っているか。<c>true</c>の間は進み具合だけを出す。</summary>
    [ObservableProperty]
    public partial bool IsScanPlanPreparing { get; set; }

    /// <summary>待っている間に出す文字。</summary>
    [ObservableProperty]
    public partial string ScanPlanStageText { get; set; } = "";

    /// <summary>登録の進み具合のバーを予定のウィンドウに出すか。</summary>
    [ObservableProperty]
    public partial bool HasScanPlanProgress { get; set; }

    /// <summary>本数と所要時間を出しているか。</summary>
    [ObservableProperty]
    public partial bool HasScanPlan { get; set; }

    /// <summary>予定のウィンドウの「走査開始」を押せるか。</summary>
    [ObservableProperty]
    public partial bool CanConfirmScan { get; set; }

    /// <summary>予定を調べる前に新しく登録したリプレイの件数の文。なければ空。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScanPlanImport))]
    public partial string ScanPlanImportLine { get; set; } = "";

    public bool HasScanPlanImport => ScanPlanImportLine.Length > 0;

    /// <summary>走査するリプレイが1本以上あるか。0本なら所要時間とファイル操作の行を出さない。</summary>
    [ObservableProperty]
    public partial bool HasScanPlanTargets { get; set; }

    [ObservableProperty]
    public partial string ScanPlanTargetLine { get; set; } = "";

    [ObservableProperty]
    public partial string ScanPlanHoursLine { get; set; } = "";

    [ObservableProperty]
    public partial string ScanPlanFilesLine { get; set; } = "";

    /// <summary>走査を始められない理由。予定を出せなかった理由か、対象が0件だった理由。なければ空。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScanPlanNote))]
    public partial string ScanPlanNoteText { get; set; } = "";

    public bool HasScanPlanNote => ScanPlanNoteText.Length > 0;

    /// <summary>予定を調べたときの設定の要約と、監視を止めることを伝える文。</summary>
    [ObservableProperty]
    public partial string ScanPlanSummaryText { get; set; } = "";

    public string ScanPlanHeader => L.T(ScanPlanTitle);

    public string ScanStopHowText => L.T(ScanStopHowMessage);

    // 予定のウィンドウを開いたときの設定とその要約。後ろにある走査のウィンドウはキーボードで変えられるので、最後までこの値を使う
    private ScanSettings? confirmedScanSettings;
    private string confirmedScanSummary = "";
    // 予定を調べる前の登録が失敗した理由。予定も出せなかったときに一緒に出す
    private string? planImportFailure;

    // ---- 設定 ---------------------------------------------------------------

    public AppSettingsViewModel Settings { get; } = new();

    [ObservableProperty]
    public partial bool IsSettingsFormOpen { get; set; }

    /// <summary>監視を切り替えるキー。ウィンドウが前面のときだけ使える。</summary>
    internal const Avalonia.Input.Key MonitorToggleKey = Avalonia.Input.Key.F9;

    // ---- 押したとき ----------------------------------------------------------

    /// <summary>ウィンドウを閉じる前の確認の文。閉じても記録が途切れなければ<c>null</c>で、確認しない。</summary>
    internal string? CloseConfirmText =>
        (IsScanRunning && !pendingScanPlan) || scanAfterMonitor is not null ? L.T(CloseWhileScanningMessage)
        : IsMonitorSessionOpen ? L.T(CloseWhileRecordingMessage)
        : null;

    /// <summary>監視を始めるか止める。ボタンとF9の両方から呼ぶ。</summary>
    /// <remarks>
    /// 自動監視のときに押して起動できるのは、再起動の上限まで異常終了が続いて止まっている場合と、起動できなかった場合だけ。動いている自動監視は止めない。
    /// プレイの記録中なら止める前に確認を出す。
    /// </remarks>
    [RelayCommand]
    private void ToggleMonitor()
    {
        // F9はボタンの状態に関係なく呼ばれるのでここでも調べる
        if (!CanToggleMonitor) return;
        if (IsMonitorAuto)
        {
            // 利用者が押して始めるので異常終了の回数を数え直す
            if (!autoHalted && !autoStartFailed) return;
            restart.Reset();
            autoHalted = false;
            restartNote = "";
            CanToggleMonitor = false;
            StartAutoMonitor();
            return;
        }
        if (IsMonitorRunning && IsMonitorSessionOpen)
        {
            IsMonitorStopConfirmOpen = true;
            return;
        }
        Toggle(LaunchKind.Monitor);
    }

    /// <summary>監視を止めずに確認を閉じる。</summary>
    [RelayCommand]
    private void CancelMonitorStop() => IsMonitorStopConfirmOpen = false;

    /// <summary>確認の「はい」。プレイの途中で監視を止める。</summary>
    [RelayCommand]
    private void ConfirmMonitorStop()
    {
        IsMonitorStopConfirmOpen = false;
        Toggle(LaunchKind.Monitor);
    }

    /// <summary>一括登録を始める。</summary>
    /// <remarks>
    /// 始められたら走査のウィンドウを閉じ、開発者版ではログタブに移る。始められなければ設定を直して押し直せるように開いたままにする。
    /// ログタブに移るには<see cref="INavigationService.TryShowTab"/>を使う。<see cref="INavigationService.ShowTab"/>はログタブのない配布版で例外を出す。
    /// </remarks>
    internal void StartImport()
    {
        // 確認を出している間に走査が始まることがあるのでもう一度調べる
        if (!CanImport) return;
        if (Scan.Directories.Count == 0)
        {
            failureText = NameOf(LaunchKind.ImportOnly) + ": " + L.T(NoFoldersSelectedMessage);
            LastResultText = failureText;
            return;
        }
        if (FoldersOutOfRangeReason() is { } outOfRangeReason)
        {
            failureText = NameOf(LaunchKind.ImportOnly) + ": " + outOfRangeReason;
            LastResultText = failureText;
            return;
        }
        if (LaunchImport(automatic: false) is not null) return;
        IsScanFormOpen = false;
        navigation.TryShowTab(ShellTab.Log);
    }

    /// <summary>一括登録の子プロセスを起動する。</summary>
    /// <param name="automatic">起動時の自動登録か「リロード」から呼んだか。起動できなかったときのログの文だけが変わる。</param>
    /// <returns>起動できなかった理由。起動できたら<c>null</c>。</returns>
    private string? LaunchImport(bool automatic)
    {
        try
        {
            lastImportWasForPlan = planStage == PlanStage.Registering;
            control.Start(LaunchKind.ImportOnly, ImportLaunchOptions());
            ClearFailure();
            return null;
        }
        catch (Exception ex)
        {
            LogSource.Error(Category, LogName(LaunchKind.ImportOnly)
                + (automatic ? "を自動で開始できませんでした: " : "を開始できませんでした: ") + ex.Message);
            ShowFailure(LaunchKind.ImportOnly, stopping: false, ex);
            return LastResultText;
        }
    }

    /// <summary>「対象フォルダ」に監視先（<see cref="TH09.Settings.Paths.ReplayWatchDirs"/>）でないフォルダがあれば始められない理由を返す。なければ<c>null</c>。</summary>
    private string? FoldersOutOfRangeReason()
    {
        var outside = Scan.OutOfRangeDirectories();
        if (outside.Count == 0) return null;
        return L.T(FoldersOutOfRangeMessageFormat, string.Join(", ", outside));
    }

    /// <summary>一括登録の子プロセスに渡す設定。登録するのは走査のウィンドウで選んだ「対象フォルダ」の中だけ。</summary>
    private LaunchOptions ImportLaunchOptions() => new()
    {
        Scan = new ScanSettings { Directories = [.. Scan.Directories], NoRecurse = Scan.NoRecurse },
    };

    /// <summary>初回設定（ゲームのフォルダ・プレイヤー名・データベース）。</summary>
    public FirstRunSetupViewModel FirstRun { get; }

    /// <summary>ゲームのフォルダが設定に登録されているか。診断が差し替える。</summary>
    internal Func<bool> IsGameDirRegistered { get; set; }

    /// <summary>起動したときにゲームのフォルダが未登録なら初回設定を、本体DBだけがなければ作成の確認を出す。</summary>
    /// <remarks>
    /// 自動監視を始める前に呼ぶ。監視の子プロセスは本体DBを作ってゲームのフォルダも登録するので後から調べると未登録だったことが分からない。
    /// 画像を撮る診断からは呼ばない。利用者の設定によって画像が変わってしまうため。
    /// 本体DBの場所が決まっていないときと一括登録を始められないときは何も出さない。
    /// </remarks>
    /// <param name="mainDbPath">本体DBの場所。決まっていなければ<c>null</c>。</param>
    internal void OfferFirstRunDb(string? mainDbPath)
    {
        bool offerable = !string.IsNullOrEmpty(mainDbPath) && CanImport;
        bool offer = offerable && !File.Exists(mainDbPath);
        bool setup = offerable && !IsGameDirRegistered();
        FirstRunDbPathText = offer ? L.T("作成場所: {0}", mainDbPath) : "";
        IsFirstRunDbOpen = offer && !setup;
        if (setup) FirstRun.Open(showDatabase: offer, mainDbPath);
        else FirstRun.Close();
    }

    /// <summary>設定に登録されているゲームのフォルダと、あれば「ユーザー側のデータ」のフォルダを「対象フォルダ」に足す。</summary>
    /// <remarks>初回は「対象フォルダ」が空で、そのままでは一括登録を始められない（<see cref="NoFoldersSelectedMessage"/>）。</remarks>
    internal void AddGameFoldersToScan()
    {
        var paths = Settings.GamePaths;
        if (paths.ReadGameDir() is not { Length: > 0 } gameDir) return;
        Scan.AddWatchRootDirectory(gameDir);
        if (paths.UserDataDir(Settings.VirtualStoreRootOverride) is { } userData)
            Scan.AddWatchRootDirectory(userData);
    }

    /// <summary>ゲームのフォルダを「対象フォルダ」に足して一括登録を始める。</summary>
    /// <param name="onlyIfEmpty">「対象フォルダ」が空のときだけ足すかどうか。利用者が選んだ一覧を変えたくないときに<c>true</c>にする。</param>
    internal void ImportWithGameFolders(bool onlyIfEmpty)
    {
        if (!onlyIfEmpty || Scan.Directories.Count == 0) AddGameFoldersToScan();
        StartImport();
    }

    /// <summary>起動したときに確認なしで一括登録を始める。設定の<c>auto_import_on_start</c>がオンのときだけ動く。</summary>
    /// <param name="mainDbPath">本体DBの場所。</param>
    internal void AutoImportExisting(string? mainDbPath)
    {
        // 設定を読むAppSettingsSourceがWindows専用（CA1416）
        if (!OperatingSystem.IsWindows() || !AppSettingsSource.Current.AutoImportOnStart) return;
        RegisterNewReplays(mainDbPath);
    }

    /// <summary>「対象フォルダ」の未登録のリプレイを確認なしで登録する。起動時の自動登録と「リロード」から呼ぶ。</summary>
    /// <remarks>
    /// 始められない条件に当てはまっても理由は出さない。登録だけを頼まれた操作ではないため。
    /// 走査のウィンドウは閉じず、ログタブにも移らない。結果は上段の1行に出る。
    /// 調べるのはこのアプリが始めた走査だけ。別のプロセスの走査とは重なることがあり、走査で一時的に置き換わるスロットのリプレイは登録する側（<c>TH09.Drive</c>の<c>ReplayWatchLoop</c>）が避ける。
    /// </remarks>
    /// <param name="mainDbPath">本体DBの場所。ファイルがなければ何もしない。新しく作るのは<see cref="OfferFirstRunDb"/>の確認か走査から。</param>
    internal void RegisterNewReplays(string? mainDbPath)
    {
        if (string.IsNullOrEmpty(mainDbPath) || !File.Exists(mainDbPath)) return;
        if (!CanImport || IsScanRunning) return;
        if (Scan.Directories.Count == 0) return;
        if (Scan.OutOfRangeDirectories().Count > 0) return;
        LaunchImport(automatic: true);
    }

    /// <summary>本体DBの作成の確認の「はい」。一括登録を始める。本体DBは登録する子プロセスが作る。</summary>
    [RelayCommand]
    private void ConfirmFirstRunDb()
    {
        IsFirstRunDbOpen = false;
        ImportWithGameFolders(onlyIfEmpty: true);
    }

    /// <summary>本体DBの作成の確認の「後で」。本体DBを作らずに閉じる。後から理由をたどれるようにログに残す。</summary>
    [RelayCommand]
    private void DeferFirstRunDb()
    {
        IsFirstRunDbOpen = false;
        LogSource.Info(Category, FirstRunDbTitle + ": 後で（まだ作っていません）");
    }

    /// <summary>走査のウィンドウを開く。</summary>
    [RelayCommand]
    private void OpenScan()
    {
        Scan.ReloadHitWindowDefaults();
        // 注意書きの文が速さの値で変わるので先に読み直す
        Scan.ReloadRunDefaults();
        // 前回の走査や設定の変更で注意書きが要らなくなっていることがある
        Scan.RefreshSaveDataNotice();
        IsScanFormOpen = true;
    }

    /// <summary>動いている一括登録を止める。</summary>
    /// <remarks>1本ずつ保存しているので登録済みの分は残る。最後まで調べた記録は残らず、次回は最初から調べ直す。</remarks>
    [RelayCommand]
    private void StopImport()
    {
        try
        {
            if (!control.Snapshot()[LaunchKind.ImportOnly].IsRunning) return;
            if (!control.Stop(LaunchKind.ImportOnly)) ShowStopFailure(LaunchKind.ImportOnly);
            else ClearFailure();
        }
        catch (Exception ex)
        {
            LogSource.Error(Category, LogName(LaunchKind.ImportOnly) + "を停止できませんでした: " + ex.Message);
            ShowFailure(LaunchKind.ImportOnly, stopping: true, ex);
        }
    }

    /// <summary>走査のウィンドウを閉じる。選んだ設定は残す。</summary>
    [RelayCommand]
    private void CloseScan()
    {
        IsScanFormOpen = false;
        CancelScan();
    }

    /// <summary>走査のウィンドウの「走査準備」。予定のウィンドウを開き、未登録のリプレイを登録してから走査の予定を出す。</summary>
    /// <remarks>
    /// 走査が始まるのは予定のウィンドウの「走査開始」（<see cref="ConfirmScan"/>）から。
    /// 1. 「対象フォルダ」の未登録のリプレイを登録する。未登録のリプレイがあると走査を始められないため
    /// 2. 登録が終わったら予定を調べる（<see cref="PlanAfterImport"/>）
    /// 3. 本数・所要時間・設定を出して「走査開始」を待つ（<see cref="ShowScanPlan"/>）
    /// </remarks>
    [RelayCommand]
    private void RequestScanRun()
    {
        if (!CanStartScan) return;
        planImportFailure = null;
        ScanPlanImportLine = "";
        confirmedScanSettings = null;
        confirmedScanSummary = Scan.Summary();
        if (!TryBuildScanSettings(out var settings, out string reason))
        {
            ShowScanPlan(null, reason);
            return;
        }
        // 走査はLayer 0に書くので縮小中は始められない。登録を待たせる前に伝える
        if (IsLayer0Compacting())
        {
            reason = L.T(ReplayOwnLabels.BlockedByCompact);
            failureText = NameOf(LaunchKind.Scan) + ": " + reason;
            LastResultText = failureText;
            ShowScanPlan(null, reason);
            return;
        }
        confirmedScanSettings = settings;
        SetPlanStage(PlanStage.Registering);
        if (LaunchImport(automatic: false) is { } failure) ShowScanPlan(null, failure);
    }

    /// <summary>予定のウィンドウの段階を変え、待っている間の表示をそろえる。</summary>
    private void SetPlanStage(PlanStage stage)
    {
        planStage = stage;
        IsScanPlanOpen = stage != PlanStage.None;
        IsScanPlanPreparing = stage is PlanStage.Registering or PlanStage.Planning;
        HasScanPlanProgress = stage == PlanStage.Registering && HasImportProgress;
        if (stage != PlanStage.Ready) CanConfirmScan = false;
        ScanPlanStageText = stage switch
        {
            PlanStage.Registering => ImportFormText,
            PlanStage.Planning => L.T(ScanPlanningLabel),
            _ => "",
        };
    }

    /// <summary>走査の前の登録が終わったので予定を調べ始める。</summary>
    private void PlanAfterImport()
    {
        // 登録の終了の通知が届いた後に「キャンセル」が押されたか、アプリを閉じている途中
        if (planStage != PlanStage.Registering || confirmedScanSettings is not { } settings) return;
        var snapshot = control.Snapshot();
        var import = snapshot[LaunchKind.ImportOnly];
        if (snapshot.IsDisposed || import.IsRunning) return;
        if (import.StoppedIntentionally)
        {
            CancelScan();
            return;
        }
        if (import.LastExitCode is int code && code != 0) planImportFailure = ExitText(import);
        else if (import.LastImportResultLine is { } result
                 && ScanProgressLines.TryParseImportAdded(result, out int count) && count > 0)
            ScanPlanImportLine = ChildLineText.ImportResult(result);
        SetPlanStage(PlanStage.Planning);
        StartScan(dryRun: true, settings with { DryRun = true });
    }

    /// <summary>監視を止めることを伝える文。監視が動いていなければ空。</summary>
    private string ScanMonitorNote() =>
        IsMonitorRunning
            // 英語では文の間に空白が要る
            ? "\n\n" + L.T(ScanStopsMonitorNote)
              + (IsMonitorSessionOpen ? L.Pick(ja: "", en: " ") + L.T(ScanStopsMonitorSessionNote) : "")
            : "";

    /// <summary>走査を始めずに予定のウィンドウを閉じる。走査のウィンドウは開いたまま残り、登録したリプレイも残る。</summary>
    [RelayCommand]
    private void CancelScan()
    {
        var stage = planStage;
        confirmedScanSettings = null;
        SetPlanStage(PlanStage.None);
        if (stage == PlanStage.Registering) StopImport();
        else if (stage == PlanStage.Planning) StopScan();
    }

    /// <summary>予定のウィンドウの「走査開始」。</summary>
    [RelayCommand]
    private void ConfirmScan()
    {
        // 予定を出している間に一括登録が始まることがあるのでもう一度調べる
        if (!CanConfirmScan || !CanStartScan || confirmedScanSettings is not { } confirmed) return;
        confirmedScanSettings = null;
        SetPlanStage(PlanStage.None);
        StartScan(dryRun: false, confirmed);
    }

    /// <summary>バックアップの空きが足りずに走査が止まったときに古いバックアップを先に消してよいかを聞く。</summary>
    private void OfferDropFirst(ScanProgressLines.BackupDropFirstOffer offer)
    {
        DropFirstConfirmText = L.T(DropFirstConfirmMessageFormat,
                                   offer.Need, offer.Free, Num(offer.OldCount), offer.OldSize);
        IsDropFirstConfirmOpen = true;
    }

    /// <summary>空き不足の確認の「はい」。古いバックアップを先に消す指定（<see cref="ScanSettings.DropOldBackupsFirst"/>）を足して、同じ設定で走査を始め直す。</summary>
    [RelayCommand]
    private void ConfirmDropFirst()
    {
        IsDropFirstConfirmOpen = false;
        // 確認を出している間に一括登録が始まることがあるのでもう一度調べる
        if (!CanStartScan) return;
        if (lastRealScanSettings is not { } last) return;
        LogSource.Info(Category, DropFirstConfirmTitle + ": 先に消してからバックアップを取り、走査を始め直します");
        StartScan(dryRun: false, last with { DropOldBackupsFirst = true, KeepOldBackups = false });
    }

    /// <summary>空き不足の確認の「いいえ」。バックアップを消さずに閉じる。</summary>
    [RelayCommand]
    private void CancelDropFirst()
    {
        IsDropFirstConfirmOpen = false;
        LogSource.Info(Category, DropFirstConfirmTitle + ": いいえ（古いバックアップは消していません）");
    }

    /// <summary>設定画面を開く。</summary>
    /// <remarks>この画面の外で変わる3つを開くたびに読み直す。古い一覧のまま保存するか消すとほかの所で足した分が失われるため。</remarks>
    [RelayCommand]
    private void OpenSettings()
    {
        // 走査のウィンドウが「追加の置き場」を足す
        Settings.RefreshReplayFolders();
        // リプレイタブの削除が登録しないリプレイを足す
        Settings.RefreshExcludedReplays();
        // 走査がバックアップを作り、古い方を消す
        Settings.Backups.Refresh();
        IsSettingsFormOpen = true;
    }

    /// <summary>設定画面を閉じ、保存していない変更を捨てる。残しておくと次に開いたときに保存済みの値に見える。</summary>
    [RelayCommand]
    private void CloseSettings()
    {
        IsSettingsFormOpen = false;
        Settings.ReloadCommand.Execute(null);
    }

    /// <summary>動いている走査を止める。子プロセスは後始末をしてから終わるのでそれまでは<see cref="IsScanStopping"/>が<c>true</c>になる。</summary>
    [RelayCommand(CanExecute = nameof(CanStopScan))]
    private void StopScan()
    {
        try
        {
            // Executeを直接呼ぶとCanExecuteは調べられない
            if (IsScanStopping) return;
            if (!control.Snapshot()[LaunchKind.Scan].IsRunning) return;
            if (!control.Stop(LaunchKind.Scan)) ShowStopFailure(LaunchKind.Scan);
            else ClearFailure();
        }
        catch (Exception ex)
        {
            LogSource.Error(Category, LogName(LaunchKind.Scan) + "を停止できませんでした: " + ex.Message);
            ShowFailure(LaunchKind.Scan, stopping: true, ex);
        }
    }

    // ---- 自動監視 -------------------------------------------------------------

    /// <summary>自動監視の子プロセスを起動できるようにする。本番の起動だけが呼ぶ。</summary>
    /// <remarks>画像を撮る診断（<c>--align-check</c>・<c>--shot-pages</c>・<c>--selftest</c>）は呼ばない。診断も本物の設定を読むので許すと本物の監視が始まる。呼ばなくてもボタンの文字と状態は設定どおりになる。</remarks>
    internal void AllowAutoMonitorStart()
    {
        autoStartAllowed = true;
        ApplyAutoMonitor();
    }

    /// <summary>設定の<c>auto_monitor_on_game</c>に合わせて監視の状態を変える。起動したときと設定が変わったときに呼ぶ。</summary>
    /// <remarks>
    /// オン: 監視が動いていなければ始める。子プロセスはゲームが起動するのを待ち、見つけると記録を始めるのでゲームがなくても起動してよい。
    /// オフ: 監視を手動に戻すだけで止めない。止めると設定を保存しただけで記録中のマッチが途切れる。
    /// </remarks>
    private void ApplyAutoMonitor()
    {
        // 設定を読むAppSettingsSourceがWindows専用（CA1416）
        bool auto = OperatingSystem.IsWindows() && AppSettingsSource.Current.AutoMonitorOnGame;
        if (!auto)
        {
            // 手動に戻したのに後から再起動しないように予定も取り消す
            CancelPendingRestart();
            restart.Reset();
            autoHalted = false;
            autoStartFailed = false;
            restartNote = "";
        }
        IsMonitorAuto = auto;
        RecomputeCanToggleMonitor();
        MonitorText = MonitorLabel(IsMonitorRunning, auto, IsScanRunning);
        if (auto) IsMonitorStopConfirmOpen = false;
        if (!auto || !autoStartAllowed || autoHalted) return;
        StartAutoMonitor();
    }

    /// <summary>自動監視の子プロセスを起動する。動いていれば何もしない。</summary>
    /// <remarks>
    /// Layer 0の縮小中と走査中は起動せず、終わってから起動する。
    /// 起動できなければ理由を上段に出し、「監視」を押せるようにする。実行ファイルがないなど待っても直らない理由が多いので自動では試し直さない。
    /// </remarks>
    private void StartAutoMonitor()
    {
        try
        {
            var now = control.Snapshot();
            if (now[LaunchKind.Monitor].IsRunning) return;
            // 縮小（VACUUM）の間はLayer 0に書けず、監視が記録に失敗することがある
            if (IsLayer0Compacting())
            {
                monitorDeferredByCompact = true;
                return;
            }
            // 走査中と走査の開始待ちの間は監視を起動しない。監視が動くと走査は「ほかのプロセスも同じDBに書いている」と判断して止まる。
            // 走査中でも異常終了した監視を再起動する予定の時刻が来るとここに入る
            if (now[LaunchKind.Scan].IsRunning || scanAfterMonitor is not null)
            {
                stoppedMonitorForScan = true;
                return;
            }
            control.Start(LaunchKind.Monitor);
            restart.Started(Clock());
            autoStartFailed = false;
            restartNote = "";
            ClearFailure();
            // ClearFailureは失敗の理由が出ていなければ何もしないのでrestartNoteを消した分をここで画面に反映する
            Apply(control.Snapshot());
        }
        catch (Exception ex)
        {
            LogSource.Error(Category,
                LogName(LaunchKind.Monitor) + "を自動で開始できませんでした: " + ex.Message);
            autoStartFailed = true;
            ShowFailure(LaunchKind.Monitor, stopping: false, ex);
            failureText += L.T("／ 「監視」を押すと再度開始します");
            LastResultText = failureText;
            RecomputeCanToggleMonitor();
        }
    }

    /// <summary>監視の子プロセスが終わったときに呼ぶ。自動監視が異常終了したのなら間を空けて再起動し、上限まで続いたらやめる（<see cref="AutoMonitorRestart"/>）。</summary>
    /// <remarks>アプリを閉じているとき（<see cref="DriveControlSnapshot.IsDisposed"/>）は再起動しない。アプリが終わった後に子プロセスだけが残るため。</remarks>
    private void OnMonitorExited(DriveControlSnapshot snapshot, DriveProcessState monitor)
    {
        if (snapshot.IsDisposed)
        {
            CancelPendingRestart();
            return;
        }
        if (!IsMonitorAuto || !autoStartAllowed || monitor.StoppedIntentionally) return;
        if (restart.OnUnintendedExit(Clock()) is TimeSpan delay)
        {
            // 診断が再起動の予定の文かをRestartWordで見分けるので日本語の文には必ず入れる
            restartNote = L.T("／ {0}秒後に再起動します（{1}回目 / {2}回）",
                              delay.TotalSeconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture),
                              restart.Attempts, AutoMonitorRestart.MaxAttempts);
            CancelPendingRestart();
            pendingRestart = RestartScheduler(delay, () =>
            {
                pendingRestart = null;
                StartAutoMonitor();
            });
            return;
        }
        autoHalted = true;
        RecomputeCanToggleMonitor();
        // 診断がRestartGaveUpWordで見分けるので日本語の文には必ず入れる
        restartNote = L.T("／ {0}回再起動しても異常終了が続いたため停止しました。「監視」を押すと再起動します", AutoMonitorRestart.MaxAttempts);
    }

    private void CancelPendingRestart()
    {
        pendingRestart?.Dispose();
        pendingRestart = null;
    }

    /// <summary>「監視」を押せるかを決め直す。自動監視が動いている間と走査中とLayer 0の縮小中は押せない。</summary>
    private void RecomputeCanToggleMonitor() =>
        CanToggleMonitor = (!IsMonitorAuto || autoHalted || autoStartFailed) && !IsScanRunning && !IsLayer0Compacting();

    /// <summary>Layer 0を縮小している最中か。リプレイタブの状態を<c>ShellViewModel.Create</c>がつなぐ。縮小中は監視と走査を始めない。</summary>
    internal Func<bool> IsLayer0Compacting { get; set; } = () => false;

    /// <summary>新規走査が動いているか。最後にLayer 0のファイルを入れ替えるのでこの間は被弾窓を開いてはいけない。</summary>
    internal bool IsNewScanRunning { get; private set; }

    /// <summary><see cref="IsNewScanRunning"/>が変わったときに起きる。詳細ビューが開いている被弾窓を閉じるのに使う。</summary>
    internal event Action? NewScanChanged;

    private void SetNewScan(bool value)
    {
        if (IsNewScanRunning == value) return;
        IsNewScanRunning = value;
        NewScanChanged?.Invoke();
    }

    /// <summary>Layer 0の縮小が始まったか終わったときに呼ぶ。終わったら見送っていた自動監視を起動する。</summary>
    internal void OnLayer0CompactChanged()
    {
        RecomputeCanToggleMonitor();
        if (IsLayer0Compacting() || !monitorDeferredByCompact) return;
        monitorDeferredByCompact = false;
        if (IsMonitorAuto && autoStartAllowed && !autoHalted) StartAutoMonitor();
    }

    // ---- Replay保存監視を監視に合わせる ----

    /// <summary>監視が始まるか終わったときにReplay保存監視も開始・停止する。</summary>
    /// <remarks>始めるのは設定の<c>watch_replays_with_monitor</c>がオンのときだけ。監視が終わったときは設定に関係なく止める。</remarks>
    private void SyncWatchToMonitor(bool wasRunning, bool isRunning, DriveControlSnapshot snapshot)
    {
        if (!OperatingSystem.IsWindows()) return;
        if (!wasRunning && isRunning)
        {
            if (AppSettingsSource.Current.WatchReplaysWithMonitor) StartWatchIfWanted(snapshot);
        }
        else if (wasRunning && !isRunning)
        {
            StopWatchIfRunning(snapshot);
        }
    }

    /// <summary>設定の<c>watch_replays_with_monitor</c>が変わったときにReplay保存監視を開始・停止する。</summary>
    private void ApplyWatchSync()
    {
        if (!OperatingSystem.IsWindows()) return;
        var snapshot = control.Snapshot();
        bool wanted = AppSettingsSource.Current.WatchReplaysWithMonitor;
        if (wanted && snapshot[LaunchKind.Monitor].IsRunning) StartWatchIfWanted(snapshot);
        else if (!wanted && snapshot[LaunchKind.Watch].IsRunning) StopWatchIfRunning(snapshot);
    }

    /// <summary>Replay保存監視が動いていなければ始める。</summary>
    private void StartWatchIfWanted(DriveControlSnapshot snapshot)
    {
        if (!snapshot[LaunchKind.Watch].CanStart) return;
        try
        {
            control.Start(LaunchKind.Watch);
        }
        catch (Exception ex)
        {
            LogSource.Error(Category,
                LogName(LaunchKind.Watch) + "を自動で開始できませんでした: " + ex.Message);
            ShowFailure(LaunchKind.Watch, stopping: false, ex);
        }
    }

    /// <summary>Replay保存監視が動いていれば止める。</summary>
    private void StopWatchIfRunning(DriveControlSnapshot snapshot)
    {
        if (!snapshot[LaunchKind.Watch].IsRunning) return;
        if (!control.Stop(LaunchKind.Watch)) ShowStopFailure(LaunchKind.Watch);
    }

    // ---- 中身 ---------------------------------------------------------------

    /// <summary>走査か、予定を調べるだけの走査（<c>--dry-run</c>）の子プロセスを起動する。</summary>
    /// <remarks>
    /// 1. 監視が動いていれば止め、終わるのを待つ（走査だけ）
    /// 2. 子プロセスを起動する。新規走査なら先に被弾窓を閉じさせる
    /// 3. 走査なら走査のウィンドウを閉じ、開発者版ではログタブに移る。予定を調べるだけなら、終わったときに予定のウィンドウに出す（<see cref="Apply"/>）
    /// 始められなかった理由は<see cref="LastResultText"/>に出す。予定を調べるだけなら予定のウィンドウにも出す。
    /// </remarks>
    /// <param name="dryRun">予定を調べるだけかどうか。</param>
    /// <param name="settings">走査の設定。</param>
    private void StartScan(bool dryRun, ScanSettings settings)
    {
        // 走査はLayer 0に書くので縮小中は始めない。予定を調べるだけなら何も書かないので始めてよい
        if (!dryRun && IsLayer0Compacting())
        {
            failureText = NameOf(LaunchKind.Scan) + ": " + L.T(ReplayOwnLabels.BlockedByCompact);
            LastResultText = failureText;
            return;
        }
        // 監視と走査は同時に本体DBに書けない。監視は停止を伝えても記録中のマッチを閉じるまで終わらない。
        // UIスレッドを止めて待たずに設定をscanAfterMonitorへ入れて戻り、監視が終わったらStartScanAfterMonitorが起動する
        if (!dryRun && IsMonitorRunning)
        {
            if (!control.Stop(LaunchKind.Monitor))
            {
                failureText = NameOf(LaunchKind.Scan) + ": " + L.T(ScanMonitorStopFailedMessage);
                LastResultText = failureText;
                return;
            }
            stoppedMonitorForScan = true;
            if (control.Snapshot()[LaunchKind.Monitor].IsRunning)
            {
                scanAfterMonitor = settings;
                IsScanFormOpen = false;
                failureText = "";
                Apply(control.Snapshot());
                return;
            }
        }
        // 新規走査は最後にLayer 0のファイルを入れ替えるので開いたままの被弾窓があると失敗する
        SetNewScan(!dryRun && settings.Run == ScanRun.ResetAll);
        bool previousWasPlan = lastScanWasPlan;
        lastScanWasPlan = dryRun;
        try
        {
            control.Start(LaunchKind.Scan, new LaunchOptions { Scan = settings });
            ClearFailure();
        }
        catch (Exception ex)
        {
            SetNewScan(false);
            lastScanWasPlan = previousWasPlan;
            LogSource.Error(Category, LogName(LaunchKind.Scan) + "を開始できませんでした: " + ex.Message);
            ShowFailure(LaunchKind.Scan, stopping: false, ex);
            // 走査が一度も動いていないのでApplyは走査の終了に気づかない。止めた監視はここで起動し直す
            if (stoppedMonitorForScan)
            {
                stoppedMonitorForScan = false;
                if (IsMonitorAuto && autoStartAllowed) StartAutoMonitor();
            }
            if (dryRun) ShowScanPlan(null, L.Pick(ja: ex.Message, en: "Could not start: " + ex.Message));
            return;
        }
        if (dryRun)
        {
            pendingScanPlan = true;
        }
        else
        {
            // 先に消す指定は1回だけのものなので外して覚える
            lastRealScanSettings = settings with { DropOldBackupsFirst = false };
            Scan.ResetRunOptions();
            IsScanFormOpen = false;
            navigation.TryShowTab(ShellTab.Log);
        }
    }

    /// <summary>監視が終わるのを待っていた走査を始める。</summary>
    private void StartScanAfterMonitor()
    {
        if (scanAfterMonitor is not { } settings) return;
        scanAfterMonitor = null;
        // アプリを閉じている途中に起動するとアプリが終わった後に子プロセスだけが残る
        if (control.Snapshot().IsDisposed) return;
        // StartScanが失敗するとApplyが呼ばれないことがあるので待っている間の表示を先に戻す
        Apply(control.Snapshot());
        StartScan(dryRun: false, settings);
    }

    /// <summary>走査のウィンドウの値から走査の設定を作る。作れなければ理由を上段にも出す。</summary>
    /// <param name="reason">作れなかった理由。</param>
    /// <returns>作れたかどうか。</returns>
    private bool TryBuildScanSettings(out ScanSettings settings, out string reason)
    {
        settings = ScanSettings.Default;
        reason = "";
        if (Scan.Directories.Count == 0) reason = L.T(NoFoldersSelectedMessage);
        else if (FoldersOutOfRangeReason() is { } outOfRangeReason) reason = outOfRangeReason;
        else if (Scan.TryBuild(dryRun: false, out var built, out string error, out string screenError))
        {
            settings = built!;
            return true;
        }
        else
        {
            // ログは画面の言語に関係なく日本語で残す
            LogSource.Error(Category, LogName(LaunchKind.Scan) + ": " + error);
            reason = screenError;
        }
        failureText = NameOf(LaunchKind.Scan) + ": " + reason;
        LastResultText = failureText;
        return false;
    }

    /// <summary>走査の予定か、予定を出せなかった理由を予定のウィンドウに出す。</summary>
    /// <remarks>
    /// 新規走査は自分で本体DBを作り直してリプレイを登録するので、予定を出せなくても始められるようにする。本体DBが壊れていて登録も予定も失敗するときに作り直せる。
    /// ほかの走査は、対象が1本以上あるときだけ始められる。
    /// </remarks>
    /// <param name="plan">予定の内容。出せなかったときは<c>null</c>。</param>
    /// <param name="failureText">予定を出せなかった理由。</param>
    /// <param name="zero">対象が0件だったときの内訳。</param>
    private void ShowScanPlan(ScanProgressLines.ScanPlanSummary? plan, string? failureText,
                              ScanProgressLines.ZeroTargetCounts? zero = null)
    {
        HasScanPlan = plan is not null;
        HasScanPlanTargets = plan is { TargetCount: > 0 };
        string note = "";
        if (plan is { } p)
        {
            ScanPlanTargetLine = ChildLineText.PlanTarget(p.TargetCount);
            ScanPlanHoursLine = ChildLineText.PlanHours(p.Hours);
            ScanPlanFilesLine = ChildLineText.PlanFiles(p.CopyCount, p.InSlotCount);
            if (p.TargetCount == 0)
                note = L.T("走査対象のリプレイはありません。") + (zero is { } z ? "\n" + ChildLineText.ZeroTargets(z) : "");
        }
        else
        {
            note = string.IsNullOrEmpty(failureText) ? L.T("走査の予定を読み込めませんでした。") : failureText;
            if (planImportFailure is { } import) note = import + "\n" + note;
        }
        ScanPlanNoteText = note;
        ScanPlanSummaryText = confirmedScanSummary + ScanMonitorNote();
        SetPlanStage(PlanStage.Ready);
        CanConfirmScan = confirmedScanSettings is { } settings
                         && (plan is { TargetCount: > 0 } || settings.Run == ScanRun.ResetAll);
    }

    /// <summary>子プロセスが動いていれば止め、止まっていれば始める。</summary>
    private void Toggle(LaunchKind kind)
    {
        bool wasRunning = false;
        try
        {
            var state = control.Snapshot()[kind];
            wasRunning = state.IsRunning;
            if (wasRunning)
            {
                // Stopは止められなくても例外を出さずにfalseを返すのでここで調べないと上段に何も出ない
                if (!control.Stop(kind))
                {
                    ShowStopFailure(kind);
                    return;
                }
            }
            else if (state.CanStart) control.Start(kind);
            ClearFailure();
        }
        catch (Exception ex)
        {
            LogSource.Error(Category, LogName(kind) + "を切り替えられませんでした: " + ex.Message);
            ShowFailure(kind, stopping: wasRunning, ex);
        }
    }

    /// <summary>止められなかったことを上段に出す。</summary>
    private void ShowStopFailure(LaunchKind kind)
    {
        failureText = L.T("{0}: 停止できませんでした", NameOf(kind));
        LastResultText = failureText;
    }

    /// <summary>始められなかったか止められなかった理由を上段に出す。</summary>
    /// <param name="stopping">止めようとして失敗したかどうか。<c>false</c>なら始めようとして失敗した。</param>
    private void ShowFailure(LaunchKind kind, bool stopping, Exception ex)
    {
        failureText = stopping
            ? L.T("{0}: 停止できません（{1}）", NameOf(kind), ex.Message)
            : L.T("{0}: 開始できません（{1}）", NameOf(kind), ex.Message);
        LastResultText = failureText;
    }

    /// <summary>失敗の理由を消し、上段の1行を今の状態に戻す。</summary>
    private void ClearFailure()
    {
        if (failureText.Length == 0) return;
        failureText = "";
        Apply(control.Snapshot());
    }

    private void OnStateChanged(DriveControlSnapshot snapshot)
    {
        // UIスレッドで届いたらすぐに反映する。Postに回すとボタンを押した直後の表示が古いままになる。
        // 別のスレッドで届いたら反映するときに状態を読み直す。届いたときの状態を使うと後から届いた新しい状態を古い状態で上書きすることがある。
        // 例: 走査を始める前の状態を後から反映すると「走査が終わった」と誤って判断し、監視を始めてしまう
        if (Dispatcher.UIThread.CheckAccess()) Apply(snapshot);
        else Dispatcher.UIThread.Post(() => Apply(control.Snapshot()));
    }

    /// <summary>子プロセスの状態を画面に反映し、始まったか終わったものがあればその後の処理をする。</summary>
    /// <remarks>
    /// 状態が変わらなくても何度も呼ばれる。終わったときの処理を2回しないように<see cref="monitorSeenRunning"/>などで判断する。
    /// UIスレッドで呼ぶ。監視と走査を起動する処理は<see cref="Apply"/>を呼ぶ。ここから直接呼ぶと入れ子になるので<c>Dispatcher.UIThread.Post</c>で後に回す。
    /// </remarks>
    private void Apply(DriveControlSnapshot snapshot)
    {
        var monitor = snapshot[LaunchKind.Monitor];
        bool wasMonitorRunning = IsMonitorRunning;
        IsMonitorRunning = monitor.IsRunning;
        IsMonitorSessionOpen = monitor.SessionOpen;
        IsWatchRunning = snapshot[LaunchKind.Watch].IsRunning;
        IsImportRunning = snapshot[LaunchKind.ImportOnly].IsRunning;
        IsScanRunning = snapshot[LaunchKind.Scan].IsRunning;
        if (!IsScanRunning) SetNewScan(false);
        MonitorText = MonitorLabel(IsMonitorRunning, IsMonitorAuto, IsScanRunning);
        // 一括登録と走査は同時に動かさない。監視が終わるのを待っている走査があるときも始めさせない
        CanImport = snapshot[LaunchKind.ImportOnly].CanStart && !IsScanRunning && scanAfterMonitor is null;
        CanStartScan = snapshot[LaunchKind.Scan].CanStart && !IsImportRunning && scanAfterMonitor is null;
        RecomputeCanToggleMonitor();
        ApplyScanProgress(snapshot[LaunchKind.Scan].ScanProgress);
        // 停止を伝えた後の進み具合は残りの時間の目安にならないので「停止中」に替える
        IsScanStopping = snapshot[LaunchKind.Scan].Stopping;
        if (IsScanStopping) ScanStatusText = L.T(ScanStoppingLabel);
        ApplyImportProgress(snapshot[LaunchKind.ImportOnly].ScanProgress);
        // 確認を出している間に監視が自分で終わったら確認も閉じる
        if (!IsMonitorRunning) IsMonitorStopConfirmOpen = false;
        SyncWatchToMonitor(wasMonitorRunning, monitor.IsRunning, snapshot);
        FirstRun.PickUpRegisteredGameDir();
        if (monitor.IsRunning) monitorSeenRunning = true;
        else if (monitorSeenRunning)
        {
            monitorSeenRunning = false;
            OnMonitorExited(snapshot, monitor);
            // 走査が待っていた監視が終わった
            if (scanAfterMonitor is not null) Dispatcher.UIThread.Post(StartScanAfterMonitor);
        }
        var scanState = snapshot[LaunchKind.Scan];
        if (scanState.IsRunning) scanSeenRunning = true;
        else if (scanSeenRunning)
        {
            scanSeenRunning = false;
            // 走査のために止めた監視を起動し直す。手動で始めた監視は戻さない
            if (stoppedMonitorForScan)
            {
                stoppedMonitorForScan = false;
                if (IsMonitorAuto && autoStartAllowed && !snapshot[LaunchKind.Monitor].IsRunning)
                    Dispatcher.UIThread.Post(StartAutoMonitor);
            }
            // 空きが足りないという出力の後、必ず0以外の終了コードで終わる。両方そろったときだけ聞く
            if (!pendingScanPlan && scanState.LastDropFirstOffer is { } offer
                && !scanState.StoppedIntentionally
                && scanState.LastExitCode is int offerExit && offerExit != 0)
                OfferDropFirst(offer);
            // 強制終了した走査は結果を出力していないので終了のウィンドウを出さない
            if (!pendingScanPlan
                && !(scanState.StoppedIntentionally && scanState.LastScanBatchResult is null
                     && scanState.LastNotReflected is null))
                ShowScanEnd(scanState);
            if (pendingScanPlan)
            {
                pendingScanPlan = false;
                // 利用者が止めたときは出さない。理由の部分は子プロセスの出力なので英語の画面でも日本語になる
                if (scanState.StoppedIntentionally) CancelScan();
                else if (planStage == PlanStage.Planning)
                    ShowScanPlan(scanState.LastScanPlan,
                        scanState.LastFailureLine is { } failureLine
                            ? L.Pick(ja: failureLine, en: "Scan plan unavailable: " + failureLine)
                            // 正常に終わったのに予定の行がなければ、ShowScanPlanが読み込めなかったことを伝える
                            : scanState.LastExitCode is int planCode && planCode != 0
                                ? L.T("走査の予定を確認できませんでした（{0}）。", CodeText(LaunchKind.Scan, planCode))
                                : null,
                        scanState.LastZeroTargets);
            }
            else
            {
                RaiseDbUpdated(DbUpdateCause.ScanEnded);
            }
        }
        if (snapshot[LaunchKind.ImportOnly].IsRunning) importSeenRunning = true;
        else if (importSeenRunning)
        {
            importSeenRunning = false;
            RaiseDbUpdated(DbUpdateCause.ImportEnded);
            if (planStage == PlanStage.Registering) Dispatcher.UIThread.Post(PlanAfterImport);
        }
        if (monitor.SessionOpen)
        {
            monitorSessionWasOpen = true;
            monitorHadSessionThisRun = true;
        }
        else if (monitorSessionWasOpen)
        {
            monitorSessionWasOpen = false;
            RaiseDbUpdated(DbUpdateCause.PlayEnded);
        }
        // 監視を止めると子プロセスは記録を閉じたと出力した後に、1ラウンドも終わっていないマッチを消す（InterruptedMatch）。
        // 閉じたときの読み直しだけでは消えたマッチが画面に残るので子プロセスが終わったときにもう1回知らせる
        if (!monitor.IsRunning && monitorHadSessionThisRun)
        {
            monitorHadSessionThisRun = false;
            RaiseDbUpdated(DbUpdateCause.PlayEnded);
        }
        var watchRegistered = snapshot[LaunchKind.Watch].WatchRegisteredTotal;
        if (watchRegistered != watchRegisteredSeen)
        {
            watchRegisteredSeen = watchRegistered;
            RaiseDbUpdated(DbUpdateCause.ReplayRegistered);
        }
        // 上段の1行は、失敗の理由、監視を待っていること、動いている監視の状況、終わった子プロセスの結果の順に優先する
        LastResultText = failureText.Length > 0 ? failureText
            : scanAfterMonitor is not null ? NameOf(LaunchKind.Scan) + ": " + L.T(ScanWaitsForMonitorNote)
            : monitor is { IsRunning: true, LastNoticeLine: { } notice }
                ? NameOf(LaunchKind.Monitor) + ": " + ChildLineText.Notice(notice)
                : string.Join(L.Pick(ja: " ／ ", en: " / "),
                              snapshot.Processes.Where(p => p.LastExitCode is not null
                                                          && !ShownInPlanWindow(p))
                                  .Select(p => p.Kind == LaunchKind.RestoreSlots ? RestoreText(p) : ExitText(p))
                                  .OfType<string>())
                  + restartNote;
    }

    /// <summary>走査の進み具合を上段の文字とバーに反映する。<c>null</c>ならバーを隠す。</summary>
    private void ApplyScanProgress(ScanProgressLines.Mark? progress)
    {
        if (progress is not { } mark)
        {
            HasScanProgress = false;
            ScanStatusText = ScanRunningText;
            return;
        }
        HasScanProgress = true;
        ScanProgressCurrent = mark.Current;
        ScanProgressTotal = mark.Total;
        // 新規走査では走査の前にリプレイの登録が入る。
        // Layer 1の文字は、ウィンドウを下限の幅にしたときに「停止」が右にはみ出さない長さにしてある
        ScanStatusText = mark.Phase switch
        {
            ScanProgressLines.Phase.Scanning => L.T("走査{0} / {1}本", Num(mark.Current), Num(mark.Total)),
            ScanProgressLines.Phase.Importing
                => L.T("一括登録{0} / {1}本", Num3(mark.Current), Num3(mark.Total)),
            _ => L.T("Layer 1作り直し{0} / {1}", Num(mark.Current), Num(mark.Total)),
        };
    }

    /// <summary>一括登録の進み具合を上段・走査のウィンドウ・予定のウィンドウに反映する。<c>null</c>ならバーを隠す。</summary>
    private void ApplyImportProgress(ScanProgressLines.Mark? progress)
    {
        SetImportProgress(progress);
        if (planStage != PlanStage.Registering) return;
        ScanPlanStageText = ImportFormText;
        HasScanPlanProgress = HasImportProgress;
    }

    private void SetImportProgress(ScanProgressLines.Mark? progress)
    {
        if (progress is not { Phase: ScanProgressLines.Phase.Importing } mark)
        {
            HasImportProgress = false;
            ImportBarText = L.T(ImportBarRunningLabel);
            ImportFormText = L.T(ImportFormRunningLabel);
            return;
        }
        HasImportProgress = true;
        ImportProgressCurrent = mark.Current;
        ImportProgressTotal = mark.Total;
        ImportBarText = L.T("一括登録{0} / {1}本", Num3(mark.Current), Num3(mark.Total));
        ImportFormText = L.T("登録中 {0} / {1}本", Num3(mark.Current), Num3(mark.Total));
    }

    /// <summary>3桁ごとに区切った整数。一括登録は数千本になるので使う。</summary>
    private static string Num3(int value)
        => value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>画像を撮るために一括登録中の表示にする。子プロセスは起動しない。<c>null</c>なら元に戻す。</summary>
    internal void PreviewImportProgressForShot(ScanProgressLines.Mark? progress)
    {
        IsImportRunning = progress is not null;
        CanStartScan = progress is null;
        ApplyImportProgress(progress);
    }

    private static string Num(int value)
        => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>画像を撮るために走査中の表示にする。子プロセスは起動しない。<c>null</c>なら元に戻す。</summary>
    internal void PreviewScanProgressForShot(ScanProgressLines.Mark? progress)
    {
        IsScanRunning = progress is not null;
        ApplyScanProgress(progress);
    }

    /// <summary>画像を撮るために走査の停止中の表示にする。子プロセスは起動しない。<paramref name="stopping"/>が<c>false</c>なら元に戻す。</summary>
    internal void PreviewScanStoppingForShot(ScanProgressLines.Mark? progress, bool stopping)
    {
        PreviewScanProgressForShot(stopping ? progress : null);
        IsScanStopping = stopping;
        if (stopping) ScanStatusText = L.T(ScanStoppingLabel);
    }

    /// <summary>予定のウィンドウに結果を出した子プロセスか。上段の1行には出さない。</summary>
    private bool ShownInPlanWindow(DriveProcessState p) => p.Kind switch
    {
        LaunchKind.Scan => lastScanWasPlan,
        LaunchKind.ImportOnly => lastImportWasForPlan && (p.LastExitCode == 0 || p.StoppedIntentionally),
        _ => false,
    };

    /// <summary>終わった子プロセスの結果を1行にする。</summary>
    /// <remarks>
    /// 上段は幅が足りないと後ろから省略されるので、どう終わったかを先に書き、内訳と理由を後ろに付ける。
    /// 一括登録: 新しく登録した件数
    /// 走査: 結果の内訳（<see cref="ScanBatchExitText"/>）。対象が0件なら対象から外れた理由ごとの件数
    /// 利用者が止めたとき: <see cref="StoppedText"/>
    /// エラー: 子プロセスが最後に出力した行と、名前を付けた終了コード（<see cref="CodeText"/>）
    /// </remarks>
    private static string ExitText(DriveProcessState p)
        => p.Kind == LaunchKind.ImportOnly && !p.StoppedIntentionally && p.LastExitCode == 0
                && p.LastImportResultLine is { } result
            ? L.T("{0}: 正常に終了しました。{1}", NameOf(p.Kind), ChildLineText.ImportResult(result))
        : p.Kind == LaunchKind.Scan && !p.StoppedIntentionally
                && p.LastScanBatchResult is { } batch
            ? ScanBatchExitText(p, batch)
        : p.Kind == LaunchKind.Scan && !p.StoppedIntentionally
                && p.LastZeroTargets is { } zero
            ? NameOf(p.Kind) + ": " + L.T("走査対象のリプレイはありません。") + L.Pick(ja: "", en: " ")
              + ChildLineText.ZeroTargets(zero)
              + (p.LastExitCode is int zeroCode && zeroCode != 0 ? L.T("（{0}）", CodeText(p.Kind, zeroCode)) : "")
        : p.StoppedIntentionally ? NameOf(p.Kind) + ": " + L.T(StoppedText)
        : p.LastExitCode is not int code || code == 0 ? L.T("{0}: 正常に終了しました", NameOf(p.Kind))
            : p.LastFailureLine is { } line
                ? L.T("{0}: エラーで終了しました。{1}（{2}）", NameOf(p.Kind), line, CodeText(p.Kind, code))
                : L.T("{0}: エラーで終了しました（{1}）", NameOf(p.Kind), CodeText(p.Kind, code));

    /// <summary>終了コードに名前を付けた文字（「終了コード1: 処理の失敗」）。番号だけでは利用者に意味が分からないため。</summary>
    private static string CodeText(LaunchKind kind, int code)
        => L.T("終了コード{0}: {1}", code, L.T(ChildExit.CodeName(kind, code)));

    /// <summary>起動したときに行う退避したリプレイの復元の結果を1行にする。出すものがなければ<c>null</c>。</summary>
    /// <remarks>ゲームのフォルダが未登録だと必ず失敗するのでそのときの失敗は出さない。</remarks>
    private string? RestoreText(DriveProcessState p)
    {
        if (p.RestoredSlots is { } names) return L.T("前回の走査で退避したリプレイを元に戻しました: {0}", names);
        if (p.RestoredCount > 0) return L.T("前回の走査で退避したリプレイを元に戻しました（{0}件）", Num(p.RestoredCount));
        return p.LastExitCode is int code && code != 0 && !p.StoppedIntentionally && IsGameDirRegistered()
            ? ExitText(p)
            : null;
    }

    /// <summary>走査の結果の内訳を1行にする。</summary>
    /// <remarks>
    /// 済: 記録できて照合も一致した
    /// 不一致: 記録できたが照合が一致しなかった
    /// 失敗: 記録できなかった
    /// 中身が空: 再生は終わったが記録に中身がなかった
    /// 未処理: 走査しないうちに終わった
    /// </remarks>
    private static string ScanBatchExitText(DriveProcessState p, ScanProgressLines.BatchOutcome batch)
    {
        // 終了コードの1と2は内訳の本数から理由が分かるので、番号ではなく理由を書く
        var how = p.LastNotReflected is not null ? L.T("走査の結果を反映できませんでした。")
            : p.LastScanStopReason is not null ? L.T("途中で停止しました。")
            : batch.Failed + batch.Empty > 0 ? L.T("終了しました（記録できなかったリプレイがあります）。")
            : batch.Mismatch > 0 ? L.T("終了しました（照合不一致のリプレイがあります）。")
            : p.LastExitCode is int code && code != 0
                ? L.T("エラーで終了しました（{0}）。", CodeText(p.Kind, code))
                : L.T("正常に終了しました。");
        var text = L.T("{0}: {1}済{2} / 不一致{3} / 失敗{4} / 中身が空{5} / 未処理{6}（全{7}件）",
                       NameOf(p.Kind), how, Num(batch.Ok), Num(batch.Mismatch), Num(batch.Failed),
                       Num(batch.Empty), Num(batch.Skipped), Num(batch.Total));
        if (p.LastScanStopReason is { } reason) text += L.T(" ／ 停止理由: {0}", StopReasonText(reason));
        return text;
    }

    /// <summary>画像を撮るために監視中の表示にする。子プロセスは起動しない。次に状態が届くと元に戻る。</summary>
    internal void PreviewRunningForShot(bool running)
    {
        IsMonitorRunning = running;
        MonitorText = MonitorLabel(running, IsMonitorAuto, IsScanRunning);
    }

    /// <summary>画像を撮るために監視を止める確認を出す。</summary>
    internal void PreviewMonitorStopConfirmForShot(bool open) => IsMonitorStopConfirmOpen = open;

    /// <summary>画像を撮るために予定のウィンドウを出す。</summary>
    internal void PreviewScanPlanForShot(ScanProgressLines.ScanPlanSummary? plan, string? failureText)
    {
        confirmedScanSettings = ScanSettings.Default;
        confirmedScanSummary = Scan.Summary();
        ShowScanPlan(plan, failureText);
    }

    /// <summary>画像を撮るために、予定のウィンドウを登録の途中の表示にする。子プロセスは起動しない。</summary>
    internal void PreviewScanPrepareForShot(ScanProgressLines.Mark progress)
    {
        SetPlanStage(PlanStage.Registering);
        ApplyImportProgress(progress);
    }

    /// <summary>画像を撮るために上段の1行を差し替える。次に状態が届くと元に戻る。</summary>
    internal void PreviewLastResultTextForShot(string text) => LastResultText = text;

    /// <summary>画像を撮るために走査の結果の内訳を上段に出す。</summary>
    internal void PreviewScanBatchResultForShot(ScanProgressLines.BatchOutcome batch)
        => LastResultText = ScanBatchExitText(new DriveProcessState(LaunchKind.Scan, false, true, 0, null), batch);

    /// <summary>「監視」のボタンの文字。押せない理由があれば後ろに付ける。走査中と自動の両方に当てはまるときは走査中と出す。</summary>
    private static string MonitorLabel(bool running, bool auto, bool scanRunning)
    {
        _ = running;
        if (scanRunning) return L.T("監視: {0}", L.T(ScanBlocksMonitorWord));
        return auto ? L.T("監視: {0}", L.T(AutoWord)) : NameOf(LaunchKind.Monitor);
    }

    /// <summary>画面に出す子プロセスの名前。</summary>
    private static string NameOf(LaunchKind kind) => kind switch
    {
        LaunchKind.Monitor => L.T(DriveProcessController.MonitorName),
        LaunchKind.Watch => L.T(DriveProcessController.WatchName),
        LaunchKind.ImportOnly => L.T(DriveProcessController.ImportName),
        LaunchKind.Scan => L.T(DriveProcessController.ScanName),
        LaunchKind.RestoreSlots => L.T(DriveProcessController.RestoreName),
        _ => kind.ToString(),
    };

    /// <summary>ログに出す子プロセスの名前。画面の言語に関係なく日本語にする。</summary>
    private static string LogName(LaunchKind kind) => DriveProcessController.Name(kind);
}
