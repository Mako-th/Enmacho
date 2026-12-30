using System.Buffers.Binary;
using System.Text;
using TH09.Generated;

namespace TH09.Drive;

/// <summary>メニューの定数の表が間違っている（<see cref="MenuMap.SelfCheck"/>が出す）。</summary>
public sealed class MenuMapException : Exception
{
    public MenuMapException(string message) : base(message) { }
}

/// <summary>1回読んだメニューの状態。</summary>
/// <remarks>
/// <see cref="Valid"/>がfalseならほかの値は信用しない。再生中はMainMenuが解放され、別のデータがもっともらしい小さい整数に見えることがある。
/// 値は読んだままのu32で持つ。大きすぎる値も診断の文にそのまま出すため。
/// </remarks>
/// <param name="Valid">MainMenuの値として妥当か（<see cref="MenuMap.StateProblems"/>）。</param>
/// <param name="ScreenId">
/// 画面の番号。
/// 1 = タイトル
/// 11 = リプレイ選択
/// 12 = Music Room
/// 13 = キャラ選択
/// </param>
/// <param name="Substate">0 = 入場アニメ、1 = 操作可能、2 = 概要。</param>
/// <param name="Cursor">カーソルの位置。リプレイ選択画面ではセルの番号（0〜49）、概要画面では再生を始める面（0〜9）。</param>
/// <param name="Anim">MainMenuが動いていれば毎フレーム1増える。画面が変わると0に戻る。</param>
/// <param name="Transitioning">画面の遷移中か。</param>
/// <param name="Chosen">概要画面で開いているセルの番号。</param>
/// <param name="Base">MainMenuの先頭アドレス。読めなければ0。</param>
/// <param name="Reason">妥当でない理由。</param>
public readonly record struct MenuState(
    bool Valid, uint ScreenId, uint Substate, uint Cursor, uint Anim,
    bool Transitioning, uint Chosen, uint Base, string Reason)
{
    /// <summary>診断用の1行。</summary>
    /// <remarks>baseも必ず出す。MainMenuがないのか、解放済みのメモリの古い値を読んでいるのかをログから区別するため。</remarks>
    public string Text()
    {
        if (!Valid)
        {
            return "メニューは生きていません（再生中と思われる）: "
                 + Reason + " [base=" + MenuMap.Hex8(Base) + "]";
        }
        return "screen=" + ScreenId + "(" + MenuMap.ScreenName(ScreenId) + ")"
             + " substate=" + Substate + "(" + MenuMap.SubstateName(Substate) + ")"
             + " cursor=" + Cursor + " anim=" + Anim
             + " trans=" + (Transitioning ? 1 : 0) + " chosen=" + Chosen
             + " base=" + MenuMap.Hex8(Base);
    }
}

/// <summary>1回読んだポーズのメニューの状態。</summary>
/// <param name="Open">ポーズ中か。</param>
/// <param name="State">
/// メニューの状態（<c>MenuMapLayout.Pause*</c>）。閉じている間は0。
/// 1 = 「再開」を選んでいる
/// 2 = 「タイトルへ戻る」を選んでいる
/// 3 = 再開を決定した
/// 4 = 確認の「はい」を選んでいる
/// 5 = 確認の「いいえ」を選んでいる
/// 8 = タイトルへ戻るのを決定した。リプレイでは再生を抜ける
/// </param>
/// <param name="Frames">いまの状態になってからのフレーム数。</param>
public readonly record struct PauseMenuState(bool Open, uint State, uint Frames)
{
    /// <summary>診断用の1行。</summary>
    public string Text() => "pause=" + (Open ? "開" : "閉") + " state=" + State + " frames=" + Frames;
}

