using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Launch;
using TH09.Record;
using TH09.Shell.Data;

namespace TH09.Shell.ViewModels;

/// <summary>走査モードの選択肢1つ。</summary>
/// <param name="Label">日本語の名前。<c>TH09.Drive</c>の<c>ScanRunMode.cs</c>と同じ文字にする。</param>
/// <param name="CanChoose">選べるか。<c>false</c>なら灰色にする。選ばせても子が終了コード1で止まるだけなので押せる形にしない。</param>
/// <param name="Reason">選べない短い理由。選べるなら空。</param>
internal sealed record ScanRunOption(ScanRun Value, string Label,
                                     bool CanChoose = true, string Reason = "")
{
    /// <summary>画面の言語に訳した名前。<see cref="Label"/>は翻訳表の鍵とログの文に使うので日本語のまま持つ。</summary>
    public string Display => L.T(Label);

    /// <summary>画面の言語に訳した<see cref="Reason"/>。</summary>
    public string ReasonText => L.T(Reason);
}

/// <summary>処理順の選択肢1つ。<c>Label</c>は翻訳表の鍵になる日本語。</summary>
internal sealed record ScanOrderOption(ScanOrder Value, string Label)
{
    public string Display => L.T(Label);
}

/// <summary>被弾窓を取る遊び方のチェック1つ（<c>--hit-window-scopes</c>）。名前と並びは設定画面と同じく<see cref="Data.ModeDisplay"/>から取る。</summary>
internal sealed partial class ScanScopeChip : ObservableObject
{
    public ScanScopeChip(ScanScope value, string label, bool isOn)
    {
        Value = value;
        Label = label;
        IsOn = isOn;
    }

    public ScanScope Value { get; }

    /// <summary>日本語の名前。翻訳表の鍵になる。</summary>
    public string Label { get; }

    public string Display => L.T(Label);

    [ObservableProperty]
    public partial bool IsOn { get; set; }
}

/// <summary>モード・難易度・対戦区分・キャラを絞り込むボタン1つ。押すたびに選択が切り替わる。</summary>
internal sealed partial class ScanPickChip : ObservableObject
{
    private readonly bool translate;

    /// <param name="translate">名前を画面の言語に訳すか。モード・難易度・キャラの名前はゲームの用語なので訳さない。対戦区分だけ訳す。</param>
    public ScanPickChip(int index, string label, bool isSelected, bool translate = false)
    {
        Index = index;
        Label = label;
        IsSelected = isSelected;
        this.translate = translate;
    }

    /// <summary>子に渡す値。モードは<see cref="ScanMode"/>、対戦区分は<see cref="ScanMatchKind"/>の値、難易度とキャラはゲームの番号。</summary>
    public int Index { get; }

    /// <summary>日本語の名前。訳すボタンでは翻訳表の鍵になる。</summary>
    public string Label { get; }

    public string Display => translate ? L.T(Label) : Label;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>走査のウィンドウのViewModel。画面の入力から<see cref="ScanSettings"/>を組み立てる。</summary>
/// <remarks>
/// 持つのは画面の状態だけ。子プロセスの起動は<see cref="DriveControlViewModel"/>が行い、引数の組み立ては<c>TH09.Launch</c>が行う。
/// 絞り込みのボタンは全部選択した状態を「絞り込まない」として扱い、子にオプションを渡さない。全部を並べて渡しても結果は同じだがログの引数が絞り込んだように見える。
/// 対象にするフォルダと「フォルダは直下だけ」は変えた時点で<c>EnmaCho.ini</c>に保存する。ほかの項目はその回の走査だけに使う。
/// </remarks>
internal sealed partial class ScanSettingsViewModel : ObservableObject
{
    /// <summary>走査モードの選択肢。</summary>
    /// <remarks>
    /// ShellはDriveを参照しないので名前は<c>TH09.Drive/ScanRunMode.cs</c>のコピー。片方を変えたらもう片方も変える。
    /// リプレイの登録だけを行う処理は上段の「リロード」から起動するのでこの一覧には入れない。
    /// </remarks>
    public static IReadOnlyList<ScanRunOption> RunOptions { get; } =
    [
        new(ScanRun.AddNew, "追加走査（未走査のリプレイのみ）"),
        new(ScanRun.Rescan, "再走査（走査済みも上書き）"),
        new(ScanRun.ResetScans, "走査結果のリセット（実プレイは残す）"),
        new(ScanRun.ResetAll, "新規走査（DBを作り直し、実プレイも消去）"),
    ];

    /// <summary>選べない走査モードに出す理由。</summary>
    /// <remarks>いま選べない走査モードはないので画面には出ない。走査モードを止めるときは<see cref="RunOptions"/>の行に<c>false, ResetBlockedReason</c>を足す。子が断るときの文は<c>TH09.Drive/ScanRunMode.cs</c>にある。括弧の中の文字はその文とそろえる。</remarks>
    public const string ResetBlockedReason = "現在は選択できません（未対応の機能です）";

    /// <summary>走査結果のリセットで残るもの。確認の文に出す。<c>TH09.Drive/ScanRunMode.cs</c>の<c>RealPlayKept</c>と同じ文字にする。</summary>
    public const string ResetScansKeepsNote =
        "実プレイ（走査由来ではないマッチ。Layer 0のファイルも残ります）";

    /// <summary>実プレイの記録が走査の記録に置き換わることを知らせる1行。新規走査以外の確認の文に出す。<c>TH09.Drive/ScanRunMode.cs</c>の<c>RealPlayReplaced</c>と同じ文字にする。</summary>
    public const string ScanReplacesNote =
        "保存したリプレイを走査すると、同じマッチの実プレイの記録は走査の記録に置き換わります";

    /// <summary>新規走査の確認の文に添える文字。走査モードの名前に含まれる文字と同じにする。</summary>
    public const string ResetAllWipesNote = "実プレイも消去";

    /// <summary>選べない走査モードとその理由の1行。すべて選べるなら空。走査モードの一覧を開かなくても読めるように画面に出しておく。</summary>
    public static string BlockedRunsNote => MakeBlockedRunsNote();

    public static bool HasBlockedRuns => RunOptions.Any(o => !o.CanChoose);

    public string BlockedRunsText => BlockedRunsNote;

    public bool ShowBlockedRuns => HasBlockedRuns;

    private static string MakeBlockedRunsNote()
    {
        var blocked = RunOptions.Where(o => !o.CanChoose).ToList();
        if (blocked.Count == 0) return "";
        // 理由が同じ走査モードは1つにまとめる
        return string.Join(L.Pick(ja: "／", en: " / "),
            blocked.GroupBy(o => o.Reason, StringComparer.Ordinal)
                   .Select(g => L.T("{0} は{1}", string.Join(" / ", g.Select(o => o.Display)), L.T(g.Key))));
    }

