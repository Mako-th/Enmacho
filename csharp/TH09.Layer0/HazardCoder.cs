using static TH09.Layer0.Floats;

namespace TH09.Layer0;

/// <summary>危険物のリストに載る可能性がある物。<c>Class</c>と<c>Slot</c>のほかは列の番号。列がなければ-1。</summary>
/// <param name="Class">
/// 0 = 敵
/// 1 = 弾
/// 2 = レーザー
/// 3 = Ex
/// </param>
/// <param name="Slot">枠の番号。</param>
/// <param name="Kind">種類の列。Exではゲームの更新関数のアドレスが入っている。</param>
/// <param name="Phase">弾では状態の列（下位3bitが1なら飛行）。レーザーでは段階の列（0 = 太くなる途中、1 = 太さが一定、2 = 細くなる途中）。</param>
/// <param name="Gate2">レーザーの段階2で判定が続くtick数の列。この間に太さが0まで減る。</param>
internal readonly record struct Thing(int Class, int Slot, int X, int Y, int Kind, int Angle = -1, int Tail = -1, int Head = -1, int Width = -1, int Side = -1, int Phase = -1, int Timer = -1, int Gate2 = -1);

/// <summary>1サイド分の危険物のリストと元になる物。</summary>
/// <param name="columns">リストの番号ごとに8本の列（x・y・軸のx・軸のy・幅の半分・高さの半分・半径・角度）。</param>
/// <param name="ghosts">消えた敵（0）と弾（1）。消えたtickと消えずに進んだ場合の位置を持つ。倒された敵は消えたtickのリストにも載る。</param>
internal sealed class HazardSide(int[][] columns, Thing[] things, List<(int Tick, int Slot, uint X, uint Y)>[] ghosts)
{
    public readonly int[][] Columns = columns;
    public readonly Thing[] Things = things;
    public readonly List<(int Tick, int Slot, uint X, uint Y)>[] Ghosts = ghosts;
}

/// <summary>危険物のリストを「どの敵・弾・レーザー・Exが載ったか」に置き換えて読み書きする。</summary>
/// <remarks>
/// 危険物のリストはゲームが自機の近くの危険な物を毎tick並べる配列。CPUの弾避けが読む。
/// 載せる順は敵→弾→レーザー→Ex。同じ種類の中は枠の順（<c>0x0040F8E0</c>・<c>0x00412830</c>・<c>0x00440D30</c>）。同じ順に候補を並べれば載ったかどうかを書くだけで済む。座標と大きさは元の物から計算する。
/// ゲームが書き込まないフィールドにはリストの同じ番号の前の値が残る。
/// </remarks>
internal sealed class HazardCoder(uint[][] columns, int ticks)
{
    // Most = ゲームがリストに載せる件数の上限。Parts = 座標（x・y）より後ろのフィールドの数。並びは下のPX〜A
    private const int Most = 128, Parts = 6;
    private const int PX = 0, PY = 1, HX = 2, HY = 3, R = 4, A = 5;
    private enum Shape { Rect, Circle, Laser }

    /// <summary>1つの物が最近リストに載ったかどうかと載ったときの値。</summary>
    private sealed class Track
    {
        // Seen = 最後にいたtick
        // Listed = 最後に載ったtick
        // Before = 最後に載ったtick。Listedより遅く、tickの処理の最後に更新する。Learnが前のtickにも載っていたかを調べるのに使う
        // First = 出たtick
        public int Seen = -9, Listed = -9, Before = -9, First = -1;
        public readonly List<(uint X, uint Y)> Path = [];   // 咲夜の連鎖のExがいた位置の履歴
        public uint[] Now = new uint[Parts];
        public uint LastRadius;
        public Shape Shape;
    }

    /// <summary>同じ種類の物が出たときにリストに載ったかどうかと載ったときの形と大きさ。次に出た物の予測に使う。</summary>
    private sealed class Habit { public bool Listed; public Shape Shape = Shape.Circle; public uint HX, HY, R; public bool Known; }

