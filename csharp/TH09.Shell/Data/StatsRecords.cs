using System.Globalization;

namespace TH09.Shell.Data;

/// <summary>キャラ別記録の表の1列。</summary>
/// <param name="Label">見出しの日本語。英語の表を探す鍵にもなる。</param>
/// <param name="RightAligned">右寄せか。数の列は<c>true</c>。</param>
internal sealed record StatsRecordColumn(string Label, double Width, bool RightAligned)
{
    /// <summary>画面の言語にした見出し。</summary>
    public string Display => StatsText.Word(Label);
}

/// <summary>キャラ別記録の1マス。幅と寄せ方は列と同じ値にする。</summary>
internal sealed record StatsRecordCell(string Text, double Width, bool RightAligned);

/// <summary>キャラ別記録の1行。モードと自キャラの組ごとに1行。</summary>
/// <param name="Mode">0 = Story、1 = Extra。</param>
/// <param name="Character">自キャラのID。</param>
/// <param name="BestScore">最高スコア。行はこの値の降順に並べ、<c>null</c>は末尾に置く。</param>
/// <param name="Cells">マス。並びは<see cref="StatsRecords.Columns"/>と同じ。</param>
internal sealed record StatsRecordRow(long Mode, long Character, long? BestScore,
                                      IReadOnlyList<StatsRecordCell> Cells);

/// <summary>Story / Extraのキャラ別記録の表。</summary>
/// <param name="Notes">表の下に出す注記。</param>
/// <param name="Width">列の幅の合計。画面がこれより狭ければ横スクロールになる。</param>
internal sealed record StatsRecordsTable(string Title, IReadOnlyList<StatsRecordColumn> Columns,
                                         IReadOnlyList<StatsRecordRow> Rows,
                                         IReadOnlyList<string> Notes, double Width);

/// <summary>Story / Extraのキャラ別記録の表を作る。</summary>
/// <remarks>
/// 記録の計算は<see cref="TH09.Rules.StoryRecordRules"/>が行う。この型は絞り込みと並べ替えをして文字列にする。
/// 「他人のリプレイも含める」と自キャラの絞り込みは統計タブのほかの表と同じように反映する。相手キャラの絞り込みは反映しない。Storyのプレイは1回の中で相手が変わるため。
/// 難易度では分けないのでLunaticとEasyの記録が同じ行に入る。表の注記で知らせる。
/// </remarks>
internal static class StatsRecords
{
    /// <summary>表を出すトグルの文言。</summary>
    public const string ToggleLabel = "キャラ別記録";

    /// <summary>値がないマスの文言。最低ミスと最高残機は9面まで到達したプレイがなければこれになる。</summary>
    public const string NoReach = ReplayFormat.Missing;

    private static readonly StatsRecordColumn[] Cols =
    [
        new("モード", 64, false),
        new("キャラ", 92, false),
        new("回数", 60, true),
        new("最高スコア", 124, true),
        new("最低ミス", 76, true),
        new("最高残機", 76, true),
        new("到達面", 64, true),
    ];

    public static IReadOnlyList<StatsRecordColumn> Columns => Cols;

    public const string ReachNote =
        "最低ミスと最高残機は、9面まで到達したプレイのみで比較しています。—は9面到達がないことを表します。";

    public const string DifficultyNote = "難易度別には分けていません（モード × 自キャラで集計）。";

    /// <summary>表を作る。0行でも表を返す。</summary>
    /// <param name="plays">絞り込む前のStory / Extraの全プレイ（<see cref="StatsPayload.StoryPlays"/>）。他人のプレイと自分のサイドが決まらないプレイも入っている。</param>
    /// <param name="ownBySession">
    /// マッチの番号 → 自分のプレイか。
    /// ここにないマッチは自分のサイドが決まらず統計から外したもの。この表でも外し、件数を注記に出す。
    /// </param>
    /// <param name="foreign">他人のプレイも含めるか。</param>
    /// <param name="chars">キャラの絞り込み。自キャラだけを見る。</param>
    public static StatsRecordsTable Build(IReadOnlyList<TH09.Rules.StoryPlay> plays,
                                          IReadOnlyDictionary<long, bool> ownBySession,
                                          bool foreign, StatsCharFilter chars)
    {
        ArgumentNullException.ThrowIfNull(plays);
        ArgumentNullException.ThrowIfNull(ownBySession);
        ArgumentNullException.ThrowIfNull(chars);

        var kept = new List<TH09.Rules.StoryPlay>();
        int unknownSide = 0;
        foreach (var p in plays)
        {
            if (!ownBySession.TryGetValue(p.SessionId, out var isOwn))
            {
                unknownSide++;
                continue;
            }
            if (!foreign && !isOwn) continue;
            if (!chars.KeepsSelf(p.Character is long ch ? checked((int)ch) : null)) continue;
            kept.Add(p);
        }

        var recs = TH09.Rules.StoryRecordRules.StoryCharacterRecords(kept);

        var ordered = recs
            .OrderByDescending(r => r.BestScore ?? long.MinValue)
            .ThenBy(r => r.Mode)
            .ThenBy(r => ReplayLabels.DisplayRank(checked((int)r.Character)) ?? int.MaxValue)
            .ToList();

        var rows = new List<StatsRecordRow>(ordered.Count);
        foreach (var r in ordered)
        {
            var cells = new StatsRecordCell[Cols.Length];
            cells[0] = Cell(0, ModeText(r.Mode));
            cells[1] = Cell(1, ReplayLabels.Character(checked((int)r.Character)));
            cells[2] = Cell(2, Num(r.Plays));
            cells[3] = Cell(3, Num(r.BestScore));
            cells[4] = Cell(4, Num(r.MinMisses));
            cells[5] = Cell(5, Lives(r.MaxFinalLives));
            cells[6] = Cell(6, Num(r.StageMax));
            rows.Add(new StatsRecordRow(r.Mode, r.Character, r.BestScore, cells));
        }

        var notes = new List<string>
        {
            L.T(ReachNote),
            L.T(DifficultyNote),
            // 0行のときに「記録がない」のか「絞り込みで外れた」のか分かるよう、何本のうち何本を集計したかを出す
            L.T("集計したプレイ{0}本（1面以上終了したStory / Extraのプレイ{1}本のうち）。",
                Num(kept.Count), Num(plays.Count)),
        };
        if (unknownSide > 0)
        {
            notes.Add(L.T("自分のサイドを特定できず除外した{0}マッチを含みません。", Num(unknownSide)));
        }

        return new StatsRecordsTable(
            L.T(Title), Cols, rows, notes, Cols.Sum(c => c.Width));
    }

    public const string Title = "Story / Extraのキャラ別記録（モード × 自キャラ）";

    /// <summary>モードの文言。集計には0と1しか入らない。</summary>
    private static string ModeText(long mode)
        => mode == 0 ? "Story" : mode == 1 ? "Extra" : ReplayFormat.Missing;

    private static StatsRecordCell Cell(int i, string text)
        => new(text, Cols[i].Width, Cols[i].RightAligned);

    private static string Num(long? v)
        => v is long x ? x.ToString("N0", CultureInfo.InvariantCulture) : NoReach;

    private static string Num(int? v)
        => v is int x ? x.ToString("N0", CultureInfo.InvariantCulture) : NoReach;

    private static string Num(int v) => v.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>残機の文言。整数なら小数点を付けない。</summary>
    private static string Lives(double? v)
        => v is not double x ? NoReach
           : x == Math.Floor(x) ? ((long)x).ToString("N0", CultureInfo.InvariantCulture)
           : x.ToString("0.###", CultureInfo.InvariantCulture);
}
