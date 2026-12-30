using System.Text;

namespace TH09.Drive;

/// <summary>監視・Replay保存監視・走査を行うコマンドの入口。アプリ本体が子プロセスとして起動する。</summary>
/// <remarks>起動中のゲームを探して使う。ゲームの起動・終了・前面化はしない。キーを送るのは走査だけで、OSのキー入力ではなくTick Busを使う。</remarks>
public static class Program
{
    // 使い方の文には動いているexeの名前を出す。開発者版はth09_drive、配布版はEnmaCho_driveと名前が違うため
    internal static readonly string ExeName =
        Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "th09_drive";

    public static int Main(string[] args)
    {
        // cp932の端末でも日本語が文字化けしないようにする
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch (IOException) { }
        try
        {
            return Run(args);
        }
        catch (MenuMapException exc)
        {
            // 定数の表が間違っているとゲームの違う場所を読むので動かさない
            Console.Error.WriteLine("メニューのレイアウトが壊れています: " + exc.Message);
            return 1;
        }
        catch (TH09.Record.RecordSchemaException exc)
        {
            // 利用者がそのまま読む文なので型名を付けない
            Console.Error.WriteLine(exc.Message);
            return 1;
        }
        catch (Exception exc)
        {
            Console.Error.WriteLine(exc.GetType().Name + ": " + exc.Message);
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        if (args.Length == 0 || args.Contains("--help") || args.Contains("-h"))
        {
            Help();
            return args.Length == 0 ? 2 : 0;
        }
        // メニューの定数の表が正しいか調べる
        MenuMap.SelfCheck();
        // 主リングの列の表（TickBusLayout.RecordFields）が作成物と一致するか調べる。
        // 走査はこの表からLayer 0の列を作るので表から抜けた列は何も知らせずに記録されなくなる
        TH09.TickBus.TickBusLayout.SelfCheck();
        if (args[0] == MonitorCommand.Flag)
        {
            if (!OperatingSystem.IsWindows())
            {
                Console.Error.WriteLine("監視を走らせられるのはWindowsだけです。");
                return 3;
            }
            // 追加で受け付けるのはアプリ本体が渡す停止の合図（--stop-event <名前>）だけ
            string? stopEvent = args.Length == 3 && args[1] == ScanCommand.StopEventFlag ? args[2] : null;
            if (args.Length != 1 && stopEvent is null)
            {
                Console.Error.WriteLine("--monitor が受け付ける追加引数は " + ScanCommand.StopEventFlag
                                        + " <名前> だけです: " + string.Join(" ", args[1..]));
                return 2;
            }
            return RunMonitor(stopEvent);
        }
        // 引数を付けた--watchは下の「引数が多すぎます」で断る
        if (args[0] == WatchCommand.Flag && args.Length == 1)
        {
            if (!OperatingSystem.IsWindows())
            {
                Console.Error.WriteLine("リプレイ保存の見張りを走らせられるのはWindowsだけです。");
                return 3;
            }
            return RunWatch();
        }
        // 残りの引数は全部ScanCommand.Parseが読む。知らない引数はエラーになる
        if (args[0] == ScanCommand.Flag)
        {
            if (!OperatingSystem.IsWindows())
            {
                Console.Error.WriteLine("本体DBとreplayフォルダを触れるのはWindowsだけです。");
                return 3;
            }
            return RunScan(args[1..]);
        }
        // Layer 1（round_metrics）をLayer 0から作り直す
        if (args[0] == Layer1Command.Flag)
        {
            if (!OperatingSystem.IsWindows())
            {
                Console.Error.WriteLine("本体DBとLayer 0を触れるのはWindowsだけです。");
                return 3;
            }
            using var writer = new StreamWriter(Console.OpenStandardOutput(),
                                                new UTF8Encoding(false), 1 << 16)
            {
                // 時間がかかるので溜めずに1行ごとに出す
                AutoFlush = true,
            };
            int rc = Layer1Command.Run(writer, args[1..]);
            writer.Flush();
            return rc;
        }
        // ゲームのセーブデータのバックアップと比較
        if (args[0] == SaveDataCommand.BackupFlag || args[0] == SaveDataCommand.CompareFlag)
        {
            if (!OperatingSystem.IsWindows())
            {
                Console.Error.WriteLine("セーブデータの置き場所を引けるのはWindowsだけです。");
                return 3;
            }
            using var writer = new StreamWriter(Console.OpenStandardOutput(),
                                                new UTF8Encoding(false), 1 << 16)
            {
                AutoFlush = true,
            };
            int rc = args[0] == SaveDataCommand.BackupFlag
                ? SaveDataCommand.RunBackup(writer, args[1..])
                : SaveDataCommand.RunCompare(writer, args[1..]);
            writer.Flush();
            return rc;
        }
        if (args.Length > 1)
        {
            Console.Error.WriteLine("引数が多すぎます（このコマンドはモードを1つだけ取ります）: "
                                    + string.Join(" ", args));
            return 2;
        }

        if (args[0] == "--selftest")
        {
            Console.WriteLine("メニューのレイアウトは正当です（領域"
                              + TH09.Generated.MenuMapLayout.RegionCount + "個 / 定数"
                              + TH09.Generated.MenuMapLayout.ConstantCount + "個）。");
            return 0;
        }
        Console.Error.WriteLine("未知のモードです: " + args[0]);
        Console.Error.WriteLine("--help を見てください。");
        return 2;
    }

    /// <summary>走査のコマンドを実行する。</summary>
    /// <returns><see cref="ScanCommand.Run"/>の終了コード。引数が間違っていれば2、始められなければ1。理由は標準エラーに出す。</returns>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static int RunScan(string[] argv)
    {
        try
        {
            var args = ScanCommand.Resolve(ScanCommand.Parse(argv), null, ReplaySlots.DefaultLog);
            using var writer = new StreamWriter(Console.OpenStandardOutput(),
                                                new UTF8Encoding(false), 1 << 16)
            {
                // 溜めずに1行ごとに出す。溜めると止まっているように見え、強制終了されると理由も残らない
                AutoFlush = true,
            };
            using var awake = ScreenAwake.Hold(writer, args);
            // 停止ボタン（--stop-event）と1回目のCtrl+Cでは後始末をしてから終わる（スロットの復元・リプレイとの突き合わせ・台帳の終了・セーブデータの比較）。
            // 強制終了されるとどれも行われない
            using var stop = ScanStopSignal.Install(args);
            int rc = ScanCommand.Run(writer, args, cancel: stop.Token);
            writer.Flush();
            return rc;
        }
        catch (ScanUsageError exc)
        {
            Console.Error.WriteLine(exc.Message);
            Console.Error.WriteLine("--scan --help のつもりなら、" + ExeName + " --help を見てください。");
            return 2;
        }
        catch (ScanSetupFailed exc)
        {
            Console.Error.WriteLine(exc.Message);
            return 1;
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static int RunMonitor(string? stopEvent)
        => RunUntilCanceled(token => MonitorCommand.Run(token, Console.WriteLine), stopEvent);

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static int RunWatch()
        => RunUntilCanceled(token => WatchCommand.Run(Console.Out, token));

    /// <summary>停止の合図かCtrl+Cが来るまで<paramref name="run"/>を動かす。</summary>
    /// <remarks>どちらも渡したトークンを取り消す。監視は強制終了されると開いているマッチを閉じられないので合図で止める。</remarks>
    /// <param name="stopEvent">停止の合図に使う名前付きイベントの名前。<c>null</c>ならCtrl+Cだけで止める。イベントを開けなければ始めずに1を返す。止める方法がないまま動かさないため。</param>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static int RunUntilCanceled(Func<CancellationToken, int> run, string? stopEvent = null)
    {
        using var cancel = new CancellationTokenSource();
        void Cancel()
        {
            // 終わる直前に合図が来るともう破棄されている
            try { cancel.Cancel(); }
            catch (ObjectDisposedException) { }
        }
        EventWaitHandle? signal = null;
        RegisteredWaitHandle? registration = null;
        if (stopEvent is not null)
        {
            try
            {
                signal = EventWaitHandle.OpenExisting(stopEvent);
            }
            catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or ArgumentException
                                           or UnauthorizedAccessException or IOException)
            {
                Console.Error.WriteLine("エラー: 停止の合図を開けません（" + ScanCommand.StopEventFlag + " " + stopEvent
                                        + "）。起動し直してください（詳細: " + ex.Message + "）");
                return 1;
            }
            registration = ThreadPool.RegisterWaitForSingleObject(
                signal, (_, _) => Cancel(), null, Timeout.Infinite, executeOnlyOnce: true);
        }
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = true;
            Cancel();
        };
        Console.CancelKeyPress += onCancel;
        try
        {
            return run(cancel.Token);
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
            registration?.Unregister(null);
            signal?.Dispose();
        }
    }

    private static void Help()
    {
        Console.WriteLine($"""
{ExeName} — 通常監視・リプレイ保存監視・走査

  --monitor [--stop-event 名前]
                      通常のプレイ記録を監視する（Ctrl+Cか、アプリ本体が渡す合図で停止。開いているマッチを閉じてから終わる）
  --watch             リプレイ保存を監視する（Ctrl+Cで停止。既存分の登録は--scan --run import-only）
  --selftest          定数テーブルの自己検査だけを走らせる（基準側の自己検査と同じ）
  --scan [引数…]      走査そのもの（--list / --dry-run / --restore-slots / --verify / --backup ほか）
                      引数の一覧は{ExeName} --scan（引数なし）で出ます
  --build-layer1 [--db <本体DB>] [--layer0 <Layer0>] [--check] [--all] [--session N]
                      [--writer-lock <名前> --scan-lock <名前>]
                      Layer 1（round_metrics）をLayer 0から作って本体DBへ書きます。
                      中身はTH09.Record.Layer1Buildを呼ぶだけです（th09_record --build-layer1 と同じ文字）。
                      --db / --layer0 を省くと本物の場所です。--checkは1バイトも書かずに数えるだけです。
                      --writer-lock / --scan-lock は検査用（本物の名前は受け付けません）。
  --backup-save-data [--dry-run]
                      ゲームのセーブデータ（VirtualStore側は丸ごと、ゲームのフォルダ側はセーブデータの名前だけ）を
                      <置き場所>\backup\YYYYMMDD\ へコピーし、各ファイルの大きさとSHA-256を目録に残します。
                      --dry-run は行き先と見積りだけです。--game-dir / --virtual-store-root / --backup-root
                      （3つそろえて）と --assume-free-bytes <n> は検査用です
  --compare-save-data <バックアップのフォルダ>
                      取ったときの目録と今の中身を比べ、変更・追加・削除を出します
""");
        Console.WriteLine("""

th09.exeを起動・終了・前面化せず、OSのキーボード・マウス入力も使いません。
--monitor と捕捉を伴う --scan は既存のゲームを探して読みます。
走査のメニュー入力はTick Bus経由だけです。
""");
    }
}
