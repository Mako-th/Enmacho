namespace TH09.Settings;

/// <summary><see cref="SettingsUpgrade.Run"/>の結果。</summary>
/// <param name="Ok">成功したかどうか。直す所がなかったときも<c>true</c>。</param>
/// <param name="Changed">iniを書き換えたか。</param>
/// <param name="Added">足した鍵の名前。</param>
/// <param name="Rewritten">今の既定値に書き換えた鍵の名前・前の値・今の値。</param>
/// <param name="Error">読めなかったか書けなかった理由。</param>
public sealed record SettingsUpgradeResult(bool Ok, bool Changed, IReadOnlyList<string> Added,
                                           IReadOnlyList<(string Key, string From, string To)> Rewritten, string? Error);

/// <summary>アプリを更新した後に、前からあるiniを今のバージョンの鍵と既定値に合わせる。</summary>
/// <remarks>
/// 1. iniにない鍵の行を説明文付きで足す
/// 2. 値が過去の既定値（<see cref="SettingsKey.OldDefaults"/>）と同じ鍵を今の既定値に書き換える
/// 利用者がわざと過去の既定値と同じ値を選んでいても2で書き換わる。これは承知の上の動作。
/// 先にロックなしで調べ、直す所があるときだけロックを取って読み直してから書く。直す所がない起動ではロックも取らない。
/// 自動で動くのは<see cref="Paths.Default"/>がexeのフォルダを使うときだけ。リポジトリにあるiniは<c>--settings-upgrade</c>を使って手動で直す。
/// </remarks>
public static class SettingsUpgrade
{
    private static IReadOnlyList<LayoutNote> _notes = [];

    /// <summary>このプロセスの起動時に行った処理の記録。</summary>
    public static IReadOnlyList<LayoutNote> Notes => _notes;

    /// <summary>起動時に1回呼ぶ。失敗しても今のiniで動けるので例外は外に出さない。</summary>
    internal static void UpgradeAtStartup(string iniPath)
    {
        try
        {
            _notes = ToNotes(Run(iniPath, SettingsLayout.Keys, SettingsBuildInfo.IsDistribution));
        }
        catch (Exception e) // 起動は止めない
        {
            _notes = [new LayoutNote(true, "設定のiniの鍵の補完に失敗しました（現在のiniをそのまま使用します）: " + e.Message)];
        }
    }

    /// <summary>iniを調べて直す。<paramref name="keys"/>と<paramref name="isDistribution"/>は検査で差し替えられるように引数にしている。</summary>
    public static SettingsUpgradeResult Run(string iniPath, IReadOnlyList<SettingsKey> keys, bool isDistribution,
                                              TimeSpan? lockWait = null)
    {
        var none = new SettingsUpgradeResult(true, false, [], [], null);
        if (!File.Exists(iniPath)) return none;

        var peek = SettingsFile.Read(iniPath);
        if (peek.Doc is null) return Failed(peek.Error ?? "読み込めません");
        var added = new List<string>();
        var rewritten = new List<(string, string, string)>();
        var trial = Edit(peek.Doc, keys, isDistribution, added, rewritten);
        if (trial is not null) return Failed(trial);
        if (added.Count == 0 && rewritten.Count == 0) return none;

        var r = SettingsFile.Rewrite(iniPath, doc =>
        {
            // 調べた後にほかのプロセスが書き換えた可能性があるので数え直す
            added.Clear();
            rewritten.Clear();
            return Edit(doc, keys, isDistribution, added, rewritten);
        }, lockWait);
        if (!r.Ok) return Failed(r.Error ?? "書き込めません");
        return new SettingsUpgradeResult(true, r.Changed, r.Changed ? [.. added] : [], r.Changed ? [.. rewritten] : [], null);
    }

    private static SettingsUpgradeResult Failed(string why) => new(false, false, [], [], why);

    /// <summary>文書に鍵を足し、既定値を書き換える。書けない形があれば理由を返す。理由を返したときの文書は途中まで変わっているのでファイルに書かない。</summary>
    private static string? Edit(IniDocument doc, IReadOnlyList<SettingsKey> keys, bool isDistribution,
                                List<string> added, List<(string, string, string)> rewritten)
    {
        foreach (var k in keys)
        {
            // 行がないのが既定なので足す行がない
            if (k.Kind is SettingsKind.OrderMap or SettingsKind.TargetTable or SettingsKind.ExcludedTable) continue;
            var now = k.DefaultFor(isDistribution);

            if (doc.TryGet(k.Section, k.Name, out var current))
            {
                if (!string.Equals(current, now, StringComparison.Ordinal)
                    && k.OldDefaults.Contains(current, StringComparer.Ordinal))
                {
                    var applied = doc.Apply([IniEdit.Set(k.Section, k.Name, now)]);
                    if (applied.Error is not null) return k.Name + ": " + applied.Error;
                    rewritten.Add((k.Name, current, now));
                }
                continue;
            }
            // 1要素1行（鍵.1 = a）で書かれた一覧には「鍵 = 」の行がない
            if (k.Kind == SettingsKind.List && HasNumberedRows(doc, k)) continue;
            if (doc.TryAddDocumented(k.Section, k.Name, now, k.Doc.Split('\n'), out var error)) added.Add(k.Name);
            else if (error is not null) return k.Name + ": " + error;
        }
        return null;
    }

    private static bool HasNumberedRows(IniDocument doc, SettingsKey k) =>
        doc.Entries().Any(e => string.Equals(e.Section, k.Section, StringComparison.OrdinalIgnoreCase)
                               && e.Key.StartsWith(k.Name + ".", StringComparison.OrdinalIgnoreCase)
                               && e.Key.Length > k.Name.Length + 1
                               && e.Key.Skip(k.Name.Length + 1).All(char.IsAsciiDigit));

    /// <summary>結果をログに出す文にする。直せなかったときだけ警告にする。</summary>
    public static List<LayoutNote> ToNotes(SettingsUpgradeResult r)
    {
        var notes = new List<LayoutNote>();
        if (!r.Ok)
        {
            notes.Add(new LayoutNote(true, "設定の" + Paths.SettingsFileName + "の鍵を補完できませんでした（次回の起動時に再度実行します）: " + r.Error));
            return notes;
        }
        if (r.Added.Count > 0)
            notes.Add(new LayoutNote(false, "設定の" + Paths.SettingsFileName + "に、新しい鍵の行を" + r.Added.Count + "件追加しました（"
                                            + string.Join(", ", r.Added) + "）"));
        if (r.Rewritten.Count > 0)
            notes.Add(new LayoutNote(false, "設定の" + Paths.SettingsFileName + "の値を、過去の既定から今の既定へ" + r.Rewritten.Count
                                            + "件書き換えました（" + string.Join(", ", r.Rewritten.Select(w => w.Key + ": " + w.From + " → " + w.To)) + "）"));
        return notes;
    }
}
