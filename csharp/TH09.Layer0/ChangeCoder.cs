using System.Numerics;

namespace TH09.Layer0;

/// <summary>枠に属さない列（ゲージ・得点・件数など）を読み書きする。値が変わるtickと変わる量に分けて書く。</summary>
/// <remarks>同じtickに一緒に変わる列が多いので先に書いた別の2列とこの列のこれまでの変化から予測する。</remarks>
internal sealed class ChangeCoder(int count, int ticks)
{
    private readonly uint[][] columns = new uint[count][];
    /// <summary>予測に使う列がないことを示す番号。</summary>
    public const int None = 0xFFFF;

    // 数（Number）の書き方。先頭の1より下の桁数がDirect以下なら全部の桁の確率を学習する。超えたら上のTop桁だけを学習し、残りはそのまま書く
    // Lengths = 直前の数の桁数の区分の数、Digits = 符号1つ分の桁の確率の数
    private const int Direct = 9, Top = 5, Lengths = 12, Digits = (2 << Direct) + ((31 - Direct) << Top);
    // 読み書きが済んだ列。予測に使う列はこの中から選ぶ
    private readonly List<int> _done = [];
    // 値が変わったtickの印（1tick = 1ビット）。書き込みでだけ使う
    private readonly ulong[]?[] _changes = new ulong[]?[count];

    /// <summary>予測に使う列を2つまで選ぶ。選んだ番号はblobに書くので呼ぶのは書き込みだけ。</summary>
    /// <remarks>同じtickに変わることが多い列を選ぶ。1つ目は同じ量だけ変わることが多い列も優先する。</remarks>
    public (int First, int Second) Choose(int column, uint[] values)
    {
        columns[column] = values;
        var own = _changes[column] = Changes(columns[column]);
        var before = new ulong[own.Length];
        for (int i = 0; i < own.Length; i++) before[i] = own[i] << 1 | (i > 0 ? own[i - 1] >> 63 : 0);
        var at = new List<int>();
        for (int t = 1; t < ticks; t++) if ((own[t >> 6] >> t & 1) != 0) at.Add(t);
        int step = Math.Max(1, at.Count / 256);
        var c = columns[column];
        // 同じ量だけ変わったtickを間引いて数え、節約できるビット数を見積もる
        double Alike(int j)
        {
            var o = columns[j];
            int same = 0;
            for (int k = 0; k < at.Count; k += step) { int t = at[k]; if (c[t] - c[t - 1] == o[t] - o[t - 1]) same++; }
            return 5.0 * same * step;
        }
        var none = new ulong[own.Length];
        // この列が変わったかどうかを書くのに要るビット数。2列と直前のtickが変わったかで場合分けして見積もる
        double Bits(ulong[] a, ulong[] b)
        {
            Span<int> n = stackalloc int[16];
            for (int i = 0; i < own.Length; i++)
            {
                ulong live = i == own.Length - 1 && (ticks & 63) != 0 ? (1ul << (ticks & 63)) - 1 : ulong.MaxValue;
                for (int k = 0; k < 8; k++)
                {
                    ulong m = live & ((k & 1) != 0 ? before[i] : ~before[i]) & ((k & 2) != 0 ? a[i] : ~a[i]) & ((k & 4) != 0 ? b[i] : ~b[i]);
                    if (m == 0) continue;
                    n[k * 2] += BitOperations.PopCount(m & own[i]);
                    n[k * 2 + 1] += BitOperations.PopCount(m & ~own[i]);
                }
            }
            double bits = 0;
            for (int k = 0; k < 16; k += 2)
                if (n[k] > 0 && n[k + 1] > 0)
                    bits -= n[k] * Math.Log2((double)n[k] / (n[k] + n[k + 1])) + n[k + 1] * Math.Log2((double)n[k + 1] / (n[k] + n[k + 1]));
            return bits;
        }
        // 24ビットより多く減らない列は使わない
        double best = Bits(none, none) - 24;
        int first = None, second = None;
        foreach (int j in _done)
        {
            double cost = Bits(_changes[j]!, none) - Alike(j);
            if (cost < best) (best, first) = (cost, j);
        }
        if (first == None) return (None, None);
        best = Bits(_changes[first]!, none) - 24;
        foreach (int j in _done)
        {
            if (j == first) continue;
            double cost = Bits(_changes[first]!, _changes[j]!);
            if (cost < best) (best, second) = (cost, j);
        }
        return (first, second);
    }

