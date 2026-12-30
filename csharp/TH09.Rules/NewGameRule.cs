using TH09.Record.Generated;

namespace TH09.Rules;

/// <summary>1tickの値から新しいプレイの始まりかを判定する。</summary>
/// <remarks>記録を始める側（<c>CaptureLoop</c>）は3tick続けて条件に合ったときに始まりとみなす。</remarks>
public static class NewGameRule
{
    /// <summary>始まりとみなす<c>round_frames</c>の上限（60fpsで3秒）。</summary>
    /// <remarks>始まりを見つけるのが数tick遅れても間に合う長さにしてある。広げると続いているラウンドを新しいプレイと間違える。</remarks>
    public const long MaxRoundFrames = 180;

    /// <summary>Story / Extraの<c>stage_index</c>の上限（9面 = 8）。</summary>
    public const long MaxStoryStageIndex = 8;

    /// <summary>Matchの<c>stage_index</c>。Matchには面がないので常にこの値。</summary>
    public const long MatchStageIndex = 9;

    /// <summary>この1tickが新しいプレイの始まりに見えるか。</summary>
    /// <remarks>Storyで次の面へ進んだときも条件に合う。別のプレイに変わったかはこの判定では分からない。</remarks>
    public static bool IsNewGame(Snapshot s) =>
        HasKey(RecordLabels.Modes, s.Mode)
        && HasKey(RecordLabels.Difficulties, s.Difficulty)
        && s.P1Character < RecordLabels.Characters.Length
        && s.P2Character < RecordLabels.Characters.Length
        && s.CompletedRounds == 0 && s.P1Wins == 0 && s.P2Wins == 0
        && s.RoundFrames <= MaxRoundFrames
        && ((s.Mode is 0 or 1 && s.StageIndex <= MaxStoryStageIndex && s.RoundsRequired == 1)
            || (s.Mode == 2 && s.StageIndex == MatchStageIndex && s.RoundsRequired == 2));

    /// <summary>Storyで負けてコンティニューしたtickか。結果画面（<c>result_state</c>が2）から同じ面の最初に戻る。</summary>
    /// <remarks>コンティニューでは<c>completed_rounds</c>が0に戻らない。続きのラウンドの番号は<c>completed_rounds + 1</c>になる。</remarks>
    public static bool IsStoryContinue(long mode, long prevResultState, long resultState,
                                       long prevRoundFrames, long roundFrames,
                                       long prevStageIndex, long stageIndex,
                                       long prevP1Wins, long prevP2Wins) =>
        mode == 0 && prevResultState == 2 && resultState == 0 && roundFrames < prevRoundFrames
        && stageIndex == prevStageIndex && prevP1Wins == 0 && prevP2Wins > 0;

    /// <summary>表に鍵があるか。</summary>
    private static bool HasKey(System.Collections.Frozen.FrozenDictionary<int, string> map, long key)
    {
        // intに収まらない値は丸めると別の鍵に一致することがある。その場合は「表にない」とみなす
        var k = unchecked((int)key);
        return k == key && map.ContainsKey(k);
    }
}
