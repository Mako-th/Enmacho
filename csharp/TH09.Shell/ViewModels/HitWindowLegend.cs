using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Analysis;

namespace TH09.Shell.ViewModels;

/// <summary>左の列の1行の値。診断の出力もこの型の一覧から作る。</summary>
internal readonly record struct KvRow(string K, string V);

/// <summary>左の列の1行の表示。<see cref="KvRow"/>の値を差し替えながら使い回す。</summary>
/// <remarks>一覧ごと差し替えると<c>ItemsControl</c>が毎tick全部の行を作り直すので値の変更を通知する型を別に置く。</remarks>
internal sealed partial class LiveKvRow : ObservableObject
{
    public required string K { get; init; }

    [ObservableProperty]
    public partial string V { get; set; }
}

/// <summary>盤面の色の凡例の1行。見本・名前・右のセルを持つ。</summary>
/// <remarks>
/// 見本の色と線は<see cref="Views.BoardPalette"/>から渡し、盤面の描き方と揃える。
/// 見本のない行は<see cref="Wide"/>（注記）と<see cref="Header"/>（見出し）の2種類。
/// </remarks>
internal sealed class LegendRow
{
    /// <summary>見本の塗り。<c>null</c>なら塗らない。</summary>
    public IBrush? Swatch { get; init; }

    /// <summary>見本の縁。<c>null</c>なら縁なし。</summary>
    public IBrush? Stroke { get; init; }

    /// <summary>縁の太さ。盤面で使う<see cref="Views.BoardPalette"/>の定数を渡す。</summary>
    public double StrokeW { get; init; } = 1.4;

    /// <summary>点線で描くか。盤面の点線は、当たり判定がないか未確定であることを表す。</summary>
    public bool Dashed { get; init; }

    /// <summary>見本を丸で描くか。吸霊範囲・弾消しリング・爆風が丸で、弾・敵・Exは四角。</summary>
    public bool Round { get; init; }

    /// <summary>見本を線で描くか。レーザーと軌跡に使う。</summary>
    public bool Bar { get; init; }

    /// <summary>札の文字。落ちているアイテムの見本に使い、盤面の札と同じ文字にする。空なら札ではない。</summary>
    public string Glyph { get; init; } = "";

    /// <summary>札の文字の色。<see cref="Glyph"/>があるときに使う。</summary>
    public IBrush? GlyphBrush { get; init; }

    /// <summary>見本が札（文字を載せた角丸）か。</summary>
    public bool Tag => Glyph.Length > 0;

    /// <summary>見本の幅。札は文字が入るので横長にする。</summary>
    public double SwatchW => Tag ? 22 : 12;
    public double SwatchH => Tag ? 14 : 12;

    /// <summary>見本を持たず、2列ぶんの幅で1文を出す注記の行か。</summary>
    public bool Wide { get; init; }

    /// <summary>カテゴリの見出しの行か。見本を持たず、小見出しの書式で描く。</summary>
    public bool Header { get; init; }

    /// <summary>見本を描くか。</summary>
    public bool HasSwatch => !Wide && !Header && (Swatch is not null || Stroke is not null);

    public required string Text { get; init; }

    /// <summary>右のセル。被弾窓を数えた結果を入れる。空なら何も出さない。</summary>
    public string Note { get; init; } = "";

    /// <summary>この行の根拠になった材料のキー。<see cref="LegendMaterialKeys"/>で作る。</summary>
    /// <remarks>
    /// 複数の材料を1行にまとめるときは<c>|</c>でつなぐ。見出しと注記の行は空にする。
    /// 自己検査が<see cref="LegendScan.Materials"/>と突き合わせ、盤面に出たのに凡例にない物を見つける。
    /// </remarks>
    public string Key { get; init; } = "";

    // 見本の形の排他的な分類。axamlがIsVisibleで選ぶ。
    public bool IsBar => HasSwatch && Bar;
    public bool IsRound => HasSwatch && !Bar && Round;
    public bool IsTag => HasSwatch && !Bar && Tag;
    public bool IsBox => HasSwatch && !Bar && !Round && !Tag;
    public bool HasNote => Note.Length > 0;

    /// <summary>点線の間隔。実線なら<c>null</c>。盤面の点線と同じ値を使う。</summary>
    public Avalonia.Collections.AvaloniaList<double>? Dash =>
        Dashed ? new Avalonia.Collections.AvaloniaList<double>(Views.BoardPalette.ClearRingDash) : null;
}

/// <summary>凡例の材料のキーを作る。材料を数える側と凡例の行を作る側が共有する。</summary>
/// <remarks>
/// キーは診断の出力に入り、検査が文字のまま比べるので書式を変えない。日本語は入れない。
/// 数値は丸めずに書くので必要なら呼び出し元で丸めてから渡す。
/// </remarks>
internal static class LegendMaterialKeys
{
    private static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
    private static string I(int v) => v.ToString(CultureInfo.InvariantCulture);

