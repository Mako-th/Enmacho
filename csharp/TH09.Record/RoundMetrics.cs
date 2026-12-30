using System.Globalization;
using Microsoft.Data.Sqlite;
using TH09.Record.Generated;

namespace TH09.Record;

/// <summary>1ラウンドの集計（<c>round_metrics</c>の列）を<see cref="RoundRanges"/>で切り分けたtickから作る。</summary>
/// <remarks>
/// Layer 0と本体DB（<c>rounds</c> / <c>stages</c>）を読むだけでDBには書かない。
/// 計算のしかたを変えるときは<c>RecordLabels.RoundMetricsAnalysisVersion</c>を上げて全部の行を作り直す。上げないと計算の違う行が同じバージョンのまま混ざる。
/// </remarks>
public static class RoundMetrics
{

    /// <summary>1P側か2P側の集計結果。</summary>
    public sealed record SideResult(long SpellPointsTotal, long BossPresentTicks);

    /// <summary><paramref name="side"/>（1か2）の側の1ラウンドを集計する。</summary>
    /// <remarks>1つのラウンドが複数の区間に分かれることがある。区間ごとに計算した値を足す。前の区間の最後のtickと次の区間の最初のtickは比べない。</remarks>
    public static SideResult SideMetricsOf(RoundRanges.Arrays a, IReadOnlyList<RoundRanges.Span> parts, int side)
    {
        var (spellPoints, bossType) = side switch
        {
            1 => (a.P1SpellPoints, a.P1BossType),
            2 => (a.P2SpellPoints, a.P2BossType),
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, "sideは1か2だけ"),
        };

        long spellPointsTotal = 0, bossPresentTicks = 0;
        foreach (var part in parts)
        {
            // スペルポイントが減る直前の値を足す（リセットされるまでに溜めた量の合計）
            for (var i = part.Start + 1; i < part.Stop; i++)
            {
                if (spellPoints[i] < spellPoints[i - 1]) spellPointsTotal += spellPoints[i - 1];
            }

            // 本物のボスがいるtick（boss_type 3）。`enemy_boss`はC2とC3の敵も含むので使わない
            for (var i = part.Start; i < part.Stop; i++) if (bossType[i] == 3) bossPresentTicks++;
        }
        return new SideResult(spellPointsTotal, bossPresentTicks);
    }

    /// <summary>面とラウンドの番号から<c>round_record_id</c>を求める表を作る。</summary>
    /// <returns>表と、番号が重複していて使わなかった行の数。重複したときは<c>round_record_id</c>の小さい方を使う。</returns>
    public static (Dictionary<RoundRanges.RoundKey, long> Map, int Duplicates) RoundIdMap(
        SqliteConnection mainDb, long sessionId)
    {
        var map = new Dictionary<RoundRanges.RoundKey, long>();
        var dup = 0;
        using var cmd = mainDb.CreateCommand();
        cmd.CommandText = "SELECT r.round_record_id,s.stage_number,r.round_number FROM rounds r"
                         + " LEFT JOIN stages s ON s.stage_record_id=r.stage_record_id"
                         + " WHERE r.session_id=$0 ORDER BY r.round_record_id";
        cmd.Parameters.AddWithValue("$0", sessionId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var rid = r.GetInt64(0);
            long? sn = r.IsDBNull(1) ? null : r.GetInt64(1);
            var rn = r.GetInt64(2);
            var key = new RoundRanges.RoundKey(sn, rn);
            if (!map.TryAdd(key, rid)) dup++;
        }
        return (map, dup);
    }

    /// <summary>1ラウンドの列の値を作る。鍵は<see cref="RecordLabels.RoundMetricsColumns"/>の列名。</summary>
    public static Dictionary<string, object?> BuildRowValues(RoundRanges.Arrays a,
        IReadOnlyList<RoundRanges.Span> parts)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["analysis_version"] = (long)RecordLabels.RoundMetricsAnalysisVersion,
        };
        foreach (var side in new[] { 1, 2 })
        {
            var m = SideMetricsOf(a, parts, side);
            var p = "p" + side.ToString(CultureInfo.InvariantCulture) + "_";
            values[p + "spell_points_total"] = m.SpellPointsTotal;
            values[p + "boss_present_ticks"] = m.BossPresentTicks;
        }
        return values;
    }
}
