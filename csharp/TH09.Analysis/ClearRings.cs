using System.Globalization;
using System.Runtime.CompilerServices;

namespace TH09.Analysis;

/// <summary>弾消しリングが出た理由。スペルポイントで発動したC3ではリングが出ないので入れていない。</summary>
public enum ClearRingSource
{
    Gauge,

    Quick,

    /// <summary>被弾。ゲームの<c>0x0041E88C</c>がリングを作る。</summary>
    Hit,
}

/// <summary>弾消しリング1種類の形。</summary>
/// <remarks>
/// 種類だけで決まり、キャラによる差はない。カードアタックのリングを作る3つの関数（C2 = <c>0x00403C30</c>、C3 = <c>0x00403C90</c>、C4 = <c>0x00403CF0</c>）は引数を受け取らず、半径・増分・寿命に決まった値を書く。そのため出たtickが分かれば記録がなくても半径を計算できる。
/// 寿命が0になったフレームに<c>0x41C95E</c>がリングを消すのでそのフレームの半径は当たり判定に使われない。描くのは<c>Life − 1</c>フレームまで。
/// </remarks>
/// <param name="Kind">種類の鍵（<c>c2</c> / <c>c3</c> / <c>c4</c> / <c>hit</c>）。</param>
/// <param name="Site">このリングを作るゲームのコードのアドレス。計算には使わない。</param>
/// <param name="R0">作られたときの半径（リングの<c>+0x08</c>）。作られたフレームのうちに1回広がるのでこの半径のまま使われることはない。</param>
/// <param name="Dr">1フレームに増える半径（<c>+0x0C</c>）。</param>
/// <param name="Life">寿命（<c>+0x24</c>）。1フレームに1減る。</param>
public readonly record struct ClearRingShape(string Kind, uint Site, double R0, double Dr, int Life)
{
    /// <summary>描くフレーム数。</summary>
    public int Frames => Life - 1;

    /// <summary><paramref name="frame"/>フレーム目の半径。最初のフレームは1。リングが出ていないフレームなら<c>null</c>。</summary>
    /// <remarks>半径0を返すと画面が中心に点を描いてしまう。</remarks>
    public double? Radius(int frame) => frame < 1 || frame > Frames ? null : R0 + frame * Dr;

    /// <summary>最後のフレームの半径。</summary>
    public double Reach => Radius(Frames) ?? R0;
}

/// <summary>弾消しリングが出たtickと種類。</summary>
/// <param name="Index">出たtick。0が被弾窓の先頭で、それより前に出たリングは負になる。</param>
/// <param name="Side">リングを出したサイド。リングはこのサイドにだけ出る。</param>
/// <param name="Kind">種類の鍵（<see cref="ClearRings.Shape"/>に渡す）。</param>
/// <param name="Source">出た理由。</param>
/// <param name="Certain">リングの大きさが確定しているかどうか。<c>false</c>ならレベルが推定なので大きさも推定になる。どちらでもリングが出たことは確か。</param>
/// <param name="Note">推定の理由など、画面に出す注記。なければ<c>null</c>。</param>
public readonly record struct ClearRingOrigin(int Index, int Side, string Kind,
                                              ClearRingSource Source, bool Certain, string? Note);

/// <summary>あるtickに出ている弾消しリング1個。座標と半径の単位は<see cref="BoardItem"/>と同じドット。</summary>
public sealed record ClearRing
{
    public required string Kind { get; init; }

    /// <summary>中心のx座標。リングが出たtickの自機の位置で自機が動いても変わらない。</summary>
    public required double X { get; init; }

    public required double Y { get; init; }

    /// <summary>このtickの半径。</summary>
    public required double R { get; init; }

    /// <summary>何フレーム目か。最初のフレームは1。盤面が止まっている間は増えない。</summary>
    public required int Frame { get; init; }

    public required int Frames { get; init; }

    public required ClearRingSource Source { get; init; }

    public required bool Certain { get; init; }

    /// <summary>被弾窓の先頭より前に出たリングか。シークバーに発動の点がないので画面は<see cref="Note"/>で理由を示す。</summary>
    public required bool Pre { get; init; }

    /// <summary>画面に出す注記。なければ<c>null</c>。</summary>
    /// <remarks>レベルが推定ならその理由が入る。被弾窓の先頭より前に出たリングではその前に<see cref="ClearRings.PreNote"/>を足す。</remarks>
    public required string? Note { get; init; }

