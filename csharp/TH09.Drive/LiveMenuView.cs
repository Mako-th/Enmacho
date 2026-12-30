using System.Globalization;
using TH09.Generated;

namespace TH09.Drive;

/// <summary>動いているゲームのメモリからメニューの状態を読む。書き込みはしない。</summary>
/// <remarks>
/// MainMenuの先頭アドレスは[0x004AC8C0]（<c>MAIN_MENU_PTR</c>）にある。再生が始まってMainMenuが解放されてもこの値は0にならず、解放済みのメモリを指したまま残る。
/// 解放済みのメモリが別の用途で上書きされていれば<see cref="MenuMap.StateProblems"/>がおかしな値を見つける。上書きされていなければ古い値が正しい状態に見えるので毎フレーム増えるはずのanimが止まっていないかも調べる。
/// メモリの読み取りは<see cref="IMenuMemory"/>で受け取る。ゲームなしで検査するため。実機では<see cref="ProcViewMenuMemory"/>を渡す。
/// </remarks>
public sealed class LiveMenuView : IMenuView
{
    /// <summary>MainMenuが止まっていると判定するまでに、同じ(base, anim)を続けて読む回数。</summary>
    /// <remarks>animはMainMenuが動いていれば毎フレーム1増える。回数のほかに<see cref="StaleMilliseconds"/>の経過も要る。</remarks>
    public const int StaleReads = 20;

    /// <summary>MainMenuが止まっていると判定するまでに、同じ(base, anim)が続く時間（ミリ秒）。</summary>
    /// <remarks>空のセルを探すときのように<see cref="CellOccupied"/>を続けて呼ぶと1フレーム（60fpsで16.7ms）の間に<see cref="StaleReads"/>回読んでしまう。その間animが増えないのは正常なので時間も見る。</remarks>
    public const int StaleMilliseconds = 250;

    /// <summary><see cref="AtTitleOrMenu"/>が真を返すまでに、animが続けて進む回数。</summary>
    /// <remarks>監視は0.1秒ごとに呼ぶので約0.3秒かかる。タイトルへ戻ってからマッチを閉じるのがその分だけ遅れる。</remarks>
    public const int AliveStreak = 3;

    private readonly IMenuMemory _mem;
    private readonly Func<long> _clock;
    // MainMenuが止まったかの判定に使う（Read）
    private (uint Base, uint Anim)? _staleKey;
    private int _staleCount;
    private long _staleSince;
    // MainMenuが動いているかの判定に使う（AtTitleOrMenu）
    private (uint Base, uint ScreenId, uint Substate)? _aliveWhere;
    private uint _aliveAnim;
    private int _aliveStreak;

    /// <param name="clock">いまの時刻（ミリ秒）。<c>null</c>なら<see cref="Environment.TickCount64"/>。</param>
    public LiveMenuView(IMenuMemory mem, Func<long>? clock = null)
    {
        ArgumentNullException.ThrowIfNull(mem);
        _mem = mem;
        _clock = clock ?? (() => Environment.TickCount64);
    }

    /// <summary>最後に読めたMainMenuの先頭アドレス（診断用）。</summary>
    public uint LastBase { get; private set; }

    /// <summary>再生中に、止まったMainMenuを読んだ回数（診断用）。</summary>
    public int StaleHits { get; private set; }

    /// <summary><see cref="AtTitleOrMenu"/>が真を返した回数（診断用）。</summary>
    public int AliveHits { get; private set; }

    public bool ReplayPlaying() => MenuMap.ReplayPlaying(_mem);

    /// <inheritdoc/>
    public PauseMenuState? Pause() => MenuMap.ReadPause(_mem);

    /// <inheritdoc/>
    public bool? TitleDemo()
    {
        // 判定にパスは使わないが、検査がメモリを読んだ回数も比べるので渡す
        var check = MenuMap.CheckTitleDemo(_mem, _mem);
        return check.Known ? check.Demo : null;
    }

