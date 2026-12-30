using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Analysis;

namespace TH09.Shell.ViewModels;

internal sealed partial class HitWindowViewModel
{
    // ---- 左の列 ----
    // 名前がLiveで終わる一覧を画面に出し、付かない一覧は値として診断の出力に使う。

    /// <summary>「状況」の行。被弾の直前の値で、読めない項目は行を作らない。</summary>
    public IReadOnlyList<KvRow> SituationRows { get; private set; } = [];

    /// <summary>画面に出す「状況」の行。</summary>
    public ObservableCollection<LiveKvRow> SituationRowsLive { get; } = [];

    /// <summary>画面に出す「カーソル位置」の行。</summary>
    public ObservableCollection<LiveKvRow> CursorRowsLive { get; } = [];

    /// <summary>画面に出す「この被弾」の行。</summary>
    public ObservableCollection<LiveKvRow> HitRowsLive { get; } = [];

    /// <summary>画面に出すExの効果の行。</summary>
    public ObservableCollection<LiveKvRow> ExRowsLive { get; } = [];

    /// <summary>画面に出す停止の帯の凡例の行。</summary>
    public ObservableCollection<LiveKvRow> FreezeLegendRowsLive { get; } = [];

    /// <summary>値の一覧を画面の行に反映する。見出しの並びが同じなら行を作り直さずに変わった値を差し替える。</summary>
    private static void Merge(ObservableCollection<LiveKvRow> live, IReadOnlyList<KvRow> want)
    {
        bool same = live.Count == want.Count;
        if (same)
            for (var i = 0; i < want.Count; i++)
                if (!string.Equals(live[i].K, want[i].K, StringComparison.Ordinal)) { same = false; break; }
        if (!same)
        {
            live.Clear();
            foreach (var r in want) live.Add(new LiveKvRow { K = r.K, V = r.V });
            return;
        }
        for (var i = 0; i < want.Count; i++)
            if (!string.Equals(live[i].V, want[i].V, StringComparison.Ordinal))
                live[i].V = want[i].V;
    }

    /// <summary>「カーソル位置」の行。帯グラフの値などを省略せずに出す。</summary>
    public IReadOnlyList<KvRow> CursorRows { get; private set; } = [];

    /// <summary>「この被弾」の行。当たったものと、その確度を出す。</summary>
    public IReadOnlyList<KvRow> HitRows { get; private set; } = [];

    /// <summary>候補がない理由。盤面の下端にも出す。候補があるときや当たったものが決まったときは<c>null</c>。</summary>
    public string? CandidateWhyText { get; private set; }

    /// <summary>Exの効果の行。毒霧の枚数と移動速度の係数を、効果が出ているtickに限って出す。</summary>
    public IReadOnlyList<KvRow> ExRows { get; private set; } = [];

    /// <summary>盤面に出しているサイドの名前（例: <c>2P　咲夜（CPU）</c>）。</summary>
    public string HitSideText { get; private set; } = "";

    /// <summary>相手のサイドの名前。</summary>
    public string HitFoeText { get; private set; } = "";

    /// <summary>盤面に出しているサイドの色。見出しの帯に使う。</summary>
    public IBrush HitSideBrush => Views.BoardPalette.Of(Theme).Side(Side);

    /// <summary>盤面が止まる区間の凡例。この被弾窓に出た種類の名前と本数を並べる。</summary>
    /// <remarks>停止の記録を読めない被弾窓では、読めないことを1行で示す。</remarks>
    public IReadOnlyList<KvRow> FreezeLegendRows { get; private set; } = [];

    /// <summary>シークバーに出すカードアタックの点の凡例。発動がなければ空。</summary>
    public IReadOnlyList<LegendRow> CardLegendRows { get; private set; } = [];

    /// <summary><see cref="CardLegendRows"/>の材料のキーの一覧。<c>--dump-values</c>が<c>cardlegmat</c>として出す。</summary>
    internal IReadOnlyList<string> CardLegendMaterials { get; private set; } = [];


    // Exに当たったかを調べられなかったときの注記。
    public const string ExPathNotChecked = "Exは判定していません";

