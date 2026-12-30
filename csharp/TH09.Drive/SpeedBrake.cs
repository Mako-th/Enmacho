namespace TH09.Drive;

/// <summary>読み取りが遅れたら倍速を止め、追い付いたら倍速に戻す。</summary>
/// <remarks>
/// ゲームは読み取りを待たない。PCの処理が間に合わないまま倍速で進むと、読む前のtickがリングバッファの中で上書きされて失われる。
/// 等速なら1秒に60tickしか増えないので遅いPCでも追い付ける。
/// 捕捉ループは被弾窓の圧縮を待って数秒止まることがあるので別のスレッド（<see cref="BrakeWatch"/>）から読み残しを見る。
/// </remarks>
/// <param name="unread">ゲームが書いてまだ読んでいないtickの数。不明なら<c>null</c>（何もしない）。</param>
/// <param name="setFast">倍速の切り替え。<c>true</c>で倍速、<c>false</c>で等速。</param>
internal sealed class SpeedBrake(Func<uint?> unread, Action<bool> setFast)
{
    /// <summary>倍速を止める読み残しの数（tick）。座標リング（8,192tick）の半分。残りの半分は被弾の前後のtickを読み返すのに使う。</summary>
    public const uint SlowAt = 4096;

    /// <summary>倍速へ戻す読み残しの数（tick）。</summary>
    /// <remarks><see cref="SlowAt"/>より十分小さくする。近いと切り替えを繰り返す。</remarks>
    public const uint FastAt = 64;

    /// <summary>倍速を止めているかどうか。</summary>
    public bool Slowed { get; private set; }

    /// <summary>倍速を止めた回数。</summary>
    public int Count { get; private set; }

    /// <summary>読み残しを見て必要なときだけ切り替える。</summary>
    /// <returns>切り替えたかどうか。</returns>
    public bool Step()
    {
        if (unread() is not uint behind) return false;
        if (Slowed ? behind > FastAt : behind < SlowAt) return false;
        // 送った後で状態を変える。先に変えると送るときに例外が出た回を次の回でやり直せない
        var slow = !Slowed;
        setFast(!slow);
        Slowed = slow;
        if (slow) Count++;
        return true;
    }
}

/// <summary><see cref="SpeedBrake.Step"/>を短い間隔で呼び続けるスレッド。</summary>
/// <remarks>1回の処理は共有メモリの値をいくつか読むだけなので軽い。CPUが混んでいるときほど読み取りが遅れるのでそのときも動くよう優先度を1つ上げる。</remarks>
internal sealed class BrakeWatch : IDisposable
{
    /// <summary>読み残しを見る間隔（ミリ秒）。全速でもこの間に進むのは数百tick。</summary>
    public const int IntervalMilliseconds = 10;

    private readonly ManualResetEventSlim _stop = new();
    private readonly Thread _thread;

    public BrakeWatch(Action step)
    {
        _thread = new Thread(() =>
        {
            while (!_stop.Wait(IntervalMilliseconds))
            {
                // 切り替えに失敗しても次の回にやり直す。例外をスレッドの外へ出すとプロセスごと終了し、ループを抜けると等速のまま戻らないことがある
                try { step(); }
                catch (Exception) { }
            }
        }) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = nameof(BrakeWatch) };
        _thread.Start();
    }

    /// <summary>止めて、最後の1回が終わるのを待つ。2回目からは何もしない。</summary>
    public void Dispose()
    {
        if (_stop.IsSet) return;
        _stop.Set();
        _thread.Join();
    }
}
