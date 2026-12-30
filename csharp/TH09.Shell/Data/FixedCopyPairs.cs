using TH09.Analysis;

namespace TH09.Shell.Data;

/// <summary>修復したリプレイのコピーと元のリプレイの組を本体DBから読む。</summary>
/// <remarks>組の決め方は<see cref="TH09.Record.FixedCopies.SqlPairs"/>にある。走査の対象選び・統計・リプレイの一覧が同じ組を使う。</remarks>
internal static class FixedCopyPairs
{
    /// <summary>元のreplay_id → コピーのreplay_id。</summary>
    public static Dictionary<long, long> Read(AnalysisDb db)
    {
        ArgumentNullException.ThrowIfNull(db);
        var pairs = new Dictionary<long, long>();
        TrackerDb.ForEachRow(db, TH09.Record.FixedCopies.SqlPairs, r => pairs[r.GetInt64(0)] = r.GetInt64(1));
        return pairs;
    }
}
