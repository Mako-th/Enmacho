using Microsoft.Data.Sqlite;
using TH09.Layer0;
using TH09.Record.Generated;

namespace TH09.Record;

/// <summary>マッチの有効なtickを面とラウンドごとの区間に切り分ける。</summary>
/// <remarks>
/// 区切りは次の順に調べる:
/// 1. 最初のtickからラウンド1を始める
/// 2. <c>completed_rounds</c>が増えたtickでラウンドを終える
/// 3. <c>result_state</c>が1から0になり<c>round_frames</c>が小さくなったら次のラウンドを始める。Storyのコンティニュー（<see cref="NewGameRule.IsStoryContinue"/>）も同じ
/// 4. Story / Extraで<c>stage_index</c>が変わったら次の面のラウンド1を始める
/// 次のラウンドがあるかは<see cref="MonitorRules.MoreRoundsToPlay"/>で調べる。勝ち数の条件はモードで違う。Storyでは負けても同じ面の次のラウンドがある。
/// 同じ面の同じラウンドが複数の区間に分かれることもある。
/// </remarks>
public static class RoundRanges
{
    /// <summary>Layer 0から読む列。1列でも欠けていれば<see cref="LoadColumns"/>が例外にする。</summary>
    /// <remarks>区間の切り分けに使うのは<c>flags</c>から<c>rounds_required</c>までの9列。残りは<see cref="RoundMetrics"/>の集計に使う。</remarks>
    public static readonly string[] Cols =
    [
        "flags", "mode", "stage_index", "completed_rounds", "round_frames", "result_state",
        "p1_wins", "p2_wins", "rounds_required",
        "p1_spell_points", "p2_spell_points", "p1_boss_type", "p2_boss_type",
    ];

    private static readonly HashSet<string> WantedCols = new(Cols, StringComparer.Ordinal);

    /// <summary>有効なtickだけの列の値。<see cref="Cols"/>のうち<c>flags</c>以外の列が入る。</summary>
    public sealed class Arrays
    {
        public required uint[] Mode { get; init; }
        public required uint[] StageIndex { get; init; }
        public required uint[] CompletedRounds { get; init; }
        public required uint[] RoundFrames { get; init; }
        public required uint[] ResultState { get; init; }
        public required uint[] P1Wins { get; init; }
        public required uint[] P2Wins { get; init; }
        public required uint[] RoundsRequired { get; init; }
        public required uint[] P1SpellPoints { get; init; }
        public required uint[] P2SpellPoints { get; init; }
        public required uint[] P1BossType { get; init; }
        public required uint[] P2BossType { get; init; }

        public int Count => RoundFrames.Length;
    }

    /// <summary>面とラウンドの番号（どちらも1から）。Match（<c>mode</c>が2）には面がないので<c>StageNumber</c>は<c>null</c>。</summary>
    public sealed record RoundKey(long? StageNumber, long RoundNumber);

    /// <summary>1つの区間。有効なtickの添字で<c>Start</c>から<c>Stop</c>の1つ前まで。</summary>
    public readonly record struct Span(int Start, int Stop);

    /// <summary>1つの区間にマッチと面とラウンドの番号を付けたもの。診断の出力に使う。</summary>
    public sealed record Entry(long SessionId, long? StageNumber, long RoundNumber, int Start, int Stop);

    /// <summary><c>stages.stage_number</c>の値。<c>stage_index</c>は0からなので1を足す。Match（<paramref name="mode"/>が2）は<c>null</c>。</summary>
    public static long? StageNumberOf(long mode, long stageIndex) => mode is 0 or 1 ? stageIndex + 1 : null;


