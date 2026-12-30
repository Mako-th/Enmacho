using System.Security.Cryptography;
using System.Text;
using TH09.Analysis;

namespace TH09.Shell.Data;

/// <summary>履歴の絞り込み。両方の条件に合う行だけが残る。</summary>
/// <param name="Kind">実プレイ・リプレイ再生・すべてのどれか。</param>
/// <param name="OnlyOutsideReplayTab">リプレイタブに出ないマッチだけにするか。</param>
internal sealed record HistoryFilter(HistoryKind Kind, bool OnlyOutsideReplayTab);

/// <summary>履歴タブが1回に読む内容。</summary>
/// <param name="Rows">すべてのマッチ。絞り込みも並べ替えもしていない。</param>
/// <param name="Protected">整理で消さないマッチのID（<see cref="TH09.Record.SessionProtection"/>）。</param>
/// <param name="Signature"><see cref="HistoryQuery.Signature"/>の値。前と同じなら画面を描き直さない。</param>
internal sealed record HistorySnapshot(List<HistoryRow> Rows, HashSet<long> Protected, string Signature);

/// <summary>本体DBから履歴タブの一覧を作る。</summary>
/// <remarks>マッチ・面・ラウンド・クリアボーナスを別々に読み、C#でマッチごとにまとめる（<see cref="ReplayListQuery"/>と同じ作り）。</remarks>
internal static class HistoryQuery
{
    /// <summary>マッチを1行ずつ、新しい順に読むSQL。</summary>
    /// <remarks>
    /// リプレイが複数紐付いていれば<c>replay_id</c>がいちばん小さいものを使う。何本あったかも返す。
    /// <c>session_metadata</c>は<c>LEFT JOIN</c>にする。記録の途中で終わったマッチには行がないことがあり、<c>JOIN</c>では一覧から消えてしまう。
    /// </remarks>
    public const string SqlSessions = """
        SELECT s.session_id,
               s.started_at,
               s.status,
               m.game_mode,
               m.difficulty,
               m.p1_character,
               m.p2_character,
               m.execution_type,
               (SELECT COUNT(*)        FROM session_replays x WHERE x.session_id = s.session_id) AS replay_count,
               (SELECT MIN(x.replay_id) FROM session_replays x WHERE x.session_id = s.session_id) AS replay_id,
               -- replaysに行がある紐付けの数。replay_countはreplaysの行が消えた紐付けも数える。
               -- 列は添字で読むので新しい列は最後に足す
               (SELECT COUNT(*) FROM session_replays x JOIN replays rp ON rp.replay_id = x.replay_id
                 WHERE x.session_id = s.session_id) AS replay_tab_count
          FROM sessions s
          LEFT JOIN session_metadata m ON m.session_id = s.session_id
         ORDER BY s.session_id DESC
        """;

    /// <summary>面を読むSQL。マッチごとに<c>stage_record_id</c>の順なので最後の行が最後の面になる。</summary>
    public const string SqlStages = """
        SELECT st.session_id,
               st.stage_record_id,
               st.lives_at_end,
               st.score_at_end,
               -- Matchで勝ったサイド。最初の面の値を使う（統計と同じ）
               st.winner_side
          FROM stages st
         ORDER BY st.session_id, st.stage_record_id
        """;

    /// <summary>クリアボーナスを読むSQL。どの面にもスコアがないときに最後の<c>score_after_bonus</c>を最終スコアにする。</summary>
    public const string SqlClearBonuses = """
        SELECT cb.session_id,
               cb.clear_bonus_id,
               cb.score_after_bonus
          FROM clear_bonuses cb
         ORDER BY cb.session_id, cb.clear_bonus_id
        """;

    /// <summary>マッチ1件分の面をまとめた値。</summary>
    private sealed class StageFold
    {
        public double? LastLives;
        public long? MaxScore;
        /// <summary>最初の面の<c>winner_side</c>。</summary>
        public int? FirstWinner;
    }

