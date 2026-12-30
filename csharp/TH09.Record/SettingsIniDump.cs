using System.Globalization;

namespace TH09.Record;

/// <summary><see cref="IniDocument"/>・<see cref="SettingsFile"/>・<see cref="SettingsCodec"/>・<see cref="SettingsUpgrade"/>を検査から動かすコマンド。</summary>
/// <remarks>
/// 結果はタブ区切りの行で出す。ゲームにもDBにも触らない。
/// 書き込むコマンドは本物の記録や設定のあるフォルダとexeのフォルダを受け付けない（<see cref="Refuse"/>）。
/// </remarks>
public static class SettingsIniDump
{
    public const string RoundtripFlag = "--ini-roundtrip";
    public const string DumpFlag = "--ini-dump";
    public const string UpdateFlag = "--ini-update";
    public const string HammerFlag = "--ini-hammer";
    public const string HoldFlag = "--ini-hold";
    public const string DecodeFlag = "--settings-decode";
    public const string InitFlag = "--settings-init";
    public const string LayoutFlag = "--settings-layout";
    public const string UpgradeFlag = "--settings-upgrade";

    private const string OldPrefix = "old:";
    private const string WaitPrefix = "wait=";
    private const string RemovePrefix = "rm:";
    private const string AttemptsPrefix = "attempts=";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>iniを読んで書き直し、元と同じバイト列になるかをファイルごとに出す。1本だけ渡したときは行や鍵の数も出す。</summary>
    /// <returns>0 = すべて同じ、4 = 違うものか読めないものがある。</returns>
    public static int Roundtrip(TextWriter w, IReadOnlyList<string> paths)
    {
        int same = 0, diff = 0, invalid = 0;
        foreach (var path in paths)
        {
            var read = ReadFile(path, out var bytes);
            if (read is not null) { Row(w, "fact", "error", read); return 4; }
            var doc = IniDocument.Parse(bytes);
            string state;
            if (doc is null) { state = "invalid"; invalid++; }
            else if (bytes.AsSpan().SequenceEqual(doc.ToBytes())) { state = "same"; same++; }
            else { state = "diff"; diff++; }
            Row(w, "file", Path.GetFileName(path), state);
            if (doc is not null && paths.Count == 1) Counts(w, doc);
        }
        Row(w, "fact", "same", same.ToString(Inv));
        Row(w, "fact", "diff", diff.ToString(Inv));
        Row(w, "fact", "invalid", invalid.ToString(Inv));
        return diff == 0 && invalid == 0 ? 0 : 4;
    }

    /// <summary>読める鍵を並び順に出す。</summary>
    public static int Dump(TextWriter w, string path)
    {
        var read = SettingsFile.Read(path);
        Row(w, "fact", "exists", read.Exists ? "1" : "0");
        if (read.Doc is null) { Row(w, "fact", "error", read.Error ?? ""); return 4; }
        Counts(w, read.Doc);
        foreach (var (s, k, v) in read.Doc.Entries()) Row(w, "entry", s, k, v);
        return 0;
    }

