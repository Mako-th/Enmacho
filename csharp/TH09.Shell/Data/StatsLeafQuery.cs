using System.Globalization;
using TH09.Analysis;
using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>Story / Extraの1プレイ（1マッチ）。プレイ単位の要約カードと集計に使う。</summary>
/// <remarks>ラウンドごとの行（<see cref="StatsStageRow"/>）とは別に持つ。面や相手キャラで絞り込んでもプレイ回数や最終スコアの件数が変わらないようにするため。</remarks>
internal sealed class StatsPlayRow
{
    /// <summary><c>sessions.session_id</c>。</summary>
    public required long SessionId { get; init; }

    public required string WhenText { get; init; }

    /// <summary>0 = Story、1 = Extra。</summary>
    public required int? Mode { get; init; }

    public required int? Difficulty { get; init; }

    public required int? MyCharacter { get; init; }

    public required bool IsOwn { get; init; }

    /// <summary>最終残機。最後の面の<c>stages.lives_at_end</c>。なければ最後のラウンドの<c>rounds.lives_1_at_end</c>。</summary>
    public required double? Lives { get; init; }

    /// <summary>最終スコア。最後の面の値ではなく、マッチ内の<c>stages.score_at_end</c>の最大（<see cref="StoryFinalScore"/>）。</summary>
    public required long? Score { get; init; }

    public required long? Frames { get; init; }

    /// <summary>SP由来スコアの合計。Layer 1の集計がないラウンドが1つでもあれば<c>null</c>。</summary>
    public required long? SpellPoints { get; init; }
}

/// <summary>統計タブが使うデータ。本体DBから1回で読む。</summary>
internal sealed class StatsPayload
{
    /// <summary>対戦の区分ごとの行。1行 = 1マッチ。HiganRToolの印から数えた試合も入っている。</summary>
    public required IReadOnlyDictionary<StatsSection, List<StatsMatchRow>> Matches { get; init; }

    /// <summary>Story / Extraの行。1行 = 1ラウンド。</summary>
    public required List<StatsStageRow> Stages { get; init; }

    /// <summary>Story / Extraのプレイ。1行 = 1マッチ。</summary>
    public required List<StatsPlayRow> Plays { get; init; }

    /// <summary>走査で作ったマッチの番号 → 走査したリプレイの番号。出典の文に使う。</summary>
    public required IReadOnlyDictionary<long, long> ScanBySession { get; init; }

    /// <summary>未走査のリプレイから求めた面ごとのスコア。他人のリプレイも含み、<see cref="StatsView"/>が絞り込む。</summary>
    public required IReadOnlyList<TH09.Rules.ReplaySegmentScore> ReplaySegments { get; init; }

    /// <summary>未走査のリプレイから求めた最終スコアの概算。他人のリプレイも含み、<see cref="StatsView"/>が絞り込む。</summary>
    public required IReadOnlyList<TH09.Rules.ReplayFinalScore> ReplayFinals { get; init; }

    /// <summary>Story / Extraの1プレイごとの記録。キャラ別記録に使う。</summary>
    /// <remarks>他人のプレイと自分の側が決まらなかったプレイも含む。<see cref="StatsView.Records"/>が絞り込む。</remarks>
    public required IReadOnlyList<TH09.Rules.StoryPlay> StoryPlays { get; init; }

    /// <summary>読んだマッチの総数。集計から外したマッチも含む。</summary>
    public required int SessionCount { get; init; }

    /// <summary>自分の側が決まらず集計から外したマッチの数（区分ごと）。推測で決めずに外し、件数を画面に出す。</summary>
    public required IReadOnlyDictionary<StatsSection, int> Skips { get; init; }

    /// <summary>自分の名前のうち最も多く使われているもの。</summary>
    public required string? MyName { get; init; }

    /// <summary>利用者が1人にまとめた相手。読めなければ空。</summary>
    public required IReadOnlyList<PlayerGroup> PlayerGroups { get; init; }

    /// <summary>自分の判定に使った名前と件数。</summary>
    public required IReadOnlyList<(string Name, int Count)> OwnNames { get; init; }

    /// <summary>相手の名前としても出てくるので判定に使わなかった名前と件数。</summary>
    public required IReadOnlyList<(string Name, int Count)> DroppedNames { get; init; }

    /// <summary>プレイヤー名で自分の側を判定したマッチの数。利用者が<c>own_override</c>で1Pか2Pに決めたマッチは、名前を使わないので数えない。</summary>
    public required int NameUsed { get; init; }

    /// <summary><see cref="NameUsed"/>のうち、名前から分かった側が<c>replays.owner_side</c>（登録時の自動判定）と違うマッチの数。</summary>
    /// <remarks>側の判定では<c>owner_side</c>より名前を優先する。食い違いがあったことを画面で知らせるために数える。</remarks>
    public required int NameConflict { get; init; }

    /// <summary><see cref="Skips"/>のうち、自分のリプレイだが側が不明（<c>own_override</c>か<c>owner_side</c>が3）でほかの情報でも側が決まらなかったマッチの数。</summary>
    /// <remarks>「自分指定」を選んだリプレイが統計に出ない理由を画面で知らせるために数える。</remarks>
    public int OwnUnknownSideSkipped { get; init; }

    /// <summary>HiganRToolの印から数えた試合の内訳。数えた試合の行は<see cref="Matches"/>の<see cref="StatsSection.MatchHigan"/>に入っている。</summary>
    public MarkMatchTally MarkTally { get; init; } = MarkMatchTally.None;

    /// <summary>対戦の区分の行。Story / Extraなら空。</summary>
    public IReadOnlyList<StatsMatchRow> MatchRows(StatsSection section)
        => Matches.TryGetValue(section, out var v) ? v : [];
}

/// <summary>統計タブに出すデータを本体DBから読み、絞り込み・集計・要約カードの作成をする。</summary>
/// <remarks>本体DBには書き込まない。Layer 0も開かない。ラウンドごとの集計はLayer 1の<c>round_metrics</c>から読む。</remarks>
internal static class StatsLeafQuery
{
    // 最短時間を選ぶときにこれより短いラウンドを除く（フレーム）。自己ベストの時間の下限RecordLabels.MinStageTimeFramesと同じ値にする
    public const int MinStageFrames = 300;


    // ふつうに終わったラウンドのrounds.status。画面には出さない
    private const string RoundCompleted = "completed";

    /// <summary>ラウンド。<see cref="BuildStageRows"/>が次の行を次のラウンドとして使うので並びを変えない。</summary>
    public const string SqlRounds = """
        SELECT session_id,stage_record_id,round_record_id,round_number,
               winner_side,duration_frames,lives_1_at_end,status,
               score_1_at_start,score_1_at_end,score_2_at_end,
               life_1_raw_at_end,life_2_raw_at_end
          FROM rounds
         ORDER BY round_record_id
        """;

    /// <summary>Layer 1の集計。SP由来スコアと自分の側にボスがいた時間（tick）を1Pと2Pそれぞれで持つ。</summary>
    public const string SqlRoundMetrics = """
        SELECT round_record_id,p1_spell_points_total,p2_spell_points_total,
               p1_boss_present_ticks,p2_boss_present_ticks
          FROM round_metrics
        """;

    public const string SqlStages = """
        SELECT session_id,stage_record_id,stage_number,opponent_character,
               score_at_start,score_at_end,lives_at_end,winner_side,clear_bonus_id
          FROM stages
         ORDER BY stage_record_id
        """;

    /// <summary>クリアボーナス。スコアの差から求めずに記録された値を使う。</summary>
    public const string SqlClearBonuses = """
        SELECT clear_bonus_id,total_bonus FROM clear_bonuses
        """;

    /// <summary>ネット対戦をその場で記録したときの自分の席（0 = 決まっていない、1 = 1P、2 = 2P）。</summary>
    public const string SqlNetPlay = """
        SELECT session_id,seat FROM session_net_play
        """;


    /// <summary>マッチ。1マッチ1行。</summary>
    /// <remarks>
    /// 複数のリプレイに紐付いたマッチではリプレイを1本だけ選ぶ。選ばないと結合で行が増えて同じマッチを2回数える。選ぶ部分のSQLは<see cref="ScanLink.PrimaryReplaySql"/>と同じ文にする。
    /// <c>higan_mark</c>は選んだリプレイにHiganRToolのネット対戦の印があれば1、なければ0。条件は<c>ReplayMarkNet.ExistsSql</c>と同じにする。
    /// </remarks>
    public const string SqlSessions = """
        SELECT s.session_id sid,s.started_at,
               m.game_mode,m.difficulty,m.p1_character,m.p2_character,
               m.p1_control,m.p2_control,m.execution_type,
               r.replay_id,r.source,r.p1_name,r.p2_name,r.owner_side,r.own_override,
               EXISTS(SELECT 1 FROM replay_marks mk WHERE mk.replay_id = sr.replay_id AND mk.status = 'net') higan_mark
          FROM sessions s JOIN session_metadata m USING(session_id)
          LEFT JOIN session_replays sr ON sr.session_id = s.session_id AND sr.replay_id =
               (SELECT x.replay_id FROM session_replays x WHERE x.session_id = s.session_id ORDER BY x.link_confidence DESC, x.replay_id LIMIT 1)
          LEFT JOIN replays r ON r.replay_id=sr.replay_id
         ORDER BY s.session_id
        """;

    private sealed class RoundRec
    {
        public long SessionId;
        public long? StageRecordId;
        public long RoundRecordId;
        public int? Number;
        public int? WinnerSide;
        public int? Frames;
        public double? LivesAtEnd;
        public string? Status;
        public long? Score1AtStart;
        public long? Score1AtEnd;
        public long? Score2AtEnd;
        // 残ライフ（life_raw、0〜10。被弾で減る）。残機（lives）とは別の値。Matchでは残機がいつも0だが残ライフは記録されている
        public int? Life1AtEnd;
        public int? Life2AtEnd;
    }

    private sealed class StageRec
    {
        public long SessionId;
        public long StageRecordId;
        public int? Number;
        public int? Opponent;
        public long? ScoreAtStart;
        public long? ScoreAtEnd;
        public double? LivesAtEnd;
        public int? WinnerSide;
        public long? ClearBonusId;
    }

    private sealed class MetricRec
    {
        public long? P1Spell;
        public long? P2Spell;
        public long? P1Boss;
        public long? P2Boss;

        public long? Spell(int side) => side == 1 ? P1Spell : P2Spell;
        public long? Boss(int side) => side == 1 ? P1Boss : P2Boss;
    }

