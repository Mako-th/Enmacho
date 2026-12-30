using System.Globalization;
using System.Text;
using TH09.Layer0;
using TH09.Record.Generated;
using TH09.TickBus;
using R = TH09.Generated.TickWords.Record;

namespace TH09.Record;

/// <summary>主リングのレコードから被弾とクイックを見つけ、その前後の座標（被弾窓）を座標リングから切り出してLayer 0に保存する。</summary>
/// <remarks>
/// 1. <see cref="Feed"/>に主リングのレコードを順に渡す。マッチが始まる前に渡してもよい
/// 2. マッチの番号が決まったら<see cref="BeginSession"/>を呼ぶ
/// 3. <see cref="Pump"/>を何度も呼ぶ。必要なtickがそろった被弾窓を保存する
/// 4. <see cref="EndSession"/>で残りを保存する
/// 前後の長さは盤面が進んだtick（VALID）で数え、近い被弾は1本にまとめる（<see cref="HitWindowLengths"/>）。
/// 失敗はログに書いて続ける。被弾窓の失敗でLayer 0の記録を止めないため。
/// </remarks>
public sealed class HitWindowCollector
{
    /// <summary>被弾窓の取り方。</summary>
    /// <param name="Before">被弾の前に取るtick数（VALID）。</param>
    /// <param name="After">被弾の後に取るtick数（VALID）。</param>
    /// <param name="CountValid"><c>false</c>なら盤面が止まっているtickも長さに数える。試験用。</param>
    /// <param name="BeforeRawMax">被弾の前の生tickの上限。<c>null</c>なら<paramref name="Before"/>から決める。</param>
    /// <param name="AfterRawMax">被弾の後の生tickの上限。<c>null</c>なら<paramref name="After"/>から決める。</param>
    /// <param name="MaxWindow">まとめた被弾窓1本の生tickの上限。<c>null</c>なら前後の長さから決める。</param>
    /// <param name="Triggers">起点の種類。<c>null</c>なら既定の3つ。</param>
    /// <param name="Margin">上書きまでの残りがこのtick数より少なければ警告する。<see cref="CoordRingReader"/>に渡した値と同じにする。</param>
    /// <param name="SlotCount">座標リングの1tickにある枠の数。被弾窓と一緒に保存する。</param>
    /// <param name="Quant">座標をどの形で保存したかを表す名前。</param>
    public sealed record Options(
        int Before = HitWindowConst.WindowBeforeTicks,
        int After = HitWindowConst.WindowAfterTicks,
        bool CountValid = true,
        int? BeforeRawMax = null,
        int? AfterRawMax = null,
        int? MaxWindow = null,
        IReadOnlyList<string>? Triggers = null,
        int Margin = CoordRingReader.DefaultMargin,
        int SlotCount = CoordLayout.Slots,
        string Quant = HitWindowConst.QuantRawF32);

    private readonly CoordRingReader _reader;
    private readonly Layer0Writer _sink;
    private readonly Action<string> _log;
    private readonly Options _o;

    private readonly int _before, _after, _beforeRawMax, _afterRawMax, _maxWindow, _frameKeep;
    private readonly bool _countValid;
    private readonly string[] _triggers;

    private TickRecord? _prev;

    private readonly List<Pending> _pending = [];

    /// <summary>通し番号ごとの<c>round_frames</c>。</summary>
    private readonly Dictionary<long, long> _frames = [];

    /// <summary>通し番号ごとの、1Pと2Pの盤面が進んだか。</summary>
    private readonly Dictionary<long, (bool P1, bool P2)> _advanced = [];

    /// <summary>盤面が進んだ印が一度でもあったか（<see cref="AdvancedAt"/>）。</summary>
    private bool _validEver;

    /// <summary>最初に渡されたレコードの通し番号。これより前のtickは主リングの記録にない。</summary>
    private long? _firstSeq;

    private long? _sessionId;
    private long _windowNo;

    /// <summary>そのtickの起点を取らないなら遊び方の名前、取るなら<c>null</c>を返す。渡さなければ全部取る。</summary>
    public Func<TickRecord, string?>? ScopeGate { get; set; }

    /// <summary>遊び方の設定で取らなかった起点の数。鍵は遊び方。</summary>
    /// <remarks><see cref="HitsSeen"/>には入れない。入れると<see cref="CaptureHealth.Problem"/>が、起点があるのに被弾窓が保存されていない異常とみなす。</remarks>
    public Dictionary<string, long> HitsSkippedByScope { get; } = new(StringComparer.Ordinal);

