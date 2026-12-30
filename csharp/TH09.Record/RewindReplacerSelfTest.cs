using System.Globalization;
using TH09.Generated;
using TH09.TickBus;

namespace TH09.Record;

/// <summary><see cref="RewindReplacer"/>の検査（<c>th09_record --rewind-selftest</c>）。ゲームにもDBにも触らない。</summary>
/// <remarks>
/// HiganRToolの進め直しをまねてtickの列を作り、<see cref="RewindReplacer"/>に通した結果を巻き戻しのない同じ対戦の列（正解）と比べる。
/// (a) 巻き戻しのある列: 置き換えた後の列が正解と通し番号以外で一致し、被弾の数も同じになる
/// (b) 巻き戻しのない列: 何も変わらない。一時停止で重複したレコードだけは後の1件にまとまる
/// (c) ラウンドや面が切り替わる列: 巻き戻しとみなさず、<see cref="RoundRanges.Compute"/>の区切りも変わらない
/// 置き換えに通さない列が正解と一致しないことも調べる。一致するなら作った列に巻き戻しが入っていない。
/// HiganRToolの動作はソースを読んだ限りのもの（実測ではない）。
/// </remarks>
public static class RewindReplacerSelfTest
{
    private static int _checks;
    private static int _ng;

    private static void Chk(string label, bool cond, string detail = "")
    {
        _checks++;
        if (!cond) _ng++;
        Console.WriteLine($"  {(cond ? "ok  " : "NG  ")}{label}{(detail.Length > 0 ? " — " + detail : "")}");
    }

    public static int Run()
    {
        _checks = 0;
        _ng = 0;
        // `test_rewind_replacer.py`がこの2行を読み、語の並びを`capture.c`と突き合わせる
        Console.WriteLine("carried\t" + string.Join(",", RewindReplacer.CarriedWords.Select(c => c.Name)));
        Console.WriteLine("hold\t" + RewindReplacer.HoldFrames.ToString(CultureInfo.InvariantCulture));

        // seed % 4で列の形を変える。0 = 2フレーム以上の進め直しだけ、1 = 1フレームだけの進め直しも入れる、2 = 描画だけのフレームも入れる、3 = 両方入れる
        var total = new Rolled();
        for (var seed = 1; seed <= 12; seed++)
        {
            var s = RollbackCase(seed, oneFrame: seed % 4 is 1 or 3, waits: seed % 4 is 2 or 3);
            total.OneFramePredictedHits += s.OneFramePredictedHits;
            total.SyncWaitHits += s.SyncWaitHits;
        }
        // 重複のまとめ方を間違えると被弾の数がずれる場面が作った列に入っているかを調べる。入っていなければ被弾の数を比べても意味がない
        Chk("(a) 標本に、1フレームだけの進め直しの後の1件が予測の被弾を運ぶ箇所がある", total.OneFramePredictedHits > 0,
            $"{total.OneFramePredictedHits}箇所");
        Chk("(a) 標本に、描画だけのフレームの前の1件が本物の被弾を運ぶ箇所がある", total.SyncWaitHits > 0,
            $"{total.SyncWaitHits}箇所");
        PlainCase();
        RoundCase();
        StageCase();

        Console.WriteLine();
        Console.WriteLine($"母数: {_checks}件の検査を走らせて{_ng}件がNG");
        // 1件も調べていないときは失敗にする
        return _checks > 0 && _ng == 0 ? 0 : 1;
    }


    /// <summary>フレーム番号と予測かどうかで値が決まる、にせの対戦。</summary>
    private sealed class Game
    {
        public uint Frame; // 次に進めるフレームの番号（`round_frames`）
        public bool Tainted; // 予測で進めたフレームがあり、状態が間違っているか
        public uint CarriedHit; // 直前のtickの被弾。DLLの変数にあたるので書き戻しても元に戻らない
        public uint CarriedList;
        public uint Seq;
        public uint CompletedRounds;
        public uint P1Wins;
        public uint StageIndex;
        public uint ResultState;
        public bool Valid = true;

