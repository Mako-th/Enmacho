using TH09.Launch;
using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>1種類の子プロセスの状態。画面はプロセスのハンドルを使わずこの値だけを見る。</summary>
/// <remarks>
/// 子の出力から読み取る項目は読めた行が届いたときだけ変わる。読めない行や途中で切れた行では変わらない。
/// 読み取った項目は子が終わっても残り、次の子を起動すると<c>null</c>に戻る。<paramref name="SessionOpen"/>と<paramref name="ScanProgress"/>は子が終わると消える。
/// <paramref name="LastExitCode"/>・<paramref name="LastFailureLine"/>・<paramref name="StoppedIntentionally"/>は次の子が終わるまで残る。
/// </remarks>
/// <param name="LastFailureLine">子が最後に出した空でない行。意図せず0以外の終了コードで終わったときだけ入る。画面に失敗の理由として出す。</param>
/// <param name="StoppedIntentionally">最後に終わった子を利用者かアプリが止めたか。強制終了した子の終了コードは-1になるので区別しないと画面に異常終了と出てしまう。</param>
/// <param name="SessionOpen">マッチを記録中か。監視の子が出す行（<see cref="MonitorLines.SessionMark"/>）で判断する。</param>
/// <param name="LastNoticeLine">監視の子が最後に出した、状態の変化を知らせる行（<see cref="MonitorLines.IsNotice"/>）。画面の上段に出す。</param>
/// <param name="ScanProgress">走査かLayer 1の作り直しの進み具合。まだ1行も読めていなければ<c>null</c>。</param>
/// <param name="LastImportResultLine">一括登録で新しく登録した本数の行（<see cref="ScanProgressLines.ImportAdded"/>）。配布版にはログのタブがないので画面の上段に出す。</param>
/// <param name="LastScanPlan">走査予定の確認（<c>--dry-run</c>）の要約。子が終わった後に予定のウィンドウに出す。</param>
/// <param name="LastScanBatchResult">一括走査（<c>--batch</c>）の結果の内訳。</param>
/// <param name="LastScanStopReason">一括走査が途中で止まった理由。最後まで進んだら<c>null</c>。</param>
/// <param name="LastDropFirstOffer">バックアップを置く空き容量が足りず、古いバックアップを先に消せば足りるという知らせ。</param>
/// <param name="LastZeroTargets">走査の対象が0件だったときの内訳。画面に出す文は<c>ChildLineText.ZeroTargets</c>が作る。</param>
/// <param name="LastSaveDataBackup">走査の前に取ったゲームのセーブデータのバックアップの結果。走査の終わりのウィンドウに保存した場所を出す。</param>
/// <param name="LastSaveDataCompare">走査の後にセーブデータをバックアップと比べた結果。<c>null</c>は比べていないという意味で「変わっていない」ではない。</param>
/// <param name="LastUnregisteredCount">未登録のリプレイがあって走査を始めなかったときの未登録の本数。</param>
/// <param name="LastSaveDataBackupFailure">セーブデータのバックアップを取れず走査を始めなかった理由。</param>
/// <param name="LastBatchMinutes">一括走査にかかった時間（分）。</param>
/// <param name="LastHitWindowsLost">被弾窓の一部を記録できなかったリプレイの本数。なければ<c>null</c>。</param>
/// <param name="LastNotReflected">新規走査の結果を反映できなかったときの内容。</param>
/// <param name="Stopping">停止を要求したが、子がまだ後始末をしているか。画面は「停止中」と出して停止を押せなくする。走査では長く続くことがある。監視ではマッチを閉じる間だけ続く。</param>
/// <param name="WatchRegisteredTotal">Replay保存監視がリプレイを登録した回数の合計。新しい子を起動しても0に戻らない。画面は前に見た値と違えば本体DBが更新されたと判断する。</param>
/// <param name="RestoredSlots">前回の走査が退避したままだったリプレイを戻したスロットのファイル名。複数あれば「, 」で並べる。</param>
/// <param name="RestoredCount">退避したままだったリプレイを戻した件数。利用者のファイルを別名で残したときは<paramref name="RestoredSlots"/>に名前が入らないので件数も使う。</param>
internal sealed record DriveProcessState(LaunchKind Kind, bool IsRunning, bool CanStart, int? LastExitCode,
                                         string? LastFailureLine, bool StoppedIntentionally = false,
                                         bool SessionOpen = false, string? LastNoticeLine = null,
                                         ScanProgressLines.Mark? ScanProgress = null,
                                         string? LastImportResultLine = null,
                                         ScanProgressLines.ScanPlanSummary? LastScanPlan = null,
                                         ScanProgressLines.BatchOutcome? LastScanBatchResult = null,
                                         string? LastScanStopReason = null,
                                         int WatchRegisteredTotal = 0,
                                         ScanProgressLines.BackupDropFirstOffer? LastDropFirstOffer = null,
                                         ScanProgressLines.ZeroTargetCounts? LastZeroTargets = null,
                                         ScanProgressLines.SaveDataBackupSummary? LastSaveDataBackup = null,
                                         ScanProgressLines.SaveDataCompareSummary? LastSaveDataCompare = null,
                                         int? LastUnregisteredCount = null,
                                         string? LastSaveDataBackupFailure = null,
                                         double? LastBatchMinutes = null,
                                         int? LastHitWindowsLost = null,
                                         bool Stopping = false,
                                         ScanProgressLines.SwapFailure? LastNotReflected = null,
                                         string? RestoredSlots = null,
                                         int RestoredCount = 0);

