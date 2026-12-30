using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.Versioning;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Record;
using TH09.Shell.Data;

namespace TH09.Shell.ViewModels;

/// <summary>被弾窓を取る遊び方の選択肢1つ（<c>hit_window_scopes</c>）。</summary>
internal sealed partial class SettingScopeChoice : ObservableObject
{
    public SettingScopeChoice(string name, string label, bool isOn)
    {
        Name = name;
        Label = label;
        IsOn = isOn;
    }

    /// <summary>設定ファイルに書く名前（<c>net</c> / <c>local</c>など）。</summary>
    public string Name { get; }

    /// <summary>日本語の名前。翻訳の表の鍵なので画面の言語が変わっても変えない。</summary>
    public string Label { get; }

    /// <summary>画面に出す名前。</summary>
    public string Display => L.T(Label);

    /// <summary>この遊び方で被弾窓を取るか。</summary>
    [ObservableProperty]
    public partial bool IsOn { get; set; }
}

/// <summary>統計タブに出す区分の選択肢1つ。</summary>
/// <remarks>設定の<c>stats_hidden_items</c>には隠す区分を書くので読み書きのときに<see cref="IsShown"/>の真偽を逆にする。</remarks>
internal sealed partial class SettingStatsChoice : ObservableObject
{
    public SettingStatsChoice(string label, bool isShown)
    {
        Label = label;
        IsShown = isShown;
    }

    /// <summary>区分の日本語の名前。<c>stats_hidden_items</c>にこの文字を書くので画面の言語が変わっても変えない。</summary>
    public string Label { get; }

    /// <summary>画面に出す名前。設定には書かない。</summary>
    public string Display => L.T(Label);

    [ObservableProperty]
    public partial bool IsShown { get; set; }
}

/// <summary>画面の言語の選択肢1つ（<c>ui_lang</c>）。</summary>
/// <param name="Word">設定ファイルに書く値（<c>auto</c> / <c>ja</c> / <c>en</c>）。</param>
/// <param name="Text">画面に出す名前を返す関数。画面に出すときに呼ぶ。先に文字にすると画面の言語が決まる前の文字のままになるため。</param>
internal sealed record SettingUiLangChoice(string Word, Func<string> Text)
{
    public string Display => Text();
}

/// <summary>配信パネルの背景色の選択肢1つ。</summary>
/// <remarks>配信パネルの右クリックのメニューが使う<see cref="StreamPanelBackgroundChoice"/>に画面の言語の名前を足したもの。</remarks>
/// <param name="Label">日本語の名前。<see cref="StreamPanelViewModel.Backgrounds"/>にない色なら設定に書かれていた色の文字。</param>
/// <param name="Hex">色（<c>#rrggbb</c>）。設定ファイルにはこの値を書く。</param>
internal sealed record SettingBackgroundChoice(string Label, string Hex)
{
    public string Display => L.T(Label);
}

/// <summary>SB / PB / Target / WRのうち1つを画面に出すかの選択肢。配信パネルとプレイタブで別々に持つ。</summary>
/// <remarks>設定の<c>stream_panel_hidden_items</c>と<c>play_tab_hidden_items</c>には隠す項目を書くので読み書きのときに<see cref="IsShown"/>の真偽を逆にする。</remarks>
internal sealed partial class SettingCompareChoice : ObservableObject
{
    public SettingCompareChoice(string kind, bool isShown)
    {
        Kind = kind;
        IsShown = isShown;
    }

    /// <summary>項目の名前（<see cref="StreamBests.AllKinds"/>のどれか）。設定ファイルにもこの文字を書く。</summary>
    public string Kind { get; }

    /// <summary>画面に出す文字。英語の画面でも同じ。</summary>
    public string Label => Kind;

    [ObservableProperty]
    public partial bool IsShown { get; set; }
}

/// <summary>統計の設定に並べる一覧の1行。節の見出し・項目・区切りのどれか。</summary>
/// <remarks>
/// 項目は要約カード1枚か、内訳表の列1つ。区切りは項目の間に引く縦線で、内訳表では名前が付く。
/// どの行も1つの節（<see cref="Part"/>）に入り、ほかの節へは動かせない。要約カードを内訳表に移しても表示する場所がないため。
/// 内訳表の左端にある行の名前の列（自キャラ・面など）は動かすことも隠すこともできないのでこの一覧に出さない（<see cref="StatsLayout.IsPinned"/>）。
/// 設定ファイルに書く文字は<see cref="ToEntry"/>で作る<see cref="StatsLayoutEntry"/>が持つ。
/// </remarks>
internal sealed partial class SettingColumnEntry : ObservableObject
{
    /// <summary>名前が空の区切りに出す文字。空のまま出すと行が消えたように見えるため。</summary>
    public const string NoNameText = "（名前なし）";

    /// <summary>要約カードの区切りに出す文字。要約カードでは線を引くだけで名前を出す場所がない。</summary>
    public const string CardSeparatorText = "区切り（線だけ）";

    public SettingColumnEntry(StatsLayoutPart part, string name, bool isSeparator, string where,
                              bool isShown, bool isHeading = false, bool isPinned = false)
    {
        Part = part;
        Name = name;
        IsSeparator = isSeparator;
        Where = where;
        IsShown = isShown;
        IsHeading = isHeading;
        IsPinned = isPinned;
    }

    /// <summary>この行が入る節。区分 × 段（プレイ・面・対戦）× 種類（要約カードか内訳表の列）で決まる。</summary>
    public StatsLayoutPart Part { get; }

    /// <summary>項目の名前か区切りの名前。節の見出しでは節の名前。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    public partial string Name { get; set; }

    public bool IsSeparator { get; }

    /// <summary>節の見出しか。設定ファイルには書かない。</summary>
    public bool IsHeading { get; }

    /// <summary>内訳表の節の先頭にある区切りか。動かすことも消すこともできず、名前だけ変えられる。</summary>
    public bool IsPinned { get; }

    /// <summary>項目か。項目の行だけに表示するかのチェックボックスを出す。</summary>
    public bool IsItem => !IsSeparator && !IsHeading;

    public bool IsMovable => !IsHeading && !IsPinned;

    public bool CanRename => IsSeparator && !Part.Cards;

    /// <summary>項目がどの表に出るか（<see cref="StatsLayoutItem.Where"/>）。区切りとどの表にもない名前では空。</summary>
    public string Where { get; }

    /// <summary><see cref="Where"/>の画面に出す文字。</summary>
    public string WhereDisplay => L.T(Where);

    /// <summary>統計タブに出すか。設定の<c>stats_hidden_columns</c>には隠す項目を書くので読み書きのときに真偽を逆にする。</summary>
    [ObservableProperty]
    public partial bool IsShown { get; set; }

    /// <summary>一覧に出す日本語の文字。画面に出すのは<see cref="Display"/>。</summary>
    public string Label
        => IsHeading ? Part.Title
           : !IsSeparator ? Name
           : Part.Cards ? CardSeparatorText
           : Name.Length == 0 ? NoNameText : Name;

    /// <summary>一覧に出す文字。</summary>
    /// <remarks>
    /// 要約カードには設定に書く名前と画面に出す名前が違うものがあるので<see cref="StatsText.Word"/>で変換する。
    /// 利用者が付けた区切りの名前は翻訳の表にある名前と同じときだけ訳される。
    /// </remarks>
    public string Display
        => IsHeading ? L.T(Part.Title)
           : !IsSeparator ? (Part.Cards ? StatsText.Word(Name) : L.T(Name))
           : Part.Cards ? L.T(CardSeparatorText)
           : Name.Length == 0 ? L.T(NoNameText)
           : SeparatorNameDisplay(Name);

    /// <summary>区切りの名前の画面に出す文字。<see cref="AppSettingsViewModel.NewSeparatorName"/>に番号が付いた名前も訳す。</summary>
    private static string SeparatorNameDisplay(string name)
    {
        var prefix = AppSettingsViewModel.NewSeparatorName + " ";
        if (name.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(name.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n))
            return L.T("区切り {0}", n);
        return L.T(name);
    }

    /// <summary>区切りと見出しの行を太字にする。</summary>
    public FontWeight RowWeight
        => IsSeparator || IsHeading ? FontWeight.Bold : FontWeight.Normal;

    /// <summary>設定ファイルに書く1要素に直す。見出しの行では呼ばない。</summary>
    public StatsLayoutEntry ToEntry()
        => IsSeparator ? StatsLayoutEntry.Separator(Name) : StatsLayoutEntry.Item(Name);
}

/// <summary>統計の設定の1ページ。区分ごとに1ページある。</summary>
/// <remarks>並びは区分ごとに違う。全ページの行を持ち続け、保存すると表示していないページで変えた並びも書く。</remarks>
internal sealed partial class SettingColumnPage : ObservableObject
{
    public SettingColumnPage(StatsSection section, string label)
    {
        Section = section;
        Label = label;
    }

    public StatsSection Section { get; }

    /// <summary>区分の日本語の名前。</summary>
    public string Label { get; }

    /// <summary>画面に出す名前。</summary>
    public string Display => L.T(Label);

    public ObservableCollection<SettingColumnEntry> Rows { get; } = [];

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }
}

/// <summary>「目標」タブで表を選ぶボタン1つ。モード・難易度・自キャラ・面の4段で同じ型を使う。</summary>
internal sealed partial class SettingTargetChip : ObservableObject
{
    public SettingTargetChip(long value, string label)
    {
        Value = value;
        Label = label;
    }

    /// <summary>選ぶ値。段によってモード（0 = Story、1 = Extra、2 = Match）・難易度・キャラID・面の番号のどれかになる。</summary>
    public long Value { get; }

    public string Label { get; }

    /// <summary>選択中か。</summary>
    [ObservableProperty]
    public partial bool IsCurrent { get; set; }
}

/// <summary>「目標」タブの表の1行。面全体（Matchではマッチ全体）か1つのラウンド。</summary>
/// <remarks>
/// 入力欄の文字は数に直さずに持つ。数として読めない文字は保存するときに<see cref="AppSettingsViewModel.TryBuild"/>がまとめて拒否する。
/// Story / Extraで入力するのはクリアボーナスを除いた値。<see cref="Hint"/>にクリアボーナスを足した値を出し、利用者がゲームの画面の数と比べられるようにする。
/// </remarks>
internal sealed partial class SettingTargetRow : ObservableObject
{
    public SettingTargetRow(long? round, string label)
    {
        Round = round;
        Label = label;
    }

    /// <summary>ラウンドの番号。<c>null</c> = 面全体かマッチ全体。</summary>
    public long? Round { get; }

    /// <summary>行の名前（<c>面終了時</c> / <c>R1</c>など）。</summary>
    public string Label { get; }

    [ObservableProperty]
    public partial string TargetText { get; set; } = "";

    [ObservableProperty]
    public partial string WrText { get; set; } = "";

    /// <summary>入力した値がゲームの画面や配信パネルでどう見えるかの文字。計算できないときは空。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHint))]
    public partial string Hint { get; set; } = "";

    /// <summary><see cref="Hint"/>の行を出すか。空の行の分も高さを取るとウィンドウの下限の高さ558pxに表が収まらない。</summary>
    public bool HasHint => Hint.Length > 0;
}

