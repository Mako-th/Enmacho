using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace TH09.Record;

/// <summary>バックアップするファイル。</summary>
/// <param name="RelPath">元のフォルダからの相対パス。区切りは<c>/</c>。</param>
/// <param name="Size">バイト数。</param>
public sealed record SaveDataFile(string RelPath, long Size);

/// <summary>バックアップする元のフォルダ。</summary>
/// <param name="Section">フォルダの種類。<see cref="SaveDataBackup.VirtualStoreSection"/>か<see cref="SaveDataBackup.GameDirSection"/>。</param>
/// <param name="Root">元のフォルダのパス。</param>
/// <param name="Files">バックアップするファイル。相対パスの順。</param>
/// <param name="Dirs">バックアップするフォルダの相対パス。空のフォルダも元の形で残すために使う。</param>
public sealed record SaveDataSource(string Section, string Root, IReadOnlyList<SaveDataFile> Files,
                                    IReadOnlyList<string> Dirs);

/// <summary>バックアップの計画。作るだけでは何もコピーしない。</summary>
public sealed record SaveDataPlan(IReadOnlyList<SaveDataSource> Sources)
{
    public int TotalFiles => Sources.Sum(s => s.Files.Count);

    public long TotalBytes => Sources.Sum(s => s.Files.Sum(f => f.Size));
}

/// <summary>バックアップできるかを調べた結果（<see cref="SaveDataBackup.CheckSpace"/>）。</summary>
/// <param name="Stop">バックアップせずに終わるときの結果。できるなら<c>null</c>。</param>
/// <param name="FreeBytes">置き場所の空き（バイト）。空きが読めないときと元が空のときは0。</param>
/// <param name="NeededBytes">必要な空き（バイト）。余裕の<see cref="SaveDataBackup.SpaceMarginBytes"/>を含む。</param>
public sealed record SaveDataSpaceCheck(SaveDataBackupResult? Stop, long FreeBytes, long NeededBytes);

public enum SaveDataBackupOutcome
{
    /// <summary>バックアップした。場所は<see cref="SaveDataBackupResult.Folder"/>。</summary>
    Done,

    /// <summary>元に何もないので何も作らなかった。</summary>
    NothingToBack,

    /// <summary>空きが足りないので何も作らなかった。</summary>
    NotEnoughSpace,

    /// <summary>空きを読めなかったので何も作らなかった。</summary>
    FreeSpaceUnknown,
}

/// <summary>バックアップを取った結果。</summary>
/// <param name="Folder">作ったフォルダ。バックアップしなかったときは<c>null</c>。</param>
/// <param name="VirtualStoreFiles">VirtualStore側のファイルの本数。作る前に数えた計画の値で、コピーの結果ではない。</param>
/// <param name="GameDirFiles">ゲームのフォルダ側のファイルの本数。作る前に数えた計画の値で、コピーの結果ではない。</param>
/// <param name="Bytes">計画の合計バイト数。コピーの結果ではない。</param>
/// <param name="FreeBytes">置き場所の空き（バイト）。空きが読めなければ0。</param>
/// <param name="NeededBytes">必要な空き（バイト）。余裕を含む。</param>
public sealed record SaveDataBackupResult(SaveDataBackupOutcome Outcome, string? Folder, int VirtualStoreFiles,
                                          int GameDirFiles, long Bytes, long FreeBytes, long NeededBytes);

/// <summary>バックアップと今のファイルを比べた結果。ファイルは<c>VirtualStore/score.dat</c>のように<c>元のフォルダの種類/相対パス</c>で表す。</summary>
/// <param name="Changed">大きさか中身（SHA-256）が違うファイル。</param>
/// <param name="Added">今だけにあるファイル。</param>
/// <param name="Removed">バックアップだけにあるファイル。</param>
/// <param name="ScanLeftovers"><paramref name="Added"/>のうち走査の一時ファイル。走査が正常に終われば消えるので残っていれば後始末が終わっていない。</param>
/// <param name="Checked">バックアップに入っているファイルの数。</param>
public sealed record SaveDataComparison(IReadOnlyList<string> Changed, IReadOnlyList<string> Added,
                                        IReadOnlyList<string> Removed, IReadOnlyList<string> ScanLeftovers,
                                        int Checked)
{
    public bool Unchanged => Changed.Count == 0 && Added.Count == 0 && Removed.Count == 0;
}

