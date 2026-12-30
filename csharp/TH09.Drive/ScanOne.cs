using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Data.Sqlite;
using TH09.Record;

using Cols = TH09.Generated.DbColumns;
using ScanItems = TH09.Generated.DbColumns.ReplayScanItems;
using static TH09.Drive.DriveText;

namespace TH09.Drive;

/// <summary>リプレイ1本の再生を記録する処理（捕捉）に渡す値。</summary>
/// <param name="Conn">記録を書く本体DB。</param>
/// <param name="Windows">被弾窓の記録。プロセスに1つを使い回す。このリプレイの出どころは設定してある（<c>HitWindows.ReplaySource</c>）。</param>
/// <param name="Timeout">記録をあきらめるまでの秒数。</param>
/// <param name="AttachDelaySec">ゲームにフックを注入するまで待つ秒数。</param>
/// <param name="Announce">利用者に再生を始めるよう促す行を出すか。手動の再生ではtrue。</param>
/// <param name="ShouldStop">再生が終わったかどうかを返す関数。自動再生のときだけ渡す。
/// 渡さないとtickを読めない時間が2秒続くまで終わりだと分からない。倍速の再生ではその間のtickを毎回捨てることになる。</param>
public sealed record CaptureRequest(
    SqliteConnection Conn,
    CanonJson.Node Decoded,
    string? DecodedJson,
    HitWindows Windows,
    int Slot,
    double Timeout,
    double AttachDelaySec,
    bool Announce,
    Func<bool>? ShouldStop,
    Action<string> Log);

/// <summary>検査で使うロックの名前。本番では使わない。</summary>
/// <remarks>本物のロックを取ると利用者の監視と走査を止めてしまうので2つとも別の名前にする。本物の名前は<c>ScanLedger.OpenWithSpareLocks</c>が拒否する。</remarks>
/// <param name="Writer">本体DBに書くためのロックの名前。</param>
/// <param name="Scan">走査中であることをほかのプロセスに知らせるロックの名前。</param>
public sealed record SpareLockNames(string Writer, string Scan);

/// <summary>1本走査した結果。</summary>
/// <param name="ExitCode">0 = 記録できて突合も一致した、1 = 最後まで記録できなかった、2 = 記録できたが突合が不一致か、突合していない。</param>
/// <param name="JobId"><c>replay_scan_jobs</c>に作った行の番号。</param>
/// <param name="ItemId"><c>replay_scan_items</c>に作った行の番号。</param>
/// <param name="VerifyStatus">突合の結果（<see cref="VerifySession.StatusOk"/>か<see cref="VerifySession.StatusMismatch"/>）。マッチができなかったらnull。</param>
/// <param name="Linked">できたマッチをリプレイに紐付けたか。</param>
/// <param name="Superseded">同じリプレイの前の記録をどう扱ったか。紐付けなかったらnull。</param>
/// <param name="Problem">最後まで記録したのに中身が足りない理由。問題がなければnull。</param>
public sealed record ScanOneResult(
    int ExitCode, long JobId, long ItemId, CaptureResult Capture,
    string? VerifyStatus, bool Linked, SupersededPlan? Superseded, string? Problem);

/// <summary>リプレイを1本走査する。ゲームでの再生を記録し、できたマッチをリプレイに紐付ける。</summary>
/// <remarks>
/// 1. 本体DBからリプレイの情報を読む
/// 2. スロットに残った前回の走査の跡を片付け、本体DBに書くロックを取る
/// 3. 作業履歴（<c>replay_scan_jobs</c>と<c>replay_scan_items</c>）に行を作る
/// 4. リプレイをスロットに置き、<see cref="Options.Capture"/>で再生を記録する
/// 5. 記録とリプレイの内容を比べる（突合）。一致したら紐付けて、同じリプレイの前の記録を消す
/// 6. 作業履歴に結果を書く。例外で終わったときも原因を書く
/// 突合が一致しない記録は紐付けない。紐付けの確度は1.0で、更新時刻から推測した紐付け（0.65〜0.95）より優先されるため。
/// 突合が一致しても中身の足りない記録（<see cref="CaptureHealth.Problem"/>）は紐付けずに消し、次の走査でまた対象にする。
/// 前の記録は新しい記録を紐付けてから消す。先に消すと途中で失敗したときに元の記録まで失うため。
/// </remarks>
[SupportedOSPlatform("windows")]
public static class ScanOne
{
    /// <summary>手動の再生のときに<c>replay_scan_jobs.note</c>に入れる文。</summary>
    public const string JobNote = "Phase 4 single (manual playback)";

    /// <summary>自動再生のときに<c>replay_scan_jobs.note</c>に入れる文。</summary>
    public const string AutoJobNote = "Phase 4 single (auto playback)";

    /// <summary>手動の再生の案内を囲む行。</summary>
    private const string ManualHead = "―― ここから手動 ――――――――――――――――――――――――――――";

