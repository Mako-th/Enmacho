namespace TH09.Record;

/// <summary>リプレイの保存監視（<c>th09_drive --watch</c>）の出力から、リプレイを1本登録したことを示す行を見分ける。</summary>
/// <remarks>
/// 出力するのは<c>TH09.Drive</c>で読むのは<c>TH09.Shell</c>。<c>TH09.Shell</c>は<c>TH09.Drive</c>を参照しないので共通の<c>TH09.Record</c>に置く。
/// 「保留: 」で始まる行は登録できていないので数えない。行の先頭に時刻は付かない。
/// </remarks>
public static class WatchLines
{
    /// <summary>登録できたときの行の先頭。</summary>
    public const string RegisteredPrefix = "登録: ";

    /// <summary>リプレイを1本登録したことを示す行か。</summary>
    public static bool IsRegistered(string? line) =>
        !string.IsNullOrEmpty(line) && line.StartsWith(RegisteredPrefix, StringComparison.Ordinal);
}