/// <summary>ゲームのセーブデータをバックアップして後で今の中身と比べる。</summary>
/// <remarks>
/// 走査がセーブデータ（<c>score.dat</c>・<c>th09.cfg</c>・リプレイ）を変えていないことを後から調べられるようにする。置き場所は<see cref="Paths.SaveDataBackupRoot"/>でLayer 0のバックアップ（<see cref="BackupLayout"/>）とは別。
/// 元のフォルダは2つ:
/// <c>VirtualStore</c>側の花映塚のフォルダ（<see cref="Paths.UserDataDirFor"/>）: 中身を全部。保護されたフォルダにゲームが書き込むとWindowsが書き込み先をこのフォルダに変える
/// ゲームのフォルダ: セーブデータの名前（<see cref="IsSaveDataName"/>）のものだけ。ゲーム本体のファイルは入れない
/// 元のファイルは読むだけで、書き込むのは置き場所の下だけ。
/// 読めないファイルがあれば例外にする。一部が欠けたバックアップを完成したものと思い込ませないため。
/// </remarks>
public static class SaveDataBackup
{
    public const string VirtualStoreSection = "VirtualStore";

    public const string GameDirSection = "GameDir";

    /// <summary>コピーしたファイルの目録（相対パス・大きさ・SHA-256）。最後に書くのでこのファイルがないフォルダは完成していない。</summary>
    public const string ManifestName = "th09_save_data_manifest.tsv";

    /// <summary>目録の1行目。形式の違うファイルを見分ける。</summary>
    public const string ManifestMagic = "th09-save-data-backup-v1";

    /// <summary>ゲームのフォルダからバックアップするファイルとフォルダの名前。大文字と小文字は区別しない。</summary>
    /// <remarks>
    /// <c>VirtualStore</c>側の花映塚のフォルダにできるもの（ゲームやツールが書き込むもの）を基準に選んである。
    /// <c>adonis2.ini</c>と<c>vpatch.ini</c>は<c>VirtualStore</c>側にできない設定ファイルなので入れていない。
    /// </remarks>
    public static readonly IReadOnlyList<string> GameDirNames =
    [
        "score.dat", "adonis_config.ini", "log.txt", "thd3d8mitigationlog.txt", "snapshot",
        Paths.GameReplayDirName, Paths.HiganWatchDirName,
    ];

    /// <summary>ゲームのフォルダからバックアップするものの名前の先頭の部分。大文字と小文字は区別しない。</summary>
    /// <remarks>
    /// <c>ReplayAutoSave</c>: adonis2の保存先。バージョンによって<c>ReplayAutoSave</c>か<c>ReplayAutoSaveTest</c>（<see cref="Paths.AdonisWatchDirName"/>）になる
    /// <c>th09.cfg</c>: 利用者が名前の後ろに文字を足して残したコピーも入れる
    /// </remarks>
    public static readonly IReadOnlyList<string> GameDirPrefixes = ["ReplayAutoSave", "th09.cfg"];

    /// <summary>コピーした後もドライブに残す空き（バイト）。ドライブがいっぱいになるのを避けるための値で、実測で決めたものではない。</summary>
    public const long SpaceMarginBytes = 256L * 1024 * 1024;

