using Microsoft.Data.Sqlite;
using TH09.Analysis;
using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>リプレイの詳細画面に出すラウンド表と題を作る。本体DBとLayer 0を読むだけで書き込まない。</summary>
/// <remarks>
/// スコア・クリアボーナス・カードやボスの回数は本体DBから読む。クイックの回数だけは本体DBにないのでLayer 0のtickから数える。
/// 走査していないリプレイはHiganRToolがリプレイの末尾に付けた印のラウンドから表を作る。
/// SQLはテーブルごとに分け、ラウンドへの割り当てはC#で行う。1本にまとめると次のラウンドの開始スコアを取るのに窓関数が要り、SQLが複雑になるため。
/// </remarks>
internal static class ReplayDetailQuery
{
    /// <summary>リプレイとマッチの紐付け。<c>$0</c>は<c>replay_id</c>、<c>$1</c>は<c>session_id</c>。分からない方にはNULLを渡す。</summary>
    /// <remarks><c>session_replays</c>の主キーは<c>(session_id, replay_id)</c>なので1本のリプレイに複数のマッチが紐付くことも1つのマッチに複数のリプレイが紐付くこともある。</remarks>
    public const string SqlLink = """
        SELECT sr.session_id,
               sr.replay_id,
               -- 走査で付けた紐付けか、推測した紐付けかの区別に使う（RecordKinds.IsScanLink）
               sr.link_method
          FROM session_replays sr
         WHERE ($0 IS NULL OR sr.replay_id  = $0)
           AND ($1 IS NULL OR sr.session_id = $1)
         ORDER BY sr.session_id, sr.replay_id
        """;

    public const string SqlReplay = """
        SELECT r.replay_id,
               r.mode,
               r.difficulty,
               r.player_name,
               r.replay_date,
               r.mtime,
               r.p1_char,
               r.p2_char,
               r.p1_name,
               r.p2_name,
               r.is_own,
               r.owner_side,
               -- Matchの人とCPUの組み合わせを取り出す元。列は添字で読むので新しい列は最後に足す
               r.decoded_json,
               -- 利用者が手で決めた所有
               r.own_override
          FROM replays r
         WHERE r.replay_id = $0
        """;

    /// <summary>マッチの開始日時・キャラ・難易度。リプレイがないマッチでも題を作れるように読む。</summary>
    public const string SqlSession = """
        SELECT s.session_id,
               s.started_at,
               s.status,
               m.game_mode,
               m.difficulty,
               m.p1_character,
               m.p2_character,
               m.p1_control,
               m.p2_control
          FROM sessions s
          LEFT JOIN session_metadata m ON m.session_id = s.session_id
         WHERE s.session_id = $0
        """;

    /// <summary>マッチの面。クリアボーナスは<c>clear_bonus_id</c>が指す<c>clear_bonuses.total_bonus</c>を使い、スコアの引き算では求めない。</summary>
    public const string SqlStages = """
        SELECT st.stage_record_id,
               st.stage_number,
               st.opponent_character,
               st.score_at_start,
               st.score_at_end,
               st.lives_at_end,
               st.winner_side,
               st.status,
               cb.total_bonus,
               st.field_id,
               st.battle_bgm_id
          FROM stages st
          LEFT JOIN clear_bonuses cb ON cb.clear_bonus_id = st.clear_bonus_id
         WHERE st.session_id = $0
         ORDER BY st.stage_number, st.stage_record_id
        """;

    /// <summary>マッチのラウンド。ラウンド表の行もイベントの割り当てもこの順になる。</summary>
    public const string SqlRounds = """
        SELECT ro.round_record_id,
               ro.stage_record_id,
               ro.round_number,
               ro.duration_frames,
               ro.winner_side,
               ro.status,
               ro.score_1_at_start,
               ro.score_1_at_end,
               ro.score_2_at_end,
               ro.life_1_raw_at_end,
               ro.life_2_raw_at_end,
               ro.lives_1_at_end
          FROM rounds ro
         WHERE ro.session_id = $0
         ORDER BY ro.round_record_id
        """;

