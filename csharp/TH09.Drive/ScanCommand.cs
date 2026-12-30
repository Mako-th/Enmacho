using System.Globalization;
using System.Runtime.Versioning;
using TH09.Record;

using Cols = TH09.Generated.DbColumns;
using static TH09.Drive.DriveText;

namespace TH09.Drive;

/// <summary>引数の誤り（知らないオプション・読めない値・組み合わせの誤り）。終了コードは2。</summary>
public sealed class ScanUsageError : Exception
{
    public ScanUsageError(string message) : base(message) { }
}

/// <summary>走査のコマンドの引数。</summary>
/// <remarks>指定のない値のうち設定や状況で決まるもの（<see cref="Timeout"/>・<see cref="Slot"/>・<see cref="DropOldBackups"/>・<see cref="SaveDataBackup"/>・<see cref="SkipUnrepairedHigan"/>）は<see cref="ScanCommand.Resolve"/>が埋める。</remarks>
/// <param name="Db">本体DBのパス。</param>
/// <param name="Single">この<c>replay_id</c>を1本だけ走査する。再生は利用者が行う。</param>
/// <param name="Auto">この<c>replay_id</c>を1本だけ自動で再生して走査する。</param>
/// <param name="Verify">この<c>replay_id</c>と<paramref name="Session"/>のマッチの内容を比べる。走査はしない。</param>
/// <param name="Slot">リプレイを置くスロット。nullなら25番。開発と検査で使う。</param>
/// <param name="Timeout">1本の記録をあきらめるまでの秒数。</param>
/// <param name="NoSkip">倍速にせず等速で再生する。</param>
/// <param name="Speed">作業履歴に残す倍速の設定。再生の速さは変わらない。</param>
/// <param name="TickHook">onかoff。走査はtickフックがないと動かないのでoffはエラーになる。</param>
/// <param name="Mode">モード。数か表示名をカンマで区切る。</param>
/// <param name="Own">自分のリプレイだけを対象にする。</param>
/// <param name="Limit">一覧や予定に並べる件数。走査する本数は<paramref name="Max"/>で決まる。</param>
/// <param name="Dirs">このフォルダにあるリプレイだけを対象にする。</param>
/// <param name="NoRecurse"><paramref name="Dirs"/>のサブフォルダを含めない。</param>
/// <param name="Chars">1Pか2Pがこのキャラのリプレイだけを対象にする。番号をカンマで区切る。</param>
/// <param name="Difficulty">難易度。数か表示名をカンマで区切る。</param>
/// <param name="MatchKind">対戦区分。語か0〜3の数をカンマで区切る。対戦区分のないリプレイは除かない（<see cref="ScanFilter"/>のMatchKinds）。</param>
/// <param name="MinRecordVersion">Layer 0の記録のバージョンがこの値以上のリプレイを対象から外す。</param>
/// <param name="Run">走査モード。</param>
/// <param name="HideDone"><c>--list</c>に走査済みのリプレイを出さない。</param>
/// <param name="Max">走査する本数の上限。</param>
/// <param name="DryRun">再生せずに予定だけを出す。</param>
/// <param name="NoBackup">走査の前のバックアップを取らない。</param>
/// <param name="Backup">バックアップだけを取る。</param>
/// <param name="DropOldLayer0">Layer 0を入れ替えた後に、退避した古いLayer 0を消す。走査の前のバックアップとは別のもの。</param>
/// <param name="StampLayer0">今のLayer 0に、追記を許す印を付ける。今のLayer 0に追記する走査モードは印がないと始まらない。
/// 走査が自分で印を付けることはなく、バックアップがなければこの指定でも付けない。</param>
/// <param name="DropOldBackups">バックアップを取った後に前のバックアップを消す。<c>--drop-old-backups</c>がなければ設定の<c>backup_keep_one</c>で決まる。
/// 新しいバックアップが前より極端に小さいときは消さない。空のLayer 0をバックアップしたために、中身のある前のバックアップを失うのを防ぐため。</param>
/// <param name="KeepOldBackups">設定に関係なく前のバックアップを消さない。</param>
/// <param name="RemovalForced">利用者が<c>--drop-old-backups</c>を書いたか。trueなら新しいバックアップが極端に小さくても前のバックアップを消す。</param>
/// <param name="DropOldBackupsFirst">空き容量が足りないときに限り、前のバックアップを消してから新しいバックアップを取る。極端に小さくなるときに消さないのは同じ。</param>
/// <param name="HitWindows">被弾窓を記録するか。nullなら設定の値。</param>
/// <param name="HitWindowScopes">遊び方ごとに被弾窓を記録するか。指定した遊び方だけが入る。ほかの遊び方は設定の値になる。</param>
/// <param name="IncludeHigan">HiganRToolのリプレイも対象にする。アプリ本体が設定の<c>scan_include_higan</c>を見て付ける。</param>
/// <param name="IncludeThprac">thpracのリプレイも対象にする。アプリ本体が設定の<c>scan_include_thprac</c>を見て付ける。</param>
/// <param name="SaveDataBackup">一括走査の前にゲームのセーブデータのバックアップを取り、走査の後に比べるか。nullなら設定の<c>scan_save_data_backup</c>。</param>
/// <param name="StopEvent">アプリ本体の停止ボタンが使う名前付きイベントの名前（<see cref="ScanStopSignal"/>）。</param>
/// <param name="SkipUnrepairedHigan">HiganRTool v1.0.0以前で保存して修復していないリプレイを対象から外すか。nullなら設定の<c>scan_skip_unrepaired_higan</c>。</param>
/// <param name="NoDraw">走査中にゲームの音と描画を止めるか。nullなら設定の<c>scan_no_draw</c>。</param>
/// <param name="Fps">走査の速さの上限。0は上限なし。nullなら設定の<c>scan_fps</c>か<c>scan_fps_no_draw</c>。</param>
public sealed record ScanArgs(
    string Db,
    bool List = false,
    long? Single = null,
    long? Auto = null,
    long? Verify = null,
    long? Session = null,
    bool RestoreSlots = false,
    int? Slot = null,
    double? Timeout = null,
    bool NoSkip = false,
    string? Speed = null,
    string? TickHook = null,
    string? Mode = null,
    bool Own = false,
    int MinStages = 0,
    int Limit = ScanTargets.DefaultShow,
    IReadOnlyList<string>? Dirs = null,
    bool NoRecurse = false,
    string? Chars = null,
    string? Difficulty = null,
    string? MatchKind = null,
    int? MinRecordVersion = null,
    ScanRunMode Run = ScanRunMode.AddNew,
    bool HideDone = false,
    string Order = ScanTargets.OrderId,
    int? Max = null,
    bool Batch = false,
    double? MaxMinutes = null,
    bool DryRun = false,
    bool NoBackup = false,
    bool Backup = false,
    bool DropOldLayer0 = false,
    bool StampLayer0 = false,
    bool DropOldBackups = false,
    bool KeepOldBackups = false,
    bool RemovalForced = false,
    bool DropOldBackupsFirst = false,
    bool? HitWindows = null,
    int? HitWindowBefore = null,
    int? HitWindowAfter = null,
    bool? HitWindowQuick = null,
    IReadOnlyDictionary<string, bool>? HitWindowScopes = null,
    bool IncludeHigan = false,
    bool IncludeThprac = false,
    bool? SaveDataBackup = null,
    string? StopEvent = null,
    bool? SkipUnrepairedHigan = null,
    bool? NoDraw = null,
    int? Fps = null)
{
    /// <summary>走査済みのリプレイも走査し直して置き換える走査モードか。</summary>
    /// <remarks><see cref="Run"/>とは別の値にすると「reset-allなのに走査し直さない」のような矛盾した組み合わせができるので、<see cref="Run"/>から求める。</remarks>
    public bool Rescan => Run == ScanRunMode.Rescan;
}

