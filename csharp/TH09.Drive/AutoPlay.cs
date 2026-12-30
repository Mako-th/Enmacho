using System.Globalization;
using System.Runtime.Versioning;
using TH09.BusHost;
using TH09.Generated;
using TH09.Record;
using TH09.TickBus;
using static TH09.Drive.DriveText;

namespace TH09.Drive;

/// <summary>走査を始める準備ができなかった（ゲームが動いていない、フックがRUNNINGにならない、選んだセルが空など）。</summary>
/// <remarks>
/// メニュー操作の失敗（<see cref="MenuDriverError"/>）と型を分けて台帳のstatusで原因を見分けられるようにする（<see cref="AutoPlay.StatusOf"/>）。
/// メッセージはそのまま台帳のerror列に入る。
/// </remarks>
public sealed class ScanSetupFailed : Exception
{
    public ScanSetupFailed(string message) : base(message) { }

    /// <summary>フックがRUNNINGにならなかった理由。ほかの失敗では<c>null</c>。</summary>
    public string? HookDetail { get; init; }

    /// <summary>監視の画面の上段に出す文。<see cref="HookDetail"/>があるときだけ入る。</summary>
    public string? HookNotice { get; init; }
}

/// <summary>ゲームからtickを受け取る準備をする。共有メモリ（Tick Bus）を用意してゲームにフックを注入する。</summary>
/// <remarks>インターフェースにしてあるのは本物の共有メモリとゲームを使わずに呼ぶ順番を検査するため。本番の実装は<see cref="BusHostSeats"/>。</remarks>
[SupportedOSPlatform("windows")]
public interface ISeatHost
{
    /// <summary>Tick Busの共有メモリを用意する。戻り値を閉じるまで共有メモリは消えない。</summary>
    /// <param name="log">新しく初期化したか使用中のものを開いたかを書くログ。</param>
    IDisposable TakeSeat(Action<string> log);

    /// <summary>フックをRUNNINGにしてTick Busも開かせる。</summary>
    /// <param name="seat"><see cref="TakeSeat"/>の戻り値。共有メモリを用意する前に注入できないように引数で受け取る。</param>
    /// <returns>RUNNINGになったかと、そのまま画面に出せる説明。</returns>
    (bool Ok, string Detail) EnsureHook(IDisposable seat, int pid, string nativeDir);

    /// <summary>フックがもうRUNNINGで動いているか。分からなければ<c>false</c>。</summary>
    bool HookRunning(int pid, string nativeDir);

    /// <summary>フレームの待ち・画面の表示・音を飛ばせるようにする。または元に戻す。</summary>
    /// <remarks>注入済みのDLLが行うので<see cref="EnsureHook"/>の後に呼ぶ。同じゲームに同じ値で呼んだら2回目からは何もしない。</remarks>
    /// <param name="fps">1秒あたりのフレーム数の上限。0なら上限なし。<c>null</c>なら元に戻す。</param>
    (bool Ok, string Detail) SetFastScan(int pid, string nativeDir, int? fps);
}

/// <summary><see cref="ISeatHost"/>の本番の実装。<c>TH09.BusHost</c>を呼ぶのはこのクラスだけにする。</summary>
/// <remarks>共有メモリの作成と注入用のexeの起動は<c>TH09.BusHost</c>の中だけで行う。</remarks>
[SupportedOSPlatform("windows")]
public sealed class BusHostSeats : ISeatHost
{
    public static readonly BusHostSeats Instance = new();

    // 引き受け済みのゲームと上限。リプレイごとに注入用のexeを起動しないために覚える
    private (int Pid, int? Fps) _fast;

    public IDisposable TakeSeat(Action<string> log) => TickBusHost.EnsureHosted(log);