/// <summary>設定画面の値を持ち、設定ファイル（<c>EnmaCho.ini</c>）の読み込みと保存をする。初回設定も同じインスタンスを使う。</summary>
/// <remarks>
/// 扱う鍵は<see cref="ConfigStore.OwnedKeys"/>とゲームのフォルダと「追加の置き場」。
/// 画面の項目と鍵は1対1ではない。配信パネルの見た目の6項目は<c>stream_mode</c>の1つにまとまり、統計の列の一覧は<c>stats_column_order</c>と<c>stats_hidden_columns</c>の2つに分かれる。
/// 画面の値は「保存」を押すまでファイルに書かない。数として読めない入力があれば既定値に直さず保存を拒否する。直すと入力した値が使われていないことに利用者が気づけないため。
/// ファイルの値をそのまま使えなかったこと（読めない・範囲外など）は<see cref="NotesText"/>に出す。
/// </remarks>
// AppSettingsとConfigStoreがWindows専用なのでこのクラスもWindows専用と宣言する（CA1416）
[SupportedOSPlatform("windows")]
internal sealed partial class AppSettingsViewModel : ObservableObject
{
    public const string Title = "設定";

    /// <summary>保存できたときに出す文。</summary>
    /// <remarks>
    /// 保存してもすぐには反映されない項目だけを、反映されるタイミングごとに書く。書かないと利用者には保存が失敗したように見える。
    /// 統計の区分と列は起動時に1回だけ読む。ゲームのフォルダと「追加の置き場」は動いている監視や登録が始めたときの値を使い続ける。
    /// 配信パネルの見た目などすぐに反映されるものは書かない。
    /// </remarks>
    public const string SavedText =
        "保存しました。変更は次のタイミングで反映されます。\n"
        + "・次回の起動時: 統計表示の区分と要約カード・内訳表の列\n"
        + "・次に開始する監視・Replay保存監視・一括登録・走査から: ゲームフォルダと追加の置き場\n"
        + "・次に開始する監視から: 被弾窓の設定";


    private readonly string configPath;

    /// <summary>ゲームのフォルダと「追加の置き場」の読み書きに使う。</summary>
    /// <remarks>
    /// この2つは<see cref="AppSettings"/>に入っていないので<see cref="ConfigStore"/>では保存できない。ゲームのフォルダは監視の子プロセスも書く。
    /// 本番の<see cref="Paths.Default"/>ではなく設定ファイルのあるフォルダから決める。診断が仮の設定ファイルを渡したときに本物の設定ファイルへ書かないようにするため。
    /// </remarks>
    private readonly Paths gamePaths;

    /// <summary>最後に読み込んだときの設定。保存ではこの値と画面の値が違う鍵の行だけを書く。</summary>
    /// <remarks>
    /// 設定画面を開いている間に走査のウィンドウや配信パネルが別の鍵を保存しても古い値で上書きしないため。
    /// この画面で変えられない鍵は<see cref="TryBuild"/>がこの値をそのまま入れるので書かれない。
    /// </remarks>
    private AppSettings opened;

    /// <summary>最後に読み込んだときの「追加の置き場」。画面で変えていなければ保存しない。その間に走査のウィンドウが足したフォルダを消さないため。</summary>
    private string[] extraReplayDirsLoaded = [];

    public AppSettingsViewModel() : this(AppSettingsSource.ConfigPath) { }

    /// <summary>読み書きする設定ファイルを指定して作る。開発用の画面確認（<c>AppSettingsFormDump</c>）が仮の設定ファイルを渡すときに使う。アプリ本体は引数のない方を使う。</summary>
    public AppSettingsViewModel(string configPath)
    {
        this.configPath = configPath;
        gamePaths = Paths.Resolve(
            Path.GetDirectoryName(Path.GetFullPath(configPath)) ?? Directory.GetCurrentDirectory());
        // 選択肢はここで1回だけ作り、設定を読み直したときは中の値だけを変える。作り直すと画面のコントロールも作り直しになる
        foreach (var name in ModeDisplay.Scopes)
            HitWindowScopes.Add(new SettingScopeChoice(name, ModeDisplay.Label(name), true));
        foreach (var section in ModeDisplay.Sections)
            StatsItems.Add(new SettingStatsChoice(StatsSections.Title(section), true));
        foreach (var kind in StreamBests.AllKinds)
        {
            StreamPanelItems.Add(new SettingCompareChoice(kind, true));
            PlayTabItems.Add(new SettingCompareChoice(kind, true));
        }
        // 設定に一覧にない色が書かれていたときだけApplyBackgroundが末尾に1つ足す
        foreach (var choice in StreamPanelViewModel.Backgrounds)
            StreamBackgrounds.Add(new SettingBackgroundChoice(choice.Label, choice.Hex));
        Backups = new BackupManagerViewModel(
            () => AppSettingsSource.HasRedirected ? gamePaths.BackupRoot : Paths.Default.BackupRoot);
        opened = AppSettingsSource.Current;
        Apply(opened);
    }

    /// <summary>ゲームのフォルダと「追加の置き場」を読み書きする場所。診断（<see cref="AppSettingsFormDump"/>）は書く前にこの値を出力し、本物の設定ファイルを指していないか確認できるようにする。</summary>
    internal Paths GamePaths => gamePaths;

    /// <summary>「走査」タブのバックアップの一覧と削除。</summary>
    /// <remarks>診断が設定ファイルを差し替えたとき（<see cref="AppSettingsSource.HasRedirected"/>）はバックアップの場所も差し替える。設定だけを差し替えると本物の<c>data\backup</c>を消せてしまう。</remarks>
    public BackupManagerViewModel Backups { get; }

    /// <summary>設定を読み直したか保存して<see cref="AppSettingsSource.Current"/>が変わった後に起きる。自動監視・Replay保存監視・配信パネルが新しい設定に合わせる。</summary>
    public event Action? Adopted;

    /// <summary>設定ファイルのパス。画面に出す。</summary>
    public string ConfigPathText => configPath;

    public string Header => L.T(Title);

    // ---- 画面の言語（ui_lang）----
    // 言語は起動時に1回だけ決めるので変えても次の起動まで反映されない。

    /// <summary>言語の選択肢。並びは<see cref="ConfigStore.UiLangWords"/>と同じ。</summary>
    public IReadOnlyList<SettingUiLangChoice> UiLangChoices { get; } =
    [
        new(ConfigStore.UiLangWords[0], () => L.T("自動（OS言語）")),
        new(ConfigStore.UiLangWords[1], () => L.T("日本語")),
        new(ConfigStore.UiLangWords[2], () => "English"),
    ];

    /// <summary>選択中の言語の番号（<see cref="UiLangChoices"/>の位置）。</summary>
    [ObservableProperty]
    public partial int UiLangIndex { get; set; }

    /// <summary>言語の行を出すか。英語の訳がそろう前（<see cref="L.EnglishReady"/>が<c>false</c>）は英語で起動したときだけ出す。日本語が混ざった画面を利用者に出さないため。</summary>
    public bool ShowUiLangRow => L.EnglishReady || L.Current == Lang.En;

    /// <summary>選択中の言語を設定ファイルに書くときの値。</summary>
    internal string UiLangWord => UiLangChoices[Math.Clamp(UiLangIndex, 0, UiLangChoices.Count - 1)].Word;

    // ---- 項目 ---------------------------------------------------------------

    /// <summary>リプレイの再生も記録するか（<c>record_replay_playback</c>）。</summary>
    [ObservableProperty]
    public partial bool RecordReplayPlayback { get; set; }

    /// <summary>中断したプレイとリプレイの履歴を残す件数（<c>history_retention_aborted</c>）。</summary>
    [ObservableProperty]
    public partial string HistoryRetentionAbortedText { get; set; } = "";

    /// <summary>最後まで終えたプレイの履歴を残す件数（<c>history_retention_completed</c>）。</summary>
    [ObservableProperty]
    public partial string HistoryRetentionCompletedText { get; set; } = "";

    /// <summary>中断したプレイとリプレイの履歴の件数に上限を設けないか。設定ファイルには件数0として書く。</summary>
    /// <remarks>オンの間は件数の欄を空にする。数が残っているとどちらが使われるのか分からないため。</remarks>
    [ObservableProperty]
    public partial bool HistoryRetentionAbortedUnlimited { get; set; }

    /// <summary>最後まで終えたプレイの履歴の件数に上限を設けないか。設定ファイルには件数0として書く。</summary>
    [ObservableProperty]
    public partial bool HistoryRetentionCompletedUnlimited { get; set; }

    partial void OnHistoryRetentionAbortedUnlimitedChanged(bool value)
    {
        if (value) HistoryRetentionAbortedText = "";
    }

    partial void OnHistoryRetentionCompletedUnlimitedChanged(bool value)
    {
        if (value) HistoryRetentionCompletedText = "";
    }

    /// <summary>被弾窓を取るか（<c>hit_windows</c>）。</summary>
    [ObservableProperty]
    public partial bool HitWindows { get; set; }

    /// <summary>被弾の前を何tick取るか（<c>hit_window_before</c>。VALID tick）。</summary>
    [ObservableProperty]
    public partial string HitWindowBeforeText { get; set; } = "";

    /// <summary>被弾の後を何tick取るか（<c>hit_window_after</c>。VALID tick）。</summary>
    [ObservableProperty]
    public partial string HitWindowAfterText { get; set; } = "";

    /// <summary>被弾窓を取る遊び方（<c>hit_window_scopes</c>）。</summary>
    public ObservableCollection<SettingScopeChoice> HitWindowScopes { get; } = [];

    /// <summary>クイックカードアタックの前後も被弾窓として取るか（<c>hit_window_quick</c>）。</summary>
    [ObservableProperty]
    public partial bool HitWindowQuick { get; set; }

    /// <summary>監視を自動で始めるか（<c>auto_monitor_on_game</c>）。</summary>
    [ObservableProperty]
    public partial bool AutoMonitorOnGame { get; set; }

    /// <summary>監視に合わせてReplay保存監視も開始・停止するか（<c>watch_replays_with_monitor</c>）。</summary>
    [ObservableProperty]
    public partial bool WatchReplaysWithMonitor { get; set; }

    /// <summary>走査前に取るバックアップを最新の1つだけ残すか（<c>backup_keep_one</c>）。</summary>
    /// <remarks>
    /// 作りかけで10分以上変わっていないバックアップも消す。
    /// 対象はこのアプリが作った<c>scan_&lt;日時&gt;</c>のフォルダだけ。利用者が自分で置いたバックアップは消さない。
    /// </remarks>
    [ObservableProperty]
    public partial bool BackupKeepOne { get; set; }

    /// <summary><see cref="ScanSaveDataBackup"/>の項目の名前。走査の終了のウィンドウもこの項目を案内するのに使う。</summary>
    public const string ScanSaveDataBackupLabel = "走査の前後でセーブデータをバックアップして比較";

    /// <summary>走査の前にゲームのセーブデータのバックアップを取り、走査の後に比べるか（<c>scan_save_data_backup</c>）。</summary>
    /// <remarks>オンでも取らない走査がある。どの走査で取るかは<see cref="TH09.Record.ScanSaveDataPolicy"/>が決める。</remarks>
    [ObservableProperty]
    public partial bool ScanSaveDataBackup { get; set; }

    /// <summary>HiganRToolのリプレイも走査するか（<c>scan_include_higan</c>）。</summary>
    [ObservableProperty]
    public partial bool ScanIncludeHigan { get; set; }

    /// <summary>thpracのリプレイも走査するか（<c>scan_include_thprac</c>）。</summary>
    [ObservableProperty]
    public partial bool ScanIncludeThprac { get; set; }