    /// <summary>被弾の前の長さが足りなかった起点の数。</summary>
    public long WindowsHeadCapped { get; private set; }

    /// <summary>被弾の後の長さが生tickの上限で足りなかった起点の数。</summary>
    public long WindowsTailCapped { get; private set; }

    /// <summary>まとめた被弾窓の上限で後ろを切った被弾窓の数。</summary>
    /// <remarks>被弾が続いてまとめた被弾窓なら正常。被弾が1件だけの被弾窓で起きたら上限の決め方が間違っている。</remarks>
    public long WindowsMergeCapped { get; private set; }

    /// <summary>マッチが先に終わり、被弾の後の長さが足りなかった起点の数。</summary>
    public long WindowsTailUnfinished { get; private set; }

    public long WindowsWritten { get; private set; }
    public long TicksWritten { get; private set; }
    public long BytesWritten { get; private set; }
    public long HitsSeen { get; private set; }

    /// <summary>最初に渡されたレコードより前の被弾だったので捨てた起点の数。<see cref="HitsSeen"/>には入れない。</summary>
    public long HitsBeforeIngest { get; private set; }

    /// <summary>種類ごとの起点の数。合計が<see cref="HitsSeen"/>になる。</summary>
    /// <remarks>保存を待つ被弾窓が多すぎて捨てた分も数える。捨てた分は<c>session_hit_windows.hits</c>に残らない。</remarks>
    public Dictionary<string, long> HitsByTrigger { get; } = new(StringComparer.Ordinal);

    /// <summary>被弾窓に入るはずだったが保存できなかったtickの数。</summary>
    public long LostTicks { get; private set; }

    /// <summary>書いた直後に読み戻せなかった被弾窓の数。</summary>
    public long VerifyFailures { get; private set; }

    /// <summary>書いた直後に読み戻して調べた被弾窓の数。</summary>
    public long VerifyChecked { get; private set; }

    /// <summary>被弾窓を読んだときの座標リングが上書きされるまでの残りtick数の最小値。測っていなければ<c>null</c>。</summary>
    /// <remarks>
    /// 0以下なら読む前に上書きされた被弾窓がある。失ったtickがない回でも上書きまでの近さが分かる。
    /// <see cref="CoordRingReader"/>はプロセスで使い回すのでマッチごとの最小値はこの型で求める。
    /// </remarks>
    public long? MinSlack { get; private set; }

    public int PendingCount => _pending.Count;


    public long HitsSkipped => HitsSkippedByScope.Values.Sum();

    public HitWindowCollector(CoordRingReader reader, Layer0Writer sink,
                              Options? options = null, Action<string>? log = null)
    {
        _reader = reader;
        _sink = sink;
        _o = options ?? new Options();
        _log = log ?? (static _ => { });
        _before = _o.Before;
        _after = _o.After;
        _countValid = _o.CountValid;
        // 盤面が止まっている間はVALIDが増えないので生tickにも上限が要る
        _beforeRawMax = Math.Max(_before, _o.BeforeRawMax ?? HitWindowLengths.HeadRawMax(_before));
        _afterRawMax = Math.Max(_after, _o.AfterRawMax ?? HitWindowLengths.TailRawMax(_after));
        // 被弾1件の被弾窓が切れない長さにする
        _maxWindow = _o.MaxWindow ?? HitWindowLengths.MaxWindowTicks(_before, _after);
        _triggers = [.. _o.Triggers ?? HitWindowConst.DefaultTriggers];
        foreach (var t in _triggers) HitsByTrigger[t] = 0;
        // 被弾窓の先頭はbeforeRawMaxまでさかのぼるのでその分のtickも覚えておく。足りないと「進んだ」とみなされて被弾窓が短くなる
        _frameKeep = _maxWindow + _afterRawMax + _beforeRawMax + 256;

        // 設定の値ではなく、実際に使う長さを出す
        _log($"[hitwin] 被弾窓長  {HitWindowLengths.Note(_before, _after, _countValid)} "
             + $"（生上限{_beforeRawMax} / {_afterRawMax}・マージ上限{_maxWindow}）");
        // 上限に当たる長さなら記録を始める前に警告する
        foreach (var w in HitWindowWarnings.Of(_before, _after, _maxWindow))
            _log("[hitwin] " + w);
    }