    /// <summary>リングが出たtick。負なら被弾窓の先頭より前。</summary>
    public required int Origin { get; init; }
}

/// <summary>弾消しリング（カードアタックと被弾で広がる、弾を消す円）の位置と半径をtickごとに計算する。</summary>
/// <remarks>
/// リングそのものは記録していないので発動のtickと種類ごとの形から計算する。被弾窓の先頭より前に出たリングも計算する。
/// 中心は出たtickの自機の位置で固定する。ゲームは<c>0x403C3F</c>の<c>lea 0x1b88(%esi),%edi</c>で自機の座標を渡し、作るときにコピーする。弾が消えたtickと比べた実測でも自機に追従させるより固定するほうが合う。
/// 何フレーム進んだかは<c>pN_hit_list_count</c>のbit31が立ったtickの数で数える。リングの更新は<c>0x0041E9A5</c>の<c>call 0x41c8e0</c>だけで、DLLは同じ関数の<c>0x0041EAE0</c>でbit31を立てる。間に<c>ret</c>も<c>jmp</c>もないのでbit31が立てば必ず1フレーム進んでいる。
/// カットインの間は進まず、咲夜の時止めでは咲夜側だけ進む。
/// bit31も盤面の座標も同じ時点で記録するのでtickをずらさない。実測でもずらさないのが最も合う。
/// 敵を倒したときの爆風（<see cref="EnemyBlasts"/>）はゲームでは同じ配列（<c>zPlayer+0x28BC</c>）に入るが、消す弾が違うので分けて扱う。カードアタックのリング（種別1）はどの弾も消し、爆風（種別2）は白弾（<c>sprite == 0</c>）だけを消す（<c>0x0041E095</c>）。
/// ラウンド終了のリング（<c>0x41795B</c>と<c>0x41799A</c>。半径500、増分0、寿命30000）は盤全体を覆う演出なので描かない。
/// </remarks>
public static partial class ClearRings
{

    private static readonly ClearRingShape[] Table = LoadTable();
    private static readonly Dictionary<string, ClearRingShape> ByKind = LoadByKind();
    private static readonly Dictionary<string, string> Ja = LoadJa();

    /// <summary>種類の鍵。表の並びと同じ。</summary>
    public static IReadOnlyList<string> Kinds { get; } = Table.Select(s => s.Kind).ToArray();

    /// <summary>被弾で出るリングの種類の鍵。</summary>
    public const string KindHit = "hit";

    /// <summary>凡例で4種類を1行にまとめたときの名前。</summary>
    public static string LegendJa => AnalysisTables.ClearRingLegendJa;

    /// <summary>4種類をまとめた「何で出るか」の説明。</summary>
    public static string SourcesJa => AnalysisTables.ClearRingSourcesJa;

    /// <summary>被弾窓の先頭より前に出たリングに付ける注記。シークバーに発動の点がないため書かないとどこから出た円か分からない。</summary>
    public static string PreNote => AnalysisTables.RingPreNote;

    // このクラスが返す注記のすべて。自己検査で使う
    private static readonly string[] NoteCatalog =
    [
        AnalysisTables.RingPreNote,
        AnalysisTables.QuickLevelNote,
        AnalysisTables.QuickDowngradeNote,
        AnalysisTables.CardNoBossWordNote,
    ];

    private const string NoteJoin = "／";

    /// <summary>推定の理由を残したまま、被弾窓の先頭より前に出たことを注記に足す。</summary>
    private static string JoinPreNote(string? note) =>
        string.IsNullOrEmpty(note) ? PreNote : PreNote + NoteJoin + note;

    private static ClearRingShape[] LoadTable()
    {
        var outv = new List<ClearRingShape>();
        foreach (var f in Packed.Rows(AnalysisTables.ClearRingKindsPacked, 5, nameof(AnalysisTables.ClearRingKindsPacked)))
        {
            outv.Add(new ClearRingShape(f[0], Site(f[1]), D(f[2]), D(f[3]), I(f[4])));
        }
        return outv.ToArray();
    }

    private static Dictionary<string, ClearRingShape> LoadByKind()
    {
        var map = new Dictionary<string, ClearRingShape>(StringComparer.Ordinal);
        foreach (var s in Table)
        {
            // 同じ種類が2行あれば表が壊れているので上書きせずに例外にする
            if (!map.TryAdd(s.Kind, s))
                throw new InvalidDataException($"弾消しリングの表に同じ種別が2行ある: {s.Kind}");
        }
        return map;
    }