    /// <summary>カード・ボス・リバサのイベントと、ラウンドの区切りにする<c>ROUND_COMPLETED</c>。</summary>
    /// <remarks>時刻では区切れない。<c>wall_time</c>はラウンドの終わりと次の始まりで同じ値になる。<c>game_frame</c>はラウンドごとに0に戻る。</remarks>
    public const string SqlCounterEvents = """
        SELECT e.event_id,
               e.event_type,
               e.side
          FROM events e
         WHERE e.session_id = $0
           AND e.event_type IN ('SPELL_ATTACK', 'BOSS_ATTACK', 'BOSS_REVERSAL', 'ROUND_COMPLETED')
         ORDER BY e.event_id
        """;

    /// <summary>「ファイルの場所」の表の行。マッチに紐付くリプレイを置き場所ごとに1行ずつ返す。</summary>
    /// <remarks>置き場所の記録がないリプレイも<c>LEFT JOIN</c>で1行出る。置き場所が2つ以上あるリプレイは2行以上になる。</remarks>
    public const string SqlFiles = """
        SELECT r.replay_id,
               p.full_path,
               r.source,
               p.is_current,
               sr.link_confidence,
               r.decode_status
          FROM session_replays sr
          JOIN replays r USING(replay_id)
          LEFT JOIN replay_paths p USING(replay_id)
         WHERE sr.session_id = $0
         ORDER BY p.is_current DESC, p.replay_path_id DESC
        """;

    /// <summary>「ファイルの場所」の表の行。マッチが分からないときにリプレイから取得する。</summary>
    /// <remarks><c>link_confidence</c>はマッチとの紐付けの確度なのでマッチが決まらないこのSQLではNULLにする。</remarks>
    public const string SqlFilesByReplay = """
        SELECT r.replay_id,
               p.full_path,
               r.source,
               p.is_current,
               NULL AS link_confidence,
               r.decode_status
          FROM replays r
          LEFT JOIN replay_paths p USING(replay_id)
         WHERE r.replay_id = $0
         ORDER BY p.is_current DESC, p.replay_path_id DESC
        """;

    // replays.modeの値。0 = Story、1 = Extra、2 = Match
    private const int ModeMatch = 2;

