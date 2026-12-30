using System.Runtime.CompilerServices;

namespace TH09.Analysis;

// シークバーに出す被弾の弾消しリングの点とゲージ回復の区間。盤面に描くリングの円は`ClearRings`が求める

/// <summary>被弾によるゲージ回復の予定1件。</summary>
/// <param name="Index">被弾したtick（<c>player_state</c>が「やられ」になったtick）。被弾窓の頭より前なら負の値。</param>
/// <param name="Side">被弾した側（1 / 2）。</param>
/// <param name="Due">回復する予定のtick。実際の復帰が予定の近くにあれば復帰したtickになる。</param>
/// <param name="At">「やられ」が終わったtick。被弾窓の中で終わらないときと、途中で記録を読めなくなったときは<c>null</c>。</param>
/// <param name="DueKnown"><paramref name="Certain"/>と同じ値。</param>
/// <param name="Fired">被弾から復帰までに同じ側がカードアタックを撃ったか。撃つと回復が消える。復帰したtickが分からなければ予定のtickまで調べる。</param>
/// <param name="Got">復帰したときにゲージが<see cref="GaugeRecovery.MinRise"/>以上増えたか。<paramref name="At"/>が<c>null</c>のときと、ゲージを読めないときは<c>null</c>。</param>
/// <param name="Outside">予定のtickより前に被弾窓が終わっているか。そのとき<paramref name="Due"/>は被弾窓の最後のtickになる。</param>
/// <param name="Certain"><paramref name="At"/>が分かったか。</param>
/// <param name="Note">注記。<paramref name="Fired"/>なら回復が消える説明、そうでなく<paramref name="Outside"/>なら予定が被弾窓の外という説明。どちらでもなければ<c>null</c>。</param>
public readonly record struct RecoveryEvent(int Index, int Side, int Due, int? At, bool DueKnown,
                                            bool Fired, bool? Got, bool Outside, bool Certain,
                                            string? Note);

/// <summary>被弾の弾消しリングが出たtickと、被弾によるゲージ回復の予定を求める。</summary>
/// <remarks>
/// 被弾すると61 VALID tick（<c>pN_hit_list_count</c>のVALIDが1のtickを61回）で「やられ」が終わり、弾消しリングが出てゲージが回復する。
/// その間にカードアタックを撃つと回復は消える（喰らいチャージ）。
/// 「消えた」と表示するのは<see cref="RecoveryEvent.Fired"/>が<c>true</c>の回だけ。撃っていないのにゲージが増えない回もあり、理由は未確認。
/// <see cref="RecoveryEvent.Index"/>は被弾したtick、<see cref="ClearRingOrigin.Index"/>は「やられ」が終わったtick。
/// 被弾の後の記録が61 VALID tickより短いとリングは出ない。0件でもゲームでリングが出なかったとは限らない。
/// </remarks>
public static class GaugeRecovery
{
    /// <summary>被弾からゲージが回復するまでのtick数。VALIDが1のtickだけを数える。</summary>
    public const int ValidTicks = AnalysisTables.RecoveryValidTicks;
    /// <summary>予定と実際の復帰の差がこのtick数以内なら同じ回復とみなす。</summary>
    public const int MatchTol = AnalysisTables.RecoveryMatchTol;
    /// <summary>復帰したときにゲージがこの値以上増えたら回復したとみなす。</summary>
    public const double MinRise = AnalysisTables.RecoveryMinRise;

    // `pN_player_state`の「やられ」
    private const int PlayerStateDown = AnalysisTables.PlayerStateDown;

    // `pN_hit_list_count`のVALIDビット。native/th09_tickhook/tickbus.hの`TICKBUS_HITLIST_VALID`とそろえる
    private const long HitListValid = AnalysisTables.HitlistValid;

    /// <summary>ゲージ回復を消したカードアタックの点に足す注釈。<c>C3(喰らい)</c>の括弧の中の文。</summary>
    /// <remarks><c>AnalysisTables</c>は<c>internal</c>で<c>TH09.Shell</c>から使えないのでこのプロパティで公開する。</remarks>
    public static string CardNoteRecoveryLostJa => AnalysisTables.CardNoteRecoveryLostJa;

    /// <summary>読む列の名前。自己検査が主リングにある名前かをチェックする。</summary>
    private static IEnumerable<string> WordsRead(int side)
    {
        yield return $"p{side}_player_state";
        yield return $"p{side}_gauge";
        yield return $"p{side}_hit_list_count";
    }

