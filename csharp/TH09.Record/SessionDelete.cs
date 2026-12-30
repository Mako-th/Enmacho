using Microsoft.Data.Sqlite;
using TH09.Layer0;
using TH09.Record.Generated;

using SessionCols = TH09.Generated.DbColumns.Sessions;
using RoundCols = TH09.Generated.DbColumns.Rounds;
using TombCols = TH09.Generated.DbColumns.DeletedSessions;

namespace TH09.Record;

/// <summary>マッチを消した結果。</summary>
/// <param name="Deleted">消すように渡された<c>session_id</c>。その行が実際にあったかは調べていない。</param>
/// <param name="Layer0Rows">Layer 0の3つの表から消えた行数の合計。Layer 0を使わない構成なら0。</param>
/// <param name="Floor">消す前のLayer 0にあった最大の<c>session_id</c>。Layer 0がないか読めなければ0。</param>
/// <param name="Seeded">採番の下限を引き上げたかどうか。既に足りているか、書けなかったときは<c>false</c>。</param>
/// <param name="Tombstoned">削除記録（tombstone）を書けた<c>session_id</c>。</param>
/// <param name="WithoutTombstone">削除記録を書けないまま消した<c>session_id</c>。後から戻せない。削除記録の表がないときは調べず空にする。</param>
/// <param name="Running">記録中（<c>status='running'</c>）のまま消した<c>session_id</c>。</param>
public sealed record SessionDeleteResult(
    IReadOnlyList<long> Deleted, long Layer0Rows, long Floor, bool Seeded,
    IReadOnlyList<long> Tombstoned, IReadOnlyList<long> WithoutTombstone,
    IReadOnlyList<long> Running);

/// <summary>監視が記録中のマッチを消そうとしたときの例外。1件も消していない。</summary>
public sealed class RecordingSessionException(IReadOnlyList<long> ids) : InvalidOperationException(
    "監視が記録中のマッチ" + ScanLink.PyList(ids) + "は削除できません。監視を止めてから消してください。");

