using System.Globalization;

namespace TH09.Shell.Data;

/// <summary>ラウンド表の列の種類。</summary>
/// <remarks>値を足したら<see cref="ReplayDetailRow.Text"/>のswitchにも足す。足さないと表示するときに例外になる。ラウンド表はラウンドの順に固定で並べ替えられないので一覧の<see cref="ReplaySortKey"/>とは分けてある。</remarks>
internal enum DetailField
{
    /// <summary>行の名前。Matchは<c>R1</c>、Story / Extraは<c>S7R1</c>の形。</summary>
    Label,
    Opponent,
    Field,
    Bgm,
    /// <summary>ラウンドを終えた時点の通しのスコア。</summary>
    EndScore,
    /// <summary><see cref="EndScore"/>からそのラウンドのクリアボーナスを引いた値。</summary>
    EndScoreExCb,
    /// <summary>そのラウンドで増えたスコア。</summary>
    SegmentScore,
    ClearBonus,
    /// <summary><see cref="SegmentScore"/>からクリアボーナスを引いた値。</summary>
    SegmentExCb,
    Lives,
    Life,
    Time,
    /// <summary>カード（<c>SPELL_ATTACK</c>の回数）。</summary>
    Cards,
    /// <summary>ボス（<c>BOSS_ATTACK</c>の回数）。</summary>
    Boss,
    /// <summary>リバサ（<c>BOSS_REVERSAL</c>の回数）。</summary>
    Reversal,
    /// <summary>クイックの回数。カードの分とボスの分を「3-1」の形で並べる。</summary>
    Quick,
    /// <summary>勝ち（Matchだけ）。</summary>
    Winner,
}

/// <summary>ラウンド表の列1つ。</summary>
internal sealed record ReplayDetailColumn(string Label, DetailField Field, double Width,
                                          bool RightAligned = false,
                                          CellStyle Style = CellStyle.Normal);

/// <summary>ラウンド表の列の並び・幅・見出し。見出しの行とデータの行の両方をこの表から作る。</summary>
/// <remarks>
/// Story / Extraは幅の合計がウィンドウの最小の幅（<see cref="Views.ShellLayout.MainMinWidth"/>）を超えるので<c>ReplayDetailView.axaml</c>の<c>RoundsScroll</c>で横にスクロールする。
/// 見出しとデータの行は同じ<c>RoundsScroll</c>の中に置く。別々に置くとスクロールしたときに列がずれるため。
/// 中身の幅は<see cref="ViewModels.ReplayDetailViewModel.RoundsWidth"/>がこの表の合計から求める。
/// </remarks>
internal static class ReplayDetailColumns
{
    /// <summary>Matchの列。クリアボーナスは勝った側だけに付き、1Pと2Pのどちらの列に出しても誤解されるので出さない。</summary>
    public static readonly ReplayDetailColumn[] Match =
    [
        new("R", DetailField.Label, 46),
        new("相手", DetailField.Opponent, 78, Style: CellStyle.P2),
        new("ステージ", DetailField.Field, 96, Style: CellStyle.Muted),
        new("戦闘曲", DetailField.Bgm, 292, Style: CellStyle.Muted),
        new("終了スコア", DetailField.EndScore, 104, RightAligned: true),
        new("終了スコア（CB除く）", DetailField.EndScoreExCb, 130, RightAligned: true, Style: CellStyle.Muted),
        new("残ライフ", DetailField.Life, 70, RightAligned: true),
        new("時間", DetailField.Time, 58, RightAligned: true),
        new("カード", DetailField.Cards, 68, RightAligned: true),
        new("ボス", DetailField.Boss, 54, RightAligned: true),
        new("リバサ", DetailField.Reversal, 54, RightAligned: true),
        new("クイック（カード-ボス）", DetailField.Quick, 130, RightAligned: true),
        new("勝ち", DetailField.Winner, 46),
    ];

