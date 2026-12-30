using System.Text.Json;
using TH09.Layer0;

namespace TH09.Analysis;

/// <summary>被弾窓（被弾やクイックの前後数秒の全tickの記録）をLayer 0から読む。</summary>
/// <remarks>
/// 被弾窓は2種類の記録を組み合わせて作る。
/// 座標リング: 弾・敵・レーザーなどの枠ごとの状態と座標。<c>session_hit_windows</c>に被弾窓ごとに入っている
/// 主リング: 自機の位置やゲージなどの値。<c>session_ticks</c>にマッチ全体が入っている
/// 主リングはマッチ全体を復号してから被弾窓の範囲を切り出す。被弾窓を開く時間の大半はこの復号にかかる。
/// </remarks>
public static class HitWindowReader
{
    /// <summary>被弾窓1本を記録されたまま読む。なければ<c>null</c>。</summary>
    /// <param name="only">復号する座標リングの列。<c>null</c>なら全部。</param>
    /// <param name="pre">被弾窓の先頭より前に主リングを何tickまで遡って読むか。<c>null</c>なら<c>AnalysisTables.PreMaxTicks</c>、0なら遡らない。</param>
    public static Window? Open(AnalysisDb l0, long sessionId, long windowNo,
                               HashSet<string>? only = null, int? pre = null)
    {
        if (!l0.HasTable("session_hit_windows")) return null;
        WindowMeta meta;
        TickColumns cols;
        using (var cmd = l0.Command(
                   "SELECT first_seq,first_frame,tick_count,slot_count,quant,hits,lost_ticks,"
                   + "columns_id,encoding,blob"
                   + " FROM session_hit_windows WHERE session_id=$0 AND window_no=$1", sessionId, windowNo))
        using (var r = cmd.ExecuteReader())
        {
            if (!r.Read()) return null;
            meta = new WindowMeta
            {
                SessionId = sessionId,
                WindowNo = windowNo,
                FirstSeq = r.GetInt64(0),
                FirstFrame = r.IsDBNull(1) ? null : r.GetInt64(1),
                TickCount = r.GetInt32(2),
                SlotCount = r.GetInt32(3),
                Quant = r.GetString(4),
                Hits = ParseHits(r.GetString(5)),
                LostTicks = r.GetInt32(6),
            };
            cols = ColumnCodec.Decode((byte[])r.GetValue(9), r.GetString(8), l0.Columns(r.GetInt64(7)), only);
        }

        var (main, preCols) = MainSlice(l0, sessionId, meta.FirstSeq, meta.TickCount,
                                        pre ?? AnalysisTables.PreMaxTicks);
        return new Window(meta, cols, main, preCols);
    }

    /// <summary>画面に出す被弾窓を読む。ラウンドの境目より外側は切り落とす（<see cref="WindowCut.ForDisplay"/>）。</summary>
    /// <remarks>解析のツールは記録されたtickを全部使うので<see cref="Open"/>で読む。</remarks>
    public static Window? OpenForDisplay(AnalysisDb l0, long sessionId, long windowNo,
                                         HashSet<string>? only = null, int? pre = null)
    {
        var w = Open(l0, sessionId, windowNo, only, pre);
        return w is null ? null : WindowCut.ForDisplay(w);
    }

