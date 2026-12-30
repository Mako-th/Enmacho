using System.Diagnostics;
using Microsoft.Data.Sqlite;

namespace TH09.Record;

/// <summary>PBのプレイ（最終スコアが最も高い1本）の、面とラウンドの終わりごとの通しスコア。</summary>
/// <remarks>
/// CBはクリアボーナス。面をクリアすると通しスコアに加わる。
/// 未走査のリプレイから作ったときはCBの内訳もラウンドの区切りも分からないので<see cref="StageEndNet"/>と<see cref="RoundEndRaw"/>は空になる。
/// </remarks>
/// <param name="Source">そのプレイの出所。</param>
/// <param name="StageEndRaw">面ごとの終了時の通しスコア。CBを含む。</param>
/// <param name="StageEndNet">面ごとの終了時の通しスコアからその面のCBを引いた値。CBが分かった面だけ入る。</param>
/// <param name="RoundEndRaw">面の途中のラウンドの終了時の通しスコア。面の最後のラウンドは入らない。</param>
public sealed record PbRun(BestSource Source, IReadOnlyDictionary<long, long> StageEndRaw,
                           IReadOnlyDictionary<long, long> StageEndNet,
                           IReadOnlyDictionary<(long Stage, long Round), long> RoundEndRaw);

/// <summary>PBの1地点の値。</summary>
/// <param name="Value">CBを引いた値。<paramref name="NetKnown"/>が<c>false</c>ならCBを引いていない値で、勝った地点の比較には使えない。</param>
/// <param name="NetKnown">CBを引いた値が分かっているか。</param>
public sealed record PbValue(long Value, bool NetKnown, BestSource Source);

/// <summary>SB / PB / Target / WRのうち1項目の値と、いまの値との差。</summary>
/// <param name="Value">画面に出す値。Story / Extraはスコア、Matchは時間（フレーム）。勝った地点ではCBを足してある。<c>null</c>なら画面には0ではなく「—」と出る。</param>
/// <param name="Delta">いまの値からこの項目の値を引いた差。スコアは高い方、時間は長い方が良いので、プラスならいまの方が良い。地点が終わるまでは<c>null</c>。</param>
/// <param name="Source">値の出所。SBとPBだけ入る。</param>
/// <param name="UsedRound">TargetとWRで使った入力のラウンド。面全体の入力を使ったときは<c>null</c>。</param>
/// <param name="Fallback">TargetとWRで、そのラウンドの入力がなくほかの入力（手前のラウンドか面全体）を使ったか。</param>
public sealed record StreamCompareItem(string Kind, long? Value, long? Delta, BestSource? Source,
                                       long? UsedRound, bool Fallback);

/// <summary>配信パネルの1地点。地点は面の終わり・面の途中のラウンドの終わり・対戦の3種類。</summary>
/// <param name="Stage">面。Matchは<c>null</c>。</param>
/// <param name="Round">面の途中のラウンドの終わりならそのラウンド。面の終わりと対戦は<c>null</c>。面の最後のラウンドの終わりは面の終わりと同じ瞬間なので面の終わりの地点だけを作る。</param>
/// <param name="Running">まだ終わっていないかどうか。終わるまで差を出さない。</param>
/// <param name="Won">
/// 勝った地点とみなすかどうか。面の終わりは<c>stages.status</c>が<c>completed</c>なら勝ちとみなす。Matchは常に<c>false</c>。
/// 面の途中のラウンドの終わりも常に<c>false</c>。<c>stages.status</c>は面に1つしかなく、後で面が終わると途中のラウンドまで勝ったことになってしまうため。
/// </param>
/// <param name="Items">SB・PB・Target・WRの順。</param>
public sealed record StreamSpotRow(long? Stage, long? Round, long? Opponent, bool Running, bool Won,
                                   IReadOnlyList<StreamCompareItem> Items)
{
    /// <summary>値の種類。<c>true</c> = 時間（フレーム）、<c>false</c> = スコア。</summary>
    /// <remarks>面番号がないのはMatchの地点だけ。Story / Extraの面番号のない行は<see cref="StreamBests.BuildStoryStages"/>が除いている。</remarks>
    public bool IsTime => Stage is null;
}

