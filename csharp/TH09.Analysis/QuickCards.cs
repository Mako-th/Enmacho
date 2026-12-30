using TH09.Generated;
using TH09.Layer0;

namespace TH09.Analysis;

/// <summary>カードアタックを何で撃ったか。</summary>
public enum CardSource
{
    /// <summary>通常のチャージ。レベルに応じたゲージを使う。</summary>
    Gauge,

    /// <summary>クイックカードアタック。ゲージを全部使う。C4がC3に格下げされたときは100残る。</summary>
    Quick,

    /// <summary>スペルポイント50万点で出るC3。ゲージは使わない。</summary>
    Spell,
}

/// <summary>カードアタックのレベル。</summary>
public enum CardLevel
{
    C2,
    C3,
    C4,
}

/// <summary>ゲージが減ったtickのカードアタック。</summary>
/// <remarks>
/// <c>Certain</c>は<c>Level</c>が確定しているかどうか。<c>false</c>なら推定。
/// 推定でも<c>Source</c>が<c>Quick</c>ならクイックであることは確か。推定の<c>Gauge</c>は<c>boss_attacks</c>が読めない場合で、格下げされたクイックのC3の可能性もある。
/// </remarks>
public readonly record struct CardDrop(CardSource Source, CardLevel Level, bool Certain);

/// <summary>カードアタックがクイックだったかをLayer 0の毎tickの記録から判定する。</summary>
/// <remarks>
/// ゲームはクイックの回数を数えていない。クイックも普通のカードとして<c>Player+0xB0</c>（<c>spell_attacks</c>）に入り、本体DBの<c>events</c>では見分けられない。そこでゲージの減り方を見る。
/// ボムキーは見ない。てゐのオートボム（<c>0x0041E420</c>）はキーを押さなくても同じ処理に入り、キーを押し続けたまま通常のカードアタックを撃つこともあるため。
/// 回数を増やすのは<c>announce_attack</c>（<c>0x00403E50</c>）。ボス（kind = 2）なら<c>+0xB4</c>（<c>boss_attacks</c>）、それ以外なら<c>+0xB0</c>を増やす。C4は<c>boss_attacks</c>にしか入らないので2つを別々に数える（<see cref="SessionMarks"/>）。
/// 読む列は7つだけだがLayer 0は全部の列を展開するので時間は記録の大きさで決まる（<see cref="ColumnCodec.Decode"/>）。
/// </remarks>
public static class QuickCards
{
    /// <summary>ゲージの減りがレベルごとの消費量とどれだけずれてよいか。同じtickに溜まった分がずれになる。</summary>
    public const double GaugeTol = 6.0;

    /// <summary>減った後のゲージをちょうど0とみなす誤差。</summary>
    public const double CardZeroTol = 1e-6;

    /// <summary>クイックのレベルを決めるしきい値とのずれをどこまで許すか。</summary>
    /// <remarks>記録されたゲージが200.0などのしきい値を少し下回ることがあるのでその分だけ下でも届いたとみなす。広げるほどレベルが推定になる回が増える。</remarks>
    public const double QuickGaugeTol = 1.5;

    /// <summary>通常のチャージで減るゲージとレベル。画面のゲージの目盛りにも使う。</summary>
    public static readonly (double Drop, CardLevel Level)[] DropLevel =
    [
        (100.0, CardLevel.C2),
        (200.0, CardLevel.C3),
        (300.0, CardLevel.C4),
    ];

    /// <summary>クイックを撃つ直前のゲージとレベル。ゲームのクイックの処理（<c>0x0041CA00</c>）のしきい値。</summary>
    /// <remarks>大きいほうから順に調べるので並びを変えない。</remarks>
    public static readonly (double Gauge, CardLevel Level)[] QuickLevelByGauge =
    [
        (400.0, CardLevel.C4),
        (300.0, CardLevel.C3),
        (200.0, CardLevel.C2),
    ];

    /// <summary>1マッチのカードアタックがそれぞれクイックだったかの並び。側ごとに時間の順。</summary>
    /// <remarks>
    /// 要素は<c>true</c> = クイック、<c>false</c> = クイックではない、<c>null</c> = 判定できなかった。
    /// <see cref="P1"/>と<see cref="P2"/>は<c>spell_attacks</c>が増えたtickごとの要素で、本体DBのイベントの<c>SPELL_ATTACK</c>に対応する。
    /// <see cref="P1Boss"/>と<see cref="P2Boss"/>は<c>boss_attacks</c>が増えたtickごとの要素で、<c>BOSS_ATTACK</c>に対応する。クイックのC4はこちらに入る。
    /// どちらも本体DBのイベントと1対1になる。件数が合うかは呼び出し側で調べる。
    /// </remarks>
    public sealed class SessionMarks
    {
        public required IReadOnlyList<bool?> P1 { get; init; }