    /// <summary>統計タブが使うデータをすべて読む。絞り込みと並べ替えは後で<see cref="StatsView"/>が行う。</summary>
    /// <remarks><c>round_metrics</c>・<c>clear_bonuses</c>・<c>session_net_play</c>・相手をまとめた指定は読めなくてもログに書いて値がないものとして続ける。</remarks>
    /// <param name="includeMarks">走査していないリプレイの勝敗をHiganRToolの印から足すか。<c>false</c>にするのは印を含まない期待値と比べる検査用の出力だけ（<see cref="DumpFlags.NoMarksFlag"/>）。</param>
    public static StatsPayload LoadAll(AnalysisDb db, bool includeMarks = true)
    {
        var roundsBySession = new Dictionary<long, List<RoundRec>>();
        var roundsByStage = new Dictionary<long, List<RoundRec>>();
        TrackerDb.ForEachRow(db, SqlRounds, r =>
        {
            var rec = new RoundRec
            {
                SessionId = r.GetInt64(0),
                StageRecordId = TrackerDb.Int64OrNull(r, 1),
                RoundRecordId = r.GetInt64(2),
                Number = TrackerDb.Int32OrNull(r, 3),
                WinnerSide = TrackerDb.Int32OrNull(r, 4),
                Frames = TrackerDb.Int32OrNull(r, 5),
                LivesAtEnd = TrackerDb.DoubleOrNull(r, 6),
                Status = TrackerDb.StringOrNull(r, 7),
                Score1AtStart = TrackerDb.Int64OrNull(r, 8),
                Score1AtEnd = TrackerDb.Int64OrNull(r, 9),
                Score2AtEnd = TrackerDb.Int64OrNull(r, 10),
                Life1AtEnd = TrackerDb.Int32OrNull(r, 11),
                Life2AtEnd = TrackerDb.Int32OrNull(r, 12),
            };
            Add(roundsBySession, rec.SessionId, rec);
            if (rec.StageRecordId is long srid) Add(roundsByStage, srid, rec);
        });

        var metrics = new Dictionary<long, MetricRec>();
        try
        {
            TrackerDb.ForEachRow(db, SqlRoundMetrics, r => metrics[r.GetInt64(0)] = new MetricRec
            {
                P1Spell = TrackerDb.Int64OrNull(r, 1),
                P2Spell = TrackerDb.Int64OrNull(r, 2),
                P1Boss = TrackerDb.Int64OrNull(r, 3),
                P2Boss = TrackerDb.Int64OrNull(r, 4),
            });
        }
        catch (Exception ex)
        {
            metrics.Clear();
            LogUnreadable("round_metrics", ex);
        }

        var stagesBySession = new Dictionary<long, List<StageRec>>();
        TrackerDb.ForEachRow(db, SqlStages, r => Add(stagesBySession, r.GetInt64(0), new StageRec
        {
            SessionId = r.GetInt64(0),
            StageRecordId = r.GetInt64(1),
            Number = TrackerDb.Int32OrNull(r, 2),
            Opponent = TrackerDb.Int32OrNull(r, 3),
            ScoreAtStart = TrackerDb.Int64OrNull(r, 4),
            ScoreAtEnd = TrackerDb.Int64OrNull(r, 5),
            LivesAtEnd = TrackerDb.DoubleOrNull(r, 6),
            WinnerSide = TrackerDb.Int32OrNull(r, 7),
            ClearBonusId = TrackerDb.Int64OrNull(r, 8),
        }));

        var bonus = new Dictionary<long, long>();
        try
        {
            TrackerDb.ForEachRow(db, SqlClearBonuses, r =>
            {
                if (TrackerDb.Int64OrNull(r, 1) is long v) bonus[r.GetInt64(0)] = v;
            });
        }
        catch (Exception ex)
        {
            bonus.Clear();
            LogUnreadable("clear_bonuses", ex);
        }

        var seats = new Dictionary<long, int?>();
        try
        {
            TrackerDb.ForEachRow(db, SqlNetPlay, r => seats[r.GetInt64(0)] = TrackerDb.Int32OrNull(r, 1));
        }
        catch (Exception ex)
        {
            seats.Clear();
            LogUnreadable("session_net_play", ex);
        }

        IReadOnlyList<PlayerGroup> playerGroups = [];
        try
        {
            playerGroups = TH09.Record.PlayerGroups.Read(db.Path);
        }
        catch (Exception ex)
        {
            LogUnreadable("players", ex);
        }
        var groupByName = playerGroups.SelectMany(g => g.Names.Select(n => (Name: n, Group: g)))
                                      .ToDictionary(x => x.Name, x => x.Group, StringComparer.Ordinal);

        var sessionWhen = SessionWhen.Load(db);
        var (keepNames, dropNames, myName) = OwnNames(db);
        var names = keepNames.Select(x => x.Name).ToList();
        // 名前の比べ方はリプレイの登録と同じ設定を使う
        var ignoreCase = TH09.Record.OwnNameReader.IgnoreCaseFromConfig();
        var partial = TH09.Record.OwnNameReader.PartialFromConfig();

        var matches = new Dictionary<StatsSection, List<StatsMatchRow>>
        {
            [StatsSection.MatchCpu] = [],
            [StatsSection.MatchNet] = [],
            [StatsSection.MatchLocal] = [],
            [StatsSection.MatchHigan] = [],
        };
        var stageRows = new List<StatsStageRow>();
        var plays = new List<StatsPlayRow>();
        var skips = new Dictionary<StatsSection, int>
        {
            [StatsSection.StoryExtra] = 0,
            [StatsSection.MatchCpu] = 0,
            [StatsSection.MatchNet] = 0,
            [StatsSection.MatchLocal] = 0,
            [StatsSection.MatchHigan] = 0,
        };
        var sessionCount = 0;
        var nameUsed = 0;
        var nameConflict = 0;
        var ownUnknownSkipped = 0;

        // 観戦した試合と途中で終わった試合は走査してあっても数えない
        var notCounted = includeMarks ? StatsMarkMatches.ReadNotCounted(db) : [];
        TrackerDb.ForEachRow(db, SqlSessions, r =>
        {
            sessionCount++;
            var sid = r.GetInt64(0);
            var startedAt = TrackerDb.StringOrNull(r, 1);
            var gameMode = TrackerDb.Int32OrNull(r, 2);
            var difficulty = TrackerDb.Int32OrNull(r, 3);
            var p1Char = TrackerDb.Int32OrNull(r, 4);
            var p2Char = TrackerDb.Int32OrNull(r, 5);
            var p1Control = TrackerDb.Int32OrNull(r, 6);
            var p2Control = TrackerDb.Int32OrNull(r, 7);
            var execType = TrackerDb.StringOrNull(r, 8);
            var replayId = TrackerDb.Int64OrNull(r, 9);
            var source = TrackerDb.StringOrNull(r, 10);
            var p1Name = TrackerDb.StringOrNull(r, 11);
            var p2Name = TrackerDb.StringOrNull(r, 12);
            var ownerSide = TrackerDb.Int32OrNull(r, 13);
            var ownOverride = TrackerDb.Int32OrNull(r, 14);
            var higanMark = r.GetInt64(15) != 0;
            // 外すのはリプレイを再生した記録だけ。その場で記録したプレイとリプレイの紐付けは推測なので紐付いたリプレイの印を理由に外さない
            if (TH09.Rules.SessionSide.IsReplayPlayback(execType)
                && replayId is long played && notCounted.Contains(played))
                return;

            // 側が決まらず外した件数も区分ごとに数えるので区分を先に決める
            var section = Bucket(gameMode, source, execType, p1Control, p2Control, higanMark);
            seats.TryGetValue(sid, out var seat);
            // 手で1Pか2Pに決めた側は名前より優先する（SessionSide.Of）ので、名前で判定した件数にも食い違いにも入れない
            if (ownOverride is not (1 or 2) && SideByName(p1Name, p2Name, names, ignoreCase, partial) is int byName)
            {
                nameUsed++;
                if (ownerSide is 1 or 2 && ownerSide != byName) nameConflict++;
            }
            var (side, isOwn, provisional) =
                SelfSide(ownOverride, ownerSide, p1Name, p2Name, names, replayId, p1Control, p2Control,
                         seat, execType, ignoreCase, partial);
            if (side is not int me)
            {
                skips[section]++;
                if (replayId is not null && TH09.Rules.ReplayOwn.Of(ownOverride, ownerSide) is (true, null))
                    ownUnknownSkipped++;
                return;
            }
            var foe = me == 1 ? 2 : 1;

            var rs = roundsBySession.TryGetValue(sid, out var rl) ? rl : [];
            long frames = 0;
            var roundWins = 0;
            var roundLosses = 0;
            long spell = 0, boss = 0;
            var metricsMissing = 0;
            foreach (var x in rs)
            {
                frames += x.Frames ?? 0;
                if (x.WinnerSide == me) roundWins++;
                else if (x.WinnerSide == foe) roundLosses++;
                if (!metrics.TryGetValue(x.RoundRecordId, out var m)) { metricsMissing++; continue; }
                spell += m.Spell(me) ?? 0;
                boss += m.Boss(me) ?? 0;
            }
            // 1ラウンドでもLayer 1の集計がないと合計が実際より少なくなる。0と区別して「未集計」と出せるようにnullにする
            long? spellPoints = metricsMissing > 0 ? null : spell;
            long? bossFrames = metricsMissing > 0 ? null : boss;
            // 合計が0なら時間の記録がないとみなす
            long? totalFrames = frames == 0 ? null : frames;

            // 走査したマッチのstarted_atは走査した時刻なので日時はリプレイから決める
            var sw = sessionWhen.For(sid, startedAt);
            var whenText = sw.FromReplay ? FormatWhen(sw.At, sw.HasTime) : FormatWhen(startedAt);
            var myChar = me == 1 ? p1Char : p2Char;
            var foeChar = me == 1 ? p2Char : p1Char;
            var stages = stagesBySession.TryGetValue(sid, out var sl) ? sl : [];

            if (section == StatsSection.StoryExtra)
            {
                long? maxEnd = null;
                foreach (var st in stages)
                {
                    if (st.Number is null) continue;
                    BuildStageRows(stageRows, sid, whenText, gameMode, difficulty, myChar,
                                   isOwn, st, roundsByStage, bonus);
                    maxEnd = StoryFinalScore.Fold(maxEnd, st.ScoreAtEnd);
                }
                double? lives = stages.Count > 0 ? stages[^1].LivesAtEnd : null;
                if (lives is null && rs.Count > 0) lives = rs[^1].LivesAtEnd;

                plays.Add(new StatsPlayRow
                {
                    SessionId = sid,
                    WhenText = whenText,
                    Mode = gameMode,
                    Difficulty = difficulty,
                    MyCharacter = myChar,
                    IsOwn = isOwn,
                    Lives = lives,
                    Score = maxEnd,
                    Frames = totalFrames,
                    SpellPoints = spellPoints,
                });
                return;
            }

            // stages.score_at_endはいつも1Pのスコアで自分が2Pだと相手の点になる。最後のラウンドの自分の側の列を使う
            long? score = null;
            for (var i = rs.Count - 1; i >= 0; i--)
            {
                var v = me == 1 ? rs[i].Score1AtEnd : rs[i].Score2AtEnd;
                if (v is long got) { score = got; break; }
            }

            var win = stages.Count > 0 ? stages[0].WinnerSide : null;
            // プレイヤー名はリプレイの親フォルダの名前「A vs B」を分けたもの
            var rawName = (me == 1 ? p2Name : p1Name) ?? "";
            var group = groupByName.GetValueOrDefault(rawName);
            matches[section].Add(new StatsMatchRow
            {
                SessionId = sid,
                Section = section,
                WhenText = whenText,
                Difficulty = difficulty,
                MyCharacter = myChar,
                FoeCharacter = foeChar,
                OpponentName = group?.DisplayName ?? rawName,
                RawOpponentName = rawName,
                OpponentGroup = group?.PlayerId,
                Win = win == me ? 1 : win is 1 or 2 ? 0 : null,
                Frames = totalFrames,
                RoundWins = roundWins,
                RoundLosses = roundLosses,
                Score = score,
                SpellPoints = spellPoints,
                BossFrames = bossFrames,
                IsOwn = isOwn,
                MySide = me,
                IsProvisional = provisional,
                Rounds = MakeRounds(rs.Select(x => (x.Number, x.Frames, x.Status, x.WinnerSide,
                                                   x.Life1AtEnd, x.Life2AtEnd)), me, null),
            });
        });

        // 走査していないリプレイの勝敗をHiganRToolの印から足す。走査したリプレイは上で数えたのでStatsMarkMatches.Readが除いている
        // 印の試合にはsessionsの行がないのでsessionCountには足さない
        var markSet = includeMarks ? StatsMarkMatches.Read(db) : MarkMatchSet.Empty;
        if (markSet.Tally.Error is string markError)
            LogSource.Warn("統計", "HiganRToolの印を読めませんでした（印の試合は数えません）: " + markError);
        foreach (var m in markSet.Matches)
            matches[StatsSection.MatchHigan].Add(MarkRow(m, groupByName.GetValueOrDefault(m.Peer)));

        // どちらも他人のリプレイを含めて読む。画面の「他人のリプレイも含める」に合わせてStatsViewが絞り込む
        var bests = TH09.Record.SelfBests.Read(db.Path);

        var story = TH09.Record.StoryRecords.Read(db.Path);

        return new StatsPayload
        {
            Matches = matches,
            Stages = stageRows,
            Plays = plays,
            ScanBySession = bests.ScanBySession,
            ReplaySegments = bests.ReplaySegments,
            ReplayFinals = bests.ReplayFinals,
            StoryPlays = story.Plays,
            SessionCount = sessionCount,
            Skips = skips,
            MyName = myName,
            PlayerGroups = playerGroups,
            OwnNames = keepNames,
            DroppedNames = dropNames,
            NameUsed = nameUsed,
            NameConflict = nameConflict,
            OwnUnknownSideSkipped = ownUnknownSkipped,
            MarkTally = markSet.Tally,
        };
    }

    // 画面には「未集計」としか出ないので読めなかった理由をログに残す
    private static void LogUnreadable(string table, Exception ex)
        => LogSource.Warn("統計", table + "を読めませんでした（その値は未集計です）: " + LogSource.Describe(ex));

