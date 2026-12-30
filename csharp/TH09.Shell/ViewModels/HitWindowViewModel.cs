using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Analysis;

namespace TH09.Shell.ViewModels;

// 被弾窓の画面のViewModel。
// 残りは同じ名前のLeftColumn（左の列）・HitResolve（当たったもの）・Legend（凡例）・Options（設定）のファイルにある。

/// <summary>被弾窓1つぶんの画面の状態。盤面・帯・左の列・凡例・設定を持つ。</summary>
/// <remarks>
/// 開くときに時間がかかるのは主リングの復号なので復号した<see cref="Window"/>を持ち続けてカーソルの移動に使い回す。
/// 盤面（<see cref="Window.BoardAt"/>）はメモリを多く使うので全tickぶんは持たずに表示するtickのぶんを作る。
/// 読むのはLayer 0で、読み取り専用で開く。
/// </remarks>
internal sealed partial class HitWindowViewModel : ObservableObject
{
    // 盤の範囲。ゲームの座標（盤の中央上が原点）。
    public static double FieldX0 => TH09.Analysis.BoardGeometry.FieldX0;
    public static double FieldX1 => TH09.Analysis.BoardGeometry.FieldX1;
    public static double FieldY0 => TH09.Analysis.BoardGeometry.FieldY0;
    public static double FieldY1 => TH09.Analysis.BoardGeometry.FieldY1;

    // 盤の外側の余白（px）。倍率を変えても同じ幅。
    public const int Pad = 24;

    // 判定サイズが分からない弾に使う一辺。
    public const double DefaultBulletSide = 5.0;

    // 自機の当たり判定の一辺。添字はキャラID。
    public static readonly double[] PlayerSides =
    [
        2.0, 2.3, 2.3, 2.3, 2.3, 2.3, 2.3, 2.3,
        2.2, 2.2, 2.2, 2.2, 2.2, 2.2, 2.3, 2.3,
    ];

    // cpu_dodge_mode（CPUの回避モード）の値の名前。表にない値はDodgeUnknownで表示する。
    public static readonly (int Value, string Text)[] DodgeModes =
    [
        (0, "詰みクイック"),
        (1, "詰み被弾"),
        (3, "棒立ち"),
    ];

    public const string DodgeUnknown = "—";

    private Window? _window;
    private Board? _boardCache;
    private int _boardCacheTick = -1;

    // チャージゲージの毎tickの値。両サイドぶんを持つのでSideが変わっても作り直さない。
    private GaugeTick[] _gauge = [];

    // 無敵の毎tickの判定と区間。被弾窓を開いたときとSideが変わったときに作る。
    private bool?[] _invFlags = [];
    private List<InvincibleSpan> _invSpans = [];

    // 凡例の材料の走査結果。nullなら次のBuildStatic()で走査する。
    private LegendScan? _legendScan;

    // 相手のキャラID。ボスの攻撃名を調べるのに使う。読めなければnull。
    private int? _foeChar;

    // BuildHitRows()が求めた、当たったものの特定の結果。
    private HitCandidateSet? _hitSet;

    /// <summary>sprite番号から弾の判定サイズへの対応。</summary>
    public IReadOnlyDictionary<int, (double W, double H)> BulletSides { get; private set; }
        = BulletSizes.BySprite;

    public Window? Window => _window;

    /// <summary>描き直しの合図。盤面・ゲージ・帯が変化を監視する。</summary>
    /// <remarks>
    /// 被弾窓を替えても開始位置が同じなら<see cref="TickIndex"/>の変更通知が出ない。
    /// 前の絵が残らないように被弾窓・サイド・設定を変えるたびに増やす。
    /// </remarks>
    [ObservableProperty]
    public partial int Revision { get; set; }

    /// <summary>盤面に出すサイド。1 = 1P、2 = 2P。</summary>
    [ObservableProperty]
    public partial int Side { get; set; } = 1;

    [ObservableProperty]
    public partial int TickIndex { get; set; }

    [ObservableProperty]
    public partial int TickCount { get; set; }

    [ObservableProperty]
    public partial bool Playing { get; set; }

    // 再生ボタンの図形は画面側がPlayingを見て描き分ける。

    /// <summary>再生を止めて再生開始点へ戻す。</summary>
    [RelayCommand]
    private void StopPlay()
    {
        Playing = false;
        TickIndex = StartIndex();
    }

    /// <summary>2行目の見出し（マッチと被弾窓の番号）。</summary>
    [ObservableProperty]
    public partial string SubHeading { get; set; } = "";

    [ObservableProperty]
    public partial string Heading { get; set; } = "";

    // ---- 設定。値はHitWindowOptionsの内部の表記 ----

    [ObservableProperty]
    public partial string Theme { get; set; } = HitWindowOptions.Of("theme").Def;

    [ObservableProperty]
    public partial string ColorBy { get; set; } = HitWindowOptions.Of("colorby").Def;

    [ObservableProperty]
    public partial string Emph { get; set; } = HitWindowOptions.Of("emph").Def;