    /// <summary>マッチの番号を決める。保存を待っている被弾窓もこのマッチに入れる。</summary>
    public void BeginSession(long sessionId)
    {
        try
        {
            if (_sessionId is not null && sessionId != _sessionId)
            {
                Pump(force: true);
                _windowNo = 0;
            }
            _sessionId = sessionId;
            // 同じマッチの記録を続けるときに番号が重ならないようにする
            _windowNo = _sink.NextHitWindowNo(sessionId);
        }
        catch (Exception exc)
        {
            _log($"[hitwin] session={sessionId} の被弾窓を開始できません: {exc.Message}");
        }
    }

    /// <summary>マッチを閉じる前に呼ぶ。保存を待っている被弾窓を、取れるtickだけで保存する。</summary>
    public void EndSession()
    {
        Pump(force: true);
        _sessionId = null;
        _prev = null;
        _frames.Clear();
        _advanced.Clear();
        _firstSeq = null;
        // _validEverは消さない。次のマッチでもDLLは同じ
    }


    /// <summary>主リングのレコードを順に渡す。起点を探すだけで座標リングは読まない。座標リングのレコードは大きいので<see cref="Pump"/>が必要な範囲だけを読む。</summary>
    public void Feed(IReadOnlyList<TickRecord> records)
    {
        try
        {
            foreach (var rec in records)
            {
                long seq = rec.At(R.SeqBeginOffset);
                _firstSeq ??= seq;
                _frames[seq] = rec.At(R.RoundFramesOffset);
                // 被弾の前の長さも盤面が進んだtickで数えるので起点がなくても覚えておく
                var row = (HitTriggers.RingAdvanced(rec, 1), HitTriggers.RingAdvanced(rec, 2));
                _advanced[seq] = row;
                if (!_validEver && (row.Item1 || row.Item2)) _validEver = true;

                var hits = HitTriggers.HitsIn(rec, _prev, _triggers);
                // 遊び方は起点があるtickでだけ調べる。倍速では1回に多くのレコードが届くため
                string? skip = hits.Count == 0 || ScopeGate is null ? null : ScopeGate(rec);
                if (skip is not null)
                {
                    HitsSkippedByScope[skip] = HitsSkippedByScope.GetValueOrDefault(skip) + hits.Count;
                    hits = [];
                }
                foreach (var h in hits) NoteHit(seq, h.Side, h.Trigger);
                // 起点のtickも被弾の後の長さに数えるので起点を加えてから進める
                AdvanceTails(seq);
                _prev = rec;
            }
            PruneFrames();
        }
        catch (Exception exc)
        {
            _log("[hitwin] レコードの取り込みに失敗しました: " + exc.Message);
        }
    }

    /// <summary>そのtickに<paramref name="side"/>の盤面が進んだか。分からなければ進んだとみなす。</summary>
    /// <remarks>
    /// 止まっていたとみなすと被弾窓が生tickの上限まで長くなる。短くなる方が害が少ない。
    /// 盤面が進んだ印（<c>pN_hit_list_count</c>のbit31）を書くのは速度係数のフック（<c>0x0041BA80</c>）だけ。このフックを置けなかったゲームでは印が一度も立たないので全部のtickを進んだとみなす。
    /// </remarks>
    private bool AdvancedAt(long seq, int side)
    {
        if (!_validEver) return true;
        if (!_advanced.TryGetValue(seq, out var row)) return true;
        return side == 1 ? row.P1 : row.P2;
    }

    /// <summary>起点<paramref name="at"/>から前へ<c>Before</c>tick（VALID）さかのぼった、被弾窓の先頭の通し番号。</summary>
    /// <remarks>
    /// <c>Capped</c>が<c>true</c>なら長さが足りない。原因は<c>AtIngestStart</c>で分かる。<c>true</c> = 最初に渡されたレコードまで戻った、<c>false</c> = 生tickの上限に当たった。
    /// 最初のレコードより前には戻らない。主リングの記録にないtickが被弾窓に入ると読む側がそのtickの状況を調べられない。
    /// </remarks>
    private (long First, bool Capped, bool AtIngestStart) HeadSeq(long at, int side)
    {
        long floor = _firstSeq ?? 0;
        if (!_countValid)
        {
            long start = at - _before;
            return start >= floor ? (start, false, false) : (floor, true, true);
        }
        int need = _before;
        long seq = at;
        long limit = at - _beforeRawMax;
        while (need > 0 && seq > floor && seq > limit)
        {
            seq--;
            if (AdvancedAt(seq, side)) need--;
        }
        return (seq, need > 0, need > 0 && floor > limit);
    }

