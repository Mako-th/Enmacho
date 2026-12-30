using Microsoft.Data.Sqlite;
using TH09.Record.Generated;

namespace TH09.Record;

/// <summary>最終スコアの自己ベストを分ける鍵。</summary>
public readonly record struct FinalKey(long? Mode, long? Character, long? Difficulty);

/// <summary><see cref="LiveProgress.Of"/>で比べる3種類の自己ベスト。</summary>
/// <remarks>作るのに数十ミリ秒かかる。配信パネルのように何度も描き直すときは同じものを数秒間使い回して<see cref="LiveProgress.Of"/>に渡す。数秒古くても支障はない。</remarks>
/// <param name="Segments">面ごとの自己ベスト。鍵は<see cref="Repository.SegKey"/>の文字列。</param>
public sealed record ProgressBests(IReadOnlyDictionary<string, BestTableRow> Segments,
                                   IReadOnlyDictionary<FinalKey, SessionProtection.FinalScoreBest> Finals,
                                   MatchProgressBests Match);

/// <summary>Story / Extraの1面の値と自己ベストとの差。</summary>
/// <param name="Score">面が終わったときの通しのスコア。進行中は<c>null</c>。</param>
/// <param name="Segment">この面で増えたスコア。</param>
/// <param name="Best"><paramref name="Segment"/>の自己ベスト。</param>
/// <param name="Delta"><paramref name="Segment"/> − <paramref name="Best"/>。プラスなら自己ベストより高い。</param>
/// <param name="Time">この面のラウンドの長さの合計（フレーム）。終わっていないラウンドがあれば<c>null</c>。</param>
/// <param name="BestTime"><paramref name="Time"/>の自己ベスト（最も短い時間）。</param>
/// <param name="TimeDelta"><paramref name="Time"/> − <paramref name="BestTime"/>。マイナスなら自己ベストより速い。</param>
public sealed record LiveStage(long? Stage, long? Opponent, bool Running, long? Score, long? Segment,
                               long? Best, BestSource? BestSrc, long? Delta,
                               long? Time, long? BestTime, long? TimeDelta);

/// <summary>対戦の1ラウンド。</summary>
/// <param name="Round">マッチの中で何番目のラウンドか（1始まり）。DBの<c>round_number</c>とは別の番号。</param>
/// <param name="Time">ラウンドの長さ（フレーム）。進行中は<c>null</c>。</param>
/// <param name="Best">最も長く続いたラウンドの自己ベスト（フレーム）。中断したラウンドは比べないので<c>null</c>。</param>
/// <param name="Delta"><paramref name="Time"/> − <paramref name="Best"/>。対戦は長いほど良いのでプラスなら自己ベストを超えている。</param>
public sealed record LiveRound(int Round, long? Time, long? Winner, bool Running, string? Status,
                               long? Life1, long? Life2, long? Best, long? Delta);

/// <summary>対戦の1マッチと自己ベスト（最も長く続いたラウンドの時間）の比較。時間の単位はフレーム。</summary>
/// <param name="Kind">対戦の区分。マッチの情報を読めなければ<c>null</c>。</param>
/// <param name="Side">自分の側（1か2）。決まらなければ<c>null</c>で、自己ベストとは比べない。</param>
/// <param name="Provisional">側が仮の判定か。</param>
/// <param name="Current">進行中のラウンドの時間。監視が時間を書くのはラウンドが終わったときなので、記録した本体DBではいつも<c>null</c>。</param>
/// <param name="Longest">このマッチで最後まで終わったラウンドのうち最も長い時間。</param>
/// <param name="Shown">自己ベストと比べる時間。<paramref name="Current"/>があればその値、なければ<paramref name="Longest"/>。</param>
/// <param name="ShownIsCurrent"><paramref name="Shown"/>が<paramref name="Current"/>の値か。<c>true</c>なら差を出さない。</param>
/// <param name="Sessions">自己ベストを選んだマッチの数。</param>
/// <param name="Rounds">自己ベストを選んだラウンドの数。</param>
/// <param name="Skipped">自己ベストの候補にしなかったラウンドの数（中断したものなど）。</param>
/// <param name="Delta"><paramref name="Shown"/> − <paramref name="Best"/>。プラスなら自己ベストを超えている。</param>
public sealed record LiveMatch(SessionBucket? Kind, int? Side, bool? Provisional, bool? Own,
                               long? Me, long? Foe, long? Current, long? Longest,
                               long? Shown, bool ShownIsCurrent,
                               long? Best, long? BestRound, BestSource? BestSrc,
                               int Sessions, int Rounds, int Skipped, long? Delta);

