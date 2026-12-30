using System.Globalization;
using System.Runtime.Versioning;

using IOPath = System.IO.Path;

namespace TH09.Record;

/// <summary>バックアップのフォルダ1つとその大きさ。</summary>
/// <param name="Bytes">中のファイルの大きさの合計。</param>
/// <param name="Files">中のファイルの数。</param>
public sealed record BackupFolder(string Path, long Bytes, int Files);

/// <summary>一覧に出すバックアップ1つ。</summary>
/// <param name="Complete"><c>true</c> = 完成している、<c>false</c> = 未完成のまま残っている。</param>
public sealed record BackupEntry(BackupFolder Folder, bool Complete);

/// <summary>消せるバックアップの一覧。</summary>
/// <param name="Entries">完成したものと未完成のもの。古い順。</param>
/// <param name="InProgress">作っている最中のバックアップの数。消せないので<paramref name="Entries"/>には入れない。</param>
public sealed record BackupInventory(IReadOnlyList<BackupEntry> Entries, int InProgress);

/// <summary>バックアップを1つ消した結果。消せなければ<c>Removed</c>が<c>null</c>になり<c>Reason</c>に理由が入る。</summary>
/// <param name="Removed">消したフォルダ。大きさは消す前に調べた値。</param>
public sealed record BackupRemoveResult(BackupFolder? Removed, string? Reason);

/// <summary>走査の前に取ったバックアップのフォルダを見分け、一覧を作り、消す。</summary>
/// <remarks>
/// 1回分のバックアップは<c>scan_&lt;日時&gt;</c>のフォルダに入る。取るのは<c>TH09.Drive</c>の<c>ScanBackup</c>。フォルダの状態は3つある。
/// 完成: 目印のファイル（<see cref="ManifestName"/>）がある
/// 未完成: 目印がなく、<see cref="StaleGraceMinutes"/>分以上更新されていない。途中で失敗した残りなのでバックアップとして使えない
/// 作っている最中: 目印がなく、最近更新された
/// 名前の形が違うもの（手で置いたバックアップなど）は一覧に出さず、消しもしない。
/// <c>TH09.Shell</c>は<c>TH09.Drive</c>を参照できない。両方が同じ判定を使えるように<c>TH09.Record</c>に置く。
/// </remarks>
[SupportedOSPlatform("windows")]
public static class BackupLayout
{
    /// <summary>バックアップのフォルダ名の先頭。後ろに日時が続く。</summary>
    public const string Prefix = "scan_";

    /// <summary>バックアップのフォルダ名の日時の形。この形と違うフォルダはバックアップとみなさない。</summary>
    public const string StampFormat = "yyyyMMdd_HHmmss";

    /// <summary>バックアップの最後に書く目印のファイル。これがなければ完成していない。</summary>
    public const string ManifestName = "th09_scan_backup.txt";

    /// <summary>目印のないフォルダを未完成とみなすまでの分数。</summary>
    /// <remarks>作っている最中のフォルダにもまだ目印がない。最近更新されたフォルダを除かないと走査が作っているバックアップを消してしまう。</remarks>
    public const int StaleGraceMinutes = 10;

    /// <summary>完成したバックアップか。</summary>
    /// <param name="root">バックアップの置き場所。</param>
    /// <param name="path">調べるフォルダ。</param>
    public static bool IsOwnBackup(string root, string path)
        => Shaped(root, path) && File.Exists(IOPath.Combine(path, ManifestName));

    /// <summary>未完成のまま残ったバックアップかどうか。作っている最中のものは含めない。</summary>
    public static bool IsStaleBackup(string root, string path, DateTime now)
        => Shaped(root, path)
           && !File.Exists(IOPath.Combine(path, ManifestName))
           // フォルダの更新時刻は中のファイルに書き足しても変わらないことがあるので中のファイルの時刻も見る
           && LastWrite(path) <= now.AddMinutes(-StaleGraceMinutes);

    /// <summary><paramref name="root"/>の直下のフォルダで、名前が<c>scan_&lt;日時&gt;</c>の形か。</summary>
    public static bool Shaped(string root, string path)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(path);
        if (!Directory.Exists(path)) return false;
        var parent = IOPath.GetDirectoryName(IOPath.GetFullPath(path));
        if (parent is null || !SamePath(parent, root)) return false;
        var name = IOPath.GetFileName(IOPath.GetFullPath(path));
        if (!name.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        var stamp = name[Prefix.Length..];
        return DateTime.TryParseExact(stamp, StampFormat, CultureInfo.InvariantCulture,
                                      DateTimeStyles.None, out _);
    }

    /// <summary>バックアップのフォルダを消す。</summary>
    /// <remarks>目印を先に消す。途中で失敗したときに、一部のファイルが欠けたフォルダを完成したバックアップと見分けられなくなるのを防ぐ。</remarks>
    public static void DeleteFolder(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        File.Delete(IOPath.Combine(path, ManifestName));
        Directory.Delete(path, recursive: true);
    }