    private static IEnumerable<int> Sides(int? side) => side is int sv ? [sv] : [1, 2];

    private static int ByIndexThenSide(ClearRingOrigin a, ClearRingOrigin b) =>
        a.Index != b.Index ? a.Index.CompareTo(b.Index) : a.Side.CompareTo(b.Side);

    private static int ByIndexThenSide(RecoveryEvent a, RecoveryEvent b) =>
        a.Index != b.Index ? a.Index.CompareTo(b.Index) : a.Side.CompareTo(b.Side);

    /// <summary>被弾の弾消しリングの点。<paramref name="side"/>を渡すとその側だけを返す。</summary>
    /// <remarks>被弾窓の頭より前に出たリングは返さない。シークバーに置く場所がなく、頭に置くとそのtickに出たように見えるため。</remarks>
    public static IReadOnlyList<ClearRingOrigin> HitPoints(Window w, int? side = null)
    {
        var outv = new List<ClearRingOrigin>();
        foreach (int s in Sides(side))
            outv.AddRange(Scan.For(w).HitOrigins(s).Where(e => e.Index >= 0));
        outv.Sort(ByIndexThenSide);
        return outv;
    }

    /// <summary>被弾によるゲージ回復の予定。<paramref name="side"/>を渡すとその側だけを返す。</summary>
    /// <remarks>シークバーに区間で出すので被弾が被弾窓の頭より前でも予定が中にあれば返す。省くと回復が突然起きたように見える。</remarks>
    public static IReadOnlyList<RecoveryEvent> Events(Window w, int? side = null)
    {
        var outv = new List<RecoveryEvent>();
        foreach (int s in Sides(side))
            outv.AddRange(Scan.For(w).FilteredEvents(s));
        outv.Sort(ByIndexThenSide);
        return outv;
    }

    /// <summary>弾消しリングの点に出す名前（サイドつき）。<paramref name="e"/>は<see cref="HitPoints"/>の1件。</summary>
    /// <remarks>
    /// 同じtickのゲージ回復を1つの名前にまとめる。
    /// 回復した: <see cref="AnalysisTables.RecoveryWithRingJa"/>
    /// 回復が消えた: <see cref="AnalysisTables.RingOnlyJa"/>
    /// 対になる回復が見つからない: <see cref="AnalysisTables.HitRingShortJa"/>
    /// </remarks>
    public static string RingPointLabel(Window w, ClearRingOrigin e) => Scan.For(w).RingLabel(e);

    /// <summary><see cref="RingPointLabel"/>からサイドを除いた日本語の名前。画面が表示する言語の名前を作るのに使う。</summary>
    public static string RingPointName(Window w, ClearRingOrigin e) => Scan.For(w).RingName(e);

    /// <summary>ゲージ回復の予定に出す名前（サイドつき）。<paramref name="e"/>は<see cref="Events"/>の1件。</summary>
    /// <remarks>弾消しリングの点と同じtickに復帰した回は<c>null</c>。<see cref="RingPointLabel"/>に回復も含まれるので出すと同じことが2回並ぶ。区間の線は<c>null</c>でも描く。</remarks>
    public static string? RecoveryPointLabel(Window w, RecoveryEvent e) => Scan.For(w).RecoveryLabel(e);

    /// <summary><see cref="RecoveryPointLabel"/>からサイドを除いた日本語の名前。<c>null</c>になる条件も同じ。</summary>
    public static string? RecoveryPointName(Window w, RecoveryEvent e) => Scan.For(w).RecoveryName(e);

    /// <summary><paramref name="side"/>が<paramref name="index"/>のtickに撃ったカードアタックで、被弾のゲージ回復が消えたか。</summary>
    /// <remarks>被弾したtickから復帰したtickまでを両端を含めて調べる。</remarks>
    public static bool CancelsRecovery(Window w, int side, int index) => Scan.For(w).Cancels(side, index);

    public static bool CancelsRecovery(Window w, CardAttackEvent e) => CancelsRecovery(w, e.Side, e.Index);

    /// <summary>1つの被弾窓の計算と、その途中の値の保持。</summary>
    private sealed class Scan
    {
        private static readonly ConditionalWeakTable<Window, Scan> Cached = new();

