using TH09.Generated;
using TH09.TickBus;

namespace TH09.Record;

/// <summary>記録済みのtickを、HiganRToolのネット対戦がゲームを巻き戻して進め直した後のtickで置き換える。</summary>
/// <remarks>
/// HiganRToolの動作と数値はHiganRToolのソースを読んだ限りのもの（実測ではない）。
/// HiganRToolは相手の入力を予測してフレームを進め、Presentの後にメモリを書き戻してから更新の走査<c>0x0042C700</c>を必要な回数だけ呼んで進め直す。
/// tickフックは<c>0x0042C700</c>の入り口にある（<c>detour.c</c>の<c>DETOUR_SITE_CAPTURE</c>）ので進め直したtickもリングに積まれる。
/// <c>round_frames</c>（<c>0x004A7E40</c>）は書き戻す範囲（<c>game_globals</c> = <c>0x004A7C80</c>〜<c>0x004ACE0C</c>）にあるので、進め直しの最初のレコードで値が小さくなる。小さくなったらそのフレーム以降の古いレコードを捨てて新しい方を残す。
/// <see cref="StateMachine"/>は受け取ったレコードをすぐDBに書くので<see cref="HoldFrames"/>フレーム分を手元に留めてから渡す。
/// 同じ<c>round_frames</c>が続いたときは最後の1件だけを残す（<see cref="Collapsed"/>）。一時停止の間の重複も消える。
/// 使うのはHiganRTool.dllを読み込んでいるゲームの監視だけ（<c>CaptureParts.MakeMonitorSource</c>）。走査では使わない。
/// 座標リング（<c>CoordRingReader</c>）は直さないので巻き戻しをまたいだ被弾窓には捨てたtickの座標も入る（推定）。
/// </remarks>
public sealed class RewindReplacer
{
    /// <summary>同じラウンドのレコードを手元に留めるフレーム数。これより深い巻き戻しは置き換えられない。</summary>
    /// <remarks>HiganRToolの予測の上限は16フレーム（<c>MAX_AHEAD</c>）で、進め直しで戻るのは最大17フレーム（ソースを読んだ限り）。余裕を見て上限の2倍にしてある。監視の記録はこの分（60fpsで約0.5秒）遅れてDBに入る。</remarks>
    public const int HoldFrames = 32;

    /// <summary>手元に留めるレコードの上限（件）。1件1,088バイトなので約2.2MB。</summary>
    /// <remarks>ふつうは<see cref="HoldFrames"/>で足りる。<see cref="HoldFrames"/>より深い巻き戻しが続くとフレーム番号の大きい古いレコードを渡せないまま件数が増えるので件数でも制限する。</remarks>
    public const int MaxHeldRecords = 2048;

    /// <summary>1つ前のtickで起きたことが入る語（被弾・速度の倍率・当たり判定の一覧の件数）。</summary>
    /// <remarks>
    /// DLLは起きたことを自分の変数（<c>g_hit_*</c> / <c>g_speed_mult</c> / <c>g_hit_list_count</c>）に溜め、次の<c>tickhook_capture</c>（<c>capture.c</c>）でレコードに書いて0に戻す。
    /// この変数はゲームのメモリではないのでHiganRToolが書き戻しても元に戻らない。進め直しの最初のレコードには捨てた予測のtickで起きたことが入ってしまう。
    /// そのため置き換えるときは捨てる側の同じフレームのレコードからこの語をコピーする。
    /// <c>capture.c</c>に語を足したらこの一覧にも足す。<c>csharp/tools/test_rewind_replacer.py</c>が抜けを調べる。
    /// </remarks>
    public static readonly (string Name, int Offset)[] CarriedWords =
    [
        (TickWords.Record.P1HitKind, TickWords.Record.P1HitKindOffset),
        (TickWords.Record.P1HitObj, TickWords.Record.P1HitObjOffset),
        (TickWords.Record.P1HitX, TickWords.Record.P1HitXOffset),
        (TickWords.Record.P1HitY, TickWords.Record.P1HitYOffset),
        (TickWords.Record.P2HitKind, TickWords.Record.P2HitKindOffset),
        (TickWords.Record.P2HitObj, TickWords.Record.P2HitObjOffset),
        (TickWords.Record.P2HitX, TickWords.Record.P2HitXOffset),
        (TickWords.Record.P2HitY, TickWords.Record.P2HitYOffset),
        (TickWords.Record.P1HitObjPtr, TickWords.Record.P1HitObjPtrOffset),
        (TickWords.Record.P2HitObjPtr, TickWords.Record.P2HitObjPtrOffset),
        (TickWords.Record.P1HitLaserX, TickWords.Record.P1HitLaserXOffset),
        (TickWords.Record.P1HitLaserY, TickWords.Record.P1HitLaserYOffset),
        (TickWords.Record.P2HitLaserX, TickWords.Record.P2HitLaserXOffset),
        (TickWords.Record.P2HitLaserY, TickWords.Record.P2HitLaserYOffset),
        (TickWords.Record.P1HitLaserAngle, TickWords.Record.P1HitLaserAngleOffset),
        (TickWords.Record.P2HitLaserAngle, TickWords.Record.P2HitLaserAngleOffset),
        (TickWords.Record.P1HitElemRadius, TickWords.Record.P1HitElemRadiusOffset),
        (TickWords.Record.P2HitElemRadius, TickWords.Record.P2HitElemRadiusOffset),
        (TickWords.Record.P1SpeedMult, TickWords.Record.P1SpeedMultOffset),
        (TickWords.Record.P2SpeedMult, TickWords.Record.P2SpeedMultOffset),
        (TickWords.Record.P1HitListCount, TickWords.Record.P1HitListCountOffset),
        (TickWords.Record.P2HitListCount, TickWords.Record.P2HitListCountOffset),
    ];