    /// <summary>未完成のバックアップを全部消す。完成したものは消さない。</summary>
    /// <remarks>
    /// アプリ本体の起動時と走査が呼ぶ。完成したバックアップを1つに減らすのは走査（<c>ScanBackup.Run</c>）だけ。新しいバックアップを取る前に減らすと戻せるものが少なくなる。
    /// 消せないフォルダがあっても残りを続ける。
    /// </remarks>
    /// <param name="onRemoved">1つ消すたびに呼ぶ。</param>
    /// <param name="onFailed">消せなかった理由を渡して呼ぶ。</param>
    /// <returns>消したバックアップ。</returns>
    public static IReadOnlyList<BackupFolder> TidyStale(
        string root, DateTime now,
        Action<BackupFolder>? onRemoved = null, Action<string>? onFailed = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        var removed = new List<BackupFolder>();
        if (!Directory.Exists(root)) return removed;
        foreach (var entry in Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal))
        {
            BackupFolder weighed;
            try
            {
                // IsStaleBackupとWeighも中のファイルを調べるので、読めないフォルダでは例外になる
                if (!IsStaleBackup(root, entry, now)) continue;
                weighed = Weigh(entry);
                Directory.Delete(entry, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                onFailed?.Invoke("未完成のバックアップを消せませんでした: " + entry
                                 + "（" + ex.GetType().Name + ": " + ex.Message + "）");
                continue;
            }
            removed.Add(weighed);
            onRemoved?.Invoke(weighed);
        }
        return removed;
    }

    /// <summary>完成したバックアップと未完成のバックアップを古い順に返す。</summary>
    /// <remarks>作っている最中のものは数だけを返す。画面が、消せないバックアップがあることを知らせるのに使う。</remarks>
    public static BackupInventory List(string root, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(root);
        var entries = new List<BackupEntry>();
        var inProgress = 0;
        if (!Directory.Exists(root)) return new BackupInventory(entries, inProgress);
        foreach (var entry in Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal))
        {
            if (IsOwnBackup(root, entry)) entries.Add(new BackupEntry(Weigh(entry), true));
            else if (IsStaleBackup(root, entry, now)) entries.Add(new BackupEntry(Weigh(entry), false));
            else if (Shaped(root, entry)) inProgress++;
        }
        return new BackupInventory(entries, inProgress);
    }

    /// <summary>走査が動いているか。ほかのプロセスの走査も含む。</summary>
    /// <remarks><c>ScanLedger</c>を直接使うのは<c>TH09.Drive</c>だけと決めているので<c>TH09.Shell</c>はこの関数を使う。</remarks>
    public static bool ScanIsActiveElsewhere() => ScanLedger.ScanIsActive();

    /// <summary>バックアップを1つ消す。元には戻せない。</summary>
    /// <remarks>一覧を出した後に状態が変わることがあるので消す直前にもう一度調べる。完成でも未完成でもなければ何も消さず理由を返す。</remarks>
    public static BackupRemoveResult Remove(string root, string path, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(path);
        BackupFolder weighed;
        try
        {
            if (!IsOwnBackup(root, path) && !IsStaleBackup(root, path, now))
                return new BackupRemoveResult(null, "削除できるバックアップではありません（完成したバックアップでも、"
                                                    + "10分以上動いていない未完成のバックアップでもありません）: " + path);
            weighed = Weigh(path);
            DeleteFolder(IOPath.GetFullPath(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new BackupRemoveResult(null, "削除できませんでした: " + path
                                                + "（" + ex.GetType().Name + ": " + ex.Message + "）");
        }
        return new BackupRemoveResult(weighed, null);
    }

    /// <summary>大きさを単位の付いた文字列にする。</summary>
    /// <remarks>
    /// 1024で割って単位をKB・MB・GBと書くのはエクスプローラーの表示に合わせるため。
    /// 丸めは書式の<c>"F1"</c>に任せる。先に<c>Math.Round</c>を使うと2進数では半分に届いていない値まで切り上がることがある。
    /// </remarks>
    public static string Size(long bytes)
    {
        if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + "B";
        double v = bytes;
        foreach (var unit in new[] { "KB", "MB", "GB" })
        {
            v /= 1024.0;
            if (v < 1024.0) return v.ToString("F1", CultureInfo.InvariantCulture) + unit;
        }
        return (v / 1024.0).ToString("F1", CultureInfo.InvariantCulture) + "TB";
    }

    /// <summary>フォルダと中のファイルのうち最も新しい更新時刻。</summary>
    public static DateTime LastWrite(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var newest = Directory.GetLastWriteTime(path);
        foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            var t = File.GetLastWriteTime(f);
            if (t > newest) newest = t;
        }
        return newest;
    }

    /// <summary>フォルダの中のファイルの数と大きさの合計を調べる。大きさを読めないファイルは0バイトとみなす。</summary>
    public static BackupFolder Weigh(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        long bytes = 0;
        var files = 0;
        if (Directory.Exists(path))
        {
            foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                files++;
                try { bytes += new FileInfo(f).Length; }
                catch (IOException) { }
            }
        }
        return new BackupFolder(path, bytes, files);
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(IOPath.GetFullPath(a).TrimEnd(IOPath.DirectorySeparatorChar),
                      IOPath.GetFullPath(b).TrimEnd(IOPath.DirectorySeparatorChar),
                      StringComparison.OrdinalIgnoreCase);
}