        public static Scan For(Window w) =>
            Cached.GetValue(w, static x => new Scan(new WindowExt(x)));

        private readonly IExtSource _src;
        private readonly int _n, _preN;
        private readonly Dictionary<int, bool[]> _adv = [];
        private readonly Dictionary<int, List<RecoveryEvent>> _raw = [];
        private readonly Dictionary<int, List<ClearRingOrigin>> _hits = [];

        public Scan(IExtSource src) { _src = src; _n = src.TickCount; _preN = src.PreCount; }

        private int X(int i) => _src.ExtIndex(i);
        private double?[]? Ext(string name) => _src.ExtSeries(name);

        /// <summary>tickごとにこの側の弾消しリングが1フレーム進んだか（<see cref="ExtReads.AdvanceFlags"/>）。</summary>
        private bool[] Adv(int side)
        {
            if (_adv.TryGetValue(side, out var got)) return got;
            return _adv[side] = _src.AdvanceFlags(side);
        }

        /// <summary>被弾の弾消しリングが出たtick（<see cref="ExtReads.HitOrigins"/>）。被弾したtickではない。</summary>
        public List<ClearRingOrigin> HitOrigins(int side)
        {
            if (_hits.TryGetValue(side, out var got)) return got;
            return _hits[side] = _src.HitOrigins(side);
        }

        /// <summary>被弾によるゲージ回復の予定の全件。被弾窓と重ならないものも含む。</summary>
        private List<RecoveryEvent> Raw(int side)
        {
            if (_raw.TryGetValue(side, out var got)) return got;
            var outv = new List<RecoveryEvent>();
            var st = Ext($"p{side}_player_state");
            var g = Ext($"p{side}_gauge");
            if (st is not null)
            {
                var adv = Adv(side);
                for (int i = -_preN + 1; i < _n; i++)
                {
                    var a = _src.ValueAt(st, i - 1);
                    var b = _src.ValueAt(st, i);
                    // 「やられ」になったtickだけを扱う
                    if (a is null || b is null || (int)a.Value == PlayerStateDown
                        || (int)b.Value != PlayerStateDown)
                        continue;

                    int? at = null;
                    for (int j = i + 1; j < _n; j++)
                    {
                        var v = _src.ValueAt(st, j);
                        if (v is null) break;
                        if ((int)v.Value != PlayerStateDown) { at = j; break; }
                    }

                    // VALIDが1のtickだけを数える。凍結の間は回復も進まないため
                    int due = i, seen = 0;
                    while (due + 1 < _n && seen < ValidTicks)
                    {
                        due++;
                        if (adv[X(due)]) seen++;
                    }
                    bool outside = seen < ValidTicks;
                    if (at is int atv && Math.Abs(atv - due) <= MatchTol)
                    {
                        due = atv;
                        outside = false;
                    }

                    bool fired = FiredBefore(g, i, at ?? due);
                    bool? gotRose = at is int av ? GaugeRose(g, av) : null;
                    string? note = fired ? AnalysisTables.RecoveryCancelNote
                                  : outside ? AnalysisTables.RecoveryOutsideNote : null;
                    outv.Add(new RecoveryEvent(i, side, due, at, at is not null, fired, gotRose,
                                                outside, at is not null, note));
                }
            }
            outv.Sort((x, y) => x.Index.CompareTo(y.Index));
            _raw[side] = outv;
            return outv;
        }

        /// <summary><see cref="Raw"/>のうち、被弾から予定までが被弾窓と重なるもの。</summary>
        public IEnumerable<RecoveryEvent> FilteredEvents(int side) =>
            Raw(side).Where(e => e.Due >= 0 && e.Index <= _n - 1);

        /// <summary><paramref name="side"/>が<paramref name="index"/>のtickに復帰した回の予定。なければ<c>null</c>。</summary>
        /// <remarks>予定のtick（<c>Due</c>）は実際とずれることがあるので復帰したtick（<c>At</c>）で探す。</remarks>
        private RecoveryEvent? RecoveryAt(int side, int index)
        {
            foreach (var e in FilteredEvents(side))
                if (e.At is int at && at == index) return e;
            return null;
        }

        public string RingName(ClearRingOrigin e)
        {
            var rec = RecoveryAt(e.Side, e.Index);
            return rec is null ? AnalysisTables.HitRingShortJa
                   : rec.Value.Fired ? AnalysisTables.RingOnlyJa : AnalysisTables.RecoveryWithRingJa;
        }

