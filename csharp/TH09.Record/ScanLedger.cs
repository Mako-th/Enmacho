using System.Globalization;
using Microsoft.Data.Sqlite;
using TH09.Generated;

using ScanJobs = TH09.Generated.DbColumns.ReplayScanJobs;
using ScanItems = TH09.Generated.DbColumns.ReplayScanItems;

namespace TH09.Record;

/// <summary>リプレイ1本の走査の結果。</summary>
/// <param name="Status"><c>replay_scan_items.status</c>の値（<see cref="CaptureStatus"/>）。</param>
/// <param name="SessionId">記録したマッチ。残さなかったときは<c>null</c>。</param>
/// <param name="VerifyStatus">リプレイの中身と突き合わせた結果。突き合わせていなければ<c>null</c>。</param>
/// <param name="Error">失敗の理由。</param>
/// <param name="Health">記録の品質（鍵は<see cref="ScanLedger.HealthColumns"/>の列名）。0 = 記録した量が0、<c>NULL</c> = 値がない。鍵のない列は<c>NULL</c>で書く。</param>
public sealed record ScanItemResult(
    string Status,
    long? SessionId = null,
    string? VerifyStatus = null,
    long? GapCount = null,
    string? Error = null,
    IReadOnlyDictionary<string, long?>? Health = null);

/// <summary>走査の履歴（<c>replay_scan_jobs</c> / <c>replay_scan_items</c>）を書く。開いている間はほかのプロセスが本体DBにマッチを書けないようロックを持つ。</summary>
/// <remarks>
/// ロックは名前付きの<see cref="Mutex"/>で名前は<see cref="ExclusiveLocks"/>にある。名前が1文字でも違うと別のロックになり、監視と走査が同時に書けてしまう。
/// ロックは開くときに必ず取る。取れなければ開けない。取る処理は公開しない。ロックを取らずに書く方法を作らないため。
/// 同じプロセスで何度開いてもロックは1組で、最後の1つを閉じたときに返す。まとめて走査するとき（<c>--batch</c>）はリプレイごとに開くので、毎回取ると自分のロックに断られる。
/// <see cref="Mutex"/>は取ったスレッドでしか返せないので開くのも閉じるのも同じスレッドで行う。
/// </remarks>
public sealed class ScanLedger : IDisposable
{
    /// <summary>まだ終わっていない行の<c>status</c>。</summary>
    public const string StatusRunning = "running";

    /// <summary><see cref="StartItem"/>と<see cref="EndItem"/>が名前を指定して書く列。残りの列は全部<see cref="HealthColumns"/>になる。</summary>
    private static readonly string[] LedgerOwnColumns =
    [
        ScanItems.ItemId, ScanItems.JobId, ScanItems.ReplayId, ScanItems.StartedAt,
        ScanItems.EndedAt, ScanItems.Status, ScanItems.SessionId, ScanItems.VerifyStatus,
        ScanItems.GapCount, ScanItems.Attempt, ScanItems.Error,
    ];

    /// <summary>記録の品質の列（被弾窓の数・Layer 0のtick数など）。<c>status</c>が<c>captured</c>でも中身が空のことがあるのでDBに残して気づけるようにする。</summary>
    /// <remarks>
    /// 表に列を足すと自動で入る。
    /// この並びのまま<c>UPDATE</c>の列と値を組み立てるので外から書き換えられない型で公開する。
    /// </remarks>
    public static readonly IReadOnlyList<string> HealthColumns =
        ScanItems.All.Where(c => !LedgerOwnColumns.Contains(c, StringComparer.Ordinal)).ToArray();

    // このプロセスが持っているロック。変更するときは必ず`Gate`をロックする。
    // 1つのクラスにまとめないこと。まとめるとメンバーの宣言に`public`と`Mutex`が並び、ロックを公開していないかを調べる`csharp/tools/test_scan_ledger.py`が失敗する
    private static readonly object Gate = new();
    private static string? _heldWriterName;
    private static string? _heldScanName;
    private static Mutex? _heldWriter;
    private static Mutex? _heldScan;
    private static int _heldUsers;

