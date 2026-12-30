namespace TH09.Shell.Data;

/// <summary>画面の状態（被弾窓の設定など）を<c>EnmaCho.ini</c>の<c>[ui.&lt;画面&gt;]</c>に保存し、次に開いたときに戻す。</summary>
/// <remarks>
/// 保存する値は画面の文言ではなく内部の値（「由来」ではなく<c>origin</c>）にする。文言を変えても前回の値を読めるようにするため。
/// 読み書きに失敗しても例外を出さない。前回の状態を忘れるだけで画面は既定値で動く。
/// 読んだ値が今も使えるとは限らない。範囲のチェックは値を受け取るプロパティが行う。
/// 診断が<see cref="AppSettingsSource.ReadFrom"/>で設定ファイルを変えたときはそのファイルを読み書きする。
/// </remarks>
internal static partial class UiSettings
{
    /// <summary>被弾窓の設定が入る節の名前（<c>[ui.hitwindow]</c>）。</summary>
    public const string HitWindowSection = "hitwindow";

    /// <summary>設定ファイルのパス。決められなければ<c>null</c>。</summary>
    public static string? Path_
    {
        get
        {
            try { return OperatingSystem.IsWindows() ? AppSettingsSource.ConfigPath : null; }
            catch { return null; }
        }
    }

    /// <summary>1つの節を読む。読めなければ空。</summary>
    public static Dictionary<string, string> Load(string section)
    {
        var path = Path_;
        return path is null ? new Dictionary<string, string>(StringComparer.Ordinal) : LoadFrom(path, section);
    }

    /// <summary>1つの節を書き、書けたかを返す。ほかの節は変わらない。</summary>
    /// <remarks>診断・自己検査・ベンチでは、設定ファイルを別の場所に変えていなければ書かない。画面を開くだけで利用者の設定が書き換わるのを防ぐため。</remarks>
    public static bool Save(string section, IReadOnlyDictionary<string, string> values)
    {
        if ((TestLaunchGuard.Active || LogSource.SuppressFileWrites) && !AppSettingsSource.HasRedirected)
            return false;
        var path = Path_;
        return path is not null && SaveTo(path, section, values);
    }

    /// <summary>指定した設定ファイルから1つの節を読む。</summary>
    internal static Dictionary<string, string> LoadFrom(string path, string section)
    {
        var outMap = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            if (!OperatingSystem.IsWindows()) return outMap;
            foreach (var kv in TH09.Settings.UiSettingsStore.Load(path, section)) outMap[kv.Key] = kv.Value;
        }
        catch
        {
            // 途中まで読めた値も使わない
            outMap.Clear();
        }
        return outMap;
    }

    /// <summary>指定した設定ファイルに1つの節を書く。</summary>
    internal static bool SaveTo(string path, string section, IReadOnlyDictionary<string, string> values)
    {
        try
        {
            return OperatingSystem.IsWindows() && TH09.Settings.UiSettingsStore.Save(path, section, values).Written;
        }
        catch { return false; }
    }
}