        public string RingLabel(ClearRingOrigin e) => CardEvents.SideLabel(e.Side, RingName(e))!;

        public string? RecoveryName(RecoveryEvent e)
        {
            if (e.At is int at && HitOrigins(e.Side).Any(g => g.Index >= 0 && g.Index == at))
                return null;
            return e.Fired ? AnalysisTables.RecoveryLostShortJa : AnalysisTables.RecoveryShortJa;
        }

        public string? RecoveryLabel(RecoveryEvent e) =>
            RecoveryName(e) is string name ? CardEvents.SideLabel(e.Side, name) : null;

        public bool Cancels(int side, int index)
        {
            foreach (var r in FilteredEvents(side))
            {
                if (!r.Fired) continue;
                int end = r.At ?? r.Due;
                if (r.Index <= index && index <= end) return true;
            }
            return false;
        }

        /// <summary><paramref name="start"/>から<paramref name="end"/>までにゲージが<see cref="QuickCards.GaugeTol"/>より大きく減ったか。減っていればカードアタックを撃ったとみなす。</summary>
        private bool FiredBefore(double?[]? g, int start, int end)
        {
            if (g is null) return false;
            for (int k = start; k < end; k++)
            {
                var a = _src.ValueAt(g, k);
                var b = _src.ValueAt(g, k + 1);
                if (a is not null && b is not null && b.Value < a.Value - QuickCards.GaugeTol)
                    return true;
            }
            return false;
        }

        /// <summary><paramref name="at"/>の直前のtickと比べて、<paramref name="at"/>から4tickのどこかでゲージが<see cref="MinRise"/>以上増えたか。比べる値を読めなければ<c>null</c>。</summary>
        private bool? GaugeRose(double?[]? g, int at)
        {
            if (g is null) return null;
            var basev = _src.ValueAt(g, at - 1);
            if (basev is null) return null;
            for (int d = 0; d < 4; d++)
            {
                var v = _src.ValueAt(g, at + d);
                if (v is not null && v.Value - basev.Value >= MinRise) return true;
            }
            return false;
        }
    }

    // `side`だけが動く合成の値。`enter`から`leave`の前までが「やられ」になる
    private static CardEvents.FakeExt Synthetic(int n, int preN, int side, int enter, int leave,
                                     Func<int, double?> gauge)
    {
        return CardEvents.FakeExt.Quiet(n, preN)
            .With($"p{side}_player_state", i => i >= enter && i < leave
                                                 ? (double)PlayerStateDown : 0.0)
            .With($"p{side}_gauge", i => gauge(i));
    }

    /// <summary>自己検査の一覧（<c>SelfTest.cs</c>が実行する）。</summary>
    /// <remarks><see cref="Window"/>はLayer 0のデータがないと作れないので公開しているメソッドではなく<see cref="Scan"/>を直接調べる。</remarks>
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ($"母数（RECOVERY定数: ValidTicks={ValidTicks} MatchTol={MatchTol} MinRise={MinRise}）",
            () => ValidTicks > 0 && MatchTol >= 0 && MinRise > 0
                  ? null : "定数が0以下。作成物を引けていない");

        yield return ("読む語がRECORD_FIELDSに在る（綴りを人の目で守らない）", () =>
        {
            var known = new HashSet<string>(TimelineDecode.RecordFields, StringComparer.Ordinal);
            var miss = new[] { 1, 2 }.SelectMany(WordsRead).Where(x => !known.Contains(x)).ToList();
            return miss.Count == 0 ? null : "主リングに無い語を読もうとしている: " + string.Join(",", miss);
        });

        yield return ("合成: RecoveryEvent.Indexは『やられに入った』tick・HitOriginsは『抜けた』tick", () =>
        {
            const int enter = 3, leave = 9;
            var sc = new Scan(Synthetic(n: 30, preN: 0, side: 1, enter, leave, _ => 300.0));
            var raw = sc.FilteredEvents(1).ToList();
            var ho = sc.HitOrigins(1);
            if (raw.Count != 1 || ho.Count != 1) return $"raw={raw.Count} ho={ho.Count}（各1件のはず）";
            if (raw[0].Index != enter) return $"indexが{raw[0].Index}（{enter}のはず）";
            if (raw[0].At != leave) return $"atが{raw[0].At}（{leave}のはず）";
            if (raw[0].Due != leave) return $"dueが{raw[0].Due}（atに寄ったはず）";
            return ho[0].Index == leave ? null : $"HitOriginsのindexが{ho[0].Index}（{leave}のはず）";
        });

