
namespace TH09.Analysis;

// 画面「数値の推移」のデータ。Layer 0の1マッチをラウンドに分け、グラフの線・帯・印・ラベルを作る。
// 値の読み方の決まり:
//   横軸の秒は`round_frames / 60`。実際の時刻は使わない
//   表示するときだけ倍率を掛ける（ライフは0.5倍、スコアは10倍）
//   `flags`のビットが立っていないtickと値なしの`-999999`は欠測にする。0とはみなさない
//   `hit_*`は被弾の次のtickのレコードに入るので印は`HitDelayTicks`だけ前に置く
//   ボスがいるかは`pN_boss_count`で判定する。`pN_enemy_boss`はC2 / C3の個体も数えるので使わない
//   `round_frames`が0のtickはラウンドの外なので捨てる

/// <summary>グラフの外に出す値1つ。</summary>
/// <remarks>
/// マッチの間ずっと増える回数では<see cref="RoundDelta"/>（このラウンドの分）と<see cref="Total"/>（通算）の両方を持つ。通算だけを出すとこのラウンドだけの回数に見えてしまう。
/// ほかの値では両方とも<c>null</c>で<see cref="Value"/>だけを使う。
/// </remarks>
public readonly record struct TimelineLabel(TickValue Value, long? RoundDelta, long? Total)
{
    public static TimelineLabel Of(TickValue v) => new(v, null, null);

    /// <summary>マッチの間ずっと増える回数。</summary>
    public static TimelineLabel Cumulative(long round, long total)
        => new(TickValue.Int(total), round, total);

    /// <summary>決まらない値（勝者の分からないラウンド）。</summary>
    public static readonly TimelineLabel Undecided = new(TickValue.Missing, null, null);

    public bool IsCumulative => RoundDelta is not null;
}

/// <summary>帯の1区間。<c>Start</c>と<c>End</c>は秒。</summary>
public readonly record struct TimelineRun(long Value, double Start, double End);

/// <summary>グラフに出す帯1本。0か1の状態やCPUの状態を同じ値が続いた区間で表す。</summary>
public sealed class TimelineBand
{
    public required string Name { get; init; }
    public required int Side { get; init; }
    public required string Key { get; init; }
    /// <summary>初めは表示しない帯か（無敵の帯だけ<c>true</c>）。</summary>
    public bool DefaultOff { get; init; }
    /// <summary>値と凡例に出す名前。凡例に出す順に並べる。</summary>
    public required (long Value, string Text)[] Legend { get; init; }
    public required List<TimelineRun> Runs { get; init; }
}

/// <summary>グラフに印を付けるイベント1種類。</summary>
public sealed class TimelineEvent
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required int Side { get; init; }
    /// <summary>印の形（<c>hit</c> / <c>card</c> / <c>boss</c> / <c>rev</c> / <c>ex</c>）。</summary>
    public required string Glyph { get; init; }
    /// <summary>初めから表示するか（被弾だけ<c>true</c>）。</summary>
    public required bool On { get; init; }
    /// <summary>起きた時刻（秒）。</summary>
    public required double[] Times { get; init; }
}

/// <summary>1ラウンドの値。</summary>
public sealed class TimelineRound
{
    // 列は必要になったときに値に直して保持する。最初に全ラウンドの全列を直すと画面を開くのが目標（p95で500ms）より遅くなる
    private readonly Dictionary<string, uint[]> _raw;
    private readonly uint[] _flags;
    private readonly int[] _idx;
    private readonly Dictionary<string, TickValue[]> _cache = new(StringComparer.Ordinal);
    private List<KeyValuePair<string, TimelineLabel>>? _labels;

    internal TimelineRound(int index, long[] frames, Dictionary<string, uint[]> raw,
                           uint[] flags, int[] idx, long firstSeq, long lastSeq)
    {
        Index = index;
        Frames = frames;
        _raw = raw;
        _flags = flags;
        _idx = idx;
        FirstSeq = firstSeq;
        LastSeq = lastSeq;
        Seconds = new double[frames.Length];
        for (int i = 0; i < frames.Length; i++) Seconds[i] = frames[i] / 60.0;
    }

    /// <summary>スコアの列の名前から1P / 2Pを除いたもの。</summary>
    public const string ScoreBase = "score_mirror";