    /// <summary>すべてのマッチを読む。絞り込みも並べ替えもしない。</summary>
    public static List<HistoryRow> LoadAll(AnalysisDb db)
    {
        var stages = FoldStages(db);
        // 到達した面とラウンドはリプレイタブと同じ方法で求める
        var reach = ReplayListQuery.FoldStages(db);
        var rounds = ReplayListQuery.FoldRounds(db);
        var lastBonusScore = FoldLastBonusScore(db);
        // 走査が付けた紐付け。種別（走査・リプレイ・マッチ記録のみ）を決めるのに使う
        var scanLinks = RecordKinds.ReadScanLinks(db);
        // 走査したマッチのstarted_atは走査した時刻なので日時の列には紐付いたリプレイの日時を出す
        var when = SessionWhen.Load(db);
        var rows = new List<HistoryRow>();

        TrackerDb.ForEachRow(db, SqlSessions, r =>
        {
            var sessionId = r.GetInt64(0);
            var startedAt = TrackerDb.StringOrNull(r, 1);
            var status = TrackerDb.StringOrNull(r, 2);
            var gameMode = TrackerDb.Int32OrNull(r, 3);
            var difficulty = TrackerDb.Int32OrNull(r, 4);
            var p1 = TrackerDb.Int32OrNull(r, 5);
            var p2 = TrackerDb.Int32OrNull(r, 6);
            var executionType = TrackerDb.StringOrNull(r, 7);
            var replayCount = r.GetInt32(8);
            var replayId = TrackerDb.Int64OrNull(r, 9);
            var replayTabCount = r.GetInt32(10);

            // 面が1つもないマッチ（プレイの途中など）では残機もスコアもnullのままにする。ラウンドやクリアボーナスの値で補うと途中の値を最後の値として出してしまう
            // 面はあるが値がNULLのときだけ補う
            var sf = stages.TryGetValue(sessionId, out var s) ? s : null;
            var rf = rounds.TryGetValue(sessionId, out var r0) ? r0 : null;
            double? finalLives = null;
            long? finalScore = null;
            if (sf is not null)
            {
                finalLives = sf.LastLives ?? rf?.LastLives;
                finalScore = StoryFinalScore.OrBonus(sf.MaxScore, lastBonusScore.TryGetValue(sessionId, out var sc) ? sc : null);
            }

            // リプレイタブと同じ関数を使う。最後のラウンドが属する面を使い、分からなければ最後の面を使う
            var rch = reach.TryGetValue(sessionId, out var rc) ? rc : null;
            var reachStage = ReplayListQuery.ResolveReachStage(rch?.StageNumberById, rch?.LastStageNumber,
                                                               rf?.LastStageRecordId);

            rows.Add(new HistoryRow
            {
                SessionId = sessionId,
                StartedAtRaw = startedAt,
                When = when.For(sessionId, startedAt),
                Status = status,
                GameMode = gameMode,
                Difficulty = difficulty,
                P1Character = p1,
                P2Character = p2,
                ExecutionType = executionType,
                HasReplay = replayCount > 0,
                ReplayId = replayId,
                ReplayCount = replayCount,
                InReplayTab = replayTabCount > 0,
                Kind = RecordKinds.Of(scanLinks.Sessions.Contains(sessionId), replayCount > 0),
                FinalLives = finalLives,
                FinalScore = finalScore,
                // 時間の入ったラウンドが1つもなければ0ではなくnullにする
                TotalFrames = rf is not null && rf.AnyFrames ? rf.TotalFrames : null,
                ReachStage = reachStage,
                ReachRound = rf?.LastRoundNumber,
                WinnerSide = sf?.FirstWinner,
                Rounds1Won = rf?.Won1 ?? 0,
                Rounds2Won = rf?.Won2 ?? 0,
            });
        });

        return rows;
    }

    /// <summary>本体DBを1回読み、整理で消さないマッチに印を付けて返す。</summary>
    /// <param name="mainDb">本体DBのパス。一覧は<see cref="TrackerDb.MainDbPath"/>から読むので呼ぶ前に同じパスを入れておく。</param>
    /// <remarks>読めなければ例外を出す。呼び出し側が画面の<c>StatusText</c>に出す。</remarks>
    public static HistorySnapshot Read(string mainDb)
    {
        List<HistoryRow> rows;
        using (var db = TrackerDb.OpenMainDb())
            rows = LoadAll(db);
        var prot = TH09.Record.HistoryMaintenance.ProtectedSessionIds(mainDb);
        foreach (var row in rows) row.IsProtected = prot.Contains(row.SessionId);
        return new HistorySnapshot(rows, prot, Signature(rows, prot));
    }

