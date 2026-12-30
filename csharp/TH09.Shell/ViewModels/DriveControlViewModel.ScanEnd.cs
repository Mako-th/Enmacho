using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Record;
using TH09.Shell.Data;

namespace TH09.Shell.ViewModels;

/// <summary>走査の終了のウィンドウ。走査が終わったときに結果を出す。</summary>
/// <remarks>
/// 出す値は走査の子プロセスの出力から読み取ったもの（<see cref="DriveProcessState"/>の<c>Last...</c>）。読み取れなかった項目は0とせず行ごと省く。
/// ウィンドウを出すのは次のとき。対象が0件のときや結果を出力せずに異常終了したときは上段の1行に任せる。
/// 1. 結果の内訳を出力した（<see cref="ScanProgressLines.TryParseBatchOutcome"/>）。途中で止まった走査も含む
/// 2. 未登録のリプレイがあって始めなかった（<see cref="ScanProgressLines.UnregisteredExitCode"/>）
/// 3. セーブデータのバックアップを取れずに始めなかった（<see cref="ScanProgressLines.SaveDataBackupFailedExitCode"/>）
/// 4. 新規走査の結果を反映できなかった（<see cref="ScanProgressLines.TryParseNotReflected"/>）
/// </remarks>
internal sealed partial class DriveControlViewModel
{
    /// <summary>最後まで走査し、失敗・中身が空・照合不一致・被弾窓の欠けがどれもないときの見出し。</summary>
    public const string ScanEndSuccessTitle = "走査が正常に終了しました";

    /// <summary>最後まで走査したが、確認の要るリプレイがあるときの見出し。</summary>
    public const string ScanEndDoneTitle = "走査が終了しました";

    /// <summary>途中で止まったときの見出し。</summary>
    public const string ScanEndStoppedTitle = "走査が停止しました";

    /// <summary>走査を始めなかったときの見出し。</summary>
    public const string ScanEndNotStartedTitle = "走査を開始できませんでした";

    [ObservableProperty]
    public partial bool IsScanEndOpen { get; set; }

    [ObservableProperty]
    public partial string ScanEndTitle { get; set; } = "";

    /// <summary>走査を始めなかった理由か、結果を反映できなかった理由。どちらでもなければ空。</summary>
    [ObservableProperty]
    public partial string ScanEndMessage { get; set; } = "";

    [ObservableProperty]
    public partial bool HasScanEndMessage { get; set; }

    /// <summary>対象・記録済み・失敗などの本数と所要時間の表。</summary>
    public ObservableCollection<ScanEndRow> ScanEndRows { get; } = [];

    [ObservableProperty]
    public partial bool HasScanEndRows { get; set; }

    [ObservableProperty]
    public partial string ScanEndCompareHeader { get; set; } = "";

    /// <summary>走査の前後でセーブデータを比べた結果。</summary>
    public ObservableCollection<ScanEndLine> ScanEndCompareLines { get; } = [];

    [ObservableProperty]
    public partial bool HasScanEndCompare { get; set; }

    /// <summary>記録できなかったリプレイの本数。リプレイの名前は子プロセスの出力から読み取れないので出さない。</summary>
    public ObservableCollection<ScanEndLine> ScanEndFailedLines { get; } = [];

    [ObservableProperty]
    public partial bool HasScanEndFailed { get; set; }

    public string ScanEndFailedHeader => L.T("記録できなかったリプレイ");

    /// <summary>走査の前に取ったセーブデータのバックアップのフォルダ。取っていなければ<c>null</c>。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenScanEndBackup))]
    public partial string? ScanEndBackupFolder { get; set; }

    public bool CanOpenScanEndBackup => ScanEndBackupFolder is { Length: > 0 };

    /// <summary>ログのフォルダを返す関数。診断が差し替える。</summary>
    internal Func<string?> LogFolderProvider { get; set; }
        = () => OperatingSystem.IsWindows() ? TH09.Settings.Paths.Default.LogsDir : null;

    public string? ScanEndLogFolder => LogFolderProvider();

    [RelayCommand]
    private void CloseScanEnd() => IsScanEndOpen = false;