    /// <summary>HiganRTool v1.0.0以前で保存した未修復のリプレイを走査の対象から外すか（<c>scan_skip_unrepaired_higan</c>）。</summary>
    [ObservableProperty]
    public partial bool ScanSkipUnrepairedHigan { get; set; }

    /// <summary>走査中にゲームの音と描画を止めるか（<c>scan_no_draw</c>）。</summary>
    [ObservableProperty]
    public partial bool ScanNoDraw { get; set; }

    /// <summary>音と描画を止めないときの走査の速さの上限（<c>scan_fps</c>）。</summary>
    [ObservableProperty]
    public partial string ScanFpsText { get; set; } = "";

    /// <summary>音と描画を止めるときの走査の速さの上限（<c>scan_fps_no_draw</c>）。</summary>
    [ObservableProperty]
    public partial string ScanFpsNoDrawText { get; set; } = "";

    /// <summary>起動時にリプレイの一括登録を確認なしで実行するか（<c>auto_import_on_start</c>）。本体DBがなければオンでも実行しない（<see cref="DriveControlViewModel.AutoImportExisting"/>）。</summary>
    [ObservableProperty]
    public partial bool AutoImportOnStart { get; set; }

    /// <summary>ログファイルに子プロセスの出力をすべて残すか（<c>log_detail</c>）。保存するとすぐ反映される。</summary>
    [ObservableProperty]
    public partial bool LogDetail { get; set; }

    /// <summary>「ログを詳しく残す」の行を出すか。開発者版は設定に関係なくすべて残すので出さない（<see cref="LogBrief.IsDetailed"/>）。</summary>
    public bool ShowLogDetailRow => !BuildInfo.IsDev;

    /// <summary>統計タブに出す区分（<c>stats_hidden_items</c>）。</summary>
    public ObservableCollection<SettingStatsChoice> StatsItems { get; } = [];

    /// <summary>配信パネルに出す項目（<c>stream_panel_hidden_items</c>）。</summary>
    /// <remarks>配信パネルの右クリックのメニューも同じ鍵を書く（<see cref="ShellViewModel.SaveStreamSettings"/>）。設定画面を開いている間にメニューで変えてもこの値は読み直すまで変わらない。</remarks>
    public ObservableCollection<SettingCompareChoice> StreamPanelItems { get; } = [];

    /// <summary>プレイタブに出す項目（<c>play_tab_hidden_items</c>）。</summary>
    public ObservableCollection<SettingCompareChoice> PlayTabItems { get; } = [];

    // ---- 自分の名前（own_player_names）----

    /// <summary>「自分の名前」の一覧（<c>own_player_names</c>）。1つもなければ自分のリプレイかを判定しない。判定は<c>TH09.Replay.ReplayOwner</c>がする。</summary>
    public ObservableCollection<string> OwnPlayerNames { get; } = [];

    /// <summary>選択中の名前の位置。-1 = 未選択。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRemoveOwnPlayerName))]
    public partial int SelectedOwnPlayerNameIndex { get; set; } = -1;

    public bool CanRemoveOwnPlayerName
        => SelectedOwnPlayerNameIndex >= 0 && SelectedOwnPlayerNameIndex < OwnPlayerNames.Count;

    /// <summary>追加する名前の入力欄。「追加」を押すまで一覧に入らない。</summary>
    [ObservableProperty]
    public partial string OwnPlayerNameDraft { get; set; } = "";

    /// <summary>名前を追加できなかった理由。入力欄を変えると消える。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOwnPlayerNameNote))]
    public partial string OwnPlayerNameNote { get; set; } = "";

    public bool HasOwnPlayerNameNote => OwnPlayerNameNote.Length > 0;

    partial void OnOwnPlayerNameDraftChanged(string value) => OwnPlayerNameNote = "";

    /// <summary>自分の名前を大文字と小文字を区別して比べるか。設定の<c>own_name_ignore_case</c>は「区別しない」なので読み書きのときに真偽を逆にする。</summary>
    [ObservableProperty]
    public partial bool OwnNameCaseSensitive { get; set; }

    // ---- 自分のフォルダ（own_replay_dirs）と登録しないリプレイ（excluded_replays）----
    // 登録するときに使うのはTH09.Record。このクラスは値の読み書きだけをする。

    /// <summary>「自分のフォルダ」の一覧（<c>own_replay_dirs</c>）。環境変数は展開せず設定に書かれたとおりに持つ。</summary>
    public ObservableCollection<string> OwnReplayDirs { get; } = [];

    /// <summary>選択中の「自分のフォルダ」の位置。-1 = 未選択。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRemoveOwnReplayDir))]
    public partial int SelectedOwnReplayDirIndex { get; set; } = -1;

    public bool CanRemoveOwnReplayDir
        => SelectedOwnReplayDirIndex >= 0 && SelectedOwnReplayDirIndex < OwnReplayDirs.Count;

    /// <summary>「自分のフォルダ」を一覧に足す。空白だけのパスとすでにあるパスは足さない。大文字と小文字は区別しない。</summary>
    public void AddOwnReplayDir(string? path)
    {
        var trimmed = (path ?? "").Trim();
        if (trimmed.Length == 0) return;
        if (OwnReplayDirs.Any(d => string.Equals(d, trimmed, StringComparison.OrdinalIgnoreCase)))
            return;
        OwnReplayDirs.Add(trimmed);
    }

    /// <summary>選択中の「自分のフォルダ」を一覧から外す。</summary>
    [RelayCommand]
    private void RemoveOwnReplayDir()
    {
        if (!CanRemoveOwnReplayDir) return;
        OwnReplayDirs.RemoveAt(SelectedOwnReplayDirIndex);
        SelectedOwnReplayDirIndex = -1;
    }

    /// <summary>登録しないリプレイの一覧（<c>excluded_replays</c>）。</summary>
    public ObservableCollection<ExcludedReplayRow> ExcludedReplays { get; } = [];

    /// <summary>選択中の行の位置。-1 = 未選択。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRemoveExcludedReplay))]
    public partial int SelectedExcludedReplayIndex { get; set; } = -1;

    public bool CanRemoveExcludedReplay
        => SelectedExcludedReplayIndex >= 0 && SelectedExcludedReplayIndex < ExcludedReplays.Count;

    /// <summary>登録しないリプレイが1件もないときに出す文。</summary>
    public const string ExcludedEmptyText = "除外中のリプレイはありません。";

    /// <summary><see cref="ExcludedEmptyText"/>の画面に出す文字。XAMLは<c>x:Static</c>で参照するので定数の方を使うと英語の画面でも日本語になる。</summary>
    public static string ExcludedEmptyShownText => L.T(ExcludedEmptyText);

    public bool ExcludedIsEmpty => ExcludedReplays.Count == 0;

    /// <summary>選択中の行を一覧から外す。保存するとそのリプレイがまた登録されるようになる。</summary>
    [RelayCommand]
    private void RemoveExcludedReplay()
    {
        if (!CanRemoveExcludedReplay) return;
        ExcludedReplays.RemoveAt(SelectedExcludedReplayIndex);
        SelectedExcludedReplayIndex = -1;
        OnPropertyChanged(nameof(ExcludedIsEmpty));
    }

    /// <summary>登録しないリプレイの一覧だけを今の設定（<see cref="AppSettingsSource.Current"/>）から読み直す。設定画面を開くたびに呼ぶ。</summary>
    /// <remarks>
    /// リプレイタブの削除もこの一覧に足す（<see cref="ExcludedReplaysSave"/>）。古い一覧のまま保存すると足された行が消える。
    /// 保存していない変更は設定画面を閉じるときに<see cref="Reload"/>で捨てているのでここで読み直しても失われない。
    /// </remarks>
    public void RefreshExcludedReplays()
    {
        var latest = AppSettingsSource.Current.ExcludedReplays;
        // 最後に読み込んだ値も合わせる。違ったままだと利用者が変えていない一覧まで保存で書いてしまう
        opened = opened with { ExcludedReplays = latest };
        ExcludedReplays.Clear();
        foreach (var e in latest) ExcludedReplays.Add(new ExcludedReplayRow(e));
        SelectedExcludedReplayIndex = -1;
        OnPropertyChanged(nameof(ExcludedIsEmpty));
    }

    /// <summary>「基本」タブの画像を撮るために仮の値を入れる（<c>--selftest</c>）。設定ファイルには書かない。</summary>
    internal void PreviewOwnSettingsForShot(bool withData)
    {
        OwnReplayDirs.Clear();
        ExcludedReplays.Clear();
        OwnNameCaseSensitive = withData;
        if (withData)
        {
            OwnReplayDirs.Add(@"D:\TH09\自分のリプレイ");
            ExcludedReplays.Add(new ExcludedReplayRow(new ExcludedReplayEntry(
                new string('a', 64), @"D:\TH09\replay\th9_07.rpy", "2026-09-29T10:15:00+09:00")));
            ExcludedReplays.Add(new ExcludedReplayRow(new ExcludedReplayEntry(
                new string('b', 64), @"D:\TH09\他人のリプレイ\A vs B\th9_01.rpy", "2026-09-28T21:03:00+09:00")));
        }
        OnPropertyChanged(nameof(ExcludedIsEmpty));
    }

    // ---- ゲームのフォルダ・ユーザー側のデータ・追加の置き場 ----
    // 設定ファイルの[paths]にあるgame_dirとreplay_extra_dirsを読み書きする。この2つはConfigStoreではなくgamePathsで保存する（TrySave）。

    public const string GameDirUnknownText =
        "未検出です（監視で花映塚を検出すると自動で登録されます）。";

    /// <summary>「ユーザー側のデータ」のフォルダがないときに出す文。</summary>
    public const string UserDataDirNoneText =
        "見つかりません（ゲームフォルダがProgram Filesの外にある場合、通常は作成されません）。";

    /// <summary>ゲームのフォルダ。空 = 未登録。画面に入力欄はなく、フォルダを選んだときだけ変わる。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GameDirDisplayText))]
    [NotifyPropertyChangedFor(nameof(UserDataDirDisplayText))]
    [NotifyPropertyChangedFor(nameof(GameDirNote))]
    [NotifyPropertyChangedFor(nameof(HasGameDirNote))]
    public partial string GameDirText { get; set; } = "";

    public string GameDirDisplayText
        => GameDirText.Length > 0 ? GameDirText : L.T(GameDirUnknownText);

    /// <summary>最後に読み込んだときのゲームのフォルダ。画面で変えていなければ保存しない。その間に監視の子プロセスが書いた値を古い値で上書きしないため。</summary>
    private string gameDirLoaded = "";

    /// <summary>選んだフォルダに<c>th09.exe</c>がないときの注意。あれば空。</summary>
    /// <remarks>保存して読み直した後も<c>th09.exe</c>がなければ出し続ける。</remarks>
    public string GameDirNote
        => GameDirText.Length > 0 && !SafeFileExists(Path.Combine(GameDirText, "th09.exe"))
            ? L.T("このフォルダにth09.exeが見つかりません（このまま保存することもできます）。") : "";

    public bool HasGameDirNote => GameDirNote.Length > 0;

    /// <summary>選んだゲームのフォルダを入れる。選ばなかったとき（<c>null</c>か空白）は変えない。</summary>
    /// <remarks><c>th09.exe</c>がなくても拒否しない。実行ファイルの名前を変えている利用者がいるかもしれないので<see cref="GameDirNote"/>に注意を出すだけにする。</remarks>
    public void SetGameDir(string? path)
    {
        var trimmed = (path ?? "").Trim();
        if (trimmed.Length == 0) return;
        GameDirText = trimmed;
    }

