using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using TH09.Record;

using IOPath = System.IO.Path;
using static TH09.Drive.DriveText;

namespace TH09.Drive;

/// <summary>1本走査した結果のうち一括走査の集計に使うもの。</summary>
/// <param name="ExitCode">1本の走査の終了コード。値の意味は<see cref="ScanOneResult"/>と同じ。</param>
/// <param name="Problem">最後まで記録したのに中身が足りない理由。問題がなければnull。<paramref name="ExitCode"/>では表せないので別に返す。</param>
/// <param name="Interrupted">停止の操作で途中で終わったか。trueなら成功にも失敗にも数えず未処理に入れる。</param>
/// <param name="HitWindowsLost">被弾窓の一部を記録できなかったか（<see cref="CaptureHealth.HitWindowsOverrun"/>）。ほかの記録は使えるので成否は変えずに本数だけを知らせる。</param>
public sealed record ScanBatchItem(int ExitCode, string? Problem, bool Interrupted = false,
                                   bool HitWindowsLost = false);

/// <summary>一括走査の結果。</summary>
/// <param name="ExitCode">0 = 失敗も突合の不一致もない、1 = 失敗か中身が空のものがある、2 = 突合の不一致だけがある。途中で止まったことはこの値に出ない。</param>
/// <param name="Mismatch">記録できたが突合が不一致だった本数。</param>
/// <param name="Empty">最後まで記録したのに中身が足りなかった本数。</param>
/// <param name="Skipped">途中で止まって未処理のまま残った本数。停止の操作で途中になった1本も入る。</param>
/// <param name="Ran">走査を始めた本数。</param>
/// <param name="StoppedBy">途中で止まった理由。最後まで走査したらnull。</param>
public sealed record ScanBatchResult(int ExitCode, int Ok, int Mismatch, int Failed, int Empty,
                                     int Skipped, int Total, int Ran, string? StoppedBy);

/// <summary>複数のリプレイを続けて走査する（<c>--batch</c>）。</summary>
/// <remarks>
/// 結果は1本ごとにDBへ書き終えるので途中で止めても処理済みの分は残る。もう一度実行すると走査済みを除いた続きから始まる（<c>--rescan</c>を付けると最初から）。
/// 次のどれかで途中で止まる。
/// - 停止ボタンかCtrl+C
/// - <c>--max-minutes</c>の時間が過ぎた
/// - 失敗か中身が空の結果が<see cref="ConsecutiveLimit"/>本続いた
/// - ゲームが終了した
/// 1本の走査で例外が出てもその1本を失敗に数えて次へ進む。中断の例外（<see cref="OperationCanceledException"/>）だけはその場で終わる。
/// 走査の中身は<see cref="Options.RunOne"/>が行い、この型はDBにもゲームにも触らない。
/// </remarks>
[SupportedOSPlatform("windows")]
public static class ScanBatch
{
    /// <summary>続けてこの本数だけ失敗したら止める。中身が空の結果も失敗に数える。</summary>
    /// <remarks>ゲームや設定に原因があると残り全部が同じ理由で失敗するため。</remarks>
    public const int ConsecutiveLimit = 3;

    /// <summary>ゲームが終了して止まるときの停止理由。</summary>
    /// <remarks>連続の失敗より優先する。終了したまま続けると「th09.exeが見つかりません」が並んでから「3本連続の失敗」で止まり、本当の理由が分からないため。</remarks>
    public const string GameGoneReason = ScanProgressLines.StopReasonGameGone;

    /// <summary>被弾窓の一部を記録できなかった1本に添える行。</summary>
    public const string HitWindowsLostNotice =
        "被弾窓の一部を記録できませんでした: PCの処理が間に合いませんでした（ほかの記録は保存されています）";

    /// <summary>対象がないときに出す行。</summary>
    public const string NoTargets = "対象がありません（記録済みは既定で除外されます。--rescan で再実行）。";