    [ObservableProperty]
    public partial string ExTrail { get; set; } = HitWindowOptions.Of("extrail").Def;
    /// <summary>終端まで再生したら再生開始点へ戻って続けるか（<c>on</c> / <c>off</c>）。</summary>
    [ObservableProperty]
    public partial string Loop { get; set; } =
        HitWindowOptions.Of("loop").Def;

    partial void OnLoopChanged(string value) => AfterOptionChanged();

    [ObservableProperty]
    public partial string StartAt { get; set; } = HitWindowOptions.Of("startat").Def;

    /// <summary>盤面を1サイドぶん出すか両サイドぶん出すか（<c>one</c> / <c>both</c>）。</summary>
    [ObservableProperty]
    public partial string Sides { get; set; } = HitWindowOptions.Of("sides").Def;

    /// <summary>両サイドの盤面を出すか。</summary>
    public bool BothSides => string.Equals(Sides, "both", StringComparison.Ordinal);

    /// <summary>本文を横にスクロールできるか。両サイドのときに限る。</summary>
    /// <remarks>
    /// 盤面の幅は固定なので2枚並べるとウィンドウの下限の幅に収まらない。
    /// 1サイドのときは下限の幅に収まるので止めておく。
    /// </remarks>
    public Avalonia.Controls.Primitives.ScrollBarVisibility HorizontalScroll =>
        BothSides ? Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
                  : Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;

    [ObservableProperty]
    public partial double Zoom { get; set; } =
        double.Parse(HitWindowOptions.Of("zoom").Def, CultureInfo.InvariantCulture);

    [ObservableProperty]
    public partial double Speed { get; set; } =
        double.Parse(HitWindowOptions.Of("speed").Def, CultureInfo.InvariantCulture);

    /// <summary>再生速度の表示。</summary>
    public string SpeedText => Speed.ToString("F2", CultureInfo.InvariantCulture) + "x";

    /// <summary>指定した倍率での盤面の幅（px）。ウィンドウの下限の計算にも使う。</summary>
    public static double BoardWidthAt(double zoom) =>
        Math.Round((FieldX1 - FieldX0) * zoom) + Pad * 2;

    /// <summary>指定した倍率での盤面の高さ（px）。ウィンドウの下限の計算にも使う。</summary>
    public static double BoardHeightAt(double zoom) =>
        Math.Round((FieldY1 - FieldY0) * zoom) + Pad * 2;

    /// <summary>いまの倍率での盤面の幅（px）。</summary>
    public double BoardWidth => BoardWidthAt(Zoom);
    public double BoardHeight => BoardHeightAt(Zoom);

    /// <summary>右の列に出す帯グラフ。</summary>
    public List<StripSeries> Strips { get; } = [];

    /// <summary>被弾窓の起点の一覧。<c>Index</c>は盤面を見る位置。</summary>
    public List<WindowEvent> Events { get; } = [];

    /// <summary>この被弾窓を開くときに選んだ起点の種類（<c>life_raw</c> / <c>hit_kind</c> / <c>quick</c>）。起点がなければ<c>null</c>。</summary>
    public string? PrimaryTrigger { get; private set; }

    /// <summary>選んだ起点が被弾ではない（クイックの）被弾窓か。</summary>
    public bool IsNonHitWindow =>
        PrimaryTrigger is not null
        && Window.NonHitTriggers.Contains(PrimaryTrigger, StringComparer.Ordinal);

    /// <summary>危険物リストのうち自機の当たり判定と重なった要素。求めないときや重なりがないときは<c>null</c>。</summary>
    /// <remarks>
    /// 危険物リストは、ゲームが当たり判定のために作る自機の周りの物の一覧。
    /// ゲームの値で当たったものを1つに特定できた被弾窓では、結果が重複するので求めない。
    /// </remarks>
    public HitCandidates.HazardCulprit? HazardCulprit { get; private set; }

    /// <summary><see cref="HazardCulprit"/>を求めたか。求めて重なりがなかった場合と、求めなかった場合を区別する。</summary>
    public bool HazardCulpritWanted { get; private set; }

    /// <summary>危険物リストの重なりが対応づいたExの枠と、その区間。なければ空。</summary>
    /// <remarks>
    /// 盤面では、当たったEx（<see cref="HitEx"/>）と同じ描き方で強調する。
    /// Ex枠は<see cref="HitTrails"/>に入れられない（<see cref="HitCandidates.Trail"/>が例外を投げる）ので分けて持つ。
    /// </remarks>
    public IReadOnlyList<(int Slot, (int Start, int End)? Span)> HazardCulpritEx { get; private set; } = [];

    /// <summary><see cref="HazardCulpritEx"/>の枠ごとの軌跡。盤面では確定した軌跡と同じ実線で描く。</summary>
    public IReadOnlyList<(int Slot, TrailPoint?[] Points)> HazardCulpritExTrail { get; private set; } = [];

    /// <summary>選んだ起点の位置。<c>H</c>キーの移動先。起点がなければ0。</summary>
    public int HitIndex { get; private set; }

    /// <summary>いまのtickの盤面。tickが変わるまで使い回す。</summary>
    public Board CurrentBoard
    {
        get
        {
            if (_window is null) return new Board();
            if (_boardCache is not null && _boardCacheTick == TickIndex) return _boardCache;
            _boardCache = _window.BoardAt(TickIndex, Side);
            _boardCacheTick = TickIndex;
            return _boardCache;
        }
    }

