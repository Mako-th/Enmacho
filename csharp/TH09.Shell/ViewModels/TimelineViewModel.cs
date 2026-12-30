using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Analysis;
using TH09.Shell.Data;
using TH09.Shell.Navigation;

namespace TH09.Shell.ViewModels;

// 「数値の推移」のViewModel。Layer 0から1マッチを読んで折れ線・帯・マーカー・グラフの外に出す値を作る。
// 値の計算はTH09.Analysis/Timeline.csが行う。項目の順・名前・縦軸の範囲はTrendTables.csにある。描くのはViews/TimelineCanvas.cs。
// 横軸はラウンドの中の秒数。round_framesを60で割った値で実際の時刻は使わない。
// 未実装: 線の太さと文字の大きさの調整、帯をグラフの背後に重ねる表示、カーソルの位置の値を出す吹き出し。

/// <summary>ラウンドのタブ1つ。</summary>
/// <param name="Index">マッチの中での順番（0始まり）。</param>
/// <param name="Label"><see cref="TimelineViewModel.RoundTab"/>が作った名前。</param>
internal sealed record TrendRoundTab(int Index, string Label)
{
    public bool IsActive { get; init; }
}

/// <summary>折れ線1本。</summary>
internal sealed partial class TrendSeries : ObservableObject, ITrendCheck
{
    /// <summary>項目の名前（<c>p1_gauge</c>）。</summary>
    public required string Id { get; init; }
    /// <summary>1Pと2Pの区別を除いた項目の名前（<c>gauge</c>）。</summary>
    public required string Base { get; init; }
    /// <summary>項目の番号。色を決めるのに使う。1Pと2Pの同じ項目が同じ色になるように<see cref="Base"/>ごとに振る。</summary>
    public required int Bi { get; init; }
    /// <summary>1 = 1P、2 = 2P、0 = 共通の項目。</summary>
    public required int Side { get; init; }
    /// <summary>左の一覧でこの項目を入れるグループの名前。</summary>
    public required string Group { get; init; }
    /// <summary>サイドまで含めた日本語の名前（<c>1Pゲージ</c>）。検査用の出力に使う。画面には<see cref="Display"/>を出す。</summary>
    public required string Label { get; init; }
    /// <summary>サイドを除いた日本語の名前（<c>ゲージ</c>）。翻訳表の鍵になる。</summary>
    public required string NameKey { get; init; }

    /// <summary>画面に出す名前（<c>1P Gauge</c>）。</summary>
    public string Display => Side == 0
        ? TrendTables.SeriesName(NameKey)
        : Side.ToString(CultureInfo.InvariantCulture) + "P " + TrendTables.SeriesName(NameKey);
    /// <summary>横軸の値（秒）。</summary>
    public required double[] X { get; init; }
    /// <summary>縦軸の値。記録がない所は<c>null</c>にして線を切る。</summary>
    public required double?[] Y { get; init; }
    public required double Lo { get; init; }
    public required double Hi { get; init; }
    /// <summary>縦軸の範囲（<see cref="Lo"/>と<see cref="Hi"/>）が項目ごとの固定の値か。<c>false</c>ならこのラウンドの最小値と最大値。</summary>
    public required bool Fixed { get; init; }
    /// <summary>横に引く基準線の値と名前。</summary>
    public required (double V, string T)[] Marks { get; init; }

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    /// <summary>一覧に出す色の見本。線と同じ色。プレイヤーごとに色を分けているときは列の見出しに色が付くので<c>null</c>にする。</summary>
    [ObservableProperty]
    public partial Avalonia.Media.IBrush? Swatch { get; set; }

    /// <summary>チェックを変えたときに呼ぶ。グラフを描き直す。</summary>
    public Action? Changed { get; init; }

    /// <summary>折れ線には件数がないので空。</summary>
    public string CountText => "";

    partial void OnIsOnChanged(bool value) => Changed?.Invoke();
}

/// <summary>左の一覧の折れ線のグループ1つ。</summary>
internal sealed class TrendGroup
{
    public required string Name { get; init; }
    public required List<TrendSeries> Items { get; init; }

    /// <summary>一覧の行。同じ項目の1Pと2Pを1行にまとめる。</summary>
    public List<TrendPairRow> Rows => field ??= TrendPairRow.Of(Items, s => s.Base, s => TrendTables.SeriesName(s.NameKey));

    /// <summary>1Pと2Pの列の見出しを出すか。共通の項目だけのグループでは出さない。</summary>
    public bool HasSides => Items.Any(s => s.Side is 1 or 2);

