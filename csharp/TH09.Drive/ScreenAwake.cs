using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace TH09.Drive;

/// <summary>走査の間だけ、画面の消灯とスリープを止めるようWindowsに要求する。</summary>
/// <remarks>
/// 画面が消えた状態で走査すると、再生中にゲームが終了することがあるため（画面の消灯が原因というのは推定）。
/// 電源の設定は変えない。要求は呼んだスレッドに付くので、<see cref="Hold"/>と<see cref="Dispose"/>は同じスレッドで呼ぶ。
/// プロセスが強制終了してもWindowsが要求を取り消す。
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class ScreenAwake : IDisposable
{
    // SetThreadExecutionStateに渡す値（Windows SDKのES_CONTINUOUS・ES_SYSTEM_REQUIRED・ES_DISPLAY_REQUIRED）。
    // Continuousをほかの値と一緒に渡すと要求が続き、Continuousだけを渡すと要求を取り消す
    private const uint Continuous = 0x80000000;
    private const uint SystemRequired = 0x00000001;
    private const uint DisplayRequired = 0x00000002;

    private readonly bool _held;

    private ScreenAwake(bool held) => _held = held;

    /// <summary>要求する。ゲームを再生しない走査モード（<see cref="ScanStopSignal.Observes"/>がfalse）では何もしない。</summary>
    /// <remarks>断られても走査は止めず、注意を1行書く。</remarks>
    public static ScreenAwake Hold(TextWriter w, ScanArgs a)
    {
        ArgumentNullException.ThrowIfNull(w);
        if (!ScanStopSignal.Observes(a)) return new ScreenAwake(false);
        bool ok = SetThreadExecutionState(Continuous | SystemRequired | DisplayRequired) != 0;
        if (!ok) w.Write("注意: 画面の消灯とスリープを止められませんでした。走査の間は画面が消えない設定にしてください。\n");
        return new ScreenAwake(ok);
    }

    /// <summary>画面の消灯とスリープを止める要求がこのスレッドに付いているか（検査用）。</summary>
    /// <remarks>今の要求は書き換えたときの戻り値でしか分からないので、一度取り消してから元に戻す。</remarks>
    internal static bool IsHeld()
    {
        uint before = SetThreadExecutionState(Continuous);
        SetThreadExecutionState(before | Continuous);
        return (before & (SystemRequired | DisplayRequired)) == (SystemRequired | DisplayRequired);
    }

    public void Dispose()
    {
        if (_held) SetThreadExecutionState(Continuous);
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint SetThreadExecutionState(uint flags);
}
