using System.Globalization;

namespace TH09.Record;

/// <summary><see cref="SettingsSource"/>・<see cref="Paths"/>・<see cref="ConfigStore"/>による設定の読み書きを検査から動かすコマンド。</summary>
/// <remarks>
/// 結果はタブ区切りの行で出す。ゲームにもDBにも触らない。
/// どのコマンドも本物の記録や設定のあるフォルダとexeのフォルダを受け付けない（<see cref="Refuse"/>）。
/// </remarks>
public static class SettingsSwitchDump
{
    public const string ReadFlag = "--settings-read";
    public const string RootFlag = "--settings-root";
    public const string GameDirFlag = "--settings-gamedir";
    public const string RaceFlag = "--settings-race";
    public const string StaleFlag = "--settings-stale";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>iniを<see cref="SettingsSource.Read(string)"/>で読んだ値を出す。</summary>
    public static int Read(TextWriter w, string iniPath)
    {
        if (Refuse(Path.GetDirectoryName(Path.GetFullPath(iniPath)) ?? "")) return 3;
        var r = SettingsSource.Read(iniPath);
        Row(w, "fact", "from_ini", r.FromIni ? "1" : "0");
        Row(w, "fact", "blocker", r.Blocker ?? "");
        Row(w, "fact", "notes", r.Value.Settings.Notes.Count.ToString(Inv));
        foreach (var n in r.Value.Settings.Notes) Row(w, "note", n.Key, n.Kind);
        foreach (var line in SettingsCanon.Lines(r.Value)) Row(w, "value", line);
        return 0;
    }

    /// <summary><see cref="Paths.Resolve(string)"/>が決めた置き場所と設定から読んだ値を出す。</summary>
    public static int Root(TextWriter w, string root)
    {
        if (Refuse(root)) return 3;
        var p = Paths.Resolve(root);
        if (Refuse(p.DataRoot) || !SameDir(p.DataRoot, root))
        {
            Console.Error.WriteLine("合成のフォルダがそれ自身の置き場所になっていません（上にリポジトリの目印があります）: " + root);
            return 3;
        }
        Row(w, "fact", "config_path", p.ConfigPath);
        Row(w, "fact", "data_root", p.DataRoot);
        Row(w, "fact", "ini_exists", File.Exists(p.ConfigPath) ? "1" : "0");
        Row(w, "fact", "mode", p.Mode.ToString());
        Row(w, "fact", "config_loaded", p.ConfigLoaded ? "1" : "0");
        Row(w, "fact", "main_db", p.MainDb);
        Row(w, "fact", "main_db_from_config", p.MainDbFromConfig ? "1" : "0");
        Row(w, "fact", "layer0_db", p.Layer0Db);
        Row(w, "fact", "layer0_from_config", p.Layer0DbFromConfig ? "1" : "0");
        Row(w, "fact", "delay", p.TickHookAttachDelaySec.ToString("R", Inv));
        Row(w, "fact", "delay_from_config", p.TickHookAttachDelayFromConfig ? "1" : "0");
        Row(w, "fact", "playback_now", p.ReadRecordReplayPlayback() ? "1" : "0");
        Row(w, "fact", "ignore_case_now", p.ReadOwnNameIgnoreCase() ? "1" : "0");
        Row(w, "fact", "game_dir", p.ReadGameDir() ?? "");
        Row(w, "fact", "extra_raw", string.Join("|", p.ReplayExtraDirsRaw()));
        Row(w, "fact", "extra_expanded", string.Join("|", p.ReplayExtraDirs()));
        Row(w, "fact", "own_names", string.Join("|", p.OwnNames.Names ?? []));
        Row(w, "fact", "own_ignore_case", p.OwnNames.IgnoreCase is bool ic ? (ic ? "1" : "0") : "-");
        Row(w, "fact", "own_partial", p.OwnNames.Partial is bool pt ? (pt ? "1" : "0") : "-");
        Row(w, "fact", "own_dirs", string.Join("|", p.OwnReplayDirs));
        return 0;
    }

    /// <summary><see cref="Paths.TryWriteGameDir"/>を1回呼ぶ。</summary>
    public static int WriteGameDir(TextWriter w, string root, string dir)
    {
        if (Refuse(root)) return 3;
        var p = Paths.Resolve(root);
        if (Refuse(p.DataRoot) || !SameDir(p.DataRoot, root)) return 3;
        Row(w, "fact", "written", p.TryWriteGameDir(dir) ? "1" : "0");
        return 0;
    }