/// <summary>走査のコマンド（<c>--scan</c>）。走査のほかに、一覧・予定・登録・バックアップなども行う。</summary>
/// <remarks>
/// 1. <see cref="Parse"/>が引数を読む。知らない引数や読めない値はエラーにする。既定値で補うと指定が使われていないことに利用者が気づけないため
/// 2. <see cref="Resolve"/>が指定のない値を設定と既定値で埋める
/// 3. <see cref="Run"/>が実行する。走査を始められない理由はバックアップを取ったり走査結果を消したりする前に調べる
/// 4. reset-scansとreset-allなら<see cref="RunReset"/>が走査結果を消す
/// 5. 対象を選んで<see cref="CaptureParts"/>に渡す
/// ゲームの起動・終了・前面化はしない。ゲームへの入力はTick Busだけで送り、OSのキー入力は使わない。
/// </remarks>
[SupportedOSPlatform("windows")]
public static class ScanCommand
{
    /// <summary>走査のコマンドを選ぶ引数。</summary>
    public const string Flag = "--scan";

    /// <summary><c>--timeout</c>の既定値（秒）。走査の速さの上限が低いときは<see cref="TimeoutFor"/>が延ばす。</summary>
    public const double TimeoutDefault = 900.0;

    /// <summary>1本で打ち切るまでに進めるフレーム数。いちばん長いリプレイ（約47万フレーム）より長くしてある。</summary>
    public const double TimeoutFrames = 540000.0;

    /// <summary>走査の速さに合わせた<c>--timeout</c>の既定値（秒）。</summary>
    public static double TimeoutFor(ScanSpeed speed) =>
        speed.Fps == 0 ? TimeoutDefault : Math.Max(TimeoutDefault, TimeoutFrames / speed.Fps);

    /// <summary><c>--no-skip</c>を付けたときの<c>--timeout</c>の既定値（秒）。</summary>
    /// <remarks>等速（60FPS）では1本に数分〜十数分かかり、9面ある対戦などは900秒では途中で打ち切られることがあるため。</remarks>
    public const double TimeoutNoSkip = 1800.0;

    /// <summary><c>--timeout</c>の既定値を変えたことを知らせる行。</summary>
    public const string TimeoutRaised = "--no-skip 指定のため --timeout の既定値を1800秒へ引き上げました。";

    /// <summary>引数と走査モードから<see cref="CaptureParts"/>の設定を作る。</summary>
    /// <remarks>
    /// Layer 0を空から作って入れ替える（Emptying）のはreset-allだけ。ほかの走査モードは今のLayer 0に追記する。
    /// reset-scansも入れ替えない。入れ替えると実プレイのtickが新しいLayer 0に入らず失われるため。
    /// </remarks>
    /// <param name="paths">本体DB・Layer 0・バックアップの置き場所。既定値を付けない。付けると渡し忘れたときに本物のファイルを使ってしまうため。</param>
    /// <param name="sibling">reset-allが隣に作った本体DBのコピー。Layer 0と一緒に入れ替える。nullなら本体DBは入れ替えない。</param>
    internal static CaptureParts.Options CaptureOptions(ScanArgs a, TextWriter w, Action<string> log,
                                                        Paths paths, ResetSiblingDb? sibling = null) =>
        new(Paths: paths,
            MainDbLive: sibling?.Live,
            MainDbScanning: sibling?.Scanning,
            BackupTakenBefore: sibling?.BackupTaken ?? false,
            DropRetired: a.DropOldLayer0,
            Emptying: a.Run is ScanRunMode.ResetAll,
            DropOldBackups: a.DropOldBackups,
            RemovalForced: a.RemovalForced,
            DropOldBackupsFirst: a.DropOldBackupsFirst,
            // 指定のあった値だけを渡す。残りはCapturePartsが設定から読む
            HitWindowOverrides: HitWindowFlags(a),
            NoDraw: a.NoDraw,
            Fps: a.Fps,
            // 入れ替えるかどうかの判断が済んだので、コピーを片付けの対象から外してからLayer 1を作り直す。
            // 本体DBを入れ替えたときはa.Db（コピーの名前）のファイルがもうないので、本体DBの名前で開く
            AfterSwap: (ready, outcome, swap) =>
            {
                sibling?.MarkDecided();
                RebuildLayer1(w, sibling?.Live is { } live ? a with { Db = live } : a, ready, outcome, swap, log);
            },
            // 設定のフォルダのゲームだけに接続する。リプレイを置くスロットもそのフォルダにあるので、別のフォルダのゲームでは再生できない
            SelectByGameDir: true,
            GameDir: paths.ReadGameDir());

    /// <summary>引数で指定した被弾窓の設定。1つも指定がなければnull。</summary>
    private static HitWindowOverrides? HitWindowFlags(ScanArgs a) =>
        a.HitWindows is null && a.HitWindowBefore is null && a.HitWindowAfter is null
        && a.HitWindowQuick is null && a.HitWindowScopes is null
            ? null
            : new HitWindowOverrides(a.HitWindows, a.HitWindowBefore, a.HitWindowAfter,
                                     a.HitWindowQuick, a.HitWindowScopes);

    /// <summary>被弾窓を記録するか（設定の<c>hit_windows</c>）。</summary>
    /// <remarks>被弾窓のオプションの名前は設定の鍵の下線をハイフンに替えたもの。アプリ本体の<c>ScanSettings</c>が渡すオプションとそろえる。</remarks>
    public const string HitWindowsFlag = "--hit-windows";

    /// <summary>被弾（起点）の前を何tick記録するか（設定の<c>hit_window_before</c>）。カットインなどで盤面が止まっている間のtickは数えない（VALID tick）。</summary>
    public const string HitWindowBeforeFlag = "--hit-window-before";

    /// <summary>被弾（起点）の後を何tick記録するか（設定の<c>hit_window_after</c>）。数え方は<see cref="HitWindowBeforeFlag"/>と同じ。</summary>
    public const string HitWindowAfterFlag = "--hit-window-after";

    /// <summary>クイックカードアタックも被弾窓の起点にするか（設定の<c>hit_window_quick</c>）。</summary>
    public const string HitWindowQuickFlag = "--hit-window-quick";

    /// <summary>遊び方ごとに被弾窓を記録するか（設定の<c>hit_window_scopes</c>）。<c>net=off,story=on</c>のように書く。</summary>
    public const string HitWindowScopesFlag = "--hit-window-scopes";

    /// <summary>HiganRToolのリプレイも対象にする（設定の<c>scan_include_higan</c>）。</summary>
    public const string IncludeHiganFlag = "--include-higan";

    /// <summary>thpracのリプレイも対象にする（設定の<c>scan_include_thprac</c>）。</summary>
    public const string IncludeThpracFlag = "--include-thprac";

    /// <summary>セーブデータのバックアップを取るか。この実行だけ設定の<c>scan_save_data_backup</c>より優先する。</summary>
    public const string SaveDataBackupFlag = "--save-data-backup";

    /// <summary>HiganRTool v1.0.0以前で保存して修復していないリプレイを外すか。この実行だけ設定の<c>scan_skip_unrepaired_higan</c>より優先する。</summary>
    public const string SkipUnrepairedHiganFlag = "--skip-unrepaired-higan";

    /// <summary>走査中にゲームの音と描画を止めるか。この実行だけ設定の<c>scan_no_draw</c>より優先する。</summary>
    public const string NoDrawFlag = "--no-draw";

    /// <summary>走査の速さの上限（fps）。0は上限なし。この実行だけ設定の<c>scan_fps</c>と<c>scan_fps_no_draw</c>より優先する。</summary>
    public const string FpsFlag = "--fps";

    /// <summary>停止の合図に使うイベントの名前を渡す。アプリ本体が走査を起動するたびに付ける。</summary>
    public const string StopEventFlag = "--stop-event";

    private static readonly string[] Orders =
        [ScanTargets.OrderId, ScanTargets.OrderSize, ScanTargets.OrderMtime];

    /// <summary>オンとオフを表す値。先頭がオン。</summary>
    public static readonly string[] OnOffWords = ["on", "off"];