    /// <summary><c>VirtualStore</c>のフォルダ。診断が差し替えるときだけ入れる。<c>null</c>なら<c>%LOCALAPPDATA%\VirtualStore</c>。</summary>
    internal string? VirtualStoreRootOverride { get; set; }

    /// <summary>「ユーザー側のデータ」のフォルダとして出す文字。保存していなくても画面で選んだゲームのフォルダから求める。</summary>
    public string UserDataDirDisplayText
    {
        get
        {
            if (GameDirText.Length == 0) return "-";
            return Paths.UserDataDirFor(GameDirText, VirtualStoreRootOverride) ?? L.T(UserDataDirNoneText);
        }
    }

    /// <summary>「追加の置き場」の一覧（<c>[paths] replay_extra_dirs</c>）。環境変数は展開せず設定に書かれたとおりに持つ（<see cref="Paths.ReplayExtraDirsRaw"/>）。</summary>
    public ObservableCollection<string> ExtraReplayDirs { get; } = [];

    /// <summary>選択中の「追加の置き場」の位置。-1 = 未選択。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRemoveExtraReplayDir))]
    public partial int SelectedExtraReplayDirIndex { get; set; } = -1;

    public bool CanRemoveExtraReplayDir
        => SelectedExtraReplayDirIndex >= 0 && SelectedExtraReplayDirIndex < ExtraReplayDirs.Count;

    /// <summary>「追加の置き場」を一覧に足す。空白だけのパスとすでにあるパスは足さない。大文字と小文字は区別しない。</summary>
    public void AddExtraReplayDir(string? path)
    {
        var trimmed = (path ?? "").Trim();
        if (trimmed.Length == 0) return;
        if (ExtraReplayDirs.Any(d => string.Equals(d, trimmed, StringComparison.OrdinalIgnoreCase)))
            return;
        ExtraReplayDirs.Add(trimmed);
    }

    /// <summary>選択中の「追加の置き場」を一覧から外す。</summary>
    [RelayCommand]
    private void RemoveExtraReplayDir()
    {
        if (!CanRemoveExtraReplayDir) return;
        ExtraReplayDirs.RemoveAt(SelectedExtraReplayDirIndex);
        SelectedExtraReplayDirIndex = -1;
    }

    private static bool SafeFileExists(string path)
    {
        try { return File.Exists(path); }
        catch (Exception) { return false; }
    }

    // ---- 内訳表の列（並び・表示非表示・区切り）----
    // 項目と区切りを混ぜた1本の一覧にしている。区切りの位置を別に持つと項目を動かすたびに区切りの位置も直すことになる。