    /// <summary>詳細画面に出すものを読む。</summary>
    /// <remarks>記録が見つからないときは<see cref="ReplayDetail.Header"/>がnullになる。理由は<see cref="ReplayDetail.Status"/>に入る。</remarks>
    /// <param name="db">読み取り専用で開いた本体DB。</param>
    /// <param name="replayId"><c>replays.replay_id</c>。nullなら<paramref name="sessionId"/>の紐付けから探す。</param>
    /// <param name="sessionId"><c>sessions.session_id</c>。nullなら<paramref name="replayId"/>の紐付けから探す。</param>
    /// <param name="layer0Path">Layer 0のパス。nullなら<c>Paths.Default.Layer0Db</c>を使う。ファイルがなくてもクイックが「—」になるだけでほかの列は表示できる。</param>
    /// <param name="useMarks">走査していないリプレイの表をHiganRToolの印から作るか。<c>false</c>にするのは印を使わない結果を検査用に出力するときだけ。</param>
    public static ReplayDetail Load(AnalysisDb db, long? replayId, long? sessionId,
                                    string? layer0Path = null, bool useMarks = true)
    {
        if (replayId is null && sessionId is null)
            return new ReplayDetail { Status = L.T("表示するリプレイが選択されていません。") };

        // 走査し直すと古いマッチは消えて新しいマッチができる。指定されたマッチが消えていたらリプレイの紐付けから探し直す
        if (sessionId is long gone && replayId is not null && !SessionExists(db, gone)) sessionId = null;

        var links = new List<(long Session, long Replay, string? Method)>();
        TrackerDb.ForEachRow(db, SqlLink, [Box(replayId), Box(sessionId)],
                   r => links.Add((r.GetInt64(0), r.GetInt64(1), TrackerDb.StringOrNull(r, 2))));

        var sid = sessionId ?? (links.Count > 0 ? links[0].Session : (long?)null);
        var rid = replayId ?? (links.Count > 0 ? links[0].Replay : (long?)null);

        // 紐付けからマッチを決めたか。マッチを指定して開いたとき（履歴タブなど）は紐付けの確かさに関係なくそのマッチを出す
        var inferredSession = sessionId is null && sid is not null;
        var scanLinked = sid is long slid && rid is long rlid
                         && links.Any(x => x.Session == slid && x.Replay == rlid
                                           && RecordKinds.IsScanLink(x.Method));

        // 題の材料
        int? mode = null, difficulty = null, p1Char = null, p2Char = null;
        int? ownerSide = null, ownOverride = null, p1Control = null, p2Control = null;
        string? playerName = null, replayDate = null, mtime = null, p1NameRaw = null, p2NameRaw = null;
        string? startedAt = null, status = null;
        string? decodedJson = null;
        var haveReplay = false;
        var haveSession = false;

        if (rid is long r0)
        {
            TrackerDb.ForEachRow(db, SqlReplay, [r0], r =>
            {
                haveReplay = true;
                mode = TrackerDb.Int32OrNull(r, 1);
                difficulty = TrackerDb.Int32OrNull(r, 2);
                playerName = TrackerDb.StringOrNull(r, 3);
                replayDate = TrackerDb.StringOrNull(r, 4);
                mtime = TrackerDb.StringOrNull(r, 5);
                p1Char = TrackerDb.Int32OrNull(r, 6);
                p2Char = TrackerDb.Int32OrNull(r, 7);
                p1NameRaw = TrackerDb.StringOrNull(r, 8);
                p2NameRaw = TrackerDb.StringOrNull(r, 9);
                // 添字10のis_ownは読まない。利用者が所有を変えても登録時の判定のまま更新されないため。列を消すと後ろの添字がずれるのでSQLには残す
                ownerSide = TrackerDb.Int32OrNull(r, 11);
                decodedJson = TrackerDb.StringOrNull(r, 12);
                ownOverride = TrackerDb.Int32OrNull(r, 13);
            });
        }

        // 下でマッチの値を補う前にリプレイ自身の値を取っておく。紐付けが正しいかをこの値とマッチの値の比較で判定するため
        var replayMode = mode;
        var replayDifficulty = difficulty;
        var replayP1Char = p1Char;
        var replayP2Char = p2Char;
        int? sessionDifficulty = null, sessionP1Char = null, sessionP2Char = null;

        if (sid is long s0)
        {
            TrackerDb.ForEachRow(db, SqlSession, [s0], r =>
            {
                haveSession = true;
                startedAt = TrackerDb.StringOrNull(r, 1);
                status = TrackerDb.StringOrNull(r, 2);
                // リプレイに値がない項目だけをマッチの値で補う。リプレイがないマッチの題はこの値だけで作る。session_metadata.game_modeの番号はreplays.modeと同じ
                mode ??= TrackerDb.Int32OrNull(r, 3);
                sessionDifficulty = TrackerDb.Int32OrNull(r, 4);
                sessionP1Char = TrackerDb.Int32OrNull(r, 5);
                sessionP2Char = TrackerDb.Int32OrNull(r, 6);
                difficulty ??= sessionDifficulty;
                p1Char ??= sessionP1Char;
                p2Char ??= sessionP2Char;
                p1Control = TrackerDb.Int32OrNull(r, 7);
                p2Control = TrackerDb.Int32OrNull(r, 8);
            });
        }

        // 推測で付けた紐付けは同じ対戦と言えるときだけ使う。一覧と別のマッチを表示しないように一覧と同じ関数で判定する
        string? linkNote = null;
        if (inferredSession && haveSession
            && !ReplayListQuery.SessionUsable(
                   scanLinked,
                   mode == ModeMatch ? ReplaySection.Match : ReplaySection.StoryExtra,
                   replayDifficulty, replayP1Char, replayP2Char,
                   sessionDifficulty, sessionP1Char, sessionP2Char))
        {
            linkNote = L.T("このリプレイに紐付いた記録（session {0}）は更新時刻からの推測で紐付けたもので、キャラまたは難易度が一致しません（別の対戦の記録である可能性が高いです）。"
                           + "そのマッチの値（ラウンド表・時間）は表示していません。", sid!.Value);
            sid = null;
            haveSession = false;
            p1Control = null;
            p2Control = null;
            // マッチの値で補った区分・難易度・キャラをリプレイ自身の値に戻す
            mode = replayMode;
            difficulty = replayDifficulty;
            p1Char = replayP1Char;
            p2Char = replayP2Char;
        }

        if (!haveReplay && !haveSession)
            return new ReplayDetail
            {
                Status = L.T("該当する記録が本体DBに見つかりません（{0} / {1}）。",
                             rid is long a ? "replay " + a : L.T("replayなし"),
                             sid is long b ? "session " + b : L.T("sessionなし")),
            };

        // 走査していないリプレイはHiganRToolの印のラウンドから表を作る。マッチがあれば走査した値を使うので印は読まない。
        // 印はネット対戦のリプレイだけに付くのでStoryとExtraでは探さない
        var markRounds = new List<MarkMatchRound>();
        if (useMarks && sid is null && haveReplay && rid is long markRid && (mode is null or ModeMatch))
        {
            markRounds = StatsMarkMatches.ReadRoundsOf(db, markRid);
            // 復号に失敗したリプレイはmodeがNULLになる。印のラウンドがあれば対戦なのでMatchとして表示する
            if (markRounds.Count > 0) mode ??= ModeMatch;
        }

        var section = mode == ModeMatch ? ReplaySection.Match : ReplaySection.StoryExtra;
        var own = ReplayListQuery.ResolveOwnSide(ownerSide, ownOverride);
        var matchMode = ReplayListQuery.ResolveMatchMode(decodedJson, p1Control, p2Control);
        // 人が操作している側。片側がCPUのMatchのときだけ決まる
        var humanSide = section == ReplaySection.Match ? ReplayListQuery.HumanSideOf(matchMode) : null;
        // マッチがあれば履歴タブと同じ決め方の日時にする。リプレイがない実プレイは開始日時になる
        var (playedAt, hasTime) = ReplayListQuery.ResolvePlayedAt(replayDate, mtime);
        if (haveSession)
        {
            var when = SessionWhen.Resolve(startedAt, haveReplay, scanLinked, replayDate, mtime);
            (playedAt, hasTime) = (when.At, when.HasTime);
        }

        // ラウンド表
        var rows = new List<ReplayDetailRow>();
        var counted = 0;
        long totalFrames = 0;
        var anyFrames = false;

        if (sid is long s1)
        {
            var stages = LoadStages(db, s1);
            var rounds = LoadRounds(db, s1);
            var folded = FoldCounters(db, s1, rounds);
            // クイックはLayer 0からしか数えられない。読めなければnullにして画面では「—」を出す
            var quick = FoldQuick(folded, LoadQuickMarks(layer0Path, s1));

            foreach (var (round, index) in WithIndex(rounds))
            {
                var stage = round.StageRecordId is long k && stages.TryGetValue(k, out var st) ? st : null;
                var last = IsLastOfStage(rounds, index);
                var counter = folded is null ? null : folded.Rows[index];
                if (counter is not null) counted++;
                if (round.Frames is int fr) { totalFrames += fr; anyFrames = true; }

                // 終了スコアの決め方と理由はReplayDetailRow.EndScoreを参照
                long? end;
                long? segment = null;
                if (section == ReplaySection.Match)
                {
                    end = round.Score1AtEnd;
                }
                else
                {
                    end = last ? stage?.ScoreAtEnd : rounds[index + 1].Score1AtStart;
                    if (end is long e && round.Score1AtStart is long s) segment = e - s;
                }

                rows.Add(new ReplayDetailRow
                {
                    Section = section,
                    RoundRecordId = round.RoundRecordId,
                    StageRecordId = round.StageRecordId,
                    // Matchの面はstage_numberがNULLなので行の名前はラウンド番号だけになる
                    StageNumber = stage?.StageNumber,
                    RoundNumber = round.RoundNumber,
                    Opponent = stage?.Opponent,
                    FieldId = stage?.FieldId,
                    BattleBgmId = stage?.BattleBgmId,
                    EndScore = end,
                    SegmentScore = segment,
                    // クリアボーナスは面の最後のラウンドにだけ入れる。Matchのクリアボーナスは勝った側のもので1Pの値とは限らないので出さない
                    ClearBonus = section == ReplaySection.Match || !last ? null : stage?.ClearBonus,
                    Lives = section == ReplaySection.Match ? null : round.Lives1AtEnd,
                    Life1Raw = round.Life1RawAtEnd,
                    Life2Raw = round.Life2RawAtEnd,
                    Frames = round.Frames,
                    WinnerSide = round.WinnerSide,
                    P1 = WithQuick(counter?.P1 ?? SideCounters.Unknown, quick, index, 1),
                    P2 = WithQuick(counter?.P2 ?? SideCounters.Unknown, quick, index, 2),
                });
            }
        }
        else
        {
            foreach (var x in markRounds)
            {
                if (x.Frames is int fr) { totalFrames += fr; anyFrames = true; }
                // カードとボスが両側とも読めたラウンドを、回数が分かったラウンドとして数える。リバサは読めなくてもよい
                if (x.Card1 is not null && x.Card2 is not null && x.Boss1 is not null && x.Boss2 is not null)
                    counted++;
                rows.Add(MarkRow(x, p2Char));
            }
        }

        var header = new ReplayDetailHeader
        {
            ReplayId = rid,
            SessionId = sid,
            Section = section,
            Mode = mode,
            Difficulty = difficulty,
            PlayedAt = playedAt,
            PlayedAtHasTime = hasTime,
            IsRecording = haveSession && status == "running",
            P1Character = p1Char,
            P2Character = p2Char,
            Own = own,
            P1Name = ReplayListQuery.ResolveSideName(section, 1, p1NameRaw, playerName, own, p1Control,
                                                     humanSide),
            P2Name = ReplayListQuery.ResolveSideName(section, 2, p2NameRaw, playerName, own, p2Control,
                                                     humanSide),
            MatchMode = matchMode,
            RoundCount = rows.Count,
            TotalFrames = anyFrames ? totalFrames : null,
        };

        return new ReplayDetail
        {
            Header = header,
            Rows = rows,
            LinkCount = links.Count,
            CountedRounds = counted,
            // 推測の紐付けを外したときはその理由を先に出す。「マッチがない」とだけ出すと紐付けがあるのに使わなかったことが伝わらない
            Status = markRounds.Count > 0
                // 印から作った表は走査した値と取り違えないように断り書きを付ける
                ? (linkNote is null ? L.T(MarkNote) : linkNote + L.T(MarkNote))
                : linkNote ?? (sid is null
                    // 空の表だけを出すと「ラウンドが1つもない対戦」に見えるので理由も出す
                    ? L.T("このリプレイに紐付いたマッチがないため、ラウンド表を表示できません。")
                    : rows.Count == 0
                        ? L.T("このマッチにはラウンドの記録がありません。")
                        : null),
        };
    }

