using System.Globalization;
using Microsoft.Data.Sqlite;

namespace TH09.Record;

/// <summary>自己ベストの元になる値を本体DBから読んで面ごとの自己ベストの表を作る。DBには書き込まない。</summary>
/// <remarks>走査していないリプレイのスコアは、復号結果から求めた概算（<see cref="SelfBestRules"/>）で補う。</remarks>
public static class SelfBests
{
    /// <summary>リプレイから面ごとのスコアの概算を取り出す。</summary>
    /// <param name="ownOnly">他人のリプレイを除く。</param>
    /// <param name="skipScanned">走査の記録がすべての面にそろっているリプレイを除く。走査の記録には最終面のスコアと時間もあり、概算より正確なため。</param>
    /// <remarks>並びは<c>replays</c>の行の順。同じリプレイの中では面の順。呼び出し側は同じスコアなら先に来た方を選ぶので並びを変えない。</remarks>
    public static List<ReplaySegmentScore> ReplaySegmentScores(
        SqliteConnection c, bool ownOnly = true, bool skipScanned = true)
    {
        ArgumentNullException.ThrowIfNull(c);
        var outRows = new List<ReplaySegmentScore>();
        var scanned = skipScanned ? SessionProtection.Scanned(c).ReplacedReplayIds : [];

        foreach (var (rid, mode, diff, ch, isOwn, dj) in DecodedStoryReplays(c))
        {
            if (ownOnly && !isOwn) continue;
            if (scanned.Contains(rid)) continue;
            outRows.AddRange(SelfBestRules.SegmentScoresOf(rid, mode, diff, ch, isOwn, dj));
        }
        return outRows;
    }

    /// <summary>走査していないリプレイから最終スコアの概算を取り出す。</summary>
    /// <remarks>並びは<c>replays</c>の行の順。<see cref="SessionProtection.FinalScoreBests"/>は同じスコアなら先に来た方を選ぶので並びを変えない。</remarks>
    public static List<ReplayFinalScore> ReplayFinalScores(SqliteConnection c, bool ownOnly = true)
    {
        ArgumentNullException.ThrowIfNull(c);
        var outRows = new List<ReplayFinalScore>();
        var scanned = SessionProtection.Scanned(c).ReplacedReplayIds;
        foreach (var (rid, mode, diff, ch, isOwn, dj) in DecodedStoryReplays(c))
        {
            if (ownOnly && !isOwn) continue;
            if (scanned.Contains(rid)) continue;
            if (!SessionProtection.TryFinalOfReplay(dj, out var fin)) continue;
            outRows.Add(new ReplayFinalScore(mode, ch, diff, fin, rid, isOwn));
        }
        return outRows;
    }