    /// <summary>このtickのリストに載る可能性がある物1つ。</summary>
    /// <remarks>
    /// Entry = 消えた物の一覧の中の番号
    /// Ghost = このtickに消えた物
    /// Again = 同じ物の2つ目以降の判定
    /// Guess = 載ると予測したか
    /// Context = 載ったかどうかを書くときに使う確率の番号
    /// </remarks>
    private struct Item { public int Thing, Entry, When; public bool Ghost, Again, Guess; public int Context; public uint X, Y, Turn; }

    private readonly BitModels _bits = new(4096), _six = new(64 * 64);
    private readonly Track[] _tracks = new Track[4096];
    private readonly Dictionary<ulong, Habit> _habits = [];
    private readonly List<Item> _items = [];
    // リストの番号ごとの前の値。ゲームが書き込まないフィールドの予測に使う
    private uint[][] _shadow = [];
    // 弾が載る範囲の中心（自機の位置）の見積もり
    private float _boxX, _boxY;
    private bool _boxKnown;

    // _bitsの中の用途ごとの先頭の位置
    private const int SameAt = 0, ListAt = 16, ExactAt = 1200, GuessAt = 1264, PartAt = 1328, ShapeAt = 1600, EmptyAt = 1700;

    private static uint Of(uint[] c, int t) => c.Length == 1 ? c[0] : c[t];
    private static uint Bits32(float v) => BitConverter.SingleToUInt32Bits(v);

    private uint Number<T>(ref T c, int six, uint value) where T : IBlobCoder, allows ref struct
    {
        int length = c.Six(_six, six * 64, ColumnCodec.BitLength(value));
        if (length > 32) throw new InvalidDataException("危険物の数が長すぎます");
        return length < 2 ? (uint)length : 1u << (length - 1) | c.Raw(value & ((1u << (length - 1)) - 1), length - 1);
    }

    private uint Near<T>(ref T c, int six, uint value, uint guess) where T : IBlobCoder, allows ref struct =>
        ColumnCodec.Restore(Number(ref c, six, ColumnCodec.MissOf(value, guess)), guess);