    /// <summary>印から作ったラウンド表に付ける断り書き。</summary>
    public const string MarkNote =
        "未走査のため、ラウンド表はHiganRToolの印（リプレイの末尾）をもとに表示しています。"
        + "ステージ・戦闘曲・クイックは印に含まれないため — と表示します。";

    /// <summary>印の1ラウンドをMatchのラウンド表の1行にする。</summary>
    /// <remarks>
    /// 印にない値（ステージ・戦闘曲・クイック・区間スコア・クリアボーナス・残機）はnullにする。
    /// 残ライフは印でも0〜10とみなす。表示するときに走査した値と同じく半分にする。走査した値と単位が同じかは未確認。
    /// 時間（<c>frames</c>）は数え始めと数え終わりが走査した値と違う可能性がある（未確認）。
    /// <c>RoundRecordId</c>には<c>-round_no</c>を入れる。<c>rounds</c>にある番号と重ならないようにするため。マッチがないのでこの行から被弾窓は開けない。
    /// </remarks>
    private static ReplayDetailRow MarkRow(MarkMatchRound x, int? p2Char) => new()
    {
        Section = ReplaySection.Match,
        RoundRecordId = -x.No,
        StageRecordId = null,
        StageNumber = null,
        RoundNumber = x.No,
        Opponent = p2Char,
        FieldId = null,
        BattleBgmId = null,
        EndScore = x.Score1,
        SegmentScore = null,
        ClearBonus = null,
        Lives = null,
        Life1Raw = x.Life1,
        Life2Raw = x.Life2,
        Frames = x.Frames,
        WinnerSide = x.Winner,
        P1 = new SideCounters(x.Card1, null, null, x.Boss1, x.Rev1),
        P2 = new SideCounters(x.Card2, null, null, x.Boss2, x.Rev2),
    };