    // 弾の由来を記録していない被弾窓での表示。1発の由来が分からないときはNoOriginRecordedを使う。
    public const string NoOriginNotRecorded = "記録なし";

    // 毒霧（スウィートポイズン）のExの内部名。
    public const string MedicineMistKey = "medicine_mist";

    // 毒霧1枚ごとに移動速度へ掛かる係数。
    public const double SpeedMultBase = 0.4;

    /// <summary>ラウンドの経過時間（<c>m:ss.hh</c>）。読めなければ「—」。</summary>
    public string TimeText
    {
        get
        {
            var f = MainAt("round_frames", TickIndex);
            return f is null ? NotRecordedMark : TrendTables.Mmss(f.Value / 60.0);
        }
    }

    // 記録がない値の表示。
    public const string NotRecordedMark = "—";

    // 列はあるが、そのtickの値を読めないときの表示。
    public const string MissingMark = "欠測";

    // 値がこれ以上なら3桁区切りで表示し、未満なら小数1桁で表示する。
    public const double StripGroupFrom = 10000;

    /// <summary>「カーソル位置」の値の表示。</summary>
    /// <remarks>列の記録がなければ「—」、そのtickの値を読めなければ「欠測」にする。</remarks>
    public static string StripValueText(StripSeries s, double? v)
    {
        if (s.Note is not null) return NotRecordedMark;
        if (v is null) return L.T(MissingMark);
        double r = Math.Round(v.Value, 2);
        return r >= StripGroupFrom
            ? r.ToString("#,0.###", CultureInfo.InvariantCulture)
            : r.ToString("0.0", CultureInfo.InvariantCulture);
    }

