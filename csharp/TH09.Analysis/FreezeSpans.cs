using System.Runtime.CompilerServices;

namespace TH09.Analysis;

/// <summary>被弾窓の中でゲームが止まっていた区間（帯）を求める。盤面を暗くする範囲と、シークバーに出す帯の位置と名前に使う。</summary>
/// <remarks>
/// 止まる原因は記録したゲームの値から見分ける。
/// 咲夜の時止め: <c>pN_game_flags</c> bit0が1
/// 攻撃宣言かラウンド終了の演出（カットイン）: <c>global_state</c> bit11 / bit12が1
/// ラウンドが終わった後の停止: <c>round_frames</c>が進まず<c>result_state</c>が0以外
/// どれにも当てはまらない停止: <c>pN_hit_list_count</c> bit31（VALID）が両側とも0
/// 時止めの間にカットインが出ると時止めの帯の中にカットインの帯が入る（<see cref="FreezeSpan.Depth"/>）。
/// どの攻撃で止まったかは<see cref="CardEvents"/>が調べる。特定できない帯の名前は「カットイン」のままにする。
/// 主リングを読めなかった被弾窓では帯を作らない。主リングはあるのに必要な列がなければ例外にする。
/// </remarks>
public static partial class FreezeSpans
{


    /// <summary>攻撃宣言の演出で両サイドが止まった。ラウンド終了の演出も同じ種別で、名前だけを「ラウンド終了」に変える（<see cref="CutinIsRoundEnd"/>）。</summary>
    public const string KindCutin = "cutin";
    /// <summary>ラウンド開始で両サイドが止まった。</summary>
    public const string KindRoundStart = "round_start";
    /// <summary>どちらかのライフが0になった瞬間に両サイドが止まった。</summary>
    public const string KindRoundEnd = "round_end";
    /// <summary>決着の後で盤面が止まり<c>round_frames</c>が進まない。</summary>
    public const string KindRoundOver = "round_over";
    /// <summary>両サイドが止まったが、原因は分からない。</summary>
    public const string KindBoth = "both";
    /// <summary>咲夜の時止め。咲夜の自機だけが動ける。</summary>
    public const string KindTimeStop = "time_stop";
    /// <summary>両者が咲夜のときの時止め。どちらの自機も動ける。</summary>
    public const string KindTimeStopMirror = "time_stop_mirror";

    /// <summary>帯の種別 → 日本語の名前。</summary>
    /// <remarks>
    /// <c>time_stop</c>の名前には<see cref="SideMark"/>が入っているので画面に出す名前は<see cref="Label"/>で作る。
    /// 名前が長いとシークバーで隣の帯の名前と重なって読めなくなる。
    /// </remarks>
    private static readonly Dictionary<string, string> KindJa = BuildKindJa();

    private static Dictionary<string, string> BuildKindJa() =>
        Packed.Map(AnalysisTables.FreezeKindsPacked, nameof(AnalysisTables.FreezeKindsPacked), s => s, s => s);

    /// <summary><see cref="KindJa"/>の名前の中で、時止めを出した側の番号に置き換える部分。</summary>
    private const string SideMark = "%s";

    /// <summary>時止めのフラグが片方のサイドにだけ立っていた帯に付ける警告。</summary>
    /// <remarks>ゲームは両サイドのフラグに同じ値を書く（<c>0x0040C3F0</c>）が、必ずそろう保証はないので食い違いを画面に出す。</remarks>
    public static string WarnStopSides => AnalysisTables.FreezeWarnStopSides;

    /// <summary>両方の自機も含めて全部止まる。</summary>
    public const string RoleAll = "all";

    /// <summary>盤面（弾・敵・レーザー）は止まるが、このサイドの自機だけは動ける。</summary>
    public const string RoleField = "field";

    /// <summary>盤面は止まるが、両方の自機が動ける（咲夜ミラーの時止め）。</summary>
    public const string RoleFieldBoth = "field_both";

    /// <summary><see cref="Role"/>の戻り値 → 盤面に出す但し書き。</summary>
    private static readonly Dictionary<string, string> RoleNoteJa = new(StringComparer.Ordinal)
    {
        [RoleAll] = "",
        [RoleField] = "（自機だけ動ける）",
        [RoleFieldBoth] = "（自機は両方とも動ける）",
    };

    /// <summary>帯の計算に使う主リングの列。<see cref="InputOf"/>はこの列だけを取り出す。</summary>
    private static readonly string[] NeededFields =
    [
        "p1_hit_list_count", "p2_hit_list_count",
        "p1_game_flags", "p2_game_flags", "global_state",
        "p1_boss_attacks", "p2_boss_attacks",
        "p1_boss_reversals", "p2_boss_reversals",
        "p1_boss_type", "p2_boss_type",
        "p1_gauge", "p2_gauge",
        "p1_life_raw", "p2_life_raw",
        "flags", "round_frames", "result_state",
        "p1_character", "p2_character",
    ];

    /// <summary>同じtickに停止のきっかけが2種類あるときの優先順。後ろほど優先する。</summary>
    /// <remarks>決着の直前にカードアタックが出るとカットインと決着が同じtickに重なることがある。そのときは決着の名前を使う。</remarks>
    private static readonly string[] MarkPriority = Packed.Lines(AnalysisTables.FreezeMarkPriorityPacked);

    // 被弾窓を強参照で保持しないようConditionalWeakTableにする
    private static readonly ConditionalWeakTable<Window, FreezeResult> Cached = new();

    /// <summary>被弾窓の帯。描画のたびに呼ばれるので結果を被弾窓ごとに保持する。</summary>
    public static FreezeResult Of(Window w) => Cached.GetValue(w, static x =>
        x.MainMissing ? new FreezeResult([], named: false) : Of(InputOf(x)));

