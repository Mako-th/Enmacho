using System.Runtime.Versioning;
using TH09.Record;

namespace TH09.Drive;

/// <summary>一括走査の前にゲームのセーブデータ（score.dat・th09.cfg・リプレイ）のバックアップを取り、走査の後に比べる。</summary>
/// <remarks>
/// 走査がセーブデータを変えていないことを後から示せるようにするため。
/// 1. バックアップを取る。取れなければ走査を始めず<see cref="ScanProgressLines.SaveDataBackupFailedExitCode"/>で終わる
/// 2. 走査する
/// 3. バックアップと今のセーブデータを比べる。走査が中断や例外で終わっても行う
/// 比べるのは走査がスロットを元に戻しLayer 0を入れ替えた後。比べた結果も比較の失敗も走査の終了コードを変えない。
/// 取るかどうかは<see cref="ScanSaveDataPolicy"/>が決める（アプリ本体も同じ判定を使う）。
/// 置き場所は引数の<see cref="Paths"/>だけを使い、<see cref="Paths.Default"/>で代用しない。
/// </remarks>
[SupportedOSPlatform("windows")]
public static class ScanSaveData
{
    /// <summary>検査用の差し替え。本番では渡さない。</summary>
    /// <param name="VirtualStoreRoot"><c>VirtualStore</c>フォルダの場所。nullなら本物。</param>
    /// <param name="FreeBytesOf">バックアップの置き場所の空き容量を返す関数。nullなら本物のドライブを調べる。関数がnullを返すと空き容量を読めなかったとみなす。</param>
    /// <param name="Now">バックアップのフォルダ名に使う日時。nullなら現在時刻。</param>
    public sealed record Seams(string? VirtualStoreRoot = null, Func<string, long?>? FreeBytesOf = null,
                               DateTime? Now = null);

    /// <summary>セーブデータのバックアップをどの走査で取るかを引数から決める。</summary>
    /// <remarks>
    /// 一括走査（<c>--batch</c>）でなければ取らない。一括走査では走査モードで決まる。
    /// new = 初回だけ取る
    /// rescan・reset-scans・reset-all = 毎回取る。既存の記録を置き換える走査なので毎回前後を比べる
    /// import-only = 走査しないので取らない
    /// </remarks>
    public static SaveDataBackupRunKind RunKindOf(ScanArgs a)
    {
        ArgumentNullException.ThrowIfNull(a);
        if (!a.Batch) return SaveDataBackupRunKind.Never;
        return a.Run switch
        {
            ScanRunMode.AddNew => SaveDataBackupRunKind.FirstOnly,
            ScanRunMode.Rescan or ScanRunMode.ResetScans or ScanRunMode.ResetAll => SaveDataBackupRunKind.Always,
            _ => SaveDataBackupRunKind.Never,
        };
    }

    /// <summary>この実行でバックアップを取るか、取らないならその理由を返す。</summary>
    /// <exception cref="InvalidOperationException"><see cref="ScanCommand.Resolve"/>を通していないので設定の値が入っていない。既定値で補うと、設定でオフにした利用者のバックアップも取ってしまう。</exception>
    public static SaveDataBackupDecision Decide(ScanArgs a)
    {
        ArgumentNullException.ThrowIfNull(a);
        var on = a.SaveDataBackup
                 ?? throw new InvalidOperationException(
                     "セーブデータのバックアップを取るかが決まっていません（ScanCommand.Resolve を通してください）。");
        // 初回かどうかは本体DBを開かないと分からないので、必要なときだけ呼ばれる関数で渡す
        return ScanSaveDataPolicy.Decide(on, RunKindOf(a), () => ScanSaveDataPolicy.IsFirstScan(a.Db));
    }