/// <summary>ある時点のすべての子プロセスの状態。</summary>
internal sealed record DriveControlSnapshot(bool IsDisposed, IReadOnlyList<DriveProcessState> Processes)
{
    public DriveProcessState this[LaunchKind kind] => Processes[(int)kind];
}

/// <summary>アプリが起動した子プロセス（<c>TH09.Drive</c>）を管理し、出力をログに書いて状態の変化を画面に知らせる。</summary>
/// <remarks>
/// 同時に動かす子は種別ごとに1つだけ。
/// 子の出力と終了の通知は別のスレッドから届く。状態は<c>gate</c>の中で読み書きし、<see cref="StateChanged"/>は<c>gate</c>の外で呼ぶ。
/// </remarks>
internal sealed class DriveProcessController : IDisposable
{
    private const string Category = "起動";
    private readonly object gate = new();
    private readonly IDriveProcessLauncher launcher;
    private readonly Dictionary<LaunchKind, RunningChild> children = [];
    // 種別ごとの、最後に起動した子の状態。IsRunning・CanStart・StoppingはSnapshotLockedで決めるのでここの値は使わない
    // 子を起動するたびに作り直す。終わり方の3つ（終了コード・失敗の行・意図した停止か）は次の子が終わるまで残す
    private readonly Dictionary<LaunchKind, DriveProcessState> states = [];
    // DriveProcessState.WatchRegisteredTotalになる値。子を起動し直しても0に戻さない
    private readonly Dictionary<LaunchKind, int> watchRegisteredTotals = [];
    // 子の出力を全部ログファイルに残すか。診断では差し替える
    private readonly Func<bool> isDetailed;
    // アプリを閉じるときに子が終わるのを待つ上限。監視の子が後始末に使う時間と同じにする。走査の後始末の上限はもっと長いが、閉じる操作をそこまで待たせない
    private readonly TimeSpan closeWait;
    private bool disposed;

    public DriveProcessController() : this(new LaunchProcessLauncher()) { }

    internal DriveProcessController(IDriveProcessLauncher launcher, Func<bool>? isDetailed = null,
                                    TimeSpan? closeWait = null)
    {
        this.launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        // LogBriefはWindows専用なのでほかのOSでは全部残す
        this.isDetailed = isDetailed ?? (() => !OperatingSystem.IsWindows() || LogBrief.IsDetailed);
        this.closeWait = closeWait ?? LaunchOptions.DefaultMonitorStopGrace;
    }

    /// <summary>子の状態が変わった後に呼ばれる。UIスレッドとは限らない。</summary>
    public event Action<DriveControlSnapshot>? StateChanged;

    public DriveControlSnapshot Snapshot()
    {
        lock (gate) return SnapshotLocked();
    }

