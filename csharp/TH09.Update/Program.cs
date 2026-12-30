using System.Runtime.InteropServices;
using System.Text;

namespace TH09.Update;

/// <summary>自動更新の入れ替え用のexe。本体（Shell）の終了を待って新しいバージョンに入れ替え、本体を開き直す。</summary>
/// <remarks>
/// 実行中のexeは上書きできないので本体が自分のフォルダからこのexeを<c>%TEMP%</c>へコピーして起動する。<c>--restore</c>では途中で止まった入れ替えを元に戻す。
/// 終了コード:
/// 0 = 入れ替えた。<c>--restore</c>では戻した
/// 1 = 入れ替えなかった。何も変更していないか、バックアップから元に戻した
/// 2 = 引数が読めない
/// 3 = 拒否した。入れ替え先・URL・目録・zipのどれかが条件に合わない
/// 4 = 元に戻せなかった。バックアップは残る
/// 1と3で終わるときも元の本体を開き直す。ただし入れ替え先が条件に合わないとき、本体がまだ動いているとき、<c>--restore</c>が失敗したときは開き直さない。
/// </remarks>
internal static class Program
{
    private const string Title = "幻想閻魔帳の更新";

    /// <summary>zipの中でゲームへの注入に使うファイルが入るフォルダ。書き込めないのがここのファイルだけなら花映塚が使用中とみなす。</summary>
    /// <remarks><c>csharp/tools/export_dist.py</c>の<c>NATIVE_FILES</c>の置き場所とそろえる。</remarks>
    private const string GameSideDir = "native/";

    private const string ReleasesPage = "https://github.com/Mako-th/Enmacho/releases";

    public static int Main(string[] args)
    {
        try { Console.OutputEncoding = Encoding.UTF8; }
        catch (IOException) { }


        var err = Options.TryParse(args, out var o);
        if (err is not null)
        {
            Console.Error.WriteLine(err);
            Console.Error.WriteLine("使い方: --dest <フォルダ> (--url <httpsのURL> | --zip-file <zip>) "
                                    + "(--manifest-url <httpsのURL> | --manifest-file <目録>) "
                                    + "(--relaunch <exe> | --shell-exe <ファイル名>)");
            Console.Error.WriteLine("戻すとき: --restore --dest <フォルダ> (--relaunch <exe> | --shell-exe <ファイル名>)");
            return 2;
        }
        if (o.Help)
        {
            // 配布物を書き出すときに--helpで起動してフォルダの中身が変わらないかを見るのでファイルを作らない
            Console.WriteLine("幻想閻魔帳の更新（本体が自分を閉じたあと、新しいバージョンへ入れ替えて開き直す）");
            Console.WriteLine("引数: --dest <フォルダ> (--url <httpsのURL> | --zip-file <zip>) "
                              + "(--manifest-url <httpsのURL> | --manifest-file <目録>) "
                              + "(--relaunch <exe> | --shell-exe <ファイル名>) "
                              + "[--lock-wait-sec <秒>] [--no-dialog]");
            Console.WriteLine("戻すとき: --restore --dest <フォルダ> (--relaunch <exe> | --shell-exe <ファイル名>)");
            return 0;
        }

        string dest = Path.GetFullPath(o.Dest).TrimEnd(Path.DirectorySeparatorChar);
        var ui = new Ui(o.NoDialog);

        // 入れ替え先が条件に合わなければログファイルも作らない
        var refuse = Installer.RefuseDestination(dest);
        if (refuse is not null) return Fail(o, ui, null, 3, refuse, relaunch: false, Console.WriteLine);
        // 途中で止まった後は本体のexeがないこともあるので本体があるかを見る前に戻す
        if (o.Restore) return Restore(o, ui, dest);
        if (!File.Exists(Path.Combine(dest, o.ShellExe)))
            return Fail(o, ui, null, 3, "入れ替え先に本体（" + o.ShellExe + "）がありません: " + dest, relaunch: false, Console.WriteLine);
        if (o.Url is not null && !Installer.IsAcceptedUrl(o.Url))
            return Fail(o, ui, dest, 3, "この場所からはダウンロードしません: " + o.Url, relaunch: true, Console.WriteLine);
        if (o.ManifestUrl is not null && !Installer.IsAcceptedUrl(o.ManifestUrl))
            return Fail(o, ui, dest, 3, "この場所からはダウンロードしません: " + o.ManifestUrl, relaunch: true, Console.WriteLine);

        // 目録の署名・バージョンとzipの大きさ・SHA-256を全部検証するまで入れ替え先には何も書かない。
        // 検証が終わるまでのログはコンソールだけに出す
        bool verified = false;
        void Log(string m)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + m;
            Console.WriteLine(line);
            if (!verified) return;
            Installer.AppendLog(dest, line);
        }

