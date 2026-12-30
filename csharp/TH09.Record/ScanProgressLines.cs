using System.Globalization;
using System.Text.RegularExpressions;

namespace TH09.Record;

/// <summary>走査や一括登録の子プロセスが標準出力に出す行の組み立てと読み取り。</summary>
/// <remarks>
/// 子プロセス（<c>TH09.Drive</c>）が組み立てて出し、アプリ本体が読んで進み具合や結果を画面に出す。アプリ本体は<c>TH09.Drive</c>を参照しないので、両方が参照するこのプロジェクトに置く。
/// 読み取る関数（<c>TryParse…</c>）の戻り値は読めたかどうか。途中で切れた行や別の行は<c>false</c>になり、0件や進捗0とは区別できる。
/// 行の先頭に時刻が付いていても読める。<c>ReplaySlots.DefaultLog</c>を通して出す行（Layer 1の進み具合など）には時刻が付き、直接書く行（走査の見出しなど）には付かない。
/// </remarks>
public static class ScanProgressLines
{
    public const string ScanHeaderPrefix = "―― [";

    public const string ScanHeaderReplayMarker = "] replay_id=";

    /// <summary>一括走査でリプレイ1本ごとに出す見出しの行（<c>―― [何本目/全数] replay_id=番号  ファイル名  経過N分 ――</c>）。</summary>
    /// <param name="index">何本目か（1始まり）。</param>
    /// <param name="fileName">拡張子を含むファイル名。</param>
    /// <param name="elapsedMinutes">一括走査を始めてからの分数。</param>
    public static string ScanHeader(int index, int total, long replayId, string fileName,
                                    double elapsedMinutes)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        return ScanHeaderPrefix + Num(index) + "/" + Num(total) + ScanHeaderReplayMarker
             + Num(replayId) + "  " + fileName + "  経過" + ElapsedMinutesText(elapsedMinutes)
             + "分 ――";
    }

    public static bool TryParseScanHeader(string? line, out int index, out int total)
    {
        index = 0;
        total = 0;
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line);
        if (!text.StartsWith(ScanHeaderPrefix, StringComparison.Ordinal)) return false;
        var markerAt = text.IndexOf(ScanHeaderReplayMarker, ScanHeaderPrefix.Length,
                                    StringComparison.Ordinal);
        if (markerAt < 0) return false; // 途中で切れた行
        var body = text[ScanHeaderPrefix.Length..markerAt]; // "i/total"
        return TryParseFraction(body, out index, out total);
    }

    public const string Layer1ProgressInfix = "マッチ / ";

    /// <summary>Layer 1の作り直しの進み具合の行（<c>n/totalマッチ / N行 / N秒</c>）。</summary>
    /// <param name="n">作り直しを終えたマッチの数。</param>
    /// <param name="total">作り直すマッチの全数。</param>
    /// <param name="rows">ここまでに書いた行数の累計。</param>
    /// <param name="seconds">始めてからの秒数。</param>
    public static string Layer1Progress(int n, int total, int rows, double seconds) =>
        "  " + Num(n) + "/" + Num(total) + Layer1ProgressInfix + Num(rows) + "行 / "
        + SecondsText(seconds) + "秒";

    /// <remarks>終わりに出る「完了: Nマッチ / M行 / S秒」にも<see cref="Layer1ProgressInfix"/>が入っている。その前が<c>n/total</c>の形ではないので<c>false</c>になる。</remarks>
    public static bool TryParseLayer1Progress(string? line, out int n, out int total)
    {
        n = 0;
        total = 0;
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line);
        var infixAt = text.IndexOf(Layer1ProgressInfix, StringComparison.Ordinal);
        if (infixAt < 0) return false; // 途中で切れた行・別の行
        var head = text[..infixAt].TrimStart(' '); // 字下げを除いて"n/total"だけにする
        return TryParseFraction(head, out n, out total);
    }

    public const string ImportResultPrefix = "リプレイの一括登録: ";

    public const string ImportResultSuffix = "件を処理しました。";

    /// <summary>リプレイの一括登録の結果の行。</summary>
    /// <remarks>更新時刻だけが違うコピーは毎回読み直すので、新しいリプレイがなくても0件にならないことがある。画面には<see cref="ImportAdded"/>を出す。</remarks>
    /// <param name="count">読んで登録した本数。前回から変わっていないので飛ばした本は含まない。</param>
    public static string ImportResult(int count) => ImportResultPrefix + Num(count) + ImportResultSuffix;

    /// <summary>一括登録の件数を読む。登録するリプレイがなければ0件になるので0も受け付ける。</summary>
    public static bool TryParseImportResult(string? line, out int count)
    {
        count = 0;
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line);
        if (!text.StartsWith(ImportResultPrefix, StringComparison.Ordinal)) return false;
        if (!text.EndsWith(ImportResultSuffix, StringComparison.Ordinal)) return false;
        var body = text[ImportResultPrefix.Length..^ImportResultSuffix.Length];
        return int.TryParse(body, NumberStyles.None, CultureInfo.InvariantCulture, out count);
    }

    public const string ImportAddedPrefix = "新しく登録したリプレイ: ";

    public const string ImportAddedSuffix = "件";

    /// <summary>一括登録で新しく登録した本数の行。アプリ本体が画面に出す。0件でも出す。</summary>
    /// <param name="count">初めて見る中身のリプレイの本数。登録済みのリプレイを読み直した分は含まない。</param>
    public static string ImportAdded(int count) => ImportAddedPrefix + Num(count) + ImportAddedSuffix;

    /// <summary>新しく登録した本数を読む。</summary>
    public static bool TryParseImportAdded(string? line, out int count)
    {
        count = 0;
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line);
        if (!text.StartsWith(ImportAddedPrefix, StringComparison.Ordinal)) return false;
        if (!text.EndsWith(ImportAddedSuffix, StringComparison.Ordinal)) return false;
        var body = text[ImportAddedPrefix.Length..^ImportAddedSuffix.Length];
        return int.TryParse(body, NumberStyles.None, CultureInfo.InvariantCulture, out count);
    }

    public const string ImportProgressPrefix = "一括登録の進み: ";

    public const string ImportProgressSuffix = "本";

    /// <summary>一括登録の進み具合の行。子プロセスは間引いて出す。</summary>
    /// <remarks>ログの設定が「簡潔」のときはログファイルに残さない（<c>LogBrief</c>）。</remarks>
    /// <param name="index">何本目を調べているか（1始まり）。</param>
    /// <param name="total">調べるリプレイの全数。</param>
    public static string ImportProgress(int index, int total)
        => ImportProgressPrefix + Num(index) + "/" + Num(total) + ImportProgressSuffix;

    public static bool TryParseImportProgress(string? line, out int index, out int total)
    {
        index = 0;
        total = 0;
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line).TrimEnd();
        if (!text.StartsWith(ImportProgressPrefix, StringComparison.Ordinal)) return false;
        if (!text.EndsWith(ImportProgressSuffix, StringComparison.Ordinal)) return false;
        var body = text[ImportProgressPrefix.Length..^ImportProgressSuffix.Length];
        return TryParseFraction(body, out index, out total);
    }

    public const string ImportExcludedPrefix = "除外中のリプレイ（登録しません）: ";

    public const string ImportExcludedSuffix = "件をスキップしました。";

    /// <summary>一括登録で「登録しない」に指定されていたため飛ばした本数の行。</summary>
    /// <remarks>0件でも出す。行がないと、除外の判定が働いていないのか当てはまるリプレイがなかったのかを区別できないため。</remarks>
    public static string ImportExcluded(int count) =>
        ImportExcludedPrefix + Num(count) + ImportExcludedSuffix;

    public static bool TryParseImportExcluded(string? line, out int count)
    {
        count = 0;
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line);
        if (!text.StartsWith(ImportExcludedPrefix, StringComparison.Ordinal)) return false;
        if (!text.EndsWith(ImportExcludedSuffix, StringComparison.Ordinal)) return false;
        var body = text[ImportExcludedPrefix.Length..^ImportExcludedSuffix.Length];
        return int.TryParse(body, NumberStyles.None, CultureInfo.InvariantCulture, out count);
    }

    public const string SweptStalePathsPrefix = "移動したリプレイの片付け: ";

    public const string SweptStalePathsSuffix = "件を片付けました。";

    /// <summary>ファイルが移動してなくなった古い置き場所を片付けた件数の行。</summary>
    /// <param name="count"><c>replay_paths.is_current</c>を0に書き換えた行数。</param>
    public static string SweptStalePaths(int count) =>
        SweptStalePathsPrefix + Num(count) + SweptStalePathsSuffix;

    public const string ImportUnchangedPrefix = "変わっていないので飛ばしたリプレイ: ";

    public const string ImportUnchangedSuffix = "本。";

    /// <summary>前回の一括登録から変わっていないので読まずに飛ばした本数の行。0本なら出さない。</summary>
    public static string ImportUnchanged(int count) =>
        ImportUnchangedPrefix + Num(count) + ImportUnchangedSuffix;

    public const string UnregisteredPrefix = "未登録のリプレイが";

    public const string UnregisteredSuffix = "本あります。先にリプレイを登録してください。";

    /// <summary>未登録のリプレイがあるため走査を始めなかったときの終了コード。<c>--dry-run</c>でも同じ。</summary>
    /// <remarks>
    /// 走査のほかの終了コードと重ならない値にしてある。
    /// 0 = 成功
    /// 1 = 失敗か前提の不足
    /// 2 = 突合のずれだけがあったか引数の誤り
    /// 3 = Windows以外で実行した
    /// 11 = <see cref="SaveDataBackupFailedExitCode"/>
    /// </remarks>
    public const int UnregisteredExitCode = 10;

    /// <summary>未登録のリプレイがあるため走査を始めなかったことを知らせる行。</summary>
    /// <remarks>走査はリプレイを自動で登録しない。この行を出して<see cref="UnregisteredExitCode"/>で終わり、アプリ本体が一括登録を促す文を画面に出す。</remarks>
    public static string UnregisteredLine(int count) =>
        UnregisteredPrefix + Num(count) + UnregisteredSuffix;

    public static bool TryParseUnregistered(string? line, out int count)
    {
        count = 0;
        if (string.IsNullOrEmpty(line)) return false;
        var body = StripTimestamp(line).TrimEnd();
        if (!body.StartsWith(UnregisteredPrefix, StringComparison.Ordinal)) return false;
        body = body[UnregisteredPrefix.Length..];
        return TryCutInt(ref body, UnregisteredSuffix, out count) && body.Length == 0;
    }

    public const string ZeroTargetsPrefix = "対象0件の内訳";

    private const string ZeroSqlHead = "（絞り込み後";
    private const string ZeroSqlToMinStages = "件のうち）: 面数不足";
    private const string ZeroMinStagesToMatchKind = "件 / 対戦区分";
    private const string ZeroMatchKindToNoFile = "件 / 実ファイルなし";
    private const string ZeroNoFileToDir = "件 / 対象フォルダ外";
    private const string ZeroDirToFixed = "件 / 修復のコピーがある元のリプレイ";
    private const string ZeroFixedToDone = "件 / 走査済み";
    private const string ZeroDoneToVersion = "件 / バージョンが最新";
    private const string ZeroVersionToHigan = "件 / HiganRToolのリプレイ";
    private const string ZeroHiganToThprac = "件 / thpracのリプレイ";
    private const string ZeroThpracToUnrepaired = "件 / 未修復のHiganRToolのリプレイ";
    private const string ZeroVersionToSelected = "件 / 選定";
    private const string ZeroSelectedToResidual = "件（その他";
    private const string ZeroResidualSuffix = "）";

    /// <summary>走査の対象が0件だったときの内訳。1本のリプレイは最初に当てはまった理由にだけ数える。</summary>
    /// <param name="SqlRows">SQLで絞り込んだ後の本数。</param>
    /// <param name="MinStages">面の数が足りない本数。</param>
    /// <param name="MatchKind">対戦の区分が指定と違う本数。</param>
    /// <param name="NoFile">ファイルが実在しない本数。</param>
    /// <param name="Dir"><c>--dir</c>で指定したフォルダの外にある本数。</param>
    /// <param name="FixedOriginal">修復したコピーがある元のリプレイの本数。コピーの方を走査するので外す。</param>
    /// <param name="Done">走査済みの本数。</param>
    /// <param name="Version">指定したバージョン以上で走査済みの本数。</param>
    /// <param name="Selected">対象に選んだ本数。</param>
    /// <param name="Residual"><paramref name="SqlRows"/>からほかのすべての本数を引いた残り。数え漏れがなければ0。</param>
    /// <param name="Higan">HiganRToolのリプレイの本数。設定<c>scan_include_higan</c>がオフのとき外す。</param>
    /// <param name="Thprac">thpracのリプレイの本数。設定<c>scan_include_thprac</c>がオフのとき外す。</param>
    /// <param name="Unrepaired">HiganRTool v1.0.0以前で保存した未修復のリプレイの本数。設定<c>scan_skip_unrepaired_higan</c>がオンのとき外す。</param>
    public readonly record struct ZeroTargetCounts(int SqlRows, int MinStages, int MatchKind, int NoFile,
                                                   int Dir, int FixedOriginal, int Done, int Version,
                                                   int Selected, int Residual, int Higan = 0, int Thprac = 0,
                                                   int Unrepaired = 0);

    /// <summary>走査の対象が0件だったときにどの理由で何本外れたかを知らせる行。</summary>
    /// <remarks>HiganRTool・thprac・未修復の3つは1本以上のときだけ行に入れる。</remarks>
    public static string ZeroTargetsLine(ZeroTargetCounts c) =>
        ZeroTargetsPrefix + ZeroSqlHead + Num(c.SqlRows) + ZeroSqlToMinStages + Num(c.MinStages)
        + ZeroMinStagesToMatchKind + Num(c.MatchKind) + ZeroMatchKindToNoFile + Num(c.NoFile)
        + ZeroNoFileToDir + Num(c.Dir) + ZeroDirToFixed + Num(c.FixedOriginal)
        + ZeroFixedToDone + Num(c.Done) + ZeroDoneToVersion + Num(c.Version)
        + (c.Higan > 0 ? ZeroVersionToHigan + Num(c.Higan) : "")
        + (c.Thprac > 0 ? ZeroHiganToThprac + Num(c.Thprac) : "")
        + (c.Unrepaired > 0 ? ZeroThpracToUnrepaired + Num(c.Unrepaired) : "")
        + ZeroVersionToSelected + Num(c.Selected) + ZeroSelectedToResidual + Num(c.Residual)
        + ZeroResidualSuffix;

    public static bool TryParseZeroTargets(string? line, out ZeroTargetCounts counts)
    {
        counts = default;
        if (string.IsNullOrEmpty(line)) return false;
        var body = StripTimestamp(line).TrimEnd();
        var head = ZeroTargetsPrefix + ZeroSqlHead;
        if (!body.StartsWith(head, StringComparison.Ordinal)) return false;
        body = body[head.Length..];
        if (!TryCutInt(ref body, ZeroSqlToMinStages, out var sql)) return false;
        if (!TryCutInt(ref body, ZeroMinStagesToMatchKind, out var minStages)) return false;
        if (!TryCutInt(ref body, ZeroMatchKindToNoFile, out var matchKind)) return false;
        if (!TryCutInt(ref body, ZeroNoFileToDir, out var noFile)) return false;
        if (!TryCutInt(ref body, ZeroDirToFixed, out var dir)) return false;
        if (!TryCutInt(ref body, ZeroFixedToDone, out var fixedOriginal)) return false;
        if (!TryCutInt(ref body, ZeroDoneToVersion, out var done)) return false;
        // 次の3つは1本以上のときだけ行に入っている。なければ0本
        int higan = 0, thprac = 0, unrepaired = 0;
        if (!TryCutIntFirst(ref body, [ZeroVersionToHigan, ZeroHiganToThprac, ZeroThpracToUnrepaired, ZeroVersionToSelected],
                            out var version, out var sep))
            return false;
        if (sep == ZeroVersionToHigan
            && !TryCutIntFirst(ref body, [ZeroHiganToThprac, ZeroThpracToUnrepaired, ZeroVersionToSelected], out higan, out sep))
            return false;
        if (sep == ZeroHiganToThprac
            && !TryCutIntFirst(ref body, [ZeroThpracToUnrepaired, ZeroVersionToSelected], out thprac, out sep))
            return false;
        if (sep == ZeroThpracToUnrepaired && !TryCutInt(ref body, ZeroVersionToSelected, out unrepaired))
            return false;
        if (!TryCutInt(ref body, ZeroSelectedToResidual, out var selected)) return false;
        if (!body.EndsWith(ZeroResidualSuffix, StringComparison.Ordinal)) return false;
        // 残りは数え方に誤りがあると負になりうるので符号を許す
        if (!int.TryParse(body[..^ZeroResidualSuffix.Length], NumberStyles.AllowLeadingSign,
                          CultureInfo.InvariantCulture, out var residual))
            return false;
        counts = new ZeroTargetCounts(sql, minStages, matchKind, noFile, dir, fixedOriginal, done,
                                      version, selected, residual, higan, thprac, unrepaired);
        return true;
    }

    /// <summary>進み具合の行がどの段階のものか。</summary>
    public enum Phase
    {
        /// <summary>リプレイを1本ずつ走査している（<see cref="ScanHeader"/>）。</summary>
        Scanning,

        /// <summary>走査が終わり<c>round_metrics</c>を作り直している（<see cref="Layer1Progress"/>）。</summary>
        RebuildingLayer1,

        /// <summary>既存のリプレイを登録している（<see cref="ImportProgress"/>）。一括登録のほか、登録からやり直す走査でも出る。</summary>
        Importing,
    }

    /// <summary>進み具合の行から読んだ値。</summary>
    public readonly record struct Mark(Phase Phase, int Current, int Total);

    /// <summary>進み具合の行なら段階と何件目かを返す。ほかの行なら<c>null</c>。</summary>
    public static Mark? TryParse(string? line)
    {
        if (TryParseScanHeader(line, out var index, out var scanTotal))
            return new Mark(Phase.Scanning, index, scanTotal);
        if (TryParseLayer1Progress(line, out var n, out var layerTotal))
            return new Mark(Phase.RebuildingLayer1, n, layerTotal);
        if (TryParseImportProgress(line, out var done, out var importTotal))
            return new Mark(Phase.Importing, done, importTotal);
        return null;
    }

    /// <summary>走査の予定（<c>--dry-run</c>）の要約。</summary>
    /// <param name="TargetCount">走査する本数。</param>
    /// <param name="DoneNote">「対象N件（…）」の括弧に入る走査モードの説明。</param>
    /// <param name="Hours">所要時間の見積もり（時間）。</param>
    /// <param name="CopyCount">スロットへコピーする本数。</param>
    /// <param name="InSlotCount">既にスロットにあり、コピーせずに使う本数。</param>
    public readonly record struct ScanPlanSummary(int TargetCount, string DoneNote, double Hours,
                                                   int CopyCount, int InSlotCount);

    public const string ScanPlanPrefix = "走査予定: 対象";
    private const string ScanPlanCountToDone = "件（";
    private const string ScanPlanDoneToHours = "） ／ 所要見積";
    private const string ScanPlanHoursToCopy = "時間 ／ ファイル操作: コピー";
    private const string ScanPlanCopyToInSlot = "件 / 在中";
    private const string ScanPlanInSlotSuffix = "件";

    /// <summary>走査の予定の要約の行。アプリ本体が読めるように<c>--dry-run</c>の一覧の後に1行で出す。</summary>
    public static string ScanPlanLine(int targetCount, string doneNote, double hours,
                                      int copyCount, int inSlotCount)
        => ScanPlanPrefix + Num(targetCount) + ScanPlanCountToDone + doneNote
         + ScanPlanDoneToHours + hours.ToString("0.0#", CultureInfo.InvariantCulture)
         + ScanPlanHoursToCopy + Num(copyCount) + ScanPlanCopyToInSlot + Num(inSlotCount)
         + ScanPlanInSlotSuffix;

    public static bool TryParseScanPlan(string? line, out ScanPlanSummary summary)
    {
        summary = default;
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line);
        if (!text.StartsWith(ScanPlanPrefix, StringComparison.Ordinal)) return false;
        var body = text[ScanPlanPrefix.Length..];
        if (!TryCutInt(ref body, ScanPlanCountToDone, out var targetCount)) return false;
        var doneAt = body.IndexOf(ScanPlanDoneToHours, StringComparison.Ordinal);
        if (doneAt < 0) return false;
        var doneNote = body[..doneAt];
        body = body[(doneAt + ScanPlanDoneToHours.Length)..];
        var hoursAt = body.IndexOf(ScanPlanHoursToCopy, StringComparison.Ordinal);
        if (hoursAt < 0) return false;
        if (!double.TryParse(body[..hoursAt], NumberStyles.Float, CultureInfo.InvariantCulture,
                             out var hours))
            return false;
        body = body[(hoursAt + ScanPlanHoursToCopy.Length)..];
        if (!TryCutInt(ref body, ScanPlanCopyToInSlot, out var copyCount)) return false;
        if (!body.EndsWith(ScanPlanInSlotSuffix, StringComparison.Ordinal)) return false;
        if (!int.TryParse(body[..^ScanPlanInSlotSuffix.Length], NumberStyles.None,
                          CultureInfo.InvariantCulture, out var inSlotCount))
            return false;
        summary = new ScanPlanSummary(targetCount, doneNote, hours, copyCount, inSlotCount);
        return true;
    }

    /// <summary>一括走査の結果の内訳。</summary>
    /// <param name="Ok">走査でき、突合も通った本数。</param>
    /// <param name="Mismatch">走査できたが突合が通らなかった本数。</param>
    /// <param name="Failed">走査に失敗した本数。</param>
    /// <param name="Empty"><c>captured</c>で終わったのに記録の中身がなかった本数。</param>
    /// <param name="Skipped">途中で止まったため走査しなかった本数。</param>
    /// <param name="Total">対象の全数。</param>
    public readonly record struct BatchOutcome(int Ok, int Mismatch, int Failed, int Empty,
                                               int Skipped, int Total);

    public const string BatchOutcomePrefix = "バッチ終了: ok ";
    private const string BatchOkToMismatch = " / mismatch ";
    private const string BatchMismatchToFailed = " / failed ";
    private const string BatchFailedToEmpty = " / 中身が空";
    private const string BatchEmptyToSkipped = " / 未処理";
    private const string BatchSkippedToTotal = "（全";
    private const string BatchTotalSuffix = "件）";

    /// <summary>一括走査の終わりに出す内訳の行。</summary>
    public static string BatchOutcomeLine(int ok, int mismatch, int failed, int empty, int skipped,
                                          int total)
        => BatchOutcomePrefix + Num(ok) + BatchOkToMismatch + Num(mismatch) + BatchMismatchToFailed
         + Num(failed) + BatchFailedToEmpty + Num(empty) + BatchEmptyToSkipped + Num(skipped)
         + BatchSkippedToTotal + Num(total) + BatchTotalSuffix;

    public static bool TryParseBatchOutcome(string? line, out BatchOutcome outcome)
    {
        outcome = default;
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line);
        if (!text.StartsWith(BatchOutcomePrefix, StringComparison.Ordinal)) return false;
        var body = text[BatchOutcomePrefix.Length..];
        if (!TryCutInt(ref body, BatchOkToMismatch, out var ok)) return false;
        if (!TryCutInt(ref body, BatchMismatchToFailed, out var mismatch)) return false;
        if (!TryCutInt(ref body, BatchFailedToEmpty, out var failed)) return false;
        if (!TryCutInt(ref body, BatchEmptyToSkipped, out var empty)) return false;
        if (!TryCutInt(ref body, BatchSkippedToTotal, out var skipped)) return false;
        if (!body.EndsWith(BatchTotalSuffix, StringComparison.Ordinal)) return false;
        if (!int.TryParse(body[..^BatchTotalSuffix.Length], NumberStyles.None,
                          CultureInfo.InvariantCulture, out var total))
            return false;
        outcome = new BatchOutcome(ok, mismatch, failed, empty, skipped, total);
        return true;
    }

    public const string BatchTookPrefix = "所要時間";

    public const string BatchTookSuffix = "分";

    /// <summary>一括走査にかかった時間の行。内訳の行の次に出る。</summary>
    public static string BatchTookLine(double minutes)
        => BatchTookPrefix + minutes.ToString("F1", CultureInfo.InvariantCulture) + BatchTookSuffix;

    public static bool TryParseBatchTook(string? line, out double minutes)
    {
        minutes = 0;
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line).TrimEnd();
        if (!text.StartsWith(BatchTookPrefix, StringComparison.Ordinal)) return false;
        if (!text.EndsWith(BatchTookSuffix, StringComparison.Ordinal)) return false;
        var body = text[BatchTookPrefix.Length..^BatchTookSuffix.Length];
        return double.TryParse(body, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out minutes);
    }

    public const string BatchHitWindowsLostPrefix = "被弾窓が欠けたリプレイ: ";

    public const string BatchHitWindowsLostSuffix = "本（PCの処理が間に合わず、被弾窓の一部を記録できませんでした）";

    /// <summary>被弾窓の一部を記録できなかったリプレイの本数の行。1本以上あるときだけ所要時間の行の次に出る。</summary>
    public static string BatchHitWindowsLostLine(int count)
        => BatchHitWindowsLostPrefix + count.ToString(CultureInfo.InvariantCulture) + BatchHitWindowsLostSuffix;

    public static bool TryParseBatchHitWindowsLost(string? line, out int count)
    {
        count = 0;
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line).TrimEnd();
        if (!text.StartsWith(BatchHitWindowsLostPrefix, StringComparison.Ordinal)) return false;
        if (!text.EndsWith(BatchHitWindowsLostSuffix, StringComparison.Ordinal)) return false;
        var body = text[BatchHitWindowsLostPrefix.Length..^BatchHitWindowsLostSuffix.Length];
        return int.TryParse(body, NumberStyles.None, CultureInfo.InvariantCulture, out count);
    }

    /// <summary>バックアップを置く空きが足りないが、旧バックアップを先に消せば足りるときの内容。</summary>
    /// <param name="Need">必要な大きさ。単位の付いた表示用の文字列（<c>ScanBackup.Size</c>）。</param>
    /// <param name="Free">空きの大きさ。形は<paramref name="Need"/>と同じ。</param>
    /// <param name="OldCount">先に消す旧バックアップと未完成のバックアップの件数。</param>
    /// <param name="OldSize">先に消すバックアップの合計の大きさ。形は<paramref name="Need"/>と同じ。</param>
    public readonly record struct BackupDropFirstOffer(string Need, string Free, int OldCount,
                                                       string OldSize);

    public const string BackupDropFirstOfferPrefix = "バックアップ空き不足: 要";
    private const string BackupDropFirstNeedToFree = " / 空き";
    private const string BackupDropFirstFreeToCount = " / 旧バックアップ";
    private const string BackupDropFirstCountToSize = "件";
    private const string BackupDropFirstSuffix = " ／ 先に消せば入ります";

    /// <summary>旧バックアップを先に消せば空きが足りることを知らせる行。空き不足のエラーの前に出す。</summary>
    /// <remarks>アプリ本体はこの行を読むと先に消してよいかを利用者に聞く。大きさを文字列で渡すのは、アプリ本体から<c>TH09.Drive</c>の<c>Size</c>を呼べないため。</remarks>
    public static string BackupDropFirstOfferLine(string need, string free, int oldCount,
                                                  string oldSize)
    {
        ArgumentException.ThrowIfNullOrEmpty(need);
        ArgumentException.ThrowIfNullOrEmpty(free);
        ArgumentException.ThrowIfNullOrEmpty(oldSize);
        return BackupDropFirstOfferPrefix + need + BackupDropFirstNeedToFree + free
             + BackupDropFirstFreeToCount + Num(oldCount) + BackupDropFirstCountToSize + oldSize
             + BackupDropFirstSuffix;
    }

    /// <remarks>空の項目がある行は読めなかったことにする。大きさが空のまま利用者に見せないため。</remarks>
    public static bool TryParseBackupDropFirstOffer(string? line, out BackupDropFirstOffer offer)
    {
        offer = default;
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line);
        if (!text.StartsWith(BackupDropFirstOfferPrefix, StringComparison.Ordinal)) return false;
        if (!text.EndsWith(BackupDropFirstSuffix, StringComparison.Ordinal)) return false;
        var body = text[BackupDropFirstOfferPrefix.Length..^BackupDropFirstSuffix.Length];
        var freeAt = body.IndexOf(BackupDropFirstNeedToFree, StringComparison.Ordinal);
        if (freeAt <= 0) return false;
        var need = body[..freeAt];
        body = body[(freeAt + BackupDropFirstNeedToFree.Length)..];
        var countAt = body.IndexOf(BackupDropFirstFreeToCount, StringComparison.Ordinal);
        if (countAt <= 0) return false;
        var free = body[..countAt];
        body = body[(countAt + BackupDropFirstFreeToCount.Length)..];
        if (!TryCutInt(ref body, BackupDropFirstCountToSize, out var count)) return false;
        if (body.Length == 0) return false;
        offer = new BackupDropFirstOffer(need, free, count, body);
        return true;
    }

    public const string SaveDataBackupPrefix = "セーブデータのバックアップ: VirtualStore ";
    private const string SaveDataBackupVsToGame = "本 / ゲームのフォルダ ";
    private const string SaveDataBackupGameToTotal = "本 / 合計 ";
    private const string SaveDataBackupFilesToBytes = "本 ";
    private const string SaveDataBackupBytesToPath = "バイト → ";

    /// <summary>バックアップするファイルがなくフォルダを作らなかったときに、パスの位置に書く文字列。</summary>
    public const string SaveDataBackupNoPath = "（作成なし）";

    /// <summary>セーブデータのバックアップの結果。</summary>
    /// <param name="Files"><paramref name="VirtualStoreFiles"/>と<paramref name="GameDirFiles"/>の合計。行を読むときに合計が合うかも検証する。</param>
    /// <param name="Folder">作ったフォルダ。作らなかったら<c>null</c>。</param>
    public readonly record struct SaveDataBackupSummary(int VirtualStoreFiles, int GameDirFiles, int Files,
                                                        long Bytes, string? Folder);

    /// <summary>ゲームのセーブデータのバックアップの結果の行。走査の前に取るLayer 0のバックアップとは別のもの。</summary>
    /// <remarks>パスにはどんな文字が入っているか分からないので行の最後に置く。</remarks>
    /// <param name="folder">作ったフォルダ。作らなかったら<c>null</c>。</param>
    public static string SaveDataBackupLine(int virtualStoreFiles, int gameDirFiles, long bytes, string? folder)
        => SaveDataBackupPrefix + Num(virtualStoreFiles) + SaveDataBackupVsToGame + Num(gameDirFiles)
         + SaveDataBackupGameToTotal + Num((long)virtualStoreFiles + gameDirFiles) + SaveDataBackupFilesToBytes
         + Num(bytes) + SaveDataBackupBytesToPath + (folder ?? SaveDataBackupNoPath);

    public static bool TryParseSaveDataBackup(string? line, out SaveDataBackupSummary summary)
    {
        summary = default;
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line);
        if (!text.StartsWith(SaveDataBackupPrefix, StringComparison.Ordinal)) return false;
        var body = text[SaveDataBackupPrefix.Length..];
        if (!TryCutInt(ref body, SaveDataBackupVsToGame, out var vs)) return false;
        if (!TryCutInt(ref body, SaveDataBackupGameToTotal, out var gd)) return false;
        if (!TryCutInt(ref body, SaveDataBackupFilesToBytes, out var total)) return false;
        if (total != vs + gd) return false;
        var at = body.IndexOf(SaveDataBackupBytesToPath, StringComparison.Ordinal);
        if (at < 0) return false;
        if (!long.TryParse(body[..at], NumberStyles.None, CultureInfo.InvariantCulture, out var bytes)) return false;
        var folder = body[(at + SaveDataBackupBytesToPath.Length)..];
        if (folder.Length == 0) return false;
        summary = new SaveDataBackupSummary(vs, gd, total, bytes, folder == SaveDataBackupNoPath ? null : folder);
        return true;
    }

    public const string SaveDataCompareLinePrefix = "セーブデータの比較: 変更 ";
    private const string SaveDataCompareChangedToAdded = "本 / 追加 ";
    private const string SaveDataCompareAddedToRemoved = "本 / 削除 ";
    private const string SaveDataCompareRemovedToChecked = "本（照合 ";
    private const string SaveDataCompareCheckedToLeftover = "本、うち走査の残骸 ";
    private const string SaveDataCompareSuffix = "本）";

    /// <summary>セーブデータをバックアップと比べた結果。</summary>
    /// <param name="Checked">バックアップに入っていたファイルの本数。</param>
    /// <param name="ScanLeftovers"><paramref name="Added"/>のうち、走査の一時ファイルが消されずに残っていた本数。</param>
    public readonly record struct SaveDataCompareSummary(int Changed, int Added, int Removed, int Checked,
                                                         int ScanLeftovers)
    {
        public bool Unchanged => Changed == 0 && Added == 0 && Removed == 0;
    }

    /// <summary>セーブデータをバックアップと比べた結果の行。</summary>
    public static string SaveDataCompareLine(int changed, int added, int removed, int checkedCount, int scanLeftovers)
        => SaveDataCompareLinePrefix + Num(changed) + SaveDataCompareChangedToAdded + Num(added)
         + SaveDataCompareAddedToRemoved + Num(removed) + SaveDataCompareRemovedToChecked + Num(checkedCount)
         + SaveDataCompareCheckedToLeftover + Num(scanLeftovers) + SaveDataCompareSuffix;

    public static bool TryParseSaveDataCompare(string? line, out SaveDataCompareSummary summary)
    {
        summary = default;
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line);
        if (!text.StartsWith(SaveDataCompareLinePrefix, StringComparison.Ordinal)) return false;
        var body = text[SaveDataCompareLinePrefix.Length..];
        if (!TryCutInt(ref body, SaveDataCompareChangedToAdded, out var changed)) return false;
        if (!TryCutInt(ref body, SaveDataCompareAddedToRemoved, out var added)) return false;
        if (!TryCutInt(ref body, SaveDataCompareRemovedToChecked, out var removed)) return false;
        if (!TryCutInt(ref body, SaveDataCompareCheckedToLeftover, out var checkedCount)) return false;
        if (!body.EndsWith(SaveDataCompareSuffix, StringComparison.Ordinal)) return false;
        if (!int.TryParse(body[..^SaveDataCompareSuffix.Length], NumberStyles.None, CultureInfo.InvariantCulture,
                          out var leftovers))
            return false;
        // 走査の残骸の本数は追加の本数に含まれる。残骸の方が多ければ行が壊れている
        if (leftovers > added) return false;
        summary = new SaveDataCompareSummary(changed, added, removed, checkedCount, leftovers);
        return true;
    }

    /// <summary>走査の前にセーブデータのバックアップを取れず、走査を始めなかったときの終了コード。</summary>
    /// <remarks>ほかの終了コードは<see cref="UnregisteredExitCode"/>を参照。<c>--dry-run</c>はバックアップを取らないのでこの値では終わらない。</remarks>
    public const int SaveDataBackupFailedExitCode = 11;

    public const string SaveDataBackupFailedPrefix = "セーブデータのバックアップを取れませんでした: ";

    public const string SaveDataBackupFailedSuffix = " 設定でオフにすると取らずに走査できます。";

    /// <summary>セーブデータのバックアップを取れなかったため走査を始めないことを知らせる行。</summary>
    public static string SaveDataBackupFailedLine(string reason)
    {
        ArgumentException.ThrowIfNullOrEmpty(reason);
        return SaveDataBackupFailedPrefix + reason + SaveDataBackupFailedSuffix;
    }

    public static bool TryParseSaveDataBackupFailed(string? line, out string reason)
    {
        reason = "";
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line).TrimEnd();
        if (!text.StartsWith(SaveDataBackupFailedPrefix, StringComparison.Ordinal)) return false;
        if (!text.EndsWith(SaveDataBackupFailedSuffix, StringComparison.Ordinal)) return false;
        var middle = text[SaveDataBackupFailedPrefix.Length..^SaveDataBackupFailedSuffix.Length];
        if (middle.Length == 0) return false;
        reason = middle;
        return true;
    }

    public const string SaveDataBackupPlanPrefix = "セーブデータのバックアップ予定: ";
    private const string SaveDataBackupPlanTake = "取る（VirtualStore ";
    private const string SaveDataBackupPlanBytesEnd = "バイト）";
    private const string SaveDataBackupPlanUnestimated = "取る（見積りを読めませんでした）";
    private const string SaveDataBackupPlanSettingOff = "取らない（設定でオフ）";
    private const string SaveDataBackupPlanNotFirst = "取らない（初回ではない）";
    private const string SaveDataBackupPlanModeNever = "取らない（この走り方では取りません）";

    /// <summary>セーブデータのバックアップの予定。</summary>
    /// <param name="Estimated">本数と大きさの見積もりがあるかどうか。なければ本数と大きさは0になる。取らない予定では常に<c>false</c>。</param>
    public readonly record struct SaveDataBackupPlanSummary(SaveDataBackupDecision Decision, bool Estimated,
                                                            int VirtualStoreFiles, int GameDirFiles, long Bytes);

    /// <summary>走査の予定（<c>--dry-run</c>）でセーブデータのバックアップを取るかを知らせる行。</summary>
    /// <param name="estimate">取るときの見積もり。コピー元を調べられなかったら<c>null</c>。取らない予定では使わない。</param>
    public static string SaveDataBackupPlanLine(SaveDataBackupDecision decision,
                                                (int VirtualStoreFiles, int GameDirFiles, long Bytes)? estimate)
    {
        var body = decision switch
        {
            SaveDataBackupDecision.Take when estimate is { } e
                => SaveDataBackupPlanTake + Num(e.VirtualStoreFiles) + SaveDataBackupVsToGame + Num(e.GameDirFiles)
                 + SaveDataBackupGameToTotal + Num((long)e.VirtualStoreFiles + e.GameDirFiles)
                 + SaveDataBackupFilesToBytes + Num(e.Bytes) + SaveDataBackupPlanBytesEnd,
            SaveDataBackupDecision.Take => SaveDataBackupPlanUnestimated,
            SaveDataBackupDecision.SettingOff => SaveDataBackupPlanSettingOff,
            SaveDataBackupDecision.NotFirstScan => SaveDataBackupPlanNotFirst,
            SaveDataBackupDecision.ModeNever => SaveDataBackupPlanModeNever,
            _ => throw new ArgumentOutOfRangeException(nameof(decision), decision, "知らない判定です"),
        };
        return SaveDataBackupPlanPrefix + body;
    }

    public static bool TryParseSaveDataBackupPlan(string? line, out SaveDataBackupPlanSummary summary)
    {
        summary = default;
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line).TrimEnd();
        if (!text.StartsWith(SaveDataBackupPlanPrefix, StringComparison.Ordinal)) return false;
        var body = text[SaveDataBackupPlanPrefix.Length..];
        switch (body)
        {
            case SaveDataBackupPlanUnestimated:
                summary = new SaveDataBackupPlanSummary(SaveDataBackupDecision.Take, false, 0, 0, 0);
                return true;
            case SaveDataBackupPlanSettingOff:
                summary = new SaveDataBackupPlanSummary(SaveDataBackupDecision.SettingOff, false, 0, 0, 0);
                return true;
            case SaveDataBackupPlanNotFirst:
                summary = new SaveDataBackupPlanSummary(SaveDataBackupDecision.NotFirstScan, false, 0, 0, 0);
                return true;
            case SaveDataBackupPlanModeNever:
                summary = new SaveDataBackupPlanSummary(SaveDataBackupDecision.ModeNever, false, 0, 0, 0);
                return true;
        }
        if (!body.StartsWith(SaveDataBackupPlanTake, StringComparison.Ordinal)) return false;
        body = body[SaveDataBackupPlanTake.Length..];
        if (!TryCutInt(ref body, SaveDataBackupVsToGame, out var vs)) return false;
        if (!TryCutInt(ref body, SaveDataBackupGameToTotal, out var gd)) return false;
        if (!TryCutInt(ref body, SaveDataBackupFilesToBytes, out var total)) return false;
        if (total != vs + gd) return false;
        if (!body.EndsWith(SaveDataBackupPlanBytesEnd, StringComparison.Ordinal)) return false;
        if (!long.TryParse(body[..^SaveDataBackupPlanBytesEnd.Length], NumberStyles.None, CultureInfo.InvariantCulture,
                           out var bytes))
            return false;
        summary = new SaveDataBackupPlanSummary(SaveDataBackupDecision.Take, true, vs, gd, bytes);
        return true;
    }

    /// <summary>「警告:」で始めるのは、ログの設定が「簡潔」でもログファイルに残すため。</summary>
    public const string NotReflectedPrefix = "警告: 走査の結果を反映できませんでした: ";
    private const string NotReflectedFiles = " ／ 新しいファイル: ";
    private const string NotReflectedFileSeparator = " | ";
    private const string NotReflectedRemoved = " ／ 記録が0本のため、作りかけのファイルは消しました";

    // 反映しなかった理由の文の先頭。Layer0Swapがこの文で理由を書き、アプリ本体がSwapFailureKindに戻す
    public const string SwapNotFinishedPrefix = "走査が最後まで完了しませんでした";

    public const string SwapNoRecordsPrefix = "新しいLayer 0に記録が1本も入っていません";
    public const string SwapHeldPrefix = "まだ開かれているので動かせません: ";
    public const string SwapMidwayPrefix = "入れ替えの途中で失敗しました: ";
    public const string SwapUnrestoredPrefix = "入れ替えの途中で失敗し、元に戻せませんでした: ";
    public const string SwapPendingPrefix = "前回の入れ替えの片付けが終わっていません: ";

    /// <summary>走査の結果を反映しなかった理由の種類。</summary>
    public enum SwapFailureKind
    {
        /// <summary>決まった文のどれでもない。元の文は<see cref="SwapFailure.Detail"/>に入る。</summary>
        Unknown,
        NotFinished,
        NoRecords,
        Held,
        Midway,
        Unrestored,
        Pending,
    }

    /// <summary>走査の結果を反映できなかったことを知らせる行から読んだ値。</summary>
    /// <param name="Detail">理由の文から種類を表す先頭を除いた残り（開かれていたファイルのパスやエラーの文）。</param>
    /// <param name="Files">消さずに残してある新しいファイル。</param>
    /// <param name="Removed">記録が0本だったので新しいファイルを消したか。</param>
    public sealed record SwapFailure(SwapFailureKind Kind, string Detail, IReadOnlyList<string> Files, bool Removed);

    /// <summary>走査の結果を反映できず、Layer 0を入れ替えなかったことを知らせる行。</summary>
    public static string NotReflectedLine(string reason, IReadOnlyList<string> files, bool removed)
    {
        ArgumentException.ThrowIfNullOrEmpty(reason);
        ArgumentNullException.ThrowIfNull(files);
        // エラーの文に改行が入っていると1行に収まらず、読み取れなくなる
        var oneLine = reason.ReplaceLineEndings(" ");
        return NotReflectedPrefix + oneLine
             + (removed ? NotReflectedRemoved
                : files.Count > 0 ? NotReflectedFiles + string.Join(NotReflectedFileSeparator, files)
                : "");
    }

    public static bool TryParseNotReflected(string? line, out SwapFailure? failure)
    {
        failure = null;
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line).TrimEnd();
        if (!text.StartsWith(NotReflectedPrefix, StringComparison.Ordinal)) return false;
        var body = text[NotReflectedPrefix.Length..];
        var removed = body.EndsWith(NotReflectedRemoved, StringComparison.Ordinal);
        IReadOnlyList<string> files = [];
        if (removed)
        {
            body = body[..^NotReflectedRemoved.Length];
        }
        else if (body.LastIndexOf(NotReflectedFiles, StringComparison.Ordinal) is var at && at >= 0)
        {
            files = body[(at + NotReflectedFiles.Length)..].Split(NotReflectedFileSeparator);
            body = body[..at];
        }
        if (body.Length == 0) return false;

        var kind = SwapFailureKind.Unknown;
        var detail = body;
        foreach (var (prefix, candidate) in new[]
        {
            (SwapNotFinishedPrefix, SwapFailureKind.NotFinished),
            (SwapNoRecordsPrefix, SwapFailureKind.NoRecords),
            (SwapHeldPrefix, SwapFailureKind.Held),
            (SwapMidwayPrefix, SwapFailureKind.Midway),
            (SwapUnrestoredPrefix, SwapFailureKind.Unrestored),
            (SwapPendingPrefix, SwapFailureKind.Pending),
        })
        {
            if (!body.StartsWith(prefix, StringComparison.Ordinal)) continue;
            kind = candidate;
            detail = body[prefix.Length..];
            break;
        }
        failure = new SwapFailure(kind, detail, files, removed);
        return true;
    }

    public const string StopReasonPrefix = "停止理由: ";

    /// <summary>走査が途中で止まった理由の行。</summary>
    public static string StopReasonLine(string reason) => StopReasonPrefix + reason;

    public static bool TryParseStopReason(string? line, out string reason)
    {
        reason = "";
        if (string.IsNullOrEmpty(line)) return false;
        var text = StripTimestamp(line);
        if (!text.StartsWith(StopReasonPrefix, StringComparison.Ordinal)) return false;
        reason = text[StopReasonPrefix.Length..];
        return true;
    }

    /// <summary>走査が途中で止まった理由の種類。</summary>
    /// <remarks>子プロセスは理由を日本語の文で出す。アプリ本体は<see cref="ParseStopReasonText"/>で種類と数に戻し、画面の言語で文を作る。</remarks>
    public enum StopReasonKind
    {
        /// <summary>決まった文のどれでもない。<see cref="StopReasonInfo.Text"/>に元の文が入る。</summary>
        Unknown,

        /// <summary>停止ボタンかCtrl+Cで止めた（<see cref="StopReasonUserStop"/>）。</summary>
        UserStop,

        /// <summary>1本を走査している途中でCtrl+Cにより中断した（<see cref="StopReasonCtrlC"/>）。</summary>
        CtrlC,

        /// <summary>時間の上限に達した（<see cref="StopReasonTimeLimit"/>）。<see cref="StopReasonInfo.Text"/>に上限の分数が入る。</summary>
        TimeLimit,

        /// <summary>記録の中身がない走査が続いた（<see cref="StopReasonConsecutiveEmpty"/>）。<see cref="StopReasonInfo.Count"/>に続いた本数、<see cref="StopReasonInfo.Text"/>に最後の1本の問題の文が入る。</summary>
        ConsecutiveEmpty,

        /// <summary>走査の失敗が続いた（<see cref="StopReasonConsecutiveFailed"/>）。<see cref="StopReasonInfo.Count"/>に続いた本数が入る。</summary>
        ConsecutiveFailed,

        /// <summary>ゲームが終了した（<see cref="StopReasonGameGone"/>）。</summary>
        GameGone,
    }

    /// <summary>文から読み取った止まった理由。種類ごとに決まった項目だけを使い、残りは0か空文字列になる。</summary>
    public readonly record struct StopReasonInfo(StopReasonKind Kind, int Count, string Text);

    /// <summary>停止ボタンかCtrl+Cで止めたときの理由。どちらで止めたかは区別しない。</summary>
    public const string StopReasonUserStop = "停止の操作（停止ボタンまたはCtrl+C）";

    /// <summary>1本を走査している途中でCtrl+Cにより中断したときの理由。</summary>
    public const string StopReasonCtrlC = "Ctrl+C";

    public const string StopReasonGameGone = "ゲームが終了しました（異常終了した可能性があります）";

    private const string StopTimeLimitPrefix = "時間上限（";
    private const string StopTimeLimitSuffix = "分）";
    private const string StopConsecutiveEmptyInfix = "本連続で中身が空（";
    private const string StopConsecutiveEmptySuffix = "）";
    private const string StopConsecutiveFailedSuffix = "本連続の失敗";

    /// <param name="minutesText">上限の分数。<c>ScanBatch.G</c>が<c>%g</c>の書式で作った文字列。</param>
    public static string StopReasonTimeLimit(string minutesText)
    {
        ArgumentException.ThrowIfNullOrEmpty(minutesText);
        return StopTimeLimitPrefix + minutesText + StopTimeLimitSuffix;
    }

    /// <param name="problem">最後の1本の問題を表す日本語の文。画面の言語に合わせた翻訳はしない。</param>
    public static string StopReasonConsecutiveEmpty(int count, string problem)
    {
        ArgumentException.ThrowIfNullOrEmpty(problem);
        return Num(count) + StopConsecutiveEmptyInfix + problem + StopConsecutiveEmptySuffix;
    }

    public static string StopReasonConsecutiveFailed(int count) => Num(count) + StopConsecutiveFailedSuffix;

    /// <summary>止まった理由の文を種類と数に戻す。決まった文でなければ<see cref="StopReasonKind.Unknown"/>にして元の文を返す。</summary>
    public static StopReasonInfo ParseStopReasonText(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        var unknown = new StopReasonInfo(StopReasonKind.Unknown, 0, reason);
        switch (reason)
        {
            case StopReasonUserStop: return new StopReasonInfo(StopReasonKind.UserStop, 0, "");
            case StopReasonCtrlC: return new StopReasonInfo(StopReasonKind.CtrlC, 0, "");
            case StopReasonGameGone: return new StopReasonInfo(StopReasonKind.GameGone, 0, "");
        }
        if (reason.StartsWith(StopTimeLimitPrefix, StringComparison.Ordinal)
            && reason.EndsWith(StopTimeLimitSuffix, StringComparison.Ordinal)
            && reason.Length > StopTimeLimitPrefix.Length + StopTimeLimitSuffix.Length)
            return new StopReasonInfo(StopReasonKind.TimeLimit, 0,
                                      reason[StopTimeLimitPrefix.Length..^StopTimeLimitSuffix.Length]);
        var emptyAt = reason.IndexOf(StopConsecutiveEmptyInfix, StringComparison.Ordinal);
        if (emptyAt > 0 && reason.EndsWith(StopConsecutiveEmptySuffix, StringComparison.Ordinal)
            && int.TryParse(reason[..emptyAt], NumberStyles.None, CultureInfo.InvariantCulture, out var emptyCount))
        {
            var problem = reason[(emptyAt + StopConsecutiveEmptyInfix.Length)..^StopConsecutiveEmptySuffix.Length];
            return problem.Length == 0 ? unknown
                : new StopReasonInfo(StopReasonKind.ConsecutiveEmpty, emptyCount, problem);
        }
        if (reason.EndsWith(StopConsecutiveFailedSuffix, StringComparison.Ordinal)
            && int.TryParse(reason[..^StopConsecutiveFailedSuffix.Length], NumberStyles.None,
                            CultureInfo.InvariantCulture, out var failedCount))
            return new StopReasonInfo(StopReasonKind.ConsecutiveFailed, failedCount, "");
        return unknown;
    }

    /// <summary><paramref name="body"/>の先頭から区切りの手前までを数として読み、区切りより後ろを<paramref name="body"/>に残す。</summary>
    /// <param name="infixes">区切りの候補。最も手前に現れたものを使う。</param>
    /// <param name="found">使った区切り。</param>
    private static bool TryCutIntFirst(ref string body, string[] infixes, out int value, out string found)
    {
        value = 0;
        found = "";
        var at = -1;
        foreach (var infix in infixes)
        {
            var i = body.IndexOf(infix, StringComparison.Ordinal);
            if (i >= 0 && (at < 0 || i < at)) { at = i; found = infix; }
        }
        if (at < 0) return false;
        if (!int.TryParse(body[..at], NumberStyles.None, CultureInfo.InvariantCulture, out value))
            return false;
        body = body[(at + found.Length)..];
        return true;
    }

    /// <summary><paramref name="body"/>の先頭から<paramref name="infix"/>の手前までを数として読み、<paramref name="infix"/>より後ろを<paramref name="body"/>に残す。</summary>
    private static bool TryCutInt(ref string body, string infix, out int value)
    {
        value = 0;
        var at = body.IndexOf(infix, StringComparison.Ordinal);
        if (at < 0) return false;
        if (!int.TryParse(body[..at], NumberStyles.None, CultureInfo.InvariantCulture, out value))
            return false;
        body = body[(at + infix.Length)..];
        return true;
    }


    /// <summary>ログの行の先頭に付く時刻（<c>"[HH:mm:ss] "</c>）。</summary>
    /// <remarks>時刻を付けるのは<c>TH09.Drive</c>の<c>ReplaySlots.DefaultLog</c>。書式を変えるときは、同じ書式を読む<c>TH09.Shell</c>の<c>LogBrief</c>も直す。</remarks>
    private static readonly Regex TimestampPrefix =
        new(@"^\[\d{2}:\d{2}:\d{2}\] ", RegexOptions.Compiled);

    private static string StripTimestamp(string line) => TimestampPrefix.Replace(line, "", 1);

    /// <summary><c>"i/total"</c>の形を読む。</summary>
    /// <returns>読めたかどうか。どちらかが1未満か、<c>i</c>が<c>total</c>より大きければ<c>false</c>。</returns>
    private static bool TryParseFraction(string text, out int index, out int total)
    {
        index = 0;
        total = 0;
        var slash = text.IndexOf('/');
        if (slash < 0) return false;
        if (!int.TryParse(text[..slash], NumberStyles.None, CultureInfo.InvariantCulture, out index))
            return false;
        if (!int.TryParse(text[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture,
                          out total))
            return false;
        return index >= 1 && total >= 1 && index <= total;
    }

    private static string Num(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string ElapsedMinutesText(double value) =>
        value.ToString("F0", CultureInfo.InvariantCulture);

    private static string SecondsText(double value) =>
        value.ToString("F1", CultureInfo.InvariantCulture);
}