    private static readonly string[] TickHooks = ["on", "off"];

    // 引数のパース

    /// <summary>引数を読む。</summary>
    /// <exception cref="ScanUsageError">知らないオプション・値がない・読めない値・走査モードを2つ選んだ。</exception>
    public static ScanArgs Parse(string[] argv, Paths? paths = null)
    {
        ArgumentNullException.ThrowIfNull(argv);
        var p = paths ?? Paths.Default;
        var a = new ScanArgs(Db: p.MainDb);
        var dirs = new List<string>();
        // 引数で選ばれた走査モード。指定がないのと--run newを指定したのとを区別するため、aとは別に持つ
        ScanRunMode? chosen = null;
        string? chosenBy = null;
        for (var i = 0; i < argv.Length; i++)
        {
            var (name, inline) = Split(argv[i]);
            ScanRunMode Choose(ScanRunMode mode, string flag)
            {
                // 同じ走査モードなら2回選んでもよい（--run rescan --rescan）
                if (chosen is ScanRunMode already && already != mode)
                {
                    throw new ScanUsageError(
                        "走り方は1つだけです（" + chosenBy + "と" + flag + "の両方が来ました）。");
                }
                chosen = mode;
                chosenBy = flag;
                return mode;
            }
            string Next()
            {
                if (inline is not null) return inline;
                if (i + 1 >= argv.Length) throw new ScanUsageError("値がありません: " + name);
                return argv[++i];
            }
            void NoValue()
            {
                if (inline is not null)
                    throw new ScanUsageError("値を取らないオプションです: " + name);
            }
            switch (name)
            {
                case "--db": a = a with { Db = Next() }; break;
                case "--list": NoValue(); a = a with { List = true }; break;
                case "--single": a = a with { Single = Int64(name, Next()) }; break;
                case "--auto": a = a with { Auto = Int64(name, Next()) }; break;
                case "--verify": a = a with { Verify = Int64(name, Next()) }; break;
                case "--session": a = a with { Session = Int64(name, Next()) }; break;
                case "--restore-slots": NoValue(); a = a with { RestoreSlots = true }; break;
                case "--slot": a = a with { Slot = Int32(name, Next()) }; break;
                case "--timeout": a = a with { Timeout = Double(name, Next()) }; break;
                case "--no-skip": NoValue(); a = a with { NoSkip = true }; break;
                case "--speed": a = a with { Speed = Next() }; break;
                case "--tick-hook": a = a with { TickHook = Choice(name, Next(), TickHooks) }; break;
                // 文字列のまま持ち、SharedFilterが数に直す（--chars・--difficulty・--match-kindも同じ）
                case "--mode": a = a with { Mode = Next() }; break;
                case "--own": NoValue(); a = a with { Own = true }; break;
                case "--min-stages": a = a with { MinStages = Int32(name, Next()) }; break;
                case "--limit": a = a with { Limit = Int32(name, Next()) }; break;
                case "--dir": dirs.Add(Next()); break;
                case "--no-recurse": NoValue(); a = a with { NoRecurse = true }; break;
                case "--chars": a = a with { Chars = Next() }; break;
                case "--difficulty": a = a with { Difficulty = Next() }; break;
                case "--match-kind": a = a with { MatchKind = Next() }; break;
                case "--min-record-version":
                    a = a with { MinRecordVersion = Int32(name, Next() ) }; break;
                // --rescanは--run rescanと同じ。別の走査モードも選んでいればエラーにする
                case ScanRunModes.Flag:
                    a = a with { Run = Choose(ScanRunModes.Parse(Next()), name) }; break;
                case "--rescan":
                    NoValue(); a = a with { Run = Choose(ScanRunMode.Rescan, name) }; break;
                case ScanCommand.IncludeHiganFlag: NoValue(); a = a with { IncludeHigan = true }; break;
                case ScanCommand.IncludeThpracFlag: NoValue(); a = a with { IncludeThprac = true }; break;
                case ScanCommand.SaveDataBackupFlag:
                    a = a with { SaveDataBackup = OnOff(name, Next()) }; break;
                case ScanCommand.SkipUnrepairedHiganFlag:
                    a = a with { SkipUnrepairedHigan = OnOff(name, Next()) }; break;
                case ScanCommand.NoDrawFlag:
                    a = a with { NoDraw = OnOff(name, Next()) }; break;
                case ScanCommand.FpsFlag:
                    a = a with { Fps = FpsLimit(name, Next()) }; break;
                case ScanCommand.StopEventFlag: a = a with { StopEvent = Next() }; break;
                case "--hide-done": NoValue(); a = a with { HideDone = true }; break;
                case "--order": a = a with { Order = Choice(name, Next(), Orders) }; break;
                case "--max": a = a with { Max = Int32(name, Next()) }; break;
                case "--batch": NoValue(); a = a with { Batch = true }; break;
                case "--max-minutes": a = a with { MaxMinutes = Double(name, Next()) }; break;
                case "--dry-run": NoValue(); a = a with { DryRun = true }; break;
                case "--no-backup": NoValue(); a = a with { NoBackup = true }; break;
                case Layer0Swap.DropOldFlag:
                    NoValue(); a = a with { DropOldLayer0 = true }; break;
                case "--backup": NoValue(); a = a with { Backup = true }; break;
                // 値をon / offで書かせる。オフにするだけのオプションだと設定がオフのときにこの実行だけオンにできない
                case ScanCommand.HitWindowsFlag:
                    a = a with { HitWindows = OnOff(name, Next()) }; break;
                case ScanCommand.HitWindowBeforeFlag:
                    a = a with { HitWindowBefore = Int32(name, Next()) }; break;
                case ScanCommand.HitWindowAfterFlag:
                    a = a with { HitWindowAfter = Int32(name, Next()) }; break;
                case ScanCommand.HitWindowQuickFlag:
                    a = a with { HitWindowQuick = OnOff(name, Next()) }; break;
                case ScanCommand.HitWindowScopesFlag:
                    a = a with { HitWindowScopes = Scopes(name, Next()) }; break;
                case Layer0StampCommand.Flag:
                    NoValue(); a = a with { StampLayer0 = true }; break;
                case ScanBackup.DropOldBackupsFlag:
                    // 利用者がはっきり指定したので新しいバックアップが極端に小さくても消す
                    NoValue(); a = a with { DropOldBackups = true, RemovalForced = true }; break;
                case ScanBackup.KeepOldBackupsFlag:
                    NoValue(); a = a with { KeepOldBackups = true }; break;
                // アプリ本体が空きが足りないという確認で「はい」を選ばれたときに付ける。RemovalForcedは立てない
                case ScanBackup.DropOldBackupsFirstFlag:
                    NoValue(); a = a with { DropOldBackupsFirst = true }; break;
                default:
                    throw new ScanUsageError("知らない引数です: " + argv[i]);
            }
        }
        // 「消さない」と「消す」の両方があると、空きが足りないときに消さないはずのバックアップが消える
        if (a.KeepOldBackups && (a.DropOldBackups || a.DropOldBackupsFirst))
            throw new ScanUsageError(ScanBackup.KeepOldBackupsFlag + " は " + ScanBackup.DropOldBackupsFlag
                                     + " ・ " + ScanBackup.DropOldBackupsFirstFlag + " と一緒に指定できません");
        return dirs.Count == 0 ? a : a with { Dirs = dirs };
    }

