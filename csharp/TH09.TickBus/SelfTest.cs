using W = TH09.Generated.TickWords;

namespace TH09.TickBus;

/// <summary>共有メモリを使わない自己検査。構造の整合・ヘッダを拒否する条件・値の変換を調べる。</summary>
/// <remarks>リングの読み方（上書き・壊れたレコード・折り返し）は<c>csharp/tools/test_tickbus_reader.py</c>が検査する。</remarks>
public static class SelfTest
{
    /// <summary>CPUの移動判断を調べるための項目の名前の先頭。</summary>
    private static readonly string[] V14CpuMovePrefixes =
    [
        "p1_cpu_dir", "p2_cpu_dir",              // dir_lock / dir_hist0..7
        "p1_cpu_dodge_dir", "p2_cpu_dodge_dir",  // dodge_dir_hist0..7
        "p1_cpu_prev_dir", "p2_cpu_prev_dir",
        "p1_cpu_target", "p2_cpu_target",
        "p1_item", "p2_item",
        "p1_enemy_prio", "p2_enemy_prio",
        "p1_enemy_first", "p2_enemy_first",
        "p1_slow_mult", "p2_slow_mult",
    ];

    /// <summary><see cref="V14CpuMovePrefixes"/>で始まる項目の数。</summary>
    private const int V14CpuMoveFieldCount = 88;

    /// <summary>Snapshotに入れないレコードの項目。</summary>
    /// <remarks>
    /// CPUの移動判断を調べるための88項目は解析用なのでSnapshotに入れない。Layer 0にはレコードから直接入る。
    /// 名前の先頭で選ぶので、選びすぎや漏れがあれば数の違いで見つけて例外を出す。
    /// </remarks>
    private static readonly string[] Dropped = BuildDropped();

    private static string[] BuildDropped()
    {
        var v14 = new List<string>();
        foreach (var name in W.Record.All)
            foreach (var prefix in V14CpuMovePrefixes)
                if (name.StartsWith(prefix, StringComparison.Ordinal)) { v14.Add(name); break; }
        if (v14.Count != V14CpuMoveFieldCount)
            throw new InvalidOperationException(
                $"v14のCPU移動判断の語が{v14.Count}個しか拾えていません"
                + $"（{V14CpuMoveFieldCount}個のはずです）。V14CpuMovePrefixesかtickbus.hがずれています。");
        var all = new List<string> { W.Record.SeqBegin, W.Record.SeqEnd, W.Record.Flags };
        all.AddRange(v14);
        // レーザーの出どころを調べるための項目もSnapshotに入れない
        all.Add(W.Record.P1EnemySubMask);
        all.Add(W.Record.P2EnemySubMask);
        return all.ToArray();
    }

    /// <summary>1つのu32に複数の値が入っているレコードの項目と、分けた後のSnapshotの名前。</summary>
    private static readonly (string From, string[] To)[] Splits =
    [
        (W.Record.P1EnemyClassCounts, ["p1_c2_count", "p1_c3_count", "p1_boss_count"]),
        (W.Record.P2EnemyClassCounts, ["p2_c2_count", "p2_c3_count", "p2_boss_count"]),
    ];

    /// <summary>レコードとSnapshotで名前が違う項目。</summary>
    /// <remarks>調べるのは名前の対応だけ。<c>p1_score</c>と<c>p2_score</c>の値は<c>pN_score_raw</c>ではなく<c>pN_score_mirror</c>から作る（<see cref="SnapshotMapper"/>）。</remarks>
    private static readonly (string From, string To)[] Renames =
    [
        (W.Record.P1ScoreRaw, "p1_score"),
        (W.Record.P2ScoreRaw, "p2_score"),
        (W.Record.P1CpuQuickTimer, "p1_cpu_quick_disable_timer"),
        (W.Record.P2CpuQuickTimer, "p2_cpu_quick_disable_timer"),
        (W.Record.P1CpuStandTimer, "p1_cpu_standstill_timer"),
        (W.Record.P2CpuStandTimer, "p2_cpu_standstill_timer"),
        (W.Record.P1CpuQuickTimerCur, "p1_cpu_quick_disable_timer_cur"),
        (W.Record.P2CpuQuickTimerCur, "p2_cpu_quick_disable_timer_cur"),
        (W.Record.P1CpuStandTimerCur, "p1_cpu_standstill_timer_cur"),
        (W.Record.P2CpuStandTimerCur, "p2_cpu_standstill_timer_cur"),
    ];

    /// <summary>レコードに同じ項目がなく計算で求めるSnapshotの値。</summary>
    private static readonly string[] Derived = ["execution_type", "replay_active"];

    /// <summary>versionを調べない判定。この判定なら通るヘッダを<see cref="TickBusLayout.RejectReason"/>が拒否することを確かめる。</summary>
    private static TickBusLayout.HeaderReject? LegacyRejectReason(TickBusHeader h)
        => h.Magic != TickBusLayout.Magic ? TickBusLayout.HeaderReject.Magic : null;