    /// <inheritdoc/>
    /// <remarks>使う注入用のexeとDLLは<paramref name="nativeDir"/>の下から<c>InjectorPaths</c>が選ぶ。</remarks>
    public (bool Ok, string Detail) EnsureHook(IDisposable seat, int pid, string nativeDir)
    {
        // 検査用の偽の共有メモリのまま本物のゲームに注入しない
        if (seat is not BusSeat real)
        {
            throw new ArgumentException("本物の注入には本物の席が要ります（"
                                        + (seat?.GetType().Name ?? "null") + "が来ました）");
        }
        var run = InjectorControl.EnsureHookRunning(real, pid, nativeDir);
        // ゲームが同じpidで起動し直されていたら、引き受けは消えている
        if (run.Injected) _fast = default;
        return (run.Ok, run.Detail);
    }

    /// <inheritdoc/>
    public bool HookRunning(int pid, string nativeDir)
    {
        try { return InjectorControl.QueryStatus(nativeDir, pid).Running; }
        catch (InjectorException) { return false; }
    }

    /// <inheritdoc/>
    public (bool Ok, string Detail) SetFastScan(int pid, string nativeDir, int? fps)
    {
        if (_fast == (pid, fps)) return (true, "");
        _fast = default;
        var result = InjectorControl.SetFastScan(nativeDir, pid, fps);
        if (result.Ok) _fast = (pid, fps);
        return result;
    }

    /// <summary>ゲームに読み込まれているDLLのバージョンが違うときの理由。検査で使う。</summary>
    public const string OtherBuildReason = InjectorControl.OtherBuildDetail;

    /// <summary>注入に失敗した理由から監視の画面の上段に出す文を選ぶ。</summary>
    public static string HookNotice(string detail) => detail switch
    {
        InjectorControl.OtherBuildDetail => MonitorLines.HookOtherBuild,
        InjectorControl.AccessDeniedDetail => MonitorLines.HookAccessDenied,
        _ => MonitorLines.HookFailed,
    };

    /// <summary>座標リングの共有メモリを用意する。</summary>
    /// <remarks>
    /// 座標リングは走査の間ずっと同じ1つを使う。リプレイごとに用意し直すTick Busとは寿命が違うので<see cref="ISeatHost"/>には入れていない。
    /// 閉じるのは呼び出し側。検査では<see cref="CaptureParts.Options.CoordSeat"/>で差し替える。
    /// </remarks>
    public static IDisposable TakeCoordSeat(Action<string> log) =>
        TickBusHost.EnsureCoordHosted(log);
}

