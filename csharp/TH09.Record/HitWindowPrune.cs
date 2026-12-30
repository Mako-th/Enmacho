using System.Globalization;
using TH09.Layer0;

using Cols = TH09.Generated.DbColumns;

namespace TH09.Record;

/// <summary>被弾窓だけを消す計画。<see cref="HitWindowPrune.Describe"/>が作る。</summary>
/// <param name="ReplayIds">指定された中で登録されているリプレイ。</param>
/// <param name="Missing">指定された中で登録されていないリプレイ。</param>
/// <param name="SessionIds">被弾窓を消すマッチ。消すときに選び直さないので確認の間にDBが変わっても確認したマッチだけが対象になる。</param>
/// <param name="Windows">対象のマッチの被弾窓の数。</param>
public sealed record HitWindowPruneDescription(
    IReadOnlyList<long> ReplayIds, IReadOnlyList<long> Missing,
    IReadOnlyList<long> SessionIds, long Windows);

public sealed record HitWindowPruneResult(long Windows, long DependentRows);

/// <summary><see cref="HitWindowPrune.Compact"/>の結果の種類。値は<c>Layer0Delete.CompactOutcome</c>と同じ。<c>TH09.Shell</c>は<c>TH09.Layer0</c>を参照しないので別に定義する。</summary>
public enum Layer0CompactOutcome
{
    Compacted,

    NoFile,

    /// <summary>ドライブの空きが足りないので縮めなかった。</summary>
    NotEnoughSpace,

    FreeSpaceUnknown,
}

/// <summary>Layer 0のファイルを縮めた結果。大きさは本体と<c>-wal</c>の合計（バイト）。</summary>
/// <param name="WalBytesLeft">縮めた後に残った<c>-wal</c>の大きさ。</param>
/// <param name="FreeBytes">判定に使ったドライブの空き。</param>
/// <param name="NeededBytes">縮めるのに要るとみなした空き。</param>
public sealed record Layer0CompactResult(Layer0CompactOutcome Outcome, long BeforeBytes, long AfterBytes,
                                         long WalBytesLeft, long FreeBytes, long NeededBytes, TimeSpan Elapsed);

/// <summary>選んだリプレイのマッチから被弾窓だけを消す。本体DBには書かない。</summary>
/// <remarks>
/// 対象は<c>session_replays</c>で選んだリプレイに紐付いている全部のマッチ。更新時刻からの推測で紐付いた実際のプレイや、ほかのリプレイにも紐付いているマッチも含む。
/// <see cref="Describe"/>の結果を利用者が確認してから<see cref="Run"/>を呼ぶ。
/// 走査が動いている間は呼ばない。動いているかは呼び出し側が調べる（<see cref="BackupLayout.ScanIsActiveElsewhere"/>など）。
/// </remarks>
public static class HitWindowPrune
{
    /// <summary>消す計画を作る。何も消さない。</summary>
    /// <param name="layer0Db">Layer 0。ファイルがなければ被弾窓は0本とする。</param>
    /// <exception cref="FileNotFoundException">本体DBがないか開けない。</exception>
    public static HitWindowPruneDescription Describe(string mainDb, string layer0Db, IReadOnlyList<long> replayIds)
    {
        ArgumentNullException.ThrowIfNull(replayIds);
        ArgumentException.ThrowIfNullOrEmpty(layer0Db);
        using var db = RecordDb.OpenReadOnly(mainDb)
            ?? throw new FileNotFoundException("本体DBを読み取り専用で開けません: " + mainDb, mainDb);
        var c = db.Connection;
        var found = new List<long>();
        var missing = new List<long>();
        var sessions = new SortedSet<long>();
        foreach (var rid in replayIds.Distinct())
        {
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = $"SELECT COUNT(*) FROM {Cols.Replays.Table} WHERE {Cols.Replays.ReplayId}=$0";
                cmd.Parameters.AddWithValue("$0", rid);
                if (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) == 0)
                {
                    missing.Add(rid);
                    continue;
                }
            }
            found.Add(rid);
            using var links = c.CreateCommand();
            links.CommandText = $"SELECT {Cols.SessionReplays.SessionId} FROM {Cols.SessionReplays.Table}"
                              + $" WHERE {Cols.SessionReplays.ReplayId}=$0";
            links.Parameters.AddWithValue("$0", rid);
            using var r = links.ExecuteReader();
            while (r.Read()) sessions.Add(r.GetInt64(0));
        }
        var ids = sessions.ToList();
        return new HitWindowPruneDescription(found, missing, ids, Layer0Delete.CountHitWindows(layer0Db, ids));
    }

    /// <summary>計画にあるマッチの被弾窓を消す。</summary>
    /// <exception cref="InvalidOperationException">Layer 0の形が違う。1行も消していない。</exception>
    public static HitWindowPruneResult Run(string layer0Db, HitWindowPruneDescription d)
    {
        ArgumentException.ThrowIfNullOrEmpty(layer0Db);
        ArgumentNullException.ThrowIfNull(d);
        var r = Layer0Delete.DeleteHitWindows(layer0Db, d.SessionIds);
        return new HitWindowPruneResult(r.Windows, r.DependentRows);
    }

    /// <summary>被弾窓を消した後にLayer 0のファイルを縮める。</summary>
    /// <remarks>数分かかることがあるのでUIスレッドで呼ばない。縮めている間はほかの接続が書けないので呼び出し側が走査・監視・ほかの削除を断る。</remarks>
    /// <param name="freeBytesOf">ドライブの空きを返す。診断だけが渡す。</param>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">開けないかロックを取れない。先に消した被弾窓は元に戻らない。</exception>
    public static Layer0CompactResult Compact(string layer0Db, Func<string, long?>? freeBytesOf = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(layer0Db);
        var r = Layer0Delete.Compact(layer0Db, freeBytesOf);
        // 数値のまま変換しない。片方に値が増えたときに別の意味の値になるため
        var outcome = r.Outcome switch
        {
            Layer0Delete.CompactOutcome.Compacted => Layer0CompactOutcome.Compacted,
            Layer0Delete.CompactOutcome.NoFile => Layer0CompactOutcome.NoFile,
            Layer0Delete.CompactOutcome.NotEnoughSpace => Layer0CompactOutcome.NotEnoughSpace,
            Layer0Delete.CompactOutcome.FreeSpaceUnknown => Layer0CompactOutcome.FreeSpaceUnknown,
            _ => throw new InvalidOperationException("Layer0Delete.CompactOutcomeにコピーしていない値: " + r.Outcome),
        };
        return new Layer0CompactResult(outcome, r.BeforeBytes, r.AfterBytes, r.WalBytesLeft, r.FreeBytes,
                                       r.NeededBytes, r.Elapsed);
    }

    /// <summary>確認に出す1行。</summary>
    public static string Line(HitWindowPruneDescription d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var s = "リプレイ" + N(d.ReplayIds.Count) + "本・マッチ" + N(d.SessionIds.Count)
                + "本・被弾窓" + N(d.Windows) + "本";
        if (d.Missing.Count > 0) s += "（登録されていないリプレイ" + N(d.Missing.Count) + "件は除く）";
        return s;
    }

    private static string N(long v) => v.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>本物の記録の場所を指しているか。検査と診断のコマンドが断るのに使う。</summary>
    public static bool PointsAtRealData(string mainDb, string? layer0Db)
        => HistoryMaintenance.PointsAtRealData(mainDb, layer0Db);
}