        /// <summary>走査の入り口でレコードを1件作る（tickフックの代わり）。被弾などの語は書いたら0に戻す。</summary>
        public TickRecord Emit()
        {
            var w = new uint[TickBusLayout.RecordWordCount];
            Put(w, TickWords.Record.SeqBeginOffset, Seq);
            Put(w, TickWords.Record.SeqEndOffset, Seq);
            Seq++;
            Put(w, TickWords.Record.FlagsOffset, Valid ? TickReplay.RequiredFlags : 0u);
            Put(w, TickWords.Record.ModeOffset, 2);
            Put(w, TickWords.Record.StageIndexOffset, StageIndex);
            Put(w, TickWords.Record.CompletedRoundsOffset, CompletedRounds);
            Put(w, TickWords.Record.RoundsRequiredOffset, 2);
            Put(w, TickWords.Record.P1WinsOffset, P1Wins);
            Put(w, TickWords.Record.P1CharacterOffset, 1);
            Put(w, TickWords.Record.P2CharacterOffset, 3);
            Put(w, TickWords.Record.ResultStateOffset, ResultState);
            Put(w, TickWords.Record.RoundFramesOffset, Frame);
            // 予測で進めた後は正解と違う値にする
            Put(w, TickWords.Record.P1ScoreRawOffset, Frame * 10u + (Tainted ? 7u : 0u));
            Put(w, TickWords.Record.P2ScoreRawOffset, Frame * 3u + (Tainted ? 5u : 0u));
            Put(w, TickWords.Record.P1HitKindOffset, CarriedHit);
            Put(w, TickWords.Record.P1HitListCountOffset, CarriedList);
            CarriedHit = 0;
            CarriedList = 0;
            return new TickRecord(w);
        }

        /// <summary>1フレーム進める。</summary>
        /// <param name="predicted">予測で進めるかどうか。予測なら正解と違う被弾と状態になる。</param>
        public void Tick(bool predicted)
        {
            var t = Frame;
            CarriedHit = predicted
                ? (t % 5 == 1 ? 0x80000000u | (t + 0x10000u) : 0u)
                : (t % 7 == 3 ? 0x80000000u | t : 0u);
            CarriedList = 0x80000000u | (predicted ? 0x100u : 0u) | (t & 0xFFu);
            Frame++;
            Tainted |= predicted;
        }
    }

    private static void Put(uint[] w, int off, uint v) => w[off >> 2] = v;

    /// <summary>同じ種から必ず同じ列を返す擬似乱数。<c>System.Random</c>は.NETのバージョンで列が変わりうるので使わない。</summary>
    private sealed class Lcg(int seed)
    {
        private uint _s = (uint)seed * 2654435761u + 1u;

        public int Next(int n)
        {
            _s = _s * 1664525u + 1013904223u;
            return (int)((_s >> 8) % (uint)n);
        }
    }

    /// <summary>巻き戻しのない対戦（正解）を<paramref name="frames"/>フレーム分足す。</summary>
    private static void TruthOn(Game g, List<TickRecord> list, int frames)
    {
        for (var i = 0; i < frames; i++)
        {
            list.Add(g.Emit());
            g.Tick(predicted: false);
        }
    }

    /// <summary>作った列に入っている場面の数。</summary>
    private sealed class Rolled
    {
        public int Rollbacks; // 進め直した回数（1フレームだけのものも含む）
        public int OneFrame; // そのうち1フレームだけの進め直し。番号が小さくならず、同じ番号が続く
        public int OneFramePredictedHits; // 1フレームだけの進め直しで後の1件に予測のtickの被弾が入った回数
        public int Waits; // 予測の上限に達して描画だけになったフレーム。後の巻き戻しで捨てられる
        public int SyncWaits; // 予測していないのに描画だけになったフレーム（時刻合わせ）。同じ番号が続く
        public int SyncWaitHits; // 時刻合わせのフレームの1件目に直前の更新の正しい被弾が入った回数
        public int Frames; // 正解の列のレコード数
    }