    /// <summary>HiganRToolの印から数えた試合を1行にする。</summary>
    /// <remarks>
    /// 時間は<c>replay_mark_rounds.frames</c>の合計。マッチの行で使う<c>rounds.duration_frames</c>と同じ数え方かは未確認。
    /// スコアは最後のラウンドの自分の側の<c>score_N</c>、残ライフは<c>life_N</c>（0〜10）。
    /// SP由来スコアとボスがいた時間は印にないので<c>null</c>。要約カードでは「未集計」に数える。
    /// </remarks>
    private static StatsMatchRow MarkRow(MarkMatch m, PlayerGroup? group)
    {
        var me = m.Side;
        var foe = me == 1 ? 2 : 1;
        long frames = 0;
        var wins = 0;
        var losses = 0;
        foreach (var x in m.Rounds)
        {
            frames += x.Frames ?? 0;
            if (x.Winner == me) wins++;
            else if (x.Winner == foe) losses++;
        }
        long? score = null;
        for (var i = m.Rounds.Count - 1; i >= 0; i--)
        {
            var v = me == 1 ? m.Rounds[i].Score1 : m.Rounds[i].Score2;
            if (v is long got) { score = got; break; }
        }
        return new StatsMatchRow
        {
            // マッチがないのでほかの行と重ならない負の番号を入れる
            SessionId = -m.ReplayId,
            MarkReplayId = m.ReplayId,
            Section = StatsSection.MatchHigan,
            WhenText = FormatWhen(m.At, m.HasTime),
            Difficulty = m.Difficulty,
            MyCharacter = me == 1 ? m.P1Character : m.P2Character,
            FoeCharacter = me == 1 ? m.P2Character : m.P1Character,
            OpponentName = group?.DisplayName ?? m.Peer,
            RawOpponentName = m.Peer,
            OpponentGroup = group?.PlayerId,
            Win = m.Win ? 1 : 0,
            Frames = frames == 0 ? null : frames,
            RoundWins = wins,
            RoundLosses = losses,
            Score = score,
            SpellPoints = null,
            BossFrames = null,
            IsOwn = m.IsOwn,
            MySide = me,
            IsProvisional = false,
            Rounds = MakeRounds(m.Rounds.Select(x => ((int?)x.No, x.Frames, (string?)null, x.Winner,
                                                      x.Life1, x.Life2)), me, null),
        };
    }

    /// <summary>1つの面をラウンドごとの行に分ける。</summary>
    /// <remarks>
    /// 終了スコア: 次のラウンドの<c>rounds.score_1_at_start</c>。面の最後のラウンドは<c>stages.score_at_end</c>
    /// 区間スコア: 終了スコアからそのラウンドの<c>score_1_at_start</c>を引いた値
    /// この分け方なら全ラウンドの区間スコアの合計が面で増えたスコアになる。
    /// <c>rounds.score_1_at_end</c>は使わない。勝負がついたtickの値でその後のアイテム回収などで入る点が抜けるため。
    /// </remarks>
    private static void BuildStageRows(List<StatsStageRow> into, long sid, string whenText,
                                       int? mode, int? difficulty, int? myChar, bool isOwn,
                                       StageRec st, Dictionary<long, List<RoundRec>> roundsByStage,
                                       Dictionary<long, long> bonus)
    {
        var a = st.ScoreAtStart;
        var b = st.ScoreAtEnd;
        // 面全体で増えたスコア。ラウンドの記録がない面にだけ使う
        long? seg = a is long s0 && b is long s1 && s1 - s0 > 0 ? s1 - s0 : null;
        long? cb = st.ClearBonusId is long id && bonus.TryGetValue(id, out var v) ? v : null;
        var srs = roundsByStage.TryGetValue(st.StageRecordId, out var list) ? list : [];

        // 一覧の「面のラウンド別」に出す全ラウンド。絞り込みで欠けないようにここで作って各行に渡す
        var allRounds = MakeRounds(srs.Select(x => (x.Number, x.Frames, x.Status, x.WinnerSide,
                                                   x.Life1AtEnd, x.Life2AtEnd)), 1, null);

        for (var i = 0; i < srs.Count; i++)
        {
            var x = srs[i];
            var last = i == srs.Count - 1;
            var start = x.Score1AtStart;
            var end = last ? b : srs[i + 1].Score1AtStart;
            // 1点も入らないラウンドもありうるのでsegと違って0も残す
            long? rseg = start is long p && end is long q ? q - p : null;
            into.Add(NewStageRow(sid, whenText, mode, difficulty, myChar, isOwn, st,
                                 rseg, x.Frames, end, x.Number, last ? cb : null,
                                 RoundStatus(x.Status), allRounds));
        }
        if (srs.Count == 0)
        {
            // ラウンドの記録がない面も1行にして残す。時間は分からない
            into.Add(NewStageRow(sid, whenText, mode, difficulty, myChar, isOwn, st,
                                 seg, null, b, null, cb, null, allRounds));
        }
    }

    private static StatsStageRow NewStageRow(long sid, string whenText,
                                             int? mode, int? difficulty, int? myChar, bool isOwn,
                                             StageRec st, long? segment, int? frames, long? reach,
                                             int? round, long? clearBonus, string? status,
                                             IReadOnlyList<StatsRound> allRounds)
        => new()
        {
            SessionId = sid,
            WhenText = whenText,
            Mode = mode,
            Difficulty = difficulty,
            MyCharacter = myChar,
            IsOwn = isOwn,
            Stage = st.Number,
            FoeCharacter = st.Opponent,
            Round = round,
            Frames = frames,
            Reach = reach,
            Segment = segment,
            ClearBonus = clearBonus,
            Status = status,
            AllRoundsOfStage = allRounds,
        };

    /// <summary>ラウンドを番号順に並べる。番号のないラウンドは末尾に置く。</summary>
    private static List<StatsRound> MakeRounds(
        IEnumerable<(int? Number, int? Frames, string? Status, int? Winner, int? Life1, int? Life2)> src,
        int selfSide, int? current)
    {
        var list = src.Select(x => new StatsRound(x.Number, x.Frames, RoundStatus(x.Status), x.Winner)
        {
            IsCurrent = current is int c && x.Number == c,
            // 色は1P / 2Pではなく自分が取ったかで分ける
            IsSelfWin = x.Winner == selfSide,
            IsFoeWin = x.Winner is 1 or 2 && x.Winner != selfSide,
            Life = selfSide == 1 ? x.Life1 : x.Life2,
        }).ToList();
        list.Sort((p, q) => Order(p.Number).CompareTo(Order(q.Number)));
        for (var i = 0; i < list.Count - 1; i++) list[i] = list[i] with { HasNext = true };
        return list;

        static long Order(int? v) => v ?? 1_000_000_000L;
    }

    /// <summary>ラウンドの終わり方。ふつうに終わったラウンドは<c>null</c>。</summary>
    private static string? RoundStatus(string? v) => v == RoundCompleted ? null : v;

    /// <summary>日時の文字列。時刻が分からなければ日付だけ。</summary>
    public static string FormatWhen(DateTime? at, bool hasTime)
        => at is DateTime t
            ? t.ToString(hasTime ? "yyyy/MM/dd HH:mm:ss" : "yyyy/MM/dd", CultureInfo.InvariantCulture)
            : "";

