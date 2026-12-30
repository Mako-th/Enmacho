namespace TH09.TickBus;

/// <summary>tickbus.hの定数のうち<c>TH09.Generated.TickWords</c>にないもの。手でコピーしている。</summary>
/// <remarks>tickbus.hと同じ値かは<c>csharp/tools/test_tickbus_constants.py</c>が検査する。行末のコメントはコピー元の名前。</remarks>
public static class TickBusBits
{
    /// <summary>レコードの<c>flags</c>のビット。1ならゲームのReplayManagerを読めている。</summary>
    /// <remarks>読めないときはDLLが<c>replay_flag</c>に0を書くので<c>replay_flag</c>だけでも判定できるが、リプレイかの判定では両方を調べる。</remarks>
    public const uint FlagReplaymgrValid = 0x8u;   // tickbus.h: TICKBUS_FLAG_REPLAYMGR_VALID
}
