using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>子プロセス（<c>TH09.Drive</c>）が日本語で出した行を画面の言語の文にする。</summary>
/// <remarks>
/// 日本語の画面には子が出した行と同じ文を出す。英語の画面には行から読み取った種類と数で作った英語の文を出す。
/// 読み取れない行（形が違う、途中で切れた）は英語の画面でも日本語のまま出す。
/// </remarks>
internal static class ChildLineText
{
    /// <summary>監視の状態を知らせる行（ゲームの検出と終了、記録の開始と終了、記録できない理由）。</summary>
    public static string Notice(string line) => L.Pick(ja: line, en: NoticeEnglish(line));

    private static string NoticeEnglish(string line)
    {
        if (!OperatingSystem.IsWindows() || !MonitorLines.TryParseNotice(line, out var notice)) return line;
        return notice.Kind switch
        {
            MonitorLines.NoticeKind.GameFound => L.T("th09.exeを検出しました（pid={0}）。", notice.Number),
            MonitorLines.NoticeKind.GameGone => L.T("th09.exeが終了しました。次の起動を待機します。"),
            MonitorLines.NoticeKind.SessionOpened => L.T("再生を検出しました: session={0}", notice.Number),
            MonitorLines.NoticeKind.SessionClosed => L.T("session={0} を閉じました", notice.Number),
            MonitorLines.NoticeKind.HookFailed => L.T("記録できません: tickフックを設定できません。詳細はログを確認してください。"),
            MonitorLines.NoticeKind.HookOtherBuild => L.T("記録できません: 花映塚に別のバージョンのDLLが読み込まれています。花映塚を終了して起動し直してください。"),
            MonitorLines.NoticeKind.HookAccessDenied => L.T("記録できません: 花映塚が管理者権限で起動しています。花映塚を通常の権限で起動し直してください。"),
            _ => line,
        };
    }

    /// <summary>一括登録で新しく登録した本数の行（<see cref="ScanProgressLines.ImportAdded"/>）。</summary>
    public static string ImportResult(string line) => L.Pick(ja: line, en: ImportResultEnglish(line));

    private static string ImportResultEnglish(string line)
        => OperatingSystem.IsWindows() && ScanProgressLines.TryParseImportAdded(line, out var count)
            ? L.T("新しく登録したリプレイ: {0}件", count)
            : line;

    /// <summary>走査の対象が0件だったときの内訳。日本語の文は<see cref="ScanProgressLines.ZeroTargetsLine"/>とそろえる。</summary>
    /// <remarks>外部ツールのリプレイを対象から外したときはその数を後ろに足す。</remarks>
    public static string ZeroTargets(ScanProgressLines.ZeroTargetCounts c)
        => L.T("対象0件の内訳（絞り込み後{0}件のうち）: 面数不足{1}件 / 対戦区分{2}件 / 実ファイルなし{3}件 / 対象フォルダ外{4}件 / "
               + "修復のコピーがある元のリプレイ{5}件 / 走査済み{6}件 / バージョンが最新{7}件 / 選定{8}件（その他{9}）",
               c.SqlRows, c.MinStages, c.MatchKind, c.NoFile, c.Dir, c.FixedOriginal, c.Done, c.Version,
               c.Selected, c.Residual)
           + (c.Higan > 0 || c.Thprac > 0 || c.Unrepaired > 0
               ? " / " + L.T("走査しない種類: HiganRTool{0}件・thprac{1}件・未修復のHiganRTool{2}件", c.Higan, c.Thprac, c.Unrepaired)
               : "");

    /// <summary>走査の予定の1行目。走査モードは同じウィンドウの設定の要約に出るので付けない。</summary>
    public static string PlanTarget(int count) => L.T("走査するリプレイ: {0}本", count);

    /// <summary>走査の予定の2行目。1時間未満なら分で出す。</summary>
    public static string PlanHours(double hours)
        => hours < 1
            ? L.T("所要時間の目安: 約{0}分", Math.Max(1, (int)Math.Ceiling(hours * 60 - 1e-6)))
            : L.T("所要時間の目安: 約{0}時間", hours.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>走査の予定の3行目。</summary>
    public static string PlanFiles(int copy, int inSlot) => L.T("ファイル操作: コピー{0}件 / 配置済み{1}件", copy, inSlot);
}
