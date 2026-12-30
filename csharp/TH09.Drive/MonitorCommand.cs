using System.Globalization;
using System.Runtime.Versioning;
using TH09.Layer0;
using TH09.Record;

namespace TH09.Drive;

/// <summary>利用者のプレイを待ち、マッチを続けて記録するコマンド（<c>--monitor</c>）。</summary>
/// <remarks>
/// 記録の処理は走査と同じ<see cref="CaptureParts"/>を使う。ゲームにキーは送らない。
/// ゲームが起動していなければ待ち続ける。ゲームが終了したらマッチを閉じ、次の起動を待つ。
/// 終わるのは停止の合図かCtrl+Cが来たとき・始める前の確認で断ったとき・予期しない例外が出たとき。停止で閉じたマッチは完了したラウンドが0なら消す（<see cref="InterruptedMatch.DiscardEmptyStopped"/>）。
/// 設定は始めに1回だけ読む。リプレイの再生を記録するかだけは<see cref="MonitorRecordGate"/>が毎回読み直す。監視を止めずに切り替えられるようにするため。
/// Layer 0に書けるかは本体DBの書き手のロックを取る前に調べる（<see cref="BlockedByLayer0"/>）。ロックを取ってから例外で終わると利用者が次に何をすればよいか分からないため。
/// </remarks>
[SupportedOSPlatform("windows")]
public static class MonitorCommand
{
    /// <summary>1回の捕捉が終わった後の動き。Stop = 監視を終える、Immediately = すぐ次を捕捉する、Retry = 少し待って捕捉し直す。</summary>
    internal enum Next
    {
        Stop,
        Immediately,
        Retry,
    }

    public const string Flag = "--monitor";

    /// <summary>監視で記録したマッチの<c>sessions.logger_version</c>に入れる値。</summary>
    public const string LoggerVersion = "integrated-v18";

    /// <summary>ゲームが起動していないときにもう一度調べるまでの間隔（ミリ秒）。</summary>
    public const int GameAbsentDelayMilliseconds = 1000;

    /// <summary>捕捉に失敗してから次を試すまでの間隔（ミリ秒）。</summary>
    public const int RetryDelayMilliseconds = 250;

    /// <summary>ゲームが終了したときに出す行。監視を始めてから一度もゲームを見ていなければ代わりに<see cref="LivePorts.GameMissing"/>を出す（<see cref="AbsenceLine"/>）。</summary>
    public const string GameGoneLine = MonitorLines.GameGone;

    /// <summary>ゲームを見つけたときに出す行の先頭。後ろにpidが続く。</summary>
    public const string GameFoundPrefix = MonitorLines.GameFoundPrefix;

    public const string GameFoundSuffix = MonitorLines.GameFoundSuffix;

    /// <summary>印（<see cref="Layer0Stamp.Table"/>）のないLayer 0なので監視を始めない理由。後ろにパスと<see cref="NoStampHint"/>を付ける。</summary>
    /// <remarks>走査が使う<see cref="CaptureParts.NeedsStamp"/>は使わない。監視にはない「空から作り直す」走査まで案内しているため。</remarks>
    public static readonly string NoStampReason =
        "監視を始められません: 印（" + Layer0Stamp.Table + "）の無いLayer 0へは書き足しません"
        + "（誰かが意図して開けた場所にしか書きません）: ";

    /// <summary>印のないLayer 0のときに利用者が次にすること。</summary>
    public static readonly string NoStampHint =
        "先に " + ScanCommand.Flag + " " + Layer0StampCommand.ScanCommandBackupFlag
        + " でバックアップを取り、" + ScanCommand.Flag + " " + Layer0StampCommand.Flag
        + " で印を押してから、もう一度 " + Flag + " を呼んでください。";

    /// <summary>書き込み先がLayer 0ではないので監視を始めない理由。後ろにパスと足りない表を付ける。</summary>
    /// <remarks>印を押す案内はしない。関係のないファイルに表を足してしまうため。</remarks>
    public const string NotLayer0Reason =
        "監視を始められません: 行き先がLayer 0ではありません"
        + "（Layer 0の表がそろっていません）: ";

    /// <summary>書き込み先を読めないので監視を始めない理由。後ろにパスを付ける。</summary>
    /// <remarks>壊れているのか別のファイルなのか分からないので印を押す案内はしない。</remarks>
    public const string UnreadableReason = "監視を始められません: Layer 0を読めません: ";

    /// <summary>書き込み先が前の形式のLayer 0なので監視を始めない理由。後ろにパスを付ける。</summary>
    public const string OldFormatReason = "監視を始められません: " + Layer0Format.OldFormatMessage + ": ";

