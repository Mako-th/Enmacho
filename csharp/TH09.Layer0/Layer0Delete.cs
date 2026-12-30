using System.Diagnostics;
using Microsoft.Data.Sqlite;
using TH09.Layer0.Generated;

namespace TH09.Layer0;

/// <summary>Layer 0からマッチの生tickと被弾窓を消す。消した後にファイルを縮める機能も持つ。</summary>
/// <remarks>
/// 消す条件は<c>session_id</c>だけにする。Layer 0は取り直しに時間がかかるのでほかの条件を足して消しすぎる危険を増やさない。接続やSQLを実行する関数も公開しない。
/// 失敗は必ず例外にする。黙って続けると本体DBのマッチだけが消え、Layer 0に持ち主のない記録が残る。
/// Layer 0を先に消してから本体DBを消す順番は<c>TH09.Record.SessionDelete</c>が守る。
/// 接続は<c>ReadWriteCreate</c>ではなく<c>ReadWrite</c>で開く。ファイルがないときに空のDBを作らないため。
/// </remarks>
public static class Layer0Delete
{
    /// <summary>消す条件に使う列。消す前に対象のどの表にもこの列があることを検証する（<see cref="Missing"/>）。</summary>
    public const string SessionIdColumn = "session_id";

    /// <summary>指定したマッチのセグメント・被弾窓・被弾窓の特徴を消す。</summary>
    /// <remarks>
    /// 本体DBのマッチも消すときは先にこの関数を呼び、失敗したら本体DBも消さない。
    /// 表か列が足りなければ1行も消さずに例外を投げる。
    /// 列の名前の一覧の表はほかのマッチの行からも参照されているので消さない。前の形式の記録はこの表がないだけなので同じ手順で消せる。
    /// </remarks>
    /// <param name="dbPath">Layer 0のDB。なければ何もしない（Layer 0を一度も使っていない構成）。</param>
    /// <param name="sessionIds">消すマッチ。空なら何もしない。</param>
    /// <returns>消えた行数の合計。何もしなければ0。</returns>
    /// <exception cref="InvalidOperationException">Layer 0の形が違う（表か列が足りない）。</exception>
    /// <exception cref="SqliteException">開けない・壊れている・ロックが取れない。</exception>
    public static long DeleteSessions(string dbPath, IReadOnlyCollection<long> sessionIds)
    {
        ArgumentException.ThrowIfNullOrEmpty(dbPath);
        ArgumentNullException.ThrowIfNull(sessionIds);
        if (sessionIds.Count == 0) return 0;
        if (!File.Exists(dbPath)) return 0;

        // 表の一覧が空のまま進むと何も消していないのに成功したように見える
        var tables = Layer0Schema.Tables.Where(t => t != Layer0Schema.ColumnListTable).ToArray();
        if (tables.Length == 0)
            throw new InvalidOperationException(
                "Layer 0の表が1つも作成されていません（作成物Layer0Schemaを読めていません）。");

        using var conn = Open(dbPath, SqliteOpenMode.ReadWrite);
        var missing = Missing(conn, tables);
        if (missing.Count > 0)
            throw new InvalidOperationException(
                "Layer 0の形が違います（" + string.Join(" / ", missing) + "）: " + dbPath
                + "。この操作は表を作成しないので、1行も消さずに止めます"
                + "（本体DBもこのあと消えません）。");

        return DeleteRows(conn, tables, sessionIds).Total;
    }

    /// <summary>被弾窓の表を見分ける文字列。<c>Layer0Schema.Tables</c>のうち名前にこの文字列を含むものを被弾窓の表とみなす。</summary>
    /// <remarks>表の名前を1つずつ書かないのは被弾窓に従属する表が増えたときに消し忘れないため。従属する表の行だけが残ると一覧に開けない行が出る。</remarks>
    public const string HitWindowTableMarker = "hit_window";