    /// <summary>blobから読んだ列の番号を返す。まだ読み取っていない列を指していれば例外。</summary>
    public int Known(uint column) =>
        column == None || column < (uint)count && columns[column] is not null ? (int)column : throw new InvalidDataException($"手掛かりの列{column}がまだありません");

    private ulong[] Changes(uint[] c)
    {
        var bits = new ulong[(ticks + 63) / 64];
        for (int t = 1; t < c.Length; t++) if (c[t] != c[t - 1]) bits[t >> 6] |= 1ul << (t & 63);
        return bits;
    }

    /// <summary>1列を読み書きする。</summary>
    /// <param name="c">列の値。読み取りでは最初の値だけを入れて渡すと残りが書き込まれる。</param>
    /// <param name="unit">増える量がほぼ決まった数の倍数になる列ではその数を渡す。ほかの列は0。</param>
    public void Run<T>(ref T coder, int column, int first, int second, uint[] c, uint unit = 0) where T : IBlobCoder, allows ref struct
    {
        columns[column] = c;
        uint[]? a = first == None ? null : columns[first], b = second == None ? null : columns[second];
        var change = new BitModels(8 * 4 * 8);
        var number = new Number();
        var ways = new Ways();
        var units = new BitModels(64);
        uint v = c[0];
        int history = 0, since = 0;
        for (int t = 1; t < ticks; t++)
        {
            uint d = c[t] - v, da = a is null ? 0 : a[t] - a[t - 1], db = b is null ? 0 : b[t] - b[t - 1];
            int hint = (da != 0 ? 1 : 0) | (db != 0 ? 2 : 0);
            bool changed = coder.Bit(ref change[(Math.Min(7, ColumnCodec.BitLength((uint)since)) * 4 + hint) * 8 + history], d != 0);
            history = (history << 1 | (changed ? 1 : 0)) & 7;
            since++;
            if (!changed) { c[t] = v; continue; }
            since = 0;
            if (unit != 0)
            {
                int k = coder.Six(units, 0, (int)Math.Min(63, (d + unit / 2) / unit));
                uint near = k == 63 ? 0 : (uint)k * unit;
                d = near + ColumnCodec.UnZigZag(number.Run(ref coder, 0, ColumnCodec.ZigZag(d - near)));
            }
            else if (!ways.Run(ref coder, v, da, db, hint & 1, ref d))
            {
                d = number.Run(ref coder, hint & 1, d);
                ways.Learn(d);
            }
            c[t] = v += d;
        }
        _done.Add(column);
    }

    /// <summary>画面に表示される得点の列を実際の得点から計算して読み書きする。</summary>
    /// <remarks>表示は1tick前の実際の得点との差の15分の1ずつ近づく。1tickに足す量は追いつくまで減らない（<c>0x0041AE30</c>）。</remarks>
    /// <param name="real">実際の得点の列。</param>
    public void Shown<T>(ref T coder, uint[] c, uint[] real) where T : IBlobCoder, allows ref struct
    {
        const uint MaxStep = 578_910;
        var hit = new BitModels(2 * 4);
        var number = new Number();
        uint v = c[0], step = 0;
        int misses = 0;
        for (int t = 1; t < ticks; t++)
        {
            uint left = real[t - 1] > v ? real[t - 1] - v : 0, next = Math.Max(step, Math.Clamp(left / 15, 1, MaxStep));
            uint guess = v + Math.Min(left, next);
            if (coder.Bit(ref hit[misses & 3], c[t] == guess)) { step = next < left ? next : 0; v = guess; misses <<= 1; }
            else
            {
                // ゲームが止まっているtickは表示が変わらず、足す量も前のまま
                misses = misses << 1 | 1;
                if (!coder.Bit(ref hit[4], c[t] == v)) { v += number.Run(ref coder, 0, c[t] - v); step = 0; }
            }
            c[t] = v;
        }
    }