    private readonly RecordDb _db;
    private bool _closed;

    private ScanLedger(RecordDb db) => _db = db;

    /// <summary>本体DBの接続。ロックを持っている間だけ使える。</summary>
    public SqliteConnection Connection => _db.Connection;

    /// <summary><c>replay_scan_items</c>の列の数。列の抜けがないかを検査で調べるために使う。</summary>
    public static int ItemColumnCount => LedgerOwnColumns.Length + HealthColumns.Count;


    /// <summary>ロックを取って本体DBを開く。ほかのプロセスが先に書いていれば<paramref name="log"/>に理由を出して<c>null</c>を返す。</summary>
    public static ScanLedger? Open(string dbPath, Action<string>? log = null) =>
        OpenWithLocks(dbPath, ExclusiveLocks.SessionWriter, ExclusiveLocks.ScanActive, log);

    /// <summary>本番で使うロックの名前か。検査がこの名前のロックを取ると利用者が動かしている監視や走査が止まる。</summary>
    public static bool IsRealLockName(string name) =>
        ExclusiveLocks.All.Contains(name, StringComparer.Ordinal);

    /// <summary>別の名前のロックで開く。検査が利用者の監視や走査を止めずに本物の書き込みを試すときに使う。</summary>
    /// <exception cref="ArgumentException">本番の名前を渡した。</exception>
    public static ScanLedger? OpenWithSpareLocks(string dbPath, string writerName, string scanName,
                                                 Action<string>? log = null)
    {
        foreach (var name in new[] { writerName, scanName })
        {
            if (!IsRealLockName(name)) continue;
            throw new ArgumentException(
                "検査用の名前しか受け付けません（本物のロックを握ると、"
                + "動いている監視・走査・watcherを実際に止めてしまう）: " + name);
        }
        return OpenWithLocks(dbPath, writerName, scanName, log);
    }

    /// <summary>指定した名前のロックを取って開く。</summary>
    /// <remarks>本番の名前かどうかを調べないので公開しない。外からは<see cref="Open"/>か<see cref="OpenWithSpareLocks"/>を使う。</remarks>
    internal static ScanLedger? OpenWithLocks(string dbPath, string writerName, string scanName,
                                              Action<string>? log)
    {
        // このプロセスで最初に開いたか。2回目以降なら終わっていないマッチは自分のプロセスが書いている途中かもしれないので閉じない
        var tookWriterLock = false;
        lock (Gate)
        {
            if (_heldWriterName is null)
            {
                var writer = TakeLock(writerName);
                if (writer is null)
                {
                    // nullだけでは呼び出し側に理由が分からないのでここで出す
                    log?.Invoke("別のプロセスが同じDBへマッチを書いています"
                                + "（監視をOFFにするか、走査を止めてから実行してください）");
                    return null;
                }
                // 走査中の印を取れなくても続ける。Replay保存監視がスロットのリプレイを登録してしまうだけでマッチの記録には影響しない
                var scan = TakeLock(scanName);
                if (scan is null)
                    log?.Invoke("警告: 走査中の印を立てられません。"
                                + "watcherがスロットを登録するかもしれません。");
                _heldWriterName = writerName;
                _heldScanName = scanName;
                _heldWriter = writer;
                _heldScan = scan;
                tookWriterLock = true;
            }
            else if (!string.Equals(_heldWriterName, writerName, StringComparison.Ordinal)
                     || !string.Equals(_heldScanName, scanName, StringComparison.Ordinal))
            {
                // 別の名前なのに前のロックのまま続けると検査用と本番のどちらで排他しているのか分からなくなる
                throw new InvalidOperationException(
                    $"このプロセスは既に別の名前でロックを持っている（{_heldWriterName} / {_heldScanName}）");
            }
            _heldUsers++;
        }

        RecordDb? db = null;
        try
        {
            db = RecordDb.OpenReadWrite(dbPath);
            // 新しいバージョンのアプリが作ったDBなら例外で断る
            SchemaVersion.PrepareAsWriter(db, log);
            // ロックを取れたので、ほかに書いているプロセスはない。残っている`running`は前の監視か走査が閉じずに終わったマッチ
            if (tookWriterLock) StaleSessions.CloseAll(db.Connection, log);
            return new ScanLedger(db);
        }
        catch (Exception)
        {
            // ロックを返してから例外を投げる。持ったままだとこのプロセスが終わるまで誰も書けない
            db?.Dispose();
            ReleaseOne();
            throw;
        }
    }

