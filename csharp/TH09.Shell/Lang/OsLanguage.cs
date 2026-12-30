using System.Runtime.InteropServices;

namespace TH09.Shell;

/// <summary>OSの表示言語から画面の言語を決める。</summary>
/// <remarks>
/// このアプリは<c>InvariantGlobalization=true</c>なので<c>CultureInfo</c>ではOSの言語が分からない。Win32の関数で読む。
/// 判定（<see cref="Of"/>）と読み取り（<see cref="ReadLangId"/>）を分けるのは、OSの言語を変えずにいろいろな言語IDを検査できるようにするため。
/// </remarks>
internal static class OsLanguage
{
    /// <summary>主言語が日本語であることを示す値（winnt.hの<c>LANG_JAPANESE</c> = 0x11）。</summary>
    public const int PrimaryJapanese = 0x11;

    // 言語ID（LANGID）は下位10bitが主言語、上位6bitが副言語
    private const int PrimaryMask = 0x3FF;

    private static int _reads;

    /// <summary>OSの言語を読んだ回数。診断の起動でOSの言語を読んでいないことを検査するために数える。</summary>
    public static int Reads => _reads;

    /// <summary>言語ID（LANGID）から画面の言語を決める。主言語が日本語なら日本語、それ以外は英語。</summary>
    public static Lang Of(int langId) => (langId & PrimaryMask) == PrimaryJapanese ? Lang.Ja : Lang.En;

    /// <summary>利用者のOSの表示言語の言語IDを読む。</summary>
    public static int ReadLangId()
    {
        _reads++;
        return GetUserDefaultUILanguage();
    }

    // [LibraryImport]はAllowUnsafeBlocksが必要なので[DllImport]を使う。引数なしでushortを返すだけなのでマーシャリングも要らない
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern ushort GetUserDefaultUILanguage();
}