    /// <summary>変わる量の候補。前に同じ条件で変わったときの量を覚えておく。</summary>
    /// <remarks>
    /// 条件は次の4つ。5つ目の候補は1列目の変わった量そのもの。
    /// 1. 2列の変わった量といまの値
    /// 2. 2列の変わった量
    /// 3. 1列目の変わった量
    /// 4. いまの値
    /// </remarks>
    private sealed class Ways
    {
        private const int Count = 5, Size = 1 << 11;
        private readonly BitModels _hit = new(Count * 2 * 8);
        private readonly uint[] _keys = new uint[4 * Size], _values = new uint[4 * Size];
        private readonly int[] _past = new int[Count];

        /// <summary>変わる量が候補のどれかと一致するかを読み書きする。一致すれば<paramref name="d"/>をその値にする。</summary>
        /// <returns>一致したかどうか。</returns>
        public bool Run<T>(ref T coder, uint v, uint da, uint db, int hint, ref uint d) where T : IBlobCoder, allows ref struct
        {
            Span<int> at = stackalloc int[4];
            Span<uint> keys = stackalloc uint[4], tried = stackalloc uint[Count];
            keys[0] = Key(Key(Key(1, da), db), v);
            keys[1] = Key(Key(2, da), db);
            keys[2] = Key(3, da);
            keys[3] = Key(4, v);
            int n = 0;
            bool found = false;
            for (int k = 0; k < Count && !found; k++)
            {
                uint guess;
                if (k < 4)
                {
                    at[k] = k * Size + (int)(keys[k] >> 21);
                    if (_keys[at[k]] != keys[k]) continue;
                    guess = _values[at[k]];
                }
                else guess = da;
                if (guess == 0 || tried[..n].Contains(guess)) continue;
                tried[n++] = guess;
                found = coder.Bit(ref _hit[(k * 2 + hint) * 8 + (_past[k] & 7)], d == guess);
                _past[k] = _past[k] << 1 | (found ? 1 : 0);
                if (found) d = guess;
            }
            _pending = (keys[0], keys[1], keys[2], keys[3]);
            if (found) Learn(d);
            return found;
        }

        // 直前のRunで計算した4つの条件。候補が外れたときは量が分かってからLearnで覚える
        private (uint, uint, uint, uint) _pending;

        public void Learn(uint d)
        {
            Put(0, _pending.Item1, d); Put(1, _pending.Item2, d); Put(2, _pending.Item3, d); Put(3, _pending.Item4, d);
        }

        private void Put(int k, uint key, uint d)
        {
            int at = k * Size + (int)(key >> 21);
            (_keys[at], _values[at]) = (key, d);
        }

        private static uint Key(uint seed, uint value)
        {
            uint h = (seed ^ value) * 0x9E3779B1;
            return (h ^ h >> 15) * 0x85EBCA77;
        }
    }

    /// <summary>32ビットの数を読み書きする。符号と桁数を先に書き、続けて上の桁から書く。よく出る値ほど短くなる。</summary>
    private sealed class Number
    {
        private readonly BitModels _size = new(2 * Lengths * 64), _digits = new(2 * Digits);
        private int _length;

        public uint Run<T>(ref T coder, int hint, uint d) where T : IBlobCoder, allows ref struct
        {
            bool zero = d == 0, minus = (int)d < 0;
            uint value = minus ? 0 - d : d;
            // 「マイナスの32桁」は使わない番号なので0に割り当てる（-2^31は0x80000000のプラスとして書く）
            if (value == 0x80000000) minus = false;
            int s = coder.Six(_size, (hint * Lengths + Math.Min(_length, Lengths - 1)) * 64, zero ? 63 : (minus ? 32 : 0) + ColumnCodec.BitLength(value) - 1);
            if (s == 63) { _length = 0; return 0; }
            minus = s >= 32;
            int digit = s & 31, model = Math.Min(digit, digit <= Direct ? Direct : Top);
            _length = digit + 1;
            uint made = 1;
            int root = (minus ? Digits : 0) + (digit <= Direct ? 1 << digit : (2 << Direct) + ((digit - Direct - 1) << Top));
            for (int k = digit - 1; k >= digit - model; k--) made = made << 1 | (coder.Bit(ref _digits[root + (int)made], (value >> k & 1) != 0) ? 1u : 0);
            if (digit > model) made = made << (digit - model) | coder.Raw(value & ((1u << (digit - model)) - 1), digit - model);
            return minus ? 0 - made : made;
        }
    }
}