/// <summary>Tick Busの用意、フックの注入、tickの読み取りをまとめて行う。</summary>
/// <remarks>
/// 監視と走査（<c>--single</c> / <c>--auto</c> / <c>--batch</c>）が共通で使う。使用中のTick Busは初期化せずに開くので同じプロセスで2回呼んでもよい。
/// フックをRUNNINGにできなければ<see cref="ScanSetupFailed"/>を投げる。ゲームのメモリを一定間隔で読む方式（ポーリング）には切り替えない。Layer 0の記録をすべてtick単位にそろえるため。
/// ゲームのpidは呼び出し側が渡す。ゲームの起動と終了はしない。OSへのキー入力もしない。
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class LivePorts : IDisposable
{
    /// <summary>リングをさかのぼる量に足す余裕（秒）。</summary>
    /// <remarks>読み取りを作り終えるまでにゲームが書いたtickを取り戻すための見積もり。足りなくても先頭のtickが少し欠けるだけで済む。</remarks>
    public const double RewindSlackSeconds = 3.0;

    /// <summary>リングをさかのぼる量の上限（tick）。</summary>
    /// <remarks>さかのぼりすぎると1本前のリプレイのラウンド開始を新しい対戦の始まりと誤判定して別のマッチを記録することがある。</remarks>
    public const int RewindMaxTicks = 1200;

    /// <summary>経過時間をtick数に直すときの1秒あたりのtick数。</summary>
    /// <remarks>読み取りを作り終えるまでは倍速にしないので等速の60で計算する。</remarks>
    public const double RewindTicksPerSecond = 60.0;

    /// <summary>ゲームが動いていないときのエラー文。</summary>
    public const string GameMissing = "エラー: th09.exeが見つかりません。ゲームを起動してください。";

    private readonly IDisposable _seat;
    private readonly Action<string> _log;
    private readonly double _startedAt;
    private readonly Func<double> _clock;
    private readonly Func<TickBusReader> _openBus;

    private LivePorts(IDisposable seat, Action<string> log, double startedAt, Func<double> clock,
                      Func<TickBusReader> openBus, string hookDetail)
    {
        _seat = seat;
        _log = log;
        _startedAt = startedAt;
        _clock = clock;
        _openBus = openBus;
        HookDetail = hookDetail;
    }

    /// <summary>フックをRUNNINGにしたときの説明。そのままログに出せる。</summary>
    public string HookDetail { get; }

    /// <summary><see cref="Open"/>の設定。</summary>
    /// <param name="AttachDelaySec">注入する前に待つ秒数。vpatchやadonis2が読み込まれる前に注入しようとすると中止されるので待つ。0のときとフックがもう動いているときは待たない。</param>
    /// <param name="NativeDir"><c>native</c>フォルダ。<c>null</c>なら<c>Paths.Default.NativeDir</c>。</param>
    /// <param name="Host"><c>null</c>なら本番の<see cref="BusHostSeats"/>。</param>
    /// <param name="Sleep">指定した秒数だけ待つ関数。検査で実時間を待たないように差し替える。</param>
    /// <param name="OpenBus">Tick Busを読み取り専用で開く関数。<c>null</c>なら本番の名前で開く。</param>
    public sealed record Options(
        int Pid,
        Action<string> Log,
        double AttachDelaySec = 0.0,
        string? NativeDir = null,
        ISeatHost? Host = null,
        Action<double>? Sleep = null,
        Func<double>? Clock = null,
        Func<TickBusReader>? OpenBus = null);

    /// <summary>Tick Busを用意してフックを注入する。tickの読み取りは<see cref="OpenSource"/>で作る。</summary>
    /// <exception cref="ScanSetupFailed">ゲームが動いていないか、フックをRUNNINGにできない。</exception>
    public static LivePorts Open(Options o)
    {
        ArgumentNullException.ThrowIfNull(o);
        var log = o.Log;
        var host = o.Host ?? BusHostSeats.Instance;
        var clock = o.Clock ?? (() => (double)Environment.TickCount64 / 1000.0);
        // さかのぼる量の計算に使うので待つ前の時刻を取る
        var startedAt = clock();
        if (o.Pid <= 0)
            throw new ScanSetupFailed(GameMissing);

        // 注入より先に共有メモリを用意する。DLLは共有メモリを開くだけで作らないので先に注入するとARMEDのままになりtickを書かない
        IDisposable seat = host.TakeSeat(log);
        try
        {
            var nativeDir = o.NativeDir ?? Paths.Default.NativeDir;
            // 走査は再生を始める前に注入を済ませているので、ここで待つと1本ごとに再生が等速のまま待つだけになる
            if (o.AttachDelaySec > 0 && !host.HookRunning(o.Pid, nativeDir))
                (o.Sleep ?? DefaultSleep)(o.AttachDelaySec);
            var (ok, detail) = host.EnsureHook(seat, o.Pid, nativeDir);
            if (!ok)
            {
                throw new ScanSetupFailed(
                    "エラー: tickフックをRUNNINGにできません（" + detail + "）。" + Lf
                    + "       入力注入にはフックが必要です。--single で手動再生してください。")
                {
                    HookDetail = detail,
                    HookNotice = BusHostSeats.HookNotice(detail),
                };
            }
            return new LivePorts(seat, log, startedAt, clock,
                                 o.OpenBus ?? (() => TickBusReader.OpenVerified(TickBusReader.DefaultName)),
                                 detail);
        }
        catch
        {
            // 呼び出し側はまだ戻り値を受け取っていないので閉じられない
            seat.Dispose();
            throw;
        }
    }

    /// <summary>tickの読み取りを作る。</summary>
    /// <remarks>
    /// <see cref="Open"/>を始めてからの経過時間の分だけリングをさかのぼる。待ちや注入に時間がかかってもその間のtickを読める。
    /// <see cref="Record.LiveTickSource.Start"/>は捕捉ループが呼ぶ。
    /// </remarks>
    /// <param name="gameAlive">ゲームがまだ動いているかを返す関数。<c>null</c>なら不明として扱う。</param>
    /// <param name="replaceRewinds">ロールバックで進め直したtickを後から来た方で置き換えるか（<see cref="LiveTickSource.Options.ReplaceRewinds"/>）。監視で<c>HiganRTool.dll</c>が読み込まれているときだけ<c>true</c>にする。</param>
    public LiveTickSource OpenSource(bool adonisLoaded, Func<bool>? gameAlive, bool replaceRewinds = false)
    {
        var rewind = RewindTicks(_clock() - _startedAt);
        return new LiveTickSource(_openBus(),
                                  new LiveTickSource.Options(RingRewind: rewind, ReplaceRewinds: replaceRewinds), _log)
        {
            AdonisLoaded = adonisLoaded,
            GameAlive = gameAlive,
        };
    }

    /// <summary>経過時間からリングをさかのぼるtick数を計算する。上限は<see cref="RewindMaxTicks"/>。</summary>
    public static int RewindTicks(double elapsedSeconds) =>
        Math.Min(RewindMaxTicks,
                 (int)((elapsedSeconds + RewindSlackSeconds) * RewindTicksPerSecond));

    /// <summary>用意したTick Busの共有メモリを閉じる。</summary>
    public void Dispose() => _seat.Dispose();

    /// <summary>指定した秒数だけ待つ。0以下なら待たない。<c>Thread.Sleep</c>に負の値を渡すと無期限に待つか例外になるため。</summary>
    private static void DefaultSleep(double seconds)
    {
        var ms = (int)Math.Round(seconds * 1000.0);
        if (ms > 0) Thread.Sleep(ms);
    }
}

