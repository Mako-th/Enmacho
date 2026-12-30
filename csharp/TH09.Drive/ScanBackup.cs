using System.Globalization;
using System.Runtime.Versioning;
using TH09.Record;

using IOPath = System.IO.Path;
using static TH09.Drive.DriveText;

namespace TH09.Drive;

/// <summary>バックアップするもの1種類（Layer 0・本体DB・リプレイのどれか）。</summary>
/// <param name="Label">表示する名前。</param>
/// <param name="Base">元のファイルに共通のフォルダ。バックアップの中ではこのフォルダからの相対パスで置く。空 = ファイルがないか、ドライブが分かれている。</param>
/// <param name="Destination">コピー先のフォルダ。</param>
/// <param name="Files">コピーするファイル。実在するものだけ。</param>
/// <param name="Bytes">大きさの合計。</param>
public sealed record BackupSource(string Label, string Base, string Destination,
                                  IReadOnlyList<string> Files, long Bytes);

/// <summary>消す候補のバックアップ1つ。利用者が消すかを判断できるように、大きさと本数も表示する。</summary>
public sealed record BackupRemoval(string Path, long Bytes, int Files);

/// <summary>バックアップの予定。実行する前に表示する（<see cref="ScanBackup.Describe"/>）。</summary>
/// <param name="Root">今回のバックアップを入れるフォルダ。</param>
/// <param name="FreeBytes">置き先のドライブの空き。負なら分からない。</param>
/// <param name="Removing">完成している前のバックアップ（<see cref="ScanBackup.IsOwnBackup"/>）。消すのは<paramref name="RemovalConfirmed"/>が真のときと、空きが足りず<paramref name="DropFirst"/>で先に消すとき。</param>
/// <param name="Kept">置き先かLayer 0の隣にあるが消さないものと、その説明。</param>
/// <param name="Destination">いまのLayer 0のパス。</param>
/// <param name="RemovalConfirmed">前のバックアップを消すか。</param>
/// <param name="Stale">途中で止まって未完成のまま残ったバックアップ（<see cref="ScanBackup.IsStaleBackup"/>）。</param>
/// <param name="RemovalForced">利用者が<see cref="ScanBackup.DropOldBackupsFlag"/>を付けたか。真なら新しいバックアップが極端に小さくても前のものを消す。</param>
/// <param name="DropFirst">空きが足りなければ前のバックアップを先に消してよいか（<see cref="ScanBackup.DropOldBackupsFirstFlag"/>）。新しいバックアップが極端に小さければ真でも消さない。</param>
public sealed record BackupPlan(string Root, IReadOnlyList<BackupSource> Sources, long Bytes,
                                long FreeBytes, IReadOnlyList<BackupRemoval> Removing,
                                IReadOnlyList<string> Kept,
                                string Destination, bool DestinationExists,
                                bool RemovalConfirmed,
                                IReadOnlyList<BackupRemoval> Stale, bool RemovalForced,
                                bool DropFirst = false)
{
    /// <summary>前のバックアップの大きさの合計。</summary>
    public long RemovingBytes => Removing.Sum(r => r.Bytes);

    /// <summary>未完成のバックアップの大きさの合計。</summary>
    public long StaleBytes => Stale.Sum(r => r.Bytes);
}

/// <summary>走査の前にLayer 0・本体DB・リプレイのバックアップを取る。</summary>
/// <remarks>
/// 1. WALにだけある内容を.dbのファイルに移す（<see cref="RecordDb.Checkpoint"/>）。バックアップと大きさを比べやすくするため。できなくても続ける。2がWALの内容も含めてコピーするので欠けない
/// 2. コピーする。DBはSQLiteのbackup APIを使う
/// 3. 目印のファイル（<see cref="ManifestName"/>）を書く。最後に書くので途中で止まったバックアップには目印がない
/// 4. 指定があれば前のバックアップを消す。走査では設定の<c>backup_keep_one</c>がオン（既定）なら消す
/// 前のものを先に消すとコピーに失敗したときに戻せるものがなくなる。順番を逆にするのは空きが足りず利用者が選んだとき（<see cref="DropOldBackupsFirstFlag"/>）だけ。
/// 消すのは<see cref="IsOwnBackup"/>か<see cref="IsStaleBackup"/>が真のフォルダだけ。Layer 0の隣に手で置いたバックアップは検査が使うことがあるので表示するだけで消さない（<see cref="Sweep"/>）。
/// </remarks>
[SupportedOSPlatform("windows")]
public static class ScanBackup
{
    /// <summary>Layer 0の表示名。<see cref="Run"/>はこの名前でDBとリプレイを区別する。</summary>
    public const string Layer0Label = "Layer 0";

