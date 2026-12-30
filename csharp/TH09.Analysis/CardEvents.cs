using System.Runtime.CompilerServices;

namespace TH09.Analysis;

// カードアタックとボスアタックの発動を調べて、シークバーの点とカットインの帯に出す名前を作る。
// 盤面が止まっている区間（FreezeSpans）とは分けて調べる。帯の出ない発動もあり、シークバーの点は帯がなくても要るため

/// <summary>ボスアタックの種類。</summary>
public enum BossSource
{
    /// <summary>新しく送ったボスアタック。</summary>
    Boss,

    /// <summary>ボスリバーサル（自サイドにいるボスを相手に送り返した）。<c>pN_boss_attacks</c>と同じtickに<c>pN_boss_reversals</c>も増える。</summary>
    Reversal,
}

/// <summary>カードアタックの発動1回。</summary>
/// <param name="Index">発動したtick。0が被弾窓の先頭で、それより前の発動は負になる。負の発動はシークバーに点を打てないが、被弾窓の先頭で切れたカットインの帯に名前を付けるのに使う。</param>
/// <param name="Side">撃った側（1か2）。カットインを見せられる側ではない。</param>
/// <param name="Source">発動のしかた。</param>
/// <param name="Level">レベル。ゲージの減り方から決まらなければ<c>null</c>。</param>
/// <param name="Certain">レベルが確定しているかどうか。<c>false</c>なら推定で、理由は<see cref="ClearRings.CardNote"/>で分かる。</param>
public readonly record struct CardAttackEvent(int Index, int Side, CardSource Source,
                                              CardLevel? Level, bool Certain)
{
    /// <summary>発動でゲージが0になったか。</summary>
    public bool SpentAll { get; init; }
}

/// <summary>ボスアタックの発動1回。</summary>
/// <param name="Index">発動したtick。負の値の意味は<see cref="CardAttackEvent"/>と同じ。</param>
/// <param name="Side">撃った側（1か2）。</param>
/// <param name="Source">ボスアタックかボスリバーサルか。</param>
/// <param name="Level">発動したtickに超えたスペルポイントのしきい値（10万・30万・50万）。超えていなければ<c>null</c>。</param>
public readonly record struct BossAttackEvent(int Index, int Side, BossSource Source, int? Level);

/// <summary>カットインの帯に出す名前とその帯を出した発動。</summary>
/// <remarks>発動が分からない帯では<c>Text</c>が「カットイン」、ほかはすべて<c>null</c>。</remarks>
/// <param name="Text">帯に出す日本語の名前。</param>
/// <param name="Side">発動した側。</param>
/// <param name="Source">発動の種類の鍵（<c>gauge</c> / <c>quick</c> / <c>spell</c> / <c>boss</c> / <c>reversal</c>）。</param>
public readonly record struct CutinName(string Text, int? Side, string? Source)
{
    /// <summary>帯を出したカードアタック。ボスアタックの帯なら<c>null</c>。画面が日本語以外の名前を作るのに使う。</summary>
    public CardAttackEvent? Card { get; init; }

    /// <summary>帯を出したボスアタック。カードアタックの帯なら<c>null</c>。</summary>
    public BossAttackEvent? Boss { get; init; }
}

/// <summary>主リングの列を被弾窓の先頭より前のtickも含めて読むインターフェース。</summary>
/// <remarks>本番では<see cref="WindowExt"/>を使う。<c>Window</c>はLayer 0の記録からしか作れないので検査では合成した列を渡すために差し替える。</remarks>
public interface IExtSource
{
    /// <summary>被弾窓の長さ（tick）。</summary>
    int TickCount { get; }

    /// <summary>被弾窓の先頭より前にあるtickの数。</summary>
    int PreCount { get; }

    /// <summary>被弾窓のtick（負なら先頭より前）を<see cref="ExtSeries"/>の添字にする。</summary>
    int ExtIndex(int i);

    /// <summary>先頭より前のtickと被弾窓のtickをつなげた列。列がなければ<c>null</c>。</summary>
    double?[]? ExtSeries(string name);
}

/// <summary><see cref="Window"/>を<see cref="IExtSource"/>として使う。</summary>
public sealed class WindowExt : IExtSource
{
    private readonly Window _w;
    public WindowExt(Window w) => _w = w;
    public int TickCount => _w.TickCount;
    public int PreCount => _w.PreCount;
    public int ExtIndex(int i) => _w.ExtIndex(i);
    public double?[]? ExtSeries(string name) => _w.ExtSeries(name);
}

/// <summary><see cref="IExtSource"/>の列の読み方。カードアタックの発動・弾消しリング・ゲージ回復で使う。</summary>
internal static class ExtReads
{
    /// <summary>tick <paramref name="i"/>の値。<paramref name="i"/>が負なら被弾窓の先頭より前。列がない・範囲外・読めていないのどれかなら<c>null</c>。</summary>
    public static double? ValueAt(this IExtSource src, double?[]? col, int i)
    {
        if (col is null) return null;
        int k = src.ExtIndex(i);
        return (uint)k < (uint)col.Length ? col[k] : null;
    }

    private static double?[] Required(this IExtSource src, string name) =>
        src.ExtSeries(name) ?? throw new KeyNotFoundException("被弾窓に列がありません: " + name);

    /// <summary>tick <paramref name="i"/>で値が増えたか。直前のtickか<paramref name="i"/>の値が読めていなければ<c>null</c>。</summary>
    /// <remarks><c>false</c>と<c>null</c>は分けて扱う。<see cref="QuickCards.OfDrop"/>はボスアタックの回数が読めないときだけC4を「推定」とし、増えていなければC4ではないと判断する。</remarks>
    public static bool? Rose(this IExtSource src, double?[]? col, int i)
    {
        var a = src.ValueAt(col, i - 1);
        var b = src.ValueAt(col, i);
        if (a is null || b is null) return null;
        return (long)b.Value > (long)a.Value;
    }