    /// <summary>マッチの中で何番目のラウンドか（0から）。</summary>
    public int Index { get; }

    /// <summary>tickごとの<c>round_frames</c>の値。</summary>
    public long[] Frames { get; }

    /// <summary>tickごとの秒。</summary>
    public double[] Seconds { get; }

    /// <summary>このラウンドの最初のtickの通し番号（<c>seq_begin</c>）。記録がなければ-1。</summary>
    /// <remarks><c>session_hit_windows.first_seq</c>と同じ番号なのでこのラウンドの被弾窓を選ぶのに使える。</remarks>
    public long FirstSeq { get; }

    /// <summary>このラウンドの最後のtickの通し番号。記録がなければ-1。</summary>
    public long LastSeq { get; }

    public int TickCount => Frames.Length;

    public double Duration => Seconds.Length == 0 ? 0.0 : Seconds[^1] - Seconds[0];

    /// <summary>列があるか。値には直さない。</summary>
    public bool Has(string name)
    {
        // 3つの数をまとめた列はそのままではグラフにできない
        if (IsPacked(name)) return false;
        if (_raw.ContainsKey(name)) return true;
        return DerivedOf(name) is not null;
    }

    /// <summary>列の値。なければ<c>null</c>。</summary>
    public TickValue[]? Col(string name)
    {
        if (_cache.TryGetValue(name, out var got)) return got;
        if (IsPacked(name)) return null;
        if (_raw.TryGetValue(name, out var raw))
        {
            var spec = TimelineDecode.SpecOf(name);
            var vals = new TickValue[_idx.Length];
            for (int i = 0; i < _idx.Length; i++)
                vals[i] = TimelineDecode.Decode(spec, raw[_idx[i]], _flags[_idx[i]]);
            _cache[name] = vals;
            return vals;
        }
        if (DerivedOf(name) is not (int side, int part)) return null;
        AddDerived(side);
        return _cache.TryGetValue(name, out var d) ? d : null;
    }

    /// <summary>グラフの外に出す値。画面のどのグループにも入らない値は「その他」にこの順で並ぶ。</summary>
    public IReadOnlyList<KeyValuePair<string, TimelineLabel>> Labels
        => _labels ??= TimelineReader.BuildLabels(this);

    private static bool IsPacked(string name)
        => name is "p1_enemy_class_counts" or "p2_enemy_class_counts";

    /// <summary><c>p1_c2_count</c>のようにまとめた列から作る列の名前を<c>(1, 0)</c>のようなサイドと番号に分ける。ほかの名前なら<c>null</c>。</summary>
    private (int Side, int Part)? DerivedOf(string name)
    {
        if (name.Length < 4 || name[0] != 'p' || name[2] != '_') return null;
        int side = name[1] - '0';
        if (side is not (1 or 2)) return null;
        int part = Array.IndexOf(TimelineTables.DerivedFromClassCounts, name[3..]);
        if (part < 0) return null;
        return _raw.ContainsKey("p" + side + "_enemy_class_counts") ? (side, part) : null;
    }

    /// <summary><c>pN_enemy_class_counts</c>をC2の数・C3の数・ボスの数の3列に分ける。</summary>
    /// <remarks>1つのu32に8bitずつ3つの数が入っている。ボスだけの数はこの列でしか分からない。<c>pN_enemy_boss</c>はC2 / C3の個体も数えるため。</remarks>
    private void AddDerived(int side)
    {
        var packed = _raw["p" + side + "_enemy_class_counts"];
        var spec = TimelineDecode.SpecOf("p" + side + "_enemy_class_counts");
        var parts = new TickValue[3][];
        for (int p = 0; p < 3; p++) parts[p] = new TickValue[_idx.Length];
        for (int i = 0; i < _idx.Length; i++)
        {
            var v = TimelineDecode.Decode(spec, packed[_idx[i]], _flags[_idx[i]]);
            if (v.IsMissing)
            {
                for (int p = 0; p < 3; p++) parts[p][i] = TickValue.Missing;
                continue;
            }
            uint word = unchecked((uint)v.AsLong);
            // 下位から8bitずつC2・C3・ボス。bit24〜31は常に0
            parts[0][i] = TickValue.Int(word & 0xFF);
            parts[1][i] = TickValue.Int((word >> 8) & 0xFF);
            parts[2][i] = TickValue.Int((word >> 16) & 0xFF);
        }
        for (int p = 0; p < 3; p++)
            _cache["p" + side + "_" + TimelineTables.DerivedFromClassCounts[p]] = parts[p];
    }