    /// <summary>モードのボタンの値と名前。値は<see cref="ScanMode"/>。本体DBの<c>game_mode</c>と同じ（<c>0 = Story</c>、<c>1 = Extra</c>、<c>2 = Match</c>）。</summary>
    public static IReadOnlyList<(int Index, string Label)> ModeChoices { get; } =
    [
        ((int)ScanMode.Story, ReplayLabels.Modes[0]),
        ((int)ScanMode.Extra, ReplayLabels.Modes[1]),
        ((int)ScanMode.Match, ReplayLabels.Modes[2]),
    ];

    /// <summary>対戦区分のボタンの値と名前。値は<see cref="ScanMatchKind"/>。ゲームのメニューの選択値と同じ。</summary>
    /// <remarks>Matchのリプレイだけを絞り込む。StoryとExtraには影響しない。</remarks>
    public static IReadOnlyList<(int Index, string Label)> MatchKindChoices { get; } =
    [
        ((int)ScanMatchKind.HumanVsHuman, ReplayLabels.HumanVsHumanText),
        ((int)ScanMatchKind.HumanVsCpu, ReplayLabels.HumanVsCpuText),
        ((int)ScanMatchKind.CpuVsHuman, ReplayLabels.CpuVsHumanText),
        ((int)ScanMatchKind.CpuVsCpu, ReplayLabels.CpuVsCpuText),
    ];

    /// <summary>処理順の選択肢。ログに残る引数と見比べられるように<c>--order</c>の値を名前の先頭に出す。</summary>
    public static IReadOnlyList<ScanOrderOption> OrderOptions { get; } =
    [
        new(ScanOrder.Id, "id（決まった順）"),
        new(ScanOrder.Size, "size（小さい順）"),
        new(ScanOrder.Mtime, "mtime（古い順）"),
    ];

    /// <summary>絞り込みや上限がないときに確認の文に出す文字。</summary>
    public const string NoneText = "なし";

    // 入力欄の名前とエラーの文。同じ書式をstring.Format（ログ用の日本語）とL.T（画面の言語）の両方で使う
    private const string MinStagesName = "最小ステージ数";
    private const string MaxCountName = "対象上限本数";
    private const string MinRecordVersionName = "Layer 0バージョン";
    private const string HitWindowBeforeName = "被弾窓の前";
    private const string HitWindowAfterName = "被弾窓の後";
    private const string FpsName = "速さの上限";
    private const string FpsRangeFormat = "{0}は0（上限なし）か{1}以上の数値で入力してください: {2}";
    private const string EmptyText = "空欄";
    private const string NotNumberFormat = "{0}は数値で入力してください: {1}";
    private const string MinutesNotNumberFormat = "総時間上限は数値で入力してください: {0}";
    private const string HitWindowNeedsBothMessage = "被弾窓の前または後が空欄です。両方を数値で入力してください。";
    private const string BlockedRunFormat = "{0}は{1}";
    private const string NoChipFormat = "{0}を1つ以上選択してください。";
    private const string ModeName = "モード";
    private const string DifficultyName = "難易度";
    private const string MatchKindName = "対戦区分";
    private const string CharacterName = "キャラ";

    public ScanSettingsViewModel()
    {
        // LoadScanDirDefaultsが足す行も通知されるように読み込みより先に登録する
        Directories.CollectionChanged += (_, _) => OnPropertyChanged(nameof(CanRemoveAllDirectories));
        for (var i = 0; i < ReplayLabels.Difficulties.Length; i++)
            DifficultyChips.Add(new ScanPickChip(i, ReplayLabels.Difficulties[i], true));
        // ボタンの並びだけを変える。Indexはキャラの番号のままなのでDriveに渡す値は変わらない
        foreach (var i in ReplayLabels.DisplayOrder)
            CharacterChips.Add(new ScanPickChip(i, ReplayLabels.Characters[i], true));
        foreach (var (index, label) in ModeChoices)
            ModeChips.Add(new ScanPickChip(index, label, true));
        foreach (var (index, label) in MatchKindChoices)
            MatchKindChips.Add(new ScanPickChip(index, label, true, translate: true));
        SelectedRun = RunOptions[0];
        SelectedOrder = OrderOptions[0];
        // 「設定と同じ」を外したときに今の設定の値から編集を始められるように入れておく
        LoadHitWindowDefaults();
        // 起動時の自動登録（App.axaml.csのAutoImportExisting）はこのViewModelを作った後にDirectoriesを読む。間に合うように同期で読み込む
        LoadScanDirDefaults();
    }

    public ObservableCollection<ScanPickChip> DifficultyChips { get; } = [];

    public ObservableCollection<ScanPickChip> CharacterChips { get; } = [];

    public ObservableCollection<ScanPickChip> ModeChips { get; } = [];

    public ObservableCollection<ScanPickChip> MatchKindChips { get; } = [];

    [ObservableProperty]
    public partial ScanRunOption SelectedRun { get; set; } = RunOptions[0];

    [ObservableProperty]
    public partial ScanOrderOption SelectedOrder { get; set; } = OrderOptions[0];

    /// <summary>自分のリプレイだけを対象にするか（<c>--own</c>）。</summary>
    [ObservableProperty]
    public partial bool OwnOnly { get; set; }

    /// <summary>最小ステージ数（<c>--min-stages</c>）。空なら絞り込まない。</summary>
    [ObservableProperty]
    public partial string MinStagesText { get; set; } = "";

    /// <summary>対象にするフォルダ（<c>--dir</c>）。走査と一括登録と起動時の自動登録が使う。空のままでは走査も一括登録も始めない。</summary>
    /// <remarks>
    /// 打ち間違えた文字が<c>--dir</c>に渡らないように文字の入力欄は置かない。OSのフォルダ選択で追加する。
    /// フォルダ選択を開くのは<c>MainWindow.axaml.cs</c>。選んだパスを<see cref="AddDirectory"/>に渡す。
    /// </remarks>
    public ObservableCollection<string> Directories { get; } = [];

    /// <summary>選んだフォルダが使えなかったときに出す文。空なら出さない。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFolderPickError))]
    public partial string FolderPickError { get; set; } = "";

    public bool HasFolderPickError => FolderPickError.Length > 0;

    /// <summary>対象フォルダを設定に保存できなかったときに出す文。空なら出さない。配布版ではログの画面がないので走査のウィンドウに出す。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScanDirsSaveError))]
    public partial string ScanDirsSaveError { get; set; } = "";

    public bool HasScanDirsSaveError => ScanDirsSaveError.Length > 0;

    /// <summary>選んだ場所をローカルのパスに直せないときの文。設定画面のフォルダ選択でも使う。</summary>
    public const string UnusableFolderMessage = "このフォルダは使用できません。別のフォルダを選択してください。";

    /// <summary>一覧で選択中のフォルダ。「外す」の対象になる。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRemoveDirectory))]
    public partial string? SelectedDirectory { get; set; }

    public bool CanRemoveDirectory => SelectedDirectory is not null;

    public bool CanRemoveAllDirectories => Directories.Count > 0;

    /// <summary>HiganRToolのリプレイも走査するか（<c>--include-higan</c>）。初期値は設定の<c>scan_include_higan</c>。変えても設定には保存しない。</summary>
    [ObservableProperty]
    public partial bool IncludeHigan { get; set; }

