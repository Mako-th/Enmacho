using TH09.Generated;

namespace TH09.Drive;

/// <summary>ゲームのメニューをキー入力で操作する。キーを送るたびに画面の状態を読み、期待どおりに変わらなければ送り直す。</summary>
/// <remarks>
/// キー1回分の操作は<see cref="Commit"/>。画面の番号とカーソルの位置は[0x004AC8C0]の指すMainMenuから読む。
/// 1. 入場アニメ中（<c>SUB_ENTERING</c>）と画面の遷移中に送ったキーは捨てられる。終わるのを待ってから送る
/// 2. 同じキーを続けて送るときは間でキーを離す。ゲームは<c>(cur ^ prev) &amp; cur</c>で押した瞬間だけを見るので離さないと2回目が無視される。離す時間は<see cref="IInputSink"/>の実装が入れる
/// 3. 再生中はMainMenuが解放されて別の用途に使われる。<see cref="MenuState.Valid"/>がfalseの間はメニューのキーを送らない。例外はタイトルデモとポーズのメニューを抜けるときだけ
/// 4. 画面が変わったかを、MainMenuが読めなくなることだけで確認しない。解放された後も古い値が読めることがあり、いつまでも変わらないように見えるため
/// ゲームに触るのは<see cref="IMenuView"/>と<see cref="IInputSink"/>だけ。時刻と待ちも差し替えられるのでゲームなしで検査できる。
/// </remarks>
public class MenuDriver
{
    /// <summary>全速で進めるときに送り続けるcmd_fields。0なら全速にしない。<see cref="AutoPlay"/>が決める。</summary>
    /// <remarks>待ちを飛ばす<see cref="TickWords.CmdFieldBits.NoWait"/>に、描画と音も止めるなら<see cref="TickWords.CmdFieldBits.NoDraw"/>を足した値。</remarks>
    public uint FastFields { get; set; }

    /// <summary>60fpsに戻すときに送り続けるcmd_fields。描画と音は止めたままにする。</summary>
    private uint SlowFields => FastFields & ~TickWords.CmdFieldBits.NoWait;

    /// <summary>何も出力しないログ。</summary>
    public static readonly Action<string> Quiet = _ => { };