    internal static List<HitEvent> ParseHits(string json)
    {
        var outList = new List<HitEvent>();
        if (string.IsNullOrEmpty(json)) return outList;
        using var doc = JsonDocument.Parse(json);
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            // 鍵がなければ例外にする。0で埋めると誤った起点になる
            outList.Add(new HitEvent(e.GetProperty("seq").GetInt64(),
                                     e.GetProperty("side").GetInt32(),
                                     e.GetProperty("trigger").GetString()!));
        }
        return outList;
    }

    /// <summary>主リングから、被弾窓と同じ範囲とその前の範囲を切り出す。被弾窓の先頭の通し番号が主リングになければどちらも空。</summary>
    /// <remarks>マッチ全体を復号してから切るので<paramref name="pre"/>を増やしても時間はほとんど変わらない。</remarks>
    public static (MainColumns Window, MainColumns Pre) MainSlice(
        AnalysisDb l0, long sessionId, long firstSeq, int count, int pre)
    {
        var raw = SessionColumns(l0, sessionId, new HashSet<string>(TimelineDecode.RecordFields, StringComparer.Ordinal));
        return raw is null ? (MainColumns.Empty, MainColumns.Empty) : SliceRaw(raw, firstSeq, count, pre);
    }

    /// <summary><see cref="MainSlice"/>の切り出しだけを行う。<paramref name="raw"/>には<c>seq_begin</c>と<c>flags</c>が要る。</summary>
    internal static (MainColumns Window, MainColumns Pre) SliceRaw(
        Dictionary<string, uint[]> raw, long firstSeq, int count, int pre)
    {
        var seqs = raw["seq_begin"];
        int start = Array.IndexOf(seqs, unchecked((uint)firstSeq));
        if (start < 0) return (MainColumns.Empty, MainColumns.Empty);
        int end = Math.Min(start + count, seqs.Length);
        var flags = raw["flags"];
        int cut = PreStart(raw, flags, start, pre);

        return (Slice(raw, flags, start, end), cut < start ? Slice(raw, flags, cut, start) : MainColumns.Empty);
    }

    /// <summary>マッチ全体の主リングから<paramref name="want"/>の列を復号し、1本につなげて返す。記録がなければ<c>null</c>。</summary>
    /// <remarks>記録は複数のセグメントに分かれている。ラウンドなどで切るのはつなげた後にする。セグメントごとに切ると境目での値の変化を見落とすため。</remarks>
    public static Dictionary<string, uint[]>? SessionColumns(AnalysisDb l0, long sessionId, HashSet<string> want)
    {
        var chunks = new List<TickColumns>();
        using (var cmd = l0.Command(
                   "SELECT columns_id,blob,encoding FROM session_ticks WHERE session_id=$0 ORDER BY segment_no",
                   sessionId))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                chunks.Add(ColumnCodec.Decode((byte[])r.GetValue(1), r.GetString(2), l0.Columns(r.GetInt64(0)), want));
            }
        }
        if (chunks.Count == 0) return null;

        var names = chunks[0].Names.ToList();
        int total = chunks.Sum(c => c[names[0]].Length);
        var cols = new Dictionary<string, uint[]>(names.Count, StringComparer.Ordinal);
        foreach (var name in names)
        {
            var buf = new uint[total];
            int at = 0;
            foreach (var c in chunks) { var col = c[name]; col.CopyTo(buf, at); at += col.Length; }
            cols[name] = buf;
        }
        return cols;
    }

    private static MainColumns Slice(Dictionary<string, uint[]> raw, uint[] flags, int from, int to)
    {
        var outMap = new Dictionary<string, TickValue[]>(raw.Count, StringComparer.Ordinal);
        foreach (var (name, col) in raw)
        {
            var spec = TimelineDecode.SpecOf(name);
            var vals = new TickValue[to - from];
            for (int i = from; i < to; i++) vals[i - from] = TimelineDecode.Decode(spec, col[i], flags[i]);
            outMap[name] = vals;
        }
        return new MainColumns(outMap);
    }

    /// <summary>被弾窓の先頭から遡れるいちばん古い位置。遡れなければ<paramref name="start"/>。</summary>
    /// <remarks>
    /// 被弾窓と途切れずに続く同じラウンドのtickだけを使う。1つ前のtickが次のどれかなら止める。
    /// 通し番号が続いていない: 記録が欠けている
    /// <c>round_frames</c>が次のtickより大きい: 前のラウンド
    /// <c>round_frames</c>が0: ラウンドの外。0が続くので大小だけでは分からない
    /// <c>round_frames</c>を読めない
    /// </remarks>
    /// <param name="start">被弾窓の先頭の位置（主リングの添字）。</param>
    /// <param name="pre">遡るtick数の上限。</param>
    public static int PreStart(Dictionary<string, uint[]> raw, uint[] flags, int start, int pre)
    {
        if (pre <= 0) return start;
        var seqs = raw["seq_begin"];
        if (!raw.TryGetValue("round_frames", out var rf)) return start;
        var spec = TimelineDecode.SpecOf("round_frames");
        int k = start;
        while (k > 0 && start - k < pre)
        {
            if (seqs[k - 1] != seqs[k] - 1) break;               // 記録が欠けている
            var a = TimelineDecode.Decode(spec, rf[k - 1], flags[k - 1]);
            var b = TimelineDecode.Decode(spec, rf[k], flags[k]);
            if (a.IsMissing || b.IsMissing) break;
            if (a.AsLong > b.AsLong || a.AsLong == 0) break;     // 前のラウンドかラウンドの外
            k--;
        }
        return k;
    }
}