    /// <summary>本体DBの表示名。<see cref="Run"/>はこの名前でDBとリプレイを区別する。</summary>
    public const string MainDbLabel = "本体DB";

    /// <summary>バックアップのフォルダ名の先頭。</summary>
    public const string Prefix = BackupLayout.Prefix;

    /// <summary>バックアップのフォルダ名に付ける日時の形。</summary>
    public const string StampFormat = BackupLayout.StampFormat;

    /// <summary>バックアップの最後に書く目印のファイル。目印のないバックアップは未完成として扱う。</summary>
    public const string ManifestName = BackupLayout.ManifestName;

    /// <summary>バックアップの中でLayer 0を入れるフォルダ。</summary>
    public const string Layer0Dir = "layer0";

    /// <summary>バックアップの中で本体DBを入れるフォルダ。</summary>
    public const string MainDir = "main";

    /// <summary>バックアップの中でリプレイを入れるフォルダ。</summary>
    public const string ReplayDir = "replay";

    /// <summary>前のバックアップを消すオプション。設定で消すときと違い、新しいバックアップが極端に小さくても消す。</summary>
    /// <remarks><see cref="Layer0Swap.DropOldFlag"/>（--drop-old-layer0）とは別のオプション。--drop-old-layer0は入れ替えた後の古いLayer 0を消す。</remarks>
    public const string DropOldBackupsFlag = "--drop-old-backups";

    /// <summary>前のバックアップを消さなかったときに出す行。消す指定がなかった回に使う。</summary>
    public const string RemovalNotConfirmed =
        "旧バックアップは消していません（消してよいなら " + DropOldBackupsFlag + " を付けてください）";

    /// <summary>未完成のバックアップを消さなかったときに出す行。消す指定がなかった回に使う。</summary>
    public const string StaleNotConfirmed =
        "バックアップと見做さないもの（未完成）も消していません";

    /// <summary>新しいバックアップが極端に小さいので前のバックアップを消さなかったときに出す行。</summary>
    /// <remarks>空になったLayer 0をバックアップした回に、中身のある前のバックアップを設定だけで消してしまうのを防ぐ。</remarks>
    public const string ShrinkKeep =
        "いま取ったバックアップの方が極端に小さいので、旧バックアップは消していません"
        + "（本当に消してよいなら " + DropOldBackupsFlag + " を付けてください）";

    /// <summary>新しいバックアップの大きさが、消す候補の合計のこの割合より小さければ極端に小さいとみなす。</summary>
    /// <remarks>このツールで決めた値。</remarks>
    public const double ShrinkWarnRatio = 0.5;

    /// <summary>前のバックアップを消さないオプション。設定の<c>backup_keep_one</c>がオンでも、その回だけ消さない。</summary>
    public const string KeepOldBackupsFlag = "--keep-old-backups";

    /// <summary>空きが足りないときに前のバックアップを消してから新しいバックアップを取るオプション。アプリ本体の確認画面で利用者が「はい」を選ぶと付く。</summary>
    /// <remarks>
    /// 普段は新しいバックアップを取ってから前のものを消すので2つ分の空きが要る。
    /// 先に消すには条件が2つある。消せば空きが足りることと、新しいバックアップが極端に小さくないこと。満たさなければオプションがないときと同じエラーで止まる。
    /// </remarks>
    public const string DropOldBackupsFirstFlag = "--drop-old-backups-first";

    /// <summary>前のバックアップを先に消すときに出す行。</summary>
    public const string DroppedFirstNote =
        "空きが足りないので、旧バックアップを先に消してからバックアップを取ります（" + DropOldBackupsFirstFlag + "）";

    /// <summary>オプションが付いていても先に消さないときに出す行の先頭。後ろに理由が続く。</summary>
    public const string DropFirstRefused = "旧バックアップは先に消しません（" + DropOldBackupsFirstFlag + "）: ";

    /// <summary>目印のないバックアップを消してよいと判断するまでの、最後に書かれてからの時間（分）。</summary>
    /// <remarks>取っている最中のバックアップにもまだ目印がない。別の走査が取っている最中のものを消さないように待つ。</remarks>
    public const int StaleGraceMinutes = BackupLayout.StaleGraceMinutes;