    public void Run<T>(ref T c, HazardSide side, bool writing) where T : IBlobCoder, allows ref struct
    {
        Array.Clear(_tracks);
        _boxKnown = false;
        _shadow = [.. side.Columns.Select(_ => new uint[Parts])];
        var ghostAt = new int[side.Ghosts.Length];
        var rows = new uint[8];
        var chosen = new List<int>();
        bool held = false;
        for (int t = 0; t < ticks; t++)
        {
            Gather(side, t, ghostAt);
            // 自機の処理が行われなかったtickのリストは空になる。作りかけのリストは残り、次のtickの分はその後ろに続く
            bool empty = c.Bit(ref _bits[EmptyAt + (held ? 1 : 0)], writing && IsEmpty(side, 0, t));
            if (empty) { Carry(side, t); held = true; continue; }
            int count = 0;
            List<(int At, int Slot)> odd = [];
            if (writing) count = Match(side, t, chosen, odd);
            // 前のtickが空だったらそのときの候補（_held）も先頭に足した方が合うかを試す
            if (held)
            {
                int alone = odd.Count;
                if (writing && alone > 0)
                {
                    _items.InsertRange(0, _held);
                    Match(side, t, chosen, odd);
                    if (odd.Count >= alone) { _items.RemoveRange(0, _held.Count); alone = 0; Match(side, t, chosen, odd); }
                }
                if (c.Bit(ref _bits[EmptyAt + 2], alone > 0) && !writing) _items.InsertRange(0, _held);
            }
            held = false;
            // リストが予測どおりなら「予測が当たった」という印だけを書く
            bool same = true;
            if (writing)
            {
                int k = 0;
                for (int i = 0; i < _items.Count && same; i++)
                {
                    bool on = k < chosen.Count && chosen[k] == i;
                    if (on) k++;
                    same = on == (_items[i].Guess && k - (on ? 1 : 0) < Most);
                }
            }
            same = c.Bit(ref _bits[SameAt + (_lastSame & 3)], same);
            _lastSame = _lastSame << 1 | (same ? 1 : 0);
            if (same || !writing)
            {
                chosen.Clear();
                if (same) { for (int i = 0; i < _items.Count && chosen.Count < Most; i++) if (_items[i].Guess) chosen.Add(i); }
                else for (int i = 0; i < _items.Count && chosen.Count < Most; i++) if (c.Bit(ref _bits[ListAt + _items[i].Context], false)) chosen.Add(i);
            }
            else
                for (int i = 0, k = 0; i < _items.Count && k < Most; i++)
                {
                    bool on = k < chosen.Count && chosen[k] == i;
                    if (on) k++;
                    c.Bit(ref _bits[ListAt + _items[i].Context], on);
                }

            // 元になった物が見つからない危険物はリストの番号と値をそのまま書く
            uint extra = Number(ref c, 0, (uint)odd.Count);
            if (extra > side.Columns.Length) throw new InvalidDataException("危険物が枠より多くあります");
            if (!writing) { odd = [.. Enumerable.Repeat((0, 0), (int)extra)]; count = chosen.Count + (int)extra; }
            if (count > side.Columns.Length) throw new InvalidDataException("危険物が枠より多くあります");
            for (int i = 0, last = -1; i < extra; i++)
            {
                last += 1 + (int)Number(ref c, 1, (uint)(odd[i].At - last - 1));
                odd[i] = (last, 0);
                if (last >= count) throw new InvalidDataException("危険物の番号が範囲外です");
            }
            for (int i = 0, a = 0, b = 0; i < count; i++)
            {
                bool isOdd = a < odd.Count && odd[a].At == i;
                if (writing) for (int p = 0; p < 8; p++) rows[p] = Of(columns[side.Columns[i][p]], t);
                if (isOdd) { a++; Odd(ref c, rows, i); }
                else Listed(ref c, side, _items[chosen[b++]], rows, i, t);
                if (!writing) for (int p = 0; p < 8; p++) columns[side.Columns[i][p]][t] = rows[p];
            }
            Learn(side, t);
        }
    }
    // リストが空だったtickの候補。次のtickのリストに載ることがある
    private readonly List<Item> _held = [];

    private bool IsEmpty(HazardSide side, int slot, int t)
    {
        foreach (int p in side.Columns[slot]) if (Of(columns[p], t) != 0) return false;
        return true;
    }

    // リストが空のtickの処理。候補と載っていた物の記録を次のtickへ持ち越す
    private void Carry(HazardSide side, int t)
    {
        _held.Clear();
        _held.AddRange(_items);
        foreach (var q in _items)
        {
            var track = TrackOf(side.Things[q.Thing]);
            if (track.Seen == t - 1) track.Seen = t;
            if (track.Listed == t - 1) track.Listed = t;
            if (track.Before == t - 1) track.Before = t;
        }
    }

    // 書き込み専用。リストの1件ずつについて元になった候補を前から順に探す。見つからないものはoddに入れる
    private int Match(HazardSide side, int t, List<int> chosen, List<(int At, int Slot)> odd)
    {
        chosen.Clear();
        odd.Clear();
        int count = 0;
        for (int from = 0; count < side.Columns.Length; count++)
        {
            uint x = columns[side.Columns[count][0]][t], y = columns[side.Columns[count][1]][t];
            if (IsEmpty(side, count, t)) break;
            uint turn = Of(columns[side.Columns[count][7]], t);
            int found = -1;
            bool approx = false;
            for (int i = from; i < _items.Count; i++)
            {
                var q = _items[i];
                if (q.X == x && q.Y == y && (q.Turn == 0 || q.Turn == turn)) { if (found < 0 || approx || q.Guess && !_items[found].Guess && !Twin(side, count, x, y, t)) (found, approx) = (i, false); if (q.Guess) break; }
                else if (found < 0 && (q.Ghost || side.Things[q.Thing].Class == 3) && q.Guess && Math.Abs(Float(q.X) - Float(x)) < 6 && Math.Abs(Float(q.Y) - Float(y)) < 6) (found, approx) = (i, true);
            }
            if (found < 0) odd.Add((count, count)); else { chosen.Add(found); from = found + 1; }
        }
        return count;
    }

