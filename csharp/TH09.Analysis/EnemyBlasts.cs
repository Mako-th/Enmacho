using System.Globalization;
using System.Runtime.CompilerServices;

namespace TH09.Analysis;

/// <summary>爆風1種類の形。</summary>
/// <remarks>敵を倒してから<c>Wait</c>フレーム待って広がり始める。最初のフレームで1回広がるので画面に出る最小の半径は<c>R0 + Dr</c>になる。</remarks>
/// <param name="Idx">敵の種別インデックス（<c>zEnemy+0x3368</c>）。</param>
/// <param name="R0">作られたときの半径。</param>
/// <param name="Dr">1フレームに増える半径。</param>
/// <param name="Life">寿命（フレーム）。</param>
/// <param name="Wait">敵を倒してから広がり始めるまでのフレーム数。</param>
/// <param name="Frames">広がる回数（<c>Life − 1</c>）。</param>
/// <param name="Reach">最後の半径。</param>
public readonly record struct EnemyBlastShape(
    int Idx, double R0, double Dr, int Life, int Wait, int Frames, double Reach);

/// <summary>爆風の記録の<c>_word</c>列に入っている値。</summary>
/// <param name="Side">0 = 1Pのサイド、1 = 2Pのサイド。ほかの関数の<c>side</c>（1か2）とは違う。</param>
/// <param name="EnemySlot">倒された敵のサイド内の番号（0〜127）。分からなければ<c>null</c>。</param>
/// <param name="Idx">敵の種別インデックス（<c>zEnemy+0x3368</c>）。爆風の大きさと寿命が決まる。</param>
/// <param name="PosOk">記録した中心が敵の<c>+0x2DD4</c>の座標だったか。DLLはゲームが渡した座標がここを指す前提で作ってあり、<c>false</c>ならその前提が崩れている。その場合も爆風が出たことは確かなので記録を捨てない。</param>
public readonly record struct BlastWord(int Side, int? EnemySlot, int Idx, bool PosOk);

/// <summary>爆風が出たtickと位置。</summary>
/// <remarks>調べ方は記録と推定の2つある（<see cref="EnemyBlasts.Origins"/>）。</remarks>
/// <param name="Index">敵を倒したtick。推定では枠が空いたtickで1以上になる。</param>
/// <param name="Slot">倒された敵の座標リングの枠番号。記録に敵の番号がなければ<c>null</c>。</param>
/// <param name="X">爆風の中心。記録ではゲームが渡した座標（<c>zEnemy+0x2DD4</c>）。推定では敵が最後にいた位置（<c>+0x2D74</c>）で、記録の座標と一致するとは限らない。</param>
/// <param name="Y">爆風の中心。</param>
/// <param name="Idx">敵の種別インデックス（<c>zEnemy+0x3368</c>）。</param>
/// <param name="Kind">倒された敵の<c>zEnemy+0x3380</c>。敵の<c>kind</c>列と違ってbit16〜23に別の値は入っていない。推定では<c>null</c>。</param>
/// <param name="PosOk"><see cref="BlastWord"/>の<c>PosOk</c>。推定では<c>null</c>。</param>
public readonly record struct EnemyBlastOrigin(
    int Index, int? Slot, double X, double Y, int Idx, uint? Kind, bool? PosOk);

/// <summary>あるtickに広がっている爆風1個。</summary>
/// <param name="Slot">倒された敵の座標リングの枠番号。分からなければ<c>null</c>。</param>
/// <param name="X">中心。爆風は動かない。</param>
/// <param name="Y">中心。</param>
/// <param name="R">このtickの半径。</param>
/// <param name="Idx">敵の種別インデックス。</param>
/// <param name="Frame">敵を倒したtickを1として数えたフレーム数。待っている間も数えるので広がり始めは<c>Wait + 1</c>。</param>
/// <param name="Frames">広がる回数。待っている間を含まないので<paramref name="Frame"/>との比は進み具合にならない。</param>
/// <param name="Reach">最後の半径。</param>
public readonly record struct EnemyBlast(
    int? Slot, double X, double Y, double R, int Idx, int Frame, int Frames, double Reach);

