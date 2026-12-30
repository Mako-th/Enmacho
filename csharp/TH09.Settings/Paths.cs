using System.Globalization;

namespace TH09.Settings;

/// <summary>アプリのデータの置き場所の決め方。</summary>
public enum PathMode
{
    /// <summary>exeのフォルダに置く。配布版は常にこちら。</summary>
    Portable,

    /// <summary>リポジトリの直下に置く。開発中のリポジトリの中にあるexeはこちら。</summary>
    Repository,
}

/// <summary>置き場所の診断結果の重さ。</summary>
public enum PathSeverity
{
    Ok,

    /// <summary>動作はするが、利用者に知らせることがある（データが置き場所の外にあるなど）。</summary>
    Warn,

    /// <summary>書き込めない、またはデータがVirtualStore側にもある。このまま記録を始めてはいけない。</summary>
    Fatal,
}

/// <summary>1つのフォルダの診断結果。</summary>
/// <param name="Directory">診断したフォルダ。</param>
/// <param name="Writable">書き込めたか。書き込みを試していなければ<c>null</c>。</param>
/// <param name="Reason">書き込めなかった理由。書き込めたか試していなければ<c>null</c>。</param>
/// <param name="VirtualStoreShadow"><paramref name="Directory"/>に対応する<c>%LOCALAPPDATA%\VirtualStore\…</c>が既にあればその場所。このフォルダに書いたつもりのデータがそちらに入っている可能性がある。</param>
/// <param name="Probed">実際に書き込みを試したフォルダ。<paramref name="Directory"/>がまだなければ上へたどって最初に見つかった実在のフォルダになる。途中に同じ名前のファイルがあるときは書き込みを試さず、そのファイルのパスになる。</param>
public sealed record PathProbe(string Directory, bool? Writable, string? Reason,
                               string? VirtualStoreShadow, string? Probed = null);

/// <summary>すべてのフォルダの診断結果。</summary>
/// <param name="Severity">いちばん重い結果。</param>
/// <param name="Probes">フォルダごとの結果。</param>
/// <param name="Lines">利用者にそのまま表示できる文。</param>
public sealed record PathReport(PathSeverity Severity, IReadOnlyList<PathProbe> Probes,
                                IReadOnlyList<string> Lines);

/// <summary>設定に書かれている「自分の名前」と比べ方。</summary>
/// <remarks>書かれている値をそのまま入れる。<c>null</c>を既定値に直すのは<c>TH09.Replay.ReplayOwner</c>。</remarks>
/// <param name="Names"><c>own_player_names</c>。空の並び = 利用者が空にした。鍵がないときは既定値が入るので<c>null</c>にはならない。</param>
/// <param name="IgnoreCase">大文字と小文字を区別しないか。鍵がないときは既定値が入るので<c>null</c>にはならない。</param>
/// <param name="Partial">部分一致でもよいか。<c>null</c> = 設定に鍵がない（既定値は入らない）。</param>
public sealed record OwnNameSettings(IReadOnlyList<string>? Names, bool? IgnoreCase, bool? Partial);

/// <summary>本体DB・設定・ログなどアプリが使うファイルの置き場所を決める。</summary>
/// <remarks>
/// 置き場所はexeのフォルダか、開発中のリポジトリの直下。<c>%LOCALAPPDATA%</c>は使わない。データが何か所にも分かれるのを避けるため。
/// 開発者版は設定の<c>database</c>と<c>layer0_db_path</c>で本体DBとLayer 0の場所を変えられる。配布版はこの2つを読まない。
/// <c>Program Files</c>の下など書き込めない場所でも代わりの場所を自動で選ばない。利用者がデータの場所を見失うため。<see cref="Diagnose"/>が書き込めない理由と対処方法を示す。
/// 本番では<see cref="Default"/>を使う。<see cref="Resolve(string)"/>は指定したフォルダにexeがあるものとして置き場所を決める。検査で配布版の配置を試すときにも使う。
/// </remarks>
public sealed class Paths
{
    /// <summary>開発中のリポジトリの目印になるフォルダ。2つともあるフォルダをリポジトリの直下とみなす。</summary>
    /// <remarks><c>.git</c>は目印にしない。別のリポジトリの下に置かれたときにそのリポジトリへデータを書いてしまうため。</remarks>
    private static readonly string[] RepositoryMarkers = ["python", "project_material_documents"];

    /// <summary>本体DBの既定のファイル名。調査用のPythonのツール（<c>th09_paths</c>）の既定値とそろえる。</summary>
    public const string MainDbDefault = "th09_tracker.sqlite3";

    /// <summary>設定ファイルの名前。<see cref="DataRoot"/>の直下に置く。</summary>
    public const string SettingsFileName = SettingsFile.DefaultFileName;

    /// <summary>本体DBの場所を変える設定の鍵（開発者版だけ）。</summary>
    internal const string DatabaseKey = "database";

    /// <summary>Layer 0の場所を変える設定の鍵（開発者版だけ）。</summary>
    internal const string Layer0DbPathKey = "layer0_db_path";

    /// <summary>アプリが異常終了したときの記録ファイルの名前。</summary>
    public const string CrashLogFileName = "crash.log";

    /// <summary>再生の計測を書くフォルダの名前。<see cref="StateDir"/>の下に作る。</summary>
    public const string PerfDirName = "perf";

    /// <summary>本体DBや計測など使っているうちにできるファイルを入れるフォルダの名前。<see cref="BackupDirSegments"/>の先頭とそろえる。</summary>
    public const string StateDirName = "data";

    /// <summary>Layer 0の既定の場所（<see cref="DataRoot"/>からの相対パス）。調査用のPythonのツール（<c>th09_paths</c>）の既定値とそろえる。</summary>
    public const string Layer0DbDefault = @"data\layer0\th09_ticks.db";

    /// <summary>CのDLLと注入ツールを入れるフォルダの名前。</summary>
    public const string NativeDirName = "native";

    /// <summary>ゲームがリプレイを読むフォルダの名前。</summary>
    public const string GameReplayDirName = "replay";

    /// <summary>adonis2がリプレイを自動保存するフォルダの名前。</summary>
    /// <remarks>
    /// rev.5 testの既定値。rev.4の既定値は<c>ReplayAutoSave</c>。
    /// 利用者は<c>adonis2.ini</c>の<c>[ReplayAutoSave] SaveFolder</c>で名前を変えられる。変えた先がほかの監視先の下になければ設定の<c>[paths] replay_extra_dirs</c>に足さないと監視されない。
    /// </remarks>
    public const string AdonisWatchDirName = "ReplayAutoSaveTest";

    /// <summary>ネット対戦ツールのHiganRToolがリプレイを自動保存するフォルダの名前。ゲームのexeと同じフォルダに作られる。</summary>
    /// <remarks>保存のしかたは<c>peer</c> / <c>date</c> / <c>pack50</c> / <c>flat</c>の4つ。<c>flat</c>以外は<c>1P vs 2P</c>などのサブフォルダに分かれる。リプレイの登録はサブフォルダの中も探すので監視先にはこのフォルダを足せば足りる。</remarks>
    public const string HiganWatchDirName = "Replay_HiganRTool";