    /// <summary><c>sessions.started_at</c>を画面の形にする。日時として読めなければ元の文字列を返す。</summary>
    public static string FormatWhen(string? startedAt)
    {
        if (string.IsNullOrEmpty(startedAt)) return "";
        var dt = ReplayListQuery.ParseMtime(startedAt);
        return dt is DateTime t
            ? t.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture)
            : startedAt;
    }

    /// <summary><see cref="TH09.Rules.SessionSide.Bucket"/>の判定を画面の区分にする。</summary>
    public static StatsSection Bucket(int? gameMode, string? source, string? execType,
                                      int? p1Control, int? p2Control, bool higanMark)
        => TH09.Rules.SessionSide.Bucket(gameMode, source, execType, p1Control, p2Control, higanMark) switch
        {
            TH09.Rules.SessionBucket.Story => StatsSection.StoryExtra,
            TH09.Rules.SessionBucket.Net => StatsSection.MatchNet,
            TH09.Rules.SessionBucket.Higan => StatsSection.MatchHigan,
            TH09.Rules.SessionBucket.Cpu => StatsSection.MatchCpu,
            _ => StatsSection.MatchLocal,
        };

    /// <summary>自分の側（1か2）・自分のプレイか・側が仮の判定かを返す。側が決まらなければ<c>Side</c>は<c>null</c>。</summary>
    /// <remarks>判定の順は<see cref="TH09.Rules.SessionSide.Of"/>を参照。</remarks>
    public static (int? Side, bool IsOwn, bool Provisional) SelfSide(
        int? ownOverride, int? ownerSide, string? p1Name, string? p2Name, IReadOnlyList<string> names,
        long? replayId, int? p1Control, int? p2Control, int? seat, string? execType,
        bool ignoreCase = true, bool partial = true)
        => TH09.Rules.SessionSide.Of(ownOverride, ownerSide, p1Name, p2Name, names,
                                      replayId, p1Control, p2Control, seat, execType, ignoreCase, partial);

    /// <summary>プレイヤー名から分かる自分の側。どちらも自分の名前でなければ<c>null</c>。</summary>
    public static int? SideByName(string? p1Name, string? p2Name, IReadOnlyList<string> names,
                                  bool ignoreCase = true, bool partial = true)
        => TH09.Rules.SessionSide.SideByName(p1Name, p2Name, names, ignoreCase, partial);

    /// <summary>自分の名前を本体DBから集める。読めなければすべて空にして続ける。</summary>
    public static (List<(string Name, int Count)> Keep, List<(string Name, int Count)> Drop, string? MyName)
        OwnNames(AnalysisDb db)
    {
        ArgumentNullException.ThrowIfNull(db);
        TH09.Rules.OwnNames names;
        try
        {
            names = TH09.Record.OwnNameReader.OwnReplayNames(db.Path);
        }
        catch (Exception ex)
        {
            LogSource.Warn("統計", "自分の名前を読めませんでした（名前から自分のサイドを判定しません）: " + LogSource.Describe(ex));
            return ([], [], null);
        }
        return (names.Keep.Select(x => (x.Name, x.Count)).ToList(),
                names.Drop.Select(x => (x.Name, x.Count)).ToList(),
                names.MyName);
    }

    private static void Add<T>(Dictionary<long, List<T>> map, long key, T value)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = [];
        list.Add(value);
    }

    // 絞り込みとドリルダウン

    /// <summary>その段では絞り込まないことを表すパンくずの鍵。全組み合わせ表のマスを押すと選んでいない途中の段に入る。</summary>
    public const string AnyKey = "*";

    /// <summary>行を軸で分けるときの鍵。番号が分からなければ文字列の<c>null</c>になる。</summary>
    public static string AxisKey(StatsAxis axis, StatsMatchRow row) => axis switch
    {
        StatsAxis.Difficulty => Key(row.Difficulty),
        StatsAxis.OpponentName => row.OpponentGroup is null ? row.OpponentName : GroupKeyMark + row.OpponentName,
        StatsAxis.MyCharacter => Key(row.MyCharacter),
        StatsAxis.FoeCharacter => Key(row.FoeCharacter),
        _ => throw new InvalidOperationException("Matchに" + axis + "の軸は無い"),
    };

    /// <inheritdoc cref="AxisKey(StatsAxis, StatsMatchRow)"/>
    public static string AxisKey(StatsAxis axis, StatsStageRow row) => axis switch
    {
        StatsAxis.ModeDifficulty => Key(row.Mode) + "," + Key(row.Difficulty),
        StatsAxis.MyCharacter => Key(row.MyCharacter),
        StatsAxis.Stage => Key(row.Stage),
        StatsAxis.FoeCharacter => Key(row.FoeCharacter),
        _ => throw new InvalidOperationException("Storyに" + axis + "の軸は無い"),
    };

    /// <inheritdoc cref="AxisKey(StatsAxis, StatsMatchRow)"/>
    public static string AxisKey(StatsAxis axis, StatsPlayRow row) => axis switch
    {
        StatsAxis.ModeDifficulty => Key(row.Mode) + "," + Key(row.Difficulty),
        StatsAxis.MyCharacter => Key(row.MyCharacter),
        _ => throw new InvalidOperationException("プレイ単位に" + axis + "の軸は無い"),
    };

    /// <summary>まとめた相手の鍵の先頭に付ける文字。表示名と同じ元の名前の相手が後から記録に増えても別の行にするため。</summary>
    private const char GroupKeyMark = '\u0001';

    private static string NameOfKey(string key) => key.Length > 0 && key[0] == GroupKeyMark ? key[1..] : key;

    private static string Key(int? v) => v is int i ? i.ToString(CultureInfo.InvariantCulture) : "null";

    /// <summary>鍵を画面に出す名前にする。</summary>
    public static string AxisLabel(StatsAxis axis, string key) => axis switch
    {
        StatsAxis.ModeDifficulty => ModeDifficultyLabel(key),
        StatsAxis.Difficulty => StatsLabels.Difficulty(ParseKey(key)),
        StatsAxis.OpponentName => StatsLabels.OpponentName(NameOfKey(key)),
        StatsAxis.MyCharacter or StatsAxis.FoeCharacter => StatsLabels.Character(ParseKey(key)),
        StatsAxis.Stage => StatsLabels.Stage(ParseKey(key)),
        _ => key,
    };

    private static string ModeDifficultyLabel(string key)
    {
        var parts = key.Split(',');
        return StatsLabels.ModeDifficulty(parts.Length > 0 ? ParseKey(parts[0]) : null,
                                          parts.Length > 1 ? ParseKey(parts[1]) : null);
    }

    private static int? ParseKey(string key)
        => int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>パンくずで選んだ値と同じ行だけを残す。<see cref="AnyKey"/>の段では絞り込まない。</summary>
    public static List<T> ApplyPath<T>(IEnumerable<T> rows, StatsLevel[] levels,
                                       IReadOnlyList<string> path, Func<StatsAxis, T, string> keyOf)
    {
        var outRows = rows.ToList();
        for (var i = 0; i < path.Count && i < levels.Length; i++)
        {
            if (path[i] == AnyKey) continue;
            var axis = levels[i].Axis;
            var want = path[i];
            outRows = outRows.Where(r => keyOf(axis, r) == want).ToList();
        }
        return outRows;
    }

    // 全組み合わせ表

    public const string MatrixTitle = "全組み合わせ（縦＝自キャラ / 横＝相手キャラ、マスは「勝 / n」）";

    // 対CPUのマスの濃さ。勝ったことがあるかだけを表すので1種類しかない
    private const double CpuTintAlpha = 0.300;

    /// <summary>全組み合わせ表を作る。出せないときは<c>null</c>。</summary>
    /// <remarks>
    /// 次の3つがそろったときだけ出せる。
    /// 1. 対戦の区分である。Story / Extraの行はラウンド単位で勝敗がない
    /// 2. 自キャラも相手キャラもまだ選んでいない。どちらかを選ぶと1行か1列だけの表になる
    /// 3. 絞り込んだ行が1件以上ある
    /// 行と列に出すのはキャラの絞り込みで選んだキャラだけ。まだ対戦していない組が分かるように、対戦のない組のマスも残す。
    /// </remarks>
    public static StatsMatrix? BuildMatrix(StatsSection section, IReadOnlyList<StatsMatchRow> rows,
                                           StatsLevel[] levels, IReadOnlyList<string> path,
                                           StatsCharFilter filter)
    {
        if (!StatsSections.IsMatch(section)) return null;
        if (path.Count >= levels.Length - 1) return null;
        if (rows.Count == 0) return null;

        var chars = ReplayLabels.Characters;
        // 縦と横は同じ順にする。違うと同じキャラどうしのマスが対角線に並ばない
        int[] meAxis = [.. ReplayLabels.DisplayOrder.Where(filter.Self.Contains)];
        int[] foAxis = [.. ReplayLabels.DisplayOrder.Where(filter.Foe.Contains)];
        var agg = new Dictionary<(int Me, int Fo), (int N, int W, int L)>();
        var outside = 0;
        foreach (var r in rows)
        {
            // キャラが分からない行はどのマスにも入らない。件数を凡例に出す
            if (r.MyCharacter is not int me || r.FoeCharacter is not int fo
                || me < 0 || me >= chars.Length || fo < 0 || fo >= chars.Length)
            {
                outside++;
                continue;
            }
            agg.TryGetValue((me, fo), out var v);
            agg[(me, fo)] = (v.N + 1, v.W + (r.Win == 1 ? 1 : 0), v.L + (r.Win == 0 ? 1 : 0));
        }

        var head = new List<StatsMatrixCell>
        {
            // 左上の角。絞り込む値がないので押せない
            NewCell("", StatsMatrixLayout.HeaderWidth, "", header: true, rowHeader: true,
                    self: false, StatsMatrixTint.None, 0, null),
        };
        foreach (var fo in foAxis)
            head.Add(NewCell(chars[fo], StatsMatrixLayout.CellWidth,
                             L.T("相手キャラ {0}", chars[fo]), header: true, rowHeader: false,
                             self: false, StatsMatrixTint.None, 0, PickPath(levels, path, null, fo)));

        var grid = new List<StatsMatrixRow> { new(head, IsHeaderRow: true) };
        foreach (var me in meAxis)
        {
            var line = new List<StatsMatrixCell>
            {
                NewCell(chars[me], StatsMatrixLayout.HeaderWidth,
                        L.T("自キャラ {0}", chars[me]), header: true, rowHeader: true,
                        self: false, StatsMatrixTint.None, 0, PickPath(levels, path, me, null)),
            };
            foreach (var fo in foAxis)
            {
                var pair = chars[me] + " → " + chars[fo];
                var pick = PickPath(levels, path, me, fo);
                if (!agg.TryGetValue((me, fo), out var c))
                {
                    // 0勝と区別できるように数字ではなく「—」を出す
                    line.Add(NewCell(StatsFormat.Missing, StatsMatrixLayout.CellWidth,
                                     L.T("{0}（未対戦）", pair),
                                     header: false, rowHeader: false, self: me == fo,
                                     StatsMatrixTint.None, 0, pick));
                    continue;
                }
                var (tint, alpha) = CellColor(section, c.W, c.L);
                line.Add(NewCell(
                    c.W.ToString(CultureInfo.InvariantCulture) + "/"
                        + c.N.ToString(CultureInfo.InvariantCulture),
                    StatsMatrixLayout.CellWidth,
                    L.T("{0}  {1}勝{2}敗 / n={3}  勝率{4}", pair, c.W, c.L, c.N,
                        StatsFormat.Percent(c.W, c.W + c.L)),
                    header: false, rowHeader: false, self: me == fo, tint, alpha, pick,
                    noWin: section == StatsSection.MatchCpu && c.W == 0));
            }
            grid.Add(new StatsMatrixRow(line, IsHeaderRow: false));
        }

        var legend = new List<string> { L.T("—＝未対戦") };
        legend.Add(section == StatsSection.MatchCpu
            ? L.T("色＝一度でも勝利した組み合わせ、枠＝対戦したが勝利のない組み合わせ")
            : L.T("色＝勝率（青が濃いほど勝ち越し / 橙が濃いほど負け越し / 50%付近は無色）"));
        if (section != StatsSection.MatchCpu) legend.Add(L.T("勝敗の付いた対戦がないマスは無色"));
        legend.Add(L.T("行の見出し＝自キャラ、列の見出し＝相手キャラ、マス＝両方で絞り込みます。"));
        if (outside > 0)
            legend.Add(L.T("キャラ不明の{0}件は、どのマスにも含まれていません。", outside));

        return new StatsMatrix
        {
            Rows = grid,
            Title = L.T(MatrixTitle),
            Legend = legend,
            SourceCount = rows.Count,
            OutsideCount = outside,
        };
    }

    private static StatsMatrixCell NewCell(string text, double width, string tip, bool header,
                                           bool rowHeader, bool self, StatsMatrixTint tint,
                                           double alpha, IReadOnlyList<string>? pick, bool noWin = false)
        => new()
        {
            Text = text,
            Width = width,
            Tip = tip,
            IsHeader = header,
            IsRowHeader = rowHeader,
            IsSelf = self,
            Tint = tint,
            Alpha = alpha,
            Pick = pick,
            IsNoWin = noWin,
        };

    /// <summary>マスの色と濃さ。</summary>
    /// <remarks>
    /// 対CPU: 一度でも勝った組を青にする。勝っていない組は無色で未対戦と区別するために枠を付ける
    /// 対人: 勝率が50%より高いほど濃い青、低いほど濃い橙にする。50%付近はほぼ無色
    /// どちらも勝敗の付いた対戦がなければ無色。
    /// </remarks>
    private static (StatsMatrixTint Tint, double Alpha) CellColor(StatsSection section, int w, int l)
    {
        var d = w + l;
        if (d == 0) return (StatsMatrixTint.None, 0);
        if (section == StatsSection.MatchCpu)
            return w > 0 ? (StatsMatrixTint.P1, CpuTintAlpha) : (StatsMatrixTint.None, 0);
        var r = (double)w / d;
        return (r >= 0.5 ? StatsMatrixTint.P1 : StatsMatrixTint.P2,
                0.05 + 0.33 * Math.Abs(r - 0.5) * 2);
    }

    /// <summary>マスを押した後のパンくずを作る。自キャラも相手キャラも指定しなければ<c>null</c>（押せないマス）。</summary>
    /// <remarks>途中の段は選んであればその値を残し、選んでいなければ<see cref="AnyKey"/>にする。</remarks>
    public static List<string>? PickPath(StatsLevel[] levels, IReadOnlyList<string> path,
                                         int? me, int? fo)
    {
        var last = -1;
        for (var i = 0; i < levels.Length; i++)
            if (Want(levels[i].Axis) is not null) last = i;
        if (last < 0) return null;

        var p = new List<string>();
        for (var i = 0; i <= last; i++)
        {
            var v = Want(levels[i].Axis);
            p.Add(v is int x ? x.ToString(CultureInfo.InvariantCulture)
                             : i < path.Count ? path[i] : AnyKey);
        }
        return p;

        int? Want(StatsAxis axis) => axis switch
        {
            StatsAxis.MyCharacter => me,
            StatsAxis.FoeCharacter => fo,
            _ => null,
        };
    }

    /// <summary>対戦の行を軸の値ごとに分けて集計する。</summary>
    /// <param name="cols">集計列。見出しと同じ配列を渡す。</param>
    /// <param name="lead">左の列。見出しと同じ配列を渡す。</param>
    public static List<StatsGroup> GroupMatches(IReadOnlyList<StatsMatchRow> rows, StatsAxis axis,
                                                StatsAggColumn[] cols, StatsGroupColumn[] lead)
    {
        var groups = new List<StatsGroup>();
        foreach (var g in rows.GroupBy(r => AxisKey(axis, r), StringComparer.Ordinal))
        {
            var list = g.ToList();
            var g2 = new StatsGroup(
                g.Key, AxisLabel(axis, g.Key), list.Count,
                list.Select(r => r.SessionId).Distinct().Count(),
                list.Count(r => r.Win == 1), list.Count(r => r.Win == 0),
                list.Sum(r => (long)r.RoundWins), list.Sum(r => (long)r.RoundLosses))
            {
                Cells = StatsAggColumns.Cells(cols, MatchValues(list)),
            };
            if (axis == StatsAxis.OpponentName)
                g2 = g2 with
                {
                    OpponentName = list[0].OpponentName,
                    PlayerId = list[0].OpponentGroup,
                    NameTip = list[0].OpponentGroup is null ? null : NameBreakdown(list),
                };
            groups.Add(g2);
        }
        Sort(groups, axis);
        ApplyCushion(groups, lead);
        return groups;
    }

    /// <summary>まとめた相手の行に出す、元の名前ごとの件数。件数の多い順。</summary>
    private static string NameBreakdown(List<StatsMatchRow> rows)
        => string.Join("\n", rows.GroupBy(r => r.RawOpponentName, StringComparer.Ordinal)
                                 .OrderByDescending(g => g.Count())
                                 .ThenBy(g => g.Key, StringComparer.Ordinal)
                                 .Select(g => L.T("{0}：{1}件", g.Key, g.Count())));

    /// <summary>Story / Extraの行を軸の値ごとに分けて集計する。</summary>
    /// <param name="rows">ラウンドごとの行。</param>
    /// <param name="cols">集計列。見出しと同じ配列を渡す。</param>
    /// <param name="lead">左の列。見出しと同じ配列を渡す。</param>
    /// <param name="plays">プレイ単位で集計する段ではプレイの行、面ごとに分ける段からは<c>null</c>。</param>
    /// <param name="withSub">面の行の下に相手キャラとラウンドごとの内訳を付けるか。</param>
    /// <remarks>行の件数はいつもラウンドの数。プレイ単位で集計する段では集計した値の件数と違うのでマスごとに件数を持つ。</remarks>
    public static List<StatsGroup> GroupStages(IReadOnlyList<StatsStageRow> rows, StatsAxis axis,
                                               StatsAggColumn[] cols, StatsGroupColumn[] lead,
                                               IReadOnlyList<StatsPlayRow>? plays,
                                               bool withSub = false)
    {
        var playsByKey = plays?.GroupBy(r => AxisKey(axis, r), StringComparer.Ordinal)
                               .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var groups = new List<StatsGroup>();
        foreach (var g in rows.GroupBy(r => AxisKey(axis, r), StringComparer.Ordinal))
        {
            var list = g.ToList();
            var ps = playsByKey is null ? null
                   : playsByKey.TryGetValue(g.Key, out var v) ? v : [];
            var values = ps is null ? StageValues(list) : PlayValues(ps);
            // ラウンドの行から数えると相手キャラの絞り込みでラウンドが全部なくなったプレイが抜ける。プレイ数は相手キャラで絞り込まないのでプレイの行から数える
            var playCount = ps?.Count ?? list.Select(r => r.SessionId).Distinct().Count();
            var g2 = new StatsGroup(g.Key, AxisLabel(axis, g.Key), list.Count,
                                    playCount, 0, 0, 0, 0)
            {
                Cells = StatsAggColumns.Cells(cols, values),
                Subs = withSub ? SubGroups(list, g.Key, cols, lead) : [],
            };
            groups.Add(g2);
        }
        Sort(groups, axis);
        ApplyCushion(groups, lead);
        return groups;
    }

    /// <summary>面の行の下に出す内訳。相手キャラとラウンドの組ごとに1行で件数の多い順。</summary>
    /// <remarks>行を押すと面と相手キャラの2段をまとめて選ぶ。</remarks>
    private static List<StatsGroup> SubGroups(List<StatsStageRow> rows, string stageKey,
                                              StatsAggColumn[] cols, StatsGroupColumn[] lead)
    {
        var subs = new List<StatsGroup>();
        foreach (var g in rows.GroupBy(
                     r => AxisKey(StatsAxis.FoeCharacter, r) + "/" + RoundKey(r),
                     StringComparer.Ordinal))
        {
            var list = g.ToList();
            var label = SubIndent
                + AxisLabel(StatsAxis.FoeCharacter, AxisKey(StatsAxis.FoeCharacter, list[0]))
                + "/" + StatsLabels.Round(list[0].Round);
            var sub = new StatsGroup(g.Key, label, list.Count,
                                     list.Select(r => r.SessionId).Distinct().Count(), 0, 0, 0, 0)
            {
                Cells = StatsAggColumns.Cells(cols, StageValues(list)),
                IsSub = true,
                Steps = [stageKey, AxisKey(StatsAxis.FoeCharacter, list[0])],
            };
            subs.Add(sub);
        }
        // 同じ件数なら先に出てきた順にする。List.Sortは順を保たないのでOrderByDescendingを使う
        subs = [.. subs.OrderByDescending(s2 => s2.Count)];
        for (var i = 0; i < subs.Count; i++)
            subs[i] = subs[i] with { Lead = StatsGroupColumns.Cells(lead, subs[i].Text) };
        return subs;
    }

    /// <summary>内訳の行の字下げ。全角の空白1つ。</summary>
    public const string SubIndent = "　";

    private static string RoundKey(StatsStageRow r)
        => r.Round?.ToString(CultureInfo.InvariantCulture) ?? "null";

    // 集計する値を種類ごとに集める。記録がない値（null）はAddが捨てるので平均に0として混ざらない
    private static StatsAggValues MatchValues(IReadOnlyList<StatsMatchRow> rows)
    {
        var v = new StatsAggValues();
        foreach (var r in rows)
        {
            v.Add(StatsAggValue.Score, r.Score);
            v.Add(StatsAggValue.Frames, r.Frames);
            // ラウンドごとの時間。進行中のラウンドは時間がないので入らない
            foreach (var x in r.Rounds)
            {
                v.Add(StatsAggValue.RoundFrames, x.Frames);
                v.Add(StatsAggValue.Life, x.Life);
            }
            // Matchには残機がない
        }
        return v;
    }

    private static StatsAggValues PlayValues(IReadOnlyList<StatsPlayRow> rows)
    {
        var v = new StatsAggValues();
        foreach (var r in rows)
        {
            v.Add(StatsAggValue.Lives, r.Lives);
            v.Add(StatsAggValue.Score, r.Score);
            v.Add(StatsAggValue.Frames, r.Frames);
        }
        return v;
    }

    private static StatsAggValues StageValues(IReadOnlyList<StatsStageRow> rows)
    {
        var v = new StatsAggValues();
        foreach (var r in rows)
        {
            v.Add(StatsAggValue.Reach, r.Reach);
            v.Add(StatsAggValue.ClearBonus, r.ClearBonus);
            v.Add(StatsAggValue.ReachExBonus, r.ReachExBonus);
            // 2枚目の表（区間スコア）で使う値
            v.Add(StatsAggValue.Segment, r.Segment);
            v.Add(StatsAggValue.SegmentExBonus, r.SegmentExBonus);
            v.Add(StatsAggValue.Frames, r.Frames);
        }
        return v;
    }

    // キャラ・面・難易度・モードは値の順に並べる。件数の順だと段を移るたびに行の位置が変わって比べにくい。相手プレイヤーは件数の多い順
    private static void Sort(List<StatsGroup> groups, StatsAxis axis)
    {
        var byChar = axis is StatsAxis.MyCharacter or StatsAxis.FoeCharacter;
        var byValue = byChar || axis is StatsAxis.Stage or StatsAxis.Difficulty
                                    or StatsAxis.ModeDifficulty;
        groups.Sort((a, b) => byValue
            ? Order(a.Key).CompareTo(Order(b.Key))
            : b.Count != a.Count ? b.Count.CompareTo(a.Count)
                                 : string.CompareOrdinal(NameOfKey(a.Key), NameOfKey(b.Key)));

        long Order(string key)
            => byChar ? CharOrder(key) : KeyOrder(key);

        // キャラIDの順ではなく画面用の順。知らないキャラは末尾
        static long CharOrder(string key)
            => int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
               && ReplayLabels.DisplayRank(id) is int rank ? rank : 999;

        // 「モード,難易度」の鍵はモードを1000倍して難易度を足した数にする。数でない部分は999とみなして後ろに置く
        static long KeyOrder(string key)
        {
            var head = key.Split(',');
            long v = 0;
            for (var i = 0; i < head.Length; i++)
                v = v * 1000 + (int.TryParse(head[i], NumberStyles.Integer, CultureInfo.InvariantCulture,
                                             out var n) ? n : 999);
            return v;
        }
    }

    /// <summary>個別の一覧を既定の順に並べる。日時の新しい順で同じ日時の行は読んだ順の逆になる。</summary>
    /// <remarks>Story / Extraでは同じプレイのラウンドがすべて同じ日時になる。出力の期待値もこの順なので変えると検査が落ちる。</remarks>
    public static List<IStatsLeafRow> SortLeaf(List<IStatsLeafRow> rows, StatsLeafColumn[] cols)
    {
        StatsSort.Leaf(rows, DefaultLeafSort, descending: true, cols);
        return rows;
    }

    /// <summary>個別の一覧を最初に並べる列。</summary>
    public const StatsLeafField DefaultLeafSort = StatsLeafField.When;

    // 要約カード

    /// <summary>自分の側が仮の判定のマッチの数を出すカードの鍵。1件以上あるときだけカードを出す。</summary>
    /// <remarks>設定画面の一覧にはいつも出すので<see cref="StatsCardLayout.NaturalOf"/>もこの鍵を使う。</remarks>
    public const string ProvisionalCardKey = "うち仮確定（自分のサイドが未確定）";

    /// <summary>鍵（<see cref="StatsCard.Key"/>）と画面の名前が違う要約カード。鍵 → （画面の日本語, 英語の文脈）。</summary>
    /// <remarks>
    /// 鍵は設定ファイルの<c>stats_column_order</c>と<c>stats_hidden_columns</c>に保存されている。画面の名前を変えるときも鍵は変えない。
    /// 文脈は同じ日本語の列の見出しと違う英語にするカードにだけ付ける。
    /// </remarks>
    public static readonly IReadOnlyDictionary<string, (string Ja, string? Ctx)> CardNames = new Dictionary<string, (string Ja, string? Ctx)>
    {
        ["ラウンドの記録n"] = ("ラウンド記録n", null),
        [StatsLeafColumns.ReachName + "の最高（＝その地点での自己ベスト）"] = ("終了スコア最高（＝その地点での自己ベスト）", null),
        [StatsLeafColumns.ReachName + "の平均"] = ("終了スコア平均", null),
        [StatsLeafColumns.ReachName + "の最低"] = ("終了スコア最低", null),
        ["ラウンドの最長時間"] = ("ラウンド最長時間", StageCardContext),
        ["ラウンドの平均時間"] = ("ラウンド平均時間", StageCardContext),
        ["ラウンドの最短時間"] = ("ラウンド最短時間", StageCardContext),
        ["区間スコアの合計"] = ("区間スコア合計", null),
        ["うちクリアボーナスの合計"] = ("うちクリアボーナス合計", null),
        ["自サイドにボスが居た時間（平均）"] = ("自サイドボス時間（平均）", null),
        [ProvisionalCardKey] = ("うち仮確定（自サイド未確定）", null),
    };

    /// <summary>要約カードの鍵を画面の日本語にする。英語の表の鍵もこの日本語。</summary>
    public static string CardJa(string key) => CardNames.TryGetValue(key, out var card) ? card.Ja : key;

    /// <summary>面の時間のカード3枚に付ける英語の文脈。対戦の「ラウンド最長時間」などと別の英語にする。</summary>
    public const string StageCardContext = "stage-card";

    /// <summary>対戦の要約カード。左から回数と勝敗・時間・スコア・参考の4群。</summary>
    /// <remarks>利用者が位置で覚えているのでカードの順を変えない。</remarks>
    /// <param name="longestRoundSource">「ラウンド最長時間」の出典の文。空なら出さない。</param>
    public static List<StatsCardGroup> MatchCards(IReadOnlyList<StatsMatchRow> rows,
                                                  string longestRoundSource = "")
    {
        var w = rows.Count(r => r.Win == 1);
        var l = rows.Count(r => r.Win == 0);
        var unknown = rows.Count - w - l;
        long rw = rows.Sum(r => (long)r.RoundWins), rl = rows.Sum(r => (long)r.RoundLosses);
        var fs = rows.Where(r => r.Frames is not null).Select(r => (double)r.Frames!.Value).ToList();
        var rfs = rows.SelectMany(r => r.Rounds).Where(x => x.Frames is not null)
                      .Select(x => (double)x.Frames!.Value).ToList();
        var sc = rows.Where(r => r.Score is not null).Select(r => r.Score!.Value).ToList();
        // 未集計のマッチを0点として平均に混ぜない
        var spOk = rows.Where(r => r.SpellPoints is not null).Select(r => (double)r.SpellPoints!.Value).ToList();
        var bpOk = rows.Where(r => r.BossFrames is not null).Select(r => (double)r.BossFrames!.Value).ToList();
        var provisional = rows.Count(r => r.IsProvisional);

        var groups = new List<StatsCardGroup>
        {
            new([
                new StatsCard("対戦回数", StatsFormat.Number(rows.Count), unknown > 0 ? L.T("勝敗不明{0}", unknown) : ""),
                new StatsCard("勝 / 負", w + " / " + l, ""),
                new StatsCard("勝率（マッチ）", StatsFormat.Percent(w, w + l), ""),
                new StatsCard("勝率（ラウンド）", StatsFormat.Percent(rw, rw + rl), rw + " / " + (rw + rl)),
            ]),
            new([
                new StatsCard("平均マッチ時間", StatsFormat.AverageFrames(Avg(fs)), "n=" + fs.Count),
                new StatsCard("ラウンド最長時間", StatsFormat.AverageFrames(Max(rfs)), "n=" + rfs.Count)
                    { Source = longestRoundSource },
                new StatsCard("ラウンド平均時間", StatsFormat.AverageFrames(Avg(rfs)), ""),
                new StatsCard("ラウンド最短時間", StatsFormat.AverageFrames(Min(rfs)), ""),
            ]),
            new([
                new StatsCard("最高スコア", StatsFormat.Number(sc.Count > 0 ? sc.Max() : null), "n=" + sc.Count),
            ]),
        };
        var reference = new List<StatsCard>
        {
            new("SP由来スコア（1対戦平均）", StatsFormat.RoundedNumber(Avg(spOk)),
                rows.Count - spOk.Count > 0 ? L.T("未集計{0}", rows.Count - spOk.Count) : ""),
            new("自サイドにボスが居た時間（平均）", StatsFormat.AverageFrames(Avg(bpOk)),
                rows.Count - bpOk.Count > 0 ? L.T("未集計{0}", rows.Count - bpOk.Count) : ""),
        };
        // 仮の判定のマッチも集計に入っているので件数を知らせる
        if (provisional > 0)
            reference.Add(new StatsCard(ProvisionalCardKey, StatsFormat.Number(provisional), L.T("1Pと仮定")));
        groups.Add(new StatsCardGroup(reference));
        return groups;
    }

    /// <summary>Story / Extraのプレイ単位の要約カード。</summary>
    /// <param name="finalScoreSource">「最高最終スコア」の出典の文。空なら出さない。</param>
    public static List<StatsCardGroup> StoryPlayCards(IReadOnlyList<StatsPlayRow> rows,
                                                      string finalScoreSource = "")
    {
        var sc = rows.Where(r => r.Score is not null).Select(r => (double)r.Score!.Value).ToList();
        var fs = rows.Where(r => r.Frames is not null).Select(r => (double)r.Frames!.Value).ToList();
        var lv = rows.Where(r => r.Lives is not null).Select(r => r.Lives!.Value).ToList();
        var spOk = rows.Where(r => r.SpellPoints is not null).Select(r => (double)r.SpellPoints!.Value).ToList();

        // 内訳表と同じく最高・平均・最低の群に分ける
        return
        [
            new([new StatsCard("プレイ回数", StatsFormat.Number(rows.Count), "")]),
            new([
                new StatsCard("最高残機", StatsFormat.Lives(Max(lv)), "n=" + lv.Count),
                new StatsCard("最高最終スコア", StatsFormat.RoundedNumber(Max(sc)), "n=" + sc.Count)
                    { Source = finalScoreSource },
                new StatsCard("最長プレイ時間", StatsFormat.AverageFrames(Max(fs)), "n=" + fs.Count),
            ]),
            new([
                new StatsCard("平均残機", StatsFormat.AverageLives(Avg(lv)), ""),
                new StatsCard("平均最終スコア", StatsFormat.RoundedNumber(Avg(sc)), ""),
                new StatsCard("平均プレイ時間", StatsFormat.AverageFrames(Avg(fs)), ""),
            ]),
            new([
                new StatsCard("最低残機", StatsFormat.Lives(Min(lv)), ""),
                new StatsCard("最低最終スコア", StatsFormat.RoundedNumber(Min(sc)), ""),
                new StatsCard("最短プレイ時間", StatsFormat.AverageFrames(Min(fs)), ""),
            ]),
            new([
                new StatsCard("SP由来スコア（1プレイ平均）", StatsFormat.RoundedNumber(Avg(spOk)),
                              rows.Count - spOk.Count > 0 ? L.T("未集計{0}", rows.Count - spOk.Count) : ""),
            ]),
        ];
    }

    /// <summary>Story / Extraのラウンド単位の要約カード。面ごとに分ける段から使う。</summary>
    /// <param name="reachSource">終了スコアの最高のカードに付ける出典の文。空なら出さない。</param>
    public static List<StatsCardGroup> StoryStageCards(IReadOnlyList<StatsStageRow> rows,
                                                       string reachSource = "")
    {
        var rs = rows.Where(r => r.Reach is not null).Select(r => (double)r.Reach!.Value).ToList();
        var sc = rows.Where(r => r.Segment is not null).Select(r => r.Segment!.Value).ToList();
        var fs = rows.Where(r => r.Frames is not null).Select(r => (double)r.Frames!.Value).ToList();
        var cb = rows.Where(r => r.ClearBonus is not null).Select(r => r.ClearBonus!.Value).ToList();
        // 下限を使うのは最短時間だけ。ほかのカードは全件から求める
        var fast = Min(fs.Where(v => v >= MinStageFrames).ToList());
        var name = StatsLeafColumns.ReachName;

        return
        [
            new([new StatsCard("ラウンドの記録n", StatsFormat.Number(rows.Count),
                               L.T("プレイ{0}", rows.Select(r => r.SessionId).Distinct().Count()))]),
            new([
                new StatsCard(name + "の最高（＝その地点での自己ベスト）", StatsFormat.RoundedNumber(Max(rs)),
                              "n=" + rs.Count) { Source = reachSource },
                new StatsCard(name + "の平均", StatsFormat.RoundedNumber(Avg(rs)), ""),
                new StatsCard(name + "の最低", StatsFormat.RoundedNumber(Min(rs)), ""),
            ]),
            new([
                new StatsCard("ラウンドの最長時間", StatsFormat.AverageFrames(Max(fs)), "n=" + fs.Count),
                new StatsCard("ラウンドの平均時間", StatsFormat.AverageFrames(Avg(fs)), ""),
                new StatsCard("ラウンドの最短時間", StatsFormat.AverageFrames(fast),
                              L.T("≥{0}fのみ", MinStageFrames)),
            ]),
            new([
                new StatsCard("区間スコアの合計", sc.Count > 0 ? StatsFormat.Number(sc.Sum()) : StatsFormat.Missing,
                              "n=" + sc.Count),
                // クリアボーナスは面をクリアしたラウンドにしかないので件数は区間スコアと同じとは限らない
                new StatsCard("うちクリアボーナスの合計",
                              cb.Count > 0 ? StatsFormat.Number(cb.Sum()) : StatsFormat.Missing,
                              "n=" + cb.Count),
            ]),
        ];
    }

    /// <summary>件数の列の背景の濃さを決めて左の列のマスを作る。</summary>
    /// <remarks>濃さは表の中で最も多い件数との比で決まるのですべての行がそろってから呼ぶ。</remarks>
    private static void ApplyCushion(List<StatsGroup> groups, StatsGroupColumn[] lead)
    {
        var max = 0;
        foreach (var g in groups) max = Math.Max(max, g.Count);
        for (var i = 0; i < groups.Count; i++)
        {
            var a = StatsCushion.Alpha(groups[i].Count, max);
            groups[i] = groups[i] with
            {
                Cushion = a,
                Lead = StatsGroupColumns.Cells(lead, groups[i].Text, a),
            };
        }
    }

    private static double? Avg(IReadOnlyList<double> xs)
        => xs.Count == 0 ? null : xs.Sum() / xs.Count;

    private static double? Max(IReadOnlyList<double> xs) => xs.Count == 0 ? null : xs.Max();

    private static double? Min(IReadOnlyList<double> xs) => xs.Count == 0 ? null : xs.Min();
}

