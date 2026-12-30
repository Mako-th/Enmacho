using TH09.Record.Generated;
using TH09.TickBus;
using R = TH09.Generated.TickWords.Record;

namespace TH09.Record;

/// <summary>tickのレコードから、被弾窓を取るきっかけになる被弾とクイック（起点）を見つける。</summary>
/// <remarks>記録済みのtickからも同じ起点を求められるように、保存する処理（<see cref="HitWindowCollector"/>）と分けてある。</remarks>
public static class HitTriggers
{
    /// <summary>1tickで見つけた起点1つ。</summary>
    /// <param name="Side">1 = 1P、2 = 2P。</param>
    /// <param name="Trigger">起点の種類（<see cref="HitsIn"/>を参照）。</param>
    public readonly record struct Signal(int Side, string Trigger);

    /// <summary>ライフやゲージなどプレイヤーの値を読めたtickか。</summary>
    /// <remarks>
    /// 読めなかったtickのレコードには前の値が残っている。次に読めたtickとの差を取ると実際にはない被弾が見つかる。このときは両側の<c>life_raw</c>が同じtickで減り、<c>hit_kind</c>がない。
    /// <see cref="RoundIsLive"/>では見つけられない。プレイヤーの値を見ていないので読めなかったtickも対戦中に見える。
    /// </remarks>
    public static bool PlayersReadable(TickRecord rec) =>
        (rec.At(R.FlagsOffset) & HitWindowConst.FlagPlayersValid) != 0;

    /// <summary>ラウンドの途中で時間が進んでいるtickか。Layer 1も同じ条件を使う。</summary>
    /// <remarks>
    /// 1つの値だけでは判定できない。<c>life_raw</c>はラウンドの境目でも減る。境目で<c>round_frames</c>と<c>completed_rounds</c>が変わらず、<c>result_state</c>だけが2から0に戻ることもある。
    /// 対戦中か（<c>result_state</c>が0か）は直前のtickで見る。勝敗を決めた被弾では同じtickで<c>completed_rounds</c>と<c>result_state</c>が0から1になるので今のtickで見るとその被弾を落とす。
    /// </remarks>
    public static bool RoundIsLive(TickRecord rec, TickRecord? prev)
    {
        if (prev is not TickRecord p) return false;
        return p.At(R.ResultStateOffset) == 0
               && rec.At(R.RoundFramesOffset) >= p.At(R.RoundFramesOffset)
               && rec.At(R.CompletedRoundsOffset) >= p.At(R.CompletedRoundsOffset)
               && rec.At(R.StageIndexOffset) == p.At(R.StageIndexOffset);
    }

    /// <summary>ボムのキーが押されているtickか。</summary>
    /// <remarks><c>pN_input_replay</c>は入力の構造体の<c>+0x2C</c>で、押している間ずっとビットが立つ。押した瞬間だけを見ると押し続けたままゲージが200を超えて出たクイックを落とす。</remarks>
    public static bool BombHeld(uint inputReplay) => (inputReplay & HitWindowConst.InputReplayBomb) != 0;

    /// <summary><paramref name="side"/>の盤面が1フレーム進んだtickか。</summary>
    /// <remarks>
    /// <c>pN_hit_list_count</c>のbit31はその側の<c>Player::on_tick</c>（<c>0x0041E900</c>）が最後まで実行されたtickだけ1になる。
    /// カットインの間は<c>0x0041E90B</c>、咲夜の時止めの間は<c>0x0041E920</c>で途中から戻る。末尾の<c>call 0x41ba80</c>にあるフックが呼ばれず、盤面も止まっている。
    /// </remarks>
    public static bool RingAdvanced(TickRecord rec, int side) =>
        (rec.At(side == 1 ? R.P1HitListCountOffset : R.P2HitListCountOffset)
         & HitWindowConst.HitlistValid) != 0;

    /// <summary>このtickの起点を返す。</summary>
    /// <remarks>
    /// <c>life_raw</c>: ライフが減った。リザルトの後にも<c>result_state</c>が2から0に戻るのと同時に0になるので<see cref="RoundIsLive"/>のtickだけを調べる
    /// <c>hit_kind</c>: 被弾のフックが被弾を記録した。レコードに入るのは次のtickになる。ずれは<see cref="HitWindowCollector"/>が直す
    /// <c>quick</c>: ボムのキーが押されていて<c>pN_gauge</c>が減った。ゲージが200未満で押しても<c>0x0041CB4D</c>で何もせずに戻るので押しただけでは起点にしない
    /// <c>hit_kind</c>と<c>quick</c>は試合中にしか起きないので<see cref="RoundIsLive"/>を調べない。
    /// ゲージはfloatのビットを整数のまま比べる。負にならないので大小は変わらない。
    /// てゐのオートボムはキーを押さずに出るので<c>quick</c>にならない。被弾と同時に出るのでほかの2つの起点で被弾窓に入る。
    /// </remarks>
    public static List<Signal> HitsIn(TickRecord rec, TickRecord? prev, IReadOnlyList<string> triggers)
    {
        var outv = new List<Signal>();
        if (!PlayersReadable(rec)) return outv;
        // 前のtickとの差を見るlife_rawとquickは前のtickも読めているときだけ調べる
        bool prevOk = prev is TickRecord pr && PlayersReadable(pr);
        bool wantLife = triggers.Contains(HitWindowConst.TriggerLifeRaw, StringComparer.Ordinal);
        bool wantKind = triggers.Contains(HitWindowConst.TriggerHitKind, StringComparer.Ordinal);
        bool wantQuick = triggers.Contains(HitWindowConst.TriggerQuick, StringComparer.Ordinal);
        bool live = wantLife && prevOk && RoundIsLive(rec, prev);

        for (int side = 1; side <= 2; side++)
        {
            int lifeOff = side == 1 ? R.P1LifeRawOffset : R.P2LifeRawOffset;
            int kindOff = side == 1 ? R.P1HitKindOffset : R.P2HitKindOffset;
            int inputOff = side == 1 ? R.P1InputReplayOffset : R.P2InputReplayOffset;
            int gaugeOff = side == 1 ? R.P1GaugeOffset : R.P2GaugeOffset;

            if (wantLife && live && prev is TickRecord p1 && rec.At(lifeOff) < p1.At(lifeOff))
                outv.Add(new Signal(side, HitWindowConst.TriggerLifeRaw));
            if (wantKind && (rec.At(kindOff) & HitWindowConst.HitValid) != 0)
                outv.Add(new Signal(side, HitWindowConst.TriggerHitKind));
            if (wantQuick && prevOk && prev is TickRecord p2
                && BombHeld(rec.At(inputOff)) && rec.At(gaugeOff) < p2.At(gaugeOff))
                outv.Add(new Signal(side, HitWindowConst.TriggerQuick));
        }
        return outv;
    }
}