    // 書き込み専用。同じ位置の物がこの後にもう1つ載っているか
    private bool Twin(HazardSide side, int from, uint x, uint y, int t)
    {
        for (int i = from + 1; i < side.Columns.Length; i++) if (Of(columns[side.Columns[i][0]], t) == x && Of(columns[side.Columns[i][1]], t) == y) return true;
        return false;
    }

    // 最近のtickでリストが予測どおりだったか（1tick = 1ビット）
    private int _lastSame = 3;

    // ------------------------------------------------------------------ リストに載る可能性がある物

    private Track TrackOf(in Thing z) => _tracks[z.Class << 10 | z.Slot] ??= new Track();

    private Habit HabitOf(in Thing z, uint kind)
    {
        // 弾は色を除いた絵の番号（kindの下位16bit）だけで分ける
        ulong key = (ulong)z.Class << 32 | (z.Class == 1 ? kind & 0xFFFF : kind);
        return _habits.TryGetValue(key, out var h) ? h : _habits[key] = new Habit { Listed = z.Class != 1 };
    }

    private uint KindOf(in Thing z, int t, bool ghost) => z.Kind < 0 ? 0 : Of(columns[z.Kind], ghost && t > 0 ? t - 1 : t);

    // このtickのリストに載る可能性がある物をゲームが載せる順に_itemsへ並べる
    private void Gather(HazardSide side, int t, int[] ghostAt)
    {
        _items.Clear();
        for (int i = 0; i < side.Things.Length; i++)
        {
            ref readonly var z = ref side.Things[i];
            if (z.Class < side.Ghosts.Length)
            {
                // このtickに消えた物。一覧はtickの順に並び、同じtickの中は枠の順に並ぶ
                var list = side.Ghosts[z.Class];
                ref int g = ref ghostAt[z.Class];
                while (g < list.Count && (list[g].Tick < t || list[g].Tick == t && list[g].Slot < z.Slot)) g++;
                if (g < list.Count && list[g].Tick == t && list[g].Slot == z.Slot)
                {
                    bool was = TrackOf(z).Listed == t - 1;
                    _items.Add(new Item { Thing = i, When = t, Entry = g, Ghost = true, Guess = was, X = list[g].X, Y = list[g].Y, Context = 512 + z.Class * 2 + (was ? 1 : 0) });
                }
            }
            uint x = Of(columns[z.X], t), y = Of(columns[z.Y], t);
            if ((x | y) == 0) continue;
            var track = TrackOf(z);
            bool newborn = track.Seen != t - 1 || _items.Count > 0 && _items[^1].Ghost && _items[^1].Thing == i, before = !newborn && track.Listed == t - 1;
            int more = 0;
            bool guess = before;
            if (z.Class == 1)
            {
                int near = before ? 0 : Box(x, y, KindOf(z, t, false));
                more = near | (int)(Of(columns[z.Phase], t) & 7) << 3;
                if (before) guess = (Of(columns[z.Phase], t) & 7) is 1;
            }
            else if (z.Class == 2)
            {
                x = Bits32(LaserX(z, t));
                more = (int)(Of(columns[z.Phase], t) & 3);
            }
            else
            {
                var habit = HabitOf(z, KindOf(z, t, false));
                if (newborn) guess = habit.Listed;
                more = habit.Listed ? 1 : 0;
                if (z.Class == 3) more |= (int)(Of(columns[z.Side], t) & 3) << 1;
            }
            if (newborn) { track.First = t; track.Path.Clear(); }
            uint fp = z.Class == 3 ? KindOf(z, t, false) : 0;
            if (fp == Chain) { if (track.Path.Count == 0 || track.Path[^1] != (x, y)) track.Path.Add((x, y)); }
            else if (fp == Ahead && t + 1 < ticks)
            {
                // このExの円は次のtickの位置に置かれる
                uint ax = Of(columns[z.X], t + 1), ay = Of(columns[z.Y], t + 1);
                if ((ax, ay) == (x, y) && t > 0 && !newborn)
                    // ゲームが止まって次のtickも同じ位置なら直前の動きを1tick先まで延長する
                    (x, y) = (Bits32((float)((double)Float(x) + Float(x) - Float(Of(columns[z.X], t - 1)))), Bits32((float)((double)Float(y) + Float(y) - Float(Of(columns[z.Y], t - 1)))));
                else if ((ax | ay) != 0 && KindOf(z, t + 1, false) == fp) (x, y) = (ax, ay);
            }
            int context = (((z.Class * 64 + more) * 2 + (newborn ? 1 : 0)) * 2 + (before ? 1 : 0)) + (z.Class > 0 ? 8 : 0);
            uint turned = z.Class == 2 ? Of(columns[z.Angle], t) : 0;
            _items.Add(new Item { Thing = i, When = t, Guess = guess, X = x, Y = y, Turn = turned, Context = context >= 512 ? context + 16 : context });
            if (fp == Chain)
                // 円は5個ある。いまの位置と7・13・19・25回前にいた位置に置かれる
                for (int k = 7; k <= 25; k += 6)
                {
                    var (bx, by) = Past(track, k);
                    _items.Add(new Item { Thing = i, When = t, Again = true, Guess = guess, X = bx, Y = by, Context = 522 + (guess ? 1 : 0) });
                }
            // レーザーは段階が変わるtickだけ2回載る
            if (z.Class == 2 && t > 0 && !newborn && Of(columns[z.Phase], t) != Of(columns[z.Phase], t - 1)) _items.Add(new Item { Thing = i, When = t, Again = true, Guess = true, X = x, Y = y, Turn = turned, Context = 520 });
        }
    }

