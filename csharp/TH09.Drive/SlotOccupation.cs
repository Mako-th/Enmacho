using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static TH09.Drive.DriveText;

namespace TH09.Drive;

/// <summary>前回の走査が途中で終わった証拠。スロットに残っていた残骸1件ぶん。</summary>
/// <param name="SlotFile">残骸があったスロットのファイル名（例: th9_25.rpy）。再生中のリプレイのファイル名と比べて走査が置いたリプレイかを判断する。</param>
/// <param name="Why">残骸の状態を説明する文。ログに出す。</param>
public sealed record LeftoverEvidence(string SlotFile, string Why);

/// <summary>残骸の回収1回ぶんの件数。</summary>
/// <param name="FromBackup">退避していたリプレイを元の名前に戻した件数。</param>
/// <param name="FromMarker">走査の前は空だったスロットを空に戻した件数。</param>
/// <param name="SkippedAlive">別のプロセスが使用中なので触らなかった件数。</param>
/// <param name="SkippedUnknown">占有マーカーの内容から状態を判断できなかった件数と回収の途中で失敗した件数の合計。</param>
public readonly record struct LeftoverSweep(int FromBackup, int FromMarker,
                                            int SkippedAlive, int SkippedUnknown)
{
    /// <summary>回収した件数。</summary>
    public int Restored => FromBackup + FromMarker;
}

/// <summary>占有マーカー（th9_NN.rpy.tickscan.owned）から読んだ値のうち、残骸の回収に使うもの。</summary>
/// <remarks>ファイルの中身はJSON。書く形は<see cref="ReplaySlots.MarkerJson"/>にある。</remarks>
public sealed class SlotMarker
{
    /// <summary>走査の前にスロットが空だったか。had_backupがJSONのfalseのときだけtrueになる。</summary>
    /// <remarks>trueならスロットのファイルを片付けて空に戻す。鍵がない場合や値が0・"false" の場合は空だったとみなさない。元からあったリプレイを片付けないため。</remarks>
    public bool HadBackupIsFalse { get; init; }

    /// <summary>マーカーを書いたプロセスのpid。整数として読めなければnullで、そのプロセスはもう動いていないとみなす。</summary>
    /// <remarks>JSONの整数のほか、数字だけの文字列も受け付ける。</remarks>
    public long? Pid { get; init; }

    /// <summary>このプロセス自身が書いたマーカーか。</summary>
    /// <remarks>自分が残した残骸を「別のプロセスが使用中」と判断すると回収できないので区別する。文字列で書かれたpidは数が同じでもfalseになる。</remarks>
    public bool PidIsSelf { get; init; }

    /// <summary>pidをログに出すときの文字列。</summary>
    public string PidText { get; init; } = "None";

    /// <summary>走査が置いたリプレイのSHA-256（小文字の16進）。読めなければnull。</summary>
    public string? PlacedSha256 { get; init; }

    /// <summary>マーカーを書いた時刻（started_at）。読めなければnull。</summary>
    public string? StartedAt { get; init; }
}

/// <summary>途中で終わった走査がスロット（th9_NN.rpy）に残したファイルを片付ける処理と、スロットのファイル名を扱う関数。</summary>
/// <remarks>
/// 走査が途中で終わるとスロットの隣に退避した元のリプレイ（.tickscan.bak）と占有マーカー（.tickscan.owned）が残る。この2つを残骸と呼ぶ。
/// 拡張子とマーカーのJSONの鍵を変えると変える前に残った残骸を回収できなくなる。
/// ログの文は検査が期待値と比べ、一部はアプリ本体も読む。
/// </remarks>
public static class ReplaySlots
{
    /// <summary>退避した元のリプレイに付ける拡張子。</summary>
    public const string BackupSuffix = ".tickscan.bak";

    /// <summary>占有マーカーに付ける拡張子。走査がこのスロットを使っている印。</summary>
    /// <remarks>走査の前に空だったスロットには .tickscan.bakができないので途中で終わったことはこのファイルからしか分からない。</remarks>
    public const string OwnedSuffix = ".tickscan.owned";

    /// <summary>スロットへ置く途中のファイルに付ける拡張子。</summary>
    public const string TempSuffix = ".tickscan.tmp";

    /// <summary>リプレイスロットはth9_01.rpy 〜 th9_25.rpy。</summary>
    public const int SlotMin = 1;

    public const int SlotMax = 25;