/// <summary>Story / Extraの通しのスコアと自己ベストの比較。</summary>
/// <param name="Score">最後に終わった面の終わりのスコア。</param>
/// <param name="BestSrc">自己ベストの出どころ。<see cref="BestSource.Replay"/>なら<paramref name="Best"/>は実際のスコアより低いことがある。最終面で増えた分とクリアボーナスが入っていないため。</param>
public sealed record LiveTotal(long? Score, long? Best, BestSource? BestSrc, long? Delta);

/// <summary>1マッチを自己ベストと比べた結果。</summary>
/// <param name="Execution"><c>execution_type</c>。空なら<c>Live Play</c>。</param>
/// <param name="Comparable">Story / Extraか。</param>
/// <param name="Stages">Story / Extraの面。対戦では空。</param>
/// <param name="Rounds">対戦のラウンド。Story / Extraでは空。</param>
/// <param name="Total">通しのスコアの比較。対戦では<c>null</c>。</param>
/// <param name="Match">対戦の比較。Story / Extraでは<c>null</c>。</param>
public sealed record LiveProgressView(long Session, long? Mode, long? Difficulty, long? Character, long? P2,
                                      string? Status, string Execution, bool IsReplay, bool Comparable,
                                      IReadOnlyList<LiveStage> Stages, IReadOnlyList<LiveRound> Rounds,
                                      LiveTotal? Total, LiveMatch? Match);

/// <summary>進行中か最も新しいマッチを自己ベストと比べる。DBは読むだけ。</summary>
/// <remarks>
/// 自己ベストからは比べるマッチ自身を除く。除かないと今のプレイを今のプレイと比べることになる。
/// 監視はラウンドや面が終わったときにDBに書くので、進行中のラウンドの時間と進行中の面のスコアは空になる。面の時間も、終わっていないラウンドがある間は空になる。
/// 配信パネルにはリアルタイムで変わる値を出さない方針なので、進行中の時間をゲームから読んで足すこともしない。
/// </remarks>
public static class LiveProgress
{
    /// <summary><c>status</c>列の「進行中」。<c>sessions</c>・<c>rounds</c>・<c>stages</c>で共通。</summary>
    public const string Running = "running";

    /// <summary>3種類の自己ベストを読む。</summary>
    /// <param name="excludeSid">このマッチを除いて選ぶ。</param>
    /// <param name="ownOnly">他人のリプレイの記録を除くか。</param>
    public static ProgressBests Bests(SqliteConnection c, long? excludeSid = null, bool ownOnly = true)
    {
        ArgumentNullException.ThrowIfNull(c);
        var seg = new Dictionary<string, BestTableRow>(StringComparer.Ordinal);
        foreach (var b in SelfBests.BestTable(c, ownOnly: ownOnly, excludeSid: excludeSid))
            seg[Repository.SegKey.Of(b.Mode, b.Difficulty, b.Character, b.Stage, b.Opponent).Text()] = b;

        var fin = new Dictionary<FinalKey, SessionProtection.FinalScoreBest>();
        foreach (var f in SessionProtection.FinalScoreBests(c, ownOnly: ownOnly, excludeSid: excludeSid))
            fin[new FinalKey(f.Mode, f.Character, f.Difficulty)] = f;

        return new ProgressBests(seg, fin, MatchBests.Progress(c, excludeSid: excludeSid, ownOnly: ownOnly));
    }

