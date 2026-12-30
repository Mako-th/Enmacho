using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Analysis;

namespace TH09.Shell.ViewModels;

internal sealed partial class HitWindowViewModel
{
    /// <summary>一時停止の凡例を作る。この被弾窓にある停止の名前と回数を1行にまとめる。</summary>
    private void BuildFreezeLegend()
    {
        var w = _window;
        if (w is null) { FreezeLegendRows = []; return; }
        var got = FreezeSpans.Of(w);
        // 数えるときの鍵はTH09.Analysisの日本語の名前、表示するのは画面の言語の名前
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var shown = new Dictionary<string, string>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var sp in got.Spans)
        {
            if (!seen.ContainsKey(sp.Label))
            {
                seen[sp.Label] = 0;
                order.Add(sp.Label);
                shown[sp.Label] = Data.AnalysisLabelText.SpanLabel(w, sp);
            }
            seen[sp.Label]++;
        }
        var rows = new List<KvRow>
        {
            new(L.T("この被弾窓の一時停止"), order.Count == 0 ? L.T("なし")
                : string.Join(" / ", order.Select(k => seen[k] > 1 ? shown[k] + " ×" + seen[k] : shown[k]))),
        };
        // ほかの帯の中に入っている帯は重なって濃く見えるのでその本数も出す
        int nest = got.Spans.Count(s => s.Depth > 0);
        if (nest > 0) rows.Add(new KvRow(L.T("入れ子"), L.T("{0}本が別の帯の中", nest)));
        // 警告の文はTH09.Analysisが日本語で作る
        rows.AddRange(got.Warnings.Select(x => new KvRow(L.T("注意"), L.T(x))));
        FreezeLegendRows = rows;
    }

    // カードアタックの凡例の行に付ける鍵。検査が「数えたもの」と「凡例の行」を照合するのに使う。
    // 盤面の凡例の鍵（LegendMaterialKeys）と混ざらないように接頭辞を変えてある
    private static class CardLegendKeys
    {
        public static string Source(string srcKey, int side) => "cardsrc:" + srcKey + ":" + side;
        public const string SpellHollow = "cardspell";
        public static string Estimate(string note) => "cardest:" + note;
    }

    /// <summary>シークバーに打つカードアタックの点の凡例を作る。</summary>
    /// <remarks>
    /// 1. 点の色と件数。発動の種類（ゲージ・クイック・スペルポイント）とサイドごとに1行
    /// 2. 中抜きの点の説明。弾消しリングが出ない発動（スペルポイントによるものか、レベルが決まらないもの）を表す。サイドごとには分けず、最初に出た点の色を見本にする
    /// 3. 推定になった発動の理由と件数。ゲージの減り方からはどのカードか決められないことがある
    /// 色はシークバーと同じ<see cref="Views.StripCanvas.TickLabelBrush"/>で決める。
    /// 被弾窓の最初のtickより前の発動（<c>Index</c>が負）はシークバーに点を打てないので数えない。
    /// </remarks>
    private void BuildCardLegend()
    {
        var w = _window;
        if (w is null) { CardLegendRows = []; CardLegendMaterials = []; return; }
        var cards = CardEvents.For(w).Cards().Where(e => e.Index >= 0).ToList();
        if (cards.Count == 0) { CardLegendRows = []; CardLegendMaterials = []; return; }

        var pal = Views.BoardPalette.Of(Theme);
        var rows = new List<LegendRow>();
        var mats = new List<string>();

        // ---- ① 源 → 色 → 件数 ------------------------------------------------
        foreach (CardSource src in Enum.GetValues<CardSource>())
        {
            var ja = CardEvents.SourceLongName(src);
            if (ja is null) continue;      // 名前の表にない種類は出さない
            // 先に出たサイドから並べる（cardsはtickの順に並んでいる）
            var order = new List<int>();
            var count = new Dictionary<int, int>();
            foreach (var e in cards)
            {
                if (e.Source != src) continue;
                if (!count.ContainsKey(e.Side)) order.Add(e.Side);
                count[e.Side] = count.GetValueOrDefault(e.Side) + 1;
            }
            var srcKey = CardEvents.SourceKey(src);
            foreach (var side in order)
            {
                var key = CardLegendKeys.Source(srcKey, side);
                mats.Add(key);
                var color = Views.StripCanvas.TickLabelBrush(pal, side, srcKey);
                rows.Add(new LegendRow
                {
                    Swatch = color, Round = true,
                    Text = L.T(ja), Note = L.T("{0}件", count[side]),
                    Key = key,
                });
            }
        }

        // ---- ② 中抜きの点（盤面にリングが出ない回） ----------------------------
        var hollow = cards.Where(e => e.Source == CardSource.Spell || e.Level is null)
                          .Select(e => ((int Side, CardSource Source)?)(e.Side, e.Source)).FirstOrDefault();
        if (hollow is { } h)
        {
            mats.Add(CardLegendKeys.SpellHollow);
            var color = Views.StripCanvas.TickLabelBrush(pal, h.Side, CardEvents.SourceKey(h.Source));
            rows.Add(new LegendRow
            {
                Stroke = color, StrokeW = Views.BoardPalette.TrailW, Round = true,
                // 中抜きの意味は「読み方と根拠」の「シークバーの点」で説明しているので注記は付けない
                Text = L.T(CardLegendSpellHollow),
                Key = CardLegendKeys.SpellHollow,
            });
        }

        // ---- ③ 推定になった回だけ、その理由と件数 -------------------------------
        var whyOrder = new List<string>();
        var whyCount = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var e in cards)
        {
            if (e.Certain || e.Level is not { } level) continue;
            var note = ClearRings.CardNote(e.Source == CardSource.Quick,
                                           new CardDrop(e.Source, level, e.Certain));
            if (note is null) continue;
            if (!whyCount.ContainsKey(note)) whyOrder.Add(note);
            whyCount[note] = whyCount.GetValueOrDefault(note) + 1;
        }
        foreach (var t in whyOrder)
        {
            var key = CardLegendKeys.Estimate(t);
            mats.Add(key);
            rows.Add(new LegendRow
            {
                Text = L.T(CardLegendEstimateLabel), Note = L.T("{0}（{1}件）", L.T(t), whyCount[t]),
                Key = key,
            });
        }

        CardLegendRows = rows;
        CardLegendMaterials = mats;
    }

    // 弾源ID（site_id）が0の弾の名前。「由来がない」ではなく「記録していない」という意味。
    // v5以前の被弾窓の弾と、被弾窓の最初のtickから生きていた弾で起きる。検査がこの文字を照合する
    public const string NoOriginRecorded = "由来の記録なし";

    /// <summary>凡例に出す弾の由来の名前。「由来（撃った敵の分類・攻撃名）」の形にする。</summary>
    /// <remarks>
    /// カードの敵はC2かC3か分かればその名前、分からなければ分類名の「C2/C3」にする。
    /// ボスの弾には攻撃名を付ける。攻撃（<c>sub</c>）ごとに色が違うので付けないと同じ名前で色の違う行が並ぶ。
    /// 攻撃名の表にない<c>sub</c>（待機中など）には何も付けない。
    /// </remarks>
    private string OriginLegendText(BulletOriginInfo? o) =>
        OriginLegendText(o?.Origin, o?.EnemyClass, o?.CardLevel,
                         o?.BossSub is null ? null : (int)o.BossSub.Value);

    /// <inheritdoc cref="OriginLegendText(BulletOriginInfo?)"/>
    private string OriginLegendText(string? origin, string? cls, int? level, int? sub)
    {
        var label = BulletOrigin.LabelOf(origin);
        if (label is null) return L.T(NoOriginRecorded);
        label = L.T(label);
        if (cls is null) return label;
        var ja = L.T(BoardLabels.CardLevelJa(level) ?? BoardLabels.EnemyJa(cls));
        var at = BossAttacks.NameOf(_foeChar, sub);
        if (at is not null) ja += L.T(OriginAttackJoin) + at;
        return L.T("{0}（{1}）", label, ja);
    }

    /// <summary>「弾幕 - 相手のキャラ名」のカテゴリに出す弾の由来の名前と説明。名前は撃った敵の分類、説明は攻撃名。</summary>
    /// <remarks>
    /// 敵の弾であることはカテゴリの見出しで分かるので「敵の弾」とは書かない。リリーの弾の行にも使う。
    /// 撃った敵の分類がない由来（Exアタックなど）は由来の名前をそのまま名前にする。
    /// 攻撃名があるのはボスの弾で、ほかの弾の説明は<c>null</c>になる。
    /// </remarks>
    private (string Name, string? Note) OriginUniqueParts(string? origin, string? cls, int? level, int? sub)
    {
        var label = BulletOrigin.LabelOf(origin);
        if (label is null) return (L.T(NoOriginRecorded), null);
        if (cls is null) return (L.T(label), null);
        var ja = L.T(BoardLabels.CardLevelJa(level) ?? BoardLabels.EnemyJa(cls));
        return (ja, BossAttacks.NameOf(_foeChar, sub));
    }

    // =======================================================================
    // 盤面の色の凡例
    //
    // 今のtickではなく被弾窓全体で盤面に出たものを並べる。1度も出なかったものは行を作らない。
    // 1. ScanForLegendが被弾窓全体を数える。重いので被弾窓を開いたときとサイドを変えたときに行う
    // 2. BuildLegendが数えた結果から行を作る。軽いのでテーマや弾の色分けを変えるたびに作り直す
    // 色はViews.BoardPaletteから取り、盤面と同じ色にする。
    // =======================================================================

    // カテゴリの見出し。並ぶ順はBuildLegendで決まる
    public const string LegendCategoryEnemy = "敵";
    // 画面には出ない名前。見出しは「弾幕 - 相手のキャラ名」にする
    public const string LegendCategoryBulletUnique = "弾幕 - 敵固有";
    public const string LegendCategoryBulletCommon = "弾幕 - 共通";
    public const string LegendCategoryPlayer = "自機関連";
    public const string LegendCategoryOther = "その他";
    // 落ちているアイテム。記録していない被弾窓では行が1つもできず、見出しも出ない
    public const string LegendCategoryItem = "アイテム";

    // 「当たり判定なし」の短縮。敵の分類の行に付ける
    public const string LegendNoHit = "判定なし";
    // 当たった敵は分類の色ではなくサイドの色で描くので同じ分類でも行を分ける
    public const string LegendEnemyHitOne = "当たった1体（サイドの色）";
    // 注記が2つあるときの区切り
    public const string LegendNoteJoin = "　";
    // 大きさが1つに決まらない敵の注記。大きさに幅がある分類は妖精だけ
    public const string LegendEnemyRanged = "特定できない敵は外側が点線";
    // 吸霊で活性化した幽霊
    public const string LegendGhostActivated = "幽霊（活性化）";
    public const string LegendFaintBullet = "淡い弾";
    // 由来の記録はあるが、専用の行がない弾（妖精や幽霊の弾、撃った敵の分類が読めない弾など）。
    // 由来の記録がない弾とは色が違うので行を分ける
    public const string LegendBulletOther = "その他";
    public const string LegendBulletOtherNote = "分類不可";
    public const string LegendNoOriginWindow = "由来の記録なし";
    public const string LegendNoShotSlots = "記録なし";
    public const string LegendNotRecorded = "記録なし";
    // キャラ名はカテゴリの見出しに入れるので付けない
    public const string LegendSelf = "自機";
    // この被弾窓に無敵の区間があるときに出す。無敵の理由は「カーソル位置」の欄に出るので行を分けない
    public const string LegendSelfInv = "自機（無敵）";
    // レベルが1つに決まらず、点線で描いた弾消しリング
    public const string LegendRingEst = "推定のリング";
    public const string LegendRingEstNote = "点線（レベルを特定できない）";
    // 致死のレーザーは撃ったもの（由来）ごとに色が違うので「レーザー」という1行ではなく由来ごとに行を作る
    /// <summary>ボスアタックで撃たれた致死のレーザーの行の見出し。攻撃（sub）ごとに1行作る（<see cref="LegendScan.LaserOriginBossSubs"/>）。</summary>
    public const string LegendLaserOriginBossJa = "致死のレーザー（ボスアタック由来）";

    /// <summary>ボスアタックのレーザーの行の注記。攻撃名の表になければsub番号を出す。</summary>
    private string LaserOriginBossNoteJa(int sub)
    {
        var name = BossAttacks.NameOf(_foeChar, sub);
        return name ?? ("sub " + sub.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Exが撃った致死のレーザーの行の見出し。</summary>
    public const string LegendLaserOriginExJa = "致死のレーザー（Ex由来）";
    public const string LegendLaserOriginExNote = "Exの既定色（紫）と同じ";

    /// <summary>何が撃ったか分からない致死のレーザーの行の見出し。</summary>
    public const string LegendLaserOriginUnknownJa = "致死のレーザー（由来不明）";
    // sub番号の意味はキャラごとに違うので（LaserOrigin.Classify）、番号を挙げて「それ以外」とは説明しない
    public const string LegendLaserOriginUnknownNote = "由来の記録がないか、分類できないもの";

    // 当たった弾が確定していれば実線、候補なら点線。違いは見本で示し、名前は同じにする
    public const string LegendTrail = "被弾した弾の軌跡";
    // ゲームの当たり判定のリスト（危険物リスト）から、自機と重なった要素を求めた結果（HitCandidates.HazardListCulprit）。
    // hit_x,yのように「当たったもの」としてゲームが残した値ではないので「確定」とも「候補」とも呼ばない。
    // 左の欄は見出しが長いと値の折り返しが増えるので「リスト」を省いてある
    public const string HazardCulpritJa = "危険物の重なり";

    /// <summary>危険物の重なりの凡例の注記。盤面上のものと対応づいたとき。</summary>
    /// <remarks>長い説明は凡例の注記に書き、左の欄には短い値を出す。左の欄に書くと何行にも折り返すため。</remarks>
    public const string HazardCulpritHow =
        "自機の判定と重なった要素のうち、盤面上のものと対応する要素をサイドの色で強調します。";

    /// <summary>危険物の重なりの凡例の注記。重なりはあるが、盤面上のどれとも対応づかなかったとき。</summary>
    public const string HazardCulpritHowUnmatched =
        "重なった要素はありますが、盤面上のものとは対応づけられませんでした。";

    /// <summary>危険物の重なりの凡例の注記。重なりがなかったとき。危険物リストの記録がない被弾窓も含む。</summary>
    public const string HazardCulpritHowNone = "該当なし";

    /// <summary>危険物の重なりと対応づいた弾・敵・レーザーの本体の色を説明する行の見出し。</summary>
    public const string HazardCulpritBodyJa = "危険物の重なり（本体の色）";

    /// <summary>本体の色の行の注記。種類によって塗り方が違う。</summary>
    private static string HazardCulpritBodyNoteJa(string kind) => kind switch
    {
        "bullet" => L.T("対応する弾の本体をサイドの色で塗りつぶします。"),
        "enemy" => L.T("対応する敵の輪郭をサイドの色にします。"),
        "laser" => L.T("対応するレーザーをサイドの色にします。"),
        _ => "",
    };

    /// <summary>左の欄の「選択方法」に出す短い値。詳しい説明は凡例の注記（<see cref="HazardCulpritHow"/>など）に書く。</summary>
    public const string HazardCulpritHowShort = "対応するものはすべて強調";
    public const string LegendExTrail = "Ex軌跡";
    public const string LegendHitPoint = "被弾の位置（×）";
    public const string LegendHitPointNote = "ゲームの値の1点";
    public const string LegendExArmed = "Ex（判定あり）";
    // 実線のExの行の注記。並びはボスの攻撃・不明・相手のExの順に固定する。
    // 当たったEx1個は被弾した側の色で描くが、行は作らない（LegendSilent）
    public const string LegendExArmedNoteBoss = "実線・ボスの攻撃";
    public const string LegendExArmedNoteUnknown = "実線・ボスの攻撃か不明";
    public const string LegendExArmedNoteFoe = "実線・相手のEx";
    public const string LegendExCross = "Ex（十字）";
    public const string LegendExCrossNote = "判定なし";
    public const string LegendExEffect = "Ex（効果のみ）";
    public const string LegendExEffectNote = "点線・判定なし";
    public const string LegendExEffectNoteBoss = "点線・ボスの攻撃";
    public const string LegendHitBox = "判定";

    public const string CardLegendHeading = "カードアタック（シークバーの点）";
    public const string CardLegendSpellHollow = "中抜きの点";
    public const string CardLegendEstimateLabel = "推定";

    /// <summary>盤面に出ても凡例に行を作らないものの鍵。検査はこの一覧を「行がない」の判定から除く。</summary>
    /// <remarks>今は当たったEx1個。側の色は「どれに当たったか」を示すものでExの分類の色ではないため。</remarks>
    public static readonly string[] LegendSilent = [LegendMaterialKeys.ExArmed("hit")];

    // 敵の分類と攻撃名の区切り
    public const string OriginAttackJoin = "・";

    // 敵の分類の行の並び。文字はBoardPalette.EnemyColorsの鍵と同じ。TH09.Analysisの定数はinternalで参照できないので直接書く
    private static readonly string[] EnemyOrderPriority =
        ["boss", "lily", "ghost", "fairy", "c2c3", "other"];

    /// <summary>座標リングの列を配列で返す。列がなければ<c>null</c>。</summary>
    /// <remarks>凡例はすべての枠をすべてのtickで調べる。<see cref="Window.Raw"/>は呼ぶたびに列を名前で探すので、ここで使うと被弾窓を開くのが遅くなる。</remarks>
    private static uint[]? ColumnOf(Window w, string name) => w.Cols.Has(name) ? w.Cols[name] : null;

    /// <summary><paramref name="slots"/>のどれかが使用中のtickを<c>true</c>にする。何もいないtickを飛ばして数えるのを速くするために使う。</summary>
    /// <remarks>消滅の演出中も使用中に含める。演出中のものを除くかどうかは種類ごとに<c>TH09.Analysis</c>が決めるため。</remarks>
    private static bool[] AliveTicks(Window w, int n, IReadOnlyList<int> slots)
    {
        var got = new bool[n];
        foreach (var slot in slots)
        {
            var st = ColumnOf(w, CoordRing.ColState(slot));
            if (st is null) continue;
            int lim = Math.Min(n, st.Length);
            for (int i = 0; i < lim; i++)
                if (!got[i] && CoordRing.SlotIsAlive(slot, st[i])) got[i] = true;
        }
        return got;
    }

    /// <summary>この被弾窓の盤面に何が出たかを、すべてのtickで数える。</summary>
    /// <remarks>
    /// 弾と敵は盤面（<see cref="Views.BoardCanvas"/>）と同じく使用中で消滅の演出中でないものを数える。条件がずれると盤面にないものの説明が凡例に並ぶ。
    /// 結果に色と名前は入れない。テーマや弾の色分けを変えても数え直さずに済む。
    /// </remarks>
    private LegendScan ScanForLegend()
    {
        var scan = new LegendScan();
        var w = _window;
        if (w is null) return scan;
        int n = w.TickCount;
        var slots = w.SlotsOf(Side);

        // ---- 弾（見た目と由来） ----
        // 由来は弾が出現したtickで決め、消えるまで変えない（盤面の色と同じ決め方）。並びは盤面に出た順
        var firstAt = new Dictionary<(string?, string?, int?, int?), (int Tick, int Slot)>();
        foreach (var slot in slots["bullet"])
        {
            var st = ColumnOf(w, CoordRing.ColState(slot));
            // 座標の列がない枠は盤面に描かれない
            var xs = ColumnOf(w, CoordRing.ColX(slot));
            if (st is null || xs is null) continue;
            var kd = ColumnOf(w, CoordRing.ColKind(slot));
            // 占有区間は弾が1度でも盤面に出た枠について求める。弾の枠は片サイドに537あり、すべて求めると被弾窓を開くのが遅くなる
            IReadOnlyList<(int Start, int End)>? segs = null;
            int segIdx = 0, lim = Math.Min(Math.Min(n, st.Length), xs.Length);
            int headAt = -1;
            bool headDone = false;
            (string?, string?, int?, int?) headKey = default;
            for (int i = 0; i < lim; i++)
            {
                uint s = st[i];
                if (!CoordRing.SlotIsAlive(slot, s) || CoordRing.SlotIsVanishing(slot, s)) continue;
                uint kind = kd is not null && i < kd.Length ? kd[i] : 0u;
                int sprite = (int)(kind & 0xFFFF);
                if (!scan.SpriteHalf.ContainsKey(sprite)) scan.SpriteHalf[sprite] = BulletHalf(kind);
                // この弾の占有区間の最初のtick。区間が見つからなければ今のtickにする
                segs ??= SlotSegments.Of(w, slot);
                while (segIdx < segs.Count && segs[segIdx].End < i) segIdx++;
                bool inSeg = segIdx < segs.Count && segs[segIdx].Start <= i;
                int head = inSeg ? segs[segIdx].Start : i;
                if (head != headAt)
                {
                    headAt = head;
                    headDone = false;
                    // AtBirthは呼ぶたびに区間を探し直すので見つけた区間を渡せるAtBirthCoreを使う。
                    // AtBirthCoreは被弾窓の最初のtickからいた弾の分類を消す（撃った敵が分からないため）。
                    // 区間が見つからないときはnullを渡す。iを渡すとi == 0の弾がすべて最初のtickからいた弾として扱われる
                    var o = BulletOrigin.AtBirthCore(BulletOrigin.At(w, slot, head),
                                                     inSeg ? segs[segIdx].Start : null);
                    headKey = (o?.Origin, o?.EnemyClass, o?.CardLevel,
                               o?.BossSub is null ? null : (int?)(int)o.BossSub.Value);
                }
                // 要るのは盤面に最初に出たtickなので区間ごとに1回記録すれば足りる
                if (headDone) continue;
                headDone = true;
                if (!firstAt.TryGetValue(headKey, out var got)
                    || i < got.Tick || (i == got.Tick && slot < got.Slot))
                    firstAt[headKey] = (i, slot);
            }
        }
        foreach (var sp in scan.SpriteHalf.Keys.OrderBy(x => x)) scan.Sprites.Add(sp);
        var ordered = firstAt.OrderBy(kv => kv.Value.Tick).ThenBy(kv => kv.Value.Slot)
                             .Select(kv => kv.Key).ToList();
        // 「由来の記録なし」は先頭に固定する。出た順にすると被弾窓によって位置が変わる
        (string?, string?, int?, int?) noOrigin = (null, null, null, null);
        if (ordered.Remove(noOrigin)) scan.Origins.Add(noOrigin);
        scan.Origins.AddRange(ordered);

        // ---- 敵（分類と描き方） ----
        // 同じ (分類, kind, flags)の大きさは1度だけ求める
        var cf = new uint?[n];
        for (int i = 0; i < n; i++) cf[i] = w.CoordFlags(i);
        var boxCache = new Dictionary<(string, uint, uint?), EnemyHitbox?>();
        var seenCls = new HashSet<string>(StringComparer.Ordinal);
        // 当たった敵は分類の色ではなくサイドの色で描かれるので分けて数える
        var foeHit = HitEnemy;
        foreach (var slot in slots["enemy"])
        {
            var st = ColumnOf(w, CoordRing.ColState(slot));
            var xs = ColumnOf(w, CoordRing.ColX(slot));
            if (st is null || xs is null) continue;
            var kd = ColumnOf(w, CoordRing.ColKind(slot));
            int lim = Math.Min(Math.Min(n, st.Length), xs.Length);
            for (int i = 0; i < lim; i++)
            {
                uint s = st[i];
                if (!CoordRing.SlotIsAlive(slot, s) || CoordRing.SlotIsVanishing(slot, s)) continue;
                uint kind = kd is not null && i < kd.Length ? kd[i] : 0u;
                var cls = CoordRing.EnemyClass(kind);
                seenCls.Add(cls);
                if (foeHit is { } hf && slot == hf.Slot
                    && (hf.Span is not { } sp2 || (i >= sp2.Start && i <= sp2.End)))
                    scan.EnemyHit.Add(cls);
                else scan.EnemyPlain.Add(cls);
                // 当たった1体はサイドの色で描かれるので活性化していても数えない
                if (cls == "ghost" && CoordRing.EnemyGhostActivated(kind)
                    && !(foeHit is { } gf && slot == gf.Slot
                         && (gf.Span is not { } sp3 || (i >= sp3.Start && i <= sp3.End))))
                    scan.GhostActivated = true;
                var key = (cls, kind, cf[i]);
                if (!boxCache.TryGetValue(key, out var box))
                {
                    box = EnemySize.Of(cls, EnemySize.KindIndex(kind, cf[i]), EnemySize.FairyLead(kind));
                    boxCache[key] = box;
                }
                // 大きさが分からない敵の描き方は「読み方と根拠」で説明しているので数えない
                if (box is not null && !box.None && box.Ranged) scan.EnemyRanged = true;
            }
        }
        foreach (var cls in EnemyOrderPriority.Where(seenCls.Contains)) scan.EnemyClasses.Add(cls);

        // ---- 致死のレーザーの由来 ----
        // 盤面では撃ったもの（由来）ごとに色が違うので出た由来を調べる。
        // ボスアタックの色は攻撃（sub）ごとに違うのでsubを集める。Exと不明は1色なので出たかどうかで足りる。
        // 当たったレーザーは盤面ではサイドの色になるが、区別せずに由来で数える
        {
            var laserOriginBossSubs = new SortedSet<int>();
            bool laserOriginEx = false, laserOriginUnknown = false;
            foreach (var slot in slots["laser"])
            {
                var st = ColumnOf(w, CoordRing.ColState(slot));
                if (st is null) continue;
                int lim = Math.Min(n, st.Length);
                for (int i = 0; i < lim; i++)
                {
                    uint s = st[i];
                    if (!CoordRing.SlotIsAlive(slot, s)) continue;
                    // 予告線（当たり判定がない）は由来で塗り分けない
                    if (!w.LaserOf(slot, i).Lethal) continue;
                    var origin = LaserOrigin.Parts(s);
                    // 由来のsub番号の意味は相手のキャラで変わる。魔理沙はボスが生んだ子の敵が撃ち（BossChild）、映姫はボス自身が撃つ（BossDirect）。
                    // 表にない組み合わせはUnknownになる
                    var kind = LaserOrigin.Classify(_foeChar ?? 0, origin.Sub);
                    if (kind is LaserOriginKind.BossChild or LaserOriginKind.BossDirect)
                    {
                        // 魔理沙は撃った子の敵が出現したtickの攻撃subを使う。レーザーが出たtickの値はsub 1・2になることがある。
                        // 子が撃つまでに時間がかかり、その間にボスが次の攻撃へ移るためと考えられる（sub 1・2がレーザーを撃たないことも含めて利用者の観察による。ゲームのデータでは未確認）。
                        // 映姫は子がいないので由来のsubをそのまま使う
                        if (LaserOrigin.AttackSub(w, Side, slot, _foeChar ?? 0, origin, i) is int asub)
                            laserOriginBossSubs.Add(asub);
                        else laserOriginUnknown = true;   // 攻撃のsubが読めないものは不明の行に入れる
                    }
                    else if (kind == LaserOriginKind.ExChild) laserOriginEx = true;
                    else laserOriginUnknown = true;
                }
            }
            scan.LaserOriginBossSubs = [.. laserOriginBossSubs];
            scan.LaserOriginEx = laserOriginEx;
            scan.LaserOriginUnknown = laserOriginUnknown;
        }

        // ---- 自機ショット / 弾消しリング / 撃破の爆風 / Ex ----
        // キャラはラウンド中に変わらないので被弾の直前のtickで1度読む
        int j = Math.Max(0, Math.Min(Math.Max(0, n - 1), HitIndex - 1));
        int? shotChar = MainAt("p" + Side + "_character", j) is double sc ? (int)sc : null;
        // ショットは128枠、Exは256枠あり、At()は何もいないtickでもすべての枠を調べる。先に何かいるtickを求めておき、ほかのtickでは呼ばない
        var shotAlive = AliveTicks(w, n, PlayerShots.SlotsOf(w, Side));
        var exAlive = AliveTicks(w, n, ExItems.Slots(w));
        // リングや爆風が1つも作られていなければtickごとに調べない。
        // 作られていても被弾窓の中に見えるとは限らないので出たかどうかはtickごとに調べる
        bool anyRing = ClearRings.Origins(w, Side).Count > 0;
        bool anyBlast = EnemyBlasts.Origins(w, Side).Count > 0;
        for (int i = 0; i < n; i++)
        {
            foreach (var sh in shotAlive[i] ? PlayerShots.At(w, i, Side) : [])
            {
                // 判定の大きさが読めないショットは盤面にも描かれない
                if (sh.Box is not { } box) continue;
                int key = ShotKeyOf(PlayerShots.IsC1(shotChar, sh.Parts.Entry));
                // 端数の違いで「範囲」の表示にならないように小数2桁に丸める
                double hw = Math.Round(box.HalfW, 2), hh = Math.Round(box.HalfH, 2);
                if (!scan.Shots.TryGetValue(key, out var v)) scan.Shots[key] = (hw, hw, hh, hh);
                else
                    scan.Shots[key] = (Math.Min(v.LoW, hw), Math.Max(v.HiW, hw),
                                       Math.Min(v.LoH, hh), Math.Max(v.HiH, hh));
            }
            foreach (var r in anyRing ? ClearRings.At(w, i, Side) : [])
            {
                scan.RingKinds.Add(r.Kind);
                // 確定していないリングは盤面に点線で描かれる
                if (!r.Certain) scan.RingEst = true;
            }
            if (anyBlast && !scan.Blast && EnemyBlasts.At(w, i, Side).Count > 0) scan.Blast = true;
            // アイテムを記録していないtickではnullになる
            if (FallingItems.At(w, i, Side) is { } fallen)
                foreach (var f in fallen) scan.ItemKinds.Add(f.Kind);
            foreach (var ex in exAlive[i] ? ExItems.At(w, i, Side) : [])
            {
                // 形があるかと、効果だけのExかで分ける。盤面の描き方を変えたらこの条件も変える
                var effect = ExItems.ColorOf(ex.Name);
                bool shaped = ex.Shape?.Circles is { Count: > 0 } || ex.Shape?.Rect is not null;
                if (!shaped)
                {
                    scan.ExCross = true;
                }
                else if (effect is not null)
                {
                    // 盤面では効果だけのEx（毒霧・弾幕裁判）を点線と淡い塗りで描く。色の決め方は判定のあるExと同じ。十字で描くExとは見た目が違うので凡例の行を分ける
                    if (ex.FromBoss == true) scan.ExEffectBoss = true;
                    else scan.ExEffect = true;
                }
                else
                {
                    // ミスティアのC2 / C3の設置物（type 7/8/9）。FromBossは常にfalseなので先に調べないと相手のExに数えてしまう
                    int? cardLevel = ExItems.CardLevelOf(ex.ExType);
                    if (cardLevel == 2) scan.ExArmedCard2 = true;
                    else if (cardLevel == 3) scan.ExArmedCard3 = true;
                    // FromBoss: true = ボスの攻撃、null = 不明、false = 相手のEx
                    else if (ex.FromBoss == true) scan.ExArmedBoss = true;
                    else if (ex.FromBoss is null) scan.ExArmedUnknown = true;
                    else scan.ExArmedFoe = true;
                }
            }
        }

        // ---- 吸霊範囲 ----
        // 画面に出す名前ごとにまとめる。向きが分からないときは名前が変わるので別の行になる
        var track = SpiritField.Track(w, Side);
        if (track is not null)
        {
            var byName = new Dictionary<string, (int Ticks, int Angles, bool Certain, string ShapeKey)>(StringComparer.Ordinal);
            var order = new List<string>();
            for (int i = 0; i < n; i++)
            {
                // trackには被弾窓より前のtickも入っているのでExtIndexで添字を変換する
                int k = w.ExtIndex(i);
                var t = (uint)k < (uint)track.Length ? track[k] : null;
                if (t is null) continue;
                // 向きのない形では候補が空になる。「向きが分からない」という意味ではない
                int ang = Math.Max(1, t.Angles.Count);
                if (!byName.TryGetValue(t.Label, out var got))
                {
                    order.Add(t.Label);
                    byName[t.Label] = (1, ang, t.AngleKnown, t.Shape.Name);
                }
                else byName[t.Label] = (got.Ticks + 1, Math.Max(got.Angles, ang), got.Certain, got.ShapeKey);
            }
            // 向きが分かったほうを先に並べる
            foreach (var k in order.OrderByDescending(k => byName[k].Certain ? 1 : 0))
                scan.Spirit.Add((k, byName[k].Ticks, byName[k].Angles, byName[k].Certain, byName[k].ShapeKey));
        }

        // ---- ほかのメソッドが求めた結果のコピー ----
        var hitSet = _hitSet;
        scan.TrailKind = hitSet?.ResolvedSlot is not null ? "fixed"
                        : (hitSet is not null && hitSet.Slots.Count > 0) ? "cand" : null;
        scan.HitPointPresent = HitPoint is not null;
        scan.ExTrailCount = ExTrails.Count;
        scan.HazardCulpritWanted = HazardCulpritWanted;
        scan.HazardCulpritPresent = HazardCulprit is not null;
        scan.HazardCulpritMatched = HazardAnyMatched(HazardCulprit);
        // 本体の色が変わる種類。並びは弾・敵・レーザーに固定する。
        // Exを含めないのは当たったExと同じ描き方になり、この行で説明するものではないため
        var bodyKinds = new List<string>();
        if (HazardCulprit is { } hcBody)
        {
            bool hasBullet = false, hasEnemy = false, hasLaser = false;
            foreach (var o in hcBody.All)
            {
                switch (o.Match?.Kind)
                {
                    case HitCandidates.HazardMatchKind.Bullet: hasBullet = true; break;
                    case HitCandidates.HazardMatchKind.Enemy: hasEnemy = true; break;
                    case HitCandidates.HazardMatchKind.Laser: hasLaser = true; break;
                }
            }
            if (hasBullet) bodyKinds.Add("bullet");
            if (hasEnemy) bodyKinds.Add("enemy");
            if (hasLaser) bodyKinds.Add("laser");
        }
        scan.HazardCulpritBodyKinds = bodyKinds;
        scan.FoeChar = _foeChar;
        // 当たったExが1個に決まったか。決まっていれば盤面にサイドの色のExが出る
        scan.ExArmedHit = hitSet is not null && hitSet.ResolvedSlot is not null
            && (hitSet.Type == HitTypeKind.ExCircle || (hitSet.Type == HitTypeKind.Contact && hitSet.HowFromEx));

        // ---- 数えたものの一覧（検査が凡例の行のKeyと照合する） ----
        var mats = scan.Materials;
        foreach (var cls in scan.EnemyClasses)
        {
            if (scan.EnemyPlain.Contains(cls)) mats.Add(LegendMaterialKeys.Enemy(cls, false));
            if (scan.EnemyHit.Contains(cls)) mats.Add(LegendMaterialKeys.Enemy(cls, true));
        }
        if (scan.EnemyRanged) mats.Add(LegendMaterialKeys.EnemyRanged);
        if (scan.GhostActivated) mats.Add(LegendMaterialKeys.EnemyGhostActivated);
        foreach (var sp in scan.Sprites)
        {
            var half = scan.SpriteHalf[sp];
            mats.Add(LegendMaterialKeys.Sprite(sp, half.W, half.H));
        }
        foreach (var o in scan.Origins)
        {
            mats.Add(o.Origin is null && o.Cls is null && o.Level is null && o.Sub is null
                ? LegendMaterialKeys.OriginNoRecorded
                : LegendMaterialKeys.Origin(o.Origin, o.Cls, o.Level, o.Sub,
                                            BulletOrigin.Tier(o.Origin, o.Cls) ?? "-"));
        }
        if (scan.ExArmedCard2) mats.Add(LegendMaterialKeys.ExArmed("card2"));
        if (scan.ExArmedCard3) mats.Add(LegendMaterialKeys.ExArmed("card3"));
        if (scan.ExArmedBoss) mats.Add(LegendMaterialKeys.ExArmed("boss"));
        if (scan.ExArmedUnknown) mats.Add(LegendMaterialKeys.ExArmed("unknown"));
        if (scan.ExArmedFoe) mats.Add(LegendMaterialKeys.ExArmed("foe"));
        if (scan.ExArmedHit) mats.Add(LegendMaterialKeys.ExArmed("hit"));
        if (scan.ExEffectBoss) mats.Add(LegendMaterialKeys.ExEffect("boss"));
        if (scan.ExEffect) mats.Add(LegendMaterialKeys.ExEffect("ex"));
        if (scan.ExCross) mats.Add(LegendMaterialKeys.ExCross);
        foreach (var sub in scan.LaserOriginBossSubs) mats.Add(LegendMaterialKeys.LaserOrigin("boss", sub));
        if (scan.LaserOriginEx) mats.Add(LegendMaterialKeys.LaserOrigin("ex", null));
        if (scan.LaserOriginUnknown) mats.Add(LegendMaterialKeys.LaserOrigin("unknown", null));
        foreach (var (key, v) in scan.Shots)
            mats.Add(LegendMaterialKeys.Shot(key, v.LoW, v.HiW, v.LoH, v.HiH));
        mats.Add(LegendMaterialKeys.Self(SelfSide(Math.Max(0, Math.Min(n - 1, HitIndex - 1)))));
        if (InvSpanCount > 0) mats.Add(LegendMaterialKeys.InvSpans);
        foreach (var (_, _, _, certain, shapeKey) in scan.Spirit)
            mats.Add(LegendMaterialKeys.Spirit(shapeKey, certain));
        foreach (var kind in scan.RingKinds) mats.Add(LegendMaterialKeys.Ring(kind));
        if (scan.RingEst) mats.Add(LegendMaterialKeys.RingEst);
        if (scan.Blast) mats.Add(LegendMaterialKeys.Blast);
        foreach (var kind in scan.ItemKinds) mats.Add(LegendMaterialKeys.Item(kind));
        if (scan.TrailKind is not null) mats.Add(LegendMaterialKeys.Trail(scan.TrailKind));
        if (scan.HitPointPresent && scan.TrailKind is null) mats.Add(LegendMaterialKeys.HitPoint);
        if (scan.ExTrailCount > 0) mats.Add(LegendMaterialKeys.ExTrail(scan.ExTrailCount));
        if (scan.HazardCulpritWanted)
            mats.Add(LegendMaterialKeys.HazardCulprit(scan.HazardCulpritPresent, scan.HazardCulpritMatched));
        foreach (var hcbk in scan.HazardCulpritBodyKinds) mats.Add(LegendMaterialKeys.HazardCulpritBody(hcbk));
        if (!BulletOrigin.HasRecorded(w)) mats.Add(LegendMaterialKeys.NotRecorded("origin"));
        if (!PlayerShots.HasShotSlots(w)) mats.Add(LegendMaterialKeys.NotRecorded("shot"));
        if (!SpiritField.HasWords(w) && scan.Spirit.Count == 0) mats.Add(LegendMaterialKeys.NotRecorded("spirit"));
        if (!EnemyBlasts.HasKindIndex(w) && !scan.Blast) mats.Add(LegendMaterialKeys.NotRecorded("blast"));

        return scan;
    }

    // 魔理沙と映姫のキャラ番号。ボスの攻撃のExの行をどこに出すかの判定に使う
    internal const int CharMarisa = LaserOrigin.CharMarisa, CharEiki = LaserOrigin.CharEiki;

    /// <summary>数えた結果（<see cref="LegendScan"/>）から盤面の色の凡例を作る。</summary>
    private void BuildLegend()
    {
        var rows = new List<LegendRow>();
        var scan = _legendScan;
        var w = _window;
        if (scan is not null && w is not null)
        {
            var pal = Views.BoardPalette.Of(Theme);
            var side = pal.Side(Side);
            int i = Math.Max(0, Math.Min(Math.Max(0, TickCount - 1), HitIndex - 1));
            int foe = 3 - Side;
            string charMe = CharacterAt(Side, i);
            string charFoe = CharacterAt(foe, i);

            // カテゴリの見出しと行を足す。行が1つもなければ見出しも出さない
            void AddCategory(string name, Action body)
            {
                int before = rows.Count;
                body();
                if (rows.Count > before) rows.Insert(before, new LegendRow { Header = true, Text = name });
            }

            // キャラ名はカテゴリの見出しに入れ、行には付けない
            string playerCategory = L.T(LegendCategoryPlayer) + " - " + charMe;
            string bulletUniqueCategory = L.T("弾幕 - {0}", charFoe);

            // ---- 判定のあるExの行 ----
            // 丸い見本は吸霊範囲・弾消しリング・爆風に使うのでExの見本は四角にする
            LegendRow ExArmedRow(bool? fromBoss, string note, string materialKind, int? cardLevel = null)
            {
                var armed = pal.ArmedExColor(Side, isHit: false, fromBoss, cardLevel);
                return new LegendRow
                {
                    Swatch = pal.Fade(armed, Views.BoardPalette.ExArmFillA),
                    Stroke = pal.Fade(armed, Views.BoardPalette.ExArmLineA),
                    StrokeW = Views.BoardPalette.TrailW,
                    Text = L.T(LegendExArmed),
                    Note = note,
                    Key = LegendMaterialKeys.ExArmed(materialKind),
                };
            }
            // ---- 効果だけのExの行。見本は盤面の描き方（BoardCanvas）と同じ色・濃さ・点線にする ----
            LegendRow ExEffectRow(bool fromBoss, string note, string materialKind)
            {
                var color = pal.ArmedExColor(Side, isHit: false, fromBoss, cardLevel: null);
                return new LegendRow
                {
                    Swatch = pal.Fade(color, Views.BoardPalette.ExEffectFillA),
                    Stroke = pal.Fade(color, Views.BoardPalette.ExArmLineA),
                    StrokeW = Views.BoardPalette.TrailW,
                    Dashed = true,
                    Text = L.T(LegendExEffect),
                    Note = note,
                    Key = LegendMaterialKeys.ExEffect(materialKind),
                };
            }
            // ミスティアのC2 / C3の設置物の注記
            string ExArmedNoteCard(int level) =>
                L.T("実線・{0}の設置物", L.T(BoardLabels.CardLevelJa(level) ?? L.T("レベル{0}", level)));
            // ボスの攻撃のExは魔理沙と映姫のときにボスの弾の行のすぐ下へ出す。ほかのキャラはExアタックの行と並べる
            bool bossExToBossBucket = scan.ExArmedBoss && (scan.FoeChar == CharMarisa || scan.FoeChar == CharEiki);

            // ==== ① 敵 =========================================================
            AddCategory(L.T(LegendCategoryEnemy), () =>
            {
                // 当たり判定のない分類は点線と淡い塗りの見本にする。
                // 当たった敵はサイドの色で描かれるので分類の色とサイドの色のうち盤面に出た色の行を作る。
                // 分類の色が盤面にないのに行を作ると探しても見つからない色の説明になる
                foreach (var cls in scan.EnemyClasses)
                {
                    var brush = pal.EnemyBrush(cls);
                    bool none = EnemySize.Half(cls)?.None ?? false;
                    foreach (bool hitOne in new[] { false, true })
                    {
                        if (!(hitOne ? scan.EnemyHit : scan.EnemyPlain).Contains(cls)) continue;
                        var col = hitOne ? side : brush;
                        var note = new List<string>();
                        if (none) note.Add(L.T(LegendNoHit));
                        // 大きさに幅がある分類は妖精だけ
                        if (cls == "fairy" && scan.EnemyRanged) note.Add(L.T(LegendEnemyRanged));
                        if (hitOne) note.Add(L.T(LegendEnemyHitOne));
                        rows.Add(new LegendRow
                        {
                            Swatch = none ? pal.Fade(col, Views.BoardPalette.EnemyNoHitFillA) : null,
                            Stroke = col,
                            Dashed = none,
                            Text = L.T(BoardLabels.EnemyJa(cls)),
                            Note = string.Join(L.T(LegendNoteJoin), note),
                            // 妖精の行は「大きさが1つに決まらない」の鍵も兼ねる
                            Key = LegendMaterialKeys.Enemy(cls, hitOne)
                                + (cls == "fairy" && scan.EnemyRanged
                                   ? "|" + LegendMaterialKeys.EnemyRanged : ""),
                        });
                    }
                    // 活性化した幽霊は盤面で色が違うので「幽霊」の次に行を作る
                    if (cls == "ghost" && scan.GhostActivated)
                        rows.Add(new LegendRow
                        {
                            Stroke = pal.GhostActivatedBrush,
                            Text = L.T(LegendGhostActivated),
                            Key = LegendMaterialKeys.EnemyGhostActivated,
                        });
                }
            });

            // 由来の鍵。由来の記録がない弾には専用の鍵を使う
            string OriginKey((string? Origin, string? Cls, int? Level, int? Sub) o) =>
                o.Origin is null && o.Cls is null && o.Level is null && o.Sub is null
                    ? LegendMaterialKeys.OriginNoRecorded
                    : LegendMaterialKeys.Origin(o.Origin, o.Cls, o.Level, o.Sub,
                                                BulletOrigin.Tier(o.Origin, o.Cls) ?? "-");

            // 由来の1行。名前に「敵の弾」などの由来も入れる
            LegendRow OriginRow((string? Origin, string? Cls, int? Level, int? Sub) o) => new()
            {
                Swatch = pal.OriginBrush(o.Origin, o.Cls, o.Level, o.Sub),
                Text = OriginLegendText(o.Origin, o.Cls, o.Level, o.Sub),
                Key = OriginKey(o),
            };

            // 由来の1行。名前は敵の分類、注記は攻撃名にする
            LegendRow OriginUniqueRow((string? Origin, string? Cls, int? Level, int? Sub) o)
            {
                var (name, note) = OriginUniqueParts(o.Origin, o.Cls, o.Level, o.Sub);
                return new LegendRow
                {
                    Key = OriginKey(o),
                    Swatch = pal.OriginBrush(o.Origin, o.Cls, o.Level, o.Sub),
                    Text = name,
                    Note = note ?? "",
                };
            }

            // ==== ② 弾幕 - 敵固有 ====
            // 弾を種類で色分けしているときは弾の行を作らない。Exとレーザーの色は色分けによらないので行を出す
            AddCategory(bulletUniqueCategory, () =>
            {
                var origins = ColorBy == "origin" ? scan.Origins.ToList() : [];
                // ---- ボスの弾（撃った敵の分類=boss） ----
                foreach (var o in origins.Where(o => BulletOrigin.Tier(o.Origin, o.Cls) == BulletOrigin.TierBoss))
                    rows.Add(OriginUniqueRow(o));
                if (bossExToBossBucket) rows.Add(ExArmedRow(true, L.T(LegendExArmedNoteBoss), "boss"));
                // ---- C2 / C3（撃った敵の分類=c2c3） ----
                // レベルの高い順（C3・C2・不明）
                foreach (var o in origins.Where(o => BulletOrigin.Tier(o.Origin, o.Cls) == BulletOrigin.TierCard)
                                              .OrderByDescending(o => o.Level ?? int.MinValue))
                    rows.Add(OriginUniqueRow(o));
                // C2 / C3の設置物のExはカードの弾の行のすぐ下に出す
                if (scan.ExArmedCard3) rows.Add(ExArmedRow(false, ExArmedNoteCard(3), "card3", cardLevel: 3));
                if (scan.ExArmedCard2) rows.Add(ExArmedRow(false, ExArmedNoteCard(2), "card2", cardLevel: 2));
                // ---- EXアタック（名前） ----
                // 弾の枠に入るEx由来の弾。ほとんど出ない
                foreach (var o in origins.Where(o => BulletOrigin.Tier(o.Origin, o.Cls) == BulletOrigin.TierEx))
                    rows.Add(OriginUniqueRow(o));
                if (scan.ExArmedBoss && !bossExToBossBucket) rows.Add(ExArmedRow(true, L.T(LegendExArmedNoteBoss), "boss"));
                if (scan.ExArmedUnknown) rows.Add(ExArmedRow(null, L.T(LegendExArmedNoteUnknown), "unknown"));
                if (scan.ExArmedFoe) rows.Add(ExArmedRow(false, L.T(LegendExArmedNoteFoe), "foe"));
                // ---- EXアタック（判定無し） ----
                if (scan.ExEffectBoss) rows.Add(ExEffectRow(true, L.T(LegendExEffectNoteBoss), "boss"));
                if (scan.ExEffect) rows.Add(ExEffectRow(false, L.T(LegendExEffectNote), "ex"));
                // 形のないEx（十字で描く）
                if (scan.ExCross)
                    rows.Add(new LegendRow
                    {
                        Stroke = pal.Dead,
                        Dashed = true,
                        Text = L.T(LegendExCross),
                        Note = L.T(LegendExCrossNote),
                        Key = LegendMaterialKeys.ExCross,
                    });
                // ---- レーザーの由来色（ボスアタック／Ex／分からない） ----
                // 色と濃さは当たっていないレーザーと同じ。レーザーは線で描くので見本も線にする。
                // ボスアタックの色は攻撃のsubで決まり、魔理沙（BossChild）と映姫（BossDirect）で変わらないので見本はBossChildで作る
                foreach (var sub in scan.LaserOriginBossSubs)
                {
                    var brush = pal.LaserOriginColor(Side, isHit: false, LaserOriginKind.BossChild, sub, scan.FoeChar ?? 0);
                    rows.Add(new LegendRow
                    {
                        Swatch = pal.Fade(brush, Views.BoardPalette.LaserFoeA),
                        Bar = true,
                        Text = L.T(LegendLaserOriginBossJa),
                        Note = LaserOriginBossNoteJa(sub),
                        Key = LegendMaterialKeys.LaserOrigin("boss", sub),
                    });
                }
                if (scan.LaserOriginEx)
                {
                    var brush = pal.LaserOriginColor(Side, isHit: false, LaserOriginKind.ExChild, null, scan.FoeChar ?? 0);
                    rows.Add(new LegendRow
                    {
                        Swatch = pal.Fade(brush, Views.BoardPalette.LaserFoeA),
                        Bar = true,
                        Text = L.T(LegendLaserOriginExJa),
                        Note = L.T(LegendLaserOriginExNote),
                        Key = LegendMaterialKeys.LaserOrigin("ex", null),
                    });
                }
                if (scan.LaserOriginUnknown)
                {
                    var brush = pal.LaserOriginColor(Side, isHit: false, LaserOriginKind.Unknown, null, scan.FoeChar ?? 0);
                    rows.Add(new LegendRow
                    {
                        Swatch = pal.Fade(brush, Views.BoardPalette.LaserFoeA),
                        Bar = true,
                        Text = L.T(LegendLaserOriginUnknownJa),
                        Note = L.T(LegendLaserOriginUnknownNote),
                        Key = LegendMaterialKeys.LaserOrigin("unknown", null),
                    });
                }
            });

            // ==== ③ 弾幕 - 共通 ================================================
            AddCategory(L.T(LegendCategoryBulletCommon), () =>
            {
                if (ColorBy == "origin")
                {
                    // ---- リリー（撃った敵の分類=lily） ----
                    // リリーの弾は「敵の弾」を付けず、リリーの名前だけにする
                    foreach (var o in scan.Origins.Where(o => BulletOrigin.Tier(o.Origin, o.Cls) == BulletOrigin.TierLily))
                        rows.Add(OriginUniqueRow(o));
                    // ---- 幽霊のペナルティ ---------------------------------------
                    foreach (var o in scan.Origins.Where(o => BulletOrigin.Tier(o.Origin, o.Cls) == BulletOrigin.TierGhostPenalty))
                        rows.Add(OriginRow(o));
                    // ---- おくりもの（白弾ポイントの送出元）----------------------
                    foreach (var o in scan.Origins.Where(o => BulletOrigin.Tier(o.Origin, o.Cls) == BulletOrigin.TierWhiteOrigin))
                        rows.Add(OriginRow(o));
                    // ---- 白弾（今の見た目が白弾。由来の「おくりもの」とは別） ----
                    if (scan.SpriteHalf.TryGetValue(0, out var faintHalf))
                        rows.Add(new LegendRow
                        {
                            Swatch = pal.Erasable(pal.BulletSpriteBrush(0)),
                            Text = L.T(LegendFaintBullet),
                            Key = LegendMaterialKeys.Sprite(0, faintHalf.W, faintHalf.H),
                        });
                    // ---- その他（専用の行がない由来） ----
                    var otherOrigins = scan.Origins.Where(o => BulletOrigin.Tier(o.Origin, o.Cls) == BulletOrigin.TierOther).ToList();
                    if (otherOrigins.Count > 0)
                    {
                        var rep = otherOrigins[0];
                        rows.Add(new LegendRow
                        {
                            Swatch = pal.OriginBrush(rep.Origin, rep.Cls, rep.Level, rep.Sub),
                            Text = L.T(LegendBulletOther),
                            Note = L.T(LegendBulletOtherNote),
                            // まとめた由来の鍵をすべて入れる。1つしか入れないと検査が残りの由来を「行がない」と判定する
                            Key = string.Join("|", otherOrigins.Select(OriginKey)),
                        });
                    }
                    // ---- 由来の記録がない弾 ----
                    // 弾の由来が1つも記録されていない被弾窓（v5以前など）では、記録がないことを書く。
                    // 弾の行も同じ「由来の記録なし」という名前なので、弾の行を出すときは1行にまとめる
                    bool noRecord = !BulletOrigin.HasRecorded(w);
                    if (scan.Origins.Any(o => o.Origin is null))
                    {
                        var row = OriginRow((null, null, null, null));
                        rows.Add(!noRecord ? row : new LegendRow
                        {
                            Swatch = row.Swatch, Text = row.Text,
                            Key = row.Key + "|" + LegendMaterialKeys.NotRecorded("origin"),
                        });
                    }
                    else if (noRecord)
                        rows.Add(new LegendRow
                        {
                            Wide = true, Text = L.T(LegendNoOriginWindow),
                            Key = LegendMaterialKeys.NotRecorded("origin"),
                        });
                }
                else
                {
                    // 種類で色分けしているときは弾の行をすべてこのカテゴリに出す。
                    // 名前が同じでspriteが違う弾（星弾は12と13、小弾は1と3）は色も同じなら1行にまとめて番号を注記に並べる
                    var order = new List<string>();
                    var group = new Dictionary<string, (string Name, int? Owner, List<int> Sp, (double W, double H) Half)>(StringComparer.Ordinal);
                    foreach (var sp in scan.Sprites)
                    {
                        var parts = BulletOrigin.SpriteParts(sp);
                        // 表にないspriteは番号を名前にする
                        string name = parts.Name ?? ("sprite " + sp.ToString(CultureInfo.InvariantCulture));
                        // 実際の色ではなく色の決め方でまとめる。テーマを変えてもまとめ方が変わらない
                        string key = name + "|" + (parts.Name is null ? "unknown"
                            : sp == 0 ? "white"
                            : parts.Shared ? "shared"
                            : "char" + parts.Owner!.Value.ToString(CultureInfo.InvariantCulture));
                        if (!group.TryGetValue(key, out var got))
                        {
                            order.Add(key);
                            group[key] = (name, parts.Owner, [sp], scan.SpriteHalf[sp]);
                        }
                        else got.Sp.Add(sp);
                    }
                    foreach (var key in order)
                    {
                        var g = group[key];
                        int lead = g.Sp[0];
                        rows.Add(new LegendRow
                        {
                            Swatch = lead == 0 ? pal.Erasable(pal.BulletSpriteBrush(lead))
                                               : pal.BulletSpriteBrush(lead),
                            // キャラ専用の弾には持ち主の名前を付ける
                            Text = g.Owner is null ? g.Name
                                : L.T("{0}（{1}）", g.Name, Data.ReplayLabels.Character(g.Owner.Value)),
                            // 半サイズの2倍が一辺
                            Note = L.T("判定{0}x{1} / sprite {2}",
                                       Num(Math.Round(g.Half.W, 2) * 2), Num(Math.Round(g.Half.H, 2) * 2),
                                       string.Join(L.T("・"), g.Sp.Select(
                                           x => x.ToString(CultureInfo.InvariantCulture)))),
                            // まとめたspriteの鍵をすべて入れる。半サイズはspriteごとに違うことがあるのでそれぞれの値を使う
                            Key = string.Join("|", g.Sp.Select(
                                x => LegendMaterialKeys.Sprite(x, scan.SpriteHalf[x].W, scan.SpriteHalf[x].H))),
                        });
                    }
                }
            });

            // ==== ④ 自機関連 ===================================================
            AddCategory(playerCategory, () =>
            {
                // ---- 自機 ----
                rows.Add(new LegendRow
                {
                    Swatch = side,
                    Text = L.T(LegendSelf),
                    Note = Num(SelfSide(i)),
                    Key = LegendMaterialKeys.Self(SelfSide(i)),
                });

                // ---- 無敵の自機 ----
                // 見本は盤面の無敵の自機と同じ淡い塗りと実線の輪。盤面の描き方を変えたら見本も変える
                if (InvSpanCount > 0)
                    rows.Add(new LegendRow
                    {
                        Swatch = pal.Fade(side, Views.BoardPalette.SelfInvA),
                        Stroke = side,
                        Text = L.T(LegendSelfInv),
                        Key = LegendMaterialKeys.InvSpans,
                    });

                // ---- 自機ショット ----
                // 並びはC1・通常・不明に固定する。出た順にすると被弾窓によって入れ替わる
                foreach (var key in new[] { 1, 0, 2 })
                {
                    if (!scan.Shots.TryGetValue(key, out var v)) continue;
                    rows.Add(new LegendRow
                    {
                        Swatch = pal.Fade(pal.ShotBrush(Side, ShotC1Of(key)),
                                          key == 1 ? Views.BoardPalette.ShotAC1 : Views.BoardPalette.ShotA),
                        Text = L.T(PlayerShots.LegendHeading(ShotC1Of(key))),
                        Note = ShotSizeNote(v),
                        Key = LegendMaterialKeys.Shot(key, v.LoW, v.HiW, v.LoH, v.HiH),
                    });
                }
                // ショットの枠を記録していない被弾窓では「記録なし」と書く。「1発も撃たなかった」と区別するため
                if (!PlayerShots.HasShotSlots(w))
                    rows.Add(new LegendRow
                    {
                        Text = L.T(PlayerShots.LegendJa), Note = L.T(LegendNoShotSlots),
                        Key = LegendMaterialKeys.NotRecorded("shot"),
                    });

                // ---- 吸霊範囲 ----
                // 注記は範囲の形の名前。向きが分からないときは見本を点線にする
                string shapeJa = MainAt("p" + Side + "_character", i) is double scv
                    ? SpiritShapeNames.Ja(SpiritField.Of((int)scv)?.Name) : "";
                foreach (var (label, ticks, angles, certain, shapeKey) in scan.Spirit)
                    rows.Add(new LegendRow
                    {
                        Swatch = pal.Fade(side, Views.BoardPalette.SpiritFillA),
                        Stroke = pal.Fade(side, Views.BoardPalette.SpiritLineA),
                        StrokeW = Views.BoardPalette.SpiritW,
                        Note = L.T(shapeJa),
                        Round = true,
                        Dashed = !certain,
                        Text = L.T(label),
                        Key = LegendMaterialKeys.Spirit(shapeKey, certain),
                    });
                // 吸霊を記録していない被弾窓では「記録なし」と書く。「1度も使わなかった」と区別するため
                if (!SpiritField.HasWords(w) && scan.Spirit.Count == 0)
                    rows.Add(new LegendRow
                    {
                        Text = L.T(SpiritField.FieldJa), Note = L.T(LegendNotRecorded),
                        Key = LegendMaterialKeys.NotRecorded("spirit"),
                    });
            });

            // ==== ⑤ 落ちているアイテム ==========================================
            // 並びは種類の番号順（G / 弾 / EX / 点）。見本は盤面の札と同じ色と文字
            AddCategory(L.T(LegendCategoryItem), () =>
            {
                foreach (var kind in scan.ItemKinds)
                    rows.Add(new LegendRow
                    {
                        Swatch = pal.ItemBrush(kind),
                        Stroke = pal.Frame,
                        StrokeW = Views.BoardPalette.ItemOutlineW,
                        Glyph = FallingItems.KindLabel(kind),
                        GlyphBrush = pal.BoardBg,
                        Text = L.T(FallingItems.KindLabel(kind)),
                        Key = LegendMaterialKeys.Item(kind),
                    });
            });

            // ==== ⑥ その他 =====================================================
            AddCategory(L.T(LegendCategoryOther), () =>
            {
                // ---- 弾消しリング ----
                // 種別ごとに分けても見本が同じ絵になるので1行にまとめる
                if (scan.RingKinds.Count > 0)
                    rows.Add(new LegendRow
                    {
                        Swatch = pal.Fade(side, Views.BoardPalette.ClearRingFillA),
                        Stroke = pal.Fade(side, Views.BoardPalette.ClearRingLineA),
                        StrokeW = Views.BoardPalette.ClearRingW,
                        Round = true,
                        Text = L.T(ClearRings.LegendJa),
                        // まとめた種別の鍵をすべて入れる
                        Key = string.Join("|", scan.RingKinds.OrderBy(k => k, StringComparer.Ordinal)
                                                             .Select(LegendMaterialKeys.Ring)),
                    });

                // ---- 推定のリング ----
                // 点線のリングが盤面に出た被弾窓で行を作る
                if (scan.RingEst)
                    rows.Add(new LegendRow
                    {
                        Stroke = side,
                        StrokeW = Views.BoardPalette.ClearRingW,
                        Round = true,
                        Dashed = true,
                        Text = L.T(LegendRingEst),
                        Note = L.T(LegendRingEstNote),
                        Key = LegendMaterialKeys.RingEst,
                    });

                // ---- 撃破時の爆風 -----------------------------------------------
                if (scan.Blast)
                    rows.Add(new LegendRow
                    {
                        Swatch = pal.Fade(pal.WhiteBullet, Views.BoardPalette.BlastFillA),
                        Stroke = pal.Fade(pal.WhiteBullet, Views.BoardPalette.BlastLineA),
                        StrokeW = Views.BoardPalette.BlastW,
                        Round = true,
                        Text = L.T(EnemyBlasts.Ja),
                        Key = LegendMaterialKeys.Blast,
                    });
                // 敵の種別を記録していない被弾窓では爆風を求められないのでその旨を書く。「1度も出なかった」と区別するため
                else if (!EnemyBlasts.HasKindIndex(w))
                    rows.Add(new LegendRow
                    {
                        Text = L.T(EnemyBlasts.Ja), Note = L.T(EnemyBlasts.NoKindNote),
                        Key = LegendMaterialKeys.NotRecorded("blast"),
                    });

                // ---- 軌跡・候補・被弾の点 ----
                // 当たった弾が確定していれば実線、候補なら点線（盤面と同じ）。両方が出ることはない
                var set = _hitSet;
                if (scan.TrailKind == "fixed")
                    rows.Add(new LegendRow
                    {
                        Swatch = pal.Fade(side, Views.BoardPalette.TrailAFixed),
                        Bar = true,
                        Text = L.T(LegendTrail),
                        Key = LegendMaterialKeys.Trail("fixed"),
                    });
                else if (scan.TrailKind == "cand")
                    rows.Add(new LegendRow
                    {
                        Swatch = pal.Fade(side, (set?.SizeRanged ?? false) ? Views.BoardPalette.TrailAEst
                                                                           : Views.BoardPalette.TrailACand),
                        Bar = true,
                        Dashed = true,
                        Text = L.T(LegendTrail),
                        Key = LegendMaterialKeys.Trail("cand"),
                    });
                // 当たったものの候補が1つもないときに被弾の位置を × で示す（盤面と同じ条件）。
                // 起点のtickのhit_x/yではなくHitPointで判定する。クイックやレーザーなど、位置を示せない場合を除くため
                if (scan.TrailKind is null && scan.HitPointPresent)
                    rows.Add(new LegendRow
                    {
                        // 位置しか分からないので確定より薄い「推定」の濃さにする
                        Stroke = pal.Fade(side, Views.BoardPalette.TrailAEst),
                        Dashed = true,
                        Text = L.T(LegendHitPoint),
                        Note = L.T(LegendHitPointNote),
                        Key = LegendMaterialKeys.HitPoint,
                    });

                // 当たった弾そのものの行は作らない。軌跡の終端なので上の行で分かる

                // ---- Exの軌跡（背景の層） ----
                // 設定の「Ex軌跡」を「なし」にしていても行と本数を出す
                if (scan.ExTrailCount > 0)
                    rows.Add(new LegendRow
                    {
                        Swatch = pal.Fade(side, Views.BoardPalette.TrailACand),
                        Bar = true,
                        Dashed = true,
                        Text = L.T(LegendExTrail),
                        Note = L.T("ほかに{0}本", scan.ExTrailCount),
                        Key = LegendMaterialKeys.ExTrail(scan.ExTrailCount),
                    });

                // ---- 危険物リストの重なり ----
                // 盤面上のものと対応づいたら確定と同じ濃い実線、それ以外は薄い点線（盤面と同じ）。
                // 重なりがなかったときも「該当なし」の行を出す
                if (scan.HazardCulpritWanted)
                {
                    bool strong = scan.HazardCulpritMatched;
                    rows.Add(new LegendRow
                    {
                        Swatch = pal.Fade(side, strong ? Views.BoardPalette.TrailAFixed : Views.BoardPalette.TrailACand),
                        Bar = true,
                        Dashed = !strong,
                        Text = L.T(HazardCulpritJa),
                        Note = !scan.HazardCulpritPresent ? L.T(HazardCulpritHowNone)
                             : strong ? L.T(HazardCulpritHow) : L.T(HazardCulpritHowUnmatched),
                        Key = LegendMaterialKeys.HazardCulprit(scan.HazardCulpritPresent, scan.HazardCulpritMatched),
                    });
                }

                // ---- 危険物リストの重なり（本体の色） ----
                // 対応づいた弾・敵・レーザーは本体の色も変わるので軌跡の行とは別に説明する。
                // 見本はどの種類も塗りつぶしの四角にする。敵は実際には輪郭の色が変わるので注記で補う
                foreach (var bodyKind in scan.HazardCulpritBodyKinds)
                    rows.Add(new LegendRow
                    {
                        Swatch = side,
                        Round = false,
                        Text = L.T(HazardCulpritBodyJa),
                        Note = HazardCulpritBodyNoteJa(bodyKind),
                        Key = LegendMaterialKeys.HazardCulpritBody(bodyKind),
                    });
            });
        }
        LegendRows = rows;
        OnPropertyChanged(nameof(LegendRows));
    }

    /// <summary>凡例に出す数値の文字。判定の大きさが変わって見えないように端数はそのまま出す（小数6桁まで）。</summary>
    private static string Num(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>半サイズの下限と上限から一辺の表示を作る。同じ値なら数字1つ、違えば範囲にする。</summary>
    private static string Range(double lo, double hi) =>
        lo == hi ? Num(lo * 2) : L.T("{0}〜{1}", Num(lo * 2), Num(hi * 2));

    /// <summary>ショットの行の注記（判定の幅と高さ）。</summary>
    private static string ShotSizeNote((double LoW, double HiW, double LoH, double HiH) v)
    {
        bool varies = v.LoW != v.HiW || v.LoH != v.HiH;
        return L.T("判定{0}x{1}", Range(v.LoW, v.HiW), Range(v.LoH, v.HiH))
             + (varies ? L.T("（{0}）", L.T(PlayerShots.SizeRangeJa)) : "");
    }
}