    /// <summary>被弾の後の長さを数え始める。起点のtickも1つに数える。</summary>
    private Tail NewTail(long at, int side) =>
        _countValid
            ? new Tail { Anchor = at, Side = side, Need = _after, Cursor = at, Last = null }
            : new Tail { Anchor = at, Side = side, Need = 0, Cursor = at, Last = at + _after - 1 };

    /// <summary>届いたtickを被弾の後の長さに数え、足りたら被弾窓の終わりを決める。</summary>
    /// <remarks>起点を見つけたときには後のtickがまだ届いていないので1tickずつ数える。生tickの上限に当たったら打ち切る。</remarks>
    private void AdvanceTails(long seq)
    {
        foreach (var win in _pending)
        {
            foreach (var tail in win.Tails)
            {
                if (tail.Need <= 0) continue;
                while (tail.Need > 0 && tail.Cursor <= seq)
                {
                    long s = tail.Cursor;
                    if (s - tail.Anchor >= _afterRawMax)
                    {
                        tail.Capped = true;
                        tail.Last = tail.Anchor + _afterRawMax - 1;
                        tail.Need = 0;
                        break;
                    }
                    if (AdvancedAt(s, tail.Side))
                    {
                        tail.Need--;
                        if (tail.Need == 0) tail.Last = s;
                    }
                    tail.Cursor = s + 1;
                }
                if (tail.Need <= 0 && tail.Last is long last) Extend(win, last);
            }
        }
    }

    /// <summary>被弾窓の終わりを延ばす。<c>MaxWindow</c>を超える分は切る。</summary>
    /// <remarks>切ったことが後で分かるように、<c>hits</c>のJSON・<see cref="WindowsMergeCapped"/>・ログに残す。</remarks>
    private void Extend(Pending win, long last)
    {
        long want = Math.Max(win.Last, last);
        long cap = win.First + _maxWindow - 1;
        if (want > cap && !win.MergeCapped)
        {
            win.MergeCapped = true;
            WindowsMergeCapped++;
            bool solo = win.Hits.Count <= 1;
            _log($"[hitwin] 被弾窓の後端をマージ上限（{_maxWindow}生tick）で切りました"
                 + $"（first={win.First} / 被弾{win.Hits.Count}件・{want - cap}tickぶん）。"
                 + (solo ? "被弾1件でも当たっています ＝ 上限の置き方が誤りです"
                         : "被弾が続いたので切りました（元からの役目）"));
        }
        win.Last = Math.Min(want, cap);
    }

    private static bool TailsOpen(Pending win) => win.Tails.Any(t => t.Need > 0);

    /// <summary>マッチが終わるときにまだ決まっていない被弾窓の終わりを決める。</summary>
    /// <remarks>残りのtickが全部進むとみなして延ばす。まだ書かれていないtickも範囲に入れておくと読むときに末尾が足りないとログに出る（<see cref="LossLines"/>）。届いたtickで切ると短くなったことが分からない。</remarks>
    private void CloseTails(Pending win)
    {
        foreach (var tail in win.Tails)
        {
            if (tail.Need <= 0) continue;
            tail.Unfinished = true;
            tail.Last = Math.Min(Math.Max(tail.Anchor, tail.Cursor - 1 + tail.Need),
                                 tail.Anchor + _afterRawMax - 1);
            tail.Need = 0;
            Extend(win, tail.Last.Value);
        }
    }

