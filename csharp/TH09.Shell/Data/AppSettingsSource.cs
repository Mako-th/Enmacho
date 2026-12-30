using System.Runtime.Versioning;
using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>起動中のアプリが使う設定（<c>EnmaCho.ini</c>の値）。</summary>
/// <remarks>
/// 設定ファイルは最初に使うときに1回だけ読み、すべての画面が同じ値を使う。画面ごとに<see cref="ConfigStore.Load"/>を呼ぶと画面によって違う設定で動くことがある。
/// 保存に成功したら<see cref="Adopt"/>で値を差し替える。作成済みの画面（統計の区分、tickフックの初期値）には反映されないので設定画面がそのことを表示する。
/// 診断では<see cref="ReadFrom"/>で読むファイルを差し替える。利用者の設定を読むと検査の結果が変わってしまうため。
/// </remarks>
// TH09.RecordがWindows専用と宣言されているのでこのクラスも宣言する（CA1416）
[SupportedOSPlatform("windows")]
internal static class AppSettingsSource
{
    private static AppSettings? loaded;
    private static string? readFrom;

    /// <summary>読む設定ファイルを差し替える。診断で使う。次に<see cref="Current"/>を読むときに読み直す。</summary>
    /// <remarks>存在しないパスでもよい。そのときは既定値で動き、理由が<see cref="AppSettings.Notes"/>に残る。</remarks>
    public static void ReadFrom(string configPath)
    {
        readFrom = configPath;
        loaded = null;
    }

    /// <summary>指定したフォルダの<c>EnmaCho.ini</c>を読むように差し替える（<c>--config</c>）。</summary>
    public static void ReadFromFolder(string folder)
        => ReadFrom(Path.Combine(folder, Paths.SettingsFileName));

    /// <summary>読み書きする設定ファイルのパス。Windows以外では存在しない名前になり既定値で動く。</summary>
    public static string ConfigPath
        => readFrom ?? (OperatingSystem.IsWindows() ? Paths.Default.ConfigPath : NoConfigName);

    /// <summary>いま使っている設定。</summary>
    public static AppSettings Current => loaded ??= ConfigStore.Load(ConfigPath);

    /// <summary>保存に成功した設定をいま使う設定にする。</summary>
    public static void Adopt(AppSettings settings) => loaded = settings;

    /// <summary>読む設定ファイルが差し替えられているかどうか。</summary>
    /// <remarks>
    /// 診断・自己検査・ベンチでは必ず<see cref="ReadFrom"/>を呼ぶ決まりなので差し替えられていなければ呼び忘れている。設定を保存する処理はこの値を見て、本物の設定ファイルに書くのを断る。
    /// パスの文字で比べると大文字と小文字、末尾の区切り、シンボリックリンクの違いで判定を誤ることがある。
    /// </remarks>
    public static bool HasRedirected => readFrom is not null;

    // Windows以外で使うパス。どのファイルも開かないように存在しない名前にする
    private const string NoConfigName = "th09_config_unavailable.json";
}