    /// <summary>何面の何ラウンド目か。どちらも1から数える。<c>stage_index</c>を読めなければ<c>Stage</c>は<c>null</c>。</summary>
    /// <remarks>
    /// <c>stage_index</c>は0から始まる（Storyの1〜9面が0〜8）。Matchでは常に9なので<c>Stage</c>に面の意味はない。
    /// <c>completed_rounds</c>は終わったラウンドの数。面が進むと0に戻る。
    /// </remarks>
    public (int? Stage, int Round) StageRound()
    {
        var st = First(Col("stage_index"));
        var cr = First(Col("completed_rounds"));
        return (st is long s ? (int)(s + 1) : null, cr is long c ? (int)(c + 1) : Index + 1);
    }

    private static long? First(TickValue[]? col)
    {
        if (col is null) return null;
        foreach (var v in col) if (!v.IsMissing) return v.AsLong;
        return null;
    }

    /// <summary>CPUが操作しているサイド（<c>pN_control</c>が1）。</summary>
    /// <remarks><c>cpu_level</c>では判定できない。人間のサイドにも前の値が残っているため。</remarks>
    public HashSet<int> CpuSides()
    {
        var outSet = new HashSet<int>();
        for (int side = 1; side <= 2; side++)
        {
            var col = Col("p" + side + "_control");
            if (col is null) continue;
            foreach (var v in col)
            {
                if (v.IsMissing || v.AsLong != 1) continue;
                outSet.Add(side);
                break;
            }
        }
        return outSet;
    }

    /// <summary>グラフに線で出す列の名前。CPUのいないサイドのCPUの列と全部が欠測の列は除く。</summary>
    public List<string> VisibleLines()
    {
        var cpu = CpuSides();
        // まとめた列から作る列は表示種の表にない
        var names = new List<string>(FieldDisplay.NamesOf("LINE"));
        for (int side = 1; side <= 2; side++)
            foreach (var suf in TimelineTables.DerivedFromClassCounts)
                names.Add("p" + side + "_" + suf);

        var outList = new List<string>();
        foreach (var name in names)
        {
            var col = Col(name);
            if (col is null) continue;
            if (name.Contains("_cpu_", StringComparison.Ordinal))
            {
                int side = FieldDisplay.SideOf(name);
                if (cpu.Count == 0 || (side != 0 && !cpu.Contains(side))) continue;
            }
            bool any = false;
            foreach (var v in col) if (!v.IsMissing) { any = true; break; }
            if (!any) continue;
            outList.Add(name);
        }
        return outList;
    }

    /// <summary>グラフの外に出す値。CPUのいないサイドのCPUの値は除く。</summary>
    public List<KeyValuePair<string, TimelineLabel>> VisibleLabels()
    {
        var cpu = CpuSides();
        var outList = new List<KeyValuePair<string, TimelineLabel>>();
        foreach (var kv in Labels)
        {
            if (kv.Key.Contains("_cpu_", StringComparison.Ordinal))
            {
                int side = FieldDisplay.SideOf(kv.Key);
                if (cpu.Count == 0 || (side != 0 && !cpu.Contains(side))) continue;
            }
            outList.Add(kv);
        }
        return outList;
    }

    /// <summary>グラフの線の値。表示の倍率を掛けてある。欠測は<c>null</c>で線をそこで切る。</summary>
    /// <remarks>スコアの線からはクリアボーナスを引く。結果画面で一度に大きな額が入るので含めるとラウンド中の変化が潰れて見えなくなるため。額はラベル（<c>clear_total</c>）に出す。</remarks>
    public double?[]? Series(string name)
    {
        var outArr = Scaled(name);
        if (outArr is null) return null;
        int side = FieldDisplay.SideOf(name);
        if (side != 0 && FieldDisplay.PairBase(name) == ScoreBase
            && ClearBonus(side) is (int start, double sub))
        {
            for (int i = start; i < outArr.Length; i++)
                if (outArr[i] is double v) outArr[i] = v - sub;
        }
        return outArr;
    }

