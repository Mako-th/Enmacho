using System.Globalization;

namespace TH09.Shell.Data;

/// <summary>履歴タブの表示種別。</summary>
/// <remarks>
/// 走査をすると履歴がリプレイ再生で埋まるので分けて表示する。
/// 選んだ種別は保存しない。起動するたびに実プレイに戻る。
/// </remarks>
internal enum HistoryKind
{
    /// <summary>実プレイ（<c>execution_type</c>が<c>Replay Playback</c>以外）。</summary>
    LivePlay,

    ReplayPlayback,

    All,
}

/// <summary>履歴タブの並べ替えの鍵。列と1対1。</summary>
internal enum HistorySortKey
{
    /// <summary>Session ID（既定。大きいほど新しい）。</summary>
    SessionId,
    StartedAt,
    Mode,
    Difficulty,
    P1Character,
    P2Character,
    Lives,
    Score,
    /// <summary>マッチ全体の時間。</summary>
    Time,
    /// <summary>結果。Story / Extraは到達した面とラウンド、Matchは勝ったサイドとラウンド数。</summary>
    Result,
    Status,
    HasReplay,
    /// <summary>種別。<see cref="RecordKind"/>の順に並べる。</summary>
    Kind,
}

/// <summary>履歴の表の列。</summary>
/// <remarks>並べ替えの鍵の型が違うのでリプレイの表の<see cref="ReplayColumn"/>とは別の型にしている。マス（<see cref="ReplayCell"/>）と描き方（<see cref="CellStyle"/>）は共通。</remarks>
/// <param name="Label">見出し。</param>
/// <param name="Key">並べ替えの鍵。<c>null</c>なら並べ替えられない列。</param>
/// <param name="Body">並べ替えの印を除いた幅。</param>
/// <param name="RightAligned">右に寄せるか。数字の列で使う。</param>
/// <param name="Style">マスの描き方。</param>
internal sealed record HistoryColumn(string Label, HistorySortKey? Key, double Body,
                                     bool RightAligned = false, CellStyle Style = CellStyle.Normal)
{
    /// <summary>列の幅。並べ替えられる列では並べ替えの印の幅を足す。見出しもマスもこの値を使う。</summary>
    public double Width => Body + (IsSortable ? Data.SortMark.SeatWidth : 0);

    public bool IsSortable => Key is not null;
}

/// <summary>履歴の表の列の一覧。見出しもマスもこの表から作るので列の順序や幅を変えるときはこの表を直す。</summary>
/// <remarks>幅はマスの左右の余白20px（<c>TextBlock.cell</c>の<c>Padding="10,3"</c>）を含む。Avaloniaの幅は余白を含むので文字の幅だけにすると入りきらない。</remarks>
internal static class HistoryColumns
{
    public static readonly HistoryColumn[] All =
    [
        new("ID", HistorySortKey.SessionId, 70, RightAligned: true, Style: CellStyle.Muted),
        new("開始日時", HistorySortKey.StartedAt, 180, Style: CellStyle.Muted),
        new("Mode", HistorySortKey.Mode, 90),
        new("難易度", HistorySortKey.Difficulty, 95),
        new("1P", HistorySortKey.P1Character, 115, Style: CellStyle.P1),
        new("2P", HistorySortKey.P2Character, 115, Style: CellStyle.P2),
        new("最終残機", HistorySortKey.Lives, 100, RightAligned: true),
        new("最終スコア", HistorySortKey.Score, 140, RightAligned: true),
        // 時間と結果はどのモードでも値が入る。最終残機と最終スコアはStory / Extraだけ。結果の幅は「1P 12-10」が入る大きさ
        new("時間", HistorySortKey.Time, 70, RightAligned: true),
        new("結果", HistorySortKey.Result, 100),
        new("状態", HistorySortKey.Status, 100),
        new("Replay", HistorySortKey.HasReplay, 85),
        new(RecordKinds.Header, HistorySortKey.Kind, RecordKinds.Width, Style: CellStyle.Muted),
    ];
}

/// <summary>履歴タブの1行（1マッチ）。</summary>
/// <remarks>
/// 画面に出す文字と並べ替えに使う値を別々に持つ。
/// <see cref="IsProtected"/>のほかは作った後に変わらず、変更通知は出さない。
/// </remarks>
internal sealed class HistoryRow
{
    /// <summary><c>sessions.session_id</c>。詳細ビューを開く鍵。</summary>
    public required long SessionId { get; init; }

