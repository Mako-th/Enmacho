using System.Globalization;
using System.Text;

namespace TH09.Settings;

/// <summary>EnmaCho.iniから読む値と書く値のすべて。</summary>
/// <param name="Settings">型付きの設定。</param>
/// <param name="GameDir"><c>[paths] game_dir</c>。空なら<c>null</c>。</param>
/// <param name="ReplayExtraDirs"><c>[paths] replay_extra_dirs</c>のフォルダ。展開する前の書かれたままの文字列。</param>
/// <param name="Other"><see cref="AppSettings"/>にない鍵（<see cref="SettingsCarrier.Other"/>）の値。鍵の名前 → 文字列。<see cref="Paths"/>が読む。</param>
/// <param name="Ui">画面の状態（<c>[ui.&lt;画面&gt;]</c>）。画面の名前 → 鍵 → 文字列。</param>
public sealed record IniSettings(AppSettings Settings, string? GameDir, IReadOnlyList<string> ReplayExtraDirs,
                                 IReadOnlyDictionary<string, string> Other,
                                 IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Ui);

/// <summary><see cref="SettingsCodec.ToIni"/>の結果。</summary>
/// <param name="Problems">元のとおりに書けない値とその理由。空でなければ<paramref name="Text"/>を読み直しても元の値にならない。</param>
public sealed record IniWriteResult(string Text, IReadOnlyList<string> Problems);

/// <summary><see cref="SettingsCodec.Decode(string)"/>の結果。</summary>
/// <param name="Warnings">iniの書き方の警告（<see cref="IniDocument.Warnings"/>）。既定値を使った記録は<see cref="AppSettings.Notes"/>に入る。</param>
public sealed record IniDecodeResult(IniSettings Value, IReadOnlyList<string> Warnings);

