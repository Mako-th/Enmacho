using System.Runtime.CompilerServices;

namespace TH09.Layer0;

/// <summary>座標の列で各tickに何が起きたか（イベント）を記録し、後の列を書くときの確率を選ぶ。</summary>
/// <remarks>
/// 同じ枠のxとyは同じtickに出て、同じtickに曲がり、同じtickに消える。隣の枠の弾も一緒に動くことが多い。先に処理した列のイベントごとに確率を分けると後の列が短くなる。
/// 書く側と読む側は同じ順に呼ぶこと。順番が違うと確率が合わなくなり正しく読めない。
/// </remarks>
internal sealed class SlotEvents(uint[][] columns, int ticks)
{
    // イベントの番号。
    // 0 = 予測どおり
    // 1〜32 = 通常の予測が外れたときの残差のビット数
    // 33 = 消えた
    // FirstWay以上 = 代わりの予測を使った。FirstWayを引くと予測の番号になる
    /// <summary>消えた（値が0になった）。</summary>
    public const int Gone = 33;

    public const int FirstWay = 34;

    // 枠が空のときと物が出たときのイベント。この番号はblobには書かない
    internal const int Empty = 50, Born = 51;
    private const int FirstBornWay = 52;

    private const int Kinds = 9;

    /// <summary>イベントの番号を9種類にまとめる表。</summary>
    /// <remarks>
    /// 0 = 予測どおり
    /// 1〜4 = 残差が1〜2・3〜6・7〜12・13〜32ビット
    /// 5 = 消えた
    /// 6 = 代わりの予測
    /// 7 = 空
    /// 8 = 出た
    /// </remarks>
    private static readonly byte[] KindOf = [.. Enumerable.Range(0, 64).Select(e => (byte)(e switch
    {
        0 => 0, <= 2 => 1, <= 6 => 2, <= 12 => 3, <= 32 => 4, Gone => 5, < Empty => 6, Empty => 7, _ => 8,
    }))];

    // 列ごとのイベント。座標の列でなければnull
    private readonly byte[]?[] _events = new byte[]?[columns.Length];
    private readonly byte[] _none = Filled(ticks, (byte)Empty);
    // 列ごとの、同じ枠のxの列の番号。xの列なら-1
    private readonly int[] _xOf = Filled(columns.Length, -1);
    // 直前に処理した座標の列とその1つ前の座標の列
    private int _near = -1, _near2 = -1;

    // そのtickに出た物の列の番号。1tickにつき新しい順に3つ
    private readonly int[] _bornX = Filled(ticks * 3, -1), _bornY = Filled(ticks * 3, -1);

    private readonly BitModels _birth = new(2 * Kinds * Kinds);
    private readonly BitModels _miss = new(2 * Kinds * Kinds * 64);
    private readonly BitModels _change = new(Groups * 64 * Kinds * 4);
    private readonly BitModels _value = new(Groups * Kinds * 2);

    /// <summary>予測が外れたときのイベントの番号の確率。位置は<see cref="Column.SymbolsAt"/>。</summary>
    public readonly BitModels Symbols = new(64 * 8 * 64);

    /// <summary>代わりの予測を使ったときの残差のビット数の確率。位置は<see cref="WayAt"/>と<see cref="BirthWayAt"/>。</summary>
    public readonly BitModels Lengths = new(32 * 64);

    public static int WayAt(int way) => way * 64;
    public static int BirthWayAt(int way) => (16 + way) * 64;

