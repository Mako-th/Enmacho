using System.Diagnostics;
using System.Text;

namespace TH09.Launch;

/// <summary>アプリのほかのexeを起動する。</summary>
/// <remarks>
/// 起動できるのは次の3つだけ。
/// <c>th09_drive</c>（<see cref="Start"/>）: 監視・走査・登録をする子。アプリが終わると一緒に終わるようにJobに入れる
/// 更新用のexe（<see cref="StartUpdater"/>と<see cref="StartRestore"/>）: アプリのファイルを入れ替える
/// 本体のexe（<see cref="Relaunch"/>）: 入れ替えた後に開き直す
/// </remarks>
public static class DriveLauncher
{
    // 停止の合図に使う名前付きイベントの名前。後ろに起動ごとのGUIDを付ける。Local\は同じログオンセッションの中だけで有効なので別のユーザーが起動した子と混ざらない
    private const string StopEventPrefix = @"Local\TH09DriveStop_";

    private static readonly object Gate = new();
    private static readonly Dictionary<LaunchKind, LaunchHandle> Active = [];

    public static LaunchHandle Start(LaunchKind kind, LaunchOptions? options = null)
    {
        options ??= LaunchOptions.Default;
        options.Validate(kind);

        lock (Gate)
        {
            if (Active.TryGetValue(kind, out var old) && old.IsRunning)
                throw new InvalidOperationException($"{kind}は既に動いています");
            if (old is not null)
                Active.Remove(kind);

            string executable = DriveExecutable.Path;
            if (!File.Exists(executable))
                throw new FileNotFoundException($"{DriveExecutable.FileName}がありません", executable);

            var info = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false),
                WorkingDirectory = AppContext.BaseDirectory,
            };
            foreach (string argument in Arguments(kind, options))
                info.ArgumentList.Add(argument);

            // 子は渡された名前でイベントを開くので起動する前に作っておく
            EventWaitHandle? stopSignal = null;
            if (TakesStopSignal(kind, options))
            {
                string name = StopEventPrefix + Guid.NewGuid().ToString("N");
                stopSignal = new EventWaitHandle(false, EventResetMode.ManualReset, name);
                info.ArgumentList.Add(DriveFlags.StopEvent);
                info.ArgumentList.Add(name);
            }

