namespace TH09.Shell.Data;

/// <summary>自動監視の子が意図せず終了したときに起動し直すかを決める。</summary>
/// <remarks>
/// 連続で終了したときは<see cref="MaxAttempts"/>回まで起動し直す。
/// <see cref="StableAfter"/>以上動いていた子の終了は連続とみなさず回数を0に戻す。戻さないと長く使ううちに上限に達し、その後は1回の終了で自動監視が止まったままになる。
/// 時刻は呼び出し側が渡す。実際に待たなくても検査できるようにするため。
/// </remarks>
internal sealed class AutoMonitorRestart
{
    /// <summary>連続で起動し直す回数の上限。</summary>
    public const int MaxAttempts = 3;

    /// <summary>終了してから起動し直すまでの時間。</summary>
    public static readonly TimeSpan Delay = TimeSpan.FromSeconds(10);

    /// <summary>この時間以上動いていた子の終了は連続とみなさない。</summary>
    public static readonly TimeSpan StableAfter = TimeSpan.FromSeconds(60);

    private int attempts;
    private DateTime? startedAt;

    /// <summary>連続で起動し直した回数。</summary>
    public int Attempts => attempts;

    /// <summary>子を起動したときに呼ぶ。動いていた時間はこの時刻から数える。</summary>
    public void Started(DateTime now) => startedAt = now;

    /// <summary>利用者が監視を操作したときや自動監視を切ったときに呼ぶ。</summary>
    public void Reset()
    {
        attempts = 0;
        startedAt = null;
    }

    /// <summary>子が意図せず終了したときに呼ぶ。起動し直すまで待つ時間を返す。もう起動し直さないなら<c>null</c>。</summary>
    public TimeSpan? OnUnintendedExit(DateTime now)
    {
        if (startedAt is DateTime started && now - started >= StableAfter) attempts = 0;
        startedAt = null;
        if (attempts >= MaxAttempts) return null;
        attempts++;
        return Delay;
    }
}
