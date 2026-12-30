using System.Globalization;

namespace TH09.Shell.Data;

/// <summary>リプレイタブの表の区分。StoryとExtraは難易度の列で見分けられるので1つの表にまとめる。</summary>
internal enum ReplaySection
{
    /// <summary><c>replays.mode</c>が0（Story）か1（Extra）。</summary>
    StoryExtra,

    /// <summary><c>replays.mode</c>が2。</summary>
    Match,
}

/// <summary>自分がリプレイのどちら側か。番号は<c>replays.own_override</c>と<c>owner_side</c>の値と同じ。</summary>
internal enum OwnSide
{
    /// <summary>他人のリプレイ。未判定（NULL）のリプレイも含む。</summary>
    None = 0,

    /// <summary>自分が1P。</summary>
    P1 = 1,

    /// <summary>自分が2P。</summary>
    P2 = 2,

    /// <summary>自分のリプレイだが側が分からない。自分のリプレイだけに絞り込んでも残るが、1Pと2Pの色は付かない。</summary>
    Unknown = 3,
}

/// <summary>Matchの人とCPUの組み合わせ。画面ではCPUを「式」と書く。</summary>
/// <remarks>
/// 番号はゲームのMatch Modeメニューの選択値（<c>0x004A7EA4</c>）に合わせてある。ゲームの側には4（特殊）もある。
/// リプレイヘッダの<c>+0x1E5</c>にも同じ選択値があるが、復号結果の<c>decoded_json</c>には入れていない。
/// 分類の決め方は<see cref="ReplayListQuery.ResolveMatchMode(string?, int?, int?)"/>を参照。
/// </remarks>
internal enum MatchMode
{
    /// <summary>どちらかの側が分からない。ゲームの選択値と重ならないように負の数にしてある。</summary>
    Unknown = -1,

    /// <summary>人対人。</summary>
    HumanVsHuman = 0,

    /// <summary>人対式。1Pが人で2PがCPU。</summary>
    HumanVsCpu = 1,

    /// <summary>式対人。1PがCPUで2Pが人。</summary>
    CpuVsHuman = 2,

    /// <summary>式対式。</summary>
    CpuVsCpu = 3,
}

/// <summary>一覧の並べ替えに使う列。表示する文字列ではなく元の値で比べる。</summary>
internal enum ReplaySortKey
{
    DateTime,
    Difficulty,
    P1Character,
    P1Name,
    /// <summary>2Pのキャラ（Matchのみ）。</summary>
    P2Character,
    /// <summary>2Pのプレイヤー名（Matchのみ）。</summary>
    P2Name,
    /// <summary>最終スコア（Story / Extraのみ）。</summary>
    Score,
    /// <summary>残機（Story / Extraのみ）。</summary>
    Lives,
    /// <summary>到達（Story / Extraのみ）。</summary>
    Reach,
    /// <summary>全ラウンドの合計時間。</summary>
    Time,
    /// <summary>結果（Story / Extraのみ）。</summary>
    Result,
    OwnSide,
    /// <summary>種別。並びは<see cref="RecordKind"/>の番号の順。</summary>
    Kind,
}

/// <summary>マスの文字の描き方。</summary>
internal enum CellStyle
{
    Normal,
    /// <summary>控えめな色。日時や結果に使う。</summary>
    Muted,
    P1,
    P2,
    /// <summary>白の太字。統計の個別の一覧の「勝」に使う。</summary>
    Win,
    /// <summary>薄い色。統計の個別の一覧の「負」に使う。</summary>
    Faint,
}

/// <summary>リプレイの一覧の列1つ。</summary>
/// <param name="Key">並べ替えに使う列。nullなら並べ替えられない。</param>
/// <param name="Body">並べ替えの印の分を除いた幅。</param>
/// <param name="Ctx">見出しと同じ日本語が別の英語に訳されているときに、訳を区別するための文脈。</param>
internal sealed record ReplayColumn(string Label, ReplaySortKey? Key, double Body,
                                    bool RightAligned = false, CellStyle Style = CellStyle.Normal,
                                    string? Ctx = null)
{
    /// <summary>列の幅。並べ替えられる列には並べ替えの印を出す幅を足す。見出しとマスの両方に使う。</summary>
    public double Width => Body + (IsSortable ? Data.SortMark.SeatWidth : 0);

    public bool IsSortable => Key is not null;
}