/// <summary>敵を倒したときに広がる爆風の位置と半径をtickごとに計算する。</summary>
/// <remarks>
/// 爆風が出たtickの調べ方は2つある（<see cref="Origins"/>）。
/// 1. 記録: 座標リングv8からはゲームが実際に作った爆風が記録されている。幽霊・ボス・C2/C3の爆風も入る
/// 2. 推定: 記録のない被弾窓では妖精の枠が使用中から空きに変わったtickに爆風が出たとみなす
/// ゲームが爆風を作るのは<c>0x004104AF</c>が<c>0x0041D110</c>を呼ぶときだけで、敵を倒したとき以外は出ない。リリーホワイトを倒しても出ない（<c>0x004102DE</c>がbit13を調べて<c>0x00410348</c>の<c>ret</c>で抜ける）。
/// 画面では弾消しリング（<see cref="ClearRings"/>）と描き分ける。どちらも円だがカードアタックのリング（種別1）はどの弾も消し、爆風（種別2）は白弾（<c>sprite == 0</c>）だけを消す（<c>0x0041E095</c>）。
/// </remarks>
public static partial class EnemyBlasts
{

    private static readonly double FieldX0 = BoardGeometry.FieldX0, FieldX1 = BoardGeometry.FieldX1;
    private static readonly double FieldY0 = BoardGeometry.FieldY0, FieldY1 = BoardGeometry.FieldY1;

    // pN_hit_list_countのbit31（native/th09_tickhook/tickbus.hのTICKBUS_HITLIST_VALID）
    private const long HitlistValid = AnalysisTables.HitlistValid;

    /// <summary>種別インデックスごとの1フレームに増える半径。</summary>
    private static readonly Dictionary<int, double> ScaleByIndex = BuildScale();

    /// <summary>種別インデックスごとの寿命。</summary>
    private static readonly Dictionary<int, int> LifeByIndex = BuildLife();

    // 列の数が違う行はPacked.Mapが例外にする。黙って読み飛ばすとその種別の増分が「表にない種別」の値になっても気づけない
    private static Dictionary<int, double> BuildScale() =>
        Packed.Map(AnalysisTables.EnemyBlastScalePacked, nameof(AnalysisTables.EnemyBlastScalePacked), I, D);

    private static Dictionary<int, int> BuildLife() =>
        Packed.Map(AnalysisTables.EnemyBlastLifePacked, nameof(AnalysisTables.EnemyBlastLifePacked), I, I);

    /// <summary>利用者の言語設定に関係なく同じ書式で数を読む。</summary>
    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    private static int I(string s) => int.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>爆風の記録の列の接尾辞。並びは座標リングのレコードと同じ。</summary>
    private static readonly string[] BlastSuffixes = Packed.Lines(AnalysisTables.BlastSuffixesPacked);

    /// <summary>爆風の記録の枠の名前。1つのtickに作られた爆風を順に入れる場所で、敵や弾の枠番号とは関係ない。</summary>
    private static readonly string[] BlastBases = Packed.Lines(AnalysisTables.BlastBasesPacked);

    // 接尾辞の並びが変わっても別の列を読まないように名前で探す。なければ-1になり、自己検査で気づく
    private static readonly int ColXAt = SuffixAt("_x");
    private static readonly int ColYAt = SuffixAt("_y");
    private static readonly int ColKindAt = SuffixAt("_kind");
    private static readonly int ColWordAt = SuffixAt("_word");

    private static int SuffixAt(string suffix) => Array.IndexOf(BlastSuffixes, suffix);

    /// <summary>爆風の記録の列の名前。範囲外の番号は例外にする。</summary>
    /// <param name="index">爆風の記録の枠の番号。</param>
    /// <param name="which"><see cref="BlastSuffixes"/>の添字（<see cref="ColXAt"/>など）。</param>
    public static string BlastCol(int index, int which)
    {
        if ((uint)index >= (uint)BlastBases.Length)
            throw new ArgumentException($"{index}は爆風の通番ではありません");
        if ((uint)which >= (uint)BlastSuffixes.Length)
            throw new ArgumentException($"{which}は爆風の列ではありません");
        return BlastBases[index] + BlastSuffixes[which];
    }

    /// <summary>1つのtickに記録できる爆風の数。</summary>
    public static int SlotCount => BlastBases.Length;

    /// <summary>爆風の画面に出す名前。</summary>
    public static string Ja => AnalysisTables.EnemyBlastJa;

    /// <summary>爆風の大きさが分からない被弾窓に出す注記（<see cref="HasKindIndex"/>が<c>false</c>のとき）。</summary>
    public static string NoKindNote => AnalysisTables.EnemyBlastNoKindNote;

