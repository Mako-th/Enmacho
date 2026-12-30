using Microsoft.Data.Sqlite;
using TH09.Layer0;

namespace TH09.Analysis;

/// <summary>解析で読むLayer 0か本体DBを読み取り専用で開き、任意のSQLを実行できるようにする。</summary>
/// <remarks>
/// 前の形式のLayer 0は開くときに例外になる。本体DBには<c>session_ticks</c>がないので例外にならない。
/// 列の値の復号はここではせず、読む側が<c>ColumnCodec.Decode</c>を使う。
/// </remarks>
public sealed class AnalysisDb : IDisposable
{
    private readonly SqliteConnection _conn;

    public string Path { get; }

    public AnalysisDb(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("DBが見つかりません: " + path, path);
        Path = path;
        _conn = ReadOnlyDb.Open(path);
        try
        {
            Layer0Format.RequireCurrent(_conn);
        }
        catch
        {
            _conn.Dispose();
            throw;
        }
    }

    /// <summary>行の<c>columns_id</c>が指す列の名前の一覧。</summary>
    internal ColumnList Columns(long id) => ColumnList.Read(_conn, id);

    public void Dispose() => _conn.Dispose();

    /// <summary>問い合わせを作る。引数は<c>$0</c>, <c>$1</c>, … で参照する。</summary>
    public SqliteCommand Command(string sql, params object[] args)
    {
        var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        for (int i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("$" + i, args[i]);
        return cmd;
    }

    /// <summary>表があるか。Layer 0でないDBも開けるのでLayer 0の表を読む前に確認する。</summary>
    public bool HasTable(string name)
    {
        using var cmd = Command("SELECT 1 FROM sqlite_master WHERE type='table' AND name=$0", name);
        using var r = cmd.ExecuteReader();
        return r.Read();
    }
}