    // 見つけた残骸の記録。片付けると残骸のファイルは消えるので再生中のリプレイが走査のものかを後で判断できるように残す。
    // TakeLeftoverEvidenceで取り出すと空になる
    private static readonly List<LeftoverEvidence> Evidence = [];

    private static readonly string[] Suffixes = [BackupSuffix, OwnedSuffix];

    /// <summary>時刻を付けて標準出力へ書く。ログの出力先が渡されなかったときに使う。</summary>
    /// <remarks>アプリ本体は行の先頭の「[HH:mm:ss] 」を取り除いてから読む（<c>TH09.Record.ScanProgressLines</c>）。時刻の形を変えるときは両方を直す。</remarks>
    public static void DefaultLog(string message) =>
        Console.WriteLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message);

    public static readonly Action<string> Quiet = _ => { };

    /// <summary>現在の時刻（秒まで。時差付き）。占有マーカーのstarted_atに書く。</summary>
    /// <remarks><c>TH09.Record.ScanLedger.NowIso</c>と同じ形。ScanLedgerを使ってよいファイルを検査が限っているので呼び出さずに同じ式を書いている。</remarks>
    public static string NowIso() =>
        DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);

    /// <summary>監視先フォルダの直下にあるスロットのファイル（th9_NN.rpy、NNは2桁の数字）か。</summary>
    /// <remarks>
    /// 走査中は走査がスロットを何度も書き換えるのでReplay保存監視と一括登録はtrueのファイルを登録しない。
    /// NNが1〜25の外でもtrueになる。<see cref="SlotOf"/>はth9_5.rpyも受け付けるので2つの結果は一致しない。登録しない範囲が広がるのでそろえない。
    /// </remarks>
    /// <param name="dirs">監視先フォルダ。サブフォルダの中のファイルは対象にしない。</param>
    public static bool IsSlotFile(string path, IEnumerable<string> dirs)
    {
        string name = Path.GetFileName(path);
        // 正規表現で書くと ^th9_[0-9]{2}\.rpy$（大文字と小文字は区別しない）
        if (name.Length != 10
            || !name.StartsWith("th9_", StringComparison.OrdinalIgnoreCase)
            || !char.IsAsciiDigit(name[4]) || !char.IsAsciiDigit(name[5])
            || !name.EndsWith(".rpy", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        string parent = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        return dirs.Any(d => SameDir(parent, d));
    }

    /// <summary>同じフォルダを指すパスか。大文字と小文字、末尾の区切りの違いは無視する。</summary>
    /// <remarks>相対パスは現在のフォルダを基準に絶対パスへ直して比べる。</remarks>
    public static bool SameDir(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>スロット番号 → そのスロットのファイル。</summary>
    public static string SlotPath(string replayDir, int slot) =>
        Path.Combine(replayDir, "th9_" + slot.ToString("00", CultureInfo.InvariantCulture) + ".rpy");

    /// <summary>ファイル名がth9_NN.rpyならスロットの番号（1〜25）、それ以外はnull。</summary>
    /// <remarks>
    /// 桁数は見ないのでth9_5.rpyやth9_007.rpyも受け付ける。全角の数字は受け付けない。
    /// フォルダは見ない。ゲームのreplayフォルダの中にあるかは呼び出し元が調べる。
    /// </remarks>
    public static int? SlotOf(string path)
    {
        string name = Path.GetFileName(path).ToLowerInvariant();
        if (!name.StartsWith("th9_", StringComparison.Ordinal)
            || !name.EndsWith(".rpy", StringComparison.Ordinal))
        {
            return null;
        }
        string body = name[4..^4];
        if (body.Length == 0 || !body.All(char.IsAsciiDigit)) return null;
        // 桁が多くてintに入らない番号も範囲外
        if (!int.TryParse(body, NumberStyles.None, CultureInfo.InvariantCulture, out int value))
        {
            return null;
        }
        return value >= SlotMin && value <= SlotMax ? value : null;
    }

    /// <summary>そのpidのプロセスが動いているかどうか。判断できないときは動いているとみなす。</summary>
    /// <remarks>
    /// trueなら残骸に触らない。使用中のスロットを壊すと戻せないのでfalseは動いていないと確実に分かったときだけにする。
    /// <see cref="Process.GetProcessById(int)"/>なら権限がなくて開けないプロセスも見つかる。
    /// </remarks>
    /// <param name="pid">マーカーのpid。nullと0以下は動いていないとみなす。</param>
    /// <param name="startedAt">マーカーのstarted_at。マーカーより後に起動したプロセスは同じpidが割り当てられた別のプロセスなのでfalseにする。読めなければ比べない。</param>
    public static bool PidAlive(long? pid, string? startedAt = null)
    {
        if (pid is null || pid <= 0 || pid > int.MaxValue) return false;
        try
        {
            using var proc = Process.GetProcessById((int)pid.Value);
            // HasExitedは保護されたプロセスで例外になるので見ない。終了したプロセスはGetProcessByIdで見つからない
            return !StartedAfter(proc, startedAt);
        }
        catch (ArgumentException)
        {
            // そのpidのプロセスがない。動いていないと確実に分かるのはこの例外だけ
            return false;
        }
        catch (InvalidOperationException)
        {
            // 調べている間に終了した場合など。判断できない
            return true;
        }
        catch (Exception)
        {
            // 権限がなくて起動時刻を読めない場合など。判断できない
            return true;
        }
    }

    // 時計の補正で前後が入れ替わらないよう1分の余裕を置く。マーカーの時刻が読めなければ別のプロセスとはみなさない
    private static bool StartedAfter(Process proc, string? startedAt) =>
        DateTimeOffset.TryParse(startedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var written)
        && proc.StartTime.ToUniversalTime() > written.UtcDateTime + TimeSpan.FromMinutes(1);

    /// <summary>占有マーカーを読む。ファイルを読めない、JSONでない、オブジェクトでないのどれかならnull。</summary>
    /// <remarks>BOMの付いたファイルもJSONとして読めないのでnullになる。</remarks>
    public static SlotMarker? ReadMarker(string owned)
    {
        try
        {
            byte[] raw = File.ReadAllBytes(owned);
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var root = doc.RootElement;

            bool hadBackupIsFalse = root.TryGetProperty("had_backup", out var hb)
                                    && hb.ValueKind == JsonValueKind.False;

            long? pid = null;
            bool pidIsSelf = false;
            string pidText = "None";
            if (root.TryGetProperty("pid", out var pe))
            {
                switch (pe.ValueKind)
                {
                    case JsonValueKind.Number:
                        if (pe.TryGetInt64(out long n))
                        {
                            pid = n;
                            pidIsSelf = n == Environment.ProcessId;
                        }
                        pidText = pe.GetRawText();
                        break;
                    case JsonValueKind.String:
                        // 文字列で書かれたpidも読むが、自分のプロセスのマーカーとはみなさない（SlotMarker.PidIsSelf）
                        string s = pe.GetString() ?? "";
                        if (long.TryParse(s.Trim(), NumberStyles.AllowLeadingSign,
                                          CultureInfo.InvariantCulture, out long m))
                        {
                            pid = m;
                        }
                        pidText = s;
                        break;
                    case JsonValueKind.True: pidText = "True"; break;
                    case JsonValueKind.False: pidText = "False"; break;
                    case JsonValueKind.Null: pidText = "None"; break;
                    default: pidText = pe.GetRawText(); break;
                }
            }
            return new SlotMarker
            {
                HadBackupIsFalse = hadBackupIsFalse,
                Pid = pid,
                PidIsSelf = pidIsSelf,
                PidText = pidText,
                PlacedSha256 = root.TryGetProperty("sha256", out var sh)
                               && sh.ValueKind == JsonValueKind.String ? sh.GetString() : null,
                StartedAt = root.TryGetProperty("started_at", out var at)
                            && at.ValueKind == JsonValueKind.String ? at.GetString() : null,
            };
        }
        catch (Exception exc) when (exc is IOException or UnauthorizedAccessException
                                        or JsonException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>中身のSHA-256（小文字の16進）。マーカーに書く値と、片付ける前に比べる値に使う。</summary>
    internal static string Sha256Hex(byte[] content) =>
        Convert.ToHexStringLower(SHA256.HashData(content));

    /// <summary>スロットのファイルを片付ける。走査が置いたリプレイと中身が同じなら消し、違えば別の名前で残す。</summary>
    /// <param name="target">スロットのファイル。なければ何もしない。</param>
    /// <param name="placedSha256">走査が置いたリプレイのSHA-256。nullなら比べられないので消さずに残す。</param>
    /// <returns>別の名前で残したときの新しいパス。消したか最初からなければnull。</returns>
    /// <remarks>
    /// 走査がスロットを使っている間や異常終了した後に利用者がゲームでそのスロットへリプレイを保存していることがある。中身を比べずに消すと利用者のリプレイが失われる。
    /// 残すときの名前はth9_25_kept.rpyの形。<see cref="SlotOf"/>がnullを返す名前なので走査はスロットとして扱わない。
    /// 読めないか移せないときは例外を呼び出し元へ出す。退避したリプレイとマーカーはそのまま残る。
    /// </remarks>
    internal static string? ClearSlot(string target, string? placedSha256, Action<string> log)
    {
        if (!File.Exists(target)) return null;
        if (placedSha256 is not null
            && string.Equals(Sha256Hex(File.ReadAllBytes(target)), placedSha256, StringComparison.Ordinal))
        {
            File.Delete(target);
            return null;
        }
        string stem = Path.Combine(Path.GetDirectoryName(target) ?? "",
                                   Path.GetFileNameWithoutExtension(target) + "_kept");
        string kept = stem + ".rpy";
        for (int n = 2; File.Exists(kept); n++) kept = stem + Num(n) + ".rpy";
        File.Move(target, kept, overwrite: false);
        log("警告: " + Path.GetFileName(target) + "は走査が置いたリプレイと中身が違うので、消さずに"
            + Path.GetFileName(kept) + "として残しました。");
        return kept;
    }

    /// <summary>見つけた残骸を記録する。取り出すのは<see cref="TakeLeftoverEvidence"/>。</summary>
    public static void NoteLeftoverEvidence(string target, string why)
    {
        lock (Evidence) Evidence.Add(new LeftoverEvidence(Path.GetFileName(target), why));
    }

    /// <summary>残骸の記録を取り出して空にする。</summary>
    /// <remarks>空にしないと続けて走査する2本目以降でも1本目の前に見つけた残骸を証拠に使ってしまう。</remarks>
    public static IReadOnlyList<LeftoverEvidence> TakeLeftoverEvidence()
    {
        lock (Evidence)
        {
            var found = Evidence.ToArray();
            Evidence.Clear();
            return found;
        }
    }

    /// <summary>再生中のリプレイが前回の走査の残したものかを判断する。</summary>
    /// <returns>前回の走査のものならそう判断した理由の文（ログに出す）。それ以外はnull。</returns>
    /// <remarks>
    /// 理由を返すと呼び出し元が再生を終わらせる。利用者が見ているリプレイを止めないよう次のどれかに当てはまればnullにする。
    /// 1. 残骸の記録がない。前回の走査が途中で終わった証拠がない
    /// 2. 再生中でない
    /// 3. タイトルデモの再生中。<see cref="MenuDriver"/>のEnsureTitleが決定キーで抜けるので終わらせなくてよい
    /// 4. 再生中のリプレイのファイル名が残骸のあったスロットと違う
    /// 再生中のパスを読めなければ4は調べず、残骸の記録があることを根拠にする。
    /// </remarks>
    /// <param name="replayPath">再生中のリプレイのパス。ゲームのメモリから読む（<see cref="MenuMap.ReadReplayPath"/>）。読めなければnull。</param>
    /// <param name="demo">タイトルデモの再生中か。判定できなければnullで、デモではないものとして扱う。</param>
    public static string? LeftoverPlaybackReason(IReadOnlyList<LeftoverEvidence> evidence,
                                                 bool playing, string? replayPath = null,
                                                 bool? demo = null)
    {
        if (evidence is null || evidence.Count == 0) return null;
        if (!playing) return null;
        if (demo is true) return null;
        var names = evidence.Select(e => e.SlotFile.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(replayPath))
        {
            // ファイル名を取り出す。区切りは\と/のどちらもありうる
            string basename = replayPath.Replace('\\', '/');
            int cut = basename.LastIndexOf('/');
            basename = (cut >= 0 ? basename[(cut + 1)..] : basename).ToLowerInvariant();
            if (basename.Length > 0 && !names.Contains(basename))
            {
                return null;                    // 利用者が別のリプレイを再生している
            }
        }
        string where = string.IsNullOrEmpty(replayPath)
            ? "再生中のパスは読めません"
            : "再生中のパス" + replayPath + "も一致";
        return "前回の走査の残骸が残っています（" + string.Join(" / ", evidence.Select(e => e.Why))
               + "）。退避を戻さずに終わった＝最後まで行かなかった証拠なので、"
               + "いま再生中のリプレイは走査のものと判断します（" + where + "）";
    }

    /// <summary>前回の走査が残したリプレイの再生を終わらせる。残骸の記録がなければ何もしない。</summary>
    /// <returns>終わらせた理由。何もしなければnull。</returns>
    /// <remarks>走査が強制終了されるとゲームではリプレイの再生が続く。そのままでは次の走査がタイトル画面へ戻れない。</remarks>
    /// <param name="mem">再生中のリプレイのパスを読むのに使う。nullならパスを調べずに判断する。</param>
    public static string? RecoverLeftoverPlayback(MenuDriver drv, IMenuView view,
                                                  IMenuMemory? mem, Action<string>? log = null)
    {
        var evidence = TakeLeftoverEvidence();
        if (evidence.Count == 0) return null;     // 残骸がなければゲームに入力を送らない
        var say = log ?? DefaultLog;

        bool playing = view.ReplayPlaying();
        bool? demo = view.TitleDemo();
        string? path = MenuMap.ReadReplayPath(mem);
        string? why = LeftoverPlaybackReason(evidence, playing: playing, replayPath: path, demo: demo);
        if (why is null)
        {
            // 利用者が見ているリプレイかもしれないので止めない。理由を後で調べられるよう判断に使った値をログに残す
            say("前回の走査の残骸は回収しましたが、いま止める理由はありません（再生中="
                + Bool(playing) + " / パス=" + (path ?? "None") + " / デモ=" + Tri(demo)
                + " / 残骸=" + string.Join(" / ", evidence.Select(e => e.Why))
                + "）。従来どおり待ちます。");
            return null;
        }
        drv.LeaveReplayByPause(why);
        return why;
    }

    // ログに出す表記。検査がログの文を期待値と比べるので変えない
    private static string Bool(bool value) => value ? "True" : "False";

    private static string Tri(bool? value) => value is null ? "None" : Bool(value.Value);

    /// <summary>前回の走査が途中で終わって残った残骸を片付け、スロットを元に戻す。</summary>
    /// <returns>片付けた件数と触らなかった件数。</returns>
    /// <remarks>
    /// 走査の前に毎回呼ぶ。タスクマネージャやtaskkill /Fなどで強制終了されると<see cref="SlotOccupation"/>の後始末は動かないのでこの処理でしか元に戻らない。
    /// スロットごとに上から順に調べ、最初に当てはまったものを行う。
    /// 1. .ownedが読めず .bakもない: 状態が分からないので警告を出して触らない
    /// 2. .ownedを書いた別のプロセスが動いている: 使用中なので触らない
    /// 3. .bakがある: 元の名前に戻し、.ownedを消す
    /// 4. .ownedに「元は空」（had_backup = false）とある: 走査が置いたリプレイと .ownedを消す
    /// 5. .ownedが「元は空」でないのに .bakがない: 警告を出して触らない
    /// 3と4でスロットにあるファイルは<see cref="ClearSlot"/>で片付けるので利用者が保存したリプレイは残る。
    /// 片付けると証拠が消えるので2以外は<see cref="NoteLeftoverEvidence"/>で記録する。2は走査が正常に動いている状態なので記録しない。
    /// </remarks>
    public static LeftoverSweep RestoreLeftoverBackups(string replayDir, Action<string>? log = null)
    {
        var say = log ?? DefaultLog;
        int fromBackup = 0, fromMarker = 0, skippedAlive = 0, skippedUnknown = 0;

        // 同じスロットの .bakと .ownedを1件にまとめる
        var targets = new SortedSet<string>(StringComparer.Ordinal);
        var byName = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string entry in SafeList(replayDir))
        {
            string name = Path.GetFileName(entry);
            foreach (string suffix in Suffixes)
            {
                if (name.Length > suffix.Length
                    && name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    string target = name[..^suffix.Length];
                    if (targets.Add(target)) byName[target] = Path.Combine(replayDir, target);
                }
            }
        }

        foreach (string name in targets)
        {
            string target = byName[name];
            string bak = target + BackupSuffix;
            string owned = target + OwnedSuffix;
            var marker = File.Exists(owned) ? ReadMarker(owned) : null;

            if (File.Exists(owned) && marker is null && !File.Exists(bak))
            {
                skippedUnknown++;
                NoteLeftoverEvidence(target, Path.GetFileName(owned) + "が壊れた形で残っている");
                say("警告: " + Path.GetFileName(owned) + "が読めません（JSONが壊れています）。安全のため触りません。");
                say("      対処: " + name + "の中身を確認し、問題なければ"
                    + Path.GetFileName(owned) + "を手動で削除してください。");
                continue;
            }

            // 2. 書いたプロセスが動いているので使用中
            if (marker is not null && !marker.PidIsSelf && PidAlive(marker.Pid, marker.StartedAt))
            {
                skippedAlive++;
                say("別プロセス（pid=" + marker.PidText + "）がスロット" + name + "を使用中です。触りません。");
                continue;
            }

            try
            {
                if (File.Exists(bak))
                {
                    // 3. 退避したリプレイを戻す。同じフォルダの中の改名なので書きかけの状態にはならない
                    ClearSlot(target, marker?.PlacedSha256, say);
                    File.Move(bak, target, overwrite: false);
                    DeleteTemp(target, say);
                    if (File.Exists(owned)) File.Delete(owned);
                    fromBackup++;
                    NoteLeftoverEvidence(target, Path.GetFileName(bak)
                        + "が残っていた（前回の走査がスロットを退避したまま終わっている）");
                    // 下の「復元しました」と4の「削除しました」の行はアプリ本体（DriveProcessController）も読む
                    say("前回の残骸を復元しました: " + name);
                    continue;
                }

                // 4. 走査の前は空だったので空に戻す
                if (marker is null) continue;
                if (marker.HadBackupIsFalse)
                {
                    string? kept = ClearSlot(target, marker.PlacedSha256, say);
                    DeleteTemp(target, say);
                    File.Delete(owned);
                    fromMarker++;
                    NoteLeftoverEvidence(target, Path.GetFileName(owned)
                        + "が残っていた（元が空のスロットを占有したまま終わっている）");
                    if (kept is null) say("前回の残骸を削除しました: " + name + "（元は空のスロット）");
                }
                else
                {
                    // 5. スロットにあるのが元のリプレイか走査が置いたリプレイか分からない
                    skippedUnknown++;
                    NoteLeftoverEvidence(target, Path.GetFileName(owned)
                        + "が残っていた（退避ありと言っているのに" + Path.GetFileName(bak) + "が無い）");
                    say("警告: " + Path.GetFileName(owned) + "は退避ありと言っていますが"
                        + Path.GetFileName(bak) + "がありません。触りません。");
                    say("      対処: " + name + "が元から入っていたリプレイか検証し、違えば消して"
                        + Path.GetFileName(owned) + "も消してください。");
                }
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                skippedUnknown++;
                NoteLeftoverEvidence(target, "前回の走査の残骸を片付けられなかった");
                say("警告: " + name + "を回収できません: " + exc.Message);
            }
        }

        var sweep = new LeftoverSweep(fromBackup, fromMarker, skippedAlive, skippedUnknown);
        if (sweep.Restored != 0 || skippedAlive != 0 || skippedUnknown != 0)
        {
            say("残骸チェック: 退避から復元" + Num(fromBackup) + "件 / マーカーから削除"
                + Num(fromMarker) + "件 / 使用中で見送り" + Num(skippedAlive)
                + "件 / 判断不能" + Num(skippedUnknown) + "件");
        }
        return sweep;
    }

    /// <summary>スロットへ置く途中の一時ファイルを消す。消せなければ警告だけ出して続ける。</summary>
    /// <remarks>スロットへ移す前に走査が止まると残る。中身は走査するリプレイのコピーなので消してよい。</remarks>
    internal static void DeleteTemp(string target, Action<string> say)
    {
        string tmp = target + TempSuffix;
        try
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
        catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
        {
            say("警告: 一時ファイル" + Path.GetFileName(tmp) + "を消せません: " + exc.Message);
        }
    }

    /// <summary>フォルダの直下のファイル。フォルダを読めなければ空。</summary>
    private static IEnumerable<string> SafeList(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir);
        }
        catch (Exception exc) when (exc is IOException or UnauthorizedAccessException
                                        or ArgumentException)
        {
            return [];
        }
    }

    /// <summary>占有マーカーに書くJSONを作る。</summary>
    /// <remarks>
    /// slot: スロットの番号
    /// source: 走査するリプレイの元のパス
    /// had_backup: 走査の前にスロットにあったリプレイを退避したか
    /// started_at: マーカーを書いた時刻
    /// pid: 走査しているプロセスのpid
    /// job_id: 作業履歴の番号。なければnull
    /// sha256: スロットに置くリプレイのSHA-256
    /// 残骸の回収で読むのはhad_backup、started_at、pid、sha256の4つ（<see cref="ReadMarker"/>）。
    /// 検査が文字列のまま比べるので鍵の順番と区切りの空白も変えない。JsonSerializerは区切りに空白を入れないので使わない。
    /// </remarks>
    internal static string MarkerJson(int slot, string source, bool hadBackup,
                                      string startedAt, int pid, long? jobId, string placedSha256)
    {
        var sb = new StringBuilder();
        sb.Append("{\"slot\": ").Append(slot.ToString(CultureInfo.InvariantCulture));
        sb.Append(", \"source\": ").Append(JsonString(source));
        sb.Append(", \"had_backup\": ").Append(hadBackup ? "true" : "false");
        sb.Append(", \"started_at\": ").Append(JsonString(startedAt));
        sb.Append(", \"pid\": ").Append(pid.ToString(CultureInfo.InvariantCulture));
        sb.Append(", \"job_id\": ").Append(jobId is null
            ? "null" : jobId.Value.ToString(CultureInfo.InvariantCulture));
        sb.Append(", \"sha256\": ").Append(JsonString(placedSha256));
        sb.Append('}');
        return sb.ToString();
    }

    /// <summary>文字列をJSONの文字列にする。</summary>
    /// <remarks>Pythonの<c>json.dumps(ensure_ascii=False)</c>と同じ形。パスに入る日本語は\uXXXXの形にせずそのまま書く。</remarks>
    private static string JsonString(string value)
    {
        var sb = new StringBuilder("\"");
        foreach (char c in value)
        {
            switch (c)
            {
                case Quote: sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < 0x20)
                    {
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(c);
                    }
                    break;
            }
        }
        return sb.Append(Quote).ToString();
    }

    /// <summary>二重引用符（U+0022）。</summary>
    private const char Quote = (char)0x22;
}