    /// <summary><see cref="DeleteHitWindows"/>の結果。</summary>
    /// <param name="Windows">消した被弾窓の本数。</param>
    /// <param name="DependentRows">被弾窓に従属する表（特徴など）から消えた行数の合計。</param>
    public sealed record HitWindowDeleteResult(long Windows, long DependentRows);

    /// <summary>指定したマッチの被弾窓だけを消す。生tickは残す。</summary>
    /// <remarks>
    /// 表か列が足りないか、被弾窓の本体の表を1つに決められなければ1行も消さずに例外を投げる。
    /// 消してもファイルの大きさは変わらない。空いた領域をOSへ返すには続けて<see cref="Compact"/>を呼ぶ。
    /// </remarks>
    /// <param name="dbPath">Layer 0のDB。なければ何もしない。</param>
    /// <param name="sessionIds">被弾窓を消すマッチ。空なら何もしない。</param>
    /// <exception cref="InvalidOperationException">Layer 0の形が違う。</exception>
    /// <exception cref="SqliteException">開けない・壊れている・ロックが取れない。</exception>
    public static HitWindowDeleteResult DeleteHitWindows(string dbPath, IReadOnlyCollection<long> sessionIds)
    {
        ArgumentException.ThrowIfNullOrEmpty(dbPath);
        ArgumentNullException.ThrowIfNull(sessionIds);
        if (sessionIds.Count == 0 || !File.Exists(dbPath)) return new HitWindowDeleteResult(0, 0);

        using var conn = Open(dbPath, SqliteOpenMode.ReadWrite);
        var tables = HitWindowTables(conn, dbPath);
        var main = WindowMainTable(conn, tables, dbPath);
        var removed = DeleteRows(conn, tables, sessionIds);
        var windows = removed.PerTable[main];
        return new HitWindowDeleteResult(windows, removed.Total - windows);
    }

    /// <summary>指定したマッチの被弾窓の本数。消す前の確認に使うので読み取り専用で開く。</summary>
    public static long CountHitWindows(string dbPath, IReadOnlyCollection<long> sessionIds)
    {
        ArgumentException.ThrowIfNullOrEmpty(dbPath);
        ArgumentNullException.ThrowIfNull(sessionIds);
        if (sessionIds.Count == 0 || !File.Exists(dbPath)) return 0;

        using var conn = Open(dbPath, SqliteOpenMode.ReadOnly);
        var tables = HitWindowTables(conn, dbPath);
        var main = WindowMainTable(conn, tables, dbPath);
        long n = 0;
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM \"{main}\" WHERE \"{SessionIdColumn}\"=$s";
        var p = cmd.CreateParameter();
        p.ParameterName = "$s";
        cmd.Parameters.Add(p);
        foreach (var sid in sessionIds)
        {
            p.Value = sid;
            n += Convert.ToInt64(cmd.ExecuteScalar());
        }
        return n;
    }

    /// <summary><see cref="Compact"/>の結果の種類。</summary>
    public enum CompactOutcome
    {
        /// <summary><c>VACUUM</c>まで済んだ。</summary>
        Compacted,

        /// <summary>ファイルがない（何もしない）。</summary>
        NoFile,

        /// <summary>空き容量が足りない（縮めていない）。</summary>
        NotEnoughSpace,

        /// <summary>空き容量を読めなかった（縮めていない）。</summary>
        FreeSpaceUnknown,
    }

