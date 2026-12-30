using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Record;
using TH09.Shell.Data;

namespace TH09.Shell.ViewModels;

/// <summary>起動時にゲームのフォルダが未登録なら開く「初回設定」。</summary>
/// <remarks>
/// ゲームフォルダとプレイヤー名の入力と保存は<see cref="AppSettingsViewModel"/>に任せる。
/// このクラスが受け持つのは、開閉、データベースの欄、保存できる条件、保存した後の一括登録の開始。
/// </remarks>
internal sealed partial class FirstRunSetupViewModel : ObservableObject
{
    public const string Title = "初回設定";

    private const string Category = "起動";

    /// <summary>保存した後にゲームフォルダが空に戻っていたときの理由。</summary>
    public const string GameDirWriteFailedText = "ゲームフォルダを保存できませんでした。設定ファイルの保存先に書き込めるか確認してください。";

    private readonly DriveControlViewModel drive;

    private AppSettingsViewModel Settings => drive.Settings;

    public FirstRunSetupViewModel(DriveControlViewModel drive)
    {
        this.drive = drive;
        Settings.PropertyChanged += OnSettingsChanged;
        // OwnPlayerNamesは設定を読み直しても同じインスタンスなので購読し直さなくてよい。
        Settings.OwnPlayerNames.CollectionChanged += (_, _) => RefreshCanSave();
    }

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>データベースの欄を出すか。本体DBがないときに出す。</summary>
    [ObservableProperty]
    public partial bool ShowDatabase { get; set; }

    /// <summary>「作成して一括登録」のチェック。</summary>
    [ObservableProperty]
    public partial bool CreateDatabase { get; set; } = true;

    [ObservableProperty]
    public partial string DatabasePathText { get; set; } = "";

    /// <summary>保存できなかった理由か、保存した後の注意。なければ空。ウィンドウを開いたまま表示する。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFailure))]
    public partial string FailureText { get; set; } = "";

    public bool HasFailure => FailureText.Length > 0;

    // 保存の注意を一度出したか。注意が残ったままでも次の「保存」で閉じられるようにする
    private bool warningShown;

    public string Header => L.T(Title);

    /// <summary>ゲームフォルダの欄の文字。未登録なら空で、画面は代わりに「未登録」を赤字で出す。</summary>
    public string GameDirPathText => Settings.GameDirText;

    public bool IsGameDirUnset => Settings.GameDirText.Length == 0;

    /// <summary>選んだゲームフォルダに対応するユーザーデータのフォルダ。実在しなければ<c>null</c>。</summary>
    private string? UserDataPath
        => Settings.GameDirText.Length == 0
            ? null
            : Paths.UserDataDirFor(Settings.GameDirText, Settings.VirtualStoreRootOverride);

    public bool HasUserData => UserDataPath is not null;

    public string UserDataText => UserDataPath is { } p ? L.T("ユーザーデータ: {0}", p) : "";

    /// <summary>「保存」を押せるか。ゲームフォルダとプレイヤー名の両方が要る。</summary>
    /// <remarks>入力欄に打って「追加」を押していない名前も1つに数える。空白だけの入力は数えない。</remarks>
    public bool CanSave
        => Settings.GameDirText.Trim().Length > 0
           && (Settings.OwnPlayerNames.Count > 0 || Settings.OwnPlayerNameDraft.Trim().Length > 0);

    /// <summary>入力欄を設定ファイルの値に戻して初回設定を開く。</summary>
    internal void Open(bool showDatabase, string? mainDbPath)
    {
        Settings.RefreshReplayFolders();
        Settings.OwnPlayerNameDraft = "";
        FailureText = "";
        warningShown = false;
        ShowDatabase = showDatabase;
        CreateDatabase = true;
        DatabasePathText = showDatabase ? L.T("パス: {0}", mainDbPath) : "";
        IsOpen = true;
        RefreshGameDirViews();
    }

    /// <summary>監視の子プロセスが見つけて登録したゲームフォルダを、開いている初回設定に反映する。</summary>
    internal void PickUpRegisteredGameDir()
    {
        if (IsOpen && IsGameDirUnset) Settings.PickUpRegisteredGameDir();
    }

    internal void Close()
    {
        IsOpen = false;
        ShowDatabase = false;
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        // Executeは押せる条件を見ずに動くので条件をもう一度見る。
        if (!CanSave) return;
        // 「追加」を押していない名前も保存に含める。
        if (Settings.OwnPlayerNameDraft.Trim().Length > 0) Settings.AddOwnPlayerNameCommand.Execute(null);
        if (!Settings.TrySave())
        {
            FailureText = Settings.SaveResultText;
            return;
        }
        // エラーが返らなくても、読み直した値が空なら保存できていない。
        if (Settings.GameDirText.Length == 0)
        {
            FailureText = L.T("保存を中止しました: {0}", L.T(GameDirWriteFailedText));
            return;
        }
        // 注意は閉じる前に一度見せる。閉じると設定画面を開くまで目に入らない
        if (Settings.SaveWarned && !warningShown)
        {
            warningShown = true;
            FailureText = Settings.SaveResultText;
            Settings.SaveResultText = "";
            return;
        }
        // 残すと、次に設定画面を開いたときにこの保存の結果が表示される。
        Settings.SaveResultText = "";
        bool import = ShowDatabase && CreateDatabase;
        FailureText = "";
        Close();
        LogSource.Info(Category, Title + ": 保存しました" + (import ? "（データベースを作成して一括登録）" : ""));
        if (import) drive.ImportWithGameFolders(onlyIfEmpty: false);
    }

    /// <summary>保存せずに閉じ、入力を設定ファイルの値へ戻す。次の起動でまた開く。</summary>
    [RelayCommand]
    private void Defer()
    {
        Close();
        Settings.ReloadCommand.Execute(null);
        LogSource.Info(Category, Title + ": 後で（まだ登録していません）");
    }

    /// <summary>自己検査の画像のために、設定ファイルへ書かずに入力欄へ仮の値を入れる。</summary>
    internal void PreviewForShot(bool filled, string gameDir, string virtualStoreRoot)
    {
        Settings.VirtualStoreRootOverride = virtualStoreRoot;
        Settings.OwnPlayerNames.Clear();
        Settings.OwnPlayerNameDraft = "";
        Settings.GameDirText = "";
        if (filled)
        {
            Settings.SetGameDir(gameDir);
            Settings.OwnPlayerNames.Add("Mako");
        }
        RefreshGameDirViews();
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettingsViewModel.GameDirText)) RefreshGameDirViews();
        else if (e.PropertyName == nameof(AppSettingsViewModel.OwnPlayerNameDraft)) RefreshCanSave();
    }

    private void RefreshGameDirViews()
    {
        OnPropertyChanged(nameof(GameDirPathText));
        OnPropertyChanged(nameof(IsGameDirUnset));
        OnPropertyChanged(nameof(HasUserData));
        OnPropertyChanged(nameof(UserDataText));
        RefreshCanSave();
    }

    private void RefreshCanSave()
    {
        OnPropertyChanged(nameof(CanSave));
        SaveCommand.NotifyCanExecuteChanged();
    }
}