    /// <summary>ロックを取る。ほかで使われていれば待たずに<c>null</c>を返す。</summary>
    /// <remarks>同じ名前の<see cref="Mutex"/>がすでにあれば（<c>createdNew</c>が<c>false</c>）使われているとみなす。このときは所有していないので<c>ReleaseMutex</c>を呼ばない。呼ぶと例外になる。</remarks>
    private static Mutex? TakeLock(string name)
    {
        Mutex? m = null;
        try
        {
            m = new Mutex(true, name, out var createdNew);
            if (createdNew) return m;
            m.Dispose();
            return null;
        }
        catch (Exception) // 権限がない、名前が長すぎるなど。取れなかったとみなす
        {
            m?.Dispose();
            return null;
        }
    }


    /// <summary>走査が動いているか。</summary>
    /// <remarks>
    /// Replay保存監視がスロット（<c>th9_NN.rpy</c>）を無視するために使う。走査中のスロットは何度も書き換わるので登録すると<c>replay_paths</c>に余分な行が増える。
    /// 走査は後から始まることもあるので起動時に1回だけでなく毎回調べる。
    /// </remarks>
    public static bool ScanIsActive() => IsSignalled(ExclusiveLocks.ScanActive);

    /// <summary>ほかのプロセスが本体DBにマッチを書いているか。ロックは取らない。</summary>
    /// <remarks>
    /// 走査の前に大きいLayer 0をバックアップするのでその前に調べる。後で<see cref="Open"/>に断られるとバックアップの時間が無駄になる。
    /// 調べた後にほかのプロセスが書き始めることもある。最後に決めるのは<see cref="Open"/>。
    /// </remarks>
    public static bool WriterIsBusy() => IsSignalled(ExclusiveLocks.SessionWriter);

    /// <summary>ほかのプロセスが書いていて走査を始められないときに利用者に表示する文。</summary>
    public static readonly string WriterBusyReason =
        "エラー: 別のプロセスが同じDBへマッチを書いています。" + ((char)10).ToString()
        + "       GUIの「監視」をOFFにするか、走査を止めてから実行してください。";

    /// <summary>その名前の<see cref="Mutex"/>があるかどうか。調べられなければ<c>false</c>。</summary>
    /// <remarks>
    /// <c>new Mutex(false, name)</c>で調べてはいけない。なければ作ってしまい、持っている間はReplay保存監視が「走査中」と間違えてスロットの登録を見送り続ける。
    /// 名前を渡せるのは検査のため。公開しない理由は<see cref="OpenWithLocks"/>と同じ。
    /// </remarks>
    internal static bool IsSignalled(string name)
    {
        try
        {
            if (!Mutex.TryOpenExisting(name, out var found)) return false;
            found.Dispose();
            return true;
        }
        catch (Exception) // 権限がない、名前が長すぎるなど。使われていないとみなす
        {
            return false;
        }
    }

    /// <summary>開いている数を1つ減らして最後の1つならロックを返す。</summary>
    private static void ReleaseOne()
    {
        lock (Gate)
        {
            if (_heldWriterName is null) return;
            if (--_heldUsers > 0) return;
            GiveBack(_heldWriter);
            GiveBack(_heldScan);
            _heldWriter = null;
            _heldScan = null;
            _heldWriterName = null;
            _heldScanName = null;
        }
    }

