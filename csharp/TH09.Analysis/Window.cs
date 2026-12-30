using System.Collections;
using TH09.Layer0;

namespace TH09.Analysis;

/// <summary>1つの被弾窓の記録。被弾の前後の全tickについて盤面とゲームの値を返す。</summary>
/// <remarks>
/// <see cref="Main"/>は型を直した値、<see cref="Cols"/>は座標リングのビット列のまま。座標などのfloatは<see cref="Float"/>で読む。
/// </remarks>
public sealed class Window
{
    public WindowMeta Meta { get; }
    /// <summary>座標リングの列（列名 → tickごとのビット列）。</summary>
    public WindowColumns Cols { get; }
    /// <summary>被弾窓と同じ範囲の主リングの列。</summary>
    public MainColumns Main { get; }
    /// <summary>被弾窓の頭より前の主リングの列。座標リングは被弾窓の中しか記録しないので盤面は前にさかのぼれない。</summary>
    public MainColumns Pre { get; }

    public int TickCount => Meta.TickCount;

    /// <summary>被弾窓に対応する主リングの記録がないか。ラウンドやゲージなどが分からないので画面に出せない。</summary>
    public bool MainMissing => Main.Count == 0;

    private Dictionary<int, Dictionary<string, List<int>>>? _slotCache;
    private readonly Dictionary<string, double?[]?> _extCache = new(StringComparer.Ordinal);

    public Window(WindowMeta meta, WindowColumns cols, MainColumns main, MainColumns pre)
    {
        Meta = meta; Cols = cols; Main = main; Pre = pre;
    }

    /// <summary>Layer 0から読んだ列で作る（<see cref="HitWindowReader.Open"/>用）。</summary>
    public Window(WindowMeta meta, TickColumns cols, MainColumns main, MainColumns pre)
        : this(meta, WindowColumns.Of(cols), main, pre) { }

    /// <summary>この被弾窓を記録するきっかけになったイベント（被弾と詰みクイック）。</summary>
    /// <remarks>
    /// 1回の被弾が2件になることがある。ライフの変化（<c>life_raw</c>）とゲームの被弾の処理（<c>hit_kind</c>）の両方をきっかけにしているため。被弾の回数を数えるときは1件にまとめる。
    /// </remarks>
    public List<WindowEvent> Events()
    {
        var outList = new List<WindowEvent>();
        foreach (var e in Meta.Hits)
        {
            int raw = (int)(e.Seq - Meta.FirstSeq);
            // `hit_kind`は被弾の次のtickのレコードに入るので盤面を見る位置だけ1つ前にする
            int i = e.Trigger == TriggerHitKind ? Math.Max(0, raw - 1) : raw;
            if (raw >= 0 && i < TickCount)
                outList.Add(new WindowEvent(i, raw, e.Side, e.Trigger));
        }
        return outList;
    }

    /// <summary>ゲームの被弾の処理が書いた値をきっかけにしたイベントの種別。</summary>
    public const string TriggerHitKind = "hit_kind";

    /// <summary>被弾ではないイベントの種別（詰みクイック）。</summary>
    public static readonly string[] NonHitTriggers = ["quick"];

    /// <summary>この被弾窓を代表するイベントの<see cref="Events"/>での番号。イベントがなければ<c>null</c>。</summary>
    /// <remarks>
    /// 被弾を優先し、なければ先頭を選ぶ。先頭が詰みクイックでも近くの被弾と合わせて1つの被弾窓になっていることがあるため。
    /// <paramref name="side"/>の側にイベントがなければ両側から選ぶ。
    /// </remarks>
    public int? PrimaryEventIndex(int? side = null)
    {
        var ev = Events();
        if (ev.Count == 0) return null;
        var idx = ev.Select((x, k) => (x, k)).Where(t => side is null || t.x.Side == side.Value)
                    .Select(t => t.k).ToList();
        if (idx.Count == 0) idx = Enumerable.Range(0, ev.Count).ToList();
        var real = idx.Where(k => !NonHitTriggers.Contains(ev[k].Trigger, StringComparer.Ordinal)).ToList();
        return (real.Count > 0 ? real : idx)[0];
    }

    /// <summary>座標リングの1つの値のビット列。列がないときと範囲外のときは<c>null</c>。</summary>
    public uint? Raw(string? name, int i)
    {
        if (name is null || !Cols.Has(name)) return null;
        var col = Cols[name];
        return (uint)i < (uint)col.Length ? col[i] : null;
    }

    /// <summary>座標リングの1つの値をfloatとして読む。</summary>
    public double? Float(string? name, int i)
    {
        var v = Raw(name, i);
        return v is null ? null : CoordRing.UnpackF32(v.Value);
    }