    /// <summary>有効なtickを面とラウンドごとの区間に切り分ける。並びは始まった順。</summary>
    /// <remarks>同じtickでラウンドが終わって面も変わることがある。そのため候補を調べる3つの<c>if</c>は<c>else if</c>にしない。順番も変えない。後の<c>if</c>は前の<c>if</c>が変えた<c>start</c>と<c>key</c>を使う。</remarks>
    public static List<(RoundKey Key, List<Span> Parts)> Compute(Arrays a)
    {
        var order = new List<RoundKey>();
        var outMap = new Dictionary<RoundKey, List<Span>>();
        int n = a.Count;
        if (n == 0) return [];

        var mode = a.Mode; var si = a.StageIndex; var cr = a.CompletedRounds;
        var rf = a.RoundFrames; var rs = a.ResultState;
        var p1w = a.P1Wins; var p2w = a.P2Wins; var rr = a.RoundsRequired;

        var ends = new HashSet<int>();
        var nexts = new HashSet<int>();
        var stages = new HashSet<int>();
        for (var i = 1; i < n; i++)
        {
            if (cr[i] > cr[i - 1]) ends.Add(i);
            if ((rs[i - 1] == 1 && rs[i] == 0 && rf[i] < rf[i - 1] && si[i] == si[i - 1])
                || NewGameRule.IsStoryContinue(mode[i], rs[i - 1], rs[i], rf[i - 1], rf[i],
                                               si[i - 1], si[i], p1w[i - 1], p2w[i - 1])) nexts.Add(i);
            if (si[i] != si[i - 1]) stages.Add(i);
        }

        int? start = 0;
        var resume = 0;
        var key = new RoundKey(StageNumberOf(mode[0], si[0]), 1);

        // 今のラウンドの区間を`stop`の手前で閉じる。次のラウンドが始まらないまま続いたtick（`start`がnull）は前に閉じた所（`resume`）からの区間として同じラウンドに足す
        void Close(int stop)
        {
            var lo = start ?? resume;
            if (stop <= lo) return;
            if (!outMap.TryGetValue(key, out var list))
            {
                list = [];
                outMap[key] = list;
                order.Add(key);
            }
            list.Add(new Span(lo, stop));
        }

        var all = new SortedSet<int>();
        foreach (var i in ends) all.Add(i);
        foreach (var i in nexts) all.Add(i);
        foreach (var i in stages) all.Add(i);

        foreach (var i in all)
        {
            if (ends.Contains(i))
            {
                Close(i + 1); // 増えたtickまでをこのラウンドに入れる
                start = null;
                resume = i + 1;
            }
            if (nexts.Contains(i) && MonitorRules.MoreRoundsToPlay(mode[i], p1w[i], p2w[i], rr[i]))
            {
                if (start is not null) Close(i);
                start = i;
                key = new RoundKey(StageNumberOf(mode[i], si[i]), (long)cr[i] + 1);
            }
            if (stages.Contains(i) && mode[i] is 0 or 1 && si[i] <= 8)
            {
                if (start is not null) Close(i);
                start = i;
                key = new RoundKey(StageNumberOf(mode[i], si[i]), 1);
            }
        }
        if (start is not null) Close(n); // 途中で終わったラウンド

        return order.Select(k => (k, outMap[k])).ToList();
    }

    public static List<Entry> Flatten(long sessionId, List<(RoundKey Key, List<Span> Parts)> ranges)
    {
        var list = new List<Entry>();
        foreach (var (k, parts) in ranges)
            foreach (var span in parts)
                list.Add(new Entry(sessionId, k.StageNumber, k.RoundNumber, span.Start, span.Stop));
        return list;
    }


    /// <summary>1つのマッチの列を読み、有効なtick（<see cref="RecordLabels.RequiredFlags"/>が全部立っているもの）だけを返す。</summary>
    /// <returns>1件もなければ<c>Data</c>は<c>null</c>で<c>Why</c>に理由が入る。</returns>
    public static (Arrays? Data, string? Why) LoadColumns(SqliteConnection layer0, long sessionId)
    {
        var parts = new Dictionary<string, List<uint[]>>(StringComparer.Ordinal);
        foreach (var name in Cols) parts[name] = [];
        long total = 0;

        foreach (var seg in SegmentReader.SegmentsOf(layer0, sessionId))
        {
            // tickが0件の行には`blob`がない
            if (seg.TickCount == 0) continue;
            var cols = seg.Decode(WantedCols);
            foreach (var name in Cols) parts[name].Add(cols[name]);
            total += seg.TickCount;
        }
        if (total == 0) return (null, "Layer 0に生tickが無い");

        var concatenated = new Dictionary<string, uint[]>(StringComparer.Ordinal);
        foreach (var name in Cols) concatenated[name] = Concat(parts[name]);

        var flags = concatenated["flags"];
        var mask = new bool[flags.Length];
        var liveCount = 0;
        for (var i = 0; i < flags.Length; i++)
        {
            if ((flags[i] & RecordLabels.RequiredFlags) != RecordLabels.RequiredFlags) continue;
            mask[i] = true;
            liveCount++;
        }
        if (liveCount == 0) return (null, "players/statsが有効なtickが1つも無い");

        var result = new Arrays
        {
            Mode = Filter(concatenated["mode"], mask, liveCount),
            StageIndex = Filter(concatenated["stage_index"], mask, liveCount),
            CompletedRounds = Filter(concatenated["completed_rounds"], mask, liveCount),
            RoundFrames = Filter(concatenated["round_frames"], mask, liveCount),
            ResultState = Filter(concatenated["result_state"], mask, liveCount),
            P1Wins = Filter(concatenated["p1_wins"], mask, liveCount),
            P2Wins = Filter(concatenated["p2_wins"], mask, liveCount),
            RoundsRequired = Filter(concatenated["rounds_required"], mask, liveCount),
            P1SpellPoints = Filter(concatenated["p1_spell_points"], mask, liveCount),
            P2SpellPoints = Filter(concatenated["p2_spell_points"], mask, liveCount),
            P1BossType = Filter(concatenated["p1_boss_type"], mask, liveCount),
            P2BossType = Filter(concatenated["p2_boss_type"], mask, liveCount),
        };
        return (result, null);
    }

    private static uint[] Concat(List<uint[]> chunks)
    {
        var total = 0;
        foreach (var c in chunks) total += c.Length;
        var outArr = new uint[total];
        var at = 0;
        foreach (var c in chunks) { c.CopyTo(outArr, at); at += c.Length; }
        return outArr;
    }

    private static uint[] Filter(uint[] src, bool[] mask, int liveCount)
    {
        var outArr = new uint[liveCount];
        var j = 0;
        for (var i = 0; i < src.Length; i++)
            if (mask[i]) outArr[j++] = src[i];
        return outArr;
    }
}
