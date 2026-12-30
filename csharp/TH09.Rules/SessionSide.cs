using TH09.Record.Generated;

namespace TH09.Rules;

/// <summary>マッチの種類。統計とベストはこの区分ごとに分ける。</summary>
/// <remarks>自分の側が決まらないマッチにも必ず付く。側が決まらなかった件数を区分ごとに数えられるようにするため。</remarks>
public enum SessionBucket
{
    /// <summary>StoryとExtra。</summary>
    Story,

    /// <summary>Adonisのネット対戦。</summary>
    Net,

    /// <summary>HiganRToolのネット対戦。紐付いたリプレイに<c>replay_marks.status = 'net'</c>の印があるもの。</summary>
    Higan,

    /// <summary>対CPUのMatch。</summary>
    Cpu,

    /// <summary>同じPCでの対人戦。ほかの区分に当てはまらないMatchもここに入る。</summary>
    Local,
}

public sealed record OwnNameCount(string Name, int Count);

/// <summary>リプレイから集めた自分の名前。</summary>
/// <param name="Keep">自分の判定に使う名前。件数の多い順。</param>
/// <param name="Drop">相手の名前としても出てくるので判定に使わない名前。使うと相手を自分と間違えて勝敗が逆になる。</param>
/// <param name="MyName">最も多く使われている名前。<see cref="Keep"/>が空なら<c>null</c>。</param>
public sealed record OwnNames(IReadOnlyList<OwnNameCount> Keep, IReadOnlyList<OwnNameCount> Drop,
                              string? MyName)
{
    public IReadOnlyList<string> Names => _names ??= Keep.Select(x => x.Name).ToArray();

    private string[]? _names;
}

/// <summary>マッチの区分と自分の側（1Pか2P）を決める。</summary>
/// <remarks>
/// Adonisのメモリにある2人の情報は1Pと2Pの順ではない。<c>adonis2+0x3D438</c>が自分で<c>+0x3D640</c>が相手なので側の判定には使えない。
/// Adonisの対戦で1Pと2Pのどちらが自分かが分かるのはリプレイの自動保存先のパスと<c>session_net_play.seat</c>だけ。
/// </remarks>
public static class SessionSide
{
    /// <summary>区分を表す固定の文字列。画面の言語では変わらない。</summary>
    public static string Text(SessionBucket bucket) => bucket switch
    {
        SessionBucket.Story => RecordLabels.BucketStory,
        SessionBucket.Net => RecordLabels.BucketNet,
        SessionBucket.Higan => RecordLabels.BucketHigan,
        SessionBucket.Cpu => RecordLabels.BucketCpu,
        SessionBucket.Local => RecordLabels.BucketLocal,
        _ => throw new ArgumentOutOfRangeException(nameof(bucket)),
    };

    /// <summary>マッチの区分を決める。</summary>
    /// <param name="source">紐付いたリプレイの<c>replays.source</c>。リプレイがなければ<c>null</c>。</param>
    /// <param name="p1Control"><c>session_metadata.p1_control</c>。1 = CPU。</param>
    /// <param name="higanMark">紐付いたリプレイにHiganRToolのネット対戦の印があるか。HiganRToolのリプレイは<c>source</c>が通常のリプレイと同じなのでこの印で見分ける。</param>
    public static SessionBucket Bucket(long? gameMode, string? source, string? execType,
                                       long? p1Control, long? p2Control, bool higanMark)
    {
        if (gameMode is 0 or 1) return SessionBucket.Story;
        // 両方を見る。実際の対戦にはsourceがなく、リプレイの再生ではexecution_typeが別の値になる
        if (source == RecordLabels.NetSource || execType == RecordLabels.NetExec) return SessionBucket.Net;
        if (p1Control == RecordLabels.ControlCpu || p2Control == RecordLabels.ControlCpu)
            return SessionBucket.Cpu;
        // HiganRToolのネット対戦は必ず対人なので対CPUの判定を先にする。リプレイの紐付けは更新時刻からの推測のことがあるので、対CPUのマッチに間違って付いた印は無視する
        if (higanMark) return SessionBucket.Higan;
        return SessionBucket.Local;
    }

    /// <summary>リプレイを再生した記録か。走査で作ったマッチも含む。</summary>
    public static bool IsReplayPlayback(string? execType) => execType == RecordLabels.ExecReplay;

