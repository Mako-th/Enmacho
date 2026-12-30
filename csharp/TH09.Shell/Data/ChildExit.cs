using TH09.Launch;
using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>子プロセスの終わり方。ログの重さと文、画面に出す結果を決めるのに使う。</summary>
internal enum ChildExitKind
{
    /// <summary>終了コードが0か分からない。</summary>
    Normal,

    /// <summary>利用者かアプリが止めた。強制終了したときと、子が後始末をして自分で終わったときの両方。</summary>
    Stopped,

    /// <summary>走査は最後まで進み、失敗と中身が空のリプレイは0件だが、照合が一致しないリプレイがあった（終了コード2）。</summary>
    MismatchOnly,

    /// <summary>リプレイが未登録なので走査予定の確認が予定を出さずに終わった（終了コード1）。</summary>
    PlanNeedsRegistration,

    /// <summary>ほかの理由で終了コードが0以外になった。</summary>
    Failure,
}

internal static class ChildExit
{
    /// <summary>強制終了（<c>Process.Kill</c>）した子の終了コード。</summary>
    internal const int KilledCode = -1;

    /// <summary>照合が一致しないリプレイだけがあった走査の終了コード。<c>TH09.Drive/ScanBatch.cs</c>とそろえる。</summary>
    internal const int MismatchExitCode = 2;

    /// <summary>リプレイが未登録のときの走査予定の確認の終了コード。<c>TH09.Drive/ScanCommand.cs</c>の<c>CheckRegistered</c>とそろえる。</summary>
    internal const int PlanNeedsRegistrationExitCode = 1;

    /// <summary>リプレイが未登録のときに走査予定の確認が最後に出す行の先頭。<c>TH09.Drive/ScanCommand.cs</c>の<c>CheckRegistered</c>とそろえる。</summary>
    /// <remarks>行の残りは走査モードで変わるので先頭だけを比べる。</remarks>
    internal static readonly string[] PlanNeedsRegistrationHeads =
    [
        "本体DBがまだありません。開始するとDBを作成し、リプレイを登録",
        "リプレイがまだ登録されていません。開始すると登録",
    ];

    /// <summary>終わり方を分類する。</summary>
    /// <param name="intended">利用者かアプリが止めたか。</param>
    /// <param name="dryRun">走査予定の確認（<c>--dry-run</c>）で起動した子か。</param>
    /// <param name="lastLine">子が最後に出した空でない行。</param>
    /// <param name="batch">一括走査の結果の内訳。子が出さずに終わったら<c>null</c>。</param>
    public static ChildExitKind Classify(LaunchKind kind, int? code, bool intended, bool dryRun,
                                         string? lastLine, ScanProgressLines.BatchOutcome? batch)
    {
        // 子が自分で終わって終了コードが-1でないときもStoppedにする。終了コードはLogLineが文に入れる
        if (intended) return ChildExitKind.Stopped;
        if (code is null or 0) return ChildExitKind.Normal;
        if (IsMismatchOnly(kind, code, intended, dryRun, batch)) return ChildExitKind.MismatchOnly;
        if (kind == LaunchKind.Scan && dryRun && code == PlanNeedsRegistrationExitCode
            && IsPlanNeedsRegistrationLine(lastLine))
            return ChildExitKind.PlanNeedsRegistration;
        return ChildExitKind.Failure;
    }

    /// <summary>照合が一致しないリプレイがあっただけで、ほかに失敗のない走査か。</summary>
    /// <remarks>引数の誤りでも終了コードは2になるので内訳を読めていないとき（<paramref name="batch"/>が<c>null</c>）は<c>false</c>にする。</remarks>
    public static bool IsMismatchOnly(LaunchKind kind, int? code, bool intended, bool dryRun,
                                      ScanProgressLines.BatchOutcome? batch)
    {
        if (intended || dryRun || kind != LaunchKind.Scan || code != MismatchExitCode) return false;
        return batch is { Failed: 0, Empty: 0, Mismatch: > 0 };
    }

    private static bool IsPlanNeedsRegistrationLine(string? line)
    {
        if (line is null) return false;
        foreach (var head in PlanNeedsRegistrationHeads)
            if (line.StartsWith(head, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>終了コードの名前（日本語）。画面では訳してから使う。</summary>
    /// <remarks>走査の終了コード1は、記録できなかったリプレイがある場合とほかの失敗の両方に使われるので、内訳があればそれで分ける。</remarks>
    /// <param name="batch">一括走査の結果の内訳。子が出さずに終わったら<c>null</c>。</param>
    public static string CodeName(LaunchKind kind, int code, ScanProgressLines.BatchOutcome? batch = null)
        => code switch
        {
            0 => "正常終了",
            KilledCode => "強制終了",
            _ when kind == LaunchKind.Scan && batch is { } b && b.Failed + b.Empty > 0
                => "記録できなかったリプレイあり",
            1 => "処理の失敗",
            2 => "起動時の指定の誤り",
            ScanProgressLines.UnregisteredExitCode when kind == LaunchKind.Scan => "未登録のリプレイあり",
            ScanProgressLines.SaveDataBackupFailedExitCode when kind == LaunchKind.Scan
                => "セーブデータのバックアップ失敗",
            _ => "異常終了",
        };

    /// <summary>子が終わったときにログに書く行とその重さ。英語の画面でもログは日本語で書く。</summary>
    public static (LogLevel Level, string Message) LogLine(LaunchKind kind, string name, int? code,
                                                           ChildExitKind exitKind,
                                                           ScanProgressLines.BatchOutcome? batch)
    {
        var codeText = code?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "不明";
        return exitKind switch
        {
            // 強制終了の-1は異常終了に見えるので書かない。子が自分で終わったときの終了コードは書く
            ChildExitKind.Stopped => (LogLevel.Info, name + "は停止しました"
                + (code is null or KilledCode ? "" : "（終了コード" + codeText + "）")),
            // 内訳を読めたときだけこの分類になるのでbatchはnullにならない
            ChildExitKind.MismatchOnly => (LogLevel.Warning, name + "は終了しました（照合不一致"
                + batch?.Mismatch.ToString(System.Globalization.CultureInfo.InvariantCulture) + "本）"),
            ChildExitKind.PlanNeedsRegistration => (LogLevel.Info, name
                + "は終了しました（リプレイが未登録のため予定は出ません。終了コード" + codeText + "）"),
            ChildExitKind.Failure => (LogLevel.Error, name + "はエラーで終了しました（終了コード" + codeText
                + (code is int failed ? ": " + CodeName(kind, failed, batch) : "") + "）"),
            _ => (LogLevel.Info, name + (code is 0 ? "は正常に終了しました" : "は終了しました")
                + "（終了コード" + codeText + "）"),
        };
    }
}