    /// <summary>面ごとの自己ベストの表。モード・自キャラ・難易度・面・相手キャラの組ごとに1行。スコアにはクリアボーナスを含む。</summary>
    /// <param name="ownOnly">他人のリプレイと、他人のリプレイを再生して記録したマッチを除く。</param>
    /// <param name="excludeSid">対象から除くマッチ。進行中のマッチをそのマッチ自身と比べないために使う。</param>
    /// <remarks>マッチの記録と未走査のリプレイの概算が同じスコアならマッチの記録を採用する。</remarks>
    public static List<BestTableRow> BestTable(SqliteConnection c, bool ownOnly = true,
                                               long? excludeSid = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        var scanBySid = SessionProtection.Scanned(c).ReplayBySession;
        var live = Repository.SegmentBests(c, excludeSid: excludeSid, ownOnly: ownOnly);

        // 同じ組では最も大きい概算だけを残す
        var rep = new Dictionary<string, (long Delta, long Rid, long? Opp)>(StringComparer.Ordinal);
        foreach (var s in ReplaySegmentScores(c, ownOnly: ownOnly))
        {
            var k = Repository.SegKey.Of(s.Mode, s.Difficulty, s.Character, s.Stage, s.Opponent).Text();
            if (!rep.TryGetValue(k, out var cur) || s.Delta > cur.Delta)
                rep[k] = (s.Delta, s.ReplayId, s.Opponent);
        }

        var keys = new HashSet<string>(live.Keys, StringComparer.Ordinal);
        keys.UnionWith(rep.Keys);
        var rows = new List<BestTableRow>();
        foreach (var k in keys)
        {
            var key = ParseSegKey(k);
            live.TryGetValue(k, out var lv);
            var ls = lv?.Score;
            var lt = lv?.Time;
            var hasRep = rep.TryGetValue(k, out var rs);

            long? best;
            BestSource? src;
            long? opp;
            if (ls is not null && hasRep)
            {
                if (ls.Value >= rs.Delta)
                    (best, src, opp) = (ls.Value, BestSource.OfSession(ls.Sid, scanBySid), ls.Opp);
                else
                    (best, src, opp) = (rs.Delta, BestSource.OfReplay(rs.Rid), rs.Opp);
            }
            else if (ls is not null)
            {
                (best, src, opp) = (ls.Value, BestSource.OfSession(ls.Sid, scanBySid), ls.Opp);
            }
            else if (hasRep)
            {
                (best, src, opp) = (rs.Delta, BestSource.OfReplay(rs.Rid), rs.Opp);
            }
            else
            {
                (best, src, opp) = (null, null, null);
            }

            if (best is null && lt is null) continue;
            rows.Add(new BestTableRow(
                key.Mode, key.Ch, key.Diff, key.Stage,
                // 7面以降は鍵に相手キャラが入っていないのでベストを出した記録の相手キャラを使う
                key.Opp ?? opp,
                best, src,
                lt?.Value, lt is null ? null : BestSource.OfSession(lt.Sid, scanBySid)));
        }

        rows.Sort((a, b) => CompareRowKeys((a.Character, a.Difficulty, a.Mode, a.Stage, a.Opponent),
                                           (b.Character, b.Difficulty, b.Mode, b.Stage, b.Opponent)));
        return rows;
    }

    /// <summary>自己ベストの表の並び順。自キャラ・難易度・モード・面・相手キャラの順に比べる。<c>null</c>は99とみなす。</summary>
    private static int CompareRowKeys((long? Character, long? Difficulty, long? Mode, long? Stage, long? Opponent) a,
                                      (long? Character, long? Difficulty, long? Mode, long? Stage, long? Opponent) b)
    {
        static long N(long? v) => v ?? 99;
        var x = N(a.Character).CompareTo(N(b.Character));
        if (x != 0) return x;
        x = N(a.Difficulty).CompareTo(N(b.Difficulty));
        if (x != 0) return x;
        x = N(a.Mode).CompareTo(N(b.Mode));
        if (x != 0) return x;
        x = N(a.Stage).CompareTo(N(b.Stage));
        return x != 0 ? x : N(a.Opponent).CompareTo(N(b.Opponent));
    }