/// <summary>マッチを本体DBとLayer 0の両方から消す。</summary>
/// <remarks>
/// 次の順番を変えない。
/// 1. Layer 0にある最大の<c>session_id</c>を読む
/// 2. Layer 0から消す
/// 3. 1で読んだ番号まで<c>session_id</c>の採番の下限を引き上げる
/// 4. 削除記録（tombstone）を書く
/// 5. 本体DBから消す
/// 本体DBを先に消すと、途中で失敗したときに番号だけが空いてLayer 0に生tickが残る。その番号が次のマッチに使われると2つのプレイの生tickが混ざる。
/// 2で失敗したら例外にし、本体DBには何も書かない。そのため3と4は2の後に行う。
/// どのマッチを消すかは呼び出し側が決める。
/// </remarks>
public static class SessionDelete
{
    /// <summary>マッチを消す。</summary>
    /// <param name="c">書き込める本体DBの接続。</param>
    /// <param name="sessionIds">消すマッチ。空なら何もしない。</param>
    /// <param name="layer0Path">Layer 0のDB。Layer 0を使わない構成なら<c>null</c>。渡し忘れるとLayer 0に生tickが残るので既定値を付けていない。</param>
    /// <param name="writeTombstone">削除記録を書くか。<c>false</c>にするのは、停止で途中になったマッチなど戻す必要がないときだけ（<see cref="InterruptedMatch"/>）。<c>false</c>なら「元に戻せない」という警告も出さない。</param>
    /// <param name="isRecording">監視か走査が記録中かどうかを返す関数。消すマッチに記録中のものがあるときだけ呼び、記録中なら何も消さずに断る。記録中のマッチを消すと次の書き込みが外部キーで失敗して監視が止まるため。自分が書き手の処理（走査など）は渡さない。</param>
    /// <param name="alsoInTransaction">本体DBからマッチを消した後に同じトランザクションの中で呼ぶ関数。マッチと一緒に消すほかの行があるときに渡す。
    /// 消すマッチが空でも呼ぶ。関数の中のコマンドには渡されたトランザクションを設定する。呼ばれている間は外部キーを調べない。</param>
    /// <exception cref="RecordingSessionException">記録中のマッチが含まれていた。何も書いていない。</exception>
    /// <exception cref="InvalidOperationException">Layer 0の形が違う。本体DBのマッチは消していない。</exception>
    /// <exception cref="SqliteException">Layer 0か本体DBを読み書きできない。本体DBのマッチは消していない。</exception>
    public static SessionDeleteResult Run(SqliteConnection c, IReadOnlyList<long> sessionIds,
                                          string? layer0Path, Action<string>? log = null,
                                          bool writeTombstone = true, Func<bool>? isRecording = null,
                                          Action<SqliteTransaction>? alsoInTransaction = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(sessionIds);
        var say = log ?? (_ => { });
        var ids = sessionIds.ToList();
        if (ids.Count == 0)
        {
            if (alsoInTransaction is not null) DeleteFromMain(c, ids, alsoInTransaction);
            return new SessionDeleteResult([], 0, 0, false, [], [], []);
        }

        var running = RunningIn(c, ids);
        if (running.Count > 0)
        {
            if (isRecording?.Invoke() == true) throw new RecordingSessionException(running);
            // この後で失敗することもあるので「削除しました」とは書かない
            say("[layer0] 注意: 記録中のマッチ" + ScanLink.PyList(running) + "を削除します。"
                + "監視と走査が動いていないことを確認してください。");
        }

        var floor = Repository.Layer0SessionFloor(layer0Path, say);

        long removed = 0;
        if (layer0Path is not null)
        {
            removed = Layer0Delete.DeleteSessions(layer0Path, ids);
            if (removed > 0)
                say($"[layer0] {ids.Count}マッチぶんのセグメント{removed}件を削除しました");
        }

        var seeded = Repository.SeedSessionHighWater(c, floor);

        // 削除記録を書けなくても削除は続ける
        List<long> kept = writeTombstone ? WriteTombstones(c, ids, say) : [];
        var withoutTombstone = writeTombstone && Repository.TableExists(c, TombCols.Table)
            ? ids.Where(x => !kept.Contains(x)).ToList() : [];
        if (withoutTombstone.Count > 0)
            say("[DB] 注意: session=" + ScanLink.PyList(withoutTombstone)
                + "は削除の記録なしで削除するので元に戻せません。"
                + "戻すには本体DBのバックアップが必要です。");

        DeleteFromMain(c, ids, alsoInTransaction);
        return new SessionDeleteResult(ids, removed, floor, seeded, kept, withoutTombstone, running);
    }

    /// <summary>記録中のマッチを返す。</summary>
    /// <exception cref="SqliteException">DBを読めない。記録中かどうか分からないまま消さないように例外のまま返す。</exception>
    private static List<long> RunningIn(SqliteConnection c, IReadOnlyList<long> ids)
    {
        var found = new List<long>();
        using var cmd = c.CreateCommand();
        var slots = string.Join(",", ids.Select((_, i) => "$" + i));
        cmd.CommandText = $"SELECT {SessionCols.SessionId} FROM {SessionCols.Table}"
                        + $" WHERE {SessionCols.Status}='running'"
                        + $" AND {SessionCols.SessionId} IN ({slots})";
        for (var i = 0; i < ids.Count; i++) cmd.Parameters.AddWithValue("$" + i, ids[i]);
        using var r = cmd.ExecuteReader();
        while (r.Read()) found.Add(r.GetInt64(0));
        return found;
    }