/// <summary>表の1マス。リプレイ・履歴・統計の表で使う。</summary>
internal sealed record ReplayCell(string Text, double Width, bool RightAligned, CellStyle Style)
{
    /// <summary>背景の濃さ（0〜1）。0なら塗らない。</summary>
    public double Cushion { get; init; }

    /// <summary>背景の色。1Pと同じ青の濃淡にする。灰色の濃淡では値の多い少ないを読み取りにくいため。</summary>
    public Avalonia.Media.IBrush CushionBrush => Cushion <= 0
        ? Avalonia.Media.Brushes.Transparent
        : new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(
            (byte)Math.Round(Cushion * 255, MidpointRounding.AwayFromZero), 0x5b, 0xc8, 0xff));

    public bool IsMuted => Style == CellStyle.Muted;
    public bool IsP1 => Style == CellStyle.P1;
    public bool IsP2 => Style == CellStyle.P2;
    public bool IsWin => Style == CellStyle.Win;
    public bool IsFaint => Style == CellStyle.Faint;

    /// <summary>文字の左に付ける自分の印。なければ空。</summary>
    /// <remarks><see cref="Text"/>には入れない。出力では印のない文字列を使うため。</remarks>
    public string LeadMark { get; init; } = "";

    /// <summary>文字の右に付ける自分の印。なければ空。</summary>
    public string TailMark { get; init; } = "";

    /// <summary>先頭の文字だけをサイドの色にするときのサイド（1 / 2）。0なら全体を<see cref="Style"/>の色で描く。履歴の結果の「1P」「2P」に使う。</summary>
    public int LeadSide { get; init; }

    /// <summary>サイドの色で描く先頭の文字数。</summary>
    public int LeadLength { get; init; }

    public string P1Lead => LeadSide == 1 ? Text[..LeadLength] : "";

    public string P2Lead => LeadSide == 2 ? Text[..LeadLength] : "";

    /// <summary>サイドの色にする先頭を除いた残り。</summary>
    public string Body => LeadSide is 1 or 2 ? Text[LeadLength..] : Text;

    public string DisplayText => LeadMark + Text + TailMark;
}

/// <summary>リプレイの一覧の列の並び・幅・見出し。見出しの行とデータの行の両方をこの表から作る。</summary>
internal static class ReplayColumns
{
    /// <summary>Story / Extraの列。</summary>
    public static readonly ReplayColumn[] Story =
    [
        new("日時", ReplaySortKey.DateTime, 118, Style: CellStyle.Muted),
        new("難易度", ReplaySortKey.Difficulty, 84),
        new("1P", ReplaySortKey.P1Character, 76, Style: CellStyle.P1),
        new("Player1", ReplaySortKey.P1Name, 118),
        // 設定画面の「スコア」は単位なのでscoreと訳してある。見出しはScoreにするのでCtxで訳を分ける
        new("スコア", ReplaySortKey.Score, 112, RightAligned: true, Ctx: "column"),
        new("残機", ReplaySortKey.Lives, 52, RightAligned: true),
        new("到達", ReplaySortKey.Reach, 56, RightAligned: true),
        new("時間", ReplaySortKey.Time, 58, RightAligned: true),
        new("結果", ReplaySortKey.Result, 56, Style: CellStyle.Muted),
        new(RecordKinds.Header, ReplaySortKey.Kind, RecordKinds.Width, Style: CellStyle.Muted),
    ];

    /// <summary>Matchの列。「ラウンド別時間」は1つのマスに色の違う値を並べるのでこの表には入れず、<c>ReplayTabView.axaml</c>で最後に足す。</summary>
    public static readonly ReplayColumn[] Match =
    [
        new("日時", ReplaySortKey.DateTime, 118, Style: CellStyle.Muted),
        new("1P", ReplaySortKey.P1Character, 76, Style: CellStyle.P1),
        new("Player1", ReplaySortKey.P1Name, 118),
        new("2P", ReplaySortKey.P2Character, 76, Style: CellStyle.P2),
        new("Player2", ReplaySortKey.P2Name, 118),
        new("難易度", ReplaySortKey.Difficulty, 84),
        new("合計", ReplaySortKey.Time, 52, RightAligned: true),
        new(RecordKinds.Header, ReplaySortKey.Kind, RecordKinds.Width, Style: CellStyle.Muted),
    ];

    /// <summary>自分の印（●）の列の幅。</summary>
    public const double OwnMarkWidth = 30;