    /// <summary>HiganRToolのロールバックをまねた列を足す。最後の1件は全部のフレームが確定した後の状態になる。</summary>
    /// <param name="maxAhead">予測で進めるフレーム数の上限。</param>
    /// <param name="waits">描画だけのフレームを入れるか。予測の上限に達したときと時刻合わせのときに入れる（HiganRToolの<c>rollback_play.rs</c>の<c>scan_point_with</c>はどちらも<c>run_scan(Order::RenderOnly)</c>を呼ぶ）。</param>
    /// <param name="oneFrame">1フレームだけの進め直しを入れるか。HiganRToolは予測が当たっていても書き戻して進め直すので実際の対戦ではふつうに起きる。<c>false</c>なら2フレーム以上の進め直しだけにする。</param>
    private static Rolled RolledOn(
        Game g, List<TickRecord> stream, int seed, int liveFrames, int maxAhead, bool waits, bool oneFrame)
    {
        var rnd = new Lcg(seed);
        var s = new Rolled();
        var start = g.Frame;
        var front = g.Frame; // これより前のフレームは確定した入力で進めた
        var minSpan = oneFrame ? 1 : 2;
        var live = 0;
        while (true)
        {
            var done = live >= liveFrames;
            if (done && front == g.Frame) break;
            var ahead = (int)(g.Frame - front);
            if (ahead >= maxAhead && waits)
            {
                // 予測の上限に達した。走査は呼ばれるが更新されないので同じ番号のレコードが続く
                for (var k = 1 + rnd.Next(3); k > 0; k--) { stream.Add(g.Emit()); s.Waits++; }
            }
            else if (ahead == 0 && waits && !done && rnd.Next(4) == 0)
            {
                // 自分が先に進みすぎたときの時刻合わせ。後で巻き戻されないので同じ番号の重複が残る。1件目には直前の更新（確定済み）の被弾が入る
                if (g.CarriedHit != 0) s.SyncWaitHits++;
                for (var k = 1 + rnd.Next(2); k > 0; k--) { stream.Add(g.Emit()); s.SyncWaits++; }
            }
            else if (ahead < maxAhead && (!done || (!oneFrame && ahead == 1)))
            {
                // ふつうのフレーム。相手の入力が届いていれば確定、届いていなければ予測で進める
                var arrived = !done && g.Frame == front && rnd.Next(3) == 0;
                stream.Add(g.Emit());
                g.Tick(predicted: !arrived);
                if (arrived) front = g.Frame;
                live++;
            }
            // Presentの後。相手の入力が届いた分だけ確定を進める
            var n = g.Frame;
            var span = (int)(n - front);
            // 予測の上限に達しても相手の入力が届かなければ進め直さない
            var stalled = waits && rnd.Next(2) == 0;
            if (span >= minSpan && (rnd.Next(3) == 0 || (span >= maxAhead && !stalled) || done))
            {
                var newFront = done ? n : front + 1 + (uint)rnd.Next(span);
                if (span == 1)
                {
                    // 確定していればspanは0になる。1なら最後のフレームは予測なのでいま残っている被弾も予測のもの
                    s.OneFrame++;
                    if (g.CarriedHit != 0) s.OneFramePredictedHits++;
                }
                // 書き戻し。状態は確定したところに戻るが、DLLの変数にある被弾は戻らない
                g.Frame = front;
                g.Tainted = false;
                while (g.Frame < n)
                {
                    stream.Add(g.Emit());
                    g.Tick(predicted: g.Frame >= newFront);
                }
                front = newFront;
                s.Rollbacks++;
            }
        }
        stream.Add(g.Emit());
        s.Frames = (int)(g.Frame - start) + 1;
        return s;
    }

    /// <summary>1Pの被弾が入っているレコードの数。</summary>
    private static int Hits(IReadOnlyList<TickRecord> recs) =>
        recs.Count(r => (r.At(TickWords.Record.P1HitKindOffset) & TH09.Record.Generated.HitWindowConst.HitValid) != 0);

