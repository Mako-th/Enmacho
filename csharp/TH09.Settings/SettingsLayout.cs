using System.Globalization;
using TH09.Record.Generated;

namespace TH09.Settings;

/// <summary>鍵の値の形式。</summary>
public enum SettingsKind
{
    /// <summary><c>1</c>か<c>0</c>で書く。読むときは<c>true</c> / <c>false</c> / <c>on</c> / <c>off</c>も受け付ける。</summary>
    Bool,
    Int,
    Double,
    /// <summary>文字列。空でもよい。</summary>
    Text,
    /// <summary>決まった値から1つを選ぶ文字列。</summary>
    Word,
    /// <summary>文字列の一覧。<c>鍵 = a | b</c>と書く。要素に<c>|</c>か空文字があれば<c>鍵.1 = a</c>のように1要素を1行で書く。</summary>
    List,
    /// <summary>ページと節ごとの文字列の一覧。<c>鍵.ページ.節 = a | b</c>と書く。既定は1行もない状態。</summary>
    OrderMap,
    /// <summary>Target / WRの表。<c>[stream_targets]</c>に1件1行で書く。</summary>
    TargetTable,
    /// <summary>登録しないリプレイの表。<c>[excluded_replays]</c>に1件1行で書く。</summary>
    ExcludedTable,
}

/// <summary>鍵の値を<see cref="IniSettings"/>のどこに入れるか。</summary>
public enum SettingsCarrier
{
    /// <summary><see cref="IniSettings.Settings"/>に入れる。</summary>
    Settings,
    /// <summary><see cref="IniSettings.Other"/>に文字列で入れる。<see cref="AppSettings"/>にはなく<see cref="Paths"/>が読む鍵。</summary>
    Other,
    /// <summary><see cref="IniSettings.GameDir"/>か<see cref="IniSettings.ReplayExtraDirs"/>に入れる。</summary>
    Path,
}

/// <summary>EnmaCho.iniの1つの鍵。</summary>
/// <param name="Name">鍵の名前。関連する鍵は<c>hit_window_scopes.net</c>のように<c>.</c>でつないだ名前にする。</param>
/// <param name="Doc">iniで鍵の行の上に書く説明文。</param>
/// <param name="Default">開発者版の既定値。iniに書く形の文字列。表と<see cref="SettingsKind.OrderMap"/>は行がないのが既定なので空。</param>
/// <param name="DefaultDistribution">配布版の既定値。</param>
/// <param name="OldDefaults">
/// 過去のバージョンの既定値。iniの値がこのどれかと同じ文字列なら<see cref="SettingsUpgrade"/>が今の既定値に書き換える。
/// 開発者版と配布版で既定値が違う鍵（<c>record_research_words</c>）には入れない。片方の既定値を入れるともう片方で利用者が選んだ値まで書き換えてしまう。
/// </param>
public sealed record SettingsKey(string Section, string Name, SettingsKind Kind, SettingsCarrier Carrier,
                                 string Doc, string Default, string DefaultDistribution,
                                 IReadOnlyList<string> OldDefaults)
{
    public string DefaultFor(bool isDistribution) => isDistribution ? DefaultDistribution : Default;
}

/// <summary>EnmaCho.iniの鍵の一覧。節・説明文・既定値もここで決める。</summary>
/// <remarks>
/// iniにはこの一覧の順に書く。
/// 鍵を足したら<see cref="SettingsCodec"/>の書く処理と読む処理にも足す。<see cref="SettingsCarrier.Other"/>の鍵はこの一覧に足すだけでよい。
/// 画面の状態（<c>[ui.&lt;画面&gt;]</c>）は画面のコードが鍵を決めるのでこの一覧に入れない。
/// </remarks>
public static class SettingsLayout
{
    public const string PathsSection = "paths";
    public const string StreamTargetsSection = StreamTargets.Key;
    public const string ExcludedSection = ExcludedReplays.Key;
    public const string GameDirName = "game_dir";
    public const string ReplayExtraDirsName = "replay_extra_dirs";

