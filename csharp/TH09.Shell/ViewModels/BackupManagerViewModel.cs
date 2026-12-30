using System.Collections.ObjectModel;
using System.Runtime.Versioning;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Record;
using TH09.Shell.Data;

namespace TH09.Shell.ViewModels;

/// <summary>バックアップの一覧の1行。</summary>
/// <param name="Folder">バックアップのフォルダ。大きさとファイルの数も入っている。</param>
/// <param name="Complete">完成したバックアップかどうか。</param>
internal sealed record BackupRow(BackupFolder Folder, bool Complete)
{
    /// <summary>フォルダ名（<c>scan_&lt;日時&gt;</c>）。</summary>
    public string Name => System.IO.Path.GetFileName(Folder.Path);

    public string KindText => Complete ? L.T("完成") : L.T("未完成");

    /// <summary>合計の大きさとファイルの数。</summary>
    public string SizeText => L.T("{0} / ファイル{1}個", BackupLayout.Size(Folder.Bytes), Folder.Files);

    /// <summary>一覧に出す1行。<c>ListBox</c>が項目の<c>ToString</c>を表示する。</summary>
    public override string ToString() => L.T("{0}　{1}　{2}", Name, KindText, SizeText);
}

/// <summary>設定の「走査」タブにあるバックアップの一覧と削除。</summary>
/// <remarks>
/// 一覧の作成と削除は<see cref="BackupLayout"/>がする。次のどれかに当てはまる間は「削除」を押せなくして理由を1行出す。
/// 1. このアプリの走査が動いている
/// 2. 別のプロセスの走査が動いている（<see cref="BackupLayout.ScanIsActiveElsewhere"/>）
/// 3. 作成中のバックアップがある。走査がバックアップを取っている間は2で見つけられないことがあるので分けて調べる（推定）
/// 確認の「はい」を押したときにも同じことを調べる。3の数は一覧を最後に読んだときの値を使う。
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed partial class BackupManagerViewModel : ObservableObject
{
    private const string Category = "バックアップ";

    public const string ConfirmTitle = "バックアップを削除します";

    /// <summary>完成したバックアップの最後の1つを消すときに確認に足す文。</summary>
    public const string LastCompleteNote = "削除すると復元できるバックアップがなくなります。";

    public const string EmptyText = "バックアップはありません";

    public const string BlockedByRunningScan = "走査中のため削除できません";

    public const string BlockedByOtherScan = "別のプロセスが走査中のため削除できません";

    public const string BlockedByInProgress = "作成中のバックアップがあるため削除できません。";

    public const string BlockedByRemoving = "バックアップの削除処理中のため実行できません。";

    private readonly Func<string> rootOf;
    private readonly Func<DateTime> nowOf;
    private readonly Func<string, long> freeOf;
    private readonly Func<string, string, DateTime, BackupRemoveResult> removeOp;

    // 削除の最中か。削除は別のスレッドで動くので終わるまで次の削除と一覧の読み直しをさせない。読み書きはUIスレッドだけでする
    private bool isRemoving;

    // 確認を出したときに選んでいた行。「はい」でこれを消す
    private BackupRow? pending;

    // 作成中のバックアップの数。Refreshで一覧を読んだときに変わる
    private int inProgress;

    /// <param name="rootOf">バックアップの保存先のフォルダを返す関数。</param>
    /// <param name="nowOf">現在時刻を返す関数。<c>null</c>なら実際の時刻。</param>
    /// <param name="scanActiveOutside">別のプロセスの走査が動いているかを返す関数。<c>null</c>なら<see cref="BackupLayout.ScanIsActiveElsewhere"/>で調べる。</param>
    /// <param name="freeOf">保存先の空き（バイト）を返す関数。負の値 = 分からない。<c>null</c>なら実際のディスクを調べる。</param>
    /// <param name="removeOp">削除をする関数。<c>null</c>なら<see cref="BackupLayout.Remove"/>。</param>
    public BackupManagerViewModel(Func<string> rootOf, Func<DateTime>? nowOf = null,
                                  Func<bool>? scanActiveOutside = null,
                                  Func<string, long>? freeOf = null,
                                  Func<string, string, DateTime, BackupRemoveResult>? removeOp = null)
    {
        this.removeOp = removeOp ?? BackupLayout.Remove;
        this.rootOf = rootOf ?? throw new ArgumentNullException(nameof(rootOf));
        this.nowOf = nowOf ?? (() => DateTime.Now);
        if (scanActiveOutside is not null) Gate.ScanActiveOutside = scanActiveOutside;
        this.freeOf = freeOf ?? FreeBytes;
    }

    /// <summary>バックアップの保存先のフォルダ。</summary>
    internal string Root => rootOf();

    /// <summary>走査が動いているかの判断。</summary>
    internal DestructiveGate Gate { get; } = new();

    /// <summary>このアプリの走査が動いているかを返す関数。<see cref="DriveControlViewModel"/>が入れる。結果が変わったら<see cref="NotifyScanChanged"/>を呼ぶ。</summary>
    public Func<bool> IsScanRunning { get => Gate.IsScanRunning; set => Gate.IsScanRunning = value; }

    /// <summary>完成したバックアップと未完成のバックアップ。作成中のものは入れない。</summary>
    public ObservableCollection<BackupRow> Rows { get; } = [];

    [ObservableProperty]
    public partial int SelectedIndex { get; set; } = -1;

    [ObservableProperty]
    public partial string SummaryText { get; set; } = "";

    /// <summary>削除できない理由。削除できるときは空。</summary>
    [ObservableProperty]
    public partial string BlockedText { get; set; } = "";

    [ObservableProperty]
    public partial string ResultText { get; set; } = "";

    /// <summary>「削除」を押せるか。行を選んでいて<see cref="BlockedText"/>が空なら押せる。</summary>
    [ObservableProperty]
    public partial bool CanRemove { get; set; }

    [ObservableProperty]
    public partial bool IsConfirmOpen { get; set; }

    [ObservableProperty]
    public partial string ConfirmText { get; set; } = "";

    public string ConfirmHeader => L.T(ConfirmTitle);

    public bool HasBlocked => BlockedText.Length > 0;

    public bool IsEmpty => Rows.Count == 0;

    public string EmptyLabel => L.T(EmptyText);

    partial void OnBlockedTextChanged(string value) => OnPropertyChanged(nameof(HasBlocked));

    partial void OnSelectedIndexChanged(int value) => Recompute();

    /// <summary>今は削除できない理由。削除できるなら<c>null</c>。</summary>
    /// <remarks>ログにも使うので日本語のまま返す。画面に出すときに<c>L.T</c>で訳す。</remarks>
    internal string? BlockReason()
    {
        if (isRemoving) return BlockedByRemoving;
        var scan = Gate.ScanBlocking();
        if (scan == ScanBlock.Own) return BlockedByRunningScan;
        if (scan == ScanBlock.Outside) return BlockedByOtherScan;
        if (inProgress > 0) return BlockedByInProgress;
        return null;
    }

    /// <summary>一覧と空きを読み直して削除できるかを調べ直す。</summary>
    [RelayCommand(CanExecute = nameof(CanRefresh))]
    public void Refresh()
    {
        // 削除の途中の一覧を出さない。削除が終わるとConfirmRemoveが読み直す
        if (isRemoving) return;
        var root = rootOf();
        BackupInventory inv;
        try
        {
            inv = BackupLayout.List(root, nowOf());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 読めなかったときに空の一覧だけを出すとバックアップがないように見えるので理由を出す
            Rows.Clear();
            inProgress = 0;
            SelectedIndex = -1;
            SummaryText = L.T("バックアップの保存先を読み込めませんでした: {0}", ex.Message);
            OnPropertyChanged(nameof(IsEmpty));
            Recompute();
            return;
        }
        Rows.Clear();
        foreach (var e in inv.Entries) Rows.Add(new BackupRow(e.Folder, e.Complete));
        inProgress = inv.InProgress;
        SelectedIndex = -1;
        var free = freeOf(root);
        SummaryText = L.T("合計{0}（{1}件）／ 保存先の空き{2}",
                          BackupLayout.Size(inv.Entries.Sum(e => e.Folder.Bytes)), Rows.Count,
                          free < 0 ? L.T("不明") : BackupLayout.Size(free));
        OnPropertyChanged(nameof(IsEmpty));
        Recompute();
    }

    public bool CanRefresh => !isRemoving;

    /// <summary>走査が始まったか終わったときに呼ぶ。</summary>
    public void NotifyScanChanged() => Recompute();

    private void Recompute()
    {
        BlockedText = BlockReason() is { } reason ? L.T(reason) : "";
        CanRemove = SelectedIndex >= 0 && SelectedIndex < Rows.Count && BlockedText.Length == 0;
    }

    /// <summary>選んでいるバックアップを削除する確認を出す。</summary>
    [RelayCommand]
    private void Remove()
    {
        Recompute();
        if (!CanRemove) return;
        var row = Rows[SelectedIndex];
        pending = row;
        var text = L.T("{0}（{1}）を削除します", row.Name, row.SizeText);
        // 未完成のバックアップからは復元できないので数えるのは完成したものだけ
        if (row.Complete && Rows.Count(r => r.Complete) == 1) text += "\n" + L.T(LastCompleteNote);
        ConfirmText = text;
        IsConfirmOpen = true;
    }

    /// <summary>確認の「はい」。別のスレッドで削除する。終わったら結果を出して一覧を読み直す。</summary>
    [RelayCommand]
    private async Task ConfirmRemove()
    {
        IsConfirmOpen = false;
        var row = pending;
        pending = null;
        if (row is null) return;
        // 確認を出している間に走査が始まることがあるのでもう一度調べる
        if (BlockReason() is { } why)
        {
            ResultText = L.T("削除していません: {0}", L.T(why));
            LogSource.Info(Category, ConfirmTitle + ": 消していません（" + why + "）: " + row.Name);
            Recompute();
            return;
        }
        var root = rootOf();
        var now = nowOf();
        var op = removeOp;
        var path = row.Folder.Path;
        isRemoving = true;
        RefreshCommand.NotifyCanExecuteChanged();
        ResultText = L.T("削除しています: {0}（{1}）", row.Name, row.SizeText);
        Recompute();
        BackupRemoveResult result;
        try
        {
            result = await Task.Run(() => op(root, path, now));
        }
        catch (Exception ex)
        {
            // 例外を外へ出すとisRemovingがtrueのまま残り、アプリを再起動するまで削除できなくなる
            result = new BackupRemoveResult(null, "消せませんでした: " + ex.GetType().Name + ": " + ex.Message);
        }
        isRemoving = false;
        RefreshCommand.NotifyCanExecuteChanged();
        if (result.Removed is { } gone)
        {
            ResultText = L.T("削除しました: {0}（{1}）", row.Name, BackupLayout.Size(gone.Bytes));
            LogSource.Info(Category, ConfirmTitle + ": はい（" + row.Name + "・"
                                     + BackupLayout.Size(gone.Bytes) + " / " + "ファイル" + gone.Files + "個を消しました）");
        }
        else
        {
            ResultText = L.T("削除していません: {0}", result.Reason ?? "");
            LogSource.Warn(Category, ConfirmTitle + ": 消していません（" + result.Reason + "）");
        }
        Refresh();
    }

    /// <summary>確認の「いいえ」。削除せずに閉じてログに残す。</summary>
    [RelayCommand]
    private void CancelRemove()
    {
        IsConfirmOpen = false;
        var name = pending?.Name ?? "";
        pending = null;
        LogSource.Info(Category, ConfirmTitle + ": いいえ（消していません）: " + name);
    }

    /// <summary>フォルダがあるドライブの空き（バイト）。調べられなければ-1。</summary>
    private static long FreeBytes(string root)
    {
        try
        {
            var top = Path.GetPathRoot(Path.GetFullPath(root));
            return string.IsNullOrEmpty(top) ? -1 : new DriveInfo(top).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or ArgumentException)
        {
            return -1;
        }
    }
}