    private static List<TickRecord> Filter(IReadOnlyList<TickRecord> input, out RewindReplacer rr)
    {
        rr = new RewindReplacer();
        var outList = new List<TickRecord>();
        // 1回に読む件数は一定ではないので1〜7件に分けて渡す
        var at = 0;
        var size = 1;
        while (at < input.Count)
        {
            var n = Math.Min(size, input.Count - at);
            outList.AddRange(rr.Push(input.Skip(at).Take(n).ToList()));
            at += n;
            size = size % 7 + 1;
        }
        outList.AddRange(rr.Flush());
        return outList;
    }

    /// <summary>通し番号以外の全部の語が一致するかを調べる。違えば最初の違いの説明、同じなら<c>null</c>。</summary>
    private static string? SameExceptSeq(IReadOnlyList<TickRecord> want, IReadOnlyList<TickRecord> got)
    {
        if (want.Count != got.Count) return $"件数が違う（正解{want.Count} / 得た{got.Count}）";
        var seqB = TickWords.Record.SeqBeginOffset >> 2;
        var seqE = TickWords.Record.SeqEndOffset >> 2;
        for (var i = 0; i < want.Count; i++)
        {
            var a = want[i].Words;
            var b = got[i].Words;
            for (var j = 0; j < a.Length; j++)
            {
                if (j == seqB || j == seqE) continue;
                if (a[j] != b[j])
                    return $"{i}件目の語{j}（byte 0x{j * 4:X3}）が違う（正解{a[j]} / 得た{b[j]}）";
            }
        }
        return null;
    }

    private static string? SameAll(IReadOnlyList<TickRecord> want, IReadOnlyList<TickRecord> got)
    {
        if (want.Count != got.Count) return $"件数が違う（入れた{want.Count} / 出た{got.Count}）";
        for (var i = 0; i < want.Count; i++)
            if (!want[i].Words.SequenceEqual(got[i].Words)) return $"{i}件目が違う";
        return null;
    }


    private static Rolled RollbackCase(int seed, bool oneFrame, bool waits)
    {
        var stream = new List<TickRecord>();
        var s = RolledOn(new Game(), stream, seed, liveFrames: 400, maxAhead: 8, waits, oneFrame);
        var truth = new List<TickRecord>();
        TruthOn(new Game(), truth, s.Frames);
        var got = Filter(stream, out var rr);
        var label = $"seed={seed}{(oneFrame ? "・1フレームだけの進め直しあり" : "")}{(waits ? "・描画だけのフレームあり" : "")}";
        Chk($"(a) 標本に見たい形が入っている（{label}）",
            s.Rollbacks > 0 && stream.Count > truth.Count
            && oneFrame == (s.OneFrame > 0) && (!waits || (s.Waits > 0 && s.SyncWaits > 0)) && (waits || s.Waits + s.SyncWaits == 0),
            $"巻き戻し{s.Rollbacks}回（うち1フレームだけ{s.OneFrame}回）・描画だけ 上限{s.Waits}件 / 時刻合わせ{s.SyncWaits}件・"
            + $"生の列{stream.Count}件 / 正解{truth.Count}件");
        var diff = SameExceptSeq(truth, got);
        Chk($"(a) 置き換えた後の列が、巻き戻しの無い同じ対戦と一致する（{label}）", diff is null,
            diff ?? $"{got.Count}件・置き換え{rr.Rewinds}回・捨てた{rr.Dropped}件・畳んだ{rr.Collapsed}件・"
                    + $"置き換えなかった{rr.Unresolved}回");
        // 被弾の語だけがずれて2回に数えたり失ったりしていないかを見る
        Chk($"(a) 置き換えた後の列の被弾の数が正解と同じ（{label}）", Hits(got) == Hits(truth),
            $"正解{Hits(truth)} / 得た{Hits(got)} / 生の列{Hits(stream)}");
        Chk($"(a) 置き換えなかった巻き戻しが0回（{label}）", rr.Unresolved == 0, $"{rr.Unresolved}回");
        // 1フレームだけの進め直しは1回につき1件まとまる。描画だけのフレームを入れたときはその分も加わる
        var collapsedOk = oneFrame || waits ? (waits ? rr.Collapsed >= s.OneFrame + s.SyncWaits : rr.Collapsed == s.OneFrame)
                                            : rr.Collapsed == 0;
        Chk($"(a) 畳んだ件数が標本の重複の数と合う（{label}）", collapsedOk,
            $"畳んだ{rr.Collapsed}件・1フレームだけの進め直し{s.OneFrame}回・時刻合わせの描画だけ{s.SyncWaits}件");
        // 作った列に置き換えの必要な場面が入っているかを調べる
        Chk($"(a) 否定: 置き換えを通さない生の列は正解と一致しない（{label}）",
            SameExceptSeq(truth, stream) is not null);
        // Layer 0には置き換えた後の列が入るのでラウンドの区切りもその列で調べる
        var want = Spans(truth);
        var have = Spans(got);
        Chk($"(a) 置き換えた後の列でのラウンドの区切りが正解と同じ（{label}）", want == have, $"正解{want} / 得た{have}");
        return s;
    }