    /// <summary>表示の倍率だけを掛けた列。クリアボーナスは引いていない。</summary>
    private double?[]? Scaled(string name)
    {
        var raw = Col(name);
        if (raw is null) return null;
        double k = FieldDisplay.Scale(name) ?? 1.0;
        var outArr = new double?[raw.Length];
        for (int i = 0; i < raw.Length; i++)
            outArr[i] = raw[i].IsMissing ? null : raw[i].AsDouble * k;
        return outArr;
    }

    private readonly Dictionary<int, (int At, double Amount)?> _clearBonus = [];

    private int? _resultEntry;
    private bool _resultEntryKnown;

    /// <summary>結果画面に入ったtick（<c>result_state</c>が初めて2になったtick）の添字。結果画面に入らなかったラウンドなら<c>null</c>。</summary>
    internal int? ResultEntry
    {
        get
        {
            if (_resultEntryKnown) return _resultEntry;
            _resultEntryKnown = true;
            var rs = Col("result_state");
            if (rs is null) return null;
            for (int i = 0; i < rs.Length; i++)
                if (!rs[i].IsMissing && rs[i].AsLong == 2) { _resultEntry = i; break; }
            return _resultEntry;
        }
    }

    /// <summary><c>clear_*</c>の列で結果画面に入ってから最初に読めた値。結果画面に入らなかったラウンドなら<c>null</c>。</summary>
    /// <remarks>ラウンドの最後の値は使わない。結果画面の後半で0に戻るラウンドがあるため。ラベルの額とスコアから引く額はどちらもこの値にそろえる。</remarks>
    internal TickValue? ValueAtResultEntry(string name)
    {
        if (ResultEntry is not int at || Col(name) is not TickValue[] col) return null;
        for (int i = at; i < col.Length; i++)
            if (!col[i].IsMissing) return col[i];
        return null;
    }

    /// <summary>このサイドのスコアに入ったクリアボーナスの額と入ったtickの添字。入っていなければ<c>null</c>。</summary>
    /// <remarks>結果画面に入ったtickのスコアが直前のtickより<c>clear_total</c>とちょうど同じだけ増えたときに入ったとみなす。どれかの値を読めなければ<c>null</c>にする。</remarks>
    private (int At, double Amount)? ClearBonus(int side)
    {
        if (_clearBonus.TryGetValue(side, out var got)) return got;
        var found = FindClearBonus(side);
        _clearBonus[side] = found;
        return found;
    }

    private (int At, double Amount)? FindClearBonus(int side)
    {
        if (ResultEntry is not int at || at < 1) return null;
        if (ValueAtResultEntry("clear_total") is not TickValue total) return null;
        var score = Scaled("p" + side + "_" + ScoreBase);
        if (score is null) return null;
        double a = total.AsDouble;
        if (a <= 0) return null;
        if (score[at - 1] is not double before || score[at] is not double after) return null;
        return after - before == a ? (at, a) : null;
    }

    /// <summary>グラフに印を付けるイベント。種類とサイドごとに1件。</summary>
    /// <remarks>カードアタックなどの発動を直接表す値はないので回数の列が増えたtickを発動とみなす。</remarks>
    public List<TimelineEvent> Events()
    {
        var outList = new List<TimelineEvent>();
        for (int side = 1; side <= 2; side++)
        {
            var hit = Col("p" + side + "_hit_kind");
            if (hit is not null)
            {
                var ts = new List<double>();
                for (int i = 0; i < hit.Length; i++)
                {
                    if (hit[i].IsMissing || (hit[i].AsLong & AnalysisTables.HitValid) == 0) continue;
                    // `hit_*`は被弾の次のtickのレコードに入る
                    int j = Math.Max(0, i - AnalysisTables.HitDelayTicks);
                    ts.Add(Seconds[j]);
                }
                if (ts.Count > 0)
                    outList.Add(new TimelineEvent
                    {
                        Key = "hit_" + side, Name = side + "P被弾", Side = side,
                        Glyph = "hit", On = true, Times = ts.ToArray(),
                    });
            }
            foreach (var (field, ja, glyph) in TimelineTables.CounterEvents)
            {
                var col = Col("p" + side + "_" + field);
                if (col is null) continue;
                // `ex_triggered`は通算の回数ではなくそのtickに発動した数
                var ts = IncreaseTimes(col, Seconds, absolute: field != "ex_triggered");
                if (ts.Count == 0) continue;
                outList.Add(new TimelineEvent
                {
                    Key = field + "_" + side, Name = side + "P " + ja, Side = side,
                    Glyph = glyph, On = false, Times = ts.ToArray(),
                });
            }
        }
        return outList;
    }

