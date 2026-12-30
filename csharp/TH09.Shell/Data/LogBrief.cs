using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using TH09.Launch;
using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>子の出力のうちログファイル（<c>data\logs\th09_log_*.tsv</c>）に残す行を選ぶ。画面のログには全部出る。</summary>
/// <remarks>
/// ログファイルが大きくなりすぎるのを防ぐ。<see cref="IsDetailed"/>が<c>true</c>なら選ばず全部残す。残す行は次のとおり。
/// 走査の1本ごと: 見出しと、うまくいかなかったときの結果（照合の不一致・飛ばした・例外など）
/// 走査の全体: 始まりと終わりのまとめ、Layer 1の作り直しの始まりと終わり
/// 一括登録: まとめ
/// 監視とReplay保存監視: 全部
/// どの子でも警告とエラーの行は残す。
/// 行は文字で見分ける。アプリ本体は<c>TH09.Drive</c>を参照しないので下の定数を子が出す文字とそろえておく。
/// </remarks>
[SupportedOSPlatform("windows")]
internal static class LogBrief
{
    /// <summary>子の出力を全部残すか。開発者版では常に<c>true</c>、配布版では設定の<c>log_detail</c>で決まる。</summary>
    public static bool IsDetailed => BuildInfo.IsDev || AppSettingsSource.Current.LogDetail;

    // ---- 子（TH09.Drive）が出す行の文字。括弧の中は出す側のファイル ----

    /// <summary>照合で一致しなかった項目の行の先頭（<c>TH09.Record/VerifySession.cs</c>の<c>MarkNg</c>）。行の前後の空白を除いてから比べる。</summary>
    internal const string VerifyNgMark = "NG ";

    /// <summary>照合の結果の行の先頭と、一致したときの末尾（<c>TH09.Drive/ScanOne.cs</c>）。</summary>
    internal const string VerifyHead = "突合（session=";
    internal const string VerifyOkTail = "）: ok";

    /// <summary>照合が一致せず、マッチとリプレイを紐付けなかった行の先頭（<c>ScanOne.cs</c>）。</summary>
    internal const string NotLinkedHead = "→ 突合が通らないので紐付けません";

    /// <summary>1本の走査を飛ばした・例外で終わった・中身が空だった・中断した・被弾窓が欠けた行の先頭（<c>ScanBatch.cs</c>）。</summary>
    internal const string SkippedHead = "この1本は飛ばします";
    internal const string ThrewHead = "この1本で例外";
    internal const string EmptyHead = "中身が伴っていません";
    internal const string CancelledHead = "中断しました";
    internal const string HitWindowsLostHead = "被弾窓の一部を記録できませんでした";

    /// <summary>1本の走査の結果の行の先頭と、正常に記録できたときの先頭（<c>ScanOne.cs</c>の<c>WriteSummary</c>）。</summary>
    internal const string ResultHead = "結果: ";
    internal const string ResultCapturedHead = "結果: captured ";

    /// <summary>注意の行の先頭。結果は<c>captured</c>なのに中身が空のときなどに出る（<c>ScanOne.cs</c>）。</summary>
    internal const string EmptyNoticeHead = "注意: ";

    /// <summary>走査するリプレイの説明の行の先頭（<c>ScanTargets.DescribeReplay</c>）。予定の一覧にも同じ形で出る。</summary>
    internal const string ReplayDescribeHead = "replay_id=";

    /// <summary>警告・エラー・例外の行に含まれる文字。子の出力には重さが付いていないので文字で見分ける。</summary>
    internal static readonly string[] WarnMarks = ["警告:", "エラー:", "Exception"];

    /// <summary>処理されなかった例外のスタックトレースの行の先頭。</summary>
    internal const string StackFramePrefix = "   at ";

    /// <summary>一括登録で正常に登録できた行の末尾（<c>decode_status</c>）。復号に失敗した行（<c>decode_failed</c>）は末尾が違うのでログに残る。</summary>
    internal const string RegisteredOkTail = " [decoded]";