/// <summary>タイトルデモを再生中かの判定結果。</summary>
/// <param name="Known">判定できたか。<c>false</c>のときは<paramref name="Demo"/>も<c>false</c>になるが、「デモではない」という意味ではない。</param>
/// <param name="Demo">タイトルデモを再生中か。</param>
/// <param name="State">判定に使った<c>global_state</c>。読めなければ<c>null</c>。</param>
/// <param name="Path">再生中のリプレイのパス。デモのときだけ入る。</param>
public readonly record struct DemoCheck(bool Known, bool Demo, uint? State = null, string? Path = null)
{
    public string Text()
    {
        var parts = new List<string>
        {
            "[" + MenuMap.Hex8(GameAddresses.GlobalState) + "]=" + MenuMap.GlobalStateText(State),
        };
        if (!string.IsNullOrEmpty(Path)) parts.Add("path=" + Path);
        string body = string.Join(" ", parts);
        if (!Known) return "タイトルデモか判定できません（" + body + "）";
        return (Demo ? "タイトルデモ再生中" : "デモではありません") + "（" + body + "）";
    }
}

/// <summary>MainMenu（メニュー画面の状態を持つゲームの構造体）を読む。</summary>
/// <remarks>
/// MainMenuは[0x004AC8C0]（<c>MAIN_MENU_PTR</c>）の指す先にある。中のオフセットと値の意味は<see cref="MenuMapLayout"/>にある。
/// 再生中はMainMenuが解放される。ポインタは0にならず、指す先は別の用途に使われるので<see cref="StateProblems"/>で値の範囲を確認してから使う。
/// リプレイ選択画面のカーソルは50のセルを一周する。上下で1つ、左右で25動く。
/// </remarks>
public static class MenuMap
{
    internal static string Hex8(uint value) => "0x" + value.ToString("X8");

    internal static string Hex4(uint value) => "0x" + value.ToString("X4");

    /// <summary>負にならない剰余。C#の<c>%</c>は負の数を割ると負になる。</summary>
    private static int Mod(int value, int modulus)
    {
        int r = value % modulus;
        return r < 0 ? r + modulus : r;
    }

    // 状態

    /// <summary>読めなかったか、値が妥当でないときの状態。</summary>
    public static MenuState InvalidState(string reason, uint basePtr = 0) =>
        new(false, 0, 0, 0, 0, false, 0, basePtr, reason);

    /// <summary>ユーザーモードのアドレスの範囲に入っているか。</summary>
    public static bool PointerLooksValid(uint ptr) =>
        MenuMapLayout.PtrMin <= ptr && ptr <= MenuMapLayout.PtrMax;

    /// <summary>読んだ値のうち、MainMenuの値としておかしいものを並べる。空なら妥当。</summary>
    /// <remarks>再生中に読むとscreen_idが4・5・8223になったり、transitioningが0と1以外の大きな値になったりする。4と5は画面の番号の範囲に入るのでほかの値も合わせて見る。</remarks>
    public static List<string> StateProblems(uint screenId, uint substate, uint cursor,
                                             uint transitioning,
                                             uint basePtr = MenuMapLayout.PtrMin)
    {
        var bad = new List<string>();
        if (!PointerLooksValid(basePtr))
            bad.Add("ポインタが範囲外 (" + Hex8(basePtr) + ")");
        if (!(MenuMapLayout.ScreenMin <= screenId && screenId <= MenuMapLayout.ScreenMax))
            bad.Add("screen_id=" + screenId + "が" + MenuMapLayout.ScreenMin
                    + ".." + MenuMapLayout.ScreenMax + "の外");
        if (substate > MenuMapLayout.SubMax)
            bad.Add("substate=" + substate + "が0.." + MenuMapLayout.SubMax + "の外");
        // 上限が分かっているのはリプレイ選択画面の50セルだけ。ほかの画面にはタイトルの上限を使う
        int limit = screenId == MenuMapLayout.ScreenReplayList
            ? MenuMapLayout.CellCount - 1
            : MenuMapLayout.TitleCursorMax;
        if (cursor > limit)
            bad.Add("cursor=" + cursor + "が0.." + limit + "の外");
        if (transitioning != 0 && transitioning != 1)
            bad.Add("transitioning=" + transitioning + "が0/1以外");
        return bad;
    }