    /// <summary>グラフに出す帯（ボス・C2 / C3・CPUの状態・無敵）。</summary>
    /// <remarks>
    /// ボスがいるかは<c>pN_boss_count</c>（敵の128枠を調べて数えたボスの数）で判定する。<c>pN_enemy_boss</c>はC2 / C3の個体も数えるので使わない。
    /// ボスを送るか返した直後は記録では両サイドにボスがいるように見える。送った側の敵の配列が32フレーム更新されないため。帯では<see cref="DropCutinStale"/>で送った側を消す。
    /// </remarks>
    public List<TimelineBand> Bands()
    {
        var outList = new List<TimelineBand>();
        for (int side = 1; side <= 2; side++)
        {
            var bc = Col("p" + side + "_boss_count");
            if (bc is not null)
            {
                var on = OnOff(bc);
                on = DropCutinStale(on, side);
                outList.Add(new TimelineBand
                {
                    Name = side + "Pサイドのボス", Side = side, Key = "boss_" + side,
                    Legend = [(1, "ボス在場")],
                    Runs = Runs(on, Seconds, dropZero: true),
                });
            }
            foreach (var (suffix, ja) in TimelineTables.CountBands)
            {
                var col = Col("p" + side + "_" + suffix);
                if (col is null) continue;
                var runs = Runs(OnOff(col), Seconds, dropZero: true);
                if (runs.Count == 0) continue;
                outList.Add(new TimelineBand
                {
                    Name = side + "Pサイドの" + ja, Side = side, Key = suffix + "_" + side,
                    Legend = [(1, ja)], Runs = runs,
                });
            }
            var dm = Col("p" + side + "_cpu_dodge_mode");
            if (dm is not null && CpuSides().Contains(side))
            {
                var vals = new long?[dm.Length];
                for (int i = 0; i < dm.Length; i++) vals[i] = dm[i].IsMissing ? null : dm[i].AsLong;
                outList.Add(new TimelineBand
                {
                    Name = side + "P CPU状態", Side = side, Key = "cpu_" + side,
                    Legend = TimelineTables.DodgeModeLegend,
                    Runs = Runs(vals, Seconds, dropZero: false),
                });
            }
            var iv = Col("p" + side + "_invincible_timer");
            if (iv is not null)
            {
                // 無敵だけは欠測を0とみなす。ほかの帯では欠測の区間を空ける
                var on = new long?[iv.Length];
                for (int i = 0; i < iv.Length; i++)
                    on[i] = (!iv[i].IsMissing && iv[i].AsLong > 0) ? 1L : 0L;
                outList.Add(new TimelineBand
                {
                    Name = side + "P無敵", Side = side, Key = "inv_" + side, DefaultOff = true,
                    Legend = [(1, "無敵")],
                    Runs = Runs(on, Seconds, dropZero: true),
                });
            }
        }
        return outList;
    }

    private static long?[] OnOff(TickValue[] col)
    {
        var outArr = new long?[col.Length];
        for (int i = 0; i < col.Length; i++)
            outArr[i] = col[i].IsMissing ? null : (col[i].AsLong > 0 ? 1L : 0L);
        return outArr;
    }

