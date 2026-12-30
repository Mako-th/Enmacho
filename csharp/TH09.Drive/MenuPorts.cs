namespace TH09.Drive;

/// <summary>メニューの状態を読む。</summary>
/// <remarks>
/// メニューの操作でゲームに触るのはこのinterfaceと<see cref="IInputSink"/>だけ。検査では両方を疑似ゲームに差し替える。
/// <see cref="Read"/>と<see cref="CellOccupied"/>以外は実装しなくてもよい。既定の実装は読めなかったときと同じ値を返す。
/// </remarks>
public interface IMenuView
{
    MenuState Read();

    /// <summary>リプレイの入ったセルか（<c>slot_ptrs[cell]</c>がポインタとして妥当な値か）。</summary>
    bool CellOccupied(int cell);

    /// <summary>リプレイを再生中か（[[0x004A7E64]+0x114]が1）。タイトルデモでも真になる。</summary>
    bool ReplayPlaying() => false;

    /// <summary>タイトルデモを再生中か。<c>true</c> = デモ、<c>false</c> = デモではない、<c>null</c> = 判定できない。</summary>
    /// <remarks><see cref="MenuDriver.EnsureTitle"/>は<c>true</c>のときだけキーを送ってデモを抜ける。確定していないのに<c>true</c>を返すと利用者のリプレイの再生中にキーを送ってしまう。</remarks>
    bool? TitleDemo() => null;

    /// <summary>ポーズのメニューの状態。読めなければ<c>null</c>。</summary>
    /// <remarks>読めないときに閉じている状態を返さない。<see cref="MenuDriver.LeaveReplayByPause"/>がポーズを開こうとしてEscを送ってしまうため。</remarks>
    PauseMenuState? Pause() => null;
}

/// <summary>ゲームにキーを送る。</summary>
/// <remarks>
/// 本物は<see cref="TickBusInput"/>。Tick Busの共有メモリに命令を書き、ゲームの中のDLLがキーを入れる。OSのキー入力は使わない。
/// 戻り値の<c>bool</c>はDLLが命令を受け取ったか（ack）。フックがゲームに入っていないと<c>false</c>になる。確認しないと早送りが始まらない原因が分からなくなる。
/// </remarks>
public interface IInputSink
{
    /// <summary><paramref name="mask"/>のキーを1回押して離す。保持しているキーは押したままにする。</summary>
    /// <param name="ticks">押す長さ。0なら実装の既定の長さ。</param>
    bool Tap(uint mask, int ticks = 0);

    /// <summary>押し続けるキーを<paramref name="mask"/>に置き換える。0なら全部を離す。</summary>
    /// <param name="fields">保持に付けるcmd_fields。<see cref="Tap"/>で押す間も付く。</param>
    bool SetHold(uint mask, uint fields = 0);

    /// <summary>押し続けているキーを全部離し、締め出し（<see cref="LockInput"/>）もやめる。</summary>
    bool ReleaseAll();

    /// <summary>パッドとキーボードの入力を締め出すか。既定は<c>false</c>。</summary>
    /// <remarks>
    /// パッドの入力は花映塚が前面になくても届き、走査中のリプレイがポーズされることがある。そのため走査（<see cref="AutoPlay"/>）の間は締め出す。監視では使わない。利用者の操作を消してしまうため。
    /// 締め出す間は送る命令すべてにcmd_fieldsの締め出しのビットを付ける。DLLはInputManager[2]にキーを足す（OR）代わりに上書きするので外からの入力が消える。
    /// 何も押していない間も「0を書く」命令を送っておく。命令がない間は外からの入力が通る。
    /// 命令が30秒来なければDLLが締め出しをやめる（capture.cの<c>LOCK_LEASE_MS</c>）。走査が強制終了されてもゲームを操作できるようにするため。
    /// </remarks>
    bool LockInput { get; set; }

    /// <summary>押し続けているキーを送り直す。既定の実装は何も送らずに<c>true</c>を返す。</summary>
    bool Renew() => true;

    /// <summary>Tick Busのhook_state（<c>TickWords.HookStates</c>の値）。読めなければ<c>null</c>。0はIDLEなので区別する。</summary>
    /// <remarks>キーが届かなかったときに原因をログに出すために使う。</remarks>
    uint? HookState() => null;
}