    /// <summary><c>pN_hit_list_count</c>の値から、そのtickに弾消しリングと爆風が1フレーム進んだかを返す。</summary>
    /// <remarks>DLLはリングの更新が実行されたフレームでbit31を立てる。値が読めていないtickは実行されなかったとは限らないので進んだとみなす。</remarks>
    public static bool Advanced(long? word) => word is not long w || (w & AnalysisTables.HitlistValid) != 0;

    /// <summary>tickごとの<see cref="Advanced"/>。被弾窓の先頭より前も含むので長さは<c>PreCount + TickCount</c>。列がなければ例外にする。</summary>
    public static bool[] AdvanceFlags(this IExtSource src, int side)
    {
        var col = src.Required($"p{side}_hit_list_count");
        var outv = new bool[src.PreCount + src.TickCount];
        for (int k = 0; k < outv.Length; k++)
            // hit_list_countはu32なのでdoubleでも正確に表せる
            outv[k] = Advanced(col[k] is double v ? (long)v : null);
        return outv;
    }

    /// <summary>被弾の弾消しリングが出たtickを昇順で返す。被弾窓の先頭より前も含む。列がなければ例外にする。</summary>
    /// <remarks>
    /// リングが出るのは被弾した直後ではなく<c>pN_player_state</c>の「やられ」が終わったtick。リングを作る<c>0x0041E720</c>は「やられ」の間だけ呼ばれ、リングは「やられ」の終わりに出る。
    /// 被弾からは61フレーム（bit31の立ったtickで数える）後になる。被弾したtickに出すと約1秒早くなる。
    /// </remarks>
    public static List<ClearRingOrigin> HitOrigins(this IExtSource src, int side)
    {
        var outv = new List<ClearRingOrigin>();
        var st = src.Required($"p{side}_player_state");
        for (int i = -src.PreCount + 1; i < src.TickCount; i++)
        {
            var a = src.ValueAt(st, i - 1);
            var b = src.ValueAt(st, i);
            if (a is null || b is null) continue;
            if ((int)a.Value == AnalysisTables.PlayerStateDown && (int)b.Value != AnalysisTables.PlayerStateDown)
                // 種類もレベルも決まっているので推定の理由はない
                outv.Add(new ClearRingOrigin(i, side, ClearRings.KindHit, ClearRingSource.Hit, true, null));
        }
        return outv;
    }
}

/// <summary>被弾窓1本のカードアタックとボスアタックの発動を調べ、名前を付ける。</summary>
/// <remarks>
/// 結果は被弾窓ごとに残す（<see cref="For"/>）。両サイドの全tickを調べるので帯を描くたびに調べ直すと遅い。
/// どの発動が出したか決まらない帯に推測で名前を付けない。その帯は<see cref="CutinName.Side"/>が<c>null</c>になる。
/// </remarks>
public sealed class CardEvents
{


    /// <summary>カードアタックのレベルの短い名前。</summary>
    /// <remarks><c>AnalysisTables.CardLevelJaPacked</c>は敵の分類に使う別の表でC4がない。</remarks>
    private static readonly Dictionary<string, string> LevelJa = Table(AnalysisTables.CardLevelShortJaPacked);

    /// <summary>カードアタックの発動のしかたを名前の括弧の中に短く書く注釈（<c>Quick</c>、<c>50万</c>）。<c>gauge</c>は空文字。</summary>
    private static readonly Dictionary<string, string> SourceNoteJa = Table(AnalysisTables.CardSourceNoteJaPacked);

    /// <summary>カードアタックの発動のしかたをシークバーの凡例に書く長い名前（<c>カードアタック</c>、<c>クイックカードアタック</c>、<c>50万C3</c>）。</summary>
    private static readonly Dictionary<string, string> SourceLongJa = Table(AnalysisTables.CardSourceJaPacked);

    /// <summary>ボスアタックの種類の短い名前（<c>Boss</c>、<c>Rev</c>）。</summary>
    private static readonly Dictionary<string, string> BossShortJa = Table(AnalysisTables.BossShortJaPacked);

    /// <summary>スペルポイントのしきい値の短い名前（<c>10万</c>など）。</summary>
    private static readonly Dictionary<int, string> BossLevelJa = IntTable(AnalysisTables.BossLevelJaPacked);

    /// <summary>ボスアタックを発動させるスペルポイントのしきい値。大きい順に並んでいる。調べるのもこの順。</summary>
    private static readonly int[] BossLevelBySp =
        Packed.Lines(AnalysisTables.BossLevelBySpPacked).Select(int.Parse).ToArray();