    /// <summary><see cref="SettingsFile.Update"/>を1回呼ぶ。</summary>
    /// <param name="ops"><c>[節]鍵=値</c> = 値を書く、<c>rm:[節]鍵</c> = 鍵を消す、<c>attempts=N</c> = ファイルの置き換えを試す回数。</param>
    /// <returns>
    /// 0 = 終わった（変える所がなかった場合を含む）
    /// 1 = 引数が正しくない
    /// 3 = 本物の場所を指していた
    /// 4 = 書き換えられなかった
    /// </returns>
    public static int Update(TextWriter w, string path, IReadOnlyList<string> ops)
    {
        if (Refuse(path)) return 3;
        var edits = new List<IniEdit>();
        var attempts = SettingsFile.DefaultReplaceAttempts;
        foreach (var op in ops)
        {
            if (op.StartsWith(AttemptsPrefix, StringComparison.Ordinal))
            {
                if (!int.TryParse(op[AttemptsPrefix.Length..], NumberStyles.None, Inv, out attempts) || attempts < 1)
                {
                    Console.Error.WriteLine("attempts=は1以上の整数で指してください: " + op);
                    return 1;
                }
                continue;
            }
            if (!TryParseOp(op, out var edit))
            {
                Console.Error.WriteLine("[節]鍵=値 か rm:[節]鍵 の形で指してください: " + op);
                return 1;
            }
            edits.Add(edit);
        }
        var r = SettingsFile.Update(path, edits, replaceAttempts: attempts);
        Row(w, "fact", "ok", r.Ok ? "1" : "0");
        Row(w, "fact", "changed", r.Changed ? "1" : "0");
        Row(w, "fact", "replace_attempts", r.ReplaceAttempts.ToString(Inv));
        Row(w, "fact", "error", r.Error ?? "");
        foreach (var n in r.Notes) Row(w, "warn", n);
        return r.Ok ? 0 : 4;
    }

    /// <summary>同じiniに違う鍵を1つずつ<paramref name="count"/>回書く。2つのプロセスで同時に動かし、書いた値が失われないかを見る。</summary>
    /// <param name="tag">プロセスを区別する名前。節<c>[hammer]</c>に<c>&lt;tag&gt;.&lt;i&gt; = &lt;tag&gt;-&lt;i&gt;</c>を書く。</param>
    /// <param name="startAtUnixMs">書き始める時刻（UTCのUnix時間。ミリ秒）。2つのプロセスの書き始めをそろえる。</param>
    /// <returns>0 = すべて書けた / 3 = 本物の場所を指していた / 4 = 1回でも失敗した。</returns>
    public static int Hammer(TextWriter w, string path, string tag, int count, long startAtUnixMs)
    {
        if (Refuse(path)) return 3;
        while (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() < startAtUnixMs) Thread.Sleep(1);
        int ok = 0, failed = 0;
        for (var i = 0; i < count; i++)
        {
            var r = SettingsFile.Update(path, [IniEdit.Set("hammer", tag + "." + i.ToString(Inv),
                                                           tag + "-" + i.ToString(Inv))]);
            if (r.Ok) ok++;
            else
            {
                failed++;
                Row(w, "warn", r.Error ?? "");
            }
        }
        Row(w, "fact", "ok", ok.ToString(Inv));
        Row(w, "fact", "failed", failed.ToString(Inv));
        return failed == 0 ? 0 : 4;
    }