    /// <summary>起点1つを保存待ちの被弾窓に加える。範囲が重なる被弾窓があればまとめる。</summary>
    private void NoteHit(long seq, int side, string trigger)
    {
        // hit_kindは1つ前のtickの被弾を表す。クイックは同じtickのレコードに出る
        long at = seq - (string.Equals(trigger, HitWindowConst.TriggerHitKind, StringComparison.Ordinal)
                         ? HitWindowConst.HitDelayTicks : 0);
        // 最初のレコードのhit_kindは記録を始める前のtickの被弾を表す。走査が前のマッチの終わりから読み始めたときに起きる
        if (_firstSeq is long ingestFirst && at < ingestFirst)
        {
            HitsBeforeIngest++;
            _log($"[hitwin] 取り込みの最初のtick（seq={ingestFirst}）より前の起点を捨てました"
                 + $"（seq={at} / side={side} / {trigger} / ここまでに{HitsBeforeIngest}件）。取り込みの範囲の外の被弾です");
            return;
        }
        HitsSeen++;
        HitsByTrigger[trigger] = HitsByTrigger.GetValueOrDefault(trigger) + 1;
        var (first, headCapped, atIngestStart) = HeadSeq(at, side);
        var tail = NewTail(at, side);
        // 終わりはまだ決まらないので生tickで数えた仮の値を入れておく
        long last = tail.Last ?? (at + _after - 1);
        var hit = new Hit { Seq = at, Side = side, Trigger = trigger };
        // 長さが足りないことを起点と一緒に保存する。印がなければ設定した長さがある
        if (headCapped)
        {
            hit.HeadCapped = true;
            WindowsHeadCapped++;
            _log(atIngestStart
                ? $"[hitwin] 被弾窓の頭が取り込みの最初のtick（seq={first}）で止まりました"
                  + $"（seq={at} / 頭{_before}tickぶんに届いていません）。それより前は記録にありません"
                : $"[hitwin] 被弾窓の頭が生tickの上限（{_beforeRawMax}）に当たりました"
                  + $"（seq={at} / VALID {_before}tickぶん遡れていません）。凍結が長く続いた区間です");
        }
        if (_pending.Count > 0)
        {
            var cur = _pending[^1];
            // 重なるか接していて、伸ばしても上限を超えないならマージする
            if (first <= cur.Last + 1 && Math.Max(cur.Last, last) - cur.First + 1 <= _maxWindow)
            {
                cur.Last = Math.Max(cur.Last, last);
                cur.Hits.Add(hit);
                cur.Tails.Add(tail);
                return;
            }
        }
        _pending.Add(new Pending { First = first, Last = last, Hits = [hit], Tails = [tail] });
        if (_pending.Count > HitWindowConst.MaxPendingWindows)
        {
            var dropped = _pending[0];
            _pending.RemoveAt(0);
            LostTicks += dropped.Last - dropped.First + 1;
            _log($"[hitwin] 書き出し待ちが{HitWindowConst.MaxPendingWindows}本を超えたので"
                 + $"最古の被弾窓を捨てました（first={dropped.First}）。"
                 + "座標リングに追い越されて読めない範囲です");
        }
    }

    private void PruneFrames()
    {
        if (_frames.Count <= _frameKeep * 2) return;
        long newest = long.MinValue;
        foreach (var k in _frames.Keys) if (k > newest) newest = k;
        long cutoff = newest - _frameKeep;
        foreach (var k in _frames.Keys.Where(k => k < cutoff).ToList()) _frames.Remove(k);
        // _framesと同じ範囲を残す。先に消すと「進んだ」とみなされて被弾窓が短くなる
        foreach (var k in _advanced.Keys.Where(k => k < cutoff).ToList()) _advanced.Remove(k);
    }


    /// <summary><paramref name="seq"/>より前の起点を捨て、残った被弾窓の先頭も<paramref name="seq"/>までにする。それより前のtickをLayer 0に入れないと決めたときに呼ぶ。</summary>
    /// <remarks>マッチを始める前にだけ呼ぶ。まだ何も保存していないので保存待ちの被弾窓だけを直せばよい。</remarks>
    public void DropBefore(long seq)
    {
        if (_firstSeq is not long first || first >= seq) return;
        _firstSeq = seq;
        for (var i = _pending.Count - 1; i >= 0; i--)
        {
            var win = _pending[i];
            for (var k = win.Hits.Count - 1; k >= 0; k--)
            {
                var hit = win.Hits[k];
                if (hit.Seq >= seq) continue;
                HitsSeen--;
                HitsByTrigger[hit.Trigger]--;
                win.Hits.RemoveAt(k);
                win.Tails.RemoveAt(k);
            }
            if (win.Hits.Count == 0)
            {
                _pending.RemoveAt(i);
                continue;
            }
            if (win.First >= seq) continue;
            win.First = seq;
            if (win.Hits[0].HeadCapped) continue;
            win.Hits[0].HeadCapped = true;
            WindowsHeadCapped++;
        }
    }

