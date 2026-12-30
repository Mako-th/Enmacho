using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Runtime.Versioning;
using TH09.TickBus;
using W = TH09.Generated.TickWords;

namespace TH09.Drive;

/// <summary>ゲームのキー入力に書き込む命令を送る。</summary>
/// <remarks>本番は<see cref="TickBusChannel"/>。検査では偽物に差し替えて共有メモリなしで送った命令の順番を調べる。</remarks>
public interface IInputChannel
{
    /// <summary>命令を1つ送る。適用中の命令があれば置き換わる。</summary>
    /// <param name="mask">押すキーのビット。ゲームの入力の値と同じ並び。値は<c>MenuMapLayout</c>のBitOkやBitSkipなど。</param>
    /// <param name="ticks">押し続けるtick数。ゲームのtickで数えるので倍速でも押すtick数は変わらない。</param>
    /// <param name="fields">
    /// 書き込み方を選ぶビット（cmd_fields）。0x20から上は<c>TickWords.CmdFieldBits</c>に名前がある。
    /// bit0〜4: InputManager[2]（0x004ACF34。キーボードとパッドの合成入力）のどの値に書くか。すべて0なら先頭の入力マスクだけ
    /// 0x20: フレームの待ちを飛ばす
    /// 0x40: 今の入力に足すのではなく置き換える。パッドとキーボードの入力が消える
    /// 0x80: 描画・画面の表示・音を飛ばす
    /// 0x20から上は<paramref name="ticks"/>が過ぎても、次の命令が来るか30秒たつまで続く
    /// </param>
    /// <returns>Seq = この命令の世代番号、Acked = 待ち時間のうちにフックが受け取ったか。</returns>
    (uint Seq, bool Acked) Send(uint mask, int ticks, uint fields);

    /// <summary>適用中の命令を打ち切る。ゲームの入力への書き込みが止まる。</summary>
    (uint Seq, bool Acked) Cancel();

    /// <summary>フックの状態（<c>TickWords.HookStates</c>）。読めなければnull。</summary>
    /// <remarks>0はIDLE（フックが入っていない）の意味なので読めないときに0を返さない。</remarks>
    uint? HookState();
}