    /// <summary>「自分の名前」の設定の鍵。</summary>
    public const string OwnPlayerNamesKey = "own_player_names";

    /// <summary>自分の名前を比べるときに大文字と小文字を区別しない設定の鍵。</summary>
    public const string OwnNameIgnoreCaseKey = "own_name_ignore_case";

    /// <summary>自分の名前を部分一致で判定する設定の鍵。</summary>
    public const string OwnNamePartialMatchKey = "own_name_partial_match";

    /// <summary>ゲームにフックを注入するまで待つ秒数の設定の鍵。</summary>
    public const string TickHookAttachDelayKey = "tick_hook_attach_delay_sec";

    public const double TickHookAttachDelaySecDefault = 2.0;

    /// <summary>リプレイの再生を記録する設定の鍵。</summary>
    public const string RecordReplayPlaybackKey = "record_replay_playback";

    /// <summary>見返しただけのリプレイで履歴が増えないように既定はオフ。</summary>
    public const bool RecordReplayPlaybackDefault = false;

    /// <summary>走査するリプレイを置くスロットの番号。設定では変えられない。開発と検査では走査のコマンドの<c>--slot</c>で変えられる。</summary>
    public const int ReplayScanSlot = 25;

    /// <summary><see cref="BackupRoot"/>のうち<see cref="DataRoot"/>から下のフォルダ名。</summary>
    private static readonly string[] BackupDirSegments = ["data", "backup"];

    /// <summary>ゲームのセーブデータのバックアップを入れるフォルダの名前。</summary>
    public const string SaveDataBackupDirName = "save_backup";

    /// <summary><see cref="SaveDataBackupRoot"/>のうち<see cref="DataRoot"/>から下のフォルダ名。</summary>
    /// <remarks>
    /// 走査前に取るLayer 0のバックアップ（<c>data\backup\scan_*</c>）とはフォルダを分ける。
    /// 登録で探さない<see cref="AppDataRoot"/>の中に置く。バックアップの中の<c>.rpy</c>を登録しないため。
    /// </remarks>
    private static readonly string[] SaveDataBackupDirSegments = [StateDirName, SaveDataBackupDirName];

    /// <summary><see cref="LogsDir"/>のうち<see cref="DataRoot"/>から下のフォルダ名。</summary>
    private static readonly string[] LogsDirSegments = ["data", "logs"];

    /// <summary>ゲームを既定の場所にインストールしたときの<c>VirtualStore</c>側のリプレイフォルダ。<c>%LOCALAPPDATA%</c>から下のフォルダ名を並べたもの。</summary>
    /// <remarks><c>VirtualStore</c>に入る理由は<see cref="UserDataDir"/>を参照。</remarks>
    private static readonly string[] VirtualStoreReplaySegments =
        ["VirtualStore", "Program Files (x86)", "上海アリス幻樂団", "東方花映塚", GameReplayDirName];

    /// <summary>本番で使う置き場所。実行中のexeのフォルダから決める。</summary>
    public static Paths Default { get; } = ResolveDefault();

    /// <summary>起動時に設定ファイルを自動で直した記録（<see cref="SettingsUpgrade"/>）。アプリ本体と子プロセスがログへ出す。</summary>
    /// <remarks>自動処理は<see cref="Default"/>の初期化の中で動く。そのため先に<see cref="Default"/>を読んでから返す。</remarks>
    public static IReadOnlyList<LayoutNote> LayoutNotes
    {
        get
        {
            _ = Default;
            return [.. SettingsUpgrade.Notes];
        }
    }