    /// <summary>読んだ値から<see cref="MenuState"/>を作る。おかしい値があれば<see cref="MenuState.Valid"/>をfalseにする。</summary>
    public static MenuState MakeState(uint basePtr, uint cursor, uint substate, uint screenId,
                                      uint anim, uint transitioning, uint chosen)
    {
        var bad = StateProblems(screenId, substate, cursor, transitioning, basePtr);
        return new MenuState(bad.Count == 0, screenId, substate, cursor, anim,
                             transitioning != 0, chosen, basePtr, string.Join(" / ", bad));
    }

    /// <summary>いまのメニューの状態を読む。</summary>
    /// <remarks>
    /// 再生中に読めないのは正常なので例外にせず、<see cref="MenuState.Valid"/>がfalseの状態を返す。
    /// 値を読む順番を変えない。最初に読めなかった値の理由が<see cref="MenuState.Reason"/>に入り、検査がその文を比べるため。
    /// </remarks>
    public static MenuState ReadState(IMenuMemory mem, uint baseAddr = MenuMapLayout.MainMenuPtr)
    {
        if (!mem.TryReadUInt32(baseAddr, out uint basePtr, out string error))
            return InvalidState("ポインタを読めません (" + error + ")");
        if (!PointerLooksValid(basePtr))
            return InvalidState("ポインタが範囲外 (" + Hex8(basePtr) + ")", basePtr);
        if (!mem.TryReadUInt32(basePtr + (uint)MenuMapLayout.OffCursor, out uint cursor, out error)
            || !mem.TryReadUInt32(basePtr + (uint)MenuMapLayout.OffSubstate, out uint substate, out error)
            || !mem.TryReadUInt32(basePtr + (uint)MenuMapLayout.OffScreenId, out uint screenId, out error)
            || !mem.TryReadUInt32(basePtr + (uint)MenuMapLayout.OffAnimStep, out uint anim, out error)
            || !mem.TryReadUInt32(basePtr + (uint)MenuMapLayout.OffTransitioning, out uint transitioning, out error)
            || !mem.TryReadUInt32(basePtr + (uint)MenuMapLayout.OffChosenCell, out uint chosen, out error))
        {
            return InvalidState("フィールドを読めません (" + error + ")", basePtr);
        }
        return MakeState(basePtr, cursor, substate, screenId, anim, transitioning, chosen);
    }

    /// <summary>リプレイを再生中かどうか（[[0x004A7E64]+0x114]が1）。タイトルデモも再生中に入る。読めなければ再生中ではないとみなす。</summary>
    /// <remarks>この値はMainMenuの外（ReplayManager）にあるのでMainMenuが解放された後も正しく読める。</remarks>
    public static bool ReplayPlaying(IMenuMemory mem)
    {
        if (!mem.TryReadUInt32(GameAddresses.ReplayManagerPtr, out uint rm, out _)) return false;
        if (!PointerLooksValid(rm)) return false;   // メニューにいる間は0のことがある
        if (!mem.TryReadUInt32(rm + (uint)MenuMapLayout.OffReplayPlaybackFlag, out uint flag, out _))
            return false;
        return flag == 1;
    }

    /// <summary>ポーズのメニューの状態を読む。読めなければ<c>null</c>。閉じている状態とは区別する。</summary>
    /// <remarks>
    /// ポーズの印（0x004A7ECC）は1バイトだけ読む。続く0x004A7ECDと0x004A7ECEは負けた後のメニューとMatchの試合の終わりのメニューの印なので混ぜない。
    /// 状態を先に、フレーム数を後に読む。間に状態が変わっても、古い状態に小さいフレーム数が付くだけで済む。
    /// フレーム数が<see cref="MenuMapLayout.PauseReadFrames"/>より小さい間は<see cref="MenuDriver"/>がキーを送らないので、古い状態に合わせた誤ったキーは送られない。
    /// </remarks>
    public static PauseMenuState? ReadPause(IMenuMemory mem)
    {
        if (!mem.TryReadBytes(MenuMapLayout.APauseFlag, 1, out byte[] flag, out _) || flag.Length < 1)
            return null;
        if (!mem.TryReadUInt32(MenuMapLayout.APauseMenu + (uint)MenuMapLayout.OffPauseState,
                               out uint state, out _)
            || !mem.TryReadUInt32(MenuMapLayout.APauseMenu + (uint)MenuMapLayout.OffPauseFrames,
                                  out uint frames, out _))
        {
            return null;
        }
        return new PauseMenuState(flag[0] != 0, state, frames);
    }