    /// <summary><c>--dry-run</c>に出す行。取るかどうかとその理由、取るなら本数と大きさの見積もりを書く。</summary>
    public static string PlanLine(ScanArgs a, Paths paths, Seams? seams = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var decision = Decide(a);
        if (decision != SaveDataBackupDecision.Take)
            return ScanProgressLines.SaveDataBackupPlanLine(decision, null);
        (int, int, long)? estimate = null;
        try
        {
            var plan = SaveDataBackup.Plan(paths.ReadGameDir(), seams?.VirtualStoreRoot);
            estimate = (CountOf(plan, SaveDataBackup.VirtualStoreSection), CountOf(plan, SaveDataBackup.GameDirSection),
                        plan.TotalBytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 見積もれなかったことを0本と書かず、見積もりのない行にする。取れるかどうかは実際に走査するときに分かる
        }
        return ScanProgressLines.SaveDataBackupPlanLine(decision, estimate);
    }

    private static int CountOf(SaveDataPlan plan, string section)
        => plan.Sources.Where(s => s.Section == section).Sum(s => s.Files.Count);

    /// <summary>バックアップを取れなかった理由。取れたときと、取るファイルが1つもなかったときはnull。</summary>
    private static string? CannotBackUp(SaveDataBackupResult r) => r.Outcome switch
    {
        SaveDataBackupOutcome.NotEnoughSpace
            => "空きが足りません（要" + BackupLayout.Size(r.NeededBytes) + " / 空き" + BackupLayout.Size(r.FreeBytes) + "）。",
        SaveDataBackupOutcome.FreeSpaceUnknown => "空きを読めませんでした。",
        _ => null,
    };

    private static string ReadWriteFailure(Exception ex)
        => "読み書きに失敗しました（" + ex.Message.ReplaceLineEndings(" ") + "）。";

    /// <summary>走査結果を消す走査モード（reset-scans / reset-all）で、消す前にバックアップを取れそうか調べる。</summary>
    /// <remarks>
    /// バックアップを取る<see cref="Around"/>は走査結果を消した後に動く。取れないのに走査結果だけが消えるのを防ぐため、取るファイルと空き容量を先に調べる。
    /// コピーの途中の読み書きの失敗は前もって分からない。そのときは走査結果を消した後に終了コード11で終わる。
    /// </remarks>
    /// <returns>続けてよければnull（バックアップを取らない実行も含む）。取れなければ理由を出して<see cref="ScanProgressLines.SaveDataBackupFailedExitCode"/>を返す。</returns>
    public static int? Preflight(TextWriter w, ScanArgs a, Paths paths, Seams? seams = null)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(paths);
        if (Decide(a) != SaveDataBackupDecision.Take) return null;
        string? why;
        try
        {
            var plan = SaveDataBackup.Plan(paths.ReadGameDir(), seams?.VirtualStoreRoot);
            why = SaveDataBackup.CheckSpace(plan, paths.SaveDataBackupRoot, seams?.FreeBytesOf).Stop is { } stop
                ? CannotBackUp(stop) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            why = ReadWriteFailure(ex);
        }
        if (why is null) return null;
        w.WriteLine(ScanProgressLines.SaveDataBackupFailedLine(why));
        return ScanProgressLines.SaveDataBackupFailedExitCode;
    }

    /// <summary>バックアップを取ってから<paramref name="body"/>を実行し、終わったら比べる。取らない実行なら<paramref name="body"/>だけを実行する。</summary>
    /// <param name="paths">ゲームのフォルダ（<see cref="Paths.ReadGameDir"/>）とバックアップの置き場所（<see cref="Paths.SaveDataBackupRoot"/>）に使う。</param>
    /// <param name="body">走査の本体。終了コードを返す。</param>
    /// <returns><paramref name="body"/>の終了コード。バックアップを取れなければ<paramref name="body"/>を実行せずに<see cref="ScanProgressLines.SaveDataBackupFailedExitCode"/>を返す。</returns>
    public static int Around(TextWriter w, ScanArgs a, Paths paths, Seams? seams, Func<int> body)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(body);
        if (Decide(a) != SaveDataBackupDecision.Take) return body();

        string? folder;
        try
        {
            var plan = SaveDataBackup.Plan(paths.ReadGameDir(), seams?.VirtualStoreRoot);
            var r = SaveDataBackup.Run(plan, paths.SaveDataBackupRoot, seams?.Now ?? DateTime.Now, seams?.FreeBytesOf);
            if (CannotBackUp(r) is { } why)
            {
                w.WriteLine(ScanProgressLines.SaveDataBackupFailedLine(why));
                return ScanProgressLines.SaveDataBackupFailedExitCode;
            }
            // 取るファイルが1つもなければバックアップを作らずFolderはnullになる。比べる相手がないので走査の後も比べない
            w.WriteLine(ScanProgressLines.SaveDataBackupLine(r.VirtualStoreFiles, r.GameDirFiles, r.Bytes, r.Folder));
            folder = r.Folder;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            w.WriteLine(ScanProgressLines.SaveDataBackupFailedLine(ReadWriteFailure(ex)));
            return ScanProgressLines.SaveDataBackupFailedExitCode;
        }

        try
        {
            return body();
        }
        finally
        {
            if (folder is not null) CompareAfter(w, folder);
        }
    }

    /// <summary>バックアップと今のセーブデータを比べて結果を出す。</summary>
    /// <remarks>例外を外へ出さない。finallyの中で呼ぶので、出すと走査の終了コードや走査で起きた例外が失われるため。</remarks>
    private static void CompareAfter(TextWriter w, string folder)
    {
        try
        {
            SaveDataCompareReport.Write(w, SaveDataBackup.Compare(folder, SaveDataCompareReport.IsScanTemp));
        }
        catch (Exception ex)
        {
            w.WriteLine("セーブデータの比較に失敗しました（走査の結果はそのまま残ります）: "
                        + ex.GetType().Name + ": " + ex.Message.ReplaceLineEndings(" "));
        }
    }
}