    /// <summary>画面の状態を書く節の名前の先頭。<c>[ui.hitwindow]</c>のように後ろに画面の名前を付ける。</summary>
    public const string UiSectionPrefix = "ui.";

    private static readonly string[] NoOld = [];

    public static IReadOnlyList<SettingsKey> Keys { get; } = Build();

    public static SettingsKey Get(string name) => Keys.First(k => string.Equals(k.Name, name, StringComparison.Ordinal));

    /// <summary>節の名前。iniに書く順。</summary>
    public static IReadOnlyList<string> Sections => [.. Keys.Select(k => k.Section).Distinct(StringComparer.Ordinal)];

    private static string F(bool b) => b ? "1" : "0";

    private static string N(long n) => n.ToString(CultureInfo.InvariantCulture);

    private static string D(double d) => d.ToString("R", CultureInfo.InvariantCulture);

    private static SettingsKey K(string section, string name, SettingsKind kind, string doc, string dflt,
                                 SettingsCarrier carrier = SettingsCarrier.Settings, string? dist = null) =>
        new(section, name, kind, carrier, doc, dflt, dist ?? dflt, NoOld);

    private static List<SettingsKey> Build()
    {
        const SettingsCarrier Other = SettingsCarrier.Other;
        var keys = new List<SettingsKey>();
        var sm = StreamModeSettings.Default;

        keys.Add(K(PathsSection, GameDirName, SettingsKind.Text,
                   "ゲームのフォルダ。空の場合は検出時に自動で設定されます。", "", SettingsCarrier.Path));
        keys.Add(K(PathsSection, ReplayExtraDirsName, SettingsKind.List,
                   "リプレイを探す追加のフォルダ。", "", SettingsCarrier.Path));
        // 本体DBとLayer 0の場所を変えられるのは開発者版だけ。配布版は常に既定の場所を使う
        if (!SettingsBuildInfo.IsDistribution)
        {
            keys.Add(K(PathsSection, Paths.DatabaseKey, SettingsKind.Text,
                       "本体DBの場所。空の場合は既定の場所です。", "", Other));
            keys.Add(K(PathsSection, Paths.Layer0DbPathKey, SettingsKind.Text,
                       "Layer 0のDBの場所。空の場合は既定の場所です。", "", Other));
        }

        keys.Add(K("record", Paths.RecordReplayPlaybackKey, SettingsKind.Bool,
                   "リプレイ再生を記録する（1 = する）。", F(Paths.RecordReplayPlaybackDefault)));
        // 配布版は調査用の値を記録しないので鍵も出さない
        if (!SettingsBuildInfo.IsDistribution)
        {
            keys.Add(K("record", ConfigStore.RecordResearchWordsKey, SettingsKind.Bool,
                       "調査用の語を記録する。容量が増えます。",
                       F(ConfigStore.RecordResearchWordsDefaultFor(false)),
                       dist: F(ConfigStore.RecordResearchWordsDefaultFor(true))));
        }
        keys.Add(K("record", Paths.TickHookAttachDelayKey, SettingsKind.Double,
                   "フックを注入するまでの待ち（秒）。", D(Paths.TickHookAttachDelaySecDefault), Other));
        keys.Add(K("record", ConfigStore.HistoryRetentionAbortedKey, SettingsKind.Int,
                   "中断・リプレイの履歴を残す件数（0 = 無制限）。", N(ConfigStore.HistoryRetentionAbortedDefault)));
        keys.Add(K("record", ConfigStore.HistoryRetentionCompletedKey, SettingsKind.Int,
                   "完走の履歴を残す件数（0 = 無制限）。", N(ConfigStore.HistoryRetentionCompletedDefault)));

        keys.Add(K("hit_window", ConfigStore.HitWindowsKey, SettingsKind.Bool,
                   "被弾窓を取得する。", F(ConfigStore.HitWindowsDefault)));
        keys.Add(K("hit_window", ConfigStore.HitWindowBeforeKey, SettingsKind.Int,
                   "被弾窓の前（VALID tick）。", N(HitWindowConst.WindowBeforeTicks)));
        keys.Add(K("hit_window", ConfigStore.HitWindowAfterKey, SettingsKind.Int,
                   "被弾窓の後（VALID tick）。", N(HitWindowConst.WindowAfterTicks)));
        foreach (var scope in CaptureScope.All)
        {
            keys.Add(K("hit_window", ConfigStore.HitWindowScopesKey + "." + scope, SettingsKind.Bool,
                       "このモードで被弾窓を取得する（" + CaptureScope.Label(scope) + "）。", "1"));
        }
        keys.Add(K("hit_window", ConfigStore.HitWindowQuickKey, SettingsKind.Bool,
                   "クイックカードアタックも被弾窓の起点にする。", F(ConfigStore.HitWindowQuickDefault)));

        keys.Add(K("monitor", ConfigStore.AutoMonitorOnGameKey, SettingsKind.Bool,
                   "監視を自動でオン・オフする（花映塚の自動検出）。", F(ConfigStore.AutoMonitorOnGameDefault)));
        keys.Add(K("monitor", ConfigStore.WatchReplaysWithMonitorKey, SettingsKind.Bool,
                   "監視のオン・オフに合わせてリプレイ保存の監視も切り替える。", F(ConfigStore.WatchReplaysWithMonitorDefault)));

        keys.Add(K("own", Paths.OwnPlayerNamesKey, SettingsKind.List,
                   "自分のリプレイと見なす名前。", ""));
        keys.Add(K("own", Paths.OwnNameIgnoreCaseKey, SettingsKind.Bool,
                   "名前の大文字・小文字を区別しない。", F(ConfigStore.OwnNameIgnoreCaseDefault)));
        keys.Add(K("own", Paths.OwnNamePartialMatchKey, SettingsKind.Bool,
                   "名前を部分一致で判定する。", "1", Other));
        keys.Add(K("own", ConfigStore.OwnReplayDirsKey, SettingsKind.List,
                   "自分のフォルダ。この下のリプレイは自分のものとして登録します。", ""));

        keys.Add(K("scan", ConfigStore.AutoImportOnStartKey, SettingsKind.Bool,
                   "起動時に対象フォルダの新しいリプレイを自動で登録する。", F(ConfigStore.AutoImportOnStartDefault)));
        keys.Add(K("scan", ConfigStore.ScanDirsKey, SettingsKind.List,
                   "走査対象のフォルダ。空の場合は絞り込みません。", ""));
        keys.Add(K("scan", ConfigStore.ScanNoRecurseKey, SettingsKind.Bool,
                   "走査でフォルダの直下のみを対象にする。", F(ConfigStore.ScanNoRecurseDefault)));
        keys.Add(K("scan", ConfigStore.ScanIncludeHiganKey, SettingsKind.Bool,
                   "走査の対象にHiganRToolのリプレイを含める。", F(ConfigStore.ScanIncludeHiganDefault)));
        keys.Add(K("scan", ConfigStore.ScanIncludeThpracKey, SettingsKind.Bool,
                   "走査の対象にthpracのリプレイを含める。", F(ConfigStore.ScanIncludeThpracDefault)));
        keys.Add(K("scan", ConfigStore.ScanSaveDataBackupKey, SettingsKind.Bool,
                   "走査の前後でセーブデータをバックアップして比較する。", F(ConfigStore.ScanSaveDataBackupDefault)));
        keys.Add(K("scan", ConfigStore.ScanSkipUnrepairedHiganKey, SettingsKind.Bool,
                   "HiganRTool v1.0.0以前で保存した未修復のリプレイを走査から除外する。", F(ConfigStore.ScanSkipUnrepairedHiganDefault)));
        keys.Add(K("scan", ConfigStore.ScanNoDrawKey, SettingsKind.Bool,
                   "走査中はゲームの音と描画を止める。", F(ConfigStore.ScanNoDrawDefault)));
        keys.Add(K("scan", ConfigStore.ScanFpsKey, SettingsKind.Int,
                   "音と描画を止めないときの走査の速さの上限（fps。0 = 上限なし、60以上）。", N(ConfigStore.ScanFpsDefault)));
        keys.Add(K("scan", ConfigStore.ScanFpsNoDrawKey, SettingsKind.Int,
                   "音と描画を止めるときの走査の速さの上限（fps。0 = 上限なし、60以上）。", N(ConfigStore.ScanFpsNoDrawDefault)));
        keys.Add(K("scan", ConfigStore.BackupKeepOneKey, SettingsKind.Bool,
                   "走査前のバックアップは完成した1つのみ残す。", F(ConfigStore.BackupKeepOneDefault)));

        keys.Add(K("stats", ConfigStore.StatsHiddenItemsKey, SettingsKind.List,
                   "統計タブで非表示にする項目。", ""));
        keys.Add(K("stats", ConfigStore.StatsColumnOrderKey, SettingsKind.OrderMap,
                   "統計の要約カードと内訳表の並び。鍵は 鍵.ページ.段.種類。行がない場合は既定の並びです。", ""));
        keys.Add(K("stats", ConfigStore.StatsHiddenColumnsKey, SettingsKind.OrderMap,
                   "統計の要約カードと内訳表で非表示にする列。鍵の形式は上と同じです。", ""));

        keys.Add(K("stream", ConfigStore.StreamModeKey + ".width", SettingsKind.Int,
                   "配信パネルの幅（px）。", N(sm.Width)));
        keys.Add(K("stream", ConfigStore.StreamModeKey + ".height", SettingsKind.Int,
                   "配信パネルの高さ（px）。", N(sm.Height)));
        keys.Add(K("stream", ConfigStore.StreamModeKey + ".font_scale", SettingsKind.Double,
                   "配信パネルの文字の倍率。", D(sm.FontScale)));
        keys.Add(K("stream", ConfigStore.StreamModeKey + ".bg", SettingsKind.Text,
                   "配信パネルの背景色（#rrggbb）。", sm.Background));
        keys.Add(K("stream", ConfigStore.StreamModeKey + ".topmost", SettingsKind.Bool,
                   "配信パネルを常に手前に表示する。", F(sm.Topmost)));
        keys.Add(K("stream", ConfigStore.StreamModeKey + ".borderless", SettingsKind.Bool,
                   "配信パネルを枠なしで表示する。", F(sm.Borderless)));
        keys.Add(K("stream", ConfigStore.StreamPanelHiddenItemsKey, SettingsKind.List,
                   "配信パネルで非表示にする項目（SB / PB / Target / WR）。", ""));
        keys.Add(K("stream", ConfigStore.PlayTabHiddenItemsKey, SettingsKind.List,
                   "プレイタブで非表示にする項目（SB / PB / Target / WR）。", ""));

        keys.Add(K("display", ConfigStore.UiLangKey, SettingsKind.Word,
                   "画面の言語（auto / ja / en）。", ConfigStore.UiLangDefault));
        keys.Add(K("display", ConfigStore.LogDetailKey, SettingsKind.Bool,
                   "アプリ本体のログに子プロセスの出力をすべて残す。", F(ConfigStore.LogDetailDefault)));

        keys.Add(K(StreamTargetsSection, StreamTargets.Key, SettingsKind.TargetTable,
                   "配信パネルのTarget / WR。鍵は m<モード>.d<難易度>.c<キャラ>.s<面または->.r<ラウンドまたは->、値は target | wr | クリアボーナス（ないものは -）。Matchは秒です。",
                   ""));
        keys.Add(K(ExcludedSection, ExcludedReplays.Key, SettingsKind.ExcludedTable,
                   "登録しないリプレイ。鍵はSHA-256、値は 除外した日時 | 保存先。", ""));
        return keys;
    }
}
