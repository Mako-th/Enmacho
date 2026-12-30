using Microsoft.Data.Sqlite;

namespace TH09.Shell.Data;

/// <summary>本体DB（<c>th09_tracker.sqlite3</c>）を読み取り専用で開く。</summary>
/// <remarks>
/// 本番では起動時に<c>App.axaml.cs</c>が場所を設定する。場所を決めるのは<c>TH09.Settings.Paths</c>。
/// 読み取り専用にする設定は<see cref="TH09.Analysis.AnalysisDb"/>にある。
/// </remarks>
internal static class TrackerDb
{
    /// <summary>本体DBのパス。未設定なら<c>null</c>。</summary>
    /// <remarks>未設定のときに既定の場所を推測しない。違う場所を見て一覧が0件になると、記録がないように見えるため。</remarks>
    public static string? MainDbPath { get; set; }

    /// <summary>本体DBの場所が設定されていて、ファイルもあるか。</summary>
    public static bool MainDbExists
        => !string.IsNullOrEmpty(MainDbPath) && File.Exists(MainDbPath);

    /// <summary>Layer 0のパス。未設定なら<c>null</c>。</summary>
    /// <remarks>本番では起動時に<c>App.axaml.cs</c>が設定する。履歴とリプレイの削除では<c>null</c>なら削除しない。本体DBの記録だけが消えてLayer 0が残るのを防ぐため。</remarks>
    public static string? Layer0DbPath { get; set; }

    /// <summary>本体DBを開く。場所が未設定なら例外を出す。</summary>
    public static TH09.Analysis.AnalysisDb OpenMainDb()
    {
        if (string.IsNullOrEmpty(MainDbPath))
            throw new InvalidOperationException(
                "本体DBの場所が未設定（TrackerDb.MainDbPath）。TH09.Settings.Paths.Default.MainDbを入れる");
        return new TH09.Analysis.AnalysisDb(MainDbPath);
    }

    /// <summary>SQLを実行し、行ごとに<paramref name="onRow"/>を呼ぶ。リーダーを返さないのは、呼び出し元の閉じ忘れを防ぐため。</summary>
    public static void ForEachRow(TH09.Analysis.AnalysisDb db, string sql, Action<SqliteDataReader> onRow)
        => ForEachRow(db, sql, [], onRow);

    /// <summary>引数付きのSQLを実行し、行ごとに<paramref name="onRow"/>を呼ぶ。SQLには<c>$0</c>から順に書く。</summary>
    public static void ForEachRow(TH09.Analysis.AnalysisDb db, string sql, object[] args,
                                  Action<SqliteDataReader> onRow)
    {
        using var cmd = db.Command(sql, args);
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) onRow(reader);
    }

    /// <summary>列の値を読む。NULLなら<c>null</c>。</summary>
    public static long? Int64OrNull(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt64(i);

    /// <inheritdoc cref="Int64OrNull"/>
    public static int? Int32OrNull(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt32(i);

    /// <inheritdoc cref="Int64OrNull"/>
    public static double? DoubleOrNull(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDouble(i);

    /// <inheritdoc cref="Int64OrNull"/>
    public static string? StringOrNull(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}
