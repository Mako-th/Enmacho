namespace TH09.BusHost;

/// <summary>注入に使う<c>th09_inject.exe</c>とDLLの場所を決める。</summary>
/// <remarks>
/// 実際に注入するDLLを選ぶのは<c>th09_inject.exe</c>（<c>native/th09_inject/inject.c</c>の<c>DEFAULT_DLL</c>と<c>candidates[]</c>）。このクラスは同じ順に探して、どのDLLが使われるかを答える。inject.cの候補を変えたらこのクラスもそろえる。
/// </remarks>
public static class InjectorPaths
{
    /// <summary>ゲームにDLLを注入する32bitのexe。</summary>
    public const string InjectorExeName = "th09_inject.exe";

    /// <summary>注入されるDLL。<c>inject.c</c>の<c>DEFAULT_DLL</c>とそろえる。</summary>
    public const string HookDllName = "th09_tickhook.dll";

    /// <summary>注入するexeの置き場所（<c>native/</c>からの相対パス）。</summary>
    private static readonly string[] InjectorDirParts = ["th09_inject", "build"];

    /// <summary>DLLの候補。<c>inject.c</c>の<c>candidates[]</c>と同じ順で、exeのフォルダからの相対パス。2番目はexeとDLLを同じフォルダにコピーして使うときのための候補。</summary>
    private static readonly string[][] HookDllRelativeParts =
    [
        ["..", "..", "th09_tickhook", "build", HookDllName],
        [HookDllName],
    ];

    /// <param name="nativeDir"><c>native</c>フォルダ（<c>TH09.Settings.Paths.NativeDir</c>）。</param>
    public static string InjectorDir(string nativeDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nativeDir);
        return Path.GetFullPath(Path.Combine(nativeDir, Path.Combine(InjectorDirParts)));
    }

    /// <summary>exeのパス。ファイルがあるかは見ない。</summary>
    public static string InjectorExe(string nativeDir)
        => Path.Combine(InjectorDir(nativeDir), InjectorExeName);

    /// <summary>exeのパス。ファイルがなければ<c>null</c>。</summary>
    public static string? ExistingInjectorExe(string nativeDir)
    {
        var path = InjectorExe(nativeDir);
        return File.Exists(path) ? path : null;
    }

    /// <summary>DLLの候補のパス。先に見つかった方が注入される。</summary>
    public static IReadOnlyList<string> HookDllCandidates(string nativeDir)
    {
        var dir = InjectorDir(nativeDir);
        var list = new List<string>(HookDllRelativeParts.Length);
        foreach (var parts in HookDllRelativeParts)
            list.Add(Path.GetFullPath(Path.Combine(dir, Path.Combine(parts))));
        return list;
    }

    /// <summary>注入されるDLLのパス。どの候補もなければ1番目を返す。「見つからない」という文にパスを出せるようにするため。</summary>
    public static string HookDll(string nativeDir)
    {
        var candidates = HookDllCandidates(nativeDir);
        foreach (var path in candidates)
            if (File.Exists(path)) return path;
        return candidates[0];
    }
}
