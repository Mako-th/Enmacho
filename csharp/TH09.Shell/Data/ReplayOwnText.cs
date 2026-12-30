using System.Globalization;
using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>リプレイタブのメニュー・確認・結果の文を画面の言語で作る。</summary>
/// <remarks>日本語の文は<see cref="ReplayOwnLabels"/>などの文をそのまま使う。英語の文は日本語を訳さず、件数や理由から組み立てる。</remarks>
internal static class ReplayOwnText
{
    private static string N(long v) => v.ToString("N0", CultureInfo.InvariantCulture);

    // ---- 件数・メニュー ----

    public static string CheckedCount(int n) => L.T("チェック{0}件", n);

    /// <summary>メニューの見出し。対象の件数と、チェックした行か右クリックした行かを出す。</summary>
    public static string TargetLine(int n, bool byCheck)
        => L.T("対象{0}件（{1}）", n, byCheck ? L.T("チェックした行") : L.T("右クリックした行"));

    public static string DeleteMenu(int n) => L.T(ReplayOwnLabels.Delete) + L.T("（{0}件）", n);

    public static string DeleteWindowsMenu(int n) => L.T(ReplayOwnLabels.DeleteWindows) + L.T("（{0}件）", n);

    // ---- 記録の削除 ----

    /// <summary>記録の削除の確認の文。</summary>
    public static string DeleteConfirmText(int n)
        => L.T("{0}件のリプレイの記録を削除します。走査で作成した記録は削除されます。監視で記録したプレイは残り、リプレイとの紐付けだけが解除されます。"
               + ".rpyファイルは削除されません。", n);

    /// <summary>記録の削除の確認の文に、削除する内訳（<see cref="SessionsLine"/>）を2行目として付ける。</summary>
    public static string DeleteConfirmText(int n, string line) => DeleteConfirmText(n) + "\n" + line;

    /// <summary>記録の削除で消えるものの内訳。</summary>
    public static string SessionsLine(ReplayDescription d)
    {
        var s = $"Scan matches: {N(d.ScanSessions)} (deleted) / matches only unlinked: {N(d.GuessedLinks)} / path rows: {N(d.PathRows)}";
        if (d.Missing.Count > 0) s += $" / rows not found: {N(d.Missing.Count)}";
        return L.Pick(ja: ReplayMaintenance.SessionsLine(d), en: "To be removed from the records: " + s);
    }

    public static string AllMissing(int n)
        => L.Pick(ja: ReplayOwnLabels.AllMissing(n),
                  en: $"The {N(n)} target(s) no longer have a row in the main DB (nothing to delete).");

    public static string ExcludeSaveFailed(string? reason)
        => L.Pick(ja: ReplayOwnLabels.ExcludeSaveFailed(reason),
                  en: "Not deleted because the settings (EnmaCho.ini) could not be written: "
                      + (reason ?? L.T("理由不明")));

    public static string DeleteFailed(string reason, bool excludeSaved)
        => L.Pick(ja: ReplayOwnLabels.DeleteFailed(reason, excludeSaved),
                  en: "Could not delete the records: " + reason
                      + (excludeSaved
                          ? " (The \"do not register\" setting was already saved. You can remove it from the exclusion list in Settings.)"
                          : ""));

    public static string Deleted(int total, int deleted, int missing, int scanSessions, int detached,
                                 int? excludedAdded, int excludedAlready)
    {
        var s = $"Records deleted: of {N(total)} requested, {N(deleted)} deleted, {N(missing)} had no row"
                + $" / scan matches removed: {N(scanSessions)}, matches only unlinked: {N(detached)}";
        if (excludedAdded is int added)
            s += $" / not registered from now on: {N(added)} added ({N(excludedAlready)} were already excluded)";
        return L.Pick(ja: ReplayOwnLabels.Deleted(total, deleted, missing, scanSessions, detached, excludedAdded, excludedAlready),
                      en: s + ".");
    }

    // ---- 被弾窓だけの削除 ----

    private static string WindowsLineEn(HitWindowPruneDescription d)
    {
        var s = $"Replays: {N(d.ReplayIds.Count)} / matches: {N(d.SessionIds.Count)} / hit windows: {N(d.Windows)}";
        if (d.Missing.Count > 0) s += $" (excluding {N(d.Missing.Count)} replay(s) that had no row)";
        return s;
    }

    /// <summary>削除する被弾窓の内訳（リプレイ・マッチ・被弾窓の数）。</summary>
    public static string WindowsLine(HitWindowPruneDescription d)
        => L.Pick(ja: HitWindowPrune.Line(d), en: WindowsLineEn(d));

    public static string DeleteWindowsConfirmText(HitWindowPruneDescription d)
        => DeleteWindowsConfirmText(WindowsLine(d));