    private const string ManualTail = "――――――――――――――――――――――――――――――――――";

    /// <summary>最後の要約に出す記録の品質の列。<see cref="WriteSummary"/>が位置で読むので順番を変えない。</summary>
    private static readonly string[] SummaryHealth =
    [
        ScanItems.Layer0Ticks, ScanItems.Layer0Segments, ScanItems.HitWindows,
        ScanItems.HitsSeen, ScanItems.QuicksSeen, ScanItems.CoordTicks,
        ScanItems.HitWindowMinSlack,
    ];

    /// <summary>自動再生（<c>--auto</c>と<c>--batch</c>）に使うもの。</summary>
    /// <remarks>ここに説明のないものは<see cref="AutoPlay.Options"/>の同じ名前の値にそのまま渡す。</remarks>
    /// <param name="Pid">ゲームのプロセスID。0以下ならゲームが見つからないとみなす。</param>
    /// <param name="View">ゲームのメニューの状態を読むもの。</param>
    /// <param name="MakeSink">ゲームに入力を送るものを作る関数。Tick Busの共有メモリができた後に呼ばれる。</param>
    /// <param name="CoordRing">座標リング（弾などの座標をDLLが書く共有メモリ）を返す関数。走査の間は同じ1つを返す。1本ごとに作り直すとDLLが使っているリングを壊すため。</param>
    /// <param name="NoSkip">倍速にせず等速で再生するか。</param>
    /// <param name="NativeDir">CのDLLと注入ツールのフォルダ。nullなら<c>Paths.Default.NativeDir</c>。</param>
    public sealed record AutoParts(
        int Pid,
        IMenuView View,
        Func<IInputSink> MakeSink,
        Func<IDisposable?>? CoordRing = null,
        IMenuMemory? Mem = null,
        bool NoSkip = false,
        string? NativeDir = null,
        ISeatHost? Host = null,
        Func<int, bool>? StillAlive = null,
        Func<uint?>? Unread = null,
        bool NoDraw = false,
        int Fps = 0);

    /// <summary>1本の走査の設定。</summary>
    /// <param name="Layer0Db">前の記録や途中の記録を消すLayer 0。nullなら本体DBからだけ消す。
    /// 既定値を付けない。付けると渡し忘れたときに本物のLayer 0を開くか、Layer 0の記録だけを消し残すことになる。</param>
    /// <param name="Slot">リプレイを置くスロット。nullならリプレイが最初からスロットにあることが前提。</param>
    /// <param name="Auto">自動で再生するか。falseなら利用者が再生する。</param>
    /// <param name="Timeout">記録をあきらめるまでの秒数。</param>
    /// <param name="Speed">作業履歴に残す倍速の設定。再生の速さは変わらない。</param>
    /// <param name="Capture">再生を記録する関数。</param>
    /// <param name="Windows">被弾窓の記録。プロセスに1つを使い回す。nullなら被弾窓を記録しない。</param>
    /// <param name="Parts">自動再生に使うもの。</param>
    /// <param name="ReplayDir">ゲームのreplayフォルダ。nullなら<c>Paths.Default.GameReplayDir()</c>。</param>
    /// <param name="AttachDelaySec">ゲームにフックを注入するまで待つ秒数。nullなら設定の<c>tick_hook_attach_delay_sec</c>。</param>
    /// <param name="SpareLocks">検査で使うロックの名前。nullなら本物。
    /// 差し替えられるのは名前だけにしている。作業履歴を書く処理まで差し替えると、検査が本物の書き込みを調べられないため。</param>
    /// <param name="Out">利用者が読む出力の出力先。nullなら<see cref="Console.Out"/>。</param>
    /// <param name="Log">1行ずつのログの出力先。nullなら<c>ReplaySlots.DefaultLog</c>。</param>
    /// <param name="Path">走査に使うファイル。nullなら<see cref="ScanTargets.CurrentPath"/>と同じ選び方をする。
    /// <c>--dir</c>で選んだときに渡さないと、同じリプレイの<c>--dir</c>の外にあるファイルを使うことがある。</param>
    /// <param name="MakeParts"><paramref name="Parts"/>がnullのときに自動再生に使うものを作る関数。
    /// 作業履歴に行を作った後で呼ぶ。ゲームが終了していて作れなかったときも履歴に失敗を残すため。</param>
    /// <param name="Cancel">停止の合図。</param>
    public sealed record Options(
        string DbPath,
        long ReplayId,
        string? Layer0Db,
        int? Slot = null,
        bool Auto = false,
        double Timeout = 900.0,
        string? Speed = null,
        Func<CaptureRequest, CaptureResult>? Capture = null,
        HitWindows? Windows = null,
        AutoParts? Parts = null,
        string? ReplayDir = null,
        double? AttachDelaySec = null,
        SpareLockNames? SpareLocks = null,
        TextWriter? Out = null,
        Action<string>? Log = null,
        string? Path = null,
        Func<AutoParts>? MakeParts = null,
        CancellationToken Cancel = default);