    /// <summary>一括登録で「登録しないリプレイ」に当たった行の先頭（<c>ReplayWatchLoop.ExcludedPrefix</c>）。件数は別の行に出る。</summary>
    internal const string ExcludedHead = "除外: ";

    private static readonly Regex Timestamp = new(@"^\[\d{2}:\d{2}:\d{2}\] ", RegexOptions.Compiled);

    /// <summary>1つの子の出力を順に見て、ログファイルに残す行を選ぶ。走査では途中の状態を覚えるので子ごとに作る。</summary>
    /// <remarks>
    /// 走査では最初の見出しから「バッチ終了」の行までを1本ごとの走査の途中とみなし、見出し・結果・警告だけを残す。
    /// その前後では知らない行も残す。原因の分かる行が消えるより、ログが少し長くなるほうがよい。
    /// </remarks>
    internal sealed class ChildFilter(LaunchKind kind)
    {
        private bool inItem;

        public bool Keep(string line)
        {
            // 監視とReplay保存監視の出力は1日に数十行なので全部残す
            if (kind != LaunchKind.Scan && kind != LaunchKind.ImportOnly) return true;
            if (string.IsNullOrWhiteSpace(line)) return false;

            var text = Timestamp.Replace(line, "", 1);
            var trimmed = text.Trim();
            if (IsWarning(text, trimmed)) return true;

            // 進み具合の行は画面の上段の表示に使うもので後から読む必要がない
            if (ScanProgressLines.TryParseImportProgress(line, out _, out _)) return false;
            if (kind == LaunchKind.ImportOnly) return !IsRegisteredOk(trimmed) && !IsExcluded(trimmed);

            if (ScanProgressLines.TryParseScanHeader(line, out _, out _))
            {
                inItem = true;
                return true;
            }
            if (ScanProgressLines.TryParseBatchOutcome(line, out _))
            {
                inItem = false;
                return true;
            }
            if (ScanProgressLines.TryParseLayer1Progress(line, out _, out _)) return false;
            if (inItem) return IsItemResult(trimmed);
            return !trimmed.StartsWith(ReplayDescribeHead, StringComparison.Ordinal)
                   && !IsRegisteredOk(trimmed) && !IsExcluded(trimmed);
        }
    }

    private static bool IsWarning(string text, string trimmed)
    {
        foreach (var mark in WarnMarks)
            if (text.Contains(mark, StringComparison.Ordinal)) return true;
        return text.StartsWith(StackFramePrefix, StringComparison.Ordinal)
               || trimmed.StartsWith(EmptyNoticeHead, StringComparison.Ordinal);
    }

    private static bool IsRegisteredOk(string trimmed)
        => WatchLines.IsRegistered(trimmed) && trimmed.EndsWith(RegisteredOkTail, StringComparison.Ordinal);

    private static bool IsExcluded(string trimmed)
        => trimmed.StartsWith(ExcludedHead, StringComparison.Ordinal);

    /// <summary>1本の走査の途中の行のうちログに残す結果の行か。正常に終わった結果は残さない。</summary>
    private static bool IsItemResult(string trimmed)
    {
        if (trimmed.StartsWith(VerifyHead, StringComparison.Ordinal))
            return !trimmed.EndsWith(VerifyOkTail, StringComparison.Ordinal);
        if (trimmed.StartsWith(ResultHead, StringComparison.Ordinal))
            return !trimmed.StartsWith(ResultCapturedHead, StringComparison.Ordinal);
        return trimmed.StartsWith(VerifyNgMark, StringComparison.Ordinal)
               || trimmed.StartsWith(NotLinkedHead, StringComparison.Ordinal)
               || trimmed.StartsWith(SkippedHead, StringComparison.Ordinal)
               || trimmed.StartsWith(ThrewHead, StringComparison.Ordinal)
               || trimmed.StartsWith(EmptyHead, StringComparison.Ordinal)
               || trimmed.StartsWith(HitWindowsLostHead, StringComparison.Ordinal)
               || trimmed.StartsWith(CancelledHead, StringComparison.Ordinal);
    }
}