    /// <summary>削除記録を書き、書けた<c>session_id</c>を返す。</summary>
    /// <remarks>書けなくても警告を出して続ける。削除記録は後から戻せるようにするためのもので、削除そのものには要らないため。</remarks>
    private static List<long> WriteTombstones(SqliteConnection c, IReadOnlyList<long> ids,
                                              Action<string> say)
    {
        if (!Repository.TableExists(c, TombCols.Table))
        {
            say("[DB] 警告: 削除の記録の表がありません。削除は続けますが、この削除は元に戻せません。"
                + "戻すには本体DBのバックアップが必要です。");
            return [];
        }
        var done = new List<long>();
        // ScanLedger.NowIso()は使わない。秒までの文字列なのでミリ秒まで書くこの列の値と桁数が変わる
        var at = LiveTickSource.NowIso();
        foreach (var sid in ids)
        {
            try
            {
                if (Repository.WriteTombstone(c, sid, at)) done.Add(sid);
            }
            catch (Exception exc) when (exc is SqliteException or InvalidDataException)
            {
                say($"[DB] 警告: session={sid}の削除の記録を書けませんでした（{exc.Message}）。"
                    + "削除は続けますが、このマッチは元に戻せません。戻すには本体DBのバックアップが必要です。");
            }
        }
        return done;
    }

    /// <summary>本体DBからマッチと関連する行を消す。途中で失敗したら全部元に戻す。</summary>
    /// <remarks>
    /// <c>rounds</c>を参照する集計の表は<c>rounds</c>より先に消す。<c>rounds</c>の番号は再利用されるので、集計が残っていると別のラウンドの集計として表示される。
    /// <c>replay_scan_items</c>は走査の履歴なので行を残し、<c>session_id</c>だけを<c>NULL</c>にする。そのままにすると、番号が別のマッチに使われたときに無関係のマッチを指す。
    /// </remarks>
    private static void DeleteFromMain(SqliteConnection c, IReadOnlyList<long> ids,
                                       Action<SqliteTransaction>? also)
    {
        // 外部キーがオンでも消せる順番にしてあるが、表の定義に左右されないようにオフにする
        var enforced = ForeignKeys(c);
        RecordDb.Exec(c, "PRAGMA foreign_keys=OFF");
        try
        {
            DeleteRows(c, ids, also);
        }
        finally
        {
            // トランザクションの中では効かないので、DeleteRowsを抜けてから戻す
            if (enforced) RecordDb.Exec(c, "PRAGMA foreign_keys=ON");
        }
    }

    /// <summary>接続が外部キーを調べる設定になっているか。</summary>
    internal static bool ForeignKeys(SqliteConnection c)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys";
        return cmd.ExecuteScalar() is long and not 0;
    }

    private static void DeleteRows(SqliteConnection c, IReadOnlyList<long> ids,
                                   Action<SqliteTransaction>? also)
    {
        using var tx = c.BeginTransaction();
        foreach (var sid in ids)
        {
            foreach (var table in RecordLabels.RoundChildTables)
            {
                // 集計の表がないDBでも消せるようにする
                if (!Repository.TableExists(c, table)) continue;
                Run(c, tx, $"DELETE FROM \"{table}\" WHERE {RoundCols.RoundRecordId} IN"
                           + $" (SELECT {RoundCols.RoundRecordId} FROM {RoundCols.Table}"
                           + $" WHERE {RoundCols.SessionId}=$0)", sid);
            }
            foreach (var table in RecordLabels.SessionChildTables)
                Run(c, tx, $"DELETE FROM \"{table}\" WHERE {SessionCols.SessionId}=$0", sid);
            foreach (var (table, col) in RecordLabels.SessionRefNullable)
            {
                // この表がないことを理由にマッチの削除まで失敗させない
                if (!Repository.TableExists(c, table)) continue;
                Run(c, tx, $"UPDATE \"{table}\" SET \"{col}\"=NULL WHERE \"{col}\"=$0", sid);
            }
            Run(c, tx, $"DELETE FROM {SessionCols.Table} WHERE {SessionCols.SessionId}=$0", sid);
        }
        also?.Invoke(tx);
        tx.Commit();
    }

    private static void Run(SqliteConnection c, SqliteTransaction tx, string sql, long sid)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$0", sid);
        cmd.ExecuteNonQuery();
    }
}