    /// <summary>「ファイルの場所」の表の行を画面に出す順に読む。</summary>
    /// <remarks>マッチが分かればマッチに紐付くリプレイをすべて返す。リプレイしか分からなければそのリプレイだけを返す。どちらもnullなら空。</remarks>
    public static List<ReplayFileRow> LoadFiles(AnalysisDb db, long? replayId, long? sessionId)
    {
        var rows = new List<ReplayFileRow>();
        var (sql, arg) = sessionId is long sid ? (SqlFiles, sid)
                       : replayId is long rid ? (SqlFilesByReplay, rid)
                       : (null, 0L);
        if (sql is null) return rows;

        TrackerDb.ForEachRow(db, sql, [arg], r => rows.Add(new ReplayFileRow
        {
            ReplayId = r.GetInt64(0),
            FullPath = TrackerDb.StringOrNull(r, 1),
            Source = TrackerDb.StringOrNull(r, 2),
            IsCurrent = TrackerDb.Int32OrNull(r, 3),
            Confidence = TrackerDb.DoubleOrNull(r, 4),
            DecodeStatus = TrackerDb.StringOrNull(r, 5),
        }));
        return rows;
    }

    // 読み出し

    private sealed record StageRow(long StageRecordId, int? StageNumber, int? Opponent,
                                   long? ScoreAtStart, long? ScoreAtEnd, double? LivesAtEnd,
                                   int? WinnerSide, string? Status, long? ClearBonus,
                                   int? FieldId, int? BattleBgmId);