    /// <summary>カーソルを動かしても変わらない行・凡例・軌跡を作る。</summary>
    /// <remarks>被弾窓を開いたとき・サイドが変わったとき・名前が変わったときに呼ぶ。</remarks>
    private void BuildStatic()
    {
        if (_window is null) return;
        // 起点のtickにはもう被弾の結果が入っているので1つ前のtickを読む。
        int i = Math.Max(0, Math.Min(Math.Max(0, TickCount - 1), HitIndex - 1));
        var sit = new List<KvRow>();
        void Add(List<KvRow> to, string k, string word, string fmt = "0.###")
        {
            var v = MainAt(word, i);
            if (v is not null) to.Add(new KvRow(k, v.Value.ToString(fmt, CultureInfo.InvariantCulture)));
        }
        int foe = 3 - Side;
        // ボスを送ったのは相手なのでボスの攻撃名は相手のキャラIDで調べる。
        _foeChar = MainAt("p" + foe + "_character", i) is double fc ? (int)fc : null;
        // 盤面のサイドがCPUのこともあるので「自分」「相手」ではなく1P・2Pで示す。
        string Who(int sd) => sd + "P" + (MainAt("p" + sd + "_control", i) == 1 ? L.T("（CPU）") : "");

        // stage_indexは0始まり
        var st = MainAt("stage_index", i);
        if (st is not null)
            sit.Add(new KvRow(L.T("面"), ((int)st.Value + 1).ToString(CultureInfo.InvariantCulture)));
        sit.Add(new KvRow(L.T("{0}キャラ", Who(Side)), CharacterAt(Side, i)));
        sit.Add(new KvRow(L.T("{0}キャラ", Who(foe)), CharacterAt(foe, i)));
        var rf = MainAt("round_frames", i);
        if (rf is not null) sit.Add(new KvRow(L.T("ラウンド経過"), TrendTables.Mmss(rf.Value / 60.0)));
        // 「減る前 → 減った後」の形で出す。減る前を読めなければ行を作らない。
        var lifeBefore = MainAt("p" + Side + "_life_raw", i);
        if (lifeBefore is not null)
        {
            // 被弾窓の終端で読めないときに最後のtickの値で代用しない
            var lifeAfter = MainAt("p" + Side + "_life_raw", HitIndex + 1);
            // life_rawは表示の2倍の値
            double sc = FieldDisplay.Scale("p" + Side + "_life_raw") ?? 1.0;
            string Scaled(double v) => (v * sc).ToString("0.##", CultureInfo.InvariantCulture);
            sit.Add(new KvRow(L.T("ライフ"), lifeAfter is null ? Scaled(lifeBefore.Value)
                : Scaled(lifeBefore.Value) + " → " + Scaled(lifeAfter.Value)));
        }
        Add(sit, L.T("ゲージ"), "p" + Side + "_gauge", "0");
        // 書式で四捨五入されないように先に小数を切り捨てる
        var sp = MainAt("p" + Side + "_spell_points", i);
        if (sp is not null)
            sit.Add(new KvRow(L.T("スペルポイント"),
                ((long)sp.Value).ToString("#,0", CultureInfo.InvariantCulture)));
        Add(sit, L.T("無敵時間"), "p" + Side + "_invincible_timer", "0.###");
        var bt = MainAt("p" + Side + "_boss_type", i);
        if (bt is not null)
            sit.Add(new KvRow(L.T("ボス"), (int)bt.Value == BoardGeometry.BossTypeBoss ? L.T("いる") : L.T("いない")));
        // CPUのサイドに限り、回避モードとクイックのタイマーを足す。
        foreach (var sd in new[] { Side, foe })
        {
            if (MainAt("p" + sd + "_control", i) != 1) continue;
            var dm = MainAt("p" + sd + "_cpu_dodge_mode", i);
            sit.Add(new KvRow(L.T("{0}回避モード", Who(sd)), L.T(DodgeJa(dm))));
            Add(sit, L.T("{0}クイックTimer", Who(sd)), "p" + sd + "_cpu_quick_timer_cur", "0.###");
        }
        SituationRows = sit;

        BuildHitRows();
        BuildFreezeLegend();
        BuildCardLegend();
        // 走査は時間がかかるので結果がなければ走査し、あれば使い回す。
        // 走査は当たった敵などの色も数えるので当たったものを先に求める。
        ResolveHitEnemy();
        ResolveHitLaser();
        ResolveHitEx();
        ResolveHitTrails();
        ResolveExTrails();
        _legendScan ??= ScanForLegend();
        BuildLegend();
        HitSideText = L.T("{0}P　{1}", Side, SideName(Side, i));
        HitFoeText = L.T("{0}P　{1}", foe, SideName(foe, i));

        Merge(SituationRowsLive, SituationRows);
        Merge(HitRowsLive, HitRows);
        Merge(FreezeLegendRowsLive, FreezeLegendRows);
        OnPropertyChanged(nameof(SituationRows));
        OnPropertyChanged(nameof(HitRows));
        OnPropertyChanged(nameof(FreezeLegendRows));
        OnPropertyChanged(nameof(CardLegendRows));
        OnPropertyChanged(nameof(HitSideText));
        OnPropertyChanged(nameof(HitFoeText));
        OnPropertyChanged(nameof(HitSideBrush));
    }

    private void BuildRows(int i)
    {
        if (_window is null) return;
        BuildExRows(i);

        var cur = new List<KvRow>();
        foreach (var s in Strips)
        {
            cur.Add(new KvRow(L.T(s.Label),
                StripValueText(s, (uint)i < (uint)s.Values.Length ? s.Values[i] : null)));
        }
        var b = CurrentBoard;
        cur.Add(new KvRow(L.T("盤面の弾"), b.Bullets.Count.ToString(CultureInfo.InvariantCulture)));
        cur.Add(new KvRow(L.T("盤面の敵"), b.Enemies.Count.ToString(CultureInfo.InvariantCulture)));
        // レーザーがあるtickに限り「致死の本数 / 全体の本数」で出す。
        int lethal = b.Lasers.Count(l => l.Laser is not null && l.Laser.Value.Lethal);
        cur.Add(new KvRow(L.T("レーザー"), b.Lasers.Count == 0 ? "0"
            : L.T("{0}致死 / {1}", lethal, b.Lasers.Count)));
        // 被弾窓の開始前から出ているリングは、シークバーに対応する点がない。数を分けて出す。
        var rings = ClearRings.At(_window, i, Side);
        int pre = rings.Count(r => r.Pre);
        cur.Add(new KvRow(L.T(ClearRings.LegendJa), rings.Count == 0 ? "0"
            : L.T("{0}個", rings.Count) + (pre > 0 ? L.T("（うち{0}個は{1}）", pre, L.T(ClearRings.PreNote)) : "")));
        cur.Add(new KvRow(L.T("無敵"), InvincibleText(i)));
        CursorRows = cur;

        // 凡例は被弾窓全体から作るのでtickごとには作り直さない。

        Merge(CursorRowsLive, CursorRows);
        Merge(ExRowsLive, ExRows);
        OnPropertyChanged(nameof(CursorRows));
        OnPropertyChanged(nameof(ExRows));
    }