    /// <summary>種別インデックスから、1フレームに増える半径を返す。<paramref name="idx"/>が<c>null</c>なら<c>null</c>。</summary>
    /// <remarks>表にない番号は3以上も負もすべて<c>EnemyBlastScaleOther</c>。ゲームも<c>0x00410440</c>で0・1・2以外を同じ値にしている。</remarks>
    public static double? Scale(int? idx)
    {
        if (idx is null) return null;
        return ScaleByIndex.TryGetValue(idx.Value, out var dr) ? dr : AnalysisTables.EnemyBlastScaleOther;
    }

    /// <summary>種別インデックスから爆風の形を返す。<paramref name="idx"/>が<c>null</c>か寿命の表になければ<c>null</c>。</summary>
    /// <remarks>
    /// 大きさも寿命も種別で変わる。種別が分からないときに0とみなすと別の形になる。
    /// ゲームは寿命を<c>idx + 8</c>で計算する（<c>0x0041044C</c>の<c>movsbl</c>と<c>0x00410451</c>の<c>add $0x8</c>）。表には実測で出た0〜3だけを入れてあり、ほかの番号は計算しない。
    /// 妖精以外の敵にも使える。<c>0x00410413</c>が読むのは<c>+0x3368</c>で、敵の分類（<c>+0x3380</c>）が違っても大きさと寿命は同じになる。敵の当たり判定の表（<see cref="EnemySize.HalfByIndex"/>）は妖精にしか使えない。
    /// </remarks>
    public static EnemyBlastShape? Shape(int? idx)
    {
        if (idx is null) return null;
        if (!LifeByIndex.TryGetValue(idx.Value, out var life)) return null;
        double dr = Scale(idx)!.Value;
        int frames = life - 1;
        return new EnemyBlastShape(idx.Value, AnalysisTables.EnemyBlastR0, dr, life,
                                   AnalysisTables.EnemyBlastWait, frames,
                                   AnalysisTables.EnemyBlastR0 + frames * dr);
    }

    /// <summary>敵を倒してから<paramref name="sinceKill"/>フレーム目の半径。まだ広がっていないか、もう消えていれば<c>null</c>。</summary>
    /// <param name="idx">敵の種別インデックス。</param>
    /// <param name="sinceKill">敵を倒したtickを1として数えたフレーム数。広がり始めるまで待つ分はこの関数が引く。</param>
    public static double? Radius(int? idx, int? sinceKill)
    {
        var sh = Shape(idx);
        if (sh is null || sinceKill is null) return null;
        int f = sinceKill.Value - sh.Value.Wait;
        if (f < 1 || f > sh.Value.Frames) return null;
        return sh.Value.R0 + f * sh.Value.Dr;
    }

    /// <summary>この被弾窓で敵の種別インデックスが読めるか。読めなければ爆風の大きさが分からない。</summary>
    /// <remarks>
    /// <c>coord_flags</c>の列があるかで判定する。この列のない古い被弾窓では記録も推定も使えず、爆風を1つも返さない。画面は<see cref="NoKindNote"/>を出す。
    /// </remarks>
    public static bool HasKindIndex(Window w) => w.HasCoordFlags();

    /// <summary>この被弾窓にゲームが作った爆風の記録があるか。</summary>
    /// <remarks>
    /// 爆風の列があってもDLLが爆風のフックを取り付けられなかった記録では値がすべて0になり、爆風が出なかった場合と区別できない。そのため<c>coord_flags</c>の<c>COORD_FLAG_ENEMY_BLAST</c>も調べる。
    /// 一部の列だけを読んだ被弾窓では<c>false</c>になり、推定が使われる。
    /// </remarks>
    public static bool HasRecord(Window w) => ComputeHasRecord(n => Column(w, n));

    /// <summary><see cref="HasRecord"/>の本体。被弾窓がなくても検査から呼べる。</summary>
    /// <param name="column">列の名前から値を返す。列がなければ空の配列ではなく<c>null</c>を返す。</param>
    public static bool ComputeHasRecord(Func<string, uint[]?> column)
    {
        if (column(BlastCol(0, ColWordAt)) is null) return false;
        var flags = column(AnalysisTables.CoordFlagsColumn);
        if (flags is null || flags.Length == 0) return false;
        foreach (var v in flags)
            if ((v & AnalysisTables.CoordFlagEnemyBlast) != 0) return true;
        return false;
    }