    /// <summary>本物のロックの名前が入っていればその名前。2つとも検査用の名前ならnull。</summary>
    public static string? RealLockNameIn(SpareLockNames names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (ScanLedger.IsRealLockName(names.Writer)) return names.Writer;
        if (ScanLedger.IsRealLockName(names.Scan)) return names.Scan;
        return null;
    }

    /// <summary>リプレイを1本走査する。</summary>
    /// <exception cref="ScanSetupFailed">再生を始められない。リプレイが登録されていない、復号できていない、ファイルやreplayフォルダがない、ほかのプロセスが本体DBに書いているなど。</exception>
    public static ScanOneResult Run(Options o)
    {
        ArgumentNullException.ThrowIfNull(o);
        var log = o.Log ?? ReplaySlots.DefaultLog;
        var w = o.Out ?? Console.Out;
        var rid = o.ReplayId;

        // ロックを取る前に読み取り専用で開いて読む。リプレイがないというエラーをほかのプロセスが書いているというエラーより先に出すため
        Head head;
        using (var ro = RecordDb.OpenReadOnly(o.DbPath))
        {
            if (ro is null)
                throw new ScanSetupFailed("エラー: 本体DBを開けません: " + o.DbPath);
            head = ReadHead(ro.Connection, rid, o.Path);
        }
        var replayDir = o.ReplayDir ?? Paths.Default.GameReplayDir()
            ?? throw new ScanSetupFailed("エラー: ゲームのreplayフォルダが見つかりません。");

        var decoded = ReplayStages.Parse(head.DecodedJson);
        var stages = ReplayStages.P1Stages(decoded);
        var rule = new string('=', ScanTargets.RuleWidth);
        w.Write(rule + "\n");
        w.Write(ScanTargets.DescribeReplay(head.Row, stages.Count) + "\n");
        w.Write("ファイル: " + head.SourceFile + "\n");
        if (head.OtherPaths.Count > 0)
        {
            w.Write("同じリプレイの別の置き場所: " + Num(head.OtherPaths.Count) + "か所\n");
            foreach (var other in head.OtherPaths) w.Write("  " + other + "\n");
        }
        w.Write(rule + "\n");

        ReplaySlots.RestoreLeftoverBackups(replayDir, log);
        using var ledger = OpenLedger(o.DbPath, o.SpareLocks, log);
        var conn = ledger.Connection;

        // 被弾窓を記録するかは遊び方ごとに設定できる。再生中のゲームのメモリではネット対戦とローカルの2人対戦を区別できないので、リプレイの出どころとHiganRToolの印を渡す
        var hit = o.Windows ?? new HitWindows(null, log);
        hit.ReplaySource = head.Source;
        hit.ReplayHiganMark = head.HiganMark;

        var jobId = ledger.StartJob(o.Speed, o.Auto ? AutoJobNote : JobNote);
        var itemId = ledger.StartItem(jobId, rid, 1);

        var result = new CaptureResult();
        string? verifyStatus = null;
        var linked = false;
        SupersededPlan? plan = null;
        string? problem = null;
        // 中身が足りない今回の記録を、紐付けずに消すと決めたかどうか
        var discardedEmpty = false;
        try
        {
            try
            {
                using var occ = new SlotOccupation(replayDir, head.SourceFile, o.Slot, jobId, log);
                occ.Enter();
                var req = new CaptureRequest(
                    Conn: conn, Decoded: decoded, DecodedJson: head.DecodedJson,
                    Windows: hit, Slot: occ.Slot, Timeout: o.Timeout,
                    AttachDelaySec: o.AttachDelaySec ?? Paths.Default.TickHookAttachDelaySec,
                    // 自動再生ではPlayAutomaticallyがこの2つを入れ替える
                    Announce: !o.Auto, ShouldStop: null, Log: log);
                var capture = o.Capture ?? throw new ScanSetupFailed(
                    "捕捉の役が渡されていません。");
                if (o.Auto)
                {
                    result = PlayAutomatically(o, req, capture, log);
                }
                else
                {
                    WriteManualBanner(w, occ.Slot, o.Timeout);
                    result = capture(req);
                }
            }
            catch (Exception exc)
            {
                // 状態を例外の種類で決めるのは記録を始める前に失敗したときだけ。記録した後の例外でcapturedやtimeoutを書き換えない
                if (string.Equals(result.Status, CaptureStatus.NotRun, StringComparison.Ordinal))
                    result.Status = AutoPlay.StatusOf(exc);
                if (string.IsNullOrEmpty(result.Error))
                    result.Error = exc.GetType().Name + ": " + exc.Message;
                throw;
            }
        }
        finally
        {
            if (result.SessionId is long stoppedSid
                && string.Equals(result.Status, CaptureStatus.Interrupted, StringComparison.Ordinal))
            {
                // 停止の操作で途中になったマッチは突合も紐付けもせずに消す。
                // 消せたら作業履歴にもマッチの番号を残さない。同じ番号が後で別のマッチに使われると関係のないマッチを指してしまうため
                w.Write("\n");
                if (DiscardInterrupted(conn, stoppedSid, o.Layer0Db, w))
                    result.SessionId = null;
            }
            else if (result.SessionId is long sid)
            {
                var v = VerifySession.Run(conn, sid, decoded);
                verifyStatus = v.Status;
                w.Write("\n");
                w.Write("突合（session=" + Num(sid) + "）: " + verifyStatus + "\n");
                foreach (var line in v.Lines) w.Write(line + "\n");
                // 途中で終わった記録は突合が一致しても紐付けない。紐付けると走査済みになり、追加走査（new）の対象に戻らなくなる
                var complete = string.Equals(result.Status, CaptureStatus.Captured, StringComparison.Ordinal);
                // 前の記録を消す前に新しい記録の中身が足りているかを調べる
                problem = complete ? CaptureHealth.Problem(result, stages.Count) : null;
                var ok = string.Equals(verifyStatus, VerifySession.StatusOk, StringComparison.Ordinal) && complete;
                if (ok && problem is not null)
                {
                    // 紐付けると走査済みになって次の走査の対象から外れ、前の記録があれば消えてしまう。
                    // 紐付けないマッチを残すと履歴と統計に空の試合が出るので、今回の記録は消す
                    discardedEmpty = true;
                    w.Write("  → 中身が伴っていないので紐付けません\n");
                    if (DiscardEmpty(conn, sid, o.Layer0Db, w))
                        result.SessionId = null;
                }
                else if (ok)
                {
                    ScanLink.Link(conn, sid, rid);
                    linked = true;
                    w.Write("  → session_replaysへ紐付けました（" + ScanLink.Method + " / "
                            + ScanLink.ConfidenceText + "）\n");
                    // 消すマッチは新しい記録を紐付けた後に選ぶ。選んでから消すまでの間にほかの処理を入れない
                    plan = ScanLink.Superseded(conn, rid, sid);
                    foreach (var line in Drop(conn, plan, o.Layer0Db, rid, sid)) w.Write("  " + line + "\n");
                }
                else if (!complete)
                {
                    w.Write("  → 最後まで捕捉できていません（" + result.Status + "）。紐付けません（session=" + Num(sid)
                            + "は記録として残ります）\n");
                }
                else
                {
                    w.Write("  → 突合が通らないので紐付けません（session=" + Num(sid)
                            + "は記録として残ります）\n");
                }
                if (result.SessionId is not null)
                {
                    w.Write("\n");
                    foreach (var line in VerifySession.CaptureSummary(conn, sid)) w.Write("  " + line + "\n");
                }
            }
            ledger.EndItem(itemId, new ScanItemResult(
                // 中身が足りない記録は突合の結果を書かない。okと書くと走査済みになり、次の走査の対象に戻らなくなる
                result.Status, result.SessionId, discardedEmpty ? null : verifyStatus, result.GapCount,
                // 理由は1つだけ書く。中身が足りない理由、リプレイとの食い違い、例外の順に優先する
                discardedEmpty ? problem
                    : string.IsNullOrEmpty(result.EarlyMismatch) ? result.Error : result.EarlyMismatch,
                result.Health));
            ledger.EndJob(jobId, result.Status);
        }

        // マッチができなかったときも中身を調べて注意を出す
        if (string.Equals(result.Status, CaptureStatus.Captured, StringComparison.Ordinal))
            problem ??= CaptureHealth.Problem(result, stages.Count);
        WriteSummary(w, result, problem, jobId, itemId, rule);
        var exitCode = !string.Equals(result.Status, CaptureStatus.Captured, StringComparison.Ordinal)
            ? 1
            : string.Equals(verifyStatus, VerifySession.StatusOk, StringComparison.Ordinal) ? 0 : 2;
        return new ScanOneResult(exitCode, jobId, itemId, result, verifyStatus, linked, plan, problem);
    }