    // ---- 左の列を組む小さな関数 ----

    /// <summary>そのtickのキャラの名前。読めなければ「—」。</summary>
    public string CharacterAt(int side, int i)
    {
        var c = MainAt("p" + side + "_character", i);
        return Data.ReplayLabels.Character(c is null ? null : (int)c.Value);
    }

    /// <summary>CPUの回避モードの名前。読めない値と表にない値は「—」。</summary>
    public static string DodgeJa(double? raw)
    {
        if (raw is null) return DodgeUnknown;
        int v = (int)raw.Value;
        foreach (var (value, text) in DodgeModes) if (value == v) return text;
        return DodgeUnknown;
    }

    // リプレイに記録されたプレイヤー名。なければnull。
    // 名前は本体DBにありLayer 0にはないので呼び出し元から受け取る。
    private string? _nameP1, _nameP2;

    /// <summary>プレイヤー名を設定して、名前を含む行を作り直す。空白だけの名前はないものとして扱う。</summary>
    public void SetReplayNames(string? p1, string? p2)
    {
        var n1 = string.IsNullOrWhiteSpace(p1) ? null : p1;
        var n2 = string.IsNullOrWhiteSpace(p2) ? null : p2;
        if (n1 == _nameP1 && n2 == _nameP2) return;
        _nameP1 = n1;
        _nameP2 = n2;
        Other?.SetReplayNames(n1, n2);
        BuildStatic();
    }

    /// <summary>起点の種類の表示名。表示名のない種類は内部名のまま出す。</summary>
    private static string TriggerText(string trigger) => trigger switch
    {
        "life_raw" => L.T("ライフ減少"),
        TH09.Analysis.Window.TriggerHitKind => L.T("被弾"),
        "quick" => L.T("クイック"),
        _ => trigger,
    };

    /// <summary>起点の種類の一覧の表示。2回以上ある種類は<c>被弾×5</c>のように回数を付ける。</summary>
    private string TriggersText() =>
        string.Join(" / ", Events.GroupBy(e => e.Trigger, StringComparer.Ordinal)
            .Select(g => g.Count() > 1 ? $"{TriggerText(g.Key)}×{g.Count()}" : TriggerText(g.Key)));

    /// <summary>サイドの表示名。<c>キャラ（名前）</c>の形で返す。</summary>
    /// <remarks>
    /// 名前がなければCPU・Player・Player1・Player2のどれかで補う。
    /// 同じキャラどうしの対戦でも見分けられるように括弧は必ず付ける。
    /// </remarks>
    public string SideName(int sd, int i)
    {
        var nm = sd == 1 ? _nameP1 : _nameP2;
        bool cpu = MainAt("p" + sd + "_control", i) == 1;
        bool foeCpu = MainAt("p" + (3 - sd) + "_control", i) == 1;
        var who = nm ?? (cpu ? Data.ReplayLabels.CpuName
                             : foeCpu ? "Player" : "Player" + sd);
        return L.T("{0}（{1}）", CharacterAt(sd, i), who);
    }

