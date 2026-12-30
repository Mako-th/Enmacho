using System.IO.Compression;
using System.Security.Cryptography;

namespace TH09.Update;

/// <summary>配布版のzipを展開し、入れ替え先のファイルを新しいバージョンに入れ替える。失敗したら元に戻す。</summary>
/// <remarks>
/// 1. <see cref="Extract"/>でzipを一時フォルダへ展開して中身を検証する
/// 2. <see cref="Locked"/>で入れ替えるファイルが全部書き込めるかを見る
/// 3. <see cref="Apply"/>でバックアップを取って入れ替える
/// 途中で強制終了されると入れ替え先に<see cref="PendingFileName"/>が残る。次に本体を起動するとこのexeが<c>--restore</c>で起動され、<see cref="Undo"/>で入れ替え前に戻す。
/// ダイアログの表示と本体の開き直しは<c>Program</c>が行う。
/// </remarks>
internal static class Installer
{
    /// <summary>ダウンロードを許すURLの先頭。このアプリのGitHub Releasesだけを許す。Shellの<c>UpdateNotice.DownloadUrlPrefix</c>とそろえる。</summary>
    public const string DownloadUrlPrefix = "https://github.com/Mako-th/Enmacho/releases/download/";

    /// <summary>配布するzipの最上位のフォルダの名前。<c>csharp/tools/export_dist.py</c>の<c>APP_ZIP_TOP</c>とそろえる。</summary>
    public const string ZipTop = "Enmacho";

    /// <summary>入れ替える前のファイルのバックアップを置くフォルダの名前。入れ替え先の直下に1回分だけ残し、次の更新で作り直す。</summary>
    public const string BackupDirName = "update_backup";

    /// <summary>更新のログの場所（入れ替え先からの相対パス）。フォルダは本体のログ（<c>TH09.Settings/Paths.cs</c>の<c>LogsDirSegments</c>）とそろえる。</summary>
    public static readonly string[] LogSegments = ["data", "logs", "update.log"];

