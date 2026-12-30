namespace TH09.Settings;

/// <summary>診断や検査のコマンドが、利用者の本物の記録や設定に書かないようにするためのチェック。</summary>
/// <remarks>
/// ファイルではなくフォルダの単位で断る。本物のDBの隣には取り直しに数時間かかるバックアップ（<c>th09_ticks.pre_brotli_*.db</c> / <c>th09_tracker.sqlite3.bak_*</c>）もあるため。
/// 断ることの検査には本物のフォルダの中の存在しない名前を渡せる。チェックが壊れていても本物のファイルは変わらない。
/// </remarks>
public static class RealDbGuard
{
    /// <summary>本物の本体DBと同じフォルダの直下か。</summary>
    public static bool InMainDbDir(string path) => SameDir(path, DirOf(Paths.Default.MainDb));

    /// <summary>本物のLayer 0と同じフォルダの直下か。</summary>
    public static bool InLayer0Dir(string path) => SameDir(path, DirOf(Paths.Default.Layer0Db));

    /// <summary>本物の<c>EnmaCho.ini</c>と同じフォルダの直下か。診断のコマンドが使う。設定画面は本物のiniに書くので使わない。</summary>
    public static bool InConfigDir(string path) => SameDir(path, DirOf(Paths.Default.ConfigPath));

    /// <summary>本物の記録や設定がある場所か。<paramref name="path"/>はファイルでもフォルダでもよい。</summary>
    /// <remarks>
    /// 次のどれかに当たれば本物とみなす。
    /// 1. このexeのデータのフォルダの下。開発者版ではリポジトリの直下、配布版ではexeのフォルダを指す
    /// 2. 本体DB・Layer 0・設定ファイルのあるフォルダそのものか、その直下
    /// 3. <c>.git</c>のある作業コピーの中。gitの別の作業ツリーや配布版のexeから実行すると、元の作業コピーは1に当たらない
    /// </remarks>
    public static bool IsRealPlace(string path)
    {
        var full = Full(path);
        return Paths.IsUnderDir(Paths.Default.DataRoot, full)
            || IsOrHolds(DirOf(Paths.Default.MainDb), full)
            || IsOrHolds(DirOf(Paths.Default.Layer0Db), full)
            || IsOrHolds(DirOf(Paths.Default.ConfigPath), full)
            || InCheckout(full);
    }

    /// <summary>渡されたパスのどれかが本物の場所なら断る理由を返す。どれも違えば<c>null</c>。</summary>
    public static string? FileRefusal(params string?[] paths) =>
        paths.FirstOrDefault(p => !string.IsNullOrEmpty(p) && IsRealPlace(p)) is { } real
            ? "本物の場所は受け付けません: " + real : null;

    /// <summary>断る理由があれば標準エラーに出す。</summary>
    /// <returns>断るかどうか。</returns>
    public static bool Refuses(string? reason)
    {
        if (reason is null) return false;
        Console.Error.WriteLine(reason);
        return true;
    }

    /// <summary>データの置き場所として渡されたフォルダを使えない理由。使ってよければ<c>null</c>。</summary>
    /// <remarks>
    /// このフォルダの下の本体DB・Layer 0・設定は書き換えられたり消されたりする。
    /// 置き場所の目印がないフォルダを渡すと<see cref="Paths.Resolve(string)"/>は上のフォルダを探し、渡していない場所を使う。そのため見つかった場所が渡したフォルダと同じかも見る。
    /// 本体DBとLayer 0の場所は設定で変えられるので、フォルダの外の本物を指していないかも見る。
    /// </remarks>
    public static string? RootRefusal(string root)
    {
        var full = Full(root);
        if (IsRealPlace(full)) return "本物の記録がある場所は根にできません: " + full;
        var paths = Paths.Resolve(full);
        if (!string.Equals(paths.DataRoot, full, StringComparison.OrdinalIgnoreCase))
            return "上のフォルダが根になる場所は使えません: " + full + " → " + paths.DataRoot;
        return FileRefusal(paths.MainDb, paths.Layer0Db);
    }

    /// <summary>本物のゲームのフォルダ（<c>VirtualStore</c>のコピーを含む）の下なら断る理由を返す。違うか<paramref name="path"/>が空なら<c>null</c>。</summary>
    /// <remarks>走査の診断はリプレイのスロットのファイルを置き換えるので本物のフォルダでは実行させない。</remarks>
    public static string? GameDirRefusal(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        string?[] dirs =
            [Paths.Default.ReadGameDir(), Paths.Default.UserDataDir(), Paths.FixedVirtualStoreGameDir()];
        return dirs.Any(d => !string.IsNullOrEmpty(d) && Paths.IsUnderDir(d, path))
            ? "本物のゲームのフォルダは受け付けません: " + path : null;
    }

    private static bool IsOrHolds(string dir, string full) =>
        string.Equals(full, dir, StringComparison.OrdinalIgnoreCase) || SameDir(full, dir);

    // フォルダ構成の目印だけなら検査が作る仮のフォルダにもある。.gitまであるのは作業コピーだけ
    private static bool InCheckout(string full)
    {
        var repo = Paths.FindRepositoryRoot(full);
        while (repo is not null)
        {
            if (Path.Exists(Path.Combine(repo, ".git"))) return true;
            repo = Path.GetDirectoryName(repo) is { } parent ? Paths.FindRepositoryRoot(parent) : null;
        }
        return false;
    }

    private static string DirOf(string path) => Path.GetDirectoryName(Full(path)) ?? "";

    private static bool SameDir(string path, string dir) =>
        dir.Length > 0
        && string.Equals(Path.GetDirectoryName(Full(path)) ?? "", dir,
                         StringComparison.OrdinalIgnoreCase);

    private static string Full(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
