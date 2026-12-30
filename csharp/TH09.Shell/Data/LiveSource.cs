using System.Globalization;
using System.Text;

namespace TH09.Shell.Data;

// プレイタブと配信パネルの本文を作る。開発者版の監視モードの値はDev/Data/MonitorFeed.csにある

/// <summary>プレイタブか配信パネルの本文。</summary>
/// <param name="Rows">画面に出す行。</param>
/// <param name="SessionId">元にしたマッチのID。マッチが1件もなければ<c>null</c>。</param>
/// <param name="Running">元にしたマッチがまだ終わっていないか。</param>
internal sealed record PlayProgress(IReadOnlyList<PlayTextLine> Rows, long? SessionId, bool Running)
{
    /// <summary>行の文字だけを取り出したもの。</summary>
    public IReadOnlyList<string> Lines => [.. Rows.Select(r => r.Text)];

    /// <summary>全部の行を改行でつないだもの。</summary>
    public string Text => string.Join("\n", Lines);
}

/// <summary>面やラウンドの下に挟むSB / PB / Target / WRのブロック。</summary>
/// <remarks>
/// 行は<c>StreamCompareFormat.ComposeBlocks</c>が<c>TH09.Record.StreamBests</c>の値から作る。
/// <see cref="PlayLiveQuery"/>は<c>TH09.Record</c>を参照しないので呼び出し側が作って渡す。
/// </remarks>
/// <param name="Stage">挟む面の番号。Matchでは<c>null</c>。</param>
/// <param name="Round">ラウンドの下に挟むならその番号。面の終わりかMatchの終わりに挟むなら<c>null</c>。</param>
/// <param name="Lines">挟む行。字下げは入れない。</param>
internal sealed record PlayInsertBlock(long? Stage, long? Round, IReadOnlyList<PlayTextLine> Lines);

/// <summary>プレイタブと配信パネルの本文を、本体DBのいちばん新しいマッチから作る。</summary>
/// <remarks>共有メモリは読まない。プレイ中の値も監視の子が本体DBに書いた行から出す。</remarks>
internal static class PlayLiveQuery
{
    /// <summary>いちばん新しいマッチを読むSQL。</summary>
    private const string SessionSql = """
        SELECT s.session_id, s.status, m.game_mode, m.difficulty,
               m.p1_character, m.p2_character, m.execution_type
          FROM sessions s
          LEFT JOIN session_metadata m USING(session_id)
         ORDER BY s.session_id DESC LIMIT 1
        """;

    private const string StagesSql = """
        SELECT stage_record_id, stage_number, opponent_character, score_at_end, clear_bonus_id
          FROM stages WHERE session_id=$0 ORDER BY stage_record_id
        """;

    private const string RoundsSql = """
        SELECT stage_record_id, status, duration_frames, winner_side,
               score_1_at_start, life_1_raw_at_end, life_2_raw_at_end
          FROM rounds WHERE session_id=$0 ORDER BY round_record_id
        """;

    private const string BonusSql = """
        SELECT clear_bonus_id, stage_index, total_bonus, score_after_bonus
          FROM clear_bonuses WHERE session_id=$0 ORDER BY clear_bonus_id
        """;

    /// <summary>マッチに紐付いたリプレイのパスを1つ読むSQL。いまの置き場所（<c>is_current</c>）を優先する。</summary>
    private const string ReplaySql = """
        SELECT p.full_path
          FROM session_replays sr JOIN replay_paths p USING(replay_id)
         WHERE sr.session_id=$0
         ORDER BY p.is_current DESC, p.replay_path_id DESC LIMIT 1
        """;

    /// <summary>プレイタブの罫線の文字数。</summary>
    public const int RuleWidth = 66;

    /// <summary>プレイタブの2行目からの字下げの文字数。</summary>
    public const int IndentWidth = 11;

    /// <summary>配信パネルの罫線の文字数。</summary>
    /// <remarks>幅480px（左右の余白16pxを除くと448px）にConsolasの18ptで入る上限。罫線がいちばん長い行になるようにしているので増やすと使える文字の大きさが小さくなる。</remarks>
    public const int NarrowRuleWidth = 30;