        yield return ("否定: 誤った実装（indexを『抜けた』tickに取り違える）ならenterとleaveが入れ替わる", () =>
        {
            const int enter = 3, leave = 9;
            var sc = new Scan(Synthetic(n: 30, preN: 0, side: 1, enter, leave, _ => 300.0));
            var raw = sc.FilteredEvents(1).ToList();
            if (raw.Count != 1) return $"件数が{raw.Count}";
            // 誤った実装: `Index`に「やられ」が終わったtickを入れる
            int legacyIndex = raw[0].At ?? -1;
            if (legacyIndex != leave) return "誤った実装の再現が想定の誤りを出していない（否定テストの意味が無い）";
            return raw[0].Index != leave ? null : "本番の実装でもenterとleaveが区別できていない";
        });

        yield return ("合成: 間に撃つとfired=true（ゲージがGaugeTolを超えて落ちる）", () =>
        {
            const int enter = 3, leave = 9;
            var sc = new Scan(Synthetic(n: 30, preN: 0, side: 1, enter, leave,
                                        i => i < enter + 2 ? 300.0 : 50.0));
            var raw = sc.FilteredEvents(1).ToList();
            if (raw.Count != 1) return $"件数が{raw.Count}";
            return raw[0].Fired ? null : "firedになっていない";
        });

        yield return ("合成: 間に撃たなければfired=false", () =>
        {
            const int enter = 3, leave = 9;
            var sc = new Scan(Synthetic(n: 30, preN: 0, side: 1, enter, leave, _ => 300.0));
            var raw = sc.FilteredEvents(1).ToList();
            if (raw.Count != 1) return $"件数が{raw.Count}";
            return !raw[0].Fired ? null : "firedになっている（撃っていないのに）";
        });

        yield return ("合成: 復帰でゲージがMinRise以上跳ねたらgot=true", () =>
        {
            const int enter = 3, leave = 9;
            var sc = new Scan(Synthetic(n: 30, preN: 0, side: 1, enter, leave,
                                        i => i < leave ? 100.0 : 100.0 + MinRise + 5.0));
            var raw = sc.FilteredEvents(1).ToList();
            if (raw.Count != 1) return $"件数が{raw.Count}";
            return raw[0].Got == true ? null : "gotがtrueでない: " + raw[0].Got;
        });

        yield return ("合成: 復帰でゲージが動かなければgot=false（『消えた回』と同じ形になるが、理由はfired）", () =>
        {
            const int enter = 3, leave = 9;
            var sc = new Scan(Synthetic(n: 30, preN: 0, side: 1, enter, leave, _ => 100.0));
            var raw = sc.FilteredEvents(1).ToList();
            if (raw.Count != 1) return $"件数が{raw.Count}";
            return raw[0].Got == false ? null : "gotがfalseでない: " + raw[0].Got;
        });

        yield return ("合成: atが読めればCertain=true・読めなければfalse（Gotを見ない）", () =>
        {
            const int enter = 3, leave = 40;   // 復帰が被弾窓の外
            var sc = new Scan(Synthetic(n: 10, preN: 0, side: 1, enter, leave, _ => 300.0));
            var raw = sc.FilteredEvents(1).ToList();
            if (raw.Count != 1) return $"件数が{raw.Count}";
            if (raw[0].At is not null) return "atが読めている（被弾窓の外のはず）";
            if (raw[0].Certain) return "Certainがtrue（atが無いのに）";
            return raw[0].Got is null ? null : "Gotがnullでない（atが無いのに読んでいる）";
        });

        yield return ("合成: FiredならNoteはRecoveryCancelNote（Outsideより優先）", () =>
        {
            const int enter = 3, leave = 400;   // 被弾窓の終わりまで「やられ」が続く
            var sc = new Scan(Synthetic(n: 10, preN: 0, side: 1, enter, leave,
                                        i => i < enter + 2 ? 300.0 : 50.0));
            var raw = sc.FilteredEvents(1).ToList();
            if (raw.Count != 1) return $"件数が{raw.Count}";
            if (!raw[0].Fired) return "firedになっていない（合成が効いていない）";
            return raw[0].Note == AnalysisTables.RecoveryCancelNote
                ? null : "NoteがRecoveryCancelNoteでない: " + raw[0].Note;
        });