    /// <summary>攻撃宣言の後の32フレームはボスを送った側の帯を消す。</summary>
    /// <remarks>
    /// <c>pN_boss_attacks</c>はNが送った回数、<c>pN_boss_count</c>はNのサイドにいるボス（相手が送ったもの）の数。
    /// 送った側の敵の配列は32フレーム更新されないのでボスの数も前の値のままになる。
    /// </remarks>
    private long?[] DropCutinStale(long?[] on, int side)
    {
        var outArr = (long?[])on.Clone();
        foreach (var field in TimelineTables.CutinFields)
        {
            var col = Col("p" + side + "_" + field);
            if (col is null || col.Length == 0) continue;
            long? prev = null;
            for (int i = 0; i < col.Length; i++)
            {
                if (col[i].IsMissing) { prev = null; continue; }
                long v = col[i].AsLong;
                if (prev is long p && v > p)
                {
                    int stop = Math.Min(outArr.Length, i + AnalysisTables.CutinFreezeFrames);
                    for (int j = i; j < stop; j++)
                        if (outArr[j] is long w && w != 0) outArr[j] = 0;
                }
                prev = v;
            }
        }
        return outArr;
    }

    /// <summary>イベントが起きた時刻（秒）。</summary>
    /// <param name="absolute"><c>true</c> = 通算の回数の列で、前のtickより増えたら1回と数える。<c>false</c> = tickごとの発生数の列で、0より大きければ1回と数える。</param>
    /// <remarks>欠測の後の最初のtickでは増えていても数えない。欠測の間のどこで起きたか分からないため。</remarks>
    internal static List<double> IncreaseTimes(TickValue[] col, double[] seconds, bool absolute)
    {
        var outList = new List<double>();
        long? prev = null;
        for (int i = 0; i < col.Length; i++)
        {
            if (col[i].IsMissing) { prev = null; continue; }
            long v = col[i].AsLong;
            if (absolute)
            {
                if (prev is long p && v > p) outList.Add(seconds[i]);
            }
            else if (v > 0)
            {
                outList.Add(seconds[i]);
            }
            prev = v;
        }
        return outList;
    }

    /// <summary>同じ値が続いた区間。欠測の区間は入れない。</summary>
    /// <param name="dropZero">値が0の区間を除くか。0か1の帯では除く。CPUの状態のように0にも意味がある帯では残す。</param>
    internal static List<TimelineRun> Runs(long?[] col, double[] seconds, bool dropZero)
    {
        var outList = new List<TimelineRun>();
        int? start = null;
        long? cur = null;
        for (int i = 0; i < col.Length; i++)
        {
            if (col[i] == cur) continue;
            if (cur is long c && start is int s && !(dropZero && c == 0))
                outList.Add(new TimelineRun(c, seconds[s], seconds[i]));
            cur = col[i];
            start = i;
        }
        if (cur is long c2 && start is int s2 && !(dropZero && c2 == 0))
            outList.Add(new TimelineRun(c2, seconds[s2], seconds[^1]));
        return outList;
    }
}

/// <summary>Layer 0の1マッチをラウンドごとに読む。</summary>
public static class TimelineReader
{
    /// <summary>1マッチのラウンドの一覧。記録がなければ空。</summary>
    /// <param name="only">読む列。省くと画面に使う列を全部読む。<c>round_frames</c>と<c>flags</c>は指定しなくても読む。</param>
    public static List<TimelineRound> LoadSession(AnalysisDb l0, long sessionId,
                                                  IEnumerable<string>? only = null)
    {
        var want = new List<string>();
        if (only is not null) want.AddRange(only);
        else
            foreach (var n in TimelineDecode.RecordFields)
                if (FieldDisplay.Kind(n) is not ("NONE" or "INTERNAL")
                    || TimelineTables.InternalRead.Contains(n, StringComparer.Ordinal)) want.Add(n);
        foreach (var must in TimelineTables.MustHave)
            if (!want.Contains(must, StringComparer.Ordinal)) want.Add(must);

        var cols = HitWindowReader.SessionColumns(l0, sessionId, new HashSet<string>(want, StringComparer.Ordinal));
        if (cols is null) return [];
        return SplitRounds(cols);
    }