/// <summary>スロットにリプレイを置く準備ができなかった。</summary>
/// <remarks>型名をExceptionで終わらせない理由は<see cref="MenuDriverError"/>と同じ。</remarks>
public sealed class SlotOccupationError : Exception
{
    public SlotOccupationError(string message) : base(message) { }
}

/// <summary>走査するリプレイをゲームのスロット（th9_NN.rpy）へ一時的に置き、終わったら元に戻す。</summary>
/// <remarks>
/// 1. スロットに元からあるリプレイを .tickscan.bakに改名して退避する
/// 2. 走査が使用中という印の .tickscan.ownedを書く
/// 3. 走査するリプレイを置く
/// 4. 終わったら置いたリプレイを消し、退避したリプレイを元の名前に戻す
/// 対象のリプレイが最初からスロットにある場合は何もしない。
/// 強制終了されると4が実行されないので次の走査の前に<see cref="ReplaySlots.RestoreLeftoverBackups"/>が残った .bakと .ownedを見つけて戻す。
/// 4で消すのは中身が走査の置いたリプレイと同じときだけ。走査中に利用者がそのスロットへ保存したリプレイを消さないため。
/// </remarks>
public sealed class SlotOccupation : IDisposable
{
    private readonly Action<string> _log;
    private readonly object _gate = new();
    private EventHandler? _atExit;
    private bool _copied;
    private string? _placedSha256;

