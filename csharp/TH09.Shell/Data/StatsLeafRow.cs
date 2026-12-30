using System.Globalization;

namespace TH09.Shell.Data;

/// <summary>統計タブの区分。</summary>
internal enum StatsSection
{
    /// <summary>StoryとExtra（<c>game_mode</c>が0か1）。</summary>
    StoryExtra,

    /// <summary>対CPUのMatch。</summary>
    MatchCpu,

    /// <summary>Adonisのネット対戦。</summary>
    MatchNet,

    /// <summary>同じPCでの対人戦。ほかの区分に当てはまらないMatchもここに入る。</summary>
    MatchLocal,

    /// <summary>HiganRToolのネット対戦。紐付いたリプレイにHiganRToolの印があるマッチのほか、走査していないリプレイの印から数えた試合も入る。</summary>
    MatchHigan,
}

/// <summary>内訳を分ける軸。選ぶ順は<see cref="StatsLevels"/>が決める。</summary>
internal enum StatsAxis
{
    /// <summary>モード / 難易度（Story/Extraの1段目）。</summary>
    ModeDifficulty,
    /// <summary>難易度（対CPUの1段目）。</summary>
    Difficulty,
    /// <summary>相手プレイヤー（ネット / ローカルの1段目）。</summary>
    OpponentName,
    MyCharacter,
    /// <summary>面（Story/Extraの3段目）。</summary>
    Stage,
    FoeCharacter,
}

/// <summary>内訳を分ける1段。</summary>
/// <param name="Title">軸の名前。パンくずと内訳表の見出しに出す。</param>
internal sealed record StatsLevel(StatsAxis Axis, string Title);

/// <summary>区分ごとの、内訳を分けていく段の順。</summary>
internal static class StatsLevels
{
    public const string ModeDifficultyTitle = "モード / 難易度";
    public const string DifficultyTitle = "難易度";
    public const string OpponentNameTitle = "相手プレイヤー";
    public const string MyCharacterTitle = "自キャラ";
    public const string StageTitle = "面";
    public const string FoeCharacterTitle = "相手キャラ";

    private static readonly StatsLevel[] Story =
    [
        new(StatsAxis.ModeDifficulty, ModeDifficultyTitle),
        new(StatsAxis.MyCharacter, MyCharacterTitle),
        new(StatsAxis.Stage, StageTitle),
        new(StatsAxis.FoeCharacter, FoeCharacterTitle),
    ];

    private static readonly StatsLevel[] Cpu =
    [
        new(StatsAxis.Difficulty, DifficultyTitle),
        new(StatsAxis.MyCharacter, MyCharacterTitle),
        new(StatsAxis.FoeCharacter, FoeCharacterTitle),
    ];

    // Adonis・HiganRTool・ローカルは同じ段を使う
    private static readonly StatsLevel[] Versus =
    [
        new(StatsAxis.OpponentName, OpponentNameTitle),
        new(StatsAxis.MyCharacter, MyCharacterTitle),
        new(StatsAxis.FoeCharacter, FoeCharacterTitle),
    ];

    /// <summary>区分の段。</summary>
    public static StatsLevel[] For(StatsSection section) => section switch
    {
        StatsSection.StoryExtra => Story,
        StatsSection.MatchCpu => Cpu,
        _ => Versus,
    };
}

/// <summary>区分の順・鍵・名前。</summary>
internal static class StatsSections
{
    /// <summary>すべての区分。並びは検査用の出力の順で、画面に並べる順は<see cref="ModeDisplay.Sections"/>。</summary>
    public static readonly StatsSection[] All =
    [
        StatsSection.StoryExtra, StatsSection.MatchCpu, StatsSection.MatchNet, StatsSection.MatchLocal,
        StatsSection.MatchHigan,
    ];

    /// <summary>区分の鍵。設定ファイルの<c>stats_column_order</c>のページの名前と検査用の出力に使うので変えない。</summary>
    public static string Key(StatsSection s) => s switch
    {
        StatsSection.StoryExtra => "story",
        StatsSection.MatchCpu => "cpu",
        StatsSection.MatchNet => "net",
        StatsSection.MatchHigan => "higan",
        _ => "local",
    };

    /// <summary>区分の日本語の名前。設定ファイルの<c>stats_hidden_items</c>にこの文字列を保存するので変えない。</summary>
    public static string Title(StatsSection s) => s switch
    {
        StatsSection.StoryExtra => "Story/Extra",
        StatsSection.MatchCpu => "Match（対CPU）",
        StatsSection.MatchNet => "Match（Adonis）",
        StatsSection.MatchHigan => "Match（HiganRTool）",
        _ => "Match（ローカル）",
    };

    /// <summary>画面に出す区分の名前。<see cref="Title"/>を画面の言語にしたもの。設定ファイルには使わない。</summary>
    public static string Display(StatsSection s) => L.T(Title(s));

    public static bool IsMatch(StatsSection s) => s != StatsSection.StoryExtra;

    /// <summary>設定（<c>stats_hidden_items</c>）で隠していない区分。画面に並べる順で返す。</summary>
    /// <remarks>知らない名前は無視する。すべて隠す設定なら、区分のボタンが1つもない画面にならないようにすべて返す。</remarks>
    /// <param name="hidden">隠す区分の<see cref="Title"/>。</param>
    public static StatsSection[] Visible(IEnumerable<string>? hidden)
    {
        StatsSection[] all = [.. ModeDisplay.Sections];
        if (hidden is null) return all;
        var names = hidden.ToHashSet(StringComparer.Ordinal);
        var shown = Array.FindAll(all, s => !names.Contains(Title(s)));
        return shown.Length > 0 ? shown : all;
    }
}

/// <summary>統計画面の数の書式。</summary>
/// <remarks>
/// 時間は<see cref="ReplayFormat.Frames(long?)"/>を使い、ほかの画面と同じ<c>05:28</c>の形にする。
/// 丸めは0.5を切り上げる。出力の期待値がJavaScriptの<c>Math.round</c>で作られているため。.NETの既定の丸めは最も近い偶数にするので合わない。
/// </remarks>
internal static class StatsFormat
{
    public const string Missing = ReplayFormat.Missing;

    /// <summary>0.5を切り上げる丸め。JavaScriptの<c>Math.round</c>と同じ。</summary>
    public static double JsRound(double v) => Math.Floor(v + 0.5);

    /// <summary>平均などの実数のフレーム数を時間にする。1フレーム単位に丸めてから渡す。</summary>
    public static string AverageFrames(double? frames)
        => ReplayFormat.Frames(frames is double f ? (long)JsRound(f) : (long?)null);

    /// <summary>3桁区切りの整数。</summary>
    public static string Number(long? v)
        => v is long n ? n.ToString("N0", CultureInfo.InvariantCulture) : Missing;

    /// <summary>平均などの実数を整数に丸めて3桁区切りにする。</summary>
    public static string RoundedNumber(double? v)
        => v is double d ? Number((long)JsRound(d)) : Missing;

    /// <summary>小数1桁の割合。分母が0なら<c>—</c>。</summary>
    public static string Percent(long a, long b)
        => b == 0 ? Missing
                  : (100.0 * a / b).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    /// <summary>小数3桁に丸める。JavaScriptの<c>toFixed(3)</c>と同じ結果にする。</summary>
    /// <remarks>
    /// <c>ToString("0.000")</c>は使えない。.NETは短い10進表記にしてから丸めるので<c>0.05 + 0.33 * 0.375 * 2</c>が<c>0.298</c>になる。JavaScriptは2進の値をそのまま丸めて<c>0.297</c>にする。
    /// 1000倍してから丸める方法も掛け算で297.5ちょうどになるので合わない。
    /// そのため<c>F20</c>で2進の値の桁を出し、4桁目を見て丸める。<c>F20</c>が実際の桁を返すのは .NET Core 3.0以降。
    /// </remarks>
    public static string Fixed3(double v)
    {
        var s = v.ToString("F20", CultureInfo.InvariantCulture);
        var dot = s.IndexOf('.');
        var whole = long.Parse(s[..dot], CultureInfo.InvariantCulture);
        var frac = s[(dot + 1)..];
        var n = whole * 1000 + long.Parse(frac[..3], CultureInfo.InvariantCulture);
        if (frac.Length > 3 && frac[3] >= '5') n++;
        return (n / 1000).ToString(CultureInfo.InvariantCulture) + "."
               + (n % 1000).ToString("000", CultureInfo.InvariantCulture);
    }