    /// <summary>thpracのリプレイも走査するか（<c>--include-thprac</c>）。初期値は設定の<c>scan_include_thprac</c>。変えても設定には保存しない。</summary>
    [ObservableProperty]
    public partial bool IncludeThprac { get; set; }

    /// <summary>HiganRTool v1.0.0以前で保存した未修復のリプレイを外すか（<c>--skip-unrepaired-higan</c>）。初期値は設定の<c>scan_skip_unrepaired_higan</c>。</summary>
    [ObservableProperty]
    public partial bool SkipUnrepairedHigan { get; set; } = true;

    /// <summary>走査中にゲームの音と描画を止めるか（<c>--no-draw</c>）。初期値は設定の<c>scan_no_draw</c>。</summary>
    [ObservableProperty]
    public partial bool NoDraw { get; set; } = true;

    /// <summary>走査の速さの上限（<c>--fps</c>）。0は上限なし。初期値は設定の<c>scan_fps</c>か<c>scan_fps_no_draw</c>。</summary>
    /// <remarks>上限は<see cref="NoDraw"/>のオンとオフで別々に持ち、切り替えるとその側の値に入れ替わる。</remarks>
    [ObservableProperty]
    public partial string FpsText { get; set; } = "0";

    /// <summary>走査の前後でセーブデータをバックアップして比べるか（<c>--save-data-backup</c>）。初期値は設定の<c>scan_save_data_backup</c>。</summary>
    [ObservableProperty]
    public partial bool BackupSaveData { get; set; } = true;

    /// <summary>走査のウィンドウの初期値に使う設定の値。変えても設定には保存しない項目だけを入れる。</summary>
    private sealed record RunDefaults(bool IncludeHigan, bool IncludeThprac, bool SkipUnrepairedHigan, bool NoDraw,
                                      int Fps, int FpsNoDraw, bool BackupSaveData, bool BackupKeepOne);

    // 前に読み込んだ初期値。設定が変わったかを見るために覚えておく
    private RunDefaults runDefaults = new(IncludeHigan: true, IncludeThprac: false, SkipUnrepairedHigan: true, NoDraw: true,
                                          Fps: 600, FpsNoDraw: 0, BackupSaveData: true, BackupKeepOne: true);

    // NoDrawがオフのときとオンのときの上限の入力。表示していない側の入力を残しておく
    private string fpsDrawText = "";
    private string fpsNoDrawText = "";

    // 初期値を入れている間は注意書きを作り直さない。作り直すと本体DBを開くことがある
    private bool loadingRunDefaults;

    /// <summary>この回だけの選択を設定の値へ戻す。走査を起動できたときに呼ぶ。</summary>
    public void ResetRunOptions()
    {
        if (OperatingSystem.IsWindows()) ApplyRunDefaults(ReadRunDefaults());
    }

    /// <summary>前に読み込んでから設定が変わっていたら、この回だけの選択を設定の値へ戻す。走査のウィンドウを開くたびに呼ぶ。</summary>
    public void ReloadRunDefaults()
    {
        if (!OperatingSystem.IsWindows()) return;
        var now = ReadRunDefaults();
        if (now != runDefaults) ApplyRunDefaults(now);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static RunDefaults ReadRunDefaults()
    {
        var s = AppSettingsSource.Current;
        return new(s.ScanIncludeHigan, s.ScanIncludeThprac, s.ScanSkipUnrepairedHigan, s.ScanNoDraw,
                   s.ScanFps, s.ScanFpsNoDraw, s.ScanSaveDataBackup, s.BackupKeepOne);
    }

    private void ApplyRunDefaults(RunDefaults d)
    {
        loadingRunDefaults = true;
        try
        {
            runDefaults = d;
            IncludeHigan = d.IncludeHigan;
            IncludeThprac = d.IncludeThprac;
            SkipUnrepairedHigan = d.SkipUnrepairedHigan;
            fpsDrawText = d.Fps.ToString(CultureInfo.InvariantCulture);
            fpsNoDrawText = d.FpsNoDraw.ToString(CultureInfo.InvariantCulture);
            NoDraw = d.NoDraw;
            FpsText = d.NoDraw ? fpsNoDrawText : fpsDrawText;
            BackupSaveData = d.BackupSaveData;
            DropOldBackups = d.BackupKeepOne;
        }
        finally
        {
            loadingRunDefaults = false;
        }
    }

    partial void OnNoDrawChanged(bool value)
    {
        if (loadingRunDefaults) return;
        if (value) fpsDrawText = FpsText;
        else fpsNoDrawText = FpsText;
        FpsText = value ? fpsNoDrawText : fpsDrawText;
        RebuildSaveDataNoticeBody();
    }

    partial void OnFpsTextChanged(string value)
    {
        if (!loadingRunDefaults) RebuildSaveDataNoticeBody();
    }

    partial void OnBackupSaveDataChanged(bool value)
    {
        if (!loadingRunDefaults) RefreshSaveDataNotice();
    }

    /// <summary>入力中の走査の速さ。上限が使えない値の間は設定の上限で計算する。</summary>
    private ScanSpeed CurrentSpeed()
    {
        bool ok = int.TryParse(FpsText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fps)
                  && FpsValid(fps);
        return new(NoDraw, ok ? fps : NoDraw ? runDefaults.FpsNoDraw : runDefaults.Fps);
    }

    private static bool FpsValid(int fps) => fps == 0 || fps >= ScanSettings.FpsMin;

    /// <summary>サブフォルダを見ないか（<c>--no-recurse</c>）。変えた時点で設定に保存する。</summary>
    [ObservableProperty]
    public partial bool NoRecurse { get; set; }

    partial void OnNoRecurseChanged(bool value) => PersistScanDirs();

    /// <summary>走査するリプレイの上限本数（<c>--max</c>）。空なら上限なし。</summary>
    [ObservableProperty]
    public partial string MaxCountText { get; set; } = "";

    /// <summary>走査全体の時間の上限。単位は分（<c>--max-minutes</c>）。空なら上限なし。</summary>
    [ObservableProperty]
    public partial string MaxMinutesText { get; set; } = "";

    /// <summary>Layer 0の記録がこのバージョン以上のリプレイを飛ばす（<c>--min-record-version</c>）。空なら飛ばさない。</summary>
    [ObservableProperty]
    public partial string MinRecordVersionText { get; set; } = "";

    /// <summary>走査の前に本体DBとLayer 0のバックアップを取るか。</summary>
    /// <remarks>既定は取らない。大半がLayer 0で走査のたびに空き容量を使うため。<c>ScanSettings.Backup</c>の既定とコマンドで<c>th09_drive --scan</c>を実行したときの既定は「取る」で画面とは違う。</remarks>
    [ObservableProperty]
    public partial bool Backup { get; set; }

    /// <summary>新しいバックアップができた後に前の回のバックアップを消すか。初期値は設定の<c>backup_keep_one</c>。</summary>
    [ObservableProperty]
    public partial bool DropOldBackups { get; set; }

    // ---- 走査の前の注意書き（セーブデータのバックアップを取る回だけ）----

    /// <summary>走査モードごとにセーブデータのバックアップをいつ取るかを返す。</summary>
    /// <remarks>
    /// <c>TH09.Drive/ScanSaveData.cs</c>の<c>RunKindOf</c>と同じ表。ShellはDriveを参照しないのでコピーしている。片方を変えたらもう片方も変える。
    /// この画面から起動する走査はすべて<c>--batch</c>なので<see cref="SaveDataBackupRunKind.Never"/>にはならない。
    /// </remarks>
    internal static SaveDataBackupRunKind BackupRunKindOf(ScanRun run) => run switch
    {
        ScanRun.AddNew => SaveDataBackupRunKind.FirstOnly,
        ScanRun.Rescan or ScanRun.ResetScans or ScanRun.ResetAll => SaveDataBackupRunKind.Always,
        _ => throw new ArgumentOutOfRangeException(nameof(run), run, "知らない走り方です"),
    };

    /// <summary>初めての走査か（走査で記録したマッチが本体DBに1本もない）を返す。本体DBを開くので追加走査のときだけ呼ばれる。</summary>
    /// <remarks>以下の2つと合わせて検査で差し替えられるようにプロパティにしてある。</remarks>
    internal Func<bool> IsFirstScanProbe { get; set; } = DefaultIsFirstScan;

    /// <summary>セーブデータのバックアップ先を画面に出す文字で返す。引数は現在の日時。</summary>
    internal Func<DateTime, string> SaveDataBackupFolderText { get; set; } = DefaultSaveDataBackupFolderText;

    /// <summary>現在の日時を返す。バックアップ先のフォルダ名に使う。</summary>
    internal Func<DateTime> NowProvider { get; set; } = () => DateTime.Now;

    // 本体DBが見つからないときは初回とみなす。余分に取っても害はないが取り損ねると元に戻せない
    private static bool DefaultIsFirstScan()
        => !OperatingSystem.IsWindows() || TrackerDb.MainDbPath is not { Length: > 0 } db
           || ScanSaveDataPolicy.IsFirstScan(db);

    private static string DefaultSaveDataBackupFolderText(DateTime now)
        => OperatingSystem.IsWindows() ? FolderTextWindows(now) : "";

    // 子が実際に使う名前と一致するように子と同じPickNameで決める。1行に収まるようにデータの置き場からの相対パスにする
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string FolderTextWindows(DateTime now)
    {
        var paths = Paths.Default;
        var folder = Path.Combine(paths.SaveDataBackupRoot, SaveDataBackup.PickName(paths.SaveDataBackupRoot, now));
        var relative = Path.GetRelativePath(paths.DataRoot, folder);
        // データの置き場の外（別のドライブなど）なら絶対パスを出す
        return (Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal) ? folder : relative)
               + Path.DirectorySeparatorChar;
    }

