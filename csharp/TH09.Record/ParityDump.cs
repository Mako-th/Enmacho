using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using TH09.Record.Generated;

namespace TH09.Record;

/// <summary>書き出した内容の件数。</summary>
/// <param name="Tables">分類表にある表の数。</param>
/// <param name="ComparedColumns">値を書いた列の数（全部の表の合計）。</param>
/// <param name="ExcludedColumns">値を書かなかった列の数（全部の表の合計）。</param>
/// <param name="RowsPerTable">表ごとに書いた行の数。</param>
/// <param name="ExcludedSessions">書かなかったマッチの<c>session_id</c>。</param>
/// <param name="CorpusMissing">対象に指定したのにDBにないリプレイのsha256。</param>
/// <param name="Limit">表ごとの行数の上限。動作の確認用で、指定したときの結果は合否の判定に使えない。</param>
public sealed record ParityStats(int Tables, int ComparedColumns, int ExcludedColumns,
                                 IReadOnlyList<(string Table, long Rows)> RowsPerTable,
                                 IReadOnlyList<long> ExcludedSessions,
                                 IReadOnlyList<string> CorpusMissing,
                                 int? Limit)
{
    /// <summary>値の行の合計。見出しの行（<c>@</c>で始まる）は含まない。</summary>
    public long TotalRows => RowsPerTable.Sum(x => x.Rows);
}

/// <summary>DBの中身を期待値と比べるためのテキストに書き出す。</summary>
/// <remarks>
/// 1レコードを1行に書く。どの列をどう書くかは分類表（<c>ParitySpec</c>）で決める。<c>#</c>で始まる行は比べない。
/// 同じ中身のDBからは必ず同じテキストができるようにする。行は分類表の<c>Order</c>の列でSQLiteに並べさせる（バイト順）。C#で並べ替えると実装による文字列の順番の違いが混ざる。
/// DBは読み取り専用で開く。
/// </remarks>
public static class ParityDump
{
    /// <summary>値を書かない分類か。</summary>
    internal static bool IsExcluded(ParityKind kind) => ParitySpec.ExcludedKinds.Contains(kind);

    /// <summary>値を書く列。並びは分類表と同じ。</summary>
    internal static List<string> EmittedColumns(ParityTable table) =>
        table.Columns.Where(c => !IsExcluded(c.Kind)).Select(c => c.Name).ToList();

    /// <summary>値を書く列が1つもない表か。</summary>
    internal static bool IsFullyExcluded(ParityTable table) =>
        table.Columns.All(c => IsExcluded(c.Kind));


    /// <summary>DBの列と分類表の列を突き合わせる。</summary>
    /// <remarks>
    /// <c>MissingInSpec</c>: DBにあって分類表にない列。列を足したときに分類し忘れるとその列は比べられないまま気づかれない
    /// <c>MissingInDb</c>: 分類表にあってDBにない列
    /// </remarks>
    public static (List<string> MissingInSpec, List<string> MissingInDb, int TablesInDb, int ColumnsInDb)
        CheckAgainstDb(RecordDb db)
    {
        var real = db.TableColumns();
        var missingInSpec = new List<string>();
        var missingInDb = new List<string>();
        var spec = ParitySpec.Tables.ToDictionary(t => t.Name, StringComparer.Ordinal);

        foreach (var (table, cols) in real.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (!spec.TryGetValue(table, out var st))
            {
                missingInSpec.AddRange(cols.Count > 0
                    ? cols.Select(c => $"{table}.{c}")
                    : [$"{table}（表ごと）"]);
                continue;
            }
            var known = st.Columns.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
            missingInSpec.AddRange(cols.Where(c => !known.Contains(c)).Select(c => $"{table}.{c}"));
        }
        foreach (var st in ParitySpec.Tables)
        {
            if (!real.TryGetValue(st.Name, out var cols))
            {
                // 移行待ちの表はDBにまだなくてもよい。どの表がないかはPendingAbsentが返す
                if (!ParitySpec.PendingTables.Contains(st.Name)) missingInDb.Add($"{st.Name}（表ごと）");
                continue;
            }
            var have = cols.ToHashSet(StringComparer.Ordinal);
            missingInDb.AddRange(st.Columns.Where(c => !have.Contains(c.Name)).Select(c => $"{st.Name}.{c.Name}"));
        }
        return (missingInSpec, missingInDb, real.Count, real.Sum(kv => kv.Value.Count));
    }