/// <summary>ゲームのメニューを操作してリプレイを1本再生し、再生中のtickを記録する（<c>--auto</c>と<c>--batch</c>）。</summary>
/// <remarks>
/// 次の順番で行う。1〜3は入れ替えると記録できない。
/// 1. 座標リングを用意する。DLLが座標リングを開くのはフックがRUNNINGになるときだけなので注入より後に作ると使われない
/// 2. Tick Busを用意する
/// 3. フックを注入する。メニュー操作のキーもフックが入力するので操作より先に行う
/// 4. メニューを操作して再生を始める
/// 5. 読み取りが始まったら全速にする
/// 6. 一覧に戻ったら60fpsに戻して捕捉を終え、共有メモリを閉じる
/// 全速で進めるのはDLLで、フレームの待ちを飛ばす。vpatchやHiganRToolの早送りは使わない（<see cref="ISeatHost.SetFastScan"/>）。
/// 60fpsにするのは再生を始めてから読み取りが始まるまでと、読み取りが遅れたときだけ。メニューも全速で操作する。
/// 再生中はメニューの構造体が解放されているのでメニューのキーは送らない。
/// ゲームの起動と終了はしない。キーはDLLがゲームの中で入力し、OSには送らない。
/// </remarks>
[SupportedOSPlatform("windows")]
public static class AutoPlay
{
    /// <summary>走査の速さに関するログの先頭。</summary>
    public const string SpeedLogPrefix = "[speed] ";

    /// <summary>外からの入力を止めることに関するログの先頭。</summary>
    public const string LockLogPrefix = "[lock] ";