    /// <summary>途中で止まって未完成のまま残ったバックアップか。</summary>
    /// <remarks>場所と名前の条件は<see cref="IsOwnBackup"/>と同じで、目印がなく、<see cref="StaleGraceMinutes"/>分の間どのファイルも書かれていないもの。</remarks>
    public static bool IsStaleBackup(string root, string path, DateTime now)
        => BackupLayout.IsStaleBackup(root, path, now);

    /// <summary>バックアップする元のファイルが、いまはもうないか。</summary>
    /// <remarks>登録済みのリプレイは予定を作ってからコピーや完成の確認をするまでの間に消えることがある。1本なくなってもバックアップ全体を失敗にしないために使う。<see cref="Layer0Swap.BackupIncomplete"/>も同じ判定を使う。</remarks>
    public static bool SourceGone(string path) => !File.Exists(path);

    /// <summary>予定を作るときの指定。</summary>
    /// <param name="Paths">バックアップする元と置き先を決める。<c>null</c>なら<c>Paths.Default</c>。</param>
    /// <param name="ReplayFiles">バックアップするリプレイのパス（<c>Repository.CurrentReplayFiles</c>の結果）。<c>null</c>ならリプレイは取らない。保存先が複数のフォルダに分かれるのでフォルダではなくファイルで渡す。</param>
    /// <param name="Now">フォルダ名に使う時刻。<c>null</c>なら現在時刻。</param>
    /// <param name="DropOldBackups">前のバックアップを消すか。</param>
    /// <param name="RemovalForced"><see cref="BackupPlan.RemovalForced"/>に入れる値。</param>
    /// <param name="DropOldBackupsFirst"><see cref="BackupPlan.DropFirst"/>に入れる値。</param>
    public sealed record Options(Paths? Paths = null, IReadOnlyList<string>? ReplayFiles = null,
                                 DateTime? Now = null, bool DropOldBackups = false,
                                 bool RemovalForced = false, bool DropOldBackupsFirst = false);

    /// <summary>バックアップの予定を作る。ファイルは何も変えない。</summary>
    public static BackupPlan Plan(Options o)
    {
        ArgumentNullException.ThrowIfNull(o);
        var paths = o.Paths ?? TH09.Settings.Paths.Default;
        var root = paths.BackupRoot;
        var stamp = (o.Now ?? DateTime.Now).ToString(StampFormat, CultureInfo.InvariantCulture);
        var here = IOPath.Combine(root, Prefix + stamp);

        var sources = new List<BackupSource>
        {
            One(Layer0Label, paths.Layer0Db, IOPath.Combine(here, Layer0Dir)),
            One(MainDbLabel, paths.MainDb, IOPath.Combine(here, MainDir)),
            Many("リプレイ", o.ReplayFiles ?? [], IOPath.Combine(here, ReplayDir)),
        };
        var (removing, stale, kept) = Sweep(root, here, paths.Layer0Db, o.Now ?? DateTime.Now);
        return new BackupPlan(here, sources, sources.Sum(s => s.Bytes), FreeBytes(root),
                              removing, kept,
                              paths.Layer0Db, File.Exists(paths.Layer0Db),
                              o.DropOldBackups, stale, o.RemovalForced, o.DropOldBackupsFirst);
    }

