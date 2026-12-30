using System.Text;

namespace TH09.Shell.Data;

/// <summary>本体DBが前に読んだときから変わったかを、DBに接続せずに調べる。履歴の自動更新に使う。</summary>
/// <remarks>
/// 本体と<c>-wal</c>の大きさ・更新日時・先頭のバイトと、<c>-shm</c>の先頭のバイトをつないだ文字列を比べる。<c>-shm</c>の先頭はWALの目次で、コミットのたびに変わる。
/// <c>PRAGMA data_version</c>は使わない。接続を開いたままにする必要があり、新規走査の最後のファイルの入れ替えを妨げるため。
/// 書き込む側が接続を閉じてWALが消えると本体の更新日時でしか違いが分からない。WALを使うと本体の先頭のバイトは書き込みごとに変わらない。
/// 更新日時の刻みは最大約16 msで、その間に2回書かれると同じ値になる。そのため書かれた直後の値は使わない。
/// ファイルは読む間だけ開き、ほかのプロセスの書き込み・削除・改名を妨げない。
/// </remarks>
internal static class HistoryDbStamp
{
    // 本体が更新されてからこの時間がたつまでは値を使わない。更新日時の刻みより十分長く、自動更新の間隔（2秒）より短くする
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(1);

    /// <summary>いまの値。取得できないか本体が書かれた直後なら<c>null</c>。そのとき呼び出し側はDBを読む。</summary>
    public static string? Read(string mainDb)
    {
        try
        {
            var now = DateTime.UtcNow;
            var sb = new StringBuilder(mainDb);
            // 読むのはSQLiteのヘッダーの部分。本体は100バイト、-walは32バイト、-shmは48バイト
            if (Append(sb, mainDb, 100, sizeAndTime: true) is { } written && (now - written).Duration() < Settle)
                return null;
            Append(sb, mainDb + "-wal", 32, sizeAndTime: true);
            // -shmの大きさと更新日時は読むだけの接続でも変わるので使わない
            Append(sb, mainDb + "-shm", 48, sizeAndTime: false);
            return sb.ToString();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>ファイル1つ分の値を足し、更新日時を返す。ファイルがないか<paramref name="sizeAndTime"/>が<c>false</c>なら<c>null</c>。</summary>
    private static DateTime? Append(StringBuilder sb, string path, int head, bool sizeAndTime)
    {
        sb.Append('|');
        if (!File.Exists(path)) return null;
        using var h = File.OpenHandle(path, FileMode.Open, FileAccess.Read,
                                      FileShare.ReadWrite | FileShare.Delete);
        // 開いたファイルから取得する。フォルダの一覧から取ると書き込み中に古い値が返ることがある
        DateTime? written = sizeAndTime ? File.GetLastWriteTimeUtc(h) : null;
        if (written is { } at)
            sb.Append(RandomAccess.GetLength(h)).Append(',').Append(at.Ticks);
        var buf = new byte[head];
        var n = RandomAccess.Read(h, buf, 0);
        sb.Append(',').Append(Convert.ToHexString(buf, 0, n));
        return written;
    }
}
