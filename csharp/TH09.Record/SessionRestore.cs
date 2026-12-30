using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TH09.Record.Generated;

namespace TH09.Record;

/// <summary>削除記録（tombstone）から消したマッチを本体DBに戻す。</summary>
/// <remarks>
/// 戻すのは削除記録に入っている表（<c>sessions</c> / <c>session_metadata</c> / <c>session_replays</c> / <c>session_net_play</c>）と、<c>replay_scan_items</c>からマッチへの参照。
/// <c>stages</c> / <c>rounds</c> / <c>events</c> / <c>clear_bonuses</c>は削除記録に入っていない。先に<see cref="TickReplay.ReplayInto"/>でLayer 0の生tickから作り直してから<see cref="Restore"/>を呼ぶ。
/// 消した後に表の列が増えたり減ったりしていても戻せるように今の表にもある列だけを書く。
/// NativeAOTではリフレクションを使う<c>JsonSerializer.Deserialize&lt;T&gt;</c>を使えないので<see cref="JsonDocument"/>で読む。
/// </remarks>
public static class SessionRestore
{
    /// <summary>1マッチを元と同じ<c>session_id</c>で戻し、表ごとの戻した行数を返す。</summary>
    /// <param name="c">書き込める本体DBの接続。終わった後も<c>PRAGMA foreign_keys</c>がオフのままになる。</param>
    /// <param name="payloadJson">削除記録の中身（<c>deleted_sessions.payload_json</c>と同じ形）。<c>null</c>ならDBから読む。削除記録がないマッチを戻すときは呼び出し側が<c>sessions</c>の行だけを入れた中身を作って渡す。</param>
    /// <param name="source">何から戻したか。tombstone = 削除記録、layer0 = 削除記録がないのでLayer 0だけ。<c>notes</c>の印に書く。</param>
    /// <param name="sessionWall">マッチの時刻が正しいか。exactは元の時刻。unknownは不明。<c>notes</c>の印に書く。</param>
    /// <param name="note"><c>sessions.notes</c>に復元の印を付けるか。復元した記録には実際と違う時刻が入ることがある。印があれば自己ベストに含めてよいかを利用者が判断できる。</param>
    /// <param name="at">印に書く時刻。<c>null</c>なら現在の時刻。検査では決まった値を渡す。</param>
    /// <exception cref="InvalidOperationException">削除記録か、その中の<c>sessions</c>の行がない。同じ番号のマッチが既にあるときも投げる。</exception>
    public static IReadOnlyDictionary<string, long> Restore(
        SqliteConnection c, long sessionId, string? payloadJson = null,
        string source = "tombstone", string sessionWall = "exact",
        bool note = true, string? at = null, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        var say = log ?? (_ => { });
        payloadJson ??= Repository.TombstoneJson(c, sessionId)
            ?? throw new InvalidOperationException(
                $"restore_session: session={sessionId} の削除の記録（tombstone）がありません");

        using var doc = JsonDocument.Parse(payloadJson);
        var root = doc.RootElement;
        if (!root.TryGetProperty("tables", out var tablesEl) || tablesEl.ValueKind != JsonValueKind.Object
            || !tablesEl.TryGetProperty("sessions", out var sessionsRows)
            || sessionsRows.ValueKind != JsonValueKind.Array || sessionsRows.GetArrayLength() == 0)
            throw new InvalidOperationException(
                $"restore_session: session={sessionId} の削除の記録にsessionsの行がありません");

        using (var check = c.CreateCommand())
        {
            check.CommandText = "SELECT 1 FROM sessions WHERE session_id=$0";
            check.Parameters.AddWithValue("$0", sessionId);
            if (check.ExecuteScalar() is not null)
                throw new InvalidOperationException(
                    $"restore_session: session={sessionId} は既に本体DBにあります"
                    + "（別のマッチが同じidを使っている可能性があるので上書きしません）");
        }

        var wrote = new Dictionary<string, long>();
        RecordDb.Exec(c, "PRAGMA foreign_keys=OFF");
        using var tx = c.BeginTransaction();
        try
        {
            if (tablesEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var tableProp in tablesEl.EnumerateObject())
                {
                    var table = tableProp.Name;
                    var rows = tableProp.Value;
                    if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() == 0) continue;
                    if (!Repository.TableExists(c, table)) continue;
                    var have = TableColumns(c, table);
                    long n = 0;
                    foreach (var rowEl in rows.EnumerateArray())
                    {
                        InsertRow(c, tx, table, rowEl, have, sessionId, table == "sessions" && note, source, sessionWall, at);
                        n++;
                    }
                    wrote[table] = wrote.GetValueOrDefault(table) + n;
                }
            }

