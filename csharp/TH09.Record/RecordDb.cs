using Microsoft.Data.Sqlite;

namespace TH09.Record;

/// <summary>本体DBの接続を開く。読み取り専用（<see cref="OpenReadOnly"/>）と読み書き（<see cref="OpenReadWrite"/>）を分ける。</summary>
/// <remarks>
/// 監視とリプレイの保存監視が別々の接続で同じDBに書く。そのため読み書きの接続は<c>journal_mode=WAL</c>にし、どの接続もロックを待つ時間を<see cref="BusyTimeoutMs"/>までにする。
/// 待つ時間は次の2つで決まるので両方に同じ値を入れる。
/// 1. <c>PRAGMA busy_timeout</c>: SQLiteが待つ時間。過ぎると<c>SQLITE_BUSY</c>を返す
/// 2. 接続文字列の<c>DefaultTimeout</c>（秒）: <c>Microsoft.Data.Sqlite</c>が<c>SQLITE_BUSY</c>を受け取ってから再試行を続ける時間。既定は30秒なので1だけでは画面が約30秒固まる
/// 監視と走査が同時に書くときに5秒で足りるかは測っていない。
/// </remarks>
public sealed class RecordDb : IDisposable
{
    /// <summary>ロックを待つ時間の上限（ミリ秒）。</summary>
    public const int BusyTimeoutMs = 5000;

    /// <summary>WALのときに使う<c>PRAGMA synchronous</c>の値。</summary>
    public const string SynchronousWal = "NORMAL";

    private readonly SqliteConnection _conn;

    public SqliteConnection Connection => _conn;

    public bool ReadOnly { get; }

    private RecordDb(SqliteConnection conn, bool readOnly)
    {
        _conn = conn;
        ReadOnly = readOnly;
    }