    /// <summary>配信パネルの字下げの文字数。</summary>
    public const int NarrowIndentWidth = 3;

    /// <summary><c>Stage</c>と<c>Round</c>の番号の文字数。</summary>
    /// <remarks>同じ幅にして、次に続く<c>相手:</c>と<c>Time:</c>の位置をそろえる。</remarks>
    public const int NumberColumnWidth = 3;

    /// <summary>マッチが1件もないときの文。</summary>
    public const string WaitingText = "マッチ待機中…";

    /// <summary>いちばん新しいマッチを読んで本文を作る。</summary>
    /// <param name="dots">「Now Playing」の後ろに付ける点の数（0〜3）。画面が更新のたびに変える。</param>
    /// <param name="narrow">配信パネルの幅で作るか。</param>
    /// <param name="blockLookup">マッチのIDからSB / PB / Target / WRのブロックを作る関数。<c>null</c>ならブロックを挟まない。</param>
    public static PlayProgress Load(TH09.Analysis.AnalysisDb db, int dots = 0, bool narrow = false,
                                    Func<long, IReadOnlyList<PlayInsertBlock>>? blockLookup = null)
    {
        long? sid = null;
        long? mode = null, difficulty = null, p1 = null, p2 = null;
        string status = "", execution = "";
        TrackerDb.ForEachRow(db, SessionSql, r =>
        {
            sid = r.GetInt64(0);
            status = r.GetString(1);
            mode = TrackerDb.Int64OrNull(r, 2);
            difficulty = TrackerDb.Int64OrNull(r, 3);
            p1 = TrackerDb.Int64OrNull(r, 4);
            p2 = TrackerDb.Int64OrNull(r, 5);
            execution = TrackerDb.StringOrNull(r, 6) ?? "";
        });
        if (sid is not long id)
            return new PlayProgress([new PlayTextLine(PlaySpan.Body(L.T(WaitingText)))], null, Running: false);

        var stages = new List<StageRow>();
        var rounds = new List<RoundRow>();
        var bonuses = new List<BonusRow>();
        string? replayPath = null;
        Query(db, StagesSql, id, r => stages.Add(new StageRow(
            r.GetInt64(0), TrackerDb.Int64OrNull(r, 1), TrackerDb.Int64OrNull(r, 2),
            TrackerDb.Int64OrNull(r, 3), TrackerDb.Int64OrNull(r, 4))));
        Query(db, RoundsSql, id, r => rounds.Add(new RoundRow(
            TrackerDb.Int64OrNull(r, 0), r.GetString(1), TrackerDb.Int64OrNull(r, 2),
            TrackerDb.Int64OrNull(r, 3), TrackerDb.Int64OrNull(r, 4),
            TrackerDb.Int64OrNull(r, 5), TrackerDb.Int64OrNull(r, 6))));
        Query(db, BonusSql, id, r => bonuses.Add(new BonusRow(
            r.GetInt64(0), TrackerDb.Int64OrNull(r, 1),
            TrackerDb.Int64OrNull(r, 2), TrackerDb.Int64OrNull(r, 3))));
        Query(db, ReplaySql, id, r => replayPath = TrackerDb.StringOrNull(r, 0));

        var blocks = blockLookup?.Invoke(id) ?? [];
        return new PlayProgress(
            ComposeRows(mode, difficulty, p1, p2, status, execution, stages, rounds, bonuses, replayPath,
                        dots, narrow, blocks),
            id, Running: status == TH09.Record.LiveProgress.Running);
    }