    // レーザーの判定の長さ。段階0（太くなる途中）と段階2（細くなる途中）ではゲームが長さの代わりに太さの半分を渡す（0x00414D46・0x00414EA5）
    private float Across(in Thing z, int t, float length, bool again)
    {
        if ((Of(columns[z.Kind], t) & 1) != 0) return length;
        int now = (int)(Of(columns[z.Phase], t) & 0xFF), was = t > 0 ? (int)(Of(columns[z.Phase], t - 1) & 0xFF) : now, n = (int)Of(columns[z.Timer], t) - 1;
        if (now < was) was = now;
        float width = Float(Of(columns[z.Width], t));
        // ここの式を変えると、書き込み済みのblobが読めなくなる
        if (now == 0) return (float)((double)(float)((double)width * n) * 0.5);
        if (now == 1) return was == 0 ? (float)((double)width * 0.5) : length;
        if (was == 1) return again ? (float)((double)width * 0.5) : length;
        int fade = (int)Of(columns[z.Gate2], t);
        return fade <= 0 ? (float)((double)width * 0.5) : (float)((double)(float)((double)width - (float)((double)(float)((double)width * n) / fade)) * 0.5);
    }

    // 円の置き方が特別なExの更新関数のアドレス（kind列の値）。Chain = 咲夜の連鎖、Ahead = 文
    private const uint Chain = 0x442BD0, Ahead = 0x4491E0;

    // 咲夜の連鎖のExがago回前にいた位置
    private static (uint X, uint Y) Past(Track track, int ago)
    {
        var path = track.Path;
        int at = path.Count - 1 - ago;
        if (at >= 0) return path[at];
        // 被弾窓が始まる前の位置は記録にないのでまっすぐ飛んできたものとして計算する
        if (track.First > 0 || path.Count < 2) return path[0];
        double dx = (double)Float(path[^1].X) - Float(path[0].X), dy = (double)Float(path[^1].Y) - Float(path[0].Y), n = path.Count - 1;
        return (Bits32((float)(Float(path[0].X) + dx / n * at)), Bits32((float)(Float(path[0].Y) + dy / n * at)));
    }

    // レーザーの判定の中心のx
    private float LaserX(in Thing z, int t)
    {
        float tail = Float(Of(columns[z.Tail], t)), length = (float)((double)Float(Of(columns[z.Head], t)) - tail);
        return (float)((double)length * 0.5 + tail + Float(Of(columns[z.X], t)));
    }