    // ロック

    /// <summary>本体DBに書くロックを取る。返したものを<c>Dispose</c>するまでほかのプロセスは本体DBに書けない。</summary>
    /// <remarks>
    /// 一括走査が1本目の前に呼ぶ（理由は<see cref="ScanBatch.Options"/>のExclusive）。持ったまま<see cref="Run"/>を呼んでよい。同じプロセスの2回目からはロックを取り直さない。
    /// ロックは取ったスレッドでしか解放できないので、<c>Dispose</c>は同じスレッドで呼ぶ。
    /// </remarks>
    /// <param name="spareLocks">検査で使うロックの名前。nullなら本物。</param>
    /// <exception cref="ScanSetupFailed">ほかのプロセスが本体DBに書いている。</exception>
    public static IDisposable AcquireExclusive(string dbPath, SpareLockNames? spareLocks = null,
                                               Action<string>? log = null) =>
        OpenLedger(dbPath, spareLocks, log ?? ReplaySlots.DefaultLog);

    /// <summary>修復のコピーを走査し終えたリプレイについて、元のリプレイの走査の記録を消す。</summary>
    /// <remarks>
    /// 元とコピーは同じ試合なので、両方の記録があると統計で二重に数えてしまう。対象は<see cref="ScanTargets.SupersededScannedOriginals"/>が選ぶ。
    /// 消すのは走査で作ったマッチ（Layer 0の分も）と作業履歴だけ。元のリプレイの登録・置き場所・印と実プレイの記録は残す。
    /// 元に戻せない操作なので走査の前のバックアップを取った後に呼ぶ。消したときは件数を必ず出す。
    /// </remarks>
    /// <param name="layer0Path">走査が書き込むLayer 0。nullならLayer 0からは消さない。</param>
    /// <param name="spareLocks">検査で使うロックの名前。nullなら本物。</param>
    /// <returns>走査の記録を消した元のリプレイの本数。0なら何も出さない。</returns>
    /// <exception cref="ScanSetupFailed">ほかのプロセスが本体DBに書いている。</exception>
    public static int ClearSupersededOriginals(TextWriter w, string dbPath, string? layer0Path,
                                               Action<string>? log = null, SpareLockNames? spareLocks = null)
    {
        ArgumentNullException.ThrowIfNull(w);
        var say = log ?? ReplaySlots.DefaultLog;
        using var ledger = OpenLedger(dbPath, spareLocks, say);
        var originals = ScanTargets.SupersededScannedOriginals(ledger.Connection);
        if (originals.Count == 0) return 0;
        var result = ReplayDelete.RunScanOnly(ledger.Connection, originals, layer0Path, say);
        w.Write("修復のコピーがある元の走査の記録を消しました: 元のリプレイ" + originals.Count
                + "本 / マッチ" + result.ScanSessions.Deleted.Count
                + "本 / Layer 0の" + result.ScanSessions.Layer0Rows
                + "行 / 作業履歴" + result.ScanItemRows + "件" + Lf);
        return originals.Count;
    }

