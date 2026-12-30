using System.Globalization;
using Microsoft.Data.Sqlite;
using TH09.Layer0;
using TH09.Record.Generated;

namespace TH09.Record;

/// <summary>合成したtickで検査している条件が実際の記録に何件あるかを数える（<c>th09_record --count-paths</c>）。</summary>
/// <remarks>
/// <see cref="SyntheticTicks"/>は実際の記録では通らない処理を検査するためにある。本当に通らないかをLayer 0の全tickを読んで調べる。
/// 数えるのは1つのtickだけで決まる条件。前後のtickとの組み合わせで決まる条件は数えていないので「0件だった」と言ってはいけない。
/// 古い<c>record_version</c>のtickには項目がないことがある。0とは読まずに<see cref="Count.NoWord"/>で別に数える。
/// Layer 0は読み取り専用で開く（<see cref="TickReplay.OpenLayer0"/>）。
/// </remarks>
public static class PathCounts
{
    /// <summary>数える条件。</summary>
    /// <param name="Name">同じ条件を検査する<see cref="SyntheticTicks"/>の名前。</param>
    /// <param name="Words">条件に使う項目。1つでも入っていない区間は<see cref="Count.NoWord"/>に数える。</param>
    /// <param name="Hit">条件に当てはまるか。<paramref name="Words"/>の順に並んだ値の配列とtickの位置を渡す。</param>
    /// <param name="Why">条件の説明。</param>
    public sealed record Probe(string Name, string[] Words, Func<uint[][], int, bool> Hit, string Why);

    /// <summary>floatの特殊な値（-0.0・非正規化数・NaN・無限大）か。</summary>
    private static bool OddFloat(uint bits)
    {
        var exp = (bits >> 23) & 0xFF;
        var man = bits & 0x7FFFFF;
        if (bits == 0x8000_0000u) return true;
        if (exp == 0 && man != 0) return true;
        return exp == 0xFF;
    }

    /// <summary>数える条件の一覧。</summary>
    public static readonly Probe[] Probes =
    [
        new("pause_used", ["pause_used"], (c, i) => c[0][i] != 0,
            "生のpause_usedが0でないtick（rounds.pause_usedが1になるかは別。そちらは実DB 4,178ラウンド全部0）"),
        new("知らないid", ["p1_character", "p2_character"],
            (c, i) => c[0][i] >= (uint)RecordLabels.Characters.Length
                   || c[1][i] >= (uint)RecordLabels.Characters.Length,
            "表に無いキャラid（Unknown(値) になる）"),
        new("知らないid / BGM", ["battle_bgm_id"],
            (c, i) => !MonitorRules.ValidBgmId(c[0][i]),
            "0〜13の外のBGM id"),
        new("u32_上半分", ["p1_life_raw", "p2_life_raw"],
            (c, i) => (c[0][i] & 0x8000_0000u) != 0 || (c[1][i] & 0x8000_0000u) != 0,
            "2^31以上のu32（符号を付けると負に化ける値）"),
        new("float_端", ["p1_gauge", "p2_gauge"],
            (c, i) => OddFloat(c[0][i]) || OddFloat(c[1][i]),
            "-0.0 / 非正規化数 / NaN / 無限大のゲージ"),
    ];

    /// <summary>1つの条件の結果。</summary>
    /// <param name="Hits">当てはまったtickの数。</param>
    /// <param name="Sessions">当てはまるtickがあったマッチの数。</param>
    /// <param name="Examples">そのマッチの<c>session_id</c>（小さい順に20件まで）。</param>
    /// <param name="NoWord">項目がなくて調べられなかったtickの数。</param>
    public sealed record Count(string Name, long Hits, int Sessions, long NoWord,
                               IReadOnlyList<long> Examples, string Why);

    /// <summary>Layer 0のtickを1回読んで数える。</summary>
    /// <param name="sessions">数える<c>session_id</c>。<c>null</c> = 全部。</param>
    /// <returns>条件ごとの結果、読んだtickの数、<see cref="TickReplay.RequiredFlags"/>がそろったtickの数、マッチの数。</returns>
    public static (List<Count> Counts, long Ticks, long Valid, int Sessions)
        Scan(SqliteConnection layer0, IReadOnlyList<long>? sessions, Action<string>? progress = null)
    {
        var ids = sessions ?? TickReplay.Sessions(layer0);
        var need = new HashSet<string>(StringComparer.Ordinal) { "flags" };
        foreach (var p in Probes) foreach (var w in p.Words) need.Add(w);

        var hits = new long[Probes.Length];
        var noWord = new long[Probes.Length];
        var seen = new HashSet<long>[Probes.Length];
        for (var k = 0; k < Probes.Length; k++) seen[k] = [];
        long ticks = 0, valid = 0;
        var done = 0;

        foreach (var sid in ids)
        {
            foreach (var seg in SegmentReader.SegmentsOf(layer0, sid))
            {
                if (seg.TickCount == 0) continue;
                var cols = seg.Decode(need);
                var have = new Dictionary<string, uint[]>(StringComparer.Ordinal);
                foreach (var kv in cols) have[kv.Key] = kv.Value;
                if (!have.TryGetValue("flags", out var flags))
                    throw new InvalidDataException($"session={sid} にflagsがありません");

                var n = seg.TickCount;
                ticks += n;
                for (var i = 0; i < n; i++)
                    if ((flags[i] & TickReplay.RequiredFlags) == TickReplay.RequiredFlags) valid++;

                for (var k = 0; k < Probes.Length; k++)
                {
                    var p = Probes[k];
                    var got = new uint[p.Words.Length][];
                    var missing = false;
                    for (var w = 0; w < p.Words.Length; w++)
                    {
                        if (have.TryGetValue(p.Words[w], out var col)) got[w] = col;
                        else { missing = true; break; }
                    }
                    if (missing) { noWord[k] += n; continue; }
                    for (var i = 0; i < n; i++)
                    {
                        // フラグがそろっていないtickはStateMachineに渡されないので数えない
                        if ((flags[i] & TickReplay.RequiredFlags) != TickReplay.RequiredFlags) continue;
                        if (!p.Hit(got, i)) continue;
                        hits[k]++;
                        seen[k].Add(sid);
                    }
                }
            }
            done++;
            if (progress is not null && done % 100 == 0)
                progress($"  {done}/{ids.Count}マッチ（{ticks}tick）");
        }

        var counts = new List<Count>();
        for (var k = 0; k < Probes.Length; k++)
            counts.Add(new Count(Probes[k].Name, hits[k], seen[k].Count, noWord[k],
                                 [.. seen[k].Order().Take(20)], Probes[k].Why));
        return (counts, ticks, valid, ids.Count);
    }
}