    /// <summary>同じラウンドかを見分ける語。全部が同じなら同じラウンドとみなす。</summary>
    /// <remarks>
    /// 次のラウンドや面に進んだときも<c>round_frames</c>は0に戻るので巻き戻しと区別するために使う。ラウンドが変わると<c>result_state</c>が1から0になり（<see cref="RoundRanges.Compute"/>）、<c>completed_rounds</c>・勝ち数・面のどれかも変わる。
    /// HiganRToolはラウンドの境目と場面の切り替えをまたいで予測しない（ソースを読んだ限り）ので巻き戻しの前後ではこれらの語は同じで<c>result_state</c>も0のまま。
    /// </remarks>
    private static readonly int[] KeyOffsets =
    [
        TickWords.Record.ModeOffset,
        TickWords.Record.StageIndexOffset,
        TickWords.Record.CompletedRoundsOffset,
        TickWords.Record.RoundsRequiredOffset,
        TickWords.Record.P1WinsOffset,
        TickWords.Record.P2WinsOffset,
        TickWords.Record.P1CharacterOffset,
        TickWords.Record.P2CharacterOffset,
    ];

    private readonly List<TickRecord> _held = [];

    /// <summary><see cref="_held"/>の末尾に続く同じラウンドのレコードの先頭の添字。なければ<c>_held.Count</c>。巻き戻した先はこの添字から後だけで探す。</summary>
    private int _runStart;

    /// <summary>巻き戻しを見つけて置き換えた回数。</summary>
    public long Rewinds { get; private set; }

    /// <summary>置き換えで捨てた予測のtickのレコードの数。</summary>
    public long Dropped { get; private set; }

    /// <summary>巻き戻しを見つけたが戻った先のレコードが手元になく置き換えなかった回数。レコードはそのまま渡す。</summary>
    public long Unresolved { get; private set; }

    /// <summary>同じラウンドで同じ<c>round_frames</c>が続いたために捨てたレコードの数。</summary>
    /// <remarks>
    /// 同じ番号が続くのは次のとき（HiganRToolの動作はソースを読んだ限り）:
    /// (1) 1フレームだけの進め直し。予測が当たっていても書き戻して進め直す。
    /// (2) 描画だけのフレーム。相手を待つ間や時刻合わせで更新せずに走査だけを呼ぶ。
    /// (3) 一時停止。
    /// 状態は最後の1件を残し、<see cref="CarriedWords"/>だけは最初の1件の値にする。
    /// (1)の後の1件には捨てた予測のtickの被弾が入っている。確定した被弾は次のレコードに入るので後の1件の値を使うと2回に数える。
    /// (2)と(3)では最初の1件にだけ直前の更新の被弾が入り、後の1件は0になる。後の値を残すと被弾を失う。
    /// </remarks>
    public long Collapsed { get; private set; }

    public int Held => _held.Count;

