using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TH09.Layer0;
using TH09.Record.Generated;

namespace TH09.Record;

/// <summary>消したマッチを削除記録（tombstone）とLayer 0の生tickから戻す開発者向けのコマンド。GUIからは使えない。</summary>
/// <remarks>
/// マッチごとに次の順で戻す。
/// 1. Layer 0に生tickがあれば<see cref="TickReplay.ReplayInto"/>でstages / rounds / eventsを作り直す。なければ作れないことを出力して2へ進む
/// 2. 削除記録の行を戻す（<see cref="SessionRestore.Restore"/>）
/// 作り直した行の時刻は元の記録と違う。レコードに実際の時刻が入っていないので<see cref="TickReplay.EpochWall"/>の1970-01-01からの経過時間になる。イベントの種類・回数・スコアは元と同じ。
/// 1つのマッチで例外が出たら<c>raised</c>の行を出して次のマッチへ進む。
/// 本物の本体DBかLayer 0があるフォルダを渡すと開かずに断る（<see cref="HistoryMaintenance.PointsAtRealData"/>）。
/// </remarks>
public static class SessionRestoreDump
{
    public const string Flag = "--session-restore";

    /// <summary>Layer 0がないことを表す引数の値（<c>-</c>）。</summary>
    public const string NoLayer0 = SessionDeleteDump.NoLayer0;

    /// <summary>削除記録がないマッチを戻すときの<c>logger_version</c>。元の記録ではなくこのコマンドが作った行だと分かるようにする。</summary>
    private const string SyntheticLoggerVersion = "th09_record restore";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <param name="dbPath">本体DBのコピーか検査用の本体DB。</param>
    /// <param name="layer0Path">Layer 0のパス。<see cref="NoLayer0"/>ならLayer 0なしで戻す。</param>
    /// <param name="sessionIds">戻す<c>session_id</c>。重複を除いて小さい順に処理する。</param>
    /// <param name="dryRun">本体DBを読み取り専用で開いて何を戻すかだけを出力するかどうか。</param>
    /// <param name="allowNoTombstone">削除記録がないマッチも生tickだけから戻すか。</param>
    /// <returns>
    /// 0 = 最後まで処理した（戻せなかったマッチがあっても0。数は<c>end</c>の行に出る）
    /// 1 = 本体DBがないか開けない
    /// 3 = 本物の場所を指していた
    /// 4 = 本体DBの形式が新しすぎる（<paramref name="dryRun"/>では調べない）
    /// </returns>
    public static int Run(TextWriter w, string dbPath, string layer0Path,
                          IReadOnlyList<long> sessionIds, bool dryRun, bool allowNoTombstone)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(dbPath);
        ArgumentNullException.ThrowIfNull(layer0Path);
        ArgumentNullException.ThrowIfNull(sessionIds);
        var layer0 = layer0Path == NoLayer0 ? null : layer0Path;

        // 書き込み用に開くだけでもファイルが変わるので何も開かないうちに断る
        if (HistoryMaintenance.PointsAtRealData(dbPath, layer0))
        {
            Console.Error.WriteLine("本物の記録のフォルダは受け付けません（合成の対を渡してください）: "
                                    + dbPath + " / " + (layer0 ?? NoLayer0));
            return 3;
        }
        if (!File.Exists(dbPath))
        {
            // OpenReadWriteはファイルがなければ作ってしまう
            Console.Error.WriteLine("本体DBがありません: " + dbPath);
            return 1;
        }

        Row(w, "fact", "db", Path.GetFullPath(dbPath));
        Row(w, "fact", "real_main_db", Paths.Default.MainDb);
        Row(w, "fact", "real_layer0_db", Paths.Default.Layer0Db);