    /// <summary>ゲームのフォルダの直下にあるファイルかフォルダの名前がセーブデータのものか。</summary>
    public static bool IsSaveDataName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        foreach (var n in GameDirNames)
            if (string.Equals(name, n, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var p in GameDirPrefixes)
            if (name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>バックアップの計画を作る。読むだけ。</summary>
    /// <param name="gameDir">ゲームのフォルダ（<see cref="Paths.ReadGameDir"/>）。<c>null</c>なら既定の場所にインストールしたときの<c>VirtualStore</c>側だけを調べる。</param>
    /// <param name="virtualStoreRoot"><c>VirtualStore</c>のフォルダ。検査で差し替えるときだけ渡す。</param>
    public static SaveDataPlan Plan(string? gameDir, string? virtualStoreRoot = null)
    {
        var sources = new List<SaveDataSource>();
        var vs = gameDir is null
            ? Paths.FixedVirtualStoreGameDir(virtualStoreRoot)
            : Paths.UserDataDirFor(gameDir, virtualStoreRoot);
        if (vs is not null && Directory.Exists(vs))
            sources.Add(Collect(VirtualStoreSection, vs, _ => true));
        if (gameDir is not null && Directory.Exists(gameDir))
            sources.Add(Collect(GameDirSection, gameDir, IsSaveDataName));
        return new SaveDataPlan(sources);
    }

    // 既定では隠しファイルとシステムファイル（Thumbs.dbなど）が除かれるので除かない設定にする
    private static readonly EnumerationOptions Walk = new()
    {
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        ReturnSpecialDirectories = false,
    };

    /// <summary>たどるフォルダの深さの上限。リンクが元のフォルダに戻っていると終わらなくなるため。</summary>
    private const int MaxDepth = 32;

    private static SaveDataSource Collect(string section, string root, Func<string, bool> accept)
    {
        var files = new List<SaveDataFile>();
        var dirs = new List<string>();
        foreach (var path in Directory.EnumerateFileSystemEntries(root, "*", Walk))
        {
            var name = Path.GetFileName(path);
            if (!accept(name)) continue;
            if (Directory.Exists(path)) Descend(root, path, 1, files, dirs);
            else files.Add(new SaveDataFile(Rel(root, path), new FileInfo(path).Length));
        }
        files.Sort((a, b) => string.CompareOrdinal(a.RelPath, b.RelPath));
        dirs.Sort(StringComparer.Ordinal);
        return new SaveDataSource(section, Path.GetFullPath(root), files, dirs);
    }

    private static void Descend(string root, string dir, int depth, List<SaveDataFile> files, List<string> dirs)
    {
        if (depth > MaxDepth)
            throw new IOException("フォルダが深すぎます（リンクの輪かもしれません）: " + dir);
        dirs.Add(Rel(root, dir));
        foreach (var path in Directory.EnumerateFileSystemEntries(dir, "*", Walk))
        {
            if (Directory.Exists(path)) Descend(root, path, depth + 1, files, dirs);
            else files.Add(new SaveDataFile(Rel(root, path), new FileInfo(path).Length));
        }
    }

    private static string Rel(string root, string path)
        => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');

    /// <summary>セーブデータをバックアップする。</summary>
    /// <remarks>
    /// 1. 前に途中で終わったときの作業用フォルダ（<c>.writing_*</c>）を消す
    /// 2. 空きを調べる。足りなければ何も作らずに終わる
    /// 3. フォルダの名前を決める（<see cref="PickName"/>）
    /// 4. 作業用フォルダにコピーして最後に目録を書く
    /// 5. 作業用フォルダの名前を3の名前に変える
    /// 途中で終わると作業用フォルダのままなので完成したバックアップと間違えない。
    /// </remarks>
    /// <param name="freeBytesOf">置き場所の空きを返す関数。<c>null</c>を返すと「読めない」になる。診断と検査で差し替える。</param>
    /// <param name="moveDirectory">フォルダの名前を変える関数。検査で差し替える。</param>
    /// <param name="sleepMs">やり直すまで待つ関数。検査で差し替える。</param>
    public static SaveDataBackupResult Run(SaveDataPlan plan, string backupRoot, DateTime now,
                                           Func<string, long?>? freeBytesOf = null,
                                           Action<string, string>? moveDirectory = null,
                                           Action<int>? sleepMs = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentException.ThrowIfNullOrEmpty(backupRoot);
        var vsCount = plan.Sources.Where(s => s.Section == VirtualStoreSection).Sum(s => s.Files.Count);
        var gdCount = plan.Sources.Where(s => s.Section == GameDirSection).Sum(s => s.Files.Count);
        // 空きを調べる前に消す。残った分で空きが足りなくなると消さないまま終わるため
        DeleteStaleStaging(backupRoot);
        var check = CheckSpace(plan, backupRoot, freeBytesOf);
        if (check.Stop is { } stop) return stop;
        var needed = check.NeededBytes;
        var free = (long?)check.FreeBytes;

        Directory.CreateDirectory(backupRoot);
        var name = PickName(backupRoot, now);
        var staging = Path.Combine(backupRoot, StagingPrefix + name);
        var final = Path.Combine(backupRoot, name);
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        try
        {
            Directory.CreateDirectory(staging);
            var lines = new List<string>
            {
                ManifestMagic,
                "created\t" + now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
            };
            foreach (var s in plan.Sources)
                lines.Add("source\t" + s.Section + "\t" + s.Root);
            foreach (var s in plan.Sources)
            {
                var dest = Path.Combine(staging, s.Section);
                Directory.CreateDirectory(dest);
                foreach (var d in s.Dirs) Directory.CreateDirectory(Path.Combine(dest, d));
                foreach (var f in s.Files)
                {
                    var from = Path.Combine(s.Root, f.RelPath);
                    var to = Path.Combine(dest, f.RelPath);
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(from, to, overwrite: false);
                    // 計画を作った後に元のファイルが大きくなっていることがあるので大きさもSHA-256もコピーから取る
                    lines.Add("file\t" + s.Section + "\t" + f.RelPath + "\t"
                              + new FileInfo(to).Length.ToString(CultureInfo.InvariantCulture) + "\t" + Sha256Of(to));
                }
            }
            File.WriteAllLines(Path.Combine(staging, ManifestName), lines, new UTF8Encoding(false));
            MoveWithRetry(staging, final, moveDirectory ?? Directory.Move, sleepMs ?? Thread.Sleep);
        }
        catch
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* 作業用フォルダが残るだけ。次の回に消す */ }
            throw;
        }
        return new SaveDataBackupResult(SaveDataBackupOutcome.Done, final, vsCount, gdCount, plan.TotalBytes,
                                        free.Value, needed);
    }