    /// <summary>爆風の記録の<c>_word</c>列の値を分ける。爆風の入っていない枠なら<c>null</c>。</summary>
    /// <remarks>
    /// ビットの割り当ては<c>tickbus.h</c>の<c>COORDBUS_BLAST_*</c>と同じ。
    /// bit0: 爆風が入っている
    /// bit1: サイド（0 = 1P、1 = 2P）。記録の枠は両サイドで共有しているので枠の番号からは分からない
    /// bit2: 中心が<c>zEnemy+0x2DD4</c>と一致した
    /// bit8〜15: 倒された敵のサイド内の番号 + 1。0 = 分からない
    /// bit16〜23: 敵の種別インデックス
    /// </remarks>
    public static BlastWord? WordParts(uint? word)
    {
        if (word is null) return null;
        uint v = word.Value;
        if ((v & AnalysisTables.CoordBlastPresent) == 0) return null;
        uint enemy = (v >> AnalysisTables.CoordBlastEnemyShift) & AnalysisTables.CoordBlastEnemyMask;
        return new BlastWord(
            (int)((v >> AnalysisTables.CoordBlastSideShift) & AnalysisTables.CoordBlastSideMask),
            enemy == 0 ? null : (int)enemy - AnalysisTables.CoordBlastEnemyBias,
            (int)((v >> AnalysisTables.CoordBlastIdxShift) & AnalysisTables.CoordBlastIdxMask),
            (v & AnalysisTables.CoordBlastPosOk) != 0);
    }

    /// <summary>記録から爆風を読む。</summary>
    /// <remarks>
    /// ゲームが<c>0x0041D110</c>を呼んだときだけ記録されるので敵の分類や位置で絞らない。被弾窓の先頭のtickに出た爆風も分かる。
    /// 種別インデックスはDLLが敵を倒した瞬間に読んで<c>_word</c>に入れた値を使う。敵の<c>kind</c>列に入れた値ではないので<c>coord_flags</c>の確認は要らない。
    /// </remarks>
    public static List<EnemyBlastOrigin> ComputeOriginsRecorded(
        int tickCount, int side, Func<string, uint[]?> column)
    {
        var outList = new List<EnemyBlastOrigin>();
        for (int k = 0; k < SlotCount; k++)
        {
            var words = column(BlastCol(k, ColWordAt));
            if (words is null || words.Length == 0) continue;
            var xs = column(BlastCol(k, ColXAt));
            var ys = column(BlastCol(k, ColYAt));
            var kinds = column(BlastCol(k, ColKindAt));
            int end = Math.Min(tickCount, words.Length);
            for (int i = 0; i < end; i++)
            {
                var parts = WordParts(words[i]);
                // 記録のサイドは0か1、sideは1か2
                if (parts is null || parts.Value.Side + 1 != side) continue;
                var x = Bits(xs, i);
                var y = Bits(ys, i);
                if (x is null || y is null) continue;
                // サイド内の番号を座標リングの枠番号にする
                int? slot = parts.Value.EnemySlot is int e
                    ? e + (side == 1 ? AnalysisTables.CoordBaseP1Enemy : AnalysisTables.CoordBaseP2Enemy)
                    : null;
                outList.Add(new EnemyBlastOrigin(i, slot, x.Value, y.Value, parts.Value.Idx,
                                                 Cell(kinds, i), parts.Value.PosOk));
            }
        }
        return outList;
    }

    /// <summary><paramref name="side"/>のサイドに出た爆風。</summary>
    /// <remarks>
    /// 記録があれば記録を読み、なければ妖精の枠の変化から推定する。推定では次のすべてに当てはまるものだけを返す。
    /// 1. 枠が空く直前の敵が妖精だった
    /// 2. 最後の位置が盤の中だった。外に出て消えただけの敵を除くため
    /// 3. 種別インデックスが読める
    /// 推定では空いた枠に同じtickのうちに別の敵が入ると倒したことに気づけない。<see cref="SlotSegments"/>なら枠の中身が入れ替わったことは分かるが倒した証拠にはならない。出ていない爆風を描くより、描き漏らすほうを選んでいる。
    /// </remarks>
    public static IReadOnlyList<EnemyBlastOrigin> Origins(Window w, int side)
    {
        var cache = CacheOf(w);
        lock (cache)
        {
            if (cache.Origins.TryGetValue(side, out var got)) return got;
            var made = ComputeOriginsFor(w.TickCount, side, w.SlotsOf(side)["enemy"],
                                         n => Column(w, n));
            cache.Origins[side] = made;
            return made;
        }
    }

