using Microsoft.Data.Sqlite;
using TH09.Layer0.Generated;

namespace TH09.Layer0;

/// <summary><see cref="Layer0Stamp.Inspect"/>で調べたファイルの状態。</summary>
/// <remarks>印がない、Layer 0ではない、読めない、のどれかで利用者が次にすることが違うので別々の値で返す。</remarks>
/// <param name="FileExists">ファイルがあるか。</param>
/// <param name="Bytes">ファイルの大きさ。なければ0。</param>
/// <param name="Readable">SQLiteのDBとして読めたか。</param>
/// <param name="IsLayer0">Layer 0の表が全部あるか（<see cref="Layer0Schema.Tables"/>）。<c>false</c>なら印を付けない。関係のないファイルに表を足さないため。</param>
/// <param name="Stamped">印の表（<see cref="Layer0Stamp.Table"/>）があるか。</param>
/// <param name="MissingTables">足りない表の名前。</param>
/// <param name="StampRows">印の表の行数。表がなければ0。</param>
/// <param name="Unreadable">読めなかった理由。読めたなら<c>null</c>。</param>
public sealed record Layer0StampState(bool FileExists, long Bytes, bool Readable, bool IsLayer0,
                                      bool Stamped, IReadOnlyList<string> MissingTables,
                                      long StampRows, string? Unreadable)
{
    /// <summary>前の形式の記録か（<see cref="Layer0Format.IsOld"/>）。<c>true</c>のとき<see cref="IsLayer0"/>は<c>false</c>。</summary>
    public bool OldFormat { get; init; }
}

/// <summary>Layer 0の「書き足してよい」の印。<see cref="Layer0Writer"/>は印の表がないファイルには書き足さない。</summary>
/// <remarks>
/// 監視・追加走査・再走査はいまのLayer 0に書き足すので印のないLayer 0には先に印を付ける必要がある。
/// 印を付けても既存の行は変わらない。行を変更・削除するSQLは置かない。
/// バックアップの有無や利用者の了承はこのクラスでは見ない。呼び出し元（<c>TH09.Drive</c>の<c>Layer0StampCommand</c>）が先にチェックする。
/// </remarks>
public static class Layer0Stamp
{
    /// <summary>印の表の名前。</summary>
    public const string Table = "writer_stamp";

    /// <summary>Layer 0を新しく作ったときの<c>state</c>。</summary>
    public const string StateCreated = "created";

    /// <summary>書き足すために開いたときの<c>state</c>。</summary>
    public const string StateOpened = "opened";

    /// <summary>書き終えて閉じたときの<c>state</c>。</summary>
    public const string StateClosed = "closed";

    /// <summary>利用者の操作で印を付けたときの<c>state</c>（<see cref="Press"/>）。書き足しをいつ許可したかを後から調べられる。</summary>
    public const string StatePressed = "stamped";

    /// <summary>印の表を作るSQL。</summary>
    public static readonly string CreateSql =
        "CREATE TABLE " + Table + " ("
        + "seq INTEGER PRIMARY KEY AUTOINCREMENT,"
        + "state TEXT NOT NULL,"
        + "tool TEXT NOT NULL,"
        + "at TEXT NOT NULL)";

    /// <summary>Layer 0ではないので印を付けないときの文。</summary>
    public const string NotLayer0 =
        "これはLayer 0ではありません（Layer 0の表がそろっていません）。"
        + "印を押すのはやめました（関係の無いファイルに表を足しません）。";

    /// <summary>ファイルがないときの文。</summary>
    public const string NoFile = "印を押す相手がありません（ファイルがありません）: ";

    /// <summary>もう印があるときの文。失敗ではない。</summary>
    public const string Already = "もう印があります（何もしていません）: ";

    // ================================================================== 読む