    /// <summary>画面に出る内容から作るハッシュ（SHA-256の16進数）。自動更新で描き直すかを決めるのに使う。</summary>
    public static string Signature(IReadOnlyList<HistoryRow> rows, IReadOnlySet<long> protectedIds)
    {
        var sb = new StringBuilder();
        sb.Append(rows.Count).Append('\n');
        foreach (var row in rows)
        {
            sb.Append(row.SessionId).Append('\t');
            foreach (var col in HistoryColumns.All)
                sb.Append(row.Text(col.Key)).Append('\t');
            sb.Append(protectedIds.Contains(row.SessionId) ? '1' : '0').Append('\t');
            // 列には出ないが絞り込みに使う。入れないとリプレイの登録だけが消えたときに画面が描き直されない
            sb.Append(row.InReplayTab ? '1' : '0').Append('\n');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant();
    }

    public static List<HistoryRow> Filter(IEnumerable<HistoryRow> rows, HistoryFilter f)
    {
        var outRows = new List<HistoryRow>();
        foreach (var row in rows)
        {
            // execution_typeが空のマッチは実プレイとみなす（IsReplayPlaybackがfalseになる）
            if (f.Kind == HistoryKind.LivePlay && row.IsReplayPlayback) continue;
            if (f.Kind == HistoryKind.ReplayPlayback && !row.IsReplayPlayback) continue;
            if (f.OnlyOutsideReplayTab && row.InReplayTab) continue;
            outRows.Add(row);
        }
        return outRows;
    }

    /// <summary>並べ替える。値のない行は昇順でも降順でも最後に置く。</summary>
    public static void Sort(List<HistoryRow> rows, HistorySortKey key, bool descending)
    {
        rows.Sort((a, b) =>
        {
            var c = CompareBy(a, b, key, descending);
            // 値が同じ行は新しい順に並べる。並べ替えるたびに順序が変わるのを防ぐ
            return c != 0 ? c : b.SessionId.CompareTo(a.SessionId);
        });
    }

    private static int CompareBy(HistoryRow a, HistoryRow b, HistorySortKey key, bool desc) => key switch
    {
        HistorySortKey.SessionId => ReplayListQuery.Cmp<long>(a.SessionId, b.SessionId, desc),
        // 画面に出る日時で並べる。日付だけの行は0時とみなす
        HistorySortKey.StartedAt => ReplayListQuery.Cmp(a.SortAt, b.SortAt, desc),
        HistorySortKey.Mode => ReplayListQuery.Cmp(a.GameMode, b.GameMode, desc),
        HistorySortKey.Difficulty => ReplayListQuery.Cmp(a.Difficulty, b.Difficulty, desc),
        // キャラはIDではなく、画面用に決めた順（ReplayLabels.DisplayOrder）で並べる
        HistorySortKey.P1Character => ReplayListQuery.Cmp(ReplayLabels.DisplayRank(a.P1Character),
                                                          ReplayLabels.DisplayRank(b.P1Character), desc),
        // Story / Extraの2Pは画面に「—」と出るので値なしとみなす
        HistorySortKey.P2Character => ReplayListQuery.Cmp(ReplayLabels.DisplayRank(a.IsStory ? null : a.P2Character),
                                                          ReplayLabels.DisplayRank(b.IsStory ? null : b.P2Character), desc),
        HistorySortKey.Lives => ReplayListQuery.Cmp(a.IsStory ? a.FinalLives : null,
                                                    b.IsStory ? b.FinalLives : null, desc),
        HistorySortKey.Score => ReplayListQuery.Cmp(a.IsStory ? a.FinalScore : null,
                                                    b.IsStory ? b.FinalScore : null, desc),
        // 画面の分秒は丸めてあるので元のフレーム数で並べる
        HistorySortKey.Time => ReplayListQuery.Cmp(a.TotalFrames, b.TotalFrames, desc),
        HistorySortKey.Result => ReplayListQuery.Cmp(a.ResultOrder, b.ResultOrder, desc),
        HistorySortKey.Status => ReplayListQuery.CmpText(a.Status, b.Status, desc),
        HistorySortKey.HasReplay => ReplayListQuery.Cmp<int>(a.HasReplay ? 1 : 0, b.HasReplay ? 1 : 0, desc),
        // 走査 → リプレイ → マッチ記録のみの順
        HistorySortKey.Kind => ReplayListQuery.Cmp<int>((int)a.Kind, (int)b.Kind, desc),
        _ => 0,
    };

    private static Dictionary<long, StageFold> FoldStages(AnalysisDb db)
    {
        var map = new Dictionary<long, StageFold>();
        TrackerDb.ForEachRow(db, SqlStages, r =>
        {
            var sid = r.GetInt64(0);
            var created = false;
            if (!map.TryGetValue(sid, out var f)) { map[sid] = f = new StageFold(); created = true; }
            // 残機は最後の面の値を使う。NULLなら前の面の値を残さずNULLにし、呼び出し側がラウンドの値で補う。スコアはすべての面の最大
            f.LastLives = TrackerDb.DoubleOrNull(r, 2);
            f.MaxScore = StoryFinalScore.Fold(f.MaxScore, TrackerDb.Int64OrNull(r, 3));
            if (created) f.FirstWinner = TrackerDb.Int32OrNull(r, 4);
        });
        return map;
    }

    private static Dictionary<long, long> FoldLastBonusScore(AnalysisDb db)
    {
        var map = new Dictionary<long, long>();
        TrackerDb.ForEachRow(db, SqlClearBonuses, r =>
        {
            var sid = r.GetInt64(0);
            var v = TrackerDb.Int64OrNull(r, 2);
            if (v is long n) map[sid] = n; else map.Remove(sid);
        });
        return map;
    }
}
