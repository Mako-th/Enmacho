using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace TH09.Shell.Data;

/// <summary>被弾窓を再生している間だけWindowsのタイマの分解能を細かくする。</summary>
/// <remarks>
/// 被弾窓は4 msごとに進み具合を見て、1 tickの16.67 msが過ぎるたびに1 tick進める。
/// 既定の分解能は約15.6 msなので4 msごとには呼ばれない。1回に2 tick進むことがあり、動きが揺れて見える。
/// 1 msを要求するとtickの境目の近くで呼ばれるようになり、まとめて進む回数が減る。
/// 細かいままにするとPC全体の消費電力が上がるので再生が終わったら元に戻す。
/// Windows以外では何もしない。APIがなくても例外は出さず、既定の分解能で再生する。
/// </remarks>
internal static class TimerResolution
{
    /// <summary>分解能の変更を要求するか。環境変数<c>TH09_FINE_TIMER</c>が<c>0</c>なら要求しない。同じビルドで効果を比べるときに使う。</summary>
    public static bool Wanted { get; } =
        Environment.GetEnvironmentVariable("TH09_FINE_TIMER") != "0";

    public const uint Milliseconds = 1;

    // 終わっていないBeginの回数。変えるときは_gateを取る
    private static int _depth;
    private static readonly object _gate = new();

    /// <summary>分解能を細かくする。呼んだら必ず<see cref="End"/>も呼ぶ。</summary>
    public static void Begin()
    {
        if (!OperatingSystem.IsWindows() || !Wanted) return;
        lock (_gate)
        {
            if (_depth++ > 0) return;
            // 電力スロットリングの対象だとtimeBeginPeriodが無視されることがあるので、先に対象から外す
            ThrottleOff();
            try { LastResult = (int)TimeBeginPeriod(Milliseconds); }
            catch (DllNotFoundException) { LastResult = -1; _depth = 0; }
            catch (EntryPointNotFoundException) { LastResult = -1; _depth = 0; }
        }
    }

    /// <summary><see cref="Begin"/>を1回分取り消す。余分に呼んでも何も起きない。</summary>
    public static void End()
    {
        if (!OperatingSystem.IsWindows()) return;
        lock (_gate)
        {
            if (_depth == 0) return;
            if (--_depth > 0) return;
            ThrottleBack();
            try { TimeEndPeriod(Milliseconds); } catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }
    }

    /// <summary>直近の<c>timeBeginPeriod</c>の結果。</summary>
    /// <remarks>
    /// 0（<c>TIMERR_NOERROR</c>） = 受け付けられた
    /// -2 = まだ呼んでいない
    /// -1 = APIがない
    /// ほかの値 = 受け付けられなかった
    /// </remarks>
    public static int LastResult { get; private set; } = -2;

    /// <summary>いま分解能を細かくするよう要求しているか。</summary>
    public static bool Active => _depth > 0;

    /// <summary>電力スロットリングの対象から外す要求の結果。再生の計測の記録に書く。</summary>
    public static string ThrottleNote { get; private set; } = "まだ呼んでいない";

    // SetProcessInformationに渡す値。名前はWindows SDKのProcessPowerThrottlingとPROCESS_POWER_THROTTLING_*に対応する
    private const int ProcessPowerThrottling = 4;
    private const uint ThrottlingVersion = 1;
    private const uint ExecutionSpeed = 0x1;
    private const uint IgnoreTimerResolution = 0x4;

    /// <summary>Windows SDKの<c>PROCESS_POWER_THROTTLING_STATE</c>。項目の順を変えない。</summary>
    /// <remarks><c>ControlMask</c>はこのプロセスが決める項目。<c>StateMask</c>はそのうち抑制を有効にする項目で、0ならどれも抑制しない。</remarks>
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    private static void ThrottleOff() => Throttle(ExecutionSpeed | IgnoreTimerResolution, 0);

    // ControlMaskを0にすると、抑制するかどうかの判断がWindowsに戻る
    private static void ThrottleBack() => Throttle(0, 0);

    private static void Throttle(uint control, uint state)
    {
        try
        {
            var info = new PowerThrottlingState
            {
                Version = ThrottlingVersion,
                ControlMask = control,
                StateMask = state,
            };
            bool ok = SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling,
                                            ref info, Marshal.SizeOf<PowerThrottlingState>());
            if (control != 0)
                ThrottleNote = ok ? "除外できた"
                                  : "拒否された(" + Marshal.GetLastWin32Error() + ")";
        }
        // 古いWindowsにはこのAPIがない
        catch (EntryPointNotFoundException) { ThrottleNote = "このWindowsには無い"; }
        catch (DllNotFoundException) { ThrottleNote = "このWindowsには無い"; }
    }

    // LibraryImportはプロジェクトにAllowUnsafeBlocksが必要なのでDllImportを使う
    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(IntPtr process, int infoClass,
                                                     ref PowerThrottlingState info, int size);

    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [SupportedOSPlatform("windows")]
    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint TimeBeginPeriod(uint ms);

    [SupportedOSPlatform("windows")]
    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint TimeEndPeriod(uint ms);
}