            Process process;
            try
            {
                process = Process.Start(info)
                    ?? throw new InvalidOperationException($"{DriveExecutable.FileName}を起動できません");
            }
            catch
            {
                stopSignal?.Dispose();
                throw;
            }
            try
            {
                JobObject.Shared.Assign(process);
                var handle = new LaunchHandle(process, h => Release(kind, h), stopSignal, options.GraceFor(kind));
                Active[kind] = handle;
                handle.Activate();
                return handle;
            }
            catch
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception) { }
                process.Dispose();
                stopSignal?.Dispose();
                throw;
            }
        }
    }

    /// <summary>更新用のexeを起動する。</summary>
    /// <remarks>
    /// アプリのフォルダにあるexeのままでは動いている間に上書きできないので<c>%TEMP%</c>の下のフォルダにコピーして起動する。
    /// アプリが閉じた後も入れ替えを続けるのでJobには入れない。進み具合を見せるためコンソールを表示する。
    /// </remarks>
    /// <returns>コピー先のフォルダ。後で片付ける。</returns>
    public static string StartUpdater(UpdaterRequest request)
        => StartUpdaterCopy(UpdaterArguments(request));

    /// <summary>途中で止まった入れ替えを元に戻すために更新用のexeを起動する。本体のexeも戻す対象になりうるので呼んだアプリはすぐに終了すること。</summary>
    /// <returns>コピー先のフォルダ。後で片付ける。</returns>
    public static string StartRestore(string destinationDirectory, string shellExePath)
        => StartUpdaterCopy(RestoreArguments(destinationDirectory, shellExePath));

    /// <summary><see cref="StartRestore"/>が渡す引数。検査と診断で使う。</summary>
    public static IReadOnlyList<string> PreviewRestoreArguments(string destinationDirectory, string shellExePath)
        => RestoreArguments(destinationDirectory, shellExePath);

    private static List<string> RestoreArguments(string destinationDirectory, string shellExePath)
        => ["--restore", "--dest", destinationDirectory, "--relaunch", shellExePath];

    private static string StartUpdaterCopy(List<string> arguments)
    {
        string source = UpdaterExecutable.Path;
        if (!File.Exists(source))
            throw new FileNotFoundException($"{UpdaterExecutable.FileName}がありません", source);
        string runDir = Path.Combine(Path.GetTempPath(), UpdaterRuns.RunDirPrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(runDir);
        string copy = Path.Combine(runDir, UpdaterExecutable.FileName);
        File.Copy(source, copy, overwrite: true);

        var info = new ProcessStartInfo(copy) { UseShellExecute = false, WorkingDirectory = runDir };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);
        using var process = Process.Start(info)
            ?? throw new InvalidOperationException($"{UpdaterExecutable.FileName}を起動できません");
        return runDir;
    }

    public static bool UpdaterExists
        => File.Exists(UpdaterExecutable.Path);
    /// <summary><see cref="StartUpdater"/>が渡す引数。検査と診断で使う。</summary>
    public static IReadOnlyList<string> PreviewUpdaterArguments(UpdaterRequest request)
        => UpdaterArguments(request);

    private static List<string> UpdaterArguments(UpdaterRequest r)
    {
        return ["--dest", r.DestinationDirectory, "--url", r.ZipUrl, "--manifest-url", r.ManifestUrl,
                "--relaunch", r.ShellExePath];
    }

    /// <summary>入れ替えた後に本体を開き直す。</summary>
    /// <remarks>本体のexe以外は起動しない。更新用のexeが終わっても本体が残るようにJobには入れない。</remarks>
    public static void Relaunch(string shellExePath)
    {
        if (!string.Equals(Path.GetFileName(shellExePath), ShellExecutable.FileName, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"開き直せるのは{ShellExecutable.FileName}だけです: {shellExePath}", nameof(shellExePath));
        if (!File.Exists(shellExePath))
            throw new FileNotFoundException($"{ShellExecutable.FileName}がありません", shellExePath);
        // シェル経由で起動して、更新用のexeのコンソールを引き継がせない
        using var process = Process.Start(new ProcessStartInfo(shellExePath)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(shellExePath) ?? "",
        });
    }

    /// <summary><see cref="Start"/>が渡す引数を同じ関数で組み立てる。何も起動しない。検査と診断のほか、画面で設定が正しいかを調べるときに使う。</summary>
    /// <exception cref="ArgumentException">種別に合わない設定か、範囲外の値がある。</exception>
    public static IReadOnlyList<string> PreviewArguments(LaunchKind kind, LaunchOptions? options = null)
    {
        options ??= LaunchOptions.Default;
        options.Validate(kind);
        return Arguments(kind, options);
    }

    /// <summary><see cref="Start"/>が停止の合図を渡すかと、止めるときに待つ時間。検査と診断で使う。</summary>
    public static (bool Signal, TimeSpan Grace) PreviewStop(LaunchKind kind, LaunchOptions? options = null)
    {
        options ??= LaunchOptions.Default;
        options.Validate(kind);
        return (TakesStopSignal(kind, options), options.GraceFor(kind));
    }

    // 停止の合図を渡すのは止まる前に後始末をする子だけ。ほかの子はRequestStopがすぐに強制終了する。
    // 監視は強制終了すると開いているマッチを閉じられない。
    // 走査の--dry-runは停止の合図を見ないので渡しても待ち時間いっぱい待つだけになる。
    // Watchはリプレイを1本ずつトランザクションで登録するので後始末がない
    private static bool TakesStopSignal(LaunchKind kind, LaunchOptions options)
        => kind == LaunchKind.Monitor || (kind == LaunchKind.Scan && options.Scan is { DryRun: false });

    private static IReadOnlyList<string> Arguments(LaunchKind kind, LaunchOptions options) => kind switch
    {
        LaunchKind.Monitor => [DriveFlags.Monitor],
        LaunchKind.Watch => [DriveFlags.Watch],
        // 付けられる設定は対象のフォルダ（--dir / --no-recurse）だけ。なければ監視先をすべて探す
        LaunchKind.ImportOnly => [DriveFlags.Scan, DriveFlags.Run, DriveFlags.RunImportOnly,
                                  .. (options.Scan?.DirectoryArguments() ?? [])],
        // Scanがnullのときは先にValidateが例外を出している
        LaunchKind.Scan => [DriveFlags.Scan, .. options.Scan!.ToArguments()],
        // 前回の走査が残したファイルを戻すだけで終わる。走査の設定は使わない
        LaunchKind.RestoreSlots => [DriveFlags.Scan, DriveFlags.RestoreSlots],
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static void Release(LaunchKind kind, LaunchHandle handle)
    {
        lock (Gate)
        {
            if (Active.TryGetValue(kind, out var current) && ReferenceEquals(current, handle))
                Active.Remove(kind);
        }
    }
}