    /// <summary><see cref="Default"/>を作る。ポータブルならその前に<c>data</c>フォルダを作って設定ファイルを直す。</summary>
    /// <remarks>
    /// <c>data</c>を先に作るのは、SQLiteが本体DBのファイルは作ってもフォルダは作らないため。作れなくても続ける。書き込めないことは<see cref="Diagnose"/>が示す。
    /// 設定ファイルには更新で増えた鍵を足し、過去の既定値のままの値を今の既定値に直す（<see cref="SettingsUpgrade"/>）。
    /// リポジトリの直下を使うときは直さない。検査や診断でexeを動かしただけで開発者の設定ファイルが書き換わるのを防ぐため。手動で直すには<c>--settings-upgrade</c>を使う。
    /// <see cref="Resolve(string)"/>ではどちらも行わない。検査が仮のフォルダで何度も呼んでもファイルを作らないようにするため。
    /// </remarks>
    private static Paths ResolveDefault()
    {
        var exeDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        if (ModeOf(exeDir, SettingsBuildInfo.IsDistribution) == PathMode.Portable)
        {
            try { Directory.CreateDirectory(StateDirOf(exeDir)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* 書き込めない場所。Diagnoseが示す */ }
            // 設定を読む前に直す
            SettingsUpgrade.UpgradeAtStartup(Path.Combine(exeDir, SettingsFileName));
        }
        return Resolve(exeDir);
    }

    private static PathMode ModeOf(string exeDir, bool distribution) =>
        (distribution ? null : FindRepositoryRoot(exeDir)) is null ? PathMode.Portable : PathMode.Repository;

    /// <summary>exeのあるフォルダ。</summary>
    public string ExeDir { get; }

    public PathMode Mode { get; }

    /// <summary>アプリのデータの置き場所。exeのフォルダか、リポジトリの直下。</summary>
    public string DataRoot { get; }

    /// <summary>本体DBや計測など使っているうちにできるファイルの置き場所。ポータブルなら<c>&lt;exeのフォルダ&gt;\data</c>、リポジトリなら<see cref="DataRoot"/>と同じ。</summary>
    /// <remarks>ポータブルで<c>data</c>に入れるのは配布版のフォルダの直下に並ぶファイルを減らすため。</remarks>
    public string StateDir { get; }

    /// <summary><see cref="StateDir"/>からの相対パスを実際のパスにする。</summary>
    public string StatePath(string relative) => Path.Combine(StateDir, relative);

    /// <summary>ポータブルのときの<see cref="StateDir"/>。</summary>
    internal static string StateDirOf(string exeDir) => Path.Combine(exeDir, StateDirName);

    /// <summary>設定ファイル（<c>EnmaCho.ini</c>）のパス。</summary>
    /// <remarks>ほかの場所は探さない。候補が複数あると別の場所にも設定ファイルがある人だけ違う設定で動いてしまうため。</remarks>
    public string ConfigPath { get; }

    /// <summary>設定ファイルを読めたかどうか。読めなければ既定値で動いている。</summary>
    public bool ConfigLoaded { get; }

    /// <summary>本体DBのパス。</summary>
    public string MainDb { get; }

    /// <summary>Layer 0のDBのパス。</summary>
    public string Layer0Db { get; }

    /// <summary>走査前に取るバックアップの置き場所（<c>data\backup</c>）。</summary>
    public string BackupRoot { get; }

    /// <summary>ログファイルの置き場所（<c>data\logs</c>）。</summary>
    public string LogsDir { get; }

    /// <summary>アプリ自身のデータが入る<c>data</c>フォルダ。リプレイの登録ではこのフォルダの中を探さない。</summary>
    /// <remarks>
    /// アプリをゲームのフォルダの下に置くとこのフォルダも監視先の下に入る。除外しないとバックアップの中の<c>.rpy</c>まで登録されて同じリプレイが重複する。登録したままバックアップを消すと<c>FileNotFoundException</c>になる。
    /// <see cref="DataRoot"/>の全体は除外しない。直下の<c>replay</c>は正しい監視先になりうるため。
    /// </remarks>
    public string AppDataRoot { get; }

    /// <summary>ゲームのセーブデータのバックアップの置き場所（<c>data\save_backup</c>）。この下に<c>YYYYMMDD</c>のフォルダを作る。同じ日の2回目からは<c>YYYYMMDD_HHMMSS</c>。</summary>
    public string SaveDataBackupRoot { get; }

    /// <summary>アプリ自身のデータの中のパスかどうか。この中のリプレイは走査の対象やバックアップする元に選ばない。</summary>
    /// <remarks>リプレイの登録では<c>ReplayWatchLoop.IsExcluded</c>も同じ判定をする。調べるフォルダは引数で受け取る。判定のしかたを変えるときは両方を直す。</remarks>
    public bool IsUnderAppDataRoot(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return UnderOrSame(AppDataRoot, path) || UnderOrSame(SaveDataBackupRoot, path);
    }

    private static bool UnderOrSame(string root, string path)
    {
        if (string.Equals(path, root, StringComparison.OrdinalIgnoreCase)) return true;
        var prefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>CのDLLと注入ツールのフォルダ（<c>native</c>）。</summary>
    /// <remarks>
    /// フォルダの中のどのexeとDLLを使うかは<c>TH09.BusHost.InjectorPaths</c>が決める。
    /// 読むだけのフォルダなので<see cref="Diagnose"/>は場所を表示し、書き込みは試さない。
    /// </remarks>
    public string NativeDir { get; }

    /// <summary>本体DBの場所を設定で変えているか。</summary>
    public bool MainDbFromConfig { get; }

    /// <summary>Layer 0の場所を設定で変えているか。</summary>
    public bool Layer0DbFromConfig { get; }

    /// <summary>ゲームにフックを注入するまで待つ秒数。</summary>
    /// <remarks>設定の値が数として読めなければ既定値にする。設定の誤り1つで走査を始められなくなるのを避けるため。</remarks>
    public double TickHookAttachDelaySec { get; }

    /// <summary>待つ秒数を既定値から変えているか。</summary>
    public bool TickHookAttachDelayFromConfig { get; }

    /// <summary>「自分の名前」の設定。自分のリプレイかを<c>TH09.Replay.ReplayOwner</c>が判定するときに使う。</summary>
    /// <remarks>このインスタンスを作ったときの値のまま変わらない。</remarks>
    public OwnNameSettings OwnNames { get; }

    /// <summary>リプレイの再生を記録するか。呼ぶたびに設定を読み直す。</summary>
    /// <remarks>
    /// 読み直すのは、利用者が設定を切り替えたときに監視を止めずに反映するため。設定を読めなければ既定値を返す。
    /// 監視が呼ぶのは記録する候補が決まったときだけなので、毎回ファイルを読んでも負担は小さい。
    /// </remarks>
    public bool ReadRecordReplayPlayback() => ReadSettings().Value.Settings.RecordReplayPlayback;

    /// <summary>今の設定を読む。設定ファイルがないか読めなければ既定値になる。</summary>
    private SettingsRead ReadSettings() => SettingsSource.Read(ConfigPath);

    /// <summary>自分の名前を比べるときに大文字と小文字を区別しないか。設定ファイルが変わっていれば読み直す。</summary>
    /// <remarks>
    /// 統計と配信パネルは、設定画面で切り替えた値を再起動なしで反映するためにこれを使う。<see cref="OwnNames"/>は作ったときの値のまま変わらない。
    /// 配信パネルは描画のたびに呼ぶ。毎回iniを解析しないよう、ファイルの更新時刻と大きさが前回と同じなら前回の値を返す。
    /// </remarks>
    public bool ReadOwnNameIgnoreCase()
    {
        (DateTime, long)? now = null;
        try
        {
            var info = new FileInfo(ConfigPath);
            if (info.Exists) now = (info.LastWriteTimeUtc, info.Length);
        }
        catch (Exception) // 権限がないかパスが不正。設定ファイルがないときと同じ扱いにする
        {
            now = null;
        }
        lock (_ignoreCaseLock)
        {
            if (_ignoreCaseSeen is null || _ignoreCaseSeen != now || now is null)
            {
                _ignoreCaseValue = ReadSettings().Value.Settings.OwnNameIgnoreCase;
                _ignoreCaseSeen = now;
            }
            return _ignoreCaseValue;
        }
    }

    private readonly object _ignoreCaseLock = new();
    private (DateTime, long)? _ignoreCaseSeen;
    private bool _ignoreCaseValue;

    /// <summary>「自分のフォルダ」（設定の<c>own_replay_dirs</c>）。環境変数と<c>~</c>は展開済み。</summary>
    /// <remarks>
    /// 空白だけの行は除いてある。設定を読めなければ空。このインスタンスを作ったときの値のまま変わらない。
    /// 展開する前の文字が要る設定画面では<c>AppSettings.OwnReplayDirs</c>を使う。
    /// </remarks>
    public IReadOnlyList<string> OwnReplayDirs { get; }

    /// <summary><paramref name="path"/>が<paramref name="dir"/>自身かその下にあるかどうか。大文字と小文字は区別しない。</summary>
    /// <remarks>
    /// 相対パスは絶対パスに直してから比べる。
    /// どちらかが空か不正なパスなら<c>false</c>。設定に空の行があってもすべてのリプレイが「自分のフォルダ」の中と判定されることはない。
    /// 区切りまで含めて比べるので<c>D:\ab\x.rpy</c>は<c>D:\a</c>の下とみなさない。
    /// </remarks>
    public static bool IsUnderDir(string dir, string path)
    {
        ArgumentNullException.ThrowIfNull(dir);
        ArgumentNullException.ThrowIfNull(path);
        string root, full;
        try
        {
            root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
            full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception) // 空か長すぎるか不正なパス
        {
            return false;
        }
        if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase)) return true;
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>設定に書かれたフォルダの環境変数と<c>~</c>を展開する。</summary>
    public static string ExpandDirText(string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        return ExpandUser(Environment.ExpandEnvironmentVariables(raw.Trim()));
    }

    private Paths(string exeDir, PathMode mode, string dataRoot, string stateDir, string configPath,
                  bool configLoaded, string mainDb, bool mainFromConfig,
                  string layer0Db, bool layer0FromConfig,
                  double attachDelaySec, bool attachDelayFromConfig,
                  OwnNameSettings ownNames,
                  IReadOnlyList<string> ownReplayDirs)
    {
        OwnNames = ownNames;
        OwnReplayDirs = ownReplayDirs;
        ExeDir = exeDir;
        Mode = mode;
        DataRoot = dataRoot;
        StateDir = stateDir;
        ConfigPath = configPath;
        ConfigLoaded = configLoaded;
        MainDb = mainDb;
        MainDbFromConfig = mainFromConfig;
        Layer0Db = layer0Db;
        Layer0DbFromConfig = layer0FromConfig;
        NativeDir = Path.Combine(dataRoot, NativeDirName);
        BackupRoot = Path.Combine([dataRoot, .. BackupDirSegments]);
        LogsDir = Path.Combine([dataRoot, .. LogsDirSegments]);
        // 先頭の「data」。バックアップとログとLayer 0に共通の親フォルダ
        AppDataRoot = Path.Combine(dataRoot, BackupDirSegments[0]);
        SaveDataBackupRoot = Path.Combine([dataRoot, .. SaveDataBackupDirSegments]);
        TickHookAttachDelaySec = attachDelaySec;
        TickHookAttachDelayFromConfig = attachDelayFromConfig;
    }

    /// <summary><paramref name="exeDir"/>にexeがあるものとして置き場所を決める。</summary>
    public static Paths Resolve(string exeDir) => Resolve(exeDir, SettingsBuildInfo.IsDistribution);

    /// <summary><paramref name="exeDir"/>にexeがあるものとして置き場所を決める。<paramref name="distribution"/>が<c>true</c>ならリポジトリを探さず常にポータブルにする。</summary>
    /// <remarks>
    /// 配布版のexeをリポジトリの中（<c>dist\</c>）で起動したときに、開発で使っている本体DBとLayer 0を使わないようにするため。
    /// 引数で指定できるのは1つのビルドで両方の動作を検査するため。本番は引数が1つの<see cref="Resolve(string)"/>を使う。
    /// </remarks>
    public static Paths Resolve(string exeDir, bool distribution)
    {
        // ドライブの直下では末尾の区切りが残る。「D:」だけにすると作業フォルダからの相対パスになってしまう
        exeDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(exeDir));
        var repo = distribution ? null : FindRepositoryRoot(exeDir);
        var mode = repo is null ? PathMode.Portable : PathMode.Repository;
        var dataRoot = repo ?? exeDir;
        var stateDir = mode == PathMode.Portable ? StateDirOf(exeDir) : dataRoot;

        var configPath = Path.Combine(dataRoot, SettingsFileName);
        var read = SettingsSource.Read(configPath);
        var config = read.Value.Other;
        var loaded = read.FromIni;

        string? Other(string key) => config.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;
        // 配布版の鍵の表（SettingsLayout）にはこの2つがないのでiniに書いてあっても常にnullになる
        var database = Other(DatabaseKey);
        var layer0 = Other(Layer0DbPathKey);
        // 待つ秒数を変えているかは、行の有無ではなく既定値と違うかで決める。iniにはすべての鍵の行があるため
        var delayRaw = Other(TickHookAttachDelayKey);
        double delay = TickHookAttachDelaySecDefault;
        var delayParsed = delayRaw is not null
                          && double.TryParse(delayRaw, NumberStyles.Float, CultureInfo.InvariantCulture,
                                             out delay);
        if (!delayParsed) delay = TickHookAttachDelaySecDefault;
        var delayOk = delayParsed && delay != TickHookAttachDelaySecDefault;
        var settings = read.Value.Settings;
        var own = new OwnNameSettings(
            Names: settings.OwnPlayerNames,
            IgnoreCase: settings.OwnNameIgnoreCase,
            Partial: config.TryGetValue(OwnNamePartialMatchKey, out var pt) ? pt == "1" : null);
        IReadOnlyList<string> ownDirs =
            [.. settings.OwnReplayDirs.Where(d => !string.IsNullOrWhiteSpace(d)).Select(ExpandDirText)];
        return new Paths(
            exeDir, mode, dataRoot, stateDir, configPath, loaded,
            database is null ? Path.Combine(stateDir, MainDbDefault) : ResolveAgainst(dataRoot, database, MainDbDefault),
            database is not null,
            ResolveAgainst(dataRoot, layer0, Layer0DbDefault), layer0 is not null,
            delay, delayOk, own, ownDirs);
    }