/// <summary>主リングの記録がなく画面に出せない被弾窓（<see cref="Window.MainMissing"/>）を開こうとした。画面はほかの読み取りの失敗とは別の案内を出す。</summary>
public sealed class HitWindowIncompleteException(string message) : Exception(message);

/// <summary>被弾窓の見出し。<c>session_hit_windows</c>の1行のうち座標の列以外の値。</summary>
public sealed class WindowMeta
{
    public required long SessionId { get; init; }
    public required long WindowNo { get; init; }
    /// <summary>先頭のtickの通し番号。主リングの<c>seq_begin</c>と同じ番号。</summary>
    public required long FirstSeq { get; init; }
    /// <summary>先頭のtickの<c>round_frames</c>（ラウンドが始まってからのフレーム数）。分からなければ<c>null</c>。</summary>
    public required long? FirstFrame { get; init; }
    public required int TickCount { get; init; }
    /// <summary>記録した枠の数。座標リングのバージョンで違う。</summary>
    public required int SlotCount { get; init; }
    /// <summary>座標の保存形式の名前。</summary>
    public required string Quant { get; init; }
    public required List<HitEvent> Hits { get; init; }
    /// <summary>被弾窓の中で記録が欠けたtickの数。</summary>
    public required int LostTicks { get; init; }

    /// <summary>先頭の位置と長さを変えたコピー。</summary>
    /// <remarks>起点の位置は<see cref="FirstSeq"/>との差で決まるので<see cref="Hits"/>は直さなくてよい。</remarks>
    public WindowMeta Shifted(long firstSeq, int tickCount, long? firstFrame) => new()
    {
        SessionId = SessionId,
        WindowNo = WindowNo,
        FirstSeq = firstSeq,
        FirstFrame = firstFrame,
        TickCount = tickCount,
        SlotCount = SlotCount,
        Quant = Quant,
        Hits = Hits,
        LostTicks = LostTicks,
    };
}

/// <summary>被弾窓の起点1件。<c>session_hit_windows.hits</c>の1要素。</summary>
/// <remarks>1回の被弾で<c>life_raw</c>と<c>hit_kind</c>の2件が入ることがある。</remarks>
/// <param name="Seq">起点のtickの通し番号。</param>
/// <param name="Side">被弾した側かクイックを出した側（1 / 2）。</param>
/// <param name="Trigger"><c>life_raw</c> = 体力が減った、<c>hit_kind</c> = ゲームが被弾と判定した、<c>quick</c> = クイックが出た。</param>
public readonly record struct HitEvent(long Seq, int Side, string Trigger);

/// <summary>主リングの列。値は整数かfloatに直してある。</summary>
public sealed class MainColumns
{
    private readonly Dictionary<string, TickValue[]> _cols;
    public MainColumns(Dictionary<string, TickValue[]> cols) => _cols = cols;
    public static readonly MainColumns Empty = new(new Dictionary<string, TickValue[]>(StringComparer.Ordinal));

    public int Count => _cols.Count;
    public int TickCount => _cols.Count == 0 ? 0 : _cols.Values.First().Length;
    public bool Has(string name) => _cols.ContainsKey(name);