    private static T[] Filled<T>(int count, T value)
    {
        var a = new T[count];
        Array.Fill(a, value);
        return a;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Kind(byte e) => KindOf[e & 63];

    // ------------------------------------------------------------------ 座標の列

    /// <summary>座標の列1本を処理する間の状態。</summary>
    public ref struct Column
    {
        private readonly SlotEvents _all;
        // 確率を選ぶのに使う2つの列のイベント。
        // yの列なら同じ枠のxと直前の座標の列
        // xの列なら直前の座標の列とその1つ前
        private readonly byte[] _mine, _first, _second;
        private readonly int _index, _axis;
        private readonly uint[]? _near;
        // この列の1回前と2回前のイベント。
        // 0 = 予測どおりか消えた後
        // 1 = 出た
        // それ以外 = KindOfの種類 + 1
        private int _before, _before2;

        /// <summary>同じ枠のx。今の列がxなら<c>null</c>。</summary>
        public readonly uint[]? X;

        /// <param name="partner">同じ枠のxの列の番号。今の列がxなら-1。</param>
        public Column(SlotEvents all, uint[][] columns, int index, int partner)
        {
            var near = all.EventsOf(all._near);
            (_all, _index, _axis) = (all, index, partner >= 0 ? 1 : 0);
            _first = partner >= 0 ? all.EventsOf(partner) : near;
            _second = partner >= 0 ? near : all.EventsOf(all._near2);
            _near = all._near >= 0 ? columns[all._near] : null;
            X = partner >= 0 ? columns[partner] : null;
            _mine = all._events[index] = new byte[_first.Length];
            all._xOf[index] = partner;
            (all._near2, all._near) = (all._near, index);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private readonly int Around(int t) => (_axis * Kinds + Kind(_first[t])) * Kinds + Kind(_second[t]);

        /// <summary>空の枠に物が出る確率。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly ref ulong Birth(int t) => ref _all._birth[Around(t)];

        /// <summary>通常の予測が外れる確率。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly ref ulong Miss(int t) => ref _all._miss[(Around(t) * 8 + _before) * 8 + _before2];

        /// <summary>このtickに使う<see cref="Symbols"/>の先頭の位置。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly int SymbolsAt(int t) => (_first[t] * 8 + _before) * 64;

        /// <summary>枠が空のままのtickで呼ぶ。</summary>
        public readonly void StayEmpty(int t) => _mine[t] = Empty;

        /// <summary>枠に物が出たtickで呼ぶ。</summary>
        /// <returns>出た位置の予測に使う列。</returns>
        public Mates Appear(int t)
        {
            var born = (_axis == 0 ? _all._bornX : _all._bornY).AsSpan(3 * t, 3);
            int m1 = born[0], m2 = born[1], m3 = born[2];
            (born[0], born[1], born[2]) = (_index, m1, m2);
            (_before, _before2) = (1, 0);
            return new Mates(m1 >= 0 ? _all.ColumnAt(m1) : null, _all.ColumnAt(m2), _all.ColumnAt(m3), _near,
                             X, m1 >= 0 ? _all.ColumnAt(_all._xOf[m1]) : null);
        }

        /// <summary>出た位置を読み書きした後に呼ぶ。</summary>
        /// <param name="way">使った代わりの予測の番号。通常の予測なら-1。</param>
        public readonly void Appeared(int t, int way) => _mine[t] = (byte)(way < 0 ? Born : FirstBornWay + way);

        /// <summary>枠に物があるtickのイベントを記録する。</summary>
        /// <param name="e">イベントの番号。</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void See(int t, int e)
        {
            _mine[t] = (byte)e;
            if (e == Gone) { (_before, _before2) = (0, 0); return; }
            int kind = Kind((byte)e);
            (_before, _before2) = (kind == 0 ? 0 : kind + 1, _before);
        }
    }

    /// <summary>座標の列の処理を始める。列の番号の順に呼ぶこと。</summary>
    public Column Begin(int column, int partner) => new(this, columns, column, partner);

    /// <summary>この型を使わずに書いた座標の列（<see cref="WindowCoder"/>が書く敵のx）のイベントを登録する。</summary>
    public void Adopt(int column, byte[] events) => _events[column] = events;

    /// <summary>イベントが登録されている列か。</summary>
    public bool Has(int column) => _events[column] is not null;

    public byte[] Of(int column) => _events[column] ?? throw new InvalidDataException("座標の列がまだありません");
    private byte[] EventsOf(int column) => column >= 0 ? _events[column]! : _none;
    private uint[]? ColumnAt(int column) => column >= 0 ? columns[column] : null;

    // ------------------------------------------------------------------ xのイベントに合わせて変わる列（状態・種類・大きさ）

    private const int Groups = 4;

    // 同じ枠のxの列から何列離れているか（組ごと）
    private readonly List<int> _distances = [];
    // 直前に処理した列（組ごと）
    private readonly int[] _last = Filled(Groups, -1);
    // 前に変わったときの、変わった後の値。鍵は組・変わる前の値・xのイベントの種類
    private readonly Dictionary<(int Group, uint Old, int Kind), uint> _next = [];

    /// <summary>xに合わせて変わる列1本を処理する間に確率を選ぶための情報。</summary>
    /// <param name="events">同じ枠のxのイベント。</param>
    /// <param name="near">同じ組の直前の列（多くは隣の枠の同じ意味の列）。なければ<c>null</c>。</param>
    /// <param name="group">列の組の番号。</param>
    public readonly ref struct Linked(SlotEvents all, byte[] events, uint[]? near, int group)
    {
        /// <summary>値が変わる確率。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ref ulong Change(int t, bool changedBefore)
        {
            int nearChanged = near is not null && near[t] != near[t - 1] ? 1 : 0;
            int at = (group * 64 + events[t]) * Kinds + Kind(events[t - 1]);
            return ref all._change[at * 4 + nearChanged * 2 + (changedBefore ? 1 : 0)];
        }

        /// <summary><see cref="Next"/>の値になる確率。</summary>
        public ref ulong SameAsBefore(int t) => ref all._value[(group * Kinds + Kind(events[t])) * 2];

        /// <summary>隣の枠と同じ値になる確率。</summary>
        public ref ulong SameAsNear(int t) => ref all._value[(group * Kinds + Kind(events[t])) * 2 + 1];

        /// <summary>前に同じ種類のイベントで同じ値から変わったときの、変わった後の値。まだなければ0。</summary>
        public uint Next(int t, uint old) => all._next.GetValueOrDefault((group, old, Kind(events[t])));

        public void Learn(int t, uint old, uint value) => all._next[(group, old, Kind(events[t]))] = value;

        public uint Near(int t) => near is null ? 0 : near[t];
    }

    /// <summary>xに合わせて変わる列の処理を始める。</summary>
    /// <remarks>xの列から同じ数だけ離れた列はどの枠でも同じ意味（種類・状態・大きさなど）になる。同じ組にして確率を共有する。組が足りなければ最後の組に入れる。</remarks>
    public Linked BeginLinked(int column, int partner)
    {
        int group = _distances.IndexOf(column - partner);
        if (group < 0)
        {
            group = Math.Min(_distances.Count, Groups - 1);
            if (_distances.Count < Groups) _distances.Add(column - partner);
        }
        var near = ColumnAt(_last[group]);
        _last[group] = column;
        return new Linked(this, _events[partner]!, near, group);
    }
}

/// <summary>出た位置の予測に使う列。どれも今の列より先に全部のtickの値が決まっている。</summary>
/// <param name="First">同じtickに先に出た物のうち、いちばん新しいものの同じ軸の座標。なければ<c>null</c>。</param>
/// <param name="Second">2番目に新しいもの。</param>
/// <param name="Third">3番目に新しいもの。</param>
/// <param name="Near">1つ前の座標の列。</param>
/// <param name="X">同じ枠のx。今の列がxなら<c>null</c>。</param>
/// <param name="FirstX"><paramref name="First"/>の枠のx。今の列がxなら<c>null</c>。</param>
internal readonly record struct Mates(uint[]? First, uint[]? Second, uint[]? Third, uint[]? Near, uint[]? X, uint[]? FirstX);
