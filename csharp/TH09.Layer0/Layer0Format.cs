using Microsoft.Data.Sqlite;
using TH09.Layer0.Generated;

namespace TH09.Layer0;

/// <summary>Layer 0の表の形が今のものかを判定する。前の形式は読めず、変換する機能もないので再走査を案内する。</summary>
public static class Layer0Format
{
    /// <summary>前の形式の記録を開いたときに画面へ出す文。</summary>
    public const string OldFormatMessage = "前のバージョンの形式の記録です。再走査が必要です";

    /// <summary>前の形式かどうか。<c>session_ticks</c>はあるのに列の名前の一覧の表がないことで見分ける。Layer 0でないファイルは前の形式とみなさない。</summary>
    public static bool IsOld(SqliteConnection conn) =>
        Layer0Stamp.HasTable(conn, "session_ticks")
        && !Layer0Stamp.HasTable(conn, Layer0Schema.ColumnListTable);

    /// <summary>前の形式なら例外を投げる。<see cref="Layer0Reader"/>を使わずに自分の接続で<c>blob</c>を読む側も最初に呼ぶ。</summary>
    /// <exception cref="Layer0OldFormatException">前の形式の記録。</exception>
    public static void RequireCurrent(SqliteConnection conn)
    {
        if (IsOld(conn)) throw new Layer0OldFormatException(conn.DataSource);
    }
}

/// <summary>前の形式のLayer 0を開いたときの例外。</summary>
public sealed class Layer0OldFormatException(string dbPath)
    : InvalidOperationException(Layer0Format.OldFormatMessage + ": " + dbPath);