    /// <summary>指定のない値を設定と既定値で埋め、スロットの番号が範囲内か調べる。</summary>
    /// <exception cref="ScanSetupFailed">スロットの番号が範囲外。引数の誤りの2ではなく終了コード1で終わる。</exception>
    public static ScanArgs Resolve(ScanArgs a, Paths? paths = null, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(a);
        var p = paths ?? Paths.Default;
        if (a.Timeout is null)
        {
            if (a.NoSkip)
            {
                a = a with { Timeout = TimeoutNoSkip };
                log?.Invoke(TimeoutRaised);
            }
            else
            {
                a = a with { Timeout = TimeoutFor(SpeedFor(a, p)) };
            }
        }
        if (a.Slot is null) a = a with { Slot = Paths.ReplayScanSlot };
        // 両方とも書いたときは--drop-old-backupsを優先する
        if (!a.DropOldBackups && !a.KeepOldBackups)
        {
            a = a with { DropOldBackups = ConfigStore.Load(p.ConfigPath).BackupKeepOne };
        }
        a = a with { SaveDataBackup = a.SaveDataBackup ?? ConfigStore.Load(p.ConfigPath).ScanSaveDataBackup };
        a = a with { SkipUnrepairedHigan = a.SkipUnrepairedHigan ?? ConfigStore.Load(p.ConfigPath).ScanSkipUnrepairedHigan };
        if (a.Slot < ReplaySlots.SlotMin || a.Slot > ReplaySlots.SlotMax)
        {
            throw new ScanSetupFailed(
                "エラー: --slot は" + Num(ReplaySlots.SlotMin) + "〜"
                + Num(ReplaySlots.SlotMax) + "です。");
        }
        return a;
    }

    /// <summary>この実行の走査の速さ。引数の指定がなければ設定の値を使う。</summary>
    private static ScanSpeed SpeedFor(ScanArgs a, Paths paths) =>
        ScanSpeed.From(ConfigStore.Load(paths.ConfigPath), a.NoDraw, a.Fps);

    /// <summary>引数を<c>名前=値</c>の行にする。検査が期待値と比べる。</summary>
    /// <remarks>検査の期待値にある項目だけを同じ順に出す。後から足したオプションを入れると一致しなくなる。</remarks>
    public static IReadOnlyList<string> Describe(ScanArgs a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return
        [
            "db=" + a.Db,
            "list=" + Bit(a.List),
            "single=" + Opt(a.Single),
            "auto=" + Opt(a.Auto),
            "verify=" + Opt(a.Verify),
            "session=" + Opt(a.Session),
            "restore_slots=" + Bit(a.RestoreSlots),
            "slot=" + Opt(a.Slot),
            "timeout=" + (a.Timeout is double t ? t.ToString("R", Inv) : "-"),
            "no_skip=" + Bit(a.NoSkip),
            "speed=" + (a.Speed ?? "-"),
            "tick_hook=" + (a.TickHook ?? "-"),
            "mode=" + (a.Mode ?? "-"),
            "own=" + Bit(a.Own),
            "min_stages=" + Num(a.MinStages),
            "limit=" + Num(a.Limit),
            "dir=" + string.Join("|", a.Dirs ?? []),
            "no_recurse=" + Bit(a.NoRecurse),
            "chars=" + (a.Chars ?? "-"),
            "min_record_version=" + Opt(a.MinRecordVersion),
            "rescan=" + Bit(a.Rescan),
            "hide_done=" + Bit(a.HideDone),
            "order=" + a.Order,
            "max=" + Opt(a.Max),
            "batch=" + Bit(a.Batch),
            "max_minutes=" + (a.MaxMinutes is double m ? m.ToString("R", Inv) : "-"),
            "dry_run=" + Bit(a.DryRun),
        ];
    }

    // 走査モードごとの分岐