/// <summary>共有メモリのTick Busに入力の命令を書く。ゲームに注入したDLLのフックが読んでゲームの入力に書き込む。</summary>
/// <remarks>
/// 共有メモリは作らず、監視か走査のホストが作ったものを開く。先にホストが動いている必要がある。ホストは命令を書かない。
/// 命令はfields → mask → ticks → 世代番号（cmd_seq）の順に書く。フックは世代番号が変わったときに残りの3つを読むので世代番号を先に書くと前の命令の値が混ざる。x86では書いた順に見えるのでメモリバリアは要らない。
/// 排他はしない。複数のスレッドから送るときは呼び出し元でロックする。
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class TickBusChannel : IInputChannel, IDisposable
{
    /// <summary>フックが命令を受け取ったかを調べる間隔（ミリ秒）。</summary>
    private const int PollMilliseconds = 1;

    private readonly double _timeoutSeconds;
    private MemoryMappedFile? _section;
    private MemoryMappedViewAccessor? _header;

    /// <summary>本番のTick Busを開く。</summary>
    /// <param name="timeoutSeconds">フックが命令を受け取るのを待つ秒数。0以下なら待たないのでAckedは常にfalseになる。</param>
    /// <exception cref="TickBusLayoutException">Tick Busがないか書き込み用に開けない。</exception>
    public TickBusChannel(double timeoutSeconds = 1.0)
        : this(TickBusReader.DefaultName, timeoutSeconds) { }

    /// <summary>名前を指定して開く。検査では必ず本番と別の名前にする。同じ名前だと動いているゲームに入力が届く。</summary>
    public TickBusChannel(string name, double timeoutSeconds = 1.0)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        _timeoutSeconds = timeoutSeconds;
        try
        {
            _section = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.ReadWrite);
            _header = _section.CreateViewAccessor(0, TickBusLayout.HeaderSize,
                                                  MemoryMappedFileAccess.ReadWrite);
        }
        catch (Exception exc) when (exc is FileNotFoundException or IOException
                                        or UnauthorizedAccessException)
        {
            Dispose();
            throw new TickBusLayoutException(
                $"入力を書く機能を開けません（{name}）: {exc.Message}"
                + "。席を作る側（監視のtickフック、または走査）が先に居る必要があります。");
        }
    }

    public (uint Seq, bool Acked) Send(uint mask, int ticks, uint fields)
    {
        var header = _header ?? throw new ObjectDisposedException(nameof(TickBusChannel));
        uint seq = Read(W.Header.CmdSeqOffset) + 1;
        if (seq == 0) seq = 1;                 // 0は「まだ送っていない」と区別できないので使わない
        // フックはcmd_seqの変化を見て読むので必ず最後に書く
        Write(W.Header.CmdFieldsOffset, fields);
        Write(W.Header.CmdMaskOffset, mask);
        Write(W.Header.CmdTicksOffset, unchecked((uint)ticks));
        Write(W.Header.CmdSeqOffset, seq);
        if (_timeoutSeconds <= 0) return (seq, false);

        // 実時間で待つ。ゲームが止まっているとtickは進まない
        long deadline = Environment.TickCount64 + (long)(_timeoutSeconds * 1000);
        while (Environment.TickCount64 < deadline)
        {
            if (Read(W.Header.CmdAckOffset) == seq) return (seq, true);
            FineWait.For(PollMilliseconds);
        }
        return (seq, false);
        void Write(int offset, uint value) => header.Write(offset, value);
    }

    public (uint Seq, bool Acked) Cancel() => Send(0, 0, 0);

    public uint? HookState()
    {
        try
        {
            return _header is null ? null : Read(W.Header.HookStateOffset);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private uint Read(int offset)
        => _header is null ? 0u : _header.ReadUInt32(offset);

    /// <summary>閉じる。共有メモリはホストが持っているので消えない。</summary>
    public void Dispose()
    {
        _header?.Dispose();
        _header = null;
        _section?.Dispose();
        _section = null;
    }
}

/// <summary>Tick Busを通してゲームへキー入力を送る。OSのキー入力は使わないので前面のウィンドウに影響しない。</summary>
/// <remarks>
/// Tick Busの命令は1つしか置けない。新しい命令を送ると前の命令は消える。保持中に別のキーを押しても保持が外れないようこのクラスが保持中のキーを覚えて送り直す。
/// 保持に付けたfieldsは<see cref="Tap"/>の押下にも付ける。付けないと押している間だけ60fpsに戻り、画面も動く。
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class TickBusInput : IInputSink
{
    private readonly IInputChannel _channel;
    private readonly Action<int> _sleep;

    /// <param name="sleep">指定したミリ秒だけ待つ関数。nullなら<see cref="FineWait"/>で待つ。検査では実際には待たない関数を渡す。</param>
    public TickBusInput(IInputChannel channel, Action<int>? sleep = null)
    {
        ArgumentNullException.ThrowIfNull(channel);
        _channel = channel;
        _sleep = sleep ?? (static ms => FineWait.For(ms));
    }

    /// <summary><see cref="Tap"/>で押すtick数の既定値。</summary>
    public int TapTicks { get; init; } = 6;

    /// <summary>キーを押してから離すまでに待つ時間（ミリ秒）。この間にゲームが押下を読む。</summary>
    public int PressMilliseconds { get; init; } = 50;

    /// <summary>キーを離してから次の操作までに空ける時間（ミリ秒）。</summary>
    /// <remarks>ゲームは前のフレームで離れていたキーが押されたときだけ反応する。間を空けないと同じキーの2回目が無視される。</remarks>
    public int GapMilliseconds { get; init; } = 33;

    /// <summary>待ちを飛ばしている間の<see cref="PressMilliseconds"/>と<see cref="GapMilliseconds"/>の代わり（ミリ秒）。この間に数十フレーム進む。</summary>
    public int FastMilliseconds { get; init; } = 2;

    /// <summary>保持の命令のtick数。</summary>
    /// <remarks>全速では数秒で切れるが、切れるのは押しているキーだけ。</remarks>
    public int HoldTicks { get; init; } = 100000;

    /// <summary>保持中のキーのビット。0 = 保持なし。</summary>
    public uint Hold { get; private set; }

    /// <summary>保持中のキーを送るときに付けるfields。</summary>
    public uint HoldFields { get; private set; }

    /// <summary>外からの入力を締め出すときにcmd_fieldsへ立てるビット（TICKBUS_CMD_FIELD_EXCLUSIVE）。</summary>
    public const uint LockField = W.CmdFieldBits.Exclusive;

    /// <inheritdoc/>
    /// <remarks>trueの間は<see cref="Tap"/>の押下も含めて送る命令すべてに<see cref="LockField"/>を付ける。付けない命令があるとその命令の間はパッドの入力がゲームに届く。</remarks>
    public bool LockInput { get; set; }

    /// <summary>送った命令の数。打ち切りも数える。</summary>
    public int Sent { get; private set; }

    public bool Tap(uint mask, int ticks = 0)
    {
        int use = ticks == 0 ? TapTicks : ticks;
        bool fast = (HoldFields & W.CmdFieldBits.NoWait) != 0;
        bool acked = Write(Hold | mask, use, HoldFields);
        _sleep(fast ? FastMilliseconds : PressMilliseconds);
        // 押したキーだけを離して保持中のキーに戻す
        Write(Hold, HoldTicks, HoldFields);
        _sleep(fast ? FastMilliseconds : GapMilliseconds);
        return acked;
    }

    public bool SetHold(uint mask, uint fields = 0)
    {
        Hold = mask;
        HoldFields = fields;
        return Write(mask, HoldTicks, HoldFields);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// 保持中のキーがなければ何も送らずにtrueを返す。ゲームのメモリに書き込まないため。
    /// 締め出し中は保持がなくても送る。締め出しはDLLが毎tick入力を置き換えて実現している。30秒送り直さないとDLLが締め出しをやめる。
    /// </remarks>
    public bool Renew()
        => (Hold == 0 && HoldFields == 0 && !LockInput) || Write(Hold, HoldTicks, HoldFields);

    /// <inheritdoc/>
    /// <remarks>締め出しも解く。<see cref="LockInput"/>をtrueのままにすると次に送る命令でまた締め出してしまう。</remarks>
    public bool ReleaseAll()
    {
        Hold = 0;
        HoldFields = 0;
        LockInput = false;
        return Write(0, 0, 0);
    }

    public uint? HookState() => _channel.HookState();

    private bool Write(uint mask, int ticks, uint fields)
    {
        Sent++;
        if (LockInput) fields |= LockField;
        // 送る物が何もなければ打ち切る。締め出し中のマスク0は「入力を0で置き換え続ける」命令なので打ち切らずに送る。
        // ticksが0（ReleaseAll）なら締め出し中でも打ち切る
        bool cancel = ticks == 0 || (mask == 0 && fields == 0);
        var (_, acked) = cancel ? _channel.Cancel() : _channel.Send(mask, ticks, fields);
        return acked;
    }
}