    /// <summary><see cref="Compact"/>の結果。大きさは本体と<c>-wal</c>の合計（バイト）。</summary>
    /// <param name="Outcome">縮めたか、縮めなかった理由。</param>
    /// <param name="BeforeBytes">縮める前の大きさ。</param>
    /// <param name="AfterBytes">縮めた後の大きさ。縮めなければ<paramref name="BeforeBytes"/>と同じ。</param>
    /// <param name="WalBytesLeft"><c>-wal</c>に残った大きさ。ほかの接続が読んでいると縮めた後も0にならないことがある。</param>
    /// <param name="FreeBytes">判定に使ったドライブの空き。読めなければ0。</param>
    /// <param name="NeededBytes">縮めるのに要るとみなした空き。</param>
    /// <param name="Elapsed">所要時間。<c>VACUUM</c>の前後で<c>-wal</c>を本体へ移す時間も含む。</param>
    public sealed record CompactResult(CompactOutcome Outcome, long BeforeBytes, long AfterBytes,
                                       long WalBytesLeft, long FreeBytes, long NeededBytes, TimeSpan Elapsed);

    /// <summary>縮めるのに要る空きが本体の大きさの何倍か。</summary>
    /// <remarks>
    /// <c>VACUUM</c>は一時ファイルに新しい中身を書き、WALモードでは同じ中身を<c>-wal</c>へも書く。
    /// 消した行がないとどちらも元の大きさ近くになるので、要る空きは最悪で本体の2倍になる。被弾窓を消した後はこれより小さい。
    /// </remarks>
    public const int CompactSpaceFactor = 2;

    /// <summary><see cref="Compact"/>が要るとみなす空き（バイト）。<c>-wal</c>の中身は縮める前に本体へ移すので本体の大きさだけから計算する。</summary>
    public static long CompactNeededBytes(string dbPath)
        => new FileInfo(dbPath).Length * CompactSpaceFactor;

    /// <summary>Layer 0のファイルを縮める（<c>VACUUM</c>）。被弾窓を消した後に空いた領域をOSへ返す。</summary>
    /// <remarks>
    /// 1. <c>-wal</c>の中身を本体へ移す（<c>wal_checkpoint(TRUNCATE)</c>）
    /// 2. <c>VACUUM</c>する。WALモードでは新しい中身が<c>-wal</c>へ書かれる
    /// 3. もう一度<c>-wal</c>の中身を本体へ移す。忘れると縮んだ本体の隣に同じ大きさの<c>-wal</c>が残る
    /// 空き容量が足りないか読めなければ縮めない。消す処理は済んでいるので例外にはせず結果で知らせる。
    /// 本体が数GBなら数分かかるのでUIスレッドでは呼ばない。ほかの接続が書いていると<see cref="SqliteException"/>になるので監視が止まっていることを先にチェックする。
    /// </remarks>
    /// <param name="dbPath">Layer 0のDB。</param>
    /// <param name="freeBytesOf">ドライブの空き（バイト）を返す関数。読めなければ<c>null</c>を返す。診断と自己検査が空き不足を試すときだけ渡す。</param>
    /// <param name="tempDirectory">SQLiteが一時ファイルを置くフォルダ。自己検査だけが渡す。</param>
    /// <exception cref="SqliteException">開けない・壊れている・ロックが取れない。</exception>
    public static CompactResult Compact(string dbPath, Func<string, long?>? freeBytesOf = null,
                                        string? tempDirectory = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(dbPath);
        if (!File.Exists(dbPath))
            return new CompactResult(CompactOutcome.NoFile, 0, 0, 0, 0, 0, TimeSpan.Zero);

        var before = SizeWithWal(dbPath);
        var needed = CompactNeededBytes(dbPath);
        var free = (freeBytesOf ?? FreeBytesOfDrive)(dbPath);
        if (free is null)
            return new CompactResult(CompactOutcome.FreeSpaceUnknown, before, before, WalBytes(dbPath), 0, needed,
                                     TimeSpan.Zero);
        if (free.Value < needed)
            return new CompactResult(CompactOutcome.NotEnoughSpace, before, before, WalBytes(dbPath), free.Value,
                                     needed, TimeSpan.Zero);

        // VACUUMは一時ファイルにも本体と同じ大きさを書く。DBと別のドライブならそちらの空きも要る（同じドライブならCompactSpaceFactorに入っている）
        var temp = tempDirectory ?? Path.GetTempPath();
        if (!string.Equals(Path.GetPathRoot(Path.GetFullPath(temp)), Path.GetPathRoot(Path.GetFullPath(dbPath)),
                           StringComparison.OrdinalIgnoreCase))
        {
            var tempNeeded = new FileInfo(dbPath).Length;
            // 空きを読めないドライブ（UNCなど）では止めない。足りなければVACUUMが失敗し、元のDBは残る
            if ((freeBytesOf ?? FreeBytesOfDrive)(temp) is { } tempFree && tempFree < tempNeeded)
                return new CompactResult(CompactOutcome.NotEnoughSpace, before, before, WalBytes(dbPath), tempFree,
                                         tempNeeded, TimeSpan.Zero);
        }

        var sw = Stopwatch.StartNew();
        using (var conn = Open(dbPath, SqliteOpenMode.ReadWrite))
        {
            Exec(conn, "PRAGMA wal_checkpoint(TRUNCATE);");
            Exec(conn, "VACUUM;");
            Exec(conn, "PRAGMA wal_checkpoint(TRUNCATE);");
        }
        sw.Stop();
        // 接続を閉じた後に測る。最後の接続を閉じると-walが消えるため
        return new CompactResult(CompactOutcome.Compacted, before, SizeWithWal(dbPath), WalBytes(dbPath),
                                 free.Value, needed, sw.Elapsed);
    }