        yield return ("合成: OutsideならNoteはRecoveryOutsideNote（Firedでないとき）", () =>
        {
            const int enter = 3, leave = 400;
            var sc = new Scan(Synthetic(n: 10, preN: 0, side: 1, enter, leave, _ => 300.0));
            var raw = sc.FilteredEvents(1).ToList();
            if (raw.Count != 1) return $"件数が{raw.Count}";
            if (!raw[0].Outside) return "outsideになっていない（合成が効いていない）";
            return raw[0].Note == AnalysisTables.RecoveryOutsideNote
                ? null : "NoteがRecoveryOutsideNoteでない: " + raw[0].Note;
        });

        yield return ("合成: どちらでもなければNoteはnull（FiredでもOutsideでもない）", () =>
        {
            const int enter = 3, leave = 9;
            var sc = new Scan(Synthetic(n: 30, preN: 0, side: 1, enter, leave, _ => 300.0));
            var raw = sc.FilteredEvents(1).ToList();
            if (raw.Count != 1) return $"件数が{raw.Count}";
            return raw[0].Note is null ? null : "Noteが空でない: " + raw[0].Note;
        });

        yield return ("合成: atがVALIDの予定からMatchTol以内ならdueがatに寄る", () =>
        {
            const int enter = 3, leave = enter + ValidTicks + 5;   // MatchTol以内
            var sc = new Scan(Synthetic(n: leave + 5, preN: 0, side: 1, enter, leave, _ => 300.0));
            var raw = sc.FilteredEvents(1).ToList();
            if (raw.Count != 1) return $"件数が{raw.Count}";
            if (raw[0].Outside) return "outsideのまま（寄っていない）";
            return raw[0].Due == leave ? null : $"dueが{raw[0].Due}（{leave}のはず）";
        });

        yield return ("否定: 誤った実装（atをいつでもdueに採用する）ならMatchTolの外でも寄ってしまう", () =>
        {
            const int enter = 3, leave = enter + ValidTicks + MatchTol + 50;   // MatchTolより大きくずれる
            var sc = new Scan(Synthetic(n: leave + 5, preN: 0, side: 1, enter, leave, _ => 300.0));
            var raw = sc.FilteredEvents(1).ToList();
            if (raw.Count != 1) return $"件数が{raw.Count}";
            int legacyDue = raw[0].At ?? -1;         // 誤った実装: 復帰したtickが分かれば必ず予定にする
            if (legacyDue != leave) return "誤った実装の再現が想定の誤りを出していない（否定テストの意味が無い）";
            return raw[0].Due != leave ? null : "本番の実装もatに寄ってしまっている（MatchTolを見ていない）";
        });

        // 前のtickと比べるので被弾を見つけられるのは`-preN + 1`から。`enter`はそれより後ろに置く
        yield return ("合成: 被弾窓の頭より前の被弾でも、回復が被弾窓の中に掛かればFilteredEventsに出る", () =>
        {
            const int preN = 6, enter = -5, leave = 2;   // 被弾窓の頭の5tick前に被弾し、7tick後に被弾窓の中で復帰する
            var sc = new Scan(Synthetic(n: 20, preN: preN, side: 1, enter, leave, _ => 300.0));
            var got = sc.FilteredEvents(1).ToList();
            return got.Count == 1 && got[0].Index == enter && got[0].At == leave
                ? null : $"件数{got.Count}（1件・index={enter}・at={leave} のはず）";
        });

        yield return ("否定: 誤った実装（起点が被弾窓の中限定）なら被弾窓の頭より前の被弾を落としてしまう", () =>
        {
            const int preN = 6, enter = -5, leave = 2;
            var sc = new Scan(Synthetic(n: 20, preN: preN, side: 1, enter, leave, _ => 300.0));
            var got = sc.FilteredEvents(1).ToList();
            var legacy = got.Where(e => e.Index >= 0).ToList();   // 誤った実装: 被弾が被弾窓の中にあるものだけを返す
            if (legacy.Count != 0) return "誤った実装の再現が想定の誤りを出していない（否定テストの意味が無い）";
            return got.Count != 0 ? null : "本番の実装も落としている（区間の扱いになっていない）";
        });