    /// <summary>先頭の<paramref name="from"/> tickを除いたコピーを返す。元の列は変えない。</summary>
    public MainColumns Slice(int from)
    {
        if (from <= 0) return this;
        var map = new Dictionary<string, TickValue[]>(_cols.Count, StringComparer.Ordinal);
        foreach (var (name, col) in _cols)
        {
            int keep = Math.Max(0, col.Length - from);
            var buf = new TickValue[keep];
            if (keep > 0) Array.Copy(col, from, buf, 0, keep);
            map[name] = buf;
        }
        return new MainColumns(map);
    }

    /// <summary>列の値。その列がなければ例外になる。</summary>
    public TickValue[] this[string name] =>
        _cols.TryGetValue(name, out var v) ? v
        : throw new KeyNotFoundException($"主リングにその語の列がありません: {name}");
}

/// <summary>被弾窓のうちラウンドの境目より外側を切り落とす。</summary>
/// <remarks>
/// 画面に出す範囲を短くするためのものでLayer 0の記録は変わらない。解析のツールは切らずに使う。
/// 元の被弾窓は変えずに新しい<see cref="Window"/>を作る。<see cref="ClearRings"/>や<see cref="SlotSegments"/>などは計算結果を被弾窓ごとに保存しているので元を縮めると前の長さの結果が残ってしまう。
/// </remarks>
public static partial class WindowCut
{
    // 決着の後、盤面の弾が1発もいなくなるまで見せる長さ。
    // 単位はtickではなくVALID（その側の盤面が1フレーム進んだtick）の数。決着の直後に入る32tickの凍結を数えないため
    public const int RoundCutValidTicks = AnalysisTables.RoundCutValidTicks;

    // 弾がいなくなった後に見せる長さ（VALIDの数）。短いとラウンド終了（`round_over`）の帯が見えない被弾窓が出る
    public const int RoundOverShowTicks = AnalysisTables.RoundOverShowTicks;

    // 決着から切る位置までの長さ（VALIDの数）
    public static int RoundCutWantTicks => RoundCutValidTicks + RoundOverShowTicks;

    /// <summary>決着したtick（<c>result_state</c>が0から0以外に変わったtick）。被弾窓の中になければ<c>null</c>。</summary>
    /// <remarks>
    /// 先頭ですでに決着している被弾窓も<c>null</c>。決着したtickが被弾窓より前にあり、分からないため。
    /// <c>result_state</c>が変わるtickは体力（<c>pN_life_raw</c>）が0になるtickと一致する。
    /// </remarks>
    public static int? RoundDecided(Window w)
    {
        if (!w.Main.Has("result_state")) return null;
        var col = w.Main["result_state"];
        int end = Math.Min(w.TickCount, col.Length);
        for (int i = 1; i < end; i++)
        {
            if (col[i - 1].IsMissing || col[i].IsMissing) continue;
            if ((long)col[i - 1].AsDouble == 0 && (long)col[i].AsDouble != 0) return i;
        }
        return null;
    }

    /// <summary>決着の後で切る位置。この位置のtickまで見せる。切らないなら<c>null</c>。</summary>
    /// <remarks>記録が見せる長さに届いていなければ切らない。</remarks>
    /// <param name="side">被弾した側。時止めでは片側だけ止まるのでこの側のVALIDを数える。</param>
    public static int? RoundCutIndex(Window w, int side)
    {
        var d = RoundDecided(w);
        if (d is null) return null;
        var adv = EnemyBlasts.AdvanceFlags(w, side);
        int want = RoundCutWantTicks;
        int n = 0;
        for (int i = d.Value; i < w.TickCount; i++)
        {
            if (n >= want) return i;
            if (i < adv.Length && adv[i]) n++;
        }
        return null;
    }