    /// <summary>読み取り専用で開く。ファイルがないか開けなければ<c>null</c>。</summary>
    /// <remarks><c>Mode=ReadOnly</c>と<c>PRAGMA query_only=1</c>の両方で書き込みを防ぐ。片方が外れても本体DBに書かないようにするため。</remarks>
    public static RecordDb? OpenReadOnly(string path)
    {
        if (!File.Exists(path)) return null;
        SqliteConnection? opening = null;
        try
        {
            var cs = new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                // 接続を使い回さない。既定ではDisposeしてもSQLiteのハンドルが残ってWALが閉じず、DBのファイルをコピーしたときに直前に書いた行が入らない
                Pooling = false,
                DefaultTimeout = BusyTimeoutMs / 1000,
            }.ToString();
            var conn = opening = new SqliteConnection(cs);
            conn.Open();
            Exec(conn, "PRAGMA query_only=1");
            Exec(conn, $"PRAGMA busy_timeout={BusyTimeoutMs}");
            // 上の2つはファイルを読まない。SQLiteのDBでないファイルをここで見つけるために先頭を読ませる
            Exec(conn, "PRAGMA schema_version");
            return new RecordDb(conn, readOnly: true);
        }
        catch (Exception) // 権限がないなど。理由は返さない
        {
            // 閉じないとファイルが開いたままになり、入れ替えや削除ができなくなる
            opening?.Dispose();
            return null;
        }
    }

    /// <summary>読み書きで開く。ファイルがなければ作る。</summary>
    /// <remarks>
    /// 既にあるDBだけを開きたいときは、呼ぶ側が先にファイルがあるかを調べる。
    /// <c>TH09.Shell</c>から使えないように<c>internal</c>にしている。ただしShellは<c>Microsoft.Data.Sqlite</c>を直接参照しているのでこれだけではShellからの書き込みを防げない。
    /// </remarks>
    internal static RecordDb OpenReadWrite(string path)
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false, // OpenReadOnlyと同じ理由
            DefaultTimeout = BusyTimeoutMs / 1000,
        }.ToString();
        var conn = new SqliteConnection(cs);
        try
        {
            conn.Open();
            // ほかのプロセスがロックを持っているとWALにできない。設定できたかは値を読み直して判断する
            Exec(conn, "PRAGMA journal_mode=WAL");
            Exec(conn, $"PRAGMA busy_timeout={BusyTimeoutMs}");
            if (string.Equals(JournalMode(conn), "wal", StringComparison.OrdinalIgnoreCase))
                Exec(conn, $"PRAGMA synchronous={SynchronousWal}");
            Exec(conn, "PRAGMA foreign_keys=ON");
            return new RecordDb(conn, readOnly: false);
        }
        catch
        {
            conn.Dispose();
            throw;
        }
    }

    /// <summary>今の<c>journal_mode</c>（小文字）。読めなければ<c>null</c>。</summary>
    public static string? JournalMode(SqliteConnection conn)
    {
        try
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode";
            return cmd.ExecuteScalar()?.ToString()?.ToLowerInvariant();
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    private static long WalBytes(string walPath) => File.Exists(walPath) ? new FileInfo(walPath).Length : 0L;

    /// <summary><see cref="Checkpoint"/>のために<c>journal_mode</c>を読み取り専用で読む。</summary>
    /// <remarks><see cref="OpenReadOnly"/>は開けない理由を返さないので使わない。<see cref="Checkpoint"/>は「ロック中で読めない」と「SQLiteのファイルではない」を区別する。</remarks>
    /// <exception cref="Exception">開けないか読めない。</exception>
    private static string? ProbeJournalMode(string path)
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false, // OpenReadOnlyと同じ理由
            DefaultTimeout = BusyTimeoutMs / 1000,
        }.ToString();
        using var conn = new SqliteConnection(cs);
        conn.Open();
        Exec(conn, $"PRAGMA busy_timeout={BusyTimeoutMs}");
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode";
        return cmd.ExecuteScalar()?.ToString()?.ToLowerInvariant();
    }

    /// <summary><c>-wal</c>にあるコミット済みの内容を<c>.db</c>に反映して<c>-wal</c>を空にする（<c>PRAGMA wal_checkpoint(TRUNCATE)</c>）。</summary>
    /// <remarks>
    /// <c>TH09.Drive.ScanBackup</c>がバックアップの直前に呼ぶ。バックアップの中身は<see cref="BackupTo"/>が保証するので反映できなくてもバックアップは続けてよい。そのため例外を投げずに結果で返す。
    /// 先に<c>journal_mode</c>を調べ、WALのときだけ読み書きで開く。<see cref="OpenReadWrite"/>はWALでないDBもWALに変えてしまうため。
    /// 調べるときは<c>File.OpenRead</c>で先頭のバイトを見るのではなくSQLiteで開く。<c>File.OpenRead</c>はほかのプロセスがDBを開いているだけで共有違反（<c>ERROR_SHARING_VIOLATION</c>）になる。
    /// 古いスナップショットを読んでいる接続があると最後まで反映できない。このときSQLiteはbusyを返す。
    /// </remarks>
    /// <param name="path">対象のDB。なければ何もしない。</param>
    public static WalCheckpointResult Checkpoint(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!File.Exists(path)) return WalCheckpointResult.Skip("無い");

        string? mode;
        try
        {
            mode = ProbeJournalMode(path);
        }
        // 26 = SQLITE_NOTADB。SQLiteのファイルではないので何もしない
        // ほかのエラー（5 = SQLITE_BUSY、6 = SQLITE_LOCKEDなど）はSQLiteのDBがロック中なだけかもしれないので下で失敗として返す
        catch (SqliteException ex) when (ex.SqliteErrorCode == 26)
        {
            return WalCheckpointResult.Skip("sqliteのschemaではありません（" + ex.Message + "）");
        }
        catch (Exception ex) // ロック中・壊れている・権限がないなど
        {
            return WalCheckpointResult.Failed("journal_modeを読めません: " + ex.Message, 0);
        }
        if (mode is null) return WalCheckpointResult.Skip("sqliteのschemaを読めません（sqliteではない可能性）");
        if (!string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
            return WalCheckpointResult.Skip("journal_modeがWALではありません（" + mode + "）");

        var walPath = path + "-wal";
        var before = WalBytes(walPath);
        try
        {
            using var db = OpenReadWrite(path);
            using var cmd = db.Connection.CreateCommand();
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
            using var r = cmd.ExecuteReader();
            long busy = 0, log = -1, checkpointed = -1;
            if (r.Read())
            {
                busy = r.IsDBNull(0) ? 0 : r.GetInt64(0);
                log = r.IsDBNull(1) ? -1 : r.GetInt64(1);
                checkpointed = r.IsDBNull(2) ? -1 : r.GetInt64(2);
            }
            return new WalCheckpointResult(true, busy != 0, before, WalBytes(walPath), log, checkpointed,
                                           null, null);
        }
        catch (Exception ex) // ほかのプロセスがロックを持っているなど
        {
            return WalCheckpointResult.Failed(ex.Message, before);
        }
    }

    private static readonly byte[] SqliteMagic = "SQLite format 3\0"u8.ToArray();

    /// <summary>SQLiteのファイルかどうか。先頭の16バイトだけを見る。読めなければ<c>false</c>。</summary>
    /// <remarks>共有の指定を<c>ReadWrite | Delete</c>にするのは、ほかのプロセスのSQLiteが開いているファイルも読むため。<c>File.OpenRead</c>の指定（<c>Read</c>）では共有違反になる。</remarks>
    public static bool IsSqliteFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                                          FileShare.ReadWrite | FileShare.Delete);
            Span<byte> head = stackalloc byte[SqliteMagic.Length];
            return fs.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length
                && head.SequenceEqual(SqliteMagic);
        }
        catch (Exception) // ファイルがない・権限がないなど
        {
            return false;
        }
    }

    /// <summary>SQLiteのonline backup APIでDBをコピーする。</summary>
    /// <remarks>
    /// <c>File.Copy</c>で<c>.db</c>だけをコピーすると、まだ<c>-wal</c>にしかないコミット済みの行が抜ける。backup APIなら、ほかのプロセスが書いている間でもその時点のコミット済みの行が全部入る。
    /// コピーしたファイルの大きさは、コピー元の<see cref="DatabaseBytes"/>と一致する。
    /// </remarks>
    /// <exception cref="IOException">コピー先が既にある。</exception>
    /// <exception cref="SqliteException">コピー元を開けないか読めない（ロック中など）。</exception>
    public static void BackupTo(string source, string destination)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        if (File.Exists(destination))
            throw new IOException("コピーする先が既にあります: " + destination);
        var src = new SqliteConnectionStringBuilder
        {
            DataSource = source,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false, // OpenReadOnlyと同じ理由
            DefaultTimeout = BusyTimeoutMs / 1000,
        }.ToString();
        var dst = new SqliteConnectionStringBuilder
        {
            DataSource = destination,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            DefaultTimeout = BusyTimeoutMs / 1000,
        }.ToString();
        using var a = new SqliteConnection(src);
        a.Open();
        Exec(a, $"PRAGMA busy_timeout={BusyTimeoutMs}");
        using var b = new SqliteConnection(dst);
        b.Open();
        a.BackupDatabase(b);
    }

    /// <summary>DBの中身の大きさ（ページ数 × ページの大きさ、バイト）。<c>-wal</c>にしかないコミット済みのページも含む。SQLiteのファイルでないか読めなければファイルの大きさ。</summary>
    /// <remarks>バックアップが完全かを大きさで調べるときに使う。<see cref="Checkpoint"/>で反映しきれなかった<c>.db</c>はファイルの大きさが中身より小さく、それと比べると正しいバックアップを断ってしまう。</remarks>
    public static long DatabaseBytes(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var onDisk = new FileInfo(path).Length;
        if (!IsSqliteFile(path)) return onDisk;
        try
        {
            var cs = new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
                DefaultTimeout = BusyTimeoutMs / 1000,
            }.ToString();
            using var conn = new SqliteConnection(cs);
            conn.Open();
            Exec(conn, $"PRAGMA busy_timeout={BusyTimeoutMs}");
            return Scalar(conn, "PRAGMA page_count") * Scalar(conn, "PRAGMA page_size");
        }
        catch (Exception) // ロック中・壊れているなど
        {
            return onDisk;
        }
    }

    private static long Scalar(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    public static void Exec(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public void Exec(string sql) => Exec(_conn, sql);

    /// <summary>開いているDBのファイル名（フォルダは含まない）。出力の見出しに使う。</summary>
    public string FileName()
    {
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "PRAGMA database_list";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r.GetString(1) != "main") continue;
                var file = r.IsDBNull(2) ? "" : r.GetString(2);
                return string.IsNullOrEmpty(file) ? "(memory)" : Path.GetFileName(file);
            }
        }
        catch (SqliteException) // 見出しに出すだけなので止めない
        {
        }
        return "(unknown)";
    }

    /// <summary>表の行数。表がないときなど数えられなければ<c>-1</c>。</summary>
    public long CountRows(string table)
    {
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
            return Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (SqliteException)
        {
            return -1;
        }
    }

    /// <summary>表 → 列名の並び（<c>PRAGMA table_info</c>の順）。</summary>
    public Dictionary<string, List<string>> TableColumns()
    {
        var outMap = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var table in TableNames())
        {
            var cols = new List<string>();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info(\"{table}\")";
            using var r = cmd.ExecuteReader();
            while (r.Read()) cols.Add(r.GetString(1));
            outMap[table] = cols;
        }
        return outMap;
    }

    /// <summary>表の名前（名前順）。SQLiteが作る<c>sqlite_*</c>は含まない。</summary>
    public List<string> TableNames()
    {
        var list = new List<string>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' "
                        + "AND name NOT LIKE 'sqlite_%' ORDER BY name";
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }

    public void Dispose() => _conn.Dispose();
}