    /// <summary>「無敵」の行の値。無敵なら理由を出す。読めなければ「—」。</summary>
    private string InvincibleText(int i)
    {
        if (_window is null || (uint)i >= (uint)_invFlags.Length || _invFlags[i] is null)
            return NotRecordedMark;
        if (!_invFlags[i]!.Value) return L.T("いいえ");
        // やられ中と無敵時間では意味が違うので区間の理由を出す。
        foreach (var s in _invSpans)
            if (i >= s.Index && i < s.Index + s.Frames) return L.T(s.Label);
        return L.T("はい");
    }

    /// <summary>当たったものの枠を調べるtickの位置。後の被弾で特定したときはその被弾の位置。</summary>
    private int AnswerIndex => _hitSet?.OtherHitIndex ?? _hitSet?.SeenAt ?? HitIndex;

    /// <summary>「この被弾」の行を作る。</summary>
    private void BuildHitRows()
    {
        var w = _window;
        CandidateWhyText = null;
        if (w is null) { HitRows = []; return; }
        var rows = new List<KvRow>();
        // このサイドに起点がないとResolve()は相手の起点を選ぶので呼ばずに終える。
        if (!Events.Any(e => e.Side == Side))
        {
            _hitSet = null;
            ResolveHazardCulprit();
            HitRows = [new KvRow(L.T("このサイドの被弾なし"), "")];
            return;
        }
        var set = HitCandidates.Resolve(w, Side, playerSide: SelfSide(HitIndex));
        _hitSet = set;
        ResolveHazardCulprit();
        // 危険物リストの重なりが盤面の物に対応づいていれば「特定できない」という意味の行は出さない。
        // 盤面でその物を強調しているので文が食い違って見える。
        bool hazardResolved = HazardAnyMatched(HazardCulprit);
        rows.Add(new KvRow(L.T("種別"), L.T(HitCandidates.TypeJa(set?.Type) ?? "—")));
        if (set is not null)
        {
            switch (set.Type)
            {
                case HitTypeKind.Bullet when set.ResolvedSlot is int slot:
                    rows.Add(new KvRow(L.T("当たった弾"), L.T("スロット{0}", slot)));
                    rows.Add(new KvRow(L.T("確度"), L.T("ポインタで確定")));
                    // 由来を記録していない被弾窓と、由来が分からない弾を区別する。
                    rows.Add(new KvRow(L.T("由来"), !BulletOrigin.HasRecorded(w)
                        ? L.T(NoOriginNotRecorded)
                        : OriginLegendText(BulletOrigin.AtBirth(w, slot, AnswerIndex))));
                    break;
                case HitTypeKind.Laser:
                    AddLaserRows(rows, w, hazardResolved);
                    break;
                case HitTypeKind.ExCircle when set.ResolvedSlot is int exSlot:
                    AddExResolvedRows(rows, w, exSlot);
                    break;
                case HitTypeKind.Contact when set.ResolvedSlot is int foe:
                    // 体当たりの種別は、Exボックスで特定した場合と敵で特定した場合の両方がある。
                    if (set.HowFromEx)
                    {
                        AddExResolvedRows(rows, w, foe);
                        break;
                    }
                    var id = HitCandidates.EnemyIdentify(w, Side);
                    rows.Add(new KvRow(L.T("当たった敵"), id?.EnemyClass is not { } cls ? L.T("スロット{0}", foe)
                        : L.T("{0}（{1}）", L.T("スロット{0}", foe), L.T(BoardLabels.EnemyJa(cls, id.KindIndex)))));
                    rows.Add(new KvRow(L.T("確度"),
                        L.T("確定 — {0}", L.T(HitCandidates.HowJa(id?.How ?? HitCandidates.HowEnemyHitXy)))));
                    break;
                default:
                    if (!hazardResolved)
                    {
                        rows.Add(new KvRow(L.T("当たったもの"), L.T("ポインタのない種別")));
                        rows.Add(new KvRow(L.T("確度"), L.T("候補のみ")));
                    }
                    break;
            }
            // 候補がなければ代わりに理由を出す。
            if (set.Slots.Count > 0)
            {
                rows.Add(new KvRow(L.T("候補軌跡"), L.T("候補{0}件をすべて表示", set.Slots.Count)));
                // Exと敵で同じキーを使うのでどちらの求め方の文を使うかはHowFromExで選ぶ。
                var how = set.HowFromEx ? HitCandidates.ExHowJa(set.HowKey) : HitCandidates.HowJa(set.HowKey);
                if (how.Length > 0) rows.Add(new KvRow(L.T("候補の求め方"), L.T(how)));
            }
            else if (!hazardResolved)
            {
                // 理由の文が空なら特定できているので行を出さない。
                var why = HitCandidates.WhyJa(set.WhyKey);
                if (why.Length > 0)
                {
                    rows.Add(new KvRow(L.T("候補軌跡"), L.T("なし")));
                    rows.Add(new KvRow(L.T("候補なし理由"), L.T(why)));
                    CandidateWhyText = L.T(why);
                }
            }
            if (!set.ExPathChecked) rows.Add(new KvRow(L.T("注記"), L.T(ExPathNotChecked)));
        }
        rows.Add(new KvRow(L.T("起点"), TriggersText()));

        // ここから後ろはC#にしかない行。検査が行の番号も含めて比べるので末尾に置く。
        if (HazardCulpritWanted)
        {
            rows.Add(new KvRow(L.T(HazardCulpritJa), HazardCulpritText()));
            if (HazardCulprit is not null) rows.Add(new KvRow(L.T("選択方法"), L.T(HazardCulpritHowShort)));
        }
        if (set?.Type == HitTypeKind.Laser) AddLaserOriginRows(rows, w);
        // 選んだ起点ではなく後の被弾で特定したときはどの被弾かを示す。
        if (set?.OtherHitNumber is int no)
            rows.Add(new KvRow(L.T("該当する被弾"), L.T("{0}回目の被弾", no)));
        HitRows = rows;
    }

