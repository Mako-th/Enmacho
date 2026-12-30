using System.Globalization;

namespace TH09.Record;

/// <summary>履歴の整理（<see cref="HistoryMaintenance"/>）の計画を出したり実行したりする検査用のコマンド。</summary>
/// <remarks>
/// <see cref="PlanFlag"/>は読むだけなので本物の本体DBも指定できる。<see cref="PruneFlag"/>は実際に消すので本物の場所は断る。
/// 出力はタブ区切り。主な行:
/// <c>protected</c> = 消さないと決めたマッチ
/// <c>category</c> = マッチの番号と区分（<c>abrep</c> = 中断したプレイかリプレイの再生）
/// <c>plan</c> = 消すマッチ。消す順に並べる
/// <c>final</c> = 最終スコアの自己ベスト
/// <c>scanned</c> = 走査したリプレイとマッチの対応
/// <c>protected</c>と<c>scanned</c>の番号は小さい順に並べる。
/// </remarks>
public static class HistoryPruneDump
{
    public const string PlanFlag = "--history-plan";

    public const string PruneFlag = "--history-prune";

    public const string NoLayer0 = SessionDeleteDump.NoLayer0;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>計画を出す。0 = 出した、1 = 本体DBを開けない。</summary>
    public static int RunPlan(TextWriter w, string dbPath, int keepAbortedReplay, int keepCompleted)
    {
        ArgumentNullException.ThrowIfNull(w);
        using var db = RecordDb.OpenReadOnly(dbPath);
        if (db is null)
        {
            Console.Error.WriteLine("本体DBを読み取り専用で開けません: " + dbPath);
            return 1;
        }
        WritePlan(w, db, keepAbortedReplay, keepCompleted);
        return 0;
    }

    /// <summary>計画を作ってそのまま消す。0 = 処理が終わった、1 = 本体DBがないか開けない、3 = 本物の場所なので断った。</summary>
    /// <remarks>消すときに例外が出ても0を返し、例外を<c>raised</c>の行に出す。</remarks>
    public static int RunPrune(TextWriter w, string dbPath, string? layer0Path,
                               int keepAbortedReplay, int keepCompleted)
    {
        ArgumentNullException.ThrowIfNull(w);
        if (HistoryMaintenance.PointsAtRealData(dbPath, layer0Path))
        {
            Console.Error.WriteLine("本物の記録のフォルダは受け付けません（合成の対を渡してください）: "
                                    + dbPath + " / " + (layer0Path ?? NoLayer0));
            return 3;
        }
        if (!File.Exists(dbPath))
        {
            Console.Error.WriteLine("本体DBがありません: " + dbPath);
            return 1;
        }
        PrunePlan plan;
        using (var ro = RecordDb.OpenReadOnly(dbPath))
        {
            if (ro is null)
            {
                Console.Error.WriteLine("本体DBを読み取り専用で開けません: " + dbPath);
                return 1;
            }
            plan = WritePlan(w, ro, keepAbortedReplay, keepCompleted);
        }
        Row(w, "fact", "real_main_db", Paths.Default.MainDb);
        Row(w, "fact", "real_layer0_db", Paths.Default.Layer0Db);
        var logs = new List<string>();
        try
        {
            // 検査用のDBに書いているプロセスはない。利用者が監視を動かしていても断らないようにする
            var r = HistoryMaintenance.Delete(dbPath, layer0Path, plan.ToDelete, logs.Add, () => false);
            foreach (var line in logs) Row(w, "log", line);
            Row(w, "result",
                "deleted=" + Join(r.Deleted),
                "layer0_rows=" + r.Layer0Rows.ToString(Inv),
                "tombstoned=" + Join(r.Tombstoned),
                "without_tombstone=" + Join(r.WithoutTombstone),
                "running=" + Join(r.Running));
        }
        catch (Exception exc)
        {
            foreach (var line in logs) Row(w, "log", line);
            Row(w, "raised", exc.GetType().Name, exc.Message.Replace("\n", "\\n", StringComparison.Ordinal));
        }
        Row(w, "end");
        return 0;
    }

    private static PrunePlan WritePlan(TextWriter w, RecordDb db, int keepAbortedReplay, int keepCompleted)
    {
        var c = db.Connection;
        var plan = HistoryMaintenance.Plan(c, keepAbortedReplay, keepCompleted);
        Row(w, "keep", keepAbortedReplay.ToString(Inv), keepCompleted.ToString(Inv));
        Row(w, "protected", Join(plan.Protected.Order().ToList()));
        foreach (var sid in plan.AbortedOrReplay) Row(w, "category", sid.ToString(Inv), "abrep");
        foreach (var sid in plan.Completed) Row(w, "category", sid.ToString(Inv), "completed");
        Row(w, "plan", Join(plan.ToDelete));
        foreach (var f in SessionProtection.FinalScoreBests(c))
            Row(w, "final", Num(f.Mode), Num(f.Character), Num(f.Difficulty), f.Score.ToString(Inv),
                f.Source, Num(f.SessionId), Num(f.ReplayId));
        var links = SessionProtection.Scanned(c);
        Row(w, "scanned", Join(links.ReplacedReplayIds.Order().ToList()),
            string.Join(",", links.ReplayBySession.OrderBy(x => x.Key)
                                 .Select(x => x.Key.ToString(Inv) + ":" + x.Value.ToString(Inv))));
        return plan;
    }

    private static string Num(long? v) => v is long x ? x.ToString(Inv) : "~";

    private static string Join(IReadOnlyList<long> values) =>
        values.Count == 0 ? "" : string.Join(",", values.Select(v => v.ToString(Inv)));

    private static void Row(TextWriter w, params string[] cells) =>
        w.Write(string.Join("\t", cells) + "\n");
}
