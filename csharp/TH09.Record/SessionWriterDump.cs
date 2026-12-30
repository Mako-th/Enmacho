namespace TH09.Record;

/// <summary><see cref="SessionWriter"/>を検査用のDBと検査用の名前のロックで開いてみるコマンド。</summary>
public static class SessionWriterDump
{
    public const string Flag = "--session-writer";

    /// <returns>0 = 開けた、1 = 引数が正しくないか本物の場所を指していた、3 = ほかの書き手がいる。</returns>
    public static int Run(TextWriter w, string dbPath, string writerLock)
    {
        ArgumentNullException.ThrowIfNull(w);
        if (SessionWriter.IsRealLockName(writerLock))
        {
            Console.Error.WriteLine(
                "検査用の名前しか受け付けません（本物のロックを握ると、"
                + "動いている監視・走査を実際に止めてしまう）: " + writerLock);
            return 1;
        }

        if (RealDbGuard.Refuses(RealDbGuard.FileRefusal(dbPath))) return 1;

        var logs = new List<string>();
        using var writer = SessionWriter.OpenWithSpareLock(dbPath, writerLock, logs.Add);
        foreach (var line in logs) Row(w, "log", line);
        if (writer is null) return 3;

        Row(w, "opened", "1");
        Row(w, "tables", writer.Connection.Database);
        return 0;
    }

    private static void Row(TextWriter w, params string[] cells) =>
        w.Write(string.Join("\t", cells) + "\n");
}