    /// <summary>画面に出す名前。<see cref="Name"/>は<c>SetGroupCommand</c>で探すのに使うので日本語のまま持つ。</summary>
    public string Display => L.T(Name);

    /// <summary>グループを全部オンにするときに<c>SetGroupCommand</c>へ渡す値。XAMLからは引数を1つしか渡せないので名前とオンオフをタブ文字でつなぐ。</summary>
    public string OnArg => Name + "\t1";

    /// <summary>グループを全部オフにするときに<c>SetGroupCommand</c>へ渡す値。</summary>
    public string OffArg => Name + "\t0";
}

/// <summary>グラフの外に出す値のグループ1つ。画面に出すのはこれを並べ直した<see cref="TrendInfo"/>。</summary>
internal sealed class TrendLabelGroup
{
    public required string Name { get; init; }

    /// <summary>画面に出す名前。</summary>
    public string Display => L.T(Name);

    public required List<KvRow> Items { get; init; }
}

/// <summary>左の一覧の帯1本。帯はボスのいる間や無敵の間などの区間を表す。</summary>
internal sealed partial class TrendBandRow : ObservableObject, ITrendCheck
{
    public required TimelineBand Band { get; init; }
    public string Name => Band.Name;

    /// <summary>画面に出す名前。<see cref="Name"/>は<c>TH09.Analysis</c>が作る日本語の名前。</summary>
    public string Display => TrendTables.SideText(Band.Name, Band.Side);
    public int Side => Band.Side;

    /// <summary>サイドを除いた短い名前。帯の左と一覧に出す。</summary>
    public string ShortName => TrendTables.ShortName(Band.Key, Display);

    /// <summary>区間の中に状態の名前を書くか。値によって意味が変わる帯（CPU状態）だけに書く。</summary>
    public bool NamesRuns => Band.Legend.Length > 1;
    /// <summary>区間の数。</summary>
    public string CountText => Band.Runs.Count.ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    /// <summary>帯はサイドの色で描くので見本を出さない。</summary>
    public Avalonia.Media.IBrush? Swatch => null;

    public Action? Changed { get; init; }

    partial void OnIsOnChanged(bool value) => Changed?.Invoke();
}

/// <summary>左の一覧のマーカー1種類。被弾やカードアタックなどの起きた時刻を表す。</summary>
internal sealed partial class TrendEventRow : ObservableObject, ITrendCheck
{
    public required TimelineEvent Event { get; init; }
    public string Name => Event.Name;

    /// <summary>画面に出す名前。</summary>
    public string Display => TrendTables.SideText(Event.Name, Event.Side);
    public int Side => Event.Side;

    /// <summary>サイドを除いた短い名前。一覧に出す。</summary>
    public string ShortName => TrendTables.ShortName(Event.Key, Display);
    public string Glyph => Event.Glyph;
    /// <summary>起きた回数。</summary>
    public string CountText => Event.Times.Length.ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    /// <summary>マーカーはサイドの色で描くので色の見本を出さない。一覧には形（<see cref="Glyph"/>）だけを出す。</summary>
    public Avalonia.Media.IBrush? Swatch => null;

    public Action? Changed { get; init; }

    partial void OnIsOnChanged(bool value) => Changed?.Invoke();
}

/// <summary>「数値の推移」の画面のViewModel。詳細画面と同じくアプリに1つだけ作る。</summary>
internal sealed partial class TimelineViewModel : ObservableObject
{
    /// <summary>折れ線1本を分ける区間の数。区間ごとに最小値と最大値の2点を残すので実際の点は最大で約2倍になる。</summary>
    public const int MaxPoints = 600;

    private List<TimelineRound> _rounds = [];

