using System.Diagnostics;

namespace TH09.Launch;

/// <summary>起動した子を止める・終わりを待つ・出力を受け取るためのハンドル。<c>Process</c>そのものは公開しない。</summary>
public sealed class LaunchHandle : IDisposable
{
    private readonly Process process;
    private readonly Action<LaunchHandle> release;
    private readonly EventWaitHandle? stopSignal;
    private readonly TimeSpan stopGrace;
    private int disposed;
    private int stopRequested;
    // 子が終わるかDisposeされるとセットする。セットされていれば強制終了しない
    private readonly ManualResetEventSlim exitSeen = new(false);
    // 標準出力と標準エラーを最後まで読んだらセットする。Process.Exitedは読み終わるのを待たないので最後の数行がExitedより後に届くことがある
    private int openStreams = 2;
    private readonly ManualResetEventSlim outputDrained = new(false);
    // 届いた行の数。読み終わるのを待つ間に、まだ行が届いているかを見る
    private int deliveredLines;
    // Exitedを通知する段階まで進んだか。出力の読み取りを打ち切ったときとDisposeしたときもtrueにする
    private volatile bool exitDelivered;

    /// <param name="stopSignal">子に停止を伝える名前付きイベント。停止の合図を受け取らない子なら<c>null</c>。このクラスがDisposeで閉じる。</param>
    /// <param name="stopGrace">停止の合図を出してから強制終了するまで待つ時間。</param>
    internal LaunchHandle(Process process, Action<LaunchHandle> release, EventWaitHandle? stopSignal, TimeSpan stopGrace)
    {
        this.process = process;
        this.release = release;
        this.stopSignal = stopSignal;
        this.stopGrace = stopGrace;

        process.OutputDataReceived += ReceiveLine;
        process.ErrorDataReceived += ReceiveLine;
        process.Exited += ProcessExited;
    }

    public event EventHandler<LaunchOutputEventArgs>? OutputLine;
    public event EventHandler? Exited;

    /// <summary>子が動いているか、まだ届けていない出力が残っているか。</summary>
    /// <remarks>
    /// 呼び出し側は<c>false</c>を見て子を片付けるので子が終わっただけで<c>false</c>にすると最後の数行が失われる。
    /// <c>Process.HasExited</c>は読まない。子が終わった直後に読むと、読んだスレッドの中で<see cref="ProcessExited"/>が動くことがある。
    /// 行を受け取っている途中のスレッドで動くと、自分が読むはずの残りの行を自分で待つことになり、残りの行が失われる。
    /// </remarks>
    public bool IsRunning => !exitDelivered && (!exitSeen.IsSet || !outputDrained.IsSet);

    public int? ExitCode
    {
        get
        {
            // HasExitedを読まない理由はIsRunningと同じ
            try { return exitSeen.IsSet ? process.ExitCode : null; }
            catch (InvalidOperationException) { return null; }
        }
    }

    /// <summary>子とその子孫を強制終了して、終わったかを返す。</summary>
    /// <remarks>
    /// 子にはウィンドウがないのでウィンドウを閉じる要求では止められない。
    /// 子の後始末は実行されない。監視を強制終了すると本体DBのマッチが「実行中」のまま残り、次の監視が閉じるまで直らない。後始末をさせるときは<see cref="RequestStop"/>を使う。
    /// </remarks>
    public bool Stop()
    {
        if (!IsRunning) return true;
        try
        {
            process.Kill(entireProcessTree: true);
            return process.WaitForExit((int)KillConfirmTimeout.TotalMilliseconds);
        }
        catch (InvalidOperationException) { return true; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>後始末をしてから終わるように子へ伝える。停止の合図を受け取らない子は<see cref="Stop"/>で強制終了する。</summary>
    /// <remarks>
    /// 画面を止めないように合図を出したらすぐ戻る。<c>stopGrace</c>を過ぎても子が終わらなければ別のスレッドで強制終了する。何度呼んでも合図は1回だけ出す。
    /// 戻り値は停止を伝えられたかを表す。子が終わったことは<see cref="Exited"/>で分かる。
    /// 走査の子はスロットの復元・記録の照合・セーブデータの比較をしてから終わる。
    /// </remarks>
    public bool RequestStop()
    {
        if (!IsRunning) return true;
        if (stopSignal is null) return Stop();
        if (Interlocked.Exchange(ref stopRequested, 1) != 0) return true;
        try
        {
            stopSignal.Set();
        }
        catch (ObjectDisposedException)
        {
            return Stop();
        }
        _ = Task.Run(KillAfterGrace);
        return true;
    }

    /// <summary>停止を伝えた後か。子がまだ終わっていなくても<c>true</c>になる。</summary>
    public bool IsStopRequested => Volatile.Read(ref stopRequested) != 0;

    /// <summary>子が終わるのを<paramref name="timeout"/>まで待ち、終わったかを返す。Disposeの後は<c>true</c>。</summary>
    /// <remarks>
    /// 呼び出したスレッドを止めるのでアプリを閉じるときだけ使う。
    /// 子が終わった後も残りの時間の中で出力を読み終わるのを待つ。待たずにDisposeするとマッチを閉じたことを知らせる最後の行がログに残らない。
    /// </remarks>
    public bool WaitForExit(TimeSpan timeout)
    {
        var started = Stopwatch.StartNew();
        if (!exitSeen.Wait(timeout)) return false;
        var rest = timeout - started.Elapsed;
        if (rest > TimeSpan.Zero) outputDrained.Wait(rest < OutputDrainTimeout ? rest : OutputDrainTimeout);
        return true;
    }

    private void KillAfterGrace()
    {
        if (exitSeen.Wait(stopGrace)) return;
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
                                       or ObjectDisposedException)
        {
            // 待つ間に子が終わったかDisposeされたので強制終了する相手がいない
        }
    }

    // 強制終了した子が終わるのを待つ上限
    private static readonly TimeSpan KillConfirmTimeout = TimeSpan.FromSeconds(1);

    // 子が終わった後、この時間に1行も届かなければ出力の読み取りを打ち切る。行が届いている間は待つ（WaitForExitでは待つ時間の上限として使う）。
    // ふつうは子が終わるとパイプも閉じるが、子が起動した別のプロセスがパイプを開いたまま残ると終端がいつまでも来ない
    private static readonly TimeSpan OutputDrainTimeout = TimeSpan.FromSeconds(2);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        Stop();
        exitSeen.Set();
        exitDelivered = true;
        release(this);
        process.Dispose();
        stopSignal?.Dispose();
    }

    internal void Activate()
    {
        process.EnableRaisingEvents = true;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    private void ReceiveLine(object sender, DataReceivedEventArgs args)
    {
        if (args.Data is not null)
        {
            OutputLine?.Invoke(this, new LaunchOutputEventArgs(args.Data));
            Interlocked.Increment(ref deliveredLines);
        }
        // 終端は標準出力と標準エラーで1回ずつ、最後の行の後に来る
        else if (Interlocked.Decrement(ref openStreams) == 0)
            outputDrained.Set();
    }

    private void ProcessExited(object? sender, EventArgs args)
    {
        exitSeen.Set();
        // 残りの行を届けてからExitedを通知する。Disposeと同時に動いても待てるようにoutputDrainedは破棄しない
        int seen = Volatile.Read(ref deliveredLines);
        while (!outputDrained.Wait(OutputDrainTimeout))
        {
            int now = Volatile.Read(ref deliveredLines);
            if (now == seen) break;
            seen = now;
        }
        exitDelivered = true;
        release(this);
        Exited?.Invoke(this, EventArgs.Empty);
    }
}