        // 強制終了されるとこのフォルダが残る。次に起動した本体が消せるように名前の先頭を本体が片付けるフォルダと同じにする
        string tmp = Path.Combine(Path.GetTempPath(), TH09.Launch.UpdaterRuns.RunDirPrefix + "work_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmp);
            Log("更新の目録と配布物を確認します: " + dest);

            // このexeは入れ替え先からコピーしたものなので自分のバージョンを現在のバージョンとして使う。
            // 読めないときに0.0.0などとみなすと署名のある古いバージョンに戻せてしまう。そのため中止する
            if (!UpdateManifest.TryParseVersion(typeof(Program).Assembly.GetName().Version?.ToString(3), out var current))
                return Fail(o, ui, dest, 3, "現在のバージョンを取得できないため、更新を中止しました", relaunch: true, Log);

            byte[] manifestBytes;
            if (o.ManifestFile is not null)
            {
                Log("ローカルの目録を使います: " + o.ManifestFile);
                try
                {
                    using var fs = File.OpenRead(o.ManifestFile);
                    if (fs.Length > UpdateManifest.MaxBytes)
                        return Fail(o, ui, dest, 3, "目録が大きすぎます（" + UpdateManifest.MaxBytes + "バイトまで）", relaunch: true, Log);
                    manifestBytes = new byte[fs.Length];
                    fs.ReadExactly(manifestBytes);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return Fail(o, ui, dest, 1, "目録を読み込めませんでした: " + ex.Message, relaunch: true, Log);
                }
            }
            else
            {
                string mpath = Path.Combine(tmp, UpdateManifest.AssetName);
                Log("目録をダウンロードしています: " + o.ManifestUrl);
                var mdl = Downloader.Get(o.ManifestUrl!, mpath, Log, UpdateManifest.MaxBytes);
                if (mdl is not null) return Fail(o, ui, dest, 1, "目録をダウンロードできませんでした: " + mdl, relaunch: true, Log);
                manifestBytes = File.ReadAllBytes(mpath);
            }

            var vr = UpdateManifest.Verify(manifestBytes, UpdateKey.PublicKeyHex);
            if (vr.Value is not { } m)
                return Fail(o, ui, dest, 3, "更新の目録を検証できないため、更新を中止しました: " + vr.Error, relaunch: true, Log);
            Log("目録の署名を確認しました（バージョン " + m.Version.ToString(3) + "）");

            if (m.Version <= current)
                return Fail(o, ui, dest, 3, "目録のバージョン（" + m.Version.ToString(3) + "）が現在のバージョン（"
                                            + current!.ToString(3) + "）より新しくないため、更新を中止しました", relaunch: true, Log);

            string zip;
            if (o.ZipFile is not null)
            {
                zip = o.ZipFile;
                // 署名で保証されるのは目録に書かれた名前のzipだけなので名前が違うzipは使わない
                if (Path.GetFileName(zip) != m.ZipName)
                    return Fail(o, ui, dest, 3, "zipの名前が目録と一致しません（目録 " + m.ZipName + " ／ 実際 " + Path.GetFileName(zip) + "）", relaunch: true, Log);
                Log("ローカルのzipを使います: " + zip);
            }
            else
            {
                string urlName = Uri.UnescapeDataString(new Uri(o.Url!).Segments[^1]);
                if (urlName != m.ZipName)
                    return Fail(o, ui, dest, 3, "zipの名前が目録と一致しません（目録 " + m.ZipName + " ／ URL " + urlName + "）", relaunch: true, Log);
                zip = Path.Combine(tmp, "download.zip");
                Log("ダウンロードしています: " + o.Url);
                var dl = Downloader.Get(o.Url!, zip, Log, m.ZipSize);
                if (dl is not null) return Fail(o, ui, dest, 1, "ダウンロードできませんでした: " + dl, relaunch: true, Log);
            }

            long gotSize = new FileInfo(zip).Length;
            if (gotSize != m.ZipSize)
                return Fail(o, ui, dest, 3, "zipのサイズが目録と一致しません（目録 " + m.ZipSize + " ／ 実際 " + gotSize + "）", relaunch: true, Log);
            string got = Installer.Sha256Of(zip);
            if (got != m.ZipSha256)
                return Fail(o, ui, dest, 3, "zipのSHA-256が目録と一致しません（目録 " + m.ZipSha256 + " ／ 実際" + got + "）", relaunch: true, Log);
            Log("大きさとsha256が目録と合いました");

            // 検証が全部通ったので以降は入れ替え先のログファイルにも書く
            verified = true;
            Log("更新を始めます: " + dest);
            Log("目録の署名・バージョン・zipの大きさとsha256を確認しました（バージョン " + m.Version.ToString(3) + "）");

            var staged = Installer.Extract(zip, Path.Combine(tmp, "stage"), o.ShellExe);
            if (staged.Error is not null) return Fail(o, ui, dest, 3, staged.Error, relaunch: true, Log);
            Log("展開して検証しました（" + staged.Files.Count + "ファイル）");

            // 書き込めないファイルが1つでもあれば入れ替えを始めない
            if (WaitWritable(o, ui, dest, staged.Files, Log) is { } locked)
            {
                // 本体のexeが使用中なら本体がまだ動いている。開き直すと二重に起動するので開き直さない
                bool shellRunning = locked.Any(f => !f.Denied && string.Equals(f.Rel, o.ShellExe, StringComparison.OrdinalIgnoreCase));
                var b = BlockerOf(locked);
                return Fail(o, ui, dest, 1, CauseText(b) + "、更新を中止しました（ファイルは変更していません）。" + FixText(b) + "から、再度更新してください。",
                            relaunch: !shellRunning, Log);
            }

            var r = Installer.Apply(dest, staged, o.ShellExe, Log);
            if (!r.Ok)
            {
                string msg = r.RollbackFailed
                    ? "入れ替えに失敗し、元に戻せないファイルがありました。（" + r.Error + "）\n" + ManualRestore(dest, o.ShellExe)
                    : "入れ替えに失敗したため、元に戻しました。（" + r.Error + "）";
                return Fail(o, ui, dest, r.RollbackFailed ? 4 : 1, msg, relaunch: !r.RollbackFailed, Log);
            }

            Log("入れ替えました（" + r.Plan!.Files.Count + "ファイル）");
            return RelaunchNew(o, ui, dest, r.Plan, Log);
        }
        catch (Exception ex)
        {
            // zipが消えたときなど想定していない例外でも、理由を出して本体を開き直す。
            // 入れ替えの途中だったときは、開き直した本体が元に戻す処理を始める
            Log("予期しない失敗: " + ex);
            return Fail(o, ui, dest, 1, "更新できませんでした。（" + ex.Message + "）", relaunch: true, Log);
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>途中で止まった入れ替えを元に戻して本体を開き直す。本体が起動したときに<see cref="Installer.PendingFileName"/>を見つけると<c>--restore</c>で呼ぶ。</summary>
    /// <remarks>戻せずに<see cref="Installer.PendingFileName"/>が残ったときは本体を開き直さない。開き直した本体がまたこの処理を呼び、繰り返しになるため。</remarks>
    private static int Restore(Options o, Ui ui, string dest)
    {
        string pending = Path.Combine(dest, Installer.PendingFileName);
        void Log(string m)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + m;
            Console.WriteLine(line);
            Installer.AppendLog(dest, line);
        }

        // 別の入れ替え用のexeが先に戻し終えていると、このファイルはもうない
        if (!File.Exists(pending))
        {
            Relaunch(o, ui, dest, Log);
            return 0;
        }

        try
        {
            FileStream mark;
            try { mark = new FileStream(pending, FileMode.Open, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete); }
            catch (IOException) { return Fail(o, ui, dest, 1, "更新中です。完了するまでお待ちください。", relaunch: false, Log); }

            using (mark)
            {
                var plan = Installer.ReadPending(mark);
                if (plan is null)
                    return Fail(o, ui, dest, 4, Installer.PendingFileName + "を読み込めないため、元に戻せませんでした。\n" + Reinstall(dest, o.ShellExe), relaunch: false, Log);
                if (Installer.MissingBackups(dest, plan) is { Count: > 0 } missing)
                    return Fail(o, ui, dest, 4, "バックアップが不足しているため、元に戻せませんでした（" + Names(missing) + "）。\n" + Reinstall(dest, o.ShellExe), relaunch: false, Log);

                Log("前の更新が途中で止まっているので、入れ替え前に戻します: " + dest);
                var changed = plan.Files.Where(f => Installer.NeedsRestore(dest, f.Rel, f.Existed)).Select(f => f.Rel).ToList();
                if (WaitWritable(o, ui, dest, changed, Log) is { } locked)
                {
                    var b = BlockerOf(locked);
                    return Fail(o, ui, dest, 1, CauseText(b) + "、元に戻せませんでした。" + FixText(b) + "から" + o.ShellExe + "を再度起動してください。",
                                relaunch: false, Log);
                }
                if (!Installer.Undo(dest, plan, Log))
                    return Fail(o, ui, dest, 4, "元に戻せないファイルがありました。\n" + ManualRestore(dest, o.ShellExe), relaunch: false, Log);
            }

            Installer.RemovePending(dest, Log);
            if (File.Exists(pending))
                return Fail(o, ui, dest, 4, Installer.PendingFileName + "を削除できませんでした。このファイルを手動で削除してから、再度起動してください。\n" + pending, relaunch: false, Log);
            Log("入れ替え前のバージョンに戻しました");
            Relaunch(o, ui, dest, Log);
            return 0;
        }
        catch (Exception ex)
        {
            Log("予期しない失敗: " + ex);
            return Fail(o, ui, dest, 4, "元に戻せませんでした。（" + ex.Message + "）\n" + ManualRestore(dest, o.ShellExe), relaunch: false, Log);
        }
    }