    /// <summary>走査の前の注意書きを出すか。セーブデータのバックアップを取る回だけ出す。</summary>
    [ObservableProperty]
    public partial bool ShowSaveDataNotice { get; set; }

    [ObservableProperty]
    public partial string SaveDataNoticeHeader { get; set; } = "";

    /// <summary>注意書きの本文。項目ごとに改行で区切る。</summary>
    [ObservableProperty]
    public partial string SaveDataNoticeBody { get; set; } = "";

    partial void OnSelectedRunChanged(ScanRunOption value) => RefreshSaveDataNotice();

    /// <summary>注意書きを出すかを決めて文を組み直す。走査のウィンドウを開いたときと走査モードを変えたときに呼ぶ。本体DBを開くことがあるのでコンストラクタからは呼ばない。</summary>
    public void RefreshSaveDataNotice()
    {
        if (!OperatingSystem.IsWindows())
        {
            ShowSaveDataNotice = false;
            return;
        }
        var kind = BackupRunKindOf(SelectedRun.Value);
        // 子が走査を始める前の判定と同じ関数を使う。IsFirstScanProbeは追加走査のときだけDecideの中で呼ばれる
        var decision = ScanSaveDataPolicy.Decide(BackupSaveData, kind, IsFirstScanProbe);
        ShowSaveDataNotice = decision == SaveDataBackupDecision.Take;
        if (!ShowSaveDataNotice) return;
        SaveDataNoticeHeader = kind == SaveDataBackupRunKind.FirstOnly
            ? L.T("初めての走査の前に") : L.T("走査の前に");
        SaveDataNoticeBody = BuildSaveDataNoticeBody();
    }

    // 出すかの判定は本体DBを開くことがあるのでやり直さない。表示中のときに本文だけを直す
    private void RebuildSaveDataNoticeBody()
    {
        if (ShowSaveDataNotice) SaveDataNoticeBody = BuildSaveDataNoticeBody();
    }

    private string BuildSaveDataNoticeBody()
    {
        var lines = new List<string>
        {
            L.T("・走査前にセーブデータ（score.dat・replay・snapshotなど）を{0}へバックアップします。走査後に内容が変わっていないかを比較して通知します。",
                SaveDataBackupFolderText(NowProvider())),
        };
        var speed = CurrentSpeed();
        lines.Add(L.T("・時間がかかります（約1,900本で約{0}時間）。走査中は画面の消灯とスリープを止めるため、そのままお待ちください。", speed.HoursFor1900));
        lines.Add(L.T("・走査中はPCに負荷がかかります。ほかのゲームや動画の編集など、重い作業は避けてください。"));
        if (speed.NoDraw)
            lines.Add(L.T("・走査が終わるまでゲームの画面は止まって見えます（走査を速くするため）。"));
        lines.Add(L.T("・走査中は花映塚をプレイできません。パッドとキーボードの入力はゲームに届きません。"));
        lines.Add(StopNote());
        return string.Join("\n", lines);
    }

    /// <summary>注意書きのうち途中で止めたときにどうなるかの1行。続きから走査できるかが走査モードで違う。</summary>
    private string StopNote() => SelectedRun.Value switch
    {
        ScanRun.AddNew => L.T("・停止するときは、アプリ本体の上段の「停止」を押してください。処理済みのリプレイは保存され、次回は続きから走査します。"),
        ScanRun.Rescan => L.T("・停止するときは、アプリ本体の上段の「停止」を押してください。処理済みの分は保存されますが、次回の再走査は最初からやり直しになります。"),
        ScanRun.ResetScans => L.T("・停止するときは、アプリ本体の上段の「停止」を押してください。残りは「追加走査」で続行できます（再度リセットすると、それまでの走査結果も削除されます）。"),
        _ => L.T("・停止するときは、アプリ本体の上段の「停止」を押してください。新規走査は途中で停止すると記録が入れ替わらず、次回は最初からやり直しになります。"),
    };

    // ---- 被弾窓（この1回の走査だけの上書き）----