    /// <summary>停止の合図が来るまで監視する。</summary>
    /// <returns>0 = 停止した、1 = 始められなかったか、予期しない例外で終わった。</returns>
    public static int Run(CancellationToken cancel, Action<string>? log = null)
    {
        var writeLog = log ?? Console.WriteLine;
        var paths = Paths.Default;
        // 設定ファイルを起動時に直した記録。子プロセスが先に直すとアプリ本体のログに残らないので出す
        foreach (var note in Paths.LayoutNotes) writeLog(note.Text);
        // 前の新規走査の入れ替えを片付けられない間は始めない。食い違った本体DBとLayer 0に記録を書き足さないため
        if (ScanCommand.SwapRefusal(paths, "監視しません", writeLog) is { } swapPending)
        {
            writeLog(swapPending);
            return 1;
        }
        if (SettingsSource.StartRefusal("監視", paths.ConfigPath) is { } unreadable)
        {
            writeLog(unreadable);
            return 1;
        }
        // 被弾窓の設定はここで1回読んだ値を使う。CapturePartsが読み直すと、間に保存された値が混ざるので渡しておく
        var settings = ConfigStore.Load(paths.ConfigPath);
        // 本体DBの書き手のロックを取る前にLayer 0に書けるかを調べる。読むだけで何も書かない
        if (BlockedByLayer0(Layer0Stamp.Inspect(paths.Layer0Db), paths.Layer0Db) is { } blocked)
        {
            writeLog(blocked);
            return 1;
        }
        using var writer = SessionWriter.Open(paths.MainDb, writeLog);
        if (writer is null) return 1;

        CaptureParts parts;
        try
        {
            parts = CaptureParts.Open(new CaptureParts.Options(
                Paths: paths,
                Log: writeLog,
                Layer0Db: paths.Layer0Db,
                Layer0Append: File.Exists(paths.Layer0Db),
                Settings: settings));
        }
        catch (Exception exc)
        {
            writeLog("監視を始められません: " + exc.GetType().Name + ": " + exc.Message);
            return 1;
        }

        using (parts)
        {
            // ゲームのフォルダは捕捉の直前に毎回調べる。「見つけました」の行を出すときに調べると監視より先にゲームを起動した回を逃す
            return Loop(parts,
                        () => InterruptedMatch.DiscardEmptyStopped(
                            writer,
                            parts.CaptureMonitor(writer, cancel, LoggerVersion,
                                                 paths.TickHookAttachDelaySec),
                            paths.Layer0Db, writeLog),
                        writeLog, cancel,
                        () => AutoDetectGameDir(parts.FindPid(), paths, writeLog));
        }
    }