    private static Dictionary<string, string> LoadJa() =>
        Packed.Map(AnalysisTables.ClearRingJaPacked, nameof(AnalysisTables.ClearRingJaPacked), s => s, s => s);

    private static uint Site(string s) =>
        uint.Parse(s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? s[2..] : s,
                   NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);
    private static int I(string s) => int.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>種類の形。表になければ<c>null</c>。</summary>
    public static ClearRingShape? Shape(string? kind) =>
        kind is not null && ByKind.TryGetValue(kind, out var s) ? s : null;

    /// <summary><paramref name="frame"/>フレーム目（最初は1）の半径。表にない種類か、リングが出ていないフレームなら<c>null</c>。</summary>
    public static double? Radius(string? kind, int frame) => Shape(kind)?.Radius(frame);

    /// <summary>種類の画面に出す名前。表になければ<c>null</c>。</summary>
    public static string? KindLabel(string? kind) =>
        kind is not null && Ja.TryGetValue(kind, out var ja) ? ja : null;

    /// <summary>tick <paramref name="i"/>に<paramref name="side"/>のサイドに出ている弾消しリング。リングは撃った側のサイドに出て、そのサイドの弾を消す。</summary>
    public static List<ClearRing> At(Window w, int i, int side) => Scan.For(w).At(i, side);

    /// <summary><paramref name="side"/>のサイドに弾消しリングが出たtick。昇順。</summary>
    /// <remarks>被弾窓の先頭より前に出たリングは<c>Index</c>が負になる。シークバーに点を打つときは除く。0に直すと被弾窓の先頭で発動したことになってしまう。</remarks>
    public static IReadOnlyList<ClearRingOrigin> Origins(Window w, int side) => Scan.For(w).Origins(side);

    // pN_hit_list_countのbit31（native/th09_tickhook/tickbus.hのTICKBUS_HITLIST_VALID）
    private const long HitListValid = AnalysisTables.HitlistValid;

    // pN_player_stateの「やられ」
    private const int PlayerStateDown = AnalysisTables.PlayerStateDown;

    // これより大きく下がったらゲージが減ったとみなす。QuickCards.CardZeroTolと同じ値だが「0になったか」を調べる幅とは意味が違うので分ける
    private const double GaugeDropEps = AnalysisTables.GaugeDropEps;

    // 読む列の名前。主リングにある名前かは自己検査で調べる
    private const string SpellWord = "spell_attacks";
    private const string BossWord = "boss_attacks";

    /// <summary>このクラスが読む主リングの列。</summary>
    private static IEnumerable<string> WordsRead(int side)
    {
        yield return $"p{side}_gauge";
        yield return $"p{side}_{SpellWord}";
        yield return $"p{side}_{BossWord}";
        yield return $"p{side}_player_state";
        yield return $"p{side}_hit_list_count";
        yield return $"p{side}_pos_x";
        yield return $"p{side}_pos_y";
    }

    private static ClearRingSource RingSourceOf(CardSource s) => s switch
    {
        CardSource.Gauge => ClearRingSource.Gauge,
        CardSource.Quick => ClearRingSource.Quick,
        // 呼び出し側が除いているのでここには来ない。来たときにGaugeとみなすと出ていないリングを描いてしまう
        _ => throw new InvalidOperationException(
                 "スペルポイント由来のカードアタックはリングを作らない（起点の段で落とすこと）"),
    };

    /// <summary>カードアタックのレベルについて画面に出す注記。なければ<c>null</c>。</summary>
    /// <param name="zero">発動でゲージが0になったか。レベルが推定なら<c>Source == Quick</c>と同じ値になるのでゲージの値を持たない呼び出し側はそちらを渡してよい。</param>
    /// <param name="d"><see cref="QuickCards.OfDrop"/>の結果。</param>
    /// <remarks>
    /// 注記があるのは次の3つ。
    /// 推定でゲージが0になった: ゲージがレベルの境目に近く、1つ上のレベルだった可能性がある
    /// 推定でゲージが残った: ボスアタックの回数が読めず、C4とクイックのC3を区別できない
    /// 確かでクイックなのにゲージが残った: 相手サイドにボスがいるのでC4がC3に下がり、ゲージが1本残った
    /// <see cref="QuickCards.OfDrop"/>が推定にする条件を増やしたらここの理由も増やす。
    /// </remarks>
    public static string? CardNote(bool zero, CardDrop d)
    {
        if (!d.Certain)
            return zero ? AnalysisTables.QuickLevelNote : AnalysisTables.CardNoBossWordNote;
        return !zero && d.Source == CardSource.Quick ? AnalysisTables.QuickDowngradeNote : null;
    }