    // ---- 読み込み -----------------------------------------------------------

    /// <summary>被弾窓を開いて、画面の全部の内容を作る。</summary>
    /// <param name="side">盤面に出すサイド。<c>null</c>なら選んだ起点のサイドにする。</param>
    public void Load(string layer0Path, long sessionId, long windowNo, int? side = null)
    {
        // 保存した設定は最初の1回だけ読む。StartAtが開始位置に関わるので被弾窓を開く前に読む。
        if (!_optionsLoaded) { _optionsLoaded = true; LoadOptions(); }
        // 被弾窓はメモリに読み切り、接続は閉じる。開いたままだと新しい走査がファイルを置き換えられない。
        using var db = new AnalysisDb(layer0Path);
        // 表示用に、ラウンドの開始前と決着後を除いた被弾窓を開く。
        var opened = HitWindowReader.OpenForDisplay(db, sessionId, windowNo)
                     ?? throw new InvalidDataException(
                         $"被弾窓が見つかりません: session={sessionId} window={windowNo}");
        // 主リングがないと盤面を作れない。表示中の被弾窓を変える前に止める。
        if (opened.MainMissing)
            throw new HitWindowIncompleteException(
                $"主リングに被弾窓の範囲がありません: session={sessionId} window={windowNo}");
        _window = opened;

        Events.Clear();
        Events.AddRange(_window.Events());
        // 1つの被弾窓に両サイドの被弾が入ることがあるので指定されたサイドの起点を選ぶ。
        // そのサイドに起点がなければ被弾窓全体から選ばれる。
        var primary = _window.PrimaryEventIndex(side);
        // primaryは起点の番号。盤面の位置はIndexから取る。
        HitIndex = primary is null ? 0 : Events[primary.Value].Index;
        // 決着後を除いたために、指定されたサイドの起点が残っていないことがある。
        // 盤面と見出しが合うように選んだ起点のサイドを使う。
        _loading = true;
        Side = primary is null ? (side ?? 1) : Events[primary.Value].Side;
        _loading = false;
        PrimaryTrigger = primary is null ? null : Events[primary.Value].Trigger;

        TickCount = _window.TickCount;
        _boardCache = null;
        _boardCacheTick = -1;
        _legendScan = null;
        BuildGauge();
        // 「カーソル位置」の行が帯の値を使うのでBuildRowsより先に作る。
        BuildStrips();
        TickIndex = StartIndex();
        BuildStatic();
        BuildRows(TickIndex);
        BuildHeadings(sessionId, windowNo);
        // 両サイド表示で、もう一方のサイドのViewModelを開くときに使う。
        _layer0Path = layer0Path;
        _sessionId = sessionId;
        _windowNo = windowNo;
        Revision++;
        SyncOther();
        // 開始位置が前の被弾窓と同じなら変更通知が出ないので明示的に通知する。
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(EventText));
        RequestFocus();
    }

    /// <summary>画面にキーボードのフォーカスを移すよう求める通知。</summary>
    public event Action? FocusRequested;

    public void RequestFocus() => FocusRequested?.Invoke();

    // ================= 両サイド表示 =================
    // 盤面・凡例・軌跡はどれもSideを基準に作るのでサイドごとにViewModelを1つ持つ。
    // 再生と設定を受け持つほうを「主」、もう一方を「相方」と呼ぶ。

    // 開いている被弾窓の場所。相方を開くときに使う。
    private string? _layer0Path;
    private long _sessionId;
    private long _windowNo;

    // 相方か。相方は自分の相方を作らず、設定を保存せず、TickIndexは主に合わせる。
    private bool _isMirror;

    /// <summary>相方のViewModel。1サイド表示なら<c>null</c>。</summary>
    [ObservableProperty]
    public partial HitWindowViewModel? Other { get; set; }

    /// <summary>画面に並べる盤面。両サイド表示ならどちらが被弾しても左が1P、右が2P。</summary>
    public ObservableCollection<HitWindowViewModel> Panes { get; } = [];

    /// <summary>設定と被弾窓に合わせて、相方を作る・更新する・捨てる。</summary>
    private void SyncOther()
    {
        if (_isMirror) return;
        if (BothSides && _window is not null && _layer0Path is not null)
        {
            var o = Other;
            if (o is null)
            {
                o = new HitWindowViewModel
                {
                    _isMirror = true,
                    _neverSave = true,
                    _optionsLoaded = true,          // 設定は主からコピーする
                };
                o.BulletSides = BulletSides;
                Other = o;
            }
            MirrorOptionsTo(o);
            int want = 3 - Side;
            if (o._sessionId != _sessionId || o._windowNo != _windowNo || o.Side != want)
            {
                o.Load(_layer0Path, _sessionId, _windowNo, side: want);
                o.Side = want;                       // 相手に起点がないとLoadが主と同じサイドを選ぶので戻す
            }
            o.SetReplayNames(_nameP1, _nameP2);
            o.TickIndex = TickIndex;
        }
        else
        {
            Other?.Close();
            Other = null;
        }
        RebuildPanes();
    }

    /// <summary>盤面の並びを作り直す。</summary>
    private void RebuildPanes()
    {
        Panes.Clear();
        if (Other is not { } o)
        {
            IsRightPane = false;
            Panes.Add(this);
        }
        else if (Side == 1) { IsRightPane = false; o.IsRightPane = true; Panes.Add(this); Panes.Add(o); }
        else { IsRightPane = true; o.IsRightPane = false; Panes.Add(o); Panes.Add(this); }
        NotifyPaneLook();
        Other?.NotifyPaneLook();
    }

    /// <summary>盤面の並びやサイドで変わる表示の変更を通知する。</summary>
    private void NotifyPaneLook()
    {
        OnPropertyChanged(nameof(PaneLabel));
        OnPropertyChanged(nameof(PaneName));
        OnPropertyChanged(nameof(InPair));
        OnPropertyChanged(nameof(ShowFoeText));
        OnPropertyChanged(nameof(GaugeOnlySide));
        OnPropertyChanged(nameof(GaugeJa));
        OnPropertyChanged(nameof(PaneMargin));
    }

    /// <summary>相方か。</summary>
    public bool IsMirror => _isMirror;

    /// <summary>両サイド表示で並んでいるか。主でも相方でも同じ値になる。</summary>
    public bool InPair => _isMirror || Other is not null;

    /// <summary>盤面の上に出す、このサイドの説明。</summary>
    /// <remarks>1つの被弾窓に両サイドの被弾が入ることがあるので選んだ起点のサイドかどうかで分ける。</remarks>
    public string PaneLabel => _isMirror ? L.T("もう一方のサイド")
        : IsNonHitWindow ? L.T("クイックを使ったのは") : L.T("被弾したのは");

    /// <summary>相手の名前の行を出すか。両サイド表示なら隣の盤に出るので出さない。</summary>
    public bool ShowFoeText => !InPair;

    /// <summary>このサイドの短い名前（<c>1P</c> / <c>2P</c>）。</summary>
    public string PaneName => Side + "P";

    /// <summary>ゲージの帯に描くサイド。0 = 両サイド。</summary>
    public int GaugeOnlySide => InPair ? Side : 0;

    /// <summary>右側に並ぶ盤か。</summary>
    [ObservableProperty]
    public partial bool IsRightPane { get; set; }

    partial void OnIsRightPaneChanged(bool value) => OnPropertyChanged(nameof(PaneMargin));

    /// <summary>両サイド表示の盤の隙間（ゲームのドット）。ゲームの画面と同じ間隔にする。</summary>
    /// <remarks>
    /// ゲームの画面（640×480）では、盤の中心が1Pはx=160、2Pはx=480にある。
    /// 盤の幅は中心から±136なので1Pは24〜296、2Pは344〜616になり、隙間は48ドット。
    /// </remarks>
    public const double BoardGapDots = 48;

    /// <summary>指定した倍率での盤の間の余白（px）。</summary>
    /// <remarks>
    /// 盤の左右にある<see cref="Pad"/>のぶんを引く。
    /// 倍率が1.0より小さいと引いた値が負になるので0で止め、隙間はゲームの比率より広くなる。
    /// </remarks>
    public static double BoardGapAt(double zoom) =>
        Math.Max(0, Math.Round(BoardGapDots * zoom) - Pad * 2);

    /// <summary>この盤の外側の余白。右側の盤は左に隙間を空ける。</summary>
    public Avalonia.Thickness PaneMargin =>
        IsRightPane ? new Avalonia.Thickness(BoardGapAt(Zoom), 0, 0, 0) : default;

    /// <summary>見た目の設定を相方へコピーする。相方は再生しないので再生に関わる設定はコピーしない。</summary>
    private void MirrorOptionsTo(HitWindowViewModel o)
    {
        o.Theme = Theme;
        o.Zoom = Zoom;
        o.ColorBy = ColorBy;
        o.Emph = Emph;
        o.ExTrail = ExTrail;
    }

    partial void OnSidesChanged(string value)
    {
        OnPropertyChanged(nameof(BothSides));
        OnPropertyChanged(nameof(HorizontalScroll));
        SyncOther();
        AfterOptionChanged();
    }

    /// <summary>弾の判定サイズの表をJSONファイルの内容に差し替える。開発者版の計測用。</summary>
    /// <remarks>ファイルを読めなければ内蔵の表のままにする。</remarks>
    public void LoadBulletSides(string? sizesJsonPath)
    {
        if (string.IsNullOrEmpty(sizesJsonPath) || !File.Exists(sizesJsonPath)) return;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(sizesJsonPath));
            var map = new Dictionary<int, (double, double)>();
            foreach (var p in doc.RootElement.GetProperty("sprites").EnumerateObject())
            {
                map[int.Parse(p.Name, CultureInfo.InvariantCulture)] =
                    (p.Value.GetProperty("w").GetDouble(), p.Value.GetProperty("h").GetDouble());
            }
            BulletSides = map;
        }
        catch (Exception)
        {
            // 内蔵の表のまま続ける
        }
    }

    /// <summary>弾の判定の半サイズ。表にないspriteは<see cref="DefaultBulletSide"/>の半分。</summary>
    public (double HalfW, double HalfH) BulletHalf(uint kind)
    {
        int sprite = (int)(kind & 0xFFFF);
        // サイズはspriteで決まり、色には関係しない
        if (BulletSides.TryGetValue(sprite, out var wh)) return (wh.W * 0.5, wh.H * 0.5);
        return (DefaultBulletSide * 0.5, DefaultBulletSide * 0.5);
    }

    // ---- チャージゲージ --------------------------------------------------------

    /// <summary>ゲージの上限。</summary>
    public double GaugeMax => HitWindowGauge.Max;

    /// <summary>ゲージの目盛りの値と名前。</summary>
    public IReadOnlyList<(double Value, string Text)> GaugeMarks => HitWindowGauge.Marks;

    /// <summary>ゲージの帯の見出し。1サイドぶんを描くときは「上1P / 下2P」のない文にする。</summary>
    public string GaugeJa =>
        GaugeOnlySide == 0 ? L.T(HitWindowGauge.LegendJa) : L.T(HitWindowGauge.LegendOneJa);

    /// <summary>そのtickのゲージ・溜め・レベル。被弾窓の外なら<c>null</c>。</summary>
    public GaugeTick? GaugeAt(int i) =>
        (uint)i < (uint)_gauge.Length ? _gauge[i] : null;

    /// <summary>ゲージの毎tickの値を作る。</summary>
    private void BuildGauge()
    {
        if (_window is null) { _gauge = []; return; }
        int n = _window.TickCount;
        var g = new GaugeTick[n];
        var s = _window.Series("p1_gauge");
        var t = _window.Series("p2_gauge");
        var c1 = _window.Series("p1_charge");
        var c2 = _window.Series("p2_charge");
        var l1 = _window.Series("p1_card_attack_level");
        var l2 = _window.Series("p2_card_attack_level");
        var b1 = _window.Series("p1_boss_card_attack_level");
        var b2 = _window.Series("p2_boss_card_attack_level");
        // 列がない被弾窓では、その値をnullにする
        double? At(double?[]? col, int i) => col is not null && i < col.Length ? col[i] : null;
        for (int i = 0; i < n; i++)
        {
            g[i] = new GaugeTick(At(s, i), At(t, i), At(c1, i), At(c2, i),
                                 At(l1, i), At(l2, i), At(b1, i), At(b2, i));
        }
        _gauge = g;
    }

    // ---- 帯 ------------------------------------------------------------------

    private void BuildStrips()
    {
        Strips.Clear();
        if (_window is null) return;
        foreach (var (key, label, lo, hi, marks) in HitWindowStrips.Spec)
        {
            var name = "p" + Side + "_" + key;
            if (!_window.Main.Has(name))
            {
                // 列がなければ線を引かず、記録がないことを文字で出す
                Strips.Add(new StripSeries
                {
                    Key = key, Label = label, Lo = 0, Hi = 1, Marks = [],
                    Values = new double?[_window.TickCount],
                    Note = L.T("この被弾窓には{0}の記録がありません", L.T(label)),
                });
                continue;
            }
            // Main[name]は表示用に除いた範囲も含む。被弾窓の範囲に合うSeries()を使う。
            var v = _window.Series(name)!;
            double lo2 = lo ?? 0.0;
            double hi2 = hi ?? Math.Max(1.0, v.Where(x => x is not null).Select(x => x!.Value)
                                             .DefaultIfEmpty(0.0).Max());
            Strips.Add(new StripSeries
            {
                Key = key, Label = label, Lo = lo2, Hi = hi2,
                Marks = lo is null ? HitWindowStrips.AutoMarks(lo2, hi2) : marks,
                Values = v,
            });
        }
        Strips.Add(ExCountStrip());
        Strips.Add(InvincibleStrip());
    }

    /// <summary>「無敵」の帯を作る。1 = 被弾しない、0 = 被弾する、<c>null</c> = 読めない。</summary>
    /// <remarks>「カーソル位置」の行が使う<see cref="_invFlags"/>と<see cref="_invSpans"/>も作る。</remarks>
    private StripSeries InvincibleStrip()
    {
        int n = _window?.TickCount ?? 0;
        _invFlags = [];
        _invSpans = [];
        if (_window is null)
        {
            return new StripSeries
            {
                Key = "invincible", Label = HitWindowStrips.InvincibleLabel, Lo = 0, Hi = 1,
                Marks = [], Values = new double?[n],
            };
        }
        _invFlags = PlayerInvincible.Flags(_window, Side);
        _invSpans = PlayerInvincible.Spans(_window, Side);
        var flags = _invFlags;
        var v = new double?[n];
        for (int i = 0; i < n && i < flags.Length; i++)
            v[i] = flags[i] is null ? null : (flags[i]!.Value ? 1.0 : 0.0);
        return new StripSeries
        {
            Key = "invincible", Label = HitWindowStrips.InvincibleLabel, Lo = 0, Hi = 1,
            Marks = [], Values = v,
        };
    }

    /// <summary>「このサイドのEx」の帯を作る。</summary>
    /// <remarks><c>pN_ex_active</c>は撃った側の数で、Exは相手のサイドに出る。このサイドのぶんは相手の列から読む。</remarks>
    private StripSeries ExCountStrip()
    {
        var name = "p" + (3 - Side) + "_ex_active";
        if (_window is null || !_window.Main.Has(name))
        {
            return new StripSeries
            {
                Key = "ex_count", Label = HitWindowStrips.ExCountLabel, Lo = 0, Hi = 1,
                Marks = [], Values = new double?[_window?.TickCount ?? 0],
                Note = L.T(HitWindowStrips.NoExActive),
            };
        }
        // Main[name]は表示用に除いた範囲も含むのでSeries()を使う。
        var v = _window.Series(name)!;
        double hi = Math.Max(2.0, v.Where(x => x is not null).Select(x => x!.Value)
                                   .DefaultIfEmpty(0.0).Max());
        return new StripSeries
        {
            Key = "ex_count", Label = HitWindowStrips.ExCountLabel, Lo = 0, Hi = hi,
            Marks = HitWindowStrips.AutoMarks(0, hi), Values = v,
        };
    }

    private void BuildHeadings(long sessionId, long windowNo)
    {
        Heading = IsNonHitWindow ? L.T("クイックを使ったのは{0}P", Side) : L.T("被弾したのは{0}P", Side);
        SubHeading = L.T("マッチ{0} ／ 被弾窓{1}", sessionId, windowNo);
    }

    /// <summary>主リングの列の、そのtickの値。被弾窓の外か読めなければ<c>null</c>。</summary>
    public double? MainAt(string name, int i)
    {
        return _window?.MainAt(name, i);
    }

    /// <summary>自機の座標。読めなければ<c>null</c>。</summary>
    public (double X, double Y)? SelfAt(int i)
    {
        var x = MainAt("p" + Side + "_pos_x", i);
        var y = MainAt("p" + Side + "_pos_y", i);
        return x is null || y is null ? null : (x.Value, y.Value);
    }

    /// <summary>自機の当たり判定の一辺。キャラが読めなければ表の先頭の値。</summary>
    public double SelfSide(int i)
    {
        var c = MainAt("p" + Side + "_character", i);
        int id = c is null ? 0 : (int)c.Value;
        return PlayerSides[(uint)id < (uint)PlayerSides.Length ? id : 0];
    }

    // ---- カーソル -------------------------------------------------------------

    /// <summary>再生開始点の位置。</summary>
    public int StartIndex() => StartAt == "head" ? 0 : HitIndex;

    partial void OnTickIndexChanged(int value)
    {
        OnPropertyChanged(nameof(CurrentBoard));
        BuildRows(value);
        OnPropertyChanged(nameof(TimeText));
        // 時刻は両サイドで共通。
        if (Other is { } o) o.TickIndex = value;
    }

    // LoadがSideを設定している間はtrue。帯と凡例を作るのはLoadに任せ、2回作らないようにする。
    private bool _loading;

    partial void OnSideChanged(int value)
    {
        _boardCache = null;
        _boardCacheTick = -1;
        _legendScan = null;
        if (!_loading)
        {
            BuildStrips();
            BuildStatic();
            // TickIndexが変わらないので描き直しの合図を出す。
            Revision++;
        }
        NotifyPaneLook();
    }

    partial void OnOtherChanged(HitWindowViewModel? value) => NotifyPaneLook();

    // 凡例は見本の色を持つので行を作り直す。走査の結果は色に関係しないので使い回す。
    partial void OnColorByChanged(string value)
    {
        BuildLegend();
        AfterOptionChanged();
    }

    partial void OnThemeChanged(string value)
    {
        BuildLegend();
        BuildCardLegend();
        OnPropertyChanged(nameof(CardLegendRows));
        AfterOptionChanged();
        OnPropertyChanged(nameof(HitSideBrush));
    }

    partial void OnEmphChanged(string value) => AfterOptionChanged();

    partial void OnExTrailChanged(string value) => AfterOptionChanged();

    partial void OnStartAtChanged(string value)
    {
        TickIndex = StartIndex();
        AfterOptionChanged();
    }

    partial void OnSpeedChanged(double value)
    {
        OnPropertyChanged(nameof(SpeedText));
        AfterOptionChanged();
    }

    partial void OnTickCountChanged(int value) => OnPropertyChanged(nameof(SeekMax));

    partial void OnZoomChanged(double value)
    {
        OnPropertyChanged(nameof(BoardWidth));
        OnPropertyChanged(nameof(BoardHeight));
        OnPropertyChanged(nameof(PaneMargin));
        AfterOptionChanged();
    }

    /// <summary>カーソルを<paramref name="d"/>tick動かす。被弾窓の端で止まる。</summary>
    public void StepBy(int d)
    {
        if (TickCount <= 0) return;
        TickIndex = Math.Clamp(TickIndex + d, 0, TickCount - 1);
    }

    [RelayCommand]
    private void TogglePlay() => Playing = !Playing;

    [RelayCommand]
    private void GoHome() => TickIndex = 0;

    [RelayCommand]
    private void GoHit() => TickIndex = Math.Clamp(HitIndex, 0, Math.Max(0, TickCount - 1));

    /// <summary>再生速度を<paramref name="d"/>刻み動かす。</summary>
    public void SpeedBump(int d)
    {
        var s = HitWindowOptions.Of("speed").Slider!.Value;
        SetSpeed(Speed + d * s.Step);
    }

    /// <summary>再生速度を設定する。上下限に収め、刻みの倍数に丸める。</summary>
    public void SetSpeed(double v)
    {
        var s = HitWindowOptions.Of("speed").Slider!.Value;
        double q = Math.Min(s.Max, Math.Max(s.Min, v));
        Speed = Math.Round(Math.Round(q / s.Step) * s.Step, 2);
    }

    /// <summary>盤面の倍率を設定する。選択肢の0.75が刻みの倍数でないので刻みには丸めない。</summary>
    public void SetZoom(double v) =>
        Zoom = Math.Round(Math.Min(HitWindowOptions.ZoomMax,
                                   Math.Max(HitWindowOptions.ZoomMin, v)), 2);

    public void ZoomBump(int d) => SetZoom(Zoom + d * HitWindowOptions.ZoomStep);

    /// <summary>1tickを表示する時間（ミリ秒）。60tick/秒を再生速度で割る。</summary>
    public double TickMs => 1000.0 / 60.0 / (Speed <= 0 ? 1 : Speed);

    /// <summary>すべての設定を既定値に戻す。</summary>
    public void ResetOptions()
    {
        Theme = HitWindowOptions.Of("theme").Def;
        ColorBy = HitWindowOptions.Of("colorby").Def;
        Emph = HitWindowOptions.Of("emph").Def;
        ExTrail = HitWindowOptions.Of("extrail").Def;
        StartAt = HitWindowOptions.Of("startat").Def;
        Loop = HitWindowOptions.Of("loop").Def;
        Sides = HitWindowOptions.Of("sides").Def;
        SetZoom(double.Parse(HitWindowOptions.Of("zoom").Def, CultureInfo.InvariantCulture));
        SetSpeed(double.Parse(HitWindowOptions.Of("speed").Def, CultureInfo.InvariantCulture));
    }

    // ---- 凡例と「読み方と根拠」 ----

    /// <summary>シークバーの右端の値。</summary>
    public int SeekMax => Math.Max(0, TickCount - 1);

    /// <summary>この被弾窓の起点の数の表示。</summary>
    public string EventText => L.T("起点{0}件", Events.Count);

    /// <summary>盤面の色の凡例。この被弾窓に出たものの行を並べる。</summary>
    public IReadOnlyList<LegendRow> LegendRows { get; private set; } = [];

    /// <summary>凡例の材料のキーの一覧。<c>--dump-values</c>が<c>legendmat</c>として出す。</summary>
    internal IReadOnlyList<string> LegendMaterials => _legendScan?.Materials ?? [];

    /// <summary>「読み方と根拠」の文。描き方の決まりと、画面から読み取れない数値を書く。</summary>
    /// <remarks>利用者はゲームを知っているのでゲームの仕様は書かない。</remarks>
    public IReadOnlyList<string> DefsRows => _defsRows ??= BuildDefsRows();

    private IReadOnlyList<string>? _defsRows;

    private static IReadOnlyList<string> BuildDefsRows() =>
    [
        L.T("チャージゲージ … 塗り＝ゲージ（0〜{0}）、バーの下の細い線＝溜め、右の数字＝カードアタック / ボスカードアタックのレベル、縦線＝境目（{1}）。取得できなかったtickにはバーを表示しません。",
            HitWindowGauge.Max.ToString("0", CultureInfo.InvariantCulture),
            string.Join(" / ", HitWindowGauge.Marks.Select(
                m => L.T("{0}＝{1}", m.Value.ToString("0", CultureInfo.InvariantCulture), m.Text)))),
        L.T("弾 … 判定サイズの矩形で表示します（すべて実寸）。当たった1発だけは軌跡の終端をサイドの色で塗ります。判定サイズが不明な弾は一辺{0}で表示します。",
            DefaultBulletSide.ToString("0.#", CultureInfo.InvariantCulture)),
        // 輪を付ける対象はBoardCanvasのMarkRing()の呼び出しと揃える。
        L.T("記号の輪 … 破線の輪は当たった弾・当たったEx・当たった敵・候補・被弾位置に付きます（実寸ではありません）。"),
        L.T("レーザー … 線の太さは判定の幅と同じです。致死でないものは点線で表示します（点線の太さは実寸ではありません）。"),
        // 描き方はBoardCanvasの敵の描画と揃える。
        L.T("敵 … 判定サイズが分かるものは実寸の矩形と実線、当たり判定のないものは点線と淡い塗り、大きさが不明なものは実線で表示します（後ろの2つは実寸ではありません）。色は分類を表します。"),
        L.T("自機 … 中央の正方形が実寸です。周囲の余白と輪は目印で、判定ではありません。"),
        // 次の文の「上限を固定」の説明は、帯の定義（HitWindowStrips.SpecとExCountStrip()）と一致させる。
        L.T("帯 … 弾数の2本は上限を固定しています（軸の右端が上限です）。上限を固定していない2本（敵数・Exの数）は被弾窓ごとに伸縮するため、両端に数字を表示します。"),
        L.T("記録のない列 … 線を引かず、記録がないことを文字で表示します。"),

        // ---- 確度 ----

        L.T("確度 … 弾はゲーム内のポインタ、レーザーは記録した始点、敵とExは当たった判定要素の座標で1つに特定します。特定できない場合はすべてを候補として表示します。線は「実線＝確定・点線＝未確定」の2種類です。"),
        L.T("軌跡が途中で切れる … 別のものに入れ替わったと判断したところで線を切ります。判別できない入れ替わりはつながったまま表示されます。"),
        L.T("候補 … 候補にも破線の輪を付けます。確定も候補もない被弾窓は、被弾位置の1点だけを×で示し、盤面の下に理由を表示します。"),
        L.T("Ex本体（円・矩形） … 判定がある間は実線、効果だけで判定がないものは点線、判定を持たないもの（親など）は十字で表示します（十字の大きさは実寸ではありません）。当たった1個には輪も付けます。"),

        // ---- 停止 ----
        L.T("帯 … 帯の塗りは種別によらず同じです。"),
        L.T("決着後の省略 … この被弾窓はラウンドの決着の少し後で終わります。表示を省略しているだけで、記録は残っています。"),
        L.T("被弾窓の先頭 … 被弾窓がラウンド開始前まで続く場合、ラウンド開始の帯より前は表示を省略します（記録は残っています）。"),
        L.T("咲夜ミラー … 両方が時止めを使用している場合は、先に使用したほうの時止めとして表示します。"),
        L.T("帯の入れ子 … カットインの帯は時止めの帯の内側に表示します（外側の帯は内側の帯の分だけ長くなります）。盤面には最も内側の帯の名前を表示します。"),
        L.T("一時停止の表示 … 帯の間は盤面全体を薄暗く表示します。強調を「枠」にすると薄暗くなりません。"),

        // ---- グラフ ----
        L.T("このサイドのEx … 相手が撃ったExのうち、このサイドに出ているものの数です。"),

        // ---- Ex ----
        L.T("「Ex軌跡」 … 「被弾のみ」は確定した1本だけを実線で表示します。「すべて」は残りも淡い点線で表示します。「なし」でもEx本体は表示されます。"),
        // 毒霧など、効果だけのExの説明。名前と文はTH09.Analysisの表から取る。
        .. ExItems.EffectNotes().Select(n => n.Ja + " … " + L.T(n.Note)),

        // ---- 設定と再生 ----
        L.T("設定 … 選択した設定は、次に被弾窓を開いたときも引き継がれます。"),
        L.T("被弾時の停止 … 被弾とクイックカードアタックの起点で、再生を{0}秒間一時停止します（再生速度にかかわらず同じ長さです）。",
            (Views.HitWindowView.HoldMs / 1000.0).ToString("0.##", CultureInfo.InvariantCulture)),
        L.T("キー操作 … ← →は1tick、Shift＋← →は10tick移動します。Spaceで再生・一時停止、Homeで被弾窓の先頭へ移動、Hで被弾の瞬間へ移動、Escで再生を停止して再生開始点へ戻ります。"),

        // ---- カードアタックと弾消しリング ----
        L.T("弾消しリング … 記録がないため、発動の起点から固定の表で大きさを計算して表示しています。"),
        L.T("リングの拡大 … そのサイドの自機の処理が進んだフレームだけ拡大します（停止中は拡大しません）。"),
        L.T("シークバーの点 … 色は発動タイミングを表します。塗りつぶしは盤面にリングが出る発動、中抜きは出ない発動です。"),
        L.T("演出の帯の名前 … 帯の先頭に発動が見つかった場合は、どちらのサイドが何を使用したかを表示します。見つからない場合（ボスの攻撃宣言など）は種別の名前を表示します。"),
        L.T("点と帯の名前 … サイドと発動の名前です（例: サイド＋レベル）。括弧の中はその発動の由来です。"),
        L.T("被弾窓の開始前から続くリング … 被弾窓の開始時点で出ていたリングも表示します。シークバーに点は表示されません。"),

        // ---- 無敵 ----
        L.T("無敵の定義 … ゲームが被弾を判定する条件（通常の状態で、かつ無敵タイマーが残っていない）を満たさない状態です。"),
        L.T("無敵の表示 … 無敵の間は自機を淡く表示し、位置を示す輪を外側にもう1本追加します（二重）。"),
        L.T("表示されない無敵 … {0}", L.T(PlayerInvincible.LimitNote)),
    ];

    public HitWindowViewModel()
    {
        BuildOptionBars();
        // 被弾窓を開く前も空の盤面を1つ出す。
        Panes.Add(this);
    }

    public void Close()
    {
        if (!_isMirror && Other is { } o)
        {
            o.Close();
            Other = null;
            RebuildPanes();
        }
        _window = null;
        _boardCache = null;
        _boardCacheTick = -1;
    }
}