    // タイトルデモの厳密判定（A_GLOBAL_STATE bit1）

    /// <summary><c>global_state</c>（0x004A7EC4）を読む。読めなければ<c>null</c>。</summary>
    public static uint? ReadGlobalState(IMenuMemory mem) =>
        mem.TryReadUInt32(GameAddresses.GlobalState, out uint value, out _) ? value : null;

    /// <summary>立っているビットの名前を並べた診断用の文字列。</summary>
    public static string GlobalStateText(uint? state)
    {
        if (state is null) return "読めません";
        var names = new List<string>();
        foreach (var (bit, name) in MenuMapLayout.GlobalStateBitNames)
            if ((state.Value & bit) != 0) names.Add(name);
        return Hex4(state.Value) + "(" + (names.Count > 0 ? string.Join("+", names) : "-") + ")";
    }

    /// <summary>再生中のリプレイのパス（0x004A7ED5）を読む。読めないかASCIIでなければ<c>null</c>。</summary>
    /// <param name="mem"><c>null</c>なら読まずに<c>null</c>を返す。</param>
    public static string? ReadReplayPath(IMenuMemory? mem)
    {
        if (mem is null) return null;
        if (!mem.TryReadBytes(MenuMapLayout.AReplayPath, MenuMapLayout.ReplayPathMax,
                              out byte[] raw, out _))
        {
            return null;
        }
        int end = Array.IndexOf(raw, (byte)0);
        if (end < 0) end = raw.Length;
        if (end == 0) return null;
        for (int i = 0; i < end; i++)
            if (raw[i] > 0x7F) return null;         // ASCIIではない
        return Encoding.ASCII.GetString(raw, 0, end);
    }

    /// <summary>タイトルデモを再生中かを判定する。</summary>
    /// <remarks><c>global_state</c>のbit1だけで決める。パスは再生が終わっても残るので判定には使わない。ログに出すためにデモのときだけ読む。</remarks>
    /// <param name="pathReader">パスを読むメモリ。<c>null</c>ならパスを読まない。</param>
    public static DemoCheck CheckTitleDemo(IMenuMemory mem, IMenuMemory? pathReader = null)
    {
        uint? state = ReadGlobalState(mem);
        return state is null ? new DemoCheck(false, false) : CheckTitleDemo(state.Value, pathReader);
    }

    /// <summary>読み終えた<c>global_state</c>の値で判定する。tickの記録に入っている値に使う。</summary>
    public static DemoCheck CheckTitleDemo(uint state, IMenuMemory? pathReader)
    {
        bool demo = (state & MenuMapLayout.GsTitleDemo) != 0;
        return new DemoCheck(true, demo, state, demo ? ReadReplayPath(pathReader) : null);
    }

    // セルとスロット番号の対応

    /// <summary>スロットの番号（<c>th9_NN.rpy</c>の1〜25）をセルの番号（0〜24）にする。</summary>
    /// <remarks>例外に<c>paramName</c>を渡さない。文面の末尾に「(Parameter 'x')」が付き、検査が比べる文面と変わるため。</remarks>
    public static int CellOfSlot(int slot)
    {
        if (slot < 1 || slot > MenuMapLayout.NumberedCells)
            throw new ArgumentException("スロット番号は1.." + MenuMapLayout.NumberedCells + "です: " + slot);
        return slot - 1;
    }

    /// <summary>セルの番号をスロットの番号にする。25〜49のud枠には番号がないので<c>null</c>。</summary>
    public static int? SlotOfCell(int cell)
    {
        if (cell < 0 || cell >= MenuMapLayout.CellCount)
            throw new ArgumentException("セル番号は0.." + (MenuMapLayout.CellCount - 1) + "です: " + cell);
        if (cell >= MenuMapLayout.NumberedCells) return null;
        return cell + 1;
    }