    private static string RingKindOf(CardLevel level) => level switch
    {
        CardLevel.C2 => "c2",
        CardLevel.C3 => "c3",
        CardLevel.C4 => "c4",
        _ => throw new InvalidOperationException("知らないカードのレベル: " + level),
    };

    /// <summary>被弾窓1本の弾消しリングの計算。</summary>
    /// <remarks><see cref="At"/>はtickごとに呼ばれるので発動や進んだフレーム数は被弾窓ごとに1回だけ調べて残す。</remarks>
    private sealed class Scan
    {
        private static readonly ConditionalWeakTable<Window, Scan> Cached = new();

        public static Scan For(Window w) =>
            Cached.GetValue(w, static x => new Scan(new WindowExt(x)));

        private readonly IExtSource _src;
        private readonly int _n, _preN;
        private readonly Dictionary<int, bool[]> _adv = [];
        private readonly Dictionary<int, int[]> _advCum = [];
        private readonly Dictionary<int, List<ClearRingOrigin>> _bySide = [];
        private List<ClearRingOrigin>? _cards;
        private List<ClearRingOrigin>? _hits;

        // 発動したtickの位置が読めないときに代わりに見るtick
        private static readonly int[] CenterProbe = [0, -1, 1];

        public Scan(IExtSource src)
        {
            _src = src; _n = src.TickCount; _preN = src.PreCount;
        }

        /// <summary>被弾窓のtick（負なら先頭より前）を、つなげた列の添字にする。</summary>
        private int X(int i) => _src.ExtIndex(i);

        /// <summary>被弾窓の先頭より前もつなげた列。長さは<c>PreCount + TickCount</c>。列がなければ<c>null</c>。</summary>
        private double?[]? Ext(string name) => _src.ExtSeries(name);

        /// <summary>tickごとにこのサイドのリングが1フレーム進んだか（<see cref="ExtReads.AdvanceFlags"/>）。</summary>
        public bool[] Adv(int side)
        {
            if (_adv.TryGetValue(side, out var got)) return got;
            return _adv[side] = _src.AdvanceFlags(side);
        }

        /// <summary><see cref="Adv"/>が<c>true</c>の数の累計。<c>cum[k]</c>は先頭から<c>k</c>個までの数。毎回数えずに引き算で済ませるために使う。</summary>
        private int[] AdvCum(int side)
        {
            if (_advCum.TryGetValue(side, out var got)) return got;
            var flags = Adv(side);
            var cum = new int[flags.Length + 1];
            for (int k = 0; k < flags.Length; k++) cum[k + 1] = cum[k] + (flags[k] ? 1 : 0);
            _advCum[side] = cum;
            return cum;
        }

        /// <summary>tick <paramref name="start"/>から<paramref name="i"/>まで（両端を含む）にリングが進んだフレーム数。</summary>
        public int FrameOf(int side, int start, int i) =>
            AdvCum(side)[X(i) + 1] - AdvCum(side)[X(start)];

        /// <summary>カードアタックで出たリング。被弾窓の先頭より前も含む。</summary>
        /// <remarks>スペルポイントで発動したC3は除く。ゲージを使わずにリングを作る処理はゲームの中に見つかっていない。</remarks>
        private List<ClearRingOrigin> Cards()
        {
            if (_cards is not null) return _cards;
            var outv = new List<ClearRingOrigin>();
            // スペルポイントで発動したC3はリングが出ない。レベルが決まらない発動は種類が決まらない
            foreach (var e in CardEvents.Of(_src).Cards())
            {
                if (e.Source == CardSource.Spell || e.Level is not CardLevel lv) continue;
                outv.Add(new ClearRingOrigin(e.Index, e.Side, RingKindOf(lv), RingSourceOf(e.Source), e.Certain,
                                             CardNote(e.SpentAll, new CardDrop(e.Source, lv, e.Certain))));
            }
            // CardEventsと同じく、tickの順で同じtickなら1Pが先
            _cards = outv;
            return _cards;
        }