    /// <summary>Story / Extraの列。</summary>
    public static readonly ReplayDetailColumn[] Story =
    [
        new("面", DetailField.Label, 56),
        new("相手", DetailField.Opponent, 72, Style: CellStyle.P2),
        new("ステージ", DetailField.Field, 96, Style: CellStyle.Muted),
        new("戦闘曲", DetailField.Bgm, 292, Style: CellStyle.Muted),
        new("終了スコア", DetailField.EndScore, 110, RightAligned: true),
        new("終了スコア（CB除く）", DetailField.EndScoreExCb, 130, RightAligned: true, Style: CellStyle.Muted),
        new("区間スコア", DetailField.SegmentScore, 104, RightAligned: true),
        new("うちCB", DetailField.ClearBonus, 104, RightAligned: true, Style: CellStyle.Muted),
        new("区間（CB除く）", DetailField.SegmentExCb, 110, RightAligned: true, Style: CellStyle.Muted),
        new("残機", DetailField.Lives, 48, RightAligned: true),
        new("残ライフ", DetailField.Life, 62, RightAligned: true),
        new("時間", DetailField.Time, 58, RightAligned: true),
        new("カード", DetailField.Cards, 68, RightAligned: true),
        new("ボス", DetailField.Boss, 54, RightAligned: true),
        new("リバサ", DetailField.Reversal, 54, RightAligned: true),
        new("クイック（カード-ボス）", DetailField.Quick, 130, RightAligned: true),
    ];

    public static ReplayDetailColumn[] For(ReplaySection section)
        => section == ReplaySection.Match ? Match : Story;
}

/// <summary>1Pと2Pの値の組。画面では色を分けて「16/12」のように並べる。</summary>
internal sealed record SidePair(string P1, string P2)
{
    public string Text => P1 + "/" + P2;
}

/// <summary>ラウンド表の1マス。</summary>
/// <param name="Text">表示する文字列。<paramref name="Pair"/>があるときは2つを「/」でつないだもの。</param>
/// <param name="Pair">1Pと2Pの組。1つの値だけのマスはnull。</param>
internal sealed record ReplayDetailCell(string Text, SidePair? Pair, double Width,
                                        bool RightAligned, CellStyle Style)
{
    public bool IsPair => Pair is not null;
    /// <summary><see cref="IsPair"/>の否定。XAMLのバインディングでは否定を書かずに済むように用意する。</summary>
    public bool IsPlain => Pair is null;
    public bool IsMuted => Style == CellStyle.Muted;
    public bool IsP1 => Style == CellStyle.P1;
    public bool IsP2 => Style == CellStyle.P2;
}

/// <summary>1ラウンドの片側の、カード・ボス・リバサ・クイックの回数。分からない値はnull。</summary>
/// <remarks>
/// カード・ボス・リバサは本体DBの<c>SPELL_ATTACK</c> / <c>BOSS_ATTACK</c> / <c>BOSS_REVERSAL</c>のイベントを数える。元はゲームの<c>announce_attack</c>（<c>0x00403E50</c>）が増やす次のカウンター。
/// <c>+0xB0</c>: カード（<c>spell_attacks</c>）
/// <c>+0xB4</c>: ボス（<c>boss_attacks</c>）。<c>0x00403EDF</c>で増える
/// <c>+0xB8</c>: リバサ（<c>boss_reversals</c>）。<c>0x00403ED3</c>で増え、続けて<c>+0xB4</c>も増えるのでボスの回数にも入る
/// Exの攻撃はどれにも入らない。
/// ゲームにクイックの回数はない。クイックも<c>+0xB0</c>か<c>+0xB4</c>に入るのでLayer 0のtickのゲージの動きから見分ける（<see cref="TH09.Analysis.QuickCards"/>）。
/// ボムのキーでは見分けられない。てゐのオートボムはキーを押さなくても出るうえ、ボムを押したままの通常の発動もあるため。
/// </remarks>
/// <param name="Spell">カードの回数。クイックを含む。</param>
/// <param name="QuickSpell"><paramref name="Spell"/>のうちクイックの回数。</param>
/// <param name="QuickBoss"><paramref name="Boss"/>のうちクイックの回数。クイックのC4はカードではなくボスの回数に入る。</param>
/// <param name="Boss">ボスの回数。クイックとリバサを含む。</param>
/// <param name="Reversal"><paramref name="Boss"/>のうちリバサの回数。</param>
internal sealed record SideCounters(int? Spell, int? QuickSpell, int? QuickBoss,
                                    int? Boss, int? Reversal)
{
    /// <summary>回数が1つも分からないとき。イベントが残っていない古いマッチなど。</summary>
    public static readonly SideCounters Unknown = new(null, null, null, null, null);
}

