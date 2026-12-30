namespace TH09.Shell.Data;

/// <summary>マッチの日時。</summary>
/// <param name="At">日時。分からなければnull。</param>
/// <param name="HasTime">時刻があるかどうか。なければ日付だけ。</param>
/// <param name="FromReplay">日時の出どころ。<c>true</c> = リプレイ、<c>false</c> = <c>sessions.started_at</c>。</param>
internal readonly record struct SessionWhenValue(DateTime? At, bool HasTime, bool FromReplay);

/// <summary>統計・履歴・詳細画面に出すマッチの日時を決める。</summary>
/// <remarks>
/// 走査で記録したマッチの<c>sessions.started_at</c>は走査した時刻で、プレイした日時ではない。そのためリプレイが紐付いていればリプレイタブと同じ決め方（<see cref="ReplayListQuery.ResolvePlayedAt"/>）でリプレイの日時を使う。
/// リプレイの日時を読めないときは紐付けの種類で分ける。走査の紐付けなら日時なしにする。推測の紐付けなら<c>started_at</c>が実際に記録した時刻なのでそれを使う。
/// 紐付けが2本以上あれば走査の紐付け、確度の高いもの、<c>replay_id</c>の小さいものの順で1本を選ぶ。統計のSQL（<see cref="TH09.Record.ScanLink.PrimaryReplaySql"/>）と同じリプレイを選ぶため。
/// </remarks>
internal sealed class SessionWhen
{
    private readonly Dictionary<long, (bool Scan, string? Date, string? Mtime)> _by = [];

    /// <summary>マッチ1つの日時を決める。</summary>
    /// <param name="startedAt"><c>sessions.started_at</c>の文字列。</param>
    /// <param name="linked">リプレイが紐付いているか。</param>
    /// <param name="scanLinked">走査で付けた紐付けか。</param>
    public static SessionWhenValue Resolve(string? startedAt, bool linked, bool scanLinked,
                                           string? replayDate, string? mtime)
    {
        if (linked)
        {
            var (at, hasTime) = ReplayListQuery.ResolvePlayedAt(replayDate, mtime);
            if (at is not null || scanLinked) return new SessionWhenValue(at, hasTime, true);
        }
        return new SessionWhenValue(ReplayListQuery.ParseMtime(startedAt), true, false);
    }

    public SessionWhenValue For(long sessionId, string? startedAt)
        => _by.TryGetValue(sessionId, out var x)
            ? Resolve(startedAt, true, x.Scan, x.Date, x.Mtime)
            : Resolve(startedAt, false, false, null, null);

    /// <summary>紐付けを読み、日時に使うリプレイをマッチごとに1本選ぶ。</summary>
    public static SessionWhen Load(TH09.Analysis.AnalysisDb db)
    {
        var pick = new Dictionary<long, (long Replay, bool Scan, double Confidence)>();
        TrackerDb.ForEachRow(db, RecordKinds.SqlLinks, r =>
        {
            var sid = r.GetInt64(0);
            var rid = r.GetInt64(1);
            var scan = RecordKinds.IsScanLink(TrackerDb.StringOrNull(r, 2));
            // 確度がNULLの紐付けは最後にする。SQLiteの降順でもNULLは最後になる
            var confidence = TrackerDb.DoubleOrNull(r, 3) ?? double.NegativeInfinity;
            if (!pick.TryGetValue(sid, out var have)
                || (scan && !have.Scan)
                || (scan == have.Scan && confidence > have.Confidence)
                || (scan == have.Scan && confidence == have.Confidence && rid < have.Replay))
                pick[sid] = (rid, scan, confidence);
        });

        var wanted = new HashSet<long>(pick.Values.Select(v => v.Replay));
        var dates = new Dictionary<long, (string? Date, string? Mtime)>();
        if (wanted.Count > 0)
            TrackerDb.ForEachRow(db, SqlReplayDates, r =>
            {
                var id = r.GetInt64(0);
                if (wanted.Contains(id))
                    dates[id] = (TrackerDb.StringOrNull(r, 1), TrackerDb.StringOrNull(r, 2));
            });

        var me = new SessionWhen();
        foreach (var (sid, (rid, scan, _)) in pick)
        {
            dates.TryGetValue(rid, out var d);
            me._by[sid] = (scan, d.Date, d.Mtime);
        }
        return me;
    }

    public const string SqlReplayDates = """
        SELECT r.replay_id,
               r.replay_date,
               r.mtime
          FROM replays r
        """;
}