    /// <summary>被弾窓の削除の確認の文。<paramref name="line"/>は削除する内訳。</summary>
    /// <remarks>残る記録・元に戻せないこと・続けて行う縮小の間にできない操作は画面を見ても分からないので書いておく。</remarks>
    public static string DeleteWindowsConfirmText(string line)
        => line
           + "\n" + L.T("スコア・ラウンドなどの記録と生tick、走査済みの印は残ります。")
           + "\n" + L.T("削除した被弾窓は元に戻せません。")
           + "\n" + L.T("削除後にLayer 0のファイルサイズを縮小します。"
                        + "数分かかる場合があり、その間は削除や、走査・監視の開始ができません（監視中は縮小しません）。");

    public static string WindowsNothing(HitWindowPruneDescription d)
        => L.Pick(ja: ReplayOwnLabels.WindowsNothing(HitWindowPrune.Line(d)),
                  en: $"There are no hit windows to delete ({WindowsLineEn(d)}).");

    public static string WindowsDeleted(HitWindowPruneDescription d, long expected, long deleted, long dependent)
        => L.Pick(ja: ReplayOwnLabels.WindowsDeleted(HitWindowPrune.Line(d), expected, deleted, dependent),
                  en: $"Hit windows deleted: {N(deleted)} of {N(expected)} (dependent rows: {N(dependent)}). Target: {WindowsLineEn(d)}");

    public static string WindowsDeleteFailed(string reason)
        => L.Pick(ja: ReplayOwnLabels.WindowsDeleteFailed(reason),
                  en: "Could not delete the hit windows: " + reason);

    // ---- 被弾窓を削除した後のLayer 0の縮小 ----

    private static string Duration(TimeSpan t)
    {
        var s = (long)Math.Round(t.TotalSeconds);
        return s < 60
            ? s.ToString(CultureInfo.InvariantCulture) + "s"
            : (s / 60).ToString(CultureInfo.InvariantCulture) + "m" + (s % 60).ToString(CultureInfo.InvariantCulture) + "s";
    }

    public static string Compact(Layer0CompactResult result)
        => result.Outcome switch
        {
            Layer0CompactOutcome.Compacted => L.Pick(
                ja: ReplayOwnLabels.CompactDone(result.BeforeBytes, result.AfterBytes, result.WalBytesLeft, result.Elapsed),
                en: $"Layer 0 compacted: {BackupLayout.Size(result.BeforeBytes)} → {BackupLayout.Size(result.AfterBytes)} (took {Duration(result.Elapsed)})."
                    + (result.WalBytesLeft > 0
                        ? $" {BackupLayout.Size(result.WalBytesLeft)} of -wal remains (it cannot be folded in while another program has it open)."
                        : "")),
            Layer0CompactOutcome.NotEnoughSpace => L.Pick(
                ja: ReplayOwnLabels.CompactSkippedSpace(result.FreeBytes, result.NeededBytes),
                en: $"Layer 0 was not compacted because the drive has too little free space (free {BackupLayout.Size(result.FreeBytes)}, estimated space needed {BackupLayout.Size(result.NeededBytes)})."),
            Layer0CompactOutcome.FreeSpaceUnknown => L.T(ReplayOwnLabels.CompactSkippedUnknown),
            Layer0CompactOutcome.NoFile => L.T(ReplayOwnLabels.CompactNoFile),
            _ => throw new InvalidOperationException("未対応のLayer0CompactOutcome: " + result.Outcome),
        };

    public static string CompactFailed(string? reason)
        => L.Pick(ja: ReplayOwnLabels.CompactFailed(reason),
                  en: "The hit windows were deleted, but Layer 0 could not be compacted: "
                      + (reason ?? L.T(ReplayOwnLabels.NoResult)));

    // ---- 所有の変更 ----

    /// <summary>1件の所有を変えた結果。<paramref name="label"/>は<see cref="ReplayOwnLabels"/>の日本語の定数で、訳の鍵に使う。</summary>
    public static string Applied(long replayId, string label, bool changed)
        => L.Pick(ja: ReplayOwnLabels.Applied(replayId, label, changed),
                  en: changed
                      ? $"Applied \"{L.T(label)}\" to replay_id {replayId.ToString(CultureInfo.InvariantCulture)}."
                      : $"\"{L.T(label)}\" was already set for replay_id {replayId.ToString(CultureInfo.InvariantCulture)} (no change).");

    public static string OwnResult(int total, int changed, int unchanged, int missing, int withoutSide)
    {
        var s = $"Of {N(total)} target(s): {N(changed)} changed, {N(unchanged)} already set, {N(missing)} not found";
        if (withoutSide > 0)
            s += $" ({N(withoutSide)} became \"Mine, side unknown\" because the side could not be determined; they are not counted in Stats)";
        return L.Pick(ja: ReplayOwnLabels.OwnResultLine(total, changed, unchanged, missing, withoutSide), en: s);
    }

    public static string AppliedMany(int total, string label, int changed, int unchanged, int missing, int withoutSide)
        => L.Pick(ja: ReplayOwnLabels.AppliedMany(total, label, changed, unchanged, missing, withoutSide),
                  en: $"\"{L.T(label)}\": {OwnResult(total, changed, unchanged, missing, withoutSide)}.");
}
