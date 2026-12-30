using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Data.Sqlite;
using TH09.Record;

using IOPath = System.IO.Path;
using static TH09.Drive.DriveText;

namespace TH09.Drive;

/// <summary>走査が終わったときの本数と止まった理由。Layer 0を入れ替えてよいかを決めるために使う。</summary>
/// <remarks>1本は中身が空・成功・突合ずれ・失敗のどれか1つに数える。分け方と調べる順は<see cref="ScanBatch.Run"/>と同じ。</remarks>
/// <param name="StoppedBy">最後まで走らなかった理由（中断・時間の上限・連続した失敗など）。最後まで走ったならnull。</param>
public sealed record ScanOutcome(int Ok, int Mismatch, int Empty, int Failed,
                                 int Ran, int Total, string? StoppedBy)
{
    /// <summary>走査を始める前に止まったときと、例外で終わったときの結果。</summary>
    /// <remarks>止まった理由が入っているのでLayer 0は入れ替わらない。例外の前に何本か記録できていても入れ替えず、新しいLayer 0のファイルを残して利用者が決められるようにする。</remarks>
    public static ScanOutcome NotRun { get; } =
        new(0, 0, 0, 0, 0, 0, "走り切れませんでした（走り出す前に止まったか、例外で抜けたか）");

    /// <summary>新しいLayer 0に記録が入った本数。</summary>
    /// <remarks>突合ずれも記録は入っているので数える。中身が空の回は捕捉が成功で終わっていても数えない。</remarks>
    public int Recorded => Ok + Mismatch;

    /// <summary>利用者に見せる1行。</summary>
    public string Summary =>
        "対象" + N(Total) + "本 ／ 走った" + N(Ran) + "本 ／ 記録" + N(Recorded)
        + "本（成功" + N(Ok) + " ＋ 突合ずれ" + N(Mismatch) + "）／ 中身が空" + N(Empty)
        + "本 ／ 失敗" + N(Failed) + "本";

    /// <summary>1本だけの走査（<c>--single</c> / <c>--auto</c>）の結果から作る。</summary>
    /// <param name="exitCode">0 = 成功、2 = 突合ずれ、それ以外 = 失敗。</param>
    /// <param name="problem">中身が空だった理由。空でなければnull。理由があれば<paramref name="exitCode"/>が0でも中身が空に数える。</param>
    public static ScanOutcome FromOne(int exitCode, string? problem)
    {
        if (!string.IsNullOrEmpty(problem)) return new(0, 0, 1, 0, 1, 1, null);
        if (exitCode == 0) return new(1, 0, 0, 0, 1, 1, null);
        if (exitCode == 2) return new(0, 1, 0, 0, 1, 1, null);
        return new(0, 0, 0, 1, 1, 1, null);
    }

    /// <summary>一括の走査（<c>--batch</c>）の結果から作る。</summary>
    public static ScanOutcome FromBatch(ScanBatchResult r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(r.Ok, r.Mismatch, r.Empty, r.Failed, r.Ran, r.Total, r.StoppedBy);
    }

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>走査を始める前に決める、書き込み先と終わった後の入れ替えの予定。</summary>
/// <param name="Live">今のLayer 0（<see cref="Paths.Layer0Db"/>）。<paramref name="Appending"/>でなければ走査の間は何も書かない。</param>
/// <param name="Destination">走査が書くLayer 0。新しく作るときは<see cref="Layer0Swap.Scanning"/>の名前、書き足すときは<paramref name="Live"/>と同じ。</param>
/// <param name="Stamp">ファイル名に付ける日時。バックアップと同じ書式（<see cref="ScanBackup.StampFormat"/>）。</param>
/// <param name="BackupRequested">この走査でバックアップを取る指定か。</param>
/// <param name="Backup">この走査で取ったバックアップ。取らなかったならnull。</param>
/// <param name="DropRetired">入れ替えた後に古いLayer 0を消すか。falseなら名前を変えて残す。</param>
/// <param name="Emptying">「空にして走査」か。falseなら入れ替えない。</param>
/// <param name="Appending">既にあるLayer 0に書き足すか。trueなら入れ替えるものがない。書き足すには<c>writer_stamp</c>の印が必要（<see cref="Layer0StampCommand"/>）。</param>
/// <param name="MainLive">Layer 0と一緒に入れ替える今の本体DB。入れ替えないならnull。</param>
/// <param name="MainDestination">走査が書いた新しい本体DB。<paramref name="MainLive"/>と必ず両方を渡す。片方だけだと<see cref="CaptureParts.PrepareLayer0"/>が例外を出す。</param>
/// <param name="BackupTakenBefore">
/// この走査の前にバックアップを取り終えているか。reset-allは本体DBを空にする前に取るのでtrueになる。
/// trueなら「バックアップを取らずに古いLayer 0を消す」という警告を出さない。
/// このとき<paramref name="BackupRequested"/>はfalseのままにする。trueにすると<see cref="Layer0Swap.BackupUnusable"/>が<paramref name="Backup"/>を見つけられず、入れ替えを止めてしまう。
/// </param>
public sealed record Layer0Ready(string Live, string Destination, string Stamp,
                                 bool BackupRequested, BackupPlan? Backup, bool DropRetired,
                                 bool Emptying, bool Appending = false,
                                 string? MainLive = null, string? MainDestination = null,
                                 bool BackupTakenBefore = false)
{
    public bool SwapsMainDb => MainLive is not null && MainDestination is not null;

    /// <summary>この走査で取ったバックアップのフォルダ。取らなかったならnull。</summary>
    public string? BackupRoot => Backup?.Root;
}

/// <summary>入れ替えの結果。</summary>
/// <param name="Blocked">入れ替えなかった理由。入れ替えたならnull。</param>
/// <param name="Retired">名前を変えて残した古いLayer 0のパス。古いLayer 0がなかったならnull。</param>
/// <param name="Sidecars">Layer 0と一緒に名前を変えた<c>-wal</c>と<c>-shm</c>の数。</param>
/// <param name="Dropped">消した古いLayer 0のパス。消していなければnull。</param>
/// <param name="MainSwapped">本体DBも入れ替えたか。Layer 0だけや本体DBだけが入れ替わることはない。</param>
/// <param name="MainRetired">名前を変えて残した古い本体DBのパス。なければnull。</param>
/// <param name="MainDropped">消した古い本体DBのパス。消していなければnull。</param>
public sealed record Layer0SwapResult(bool Swapped, string? Blocked, string? Retired,
                                      int Sidecars, string? Dropped,
                                      bool MainSwapped = false, string? MainRetired = null,
                                      string? MainDropped = null);

/// <summary>「空にして走査」で作った新しいLayer 0を、走査が終わった後に今のLayer 0と入れ替える。</summary>
/// <remarks>
/// 走査が失敗しても今までの記録を失わないように次の順で行う。
/// 1. バックアップを取る（<see cref="ScanBackup.Run"/>。<c>--no-backup</c>なら取らない）
/// 2. 別の名前（<see cref="Scanning"/>）で新しいLayer 0を作って走査の結果を書く。今のLayer 0には触らない
/// 3. 走査が最後まで走ったら今のLayer 0の名前を変えて残し、新しいLayer 0を元の名前にする（<see cref="Finish"/>）
/// 4. 途中で止まったか1本も記録できなければ入れ替えない（<see cref="Blocked"/>）
/// 走査の前に今のLayer 0を動かしてはいけない。捕捉が失敗すると空のLayer 0だけが残る。次の走査がその空のLayer 0をバックアップし、中身のある前のバックアップを消してしまう。
/// ファイルの名前を変える順番は<see cref="SwapJournal"/>に書いてから始める。途中で失敗したら逆の順に戻し、新旧が混ざらないようにする。
/// 入れ替えはファイルの名前を変えるだけで、DBに書き込まずゲームにも触らない。
/// </remarks>
[SupportedOSPlatform("windows")]
public static class Layer0Swap
{
    /// <summary>古いLayer 0に付ける名前の一部（<c>&lt;元の名前&gt;.retired_&lt;日時&gt;&lt;拡張子&gt;</c>）。日時は同じ走査のバックアップのフォルダと同じになる。</summary>
    public const string RetiredMark = ".retired_";

    /// <summary>走査が書いている新しいLayer 0に付ける名前の一部（<c>&lt;元の名前&gt;.scanning_&lt;日時&gt;&lt;拡張子&gt;</c>）。</summary>
    public const string ScanningMark = ".scanning_";

    /// <summary>SQLiteがDBと同じフォルダに作るファイルの名前の末尾。DBと一緒に名前を変える。</summary>
    /// <remarks>残すと、入れ替えた後のDBを開いたときに別のDBの<c>-wal</c>が読み込まれ、古い中身に戻る。</remarks>
    public static readonly string[] SidecarSuffixes = ["-wal", "-shm"];

    /// <summary>入れ替えた後に古いLayer 0を消す引数。</summary>
    /// <remarks>バックアップを取らない<c>--no-backup</c>とは別の指定。</remarks>
    public const string DropOldFlag = "--drop-old-layer0";

    /// <summary>「空にして走査」ではないので入れ替えないときの文。失敗ではないが、入れ替えなかったことが分かるように必ず出す。</summary>
    public const string NotEmptying =
        "この走り方はLayer 0を入れ替えません（入れ替えるのは「空にして走査」を選んだときだけです）";

    /// <summary>今のLayer 0に書き足したので入れ替えるものがないときの文。</summary>
    public const string NotSwappingAppend =
        "この回は追記なので、入れ替えるものがありません（走査は最初から本来の名前へ書いています）";

    /// <summary>バックアップを取らず、古いLayer 0も消す指定のときの警告。走査の前と入れ替えの直前に出す。</summary>
    public const string NoBackupAndDropWarning =
        "注意: バックアップを取らない指定と、退けた古いLayer 0を消す指定が同時に指定されています。"
        + "走査が最後まで行って入れ替えた時点で、これまでの走査記録は戻せなくなります。";

    // 名前

    /// <summary>走査が書く新しいLayer 0のパス。</summary>
    public static string Scanning(string layer0Db, string stamp) =>
        Beside(layer0Db, ScanningMark, stamp);

    /// <summary>入れ替えた後に古いLayer 0を残すパス。</summary>
    public static string Retired(string layer0Db, string stamp) =>
        Beside(layer0Db, RetiredMark, stamp);

    // 判定

    /// <summary>入れ替えてはいけない理由を返す。入れ替えてよければnull。</summary>
    /// <remarks>
    /// 上から順に調べ、最初に当てはまった理由を返す。
    /// 1. 今のLayer 0に書き足した（<see cref="Layer0Ready.Appending"/>）
    /// 2. 「空にして走査」ではない（<see cref="Layer0Ready.Emptying"/>）
    /// 3. 走査が最後まで走っていない
    /// 4. 1本も記録できていない
    /// 5. 新しいLayer 0か本体DBのファイルがない
    /// 6. バックアップを取る指定なのに、使えるバックアップがない（<see cref="BackupUnusable"/>）
    /// 7. 前の入れ替えの記録が残っている（<see cref="SwapJournal"/>）
    /// 8. 古いDBに付ける名前のファイルが既にある
    /// 9. 入れ替えるファイルをほかのプロセスかアプリ本体が開いている
    /// 5と8と9は名前を変え始めてから失敗しないように先に調べる。
    /// 本体DBも入れ替えるときは本体DBも同じように調べる。どちらかが当てはまれば両方とも入れ替えない。
    /// </remarks>
    public static string? Blocked(Layer0Ready ready, ScanOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(ready);
        ArgumentNullException.ThrowIfNull(outcome);
        // 書き足した回はLiveとDestinationが同じファイル。入れ替えに進むとLiveの名前を変えた後にDestinationがなくなるので最初に調べる
        if (ready.Appending) return NotSwappingAppend;
        if (!ready.Emptying) return NotEmptying;
        if (outcome.StoppedBy is { } stopped)
            return ScanProgressLines.SwapNotFinishedPrefix + "（" + stopped + "）";
        if (outcome.Recorded <= 0)
            return ScanProgressLines.SwapNoRecordsPrefix + "（" + outcome.Summary + "）";
        if (!File.Exists(ready.Destination))
            return "今回の走査のLayer 0が作成されていません: " + ready.Destination;
        if (ready.SwapsMainDb && !File.Exists(ready.MainDestination!))
            return "今回の走査の本体DBが作成されていません: " + ready.MainDestination;
        if (BackupUnusable(ready) is { } why)
            return why;
        // 記録のファイルは1つだけなので残っている間は次の入れ替えの記録を書けない
        if (SwapJournal.Pending(ready.Live))
            return ScanProgressLines.SwapPendingPrefix + SwapJournal.PathFor(ready.Live);
        if (Occupied(ready) is { } taken)
            return "退ける先の名前が既にふさがっています: " + taken;
        if (StillOpen(ready) is { } held)
            return ScanProgressLines.SwapHeldPrefix + held;
        return null;
    }

    /// <summary>取った直後のバックアップが完成していない理由を返す。完成していればnull。</summary>
    /// <remarks>
    /// 最後に書かれる目録（<see cref="ScanBackup.ManifestName"/>）があることと、予定した全部のファイルが同じ大きさで入っていることを調べる。例外が出なかっただけでは取れたとみなさない。
    /// 元のリプレイが今はないときは飛ばす。前のバックアップの中のファイルが登録されていると、<see cref="ScanBackup.Run"/>が前のバックアップを消したときに元もなくなるため。
    /// Layer 0と本体DBがなくなっていれば完成していないとみなす。
    /// 走査の後は本体DBとリプレイが変わるので入れ替えの直前には使えない。そのときは<see cref="BackupUnusable"/>を使う。
    /// </remarks>
    public static string? BackupIncomplete(BackupPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var manifest = IOPath.Combine(plan.Root, ScanBackup.ManifestName);
        if (!File.Exists(manifest)) return "目印がありません: " + manifest;
        foreach (var s in plan.Sources)
        {
            var isLiveDatabase = s.Label == ScanBackup.Layer0Label || s.Label == ScanBackup.MainDbLabel;
            foreach (var file in s.Files)
            {
                if (!isLiveDatabase && ScanBackup.SourceGone(file)) continue;
                var copy = ScanBackup.CopyPathOf(s, file);
                if (!File.Exists(copy)) return "バックアップに入っていません: " + file;
                // 元のDBは-walの分も含めた大きさで比べる。-walが残っていると.dbのファイルだけではバックアップより小さい
                long originalBytes;
                try
                {
                    originalBytes = TH09.Record.RecordDb.DatabaseBytes(file);
                }
                catch (FileNotFoundException)
                {
                    return "元が消えました（走っている間に消えた可能性）: " + file;
                }
                if (new FileInfo(copy).Length != originalBytes)
                    return "大きさが違います: " + file;
            }
        }
        return null;
    }

    /// <summary>入れ替えの直前に、バックアップが今も使えるかを調べて使えない理由を返す。使えるときとバックアップを取らない指定のときはnull。</summary>
    /// <remarks>
    /// 目録があることと、バックアップの中のLayer 0が今のLayer 0と同じ大きさであることを調べる。
    /// 走査の間に今のLayer 0は変わらないので大きさが違えばどちらかが書き換わっている。
    /// </remarks>
    public static string? BackupUnusable(Layer0Ready ready)
    {
        ArgumentNullException.ThrowIfNull(ready);
        if (!ready.BackupRequested) return null;
        if (ready.Backup is not { } plan)
            return "バックアップを取る指定でしたが、バックアップが1つも作られていません";
        var manifest = IOPath.Combine(plan.Root, ScanBackup.ManifestName);
        if (!File.Exists(manifest))
            return "バックアップの目印がありません（走っている間に消えた可能性）: " + manifest;
        // 初めての走査で今のLayer 0がなければバックアップするものもない
        if (!File.Exists(ready.Live)) return null;
        var copy = IOPath.Combine(plan.Root, ScanBackup.Layer0Dir,
                                  IOPath.GetFileName(ready.Live));
        if (!File.Exists(copy))
            return "バックアップの中にLayer 0がありません: " + copy;
        var was = new FileInfo(copy).Length;
        // 今のLayer 0は-walの分も含めた大きさで比べる（RecordDb.DatabaseBytes）
        var now = TH09.Record.RecordDb.DatabaseBytes(ready.Live);
        if (was != now)
        {
            return "バックアップの中のLayer 0の大きさが、いまのLayer 0と違います（バックアップ"
                   + ScanBackup.Size(was) + " ／ いま" + ScanBackup.Size(now) + "）";
        }
        return null;
    }

    // 実行

    /// <summary>走査の後の処理をまとめて行う。</summary>
    /// <remarks>
    /// 1. <see cref="Finish"/>で入れ替える
    /// 2. <paramref name="afterSwap"/>を呼ぶ（Layer 1の作り直しなど）
    /// 3. 入れ替えなかったら記録が0本の新しいファイルを消し、アプリ本体が読む行を出す
    /// </remarks>
    public static Layer0SwapResult Settle(TextWriter w, Layer0Ready ready, ScanOutcome outcome,
                                          Action<Layer0Ready, ScanOutcome, Layer0SwapResult>? afterSwap)
    {
        var swap = Finish(w, ready, outcome);
        try
        {
            afterSwap?.Invoke(ready, outcome, swap);
        }
        finally
        {
            // afterSwapが例外を出してもアプリ本体が読む行は出す
            ReportNotReflected(w, ready, outcome, swap);
        }
        return swap;
    }

    /// <summary>入れ替えてよければ入れ替え、結果を出力する。入れ替えなくても理由を出力する。</summary>
    /// <remarks>
    /// 名前の変更が途中で失敗したら元に戻し、例外を出さずに入れ替えなかった結果を返す。
    /// 古いDBを消すのは指定があるときだけで、すべての入れ替えが終わった後に行う。
    /// </remarks>
    public static Layer0SwapResult Finish(TextWriter w, Layer0Ready ready, ScanOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(ready);
        ArgumentNullException.ThrowIfNull(outcome);
        var blocked = Blocked(ready, outcome);
        if (blocked is null && ready.SwapsMainDb) blocked = CarryPlayerGroups(ready);
        Describe(w, ready, outcome, blocked);
        if (blocked is not null)
        {
            // 新しいDBのファイルはそのまま残す。記録が0本なら後でReportNotReflectedが消す
            return new Layer0SwapResult(false, blocked, null, 0, null);
        }

        // 名前を変える順番: Layer 0の古い方 → 新しい方 → 本体DBの古い方 → 新しい方
        var moves = new List<SwapJournal.Move>();
        PlanPair(moves, ready.Live, ready.Destination, ready.Stamp);
        if (ready.SwapsMainDb) PlanPair(moves, ready.MainLive!, ready.MainDestination!, ready.Stamp);
        if (MoveAll(w, SwapJournal.PathFor(ready.Live), moves) is { } failed)
            return new Layer0SwapResult(false, failed, null, 0, null);

        var retired = RetiredIn(moves, ready.Live);
        var sidecars = SidecarCount(moves, ready.Live, ready.Destination);
        w.Write("Layer 0を入れ替えました: " + ready.Destination + " → " + ready.Live
                + (retired is null ? "（退ける相手はありませんでした）"
                                   : "（古い方は" + retired + "へ退けました）")
                + "（連れ" + N(sidecars) + "本）" + Lf);
        string? mainRetired = null;
        if (ready.SwapsMainDb)
        {
            mainRetired = RetiredIn(moves, ready.MainLive!);
            var mainSidecars = SidecarCount(moves, ready.MainLive!, ready.MainDestination!);
            w.Write("本体DBを入れ替えました: " + ready.MainDestination + " → " + ready.MainLive
                    + (mainRetired is null ? "（退ける相手はありませんでした）"
                                           : "（古い方は" + mainRetired + "へ退けました）")
                    + "（連れ" + N(mainSidecars) + "本）" + Lf);
        }

        string? dropped = null;
        string? mainDropped = null;
        if (ready.DropRetired)
        {
            dropped = DropRetiredFile(w, retired, "退けた古いLayer 0");
            mainDropped = DropRetiredFile(w, mainRetired, "退けた古い本体DB");
        }
        return new Layer0SwapResult(true, null, retired, sidecars, dropped,
                                    ready.SwapsMainDb, mainRetired, mainDropped);
    }

    /// <summary>相手の名前のまとめ方を今の本体DBから新しい本体DBへコピーする。</summary>
    /// <remarks>新しい本体DBは走査の始めに作ったコピーなので、走査の間に画面で保存したまとめ方が入っていない。入れ替える前にコピーしないと失われる。</remarks>
    /// <returns>コピーできなければ、入れ替えない理由。できればnull。</returns>
    private static string? CarryPlayerGroups(Layer0Ready ready)
    {
        try
        {
            PlayerGroups.Copy(ready.MainLive!, ready.MainDestination!);
            return null;
        }
        catch (Exception exc) when (exc is SqliteException or IOException or UnauthorizedAccessException)
        {
            return "相手の名前のまとめ方を新しい本体DBへコピーできませんでした（" + exc.Message + "）";
        }
    }

    /// <summary>名前を変える直前に呼ばれる検査用の処理。引数は0から始まる番号で、全部終わって記録を消す前にも総数を渡して呼ばれる。</summary>
    internal static Action<int>? BeforeMove { get; set; }

    /// <summary>1つのDBの名前を変える手順を<paramref name="moves"/>に足す。古い方を残す名前に変えてから新しい方を元の名前にする。<c>-wal</c>と<c>-shm</c>はあるときだけ足す。</summary>
    private static void PlanPair(List<SwapJournal.Move> moves, string live, string destination, string stamp)
    {
        if (File.Exists(live))
        {
            var retired = Retired(live, stamp);
            moves.Add(new SwapJournal.Move(false, live, retired));
            foreach (var suffix in SidecarSuffixes)
            {
                if (File.Exists(live + suffix))
                    moves.Add(new SwapJournal.Move(false, live + suffix, retired + suffix));
            }
        }
        moves.Add(new SwapJournal.Move(true, destination, live));
        foreach (var suffix in SidecarSuffixes)
        {
            if (File.Exists(destination + suffix))
                moves.Add(new SwapJournal.Move(true, destination + suffix, live + suffix));
        }
    }

    /// <summary>手順を記録してから順に名前を変える。全部できたら<c>null</c>。途中で失敗したら元に戻して理由を返す。</summary>
    /// <remarks>記録のファイルは終わるまで開いたままにする。開いている間はほかのプロセスがこの入れ替えを途中で終わったものとみなして元に戻すことがない。</remarks>
    private static string? MoveAll(TextWriter w, string journal, List<SwapJournal.Move> moves)
    {
        FileStream hold;
        try
        {
            hold = SwapJournal.Create(journal, moves);
        }
        catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
        {
            var why = ScanProgressLines.SwapMidwayPrefix + "入れ替えの記録を書けません（" + exc.Message + "）";
            w.Write("入れ替えません: " + why + Lf);
            return why;
        }
        using (hold)
        {
            try
            {
                for (var i = 0; i < moves.Count; i++)
                {
                    BeforeMove?.Invoke(i);
                    SwapJournal.MoveRetry(moves[i].From, moves[i].To, HeldRetry);
                }
                BeforeMove?.Invoke(moves.Count);
            }
            catch (Exception exc)
            {
                if (!SwapJournal.TryUndo(moves, HeldRetry, out var left))
                {
                    // 記録を残しておくと、次の起動か次の走査の前に元に戻せる
                    w.Write("警告: 入れ替えの途中で失敗し、元に戻せませんでした。次の起動か走査の前に戻します: " + left + Lf);
                    return ScanProgressLines.SwapUnrestoredPrefix + exc.Message;
                }
                File.Delete(journal);
                w.Write("警告: 入れ替えの途中で失敗したので、元に戻しました: " + exc.Message + Lf);
                w.Write("  生きているLayer 0と本体DBはそのまま使えます。今回の走査の方は残します。" + Lf);
                return ScanProgressLines.SwapMidwayPrefix + exc.Message;
            }
            File.Delete(journal);
        }
        return null;
    }

    private static string? RetiredIn(List<SwapJournal.Move> moves, string live) =>
        moves.FirstOrDefault(m => !m.Install && m.From == live)?.To;

    private static int SidecarCount(List<SwapJournal.Move> moves, string live, string destination) =>
        moves.Count(m => SidecarSuffixes.Any(s => m.From == live + s || m.From == destination + s));

    /// <summary>「空にして走査」の結果を入れ替えなかったときに、アプリ本体が読む行を出す。記録が0本なら新しいファイルを消す。</summary>
    private static void ReportNotReflected(TextWriter w, Layer0Ready ready, ScanOutcome outcome,
                                           Layer0SwapResult swap)
    {
        if (!ready.Emptying || ready.Appending || swap.Swapped || swap.Blocked is not { } reason) return;
        // 消してよいのはこの走査が作ったファイルだけ
        string[] made = ready.SwapsMainDb
            ? [ready.Destination, ready.MainDestination!]
            : [ready.Destination];
        // 途中で止まった回（NotRun）の0本は「分からない」という意味で、記録が入っているかもしれないので消さない
        var removed = !ReferenceEquals(outcome, ScanOutcome.NotRun)
                      && outcome.Recorded == 0 && RemoveUnused(w, made);
        var left = made.Where(File.Exists).ToList();
        w.Write(ScanProgressLines.NotReflectedLine(reason, left, removed) + Lf);
    }

    /// <summary>新しく作ったDBを<c>-wal</c>と<c>-shm</c>も含めて消す。消せないファイルは1行出して残す。</summary>
    /// <returns>全部消せたかどうか。</returns>
    private static bool RemoveUnused(TextWriter w, IReadOnlyList<string> made)
    {
        var all = true;
        foreach (var head in made)
        {
            foreach (var suffix in new[] { "" }.Concat(SidecarSuffixes))
            {
                var path = head + suffix;
                if (!File.Exists(path)) continue;
                try
                {
                    File.Delete(path);
                    w.Write("記録が0本なので、作りかけのファイルを消しました: " + path + Lf);
                }
                catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
                {
                    all = false;
                    w.Write("作りかけのファイルを消せませんでした: " + path + "（" + exc.Message + "）" + Lf);
                }
            }
        }
        return all;
    }

    /// <summary>名前を変えて残した古いDBを<c>-wal</c>と<c>-shm</c>も含めて消す。消したパスを返す。<paramref name="retired"/>がnullなら何もせずnullを返す。</summary>
    private static string? DropRetiredFile(TextWriter w, string? retired, string what)
    {
        if (retired is null) return null;
        var bytes = File.Exists(retired) ? new FileInfo(retired).Length : 0L;
        File.Delete(retired);
        foreach (var suffix in SidecarSuffixes)
        {
            var side = retired + suffix;
            if (File.Exists(side)) File.Delete(side);
        }
        w.Write(what + "を消しました: " + retired
                + "（" + ScanBackup.Size(bytes) + "）" + Lf);
        return retired;
    }

    /// <summary>何を何に入れ替えるかを出力する。入れ替えないなら理由を出力する。入れ替える前に呼ぶ。</summary>
    public static void Describe(TextWriter w, Layer0Ready ready, ScanOutcome outcome,
                                string? blocked)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(ready);
        ArgumentNullException.ThrowIfNull(outcome);
        var rule = new string('=', ScanTargets.RuleWidth);
        w.Write(rule + Lf);
        w.Write("走査の結果: " + outcome.Summary + Lf);
        w.Write("止まった理由: " + (outcome.StoppedBy ?? "（最後まで走りました）") + Lf);
        w.Write("  いま生きているLayer 0: " + ready.Live + Where(ready.Live) + Lf);
        w.Write("  今回の走査のLayer 0  : " + ready.Destination + Where(ready.Destination)
                + (ready.Appending ? "（生きているLayer 0そのもの ——書き足しました）" : "") + Lf);
        // 走り方も出す。「入れ替えません」だけでは、新しいDBを使わなかったのか今のDBに書き足したのか分からない
        w.Write("  走り方: " + (ready.Emptying
                                ? "空にして走査（最後まで行けば入れ替えます）"
                                : ready.Appending
                                  ? "追記（生きているLayer 0へ書き足しました。入れ替えません）"
                                  : "追記（入れ替えません）") + Lf);
        if (ready.SwapsMainDb)
        {
            w.Write("  いま生きている本体DB: " + ready.MainLive + Where(ready.MainLive!) + Lf);
            w.Write("  今回の走査の本体DB  : " + ready.MainDestination + Where(ready.MainDestination!)
                    + Lf);
        }
        w.Write("  バックアップ: " + (ready.BackupRequested
                              ? (ready.BackupRoot ?? "（取れていません）")
                              : ready.BackupTakenBefore
                                ? "（この走査より前に取り終えています）"
                                : "（取らない指定です）") + Lf);
        if (blocked is not null)
        {
            w.Write("入れ替えません: " + blocked + Lf);
            // 書き足した回は今のLayer 0が変わっているので「1バイトも動かしていません」とは出さない
            if (ready.Appending)
            {
                w.Write("  既存のDBへ書き足しました。" + Lf);
                w.Write(rule + Lf);
                return;
            }
            w.Write("  生きているLayer 0はそのままです（1バイトも動かしていません）。" + Lf);
            if (ready.SwapsMainDb)
                w.Write("  生きている本体DBもそのままです（1バイトも動かしていません）。" + Lf);
            w.Write("  今回の走査のLayer 0は残します（消しません ——中身は人が見て決められます）。"
                    + Lf);
            if (ready.SwapsMainDb)
                w.Write("  今回の走査の本体DBも残します（消しません ——Layer 0と対で見られます）。" + Lf);
            w.Write(rule + Lf);
            return;
        }
        w.Write("入れ替えます:" + Lf);
        w.Write("    " + ready.Live + " → " + Retired(ready.Live, ready.Stamp)
                + "（改名。消しません）" + Lf);
        w.Write("    " + ready.Destination + " → " + ready.Live + Lf);
        if (ready.SwapsMainDb)
        {
            w.Write("    " + ready.MainLive + " → " + Retired(ready.MainLive!, ready.Stamp)
                    + "（改名。消しません）" + Lf);
            w.Write("    " + ready.MainDestination + " → " + ready.MainLive + Lf);
        }
        w.Write("  退けた古い方: "
                + (ready.DropRetired ? "消します（" + DropOldFlag + "）" : "残します（既定）") + Lf);
        // reset-allは本体DBを空にする前にバックアップを取り終えているので警告しない
        if (ready.DropRetired && !ready.BackupRequested && !ready.BackupTakenBefore)
            w.Write(NoBackupAndDropWarning + Lf);
        w.Write(rule + Lf);
    }

    // 内部の処理

    /// <summary>古いDBに付ける名前が既に使われていればそのパスを返す。空いていればnull。</summary>
    private static string? Occupied(Layer0Ready ready)
    {
        foreach (var (live, _) in Pairs(ready))
        {
            if (!File.Exists(live)) continue;
            var retired = Retired(live, ready.Stamp);
            if (File.Exists(retired) || Directory.Exists(retired)) return retired;
            foreach (var suffix in SidecarSuffixes)
            {
                if (File.Exists(retired + suffix)) return retired + suffix;
            }
        }
        return null;
    }

    /// <summary>入れ替えるファイルのうち、開かれているもののパスを返す。なければnull。</summary>
    /// <remarks>
    /// Windowsでは開かれているファイルの名前を変えられない。<c>FILE_SHARE_DELETE</c>を付けて開いていれば変えられるが、SQLiteは付けない。
    /// このアプリの接続は<c>Pooling = false</c>なので閉じればファイルも閉じる。ほかのプロセス（コマンドやDBのビューア）が開いていることがあるので調べる。
    /// </remarks>
    private static string? StillOpen(Layer0Ready ready)
    {
        foreach (var path in Movers(ready))
        {
            if (!File.Exists(path)) continue;
            if (IsHeld(path)) return path;
        }
        return null;
    }

    /// <summary>ファイルが開かれているかどうか。<see cref="HeldRetry"/>の間に閉じれば開かれていないとみなす。</summary>
    /// <remarks>
    /// 共有なしで開けるかで判定する。読み取りで開くので読み取り専用のファイルも調べられる。
    /// アプリ本体は履歴を2秒ごとに読み、走査が終わったときにも読み直すので本体DBを一瞬だけ開くことがある。それだけで入れ替えをやめると数時間の走査が無駄になる。そのため少し待つ。
    /// </remarks>
    private static bool IsHeld(string path)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                using var probe = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
                return false;
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)   // 権限がないか、削除を待っている
            {
            }
            if (clock.Elapsed >= HeldRetry) return true;
            Thread.Sleep(HeldPoll);
        }
    }

    /// <summary>入れ替えるファイルが閉じるのを待つ時間。検査だけが短くする。</summary>
    internal static TimeSpan HeldRetry { get; set; } = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan HeldPoll = TimeSpan.FromMilliseconds(100);

    /// <summary>入れ替えに使うファイルのパス。DBごとに今のファイルと新しいファイル、それぞれの<c>-wal</c>と<c>-shm</c>。ないファイルのパスも返す。</summary>
    private static IEnumerable<string> Movers(Layer0Ready ready)
    {
        foreach (var (live, destination) in Pairs(ready))
        {
            foreach (var head in new[] { live, destination })
            {
                yield return head;
                foreach (var suffix in SidecarSuffixes) yield return head + suffix;
            }
        }
    }

    /// <summary>入れ替えるDBごとの、今のパスと新しいパス。<see cref="Finish"/>が入れ替える順に並ぶ。</summary>
    private static IEnumerable<(string Live, string Destination)> Pairs(Layer0Ready ready)
    {
        yield return (ready.Live, ready.Destination);
        if (ready.SwapsMainDb) yield return (ready.MainLive!, ready.MainDestination!);
    }

    /// <summary>元のファイルと同じフォルダの<c>&lt;元の名前&gt;&lt;印&gt;&lt;日時&gt;&lt;拡張子&gt;</c>。</summary>
    private static string Beside(string layer0Db, string mark, string stamp)
    {
        ArgumentNullException.ThrowIfNull(layer0Db);
        var dir = IOPath.GetDirectoryName(IOPath.GetFullPath(layer0Db)) ?? "";
        var stem = IOPath.GetFileNameWithoutExtension(layer0Db);
        var ext = IOPath.GetExtension(layer0Db);
        return IOPath.Combine(dir, stem + mark + stamp + ext);
    }

    /// <summary>表示に使うファイルの大きさ。ファイルがなければ「（ありません）」。</summary>
    private static string Where(string path) =>
        File.Exists(path) ? "（" + ScanBackup.Size(new FileInfo(path).Length) + "）" : "（ありません）";

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);
}
