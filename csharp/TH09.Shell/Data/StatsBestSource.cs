using System.Globalization;
using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>要約カードに出す自己ベストの出典（どのマッチかリプレイか）を文字列にする。</summary>
/// <remarks>出典は<see cref="StatsCard.Source"/>に入れる。<see cref="StatsCard.Value"/>と<see cref="StatsCard.Note"/>には足さない。検査がこの2つを期待値（<c>stats_leaf_synth.json</c>）と1文字ずつ比べるため。</remarks>
internal static class StatsBestSource
{
    /// <summary>出典と未走査のリプレイの記録を並べるときの区切り。</summary>
    public const string Sep = " ／ ";

    /// <summary>出典1つの文字列。</summary>
    /// <param name="final">最終スコアの出典か。未走査のリプレイの最終スコアは実際のスコアの下限なので「最終面到達・以上」を付ける。</param>
    /// <param name="includeReplayId">走査の出典に「（Replay #N）」を付けるか。プレイタブと配信パネルは幅が足りないので付けない。</param>
    public static string Label(BestSource s, bool final = false, bool includeReplayId = true)
    {
        ArgumentNullException.ThrowIfNull(s);
        return s.Kind switch
        {
            BestSource.Live => L.T("実プレイ #{0}", N(s.SessionId)),
            BestSource.Scan => L.T("走査 #{0}", N(s.SessionId))
                              + (includeReplayId ? L.T("（Replay #{0}）", N(s.ReplayId)) : ""),
            _ => final ? L.T("リプレイ #{0}（最終面到達・以上）", N(s.ReplayId))
                       : L.T("リプレイ #{0}", N(s.ReplayId)),
        };
    }

    /// <summary>カードに出す出典の行。出すものがなければ空。</summary>
    /// <remarks>カードの値は記録したマッチの中での最大で、未走査のリプレイは入っていない。未走査のリプレイにもっと大きい値があることはこの行でだけ分かる。</remarks>
    /// <param name="live">カードの値の出典。なければnull。</param>
    /// <param name="replay">カードの値を上回る未走査のリプレイ。なければnull。</param>
    /// <param name="replayValue"><paramref name="replay"/>の値。</param>
    /// <param name="final">最終スコアかどうか。最終スコアならリプレイの値に「≥」と「最終面到達・以上」を付ける。</param>
    public static string Line(BestSource? live, BestSource? replay, long? replayValue, bool final)
    {
        var parts = new List<string>(2);
        if (live is not null) parts.Add(Label(live));
        if (replay is not null && replayValue is long v)
            parts.Add(L.T("未走査{0}に{1}{2}", Label(replay, final), final ? "≥ " : "", StatsFormat.Number(v)));
        // 言語によって語順が違うので「出典」や「未走査」も訳す文の中に入れてある
        return parts.Count == 0 ? "" : L.T("出典 {0}", string.Join(L.T(Sep), parts));
    }

    // カードと同じ条件で絞り込んだ未走査のリプレイから最大を選ぶ

    /// <summary>未走査のリプレイの最終スコアの最大。同じ値が2つ以上あれば先の行を選ぶ。</summary>
    /// <remarks>最終スコアはプレイごとの値で、面と相手キャラでは絞り込めない。呼び出し元は<paramref name="path"/>を<see cref="StatsView"/>と同じく2段目までに切って渡す。面の段で絞り込むと例外になる。</remarks>
    public static (BestSource? Source, long? Value) BestReplayFinal(
        IReadOnlyList<ReplayFinalScore> rows, StatsLevel[] levels, IReadOnlyList<string> path,
        bool foreign, StatsCharFilter chars)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(chars);
        var kept = StatsLeafQuery.ApplyPath(
            rows.Where(r => (foreign || r.IsOwn) && chars.KeepsSelf(Int(r.Character))).ToList(),
            levels, path, AxisKey);
        ReplayFinalScore? best = null;
        foreach (var r in kept)
            if (best is null || r.Score > best.Score) best = r;
        return best is null ? (null, null) : (BestSource.OfReplay(best.ReplayId), best.Score);
    }

    /// <summary>未走査のリプレイの、面の終了スコアの最大。</summary>
    /// <remarks>カードの値は面を終えた時点の通しのスコアなので<see cref="ReplaySegmentScore.ScoreAtEnd"/>と比べる。その面で稼いだスコアの<see cref="ReplaySegmentScore.Delta"/>ではない。</remarks>
    public static (BestSource? Source, long? Value) BestReplayReach(
        IReadOnlyList<ReplaySegmentScore> rows, StatsLevel[] levels, IReadOnlyList<string> path,
        bool foreign, StatsCharFilter chars)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(chars);
        var kept = StatsLeafQuery.ApplyPath(
            rows.Where(r => (foreign || r.IsOwn)
                            && chars.Keeps(Int(r.Character), Int(r.Opponent))).ToList(),
            levels, path, AxisKey);
        ReplaySegmentScore? best = null;
        foreach (var r in kept)
            if (best is null || r.ScoreAtEnd > best.ScoreAtEnd) best = r;
        return best is null ? (null, null) : (BestSource.OfReplay(best.ReplayId), best.ScoreAtEnd);
    }

    /// <inheritdoc cref="StatsLeafQuery.AxisKey(StatsAxis, StatsPlayRow)"/>
    private static string AxisKey(StatsAxis axis, ReplayFinalScore r) => axis switch
    {
        StatsAxis.ModeDifficulty => Key(r.Mode) + "," + Key(r.Difficulty),
        StatsAxis.MyCharacter => Key(r.Character),
        _ => throw new InvalidOperationException("リプレイの最終スコアに" + axis + "の軸は無い"),
    };

    /// <inheritdoc cref="StatsLeafQuery.AxisKey(StatsAxis, StatsStageRow)"/>
    private static string AxisKey(StatsAxis axis, ReplaySegmentScore r) => axis switch
    {
        StatsAxis.ModeDifficulty => Key(r.Mode) + "," + Key(r.Difficulty),
        StatsAxis.MyCharacter => Key(r.Character),
        StatsAxis.Stage => Key(r.Stage),
        StatsAxis.FoeCharacter => Key(r.Opponent),
        _ => throw new InvalidOperationException("リプレイの区間スコアに" + axis + "の軸は無い"),
    };

    // 絞り込みではこの文字列を比べる。StatsLeafQuery.Keyと形が違うと、エラーにならずに0件になる
    private static string Key(long? v) => v is long i ? i.ToString(CultureInfo.InvariantCulture) : "null";

    private static int? Int(long? v) => v is long i ? (int)i : null;

    private static string N(long? v) => v is long i ? i.ToString(CultureInfo.InvariantCulture) : "?";
}