    private sealed record RoundRow(long RoundRecordId, long? StageRecordId, int? RoundNumber,
                                   int? Frames, int? WinnerSide, string? Status,
                                   long? Score1AtStart, long? Score1AtEnd, long? Score2AtEnd,
                                   int? Life1RawAtEnd, int? Life2RawAtEnd, double? Lives1AtEnd);

    private sealed record RoundCounters(SideCounters P1, SideCounters P2);

    /// <summary>カードなどの回数をラウンドに割り当てた結果。</summary>
    /// <remarks>
    /// <paramref name="SpellRounds"/>と<paramref name="BossRounds"/>はLayer 0で見分けたクイックをラウンドに割り当てるのに使う。
    /// Layer 0で<c>spell_attacks</c> / <c>boss_attacks</c>が増えたtickと本体DBの<c>SPELL_ATTACK</c> / <c>BOSS_ATTACK</c>はどちらも時刻順で1対1に対応する。そのためk番目どうしを同じ発動とみなせる。
    /// Layer 0からもラウンドの区切りを探すと区切りの判定が2通りになるので行わない。
    /// </remarks>
    /// <param name="Rows">ラウンドと同じ並びの回数。</param>
    /// <param name="SpellRounds">k番目の<c>SPELL_ATTACK</c>が何番目のラウンドで起きたか（どちらも0始まり）。配列の0が1P、1が2P。</param>
    /// <param name="BossRounds"><c>BOSS_ATTACK</c>について<paramref name="SpellRounds"/>と同じもの。</param>
    private sealed record Folded(RoundCounters?[] Rows, List<int>[] SpellRounds, List<int>[] BossRounds);

    private static Dictionary<long, StageRow> LoadStages(AnalysisDb db, long sessionId)
    {
        var map = new Dictionary<long, StageRow>();
        TrackerDb.ForEachRow(db, SqlStages, [sessionId], r =>
        {
            var id = r.GetInt64(0);
            map[id] = new StageRow(id,
                                   TrackerDb.Int32OrNull(r, 1),
                                   TrackerDb.Int32OrNull(r, 2),
                                   TrackerDb.Int64OrNull(r, 3),
                                   TrackerDb.Int64OrNull(r, 4),
                                   TrackerDb.DoubleOrNull(r, 5),
                                   TrackerDb.Int32OrNull(r, 6),
                                   TrackerDb.StringOrNull(r, 7),
                                   TrackerDb.Int64OrNull(r, 8),
                                   TrackerDb.Int32OrNull(r, 9),
                                   TrackerDb.Int32OrNull(r, 10));
        });
        return map;
    }

