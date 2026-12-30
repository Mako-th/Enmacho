namespace TH09.Settings;

/// <summary>画面の状態（<c>EnmaCho.ini</c>の<c>[ui.&lt;画面&gt;]</c>）を読み書きする。</summary>
/// <remarks>
/// 鍵は画面のコードが決めるので<see cref="SettingsLayout"/>にはない。
/// <see cref="SettingsSource.Save"/>で変えた行だけを書くので、ほかの画面の節や<c>scan_dirs</c>などの設定は変わらない。
/// </remarks>
public static class UiSettingsStore
{
    /// <summary>画面の節を読む。節がなければ空。</summary>
    public static IReadOnlyDictionary<string, string> Load(string iniPath, string screen)
    {
        ArgumentNullException.ThrowIfNull(iniPath);
        ArgumentException.ThrowIfNullOrEmpty(screen);
        var ui = SettingsSource.Read(iniPath).Value.Ui;
        foreach (var kv in ui)
        {
            if (string.Equals(kv.Key, screen, StringComparison.OrdinalIgnoreCase)) return kv.Value;
        }
        return new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>画面の節の中身を<paramref name="values"/>に差し替える。<paramref name="values"/>にない鍵の行は消す。</summary>
    public static SaveOutcome Save(string iniPath, string screen, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(iniPath);
        ArgumentException.ThrowIfNullOrEmpty(screen);
        ArgumentNullException.ThrowIfNull(values);
        var net = SettingsSource.Read(iniPath).Value;
        var ui = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var kv in net.Ui)
        {
            if (!string.Equals(kv.Key, screen, StringComparison.OrdinalIgnoreCase)) ui[kv.Key] = kv.Value;
        }
        ui[screen] = new Dictionary<string, string>(values, StringComparer.Ordinal);
        return SettingsSource.Save(iniPath, net, net with { Ui = ui });
    }
}