        public required IReadOnlyList<bool?> P2 { get; init; }

        public required IReadOnlyList<bool?> P1Boss { get; init; }

        public required IReadOnlyList<bool?> P2Boss { get; init; }

        /// <summary>その側の<c>spell_attacks</c>の並び。</summary>
        public IReadOnlyList<bool?> Side(int side) => side switch
        {
            1 => P1,
            2 => P2,
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, "側は1か2"),
        };

        /// <summary>その側の<c>boss_attacks</c>の並び。</summary>
        public IReadOnlyList<bool?> BossSide(int side) => side switch
        {
            1 => P1Boss,
            2 => P2Boss,
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, "側は1か2"),
        };

        /// <summary>要素の合計。0なら「クイックが0回」ではなく、カードアタックが1件も見つかっていない。</summary>
        public int Count => P1.Count + P2.Count + P1Boss.Count + P2Boss.Count;
    }

    /// <summary>Layer 0の1マッチを読んで並びを作る。毎tickの記録がなければ<c>null</c>。</summary>
    public static SessionMarks? Load(AnalysisDb layer0, long sessionId)
    {
        var want = new HashSet<string>(StringComparer.Ordinal)
        {
            TickWords.Record.Flags,
            TickWords.Record.P1Gauge, TickWords.Record.P2Gauge,
            TickWords.Record.P1SpellAttacks, TickWords.Record.P2SpellAttacks,
            TickWords.Record.P1BossAttacks, TickWords.Record.P2BossAttacks,
        };

        var raw = HitWindowReader.SessionColumns(layer0, sessionId, want);
        if (raw is null) return null;

        return new SessionMarks
        {
            P1 = MarksOf(raw, 1, bossWord: false),
            P2 = MarksOf(raw, 2, bossWord: false),
            P1Boss = MarksOf(raw, 1, bossWord: true),
            P2Boss = MarksOf(raw, 2, bossWord: true),
        };
    }

    /// <summary>片側の並びを作る。<paramref name="bossWord"/>が<c>true</c>なら<c>boss_attacks</c>、<c>false</c>なら<c>spell_attacks</c>が増えたtickを調べる。</summary>
    private static List<bool?> MarksOf(Dictionary<string, uint[]> raw, int side, bool bossWord)
    {
        var flags = raw[TickWords.Record.Flags];
        var gauge = raw[side == 1 ? TickWords.Record.P1Gauge : TickWords.Record.P2Gauge];
        var spell = raw[side == 1 ? TickWords.Record.P1SpellAttacks : TickWords.Record.P2SpellAttacks];
        var boss = raw[side == 1 ? TickWords.Record.P1BossAttacks : TickWords.Record.P2BossAttacks];

        var gaugeSpec = TimelineDecode.SpecOf(side == 1 ? TickWords.Record.P1Gauge : TickWords.Record.P2Gauge);
        var spellSpec = TimelineDecode.SpecOf(side == 1 ? TickWords.Record.P1SpellAttacks : TickWords.Record.P2SpellAttacks);
        var bossSpec = TimelineDecode.SpecOf(side == 1 ? TickWords.Record.P1BossAttacks : TickWords.Record.P2BossAttacks);

        var watch = bossWord ? boss : spell;

        var outList = new List<bool?>();
        for (int i = 1; i < flags.Length; i++)
        {
            // 増えたかは生の値で比べる。読めなかったtickはDLLが書かず前の値が残っているので増えたtickの数が本体DBのイベントと一致する
            if (watch[i] <= watch[i - 1]) continue;

            // 前後どちらかのtickで値が読めていないとゲージが減ったのか読めなかっただけなのか区別できない。「クイックではない」と混ざらないようnullにする
            var g0 = TimelineDecode.Decode(gaugeSpec, gauge[i - 1], flags[i - 1]);
            var g1 = TimelineDecode.Decode(gaugeSpec, gauge[i], flags[i]);
            var b0 = TimelineDecode.Decode(bossSpec, boss[i - 1], flags[i - 1]);
            var b1 = TimelineDecode.Decode(bossSpec, boss[i], flags[i]);
            var s0 = TimelineDecode.Decode(spellSpec, spell[i - 1], flags[i - 1]);
            var s1 = TimelineDecode.Decode(spellSpec, spell[i], flags[i]);
            if (g0.IsMissing || g1.IsMissing || b0.IsMissing || b1.IsMissing
                || s0.IsMissing || s1.IsMissing)
            {
                outList.Add(null);
                continue;
            }

            double before = g0.AsDouble, after = g1.AsDouble;
            outList.Add(IsQuickDrop(before, after,
                                    b1.AsLong > b0.AsLong, s1.AsLong > s0.AsLong));
        }
        return outList;
    }

    /// <summary>回数が増えたtickのカードアタックがクイックか。判定できなければ<c>null</c>。</summary>
    /// <remarks>
    /// ゲージが減っていなければスペルポイント50万点のカードアタックなのでクイックではない。このときボスも一緒に出て<c>boss_attacks</c>が増えることがある。
    /// 減っていれば<see cref="OfDrop"/>で判定する。
    /// <see cref="OfDrop"/>でレベルが決まらなくてもゲージがちょうど0になっていればクイックとする。0にするのはクイック（<c>0x0041CA00</c>）とてゐのオートボム（<c>0x0041E420</c>）だけで、オートボムもクイックに数える。
    /// レベルが決まらないのは直前のゲージが200に届いていない回（実測で100〜198）。多くは被弾でゲージが一括で加算されるtick（<c>player_state</c>が4から3に変わるtick）で、直前のゲージが加算の前の値になっている。
    /// </remarks>
    public static bool? IsQuickDrop(double before, double after, bool? bossRose, bool spellRose)
    {
        if (after >= before - CardZeroTol) return false;      // スペルポイント50万点
        var got = OfDrop(before, after, bossRose, spellRose);
        if (got is CardDrop d) return d.Source == CardSource.Quick;
        // レベルが決まらなくてもゲージが0になっていればクイック
        return Math.Abs(after) <= CardZeroTol ? true : null;
    }

    /// <summary>ゲージが<paramref name="before"/>から<paramref name="after"/>に減ったtickのカードアタックを決める。カードアタックでなければ<c>null</c>。</summary>
    /// <param name="bossRose">同じtickに<c>boss_attacks</c>が増えたか。読めなければ<c>null</c>。</param>
    /// <param name="spellRose">同じtickに<c>spell_attacks</c>が増えたか。</param>
    /// <remarks>判定の順番を変えない。ゲージが0になったかは減った量より先に見る。100から0になったクイックを減った量で見ると通常のC2になってしまうため。</remarks>
    public static CardDrop? OfDrop(double before, double after, bool? bossRose, bool spellRose)
    {
        bool zero = Math.Abs(after) <= CardZeroTol;
        if (bossRose == true)
            // ボスが出るのはC4だけなのでboss_attacksが増えていればC4。直前のゲージが400近くてもC3のことがあるのでゲージでは決めない
            return new CardDrop(zero ? CardSource.Quick : CardSource.Gauge, CardLevel.C4, true);

        if (zero)
            // 通常のカードアタックではゲージが100未満にならないので0になればクイック。レベルが決まらずnullでもそのまま返す。減った量で決めると198.98から0になったクイックが通常のC3になる
            return QuickOfGauge(before);

        double drop = before - after;
        CardLevel? level = null;
        foreach (var (v, lv) in DropLevel)
        {
            if (Math.Abs(drop - v) <= GaugeTol) { level = lv; break; }
        }
        if (level is null) return null;      // ラウンドの終わりのリセットなど
        if (level == CardLevel.C4)
        {
            // boss_attacksが読めないと通常のC4と格下げされたクイックのC3を見分けられない。C4の推定とする
            if (bossRose is null) return new CardDrop(CardSource.Gauge, CardLevel.C4, false);
            if (!spellRose) return null;     // どちらの回数も増えていないのでカードアタックではない
            // 相手サイドにボスがいるとクイックのC4はC3に格下げされ、ゲージは100残る。通常のC4と同じ量が減るがboss_attacksは増えない
            return new CardDrop(CardSource.Quick, CardLevel.C3, true);
        }
        return new CardDrop(CardSource.Gauge, level.Value, true);
    }

    /// <summary>クイックを撃つ直前のゲージからレベルを決める。いちばん低いしきい値にも届いていなければ<c>null</c>。</summary>
    /// <remarks>
    /// <c>null</c>はレベルが決まらないという意味で、クイックではないという意味ではない。クイックかどうかは<see cref="IsQuickDrop"/>で判定する。
    /// <see cref="QuickGaugeTol"/>を広げてもレベルが決まる回は少ししか増えず、しきい値の少し下の回を1つ上のレベルに間違える。
    /// </remarks>
    public static CardDrop? QuickOfGauge(double before)
    {
        CardLevel? level = null;
        foreach (var (th, lv) in QuickLevelByGauge)
        {
            if (before >= th - QuickGaugeTol) { level = lv; break; }
        }
        if (level is null) return null;
        bool near = false;
        foreach (var (th, _) in QuickLevelByGauge)
        {
            if (Math.Abs(before - th) <= QuickGaugeTol) { near = true; break; }
        }
        // しきい値から1.5以内なら1つ隣のレベルだった可能性があるので推定にする。クイックであることは変わらない
        return new CardDrop(CardSource.Quick, level.Value, !near);
    }
}