    /// <summary>被弾窓から帯の計算に使う値だけを取り出す。</summary>
    /// <remarks><see cref="Window"/>はLayer 0のデータがないと作れない。自己検査では代わりに<see cref="FreezeInput"/>を直接作る。</remarks>
    public static FreezeInput InputOf(Window w) => InputOf(w, CardEvents.For(w));

    /// <summary>攻撃の情報を渡して<see cref="InputOf(Window)"/>と同じ値を作る。</summary>
    /// <param name="cards"><c>null</c>なら攻撃を調べない。帯の位置と種別は変わらず、名前だけが特定前のままになる。</param>
    internal static FreezeInput InputOf(Window w, CardEvents? cards)
    {
        var cols = new Dictionary<string, double?[]>(StringComparer.Ordinal);
        foreach (var name in NeededFields)
        {
            var col = w.Series(name);
            if (col is not null) cols[name] = col;      // ない列を既定値で埋めない
        }
        return new FreezeInput(w.TickCount, cols, SakuyaMirrorOf(w), cards);
    }

    /// <summary>帯の位置と種別を求めるのに要る主リングの列。</summary>
    internal static IReadOnlyList<string> Fields => NeededFields;

    /// <summary>取り出した値から帯を作る。</summary>
    public static FreezeResult Of(FreezeInput f) =>
        new(FinishSpans(f, BuildSpans(f)), f.Cards is not null);

    /// <summary>そのtickを含む帯。帯が入れ子ならいちばん内側を返す。どの帯にも入らなければ<c>null</c>。</summary>
    /// <remarks>時止めの中のカットインでは両方の自機が止まる。外側の時止めを返すと、止まっている自機を「動ける」と表示してしまう。</remarks>
    public static FreezeSpan? At(FreezeResult r, int tick)
    {
        FreezeSpan? best = null;
        foreach (var sp in r.Spans)
        {
            if (tick < sp.Index || tick >= sp.Index + sp.Frames) continue;
            if (best is null || sp.Depth > best.Value.Depth) best = sp;
        }
        return best;
    }

    /// <summary><paramref name="boardSide"/>のサイドの盤面で何が止まっているか。<see cref="RoleAll"/> / <see cref="RoleField"/> / <see cref="RoleFieldBoth"/>のどれか。帯がなければ<c>null</c>。</summary>
    /// <remarks>
    /// 時止めの間はどちらの盤面も止まる。例外として、止められた側の盤面には咲夜が送ったC2 / C3の個体がわずかに入ってくる。自機は止められた側だけが動けず、咲夜は動ける。
    /// <see cref="FreezeSpan.Side"/>が<c>null</c>の帯には両方の自機が止まるものと両方が動けるもの（咲夜ミラーの時止め）がある。<c>Kind</c>で見分ける。帯の名前で見分けると文言を変えたときに判定も変わってしまう。
    /// </remarks>
    public static string? Role(FreezeSpan? sp, int boardSide)
    {
        if (sp is null) return null;
        var v = sp.Value;
        if (string.Equals(v.Kind, KindTimeStopMirror, StringComparison.Ordinal)) return RoleFieldBoth;
        if (v.Side is null) return RoleAll;
        return v.Side.Value == boardSide ? RoleAll : RoleField;
    }

    /// <summary>盤面に出す但し書き。但し書きのない<paramref name="role"/>なら空文字。</summary>
    public static string RoleNote(string? role) =>
        role is not null && RoleNoteJa.TryGetValue(role, out var s) ? s : "";

    /// <summary>帯の名前を作る。</summary>
    /// <param name="kind">帯の種別。表にない種別は<see cref="KindBoth"/>の名前にする。</param>
    /// <param name="side">自機が動けない側（1 / 2）。時止めの名前には反対側の番号（時止めを出した咲夜）が入る。<c>null</c>なら番号の代わりに「?」を出す。</param>
    /// <param name="lead">咲夜ミラーで時止めを出した側（<see cref="TimeStopLead"/>）。<c>null</c>なら名前にサイドを付けない。</param>
    public static string Label(string kind, int? side = null, int? lead = null)
    {
        var text = KindJa.TryGetValue(kind, out var ja) ? ja : KindJa[KindBoth];
        int? who = side;
        if (string.Equals(kind, KindTimeStop, StringComparison.Ordinal) && side is not null)
            who = 3 - side.Value;
        if (text.Contains(SideMark, StringComparison.Ordinal))
            text = text.Replace(SideMark, who is null ? "?" : who.Value.ToString(),
                                StringComparison.Ordinal);
        if (lead is not null) text = CardEvents.SideLabel(lead, text)!;
        return text;
    }

    private static double?[] Require(FreezeInput f, string name) =>
        f.Series(name) ?? throw new KeyNotFoundException("被弾窓に列がありません: " + name);

    /// <summary>tickごとに1Pと2Pの<c>Player::on_tick</c>（<c>0x0041E900</c>）が最後まで動いたか。</summary>
    /// <remarks>
    /// <c>pN_hit_list_count</c>のbit31（VALID）を読む。このビットを書くフックは<c>Player::on_tick</c>の末尾にある。止まっている側は<c>0x0041E90B</c>か<c>0x0041E920</c>で先に戻るので0のままになる。
    /// <c>true</c> = 動いた、<c>false</c> = 止まっていた、<c>null</c> = 記録を読めない。読めないtickは止まっていたとみなさない。
    /// </remarks>
    private static (bool? P1, bool? P2)[] ValidFlags(FreezeInput f)
    {
        var c1 = Require(f, "p1_hit_list_count");
        var c2 = Require(f, "p2_hit_list_count");
        var outv = new (bool?, bool?)[f.TickCount];
        for (int i = 0; i < outv.Length; i++)
            outv[i] = (Bit(At(c1, i), AnalysisTables.HitlistValid), Bit(At(c2, i), AnalysisTables.HitlistValid));
        return outv;
    }