    /// <summary>使うスロットを決める。ファイルを動かすのは<see cref="Enter"/>。</summary>
    /// <param name="replayDir">ゲームがリプレイを読むフォルダ。</param>
    /// <param name="source">走査するリプレイ。</param>
    /// <param name="slot">リプレイを置くスロットの番号。<paramref name="source"/>が既にスロットにあればこの番号ではなくそのスロットを使う。</param>
    /// <param name="jobId">作業履歴の番号。マーカーに書くだけで処理には使わない。</param>
    /// <param name="log">nullなら<see cref="ReplaySlots.DefaultLog"/>。</param>
    public SlotOccupation(string replayDir, string source, int? slot,
                          long? jobId = null, Action<string>? log = null)
    {
        ReplayDir = replayDir;
        Source = source;
        JobId = jobId;
        _log = log ?? ReplaySlots.DefaultLog;
        string? parent = Path.GetDirectoryName(Path.GetFullPath(source));
        int? existing = parent is not null && ReplaySlots.SameDir(parent, replayDir)
            ? ReplaySlots.SlotOf(source) : null;
        if (existing is not null)
        {
            Slot = existing.Value;
            Target = Path.GetFullPath(source);
        }
        else
        {
            Slot = slot ?? throw new ArgumentException(
                "スロット番号が要ります（リプレイがスロットに入っていません）: " + source);
            Target = ReplaySlots.SlotPath(replayDir, Slot);
        }
    }