/// <summary>ラウンド表の1行。読み込んだ後に変わるのは<see cref="IsCurrent"/>だけ。</summary>
internal sealed class ReplayDetailRow : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    private bool _isCurrent;

    /// <summary>詳細画面で今見ているラウンドか。背景の色で示す。ListBoxの選択とは別。</summary>
    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetProperty(ref _isCurrent, value);
    }

    public required ReplaySection Section { get; init; }

    /// <summary><c>rounds.round_record_id</c>。被弾窓を開くときに使う。印から作った行は負の値。</summary>
    public required long RoundRecordId { get; init; }

    /// <summary><c>rounds.stage_record_id</c>。</summary>
    public required long? StageRecordId { get; init; }

    /// <summary><c>stages.stage_number</c>。MatchではNULL。</summary>
    public required int? StageNumber { get; init; }

    /// <summary><c>rounds.round_number</c>。</summary>
    public required int? RoundNumber { get; init; }

    /// <summary>相手のキャラID（<c>stages.opponent_character</c>）。Matchでは2Pのキャラと同じ値になる。</summary>
    public required int? Opponent { get; init; }

    /// <summary>ステージのID（<c>stages.field_id</c>）。名前は<see cref="ReplayDetailLabels.Fields"/>にある。</summary>
    public required int? FieldId { get; init; }

    /// <summary>戦闘曲のID（<c>stages.battle_bgm_id</c>）。ExtraにはNULLの行がある。</summary>
    public required int? BattleBgmId { get; init; }

    /// <summary>ラウンドを終えた時点の通しのスコア。</summary>
    /// <remarks>
    /// Story / Extra: 次のラウンドの<c>rounds.score_1_at_start</c>。面の最後のラウンドだけは<c>stages.score_at_end</c>。<c>rounds.score_1_at_end</c>は勝負がついたtickの値で、その後のアイテム回収で増える分が入らないので使わない。
    /// Match: 1Pの<c>rounds.score_1_at_end</c>。<c>stages.score_at_end</c>は結果画面の後の値でクリアボーナスを含むので使わない。
    /// </remarks>
    public required long? EndScore { get; init; }

    /// <summary>ラウンドで増えたスコア。<see cref="EndScore"/>から<c>rounds.score_1_at_start</c>を引く。Matchではnull。</summary>
    public required long? SegmentScore { get; init; }

    /// <summary>クリアボーナス（<c>clear_bonuses.total_bonus</c>）。面の最後のラウンドだけに入る。Matchではnull。</summary>
    public required long? ClearBonus { get; init; }

    /// <summary>残機（<c>rounds.lives_1_at_end</c>）。残機がないMatchではnull。</summary>
    public required double? Lives { get; init; }

    /// <summary>1Pの残ライフの生の値（<c>rounds.life_1_raw_at_end</c>）。0〜10で、ライフの数の2倍。</summary>
    public required int? Life1Raw { get; init; }

    /// <summary>2Pの残ライフの生の値（<c>rounds.life_2_raw_at_end</c>）。Story / Extraでは常に0。</summary>
    public required int? Life2Raw { get; init; }

    /// <summary>ラウンドの長さ（<c>rounds.duration_frames</c>）。60フレームで1秒。</summary>
    public required int? Frames { get; init; }

    /// <summary>勝った側（1 / 2）。決まっていなければnull。</summary>
    public required int? WinnerSide { get; init; }

    public required SideCounters P1 { get; init; }

    public required SideCounters P2 { get; init; }

    public bool IsMatchRow => Section == ReplaySection.Match;

    public bool IsP1Win => WinnerSide == 1;

    public bool IsP2Win => WinnerSide == 2;

    // 表示

    public string LabelText
    {
        get
        {
            var r = RoundNumber is int n ? "R" + n.ToString(CultureInfo.InvariantCulture) : "";
            if (StageNumber is not int s) return r.Length == 0 ? ReplayFormat.Missing : r;
            return "S" + s.ToString(CultureInfo.InvariantCulture) + r;
        }
    }

    public string OpponentText => ReplayLabels.Character(Opponent);

    public string FieldText => ReplayDetailLabels.Field(FieldId);

    public string BgmText => ReplayDetailLabels.Bgm(BattleBgmId);

    /// <summary>終了スコアからそのラウンドのクリアボーナスを引いた値。前の面までのクリアボーナスは引かない。</summary>
    public long? EndScoreExCb => EndScore is long v ? v - (ClearBonus ?? 0) : null;

    /// <summary>区間スコアからクリアボーナスを引いた値。</summary>
    public long? SegmentExCb => SegmentScore is long v ? v - (ClearBonus ?? 0) : null;

    /// <summary>残ライフの組。組で表示するのはMatchだけ。</summary>
    public SidePair LifePair => new(ReplayDetailFormat.Life(Life1Raw), ReplayDetailFormat.Life(Life2Raw));

    public SidePair CardsPair => new(ReplayDetailFormat.Count(P1.Spell),
                                     ReplayDetailFormat.Count(P2.Spell));

    public SidePair BossPair => new(ReplayDetailFormat.Count(P1.Boss),
                                    ReplayDetailFormat.Count(P2.Boss));

    public SidePair ReversalPair => new(ReplayDetailFormat.Count(P1.Reversal),
                                        ReplayDetailFormat.Count(P2.Reversal));

    public SidePair QuickPair => new(ReplayDetailFormat.Split(P1.QuickSpell, P1.QuickBoss),
                                     ReplayDetailFormat.Split(P2.QuickSpell, P2.QuickBoss));

    public string WinnerText => WinnerSide switch
    {
        1 => "1P",
        2 => "2P",
        _ => ReplayFormat.Missing,
    };

    /// <summary>マスに表示する文字列。1Pと2Pの組は「/」でつなぐ。</summary>
    public string Text(DetailField field) => field switch
    {
        DetailField.Label => LabelText,
        DetailField.Opponent => OpponentText,
        DetailField.Field => FieldText,
        DetailField.Bgm => BgmText,
        DetailField.EndScore => ReplayDetailFormat.Score(EndScore),
        DetailField.EndScoreExCb => ReplayDetailFormat.Score(EndScoreExCb),
        DetailField.SegmentScore => ReplayDetailFormat.Score(SegmentScore),
        DetailField.ClearBonus => ReplayDetailFormat.Score(ClearBonus),
        DetailField.SegmentExCb => ReplayDetailFormat.Score(SegmentExCb),
        DetailField.Lives => ReplayFormat.Lives(Lives),
        // Story / Extraは2Pの残ライフが常に0なので1Pだけを出す
        DetailField.Life => IsMatchRow ? LifePair.Text : ReplayDetailFormat.Life(Life1Raw),
        DetailField.Time => ReplayFormat.Frames(Frames),
        DetailField.Cards => CardsPair.Text,
        DetailField.Boss => BossPair.Text,
        DetailField.Reversal => ReversalPair.Text,
        DetailField.Quick => QuickPair.Text,
        DetailField.Winner => WinnerText,
        _ => throw new InvalidOperationException(
                 "DetailField." + field + "に出す文字が書かれていません（ReplayDetailRow.Text）"),
    };

    private ReplayDetailCell[]? _cells;

    /// <summary>行のマス。<see cref="ReplayDetailColumns"/>の並びから作るので見出しとずれない。</summary>
    public IReadOnlyList<ReplayDetailCell> Cells
    {
        get
        {
            if (_cells is not null) return _cells;
            var cols = ReplayDetailColumns.For(Section);
            var cells = new ReplayDetailCell[cols.Length];
            for (var i = 0; i < cols.Length; i++)
            {
                var c = cols[i];
                cells[i] = new ReplayDetailCell(Text(c.Field), PairOf(c.Field),
                                                c.Width, c.RightAligned, StyleOf(c));
            }
            return _cells = cells;
        }
    }

    /// <summary>1Pと2Pを組で表示するマスの中身。1つの値だけのマスはnull。</summary>
    private SidePair? PairOf(DetailField field) => field switch
    {
        DetailField.Cards => CardsPair,
        DetailField.Boss => BossPair,
        DetailField.Reversal => ReversalPair,
        DetailField.Quick => QuickPair,
        DetailField.Life when IsMatchRow => LifePair,
        _ => null,
    };

    /// <summary>マスの描き方。「勝ち」の列だけは勝った側の色になる。</summary>
    private CellStyle StyleOf(ReplayDetailColumn column)
        => column.Field == DetailField.Winner
           ? (IsP1Win ? CellStyle.P1 : IsP2Win ? CellStyle.P2 : CellStyle.Muted)
           : column.Style;
}