    /// <summary><see cref="Origins"/>の本体。被弾窓がなくても検査から呼べる。並びは<c>Index</c>、<c>Slot</c>の順。</summary>
    /// <param name="tickCount">被弾窓の長さ。</param>
    /// <param name="side">サイド（1か2）。</param>
    /// <param name="enemySlots">敵の枠番号。推定だけで使う。</param>
    /// <param name="column">列の名前から値を返す。列がなければ<c>null</c>。</param>
    public static List<EnemyBlastOrigin> ComputeOriginsFor(
        int tickCount, int side, IReadOnlyList<int> enemySlots, Func<string, uint[]?> column)
    {
        var made = new List<EnemyBlastOrigin>();
        if (ComputeHasRecord(column))
            made.AddRange(ComputeOriginsRecorded(tickCount, side, column));
        else
        {
            var flags = column(AnalysisTables.CoordFlagsColumn);
            foreach (var slot in enemySlots)
                made.AddRange(ComputeOrigins(slot, tickCount,
                                             column(CoordRing.ColState(slot)),
                                             column(CoordRing.ColKind(slot)),
                                             column(CoordRing.ColX(slot)),
                                             column(CoordRing.ColY(slot)),
                                             flags));
        }
        return made.OrderBy(e => e.Index).ThenBy(e => e.Slot ?? -1).ToList();
    }

    /// <summary>敵の枠1つについて、爆風が出たtickを推定する。条件は<see cref="Origins"/>を参照。</summary>
    /// <remarks>
    /// <paramref name="coordFlags"/>が<c>null</c>なら種別インデックスが読めないので1つも返さない。
    /// 被弾窓がなくても検査から呼べるように列を受け取る。
    /// </remarks>
    public static List<EnemyBlastOrigin> ComputeOrigins(
        int slot, int tickCount, uint[]? state, uint[]? kind, uint[]? xs, uint[]? ys, uint[]? coordFlags)
    {
        var outList = new List<EnemyBlastOrigin>();
        if (state is null || state.Length == 0) return outList;
        int end = Math.Min(tickCount, state.Length);
        for (int i = 1; i < end; i++)
        {
            if (!CoordRing.SlotIsAlive(slot, state[i - 1])) continue;
            if (CoordRing.SlotIsAlive(slot, state[i])) continue;

            var kd = Cell(kind, i - 1);
            if (kd is null) continue;
            // kindのbit16〜23には種別インデックスが入っているのでゲームが書いた部分だけで分類する。リリーホワイトは妖精とは別の分類になるのでここで除かれる
            if (!string.Equals(CoordRing.EnemyClass(EnemySize.CatWord(kd.Value)),
                               AnalysisTables.EnemyClassFairy, StringComparison.Ordinal)) continue;

            var x = Bits(xs, i - 1);
            var y = Bits(ys, i - 1);
            if (x is null || y is null) continue;
            // NaNはどの比較もfalseになるので除かれる
            if (!(FieldX0 <= x.Value && x.Value <= FieldX1)) continue;
            if (!(FieldY0 <= y.Value && y.Value <= FieldY1)) continue;

            var idx = EnemySize.KindIndex(kd.Value, Cell(coordFlags, i - 1));
            if (idx is null) continue;      // 種別インデックスが読めない。0とみなすと別の大きさになる
            outList.Add(new EnemyBlastOrigin(i, slot, x.Value, y.Value, idx.Value, null, null));
        }
        return outList;
    }

    /// <summary>tick <paramref name="i"/>に<paramref name="side"/>のサイドで広がっている爆風。中心は動かず、半径だけが変わる。</summary>
    public static List<EnemyBlast> At(Window w, int i, int side)
    {
        if (i < 0 || i >= w.TickCount) return [];
        return ComputeAt(Origins(w, side), AdvanceCounts(w, side), i);
    }

