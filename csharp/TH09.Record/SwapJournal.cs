using System.Diagnostics;
using System.Text;

namespace TH09.Record;

/// <summary>新規走査の結果を今のDBと入れ替える改名の記録と、途中で終わった入れ替えを元に戻す処理。</summary>
/// <remarks>
/// 1. 最初の改名の前に、行う改名の一覧をLayer 0のフォルダに書く（<see cref="Create"/>）
/// 2. 改名する
/// 3. すべて済んだら記録を消す
/// 途中で終わると記録が残る。次の起動か走査の前に<see cref="Recover"/>がそれを読んで片付ける。
/// どこまで進んだかは記録に書かずファイルがあるかで判断する。改名と記録の更新の間で強制終了されると食い違うため。
/// 入れ替えが終わるまで記録を開いたままにする。ほかのプロセスは記録を開けないので進行中の入れ替えを戻すことはない。
/// </remarks>
public static class SwapJournal
{
    public const string FileName = "layer0_swap_journal.txt";

    /// <summary>改名1つ。</summary>
    /// <param name="Install"><c>true</c> = 走査の結果を本来の名前にする改名、<c>false</c> = 今までのファイルを別の名前にする改名。</param>
    public sealed record Move(bool Install, string From, string To);

    public enum Result
    {
        /// <summary>記録がなかった。</summary>
        None,

        /// <summary>記録だけを消した。改名はすべて済んでいたか1つも始まっていなかった。</summary>
        Cleared,

        /// <summary>元へ戻して記録を消した。</summary>
        Restored,

        /// <summary>片付けられないので記録を残した。</summary>
        Pending,
    }

    private const string Head = "th09-swap 1";
    private const string Tail = "end";
    private const string InstallWord = "install";
    private const string RetireWord = "retire";

    private static readonly string[] Sidecars = ["-wal", "-shm"];
    private static readonly char Tab = (char)9;
    private static readonly char Lf = (char)10;