    /// <summary><c>sessions.started_at</c>の文字列（ISO 8601）。走査したマッチでは走査した時刻になるので並べ替えには<see cref="SortAt"/>を使う。</summary>
    /// <remarks>時差はどれも<c>+09:00</c>の前提。並べ替えでは時差を無視するので違う時差の記録が混ざると順序が正しくなくなる。</remarks>
    public required string? StartedAtRaw { get; init; }

    /// <summary>マッチの日時。リプレイが紐付いていればリプレイの日時、なければ<c>started_at</c>になる（<see cref="SessionWhen"/>）。</summary>
    public required SessionWhenValue When { get; init; }

    /// <summary>並べ替えに使う日時。時刻が分からなければ0時になる。</summary>
    public DateTime? SortAt => When.At;

    /// <summary>画面に出す開始日時。リプレイの日時で時刻が分からなければ日付だけを出す。</summary>
    public string StartedAtText
    {
        get
        {
            if (When.FromReplay)
                return When.At is DateTime t
                    ? t.ToString(When.HasTime ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : ReplayFormat.Missing;
            if (StartedAtRaw is not string s || s.Length == 0) return ReplayFormat.Missing;
            // 秒より後ろ（小数と時差）は出さない
            var head = s.Length >= 19 ? s[..19] : s;
            return head.Replace('T', ' ');
        }
    }

    /// <summary><c>sessions.status</c>（<c>completed</c> / <c>running</c>など）。</summary>
    /// <remarks>画面にも訳さずに出す。本体DBの値と見比べられるようにするため。</remarks>
    public required string? Status { get; init; }

    public string StatusText => Status ?? ReplayFormat.Missing;

    /// <summary><c>session_metadata.game_mode</c>。0 = Story、1 = Extra、2 = Match。</summary>
    public required int? GameMode { get; init; }

    public string ModeText => ReplayLabels.Mode(GameMode);

    /// <summary>StoryかExtraか。</summary>
    /// <remarks>Matchには残機がなく通しのスコアも出ないので最終残機と最終スコアは「—」にする。</remarks>
    public bool IsStory => GameMode is 0 or 1;

    /// <summary><c>session_metadata.difficulty</c>。</summary>
    public required int? Difficulty { get; init; }

    public string DifficultyText => ReplayLabels.Difficulty(Difficulty);

    /// <summary><c>session_metadata.p1_character</c>。</summary>
    public required int? P1Character { get; init; }

    /// <summary><c>session_metadata.p2_character</c>。</summary>
    public required int? P2Character { get; init; }

    public string P1CharacterText => ReplayLabels.Character(P1Character);

    /// <summary>2Pのキャラ名。Story / Extraでは「—」にする。</summary>
    public string P2CharacterText => IsStory ? ReplayFormat.Missing : ReplayLabels.Character(P2Character);

    /// <summary><c>session_metadata.execution_type</c>（<c>Live Play</c> / <c>Network Play (Adonis)</c> / <c>Replay Playback</c>）。</summary>
    public required string? ExecutionType { get; init; }

    /// <summary>リプレイを再生した記録か。表示種別の絞り込みに使う。<c>execution_type</c>が空なら実プレイとみなす。</summary>
    public bool IsReplayPlayback
        => string.Equals(ExecutionType, HistoryLabels.ReplayPlaybackType, StringComparison.Ordinal);

    /// <summary>リプレイが紐付いているか（<c>session_replays</c>に行があるか）。</summary>
    public required bool HasReplay { get; init; }

    public string HasReplayText => HasReplay ? L.T("有") : L.T("無", ctx: "replay");

    /// <summary>種別（<see cref="RecordKinds.Of"/>）。</summary>
    /// <remarks><see cref="ExecutionType"/>では決めない。リプレイを再生した記録でもリプレイが紐付いていなければ<see cref="RecordKind.SessionOnly"/>になる。</remarks>
    public required RecordKind Kind { get; init; }

    public string KindText => L.T(RecordKinds.Text(Kind));

    /// <summary>紐付いたリプレイの<c>replay_id</c>。複数あればいちばん小さいもの。なければ<c>null</c>。</summary>
    public required long? ReplayId { get; init; }

    /// <summary>紐付いたリプレイの本数。</summary>
    public required int ReplayCount { get; init; }

    /// <summary>紐付いたリプレイがリプレイタブに出るかどうか。</summary>
    /// <remarks><see cref="HasReplay"/>は紐付けの行だけを見るので<c>replays</c>の行が消えていても<c>true</c>になる。この値は<c>replays</c>の行も残っているかどうかを見る。</remarks>
    public required bool InReplayTab { get; init; }

    /// <summary>最終残機。最後の面の<c>lives_at_end</c>を使い、値がなければ最後のラウンドの<c>lives_1_at_end</c>を使う。</summary>
    public required double? FinalLives { get; init; }

    /// <summary>画面に出す最終残機。Story / Extra以外では「—」にする。</summary>
    public string FinalLivesText
        => IsStory && FinalLives is not null ? ReplayFormat.Lives(FinalLives) : ReplayFormat.Missing;

    /// <summary>最終スコア。すべての面の<c>score_at_end</c>の最大を使い、値がなければ最後のクリアボーナスの<c>score_after_bonus</c>を使う。</summary>
    public required long? FinalScore { get; init; }

    /// <summary>画面に出す最終スコア。Story / Extra以外では「—」にする。</summary>
    public string FinalScoreText
        => IsStory && FinalScore is long v
           ? v.ToString("N0", CultureInfo.InvariantCulture) : ReplayFormat.Missing;

    /// <summary>マッチ全体の時間（フレーム数、60fps）。<c>rounds.duration_frames</c>の合計で、値の入ったラウンドがなければ<c>null</c>。</summary>
    public required long? TotalFrames { get; init; }

    public string TotalTimeText => ReplayFormat.Frames(TotalFrames);

    /// <summary>到達した面（<see cref="ReplayListQuery.ResolveReachStage"/>）。画面に出すのはStory / Extraだけ。</summary>
    public required int? ReachStage { get; init; }

    /// <summary>到達した面の最後のラウンド番号。</summary>
    public required int? ReachRound { get; init; }

    /// <summary>Matchで勝ったサイド（1 / 2）。最初の面の<c>winner_side</c>。中断や記録中で決まっていなければ<c>null</c>。</summary>
    public required int? WinnerSide { get; init; }

    /// <summary>1Pが取ったラウンドの数。</summary>
    public required int Rounds1Won { get; init; }

    /// <summary>2Pが取ったラウンドの数。</summary>
    public required int Rounds2Won { get; init; }

    /// <summary>Matchで勝ったサイドが決まっているか。</summary>
    private bool HasMatchWinner => GameMode == 2 && WinnerSide is 1 or 2;

    /// <summary>結果の先頭でサイドの色を付ける部分（<c>1P</c> / <c>2P</c>）。なければ空。</summary>
    public string ResultLead => HasMatchWinner ? WinnerSide + "P" : "";

    /// <summary>画面に出す結果。Story / Extraは到達した面とラウンド（<c>S9R2</c>）。Matchは勝ったサイドとラウンド数（<c>1P 2-1</c>。勝った側が先）で、決まっていなければ「—」。</summary>
    public string ResultText
    {
        get
        {
            if (IsStory) return ReplayFormat.Reach(ReachStage, ReachRound);
            if (!HasMatchWinner) return ReplayFormat.Missing;
            var (won, lost) = WinnerSide == 1 ? (Rounds1Won, Rounds2Won) : (Rounds2Won, Rounds1Won);
            return ResultLead + " " + won.ToString(CultureInfo.InvariantCulture)
                   + "-" + lost.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>結果の列の並べ替えに使う値。値がなければ<c>null</c>。</summary>
    /// <remarks>
    /// Story / Extraは「面 × 100 + ラウンド」。
    /// Matchはサイド・勝ったラウンド数・負けたラウンド数の順に比べられる値にする。<see cref="MatchResultBase"/>を足してStory / Extraの後ろにまとめる。
    /// </remarks>
    public long? ResultOrder
    {
        get
        {
            if (IsStory) return ReplayFormat.ReachOrder(ReachStage, ReachRound);
            if (!HasMatchWinner) return null;
            var (won, lost) = WinnerSide == 1 ? (Rounds1Won, Rounds2Won) : (Rounds2Won, Rounds1Won);
            return MatchResultBase + (long)WinnerSide!.Value * 1_000_000 + (long)won * 1_000 + lost;
        }
    }

    // Story / Extraの値（面は9までで、最大でも数千）より大きければよい
    private const long MatchResultBase = 100_000_000;

    /// <summary>整理で消さないマッチか（自己ベストの記録と走査した記録）。画面では行の背景に薄く色を付ける。</summary>
    /// <remarks>一覧とは別に調べるので行を作った後に<see cref="HistoryQuery.Read"/>が入れる。</remarks>
    public bool IsProtected { get; set; }

    /// <summary>内容が同じ行か。同じなら画面の行を置き換えない。</summary>
    /// <remarks>項目を増やしたらこの比較にも足す。漏れると画面に古い値が残る。</remarks>
    public bool SameAs(HistoryRow o)
        => SessionId == o.SessionId && StartedAtRaw == o.StartedAtRaw && When == o.When
           && Status == o.Status && GameMode == o.GameMode && Difficulty == o.Difficulty
           && P1Character == o.P1Character && P2Character == o.P2Character && ExecutionType == o.ExecutionType
           && HasReplay == o.HasReplay && Kind == o.Kind && ReplayId == o.ReplayId
           && ReplayCount == o.ReplayCount && InReplayTab == o.InReplayTab && FinalLives == o.FinalLives
           && FinalScore == o.FinalScore && TotalFrames == o.TotalFrames && ReachStage == o.ReachStage
           && ReachRound == o.ReachRound && WinnerSide == o.WinnerSide && Rounds1Won == o.Rounds1Won
           && Rounds2Won == o.Rounds2Won && IsProtected == o.IsProtected;

    /// <summary>記録中でまだ値が確定していない行か。画面では行全体を薄い文字にする。</summary>
    public bool IsRecordless => string.Equals(Status, "running", StringComparison.Ordinal);

    private ReplayCell[]? _cells;

    /// <summary>この行のマス。<see cref="HistoryColumns.All"/>と同じ順に並ぶ。</summary>
    public IReadOnlyList<ReplayCell> Cells
    {
        get
        {
            if (_cells is not null) return _cells;
            var cols = HistoryColumns.All;
            var cells = new ReplayCell[cols.Length];
            for (var i = 0; i < cols.Length; i++)
                cells[i] = new ReplayCell(Text(cols[i].Key), cols[i].Width, cols[i].RightAligned, cols[i].Style);
            // Matchの結果は先頭の「1P」「2P」だけをサイドの色で描く
            if (ResultLead.Length > 0)
            {
                var at = Array.FindIndex(cols, c => c.Key == HistorySortKey.Result);
                cells[at] = cells[at] with { LeadSide = WinnerSide!.Value, LeadLength = ResultLead.Length };
            }
            return _cells = cells;
        }
    }

    /// <summary>列に出す文字。</summary>
    public string Text(HistorySortKey? key) => key switch
    {
        HistorySortKey.SessionId => SessionId.ToString(CultureInfo.InvariantCulture),
        HistorySortKey.StartedAt => StartedAtText,
        HistorySortKey.Mode => ModeText,
        HistorySortKey.Difficulty => DifficultyText,
        HistorySortKey.P1Character => P1CharacterText,
        HistorySortKey.P2Character => P2CharacterText,
        HistorySortKey.Lives => FinalLivesText,
        HistorySortKey.Score => FinalScoreText,
        HistorySortKey.Time => TotalTimeText,
        HistorySortKey.Result => ResultText,
        HistorySortKey.Status => StatusText,
        HistorySortKey.HasReplay => HasReplayText,
        HistorySortKey.Kind => KindText,
        _ => "",
    };
}

/// <summary>履歴タブだけで使う表示名。ほかの表示名は<see cref="ReplayLabels"/>にある。</summary>
internal static class HistoryLabels
{
    // 記録するときにsession_metadata.execution_typeに書く文字列と同じにする
    public const string ReplayPlaybackType = "Replay Playback";

    /// <summary>表示種別の名前。</summary>
    public static string Kind(HistoryKind kind) => kind switch
    {
        HistoryKind.LivePlay => L.T("実プレイ"),
        HistoryKind.ReplayPlayback => L.T("リプレイ再生"),
        _ => L.T("すべて"),
    };

}
