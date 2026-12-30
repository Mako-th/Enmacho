namespace TH09.Launch;

/// <summary>アプリのファイルを入れ替える更新用のexe（<c>TH09.Update</c>）。ファイル名の作り方は<see cref="DriveExecutable"/>と同じ。</summary>
internal static partial class UpdaterExecutable
{
    internal static string FileName => GeneratedFileName;

    internal static string Path => System.IO.Path.Combine(AppContext.BaseDirectory, FileName);
}

/// <summary>更新の後に開き直す本体のexe。</summary>
internal static partial class ShellExecutable
{
    internal static string FileName => GeneratedFileName;
}

/// <summary>更新用のexeに渡す値。</summary>
/// <param name="DestinationDirectory">入れ替えるフォルダ（本体のexeがあるフォルダ）。</param>
/// <param name="ZipUrl">ダウンロードするzipのURL。Releasesの決まった場所かを更新用のexeが検証する。</param>
/// <param name="ManifestUrl">署名付きの目録のURL。<paramref name="ZipUrl"/>と同じように検証する。zipの名前・大きさ・SHA-256・バージョンは更新用のexeが署名を検証した目録から読むので渡さない。</param>
/// <param name="ShellExePath">更新の後に開き直す本体のexe。</param>
public sealed record UpdaterRequest(string DestinationDirectory, string ZipUrl, string ManifestUrl, string ShellExePath);

/// <summary>更新用のexeを起動するたびに<c>%TEMP%</c>の下にできるコピーのフォルダを片付ける。</summary>
public static class UpdaterRuns
{
    /// <summary>コピーのフォルダの名前の先頭。片付けではこの名前で始まるフォルダだけを消す。</summary>
    public const string RunDirPrefix = "EnmaCho_update_run_";

    /// <summary><paramref name="tempRoot"/>の直下にあるコピーのフォルダのうち<paramref name="minAge"/>より古いものを消し、消した数を返す。</summary>
    /// <remarks>使用中などで消せないフォルダは<paramref name="log"/>に書いて飛ばす。例外は出さない。</remarks>
    public static int Clean(string tempRoot, TimeSpan minAge, Action<string> log)
    {
        int removed = 0;
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(tempRoot, RunDirPrefix + "*", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(dir) < minAge) continue;
                    Directory.Delete(dir, recursive: true);
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log("入れ替え役の古いコピーを消せませんでした: " + dir + "（" + ex.Message + "）");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log("入れ替え役の古いコピーを探せませんでした: " + ex.Message);
        }
        return removed;
    }
}