    /// <summary>入れ替えた新しい本体を開く。開けなければバックアップから戻して元の本体を開き直す。</summary>
    private static int RelaunchNew(Options o, Ui ui, string dest, Installer.Plan plan, Action<string> log)
    {
        var failure = TryRelaunch(o, log);
        if (failure is null) return 0;
        // --relaunchが本体のexeを指していないだけなら入れ替えは成功しているので戻さない
        if (failure is ArgumentException)
        {
            ui.Error(Title, "再起動できませんでした。手動で起動してください。\n" + o.Relaunch);
            return 0;
        }
        // 入れ替えた直後に新しいexeが消されたか、起動を止められた
        log("新しい本体を開けないので、バックアップから戻します");
        if (!Installer.Rollback(dest, plan, log))
            return Fail(o, ui, dest, 4, "新しいバージョンを起動できず、元に戻せないファイルもありました。\n" + ManualRestore(dest, o.ShellExe), relaunch: false, log);
        return Fail(o, ui, dest, 1, "新しいバージョンを起動できなかったため、元のバージョンに戻しました。ウイルス対策ソフトが新しい"
                                    + o.ShellExe + "を隔離していないか確認してください。（" + failure.Message + "）", relaunch: true, log);
    }

    private static int Fail(Options o, Ui ui, string? dest, int code, string why, bool relaunch, Action<string> log)
    {
        log("失敗: " + why);
        ui.Error(Title, why);
        if (relaunch && dest is not null) Relaunch(o, ui, dest, log);
        return code;
    }