    /// <summary>前の走査が残した紐付けのない古いマッチを消し、途中で終わったマッチの紐付けを外す。</summary>
    /// <remarks>
    /// 消す条件は<see cref="ScanOrphanSweep"/>が決める。紐付けを外したリプレイは次の走査でまた対象になる。
    /// 元に戻せない操作なので、一括走査がバックアップを取った後で1本目の前に1回だけ呼ぶ。
    /// 0本でも結果を1行出す。実行されなかったのと見分けるため。
    /// </remarks>
    /// <param name="layer0Path">走査が書き込むLayer 0。nullならLayer 0からは消さない。</param>
    /// <param name="spareLocks">検査で使うロックの名前。nullなら本物。</param>
    /// <returns>消したマッチと外した紐付けの数。</returns>
    /// <exception cref="ScanSetupFailed">ほかのプロセスが本体DBに書いている。</exception>
    public static ScanOrphanSweep.Result SweepScanOrphans(TextWriter w, string dbPath, string? layer0Path,
                                                          Action<string>? log = null,
                                                          SpareLockNames? spareLocks = null)
    {
        ArgumentNullException.ThrowIfNull(w);
        var say = log ?? ReplaySlots.DefaultLog;
        using var ledger = OpenLedger(dbPath, spareLocks, say);
        var plan = ScanOrphanSweep.MakePlan(ledger.Connection);
        var result = ScanOrphanSweep.Run(ledger.Connection, plan, layer0Path, say);
        w.Write(ScanOrphanSweep.Describe(result) + Lf);
        return result;
    }

    /// <summary>走査中か。走査に使っているスロットのリプレイを登録しないように調べる。</summary>
    public static bool ScanIsActive() => ScanLedger.ScanIsActive();

    /// <summary>ほかのプロセスが本体DBに書いていそうか。ロックは取らない。</summary>
    /// <remarks>
    /// ロックを取るのは時間のかかるLayer 0のバックアップの後になる。そこで取れずにバックアップが無駄になるのを減らすため、バックアップの前に調べる。
    /// falseでもロックを取るまでの間にほかのプロセスが書き始めることがある。確実に分かるのは<see cref="AcquireExclusive"/>でロックを取ったとき。
    /// </remarks>
    public static bool WriterLockLooksBusy() => ScanLedger.WriterIsBusy();

    /// <summary><see cref="WriterLockLooksBusy"/>がtrueのときに利用者へ出す文。</summary>
    public static string WriterBusyReason => ScanLedger.WriterBusyReason;