    // 利用者が切り替えた表示。同じマッチの間はラウンドを変えても使い続ける
    private readonly Dictionary<string, bool> _seriesOn = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Key, int Side), bool> _bandOn = [];
    private readonly Dictionary<(string Key, int Side), bool> _eventOn = [];

    /// <summary>読んだマッチの番号。読んでいなければ<c>null</c>。</summary>
    public long? SessionId { get; private set; }

    /// <summary>表示中のラウンドのすべての折れ線。チェックを外したものも含む。</summary>
    public List<TrendSeries> Series { get; } = [];

    /// <summary>左の一覧の折れ線。</summary>
    public ObservableCollection<TrendGroup> Groups { get; } = [];

    /// <summary>グラフの外に出す値。</summary>
    public ObservableCollection<TrendLabelGroup> LabelGroups { get; } = [];

    /// <summary>表示中のラウンドの帯。区間が1つもない帯は含まない。</summary>
    public ObservableCollection<TrendBandRow> Bands { get; } = [];

    /// <summary>表示中のラウンドのマーカー。</summary>
    public ObservableCollection<TrendEventRow> Events { get; } = [];

    /// <summary>左の一覧のマーカーの行。<see cref="Events"/>の1Pと2Pを1行にまとめたもの。</summary>
    [ObservableProperty]
    public partial List<TrendPairRow> EventRows { get; set; } = [];

    /// <summary>左の一覧の帯の行。<see cref="Bands"/>の1Pと2Pを1行にまとめたもの。</summary>
    [ObservableProperty]
    public partial List<TrendPairRow> BandRows { get; set; } = [];

    /// <summary>グラフの上の表。<see cref="LabelGroups"/>と同じ値を共通の行と1P・2Pの列に並べ直したもの。</summary>
    [ObservableProperty]
    public partial TrendInfo Info { get; set; } = TrendInfo.Empty;

    public ObservableCollection<TrendRoundTab> RoundTabs { get; } = [];

    /// <summary>表示中のラウンド（0始まり）。</summary>
    [ObservableProperty]
    public partial int RoundIndex { get; set; }

    /// <summary>Layer 0を読めなかった理由。読めたのに0本だったときと区別できるように出す。</summary>
    [ObservableProperty]
    public partial string? StatusText { get; set; }

    /// <summary>折れ線の並べ方。<c>over</c> = 1つの枠に重ねる、<c>stack</c> = 項目ごとに上下に並べる、<c>solo</c> = 項目ごとに独立したグラフにする。</summary>
    [ObservableProperty]
    public partial string Mode { get; set; } = ModeStack;

    /// <summary>色の分け方。<c>player</c> = 1Pと2P、<c>status</c> = 項目。</summary>
    [ObservableProperty]
    public partial string ColorMode { get; set; } = ColorPlayer;

    /// <summary>グラフを描き直すたびに1増える。<c>TimelineCanvas</c>がこの値の変化で描き直す。</summary>
    [ObservableProperty]
    public partial int Revision { get; set; }

    public const string ModeOver = "over";
    public const string ModeStack = "stack";
    public const string ModeSolo = "solo";
    public const string ColorPlayer = "player";
    public const string ColorStatus = "status";

    /// <summary>ラウンドの最初の時刻（秒）。</summary>
    public double T0 { get; private set; }

    /// <summary>ラウンドの最後の時刻（秒）。</summary>
    public double T1 { get; private set; }

    public bool HasRound => _rounds.Count > 0 && RoundIndex < _rounds.Count;

    /// <summary>表示中のラウンド。なければ<c>null</c>。</summary>
    public TimelineRound? Round => HasRound ? _rounds[RoundIndex] : null;

    /// <summary>ラウンドの数と表示している折れ線の数を示す1行。</summary>
    public string CountNote
    {
        get
        {
            if (_rounds.Count == 0) return "";
            int on = Series.Count(s => s.IsOn);
            return L.T("{0}ラウンド中{1}本目 ／ 系列{2}本のうち{3}本を表示 ／ {4}tick",
                       _rounds.Count, RoundIndex + 1, Series.Count, on, Round?.TickCount ?? 0);
        }
    }

    /// <summary>項目ごとに色を分けて描くか。</summary>
    /// <remarks>重ねるときは1つの枠に別の項目が入るので常に項目ごとに色を分ける。1Pと2Pは実線と破線で見分ける。</remarks>
    public bool ByStatus => Mode == ModeOver || ColorMode == ColorStatus;

    public bool IsOverlay => Mode == ModeOver;

    public bool IsStacked => Mode == ModeStack;

    /// <summary>項目ごとに独立したグラフにするか。項目の分け方は<see cref="IsStacked"/>と同じ。高さと軸の描き方が違う。</summary>
    public bool IsSolo => Mode == ModeSolo;

    /// <summary>1Pと2Pで色を分けて描いているか。色のボタンは選んだ値ではなく実際の描き方に合わせる。</summary>
    public bool IsColorPlayer => !ByStatus;

    /// <summary>項目で色を分けて描いているか。</summary>
    public bool IsColorStatus => ByStatus;

    public bool HasLabels => LabelGroups.Count > 0;


    /// <summary>マッチを読んで表示する。Layer 0は読み取り専用で開く。読めなければ例外を出さずに<see cref="StatusText"/>に理由を入れる。</summary>
    /// <param name="first">最初に表示するラウンド。見つからなければ先頭を表示する。</param>
    public void Load(string layer0Path, long sessionId, RoundKey? first = null)
    {
        if (SessionId != sessionId) ForgetChoices();
        SessionId = sessionId;
        _rounds = [];
        StatusText = null;
        try
        {
            using var db = new AnalysisDb(layer0Path);
            _rounds = TimelineReader.LoadSession(db, sessionId);
            if (_rounds.Count == 0)
                StatusText = L.T("Layer 0にこのマッチのtickがありません（session {0}）。", sessionId);
        }
        catch (Exception ex)
        {
            StatusText = L.T("Layer 0を読み込めませんでした: {0}", ex.Message);
        }
        // 読み終えてから別のラウンドへ切り替えると2回作ることになるので最初に表示するラウンドをここで決める
        ShowLoadedRound(first is RoundKey k && IndexOfRound(k) is var at && at >= 0 ? at : 0);
    }

    public bool HasRounds => _rounds.Count > 0;

    /// <summary>表示を消す。推移を出せない記録を開いたときに前のグラフが残らないようにする。</summary>
    public void Clear()
    {
        _rounds = [];
        SessionId = null;
        StatusText = null;
        ForgetChoices();
        ShowLoadedRound(0);
    }

    // 番号が変わるとOnRoundIndexChangedがRebuildRoundを呼ぶ。二重に作らないように変わらないときだけ直接呼ぶ
    private void ShowLoadedRound(int index)
    {
        if (index != RoundIndex) RoundIndex = index;
        else RebuildRound();
    }

    private void RebuildRound()
    {
        BuildRoundTabs();
        BuildRound();
    }

    // 一覧の行も消す。残っているとBuildRoundが今のチェックを覚え直してしまう
    private void ForgetChoices()
    {
        Series.Clear();
        Bands.Clear();
        Events.Clear();
        _seriesOn.Clear();
        _bandOn.Clear();
        _eventOn.Clear();
    }

    private int IndexOfRound(RoundKey key)
        => RoundKeyMatch.IndexOf([.. _rounds.Select(r => r.StageRound())], key.Stage, key.Round);

    /// <summary>読んであるマッチの中でラウンドを切り替える。見つからなければ表示は変えない。</summary>
    /// <returns>見つかったかどうか。</returns>
    public bool SelectRound(RoundKey key)
    {
        var at = IndexOfRound(key);
        if (at < 0) return false;
        RoundIndex = at;
        return true;
    }

    [RelayCommand]
    private void ShowRound(int index)
    {
        if (index < 0 || index >= _rounds.Count) return;
        RoundIndex = index;
    }

    [RelayCommand]
    private void SetMode(string mode) => Mode = mode;

    [RelayCommand]
    private void SetColorMode(string mode) => ColorMode = mode;

    /// <summary>グループの折れ線をまとめてオンかオフにする。</summary>
    /// <param name="arg">グループの名前とタブ文字と<c>1</c>か<c>0</c>。名前が空ならすべてのグループを変える。</param>
    [RelayCommand]
    private void SetGroup(string arg)
    {
        int at = arg.LastIndexOf('\t');
        if (at < 0) return;
        string name = arg[..at];
        bool on = arg[(at + 1)..] == "1";
        foreach (var g in Groups)
        {
            if (name.Length > 0 && g.Name != name) continue;
            foreach (var s in g.Items) s.IsOn = on;
        }
    }

    partial void OnRoundIndexChanged(int value) => RebuildRound();

    partial void OnModeChanged(string value)
    {
        OnPropertyChanged(nameof(ByStatus));
        OnPropertyChanged(nameof(IsOverlay));
        OnPropertyChanged(nameof(IsStacked));
        OnPropertyChanged(nameof(IsSolo));
        OnPropertyChanged(nameof(IsColorPlayer));
        OnPropertyChanged(nameof(IsColorStatus));
        Bump();
    }

    partial void OnColorModeChanged(string value)
    {
        OnPropertyChanged(nameof(ByStatus));
        OnPropertyChanged(nameof(IsColorPlayer));
        OnPropertyChanged(nameof(IsColorStatus));
        Bump();
    }

    /// <summary>グラフを描き直す。一覧の色の見本も今の色の分け方に合わせる。</summary>
    private void Bump()
    {
        Revision++;
        var palette = Views.TrendPalette.Of(ThemeName);
        bool byStatus = ByStatus;
        foreach (var s in Series)
            s.Swatch = byStatus ? palette.Status(s.Bi) : null;
        OnPropertyChanged(nameof(CountNote));
        OnPropertyChanged(nameof(HasRound));
        OnPropertyChanged(nameof(HasLabels));
    }

    /// <summary>グラフの配色の名前。いまは暗い配色だけを使う。</summary>
    public const string ThemeName = "dark";

    private void BuildRoundTabs()
    {
        RoundTabs.Clear();
        foreach (var r in _rounds)
            RoundTabs.Add(new TrendRoundTab(r.Index, RoundTab(r)) { IsActive = r.Index == RoundIndex });
    }

    /// <summary>ラウンドのタブの名前。StoryとExtraは<c>S8R2</c>、Matchは面がないので<c>R1</c>。面に1ラウンドしかなくても<c>R</c>を付ける。</summary>
    public static string RoundTab(TimelineRound r)
    {
        // Labelsを使うと必要のない値まで全ラウンド分を復号するのでmodeの列だけを読む
        long? modeValue = null;
        foreach (var v in r.Col("mode") ?? [])
        {
            if (v.IsMissing) continue;
            modeValue = v.AsLong;
            break;
        }
        var (stage, no) = r.StageRound();
        if (modeValue == 2 || stage is null)
            return "R" + (r.Index + 1).ToString(CultureInfo.InvariantCulture);
        return "S" + stage.Value.ToString(CultureInfo.InvariantCulture)
               + "R" + no.ToString(CultureInfo.InvariantCulture);
    }

    // ---- 1ラウンド分の表示を作る ----

    private void BuildRound()
    {
        foreach (var s in Series) _seriesOn[s.Id] = s.IsOn;
        foreach (var b in Bands) _bandOn[(b.Band.Key, b.Side)] = b.IsOn;
        foreach (var e in Events) _eventOn[(e.Event.Key, e.Side)] = e.IsOn;
        Series.Clear();
        Groups.Clear();
        LabelGroups.Clear();
        Bands.Clear();
        Events.Clear();
        T0 = T1 = 0;
        if (Round is not TimelineRound r)
        {
            EventRows = [];
            BandRows = [];
            Info = TrendInfo.Empty;
            Bump();
            return;
        }
        T0 = r.Seconds.Length > 0 ? Tidy(r.Seconds[0], 3) : 0;
        T1 = r.Seconds.Length > 0 ? Tidy(r.Seconds[^1], 3) : 0;

        BuildSeries(r);
        BuildLabels(r);
        foreach (var b in r.Bands())
        {
            if (b.Runs.Count == 0) continue;
            Bands.Add(new TrendBandRow
            {
                Band = b, IsOn = _bandOn.TryGetValue((b.Key, b.Side), out var on) ? on : !b.DefaultOff, Changed = Bump,
            });
        }
        foreach (var e in r.Events())
            Events.Add(new TrendEventRow
            {
                Event = e, IsOn = _eventOn.TryGetValue((e.Key, e.Side), out var on) ? on : e.On, Changed = Bump,
            });
        BandRows = TrendPairRow.Of(Bands, b => TrendTables.KeyStem(b.Band.Key), b => b.ShortName);
        EventRows = TrendPairRow.Of(Events, e => TrendTables.KeyStem(e.Event.Key), e => e.ShortName, e => e.Glyph);
        Bump();
    }

    private void BuildSeries(TimelineRound r)
    {
        // 1Pと2Pの同じ項目をまとめる。Biはまとめた項目の番号
        var byBase = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var name in r.VisibleLines())
        {
            var b = FieldDisplay.PairBase(name);
            if (!byBase.TryGetValue(b, out var list)) byBase[b] = list = [];
            list.Add(name);
        }
        var ordered = byBase.Keys
            .OrderBy(b => TrendTables.OrderIndex(b))
            .ThenBy(b => b, StringComparer.Ordinal).ToList();

        for (int bi = 0; bi < ordered.Count; bi++)
        {
            string b = ordered[bi];
            var domain = TrendTables.Domain(b);
            foreach (var name in byBase[b].OrderBy(n => n, StringComparer.Ordinal))
            {
                var values = r.Series(name);
                if (values is null) continue;
                var pts = TimelineReader.Envelope(r.Seconds, values, MaxPoints);
                var xs = new double[pts.Count];
                var ys = new double?[pts.Count];
                bool any = false;
                double min = 0, max = 0;
                for (int i = 0; i < pts.Count; i++)
                {
                    xs[i] = Tidy(pts[i].T, 3);
                    double? v = pts[i].V;
                    if (v is double d && !IsFinite(d)) v = null;
                    ys[i] = v is double dv ? Tidy(dv, 3) : null;
                    if (ys[i] is not double y) continue;
                    if (!any) { min = max = y; any = true; }
                    else { if (y < min) min = y; if (y > max) max = y; }
                }
                // 値が1つもない折れ線は出さない。0の線に見えてしまう
                if (!any) continue;
                var s = new TrendSeries
                {
                    Id = name, Base = b, Bi = bi, Side = FieldDisplay.SideOf(name),
                    Group = TrendTables.GroupOf(b),
                    Label = TrendTables.SeriesLabel(name, b),
                    NameKey = TrendTables.SeriesNameKey(b),
                    X = xs, Y = ys,
                    Lo = domain?.Lo ?? min, Hi = domain?.Hi ?? max,
                    Fixed = domain is not null,
                    Marks = domain?.Marks ?? [],
                    Changed = Bump,
                };
                s.IsOn = _seriesOn.TryGetValue(name, out var on)
                    ? on : TrendTables.DefaultOn.Contains(b, StringComparer.Ordinal);
                Series.Add(s);
            }
        }

        // グループの順は最初の折れ線が出てきた順
        var groups = new List<TrendGroup>();
        var at = new Dictionary<string, TrendGroup>(StringComparer.Ordinal);
        foreach (var s in Series)
        {
            if (!at.TryGetValue(s.Group, out var g))
            {
                at[s.Group] = g = new TrendGroup { Name = s.Group, Items = [] };
                groups.Add(g);
            }
            g.Items.Add(s);
        }
        foreach (var g in groups) Groups.Add(g);
    }

    /// <summary>グラフの外に出す値をグループに分ける。どのグループにもない項目は「その他」に入れる。消すと記録する項目が増えたときに気づけない。</summary>
    private void BuildLabels(TimelineRound r)
    {
        var have = new List<KeyValuePair<string, TimelineLabel>>(r.VisibleLabels());
        have.Add(new("__duration__", TimelineLabel.Of(TickValue.Float(r.Duration))));
        var map = new Dictionary<string, TimelineLabel>(StringComparer.Ordinal);
        foreach (var kv in have) map[kv.Key] = kv.Value;
        bool isMatch = map.TryGetValue("mode", out var m) && !m.Value.IsMissing && m.Value.AsLong == 2;

        var used = new HashSet<string>(StringComparer.Ordinal);
        var shown = new List<(string Field, TimelineLabel Label)>();
        foreach (var (name, fields, hideInMatch) in TrendTables.LabelGroups)
        {
            if (isMatch && hideInMatch)
            {
                foreach (var f in fields) used.Add(f);
                continue;
            }
            var items = new List<KvRow>();
            foreach (var f in fields)
            {
                if (isMatch && TrendTables.HideInMatch.Contains(f)) { used.Add(f); continue; }
                if (!map.TryGetValue(f, out var v)) continue;
                used.Add(f);
                items.Add(TrendTables.LabelText(f, v));
                shown.Add((f, v));
            }
            if (items.Count > 0) LabelGroups.Add(new TrendLabelGroup { Name = name, Items = items });
        }
        // 外したクリアボーナスの内訳は「その他」にも出さない
        var rest = have.Where(kv => !used.Contains(kv.Key)
                                    && !TrendTables.DroppedClearBonus.Contains(kv.Key)).ToList();
        if (rest.Count > 0)
            LabelGroups.Add(new TrendLabelGroup
            {
                Name = "その他",
                Items = rest.Select(kv => TrendTables.LabelText(kv.Key, kv.Value)).ToList(),
            });
        Info = TrendInfo.Of(shown.Concat(rest.Select(kv => (kv.Key, kv.Value))));
    }

    /// <summary>小数を<paramref name="digits"/>桁に丸める。ちょうど半分の値は偶数側に丸める。</summary>
    /// <remarks>.NET 11からの<c>Math.Round</c>は2進数の値を正確に丸める。それより前は10の累乗を掛けてから丸めるので結果が違うことがある。</remarks>
    public static double Tidy(double v, int digits) => Math.Round(v, digits, MidpointRounding.ToEven);

    private static bool IsFinite(double v) => !double.IsNaN(v) && v > -1e308 && v < 1e308;
}