    // カーソル移動の最短経路

    /// <summary>上下だけで<paramref name="diff"/>セル進む最短のキーの並び。</summary>
    private static uint[] Vertical(int diff)
    {
        diff = Mod(diff, MenuMapLayout.CellCount);
        if (diff == 0) return [];
        if (diff <= MenuMapLayout.CellCount - diff)
            return Repeat(MenuMapLayout.BitDown, diff);
        return Repeat(MenuMapLayout.BitUp, MenuMapLayout.CellCount - diff);
    }

    private static uint[] Repeat(uint bit, int count)
    {
        var keys = new uint[count];
        Array.Fill(keys, bit);
        return keys;
    }

    /// <summary>リプレイ選択画面で<paramref name="src"/>から<paramref name="dst"/>へ動かす最短のキーの並び。</summary>
    /// <remarks>
    /// 左右は25動き、50で一周するので左でも右でも同じセルに着く。2回押すと元に戻るので使うのは多くて1回。
    /// 上下だけの経路と右を1回使う経路の短い方を選ぶ（どのセルへも13回以内）。同じ長さなら上下だけにする。
    /// </remarks>
    public static uint[] CursorPath(int src, int dst)
    {
        if (src < 0 || src >= MenuMapLayout.CellCount)
            throw new ArgumentException("セル番号は0.." + (MenuMapLayout.CellCount - 1) + "です: " + src);
        if (dst < 0 || dst >= MenuMapLayout.CellCount)
            throw new ArgumentException("セル番号は0.." + (MenuMapLayout.CellCount - 1) + "です: " + dst);
        int diff = Mod(dst - src, MenuMapLayout.CellCount);
        uint[] verticalOnly = Vertical(diff);
        uint[] tail = Vertical(diff - MenuMapLayout.LateralStep);
        var withLateral = new uint[tail.Length + 1];
        withLateral[0] = MenuMapLayout.BitRight;
        Array.Copy(tail, 0, withLateral, 1, tail.Length);
        return verticalOnly.Length <= withLateral.Length ? verticalOnly : withLateral;
    }

    /// <summary>リプレイ選択画面で<paramref name="bit"/>のキーを押した後のカーソルの位置。検査の疑似ゲームもこの関数で動く。</summary>
    public static int ApplyKey(int cursor, uint bit)
    {
        if (bit == MenuMapLayout.BitUp) return Mod(cursor - 1, MenuMapLayout.CellCount);
        if (bit == MenuMapLayout.BitDown) return Mod(cursor + 1, MenuMapLayout.CellCount);
        if (bit == MenuMapLayout.BitLeft || bit == MenuMapLayout.BitRight)
            return Mod(cursor + MenuMapLayout.LateralStep, MenuMapLayout.CellCount);
        return cursor;
    }

    // 表示用

    /// <summary>画面の名前。名前がなければ「画面N」。</summary>
    public static string ScreenName(uint screenId)
    {
        foreach (var (id, name) in MenuMapLayout.ScreenNames)
            if (screenId == id) return name;
        return "画面" + screenId;
    }

    /// <summary>substateの名前。名前がなければ「?(N)」。</summary>
    public static string SubstateName(uint substate)
    {
        foreach (var (id, name) in MenuMapLayout.SubstateNames)
            if (substate == id) return name;
        return "?(" + substate + ")";
    }

    /// <summary>キーの名前。名前がなければ「0xNNNN」。</summary>
    public static string KeyName(uint bit)
    {
        foreach (var (value, name) in MenuMapLayout.BitNames)
            if (bit == value) return name;
        return Hex4(bit);
    }

    // 自己検査