    /// <summary>被弾窓を設定のとおりに取るか。</summary>
    /// <remarks>
    /// 外すと下の5項目を編集できる。変えた値は<c>--hit-window-*</c>で子に渡すだけで設定には保存しない。
    /// オンの間は<see cref="ScanSettings.HitWindows"/>などを<c>null</c>にして渡さない。<c>false</c>は「取らないと指定した」という別の意味になる。
    /// </remarks>
    [ObservableProperty]
    public partial bool HitWindowsFromConfig { get; set; } = true;

    /// <summary>被弾窓を取るか（<c>--hit-windows</c>）。</summary>
    [ObservableProperty]
    public partial bool HitWindows { get; set; } = true;

    /// <summary>被弾の前に残す長さ（<c>--hit-window-before</c>）。単位はVALIDのtick（被弾した側の盤面が進んだフレームだけを数える）。</summary>
    [ObservableProperty]
    public partial string HitWindowBeforeText { get; set; } = "";

    /// <summary>被弾の後に残す長さ（<c>--hit-window-after</c>）。単位は<see cref="HitWindowBeforeText"/>と同じ。</summary>
    [ObservableProperty]
    public partial string HitWindowAfterText { get; set; } = "";

    /// <summary>クイックカードアタックの前後も被弾窓として残すか（<c>--hit-window-quick</c>）。</summary>
    [ObservableProperty]
    public partial bool HitWindowQuick { get; set; }

    /// <summary>被弾窓を取る遊び方（<c>--hit-window-scopes</c>）。6つを必ずそろえて渡す。</summary>
    public ObservableCollection<ScanScopeChip> HitWindowScopes { get; } = [];

    /// <summary>被弾窓の5項目に今の設定の値を入れる。</summary>
    private void LoadHitWindowDefaults()
    {
        // 設定を読めるのはWindowsだけ。ほかの環境でも画面の形が変わらないように6つの遊び方はそろえる
        if (OperatingSystem.IsWindows()) LoadHitWindowFromSettings();
        else
        {
            HitWindowScopes.Clear();
            foreach (var scope in Enum.GetValues<ScanScope>())
                HitWindowScopes.Add(new ScanScopeChip(scope, scope.ToString(), true));
        }
    }

    /// <summary>「設定と同じ」がオンなら今の設定を読み直す。走査のウィンドウを開くたびに呼ぶ。外してあるときは入力した値を残す。</summary>
    public void ReloadHitWindowDefaults()
    {
        if (HitWindowsFromConfig) LoadHitWindowDefaults();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private void LoadHitWindowFromSettings()
    {
        HitWindowScopes.Clear();
        var settings = AppSettingsSource.Current;
        HitWindows = settings.HitWindows;
        HitWindowBeforeText = settings.HitWindowBefore.ToString(CultureInfo.InvariantCulture);
        HitWindowAfterText = settings.HitWindowAfter.ToString(CultureInfo.InvariantCulture);
        HitWindowQuick = settings.HitWindowQuick;
        // 並べ替えるのは表示だけ。ScanScopeの宣言順はCaptureScope.Allの並びとそろえてある。変えるとScopeNameが別の遊び方の名前を返す
        foreach (var scope in Enum.GetValues<ScanScope>()
                                  .OrderBy(s => ModeDisplay.Rank(ScopeName(s))))
        {
            var name = ScopeName(scope);
            bool on = !settings.HitWindowScopes.TryGetValue(name, out bool value) || value;
            HitWindowScopes.Add(new ScanScopeChip(scope, ScopeLabel(scope, name), on));
        }
    }

    /// <summary>遊び方の設定での名前。<see cref="ScanScope"/>と<see cref="CaptureScope.All"/>は同じ順に並ぶので同じ位置から取る。数が合わなければ間違った名前を出さないように空を返す。</summary>
    private static string ScopeName(ScanScope scope)
    {
        if (!OperatingSystem.IsWindows()) return "";
        var all = CaptureScope.All;
        int i = (int)scope;
        return all.Count == Enum.GetValues<ScanScope>().Length && i >= 0 && i < all.Count
            ? all[i] : "";
    }

    /// <summary>遊び方の画面での名前。設定での名前が空ならenumの名前を出す。</summary>
    private static string ScopeLabel(ScanScope scope, string name)
        => name.Length > 0 && OperatingSystem.IsWindows()
            ? ModeDisplay.Label(name) : scope.ToString();

    [RelayCommand]
    private static void ToggleChip(ScanPickChip? chip)
    {
        if (chip is not null) chip.IsSelected = !chip.IsSelected;
    }

    [RelayCommand]
    private void SelectAllModes() => SetAll(ModeChips, true);

    [RelayCommand]
    private void ClearModes() => SetAll(ModeChips, false);

    /// <summary>選ばれたフォルダを対象に足す。</summary>
    /// <param name="path">フォルダのパス。ローカルのパスに直せなかったときは<c>null</c>。</param>
    /// <remarks>
    /// 対象にできるのは設定の「リプレイのフォルダ」（<see cref="Paths.ReplayWatchDirs"/>）の中だけ。外のフォルダなら追加の置き場にも登録するかを確認してから足す。
    /// 複数のフォルダを選んだときは1回の選択で何度も呼ばれる。確認は<see cref="pendingOutOfRangeDirs"/>に溜めて1件ずつ出す。
    /// 同じフォルダは足さない。Windowsのパスなので大文字と小文字は区別しない。
    /// </remarks>
    public void AddDirectory(string? path)
    {
        var trimmed = (path ?? "").Trim();
        if (trimmed.Length == 0)
        {
            FolderPickError = L.T(UnusableFolderMessage);
            return;
        }
        if (Directories.Any(d => string.Equals(d, trimmed, StringComparison.OrdinalIgnoreCase))
            || pendingOutOfRangeDirs.Any(d => string.Equals(d, trimmed, StringComparison.OrdinalIgnoreCase)))
            return;
        if (IsWithinScanRange(trimmed))
        {
            CommitAddDirectory(trimmed);
            return;
        }
        pendingOutOfRangeDirs.Enqueue(trimmed);
        // 確認を表示中なら順番を待たせる。表示中の確認の内容は変えない
        if (!IsOutOfRangeConfirmOpen) ShowNextOutOfRangeConfirm();
    }

    /// <summary>ゲームのフォルダかユーザーデータのフォルダを対象に足す。初回設定で使う。</summary>
    /// <remarks>この2つは範囲そのものなので<see cref="AddDirectory"/>の範囲の判定を通さない。判定が外と出ると確認が開いて初回設定の途中で一覧に入らなくなる。</remarks>
    public void AddWatchRootDirectory(string? path)
    {
        var trimmed = (path ?? "").Trim();
        if (trimmed.Length == 0) return;
        if (Directories.Any(d => string.Equals(d, trimmed, StringComparison.OrdinalIgnoreCase))) return;
        CommitAddDirectory(trimmed);
    }

    /// <summary>一覧に足して選択する。設定にも保存する。</summary>
    private void CommitAddDirectory(string trimmed)
    {
        Directories.Add(trimmed);
        SelectedDirectory = trimmed;
        PersistScanDirs();
    }

    // ---- 範囲の外の確認 ----

    /// <summary>確認を待っている範囲外のフォルダ。先頭が表示中の1件。</summary>
    private readonly Queue<string> pendingOutOfRangeDirs = new();

    [ObservableProperty]
    public partial bool IsOutOfRangeConfirmOpen { get; set; }

    /// <summary>確認に出すフォルダのパス。</summary>
    [ObservableProperty]
    public partial string OutOfRangeConfirmPathText { get; set; } = "";

    public const string OutOfRangeConfirmTitle = "対象フォルダ";

    /// <summary>確認の本文。フォルダの呼び名は設定の「基本」タブと同じにする。</summary>
    public const string OutOfRangeConfirmMessage =
        "このフォルダは、設定の「リプレイのフォルダ」（ゲームフォルダ・ユーザーデータ・追加の置き場）の外にあります。\n"
        + "追加の置き場にも登録してから選択しますか？";

    public string OutOfRangeConfirmHeader => L.T(OutOfRangeConfirmTitle);

    public string OutOfRangeConfirmText => L.T(OutOfRangeConfirmMessage);

    /// <summary>次の1件の確認を出す。残っていなければ確認を閉じる。</summary>
    private void ShowNextOutOfRangeConfirm()
    {
        if (pendingOutOfRangeDirs.Count == 0)
        {
            IsOutOfRangeConfirmOpen = false;
            OutOfRangeConfirmPathText = "";
            return;
        }
        OutOfRangeConfirmPathText = pendingOutOfRangeDirs.Peek();
        IsOutOfRangeConfirmOpen = true;
    }

    /// <summary>確認の「足す」。追加の置き場に登録してから対象に足す。</summary>
    [RelayCommand]
    private void ConfirmAddOutOfRange()
    {
        if (pendingOutOfRangeDirs.Count == 0)
        {
            IsOutOfRangeConfirmOpen = false;
            return;
        }
        var dir = pendingOutOfRangeDirs.Dequeue();
        if (OperatingSystem.IsWindows()) TryAddExtraReplayDir(dir);
        CommitAddDirectory(dir);
        ShowNextOutOfRangeConfirm();
    }

    /// <summary>確認の「キャンセル」。表示中の1件だけをやめて残りの確認を続ける。</summary>
    [RelayCommand]
    private void CancelAddOutOfRange()
    {
        if (pendingOutOfRangeDirs.Count > 0) pendingOutOfRangeDirs.Dequeue();
        ShowNextOutOfRangeConfirm();
    }

    /// <summary>フォルダが<see cref="Paths.ReplayWatchDirs"/>の中か。Windows以外では判定できないので中とみなす。外とみなすとフォルダを1つも足せなくなる。</summary>
    private static bool IsWithinScanRange(string path)
        => !OperatingSystem.IsWindows() || IsWithinScanRangeWindows(path);

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool IsWithinScanRangeWindows(string path) => GamePaths().IsWithinReplayWatchDirs(path);

    /// <summary>対象にするフォルダのうち範囲の外にあるもの。走査や登録を始める前に<see cref="DriveControlViewModel"/>がチェックする。</summary>
    /// <remarks>足した後で設定の追加の置き場から外すと範囲の外になる。そのため足したときの判定の結果は使わず一覧全体を毎回調べる。</remarks>
    public IReadOnlyList<string> OutOfRangeDirectories()
        => [.. Directories.Where(d => !IsWithinScanRange(d))];

    /// <summary>設定の追加の置き場にフォルダを登録する。すでに入っていれば何もしない。書かない条件は<see cref="PersistScanDirs"/>と同じ。</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private void TryAddExtraReplayDir(string dir)
    {
        if ((TestLaunchGuard.Active || LogSource.SuppressFileWrites)
            && !AppSettingsSource.HasRedirected)
        {
            LogSource.Warn("走査", "診断・自己検査・ベンチの走行で、設定の読み先を差し替えていない"
                                  + "ので、追加の置き場への保存を見送りました。");
            return;
        }
        var paths = GamePaths();
        var current = paths.ReplayExtraDirsRaw();
        if (current.Any(d => string.Equals(d, dir, StringComparison.OrdinalIgnoreCase))) return;
        paths.TryWriteReplayExtraDirs([.. current, dir]);
    }

    /// <summary>使用中の<c>EnmaCho.ini</c>があるフォルダを基準にした<see cref="Paths"/>。診断で設定の読み先が変わることがあるので毎回作る。</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static Paths GamePaths() => Paths.Resolve(
        Path.GetDirectoryName(Path.GetFullPath(AppSettingsSource.ConfigPath))
        ?? Directory.GetCurrentDirectory());