    /// <summary>クリアボーナスの表を1回で全部読んで面から探せる形にする。</summary>
    internal static ClearBonusIndex LoadClearBonusIndex(SqliteConnection c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var byId = new Dictionary<long, long>();
        var byStage = new Dictionary<(long, long), long>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT clear_bonus_id,session_id,stage_index,total_bonus FROM clear_bonuses";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r.IsDBNull(3)) continue;
            var bonus = r.GetInt64(3);
            byId[r.GetInt64(0)] = bonus;
            // stage_indexは0始まりなので1始まりのstage_numberにそろえる
            if (!r.IsDBNull(2)) byStage[(r.GetInt64(1), r.GetInt64(2) + 1)] = bonus;
        }
        return new ClearBonusIndex(byId, byStage);
    }

    /// <summary>クリアボーナスを除いたスコアで作る面ごとの自己ベストの表。配信パネルのSBに使う。</summary>
    /// <param name="ownOnly">他人のリプレイを再生して記録したマッチを除く。</param>
    /// <param name="excludeSid">対象から除くマッチ。進行中のマッチをそのマッチ自身と比べないために使う。</param>
    /// <returns>表の行と、クリアボーナスが見つかった面の数（<c>StagesWithBonus</c>）と見つからなかった面の数（<c>StagesWithoutBonus</c>）。見つからない面はクリアしていないのでクリアボーナスを0として計算する。</returns>
    /// <remarks>
    /// <see cref="Repository.SegmentBests"/>の最大のスコアからクリアボーナスを引いても正しい値にならない。クリアボーナスを除くと別の記録が最大になることがあるため。面の記録ごとに引いてから最大を選ぶ。
    /// 未走査のリプレイはクリアボーナスが分からないので使わない。リプレイの概算しかない組は行が出ない。
    /// </remarks>
    public static (IReadOnlyList<SegmentBestRawRow> Rows, int StagesWithBonus, int StagesWithoutBonus)
        BestTableRaw(SqliteConnection c, bool ownOnly = true, long? excludeSid = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        var skip = ownOnly ? Repository.ForeignSessionIds(c) : [];
        var idx = LoadClearBonusIndex(c);
        var scanBySid = SessionProtection.Scanned(c).ReplayBySession;

        var best = new Dictionary<string, Repository.Best>(StringComparer.Ordinal);
        var withBonus = 0;
        var withoutBonus = 0;

        using (var cmd = c.CreateCommand())
        {
            // 対象の行はRepository.SegmentBestsのSELECTとそろえる
            var q = "SELECT st.session_id sid,st.stage_number stage,st.score_at_start ss,st.score_at_end se,"
                  + "st.opponent_character opp,st.clear_bonus_id cbid,"
                  + "m.game_mode mode,m.p1_character ch,m.difficulty diff "
                  + "FROM stages st JOIN session_metadata m USING(session_id) "
                  + "WHERE m.game_mode IN (0,1) AND st.stage_number IS NOT NULL";
            if (excludeSid is long ex)
            {
                q += " AND st.session_id<>$0";
                cmd.Parameters.AddWithValue("$0", ex);
            }
            cmd.CommandText = q;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var sid = r.GetInt64(0);
                if (skip.Contains(sid)) continue;
                long? stage = r.IsDBNull(1) ? null : r.GetInt64(1);
                long? ss = r.IsDBNull(2) ? null : r.GetInt64(2);
                long? se = r.IsDBNull(3) ? null : r.GetInt64(3);
                long? opp = r.IsDBNull(4) ? null : r.GetInt64(4);
                long? cbid = r.IsDBNull(5) ? null : r.GetInt64(5);
                long? mode = r.IsDBNull(6) ? null : r.GetInt64(6);
                long? ch = r.IsDBNull(7) ? null : r.GetInt64(7);
                long? diff = r.IsDBNull(8) ? null : r.GetInt64(8);
                // スコアが増えていない面は使わない（Repository.SegmentBestsと同じ条件）
                if (ss is null || se is null || se.Value - ss.Value <= 0) continue;

                var bonus = idx.Resolve(sid, cbid, stage);
                if (bonus is not null) withBonus++; else withoutBonus++;
                var net = se.Value - ss.Value - (bonus ?? 0);

                var key = Repository.SegKey.Of(mode, diff, ch, stage, opp).Text();
                if (!best.TryGetValue(key, out var cur))
                    best[key] = new Repository.Best(net, [sid], sid, opp);
                else if (net > cur.Value)
                    best[key] = new Repository.Best(net, [sid], sid, opp);
                else if (net == cur.Value)
                    cur.Holders.Add(sid);
            }
        }

        // 時間はクリアボーナスと関係がないのでSegmentBestsの値を使う。BestTableを呼ぶと要らないリプレイの概算まで読む
        var timeByKey = new Dictionary<string, (long Time, BestSource Src)>(StringComparer.Ordinal);
        foreach (var (key, segment) in Repository.SegmentBests(c, excludeSid: excludeSid, ownOnly: ownOnly))
            if (segment.Time is { } time)
                timeByKey[key] = (time.Value, BestSource.OfSession(time.Sid, scanBySid));

        var keys = new HashSet<string>(best.Keys, StringComparer.Ordinal);
        keys.UnionWith(timeByKey.Keys);
        var rows = new List<SegmentBestRawRow>();
        foreach (var k in keys)
        {
            var key = ParseSegKey(k);
            best.TryGetValue(k, out var b);
            var hasTime = timeByKey.TryGetValue(k, out var tv);
            rows.Add(new SegmentBestRawRow(
                key.Mode, key.Ch, key.Diff, key.Stage,
                key.Opp ?? b?.Opp,
                b?.Value, b is null ? null : BestSource.OfSession(b.Sid, scanBySid),
                hasTime ? tv.Time : null, hasTime ? tv.Src : null));
        }

        rows.Sort((a, b) => CompareRowKeys((a.Character, a.Difficulty, a.Mode, a.Stage, a.Opponent),
                                           (b.Character, b.Difficulty, b.Mode, b.Stage, b.Opponent)));
        return (rows, withBonus, withoutBonus);
    }

    /// <summary>統計タブの自己ベストに使う材料を本体DBから読む。</summary>
    /// <remarks>他人のリプレイも含めて返す。画面で「他人のリプレイも含める」を切り替えたときに読み直さずに済むように画面の側が<see cref="ReplaySegmentScore.IsOwn"/>で絞り込む。</remarks>
    /// <exception cref="FileNotFoundException">本体DBがないか開けない。</exception>
    public static SelfBestSources Read(string mainDb)
    {
        using var db = RecordDb.OpenReadOnly(mainDb)
            ?? throw new FileNotFoundException("本体DBを読み取り専用で開けません: " + mainDb, mainDb);
        var c = db.Connection;
        return new SelfBestSources(
            ReplaySegmentScores(c, ownOnly: false),
            ReplayFinalScores(c, ownOnly: false),
            SessionProtection.Scanned(c).ReplayBySession);
    }


    /// <summary>復号できたStoryとExtraのリプレイを読む。</summary>
    /// <remarks>自分のリプレイかは<see cref="ReplayOwn.Of"/>で決める。利用者が所有を変えても<c>is_own</c>の列は次の一括登録まで古いままなので使わない。</remarks>
    private static IEnumerable<(long Rid, long? Mode, long? Diff, long? Ch, bool IsOwn, string? Dj)>
        DecodedStoryReplays(SqliteConnection c)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT replay_id,mode,difficulty,p1_char,owner_side,own_override,decoded_json FROM replays"
                        + " WHERE decode_status='decoded' AND mode IN (0,1)";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            yield return (
                r.GetInt64(0),
                r.IsDBNull(1) ? null : r.GetInt64(1),
                r.IsDBNull(2) ? null : r.GetInt64(2),
                r.IsDBNull(3) ? null : r.GetInt64(3),
                ReplayOwn.Of(r.IsDBNull(5) ? null : r.GetInt64(5), r.IsDBNull(4) ? null : r.GetInt64(4)).Own,
                r.IsDBNull(6) ? null : r.GetString(6));
        }
    }

    /// <summary><see cref="Repository.SegKey.Text"/>の文字列を元の項目に戻す。</summary>
    private static (long? Mode, long? Diff, long? Ch, long? Stage, long? Opp) ParseSegKey(string text)
    {
        var p = text.Split('/');
        if (p.Length != 5)
            throw new InvalidDataException("区間ベストの鍵の形が違う（SegKey.Textと対にならない）: " + text);
        return (V(p[0]), V(p[1]), V(p[2]), V(p[3]), V(p[4]));

        static long? V(string s) => s == "~"
            ? null
            : long.Parse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
    }
}
