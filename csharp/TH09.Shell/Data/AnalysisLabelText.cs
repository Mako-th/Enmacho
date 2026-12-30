using TH09.Analysis;

namespace TH09.Shell.Data;

/// <summary><c>TH09.Analysis</c>が日本語で作るシークバーの点と帯の名前を、画面の言語で作り直す。</summary>
/// <remarks>
/// <c>TH09.Analysis</c>の日本語の出力は検証に使うので言語で変えず、このクラスで画面の言語にする。
/// サイド（1P・2P）の付け方と注釈の括弧は言語で変わらないので<see cref="CardEvents.SideLabel"/>と<see cref="CardEvents.NoteLabel"/>をそのまま使う。
/// 日本語の画面では<see cref="L.T"/>が渡した語をそのまま返すので<c>TH09.Analysis</c>の名前と同じになる。
/// </remarks>
internal static class AnalysisLabelText
{
    /// <summary>語を1つ画面の言語にする。英語の表にない語（<c>Quick</c> / <c>Boss</c> / <c>C2</c>など）はそのまま返す。</summary>
    private static string Word(string ja) => L.T(ja);

    /// <summary>注釈が2つ以上あるときの区切り。</summary>
    private static string NoteJoin => L.Pick(CardEvents.NoteJoin, ", ");

    /// <summary>名前の後ろに出どころの注釈と追加の注釈を付ける。空の注釈は付けない。</summary>
    private static string WithNotes(string name, CardSource source, IReadOnlyList<string>? extra)
    {
        var notes = new List<string>();
        var head = CardEvents.SourceNote(source);
        if (head.Length > 0) notes.Add(Word(head));
        if (extra is not null)
            foreach (var s in extra)
                if (!string.IsNullOrEmpty(s)) notes.Add(Word(s));
        return CardEvents.NoteLabel(name, string.Join(NoteJoin, notes));
    }

    /// <summary>シークバーの点に添えるカードアタックの短い名前（<see cref="CardEvents.CardLabel"/>の画面の言語版）。サイドは付けない。</summary>
    public static string CardLabel(CardSource source, CardLevel level)
        => WithNotes(CardEvents.CardLevelName(level), source, null);

    /// <summary>カードアタック1件の名前（<see cref="CardEvents.CardFullName"/>の画面の言語版）。同時に出たボスの名前もつなげる。サイドは付けない。</summary>
    public static string CardFullName(CardEvents cards, CardAttackEvent e, IReadOnlyList<string>? extra = null)
    {
        var name = CardEvents.CardLevelName(e.Level);
        if (cards.MergedBoss(e) is BossAttackEvent b)
            name = name + CardEvents.BossJoin + CardEvents.BossShortName(b.Source);
        return WithNotes(name, e.Source, extra);
    }

    /// <summary>ボスアタックの短い名前（<see cref="CardEvents.BossLabel"/>の画面の言語版）。サイドは付けない。</summary>
    public static string BossLabel(BossSource source, int? level)
    {
        var name = CardEvents.BossShortName(source);
        return level is int lv && CardEvents.BossLevelNote(lv) is string note
            ? CardEvents.NoteLabel(name, Word(note)) : name;
    }

    /// <summary>「1P 」のようなサイドの付いた名前を画面の言語にする。</summary>
    private static string Sided(string ja)
    {
        // サイドは言語で変わらないので残し、後ろの語だけを訳す。サイドが分からない帯は「?P 」で始まる
        if (ja.Length > 3 && ja[1] == 'P' && ja[2] == ' ' && (char.IsAsciiDigit(ja[0]) || ja[0] == '?'))
            return ja[..3] + Word(ja[3..]);
        return Word(ja);
    }

    /// <summary>凍結の帯の名前（<see cref="FreezeSpan.Label"/>の画面の言語版）。</summary>
    /// <remarks>
    /// カットインの帯が誰の発動かを示しているとき（<c>LabelSide</c>が入っているとき）はその発動の名前を作る。
    /// ほかの帯の名前は固定の語なのでサイドを除いた部分を訳す。
    /// </remarks>
    public static string SpanLabel(Window? win, FreezeSpan sp)
    {
        // 被弾窓がなくても固定の語の帯は訳せる
        if (string.Equals(sp.Kind, FreezeSpans.KindCutin, StringComparison.Ordinal) && sp.LabelSide is not null
            && win is not null)
        {
            var cards = CardEvents.For(win);
            var parts = cards.CutinParts(sp.Index);
            // LabelSideが入るのは名前が発動を示しているときだけなのでカードかボスのどちらかが見つかるはず。どちらもなければTH09.Analysisの中でLabelSideと発動の判定が食い違っている
            if (parts.Card is CardAttackEvent c)
                return CardEvents.SideLabel(c.Side, CardFullName(cards, c))!;
            if (parts.Boss is BossAttackEvent b)
                return CardEvents.SideLabel(b.Side, BossLabel(b.Source, b.Level))!;
        }
        return Sided(sp.Label);
    }

    /// <summary>凍結の種別だけで決まる名前（<see cref="FreezeSpans.Label"/>の画面の言語版）。サイドの付かない種別に使う。</summary>
    public static string KindLabel(string kind) => Word(FreezeSpans.Label(kind));

    /// <summary>被弾で出る弾消しリングの点の名前（<see cref="GaugeRecovery.RingPointLabel"/>の画面の言語版）。</summary>
    public static string RingPointLabel(Window win, ClearRingOrigin e)
        => CardEvents.SideLabel(e.Side, Word(GaugeRecovery.RingPointName(win, e)))!;

    /// <summary>ゲージ回復の予定の点の名前（<see cref="GaugeRecovery.RecoveryPointLabel"/>の画面の言語版）。弾消しリングの点にまとめた回復なら<c>null</c>。</summary>
    public static string? RecoveryPointLabel(Window win, RecoveryEvent e)
        => GaugeRecovery.RecoveryPointName(win, e) is string name
            ? CardEvents.SideLabel(e.Side, Word(name)) : null;
}