        /// <summary>被弾で出たリング（<see cref="ExtReads.HitOrigins"/>）。</summary>
        private List<ClearRingOrigin> Hits()
        {
            if (_hits is not null) return _hits;
            _hits = _src.HitOrigins(1).Concat(_src.HitOrigins(2))
                        .OrderBy(e => e.Index).ThenBy(e => e.Side).ToList();
            return _hits;
        }

        public List<ClearRingOrigin> Origins(int side)
        {
            if (_bySide.TryGetValue(side, out var got)) return got;
            var outv = Cards().Where(e => e.Side == side)
                              .Concat(Hits().Where(e => e.Side == side))
                              .OrderBy(e => e.Index).ToList();
            _bySide[side] = outv;
            return outv;
        }

        /// <summary>リングの中心。出たtickの自機の位置で読めなければ前後1tickの位置を使う。どちらも読めなければ<c>null</c>。</summary>
        /// <remarks>リングは自機に追従しないので描くtickの位置は使わない。</remarks>
        private (double X, double Y)? Center(int side, int index)
        {
            var xs = Ext($"p{side}_pos_x");
            var ys = Ext($"p{side}_pos_y");
            foreach (int d in CenterProbe)
            {
                var x = _src.ValueAt(xs, index + d);
                var y = _src.ValueAt(ys, index + d);
                if (x is not null && y is not null) return (x.Value, y.Value);
            }
            return null;
        }

        public List<ClearRing> At(int i, int side)
        {
            var outv = new List<ClearRing>();
            if (i < 0 || i >= _n) return outv;
            foreach (var e in Origins(side))
            {
                if (e.Index > i) continue;
                if (Shape(e.Kind) is not ClearRingShape sh) continue;   // 表にない種類は描かない
                int frame = FrameOf(side, e.Index, i);
                if (sh.Radius(frame) is not double r) continue;         // まだ1フレームも進んでいないか、もう消えた
                if (Center(e.Side, e.Index) is not (double cx, double cy)) continue;
                outv.Add(new ClearRing
                {
                    Kind = e.Kind, X = cx, Y = cy, R = r,
                    Frame = frame, Frames = sh.Frames,
                    Source = e.Source, Certain = e.Certain,
                    Note = e.Index < 0 ? JoinPreNote(e.Note) : e.Note,
                    Pre = e.Index < 0, Origin = e.Index,
                });
            }
            return outv;
        }
    }

    // 1Pだけが発動する合成の被弾窓。ゲージはdropAtのtickでbeforeからafterに変わる
    private static Scan Synthetic(int n, int dropAt, double before, double after,
                                  bool valid = true)
    {
        var src = CardEvents.FakeExt.Quiet(n, 0)
            .With("p1_gauge", i => i < dropAt ? before : after)
            .With("p1_spell_attacks", i => i < dropAt ? 0.0 : 1.0)
            .With("p1_boss_attacks", _ => 0.0)
            .With("p1_pos_x", _ => 10.0)
            .With("p1_pos_y", _ => 20.0)
            // validがfalseなら0ではなく値を読めなかったことにする
            .With("p1_hit_list_count", _ => valid ? (double)(HitListValid | 3) : null);
        return new Scan(src);
    }

    // 注記の自己検査に使うゲージの組み合わせ。レベルの境目の前後を選んである
    private static readonly (double Before, double After, bool? Boss, bool Spell)[] NoteGrid = BuildNoteGrid();

    private static (double Before, double After, bool? Boss, bool Spell)[] BuildNoteGrid()
    {
        double[] befores =
        [
            100.0, 108.47, 150.0, 197.11, 198.26, 199.0, 200.0, 250.0,
            295.0, 299.583, 300.0, 300.327, 350.0, 395.08, 398.41, 400.0, 401.0, 500.0, 600.0,
        ];
        double[] drops = [50.0, 100.0, 200.0, 297.0, 300.0, 303.0, 400.0];
        var outv = new List<(double, double, bool?, bool)>();
        foreach (var before in befores)
        {
            var afters = new List<double> { 0.0 };
            foreach (var d in drops) afters.Add(before - d);
            foreach (var after in afters)
            {
                if (after >= before - GaugeDropEps) continue;   // 減っていなければ発動にならない
                foreach (bool? boss in new bool?[] { true, false, null })
                    foreach (bool spell in new[] { true, false })
                        outv.Add((before, after, boss, spell));
            }
        }
        return outv.ToArray();
    }
}
