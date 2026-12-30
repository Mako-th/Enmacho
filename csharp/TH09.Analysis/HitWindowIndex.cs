namespace TH09.Analysis;

// ラウンドの範囲はLayer 0の主リングから求める。本体DBの`rounds`には範囲の列がないため。
// 本体DBの行とは面番号とラウンド番号（`StageRound()`）で対応させる。何番目かで対応させると面が飛んだ記録でずれる

/// <summary>被弾窓1本の片側の見出し。</summary>
/// <param name="WindowNo">被弾窓の番号（<c>session_hit_windows.window_no</c>）。</param>
/// <param name="FirstSeq">先頭のtickの通し番号。マッチの中で一意で、主リングの<c>seq_begin</c>と同じ番号。</param>
/// <param name="TickCount">被弾窓の長さ（tick）。</param>
/// <param name="Side">この見出しの側（1 / 2）。起点を読めなければ<c>null</c>。両側の起点を持つ被弾窓は同じ<paramref name="WindowNo"/>で2件になる。</param>
/// <param name="Trigger">その側を代表する起点の種別（<c>life_raw</c> / <c>hit_kind</c> / <c>quick</c>）。</param>
/// <param name="AnchorSeq">その側を代表する起点の通し番号。どのラウンドに載せるかを決めるのに使う。起点を読めなければ<c>null</c>。</param>
public readonly record struct HitWindowRef(long WindowNo, long FirstSeq, int TickCount,
                                           int? Side, string? Trigger, long? AnchorSeq = null)
{
    /// <summary>その側に被弾がなく、クイックだけか。</summary>
    public bool IsQuickOnly => Trigger is not null
                               && Window.NonHitTriggers.Contains(Trigger, StringComparer.Ordinal);
}

/// <summary>1ラウンドと、その中の被弾窓。</summary>
public sealed class RoundWindows
{
    /// <summary>マッチの中で何番目のラウンドか（0始まり）。</summary>
    public required int Index { get; init; }
    /// <summary>面番号（1始まり。Matchではnull）。</summary>
    public required int? Stage { get; init; }
    /// <summary>面内のラウンド番号（1始まり）。</summary>
    public required int Round { get; init; }
    /// <summary>ラウンドの通し番号の範囲（両端を含む）。</summary>
    public required long FirstSeq { get; init; }
    public required long LastSeq { get; init; }
    /// <summary>そのラウンドの被弾窓。被弾窓の番号の順。両側の起点を持つ被弾窓は2件入るので本数は<see cref="HitWindowRef.WindowNo"/>の重複を除いて数える。</summary>
    public required List<HitWindowRef> Windows { get; init; }
}

/// <summary>マッチの被弾窓をラウンドごとに分ける。被弾窓の中身（BLOB）は開かない。</summary>
public static class HitWindowIndex
{
    /// <summary>ラウンドに分けるのに要る主リングの列。</summary>
    public static readonly string[] RoundOnlyFields =
        ["round_frames", "flags", "seq_begin", "stage_index", "completed_rounds"];

    /// <summary>画面が決着の後を切る位置を求めるのに要る主リングの列。</summary>
    private static readonly string[] CutFields = ["result_state", "p1_hit_list_count", "p2_hit_list_count"];

