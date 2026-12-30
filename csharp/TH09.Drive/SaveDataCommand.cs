using System.Globalization;
using System.Runtime.Versioning;
using TH09.Record;

namespace TH09.Drive;

/// <summary>ゲームのセーブデータをバックアップするコマンド（<c>--backup-save-data</c>）とバックアップと比べるコマンド（<c>--compare-save-data</c>）。</summary>
/// <remarks>
/// バックアップするのはゲームのフォルダ（<see cref="Paths.ReadGameDir"/>）とその<c>VirtualStore</c>側。どちらも読むだけで、書くのは<see cref="Paths.SaveDataBackupRoot"/>の下だけ。
/// コピーと比較は<see cref="SaveDataBackup"/>が行う。走査の前後に自動で行うのは<see cref="ScanSaveData"/>。
/// 検査は<c>--game-dir</c> / <c>--virtual-store-root</c> / <c>--backup-root</c>で別の場所を使う。3つそろえないとエラーにする。指定していない分が本物の場所になってしまうため。
/// </remarks>
[SupportedOSPlatform("windows")]
public static partial class SaveDataCommand
{
    public const string BackupFlag = "--backup-save-data";

    public const string CompareFlag = "--compare-save-data";

    /// <summary>終了コード。</summary>
    /// <remarks>
    /// 0 = バックアップを取った、見積りだけを出した、または比べた
    /// 1 = 読み書きに失敗した、目録を読めない、または検査用の場所が本物の場所を指している
    /// 2 = 引数が間違っている
    /// 4 = 空きが足りないか、空きを読めないので何も作っていない
    /// </remarks>
    public const int Ok = 0, Failed = 1, BadArgs = 2, NoSpace = 4;

    public static int RunBackup(TextWriter w, string[] args)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(args);

        string? gameDirArg = null, vsRootArg = null, backupRootArg = null, freeText = null;
        var dryRun = false;
        for (var i = 0; i < args.Length; i++)
        {
            var more = i + 1 < args.Length;
            switch (args[i])
            {
                case "--game-dir" when more: gameDirArg = args[++i]; break;
                case "--virtual-store-root" when more: vsRootArg = args[++i]; break;
                case "--backup-root" when more: backupRootArg = args[++i]; break;
                case "--assume-free-bytes" when more: freeText = args[++i]; break;
                case "--dry-run": dryRun = true; break;
                default:
                    Console.Error.WriteLine("不明な引数です: " + args[i]);
                    return BadArgs;
            }
        }
        var overridden = new[] { gameDirArg, vsRootArg, backupRootArg }.Count(x => x is not null);
        if (overridden is not (0 or 3))
        {
            Console.Error.WriteLine("--game-dir / --virtual-store-root / --backup-root は3つそろえて指してください"
                                    + "（残りが本物の場所になります）。");
            return BadArgs;
        }
        long? assumedFree = null;
        if (freeText is not null)
        {
            if (!long.TryParse(freeText, NumberStyles.None, CultureInfo.InvariantCulture, out var f))
            {
                Console.Error.WriteLine("--assume-free-bytes はバイト数の整数で指してください: " + freeText);
                return BadArgs;
            }
            assumedFree = f;
        }

        var paths = Paths.Default;
        var gameDir = gameDirArg ?? paths.ReadGameDir();
        var vsRoot = vsRootArg; // nullなら本物のVirtualStoreを使う
        var backupRoot = backupRootArg ?? paths.SaveDataBackupRoot;
        if (overridden == 3)
        {
            // 検査用の場所が本物の場所を指していれば断る
            if (Paths.IsUnderDir(paths.SaveDataBackupRoot, backupRoot)
                || Paths.IsUnderDir(paths.DataRoot, backupRoot))
            {
                Console.Error.WriteLine("偽の根のはずの --backup-root が、本物のアプリのデータの置き場所の下です: " + backupRoot);
                return Failed;
            }
            if (string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(vsRootArg!)),
                              Path.TrimEndingDirectorySeparator(Paths.DefaultVirtualStoreRoot()),
                              StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("偽の根のはずの --virtual-store-root が、本物の VirtualStore です: " + vsRootArg);
                return Failed;
            }
        }

        var plan = SaveDataBackup.Plan(gameDir, vsRoot);
        // 何か書く前に場所を出す。検査はこの行で全部が検査用の場所を指しているか確認する
        w.WriteLine("置き場所 : " + Path.GetFullPath(backupRoot));
        w.WriteLine("ゲームのフォルダ : " + (gameDir is null ? "（不明）" : Path.GetFullPath(gameDir)));
        foreach (var s in plan.Sources)
            w.WriteLine("元 " + s.Section + " : " + s.Root + "（" + s.Files.Count.ToString("N0", CultureInfo.InvariantCulture)
                        + "本 / " + BackupLayout.Size(s.Files.Sum(f => f.Size)) + "）");
        if (plan.Sources.Count == 0) w.WriteLine("元 : 見つかりません");
        w.Flush();

        if (dryRun)
        {
            w.WriteLine("見積りだけです（何も書いていません）。要る空き（余裕"
                        + BackupLayout.Size(SaveDataBackup.SpaceMarginBytes) + "込み）: "
                        + BackupLayout.Size(plan.TotalBytes + SaveDataBackup.SpaceMarginBytes));
            w.Flush();
            return Ok;
        }

        var r = SaveDataBackup.Run(plan, backupRoot, DateTime.Now, assumedFree is null ? null : _ => assumedFree);
        switch (r.Outcome)
        {
            case SaveDataBackupOutcome.NotEnoughSpace:
                Console.Error.WriteLine("バックアップを取りませんでした: 空きが足りません（要" + BackupLayout.Size(r.NeededBytes)
                                        + " / 空き" + BackupLayout.Size(r.FreeBytes) + "）。");
                return NoSpace;
            case SaveDataBackupOutcome.FreeSpaceUnknown:
                Console.Error.WriteLine("バックアップを取りませんでした: 空きを読めませんでした。");
                return NoSpace;
            default:
                w.WriteLine(ScanProgressLines.SaveDataBackupLine(r.VirtualStoreFiles, r.GameDirFiles, r.Bytes, r.Folder));
                w.Flush();
                return Ok;
        }
    }

    /// <summary>指定したバックアップといまのセーブデータを比べる。</summary>
    public static int RunCompare(TextWriter w, string[] args)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(args);
        if (args.Length != 1)
        {
            Console.Error.WriteLine(CompareFlag + " はバックアップのフォルダを1つだけ取ります: " + string.Join(" ", args));
            return BadArgs;
        }
        w.WriteLine("バックアップ : " + Path.GetFullPath(args[0]));
        w.Flush();

        SaveDataComparison c;
        try
        {
            c = SaveDataBackup.Compare(args[0], SaveDataCompareReport.IsScanTemp);
        }
        catch (InvalidDataException ex)
        {
            Console.Error.WriteLine("比べられませんでした: " + ex.Message);
            return Failed;
        }
        SaveDataCompareReport.Write(w, c);
        w.Flush();
        return Ok;
    }
}