    /// <summary>ゲームを待って捕捉するのをくり返す。</summary>
    /// <remarks>検査はゲームとDBなしでこの関数を動かす。</remarks>
    /// <param name="beforeCapture">捕捉の直前に毎回呼ぶ。本番では設定が空ならゲームのフォルダを保存する（<see cref="AutoDetectGameDir"/>）。</param>
    /// <returns>0 = 停止した、1 = 予期しない例外で終わった。</returns>
    internal static int Loop(CaptureParts parts, Func<CaptureResult> capture,
                             Action<string> writeLog, CancellationToken cancel,
                             Action beforeCapture)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(beforeCapture);
        writeLog("th09.exeを待機しています。Ctrl+Cで終了します。");
        // ゲームが起動していないことをもう知らせたか。捕捉が動いたら戻す
        var absenceLogged = false;
        // 一度でもゲームを見たか。「まだ起動していない」と「終了した」を区別する
        var everSeen = false;
        // 最後に知らせたフックの失敗。0.25秒ごとに試し直すので同じ理由は1回だけ出す
        string? hookFailure = null;
        parts.HookRetrying = () => hookFailure is not null;
        parts.HookReady = pid =>
        {
            if (hookFailure is null) return;
            hookFailure = null;
            writeLog(FoundLine(pid));
        };
        while (!cancel.IsCancellationRequested)
        {
            try
            {
                // ゲームが起動していない間はプロセスを探すだけにする。ゲームのメモリもLayer 0も開かない
                if (absenceLogged)
                {
                    var found = parts.FindPid();
                    if (found <= 0)
                    {
                        Wait(cancel, GameAbsentDelayMilliseconds);
                        continue;
                    }
                    // アプリ本体がこの行を読んで画面に出す
                    writeLog(FoundLine(found));
                    absenceLogged = false;
                    everSeen = true;
                }
                beforeCapture();
                var result = capture();
                // 次にゲームが終了したらまた知らせる
                absenceLogged = false;
                everSeen = true;
                var next = AfterCapture(result.Status);
                if (next == Next.Stop) break;
                if (next == Next.Retry)
                {
                    writeLog("捕捉を再試行します: status=" + result.Status
                             + (result.Error is null ? "" : " / " + result.Error));
                    Wait(cancel, RetryDelayMilliseconds);
                }
            }
            catch (ScanSetupFailed exc) when (exc.Message == LivePorts.GameMissing)
            {
                hookFailure = null;
                if (AbsenceLine(everSeen, absenceLogged) is { } line)
                {
                    writeLog(line);
                    absenceLogged = true;
                }
                Wait(cancel, GameAbsentDelayMilliseconds);
            }
            catch (ScanSetupFailed exc) when (exc.HookNotice is not null)
            {
                absenceLogged = false;
                everSeen = true;
                if (hookFailure != exc.HookDetail)
                {
                    hookFailure = exc.HookDetail;
                    writeLog(exc.HookNotice);
                    writeLog("理由: " + exc.HookDetail + "（直るまで試し直します）");
                }
                Wait(cancel, RetryDelayMilliseconds);
            }
            catch (ScanSetupFailed exc)
            {
                // ゲームは起動しているので次に終了したらまた知らせる
                absenceLogged = false;
                writeLog("捕捉を再試行します: " + exc.Message);
                Wait(cancel, RetryDelayMilliseconds);
            }
            catch (Exception exc)
            {
                writeLog("監視を続けられません: " + exc.GetType().Name + ": " + exc.Message);
                return 1;
            }
        }
        writeLog("監視を終了します。");
        return 0;
    }

    private static void Wait(CancellationToken cancel, int milliseconds) =>
        cancel.WaitHandle.WaitOne(milliseconds);

    /// <summary>捕捉の結果から次の動きを決める。</summary>
    internal static Next AfterCapture(string status) => status switch
    {
        CaptureStatus.Interrupted => Next.Stop,
        CaptureStatus.Captured or CaptureStatus.Disconnected => Next.Immediately,
        _ => Next.Retry,
    };

    /// <summary>ゲームが起動していないことを知らせるか。</summary>
    /// <remarks>1秒ごとに出すとほかの異常がログに埋もれるので待ち始めに1回だけ出す。捕捉が動いた後にゲームが終了したらもう1回出す。</remarks>
    internal static bool ShouldLogAbsence(bool loggedSinceProgress) => !loggedSinceProgress;

    /// <summary>ゲームが起動していないときに出す行。もう知らせてあれば<c>null</c>。</summary>
    /// <remarks>利用者がすることが違うので2つを分ける。まだ起動していなければ起動してもらい、終了した後なら次の起動を待つだけでよい。</remarks>
    internal static string? AbsenceLine(bool everSeen, bool loggedSinceProgress) =>
        !ShouldLogAbsence(loggedSinceProgress) ? null
        : everSeen ? GameGoneLine : LivePorts.GameMissing;

    /// <summary>ゲームを見つけたときに出す行。</summary>
    internal static string FoundLine(int pid) => MonitorLines.GameFound(pid);

    /// <summary>設定のゲームのフォルダが空なら、起動中のゲームのフォルダを保存する。</summary>
    /// <remarks>
    /// 設定済みのフォルダは変えない。別の場所にある花映塚（検証用のコピーなど）につながったときに、リプレイを探す場所まで変わらないようにするため。
    /// 失敗しても監視は続ける。フォルダは設定画面でも選べる。
    /// </remarks>
    internal static void AutoDetectGameDir(int pid, Paths paths, Action<string> writeLog)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(paths.ReadGameDir())) return;
            var exe = GamePid.GameExePath(pid);
            if (exe is null) return;
            var dir = Path.GetDirectoryName(exe);
            if (string.IsNullOrEmpty(dir)) return;
            if (paths.TryWriteGameDir(dir)) writeLog("ゲームのフォルダを覚えました: " + dir);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>書き込み先のLayer 0に問題があって監視を始められない理由。問題がなければ<c>null</c>。</summary>
    /// <remarks>
    /// ファイルがまだなければ始めてよい。新しく作るときに印も書く（<see cref="CaptureParts.OpenArchive"/>）。
    /// 利用者が次にすることが違うので問題の種類ごとに文を分ける。
    /// 調べる順番は<see cref="Layer0StampCommand.Plan"/>とそろえる。違うと同じファイルに違う案内が出る。
    /// </remarks>
    /// <param name="state"><see cref="Layer0Stamp.Inspect"/>の結果。</param>
    /// <param name="dbPath">書き込み先のパス。理由の文に入れる。</param>
    internal static string? BlockedByLayer0(Layer0StampState state, string dbPath)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.FileExists) return null;
        if (!state.Readable)
            return UnreadableReason + dbPath + "（" + (state.Unreadable ?? "理由不明") + "）";
        // 前の形式にも足りない表があるので「Layer 0ではありません」より先に調べる
        if (state.OldFormat) return OldFormatReason + dbPath;
        if (!state.IsLayer0)
            return NotLayer0Reason + dbPath + "（足りない表"
                   + state.MissingTables.Count.ToString(CultureInfo.InvariantCulture) + "個: "
                   + string.Join(" ", state.MissingTables) + "）";
        if (!state.Stamped) return NoStampReason + dbPath + "。" + NoStampHint;
        return null;
    }
}
