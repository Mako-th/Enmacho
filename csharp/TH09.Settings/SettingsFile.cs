namespace TH09.Settings;

/// <summary><see cref="SettingsFile.Read"/>の結果。</summary>
/// <param name="Doc">読んだ内容。ファイルがなければ空の文書。読めないかUTF-8でなければ<c>null</c>。</param>
/// <param name="Exists">ファイルがあるかどうか。読めなくてもファイルがあれば<c>true</c>。</param>
/// <param name="Error">読めなかった理由。</param>
public sealed record SettingsReadResult(IniDocument? Doc, bool Exists, string? Error);

/// <summary><see cref="SettingsFile.Update"/>の結果。</summary>
/// <param name="Ok">成功したかどうか。変える所がなくて書かなかったときも<c>true</c>。</param>
/// <param name="Changed">ファイルを書き換えたか。</param>
/// <param name="ReplaceAttempts">ファイルの置き換えを試した回数。置き換えまで進まなければ0。</param>
/// <param name="Notes">重複した鍵の警告と<see cref="Refused"/>の内容。</param>
public sealed record SettingsUpdateResult(bool Ok, bool Changed, int ReplaceAttempts, string? Error,
                                          IReadOnlyList<string> Notes)
{
    /// <summary>行わなかった書き換えと理由（重複した鍵の削除）。</summary>
    public IReadOnlyList<string> Refused { get; init; } = [];
}

/// <summary>iniファイルを読み書きする。iniを開くのはこのクラスだけ。</summary>
/// <remarks>
/// アプリ本体と子プロセスが同じiniに書く。前に読んだ全文で上書きするとほかのプロセスの変更が消える。
/// そのため<see cref="Update"/>はロックを取ってから今のファイルを読み直し、指定された行だけを書き換える。同じ鍵を続けて書いたら後の値が残る。
/// 読むときはロックを取らない。<see cref="FileShare.Delete"/>を付けて開くので読んでいる間でもほかのプロセスがファイルを置き換えられる。
/// </remarks>
public static class SettingsFile
{
    public static readonly TimeSpan DefaultLockWait = TimeSpan.FromSeconds(10);

    /// <summary>ファイルの置き換えを試す回数の既定値。ほかのプロセスが読んでいる間は失敗することがあるのでやり直す。</summary>
    public const int DefaultReplaceAttempts = 10;

    private const int RetryDelayMs = 30;
    private const int ReadAttempts = 5;

    /// <summary>設定ファイルの名前。</summary>
    /// <remarks>ほかのファイルにはこの名前を直接書かず<see cref="Paths.SettingsFileName"/>を使う。コードにこの名前とファイルに書き込む処理の両方があるソースは検査で落ちる。</remarks>
    public const string DefaultFileName = "EnmaCho.ini";

    private static readonly System.Text.UTF8Encoding Utf8NoBom = new(false);

    public static string LockPathOf(string iniPath) => iniPath + ".lock";

    /// <summary>コメント付きの全文でiniを新しく作る。既にあれば何もしない（<see cref="SettingsUpdateResult.Changed"/>が<c>false</c>）。</summary>
    /// <remarks>既にあるかはロックを取ってから調べる。ほかのプロセスが先に作ったiniを上書きしないため。</remarks>
    public static SettingsUpdateResult Initialize(string path, string fullText, TimeSpan? lockWait = null)
    {
        ArgumentNullException.ThrowIfNull(fullText);
        return Update(path, [], lockWait, newFileText: fullText);
    }

    public static string TempPathOf(string iniPath) => iniPath + ".tmp";

    /// <summary>ロックを取らずに読む。ファイルがなければ空の文書を返す。</summary>
    public static SettingsReadResult Read(string path)
    {
        string? last = null;
        for (var attempt = 0; attempt < ReadAttempts; attempt++)
        {
            try
            {
                var bytes = ReadBytes(path);
                if (bytes is null) return new SettingsReadResult(IniDocument.Empty(), false, null);
                var doc = IniDocument.Parse(bytes);
                return doc is null
                    ? new SettingsReadResult(null, true, "UTF-8として読み込めません")
                    : new SettingsReadResult(doc, true, null);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                last = e.Message;
                Thread.Sleep(RetryDelayMs);
            }
        }
        return new SettingsReadResult(null, true, "読み込めません: " + last);
    }

    /// <summary>今のiniを読み直して<paramref name="edits"/>の行だけを書き換える。</summary>
    /// <remarks>
    /// 1. ロックを取る
    /// 2. iniを読み直す。UTF-8として読めなければ書かずに失敗を返す
    /// 3. 行を書き換える。中身が変わらなければファイルに書かずに終わる
    /// 4. 新しい全文を<c>.tmp</c>に書く
    /// 5. iniを<c>.tmp</c>で置き換える。失敗したら少し待ってやり直す
    /// 置き換えられなければ<c>.tmp</c>を消して元のiniを残す。元のiniがなくなっていたら<c>.tmp</c>を残す。
    /// </remarks>
    /// <param name="newFileText">iniがまだないときに書き換えの元にする全文（コメント付き）。iniがあれば使わない。</param>
    public static SettingsUpdateResult Update(string path, IReadOnlyList<IniEdit> edits,
                                              TimeSpan? lockWait = null, int replaceAttempts = DefaultReplaceAttempts,
                                              string? newFileText = null)
    {
        ArgumentNullException.ThrowIfNull(edits);
        foreach (var e in edits)
        {
            var bad = e.Validate();
            if (bad is not null) return Fail(bad);
        }
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full);
        try
        {
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }
        catch (UnauthorizedAccessException)
        {
            return Fail(NotWritable(full));
        }
        catch (IOException e)
        {
            return Fail("フォルダを作れません: " + e.Message);
        }

