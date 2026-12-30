namespace TH09.Drive;

/// <summary>ゲームのプロセスごとに開くもの（メモリの読み取りなど）を1つ持ち、pidが変わったら開き直す。</summary>
/// <remarks>ゲームを起動し直すとpidが変わる。前に開いたものを使い続けると終了したプロセスを読むことになり、監視でタイトルデモとタイトル画面を判定できなくなる。</remarks>
internal sealed class PidBound<T>(Func<int, T?> open) : IDisposable where T : class, IDisposable
{
    private int _pid;

    public T? Current { get; private set; }

    /// <summary>pidが変わったか、前に開けなかったときに開き直す。<paramref name="pid"/>が0以下なら閉じるだけ。</summary>
    public void For(int pid)
    {
        if (pid == _pid && Current is not null) return;
        Dispose();
        _pid = pid;
        if (pid > 0) Current = open(pid);
    }

    public void Dispose()
    {
        Current?.Dispose();
        Current = null;
    }
}