    /// <summary>何をどこへバックアップし、何を消すかを出す。消すと戻せないので実行の前に必ず出す。</summary>
    public static void Describe(TextWriter w, BackupPlan plan)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(plan);
        var rule = new string('=', ScanTargets.RuleWidth);
        w.Write(rule + "\n");
        w.Write("バックアップを取ります: " + plan.Root + "\n");
        foreach (var s in plan.Sources)
        {
            w.Write("  " + s.Label + ": " + (s.Base.Length == 0 ? "（無し）" : s.Base)
                    + " → " + s.Destination
                    + "（" + Num(s.Files.Count) + "本 / " + Size(s.Bytes) + "）\n");
        }
        w.Write("合計" + Size(plan.Bytes) + " ／ 空き"
                + (plan.FreeBytes < 0 ? "不明" : Size(plan.FreeBytes)) + "\n");
        // 消す候補があっても消すとは限らないので消すかどうかも出す
        w.Write("旧バックアップ: " + Num(plan.Removing.Count) + "件"
                + (plan.Removing.Count == 0 ? "（無し）" : "（合計" + Size(plan.RemovingBytes) + "）")
                + " ／ " + (plan.RemovalConfirmed
                            ? "消します（" + DropOldBackupsFlag + "）"
                            : "残します") + "\n");
        foreach (var r in plan.Removing)
        {
            w.Write("  " + (plan.RemovalConfirmed ? "消す" : "残す") + ": " + r.Path
                    + "（" + Num(r.Files) + "本 / " + Size(r.Bytes) + "）\n");
        }
        // 未完成のバックアップは復元に使えないので分けて出す。下の大きさの比較にも入れない
        w.Write("バックアップと見做さないもの（未完成 ／ " + StaleGraceMinutes + "分以上そのまま）: "
                + Num(plan.Stale.Count) + "件"
                + (plan.Stale.Count == 0 ? "（無し）" : "（合計" + Size(plan.StaleBytes) + "）")
                + (plan.Stale.Count == 0 ? "" : " ／ " + (plan.RemovalConfirmed
                                                         ? "消します" : "残します"))
                + "\n");
        foreach (var r in plan.Stale)
        {
            w.Write("  " + (plan.RemovalConfirmed ? "消す" : "残す") + ": " + r.Path
                    + "（" + Num(r.Files) + "本 / " + Size(r.Bytes) + " ／ 目印なし）\n");
        }
        // 新しいバックアップが極端に小さければ取る前に警告する
        if (Shrinking(plan.Bytes, plan.RemovingBytes))
            w.Write(ShrinkWarning(plan.Bytes, plan.RemovingBytes) + "\n");
        w.Write("消さないもの: " + Num(plan.Kept.Count) + "件"
                + (plan.Kept.Count == 0 ? "（無し）" : "") + "\n");
        foreach (var line in plan.Kept) w.Write("  残す: " + line + "\n");
        // 走査のしかたはここでは分からないので入れ替える場合と直接書き足す場合の両方を書く
        w.Write("いま生きているLayer 0: " + plan.Destination
                + (plan.DestinationExists
                   ? "（あります ——空にする走り方は隣に作成して最後に入れ替え ／ "
                     + "追記の走り方（新規のみ・上書き）はここへ直接書き足します）"
                   : "（ありません ——最初の走査です）") + "\n");
        w.Write(rule + "\n");
    }

    /// <summary>予定どおりにバックアップを取り、その後で前のバックアップを消す。</summary>
    /// <returns>実行した予定。前のものを先に消した回は<see cref="BackupPlan.Removing"/>と<see cref="BackupPlan.Stale"/>が空になる。</returns>
    /// <exception cref="ScanSetupFailed">空きが足りないか、消す候補が<see cref="IsOwnBackup"/>の条件を満たさなくなった。</exception>
    /// <param name="measureFree">前のバックアップを先に消した後で空きを測る関数。引数は置き先のフォルダ。<c>null</c>なら実際のディスクを測る。</param>
    public static BackupPlan Run(TextWriter w, BackupPlan plan, Func<string, long>? measureFree = null)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(plan);
        Describe(w, plan);
        if (plan.FreeBytes >= 0 && plan.FreeBytes < plan.Bytes)
        {
            // 前のバックアップと未完成のものを先に消せば足りるか調べる。
            // 新しいバックアップが極端に小さいときは先に消さない。消すと中身のあるバックアップが1つもなくなる
            var reclaim = plan.RemovingBytes + plan.StaleBytes;
            var fitsAfterDrop = plan.FreeBytes + reclaim >= plan.Bytes;
            var shrinking = Shrinking(plan.Bytes, plan.RemovingBytes);
            if (!plan.DropFirst)
            {
                // アプリ本体はこの行を読んで先に消すかの確認画面を出す。「はい」を選んでも始められないときは出さない
                if (fitsAfterDrop && !shrinking)
                {
                    w.Write(ScanProgressLines.BackupDropFirstOfferLine(
                                Size(plan.Bytes), Size(plan.FreeBytes),
                                plan.Removing.Count + plan.Stale.Count, Size(reclaim)) + Lf);
                }
                throw SpaceShort(plan.Bytes, plan.FreeBytes);
            }
            // オプションがあっても条件がそろわなければ理由を出して止まる
            if (!fitsAfterDrop || shrinking)
            {
                w.Write(DropFirstRefused
                        + (shrinking ? "いま取るバックアップの方が極端に小さいため"
                                     : "先に消しても空きが足りないため") + Lf);
                throw SpaceShort(plan.Bytes, plan.FreeBytes);
            }
            w.Write(DroppedFirstNote + Lf);
            var dropRoot = IOPath.GetDirectoryName(plan.Root)!;
            DropStale(w, dropRoot);
            DropRemoving(w, plan, dropRoot);
            // 消したものを予定から外す。残すと下でもう一度消そうとしてエラーになる
            plan = plan with { Removing = [], Stale = [] };
            var free = (measureFree ?? FreeBytes)(dropRoot);
            if (free >= 0 && free < plan.Bytes) throw SpaceShort(plan.Bytes, free);
        }

        // WALの内容を.dbのファイルに移す。できなくてもバックアップは続け、結果を1行出す。
        // SQLiteではないファイルとWALを使っていないDBには何もしない
        foreach (var s in plan.Sources)
        {
            if (s.Label != Layer0Label && s.Label != MainDbLabel) continue;
            foreach (var file in s.Files)
                w.Write(RecordDb.Checkpoint(file).Describe(s.Label) + Lf);
        }

        // コピーする
        Directory.CreateDirectory(plan.Root);
        var copied = 0;
        var missing = 0;
        foreach (var s in plan.Sources)
        {
            foreach (var file in s.Files)
            {
                // 予定を作った後になくなったファイルは飛ばし、本数を下で出す
                if (SourceGone(file)) { missing++; continue; }
                var how = CopyOne(file, CopyPathOf(s, file));
                copied++;
                // リプレイは本数が多いのでコピーの方法を出すのはDBだけにする
                if (s.Label == Layer0Label || s.Label == MainDbLabel)
                    w.Write("[copy] " + s.Label + ": " + how + Lf);
            }
        }
        if (missing > 0)
            w.Write("実体が無いので飛ばしました: " + Num(missing) + "本" + Lf);
        // 目印を書く。これで完成したバックアップになる
        var manifest = new List<string>
        {
            "tool=th09_drive --scan --backup",
            "at=" + DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
        };
        manifest.AddRange(plan.Sources.Select(
            s => "source=" + s.Label + "\t" + s.Base + "\t" + Num(s.Files.Count)
                 + "\t" + Num(s.Bytes)));
        File.WriteAllLines(IOPath.Combine(plan.Root, ManifestName), manifest);
        // 予定の大きさではなく、できたファイルの大きさを出す
        var taken = TakenBytes(plan.Root);
        w.Write("バックアップを取りました: " + plan.Root
                + "（" + Num(copied) + "本 / " + Size(taken) + "）\n");

        // 前のバックアップを消す
        if (Shrinking(taken, plan.RemovingBytes))
            w.Write(ShrinkWarning(taken, plan.RemovingBytes) + "\n");
        if (!plan.RemovalConfirmed)
        {
            // 消さなかったことを利用者に知らせる
            if (plan.Removing.Count > 0)
            {
                w.Write(RemovalNotConfirmed + ": " + Num(plan.Removing.Count) + "件 / "
                        + Size(plan.RemovingBytes) + "\n");
            }
            if (plan.Stale.Count > 0)
            {
                w.Write(StaleNotConfirmed + ": " + Num(plan.Stale.Count) + "件 / "
                        + Size(plan.StaleBytes) + "\n");
            }
            return plan;
        }
        // 消す前に新しいバックアップが完成しているか確認する
        if (Layer0Swap.BackupIncomplete(plan) is { } why)
        {
            w.Write("新しいバックアップが完成していないので、旧バックアップは消しません（" + why + "）" + Lf);
            return plan;
        }
        var root = IOPath.GetDirectoryName(plan.Root)!;
        // 未完成のものは復元に使えないので新しいバックアップの大きさに関係なく消す
        DropStale(w, root);
        // 新しいバックアップが極端に小さければ設定だけでは消さない。利用者がオプションを付けた回だけ消す
        if (Shrinking(taken, plan.RemovingBytes) && !plan.RemovalForced && plan.Removing.Count > 0)
        {
            w.Write(ShrinkKeep + ": " + Num(plan.Removing.Count) + "件 / "
                    + Size(plan.RemovingBytes) + "\n");
            return plan;
        }
        DropRemoving(w, plan, root);
        return plan;
    }

    private static ScanSetupFailed SpaceShort(long need, long free) =>
        new("エラー: バックアップの置き先に空きが足りません（要" + Size(need) + " / 空き" + Size(free) + "）。");

    /// <summary>未完成のバックアップを消す。</summary>
    private static void DropStale(TextWriter w, string root) =>
        BackupLayout.TidyStale(
            root, DateTime.Now,
            f => w.Write("未完成のバックアップを消しました: " + f.Path
                         + "（" + Num(f.Files) + "本 / " + Size(f.Bytes) + " ／ 目印なし）" + Lf),
            why => w.Write("警告: " + why + Lf));

    /// <summary>完成している前のバックアップを消す。</summary>
    /// <exception cref="ScanSetupFailed">予定を作った後に<see cref="IsOwnBackup"/>の条件を満たさなくなったものがある。</exception>
    private static void DropRemoving(TextWriter w, BackupPlan plan, string root)
    {
        foreach (var r in plan.Removing)
        {
            // 消すと戻せないので直前にもう一度条件を調べる
            if (!IsOwnBackup(root, r.Path) || SamePath(r.Path, plan.Root))
            {
                throw new ScanSetupFailed(
                    "エラー: 消してよいと名指しできないものが予定に入っています: " + r.Path);
            }
            BackupLayout.DeleteFolder(r.Path);
            w.Write("旧バックアップを消しました: " + r.Path + "（" + Size(r.Bytes) + "）\n");
        }
    }

    /// <summary>走査の前に取った、完成しているバックアップか。</summary>
    /// <remarks>
    /// 次の3つを全部満たすフォルダだけを真にする。手で置いたバックアップを消さないため。
    /// 1. バックアップの置き先（<c>Paths.BackupRoot</c>）の直下にある
    /// 2. 名前が<see cref="Prefix"/>と<see cref="StampFormat"/>の日時だけでできている
    /// 3. 目印のファイル（<see cref="ManifestName"/>）がある
    /// </remarks>
    public static bool IsOwnBackup(string root, string path)
        => BackupLayout.IsOwnBackup(root, path);

    /// <summary>いまのLayer 0と同じ大きさのコピーが入っている、いちばん新しい完成したバックアップ。なければ<c>null</c>。</summary>
    /// <remarks>Layer 0に印を押す前に戻せるバックアップがあるか調べるために使う（<see cref="Layer0StampCommand"/>）。</remarks>
    public static string? LatestBackupOf(string root, string layer0Db)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(layer0Db);
        if (!Directory.Exists(root) || !File.Exists(layer0Db)) return null;
        // WALに内容が残っているとバックアップは元の.dbのファイルより大きくなる。そのためファイルの大きさではなくpage_count × page_sizeで比べる
        var want = RecordDb.DatabaseBytes(layer0Db);
        var name = IOPath.GetFileName(layer0Db);
        string? best = null;
        foreach (var entry in Ordered(Directory.EnumerateFileSystemEntries(root)))
        {
            if (!IsOwnBackup(root, entry)) continue;
            var copy = IOPath.Combine(entry, Layer0Dir, name);
            if (!File.Exists(copy) || new FileInfo(copy).Length != want) continue;
            // 名前は日時の順に並ぶので最後に見つかったものがいちばん新しい
            best = entry;
        }
        return best;
    }

    // 内部の処理

    /// <summary>置き先とLayer 0の隣にあるものを、完成している前のバックアップ・未完成のバックアップ・消さないものに分ける。</summary>
    /// <remarks>Layer 0の隣は利用者が前のバックアップを置いたと思いやすい場所なので消さないことを表示するために調べる。</remarks>
    private static (IReadOnlyList<BackupRemoval> Removing, IReadOnlyList<BackupRemoval> Stale,
                    IReadOnlyList<string> Kept) Sweep(
        string root, string here, string layer0Db, DateTime now)
    {
        var removing = new List<BackupRemoval>();
        var stale = new List<BackupRemoval>();
        var kept = new List<string>();
        if (Directory.Exists(root))
        {
            foreach (var entry in Ordered(Directory.EnumerateFileSystemEntries(root)))
            {
                if (SamePath(entry, here)) continue;                 // 今回のバックアップ
                if (IsOwnBackup(root, entry)) removing.Add(Weigh(entry));
                // 目印がなくても最近書かれたものは取っている最中かもしれないので消さない（keptに入る）
                else if (IsStaleBackup(root, entry, now)) stale.Add(Weigh(entry));
                else if (BackupLayout.Shaped(root, entry))
                    kept.Add(entry + "（作っている途中かもしれない未完成のバックアップです）");
                else kept.Add(entry + "（このツールが作ったバックアップではありません）");
            }
        }
        var dir = IOPath.GetDirectoryName(IOPath.GetFullPath(layer0Db));
        var stem = IOPath.GetFileNameWithoutExtension(layer0Db);
        if (dir is not null && Directory.Exists(dir))
        {
            foreach (var file in Ordered(Directory.EnumerateFiles(dir)))
            {
                if (SamePath(file, layer0Db)) continue;
                var name = IOPath.GetFileName(file);
                if (!name.StartsWith(stem, StringComparison.OrdinalIgnoreCase)) continue;
                // SQLiteの付随ファイル
                if (name.EndsWith("-wal", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith("-shm", StringComparison.OrdinalIgnoreCase)) continue;
                kept.Add(file + Label(name));
            }
        }
        return (removing, stale, kept);
    }

    /// <summary>Layer 0の隣にあるファイルの説明。このツールが作ったものと利用者が置いたものを区別する。</summary>
    private static string Label(string name)
    {
        if (name.Contains(Layer0Swap.RetiredMark, StringComparison.OrdinalIgnoreCase))
            return "（このツールが退けた古いLayer 0。消していません）";
        if (name.Contains(Layer0Swap.ScanningMark, StringComparison.OrdinalIgnoreCase))
            return "（入れ替えに至らなかった走査のLayer 0。中身は人が見て決められます）";
        return "（Layer 0の隣の旧バックアップ。検査が読んでいるものが混ざっています）";
    }

    /// <summary>フォルダの中のファイルの本数と大きさの合計。読めなければどちらも0。</summary>
    private static BackupRemoval Weigh(string path)
    {
        try
        {
            var files = Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).ToList();
            return new BackupRemoval(path, files.Sum(f => new FileInfo(f).Length), files.Count);
        }
        catch (Exception)      // 権限がないか、途中で消えた
        {
            return new BackupRemoval(path, 0L, 0);
        }
    }

    private static long TakenBytes(string root) => Weigh(root).Bytes;

    /// <summary>新しいバックアップが、消す候補の合計と比べて極端に小さいか（<see cref="ShrinkWarnRatio"/>）。候補がなければ偽。</summary>
    public static bool Shrinking(long taken, long removing) =>
        removing > 0 && taken < removing * ShrinkWarnRatio;

    /// <summary>新しいバックアップが極端に小さいことを警告する行。</summary>
    public static string ShrinkWarning(long taken, long removing) =>
        "注意: いま取ったバックアップ（" + Size(taken) + "）は、消そうとしている旧バックアップ（"
        + Size(removing) + "）より小さいです。"
        + "走査が空振りしていると、中身のあるバックアップを中身の無いバックアップで置き換えることになります。";

    /// <summary>ファイル1つを<see cref="BackupSource"/>にする。</summary>
    private static BackupSource One(string label, string source, string destination)
    {
        var exists = File.Exists(source);
        return new BackupSource(
            label, exists ? IOPath.GetDirectoryName(IOPath.GetFullPath(source)) ?? "" : "",
            destination, exists ? [source] : [],
            exists ? new FileInfo(source).Length : 0L);
    }

    /// <summary>別々のフォルダにあるファイルを1つの<see cref="BackupSource"/>にまとめる。</summary>
    /// <remarks>共通のフォルダからの相対パスで置くので別々のフォルダに同じ名前のリプレイがあっても重ならない。</remarks>
    private static BackupSource Many(string label, IReadOnlyList<string> files, string destination)
    {
        var live = Ordered(files.Where(File.Exists).Select(IOPath.GetFullPath));
        return new BackupSource(label, CommonBase(live), destination, live,
                                live.Sum(f => new FileInfo(f).Length));
    }

    /// <summary>全部のファイルが入る、いちばん深いフォルダ。ファイルがないか、ドライブが分かれていれば空。</summary>
    /// <remarks>共通の部分がドライブだけなら<c>C:\</c>を返す。<c>C:</c>はWindowsでは「Cドライブの今のフォルダ」を指すので<see cref="CopyPathOf"/>の相対パスがバックアップの外を指してしまう。</remarks>
    internal static string CommonBase(IReadOnlyList<string> files)
    {
        if (files.Count == 0) return "";
        var parts = IOPath.GetDirectoryName(files[0])!.Split(IOPath.DirectorySeparatorChar);
        foreach (var file in files)
        {
            var other = IOPath.GetDirectoryName(file)!.Split(IOPath.DirectorySeparatorChar);
            var n = 0;
            while (n < parts.Length && n < other.Length
                   && string.Equals(parts[n], other[n], StringComparison.OrdinalIgnoreCase)) n++;
            parts = parts[..n];
        }
        var common = string.Join(IOPath.DirectorySeparatorChar, parts);
        var root = IOPath.GetPathRoot(files[0]) ?? "";
        if (common.Length >= root.Length) return common;
        // 共通の部分がドライブだけか（C:）、ドライブが違う（C:\ とD:\）
        return files.All(f => string.Equals(IOPath.GetPathRoot(f), root, StringComparison.OrdinalIgnoreCase))
            ? root
            : "";
    }

    /// <summary>ファイルのバックアップ先のパス。</summary>
    /// <remarks>共通のフォルダがなければドライブ名をフォルダにする（<c>D:\x\a.rpy</c> → <c>D\x\a.rpy</c>）。<see cref="Layer0Swap.BackupIncomplete"/>もこの関数でコピーを探す。</remarks>
    /// <exception cref="InvalidOperationException">バックアップの外を指した。そのままコピーすると気付けないので止める。</exception>
    public static string CopyPathOf(BackupSource source, string file)
    {
        ArgumentNullException.ThrowIfNull(source);
        var rel = source.Base.Length == 0
            ? file.Replace(":", "", StringComparison.Ordinal).TrimStart('\\', '/')
            : IOPath.GetRelativePath(source.Base, file);
        if (rel.Length == 0 || IOPath.IsPathRooted(rel) || rel == ".."
            || rel.StartsWith(".." + IOPath.DirectorySeparatorChar, StringComparison.Ordinal)
            || rel.StartsWith("../", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "バックアップの置き場がバックアップの外を指しました（元: " + file + " ／ 根: " + source.Base + "）");
        }
        return IOPath.Combine(source.Destination, rel);
    }

    /// <summary>ファイルを1つコピーする。SQLiteのDBはbackup API（<see cref="RecordDb.BackupTo"/>）、ほかは<c>File.Copy</c>を使う。</summary>
    /// <remarks>DBを<c>File.Copy</c>でコピーするとWALにだけあるコミット済みの行が欠ける。DBかどうかは名前ではなくファイルの先頭で見分ける。</remarks>
    /// <returns>使った方法の名前。ログに出す。</returns>
    private static string CopyOne(string source, string destination)
    {
        Directory.CreateDirectory(IOPath.GetDirectoryName(destination)!);
        if (RecordDb.IsSqliteFile(source))
        {
            RecordDb.BackupTo(source, destination);
            return CopiedByBackupApi;
        }
        File.Copy(source, destination, overwrite: false);
        return CopiedByFileCopy;
    }

    public const string CopiedByBackupApi = "backup API";

    public const string CopiedByFileCopy = "File.Copy";

    /// <summary>置き先のドライブの空き。分からなければ-1。</summary>
    private static long FreeBytes(string root)
    {
        try
        {
            var drive = IOPath.GetPathRoot(IOPath.GetFullPath(root));
            return string.IsNullOrEmpty(drive) ? -1L : new DriveInfo(drive).AvailableFreeSpace;
        }
        catch (Exception)      // 読めないか、権限がない
        {
            return -1L;
        }
    }

    /// <summary>表示する順番を毎回同じにするために並べ替える。</summary>
    private static List<string> Ordered(IEnumerable<string> seq) =>
        [.. seq.OrderBy(x => x, StringComparer.Ordinal)];

    private static bool SamePath(string a, string b) =>
        string.Equals(IOPath.GetFullPath(a).TrimEnd(IOPath.DirectorySeparatorChar),
                      IOPath.GetFullPath(b).TrimEnd(IOPath.DirectorySeparatorChar),
                      StringComparison.OrdinalIgnoreCase);

    /// <summary>利用者に見せる大きさの文字列。</summary>
    public static string Size(long bytes) => BackupLayout.Size(bytes);
}
