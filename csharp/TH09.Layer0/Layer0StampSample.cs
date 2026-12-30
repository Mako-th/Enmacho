using Microsoft.Data.Sqlite;
using TH09.Layer0.Generated;

namespace TH09.Layer0;

/// <summary>印（<see cref="Layer0Stamp"/>）の検査に使うLayer 0を作って読む。本番の処理からは呼ばない。</summary>
/// <remarks>
/// <see cref="Layer0Writer"/>は新しく作るときに必ず印を付けるので書いた後に印の表を消して「印のないLayer 0」を作る。表を消すSQLは本番のクラスには置かない。
/// 呼び出し元は<c>TH09.Drive</c>の診断。<c>TH09.Drive</c>に生のSQLがあると検査が落ちるのでこのアセンブリに置く。
/// </remarks>
public static class Layer0StampSample
{
    /// <summary>印のないLayer 0を1本作る。</summary>
    /// <remarks>行も入れる。行がなければ印を付けても既存の行が変わらないことを検証できないため。</remarks>
    /// <param name="options">書き込みの設定。<see cref="Layer0OpenMode.Create"/>で渡す。</param>
    /// <param name="sessions">書くマッチの<c>session_id</c>とtick数。番号とtick数は違う値にする。同じ値だと取り違えに気づけない。</param>
    public static void BuildUnstamped(Layer0Writer.Options options,
                                      IReadOnlyList<(long Session, int Ticks)> sessions)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(sessions);
        var words = new uint[options.Fields.Max(f => f.WordIndex) + 1];
        using (var writer = Layer0Writer.Open(options))
        {
            foreach (var (session, ticks) in sessions)
            {
                writer.BeginSession(session);
                for (var t = 0; t < ticks; t++)
                {
                    // 列とtickとマッチで値を変える。同じ値が並ぶと取り違えに気づけない
                    for (var i = 0; i < words.Length; i++)
                        words[i] = (uint)(i * 7 + t * 13 + session);
                    writer.Add([(uint[])words.Clone()]);
                }
                writer.EndSession();
            }
        }
        // 新しく作ったときに付いた印を消す
        using var conn = OpenReadWrite(options.DbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DROP TABLE IF EXISTS " + Layer0Stamp.Table;
        cmd.ExecuteNonQuery();
    }

    /// <summary><c>session_ticks</c>の行を1行ずつ文字列にして返す。印を付ける前と後で比べるのに使う。</summary>
    /// <remarks>
    /// <c>blob</c>は長さと先頭の32バイトを入れる。長さだけでは中身が入れ替わっても気づけない。
    /// ファイルがないかLayer 0でなければ0行を返す。0行どうしの一致は比べられていないだけなので合格にしない。
    /// </remarks>
    public static List<string> SegmentDigest(string dbPath)
    {
        ArgumentNullException.ThrowIfNull(dbPath);
        var rows = new List<string>();
        if (!File.Exists(dbPath)) return rows;
        try
        {
            using var conn = OpenReadOnly(dbPath);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT session_id,segment_no,tick_count,encoding,"
                              + "length(blob),hex(substr(blob,1,32)) FROM session_ticks "
                              + "ORDER BY session_id,segment_no";
            using var read = cmd.ExecuteReader();
            while (read.Read())
            {
                var cells = new string[read.FieldCount];
                for (var i = 0; i < read.FieldCount; i++)
                    cells[i] = read.GetValue(i).ToString() ?? "";
                rows.Add(string.Join("|", cells));
            }
        }
        catch (SqliteException) // Layer 0ではない
        {
        }
        return rows;
    }

    // ================================================================== 下回り

    private static SqliteConnection OpenReadWrite(string path)
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            // プールに残すとファイルが開いたままになり、同じプロセスの中で改名できない
            Pooling = false,
            DefaultTimeout = Layer0Schema.BusyTimeoutMs / 1000,
        }.ToString());
        conn.Open();
        return conn;
    }

    private static SqliteConnection OpenReadOnly(string path)
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            DefaultTimeout = Layer0Schema.BusyTimeoutMs / 1000,
        }.ToString());
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA query_only=1;";
        cmd.ExecuteNonQuery();
        return conn;
    }
}