    public static string PathFor(string layer0Db) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(layer0Db))!, FileName);

    /// <summary>記録が残っているか。入れ替えの途中でも<c>true</c>になる。</summary>
    public static bool Pending(string layer0Db) => File.Exists(PathFor(layer0Db));

    /// <summary>記録を書き、開いたまま返す。ディスクに書き終えてから戻るので呼び出し側はその後で改名を始める。</summary>
    /// <remarks>返したストリームは入れ替えが終わるまで閉じない。パスは記録のあるフォルダからの相対パスで書く。フォルダごと移動した後でも元に戻せる。</remarks>
    public static FileStream Create(string journal, IReadOnlyList<Move> moves)
    {
        var dir = Path.GetDirectoryName(journal)!;
        var text = new StringBuilder(Head).Append(Lf);
        foreach (var m in moves)
        {
            text.Append(m.Install ? InstallWord : RetireWord).Append(Tab)
                .Append(Path.GetRelativePath(dir, m.From)).Append(Tab)
                .Append(Path.GetRelativePath(dir, m.To)).Append(Lf);
        }
        text.Append(Tail).Append(Lf);

        var stream = new FileStream(journal, FileMode.CreateNew, FileAccess.Write,
                                    FileShare.Read | FileShare.Delete);
        try
        {
            stream.Write(Encoding.UTF8.GetBytes(text.ToString()));
            stream.Flush(flushToDisk: true);
            return stream;
        }
        catch
        {
            File.Delete(journal);
            stream.Dispose();
            throw;
        }
    }

    /// <summary>改名する。ファイルが一時的に開かれていて失敗したら<paramref name="retry"/>の間やり直す。</summary>
    public static void MoveRetry(string from, string to, TimeSpan retry)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                File.Move(from, to);
                return;
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException
                                        && exc is not FileNotFoundException && clock.Elapsed < retry)
            {
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>済んだ改名を逆の順に戻す。</summary>
    /// <returns>すべて元に戻ったかどうか。</returns>
    /// <remarks>1つ戻せなければそこでやめる。続けるとLayer 0と本体DBの片方だけが戻ることがあるため。</remarks>
    /// <param name="why">戻せなかった理由。</param>
    public static bool TryUndo(IReadOnlyList<Move> moves, TimeSpan retry, out string why)
    {
        why = "";
        for (var i = moves.Count - 1; i >= 0; i--)
        {
            var m = moves[i];
            if (!Done(m)) continue;
            try
            {
                if (m.Install && !IsSidecar(m.To)) MoveStraySidecars(m.To, m.From, retry);
                MoveRetry(m.To, m.From, retry);
            }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
            {
                why = m.To + "（" + exc.Message + "）";
                return false;
            }
        }
        foreach (var m in moves)
        {
            // 別の名前にしたファイルが残っていれば戻っていない。本来の名前に別のファイルができて戻せなかった場合も当たる
            if (m.Install ? Done(m) : File.Exists(m.To))
            {
                why = "本来の名前に別のファイルがあります: " + m.To;
                return false;
            }
        }
        return true;
    }

    /// <summary>記録が残っていれば片付ける。</summary>
    /// <remarks>
    /// 改名がすべて済んでいるか1つも始まっていなければ記録だけを消す。途中なら元に戻す。
    /// 戻すファイルが開かれていれば何も動かさずに記録を残す。記録があったときは結果を<paramref name="say"/>に1行出す。
    /// </remarks>
    public static Result Recover(string layer0Db, Action<string> say)
    {
        ArgumentNullException.ThrowIfNull(say);
        var journal = PathFor(layer0Db);
        if (!File.Exists(journal)) return Result.None;
        try
        {
            // 共有をDeleteだけにするのは開いたまま記録を消すため。片付けている間はほかのプロセスが記録を開けない
            using var hold = new FileStream(journal, FileMode.Open, FileAccess.Read, FileShare.Delete);
            using var reader = new StreamReader(hold, Encoding.UTF8, false, 1024, leaveOpen: true);
            var lines = reader.ReadToEnd().Split(Lf);
            // 最後の行がなければ記録を書いている途中で終わっている。改名はその後に始めるので1つも行われていない
            if (lines.Length < 3 || lines[0] != Head || lines[^2] != Tail || lines[^1].Length != 0)
            {
                File.Delete(journal);
                say("書きかけの入れ替えの記録を消しました（ファイルは動かしていません）。");
                return Result.Cleared;
            }
            var dir = Path.GetDirectoryName(journal)!;
            var moves = new List<Move>();
            foreach (var line in lines[1..^2])
            {
                var cells = line.Split(Tab);
                if (cells.Length != 3 || (cells[0] != InstallWord && cells[0] != RetireWord))
                {
                    say("警告: 入れ替えの記録が読めないので、そのまま残します: " + journal);
                    return Result.Pending;
                }
                moves.Add(new Move(cells[0] == InstallWord,
                                   Path.GetFullPath(cells[1], dir), Path.GetFullPath(cells[2], dir)));
            }
            var installs = moves.Where(m => m.Install).ToList();
            if (installs.Count > 0
                && installs.All(m => !File.Exists(m.From) && (IsSidecar(m.From) || File.Exists(m.To))))
            {
                File.Delete(journal);
                say("前回の走査結果の入れ替えは済んでいました。記録を消しました。");
                return Result.Cleared;
            }
            if (!moves.Any(Done))
            {
                File.Delete(journal);
                say("前回の走査結果の入れ替えは始まっていませんでした。記録を消しました。");
                return Result.Cleared;
            }
            var held = moves.Where(Done).Select(m => m.To).FirstOrDefault(IsHeld);
            if (held is not null)
            {
                say("警告: 前回の走査結果の入れ替えを元に戻せません（開かれています: " + held
                    + "）。このアプリを開き直してください。");
                return Result.Pending;
            }
            if (!TryUndo(moves, TimeSpan.FromSeconds(5), out var why))
            {
                say("警告: 前回の走査結果の入れ替えを元に戻せません: " + why);
                return Result.Pending;
            }
            File.Delete(journal);
            say("警告: 前回の走査結果の入れ替えが途中で終わっていたので、元に戻しました。");
            return Result.Restored;
        }
        catch (FileNotFoundException)
        {
            return Result.None;
        }
        catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
        {
            say("警告: 前回の走査結果の入れ替えを片付けられません（ほかの処理が使っています）: " + exc.Message);
            return Result.Pending;
        }
    }

    /// <summary>その改名が済んでいて元に戻していないか。</summary>
    private static bool Done(Move m) => File.Exists(m.To) && !File.Exists(m.From);

    private static bool IsSidecar(string path) =>
        Sidecars.Any(s => path.EndsWith(s, StringComparison.OrdinalIgnoreCase));

    /// <summary>入れ替えた後に作られた-wal / -shmも一緒に戻す。残すと戻した古いDBの隣に別のDBの-walが並んでしまう。</summary>
    private static void MoveStraySidecars(string from, string to, TimeSpan retry)
    {
        foreach (var suffix in Sidecars)
        {
            if (File.Exists(from + suffix) && !File.Exists(to + suffix))
                MoveRetry(from + suffix, to + suffix, retry);
        }
    }

    private static bool IsHeld(string path)
    {
        try
        {
            using var probe = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
