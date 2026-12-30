using Microsoft.Data.Sqlite;

using Replays = TH09.Generated.DbColumns.Replays;

namespace TH09.Record;

/// <summary>リプレイの所有の指定を変えた結果。</summary>
/// <param name="Missing"><c>replays</c>に行がなかった<c>replay_id</c>。</param>
/// <param name="Changed">値が変わった件数。</param>
/// <param name="Unchanged">行はあるが元から同じ値だった件数。</param>
/// <param name="WithoutSide">「自分だが側は不明」（<see cref="ReplayOwnership.OwnUnknownSide"/>）になった件数。元からその値だったものも含む。側が不明なリプレイは統計に入らないので利用者に知らせる。</param>
public sealed record ReplayOwnershipResult(IReadOnlyList<long> Requested, IReadOnlyList<long> Missing,
                                           int Changed, int Unchanged, int WithoutSide = 0);

/// <summary>リプレイが自分のものかを利用者の指定で変える（<c>replays.own_override</c>に書く）。</summary>
/// <remarks>
/// 値の意味は<see cref="ReplayOwn"/>を参照。
/// 自動判定の結果（<c>owner_side</c>）は書き換えない。書き換えると指定を取り消したときに自動判定へ戻せなくなる。<c>is_own</c>も書き換えない。
/// リプレイの登録（<see cref="ReplayRegistrar"/>）は<c>own_override</c>を書かないので「リプレイの一括登録」や再走査をしても利用者の指定は消えない。
/// 書き手のロックは取らない。このロックは<c>sessions</c>に書くものどうしの排他で、このクラスは<c>replays</c>にしか書かないため。古い形式のDBを更新するときだけ<see cref="SchemaVersion.PrepareWithoutLock"/>が一時的に取る。
/// </remarks>
public static class ReplayOwnership
{
    /// <summary>他人のリプレイ。</summary>
    public const int Foreign = 0;

    public const int OwnP1 = 1;

    public const int OwnP2 = 2;

    /// <summary>自分のリプレイだが側は不明。</summary>
    public const int OwnUnknownSide = ReplayOwn.OwnUnknownSide;

    /// <summary><c>own_override</c>に書いてよい値か。</summary>
    public static bool IsValid(int? value) => value is null or Foreign or OwnP1 or OwnP2 or OwnUnknownSide;

    /// <summary><c>own_override</c>を<paramref name="value"/>にする。</summary>
    /// <param name="value"><c>null</c>なら自動判定に戻す。0〜3の意味は<see cref="ReplayOwn"/>を参照。</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/>が<c>null</c>と0〜3のどれでもない。</exception>
    /// <exception cref="FileNotFoundException">本体DBがない。</exception>
    public static ReplayOwnershipResult SetOverride(string mainDb, IReadOnlyList<long> replayIds,
                                                    int? value, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(mainDb);
        ArgumentNullException.ThrowIfNull(replayIds);
        // ほかの数を書くとReplayOwn.Ofが他人とみなすので間違いに気付けない
        if (!IsValid(value))
            throw new ArgumentOutOfRangeException(
                nameof(value), value,
                "own_overrideに書けるのはnull / " + Foreign + " / " + OwnP1 + " / " + OwnP2 + " / "
                + OwnUnknownSide + "だけです。");
        return Apply(mainDb, replayIds, _ => value, "所有の覆し", log);
    }

    /// <summary>リプレイを自分のものにする。側（1Pか2P）はリプレイごとに決める。</summary>
    /// <remarks>
    /// 次の順に調べて最初に決まった側を書く。
    /// 1. 利用者が既に指定した側（<c>own_override</c>が1か2）
    /// 2. 人が操作している側（<see cref="ReplayStages.HumanSideOf(long?, string?)"/>）。Story / ExtraとCPU相手のMatchで決まる
    /// 3. 自動判定の側（<c>owner_side</c>が1か2）
    /// どれでも決まらなければ<see cref="OwnUnknownSide"/>を書く。
    /// </remarks>
    public static ReplayOwnershipResult MarkOwn(string mainDb, IReadOnlyList<long> replayIds,
                                                Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(mainDb);
        ArgumentNullException.ThrowIfNull(replayIds);
        return Apply(mainDb, replayIds, row =>
        {
            if (row.OwnOverride is OwnP1 or OwnP2) return (int)row.OwnOverride;
            return ReplayStages.HumanSideOf(row.Mode, row.DecodedJson)
                   ?? (row.OwnerSide is OwnP1 or OwnP2 ? (int)row.OwnerSide : OwnUnknownSide);
        }, "自分指定", log);
    }

    private sealed record Row(long? OwnOverride, long? OwnerSide, long? Mode, string? DecodedJson);

    /// <summary><paramref name="pick"/>がリプレイごとに決めた値を<c>own_override</c>に書く。</summary>
    private static ReplayOwnershipResult Apply(string mainDb, IReadOnlyList<long> replayIds,
                                               Func<Row, int?> pick, string what, Action<string>? log)
    {
        if (replayIds.Count == 0)
            return new ReplayOwnershipResult([], [], 0, 0);
        // OpenReadWriteはファイルがないと空のDBを作るので先に調べる
        if (!File.Exists(mainDb))
            throw new FileNotFoundException("本体DBがありません: " + mainDb, mainDb);

        using var db = RecordDb.OpenReadWrite(mainDb);
        var c = db.Connection;
        // 新しい形式のDBなら断る。古い形式なら更新してから書く
        SchemaVersion.PrepareWithoutLock(db);
        using var tx = c.BeginTransaction();

        var missing = new List<long>();
        var changed = 0;
        var unchanged = 0;
        var withoutSide = 0;
        foreach (var rid in replayIds)
        {
            int? now;
            int? value;
            // UPDATEの結果だけでは「行がない」と「元から同じ値」を区別できないので先に読む
            using (var read = c.CreateCommand())
            {
                read.CommandText = $"SELECT {Replays.OwnOverride},{Replays.OwnerSide},{Replays.Mode},"
                                 + $"{Replays.DecodedJson} FROM {Replays.Table}"
                                 + $" WHERE {Replays.ReplayId}=$0";
                read.Parameters.AddWithValue("$0", rid);
                using var r = read.ExecuteReader();
                if (!r.Read()) { missing.Add(rid); continue; }
                now = r.IsDBNull(0) ? null : (int)r.GetInt64(0);
                value = pick(new Row(r.IsDBNull(0) ? null : r.GetInt64(0),
                                     r.IsDBNull(1) ? null : r.GetInt64(1),
                                     r.IsDBNull(2) ? null : r.GetInt64(2),
                                     r.IsDBNull(3) ? null : r.GetString(3)));
            }
            if (value is OwnUnknownSide) withoutSide++;
            if (now == value) { unchanged++; continue; }
            using (var write = c.CreateCommand())
            {
                write.CommandText = $"UPDATE {Replays.Table} SET {Replays.OwnOverride}=$1"
                                  + $" WHERE {Replays.ReplayId}=$0";
                write.Parameters.AddWithValue("$0", rid);
                write.Parameters.AddWithValue("$1", value is int v ? v : DBNull.Value);
                changed += write.ExecuteNonQuery();
            }
        }
        tx.Commit();

        if (missing.Count > 0)
            log?.Invoke(what + "で見つからなかったreplay_idが" + missing.Count + "件あります: "
                        + string.Join(",", missing));
        return new ReplayOwnershipResult(replayIds, missing, changed, unchanged, withoutSide);
    }
}