    /// <summary><paramref name="pauseAt"/>フレーム目に<paramref name="pauseLen"/>件の一時停止を入れた列と入れない列。どちらにも途中に無効なtick（面の読み込み）を5件入れる。</summary>
    private static (List<TickRecord> Paused, List<TickRecord> Plain) PausedPair(int pauseAt, int pauseLen)
    {
        List<TickRecord> Make(int len)
        {
            var g = new Game();
            var list = new List<TickRecord>();
            TruthOn(g, list, pauseAt);
            // 一時停止の間は更新されず、同じ番号のレコードが続く。1件目に直前の更新の被弾が入る
            for (var i = 0; i < len; i++) list.Add(g.Emit());
            TruthOn(g, list, 60);
            g.Valid = false;
            for (var i = 0; i < 5; i++) list.Add(g.Emit());
            g.Valid = true;
            TruthOn(g, list, 3000);
            return list;
        }
        return (Make(pauseLen), Make(0));
    }

    private static void PlainCase()
    {
        // 重複も巻き戻しもない列は通し番号まで変わらない
        var (_, plain) = PausedPair(pauseAt: 60, pauseLen: 0);
        var got0 = Filter(plain, out var rr0);
        var diff0 = SameAll(plain, got0);
        Chk("(b) 重複も巻き戻しも無い列（無効なtick入り）は通し番号まで1語も変わらない", diff0 is null,
            diff0 ?? $"{plain.Count}件");
        Chk("(b) その列では置き換えも『置き換えなかった』も畳みも0回",
            rr0.Rewinds == 0 && rr0.Unresolved == 0 && rr0.Collapsed == 0,
            $"置き換え{rr0.Rewinds} / 置き換えなかった{rr0.Unresolved} / 畳んだ{rr0.Collapsed}");

        // 一時停止の重複は後の1件にまとまる。1つ前のフレーム59が被弾するように60で止める（`Game.Tick`の`t % 7 == 3`）。被弾の語を最初の1件からコピーしないと被弾を1つ失う
        var (paused, want) = PausedPair(pauseAt: 60, pauseLen: 40);
        var got = Filter(paused, out var rr);
        var diff = SameExceptSeq(want, got);
        Chk("(b) 一時停止の重複は後の1件に畳まれ、一時停止の無い同じ対戦と通し番号以外で一致する", diff is null,
            diff ?? $"{paused.Count}件 → {got.Count}件");
        Chk("(b) 一時停止を挟んでも被弾の数が同じ（重複の1件目が運ぶ被弾を失わない）",
            Hits(got) == Hits(want) && Hits(want) > 0, $"正解{Hits(want)} / 得た{Hits(got)}");
        Chk("(b) 畳んだ件数は一時停止の件数ちょうど・置き換えは0回",
            rr.Collapsed == 40 && rr.Rewinds == 0 && rr.Unresolved == 0,
            $"畳んだ{rr.Collapsed} / 置き換え{rr.Rewinds} / 置き換えなかった{rr.Unresolved}");

        // 一時停止が`MaxHeldRecords`より長くても重複をまとめるので手元に溜まらない
        var (longPause, longWant) = PausedPair(pauseAt: 50, pauseLen: RewindReplacer.MaxHeldRecords + 500);
        var rr2 = new RewindReplacer();
        var maxHeld = 0;
        var got2 = new List<TickRecord>();
        foreach (var r in longPause)
        {
            got2.AddRange(rr2.Push([r]));
            maxHeld = Math.Max(maxHeld, rr2.Held);
        }
        got2.AddRange(rr2.Flush());
        Chk("(b) 留める件数の上限を超える一時停止でも、畳んだ後は一時停止の無い列と一致する",
            SameExceptSeq(longWant, got2) is null, $"{longPause.Count}件 → {got2.Count}件");
        Chk("(b) 長い一時停止の間も、留めるのはHoldFrames ＋ 1件まで", maxHeld <= RewindReplacer.HoldFrames + 1,
            $"最大{maxHeld}件");

        // `HoldFrames`より深い巻き戻しを繰り返す。番号の大きい古いレコードを渡せず溜まり続けるので`MaxHeldRecords`の上限に達する
        var g3 = new Game();
        var deep = new List<TickRecord>();
        TruthOn(g3, deep, 1000);
        const int deepCycles = 60; // 40フレーム × 60回 = 2,400件で上限の2,048件を超える
        for (var c = 0; c < deepCycles; c++)
        {
            g3.Frame = 1000 - (RewindReplacer.HoldFrames + 8);
            TruthOn(g3, deep, RewindReplacer.HoldFrames + 8);
        }
        var rr3 = new RewindReplacer();
        var maxHeld3 = 0;
        var got3 = new List<TickRecord>();
        foreach (var r in deep)
        {
            got3.AddRange(rr3.Push([r]));
            maxHeld3 = Math.Max(maxHeld3, rr3.Held);
        }
        got3.AddRange(rr3.Flush());
        Chk("(b) 留めきれない深い戻りが続いても、置き換えずに1語も変わらない",
            SameAll(deep, got3) is null && rr3.Unresolved == deepCycles && rr3.Rewinds == 0,
            $"{deep.Count}件・置き換えなかった{rr3.Unresolved}回");
        Chk("(b) 留める件数は上限を超えず、標本は上限まで届いている",
            maxHeld3 <= RewindReplacer.MaxHeldRecords && maxHeld3 >= RewindReplacer.MaxHeldRecords - 1,
            $"最大{maxHeld3}件 / 上限{RewindReplacer.MaxHeldRecords}");
        // 巻き戻しがなければ手元に留めるのは`HoldFrames`の分だけ
        Chk("(b) ふつうに進んでいる間に留めているのはHoldFrames ＋ 1件まで", HeldWhileRunning() <= RewindReplacer.HoldFrames + 1,
            $"{HeldWhileRunning()}件");
    }

