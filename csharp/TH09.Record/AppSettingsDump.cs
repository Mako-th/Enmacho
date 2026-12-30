using System.Globalization;

namespace TH09.Record;

/// <summary>設定ファイルを読み書きして結果をタブ区切りで出す検査用のコマンド。</summary>
/// <remarks>
/// 設定画面と同じ<see cref="ConfigStore"/>を呼ぶ。
/// 本物の記録や設定がある場所は読むだけの<c>--dump-settings</c>でも断る（<see cref="RealDbGuard.IsRealPlace"/>）。渡す場所を間違えると利用者の設定を書き換えてしまうため。
/// </remarks>
public static class AppSettingsDump
{
    public const string DumpFlag = "--dump-settings";

    public const string WriteFlag = "--write-settings";

    /// <summary>値に名前の並びを書くときの区切り。TargetとWRの表では行の区切り。</summary>
    public const char ListSeparator = '|';

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>設定を読んで出す。</summary>
    /// <returns>0 = 読んだ、3 = 本物の場所なので断った。</returns>
    public static int Dump(TextWriter w, string path)
    {
        ArgumentNullException.ThrowIfNull(w);
        if (Refuse(path)) return 3;
        Facts(w, path);
        Rows(w, ConfigStore.Load(path));
        return 0;
    }