    public static string Enemy(string cls, bool hit) => "enemy:" + cls + ":" + (hit ? "hit" : "plain");
    public const string EnemyRanged = "enemy:ranged";
    /// <summary>活性化した幽霊。検査の期待値の側に活性化の情報がなく、比較から除かれる。</summary>
    public const string EnemyGhostActivated = "enemy:ghost:activated";
    public static string Sprite(int n, double halfW, double halfH) =>
        "sprite:" + I(n) + " " + F(halfW) + " " + F(halfH);
    public static string Origin(string? origin, string? cls, int? level, int? sub, string tier) =>
        "origin:" + (origin ?? "-") + "/" + (cls ?? "-") + "/"
        + (level is null ? "-" : I(level.Value)) + "/" + (sub is null ? "-" : I(sub.Value))
        + " " + tier;
    public const string OriginNoRecorded = "origin:norecorded";
    /// <summary>判定のあるEx。</summary>
    /// <param name="kind">色の分類。<c>hit</c>は当たった1個で、凡例には出さない（<see cref="HitWindowViewModel.LegendSilent"/>）。</param>
    public static string ExArmed(string kind) => "ex:armed:" + kind;
    /// <summary>効果だけのEx（毒霧・弾幕裁判）。</summary>
    /// <param name="kind">色の分類。<c>boss</c> / <c>ex</c>。</param>
    public static string ExEffect(string kind) => "ex:effect:" + kind;
    public const string ExCross = "ex:cross";
    /// <summary>致死のレーザーの由来の色。</summary>
    /// <param name="kind"><c>boss</c> / <c>ex</c> / <c>unknown</c>。</param>
    /// <param name="sub">攻撃sub。<c>boss</c>のときに渡す。</param>
    public static string LaserOrigin(string kind, int? sub) =>
        "laserorigin:" + kind + (sub is null ? "" : " " + I(sub.Value));
    public static string Shot(int key, double loW, double hiW, double loH, double hiH) =>
        "shot:" + I(key) + " " + F(loW) + " " + F(hiW) + " " + F(loH) + " " + F(hiH);
    public static string Self(double side) => "self " + F(side);
    public const string InvSpans = "inv:spans";
    public static string Spirit(string shape, bool certain) => "spirit:" + shape + ":" + (certain ? "certain" : "est");
    public static string Ring(string kind) => "ring:" + kind;
    public const string RingEst = "ring:est";
    public const string Blast = "blast";
    /// <summary>落ちているアイテムの種類。番号の意味は<see cref="FallingItems.KindLabel"/>。</summary>
    public static string Item(int kind) => "item:" + I(kind);
    /// <summary>当たったものの軌跡。<paramref name="kind"/>は<c>fixed</c>（確定）か<c>cand</c>（候補）。</summary>
    public static string Trail(string kind) => "trail:" + kind;
    public const string HitPoint = "hitpoint";
    public static string ExTrail(int n) => "extrail " + I(n);
    /// <summary>「危険物リストの重なり」の結果。</summary>
    /// <param name="present">重なった要素があったか。</param>
    /// <param name="matched">重なった要素が盤面の物に対応づいたか。</param>
    public static string HazardCulprit(bool present, bool matched) =>
        "hazardculprit " + (!present ? "none" : matched ? "matched" : "unmatched");
    /// <summary>「危険物リストの重なり」で色を変えた本体の種別。<paramref name="kind"/>は<c>bullet</c> / <c>enemy</c> / <c>laser</c>。</summary>
    public static string HazardCulpritBody(string kind) => "hazardculpritbody " + kind;
    /// <summary>被弾窓に記録がない項目。</summary>
    /// <remarks>記録がある被弾窓では作らない。対応する凡例の行がなく、材料と行の突き合わせが合わなくなるため。</remarks>
    public static string NotRecorded(string what) => "recorded:" + what + " 0";
}

/// <summary>被弾窓全体を1度走査して数えた、盤面に出たものの一覧。凡例の材料になる。</summary>
/// <remarks>色と文言を持たないのでテーマや弾色を切り替えても走査し直さなくてよい。</remarks>
internal sealed class LegendScan
{
    /// <summary>盤面に出たsprite番号。昇順。</summary>
    public List<int> Sprites { get; } = [];

    /// <summary>sprite番号から判定の半サイズへの対応。</summary>
    public Dictionary<int, (double W, double H)> SpriteHalf { get; } = [];

    /// <summary>盤面に出た弾の由来の組。初めて出た順。</summary>
    public List<(string? Origin, string? Cls, int? Level, int? Sub)> Origins { get; } = [];

    /// <summary>盤面に出た敵の分類。</summary>
    public List<string> EnemyClasses { get; } = [];

    /// <summary>分類の色で描いた敵がいた分類。</summary>
    /// <remarks>当たった1体しかいない分類は、分類の色が盤面に出ないので含めない。</remarks>
    public HashSet<string> EnemyPlain { get; } = new(StringComparer.Ordinal);

    /// <summary>当たった敵としてサイドの色で描いた敵がいた分類。</summary>
    public HashSet<string> EnemyHit { get; } = new(StringComparer.Ordinal);

