using System.Runtime.Versioning;
using TH09.Record;

using Cols = TH09.Generated.DbColumns;

namespace TH09.Drive;

/// <summary>走査の対象フォルダからまだ登録していないリプレイを探す。登録はしない。</summary>
/// <remarks>
/// 走査は未登録のリプレイがあると始めない。登録はアプリ本体が走査の前に一括登録で済ませる。走査の中で登録するとバックアップを取る前に本体DBの行が増えるため。
/// 探し方は一括登録とそろえる（<see cref="ReplayWatchLoop.FindUnregistered"/>）。違うと一括登録しても未登録が残って走査を始められなくなる。
/// 本体DBがなければすべて未登録として数える。DBは作らない。
/// </remarks>
[SupportedOSPlatform("windows")]
internal static class UnregisteredReplays
{
    /// <summary>未登録のリプレイのパスを返す。</summary>
    /// <param name="dbPath">本体DB。DBがない・開けない・<c>replay_paths</c>の表がないときは登録済みのリプレイはないものとして扱う。</param>
    /// <param name="paths">監視先、アプリ自身のデータのフォルダ、登録しないリプレイの設定を読む。</param>
    /// <param name="dirs">探すフォルダ（--dir）。nullか空なら監視先すべて。</param>
    /// <param name="noRecurse"><paramref name="dirs"/>のサブフォルダを探さない（--no-recurse）。監視先すべてを探すときは無視する。</param>
    public static IReadOnlyList<string> Find(string dbPath, Paths paths, IReadOnlyList<string>? dirs,
                                             bool noRecurse)
    {
        ArgumentException.ThrowIfNullOrEmpty(dbPath);
        ArgumentNullException.ThrowIfNull(paths);
        return ReplayWatchLoop.FindUnregistered(
            roots: paths.ReplayWatchDirs(), scopedDirs: dirs, recurse: !noRecurse,
            excludedDir: paths.AppDataRoot, registered: RegisteredPaths(dbPath),
            scanning: ScanOne.ScanIsActive(), readiness: ReplayReadiness.Default,
            excludedShas: ExcludedReplays.Watcher(paths.ConfigPath));
    }

    /// <summary>現在の置き場所（<c>is_current=1</c>）として登録済みの絶対パス。大文字と小文字は区別しない。</summary>
    private static HashSet<string> RegisteredPaths(string dbPath)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(dbPath)) return set;
        using var ro = RecordDb.OpenReadOnly(dbPath);
        if (ro is null) return set;
        if (!ro.TableNames().Contains(Cols.ReplayPaths.Table, StringComparer.Ordinal)) return set;
        using var cmd = ro.Connection.CreateCommand();
        cmd.CommandText = $"SELECT {Cols.ReplayPaths.FullPath} FROM {Cols.ReplayPaths.Table}"
                        + $" WHERE {Cols.ReplayPaths.IsCurrent}=1";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r.IsDBNull(0)) continue;
            try { set.Add(Path.GetFullPath(r.GetString(0))); }
            catch (Exception) { /* 絶対パスに直せない文字列は登録済みに数えない（ReplayWatchLoop.ImportExistingと同じ） */ }
        }
        return set;
    }
}
