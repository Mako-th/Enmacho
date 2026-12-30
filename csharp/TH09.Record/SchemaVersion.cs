using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.Sqlite;
using TH09.Generated;

namespace TH09.Record;

/// <summary>本体DBの形式番号を1つ進める手順。</summary>
/// <param name="To">進めた後の番号。手順表の先頭が2で1つずつ増える。</param>
/// <param name="What">何をする手順かの短い説明。失敗したときに利用者に見せる。</param>
/// <param name="Apply">表の変更。渡されたトランザクションの中で行う。番号の更新も同じトランザクションに入る。</param>
public sealed record SchemaStep(int To, string What, Action<SqliteConnection, SqliteTransaction> Apply);

/// <summary>DBの形式番号をどう処理したか。</summary>
public enum SchemaOutcome
{
    /// <summary>何も変えなかった。</summary>
    Unchanged,

    /// <summary>番号0のDBが今の定義と同じ形だったので今の番号を付けた。</summary>
    Stamped,

    /// <summary>番号0のままにした。形が今の定義と違ったか番号を書き込めなかった。</summary>
    StampSkipped,

    /// <summary>手順を1つ以上実行して番号を進めた。</summary>
    Migrated,

    /// <summary>別のプロセスが番号を進めた。<see cref="SchemaVersion.PrepareWithoutLock"/>だけが返す。</summary>
    AdvancedByOther,
}

/// <param name="Before">処理する前の番号。</param>
/// <param name="After">処理した後の番号。番号を付けなかったら<paramref name="Before"/>と同じ。</param>
public sealed record SchemaPrepared(int Before, int After, SchemaOutcome Outcome);

/// <summary>本体DBの形式が合わず書き込めないときの例外。<see cref="Exception.Message"/>は利用者にそのまま見せる文。</summary>
public class RecordSchemaException : InvalidOperationException
{
    public RecordSchemaException(string message) : base(message) { }

    public RecordSchemaException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>DBの形式番号が今のコードより新しいので書き込みを断る例外。</summary>
/// <remarks>画面が英語の文に番号を入れられるようにプロパティでも渡す。</remarks>
public sealed class SchemaTooNewException : RecordSchemaException
{
    public SchemaTooNewException(int dbVersion, int codeVersion)
        : base(SchemaVersion.TooNewMessage(dbVersion, codeVersion))
    {
        DbVersion = dbVersion;
        CodeVersion = codeVersion;
    }

    public int DbVersion { get; }

    public int CodeVersion { get; }
}

/// <summary>DBの形式番号が古く、書き手のロックを取れないため更新もできなかったときの例外。</summary>
public sealed class SchemaNotUpgradedException : RecordSchemaException
{
    public SchemaNotUpgradedException(int dbVersion, int codeVersion)
        : base(SchemaVersion.NotUpgradedMessage(dbVersion, codeVersion))
    {
        DbVersion = dbVersion;
        CodeVersion = codeVersion;
    }

    public int DbVersion { get; }

    public int CodeVersion { get; }
}

/// <summary>本体DBの形式番号（<c>PRAGMA user_version</c>）を調べて古い形のDBを今の形に進める。</summary>
/// <remarks>
/// アプリの自動更新はexeだけを入れ替える。古いDBには新しいexeが使う列がなく読み取りに失敗するので、番号を見て列を足す手順を順に実行する。
/// 書き込む処理は先に次のどちらかを呼ぶ。読むだけの処理は番号を見ない。
/// 書き手のロックを持つ処理（<see cref="SessionWriter"/>・<see cref="ScanLedger"/>）: <see cref="PrepareAsWriter"/>
/// ロックを持たない処理（<see cref="ReplayRegistrar"/>・<see cref="HistoryMaintenance.Delete"/>・<see cref="ReplayMaintenance.Delete"/>・<see cref="ReplayOwnership"/>・開発用のコマンド）: <see cref="PrepareWithoutLock"/>
/// 番号0は番号を付け始める前のDB。今の定義と同じ形のときだけ番号を付ける。列が足りないDBに番号を付けると列を足す手順が実行されなくなるため。
/// Layer 0は行ごとに形式を記録しているので対象外。
/// </remarks>
public static class SchemaVersion
{
    /// <summary>形式を進める手順。先頭は1番から2番へ進める手順。</summary>
    /// <remarks>手順を足すときは同じ変更を<c>RecordSchema</c>の定義にも入れる。新しく作るDBでは手順を実行しないため。</remarks>
    public static readonly IReadOnlyList<SchemaStep> Steps = [];

    /// <summary>今のコードの形式番号。手順の数で決まる。</summary>
    public static int Current => CurrentOf(Steps);

    internal static int CurrentOf(IReadOnlyList<SchemaStep> steps) => steps.Count + 1;

