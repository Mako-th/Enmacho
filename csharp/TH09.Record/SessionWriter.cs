using Microsoft.Data.Sqlite;
using TH09.Generated;

namespace TH09.Record;

/// <summary>監視が本体DBにマッチを書くための接続。閉じるまで書き手のロックを持ち続ける。</summary>
/// <remarks>
/// ロックは<see cref="Open"/>の中で取る。コンストラクターを公開していないのでロックを取らずに書ける接続は作れない。
/// 取るのは書き手のロックだけ。監視は走査ではないので走査中を表すロックは取らない。
/// <see cref="Mutex"/>は取ったスレッドでしか手放せないので開いたスレッドで<see cref="Dispose"/>する。
/// </remarks>
public sealed class SessionWriter : IDisposable
{
    private readonly RecordDb _db;
    private readonly Mutex _heldWriter;
    private bool _closed;

    private SessionWriter(RecordDb db, Mutex heldWriter)
    {
        _db = db;
        _heldWriter = heldWriter;
    }

    public SqliteConnection Connection => _db.Connection;

    /// <summary>本体DBを書き込み用に開く。ほかのプロセスが書いていれば<c>null</c>。DBの形式が今のコードより新しければ例外になる。</summary>
    public static SessionWriter? Open(string dbPath, Action<string>? log = null) =>
        OpenWithLock(dbPath, ExclusiveLocks.SessionWriter, log);

    public static bool IsRealLockName(string name) =>
        ExclusiveLocks.All.Contains(name, StringComparer.Ordinal);

    /// <summary>検査用の名前のロックで開く。本物のロックの名前を渡すとDBを開く前に例外にする。</summary>
    public static SessionWriter? OpenWithSpareLock(string dbPath, string writerName,
                                                   Action<string>? log = null)
    {
        if (IsRealLockName(writerName))
            throw new ArgumentException(
                "検査用の名前しか受け付けません（本物のロックを握ると、"
                + "動いている監視・走査を実際に止めてしまう）: " + writerName);
        return OpenWithLock(dbPath, writerName, log);
    }

    private static SessionWriter? OpenWithLock(string dbPath, string writerName, Action<string>? log)
    {
        var heldWriter = TakeLock(writerName);
        if (heldWriter is null)
        {
            log?.Invoke("別のプロセスが同じDBへマッチを書いています");
            return null;
        }

        RecordDb? db = null;
        try
        {
            db = RecordDb.OpenReadWrite(dbPath);
            // 形式が今のコードより新しいDBなら例外になる。扱えないDBの行をCloseAllで書き換えないように先に調べる
            SchemaVersion.PrepareAsWriter(db, log);
            // ロックを取れたのでほかに書いているプロセスはない。残っているrunningは前の書き手が閉じずに終わったマッチ
            StaleSessions.CloseAll(db.Connection, log);
            return new SessionWriter(db, heldWriter);
        }
        catch
        {
            db?.Dispose();
            GiveBack(heldWriter);
            throw;
        }
    }

    /// <summary>書き手のロックを待たずに取る。同じ名前のロックが既にあるか作れなければ<c>null</c>。</summary>
    internal static Mutex? TakeLock(string name)
    {
        Mutex? mutex = null;
        try
        {
            mutex = new Mutex(true, name, out var createdNew);
            if (createdNew) return mutex;
            mutex.Dispose();
            return null;
        }
        catch
        {
            mutex?.Dispose();
            return null;
        }
    }

    internal static void GiveBack(Mutex mutex)
    {
        try
        {
            mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // 取ったスレッドとは別のスレッドから返した。所有権は手放せないがプロセスが終わればOSが解放する
        }
        finally
        {
            mutex.Dispose();
        }
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        try { _db.Dispose(); }
        finally { GiveBack(_heldWriter); }
    }
}