    /// <summary>必要なtickがそろった被弾窓を保存する。保存に回した数を返す。</summary>
    /// <remarks>終わりが決まっていない被弾窓は保存しない。途中で保存すると短いのに設定した長さがあるものとして残ってしまう。</remarks>
    /// <param name="force">そろっていない被弾窓も取れるtickだけで保存するかどうか。マッチの終わりに<c>true</c>にする。</param>
    public int Pump(bool force = false)
    {
        int written = Mature(force);
        // 圧縮は別のスレッドで進む。普段は終わった分だけをDBに書き、マッチの終わりには全部終わるまで待つ
        _sink.WritePendingWindows(wait: force);
        return written;
    }

    private int Mature(bool force)
    {
        if (_pending.Count == 0) return 0;
        long writeIndex;
        try
        {
            writeIndex = _reader.WriteIndex;
        }
        catch (Exception exc)
        {
            _log("[hitwin] 座標リングのヘッダを読めません: " + exc.Message);
            return 0;
        }
        long lastWritten = (writeIndex - 1) & 0xFFFFFFFFL;
        int written = 0;
        var rest = new List<Pending>();
        foreach (var win in _pending)
        {
            if (TailsOpen(win))
            {
                if (!force) { rest.Add(win); continue; } // 終わりがまだ決まっていない
                CloseTails(win);
            }
            if (!force && win.Last > lastWritten) { rest.Add(win); continue; } // 後ろのtickがまだ書かれていない
            if (_sessionId is null) { rest.Add(win); continue; } // マッチの番号が決まるまで待つ
            if (WriteWindow(win)) written++;
        }
        _pending.Clear();
        _pending.AddRange(rest);
        return written;
    }

    /// <summary>座標リングが上書きされるまでの残りtick数を示す、ログに添える文。測れていなければ空文字。</summary>
    /// <remarks>上書きで失ったときだけ添える。まだ書かれていないtickの話に添えると上書きが原因に見えてしまう。</remarks>
    private string SlackNote() =>
        _reader.LastSlack is long v ? $"（直前の余裕{v}tick）" : "";

    /// <summary>被弾窓のtickが足りない理由のログ。足りていれば空。</summary>
    /// <remarks>
    /// 原因で対処が違うので文を分ける。先頭が上書きされたのなら座標リングを大きくすると防げる。末尾がまだ書かれていないのなら大きくしても直らない。
    /// 内訳の合計が合わないときと、残りtick数があるのに先頭が欠けたときはその矛盾もログに出す。
    /// </remarks>
    private List<string> LossLines(Pending win, int count, CoordWindow got)
    {
        int lost = count - got.Count;
        var lines = new List<string>();
        if (lost == 0) return lines;
        int skipped = got.SkippedHead, torn = got.StoppedTicks, tail = got.UnwrittenTail;
        if (skipped + torn + tail != lost)
            lines.Add($"[hitwin] 欠けの内訳が合いません（欠け{lost}tickに対し"
                      + $"頭{skipped} + 途中{torn} + 末尾{tail}）。"
                      + "read_window() の戻り値と食い違っています");
        if (skipped > 0)
        {
            var note = SlackNote();
            if (got.Slack is long s && s > 0)
                note += "。ただし余裕が正なので追い越しでは説明が付きません";
            lines.Add($"[hitwin] 被弾窓の頭が{skipped}tick欠けました（first={win.First}→{got.First} / "
                      + $"{count}→{got.Count}tick）。座標リングに追い越されています{note}");
        }
        if (torn > 0)
            lines.Add($"[hitwin] 被弾窓が途中で途切れました（{torn}tick / stopped_at="
                      + (got.StoppedAt?.ToString(CultureInfo.InvariantCulture) ?? "None")
                      + "）。seqが壊れているので穴を繋がずに打ち切りました");
        if (tail > 0)
            lines.Add($"[hitwin] 被弾窓の末尾{tail}tickはまだ書かれていませんでした"
                      + $"（first={got.First} / {count}→{got.Count}tick）。"
                      + "マッチ終端で、書き手がまだ書いていないtickに被弾窓の末尾が掛かったためで、"
                      + "追い越しではありません（リングを大きくしても直りません）");
        return lines;
    }

    /// <summary>残りtick数の最小値を更新する。<c>Margin</c>より少なければ警告する。</summary>
    /// <param name="warn"><c>false</c>なら警告しない。欠けたことを既にログに出したときに使う。</param>
    private void NoteSlack(long? slack, bool warn = true)
    {
        if (slack is not long v) return;
        if (MinSlack is null || v < MinSlack) MinSlack = v;
        if (warn && v < _o.Margin)
            _log($"[hitwin] 被弾窓を読み終えた時点で余裕が{v}tickしかありません"
                 + $"（margin={_o.Margin}）。座標リングの上書きまで間がありません");
    }