    private static void GiveBack(Mutex? m)
    {
        if (m is null) return;
        try
        {
            m.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // 取ったスレッドとは別のスレッドから閉じられた。返せないのでハンドルだけ閉じる。プロセスが終わればOSが解放する
        }
        finally
        {
            m.Dispose();
        }
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        try { _db.Dispose(); }
        finally { ReleaseOne(); }
    }


    /// <summary>今の時刻を秒までと時差の付いた形（<c>yyyy-MM-ddTHH:mm:ss+09:00</c>）で返す。</summary>
    public static string NowIso() =>
        DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);

    /// <summary>走査の作業を1つ始めて<c>job_id</c>を返す。</summary>
    public long StartJob(string? speedSetting, string? note) =>
        InsertReturningId(
            $"INSERT INTO {ScanJobs.Table}"
            + $"({ScanJobs.StartedAt},{ScanJobs.Status},{ScanJobs.SpeedSetting},{ScanJobs.Note})"
            + " VALUES($0,$1,$2,$3)",
            [NowIso(), StatusRunning, speedSetting, note]);

    public void EndJob(long jobId, string status) =>
        Run($"UPDATE {ScanJobs.Table} SET {ScanJobs.EndedAt}=$0,{ScanJobs.Status}=$1"
            + $" WHERE {ScanJobs.JobId}=$2",
            [NowIso(), status, jobId]);

    /// <summary>リプレイ1本の走査を始めて<c>item_id</c>を返す。</summary>
    public long StartItem(long jobId, long replayId, int attempt) =>
        InsertReturningId(
            $"INSERT INTO {ScanItems.Table}"
            + $"({ScanItems.JobId},{ScanItems.ReplayId},{ScanItems.StartedAt},"
            + $"{ScanItems.Status},{ScanItems.Attempt})"
            + " VALUES($0,$1,$2,$3,$4)",
            [jobId, replayId, NowIso(), StatusRunning, (long)attempt]);

    /// <summary>リプレイ1本の走査を終える。</summary>
    /// <remarks>記録の品質も同じ<c>UPDATE</c>で書く。文を分けると途中で止まったときに「終わったのに品質がない」行が残る。</remarks>
    public void EndItem(long itemId, ScanItemResult r)
    {
        var columns = new List<string>
        {
            ScanItems.EndedAt, ScanItems.Status, ScanItems.SessionId,
            ScanItems.VerifyStatus, ScanItems.GapCount, ScanItems.Error,
        };
        var values = new List<object?>
        {
            NowIso(), r.Status, r.SessionId, r.VerifyStatus, r.GapCount, r.Error,
        };
        foreach (var name in HealthColumns)
        {
            columns.Add(name);
            values.Add(r.Health is not null && r.Health.TryGetValue(name, out var v) ? v : null);
        }
        var sets = string.Join(",", columns.Select((c, i) => c + "=$" + i.ToString(CultureInfo.InvariantCulture)));
        values.Add(itemId);
        Run($"UPDATE {ScanItems.Table} SET {sets}"
            + $" WHERE {ScanItems.ItemId}=${values.Count - 1}", values);
    }


    private void Run(string sql, IReadOnlyList<object?> values)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = sql;
        Bind(cmd, values);
        cmd.ExecuteNonQuery();
    }

    private long InsertReturningId(string sql, IReadOnlyList<object?> values)
    {
        using var cmd = _db.Connection.CreateCommand();
        // INSERTとidの取得を1つのコマンドにする。分けると、間に同じ接続で別の行が追加されたときにその行のidになる
        cmd.CommandText = sql + "; SELECT last_insert_rowid();";
        Bind(cmd, values);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void Bind(SqliteCommand cmd, IReadOnlyList<object?> values)
    {
        for (var i = 0; i < values.Count; i++)
            cmd.Parameters.AddWithValue("$" + i.ToString(CultureInfo.InvariantCulture),
                                        values[i] ?? DBNull.Value);
    }
}