    /// <summary>DBが新しすぎるときの文。<c>{0}</c>はDBの番号、<c>{1}</c>は今のコードの番号。</summary>
    /// <remarks>アプリ本体の英訳の表（<c>En.Replay.cs</c>）がこの文を鍵にしているので変えるときは英訳の表も直す。</remarks>
    public const string TooNewTemplate =
        "本体DBが新しいバージョンのアプリで更新されているため書き込めません（DBの形式番号は{0} / このバージョンが扱える形式番号は{1}）。"
        + "アプリを最新バージョンに更新してから再度実行してください。";

    public static string TooNewMessage(int dbVersion, int codeVersion) =>
        string.Format(CultureInfo.InvariantCulture, TooNewTemplate, dbVersion, codeVersion);

    /// <summary>古いDBを更新できなかったときの文。番号の入れ方と英訳の表の扱いは<see cref="TooNewTemplate"/>と同じ。</summary>
    public const string NotUpgradedTemplate =
        "本体DBの形式を更新できませんでした（DBの形式番号は{0} / このバージョンの形式番号は{1}）。"
        + "監視または走査の終了後に再度実行してください。";

    public static string NotUpgradedMessage(int dbVersion, int codeVersion) =>
        string.Format(CultureInfo.InvariantCulture, NotUpgradedTemplate, dbVersion, codeVersion);

    /// <summary>別のプロセスが形式を進め終えるのを待つ上限（ミリ秒）。</summary>
    /// <remarks>手順は短い表の変更だけなので数秒で足りると見込んだ値（測っていない）。</remarks>
    public const int LockWaitLimitMs = 3000;

    /// <summary>ロックを取り直して番号を読み直す間隔（ミリ秒）。</summary>
    private const int LockPollMs = 50;

    public static string StampSkippedLine(int fatalCount) =>
        "本体DBの形式番号は付けませんでした（今の定義と違う所が" + fatalCount.ToString(CultureInfo.InvariantCulture)
        + "件あります）。これまでどおり動かします。";