    /// <summary>「危険物リストの重なり」の行の値。盤面では重なった物を全部強調するので件数で示す。</summary>
    private string HazardCulpritText()
    {
        if (HazardCulprit is not { } hc)
            return L.T("なし");
        int matched = 0;
        foreach (var o in hc.All) if (o.Match is not null) matched++;
        return L.T("重なり{0}件 ／ 対応{1}件", hc.All.Count, matched);
    }

    /// <summary>危険物リストの重なりのうち、1つでも盤面の物に対応づいたか。</summary>
    private static bool HazardAnyMatched(HitCandidates.HazardCulprit? hc)
    {
        if (hc is null) return false;
        foreach (var o in hc.All) if (o.Match is not null) return true;
        return false;
    }

    /// <summary>当たったレーザーの行を足す。確度の文で、ゲームの値による確定と位置関係による推定を区別する。</summary>
    private void AddLaserRows(List<KvRow> rows, Window w, bool hazardResolved)
    {
        var laser = HitCandidates.LaserIdentify(w, Side);
        if (laser is null)
        {
            if (!hazardResolved)
            {
                rows.Add(new KvRow(L.T("当たったレーザー"), L.T("特定不能")));
                rows.Add(new KvRow(L.T("確度"), L.T("候補のみ")));
            }
            return;
        }
        rows.Add(new KvRow(L.T("当たったレーザー"), laser.Slot is int s ? L.T("スロット{0}", s) : L.T("特定不能")));
        rows.Add(new KvRow(L.T("確度"), laser.How switch
        {
            LaserHow.Pivot => L.T("確定（始点が一致。ゲームの値）"),
            LaserHow.PivotAngle => L.T("確定（始点と角度が一致。扇{0}本の中から特定。ゲームの値）", laser.Fan),
            LaserHow.PivotGeometry => laser.Slot is not null
                ? L.T("扇{0}本のうち位置関係から1本に特定（始点は確定）", laser.Fan)
                : L.T("扇{0}本まで絞り込み（1本に特定不能）", laser.Fan),
            _ => L.T("位置関係のみ（始点の記録なし）"),
        }));
        if (laser.Distance is double d)
            rows.Add(new KvRow(L.T("自機との距離"), d.ToString("0.##", CultureInfo.InvariantCulture)));
    }

