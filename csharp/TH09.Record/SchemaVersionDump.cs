using System.Globalization;

namespace TH09.Record;

/// <summary><see cref="SchemaVersion"/>を合成したDBで動かす検査用のコマンド（<c>--schema-version</c>）。</summary>
/// <remarks>
/// 本番の手順表は空なので表<c>fake_step_番号</c>を作るだけの偽の手順を使う。
/// <c>--fake-steps N</c>: 偽の手順の数
/// <c>--fail-at K</c>: 番号Kへ進める手順を表を作った後に失敗させる。取り消されることと番号が進まないことを見るため
/// <c>--unlocked --writer-lock 名前</c>: <see cref="SchemaVersion.PrepareAsWriter"/>の代わりに<see cref="SchemaVersion.PrepareWithoutLock"/>を動かす
/// <c>--wait-ms</c>: ロックを待つ上限
/// 本物の記録がある場所と本物のロックの名前は断る。本物のロックを取ると動いている監視や走査が止まるため。
/// </remarks>
public static class SchemaVersionDump
{
    public const string Flag = "--schema-version";

    /// <param name="unlockedLock"><see cref="SchemaVersion.PrepareWithoutLock"/>に渡すロックの名前。<c>null</c>なら<see cref="SchemaVersion.PrepareAsWriter"/>を動かす。</param>
    /// <param name="waitMs">ロックを待つ上限（ミリ秒）。<paramref name="unlockedLock"/>があるときだけ使う。</param>
    /// <returns>
    /// 0 = 実行できた
    /// 1 = 引数の誤り
    /// 3 = 本物の記録がある場所か本物のロックの名前を指定した
    /// 4 = DBの形式番号の処理が例外で終わった。理由を<c>refused</c>の行に出す
    /// </returns>
    public static int Run(TextWriter w, string dbPath, int fakeSteps, int failAt,
                          string? unlockedLock = null, int waitMs = SchemaVersion.LockWaitLimitMs)
    {
        ArgumentNullException.ThrowIfNull(w);
        if (unlockedLock is not null && SessionWriter.IsRealLockName(unlockedLock))
        {
            Console.Error.WriteLine("検査用のロックの名前しか受け付けません（本物のロックを握ると、動いている監視・走査を止めてしまう）: "
                                    + unlockedLock);
            return 3;
        }
        if (RealDbGuard.IsRealPlace(dbPath))
        {
            Console.Error.WriteLine("本物の記録がある場所は受け付けません（合成のDBを渡してください）: " + dbPath);
            return 3;
        }
        if (fakeSteps < 0 || failAt < 0)
        {
            Console.Error.WriteLine("--fake-steps と --fail-at は0以上で指してください");
            return 1;
        }

        var steps = new List<SchemaStep>();
        for (var k = 2; k <= fakeSteps + 1; k++)
        {
            var to = k;
            steps.Add(new SchemaStep(to, "偽の手順" + to.ToString(CultureInfo.InvariantCulture), (conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "CREATE TABLE fake_step_" + to.ToString(CultureInfo.InvariantCulture) + "(x INTEGER)";
                cmd.ExecuteNonQuery();
                if (to == failAt) throw new InvalidOperationException("偽の手順が失敗しました");
            }));
        }

        var logs = new List<string>();
        using var db = RecordDb.OpenReadWrite(dbPath);
        try
        {
            var done = unlockedLock is null
                ? SchemaVersion.PrepareAsWriter(db, logs.Add, steps)
                : SchemaVersion.PrepareWithoutLock(db, logs.Add, unlockedLock, steps, waitMs);
            foreach (var line in logs) Row(w, "log", line);
            Row(w, "before", done.Before.ToString(CultureInfo.InvariantCulture));
            Row(w, "after", done.After.ToString(CultureInfo.InvariantCulture));
            Row(w, "outcome", done.Outcome.ToString());
            LockRow(w, unlockedLock);
            return 0;
        }
        catch (RecordSchemaException exc)
        {
            foreach (var line in logs) Row(w, "log", line);
            Row(w, "refused", exc.Message);
            LockRow(w, unlockedLock);
            return 4;
        }
    }

    /// <summary>同じ名前のロックをもう一度取れるかを出す。</summary>
    /// <remarks>プロセスが終わるとOSがロックを解放するので、返し忘れは同じプロセスの中でしか分からない。</remarks>
    private static void LockRow(TextWriter w, string? name)
    {
        if (name is null) return;
        var again = SessionWriter.TakeLock(name);
        Row(w, "lock-after", again is null ? "held" : "free");
        if (again is not null) SessionWriter.GiveBack(again);
    }

    private static void Row(TextWriter w, params string[] cells) =>
        w.Write(string.Join("\t", cells) + "\n");
}