    /// <summary><see cref="At"/>の本体。</summary>
    /// <param name="origins">爆風が出たtick。</param>
    /// <param name="counts">進んだフレーム数の累計（<see cref="Accumulate"/>）。爆風ごとに数え直さず、引き算で求める。</param>
    /// <param name="i">調べるtick。</param>
    public static List<EnemyBlast> ComputeAt(
        IReadOnlyList<EnemyBlastOrigin> origins, int[] counts, int i)
    {
        var outList = new List<EnemyBlast>();
        foreach (var e in origins)
        {
            if (e.Index > i) continue;
            var sh = Shape(e.Idx);
            if (sh is null) continue;
            int frame = counts[i + 1] - counts[e.Index];
            var r = Radius(e.Idx, frame);
            if (r is null) continue;        // まだ広がっていないか、もう消えた
            outList.Add(new EnemyBlast(e.Slot, e.X, e.Y, r.Value, e.Idx, frame,
                                       sh.Value.Frames, sh.Value.Reach));
        }
        return outList;
    }

    /// <summary>tickごとにこのサイドの爆風と弾消しリングが1フレーム進んだか。列がなければ例外にする。</summary>
    /// <remarks>
    /// <c>pN_hit_list_count</c>のbit31で判定する。リングと爆風の更新は<c>0x0041E9A5</c>の<c>call 0x41c8e0</c>だけで、DLLは同じ関数の<c>0x0041EAE0</c>でbit31を立てる。間に<c>ret</c>も<c>jmp</c>もない。
    /// カットインの間は進まない。値が読めていないtickは進んだとみなす。
    /// bit31も盤面の座標も同じ時点で記録するのでtickをずらさない。実測でもずらさないのが最も合う。
    /// 爆風は被弾窓の中で出たものだけを扱うので返すのは被弾窓の中のtickだけ。弾消しリングは先頭より前も要るので<see cref="ExtReads.AdvanceFlags"/>を使う。
    /// </remarks>
    public static bool[] AdvanceFlags(Window w, int side)
    {
        var name = "p" + side.ToString(CultureInfo.InvariantCulture) + "_hit_list_count";
        return ComputeAdvance(w.TickCount, w.Main[name]);
    }

    /// <summary><see cref="AdvanceFlags"/>の本体。</summary>
    public static bool[] ComputeAdvance(int tickCount, TickValue[] col)
    {
        var outv = new bool[tickCount];
        for (int i = 0; i < outv.Length; i++)
            outv[i] = ExtReads.Advanced(i >= col.Length || col[i].IsMissing ? null : col[i].AsLong);
        return outv;
    }

    /// <summary><see cref="AdvanceFlags"/>が<c>true</c>の数の累計。長さは<c>TickCount + 1</c>。</summary>
    /// <remarks>
    /// 盤面はtickごとに描くので被弾窓ごと・サイドごとに1回だけ数えて残す。
    /// <see cref="ConditionalWeakTable{TKey,TValue}"/>に入れるのは残した結果のために被弾窓がメモリから解放されなくなるのを防ぐため。
    /// </remarks>
    public static int[] AdvanceCounts(Window w, int side)
    {
        var cache = CacheOf(w);
        lock (cache)
        {
            if (cache.Counts.TryGetValue(side, out var got)) return got;
            var made = Accumulate(AdvanceFlags(w, side));
            cache.Counts[side] = made;
            return made;
        }
    }

    /// <summary>累計を作る。<c>out[k]</c>は先頭から<c>k</c>個までの<c>true</c>の数。</summary>
    public static int[] Accumulate(bool[] adv)
    {
        var outv = new int[adv.Length + 1];
        for (int i = 0; i < adv.Length; i++) outv[i + 1] = outv[i] + (adv[i] ? 1 : 0);
        return outv;
    }

    private sealed class Cache
    {
        public readonly Dictionary<int, IReadOnlyList<EnemyBlastOrigin>> Origins = new();
        public readonly Dictionary<int, int[]> Counts = new();
    }

    private static readonly ConditionalWeakTable<Window, Cache> Caches = new();

    private static Cache CacheOf(Window w) => Caches.GetValue(w, static _ => new Cache());

    private static uint[]? Column(Window w, string name) => w.Cols.Has(name) ? w.Cols[name] : null;

    /// <summary>列の生の値。列がないか範囲外なら<c>null</c>。</summary>
    /// <remarks><c>coord_flags</c>がないときに0を返すと<see cref="EnemySize.KindIndex(uint, uint?)"/>が「記録にない」と「種別0」を区別できなくなる。</remarks>
    private static uint? Cell(uint[]? col, int i) => col is not null && (uint)i < (uint)col.Length ? col[i] : null;

    private static double? Bits(uint[]? col, int i)
    {
        var v = Cell(col, i);
        return v is null ? null : CoordRing.UnpackF32(v.Value);
    }
}