    /// <summary>走査中の例外から台帳（<c>replay_scan_items.status</c>）に書く値を決める。</summary>
    /// <remarks>準備の失敗とメニュー操作の失敗を分けて記録する。それ以外の例外は<see cref="FailureStatus"/>が中断とエラーに分ける。</remarks>
    public static string StatusOf(Exception exc)
    {
        ArgumentNullException.ThrowIfNull(exc);
        if (exc is ScanSetupFailed) return CaptureStatus.SetupFailed;
        if (exc is MenuDriverError) return CaptureStatus.MenuFailed;
        return FailureStatus.Of(exc);
    }

    /// <summary>1本分の設定。</summary>
    /// <param name="Slot">リプレイを置いたスロットの番号（1〜25）。</param>
    /// <param name="Pid">ゲームのプロセスの番号。0以下ならゲームが動いていないとみなす。</param>
    /// <param name="MakeSink">キーを送る先を作る関数。Tick Busを用意した後に呼ぶ。本番の<see cref="TickBusChannel"/>は既にある共有メモリを開くだけなので先に呼ぶと失敗する。</param>
    /// <param name="Capture">捕捉を実行する関数。引数は再生が終わって一覧に戻ったかを返す関数で、捕捉ループの<c>ShouldStop</c>に渡す。全速の開始とキーの送り直しもこの引数の関数が行うので、読み取りが始まったら繰り返し呼ぶ必要がある。</param>
    /// <param name="CoordRing">座標リングを用意する関数。注入より前に1回だけ呼ぶ。座標リングはプロセスに1つなので戻り値は閉じない。<c>null</c>のときと<c>null</c>を返したときは座標リングを使わない。</param>
    /// <param name="Mem">再生中のリプレイのパスを読むためのメモリ。前回の走査の再生が残っているかを判断するときにだけ使う。<c>null</c>ならパスは不明として判断する。閉じるのは呼び出し側。</param>
    /// <param name="DecodedJson">リプレイの復号結果（<c>replays.decoded_json</c>）。再生を始める面を決めるのに使う。<c>null</c>か空なら最初の面から始める。</param>
    /// <param name="NoSkip">等速で再生するかどうか。</param>
    /// <param name="NativeDir"><c>native</c>フォルダ。<c>null</c>なら<c>Paths.Default.NativeDir</c>。</param>
    /// <param name="Host"><c>null</c>なら本番の<see cref="BusHostSeats"/>。</param>
    /// <param name="Clock">今の時刻（秒）を返す関数。検査で実時間を待たないように差し替える。</param>
    /// <param name="StillAlive">そのpidのゲームがまだ動いているかを返す関数。<c>null</c>なら動いているとみなす。ゲームが終了していたら再生を抜ける操作を省く。</param>
    /// <param name="Unread">ゲームが書いてまだ読んでいないtickの数を返す関数。増えたら追い付くまで倍速を止める（<see cref="SpeedBrake"/>）。別のスレッドから呼ばれる。<c>null</c>なら倍速を止めない。</param>
    /// <param name="Watch">渡した処理を繰り返し呼ぶものを作る関数。戻り値を閉じると呼ぶのをやめる。<c>null</c>なら専用のスレッド（<see cref="BrakeWatch"/>）を使う。</param>
    /// <param name="NoDraw">走査の間、描画・画面の表示・音を止めるか。</param>
    /// <param name="Fps">1秒あたりのフレーム数の上限。0なら上限なし。</param>
    /// <param name="Cancel">走査の中断の合図。再生を始めるまでのメニュー操作の間に見る。捕捉中の中断は<paramref name="Capture"/>の側で扱う。</param>
    public sealed record Options(
        int Slot,
        int Pid,
        IMenuView View,
        Func<IInputSink> MakeSink,
        Func<Func<bool>, CaptureResult> Capture,
        Func<IDisposable?>? CoordRing = null,
        IMenuMemory? Mem = null,
        string? DecodedJson = null,
        bool NoSkip = false,
        string? NativeDir = null,
        ISeatHost? Host = null,
        Action<string>? Log = null,
        Func<double>? Clock = null,
        Action<double>? Sleep = null,
        double Poll = 0.001,
        Func<int, bool>? StillAlive = null,
        Func<uint?>? Unread = null,
        Func<Action, IDisposable>? Watch = null,
        bool NoDraw = false,
        int Fps = 0,
        CancellationToken Cancel = default);