    /// <summary>左端のチェックの列の幅。</summary>
    public const double CheckWidth = 28;

    /// <summary>「ラウンド別時間」の列の幅。</summary>
    public const double RoundTimesWidth = 172;

    public static ReplayColumn[] For(ReplaySection section)
        => section == ReplaySection.Match ? Match : Story;
}

/// <summary>「ラウンド別時間」に出す1ラウンドの時間。</summary>
/// <param name="Frames"><c>rounds.duration_frames</c>。60フレームで1秒。</param>
/// <param name="WinnerSide">勝った側（1 / 2）。決まっていなければnull。</param>
internal sealed record RoundTime(int? Frames, int? WinnerSide)
{
    /// <summary>後ろにラウンドが続くか。区切りの「/」を出すかを決める。</summary>
    public bool HasNext { get; init; }

    public string Text => ReplayFormat.Frames(Frames);

    public bool IsP1Win => WinnerSide == 1;

    public bool IsP2Win => WinnerSide == 2;
}

/// <summary>リプレイの一覧の1行。読み込んだ後に変わるのは<see cref="IsChecked"/>だけ。</summary>
internal sealed class ReplayListRow : System.ComponentModel.INotifyPropertyChanged
{
    /// <summary><c>replays.replay_id</c>。</summary>
    public required long ReplayId { get; init; }

    /// <summary>紐付いているマッチ（<c>session_replays.session_id</c>）。ないときと、別の対戦かもしれないので使わないときはnull。</summary>
    public required long? SessionId { get; init; }

    /// <summary>紐付いているマッチの数。2以上のときは番号が最小のマッチを<see cref="SessionId"/>の候補にする。</summary>
    public required int SessionCount { get; init; }

    public required ReplaySection Section { get; init; }

    /// <summary><c>replays.mode</c>の値。0 = Story、1 = Extra、2 = Match。</summary>
    public required int? Mode { get; init; }

    /// <summary><c>replays.difficulty</c>の値。名前は<see cref="ReplayLabels.Difficulties"/>にある。</summary>
    public required int? Difficulty { get; init; }

    public string DifficultyText => ReplayLabels.Difficulty(Difficulty);

    /// <summary>日時。分からなければnull。決め方は<see cref="ReplayListQuery.ResolvePlayedAt"/>を参照。</summary>
    public required DateTime? PlayedAt { get; init; }

    /// <summary><see cref="PlayedAt"/>に時刻があるか。なければ日付だけを出す。</summary>
    public required bool PlayedAtHasTime { get; init; }

    public string PlayedAtText => ReplayFormat.PlayedAt(PlayedAt, PlayedAtHasTime);

    /// <summary>1PのキャラID（<c>replays.p1_char</c>）。</summary>
    public required int? P1Character { get; init; }

    /// <summary>2PのキャラID（<c>replays.p2_char</c>。Story / ExtraではNULL）。</summary>
    public required int? P2Character { get; init; }

    public string P1CharacterText => ReplayLabels.Character(P1Character);

    public string P2CharacterText => ReplayLabels.Character(P2Character);

    public required string? P1Name { get; init; }

    public required string? P2Name { get; init; }

    public string P1NameText => P1Name ?? ReplayFormat.Missing;

    public string P2NameText => P2Name ?? ReplayFormat.Missing;

    public required OwnSide Own { get; init; }

    /// <summary>自分のリプレイか。側が分からないものも含む。</summary>
    public bool IsOwn => Own != OwnSide.None;

    public bool IsOwnP1 => Own == OwnSide.P1;

    public bool IsOwnP2 => Own == OwnSide.P2;

    public string OwnMark => Own == OwnSide.None ? "" : "●";

    public required MatchMode MatchMode { get; init; }

    public string MatchModeText => L.T(ReplayLabels.MatchMode(MatchMode));

    /// <summary>最終スコア。面の終了スコア（<c>stages.score_at_end</c>）の最大。Matchではnull。</summary>
    /// <remarks><c>decoded_json</c>の面ごとのスコアは使わない。最後の面で稼いだスコアとクリアボーナスが入らないため。</remarks>
    public required long? FinalScore { get; init; }

    public string FinalScoreText => FinalScore is long v
        ? v.ToString("N0", CultureInfo.InvariantCulture) : ReplayFormat.Missing;

    /// <summary>残機（最後の面の<c>stages.lives_at_end</c>）。Matchではnull。</summary>
    public required double? Lives { get; init; }