    /// <summary>設定画面を開いている間に別の書き手が保存した値が、設定画面の保存で消えないかを見る。</summary>
    /// <remarks>
    /// 1つのプロセスの中で次の順に行う。
    /// 1. 設定画面が開いたときの値を読む
    /// 2. 別の書き手が<c>scan_dirs</c>と<c>own_player_names</c>を保存する
    /// 3. 監視の子プロセスの書き方で<c>game_dir</c>を書く
    /// 4. 設定画面が<c>ui_lang</c>だけを変えて保存する
    /// 2と3の値が残れば正しい。1で読んだ値で全部の鍵を書くと元に戻ってしまう。
    /// </remarks>
    public static int Stale(TextWriter w, string root)
    {
        if (Refuse(root)) return 3;
        var p = Paths.Resolve(root);
        if (Refuse(p.DataRoot) || !SameDir(p.DataRoot, root)) return 3;
        var opened = ConfigStore.Load(p.ConfigPath);
        var other = ConfigStore.Save(p.ConfigPath, opened,
                                     opened with { ScanDirs = ["by_other"], OwnPlayerNames = ["other_name"] });
        p.TryWriteGameDir("G_by_child");
        var mine = ConfigStore.Save(p.ConfigPath, opened, opened with { UiLang = "ja" });
        var now = ConfigStore.Load(p.ConfigPath);
        Row(w, "fact", "other_written", other.Written ? "1" : "0");
        Row(w, "fact", "mine_written", mine.Written ? "1" : "0");
        Row(w, "fact", "scan_dirs", string.Join("|", now.ScanDirs));
        Row(w, "fact", "own_names", string.Join("|", now.OwnPlayerNames));
        Row(w, "fact", "ui_lang", now.UiLang);
        Row(w, "fact", "game_dir", p.ReadGameDir() ?? "");
        return 0;
    }

    /// <summary>同じiniに<paramref name="count"/>回書く。違う<paramref name="role"/>の2つのプロセスで同時に動かし、互いの値を消さないかを見る。</summary>
    /// <param name="role">
    /// <c>child</c> = 監視の子プロセスの書き方で<c>game_dir</c>と<c>replay_extra_dirs</c>を書く
    /// それ以外 = アプリ本体の書き方で<c>scan_dirs</c>と<c>own_player_names</c>を保存する。変更前の値には最初に読んだ値を渡し続ける
    /// </param>
    /// <param name="startAtUnixMs">書き始める時刻（UTCのUnix時間。ミリ秒）。2つのプロセスの書き始めをそろえる。</param>
    /// <returns>0 = すべて書けた、3 = 本物の場所を指していた、4 = 1回でも失敗した。</returns>
    public static int Race(TextWriter w, string root, string role, int count, long startAtUnixMs)
    {
        if (Refuse(root)) return 3;
        var p = Paths.Resolve(root);
        if (Refuse(p.DataRoot) || !SameDir(p.DataRoot, root)) return 3;
        var stale = ConfigStore.Load(p.ConfigPath);
        while (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() < startAtUnixMs) Thread.Sleep(1);
        int ok = 0, failed = 0;
        var scan = new List<string>();
        var names = new List<string>();
        for (var i = 0; i < count; i++)
        {
            var tag = i.ToString(Inv);
            if (role == "child")
            {
                var a = p.TryWriteGameDir("G" + tag);
                var b = p.TryWriteReplayExtraDirs([.. p.ReplayExtraDirsRaw(), "x" + tag]);
                if (a && b) ok++; else failed++;
            }
            else
            {
                scan.Add("s" + tag);
                names.Add("n" + tag);
                var next = stale with { ScanDirs = [.. scan], OwnPlayerNames = [.. names] };
                var o = ConfigStore.Save(p.ConfigPath, stale, next);
                if (o.Written) ok++; else { failed++; Row(w, "warn", o.Reason ?? ""); }
            }
        }
        Row(w, "fact", "ok", ok.ToString(Inv));
        Row(w, "fact", "failed", failed.ToString(Inv));
        return failed == 0 ? 0 : 4;
    }

    /// <summary>本物の記録や設定のある場所か、exeのフォルダなら断る。</summary>
    private static bool Refuse(string dirOrFile)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dirOrFile));
        var exeDir = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        var real = Paths.Default;
        var hit = SameDir(full, exeDir) || SameDir(full, real.StateDir) || RealDbGuard.IsRealPlace(full);
        if (hit) Console.Error.WriteLine("本物の記録・設定のフォルダは受け付けません（一時フォルダを渡してください）: " + dirOrFile);
        return hit;
    }

    private static bool SameDir(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
                      Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private static void Row(TextWriter w, params string[] cols) => w.WriteLine(string.Join('\t', cols));
}
