using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using TH09.ProcView.Interop;

namespace TH09.ProcView;

/// <summary>プロセスにモジュール（DLL）が読み込まれているか。</summary>
/// <remarks><see cref="Unknown"/>を<see cref="NotLoaded"/>とみなさない。みなすとゲームが起動していないときも画面に「Live Play」と表示されてしまう。</remarks>
public enum ModuleState
{
    /// <summary>分からない。プロセスが存在しないか列挙に失敗した。</summary>
    Unknown = 0,

    /// <summary>読み込まれていない。列挙できたが、その中になかった。</summary>
    NotLoaded = 1,

    /// <summary>読み込まれている。</summary>
    Loaded = 2,
}

/// <summary>プロセスの一覧の1件。</summary>
/// <param name="Pid">プロセスID。</param>
/// <param name="Name">実行ファイルの名前（<c>PROCESSENTRY32W.szExeFile</c>）。パスは付かない。</param>
public readonly record struct ProcessEntry(int Pid, string Name);

/// <summary>同じ名前のプロセスの中から設定のフォルダのゲームを選んだ結果の種類。</summary>
public enum GamePickKind
{
    /// <summary>プロセスの一覧を取得できなかった。</summary>
    NotProbed = 0,

    /// <summary>同じ名前のプロセスがない。</summary>
    Absent = 1,

    /// <summary>選べた。pidは<see cref="GamePick.Pid"/>に入る。</summary>
    Matched = 2,

    /// <summary>同じ名前のプロセスはあるが、見つかったのは設定と違うフォルダのもの（<see cref="GamePick.OtherDirs"/>）だけ。</summary>
    OtherFolder = 3,

    /// <summary>同じ名前のプロセスはあるが、どれも実行ファイルの場所を読めない。設定のフォルダのゲームかどうかは分からない。</summary>
    PathUnreadable = 4,
}

/// <summary>同じ名前のプロセスの中から設定のフォルダのゲームを選んだ結果。</summary>
/// <param name="Kind">結果の種類。</param>
/// <param name="Pid">選んだpid。一覧を取得できなかったときは<see cref="ProcessLookup.NotProbed"/>、選べなかったときは0。</param>
/// <param name="OtherDirs">見つかったゲームのうち設定と違うフォルダ。重複はない。<see cref="GamePickKind.OtherFolder"/>のときだけ入る。</param>
/// <param name="Unreadable">実行ファイルの場所を読めなかったプロセスの数。選べたときは数えずに0にする。</param>
public readonly record struct GamePick(GamePickKind Kind, int Pid, IReadOnlyList<string> OtherDirs, int Unreadable);

/// <summary>動いているプロセスを名前で探し、読み込まれているモジュールを調べる。</summary>
/// <remarks>
/// WindowsのToolhelpで列挙するだけで、プロセスのハンドルは開かずメモリも読まない。
/// pidは起動時のオプションで固定しない。走査は1本ごとに接続し直すので途中でゲームが再起動しても探し直して続けられる。
/// アプリは64bitでゲームは32bitなので、モジュールを列挙するときは<c>TH32CS_SNAPMODULE32</c>を付ける。付けないと32bitのゲームのモジュールが見えない。
/// 1回の列挙に数msかかるので毎フレームは呼ばない。画面は<c>GameProcess.IntervalMs</c>の間隔で呼ぶ。
/// </remarks>
[SupportedOSPlatform("windows")]
public static class ProcessLookup
{
    /// <summary>プロセスの一覧を取得できなかったことを表すpid。</summary>
    /// <remarks>見つからなかったときの0とは分ける。同じ値にすると取得に失敗しただけのときも画面に「ゲームがない」と表示してしまうため。</remarks>
    public const int NotProbed = -1;

    /// <summary>名前が一致するプロセスのpid。見つからなければ0、一覧を取得できなければ<see cref="NotProbed"/>。</summary>
    public static int FindPid(string exeName)
    {
        var entries = ListProcesses();
        return entries is null ? NotProbed : SelectPid(entries, exeName);
    }