/// <summary>配信パネルに出す1マッチ分の比較。</summary>
/// <param name="Character">自分のキャラ。Matchでは自分の側のキャラ（<see cref="LiveMatch.Me"/>）。</param>
/// <param name="Stages">Story / Extraの地点。Matchでは空。</param>
/// <param name="Match">対戦の地点。Story / Extraでは<c>null</c>。</param>
public sealed record StreamPanelView(long Session, long? Mode, long? Difficulty, long? Character,
                                     IReadOnlyList<StreamSpotRow> Stages, StreamSpotRow? Match);

/// <summary>配信パネルの計算に使うベストなどのキャッシュ。何度も描き直す側が1つ持って使い回す。</summary>
/// <remarks>どの値も表示中のマッチを除いて計算するので、そのマッチの記録が進んでも変わらない。ほかのマッチの削除や登録は<see cref="Lifetime"/>が過ぎて作り直したときに反映される。</remarks>
public sealed class StreamBestsCache
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(5);

    private readonly Dictionary<string, object?> _items = new(StringComparer.Ordinal);
    private (string Db, long Session, bool OwnOnly)? _scope;
    private long _enteredAt;

    /// <summary>中身を捨てて作り直し始めた回数。すべてのインスタンスの合計。検査が使う。</summary>
    public static int Builds { get; private set; }

    internal void Enter(string db, long session, bool ownOnly)
    {
        var scope = (db, session, ownOnly);
        if (_scope == scope && Stopwatch.GetElapsedTime(_enteredAt) < Lifetime) return;
        _items.Clear();
        _scope = scope;
        _enteredAt = Stopwatch.GetTimestamp();
        Builds++;
    }

    internal T Get<T>(string name, Func<T> make)
    {
        if (_items.TryGetValue(name, out var kept)) return (T)kept!;
        var made = make();
        _items[name] = made;
        return made;
    }
}

/// <summary>配信パネルに出すSB・PB・Target・WRと、いまの値との差を計算する。読むだけ。</summary>
/// <remarks>
/// SB = 同じ面と相手キャラの区間スコアの自己ベスト。Matchは同じ相手キャラとの最長ラウンド
/// PB = 最終スコアが最も高いプレイの同じ地点の通しスコア。Matchは相手キャラを問わない最長ラウンド
/// Target = 利用者が入力した目標
/// WR = 利用者が入力した世界記録
/// 差は必ずCB（クリアボーナス）を除いた値どうしで計算する。勝った地点では画面に出す値だけにCBを足す。
/// </remarks>
public static class StreamBests
{
    public const string KindSb = "SB";

    public const string KindPb = "PB";

    public const string KindTarget = "Target";

    public const string KindWr = "WR";

    /// <summary>4項目の名前。画面と設定の両方でこの順に並べる。</summary>
    /// <remarks><see cref="ComposeSpot"/>が行を作る順とそろえる。名前は隠す項目の設定（<see cref="ConfigStore.StreamPanelHiddenItemsKey"/>と<see cref="ConfigStore.PlayTabHiddenItemsKey"/>）にそのまま書かれる。</remarks>
    public static readonly string[] AllKinds = [KindSb, KindPb, KindTarget, KindWr];

    /// <summary>隠す項目を除いた、画面に出す項目。順は<see cref="AllKinds"/>と同じ。</summary>
    /// <remarks>知らない名前は無視する。手で編集した設定や古い設定でも動くようにするため。全部隠す指定なら空を返す。</remarks>
    /// <param name="hidden">隠す項目の名前。<c>null</c> = 何も隠さない。</param>
    public static IReadOnlyList<string> Visible(IReadOnlyList<string>? hidden)
    {
        if (hidden is null || hidden.Count == 0) return AllKinds;
        var set = new HashSet<string>(hidden, StringComparer.Ordinal);
        return [.. AllKinds.Where(k => !set.Contains(k))];
    }