        using var gate = FileLock.Take(LockPathOf(full), lockWait ?? DefaultLockWait, out var denied);
        if (gate is null) return Fail(denied ? NotWritable(full) : LockBusy);
        return UpdateLocked(full, edits, replaceAttempts, newFileText);
    }

    /// <summary>今のiniを読み直して<paramref name="rewrite"/>で書き換える。iniがなければ何もしない。</summary>
    /// <remarks>
    /// 説明文の行を足すなど<see cref="Update"/>ではできない書き換えに使う。
    /// iniがあるかはロックを取る前にも調べる。iniがないのにロックファイルを作ったり待ったりしないため。
    /// </remarks>
    /// <param name="rewrite">文書を書き換える関数。成功なら<c>null</c>、書けない形なら理由を返す。理由を返したらファイルには書かない。</param>
    public static SettingsUpdateResult Rewrite(string path, Func<IniDocument, string?> rewrite,
                                               TimeSpan? lockWait = null, int replaceAttempts = DefaultReplaceAttempts)
    {
        ArgumentNullException.ThrowIfNull(rewrite);
        var full = Path.GetFullPath(path);
        var noop = new SettingsUpdateResult(true, false, 0, null, []);
        if (!File.Exists(full)) return noop;

        using var gate = FileLock.Take(LockPathOf(full), lockWait ?? DefaultLockWait, out var denied);
        if (gate is null) return Fail(denied ? NotWritable(full) : LockBusy);
        if (!File.Exists(full)) return noop;
        return RewriteLocked(full, doc => (rewrite(doc), []), replaceAttempts, null);
    }

    private static SettingsUpdateResult UpdateLocked(string full, IReadOnlyList<IniEdit> edits, int replaceAttempts,
                                                     string? newFileText) =>
        RewriteLocked(full, doc =>
        {
            var applied = doc.Apply(edits);
            return (applied.Error, applied.Refused);
        }, replaceAttempts, newFileText);

    private static SettingsUpdateResult RewriteLocked(string full,
                                                      Func<IniDocument, (string? Error, IReadOnlyList<string> Refused)> change,
                                                      int replaceAttempts, string? newFileText)
    {
        byte[]? current;
        try { current = ReadBytes(full); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Fail("読み込めません: " + e.Message);
        }
        // iniがなければ空の文書から始めるので変えた行しかないiniになる。残りの鍵の行も要る呼び出し元は元にする文書をnewFileTextで渡す
        var doc = current is null
            ? (newFileText is null ? IniDocument.Empty() : IniDocument.Parse(Utf8NoBom.GetBytes(newFileText)))
            : IniDocument.Parse(current);
        if (doc is null) return Fail("UTF-8として読み込めないため、書き込みません");

        var applied = change(doc);
        if (applied.Error is not null) return Fail(applied.Error);
        var notes = doc.Warnings.Concat(applied.Refused).ToList();

        var next = doc.ToBytes();
        // ファイルがなく書く行もなければ空のファイルを作らない
        var same = current is null ? next.Length == 0 : current.AsSpan().SequenceEqual(next);
        if (same) return new SettingsUpdateResult(true, false, 0, null, notes) { Refused = applied.Refused };

        var tmp = TempPathOf(full);
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096,
                                           FileOptions.WriteThrough))
            {
                fs.Write(next);
                fs.Flush(true);
            }
            var attempts = 0;
            while (true)
            {
                attempts++;
                try
                {
                    // File.Moveの上書きは読み手がFileShare.Deleteで開いていてもアクセス拒否になる。File.Replaceなら置き換えられる
                    // File.Replaceは置き換える先がないと失敗する。途中で利用者がiniを消すこともあるので毎回調べる
                    if (File.Exists(full)) File.Replace(tmp, full, null);
                    else File.Move(tmp, full);
                    return new SettingsUpdateResult(true, true, attempts, null, notes) { Refused = applied.Refused };
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    if (attempts >= replaceAttempts)
                        return new SettingsUpdateResult(false, false, attempts, "置き換えられません: " + e.Message, notes);
                    Thread.Sleep(RetryDelayMs);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Fail("書き込めません: " + e.Message);
        }
        finally
        {
            // 置き換えに失敗して元のiniもなくなっていたら中身は.tmpにしか残っていないので消さない
            if (File.Exists(full))
            {
                try { File.Delete(tmp); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static SettingsUpdateResult Fail(string why) => new(false, false, 0, why, []);

    private const string LockBusy = "ロックを取得できません（別のプロセスが書き込み中です）";

    private static string NotWritable(string full) =>
        "このフォルダに書き込めません。Program Files以外の場所へ移動してください: " + Path.GetDirectoryName(full);

    /// <summary>ファイルの中身を返す。ファイルがなければ<c>null</c>。</summary>
    private static byte[]? ReadBytes(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                                          FileShare.ReadWrite | FileShare.Delete);
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            return ms.ToArray();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}