    /// <summary>当たったレーザーの由来と攻撃名の行を足す。</summary>
    /// <remarks>C#にしかない行なので検査が比べる行より後ろに置く。</remarks>
    private void AddLaserOriginRows(List<KvRow> rows, Window w)
    {
        var laser = HitCandidates.LaserIdentify(w, Side);
        if (laser?.Slot is not int slot) return;
        var state = w.Raw(CoordRing.ColState(slot), AnswerIndex);
        if (state is null) return;
        var origin = LaserOrigin.Parts(state.Value);
        // 弾の行の「由来」と同じ見出しにすると検査が弾の行までC#にしかない行とみなす。
        rows.Add(new KvRow(L.T("レーザー由来"), LaserOriginJa(origin.Sub)));
        // 攻撃名はボスのレーザーに限って出す。
        // ボスの子が撃つレーザーは由来subと攻撃subが別の番号なので攻撃subを調べ直す。
        var kind = LaserOrigin.Classify(_foeChar ?? 0, origin.Sub);
        if (kind is LaserOriginKind.BossChild or LaserOriginKind.BossDirect)
        {
            int? attackSub = LaserOrigin.AttackSub(w, Side, slot, _foeChar ?? 0, origin, AnswerIndex);
            var name = BossAttacks.NameOf(_foeChar, attackSub);
            if (name is not null) rows.Add(new KvRow(L.T("攻撃名"), name));
        }
    }

    /// <summary>レーザーの由来の表示名。</summary>
    /// <remarks>同じ由来subでもキャラによって意味が違うので相手のキャラと組にして分類する。</remarks>
    private string LaserOriginJa(int? sub)
    {
        if (sub is null) return L.T(NoOriginRecorded);
        return LaserOrigin.Classify(_foeChar ?? 0, sub) switch
        {
            LaserOriginKind.ExChild => L.T("Exの子"),
            LaserOriginKind.BossChild => L.T("ボスアタックの子"),
            LaserOriginKind.BossDirect => L.T("ボスアタック（直接）"),
            _ => L.T("その他（sub {0}）", sub),
        };
    }

    /// <summary>当たったExの行を足す。</summary>
    /// <remarks>根拠のキーは敵の求め方と重複するので文は<see cref="HitCandidates.ExHowJa"/>から取る。</remarks>
    private void AddExResolvedRows(List<KvRow> rows, Window w, int slot)
    {
        var ex = HitCandidates.ExIdentify(w, Side);
        var name = ex?.Name is null ? null : (ExItems.NameJa(ex.Name) ?? ex.Name);
        rows.Add(new KvRow(L.T("当たったEx"), name is null ? L.T("スロット{0}", slot)
            : L.T("{0}（{1}）", L.T("スロット{0}", slot), name)));
        rows.Add(new KvRow(L.T("確度"),
            L.T("確定 — {0}", ex is null ? "" : L.T(HitCandidates.ExHowJa(ex.How)))));
    }

    /// <summary>そのtickのExの効果の行を作る。</summary>
    private void BuildExRows(int i)
    {
        var w = _window;
        if (w is null) { ExRows = []; return; }
        var rows = new List<KvRow>();
        int mist = ExItems.At(w, i, Side).Count(x => x.Name == MedicineMistKey);
        if (mist > 0)
            rows.Add(new KvRow(ExItems.NameJa(MedicineMistKey) ?? MedicineMistKey, L.T("{0}枚", mist)));
        // speed_multは1.0なら効果なし、0.0なら値を読めていない。
        var sp = MainAt("p" + Side + "_speed_mult", i);
        if (sp is double v && v > 0 && v < 0.999)
        {
            int n = (int)Math.Round(Math.Log(v) / Math.Log(SpeedMultBase));
            rows.Add(new KvRow(L.T("移動速度"), L.T("×{0}（{1}^{2}）",
                v.ToString("0.000", CultureInfo.InvariantCulture),
                SpeedMultBase.ToString("0.#", CultureInfo.InvariantCulture), n)));
        }
        ExRows = rows;
    }
}