    /// <summary>一括走査の設定。</summary>
    /// <param name="Targets">走査する対象。<c>--max</c>の本数にも絞り終えたものを渡す。</param>
    /// <param name="RunOne">1本走査する関数。再生を始める前に停止の操作を受けたら<see cref="OperationCanceledException"/>を投げ、記録の途中なら<see cref="ScanBatchItem.Interrupted"/>をtrueにして返す。</param>
    /// <param name="MaxMinutes">全体の時間の上限（分）。nullか0なら上限なし。1本ごとの前に調べるので走査中の1本は途中で止めない。</param>
    /// <param name="ReplayDir">ゲームのreplayフォルダ。nullなら<c>Paths.Default.GameReplayDir()</c>。</param>
    /// <param name="Exclusive">本体DBに書くためのロックを取る関数。返したものは一括走査が終わるまで持つ。
    /// 1本ごとではなく最初に取る。ほかのプロセスが書いているときに全部の対象で失敗を繰り返さずすぐ止まるため。
    /// ロックを持ったまま1本ごとの走査が本体DBを開いても、同じプロセスではロックを取り直さないので衝突しない。</param>
    /// <param name="Clock">経過時間を測る時計（秒）。nullなら<see cref="DefaultClock"/>。</param>
    /// <param name="Out">利用者が読む出力の出力先。nullなら<see cref="Console.Out"/>。</param>
    /// <param name="Log">1行ずつのログの出力先。nullなら<c>ReplaySlots.DefaultLog</c>。</param>
    /// <param name="GameAbsent">ゲームが終了していると確認できたかどうかを返す関数。1本終わるごとに呼び、trueなら<see cref="GameGoneReason"/>で止まる。nullなら調べない。
    /// 動いているかを調べられなかったときはfalseを返す。調べられなかっただけで長い走査を止めないため。</param>
    /// <param name="Cancel">停止の合図（<see cref="ScanStopSignal"/>）。1本ごとの前に見る。1本の途中で止めるのは<paramref name="RunOne"/>。</param>
    public sealed record Options(
        IReadOnlyList<ScanTarget> Targets,
        Func<ScanTarget, ScanBatchItem> RunOne,
        double? MaxMinutes = null,
        string? ReplayDir = null,
        Func<IDisposable?>? Exclusive = null,
        Func<double>? Clock = null,
        TextWriter? Out = null,
        Action<string>? Log = null,
        Func<bool>? GameAbsent = null,
        CancellationToken Cancel = default);