    /// <summary>Layer 0かどうかと印の有無を調べる。読み取り専用で開くので書き込める接続を開く前の検証に使える。</summary>
    /// <remarks>読めないファイルでも例外にせず、理由を<see cref="Layer0StampState.Unreadable"/>に入れて返す。</remarks>
    public static Layer0StampState Inspect(string dbPath)
    {
        ArgumentNullException.ThrowIfNull(dbPath);
        if (!File.Exists(dbPath))
            return new Layer0StampState(false, 0L, false, false, false, Layer0Schema.Tables,
                                        0L, null);
        var bytes = new FileInfo(dbPath).Length;
        try
        {
            using var conn = ReadOnlyDb.Open(dbPath);
            var missing = Layer0Schema.Tables.Where(t => !HasTable(conn, t)).ToArray();
            var stamped = HasTable(conn, Table);
            // 表だけがあって行がない状態を呼び出し元が見分けられるように行数も返す
            var rows = stamped ? Count(conn, "SELECT COUNT(*) FROM " + Table) : 0L;
            return new Layer0StampState(true, bytes, true, missing.Length == 0, stamped,
                                        missing, rows, null) { OldFormat = Layer0Format.IsOld(conn) };
        }
        catch (SqliteException exc) // SQLiteのDBでないか、壊れている
        {
            return new Layer0StampState(true, bytes, false, false, false, Layer0Schema.Tables,
                                        0L, exc.Message);
        }
    }

    // ================================================================== 押す

    /// <summary>印を付ける。印の表を作って1行足す。</summary>
    /// <remarks>
    /// 利用者への確認はしない。Layer 0へ書くことを呼び出し元が先に知らせておく。
    /// 走査からは呼ばない。走査が自分で印を付けると許可していないLayer 0に書き足すのを防げなくなる。
    /// </remarks>
    /// <param name="dbPath">印を付けるLayer 0。</param>
    /// <param name="tool">印を付けたツールの名前。<c>tool</c>列に入る。</param>
    /// <returns>印を付けたかどうか。もう印があれば何もしない。</returns>
    /// <exception cref="InvalidOperationException">ファイルがないか、Layer 0ではない。</exception>
    /// <exception cref="Layer0OldFormatException">前の形式の記録。</exception>
    public static bool Press(string dbPath, string tool)
    {
        ArgumentNullException.ThrowIfNull(dbPath);
        ArgumentNullException.ThrowIfNull(tool);
        var state = Inspect(dbPath);
        if (!state.FileExists) throw new InvalidOperationException(NoFile + dbPath);
        if (state.OldFormat) throw new Layer0OldFormatException(dbPath);
        if (!state.Readable || !state.IsLayer0)
            throw new InvalidOperationException(NotLayer0 + "（" + dbPath + "）");
        if (state.Stamped) return false;

        // ReadWriteCreateにしない。打ち間違えた名前で空のDBを作らないため
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            // プールに残すとファイルが開いたままになり、同じプロセスの中で改名できない
            Pooling = false,
            // busy_timeoutだけではMicrosoft.Data.Sqliteが既定の30秒まで再試行を続ける
            DefaultTimeout = Layer0Schema.BusyTimeoutMs / 1000,
        };
        using var conn = new SqliteConnection(csb.ToString());
        conn.Open();
        Exec(conn, "PRAGMA busy_timeout=" + Layer0Schema.BusyTimeoutMs + ";");
        Create(conn);
        Write(conn, StatePressed, tool);
        return true;
    }

    // ================================================================== 書く側から

    /// <summary>印の表を作る。</summary>
    public static void Create(SqliteConnection conn)
    {
        ArgumentNullException.ThrowIfNull(conn);
        Exec(conn, CreateSql);
    }

    /// <summary>印の表に1行足す。</summary>
    /// <param name="conn">書き込める接続。</param>
    /// <param name="state">何をしたか（<see cref="StateCreated"/>など）。</param>
    /// <param name="tool">書いたツールの名前。</param>
    public static void Write(SqliteConnection conn, string state, string tool)
    {
        ArgumentNullException.ThrowIfNull(conn);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO " + Table + "(state,tool,at) VALUES($s,$t,$a)";
        cmd.Parameters.AddWithValue("$s", state);
        cmd.Parameters.AddWithValue("$t", tool);
        cmd.Parameters.AddWithValue("$a", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        cmd.ExecuteNonQuery();
    }

    public static bool HasTable(SqliteConnection conn, string name)
    {
        ArgumentNullException.ThrowIfNull(conn);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$n";
        cmd.Parameters.AddWithValue("$n", name);
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    // ================================================================== 下回り

    private static long Count(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static void Exec(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