    private static List<RoundRow> LoadRounds(AnalysisDb db, long sessionId)
    {
        var list = new List<RoundRow>();
        TrackerDb.ForEachRow(db, SqlRounds, [sessionId], r =>
            list.Add(new RoundRow(r.GetInt64(0),
                                  TrackerDb.Int64OrNull(r, 1),
                                  TrackerDb.Int32OrNull(r, 2),
                                  TrackerDb.Int32OrNull(r, 3),
                                  TrackerDb.Int32OrNull(r, 4),
                                  TrackerDb.StringOrNull(r, 5),
                                  TrackerDb.Int64OrNull(r, 6),
                                  TrackerDb.Int64OrNull(r, 7),
                                  TrackerDb.Int64OrNull(r, 8),
                                  TrackerDb.Int32OrNull(r, 9),
                                  TrackerDb.Int32OrNull(r, 10),
                                  TrackerDb.DoubleOrNull(r, 11))));
        return list;
    }

    /// <summary>カード・ボス・リバサの回数をラウンドごとに数える。</summary>
    /// <remarks>
    /// イベントの<c>value</c>はマッチを通した累計なので使わない。イベントの件数を数える。
    /// <c>ROUND_COMPLETED</c>の数が<c>rounds</c>の行数と違うマッチは全ラウンドを「分からない」にする。前から順に当てるとずれた回数を正しい値のように出してしまうため。
    /// </remarks>
    /// <returns>数えられなければnull。</returns>
    private static Folded? FoldCounters(AnalysisDb db, long sessionId, List<RoundRow> rounds)
    {
        var events = new List<RoundEvent>();
        TrackerDb.ForEachRow(db, SqlCounterEvents, [sessionId],
                   r => events.Add(new RoundEvent(r.GetString(1), TrackerDb.Int32OrNull(r, 2))));
        var fold = RoundEventFold.Of(events);

        // 最後のROUND_COMPLETEDより後の攻撃はどのラウンドのものか決められない
        if (fold.HasResidue) return null;
        if (!fold.AnyAttack && fold.Rounds.Count == 0) return null;
        if (fold.Rounds.Count != rounds.Count) return null;

        var outRows = new RoundCounters?[rounds.Count];
        for (var i = 0; i < rounds.Count; i++)
        {
            var b = fold.Rounds[i];
            outRows[i] = new RoundCounters(
                // クイックは本体DBに記録がない。ここではnullにして後でWithQuickがLayer 0から数えた値を入れる
                new SideCounters(b[0], null, null, b[1], b[2]),
                new SideCounters(b[3], null, null, b[4], b[5]));
        }
        return new Folded(outRows, [.. fold.SpellRounds.Select(l => l.ToList())],
                          [.. fold.BossRounds.Select(l => l.ToList())]);
    }

    /// <summary>クイックの回数をラウンドとサイドごとに数える。</summary>
    /// <remarks>
    /// Layer 0の発動と本体DBのイベントはk番目どうしを対応させる。数が違うと対応がずれるのでそのマッチは全体を「分からない」にする。
    /// クイックかを決められない発動があるとそのラウンドのそのサイドだけをnullにする。ゲージの減り方がどのカードの消費量とも合わない発動は決められない。被弾によるゲージの加算と同じtickで発動すると減る前の値として加算前の値が記録されて合わないことがある。
    /// クイックのC4はカードではなくボスの回数に入るのでカードとボスを別々に数える。
    /// </remarks>
    /// <returns>Layer 0を読めないか、数が合わなければnull。</returns>
    private static QuickTable? FoldQuick(Folded? folded, QuickCards.SessionMarks? marks)
    {
        if (folded is null || marks is null) return null;
        var rounds = folded.Rows.Length;
        for (var side = 1; side <= 2; side++)
        {
            // 片方の記録が欠けている。前から順に当てると別のラウンドの発動として数えてしまう
            if (marks.Side(side).Count != folded.SpellRounds[side - 1].Count) return null;
            if (marks.BossSide(side).Count != folded.BossRounds[side - 1].Count) return null;
        }

        var card = FoldOne(rounds, marks.Side, folded.SpellRounds);
        var boss = FoldOne(rounds, marks.BossSide, folded.BossRounds);
        if (card is null || boss is null) return null;
        return new QuickTable(card, boss);
    }