/// <summary>「この画面の数字について」に出す件数の文。</summary>
/// <remarks>出力（<see cref="StatsLeafDump"/>）でも使い、期待値の<c>golden/stats_leaf_synth.json</c>と1文字ずつ比べる。数の書式は<see cref="Sessions"/>が3桁区切りなしで<see cref="Counts"/>がありだが、そろえると検査が落ちる。</remarks>
internal static class StatsNotes
{
    /// <summary>読んだ件数の文。</summary>
    /// <remarks>区分の順は画面のボタン（<see cref="ModeDisplay.Sections"/>）と違う。期待値の文に合わせてある。</remarks>
    public static string Sessions(StatsPayload p)
    {
        static string N(int v) => v.ToString(CultureInfo.InvariantCulture);
        // 印から数えた試合は「マッチN本」に入っていないので何件あるかを書く。印がなければ期待値の文と同じになるように何も足さない
        var fromMarks = p.MarkTally.Counted > 0 ? L.T("（うち印から{0}）", N(p.MarkTally.Counted)) : "";
        return L.T("マッチ{0}本 / Adonis対戦{1} ・ HiganRTool対戦{2}{3} ・ Story/Extra {4} ・ 対CPU {5} ・ ローカル対人{6}",
                   N(p.SessionCount), N(p.MatchRows(StatsSection.MatchNet).Count),
                   N(p.MatchRows(StatsSection.MatchHigan).Count), fromMarks,
                   N(p.Plays.Count), N(p.MatchRows(StatsSection.MatchCpu).Count),
                   N(p.MatchRows(StatsSection.MatchLocal).Count));
    }