    private const string StagingPrefix = ".writing_";

    /// <summary>途中で終わったときの作業用フォルダを消す。消せなくても今回のバックアップは続ける。</summary>
    private static void DeleteStaleStaging(string backupRoot)
    {
        if (!Directory.Exists(backupRoot)) return;
        foreach (var dir in Directory.GetDirectories(backupRoot, StagingPrefix + "*"))
        {
            try { Directory.Delete(dir, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>名前の変更をやり直すまで待つ時間（ミリ秒）。合計で3秒。</summary>
    private static readonly int[] MoveRetryDelaysMs = [200, 400, 800, 1600];

    /// <summary>作業用フォルダの名前を変える。失敗したら少し待ってやり直す。</summary>
    /// <remarks>コピーした直後はウイルス対策ソフトなどがファイルを開いていて名前の変更を一時的に拒否されることがある。書き込めない場所ならコピーで失敗しているのでここまで来ない。</remarks>
    private static void MoveWithRetry(string from, string to, Action<string, string> move, Action<int> sleepMs)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                move(from, to);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       && attempt < MoveRetryDelaysMs.Length)
            {
                sleepMs(MoveRetryDelaysMs[attempt]);
            }
        }
    }

    /// <summary>バックアップできるかを調べる（元が空でないか・空きが読めて足りるか）。何も作らない。</summary>
    /// <remarks>
    /// <see cref="Run"/>のほか、本体DBを空にする走査が空にする前に呼ぶ（<c>TH09.Drive.ScanSaveData.Preflight</c>）。空にした後でバックアップできないと分かるのを防ぐため。
    /// コピーの途中の失敗は実際にコピーしないと分からない。
    /// </remarks>
    /// <param name="freeBytesOf"><see cref="Run"/>と同じ。</param>
    public static SaveDataSpaceCheck CheckSpace(SaveDataPlan plan, string backupRoot,
                                                Func<string, long?>? freeBytesOf = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentException.ThrowIfNullOrEmpty(backupRoot);
        var vsCount = plan.Sources.Where(s => s.Section == VirtualStoreSection).Sum(s => s.Files.Count);
        var gdCount = plan.Sources.Where(s => s.Section == GameDirSection).Sum(s => s.Files.Count);
        if (plan.Sources.Count == 0 || (plan.TotalFiles == 0 && plan.Sources.All(s => s.Dirs.Count == 0)))
            return new SaveDataSpaceCheck(
                new SaveDataBackupResult(SaveDataBackupOutcome.NothingToBack, null, 0, 0, 0, 0, 0), 0, 0);

        var needed = plan.TotalBytes + SpaceMarginBytes;
        var free = (freeBytesOf ?? FreeBytesOfDrive)(backupRoot);
        if (free is null)
            return new SaveDataSpaceCheck(
                new SaveDataBackupResult(SaveDataBackupOutcome.FreeSpaceUnknown, null, vsCount, gdCount,
                                         plan.TotalBytes, 0, needed), 0, needed);
        if (free.Value < needed)
            return new SaveDataSpaceCheck(
                new SaveDataBackupResult(SaveDataBackupOutcome.NotEnoughSpace, null, vsCount, gdCount,
                                         plan.TotalBytes, free.Value, needed), free.Value, needed);
        return new SaveDataSpaceCheck(null, free.Value, needed);
    }

    /// <summary>まだ使われていないフォルダの名前を選ぶ。<c>YYYYMMDD</c>、<c>YYYYMMDD_HHMMSS</c>、その後ろに<c>_2</c>からの番号を付けたものの順に試す。</summary>
    /// <remarks>走査のウィンドウで置き場所を表示するときにも使う。フォルダは作らない。</remarks>
    public static string PickName(string root, DateTime now)
    {
        var day = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        if (!Taken(root, day)) return day;
        var withTime = day + "_" + now.ToString("HHmmss", CultureInfo.InvariantCulture);
        if (!Taken(root, withTime)) return withTime;
        for (var n = 2; ; n++)
        {
            var candidate = withTime + "_" + n.ToString(CultureInfo.InvariantCulture);
            if (!Taken(root, candidate)) return candidate;
        }
    }

    private static bool Taken(string root, string name)
        => Directory.Exists(Path.Combine(root, name)) || File.Exists(Path.Combine(root, name));

    /// <summary>置き場所があるドライブの空き。まだ無いフォルダなら上へ辿って実在するフォルダのドライブで見る。</summary>
    private static long? FreeBytesOfDrive(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full);
            return string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Sha256Of(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>バックアップと今のファイルを比べる。</summary>
    /// <remarks>
    /// 今のファイルは目録に書いてある元のフォルダから探す。設定のゲームのフォルダが変わっていてもバックアップした場所と比べられる。
    /// 更新日時は見ない。ゲームは終了するたびに<c>th09.cfg</c>・<c>log.txt</c>・<c>score.dat</c>を同じ中身で書き直すことがあるため。
    /// SHA-256は大きさが同じファイルだけ計算する。
    /// </remarks>
    /// <param name="backupFolder">完成したバックアップのフォルダ。</param>
    /// <param name="isScanTemp">走査の一時ファイルかを判定する関数。引数は<c>元のフォルダの種類/相対パス</c>。</param>
    /// <exception cref="InvalidDataException">目録がないか形式が違う。</exception>
    public static SaveDataComparison Compare(string backupFolder, Func<string, bool>? isScanTemp = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(backupFolder);
        var manifestPath = Path.Combine(backupFolder, ManifestName);
        if (!File.Exists(manifestPath))
            throw new InvalidDataException("目録がありません（取り終えたバックアップではありません）: " + manifestPath);
        var lines = File.ReadAllLines(manifestPath, Encoding.UTF8);
        if (lines.Length == 0 || lines[0] != ManifestMagic)
            throw new InvalidDataException("目録の形式が違います: " + manifestPath);

        var roots = new Dictionary<string, string>(StringComparer.Ordinal);
        var recorded = new Dictionary<string, (long Size, string Sha)>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var cols = line.Split('\t');
            switch (cols[0])
            {
                case "created":
                    break;
                case "source" when cols.Length == 3:
                    roots[cols[1]] = cols[2];
                    break;
                case "file" when cols.Length == 5
                                 && long.TryParse(cols[3], NumberStyles.None, CultureInfo.InvariantCulture, out var size):
                    recorded[cols[1] + "/" + cols[2]] = (size, cols[4]);
                    break;
                default:
                    throw new InvalidDataException("目録に読めない行があります: " + line);
            }
        }

        var changed = new List<string>();
        var added = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (section, root) in roots)
        {
            if (!Directory.Exists(root)) continue; // 中のファイルは全部removedになる
            var now = Collect(section, root, section == GameDirSection ? IsSaveDataName : _ => true);
            foreach (var f in now.Files)
            {
                var key = section + "/" + f.RelPath;
                seen.Add(key);
                if (!recorded.TryGetValue(key, out var was)) { added.Add(key); continue; }
                if (was.Size != f.Size || !string.Equals(was.Sha, Sha256Of(Path.Combine(root, f.RelPath)),
                                                         StringComparison.Ordinal))
                    changed.Add(key);
            }
        }
        var removed = recorded.Keys.Where(k => !seen.Contains(k)).ToList();
        changed.Sort(StringComparer.Ordinal);
        added.Sort(StringComparer.Ordinal);
        removed.Sort(StringComparer.Ordinal);
        var leftovers = isScanTemp is null ? [] : added.Where(isScanTemp).ToList();
        return new SaveDataComparison(changed, added, removed, leftovers, recorded.Count);
    }
}