    public static void DefaultLog(string message) =>
        Console.WriteLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message);

    protected IMenuView View { get; }

    protected IInputSink Sink { get; }

    protected Action<string> Log { get; }

    /// <summary>いまの時刻（秒）。</summary>
    protected Func<double> Clock { get; }

    /// <summary>指定した秒数だけ待つ。</summary>
    protected Action<double> Sleep { get; }

    /// <summary>状態を読む間隔（秒）。</summary>
    protected double Poll { get; }

    /// <summary>キーを1回押すときの長さ（tick）。</summary>
    protected int TapTicks { get; }

    /// <summary>キーを送ってから期待した変化を待つ秒数。過ぎたら送り直す。</summary>
    /// <remarks>長くするとキーを取りこぼしたときの送り直しが遅れる。短くしてもキーを離す時間は<see cref="IInputSink"/>が入れるので続けて送ったキーは無視されない。</remarks>
    public double ConfirmSec { get; set; } = 1.0;

    /// <summary>最後に読んだ状態。まだ読んでいなければ<c>null</c>。</summary>
    public MenuState? Last { get; private set; }

    /// <summary>キーを送った回数。</summary>
    public int Taps { get; protected set; }

    /// <summary>キーを送っても<see cref="ConfirmSec"/>の間に期待した変化がなかった回数。</summary>
    public int Resends { get; private set; }

    // ListReturnedの判定の途中経過。再生を始めるたびにResetListReturnで初期化する
    private bool _leftMenu;
    private int _listStable;

    /// <param name="log">1行ずつの出力先。<c>null</c>なら標準出力。出力しないなら<see cref="Quiet"/>を渡す。</param>
    public MenuDriver(IMenuView view, IInputSink sink, Action<string>? log = null,
                      Func<double>? clock = null, Action<double>? sleep = null,
                      double poll = 1 / 120.0, int tapTicks = 6)
    {
        View = view;
        Sink = sink;
        Log = log ?? DefaultLog;
        Clock = clock ?? (() => (double)Environment.TickCount64 / 1000.0);
        Sleep = sleep ?? (sec => Thread.Sleep((int)(sec * 1000.0)));
        Poll = poll;
        TapTicks = tapTicks;
    }

    /// <summary>停止の合図。待っている間に来ると<see cref="OperationCanceledException"/>を出す。</summary>
    /// <remarks><see cref="LeaveReplayByPause"/>だけは見ない。停止した後の後始末に使うため。</remarks>
    public CancellationToken StopRequested { get; set; }

    private void Pause(double seconds)
    {
        StopRequested.ThrowIfCancellationRequested();
        Sleep(seconds);
    }

    // 観測

    public MenuState Observe()
    {
        Last = View.Read();
        return Last.Value;
    }

    /// <summary><paramref name="pred"/>が成り立つ状態になるまで待つ。</summary>
    /// <remarks><paramref name="timeout"/>が0以下でも1回は読む。キーを送った直後の確認が1回も読まずに失敗するのを防ぐため。</remarks>
    /// <exception cref="MenuTimeout">時間内に成り立たなかった。</exception>
    public MenuState WaitFor(Func<MenuState, bool> pred, double timeout, double? poll = null)
    {
        double interval = poll ?? Poll;
        double deadline = Clock() + Math.Max(0.0, timeout);
        while (true)
        {
            MenuState state = Observe();
            if (pred(state)) return state;
            if (Clock() >= deadline)
                throw new MenuTimeout("期限内に状態が変わりませんでした（最後の状態: " + state.Text() + "）");
            Pause(interval);
        }
    }

    /// <summary>指定した画面が操作できる状態（<c>SUB_READY</c>で遷移中でない）になるまで待つ。</summary>
    private MenuState WaitReady(int screen, double timeout)
    {
        try
        {
            return WaitFor(s => s.Valid && s.ScreenId == (uint)screen
                                && s.Substate == MenuMapLayout.SubReady && !s.Transitioning,
                           timeout);
        }
        catch (MenuTimeout exc)
        {
            throw new MenuTimeout("画面" + screen + "(" + MenuMap.ScreenName((uint)screen)
                                  + ") が操作可能になりません: " + exc.Message);
        }
    }

    /// <summary>メニューのキーを送ってよい状態か。再生中・入場アニメ中・画面の遷移中は送らない。</summary>
    protected static bool Sendable(MenuState state) =>
        state.Valid && !state.Transitioning && state.Substate != MenuMapLayout.SubEntering;

    // キー1回分の操作

    /// <summary><paramref name="mask"/>のキーを送り、<paramref name="afterPred"/>が成り立つまで待つ。成り立たなければ送り直す。</summary>
    /// <remarks>送ってよい状態（<see cref="Sendable"/>）になるまでは送らない。送るのは最大で<paramref name="retries"/> + 1回。待つ時間は全部で<paramref name="timeout"/>秒まで。</remarks>
    /// <exception cref="MenuTimeout">送り直しても成り立たなかった。</exception>
    public MenuState Commit(uint mask, Func<MenuState, bool> afterPred, double timeout, int retries = 3)
    {
        double deadline = Clock() + Math.Max(0.0, timeout);
        int maxTaps = Math.Max(1, retries + 1);
        int sent = 0;
        while (sent < maxTaps && Clock() < deadline)
        {
            try
            {
                WaitFor(Sendable, Math.Max(0.0, deadline - Clock()));
            }
            catch (MenuTimeout)
            {
                break;                          // 送ってよい状態にならないまま時間切れ
            }
            Sink.Tap(mask, TapTicks);
            Taps++;
            sent++;
            // 1回に待つ時間をtimeout ÷ 回数にすると長すぎて取りこぼしたときに送り直すのが数秒遅れる
            try
            {
                return WaitFor(afterPred, Math.Min(ConfirmSec, Math.Max(0.0, deadline - Clock())));
            }
            catch (MenuTimeout)
            {
                Resends++;
                Log("入力" + MenuMap.KeyName(mask) + "が効いていません。再送します（"
                    + sent + "/" + maxTaps + "）");
            }
        }
        throw new MenuTimeout("入力" + MenuMap.KeyName(mask) + "を" + sent
                              + "回送っても状態が変わりませんでした（最後の状態: "
                              + (Last is null ? "未観測" : Last.Value.Text()) + "）");
    }

    // ポーズのメニューから抜ける

    /// <summary>ポーズのメニューから抜けるのを諦めるまでの秒数。</summary>
    /// <remarks>
    /// Escから状態8までは数十フレーム、状態8から再生を抜けるまでは<see cref="MenuMapLayout.PauseCloseFrames"/>フレーム（60fpsで約0.3秒）かかる。
    /// Qが効かずにメニューの項目を4回操作しても間に合い、アプリ本体が停止の操作から子プロセスを強制終了するまでの120秒より十分に短い。
    /// </remarks>
    public const double LeavePauseTimeout = 15.0;

    /// <summary>Escを送ってからポーズが開くのを待つ秒数。過ぎたら送り直す。</summary>
    /// <remarks>開くまでの数フレームより十分に長くする。開いた後にもう1回Escを送ると再開（状態3）になってしまうため。</remarks>
    public const double PauseOpenWaitSec = 2.0;

    /// <summary>ポーズを開くEscを送る回数の上限。</summary>
    public const int PauseOpenMaxTaps = 3;

    /// <summary>Qを送ってから状態8になるのを待つ秒数。過ぎたらメニューの項目を選んで抜ける。</summary>
    public const double PauseQuitWaitSec = 2.0;

    /// <summary>メニューの項目のキーを送ってから状態が変わるのを待つ秒数。過ぎたら同じキーを送り直す。</summary>
    public const double PauseStepWaitSec = 2.0;

    /// <summary>走査のリプレイの再生をポーズのメニューから抜けて終わらせ、メニューに戻す。</summary>
    /// <remarks>
    /// 1. 60fpsに戻す
    /// 2. ポーズが開いていなければEscを送って開く
    /// 3. Qを送る。確認の画面を通らずに状態8（タイトルへ戻る）になる
    /// 4. <see cref="PauseQuitWaitSec"/>秒たっても状態8にならなければメニューの項目を選んで状態8にする（<see cref="PauseMenuKey"/>）
    /// 5. 状態8を見たら何も送らずに待つ。状態8でEscを送ると再開に戻ってしまう
    /// 呼んでよいのは再生中のリプレイが走査のものだと分かっているときだけ。利用者が見ているリプレイを終わらせないため。
    /// メニューが読めて再生中フラグがfalseの状態を<see cref="StableReads"/>回続けて読んだら、戻ったと判断する。
    /// 戻る画面はリプレイ選択（画面11）かタイトル。どちらでも次の走査の<see cref="EnsureTitle"/>がタイトルへ戻す。
    /// 抜けられなくてもゲームのプロセスは終了させない。
    /// </remarks>
    /// <param name="reason">走査のものだと判断した根拠。ログに出す。</param>
    /// <exception cref="PlaybackAbortFailed">ポーズの状態を読めない、Escを送ってもポーズが開かない、または<paramref name="timeout"/>秒までに抜けられない。</exception>
    public MenuState LeaveReplayByPause(string reason, double? timeout = null)
    {
        if (ViewTitleDemo() == true)
        {
            Log("タイトルデモなのでポーズから抜けません（ensure_titleに任せます）。");
            return Observe();
        }
        if (!ViewReplayPlaying())
        {
            // 再生していなければ何も送らない
            Log("再生していないのでポーズから抜けません（" + Observe().Text() + "）");
            return Last!.Value;
        }

        double limit = timeout ?? LeavePauseTimeout;
        Log("走査のリプレイをポーズのメニューから抜けて終わらせます: " + reason);
        double deadline = Clock() + Math.Max(0.0, limit);
        // 早送りのままだとポーズのメニューも倍速で動く
        HoldSlow();

        int stable = 0;
        bool leaving = false;           // 状態8を見たか。見た後は何も送らない
        int escTaps = 0;
        double lastEsc = double.NegativeInfinity;
        bool quitSent = false;
        double quitAt = 0.0;
        bool menuPath = false;
        int steps = 0;
        uint stepState = uint.MaxValue; // 最後にメニューの項目のキーを送ったときの状態
        double stepAt = double.NegativeInfinity;
        string lastPause = "未観測";
        while (true)
        {
            bool playing = ViewReplayPlaying();
            MenuState st = Observe();
            if (!playing)
            {
                if (st.Valid && ++stable >= StableReads)
                {
                    Log("再生が終わってメニューへ戻りました（" + st.Text() + "）");
                    return st;
                }
                if (!st.Valid) stable = 0;
            }
            else
            {
                stable = 0;
                PauseMenuState? read = ViewPause();
                if (read is null)
                {
                    throw new PlaybackAbortFailed(
                        "ポーズのメニューの状態を読めません。読めないまま入力は送りません。"
                        + "手動でタイトルへ戻してください。ゲームは終了させないでください。");
                }
                PauseMenuState p = read.Value;
                lastPause = p.Text();
                double now = Clock();
                if (p.Open && p.State == MenuMapLayout.PauseLeaving)
                {
                    leaving = true;
                }
                if (leaving)
                {
                    // 再生を抜けるのを待つ
                }
                else if (!p.Open)
                {
                    if (now - lastEsc >= PauseOpenWaitSec)
                    {
                        if (escTaps >= PauseOpenMaxTaps)
                        {
                            throw new PlaybackAbortFailed(
                                "Escを" + escTaps + "回送ってもポーズが開きません（最後の状態: " + lastPause
                                + "）。手動でタイトルへ戻してください。ゲームは終了させないでください。");
                        }
                        Log("ポーズを開きます: Escを送ります（" + (escTaps + 1) + "/" + PauseOpenMaxTaps + "）");
                        SendPauseKey(MenuMapLayout.BitCancel);
                        escTaps++;
                        lastEsc = now;
                    }
                }
                else if (!menuPath)
                {
                    if (!quitSent)
                    {
                        Log("ポーズ中です。Qを送ってタイトルへ戻ります（" + lastPause + "）");
                        SendPauseKey(MenuMapLayout.BitQuit);
                        quitSent = true;
                        quitAt = now;
                    }
                    else if (now - quitAt >= PauseQuitWaitSec)
                    {
                        menuPath = true;
                        Log("Qが効きません。メニューの項目を選んでタイトルへ戻ります（" + lastPause + "）");
                    }
                }
                if (menuPath && !leaving && p.Open)
                {
                    uint? key = PauseMenuKey(p);
                    bool waiting = p.State == stepState && now - stepAt < PauseStepWaitSec;
                    if (key is { } k && !waiting)
                    {
                        Log("メニューの道: 状態" + p.State + "で" + MenuMap.KeyName(k)
                            + "を送ります（" + (steps + 1) + "手目）");
                        SendPauseKey(k);
                        steps++;
                        stepState = p.State;
                        stepAt = now;
                    }
                }
            }
            if (Clock() >= deadline)
            {
                throw new PlaybackAbortFailed(
                    "ポーズのメニューから" + FormatG(limit) + "秒で抜けられません（最後の状態: " + lastPause
                    + " / Esc" + escTaps + "回・Q" + (quitSent ? 1 : 0) + "回・メニューの道" + steps
                    + "手）。手動でタイトルへ戻してください。ゲームは終了させないでください。");
            }
            Sleep(Poll);
        }
    }

    /// <summary>ポーズのメニューでいまの状態から1つ進めるキー。キーを送らないときは<c>null</c>。</summary>
    /// <remarks>
    /// 再開（状態1）で下 → 「タイトルへ戻る」（2）で決定 → 確認の「いいえ」（5）で下 → 「はい」（4）で決定 → 状態8
    /// 状態1・2・4・5に入ってから<see cref="MenuMapLayout.PauseReadFrames"/>フレームの間はゲームがキーを読まないので送らない。
    /// </remarks>
    private static uint? PauseMenuKey(PauseMenuState p)
    {
        if (p.Frames < (uint)MenuMapLayout.PauseReadFrames) return null;
        return p.State switch
        {
            MenuMapLayout.PauseCursorResume => MenuMapLayout.BitDown,
            MenuMapLayout.PauseCursorTitle => MenuMapLayout.BitOk,
            MenuMapLayout.PauseConfirmNo => MenuMapLayout.BitDown,
            MenuMapLayout.PauseConfirmYes => MenuMapLayout.BitOk,
            _ => null,
        };
    }

    /// <summary>ポーズのメニューにキーを1回送る。届かなくても警告だけにする。呼び出し側が次に状態を読んで判断するため。</summary>
    private void SendPauseKey(uint mask)
    {
        bool acked = Sink.Tap(mask, TapTicks);
        Taps++;
        if (!acked)
            Log("警告: 入力" + MenuMap.KeyName(mask) + "がackされませんでした" + HoldFailureReason());
    }

    /// <summary>ポーズの状態を読む。読めなければ<c>null</c>。</summary>
    private PauseMenuState? ViewPause()
    {
        try
        {
            return View.Pause();
        }
        catch (Exception)                       // 理由を問わず読めなかったことにする。呼び出し側はキーを送らない
        {
            return null;
        }
    }

    // 画面遷移

    /// <summary>どの画面からでもタイトル（画面1）へ戻る。</summary>
    /// <remarks>
    /// メニューにいればX（キャンセル）を送って戻る。タイトルに着いたらXを送らない。タイトルでXを送ったときの動作は未確認。
    /// 再生中は何も送らず、終わるのを待つ。利用者が見ているリプレイを止めないため。
    /// タイトルデモだと確定したときだけはOK(Z)を送って抜ける。デモか判定できないとき（<c>null</c>）は送らない。
    /// 戻れなくてもゲームのプロセスは終了させない。
    /// </remarks>
    /// <exception cref="MenuLost">キーを<paramref name="maxCancels"/>回送るか、<paramref name="timeout"/>秒待っても戻れなかった。</exception>
    public virtual MenuState EnsureTitle(int maxCancels = 8, double timeout = 60.0)
    {
        double deadline = Clock() + Math.Max(0.0, timeout);
        int cancels = 0;
        int demoTaps = 0;
        while (true)
        {
            MenuState state = Observe();
            if (state.Valid && state.ScreenId == MenuMapLayout.ScreenTitle)
            {
                if (state.Substate == MenuMapLayout.SubReady && !state.Transitioning
                    && state.Anim >= MenuMapLayout.TitleInputFrame) return state;
            }
            else if (Sendable(state))
            {
                if (cancels >= maxCancels)
                {
                    throw new MenuLost("Xを" + cancels + "回送ってもタイトルへ戻れません（最後の状態: "
                                       + state.Text() + "）。手で操作してタイトルへ戻してください。");
                }
                Log("タイトルへ戻ります: Xを送ります（" + (cancels + 1) + "/" + maxCancels
                    + "、現在" + state.Text() + "）");
                Sink.Tap(MenuMapLayout.BitCancel, TapTicks);
                Taps++;
                cancels++;
                // 画面が変わるのを待つ。変わらなければ次の周回で送り直す
                uint before = state.ScreenId;
                try
                {
                    WaitFor(s => !s.Valid || s.ScreenId != before,
                            Math.Min(2.0, Math.Max(0.0, deadline - Clock())));
                }
                catch (MenuTimeout) { }
                continue;
            }
            else if (!state.Valid && ViewTitleDemo() == true)
            {
                // trueのときだけ送る。falseはリプレイの再生、nullは判定できないとき
                if (demoTaps >= maxCancels)
                {
                    throw new MenuLost("タイトルデモにOKを" + demoTaps
                                       + "回送っても抜けられません（最後の状態: " + state.Text()
                                       + "）。手で操作してタイトルへ戻してください。");
                }
                Log("タイトルデモを検出しました。OK(Z) を送って抜けます（" + (demoTaps + 1)
                    + "/" + maxCancels + "）");
                Sink.Tap(MenuMapLayout.BitOk, TapTicks);
                Taps++;
                demoTaps++;
                // MainMenuが読めるようになるのを待つ。読めなければ次の周回で送り直す
                try
                {
                    WaitFor(s => s.Valid, Math.Min(2.0, Math.Max(0.0, deadline - Clock())));
                }
                catch (MenuTimeout) { }
                continue;
            }
            // 再生中・入場アニメ中・画面の遷移中は何も送らずに待つ
            if (Clock() >= deadline)
            {
                throw new MenuLost("タイトルへ戻れないまま" + FormatG(timeout)
                                   + "秒が過ぎました（最後の状態: " + state.Text() + "）");
            }
            Pause(Poll);
        }
    }

    /// <summary>タイトルへ戻ってからリプレイ選択画面（画面11）に入る。</summary>
    public MenuState EnterReplayList(double timeout = 30.0)
    {
        MenuState state = EnsureTitle();
        // タイトルの項目の数は未確定。端から反対の端へ移れるとは仮定せず、1つずつ動かす
        int guard = MenuMapLayout.TitleCursorMax + 2;
        while (state.Cursor != MenuMapLayout.TitleItemReplay)
        {
            if (guard <= 0)
                throw new MenuTimeout("タイトルのカーソルをREPLAY(" + MenuMapLayout.TitleItemReplay + ") へ寄せられません");
            guard--;
            bool up = state.Cursor > MenuMapLayout.TitleItemReplay;
            uint key = up ? MenuMapLayout.BitUp : MenuMapLayout.BitDown;
            uint want = up ? state.Cursor - 1 : state.Cursor + 1;
            state = Commit(key, s => s.Valid && s.ScreenId == MenuMapLayout.ScreenTitle && s.Cursor == want,
                           timeout: 5.0);
        }
        Commit(MenuMapLayout.BitOk, s => s.Valid && s.ScreenId == MenuMapLayout.ScreenReplayList, timeout);
        state = WaitReady(MenuMapLayout.ScreenReplayList, timeout);
        Log("リプレイ選択画面に入りました（cursor=" + state.Cursor + "）");
        return state;
    }

    // リプレイ選択画面の中

    /// <summary>リプレイ選択画面のカーソルを<paramref name="cell"/>へ動かす。1回動かすごとに位置を確認する。</summary>
    public MenuState MoveCursorTo(int cell, int maxSteps = 60)
    {
        if (cell < 0 || cell >= MenuMapLayout.CellCount)
            throw new ArgumentException("セル番号は0.." + (MenuMapLayout.CellCount - 1) + "です: " + cell);
        MenuState state = WaitReady(MenuMapLayout.ScreenReplayList, 10.0);
        if (state.Substate != MenuMapLayout.SubReady)
            throw new UnexpectedScreen("一覧が操作可能ではありません: " + state.Text());
        int steps = 0;
        while (state.Cursor != (uint)cell)
        {
            if (steps >= maxSteps)
                throw new MenuTimeout("カーソルを" + cell + "へ動かせません（" + steps
                                      + "手で打ち切り、現在" + state.Cursor + "）");
            // 毎回いまの位置から経路を計算するので取りこぼしてもずれても最短で着く
            uint key = MenuMap.CursorPath((int)state.Cursor, cell)[0];
            uint want = (uint)MenuMap.ApplyKey((int)state.Cursor, key);
            state = Commit(key, s => s.Valid && s.ScreenId == MenuMapLayout.ScreenReplayList
                                     && s.Substate == MenuMapLayout.SubReady && s.Cursor == want,
                           timeout: 5.0);
            steps++;
        }
        return state;
    }

    /// <summary>リプレイ選択画面でセルを選び、概要画面（substate 2）を開く。</summary>
    /// <exception cref="EmptyCell">セルが空。キーは送っていない。</exception>
    public MenuState OpenCell(int cell, double timeout = 10.0)
    {
        if (!View.CellOccupied(cell))
        {
            int? slot = MenuMap.SlotOfCell(cell);
            string where = slot is null ? "ud枠" : "th9_" + slot.Value.ToString("D2") + ".rpy";
            throw new EmptyCell("セル" + cell + "（" + where + "）は空です（slot_ptrsがNULL）。開きません。");
        }
        MoveCursorTo(cell);
        MenuState state = Commit(MenuMapLayout.BitOk,
                                 s => s.Valid && s.ScreenId == MenuMapLayout.ScreenReplayList
                                      && s.Substate == MenuMapLayout.SubDetail, timeout);
        if (state.Chosen != (uint)cell)
            Log("注意: chosen_cell=" + state.Chosen + "が指定セル" + cell + "と違います");
        return state;
    }

    /// <summary>概要画面で再生を始める面にカーソルを動かす。</summary>
    /// <remarks>
    /// 途中の面から始まるリプレイでは必ず呼ぶ。データのない面から始めると1面だけ再生して終わる。
    /// カーソルは0〜9。端から反対の端へ移れるかは未確認なので1つずつ動かす。
    /// </remarks>
    /// <param name="target">再生を始める面。0 = 1面。</param>
    public MenuState SelectStartStage(int target, double timeout = 10.0)
    {
        MenuState state = Observe();
        if (!(state.Valid && state.Substate == MenuMapLayout.SubDetail))
            throw new UnexpectedScreen("概要画面に居ません: " + state.Text());
        int guard = MenuMapLayout.StageSlots + 2;
        while (state.Cursor != (uint)target)
        {
            if (guard <= 0)
                throw new MenuTimeout("開始面カーソルを" + target + "へ寄せられません（現在" + state.Cursor + "）");
            guard--;
            bool up = state.Cursor > (uint)target;
            uint key = up ? MenuMapLayout.BitUp : MenuMapLayout.BitDown;
            uint want = up ? state.Cursor - 1 : state.Cursor + 1;
            state = Commit(key, s => s.Valid && s.Substate == MenuMapLayout.SubDetail && s.Cursor == want,
                           timeout);
        }
        Log("開始面カーソルを" + target + "に合わせました。");
        return state;
    }

    /// <summary>再生中フラグを読む。読めなければ再生中ではないとみなす。</summary>
    private bool ViewReplayPlaying()
    {
        try
        {
            return View.ReplayPlaying();
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>タイトルデモを再生中かを読む。例外が出たら<c>null</c>（判定できない）。</summary>
    private bool? ViewTitleDemo()
    {
        try
        {
            return View.TitleDemo();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>ゲームが再生の決定を受け付けて<c>slot_ptrs[cell]</c>を0にしたか。</summary>
    private bool SlotReleased(uint cell)
    {
        if (cell >= MenuMapLayout.CellCount) return false;   // 範囲外の値は解放済みのメモリを読んだものなので根拠にしない
        try
        {
            return !View.CellOccupied((int)cell);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>再生が始まったと判断した根拠。まだ始まっていなければ空文字列。</summary>
    /// <remarks>
    /// 1つだけでは始まったことを見落とすか、気付くのが遅れるので全部を見る。
    /// MainMenuが読めなくなる: 解放されたメモリ（111KB）が上書きされない回もあり、そのときはいつまでも起きない
    /// <c>slot_ptrs</c>が0になる: 決定を受け付けたフレームで必ず0になる（0x00426A39）。ただしMainMenuの中にある
    /// 再生中フラグ: MainMenuの外にあるので解放されても読める。立つまで2〜3秒かかる
    /// </remarks>
    private string PlaybackStarted(MenuState s, uint cell)
    {
        if (!s.Valid) return "メニューが読めなくなった";
        if (s.Substate != MenuMapLayout.SubDetail) return "概要画面から抜けた";
        if (SlotReleased(cell)) return "slot_ptrs[" + cell + "] がNULL化された";
        if (ViewReplayPlaying()) return "ReplayManagerが再生中";
        return "";
    }

    /// <summary>概要画面で決定を送り、再生が始まるのを待つ。</summary>
    /// <remarks>始まったかは<see cref="PlaybackStarted"/>で判断する。再生中はMainMenuを読めないのでその後の様子はTick Busで読む。</remarks>
    public virtual void StartPlayback(double timeout = 10.0)
    {
        MenuState state = Observe();
        if (!(state.Valid && state.Substate == MenuMapLayout.SubDetail))
            throw new UnexpectedScreen("概要画面に居ません: " + state.Text());
        // 概要画面で開いているセル
        uint cell = state.Chosen;
        var why = new List<string>();

        bool Started(MenuState s)
        {
            string reason = PlaybackStarted(s, cell);
            if (reason.Length != 0) why.Add(reason);
            return reason.Length != 0;
        }

        Commit(MenuMapLayout.BitOk, Started, timeout);
        Log("再生を開始しました（" + (why.Count > 0 ? why[0] : "根拠不明")
            + "。以降はTick Bus側で観測すること）");
    }

    /// <summary>skipの保持を送り直す間隔（秒）。</summary>
    /// <remarks>保持はcmd_ticksで切れる。入力の締め出し（<see cref="IInputSink.LockInput"/>）も命令が30秒来ないと解けるのでどちらよりも短くする。</remarks>
    public const double RenewSec = 10.0;

    /// <summary>メニューに戻ったと判断するまでに、同じ結果を続けて読む回数。</summary>
    /// <remarks>再生中はMainMenuのあったメモリが別の用途に使われ、たまたま画面11・substate 1に見えることがある。そのような値は長く続かないので続けて読めたときだけ信用する。</remarks>
    public const int StableReads = 5;

    /// <summary><see cref="ListReturned"/>の判定を初期化する。再生を始めるたびに呼ぶ。</summary>
    /// <remarks>呼ばないと前の再生で「一度読めなくなった」と覚えたままになり、再生を始めた直後に一覧へ戻ったと判定してしまう。</remarks>
    public void ResetListReturn()
    {
        _leftMenu = false;
        _listStable = 0;
    }

    /// <summary>再生が終わってリプレイ選択画面へ戻ったか。再生中にくり返し呼ぶ。</summary>
    /// <remarks>
    /// 次の3つがそろったら真にする。
    /// 1. MainMenuが一度読めなくなった。再生を始めた直後はまだ画面11が読めるのでこの条件がないとすぐに戻ったと判定してしまう
    /// 2. 画面11・substate 1を<see cref="StableReads"/>回続けて読んだ
    /// 3. その間、再生中フラグ（[[0x004A7E64]+0x114]）が立っていない。解放済みのメモリが画面11に見え続け、2だけでは再生中に戻ったと判定することがあるため
    /// 再生が終わればフラグは消える（未確認。実機で消えるのは見ていない）。新しいMainMenuの最初のtick（state = 0、anim = 0。0x00429EA9）がReplayManagerを破棄し（0x00420AD0）、ポインタを0にする（0x00429F2A〜0x00429F35）。
    /// その手前で0x0043CAE0が0以外を返すと破棄せずに抜ける（0x00429F11〜0x00429F24）。このときはメニューの初期化も進まず画面11にならない（推定）ので捕捉の上限時間（<see cref="CaptureRequest.Timeout"/>）で終わる。
    /// </remarks>
    public bool ListReturned(MenuState? state = null)
    {
        MenuState st = state ?? Observe();
        if (!st.Valid)
        {
            _leftMenu = true;
            _listStable = 0;
            return false;
        }
        if (!_leftMenu) return false;
        if (!(st.ScreenId == MenuMapLayout.ScreenReplayList && st.Substate == MenuMapLayout.SubReady
              && !st.Transitioning))
        {
            _listStable = 0;
            return false;
        }
        // 再生中フラグは画面が一覧に見えるときだけ読む。ほかのときは読んでも結果が変わらない
        if (ViewReplayPlaying())
        {
            _listStable = 0;
            return false;
        }
        _listStable++;
        return _listStable >= StableReads;
    }

    /// <summary>再生が終わってリプレイ選択画面へ戻るまで待つ。その間はskipの保持を送り直す。</summary>
    /// <remarks>
    /// 保持が切れると等速に戻り、9面のStoryでは10分かかる。
    /// 送り直しが届かなくても警告だけにする。次の周回でまた送れるため。
    /// </remarks>
    public virtual MenuState WaitListAgain(double timeout = 900.0)
    {
        double deadline = Clock() + Math.Max(0.0, timeout);
        double nextRenew = Clock() + RenewSec;
        ResetListReturn();
        while (Clock() < deadline)
        {
            if (ListReturned()) return Last!.Value;
            double now = Clock();
            if (now >= nextRenew)
            {
                if (!Sink.Renew())
                {
                    Log("警告: skip保持の再送(renew)がackされませんでした" + HoldFailureReason()
                        + "次の周回で再送します。");
                }
                nextRenew = now + RenewSec;
            }
            Pause(Poll);
        }
        throw new MenuTimeout("再生が" + timeout.ToString("F0") + "秒で終わりませんでした（最後の状態: "
                              + (Last is null ? "未観測" : Last.Value.Text()) + "）");
    }

    // スキップ保持

    /// <summary>キーが届かなかったときの警告に添える、フックの状態の文。状態を読めなければ空文字列。</summary>
    /// <remarks>IDLEかARMEDならフックがまだRUNNINGになっていないことが原因だと分かる。</remarks>
    private string HoldFailureReason()
    {
        uint? state;
        try
        {
            state = Sink.HookState();
        }
        catch (Exception)
        {
            return "";
        }
        if (state is null) return "";
        string text = TickWords.HookStates.Text(state.Value);
        if (state.Value == TickWords.HookStates.Idle || state.Value == TickWords.HookStates.Armed)
        {
            return "（hook_state=" + text + ": "
                   + (state.Value == TickWords.HookStates.Idle ? "フックが刺さっていません。"
                                                               : "フックは刺さっていますが動いていません。")
                   + "th09_inject.exe --run でRUNNINGにしてください）";
        }
        return "（hook_state=" + text + "）";
    }

    /// <summary>再生を全速にする。</summary>
    /// <exception cref="SkipHoldFailed">指示が届かなかった。続けると等速のまま再生が終わるのを待つことになるので例外にする。</exception>
    public void HoldFast()
    {
        if (!Sink.SetHold(0, FastFields))
            throw new SkipHoldFailed("全速にする指示がackされませんでした" + HoldFailureReason());
    }

    /// <summary>メニューを全速にする。</summary>
    /// <remarks>
    /// タイトルは入力が1,500フレームないとデモを始める（0x0042A14D）。全速では0.1秒もかからないので、メニューが使わないキー（Ctrl）を押したままにして始まらないようにする。
    /// 再生中はCtrlを送らない。vpatchやHiganRToolの早送りが反応するため。
    /// </remarks>
    public void HoldMenu()
    {
        if (!Sink.SetHold(FastFields == 0 ? 0 : MenuMapLayout.BitSkip, FastFields))
            Log("警告: メニューを全速にする指示がackされませんでした" + HoldFailureReason());
    }

    /// <summary>60fpsに戻す。描画と音は止めたままにする。</summary>
    /// <remarks>届かなくても例外にしない。<c>finally</c>から呼ばれ、例外を出すと残りの後始末が行われないため。</remarks>
    public void HoldSlow()
    {
        if (!Sink.SetHold(0, SlowFields))
            Log("警告: 60fpsに戻す指示がackされませんでした" + HoldFailureReason());
    }

    /// <summary>秒数を有効数字6桁までの文字列にする。末尾の0は付けない。</summary>
    private static string FormatG(double value) => value.ToString("G6");
}