    /// <summary>マッチのIDを<c>$0</c>に入れてSQLを実行する。</summary>
    private static void Query(TH09.Analysis.AnalysisDb db, string sql, long sid,
                              Action<Microsoft.Data.Sqlite.SqliteDataReader> onRow)
    {
        using var cmd = db.Command(sql, sid);
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) onRow(reader);
    }

    internal sealed record StageRow(long StageRecordId, long? StageNumber, long? Opponent,
                                    long? ScoreAtEnd, long? ClearBonusId);

    internal sealed record RoundRow(long? StageRecordId, string Status, long? DurationFrames,
                                    long? WinnerSide, long? Score1AtStart,
                                    long? Life1RawAtEnd, long? Life2RawAtEnd);

    internal sealed record BonusRow(long ClearBonusId, long? StageIndex,
                                    long? TotalBonus, long? ScoreAfterBonus);

    /// <summary><see cref="ComposeRows"/>の文字だけを返す。</summary>
    public static IReadOnlyList<string> Compose(
        long? mode, long? difficulty, long? p1Character, long? p2Character,
        string status, string executionType,
        IReadOnlyList<StageRow> stages, IReadOnlyList<RoundRow> rounds,
        IReadOnlyList<BonusRow> bonuses, string? replayFullPath, int dots, bool narrow = false,
        IReadOnlyList<PlayInsertBlock>? blocks = null)
        => [.. ComposeRows(mode, difficulty, p1Character, p2Character, status, executionType,
                           stages, rounds, bonuses, replayFullPath, dots, narrow, blocks)
                  .Select(r => r.Text)];

    /// <summary>読み取った行から本文を作る。DBに触らないので作った行を渡して検査できる。</summary>
    /// <remarks>
    /// <paramref name="narrow"/>が<c>true</c>（配信パネル）のときは次の点が変わる。
    /// 罫線は30文字、字下げは3文字
    /// Matchの<c>Winner</c>と<c>life</c>、Storyの<c>Score</c>と<c>Clear Bonus</c>を2行に分ける。1行では幅が足りないため
    /// <c>Replay Saved</c>はファイル名だけ
    /// ブロックを字下げしない
    /// 色を決める役割（<see cref="PlayRole"/>）は行を組み立てるときに付ける。できあがった文字列を読んで付けると書式を変えたときに色がずれる。
    /// </remarks>
    public static IReadOnlyList<PlayTextLine> ComposeRows(
        long? mode, long? difficulty, long? p1Character, long? p2Character,
        string status, string executionType,
        IReadOnlyList<StageRow> stages, IReadOnlyList<RoundRow> rounds,
        IReadOnlyList<BonusRow> bonuses, string? replayFullPath, int dots, bool narrow = false,
        IReadOnlyList<PlayInsertBlock>? blocks = null)
    {
        var rule = narrow ? NarrowRuleWidth : RuleWidth;
        var lines = new List<PlayTextLine>();
        void Add(params PlaySpan[] spans) => lines.Add(new PlayTextLine(spans));

        Add(PlaySpan.Title(
            LiveFormat.ModeOrUnknown(mode) + " / " + LiveFormat.DifficultyOrUnknown(difficulty)
            + " / " + (executionType.Length > 0 ? executionType : "Live Play")));
        if (mode == 2)
            Add(PlaySpan.Label("1P: "), PlaySpan.Value(ReplayLabels.Character(ToInt(p1Character))),
                PlaySpan.Label("    2P: "), PlaySpan.Value(ReplayLabels.Character(ToInt(p2Character))));
        else
            Add(PlaySpan.Label("Player: "), PlaySpan.Value(ReplayLabels.Character(ToInt(p1Character))));
        Add(PlaySpan.Separator(new string('═', rule)));

        // clear_bonus_idで見つからなければ面の番号で探す
        var byId = new Dictionary<long, BonusRow>();
        var byStage = new Dictionary<long, BonusRow>();
        foreach (var b in bonuses)
        {
            byId[b.ClearBonusId] = b;
            if (b.StageIndex is long si) byStage[si + 1] = b;   // 同じ面が複数あれば後の行を使う
        }

        var pad = new string(' ', narrow ? NarrowIndentWidth : IndentWidth);
        // ブロックは面とラウンドの番号で探す。Matchの終わりのブロックは両方ともnull
        var blockByKey = new Dictionary<(long? Stage, long? Round), IReadOnlyList<PlayTextLine>>();
        if (blocks is not null)
            foreach (var b in blocks) blockByKey[(b.Stage, b.Round)] = b.Lines;
        // 配信パネルのブロックは罫線と同じ幅で作ってあるので字下げしない。プレイタブではScoreやDiffと同じ位置まで字下げする
        var blockPad = narrow ? "" : pad;
        void InsertBlock(long? stageKey, long? roundKey)
        {
            if (blockByKey.TryGetValue((stageKey, roundKey), out var blockLines))
                foreach (var bl in blockLines) lines.Add(bl.Indent(blockPad));
        }

        long checkpoint = 0;
        foreach (var stage in stages)
        {
            if (mode != 2)
                Add(PlaySpan.Label("Stage "),
                    PlaySpan.Value(Ljust(Str(stage.StageNumber), NumberColumnWidth)),
                    PlaySpan.Label(L.T(" 相手: ")),
                    PlaySpan.Value(ReplayLabels.Character(ToInt(stage.Opponent))));

            var stageRounds = rounds.Where(r => r.StageRecordId == stage.StageRecordId).ToList();
            BonusRow? bonus = null;
            if (stage.ClearBonusId is long cbid) byId.TryGetValue(cbid, out bonus);
            if (bonus is null && stage.StageNumber is long sn) byStage.TryGetValue(sn, out bonus);

            for (var index = 0; index < stageRounds.Count; index++)
            {
                var r = stageRounds[index];
                var number = index + 1;
                if (r.Status == "running")
                {
                    Add(PlaySpan.Label("Round "),
                        PlaySpan.Value(Ljust(number.ToString(CultureInfo.InvariantCulture), NumberColumnWidth)),
                        PlaySpan.Value(" Now Playing" + new string('.', Math.Max(0, dots))));
                }
                else if (mode == 2)
                {
                    Add(PlaySpan.Label("Round "),
                        PlaySpan.Value(Ljust(number.ToString(CultureInfo.InvariantCulture), NumberColumnWidth)),
                        PlaySpan.Label(" Time: "),
                        PlaySpan.Value(ReplayFormat.Frames(r.DurationFrames)));
                    // 配信パネルの幅（30文字）では1行に入らないので2行に分ける
                    var lifeValue = LiveFormat.Life(r.Life1RawAtEnd) + " - " + LiveFormat.Life(r.Life2RawAtEnd);
                    // 勝ったサイドが決まっていないラウンドは「P」を付けず「—」だけを出す
                    var winner = r.WinnerSide is long w ? Str(w) : ReplayFormat.Missing;
                    var winnerP = r.WinnerSide is long ? "P" : "";
                    if (narrow)
                    {
                        Add(PlaySpan.Body(pad), PlaySpan.Label("Winner: "),
                            PlaySpan.Value(winner + winnerP));
                        Add(PlaySpan.Body(pad), PlaySpan.Label("life: "), PlaySpan.Value(lifeValue));
                    }
                    else
                    {
                        Add(PlaySpan.Body(pad), PlaySpan.Label("Winner: "),
                            PlaySpan.Value(winner), PlaySpan.Label(winnerP + " | "),
                            PlaySpan.Label("life: "), PlaySpan.Value(lifeValue));
                    }
                }
                else
                {
                    Add(PlaySpan.Label("Round "),
                        PlaySpan.Value(Ljust(number.ToString(CultureInfo.InvariantCulture), NumberColumnWidth)),
                        PlaySpan.Label(" Time: "),
                        PlaySpan.Value(ReplayFormat.Frames(r.DurationFrames)));
                    var next = index + 1 < stageRounds.Count ? stageRounds[index + 1] : null;
                    if (next?.Score1AtStart is long roundScore)
                    {
                        Add(PlaySpan.Body(pad), PlaySpan.Label("Score: "),
                            PlaySpan.Value(LiveFormat.Grouped(roundScore)));
                        Add(PlaySpan.Body(pad), PlaySpan.Label("Diff:  "),
                            PlaySpan.Signed(LiveFormat.SignedGrouped(roundScore - checkpoint)));
                        checkpoint = roundScore;
                    }
                }
                InsertBlock(stage.StageNumber, (long)number);
            }

            if (mode != 2 && (stage.ScoreAtEnd is not null || bonus is not null))
            {
                var final = stage.ScoreAtEnd ?? bonus!.ScoreAfterBonus ?? 0;
                var clear = bonus?.TotalBonus ?? 0;
                // 配信パネルの幅では1行に入らないので2行に分ける
                if (narrow)
                {
                    Add(PlaySpan.Body(pad), PlaySpan.Label("Score: "),
                        PlaySpan.Value(LiveFormat.Grouped(final)));
                    Add(PlaySpan.Body(pad), PlaySpan.Label("Clear Bonus: "),
                        PlaySpan.Value(LiveFormat.Grouped(clear)));
                }
                else
                {
                    Add(PlaySpan.Body(pad), PlaySpan.Label("Score: "),
                        PlaySpan.Value(LiveFormat.Grouped(final)),
                        PlaySpan.Label(" | Clear Bonus: "),
                        PlaySpan.Value(LiveFormat.Grouped(clear)));
                }
                Add(PlaySpan.Body(pad), PlaySpan.Label("Diff:  "),
                    PlaySpan.Signed(LiveFormat.SignedGrouped(final - checkpoint)));
                checkpoint = final;
            }
            // 面の終わりのブロックは罫線の前に挟む。まだスコアの出ていない記録中の面でも挟む
            // Matchの終わりのブロックは1つだけなので最後の面の後ろに挟む
            if (mode != 2) InsertBlock(stage.StageNumber, null);
            else if (stage == stages[^1]) InsertBlock(null, null);
            Add(PlaySpan.Separator(new string('─', rule)));
        }

        if (replayFullPath is not null && status != "running")
        {
            var shown = DisplayPath(replayFullPath);
            Add(PlaySpan.Label("Replay Saved: "),
                PlaySpan.Value(narrow ? FileName(shown) : shown));
        }

        Add(PlaySpan.Separator(new string('═', rule)));
        Add(PlaySpan.Label("Status: "),
            PlaySpan.Value(status == "running" ? "Recording"
                           : status == "completed" ? "Completed"
                           : Title(status)));
        return lines;
    }

    /// <summary>画面に出すリプレイのパス。利用者の画面に絶対パスを出さないように、リプレイのフォルダから後ろだけにする。</summary>
    /// <remarks><c>replayautosavetest</c>・<c>replayautosave</c>・<c>replay_higanrtool</c>・<c>replay</c>の順にフォルダを探す。どれもなければファイル名だけにする。</remarks>
    public static string DisplayPath(string fullPath)
    {
        var parts = fullPath.Split(['/', Path.DirectorySeparatorChar],
                                   StringSplitOptions.RemoveEmptyEntries);
        var lower = parts.Select(x => x.ToLowerInvariant()).ToArray();
        foreach (var marker in new[] { "replayautosavetest", "replayautosave", "replay_higanrtool", "replay" })
        {
            var at = Array.IndexOf(lower, marker);
            if (at >= 0) return string.Join(Path.DirectorySeparatorChar, parts[at..]);
        }
        return parts.Length > 0 ? parts[^1] : fullPath;
    }

    /// <summary>パスの最後の名前。本体DBには<c>/</c>と<c>\</c>の両方が入りうるのでどちらでも区切る。</summary>
    public static string FileName(string path)
    {
        var at = path.LastIndexOfAny(['/', '\\']);
        return at >= 0 ? path[(at + 1)..] : path;
    }

    /// <summary>単語の先頭を大文字、残りを小文字にする。</summary>
    private static string Title(string s)
    {
        var sb = new StringBuilder(s.Length);
        var head = true;
        foreach (var ch in s)
        {
            if (char.IsLetter(ch))
            {
                sb.Append(head ? char.ToUpperInvariant(ch) : char.ToLowerInvariant(ch));
                head = false;
            }
            else { sb.Append(ch); head = true; }
        }
        return sb.ToString();
    }

    /// <summary>左に寄せて、幅に足りない分を空白で埋める。長くても切らない。</summary>
    private static string Ljust(string s, int width) => s.Length >= width ? s : s.PadRight(width);

    /// <summary>数の文字。<c>null</c>なら<c>None</c>と出す。</summary>
    private static string Str(long? v) => v is long i ? i.ToString(CultureInfo.InvariantCulture) : "None";

    private static int? ToInt(long? v) => v is long i ? (int)i : null;
}