/// <summary><see cref="IniSettings"/>とiniの文字列を相互に変換する。ファイルは読み書きしない。</summary>
/// <remarks>
/// 書くときは値が既定値と同じ鍵も省略しない。鍵の行の上には説明文を<c>;</c>のコメントで付ける。
/// 読むときは鍵がないか値が読めなければ既定値を使い、<see cref="AppSettings.Notes"/>に記録する。
/// </remarks>
public static class SettingsCodec
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private const string ListSeparator = "|";
    /// <summary>Target / WRの表で値がないことを表す文字。</summary>
    private const string Nothing = "-";

    private static readonly string[] HeaderLines =
    [
        "EnmaCho.ini。アプリの設定です。",
        "行頭の ; と # だけがコメントで、行末にコメントは書けません（= の右側はすべて値です）。",
        "真偽値は 1 / 0（true / false / on / off も使用できます）。一覧は a | b の形式で、| を含む名前は 鍵.1 = … の番号付きの鍵になります。",
    ];

    // ---------------------------------------------------------------- 書く

    /// <summary>説明文のコメントを付けたiniの全文を作る。</summary>
    public static IniWriteResult ToIni(IniSettings s, string eol = "\r\n")
    {
        ArgumentNullException.ThrowIfNull(s);
        var problems = new List<string>();
        var sb = new StringBuilder();
        foreach (var h in HeaderLines) sb.Append("; ").Append(h).Append(eol);
        sb.Append(eol);

        var isDist = SettingsBuildInfo.IsDistribution;
        foreach (var section in SettingsLayout.Sections)
        {
            sb.Append('[').Append(section).Append(']').Append(eol);
            foreach (var cell in SettingsLayout.Keys.Where(k => k.Section == section))
            {
                foreach (var line in cell.Doc.Split('\n')) sb.Append("; ").Append(line).Append(eol);
                foreach (var (key, value) in RowsOf(cell, s, isDist, problems))
                    AppendRow(sb, section, key, value, eol, problems);
            }
            sb.Append(eol);
        }
        foreach (var name in s.Ui.Keys.OrderBy(n => n, StringComparer.Ordinal))
        {
            var values = s.Ui[name];
            if (values.Count == 0) continue;
            var section = SettingsLayout.UiSectionPrefix + name;
            sb.Append('[').Append(section).Append(']').Append(eol);
            sb.Append("; 画面の状態です。画面が書きます。").Append(eol);
            foreach (var key in values.Keys.OrderBy(k => k, StringComparer.Ordinal))
                AppendRow(sb, section, key, values[key], eol, problems);
            sb.Append(eol);
        }
        return new IniWriteResult(sb.ToString(), problems);
    }

    /// <summary>iniに書く行を節・鍵・値の組で返す。説明文は含まない。</summary>
    /// <remarks>書けない値の行は返さず理由を<paramref name="problems"/>に足す。</remarks>
    public static IReadOnlyList<(string Section, string Key, string Value)> Encode(IniSettings s, List<string> problems)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(problems);
        var rows = new List<(string, string, string)>();
        var isDist = SettingsBuildInfo.IsDistribution;
        void Add(string section, string key, string value)
        {
            var bad = new IniEdit(section, key, value).Validate();
            if (bad is not null) problems.Add($"[{section}] {key}: {bad}: \"{value}\"");
            else rows.Add((section, key, value));
        }
        foreach (var cell in SettingsLayout.Keys)
        {
            foreach (var (key, value) in RowsOf(cell, s, isDist, problems)) Add(cell.Section, key, value);
        }
        foreach (var name in s.Ui.Keys.OrderBy(n => n, StringComparer.Ordinal))
        {
            foreach (var key in s.Ui[name].Keys.OrderBy(k => k, StringComparer.Ordinal))
                Add(SettingsLayout.UiSectionPrefix + name, key, s.Ui[name][key]);
        }
        return rows;
    }

    /// <summary><paramref name="before"/>から<paramref name="after"/>への変更をiniの行の書き換えにする。</summary>
    /// <remarks>
    /// 値が変わっていない鍵は含めない。含めるとほかのプロセスがその間に書いた値を古い値で上書きしてしまうため。
    /// <paramref name="after"/>で行がなくなる鍵は消す。一覧が1行の形から1要素1行の形に変わったときなどに起きる。
    /// 節と鍵の大文字と小文字は区別しない。
    /// </remarks>
    public static List<IniEdit> Diff(IniSettings before, IniSettings after, List<string> problems)
    {
        var was = new Dictionary<(string, string), string>();
        var old0 = new List<string>();
        foreach (var (s, k, v) in Encode(before, old0))
            was[(s.ToUpperInvariant(), k.ToUpperInvariant())] = v;
        var edits = new List<IniEdit>();
        var now = new HashSet<(string, string)>();
        var all = new List<string>();
        var rows = Encode(after, all);
        // 前から書けなかった値は問題に数えない。手で書かれた1行のせいでほかの鍵の変更まで保存できなくなるため
        problems.AddRange(all.Except(old0, StringComparer.Ordinal));
        foreach (var (s, k, v) in rows)
        {
            var id = (s.ToUpperInvariant(), k.ToUpperInvariant());
            now.Add(id);
            if (!was.TryGetValue(id, out var old) || !string.Equals(old, v, StringComparison.Ordinal))
                edits.Add(IniEdit.Set(s, k, v));
        }
        foreach (var (s, k, _) in Encode(before, []))
        {
            if (!now.Contains((s.ToUpperInvariant(), k.ToUpperInvariant()))) edits.Add(IniEdit.Remove(s, k));
        }
        return edits;
    }

    private static void AppendRow(StringBuilder sb, string section, string key, string value, string eol,
                                  List<string> problems)
    {
        var bad = new IniEdit(section, key, value).Validate();
        if (bad is not null)
        {
            problems.Add($"[{section}] {key}: {bad}");
            return;
        }
        sb.Append(key).Append(" = ").Append(value).Append(eol);
    }

    private static IEnumerable<(string Key, string Value)> RowsOf(SettingsKey cell, IniSettings s, bool isDist,
                                                                  List<string> problems)
    {
        var a = s.Settings;
        var name = cell.Name;
        if (cell.Carrier == SettingsCarrier.Other)
            return One(name, s.Other.TryGetValue(name, out var o) ? o : cell.DefaultFor(isDist));
        if (name == SettingsLayout.GameDirName) return One(name, s.GameDir ?? "");
        if (name == SettingsLayout.ReplayExtraDirsName) return ListRows(name, s.ReplayExtraDirs, problems);
        if (name.StartsWith(ConfigStore.HitWindowScopesKey + ".", StringComparison.Ordinal))
        {
            var scopes = CaptureScope.Normalize(a.HitWindowScopes);
            return One(name, Flag(scopes[name[(ConfigStore.HitWindowScopesKey.Length + 1)..]]));
        }
        switch (name)
        {
            case Paths.RecordReplayPlaybackKey: return One(name, Flag(a.RecordReplayPlayback));
            case ConfigStore.RecordResearchWordsKey: return One(name, Flag(a.RecordResearchWords));
            case ConfigStore.HistoryRetentionAbortedKey: return One(name, Num(a.HistoryRetentionAborted));
            case ConfigStore.HistoryRetentionCompletedKey: return One(name, Num(a.HistoryRetentionCompleted));
            case ConfigStore.HitWindowsKey: return One(name, Flag(a.HitWindows));
            case ConfigStore.HitWindowBeforeKey: return One(name, Num(a.HitWindowBefore));
            case ConfigStore.HitWindowAfterKey: return One(name, Num(a.HitWindowAfter));
            case ConfigStore.HitWindowQuickKey: return One(name, Flag(a.HitWindowQuick));
            case ConfigStore.AutoMonitorOnGameKey: return One(name, Flag(a.AutoMonitorOnGame));
            case ConfigStore.WatchReplaysWithMonitorKey: return One(name, Flag(a.WatchReplaysWithMonitor));
            case Paths.OwnPlayerNamesKey: return ListRows(name, a.OwnPlayerNames, problems);
            case Paths.OwnNameIgnoreCaseKey: return One(name, Flag(a.OwnNameIgnoreCase));
            case ConfigStore.OwnReplayDirsKey: return ListRows(name, a.OwnReplayDirs, problems);
            case ConfigStore.AutoImportOnStartKey: return One(name, Flag(a.AutoImportOnStart));
            case ConfigStore.ScanDirsKey: return ListRows(name, a.ScanDirs, problems);
            case ConfigStore.ScanNoRecurseKey: return One(name, Flag(a.ScanNoRecurse));
            case ConfigStore.ScanIncludeHiganKey: return One(name, Flag(a.ScanIncludeHigan));
            case ConfigStore.ScanIncludeThpracKey: return One(name, Flag(a.ScanIncludeThprac));
            case ConfigStore.ScanSaveDataBackupKey: return One(name, Flag(a.ScanSaveDataBackup));
            case ConfigStore.ScanSkipUnrepairedHiganKey: return One(name, Flag(a.ScanSkipUnrepairedHigan));
            case ConfigStore.ScanNoDrawKey: return One(name, Flag(a.ScanNoDraw));
            case ConfigStore.ScanFpsKey: return One(name, Num(a.ScanFps));
            case ConfigStore.ScanFpsNoDrawKey: return One(name, Num(a.ScanFpsNoDraw));
            case ConfigStore.BackupKeepOneKey: return One(name, Flag(a.BackupKeepOne));
            case ConfigStore.StatsHiddenItemsKey: return ListRows(name, a.StatsHiddenItems, problems);
            case ConfigStore.StatsColumnOrderKey: return OrderRows(name, a.StatsColumnOrder, problems);
            case ConfigStore.StatsHiddenColumnsKey: return OrderRows(name, a.StatsHiddenColumns, problems);
            case ConfigStore.StreamModeKey + ".width": return One(name, Num(a.StreamMode.Width));
            case ConfigStore.StreamModeKey + ".height": return One(name, Num(a.StreamMode.Height));
            case ConfigStore.StreamModeKey + ".font_scale": return One(name, Dbl(a.StreamMode.FontScale));
            case ConfigStore.StreamModeKey + ".bg": return One(name, a.StreamMode.Background);
            case ConfigStore.StreamModeKey + ".topmost": return One(name, Flag(a.StreamMode.Topmost));
            case ConfigStore.StreamModeKey + ".borderless": return One(name, Flag(a.StreamMode.Borderless));
            case ConfigStore.StreamPanelHiddenItemsKey: return ListRows(name, a.StreamPanelHiddenItems, problems);
            case ConfigStore.PlayTabHiddenItemsKey: return ListRows(name, a.PlayTabHiddenItems, problems);
            // UiLangWordsにない値は読むときにautoになるので書くときもautoにする
            case ConfigStore.UiLangKey:
                return One(name, Array.IndexOf(ConfigStore.UiLangWords, a.UiLang) >= 0 ? a.UiLang : ConfigStore.UiLangDefault);
            case ConfigStore.LogDetailKey: return One(name, Flag(a.LogDetail));
            case StreamTargets.Key: return TargetRows(a.StreamTargets);
            case ExcludedReplays.Key: return ExcludedRows(a.ExcludedReplays, problems);
            default:
                // SettingsLayoutに鍵を足してここに足し忘れたときに気づけるように例外にする
                throw new InvalidOperationException("書き方を決めていない鍵: " + name);
        }
    }

    private static IEnumerable<(string, string)> One(string key, string value) => [(key, value)];

    private static string Flag(bool b) => b ? "1" : "0";

    private static string Num(long n) => n.ToString(Inv);

    private static string Dbl(double d) => d.ToString("R", Inv);

    private static bool HasEdgeSpace(string s) =>
        s.Length > 0 && (char.IsWhiteSpace(s[0]) || char.IsWhiteSpace(s[^1]));

    /// <summary>一覧を<c>鍵 = a | b</c>の1行にする。要素に<c>|</c>か空文字があれば<c>鍵.1 = a</c>のように1要素を1行にする。</summary>
    /// <remarks>要素の前後の空白は読むときに削られるので<paramref name="problems"/>に入れる。</remarks>
    private static IEnumerable<(string, string)> ListRows(string key, IReadOnlyList<string> items, List<string> problems)
    {
        foreach (var item in items)
        {
            if (HasEdgeSpace(item)) problems.Add($"{key}: 要素の前後に空白があります: \"{item}\"");
        }
        var plain = items.All(i => i.Length > 0 && !i.Contains('|', StringComparison.Ordinal));
        if (plain) return [(key, string.Join(" " + ListSeparator + " ", items))];
        return items.Select((item, i) => (key + "." + Num(i + 1), item));
    }

    /// <summary>列の並びを<c>鍵.ページ.節 = a | b</c>の行にする。</summary>
    /// <remarks>ページの名前に<c>.</c>がある、または節の名前の最後の部分が数字だけだと、読むときにページ・節・番号の区切りを取り違える。そのため書かずに<paramref name="problems"/>に入れる。</remarks>
    private static IEnumerable<(string, string)> OrderRows(string key, StatsOrderMap map, List<string> problems)
    {
        var rows = new List<(string, string)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var page in map.Pages)
        {
            foreach (var section in page.Sections)
            {
                if (section.Items.Count == 0) continue;
                var k = key + "." + page.Name + "." + section.Name;
                if (page.Name.Length == 0 || page.Name.Contains('.', StringComparison.Ordinal) || section.Name.Length == 0
                    || LastSegmentIsDigits(section.Name) || !seen.Add(k))
                {
                    problems.Add($"{key}: ページ・節の名前が使用できない形式か、重複しています: {page.Name} / {section.Name}");
                    continue;
                }
                rows.AddRange(ListRows(k, section.Items, problems));
            }
        }
        return rows;
    }

    private static bool LastSegmentIsDigits(string name)
    {
        var last = name[(name.LastIndexOf('.') + 1)..];
        return last.Length > 0 && last.All(char.IsAsciiDigit);
    }

    /// <summary>Target / WRの表を1件1行にする。</summary>
    /// <remarks>
    /// 鍵は<c>m&lt;モード&gt;.d&lt;難易度&gt;.c&lt;キャラ&gt;.s&lt;面&gt;.r&lt;ラウンド&gt;</c>。値は<c>target | wr | クリアボーナス</c>。ない所は<c>-</c>にする。
    /// モードは0 = Story、1 = Extra、2 = Match。Matchのtargetとwrは内部ではフレーム数で、iniには秒で書く。
    /// </remarks>
    private static IEnumerable<(string, string)> TargetRows(IReadOnlyList<StreamTargetEntry> entries)
    {
        // 空の行を除いて鍵の順に並べる。同じ鍵が2つあれば後の行を残す
        return StreamTargets.Normalize(entries).Select(e =>
        {
            var key = $"m{Num(e.Mode)}.d{Num(e.Difficulty)}.c{Num(e.Character)}"
                      + $".s{(e.Stage is long st ? Num(st) : Nothing)}.r{(e.Round is long rd ? Num(rd) : Nothing)}";
            string V(long? v) => v is long x ? StreamTargets.FileUnitText(e.Mode, x) : Nothing;
            var value = V(e.Target) + " " + ListSeparator + " " + V(e.Wr) + " " + ListSeparator + " "
                        + (e.ClearBonus is long cb ? Num(cb) : Nothing);
            return (key, value);
        });
    }

    /// <summary>登録しないリプレイの表を<c>SHA-256 = 除外した日時 | 保存先</c>の行にする。</summary>
    private static IEnumerable<(string, string)> ExcludedRows(IReadOnlyList<ExcludedReplayEntry> entries, List<string> problems)
    {
        var rows = new List<(string, string)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            if (!seen.Add(e.Sha256)) { problems.Add("excluded_replays: sha256が重複しています: " + e.Sha256); continue; }
            if (e.ExcludedAt != e.ExcludedAt.Trim() || e.Path != e.Path.Trim()
                || e.ExcludedAt.Contains('|', StringComparison.Ordinal))
            {
                problems.Add("excluded_replays: 日時か保存先の前後に空白があるか、日時に | が含まれています: " + e.Sha256);
                continue;
            }
            // 日時か保存先が空なら|との間の空白も付けない。値の前後に空白があると書けないため
            var value = (e.ExcludedAt.Length > 0 ? e.ExcludedAt + " " : "") + ListSeparator
                        + (e.Path.Length > 0 ? " " + e.Path : "");
            rows.Add((e.Sha256, value));
        }
        return rows;
    }

    // ---------------------------------------------------------------- 読む

    /// <summary>iniの文字列を読む。</summary>
    public static IniDecodeResult Decode(string ini)
    {
        ArgumentNullException.ThrowIfNull(ini);
        var doc = IniDocument.Parse(new UTF8Encoding(false).GetBytes(ini))
                  ?? throw new InvalidOperationException("文字列から作ったUTF-8が読めない");
        return Decode(doc);
    }

    /// <summary>読み込み済みのiniから設定の値を作る。</summary>
    public static IniDecodeResult Decode(IniDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var r = new Reader(doc, SettingsBuildInfo.IsDistribution);
        var notes = r.Notes;

        // 既定値になるのも範囲内に丸めるのもClampの中なので、記録は使う値が決まってから付ける
        var rawBefore = r.RawInt(ConfigStore.HitWindowBeforeKey, out var beforeKind);
        var rawAfter = r.RawInt(ConfigStore.HitWindowAfterKey, out var afterKind);
        var (before, after) = HitWindowLengths.Clamp(rawBefore, rawAfter);
        ConfigStore.NoteFall(ConfigStore.HitWindowBeforeKey, beforeKind, before, notes);
        ConfigStore.NoteFall(ConfigStore.HitWindowAfterKey, afterKind, after, notes);
        ConfigStore.NoteClamp(ConfigStore.HitWindowBeforeKey, rawBefore, before, notes);
        ConfigStore.NoteClamp(ConfigStore.HitWindowAfterKey, rawAfter, after, notes);

        var scopes = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var scope in CaptureScope.All)
            scopes[scope] = r.Scope(scope);

        var settings = new AppSettings(
            RecordReplayPlayback: r.Bool(Paths.RecordReplayPlaybackKey),
            HistoryRetentionAborted: ConfigStore.NonNegative(ConfigStore.HistoryRetentionAbortedKey,
                                                            r.Int(ConfigStore.HistoryRetentionAbortedKey), notes),
            HistoryRetentionCompleted: ConfigStore.NonNegative(ConfigStore.HistoryRetentionCompletedKey,
                                                              r.Int(ConfigStore.HistoryRetentionCompletedKey), notes),
            HitWindows: r.Bool(ConfigStore.HitWindowsKey),
            HitWindowBefore: before,
            HitWindowAfter: after,
            HitWindowScopes: CaptureScope.Normalize(scopes),
            HitWindowQuick: r.Bool(ConfigStore.HitWindowQuickKey),
            AutoMonitorOnGame: r.Bool(ConfigStore.AutoMonitorOnGameKey),
            WatchReplaysWithMonitor: r.Bool(ConfigStore.WatchReplaysWithMonitorKey),
            BackupKeepOne: r.Bool(ConfigStore.BackupKeepOneKey),
            StatsHiddenItems: r.List(ConfigStore.StatsHiddenItemsKey),
            StatsColumnOrder: r.OrderMap(ConfigStore.StatsColumnOrderKey),
            StatsHiddenColumns: r.OrderMap(ConfigStore.StatsHiddenColumnsKey),
            StreamMode: new StreamModeSettings(
                Width: r.Int(ConfigStore.StreamModeKey + ".width"),
                Height: r.Int(ConfigStore.StreamModeKey + ".height"),
                FontScale: r.Double(ConfigStore.StreamModeKey + ".font_scale"),
                Background: r.Text(ConfigStore.StreamModeKey + ".bg"),
                Topmost: r.Bool(ConfigStore.StreamModeKey + ".topmost"),
                Borderless: r.Bool(ConfigStore.StreamModeKey + ".borderless")),
            StreamPanelHiddenItems: r.List(ConfigStore.StreamPanelHiddenItemsKey),
            PlayTabHiddenItems: r.List(ConfigStore.PlayTabHiddenItemsKey),
            StreamTargets: r.Targets(),
            AutoImportOnStart: r.Bool(ConfigStore.AutoImportOnStartKey),
            OwnPlayerNames: r.List(Paths.OwnPlayerNamesKey),
            ScanDirs: r.List(ConfigStore.ScanDirsKey),
            ScanNoRecurse: r.Bool(ConfigStore.ScanNoRecurseKey),
            OwnReplayDirs: r.List(ConfigStore.OwnReplayDirsKey),
            OwnNameIgnoreCase: r.Bool(Paths.OwnNameIgnoreCaseKey),
            ExcludedReplays: r.Excluded(),
            UiLang: r.UiLang(),
            LogDetail: r.Bool(ConfigStore.LogDetailKey),
            // 配布版にはこの鍵がない。iniに書かれていても読まない
            RecordResearchWords: SettingsBuildInfo.IsDistribution
                ? ConfigStore.RecordResearchWordsDefaultFor(true)
                : r.Bool(ConfigStore.RecordResearchWordsKey),
            Notes: notes,
            ScanIncludeHigan: r.Bool(ConfigStore.ScanIncludeHiganKey),
            ScanIncludeThprac: r.Bool(ConfigStore.ScanIncludeThpracKey),
            ScanSaveDataBackup: r.Bool(ConfigStore.ScanSaveDataBackupKey),
            ScanSkipUnrepairedHigan: r.Bool(ConfigStore.ScanSkipUnrepairedHiganKey),
            ScanNoDraw: r.Bool(ConfigStore.ScanNoDrawKey),
            ScanFps: r.ScanFps(ConfigStore.ScanFpsKey),
            ScanFpsNoDraw: r.ScanFps(ConfigStore.ScanFpsNoDrawKey));

        var other = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var cell in SettingsLayout.Keys.Where(k => k.Carrier == SettingsCarrier.Other))
            other[cell.Name] = cell.Kind == SettingsKind.Bool ? Flag(r.Bool(cell.Name)) : r.Text(cell.Name);

        var gameDir = r.Text(SettingsLayout.GameDirName);
        var value = new IniSettings(settings, gameDir.Length == 0 ? null : gameDir,
                                    r.List(SettingsLayout.ReplayExtraDirsName), other, r.Ui());
        return new IniDecodeResult(value, doc.Warnings);
    }

    /// <summary>iniから鍵を1つずつ読む。既定値を使ったら<see cref="Notes"/>に記録する。</summary>
    private sealed class Reader(IniDocument doc, bool isDist)
    {
        public readonly List<SettingNote> Notes = [];
        private readonly List<(string Section, string Key, string Value)> _entries = [.. doc.Entries()];

        private string Default(SettingsKey k) => k.DefaultFor(isDist);

        /// <summary>行がなくても<see cref="Notes"/>に記録しない鍵か。</summary>
        /// <remarks><see cref="Paths"/>が使う鍵と、利用者が自分では書かない鍵（画面の言語と調査用の値の記録）は記録しない。</remarks>
        private static bool QuietWhenAbsent(SettingsKey k) =>
            k.Carrier != SettingsCarrier.Settings
            || k.Name == ConfigStore.UiLangKey || k.Name == ConfigStore.RecordResearchWordsKey;

        public bool Bool(string name)
        {
            var k = SettingsLayout.Get(name);
            var dflt = ParseBool(Default(k)) ?? false;
            if (!doc.TryGet(k.Section, k.Name, out var raw))
            {
                if (!QuietWhenAbsent(k)) Notes.Add(ConfigStore.Missing(name, dflt ? "ON" : "OFF"));
                return dflt;
            }
            if (ParseBool(raw) is bool v) return v;
            Notes.Add(new SettingNote(name, ConfigStore.NoteType, $"{name}が真偽値ではないため、{(dflt ? "ON" : "OFF")}にしました")
            {
                Form = NoteForm.NotBoolUsed,
                Used = dflt ? "ON" : "OFF",
            });
            return dflt;
        }

        public bool Scope(string scope)
        {
            var name = ConfigStore.HitWindowScopesKey + "." + scope;
            var k = SettingsLayout.Get(name);
            if (!doc.TryGet(k.Section, k.Name, out var raw))
            {
                // 取得しなかった被弾窓は再走査しないと手に入らない。書かれていないモードは取得する
                Notes.Add(new SettingNote(name, ConfigStore.NoteMissing, $"{CaptureScope.Label(scope)}は設定されていないため、取得します")
                {
                    Form = NoteForm.ScopeMissing,
                    Used = scope,
                });
                return true;
            }
            if (ParseBool(raw) is bool v) return v;
            Notes.Add(new SettingNote(name, ConfigStore.NoteType, $"{name}が真偽値ではないため、ONにしました")
            {
                Form = NoteForm.NotBoolUsed,
                Used = "ON",
            });
            return true;
        }

        /// <summary>整数を読む。小数は切り捨てる。</summary>
        /// <remarks>行がないか数として読めなければ<c>null</c>を返し、理由を<paramref name="kind"/>に入れる。既定値を決めて記録するのは呼び出し元。</remarks>
        public int? RawInt(string name, out string? kind)
        {
            var k = SettingsLayout.Get(name);
            if (!doc.TryGet(k.Section, k.Name, out var raw)) { kind = ConfigStore.NoteMissing; return null; }
            if (double.TryParse(raw, NumberStyles.Float, Inv, out var d) && d >= int.MinValue && d <= int.MaxValue)
            {
                kind = null;
                return (int)Math.Truncate(d);
            }
            kind = ConfigStore.NoteType;
            return null;
        }

        public int Int(string name)
        {
            var v = RawInt(name, out var kind);
            var used = v ?? int.Parse(Default(SettingsLayout.Get(name)), Inv);
            ConfigStore.NoteFall(name, kind, used, Notes);
            return used;
        }

        /// <summary>走査の速さの上限を読む。使えない値（負の数と、普段より遅くなる値）は既定に戻す。</summary>
        public int ScanFps(string name)
        {
            var raw = RawInt(name, out var kind);
            var used = raw is int v && ConfigStore.ScanFpsValid(v) ? v : int.Parse(Default(SettingsLayout.Get(name)), Inv);
            ConfigStore.NoteFall(name, kind, used, Notes);
            ConfigStore.NoteClamp(name, raw, used, Notes);
            return used;
        }

        public double Double(string name)
        {
            var k = SettingsLayout.Get(name);
            var dflt = double.Parse(Default(k), Inv);
            if (!doc.TryGet(k.Section, k.Name, out var raw))
            {
                Notes.Add(ConfigStore.Missing(name, Default(k)));
                return dflt;
            }
            if (double.TryParse(raw, NumberStyles.Float, Inv, out var d) && double.IsFinite(d)) return d;
            Notes.Add(new SettingNote(name, ConfigStore.NoteType, $"{name}が数値ではないため、{Default(k)}にしました")
            {
                Form = NoteForm.NotNumberUsed,
                Used = Default(k),
            });
            return dflt;
        }

        public string Text(string name)
        {
            var k = SettingsLayout.Get(name);
            if (doc.TryGet(k.Section, k.Name, out var raw)) return raw;
            if (!QuietWhenAbsent(k)) Notes.Add(ConfigStore.Missing(name, Default(k)));
            return Default(k);
        }

        public string UiLang()
        {
            var k = SettingsLayout.Get(ConfigStore.UiLangKey);
            if (!doc.TryGet(k.Section, k.Name, out var raw)) return ConfigStore.UiLangDefault;
            var word = raw.Trim().ToLowerInvariant();
            if (Array.IndexOf(ConfigStore.UiLangWords, word) >= 0) return word;
            Notes.Add(WordNote(k.Name, ConfigStore.UiLangWords));
            return ConfigStore.UiLangDefault;
        }

        private static SettingNote WordNote(string key, string[] words) =>
            new SettingNote(key, ConfigStore.NoteWord, $"{key}は{string.Join(" / ", words)}の3語だけです。{words[0]}にしました")
            {
                Form = NoteForm.WordSet,
                Alt = string.Join(" / ", words),
                Used = words[0],
            };

        /// <summary>一覧を読む。行がなければ空の一覧を返す。</summary>
        /// <remarks>1要素1行の形（<c>鍵.1 = a</c>）が1行でもあればその行だけを使い、<c>鍵 = a | b</c>の行は無視する。</remarks>
        public string[] List(string name)
        {
            var k = SettingsLayout.Get(name);
            var numbered = Numbered(k.Section, name);
            if (numbered.Count > 0) return [.. numbered.Values];
            if (!doc.TryGet(k.Section, k.Name, out var raw))
            {
                if (!QuietWhenAbsent(k)) Notes.Add(ConfigStore.Missing(name, "空"));
                return [];
            }
            return SplitPlain(raw);
        }

        private static string[] SplitPlain(string raw) =>
            [.. raw.Split('|').Select(s => s.Trim()).Where(s => s.Length > 0)];

        /// <summary>1要素1行の形（<c>鍵.1</c>、<c>鍵.2</c>…）の値を番号順に返す。</summary>
        private SortedDictionary<int, string> Numbered(string section, string name)
        {
            var map = new SortedDictionary<int, string>();
            foreach (var (s, key, value) in _entries)
            {
                if (!string.Equals(s, section, StringComparison.OrdinalIgnoreCase)) continue;
                if (!key.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)) continue;
                var tail = key[(name.Length + 1)..];
                if (tail.Length > 0 && tail.All(char.IsAsciiDigit) && int.TryParse(tail, NumberStyles.None, Inv, out var n))
                    map[n] = value;
            }
            return map;
        }

        /// <summary><c>鍵.ページ.節 = a | b</c>の行から列の並びを読む。</summary>
        /// <remarks>節の名前には<c>play.cards</c>のように<c>.</c>が入る。末尾の<c>.数字</c>を1要素1行の番号として外し、残りを最初の<c>.</c>でページと節に分ける。</remarks>
        public StatsOrderMap OrderMap(string name)
        {
            var k = SettingsLayout.Get(name);
            var prefix = name + ".";
            var pageOrder = new List<string>();
            var secOrder = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var plain = new Dictionary<(string, string), string>();
            var numbered = new Dictionary<(string, string), SortedDictionary<int, string>>();
            foreach (var (s, key, value) in _entries)
            {
                if (!string.Equals(s, k.Section, StringComparison.OrdinalIgnoreCase)
                    || !key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                var rest = key[prefix.Length..];
                int? index = null;
                var dot = rest.LastIndexOf('.');
                if (dot > 0 && dot < rest.Length - 1 && rest[(dot + 1)..].All(char.IsAsciiDigit)
                    && int.TryParse(rest[(dot + 1)..], NumberStyles.None, Inv, out var n))
                {
                    index = n;
                    rest = rest[..dot];
                }
                var firstDot = rest.IndexOf('.');
                if (firstDot <= 0 || firstDot == rest.Length - 1)
                {
                    Notes.Add(new SettingNote(name + "[" + key + "]", ConfigStore.NoteType,
                                              $"{key}はページと節の名前を読み込めないため、スキップしました")
                    {
                        Form = NoteForm.NotObjectSkipped,
                    });
                    continue;
                }
                var page = rest[..firstDot];
                var section = rest[(firstDot + 1)..];
                if (!pageOrder.Contains(page, StringComparer.Ordinal)) { pageOrder.Add(page); secOrder[page] = []; }
                if (!secOrder[page].Contains(section, StringComparer.Ordinal)) secOrder[page].Add(section);
                if (index is int i)
                {
                    if (!numbered.TryGetValue((page, section), out var m)) numbered[(page, section)] = m = [];
                    m[i] = value;
                }
                else plain[(page, section)] = value;
            }
            var pages = new List<StatsOrderPage>();
            foreach (var page in pageOrder)
            {
                var sections = new List<StatsOrderSection>();
                foreach (var section in secOrder[page])
                {
                    string[] items = numbered.TryGetValue((page, section), out var m)
                        ? [.. m.Values]
                        : plain.TryGetValue((page, section), out var p) ? SplitPlain(p) : [];
                    if (items.Length > 0) sections.Add(new StatsOrderSection(section, items));
                }
                if (sections.Count > 0) pages.Add(new StatsOrderPage(page, sections));
            }
            return new StatsOrderMap(pages);
        }

        public IReadOnlyList<StreamTargetEntry> Targets()
        {
            var list = new List<StreamTargetEntry>();
            foreach (var (s, key, value) in _entries)
            {
                if (!string.Equals(s, SettingsLayout.StreamTargetsSection, StringComparison.OrdinalIgnoreCase)) continue;
                if (TryTarget(key, value) is { } e) list.Add(e);
                else
                {
                    Notes.Add(new SettingNote($"{StreamTargets.Key}[{key}]", ConfigStore.NoteType,
                                              $"{StreamTargets.Key}[{key}]の形式が正しくないため、スキップしました")
                    {
                        Form = NoteForm.NotObjectSkipped,
                    });
                }
            }
            return list;
        }

        /// <summary>Target / WRの1行を読む。形が違えば<c>null</c>。書式は<see cref="TargetRows"/>を参照。</summary>
        private StreamTargetEntry? TryTarget(string key, string value)
        {
            var p = key.Split('.');
            if (p.Length != 5 || p[0].Length < 2 || p[1].Length < 2 || p[2].Length < 2 || p[3].Length < 2 || p[4].Length < 2
                || p[0][0] != 'm' || p[1][0] != 'd' || p[2][0] != 'c' || p[3][0] != 's' || p[4][0] != 'r')
                return null;
            if (!long.TryParse(p[0][1..], NumberStyles.AllowLeadingSign, Inv, out var mode)
                || !long.TryParse(p[1][1..], NumberStyles.AllowLeadingSign, Inv, out var diff)
                || !long.TryParse(p[2][1..], NumberStyles.AllowLeadingSign, Inv, out var ch)
                || !TryOptional(p[3][1..], out var stage) || !TryOptional(p[4][1..], out var round))
                return null;
            var v = value.Split('|');
            if (v.Length != 3) return null;
            if (!TryValue(v[0], mode, out var target) || !TryValue(v[1], mode, out var wr)) return null;
            var cb = ReadClearBonus($"{StreamTargets.Key}[{key}]", v[2], mode, round);
            return new StreamTargetEntry(mode, diff, ch, stage, round, target, wr, cb);
        }

        /// <summary>クリアボーナスを読む。<c>-</c>と空は未入力。</summary>
        /// <remarks>
        /// クリアボーナスを使うのはMatch以外の面全体の行だけ。Matchの行・ラウンドの行に書かれた値と数でない値は無視して<see cref="Notes"/>に記録する。
        /// 無視しても同じ行のtargetとwrは使う。
        /// </remarks>
        private long? ReadClearBonus(string label, string text, long mode, long? round)
        {
            text = text.Trim();
            if (text == Nothing || text.Length == 0) return null;
            var name = $"{label}.{StreamTargets.ClearBonusField}";
            if (mode == 2)
            {
                Notes.Add(new SettingNote(name, ConfigStore.NoteUnknown,
                                          $"{name}はMatchにはないため、スキップしました")
                {
                    Form = NoteForm.ClearBonusMatch,
                });
                return null;
            }
            if (round is not null)
            {
                Notes.Add(new SettingNote(name, ConfigStore.NoteUnknown,
                                          $"{name}は面全体の行（roundを指定しない行）のみで使用するため、スキップしました")
                {
                    Form = NoteForm.ClearBonusRoundRow,
                });
                return null;
            }
            if (!double.TryParse(text, NumberStyles.Float, Inv, out var d) || !double.IsFinite(d))
            {
                Notes.Add(new SettingNote(name, ConfigStore.NoteType, $"{name}が数値ではないため、スキップしました")
                {
                    Form = NoteForm.NotNumberSkipped,
                });
                return null;
            }
            return (long)Math.Truncate(d);
        }

        private static bool TryOptional(string text, out long? value)
        {
            value = null;
            if (text == Nothing) return true;
            if (!long.TryParse(text, NumberStyles.AllowLeadingSign, Inv, out var n)) return false;
            value = n;
            return true;
        }

        /// <summary>targetかwrを読む。<c>-</c>と空は未入力。</summary>
        private static bool TryValue(string text, long mode, out long? value)
        {
            value = null;
            text = text.Trim();
            if (text == Nothing || text.Length == 0) return true;
            if (!double.TryParse(text, NumberStyles.Float, Inv, out var d) || !double.IsFinite(d)) return false;
            value = StreamTargets.FromFileUnit(mode, d);
            return true;
        }

        public IReadOnlyList<ExcludedReplayEntry> Excluded()
        {
            var list = new List<ExcludedReplayEntry>();
            foreach (var (s, key, value) in _entries)
            {
                if (!string.Equals(s, SettingsLayout.ExcludedSection, StringComparison.OrdinalIgnoreCase)) continue;
                var bar = value.IndexOf('|', StringComparison.Ordinal);
                if (bar < 0)
                {
                    Notes.Add(new SettingNote($"{ExcludedReplays.Key}[{key}]", ConfigStore.NoteType,
                                              $"{ExcludedReplays.Key}[{key}]の形式が正しくないため、スキップしました")
                    {
                        Form = NoteForm.ExcludedNeedsSha,
                    });
                    continue;
                }
                list.Add(new ExcludedReplayEntry(key, value[(bar + 1)..].Trim(), value[..bar].Trim()));
            }
            return list;
        }

        public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Ui()
        {
            var ui = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
            foreach (var (s, key, value) in _entries)
            {
                if (!s.StartsWith(SettingsLayout.UiSectionPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                var name = s[SettingsLayout.UiSectionPrefix.Length..];
                if (!ui.TryGetValue(name, out var m)) ui[name] = m = new Dictionary<string, string>(StringComparer.Ordinal);
                ((Dictionary<string, string>)m)[key] = value;
            }
            return ui;
        }
    }

    private static bool? ParseBool(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "1" or "true" or "on" => true,
        "0" or "false" or "off" => false,
        _ => null,
    };

}

/// <summary>設定の値を比較用の文字列の行にする。</summary>
/// <remarks>
/// <see cref="AppSettings"/>は一覧を持つので<c>==</c>では中身を比べられない。
/// 保存するときと同じように整えてから行にする（Target / WRの空の行と列の並びの空の節を除く）。iniに書いて読み直した値と元の値を比べられるようにするため。
/// <see cref="AppSettings.Notes"/>は含めない。
/// <see cref="AppSettings"/>に項目を足したらここにも足す。足し忘れると検査が落ちる。
/// </remarks>
public static class SettingsCanon
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static List<string> Lines(IniSettings s)
    {
        var a = s.Settings;
        var l = new List<string>();
        void Row(string name, params string[] cells) => l.Add(name + "\t" + string.Join("\t", cells.Select(Esc)));
        void Items(string name, IEnumerable<string> items)
        {
            var arr = items.ToArray();
            Row(name, [arr.Length.ToString(Inv), .. arr]);
        }
        string B(bool b) => b ? "1" : "0";
        string N(long n) => n.ToString(Inv);
        string O(long? n) => n is long x ? N(x) : "-";

        Row("RecordReplayPlayback", B(a.RecordReplayPlayback));
        Row("HistoryRetentionAborted", N(a.HistoryRetentionAborted));
        Row("HistoryRetentionCompleted", N(a.HistoryRetentionCompleted));
        Row("HitWindows", B(a.HitWindows));
        Row("HitWindowBefore", N(a.HitWindowBefore));
        Row("HitWindowAfter", N(a.HitWindowAfter));
        var scopes = CaptureScope.Normalize(a.HitWindowScopes);
        Row("HitWindowScopes", [.. CaptureScope.All.Select(x => x + "=" + B(scopes[x]))]);
        Row("HitWindowQuick", B(a.HitWindowQuick));
        Row("AutoMonitorOnGame", B(a.AutoMonitorOnGame));
        Row("WatchReplaysWithMonitor", B(a.WatchReplaysWithMonitor));
        Row("BackupKeepOne", B(a.BackupKeepOne));
        Items("StatsHiddenItems", a.StatsHiddenItems);
        OrderMap("StatsColumnOrder", a.StatsColumnOrder);
        OrderMap("StatsHiddenColumns", a.StatsHiddenColumns);
        Row("StreamMode", N(a.StreamMode.Width), N(a.StreamMode.Height), a.StreamMode.FontScale.ToString("R", Inv),
            a.StreamMode.Background, B(a.StreamMode.Topmost), B(a.StreamMode.Borderless));
        Items("StreamPanelHiddenItems", a.StreamPanelHiddenItems);
        Items("PlayTabHiddenItems", a.PlayTabHiddenItems);
        var targets = StreamTargets.Normalize(a.StreamTargets);
        Row("StreamTargets.count", N(targets.Count));
        foreach (var e in targets)
            Row("StreamTargets", N(e.Mode), N(e.Difficulty), N(e.Character), O(e.Stage), O(e.Round), O(e.Target), O(e.Wr), O(e.ClearBonus));
        Row("AutoImportOnStart", B(a.AutoImportOnStart));
        Items("OwnPlayerNames", a.OwnPlayerNames);
        Items("ScanDirs", a.ScanDirs);
        Row("ScanNoRecurse", B(a.ScanNoRecurse));
        Items("OwnReplayDirs", a.OwnReplayDirs);
        Row("OwnNameIgnoreCase", B(a.OwnNameIgnoreCase));
        Row("ExcludedReplays.count", N(a.ExcludedReplays.Count));
        foreach (var e in a.ExcludedReplays) Row("ExcludedReplays", e.Sha256, e.ExcludedAt, e.Path);
        Row("UiLang", a.UiLang);
        Row("LogDetail", B(a.LogDetail));
        Row("RecordResearchWords", B(a.RecordResearchWords));
        Row("ScanIncludeHigan", B(a.ScanIncludeHigan));
        Row("ScanIncludeThprac", B(a.ScanIncludeThprac));
        Row("ScanSaveDataBackup", B(a.ScanSaveDataBackup));
        Row("ScanSkipUnrepairedHigan", B(a.ScanSkipUnrepairedHigan));
        Row("ScanNoDraw", B(a.ScanNoDraw));
        Row("ScanFps", N(a.ScanFps));
        Row("ScanFpsNoDraw", N(a.ScanFpsNoDraw));

        Row("GameDir", s.GameDir ?? "");
        Items("ReplayExtraDirs", s.ReplayExtraDirs);
        var isDist = SettingsBuildInfo.IsDistribution;
        foreach (var cell in SettingsLayout.Keys.Where(k => k.Carrier == SettingsCarrier.Other))
            Row("Other", cell.Name, s.Other.TryGetValue(cell.Name, out var v) ? v : cell.DefaultFor(isDist));
        foreach (var section in s.Ui.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            foreach (var key in s.Ui[section].Keys.OrderBy(k => k, StringComparer.Ordinal))
                Row("Ui", section, key, s.Ui[section][key]);
        }
        return l;

        void OrderMap(string name, StatsOrderMap map)
        {
            var n = 0;
            foreach (var (page, section, items) in map.All())
            {
                if (items.Count == 0) continue;
                n++;
                Row(name, [page, section, items.Count.ToString(Inv), .. items]);
            }
            Row(name + ".count", N(n));
        }
    }

    /// <summary>値にタブや改行があっても1行に収まるように置き換える。</summary>
    private static string Esc(string s) =>
        s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal)
         .Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal);
}