    /// <summary>対象を順に走査する。</summary>
    /// <exception cref="ScanSetupFailed">replayフォルダが見つからない。またはほかのプロセスが本体DBに書いている。</exception>
    public static ScanBatchResult Run(Options o)
    {
        ArgumentNullException.ThrowIfNull(o);
        var w = o.Out ?? Console.Out;
        var log = o.Log ?? ReplaySlots.DefaultLog;
        var clock = o.Clock ?? DefaultClock;
        var targets = o.Targets;
        var total = targets.Count;
        if (total == 0)
        {
            w.Write(NoTargets + "\n");
            return new ScanBatchResult(0, 0, 0, 0, 0, 0, 0, 0, null);
        }

        // ロックは最後に取る。フォルダが見つからずに終わるときにはロックを取らない
        var replayDir = o.ReplayDir ?? Paths.Default.GameReplayDir()
            ?? throw new ScanSetupFailed("エラー: ゲームのreplayフォルダが見つかりません。");
        ReplaySlots.RestoreLeftoverBackups(replayDir, log);
        using var exclusive = o.Exclusive?.Invoke();

        double? deadline = o.MaxMinutes is double m && m != 0.0 ? clock() + m * 60.0 : null;
        var rule = new string('=', ScanTargets.RuleWidth);
        int ok = 0, mismatch = 0, failed = 0, empty = 0, skipped = 0, consecutive = 0, ran = 0;
        var hitWindowsLost = 0;
        string? stoppedBy = null;

        w.Write(rule + "\n");
        w.Write("バッチ開始: " + Num(total)
                + "件（Ctrl+Cでいつでも中断できます。処理済みは残ります）\n");
        w.Write(rule + "\n");
        var started = clock();

        for (var i = 1; i <= total; i++)
        {
            var t = targets[i - 1];
            // まだ始めていないこの1本も未処理に数える
            if (o.Cancel.IsCancellationRequested)
            {
                stoppedBy = ScanStopSignal.Reason;
                skipped = total - i + 1;
                break;
            }
            if (deadline is double limit && clock() >= limit)
            {
                stoppedBy = ScanProgressLines.StopReasonTimeLimit(G(o.MaxMinutes!.Value));
                skipped = total - i + 1;
                break;
            }
            var elapsed = clock() - started;
            w.Write("\n");
            // アプリ本体がこの行を読んで何本目かを表示する。書式はScanProgressLinesで決める
            w.Write(ScanProgressLines.ScanHeader(i, total, t.ReplayId, IOPath.GetFileName(t.Path),
                                                 elapsed / 60.0) + "\n");

            int rc;
            string? problem = null;
            var windowsLost = false;
            var gameGone = false;
            ran++;
            try
            {
                var item = o.RunOne(t);
                rc = item.ExitCode;
                problem = item.Problem;
                windowsLost = item.HitWindowsLost;
                if (item.Interrupted)
                {
                    // 途中までの記録は使えないので未処理に数える。次の走査でまた対象になる
                    stoppedBy = ScanStopSignal.Reason;
                    skipped = total - i + 1;
                    w.Write("\n");
                    w.Write("中断しました。いま走査していた1本は途中なので未処理に数えます（スロットは復元済み）。\n");
                    break;
                }
            }
            catch (OperationCanceledException) when (o.Cancel.IsCancellationRequested)
            {
                // 再生を始める前に停止の操作を受けた。この1本も未処理に数える
                stoppedBy = ScanStopSignal.Reason;
                skipped = total - i + 1;
                w.Write("\n");
                w.Write("中断しました。いま走査していた1本は途中なので未処理に数えます（スロットは復元済み）。\n");
                break;
            }
            catch (OperationCanceledException)
            {
                // 停止の合図がないのに中断の例外が出た。この1本も未処理に数える
                stoppedBy = ScanProgressLines.StopReasonCtrlC;
                skipped = total - i + 1;
                w.Write("\n");
                w.Write("中断しました。この1本は諦めます（スロットは復元済み）。\n");
                break;
            }
            catch (ScanSetupFailed exc)
            {
                // 走査を始められなかった1本だけを失敗に数えて続ける
                rc = 1;
                log("この1本は飛ばします: " + exc.Message);
                // ゲームが終了していると次の1本も同じ理由で失敗するので下で止める
                gameGone = string.Equals(exc.Message, LivePorts.GameMissing, StringComparison.Ordinal);
            }
            catch (Exception exc)
            {
                // 予想していない例外でも長い走査を止めず、この1本を失敗に数えて続ける
                rc = 1;
                log("この1本で例外: " + exc.GetType().Name + ": " + exc.Message);
            }
            // 1本の途中でゲームが終了したときは、その1本の結果を数えてから止まる
            if (!gameGone && o.GameAbsent is { } absent) gameGone = absent();

            // 記録が使える1本だけを数える
            if (windowsLost && string.IsNullOrEmpty(problem) && rc is 0 or 2)
            {
                hitWindowsLost++;
                log(HitWindowsLostNotice);
            }

            // 最後まで記録したのに中身が足りないことは終了コードに出ないので先に調べる。成功には数えない
            if (!string.IsNullOrEmpty(problem))
            {
                empty++;
                consecutive++;
                log("中身が伴っていません: " + problem);
                if (consecutive >= ConsecutiveLimit && !gameGone)
                {
                    stoppedBy = ScanProgressLines.StopReasonConsecutiveEmpty(ConsecutiveLimit, problem);
                    skipped = total - i;
                    break;
                }
            }
            else if (rc == 0)
            {
                ok++;
                consecutive = 0;
            }
            else if (rc == 2)
            {
                mismatch++;
                consecutive = 0;                 // 記録はできている
            }
            else
            {
                failed++;
                consecutive++;
                if (consecutive >= ConsecutiveLimit && !gameGone)
                {
                    stoppedBy = ScanProgressLines.StopReasonConsecutiveFailed(ConsecutiveLimit);
                    skipped = total - i;
                    break;
                }
            }

            // ゲームが終了したときは連続の失敗（ConsecutiveLimit）では止めず、ここで止める。停止理由をゲームの終了にするため
            if (gameGone && i < total)
            {
                stoppedBy = GameGoneReason;
                skipped = total - i;
                log("ゲームが起動していません。残りの" + Num(skipped) + "本は試さずに停止します。");
                break;
            }
        }

        var took = clock() - started;
        w.Write("\n");
        w.Write(rule + "\n");
        // アプリ本体がこの行を読んで内訳を表示する。書式はScanProgressLinesで決める
        w.Write(ScanProgressLines.BatchOutcomeLine(ok, mismatch, failed, empty, skipped, total) + "\n");
        w.Write(ScanProgressLines.BatchTookLine(took / 60.0) + "\n");
        if (hitWindowsLost > 0)
            w.Write(ScanProgressLines.BatchHitWindowsLostLine(hitWindowsLost) + "\n");
        if (stoppedBy is not null)
        {
            w.Write(ScanProgressLines.StopReasonLine(stoppedBy) + "\n");
            w.Write("**処理済みは保存されています。** もう一度 --batch を実行すれば続きから進みます\n");
            w.Write("（記録済みは既定で除外されるので、二重には走りません）。\n");
        }
        w.Write(rule + "\n");

        var exitCode = failed != 0 || empty != 0 ? 1 : mismatch != 0 ? 2 : 0;
        return new ScanBatchResult(exitCode, ok, mismatch, failed, empty, skipped, total, ran,
                                   stoppedBy);
    }