        SqliteConnection? layer0Conn = null;
        var layer0Ids = new HashSet<long>();
        RecordDb? rw = null;
        RecordDb? ro = null;
        try
        {
            if (layer0 is not null && File.Exists(layer0))
            {
                layer0Conn = TickReplay.OpenLayer0(layer0);
                layer0Ids = [.. TickReplay.Sessions(layer0Conn)];
            }

            SqliteConnection conn;
            if (dryRun)
            {
                ro = RecordDb.OpenReadOnly(dbPath);
                if (ro is null)
                {
                    Console.Error.WriteLine("本体DBを読み取り専用で開けません: " + dbPath);
                    return 1;
                }
                conn = ro.Connection;
            }
            else
            {
                rw = RecordDb.OpenReadWrite(dbPath);
                // 形式が今のコードより新しければ断る。古ければ今の形式に直してから戻す
                try
                {
                    SchemaVersion.PrepareWithoutLock(rw);
                }
                catch (RecordSchemaException exc)
                {
                    Console.Error.WriteLine(exc.Message);
                    return 4;
                }
                conn = rw.Connection;
                // tickの再計算はsessionsの行を戻す前にsession_metadataなどへ書くので、外部キーを調べると失敗する
                RecordDb.Exec(conn, "PRAGMA foreign_keys=OFF");
            }

            if (!allowNoTombstone && Repository.TombstoneIds(conn).Count == 0 && !Repository.TableExists(conn, "deleted_sessions"))
                Row(w, "log", "0", "注意: deleted_sessions（削除の記録）がありません。"
                                  + "アプリを一度起動すると移行で作られます。");

            var ok = 0;
            var failed = 0;
            foreach (var sid in sessionIds.Distinct().Order())
            {
                if (SessionExists(conn, sid))
                {
                    Row(w, "plan", Num(sid), "skip", "already_in_sessions");
                    failed++;
                    continue;
                }
                var tombstoneJson = Repository.TombstoneJson(conn, sid);
                string source, sessionWall, payloadJson;
                if (tombstoneJson is not null)
                {
                    source = "tombstone"; sessionWall = "exact"; payloadJson = tombstoneJson;
                }
                else if (allowNoTombstone && layer0Ids.Contains(sid))
                {
                    source = "layer0"; sessionWall = "unknown"; payloadJson = SyntheticPayload(sid);
                }
                else
                {
                    var reason = allowNoTombstone ? "nothing_to_restore" : "no_tombstone";
                    Row(w, "plan", Num(sid), "skip", reason);
                    failed++;
                    continue;
                }

                var (started, status) = SessionsHead(payloadJson);
                var hasTicks = layer0Ids.Contains(sid);
                var (segments, ticks) = hasTicks ? SegmentsInfo(layer0Conn!, sid) : (0L, 0L);
                Row(w, "plan", Num(sid), source, started ?? "", status ?? "",
                    hasTicks ? Num(segments) : "", hasTicks ? Num(ticks) : "");
                if (dryRun)
                {
                    ok++;
                    continue;
                }

                try
                {
                    if (hasTicks)
                    {
                        var closeStatus = status is not null
                            && RecordLabels.SessionCloseReason.TryGetValue(status, out var cs) ? cs : "aborted";
                        var result = TickReplay.ReplayInto(conn, sid, layer0Conn!, sid, closeStatus);
                        Row(w, "replay", Num(sid), Num(result.TotalTicks), Num(result.KeptTicks), Num(result.Events));
                    }
                    else
                    {
                        Row(w, "log", Num(sid), "生tickがありません（stages/rounds/eventsは作れません）");
                    }
                    var wrote = SessionRestore.Restore(conn, sid, payloadJson, source, sessionWall);
                    Row(w, "result", Num(sid),
                        string.Join(",", wrote.Select(kv => kv.Key + "=" + Num(kv.Value))));
                    ok++;
                }
                catch (Exception exc)
                {
                    // 1件の失敗で残りのマッチを止めない。例外の型と文は出力に残す
                    Row(w, "raised", Num(sid), exc.GetType().Name,
                        exc.Message.Replace("\n", "\\n", StringComparison.Ordinal));
                    failed++;
                }
            }
            Row(w, "end", Num(ok), Num(failed));
        }
        finally
        {
            rw?.Dispose();
            ro?.Dispose();
            layer0Conn?.Dispose();
        }
        return 0;
    }

    private static bool SessionExists(SqliteConnection c, long sessionId)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sessions WHERE session_id=$0";
        cmd.Parameters.AddWithValue("$0", sessionId);
        return cmd.ExecuteScalar() is not null;
    }

    /// <summary>削除記録の<c>sessions</c>の行から<c>started_at</c>と<c>status</c>を読む。</summary>
    private static (string? Started, string? Status) SessionsHead(string payloadJson)
    {
        using var doc = JsonDocument.Parse(payloadJson);
        var rows = doc.RootElement.GetProperty("tables").GetProperty("sessions");
        var first = rows[0];
        var started = first.TryGetProperty("started_at", out var s) && s.ValueKind == JsonValueKind.String
            ? s.GetString() : null;
        var status = first.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String
            ? st.GetString() : null;
        return (started, status);
    }

    /// <summary>Layer 0にあるそのマッチのセグメント数とtick数の合計。</summary>
    private static (long Segments, long Ticks) SegmentsInfo(SqliteConnection layer0, long sessionId)
    {
        var segs = SegmentReader.SegmentsOf(layer0, sessionId);
        long ticks = 0;
        foreach (var seg in segs) ticks += seg.TickCount;
        return (segs.Count, ticks);
    }

    /// <summary>削除記録がないマッチのために、<c>sessions</c>の1行だけが入った削除記録と同じ形のJSONを作る。</summary>
    /// <remarks>開始時刻と状態は分からないので不明を表す決まった値を入れる。</remarks>
    private static string SyntheticPayload(long sessionId) =>
        "{\"format\":" + RecordLabels.TombstoneFormat.ToString(Inv) + ",\"refs\":{},\"tables\":{\"sessions\":[{"
        + "\"session_id\":" + sessionId.ToString(Inv)
        + ",\"started_at\":" + Payload.JsonString(RecordLabels.UnknownStartedAt)
        + ",\"ended_at\":null"
        + ",\"status\":" + Payload.JsonString(RecordLabels.UnknownStatus)
        + ",\"logger_version\":" + Payload.JsonString(SyntheticLoggerVersion)
        + ",\"notes\":null}]}}";

    private static string Num(long value) => value.ToString(Inv);

    private static void Row(TextWriter w, params string[] cells) =>
        w.Write(string.Join("\t", cells) + "\n");
}