    private static void Relaunch(Options o, Ui ui, string dest, Action<string> log)
    {
        if (TryRelaunch(o, log) is null) return;
        string text = "再起動できませんでした。手動で起動してください。\n" + o.Relaunch;
        if (!File.Exists(o.Relaunch) && File.Exists(Path.Combine(dest, Installer.BackupDirName, o.ShellExe)))
            text += "\n\n" + ManualRestore(dest, o.ShellExe);
        log(text);
        ui.Error(Title, text);
    }

    /// <summary>本体を開き直す。</summary>
    /// <returns>開き直せなかった理由。開き直せたときと<c>--relaunch</c>の指定がないときは<c>null</c>。</returns>
    private static Exception? TryRelaunch(Options o, Action<string> log)
    {
        if (o.Relaunch is null) return null;
        try
        {
            TH09.Launch.DriveLauncher.Relaunch(o.Relaunch);
            log("開き直しました: " + o.Relaunch);
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException
                                       or ArgumentException or IOException or UnauthorizedAccessException)
        {
            log("開き直せませんでした: " + ex.Message);
            return ex;
        }
    }

    private static string ManualRestore(string dest, string shellExe)
        => "手動で戻すには、「" + Path.Combine(dest, Installer.BackupDirName) + "」の中身をすべて「" + dest + "」へ上書きコピーし、"
           + Installer.PendingFileName + "があれば削除してから" + shellExe + "を起動してください。";