    /// <summary>マッチの自分の側（1か2）と、自分のプレイか、側が仮の判定かを返す。</summary>
    /// <remarks>
    /// 側は次の順に調べて最初に決まったものを使う。
    /// 1. <c>own_override</c>が1か2（利用者が手で決めた側）
    /// 2. プレイヤー名（<see cref="SideByName"/>）
    /// 3. <c>own_override</c>が<c>NULL</c>で<c>owner_side</c>が1か2（登録時の自動判定）
    /// 4. 片方だけがCPUなら人が操作している側
    /// 5. <c>session_net_play.seat</c>（ネット対戦をその場で記録したときの席）
    /// 6. その場で記録したAdonisのネット対戦でリプレイの紐付けもなければ1P。これだけが仮の判定で画面に「仮」と出す
    /// どれでも決まらなければ<c>null</c>を返す。このマッチは集計から外れる。
    /// 自分のプレイかは側とは別に決める。その場で記録したプレイはすべて自分のプレイとする。
    /// リプレイの再生は紐付いたリプレイが自分のもの（<see cref="ReplayOwn.Of"/>）のときだけ自分のプレイとする。紐付けのない再生は他人のリプレイの再生か途中で終わった走査の残りなので含めない。
    /// </remarks>
    /// <param name="ignoreCase">名前の大文字と小文字を区別しないか（設定の<c>own_name_ignore_case</c>）。</param>
    /// <param name="partial">名前の部分一致も認めるか（設定の<c>own_name_partial_match</c>）。</param>
    public static (int? Side, bool Own, bool Provisional) Of(
        long? ownOverride, long? ownerSide, string? p1Name, string? p2Name, IReadOnlyList<string> names,
        long? replayId, long? p1Control, long? p2Control, long? seat, string? execType,
        bool ignoreCase = true, bool partial = true)
    {
        var byName = SideByName(p1Name, p2Name, names, ignoreCase, partial);
        var (replayOwn, replaySide) = ReplayOwn.Of(ownOverride, ownerSide);
        // own_overrideが0（他人）でも側は決める。他人のプレイの記録も見られるようにするため
        long? side = ownOverride is 1 or 2 ? ownOverride : byName ?? replaySide;
        var hasReplay = replayId is not null;
        // 側ではなく所有で判定する。側が不明でも自分のリプレイなら自分のプレイ
        var own = !IsReplayPlayback(execType) || (hasReplay && replayOwn);
        if (side is 1 or 2) return ((int)side.Value, own, false);

        // Story / Extraと対CPUのMatchはここで決まる
        int? human = null;
        var humans = 0;
        if (p1Control != RecordLabels.ControlCpu) { human = 1; humans++; }
        if (p2Control != RecordLabels.ControlCpu) { human = 2; humans++; }
        if (humans == 1) return (human, own, false);

        // 0（席が決まっていない）は1Pとみなさない
        if (seat == RecordLabels.NetSeatLocalIsP1) return (1, own, false);
        if (seat == RecordLabels.NetSeatLocalIsP2) return (2, own, false);

        if (!hasReplay && execType == RecordLabels.NetExec) return (1, own, true);
        return (null, own, false);
    }

    /// <summary>プレイヤー名から自分の側を決める。どちらも自分の名前でなければ<c>null</c>。</summary>
    /// <remarks>
    /// <paramref name="p1Name"/>と<paramref name="p2Name"/>はリプレイの中身ではなく、親フォルダの名前<c>A vs B</c>を分けたもの。<c>A</c>が1P。
    /// 完全一致を先に調べる。相手の名前に自分の名前が含まれていても相手を自分と間違えないため。両側とも一致したら1Pにする。
    /// </remarks>
    /// <param name="ignoreCase">大文字と小文字を区別しないか。</param>
    /// <param name="partial">部分一致も認めるか。</param>
    public static int? SideByName(string? p1Name, string? p2Name, IReadOnlyList<string> names,
                                  bool ignoreCase = true, bool partial = true)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.Count == 0 || !names.Any(n => !string.IsNullOrWhiteSpace(n))) return null;
        if (NameHit(p1Name, names, ignoreCase, partial: false)) return 1;
        if (NameHit(p2Name, names, ignoreCase, partial: false)) return 2;
        if (!partial) return null;
        if (NameHit(p1Name, names, ignoreCase, partial)) return 1;
        if (NameHit(p2Name, names, ignoreCase, partial)) return 2;
        return null;
    }

    /// <summary>自分の側が分かっているリプレイから、自分が使った名前を数える。</summary>
    /// <remarks>表記の違う名前は1つにまとめずに別の名前として数える。</remarks>
    public static OwnNames TallyOwnNames(
        IEnumerable<(string? P1Name, string? P2Name, long? OwnerSide, long? OwnOverride)> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var mine = new Dictionary<string, int>(StringComparer.Ordinal);
        var theirs = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (p1, p2, ownerSide, ov) in rows)
        {
            // 自分のリプレイでも側が不明ならどちらの名前が自分か分からないので数えない
            var (own, side) = ReplayOwn.Of(ov, ownerSide);
            if (!own || side is null) continue;
            Bump(mine, side == 1 ? p1 : p2);
            Bump(theirs, side == 1 ? p2 : p1);
        }

        var keep = mine.Where(kv => !theirs.ContainsKey(kv.Key))
                       .Select(kv => new OwnNameCount(kv.Key, kv.Value)).ToList();
        var drop = mine.Where(kv => theirs.ContainsKey(kv.Key))
                       .Select(kv => new OwnNameCount(kv.Key, kv.Value)).ToList();
        keep.Sort(ByCount);
        drop.Sort(ByCount);
        return new OwnNames(keep, drop, keep.Count > 0 ? keep[0].Name : null);

        static void Bump(Dictionary<string, int> bag, string? raw)
        {
            if (raw is null) return;
            var v = raw.Trim();
            if (v.Length == 0) return;
            bag[v] = bag.TryGetValue(v, out var n) ? n + 1 : 1;
        }

        static int ByCount(OwnNameCount a, OwnNameCount b)
            => b.Count != a.Count ? b.Count.CompareTo(a.Count) : string.CompareOrdinal(a.Name, b.Name);
    }

    private static bool NameHit(string? candidate, IReadOnlyList<string> names, bool ignoreCase, bool partial)
    {
        if (candidate is null) return false;
        var v = candidate.Trim();
        if (v.Length == 0) return false;
        if (ignoreCase) v = v.ToLowerInvariant();
        foreach (var raw in names)
        {
            var n = raw.Trim();
            if (ignoreCase) n = n.ToLowerInvariant();
            if (n.Length == 0) continue;
            if (partial ? v.Contains(n, StringComparison.Ordinal)
                        : string.Equals(v, n, StringComparison.Ordinal)) return true;
        }
        return false;
    }
}
