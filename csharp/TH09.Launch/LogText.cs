using System.Text;
using System.Text.RegularExpressions;

namespace TH09.Launch;

/// <summary>ログのファイルに追記する。書く前にWindowsのユーザー名を隠す。</summary>
/// <remarks>利用者が<c>data\logs</c>をそのまま人に送れるようにするため。画面に出す文字には使わない。本体と更新用のexeの両方が使う。</remarks>
public static class LogText
{
    /// <summary>ユーザーのフォルダのパスの代わりに書く文字。</summary>
    public const string HiddenProfile = "%USERPROFILE%";

    /// <summary>ほかのユーザーのフォルダや8.3形式の短い名前など、<see cref="HiddenProfile"/>に置き換わらなかったユーザー名の代わりに書く文字。</summary>
    public const string HiddenName = "***";

    /// <summary>追記するログの大きさの上限。超えていれば次に書く前にファイルを消す。</summary>
    public const long MaxAppendBytes = 1024 * 1024;

    private static readonly string Profile
        = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\', '/');

    // Usersの次のフォルダ名（ユーザー名）。Publicは除く。区切りの文字は/でもよく、2つ重なっていてもよい
    private static readonly Regex AnyUser = new(
        @"([A-Za-z]:[\\/]{1,2}Users[\\/]{1,2})(?!Public[\\/])[^\\/:*?""<>|\r\n]+(?=[\\/])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>パスの中のWindowsのユーザー名を伏せる。</summary>
    public static string HideUserName(string text) => HideUserName(text, Profile);

    /// <summary>ユーザーのフォルダを<paramref name="profile"/>で指定する。検査で使う。</summary>
    public static string HideUserName(string text, string profile)
    {
        // ドライブの直下（C:\）だと関係のないパスまで置き換わる
        if (profile.Length > 3)
        {
            text = text.Replace(profile, HiddenProfile, StringComparison.OrdinalIgnoreCase);
            text = text.Replace(profile.Replace('\\', '/'), HiddenProfile, StringComparison.OrdinalIgnoreCase);
        }
        return AnyUser.Replace(text, "$1" + HiddenName);
    }

    /// <summary>ユーザー名を隠して追記する。フォルダがなければ作る。書けなければ例外を出す。</summary>
    public static void Append(string path, string text)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
        if (File.Exists(path) && new FileInfo(path).Length > MaxAppendBytes) File.Delete(path);
        File.AppendAllText(path, HideUserName(text), new UTF8Encoding(false));
    }
}