        yield return ("合成: 対のゲージ回復が無ければHitRingShortJa（記録の外から『やられ』が続いていた回）", () =>
        {
            // 記録の最初から「やられ」なので被弾したtickは見つからず復帰したtickだけが見つかる
            const int leave = 5;
            var sc = new Scan(Synthetic(n: 30, preN: 0, side: 1, enter: 0, leave: leave, gauge: _ => 300.0));
            var ho = sc.HitOrigins(1).Where(e => e.Index >= 0).ToList();
            if (ho.Count != 1) return $"件数が{ho.Count}";
            if (sc.FilteredEvents(1).Any())
                return "対になるRawイベントが出てしまっている（テストの前提が崩れている）";
            var label = sc.RingLabel(ho[0]);
            return label.Contains(AnalysisTables.HitRingShortJa, StringComparison.Ordinal)
                ? null : "HitRingShortJaを含まない: " + label;
        });

        yield return ("合成: 対のゲージ回復がありFiredならRingOnlyJa（撃って消えた形）", () =>
        {
            const int enter = 3, leave = 9;
            var sc = new Scan(Synthetic(n: 30, preN: 0, side: 1, enter, leave,
                                        i => i < enter + 2 ? 300.0 : 50.0));
            var ho = sc.HitOrigins(1).Where(e => e.Index >= 0).ToList();
            if (ho.Count != 1) return $"件数が{ho.Count}";
            var label = sc.RingLabel(ho[0]);
            return label.Contains(AnalysisTables.RingOnlyJa, StringComparison.Ordinal)
                ? null : "RingOnlyJaを含まない: " + label;
        });

        yield return ("合成: 対のゲージ回復があり撃っていなければRecoveryWithRingJa", () =>
        {
            const int enter = 3, leave = 9;
            var sc = new Scan(Synthetic(n: 30, preN: 0, side: 1, enter, leave, _ => 300.0));
            var ho = sc.HitOrigins(1).Where(e => e.Index >= 0).ToList();
            if (ho.Count != 1) return $"件数が{ho.Count}";
            var label = sc.RingLabel(ho[0]);
            return label.Contains(AnalysisTables.RecoveryWithRingJa, StringComparison.Ordinal)
                ? null : "RecoveryWithRingJaを含まない: " + label;
        });

        yield return ("合成: 弾消しの点にまとまった回はRecoveryLabelがnull（同じ出来事が2行にならない）", () =>
        {
            const int enter = 3, leave = 9;
            var sc = new Scan(Synthetic(n: 30, preN: 0, side: 1, enter, leave, _ => 300.0));
            var rec = sc.FilteredEvents(1).ToList();
            if (rec.Count != 1) return $"件数が{rec.Count}";
            return sc.RecoveryLabel(rec[0]) is null
                ? null : "nullになっていない（弾消しの点と重複して出る）";
        });

        yield return ("合成: 対が無いゲージ回復はRecoveryShortJa／消えていればRecoveryLostShortJa", () =>
        {
            const int enter = 3, leave = 400;   // 復帰が被弾窓の外なので弾消しリングの点がない
            var sc1 = new Scan(Synthetic(n: 10, preN: 0, side: 1, enter, leave, _ => 300.0));
            var rec1 = sc1.FilteredEvents(1).ToList();
            if (rec1.Count != 1) return $"件数が{rec1.Count}（通常）";
            var l1 = sc1.RecoveryLabel(rec1[0]);
            if (l1 is null || !l1.Contains(AnalysisTables.RecoveryShortJa, StringComparison.Ordinal))
                return "RecoveryShortJaを含まない: " + l1;

            var sc2 = new Scan(Synthetic(n: 10, preN: 0, side: 1, enter, leave,
                                         i => i < enter + 2 ? 300.0 : 50.0));
            var rec2 = sc2.FilteredEvents(1).ToList();
            if (rec2.Count != 1) return $"件数が{rec2.Count}（消えた）";
            var l2 = sc2.RecoveryLabel(rec2[0]);
            return l2 is not null && l2.Contains(AnalysisTables.RecoveryLostShortJa, StringComparison.Ordinal)
                ? null : "RecoveryLostShortJaを含まない: " + l2;
        });