    /// <summary>残機。小数は1桁まで。整数なら小数を付けない。</summary>
    public static string Lives(double? v)
        => v is double d ? (JsRound(d * 10) / 10).ToString("0.#", CultureInfo.InvariantCulture) : Missing;

    /// <summary>残機の平均。<c>3</c>と<c>3.1</c>が混ざると縦に並べたときに桁がずれるので必ず小数1桁にする。</summary>
    public static string AverageLives(double? v)
        => v is double d ? (JsRound(d * 10) / 10).ToString("0.0", CultureInfo.InvariantCulture) : Missing;
}

/// <summary>統計画面に出すキャラや難易度などの名前。</summary>
internal static class StatsLabels
{
    /// <summary>キャラが分からないときの名前。リプレイタブでは<c>—</c>になる。</summary>
    public const string UnknownCharacter = "（不明）";

    public const string UnknownDifficulty = "（難易度不明）";

    public const string UnknownMode = "（モード不明）";

    public const string NoName = "（名前なし）";

    /// <summary>キャラ名。知らない番号なら<c>#番号</c>。</summary>
    public static string Character(int? v)
    {
        if (v is not int i) return L.T(UnknownCharacter);
        return i >= 0 && i < ReplayLabels.Characters.Length
            ? ReplayLabels.Characters[i]
            : "#" + i.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>難易度名。知らない番号なら番号のまま。</summary>
    public static string Difficulty(int? v)
    {
        if (v is not int i) return L.T(UnknownDifficulty);
        return i >= 0 && i < ReplayLabels.Difficulties.Length
            ? ReplayLabels.Difficulties[i]
            : i.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>モード名。知らない番号なら番号のまま。</summary>
    public static string Mode(int? v)
    {
        if (v is not int i) return L.T(UnknownMode);
        return i >= 0 && i < ReplayLabels.Modes.Length ? ReplayLabels.Modes[i] : i.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>モードと難易度の名前。Extraはモードも難易度も「Extra」なので1つにする。</summary>
    public static string ModeDifficulty(int? mode, int? difficulty)
    {
        var m = Mode(mode);
        var d = Difficulty(difficulty);
        return m == d ? m : m + " " + d;
    }

    /// <summary>ラウンド番号。番号がなければ1とみなさず<c>R?</c>にする。</summary>
    public static string Round(int? v)
        => v is int i ? "R" + i.ToString(CultureInfo.InvariantCulture) : "R?";

    /// <summary>内訳表に出す面の名前。個別の一覧では数字だけを出す。</summary>
    public static string Stage(int? v)
        => v is int i ? L.T("{0}面", i) : L.T(UnknownCharacter);

    /// <summary>相手プレイヤー名。利用者のデータなので訳さない。</summary>
    public static string OpponentName(string? v)
        => string.IsNullOrEmpty(v) ? L.T(NoName) : v;

    /// <summary>ラウンドの終わり方。知らない値はそのまま返す。</summary>
    public static string RoundStatus(string? v) => v switch
    {
        "running" => L.T("進行中"),
        "aborted" => L.T("中断"),
        null => "",
        _ => v,
    };
}

/// <summary>個別の一覧の列。</summary>
/// <remarks>列を足すときは<see cref="StatsLeafColumns"/>と行の<c>Text</c>・<c>SortNumber</c>にも足す。足りないと例外になる。</remarks>
internal enum StatsLeafField
{
    When,
    Session,
    /// <summary>相手プレイヤー（ネット / ローカルだけ）。</summary>
    OpponentName,
    MyCharacter,
    FoeCharacter,
    Result,
    /// <summary>ラウンド（勝 - 負）。</summary>
    RoundScore,
    Time,
    RoundTimes,
    SpellScore,
    /// <summary>自分の側を決めた根拠（確定 / 仮 / 印）。</summary>
    SideBasis,
    /// <summary>面（Story/Extra）。</summary>
    Stage,
    /// <summary>ラウンド番号（Story/Extra）。</summary>
    RoundNumber,
    Reach,
    /// <summary>終了スコアからクリアボーナスを引いた値。</summary>
    ReachExBonus,
    Segment,
    ClearBonus,
    /// <summary>区間スコアからクリアボーナスを引いた値。</summary>
    SegmentExBonus,
}

/// <summary>並べ替えの向きを表す印と、見出しに空けておく印の幅。</summary>
/// <remarks>印がない列でも幅を空けておく。印が付いたときに列の幅が変わらないようにするため。</remarks>
internal static class SortMark
{
    /// <summary>降順。</summary>
    public const string Descending = "▼";

    /// <summary>昇順。</summary>
    public const string Ascending = "▲";

    /// <summary>印1つのために空ける幅。</summary>
    public const double SeatWidth = 16;

    /// <summary>見出しに出す印。並べ替えに使っていない列は空。</summary>
    public static string Of(bool active, bool descending)
        => !active ? "" : descending ? Descending : Ascending;

    /// <summary>見出しの左に空ける幅。</summary>
    /// <remarks>数字の列は右寄せなので印を左に置く。右に置くと見出しの右端がマスの数字の右端とずれる。</remarks>
    public static double LeftSeat(bool rightAligned) => rightAligned ? SeatWidth : 0;

    /// <summary>見出しの右に空ける幅。</summary>
    public static double RightSeat(bool rightAligned) => rightAligned ? 0 : SeatWidth;
}

/// <summary>個別の一覧の列1つ。</summary>
/// <param name="Body">中身に必要な幅。並べ替えの印の幅は含まない。</param>
/// <param name="RightAligned">右寄せにするか。数字の列で使う。</param>
/// <param name="Tip">見出しの吹き出しに出す説明。</param>
internal sealed record StatsLeafColumn(StatsLeafField Field, string Label, double Body,
                                       bool RightAligned = false,
                                       CellStyle Style = CellStyle.Normal,
                                       string Tip = "",
                                       bool Sortable = true)
{
    /// <summary>並べ替えの印の幅も含めた列の幅。</summary>
    public double Width => Body + SortMark.SeatWidth;
}

/// <summary>個別の一覧の列の順・幅・見出し。画面と出力の両方が使う。</summary>
internal static class StatsLeafColumns
{
    /// <summary>終了スコアの名前。列の見出しと要約カードの鍵に使う。</summary>
    public const string ReachName = "終了スコア";

    public const string ReachExBonusName = ReachName + "（CB除く）";

    // 名前の後ろがTipの定数は吹き出しに出す説明。スコアの説明は出力の期待値と1文字ずつ比べる
    public const string ReachTip = "終了スコア＝そのラウンドを終えた時点の通しスコア";

    public const string ClearBonusTip = "面をクリアしたラウンド（最後のラウンド）にのみ記録";

    public const string ReachExBonusTip =
        "終了スコア − そのラウンドのクリアボーナス（ボーナスのないラウンドは終了スコアと同じ。それまでの面のボーナスの累計は含んだまま）";

    public const string SegmentName = "区間スコア";

    public const string SegmentExBonusName = "区間（CB除く）";

    public const string SegmentTip =
        "区間スコア＝そのラウンドの終了スコア − そのラウンド開始時のスコア（面の全ラウンドの合計が面の増分）";

    public const string SegmentExBonusTip =
        "区間スコア − クリアボーナス（ボーナスのないラウンドは区間スコアと同じ）";

    /// <summary>「面のラウンド別」の列の説明。</summary>
    /// <remarks>対戦の列の説明と共通の部分があるが文を組み立てずに全文を定数で書く。英語の訳が使われているかをソースにある文字列で調べる検査があるため。</remarks>
    public const string RoundTimesStageTip = "面の全ラウンドの時間をラウンド順に並べたもの。太字がこの行のラウンド";

    /// <summary>「マッチのラウンド別」の列の説明。</summary>
    public const string RoundTimesMatchTip = "マッチの全ラウンドの時間をラウンド順に並べたもの";

    /// <summary>対CPUの列。相手プレイヤーの列がない。</summary>
    public static readonly StatsLeafColumn[] MatchCpu = BuildMatch(withOpponent: false);

    /// <summary>対CPU以外の対戦の列。</summary>
    public static readonly StatsLeafColumn[] MatchVersus = BuildMatch(withOpponent: true);

    /// <summary>Story / Extraの列。1行 = 1ラウンド。</summary>
    public static readonly StatsLeafColumn[] Story =
    [
        new(StatsLeafField.When, "日時", 128),
        new(StatsLeafField.Session, "session", 62, Style: CellStyle.Muted),
        new(StatsLeafField.Stage, "面", 44, RightAligned: true),
        new(StatsLeafField.RoundNumber, "ラウンド", 56),
        new(StatsLeafField.FoeCharacter, "相手", 78, Style: CellStyle.P2),
        new(StatsLeafField.Reach, ReachName, 112, RightAligned: true, Tip: ReachTip),
        new(StatsLeafField.ReachExBonus, ReachExBonusName, 132, RightAligned: true,
            Style: CellStyle.Muted, Tip: ReachExBonusTip),
        new(StatsLeafField.Segment, SegmentName, 112, RightAligned: true,
            Style: CellStyle.Muted, Tip: SegmentTip),
        new(StatsLeafField.ClearBonus, "うちクリアボーナス", 124, RightAligned: true,
            Style: CellStyle.Muted, Tip: ClearBonusTip),
        new(StatsLeafField.SegmentExBonus, SegmentExBonusName, 132, RightAligned: true,
            Style: CellStyle.Muted, Tip: SegmentExBonusTip),
        new(StatsLeafField.Time, "時間", 62, RightAligned: true),
        // ラウンドの並びには大小がないので並べ替えられないようにする
        new(StatsLeafField.RoundTimes, "面のラウンド別", 240, Tip: RoundTimesStageTip,
            Sortable: false),
    ];

    private static StatsLeafColumn[] BuildMatch(bool withOpponent)
    {
        var cols = new List<StatsLeafColumn>
        {
            new(StatsLeafField.When, "日時", 128),
            new(StatsLeafField.Session, "session", 62, Style: CellStyle.Muted),
        };
        if (withOpponent) cols.Add(new(StatsLeafField.OpponentName, StatsLevels.OpponentNameTitle, 110));
        // キャラの色は行ごとにそのマッチの側の色（1P = 青、2P = 橙）になる。ここの色は側が分からない行に使う
        cols.Add(new(StatsLeafField.MyCharacter, StatsLevels.MyCharacterTitle, 72, Style: CellStyle.P1));
        cols.Add(new(StatsLeafField.FoeCharacter, StatsLevels.FoeCharacterTitle, 78, Style: CellStyle.P2));
        // 結果の色も行ごとに決まる（StatsMatchRow.StyleOf）
        cols.Add(new(StatsLeafField.Result, "結果", 44));
        cols.Add(new(StatsLeafField.RoundScore, "ラウンド", 62));
        cols.Add(new(StatsLeafField.Time, "時間", 62, RightAligned: true,
                     Tip: "マッチの全ラウンドの時間の合計"));
        cols.Add(new(StatsLeafField.RoundTimes, "マッチのラウンド別", 190,
                     Tip: RoundTimesMatchTip, Sortable: false));
        cols.Add(new(StatsLeafField.SpellScore, "SP由来スコア", 110, RightAligned: true));
        cols.Add(new(StatsLeafField.SideBasis, "自サイドの根拠", 112, Style: CellStyle.Muted));
        return [.. cols];
    }

    /// <summary>区分の個別の一覧の列。</summary>
    public static StatsLeafColumn[] For(StatsSection section) => section switch
    {
        StatsSection.StoryExtra => Story,
        StatsSection.MatchCpu => MatchCpu,
        _ => MatchVersus,
    };
}

// 内訳表の左の列（名前・n・勝敗）

/// <summary>内訳表の左側の列。</summary>
internal enum StatsGroupField
{
    /// <summary>内訳を分けた値の名前。見出しは段によって変わる。</summary>
    Name,
    Count,
    /// <summary>プレイ数。Story / Extraは1行 = 1ラウンドなので<see cref="Count"/>とは違う。</summary>
    PlayCount,
    Wins,
    Losses,
    WinRate,
    RoundWinRate,
}

/// <summary>内訳表の左側の列1本。</summary>
/// <param name="Label">見出し。設定ファイルに保存する名前にもなる。<see cref="StatsGroupField.Name"/>の列は見出しが段で変わるので空。</param>
/// <param name="Body">中身に必要な幅。並べ替えの印の幅は含まない。</param>
internal sealed record StatsGroupColumn(StatsGroupField Field, string Label, double Body,
                                        bool RightAligned = false,
                                        CellStyle Style = CellStyle.Normal)
{
    /// <summary>並べ替えの印の幅も含めた列の幅。</summary>
    public double Width => Body + SortMark.SeatWidth;
}

/// <summary>内訳表の左側の列の順・幅・見出し。</summary>
internal static class StatsGroupColumns
{
    /// <summary>左側の列の群の名前。2段見出しの上段に出す。</summary>
    public const string LeadBandName = "総合";

    /// <summary>Story / Extraの件数の列の見出し。数えているのはラウンド。</summary>
    public const string RoundCountName = "ラウンド";

    /// <summary>対戦の件数の列の見出し。数えているのはマッチ。</summary>
    public const string MatchCountName = "マッチ";

    // Story / Extraの行には勝敗がないので代わりにプレイ数を出す
    private static readonly StatsGroupColumn[] Plain =
    [
        new(StatsGroupField.Name, "", 200),
        new(StatsGroupField.PlayCount, "プレイ", 70, RightAligned: true, Style: CellStyle.Muted),
        new(StatsGroupField.Count, RoundCountName, 70, RightAligned: true),
    ];

    // 1行 = 1マッチなのでプレイ数は件数と同じになる。出さない
    private static readonly StatsGroupColumn[] Match =
    [
        new(StatsGroupField.Name, "", 200),
        new(StatsGroupField.Count, MatchCountName, 70, RightAligned: true),
        new(StatsGroupField.Wins, "勝", 52, RightAligned: true, Style: CellStyle.P1),
        new(StatsGroupField.Losses, "負", 52, RightAligned: true, Style: CellStyle.P2),
        new(StatsGroupField.WinRate, "勝率", 70, RightAligned: true),
        new(StatsGroupField.RoundWinRate, "ラウンド勝率", 90, RightAligned: true,
            Style: CellStyle.Muted),
    ];

    public static StatsGroupColumn[] For(StatsSection section)
        => StatsSections.IsMatch(section) ? Match : Plain;

    /// <summary>左側の列のマスを作る。</summary>
    /// <param name="cushion">件数の列の背景の濃さ。ほかの列には付けない。</param>
    public static ReplayCell[] Cells(StatsGroupColumn[] cols, Func<StatsGroupField, string> text,
                                     double cushion = 0)
    {
        var cells = new ReplayCell[cols.Length];
        for (var i = 0; i < cols.Length; i++)
            cells[i] = new ReplayCell(text(cols[i].Field), cols[i].Width,
                                      cols[i].RightAligned, cols[i].Style)
            {
                Cushion = cols[i].Field == StatsGroupField.Count ? cushion : 0,
            };
        return cells;
    }
}

// 内訳表の集計列（最高 / 平均 / 最低）

/// <summary>集計のしかた。内訳表ではこの3つが群になる。</summary>
internal enum StatsAggStat
{
    Max,
    Avg,
    Min,
}

/// <summary>集計する値の種類。</summary>
/// <remarks>値がない行は数えないので同じ行の集まりでも種類によって件数が違う。クリアボーナスは面をクリアしたラウンドにしかない。</remarks>
internal enum StatsAggValue
{
    /// <summary>最終残機（Story / Extraのプレイごと）。</summary>
    Lives,
    /// <summary>最終スコア。Story / Extraはプレイごと、対戦はマッチごとの自分の側のスコア。</summary>
    Score,
    /// <summary>時間（フレーム）。プレイ全体・マッチ全体・Story / Extraの1ラウンドのどれになるかは渡す行の種類で決まる。</summary>
    Frames,
    /// <summary>対戦の1ラウンドの時間（フレーム）。</summary>
    RoundFrames,
    /// <summary>終了スコア。ラウンドを終えた時点の通しのスコア。</summary>
    Reach,
    ClearBonus,
    /// <summary>終了スコアからクリアボーナスを引いた値。</summary>
    ReachExBonus,
    /// <summary>区間スコア。ラウンドの間に増えたスコア。</summary>
    Segment,
    /// <summary>区間スコアからクリアボーナスを引いた値。</summary>
    SegmentExBonus,
    /// <summary>ラウンドが終わった時点の自分の残ライフ（<c>life_raw</c>、0〜10）。残機（<see cref="Lives"/>）とは別の値。</summary>
    Life,
}

/// <summary>内訳表の1行で集計する値。種類ごとに分けて持つ。</summary>
internal sealed class StatsAggValues
{
    private readonly List<double> _lives = [];
    private readonly List<double> _score = [];
    private readonly List<double> _frames = [];
    private readonly List<double> _roundFrames = [];
    private readonly List<double> _reach = [];
    private readonly List<double> _clearBonus = [];
    private readonly List<double> _reachExBonus = [];
    private readonly List<double> _segment = [];
    private readonly List<double> _segmentExBonus = [];
    private readonly List<double> _life = [];

    /// <summary>値を足す。<c>null</c>は足さない。記録がない値が0として平均に混ざらないようにするため。</summary>
    public void Add(StatsAggValue kind, double? value)
    {
        if (value is double v) List(kind).Add(v);
    }

    public IReadOnlyList<double> Of(StatsAggValue kind) => List(kind);

    private List<double> List(StatsAggValue kind) => kind switch
    {
        StatsAggValue.Lives => _lives,
        StatsAggValue.Score => _score,
        StatsAggValue.Frames => _frames,
        StatsAggValue.RoundFrames => _roundFrames,
        StatsAggValue.Reach => _reach,
        StatsAggValue.ClearBonus => _clearBonus,
        StatsAggValue.ReachExBonus => _reachExBonus,
        StatsAggValue.Segment => _segment,
        StatsAggValue.SegmentExBonus => _segmentExBonus,
        StatsAggValue.Life => _life,
        _ => throw new InvalidOperationException("知らない集計の値: " + kind),
    };
}

/// <summary>集計列の名前（<see cref="StatsAggColumn.Label"/>）の作り方。</summary>
/// <remarks>語順は列によって違う。名前は設定ファイルに保存され、出力の期待値とも比べるので違いをなくさずにそのまま作る。</remarks>
internal enum StatsAggNameForm
{
    /// <summary>群の名前が前（<c>最高スコア</c>）。</summary>
    BandFirst,
    /// <summary>群の名前が後ろ（<c>終了スコア 最高</c>）。</summary>
    HeadFirst,
    /// <summary><see cref="StatsAggColumn.Head"/>だけで名前になる（<c>ラウンド最長時間</c>）。</summary>
    HeadOnly,
}

/// <summary>内訳表の集計列1本。</summary>
/// <param name="Head">2段見出しの下段に出す文字列。</param>
/// <param name="Band">上段に出す群の名前。画面に出るのは群の先頭の列だけ。</param>
/// <param name="Width">列の幅。並べ替えの印は上段に置くのでほかの表と違って印の幅は足さない。</param>
/// <param name="IsGroupStart">群の先頭か。先頭の列にだけ上段の名前と区切り線を描く。</param>
/// <param name="GuardMin">最低を求めるときに<see cref="StatsLeafQuery.MinStageFrames"/>より短い時間を除くか。</param>
internal sealed record StatsAggColumn(StatsAggValue Value, StatsAggStat Stat,
                                      string Head, string Band, StatsAggNameForm Form,
                                      double Width, bool IsGroupStart = false,
                                      string Tip = "", bool GuardMin = false)
{
    /// <summary>列の名前。設定ファイルの並びと隠す列に保存し、出力でも使うので変えない。</summary>
    public string Label => Form switch
    {
        StatsAggNameForm.BandFirst => Band + Head,
        StatsAggNameForm.HeadFirst => Head + " " + Band,
        StatsAggNameForm.HeadOnly => Head,
        _ => throw new InvalidOperationException("知らない見出しの組み立て方: " + Form),
    };

    /// <summary>見出しの上段の文字。群の先頭でなければ空。</summary>
    public string Top => IsGroupStart ? Band : "";

    /// <summary>列の説明。なければ<c>null</c>にして空の吹き出しを出さない。</summary>
    public string? TipOrNull => Tip.Length == 0 ? null : Tip;

    // Head・Top・TipOrNullは設定への保存と検査に使う日本語。画面には次の3つを使う。取り違えると英語の名前が設定に保存される

    public string HeadDisplay => StatsText.Word(Head);

    /// <summary>画面に出す上段の文字。利用者が付けた群の名前は既定の名前と同じときだけ訳される。</summary>
    public string TopDisplay => IsGroupStart ? StatsText.Word(Band) : "";

    public string? TipDisplayOrNull => Tip.Length == 0 ? null : StatsText.Tip(Tip);
}

/// <summary>内訳表の集計列のマス。</summary>
/// <param name="Tip">集計した値の件数（<c>n=…</c>）。行の件数と違うことがある。</param>
internal sealed record StatsAggCell(string Text, string Tip, double Width, bool IsGroupStart)
{
    /// <summary>並べ替えに使う数。文字列では<c>1,000,000</c>が<c>999</c>より前になるので別に持つ。値がなければ<c>null</c>。</summary>
    public double? Value { get; init; }

    public string? TipOrNull => Tip.Length == 0 ? null : Tip;

    /// <summary>「最高」の群のマスか。白い太字で描く。</summary>
    public bool IsRecord { get; init; }
}

/// <summary>内訳表の集計列の順・幅・見出し。</summary>
/// <remarks>
/// どの表も最高・平均・最低の3群に分け、群の中に次の列を並べる。
/// Story / Extraを面ごとに分ける前（プレイ単位）: 残機、スコア、通しの時間
/// Story / Extraを面ごとに分ける段から（ラウンド単位）: 終了スコア、うちクリアボーナス、終了スコア（CB除く）、ラウンドの時間
/// 同じ段の2枚目の表: 区間スコア、うちクリアボーナス、区間（CB除く）、ラウンドの時間
/// 対戦（マッチ単位）: 残ライフ、ラウンドの時間、マッチの時間
/// </remarks>
internal static class StatsAggColumns
{
    /// <summary>群の順と名前。<c>TimeName</c>は時間の列の名前に使う。</summary>
    public static readonly (StatsAggStat Stat, string Name, string TimeName)[] Bands =
    [
        (StatsAggStat.Max, "最高", "最長時間"),
        (StatsAggStat.Avg, "平均", "平均時間"),
        (StatsAggStat.Min, "最低", "最短時間"),
    ];

    // 3桁区切りの値（最大11文字）と見出しが収まる幅。面ごとに分ける段は左の列と合わせて15列になるので広げると1,920pxの画面に入らない。
    // 変えたら--align-checkで文字が収まるか検証する
    private const double ScoreWidth = 104, TimeWidth = 66, LivesWidth = 56;

    // 見出しの下段が長い列の幅
    private const double BonusWidth = 104, ExBonusWidth = 118;

    // 「ラウンド最長時間」のように見出しが長い時間の列の幅
    private const double LongTimeWidth = 104;

    private const double LifeWidth = 74;

    private const string RoundTimeName = "ラウンド";
    private const string MatchTimeName = "マッチ";
    // Story / Extraのプレイ全体の時間
    private const string PlayTimeName = "通し";

    public const string RoundTimeTip = "ラウンド1本ずつの時間（マッチ全体の合計とは別）";

    public const string MatchTimeTip = "そのマッチの全ラウンドの時間の合計";

    public const string LifeTip =
        "ラウンドが終わった時点の自分の残ライフ（0〜10）。残機とは別";

    public const string LivesTip = "最後の面の終了時の残機";

    private const string SelfBestTip = "＝その地点での自己ベスト";

    /// <summary>最短時間の下限の説明。<see cref="StatsText.Tip"/>はこの文字列と同じかを見て訳を選ぶ。</summary>
    public static string GuardTip
        => "自己ベストと同じ下限"
           + StatsLeafQuery.MinStageFrames.ToString(CultureInfo.InvariantCulture) + "f";

    private static readonly StatsAggColumn[] PlayWithLives = Play();
    private static readonly StatsAggColumn[] Stage = BuildStage(gain: false);
    private static readonly StatsAggColumn[] StageGain = BuildStage(gain: true);
    private static readonly StatsAggColumn[] Match = BuildMatch();

    /// <summary>1枚目の表の集計列。</summary>
    /// <param name="depth">選んだ段の数。Story / Extraは2（次に面で分けるところ）からラウンド単位になる。要約カード（<c>StatsView.Cards</c>）とそろえる。</param>
    public static StatsAggColumn[] For(StatsSection section, int depth) => section switch
    {
        StatsSection.StoryExtra => depth >= 2 ? Stage : PlayWithLives,
        // 対戦はどの段でも同じ列。スコアは重視しないので出さない
        _ => Match,
    };

    /// <summary>1行分のマスを作る。</summary>
    public static List<StatsAggCell> Cells(StatsAggColumn[] cols, StatsAggValues values)
    {
        var cells = new List<StatsAggCell>(cols.Length);
        foreach (var c in cols)
        {
            var xs = values.Of(c.Value);
            var use = c.GuardMin && c.Stat == StatsAggStat.Min
                ? xs.Where(v => v >= StatsLeafQuery.MinStageFrames).ToList() : xs;
            var v = Stat(use, c.Stat);
            var text = c.Value switch
            {
                // 残機と残ライフは小数1桁まで出す。平均を整数に丸めると実際と違う値に見える
                StatsAggValue.Lives or StatsAggValue.Life
                    => c.Stat == StatsAggStat.Avg ? StatsFormat.AverageLives(v) : StatsFormat.Lives(v),
                StatsAggValue.Frames or StatsAggValue.RoundFrames => StatsFormat.AverageFrames(v),
                _ => StatsFormat.RoundedNumber(v),
            };
            // 件数は下限で除く前の数
            cells.Add(new StatsAggCell(text, "n=" + xs.Count.ToString(CultureInfo.InvariantCulture),
                                       c.Width, c.IsGroupStart)
            {
                Value = v,
                IsRecord = c.Stat == StatsAggStat.Max,
            });
        }
        return cells;
    }

    private static double? Stat(IReadOnlyList<double> xs, StatsAggStat stat)
    {
        if (xs.Count == 0) return null;
        return stat switch
        {
            StatsAggStat.Max => xs.Max(),
            StatsAggStat.Min => xs.Min(),
            StatsAggStat.Avg => xs.Sum() / xs.Count,
            _ => throw new InvalidOperationException("知らない集計: " + stat),
        };
    }

    private static StatsAggColumn[] Play()
    {
        var cols = new List<StatsAggColumn>();
        foreach (var b in Bands)
        {
            cols.Add(new(StatsAggValue.Lives, b.Stat, "残機", b.Name, StatsAggNameForm.BandFirst,
                         LivesWidth, IsGroupStart: true, Tip: LivesTip));
            cols.Add(new(StatsAggValue.Score, b.Stat, "スコア", b.Name, StatsAggNameForm.BandFirst,
                         ScoreWidth, IsGroupStart: false));
            // 「最長時間」だけではプレイ・マッチ・ラウンドのどれの時間か分からないので「通し」を付ける
            cols.Add(new(StatsAggValue.Frames, b.Stat, PlayTimeName + b.TimeName, b.Name,
                         StatsAggNameForm.HeadOnly, LongTimeWidth));
        }
        return [.. cols];
    }

    /// <summary>面ごとに分ける段からの集計列。</summary>
    /// <param name="gain"><c>false</c> = 1枚目（終了スコア）、<c>true</c> = 2枚目（区間スコア）。</param>
    /// <remarks>「（CB除く）」はそのラウンドのクリアボーナスだけを引く。終了スコアには前の面までのクリアボーナスが残る。</remarks>
    private static StatsAggColumn[] BuildStage(bool gain)
    {
        var cols = new List<StatsAggColumn>();
        foreach (var b in Bands)
        {
            var best = b.Stat == StatsAggStat.Max;
            cols.Add(gain
                ? new(StatsAggValue.Segment, b.Stat, StatsLeafColumns.SegmentName, b.Name,
                      StatsAggNameForm.HeadFirst, ScoreWidth, IsGroupStart: true,
                      Tip: StatsLeafColumns.SegmentTip)
                // 自己ベストになるのは終了スコアの最高だけなのでその列だけ説明を変える
                : new(StatsAggValue.Reach, b.Stat, StatsLeafColumns.ReachName, b.Name,
                      StatsAggNameForm.HeadFirst, ScoreWidth, IsGroupStart: true,
                      Tip: best ? SelfBestTip : StatsLeafColumns.ReachTip));
            cols.Add(new(StatsAggValue.ClearBonus, b.Stat, "うちクリアボーナス", b.Name,
                         StatsAggNameForm.HeadFirst, BonusWidth, Tip: StatsLeafColumns.ClearBonusTip));
            cols.Add(gain
                ? new(StatsAggValue.SegmentExBonus, b.Stat,
                      StatsLeafColumns.SegmentExBonusName, b.Name, StatsAggNameForm.HeadFirst,
                      ExBonusWidth, Tip: StatsLeafColumns.SegmentExBonusTip)
                : new(StatsAggValue.ReachExBonus, b.Stat,
                      StatsLeafColumns.ReachExBonusName, b.Name, StatsAggNameForm.HeadFirst,
                      ExBonusWidth, Tip: StatsLeafColumns.ReachExBonusTip));
            var guard = b.Stat == StatsAggStat.Min;
            // 面の合計時間ではなくラウンド1本の時間なので「ラウンド」を付ける
            cols.Add(new(StatsAggValue.Frames, b.Stat, RoundTimeName + b.TimeName, b.Name,
                         StatsAggNameForm.HeadOnly, LongTimeWidth,
                         Tip: guard ? GuardTip : "", GuardMin: guard));
        }
        return [.. cols];
    }

    /// <summary>2枚目の表（区間スコア）の集計列。2枚目を出さない段では空。</summary>
    public static StatsAggColumn[] Gain(StatsSection section, int depth)
        => section == StatsSection.StoryExtra && depth >= 2 ? StageGain : [];

    /// <summary>対戦の集計列。</summary>
    private static StatsAggColumn[] BuildMatch()
    {
        var cols = new List<StatsAggColumn>();
        foreach (var b in Bands)
        {
            cols.Add(new(StatsAggValue.Life, b.Stat, "残ライフ", b.Name,
                         StatsAggNameForm.BandFirst, LifeWidth, IsGroupStart: true, Tip: LifeTip));
            // 上段の群の名前は先頭の残ライフの列にしか出ない。時間の2列は下段の名前だけで見分けられるようにする
            cols.Add(new(StatsAggValue.RoundFrames, b.Stat, RoundTimeName + b.TimeName, b.Name,
                         StatsAggNameForm.HeadOnly, LongTimeWidth, Tip: RoundTimeTip));
            cols.Add(new(StatsAggValue.Frames, b.Stat, MatchTimeName + b.TimeName, b.Name,
                         StatsAggNameForm.HeadOnly, LongTimeWidth, Tip: MatchTimeTip));
        }
        return [.. cols];
    }
}

/// <summary>個別の一覧の「ラウンド別」に出す1ラウンド。</summary>
/// <param name="Number">ラウンド番号。記録がなければ<c>null</c>。</param>
/// <param name="Frames">時間（<c>rounds.duration_frames</c>）。進行中のラウンドは<c>null</c>。</param>
/// <param name="Status">終わり方。ふつうに終わったラウンドは<c>null</c>。</param>
/// <param name="WinnerSide">1 = 1Pの勝ち、2 = 2Pの勝ち、<c>null</c> = 決まっていない。</param>
internal sealed record StatsRound(int? Number, int? Frames, string? Status, int? WinnerSide)
{
    /// <summary>後ろにまだラウンドがあるか。あれば区切りの「/」を描く。</summary>
    public bool HasNext { get; init; }

    /// <summary>一覧のこの行にあたるラウンドか。太字で描く。1行 = 1ラウンドのStory / Extraだけで使う。</summary>
    public bool IsCurrent { get; init; }

    /// <summary>自分が取ったラウンドかどうか。<see cref="IsFoeWin"/>も<c>false</c>なら勝敗が決まっていない。</summary>
    public bool IsSelfWin { get; init; }

    public bool IsFoeWin { get; init; }

    /// <summary>ラウンドが終わった時点の自分の残ライフ（<c>rounds.life_N_raw_at_end</c>、0〜10。被弾で減る）。</summary>
    /// <remarks>Storyの残機（<c>lives</c>）とは別の値。Matchでは残機がいつも0だが残ライフは記録されている。</remarks>
    public int? Life { get; init; }

    /// <summary>画面に出す文字列。ラウンド番号と時間。ふつうに終わらなかったラウンドは終わり方も括弧で付ける。</summary>
    public string Text
    {
        get
        {
            var s = StatsLabels.Round(Number) + " " + ReplayFormat.Frames(Frames);
            var st = StatsLabels.RoundStatus(Status);
            return st.Length == 0 ? s : L.T("{0}（{1}）", s, st);
        }
    }
}

/// <summary>個別の一覧の1行。一覧を描く側はこの型だけを使う。</summary>
internal interface IStatsLeafRow
{
    /// <summary>行を押したときに開くマッチ（<c>sessions.session_id</c>）。</summary>
    /// <remarks>HiganRToolの印から数えた行はマッチがないので<c>-replay_id</c>を入れる。マッチの番号ではないが行ごとに違う値にしないとプレイ数を<c>SessionId</c>の種類で数えるときに1つにまとまってしまう。</remarks>
    long SessionId { get; }

    /// <summary>HiganRToolの印から数えた行のリプレイの番号。マッチの行なら<c>null</c>。印の行を押すとマッチではなくこのリプレイを開く。</summary>
    long? MarkReplayId { get; }

    /// <summary>すべての列のマス。順は<see cref="StatsLeafColumns"/>と同じ。出力と検査はこれを読む。</summary>
    IReadOnlyList<ReplayCell> Cells { get; }

    /// <summary>ラウンドごとの時間の列より前のマス。</summary>
    /// <remarks>ラウンドごとの時間は色と太字を付けるために別のコントロールで描く。画面は<see cref="LeadCells"/>・<see cref="Rounds"/>・<see cref="TailCells"/>の順に描く。対戦ではこの列が最後ではないので前と後ろに分けないと列がずれる。</remarks>
    IReadOnlyList<ReplayCell> LeadCells { get; }

    /// <summary>ラウンドごとの時間の列より後ろのマス。なければ空。</summary>
    IReadOnlyList<ReplayCell> TailCells { get; }

    /// <summary>ラウンドごとの時間。</summary>
    IReadOnlyList<StatsRound> Rounds { get; }

    double RoundTimesWidth { get; }

    /// <summary>並べ替えに使う数。<c>null</c>ならマスの文字列で並べる。</summary>
    /// <remarks>文字列では<c>1,000,000</c>が<c>999</c>より前になるので数の列では必ず返す。同じ列に数を持つ行があれば<c>null</c>の行は末尾になる。</remarks>
    double? SortNumber(StatsLeafField f);
}

/// <summary>対戦の個別の一覧の1行（1マッチか、HiganRToolの印の1試合）。</summary>
internal sealed class StatsMatchRow : IStatsLeafRow
{
    /// <inheritdoc/>
    public required long SessionId { get; init; }

    public required StatsSection Section { get; init; }

    public required string WhenText { get; init; }

    public required int? Difficulty { get; init; }

    public required int? MyCharacter { get; init; }

    public required int? FoeCharacter { get; init; }

    /// <summary>統計に出す相手プレイヤー名。まとめた相手は利用者が付けた名前。分からなければ空。</summary>
    public required string OpponentName { get; init; }

    /// <summary>記録に入っている相手の名前。まとめていなければ<see cref="OpponentName"/>と同じ。</summary>
    public required string RawOpponentName { get; init; }

    /// <summary>まとめた相手なら<c>players.player_id</c>。まとめていなければ<c>null</c>。</summary>
    public required long? OpponentGroup { get; init; }

    /// <summary>1 = 勝ち、0 = 負け、<c>null</c> = 決まっていない。</summary>
    public required int? Win { get; init; }

    /// <summary>全ラウンドの時間の合計（フレーム）。記録がなければ<c>null</c>。</summary>
    public required long? Frames { get; init; }

    public required int RoundWins { get; init; }

    public required int RoundLosses { get; init; }

    public required long? Score { get; init; }

    /// <summary>SP由来スコアの合計。Layer 1の集計がないラウンドが1つでもあれば<c>null</c>（未集計）。</summary>
    public required long? SpellPoints { get; init; }

    /// <summary>自分の側にボスがいた時間（tick）。未集計なら<c>null</c>。</summary>
    public required long? BossFrames { get; init; }

    /// <summary>自分のプレイかどうか。他人のリプレイなら<c>false</c>。</summary>
    public required bool IsOwn { get; init; }

    /// <summary>自分の側（1 = 1P、2 = 2P）。キャラの色と自分の印の位置に使う。側が決まらないマッチは一覧に入らないので実際には<c>null</c>にならない。</summary>
    public required int? MySide { get; init; }

    /// <summary>自分の側が仮の判定か。リプレイの紐付けがないAdonisのネット対戦を1Pとみなしたもの。</summary>
    public required bool IsProvisional { get; init; }

    /// <inheritdoc/>
    public long? MarkReplayId { get; init; }

    /// <inheritdoc/>
    public required IReadOnlyList<StatsRound> Rounds { get; init; }

    /// <summary>印から数えた行の「自サイドの根拠」に出す文。</summary>
    public const string MarkBasisText = "印（HiganRTool）";

    public bool IsWin => Win == 1;

    public bool IsLoss => Win == 0;

    /// <inheritdoc/>
    public double RoundTimesWidth
        => StatsLeafColumns.For(Section).First(c => c.Field == StatsLeafField.RoundTimes).Width;

    private ReplayCell[]? _cells;

    /// <inheritdoc/>
    public IReadOnlyList<ReplayCell> Cells => _cells ??= BuildCells();

    private ReplayCell[] BuildCells()
    {
        var cols = StatsLeafColumns.For(Section);
        var cells = StatsCellBuilder.Build(cols, Text, StyleOf);
        // 自分のプレイなら自キャラに印を付ける。1Pは左、2Pは右
        var (lead, tail) = ReplayFormat.OwnMarks(MySide, IsOwn);
        var at = Array.FindIndex(cols, c => c.Field == StatsLeafField.MyCharacter);
        cells[at] = cells[at] with { LeadMark = lead, TailMark = tail };
        return cells;
    }

    private ReplayCell[]? _lead;
    private ReplayCell[]? _tail;

    /// <inheritdoc/>
    public IReadOnlyList<ReplayCell> LeadCells =>
        _lead ??= StatsCellBuilder.BeforeRoundTimes(StatsLeafColumns.For(Section), Cells);

    /// <inheritdoc/>
    public IReadOnlyList<ReplayCell> TailCells =>
        _tail ??= StatsCellBuilder.AfterRoundTimes(StatsLeafColumns.For(Section), Cells);

    /// <summary>列に出す文字列。</summary>
    public string Text(StatsLeafField f) => f switch
    {
        StatsLeafField.When => WhenText,
        // 印の行のSessionIdは仮の負の番号なので出さない
        StatsLeafField.Session => MarkReplayId is null
            ? SessionId.ToString(CultureInfo.InvariantCulture) : StatsFormat.Missing,
        StatsLeafField.OpponentName => StatsLabels.OpponentName(OpponentName),
        StatsLeafField.MyCharacter => StatsLabels.Character(MyCharacter),
        StatsLeafField.FoeCharacter => StatsLabels.Character(FoeCharacter),
        StatsLeafField.Result => Win switch { 1 => L.T("勝"), 0 => L.T("負"), _ => StatsFormat.Missing },
        StatsLeafField.RoundScore => RoundWins.ToString(CultureInfo.InvariantCulture) + " - "
                                     + RoundLosses.ToString(CultureInfo.InvariantCulture),
        StatsLeafField.Time => ReplayFormat.Frames(Frames),
        // 画面では色を付けるためにRoundsから描く。この文字列は出力と検査が読む
        StatsLeafField.RoundTimes => StatsCellBuilder.RoundTimesText(Rounds),
        StatsLeafField.SpellScore => StatsFormat.Number(SpellPoints),
        // 印の行は側を印から決めている
        StatsLeafField.SideBasis => MarkReplayId is not null ? L.T(MarkBasisText)
                                    : IsProvisional ? L.T("仮（1Pとみなしています）") : L.T("確定"),
        _ => throw new InvalidOperationException("Matchの葉に" + f + "のマス目が書かれていない"),
    };

    /// <inheritdoc/>
    public double? SortNumber(StatsLeafField f) => f switch
    {
        // 印の行はマッチの番号がないので末尾に置く
        StatsLeafField.Session => MarkReplayId is null ? SessionId : null,
        // 数で並べると勝ちと負けがそれぞれまとまる
        StatsLeafField.Result => Win,
        StatsLeafField.Time => Frames,
        StatsLeafField.SpellScore => SpellPoints,
        // キャラは画面用の順。知らないキャラはnullになり末尾に並ぶ
        StatsLeafField.MyCharacter => ReplayLabels.DisplayRank(MyCharacter),
        StatsLeafField.FoeCharacter => ReplayLabels.DisplayRank(FoeCharacter),
        // 文字列で並べる列。日時は「yyyy/MM/dd HH:mm:ss」の形なので文字列でも日時の順になる
        StatsLeafField.When or StatsLeafField.OpponentName
            or StatsLeafField.RoundScore
            or StatsLeafField.RoundTimes or StatsLeafField.SideBasis => null,
        _ => throw new InvalidOperationException("Matchの葉に" + f + "の並べ替えが書かれていない"),
    };

    private CellStyle StyleOf(StatsLeafColumn c) => c.Field switch
    {
        // 青と橙は1Pと2Pの色なので結果は太字と薄い文字で分ける
        StatsLeafField.Result => Win switch { 1 => CellStyle.Win, 0 => CellStyle.Faint, _ => CellStyle.Muted },
        // キャラはそのマッチの側の色にする。側が分からなければ列の色
        StatsLeafField.MyCharacter => SideStyle(MySide, c.Style),
        StatsLeafField.FoeCharacter => SideStyle(MySide is 1 or 2 ? 3 - MySide : null, c.Style),
        _ => c.Style,
    };

    private static CellStyle SideStyle(int? side, CellStyle fallback)
        => side switch { 1 => CellStyle.P1, 2 => CellStyle.P2, _ => fallback };
}

/// <summary>Story / Extraの個別の一覧の1行（1つの面の1ラウンド）。</summary>
internal sealed class StatsStageRow : IStatsLeafRow
{
    /// <inheritdoc/>
    public required long SessionId { get; init; }

    public required string WhenText { get; init; }

    /// <summary>印はHiganRToolのネット対戦にしかないのでいつも<c>null</c>。</summary>
    public long? MarkReplayId => null;

    /// <summary>0 = Story、1 = Extra。</summary>
    public required int? Mode { get; init; }

    public required int? Difficulty { get; init; }

    public required int? MyCharacter { get; init; }

    public required bool IsOwn { get; init; }

    /// <summary>面（<c>stages.stage_number</c>）。</summary>
    public required int? Stage { get; init; }

    /// <summary>面の相手（<c>stages.opponent_character</c>）。</summary>
    public required int? FoeCharacter { get; init; }

    public required int? Round { get; init; }

    public required int? Frames { get; init; }

    /// <summary>終了スコア。ラウンドを終えた時点の通しのスコア。</summary>
    public required long? Reach { get; init; }

    public required long? Segment { get; init; }

    /// <summary>クリアボーナス。面をクリアしたときの最後のラウンドにだけ入る。ほかは<c>null</c>。</summary>
    public required long? ClearBonus { get; init; }

    public required string? Status { get; init; }

    /// <summary>終了スコアからこのラウンドのクリアボーナスを引いた値。前の面までのクリアボーナスは残る。</summary>
    public long? ReachExBonus => Reach is long v ? v - (ClearBonus ?? 0) : null;

    /// <summary>区間スコアからクリアボーナスを引いた値。</summary>
    public long? SegmentExBonus => Segment is long v ? v - (ClearBonus ?? 0) : null;

    /// <summary>面の全ラウンド。面が何ラウンドで終わったかが絞り込みで変わらないように絞り込む前の行から作ったもの。</summary>
    public required IReadOnlyList<StatsRound> AllRoundsOfStage { get; init; }

    /// <inheritdoc/>
    public IReadOnlyList<StatsRound> Rounds => _rounds ??= MarkCurrent();

    private IReadOnlyList<StatsRound>? _rounds;

    private IReadOnlyList<StatsRound> MarkCurrent()
    {
        // 同じ面の行はどれも同じラウンドの並びを出すのでこの行のラウンドを太字にして区別する
        var list = new StatsRound[AllRoundsOfStage.Count];
        for (var i = 0; i < list.Length; i++)
        {
            var r = AllRoundsOfStage[i];
            list[i] = r with { IsCurrent = Round is int cur && r.Number == cur };
        }
        return list;
    }

    /// <inheritdoc/>
    public double RoundTimesWidth
        => StatsLeafColumns.Story.First(c => c.Field == StatsLeafField.RoundTimes).Width;

    private ReplayCell[]? _cells;

    /// <inheritdoc/>
    public IReadOnlyList<ReplayCell> Cells
        => _cells ??= StatsCellBuilder.Build(StatsLeafColumns.Story, Text, c => c.Style);

    private ReplayCell[]? _lead;
    private ReplayCell[]? _tail;

    /// <inheritdoc/>
    public IReadOnlyList<ReplayCell> LeadCells =>
        _lead ??= StatsCellBuilder.BeforeRoundTimes(StatsLeafColumns.Story, Cells);

    /// <inheritdoc/>
    public IReadOnlyList<ReplayCell> TailCells =>
        _tail ??= StatsCellBuilder.AfterRoundTimes(StatsLeafColumns.Story, Cells);

    /// <summary>列に出す文字列。</summary>
    public string Text(StatsLeafField f) => f switch
    {
        StatsLeafField.When => WhenText,
        StatsLeafField.Session => SessionId.ToString(CultureInfo.InvariantCulture),
        StatsLeafField.Stage => Stage is int s ? s.ToString(CultureInfo.InvariantCulture) : "",
        StatsLeafField.RoundNumber => StatsLabels.Round(Round),
        StatsLeafField.FoeCharacter => StatsLabels.Character(FoeCharacter),
        StatsLeafField.Reach => StatsFormat.Number(Reach),
        StatsLeafField.ReachExBonus => StatsFormat.Number(ReachExBonus),
        StatsLeafField.Segment => StatsFormat.Number(Segment),
        StatsLeafField.ClearBonus => StatsFormat.Number(ClearBonus),
        StatsLeafField.SegmentExBonus => StatsFormat.Number(SegmentExBonus),
        StatsLeafField.Time => ReplayFormat.Frames(Frames),
        StatsLeafField.RoundTimes => StatsCellBuilder.RoundTimesText(Rounds),
        _ => throw new InvalidOperationException("Storyの葉に" + f + "のマス目が書かれていない"),
    };

    /// <inheritdoc/>
    public double? SortNumber(StatsLeafField f) => f switch
    {
        StatsLeafField.Session => SessionId,
        StatsLeafField.Stage => Stage,
        StatsLeafField.RoundNumber => Round,
        StatsLeafField.Reach => Reach,
        StatsLeafField.ReachExBonus => ReachExBonus,
        StatsLeafField.Segment => Segment,
        StatsLeafField.ClearBonus => ClearBonus,
        StatsLeafField.SegmentExBonus => SegmentExBonus,
        StatsLeafField.Time => Frames,
        // キャラは画面用の順。知らないキャラはnullになり末尾に並ぶ
        StatsLeafField.FoeCharacter => ReplayLabels.DisplayRank(FoeCharacter),
        // 文字列で並べる列
        StatsLeafField.When or StatsLeafField.RoundTimes => null,
        _ => throw new InvalidOperationException("Storyの葉に" + f + "の並べ替えが書かれていない"),
    };
}

/// <summary>個別の一覧のマスを作る。</summary>
internal static class StatsCellBuilder
{
    public static ReplayCell[] Build(StatsLeafColumn[] cols, Func<StatsLeafField, string> text,
                                     Func<StatsLeafColumn, CellStyle> style)
    {
        var cells = new ReplayCell[cols.Length];
        for (var i = 0; i < cols.Length; i++)
            cells[i] = new ReplayCell(text(cols[i].Field), cols[i].Width, cols[i].RightAligned, style(cols[i]));
        return cells;
    }

    /// <summary>ラウンドごとの時間を1本の文字列にする。出力と検査が読む。画面の文字もこれと同じになる。</summary>
    public static string RoundTimesText(IReadOnlyList<StatsRound> rounds)
        => string.Join(" / ", rounds.Select(r => r.Text));

    /// <summary>ラウンドごとの時間の列より前のマス。</summary>
    public static ReplayCell[] BeforeRoundTimes(StatsLeafColumn[] cols, IReadOnlyList<ReplayCell> cells)
        => Split(cols, cells, before: true);

    /// <summary>ラウンドごとの時間の列より後ろのマス。</summary>
    public static ReplayCell[] AfterRoundTimes(StatsLeafColumn[] cols, IReadOnlyList<ReplayCell> cells)
        => Split(cols, cells, before: false);

    private static ReplayCell[] Split(StatsLeafColumn[] cols, IReadOnlyList<ReplayCell> cells,
                                      bool before)
    {
        int at = Array.FindIndex(cols, c => c.Field == StatsLeafField.RoundTimes);
        // ラウンドごとの時間の列がなければすべて前に入れる
        if (at < 0 || at >= cells.Count) return before ? [.. cells] : [];
        var outv = new List<ReplayCell>(cells.Count);
        for (var i = 0; i < cells.Count; i++)
            if (i != at && (i < at) == before) outv.Add(cells[i]);
        return [.. outv];
    }
}

/// <summary>要約カード1枚。</summary>
/// <param name="Key">カードの鍵。設定ファイルの並びと隠すカードに保存する。画面の名前と違うカードがある（<see cref="StatsLeafQuery.CardNames"/>）。</param>
/// <param name="Note">値に添える件数や未集計の数。</param>
internal sealed record StatsCard(string Key, string Value, string Note)
{
    /// <summary>画面に出す見出し。設定ファイルには<see cref="Key"/>を使う。</summary>
    public string Label => StatsText.Word(Key);

    public bool HasNote => Note.Length > 0;

    /// <summary>出典の文。最高最終スコア・終了スコアの最高・ラウンド最長時間のカードにだけ付く。</summary>
    /// <remarks><see cref="Value"/>と<see cref="Note"/>は出力の期待値と1文字ずつ比べるので出典はそこに足さず別に持つ。</remarks>
    public string Source { get; init; } = "";

    public bool HasSource => Source.Length > 0;
}

/// <summary>要約カードの群。</summary>
internal sealed record StatsCardGroup(IReadOnlyList<StatsCard> Cards)
{
    /// <summary>いちばん左の群か。画面に出すときに設定する。</summary>
    public bool IsFirst { get; init; }

    /// <summary>群の前に区切り線を引くか。いちばん左の群と、カードが1枚だけの群には引かない。</summary>
    public bool HasDivider => !IsFirst && Cards.Count > 1;
}

// 全組み合わせ表

/// <summary>マスの色。</summary>
/// <remarks>1Pと2Pの色を使うがこの表では1P / 2Pの意味はない。</remarks>
internal enum StatsMatrixTint
{
    None,
    /// <summary>青。</summary>
    P1,
    /// <summary>橙。</summary>
    P2,
}

/// <summary>全組み合わせ表の列の幅。</summary>
internal static class StatsMatrixLayout
{
    /// <summary>左端の自キャラの列の幅。</summary>
    public const double HeaderWidth = 84;

    /// <summary>マス1つの幅。いちばん長いキャラ名（5文字）が入る。</summary>
    public const double CellWidth = 68;
}

/// <summary>全組み合わせ表のマス。見出しのマスにも使う。</summary>
internal sealed class StatsMatrixCell
{
    /// <summary>マスに出す文字列。見出しならキャラ名、対戦があれば<c>勝った数/対戦数</c>、未対戦なら<c>—</c>。</summary>
    public required string Text { get; init; }

    public required double Width { get; init; }

    public required string Tip { get; init; }

    /// <summary>見出しのマスか。左上の角も含む。</summary>
    public required bool IsHeader { get; init; }

    /// <summary>左端の自キャラの見出しか。このマスだけ左寄せにする。</summary>
    public required bool IsRowHeader { get; init; }

    /// <summary>自キャラと相手キャラが同じマスか。</summary>
    public required bool IsSelf { get; init; }

    public required StatsMatrixTint Tint { get; init; }

    /// <summary>色の濃さ（0〜1）。</summary>
    public required double Alpha { get; init; }

    /// <summary>押した後のパンくず。押せないマスは<c>null</c>。</summary>
    public required IReadOnlyList<string>? Pick { get; init; }

    /// <summary>対CPUで対戦したが1勝もしていないマスか。色が付かないので未対戦と区別するために枠を付ける。</summary>
    public bool IsNoWin { get; init; }

    /// <summary>未対戦のマスか。文字を薄くする。</summary>
    public bool IsMissing => !IsHeader && Text == StatsFormat.Missing;

    public bool CanPick => Pick is not null;

    /// <summary>吹き出しの文。なければ<c>null</c>にして空の吹き出しを出さない。</summary>
    public string? TipOrNull => Tip.Length == 0 ? null : Tip;

    /// <summary>マスの色をCSSの形の文字列にしたもの。出力と検査だけが読む。期待値と1文字ずつ比べる。</summary>
    public string ColorSpec => Tint == StatsMatrixTint.None
        ? ""
        : "background:rgba(var(--" + (Tint == StatsMatrixTint.P1 ? "cush" : "cush2") + "),"
          + StatsFormat.Fixed3(Alpha) + ")";

    /// <summary>画面に塗る色。</summary>
    /// <remarks>色を付けないマスも<c>null</c>ではなく<c>Transparent</c>にする。<c>null</c>だとクリックに反応しないのでそのマスだけ押せなくなる。</remarks>
    public Avalonia.Media.IBrush Background => Tint == StatsMatrixTint.None
        ? Avalonia.Media.Brushes.Transparent
        : new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(
            (byte)Math.Round(Alpha * 255, MidpointRounding.AwayFromZero),
            Tint == StatsMatrixTint.P1 ? (byte)0x5b : (byte)0xff,
            Tint == StatsMatrixTint.P1 ? (byte)0xc8 : (byte)0x8a,
            Tint == StatsMatrixTint.P1 ? (byte)0xff : (byte)0x5b));
}

/// <summary>全組み合わせ表の1行。</summary>
/// <param name="Cells">左端は自キャラの見出し。</param>
/// <param name="IsHeaderRow">相手キャラの見出しが並ぶ先頭の行か。</param>
internal sealed record StatsMatrixRow(IReadOnlyList<StatsMatrixCell> Cells, bool IsHeaderRow);

/// <summary>全組み合わせ表。縦が自キャラ、横が相手キャラ。マスは「勝った数/対戦数」。</summary>
/// <remarks>対戦の区分だけで使う。出せる条件は<see cref="StatsLeafQuery.BuildMatrix"/>を参照。</remarks>
internal sealed class StatsMatrix
{
    /// <summary>先頭の行は相手キャラの見出し。</summary>
    public required IReadOnlyList<StatsMatrixRow> Rows { get; init; }

    public required string Title { get; init; }

    /// <summary>色と押したときの動作の説明。</summary>
    public required IReadOnlyList<string> Legend { get; init; }

    /// <summary>表の元になった対戦の数。</summary>
    public required int SourceCount { get; init; }

    /// <summary>キャラが分からず、どのマスにも入らなかった対戦の数。</summary>
    public required int OutsideCount { get; init; }
}