    /// <summary>大きさが1つに決まらず、外側に点線の枠を足した敵がいたか。該当するのは妖精に限る。</summary>
    public bool EnemyRanged;

    /// <summary>活性化した幽霊がいたか。判定は<see cref="CoordRing.EnemyGhostActivated"/>（<c>zEnemy+0x3380</c> bit12）。</summary>
    public bool GhostActivated;

    /// <summary>ショットの種別から、判定の半サイズの下限と上限への対応。</summary>
    /// <remarks>種別は0 = 通常、1 = C1、2 = 不明。</remarks>
    public Dictionary<int, (double LoW, double HiW, double LoH, double HiH)> Shots { get; } = [];

    /// <summary>盤面に出た弾消しリングの種別。</summary>
    public HashSet<string> RingKinds { get; } = new(StringComparer.Ordinal);

    /// <summary>未確定なので点線で描いたリングがあったか。</summary>
    public bool RingEst;

    public bool Blast;

    /// <summary>盤面に出た落ちているアイテムの種類。番号の意味は<see cref="FallingItems.KindLabel"/>。</summary>
    public SortedSet<int> ItemKinds { get; } = [];

    /// <summary>盤面に出た吸霊範囲。表示名ごとに1件。</summary>
    /// <remarks>
    /// <c>Ticks</c>は出ていたtick数、<c>Angles</c>は重ねて描いた候補の数、<c>Certain</c>は向きが分かっているか。
    /// <c>ShapeKey</c>は形の内部名で、材料のキーに使う。
    /// </remarks>
    public List<(string Label, int Ticks, int Angles, bool Certain, string ShapeKey)> Spirit { get; } = [];

    /// <summary>判定のあるEx（円・矩形）のうち、色の分類ごとに盤面に出たか。</summary>
    public bool ExArmedBoss;
    public bool ExArmedUnknown;
    public bool ExArmedFoe;

    /// <summary>判定のあるExのうち、ミスティアのC2・C3の設置物が出たか。</summary>
    /// <remarks>色を決めるときは<see cref="ExArmedBoss"/>などの分類より優先する。</remarks>
    public bool ExArmedCard2;
    public bool ExArmedCard3;

    /// <summary>効果だけのEx（毒霧・弾幕裁判）が出たか。<see cref="ExEffectBoss"/>はボスの攻撃の色で描くもの。</summary>
    public bool ExEffect;
    public bool ExEffectBoss;

    /// <summary>形のないEx（十字）が出たか。</summary>
    public bool ExCross;

    // ---- 材料のキーを作るための値 ----

    /// <summary>当たったExが盤面に出たか。材料には入れるが、凡例の行は作らない。</summary>
    public bool ExArmedHit;

    /// <summary>当たったものの軌跡の種類。<c>fixed</c> = 確定、<c>cand</c> = 候補、<c>null</c> = なし。</summary>
    public string? TrailKind;

    /// <summary>被弾の位置（×）を描けるか。</summary>
    public bool HitPointPresent;

    /// <summary>当たったEx以外の、Exの軌跡の数。</summary>
    public int ExTrailCount;

    /// <summary>「危険物リストの重なり」を調べたか。<see cref="HitWindowViewModel.HazardCulpritWanted"/>と同じ値。</summary>
    public bool HazardCulpritWanted;

    /// <summary>重なった要素があったか。<see cref="HazardCulpritWanted"/>が<c>true</c>のときに意味を持つ。</summary>
    public bool HazardCulpritPresent;

    /// <summary>重なった要素が盤面の物に対応づいたか。<see cref="HazardCulpritPresent"/>が<c>true</c>のときに意味を持つ。</summary>
    public bool HazardCulpritMatched;

    /// <summary>対応づいて本体の色を変えた物の種別。<c>bullet</c>・<c>enemy</c>・<c>laser</c>の順に並ぶ。なければ空。</summary>
    /// <remarks>Exは当たったExと同じ描き方になるので含めない。</remarks>
    public IReadOnlyList<string> HazardCulpritBodyKinds = [];

    /// <summary>ボスアタックの子が撃った致死のレーザーの攻撃sub。重複なしの昇順。</summary>
    /// <remarks>盤面の色の明るさが攻撃subで変わるので凡例もsubごとに行を分ける。</remarks>
    public IReadOnlyList<int> LaserOriginBossSubs = [];

    /// <summary>Exの子が撃った致死のレーザーがあったか。</summary>
    public bool LaserOriginEx;

    /// <summary>由来の分からない致死のレーザーがあったか。由来の記録がないものと、表にない組み合わせを含む。</summary>
    public bool LaserOriginUnknown;

    /// <summary>相手のキャラID。Exとレーザーの由来の行を作るときに使う。</summary>
    public int? FoeChar;

    /// <summary>この被弾窓の材料のキーの一覧。<c>--dump-values</c>が<c>legendmat</c>として出し、検査が比べる。</summary>
    public List<string> Materials { get; } = [];
}