    /// <summary>列をラウンドごとに分ける。切れ目は<see cref="TH09.Layer0.RoundSplit.Groups"/>が決める。</summary>
    public static List<TimelineRound> SplitRounds(Dictionary<string, uint[]> cols)
    {
        var rf = cols["round_frames"];
        var flg = cols["flags"];
        var groups = TH09.Layer0.RoundSplit.Groups(rf);
        if (groups.Count == 0) return [];

        var seq = cols.TryGetValue("seq_begin", out var sq) ? sq : null;
        // 時間軸と有効ビットの列は表示する列に入れない
        var raw = new Dictionary<string, uint[]>(cols.Count, StringComparer.Ordinal);
        foreach (var (name, col) in cols)
            if (name is not ("round_frames" or "flags")) raw[name] = col;

        var rounds = new List<TimelineRound>(groups.Count);
        for (int n = 0; n < groups.Count; n++)
        {
            var idx = groups[n];
            var frames = new long[idx.Length];
            for (int i = 0; i < idx.Length; i++) frames[i] = rf[idx[i]];
            // 通し番号は`session_hit_windows.first_seq`と比べるので値に直さない
            long first = seq is null ? -1 : seq[idx[0]];
            long last = seq is null ? -1 : seq[idx[^1]];
            rounds.Add(new TimelineRound(n, frames, raw, flg, idx, first, last));
        }
        return rounds;
    }

    /// <summary>グラフの外に出す値を作る。</summary>
    /// <remarks>ラウンドの最初の値・最後の値・増えた数のどれを使うかは列の種類で違う。初期ランクは最初に読めた<c>internal_rank</c>。</remarks>
    internal static List<KeyValuePair<string, TimelineLabel>> BuildLabels(TimelineRound round)
    {
        var outList = new List<KeyValuePair<string, TimelineLabel>>();
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        void Put(string name, TimelineLabel v)
        {
            if (at.TryGetValue(name, out int i)) outList[i] = new(name, v);
            else { at[name] = outList.Count; outList.Add(new(name, v)); }
        }

        foreach (var name in FieldDisplay.NamesOf("LABEL"))
        {
            var col = round.Col(name);
            if (col is null || col.Length == 0) continue;
            var vals = col.Where(v => !v.IsMissing).ToList();
            if (vals.Count == 0) continue;
            if (TimelineTables.CumulativeSuffix.Any(s => name.EndsWith(s, StringComparison.Ordinal)))
            {
                // ラウンドが変わっても0に戻らない回数
                Put(name, TimelineLabel.Cumulative(vals[^1].AsLong - vals[0].AsLong, vals[^1].AsLong));
            }
            else if (name.StartsWith("clear_", StringComparison.Ordinal)
                     && round.ValueAtResultEntry(name) is TickValue atEntry)
            {
                // 結果画面に入らなかったラウンドは下の`else`で最後の値を使う
                Put(name, TimelineLabel.Of(atEntry));
            }
            else
            {
                Put(name, TimelineLabel.Of(IsFinalValue(name) ? vals[^1] : vals[0]));
            }
        }

        if (round.Col("internal_rank") is TickValue[] rank)
        {
            foreach (var v in rank)
            {
                if (v.IsMissing) continue;
                Put("initial_rank", TimelineLabel.Of(v));
                break;
            }
        }
        Winner(round, Put);
        return outList;
    }

    /// <summary>ラウンドの勝者を<c>pN_wins</c>が増えたサイドから決める。引き分けや途中で終わった記録では決めない。</summary>
    /// <remarks>
    /// ゲームの<c>result_winner</c>は0 = 1P、1 = 2Pで、決着の前も0になっている。1Pの勝ちと未決着を区別できないので使わない。
    /// ラベルの<c>result_winner</c>には1 = 1P、2 = 2Pを入れる。
    /// </remarks>
    private static void Winner(TimelineRound round, Action<string, TimelineLabel> put)
    {
        var got = new Dictionary<int, long>();
        for (int side = 1; side <= 2; side++)
        {
            if (round.Col("p" + side + "_wins") is not TickValue[] raw) continue;
            var col = raw.Where(v => !v.IsMissing).ToList();
            if (col.Count == 0) continue;
            put("p" + side + "_wins", TimelineLabel.Of(col[^1]));
            got[side] = col[^1].AsLong - col[0].AsLong;
        }
        var winners = got.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList();
        if (winners.Count == 1) put("result_winner", TimelineLabel.Of(TickValue.Int(winners[0])));
        else if (got.Count > 0 || round.Col("result_winner") is not null) put("result_winner", TimelineLabel.Undecided);
    }