    private static Dictionary<string, string> Table(string packed)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in Packed.Lines(packed))
        {
            // 値が空文字の行もある
            int at = line.IndexOf('\t');
            if (at < 0) throw new InvalidDataException("表の行に区切りが無い: " + line);
            map[line[..at]] = line[(at + 1)..];
        }
        return map;
    }

    private static Dictionary<int, string> IntTable(string packed)
    {
        var map = new Dictionary<int, string>();
        foreach (var (k, v) in Table(packed)) map[int.Parse(k)] = v;
        return map;
    }

    // 表の鍵と同じ文字列にする。表にあるかは自己検査で調べる
    private static readonly Dictionary<CardSource, string> CardSourceKey = new()
    {
        [CardSource.Gauge] = "gauge",
        [CardSource.Quick] = "quick",
        [CardSource.Spell] = "spell",
    };

    private static readonly Dictionary<CardLevel, string> CardLevelKey = new()
    {
        [CardLevel.C2] = "c2",
        [CardLevel.C3] = "c3",
        [CardLevel.C4] = "c4",
    };

    private static readonly Dictionary<BossSource, string> BossSourceKey = new()
    {
        [BossSource.Boss] = "boss",
        [BossSource.Reversal] = "reversal",
    };

    /// <summary>発動の種類の鍵（<see cref="CutinName.Source"/>）。</summary>
    public static string SourceKey(CardSource s) => CardSourceKey[s];

    /// <summary>発動の種類の鍵（<see cref="CutinName.Source"/>）。</summary>
    public static string SourceKey(BossSource s) => BossSourceKey[s];

    /// <summary>シークバーの凡例に書く長い名前。表になければ<c>null</c>。</summary>
    public static string? SourceLongName(CardSource s) =>
        CardSourceKey.TryGetValue(s, out var key) && SourceLongJa.TryGetValue(key, out var ja) ? ja : null;

    /// <summary>スペルポイントで発動したC3はゲージも減らず弾消しリングも出ない、という注記。</summary>
    public static string SpellNote => AnalysisTables.CardSpellNote;

    /// <summary>名前の前に<c>1P</c>か<c>2P</c>を付ける。サイドが<c>null</c>なら名前だけを返す。</summary>
    public static string? SideLabel(int? side, string? text)
    {
        if (side is null || text is null) return text;
        return Fill(AnalysisTables.SideLabelFmt, side.Value.ToString(), text);
    }

    /// <summary>名前の後ろに括弧で注釈を付ける。注釈が空なら名前だけを返す。</summary>
    public static string NoteLabel(string name, string? note) =>
        string.IsNullOrEmpty(note) ? name : Fill(AnalysisTables.NoteLabelFmt, name, note);

    /// <summary>書式の<c>%d</c>と<c>%s</c>を前から順に値で置き換える。個数が合わなければ例外にする。</summary>
    /// <remarks><c>string.Replace</c>を続けて呼ぶと先に入れた値の中の<c>%s</c>まで次の値で置き換わる。</remarks>
    private static string Fill(string fmt, params string[] args)
    {
        var outv = new System.Text.StringBuilder(fmt.Length + 16);
        int at = 0, used = 0;
        while (at < fmt.Length)
        {
            char c = fmt[at];
            if (c == '%' && at + 1 < fmt.Length && (fmt[at + 1] == 'd' || fmt[at + 1] == 's'))
            {
                if (used >= args.Length)
                    throw new InvalidOperationException("書式のプレースホルダが引数より多い: " + fmt);
                outv.Append(args[used++]);
                at += 2;
                continue;
            }
            outv.Append(c);
            at++;
        }
        if (used != args.Length)
            throw new InvalidOperationException("書式のプレースホルダが引数より少ない: " + fmt);
        return outv.ToString();
    }

    /// <summary>発動のしかたを名前の括弧の中に書く短い注釈。<c>Gauge</c>なら空文字。画面が日本語以外の名前を作るのに使う。</summary>
    public static string SourceNote(CardSource source) => SourceNoteJa[CardSourceKey[source]];

    /// <summary>カードアタックとボスアタックの名前をつなぐ文字（<c>C3&amp;Rev</c>の<c>&amp;</c>）。</summary>
    public static string BossJoin => AnalysisTables.LabelJoin;

    /// <summary>括弧の中の注釈をつなぐ文字（<c>Quick・喰らい</c>の<c>・</c>）。</summary>
    public static string NoteJoin => AnalysisTables.CardNoteJoin;

    /// <summary>ボスアタックの種類の短い名前。</summary>
    public static string BossShortName(BossSource source) => BossShortJa[BossSourceKey[source]];

    /// <summary>スペルポイントのしきい値の短い名前。表になければ<c>null</c>。</summary>
    public static string? BossLevelNote(int level) => BossLevelJa.TryGetValue(level, out var s) ? s : null;

    /// <summary>レベルの短い名前。レベルが決まっていなければ<c>C?</c>、表になければ<c>?</c>。</summary>
    public static string CardLevelName(CardLevel? level) =>
        level is not { } lv ? "C?"
        : CardLevelKey.TryGetValue(lv, out var key) && LevelJa.TryGetValue(key, out var ja) ? ja : "?";

    /// <summary>名前の括弧の中に発動のしかたと<paramref name="extra"/>の注釈をこの順に並べる。空の注釈は飛ばす。</summary>
    private static string CardNoteLabel(string name, CardSource source, IReadOnlyList<string>? extra)
    {
        var notes = new List<string>();
        var head = SourceNoteJa[CardSourceKey[source]];
        if (head.Length > 0) notes.Add(head);
        if (extra is not null)
            foreach (var s in extra)
                if (!string.IsNullOrEmpty(s)) notes.Add(s);
        return NoteLabel(name, string.Join(AnalysisTables.CardNoteJoin, notes));
    }

    /// <summary>シークバーの点に添える短い名前。<c>1P</c>や<c>2P</c>は付けない。</summary>
    public static string CardLabel(CardSource source, CardLevel level) =>
        CardNoteLabel(CardLevelName(level), source, null);

    /// <summary>ボスアタックの短い名前。<c>1P</c>や<c>2P</c>は付けない。<paramref name="level"/>が<c>null</c>なら注釈を付けない。</summary>
    public static string BossLabel(BossSource source, int? level)
    {
        var name = BossShortJa[BossSourceKey[source]];
        // levelはBossLevelBySpのどれかでBossLevelJaに必ずある（自己検査で調べる）。なければ例外にする
        return NoteLabel(name, level is null ? null : BossLevelJa[level.Value]);
    }

    private static readonly ConditionalWeakTable<Window, CardEvents> Cached = new();

    /// <summary>被弾窓の発動。調べた結果は被弾窓ごとに残す。</summary>
    public static CardEvents For(Window w) =>
        Cached.GetValue(w, static x => new CardEvents(new WindowExt(x)));

    /// <summary>被弾窓ではなく列を渡して調べる。結果は残さない。</summary>
    public static CardEvents Of(IExtSource src) => new(src);

    private readonly IExtSource _src;
    private readonly int _n, _preN;
    private List<CardAttackEvent>? _cards;
    private List<BossAttackEvent>? _bosses;

    private CardEvents(IExtSource src)
    {
        _src = src; _n = src.TickCount; _preN = src.PreCount;
    }

    private double?[]? Ext(string name) => _src.ExtSeries(name);

    /// <summary>主リングの列のtick <paramref name="i"/>の値。<paramref name="i"/>が負なら被弾窓の先頭より前。列がない・範囲外・読めていないのどれかなら<c>null</c>。</summary>
    public double? ExtAt(string name, int i) => _src.ValueAt(Ext(name), i);

    /// <summary>カードアタックの発動。tickの順に並べ、同じtickなら1Pを先にする。</summary>
    /// <remarks>
    /// 発動は次の2通り。
    /// 1. ゲージが減ったtick: 発動のしかたとレベルは<see cref="QuickCards.OfDrop"/>が決める。レベルが決まらなくても<c>pN_spell_attacks</c>が増えていれば発動とみなし、レベルを<c>null</c>にする。どちらでもなければラウンド終了のリセットなので除く
    /// 2. ゲージが減らずに<c>pN_spell_attacks</c>が増えたtick: スペルポイントで発動したC3。実測ではほぼすべてが<c>pN_spell_points</c>が50万を超えたtickだった。弾消しリングは出ないがカットインは出る
    /// </remarks>
    public IReadOnlyList<CardAttackEvent> Cards()
    {
        if (_cards is not null) return _cards;
        var outv = new List<CardAttackEvent>();
        for (int side = 1; side <= 2; side++)
        {
            var g = Ext($"p{side}_gauge");
            if (g is null) continue;
            var sa = Ext($"p{side}_spell_attacks");
            var ba = Ext($"p{side}_boss_attacks");
            for (int i = -_preN + 1; i < _n; i++)
            {
                var a = _src.ValueAt(g, i - 1);
                var b = _src.ValueAt(g, i);
                bool dropped = a is not null && b is not null
                               && b.Value < a.Value - AnalysisTables.GaugeDropEps;
                if (dropped)
                {
                    // 列がないか読めていなければ増えていないとみなす
                    bool spellRose = _src.Rose(sa, i) ?? false;
                    bool zero = Math.Abs(b!.Value) <= QuickCards.CardZeroTol;
                    if (QuickCards.OfDrop(a!.Value, b.Value, _src.Rose(ba, i), spellRose) is CardDrop d)
                        outv.Add(new CardAttackEvent(i, side, d.Source, d.Level, d.Certain) { SpentAll = zero });
                    // 減った量からレベルが決まらなくても回数が増えていれば発動している
                    else if (spellRose)
                        outv.Add(new CardAttackEvent(i, side, zero ? CardSource.Quick : CardSource.Gauge, null, true)
                                 { SpentAll = zero });
                    continue;      // ラウンド終了のリセットなど
                }
                var p = _src.ValueAt(sa, i - 1);
                var q = _src.ValueAt(sa, i);
                if (p is null || q is null) continue;
                if ((long)q.Value > (long)p.Value)
                    outv.Add(new CardAttackEvent(i, side, CardSource.Spell, CardLevel.C3, true));
            }
        }
        _cards = outv.OrderBy(e => e.Index).ThenBy(e => e.Side).ToList();
        return _cards;
    }

    /// <summary>ボスアタックの発動。tickの順に並べ、同じtickなら1Pを先にする。</summary>
    /// <remarks>
    /// <c>pN_boss_attacks</c>が増えたtickを発動とする。同じtickに<c>pN_boss_reversals</c>も増えていればボスリバーサル。実測ではボスリバーサルの直前は必ず撃った側の<c>pN_boss_type</c>が3（自サイドにボスがいる）で、それ以外の発動では3にならなかった。
    /// 相手の<c>pN_boss_type</c>が0から変わったtickは使わない。同じボスが着いたことを表すだけなので使うと1回の発動が2つになる。
    /// </remarks>
    public IReadOnlyList<BossAttackEvent> Bosses()
    {
        if (_bosses is not null) return _bosses;
        var outv = new List<BossAttackEvent>();
        for (int side = 1; side <= 2; side++)
        {
            var ba = Ext($"p{side}_boss_attacks");
            if (ba is null) continue;
            var br = Ext($"p{side}_boss_reversals");
            var sp = Ext($"p{side}_spell_points");
            for (int i = -_preN + 1; i < _n; i++)
            {
                var a = _src.ValueAt(ba, i - 1);
                var b = _src.ValueAt(ba, i);
                if (a is null || b is null || (long)b.Value <= (long)a.Value) continue;
                var p = _src.ValueAt(br, i - 1);
                var q = _src.ValueAt(br, i);
                bool rev = p is not null && q is not null && (long)q.Value > (long)p.Value;
                var s0 = _src.ValueAt(sp, i - 1);
                var s1 = _src.ValueAt(sp, i);
                int? level = null;
                if (s0 is not null && s1 is not null)
                {
                    long lo = (long)s0.Value, hi = (long)s1.Value;
                    // 一度に2つ以上のしきい値を超えたら大きいほうにする
                    foreach (var t in BossLevelBySp)
                        if (lo < t && t <= hi) { level = t; break; }
                }
                outv.Add(new BossAttackEvent(i, side, rev ? BossSource.Reversal : BossSource.Boss,
                                             level));
            }
        }
        _bosses = outv.OrderBy(e => e.Index).ThenBy(e => e.Side).ToList();
        return _bosses;
    }

    /// <summary>カットインの帯を出したカードアタック。決まらなければ<c>null</c>。</summary>
    /// <param name="start">帯の先頭のtick。</param>
    /// <remarks>帯の先頭から±2tick（<c>CutinCardTol</c>）以内の発動を探す。2つ以上あればどちらとも決めずに<c>null</c>を返す。</remarks>
    public CardAttackEvent? CutinCard(int start)
    {
        CardAttackEvent? got = null;
        foreach (var e in Cards())
        {
            if (Math.Abs(e.Index - start) > AnalysisTables.CutinCardTol) continue;
            if (got is not null) return null;      // 2つ目が見つかったので決めない
            got = e;
        }
        return got;
    }

    /// <summary>カットインの帯を出したボスアタック。探し方は<see cref="CutinCard"/>と同じ。</summary>
    public BossAttackEvent? CutinBoss(int start)
    {
        BossAttackEvent? got = null;
        foreach (var e in Bosses())
        {
            if (Math.Abs(e.Index - start) > AnalysisTables.CutinCardTol) continue;
            if (got is not null) return null;
            got = e;
        }
        return got;
    }

    /// <summary>カードアタックの短い名前。<c>1P</c>や<c>2P</c>は付けない。</summary>
    /// <param name="e">発動。</param>
    /// <param name="extra">括弧の中に足す注釈（シークバーの点の「喰らい」など）。</param>
    /// <remarks>同じ側のボスアタックと同時に出た50万C3は<c>C3&amp;Rev(50万)</c>のように1つの名前にまとめる（<see cref="MergedBoss"/>）。</remarks>
    public string CardFullName(CardAttackEvent e, IReadOnlyList<string>? extra = null)
    {
        var name = CardLevelName(e.Level);
        if (MergedBoss(e) is BossAttackEvent b)
            name = name + AnalysisTables.LabelJoin + BossShortJa[BossSourceKey[b.Source]];
        return CardNoteLabel(name, e.Source, extra);
    }

    /// <summary>名前に「&amp;Boss」や「&amp;Rev」としてまとめるボスアタック。まとめなければ<c>null</c>。</summary>
    /// <remarks>
    /// スペルポイントが50万に達するとC3とボスアタックが同時に出る。帯の名前は1つなので片方の名前だけにするともう片方が画面に出ない。
    /// C4はそれ自体がボスを送るカードアタックなのでまとめない。相手側のボスアタックともまとめない。
    /// </remarks>
    public BossAttackEvent? MergedBoss(CardAttackEvent e)
    {
        var boss = e.Source == CardSource.Spell ? CutinBoss(e.Index) : null;
        return boss is BossAttackEvent b && b.Side == e.Side ? b : null;
    }

    /// <summary>カットインの帯の名前とその帯を出した発動。</summary>
    /// <remarks>カードアタックを先に探し、なければボスアタックを探す。50万点では両方が同時に出るので順序が決まっていないと帯ごとに名前が変わる。どちらも決まらなければ名前は「カットイン」になる。</remarks>
    public CutinName CutinParts(int start)
    {
        if (CutinCard(start) is CardAttackEvent c)
            return new CutinName(SideLabel(c.Side, CardFullName(c))!, c.Side, SourceKey(c.Source)) { Card = c };
        if (CutinBoss(start) is BossAttackEvent b)
            return new CutinName(SideLabel(b.Side, BossLabel(b.Source, b.Level))!,
                                 b.Side, SourceKey(b.Source)) { Boss = b };
        return new CutinName(FreezeSpans.Label(FreezeSpans.KindCutin), null, null);
    }

    /// <summary>カットインの帯の名前。</summary>
    public string CutinLabel(int start) => CutinParts(start).Text;

    /// <summary>シークバーの点がこの帯と同じ発動の名前を出しているか。</summary>
    /// <remarks><c>true</c>なら帯の名前をシークバーに重ねて書かない。被弾窓の先頭より前の発動には点がないので<c>false</c>になる。</remarks>
    public bool CutinNamedByPoint(int start) =>
        CutinCard(start) is CardAttackEvent e && e.Index >= 0;

    /// <summary>自己検査。期待する名前は表から作らず文字で書く。表を変えたら期待する名前も直す。</summary>
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ("カードのレベルの表が3件ある（母数）", () =>
            LevelJa.Count == 3 ? null : $"{LevelJa.Count}件（表を引けていない）");
        yield return ("カードの源の注釈が3件ある（母数）", () =>
            SourceNoteJa.Count == 3 ? null : $"{SourceNoteJa.Count}件");
        yield return ("カードの源の長い名前（凡例向け）が3件ある（母数）", () =>
            SourceLongJa.Count == 3 ? null : $"{SourceLongJa.Count}件（表を引けていない）");
        yield return ("ボスの短い名前が2件ある（母数）", () =>
            BossShortJa.Count == 2 ? null : $"{BossShortJa.Count}件");
        yield return ("ボスのしきい値が3件ある（母数・並び順が意味を持つ）", () =>
            BossLevelBySp.Length == 3 && BossLevelBySp[0] > BossLevelBySp[^1]
                ? null : "しきい値: " + string.Join(",", BossLevelBySp));
        yield return ("列挙の鍵が全部その表にある（列挙と表が割れたら落ちる）", () =>
        {
            var gone = new List<string>();
            foreach (var (k, v) in CardLevelKey) if (!LevelJa.ContainsKey(v)) gone.Add($"level:{k}");
            foreach (var (k, v) in CardSourceKey) if (!SourceNoteJa.ContainsKey(v)) gone.Add($"source:{k}");
            foreach (var (k, v) in CardSourceKey) if (!SourceLongJa.ContainsKey(v)) gone.Add($"sourcelong:{k}");
            foreach (var (k, v) in BossSourceKey) if (!BossShortJa.ContainsKey(v)) gone.Add($"boss:{k}");
            foreach (var t in BossLevelBySp) if (!BossLevelJa.ContainsKey(t)) gone.Add($"sp:{t}");
            return gone.Count == 0 ? null : "表に無い鍵: " + string.Join(",", gone);
        });

        yield return ("カードの名前: 1P C2 / 2P C3(Quick) / 1P C3(50万)", () =>
        {
            var a = SideLabel(1, CardLabel(CardSource.Gauge, CardLevel.C2));
            var b = SideLabel(2, CardLabel(CardSource.Quick, CardLevel.C3));
            var c = SideLabel(1, CardLabel(CardSource.Spell, CardLevel.C3));
            if (a != "1P C2") return "gauge: " + a;
            if (b != "2P C3(Quick)") return "quick: " + b;
            return c == "1P C3(50万)" ? null : "spell: " + c;
        });
        yield return ("ボスの名前: 1P Boss(10万) / 2P Rev(30万) / しきい値なしはRevだけ", () =>
        {
            var a = SideLabel(1, BossLabel(BossSource.Boss, 100000));
            var b = SideLabel(2, BossLabel(BossSource.Reversal, 300000));
            var c = BossLabel(BossSource.Reversal, null);
            if (a != "1P Boss(10万)") return "boss: " + a;
            if (b != "2P Rev(30万)") return "rev: " + b;
            return c == "Rev" ? null : "しきい値なし: " + c;
        });
        yield return ("側が読めなければ側を付けない（黙って1Pにしない）", () =>
            SideLabel(null, "C2") == "C2" ? null : SideLabel(null, "C2"));
        yield return ("カードの源の長い名前: カードアタック / クイックカードアタック / 50万C3", () =>
        {
            var g = SourceLongName(CardSource.Gauge);
            var q = SourceLongName(CardSource.Quick);
            var s = SourceLongName(CardSource.Spell);
            if (g != "カードアタック") return "gauge: " + g;
            if (q != "クイックカードアタック") return "quick: " + q;
            return s == "50万C3" ? null : "spell: " + s;
        });
        yield return ("スペルポイント由来の注記の文言が空でない", () =>
            string.IsNullOrEmpty(SpellNote) ? "空（表を引けていない）" : null);
        yield return ("否定: C4が無い表（`CardLevelJaPacked`）で代用した誤った実装なら、C4が名前を失う", () =>
        {
            // 誤った実装: 敵の分類に使う表（鍵は2と3だけ）でレベルの名前を調べる
            var legacy = Table(AnalysisTables.CardLevelJaPacked);
            string LegacyName(CardLevel lv) =>
                legacy.TryGetValue(((int)lv + 2).ToString(), out var s) ? s : "?";
            if (LegacyName(CardLevel.C2) != "C2" || LegacyName(CardLevel.C3) != "C3")
                return "誤った実装の再現が間違っている（C2 / C3すら引けていない）";
            if (LegacyName(CardLevel.C4) != "?")
                return "誤った実装が落ちない（あちらの表にC4が入った ＝ 表が変わった）";
            var now = CardLevelName(CardLevel.C4);
            return now == "C4" ? null : "本番の実装もC4の名前を失っている: " + now;
        });
        yield return ("否定: 書式を素通しする誤った実装なら、画面に「%dP」と出る", () =>
        {
            var raw = AnalysisTables.SideLabelFmt;              // 誤った実装: 書式をそのまま使う
            if (!raw.Contains("%d", StringComparison.Ordinal))
                return "誤った実装が落ちない（書式にプレースホルダが無い ＝ 表が変わった）";
            var now = SideLabel(1, "C2")!;
            return now.Contains('%') ? "本番の実装も素通ししている: " + now : null;
        });
        yield return ("否定: 入れた文字列の中のプレースホルダを読み直さない", () =>
        {
            // 置き換えた値の中の%sがもう一度置き換えられないことを調べる
            var got = NoteLabel("%s", "50万");
            return got == "%s(50万)" ? null : "プレースホルダを読み直している: " + got;
        });
        yield return ("プレースホルダの数が合わなければ落ちる（黙って余らせない）", () =>
        {
            try { Fill("%s", "a", "b"); }
            catch (InvalidOperationException) { return null; }
            return "落ちなかった";
        });

        // サイド・レベル・tickを発動ごとに変えて、取り違えると答えが変わるようにする
        yield return ("減り幅が表に無くてもspell_attacksが増えていればレベルなしの起点を出す", () =>
        {
            IReadOnlyList<CardAttackEvent> Run(bool rose) => CardEvents.Of(new FakeExt(30, 0)
                .With("p1_gauge", i => i < 10 ? 400.0 : 250.0)
                .With("p1_spell_attacks", i => rose && i >= 10 ? 1.0 : 0.0)
                .With("p1_boss_attacks", _ => 0.0)).Cards();
            var got = Run(true);
            if (got.Count != 1) return $"起点{got.Count}件";
            if (got[0].Level is not null || got[0].Index != 10) return $"{got[0].Index}:{got[0].Level}";
            if (CardLevelName(got[0].Level) != "C?") return "名前: " + CardLevelName(got[0].Level);
            return Run(false).Count == 0 ? null : "回数が増えないゲージ減にも起点が出た";
        });
        yield return ("起点: ゲージ減は撃った側に出る（1Pと2Pで別のtick・別のレベル）", () =>
        {
            var ev = Sample().Cards();
            // 並びはtickの順で同じtickなら1Pが先
            var want = new (int Index, int Side, CardSource Source, CardLevel Level)[]
            {
                (-3, 2, CardSource.Gauge, CardLevel.C3),      // 被弾窓の先頭より前
                (5, 2, CardSource.Spell, CardLevel.C3),       // ゲージが減らずにspell_attacksが増えた
                (12, 1, CardSource.Quick, CardLevel.C4),      // ゲージが0になった
            };
            if (ev.Count != want.Length)
                return $"{ev.Count}件（{want.Length}件のはず）: "
                       + string.Join(" / ", ev.Select(e => $"{e.Index}:{e.Side}:{e.Source}:{e.Level}"));
            for (int k = 0; k < want.Length; k++)
                if (ev[k].Index != want[k].Index || ev[k].Side != want[k].Side
                    || ev[k].Source != want[k].Source || ev[k].Level != want[k].Level)
                    return $"{k}件目: {ev[k].Index}:{ev[k].Side}:{ev[k].Source}:{ev[k].Level}";
            return null;
        });
        yield return ("起点: ボスはreversalsの同時増加で分かれる（2本。片方は跨いでいない）", () =>
        {
            var ev = Sample().Bosses();
            if (ev.Count != 2)
                return $"{ev.Count}件（2件のはず）: "
                       + string.Join(" / ", ev.Select(e => $"{e.Index}:{e.Side}:{e.Source}"));
            // C4が送ったボス。reversalsは増えていないのでボスアタック
            var a = ev[0];
            if (a.Index != 12 || a.Side != 1) return $"1件目 ({a.Index},{a.Side})";
            if (a.Source != BossSource.Boss) return "1件目の種別: " + a.Source;
            if (a.Level is not null) return "跨いでいないのにしきい値が付いた: " + a.Level;
            // ボスリバーサル。カードアタックとは別のtickで別のサイド
            var b = ev[1];
            if (b.Index != 30 || b.Side != 2) return $"2件目 ({b.Index},{b.Side})";
            if (b.Source != BossSource.Reversal) return "2件目の種別: " + b.Source;
            return b.Level == 300000 ? null : "しきい値: " + (b.Level?.ToString() ?? "なし");
        });
        yield return ("否定: しきい値を跨がなければ付けない（「10万」と嘘を書かない）", () =>
        {
            var src = new FakeExt(20, 0)
                .With("p1_boss_attacks", i => i < 10 ? 0.0 : 1.0)
                .With("p1_boss_reversals", _ => 0.0)
                // しきい値を超えないように10万の手前で止める
                .With("p1_spell_points", i => i < 10 ? 99000.0 : 99900.0);
            var ev = CardEvents.Of(src).Bosses();
            if (ev.Count != 1) return $"{ev.Count}件";
            return ev[0].Level is null ? null : "しきい値を付けている: " + ev[0].Level;
        });

        yield return ("候補が2つ以上なら名乗らせない（黙ってどちらかに倒さない）", () =>
        {
            var src = new FakeExt(30, 0)
                // ±2tickの中に2つ（10と11）。サイドも変えてある
                .With("p1_gauge", i => i < 10 ? 400.0 : 300.0)
                .With("p2_gauge", i => i < 11 ? 400.0 : 300.0)
                .With("p1_spell_attacks", i => i < 10 ? 0.0 : 1.0)
                .With("p2_spell_attacks", i => i < 11 ? 0.0 : 1.0)
                .With("p1_boss_attacks", _ => 0.0)
                .With("p2_boss_attacks", _ => 0.0);
            var ce = CardEvents.Of(src);
            if (ce.Cards().Count != 2) return $"起点が{ce.Cards().Count}件（合成が間違っている）";
            if (ce.CutinCard(10) is not null) return "2つあるのに1つを採っている";
            // 13からは11だけが±2tickに入るので1つに決まる
            return ce.CutinCard(13) is CardAttackEvent e && e.Index == 11 && e.Side == 2
                ? null : "1つに決まるはずの帯で決まっていない";
        });
        yield return ("名前が付く帯と付かない帯（母数2本）", () =>
        {
            var ce = Sample();
            var far = ce.CutinParts(60);                       // どの発動からも遠い
            if (far.Text != "カットイン") return "遠い帯に名前が付いた: " + far.Text;
            if (far.Side is not null || far.Source is not null) return "遠い帯が側を名乗っている";
            var near = ce.CutinParts(12);                      // 1PのクイックのC4
            if (near.Text != "1P C4(Quick)") return "近い帯の名前: " + near.Text;
            return near.Side == 1 && near.Source == "quick" ? null
                : $"側/源: {near.Side}/{near.Source}";
        });
        yield return ("50万点はカードが先（同じtickにボスが立っていてもカードを採る）", () =>
        {
            var ce = MergeSample(bossSide: 1);
            var got = ce.CutinParts(5);
            return got.Text == "1P C3&Rev(50万)" && got.Source == "spell"
                ? null : $"{got.Text} / {got.Source}";
        });
        yield return ("否定: 側を見ずにまとめる誤った実装なら、相手のボスと合体する", () =>
        {
            var ce = MergeSample(bossSide: 2);                 // ボスは2P、カードは1P
            var boss = ce.CutinBoss(5);
            if (boss is null || boss.Value.Side != 2) return "合成が間違っている（2Pのボスが無い）";
            var got = ce.CutinParts(5);
            if (got.Text.Contains('&')) return "本番の実装も相手のボスと合体している: " + got.Text;
            return got.Text == "1P C3(50万)" ? null : "名前: " + got.Text;
        });
        yield return ("C4はボスを送るが、`C4&Boss` と2つ名乗らせない", () =>
        {
            var ce = Sample();                     // tick 12に1PのC4とボスアタックが両方ある
            if (ce.CutinBoss(12) is not BossAttackEvent b || b.Side != 1)
                return "合成が間違っている（C4のtickにボスが立っていない）";
            var got = ce.CutinParts(12);
            return got.Text == "1P C4(Quick)" ? null : "名前: " + got.Text;
        });
        yield return ("否定: 被弾窓の頭より前の発動を「点が出している」と読む誤った実装", () =>
        {
            var ce = Sample();
            var e = ce.CutinCard(-3);
            if (e is null || e.Value.Index >= 0) return "合成が間違っている（負の起点が無い）";
            bool legacy = e is not null;                       // 誤った実装: tickが負かを調べない
            if (!legacy) return "誤った実装が落ちない";
            if (ce.CutinNamedByPoint(-3)) return "本番の実装も点が出していると言っている";
            // 被弾窓の中の発動ではtrueになる
            return ce.CutinNamedByPoint(12) ? null : "被弾窓の中の起点で立っていない";
        });
    }

    /// <summary>検査用に列を合成する。</summary>
    internal sealed class FakeExt : IExtSource
    {
        private readonly Dictionary<string, double?[]> _cols = new(StringComparer.Ordinal);
        public int TickCount { get; }
        public int PreCount { get; }
        public FakeExt(int tickCount, int preCount) { TickCount = tickCount; PreCount = preCount; }
        public int ExtIndex(int i) => PreCount + i;
        public double?[]? ExtSeries(string name) => _cols.TryGetValue(name, out var v) ? v : null;

        /// <summary>両サイドの自機が通常の状態ですべてのtickでリングが進む列。</summary>
        public static FakeExt Quiet(int tickCount, int preCount)
        {
            var src = new FakeExt(tickCount, preCount);
            for (int side = 1; side <= 2; side++)
                src.With($"p{side}_player_state", _ => (double)AnalysisTables.PlayerStateNormal)
                   .With($"p{side}_hit_list_count", _ => (double)AnalysisTables.HitlistValid);
            return src;
        }

        /// <summary>列を1本足す。<paramref name="f"/>は被弾窓のtick（負なら先頭より前）を受け取る。</summary>
        public FakeExt With(string name, Func<int, double?> f)
        {
            var col = new double?[PreCount + TickCount];
            for (int k = 0; k < col.Length; k++) col[k] = f(k - PreCount);
            _cols[name] = col;
            return this;
        }

        /// <summary>列を1本足す。</summary>
        public FakeExt With(string name, double?[] col) { _cols[name] = col; return this; }
    }

    /// <summary>発動が4つある合成の被弾窓。サイド・レベル・発動のしかたをすべて変えてある。</summary>
    /// <remarks>
    /// tick -3の2P: ゲージが400から200に減る。被弾窓の先頭より前の通常のC3
    /// tick 5の2P: ゲージが減らずに<c>spell_attacks</c>が増える。50万C3
    /// tick 12の1P: ゲージが400から0に減り、<c>boss_attacks</c>も増える。クイックのC4
    /// tick 30の2P: <c>boss_attacks</c>と<c>boss_reversals</c>が増える。ボスリバーサル
    /// C4はボスを送るのでtick 12には1Pのボスアタックも出る。それでも名前が<c>C4&amp;Boss</c>にならないことを調べる。
    /// </remarks>
    private static CardEvents Sample()
    {
        var src = new FakeExt(80, 8)
            .With("p1_gauge", i => i < 12 ? 400.0 : 0.0)
            .With("p1_spell_attacks", _ => 0.0)
            // C4が送ったボス。reversalsは増えない
            .With("p1_boss_attacks", i => i < 12 ? 0.0 : 1.0)
            .With("p1_boss_reversals", _ => 0.0)
            // スペルポイントのしきい値を超えない
            .With("p1_spell_points", _ => 10.0)
            .With("p2_gauge", i => i < -3 ? 400.0 : 200.0)
            .With("p2_spell_attacks", i => i < -3 ? 0.0 : (i < 5 ? 1.0 : 2.0))
            .With("p2_boss_attacks", i => i < 30 ? 3.0 : 4.0)
            .With("p2_boss_reversals", i => i < 30 ? 1.0 : 2.0)
            .With("p2_spell_points", i => i < 30 ? 299000.0 : 301000.0);
        return Of(src);
    }

    /// <summary>スペルポイントが50万を超えてC3とボスリバーサルが同時に出る合成の被弾窓。ボスのサイドは<paramref name="bossSide"/>。</summary>
    private static CardEvents MergeSample(int bossSide)
    {
        int other = 3 - bossSide;
        var src = new FakeExt(40, 0)
            // 1Pの50万C3
            .With("p1_gauge", _ => 250.0)
            .With("p1_spell_attacks", i => i < 5 ? 0.0 : 1.0)
            .With($"p{bossSide}_boss_attacks", i => i < 5 ? 0.0 : 1.0)
            .With($"p{bossSide}_boss_reversals", i => i < 5 ? 0.0 : 1.0)
            .With($"p{bossSide}_spell_points", i => i < 5 ? 499000.0 : 501000.0)
            .With($"p{other}_boss_attacks", _ => 0.0);
        return Of(src);
    }
}