    /// <summary>子を起動する。同じ種別の子が動いていれば例外を出す。</summary>
    /// <param name="options">その種別の設定（走査なら<see cref="ScanSettings"/>）。<c>null</c>なら既定値。</param>
    public void Start(LaunchKind kind, LaunchOptions? options = null)
    {
        RunningChild child;
        while (true)
        {
            RunningChild? finished;
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (children.TryGetValue(kind, out var current))
                {
                    if (current.Handle.IsRunning)
                        throw new InvalidOperationException($"{kind}は既に動いています");
                    finished = current;
                }
                else
                {
                    var handle = launcher.Start(kind, options);
                    child = new RunningChild(kind, handle, ReceiveLine, ReceiveExit)
                    {
                        DryRun = options?.Scan?.DryRun == true,
                    };
                    child.Attach();
                    children.Add(kind, child);
                    var last = StateOf(kind);
                    states[kind] = Blank(kind) with
                    {
                        LastExitCode = last.LastExitCode,
                        LastFailureLine = last.LastFailureLine,
                        StoppedIntentionally = last.StoppedIntentionally,
                    };
                    break;
                }
            }

            // 前の子は終わっているが通知がまだ届いていない。片付けてからやり直す
            Complete(kind, finished);
        }

        LogSource.Info(Category, NameInLog(child) + "を開始しました");
        Publish();
        // イベントを登録する前に子が終わっていると終了の通知が来ないのでここで片付ける
        if (!child.Handle.IsRunning)
            Complete(kind, child);
    }

    /// <summary>子に停止を要求する。</summary>
    /// <returns>要求できたか。子は後始末をしてから終わることがある（<see cref="DriveProcessState.Stopping"/>）。</returns>
    public bool Stop(LaunchKind kind)
    {
        RunningChild? child;
        lock (gate)
        {
            if (!children.TryGetValue(kind, out child)) return false;
            child.StopRequested = true;
        }

        LogSource.Info(Category, NameInLog(child) + "の停止を要求しました");
        bool requested = child.Handle.RequestStop();
        if (!requested)
        {
            LogSource.Error(Category, Name(kind) + "を停止できませんでした");
            // 要求できなかったのでもう一度停止を押せるように「停止中」を取り消す
            lock (gate)
            {
                if (child.Handle.IsRunning) child.StopRequested = false;
            }
        }
        if (!child.Handle.IsRunning)
            Complete(kind, child);
        else
            Publish();
        return requested;
    }

    /// <summary>すべての子に停止を要求し、終わるのを待って片付ける。待っても終わらない子は強制終了する。</summary>
    /// <remarks>
    /// 先に全部の子へ要求し、合計で<c>closeWait</c>まで待つ。1つずつ要求して待つと子の数だけ時間がかかる。監視の子はこの間に記録中のマッチを閉じる。
    /// 呼び出したスレッドを止める。呼ぶのはウィンドウを閉じるとき（自動更新を含む）だけなのでUIスレッドで待ってよい。
    /// </remarks>
    public void Dispose()
    {
        RunningChild[] active;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            active = [.. children.Values];
            foreach (var child in active) child.StopRequested = true;
        }

        Publish();
        foreach (var child in active)
        {
            LogSource.Info(Category, "終了に伴い" + Name(child.Kind) + "の停止を要求しました");
            child.Handle.RequestStop();
        }
        var waited = System.Diagnostics.Stopwatch.StartNew();
        foreach (var child in active)
        {
            var rest = closeWait - waited.Elapsed;
            child.Handle.WaitForExit(rest > TimeSpan.Zero ? rest : TimeSpan.Zero);
            Complete(child.Kind, child);
        }
    }

    private void ReceiveLine(LaunchKind kind, RunningChild child, string line)
    {
        bool changed;
        bool keepInBrief;
        lock (gate)
        {
            if (!IsCurrent(kind, child)) return;
            // ログを減らさない設定でも毎行渡す。走査では前の行の内容で残すかが変わるため
            keepInBrief = child.KeepInBrief(line);
            // 空行を覚えると終わる直前の改行で失敗の理由が消えてしまう
            if (!string.IsNullOrWhiteSpace(line)) child.LastLine = line;
            var before = StateOf(kind);
            var s = before;
            if (SessionMark(line) is bool open) s = s with { SessionOpen = open };
            if (IsNotice(line)) s = s with { LastNoticeLine = line };
            if (ScanProgress(line) is { } mark) s = s with { ScanProgress = mark };
            // 0件は「新しいリプレイがなかった」という結果なので読めた行として扱う
            if (ImportResult(line) is { } importLine) s = s with { LastImportResultLine = importLine };
            if (ScanPlan(line) is { } scanPlan) s = s with { LastScanPlan = scanPlan };
            if (BatchOutcome(line) is { } batchOutcome) s = s with { LastScanBatchResult = batchOutcome };
            if (StopReason(line) is { } stopReason) s = s with { LastScanStopReason = stopReason };
            if (DropFirstOffer(line) is { } dropFirst) s = s with { LastDropFirstOffer = dropFirst };
            if (ZeroTargets(line) is { } zeroTargets) s = s with { LastZeroTargets = zeroTargets };
            // 走査の終わりのウィンドウに出す項目
            if (OperatingSystem.IsWindows())
            {
                if (ScanProgressLines.TryParseSaveDataBackup(line, out var sdBackup))
                    s = s with { LastSaveDataBackup = sdBackup };
                if (ScanProgressLines.TryParseSaveDataCompare(line, out var sdCompare))
                    s = s with { LastSaveDataCompare = sdCompare };
                if (ScanProgressLines.TryParseUnregistered(line, out var unregistered))
                    s = s with { LastUnregisteredCount = unregistered };
                if (ScanProgressLines.TryParseSaveDataBackupFailed(line, out var sdFailed))
                    s = s with { LastSaveDataBackupFailure = sdFailed };
                if (ScanProgressLines.TryParseNotReflected(line, out var failure))
                    s = s with { LastNotReflected = failure };
                if (ScanProgressLines.TryParseBatchTook(line, out var took))
                    s = s with { LastBatchMinutes = took };
                if (ScanProgressLines.TryParseBatchHitWindowsLost(line, out var windowsLost))
                    s = s with { LastHitWindowsLost = windowsLost };
            }
            if (kind == LaunchKind.RestoreSlots)
            {
                if (RestoreLines.SlotName(line) is { } slot)
                    s = s with { RestoredSlots = s.RestoredSlots is { } names ? names + ", " + slot : slot };
                if (RestoreLines.Count(line) is { } restored) s = s with { RestoredCount = restored };
            }
            states[kind] = s;
            changed = !ReferenceEquals(s, before);
            // 走査の子も同じ文の行を出すので種別ごとに数える。画面が使うのはReplay保存監視の数だけ
            if (IsWatchRegistered(line))
            {
                watchRegisteredTotals[kind] = watchRegisteredTotals.GetValueOrDefault(kind) + 1;
                changed = true;
            }
        }
        // 行の内容から重さを推測せず、標準出力も標準エラーも「情報」にする
        // 画面のログには全部出す。ログファイルは大きくなりすぎないように一部の行を省く
        LogSource.Info(Category, Name(kind) + ": " + line, keepInBrief || isDetailed());
        // 呼ばれた側が画面を更新するのでgateの外で知らせる
        if (changed) Publish();
    }

    /// <summary>記録が始まった行なら<c>true</c>、終わった行なら<c>false</c>、ほかの行なら<c>null</c>。</summary>
    /// <remarks><c>TH09.Record</c>はWindows専用と宣言されているので先にOSを調べる（CA1416）。下の関数も同じ。</remarks>
    private static bool? SessionMark(string line)
        => OperatingSystem.IsWindows() ? MonitorLines.SessionMark(line) : null;

    /// <inheritdoc cref="MonitorLines.IsNotice"/>
    private static bool IsNotice(string line)
        => OperatingSystem.IsWindows() && MonitorLines.IsNotice(line);

    /// <summary>リプレイを1本登録したという行か。</summary>
    private static bool IsWatchRegistered(string line)
        => OperatingSystem.IsWindows() && WatchLines.IsRegistered(line);

    /// <summary>走査かLayer 1の作り直しの進み具合。その行でなければ<c>null</c>。</summary>
    private static ScanProgressLines.Mark? ScanProgress(string line)
        => OperatingSystem.IsWindows() ? ScanProgressLines.TryParse(line) : null;

    /// <summary>一括登録で新しく登録した本数の行を、先頭の時刻を除いた形で返す。その行でなければ<c>null</c>。</summary>
    private static string? ImportResult(string line)
        => OperatingSystem.IsWindows() && ScanProgressLines.TryParseImportAdded(line, out var count)
            ? ScanProgressLines.ImportAdded(count)
            : null;

    /// <summary>走査予定の確認の要約。その行でなければ<c>null</c>。</summary>
    private static ScanProgressLines.ScanPlanSummary? ScanPlan(string line)
        => OperatingSystem.IsWindows() && ScanProgressLines.TryParseScanPlan(line, out var summary)
            ? summary
            : null;

    /// <summary>一括走査の結果の内訳。その行でなければ<c>null</c>。</summary>
    private static ScanProgressLines.BatchOutcome? BatchOutcome(string line)
        => OperatingSystem.IsWindows() && ScanProgressLines.TryParseBatchOutcome(line, out var outcome)
            ? outcome
            : null;

    /// <summary>一括走査が途中で止まった理由。その行でなければ<c>null</c>。</summary>
    private static string? StopReason(string line)
        => OperatingSystem.IsWindows() && ScanProgressLines.TryParseStopReason(line, out var reason)
            ? reason
            : null;

    /// <summary>古いバックアップを先に消せば空き容量が足りるという知らせ。その行でなければ<c>null</c>。</summary>
    private static ScanProgressLines.BackupDropFirstOffer? DropFirstOffer(string line)
        => OperatingSystem.IsWindows()
           && ScanProgressLines.TryParseBackupDropFirstOffer(line, out var offer)
            ? offer
            : null;

    /// <summary>対象が0件だったときの内訳。その行でなければ<c>null</c>。</summary>
    private static ScanProgressLines.ZeroTargetCounts? ZeroTargets(string line)
        => OperatingSystem.IsWindows() && ScanProgressLines.TryParseZeroTargets(line, out var counts)
            ? counts
            : null;

    /// <summary>ログに書く子の名前。本番の走査の前に毎回予定を調べるので、区別できる名前にする。</summary>
    private static string NameInLog(RunningChild child) => child.DryRun ? "走査予定の確認" : Name(child.Kind);

    private void ReceiveExit(LaunchKind kind, RunningChild child) => Complete(kind, child);

    /// <summary>終わった子を片付けて状態を更新する。</summary>
    /// <remarks>終了の通知・<see cref="Stop"/>・<see cref="Dispose"/>・次の<see cref="Start"/>から呼ばれる。同じ子で2回呼ばれても2回目は何もしない。</remarks>
    private void Complete(LaunchKind kind, RunningChild? child)
    {
        if (child is null) return;

        bool intended;
        int? code;
        ChildExitKind exitKind;
        ScanProgressLines.BatchOutcome? batch;
        lock (gate)
        {
            if (!IsCurrent(kind, child)) return;
            children.Remove(kind);
            intended = child.StopRequested;
            code = child.Handle.ExitCode;
            // 分類も同じロックの中で決める。後で決めると次に起動した子の内訳を読んでしまうことがある
            var s = StateOf(kind);
            batch = s.LastScanBatchResult;
            exitKind = ChildExit.Classify(kind, code, intended, child.DryRun, child.LastLine, batch);
            // 終了コード・失敗の行・意図した停止かは同時に変える。別々に変えると食い違った状態が一瞬画面に出る
            // 失敗の行は成功したときと止めたときにnullにする。残すと前回の理由が画面に出続ける
            // 予定を調べる走査が未登録のリプレイを理由に終わったときは消さずに残す。予定のウィンドウがこの行を理由として出す
            states[kind] = s with
            {
                LastExitCode = code,
                LastFailureLine = !intended && code is int failed && failed != 0 ? child.LastLine : null,
                StoppedIntentionally = intended,
                // 記録が終わった行を読めないまま子が終わっても「記録中」のままにしない
                SessionOpen = false,
                ScanProgress = null,
            };
        }

        child.DisposeOnce();
        var (level, message) = ChildExit.LogLine(kind, NameInLog(child), code, exitKind, batch);
        LogSource.Add(level, Category, message);
        Publish();
    }

    private bool IsCurrent(LaunchKind kind, RunningChild child)
        => children.TryGetValue(kind, out var current) && ReferenceEquals(current, child);

    private void Publish()
    {
        DriveControlSnapshot snapshot;
        lock (gate) snapshot = SnapshotLocked();
        StateChanged?.Invoke(snapshot);
    }

    private DriveControlSnapshot SnapshotLocked()
    {
        var result = new DriveProcessState[Enum.GetValues<LaunchKind>().Length];
        foreach (var kind in Enum.GetValues<LaunchKind>())
        {
            children.TryGetValue(kind, out var child);
            bool running = !disposed && child is not null && child.Handle.IsRunning;
            var s = StateOf(kind);
            result[(int)kind] = s with
            {
                IsRunning = running,
                CanStart = !disposed && !running,
                SessionOpen = running && s.SessionOpen,
                ScanProgress = running ? s.ScanProgress : null,
                Stopping = running && child!.StopRequested,
                WatchRegisteredTotal = watchRegisteredTotals.GetValueOrDefault(kind),
            };
        }
        return new DriveControlSnapshot(disposed, result);
    }

    private DriveProcessState StateOf(LaunchKind kind) => states.GetValueOrDefault(kind) ?? Blank(kind);

    private static DriveProcessState Blank(LaunchKind kind) => new(kind, false, false, null, null);

    /// <summary>監視の子の名前。ログにはこのまま書き、画面では<c>DriveControlViewModel.NameOf</c>が画面の言語にする。ほかの名前も同じ。</summary>
    internal const string MonitorName = "監視";

    internal const string WatchName = "Replay保存監視";

    internal const string ImportName = "リプレイの一括登録";

    internal const string ScanName = "走査";

    /// <summary>前回の走査が退避したままのリプレイを元に戻す子の名前。</summary>
    internal const string RestoreName = "退避リプレイの復元";

    /// <summary>ログに出す子の名前（日本語）。</summary>
    internal static string Name(LaunchKind kind) => kind switch
    {
        LaunchKind.Monitor => MonitorName,
        LaunchKind.Watch => WatchName,
        LaunchKind.ImportOnly => ImportName,
        LaunchKind.Scan => ScanName,
        LaunchKind.RestoreSlots => RestoreName,
        _ => kind.ToString(),
    };

    private sealed class RunningChild
    {
        private readonly Action<string> output;
        private readonly Action exited;
        private int disposed;

        public RunningChild(LaunchKind kind, IDriveProcessHandle handle,
                            Action<LaunchKind, RunningChild, string> receiveLine,
                            Action<LaunchKind, RunningChild> receiveExit)
        {
            Kind = kind;
            Handle = handle;
            output = line => receiveLine(kind, this, line);
            exited = () => receiveExit(kind, this);
            // LogBriefはWindows専用なのでほかのOSでは全部残す
            if (OperatingSystem.IsWindows())
            {
                var filter = new LogBrief.ChildFilter(kind);
                KeepInBrief = filter.Keep;
            }
            else
            {
                KeepInBrief = _ => true;
            }
        }

        public LaunchKind Kind { get; }

        /// <summary>この行をログファイルに残すか。走査では前の行を覚えて判断するので子ごとに作る。<c>gate</c>の中で呼ぶ。</summary>
        public Func<string, bool> KeepInBrief { get; }

        /// <summary>走査予定の確認（<c>--dry-run</c>）で起動した子か。終わり方の分類に使う。</summary>
        public bool DryRun { get; init; }

        public IDriveProcessHandle Handle { get; }
        public bool StopRequested { get; set; }

        /// <summary>子が最後に出した空でない行。<c>gate</c>の中で読み書きする。</summary>
        public string? LastLine { get; set; }

        public void Attach()
        {
            Handle.OutputLine += output;
            Handle.Exited += exited;
        }

        public void DisposeOnce()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            Handle.OutputLine -= output;
            Handle.Exited -= exited;
            Handle.Dispose();
        }
    }
}