/// <summary>詳細画面の題とパンくずに出す値。</summary>
internal sealed class ReplayDetailHeader
{
    /// <summary><c>replays.replay_id</c>。分からなければnull。</summary>
    public required long? ReplayId { get; init; }

    /// <summary><c>sessions.session_id</c>。分からなければnull。</summary>
    public required long? SessionId { get; init; }

    public required ReplaySection Section { get; init; }

    /// <summary><c>replays.mode</c>の値。0 = Story、1 = Extra、2 = Match。</summary>
    public required int? Mode { get; init; }

    public required int? Difficulty { get; init; }

    public required DateTime? PlayedAt { get; init; }

    public required bool PlayedAtHasTime { get; init; }

    public required int? P1Character { get; init; }

    public required int? P2Character { get; init; }

    public required string? P1Name { get; init; }

    public required string? P2Name { get; init; }

    public required MatchMode MatchMode { get; init; }

    /// <summary>監視がこのマッチを記録している最中か。</summary>
    public bool IsRecording { get; init; }

    public required int RoundCount { get; init; }

    /// <summary>全ラウンドの長さの合計（フレーム）。1つも分からなければnull。</summary>
    public required long? TotalFrames { get; init; }

    public bool IsMatch => Section == ReplaySection.Match;

    public string P1CharacterText => ReplayLabels.Character(P1Character);

