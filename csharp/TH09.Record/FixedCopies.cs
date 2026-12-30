using System.Globalization;
using Microsoft.Data.Sqlite;

using Marks = TH09.Generated.DbColumns.ReplayMarks;

namespace TH09.Record;

/// <summary>HiganRToolの修復ツールが作ったリプレイのコピーを、元のリプレイと結び付ける。</summary>
/// <remarks>
/// コピーは元と同じ試合だが別のファイルで、sha256も違う。リプレイに付いた印（<c>replay_marks</c>）は<c>charge</c>が足されるほかは元と同じ。
/// 走査の対象・統計・リプレイの一覧ではコピーが登録されていれば元の代わりにコピーを使う。元の行とファイルは消さない。
/// </remarks>
public static class FixedCopies
{
    /// <summary>元とコピーの<c>replay_id</c>の組を取るSQL。列は元、コピーの順。コピーが複数あれば番号が最も小さいものにする。</summary>
    /// <remarks>
    /// 両方にネット対戦の印（<c>net</c>）があり、開始時刻・自分の名前・相手が同じで、コピーにだけ<c>charge</c>があるものを組にする。
    /// 開始時刻がない印（古いHiganRTool）は組にしない。両方に<c>charge</c>があるものも、どちらが元か分からないので組にしない。
    /// <c>TH09.Shell</c>も同じSQLを使う。
    /// </remarks>
    public const string SqlPairs =
        "SELECT o." + Marks.ReplayId + ", MIN(c." + Marks.ReplayId + ")"
        + " FROM " + Marks.Table + " o JOIN " + Marks.Table + " c"
        + " ON c." + Marks.StartUtc + " = o." + Marks.StartUtc
        + " AND c." + Marks.SelfName + " = o." + Marks.SelfName
        + " AND c." + Marks.Peer + " = o." + Marks.Peer
        + " WHERE o." + Marks.Status + " = '" + ReplayMarkFacts.StatusNet + "'"
        + " AND c." + Marks.Status + " = '" + ReplayMarkFacts.StatusNet + "'"
        + " AND o." + Marks.StartUtc + " IS NOT NULL"
        + " AND o." + Marks.ChargeP1 + " IS NULL AND o." + Marks.ChargeP2 + " IS NULL"
        + " AND (c." + Marks.ChargeP1 + " IS NOT NULL OR c." + Marks.ChargeP2 + " IS NOT NULL)"
        + " GROUP BY o." + Marks.ReplayId;

    /// <summary>元の<c>replay_id</c>からコピーの<c>replay_id</c>を調べる表。</summary>
    public static IReadOnlyDictionary<long, long> Read(SqliteConnection c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var map = new Dictionary<long, long>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = SqlPairs;
        using var r = cmd.ExecuteReader();
        while (r.Read()) map[r.GetInt64(0)] = Convert.ToInt64(r.GetValue(1), CultureInfo.InvariantCulture);
        return map;
    }

    /// <summary>HiganRTool v1.0.0以前で保存され、修復されていないリプレイの<c>replay_id</c>を取るSQL。</summary>
    /// <remarks>
    /// v1.1.0以降で保存したリプレイと修復のコピーには<c>charge</c>（2人のチャージの設定）が入る。ネット対戦の印があって<c>charge</c>がなければ未修復とみなす。
    /// 再生が実際にずれるのは2人の設定が違ったマッチだけだが、印からは分からないので全部を未修復とする。
    /// </remarks>
    public const string SqlUnrepaired =
        "SELECT " + Marks.ReplayId + " FROM " + Marks.Table
        + " WHERE " + Marks.Status + " = '" + ReplayMarkFacts.StatusNet + "'"
        + " AND " + Marks.ChargeP1 + " IS NULL AND " + Marks.ChargeP2 + " IS NULL";

    public static IReadOnlySet<long> ReadUnrepaired(SqliteConnection c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var ids = new HashSet<long>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = SqlUnrepaired;
        using var r = cmd.ExecuteReader();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }
}