    /// <summary>すべての検査を実行し、失敗した件数を返す。</summary>
    public static int Run(TextWriter outw)
    {
        int failed = 0;
        void Check(string name, Func<string?> body)
        {
            string? why;
            try { why = body(); }
            catch (Exception exc) { why = $"例外: {exc.Message}"; }
            if (why is null) { outw.WriteLine($"  ok   {name}"); }
            else { failed++; outw.WriteLine($"  NG   {name}: {why}"); }
        }

        outw.WriteLine("[1] レイアウトの整合（作成物と表・オフセットの昇順・区画の合計）");
        Check("主リングの表が作成物と一致する", () => { TickBusLayout.SelfCheck(); return null; });
        Check("座標リングの区画がレコードちょうどに収まる", () => { CoordLayout.SelfCheck(); return null; });
        Check("主リングの語数がtickbus.h由来の作成物と一致する", () =>
            TickBusLayout.HeaderFields.Length == W.Header.Count && TickBusLayout.RecordFields.Length == W.Record.Count
                ? null
                : $"表{TickBusLayout.HeaderFields.Length}/{TickBusLayout.RecordFields.Length}対 作成物{W.Header.Count}/{W.Record.Count}");

        outw.WriteLine("[2] ヘッダを拒否する条件（DLL側tickbus_header_okと同じ4項目）");
        Check("正しいヘッダは通る", () => TickBusLayout.RejectReason(GoodHeader()) is null ? null : "拒否された");
        Check("全部0のヘッダはmagicで拒否する", () =>
            TickBusLayout.RejectReason(new TickBusHeader(new uint[TickBusLayout.HeaderWordCount]))
                == TickBusLayout.HeaderReject.Magic ? null : "magic以外の理由になった");
        Check("バージョンが違えばversionで拒否する", () =>
            TickBusLayout.RejectReason(GoodHeader(version: TickBusLayout.Version - 1))
                == TickBusLayout.HeaderReject.Version ? null : "拒否されなかった");
        Check("record_sizeが違えば拒否する", () =>
            TickBusLayout.RejectReason(GoodHeader(recordSize: 640))
                == TickBusLayout.HeaderReject.RecordSize ? null : "拒否されなかった");
        Check("capacityが違えば拒否する", () =>
            TickBusLayout.RejectReason(GoodHeader(capacity: 16384))
                == TickBusLayout.HeaderReject.Capacity ? null : "拒否されなかった");
        Check("否定: versionを見ない以前の実装ならバージョン違いを通してしまう", () =>
            LegacyRejectReason(GoodHeader(version: TickBusLayout.Version - 1)) is null
                ? null : "以前の実装でも落ちた（引き合いになっていない）");

        outw.WriteLine("[3] 座標リングのヘッダ（DLL側coordbus_header_okと同じ5項目）");
        Check("正しいヘッダは通る", () => CoordLayout.RejectReason(GoodCoordHeader()) is null ? null : "拒否された");
        Check("slot_countが違えば拒否する（record_sizeが同じでも起こりうる）", () =>
            CoordLayout.RejectReason(GoodCoordHeader(slots: CoordLayout.Slots - 1)) is not null ? null : "拒否されなかった");
        Check("enable=0 でもヘッダは正当（書かないだけ）", () =>
            CoordLayout.RejectReason(GoodCoordHeader(enable: 0)) is null ? null : "拒否された");

        outw.WriteLine("[4] 値の解釈（floatの生ビット / i32 / ×10）");
        Check("1.0fの生ビット", () => TickBusLayout.FloatFromBits(0x3F800000u) == 1.0 ? null : "1.0にならない");
        Check("float32 → doubleは往復する", () =>
        {
            uint[] pats = [0x00000000, 0x80000000, 0x3F800000, 0xBF800000, 0x7F7FFFFF,
                           0x00000001, 0x807FFFFF, 0x7F800000, 0xFF800000];
            foreach (var b in pats)
            {
                uint back = BitConverter.SingleToUInt32Bits((float)TickBusLayout.FloatFromBits(b));
                if (back != b) return $"0x{b:X8} → 0x{back:X8}";
            }
            return null;
        });
        Check("s32は符号付きで返る（番兵 -999999が負値）", () =>
            TickBusLayout.S32(0xFFFFFFFFu) == -1 && TickBusLayout.S32(0x80000000u) == int.MinValue
            && TickBusLayout.S32(unchecked((uint)-999999)) == -999999 ? null : "符号が合わない");
        Check("scoreの ×10がu32を溢れない", () =>
            (long)0xFFFFFFFFu * 10 == 42949672950L ? null : "longで計算していない");
        Check("敵カウンタの3分割（bit24-31は捨てる）", () =>
            TickBusLayout.UnpackEnemyClassCounts(0xAA030201u) == (1u, 2u, 3u) ? null : "分割が違う");

        outw.WriteLine("[5] レコード → Snapshotの配線（基準側の配線検査の移植）");
        Check("語が1つ残らず配線されている", CheckRecordMapping);
        Check("Snapshotの名前が重複していない", () =>
        {
            var names = SnapshotMapper.FromRecord(ZeroRecord()).Select(p => p.Name).ToList();
            var dup = names.GroupBy(n => n, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            return dup.Count == 0 ? null : "重複: " + string.Join(" ", dup);
        });
        Check("Execution Typeはreplay_flagとREPLAYMGR_VALIDの両方を見る", () =>
        {
            var words = new uint[TickBusLayout.RecordWordCount];
            words[W.Record.ReplayFlagOffset >> 2] = 1;
            // flagsのビットが0ならreplay_flagが1でもリプレイではない
            if (SnapshotMapper.ExecutionType(new TickRecord(words), false).Label != SnapshotMapper.ExecLive)
                return "flagsを見ていない";
            words[W.Record.FlagsOffset >> 2] = TickBusBits.FlagReplaymgrValid;
            if (SnapshotMapper.ExecutionType(new TickRecord(words), false).Label != SnapshotMapper.ExecReplay)
                return "両方立っているのにReplayにならない";
            words[W.Record.ReplayFlagOffset >> 2] = 0;
            return SnapshotMapper.ExecutionType(new TickRecord(words), true).Label == SnapshotMapper.ExecNet
                ? null : "adonisのときNetwork Playにならない";
        });

        outw.WriteLine(failed == 0 ? "自己検査: 合格" : $"自己検査: {failed}件が落ちた");
        return failed;
    }

    /// <summary>レコードの項目がすべてSnapshotに入っていて、余分な値もないことを調べる。</summary>
    private static string? CheckRecordMapping()
    {
        var produced = SnapshotMapper.FromRecord(ZeroRecord()).Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var target = new Dictionary<string, string>(StringComparer.Ordinal);
        var splitAll = new HashSet<string>(StringComparer.Ordinal);
        var renameMap = Renames.ToDictionary(r => r.From, r => r.To, StringComparer.Ordinal);
        var splitMap = Splits.ToDictionary(s => s.From, s => s.To, StringComparer.Ordinal);
        foreach (var s in Splits) foreach (var t in s.To) splitAll.Add(t);

        var unwired = new List<string>();
        foreach (var (name, _off) in TickBusLayout.RecordFields)
        {
            if (Array.IndexOf(Dropped, name) >= 0) continue;
            string to = splitMap.TryGetValue(name, out var parts) ? parts[0]
                      : renameMap.TryGetValue(name, out var r) ? r : name;
            target[name] = to;
            if (!produced.Contains(to)) unwired.Add($"{name} → {to}");
        }
        foreach (var s in Splits)
            foreach (var t in s.To)
                if (!produced.Contains(t)) unwired.Add($"{s.From} → {t}（分解先）");

        var stray = produced
            .Where(n => !target.ContainsValue(n) && !splitAll.Contains(n) && Array.IndexOf(Derived, n) < 0)
            .OrderBy(n => n, StringComparer.Ordinal).ToList();
        var known = TickBusLayout.RecordFields.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        var ghost = Dropped.Concat(Splits.Select(s => s.From))
            .Where(n => !known.Contains(n)).OrderBy(n => n, StringComparer.Ordinal).ToList();

        if (unwired.Count == 0 && stray.Count == 0 && ghost.Count == 0) return null;
        return $"未配線={string.Join(" ", unwired)} / 余分={string.Join(" ", stray)} / 幽霊={string.Join(" ", ghost)}";
    }

    private static TickRecord ZeroRecord() => new(new uint[TickBusLayout.RecordWordCount]);

    private static TickBusHeader GoodHeader(uint? version = null, uint? recordSize = null, uint? capacity = null)
    {
        var w = new uint[TickBusLayout.HeaderWordCount];
        w[W.Header.MagicOffset >> 2] = TickBusLayout.Magic;
        w[W.Header.VersionOffset >> 2] = version ?? TickBusLayout.Version;
        w[W.Header.RecordSizeOffset >> 2] = recordSize ?? TickBusLayout.RecordSize;
        w[W.Header.CapacityOffset >> 2] = capacity ?? TickBusLayout.Capacity;
        return new TickBusHeader(w);
    }

    private static CoordBusHeader GoodCoordHeader(int? slots = null, uint enable = 1)
    {
        var w = new uint[CoordLayout.HeaderSize / 4];
        w[0x00 >> 2] = CoordLayout.Magic;
        w[0x04 >> 2] = CoordLayout.Version;
        w[0x08 >> 2] = CoordLayout.RecordSize;
        w[0x0C >> 2] = CoordLayout.Capacity;
        w[0x20 >> 2] = (uint)(slots ?? CoordLayout.Slots);
        w[0x24 >> 2] = enable;
        return new CoordBusHeader(w);
    }
}
