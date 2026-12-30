using System.Globalization;
using Microsoft.Data.Sqlite;

using RoundCols = TH09.Generated.DbColumns.Rounds;

namespace TH09.Record;

/// <summary>途中で止めて閉じたマッチ（<see cref="CaptureStatus.Interrupted"/>）を消す。</summary>
/// <remarks>
/// どれを消すかは呼び出し元で違う。
/// 走査（<c>ScanOne</c>）: 中断した1本を必ず消す。もう一度再生すれば取り直せるため
/// 監視: 最後まで終わったラウンドが1つもないものだけを消す。実際のプレイは取り直せないため
/// 元に戻すための削除記録（tombstone）は書かない。戻す価値のない半端な記録なので全行のコピーも残さない。
/// </remarks>
public static class InterruptedMatch
{
    /// <summary>マッチを本体DBとLayer 0から消す。</summary>
    /// <remarks>失敗しても例外を出さず、理由を<paramref name="notes"/>に足す。例外を出すと呼び出し元の残りの後始末が実行されないため。</remarks>
    /// <param name="notes">削除中の注意と失敗の理由を足すリスト。呼び出し元が警告の文に入れる。</param>
    /// <returns>消せたかどうか。</returns>
    public static bool TryDiscard(SqliteConnection conn, long sessionId, string? layer0Db,
                                  List<string> notes)
    {
        ArgumentNullException.ThrowIfNull(conn);
        ArgumentNullException.ThrowIfNull(notes);
        try
        {
            SessionDelete.Run(conn, [sessionId], layer0Db, notes.Add, writeTombstone: false);
            return true;
        }
        catch (Exception exc)
        {
            notes.Add(exc.GetType().Name + ": " + exc.Message);
            return false;
        }
    }

    /// <summary>最後まで終わったラウンド（<c>status</c>が<c>completed</c>）の数。</summary>
    /// <remarks>マッチを閉じた後に数えてもよい。閉じるときに開いていたラウンドは<c>completed</c>にならない（<see cref="StateMachine.Close"/>）。</remarks>
    public static long CompletedRounds(SqliteConnection conn, long sessionId)
    {
        ArgumentNullException.ThrowIfNull(conn);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {RoundCols.Table}"
                          + $" WHERE {RoundCols.SessionId}=$0 AND {RoundCols.Status}='completed'";
        cmd.Parameters.AddWithValue("$0", sessionId);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>監視を止めて閉じたマッチに最後まで終わったラウンドが1つもなければ本体DBとLayer 0から消す。</summary>
    /// <remarks>
    /// <see cref="CaptureLoop.Run"/>がマッチとLayer 0を閉じて戻った後に呼ぶ。
    /// 対象は<see cref="CaptureStatus.Interrupted"/>で終わったマッチだけ。<c>disconnected</c>・<c>completed</c>・<c>aborted</c>・<c>timeout</c>のマッチは終わったラウンドがなくても消さない。
    /// ラウンドを数えられないときと消せないときは警告をログに出してマッチを残す。例外は出さないので監視は終了コード0で終わる。
    /// 消したら<see cref="CaptureResult.SessionId"/>を<c>null</c>にする。
    /// </remarks>
    /// <param name="layer0Db">Layer 0のDB。<c>null</c> = Layer 0を使わない構成。渡し忘れるとLayer 0にtickが残るので既定値を付けない。</param>
    /// <returns>渡された<paramref name="result"/>。</returns>
    public static CaptureResult DiscardEmptyStopped(SessionWriter writer, CaptureResult result,
                                                    string? layer0Db, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(log);
        if (result.SessionId is not long sid
            || !string.Equals(result.Status, CaptureStatus.Interrupted, StringComparison.Ordinal))
            return result;
        var conn = writer.Connection;
        var id = sid.ToString(CultureInfo.InvariantCulture);
        long completed;
        try
        {
            completed = CompletedRounds(conn, sid);
        }
        catch (Exception exc)
        {
            log("警告: 停止したマッチ（session=" + id + "）の完了したラウンドを数えられなかったので残します（"
                + exc.GetType().Name + ": " + exc.Message + "）。");
            return result;
        }
        if (completed > 0) return result;
        var notes = new List<string>();
        if (TryDiscard(conn, sid, layer0Db, notes))
        {
            log("停止したマッチの記録を消しました（session=" + id
                + "。完了したラウンドが1つも無いため。本体DBのマッチとLayer 0のこのマッチの分）。");
            result.SessionId = null;
        }
        else
        {
            log("警告: 停止したマッチの記録（session=" + id + "。完了したラウンドが1つも無い）を消せませんでした（"
                + string.Join("; ", notes) + "）。マッチは残っていますが、毎フレームの記録（Layer 0）は消えていることがあります。");
        }
        return result;
    }
}