    /// <summary>本体DBに書くロックを取って作業履歴を開く。取れなければ例外を投げる。</summary>
    private static ScanLedger OpenLedger(string dbPath, SpareLockNames? spareLocks,
                                         Action<string> log) =>
        (spareLocks is { } spare
            ? ScanLedger.OpenWithSpareLocks(dbPath, spare.Writer, spare.Scan, log)
            : ScanLedger.Open(dbPath, log))
        ?? throw new ScanSetupFailed(
            "エラー: 別のプロセスが同じDBへマッチを書いています。" + Lf
            + "       GUIの「監視」をOFFにするか、走査を止めてから実行してください。" + Lf
            + "       （走査と通常の監視は同時に動かせません）");

    // 単独のコマンド

    /// <summary>スロットに残った前回の走査の跡を片付けて元のリプレイを戻す（<c>--restore-slots</c>）。</summary>
    /// <param name="replayDir">ゲームのreplayフォルダ。nullなら<c>Paths.Default.GameReplayDir()</c>。</param>
    /// <returns>終了コード。常に0。</returns>
    /// <exception cref="ScanSetupFailed">replayフォルダが見つからない。</exception>
    public static int RestoreSlots(TextWriter w, string? replayDir = null, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(w);
        var dir = replayDir ?? Paths.Default.GameReplayDir()
            ?? throw new ScanSetupFailed("エラー: ゲームのreplayフォルダが見つかりません。");
        var sweep = ReplaySlots.RestoreLeftoverBackups(dir, log);
        w.Write("復元: " + Num(sweep.Restored) + "件（" + dir + "）\n");
        return 0;
    }

    /// <summary>既にあるマッチとリプレイの内容を比べる（<c>--verify</c>）。本体DBは変更しない。</summary>
    /// <remarks>復号できていないリプレイもエラーにせず、面が0本のリプレイとして比べる。</remarks>
    /// <returns>終了コード。0 = 一致、1 = 不一致。</returns>
    /// <exception cref="ScanSetupFailed">リプレイが登録されていない。</exception>
    public static int Verify(TextWriter w, SqliteConnection conn, long replayId, long sessionId)
    {
        ArgumentNullException.ThrowIfNull(w);
        var (row, _status, _source) = ReadRow(conn, replayId);
        var decoded = ReplayStages.Parse(row.DecodedJson);
        var v = VerifySession.Run(conn, sessionId, decoded);
        w.Write(ScanTargets.DescribeReplay(row, ReplayStages.P1Stages(decoded).Count) + "\n");
        w.Write("session=" + Num(sessionId) + "との突合: " + v.Status + "\n");
        foreach (var line in v.Lines) w.Write(line + "\n");
        w.Write("\n");
        foreach (var line in VerifySession.CaptureSummary(conn, sessionId)) w.Write("  " + line + "\n");
        return string.Equals(v.Status, VerifySession.StatusOk, StringComparison.Ordinal) ? 0 : 1;
    }

    // 自動再生

    /// <summary>ゲームのメニューを操作して再生を始め、終わるまで記録する。手順は<see cref="AutoPlay"/>にある。</summary>
    private static CaptureResult PlayAutomatically(Options o, CaptureRequest req,
                                                   Func<CaptureRequest, CaptureResult> capture,
                                                   Action<string> log)
    {
        var parts = o.Parts ?? o.MakeParts?.Invoke() ?? throw new ScanSetupFailed(
            "エラー: --auto にはpidとメニューの読み書きが要ります。");
        return AutoPlay.Run(new AutoPlay.Options(
            Slot: req.Slot,
            Pid: parts.Pid,
            View: parts.View,
            MakeSink: parts.MakeSink,
            Capture: stop => capture(req with { Announce = false, ShouldStop = stop }),
            CoordRing: parts.CoordRing,
            Mem: parts.Mem,
            DecodedJson: req.DecodedJson,
            NoSkip: parts.NoSkip,
            NativeDir: parts.NativeDir,
            Host: parts.Host,
            StillAlive: parts.StillAlive,
            Unread: parts.Unread,
            NoDraw: parts.NoDraw,
            Fps: parts.Fps,
            Log: log,
            Cancel: o.Cancel));
    }

    // 出力