    /// <summary>被弾の後の長さが足りない起点に、保存に残る印を付ける。</summary>
    private void MarkTailCapped(Pending win)
    {
        int n = Math.Min(win.Hits.Count, win.Tails.Count);
        for (int i = 0; i < n; i++)
        {
            var tail = win.Tails[i];
            if (tail.Capped)
            {
                win.Hits[i].TailCapped = true;
                WindowsTailCapped++;
                _log($"[hitwin] 被弾窓の尾が生tickの上限（{_afterRawMax}）で打ち切られました"
                     + $"（seq={tail.Anchor} / VALID {_after}tickぶん採れていません）");
            }
            else if (tail.Unfinished)
            {
                // 上限に当たったのではなくマッチが先に終わった。別の印にする
                win.Hits[i].TailUnfinished = true;
                WindowsTailUnfinished++;
            }
        }
    }

    private bool WriteWindow(Pending win)
    {
        MarkTailCapped(win);
        // 被弾窓全体の印なので最初の起点にだけ付ける
        if (win.MergeCapped && win.Hits.Count > 0) win.Hits[0].MergeCapped = true;

        int count = (int)(win.Last - win.First + 1);
        CoordWindow? got;
        try
        {
            got = _reader.ReadWindow((uint)win.First, count);
        }
        catch (Exception exc)
        {
            LostTicks += count;
            _log($"[hitwin] 被弾窓を読めません（first={win.First} count={count}）: {exc.Message}");
            return false;
        }
        if (got is null || got.Count == 0)
        {
            LostTicks += count;
            if (_reader.LastMiss == CoordMiss.Unwritten)
                _log($"[hitwin] 被弾窓が丸ごと取れませんでした（first={win.First} count={count}）。"
                     + "その範囲はまだ書かれていません（追い越しではありません）");
            else
                _log($"[hitwin] 被弾窓が丸ごと取れませんでした（first={win.First} count={count}）。"
                     + "座標リングに追い越されています" + SlackNote());
            // 読めなかった回も最小値に入れる。入れないと上書きされたことがhit_window_min_slackに表れない
            NoteSlack(_reader.LastSlack, warn: false);
            return false;
        }

        int lost = count - got.Count;
        LostTicks += lost;
        foreach (var line in LossLines(win, count, got)) _log(line);
        NoteSlack(got.Slack);

        long windowNo = _windowNo, first = got.First;
        int ticks = got.Count;
        try
        {
            // 列に並べ替えるのも別のスレッドで行う。書き終えたときの処理にはgotを渡さない。渡すと圧縮を待つ間、生のデータ（1tickあたり約44KB）がメモリに残る
            byte[] raw = got.Raw;
            _sink.QueueHitWindow(
                _sessionId!.Value, windowNo, got.First, () => CoordColumnNames.WindowColumns(raw, ticks), CoordColumnNames.List,
                HitsJson(win.Hits),
                _frames.TryGetValue(got.First, out var ff) ? ff : null,
                lost, _o.SlotCount, _o.Quant, (info, exc) => Wrote(windowNo, first, ticks, info, exc));
        }
        catch (Exception exc)
        {
            LostTicks += ticks;
            _log($"[hitwin] 被弾窓を保存できません（first={first}）: {exc.Message}");
            return false;
        }
        _windowNo++;
        return true;
    }

    private void Wrote(long windowNo, long firstSeq, int ticks, Layer0Writer.HitWindowInfo? info, Exception? exc)
    {
        if (info is null)
        {
            LostTicks += ticks;
            _log($"[hitwin] 被弾窓を保存できません（first={firstSeq}）: {exc?.Message}");
            return;
        }
        if (info.Verified) VerifyChecked++;
        if (info.VerifyError is not null)
        {
            // 読み戻せなくても行は消さない。後から直せる可能性がある
            VerifyFailures++;
            _log($"[hitwin] 書いた被弾窓を読み戻せません（window_no={windowNo}）: {info.VerifyError}");
        }
        WindowsWritten++;
        TicksWritten += info.TickCount;
        BytesWritten += info.CompressedBytes;
    }