    public string LivesText => ReplayFormat.Lives(Lives);

    /// <summary>到達した面（<c>stages.stage_number</c>）。Matchではnull。</summary>
    public required int? ReachStage { get; init; }

    /// <summary>最後のラウンドの番号（<c>rounds.round_number</c>）。Matchではnull。</summary>
    public required int? ReachRound { get; init; }

    public string ReachText => ReplayFormat.Reach(ReachStage, ReachRound);

    public int? ReachOrder => ReplayFormat.ReachOrder(ReachStage, ReachRound);

    /// <summary>全ラウンドの長さ（<c>rounds.duration_frames</c>）の合計。1つも分からなければnull。</summary>
    public required long? TotalFrames { get; init; }

    public string TotalTimeText => ReplayFormat.Frames(TotalFrames);

    /// <summary>最終面に勝って終わったか。面が分からないときとMatchではnull。</summary>
    /// <remarks>最後の面が9面で<c>status</c>が<c>completed</c>、<c>winner_side</c>が1なら<c>true</c>。Storyは負けても同じ面をやり直す。リプレイは9面に勝った後にしか保存されないのでリプレイから作った行はほとんどが<c>true</c>になる。</remarks>
    public required bool? Completed { get; init; }

    public string ResultText => Completed switch
    {
        true => L.T("完走"),
        false => L.T("中断"),
        null => ReplayFormat.Missing,
    };

    /// <summary>ラウンドごとの時間。Story / Extraでは空。</summary>
    public required IReadOnlyList<RoundTime> Rounds { get; init; }

    /// <summary>リプレイの復号の結果（<c>replays.decode_status</c>）。一覧の列には出さない。</summary>
    public required string? DecodeStatus { get; init; }

    /// <summary>保存元（<c>replays.source</c>）。一覧の列には出さない。</summary>
    public required string? Source { get; init; }

    /// <summary>置き場所のフルパス（<c>replay_paths.full_path</c>）。2つ以上あれば今の置き場所を優先する。右クリックの「エクスプローラーで表示」で使う。</summary>
    public required string? FullPath { get; init; }

    /// <summary>利用者が手で決めた所有（<c>replays.own_override</c>）。右クリックのメニューで今の選択に印を付けるのに使う。</summary>
    /// <remarks>
    /// <see cref="Own"/>にはこの値を反映してある。
    /// null = 自動判定に従う
    /// 0 = 他人
    /// 1 = 自分（1P）
    /// 2 = 自分（2P）
    /// 3 = 自分だが側は不明
    /// </remarks>
    public required int? OwnOverride { get; init; }

    /// <summary>種別。行はすべてリプレイなので<see cref="RecordKind.SessionOnly"/>にはならない。</summary>
    public required RecordKind Kind { get; init; }

    /// <summary>HiganRToolで修復したコピーで、元のリプレイも登録されているか。元のリプレイの行は一覧に出さない。</summary>
    public bool FixedCopy { get; init; }

    public string KindText => L.T(RecordKinds.Text(Kind)) + (FixedCopy ? L.T(RecordKinds.FixedCopySuffix) : "");

    // 左端のチェック

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    private bool _isChecked;