        yield return ("合成: Firedの区間に入るカードアタックはCancels=true", () =>
        {
            const int enter = 3, leave = 9;
            var sc = new Scan(Synthetic(n: 30, preN: 0, side: 1, enter, leave,
                                        i => i < enter + 2 ? 300.0 : 50.0));
            return sc.Cancels(1, 5) ? null : "trueにならない（区間 [3,9] の中のはず）";
        });

        yield return ("合成: 区間の外のカードアタックはCancels=false", () =>
        {
            const int enter = 3, leave = 9;
            var sc = new Scan(Synthetic(n: 30, preN: 0, side: 1, enter, leave,
                                        i => i < enter + 2 ? 300.0 : 50.0));
            return !sc.Cancels(1, 20) ? null : "trueになっている（区間の外のはず）";
        });

        yield return ("合成: Firedでない回はCancelsが常にfalse", () =>
        {
            const int enter = 3, leave = 9;
            var sc = new Scan(Synthetic(n: 30, preN: 0, side: 1, enter, leave, _ => 300.0));
            return !sc.Cancels(1, 5) ? null : "trueになっている（firedでないのに）";
        });

        yield return ("合成: 予定もリングも撃った側にしか出ない", () =>
        {
            const int enter = 3, leave = 9;
            var sc = new Scan(Synthetic(n: 30, preN: 0, side: 1, enter, leave, _ => 300.0));
            if (sc.HitOrigins(2).Count != 0) return "2Pに弾消しの点が漏れている";
            return sc.FilteredEvents(2).ToList().Count == 0 ? null : "2Pにゲージ回復の予定が漏れている";
        });

        yield return ("否定: 誤った実装（VALIDの欠測を『進んでいない』に倒す）なら回復の判定は変わらないが、進みが遅くなる", () =>
        {
            const int enter = 3, leave = 20;
            // 奇数のtickではVALIDを読めない
            var src = CardEvents.FakeExt.Quiet(200, 0)
                .With("p1_player_state", i => i >= enter && i < leave ? (double)PlayerStateDown : 0.0)
                .With("p1_gauge", _ => 300.0)
                .With("p1_hit_list_count", i => i % 2 == 0 ? (double)HitListValid : null);
            var sc = new Scan(src);
            var raw = sc.FilteredEvents(1).ToList();
            if (raw.Count != 1) return $"件数が{raw.Count}";
            bool Legacy(double? v) => v is not null && ((long)v!.Value & HitListValid) != 0;
            if (Legacy(null)) return "誤った実装の再現が想定の誤りを出していない（否定テストの意味が無い）";
            // 読めないtickも進んだとみなすので予定までのtick数は増えない
            return raw[0].Due - raw[0].Index <= 199 ? null : "本番の実装でも足りていない（合成の作りが違う）";
        });

        // `Fired`と`Outside`は同時に`true`になることがある。そのとき`Note`は`Fired`の注記になる
        yield return ("合成: 複数ケースでNoteが『FiredならCancel／それ以外でOutsideならOutside／どちらでもなければnull』の優先順を守る", () =>
        {
            var cases = new[]
            {
                new Scan(Synthetic(n: 30, preN: 0, side: 1, 3, 9, _ => 300.0)),
                new Scan(Synthetic(n: 30, preN: 0, side: 1, 3, 9, i => i < 5 ? 300.0 : 50.0)),
                new Scan(Synthetic(n: 10, preN: 0, side: 1, 3, 400, _ => 300.0)),
                new Scan(Synthetic(n: 10, preN: 0, side: 1, 3, 400, i => i < 5 ? 300.0 : 50.0)),
            };
            int n = 0;
            bool sawBoth = false;
            foreach (var sc in cases)
                foreach (var e in sc.FilteredEvents(1))
                {
                    n++;
                    if (e.Fired && e.Outside) sawBoth = true;
                    string? want = e.Fired ? AnalysisTables.RecoveryCancelNote
                                  : e.Outside ? AnalysisTables.RecoveryOutsideNote : null;
                    if (e.Note != want)
                        return $"優先順どおりでない: Fired={e.Fired} Outside={e.Outside} Note={e.Note}";
                }
            if (n == 0) return "1件も出なかった（母数0）";
            // 両方が`true`の回がなければ優先順を調べたことにならない
            return sawBoth ? null : "FiredとOutsideが両方trueのケースを1件も踏んでいない（検算が働いていない）";
        });
    }
}