    private static string Reinstall(string dest, string shellExe)
        => ReleasesPage + " からEnmacho-v〇.〇.〇.zip（〇はバージョンの数字）をダウンロードして展開し、中身を「" + dest + "」へ上書きコピーしてから、"
           + Installer.PendingFileName + "を削除して" + shellExe + "を起動してください。";

    /// <summary>ファイルが全部書き込めるようになるまで待つ。<see cref="Options.LockWaitSeconds"/>を過ぎるたびに再試行するかを利用者に聞く。</summary>
    /// <returns>全部書き込めるようになったら<c>null</c>。利用者がやめたら書き込めないファイル。</returns>
    private static List<Installer.LockedFile>? WaitWritable(Options o, Ui ui, string dest, List<string> files, Action<string> log)
    {
        while (true)
        {
            var locked = WaitUnlocked(dest, files, o.LockWaitSeconds);
            if (locked.Count == 0) return null;
            string names = Names(locked.Select(f => f.Rel).ToList());
            string ask = AskText(BlockerOf(locked));
            log("書き込めないファイルがあります: " + names + "（" + ask + "）");
            if (!ui.RetryCancel(Title, ask + "\n\n書き込めないファイル: " + names)) return locked;
        }
    }

    private static string Names(List<string> files)
        => string.Join("、", files.Take(5)) + (files.Count > 5 ? " ほか" : "");

    /// <summary>書き込めない原因。利用者に出す文を選ぶのに使う。</summary>
    /// <remarks>
    /// Denied = 権限がないか読み取り専用のファイルがある
    /// Tool = <see cref="GameSideDir"/>の外に使用中のファイルがある。本体が動いているとみなす
    /// Game = 使用中なのは<see cref="GameSideDir"/>の中だけ。花映塚が動いているとみなす
    /// </remarks>
    private enum Blocker { Denied, Tool, Game }

    private static Blocker BlockerOf(List<Installer.LockedFile> locked)
        => locked.Any(f => f.Denied) ? Blocker.Denied
           : locked.Any(f => !f.Rel.StartsWith(GameSideDir, StringComparison.OrdinalIgnoreCase)) ? Blocker.Tool
           : Blocker.Game;

    private static string AskText(Blocker b) => b switch
    {
        Blocker.Denied => "ファイルに書き込めません。ファイルが読み取り専用でないか、フォルダが書き込み可能な場所（Program Files以外）にあるかを確認してから［再試行］を押してください。",
        Blocker.Tool => "幻想閻魔帳が起動中です。すべて終了してから［再試行］を押してください。",
        _ => "花映塚を終了してから［再試行］を押してください。",
    };