    public string ReplayDir { get; }

    public string Source { get; }

    public int Slot { get; }

    public long? JobId { get; }

    /// <summary>リプレイを置くスロットのファイル。</summary>
    public string Target { get; }

    /// <summary>退避した元のリプレイのパス。退避していなければnull。</summary>
    public string? Backup { get; private set; }

    /// <summary>占有マーカーのパス。書く前はnull。</summary>
    public string? Marker { get; private set; }

    /// <summary>スロットにリプレイを置く。</summary>
    /// <exception cref="SlotOccupationError">前回の走査が退避したリプレイ（.tickscan.bak）が残っている。</exception>
    public SlotOccupation Enter()
    {
        if (ReplaySlots.SameDir(Target, Source))
        {
            _log("リプレイは既にスロット" + Two(Slot) + "に入っています（ファイル操作なし）。");
            return this;
        }
        // 先に全部読む。読めなければスロットに触らずに終わる。マーカーに書くSHA-256と置く中身も必ず一致する
        byte[] content = File.ReadAllBytes(Source);
        _placedSha256 = ReplaySlots.Sha256Hex(content);
        bool hadBackup = File.Exists(Target);
        if (hadBackup)
        {
            Backup = Target + ReplaySlots.BackupSuffix;
            if (File.Exists(Backup))
            {
                throw new SlotOccupationError(
                    "エラー: 退避先が既にあります: " + Backup + "\n"
                    + "       --restore-slots で先に復元してください。");
            }
            File.Move(Target, Backup);
        }
        // 退避した直後に登録する。マーカーを書けずに例外になったときもRestoreが元に戻す。
        // Disposeを通らずにプロセスが終わるときはProcessExitで戻す。強制終了では動かない
        _atExit = (_, _) => Restore();
        AppDomain.CurrentDomain.ProcessExit += _atExit;
        _copied = true;
        if (hadBackup) _log("スロット" + Two(Slot) + "の中身を退避しました: " + Path.GetFileName(Backup));
        Marker = Target + ReplaySlots.OwnedSuffix;
        // BOMを付けるとReadMarkerが読めない
        File.WriteAllText(Marker, ReplaySlots.MarkerJson(
            Slot, Path.GetFullPath(Source), hadBackup, ReplaySlots.NowIso(),
            Environment.ProcessId, JobId, _placedSha256), new UTF8Encoding(false));
        // スロットの名前で直接書くとReplay保存監視が書きかけのファイルを読んで壊れた記録を登録することがある。
        // 一時ファイルに書いてから改名すれば書きかけの状態は見えない（同じフォルダの中の改名のため）
        string tmp = Target + ReplaySlots.TempSuffix;
        File.WriteAllBytes(tmp, content);
        // 更新時刻も元のファイルとそろえる。Replay保存監視が更新時刻を見るため
        File.SetLastWriteTimeUtc(tmp, File.GetLastWriteTimeUtc(Source));
        // 退避した後に別のファイルができていたら上書きせずに例外にする。そのファイルはRestoreが別の名前で残す
        File.Move(tmp, Target, overwrite: false);
        _log("スロット" + Two(Slot) + "へリプレイを置きました: " + Path.GetFileName(Source));
        return this;
    }