    /// <summary>カードかボスの一方についてクイックの回数の表を作る。位置は<c>[ラウンド, サイド - 1]</c>。</summary>
    private static int?[,]? FoldOne(int rounds, Func<int, IReadOnlyList<bool?>> marksOf,
                                    List<int>[] where)
    {
        var outCells = new int?[rounds, 2];
        for (var i = 0; i < rounds; i++)
        {
            outCells[i, 0] = 0;
            outCells[i, 1] = 0;
        }
        for (var side = 1; side <= 2; side++)
        {
            var mark = marksOf(side);
            var at = where[side - 1];
            for (var k = 0; k < mark.Count; k++)
            {
                var round = at[k];
                if (round < 0 || round >= rounds) return null;   // 割り当て先のラウンドがない
                if (mark[k] is not bool quick)
                {
                    outCells[round, side - 1] = null;            // クイックか決められない発動があるのでこのマスは不明にする
                    continue;
                }
                if (quick && outCells[round, side - 1] is int n) outCells[round, side - 1] = n + 1;
            }
        }
        return outCells;
    }

    /// <summary>クイックの回数。<paramref name="Card"/>はカードの分、<paramref name="Boss"/>はボスの分（クイックのC4）。</summary>
    private sealed record QuickTable(int?[,] Card, int?[,] Boss);

    /// <summary>クイックの回数を入れた値を返す。数えられていなければ<paramref name="counters"/>のまま返す。</summary>
    private static SideCounters WithQuick(SideCounters counters, QuickTable? quick, int round, int side)
    {
        if (quick is null || round < 0 || round >= quick.Card.GetLength(0)) return counters;
        // カードかボスの回数が「—」のマスにその内訳のクイックだけを出さない
        if (counters.Spell is null || counters.Boss is null) return counters;
        return counters with
        {
            QuickSpell = quick.Card[round, side - 1],
            QuickBoss = quick.Boss[round, side - 1],
        };
    }

    /// <summary>Layer 0からマッチのクイックの並びを読む。</summary>
    /// <returns>読めなければnull。空の並びを返すと「クイックが0回」と区別できないため。</returns>
    private static QuickCards.SessionMarks? LoadQuickMarks(string? layer0Path, long sessionId)
    {
        // PathsはWindows専用の型なのでOSの判定がないとCA1416の警告になる
        var path = !string.IsNullOrEmpty(layer0Path) ? layer0Path
                   : OperatingSystem.IsWindows() ? TH09.Settings.Paths.Default.Layer0Db
                   : null;
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        try
        {
            using var l0 = new AnalysisDb(path);
            if (!l0.HasTable("session_ticks")) return null;
            return QuickCards.Load(l0, sessionId);
        }
        catch (Exception)
        {
            // Layer 0を読めなくてもほかの列は本体DBだけで表示できるので例外を外へ出さない
            return null;
        }
    }

    /// <summary>面の最後のラウンドか。</summary>
    /// <remarks>同じ面のラウンドが<c>round_record_id</c>の順で続いている前提で次の行の面だけを見る。続いていないと終了スコアを別の面から取ってしまう。</remarks>
    private static bool IsLastOfStage(List<RoundRow> rounds, int index)
        => index + 1 >= rounds.Count || rounds[index + 1].StageRecordId != rounds[index].StageRecordId;

    private static IEnumerable<(RoundRow Row, int Index)> WithIndex(List<RoundRow> rounds)
    {
        for (var i = 0; i < rounds.Count; i++) yield return (rounds[i], i);
    }

    private static bool SessionExists(AnalysisDb db, long sessionId)
    {
        var found = false;
        TrackerDb.ForEachRow(db, "SELECT 1 FROM sessions WHERE session_id = $0", [sessionId], _ => found = true);
        return found;
    }

    /// <summary>nullをSQLのNULLとして渡せる形にする。</summary>
    private static object Box(long? v) => v is long x ? x : DBNull.Value;
}