    /// <summary>1本再生して記録する。</summary>
    /// <returns><see cref="Options.Capture"/>の戻り値。</returns>
    /// <exception cref="ScanSetupFailed">再生を始める準備ができなかった（ゲームが動いていない、フックがRUNNINGにならない、セルが空）。</exception>
    /// <exception cref="MenuDriverError">メニュー操作の失敗。</exception>
    public static CaptureResult Run(Options o)
    {
        ArgumentNullException.ThrowIfNull(o);
        var log = o.Log ?? MenuDriver.DefaultLog;
        var host = o.Host ?? BusHostSeats.Instance;
        var clock = o.Clock ?? (() => (double)Environment.TickCount64 / 1000.0);

        int cell = MenuMap.CellOfSlot(o.Slot);
        if (o.Pid <= 0)
            throw new ScanSetupFailed(LivePorts.GameMissing);

        // 注入より前に用意する。閉じるのは呼び出し側
        _ = o.CoordRing?.Invoke();

        // Tick Busの用意とフックの注入。メニュー操作のキーを送るのにフックが要るので捕捉ループが行うのを待たずにここで済ませる
        var ports = LivePorts.Open(new LivePorts.Options(
            Pid: o.Pid, Log: log, AttachDelaySec: 0.0, NativeDir: o.NativeDir,
            Host: host, Sleep: o.Sleep, Clock: clock));
        IInputSink? sink = null;
        // 走査の再生がゲームに残っている可能性があるか。前回の走査が残した再生を終わらせる途中で中断したときもtrue
        bool playbackStarted = false;
        MenuDriver? driver = null;
        CaptureResult? captured = null;
        IDisposable? watch = null;
        try
        {
            TakeSpeed(host, o, log);
            // キーを送る先はTick Busの共有メモリを開くので用意した後に作る
            IInputSink live = o.MakeSink();
            sink = live;
            // パッドの入力はゲームが前面でなくても届く。別のゲームの操作でメニューが動いたり再生がポーズされたりしないように等速の走査でも外からの入力を止める。
            // 解除するのは最後のReleaseAll。走査が強制終了されても送り直しが30秒途切れればDLLが解除する
            live.LockInput = true;
            log(LockLogPrefix + "走査の間ずっとパッドとキーボードを締め出します"
                + "（止めるときはアプリ本体の「停止」。送り直しが30秒途切れれば自動で解けます）。");
            var drv = new MenuDriver(o.View, live, log, clock, o.Sleep ?? (static sec => FineWait.For(sec * 1000.0)), o.Poll)
            {
                FastFields = TickWords.CmdFieldBits.NoWait | (o.NoDraw && !o.NoSkip ? TickWords.CmdFieldBits.NoDraw : 0u),
                StopRequested = o.Cancel,
            };
            driver = drv;
            // 前回の走査が強制終了されるとリプレイが再生されたまま残っていることがある。
            // EnsureTitleは再生中に入力を送らずに待つのでそのままでは時間切れのMenuLostになる。
            // 前回の走査がスロットを元に戻さずに終わった証拠があるときだけ先に再生を終わらせる。証拠がなければ利用者が見ているリプレイかもしれないので止めない
            try
            {
                ReplaySlots.RecoverLeftoverPlayback(drv, o.View, o.Mem, log);
            }
            catch (OperationCanceledException)
            {
                // 早送りの途中で中断したので再生が残っている。finallyでポーズのメニューから抜ける
                playbackStarted = true;
                throw;
            }
            // メニューが読めなければ利用者がプレイ中かリプレイを見ている途中かもしれないので、メニューに戻るまで全速にしない
            bool inMenu = drv.Observe().Valid;
            if (inMenu) drv.HoldMenu();
            drv.EnsureTitle();
            if (!inMenu) drv.HoldMenu();
            drv.EnterReplayList();
            if (!o.View.CellOccupied(cell))
            {
                throw new ScanSetupFailed(
                    "エラー: セル" + cell.ToString(CultureInfo.InvariantCulture)
                    + "（スロット" + Slot2(o.Slot) + "）が空です。リプレイを置けていません。");
            }
            drv.OpenCell(cell);

            // ステージスキップで作られたリプレイは先頭の面にデータがない。1面から再生するとすぐに終わる。
            // ゲームのstage_offsetsでは見分けられないので復号結果のスコアから始める面を決める
            int wantStage = 0;
            var stages = ReplayStages.P1Stages(o.DecodedJson);
            if (stages.Count > 0) wantStage = (int)stages[0].Index;
            if (wantStage != 0)
            {
                log("このリプレイは" + Num(wantStage + 1) + "面から始まります（先頭"
                    + Num(wantStage) + "面はデータ無し）。");
                drv.SelectStartStage(wantStage);
            }
            // 再生の開始を確認している間は中断しない。決定のキーを送った後に抜けると始まった再生が残る
            drv.StopRequested = default;
            // 読み取りが始まる前に全速で再生すると、読む前のtickがリングの中で上書きされて先頭が欠ける
            drv.HoldSlow();
            drv.StartPlayback();
            playbackStarted = true;
            log("再生を開始しました（スロット" + Slot2(o.Slot) + " / セル"
                + Num(cell) + "）。");
            // 捕捉ループが繰り返し呼ぶBackInMenuで、全速の開始、指示の送り直し、再生が終わったかの判定を行う。
            // 終わったことを知らせないと捕捉ループはtickを読めない時間が2秒続くまで待つ。全速ではその間に数万tickが無駄に進む
            double lastRenew = 0.0;
            bool engaged = false;
            bool returned = false;
            // 指示は捕捉ループ（送り直し）と監視のスレッド（速さの切り替え）の両方が書く
            var sending = new Lock();
            var told = false;
            var brake = o.NoSkip || o.Unread is null ? null : new SpeedBrake(o.Unread, fast =>
            {
                lock (sending)
                {
                    if (fast) drv.HoldFast();
                    else drv.HoldSlow();
                }
            });
            // 前の再生の判定結果が残っていると始まってすぐに一覧へ戻ったと誤判定する
            drv.ResetListReturn();

            bool BackInMenu()
            {
                double now = clock();
                // 最初に呼ばれたときには読み取りが始まっている
                if (!engaged)
                {
                    if (!o.NoSkip) drv.HoldFast();
                    engaged = true;
                    lastRenew = now;
                    log(o.NoSkip ? "等速で再生します（--no-skip）。"
                                 : "読み取りが始まったので全速にします。");
                    if (brake is not null)
                        watch = (o.Watch ?? (step => new BrakeWatch(step)))(() => brake.Step());
                }
                // 指示は30秒送らないと切れるので、切れる前に送り直す
                else if (now - lastRenew >= MenuDriver.RenewSec)
                {
                    lock (sending) live.Renew();
                    lastRenew = now;
                }
                if (!told && brake is { Count: > 0 })
                {
                    told = true;
                    log("読み取りが遅れたので、追い付くまで倍速を止めます（必要なたびに自動で切り替えます）。");
                }
                if (!drv.ListReturned()) return false;
                // 後始末の間に速さが切り替わらないようにする
                watch?.Dispose();
                // 残りを読み終わるまで全速で進めない。被弾窓が読み返すtickが上書きされるため
                if (!returned && !o.NoSkip) drv.HoldSlow();
                returned = true;
                return true;
            }

            captured = o.Capture(BackInMenu);
            if (brake is { Count: > 0 })
                log("読み取りを待つために倍速を止めた回数: " + Num(brake.Count) + "回");
            return captured;
        }
        finally
        {
            // 監視のスレッドが後始末の入力に割り込まないように最初に止める
            watch?.Dispose();
            // 最後まで記録できなかったときはポーズのメニューから再生を抜ける。残すと等速で再生が続いて次の走査がタイトルに戻れない。
            // 外からの入力を止めている間（ReleaseAllの前）に行う。呼び出し側がスロットを元に戻すのはこの後
            if (playbackStarted && driver is not null
                && !string.Equals(captured?.Status, CaptureStatus.Captured, StringComparison.Ordinal)
                && (o.StillAlive is not { } running || running(o.Pid)))
            {
                LeaveUnfinishedPlayback(driver, log, o.Slot);
            }
            // 記録できたら締め出しと描画の停止を残し、次のリプレイまでの間に画面が動かないようにする。
            // 走査が終わればRestoreSpeedが解き、走査が強制終了されても送り直しが30秒途切れればDLLが解く
            bool keep = !o.NoSkip && string.Equals(captured?.Status, CaptureStatus.Captured, StringComparison.Ordinal);
            if (sink is not null && !keep)
            {
                // 後始末の失敗で元の例外を隠さないようにここの例外は捨てる
                try { sink.ReleaseAll(); }
                catch (Exception) { }
            }
            // 読み取り（Mem）とキーを送る先は呼び出し側が閉じる
            ports.Dispose();
        }
    }

