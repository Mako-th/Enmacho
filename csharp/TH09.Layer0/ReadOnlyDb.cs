using Microsoft.Data.Sqlite;
using TH09.Layer0.Generated;

namespace TH09.Layer0;

/// <summary>SQLiteのDBを読み取り専用で開く。Layer 0と本体DBを読むだけの処理はこれを使う。</summary>
public static class ReadOnlyDb
{
    public static SqliteConnection Open(string path)
    {
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            // プールに残ると閉じた後もファイルが開いたままになり、新規走査の終わりに改名して入れ替えられない
            Pooling = false,
            // 指定しないとMicrosoft.Data.Sqliteが既定の30秒までロックを待つ
            DefaultTimeout = Layer0Schema.BusyTimeoutMs / 1000,
        };
        var conn = new SqliteConnection(csb.ToString());
        try
        {
            conn.Open();
            using var pragma = conn.CreateCommand();
            // ファイルを読み取り専用で開くのとは別に、この接続で書き込むSQLもエラーにする
            pragma.CommandText = "PRAGMA query_only=1;";
            pragma.ExecuteNonQuery();
            return conn;
        }
        catch
        {
            conn.Dispose();
            throw;
        }
    }
}