    /// <summary>設定を読み、指定された鍵の値を変えて保存する。</summary>
    /// <param name="path">検査用の設定ファイル。</param>
    /// <param name="assignments"><c>&lt;鍵&gt;=&lt;値&gt;</c>の並び。</param>
    /// <returns>
    /// 0 = 保存した
    /// 1 = 引数の書き方が違う
    /// 3 = 本物の場所なので断った
    /// 4 = 保存できなかった（理由は<c>reason</c>の行に出す）
    /// </returns>
    public static int Write(TextWriter w, string path, IReadOnlyList<string> assignments)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(assignments);
        if (Refuse(path)) return 3;
        var settings = ConfigStore.Load(path);
        foreach (var one in assignments)
        {
            var i = one.IndexOf('=', StringComparison.Ordinal);
            if (i <= 0)
            {
                Console.Error.WriteLine("<鍵>=<値> の形で指してください: " + one);
                return 1;
            }
            if (!Apply(ref settings, one[..i], one[(i + 1)..], out var why))
            {
                Console.Error.WriteLine(why);
                return 1;
            }
        }
        var outcome = ConfigStore.Save(path, settings);
        Facts(w, path);
        Row(w, "fact", "written", outcome.Written ? "1" : "0");
        Row(w, "fact", "created", outcome.Created ? "1" : "0");
        Row(w, "fact", "reason", outcome.Reason ?? "");
        // 保存した後の値を読み直して出す
        Rows(w, ConfigStore.Load(path));
        return outcome.Written ? 0 : 4;
    }

    /// <summary>本物の記録や設定がある場所なら断る。断る理由は標準エラーに出す。</summary>
    /// <returns>断ったかどうか。</returns>
    private static bool Refuse(string path)
    {
        if (!RealDbGuard.IsRealPlace(path)) return false;
        Console.Error.WriteLine(
            "本物の記録や設定がある場所は受け付けません（合成の設定を渡してください）: " + path);
        return true;
    }

    private static void Facts(TextWriter w, string path)
    {
        Row(w, "fact", "config", Path.GetFullPath(path));
        Row(w, "fact", "exists", File.Exists(path) ? "1" : "0");
        // 断る場所が正しいかを検査が調べられるように本物の場所も出す
        Row(w, "fact", "real_config", Paths.Default.ConfigPath);
    }

    private static void Rows(TextWriter w, AppSettings s)
    {
        Row(w, "set", Paths.RecordReplayPlaybackKey, Flag01(s.RecordReplayPlayback));
        Row(w, "set", ConfigStore.HistoryRetentionAbortedKey, Num(s.HistoryRetentionAborted));
        Row(w, "set", ConfigStore.HistoryRetentionCompletedKey, Num(s.HistoryRetentionCompleted));
        Row(w, "set", ConfigStore.HitWindowsKey, Flag01(s.HitWindows));
        Row(w, "set", ConfigStore.HitWindowBeforeKey, Num(s.HitWindowBefore));
        Row(w, "set", ConfigStore.HitWindowAfterKey, Num(s.HitWindowAfter));
        foreach (var name in CaptureScope.All)
        {
            Row(w, "set", ConfigStore.HitWindowScopesKey + "." + name,
                Flag01(s.HitWindowScopes[name]));
        }
        Row(w, "set", ConfigStore.HitWindowQuickKey, Flag01(s.HitWindowQuick));
        Row(w, "set", ConfigStore.AutoMonitorOnGameKey, Flag01(s.AutoMonitorOnGame));
        Row(w, "set", ConfigStore.WatchReplaysWithMonitorKey,
            Flag01(s.WatchReplaysWithMonitor));
        Row(w, "set", ConfigStore.BackupKeepOneKey, Flag01(s.BackupKeepOne));
        List(w, ConfigStore.StatsHiddenItemsKey, s.StatsHiddenItems);
        // 統計の区切り線も「区切り:名前」という1つの項目として並びに入っている
        Map(w, ConfigStore.StatsColumnOrderKey, s.StatsColumnOrder);
        Map(w, ConfigStore.StatsHiddenColumnsKey, s.StatsHiddenColumns);
        List(w, ConfigStore.StreamPanelHiddenItemsKey, s.StreamPanelHiddenItems);
        List(w, ConfigStore.PlayTabHiddenItemsKey, s.PlayTabHiddenItems);
        // 値は内部の単位のまま出す。Matchはフレーム（設定ファイルでは秒）
        Targets(w, StreamTargets.Key, s.StreamTargets);
        Row(w, "set", ConfigStore.AutoImportOnStartKey, Flag01(s.AutoImportOnStart));
        List(w, Paths.OwnPlayerNamesKey, s.OwnPlayerNames);
        List(w, ConfigStore.ScanDirsKey, s.ScanDirs);
        Row(w, "set", ConfigStore.ScanNoRecurseKey, Flag01(s.ScanNoRecurse));
        List(w, ConfigStore.OwnReplayDirsKey, s.OwnReplayDirs);
        Row(w, "set", Paths.OwnNameIgnoreCaseKey, Flag01(s.OwnNameIgnoreCase));
        Row(w, "set", ConfigStore.UiLangKey, s.UiLang);
        Row(w, "set", ConfigStore.LogDetailKey, Flag01(s.LogDetail));
        Row(w, "set", ConfigStore.ScanIncludeHiganKey, Flag01(s.ScanIncludeHigan));
        Row(w, "set", ConfigStore.ScanIncludeThpracKey, Flag01(s.ScanIncludeThprac));
        Row(w, "set", ConfigStore.ScanSaveDataBackupKey, Flag01(s.ScanSaveDataBackup));
        Row(w, "set", ConfigStore.ScanSkipUnrepairedHiganKey, Flag01(s.ScanSkipUnrepairedHigan));
        Row(w, "set", ConfigStore.ScanNoDrawKey, Flag01(s.ScanNoDraw));
        Row(w, "set", ConfigStore.ScanFpsKey, Num(s.ScanFps));
        Row(w, "set", ConfigStore.ScanFpsNoDrawKey, Num(s.ScanFpsNoDraw));
        Row(w, "set", ConfigStore.RecordResearchWordsKey, Flag01(s.RecordResearchWords));
        // 既定値は配布版と開発者版で違う。1つのビルドで両方を検査できるように両方の値を出す
        Row(w, "fact", "record-research-words-default", Flag01(ConfigStore.RecordResearchWordsDefault));
        Row(w, "fact", "record-research-words-default-for-distribution", Flag01(ConfigStore.RecordResearchWordsDefaultFor(true)));
        Row(w, "fact", "record-research-words-default-for-dev", Flag01(ConfigStore.RecordResearchWordsDefaultFor(false)));
        Row(w, "fact", "record-research-words-names", Num(ResearchWords.Names.Count));
        Row(w, "set", ExcludedReplays.Key + ".count", Num(s.ExcludedReplays.Count));
        for (var i = 0; i < s.ExcludedReplays.Count; i++)
        {
            var e = s.ExcludedReplays[i];
            Row(w, "excluded", Num(i), e.Sha256, e.Path, e.ExcludedAt);
        }
        Row(w, "fact", "notes", Num(s.Notes.Count));
        // Textは日本語の画面に出す文。Form・Used・Altは英語の画面が文を組み立てる材料
        foreach (var note in s.Notes)
            Row(w, "note", note.Key, note.Kind, note.Text, note.Form ?? "", note.Used ?? "", note.Alt ?? "");
    }

    /// <summary>名前の並びを出す。0件と出し忘れを区別できるように件数も出す。</summary>
    private static void List(TextWriter w, string key, IReadOnlyList<string> items)
    {
        Row(w, "set", key + ".count", Num(items.Count));
        for (var i = 0; i < items.Count; i++) Row(w, "set", key + "." + Num(i), items[i]);
    }

    /// <summary>ページと節ごとの名前の並びを出す。節の数も出す。</summary>
    private static void Map(TextWriter w, string key, StatsOrderMap map)
    {
        var sections = 0;
        foreach (var _ in map.All()) sections++;
        Row(w, "set", key + ".sections", Num(sections));
        foreach (var (page, section, items) in map.All())
            List(w, key + "." + page + "." + section, items);
    }

    /// <summary>TargetとWRの表を出す。</summary>
    /// <remarks>保存するときと同じ<see cref="StreamTargets.Normalize"/>を通し、設定ファイルの行と同じ順にする。未入力の値は<c>0</c>ではなく空文字で出す。</remarks>
    private static void Targets(TextWriter w, string key, IReadOnlyList<StreamTargetEntry> entries)
    {
        var rows = StreamTargets.Normalize(entries);
        Row(w, "set", key + ".count", Num(rows.Count));
        for (var i = 0; i < rows.Count; i++)
        {
            var e = rows[i];
            Row(w, "target", Num(i), Long(e.Mode), Long(e.Difficulty), Long(e.Character),
                Opt(e.Stage), Opt(e.Round), Opt(e.Target), Opt(e.Wr), Opt(e.ClearBonus));
        }
    }

    /// <summary>鍵1つの値を変える。変えられなければ<paramref name="why"/>に理由を入れる。</summary>
    /// <returns>変えられたかどうか。</returns>
    private static bool Apply(ref AppSettings s, string key, string value, out string why)
    {
        why = "";
        // 遊び方はhit_window_scopes.<遊び方>=1の形で1つずつ指定する
        if (key.StartsWith(ConfigStore.HitWindowScopesKey + ".", StringComparison.Ordinal))
        {
            var word = key[(ConfigStore.HitWindowScopesKey.Length + 1)..];
            if (!CaptureScope.All.Contains(word, StringComparer.Ordinal))
            {
                why = "遊び方の語は" + string.Join(" / ", CaptureScope.All) + "だけです: " + word;
                return false;
            }
            if (Flag(value) is not bool on) { why = Why(key, value); return false; }
            var scopes = new Dictionary<string, bool>(s.HitWindowScopes, StringComparer.Ordinal)
            {
                [word] = on,
            };
            s = s with { HitWindowScopes = scopes };
            return true;
        }
        // 統計の並びはstats_column_order.<ページ>.<節>=A|Bの形で1つの節ずつ指定する
        if (StatsMapKey(key) is string mapKey)
        {
            var rest = key[(mapKey.Length + 1)..];
            var dot = rest.IndexOf('.', StringComparison.Ordinal);
            if (dot <= 0 || dot == rest.Length - 1)
            {
                why = "ページと節を指してください（" + mapKey + ".<ページ>.<節>）: " + key;
                return false;
            }
            var pageName = rest[..dot];
            var sectionName = rest[(dot + 1)..];
            var words = Words(value);
            s = mapKey == ConfigStore.StatsColumnOrderKey
                ? s with { StatsColumnOrder = s.StatsColumnOrder.With(pageName, sectionName, words) }
                : s with { StatsHiddenColumns = s.StatsHiddenColumns.With(pageName, sectionName, words) };
            return true;
        }
        switch (key)
        {
            case Paths.RecordReplayPlaybackKey when Flag(value) is bool v:
                s = s with { RecordReplayPlayback = v }; return true;
            case ConfigStore.HistoryRetentionAbortedKey when Number(value) is int v:
                s = s with { HistoryRetentionAborted = v }; return true;
            case ConfigStore.HistoryRetentionCompletedKey when Number(value) is int v:
                s = s with { HistoryRetentionCompleted = v }; return true;
            case ConfigStore.HitWindowsKey when Flag(value) is bool v:
                s = s with { HitWindows = v }; return true;
            case ConfigStore.HitWindowBeforeKey when Number(value) is int v:
                s = s with { HitWindowBefore = v }; return true;
            case ConfigStore.HitWindowAfterKey when Number(value) is int v:
                s = s with { HitWindowAfter = v }; return true;
            case ConfigStore.HitWindowQuickKey when Flag(value) is bool v:
                s = s with { HitWindowQuick = v }; return true;
            case ConfigStore.AutoMonitorOnGameKey when Flag(value) is bool v:
                s = s with { AutoMonitorOnGame = v }; return true;
            case ConfigStore.WatchReplaysWithMonitorKey when Flag(value) is bool v:
                s = s with { WatchReplaysWithMonitor = v }; return true;
            case ConfigStore.BackupKeepOneKey when Flag(value) is bool v:
                s = s with { BackupKeepOne = v }; return true;
            case ConfigStore.AutoImportOnStartKey when Flag(value) is bool v:
                s = s with { AutoImportOnStart = v }; return true;
            case ConfigStore.LogDetailKey when Flag(value) is bool v:
                s = s with { LogDetail = v }; return true;
            case ConfigStore.ScanIncludeHiganKey when Flag(value) is bool v:
                s = s with { ScanIncludeHigan = v }; return true;
            case ConfigStore.ScanIncludeThpracKey when Flag(value) is bool v:
                s = s with { ScanIncludeThprac = v }; return true;
            case ConfigStore.ScanSaveDataBackupKey when Flag(value) is bool v:
                s = s with { ScanSaveDataBackup = v }; return true;
            case ConfigStore.ScanSkipUnrepairedHiganKey when Flag(value) is bool v:
                s = s with { ScanSkipUnrepairedHigan = v }; return true;
            case ConfigStore.ScanNoDrawKey when Flag(value) is bool v:
                s = s with { ScanNoDraw = v }; return true;
            case ConfigStore.ScanFpsKey when Number(value) is int v:
                s = s with { ScanFps = v }; return true;
            case ConfigStore.ScanFpsNoDrawKey when Number(value) is int v:
                s = s with { ScanFpsNoDraw = v }; return true;
            case ConfigStore.ScanDirsKey:
                s = s with { ScanDirs = Words(value) };
                return true;
            case ConfigStore.ScanNoRecurseKey when Flag(value) is bool v:
                s = s with { ScanNoRecurse = v }; return true;
            // 除外したリプレイの表はこのコマンドでは変えられない
            case ConfigStore.OwnReplayDirsKey:
                s = s with { OwnReplayDirs = Words(value) };
                return true;
            case Paths.OwnNameIgnoreCaseKey when Flag(value) is bool v:
                s = s with { OwnNameIgnoreCase = v }; return true;
            // 決まった3つの値だけを受け付ける。ほかの値は保存しても読むときにautoになる
            case ConfigStore.UiLangKey when Array.IndexOf(ConfigStore.UiLangWords, value) >= 0:
                s = s with { UiLang = value }; return true;
            case ConfigStore.StatsHiddenItemsKey:
                s = s with { StatsHiddenItems = Words(value) };
                return true;
            case Paths.OwnPlayerNamesKey:
                s = s with { OwnPlayerNames = Words(value) };
                return true;
            // 節を指定しないときは全部を空にすることだけできる。値があってもどの節に入れるか分からない
            case ConfigStore.StatsColumnOrderKey when value.Length == 0:
                s = s with { StatsColumnOrder = StatsOrderMap.Empty };
                return true;
            case ConfigStore.StatsHiddenColumnsKey when value.Length == 0:
                s = s with { StatsHiddenColumns = StatsOrderMap.Empty };
                return true;
            case ConfigStore.StatsColumnOrderKey:
            case ConfigStore.StatsHiddenColumnsKey:
                why = "ページと節を指してください（" + key + ".<ページ>.<節>）: " + key + "=" + value;
                return false;
            case ConfigStore.StreamPanelHiddenItemsKey:
                s = s with { StreamPanelHiddenItems = Words(value) };
                return true;
            case ConfigStore.PlayTabHiddenItemsKey:
                s = s with { PlayTabHiddenItems = Words(value) };
                return true;
            // 表全体を置き換える。1行だけ足すことはできない
            case StreamTargets.Key when TargetRows(value) is { } rows:
                s = s with { StreamTargets = rows };
                return true;
            case StreamTargets.Key:
                why = "指定が違います: " + StreamTargets.Key + "の行は"
                      + "mode:difficulty:character:stage:round:target:wr:clear_bonusの8つです"
                      + "（空欄 ＝ 未入力）: " + value;
                return false;
            default:
                why = Array.IndexOf(ConfigStore.OwnedKeys, key) >= 0
                    ? Why(key, value)
                    : "設定画面が扱わない鍵です（この操作では書けません）: " + key;
                return false;
        }
    }

    /// <summary>統計の鍵の後にページと節が続く形ならその鍵の名前を返す。違えば<c>null</c>。</summary>
    private static string? StatsMapKey(string key)
    {
        if (key.StartsWith(ConfigStore.StatsColumnOrderKey + ".", StringComparison.Ordinal))
            return ConfigStore.StatsColumnOrderKey;
        if (key.StartsWith(ConfigStore.StatsHiddenColumnsKey + ".", StringComparison.Ordinal))
            return ConfigStore.StatsHiddenColumnsKey;
        return null;
    }

    /// <summary>名前の並びを読む。空文字は0件とみなす。</summary>
    private static string[] Words(string value) =>
        value.Length == 0 ? [] : value.Split(ListSeparator);

    /// <summary>TargetとWRの表を読む。1行でも読めなければ<c>null</c>。</summary>
    /// <remarks>
    /// 1行は<c>mode:difficulty:character:stage:round:target:wr:clear_bonus</c>。行は<see cref="ListSeparator"/>で区切る。
    /// 前の3つは必ず書く。残りは空なら未入力（<c>null</c>）とみなす。
    /// 値は内部の単位で書く。Matchはフレーム。
    /// </remarks>
    private static List<StreamTargetEntry>? TargetRows(string value)
    {
        var rows = new List<StreamTargetEntry>();
        if (value.Length == 0) return rows;
        foreach (var raw in value.Split(ListSeparator))
        {
            var cells = raw.Split(':');
            if (cells.Length != 8) return null;
            if (Long(cells[0]) is not long mode || Long(cells[1]) is not long diff
                || Long(cells[2]) is not long ch)
                return null;
            if (!OptLong(cells[3], out var stage) || !OptLong(cells[4], out var round)
                || !OptLong(cells[5], out var target) || !OptLong(cells[6], out var wr)
                || !OptLong(cells[7], out var cb))
                return null;
            rows.Add(new StreamTargetEntry(mode, diff, ch, stage, round, target, wr, cb));
        }
        return rows;
    }

    /// <summary>文字列を数として読む。空文字は<c>null</c>として読む。</summary>
    /// <returns>読めたかどうか。空文字も読めたとみなす。</returns>
    private static bool OptLong(string text, out long? value)
    {
        value = null;
        if (text.Length == 0) return true;
        if (Long(text) is not long v) return false;
        value = v;
        return true;
    }

    private static long? Long(string value) =>
        long.TryParse(value, NumberStyles.Integer, Inv, out var v) ? v : null;

    private static string Opt(long? v) => v is long x ? x.ToString(Inv) : "";

    private static string Long(long v) => v.ToString(Inv);

    private static string Why(string key, string value) =>
        $"{key}に渡せない値です: {value}";

    private static bool? Flag(string value) => value switch
    {
        "true" or "1" => true,
        "false" or "0" => false,
        _ => null,
    };

    private static int? Number(string value) =>
        int.TryParse(value, NumberStyles.Integer, Inv, out var v) ? v : null;

    private static string Flag01(bool v) => v ? "1" : "0";

    private static string Num(int v) => v.ToString(Inv);

    private static void Row(TextWriter w, params string[] cells) =>
        w.WriteLine(string.Join('\t', cells));
}