    /// <summary>1マッチを自己ベストと比べる。</summary>
    /// <param name="sid">比べるマッチ。<c>null</c> = 最も新しいマッチ。</param>
    /// <param name="bests"><see cref="Bests"/>の結果。比べるマッチを除いて作っておく。<c>null</c>ならその場で作る。</param>
    /// <returns>マッチがなければ<c>null</c>。</returns>
    public static LiveProgressView? Of(SqliteConnection c, long? sid = null, bool ownOnly = true,
                                       ProgressBests? bests = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        var head = Head(c, sid);
        if (head is null) return null;
        var (session, status, mode, diff, ch, p2, execType) = head.Value;
        var rounds = Rounds(c, session);

        var common = new
        {
            Execution = string.IsNullOrEmpty(execType) ? RecordLabels.ExecLive : execType,
            IsReplay = execType == RecordLabels.ExecReplay,
            Comparable = mode is 0 or 1,
        };

        if (mode == 2)
        {
            var mp = bests?.Match ?? MatchBests.Progress(c, excludeSid: session, ownOnly: ownOnly);
            var ctx = MatchBests.Context(c, session, mp.Names);
            // 自分の側が決まらなければ自分と相手のキャラも分からないので自己ベストを選べない
            MatchBestCell? cell = null;
            if (ctx is not null && ctx.Side is not null
                && mp.Bests.TryGetValue(new MatchKey(ctx.Bucket, ctx.Me, ctx.Foe), out var found))
                cell = found;
            var bt = cell?.Time;

            long? longest = null;
            long? current = null;
            var list = new List<LiveRound>();
            for (var i = 0; i < rounds.Count; i++)
            {
                var r = rounds[i];
                var run = r.Status == Running;
                var t = r.Frames;
                // 中断したラウンドの時間は勝負がつくまでの時間ではないので自己ベストと比べない
                var ok = run || r.Status == RecordLabels.MatchRoundStatus;
                if (run) current = t;
                else if (ok && t is not null && (longest is null || t > longest)) longest = t;
                list.Add(new LiveRound(i + 1, t, r.Winner, run, r.Status, r.Life1, r.Life2,
                                       ok ? bt : null,
                                       ok && t is not null && bt is not null ? t - bt : null));
            }
            var shown = current ?? longest;
            var match = new LiveMatch(ctx?.Bucket, ctx?.Side, ctx?.Provisional, ctx?.Own,
                                      ctx?.Me, ctx?.Foe, current, longest,
                                      shown, current is not null,
                                      bt, cell?.Round, cell?.Src,
                                      cell?.Sessions ?? 0, cell?.Rounds ?? 0, cell?.Skipped ?? 0,
                                      shown is not null && bt is not null ? shown - bt : null);
            return new LiveProgressView(session, mode, diff, ch, p2, status, common.Execution,
                                        common.IsReplay, common.Comparable,
                                        [], list, null, match);
        }

        var idx = bests ?? Bests(c, excludeSid: session, ownOnly: ownOnly);
        idx.Finals.TryGetValue(new FinalKey(mode, ch, diff), out var fin);
        var times = Repository.StageTimeFrames(c);
        var stages = new List<LiveStage>();
        long? last = null;
        foreach (var st in Stages(c, session))
        {
            var run = st.Status == Running;
            var end = st.ScoreAtEnd;
            var seg = end is not null && st.ScoreAtStart is not null ? end - st.ScoreAtStart : null;

            idx.Segments.TryGetValue(
                Repository.SegKey.Of(mode, diff, ch, st.Stage, st.Opponent).Text(), out var b);

            long? t = times.TryGetValue(st.StageRecordId, out var sum) ? sum : null;

            var bt = b?.Time;
            var bs = b?.Score;
            stages.Add(new LiveStage(st.Stage, st.Opponent, run, end, seg, bs, b?.ScoreSource,
                                     seg is not null && bs is not null ? seg - bs : null,
                                     t, bt, t is not null && bt is not null ? t - bt : null));
            if (end is not null) last = end;
        }

        var fb = fin?.Score;
        var totalCell = new LiveTotal(last, fb,
                                      fin is null ? null : new BestSource(fin.Source, fin.SessionId, fin.ReplayId),
                                      last is not null && fb is not null ? last - fb : null);
        return new LiveProgressView(session, mode, diff, ch, p2, status, common.Execution,
                                    common.IsReplay, common.Comparable,
                                    stages, [], totalCell, null);
    }