    /// <summary>定数の表に間違いがないか調べる。</summary>
    /// <remarks>静的コンストラクターでは調べない。例外が<c>TypeInitializationException</c>に包まれて理由が見えにくくなるため。</remarks>
    /// <exception cref="MenuMapException">表が間違っている。</exception>
    public static void SelfCheck()
    {
        // 領域がオフセットの小さい順に並び、重なっていないこと。
        // slot_headerは50 × 0x1EC = 0x6018バイトある。オフセットか大きさを間違えると、後ろのchosen_cellと重なる
        int prevOff = -1;
        int prevEnd = 0;
        string? prevName = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (off, name, size) in MenuMapLayout.Regions)
        {
            if (off % 4 != 0)
                throw new MenuMapException(name + "のオフセット0x" + off.ToString("X") + "が4の倍数ではありません");
            if (!seen.Add(name))
                throw new MenuMapException("フィールド名が重複しています: " + name);
            if (off <= prevOff)
                throw new MenuMapException(name + "のオフセットが昇順ではありません（0x" + off.ToString("X5") + "）");
            if (off < prevEnd)
                throw new MenuMapException(name + " (0x" + off.ToString("X5") + ") が" + prevName
                                           + "の領域 (…0x" + prevEnd.ToString("X5") + ") と重なっています");
            prevOff = off;
            prevEnd = off + size;
            prevName = name;
        }

        if (MenuMapLayout.OffSlotPtrs + 4 * MenuMapLayout.CellCount > MenuMapLayout.OffSlotHeader)
            throw new MenuMapException("slot_ptrs[50]がslot_headerに食い込んでいます");
        if (MenuMapLayout.OffSlotHeader + MenuMapLayout.SlotHeaderStride * MenuMapLayout.CellCount
            > MenuMapLayout.OffChosenCell)
        {
            throw new MenuMapException("slot_header[50]がchosen_cellに食い込んでいます");
        }

        // セルとスロットの番号を往復すると元に戻ること
        for (int slot = 1; slot <= MenuMapLayout.NumberedCells; slot++)
            if (SlotOfCell(CellOfSlot(slot)) != slot)
                throw new MenuMapException("cell_of_slot/slot_of_cellの往復が一致しません: " + slot);
        for (int cell = 0; cell < MenuMapLayout.CellCount; cell++)
        {
            int? slot = SlotOfCell(cell);
            if (slot is null)
            {
                if (cell < MenuMapLayout.NumberedCells)
                    throw new MenuMapException("番号枠のセル" + cell + "がNoneになりました");
            }
            else if (CellOfSlot(slot.Value) != cell)
            {
                throw new MenuMapException("slot_of_cell/cell_of_slotの往復が一致しません: " + cell);
            }
        }

        // 入力ビットが重複していないこと。調べるのはBitNamesにある7つで、BitQuitは入っていない
        var bits = new HashSet<uint>();
        foreach (var (bit, _) in MenuMapLayout.BitNames)
            if (!bits.Add(bit)) throw new MenuMapException("入力ビットが重複しています");

        // global_stateのビットがどれも1ビットだけで、重複していないこと。
        // タイトルデモのビットを間違えるとデモを利用者のプレイとして記録してしまう
        var seenBits = new HashSet<uint>();
        foreach (var (bit, label) in MenuMapLayout.GlobalStateBitNames)
        {
            if (bit == 0 || (bit & (bit - 1)) != 0)
                throw new MenuMapException(label + "のビット0x" + bit.ToString("X") + "が単一ビットではありません");
            if (!seenBits.Add(bit))
                throw new MenuMapException("グローバル状態語のビットが重複しています: " + label);
        }
        if (MenuMapLayout.GsTitleDemo == MenuMapLayout.GsReplayPlaying)
            throw new MenuMapException("デモ判定と再生中フラグが同じビットになっています");

        // CursorPathのキーで動かすと目的のセルに着くこと
        foreach (int src in new[] { 0, 1, 24, 25, 49 })
        {
            foreach (int dst in new[] { 0, 7, 24, 25, 37, 49 })
            {
                int pos = src;
                foreach (uint bit in CursorPath(src, dst)) pos = ApplyKey(pos, bit);
                if (pos != dst)
                    throw new MenuMapException("cursor_path(" + src + ", " + dst + ") が" + pos + "に着きます");
            }
        }
    }
}