    /// <summary>iniを読み取り用に開いたまま<paramref name="holdMs"/>ミリ秒待つ。その間に別のプロセスがiniを置き換えられるかを見る。</summary>
    /// <param name="mode"><c>delete</c> = アプリが読むときと同じ<see cref="FileShare.Delete"/>付きで開く / <c>nodelete</c> = 付けずに開く。</param>
    public static int Hold(TextWriter w, string path, string mode, int holdMs)
    {
        FileShare share;
        if (mode == "delete") share = FileShare.ReadWrite | FileShare.Delete;
        else if (mode == "nodelete") share = FileShare.ReadWrite;
        else
        {
            Console.Error.WriteLine("delete か nodelete で指してください: " + mode);
            return 1;
        }
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, share);
        var first = new byte[Math.Min(16, (int)Math.Min(fs.Length, int.MaxValue))];
        _ = fs.Read(first, 0, first.Length);
        Row(w, "fact", "held", mode);
        w.Flush();
        Thread.Sleep(holdMs);
        // 待つ間にiniが置き換えられても開いていた側は古い中身を最後まで読める。読めたバイト数で確認する
        fs.Position = 0;
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        Row(w, "fact", "held_bytes", ms.Length.ToString(Inv));
        return 0;
    }

    /// <summary>iniを<see cref="SettingsCodec.Decode(IniDocument)"/>で読んだ値を1行ずつ出す。</summary>
    /// <returns>0 = 読めた、4 = 読めない。</returns>
    public static int Decode(TextWriter w, string path)
    {
        var read = SettingsFile.Read(path);
        Row(w, "fact", "exists", read.Exists ? "1" : "0");
        if (read.Doc is null) { Row(w, "fact", "error", read.Error ?? ""); return 4; }
        var d = SettingsCodec.Decode(read.Doc);
        Row(w, "fact", "notes", d.Value.Settings.Notes.Count.ToString(Inv));
        foreach (var n in d.Value.Settings.Notes) Row(w, "note", n.Key, n.Kind);
        foreach (var warn in d.Warnings) Row(w, "warn", warn);
        foreach (var line in SettingsCanon.Lines(d.Value)) Row(w, "decoded", line);
        return 0;
    }

    /// <summary>すべての鍵が既定値のiniをコメント付きで新しく作る。アプリが初めて保存するときに作るiniと同じ内容になる。</summary>
    /// <returns>0 = 作った、3 = 本物の場所を指していた、4 = 既にあるか書けなかった。</returns>
    public static int Init(TextWriter w, string path)
    {
        if (Refuse(path)) return 3;
        var full = SettingsCodec.ToIni(SettingsCodec.Decode("").Value);
        if (full.Problems.Count > 0)
        {
            foreach (var p in full.Problems) Row(w, "problem", p);
            return 4;
        }
        if (File.Exists(path))
        {
            Console.Error.WriteLine("作り先のiniが既にあります（上書きしません）: " + path);
            return 4;
        }
        var u = SettingsFile.Initialize(path, full.Text);
        Row(w, "fact", "written", u.Changed ? "1" : "0");
        Row(w, "fact", "error", u.Error ?? "");
        return u.Ok ? 0 : 4;
    }

    /// <summary><see cref="SettingsUpgrade.Run"/>を1回呼ぶ。</summary>
    /// <remarks>本番の表の<see cref="SettingsKey.OldDefaults"/>はすべて空なので、値が書き換わる動作を見るには<c>old:</c>で差し替える。</remarks>
    /// <param name="ops">
    /// <c>dist</c> / <c>dev</c> = 配布版か開発者版の既定値を使う。どちらかを必ず渡す
    /// <c>old:鍵=値|値…</c> = その鍵の過去の既定値を差し替える
    /// <c>wait=ミリ秒</c> = ロックを待つ上限
    /// </param>
    /// <returns>
    /// 0 = 終わった（変える所がなかった場合を含む）
    /// 1 = 引数が正しくない
    /// 3 = 本物の場所を指していた
    /// 4 = 書き換えられなかった
    /// </returns>
    public static int Upgrade(TextWriter w, string path, IReadOnlyList<string> ops)
    {
        if (Refuse(path)) return 3;
        bool? dist = null;
        TimeSpan? wait = null;
        var olds = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var op in ops)
        {
            if (op is "dist" or "dev") { dist = op == "dist"; continue; }
            if (op.StartsWith(WaitPrefix, StringComparison.Ordinal))
            {
                if (!int.TryParse(op[WaitPrefix.Length..], NumberStyles.None, Inv, out var ms))
                {
                    Console.Error.WriteLine("wait=はミリ秒の整数で指してください: " + op);
                    return 1;
                }
                wait = TimeSpan.FromMilliseconds(ms);
                continue;
            }
            var eq = op.IndexOf('=', StringComparison.Ordinal);
            if (!op.StartsWith(OldPrefix, StringComparison.Ordinal) || eq <= OldPrefix.Length)
            {
                Console.Error.WriteLine("dist / dev / old:鍵=値|値 / wait=ミリ秒 の形で指してください: " + op);
                return 1;
            }
            var name = op[OldPrefix.Length..eq];
            if (!SettingsLayout.Keys.Any(k => k.Name == name))
            {
                Console.Error.WriteLine("鍵の表に無い鍵です: " + name);
                return 1;
            }
            olds[name] = op[(eq + 1)..].Split('|');
        }
        if (dist is null)
        {
            Console.Error.WriteLine("dist か dev で既定のビルドを指してください。");
            return 1;
        }
        var keys = SettingsLayout.Keys.Select(k => olds.TryGetValue(k.Name, out var o) ? k with { OldDefaults = o } : k).ToList();
        var r = SettingsUpgrade.Run(path, keys, dist.Value, wait);
        Row(w, "fact", "ok", r.Ok ? "1" : "0");
        Row(w, "fact", "changed", r.Changed ? "1" : "0");
        Row(w, "fact", "error", r.Error ?? "");
        foreach (var k in r.Added) Row(w, "added", k);
        foreach (var (k, from, to) in r.Rewritten) Row(w, "rewritten", k, from, to);
        foreach (var n in SettingsUpgrade.ToNotes(r)) Row(w, "note", n.Warn ? "1" : "0", n.Text);
        return r.Ok ? 0 : 4;
    }

    /// <summary>鍵の表を1鍵ずつ出す。列は節・鍵・値の種類・値の入れ先・既定値・配布版の既定値・説明の有無。</summary>
    public static int Layout(TextWriter w)
    {
        foreach (var k in SettingsLayout.Keys)
            Row(w, "key", k.Section, k.Name, k.Kind.ToString(), k.Carrier.ToString(), k.Default, k.DefaultDistribution,
                k.Doc.Length > 0 ? "doc" : "nodoc");
        Row(w, "fact", "keys", SettingsLayout.Keys.Count.ToString(Inv));
        return 0;
    }

    private static bool TryParseOp(string op, out IniEdit edit)
    {
        edit = default;
        var remove = op.StartsWith(RemovePrefix, StringComparison.Ordinal);
        var body = remove ? op[RemovePrefix.Length..] : op;
        if (body.Length < 3 || body[0] != '[') return false;
        var close = body.IndexOf(']', StringComparison.Ordinal);
        if (close < 2) return false;
        var section = body[1..close];
        var rest = body[(close + 1)..];
        if (remove)
        {
            edit = IniEdit.Remove(section, rest);
            return true;
        }
        var eq = rest.IndexOf('=', StringComparison.Ordinal);
        if (eq < 1) return false;
        edit = IniEdit.Set(section, rest[..eq], rest[(eq + 1)..]);
        return true;
    }

    private static string? ReadFile(string path, out byte[] bytes)
    {
        bytes = [];
        try
        {
            bytes = File.ReadAllBytes(path);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }

    private static void Counts(TextWriter w, IniDocument doc)
    {
        Row(w, "fact", "bom", doc.HasBom ? "1" : "0");
        Row(w, "fact", "eol", doc.DominantEol == "\r\n" ? "crlf" : "lf");
        Row(w, "fact", "lines", doc.LineCount.ToString(Inv));
        Row(w, "fact", "keys", doc.KeyCount.ToString(Inv));
        Row(w, "fact", "headers", doc.HeaderCount.ToString(Inv));
        Row(w, "fact", "comments", doc.CommentCount.ToString(Inv));
        Row(w, "fact", "blanks", doc.BlankCount.ToString(Inv));
        Row(w, "fact", "unreadable", doc.UnreadableCount.ToString(Inv));
        Row(w, "fact", "orphan_keys", doc.OrphanKeyCount.ToString(Inv));
        foreach (var n in doc.Warnings) Row(w, "warn", n);
    }

    /// <summary>本物の記録や設定のある場所かexeのフォルダなら断る。配布版は本物のiniがexeのフォルダにある。</summary>
    private static bool Refuse(string path)
    {
        var exeDir = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        var dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        if (!RealDbGuard.IsRealPlace(path) && !string.Equals(dir, exeDir, StringComparison.OrdinalIgnoreCase))
            return false;
        Console.Error.WriteLine("本物の記録・設定のフォルダは受け付けません（一時フォルダのファイルを渡してください）: " + path);
        return true;
    }

    private static void Row(TextWriter w, params string[] cols) => w.WriteLine(string.Join('\t', cols));
}