    // ドライブの空き。読めなければnull（DriveInfoはドライブ文字しか受け付けないのでUNCは読めない）
    private static long? FreeBytesOfDrive(string dbPath)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(dbPath));
            return string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static long WalBytes(string dbPath)
    {
        var wal = new FileInfo(dbPath + "-wal");
        return wal.Exists ? wal.Length : 0;
    }

    private static long SizeWithWal(string dbPath) => new FileInfo(dbPath).Length + WalBytes(dbPath);

    private static SqliteConnection Open(string dbPath, SqliteOpenMode mode)
    {
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = mode,
            Cache = SqliteCacheMode.Private,
            // プールに残すとDisposeしてもファイルが開いたままになり、WALも閉じない
            Pooling = false,
            // busy_timeoutだけではMicrosoft.Data.Sqliteが既定の30秒まで再試行を続ける。監視が動いている最中にも呼ばれるので上限を縮める
            DefaultTimeout = Layer0Schema.BusyTimeoutMs / 1000,
        };
        var conn = new SqliteConnection(csb.ToString());
        try
        {
            conn.Open();
            ApplyPragmas(conn);
            // 読み取り専用で開いたうえにこの接続から書くSQLも禁止する
            if (mode == SqliteOpenMode.ReadOnly) Exec(conn, "PRAGMA query_only=1;");
            return conn;
        }
        catch
        {
            conn.Dispose();
            throw;
        }
    }

    /// <summary>被弾窓の表の名前を取得し、DBに表と列がそろっていることを検証する。</summary>
    private static List<string> HitWindowTables(SqliteConnection conn, string dbPath)
    {
        var tables = Layer0Schema.Tables
            .Where(t => t.Contains(HitWindowTableMarker, StringComparison.Ordinal)).ToList();
        // 空のまま進むと何も消していないのに成功したように見える
        if (tables.Count == 0)
            throw new InvalidOperationException(
                "Layer 0の被弾窓の表が作成物に1つも無い（語" + HitWindowTableMarker + "）。");
        var missing = Missing(conn, tables);
        if (missing.Count > 0)
            throw new InvalidOperationException(
                "Layer 0の形が違います（" + string.Join(" / ", missing) + "）: " + dbPath
                + "。この操作は表を作成しないので、1行も消さずに止めます。");
        return tables;
    }

    /// <summary>被弾窓の本体の表の名前。主キーが<c>session_id</c>と<c>window_no</c>の2列だけの表を探す。従属する表は主キーの列がさらに多い。</summary>
    /// <remarks>ちょうど1つに決まらなければ例外を投げる。</remarks>
    private static string WindowMainTable(SqliteConnection conn, IReadOnlyList<string> tables, string dbPath)
    {
        var found = new List<string>();
        foreach (var table in tables)
        {
            var pk = new List<string>();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT name FROM pragma_table_info($t) WHERE pk>0 ORDER BY pk";
            cmd.Parameters.AddWithValue("$t", table);
            using var r = cmd.ExecuteReader();
            while (r.Read()) pk.Add(r.GetString(0));
            if (pk.Count == 2 && pk[0] == SessionIdColumn && pk[1] == "window_no") found.Add(table);
        }
        if (found.Count != 1)
            throw new InvalidOperationException(
                "Layer 0の被弾窓の本体の表を1つに決められません（候補"
                + found.Count + "個）: " + dbPath);
        return found[0];
    }

    /// <summary>消した行数（表ごとと合計）。</summary>
    private sealed record Removed(long Total, Dictionary<string, long> PerTable);

    /// <summary>指定したマッチの行をすべての表から消す。1つのトランザクションで行う。</summary>
    private static Removed DeleteRows(SqliteConnection conn, IReadOnlyList<string> tables,
                                      IReadOnlyCollection<long> sessionIds)
    {
        long removed = 0;
        var per = new Dictionary<string, long>();
        using var tx = conn.BeginTransaction();
        foreach (var table in tables)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"DELETE FROM \"{table}\" WHERE \"{SessionIdColumn}\"=$s";
            var p = cmd.CreateParameter();
            p.ParameterName = "$s";
            cmd.Parameters.Add(p);
            long n = 0;
            foreach (var sid in sessionIds)
            {
                p.Value = sid;
                n += cmd.ExecuteNonQuery();
            }
            per[table] = n;
            removed += n;
        }
        tx.Commit();
        return new Removed(removed, per);
    }

    /// <summary>足りない表と列の説明を並べて返す。空ならそろっている。</summary>
    /// <remarks>列の名前が違うと<c>DELETE</c>が失敗するか、0行を消しただけで成功したように見えるので列も見る。</remarks>
    private static List<string> Missing(SqliteConnection conn, IReadOnlyList<string> tables)
    {
        var bad = new List<string>();
        foreach (var table in tables)
        {
            var found = false;
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$n";
                cmd.Parameters.AddWithValue("$n", table);
                found = Convert.ToInt64(cmd.ExecuteScalar()) > 0;
            }
            if (!found)
            {
                bad.Add("表" + table + "が無い");
                continue;
            }
            using var info = conn.CreateCommand();
            info.CommandText = $"SELECT COUNT(*) FROM pragma_table_info($t) WHERE name=$c";
            info.Parameters.AddWithValue("$t", table);
            info.Parameters.AddWithValue("$c", SessionIdColumn);
            if (Convert.ToInt64(info.ExecuteScalar()) == 0)
                bad.Add(table + "に" + SessionIdColumn + "列が無い");
        }
        return bad;
    }

    /// <summary>接続ごとの設定をする。</summary>
    /// <remarks>
    /// <c>journal_mode</c>は変えない。WALへ切り替えるのは書き込む側（<see cref="Layer0Writer"/>）の仕事。
    /// <c>synchronous</c>はWALのときだけ設定する。ロールバックジャーナルのまま<c>NORMAL</c>にすると停電で壊れることがある。
    /// </remarks>
    private static void ApplyPragmas(SqliteConnection conn)
    {
        Exec(conn, $"PRAGMA busy_timeout={Layer0Schema.BusyTimeoutMs};");
        using var read = conn.CreateCommand();
        read.CommandText = "PRAGMA journal_mode;";
        var mode = read.ExecuteScalar() as string ?? "";
        if (string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
            Exec(conn, $"PRAGMA synchronous={Layer0Schema.SynchronousWal};");
    }

    private static void Exec(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