    /// <summary>同じリプレイの前の記録を消す。推測で紐付いていて同じ試合か分からないマッチは消さずに紐付けだけを外す。</summary>
    /// <remarks>
    /// どれを消すかは<see cref="ScanLink.Superseded"/>が決める。新しい記録を紐付けた後に呼ぶ。
    /// 消せなかったときは例外にせず、返す行で知らせる。例外にすると<see cref="Run"/>のfinallyが途中で終わり、作業履歴がrunningのまま残るため。
    /// </remarks>
    /// <param name="layer0Db">Layer 0のパス。nullなら本体DBからだけ消す。</param>
    /// <param name="replayId">いま走査したリプレイ。</param>
    /// <param name="keepSessionId">いま記録したマッチ。</param>
    /// <returns>利用者に出す行。検査が文字を比べる。</returns>
    public static IReadOnlyList<string> Drop(SqliteConnection conn, SupersededPlan plan,
                                             string? layer0Db, long replayId, long keepSessionId)
    {
        ArgumentNullException.ThrowIfNull(conn);
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Empty) return [];
        var lines = new List<string>();
        if (plan.Unlink.Count > 0)
        {
            ScanLink.Detach(conn, replayId, plan.Unlink);
            lines.Add(ScanLink.UnlinkedLine(plan.Unlink));
        }
        // ほかのリプレイにも紐付いていて残したマッチは、消すマッチがないときだけ知らせる
        if (plan.KeptOnly) lines.Add(ScanLink.KeptLine(plan.Keep));
        if (plan.Delete.Count == 0) return lines;
        ScanLink.CarryNetPlay(conn, plan.Delete, keepSessionId);
        // 削除のログは消せなかったときの理由にだけ使う
        var notes = new List<string>();
        var done = SessionDelete.Run(conn, plan.Delete, layer0Db, notes.Add);
        if (done.Deleted.Count == 0)
        {
            lines.Add("古いマッチ" + ScanLink.PyList(plan.Delete) + "を消せませんでした（"
                      + (notes.Count > 0 ? string.Join("; ", notes) : "理由不明") + "）");
            return lines;
        }
        lines.Add("古いマッチを消しました: " + ScanLink.JoinSorted(done.Deleted)
                  + "（同じリプレイの走査で置き換え）");
        return lines;
    }

    /// <summary>中身が足りず紐付けなかった今回のマッチを本体DBとLayer 0から消す。</summary>
    /// <remarks>消せなくても例外を外へ出さない。理由は<see cref="DiscardInterrupted"/>と同じ。</remarks>
    /// <returns>消せたかどうか。</returns>
    private static bool DiscardEmpty(SqliteConnection conn, long sessionId, string? layer0Db, TextWriter w)
    {
        var notes = new List<string>();
        if (InterruptedMatch.TryDiscard(conn, sessionId, layer0Db, notes))
        {
            w.Write("  今回の記録は消しました（session=" + Num(sessionId) + "）\n");
            return true;
        }
        w.Write("  警告: 今回の記録（session=" + Num(sessionId) + "）を消せませんでした（"
                + string.Join("; ", notes) + "）。履歴で確認してください\n");
        return false;
    }

    /// <summary>停止の操作で途中になったマッチを本体DBとLayer 0から消す。</summary>
    /// <remarks>
    /// 監視と違い、完了したラウンドがあっても消す。リプレイはもう一度走査できるため。
    /// 消せなくても例外を外へ出さず警告を出す。例外を出すと<see cref="Run"/>のfinallyが途中で終わり、作業履歴がrunningのまま残るため。
    /// </remarks>
    /// <returns>消せたかどうか。</returns>
    private static bool DiscardInterrupted(SqliteConnection conn, long sessionId, string? layer0Db,
                                           TextWriter w)
    {
        var notes = new List<string>();
        if (InterruptedMatch.TryDiscard(conn, sessionId, layer0Db, notes))
        {
            w.Write("中断した1本の記録を消しました（session=" + Num(sessionId)
                    + "。本体DBのマッチとLayer 0のこのマッチの分）。\n");
            return true;
        }
        w.Write("警告: 中断した1本の記録（session=" + Num(sessionId) + "）を消せませんでした（"
                + string.Join("; ", notes) + "）。マッチが残っています。\n");
        return false;
    }

    /// <summary>手動で再生する手順を出す。</summary>
    private static void WriteManualBanner(TextWriter w, int slot, double timeout)
    {
        w.Write("\n");
        w.Write(ManualHead + "\n");
        w.Write("  1. ゲームのタイトルでREPLAYを選ぶ\n");
        w.Write("  2. スロット" + Pad2(slot) + "を選んで再生を開始する\n");
        w.Write("  3. 再生が終わってリザルト／タイトルへ戻るまで待つ\n");
        w.Write("  （" + ScanTargets.F(timeout, 0)
                + "秒でタイムアウト。Ctrl+Cで中止してもスロットは元に戻ります）\n");
        w.Write(ManualTail + "\n");
        w.Write("\n");
    }

    /// <summary>1本の走査の要約を出す。</summary>
    /// <remarks>「最小余裕」は読み取りがあと何tick遅れると被弾窓が欠けていたかを表す。欠けがなかった走査でもどれだけ余裕があったかが分かる。</remarks>
    private static void WriteSummary(TextWriter w, CaptureResult result, string? problem,
                                     long jobId, long itemId, string rule)
    {
        var h = result.Health;
        var v = SummaryHealth.Select(k => h.TryGetValue(k, out var x) && x is long n
                                          ? n.ToString(CultureInfo.InvariantCulture)
                                          : Dash).ToArray();
        w.Write("\n");
        w.Write(rule + "\n");
        w.Write("結果: " + result.Status + " / 取得経路=" + (result.SourceKind ?? "None")
                + " / 欠落=" + Num(result.GapCount) + "件\n");
        w.Write("記録: Layer 0 " + v[0] + "tick / " + v[1] + "セグメント・被弾窓" + v[2] + "本"
                + "（起点" + v[3] + "件・うちクイック" + v[4] + "件 / 座標リング" + v[5]
                + "tick / 最小余裕" + v[6] + "tick）\n");
        if (problem is not null)
            w.Write("注意: capturedですが中身が伴っていません → " + problem + "\n");
        w.Write("所要時間: " + ScanTargets.F(result.Elapsed, 1) + "秒（検証基準6のバッチ見積根拠）\n");
        w.Write("job_id=" + Num(jobId) + " item_id=" + Num(itemId) + "\n");
        w.Write(rule + "\n");
    }


    /// <summary>走査の前に本体DBから読んだリプレイの情報。</summary>
    /// <param name="Source">リプレイの出どころ（<c>replays.source</c>）。</param>
    /// <param name="SourceFile">走査に使うファイル。</param>
    /// <param name="OtherPaths">同じリプレイのほかの置き場所。</param>
    /// <param name="HiganMark">HiganRToolのネット対戦の印（<c>replay_marks.status = 'net'</c>）があるか。HiganRToolのリプレイは<paramref name="Source"/>がGameになるので、ネット対戦かどうかはこの印で判定する。</param>
    private sealed record Head(ReplayRow Row, string? Source, string? DecodedJson, string SourceFile,
                               IReadOnlyList<string> OtherPaths, bool HiganMark);

    /// <summary>走査するリプレイの情報を読む。走査できないリプレイなら例外を投げる。</summary>
    /// <param name="path">走査に使うファイル（<see cref="Options.Path"/>）。nullなら実在する最初のファイルを使う。</param>
    private static Head ReadHead(SqliteConnection conn, long replayId, string? path)
    {
        var (row, status, source) = ReadRow(conn, replayId);
        if (!string.Equals(status, ScanTargets.DecodedStatus, StringComparison.Ordinal))
        {
            throw new ScanSetupFailed(
                "エラー: replay_id=" + Num(replayId) + "はデコードされていません "
                + "（decode_status=" + (status ?? "None") + "）。突合できないため走査しません。");
        }
        var all = ScanTargets.ExistingPaths(conn, replayId);
        var resolved = path ?? (all.Count > 0 ? all[0] : null)
            ?? throw new ScanSetupFailed(
                "エラー: replay_id=" + Num(replayId) + "の実ファイルが見つかりません。");
        var others = all.Where(p => !string.Equals(p, resolved, StringComparison.Ordinal)).ToList();
        return new Head(row, source, row.DecodedJson, resolved, others, ReplayMarkNet.IsMarked(conn, replayId));
    }

    /// <summary><c>replays</c>の1行を読む。行がなければ例外を投げる。</summary>
    private static (ReplayRow Row, string? Status, string? Source) ReadRow(
        SqliteConnection conn, long replayId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT " + Cols.Replays.Mode + "," + Cols.Replays.Difficulty + ","
                        + Cols.Replays.P1Char + ","
                        + Cols.Replays.DecodeStatus + "," + Cols.Replays.DecodedJson + ","
                        + Cols.Replays.Source + ","
                        + Cols.Replays.OwnerSide + "," + Cols.Replays.OwnOverride
                        + " FROM " + Cols.Replays.Table + " WHERE " + Cols.Replays.ReplayId + "=$0";
        cmd.Parameters.AddWithValue("$0", replayId);
        using var r = cmd.ExecuteReader();
        if (!r.Read())
            throw new ScanSetupFailed("エラー: replay_id=" + Num(replayId) + "がありません。");
        var row = new ReplayRow(
            replayId,
            r.IsDBNull(0) ? null : r.GetInt64(0),
            r.IsDBNull(1) ? null : r.GetInt64(1),
            r.IsDBNull(2) ? null : r.GetInt64(2),
            ScanTargets.OwnFlag(r.IsDBNull(7) ? null : r.GetInt64(7), r.IsDBNull(6) ? null : r.GetInt64(6)),
            r.IsDBNull(4) ? null : r.GetString(4));
        return (row, r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(5) ? null : r.GetString(5));
    }

    /// <summary>値がないときに出す文字。</summary>
    private const string Dash = "—";

    private static string Pad2(int v) => v.ToString("00", CultureInfo.InvariantCulture);
}