    /// <summary>左端のチェック。</summary>
    /// <remarks>行は読み直すたびに作り直されるのでどの行をチェックしたかは<c>ReplayTabViewModel</c>が<c>ReplayId</c>の集合で持つ。画面でチェックが変わったら<see cref="Toggled"/>で集合に知らせる。</remarks>
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value) return;
            _isChecked = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsChecked)));
            Toggled?.Invoke(this, value);
        }
    }

    /// <summary><c>ReplayTabViewModel</c>の集合の内容を行に反映する。<see cref="Toggled"/>は呼ばない。</summary>
    public void SetCheckedFromSet(bool value)
    {
        if (_isChecked == value) return;
        _isChecked = value;
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsChecked)));
    }

    /// <summary>チェックが変わったときに呼ぶ関数。<c>ReplayTabViewModel</c>が設定する。</summary>
    public Action<ReplayListRow, bool>? Toggled { get; set; }

    public bool IsMatchRow => Section == ReplaySection.Match;

    private ReplayCell[]? _cells;

    /// <summary>行のマス。<see cref="ReplayColumns"/>の並びから作るので見出しとずれない。</summary>
    public IReadOnlyList<ReplayCell> Cells
    {
        get
        {
            if (_cells is not null) return _cells;
            var cols = ReplayColumns.For(Section);
            var cells = new ReplayCell[cols.Length];
            for (var i = 0; i < cols.Length; i++)
                cells[i] = new ReplayCell(Text(cols[i].Key), cols[i].Width, cols[i].RightAligned, cols[i].Style);
            return _cells = cells;
        }
    }

    /// <summary>列に表示する文字列。</summary>
    public string Text(ReplaySortKey? key) => key switch
    {
        ReplaySortKey.DateTime => PlayedAtText,
        ReplaySortKey.Difficulty => DifficultyText,
        ReplaySortKey.P1Character => P1CharacterText,
        ReplaySortKey.P2Character => P2CharacterText,
        ReplaySortKey.P1Name => P1NameText,
        ReplaySortKey.P2Name => P2NameText,
        ReplaySortKey.Score => FinalScoreText,
        ReplaySortKey.Lives => LivesText,
        ReplaySortKey.Reach => ReachText,
        ReplaySortKey.Time => TotalTimeText,
        ReplaySortKey.Result => ResultText,
        ReplaySortKey.OwnSide => OwnMark,
        ReplaySortKey.Kind => KindText,
        _ => "",
    };
}

/// <summary>キャラ・難易度・区分などの表示名。</summary>
/// <remarks>同じ内容の<c>RecordLabels</c>はTH09.RulesとTH09.Driveだけに取り込まれるinternalな型なのでShellでは使えない。</remarks>
internal static class ReplayLabels
{
    // 添字がキャラID。ゲームが決めた番号なので並べ替えない
    public static readonly string[] Characters =
    [
        "霊夢", "魔理沙", "咲夜", "妖夢", "鈴仙", "チルノ", "リリカ", "ミスティア",
        "てゐ", "幽香", "文", "メディスン", "小町", "映姫", "メルラン", "ルナサ",
    ];

    /// <summary>画面でキャラを並べる順。中身はキャラID。</summary>
    /// <remarks>霊夢 / 魔理沙 / 咲夜 / 妖夢 / 鈴仙 / チルノ / リリカ / メルラン / ルナサ / ミスティア / てゐ / 文 / メディスン / 幽香 / 小町 / 映姫。</remarks>
    public static readonly int[] DisplayOrder =
        [0, 1, 2, 3, 4, 5, 6, 14, 15, 7, 8, 10, 11, 9, 12, 13];

    /// <summary>キャラが<see cref="DisplayOrder"/>の何番目か。表にないIDとnullではnull。</summary>
    /// <remarks>並べ替えの比較はnullを昇順でも降順でも最後に置く。大きな数で代用すると降順で先頭に来てしまう。</remarks>
    public static int? DisplayRank(int? id)
    {
        if (id is not int v) return null;
        var at = Array.IndexOf(DisplayOrder, v);
        return at >= 0 ? at : null;
    }

    // 添字がreplays.difficultyの値
    public static readonly string[] Difficulties = ["Easy", "Normal", "Hard", "Lunatic", "Extra"];

    // 添字がreplays.modeの値
    public static readonly string[] Modes = ["Story", "Extra", "Match"];

    // Matchの分類の表示名。「式」はCPU
    public const string HumanVsHumanText = "人対人";
    public const string HumanVsCpuText = "人対式";
    public const string CpuVsHumanText = "式対人";
    public const string CpuVsCpuText = "式対式";

    // CPUの側のプレイヤー名の代わりに出す文字
    public const string CpuName = "CPU";

    public static string Character(int? v)
        => v is int i && i >= 0 && i < Characters.Length ? Characters[i] : ReplayFormat.Missing;

    public static string Difficulty(int? v)
        => v is int i && i >= 0 && i < Difficulties.Length ? Difficulties[i] : ReplayFormat.Missing;

    public static string Mode(int? v)
        => v is int i && i >= 0 && i < Modes.Length ? Modes[i] : ReplayFormat.Missing;

    public static string MatchMode(MatchMode m) => m switch
    {
        Data.MatchMode.HumanVsHuman => HumanVsHumanText,
        Data.MatchMode.HumanVsCpu => HumanVsCpuText,
        Data.MatchMode.CpuVsHuman => CpuVsHumanText,
        Data.MatchMode.CpuVsCpu => CpuVsCpuText,
        _ => ReplayFormat.Missing,
    };
}