    /// <summary><paramref name="start"/>から上へたどって目印が2つともあるフォルダを探す。なければ<c>null</c>。</summary>
    internal static string? FindRepositoryRoot(string start)
    {
        var dir = new DirectoryInfo(start);
        while (dir is not null)
        {
            var all = true;
            foreach (var marker in RepositoryMarkers)
            {
                if (!Directory.Exists(Path.Combine(dir.FullName, marker))) { all = false; break; }
            }
            if (all) return Path.TrimEndingDirectorySeparator(dir.FullName);
            dir = dir.Parent;
        }
        return null;
    }

    /// <summary>設定に書かれたパスを絶対パスにする。相対パスは<paramref name="root"/>を基準にする。<c>null</c>なら<paramref name="fallback"/>を使う。</summary>
    private static string ResolveAgainst(string root, string? value, string fallback)
    {
        var path = value ?? fallback;
        return Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(root, path));
    }

    /// <summary>設定の「追加の置き場」（<c>[paths] replay_extra_dirs</c>）。リプレイを探す追加のフォルダ。環境変数と<c>~</c>は展開する。</summary>
    /// <remarks>呼ぶたびに設定を読み直す。相対パスは絶対パスに直さない。</remarks>
    public IReadOnlyList<string> ReplayExtraDirs() =>
        [.. ReplayExtraDirsRaw().Select(line => ExpandUser(Environment.ExpandEnvironmentVariables(line)))];

    /// <summary>「追加の置き場」を展開せず設定に書かれたとおりに返す。</summary>
    /// <remarks>設定画面で使う。展開した<see cref="ReplayExtraDirs"/>を画面に出して保存すると、利用者が書いた<c>%LOCALAPPDATA%\…</c>などが展開後のパスに置き換わってしまうため。</remarks>
    public IReadOnlyList<string> ReplayExtraDirsRaw() => ReadSettings().Value.ReplayExtraDirs;

    /// <summary>「追加の置き場」を設定に保存する。空白だけの行は除く。</summary>
    /// <returns>書き込んだかどうか。今の設定と同じか書き込めなければ<c>false</c>。</returns>
    /// <remarks>iniの<c>replay_extra_dirs</c>以外の行は変えない（<see cref="SettingsSource.Save"/>）。</remarks>
    public bool TryWriteReplayExtraDirs(IReadOnlyList<string> lines) => WriteReplayExtraDirs(lines).Written;

    /// <summary><see cref="TryWriteReplayExtraDirs"/>と同じ処理をして書き込めなかった理由も返す。</summary>
    /// <returns><c>Error</c>は書き込みに失敗したときの理由。今の設定と同じで書かなかったときは<c>null</c>。</returns>
    public (bool Written, string? Error) WriteReplayExtraDirs(IReadOnlyList<string> lines)
    {
        var cleaned = lines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var read = ReadSettings();
        var current = read.Value.ReplayExtraDirs;
        if (current.Count == cleaned.Count && current.SequenceEqual(cleaned, StringComparer.Ordinal))
            return (false, null);
        return TrySave(read.Value, read.Value with { ReplayExtraDirs = cleaned });
    }

    /// <summary>設定に保存されているゲームのフォルダ（<c>[paths] game_dir</c>）。なければ<c>null</c>。</summary>
    /// <remarks>呼ぶたびに設定を読み直す。監視の子プロセスが保存した値を画面と走査がすぐに使えるようにするため。</remarks>
    public string? ReadGameDir() => ReadSettings().Value.GameDir;

    /// <summary>ゲームのフォルダを設定に保存する。</summary>
    /// <returns>書き込んだかどうか。今の設定と同じか書き込めなければ<c>false</c>。</returns>
    /// <remarks>
    /// 今の設定と同じなら書かない。監視の子プロセスは設定が空のときだけ呼ぶ。
    /// 書くときはロックの中でiniを読み直し、<c>game_dir</c>の行だけを変える。画面や走査が同時に別の設定を保存しても両方の変更が残る。
    /// </remarks>
    public bool TryWriteGameDir(string dir) => WriteGameDir(dir).Written;

    /// <summary><see cref="TryWriteGameDir"/>と同じ処理をして書き込めなかった理由も返す。</summary>
    /// <returns><c>Error</c>は書き込みに失敗したときの理由。今の設定と同じで書かなかったときは<c>null</c>。</returns>
    public (bool Written, string? Error) WriteGameDir(string dir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dir);
        var read = ReadSettings();
        if (string.Equals(read.Value.GameDir, dir, StringComparison.OrdinalIgnoreCase)) return (false, null);
        return TrySave(read.Value, read.Value with { GameDir = dir });
    }

    private (bool Written, string? Error) TrySave(IniSettings before, IniSettings after)
    {
        try
        {
            var outcome = SettingsSource.Save(ConfigPath, before, after);
            return (outcome.Written, outcome.Written ? null : outcome.Reason);
        }
        catch (Exception e) // 権限やディスクの問題。設定を保存できなくても監視は続ける
        {
            return (false, e.Message);
        }
    }

    /// <summary>「ユーザー側のデータ」のフォルダ。ゲームのフォルダに対応する<c>%LOCALAPPDATA%\VirtualStore\…</c>を返す。なければ<c>null</c>。</summary>
    /// <remarks>
    /// 32bitのゲームが<c>Program Files</c>など保護されたフォルダへ書き込むとWindowsが書き込み先を<c>VirtualStore</c>へ変える。このためセーブデータとリプレイがこちらにあることが多い。
    /// ゲームが初めて書き込んだときに作られるフォルダなので結果を覚えずに毎回調べる。
    /// </remarks>
    /// <param name="virtualStoreRoot"><c>VirtualStore</c>のフォルダ。検査で差し替えるときだけ渡す。</param>
    public string? UserDataDir(string? virtualStoreRoot = null)
    {
        var gameDir = ReadGameDir();
        return gameDir is null ? null : UserDataDirFor(gameDir, virtualStoreRoot);
    }

    /// <summary>ゲームのフォルダを指定して<see cref="UserDataDir"/>と同じフォルダを求める。設定画面が、まだ保存していないフォルダから表示を作るときに使う。</summary>
    public static string? UserDataDirFor(string gameDir, string? virtualStoreRoot = null)
    {
        var shadow = FindVirtualStoreShadow(gameDir, virtualStoreRoot);
        return shadow is not null && SafeDirectoryExists(shadow) ? shadow : null;
    }

    /// <summary>ゲームを既定の場所にインストールしたときの<c>VirtualStore</c>側の花映塚のフォルダ。実在するかは調べない。</summary>
    /// <remarks>ゲームのフォルダが分からないときに使う。分かっていれば<see cref="UserDataDirFor"/>を使う。</remarks>
    /// <param name="virtualStoreRoot"><c>VirtualStore</c>のフォルダ。検査で差し替えるときだけ渡す。</param>
    public static string? FixedVirtualStoreGameDir(string? virtualStoreRoot = null)
    {
        var root = virtualStoreRoot ?? DefaultVirtualStoreRoot();
        // %LOCALAPPDATA%を取得できない環境。空のまま組み立てると作業フォルダからの相対パスになる
        return string.IsNullOrEmpty(root) ? null : Path.Combine([root, .. VirtualStoreReplaySegments[1..^1]]);
    }

    /// <summary>ゲームがリプレイを読むフォルダ。走査するリプレイを置くスロットもこの中にある。見つからなければ<c>null</c>。</summary>
    /// <remarks>
    /// ゲームのフォルダが分かっているとき:
    /// 1. <see cref="UserDataDir"/>の<c>replay</c>があれば返す
    /// 2. なければゲームのフォルダの<c>replay</c>を返す。実在しなくてもほかの候補は探さない
    /// 分からないときは次の順に調べて最初に実在したフォルダを返す:
    /// 1. 既定の場所にインストールしたときの<c>VirtualStore</c>側の<c>replay</c>
    /// 2. 作業フォルダの<c>replay</c>
    /// 3. <see cref="ReplayExtraDirs"/>
    /// </remarks>
    /// <param name="currentDirectory">作業フォルダの代わりに使うフォルダ。検査で使う。プロセスの作業フォルダを変えるとほかの検査に影響するため。</param>
    /// <param name="virtualStoreRoot"><see cref="UserDataDir"/>に渡す。検査で差し替えるときだけ使う。</param>
    public string? GameReplayDir(string? currentDirectory = null, string? virtualStoreRoot = null)
    {
        var gameDir = ReadGameDir();
        if (gameDir is not null)
        {
            if (UserDataDir(virtualStoreRoot) is { } userData)
            {
                var userReplay = Path.Combine(userData, GameReplayDirName);
                if (SafeDirectoryExists(userReplay)) return userReplay;
            }
            return Path.Combine(gameDir, GameReplayDirName);
        }

        var candidates = new List<string>();
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (!string.IsNullOrEmpty(local))
        {
            var parts = new string[VirtualStoreReplaySegments.Length + 1];
            parts[0] = local;
            VirtualStoreReplaySegments.CopyTo(parts, 1);
            candidates.Add(Path.Combine(parts));
        }
        candidates.Add(Path.Combine(currentDirectory ?? Directory.GetCurrentDirectory(),
                                    GameReplayDirName));
        candidates.AddRange(ReplayExtraDirs());
        foreach (var c in candidates)
        {
            if (SafeDirectoryExists(c)) return c;
        }
        return null;
    }

    /// <summary>フォルダが実在するかどうか。調べられなければ<c>false</c>。</summary>
    private static bool SafeDirectoryExists(string path)
    {
        try
        {
            return Directory.Exists(path);
        }
        catch (Exception) // パスが長すぎるか権限がない
        {
            return false;
        }
    }

    /// <summary>リプレイの保存を監視するフォルダ（監視先）の一覧。登録もこのフォルダの中を探す。</summary>
    /// <remarks>
    /// 優先する順にゲームのフォルダ、<see cref="UserDataDir"/>、<see cref="ReplayExtraDirs"/>、予備のフォルダを並べる。予備は作業フォルダの下と既定の場所の<c>VirtualStore</c>の下にある保存先のフォルダ。
    /// 実在しないフォルダも返す。<c>VirtualStore</c>のフォルダは監視を始めた後にできることがあるため、実在するかは監視のループが毎回調べる。
    /// 同じ候補と、ほかの候補の下にある候補は除く。同じフォルダを2回探さないため。
    /// 相対パスは絶対パスに直さない。<c>..</c>も解決しない。
    /// リプレイを置くスロットのフォルダを1つに決める<see cref="GameReplayDir"/>とは候補も順番も違う。
    /// </remarks>
    /// <param name="currentDirectory">作業フォルダの代わりに使うフォルダ。検査で使う。</param>
    /// <param name="virtualStoreRoot"><see cref="UserDataDir"/>に渡す。検査で差し替えるときだけ使う。</param>
    public IReadOnlyList<string> ReplayWatchDirs(string? currentDirectory = null,
                                                 string? virtualStoreRoot = null)
    {
        var cwd = currentDirectory ?? Directory.GetCurrentDirectory();
        var candidates = new List<string>();

        var gameDir = ReadGameDir();
        if (gameDir is not null)
        {
            candidates.Add(gameDir);
            if (UserDataDir(virtualStoreRoot) is { } userData) candidates.Add(userData);
        }
        candidates.AddRange(ReplayExtraDirs());

        // 予備のフォルダ。ゲームのフォルダが分かっていても足す。重なるものは最後に除く
        candidates.Add(Path.Combine(cwd, GameReplayDirName));
        candidates.Add(Path.Combine(cwd, AdonisWatchDirName));
        candidates.Add(Path.Combine(cwd, HiganWatchDirName));
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (!string.IsNullOrEmpty(local))
        {
            // 末尾の「replay」を外すと花映塚のフォルダになる
            var fixedGameDir = Path.Combine([local, .. VirtualStoreReplaySegments[..^1]]);
            candidates.Add(Path.Combine(fixedGameDir, GameReplayDirName));
            candidates.Add(Path.Combine(fixedGameDir, AdonisWatchDirName));
            candidates.Add(Path.Combine(fixedGameDir, HiganWatchDirName));
        }

        // 先に入れた候補の下にあれば足さない。逆に先に入れた候補の親なら置き換える
        var kept = new List<string>();
        foreach (var raw in candidates)
        {
            var path = PathlibString(raw);
            if (kept.Any(k => IsAncestorOrSame(k, path))) continue;
            kept.RemoveAll(k => IsAncestorOrSame(path, k));
            kept.Add(path);
        }
        return kept;
    }

    /// <summary><paramref name="path"/>が<paramref name="ancestor"/>自身かその下にあるか。</summary>
    /// <remarks>文字のまま比べるので両方を<see cref="PathlibString"/>に通してから渡す。<see cref="IsUnderDir"/>と違い、絶対パスには直さない。</remarks>
    private static bool IsAncestorOrSame(string ancestor, string path)
    {
        if (string.Equals(ancestor, path, StringComparison.OrdinalIgnoreCase)) return true;
        var prefix = ancestor.TrimEnd('\\') + '\\';
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>フォルダが監視先（<see cref="ReplayWatchDirs"/>）のどれかと同じかその下にあるか。</summary>
    /// <remarks>
    /// 走査の「対象にするフォルダ」に監視先の外のフォルダが選ばれていないかを調べるために使う。
    /// 監視先には相対パスも入っている。フォルダ選択の画面が返す絶対パスと比べられるよう、両方を絶対パスに直す。
    /// </remarks>
    /// <param name="path">調べるフォルダ。実在しなくてもよい。</param>
    /// <param name="currentDirectory"><see cref="ReplayWatchDirs"/>に渡す。検査で使う。</param>
    public bool IsWithinReplayWatchDirs(string path, string? currentDirectory = null,
                                        string? virtualStoreRoot = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        string target;
        try { target = PathlibString(Path.GetFullPath(path)); }
        catch (Exception) { return false; } // 不正なパスは監視先の中とみなさない
        foreach (var raw in ReplayWatchDirs(currentDirectory, virtualStoreRoot))
        {
            string candidate;
            try { candidate = PathlibString(Path.GetFullPath(raw)); }
            catch (Exception) { continue; } // 不正な監視先は飛ばして残りと比べる
            if (IsAncestorOrSame(candidate, target)) return true;
        }
        return false;
    }

    /// <summary>パスの表記をそろえる。<c>/</c>を<c>\</c>に直し、重なった区切りと<c>.</c>を除く。</summary>
    /// <remarks>
    /// 設定に<c>D:/x</c>と書かれていても既存の記録と同じ<c>D:\x</c>の表記にする。
    /// 相対パスは絶対パスに直さない。<c>..</c>も解決しない。
    /// 共有名のないUNC、3つ以上の区切りで始まるパス、<c>\\?\</c>で始まるパスには対応していない。リプレイの置き場所にはならないため。
    /// </remarks>
    private static string PathlibString(string path)
    {
        var s = path.Replace('/', '\\');
        string drive = "", root = "";
        int rest = 0;
        // UNCは「\\server\share」までをドライブ名と同じに扱う。共有名がなければUNCとみなさない
        if (s.Length > 2 && s[0] == '\\' && s[1] == '\\' && s[2] != '\\')
        {
            int server = s.IndexOf('\\', 2);
            int share = server < 0 ? -1 : s.IndexOf('\\', server + 1);
            if (server > 2 && server + 1 < s.Length && (share < 0 || share > server + 1))
            {
                rest = share < 0 ? s.Length : share;
                drive = s[..rest];
                root = "\\";
            }
        }
        if (drive.Length == 0)
        {
            if (s.Length >= 2 && s[1] == ':') { drive = s[..2]; rest = 2; }
            if (rest < s.Length && s[rest] == '\\') root = "\\";
        }
        var parts = new List<string>();
        foreach (var part in s[rest..].Split('\\'))
        {
            if (part.Length > 0 && part != ".") parts.Add(part);
        }
        var text = drive + root + string.Join('\\', parts);
        return text.Length == 0 ? "." : text;
    }

    /// <summary>置き場所と「自分の名前」の設定を検査が読む行にして返す（<c>--dump-replay-watch</c>）。</summary>
    /// <remarks>フォルダ名や名前に含まれるタブと改行はエスケープしない。検査ではこれらを含む名前を使わない。</remarks>
    /// <param name="args">
    /// <c>--root &lt;フォルダ&gt;</c>: <see cref="Resolve(string)"/>に渡すフォルダ。なければ<see cref="Default"/>を使う。
    /// <c>--cwd &lt;フォルダ&gt;</c>: 作業フォルダの代わりに使うフォルダ。
    /// <c>--virtual-store-root &lt;フォルダ&gt;</c>: <see cref="UserDataDir"/>が使う<c>VirtualStore</c>のフォルダ。
    /// </param>
    public static IReadOnlyList<string> ReplayWatchDumpLines(IReadOnlyList<string> args)
    {
        string? root = null, cwd = null, vroot = null;
        for (int i = 0; i + 1 < args.Count; i++)
        {
            if (args[i] == "--root") root = args[i + 1];
            else if (args[i] == "--cwd") cwd = args[i + 1];
            else if (args[i] == "--virtual-store-root") vroot = args[i + 1];
        }
        var paths = root is null ? Default : Resolve(root);
        var dirs = paths.ReplayWatchDirs(cwd, vroot);
        var own = paths.OwnNames;
        string Flag(bool? v) => v is null ? "-" : v.Value ? "1" : "0";
        var lines = new List<string>
        {
            "fact\tmode\t" + paths.Mode,
            "fact\tdata_root\t" + paths.DataRoot,
            "fact\tconfig_path\t" + paths.ConfigPath,
            "fact\tconfig_loaded\t" + (paths.ConfigLoaded ? "1" : "0"),
            "fact\tlocalappdata\t" + (Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? ""),
            "fact\tcwd\t" + (cwd ?? Directory.GetCurrentDirectory()),
            "fact\textra\t" + paths.ReplayExtraDirs().Count.ToString(CultureInfo.InvariantCulture),
            "fact\tlogs_dir\t" + paths.LogsDir,
            "fact\tgame_dir\t" + (paths.ReadGameDir() ?? ""),
            "fact\tuser_data_dir\t" + (paths.UserDataDir(vroot) ?? ""),
            "fact\tgame_replay_dir\t" + (paths.GameReplayDir(cwd, vroot) ?? ""),
            // 「-」はNamesがnullのとき（鍵がないときは既定値が入るので通常は起きない）。「0」= 空の並び
            "own\tnames\t" + (own.Names is null ? "-"
                              : own.Names.Count.ToString(CultureInfo.InvariantCulture)),
            "own\tignore_case\t" + Flag(own.IgnoreCase),
            "own\tpartial\t" + Flag(own.Partial),
        };
        for (int i = 0; i < (own.Names?.Count ?? 0); i++)
            lines.Add("ownname\t" + i.ToString(CultureInfo.InvariantCulture) + "\t=" + own.Names![i]);
        for (int i = 0; i < dirs.Count; i++)
        {
            lines.Add("dir\t" + i.ToString(CultureInfo.InvariantCulture) + "\t" + dirs[i]
                      + "\t" + (Directory.Exists(dirs[i]) ? "1" : "0"));
        }
        // --rootで別のフォルダを指定したときは起動時の記録とは関係がないので出さない
        if (root is null)
        {
            foreach (var note in LayoutNotes) lines.Add("layoutnote\t" + (note.Warn ? "1" : "0") + "\t" + note.Text);
        }
        lines.Add("end\t" + dirs.Count.ToString(CultureInfo.InvariantCulture));
        return lines;
    }

    /// <summary>先頭の<c>~</c>を利用者のホームフォルダに置き換える。<c>~user</c>の形は置き換えない。</summary>
    private static string ExpandUser(string path)
    {
        if (path.Length == 0 || path[0] != '~') return path;
        if (path.Length > 1 && path[1] != '/' && path[1] != Path.DirectorySeparatorChar) return path;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length == 0) return path;
        return path.Length == 1 ? home : Path.Combine(home, path[2..]);
    }


    /// <summary>Windowsが書き込みを保護しているフォルダ。</summary>
    /// <remarks>32bitのアプリが書き込むと書き込み先が<c>%LOCALAPPDATA%\VirtualStore</c>に変わる。このアプリは64bitなので書き込み先は変わらない。書き込みはそのまま失敗する。</remarks>
    private static IEnumerable<string> ProtectedRoots()
    {
        foreach (var v in new[] { "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "SystemRoot" })
        {
            var p = Environment.GetEnvironmentVariable(v);
            if (!string.IsNullOrWhiteSpace(p)) yield return Path.GetFullPath(p);
        }
    }

    /// <summary>Windowsが書き込みを保護しているフォルダ自身かその下にあるか。</summary>
    public static bool IsUnderProtectedRoot(string path)
    {
        var full = Path.GetFullPath(path);
        foreach (var root in ProtectedRoots())
        {
            if (full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>パスに対応する<c>VirtualStore</c>側のファイルかフォルダを返す。実在しなければ<c>null</c>。</summary>
    /// <remarks>
    /// 例: <c>C:\Program Files\X\y.db</c> → <c>%LOCALAPPDATA%\VirtualStore\Program Files\X\y.db</c>
    /// 調べられなかったときも<c>null</c>を返すので<c>null</c>でも「ない」とは言い切れない。
    /// </remarks>
    public static string? FindVirtualStoreShadow(string path, string? virtualStoreRoot = null)
    {
        try
        {
            var root0 = virtualStoreRoot ?? DefaultVirtualStoreRoot();
            if (string.IsNullOrEmpty(root0)) return null;
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return null;
            var shadow = Path.Combine(root0, full[root.Length..]);
            return File.Exists(shadow) || Directory.Exists(shadow) ? shadow : null;
        }
        catch (Exception) // パスが不正など。補助の情報なので診断は続ける
        {
            return null;
        }
    }

    /// <summary>このPCの<c>VirtualStore</c>のフォルダ。<c>%LOCALAPPDATA%</c>を取得できなければ空。</summary>
    public static string DefaultVirtualStoreRoot()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrEmpty(local) ? "" : Path.Combine(local, "VirtualStore");
    }

    /// <summary>フォルダに書き込めるかを小さなファイルを実際に作って調べる。</summary>
    /// <remarks>アクセス権（ACL）の設定からは判定しない。継承・拒否・書き込み先の変更が関わると実際の結果と合わないため。作ったファイル（<c>.th09-write-probe-&lt;GUID&gt;</c>）は最後に消す。</remarks>
    public static PathProbe Probe(string directory, bool probe = true, string? virtualStoreRoot = null)
    {
        var shadow = FindVirtualStoreShadow(directory, virtualStoreRoot);
        if (!probe) return new PathProbe(directory, null, null, shadow);

        // 診断で空のフォルダを増やさないよう、フォルダは作らない。まだなければ上にある実在のフォルダに書き込めるかで判断する
        var probeDir = NearestExisting(directory, out var blocker);
        if (blocker is not null)
            return new PathProbe(directory, false,
                                 "同じ名前のファイルがパスの途中にあります: " + blocker, shadow, blocker);
        if (probeDir is null)
            return new PathProbe(directory, false, "存在するフォルダが見つかりません", shadow, null);

        var file = Path.Combine(probeDir, ".th09-write-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllBytes(file, [0x54, 0x48, 0x30, 0x39]);
            return new PathProbe(directory, true, null, shadow, probeDir);
        }
        catch (Exception e)
        {
            return new PathProbe(directory, false, e.GetType().Name + ": " + e.Message, shadow, probeDir);
        }
        finally
        {
            try { if (File.Exists(file)) File.Delete(file); }
            catch (Exception) { /* 消せなくても診断は続ける（残るのは4バイトのファイル） */ }
        }
    }

    /// <summary>置き場所を調べて書き込めなければ理由と対処方法を文にして返す。</summary>
    /// <param name="probe">実際に書き込んで調べるかどうか。調べなければ<see cref="PathProbe.Writable"/>は<c>null</c>になる。</param>
    /// <param name="virtualStoreRoot"><c>VirtualStore</c>のフォルダ。検査で差し替えるときだけ渡す。</param>
    public PathReport Diagnose(bool probe = true, string? virtualStoreRoot = null)
    {
        var dirs = new List<string> { DataRoot };
        foreach (var p in new[] { MainDb, Layer0Db })
        {
            var d = Path.GetDirectoryName(Path.GetFullPath(p));
            if (d is not null && !dirs.Contains(d, StringComparer.OrdinalIgnoreCase)) dirs.Add(d);
        }

        var probes = dirs.Select(d => Probe(d, probe, virtualStoreRoot)).ToList();
        var severity = PathSeverity.Ok;
        var lines = new List<string>
        {
            $"置き場所  : {DataRoot}",
            $"  決め方  : {(Mode == PathMode.Portable
                ? "exeの隣（ポータブル。配布時の既定）"
                : "開発中のリポジトリ直下（目印 " + string.Join(" と ", RepositoryMarkers) + " が揃っている）")}",
            $"  exe     : {ExeDir}",
            $"  設定    : {ConfigPath}{(ConfigLoaded ? "" : "  読み込めないため既定値で動作")}",
            $"  本体DB : {MainDb}{(MainDbFromConfig ? $"  ←{SettingsFileName}のdatabase" : "")}",
            $"  Layer 0 : {Layer0Db}{(Layer0DbFromConfig ? $"  ←{SettingsFileName}のlayer0_db_path" : "")}",
            $"  追加の監視先: {ConfigPath}の[paths] replay_extra_dirs",
            // 書き込みは試さないが、場所は表示する。別の場所のexeやDLLを使っていてもエラーが出ず気付きにくいため
            $"  native  : {NativeDir}",
        };

        // データが分かれていても設定した人が選んだ結果なので止めずに知らせる
        if (!IsUnder(DataRoot, MainDb) || !IsUnder(DataRoot, Layer0Db))
        {
            severity = PathSeverity.Warn;
            lines.Add("アプリのデータが保存先の外にあります（設定ファイルで指定されています）。");
            lines.Add("  意図した設定か確認してください。");
        }

        foreach (var p in probes)
        {
            if (p.Writable == false)
            {
                severity = PathSeverity.Fatal;
                lines.Add($"書き込めません: {p.Directory}");
                lines.Add($"  理由: {p.Reason}");
                if (IsUnderProtectedRoot(p.Directory))
                    lines.Add("  Windowsが書き込みを保護しているフォルダです"
                              + "（Program Files / Windowsの下）。");
                lines.Add("  記録は開始しません。別の場所への書き込みも行いません。");
                lines.Add("  対処方法: アプリのフォルダを書き込める場所（デスクトップ・ドキュメントなど）へ移動してください");
                // この2つの鍵は配布版では読まない
                if (!SettingsBuildInfo.IsDistribution)
                    lines.Add($"  開発者版は{ConfigPath}のdatabase / layer0_db_pathに絶対パスを指定する方法もあります");
            }
            else if (p.Writable is null && IsUnderProtectedRoot(p.Directory))
            {
                severity = severity == PathSeverity.Fatal ? severity : PathSeverity.Warn;
                lines.Add($"Windowsが保護しているフォルダの中にあります: {p.Directory}");
            }

            if (p.VirtualStoreShadow is not null)
            {
                severity = PathSeverity.Fatal;
                lines.Add($"{p.Directory}に書き込んだデータが、別の場所にあります:");
                lines.Add($"    {p.VirtualStoreShadow}");
                lines.Add("  WindowsのVirtualStoreによる転送です。"
                          + "どちらを使用するかは自動では判断しません。");
            }
        }

        if (severity == PathSeverity.Ok)
        {
            var made = probes.Where(x => x.Probed is not null
                                      && !string.Equals(x.Probed, x.Directory, StringComparison.OrdinalIgnoreCase))
                             .Select(x => $"{x.Directory}は未作成（{x.Probed}で確認）").ToList();
            lines.Add("書き込みの確認: ok" + (made.Count > 0 ? "  ※" + string.Join(" / ", made) : ""));
        }
        return new PathReport(severity, probes, lines);
    }

    /// <summary>上へたどって最初に見つかった実在のフォルダ。途中に同じ名前のファイルがあれば<c>null</c>を返し、そのファイルを<paramref name="blocker"/>に入れる。</summary>
    private static string? NearestExisting(string directory, out string? blocker)
    {
        blocker = null;
        var dir = new DirectoryInfo(Path.GetFullPath(directory));
        while (dir is not null)
        {
            if (Directory.Exists(dir.FullName)) return dir.FullName;
            // 同じ名前のファイルがあるとフォルダを作れない。上のフォルダに書き込めても「書き込める」とは判断しない
            if (File.Exists(dir.FullName)) { blocker = dir.FullName; return null; }
            dir = dir.Parent;
        }
        return null;
    }

    private static bool IsUnder(string root, string path)
    {
        var r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        var f = Path.GetFullPath(path);
        return f.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>置き場所に書き込めなければ例外を投げる。今は自己検査だけが使う。</summary>
    /// <exception cref="IOException">診断の結果が<see cref="PathSeverity.Fatal"/>のとき。</exception>
    public void EnsureWritable()
    {
        var report = Diagnose();
        if (report.Severity == PathSeverity.Fatal)
            throw new IOException(string.Join(Environment.NewLine, report.Lines));
    }
}