    /// <summary>主リングの1つの値。列がないとき・範囲外のとき・欠測のときは<c>null</c>。</summary>
    public double? MainAt(string name, int i)
    {
        if (!Main.Has(name)) return null;
        var col = Main[name];
        if ((uint)i >= (uint)col.Length) return null;
        return col[i].IsMissing ? null : col[i].AsDouble;
    }

    /// <summary>主リングの列をtickごとの値にする。欠測のtickは<c>null</c>。</summary>
    /// <remarks>列がなければ配列ではなく<c>null</c>を返す。「記録していない」と「全部のtickで読めなかった」を区別するため。</remarks>
    public double?[]? Series(string name)
    {
        if (!Main.Has(name)) return null;
        var col = Main[name];
        var outv = new double?[TickCount];
        for (int i = 0; i < outv.Length; i++)
            outv[i] = i < col.Length && !col[i].IsMissing ? col[i].AsDouble : null;
        return outv;
    }


    /// <summary>被弾窓の頭より前に記録があるtick数。ラウンドの頭に近い被弾窓では<see cref="AnalysisTables.PreMaxTicks"/>より少ない。</summary>
    public int PreCount => Pre.TickCount;

    /// <summary>被弾窓の位置（負なら頭より前）を<see cref="ExtSeries"/>の添字に直す。</summary>
    public int ExtIndex(int i) => PreCount + i;

    /// <summary>被弾窓の前と中をつないだ主リングの列。長さは<see cref="PreCount"/> + <see cref="TickCount"/>。列がなければ<c>null</c>。</summary>
    /// <remarks>
    /// 弾消しリング・吸霊の向き・自機の移動方向は被弾窓の前から1フレームずつ計算しないと求められない。
    /// 添字は<see cref="ExtIndex"/>で求める。前の記録が足りないtickは<c>null</c>。
    /// </remarks>
    public double?[]? ExtSeries(string name)
    {
        if (_extCache.TryGetValue(name, out var got)) return got;
        if (!Main.Has(name)) { _extCache[name] = null; return null; }
        int pn = PreCount;
        var outv = new double?[pn + TickCount];
        if (pn > 0 && Pre.Has(name))
        {
            var pre = Pre[name];
            // 前の記録は被弾窓に近い側にそろえる。足りない頭のtickは`null`のまま残る
            int from = Math.Max(0, pre.Length - pn);
            for (int k = from; k < pre.Length; k++)
                outv[pn - (pre.Length - k)] = pre[k].IsMissing ? null : pre[k].AsDouble;
        }
        var body = Main[name];
        for (int k = 0; k < TickCount; k++)
            outv[pn + k] = k < body.Length && !body[k].IsMissing ? body[k].AsDouble : null;
        _extCache[name] = outv;
        return outv;
    }

    /// <summary><see cref="ExtSeries"/>の1つの値。<paramref name="i"/>は被弾窓の位置（負なら頭より前）。範囲外なら<c>null</c>。</summary>
    public double? ExtAt(string name, int i)
    {
        var col = ExtSeries(name);
        if (col is null) return null;
        int x = ExtIndex(i);
        return (uint)x < (uint)col.Length ? col[x] : null;
    }

    /// <summary>座標リングの<c>flags</c>。列がなければ<c>null</c>。主リングの<c>flags</c>とはビットの意味が違う。</summary>
    /// <remarks>列がないときに0を返してはいけない。0は「そのtickにどの部分も記録できなかった」という意味になり、敵がすべて青妖精の大きさと判定される。</remarks>
    public uint? CoordFlags(int i) => Raw(AnalysisTables.CoordFlagsColumn, i);

    /// <summary>座標リングの<c>flags</c>を記録した被弾窓か（v8から）。</summary>
    /// <remarks>値が0かでは判定しない。記録した被弾窓でも読めなかったtickは0になる。</remarks>
    public bool HasCoordFlags() => Cols.Has(AnalysisTables.CoordFlagsColumn);

