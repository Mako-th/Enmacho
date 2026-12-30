using System.Globalization;
using System.Runtime.Versioning;
using TH09.Layer0;
using TH09.Record;
using TH09.TickBus;

using static TH09.Drive.DriveText;

namespace TH09.Drive;

/// <summary>被弾窓の設定のうち走査のオプションで上書きする分。</summary>
/// <remarks>どの項目も<c>null</c>なら設定ファイルの値を使う。範囲を超えた長さは<see cref="CaptureParts.PlanWindows"/>が丸めてログに出す。</remarks>
/// <param name="Scopes">遊び方（Storyやネット対戦など）ごとに記録するか（<c>--hit-window-scopes</c>）。オプションに書かれた遊び方だけが入る。</param>
public sealed record HitWindowOverrides(
    bool? Enabled = null,
    int? Before = null,
    int? After = null,
    bool? Quick = null,
    IReadOnlyDictionary<string, bool>? Scopes = null);

/// <summary>この走査や監視で使う被弾窓の設定。設定ファイルの値にオプションを重ねて範囲内に丸めたもの。</summary>
/// <param name="Enabled">被弾窓を記録するか。<c>false</c>なら座標リングも作らないのでDLLは座標を書かない。</param>
/// <param name="Before">被弾より前に含める長さ。カットインや時止めで止まっている間を除いたtick数。</param>
/// <param name="After">被弾より後に含める長さ。数え方は<paramref name="Before"/>と同じ。</param>
/// <param name="Triggers">被弾窓を記録するきっかけの種類。</param>
/// <param name="Scopes">遊び方ごとに記録するか。6種類すべてが入る。</param>
/// <param name="Notes">値を丸めたことや記録しない項目を知らせるログの行。</param>
public sealed record WindowPlan(
    bool Enabled,
    int Before,
    int After,
    IReadOnlyList<string> Triggers,
    IReadOnlyDictionary<string, bool> Scopes,
    IReadOnlyList<string> Notes);