            if (root.TryGetProperty("refs", out var refsEl) && refsEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var (table, col) in RecordLabels.SessionRefNullable)
                {
                    if (!refsEl.TryGetProperty(table, out var idsEl) || idsEl.ValueKind != JsonValueKind.Array
                        || idsEl.GetArrayLength() == 0 || !Repository.TableExists(c, table))
                        continue;
                    long changed = 0;
                    foreach (var idEl in idsEl.EnumerateArray())
                    {
                        using var upd = c.CreateCommand();
                        upd.Transaction = tx;
                        // 削除でNULLにした行だけを戻す。その後で別のマッチに付け替えられた行を奪わないため
                        upd.CommandText = $"UPDATE \"{table}\" SET \"{col}\"=$0 WHERE rowid=$1 AND \"{col}\" IS NULL";
                        upd.Parameters.AddWithValue("$0", sessionId);
                        upd.Parameters.AddWithValue("$1", idEl.GetInt64());
                        changed += upd.ExecuteNonQuery();
                    }
                    if (changed > 0) wrote[table] = wrote.GetValueOrDefault(table) + changed;
                }
            }
            tx.Commit();
        }
        catch
        {
            tx.Rollback();
            throw;
        }
        say($"[DB] session={sessionId} を復元しました（"
            + string.Join(", ", wrote.Select(kv => kv.Key + "=" + kv.Value.ToString(CultureInfo.InvariantCulture)))
            + "）");
        return wrote;
    }

    private static void InsertRow(SqliteConnection c, SqliteTransaction tx, string table, JsonElement rowEl,
                                  HashSet<string> have, long sessionId, bool stampNote,
                                  string source, string sessionWall, string? at)
    {
        var cols = new List<string>();
        var values = new List<object>();
        foreach (var cell in rowEl.EnumerateObject())
        {
            var col = cell.Name;
            if (!have.Contains(col)) continue;
            object value;
            // session_idは削除記録の値ではなく引数の値を使う
            if (string.Equals(col, "session_id", StringComparison.Ordinal))
                value = sessionId;
            else if (table == "sessions" && stampNote && string.Equals(col, "notes", StringComparison.Ordinal))
                value = RestoredNote(cell.Value.ValueKind == JsonValueKind.Null ? null : cell.Value.GetString(),
                                    source, sessionWall, at) is { } s ? s : (object)DBNull.Value;
            else
                value = JsonElementToSqliteValue(cell.Value);
            cols.Add(col);
            values.Add(value);
        }
        using var ins = c.CreateCommand();
        ins.Transaction = tx;
        ins.CommandText = $"INSERT OR REPLACE INTO \"{table}\"({string.Join(",", cols.Select(x => "\"" + x + "\""))})"
                         + $" VALUES({string.Join(",", cols.Select((_, i) => "$" + i))})";
        for (var i = 0; i < cols.Count; i++) ins.Parameters.AddWithValue("$" + i, values[i]);
        ins.ExecuteNonQuery();
    }

    private static object JsonElementToSqliteValue(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Null => DBNull.Value,
        JsonValueKind.True => 1L,
        JsonValueKind.False => 0L,
        JsonValueKind.Number => e.TryGetInt64(out var n) ? n : e.GetDouble(),
        JsonValueKind.String => e.GetString()!,
        _ => throw new InvalidDataException(
            $"削除の記録の値に配列／オブジェクトが出てきました（{e.ValueKind}）。TOMBSTONE_TABLESの行に"
            + "そんな列は無いはずなので、扱いを決めてから戻してください。"),
    };

    /// <summary>元の<c>notes</c>の後ろに復元の印を足した文字列を返す。</summary>
    internal static string RestoredNote(string? original, string source, string sessionWall, string? at = null)
    {
        var mark = $"[{RecordLabels.RestoredNoteMark} {at ?? LiveTickSource.NowIso()} src={source} "
                 + $"session_wall={sessionWall} child_wall=synthetic]";
        return string.IsNullOrEmpty(original) ? mark : $"{original} {mark}";
    }

    private static HashSet<string> TableColumns(SqliteConnection c, string table)
    {
        var have = new HashSet<string>(StringComparer.Ordinal);
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info(\"{table}\")";
        using var r = cmd.ExecuteReader();
        while (r.Read()) have.Add(r.GetString(1));
        return have;
    }
}