    /// <summary>統計の設定のページ。区分ごとに1つあり、並びは<see cref="ModeDisplay.Sections"/>と同じ。</summary>
    public ObservableCollection<SettingColumnPage> StatsPages { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatsColumns))]
    public partial int SelectedStatsPageIndex { get; set; }

    partial void OnSelectedStatsPageIndexChanged(int value)
    {
        for (var i = 0; i < StatsPages.Count; i++) StatsPages[i].IsCurrent = i == value;
        // 行の番号はページごとに別の行を指すので選択を外す
        SelectedColumnIndex = -1;
        NotifyColumnState();
    }

    [RelayCommand]
    private void SelectStatsPage(SettingColumnPage? page)
    {
        var at = page is null ? -1 : StatsPages.IndexOf(page);
        if (at >= 0) SelectedStatsPageIndex = at;
    }

    /// <summary>表示しているページの一覧。節ごとに見出しと、その節の項目と区切りが並ぶ。</summary>
    /// <remarks>保存では行の並びを<c>stats_column_order</c>に、チェックを外した項目を<c>stats_hidden_columns</c>に書く。</remarks>
    public ObservableCollection<SettingColumnEntry> StatsColumns
        => SelectedStatsPageIndex >= 0 && SelectedStatsPageIndex < StatsPages.Count
            ? StatsPages[SelectedStatsPageIndex].Rows : [];

    /// <summary>選択中の行の位置。-1 = 未選択。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedColumn))]
    [NotifyPropertyChangedFor(nameof(CanMoveColumnUp))]
    [NotifyPropertyChangedFor(nameof(CanMoveColumnDown))]
    [NotifyPropertyChangedFor(nameof(CanRemoveSeparator))]
    [NotifyPropertyChangedFor(nameof(CanRenameSeparator))]
    [NotifyPropertyChangedFor(nameof(CanAddSeparator))]
    [NotifyPropertyChangedFor(nameof(SelectedSeparatorName))]
    public partial int SelectedColumnIndex { get; set; } = -1;

    public SettingColumnEntry? SelectedColumn
        => SelectedColumnIndex >= 0 && SelectedColumnIndex < StatsColumns.Count
            ? StatsColumns[SelectedColumnIndex] : null;

    /// <summary>選択中の行を上へ動かせるか。動かせない理由は<see cref="StatsColumnsNote"/>が画面に出す。</summary>
    public bool CanMoveColumnUp => CanSwap(SelectedColumnIndex, -1);

    public bool CanMoveColumnDown => CanSwap(SelectedColumnIndex, 1);

    public bool CanRemoveSeparator => SelectedColumn is { IsSeparator: true, IsPinned: false };

    public bool CanRenameSeparator => SelectedColumn is { CanRename: true };

    /// <summary>区切りを足せるか。選択中の行と同じ節に足すので行を選んでいないときと見出しを選んでいるときは足せない。</summary>
    public bool CanAddSeparator => SelectedColumn is { IsHeading: false };

    /// <summary><paramref name="at"/>の行と、<paramref name="delta"/>だけ離れた行を入れ替えられるか。同じ節の動かせる行どうしに限る。</summary>
    private bool CanSwap(int at, int delta)
    {
        if (SelectedColumn is not { IsMovable: true } row) return false;
        var to = at + delta;
        if (to < 0 || to >= StatsColumns.Count) return false;
        var other = StatsColumns[to];
        return other.IsMovable && other.Part == row.Part;
    }

    /// <summary>選択中の区切りの名前。名前の入力欄が使う。</summary>
    /// <remarks>区切り以外を選んでいるときは空を返し、入力も無視する。入力欄を<see cref="SelectedColumn"/>の名前に直接つなぐと項目の名前まで書き換わってしまう。</remarks>
    public string SelectedSeparatorName
    {
        get => SelectedColumn is { IsSeparator: true } e ? e.Name : "";
        set
        {
            if (SelectedColumn is not { IsSeparator: true } e || e.Name == value) return;
            e.Name = value;
            OnPropertyChanged();
        }
    }

    /// <summary>行を動かせない・消せない理由を説明する文。</summary>
    public const string StatsColumnsNote =
        "小見出しをまたぐ移動はできません。各段の内訳表の一番上の区切りは移動・削除できません（名前のみ変更できます）。"
        + "要約カードの区切りは線だけで、名前は付きません。行の名前の列（自キャラ・面など）は常に左端に固定されるため、この一覧には含まれません。";

    public string StatsColumnsNoteText => L.T(StatsColumnsNote);

    /// <summary>足した区切りに最初に付ける名前。</summary>
    public const string NewSeparatorName = "区切り";

    // ---- 配信パネルの見た目（stream_mode）----
    // 配信パネルの右クリックのメニューも同じ鍵を書く。両方で変えたときは後から保存した方の値が残る。
    // 保存すると開いている配信パネルにもすぐ反映される（ShellViewModel.CreateがAdoptedを受け取る）。

    /// <summary>配信パネルの幅（px。<c>stream_mode.width</c>）。</summary>
    [ObservableProperty]
    public partial string StreamWidthText { get; set; } = "";

    /// <summary>配信パネルの高さ（px。<c>stream_mode.height</c>）。</summary>
    [ObservableProperty]
    public partial string StreamHeightText { get; set; } = "";

    /// <summary>配信パネルの文字の倍率（<c>stream_mode.font_scale</c>）。</summary>
    [ObservableProperty]
    public partial string StreamFontScaleText { get; set; } = "";

    /// <summary>配信パネルの背景色の選択肢（<c>stream_mode.bg</c>）。</summary>
    /// <remarks>設定に<see cref="StreamPanelViewModel.Backgrounds"/>にない色が書かれていたらその色を末尾に足す。足さずに別の色を選ぶと設定画面で保存しただけで背景色が変わってしまう。</remarks>
    public ObservableCollection<SettingBackgroundChoice> StreamBackgrounds { get; } = [];

    /// <summary>選択中の背景色の位置（<see cref="StreamBackgrounds"/>）。</summary>
    [ObservableProperty]
    public partial int StreamBackgroundIndex { get; set; }

    /// <summary>配信パネルを常に手前に出すか（<c>stream_mode.topmost</c>）。</summary>
    [ObservableProperty]
    public partial bool StreamTopmost { get; set; }

    /// <summary>配信パネルを枠なしで表示するか（<c>stream_mode.borderless</c>）。</summary>
    [ObservableProperty]
    public partial bool StreamBorderless { get; set; }

    // ---- 目標（stream_targets）----
    // TargetとWRは利用者が入力する。1件はモード・難易度・自キャラ・面・ラウンドの組で決まる。
    // すべて並べると12,096行（モード3 × 難易度4 × 自キャラ16 × 面9 × 行7）になるのでボタンで選んだ1面だけを表示する。
    // 入力した文字は数に直さずに持ち、保存するときに読む。
    // 画面のボタンにない難易度・面・ラウンドが設定に書かれていてもtargetCellsに残し、保存で書き戻す。

    /// <summary>入力されたTargetとWRの文字。面全体・マッチ全体の行と、面のないMatchの行では<c>Stage</c>と<c>Round</c>の<c>null</c>を<see cref="WholeKey"/>に置き換える。</summary>
    private readonly Dictionary<(long Mode, long Difficulty, long Character, long Stage, long Round),
                                (string Target, string Wr)> targetCells = [];

    /// <summary>入力された面ごとのクリアボーナスの文字。</summary>
    private readonly Dictionary<(long Mode, long Difficulty, long Character, long Stage), string>
        targetBonuses = [];

    /// <summary>面・ラウンドの<c>null</c>の代わりに辞書の鍵に使う番号。面もラウンドも1から始まるので0とは重ならない。</summary>
    private const long WholeKey = 0;

    /// <summary>モードを選ぶボタン。</summary>
    public ObservableCollection<SettingTargetChip> TargetModes { get; } = [];

    /// <summary>難易度を選ぶボタン。モードによって数が変わる。</summary>
    public ObservableCollection<SettingTargetChip> TargetDifficulties { get; } = [];

    /// <summary>自キャラを選ぶボタン。</summary>
    public ObservableCollection<SettingTargetChip> TargetCharacters { get; } = [];

    /// <summary>面を選ぶボタン。Matchには面がないので空になる。</summary>
    public ObservableCollection<SettingTargetChip> TargetStages { get; } = [];

    /// <summary>表示している表の行。1行目が面全体（Matchではマッチ全体）で、続けてR1から並ぶ。</summary>
    public ObservableCollection<SettingTargetRow> TargetRows { get; } = [];

    [ObservableProperty]
    public partial long TargetMode { get; set; } = StreamTargetForm.StoryMode;

    [ObservableProperty]
    public partial long TargetDifficulty { get; set; }

    [ObservableProperty]
    public partial long TargetCharacter { get; set; }

    /// <summary>選択中の面。Matchでは使わない。</summary>
    [ObservableProperty]
    public partial long TargetStage { get; set; } = 1;

    /// <summary>選択中の面のクリアボーナスの入力欄。</summary>
    [ObservableProperty]
    public partial string TargetClearBonusText { get; set; } = "";

    public bool HasTargetStages => TargetStages.Count > 0;

    public bool HasTargetClearBonus => StreamTargetForm.HasClearBonus(TargetMode);

    /// <summary>どの目標を入力しているかと入力する値の単位。</summary>
    public string TargetWhereText
    {
        get
        {
            var where = TargetPlaceText(TargetMode, TargetDifficulty, TargetCharacter,
                                        StreamTargetForm.HasClearBonus(TargetMode) ? TargetStage : null);
            return L.T("{0}（単位: {1}）", where, StreamTargetForm.UnitLabel(TargetMode));
        }
    }

    /// <summary>目標の場所の名前。<c>Story / Lunatic / 霊夢 / S7</c>の形にする。</summary>
    private static string TargetPlaceText(long mode, long difficulty, long character, long? stage)
    {
        var text = StreamTargetForm.ModeLabel(mode)
                   + " / " + StreamTargetForm.DifficultyLabel(difficulty)
                   + " / " + ReplayLabels.Character((int)character);
        return stage is long s ? text + " / S" + s.ToString(CultureInfo.InvariantCulture) : text;
    }

    /// <summary>Story / Extraで入力する値の説明。</summary>
    public const string TargetNote =
        "Target・WRには「クリアボーナスを除いた値」を入力します。"
        + "クリアボーナスを入力すると、その行の下に「見たまま（除いた値 ＋ CB）」が表示されます。"
        + "空欄は未入力として扱います（配信パネル・プレイタブでは「—」）。";

    /// <summary>Matchで入力する値の説明。</summary>
    public const string TargetNoteMatch =
        "Target・WRは秒で入力します（配信パネル・プレイタブでは 分:秒 で表示されます）。"
        + "空欄は未入力として扱います（配信パネル・プレイタブでは「—」）。";

    public string TargetNoteText =>
        L.T(StreamTargetForm.HasClearBonus(TargetMode) ? TargetNote : TargetNoteMatch);

    // ---- 画面に出す知らせ -----------------------------------------------------

    /// <summary>設定ファイルの値をそのまま使えなかったことの一覧。1行に1件。空なら全部そのまま使っている。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotes))]
    public partial string NotesText { get; set; } = "";

    public bool HasNotes => NotesText.Length > 0;

    /// <summary>保存の結果の文。まだ保存していなければ空。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSaveResult))]
    public partial string SaveResultText { get; set; } = "";

    public bool HasSaveResult => SaveResultText.Length > 0;

    /// <summary>直前の<see cref="TrySave"/>で、保存はできたが設定ファイルに消せない行が残ったかどうか。残った行は利用者が設定ファイルを直接修正する。</summary>
    internal bool SaveWarned { get; private set; }

    // ---- 押したとき ----------------------------------------------------------

    /// <summary>ゲームのフォルダと「追加の置き場」だけをファイルから読み直す。設定画面を開くたびに呼ぶ。</summary>
    /// <remarks>
    /// 走査のウィンドウも「追加の置き場」に足す。古い一覧のまま保存すると足されたフォルダが消える。
    /// 全部を読み直す<see cref="Reload"/>は<see cref="Adopted"/>を起こして監視や配信パネルにも影響するので使わない。
    /// </remarks>
    public void RefreshReplayFolders()
    {
        GameDirText = gamePaths.ReadGameDir() ?? "";
        gameDirLoaded = GameDirText;
        ExtraReplayDirs.Clear();
        foreach (var dir in gamePaths.ReplayExtraDirsRaw()) ExtraReplayDirs.Add(dir);
        extraReplayDirsLoaded = [.. ExtraReplayDirs];
        SelectedExtraReplayDirIndex = -1;
    }

    /// <summary>監視の子プロセスが登録したゲームのフォルダだけを読み直す。未登録なら何もしない。入力中のほかの値は変えない。</summary>
    internal void PickUpRegisteredGameDir()
    {
        if (gamePaths.ReadGameDir() is not { Length: > 0 } dir) return;
        GameDirText = dir;
        gameDirLoaded = dir;
    }

    /// <summary>画面で変えた値を捨て、設定ファイルから読み直す。</summary>
    [RelayCommand]
    private void Reload()
    {
        var settings = ConfigStore.Load(configPath);
        AppSettingsSource.Adopt(settings);
        Apply(settings);
        Adopted?.Invoke();
        SaveResultText = "";
    }

    /// <summary>設定画面の「保存」。</summary>
    [RelayCommand]
    private void Save() => TrySave();

    /// <summary>画面の値を設定ファイルに保存し、読み直して画面に反映する。初回設定の保存も使う。</summary>
    /// <remarks>
    /// 1. 画面の値から<see cref="AppSettings"/>を作る。読めない値があれば何も書かずに終わる
    /// 2. 読み込んだときから変わった鍵を書く
    /// 3. ゲームのフォルダと「追加の置き場」を画面で変えたときだけ書く
    /// 4. ファイルを読み直して画面に入れる。範囲外の値を直した結果も画面に出る
    /// 3だけ失敗したときは<c>false</c>を返すが、2で書いた分は保存されている。
    /// </remarks>
    /// <returns>保存できたかどうか。消せない行が残っただけのとき（<see cref="SaveWarned"/>）も<c>true</c>。<c>false</c>なら<see cref="SaveResultText"/>に理由が入る。</returns>
    internal bool TrySave()
    {
        SaveWarned = false;
        if (!TryBuild(out var settings, out var error))
        {
            SaveResultText = L.T("保存を中止しました: {0}", error);
            return false;
        }
        var outcome = ConfigStore.Save(configPath, opened, settings);
        if (!outcome.Written)
        {
            // 理由はConfigStoreが作る日本語の文なので英語の画面でも理由の部分は日本語になる
            SaveResultText = L.T("保存を中止しました: {0}", outcome.Reason ?? "");
            return false;
        }
        var failed = new List<string>();
        if (GameDirText.Length > 0
            && !string.Equals(GameDirText, gameDirLoaded, StringComparison.OrdinalIgnoreCase)
            && gamePaths.WriteGameDir(GameDirText).Error is { } gameDirError)
            failed.Add(gameDirError);
        // 書く側（WriteReplayExtraDirs）は今のファイルと比べるだけなので画面で変えたかはここで見る
        if (!ExtraReplayDirs.SequenceEqual(extraReplayDirsLoaded, StringComparer.Ordinal)
            && gamePaths.WriteReplayExtraDirs(ExtraReplayDirs).Error is { } extraError)
            failed.Add(extraError);
        var saved = ConfigStore.Load(configPath);
        AppSettingsSource.Adopt(saved);
        Apply(saved);
        // 受け取る側が新しい値を読めるように画面へ入れ終わってから知らせる
        Adopted?.Invoke();
        if (failed.Count > 0)
        {
            SaveResultText = L.T("ゲームフォルダ・追加の置き場を保存できませんでした: {0}",
                                 string.Join(" / ", failed.Distinct(StringComparer.Ordinal)));
            return false;
        }
        SaveWarned = outcome.Refused.Count > 0;
        SaveResultText = !SaveWarned
            ? L.T(SavedText)
            : L.T(SavedText) + "\n" + L.T("次の行を削除できませんでした。設定ファイルを直接修正してください: {0}",
                                           string.Join(" / ", outcome.Refused));
        return true;
    }

    // ---- 自分の名前の追加と削除（ファイルには書かない）----

    /// <summary>入力欄の名前を「自分の名前」に足す。空の名前とすでにある名前は足さない。</summary>
    /// <remarks>
    /// 判定に使うときに<c>TH09.Replay.ReplayOwner.OwnNames</c>が空白と重複をもう一度除く。
    /// あちらはU+001C〜U+001Fも空白として除くが<c>TH09.Shell</c>からは呼べないのでここでは<c>string.Trim()</c>で済ませる。
    /// </remarks>
    [RelayCommand]
    private void AddOwnPlayerName()
    {
        var trimmed = OwnPlayerNameDraft.Trim();
        if (trimmed.Length == 0)
        {
            OwnPlayerNameNote = L.T("名前を入力してください（空欄・空白のみは追加できません）。");
            return;
        }
        if (OwnPlayerNames.Contains(trimmed, StringComparer.Ordinal))
        {
            OwnPlayerNameNote = L.T("同じ名前が既に登録されています: {0}", trimmed);
            return;
        }
        OwnPlayerNames.Add(trimmed);
        OwnPlayerNameDraft = "";
        OwnPlayerNameNote = "";
    }

    /// <summary>選択中の名前を一覧から外す。</summary>
    [RelayCommand]
    private void RemoveOwnPlayerName()
    {
        if (!CanRemoveOwnPlayerName) return;
        OwnPlayerNames.RemoveAt(SelectedOwnPlayerNameIndex);
        SelectedOwnPlayerNameIndex = -1;
    }

    // ---- 目標の表の切り替え（ファイルには書かない）----

    [RelayCommand]
    private void SelectTargetMode(SettingTargetChip? chip)
    {
        if (chip is null || chip.Value == TargetMode) return;
        StashTargetRows();
        TargetMode = chip.Value;
        // モードによって選べる難易度が違う（Extraは1つだけ）ので今の難易度を選べなければ先頭にする
        var diffs = StreamTargetForm.DifficultiesOf(TargetMode);
        if (!diffs.Contains(TargetDifficulty)) TargetDifficulty = diffs[0];
        FillTargetChips();
        FillTargetRows();
    }

    [RelayCommand]
    private void SelectTargetDifficulty(SettingTargetChip? chip)
    {
        if (chip is null || chip.Value == TargetDifficulty) return;
        StashTargetRows();
        TargetDifficulty = chip.Value;
        FillTargetChips();
        FillTargetRows();
    }

    [RelayCommand]
    private void SelectTargetCharacter(SettingTargetChip? chip)
    {
        if (chip is null || chip.Value == TargetCharacter) return;
        StashTargetRows();
        TargetCharacter = chip.Value;
        FillTargetChips();
        FillTargetRows();
    }

    [RelayCommand]
    private void SelectTargetStage(SettingTargetChip? chip)
    {
        if (chip is null || chip.Value == TargetStage) return;
        StashTargetRows();
        TargetStage = chip.Value;
        FillTargetChips();
        FillTargetRows();
    }

    /// <summary>表示している表の入力を空にする。ほかの面やモードの入力は消さない。</summary>
    [RelayCommand]
    private void ClearTargetPage()
    {
        foreach (var row in TargetRows) { row.TargetText = ""; row.WrText = ""; }
        TargetClearBonusText = "";
        StashTargetRows();
        RefreshTargetHints();
    }

    // ---- 統計の列の並べ替え ----

    [RelayCommand]
    private void MoveColumnUp() => MoveColumn(-1);

    [RelayCommand]
    private void MoveColumnDown() => MoveColumn(1);

    /// <summary>選択中の行の後ろに区切りを足し、その区切りを選択する。</summary>
    /// <remarks>前には足さない。内訳表の先頭の区切りより前に入ってしまうことがあるため。</remarks>
    [RelayCommand]
    private void AddColumnSeparator()
    {
        if (SelectedColumn is not { IsHeading: false } row) return;
        var at = SelectedColumnIndex + 1;
        // 要約カードの区切りには名前を出す場所がない
        var name = row.Part.Cards ? "" : UnusedSeparatorName(row.Part);
        StatsColumns.Insert(at, new SettingColumnEntry(row.Part, name, isSeparator: true,
                                                       where: "", isShown: true));
        SelectedColumnIndex = at;
        NotifyColumnState();
    }

    /// <summary>足す区切りに付ける、同じ節でまだ使っていない名前（<c>区切り</c> / <c>区切り 2</c>など）。</summary>
    /// <remarks>
    /// <see cref="StatsLayout.Apply"/>は前の列と名前が違う所に線を引く。同じ名前の区切りが続くと線が1本になり、足しても何も変わらないように見える。
    /// 利用者が後から同じ名前に変えるのは止めない。
    /// </remarks>
    private string UnusedSeparatorName(StatsLayoutPart part)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in StatsColumns)
        {
            if (row.IsSeparator && row.Part == part) used.Add(row.Name);
        }
        if (!used.Contains(NewSeparatorName)) return NewSeparatorName;
        for (var n = 2; ; n++)
        {
            var name = NewSeparatorName + " " + n.ToString(CultureInfo.InvariantCulture);
            if (!used.Contains(name)) return name;
        }
    }

    /// <summary>選択中の区切りを消す。内訳表の先頭の区切りは消せない。</summary>
    [RelayCommand]
    private void RemoveColumnSeparator()
    {
        if (!CanRemoveSeparator) return;
        var at = SelectedColumnIndex;
        StatsColumns.RemoveAt(at);
        SelectedColumnIndex = Math.Min(at, StatsColumns.Count - 1);
        NotifyColumnState();
    }

    /// <summary>表示しているページの並びと表示する項目を既定に戻す。ほかのページは変えない。</summary>
    [RelayCommand]
    private void ResetColumns()
    {
        if (SelectedStatsPageIndex < 0 || SelectedStatsPageIndex >= StatsPages.Count) return;
        var page = StatsPages[SelectedStatsPageIndex];
        FillPage(page, StatsOrderMap.Empty, StatsOrderMap.Empty);
        SelectedColumnIndex = -1;
        NotifyColumnState();
    }

    private void MoveColumn(int delta)
    {
        if (!CanSwap(SelectedColumnIndex, delta)) return;
        var at = SelectedColumnIndex;
        var to = at + delta;
        StatsColumns.Move(at, to);
        SelectedColumnIndex = to;
        NotifyColumnState();
    }

    /// <summary>選択中の行によって変わる値を画面に読み直させる。</summary>
    /// <remarks><see cref="StatsColumns"/>は含めない。知らせると画面が一覧を入れ直して選択が外れるため。</remarks>
    private void NotifyColumnState()
    {
        OnPropertyChanged(nameof(SelectedColumn));
        OnPropertyChanged(nameof(CanMoveColumnUp));
        OnPropertyChanged(nameof(CanMoveColumnDown));
        OnPropertyChanged(nameof(CanRemoveSeparator));
        OnPropertyChanged(nameof(CanRenameSeparator));
        OnPropertyChanged(nameof(CanAddSeparator));
        OnPropertyChanged(nameof(SelectedSeparatorName));
    }

    // ---- 中身 ---------------------------------------------------------------

    /// <summary>設定の値を画面に入れる。</summary>
    private void Apply(AppSettings s)
    {
        opened = s;
        RecordReplayPlayback = s.RecordReplayPlayback;
        HistoryRetentionAbortedUnlimited = s.HistoryRetentionAborted == 0;
        HistoryRetentionAbortedText = Retention(s.HistoryRetentionAborted);
        HistoryRetentionCompletedUnlimited = s.HistoryRetentionCompleted == 0;
        HistoryRetentionCompletedText = Retention(s.HistoryRetentionCompleted);
        HitWindows = s.HitWindows;
        HitWindowBeforeText = Num(s.HitWindowBefore);
        HitWindowAfterText = Num(s.HitWindowAfter);
        foreach (var scope in HitWindowScopes)
            scope.IsOn = s.HitWindowScopes.TryGetValue(scope.Name, out var on) && on;
        HitWindowQuick = s.HitWindowQuick;
        AutoMonitorOnGame = s.AutoMonitorOnGame;
        WatchReplaysWithMonitor = s.WatchReplaysWithMonitor;
        BackupKeepOne = s.BackupKeepOne;
        ScanSaveDataBackup = s.ScanSaveDataBackup;
        ScanIncludeHigan = s.ScanIncludeHigan;
        ScanIncludeThprac = s.ScanIncludeThprac;
        ScanSkipUnrepairedHigan = s.ScanSkipUnrepairedHigan;
        ScanNoDraw = s.ScanNoDraw;
        ScanFpsText = Num(s.ScanFps);
        ScanFpsNoDrawText = Num(s.ScanFpsNoDraw);
        AutoImportOnStart = s.AutoImportOnStart;
        LogDetail = s.LogDetail;
        // ConfigStore.Loadが決まった値以外をautoに直しているので見つからないことはふつうない
        UiLangIndex = Math.Max(0, Array.IndexOf(ConfigStore.UiLangWords, s.UiLang));
        var hidden = s.StatsHiddenItems.ToHashSet(StringComparer.Ordinal);
        foreach (var item in StatsItems) item.IsShown = !hidden.Contains(item.Label);
        ApplyCompare(StreamPanelItems, s.StreamPanelHiddenItems);
        ApplyCompare(PlayTabItems, s.PlayTabHiddenItems);
        ApplyColumns(s.StatsColumnOrder, s.StatsHiddenColumns);
        StreamWidthText = Num(s.StreamMode.Width);
        StreamHeightText = Num(s.StreamMode.Height);
        StreamFontScaleText = s.StreamMode.FontScale.ToString(CultureInfo.InvariantCulture);
        ApplyBackground(s.StreamMode.Background);
        StreamTopmost = s.StreamMode.Topmost;
        StreamBorderless = s.StreamMode.Borderless;
        ApplyTargets(s.StreamTargets);
        // 空白や重複も直さずに設定に書かれたとおりに見せる
        OwnPlayerNames.Clear();
        foreach (var name in s.OwnPlayerNames) OwnPlayerNames.Add(name);
        // 読み直すと同じ番号が別の名前を指すことがあるので選択を外す
        SelectedOwnPlayerNameIndex = -1;
        OwnPlayerNameDraft = "";
        OwnPlayerNameNote = "";
        OwnNameCaseSensitive = !s.OwnNameIgnoreCase;
        OwnReplayDirs.Clear();
        foreach (var dir in s.OwnReplayDirs) OwnReplayDirs.Add(dir);
        SelectedOwnReplayDirIndex = -1;
        ExcludedReplays.Clear();
        foreach (var e in s.ExcludedReplays) ExcludedReplays.Add(new ExcludedReplayRow(e));
        SelectedExcludedReplayIndex = -1;
        OnPropertyChanged(nameof(ExcludedIsEmpty));
        RefreshReplayFolders();
        // 鍵が書かれていないだけの項目は件数だけを出す。設定が空の配布版を初めて開いたときに20行近く並ぶのを避けるため。
        // 設定ファイルそのものがないときは既定値で動くことを知らせる行が別にあるので件数も出さない
        var missing = s.Notes.Count(n => n.Kind == ConfigStore.NoteMissing);
        var shown = s.Notes.Where(n => n.Kind != ConfigStore.NoteMissing).Select(SettingNoteText.Of).ToList();
        if (missing > 0 && !s.Notes.Any(n => n.Kind == ConfigStore.NoteUnreadable))
            shown.Add(L.T("設定ファイルに記載のない{0}項目は、既定値で動作しています。", missing));
        NotesText = string.Join("\n", shown);
    }

    // ---- 目標（stream_targets）の当てはめ ----

    /// <summary>設定から読んだ目標の表を画面に入れる。</summary>
    private void ApplyTargets(IReadOnlyList<StreamTargetEntry> entries)
    {
        targetCells.Clear();
        targetBonuses.Clear();
        foreach (var e in entries)
        {
            var stage = e.Stage ?? WholeKey;
            var round = e.Round ?? WholeKey;
            // 同じ鍵の行が2つあったら後の行を使う（StreamTargets.Lookupと同じ）
            targetCells[(e.Mode, e.Difficulty, e.Character, stage, round)] =
                (StreamTargetForm.Format(e.Mode, e.Target), StreamTargetForm.Format(e.Mode, e.Wr));
            if (e.ClearBonus is long cb)
                targetBonuses[(e.Mode, e.Difficulty, e.Character, stage)] =
                    StreamTargetForm.FormatClearBonus(cb);
        }
        // 選択中のモード・難易度・自キャラ・面はそのまま残す。保存するたびに先頭の表へ戻らないようにするため
        var diffs = StreamTargetForm.DifficultiesOf(TargetMode);
        if (!diffs.Contains(TargetDifficulty)) TargetDifficulty = diffs[0];
        FillTargetChips();
        FillTargetRows();
    }

    /// <summary>表を選ぶボタンとモードで変わる説明の文を更新する。</summary>
    private void FillTargetChips()
    {
        Fill(TargetModes, StreamTargetForm.Modes, StreamTargetForm.ModeLabel, TargetMode);
        Fill(TargetDifficulties, StreamTargetForm.DifficultiesOf(TargetMode),
             StreamTargetForm.DifficultyLabel, TargetDifficulty);
        Fill(TargetCharacters, [.. ReplayLabels.DisplayOrder.Select(x => (long)x)],
             v => ReplayLabels.Character((int)v), TargetCharacter);
        Fill(TargetStages, StreamTargetForm.StagesOf(TargetMode),
             v => "S" + v.ToString(CultureInfo.InvariantCulture), TargetStage);
        OnPropertyChanged(nameof(HasTargetStages));
        OnPropertyChanged(nameof(HasTargetClearBonus));
        OnPropertyChanged(nameof(TargetWhereText));
        OnPropertyChanged(nameof(TargetNoteText));

        static void Fill(ObservableCollection<SettingTargetChip> into, IReadOnlyList<long> values,
                         Func<long, string> label, long current)
        {
            // 並びが同じなら作り直さない。作り直すと押すたびに画面のコントロールも作り直しになる
            var same = into.Count == values.Count;
            if (same)
            {
                for (var i = 0; i < values.Count; i++)
                    if (into[i].Value != values[i]) { same = false; break; }
            }
            if (!same)
            {
                into.Clear();
                foreach (var v in values) into.Add(new SettingTargetChip(v, label(v)));
            }
            foreach (var chip in into) chip.IsCurrent = chip.Value == current;
        }
    }

    /// <summary>選択中の表の入力を<see cref="TargetRows"/>に入れる。</summary>
    private void FillTargetRows()
    {
        var max = StreamTargetForm.MaxRoundOf(TargetMode);
        // 行数はモードでしか変わらないので同じなら行を作り直さずに文字だけを入れ替える
        if (TargetRows.Count != max + 1)
        {
            foreach (var row in TargetRows) row.PropertyChanged -= OnTargetRowChanged;
            TargetRows.Clear();
            TargetRows.Add(NewRow(null));
            for (var r = 1L; r <= max; r++) TargetRows.Add(NewRow(r));
        }
        foreach (var row in TargetRows)
        {
            var cell = CellOf(row.Round);
            row.TargetText = cell.Target;
            row.WrText = cell.Wr;
        }
        TargetClearBonusText =
            targetBonuses.TryGetValue(StageKey(), out var cb) ? cb : "";
        RefreshTargetHints();

        SettingTargetRow NewRow(long? round)
        {
            var row = new SettingTargetRow(round, StreamTargetForm.RoundLabel(TargetMode, round));
            row.PropertyChanged += OnTargetRowChanged;
            return row;
        }
    }

    /// <summary>表示している表の入力を<see cref="targetCells"/>と<see cref="targetBonuses"/>に戻す。</summary>
    /// <remarks>表を切り替える前と保存する前に必ず呼ぶ。呼ばないと表示していた表の入力が消える。TargetもWRも空の行は辞書から消す。</remarks>
    private void StashTargetRows()
    {
        foreach (var row in TargetRows)
        {
            var key = CellKey(row.Round);
            if (row.TargetText.Length == 0 && row.WrText.Length == 0) targetCells.Remove(key);
            else targetCells[key] = (row.TargetText, row.WrText);
        }
        var stage = StageKey();
        if (TargetClearBonusText.Length == 0 || !StreamTargetForm.HasClearBonus(TargetMode))
            targetBonuses.Remove(stage);
        else targetBonuses[stage] = TargetClearBonusText;
    }

    /// <summary>行ごとの<see cref="SettingTargetRow.Hint"/>を作り直す。</summary>
    /// <remarks>
    /// Story / Extra: 入力した値にクリアボーナスを足した値。どちらかが未入力か読めなければ空
    /// Match: 入力した秒を配信パネルと同じ形（<c>01:30.5</c>）にした文字
    /// </remarks>
    private void RefreshTargetHints()
    {
        _ = StreamTargetForm.TryParseClearBonus(TargetClearBonusText, "", out var cb, out _);
        foreach (var row in TargetRows)
        {
            _ = StreamTargetForm.TryParse(TargetMode, row.TargetText, "", out var t, out _);
            _ = StreamTargetForm.TryParse(TargetMode, row.WrText, "", out var w, out _);
            var parts = new List<string>(2);
            if (HintOf(t) is string ts) parts.Add(StreamBests.KindTarget + " " + ts);
            if (HintOf(w) is string ws) parts.Add(StreamBests.KindWr + " " + ws);
            row.Hint = parts.Count == 0
                ? "" : StreamTargetForm.HintLabel(TargetMode) + string.Join("  ", parts);
        }

        string? HintOf(long? raw) => StreamTargetForm.HasClearBonus(TargetMode)
            ? StreamTargetForm.WithClearBonus(TargetMode, raw, cb)
            : StreamTargetForm.PanelText(TargetMode, raw);
    }

    private void OnTargetRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SettingTargetRow.TargetText) or nameof(SettingTargetRow.WrText))
            RefreshTargetHints();
    }

    partial void OnTargetClearBonusTextChanged(string value) => RefreshTargetHints();

    private (long, long, long, long, long) CellKey(long? round) =>
        (TargetMode, TargetDifficulty, TargetCharacter,
         StreamTargetForm.HasClearBonus(TargetMode) ? TargetStage : WholeKey, round ?? WholeKey);

    private (long, long, long, long) StageKey() =>
        (TargetMode, TargetDifficulty, TargetCharacter,
         StreamTargetForm.HasClearBonus(TargetMode) ? TargetStage : WholeKey);

    private (string Target, string Wr) CellOf(long? round) =>
        targetCells.TryGetValue(CellKey(round), out var cell) ? cell : ("", "");

    /// <summary>隠す項目の一覧を選択肢に反映する。</summary>
    private static void ApplyCompare(IEnumerable<SettingCompareChoice> items,
                                     IReadOnlyList<string> hidden)
    {
        var visible = new HashSet<string>(StreamBests.Visible(hidden), StringComparer.Ordinal);
        foreach (var item in items) item.IsShown = visible.Contains(item.Kind);
    }

    /// <summary>設定の並びと隠す項目を全ページの一覧に入れる。</summary>
    /// <remarks>表示していないページも保存で書くので全ページを作る。</remarks>
    private void ApplyColumns(StatsOrderMap order, StatsOrderMap hidden)
    {
        if (StatsPages.Count == 0)
        {
            foreach (var section in ModeDisplay.Sections)
                StatsPages.Add(new SettingColumnPage(section, StatsSections.Title(section)));
        }
        // 保存しても選択中の行が変わらないようにする
        var keep = SelectedColumnIndex;
        foreach (var page in StatsPages) FillPage(page, order, hidden);
        var count = StatsColumns.Count;
        SelectedColumnIndex = count == 0 ? -1 : Math.Clamp(keep, -1, count - 1);
        for (var i = 0; i < StatsPages.Count; i++) StatsPages[i].IsCurrent = i == SelectedStatsPageIndex;
        NotifyColumnState();
    }

    /// <summary>1ページの一覧を作り直す。節ごとに見出しを置き、その後に設定の並び（なければ既定の並び）を置く。</summary>
    /// <remarks>
    /// 設定の並びを次のように直す。
    /// 内訳表の先頭が区切りでなければ「総合」の区切りを足す。要約カードには足さない（左端に線を引かないため）。
    /// 同じ項目が2回あれば後の方を捨てる。
    /// 設定にない項目は末尾に足す。アプリの更新で増えた項目が見えなくなるのを防ぐため。
    /// どの表にもない名前も残す。捨てると設定画面で保存しただけで設定ファイルから消えてしまう。
    /// </remarks>
    private void FillPage(SettingColumnPage page, StatsOrderMap order, StatsOrderMap hidden)
    {
        var rows = new List<SettingColumnEntry>();
        foreach (var part in StatsLayout.AllParts)
        {
            if (part.Page != page.Section) continue;
            var where = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var item in StatsLayout.CatalogOf(part)) where[item.Name] = item.Where;
            var hide = new HashSet<string>(hidden.Of(part.PageKey, part.Key), StringComparer.Ordinal);
            var saved = order.Of(part.PageKey, part.Key);
            var entries = saved.Count > 0 ? StatsLayout.ParseOrder(saved) : StatsLayout.DefaultOf(part);

            rows.Add(new SettingColumnEntry(part, part.Title, isSeparator: false, where: "",
                                            isShown: true, isHeading: true));
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var first = true;
            foreach (var e in entries)
            {
                if (!e.IsSeparator && !seen.Add(e.Name)) continue;
                if (first && !part.Cards && !e.IsSeparator)
                {
                    rows.Add(Row(part, StatsLayoutEntry.Separator(StatsGroupColumns.LeadBandName),
                                 where, hide, pinned: true));
                }
                rows.Add(Row(part, e, where, hide, pinned: first && !part.Cards && e.IsSeparator));
                first = false;
            }
            if (first && !part.Cards)
            {
                // 区切りも項目も書かれていない節でも先頭の区切りは置く
                rows.Add(Row(part, StatsLayoutEntry.Separator(StatsGroupColumns.LeadBandName),
                             where, hide, pinned: true));
            }
            foreach (var item in StatsLayout.CatalogOf(part))
            {
                if (seen.Add(item.Name))
                    rows.Add(Row(part, StatsLayoutEntry.Item(item.Name), where, hide));
            }
        }
        page.Rows.Clear();
        foreach (var row in rows) page.Rows.Add(row);
    }

    private static SettingColumnEntry Row(StatsLayoutPart part, StatsLayoutEntry e,
                                          IReadOnlyDictionary<string, string> where,
                                          ICollection<string> hide, bool pinned = false)
        => new(part, e.Name, e.IsSeparator,
               e.IsSeparator ? "" : (where.TryGetValue(e.Name, out var w) ? w : ""),
               e.IsSeparator || !hide.Contains(e.Name), isHeading: false, isPinned: pinned);

    /// <summary>設定の背景色を選択する。選択肢にない色なら末尾に1つ足す。</summary>
    private void ApplyBackground(string hex)
    {
        var known = StreamPanelViewModel.Backgrounds;
        while (StreamBackgrounds.Count > known.Count) StreamBackgrounds.RemoveAt(StreamBackgrounds.Count - 1);
        var at = -1;
        for (var i = 0; i < known.Count; i++)
        {
            if (string.Equals(known[i].Hex, hex, StringComparison.OrdinalIgnoreCase)) { at = i; break; }
        }
        if (at < 0)
        {
            StreamBackgrounds.Add(new SettingBackgroundChoice(hex, hex));
            at = StreamBackgrounds.Count - 1;
        }
        StreamBackgroundIndex = at;
    }

    /// <summary>画面の値から保存する設定を作る。</summary>
    /// <param name="settings">作った設定。保存できない値があれば<c>null</c>。</param>
    /// <param name="error">保存できない理由。作れたときは空。</param>
    public bool TryBuild([NotNullWhen(true)] out AppSettings? settings, out string error)
    {
        settings = null;
        if (!TryRetention(HistoryRetentionAbortedUnlimited, HistoryRetentionAbortedText,
                          L.T("中断・リプレイ履歴の件数"), out int aborted, out error)) return false;
        if (!TryRetention(HistoryRetentionCompletedUnlimited, HistoryRetentionCompletedText,
                          L.T("完走履歴の件数"), out int completed, out error)) return false;
        if (!TryNumber(HitWindowBeforeText, L.T("被弾窓の前"), out int before, out error)) return false;
        if (!TryNumber(HitWindowAfterText, L.T("被弾窓の後"), out int after, out error)) return false;
        if (!TryFps(ScanFpsText, L.T("走査の速さの上限（通常）"), out int fps, out error)) return false;
        if (!TryFps(ScanFpsNoDrawText, L.T("走査の速さの上限（音と描画を止めるとき）"), out int fpsNoDraw, out error)) return false;
        // 区分が1つもないと統計タブにボタンが1つも出ないので拒否する
        if (!StatsItems.Any(x => x.IsShown))
        {
            error = L.T("統計表示の区分を1つ以上選択してください（すべて非表示にすると区分のボタンがなくなります）。");
            return false;
        }
        // 統計の列と要約カードは全部隠してもよい。内訳表には行の名前の列が残り、要約カードは枠ごと消える
        var columns = ColumnsForSave();
        if (!TryPositive(StreamWidthText, L.T("配信パネル幅"), out int streamWidth, out error)) return false;
        if (!TryPositive(StreamHeightText, L.T("配信パネル高さ"), out int streamHeight, out error)) return false;
        if (!TryScale(StreamFontScaleText, L.T("配信パネルの文字サイズ"), out double fontScale, out error))
            return false;
        if (StreamBackgroundIndex < 0 || StreamBackgroundIndex >= StreamBackgrounds.Count)
        {
            error = L.T("配信パネルの背景色を選択してください。");
            return false;
        }
        if (!TryTargets(out var targets, out error)) return false;
        settings = new AppSettings(
            RecordReplayPlayback: RecordReplayPlayback,
            HistoryRetentionAborted: aborted,
            HistoryRetentionCompleted: completed,
            HitWindows: HitWindows,
            HitWindowBefore: before,
            HitWindowAfter: after,
            HitWindowScopes: HitWindowScopes.ToDictionary(x => x.Name, x => x.IsOn,
                                                          StringComparer.Ordinal),
            HitWindowQuick: HitWindowQuick,
            AutoMonitorOnGame: AutoMonitorOnGame,
            WatchReplaysWithMonitor: WatchReplaysWithMonitor,
            BackupKeepOne: BackupKeepOne,
            AutoImportOnStart: AutoImportOnStart,
            // 隠す区分が変わっていなければ読んだ値をそのまま使う。書かれていた順番や重複が違うだけで保存のたびに行が書き換わるのを防ぐ
            StatsHiddenItems: opened.StatsHiddenItems.ToHashSet(StringComparer.Ordinal)
                                  .SetEquals(StatsItems.Where(x => !x.IsShown).Select(x => x.Label))
                ? opened.StatsHiddenItems
                : [.. StatsItems.Where(x => !x.IsShown).Select(x => x.Label)],
            StatsColumnOrder: columns.Order,
            StatsHiddenColumns: columns.Hidden,
            StreamMode: opened.StreamMode with
            {
                Width = streamWidth,
                Height = streamHeight,
                FontScale = fontScale,
                Background = StreamBackgrounds[StreamBackgroundIndex].Hex,
                Topmost = StreamTopmost,
                Borderless = StreamBorderless,
            },
            // 統計の区分と違って1つも出さなくてもよい
            StreamPanelHiddenItems: [.. StreamPanelItems.Where(x => !x.IsShown).Select(x => x.Kind)],
            PlayTabHiddenItems: [.. PlayTabItems.Where(x => !x.IsShown).Select(x => x.Kind)],
            StreamTargets: targets,
            OwnPlayerNames: NormalizedOwnPlayerNames(),
            // この画面では変えられない鍵。最後に読み込んだ値を入れれば保存で書かれず、走査のウィンドウが後から保存した値も残る
            ScanDirs: opened.ScanDirs,
            ScanNoRecurse: opened.ScanNoRecurse,
            OwnReplayDirs: [.. OwnReplayDirs.Select(d => d.Trim()).Where(d => d.Length > 0)],
            OwnNameIgnoreCase: !OwnNameCaseSensitive,
            ExcludedReplays: [.. ExcludedReplays.Select(r => r.Entry)],
            UiLang: UiLangWord,
            LogDetail: LogDetail,
            // 設定画面に出さない鍵。読んだ値を入れないと保存した後に起動中のアプリが使う設定からこの値が失われる
            RecordResearchWords: opened.RecordResearchWords,
            Notes: [],
            // 省略できる引数なので渡し忘れると既定値が保存されてしまう
            ScanIncludeHigan: ScanIncludeHigan,
            ScanIncludeThprac: ScanIncludeThprac,
            ScanSkipUnrepairedHigan: ScanSkipUnrepairedHigan,
            ScanNoDraw: ScanNoDraw,
            ScanFps: fps,
            ScanFpsNoDraw: fpsNoDraw,
            ScanSaveDataBackup: ScanSaveDataBackup);
        error = "";
        return true;
    }

    /// <summary>「自分の名前」の前後の空白を除き、空の名前と重複を捨てる。</summary>
    /// <remarks>設定ファイルから読んだ名前と診断（<c>--dump-settings-form</c>）が入れた名前は<see cref="AddOwnPlayerName"/>のチェックを通っていないので保存する前にもう一度行う。</remarks>
    private IReadOnlyList<string> NormalizedOwnPlayerNames()
    {
        var result = new List<string>(OwnPlayerNames.Count);
        foreach (var raw in OwnPlayerNames)
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0) continue;
            if (!result.Contains(trimmed, StringComparer.Ordinal)) result.Add(trimmed);
        }
        return result;
    }

    /// <summary>入力された目標の文字を数に直して一覧にする。読めない文字が1つでもあれば一覧は空になる。</summary>
    /// <remarks>拒否するときの理由にはモード・難易度・自キャラ・面・ラウンドを入れる。表示していない表の入力が原因のこともあるため。並べ替えと空の行の削除は<see cref="StreamTargets.Normalize"/>がする。</remarks>
    /// <returns>すべて読めたかどうか。</returns>
    private bool TryTargets(out IReadOnlyList<StreamTargetEntry> targets, out string error)
    {
        StashTargetRows();
        targets = [];
        error = "";
        var rows = new List<StreamTargetEntry>();
        // 読めない文字が複数あるときに毎回同じ欄を理由に出すため順番を決めて調べる
        foreach (var key in targetCells.Keys.OrderBy(k => k.Mode).ThenBy(k => k.Difficulty)
                                            .ThenBy(k => k.Character).ThenBy(k => k.Stage)
                                            .ThenBy(k => k.Round))
        {
            var (mode, difficulty, character, stage, round) = key;
            var cell = targetCells[key];
            var where = WhereText(mode, difficulty, character, stage, round);
            if (!StreamTargetForm.TryParse(mode, cell.Target, L.T("{0}の{1}", where, StreamBests.KindTarget),
                                           out var target, out error))
                return false;
            if (!StreamTargetForm.TryParse(mode, cell.Wr, L.T("{0}の{1}", where, StreamBests.KindWr),
                                           out var wr, out error))
                return false;
            var bonusKey = (mode, difficulty, character, stage);
            long? bonus = null;
            // クリアボーナスは面全体の行に書く
            if (round == WholeKey && targetBonuses.TryGetValue(bonusKey, out var cbText)
                && !StreamTargetForm.TryParseClearBonus(cbText, L.T("{0}のクリアボーナス", where),
                                                        out bonus, out error))
                return false;
            rows.Add(new StreamTargetEntry(mode, difficulty, character,
                                           stage == WholeKey ? null : stage,
                                           round == WholeKey ? null : round,
                                           target, wr, bonus));
        }
        // 面全体のTargetとWRが両方とも空の面は上のループではクリアボーナスを書けないので面全体の行を足す
        var seen = new HashSet<(long, long, long, long)>(
            rows.Where(r => r.Round is null)
                .Select(r => (r.Mode, r.Difficulty, r.Character, r.Stage ?? WholeKey)));
        foreach (var key in targetBonuses.Keys.OrderBy(k => k.Item1).ThenBy(k => k.Item2)
                                              .ThenBy(k => k.Item3).ThenBy(k => k.Item4))
        {
            if (seen.Contains(key)) continue;
            var (mode, difficulty, character, stage) = key;
            var where = WhereText(mode, difficulty, character, stage, WholeKey);
            if (!StreamTargetForm.TryParseClearBonus(targetBonuses[key],
                                                     L.T("{0}のクリアボーナス", where),
                                                     out var bonus, out error))
                return false;
            rows.Add(new StreamTargetEntry(mode, difficulty, character,
                                           stage == WholeKey ? null : stage, null,
                                           null, null, bonus));
        }
        targets = rows;
        return true;

        static string WhereText(long mode, long difficulty, long character, long stage, long round)
        {
            var text = TargetPlaceText(mode, difficulty, character, stage == WholeKey ? null : stage);
            return text + " / " + StreamTargetForm.RoundLabel(mode, round == WholeKey ? null : round);
        }
    }

    private static string Num(int v) => v.ToString(CultureInfo.InvariantCulture);

    /// <summary>履歴の件数の欄に入れる文字。0（上限なし）なら空。</summary>
    private static string Retention(int v) => v == 0 ? "" : Num(v);

    /// <summary>履歴の件数を読む。「上限なし」なら0にする。</summary>
    private static bool TryRetention(bool unlimited, string text, string name,
                                     out int value, out string error)
    {
        if (unlimited)
        {
            value = 0;
            error = "";
            return true;
        }
        return TryNumber(text, name, out value, out error);
    }

    /// <summary>全ページの並びと隠す項目を設定に書く形にする。</summary>
    /// <remarks>
    /// 並びが既定と同じ節は書かない。書いてしまうとアプリの更新で増えた項目がその節では末尾に回り、既定の位置に入らない。
    /// 隠した項目も並びには残す。もう一度表示したときに元の位置に戻る。
    /// </remarks>
    private (StatsOrderMap Order, StatsOrderMap Hidden) ColumnsForSave()
    {
        var orderPages = new List<StatsOrderPage>();
        var hiddenPages = new List<StatsOrderPage>();
        foreach (var page in StatsPages)
        {
            var orderSections = new List<StatsOrderSection>();
            var hiddenSections = new List<StatsOrderSection>();
            foreach (var part in StatsLayout.AllParts)
            {
                if (part.Page != page.Section) continue;
                var order = new List<string>();
                var hidden = new List<string>();
                foreach (var row in page.Rows)
                {
                    if (row.Part != part || row.IsHeading) continue;
                    order.Add(row.ToEntry().Text);
                    if (row.IsItem && !row.IsShown) hidden.Add(row.Name);
                }
                if (!SameAsDefault(part, order))
                    orderSections.Add(new StatsOrderSection(part.Key, order));
                if (hidden.Count > 0)
                    hiddenSections.Add(new StatsOrderSection(part.Key, hidden));
            }
            if (orderSections.Count > 0)
                orderPages.Add(new StatsOrderPage(StatsSections.Key(page.Section), orderSections));
            if (hiddenSections.Count > 0)
                hiddenPages.Add(new StatsOrderPage(StatsSections.Key(page.Section), hiddenSections));
        }
        return (new StatsOrderMap(orderPages), new StatsOrderMap(hiddenPages));
    }

    private static bool SameAsDefault(StatsLayoutPart part, IReadOnlyList<string> order)
    {
        var natural = StatsLayout.DefaultOf(part);
        if (order.Count != natural.Count) return false;
        for (var i = 0; i < order.Count; i++)
        {
            if (!string.Equals(order[i], natural[i].Text, StringComparison.Ordinal)) return false;
        }
        return true;
    }

    /// <summary>1以上の整数を読む。配信パネルの幅か高さが0だと右クリックもできず、利用者がパネルから直せなくなる。</summary>
    private static bool TryFps(string text, string name, out int value, out string error)
    {
        if (!TryNumber(text, name, out value, out error)) return false;
        if (ConfigStore.ScanFpsValid(value)) return true;
        error = L.T("{0}は0（上限なし）か{1}以上の数値で入力してください: {2}", name, ConfigStore.ScanFpsMin, value);
        return false;
    }

    private static bool TryPositive(string text, string name, out int value, out string error)
    {
        if (!TryNumber(text, name, out value, out error)) return false;
        if (value >= 1) return true;
        error = L.T("{0}は1以上の数値で入力してください: {1}", name, value.ToString(CultureInfo.InvariantCulture));
        return false;
    }

    /// <summary>配信パネルの文字の倍率を読む。範囲（<see cref="StreamPanelViewModel.MinFontScale"/>〜<see cref="StreamPanelViewModel.MaxFontScale"/>）の外なら近い値に直さず拒否する。</summary>
    private static bool TryScale(string text, string name, out double value, out string error)
    {
        error = "";
        var trimmed = text.Trim();
        if (!double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
        {
            error = L.T("{0}は数値で入力してください: {1}", name, trimmed.Length == 0 ? L.T("（空欄）") : trimmed);
            return false;
        }
        if (value >= StreamPanelViewModel.MinFontScale && value <= StreamPanelViewModel.MaxFontScale)
            return true;
        error = L.T("{0}は{1}〜{2}の範囲で入力してください: {3}", name,
                    StreamPanelViewModel.MinFontScale.ToString(CultureInfo.InvariantCulture),
                    StreamPanelViewModel.MaxFontScale.ToString(CultureInfo.InvariantCulture), trimmed);
        return false;
    }

    private static bool TryNumber(string text, string name, out int value, out string error)
    {
        error = "";
        var trimmed = text.Trim();
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            return true;
        // 空欄を0にすると履歴の件数では「上限なし」の意味になってしまう
        error = L.T("{0}は数値で入力してください: {1}", name, trimmed.Length == 0 ? L.T("（空欄）") : trimmed);
        return false;
    }
}