    private const int DownP1 = 1;
    private const int DownP2 = 2;

    /// <summary>そのtickに止まっていた側のビット。1 = 1P、2 = 2P。</summary>
    private static int DownOf((bool? P1, bool? P2) row) =>
        (row.P1 == false ? DownP1 : 0) | (row.P2 == false ? DownP2 : 0);

    private static int SidesDown(int mask) => mask == (DownP1 | DownP2) ? 2 : (mask == 0 ? 0 : 1);

    private static int OneSide(int mask) => mask == DownP1 ? 1 : 2;

    /// <summary><paramref name="valueOf"/>が同じ値を返し続けた区間の一覧。<c>null</c>のtickで区間を切り、どの区間にも入れない。</summary>
    private static List<(int Start, int Frames, T Value)> WordRuns<T>(int n, Func<int, T?> valueOf)
        where T : struct
    {
        var outv = new List<(int, int, T)>();
        int start = -1;
        T cur = default;
        bool has = false;

        void Flush(int end)
        {
            if (has) outv.Add((start, end - start, cur));
            has = false;
        }

        for (int i = 0; i < n; i++)
        {
            var v = valueOf(i);
            if (v is null) { Flush(i); continue; }
            if (has && EqualityComparer<T>.Default.Equals(cur, v.Value)) continue;
            Flush(i);
            start = i; cur = v.Value; has = true;
        }
        Flush(n);
        return outv;
    }

    /// <summary>時止めのフラグ（<c>pN_game_flags</c> bit0）が立っている区間。<c>Mismatch</c>は片方のサイドにだけ立っていたか。</summary>
    /// <remarks>
    /// <c>pN_game_flags</c>は<c>zGameManagerSide+0x34</c>（1P <c>0x004A7DC4</c>、2P <c>0x004A7DFC</c>）。
    /// フラグは「試合で時止めが起きている」という意味で、両サイドに立つ。どちらの自機が止まったかは分からないので<see cref="StoppedSide"/>で求める。
    /// </remarks>
    private static List<(int Start, int Frames, bool Mismatch)> TimeStopRuns(FreezeInput f)
    {
        var gf1 = Require(f, "p1_game_flags");
        var gf2 = Require(f, "p2_game_flags");

        bool? Up(double?[] col, int i) => Bit(At(col, i), AnalysisTables.GfTimeStop);

        bool? Value(int i)
        {
            var a = Up(gf1, i);
            var b = Up(gf2, i);
            if (a is null && b is null) return null;          // どちらも読めない
            if (a != true && b != true) return null;          // どちらにも立っていない
            // 片方が読めないだけなら食い違いとみなさない。記録が欠けるたびに警告が出てしまうため
            if (a is null || b is null) return false;
            return a.Value != b.Value;                        // 片方だけ立っていれば食い違い
        }

        return WordRuns(f.TickCount, Value);
    }

    /// <summary>攻撃宣言かラウンド終了の演出が出ている区間。<c>CutSide</c>は演出が出ているサイド（0 = 両方）。</summary>
    /// <remarks>
    /// <c>global_state</c>（<c>0x004A7EC4</c>）のbit11が1Pのサイド、bit12が2Pのサイド。
    /// 演出が出るのは攻撃を受けた側か、ラウンドに負けた側。攻撃を宣言した側ではない。
    /// 演出の間は両サイドとも止まるので<c>CutSide</c>は「自機が動けない側」ではない。
    /// </remarks>
    private static List<(int Start, int Frames, int CutSide)> CutinRuns(FreezeInput f)
    {
        var col = Require(f, "global_state");

        int? Value(int i)
        {
            var v = At(col, i);
            if (v is null) return null;
            uint w = U32(v.Value);
            bool p1 = (w & AnalysisTables.GsFreezeP1) != 0;
            bool p2 = (w & AnalysisTables.GsFreezeP2) != 0;
            if (!p1 && !p2) return null;
            if (p1 && p2) return 0;                            // 両方
            return p1 ? 1 : 2;
        }

        return WordRuns(f.TickCount, Value);
    }

    /// <summary>各区間の前後を、隣のtickでVALIDが0なら<c>FreezeWordEdgeTicks</c>まで広げる。</summary>
    /// <remarks>
    /// フラグとVALIDは別々のフックが記録するので1tickずれ、フラグの区間のほうが1tick短い。広げないと盤面が止まっているのに帯のないtickが残る。
    /// 同じ種類の区間に挟まれた1tickは先の区間だけに入れる。両方に入れると帯が重なるため。
    /// 時止めとカットインは入れ子になるので種類ごとに分けて呼ぶ。
    /// </remarks>
    private static List<(int Start, int Frames, T Value)> Grow<T>(
        int n, (bool? P1, bool? P2)[] flags, List<(int Start, int Frames, T Value)> runs)
        where T : struct
    {
        bool Down(int i) => i >= 0 && i < n && DownOf(flags[i]) != 0;

        var taken = new bool[n];
        foreach (var r in runs)
            for (int i = Math.Max(0, r.Start); i < Math.Min(n, r.Start + r.Frames); i++) taken[i] = true;

        var outv = new List<(int, int, T)>(runs.Count);
        foreach (var r in runs)
        {
            int a = r.Start, b = r.Frames;
            for (int k = 0; k < AnalysisTables.FreezeWordEdgeTicks; k++)
            {
                if (a - 1 < 0 || !Down(a - 1) || taken[a - 1]) break;
                a--; b++; taken[a] = true;
            }
            for (int k = 0; k < AnalysisTables.FreezeWordEdgeTicks; k++)
            {
                int e = a + b;
                if (!Down(e) || taken[e]) break;
                b++; taken[e] = true;
            }
            outv.Add((a, b, r.Value));
        }
        return outv;
    }