    public string P2CharacterText => ReplayLabels.Character(P2Character);

    /// <summary>自分がどちら側か。題に付ける印に使う。</summary>
    public OwnSide Own { get; init; } = OwnSide.None;

    /// <summary>題に出す1Pのキャラ名。自分が1Pなら左に●を付ける。自分がどちら側か分からないときは付けない。</summary>
    public string P1CharacterTitleText => ReplayFormat.WithOwnMark(P1CharacterText, 1, Own == OwnSide.P1);

    /// <summary>題に出す2Pのキャラ名。自分が2Pなら右に●を付ける。</summary>
    public string P2CharacterTitleText => ReplayFormat.WithOwnMark(P2CharacterText, 2, Own == OwnSide.P2);

    public string P1NameText => P1Name ?? "";

    public string P2NameText => P2Name ?? "";

    public string DifficultyText => ReplayLabels.Difficulty(Difficulty);

    public string ModeText => ReplayLabels.Mode(Mode);

    public string PlayedAtText => ReplayFormat.PlayedAt(PlayedAt, PlayedAtHasTime);

    public string TotalTimeText => ReplayFormat.Frames(TotalFrames);

    public string RoundCountText => L.T("{0}ラウンド", RoundCount);

    /// <summary>「session 6765」の形。マッチがなければ空。</summary>
    public string SessionText
        => SessionId is long s ? "session " + s.ToString(CultureInfo.InvariantCulture) : "";

    /// <summary>題の下の1行。「人対人」などの分類はMatchのときだけ入れる。</summary>
    public string SubtitleText
    {
        get
        {
            var parts = new List<string>(7) { PlayedAtText };
            if (SessionText.Length > 0) parts.Add(SessionText);
            parts.Add(ModeText);
            if (IsMatch && MatchMode != MatchMode.Unknown) parts.Add(L.T(ReplayLabels.MatchMode(MatchMode)));
            parts.Add(DifficultyText);
            parts.Add(RoundCountText);
            parts.Add(TotalTimeText);
            return string.Join(Gap, parts);
        }
    }

    /// <summary>1つの文字列にした題（<c>魔理沙 PlayerA vs 魔理沙 PlayerB</c>）。詳細画面の題は1Pと2Pを色分けするのでこれを使わずに<c>ReplayDetailView.axaml</c>で組み立てる。</summary>
    public string TitleText
    {
        get
        {
            var me = Join(P1CharacterTitleText, P1NameText);
            return IsMatch ? me + " vs " + Join(P2CharacterTitleText, P2NameText) : me;
        }
    }

    /// <summary>題の下の行とパンくずの区切り。英語では全角の空白だと広すぎるので半角2つにする。</summary>
    private static string Gap => L.Pick(ja: "　", en: "  ");

    private static string Join(string character, string name)
        => name.Length == 0 ? character : character + " " + name;