/// <summary>前回の走査が退避したままのリプレイを元に戻す子の出力を読み取る。</summary>
/// <remarks>文は<c>TH09.Drive/SlotOccupation.cs</c>の<c>RestoreLeftoverBackups</c>と<c>ScanOne.cs</c>の<c>RestoreSlots</c>が出すものと同じにする。変えるときは両方を直す。</remarks>
internal static class RestoreLines
{
    internal const string RestoredPrefix = "前回の残骸を復元しました: ";
    internal const string DeletedPrefix = "前回の残骸を削除しました: ";
    internal const string DeletedSuffix = "（元は空のスロット）";
    internal const string CountPrefix = "復元: ";
    internal const string CountSuffix = "件（";

    /// <summary>元に戻したスロットのファイル名。その行でなければ<c>null</c>。</summary>
    internal static string? SlotName(string line)
    {
        var text = StripTimestamp(line);
        if (text.StartsWith(RestoredPrefix, StringComparison.Ordinal)) return text[RestoredPrefix.Length..];
        if (text.StartsWith(DeletedPrefix, StringComparison.Ordinal) && text.EndsWith(DeletedSuffix, StringComparison.Ordinal))
            return text[DeletedPrefix.Length..^DeletedSuffix.Length];
        return null;
    }

    /// <summary>最後に出る「復元: N件」の件数。その行でなければ<c>null</c>。</summary>
    internal static int? Count(string line)
    {
        var text = StripTimestamp(line);
        int end = text.IndexOf(CountSuffix, StringComparison.Ordinal);
        if (!text.StartsWith(CountPrefix, StringComparison.Ordinal) || end < CountPrefix.Length) return null;
        return int.TryParse(text.AsSpan(CountPrefix.Length, end - CountPrefix.Length), System.Globalization.NumberStyles.None,
                            System.Globalization.CultureInfo.InvariantCulture, out int count)
            ? count
            : null;
    }