    /// <summary>時止めとカットインの端が重なったら後の区間の頭を前の区間の終わりまで遅らせる。</summary>
    /// <remarks>
    /// <see cref="Grow"/>を種類ごとに呼ぶので時止めのすぐ後にカットインが続くと間の1tickが両方に入る。例えば時止めが82〜121でカットインのフラグが123からなら122が重なる。
    /// 一方がもう一方に収まっているときは入れ子なので変えない。
    /// カットインを先に広げ、使ったtickを避けて時止めを広げる方法は使えない。時止めと同時に終わるカットインが次の1tickを先に取るので時止めに収まらなくなるため。
    /// </remarks>
    private static void SeparateStopsFromCutins(
        List<(int Start, int Frames, bool Mismatch)> stops,
        List<(int Start, int Frames, int CutSide)> cutins)
    {
        for (int i = 0; i < cutins.Count; i++)
        {
            for (int j = 0; j < stops.Count; j++)
            {
                var c = cutins[i];
                var s = stops[j];
                int ce = c.Start + c.Frames, se = s.Start + s.Frames;
                if (ce <= s.Start || se <= c.Start) continue;                    // 重ならない
                if (c.Start >= s.Start && ce <= se) continue;                    // カットインが時止めの中にある
                if (s.Start >= c.Start && se <= ce) continue;                    // 時止めがカットインの中にある
                if (s.Start < c.Start) cutins[i] = (se, ce - se, c.CutSide);     // 時止めが先
                else stops[j] = (ce, se - ce, s.Mismatch);                       // カットインが先
            }
        }
    }

    /// <summary>時止めで自機が止まっていた側（1 / 2）。片側に決まらなければ<c>null</c>。</summary>
    /// <remarks>
    /// VALIDが0だった側を返す。中のカットインの間は両側とも0になるのでその区間は調べない。
    /// 咲夜は時止めの間も動ける。咲夜ミラーではどちらも止まらないので<c>null</c>になる。
    /// </remarks>
    private static int? StoppedSide(
        int n, (bool? P1, bool? P2)[] flags, int start, int frames,
        List<(int Start, int Frames, int CutSide)> cutins)
    {
        var inside = new bool[n];
        foreach (var c in cutins)
            for (int i = Math.Max(0, c.Start); i < Math.Min(n, c.Start + c.Frames); i++) inside[i] = true;

        int down = 0;
        for (int i = Math.Max(0, start); i < Math.Min(n, start + frames); i++)
        {
            if (inside[i]) continue;
            down |= DownOf(flags[i]);
        }
        return SidesDown(down) == 1 ? OneSide(down) : null;
    }

    /// <summary>止まっていた区間を原因ごとに求め、帯の一覧にする。</summary>
    /// <remarks>
    /// カットインの間は時止めのタイマーも止まる。時止めの帯の長さは40 / 50 / 60tickに中のカットイン1本につき31tickを足した値になる。
    /// 入れ子かどうかは<see cref="Grow"/>で広げた後に判定する。広げる前だと端の1tickがはみ出して入れ子にならない。
    /// </remarks>
    private static List<FreezeSpan> BuildSpans(FreezeInput f)
    {
        int n = f.TickCount;
        var flags = ValidFlags(f);
        var stops = Grow(n, flags, TimeStopRuns(f));
        var cutins = Grow(n, flags, CutinRuns(f));
        SeparateStopsFromCutins(stops, cutins);
        var outv = new List<FreezeSpan>();
        var covered = new bool[n];

        void Cover(int start, int frames)
        {
            for (int i = Math.Max(0, start); i < Math.Min(n, start + frames); i++) covered[i] = true;
        }

        foreach (var (start, frames, mismatch) in stops)
        {
            var side = StoppedSide(n, flags, start, frames, cutins);
            // 両側が止まったときや全体がカットインに重なるときもサイドは決まらない。ミラーかどうかはキャラで判定する
            var kind = side is null && f.SakuyaMirror ? KindTimeStopMirror : KindTimeStop;
            // 片側だけが咲夜なら出した側は`side`から決まる
            int? lead = kind == KindTimeStopMirror ? TimeStopLead(f, start) : null;
            outv.Add(new FreezeSpan(start, frames, kind, Label(kind, side, lead), side,
                                    0, null, mismatch ? WarnStopSides : null)
            {
                Lead = lead,
            });
            Cover(start, frames);
        }
        foreach (var (start, frames, cutSide) in cutins)
        {
            int depth = stops.Any(s => s.Start <= start && start + frames <= s.Start + s.Frames) ? 1 : 0;
            // 両サイドが止まるので`Side`はnull。`cutSide`は攻撃を受けた側で、名前に出る側（攻撃した側）とは逆になる
            outv.Add(new FreezeSpan(start, frames, KindCutin, CutinLabel(f, start), null,
                                    depth, cutSide == 0 ? null : cutSide, null));
            Cover(start, frames);
        }
        outv.AddRange(LeftoverValidSpans(f, flags, covered));
        // 決着の後は止まっていてもVALIDが1なので`round_frames`から別に求める
        outv.AddRange(RoundOverSpans(f, outv));
        // 入れ子の帯は外側を先に並べる
        return outv.OrderBy(m => m.Index).ThenBy(m => m.Depth).ToList();
    }