    /// <summary>ラウンドの開始で切る位置。この位置のtickから見せる。切らないなら<c>null</c>。</summary>
    /// <remarks>
    /// ラウンド開始の帯（<see cref="FreezeSpans.KindRoundStart"/>）の1tick手前で切る。
    /// この帯は<c>flags</c>の<c>players</c>のビットが0から1に変わったことで見分ける。0のtickを残さないと切った後の被弾窓で帯の種類が「両サイドが停止」に変わってしまう。
    /// 起点（被弾）より後ろの帯では切らない。被弾そのものが消えるため。
    /// </remarks>
    public static int? RoundStartCutIndex(Window w)
    {
        // 被弾窓の一覧は帯の計算に要る列を読まずにここを通る。開始の帯がない被弾窓なら帯を求めずに返す
        if (!PlayersRose(w)) return null;
        var ev = w.Events();
        // 起点がなければどの帯で切ってもよい
        int? first = ev.Count == 0 ? null : ev.Min(e => e.Index);
        // 要るのは帯の位置と種別だけなので攻撃は調べない。一覧は攻撃の特定に要る列を読まない
        foreach (var m in FreezeSpans.Of(FreezeSpans.InputOf(w, cards: null)).Spans)
        {
            if (!string.Equals(m.Kind, FreezeSpans.KindRoundStart, StringComparison.Ordinal)) continue;
            if (m.Index <= 0) continue;
            if (first is not null && m.Index >= first.Value) continue;
            return m.Index - 1;                 // `players`のビットが0のtickを残す
        }
        return null;
    }

    /// <summary>被弾窓の中で<c>flags</c>の<c>players</c>のビットが0から1になったか。ラウンド開始の帯はその近くにしかできない。</summary>
    internal static bool PlayersRose(Window w)
    {
        var col = w.Series("flags");
        if (col is null) return false;
        for (int i = 1; i < col.Length; i++)
        {
            if (col[i - 1] is not double a || col[i] is not double b) continue;
            if (((long)a & AnalysisTables.FlagPlayersValid) == 0 && ((long)b & AnalysisTables.FlagPlayersValid) != 0)
                return true;
        }
        return false;
    }

    /// <summary>先頭の<paramref name="cut"/> tickを切り落とした被弾窓を作る。</summary>
    /// <remarks>
    /// 列を前から削り、先頭の通し番号（<c>FirstSeq</c>）と<c>FirstFrame</c>も直す。<c>round_frames</c>を読めなければ<c>FirstFrame</c>は元の値のまま。
    /// 被弾窓より前の記録（<see cref="Window.Pre"/>）は空にする。ラウンドの境目で切るので残すと前のラウンドのカードアタックが今のラウンドの弾消しリングとして描かれてしまう。
    /// </remarks>
    public static Window CutHead(Window w, int cut)
    {
        if (cut <= 0) return w;
        var cols = w.Cols.Slice(cut);
        var main = w.Main.Slice(cut);
        int n = Math.Max(0, w.TickCount - cut);
        var head = main.Has("round_frames") && main["round_frames"].Length > 0
                   && !main["round_frames"][0].IsMissing
                   ? (long?)(long)main["round_frames"][0].AsDouble
                   : w.Meta.FirstFrame;
        return new Window(w.Meta.Shifted(w.Meta.FirstSeq + cut, n, head), cols, main, MainColumns.Empty);
    }

    /// <summary>後ろを切り落として<paramref name="tickCount"/> tickにした被弾窓を作る。</summary>
    /// <remarks>列は削らず長さ（<see cref="Window.TickCount"/>）だけを変える。盤面・グラフ・シークバーはどれもこの長さを使う。</remarks>
    public static Window CutTail(Window w, int tickCount)
    {
        if (tickCount >= w.TickCount || tickCount < 0) return w;
        return new Window(w.Meta.Shifted(w.Meta.FirstSeq, tickCount, w.Meta.FirstFrame),
                          w.Cols, w.Main, w.Pre);
    }

    /// <summary>画面に出す範囲に切った被弾窓を返す。</summary>
    /// <remarks>
    /// 被弾窓を開いた直後に呼び、渡した被弾窓はもう使わない。
    /// 先頭を切ってから後ろを切る。前のラウンドの決着も入っている被弾窓で後ろを先に切ると前のラウンドの決着で切られて今のラウンドが消えるため。
    /// 起点がなければどちらの側のVALIDを数えるか決まらないので後ろは切らない。
    /// </remarks>
    public static Window ForDisplay(Window w)
    {
        var head = RoundStartCutIndex(w);
        var cut = head is > 0 ? CutHead(w, head.Value) : w;
        var ev = cut.Events();
        if (ev.Count == 0) return cut;
        int side = ev[cut.PrimaryEventIndex() ?? 0].Side;
        var tail = RoundCutIndex(cut, side);
        return tail is null ? cut : CutTail(cut, tail.Value + 1);
    }