    /// <summary>パンくずの末尾（<c>25/11/02 23:18　魔理沙 vs 魔理沙</c>）。</summary>
    public string CrumbText
        => PlayedAtText + Gap + (IsMatch
               ? P1CharacterText + " vs " + P2CharacterText
               : P1CharacterText);
}

/// <summary>詳細画面に出すもの。</summary>
internal sealed class ReplayDetail
{
    /// <summary>題。記録が見つからなければnull。</summary>
    public ReplayDetailHeader? Header { get; init; }

    public IReadOnlyList<ReplayDetailRow> Rows { get; init; } = [];

    /// <summary>表を出せない理由か、印から作った表に付ける断り書き。どちらもなければnull。</summary>
    public string? Status { get; init; }

    /// <summary>見つかった紐付けの数。リプレイだけを指定したときは紐付くマッチの数、マッチだけを指定したときは紐付くリプレイの数。両方を指定したときは0か1。</summary>
    public int LinkCount { get; init; }

    /// <summary>カードとボスの回数が分かったラウンドの数。</summary>
    public int CountedRounds { get; init; }
}

/// <summary>ステージと戦闘曲の名前。</summary>
internal static class ReplayDetailLabels
{
    // stages.field_idの順。0と7、8と13、10と14、12と15はIDが違うが同じ名前で正しい
    public static readonly string[] Fields =
    [
        "迷いの竹林", "幻草原", "白玉楼階段", "永遠亭", "霧の湖", "幽明結界", "妖怪獣道", "迷いの竹林",
        "太陽の畑", "大蝦蟇の池", "無名の丘", "再思の道", "無縁塚", "太陽の畑", "無名の丘", "無縁塚",
    ];

    // stages.battle_bgm_idの順
    public static readonly string[] Bgms =
    [
        "春色小径 ～ Colorful Path", "オリエンタルダークフライト", "フラワリングナイト",
        "東方妖々夢 ～ Ancient Temple", "狂気の瞳 ～ Invisible Full Moon", "おてんば恋娘の冒険",
        "幽霊楽団 ～ Phantom Ensemble", "もう歌しか聞こえない ～ Flower Mix", "お宇佐さまの素い幡",
        "今昔幻想郷 ～ Flower Land", "風神少女 (Short Version)", "ポイズンボディ ～ Forsaken Doll",
        "彼岸帰航 ～ Riverside View", "六十年目の東方裁判 ～ Fate of Sixty Years",
    ];

    /// <summary>ステージ名。表にないIDは「ID 16」の形で、nullは「—」で出す。</summary>
    public static string Field(int? v) => Name(Fields, v);

    /// <summary>戦闘曲名。表にないIDとnullの出し方は<see cref="Field"/>と同じ。</summary>
    public static string Bgm(int? v) => Name(Bgms, v);

    private static string Name(string[] table, int? v)
        => v is not int i ? ReplayFormat.Missing
           : i >= 0 && i < table.Length ? table[i]
           : "ID " + i.ToString(CultureInfo.InvariantCulture);
}

/// <summary>ラウンド表の数値の書式。</summary>
internal static class ReplayDetailFormat
{
    public static string Score(long? v)
        => v is long x ? x.ToString("N0", CultureInfo.InvariantCulture) : ReplayFormat.Missing;

    /// <summary>残ライフ。生の値0〜10を半分にして0.0〜5.0で出す。</summary>
    public static string Life(int? raw)
        => raw is int v ? (v / 2.0).ToString("0.0", CultureInfo.InvariantCulture) : ReplayFormat.Missing;

    /// <summary>回数。数えられなかったときは0と区別するため「—」にする。</summary>
    public static string Count(int? value)
        => value is int v ? v.ToString(CultureInfo.InvariantCulture) : ReplayFormat.Missing;

    // 1Pと2Pの区切りの「/」と見分けられる文字にする
    private const string SplitMark = "-";

    /// <summary>クイックの回数。「3-1」はカードが3回、ボスが1回。どちらかが分からなければ全体を「—」にする。</summary>
    public static string Split(int? left, int? right)
        => left is int a && right is int b
           ? a.ToString(CultureInfo.InvariantCulture) + SplitMark
             + b.ToString(CultureInfo.InvariantCulture)
           : ReplayFormat.Missing;
}