    /// <summary>時止めでもカットインでもないのに両側が止まっていた区間を帯にする。</summary>
    /// <remarks>
    /// <c>FreezeWordEdgeTicks</c>以下の区間はフラグとVALIDのずれなので帯にしない。
    /// 片側だけ止まった区間も帯にしない。バトル開始の強制移動で、1Pが動き始めてから2Pが動き始めるまでの差であり、時止めではないため。
    /// </remarks>
    private static List<FreezeSpan> LeftoverValidSpans(
        FreezeInput f, (bool? P1, bool? P2)[] flags, bool[] covered)
    {
        var outv = new List<FreezeSpan>();
        int n = f.TickCount;
        var marks = Marks(f);

        var runs = new List<int[]>();
        int[]? cur = null;
        for (int i = 0; i < n; i++)
        {
            int down = DownOf(flags[i]);
            if (down == 0 || covered[i]) { cur = null; continue; }
            if (cur is not null && cur[2] == down) { cur[1]++; continue; }
            cur = [i, 1, down];
            runs.Add(cur);
        }
        foreach (var r in runs)
        {
            if (r[1] <= AnalysisTables.FreezeWordEdgeTicks) continue;
            if (SidesDown(r[2]) < 2) continue;      // 片側だけ止まった
            var kind = BothKind(marks, r[0]);
            // `BuildSpans`のカットインと同じく、特定できた攻撃を名前にする
            var label = kind == KindCutin ? CutinLabel(f, r[0]) : Label(kind);
            outv.Add(new FreezeSpan(r[0], r[1], kind, label, null, 0, null, null));
        }
        return outv;
    }

    /// <summary>ラウンドが終わって盤面が止まっている区間を帯にする。</summary>
    /// <remarks>
    /// 決着の後も<c>Player::on_tick</c>は両側とも最後まで動くのでVALIDでは分からない。<c>round_frames</c>が進まないことで見分ける。<c>round_frames</c>は演出の間も進むので演出と間違えることはない。
    /// <c>result_state</c>が0以外のtickだけを帯にする。次のラウンドの頭でも、<c>round_frames</c>は0に戻って数tick止まるため。
    /// <c>result_state</c>を読めないtickでは最後に読めた値を使う。決着は取り消されないので未決着とみなすと続いている帯が途中で切れてしまう。
    /// ほかの帯と重なるtickは除く。
    /// </remarks>
    private static List<FreezeSpan> RoundOverSpans(FreezeInput f, List<FreezeSpan> spans)
    {
        var outv = new List<FreezeSpan>();
        var rf = f.Series("round_frames");
        var rs = f.Series("result_state");
        if (rf is null || rs is null) return outv;
        int n = f.TickCount;

        var covered = new bool[n];
        foreach (var m in spans)
            for (int i = Math.Max(0, m.Index); i < Math.Min(n, m.Index + m.Frames); i++) covered[i] = true;

        var runs = new List<int[]>();
        int[]? cur = null;
        bool decided = At(rs, 0) is { } first && (long)first != 0;
        for (int i = 1; i < Math.Min(n, rf.Length); i++)
        {
            var v = At(rs, i);
            if (v is not null) decided = (long)v.Value != 0;
            var a = rf[i - 1];
            var b = rf[i];
            if (a is null || b is null || (long)a.Value != (long)b.Value || !decided || covered[i])
            {
                cur = null;
                continue;
            }
            if (cur is not null && cur[0] + cur[1] == i) { cur[1]++; continue; }
            cur = [i, 1];
            runs.Add(cur);
        }
        foreach (var r in runs)
        {
            if (r[1] < AnalysisTables.RoundOverMinTicks) continue;
            outv.Add(new FreezeSpan(r[0], r[1], KindRoundOver, Label(KindRoundOver), null,
                                    0, null, null));
        }
        return outv;
    }

    /// <summary>カットインの帯の名前。攻撃を特定できれば<c>1P C2</c>のような名前、できなければ「カットイン」。</summary>
    /// <remarks><c>Cards</c>がないときも「カットイン」になる。特定できなかったのか調べていないのかは<see cref="FreezeResult.Named"/>で分かる。</remarks>
    private static string CutinLabel(FreezeInput f, int start) =>
        f.Cards is null ? Label(KindCutin) : f.Cards.CutinLabel(start);

    /// <summary>作った帯に画面で名前を出すための値（<c>PointNamed</c> / <c>LabelSide</c> / <c>LabelSrc</c>）を付ける。</summary>
    private static List<FreezeSpan> FinishSpans(FreezeInput f, List<FreezeSpan> spans) =>
        MarkLabelSource(f, MarkNamedElsewhere(f, spans));

    /// <summary>シークバーのほかの表示から何の停止か分かるカットインの帯に<see cref="FreezeSpan.PointNamed"/>を付ける。</summary>
    /// <remarks>
    /// 付けるのは次のどちらかのとき。
    /// シークバーの点が同じ攻撃の名前を出している（<c>CutinNamedByPoint</c>）
    /// ラウンド終了の演出（<see cref="CutinIsRoundEnd"/>）
    /// ラウンド終了の演出では帯の名前も「ラウンド終了」に変える。凡例は<c>PointNamed</c>を見ずに名前を数えるので変えないと凡例に「カットイン」が残る。
    /// <c>Kind</c>は変えない。帯の塗りまで消えると弾が動かない理由が画面から分からなくなるため。
    /// </remarks>
    private static List<FreezeSpan> MarkNamedElsewhere(FreezeInput f, List<FreezeSpan> spans)
    {
        var marks = Marks(f);
        for (int k = 0; k < spans.Count; k++)
        {
            var m = spans[k];
            if (!string.Equals(m.Kind, KindCutin, StringComparison.Ordinal))
            {
                spans[k] = m with { PointNamed = false };
                continue;
            }
            bool over = CutinIsRoundEnd(f, marks, m.Index);
            // 攻撃を調べていないときは点が名前を出しているとは言えない
            bool byPoint = f.Cards is not null && f.Cards.CutinNamedByPoint(m.Index);
            spans[k] = m with
            {
                PointNamed = byPoint || over,
                Label = over ? Label(KindRoundOver) : m.Label,
            };
        }
        return spans;
    }

