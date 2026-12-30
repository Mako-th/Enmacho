using System.Runtime.Versioning;

namespace TH09.Drive;

/// <summary>走査を止める2つの合図（アプリ本体の停止ボタンとCtrl+C）を1つの<see cref="CancellationToken"/>にまとめる。</summary>
/// <remarks>
/// 停止ボタンの合図は<c>--stop-event</c>で名前を渡されたイベントで届く。
/// 合図を受けてもプロセスはすぐに終わらない。走査がトークンを見て、スロットの復元・作業履歴の終了・セーブデータの比較を済ませてから終わる。
/// Ctrl+Cを受け取るのは1回目だけ。2回目はWindowsの既定の動作でプロセスが終わるので、後始末が終わらなくなっても止められる。
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class ScanStopSignal : IDisposable
{
    /// <summary>停止の操作で止まったときの停止理由。停止ボタンとCtrl+Cを区別しない。</summary>
    public const string Reason = TH09.Record.ScanProgressLines.StopReasonUserStop;

    private readonly CancellationTokenSource _cts = new();
    private readonly EventWaitHandle? _event;
    private readonly RegisteredWaitHandle? _registration;
    private readonly ConsoleCancelEventHandler? _onCtrlC;
    private int _ctrlCCount;

    private ScanStopSignal(string? eventName, bool hookCtrlC)
    {
        try
        {
            if (eventName is not null)
            {
                _event = EventWaitHandle.OpenExisting(eventName);
                _registration = ThreadPool.RegisterWaitForSingleObject(
                    _event, static (state, _) => ((ScanStopSignal)state!).Cancel(), this,
                    Timeout.Infinite, executeOnlyOnce: true);
            }
        }
        catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or ArgumentException
                                       or UnauthorizedAccessException or IOException)
        {
            _event?.Dispose();
            _cts.Dispose();
            throw new ScanSetupFailed("エラー: 停止の合図を開けません（--stop-event " + eventName + "）。走査を起動し直してください（詳細: "
                                      + ex.Message + "）");
        }
        if (hookCtrlC)
        {
            _onCtrlC = (_, e) =>
            {
                // 2回目はe.Cancelをfalseのままにするのでプロセスが終わる
                if (Interlocked.Increment(ref _ctrlCCount) != 1) return;
                e.Cancel = true;
                Cancel();
            };
            Console.CancelKeyPress += _onCtrlC;
        }
    }

    /// <summary>合図を受けると取り消されるトークン。</summary>
    public CancellationToken Token => _cts.Token;

    /// <summary>停止の合図を受け取る実行（リプレイを走査する実行）かどうか。</summary>
    /// <remarks>一覧や予定やバックアップだけの実行はトークンを見ない。そうした実行がCtrl+Cを受け取ると、1回目のCtrl+Cでは止まらなくなる。</remarks>
    public static bool Observes(ScanArgs a)
    {
        ArgumentNullException.ThrowIfNull(a);
        var captures = a.Batch || a.Single is not null || a.Auto is not null;
        var readingOnly = a.DryRun || a.List || a.Verify is not null || a.Backup || a.RestoreSlots
                          || a.StampLayer0;
        return captures && !readingOnly && a.Run != ScanRunMode.ImportOnly;
    }

    /// <summary>停止の合図を受け取り始める。<see cref="Observes"/>がfalseなら何も受け取らない。</summary>
    /// <exception cref="ScanSetupFailed">渡された名前のイベントを開けない。停止ボタンで止められない走査を始めないため例外にする。</exception>
    public static ScanStopSignal Install(ScanArgs a)
        => Observes(a) ? new ScanStopSignal(a.StopEvent, hookCtrlC: true) : new ScanStopSignal(null, hookCtrlC: false);

    // 合図が後始末と同時に届くと_ctsは破棄されていることがある。走査はもう終わっているので無視する
    private void Cancel()
    {
        try { _cts.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        if (_onCtrlC is not null) Console.CancelKeyPress -= _onCtrlC;
        _registration?.Unregister(null);
        _event?.Dispose();
        _cts.Dispose();
    }
}