    /// <summary>走査の結果からウィンドウの中身を作って開く。出すものがなければ開かない。</summary>
    private void ShowScanEnd(DriveProcessState s)
    {
        ScanEndRows.Clear();
        ScanEndCompareLines.Clear();
        ScanEndFailedLines.Clear();
        HasScanEndRows = HasScanEndCompare = HasScanEndFailed = HasScanEndMessage = false;
        ScanEndMessage = "";
        ScanEndCompareHeader = "";
        ScanEndBackupFolder = s.LastSaveDataBackup?.Folder;

        var code = s.LastExitCode;
        if (code == ScanProgressLines.SaveDataBackupFailedExitCode)
        {
            ScanEndTitle = L.T(ScanEndNotStartedTitle);
            // 走査のウィンドウと同じ項目名を出す
            var label = L.T(AppSettingsViewModel.ScanSaveDataBackupLabel);
            ScanEndMessage = s.LastSaveDataBackupFailure is { } why
                ? L.T("セーブデータをバックアップできなかったため、走査を開始しませんでした。\n理由: {0}\n走査のウィンドウの「{1}」をオフにすると、バックアップなしで走査できます。", why, label)
                : L.T("セーブデータをバックアップできなかったため、走査を開始しませんでした。\n走査のウィンドウの「{0}」をオフにすると、バックアップなしで走査できます。", label);
            HasScanEndMessage = true;
            IsScanEndOpen = true;
            return;
        }
        if (code == ScanProgressLines.UnregisteredExitCode)
        {
            ScanEndTitle = L.T(ScanEndNotStartedTitle);
            ScanEndMessage = s.LastUnregisteredCount is int n
                ? L.T("未登録のリプレイが{0}本あるため、走査を開始しませんでした。\n再度「走査準備」を押すと、登録してから走査の予定を表示します。", Num3(n))
                : L.T("未登録のリプレイがあるため、走査を開始しませんでした。\n再度「走査準備」を押すと、登録してから走査の予定を表示します。");
            HasScanEndMessage = true;
            IsScanEndOpen = true;
            return;
        }
        // 結果の内訳を出力せずに終わっても反映できなかったことは伝える
        if (s.LastScanBatchResult is not { } batch)
        {
            if (s.LastNotReflected is not { } lost)
            {
                // 上で中身を消したので、前の走査の結果が開いたままなら閉じる
                IsScanEndOpen = false;
                return;
            }
            ScanEndTitle = L.T(ScanEndStoppedTitle);
            ShowNotReflected(lost);
            AddCompareLines(s);
            IsScanEndOpen = true;
            return;
        }

        var clean = code is null or 0 && s.LastNotReflected is null && s.LastHitWindowsLost is not > 0
                    && batch is { Failed: 0, Empty: 0, Mismatch: 0, Skipped: 0 };
        ScanEndTitle = L.T(s.LastScanStopReason is not null ? ScanEndStoppedTitle
                           : clean ? ScanEndSuccessTitle : ScanEndDoneTitle);
        var recorded = batch.Ok + batch.Mismatch;
        ScanEndRows.Add(new ScanEndRow(L.T("対象"), L.T("{0}本", Num3(batch.Total))));
        ScanEndRows.Add(new ScanEndRow(L.T("記録済み"),
            L.T("{0}本", Num3(recorded))
            + (batch.Mismatch > 0 ? L.T("（うち照合不一致{0}本）", Num3(batch.Mismatch)) : "")));
        ScanEndRows.Add(new ScanEndRow(L.T("中身が空です"), L.T("{0}本", Num3(batch.Empty))));
        ScanEndRows.Add(new ScanEndRow(L.T("失敗"), L.T("{0}本", Num3(batch.Failed))));
        if (batch.Skipped > 0)
            ScanEndRows.Add(new ScanEndRow(L.T("未処理"), L.T("{0}本", Num3(batch.Skipped))));
        if (s.LastBatchMinutes is double minutes)
            ScanEndRows.Add(new ScanEndRow(L.T("所要時間"), TookText(minutes)));
        // 子プロセスは途中で止まったときだけ理由を出力する
        ScanEndRows.Add(new ScanEndRow(L.T("停止理由"),
            s.LastScanStopReason is { } stopReason ? StopReasonText(stopReason) : L.T("完走", ctx: "scan-end")));
        HasScanEndRows = true;

        if (s.LastNotReflected is { } failure) ShowNotReflected(failure);
        AddCompareLines(s);

        // 照合不一致は記録できているが、内容の確認が要るのでここにも出す
        if (batch.Failed > 0)
            ScanEndFailedLines.Add(new ScanEndLine(L.T("・失敗{0}本", Num3(batch.Failed)), ScanEndTone.Plain));
        if (batch.Empty > 0)
            ScanEndFailedLines.Add(new ScanEndLine(L.T("・中身が空{0}本", Num3(batch.Empty)), ScanEndTone.Plain));
        if (batch.Mismatch > 0)
            ScanEndFailedLines.Add(new ScanEndLine(L.T("・照合不一致{0}本（記録は保存されています）", Num3(batch.Mismatch)),
                                                   ScanEndTone.Plain));
        if (s.LastHitWindowsLost is int windows && windows > 0)
            ScanEndFailedLines.Add(new ScanEndLine(L.T("・被弾窓が欠けたリプレイ{0}本（ほかの記録は保存されています）", Num3(windows)),
                                                   ScanEndTone.Plain));
        if (ScanEndFailedLines.Count > 0)
        {
            ScanEndFailedLines.Add(new ScanEndLine(L.T("・対象のリプレイはログフォルダで確認してください。"),
                                                   ScanEndTone.Plain));
            HasScanEndFailed = true;
        }
        OnPropertyChanged(nameof(ScanEndLogFolder));
        IsScanEndOpen = true;
    }