    /// <summary>カットインの帯がラウンド終了の演出か。</summary>
    /// <remarks>
    /// <c>global_state</c> bit11 / bit12は攻撃宣言（<c>0x00404146</c>）とラウンド終了の1フレーム目（<c>0x004178EA</c>〜<c>0x00417911</c>）の両方が立てる。ビットでは区別できないので近くで<c>pN_life_raw</c>が0になったかで見分ける。
    /// 攻撃を特定できた帯はラウンド終了とみなさない。攻撃を調べていないときは特定できるかどうか分からないので<c>false</c>を返す。
    /// </remarks>
    private static bool CutinIsRoundEnd(FreezeInput f, SortedDictionary<int, string> marks, int start)
    {
        if (f.Cards is null) return false;
        if (f.Cards.CutinCard(start) is not null || f.Cards.CutinBoss(start) is not null) return false;
        return string.Equals(BothKind(marks, start), KindRoundEnd, StringComparison.Ordinal);
    }

    /// <summary>帯の名前に出ているサイドと攻撃の種類を<c>LabelSide</c>と<c>LabelSrc</c>に入れる。画面が文字の色を決めるのに使う。</summary>
    /// <remarks>
    /// サイドの決め方は種別で違う。
    /// <c>time_stop</c>: 時止めを出した側（<c>3 - Side</c>）
    /// <c>time_stop_mirror</c>: 時止めを出した側（<c>Lead</c>）。決まらなければ<c>null</c>
    /// <c>cutin</c>: <see cref="CardEvents.CutinParts"/>が返す側。名前を「ラウンド終了」に変えた帯には付けない
    /// 画面が名前の文字列からサイドを読み取ると文言を変えたときに色が変わってしまう。
    /// </remarks>
    private static List<FreezeSpan> MarkLabelSource(FreezeInput f, List<FreezeSpan> spans)
    {
        for (int k = 0; k < spans.Count; k++)
        {
            var m = spans[k];
            int? side = null;
            string? src = null;
            if (string.Equals(m.Kind, KindTimeStop, StringComparison.Ordinal) && m.Side is not null)
            {
                side = 3 - m.Side.Value;
                src = KindTimeStop;
            }
            else if (string.Equals(m.Kind, KindTimeStopMirror, StringComparison.Ordinal))
            {
                side = m.Lead;
                src = KindTimeStop;
            }
            else if (string.Equals(m.Kind, KindCutin, StringComparison.Ordinal) && f.Cards is not null)
            {
                var parts = f.Cards.CutinParts(m.Index);
                if (string.Equals(parts.Text, m.Label, StringComparison.Ordinal))
                {
                    side = parts.Side;
                    src = parts.Source;
                }
            }
            // サイドが決まらなければ攻撃の種類も入れない。画面の色はサイドと種類の組で決まるため
            spans[k] = m with { LabelSide = side, LabelSrc = side is null ? null : src };
        }
        return spans;
    }

    /// <summary>咲夜ミラーで時止めを出した側（1 / 2）。決まらなければ<c>null</c>。</summary>
    /// <remarks>
    /// 時止めのフラグは1つの処理（<c>0x0040C3F0</c>）が両サイドに同じ値を書くのでフラグからは分からない。咲夜のスクリプトはカードアタックの発動から40tick目（<c>t=40</c>）にフラグを立てる。この間隔から推定する。
    /// 1. フラグが立ち始めたtickを求める（<see cref="TimeStopHead"/>）
    /// 2. それより前の発動ごとにフラグが立つまでのtick数を数える。カットインの間はスクリプトが進まないので数えない
    /// 3. 40との差が許容に入る発動が1つならその側、2つ以上なら差がいちばん小さい側を返す。差が同じなら<c>null</c>
    /// 被弾窓の頭より前の発動も調べる。被弾窓の中だけでは決まらない帯が増えるため。
    /// </remarks>
    private static int? TimeStopLead(FreezeInput f, int start)
    {
        if (f.Cards is null) return null;
        int head = TimeStopHead(f, start);
        int lo = AnalysisTables.TimeStopLeadTicks + AnalysisTables.TimeStopLeadTolLo;
        int hi = AnalysisTables.TimeStopLeadTicks + AnalysisTables.TimeStopLeadTolHi;
        var got = new List<(int Dist, int Side)>();
        foreach (var e in f.Cards.Cards())
        {
            int d = head - e.Index;
            if (d <= 0) continue;
            d -= CutinTicksBetween(f, e.Index, head);
            if (d >= lo && d <= hi)
                got.Add((Math.Abs(d - AnalysisTables.TimeStopLeadTicks), e.Side));
        }
        if (got.Count == 0) return null;
        if (got.Count == 1) return got[0].Side;
        var near = got.OrderBy(t => t.Dist).ToList();
        return near[0].Dist == near[1].Dist ? null : near[0].Side;
    }

    /// <summary>時止めのフラグが立ち始めたtick。帯が被弾窓の頭で切れているときは被弾窓の前まで調べるので負の値になることがある。</summary>
    /// <remarks>
    /// <paramref name="start"/>でフラグが立っていなければ<paramref name="start"/>を返す。<see cref="Grow"/>が広げた1tickにはフラグが立っていないため。
    /// さかのぼるループは必ず終わる。被弾窓の前の記録は最大<c>PreMaxTicks</c>で、その外は値が<c>null</c>なのでフラグが立っていないとみなすため。
    /// </remarks>
    private static int TimeStopHead(FreezeInput f, int start)
    {
        int i = start;
        if (!TimeStopGateUp(f, i)) return i;
        while (TimeStopGateUp(f, i - 1)) i--;
        return i;
    }