    private static bool IsFinalValue(string name)
        => name.StartsWith("clear_", StringComparison.Ordinal)
           || TimelineTables.FinalSuffix.Any(s => name.EndsWith(s, StringComparison.Ordinal));

    /// <summary>グラフの幅より点が多いときに点を減らす。</summary>
    /// <remarks>
    /// 横1ドットごとに最小の値と最大の値を残す。平均にするとスペルポイントやゲージの細かい上下が消えてしまう。
    /// 同じ値が2つあるときは先の点を残す。
    /// </remarks>
    public static List<(double T, double? V)> Envelope(double[] seconds, double?[] values, int width)
    {
        int n = values.Length;
        var outList = new List<(double, double?)>();
        if (width <= 0 || n <= width * 2)
        {
            for (int i = 0; i < n; i++) outList.Add((seconds[i], values[i]));
            return outList;
        }
        double step = n / (double)width;
        for (int k = 0; k < width; k++)
        {
            int a = (int)(k * step);
            int b = Math.Max((int)(k * step) + 1, (int)((k + 1) * step));
            int end = Math.Min(b, n);
            int lo = -1, hi = -1;
            for (int i = a; i < end; i++)
            {
                if (values[i] is not double v) continue;
                if (lo < 0 || v < values[lo]!.Value) lo = i;
                if (hi < 0 || v > values[hi]!.Value) hi = i;
            }
            if (lo < 0)
            {
                outList.Add((seconds[Math.Min(a, n - 1)], null));
                continue;
            }
            // 線が後戻りしないよう時刻の順に並べる
            if (seconds[lo] <= seconds[hi])
            {
                outList.Add((seconds[lo], values[lo]));
                outList.Add((seconds[hi], values[hi]));
            }
            else
            {
                outList.Add((seconds[hi], values[hi]));
                outList.Add((seconds[lo], values[lo]));
            }
        }
        return outList;
    }
}

/// <summary>グラフのデータを作るときに使う列名と名前の表。</summary>
internal static class TimelineTables
{
    /// <summary>指定がなくても読む列。ラウンドの分割と欠測の判定に使う。</summary>
    public static readonly string[] MustHave = ["round_frames", "flags"];

    /// <summary>表示はしないが計算に使うので読む列。ここにない<c>INTERNAL</c>の列は読まれない。</summary>
    public static readonly string[] InternalRead =
        ["seq_begin", "completed_rounds", "result_state", "p1_hit_kind", "p2_hit_kind"];

    /// <summary><c>pN_enemy_class_counts</c>から作る列。下位の8bitから順に並べる。</summary>
    public static readonly string[] DerivedFromClassCounts =
        Packed.Lines(AnalysisTables.DerivedFromClassCountsPacked);

    /// <summary>ラウンドの最後の値をラベルに出す列の語尾。</summary>
    public static readonly string[] FinalSuffix = Packed.Lines(AnalysisTables.FinalSuffixPacked);

    /// <summary>ラウンドが変わっても0に戻らない回数の列の語尾。</summary>
    public static readonly string[] CumulativeSuffix = Packed.Lines(AnalysisTables.CumulativeSuffixPacked);

    /// <summary>回数の列から作るイベント。</summary>
    public static readonly (string Field, string Ja, string Glyph)[] CounterEvents =
    [
        ("spell_attacks", "カードアタック", "card"),
        ("boss_attacks", "ボスアタック", "boss"),
        ("boss_reversals", "リバーサル", "rev"),
        ("ex_triggered", "Ex 発動", "ex"),
    ];

    /// <summary>増えたときに送った側の盤面が止まる回数の列。</summary>
    public static readonly string[] CutinFields = ["boss_attacks", "boss_reversals"];

    /// <summary>1以上なら帯を出す列。</summary>
    public static readonly (string Suffix, string Ja)[] CountBands =
    [
        ("c2_count", "C2"),
        ("c3_count", "C3"),
    ];

    /// <summary>CPUの状態の名前。値は<c>pN_cpu_dodge_mode</c>のまま。</summary>
    public static readonly (long Value, string Text)[] DodgeModeLegend =
    [
        (0, "詰みクイック"),
        (1, "詰み被弾"),
        (3, "棒立ち"),
    ];
}