    /// <summary><paramref name="side"/>のサイドの枠番号。鍵は<c>bullet</c> / <c>enemy</c> / <c>laser</c>。</summary>
    /// <remarks>枠の種類は列名（弾 = <c>p1_b0_x</c>、敵 = <c>p1_e63_x</c>、レーザー = <c>p1_l10_x</c>）から決める。</remarks>
    public Dictionary<string, List<int>> SlotsOf(int side)
    {
        if (_slotCache is null)
        {
            var cache = new Dictionary<int, Dictionary<string, List<int>>>
            {
                [1] = NewBuckets(),
                [2] = NewBuckets(),
            };
            // 枠が今の表より多ければ読み間違えるので例外にする
            if (Meta.SlotCount > CoordRing.SlotCount)
                throw new InvalidDataException(
                    $"被弾窓のslot_count({Meta.SlotCount}) が枠の表({CoordRing.SlotCount})より多い"
                    + "（座標リングのバージョンが違う被弾窓を、今の表で読もうとしている）");
            for (int slot = 0; slot < Meta.SlotCount; slot++)
            {
                var b = CoordRing.BaseName(slot);
                if (b.Length < 4 || b[0] != 'p') continue;
                int sd = b[1] == '1' ? 1 : 2;
                var key = b[3] switch { 'b' => "bullet", 'e' => "enemy", 'l' => "laser", _ => null };
                if (key is not null) cache[sd][key].Add(slot);
            }
            _slotCache = cache;
        }
        return _slotCache[side];
    }

    private static Dictionary<string, List<int>> NewBuckets() =>
        new(StringComparer.Ordinal) { ["bullet"] = [], ["enemy"] = [], ["laser"] = [] };

    /// <summary><paramref name="i"/>番目のtickに<paramref name="side"/>のサイドにあった弾・敵・レーザー。</summary>
    /// <remarks>
    /// 使われていない枠にも前の座標が残っているので<see cref="CoordRing.SlotIsAlive"/>で除く。消滅演出の弾（<c>state == 5</c>）はもう当たらないので除く。
    /// レーザーは見えていても当たらない時間があるので当たるかを<see cref="LaserInfo.Lethal"/>に入れる。
    /// </remarks>
    public Board BoardAt(int i, int side)
    {
        var board = new Board();
        foreach (var (kind, slots) in SlotsOf(side))
        {
            var list = kind switch
            {
                "bullet" => board.Bullets,
                "enemy" => board.Enemies,
                _ => board.Lasers,
            };
            foreach (var slot in slots)
            {
                var st = Raw(CoordRing.ColState(slot), i);
                if (st is null || !CoordRing.SlotIsAlive(slot, st.Value)) continue;
                if (CoordRing.SlotIsVanishing(slot, st.Value)) continue;
                var item = new BoardItem
                {
                    Slot = slot,
                    X = Float(CoordRing.ColX(slot), i),
                    Y = Float(CoordRing.ColY(slot), i),
                    Kind = Raw(CoordRing.ColKind(slot), i),
                    State = st.Value,
                };
                if (kind == "laser") item.Laser = LaserOf(slot, i);
                else if (kind == "enemy")
                {
                    item.EnemyClass = CoordRing.EnemyClass(item.Kind ?? 0);
                    if (item.Kind is uint k)
                    {
                        item.KindIndex = EnemySize.KindIndex(k, CoordFlags(i));
                        item.FairyLead = EnemySize.FairyLead(k);
                    }
                }
                list.Add(item);
            }
        }
        return board;
    }

    /// <summary>レーザー1本の形とそのtickに当たるか。</summary>
    public LaserInfo LaserOf(int slot, int i)
    {
        uint? Get(int which) => Raw(CoordRing.LaserCol(slot, which), i);
        var timer = Get(4); var gate0 = Get(5); var gate2 = Get(6); var phase = Get(7);
        bool lethal = timer is not null && gate0 is not null && gate2 is not null && phase is not null
                      && CoordRing.LaserIsLethal(phase.Value, timer.Value, gate0.Value, gate2.Value);
        return new LaserInfo(
            Float(CoordRing.LaserCol(slot, 0), i),
            Float(CoordRing.LaserCol(slot, 1), i),
            Float(CoordRing.LaserCol(slot, 2), i),
            Float(CoordRing.LaserCol(slot, 3), i),
            timer,
            phase is null ? null : CoordRing.LaserPhase(phase.Value),
            lethal);
    }
}

/// <summary>被弾窓のきっかけになった1つのイベント。</summary>
/// <param name="Index">盤面を見る位置（被弾窓の頭からのtick）。</param>
/// <param name="Raw">記録に値が入っている位置。<c>hit_kind</c>では<paramref name="Index"/>の次のtick。</param>
/// <param name="Side">被弾した側か詰みクイックを撃った側（1 / 2）。</param>
/// <param name="Trigger">種別。<c>life_raw</c> / <c>hit_kind</c> / <c>quick</c>のどれか。</param>
public readonly record struct WindowEvent(int Index, int Raw, int Side, string Trigger);

/// <summary>1tickの1サイドの盤面。</summary>
public sealed class Board
{
    public List<BoardItem> Bullets { get; } = [];
    public List<BoardItem> Enemies { get; } = [];
    public List<BoardItem> Lasers { get; } = [];
    public int Count => Bullets.Count + Enemies.Count + Lasers.Count;
}