    /// <summary>フレームの待ちと描画の処理をDLLに引き受けさせる。</summary>
    /// <exception cref="ScanSetupFailed">引き受けられない。60fpsのままでは1本に何分もかかるので走査を始めない。</exception>
    private static void TakeSpeed(ISeatHost host, Options o, Action<string> log)
    {
        bool ok;
        string detail;
        try
        {
            (ok, detail) = host.SetFastScan(o.Pid, o.NativeDir ?? Paths.Default.NativeDir, o.Fps);
        }
        catch (InjectorException exc)
        {
            (ok, detail) = (false, exc.Message);
        }
        if (!ok)
        {
            throw new ScanSetupFailed("エラー: 走査を速くする準備ができません（" + detail + "）。" + Lf
                                      + "       花映塚を終了し、起動し直してから走査してください。");
        }
        if (detail.Length > 0) log(SpeedLogPrefix + detail);
    }

    /// <summary>走査が終わったら呼ぶ。締め出しと描画の停止を解き、待ちと描画の処理をゲームに返す。</summary>
    /// <remarks>失敗しても例外を出さない。指示が30秒途切れればDLLが何も飛ばさなくなるので、ゲームは普段どおりに動く。</remarks>
    public static void RestoreSpeed(ISeatHost host, int pid, Action<string> log, string? nativeDir = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(log);
        try
        {
            var (ok, detail) = host.SetFastScan(pid, nativeDir ?? Paths.Default.NativeDir, null);
            log(SpeedLogPrefix + (ok ? detail : "警告: " + detail));
        }
        catch (Exception exc)
        {
            log(SpeedLogPrefix + "警告: 待ちと描画の処理を元に戻せません: " + exc.Message);
        }
    }

    /// <summary>途中で終わった走査の再生をポーズのメニューから抜けて終わらせる。</summary>
    /// <remarks>失敗しても例外を投げない。投げると入力の解放やスロットの復元などの残りの後始末が実行されない。</remarks>
    private static void LeaveUnfinishedPlayback(MenuDriver drv, Action<string> log, int slot)
    {
        try
        {
            drv.LeaveReplayByPause("途中で終わった走査のリプレイ（スロット" + Slot2(slot) + "）");
        }
        catch (PlaybackAbortFailed exc)
        {
            // メッセージに手動でタイトルへ戻す案内が入っている
            log("警告: " + exc.Message);
        }
        catch (Exception exc)
        {
            log("警告: 走査のリプレイの再生を終わらせられませんでした（" + exc.GetType().Name + ": "
                + exc.Message + "）。手動でタイトルへ戻してください。ゲームは終了させないでください。");
        }
    }


    private static string Slot2(int slot) => slot.ToString("D2", CultureInfo.InvariantCulture);
}
