using System.Globalization;
using System.Runtime.Versioning;
using TH09.Record;

namespace TH09.Drive;

/// <summary>Layer 1（本体DBの<c>round_metrics</c>）を作り直すコマンド（<c>--build-layer1</c>）。</summary>
/// <remarks>
/// 配布版に<c>th09_record.exe</c>は入っていないので<c>th09_drive.exe</c>でも実行できるようにしてある。引数と終了コードは<c>th09_record --build-layer1</c>とそろえる。作り直す処理は<see cref="TH09.Record.Layer1Build"/>にある。
/// <c>--db</c>と<c>--layer0</c>を省略すると<see cref="Paths.Default"/>の場所を使う。使う場所は最初に出力する。
/// <c>--check</c>は件数を数えるだけで何も書かないのでロックを取らない。
/// <c>--writer-lock</c>と<c>--scan-lock</c>は検査用のロックの名前。本物の本体DBのフォルダには使えない（<see cref="TH09.Settings.RealDbGuard.InMainDbDir"/>）。監視や走査と同時に書き込めてしまうため。
/// </remarks>
[SupportedOSPlatform("windows")]
public static class Layer1Command
{
    public const string Flag = "--build-layer1";

    /// <summary>引数を読んで実行する。</summary>
    /// <returns>
    /// 0 = 作り直したか、数えた
    /// 1 = 引数の誤り、ロックを取れない、<c>--check</c>で本体DBを開けない
    /// 2 = 本体DBがない
    /// </returns>
    public static int Run(TextWriter w, string[] args)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(args);

        string? dbArg = null, layer0Arg = null, writerLock = null, scanLock = null, sessionText = null;
        var checkOnly = false;
        var rebuildAll = false;
        for (var i = 0; i < args.Length; i++)
        {
            var more = i + 1 < args.Length;
            switch (args[i])
            {
                case "--db" when more: dbArg = args[++i]; break;
                case "--layer0" when more: layer0Arg = args[++i]; break;
                case "--writer-lock" when more: writerLock = args[++i]; break;
                case "--scan-lock" when more: scanLock = args[++i]; break;
                case "--session" when more: sessionText = args[++i]; break;
                case "--check": checkOnly = true; break;
                case "--all": rebuildAll = true; break;
                default:
                    // 知らない引数を無視すると書き間違えた引数が効かないまま動いてしまう
                    Console.Error.WriteLine("不明な引数です: " + args[i]);
                    return 1;
            }
        }
        long? onlySession = null;
        if (sessionText is not null)
        {
            if (!long.TryParse(sessionText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
                               out var v))
            {
                Console.Error.WriteLine("--session はsession_idの整数で指してください: " + sessionText);
                return 1;
            }
            onlySession = v;
        }

        var dbPath = dbArg ?? Paths.Default.MainDb;
        var layer0Path = layer0Arg ?? Paths.Default.Layer0Db;

        w.WriteLine("本体DB : " + Path.GetFullPath(dbPath));
        w.WriteLine("Layer 0 : " + Path.GetFullPath(layer0Path));
        w.Flush();

        // ファイルがあるかより先に調べる。検査が、本物のフォルダの中の存在しない名前を渡して断るかを試せる
        var hasWriterLock = writerLock is not null;
        var hasScanLock = scanLock is not null;
        if (hasWriterLock != hasScanLock)
        {
            Console.Error.WriteLine("--writer-lock と --scan-lock は両方そろえて指してください"
                                    + "（片方だけだと、もう片方が本物のロックになります）。");
            return 1;
        }
        if (hasWriterLock && RealDbGuard.InMainDbDir(dbPath))
        {
            Console.Error.WriteLine(
                "別名のロック（＝検査の走り方）で、本物の本体DBのフォルダは指せません: " + dbPath);
            return 1;
        }
        if (!File.Exists(dbPath))
        {
            Console.Error.WriteLine("本体DBがありません: " + dbPath);
            return 2;
        }
        if (checkOnly)
        {
            var rc = Layer1Build.RunCheck(w, dbPath, onlySession, rebuildAll);
            w.Flush();
            return rc;
        }

        void Log(string m) { w.WriteLine(m); w.Flush(); }

        // 検査用の名前に本物のロックの名前を渡すと例外になる。Program.csが理由を出して終了コード1で終わる
        var ledger = hasWriterLock
            ? ScanLedger.OpenWithSpareLocks(dbPath, writerLock!, scanLock!, Log)
            : ScanLedger.Open(dbPath, Log);
        if (ledger is null)
        {
            Console.Error.WriteLine("排他のロックを取れませんでした（監視・走査と同時には走れません）。監視か走査を止めてから実行してください。");
            return 1;
        }
        using (ledger)
        {
            Layer1Build.Run(ledger, layer0Path, onlySession, rebuildAll, Log);
        }
        w.Flush();
        return 0;
    }

}