    /// <summary>マッチのラウンドと、それぞれに入る被弾窓を返す。ラウンドが1つもなければ空。</summary>
    /// <remarks>
    /// 復号する主リングの列は<see cref="RoundOnlyFields"/>と<see cref="CutFields"/>に絞る。列が少ないほど速いため。
    /// 被弾窓の表がない古いLayer 0ではどのラウンドの被弾窓も空になる。
    /// </remarks>
    public static List<RoundWindows> ForSession(AnalysisDb l0, long sessionId)
    {
        var cols = HitWindowReader.SessionColumns(
            l0, sessionId, new HashSet<string>(RoundOnlyFields.Concat(CutFields), StringComparer.Ordinal));
        if (cols is null) return [];
        var rounds = TimelineReader.SplitRounds(cols);
        if (rounds.Count == 0) return [];

        // 帯の計算に要る列は多いので、ラウンドの開始をまたぐ被弾窓があるときだけ復号する
        Dictionary<string, uint[]>? full = null;
        var all = AllWindows(l0, sessionId, (firstSeq, ticks, hits) => ShownHits(
            cols,
            () => full ??= HitWindowReader.SessionColumns(
                l0, sessionId,
                new HashSet<string>(RoundOnlyFields.Concat(CutFields).Concat(FreezeSpans.Fields), StringComparer.Ordinal))!,
            sessionId, firstSeq, ticks, hits));
        var ranges = rounds.Select(r => (r.FirstSeq, r.LastSeq)).ToList();
        var lists = rounds.Select(_ => new List<HitWindowRef>()).ToList();
        // どのラウンドにも入らない被弾窓は載せない
        foreach (var w in all)
            if (RoundFor(ranges, w.AnchorSeq, w.FirstSeq) is int at) lists[at].Add(w);
        var outList = new List<RoundWindows>(rounds.Count);
        for (int i = 0; i < rounds.Count; i++)
        {
            var r = rounds[i];
            var (stage, no) = r.StageRound();
            outList.Add(new RoundWindows
            {
                Index = r.Index, Stage = stage, Round = no,
                FirstSeq = r.FirstSeq, LastSeq = r.LastSeq, Windows = lists[i],
            });
        }
        return outList;
    }

    /// <summary>被弾窓を載せるラウンド（<paramref name="ranges"/>の添字）。なければ<c>null</c>。</summary>
    /// <remarks>
    /// 起点が入るラウンドを先に探す。被弾窓の先頭はラウンドの境目より前まで遡っていることがあり、先頭で探すと隣のラウンドに載るかどこにも載らない。
    /// 起点を読めないか、起点の入るラウンドがなければ被弾窓の先頭で探す。
    /// 範囲を読めなかったラウンド（<c>FirstSeq &lt; 0</c>）には載せない。
    /// </remarks>
    internal static int? RoundFor(IReadOnlyList<(long FirstSeq, long LastSeq)> ranges,
                                  long? anchorSeq, long firstSeq)
    {
        if (anchorSeq is long a && Containing(ranges, a) is int byAnchor) return byAnchor;
        return Containing(ranges, firstSeq);
    }

    private static int? Containing(IReadOnlyList<(long FirstSeq, long LastSeq)> ranges, long seq)
    {
        for (int i = 0; i < ranges.Count; i++)
            if (ranges[i].FirstSeq >= 0 && seq >= ranges[i].FirstSeq && seq <= ranges[i].LastSeq)
                return i;
        return null;
    }

    /// <summary>画面で開いた被弾窓（<see cref="HitWindowReader.OpenForDisplay"/>）に残る起点だけを通す条件。全部残るなら<c>null</c>。</summary>
    /// <remarks>
    /// 画面は決着の後の部分を捨てる。捨てた部分にしか起点がないサイドを一覧に並べると選んだときに反対のサイドの被弾が開く。
    /// 画面と同じ切り方にするため、座標を持たない被弾窓を主リングから作って<see cref="WindowCut.ForDisplay"/>に渡す。
    /// </remarks>
    /// <param name="cols"><see cref="RoundOnlyFields"/>と<see cref="CutFields"/>の列。</param>
    /// <param name="full">帯の計算に要る列（<see cref="FreezeSpans.Fields"/>）も入った列。ラウンドの開始をまたぐ被弾窓でだけ呼ぶ。</param>
    internal static Func<int, string, long, bool>? ShownHits(
        Dictionary<string, uint[]> cols, Func<Dictionary<string, uint[]>> full,
        long sessionId, long firstSeq, int tickCount, string hitsJson)
    {
        Window Make(Dictionary<string, uint[]> from)
        {
            var (main, pre) = HitWindowReader.SliceRaw(from, firstSeq, tickCount, AnalysisTables.PreMaxTicks);
            var meta = new WindowMeta
            {
                SessionId = sessionId, WindowNo = 0, FirstSeq = firstSeq, FirstFrame = null,
                TickCount = tickCount, SlotCount = 0, Quant = "",
                Hits = HitWindowReader.ParseHits(hitsJson), LostTicks = 0,
            };
            return new Window(meta, new WindowColumns(new Dictionary<string, uint[]>(StringComparer.Ordinal)), main, pre);
        }

        var w = Make(cols);
        // 決着がなければ後ろは切られない。前を切るだけでは起点は消えない
        if (WindowCut.RoundDecided(w) is null) return null;
        if (WindowCut.PlayersRose(w)) w = Make(full());
        var cut = WindowCut.ForDisplay(w);
        var shown = cut.Events().Select(e => (e.Side, e.Trigger, cut.Meta.FirstSeq + e.Raw)).ToHashSet();
        return (side, trigger, seq) => shown.Contains((side, trigger, seq));
    }