    /// <summary>時止めのフラグ（<c>pN_game_flags</c> bit0）がどちらかのサイドに立っているか。被弾窓の前のtickも調べられる。読めないtickは立っていないとみなす。</summary>
    private static bool TimeStopGateUp(FreezeInput f, int i)
    {
        for (int n = 1; n <= 2; n++)
        {
            var v = f.Cards?.ExtAt($"p{n}_game_flags", i);
            if (v is not null && (U32(v.Value) & AnalysisTables.GfTimeStop) != 0) return true;
        }
        return false;
    }

    /// <summary><c>[a, b)</c>のうちカットインの演出（<c>global_state</c> bit11 / bit12）が出ているtickの数。被弾窓の前も数える。</summary>
    private static int CutinTicksBetween(FreezeInput f, int a, int b)
    {
        if (f.Cards is null) return 0;
        uint mask = AnalysisTables.GsFreezeP1 | AnalysisTables.GsFreezeP2;
        int got = 0;
        for (int i = a; i < b; i++)
        {
            var v = f.Cards.ExtAt("global_state", i);
            if (v is not null && (U32(v.Value) & mask) != 0) got++;
        }
        return got;
    }

    /// <summary>停止のきっかけになる変化があったtickと、その種別。両側が止まった帯の種別を決めるのに使う。</summary>
    /// <remarks>
    /// 帯の位置と長さには影響しない。近くにきっかけのない帯は「両サイドが停止」になる。
    /// カットイン: <c>pN_boss_attacks</c>か<c>pN_boss_reversals</c>が増えた、<c>pN_boss_type</c>が0から変わった、または<c>pN_gauge</c>が減った（カードアタックの発動）
    /// ラウンドの決着: <c>pN_life_raw</c>が0になった
    /// ラウンド開始: <c>flags</c>の<c>players</c>のビットが0から1になった
    /// ゲージの減る量は条件にしない。C2は−100、C3は−200、C4は−300、クイックは残り全部と、レベルごとに違うため。
    /// <c>pN_charge</c>が0になったことは使わない。カードアタックでないことが多いため。
    /// 残機（<c>pN_lives</c>）が減ったことも使わない。ライフが残る被弾ではゲームが止まらないため。
    /// </remarks>
    private static SortedDictionary<int, string> Marks(FreezeInput f)
    {
        var marks = new SortedDictionary<int, string>();

        void Mark(int i, string kind)
        {
            int rank = Array.IndexOf(MarkPriority, kind);
            if (rank < 0) throw new ArgumentException("契機の優先順に無い種別: " + kind);
            if (!marks.TryGetValue(i, out var old) || rank > Array.IndexOf(MarkPriority, old))
                marks[i] = kind;
        }

        void Scan(string name, Func<double, double, bool> pred, string kind)
        {
            var col = f.Series(name);
            if (col is null) return;
            double? prev = null;
            for (int i = 0; i < Math.Min(f.TickCount, col.Length); i++)
            {
                var v = col[i];
                if (v is null) { prev = null; continue; }
                if (prev is not null && pred(prev.Value, v.Value)) Mark(i, kind);
                prev = v;
            }
        }

        for (int n = 1; n <= 2; n++)
        {
            Scan($"p{n}_boss_attacks", (a, b) => b > a, KindCutin);
            Scan($"p{n}_boss_reversals", (a, b) => b > a, KindCutin);
            Scan($"p{n}_boss_type", (a, b) => a == 0 && b != 0, KindCutin);
            Scan($"p{n}_gauge", (a, b) => b < a - AnalysisTables.GaugeDropEps, KindCutin);
            Scan($"p{n}_life_raw", (a, b) => a != 0 && b == 0, KindRoundEnd);
        }

        // ラウンド開始。`players`のビットは両サイドのPlayerをメモリから読めたtickにDLLが立てる
        var fl = f.Series("flags");
        if (fl is not null)
        {
            bool? prev = null;
            for (int i = 0; i < Math.Min(f.TickCount, fl.Length); i++)
            {
                var v = fl[i];
                if (v is null) { prev = null; continue; }
                bool on = (U32(v.Value) & AnalysisTables.FlagPlayersValid) != 0;
                if (prev == false && on) Mark(i, KindRoundStart);
                prev = on;
            }
        }
        return marks;
    }

    /// <summary>両側が止まった帯の種別。帯の頭から<see cref="AnalysisTables.FreezeMarkTol"/>tick以内でいちばん近いきっかけの種別を返す。なければ<see cref="KindBoth"/>。</summary>
    private static string BothKind(SortedDictionary<int, string> marks, int start)
    {
        // 近い順に調べる（0, -1, 1, -2, 2）
        for (int d = 0; d <= AnalysisTables.FreezeMarkTol; d++)
        {
            if (d == 0)
            {
                if (marks.TryGetValue(start, out var here)) return here;
                continue;
            }
            if (marks.TryGetValue(start - d, out var lo)) return lo;
            if (marks.TryGetValue(start + d, out var hi)) return hi;
        }
        return KindBoth;
    }

    /// <summary>両者が咲夜か。キャラを読めなければ<c>false</c>。</summary>
    private static bool SakuyaMirrorOf(Window w)
    {
        for (int n = 1; n <= 2; n++)
        {
            var col = w.Series($"p{n}_character");
            if (col is null) return false;
            long? got = null;
            for (int i = 0; i < col.Length; i++)
            {
                if (col[i] is null) continue;
                long v = (long)col[i]!.Value;
                if (got is null) got = v;
                else if (got.Value != v) return false;      // 被弾窓の途中でキャラは変わらないので値が2種類あれば読めていないとみなす
            }
            if (got is null || got.Value != AnalysisTables.CharSakuya) return false;
        }
        return true;
    }