    // 子の出力は行の先頭に「[HH:mm:ss] 」が付く
    private static string StripTimestamp(string line)
        => line.Length > 11 && line[0] == '[' && line[9] == ']' && line[10] == ' ' ? line[11..] : line;
}

/// <summary>子プロセスの起動。検査では偽物に差し替える。</summary>
internal interface IDriveProcessLauncher
{
    IDriveProcessHandle Start(LaunchKind kind, LaunchOptions? options);
}

internal interface IDriveProcessHandle : IDisposable
{
    event Action<string>? OutputLine;
    event Action? Exited;
    bool IsRunning { get; }
    int? ExitCode { get; }
    bool Stop();

    /// <summary>停止を要求し、要求できたかを返す。子は後始末をしてから終わることがある。</summary>
    bool RequestStop();

    /// <summary>子が終わるのを<paramref name="timeout"/>まで待ち、終わったかを返す。</summary>
    bool WaitForExit(TimeSpan timeout);
}

internal sealed class LaunchProcessLauncher : IDriveProcessLauncher
{
    public IDriveProcessHandle Start(LaunchKind kind, LaunchOptions? options)
        => new LaunchProcessHandle(DriveLauncher.Start(kind, options));
}

internal sealed class LaunchProcessHandle : IDriveProcessHandle
{
    private readonly LaunchHandle handle;

    public LaunchProcessHandle(LaunchHandle handle)
    {
        this.handle = handle;
        handle.OutputLine += (_, e) => OutputLine?.Invoke(e.Line);
        handle.Exited += (_, _) => Exited?.Invoke();
    }

    public event Action<string>? OutputLine;
    public event Action? Exited;
    public bool IsRunning => handle.IsRunning;
    public int? ExitCode => handle.ExitCode;
    public bool Stop() => handle.Stop();
    public bool RequestStop() => handle.RequestStop();
    public bool WaitForExit(TimeSpan timeout) => handle.WaitForExit(timeout);
    public void Dispose() => handle.Dispose();
}