/// <summary>走査と監視の記録に必要なもの（Layer 0、座標リング、被弾窓、tickの読み取り）を用意して捕捉を実行する。</summary>
/// <remarks>
/// 走査は次の順番で進む。
/// 1. バックアップを取る（<see cref="ScanBackup.Run"/>）
/// 2. 書き込む先を決める（<see cref="PrepareLayer0"/>）。「空にして走査」では今のLayer 0とは別の名前の新しいファイルに書く。追記の走査では今のLayer 0に書き足す
/// 3. 座標リングを用意する。DLLが開くのはフックがRUNNINGになるときだけなので注入より先に作る
/// 4. リプレイごとにTick Busの用意、注入、読み取り、捕捉を行う
/// 5. 「空にして走査」が最後まで終わったときだけ新しいLayer 0に入れ替える（<see cref="Layer0Swap.Finish"/>）
/// 座標リングと被弾窓はプロセスに1つだけ作って使い回す。リプレイごとに作り直すと使用中のリングを壊す。
/// 本体DBは開かない。台帳への記録とリプレイとのひも付けは<see cref="ScanOne"/>が行う。
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class CaptureParts : IDisposable
{
    /// <summary><c>--tick-hook off</c>を断るエラー文の後半。</summary>
    public const string NoPollingFallback =
        "（このツールはポーリングへ降格しません）。"
        + "tickフックがRUNNINGにならない回は、その1本を失敗として記録します。";

    /// <summary><c>--tick-hook off</c>を断るエラー文。</summary>
    /// <remarks>無視して走査すると指定が使われていないことに利用者が気づけないので断る。</remarks>
    public const string TickHookOffUnsupported =
        "エラー: --tick-hook offは走査では使えません" + NoPollingFallback;

    public const string TickHookOff = "off";

    /// <summary>走査の既定値。監視は常にこの値を渡す。</summary>
    public const string TickHookOn = "on";

    /// <summary><see cref="Options.Layer0Db"/>を渡さずに<see cref="Open"/>を呼んだときのエラー文。</summary>
    public const string Layer0DbMissing =
        "エラー: 走査が書く先（Layer 0）が渡されていません。"
        + "CaptureParts.PrepareLayer0が返したDestinationをOptions.Layer0Dbに入れてください。";

    /// <summary>監視でゲームのメモリを読めないときに出す注意の文。</summary>
    /// <remarks>読めない間はタイトルに戻ったかが分からないのでゲームが終了したときにだけマッチを閉じる。時間で閉じると面の切り替えのたびに1回のプレイが別々のマッチに分かれる。</remarks>
    public const string NoMenuReadReason =
        "注意: ゲームのメモリを読めないので、タイトルへ戻ったかどうかが分かりません。"
        + "この1本は、ゲームが終了したときにだけ閉じます（時間では閉じません）。";

    /// <summary>Layer 0の1セグメントに入れるtick数の上限。</summary>
    /// <remarks>
    /// <c>TH09.Layer0</c>の<c>Layer0Schema.CaptureSegmentTicks</c>と同じ値にする。<c>internal</c>なのでここからは参照できない。
    /// リングの空きから決まる上限もあるが計算していない。被弾窓を長くするとその上限が下がるので長くするときは計算が要る。
    /// </remarks>
    public const int SegmentTicks = 20000;

    private readonly Options _o;
    private readonly Action<string> _log;
    // 座標リングの共有メモリ。被弾窓を記録しない設定ではnull
    private readonly IDisposable? _coordSeat;
    private readonly HitWindows _windows;
    private readonly List<LivePorts> _ports = [];
    private readonly string? _layer0Db;
    // 調査用の列（ResearchWords）の値をLayer 0に書くか。設定のrecord_research_words
    private readonly bool _recordResearchWords;
    // 走査の速さと、音と描画を止めるか。Openで1回だけ読んだ設定の値
    private readonly ScanSpeed _speed;
    // 走査で操作したゲーム。0ならまだ操作していない
    private int _drivenPid;
    private int _openedPorts;

    // 今の捕捉が使っている読み取り。どこまで読んだかを倍速の監視のスレッドが見る。閉じるのは捕捉ループ
    private volatile LiveTickSource? _reading;
    // Layer 0を1回でも開いたか。2回目からは書き足す
    private bool _built;
    // ゲームを選べない理由として最後に出したログの行。同じ行を繰り返さないために持つ
    private string? _pickNote;
    // 監視で再戦などの区切りになったtickの番号。次のCaptureMonitorはここから読む
    private uint? _resumeSeq;

    private CaptureParts(Options o, Action<string> log, IDisposable? coordSeat,
                         HitWindows windows, int pid, bool recordResearchWords, ScanSpeed speed, string? pickNote,
                         string? layer0Db)
    {
        _o = o;
        _pickNote = pickNote;
        _log = log;
        _coordSeat = coordSeat;
        _windows = windows;
        _layer0Db = layer0Db;
        _recordResearchWords = recordResearchWords;
        _speed = speed;
        Pid = pid;
    }

    /// <summary><see cref="CaptureParts"/>の設定。</summary>
    /// <param name="Paths">ファイルの置き場所。<c>null</c>なら<c>Paths.Default</c>。</param>
    /// <param name="TickHook"><c>on</c>か<c>off</c>。<c>null</c>なら<c>on</c>。<c>off</c>なら<see cref="Open"/>が断る。</param>
    /// <param name="Now">バックアップのフォルダや入れ替えるファイルの名前に入れる日時。<c>null</c>なら現在時刻。</param>
    /// <param name="CoordSeat">座標リングの共有メモリを用意する関数。<c>null</c>なら本番の<see cref="BusHostSeats.TakeCoordSeat"/>。</param>
    /// <param name="MakeWindows">被弾窓を作る関数。プロセスに1回だけ呼ぶ。<c>null</c>なら本番の座標リングを読み取り専用で開いて作る。</param>
    /// <param name="FindPid">ゲームのpidを探す関数。<c>null</c>なら<paramref name="SelectByGameDir"/>が<c>true</c>のときは<see cref="GamePid.PickInFolder"/>。<c>false</c>のときは<see cref="GamePid.Find"/>。</param>
    /// <param name="Host"><c>null</c>なら本番の<see cref="BusHostSeats"/>。</param>
    /// <param name="Sleep">指定した秒数だけ待つ関数。検査で実時間を待たないように差し替える。</param>
    /// <param name="OpenBus">Tick Busを読み取り専用で開く関数。<c>null</c>なら本番の名前で開く。</param>
    /// <param name="Layer0Db">記録を書き込むLayer 0のパス。走査では<see cref="Layer0Ready.Destination"/>を渡す。監視では今のLayer 0（<see cref="Paths.Layer0Db"/>）を渡す。
    /// <c>null</c>のまま<see cref="Open"/>を呼ぶと例外になる。既定値を使うと渡し忘れたときに今のLayer 0へ書き足してしまうため。</param>
    /// <param name="DropRetired">入れ替えた後に古いLayer 0を消すか（<see cref="Layer0Swap.DropOldFlag"/>）。走査前のバックアップを取るか（<c>--no-backup</c>）とは別の指定。</param>
    /// <param name="Emptying"><c>true</c> = 「空にして走査」、<c>false</c> = 今のLayer 0への追記。</param>
    /// <param name="Layer0Append">1本目から今のLayer 0に書き足すか。<see cref="Layer0Ready.Appending"/>をそのまま渡す。</param>
    /// <param name="RemovalForced">古いバックアップを消すことを利用者がオプション（<see cref="ScanBackup.DropOldBackupsFlag"/>）で指定したか。<c>false</c>なら<paramref name="DropOldBackups"/>は設定の<c>backup_keep_one</c>で決まった値。</param>
    /// <param name="DropOldBackupsFirst">空きが足りないときに前のバックアップを先に消してよいか（<see cref="ScanBackup.DropOldBackupsFirstFlag"/>）。</param>
    /// <param name="DropOldBackups">バックアップを取った後に前のバックアップを消してよいか。古いLayer 0を消す<see cref="DropRetired"/>とは別。</param>
    /// <param name="Settings">読み込み済みの設定。<c>null</c>なら<see cref="Paths"/>の設定ファイルを読む。監視も始めに設定を読むので2回読む間に保存された値と混ざらないように同じものを渡す。</param>
    /// <param name="HitWindowOverrides">走査のオプションで上書きする被弾窓の設定。<c>null</c>なら設定ファイルのまま。</param>
    /// <param name="AfterSwap">Layer 0を入れ替えるかを決めた後に呼ぶ関数。入れ替えなかったときも呼ぶ。<see cref="ScanCommand"/>がLayer 1の作り直しに使う。</param>
    /// <param name="MainDbLive">Layer 0と一緒に入れ替える今の本体DB。<c>null</c>なら入れ替えない。<paramref name="MainDbScanning"/>と必ず両方渡す。</param>
    /// <param name="MainDbScanning">今回の走査が書き込む新しい本体DB。</param>
    /// <param name="SaveDataSeams">検査でセーブデータのバックアップの動作を差し替える。<c>null</c>なら本番の動作。</param>
    /// <param name="Cancel">走査の中断の合図（<see cref="ScanStopSignal"/>）。監視は<see cref="CaptureMonitor"/>の引数で受け取るので使わない。</param>
    /// <param name="SelectByGameDir">接続するゲームを<paramref name="GameDir"/>の<c>th09.exe</c>に限るか。走査は<c>true</c>。監視は<c>false</c>で、どのフォルダのゲームにも接続する。</param>
    /// <param name="GameDir">設定の<c>game_dir</c>。<c>null</c>なら名前だけで選ぶ。</param>
    /// <param name="PickGame">フォルダでゲームを選ぶ関数。<c>null</c>なら本番の<see cref="GamePid.PickInFolder"/>。</param>
    /// <param name="BackupTakenBefore">この走査より前にバックアップを取ってあるか（<c>reset-all</c>）。<c>true</c>ならバックアップなしで古いLayer 0を消すという警告を出さない。</param>
    /// <param name="NoDraw">走査中に音と描画を止めるか。<c>null</c>なら設定の値。</param>
    /// <param name="Fps">走査の速さの上限。0は上限なし。<c>null</c>なら設定の値。</param>
    public sealed record Options(
        Paths? Paths = null,
        string? TickHook = null,
        Action<string>? Log = null,
        DateTime? Now = null,
        Func<Action<string>, IDisposable>? CoordSeat = null,
        Func<Action<string>, HitWindows>? MakeWindows = null,
        Func<int>? FindPid = null,
        ISeatHost? Host = null,
        Action<double>? Sleep = null,
        Func<TickBusReader>? OpenBus = null,
        string? Layer0Db = null,
        bool DropRetired = false,
        bool Emptying = false,
        bool Layer0Append = false,
        bool DropOldBackups = false,
        bool RemovalForced = false,
        bool DropOldBackupsFirst = false,
        AppSettings? Settings = null,
        HitWindowOverrides? HitWindowOverrides = null,
        Action<Layer0Ready, ScanOutcome, Layer0SwapResult>? AfterSwap = null,
        string? MainDbLive = null,
        string? MainDbScanning = null,
        bool BackupTakenBefore = false,
        ScanSaveData.Seams? SaveDataSeams = null,
        CancellationToken Cancel = default,
        bool SelectByGameDir = false,
        string? GameDir = null,
        Func<string?, FolderPick>? PickGame = null,
        bool? NoDraw = null,
        int? Fps = null);

    /// <summary><see cref="Open"/>のときのゲームのpid。0 = 動いていない、<see cref="GamePid.NotProbed"/> = プロセスの一覧を取得できなかった。</summary>
    /// <remarks>走査中のpidではない。ゲームが後から起動されたり起動し直されたりするので接続するたびに<see cref="FindPid"/>で探す。</remarks>
    public int Pid { get; }

    /// <summary>今動いているゲームのpidを探す。0 = 動いていない、<see cref="GamePid.NotProbed"/> = プロセスの一覧を取得できなかった。</summary>
    /// <remarks>監視はゲームが終了しても終わらずに次の起動を待つので待つ間もこのメソッドを呼び続ける。</remarks>
    public int FindPid() => ResolvePid(_o, _log, ref _pickNote);

    // 走査では設定のフォルダのゲームだけを選ぶ。別のフォルダのゲームしか動いていなければ0を返して理由をログに出す
    private static int ResolvePid(Options o, Action<string> log, ref string? lastNote)
    {
        if (o.FindPid is { } find) return find();
        if (!o.SelectByGameDir) return GamePid.Find();
        var pick = (o.PickGame ?? GamePid.PickInFolder)(o.GameDir);
        var note = GamePid.PickNote(pick, o.GameDir);
        if (!string.Equals(note, lastNote, StringComparison.Ordinal))
        {
            lastNote = note;
            if (note is not null) log(note);
        }
        return pick.Pid;
    }

    /// <summary>被弾窓。プロセスに1つだけ作ってすべてのリプレイで使い回す。</summary>
    public HitWindows Windows => _windows;

    /// <summary>これまでにtickの読み取りを開いた回数。</summary>
    public int OpenedPorts => _openedPorts;

    // バックアップと書き込む先

    /// <summary>バックアップを取り、今回の走査の結果を書き込む先を決める。</summary>
    /// <remarks>
    /// 「空にして走査」では今のLayer 0の隣に別の名前で新しく作ることにする（<see cref="Layer0Swap.Scanning"/>）。入れ替えは走査が最後まで終わった後なので途中で失敗しても今のLayer 0が残る。
    /// そのためバックアップを取らない指定でも止めない。元に戻せなくなるのは古いLayer 0を消す指定と重なったときなので、始める前に警告する（<see cref="Layer0Swap.NoBackupAndDropWarning"/>）。
    /// </remarks>
    /// <param name="replayFiles">バックアップするリプレイ（<c>Repository.CurrentReplayFiles</c>）。このクラスはDBを開かないので呼び出し側が渡す。</param>
    /// <exception cref="ScanSetupFailed">バックアップが完成していない、書き込む先のファイルが既にある、追記する先のLayer 0に書き足せない、入れ替える本体DBが片方しか渡されていない。</exception>
    public static Layer0Ready PrepareLayer0(TextWriter w, Options o, bool backup,
                                            IReadOnlyList<string> replayFiles)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(o);
        var paths = o.Paths ?? TH09.Settings.Paths.Default;
        var now = o.Now ?? DateTime.Now;
        var stamp = now.ToString(ScanBackup.StampFormat, CultureInfo.InvariantCulture);
        // 追記では何も消えない。先にバックアップを取った走査（BackupTakenBefore）では元に戻せる。どちらも警告は要らない
        if (o.DropRetired && !backup && o.Emptying && !o.BackupTakenBefore)
            w.Write(Layer0Swap.NoBackupAndDropWarning + Lf);
        // 片方だけ渡されたまま進むとLayer 0だけが入れ替わる
        if ((o.MainDbLive is null) != (o.MainDbScanning is null))
            throw new ScanSetupFailed(
                "エラー: 本体DBの入れ替えは、生きている方と今回の走査の方を対で渡す必要があります。");

        // 前の形式のLayer 0には書き足せない。時間のかかるバックアップを取って前のバックアップを消してしまう前に断る
        if (!o.Emptying && File.Exists(paths.Layer0Db) && Layer0Stamp.Inspect(paths.Layer0Db).OldFormat)
            throw new ScanSetupFailed(OldFormatRefusal(paths.Layer0Db));

        BackupPlan? plan = null;
        if (backup)
        {
            plan = ScanBackup.Run(w, ScanBackup.Plan(
                new ScanBackup.Options(paths, replayFiles ?? [], now,
                                       o.DropOldBackups, o.RemovalForced,
                                       o.DropOldBackupsFirst)));
            // 例外が出なくてもバックアップに欠けがあることがある。長い走査が終わってから入れ替えを断ることにならないように先に調べる
            if (Layer0Swap.BackupIncomplete(plan) is { } why)
                throw new ScanSetupFailed("エラー: バックアップが完成していません（" + why + "）。");
        }

        // 追記の走査は今のLayer 0に直接書き足す
        if (!o.Emptying) return AppendToLive(w, paths, stamp, backup, plan, o);

        var destination = Layer0Swap.Scanning(paths.Layer0Db, stamp);
        if (File.Exists(destination))
        {
            throw new ScanSetupFailed(
                "エラー: 今回の走査の行き先が既にあります: " + destination + Lf
                + "       このツールは空から作成します（上書きしません）。"
                + "前回の残りなら、退けるか消してください。");
        }
        w.Write("今回の走査は、生きているLayer 0とは別の名前へ書きます: " + destination + Lf);
        w.Write("  生きているLayer 0（" + paths.Layer0Db
                + "）には、走査の間1バイトも書きません。" + Lf);
        return new Layer0Ready(paths.Layer0Db, destination, stamp, backup, plan, o.DropRetired,
                               o.Emptying,
                               MainLive: o.MainDbLive, MainDestination: o.MainDbScanning,
                               BackupTakenBefore: o.BackupTakenBefore);
    }

    /// <summary>追記の走査で書き込む先を決める。今のLayer 0をそのまま使うので入れ替えは起きない。</summary>
    /// <remarks>
    /// 今のLayer 0には「書き足してよい」という印（<c>writer_stamp</c>）が必要。なければ走査を断る。
    /// 走査が自動で印を付けると利用者が許可していないファイルにも書き込めてしまう。印を付けるのは<see cref="Layer0StampCommand"/>だけにする。
    /// Layer 0がまだなければ普段の名前で新しく作る。印は作成時に付く。
    /// </remarks>
    private static Layer0Ready AppendToLive(TextWriter w, TH09.Settings.Paths paths, string stamp,
                                            bool backup, BackupPlan? plan, Options o)
    {
        var live = paths.Layer0Db;
        var exists = File.Exists(live);
        if (exists)
        {
            var state = RequireStamp(live)!;
            w.Write("この走り方は追記です。生きているLayer 0へ書き足します: " + live
                    + "（" + ScanBackup.Size(state.Bytes) + " ／ 印"
                    + state.StampRows.ToString(CultureInfo.InvariantCulture) + "行）" + Lf);
        }
        else
        {
            w.Write("この走り方は追記ですが、Layer 0がまだありません。"
                    + "本来の名前で新しく作成します: " + live + Lf);
        }
        w.Write("  走査が終わっても入れ替えは起きません（最初から本来の名前へ書くので）。" + Lf);
        return new Layer0Ready(live, live, stamp, backup, plan, o.DropRetired,
                               o.Emptying, Appending: exists);
    }

    /// <summary>追記する先のLayer 0に書き足せるかを書き込まずに調べる。Layer 0がまだなければ<c>null</c>を返す。</summary>
    /// <exception cref="ScanSetupFailed">Layer 0が前の形式か、印がない。</exception>
    internal static Layer0StampState? RequireStamp(string live)
    {
        if (!File.Exists(live)) return null;
        var state = Layer0Stamp.Inspect(live);
        // 前の形式には印があっても書けないので先に調べる
        if (state.OldFormat) throw new ScanSetupFailed(OldFormatRefusal(live));
        return state.Stamped ? state : throw new ScanSetupFailed(NeedsStamp(live, state));
    }

    /// <summary>追記する先のLayer 0が前の形式のときのエラー文。</summary>
    public static string OldFormatRefusal(string live) =>
        "エラー: " + Layer0Format.OldFormatMessage + ": " + live + Lf
        + "       追記の走り方では走れません。空から作り直す " + ScanRunModes.Flag + " "
        + ScanRunModes.NameResetAll + " は走れます（本体DBのマッチと登録も空になります）。";

    /// <summary>追記する先のLayer 0に印がないときのエラー文。先にバックアップを取ることと印の付け方も案内する。</summary>
    public static string NeedsStamp(string live, Layer0StampState state) =>
        "エラー: この走り方は追記ですが、行き先に印（" + Layer0Stamp.Table + "）がありません: "
        + live + Lf
        + "       このツールは、印の無いLayer 0へは書き足しません"
        + "（誰かが意図して開けた場所にしか書きません）。" + Lf
        + "       先に " + ScanCommand.Flag + " " + Layer0StampCommand.ScanCommandBackupFlag
        + " でバックアップを取り、" + ScanCommand.Flag + " " + Layer0StampCommand.Flag
        + " で印を押してください。" + Lf
        + "       空から作り直したいなら " + ScanRunModes.Flag + " "
        + ScanRunModes.NameResetAll + "を選んでください（そちらは印が要りません）。"
        + (state.Readable ? "" : Lf + "       ※このLayer 0は読めませんでした（"
                                 + (state.Unreadable ?? "理由不明") + "）。");

    /// <summary>Layer 0の書き込みを開く。</summary>
    /// <remarks>
    /// 「空にして走査」では1本目で新しいファイルを作って2本目から書き足す。追記の走査では1本目から書き足す。
    /// 意図しないファイルには書かない。作成は同じ名前のファイルがあると失敗する。書き足しは印（<c>writer_stamp</c>）がないと失敗する。
    /// 捕捉ループがマッチごとに開いて閉じる。開いたまま次のリプレイに進むと途中で止まったときに書きかけのセグメントが残る。
    /// </remarks>
    public Layer0Writer? OpenArchive()
    {
        if (_layer0Db is null) return null;
        var mode = (_built || _o.Layer0Append) ? Layer0OpenMode.Append : Layer0OpenMode.Create;
        var writer = Layer0Writer.Open(ArchiveOptions(_layer0Db, mode, _recordResearchWords));
        _built = true;
        return writer;
    }

    /// <summary>Layer 0の書き込みの設定を作る。</summary>
    /// <param name="recordResearchWords">調査用の列（<see cref="ResearchWords"/>）の値を書くか。<c>false</c>なら容量を減らすために<see cref="ResearchWords.Count"/>列を0で書く。</param>
    public static Layer0Writer.Options ArchiveOptions(
        string dbPath, Layer0OpenMode mode, bool recordResearchWords = true) =>
        new(DbPath: dbPath,
            Mode: mode,
            RecordVersion: (int)TickBusLayout.Version,
            Fields: ArchiveFields.Slots,
            MaxSegmentTicks: SegmentTicks,
            ZeroFields: recordResearchWords ? null : ResearchWords.Names);

    /// <summary>調査用の列を記録しない設定のときにログに出す文。</summary>
    /// <remarks>後でLayer 0の列が0だったときに設定で記録しなかったのか値を取れなかったのかを見分けられるようにする。</remarks>
    public static readonly string ResearchWordsOffNote =
        "[layer0] 調査用の語は記録しません（" + ConfigStore.RecordResearchWordsKey + "=false）";

    // 座標リングと被弾窓

    /// <summary>座標リングと被弾窓を用意し、ゲームのpidを探す。最初の捕捉より前に、プロセスで1回だけ呼ぶ。</summary>
    /// <exception cref="ScanSetupFailed"><c>--tick-hook off</c>が指定されたか、書き込む先が渡されていない。</exception>
    public static CaptureParts Open(Options o)
    {
        ArgumentNullException.ThrowIfNull(o);
        var log = o.Log ?? ReplaySlots.DefaultLog;
        if (string.Equals(o.TickHook, TickHookOff, StringComparison.Ordinal))
            throw new ScanSetupFailed(TickHookOffUnsupported);
        if (string.IsNullOrEmpty(o.Layer0Db)) throw new ScanSetupFailed(Layer0DbMissing);

        // 丸めた値や記録しない項目をログに出す。設定したのに使われていないことに気づけるようにするため
        var settings = o.Settings ?? ConfigStore.Load((o.Paths ?? Paths.Default).ConfigPath);
        var plan = PlanWindows(settings, o.HitWindowOverrides);
        foreach (var line in plan.Notes) log(line);
        if (!settings.RecordResearchWords) log(ResearchWordsOffNote);

        // 被弾窓を記録しないなら座標リングも作らない。作るとDLLが毎tick座標を書く負荷だけが残る
        var seat = plan.Enabled ? (o.CoordSeat ?? BusHostSeats.TakeCoordSeat)(log) : null;
        HitWindows windows;
        try
        {
            // ネット対戦とローカル2Pはtickの記録では区別できないのでリプレイの出どころをScanOne.Runが1本ごとに入れる
            windows = o.MakeWindows is { } make ? make(log) : DefaultWindows(plan, log);
        }
        catch
        {
            seat?.Dispose();
            throw;
        }
        string? pickNote = null;
        var pid = ResolvePid(o, log, ref pickNote);
        return new CaptureParts(o, log, seat, windows, pid, settings.RecordResearchWords,
                                ScanSpeed.From(settings, o.NoDraw, o.Fps),
                                pickNote, o.Layer0Db);
    }

    /// <summary>設定ファイルの値にオプションを重ねて被弾窓の設定を決める。設定ファイルは書き換えない。</summary>
    /// <remarks>設定にもオプションにも書かれていない遊び方は記録する。記録しなかった被弾窓は走査し直さないと手に入らないため。</remarks>
    internal static WindowPlan PlanWindows(AppSettings s, HitWindowOverrides? over)
    {
        ArgumentNullException.ThrowIfNull(s);
        var notes = new List<string>();
        // 設定を読んだときの注意のうち被弾窓の分だけを出す。鍵がないときは既定値を使うだけなので知らせない
        foreach (var note in s.Notes)
        {
            if (IsHitWindowKey(note.Key)
                && !string.Equals(note.Kind, ConfigStore.NoteMissing, StringComparison.Ordinal))
            {
                notes.Add(HitWindowLogPrefix + note.Text);
            }
        }
        var enabled = over?.Enabled ?? s.HitWindows;
        var wantBefore = over?.Before ?? s.HitWindowBefore;
        var wantAfter = over?.After ?? s.HitWindowAfter;
        var (before, after) = HitWindowLengths.Clamp(wantBefore, wantAfter);
        if (before != wantBefore)
            notes.Add(ClampNote(ConfigStore.HitWindowBeforeKey, wantBefore, before));
        if (after != wantAfter)
            notes.Add(ClampNote(ConfigStore.HitWindowAfterKey, wantAfter, after));
        var quick = over?.Quick ?? s.HitWindowQuick;
        var triggers = ConfigStore.HitWindowTriggers(quick);
        var scopes = new Dictionary<string, bool>(s.HitWindowScopes, StringComparer.Ordinal);
        if (over?.Scopes is { } chosen)
        {
            foreach (var (name, on) in chosen) scopes[name] = on;
        }
        var normalized = CaptureScope.Normalize(scopes);
        if (!enabled)
        {
            notes.Add(HitWindowsOffNote);
            return new WindowPlan(false, before, after, triggers, normalized, notes);
        }
        var off = normalized.Where(kv => !kv.Value).Select(kv => CaptureScope.Label(kv.Key)).ToList();
        if (off.Count > 0) notes.Add(ScopesOffNote + string.Join(" / ", off));
        notes.Add(HitWindowLogPrefix + HitWindowLengths.Note(before, after, countValid: true)
                  + " ／ 起点" + string.Join("/", triggers));
        return new WindowPlan(true, before, after, triggers, normalized, notes);
    }

    /// <summary>被弾窓の設定の鍵か。遊び方ごとの鍵は<c>hit_window_scopes.net</c>の形なので点までの一致で調べる。</summary>
    private static bool IsHitWindowKey(string key) =>
        key is ConfigStore.HitWindowsKey or ConfigStore.HitWindowBeforeKey
            or ConfigStore.HitWindowAfterKey or ConfigStore.HitWindowScopesKey
            or ConfigStore.HitWindowQuickKey
        || key.StartsWith(ConfigStore.HitWindowScopesKey + ".", StringComparison.Ordinal);

    public const string HitWindowLogPrefix = "[hitwin] ";

    /// <summary>被弾窓を記録しない設定のときにログに出す文。座標リングも作らないのでDLLの負荷もなくなることを伝える。</summary>
    public static readonly string HitWindowsOffNote =
        HitWindowLogPrefix + "無効: " + ConfigStore.HitWindowsKey
        + "=false（座標リングも作りません）";

    /// <summary>記録しない遊び方があるときにログに出す文の先頭。</summary>
    public static readonly string ScopesOffNote = HitWindowLogPrefix + "取らない遊び方: ";

    private static string ClampNote(string key, int want, int got) =>
        HitWindowLogPrefix + key + "=" + Num(want) + "は範囲の外なので" + Num(got) + "にしました";

    /// <summary>本番の座標リングを読み取り専用で開いて被弾窓を作る。被弾窓を記録しない設定なら座標リングは開かない。</summary>
    private static HitWindows DefaultWindows(WindowPlan plan, Action<string> log) =>
        plan.Enabled
            ? new HitWindows(CoordBusReader.OpenVerified(CoordLayout.DefaultName), log,
                             plan.Triggers, plan.Before, plan.After, plan.Scopes)
            : new HitWindows(null, log);

    // 捕捉

    /// <summary>リプレイを1本捕捉する。<see cref="ScanOne.Options.Capture"/>に渡す。</summary>
    /// <remarks>記録が始まる前にゲームが終了すると捕捉ループは読み取りを作り直す。そのたびにTick Busの用意と注入からやり直す。</remarks>
    public CaptureResult Capture(CaptureRequest req)
    {
        ArgumentNullException.ThrowIfNull(req);
        return CaptureLoop.Run(new CaptureLoop.Options(
            Conn: req.Conn,
            MakeSource: () => MakeSource(req.AttachDelaySec, req.Log),
            Timeout: req.Timeout,
            OpenArchive: OpenArchive,
            Windows: req.Windows,
            Decoded: req.Decoded,
            ShouldStop: req.ShouldStop,
            Announce: req.Announce,
            Cancel: _o.Cancel,
            Log: req.Log,
            Idle: static () => FineWait.For(1)));
    }

    /// <summary>監視で次の1マッチを待って記録する。ゲームにキーは送らない。</summary>
    /// <remarks>
    /// 走査と同じ捕捉ループを使う。違いは次の2つ。
    /// 1. 設定で記録しないことにしたリプレイ再生とタイトルデモは記録しない（<see cref="MonitorRecordGate"/>）
    /// 2. tickを読めない時間の長さではなくタイトルかメニューに戻ったことでマッチを閉じる（<see cref="MakeTitleOrMenuGate"/>）
    /// </remarks>
    public CaptureResult CaptureMonitor(SessionWriter writer, CancellationToken cancel,
                                        string loggerVersion, double attachDelaySec)
    {
        ArgumentNullException.ThrowIfNull(writer);
        // 最初に用意したTick Busは監視が終わるまで残して2つ目からは閉じる。残すとマッチの数だけハンドルが増える
        var keepPorts = Math.Max(1, _ports.Count);
        // タイトルやメニューに戻ったかを見るためにゲームのメモリを読み取り専用で開く。開けなくても監視は続ける。ゲームが起動し直されたらMakeMonitorSourceが開き直す
        using var demo = new PidBound<PidMenuMemory>(OpenDemoMemory);
        demo.For(FindPid());
        var resume = _resumeSeq;
        _resumeSeq = null;
        try
        {
            var result = CaptureLoop.Run(new CaptureLoop.Options(
                Conn: writer.Connection,
                MakeSource: () => MakeMonitorSource(demo, keepPorts, attachDelaySec),
                Timeout: double.PositiveInfinity,
                OpenArchive: OpenArchive,
                Windows: _windows,
                SkipSession: MakeRecordGate(() => demo.Current?.View).Skip,
                AtTitleOrMenu: MakeTitleOrMenuGate(() => demo.Current?.View),
                Announce: false,
                Cancel: cancel,
                Log: _log,
                SessionLoggerVersion: loggerVersion,
                ResumeSeq: resume));
            _resumeSeq = result.ResumeSeq;
            return result;
        }
        finally
        {
            ReleaseMonitorPorts(keepPorts);
        }
    }

    /// <summary>監視で記録しないマッチを決める条件を作る。</summary>
    /// <remarks>
    /// リプレイ再生を記録するかの設定は値ではなく読む関数を渡す。監視中に設定画面で変えた値をすぐに使うため。
    /// タイトルデモかはtickに記録された値で判定する。ゲームのメモリから読むのはログに出すリプレイのパスだけ。
    /// </remarks>
    private MonitorRecordGate MakeRecordGate(Func<ProcViewMenuMemory?> menuMem)
    {
        var paths = _o.Paths ?? TH09.Settings.Paths.Default;
        return new MonitorRecordGate(
            paths.ReadRecordReplayPlayback,
            globalState => MenuMap.CheckTitleDemo(globalState, menuMem()), _log);
    }

    /// <summary>監視でマッチを閉じてよいか（タイトルかメニューに戻っているかどうか）を返す関数を作る。</summary>
    /// <remarks>
    /// メニューの構造体（MainMenu）が動いているかで判定する（<see cref="LiveMenuView.AtTitleOrMenu"/>）。
    /// ゲームのメモリを開けないときは<c>false</c>を返し続ける。関数の代わりに<c>null</c>を捕捉ループへ渡すと時間でマッチを閉じる動作になるため。
    /// 0.1秒ごとに呼ばれるのでログはそれぞれ最初の1回だけ出す。
    /// </remarks>
    private Func<bool> MakeTitleOrMenuGate(Func<ProcViewMenuMemory?> menuMem)
    {
        var warned = false;
        var told = false;
        LiveMenuView? view = null;
        ProcViewMenuMemory? opened = null;
        return () =>
        {
            var mem = menuMem();
            if (mem is null)
            {
                if (!warned)
                {
                    warned = true;
                    _log(NoMenuReadReason);
                }
                // ゲームが終了したときにだけ閉じる
                return false;
            }
            if (!ReferenceEquals(mem, opened))
            {
                opened = mem;
                view = new LiveMenuView(mem);
            }
            if (!view!.AtTitleOrMenu()) return false;
            if (!told)
            {
                told = true;
                _log("タイトル／メニューに戻りました。ここまでを1本として閉じます: "
                     + view.Read().Text());
            }
            return true;
        };
    }

    /// <summary>ゲームのメモリを読み取り専用で開く。ゲームが動いていないなどで開けなければ<c>null</c>を返す。</summary>
    private static PidMenuMemory? OpenDemoMemory(int pid)
    {
        var mem = GamePid.OpenMemory(pid, out _);
        return mem is null ? null : new PidMenuMemory(mem, new ProcViewMenuMemory(mem));
    }

    private sealed record PidMenuMemory(IDisposable Owner, ProcViewMenuMemory View) : IDisposable
    {
        public void Dispose() => Owner.Dispose();
    }

    private LiveTickSource MakeMonitorSource(PidBound<PidMenuMemory> demo, int keepPorts, double attachDelaySec)
    {
        // ゲームが終了すると捕捉ループが読み取りを作り直す。前に用意したTick Busを閉じてから次を用意する
        ReleaseMonitorPorts(keepPorts);
        var pid = FindPid();
        demo.For(pid);
        var log = MonitorLog();
        var source = MakeSource(attachDelaySec, log.Write, monitor: true);
        log.Release();
        HookReady?.Invoke(pid);
        return source;
    }

    /// <summary>監視でフックの設定と読み取りの作成が終わったときに呼ぶ。引数はゲームのpid。</summary>
    internal Action<int>? HookReady { get; set; }

    /// <summary>監視がフックの設定に失敗して試し直している最中か。</summary>
    internal Func<bool>? HookRetrying { get; set; }

    /// <summary>監視で読み取りを1回作る間のログ。フックの設定を試し直している間は成功したときだけ行を出す。</summary>
    internal HeldLog MonitorLog() => new(_log, HookRetrying?.Invoke() == true);

    /// <summary>Tick Busの用意、フックの注入、tickの読み取りの作成を続けて行う。走査と監視の両方が使う。</summary>
    private LiveTickSource MakeSource(double attachDelaySec, Action<string> log, bool monitor = false)
    {
        // ゲームが起動し直されていることがあるので毎回探す
        var pid = FindPid();
        var ports = LivePorts.Open(new LivePorts.Options(
            Pid: pid, Log: log, AttachDelaySec: attachDelaySec,
            Host: _o.Host, Sleep: _o.Sleep, OpenBus: _o.OpenBus));
        _ports.Add(ports);
        _openedPorts++;
        log("[tick] tickフック稼働中: " + ports.HookDetail);
        // tickの巻き戻しはHiganRToolのネット対戦で起きる。走査はリプレイの再生なので巻き戻しがない
        var replaceRewinds = monitor && GamePid.HiganRToolLoaded(pid);
        if (replaceRewinds)
            log("[tick] HiganRTool.dllが載っています。ロールバックで戻って進め直したtickは後から来た方で置き換えます"
                + "（記録は" + RewindReplacer.HoldFrames.ToString(CultureInfo.InvariantCulture) + "フレーム遅れて入ります）。");
        return _reading = ports.OpenSource(GamePid.AdonisLoaded(pid), () => GamePid.StillAlive(pid), replaceRewinds);
    }

    /// <summary>監視で用意したTick Busのうち先頭の<paramref name="keepCount"/>個を残して閉じる。</summary>
    private void ReleaseMonitorPorts(int keepCount)
    {
        for (var i = _ports.Count - 1; i >= keepCount; i--)
        {
            try { _ports[i].Dispose(); }
            catch (Exception exc) { _log("警告: 監視の余分な席を手放せません: " + exc.Message); }
            finally { _ports.RemoveAt(i); }
        }
    }

    /// <summary>自動再生に渡すものを作る（<see cref="ScanOne.Options.Parts"/>）。</summary>
    /// <param name="mem">再生中のリプレイのパスを読むためのメモリ。<c>null</c>でもよい。</param>
    public ScanOne.AutoParts AutoParts(int pid, IMenuView view, Func<IInputSink> makeSink,
                                       IMenuMemory? mem, bool noSkip) =>
        new(Pid: pid, View: view, MakeSink: makeSink,
            // 使用中の座標リングをそのまま渡す。閉じるのはDispose
            CoordRing: () => _coordSeat,
            Mem: mem, NoSkip: noSkip, NativeDir: null, Host: _o.Host,
            StillAlive: GamePid.StillAlive);

    /// <summary>ゲームのメモリを開いてリプレイ1本の自動再生に渡すものを作る。</summary>
    /// <remarks>ゲームが起動し直されていることがあるのでリプレイごとに呼ぶ。戻り値の<c>Mem</c>は1本が終わったら呼び出し側が閉じる。</remarks>
    /// <exception cref="ScanSetupFailed">ゲームが動いていないか、メモリを開けない。</exception>
    public (ScanOne.AutoParts Parts, IDisposable? Mem) LiveAutoParts(bool noSkip)
    {
        var pid = FindPid();
        if (pid <= 0) throw new ScanSetupFailed(LivePorts.GameMissing);
        var mem = GamePid.OpenMemory(pid, out var error);
        if (mem is null)
        {
            throw new ScanSetupFailed(
                "エラー: th09.exeを読み取り用として開けません（pid=" + Num(pid)
                + " / Win32 error=" + Num(error) + "）。");
        }
        var menuMem = new ProcViewMenuMemory(mem);
        // キーを送る先はTick Busを用意した後でないと開けないので作る関数を渡す
        var opened = new Opened(mem);
        // ゲームの書き込み位置を読むための共有メモリは捕捉ループとは別に開く。捕捉ループの共有メモリは先に閉じられるので別のスレッドから読むと異常終了する
        TickBusReader? head = null;
        var parts = AutoParts(pid, new LiveMenuView(menuMem), () =>
        {
            head = opened.Add(TickBusReader.OpenVerified(TickBusReader.DefaultName));
            return new TickBusInput(opened.Add(new TickBusChannel()));
        }, menuMem, noSkip);
        return (parts with
        {
            Unread = () => head is { } bus && _reading?.NextIndex is uint next
                ? unchecked(bus.ReadWriteIndex() - next) : null,
        }, opened);
    }

    /// <summary>1本の再生のために開いたものをまとめて、開いたのと逆の順に閉じる。</summary>
    private sealed class Opened(IDisposable first) : IDisposable
    {
        private readonly Stack<IDisposable> _items = new([first]);

        public T Add<T>(T item) where T : IDisposable
        {
            _items.Push(item);
            return item;
        }

        public void Dispose()
        {
            while (_items.Count > 0) _items.Pop().Dispose();
        }
    }

    // 走査の実行

    /// <summary>リプレイを1本走査する（<c>--single</c>と<c>--auto</c>）。</summary>
    /// <param name="replayFiles">バックアップするリプレイ（<c>Repository.CurrentReplayFiles</c>）。</param>
    /// <param name="path">走査するリプレイのファイル（<see cref="ScanTargets.SinglePath"/>）。<c>null</c>なら登録された置き場所のうち実在する最初のもの。</param>
    public static int RunSingle(TextWriter w, ScanArgs a, IReadOnlyList<string> replayFiles,
                                Action<string>? log = null, Options? o = null, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(a);
        var rid = a.Auto ?? a.Single
                  ?? throw new ScanSetupFailed("エラー: --single か --auto を指定してください。");
        var opts = (o ?? new Options()) with { Log = log ?? (o?.Log) };
        return RunWithSwap(w, a, opts, replayFiles, parts =>
        {
            try
            {
                var r = parts.Scan(w, a, rid, a.Auto is not null, log, path);
                return (r.ExitCode, ScanOutcome.FromOne(r.ExitCode, r.Problem));
            }
            catch (OperationCanceledException) when (opts.Cancel.IsCancellationRequested)
            {
                // 再生を始める前のメニュー操作の間に中断された
                w.Write(Lf + "停止の操作を受けたので、再生を始める前に中止しました。" + Lf
                        + ScanProgressLines.StopReasonLine(ScanStopSignal.Reason) + Lf);
                return (0, ScanOutcome.NotRun);
            }
        });
    }

    /// <summary>複数のリプレイを続けて走査する（<c>--batch</c>）。</summary>
    /// <remarks>
    /// バックアップ、書き込みのロック、Layer 0の入れ替えは全体で1回だけ行う。1本ごとにバックアップを取ると長い走査の大半がバックアップの時間になる。
    /// ゲームのセーブデータは最初にバックアップを取り、すべて終わった後に今の中身と比べる（<see cref="ScanSaveData"/>）。
    /// </remarks>
    public static int RunBatch(TextWriter w, ScanArgs a, IReadOnlyList<ScanTarget> targets,
                               IReadOnlyList<string> replayFiles,
                               Action<string>? log = null, Options? o = null)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(targets);
        // 対象がなければここで終わる。先に進むとバックアップを取って前のバックアップを消してしまう
        if (targets.Count == 0)
        {
            w.Write(ScanBatch.NoTargets + "\n");
            return 0;
        }
        var opts = (o ?? new Options()) with { Log = log ?? (o?.Log) };
        // 渡し忘れたときに本物のフォルダへ書かないように既定の置き場所は使わない
        var savePaths = opts.Paths ?? throw new InvalidOperationException(
            "RunBatch には Options.Paths が要ります（セーブデータのバックアップの行き先を既定へ倒さないため）。");
        return ScanSaveData.Around(w, a, savePaths, opts.SaveDataSeams, () => RunWithSwap(w, a, opts, replayFiles, parts =>
        {
            // 修復したコピーを走査し終えた元のリプレイの走査の記録を消す
            parts.ClearSupersededOriginals(w, a, log);
            // どのリプレイともひも付いていない古いマッチのうち、前の走査が残したものを消す。途中で切れたマッチのひも付けも外す（ScanOrphanSweep）
            parts.SweepScanOrphans(w, a, log);
            var r = ScanBatch.Run(new ScanBatch.Options(
                Targets: targets,
                ReplayDir: savePaths.GameReplayDir(),
                // 対象を選んだときのパスを渡す。渡さないとScanOneが置き場所を選び直して--dirで選んだ場所とは別のファイルになることがある
                RunOne: t =>
                {
                    var one = parts.Scan(w, a, t.ReplayId, auto: true, log, t.Path);
                    // 元のリプレイの記録を消すのは修復したコピーを走査できた後
                    if (one.ExitCode == 0 && one.Problem is null) parts.ClearSupersededOriginals(w, a, log);
                    return new ScanBatchItem(one.ExitCode, one.Problem,
                                             Interrupted: string.Equals(one.Capture.Status, CaptureStatus.Interrupted,
                                                                        StringComparison.Ordinal),
                                             HitWindowsLost: CaptureHealth.HitWindowsOverrun(one.Capture));
                },
                Cancel: opts.Cancel,
                MaxMinutes: a.MaxMinutes,
                // ロックは最初に1回だけ取る。取れなければ1本も走査しない
                Exclusive: () => ScanOne.AcquireExclusive(a.Db, null, log),
                Out: w, Log: log,
                // プロセスの一覧を取得できなかったとき（NotProbed）は続ける。ゲームが終了したと誤判定すると長い走査が途中で終わる
                GameAbsent: () => parts.FindPid() == 0));
            return (r.ExitCode, ScanOutcome.FromBatch(r));
        }));
    }

    /// <summary>修復したコピーを走査し終えた元のリプレイの走査の記録を消す。</summary>
    /// <remarks>「空にして走査」では走査の記録が既に空になっているので何もしない。</remarks>
    private int ClearSupersededOriginals(TextWriter w, ScanArgs a, Action<string>? log)
    {
        if (_o.Emptying) return 0;
        var layer0 = _layer0Db is not null && File.Exists(_layer0Db) ? _layer0Db : null;
        return ScanOne.ClearSupersededOriginals(w, a.Db, layer0, log);
    }

    /// <summary>前の走査が残した古いマッチを片付ける（<see cref="ScanOne.SweepScanOrphans"/>）。「空にして走査」では何もしない。</summary>
    private void SweepScanOrphans(TextWriter w, ScanArgs a, Action<string>? log)
    {
        if (_o.Emptying) return;
        var layer0 = _layer0Db is not null && File.Exists(_layer0Db) ? _layer0Db : null;
        ScanOne.SweepScanOrphans(w, a.Db, layer0, log);
    }

    /// <summary>バックアップ、走査、Layer 0の入れ替えを順に行う。1本の走査も一括もこのメソッドを通る。</summary>
    /// <remarks>入れ替えるかは<c>finally</c>で決めるので例外や中断で終わったときも必ず判断する。例外で終わったときは<see cref="ScanOutcome.NotRun"/>のままなので入れ替わらない。</remarks>
    private static int RunWithSwap(TextWriter w, ScanArgs a, Options opts,
                                   IReadOnlyList<string> replayFiles,
                                   Func<CaptureParts, (int ExitCode, ScanOutcome Outcome)> body)
    {
        // 別のプロセスが記録中ならバックアップより先に断る。先にバックアップを取ると時間がかかり、前のバックアップも消える。確実な判定は後でロックを取るときに行う
        if (ScanOne.WriterLockLooksBusy())
        {
            w.Write(ScanOne.WriterBusyReason + Lf);
            return 1;
        }
        var ready = PrepareLayer0(w, opts, !a.NoBackup, replayFiles);
        var outcome = ScanOutcome.NotRun;
        try
        {
            using var parts = Open(opts with
            {
                TickHook = a.TickHook,
                Layer0Db = ready.Destination,
                Layer0Append = ready.Appending,
            });
            var got = body(parts);
            outcome = got.Outcome;
            return got.ExitCode;
        }
        finally
        {
            // 入れ替えなかったときもAfterSwap（Layer 1の作り直し）まで必ず呼ばれる
            Layer0Swap.Settle(w, ready, outcome, opts.AfterSwap);
        }
    }

    /// <summary>用意したものを使ってリプレイを1本走査する。</summary>
    /// <param name="path">走査するリプレイのファイル（<see cref="ScanTarget.Path"/>）。<c>null</c>なら<see cref="ScanOne"/>が実在する最初のファイルを選ぶ。</param>
    public ScanOneResult Scan(TextWriter w, ScanArgs a, long replayId, bool auto,
                              Action<string>? log = null, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(a);
        var paths = _o.Paths ?? TH09.Settings.Paths.Default;
        IDisposable? mem = null;
        try
        {
            // ScanOneが台帳に行を作ってから呼ぶ。ゲームが動いていなくても失敗した記録を台帳に残すため
            Func<ScanOne.AutoParts>? makeParts = null;
            if (auto)
            {
                makeParts = () =>
                {
                    var (made, opened) = LiveAutoParts(a.NoSkip);
                    mem = opened;
                    _drivenPid = made.Pid;
                    return made with { NoDraw = _speed.NoDraw, Fps = _speed.Fps };
                };
            }
            return ScanOne.Run(new ScanOne.Options(
                DbPath: a.Db,
                ReplayId: replayId,
                Layer0Db: _layer0Db,
                Slot: a.Slot,
                Auto: auto,
                Timeout: a.Timeout ?? ScanCommand.TimeoutDefault,
                Speed: a.Speed ?? (a.NoSkip ? "no_skip" : _speed.Label),
                Capture: Capture,
                Windows: _windows,
                MakeParts: makeParts,
                Out: w,
                Log: log,
                Path: path,
                ReplayDir: paths.GameReplayDir(),
                AttachDelaySec: paths.TickHookAttachDelaySec,
                Cancel: _o.Cancel));
        }
        finally
        {
            mem?.Dispose();
        }
    }

    // 後始末

    /// <summary>ゲームの待ちと描画を元に戻し、Tick Bus、被弾窓、座標リングの順に閉じる。</summary>
    /// <remarks>被弾窓は座標リングを読むので先に閉じる。1つを閉じられなくても残りを閉じる。</remarks>
    public void Dispose()
    {
        if (_drivenPid > 0 && GamePid.StillAlive(_drivenPid))
            AutoPlay.RestoreSpeed(_o.Host ?? BusHostSeats.Instance, _drivenPid, _log);
        foreach (var ports in _ports)
        {
            try { ports.Dispose(); }
            catch (Exception exc) { _log("警告: 読み出し機能の席を手放せません: " + exc.Message); }
        }
        _ports.Clear();
        try { _windows.Close(); }
        catch (Exception exc) { _log("警告: 被弾窓を閉じられません: " + exc.Message); }
        try { _coordSeat?.Dispose(); }
        catch (Exception exc) { _log("警告: 座標リングの席を手放せません: " + exc.Message); }
    }

}