    public MenuState Read()
    {
        var state = MenuMap.ReadState(_mem);
        if (state.Base != 0) LastBase = state.Base;
        if (!state.Valid)
        {
            _staleKey = null;
            _staleCount = 0;
            return state;
        }
        var key = (state.Base, state.Anim);
        long now = _clock();
        if (_staleKey != key)
        {
            _staleKey = key;
            _staleCount = 1;
            _staleSince = now;
            return state;
        }
        _staleCount++;
        bool frozen = _staleCount >= StaleReads && now - _staleSince >= StaleMilliseconds;
        // 再生中でなければ止まって見えても使える状態として返す。ゲームのtickが止まっているだけのことがあり、無効にすると動いているメニューを操作できなくなるため。
        // 再生中はMainMenuが必ず解放されているので止まって見えるのは解放済みのメモリと判断できる
        if (frozen && ReplayPlaying())
        {
            StaleHits++;
            var seconds = ((now - _staleSince) / 1000.0).ToString("F2", CultureInfo.InvariantCulture);
            return MenuMap.InvalidState(
                "再生中にMainMenuが" + _staleCount.ToString(CultureInfo.InvariantCulture)
                + "回・" + seconds + "秒tickしていません（anim="
                + state.Anim.ToString(CultureInfo.InvariantCulture)
                + "のまま。解放済みブロックの残骸）", state.Base);
        }
        return state;
    }

    /// <summary>タイトルかメニューの画面にいるか。監視がマッチを閉じてよいかの判断に使う。</summary>
    /// <remarks>
    /// MainMenuを読めるかどうかでは判断しない。MainMenuが解放された後も古い値がそのまま読めることがあるため。
    /// anim（+0x1B230）が進んだことを見る。MainMenuが動いていれば毎フレーム1増え、解放済みなら増えない。
    /// 真にするのは同じ画面・同じsubstateのまま<see cref="AliveStreak"/>回続けて進んだときだけ。解放済みのメモリの中身も面が変わるたびに変わり、animが増えたように見えることがありうるため。
    /// 画面の遷移中は偽を返す。MainMenu::on_tickがすぐに戻り、animが進まないため。
    /// 判断できないときも偽を返す。誤って真を返すとプレイの途中でマッチが閉じてしまう。誤って偽を返しても閉じるのが遅れるだけで済む。
    /// </remarks>
    public bool AtTitleOrMenu()
    {
        var state = Read();
        if (!state.Valid || state.Transitioning)
        {
            _aliveWhere = null;
            _aliveStreak = 0;
            return false;
        }
        var where = (state.Base, state.ScreenId, state.Substate);
        // 画面が変わるとanimは0から数え直すので同じ画面で進んだときだけ数える
        if (_aliveWhere is { } was && was == where && state.Anim > _aliveAnim) _aliveStreak++;
        else _aliveStreak = 0;
        _aliveWhere = where;
        _aliveAnim = state.Anim;
        if (_aliveStreak < AliveStreak) return false;
        AliveHits++;
        return true;
    }

    /// <inheritdoc/>
    /// <remarks>空のセルにも小さい値が残っているので0以外かどうかでは判定できない。ポインタとして妥当な値かを見る。</remarks>
    public bool CellOccupied(int cell)
    {
        if (cell < 0 || cell >= MenuMapLayout.CellCount)
        {
            // paramNameを渡すと文面の末尾に「(Parameter 'cell')」が付き、検査が比べる文面と変わる
            throw new ArgumentException(
                "セル番号は0.." + (MenuMapLayout.CellCount - 1).ToString(CultureInfo.InvariantCulture)
                + "です: " + cell.ToString(CultureInfo.InvariantCulture));
        }
        var state = Read();
        if (!state.Valid) return false;
        if (!_mem.TryReadUInt32(state.Base + (uint)MenuMapLayout.OffSlotPtrs + 4u * (uint)cell,
                                out uint ptr, out _))
        {
            return false;                 // 読めなければ空のセルとして扱い、開かない
        }
        return MenuMap.PointerLooksValid(ptr);
    }
}