    /// <summary>新規走査の結果を反映できなかったことを伝える文を作る。理由、新しい結果のファイルの場所、次にすることの順に並べる。</summary>
    private void ShowNotReflected(ScanProgressLines.SwapFailure f)
    {
        var restoreNeeded = f.Kind is ScanProgressLines.SwapFailureKind.Unrestored
                            or ScanProgressLines.SwapFailureKind.Pending;
        var lines = new List<string> { L.T("走査の結果を反映できませんでした。") };
        // 元に戻せていないときは以前の結果が無事とは限らない
        if (!restoreNeeded) lines.Add(L.T("これまでの走査結果は変更されていません。"));
        lines.Add(L.T("理由: {0}", SwapReasonText(f)));
        if (f.Files.Count > 0)
        {
            lines.Add(L.T("新しい結果のファイル:"));
            lines.AddRange(f.Files);
        }
        else if (f.Removed)
        {
            lines.Add(L.T("記録がないため、作成途中のファイルを削除しました。"));
        }
        lines.Add(f.Kind switch
        {
            ScanProgressLines.SwapFailureKind.Unrestored or ScanProgressLines.SwapFailureKind.Pending
                => L.T("このアプリを再起動してください。元の状態に戻った後、新規走査を再度実行してください。"),
            ScanProgressLines.SwapFailureKind.Held or ScanProgressLines.SwapFailureKind.Midway
                => L.T("このアプリを再起動してから、新規走査を再度実行してください。"),
            _ => L.T("新規走査を再度実行してください。"),
        });
        ScanEndMessage = string.Join("\n", lines);
        HasScanEndMessage = true;
    }

    /// <summary>結果を反映できなかった理由を画面の言語で返す。種類が分からなければ子プロセスの文をそのまま返す。</summary>
    private static string SwapReasonText(ScanProgressLines.SwapFailure f) => f.Kind switch
    {
        ScanProgressLines.SwapFailureKind.NotFinished => L.T("走査が最後まで完了しませんでした"),
        ScanProgressLines.SwapFailureKind.NoRecords => L.T("記録できたリプレイがありません"),
        ScanProgressLines.SwapFailureKind.Held => L.T("ファイルが使用中です（{0}）", f.Detail),
        ScanProgressLines.SwapFailureKind.Midway => L.T("ファイルの入れ替えに失敗しました（{0}）", f.Detail),
        ScanProgressLines.SwapFailureKind.Unrestored => L.T("ファイルの入れ替えに失敗し、元に戻せませんでした（{0}）", f.Detail),
        ScanProgressLines.SwapFailureKind.Pending => L.T("前回の入れ替えの後処理が完了していません（{0}）", f.Detail),
        _ => f.Detail,
    };