    /// <summary><c>session_hit_windows.hits</c>に入れるJSON。</summary>
    /// <remarks>
    /// 鍵の名前と順番は保存済みの記録と同じにする。次の印は<c>true</c>のときだけ書く。印の有無で長さの足りない被弾窓を数えるため。
    /// <c>head_capped</c> = 被弾の前の長さが足りない
    /// <c>tail_capped</c> = 被弾の後が生tickの上限で切れた
    /// <c>tail_unfinished</c> = マッチが先に終わり、被弾の後の長さが足りない
    /// <c>merge_capped</c> = まとめた被弾窓の上限で後ろを切った。最初の起点にだけ付く
    /// </remarks>
    public static string HitsJson(IReadOnlyList<Hit> hits)
    {
        var sb = new StringBuilder("[");
        for (int i = 0; i < hits.Count; i++)
        {
            var h = hits[i];
            if (i > 0) sb.Append(',');
            sb.Append("{\"seq\":").Append(h.Seq.ToString(CultureInfo.InvariantCulture))
              .Append(",\"side\":").Append(h.Side.ToString(CultureInfo.InvariantCulture))
              .Append(",\"trigger\":\"").Append(h.Trigger).Append('"');
            if (h.HeadCapped) sb.Append(",\"head_capped\":true");
            if (h.TailCapped) sb.Append(",\"tail_capped\":true");
            if (h.TailUnfinished) sb.Append(",\"tail_unfinished\":true");
            if (h.MergeCapped) sb.Append(",\"merge_capped\":true");
            sb.Append('}');
        }
        return sb.Append(']').ToString();
    }

    /// <summary>遊び方の設定で取らなかった起点の数をログに出す1行にする。なければ空文字。</summary>
    public string SkippedNote()
    {
        if (HitsSkippedByScope.Count == 0) return "";
        var detail = string.Join("・", HitsSkippedByScope.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                                        .Select(kv => CaptureScope.Label(kv.Key) + " "
                                                      + kv.Value.ToString(CultureInfo.InvariantCulture)));
        return $"設定により起点{HitsSkipped}件ぶんを取りませんでした（{detail}）";
    }

    /// <summary>今までの結果をログに出す1行にする。</summary>
    public string Status()
    {
        var detail = string.Join("・", _triggers.Select(
            t => t + " " + HitsByTrigger.GetValueOrDefault(t).ToString(CultureInfo.InvariantCulture)));
        var slack = MinSlack is long v ? v.ToString(CultureInfo.InvariantCulture) + "tick" : "—";
        var capped = $"上限 頭{WindowsHeadCapped}本・尾{WindowsTailCapped}本"
                     + $"・マージ{WindowsMergeCapped}本・尾が未了{WindowsTailUnfinished}本";
        var skipped = SkippedNote();
        return $"被弾窓{WindowsWritten}本 / {TicksWritten}tick / {BytesWritten:N0}B"
               + $"（起点{HitsSeen}件［{detail}］・欠け{LostTicks}tick・保留{_pending.Count}本"
               + $"・読み戻し失敗{VerifyFailures}本・最小余裕{slack}"
               + $"・コピー中の追い越し{_reader.RacedReads}回・{capped}）"
               + (skipped.Length > 0 ? "　" + skipped : "");
    }


    /// <summary>被弾窓に入っている起点1つ。印の意味は<see cref="HitsJson"/>を参照。</summary>
    public sealed class Hit
    {
        public required long Seq { get; init; }
        public required int Side { get; init; }
        public required string Trigger { get; init; }

        public bool HeadCapped { get; set; }

        public bool TailCapped { get; set; }

        public bool TailUnfinished { get; set; }

        public bool MergeCapped { get; set; }
    }

    /// <summary>被弾の後の長さを数えている途中の状態。起点ごとに1つ。</summary>
    /// <remarks><c>Need</c> = 残りのtick数、<c>Cursor</c> = 次に調べる通し番号、<c>Last</c> = 決まった終わりの通し番号。</remarks>
    private sealed class Tail
    {
        public required long Anchor { get; init; }
        public required int Side { get; init; }
        public required int Need { get; set; }
        public required long Cursor { get; set; }
        public required long? Last { get; set; }
        public bool Capped { get; set; }
        public bool Unfinished { get; set; }
    }

    /// <summary>保存を待っている被弾窓。<c>Hits</c>と<c>Tails</c>は同じ順番で1対1に対応する。</summary>
    private sealed class Pending
    {
        public required long First { get; set; }
        public required long Last { get; set; }
        public required List<Hit> Hits { get; init; }
        public required List<Tail> Tails { get; init; }
        public bool MergeCapped { get; set; }
    }
}