    /// <summary>検査用の合成の被弾窓。座標リングの列は空。</summary>
    /// <param name="hits">起点の位置。種別は<c>life_raw</c>にするので盤面を見る位置も同じになる。</param>
    public static Window Synth(int tickCount, Dictionary<string, TickValue[]> main,
                               int[]? hits = null, Dictionary<string, TickValue[]>? pre = null,
                               int side = 1, long firstSeq = 1000)
    {
        var meta = new WindowMeta
        {
            SessionId = 1,
            WindowNo = 1,
            FirstSeq = firstSeq,
            FirstFrame = null,
            TickCount = tickCount,
            SlotCount = 0,
            Quant = "synth",
            Hits = (hits ?? []).Select(i => new HitEvent(firstSeq + i, side, "life_raw")).ToList(),
            LostTicks = 0,
        };
        return new Window(meta,
                          new WindowColumns(new Dictionary<string, uint[]>(StringComparer.Ordinal)),
                          new MainColumns(main),
                          pre is null ? MainColumns.Empty : new MainColumns(pre));
    }

    private static TickValue[] IntCol(int n, Func<int, long> f)
    {
        var v = new TickValue[n];
        for (int i = 0; i < n; i++) v[i] = TickValue.Int(f(i));
        return v;
    }

    private static TickValue[] FloatCol(int n, Func<int, double> f)
    {
        var v = new TickValue[n];
        for (int i = 0; i < n; i++) v[i] = TickValue.Float(f(i));
        return v;
    }

    private static Dictionary<string, TickValue[]> NewMain() => new(StringComparer.Ordinal);

    /// <summary>凍結の帯を作るのに要る列を「止まっていない」値で入れた主リング。</summary>
    private static Dictionary<string, TickValue[]> NewMain(int n)
    {
        var main = NewMain();
        main["p1_game_flags"] = IntCol(n, _ => 0);
        main["p2_game_flags"] = IntCol(n, _ => 0);
        main["global_state"] = IntCol(n, _ => 0);
        return main;
    }

    /// <summary><paramref name="decidedAt"/>で決着する被弾窓。</summary>
    private static Window DecidedWindow(int n, int decidedAt, Func<int, bool> valid, int[]? hits = null)
    {
        long v = AnalysisTables.HitlistValid;
        var main = NewMain(n);
        main["result_state"] = IntCol(n, i => i < decidedAt ? 0 : 1);
        main["p1_hit_list_count"] = IntCol(n, i => valid(i) ? v : 0);
        main["p2_hit_list_count"] = IntCol(n, i => valid(i) ? v : 0);
        return Synth(n, main, hits);
    }

    /// <summary><paramref name="bandAt"/>から<paramref name="bandLen"/> tickがラウンド開始の帯になる被弾窓。その間はVALIDを立てない。</summary>
    private static Window RoundStartWindow(int n, int bandAt, int bandLen, int[]? hits,
                                           int? decidedAt = null)
    {
        long v = AnalysisTables.HitlistValid;
        long on = AnalysisTables.FlagPlayersValid;
        var main = NewMain(n);
        // `players`のビットが0から1に変わるので帯の種類がラウンド開始になる
        main["flags"] = IntCol(n, i => i < bandAt ? 0 : on);
        main["p1_hit_list_count"] = IntCol(n, i => i >= bandAt && i < bandAt + bandLen ? 0 : v);
        main["p2_hit_list_count"] = IntCol(n, i => i >= bandAt && i < bandAt + bandLen ? 0 : v);
        if (decidedAt is not null) main["result_state"] = IntCol(n, i => i < decidedAt.Value ? 0 : 1);
        return Synth(n, main, hits);
    }

    private static int? KindIndex(Window w, string kind)
    {
        foreach (var m in FreezeSpans.Of(w).Spans)
            if (string.Equals(m.Kind, kind, StringComparison.Ordinal)) return m.Index;
        return null;
    }
}