    /// <summary>スロットを元に戻す。2回目からは何もしない。</summary>
    /// <remarks>失敗しても例外を出さず、警告だけ出す。残った残骸は次の<see cref="ReplaySlots.RestoreLeftoverBackups"/>が片付ける。</remarks>
    public void Restore()
    {
        // ProcessExitは別のスレッドで動くことがある。Disposeと同時に動くと片方が戻した元のリプレイをもう片方が片付けてしまう
        lock (_gate)
        {
            if (!_copied) return;
            _copied = false;
            if (_atExit is not null)
            {
                AppDomain.CurrentDomain.ProcessExit -= _atExit;
                _atExit = null;
            }
            try
            {
                if (Backup is not null && File.Exists(Backup))
                {
                    ReplaySlots.ClearSlot(Target, _placedSha256, _log);
                    File.Move(Backup, Target, overwrite: false);
                    _log("スロット" + Two(Slot) + "を元に戻しました。");
                }
                else if (File.Exists(Target))
                {
                    if (ReplaySlots.ClearSlot(Target, _placedSha256, _log) is null)
                        _log("スロット" + Two(Slot) + "に置いたリプレイを削除しました（元は空）。");
                }
                ReplaySlots.DeleteTemp(Target, _log);
                if (Marker is not null && File.Exists(Marker)) File.Delete(Marker);
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                _log("警告: スロット" + Two(Slot) + "を復元できません: " + exc.Message);
            }
        }
    }

    public void Dispose() => Restore();

    private static string Two(int value) => value.ToString("00", CultureInfo.InvariantCulture);
}
