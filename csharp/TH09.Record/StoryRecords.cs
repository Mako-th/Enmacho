using Microsoft.Data.Sqlite;

namespace TH09.Record;

/// <summary>Story / Extraのプレイごとの到達面・スコア・ミス数などを本体DBから読む。</summary>
/// <remarks>ミス数は<c>events</c>の<c>LIVES_LOST</c>の件数。Layer 0の<c>p1_lives</c>の減少を数えても同じ数になるが、全tickを読まなければならないので使わない。</remarks>
public static class StoryRecords
{
    /// <summary>Story / Extraの全プレイ。</summary>
    /// <remarks>他人のリプレイを再生して記録したマッチも含む。除くには<see cref="Repository.ForeignSessionIds"/>と突き合わせる。</remarks>
    public static List<StoryPlay> StoryPlays(SqliteConnection c)
    {
        ArgumentNullException.ThrowIfNull(c);

        // SessionProtection.FinalScoreBestsのSELECTと似ているが、そちらはモード・キャラ・難易度ごとに集計した値しか返さない
        var head = new Dictionary<long, (long? Mode, long? Diff, long? Ch, double? InitLives,
                                         long? StageMax, long? FinalScore)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText =
                "SELECT s.session_id,m.game_mode,m.difficulty,m.p1_character,m.initial_lives,"
              + "MAX(st.stage_number) sm,MAX(st.score_at_end) fin "
              + "FROM sessions s JOIN session_metadata m USING(session_id) "
              + "JOIN stages st ON st.session_id=s.session_id "
              + "WHERE m.game_mode IN (0,1) AND st.stage_number IS NOT NULL "
              + "AND st.score_at_end IS NOT NULL GROUP BY s.session_id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var sid = r.GetInt64(0);
                head[sid] = (MatchBests.Long(r, 1), MatchBests.Long(r, 2), MatchBests.Long(r, 3),
                            r.IsDBNull(4) ? null : r.GetDouble(4),
                            MatchBests.Long(r, 5), MatchBests.Long(r, 6));
            }
        }

        // StateMachineはLIVES_LOSTとEXTENDを1Pの分だけside=1で書く
        var counts = new Dictionary<(long Sid, string Type), int>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText =
                "SELECT session_id,event_type,COUNT(*) FROM events "
              + "WHERE event_type IN ('LIVES_LOST','EXTEND') AND side=1 "
              + "GROUP BY session_id,event_type";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                counts[(r.GetInt64(0), r.GetString(1))] = checked((int)r.GetInt64(2));
        }

        var rows = new List<StoryPlay>();
        foreach (var (sid, h) in head)
        {
            var misses = counts.TryGetValue((sid, "LIVES_LOST"), out var m) ? m : 0;
            var extends = counts.TryGetValue((sid, "EXTEND"), out var e) ? e : 0;
            var finalLives = StoryRecordRules.FinalLivesOf(h.InitLives, extends, misses);
            rows.Add(new StoryPlay(sid, h.Mode, h.Ch, h.Diff, h.StageMax, h.FinalScore,
                                   misses, extends, h.InitLives, finalLives));
        }
        rows.Sort((a, b) => a.SessionId.CompareTo(b.SessionId));
        return rows;
    }

    /// <summary>本体DBのパスを指定して読む。</summary>
    /// <exception cref="FileNotFoundException">本体DBがないか開けない。空を返すと記録が0件の場合と区別できない。</exception>
    public static (IReadOnlyList<StoryPlay> Plays, IReadOnlyList<StoryCharacterRecord> Records)
        Read(string mainDb)
    {
        using var db = RecordDb.OpenReadOnly(mainDb)
            ?? throw new FileNotFoundException("本体DBを読み取り専用で開けません: " + mainDb, mainDb);
        var plays = StoryPlays(db.Connection);
        return (plays, StoryRecordRules.StoryCharacterRecords(plays));
    }
}
