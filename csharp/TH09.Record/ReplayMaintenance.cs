using System.Globalization;
using Microsoft.Data.Sqlite;
using TH09.Record.Generated;

using Cols = TH09.Generated.DbColumns;

namespace TH09.Record;

/// <summary>リプレイ1本を記録から外す前に利用者へ見せる内容。</summary>
/// <param name="Sha256">ファイルのSHA-256（小文字の16進）。「以後も登録しない」の設定はこの値で照合する。</param>
/// <param name="Paths">登録されている置き場所。<c>IsCurrent</c>は今もそこにファイルがあるかどうか。</param>
/// <param name="ScanSessions">走査で作ったマッチの数。記録から外すとこのマッチも消える。ただし一緒に外さない別のリプレイにも走査の紐付けがあるマッチは、数に入るが消えない。</param>
/// <param name="GuessedLinks">更新時刻から推測して紐付けたマッチの数。マッチは残り、紐付けだけが外れる。</param>
public sealed record ReplayDescribeRow(long ReplayId, string Sha256, IReadOnlyList<(string Path, bool IsCurrent)> Paths,
                                       int ScanSessions, int GuessedLinks);

/// <summary>記録から外す前の計画。</summary>
/// <param name="Missing"><c>replays</c>に行がなかった<c>replay_id</c>。</param>
public sealed record ReplayDescription(IReadOnlyList<ReplayDescribeRow> Rows, IReadOnlyList<long> Missing)
{
    /// <summary>消えるマッチの数。2本のリプレイに紐付くマッチは1つと数え、別のリプレイにも走査の紐付けがあって残るマッチは数えない。</summary>
    public int ScanSessions { get; init; } = Rows.Sum(r => r.ScanSessions);

    /// <summary>マッチが残って紐付けだけが外れる数。別のリプレイにも走査の紐付けがあって残るマッチも入る。</summary>
    public int GuessedLinks { get; init; } = Rows.Sum(r => r.GuessedLinks);

    public int PathRows => Rows.Sum(r => r.Paths.Count);
}

/// <summary>本体DBのパスを受け取ってリプレイを記録から外す。画面（<c>TH09.Shell</c>）はこのクラスを使う。</summary>
/// <remarks>
/// 画面での順番:
/// 1. <see cref="Describe"/>の件数を見せて利用者に確認する
/// 2. 「以後も登録しない」なら<see cref="ReplayDescribeRow.Sha256"/>を設定の<c>excluded_replays</c>に保存する。保存できなければ3へ進まない。消すと次の一括登録でまた登録されてしまうため
/// 3. <see cref="Delete"/>で消す
/// 利用者の記録を消すためのクラスなので本物のDBも断らない。検査用のコマンドは先に<see cref="PointsAtRealData"/>で調べて断る。
/// </remarks>
public static class ReplayMaintenance
{
    /// <summary>記録から外す前の計画を作る。読むだけ。</summary>
    /// <exception cref="FileNotFoundException">本体DBがないか開けない。</exception>
    public static ReplayDescription Describe(string mainDb, IReadOnlyList<long> replayIds)
    {
        ArgumentNullException.ThrowIfNull(replayIds);
        using var db = RecordDb.OpenReadOnly(mainDb)
            ?? throw new FileNotFoundException("本体DBを読み取り専用で開けません: " + mainDb, mainDb);
        var c = db.Connection;
        var rows = new List<ReplayDescribeRow>();
        var missing = new List<long>();
        foreach (var rid in replayIds.Distinct())
        {
            string? sha;
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = $"SELECT {Cols.Replays.Sha256} FROM {Cols.Replays.Table}"
                                + $" WHERE {Cols.Replays.ReplayId}=$0";
                cmd.Parameters.AddWithValue("$0", rid);
                sha = cmd.ExecuteScalar() as string;
            }
            if (sha is null) { missing.Add(rid); continue; }

            var paths = new List<(string, bool)>();
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = $"SELECT {Cols.ReplayPaths.FullPath},{Cols.ReplayPaths.IsCurrent}"
                                + $" FROM {Cols.ReplayPaths.Table} WHERE {Cols.ReplayPaths.ReplayId}=$0"
                                + $" ORDER BY {Cols.ReplayPaths.ReplayPathId}";
                cmd.Parameters.AddWithValue("$0", rid);
                using var r = cmd.ExecuteReader();
                while (r.Read()) paths.Add((r.GetString(0), r.GetInt64(1) != 0));
            }

            int scan = 0, guessed = 0;
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = $"SELECT {Cols.SessionReplays.LinkMethod} FROM {Cols.SessionReplays.Table}"
                                + $" WHERE {Cols.SessionReplays.ReplayId}=$0";
                cmd.Parameters.AddWithValue("$0", rid);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    // 走査の紐付けかどうかの判定はReplayDeleteと同じ。NULLやほかの値は推測の紐付けとして数える
                    var method = r.IsDBNull(0) ? null : r.GetString(0);
                    if (string.Equals(method, RecordLabels.ScanLinkMethod, StringComparison.Ordinal)) scan++;
                    else guessed++;
                }
            }
            rows.Add(new ReplayDescribeRow(rid, sha, paths, scan, guessed));
        }
        var (deleted, shared) = ReplayDelete.ScanOnlySessions(c, rows.Select(r => r.ReplayId).ToList());
        return new ReplayDescription(rows, missing)
        {
            ScanSessions = deleted.Count,
            GuessedLinks = rows.Sum(r => r.GuessedLinks) + shared.Count,
        };
    }

    /// <summary>リプレイを記録から外す（<see cref="ReplayDelete.Run"/>）。</summary>
    /// <param name="layer0Db">Layer 0のDB。<c>null</c>ならLayer 0を持たない構成とみなす。</param>
    /// <exception cref="FileNotFoundException">本体DBがない。</exception>
    public static ReplayDeleteResult Delete(string mainDb, string? layer0Db, IReadOnlyList<long> replayIds,
                                            Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(replayIds);
        // OpenReadWriteはファイルがないと空のDBを作るので先に調べる
        if (!File.Exists(mainDb)) throw new FileNotFoundException("本体DBがありません: " + mainDb, mainDb);
        using var db = RecordDb.OpenReadWrite(mainDb);
        // 新しい形式のDBなら断る。古い形式なら更新してから消す
        SchemaVersion.PrepareWithoutLock(db);
        return ReplayDelete.Run(db.Connection, replayIds, layer0Db, log);
    }

    /// <summary>何を消すかを1行にする。</summary>
    public static string Line(ReplayDescription d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return "記録から削除します: リプレイ" + N(d.Rows.Count) + "本 / " + Breakdown(d);
    }

    /// <summary>画面の削除の確認に出す1行。リプレイの本数は確認の1行目に出るので含めない。</summary>
    public static string SessionsLine(ReplayDescription d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return "記録から削除します: " + Breakdown(d);
    }

    private static string Breakdown(ReplayDescription d)
    {
        var line = "走査のマッチ" + N(d.ScanSessions) + "本（削除）/ 紐付けのみ解除するマッチ"
                 + N(d.GuessedLinks) + "本 / 置き場" + N(d.PathRows) + "行";
        if (d.Missing.Count > 0) line += " ／ 対象なし" + N(d.Missing.Count) + "件";
        return line;
    }

    private static string N(int v) => v.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>本物の本体DBかLayer 0の場所を指しているか。検査用のコマンドが断るために使う。</summary>
    public static bool PointsAtRealData(string mainDb, string? layer0Db)
        => HistoryMaintenance.PointsAtRealData(mainDb, layer0Db);
}