    /// <summary>更新のログに1行足す。書けなくても更新は続ける。</summary>
    public static void AppendLog(string dest, string line)
    {
        try { TH09.Launch.LogText.Append(Path.Combine([dest, .. LogSegments]), line + Environment.NewLine); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>入れ替えの途中であることを示すファイルの名前。入れ替え先の直下に作り、入れ替えが終わったら消す。</summary>
    /// <remarks>
    /// このファイルが残っていると新旧のファイルが混ざっている可能性がある。次に本体を起動したとき<see cref="BackupDirName"/>から元に戻す。
    /// Shellの<c>UpdateRecovery.PendingFileName</c>とそろえる。
    /// 書いたexeと読むexeのバージョンが違うことがあるので、名前も中身の形式も変えない。
    /// 中身はUTF-8・LFで、2行目からは種類とパスをタブで区切る。パスは入れ替え先からの相対で区切りは<c>/</c>。
    /// 1行目: <see cref="PendingHeader"/>
    /// <c>backup</c>: バックアップのフォルダの名前
    /// <c>dir</c>: 入れ替えで新しく作るフォルダ
    /// <c>old</c>: 入れ替え前からあるファイル。戻すときはバックアップから書き戻す
    /// <c>new</c>: 入れ替えで増えるファイル。戻すときは消す
    /// </remarks>
    public const string PendingFileName = "update_pending.txt";

    /// <summary>新しいファイルを入れ替え先へ書くときに名前の後ろに付ける文字。全部書き終えてから本来の名前に変える。</summary>
    public const string StagedSuffix = ".enmacho_new";

    private const string PendingHeader = "EnmaCho update pending 1";

    /// <summary>利用者のデータが入るファイルとフォルダの名前。zipの<c>Enmacho/</c>の直下にこの名前があれば、上書きしないよう何も書かずに更新を中止する。</summary>
    /// <remarks>
    /// 大文字と小文字は区別しない。
    /// <c>data</c>: 本体DB・Layer 0・ログ・バックアップ
    /// <c>replay</c>: ゲームのリプレイ（<c>Paths.GameReplayDirName</c>）
    /// <c>perf</c>: 再生の計測（<c>Paths.PerfDirName</c>）
    /// 残りの2つはこのexeが更新のときに作る。
    /// 利用者のデータの置き場所を<c>TH09.Settings/Paths.cs</c>に増やしたら、ここか<see cref="ProtectedPrefixes"/>にも足す。
    /// </remarks>
    public static readonly string[] ProtectedNames =
    [
        "data",
        "replay",
        "perf",
        BackupDirName,
        PendingFileName,
    ];

    /// <summary><see cref="ProtectedNames"/>と同じ扱いにする名前の先頭。本体DBの<c>-wal</c>と<c>-shm</c>、設定の<c>.lock</c>と<c>.tmp</c>なども含めるため前方一致で比べる。</summary>
    public static readonly string[] ProtectedPrefixes =
    [
        "th09_tracker.sqlite3",
        "EnmaCho.ini",
    ];

    /// <summary>利用者のデータか。パスの最上位の名前だけで判定する。</summary>
    /// <param name="relativePath">入れ替え先からの相対パス。zipの中の名前なら先頭の<c>Enmacho/</c>を除いて渡す。</param>
    public static bool IsProtected(string relativePath)
    {
        string top = relativePath.Replace('\\', '/').TrimStart('/').Split('/')[0];
        foreach (var n in ProtectedNames)
            if (string.Equals(top, n, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var p in ProtectedPrefixes)
            if (top.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>ダウンロードを許すURLか。</summary>
    /// <remarks>
    /// 先頭の文字を比べるだけだと<c>..</c>を含むURLで別の場所を指せる。そのため<see cref="Uri"/>で解釈した後のホストとパスも比べる。
    /// リダイレクト先は制限しない。
    /// </remarks>
    public static bool IsAcceptedUrl(string? url)
    {
        if (string.IsNullOrEmpty(url) || !url.StartsWith(DownloadUrlPrefix, StringComparison.Ordinal)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        return u.Scheme == Uri.UriSchemeHttps
               && string.Equals(u.Host, "github.com", StringComparison.OrdinalIgnoreCase)
               && string.IsNullOrEmpty(u.UserInfo)
               && u.AbsolutePath.StartsWith("/Mako-th/Enmacho/releases/download/", StringComparison.Ordinal);
    }

    /// <summary>入れ替え先にしてはいけない理由を返す。問題がなければ<c>null</c>。</summary>
    /// <remarks>
    /// 開発用のリポジトリの中は、開発者のファイルを上書きしないよう必ず断る。
    /// リポジトリとみなすのは、自分か上のフォルダに<c>csharp/TH09.Shell</c>があるときと、<c>python</c>と<c>project_material_documents</c>が両方あるとき。
    /// </remarks>
    public static string? RefuseDestination(string dest)
    {
        if (!Directory.Exists(dest)) return "入れ替え先のフォルダがありません: " + dest;
        for (var d = new DirectoryInfo(Path.GetFullPath(dest)); d is not null; d = d.Parent)
        {
            if (Directory.Exists(Path.Combine(d.FullName, "csharp", "TH09.Shell"))
                || (Directory.Exists(Path.Combine(d.FullName, "python"))
                    && Directory.Exists(Path.Combine(d.FullName, "project_material_documents"))))
                return "開発用のフォルダの中には入れ替えません: " + d.FullName;
        }
        return null;
    }

    /// <summary>ファイルのSHA-256を小文字の16進で返す。</summary>
    public static string Sha256Of(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    /// <summary>zipを展開した結果。</summary>
    /// <param name="Root">展開先のフォルダ。</param>
    /// <param name="Files">展開したファイル。<paramref name="Root"/>からの相対パスで区切りは<c>/</c>。</param>
    /// <param name="Error">展開できなかった理由。成功なら<c>null</c>。</param>
    public sealed record Staged(string Root, List<string> Files, string? Error);

    /// <summary>zipの中身を検証してから<paramref name="stageDir"/>へ展開する。入れ替え先には触らない。</summary>
    /// <remarks>
    /// 次のどれかに当たるzipは展開せずに断る。
    /// ・<see cref="ZipTop"/>の外にファイルがある
    /// ・名前に<c>..</c>や<c>:</c>などがあり、展開先の外を指せる
    /// ・利用者のデータと同じ名前がある（<see cref="IsProtected"/>）
    /// ・名前が<see cref="StagedSuffix"/>で終わる
    /// ・本体のexe（<paramref name="shellExe"/>）がない
    /// </remarks>
    public static Staged Extract(string zipPath, string stageDir, string shellExe)
    {
        var files = new List<string>();
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var names = new List<(ZipArchiveEntry E, string Rel)>();
            foreach (var e in zip.Entries)
            {
                string full = e.FullName.Replace('\\', '/');
                if (!full.StartsWith(ZipTop + "/", StringComparison.Ordinal))
                    return Bad(stageDir, "zipの中身が想定の形式ではありません（" + ZipTop + "/ 以外の名前: " + full + "）");
                string rel = full[(ZipTop.Length + 1)..];
                if (rel.Length == 0) continue;
                var segs = rel.TrimEnd('/').Split('/');
                if (segs.Any(s => s is "" or "." or ".." || s.Contains(':')))
                    return Bad(stageDir, "zipの名前が安全ではありません: " + full);
                if (IsProtected(rel))
                    return Bad(stageDir, "zipに記録・設定と同じ名前のファイルが含まれているため、更新を中止しました: " + full);
                if (rel.TrimEnd('/').EndsWith(StagedSuffix, StringComparison.OrdinalIgnoreCase))
                    return Bad(stageDir, "zipに入れ替えの作業用の名前が含まれているため、更新を中止しました: " + full);
                if (!full.EndsWith('/')) names.Add((e, rel));
            }

            if (!names.Any(n => string.Equals(n.Rel, shellExe, StringComparison.OrdinalIgnoreCase)))
                return Bad(stageDir, "zipに本体（" + shellExe + "）が見つかりません");

            Directory.CreateDirectory(stageDir);
            foreach (var (e, rel) in names)
            {
                string to = Path.Combine(stageDir, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                e.ExtractToFile(to, overwrite: true);
                files.Add(rel);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return Bad(stageDir, "zipを展開できません: " + ex.Message);
        }

        files.Sort(StringComparer.Ordinal);
        return new Staged(stageDir, files, null);

        static Staged Bad(string root, string why) => new(root, [], why);
    }

    /// <summary>書き込めないファイル。</summary>
    /// <param name="Rel">入れ替え先からの相対パス。</param>
    /// <param name="Denied"><c>true</c> = 書き込む権限がないか読み取り専用。<c>false</c> = ほかのプロセスが使用中。</param>
    public sealed record LockedFile(string Rel, bool Denied);

    /// <summary><paramref name="relFiles"/>のうち今は書き込めないファイルを返す。実行中の本体のexeやゲームに注入されたDLLなど。</summary>
    public static List<LockedFile> Locked(string dest, IEnumerable<string> relFiles)
    {
        var locked = new List<LockedFile>();
        foreach (var rel in relFiles)
        {
            string p = At(dest, rel);
            if (!File.Exists(p)) continue;
            try
            {
                // ほかのプロセスが読み取りで開いているだけでも上書きできないので、共有なしで開けるかを見る
                using var fs = new FileStream(p, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) { locked.Add(new LockedFile(rel, false)); }
            catch (UnauthorizedAccessException) { locked.Add(new LockedFile(rel, true)); }
        }
        return locked;
    }

    private static string At(string root, string rel) => Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>ファイル操作をやり直す回数と間隔。</summary>
    /// <remarks>終了直後のプロセスやウイルス対策ソフトがファイルを一瞬だけ開いていることがあるため、入れ替えと戻しの両方でやり直す。</remarks>
    internal static int RetryCount = 20;
    internal static TimeSpan RetryDelay = TimeSpan.FromMilliseconds(250);

    /// <summary>失敗したら間を置いてやり直す。最後の1回の例外はそのまま投げる。</summary>
    private static void Retry(Action act)
    {
        for (int i = 1; ; i++)
        {
            try { act(); return; }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && i < RetryCount)
            {
                Thread.Sleep(RetryDelay);
            }
        }
    }

    /// <summary>入れ替えるファイルと作るフォルダ。パスは入れ替え先からの相対で区切りは<c>/</c>。</summary>
    /// <param name="Files">入れ替える順に並べたファイル。本体のexeが最後。<c>Existed</c>は入れ替え前からあったか。</param>
    /// <param name="NewDirs">新しく作るフォルダ。親が先。</param>
    public sealed record Plan(List<(string Rel, bool Existed)> Files, List<string> NewDirs);

    /// <summary>入れ替えの結果。</summary>
    /// <param name="Ok">入れ替えたか。</param>
    /// <param name="Error">失敗した理由。成功なら<c>null</c>。</param>
    /// <param name="RollbackFailed">失敗した後、元に戻せないファイルが残ったか。</param>
    /// <param name="Plan">入れ替えた内容。ファイルを変更する前に失敗したら<c>null</c>。</param>
    public sealed record ApplyResult(bool Ok, string? Error, bool RollbackFailed, Plan? Plan);

    /// <summary>バックアップを取ってから、展開したファイルに入れ替える。失敗したらその場で元に戻す。</summary>
    /// <remarks>
    /// 1. 上書きするファイルを<see cref="BackupDirName"/>へコピーする
    /// 2. 途中であることを示す<see cref="PendingFileName"/>を書く
    /// 3. 新しいファイルを全部、<see cref="StagedSuffix"/>を付けた名前で書く
    /// 4. 本来の名前に変えて入れ替える。本体のexeが最後
    /// 5. <see cref="PendingFileName"/>を消す
    /// 直接上書きすると、途中で止まったときに書きかけのファイルが残る。それを避けるため3と4に分ける。
    /// 元に戻せないファイルがあれば<see cref="PendingFileName"/>を残し、次の起動でもう一度戻す。
    /// zipにないファイルには触らない。
    /// </remarks>
    public static ApplyResult Apply(string dest, Staged staged, string shellExe, Action<string> log)
    {
        string backup = Path.Combine(dest, BackupDirName);
        string pending = Path.Combine(dest, PendingFileName);
        // 前の更新が途中のまま進むと、元に戻すのに要るバックアップを次の処理で消してしまう
        if (File.Exists(pending))
            return new ApplyResult(false, "前回の更新が完了していません。幻想閻魔帳を起動して元に戻してから、再度更新してください。（ファイルは変更していません）", false, null);

        var plan = MakePlan(dest, staged.Files, shellExe);
        try
        {
            if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true);
            Directory.CreateDirectory(backup);
            foreach (var (rel, existed) in plan.Files)
            {
                if (!existed) continue;
                string to = At(backup, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                Retry(() => CopyDurable(At(dest, rel), to));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // バックアップが取れなければ入れ替えを始めない
            return new ApplyResult(false, "バックアップを作成できませんでした（ファイルは変更していません）: " + ex.Message, false, null);
        }
        log("バックアップを取りました: " + backup);

        FileStream mark;
        try { mark = WritePending(dest, plan); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ApplyResult(false, "更新の作業ファイルを作成できませんでした（ファイルは変更していません）: " + ex.Message, false, null);
        }

        using (mark)
        {
            try
            {
                foreach (var dir in plan.NewDirs) Directory.CreateDirectory(At(dest, dir));
                foreach (var (rel, _) in plan.Files)
                    Retry(() => CopyDurable(At(staged.Root, rel), At(dest, rel) + StagedSuffix));
                foreach (var (rel, _) in plan.Files)
                    Retry(() => File.Move(At(dest, rel) + StagedSuffix, At(dest, rel), overwrite: true));
                mark.Dispose();
                Retry(() => File.Delete(pending));
                return new ApplyResult(true, null, false, plan);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log("入れ替えに失敗しました: " + ex.Message + " ——バックアップから戻します");
                bool restored = Undo(dest, plan, log);
                mark.Dispose();
                if (restored) RemovePending(dest, log);
                return new ApplyResult(false, ex.Message, !restored, plan);
            }
        }
    }

    /// <summary>入れ替えが終わった後で入れ替え前に戻す。新しい本体を起動できないときに使う。</summary>
    /// <returns>全部戻せたかどうか。</returns>
    public static bool Rollback(string dest, Plan plan, Action<string> log)
    {
        try
        {
            // 戻す途中で止まっても次の起動で続きを戻せるよう、途中であることを示すファイルをもう一度書く
            using var mark = WritePending(dest, plan);
            if (!Undo(dest, plan, log)) return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log("戻せませんでした: " + ex.Message);
            return false;
        }
        RemovePending(dest, log);
        return true;
    }

    /// <summary>バックアップから入れ替え前に戻す。<see cref="StagedSuffix"/>の付いたファイルと、新しく作って空になったフォルダも消す。</summary>
    /// <remarks><see cref="PendingFileName"/>は消さない。全部戻せたら呼び出し元が消す。</remarks>
    /// <returns>全部戻せたかどうか。</returns>
    public static bool Undo(string dest, Plan plan, Action<string> log)
    {
        string backup = Path.Combine(dest, BackupDirName);
        bool ok = true;
        // 入れ替えとは逆に本体のexeから戻す。途中で止まっても、次に起動するのが古い本体になる
        for (int i = plan.Files.Count - 1; i >= 0; i--)
        {
            var (rel, existed) = plan.Files[i];
            string to = At(dest, rel);
            string side = to + StagedSuffix;
            try
            {
                if (NeedsRestore(dest, rel, existed))
                {
                    if (existed)
                    {
                        Retry(() => CopyDurable(At(backup, rel), side));
                        Retry(() => File.Move(side, to, overwrite: true));
                    }
                    else
                    {
                        Retry(() => File.Delete(to));
                    }
                }
                if (File.Exists(side)) Retry(() => File.Delete(side));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ok = false;
                log("戻せませんでした: " + rel + "（" + ex.Message + "）");
            }
        }
        for (int i = plan.NewDirs.Count - 1; i >= 0; i--)
        {
            try
            {
                string dir = At(dest, plan.NewDirs[i]);
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                    Directory.Delete(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return ok;
    }

    /// <summary>戻すために書き換えが要るファイルか。</summary>
    /// <remarks>バックアップと中身が同じなら書き換えない。そのファイルが使用中でも戻す処理を続けられる。</remarks>
    public static bool NeedsRestore(string dest, string rel, bool existed)
    {
        string to = At(dest, rel);
        return existed ? !SameContent(to, At(Path.Combine(dest, BackupDirName), rel)) : File.Exists(to);
    }

    /// <summary>バックアップがないため戻せないファイルを返す。</summary>
    public static List<string> MissingBackups(string dest, Plan plan)
        => plan.Files.Where(f => f.Existed && !File.Exists(At(Path.Combine(dest, BackupDirName), f.Rel)))
                     .Select(f => f.Rel).ToList();

    /// <summary><see cref="PendingFileName"/>を消す。消せなければログに書く。残っていると次の起動でもう一度戻す処理が動く。</summary>
    public static void RemovePending(string dest, Action<string> log)
    {
        try { Retry(() => File.Delete(Path.Combine(dest, PendingFileName))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log(PendingFileName + "を消せませんでした: " + ex.Message);
        }
    }

    /// <summary><see cref="PendingFileName"/>の中身を読む。</summary>
    /// <returns>形式が違うときと、入れ替え先の外か利用者のデータを指す行があるときは<c>null</c>。1つも戻してはいけない。</returns>
    public static Plan? ReadPending(Stream mark)
    {
        using var reader = new StreamReader(mark, leaveOpen: true);
        if (reader.ReadLine() != PendingHeader) return null;
        var plan = new Plan([], []);
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split('\t');
            if (parts.Length != 2) return null;
            string rel = parts[1];
            if (parts[0] == "backup")
            {
                if (rel != BackupDirName) return null;
                continue;
            }
            if (IsProtected(rel) || rel.Split('/').Any(s => s is "" or "." or ".." || s.Contains(':') || s.Contains('\\')))
                return null;
            switch (parts[0])
            {
                case "dir": plan.NewDirs.Add(rel); break;
                case "old": plan.Files.Add((rel, true)); break;
                case "new": plan.Files.Add((rel, false)); break;
                default: return null;
            }
        }
        return plan;
    }

    /// <summary><see cref="PendingFileName"/>を書き、開いたまま返す。</summary>
    /// <remarks>
    /// 本体は起動したときにこのファイルを共有なしで開いてみて状態を見分ける。開けない = 更新の途中、開ける = 途中で止まった。
    /// そのため入れ替えか戻す処理が終わるまで閉じない。
    /// </remarks>
    private static FileStream WritePending(string dest, Plan plan)
    {
        var text = new System.Text.StringBuilder().Append(PendingHeader).Append('\n')
            .Append("backup\t").Append(BackupDirName).Append('\n');
        foreach (var dir in plan.NewDirs) text.Append("dir\t").Append(dir).Append('\n');
        foreach (var (rel, existed) in plan.Files) text.Append(existed ? "old\t" : "new\t").Append(rel).Append('\n');

        string path = Path.Combine(dest, PendingFileName);
        string side = path + StagedSuffix;
        // 開いたまま名前を変えるのでFileShare.Deleteが要る
        var mark = new FileStream(side, FileMode.Create, FileAccess.Write, FileShare.Read | FileShare.Delete);
        try
        {
            mark.Write(System.Text.Encoding.UTF8.GetBytes(text.ToString()));
            mark.Flush(flushToDisk: true);
            // 書きかけの内容を次の起動で読まないよう、書き終えてから本来の名前にする
            Retry(() => File.Move(side, path, overwrite: true));
            return mark;
        }
        catch
        {
            mark.Dispose();
            throw;
        }
    }

    private static Plan MakePlan(string dest, IEnumerable<string> relFiles, string shellExe)
    {
        var plan = new Plan([], []);
        // 本体のexeを最後にする。途中で止まっても次に起動するのは古い本体なので元に戻す処理を始められる
        foreach (var rel in relFiles.OrderBy(r => string.Equals(r, shellExe, StringComparison.OrdinalIgnoreCase)))
        {
            plan.Files.Add((rel, File.Exists(At(dest, rel))));
            var segs = rel.Split('/');
            for (int i = 1; i < segs.Length; i++)
            {
                string dir = string.Join('/', segs[..i]);
                if (!plan.NewDirs.Contains(dir) && !Directory.Exists(At(dest, dir))) plan.NewDirs.Add(dir);
            }
        }
        return plan;
    }

    /// <summary>コピーしてディスクに書き込まれるまで待つ。名前を変えた後に停電しても中身が欠けないようにするため。</summary>
    private static void CopyDurable(string from, string to)
    {
        File.Copy(from, to, overwrite: true);
        using var s = new FileStream(to, FileMode.Open, FileAccess.Write, FileShare.Read);
        s.Flush(flushToDisk: true);
    }

    private static bool SameContent(string a, string b)
    {
        var x = new FileInfo(a);
        var y = new FileInfo(b);
        return x.Exists && y.Exists && x.Length == y.Length && Sha256Of(a) == Sha256Of(b);
    }
}