    /// <summary>集計から外した件数と名前から自分の側が分かった件数の文。</summary>
    public static string Counts(StatsPayload p)
    {
        static string N(int v) => v.ToString("N0", CultureInfo.InvariantCulture);
        var total = p.Skips.Values.Sum();
        var parts = StatsSections.All.Where(s => p.Skips[s] > 0)
            .Select(s => StatsSections.Display(s) + " "
                         + p.Skips[s].ToString(CultureInfo.InvariantCulture));
        return L.T("自分のサイドを特定できず集計から除外した記録{0}件", N(total))
             + (total > 0 ? L.T("（内訳: {0}）", string.Join(" / ", parts)) : "")
             + L.T(" ／ 名前で自分のサイドを判定した{0}件・そのうち記録済みの自分のサイドと不一致{1}件",
                   N(p.NameUsed), N(p.NameConflict))
             + (p.OwnUnknownSideSkipped > 0
                 ? L.T(" ／ 自分のものだがサイドを特定できず除外した{0}件（上の除外した記録の内数）",
                       N(p.OwnUnknownSideSkipped))
                 : "");
    }
}

/// <summary>自キャラと相手キャラの絞り込み。</summary>
/// <remarks>
/// キャラが分からない行の扱いが違う。
/// 自キャラが分からない行: すべてのキャラを選んでいても除く
/// 相手キャラが分からない行: 残す。最終面の相手は記録できないことがあり、除くと件数が減ったことに気づけないため
/// </remarks>
internal sealed class StatsCharFilter
{
    public static int CharacterCount => ReplayLabels.Characters.Length;

    /// <summary>すべてのキャラを選んだ状態。画面を開いた直後はこの状態。</summary>
    public static StatsCharFilter All { get; } = new(AllIds(), AllIds());

    private static HashSet<int> AllIds() => [.. Enumerable.Range(0, CharacterCount)];

    // Allは使い回すので外から中身を変えられないようにコピーを持つ
    private readonly HashSet<int> _self;
    private readonly HashSet<int> _foe;

    public StatsCharFilter(IEnumerable<int> self, IEnumerable<int> foe)
    {
        _self = [.. self];
        _foe = [.. foe];
    }

    public IReadOnlySet<int> Self => _self;

    public IReadOnlySet<int> Foe => _foe;

    /// <summary>1つも外していないか。</summary>
    public bool IsAll => _self.Count == CharacterCount && _foe.Count == CharacterCount;

    /// <summary>自キャラだけで判定する。プレイ単位の集計に使う。</summary>
    public bool KeepsSelf(int? me) => me is int i && _self.Contains(i);

    /// <summary>自キャラと相手キャラの両方で判定する。</summary>
    public bool Keeps(int? me, int? foe)
        => KeepsSelf(me) && (foe is not int f || _foe.Contains(f));
}

/// <summary>区分・パンくず・絞り込みから画面に出すカード・表・一覧を作る。</summary>
/// <remarks>画面と出力（<see cref="StatsLeafDump"/>）の両方が使う。別々に作ると出力の検査が通っても画面の数が正しいとは言えなくなるため。</remarks>
internal sealed class StatsView
{
    /// <param name="path">選んだ段の鍵を上の段から並べたもの。<see cref="StatsLeafQuery.AnyKey"/>の段は絞り込まない。</param>
    /// <param name="foreign">他人のリプレイも含めるか。</param>
    /// <param name="chars">キャラの絞り込み。絞り込まないなら<see cref="StatsCharFilter.All"/>を渡す。渡し忘れて全件が出るのを防ぐために既定値を付けていない。</param>
    public StatsView(StatsPayload payload, StatsSection section, IReadOnlyList<string> path,
                     bool foreign, StatsCharFilter chars)
    {
        Payload = payload;
        Section = section;
        Levels = StatsLevels.For(section);
        // 段の数より深いパンくずは切り捨てる
        Path = path.Count > Levels.Length ? path.Take(Levels.Length).ToList() : path;
        Foreign = foreign;
        Chars = chars;

        if (section == StatsSection.StoryExtra)
        {
            SectionCount = payload.Stages.Count;
            var baseRows = payload.Stages
                .Where(r => (foreign || r.IsOwn) && chars.Keeps(r.MyCharacter, r.FoeCharacter))
                .ToList();
            BaseCount = baseRows.Count;
            var rows = StatsLeafQuery.ApplyPath(baseRows, Levels, Path, StatsLeafQuery.AxisKey);
            StageRows = rows;
            MatchRows = [];
            // プレイは面と相手キャラでは絞り込まない。プレイ回数や最終スコアの件数が変わってしまうため
            Plays = StatsLeafQuery.ApplyPath(
                payload.Plays.Where(r => (foreign || r.IsOwn) && chars.KeepsSelf(r.MyCharacter))
                             .ToList(),
                Levels, Path.Take(2).ToList(), StatsLeafQuery.AxisKey);
        }
        else
        {
            var all = payload.MatchRows(section);
            SectionCount = all.Count;
            var baseRows = all
                .Where(r => (foreign || r.IsOwn) && chars.Keeps(r.MyCharacter, r.FoeCharacter))
                .ToList();
            BaseCount = baseRows.Count;
            MatchRows = StatsLeafQuery.ApplyPath(baseRows, Levels, Path, StatsLeafQuery.AxisKey);
            StageRows = [];
            Plays = [];
        }
    }