    // 弾が載る範囲（自機を中心とする±60）からどれだけ離れているか。範囲の中なら負
    // 自機の座標は被弾窓の列にないので載り始めた弾と載らなかった弾から見積もる
    private double Outside(uint x, uint y, uint kind, out double dx, out double dy)
    {
        float half = _habits.TryGetValue(1ul << 32 | kind & 0xFFFF, out var h) && h.Known ? Float(h.HX) : 4;
        (dx, dy) = (Math.Abs((double)Float(x) - _boxX) - 60 - half, Math.Abs((double)Float(y) - _boxY) - 60 - half);
        return Math.Max(dx, dy);
    }

    // 範囲からの距離の区分。確率を分けるのに使う。7 = 範囲がまだ分からない
    private int Box(uint x, uint y, uint kind)
    {
        if (!_boxKnown) return 7;
        double d = Outside(x, y, kind, out _, out _);
        return d > 30 ? 0 : d > 12 ? 1 : d > 5 ? 2 : d > 1.5 ? 3 : d > -1.5 ? 4 : d > -6 ? 5 : 6;
    }

    // 載り始めた弾は範囲の中、載らなかった弾は範囲の外になるように中心の見積もりを動かす
    private void Pull(uint x, uint y, uint kind, bool inside)
    {
        if (!_boxKnown) { (_boxX, _boxY, _boxKnown) = (Float(x), Float(y), true); return; }
        double d = Outside(x, y, kind, out double dx, out double dy);
        if (inside)
        {
            if (dx > 0) _boxX += (float)(Float(x) > _boxX ? dx : -dx);
            if (dy > 0) _boxY += (float)(Float(y) > _boxY ? dy : -dy);
        }
        else if (d < 0)
        {
            if (dx > dy) _boxX += (float)(Float(x) > _boxX ? dx : -dx);
            else _boxY += (float)(Float(y) > _boxY ? dy : -dy);
        }
    }

    // このtickに載ったかどうかを記録し、種類ごとの載り方と範囲の中心の見積もりを直す
    private void Learn(HazardSide side, int t)
    {
        foreach (var q in _items)
        {
            if (q.Ghost || q.Again || q.When != t) continue;
            ref readonly var z = ref side.Things[q.Thing];
            var track = TrackOf(z);
            if (z.Class is 0 or 3 && track.Seen != t - 1) HabitOf(z, KindOf(z, t, false)).Listed = track.Listed == t;
            if (z.Class == 1 && (Of(columns[z.Phase], t) & 7) == 1)
            {
                uint kind = KindOf(z, t, false);
                if (track.Listed != t) Pull(q.X, q.Y, kind, false);
                else if (track.Before != t - 1) Pull(q.X, q.Y, kind, true);
            }
            track.Seen = t;
            if (track.Listed == t) track.Before = t;
        }
    }

    // ------------------------------------------------------------------ 危険物1件の読み書き