/// <summary>どの画面でも同じ形で表示するための書式。</summary>
internal static class ReplayFormat
{
    /// <summary>値がないときに出す文字列。</summary>
    public const string Missing = "—";

    public static string PlayedAt(DateTime? at, bool hasTime)
        => at is not DateTime t ? Missing
           : t.ToString(hasTime ? "yy/MM/dd HH:mm" : "yy/MM/dd", CultureInfo.InvariantCulture);

    /// <summary>自分の側のキャラ名に付ける印。</summary>
    public const string OwnMarkGlyph = "●";

    /// <summary>キャラ名に自分の印を付ける。1Pは左に、2Pは右に付けるので色がなくてもどちら側か分かる。</summary>
    public static string WithOwnMark(string character, int? side, bool isOwn)
    {
        var (lead, tail) = OwnMarks(side, isOwn);
        return lead + character + tail;
    }

    /// <summary>文字の左と右に付ける印。付けない側は空。<paramref name="side"/>が1でも2でもなければ両方とも空。</summary>
    public static (string Lead, string Tail) OwnMarks(int? side, bool isOwn)
        => !isOwn ? ("", "")
           : side == 1 ? (OwnMarkGlyph, "")
           : side == 2 ? ("", OwnMarkGlyph)
           : ("", "");

    /// <summary>到達の表示（<c>S9R2</c>の形）。</summary>
    public static string Reach(int? stage, int? round) => stage is int s
        ? "S" + s.ToString(CultureInfo.InvariantCulture)
          + (round is int r ? "R" + r.ToString(CultureInfo.InvariantCulture) : "")
        : Missing;

    /// <summary>到達で並べ替えるときの値（面 × 100 + ラウンド）。</summary>
    public static int? ReachOrder(int? stage, int? round) => stage is int s ? s * 100 + (round ?? 0) : null;

    /// <summary>フレーム数を<c>mm:ss</c>にする。60フレームで1秒。</summary>
    /// <remarks>先に秒へ丸めてから分と秒に分ける。後で丸めると59.95秒が「00:60」になる。</remarks>
    public static string Frames(long? frames)
    {
        if (frames is not long f) return Missing;
        // ちょうど0.5秒は偶数の秒に丸める。丸め方を変えると表示が1秒ずれる行が出る
        var seconds = Math.Round(f / 60.0, MidpointRounding.ToEven);
        var minutes = (int)(seconds / 60);
        var rest = (int)(seconds - minutes * 60);
        return minutes.ToString("00", CultureInfo.InvariantCulture) + ":" + rest.ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary>フレーム数を0.1秒まで出す（<c>mm:ss.s</c>）。配信パネルとプレイタブで使う。</summary>
    /// <remarks>0.1秒は6フレームなので<c>(f + 3) / 6</c>で四捨五入する。浮動小数で計算するとちょうど0.05秒の値を切り上げるか切り捨てるかが値によって変わる。</remarks>
    public static string FineFrames(long? frames)
    {
        if (frames is not long f) return Missing;
        var tenths = (Math.Abs(f) + 3) / 6;
        var minutes = tenths / 600;
        var rest = tenths - minutes * 600;      // 0〜599（0.1秒きざみ）
        return (f < 0 ? "-" : "")
               + minutes.ToString("00", CultureInfo.InvariantCulture) + ":"
               + (rest / 10).ToString("00", CultureInfo.InvariantCulture) + "."
               + (rest % 10).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>差を出すための符号付きの<see cref="FineFrames"/>。0にも「+」を付ける。</summary>
    public static string SignedFineFrames(long frames)
        => (frames < 0 ? "-" : "+") + FineFrames(Math.Abs(frames));

    /// <inheritdoc cref="Frames(long?)"/>
    public static string Frames(int? frames) => Frames(frames is int v ? v : (long?)null);

    /// <summary>残機。整数なら小数点を付けず、端数があれば小数1桁まで出す。</summary>
    /// <remarks><c>stages.lives_at_end</c>は残機の数そのもの。ライフの生の値（<c>life_1_raw_at_end</c>など）と違って2で割らない。</remarks>
    public static string Lives(double? v)
    {
        if (v is not double d) return Missing;
        return Math.Abs(d - Math.Round(d)) < 1e-9
            ? ((long)Math.Round(d)).ToString(CultureInfo.InvariantCulture)
            : d.ToString("0.0", CultureInfo.InvariantCulture);
    }
}