    private static double? At(double?[]? col, int i) =>
        col is not null && (uint)i < (uint)col.Length ? col[i] : null;

    private static bool? Bit(double? v, uint mask) => v is null ? null : (U32(v.Value) & mask) != 0;

    /// <summary>u32の列の値を元のビット列に戻す。floatや符号付きの列には使わない。</summary>
    private static uint U32(double v) => unchecked((uint)(long)v);
}

/// <summary>ゲームが止まっていた1つの区間。</summary>
/// <param name="Index">始まりの位置（被弾窓の頭からのtick）。</param>
/// <param name="Frames">長さ（tick）。</param>
/// <param name="Kind">種別（<c>FreezeSpans.Kind*</c>）。画面で処理を分けるときは名前ではなくこの値を使う。</param>
/// <param name="Label">画面に出す日本語の名前。</param>
/// <param name="Side">自機が動けない側（1 / 2）。両側が止まるときと、ミラーのときと、決まらないときは<c>null</c>。盤面はこの値に関係なく両サイドとも止まる。</param>
/// <param name="Depth">入れ子の深さ。0 = 外側、1 = 時止めの中のカットイン。</param>
/// <param name="CutSide">カットインの演出が出ているサイド（攻撃を受けた側か、ラウンドに負けた側）。両方に出ているときと、演出のビットがない帯では<c>null</c>。</param>
/// <param name="Warn">画面に出す警告。なければ<c>null</c>。</param>
public readonly record struct FreezeSpan(int Index, int Frames, string Kind, string Label,
                                         int? Side, int Depth, int? CutSide,
                                         string? Warn)
{
    /// <summary>この帯の名前をシークバーに書くのを省くかどうか。同じ攻撃の点など、ほかの表示が同じことを示していれば省く。</summary>
    /// <remarks>凡例は<see cref="Label"/>を数えるので<c>true</c>でも<see cref="Label"/>は消さない。</remarks>
    public bool PointNamed { get; init; }

    /// <summary>名前の頭に出ているサイド（<c>1P C2</c>なら1）。名前にサイドがなければ<c>null</c>。</summary>
    /// <remarks>画面が文字の色を決めるのに使う。自機が動けない側（<see cref="Side"/>）や演出が出ているサイド（<see cref="CutSide"/>）とは違う。</remarks>
    public int? LabelSide { get; init; }

    /// <summary>名前に出ている攻撃の種類。<see cref="LabelSide"/>が<c>null</c>なら<c>null</c>。</summary>
    /// <remarks>
    /// <c>gauge</c>: 通常のカードアタック
    /// <c>quick</c>: クイックで撃ったカードアタック
    /// <c>spell</c>: スペルポイントで出たカードアタック
    /// <c>boss</c>: ボスアタック
    /// <c>reversal</c>: ボスリバーサル
    /// <c>time_stop</c>: 咲夜の時止め
    /// </remarks>
    public string? LabelSrc { get; init; }

    /// <summary>咲夜ミラーで時止めを出した側（1 / 2）。ミラーでないときと、決まらないときは<c>null</c>。</summary>
    public int? Lead { get; init; }
}

/// <summary>1つの被弾窓の帯。</summary>
public sealed class FreezeResult
{
    public FreezeResult(IReadOnlyList<FreezeSpan> spans, bool named)
    {
        Spans = spans; Named = named;
    }

    /// <summary>どの攻撃で止まったかを調べたか。</summary>
    /// <remarks><c>false</c>なら名前が「カットイン」の帯は攻撃を特定できなかったのではなく調べていない。<c>true</c>でも特定できない帯はある。</remarks>
    public bool Named { get; }

    /// <summary>帯の一覧。始まりの順に並べ、同じtickから始まる帯は外側を先にする。</summary>
    public IReadOnlyList<FreezeSpan> Spans { get; }

    /// <summary>帯に付いた警告。同じ文は1つにまとめる。</summary>
    public IReadOnlyList<string> Warnings
    {
        get
        {
            var seen = new List<string>();
            foreach (var m in Spans)
                if (m.Warn is not null && !seen.Contains(m.Warn, StringComparer.Ordinal)) seen.Add(m.Warn);
            return seen;
        }
    }
}

/// <summary>帯の計算に使う値だけを<see cref="Window"/>から取り出したもの。</summary>
/// <remarks>
/// 自己検査で合成した値から帯を作れるように<see cref="Window"/>と分けている。
/// ない列に既定値を返すなどの補いをしない。補うと、本番では例外になる入力が自己検査で通ってしまう。
/// </remarks>
public sealed class FreezeInput
{
    private readonly Dictionary<string, double?[]> _cols;

    public FreezeInput(int tickCount, Dictionary<string, double?[]> cols,
                       bool sakuyaMirror = false, CardEvents? cards = null)
    {
        TickCount = tickCount;
        _cols = cols;
        SakuyaMirror = sakuyaMirror;
        Cards = cards;
    }

    public int TickCount { get; }

    /// <summary>カードアタックとボスアタックの起点。帯の名前と、被弾窓の前のtickの値に使う。調べていなければ<c>null</c>。</summary>
    /// <remarks>起点が0件のときは<c>null</c>にしない。「調べていない」と「特定できなかった」を区別するため。</remarks>
    public CardEvents? Cards { get; }

    /// <summary>両者が咲夜か。キャラを読めなければ<c>false</c>。</summary>
    public bool SakuyaMirror { get; }

    /// <summary>主リングの列。なければ<c>null</c>。</summary>
    public double?[]? Series(string name) => _cols.TryGetValue(name, out var col) ? col : null;

    /// <summary>列の表のコピー。自己検査で一部の列だけを変えて計算し直すときに使う。</summary>
    public Dictionary<string, double?[]> Snapshot() => new(_cols, StringComparer.Ordinal);
}