    /// <summary>PBのプレイ（<see cref="SessionProtection.FinalScoreBests"/>が選ぶ1本）の地点ごとの値を読む。</summary>
    /// <param name="excludeSid">候補から外すマッチ。表示中のマッチを自分自身と比べないために渡す。</param>
    /// <param name="ownOnly">他人のリプレイを外すか。</param>
    /// <returns>当てはまるプレイがなければ<c>null</c>。</returns>
    public static PbRun? PlayerBestRun(SqliteConnection c, long? mode, long? character, long? difficulty,
                                       long? excludeSid = null, bool ownOnly = true)
    {
        ArgumentNullException.ThrowIfNull(c);
        SessionProtection.FinalScoreBest? fin = null;
        foreach (var f in SessionProtection.FinalScoreBests(c, ownOnly: ownOnly, excludeSid: excludeSid))
        {
            if (f.Mode != mode || f.Character != character || f.Difficulty != difficulty) continue;
            fin = f;
            break;
        }
        if (fin is null) return null;

        if (fin.Source is BestSource.Live or BestSource.Scan)
        {
            var sid = fin.SessionId!.Value;
            var idx = SelfBests.LoadClearBonusIndex(c);
            var stageOf = new Dictionary<long, long>();
            var stageEndRaw = new Dictionary<long, long>();
            var stageEndNet = new Dictionary<long, long>();
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT stage_record_id,stage_number,score_at_end,clear_bonus_id"
                                + " FROM stages WHERE session_id=$0 ORDER BY stage_record_id";
                cmd.Parameters.AddWithValue("$0", sid);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r.IsDBNull(1) || r.IsDBNull(2)) continue; // まだ終わっていない面
                    var srid = r.GetInt64(0);
                    var stage = r.GetInt64(1);
                    var end = r.GetInt64(2);
                    long? cbid = r.IsDBNull(3) ? null : r.GetInt64(3);
                    stageOf[srid] = stage;
                    stageEndRaw[stage] = end;
                    if (idx.Resolve(sid, cbid, stage) is long bonus) stageEndNet[stage] = end - bonus;
                }
            }

            var roundEndRaw = new Dictionary<(long, long), long>();
            var byStage = new Dictionary<long, List<(long Round, long? StartScore)>>();
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT stage_record_id,round_number,score_1_at_start"
                                + " FROM rounds WHERE session_id=$0 ORDER BY stage_record_id,round_record_id";
                cmd.Parameters.AddWithValue("$0", sid);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r.IsDBNull(0) || r.IsDBNull(1)) continue;
                    var srid = r.GetInt64(0);
                    var rn = r.GetInt64(1);
                    long? start = r.IsDBNull(2) ? null : r.GetInt64(2);
                    if (!byStage.TryGetValue(srid, out var list)) byStage[srid] = list = [];
                    list.Add((rn, start));
                }
            }
            // ラウンドの終わりの値には次のラウンドのscore_1_at_startを使う
            foreach (var (srid, list) in byStage)
            {
                if (!stageOf.TryGetValue(srid, out var stage)) continue;
                for (var i = 0; i + 1 < list.Count; i++)
                    if (list[i + 1].StartScore is long ns)
                        roundEndRaw[(stage, list[i].Round)] = ns;
            }

            return new PbRun(new BestSource(fin.Source, sid, fin.ReplayId), stageEndRaw, stageEndNet, roundEndRaw);
        }
        else
        {
            // 復号したリプレイにはCBの内訳もラウンドの区切りもないので、面の終わりの値だけを返す
            var rid = fin.ReplayId!.Value;
            var stageEndRaw = new Dictionary<long, long>();
            foreach (var s in SelfBests.ReplaySegmentScores(c, ownOnly: false, skipScanned: false))
                if (s.ReplayId == rid) stageEndRaw[s.Stage] = s.ScoreAtEnd;
            return new PbRun(new BestSource(fin.Source, null, rid), stageEndRaw,
                             new Dictionary<long, long>(), new Dictionary<(long, long), long>());
        }
    }


    /// <summary>1地点分のSB・PB・Target・WRの4行を作る。DBを読まないので値を渡すだけで検査できる。</summary>
    /// <remarks>
    /// SBは面の中で得たスコア（区間スコア）なので<paramref name="currentSegmentNet"/>と比べる。
    /// PB・Target・WRはその地点までの通しスコアなので<paramref name="currentTotalNet"/>と比べる。取り違えると面が進むほど差が大きくずれる。
    /// Matchには区間と通しの区別がないので両方に同じ時間を渡す。
    /// </remarks>
    /// <param name="running">まだ終わっていないかどうか。終わるまで差を出さない。</param>
    /// <param name="won">勝った地点かどうか。勝った地点では画面に出す値にCBを足す。</param>
    /// <param name="currentSegmentNet">いまの区間スコアからCBを引いた値。面が終わっていないときとラウンドの終わりの地点では<c>null</c>。</param>
    /// <param name="currentTotalNet">いまの通しスコアからその面のCBを引いた値。Matchは時間。終わっていなければ<c>null</c>。</param>
    /// <param name="myClearBonus">その面で自分が得たCB。Matchとラウンドの終わりの地点では0を渡す。</param>
    /// <param name="sb">SBの値と出所。なければ<c>null</c>。</param>
    /// <param name="target">見つかったTargetの入力。なければ<c>null</c>。</param>
    /// <param name="handClearBonus">利用者が入力したその面のCB。勝った地点でTargetとWRに足す。<c>null</c>なら<paramref name="myClearBonus"/>を足す。TargetとWRのプレイで得たCBはアプリからは分からないので入力を優先する。</param>
    public static IReadOnlyList<StreamCompareItem> ComposeSpot(
        bool running, bool won, long? currentSegmentNet, long? currentTotalNet, long myClearBonus,
        (long Value, BestSource Source)? sb, PbValue? pb,
        StreamTargetLookupValue? target, StreamTargetLookupValue? wr,
        long? handClearBonus = null)
    {
        var handCb = handClearBonus ?? myClearBonus;
        return
        [
            Item(KindSb, running, won, currentSegmentNet, myClearBonus,
                sb?.Value, sb?.Source, null, false),
            BuildPb(running, won, currentTotalNet, myClearBonus, pb),
            Item(KindTarget, running, won, currentTotalNet, handCb,
                target?.Value, null, target?.UsedRound, target?.Fallback ?? false),
            Item(KindWr, running, won, currentTotalNet, handCb,
                wr?.Value, null, wr?.UsedRound, wr?.Fallback ?? false),
        ];
    }

    /// <summary>1項目の行を作る。CBは画面に出す値にだけ足し、差には入れない。</summary>
    private static StreamCompareItem Item(string kind, bool running, bool won, long? currentNet,
                                          long myClearBonus, long? refNet, BestSource? source,
                                          long? usedRound, bool fallback)
    {
        if (refNet is null) return new StreamCompareItem(kind, null, null, source, usedRound, fallback);
        var shown = won ? refNet.Value + myClearBonus : refNet.Value;
        var delta = !running && currentNet is not null ? currentNet.Value - refNet.Value : (long?)null;
        return new StreamCompareItem(kind, shown, delta, source, usedRound, fallback);
    }

    /// <summary>PBの行を作る。勝った地点でCBを引いた値が分からなければ値も差も出さない。CBを含む値をCBを除いた値として扱うと誤った差になるため。</summary>
    private static StreamCompareItem BuildPb(bool running, bool won, long? currentNet, long myClearBonus,
                                             PbValue? pb)
    {
        if (pb is null) return new StreamCompareItem(KindPb, null, null, null, null, false);
        if (won && !pb.NetKnown) return new StreamCompareItem(KindPb, null, null, pb.Source, null, false);
        return Item(KindPb, running, won, currentNet, myClearBonus, pb.Value, pb.Source, null, false);
    }


    /// <summary>1マッチ分の配信パネルの比較を作る。マッチがなければ<c>null</c>。</summary>
    /// <param name="sid">表示するマッチ。<c>null</c> = 最も新しいもの。</param>
    /// <param name="targets">利用者が入力したTargetとWR（<see cref="StreamTargets.Load"/>）。</param>
    /// <param name="cache">ベストなどのキャッシュ。計算に数十msかかるので何度も描き直す側は必ず渡す。<paramref name="sid"/>が<c>null</c>なら使わない。</param>
    public static StreamPanelView? BuildSessionPanel(SqliteConnection c, long? sid,
                                                     IReadOnlyList<StreamTargetEntry> targets,
                                                     bool ownOnly = true, StreamBestsCache? cache = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(targets);
        // キャッシュはマッチごとに作るので、マッチが決まっていなければこの呼び出しの中だけのものを使う
        var kept = sid is null || cache is null ? new StreamBestsCache() : cache;
        if (sid is long only) kept.Enter(c.DataSource, only, ownOnly);
        var live = LiveProgress.Of(c, sid, ownOnly: ownOnly,
            bests: sid is null ? null : kept.Get("bests", () => LiveProgress.Bests(c, sid, ownOnly)));
        if (live is null) return null;

        if (live.Mode is 0 or 1)
        {
            var stages = BuildStoryStages(c, live, targets, ownOnly, kept);
            return new StreamPanelView(live.Session, live.Mode, live.Difficulty, live.Character, stages, null);
        }
        if (live.Mode == 2 && live.Match is { } m)
        {
            var match = BuildMatchSpot(c, live, m, targets, ownOnly, kept);
            return new StreamPanelView(live.Session, live.Mode, live.Difficulty, m.Me, [], match);
        }
        return new StreamPanelView(live.Session, live.Mode, live.Difficulty, live.Character, [], null);
    }

    private static IReadOnlyList<StreamSpotRow> BuildStoryStages(
        SqliteConnection c, LiveProgressView live, IReadOnlyList<StreamTargetEntry> targets, bool ownOnly,
        StreamBestsCache cache)
    {
        var raw = cache.Get("raw", () => SelfBests.BestTableRaw(c, ownOnly: ownOnly, excludeSid: live.Session).Rows);
        var rawByKey = new Dictionary<string, SegmentBestRawRow>(StringComparer.Ordinal);
        foreach (var row in raw)
            rawByKey[Repository.SegKey.Of(row.Mode, row.Difficulty, row.Character, row.Stage, row.Opponent).Text()]
                = row;
        var pbRun = cache.Get($"pb/{live.Mode}/{live.Character}/{live.Difficulty}",
            () => PlayerBestRun(c, live.Mode, live.Character, live.Difficulty,
                                excludeSid: live.Session, ownOnly: ownOnly));

        var idx = SelfBests.LoadClearBonusIndex(c);
        var statusByStage = new Dictionary<long, (string? Status, long? Winner, long? ClearBonusId)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT stage_number,status,winner_side,clear_bonus_id FROM stages WHERE session_id=$0";
            cmd.Parameters.AddWithValue("$0", live.Session);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r.IsDBNull(0)) continue;
                statusByStage[r.GetInt64(0)] = (r.IsDBNull(1) ? null : r.GetString(1),
                                                r.IsDBNull(2) ? null : r.GetInt64(2),
                                                r.IsDBNull(3) ? null : r.GetInt64(3));
            }
        }
        // 面の途中のラウンドの終わりの地点を作るために面ごとのラウンドを読む
        var roundsByStage = new Dictionary<long, List<(long Round, long? Start, string? Status)>>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT st.stage_number,r.round_number,r.score_1_at_start,r.status"
                            + " FROM rounds r JOIN stages st ON st.stage_record_id=r.stage_record_id"
                            + " WHERE r.session_id=$0 ORDER BY st.stage_number,r.round_number";
            cmd.Parameters.AddWithValue("$0", live.Session);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r.IsDBNull(0) || r.IsDBNull(1)) continue;
                var stage = r.GetInt64(0);
                if (!roundsByStage.TryGetValue(stage, out var list)) roundsByStage[stage] = list = [];
                list.Add((r.GetInt64(1), r.IsDBNull(2) ? null : r.GetInt64(2),
                         r.IsDBNull(3) ? null : r.GetString(3)));
            }
        }
        // 面の終わりのTargetとWRはその面の最後のラウンドの番号で探す
        long? FinalRound(long stage) =>
            roundsByStage.TryGetValue(stage, out var list) && list.Count > 0 ? list[^1].Round : null;

        var outRows = new List<StreamSpotRow>();
        foreach (var st in live.Stages)
        {
            if (st.Stage is not long stage) continue;
            statusByStage.TryGetValue(stage, out var status);
            // 負けた結果画面のままゲームを終えた面もcompletedになる
            var won = status.Status == "completed" && status.Winner == 1;
            var myCb = idx.Resolve(live.Session, status.ClearBonusId, stage) ?? 0;

            (long Value, BestSource Source)? sb = null;
            var key = Repository.SegKey.Of(live.Mode, live.Difficulty, live.Character, stage, st.Opponent).Text();
            if (rawByKey.TryGetValue(key, out var rawRow) && rawRow.Score is long rs && rawRow.ScoreSource is { } rsrc)
                sb = (rs, rsrc);

            // 面の途中のラウンドの終わりを先に並べる。最後のラウンドは下で作る面の終わりの地点と同じなので作らない
            if (roundsByStage.TryGetValue(stage, out var rounds))
            {
                for (var i = 0; i + 1 < rounds.Count; i++)
                {
                    var (roundNo, _, _) = rounds[i];
                    var roundRunning = rounds[i].Status == LiveProgress.Running;
                    // 次のラウンドの開始時の通しスコアがこのラウンドの終わりの通しスコアになる
                    var roundTotal = rounds[i + 1].Start;

                    // SBは面全体の値なので面の途中では比べない
                    PbValue? roundPb = pbRun is not null
                        && pbRun.RoundEndRaw.TryGetValue((stage, roundNo), out var rv)
                        ? new PbValue(rv, true, pbRun.Source) // CBは面の終わりに加わるので途中の値には入っていない
                        : null;
                    var roundLookup = StreamTargets.Lookup(targets, live.Mode ?? 0, live.Difficulty ?? 0,
                                                           live.Character ?? 0, stage, roundNo);
                    // 面のstatusとclear_bonus_idは使わない。後で面が終わると途中のラウンドまで勝ったことになってしまうため
                    var roundItems = ComposeSpot(roundRunning, won: false, currentSegmentNet: null,
                                                 currentTotalNet: roundTotal, myClearBonus: 0,
                                                 sb: null, roundPb, roundLookup.Target, roundLookup.Wr);
                    outRows.Add(new StreamSpotRow(stage, roundNo, st.Opponent, roundRunning, false, roundItems));
                }
            }

            // 区間スコアはSBと、通しスコアはPB・Target・WRと比べる
            var currentSegment = st.Segment is long seg ? (won ? seg - myCb : seg) : (long?)null;
            var currentTotal = st.Score is long tot ? (won ? tot - myCb : tot) : (long?)null;
            PbValue? pb = null;
            if (pbRun is not null)
            {
                if (pbRun.StageEndNet.TryGetValue(stage, out var net)) pb = new PbValue(net, true, pbRun.Source);
                else if (pbRun.StageEndRaw.TryGetValue(stage, out var rawv))
                    pb = new PbValue(rawv, false, pbRun.Source);
            }

            var lookup = StreamTargets.Lookup(targets, live.Mode ?? 0, live.Difficulty ?? 0,
                                              live.Character ?? 0, stage, FinalRound(stage), stageEnd: true);
            var handCb = StreamTargets.ClearBonusOf(targets, live.Mode ?? 0, live.Difficulty ?? 0,
                                                    live.Character ?? 0, stage);

            var items = ComposeSpot(st.Running, won, currentSegment, currentTotal, myCb, sb, pb,
                                    lookup.Target, lookup.Wr, handCb);
            outRows.Add(new StreamSpotRow(stage, null, st.Opponent, st.Running, won, items));
        }
        return outRows;
    }

    private static StreamSpotRow BuildMatchSpot(SqliteConnection c, LiveProgressView live, LiveMatch m,
                                                IReadOnlyList<StreamTargetEntry> targets, bool ownOnly,
                                                StreamBestsCache cache)
    {
        // 同じ相手キャラとのベスト。LiveProgressが計算したものを使う
        (long Value, BestSource Source)? sb = m.Best is long bt && m.BestSrc is { } bsrc ? (bt, bsrc) : null;

        // 相手キャラを問わないベスト。LiveProgressにはない
        PbValue? pb = null;
        if (m.Kind is { } bucket)
        {
            var both = cache.Get("both", () => MatchBests.BestsBoth(c, excludeSid: live.Session, ownOnly: ownOnly));
            if (both.ByPlayer.TryGetValue(new MatchPlayerKey(bucket, m.Me), out var cell) && cell.Time is long t)
                pb = new PbValue(t, true, cell.Src ?? new BestSource(BestSource.Live, null, null));
        }

        long? round = m.Current is not null
            ? live.Rounds.Count // 進行中のラウンドの番号（1始まり）
            : live.Rounds.Count > 0 ? live.Rounds[^1].Round : null;
        var lookup = StreamTargets.Lookup(targets, 2, live.Difficulty ?? 0, m.Me ?? 0, null, round);

        var running = m.ShownIsCurrent;
        var items = ComposeSpot(running, won: false, currentSegmentNet: m.Shown, currentTotalNet: m.Shown,
                                myClearBonus: 0, sb: sb, pb: pb, target: lookup.Target, wr: lookup.Wr);
        return new StreamSpotRow(null, null, m.Foe, running, false, items);
    }
}