    /// <summary>走査が途中で止まった理由を画面の言語で返す。</summary>
    /// <remarks>種類が分からなければ（<see cref="ScanProgressLines.StopReasonKind.Unknown"/>）子プロセスの文をそのまま返す。「中身が空」の括弧の中は子プロセスの文なので英語の画面でも日本語になる。</remarks>
    internal static string StopReasonText(string reason)
    {
        var info = ScanProgressLines.ParseStopReasonText(reason);
        return info.Kind switch
        {
            ScanProgressLines.StopReasonKind.UserStop => L.T("停止の操作（停止ボタンまたはCtrl+C）"),
            ScanProgressLines.StopReasonKind.TimeLimit => L.T("時間上限（{0}分）", info.Text),
            ScanProgressLines.StopReasonKind.ConsecutiveEmpty => L.T("{0}本連続で中身が空（{1}）", Num(info.Count), info.Text),
            ScanProgressLines.StopReasonKind.ConsecutiveFailed => L.T("{0}本連続の失敗", Num(info.Count)),
            ScanProgressLines.StopReasonKind.GameGone => L.T("ゲームが終了しました（異常終了した可能性があります）"),
            _ => reason, // Ctrl+Cと種類が分からない文
        };
    }

    /// <summary>セーブデータを比べた結果の行を足す。バックアップを取ったのに結果を読み取れなければそのことを出し、取っていなければ何も足さない。</summary>
    private void AddCompareLines(DriveProcessState s)
    {
        var folderName = s.LastSaveDataBackup?.Folder is { } folder
            ? Path.GetFileName(folder.TrimEnd('\\', '/')) : null;
        ScanEndCompareHeader = folderName is { Length: > 0 }
            ? L.T("セーブデータ比較（{0}と今）", folderName)
            : L.T("セーブデータ比較");
        if (s.LastSaveDataCompare is { } c)
        {
            if (c.Unchanged)
            {
                ScanEndCompareLines.Add(new ScanEndLine(
                    L.T("・照合した{0}本: 変更なし", Num3(c.Checked)), ScanEndTone.Ok));
            }
            else
            {
                ScanEndCompareLines.Add(new ScanEndLine(
                    L.T("・照合した{0}本のうち、変更{1}本・追加{2}本・削除{3}本", Num3(c.Checked), Num3(c.Changed),
                        Num3(c.Added), Num3(c.Removed)), ScanEndTone.Warn));
                if (c.ScanLeftovers > 0)
                    ScanEndCompareLines.Add(new ScanEndLine(
                        L.T("・追加のうち{0}本は、走査の一時ファイルの残りです。", Num3(c.ScanLeftovers)),
                        ScanEndTone.Warn));
                ScanEndCompareLines.Add(new ScanEndLine(L.T("・ファイル名はログフォルダで確認してください。"),
                                                        ScanEndTone.Plain));
            }
            HasScanEndCompare = true;
        }
        else if (s.LastSaveDataBackup is not null)
        {
            ScanEndCompareLines.Add(new ScanEndLine(
                L.T("・比較結果を読み込めませんでした。詳細はログを確認してください。"), ScanEndTone.Warn));
            HasScanEndCompare = true;
        }
    }

    /// <summary>分を「9時間52分」の形にする。四捨五入して0分なら「1分未満」。</summary>
    private static string TookText(double minutes)
    {
        var total = (int)Math.Round(minutes, MidpointRounding.AwayFromZero);
        if (total <= 0) return L.T("1分未満");
        var hours = total / 60;
        var rest = total % 60;
        return hours > 0
            ? L.T("{0}時間{1}分", hours.ToString(CultureInfo.InvariantCulture), rest.ToString(CultureInfo.InvariantCulture))
            : L.T("{0}分", rest.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>画像を撮るために終了のウィンドウを出す。子プロセスは起動しない。</summary>
    internal void PreviewScanEndForShot(DriveProcessState state) => ShowScanEnd(state);
}