    public StatsPayload Payload { get; }

    public StatsSection Section { get; }

    public StatsLevel[] Levels { get; }

    public IReadOnlyList<string> Path { get; }

    /// <summary>他人のリプレイも含めるか。</summary>
    public bool Foreign { get; }

    public StatsCharFilter Chars { get; }

    /// <summary>絞り込む前の区分の件数。0なら記録が1件もない。</summary>
    public int SectionCount { get; }

    /// <summary>他人のリプレイとキャラで絞り込んだ件数。パンくずではまだ絞り込んでいない。</summary>
    public int BaseCount { get; }

    /// <summary>パンくずまで絞り込んだStory / Extraの行。対戦の区分では空。</summary>
    public List<StatsStageRow> StageRows { get; }

    /// <summary>パンくずまで絞り込んだ対戦の行。Story / Extraでは空。</summary>
    public List<StatsMatchRow> MatchRows { get; }

    /// <summary>モード / 難易度と自キャラで絞り込んだプレイ。面と相手キャラでは絞り込まない。対戦の区分では空。</summary>
    public List<StatsPlayRow> Plays { get; }

    /// <summary>パンくずまで絞り込んだ行の数。</summary>
    public int RowCount => Section == StatsSection.StoryExtra ? StageRows.Count : MatchRows.Count;

    /// <summary>すべての段を選び終えて個別の一覧を出すところか。</summary>
    public bool IsLeaf => Path.Count >= Levels.Length;

    /// <summary>次に分ける段。個別の一覧を出すところなら<c>null</c>。</summary>
    public StatsLevel? NextLevel => IsLeaf ? null : Levels[Path.Count];

    /// <summary>個別の一覧の列。</summary>
    public StatsLeafColumn[] Columns => StatsLeafColumns.For(Section);

    /// <summary>要約カード。<see cref="UseLayout"/>で渡した設定を適用してある。</summary>
    public List<StatsCardGroup> Cards()
    {
        var cards = Section != StatsSection.StoryExtra
            ? StatsLeafQuery.MatchCards(MatchRows, LongestRoundSource())
            // 面ごとに分ける段からはプレイ単位ではなくラウンド単位のカードを出す
            : Path.Count >= 2 ? StatsLeafQuery.StoryStageCards(StageRows, ReachSource())
                              : StatsLeafQuery.StoryPlayCards(Plays, FinalScoreSource());
        return StatsCardLayout.Apply(cards, OrderOf(cards: true), HiddenOf(cards: true));
    }

    /// <summary>「最高最終スコア」の出典の文。同じスコアなら先の行を出典にする。</summary>
    /// <remarks>未走査のリプレイの概算はカードの値より大きいときだけ添える。</remarks>
    private string FinalScoreSource()
    {
        long? bestVal = null;
        long? bestSid = null;
        foreach (var r in Plays)
        {
            if (r.Score is not long v) continue;
            if (bestVal is null || v > bestVal) { bestVal = v; bestSid = r.SessionId; }
        }
        var live = bestSid is long sid
            ? TH09.Rules.BestSource.OfSession(sid, Payload.ScanBySession) : null;
        // Playsと同じく上の2段だけで絞り込む
        var (repSrc, repVal) = StatsBestSource.BestReplayFinal(
            Payload.ReplayFinals, Levels, [.. Path.Take(2)], Foreign, Chars);
        if (repVal is not null && bestVal is not null && repVal <= bestVal) (repSrc, repVal) = (null, null);
        return StatsBestSource.Line(live, repSrc, repVal, final: true);
    }

    /// <summary>終了スコアの最高のカードの出典の文。</summary>
    /// <remarks>未走査のリプレイは<see cref="TH09.Rules.ReplaySegmentScore.ScoreAtEnd"/>と比べる。最終スコアの概算と違って正確な値なので<c>≥</c>を付けない。</remarks>
    private string ReachSource()
    {
        long? bestVal = null;
        long? bestSid = null;
        foreach (var r in StageRows)
        {
            if (r.Reach is not long v) continue;
            if (bestVal is null || v > bestVal) { bestVal = v; bestSid = r.SessionId; }
        }
        var live = bestSid is long sid
            ? TH09.Rules.BestSource.OfSession(sid, Payload.ScanBySession) : null;
        var (repSrc, repVal) = StatsBestSource.BestReplayReach(
            Payload.ReplaySegments, Levels, Path, Foreign, Chars);
        if (repVal is not null && bestVal is not null && repVal <= bestVal) (repSrc, repVal) = (null, null);
        return StatsBestSource.Line(live, repSrc, repVal, final: false);
    }

    /// <summary>「ラウンド最長時間」の出典の文。未走査のリプレイからは時間が分からないので概算は添えない。</summary>
    private string LongestRoundSource()
    {
        long? bestVal = null;
        StatsMatchRow? bestRow = null;
        foreach (var r in MatchRows)
        {
            foreach (var x in r.Rounds)
            {
                if (x.Frames is not int f) continue;
                if (bestVal is null || f > bestVal) { bestVal = f; bestRow = r; }
            }
        }
        // 印から数えた試合はマッチがないのでリプレイの番号を出す
        var live = bestRow is null ? null
            : bestRow.MarkReplayId is long rid ? TH09.Rules.BestSource.OfReplay(rid)
            : TH09.Rules.BestSource.OfSession(bestRow.SessionId, Payload.ScanBySession);
        return StatsBestSource.Line(live, null, null, final: false);
    }

    private StatsMatrix? _matrix;
    private bool _matrixBuilt;

    /// <summary>全組み合わせ表。出せないときは<c>null</c>。</summary>
    public StatsMatrix? Matrix()
    {
        if (_matrixBuilt) return _matrix;
        _matrixBuilt = true;
        _matrix = StatsLeafQuery.BuildMatrix(Section, MatchRows, Levels, Path, Chars);
        return _matrix;
    }

    private bool _recordsBuilt;
    private StatsRecordsTable? _records;

    /// <summary>キャラ別記録の表。出せないときは<c>null</c>。</summary>
    /// <remarks>
    /// Story / Extraでまだ何も選んでいないときだけ出す。
    /// 表はモードと自キャラの組ごとで難易度を区別しないのでモード / 難易度を選んだ後に出しても数が変わらない。自キャラを選んだ後では1行しか残らない。
    /// </remarks>
    public StatsRecordsTable? Records()
    {
        if (_recordsBuilt) return _records;
        _recordsBuilt = true;
        if (Section != StatsSection.StoryExtra || Path.Count > 0) return _records = null;
        var own = new Dictionary<long, bool>(Payload.Plays.Count);
        foreach (var p in Payload.Plays) own[p.SessionId] = p.IsOwn;
        return _records = StatsRecords.Build(Payload.StoryPlays, own, Foreign, Chars);
    }

    private StatsOrderMap? _order;
    private StatsOrderMap? _hidden;
    private StatsLayoutResult? _layout, _layoutGain;

    /// <summary>並びと隠す項目の設定を渡す。</summary>
    /// <remarks>画面だけがカードや列を取り出す前に呼ぶ。出力では呼ばない。設定によって出力が変わると期待値と比べられないため。</remarks>
    /// <param name="order"><c>stats_column_order</c>。空なら元の並び。</param>
    /// <param name="hidden"><c>stats_hidden_columns</c>。</param>
    public void UseLayout(StatsOrderMap? order, StatsOrderMap? hidden)
    {
        _order = order;
        _hidden = hidden;
        _layout = null;
        _layoutGain = null;
    }

    private StatsLayoutPart PartOf(bool cards) => StatsLayout.PartOf(Section, Path.Count, cards);

    private IReadOnlyList<string> OrderOf(bool cards)
    {
        var part = PartOf(cards);
        return _order?.Of(part.PageKey, part.Key) ?? [];
    }

    private IReadOnlyList<string> HiddenOf(bool cards)
    {
        var part = PartOf(cards);
        return _hidden?.Of(part.PageKey, part.Key) ?? [];
    }

    // 見出し・マス・幅が食い違わないように1回だけ作って使い回す
    private StatsLayoutResult Layout
        => _layout ??= StatsLayout.Apply(StatsGroupColumns.For(Section),
                                         StatsAggColumns.For(Section, Path.Count),
                                         OrderOf(cards: false), HiddenOf(cards: false));

    private StatsLayoutResult LayoutGain
        => _layoutGain ??= StatsLayout.Apply(StatsGroupColumns.For(Section),
                                             StatsAggColumns.Gain(Section, Path.Count),
                                             OrderOf(cards: false), HiddenOf(cards: false));

    /// <summary>内訳表の集計列。個別の一覧を出すところでは空。</summary>
    public StatsAggColumn[] GroupColumns
        => IsLeaf ? [] : [.. Layout.Agg.Select(x => x.Column)];

    /// <summary>内訳表の左の列。個別の一覧を出すところでは空。</summary>
    public StatsGroupColumn[] LeadColumns => IsLeaf ? [] : [.. LeadLayout.Select(x => x.Column)];

    /// <summary>左の列と2段見出しの上段に出す群の名前。個別の一覧を出すところでは空。</summary>
    public IReadOnlyList<StatsLayoutLead> LeadLayout => IsLeaf ? [] : Layout.Lead;

    /// <summary>2枚目の表（区間スコア）の集計列。2枚目を出さない段では空。</summary>
    /// <remarks>Story / Extraを面ごとに分ける段からは表が2枚になる。1枚目は終了スコアと時間、2枚目は区間スコア。行と分け方は同じ。</remarks>
    public StatsAggColumn[] GroupColumnsGain
        => IsLeaf ? [] : [.. LayoutGain.Agg.Select(x => x.Column)];

    public bool HasGain => GroupColumnsGain.Length > 0;

    /// <summary>面の行の下に相手キャラとラウンドごとの内訳を出すか。</summary>
    public bool HasSub => NextLevel?.Axis == StatsAxis.Stage;

    /// <summary>1枚目の表の題。表が1枚だけの段では空。</summary>
    public string GroupCaption
        => HasGain ? L.T("{0}・時間（{1}別）", StatsText.Word(StatsLeafColumns.ReachName), AxisName) : "";

    /// <summary>2枚目の表の題。2枚目を出さない段では空。</summary>
    public string GainCaption
        => HasGain ? L.T("その面で稼いだスコア＝{0}（{1}別）", StatsText.Word(StatsLeafColumns.SegmentName), AxisName) : "";

    private string AxisName => NextLevel is StatsLevel l ? L.T(l.Title) : "";

    /// <summary>2枚目の表の行。2枚目を出さない段では空。</summary>
    public List<StatsGroup> GroupsGain()
    {
        if (!HasGain || NextLevel is not StatsLevel level) return [];
        return StatsLeafQuery.GroupStages(StageRows, level.Axis, GroupColumnsGain, LeadColumns, null,
                                          HasSub);
    }

    /// <summary>1枚目の表の行。個別の一覧を出すところでは空。</summary>
    public List<StatsGroup> Groups()
    {
        if (NextLevel is not StatsLevel level) return [];
        var cols = GroupColumns;
        return Section == StatsSection.StoryExtra
            ? StatsLeafQuery.GroupStages(StageRows, level.Axis, cols, LeadColumns,
                                         Path.Count >= 2 ? null : Plays, HasSub)
            : StatsLeafQuery.GroupMatches(MatchRows, level.Axis, cols, LeadColumns);
    }

    /// <summary>個別の一覧の行。既定の順に並べてある。段を選び終えていなければ空。</summary>
    public List<IStatsLeafRow> LeafRows()
    {
        if (!IsLeaf) return [];
        return StatsLeafQuery.SortLeaf(
            Section == StatsSection.StoryExtra ? [.. StageRows] : [.. MatchRows], Columns);
    }