    public static int Read(SqliteConnection conn)
    {
        ArgumentNullException.ThrowIfNull(conn);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>手順表の番号が2から1つずつ増えているかを検証する。</summary>
    /// <remarks>ずれていると番号とDBの実際の形が食い違うので手順を実行する前に例外にする。</remarks>
    public static void Validate(IReadOnlyList<SchemaStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        for (var i = 0; i < steps.Count; i++)
        {
            if (steps[i].To != i + 2)
                throw new InvalidDataException("手順表の番号が並びと合いません: " + (i + 2).ToString(CultureInfo.InvariantCulture)
                                               + "番目のはずが" + steps[i].To.ToString(CultureInfo.InvariantCulture) + "番");
        }
    }

    /// <summary>DBの番号が今のコードより新しければ例外にする。</summary>
    /// <returns>DBの番号。</returns>
    public static int RefuseIfNewer(SqliteConnection conn, IReadOnlyList<SchemaStep>? steps = null)
    {
        var current = CurrentOf(steps ?? Steps);
        var have = Read(conn);
        if (have > current) throw new SchemaTooNewException(have, current);
        return have;
    }

    /// <summary>書き手のロックを持たない処理が書き込む前に呼ぶ。古いDBなら一時的にロックを取って今の形に進める。</summary>
    /// <remarks>
    /// DBの番号によって動作が違う。
    /// 今のコードより新しい: <see cref="SchemaTooNewException"/>を投げる
    /// 今のコードと同じか0: 何もしない。0のDBに番号も付けない
    /// 1以上で今のコードより古い: 書き手のロックを取って手順を実行し、ロックを返す
    /// ロックを取れなければ、ロックを持っている監視か走査が形式を進めているとみなして<paramref name="maxWaitMs"/>まで待つ。それでも古ければ<see cref="SchemaNotUpgradedException"/>を投げる。
    /// 待つ間は呼び出したスレッドを止める。<see cref="Mutex"/>は取ったスレッドでしか返せないので途中でスレッドを切り替えない。
    /// 足りない表と索引は作らない。必要なら続けて<see cref="Schema.EnsureShape"/>を呼ぶ。
    /// </remarks>
    /// <param name="writerLockName">取るロックの名前。<c>null</c>なら本物の書き手のロック。検査では別の名前を渡す。</param>
    /// <param name="steps">検査で使う手順表。<c>null</c>なら<see cref="Steps"/>。</param>
    public static SchemaPrepared PrepareWithoutLock(RecordDb db, Action<string>? log = null,
                                                    string? writerLockName = null,
                                                    IReadOnlyList<SchemaStep>? steps = null,
                                                    int maxWaitMs = LockWaitLimitMs)
    {
        ArgumentNullException.ThrowIfNull(db);
        steps ??= Steps;
        Validate(steps);
        var conn = db.Connection;
        var current = CurrentOf(steps);
        var before = RefuseIfNewer(conn, steps);
        if (before == 0 || before == current) return new SchemaPrepared(before, before, SchemaOutcome.Unchanged);

        var lockName = writerLockName ?? ExclusiveLocks.SessionWriter;
        var clock = Stopwatch.StartNew();
        var waiting = false;
        while (true)
        {
            var held = SessionWriter.TakeLock(lockName);
            if (held is not null)
            {
                try
                {
                    // ロックを取るまでの間に別のプロセスが進めていたら残りの手順だけを実行する
                    var now = RefuseIfNewer(conn, steps);
                    if (now == 0 || now >= current)
                        return new SchemaPrepared(before, now, now == before ? SchemaOutcome.Unchanged : SchemaOutcome.AdvancedByOther);
                    return new SchemaPrepared(before, RunSteps(conn, steps, now), SchemaOutcome.Migrated);
                }
                finally
                {
                    SessionWriter.GiveBack(held);
                }
            }
            if (clock.ElapsedMilliseconds >= maxWaitMs) break;
            if (!waiting) log?.Invoke("本体DBの形式を進める書き手のロックを別のプロセスが持っています。進め終わるのを待ちます。");
            waiting = true;
            Thread.Sleep(LockPollMs);
            var seen = RefuseIfNewer(conn, steps);
            if (seen >= current) return new SchemaPrepared(before, seen, SchemaOutcome.AdvancedByOther);
        }
        throw new SchemaNotUpgradedException(Read(conn), current);
    }

    /// <summary>新しく作ったDBに今の番号を付ける。番号が0でなければ何もしない。</summary>
    /// <remarks>形を定義と比べずに付けるので作って表をそろえた直後のDBだけに使う。別のプロセスが同時に付けても同じ番号になる。</remarks>
    public static void StampNewlyCreated(RecordDb db)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (Read(db.Connection) != 0) return;
        RecordDb.Exec(db.Connection, "PRAGMA user_version=" + Current.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>書き手のロックを持つ処理が書き込む前に呼び、DBを今の形に進める。</summary>
    /// <remarks>
    /// 1. 番号が今のコードより新しければ例外にする
    /// 2. 番号が1以上なら残りの手順を順に実行する
    /// 3. 足りない表と索引を作る。上の2で足す列を索引が使うことがあるので2より後に行う
    /// 4. 番号が0なら形を定義と比べ、同じなら今の番号を付ける。この比較は足りない表を違いに数えないので3より後に行う
    /// 手順は1つずつ別のトランザクションで実行する。失敗した手順は取り消され、番号は1つ前の手順のものになる。
    /// 4で番号を書き込めなくてもログに出して続ける。次に開いたときにもう一度付ける。
    /// </remarks>
    /// <param name="steps">検査で使う手順表。<c>null</c>なら<see cref="Steps"/>。</param>
    public static SchemaPrepared PrepareAsWriter(RecordDb db, Action<string>? log = null,
                                                 IReadOnlyList<SchemaStep>? steps = null)
    {
        ArgumentNullException.ThrowIfNull(db);
        steps ??= Steps;
        Validate(steps);
        var conn = db.Connection;
        var current = CurrentOf(steps);
        var before = Read(conn);
        if (before > current) throw new SchemaTooNewException(before, current);

        var at = before >= 1 ? RunSteps(conn, steps, before) : before;

        Schema.EnsureShape(db);

        if (before == 0)
        {
            var fatal = Schema.Compare(Schema.ReferenceShapes(), Schema.Shapes(db)).Fatal.Count;
            if (fatal > 0)
            {
                log?.Invoke(StampSkippedLine(fatal));
                return new SchemaPrepared(before, 0, SchemaOutcome.StampSkipped);
            }
            try
            {
                RecordDb.Exec(conn, "PRAGMA user_version=" + current.ToString(CultureInfo.InvariantCulture));
            }
            catch (SqliteException exc)
            {
                log?.Invoke("警告: 本体DBの形式番号を付けられませんでした（次に開くときにもう一度付けます）: " + exc.Message);
                return new SchemaPrepared(before, 0, SchemaOutcome.StampSkipped);
            }
            return new SchemaPrepared(before, current, SchemaOutcome.Stamped);
        }
        return new SchemaPrepared(before, at, at == before ? SchemaOutcome.Unchanged : SchemaOutcome.Migrated);
    }

    /// <summary>番号が<paramref name="before"/>より大きい手順を順に実行し、終わった後の番号を返す。</summary>
    private static int RunSteps(SqliteConnection conn, IReadOnlyList<SchemaStep> steps, int before)
    {
        var at = before;
        foreach (var step in steps.Where(s => s.To > before))
        {
            RunStep(conn, step, at);
            at = step.To;
        }
        return at;
    }

    private static void RunStep(SqliteConnection conn, SchemaStep step, int from)
    {
        try
        {
            using var tx = conn.BeginTransaction();
            step.Apply(conn, tx);
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "PRAGMA user_version=" + step.To.ToString(CultureInfo.InvariantCulture);
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
        catch (Exception exc)
        {
            var n = CultureInfo.InvariantCulture;
            throw new RecordSchemaException(
                "本体DBの形式番号を" + from.ToString(n) + "から" + step.To.ToString(n) + "へ進められませんでした（"
                + step.What + "）。DBは番号" + from.ToString(n) + "のままです。詳細: " + exc.Message, exc);
        }
    }
}