    /// <summary>マッチの被弾窓の見出しを番号の順に返す。両側の起点を持つ被弾窓は側ごとに1件ずつ返す。</summary>
    /// <param name="shownHits">被弾窓の先頭の通し番号・長さ・<c>hits</c>から、画面に残る起点の条件（<see cref="ShownHits"/>）を作る。</param>
    private static List<HitWindowRef> AllWindows(AnalysisDb l0, long sessionId,
                                                 Func<long, int, string, Func<int, string, long, bool>?> shownHits)
    {
        var outList = new List<HitWindowRef>();
        // 古いLayer 0にはこの表がない
        if (!l0.HasTable("session_hit_windows")) return outList;
        using var cmd = l0.Command(
            "SELECT window_no,first_seq,tick_count,hits FROM session_hit_windows"
            + " WHERE session_id=$0 ORDER BY window_no", sessionId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            long wno = r.GetInt64(0), firstSeq = r.GetInt64(1);
            int ticks = r.GetInt32(2);
            var hits = r.GetString(3);
            var sides = PerSide(hits);
            if (sides.Count == 0)
            {
                // 起点を読めない被弾窓も、側を`null`にして載せる
                outList.Add(new HitWindowRef(wno, firstSeq, ticks, null, null));
                continue;
            }
            // 画面に残る起点だけで代表を選び直す。どのサイドにも起点が残らない被弾窓は載せない
            if (shownHits(firstSeq, ticks, hits) is { } shown) sides = PerSide(hits, shown);
            foreach (var s in sides)
                outList.Add(new HitWindowRef(wno, firstSeq, ticks, s.Side, s.Trigger, s.Seq));
        }
        return outList;
    }

    /// <summary><c>hits</c>のJSONから側ごとに代表の起点を1つ選ぶ。通し番号の順。読めなければ空。</summary>
    /// <remarks>その側の最初の被弾を選び、被弾がなければ最初の起点を選ぶ（<see cref="Window.PrimaryEventIndex"/>と同じ）。先頭の起点を選ぶとクイックの後に被弾した側が「被弾なし」になる。</remarks>
    /// <param name="keep">その起点（サイド・種別・通し番号）を選ぶ対象にするかを返す関数。<c>null</c>なら全部を対象にする。</param>
    internal static List<(int Side, string Trigger, long Seq)> PerSide(
        string hitsJson, Func<int, string, long, bool>? keep = null)
    {
        var outList = new List<(int Side, string Trigger, long Seq)>();
        try
        {
            if (string.IsNullOrEmpty(hitsJson)) return outList;
            using var doc = System.Text.Json.JsonDocument.Parse(hitsJson);
            // 側 → 最初の起点、側 → 最初の被弾
            var first = new Dictionary<int, (string Trigger, long Seq)>();
            var real = new Dictionary<int, (string Trigger, long Seq)>();
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                int side = e.GetProperty("side").GetInt32();
                string trig = e.GetProperty("trigger").GetString()!;
                long seq = e.GetProperty("seq").GetInt64();
                if (keep is not null && !keep(side, trig, seq)) continue;
                if (!first.ContainsKey(side)) first[side] = (trig, seq);
                if (!real.ContainsKey(side)
                    && !Window.NonHitTriggers.Contains(trig, StringComparer.Ordinal))
                    real[side] = (trig, seq);
            }
            foreach (var side in first.Keys)
            {
                var pick = real.TryGetValue(side, out var got) ? got : first[side];
                outList.Add((side, pick.Trigger, pick.Seq));
            }
            // 側の番号の順に並べると2Pが先に被弾した被弾窓で順番が逆に見える
            outList.Sort((a, b) => a.Seq != b.Seq ? a.Seq.CompareTo(b.Seq)
                                                  : a.Side.CompareTo(b.Side));
            return outList;
        }
        catch (Exception)
        {
            // 読めた分だけを返すと一部の側が抜けるので全部を「分からない」にする
            outList.Clear();
            return outList;
        }
    }
}