    /// <summary>選んだ段ごとの軸の名前と値。パンくず（<see cref="Crumbs"/>）と表のすぐ上の帯（<see cref="Fixed"/>）に使う。</summary>
    public List<StatsPathLabel> PathLabels()
    {
        var outList = new List<StatsPathLabel>();
        for (var i = 0; i < Path.Count && i < Levels.Length; i++)
        {
            // 全組み合わせ表から絞り込むと途中の段がAnyKeyになる。飛ばしたことが分かるように「すべて」と出す
            var any = Path[i] == StatsLeafQuery.AnyKey;
            outList.Add(new StatsPathLabel(
                i, L.T(Levels[i].Title),
                any ? L.T("すべて") : StatsLeafQuery.AxisLabel(Levels[i].Axis, Path[i]), any));
        }
        return outList;
    }

    /// <summary>画面に出すパンくず。先頭は区分。</summary>
    public List<StatsCrumb> Crumbs()
    {
        var crumbs = new List<StatsCrumb> { new(0, StatsSections.Display(Section), false) };
        foreach (var x in PathLabels())
            crumbs.Add(new StatsCrumb(x.Index + 1, x.Title + " " + x.Label, false));
        crumbs[^1] = crumbs[^1] with { IsCurrent = true };
        return crumbs;
    }

    /// <summary>表のすぐ上の帯に出す、値が1つに決まっている軸。</summary>
    /// <remarks>表を見ているときはパンくずが目に入らないのでもう一度出す。「すべて」の段とまだ選んでいない段は行ごとに値が違うので出さない。</remarks>
    public List<StatsFixed> Fixed()
        => [.. PathLabels().Where(x => !x.IsAny && x.Title.Length > 0)
                           .Select(x => new StatsFixed(x.Title, x.Label))];
}

/// <summary>パンくずで選んだ1段の軸の名前と値。</summary>
/// <param name="Index">何段目か（0始まり）。</param>
/// <param name="Title">軸の名前（「自キャラ」など）。</param>
/// <param name="Label">選んだ値。絞り込まない段なら「すべて」。</param>
/// <param name="IsAny">絞り込まない段か。</param>
internal readonly record struct StatsPathLabel(int Index, string Title, string Label, bool IsAny);

/// <summary>表のすぐ上の帯に出す軸の名前と値。</summary>
internal sealed record StatsFixed(string Key, string Value);

/// <summary>画面に出すパンくずの1段。</summary>
/// <param name="Depth">押したときに戻る深さ。0なら区分だけを選んだ状態。</param>
/// <param name="IsCurrent">今いる段か。押せない。</param>
internal sealed record StatsCrumb(int Depth, string Label, bool IsCurrent);

/// <summary>件数の多さを表すマスの背景の濃さ。</summary>
/// <remarks>表の中で最も多い件数との比で決める。表が変わると同じ件数でも濃さが変わる。</remarks>
internal static class StatsCushion
{
    /// <summary>件数が0でも付く濃さ。</summary>
    public const double Floor = 0.06;

    /// <summary>件数が最も多い行で<see cref="Floor"/>に足す濃さ。</summary>
    public const double Span = 0.34;

    public static double Alpha(int n, int max)
        => Floor + Span * (max > 0 ? Math.Min(1.0, (double)n / max) : 0.0);

    /// <summary>濃さをCSSの形の文字列にする。出力と検査だけが使う。</summary>
    public static string Spec(double alpha)
        => "background:rgba(var(--cush)," + StatsFormat.Fixed3(alpha) + ")";
}

/// <summary>内訳表の1行。行を押すと次の段に進む。</summary>
/// <param name="Key">パンくずに足す鍵。</param>
/// <param name="Label">画面に出す名前。</param>
/// <param name="Count">行の件数。Story / Extraではラウンドの数、対戦ではマッチの数。</param>
/// <param name="PlayCount">プレイ数。</param>
/// <param name="Wins">勝ったマッチの数。Story / Extraでは勝敗の4つの値がすべて0。</param>
internal sealed record StatsGroup(string Key, string Label, int Count, int PlayCount,
                                int Wins, int Losses, long RoundWins, long RoundLosses)
{
    /// <summary>集計列のマス。集計した値の件数が<see cref="Count"/>と違うことがあるのでマスごとに件数を持つ。</summary>
    public IReadOnlyList<StatsAggCell> Cells { get; init; } = [];

    public string WinRate => StatsFormat.Percent(Wins, Wins + Losses);

    public string RoundWinRate => StatsFormat.Percent(RoundWins, RoundWins + RoundLosses);

    public string CountText => Count.ToString("N0", CultureInfo.InvariantCulture);

    public string PlayCountText => PlayCount.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>相手プレイヤーの段の行なら相手の名前（まとめた相手は表示名）。ほかの段では<c>null</c>。</summary>
    public string? OpponentName { get; init; }

    /// <summary>ほかの名前とまとめられる行かどうか。名前が不明な相手の行はまとめられない。</summary>
    public bool CanMerge => !string.IsNullOrEmpty(OpponentName);

    /// <summary>まとめた相手の行なら<c>players.player_id</c>。</summary>
    public long? PlayerId { get; init; }

    /// <summary>行にマウスを乗せたときに出す元の名前ごとの件数。まとめた相手の行だけに入る。</summary>
    public string? NameTip { get; init; }

    /// <summary>左の列のマス。</summary>
    public IReadOnlyList<ReplayCell> Lead { get; init; } = [];

    /// <summary>件数の列の背景の濃さ（<see cref="StatsCushion"/>）。</summary>
    public double Cushion { get; init; }

    /// <summary>行を押したときにパンくずへ足す鍵。空なら<see cref="Key"/>だけを足す。</summary>
    /// <remarks>面の下の内訳の行だけが面と相手キャラの2つを入れる。</remarks>
    public IReadOnlyList<string> Steps { get; init; } = [];

    public IReadOnlyList<string> Drill => Steps.Count > 0 ? Steps : [Key];

    /// <summary>面の行の下に出す内訳。ほかの段では空。</summary>
    /// <remarks>並べ替えたときに面の行から離れないように入れ子で持つ。画面に出す直前に1本の一覧にする。</remarks>
    public IReadOnlyList<StatsGroup> Subs { get; init; } = [];

    /// <summary>面の下の内訳の行か。</summary>
    public bool IsSub { get; init; }

    /// <summary>縞模様を付けるために背景を変える行か。面の行とその内訳は同じ値になる。</summary>
    /// <remarks>画面に出す直前に<c>StatsTabViewModel.Flatten</c>が設定する。内訳のない表では常に<c>false</c>。</remarks>
    public bool IsBandOdd { get; init; }

    public string CushionSpec => StatsCushion.Spec(Cushion);

    public string Text(StatsGroupField f) => f switch
    {
        StatsGroupField.Name => Label,
        StatsGroupField.Count => CountText,
        StatsGroupField.PlayCount => PlayCountText,
        StatsGroupField.Wins => Wins.ToString(CultureInfo.InvariantCulture),
        StatsGroupField.Losses => Losses.ToString(CultureInfo.InvariantCulture),
        StatsGroupField.WinRate => WinRate,
        StatsGroupField.RoundWinRate => RoundWinRate,
        _ => throw new InvalidOperationException("内訳表に" + f + "のマス目が書かれていない"),
    };

    /// <summary>並べ替えに使う数。名前の列は<c>null</c>。勝率も勝敗の付いた対戦がなければ<c>null</c>。</summary>
    public double? Number(StatsGroupField f) => f switch
    {
        StatsGroupField.Name => null,
        StatsGroupField.Count => Count,
        StatsGroupField.PlayCount => PlayCount,
        StatsGroupField.Wins => Wins,
        StatsGroupField.Losses => Losses,
        StatsGroupField.WinRate => Wins + Losses > 0 ? (double)Wins / (Wins + Losses) : null,
        StatsGroupField.RoundWinRate => RoundWins + RoundLosses > 0
            ? (double)RoundWins / (RoundWins + RoundLosses) : null,
        _ => throw new InvalidOperationException("内訳表に" + f + "の並べ替えが書かれていない"),
    };
}

// 見出しを押したときの並べ替え

/// <summary>内訳表を並べ替える列。<paramref name="Lead"/>（左の列）か、<paramref name="Value"/>と<paramref name="Stat"/>の組（集計列）のどちらかを指定する。</summary>
/// <remarks>集計列を何番目かで指定しない。段を移ると列が入れ替わり、番号では別の列を指してしまうため。</remarks>
internal sealed record StatsGroupSortKey(StatsGroupField? Lead,
                                         StatsAggValue? Value = null,
                                         StatsAggStat? Stat = null);

/// <summary>見出しを押したときの並べ替え。DBは読み直さない。</summary>
/// <remarks>
/// 値がない行は昇順でも降順でも末尾に置く。最小の値とみなすと昇順にしたときに空の行が先頭に並んでしまう。
/// 同じ値の行は元の順にする。降順では元の順も逆になる。
/// </remarks>
internal static class StatsSort
{
    /// <summary>集計列の位置。今の表になければ-1。</summary>
    public static int IndexOf(StatsAggColumn[] cols, StatsAggValue value, StatsAggStat stat)
        => Array.FindIndex(cols, c => c.Value == value && c.Stat == stat);

    /// <summary>指定した列が今の表にあるか。</summary>
    public static bool CanSort(StatsGroupSortKey key, StatsAggColumn[] cols,
                               StatsGroupColumn[] lead)
    {
        if (key.Lead is StatsGroupField f) return Array.Exists(lead, c => c.Field == f);
        if (key.Value is not StatsAggValue v || key.Stat is not StatsAggStat s) return false;
        return IndexOf(cols, v, s) >= 0;
    }

    /// <summary>内訳表を並べ替える。集計列を指定するときは先に<see cref="CanSort"/>でその列があることを調べておく。</summary>
    /// <param name="axis">内訳を分けている軸。キャラなら名前の列を文字コードの順ではなく画面用の順に並べる。</param>
    public static void Groups(List<StatsGroup> rows, StatsGroupSortKey key, bool descending,
                              StatsAggColumn[] cols, StatsAxis? axis = null)
    {
        if (key.Lead is StatsGroupField f)
        {
            if (f == StatsGroupField.Name)
            {
                if (axis is StatsAxis.MyCharacter or StatsAxis.FoeCharacter)
                    Apply(rows, r => CharRank(r.Key), r => r.Label, descending);
                else Apply(rows, r => null, r => r.Label, descending);
            }
            else Apply(rows, r => r.Number(f), r => r.Text(f), descending);
            return;
        }
        if (key.Value is not StatsAggValue v || key.Stat is not StatsAggStat s) return;
        var at = IndexOf(cols, v, s);
        if (at < 0) throw new InvalidOperationException("いまの内訳表に無い集計列で並べようとした");
        Apply(rows, r => at < r.Cells.Count ? r.Cells[at].Value : null,
              r => at < r.Cells.Count ? r.Cells[at].Text : "", descending);
    }

    // 知らないキャラはnullにして末尾に置く
    private static double? CharRank(string key)
        => int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
           ? ReplayLabels.DisplayRank(id) : null;

    /// <summary>個別の一覧を並べ替える。</summary>
    public static void Leaf(List<IStatsLeafRow> rows, StatsLeafField field, bool descending,
                            StatsLeafColumn[] cols)
    {
        var at = Array.FindIndex(cols, c => c.Field == field);
        if (at < 0) throw new InvalidOperationException("いまの葉に無い列で並べようとした: " + field);
        Apply(rows, r => r.SortNumber(field), r => at < r.Cells.Count ? r.Cells[at].Text : "",
              descending);
    }

    /// <summary>並べ替えの本体。1行でも数がある列は数で比べる。1つもない列は文字列で比べる。</summary>
    private static void Apply<T>(List<T> rows, Func<T, double?> number, Func<T, string> text,
                                 bool descending)
    {
        var numeric = rows.Exists(r => number(r) is not null);
        var indexed = rows.Select((r, i) => (Row: r, Index: i)).ToList();
        indexed.Sort((a, b) =>
        {
            int c;
            if (numeric)
            {
                var x = number(a.Row);
                var y = number(b.Row);
                if (x is null && y is null) c = 0;
                else if (x is null) return 1;
                else if (y is null) return -1;
                else c = x.Value.CompareTo(y.Value);
            }
            else
            {
                var x = text(a.Row);
                var y = text(b.Row);
                if (x.Length == 0 && y.Length != 0) return 1;
                if (y.Length == 0 && x.Length != 0) return -1;
                c = string.CompareOrdinal(x, y);
            }
            // 同じ値なら元の順。下で符号を反転するので降順では元の順も逆になる
            if (c == 0) c = a.Index.CompareTo(b.Index);
            return descending ? -c : c;
        });
        rows.Clear();
        rows.AddRange(indexed.Select(x => x.Row));
    }
}