    /// <summary>本体DBのパスを指定して比べる。</summary>
    /// <exception cref="FileNotFoundException">本体DBがないか開けない。</exception>
    public static LiveProgressView? Read(string mainDb, long? sid = null, bool ownOnly = true)
    {
        using var db = RecordDb.OpenReadOnly(mainDb)
            ?? throw new FileNotFoundException("本体DBを読み取り専用で開けません: " + mainDb, mainDb);
        return Of(db.Connection, sid, ownOnly);
    }


    /// <summary>マッチの状態・モード・キャラを読む。<paramref name="sid"/>が<c>null</c>なら最も新しいマッチ。</summary>
    private static (long Sid, string? Status, long? Mode, long? Diff, long? Ch, long? P2, string? Exec)?
        Head(SqliteConnection c, long? sid)
    {
        using var cmd = c.CreateCommand();
        var q = "SELECT s.session_id,s.status,m.game_mode,m.difficulty,m.p1_character,m.p2_character,"
              + "m.execution_type FROM sessions s LEFT JOIN session_metadata m USING(session_id)";
        if (sid is long only)
        {
            q += " WHERE s.session_id=$0";
            cmd.Parameters.AddWithValue("$0", only);
        }
        cmd.CommandText = q + " ORDER BY s.session_id DESC LIMIT 1";
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return (r.GetInt64(0), MatchBests.Text(r, 1), MatchBests.Long(r, 2), MatchBests.Long(r, 3),
                MatchBests.Long(r, 4), MatchBests.Long(r, 5), MatchBests.Text(r, 6));
    }

    private sealed record RoundRow(long? Frames, long? Winner, string? Status, long? Life1, long? Life2);

    private static List<RoundRow> Rounds(SqliteConnection c, long sid)
    {
        var list = new List<RoundRow>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT duration_frames,winner_side,status,life_1_raw_at_end,life_2_raw_at_end"
                        + " FROM rounds WHERE session_id=$0 ORDER BY round_record_id";
        cmd.Parameters.AddWithValue("$0", sid);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new RoundRow(MatchBests.Long(r, 0), MatchBests.Long(r, 1), MatchBests.Text(r, 2),
                                  MatchBests.Long(r, 3), MatchBests.Long(r, 4)));
        return list;
    }

    private sealed record StageRow(long StageRecordId, long? Stage, long? Opponent, string? Status,
                                   long? ScoreAtStart, long? ScoreAtEnd);

    private static List<StageRow> Stages(SqliteConnection c, long sid)
    {
        var list = new List<StageRow>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT stage_record_id,stage_number,opponent_character,status,"
                        + "score_at_start,score_at_end FROM stages WHERE session_id=$0"
                        + " ORDER BY stage_record_id";
        cmd.Parameters.AddWithValue("$0", sid);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new StageRow(r.GetInt64(0), MatchBests.Long(r, 1), MatchBests.Long(r, 2),
                                  MatchBests.Text(r, 3), MatchBests.Long(r, 4), MatchBests.Long(r, 5)));
        return list;
    }
}