    /// <summary>一覧から名前が一致する最初の1つを選ぶ。見つからなければ0。</summary>
    /// <remarks>名前は大文字と小文字を区別せずに全体で比べる。同じ名前が複数あるときにどれになるかはWindowsが列挙する順で決まるので当てにしない。</remarks>
    public static int SelectPid(IReadOnlyList<ProcessEntry> entries, string exeName)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            if (!NameIs(entries[i], exeName)) continue;
            return entries[i].Pid;
        }
        return 0;
    }

    private static bool NameIs(ProcessEntry entry, string exeName) =>
        entry.Name.Equals(exeName, StringComparison.OrdinalIgnoreCase);

    /// <summary>名前が一致するプロセスのうち実行ファイルのフォルダが<paramref name="gameDir"/>と同じものを選ぶ。</summary>
    /// <remarks>
    /// 走査が接続するゲームを選ぶのに使う。利用者のゲームと検証用のコピーが同時に動いていても設定のフォルダのほうに接続するため。
    /// 監視では使わない。監視はどのフォルダのゲームにも接続する。
    /// <paramref name="gameDir"/>が<c>null</c>か空白なら<see cref="SelectPid"/>と同じく名前だけで選ぶ。
    /// </remarks>
    public static GamePick PickInFolder(string exeName, string? gameDir)
    {
        var entries = ListProcesses();
        return entries is null
            ? new GamePick(GamePickKind.NotProbed, NotProbed, [], 0)
            : SelectInFolder(entries, exeName, gameDir, GameExePath);
    }

    /// <summary><see cref="PickInFolder"/>の選ぶ部分。一覧とパスの調べ方を引数で受けるので本物のプロセスがなくても検査できる。</summary>
    /// <remarks>実行ファイルの場所を読めなかったプロセスは設定のフォルダのものとも別のフォルダのものともみなさず<see cref="GamePick.Unreadable"/>に数える。</remarks>
    /// <param name="exePathOf">pidから実行ファイルの絶対パスを返す関数。読めなければ<c>null</c>を返す。<paramref name="gameDir"/>が<c>null</c>か空白なら呼ばれない。</param>
    public static GamePick SelectInFolder(IReadOnlyList<ProcessEntry> entries, string exeName,
                                          string? gameDir, Func<int, string?> exePathOf)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(exePathOf);
        var wantDir = string.IsNullOrWhiteSpace(gameDir) ? null : gameDir;
        var others = new List<string>();
        var unreadable = 0;
        foreach (var entry in entries)
        {
            if (!NameIs(entry, exeName)) continue;
            if (wantDir is null) return new GamePick(GamePickKind.Matched, entry.Pid, [], 0);
            var exePath = exePathOf(entry.Pid);
            var dir = exePath is null ? null : Path.GetDirectoryName(exePath);
            if (string.IsNullOrEmpty(dir))
            {
                unreadable++;
                continue;
            }
            if (SameFolder(dir, wantDir)) return new GamePick(GamePickKind.Matched, entry.Pid, [], 0);
            if (!others.Exists(seen => SameFolder(seen, dir))) others.Add(dir);
        }
        if (others.Count > 0) return new GamePick(GamePickKind.OtherFolder, 0, others, unreadable);
        return unreadable > 0
            ? new GamePick(GamePickKind.PathUnreadable, 0, [], unreadable)
            : new GamePick(GamePickKind.Absent, 0, [], 0);
    }

    // 区切り文字の向き・末尾の区切り・大文字と小文字の違いは無視する
    // 8.3形式の短い名前とシンボリックリンクは解決しない。設定もToolhelpの結果も利用者が見る名前のまま入るため
    private static bool SameFolder(string a, string b) =>
        string.Equals(NormalizeDir(a), NormalizeDir(b), StringComparison.OrdinalIgnoreCase);

    private static string NormalizeDir(string dir)
    {
        var text = dir.Trim();
        try
        {
            text = Path.GetFullPath(text);
        }
        catch (Exception exc) when (exc is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // パスとして解釈できない文字列はそのままの文字で比べる
        }
        return text.Replace('/', '\\').TrimEnd('\\');
    }

    /// <summary><paramref name="pid"/>のプロセスが一覧にあり、名前も一致するか。</summary>
    /// <remarks>同じ名前のプロセスが2つ動いていればどちらのpidでも<c>true</c>になる。</remarks>
    public static bool IsListed(IReadOnlyList<ProcessEntry> entries, string exeName, int pid)
    {
        ArgumentNullException.ThrowIfNull(entries);
        foreach (var entry in entries)
        {
            if (entry.Pid == pid && NameIs(entry, exeName)) return true;
        }
        return false;
    }

    /// <summary><paramref name="pid"/>のプロセスがまだ動いているかどうか。</summary>
    /// <remarks>一覧を取得できなかったときは動いているとみなす。動いているゲームを終了したと誤らないため。</remarks>
    public static bool StillListed(int pid, string exeName)
    {
        var entries = ListProcesses();
        return entries is null || IsListed(entries, exeName, pid);
    }

    /// <summary>プロセスにモジュールが読み込まれているか。</summary>
    /// <remarks>モジュールのベースアドレスは返さない。使い道がないため。adonis2の中にあるネット対戦の接続先のIPアドレス（<c>adonis2 + 0x3BB94</c>）は個人情報なので読まない。</remarks>
    public static ModuleState FindModule(int pid, string moduleName) =>
        FindModulePath(pid, moduleName).State;

    /// <summary>プロセスに読み込まれているモジュールのフルパスを調べる。読み込まれていないときと列挙できなかったときの<c>Path</c>は<c>null</c>。</summary>
    /// <remarks>
    /// HiganRToolの設定ファイルはDLLと同じフォルダにあるのでその場所を知るために使う。
    /// 読み込まれていてもパスが空だった場合は（<see cref="ModuleState.Loaded"/>, <c>null</c>）を返す。
    /// </remarks>
    public static (ModuleState State, string? Path) FindModulePath(int pid, string moduleName)
    {
        if (pid <= 0) return (ModuleState.Unknown, null);
        var snapshot = ModuleSnapshot(pid);
        // ゲームが終わった直後はここで失敗する。読み込まれていないとは限らない
        if (snapshot == NativeMethods.InvalidHandle) return (ModuleState.Unknown, null);
        try
        {
            var entry = default(NativeMethods.ModuleEntry32W);
            entry.Size = (uint)Unsafe.SizeOf<NativeMethods.ModuleEntry32W>();
            var ok = NativeMethods.Module32FirstW(snapshot, ref entry) != 0;
            // どのプロセスにも自分の実行ファイルの1件はあるので0件なら列挙に失敗している
            if (!ok) return (ModuleState.Unknown, null);
            while (ok)
            {
                if (Name(entry.Module).Equals(moduleName, StringComparison.OrdinalIgnoreCase))
                {
                    var path = Name(entry.ExePath).ToString();
                    return (ModuleState.Loaded, path.Length == 0 ? null : path);
                }
                ok = NativeMethods.Module32NextW(snapshot, ref entry) != 0;
            }
            return (ModuleState.NotLoaded, null);
        }
        finally
        {
            NativeMethods.CloseHandle(snapshot);
        }
    }

    /// <summary>プロセスの実行ファイルの絶対パス。分からなければ<c>null</c>。ゲームのフォルダの自動検出にも使う。</summary>
    /// <remarks><c>Module32FirstW</c>が最初に返すのはプロセス自身の実行ファイルとWindowsの文書で決まっているので1件目だけを見る。</remarks>
    public static string? GameExePath(int pid)
    {
        if (pid <= 0) return null;
        var snapshot = ModuleSnapshot(pid);
        if (snapshot == NativeMethods.InvalidHandle) return null;
        try
        {
            var entry = default(NativeMethods.ModuleEntry32W);
            entry.Size = (uint)Unsafe.SizeOf<NativeMethods.ModuleEntry32W>();
            if (NativeMethods.Module32FirstW(snapshot, ref entry) == 0) return null;
            var path = Name(entry.ExePath).ToString();
            return path.Length == 0 ? null : path;
        }
        finally
        {
            NativeMethods.CloseHandle(snapshot);
        }
    }

    /// <summary>モジュールの一覧のスナップショットを作る。失敗したら<see cref="NativeMethods.InvalidHandle"/>を返す。</summary>
    /// <remarks>モジュールの読み込み中などに<c>ERROR_BAD_LENGTH</c>（24）で一時的に失敗することがある。Microsoftの文書に従って10回まで試す。すぐに諦めるとAdonisなどを使っているかが分からず対戦の種類を誤る。</remarks>
    private static nint ModuleSnapshot(int pid)
    {
        for (var attempt = 1; ; attempt++)
        {
            var snapshot = NativeMethods.CreateToolhelp32Snapshot(
                NativeMethods.Th32csSnapModule | NativeMethods.Th32csSnapModule32, (uint)pid);
            if (snapshot != NativeMethods.InvalidHandle || attempt >= 10 || Marshal.GetLastPInvokeError() != 24)
                return snapshot;
        }
    }

    /// <summary>動いているプロセスの一覧。取得できなければ空の一覧ではなく<c>null</c>を返す。</summary>
    private static List<ProcessEntry>? ListProcesses()
    {
        var snapshot = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.Th32csSnapProcess, 0);
        if (snapshot == NativeMethods.InvalidHandle) return null;
        try
        {
            var entry = default(NativeMethods.ProcessEntry32W);
            entry.Size = (uint)Unsafe.SizeOf<NativeMethods.ProcessEntry32W>();
            // 自分自身のプロセスが必ずあるので0件なら取得に失敗している
            if (NativeMethods.Process32FirstW(snapshot, ref entry) == 0) return null;
            // 400は目安。超えれば自動で広がる
            var found = new List<ProcessEntry>(400);
            do
            {
                found.Add(new ProcessEntry((int)entry.ProcessId, Name(entry.ExeFile).ToString()));
            }
            while (NativeMethods.Process32NextW(snapshot, ref entry) != 0);
            return found;
        }
        finally
        {
            NativeMethods.CloseHandle(snapshot);
        }
    }

    /// <summary>固定長の<c>WCHAR[]</c>から、最初のNULまでを取り出す。</summary>
    private static ReadOnlySpan<char> Name(ReadOnlySpan<ushort> buffer)
    {
        var chars = MemoryMarshal.Cast<ushort, char>(buffer);
        var end = chars.IndexOf('\0');
        return end < 0 ? chars : chars[..end];
    }
}