    /// <summary>リングから読んだ順にレコードを受け取り、もう置き換わることのないレコードを順に返す。</summary>
    public List<TickRecord> Push(IReadOnlyList<TickRecord> records)
    {
        var released = new List<TickRecord>();
        foreach (var r in records)
        {
            Add(r);
            Release(released, flushAll: false);
        }
        return released;
    }

    /// <summary>手元に留めているレコードを全部返す。マッチを閉じる直前に呼ぶ。</summary>
    public List<TickRecord> Flush()
    {
        var released = new List<TickRecord>();
        Release(released, flushAll: true);
        return released;
    }

    private void Add(TickRecord r)
    {
        if (!InRound(r))
        {
            _held.Add(r);
            _runStart = _held.Count; // このレコードはラウンドの外なので範囲に入れない
            return;
        }
        var runEmpty = _runStart >= _held.Count;
        if (runEmpty || !SameKey(_held[^1], r))
        {
            _held.Add(r);
            _runStart = _held.Count - 1; // このレコードから新しいラウンド
            return;
        }
        long last = RoundFrames(_held[^1]);
        long now = RoundFrames(r);
        if (now == last)
        {
            // 同じ番号が続いた。後の1件を残す（理由は`Collapsed`）。ラウンド中の末尾の1件はReleaseが渡さないのでここで置き換えてよい
            _held[^1] = WithCarriedFrom(r, _held[^1]);
            Collapsed++;
            return;
        }
        if (now < last && last - now <= HoldFrames)
        {
            var p = -1;
            for (var i = _runStart; i < _held.Count; i++)
            {
                if (RoundFrames(_held[i]) >= now) { p = i; break; }
            }
            if (p >= 0 && RoundFrames(_held[p]) == now)
            {
                _held.Add(WithCarriedFrom(r, _held[p]));
                Dropped += _held.Count - 1 - p;
                _held.RemoveRange(p, _held.Count - 1 - p);
                Rewinds++;
                return;
            }
            Unresolved++;
        }
        else if (now < last)
        {
            Unresolved++;
        }
        _held.Add(r);
    }

    /// <summary>巻き戻した先になりえないレコードを先頭から<paramref name="released"/>へ移す。</summary>
    private void Release(List<TickRecord> released, bool flushAll)
    {
        var take = 0;
        if (flushAll)
        {
            take = _held.Count;
        }
        else if (_held.Count > 0)
        {
            long newest = RoundFrames(_held[^1]);
            while (take < _held.Count - 1)
            {
                // ラウンドの範囲の外のレコードとHoldFramesより古いフレームは巻き戻した先にならない
                var settled = take < _runStart
                              || RoundFrames(_held[take]) + HoldFrames < newest
                              || _held.Count - take > MaxHeldRecords;
                if (!settled) break;
                take++;
            }
            // 末尾の1件は次のレコードと番号を比べるために残す。ラウンドの範囲の外なら比べないので渡す
            if (take == _held.Count - 1 && _runStart >= _held.Count) take = _held.Count;
        }
        if (take == 0) return;
        released.AddRange(_held.GetRange(0, take));
        _held.RemoveRange(0, take);
        _runStart = Math.Max(0, _runStart - take);
    }

    /// <summary>ラウンドの進行中（結果画面の前）の有効なtickか。</summary>
    private static bool InRound(TickRecord r) =>
        (r.At(TickWords.Record.FlagsOffset) & TickReplay.RequiredFlags) == TickReplay.RequiredFlags
        && r.At(TickWords.Record.ResultStateOffset) == 0;

    private static bool SameKey(TickRecord a, TickRecord b)
    {
        foreach (var off in KeyOffsets)
            if (a.At(off) != b.At(off)) return false;
        return true;
    }

    private static long RoundFrames(TickRecord r) => r.At(TickWords.Record.RoundFramesOffset);

    /// <summary><paramref name="r"/>のコピーを作り、<see cref="CarriedWords"/>だけ<paramref name="from"/>の値にする。元の配列はほかから参照されているかもしれないので書き換えない。</summary>
    private static TickRecord WithCarriedFrom(TickRecord r, TickRecord from)
    {
        var words = (uint[])r.Words.Clone();
        foreach (var (_, off) in CarriedWords) words[off >> 2] = from.At(off);
        return new TickRecord(words);
    }
}