    /// <summary>引数のとおりに実行する。</summary>
    /// <returns>終了コード。</returns>
    /// <param name="saveDataSeams">セーブデータのバックアップの差し替え（検査用）。</param>
    /// <param name="cancel">停止の合図（<see cref="ScanStopSignal"/>）。走査中の1本をやめて後始末をしてから終わる。</param>
    /// <param name="gamePick">接続するゲームを選ぶ関数（検査用）。nullなら<see cref="GamePid.PickInFolder"/>。走査するときも同じ関数を使う。</param>
    public static int Run(TextWriter w, ScanArgs a, Action<string>? log = null, Paths? paths = null,
                          ScanSaveData.Seams? saveDataSeams = null, CancellationToken cancel = default,
                          Func<string?, FolderPick>? gamePick = null)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(a);
        // reset-allが隣に作った本体DBのコピーは、入れ替えるかどうかの判断まで進まずに終わったときだけ消す。
        // 判断した後なら、入れ替えなかったコピーも走査したLayer 0と組で残す。利用者が中身を確認できるようにするため
        var sibling = new ResetSiblingDb();
        try
        {
            return RunCore(w, a, log, paths, sibling, saveDataSeams, cancel, gamePick);
        }
        finally
        {
            sibling.CleanUpUnused(w);
        }
    }

    private static int RunCore(TextWriter w, ScanArgs a, Action<string>? log, Paths? paths,
                               ResetSiblingDb sibling, ScanSaveData.Seams? saveDataSeams,
                               CancellationToken cancel,
                               Func<string?, FolderPick>? gamePick = null)
    {
        log ??= ReplaySlots.DefaultLog;
        // 置き場所はここで一度だけ決める。この先でPaths.Defaultを使うと別の置き場所を渡されたときも本物のバックアップやLayer 0に書いてしまう
        var effectivePaths = paths ?? Paths.Default;

        // 本体DBを開かない処理
        if (a.RestoreSlots)
        {
            // 新規走査の入れ替えが途中で終わっていれば一緒に戻す
            SwapJournal.Recover(effectivePaths.Layer0Db, line => w.Write(line + Lf));
            return ScanOne.RestoreSlots(w, effectivePaths.GameReplayDir()
                ?? throw new ScanSetupFailed("エラー: ゲームのreplayフォルダが見つかりません。"), log);
        }
        if (a.StampLayer0)
            return Layer0StampCommand.Run(w, Layer0StampCommand.Plan(effectivePaths), a.DryRun);

        var lookingOnly = a.DryRun || a.List || a.Verify is not null;
        var importOnly = a.Run is ScanRunMode.ImportOnly;
        // 設定を読めないまま始めると、除外するリプレイや自分の名前の設定が使われない
        if (!lookingOnly && (a.Batch || a.Single is not null || a.Auto is not null || a.Backup || importOnly)
            && SettingsSource.StartRefusal(importOnly ? "登録" : "走査", effectivePaths.ConfigPath) is { } unreadable)
            throw new ScanSetupFailed(unreadable);
        var plan = ScanRunModes.Plan(a.Run, paths);
        // 実行できない走査モードなら、何を消すかの予定を見せてから断る。予定や一覧を出すだけの実行は断らない
        var reading = a.DryRun || a.List || a.Verify is not null || a.Backup;
        if (!reading && plan.Blocked is { } why)
        {
            ScanRunModes.Describe(w, plan, null, effectivePaths);
            w.Write(why + Lf);
            return 1;
        }
        // 登録だけを行って終わる。Layer 0にもゲームにも触らない
        if (!reading && a.Run == ScanRunMode.ImportOnly)
        {
            if (!NonDefaultDb(a.Db, effectivePaths)
                && SwapRefusal(effectivePaths, "一括登録しません", line => w.Write(line + Lf)) is { } refused)
            {
                w.Write(refused + Lf);
                return 1;
            }
            // --dirがあればその中だけを登録し、なければ監視先の全部を登録する
            WatchCommand.ImportExisting(w, a.Db, paths, a.Dirs, a.NoRecurse);
            return 0;
        }
        // 何をするかの指定がなければ使い方を出す。初めて使うときは本体DBがなく「本体DBを開けません」が先に出てしまうので、開く前に調べる
        if (!reading && !a.Batch && a.Single is null && a.Auto is null)
        {
            Help(w);
            return 1;
        }
        // --dbを変えてもLayer 0とバックアップの置き場所は変わらない。そのまま走査すると本物のLayer 0に別の本体DBの記録を書いてしまうので断る。
        // --backupも本物のバックアップを書き、前のバックアップを消すことがあるので断る。予定・一覧・突合だけの実行は断らない
        var readingOnly = a.DryRun || a.List || a.Verify is not null;
        if (!readingOnly && (a.Batch || a.Single is not null || a.Auto is not null || a.Backup)
            && NonDefaultDb(a.Db, effectivePaths))
        {
            w.Write("エラー: --db を既定と違う場所にしたときは走査しません"
                    + "（Layer 0・バックアップ・ログの行き先は既定の場所のままなので）。" + Lf);
            return 2;
        }
        if (!readingOnly && (a.Batch || a.Single is not null || a.Auto is not null || a.Backup)
            && SwapRefusal(effectivePaths, "走査しません", line => w.Write(line + Lf)) is { } pending)
        {
            w.Write(pending + Lf);
            return 1;
        }
        // 動いているのが別のフォルダのゲームだけならここで断る。バックアップを取ったり走査結果を消したりする前なので、断っても何も変わらない。
        // 設定にゲームのフォルダがなければ名前だけで選ぶ
        if (!readingOnly && (a.Batch || a.Single is not null || a.Auto is not null))
        {
            var gameDir = effectivePaths.ReadGameDir();
            var picked = (gamePick ?? GamePid.PickInFolder)(gameDir);
            if (GamePid.Refusal(picked, gameDir) is { } folderRefusal)
                throw new ScanSetupFailed(folderRefusal);
            // ゲームが動いていないと、走査結果を消しただけで終わってしまう
            if (picked.Kind == FolderPickKind.Absent
                && plan.Mode is ScanRunMode.ResetScans or ScanRunMode.ResetAll)
                throw new ScanSetupFailed(LivePorts.GameMissing);
        }
        // RunResetが空の本体DBを作るので、その前に調べる。
        // 監視もリプレイを登録せずに本体DBだけを作る。そのためファイルの有無ではなく登録が0件かどうかを見る
        var dbMissing = ReplaysEmpty(a.Db);
        // 登録していないリプレイがあれば走査を始めない。走査結果を消した後に断ると消えただけで終わってしまう
        if (CheckRegistered(w, a, plan, dbMissing, effectivePaths) is int stop)
            return stop;
        // 走査結果は対象を選ぶ前に消す。後で消すとreset-allでは登録し直す前のreplay_idを対象に選んでしまう
        if (!reading && plan.Mode is ScanRunMode.ResetScans or ScanRunMode.ResetAll
            && (a.Batch || a.Single is not null || a.Auto is not null))
        {
            // reset-scansは今のLayer 0に追記する。追記を許す印がないと走査できないので、消す前に調べる
            if (plan.Mode == ScanRunMode.ResetScans) CaptureParts.RequireStamp(effectivePaths.Layer0Db);
            // 1本だけの走査では、走査するファイルがあるかも消す前に調べる。
            // reset-allでは調べない。空にするのはコピーなので元の本体DBは残り、登録し直すとreplay_idも変わるため
            if (plan.Mode == ScanRunMode.ResetScans && (a.Auto ?? a.Single) is long onlyId)
            {
                using var before = RecordDb.OpenReadOnly(a.Db);
                if (before is not null)
                    ScanTargets.RequireSingleFile(before.Connection, onlyId, a.Dirs, !a.NoRecurse);
            }
            // セーブデータのバックアップを取れそうにないときも、走査結果を消す前に終わる
            if (ScanSaveData.Preflight(w, a, effectivePaths, saveDataSeams) is int preflight) return preflight;
            var reset = RunReset(w, a, plan, effectivePaths, log, sibling, cancel);
            if (reset.Code is int code) return code;
            a = reset.Args;
        }

        using var db = RecordDb.OpenReadOnly(a.Db);
        if (db is null)
        {
            w.Write("エラー: 本体DBを開けません: " + a.Db + "\n");
            return 1;
        }
        var conn = db.Connection;
        // バックアップするリプレイの一覧は本体DBにしかない
        if (a.Backup)
            return RunBackup(w, a, ScanTargets.ReplayFilesFor(conn, effectivePaths), effectivePaths);
        var replayDir = effectivePaths.GameReplayDir();
        var shared = SharedFilter(a);
        // 監視先の外にあるリプレイは登録されていないことが多い。対象が0件になったときに理由が分かるよう知らせる
        if (shared.Dirs is { Count: > 0 } checkDirs)
        {
            var watchRoots = effectivePaths.ReplayWatchDirs();
            foreach (var dir in checkDirs)
            {
                if (!ScanTargets.UnderAnyWatchRoot(dir, watchRoots))
                    w.Write("このフォルダは登録の元に入っていません（設定の「基本」タブで追加できます）: "
                            + dir + Lf);
            }
        }

        if (a.DryRun)
        {
            // 走査する本数の上限は--max。--limitは表示する件数の上限なので対象選びには使わない
            var batch = ScanTargets.ForBatch(shared, plan.IncludesDone, a.Max);
            // 登録だけの走査モードで「対象N件」と出すと走査すると誤解されるので対象を選ばない
            ScanTargets.SelectionCounts? counts = null;
            IReadOnlyList<ScanTarget> targets;
            if (plan.Capture)
            {
                targets = ScanTargets.SelectTargets(conn, batch, log, out var c);
                counts = c;
            }
            else
            {
                targets = [];
            }
            ScanRunModes.Describe(w, plan, shared, effectivePaths);
            if (counts is { } cnt && targets.Count == 0)
                w.Write(ScanTargets.DescribeZeroCounts(cnt) + Lf);
            if (counts is { } drops && ScanTargets.DescribeTrailerDrops(drops) is { } dropLine)
                w.Write(dropLine + Lf);
            if (counts is { } skipped && ScanTargets.DescribeUnrepairedDrops(skipped) is { } skipLine)
                w.Write(skipLine + Lf);
            var scanPlan = ScanTargets.WriteDryRun(w, targets, batch, plan.IncludesDone, a.Limit,
                                                    a.Slot!.Value, replayDir, plan,
                                                    SpeedFor(a, effectivePaths));
            // 要約の行を最後に出すため、セーブデータのバックアップの予定はその前に出す
            w.Write(ScanSaveData.PlanLine(a, effectivePaths) + Lf);
            // アプリ本体が「走査の予定」のウィンドウに出すために読む行。書式はScanProgressLinesで決める
            w.Write(ScanProgressLines.ScanPlanLine(scanPlan.TargetCount, scanPlan.DoneNote,
                                                    scanPlan.Hours, scanPlan.CopyCount,
                                                    scanPlan.InSlotCount) + "\n");
            return 0;
        }
        if (a.Batch)
        {
            // 対象が0件で終わっても、指定された条件がログに残るようにする
            ScanRunModes.Describe(w, plan, shared, effectivePaths);
            var batchTargets = ScanTargets.SelectTargets(
                conn, ScanTargets.ForBatch(shared, plan.IncludesDone, a.Max), log, out var batchCounts);
            if (batchTargets.Count == 0)
                w.Write(ScanTargets.DescribeZeroCounts(batchCounts) + Lf);
            if (ScanTargets.DescribeTrailerDrops(batchCounts) is { } batchDropLine)
                w.Write(batchDropLine + Lf);
            if (ScanTargets.DescribeUnrepairedDrops(batchCounts) is { } batchSkipLine)
                w.Write(batchSkipLine + Lf);
            var batchFiles = ScanTargets.ReplayFilesFor(conn, effectivePaths);
            // 走査の前に本体DBを閉じる。reset-allは走査の後にこの本体DBの名前を変えて入れ替えるが、Windowsでは開いているファイルの名前を変えられない
            db.Dispose();
            return CaptureParts.RunBatch(
                w, a, batchTargets, batchFiles, log,
                CaptureOptions(a, w, log, effectivePaths, sibling)
                    with { SaveDataSeams = saveDataSeams, Cancel = cancel, PickGame = gamePick });
        }
        if (a.List)
        {
            var targets = ScanTargets.SelectTargets(
                conn, ScanTargets.ForList(shared, plan.IncludesDone, a.HideDone, a.Limit), log);
            // 登録だけの走査モードでも一覧は出す。条件のとおりに絞れているかを確認できるようにするため
            ScanRunModes.Describe(w, plan, shared, effectivePaths);
            ScanTargets.WriteList(w, targets, replayDir);
            return 0;
        }
        if (a.Verify is long rid)
        {
            if (a.Session is not long sid)
                throw new ScanSetupFailed("エラー: --verify は --session と併用してください。");
            return ScanOne.Verify(w, conn, rid, sid);
        }
        if (a.Single is not null || a.Auto is not null)
        {
            var singleFiles = ScanTargets.ReplayFilesFor(conn, effectivePaths);
            var singlePath = ScanTargets.SinglePath(conn, (a.Auto ?? a.Single)!.Value, a.Dirs, !a.NoRecurse);
            db.Dispose();      // 理由は上の一括走査と同じ
            return CaptureParts.RunSingle(w, a, singleFiles, log,
                                          CaptureOptions(a, w, log, effectivePaths, sibling)
                                              with { Cancel = cancel, PickGame = gamePick },
                                          singlePath);
        }
        Help(w);
        return 1;
    }

    /// <summary>引数から対象を絞る条件を作る。</summary>
    /// <remarks>走査済みを除くかと本数の上限は入れない。<see cref="ScanTargets.ForBatch"/>か<see cref="ScanTargets.ForList"/>で入れる。</remarks>
    internal static ScanFilter SharedFilter(ScanArgs a) => new(
        Dirs: a.Dirs, Recurse: !a.NoRecurse, Modes: ScanTargets.ModesArg(a.Mode), Own: a.Own,
        MinStages: a.MinStages, Order: a.Order, Chars: ScanTargets.CharsArg(a.Chars),
        Difficulties: ScanTargets.DifficultyArg(a.Difficulty),
        MatchKinds: ScanTargets.MatchKindsArg(a.MatchKind),
        MinRecordVersion: a.MinRecordVersion,
        IncludeHigan: a.IncludeHigan, IncludeThprac: a.IncludeThprac,
        SkipUnrepairedHigan: a.SkipUnrepairedHigan ?? ConfigStore.ScanSkipUnrepairedHiganDefault,
        FailedLast: true);

    /// <summary>走査を始める前に、登録していないリプレイや本体DBがないことを調べて知らせる。</summary>
    /// <remarks>
    /// 登録していないリプレイが1本でもあれば、走査を始めずに終了コード10で終わる。アプリ本体はこの終了コードか出力の行を見て画面で案内する。
    /// 走査の中では登録しない。バックアップより先に本体DBの行が増え、登録の進み具合も走査の画面に混ざるため。登録はアプリ本体が走査の前に一括登録（import-only）で済ませる。
    /// 調べるのは一括走査と予定（<c>--dry-run</c>）だけ。登録もする走査モード（reset-allとimport-only）では数えない。
    /// </remarks>
    /// <param name="missing"><see cref="ReplaysEmpty"/>の結果。走査結果を消す前に調べたものを渡す。</param>
    /// <param name="count">登録していないリプレイを数える関数（検査用）。nullなら<see cref="UnregisteredReplays"/>で数える。</param>
    /// <returns>走査を始めないなら終了コード。始めてよければnull。</returns>
    internal static int? CheckRegistered(TextWriter w, ScanArgs a, ScanRunPlan plan, bool missing,
                                         Paths paths, Func<int>? count = null)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(paths);
        if (plan.ImportReplays)
        {
            if (!missing || !a.DryRun) return null;
            w.Write("本体DB: " + a.Db + Lf);
            w.Write((File.Exists(a.Db)
                        ? "リプレイがまだ登録されていません。開始すると登録"
                        : "本体DBがまだありません。開始するとDBを作成し、リプレイを登録")
                    + (plan.Capture ? "してから走査します。" : "します。") + Lf);
            return 1;
        }
        if (!plan.Capture || !(a.Batch || a.DryRun)) return null;
        // --dbを変えたときは数えない。監視先は既定の置き場所のもので、指定された本体DBとは関係がない
        var counted = !NonDefaultDb(a.Db, paths);
        var unregistered = !counted ? 0
            : count?.Invoke() ?? UnregisteredReplays.Find(a.Db, paths, a.Dirs, a.NoRecurse).Count;
        if (unregistered > 0)
        {
            w.Write(ScanProgressLines.UnregisteredLine(unregistered) + Lf);
            return ScanProgressLines.UnregisteredExitCode;
        }
        // 本体DBがあれば登録が0件でも続ける。対象が0件になり、その理由が出る
        if (!missing || File.Exists(a.Db)) return null;
        // 走査は本体DBを新しく作らないので、続けても開けない
        w.Write("本体DB: " + a.Db + Lf);
        w.Write("本体DBがまだありません。"
                + (counted ? "対象のフォルダに登録できるリプレイもありません。"
                           : "--db を既定と違う場所にしたので、対象のフォルダは数えていません。先に --run import-only で登録してください。")
                + Lf);
        return 1;
    }

    /// <summary>本体DBに登録されたリプレイが1本もないかどうか。本体DBがない・開けない・<c>replays</c>表がないときも1本もないとみなす。</summary>
    internal static bool ReplaysEmpty(string db)
    {
        ArgumentException.ThrowIfNullOrEmpty(db);
        if (!File.Exists(db)) return true;
        using var ro = RecordDb.OpenReadOnly(db);
        if (ro is null) return true;
        if (!ro.TableNames().Contains(Cols.Replays.Table, StringComparer.Ordinal)) return true;
        using var cmd = ro.Connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM " + Cols.Replays.Table;
        return Convert.ToInt64(cmd.ExecuteScalar(), Inv) == 0;
    }

    /// <summary>バックアップだけを取る（<c>--backup</c>）。予定を出してから取る。</summary>
    /// <param name="replayFiles">バックアップするリプレイ。ゲームのreplayフォルダの外にあるものも含む。</param>
    private static int RunBackup(TextWriter w, ScanArgs a, IReadOnlyList<string> replayFiles,
                                 Paths paths)
    {
        var plan = ScanBackup.Plan(BackupOptions(a, replayFiles, paths));
        if (a.DryRun)
        {
            ScanBackup.Describe(w, plan);
            w.Write("**バックアップは取っていません。**\n");
            return 0;
        }
        ScanBackup.Run(w, plan);
        return 0;
    }

    /// <summary>引数からバックアップの設定を作る。</summary>
    /// <param name="paths">バックアップの置き場所。既定値を付けない理由は<see cref="CaptureOptions"/>と同じ。</param>
    internal static ScanBackup.Options BackupOptions(ScanArgs a, IReadOnlyList<string> replayFiles,
                                                      Paths paths) =>
        new(paths, ReplayFiles: replayFiles, DropOldBackups: a.DropOldBackups,
            RemovalForced: a.RemovalForced, DropOldBackupsFirst: a.DropOldBackupsFirst);

    /// <summary>reset-scansとreset-allで、対象を選ぶ前に走査結果を消す。</summary>
    /// <remarks>
    /// 1. 本体DBに書くロックを取る。走査の間は持たず、消し終えたら返す
    /// 2. 消す前の状態のバックアップを取る（<c>--no-backup</c>なら取らない）
    /// 3. reset-allなら本体DBのコピーを隣に作り、この先はコピーを使う
    /// 4. 消す件数を出してから消す
    /// 5. reset-allならリプレイを登録し直す
    /// reset-allで今の本体DBを先に空にすると、途中で失敗したときに本体DBだけが空でLayer 0は古いままになる。そのためコピーを空にして走査し、最後まで終わったらLayer 0と一緒に入れ替える（<see cref="Layer0Swap.Finish"/>）。
    /// reset-scansは今の本体DBとLayer 0から走査で作った分だけを消す。Layer 0を作り直すと実プレイのtickが失われるため。
    /// </remarks>
    /// <param name="sibling">reset-allが作るコピーの名前を入れる。reset-scansでは使わない。</param>
    /// <returns>Code = ここで終わるなら終了コード、続けるならnull。
    /// Args = この先で使う引数。もう一度バックアップを取らないよう<see cref="ScanArgs.NoBackup"/>をtrueにする。reset-allでは<see cref="ScanArgs.Db"/>もコピーのパスに変える。</returns>
    private static (int? Code, ScanArgs Args) RunReset(TextWriter w, ScanArgs a, ScanRunPlan plan,
                                                        Paths paths, Action<string> log,
                                                        ResetSiblingDb sibling, CancellationToken cancel)
    {
        var all = plan.Mode == ScanRunMode.ResetAll;
        // 消して登録し直す本体DB。reset-allではこの後でコピーに変わる
        var workDb = a.Db;
        using (var ledger = ScanLedger.Open(a.Db, log))
        {
            if (ledger is null)
            {
                w.Write(ScanLedger.WriterBusyReason + Lf);
                return (1, a);
            }
            var conn = ledger.Connection;
            if (StoppedBeforeClear(w, cancel)) return (0, a);
            if (!a.NoBackup)
            {
                var backupPlan = ScanBackup.Run(w, ScanBackup.Plan(new ScanBackup.Options(
                    paths, ScanTargets.ReplayFilesFor(conn, paths),
                    DropOldBackups: a.DropOldBackups,
                    RemovalForced: a.RemovalForced,
                    DropOldBackupsFirst: a.DropOldBackupsFirst)));
                if (Layer0Swap.BackupIncomplete(backupPlan) is { } why)
                    throw new ScanSetupFailed("エラー: バックアップが完成していません（" + why + "）。");
            }
            // ロックを持っているので、コピーの途中でほかのプロセスが本体DBに書くことはない。
            // 途中で失敗してもRunのfinallyがコピーを消せるよう、作る前に名前を記録する
            if (all)
            {
                sibling.Begin(a.Db, !a.NoBackup);
                RecordDb.BackupTo(sibling.Live!, sibling.Scanning!);
                workDb = sibling.Scanning!;
                w.Write("本体DBは走査の間そのままにして、隣に作成したコピーを空にして走査します"
                        + "（最後まで行ってLayer 0を入れ替えるとき、一緒に入れ替えます）: "
                        + workDb + Lf);
            }
            // 元に戻せない操作なので、何を何件消すかを先に出す
            using var workLedger = all ? ScanLedger.Open(workDb, log) : null;
            if (all && workLedger is null)
            {
                w.Write(ScanLedger.WriterBusyReason + Lf);
                return (1, a);
            }
            var workConn = workLedger?.Connection ?? conn;
            var counts = ScanResultsClear.Count(workConn, all);
            w.Write(ScanResultsClear.Describe(counts) + Lf);
            // Layer 0の記録も消すのはreset-scansだけ。reset-allのLayer 0は走査の後に入れ替えるので、ここでは触らない
            var layer0Path = all ? null : paths.Layer0Db;
            // 停止の操作を受け付けるのは消し始める前まで。バックアップの間に操作されることもあるので、ここでも調べる
            if (StoppedBeforeClear(w, cancel)) return (0, a);
            ScanResultsClear.Run(workConn, counts, layer0Path, log);
        }
        // 登録し直さないと対象が0件になる
        if (plan.ImportReplays) WatchCommand.ImportExisting(w, workDb, paths);
        var next = a.NoBackup ? a : a with { NoBackup = true };
        return (null, all ? next with { Db = workDb } : next);
    }

    /// <summary>停止の操作を受けたかどうかを調べる。受けていれば、走査結果を消さずにやめることを利用者に知らせる。</summary>
    /// <returns>停止の操作を受けたかどうか。</returns>
    private static bool StoppedBeforeClear(TextWriter w, CancellationToken cancel)
    {
        if (!cancel.IsCancellationRequested) return false;
        w.Write("停止の操作を受けたので、走査結果を消す前に中止しました。" + Lf);
        w.Write(ScanProgressLines.StopReasonLine(ScanStopSignal.Reason) + Lf);
        return true;
    }

    /// <summary>走査の後にLayer 1（<c>round_metrics</c>）を作り直す。</summary>
    /// <remarks>
    /// 作り直さないと新しく走査した分が集計に入らないことに利用者が気づけない。そのため確認せずに作り直す。
    /// 途中で止まった走査と、1本も記録できなかった走査では作り直さない。
    /// 失敗しても走査の終了コードは変えず、失敗したことを1行出す。
    /// 走査はここまでにロックを返しているので、もう一度取って書く。
    /// </remarks>
    private static void RebuildLayer1(TextWriter w, ScanArgs a, Layer0Ready ready,
                                      ScanOutcome outcome, Layer0SwapResult swap,
                                      Action<string> log)
    {
        if (outcome.StoppedBy is not null || outcome.Recorded <= 0) return;
        // 空から作ったLayer 0は入れ替わったときだけ使う。追記する走査モードは最初から今のLayer 0に書いているので、入れ替えを条件にしない
        if (ready.Emptying && !swap.Swapped) return;

        try
        {
            using var ledger = ScanLedger.Open(a.Db, log);
            if (ledger is null)
            {
                w.Write("Layer 1は作り直せませんでした（本体DBの排他を取れません）。" + Lf);
                return;
            }
            var todo = Layer1Build.Plan(ledger.Connection, null, false);
            w.Write("Layer 1を作り直します: 追加" + Num(todo.Fresh) + "行 / 更新" + Num(todo.Stale)
                    + "行 / 孤児" + Num(todo.Orphans.Count) + "行（" + Num(todo.Build.Count)
                    + "マッチ）" + Lf);
            var summary = Layer1Build.Run(ledger, ready.Live, null, false, log);
            w.Write("Layer 1の作り直しが終わりました: 書いた" + Num(summary.Rows) + "行 / 消した"
                    + Num(summary.Deleted) + "行 / 作れなかった" + Num(summary.Skipped.Count) + "マッチ" + Lf);
        }
        catch (Exception exc)
        {
            w.Write("Layer 1の作り直しに失敗しました（走査の結果はそのまま残ります）: "
                    + exc.GetType().Name + ": " + exc.Message + Lf);
        }
    }

    /// <summary>使い方を出す。</summary>
    public static void Help(TextWriter w)
    {
        ArgumentNullException.ThrowIfNull(w);
        w.Write($"""
{Program.ExeName} --scan — リプレイを再生させて捕捉しreplay_idへ紐付ける

  --list                候補のリプレイを出す（--mode 0でStory / --own / --min-stages）
  --dry-run             再生せず、対象・順序・所要見積・ファイル操作の予定だけ出す
  --restore-slots       残骸の .tickscan.bakを復元して終わる
  --verify N --session M  既存マッチと突合だけする
  --backup              走る前のバックアップを取る（--dry-runと併せると予定だけ）
  --single N / --auto N / --batch   対象を捕捉する

  行き先: --db PATH（本体DB。既定は共有の置き場から引く）

  走り方（1つだけ選びます。既定はnew）:
    --run new           追加走査（未走査のリプレイのみ）。記録済みは除外
    --run rescan        再走査（走査済みも上書き）。＝ --rescan
    --run reset-scans   走査結果のリセット（実プレイは残す）。リプレイの登録も残す
    --run reset-all     新規走査（DBを作り直し、実プレイも消去）。登録からやり直す
    --run import-only   リプレイの登録のみ（走査しません。監視先を1回だけ登録）

  絞り（すべてAND）: --mode 0,2 / --difficulty 3,2（どちらも数か表示名。複数可）/ --own / --min-stages N
        --dir PATH / --no-recurse / --chars 1,13
        --match-kind cpu-vs-humanほか（Matchの対戦区分。数0〜3でも可。複数可）
              Matchだけに効きます（Story / Extraは素通り）。
              式対人（cpu-vs-human）も倍速で走査します。
        --hide-done / --order id|size|mtime / --min-record-version N
        --include-higan / --include-thprac（HiganRToolのリプレイ・thpracのリプレイも対象にします。
              既定はどちらも対象から外します。外した本数は予定と一括の出力に出ます）
        --skip-unrepaired-higan on|off（HiganRTool v1.0.0以前で保存した未修復のリプレイを対象から外すか。
              既定は設定scan_skip_unrepaired_higan（既定オン）で、指定はその走査の1回だけです）
  登録: 走査は登録しません。対象のフォルダに未登録のリプレイがあれば、始めずに案内して終了コード10で終わります
        （先にリプレイの一括登録を行ってください。--dry-runでも同じ。reset-allは自分で登録し直します）
  上限: --max N（対象の本数）/ --limit N（--listの表示件数）/ --max-minutes M
  再生: --slot N / --timeout S / --no-skip / --speed S / --tick-hook on|off
        --no-draw on|off（走査中にゲームの音と描画を止めるか。既定は設定scan_no_draw（既定オン））
        --fps N（速さの上限。60以上、0なら上限なし。既定は設定scan_fps_no_draw（止めるとき）かscan_fps（止めないとき））
        どちらも指定はその走査の1回だけです。
        --no-skipなら普段の速さで再生します。--speedは記録に残す文字で、速さは変わりません
  被弾窓（既定はEnmaCho.ini。指定はその走査の1回だけで、設定は書き換えません）:
        --hit-windows on|off（offなら座標リングも作らない＝費用も止まる）
        --hit-window-before N / --hit-window-after N（VALID tick。範囲外は丸めて1行出す）
        --hit-window-quick on|off（クイックカードアタックも被弾窓の起点にするか）
        --hit-window-scopes net=off,story=on（遊び方ごと。書いた語だけ上書き）
  バックアップ: --no-backup（一括の前にバックアップを取りません。既定は取ります）
        --drop-old-layer0（入れ替えたあと、退けた古いLayer 0を消します。既定は残します）
        上の2つは別物 ——バックアップは「走る前」、こちらは「入れ替えのとき」。
        消すのは入れ替えが成功した後だけ（入れ替えなかった回は1本も消えない）
        --drop-old-backups（バックアップを取ったあと、前回のバックアップを消します。消す前に大きさを出します。
        既定は設定backup_keep_one（既定オン）なので、ふだんは書かなくても消えます。
        このオプションを書いた回だけ「縮んでいても消す」まで通ります）
        --keep-old-backups（前回のバックアップを消しません。設定をこの回だけ切ります）
        --drop-old-backups-first（バックアップの置き先の空きが足りないとき、前回のバックアップを先に消してから
        バックアップを取ります。空きが足りて入る回・先に消しても入らない回・縮んでいる回では何も消しません。
        走査のアプリ本体が「空きが足りません」の確認で「はい」を押したときに付けるオプションです）
        バックアップは既定で「完成した1つ」だけになります ——未完成のバックアップ（目印の無いフォルダ）は
        バックアップと見做さずに消します（10分以上そのままのものだけ。書きかけは触りません）
  セーブデータ: --save-data-backup on|off（走査の前にゲームのセーブデータのバックアップを取り、走査の後に比べます。
        既定は設定scan_save_data_backup（既定オン）で、指定はその走査の1回だけです。取る回は、--run newは初回だけ、
        rescan / reset-scans / reset-allは毎回。--dry-runは取るかどうかの予定だけ出します。
        取れなかったときは走査を始めず、終了コード11で終わります）
  中断: Ctrl+Cを1回押すと、いまの1本を諦めて後始末（スロットの復元・セーブデータの比較）をしてから終わります（2回目は即終了）。
        --stop-event NAME（アプリ本体の停止ボタンが使う合図の名前。アプリ本体が付けるオプションなので、手打ちでは使いません）
  印:  --stamp-layer0（いま生きているLayer 0に「書き足してよい」の印を押します。
        追記の走り方に1度だけ要ります。バックアップを取ってからです。--dry-runで予定だけ見られます）

知らない引数は読み飛ばさずに落とします。
th09.exeを起動・終了・前面化せず、OS入力も使いません。
捕捉を伴う走り方では既存のゲームを探して読み、入力はTick Bus経由だけです。
""");
    }


    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary><c>--opt=値</c>を名前と値に分ける。<c>=</c>がなければ値はnull。</summary>
    private static (string Name, string? Inline) Split(string arg)
    {
        var i = arg.IndexOf('=', StringComparison.Ordinal);
        return i < 0 ? (arg, null) : (arg[..i], arg[(i + 1)..]);
    }

    private static long Int64(string name, string text) =>
        long.TryParse(text, NumberStyles.AllowLeadingSign, Inv, out var v)
            ? v : throw new ScanUsageError("整数ではありません（" + name + "）: " + text);

    private static int Int32(string name, string text) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, Inv, out var v)
            ? v : throw new ScanUsageError("整数ではありません（" + name + "）: " + text);

    private static int FpsLimit(string name, string text)
    {
        var fps = Int32(name, text);
        return ConfigStore.ScanFpsValid(fps)
            ? fps : throw new ScanUsageError("0か" + Num(ConfigStore.ScanFpsMin) + "以上の値にしてください（" + name + "）: " + text);
    }

    private static double Double(string name, string text) =>
        double.TryParse(text, NumberStyles.Float, Inv, out var v)
            ? v : throw new ScanUsageError("数ではありません（" + name + "）: " + text);

    /// <summary><c>on</c>か<c>off</c>を真偽値にする。ほかの値はエラーにする。</summary>
    private static bool OnOff(string name, string text) =>
        string.Equals(Choice(name, text, OnOffWords), OnOffWords[0], StringComparison.Ordinal);

    /// <summary><c>net=off,story=on</c>を遊び方ごとのオンとオフにする。知らない遊び方と読めない値はエラーにする。</summary>
    /// <remarks>書かれた遊び方だけを返す。書かれていない遊び方にも値を入れると設定の値を上書きしてしまうため。</remarks>
    private static IReadOnlyDictionary<string, bool> Scopes(string name, string text)
    {
        var map = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var i = part.IndexOf('=', StringComparison.Ordinal);
            if (i <= 0)
            {
                throw new ScanUsageError("遊び方は <語>=on|off で書きます（" + name + "）: " + part);
            }
            var word = part[..i].Trim();
            if (!CaptureScope.All.Contains(word, StringComparer.Ordinal))
            {
                throw new ScanUsageError("知らない遊び方です（" + name + "は"
                                         + string.Join(" / ", CaptureScope.All) + "）: " + word);
            }
            map[word] = OnOff(name, part[(i + 1)..].Trim());
        }
        if (map.Count == 0) throw new ScanUsageError("遊び方が1つも書かれていません: " + name);
        return map;
    }

    private static string Choice(string name, string text, string[] allowed) =>
        allowed.Contains(text, StringComparer.Ordinal)
            ? text
            : throw new ScanUsageError("取れない値です（" + name + "は"
                                       + string.Join(" / ", allowed) + "）: " + text);

    private static string Bit(bool v) => v ? "1" : "0";

    private static string Opt(long? v) => v is long n ? n.ToString(Inv) : "-";

    private static string Opt(int? v) => v is int n ? n.ToString(Inv) : "-";

    /// <summary>前回の新規走査が入れ替えの途中で終わっていれば元に戻す。戻せなければ、始めない理由を返す。</summary>
    /// <remarks>新しいものと古いものが混ざった本体DBとLayer 0に書き足さないため。本体DBかLayer 0に書く処理（走査・監視・Replay保存監視・一括登録）はDBを開く前に必ず呼ぶ。</remarks>
    internal static string? SwapRefusal(Paths paths, string verb, Action<string> say) =>
        SwapJournal.Recover(paths.Layer0Db, say) == SwapJournal.Result.Pending
            ? "エラー: 前回の入れ替えを片付けられないので" + verb + "。このアプリを開き直してからやり直してください。"
            : null;

    /// <summary><c>--db</c>が既定の本体DBと違う場所を指しているか。</summary>
    private static bool NonDefaultDb(string db, Paths paths) =>
        !string.Equals(System.IO.Path.GetFullPath(db), System.IO.Path.GetFullPath(paths.MainDb),
                       StringComparison.OrdinalIgnoreCase);
}