    private static string CauseText(Blocker b) => b switch
    {
        Blocker.Denied => "ファイルに書き込む権限がないため",
        Blocker.Tool => "幻想閻魔帳が起動中のため",
        _ => "花映塚がファイルを使用中のため",
    };

    private static string FixText(Blocker b) => b switch
    {
        Blocker.Denied => "フォルダの場所と読み取り専用の設定を確認して",
        Blocker.Tool => "幻想閻魔帳を終了して",
        _ => "花映塚を終了して",
    };

    private static List<Installer.LockedFile> WaitUnlocked(string dest, List<string> files, int seconds)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            var locked = Installer.Locked(dest, files);
            if (locked.Count == 0 || DateTime.UtcNow >= until) return locked;
            Thread.Sleep(500);
        }
    }
}

/// <summary>エラーと確認のダイアログを出す。<c>--no-dialog</c>なら出さず、確認にはキャンセルと答えたことにする。</summary>
internal sealed class Ui(bool noDialog)
{
    private const uint MbOk = 0x0, MbRetryCancel = 0x5, MbIconError = 0x10, MbIconWarning = 0x30, MbTopmost = 0x40000;
    private const int IdRetry = 4;

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);

    public void Error(string title, string text)
    {
        if (noDialog) return;
        MessageBox(IntPtr.Zero, text, title, MbOk | MbIconError | MbTopmost);
    }

    public bool RetryCancel(string title, string text)
    {
        if (noDialog) return false;
        return MessageBox(IntPtr.Zero, text, title, MbRetryCancel | MbIconWarning | MbTopmost) == IdRetry;
    }
}

/// <summary>目録とzipをダウンロードする。URLは検証しないので、先に<see cref="Installer.IsAcceptedUrl"/>で調べてから渡す。</summary>
internal static class Downloader
{
    /// <summary>データが届かないまま待つ時間の上限。回線が切れたことに気づけず読み取りが終わらないことがあるため。</summary>
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);

    /// <summary><paramref name="url"/>をダウンロードして<paramref name="to"/>へ書く。</summary>
    /// <param name="maxBytes">大きさの上限。超えたら途中でやめる。</param>
    /// <returns>失敗した理由。成功なら<c>null</c>。</returns>
    public static string? Get(string url, string to, Action<string> log, long maxBytes)
    {
        using var stall = new CancellationTokenSource();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Enmacho-Update");
            // GitHubは配信用の別のホストへリダイレクトするので許す。httpsからhttpへのリダイレクトにはHttpClientが従わない
            stall.CancelAfter(StallTimeout);
            using var res = http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token).GetAwaiter().GetResult();
            if (!res.IsSuccessStatusCode) return "HTTP " + (int)res.StatusCode;
            long? len = res.Content.Headers.ContentLength;
            if (len > maxBytes) return "大きすぎます（" + len + "バイト）";
            using var src = res.Content.ReadAsStream();
            using var dst = File.Create(to);
            var buf = new byte[81920];
            long total = 0;
            int lastPct = -1;
            int n;
            while (true)
            {
                // HttpClientのTimeoutはヘッダーを受け取るまでしか働かないので、読み取るたびに期限を延ばす
                stall.CancelAfter(StallTimeout);
                n = src.ReadAsync(buf, stall.Token).AsTask().GetAwaiter().GetResult();
                if (n <= 0) break;
                total += n;
                if (total > maxBytes) return "大きすぎます（" + total + "バイト以上）";
                dst.Write(buf, 0, n);
                if (len is > 0)
                {
                    int pct = (int)(total * 100 / len.Value) / 10 * 10;
                    if (pct != lastPct) { lastPct = pct; log("  " + pct + "%（" + total / 1024 + " KB）"); }
                }
            }
            log("ダウンロードしました（" + total / 1024 + " KB）");
            return null;
        }
        catch (Exception) when (stall.IsCancellationRequested)
        {
            return StallTimeout.TotalSeconds + "秒間データを受信できませんでした。通信環境を確認して、再度更新してください。";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException
                                       or UnauthorizedAccessException or InvalidOperationException)
        {
            return ex.Message;
        }
    }
}