/// <summary><see cref="RecordDb.Checkpoint"/>の結果。</summary>
/// <remarks>
/// 次の4つを区別する。
/// 何もしなかった: <paramref name="SkipReason"/>に理由が入る。<paramref name="Ok"/>は真
/// 最後まで反映した: <paramref name="Ok"/>が真、<paramref name="Busy"/>が偽
/// 最後まで反映できなかった: <paramref name="Ok"/>と<paramref name="Busy"/>が真
/// 失敗した: <paramref name="Error"/>に例外の文が入る。<paramref name="Ok"/>は偽、<paramref name="Busy"/>は真
/// </remarks>
/// <param name="BeforeBytes">実行前の<c>-wal</c>の大きさ（バイト）。</param>
/// <param name="AfterBytes">実行後の<c>-wal</c>の大きさ（バイト）。失敗したときは<paramref name="BeforeBytes"/>と同じ。</param>
/// <param name="LogFrames"><c>-wal</c>に残っているフレームの数。最後まで反映すると<c>-wal</c>が空になるので0。実行しなかったか失敗したら-1。</param>
/// <param name="CheckpointedFrames"><paramref name="LogFrames"/>のうち<c>.db</c>に反映済みの数。0と-1の意味は<paramref name="LogFrames"/>と同じ。</param>
public readonly record struct WalCheckpointResult(
    bool Ok, bool Busy, long BeforeBytes, long AfterBytes,
    long LogFrames, long CheckpointedFrames, string? SkipReason, string? Error)
{
    public static WalCheckpointResult Skip(string reason) => new(true, false, 0, 0, -1, -1, reason, null);

    public static WalCheckpointResult Failed(string reason, long before) =>
        new(false, true, before, before, -1, -1, null, reason);

    /// <summary>利用者に見せる1行。</summary>
    public string Describe(string label)
    {
        if (SkipReason is { } why) return "[wal] " + label + ": 何もしていません（" + why + "）";
        var n = System.Globalization.CultureInfo.InvariantCulture;
        // バックアップの中身は欠けない（RecordDb.BackupTo）ので「バックアップが古いかもしれない」とは書かない
        if (!Ok)
            return "注意: " + label + "のWALをDB本体へ反映できませんでした（" + Error + "）。"
                 + "バックアップはbackup APIでコピーするので中身は欠けませんが、-walは畳めていません。";
        var note = "[wal] " + label + ": " + BeforeBytes.ToString(n) + " B → " + AfterBytes.ToString(n)
                 + " B（frame " + CheckpointedFrames.ToString(n) + "/" + LogFrames.ToString(n) + "）";
        return Busy
            ? "注意: " + label + "のWALを完全には切り詰められませんでした（busy）。"
              + "バックアップはbackup APIでコピーするので中身は欠けませんが、-walは畳めていません。 " + note
            : note;
    }
}