    /// <summary>移行待ちの表のうちDBにまだないもの。</summary>
    public static List<string> PendingAbsent(RecordDb db)
    {
        var real = db.TableColumns();
        return ParitySpec.PendingTables.Where(t => !real.ContainsKey(t)).OrderBy(t => t, StringComparer.Ordinal).ToList();
    }


    /// <summary>書き出さないマッチの<c>session_id</c>。<c>status</c>が<c>running</c>のまま閉じていないもの。比べていないことが分かるようにヘッダにも書く。</summary>
    public static List<long> ExcludedSessions(RecordDb db)
    {
        var list = new List<long>();
        try
        {
            using var cmd = db.Connection.CreateCommand();
            cmd.CommandText = "SELECT session_id FROM sessions WHERE status IN ("
                            + Bind(cmd, ParitySpec.ExcludedSessionStatus) + ") ORDER BY session_id";
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetInt64(0));
        }
        catch (SqliteException) // sessions表がないDBもある
        {
        }
        return list;
    }

    /// <summary>対象のリプレイ（コーパス）の<c>replay_id</c>。<c>null</c> = 絞らない。</summary>
    public static List<long>? CorpusReplayIds(RecordDb db)
    {
        if (ParitySpec.CorpusReplaySha256.Length == 0) return null;
        var list = new List<long>();
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = "SELECT replay_id FROM replays WHERE sha256 IN ("
                        + Bind(cmd, ParitySpec.CorpusReplaySha256) + ") ORDER BY replay_id";
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(r.GetInt64(0));
        return list;
    }

    /// <summary>対象に指定したのにDBにないリプレイのsha256。</summary>
    public static List<string> CorpusMissing(RecordDb db)
    {
        if (ParitySpec.CorpusReplaySha256.Length == 0) return [];
        var have = new HashSet<string>(StringComparer.Ordinal);
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = "SELECT sha256 FROM replays WHERE sha256 IN ("
                        + Bind(cmd, ParitySpec.CorpusReplaySha256) + ")";
        using var r = cmd.ExecuteReader();
        while (r.Read()) have.Add(r.GetString(0));
        return ParitySpec.CorpusReplaySha256.Where(s => !have.Contains(s)).ToList();
    }

    /// <summary>値をSQLのパラメータとして<paramref name="cmd"/>に足し、<c>@p0,@p1,…</c>の形の文字列を返す。</summary>
    private static string Bind<T>(SqliteCommand cmd, IReadOnlyList<T> values)
    {
        var names = new List<string>(values.Count);
        for (var i = 0; i < values.Count; i++)
        {
            var name = "@p" + cmd.Parameters.Count.ToString(CultureInfo.InvariantCulture);
            cmd.Parameters.AddWithValue(name, values[i]!);
            names.Add(name);
        }
        return string.Join(",", names);
    }


    /// <summary>分類表に従って書き出す。</summary>
    /// <param name="limit">表ごとの行数の上限。動作の確認用で、合否の判定には使えない。</param>
    /// <param name="useCorpus">対象のリプレイ（コーパス）に絞るか。検査で作ったDBには<c>replays</c>の行がないので絞ると全部の表が0行になる。</param>
    public static ParityStats Dump(RecordDb db, TextWriter writer, int? limit = null, bool useCorpus = true)
    {
        var rows = new List<(string, long)>();
        var compared = 0;
        var excluded = 0;

        var drop = ExcludedSessions(db);
        var keepReplays = useCorpus ? CorpusReplayIds(db) : null;
        var corpusMissing = useCorpus ? CorpusMissing(db) : [];

        List<long>? keepSessions = null;
        if (drop.Count > 0 || keepReplays is not null)
        {
            try
            {
                using var cmd = db.Connection.CreateCommand();
                var cond = new List<string>();
                if (drop.Count > 0)
                    cond.Add("status NOT IN (" + Bind(cmd, ParitySpec.ExcludedSessionStatus) + ")");
                if (keepReplays is not null)
                    cond.Add("session_id IN (SELECT session_id FROM session_replays WHERE replay_id IN ("
                             + Bind(cmd, keepReplays) + "))");
                cmd.CommandText = "SELECT session_id FROM sessions WHERE " + string.Join(" AND ", cond);
                var got = new List<long>();
                using (var r = cmd.ExecuteReader()) { while (r.Read()) got.Add(r.GetInt64(0)); }
                keepSessions = got;
            }
            catch (SqliteException) // sessions表がないDBでは絞らない
            {
                keepSessions = null;
            }
        }

        List<long>? keepRounds = null;
        if (keepSessions is not null)
        {
            try
            {
                if (keepSessions.Count == 0)
                {
                    keepRounds = [];
                }
                else
                {
                    using var cmd = db.Connection.CreateCommand();
                    cmd.CommandText = "SELECT round_record_id FROM rounds WHERE session_id IN ("
                                    + Bind(cmd, keepSessions) + ")";
                    var got = new List<long>();
                    using var r = cmd.ExecuteReader();
                    while (r.Read()) got.Add(r.GetInt64(0));
                    keepRounds = got;
                }
            }
            catch (SqliteException)
            {
                keepRounds = null;
            }
        }

        foreach (var table in ParitySpec.Tables)
        {
            var cols = EmittedColumns(table);
            compared += cols.Count;
            excluded += table.Columns.Length - cols.Count;
            if (cols.Count == 0)
            {
                var n = db.CountRows(table.Name);
                rows.Add((table.Name, 0));
                writer.Write($"# table {table.Name} rows-in-db={n.ToString(CultureInfo.InvariantCulture)}"
                             + $" emitted=0 （表ごと除外: {KindName(table.Columns[0].Kind)}）\n");
                continue;
            }

            var kinds = table.Columns.ToDictionary(c => c.Name, c => c.Kind, StringComparer.Ordinal);
            var ranks = new Dictionary<string, Dictionary<string, long>>(StringComparer.Ordinal);
            foreach (var c in cols)
            {
                if (kinds[c] == ParityKind.IdOrderOnly) ranks[c] = RankMap(db, table.Name, c, keepSessions, keepReplays, keepRounds);
            }

            using var cmd = db.Connection.CreateCommand();
            var where = WhereFor(cmd, table.Name, keepSessions, keepReplays, keepRounds);
            var sql = new StringBuilder("SELECT ");
            // 列の宣言ではなく実際に入っている値の型で書き方を変えるのでtypeof()も読む
            sql.Append(string.Join(",", cols.Select(c => $"\"{c}\",typeof(\"{c}\")")));
            sql.Append($" FROM \"{table.Name}\"");
            if (where.Length > 0) sql.Append(" WHERE ").Append(where);
            if (table.Order.Length > 0)
                sql.Append(" ORDER BY ").Append(string.Join(",", table.Order.Select(c => $"\"{c}\"")));
            if (limit is not null) sql.Append(" LIMIT ").Append(limit.Value.ToString(CultureInfo.InvariantCulture));
            cmd.CommandText = sql.ToString();

            writer.Write("@" + table.Name + "\t" + string.Join("\t", cols) + "\n");
            long emitted = 0;
            using (var r = cmd.ExecuteReader())
            {
                var tokens = new string[cols.Count];
                while (r.Read())
                {
                    for (var i = 0; i < cols.Count; i++)
                    {
                        var type = r.GetString(i * 2 + 1);
                        var value = ReadValue(r, i * 2, type);
                        tokens[i] = kinds[cols[i]] switch
                        {
                            ParityKind.IdOrderOnly => value is null
                                ? ParityValue.NullToken
                                : "n:" + ranks[cols[i]][ParityValue.RankKey(type, value)]
                                        .ToString(CultureInfo.InvariantCulture),
                            ParityKind.PathBasename => ParityValue.BasenameToken(
                                RequireText(cols[i], "パス", type, value)),
                            ParityKind.JsonSemantic => JsonToken(type, value),
                            ParityKind.TimeTruncSec => ParityValue.TruncateSecondsToken(
                                RequireText(cols[i], "時刻", type, value)),
                            _ => ParityValue.ValueToken(type, value),
                        };
                    }
                    writer.Write(ParityValue.JoinRow(table.Name, tokens));
                    writer.Write('\n');
                    emitted++;
                }
            }
            rows.Add((table.Name, emitted));
            writer.Write($"# table {table.Name} emitted-rows={emitted.ToString(CultureInfo.InvariantCulture)}"
                         + $" compared-cols={cols.Count} excluded-cols={table.Columns.Length - cols.Count}\n");
        }

        return new ParityStats(ParitySpec.Tables.Length, compared, excluded, rows, drop, corpusMissing, limit);
    }

    /// <summary>JSONの列の値を文字列にする。</summary>
    /// <remarks>文字列かバイト列でなければ例外を出す。期待値の側と書き方をそろえていない値なので違う文字列を書くより止める。実際の記録には入っていない。</remarks>
    private static string JsonToken(string type, object? value)
    {
        if (value is null) return ParityValue.NullToken;
        if (value is string s) return ParityValue.CanonJsonToken(s);
        if (value is byte[] b) return ParityValue.CanonJsonToken(Encoding.UTF8.GetString(b));
        throw new InvalidDataException(
            $"JSONの列に文字列でない値が入っています（typeof={type}）。"
            + "基準側の書式に合わせる規則を決めていないので黙って通しません。");
    }

    /// <summary>値が文字列であることを調べて返す。違えば例外を出す。</summary>
    /// <remarks><c>value as string</c>と書くと数が入っていてもNULLと同じ出力になって気づけない。実際の記録には入っていない。</remarks>
    private static string? RequireText(string column, string what, string type, object? value)
    {
        if (value is null) return null;
        if (value is string s) return s;
        throw new InvalidDataException(
            $"{what}の列 `{column}` に文字列でない値が入っています（typeof={type}）。"
            + "基準側の書式に合わせる規則を決めていないので黙って通しません。");
    }

    /// <summary>自動採番のidを小さい順に0から付けた番号に置き換える対応表を作る。</summary>
    /// <remarks>採番の順番だけを比べるため。番号は表ごとに付けるので順番が同じまま親の表との対応がずれていても見つからない。</remarks>
    private static Dictionary<string, long> RankMap(RecordDb db, string table, string column,
                                                    List<long>? keepSessions, List<long>? keepReplays,
                                                    List<long>? keepRounds)
    {
        using var cmd = db.Connection.CreateCommand();
        var where = WhereFor(cmd, table, keepSessions, keepReplays, keepRounds);
        cmd.CommandText = $"SELECT DISTINCT \"{column}\",typeof(\"{column}\") FROM \"{table}\""
                        + (where.Length > 0 ? " WHERE " + where : "")
                        + $" ORDER BY \"{column}\"";
        var map = new Dictionary<string, long>(StringComparer.Ordinal);
        long n = 0;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var type = r.GetString(1);
            var value = ReadValue(r, 0, type);
            if (value is null) continue; // NULLには番号を付けない
            map[ParityValue.RankKey(type, value)] = n++;
        }
        return map;
    }

    /// <summary>書き出すマッチとリプレイに絞る条件（<c>WHERE</c>の中身）を作る。絞らない表では空。</summary>
    private static string WhereFor(SqliteCommand cmd, string table, List<long>? keepSessions,
                                   List<long>? keepReplays, List<long>? keepRounds)
    {
        var parts = new List<string>();
        var sessionCol = ParitySpec.SessionScoped.FirstOrDefault(x => x.Table == table).Column;
        if (sessionCol is not null && keepSessions is not null)
        {
            if (keepSessions.Count == 0) return "1=0";
            parts.Add($"\"{sessionCol}\" IN ({Bind(cmd, keepSessions)})");
        }
        var replayCol = ParitySpec.ReplayScoped.FirstOrDefault(x => x.Table == table).Column;
        if (replayCol is not null && keepReplays is not null)
        {
            if (keepReplays.Count == 0) return "1=0";
            parts.Add($"\"{replayCol}\" IN ({Bind(cmd, keepReplays)})");
        }
        if (table == "round_metrics" && keepRounds is not null)
        {
            if (keepRounds.Count == 0) return "1=0";
            parts.Add($"round_record_id IN ({Bind(cmd, keepRounds)})");
        }
        return parts.Count > 0 ? string.Join(" AND ", parts) : "";
    }

    private static object? ReadValue(SqliteDataReader r, int ordinal, string type) => type switch
    {
        ParityValue.TypeNull => null,
        ParityValue.TypeInteger => r.GetInt64(ordinal),
        ParityValue.TypeReal => r.GetDouble(ordinal),
        ParityValue.TypeBlob => r.GetFieldValue<byte[]>(ordinal),
        _ => r.GetString(ordinal),
    };

    /// <summary>分類の名前を<c>EXCLUDE_SCAN_LOG</c>の形にする。ヘッダに書く。</summary>
    internal static string KindName(ParityKind kind)
    {
        var s = kind.ToString();
        var sb = new StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            if (i > 0 && char.IsUpper(s[i])) sb.Append('_');
            sb.Append(char.ToUpperInvariant(s[i]));
        }
        return sb.ToString();
    }


    /// <summary>件数を書いたヘッダの行を作る。<c>#</c>で始まるので比べない。</summary>
    /// <param name="useCorpus"><see cref="Dump"/>に渡した値と同じにする。</param>
    public static List<string> HeaderLines(ParityStats stats, RecordDb? db, bool useCorpus = true)
    {
        var lines = new List<string> { "# " + ParitySpec.FormatVersion };
        if (db is not null) lines.Add("# db-file " + db.FileName()); // 絶対パスは環境で変わるので書かない
        lines.Add($"# tables {stats.Tables} / compared-columns {stats.ComparedColumns}"
                  + $" / excluded-columns {stats.ExcludedColumns}");
        var head = stats.ExcludedSessions.Take(20).Select(x => x.ToString(CultureInfo.InvariantCulture));
        lines.Add($"# excluded-sessions {stats.ExcludedSessions.Count} ["
                  + string.Join(",", head) + (stats.ExcludedSessions.Count > 20 ? ",…" : "")
                  + $"]（status={string.Join("/", ParitySpec.ExcludedSessionStatus)} のまま閉じていないもの）");
        var corpusCount = useCorpus ? ParitySpec.CorpusReplaySha256.Length : 0;
        lines.Add($"# corpus {corpusCount}本" + (corpusCount == 0 ? "（空なので全件）" : ""));
        if (stats.CorpusMissing.Count > 0)
            lines.Add($"# corpus-missing {stats.CorpusMissing.Count}本（DBに無いsha256）: "
                      + string.Join(" ", stats.CorpusMissing));
        if (stats.Limit is not null)
            lines.Add($"# limit {stats.Limit.Value} ——表ごとに切っています。合否の判定には使えません");
        return lines;
    }

    /// <summary>ヘッダを付けてファイルに書き出す。引数は<see cref="Dump"/>と同じ。</summary>
    /// <remarks>改行は<c>\n</c>、文字コードはBOMなしのUTF-8にする。環境で変わると期待値とすべての行が違ってしまう。</remarks>
    public static ParityStats WriteDump(RecordDb db, string path, int? limit = null, bool useCorpus = true)
    {
        var body = new StringWriter { NewLine = "\n" };
        var stats = Dump(db, body, limit, useCorpus);
        var text = string.Join("\n", HeaderLines(stats, db, useCorpus)) + "\n" + body.ToString();
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return stats;
    }
}
