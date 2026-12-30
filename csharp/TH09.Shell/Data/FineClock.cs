using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace TH09.Shell.Data;

/// <summary>UIとは別のスレッドから一定の間隔で処理を呼ぶタイマー。被弾窓の再生に使う。</summary>
/// <remarks>
/// <c>System.Threading.Timer</c>の間隔はWindowsのタイマーの分解能より細かくならない。<c>timeBeginPeriod(1)</c>が成功を返しても15.6 msのままだった（<see cref="TimerResolution"/>）。
/// そのため<c>CreateWaitableTimerExW</c>の<c>CREATE_WAITABLE_TIMER_HIGH_RESOLUTION</c>（Windows 10 1803以降）を使う。細かくなるのはこのタイマーだけで、PC全体の分解能は変わらない。
/// 使えなければ<c>System.Threading.Timer</c>で動かす。どちらで動いたかは<see cref="Kind"/>で分かる。
/// </remarks>
internal sealed class FineClock : IDisposable
{
    private const uint HighResolution = 0x2;
    private const uint TimerAllAccess = 0x1F0003;
    private const uint WaitObject0 = 0;

    /// <summary>停止の指示が出ていないかを調べる間隔（ミリ秒）。</summary>
    private const uint WakeTimeoutMs = 50;

    private readonly Action _tick;
    private readonly Thread? _thread;
    private readonly IntPtr _timer;
    private readonly System.Threading.Timer? _fallback;
    private volatile bool _stop;

    /// <summary>使っているタイマーの種類。再生の計測ファイルに書く。</summary>
    public string Kind { get; }

    /// <summary>タイマーを動かし始める。<paramref name="periodMs"/>ごとに<paramref name="tick"/>をUIとは別のスレッドで呼ぶ。2回目からの間隔は整数のミリ秒に丸める。</summary>
    public FineClock(double periodMs, Action tick)
    {
        _tick = tick;
        var ms = Math.Max(0.5, periodMs);

        if (OperatingSystem.IsWindows())
        {
            _timer = Create();
            if (_timer != IntPtr.Zero)
            {
                // 負の値は今からの時間（100ナノ秒単位）、正の値は時刻の指定になる
                long due = -(long)(ms * 10_000);
                if (SetWaitableTimer(_timer, ref due, (int)Math.Max(1, Math.Round(ms)),
                                     IntPtr.Zero, IntPtr.Zero, false))
                {
                    Kind = "高分解能の待ち時計";
                    // UIのスレッドではないので優先度を上げても利用者の操作は遅くならない
                    // Highestにするとこのスレッドの処理が重いときにほかのスレッドが動けなくなるので1段だけ上げる
                    _thread = new Thread(Loop)
                    {
                        IsBackground = true,
                        Name = "th09-playback-clock",
                        Priority = ThreadPriority.AboveNormal,
                    };
                    _thread.Start();
                    return;
                }
                CloseHandle(_timer);
                _timer = IntPtr.Zero;
            }
        }

        // 高分解能のタイマーを使えない。間隔は粗くなるが動く
        Kind = "普通のタイマ（分解能に縛られる）";
        _fallback = new System.Threading.Timer(_ => Beat(), null, 0,
                                               (int)Math.Max(1, Math.Round(ms)));
    }

    private void Loop()
    {
        while (!_stop)
        {
            // 停止の指示に早く気づけるように短い時間で待つのを打ち切る
            if (WaitForSingleObject(_timer, WakeTimeoutMs) != WaitObject0) continue;
            if (_stop) return;
            Beat();
        }
    }

    private void Beat()
    {
        // 呼んだ処理がInvalidOperationExceptionを出してもタイマーは続ける
        try { _tick(); }
        catch (InvalidOperationException) { }
    }

    public void Dispose()
    {
        _stop = true;
        _fallback?.Dispose();
        if (_timer == IntPtr.Zero) return;
        // タイマーを止めずに_stopだけを立てる。止めると次の通知が来ないのでスレッドが起きるまで最大WakeTimeoutMsかかる。呼ぶのはUIスレッドなのでその間は画面が止まる
        // ハンドルはスレッドが終わってから閉じる。先に閉じると同じ番号が割り当てられた別のハンドルをスレッドが待ってしまうことがある
        // 500 ms待ってもスレッドが終わらなければ閉じない。ハンドルが1つ残るだけで済む
        if (_thread is null || _thread.Join(500)) CloseHandle(_timer);
    }

    [SupportedOSPlatform("windows")]
    private static IntPtr Create()
    {
        try { return CreateWaitableTimerExW(IntPtr.Zero, null, HighResolution, TimerAllAccess); }
        // 関数を呼べない環境ではSystem.Threading.Timerを使う
        catch (EntryPointNotFoundException) { return IntPtr.Zero; }
        catch (DllNotFoundException) { return IntPtr.Zero; }
    }

    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, string? name,
                                                        uint flags, uint access);

    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(IntPtr timer, ref long dueTime, int periodMs,
                                                IntPtr routine, IntPtr arg,
                                                [MarshalAs(UnmanagedType.Bool)] bool resume);

    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint ms);

    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