/// <summary>盤面の弾・敵・レーザーのどれか1つ。</summary>
public sealed class BoardItem
{
    public required int Slot { get; init; }
    public required double? X { get; init; }
    public required double? Y { get; init; }
    public required uint? Kind { get; init; }
    public required uint State { get; init; }
    /// <summary>敵の種類（<c>fairy</c> / <c>ghost</c> / <c>lily</c> / <c>boss</c> / <c>c2c3</c> / <c>other</c>）。敵でなければ<c>null</c>。</summary>
    public string? EnemyClass { get; set; }
    /// <summary>敵の種別インデックス（<see cref="EnemySize.KindIndex(uint, uint?)"/>）。妖精では種類の番号になる。敵でないか読めなければ<c>null</c>。</summary>
    public int? KindIndex { get; set; }
    /// <summary>妖精の列の先頭の印が付いているかどうか（<see cref="EnemySize.FairyLead(uint)"/>）。敵でないか読めなければ<c>null</c>。</summary>
    public bool? FairyLead { get; set; }
    /// <summary>レーザーの形。レーザーでなければ<c>null</c>。</summary>
    public LaserInfo? Laser { get; set; }
}

/// <summary>レーザーの形。始点（<see cref="BoardItem"/>の<c>X</c> / <c>Y</c>）から<c>Angle</c>の向きに伸びる。</summary>
/// <param name="Angle">角度（ラジアン）。</param>
/// <param name="Tail">始点から尾までの距離。</param>
/// <param name="Head">始点から頭までの距離。</param>
/// <param name="Width">幅。当たり判定の半分の幅は<c>Width * AnalysisTables.LaserHalfFactor</c>。</param>
/// <param name="Timer">レーザーのタイマー（フレーム）。フェーズごとの当たり始めと当たり終わりはこの値で決まる。</param>
/// <param name="Phase">フェーズ（0 / 1 / 2）。</param>
/// <param name="Lethal">当たり判定があるか。必要な値を読めなければ<c>false</c>。</param>
public readonly record struct LaserInfo(double? Angle, double? Tail, double? Head, double? Width,
                                        uint? Timer, uint? Phase, bool Lethal);

/// <summary>被弾窓の座標リングの列。</summary>
/// <remarks>
/// 使い方は<c>TH09.Layer0.TickColumns</c>と同じ。ない列は例外にする。
/// <c>TickColumns</c>はほかのプロジェクトから作れない。<see cref="WindowCut.CutHead"/>が頭を切った列を作れるようにこの型を別に用意している。
/// </remarks>
public sealed class WindowColumns : IEnumerable<KeyValuePair<string, uint[]>>
{
    private readonly Dictionary<string, uint[]> _cols;

    public WindowColumns(Dictionary<string, uint[]> cols) => _cols = cols;

    /// <summary>Layer 0から読んだ列で作る。配列はコピーしない。</summary>
    public static WindowColumns Of(TickColumns cols)
    {
        var map = new Dictionary<string, uint[]>(cols.Count, StringComparer.Ordinal);
        foreach (var kv in cols) map[kv.Key] = kv.Value;
        return new WindowColumns(map);
    }

    public int Count => _cols.Count;

    public IReadOnlyCollection<string> Names => _cols.Keys;

    /// <summary>全部の列の値の数の合計。0なら列を読めていない。</summary>
    public long WordCount
    {
        get { long n = 0; foreach (var kv in _cols) n += kv.Value.LongLength; return n; }
    }

    /// <summary>列。なければ例外にする。</summary>
    public uint[] this[string word] =>
        _cols.TryGetValue(word, out var col) ? col
        : throw new KeyNotFoundException("その被弾窓にその語の列がありません: " + word);

    /// <summary>列があるか。なくてもよい列は先にこれで調べる。</summary>
    public bool Has(string word) => _cols.ContainsKey(word);

    /// <summary>頭の<paramref name="from"/>tickを除いた列。元の列は変えない。<paramref name="from"/>が長さ以上なら空の列になる。</summary>
    public WindowColumns Slice(int from)
    {
        if (from <= 0) return this;
        var map = new Dictionary<string, uint[]>(_cols.Count, StringComparer.Ordinal);
        foreach (var kv in _cols)
        {
            int keep = Math.Max(0, kv.Value.Length - from);
            var buf = new uint[keep];
            if (keep > 0) Array.Copy(kv.Value, from, buf, 0, keep);
            map[kv.Key] = buf;
        }
        return new WindowColumns(map);
    }

    public IEnumerator<KeyValuePair<string, uint[]>> GetEnumerator() => _cols.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
