using System.Runtime.Versioning;
using TH09.Record;
using TH09.Replay;

namespace TH09.Drive;

/// <summary>Replay保存監視（th09_drive --watch）と既存リプレイの一括登録を始める。</summary>
/// <remarks>監視と登録の処理は<see cref="ReplayWatchLoop"/>にある。このクラスは設定と書き込み先のDBを渡し、結果の行を書く。</remarks>
[SupportedOSPlatform("windows")]
public static class WatchCommand
{
    public const string Flag = "--watch";


    /// <summary>Replay保存監視を停止の要求があるまで続ける。</summary>
    /// <returns>0 = 停止の要求で終わった、1 = 前回のDBの入れ替えを片付けられないか設定ファイルを読めないので始めなかった。</returns>
    public static int Run(TextWriter w, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(w);
        if (ScanCommand.SwapRefusal(Paths.Default, "Replay保存監視をしません", w.WriteLine) is { } swapPending)
        {
            w.WriteLine(swapPending);
            return 1;
        }
        if (SettingsSource.StartRefusal("Replay保存監視", Paths.Default.ConfigPath) is { } unreadable)
        {
            w.WriteLine(unreadable);
            return 1;
        }
        return WithLoop(w, Paths.Default.MainDb, Paths.Default, (loop, roots) =>
        {
            WriteRoots(w, roots);
            // 今あるファイルを先に覚える。覚えずに監視を始めると最初の周期で既存のリプレイをすべて登録してしまう
            var baseline = loop.Baseline();
            w.WriteLine("既存リプレイ" + baseline + "件を基準登録しました。既存ファイルは読み込みません。");
            loop.Run(ReplayWatchLoop.DefaultInterval, token);
            return 0;
        });
    }

    /// <summary>監視先に既にあるリプレイを1回だけ登録する。</summary>
    /// <remarks>
    /// 走査の--run import-onlyとreset-allで使う。走査の対象選び・Layer 0・ゲーム・Tick Busには触らない。
    /// 前回の登録から置き場所・大きさ・更新時刻が変わっていないリプレイは読まずに飛ばす。アプリのバージョン、自分の名前、自分のフォルダの設定が変わったときは全部を読み直す（<see cref="ReplayWatchLoop.ImportExisting"/>のskipUnchanged）。
    /// </remarks>
    /// <param name="dbPath">登録先の本体DB。</param>
    /// <param name="paths">監視先と自分の名前などの設定。nullなら<see cref="Paths.Default"/>。</param>
    /// <param name="dirs">登録するフォルダ（--dir）。nullか空なら監視先すべて（<see cref="Paths.ReplayWatchDirs"/>）。コマンドラインでは監視先の外のフォルダも指定できる。</param>
    /// <param name="noRecurse"><paramref name="dirs"/>のサブフォルダを探さない（--no-recurse）。監視先すべてを登録するときは無視する。</param>
    /// <returns>読んで登録したリプレイの本数。飛ばした本数は入らない。</returns>
    public static int ImportExisting(TextWriter w, string dbPath, Paths? paths = null,
                                     IReadOnlyList<string>? dirs = null, bool noRecurse = false)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentException.ThrowIfNullOrEmpty(dbPath);
        return WithLoop(w, dbPath, paths ?? Paths.Default, (loop, roots) =>
        {
            if (dirs is { Count: > 0 })
            {
                foreach (var dir in dirs) w.WriteLine("監視先（--dir で絞り）: " + dir);
                return RegisterExisting(w, loop, dirs, !noRecurse);
            }
            WriteRoots(w, roots);
            return RegisterExisting(w, loop);
        });
    }

    /// <summary>登録を見送った本数を書く行の先頭。0件なら行を出さない。</summary>
    internal const string DeferredPrefix = "登録を見送ったリプレイ: ";

    private static void WriteDeferred(TextWriter w, int count)
    {
        if (count <= 0) return;
        w.WriteLine(DeferredPrefix + count + "件（書き込み後3秒たっていない・見出しの大きさに満たない・読んでいる間に変更のどれか）");
    }

    private static T WithLoop<T>(TextWriter w, string dbPath, Paths paths,
                                 Func<ReplayWatchLoop, IReadOnlyList<string>, T> run)
    {
        // 登録しないリプレイは、一覧ではなく今の一覧を返す関数（Watcher）で渡す。設定ファイルの更新時刻が変わると読み直すので監視中に設定画面で追加しても反映される
        using var registrar = ReplayRegistrar.Open(dbPath, ownDirs: paths.OwnReplayDirs,
                                                   excluded: ExcludedReplays.Watcher(paths.ConfigPath));
        var roots = paths.ReplayWatchDirs();
        var own = paths.OwnNames;
        var names = ReplayOwner.OwnNames(own.Names);
        var (ignoreCase, partial) = ReplayOwner.OwnMatchOptions(own.IgnoreCase, own.Partial);
        // アプリ自身のデータのフォルダにはバックアップの .rpyがある。監視先の下にあっても登録せず、登録済みなら現在の置き場所から外す
        var loop = new ReplayWatchLoop(registrar, roots, names, ignoreCase, partial,
                                       log: w.WriteLine, excludedDir: paths.AppDataRoot);
        return run(loop, roots);
    }

    private static void WriteRoots(TextWriter w, IReadOnlyList<string> roots)
    {
        foreach (var root in roots) w.WriteLine("監視先: " + root);
    }

    /// <summary>一括登録の進み具合の行を全体の何分の1ごとに書くか。</summary>
    /// <remarks>1本ごとに書くとリプレイの数だけログが増える。全体の約2%ごとでも画面の進み具合の棒は滑らかに動いて見える。</remarks>
    internal const int ImportProgressSteps = 50;

    /// <summary>一括登録の進み具合の行を間引いて書く関数を作る。最初と最後の1本は必ず書く。</summary>
    internal static Action<int, int> ImportProgressWriter(TextWriter w)
        => (index, total) =>
        {
            var step = Math.Max(1, total / ImportProgressSteps);
            if (index == 1 || index == total || index % step == 0)
                w.WriteLine(ScanProgressLines.ImportProgress(index, total));
        };

    private static int RegisterExisting(TextWriter w, ReplayWatchLoop loop,
                                        IReadOnlyList<string>? dirs = null, bool recurse = true)
    {
        var excludedBefore = loop.ExcludedCount;
        var deferredBefore = loop.DeferredCount;
        var unchangedBefore = loop.UnchangedCount;
        var addedBefore = loop.AddedCount;
        var imported = loop.ImportExisting(dirs, recurse, skipUnchanged: true, progress: ImportProgressWriter(w));
        w.WriteLine(ScanProgressLines.ImportResult(imported));
        // アプリ本体がこの行から本数を読み取る。書く文と読む文がずれないよう文はScanProgressLinesで作る
        w.WriteLine(ScanProgressLines.ImportAdded(loop.AddedCount - addedBefore));
        // 除外した本数は0件でも書く
        w.WriteLine(ScanProgressLines.ImportExcluded(loop.ExcludedCount - excludedBefore));
        WriteDeferred(w, loop.DeferredCount - deferredBefore);
        var unchanged = loop.UnchangedCount - unchangedBefore;
        if (unchanged > 0) w.WriteLine(ScanProgressLines.ImportUnchanged(unchanged));
        // 移動したリプレイを登録すると新しい置き場所が追加されるだけで、元の置き場所も現在の置き場所（is_current=1）のまま残る。
        // 登録の直後にファイルのなくなった置き場所を外す
        w.WriteLine(ScanProgressLines.SweptStalePaths(loop.SweepMoved()));
        return imported;
    }
}