    /// <summary>経過時間を測る既定の時計（秒）。</summary>
    /// <remarks><see cref="Environment.TickCount64"/>は約15.6msごとにしか進まない。0に近い上限を指定すると時間切れになるかが実行のたびに変わるので使わない。</remarks>
    private static double DefaultClock() =>
        (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

    /// <summary>数値をC言語の<c>%g</c>（有効数字6桁）と同じ文字にする。停止理由の「分」に使う。</summary>
    /// <remarks>先にE書式で6桁に丸めてから指数を決める。丸める前の対数で決めると、9.9999995のように丸めて10になる値で1桁ずれるため。</remarks>
    internal static string G(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return value.ToString(CultureInfo.InvariantCulture);
        if (value == 0.0) return "0";
        const int Precision = 6;
        var sci = value.ToString("E" + (Precision - 1).ToString(CultureInfo.InvariantCulture),
                                 CultureInfo.InvariantCulture);
        var at = sci.IndexOf('E', StringComparison.Ordinal);
        var mantissa = sci[..at];
        var exp = int.Parse(sci[(at + 1)..], NumberStyles.AllowLeadingSign,
                            CultureInfo.InvariantCulture);
        if (exp < -4 || exp >= Precision)
        {
            // .NETのE書式は指数が3桁なので%gと同じ2桁以上に直す
            return Trim(mantissa) + "e" + (exp < 0 ? "-" : "+")
                 + Math.Abs(exp).ToString("00", CultureInfo.InvariantCulture);
        }
        var digits = Math.Max(0, Precision - 1 - exp);
        return Trim(value.ToString("F" + digits.ToString(CultureInfo.InvariantCulture),
                                   CultureInfo.InvariantCulture));
    }

    /// <summary>小数点以下の末尾の0を取る。小数点だけが残ればそれも取る。</summary>
    private static string Trim(string text)
    {
        if (!text.Contains('.', StringComparison.Ordinal)) return text;
        return text.TrimEnd('0').TrimEnd('.');
    }
}