    // 元の物が分かっている危険物1件。元の物から計算した値と違うところだけを書く
    private void Listed<T>(ref T c, HazardSide side, in Item q, uint[] rows, int i, int now) where T : IBlobCoder, allows ref struct
    {
        ref readonly var z = ref side.Things[q.Thing];
        int t = q.When;
        var track = TrackOf(z);
        int kindOf = z.Class + (q.Ghost ? 4 : 0);
        if (c.Bit(ref _bits[ExactAt + kindOf], rows[0] == q.X && rows[1] == q.Y)) (rows[0], rows[1]) = (q.X, q.Y);
        else (rows[0], rows[1]) = (Near(ref c, 2, rows[0], q.X), Near(ref c, 3, rows[1], q.Y));

        if (q.Ghost) side.Ghosts[z.Class][q.Entry] = side.Ghosts[z.Class][q.Entry] with { X = rows[0], Y = rows[1] };
        bool was = track.Listed >= t - 1 || q.Again;
        var habit = HabitOf(z, KindOf(z, t, q.Ghost));
        var shape = z.Class switch { 0 or 1 => Shape.Rect, 2 => Shape.Laser, _ => was ? track.Shape : habit.Shape };
        if (z.Class == 3 && !c.Bit(ref _bits[ShapeAt + (was ? 1 : 0)], (rows[2 + R] != 0) == (shape == Shape.Circle))) shape = shape == Shape.Circle ? Shape.Rect : Shape.Circle;
        Span<uint> g = stackalloc uint[Parts];
        _shadow[i].CopyTo(g);
        if (shape != Shape.Circle) (g[R], g[A]) = (0, 0);
        if (shape == Shape.Laser)
        {
            (g[PX], g[PY], g[A]) = (Of(columns[z.X], t), Of(columns[z.Y], t), Of(columns[z.Angle], t));
            float length = (float)((double)Float(Of(columns[z.Head], t)) - Float(Of(columns[z.Tail], t)));
            (g[HX], g[HY]) = (Bits32((float)((double)Across(z, t, length, q.Again) * 0.5)), was ? track.Now[HY] : Bits32((float)((double)(float)((double)Float(Of(columns[z.Width], t)) * 0.5) * 0.5)));
        }
        else if (shape == Shape.Rect) (g[HX], g[HY]) = was ? (track.Now[HX], track.Now[HY]) : (habit.HX, habit.HY);
        else g[R] = was ? Bits32((float)((double)Float(track.Now[R]) + Float(track.Now[R]) - Float(track.LastRadius))) : habit.R;
        PartsOf(ref c, rows, g, i, kindOf * 2 + (was ? 1 : 0), (int)shape);

        track.LastRadius = was && track.Shape == Shape.Circle ? track.Now[R] : rows[2 + R];
        for (int p = 0; p < Parts; p++) track.Now[p] = rows[2 + p];
        (track.Shape, track.Listed) = (shape, q.Ghost ? track.Listed : now);
        if (!was)
        {
            habit.Shape = shape;
            if (shape == Shape.Rect) (habit.HX, habit.HY, habit.Known) = (rows[2 + HX], rows[2 + HY], true);
            else if (shape == Shape.Circle) habit.R = rows[2 + R];
        }
    }

    // 座標より後ろのフィールド。全部が予測（g）どおりなら印だけを書く
    private void PartsOf<T>(ref T c, uint[] rows, scoped Span<uint> g, int i, int context, int shape) where T : IBlobCoder, allows ref struct
    {
        bool all = rows.AsSpan(2, Parts).SequenceEqual(g);
        if (c.Bit(ref _bits[GuessAt + context], all)) g.CopyTo(rows.AsSpan(2));
        else
            for (int p = 0; p < Parts; p++)
            {
                if (p == HY && rows[2 + HX] != g[HX]) g[HY] = rows[2 + HX];
                rows[2 + p] = c.Bit(ref _bits[PartAt + (context * 3 + shape) * Parts + p], rows[2 + p] == g[p]) ? g[p] : Near(ref c, 8 + shape * Parts + p, rows[2 + p], g[p]);
            }
        rows.AsSpan(2, Parts).CopyTo(_shadow[i]);
    }

    // 前回Oddで書いた値
    private readonly uint[] _odd = new uint[8];

    // 元の物が見つからない危険物1件。前回Oddで書いた値との差を書く
    private void Odd<T>(ref T c, uint[] rows, int i) where T : IBlobCoder, allows ref struct
    {
        rows[0] = Near(ref c, 4, rows[0], _odd[0]);
        rows[1] = Near(ref c, 5, rows[1], _odd[1]);
        bool circle = c.Bit(ref _bits[ShapeAt + 2], rows[2 + R] != 0);
        Span<uint> g = stackalloc uint[Parts];
        _shadow[i].CopyTo(g);
        if (circle) g[R] = _odd[2 + R];
        else (g[R], g[A], g[HX], g[HY]) = (0, 0, _odd[2 + HX], _odd[2 + HY]);
        PartsOf(ref c, rows, g, i, 20, circle ? 1 : 0);
        rows.CopyTo(_odd, 0);
    }
}