    [RelayCommand]
    private void RemoveDirectory()
    {
        if (SelectedDirectory is not { } picked) return;
        Directories.Remove(picked);
        SelectedDirectory = null;
        PersistScanDirs();
    }

    /// <summary>一覧のフォルダを全部外す。「追加…」で戻せるので確認は出さない。</summary>
    [RelayCommand]
    private void RemoveAllDirectories()
    {
        if (Directories.Count == 0) return;
        Directories.Clear();
        SelectedDirectory = null;
        PersistScanDirs();
    }

    // ---- 対象にするフォルダと「フォルダは直下だけ」の読み書き ----

    /// <summary>設定から読み込み中か。読んだ値をそのまま書き戻さないようにこの間は保存しない。</summary>
    private bool loadingScanDirs;

    /// <summary>対象にするフォルダと「フォルダは直下だけ」を設定から読み込む。Windows以外では空のままにする。</summary>
    private void LoadScanDirDefaults()
    {
        if (!OperatingSystem.IsWindows()) return;
        LoadScanDirFromSettings();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private void LoadScanDirFromSettings()
    {
        loadingScanDirs = true;
        try
        {
            var settings = AppSettingsSource.Current;
            foreach (var dir in settings.ScanDirs) Directories.Add(dir);
            NoRecurse = settings.ScanNoRecurse;
            ApplyRunDefaults(ReadRunDefaults());
        }
        finally
        {
            loadingScanDirs = false;
        }
    }

    /// <summary>対象にするフォルダと「フォルダは直下だけ」を<c>EnmaCho.ini</c>に保存する。</summary>
    /// <remarks>
    /// 保存の直前にファイルを読み直してこの2つの鍵だけを変える。設定画面を開いている間に保存してもほかの鍵を古い値に戻さない。
    /// 設定画面の保存も開いてから変えた鍵だけを書くのでこの2つの鍵は上書きされない。
    /// 診断・自己検査・ベンチでは設定の読み先を一時フォルダに差し替えたときだけ書く（<see cref="AppSettingsSource.HasRedirected"/>）。差し替えていなければ利用者の設定を書き換えてしまう。
    /// </remarks>
    private void PersistScanDirs()
    {
        if (loadingScanDirs || !OperatingSystem.IsWindows()) return;
        if ((TestLaunchGuard.Active || LogSource.SuppressFileWrites)
            && !AppSettingsSource.HasRedirected)
        {
            LogSource.Warn("走査", "診断・自己検査・ベンチの走行で、設定の読み先を差し替えていない"
                                  + "ので、対象にするフォルダの保存を見送りました。");
            return;
        }
        PersistScanDirsToSettings();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private void PersistScanDirsToSettings()
    {
        var path = AppSettingsSource.ConfigPath;
        // 書き込むのはcurrentとupdatedで値が違う鍵だけ
        var current = ConfigStore.Load(path);
        var updated = current with { ScanDirs = [.. Directories], ScanNoRecurse = NoRecurse };
        var outcome = ConfigStore.Save(path, current, updated);
        if (outcome.Written)
        {
            AppSettingsSource.Adopt(ConfigStore.Load(path));
            ScanDirsSaveError = "";
            return;
        }
        // 一覧は元に戻さない。次に一覧を変えたときにもう一度保存する
        LogSource.Warn("走査", "対象にするフォルダの保存に失敗しました: " + (outcome.Reason ?? ""));
        ScanDirsSaveError = L.T("対象フォルダを設定に保存できませんでした: {0}", outcome.Reason ?? "");
    }

    [RelayCommand]
    private void SelectAllDifficulties() => SetAll(DifficultyChips, true);

    [RelayCommand]
    private void ClearDifficulties() => SetAll(DifficultyChips, false);

    [RelayCommand]
    private void SelectAllMatchKinds() => SetAll(MatchKindChips, true);

    [RelayCommand]
    private void ClearMatchKinds() => SetAll(MatchKindChips, false);

    [RelayCommand]
    private void SelectAllCharacters() => SetAll(CharacterChips, true);

    [RelayCommand]
    private void ClearCharacters() => SetAll(CharacterChips, false);

    /// <summary>画面の入力から走査の設定を組み立てる。</summary>
    /// <remarks>
    /// 数として読めない入力は既定値に置き換えずに断る。置き換えると上限を入れたつもりで全部を走査してしまう。
    /// 0以下や負の数のような範囲の検証は<see cref="ScanSettings.Validate"/>が行う。
    /// </remarks>
    /// <param name="dryRun">走査せずに予定だけを出すか。</param>
    /// <param name="settings">組み立てた設定。断ったときは<c>null</c>。</param>
    /// <param name="error">断った理由。ログに出す日本語。</param>
    /// <param name="screenError"><paramref name="error"/>と同じ理由を画面の言語で書いた文。</param>
    /// <returns>組み立てられたかどうか。</returns>
    public bool TryBuild(bool dryRun, out ScanSettings? settings, out string error, out string screenError)
    {
        settings = null;
        error = "";
        screenError = "";
        // 画面では灰色にしてあるがキーボードなどで選ばれても子を起動しないようにする
        if (!SelectedRun.CanChoose)
        {
            error = string.Format(BlockedRunFormat, SelectedRun.Label, SelectedRun.Reason);
            screenError = L.T(BlockedRunFormat, SelectedRun.Display, SelectedRun.ReasonText);
            return false;
        }
        // 1つも選んでいない状態は子に渡すと「絞り込まない」と同じになるので断る
        foreach (var (chips, name) in new[]
                 {
                     (ModeChips, ModeName), (DifficultyChips, DifficultyName),
                     (MatchKindChips, MatchKindName), (CharacterChips, CharacterName),
                 })
        {
            if (chips.Any(c => c.IsSelected)) continue;
            error = string.Format(NoChipFormat, name);
            screenError = L.T(NoChipFormat, L.T(name));
            return false;
        }
        if (!TryNumber(MinStagesText, MinStagesName, out int? minStages, out error, out screenError)) return false;
        if (!TryNumber(MaxCountText, MaxCountName, out int? maxCount, out error, out screenError)) return false;
        if (!TryNumber(MinRecordVersionText, MinRecordVersionName, out int? minVersion, out error, out screenError)) return false;
        if (!TryMinutes(MaxMinutesText, out double? maxMinutes, out error, out screenError)) return false;
        if (!TryFps(out int fps, out error, out screenError)) return false;
        int? before = null, after = null;
        if (!HitWindowsFromConfig)
        {
            if (!TryNumber(HitWindowBeforeText, HitWindowBeforeName, out before, out error, out screenError)) return false;
            if (!TryNumber(HitWindowAfterText, HitWindowAfterName, out after, out error, out screenError)) return false;
            if (before is null || after is null)
            {
                error = HitWindowNeedsBothMessage;
                screenError = L.T(HitWindowNeedsBothMessage);
                return false;
            }
        }

        var built = new ScanSettings
        {
            Run = SelectedRun.Value,
            Modes = Picked(ModeChips).Select(i => (ScanMode)i).ToList(),
            Difficulties = Picked(DifficultyChips),
            MatchKinds = Picked(MatchKindChips).Select(i => (ScanMatchKind)i).ToList(),
            Characters = Picked(CharacterChips),
            OwnOnly = OwnOnly,
            MinStages = minStages ?? 0,
            Directories = [.. Directories],
            NoRecurse = NoRecurse,
            IncludeHigan = IncludeHigan,
            IncludeThprac = IncludeThprac,
            Order = SelectedOrder.Value,
            MaxCount = maxCount,
            MaxMinutes = maxMinutes,
            MinRecordVersion = minVersion,
            SkipUnrepairedHigan = SkipUnrepairedHigan,
            NoDraw = NoDraw,
            Fps = fps,
            SaveDataBackup = BackupSaveData,
            Backup = Backup,
            // 設定のとおりに消すときは指定を付けない。付けると新しいバックアップが極端に小さくても消すという意味になる
            DropOldBackups = Backup && DropOldBackups && !runDefaults.BackupKeepOne,
            KeepOldBackups = Backup && !DropOldBackups && runDefaults.BackupKeepOne,
            DryRun = dryRun,
            // nullは「設定に従う」。falseにすると「取らない」という指定になる
            HitWindows = HitWindowsFromConfig ? null : HitWindows,
            HitWindowBefore = before,
            HitWindowAfter = after,
            HitWindowQuick = HitWindowsFromConfig ? null : HitWindowQuick,
            HitWindowScopes = HitWindowsFromConfig
                ? null
                : HitWindowScopes.ToDictionary(s => s.Value, s => s.IsOn),
        };
        // 起動するときと同じ検証を先に通して始められない理由を確認の画面より前に出す
        try
        {
            _ = DriveLauncher.PreviewArguments(LaunchKind.Scan, new LaunchOptions { Scan = built });
        }
        catch (ArgumentException ex)
        {
            // 理由の文は日本語しかない。英語の画面では前置きだけを英語にして理由はそのまま出す
            error = ex.Message;
            screenError = L.Pick(ja: ex.Message, en: "Cannot start: " + ex.Message);
            return false;
        }
        settings = built;
        return true;
    }

    /// <summary>確認の文に載せる設定のまとめ。絞り込みと上限がないときも「なし」と書く。省くと指定が届かなかったのか指定していないのかを見分けられない。</summary>
    public string Summary()
    {
        var filters = new List<string>();
        AddPicked(filters, L.T("モード"), ModeChips);
        AddPicked(filters, L.T("難易度"), DifficultyChips);
        // StoryとExtraも絞り込まれると誤解されないようにMatchのみと書く
        AddPicked(filters, L.T("対戦区分（Matchのみ）"), MatchKindChips);
        AddPicked(filters, L.T("キャラ"), CharacterChips);
        if (OwnOnly) filters.Add(L.T("自分のリプレイのみ"));
        // 既定のオフのままなら載せない
        if (IncludeHigan) filters.Add(L.T("HiganRToolリプレイも走査"));
        if (IncludeHigan && !SkipUnrepairedHigan) filters.Add(L.T("HiganRTool v1.0.0以前で保存した未修復のリプレイも走査"));
        if (IncludeThprac) filters.Add(L.T("thpracリプレイも走査"));
        if (MinStagesText.Trim().Length > 0) filters.Add(L.T("最小ステージ数{0}", MinStagesText.Trim()));
        if (Directories.Count > 0)
            filters.Add(L.T("フォルダ{0}個", Directories.Count) + (NoRecurse ? L.T("（直下だけ）") : ""));

        var limits = new List<string>();
        if (MaxCountText.Trim().Length > 0) limits.Add(L.T("本数{0}", MaxCountText.Trim()));
        if (MaxMinutesText.Trim().Length > 0) limits.Add(L.T("総時間{0}分", MaxMinutesText.Trim()));
        if (MinRecordVersionText.Trim().Length > 0)
            limits.Add(L.T("Layer 0がバージョン{0}以上ならスキップ", MinRecordVersionText.Trim()));

        var separator = L.Pick(ja: " ／ ", en: " / ");
        var lines = new List<string>
        {
            L.T("走査モード: {0}", SelectedRun.Display),
            L.T("絞り込み: {0}", filters.Count > 0 ? string.Join(separator, filters) : L.T(NoneText)),
            L.T("処理順: {0}", SelectedOrder.Display),
            L.T("上限: {0}", limits.Count > 0 ? string.Join(separator, limits) : L.T(NoneText)),
            L.T("走査の速さ: 上限{0}／音と描画: {1}",
                FpsText.Trim() == "0" ? L.T(NoneText) : FpsText.Trim() + "fps",
                L.Pick(ja: NoDraw ? "止める" : "止めない", en: NoDraw ? "stopped" : "not stopped")),
            L.T("セーブデータのバックアップと比較: {0}", L.T(BackupSaveData ? "する" : "しない")),
            L.T("走査前バックアップ: {0}／前回のバックアップ: {1}",
                L.Pick(ja: Backup ? "作成する" : "作成しない", en: Backup ? "make one" : "do not make one"),
                OldBackupText()),
        };
        // 元に戻せない走査モードでは消えるものと残るものを書く
        if (SelectedRun.Value == ScanRun.Rescan)
            lines.Add(L.T("削除対象: 再走査したリプレイの前回の結果"));
        else if (SelectedRun.Value == ScanRun.ResetScans)
            lines.Add(L.T("削除対象（絞り込みに関係なくすべて）: 走査由来のマッチと走査の作業履歴 ／ 残るもの: {0}",
                          L.T(ResetScansKeepsNote)));
        else if (SelectedRun.Value == ScanRun.ResetAll)
            lines.Add(L.T("削除対象（絞り込みに関係なくすべて）: 全マッチ・リプレイの登録（{0}）／ Layer 0も新しく作り直します",
                          L.T(ResetAllWipesNote)));
        if (SelectedRun.Value != ScanRun.ResetAll) lines.Add(L.T(ScanReplacesNote));
        // 設定と違う取り方をするときだけ載せる
        if (!HitWindowsFromConfig)
        {
            var scopes = HitWindowScopes.Where(s => s.IsOn).Select(s => s.Display).ToList();
            lines.Add(L.T("被弾窓（今回の走査のみ）: {0}／前{1}・後{2}／クイック {3}／モード {4}",
                          L.Pick(ja: HitWindows ? "取得する" : "取得しない", en: HitWindows ? "capture" : "do not capture"),
                          HitWindowBeforeText.Trim(), HitWindowAfterText.Trim(),
                          L.Pick(ja: HitWindowQuick ? "起点にする" : "起点にしない",
                                 en: HitWindowQuick ? "use as a start point" : "do not use as a start point"),
                          scopes.Count == 0 ? L.T(NoneText) : string.Join(",", scopes)));
        }
        return string.Join("\n", lines);
    }

    /// <summary>確認の文に出す前の回のバックアップの扱い。</summary>
    private string OldBackupText()
        => Backup && DropOldBackups
            ? L.Pick(ja: "削除", en: "delete it")
            : L.Pick(ja: "残す", en: "keep it");

    private static void SetAll(ObservableCollection<ScanPickChip> chips, bool on)
    {
        foreach (var chip in chips) chip.IsSelected = on;
    }

    /// <summary>選択中のボタンの値。全部選択中なら「絞り込まない」を表す空を返す。</summary>
    private static IReadOnlyList<int> Picked(ObservableCollection<ScanPickChip> chips)
    {
        var picked = chips.Where(c => c.IsSelected).Select(c => c.Index).ToList();
        return picked.Count == chips.Count ? [] : picked;
    }

    private static void AddPicked(List<string> into, string name,
                                  ObservableCollection<ScanPickChip> chips)
    {
        var picked = Picked(chips);
        if (picked.Count == 0) return;
        into.Add(name + " " + string.Join(",", chips.Where(c => c.IsSelected).Select(c => c.Display)));
    }

    private static bool TryNumber(string text, string name, out int? value, out string error, out string screenError)
    {
        value = null;
        error = "";
        screenError = "";
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return true;
        if (!int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
        {
            error = string.Format(NotNumberFormat, name, trimmed);
            screenError = L.T(NotNumberFormat, L.T(name), trimmed);
            return false;
        }
        value = parsed;
        return true;
    }

    /// <summary>速さの上限を読む。空欄を上限なしとみなすと、消し忘れで上限が外れるので断る。</summary>
    private bool TryFps(out int value, out string error, out string screenError)
    {
        value = 0;
        if (!TryNumber(FpsText, FpsName, out int? fps, out error, out screenError)) return false;
        if (fps is int limit && FpsValid(limit))
        {
            value = limit;
            return true;
        }
        var shown = FpsText.Trim();
        error = string.Format(FpsRangeFormat, FpsName, ScanSettings.FpsMin, shown.Length > 0 ? shown : EmptyText);
        screenError = L.T(FpsRangeFormat, L.T(FpsName), ScanSettings.FpsMin, shown.Length > 0 ? shown : L.T(EmptyText));
        return false;
    }

    private static bool TryMinutes(string text, out double? value, out string error, out string screenError)
    {
        value = null;
        error = "";
        screenError = "";
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return true;
        if (!double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
        {
            error = string.Format(MinutesNotNumberFormat, trimmed);
            screenError = L.T(MinutesNotNumberFormat, trimmed);
            return false;
        }
        value = parsed;
        return true;
    }
}
