using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace TH09.Drive;

/// <summary>1ミリ秒前後の短い時間だけ待つ。</summary>
/// <remarks>
/// <c>Thread.Sleep(1)</c>はWindowsのタイマーの分解能（約15.6ミリ秒）まで延びることがある。走査ではその間に数百tick進む。
/// そのため高分解能のタイマー（Windows 10 1803以降）で待つ。使えなければ<c>Thread.Sleep</c>で待つ。
/// </remarks>
[SupportedOSPlatform("windows")]
internal static class FineWait
{
    private const uint HighResolution = 0x2;
    private const uint TimerAllAccess = 0x1F0003;
    private const uint Infinite = 0xFFFFFFFF;

    // スレッドごとに1つ作って使い回す。2つのスレッドで1つを使うと、片方の設定がもう片方の待ちを上書きする
    [ThreadStatic] private static nint t_timer;
    [ThreadStatic] private static bool t_made;

    /// <summary>指定したミリ秒だけ待つ。0以下なら待たない。</summary>
    public static void For(double milliseconds)
    {
        if (!(milliseconds > 0)) return;
        if (!t_made)
        {
            t_made = true;
            t_timer = CreateWaitableTimerExW(0, null, HighResolution, TimerAllAccess);
        }
        // 負の値は今からの時間（100ナノ秒単位）
        long due = -(long)(milliseconds * 10_000);
        if (t_timer != 0 && SetWaitableTimer(t_timer, ref due, 0, 0, 0, false)
            && WaitForSingleObject(t_timer, Infinite) == 0) return;
        Thread.Sleep((int)Math.Max(1, milliseconds));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(nint timer, ref long dueTime, int periodMs, nint routine, nint arg,
                                                [MarshalAs(UnmanagedType.Bool)] bool resume);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint WaitForSingleObject(nint handle, uint ms);
}