    private static int HeldWhileRunning()
    {
        var g = new Game();
        var rr = new RewindReplacer();
        var most = 0;
        for (var i = 0; i < 500; i++)
        {
            rr.Push([g.Emit()]);
            g.Tick(false);
            most = Math.Max(most, rr.Held);
        }
        return most;
    }


    /// <summary>20フレームの1ラウンド目と結果画面の6件を足して2ラウンド目の最初の状態にする。</summary>
    /// <remarks>ラウンドを短くして番号の戻り（20 → 0）を<see cref="RewindReplacer.HoldFrames"/>以内にする。それより長いと深い巻き戻しとして除かれ、<c>result_state</c>などで見分けていることを調べられない。</remarks>
    private static void FirstRound(Game g, List<TickRecord> list)
    {
        TruthOn(g, list, 20);
        g.CompletedRounds = 1;
        g.P1Wins = 1;
        g.ResultState = 1;
        for (var i = 0; i < 6; i++) list.Add(g.Emit());
        g.ResultState = 0;
        g.Frame = 0;
    }

    private static void RoundCase()
    {
        var list = new List<TickRecord>();
        var g = new Game();
        FirstRound(g, list);
        TruthOn(g, list, 20);
        var got = Filter(list, out var rr);
        Chk("(c) 本物のラウンドの切り替わりは置き換えない（1語も変わらない）", SameAll(list, got) is null,
            $"{list.Count}件・置き換え{rr.Rewinds}回");
        // 巻き戻しとみなして置き換えに失敗しても結果の列は同じになるので回数も見る
        Chk("(c) 切り替わりを巻き戻しの候補にすらしていない", rr.Rewinds == 0 && rr.Unresolved == 0,
            $"置き換え{rr.Rewinds} / 置き換えなかった{rr.Unresolved}");
        var spans = Spans(got);
        Chk("(c) ラウンドの区切りは今までどおり2本", spans == "(-,1):[0,21) (-,2):[26,46)", spans);

        // 2ラウンド目の中の巻き戻しは置き換わり、ラウンドの区切りは正解と同じになる
        var truth = new List<TickRecord>();
        var tg = new Game();
        FirstRound(tg, truth);
        var rolled = new List<TickRecord>();
        var rg = new Game();
        FirstRound(rg, rolled);
        var rs = RolledOn(rg, rolled, seed: 5, liveFrames: 60, maxAhead: 8, waits: true, oneFrame: true);
        var rollbacks = rs.Rollbacks;
        TruthOn(tg, truth, rs.Frames);
        var got2 = Filter(rolled, out var rr2);
        var diff = SameExceptSeq(truth, got2);
        Chk("(c) 切り替わりの後のラウンドの中の巻き戻しは置き換わり、区切りは正解と同じ",
            rollbacks > 0 && diff is null && Spans(got2) == Spans(truth),
            diff ?? $"巻き戻し{rollbacks}回・置き換え{rr2.Rewinds}回・区切り{Spans(got2)}");
    }

    /// <summary>Storyで次の面に進む列。<c>result_state</c>は0のままで面が変わって<c>round_frames</c>が0に戻る。</summary>
    private static void StageCase()
    {
        var g = new Game();
        var list = new List<TickRecord>();
        TruthOn(g, list, 12);
        g.StageIndex = 1;
        g.Frame = 0;
        TruthOn(g, list, 12);
        var got = Filter(list, out var rr);
        Chk("(c) 面が変わって数えが0へ戻るのは置き換えない（1語も変わらない）", SameAll(list, got) is null,
            $"{list.Count}件・置き換え{rr.Rewinds}回");
    }


    /// <summary><see cref="RoundRanges.Compute"/>の結果を1行の文字列にする。</summary>
    private static string Spans(IReadOnlyList<TickRecord> recs)
    {
        uint[] Col(int off) => [.. recs.Select(r => r.At(off))];
        var a = new RoundRanges.Arrays
        {
            Mode = Col(TickWords.Record.ModeOffset),
            StageIndex = Col(TickWords.Record.StageIndexOffset),
            CompletedRounds = Col(TickWords.Record.CompletedRoundsOffset),
            RoundFrames = Col(TickWords.Record.RoundFramesOffset),
            ResultState = Col(TickWords.Record.ResultStateOffset),
            P1Wins = Col(TickWords.Record.P1WinsOffset),
            P2Wins = Col(TickWords.Record.P2WinsOffset),
            RoundsRequired = Col(TickWords.Record.RoundsRequiredOffset),
            P1SpellPoints = [], P2SpellPoints = [], P1BossType = [], P2BossType = [],
        };
        var parts = RoundRanges.Compute(a)
            .SelectMany(k => k.Parts.Select(p =>
                $"({k.Key.StageNumber?.ToString(CultureInfo.InvariantCulture) ?? "-"},"
                + $"{k.Key.RoundNumber.ToString(CultureInfo.InvariantCulture)}):[{p.Start},{p.Stop})"));
        return string.Join(" ", parts);
    }
}
