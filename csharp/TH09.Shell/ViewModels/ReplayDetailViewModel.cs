using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using TH09.Analysis;
using TH09.Shell.Data;
using TH09.Shell.Navigation;

namespace TH09.Shell.ViewModels;

/// <summary>被弾窓の選択肢1つ。</summary>
/// <param name="SessionId">マッチの番号。</param>
/// <param name="Ref">被弾窓の見出し。</param>
/// <param name="No">ラウンドの中で何本目か（1から）。被弾窓の番号（<see cref="WindowNo"/>）とは別。</param>
internal sealed record HitWindowChoice(long SessionId, HitWindowRef Ref, int No)
{
    /// <summary><c>session_hit_windows.window_no</c>。</summary>
    public long WindowNo => Ref.WindowNo;

    /// <summary>主な出来事（被弾かクイック）が起きたサイド。決まらなければ<c>null</c>。</summary>
    public int? Side => Ref.Side;

    /// <summary>ボタンの文字。被弾がなくクイックだけの被弾窓には「詰みクイック」と付ける。</summary>
    public string Label => L.T("{0}本目", No)
                           + (Ref.Side is int s
                              ? (Ref.IsQuickOnly ? L.T("（{0}P・詰みクイック）", s) : L.T("（{0}P）", s))
                              : "");

    /// <summary>被弾窓の長さ（tick）。</summary>
    public string TickText => Ref.TickCount.ToString(CultureInfo.InvariantCulture) + "tick";
}

/// <summary>詳細ビューの面。上のボタンで切り替える。</summary>
internal enum DetailPage
{
    /// <summary>概要（ラウンド表）。</summary>
    Overview,
    /// <summary>数値の推移。</summary>
    Trend,
    /// <summary>被弾窓。</summary>
    HitWindow,
    /// <summary>ファイルの場所。</summary>
    Files,
}

/// <summary>面を切り替えるボタン1つ。</summary>
internal sealed record DetailPageButton(DetailPage Page, string Label)
{
    /// <summary>この面を表示しているか。</summary>
    public bool IsActive { get; init; }
}

/// <summary>ラウンド表の見出し1つ。</summary>
internal sealed record ReplayDetailHeaderCell(ReplayDetailColumn Column)
{
    /// <summary>画面の言語の見出し。<see cref="ReplayDetailColumn.Label"/>は翻訳の鍵になる日本語。</summary>
    public string Label => L.T(Column.Label);
    public double Width => Column.Width;
    public bool RightAligned => Column.RightAligned;
    /// <summary>控えめな色で描くか。</summary>
    public bool IsMuted => Column.Style == CellStyle.Muted;
}

/// <summary>リプレイ詳細ビュー。履歴・リプレイ・統計のタブから開く。アプリに1つだけ作り、対象を差し替えて使う。</summary>
/// <remarks>
/// 概要とファイル場所は開いたときに本体DBから読む（概要のクイックの内訳にはLayer 0も使う）。
/// 数値推移と被弾窓はその面を表示したときにLayer 0から読む。
/// この2つの面のViewModelは<c>ShellViewModel.Create()</c>が作り、<see cref="AttachPanes"/>で渡す。
/// 詳細ビューを閉じたときの戻り先は<see cref="INavigationService"/>が覚えている。
/// </remarks>
internal sealed partial class ReplayDetailViewModel : ObservableObject, IInnerHistory, IReloadsOnDbUpdate
{
    private readonly INavigationService _navigation;

    public ReplayDetailViewModel(INavigationService navigation)
    {
        _navigation = navigation;
        BuildPages();
    }

    // ---- 面の移動の履歴 ----
    // 戻る・進むは先にこの履歴をたどる。たどれなければアプリ全体の履歴に移る

    // 表示した面の履歴
    private readonly List<DetailPage> _pageHistory = [];
    // 履歴の中の今の位置。-1 = 履歴が空
    private int _pageHistoryAt = -1;
    // 履歴をたどっている間はtrue。移った先の面を履歴に足さないため
    private bool _restoringPage;

    public bool CanGoBackInDetail => _pageHistoryAt > 0;

    public bool CanGoForwardInDetail => _pageHistoryAt >= 0 && _pageHistoryAt < _pageHistory.Count - 1;

    /// <inheritdoc/>
    bool IInnerHistory.TryGoBack()
    {
        if (!CanGoBackInDetail) return false;
        _pageHistoryAt--;
        RestorePage();
        OnPropertyChanged(nameof(CanGoBackInDetail));
        OnPropertyChanged(nameof(CanGoForwardInDetail));
        return true;
    }

    /// <inheritdoc/>
    bool IInnerHistory.TryGoForward()
    {
        if (!CanGoForwardInDetail) return false;
        _pageHistoryAt++;
        RestorePage();
        OnPropertyChanged(nameof(CanGoBackInDetail));
        OnPropertyChanged(nameof(CanGoForwardInDetail));
        return true;
    }

    private void RestorePage()
    {
        _restoringPage = true;
        try { Page = _pageHistory[_pageHistoryAt]; }
        finally { _restoringPage = false; }
    }

    /// <summary>面を履歴に足す。戻った後に別の面へ移ったときは進む側の履歴を捨てる。</summary>
    private void PushPageHistory(DetailPage page)
    {
        if (_pageHistoryAt >= 0 && _pageHistoryAt < _pageHistory.Count - 1)
            _pageHistory.RemoveRange(_pageHistoryAt + 1, _pageHistory.Count - _pageHistoryAt - 1);
        _pageHistory.Add(page);
        _pageHistoryAt = _pageHistory.Count - 1;
    }

    public ReplayDetailRequest Request { get; private set; }

    public ObservableCollection<ReplayDetailRow> Rows { get; } = [];

    /// <summary>ラウンド表の見出し。列は<see cref="ReplayDetailColumns"/>が決める。</summary>
    public ObservableCollection<ReplayDetailHeaderCell> Headers { get; } = [];

    /// <summary>ラウンド表の幅。ウィンドウがこれより狭いと横スクロールになる。区分によって列が違うので読み込むたびに計算する。</summary>
    [ObservableProperty]
    public partial double RoundsWidth { get; set; }

    // 左右の余白。XAMLの見出しと表の<c>Padding="16,0"</c>とそろえる
    private const double TableSidePadding = 16;

    public ObservableCollection<DetailPageButton> Pages { get; } = [];

    /// <summary>「ファイル場所」の行。現在の置き場所（<c>replay_paths.is_current</c>）が先で、同じなら<c>replay_path_id</c>の大きい順。</summary>
    public ObservableCollection<ReplayFileRow> Files { get; } = [];

    /// <summary>選択中のファイルの行。右クリックとダブルクリックの対象になる。</summary>
    [ObservableProperty]
    public partial ReplayFileRow? SelectedFile { get; set; }

    /// <summary>「ファイル場所」に出す1行。置き場所が1つもない、本体DBを読めない、フォルダを開けないのどれか。</summary>
    [ObservableProperty]
    public partial string? FilesNote { get; set; }

    public bool HasFiles => Files.Count > 0;

    /// <summary>題。読めていなければ<c>null</c>。</summary>
    [ObservableProperty]
    public partial ReplayDetailHeader? Header { get; set; }

    /// <summary>本体DBを読めなかった理由などを出す1行。</summary>
    [ObservableProperty]
    public partial string? StatusText { get; set; }

    [ObservableProperty]
    public partial DetailPage Page { get; set; } = DetailPage.Overview;

    /// <summary>被弾窓の面の中身（<see cref="HitWindowViewModel"/>）。<see cref="AttachPanes"/>で入れる。</summary>
    [ObservableProperty]
    public partial object? HitWindowContent { get; set; }

    /// <summary>数値推移の面の中身（<see cref="TimelineViewModel"/>）。<see cref="AttachPanes"/>で入れる。</summary>
    [ObservableProperty]
    public partial object? TrendContent { get; set; }

    /// <summary>ラウンド表で押された行。被弾窓の面へ移るときに<c>null</c>へ戻す。戻さないと同じ行をもう一度押しても反応しない。</summary>
    [ObservableProperty]
    public partial ReplayDetailRow? SelectedRow { get; set; }

    /// <summary>選んでいるラウンド。被弾窓と数値推移はこのラウンドを開く。選んでいなければ<c>null</c>。</summary>
    /// <remarks>概要では行の印（<see cref="ReplayDetailRow.IsCurrent"/>）で示す。ListBoxの選択で示すとその行を押しても被弾窓へ移れなくなる。</remarks>
    public ReplayDetailRow? CurrentRound { get; private set; }

    /// <summary>選んでいるラウンドを変え、行の印も付け替える。</summary>
    private void SetCurrentRound(ReplayDetailRow? row)
    {
        if (CurrentRound is not null) CurrentRound.IsCurrent = false;
        CurrentRound = row;
        if (row is not null) row.IsCurrent = true;
    }

    /// <summary>開くときに指定されたラウンドを選ぶ。指定がないか表にないラウンドなら何もしない。</summary>
    private void ApplyRequestedRound()
    {
        if (Request.Round is not RoundKey key) return;
        var row = Rows.FirstOrDefault(r => r.StageNumber == key.Stage && r.RoundNumber == key.Round);
        if (row is null) return;
        SetCurrentRound(row);
    }

    /// <summary>選んでいるラウンドの被弾窓（被弾窓の番号順）。</summary>
    public ObservableCollection<HitWindowChoice> HitWindows { get; } = [];

    /// <summary>選択中の被弾窓。変わるとその被弾窓を開く。</summary>
    [ObservableProperty]
    public partial HitWindowChoice? SelectedHitWindow { get; set; }

    /// <summary>被弾窓の面に出す1行。被弾窓がない、開けないなどの理由。</summary>
    [ObservableProperty]
    public partial string? HitWindowNote { get; set; }

    /// <summary>選んだ被弾窓の記録が欠けていて開けなかったか。画面では使わず診断が読む。</summary>
    [ObservableProperty]
    public partial bool HitWindowIncomplete { get; set; }

    /// <summary>被弾窓の盤面と帯を表示するか。開けなかったときは前に開いた被弾窓の盤面が残らないように隠す。</summary>
    [ObservableProperty]
    public partial bool IsHitWindowBodyShown { get; private set; }

    /// <summary>新規走査が動いているか。<c>ShellViewModel.Create</c>が設定する。</summary>
    /// <remarks>新規走査は最後にLayer 0のファイルを入れ替えるので動いている間は被弾窓を開かない。</remarks>
    internal Func<bool> IsNewScanRunning { get; set; } = () => false;

    /// <summary>新規走査が始まったときと終わったときに呼ばれる。</summary>
    /// <remarks>
    /// 始まったときは開いている被弾窓を閉じる。
    /// 終わったときは覚えている被弾窓の一覧と推移を捨てる。走査で番号が振り直され、別の記録を指すようになるため。
    /// </remarks>
    internal void OnNewScanChanged()
    {
        _windowIndexSession = null;
        _roundWindows = [];
        HitWindows.Clear();
        SelectedHitWindow = null;
        OnPropertyChanged(nameof(HasHitWindows));
        NotifyHitWindowNav();
        if (IsNewScanRunning())
        {
            CloseForNewScan();
            return;
        }
        SetCurrentRound(null);
        HitWindowNote = null;
        _trendLoadedSession = null;
        _trendAlignedRound = null;
        if (Page == DetailPage.HitWindow) LoadHitWindows();
    }

    private void CloseForNewScan()
    {
        if (_hitWindow is not null)
        {
            _hitWindow.Playing = false;
            _hitWindow.Close();
        }
        IsHitWindowBodyShown = false;
        HitWindowNote = L.T("新規走査中は開けません。走査の終了後に開いてください。");
    }

    public bool HasHitWindows => HitWindows.Count > 0;

    // ---- 前後の被弾窓への移動 ----

    /// <summary>選択中の被弾窓の位置（0から）。選んでいなければ-1。</summary>
    /// <remarks><c>HitWindowIndex</c>という名前は<c>TH09.Analysis</c>の型と重なるので使わない。</remarks>
    private int HitWindowAt => SelectedHitWindow is null
        ? -1 : HitWindows.IndexOf(SelectedHitWindow);

    // ラウンドの最初か最後まで来たら隣のラウンドの被弾窓へ移る
    public bool CanPrevHitWindow => HitWindowAt > 0 || (HitWindowAt >= 0 && NeighborRound(-1) is not null);

    public bool CanNextHitWindow
        => (HitWindowAt >= 0 && HitWindowAt < HitWindows.Count - 1)
           || (HitWindowAt >= 0 && NeighborRound(1) is not null);

    /// <summary>選んでいるラウンドの前（<paramref name="step"/> = -1）か次（1）を順に探し、被弾窓がある最初のラウンドを返す。</summary>
    private ReplayDetailRow? NeighborRound(int step)
    {
        if (CurrentRound is null) return null;
        var at = Rows.IndexOf(CurrentRound);
        if (at < 0) return null;
        for (var i = at + step; i >= 0 && i < Rows.Count; i += step)
            if (MatchRound(Rows[i]).Match is { Windows.Count: > 0 }) return Rows[i];
        return null;
    }

    /// <summary>選択中の被弾窓がラウンドの中で何本目か（「3 / 5」の形）。</summary>
    public string HitWindowPositionText => HitWindowAt < 0 || HitWindows.Count == 0
        ? "" : string.Create(CultureInfo.InvariantCulture,
                             $"{HitWindowAt + 1} / {HitWindows.Count}");

    [RelayCommand(CanExecute = nameof(CanPrevHitWindow))]
    private void PrevHitWindow()
    {
        if (!CanPrevHitWindow) return;
        if (HitWindowAt > 0) SelectedHitWindow = HitWindows[HitWindowAt - 1];
        else if (NeighborRound(-1) is { } row) EnterRound(row, pickLast: true);
    }

    [RelayCommand(CanExecute = nameof(CanNextHitWindow))]
    private void NextHitWindow()
    {
        if (!CanNextHitWindow) return;
        if (HitWindowAt < HitWindows.Count - 1) SelectedHitWindow = HitWindows[HitWindowAt + 1];
        else if (NeighborRound(1) is { } row) EnterRound(row, pickLast: false);
    }

    /// <summary>隣のラウンドを選び、最初か最後の被弾窓を開く。</summary>
    private void EnterRound(ReplayDetailRow row, bool pickLast)
    {
        SetCurrentRound(row);
        HitWindows.Clear();
        SelectedHitWindow = null;
        HitWindowNote = null;
        OnPropertyChanged(nameof(HasHitWindows));
        BuildHitWindowChoices(row, pickLast);
    }

    /// <summary>前後の移動ボタンと位置の表示を更新する。</summary>
    private void NotifyHitWindowNav()
    {
        OnPropertyChanged(nameof(CanPrevHitWindow));
        OnPropertyChanged(nameof(CanNextHitWindow));
        OnPropertyChanged(nameof(HitWindowPositionText));
        PrevHitWindowCommand.NotifyCanExecuteChanged();
        NextHitWindowCommand.NotifyCanExecuteChanged();
    }

    public bool IsOverview => Page == DetailPage.Overview;

    public bool IsHitWindow => Page == DetailPage.HitWindow;

    public bool IsTrend => Page == DetailPage.Trend;

    public bool IsFiles => Page is DetailPage.Files;

    /// <summary>Matchの記録か。画面が「勝ち」などの列を切り替えるのに使う。</summary>
    public bool IsMatch => Header?.IsMatch ?? false;

    /// <summary>題を1つの文字列にしたもの。画面では使わず<c>ShellSelfTest</c>が出力する。</summary>
    public string Heading => Header?.TitleText ?? L.T("リプレイ詳細 — {0}", Request);

    public bool HasHeader => Header is not null;

    /// <summary>カード / ボス / リバサの回数が分かるラウンドの数を示す注記。すべてのラウンドで分かれば空。</summary>
    public string CountNote
    {
        get
        {
            if (Rows.Count == 0 || _countedRounds == Rows.Count) return "";
            return L.T("カード / ボス / リバサの回数は{0}ラウンド中{1}ラウンド分",
                       Rows.Count.ToString("N0", CultureInfo.InvariantCulture),
                       _countedRounds.ToString("N0", CultureInfo.InvariantCulture));
        }
    }

    private int _countedRounds;

    /// <summary>表示する対象を差し替え、概要の面から始める。</summary>
    public void Show(ReplayDetailRequest request)
    {
        Request = request;
        // 前のリプレイの面の履歴を捨てて概要から始める。
        // Pageが既にOverviewだとOnPageChangedが呼ばれないので履歴には直接足し、二重に足されないように_restoringPageを立てる
        _pageHistory.Clear();
        _pageHistory.Add(DetailPage.Overview);
        _pageHistoryAt = 0;
        _restoringPage = true;
        try { Page = DetailPage.Overview; } finally { _restoringPage = false; }
        SetCurrentRound(null);
        // 残すと前のリプレイの数値推移と被弾窓が表示される
        _trendLoadedSession = null;
        _trendAlignedRound = null;
        _windowIndexSession = null;
        _roundWindows = [];
        HitWindows.Clear();
        SelectedHitWindow = null;
        HitWindowNote = null;
        HitWindowIncomplete = false;
        SelectedFile = null;
        Load(null);
        ApplyRequestedRound();
    }

    [RelayCommand]
    private void Reload() => Load(Header?.ReplayId);

    [RelayCommand]
    private void ShowPage(DetailPage page) => Page = page;

    /// <summary>1つ前の面に戻る。前の面がなければ詳細ビューを開いた画面に戻る。</summary>
    [RelayCommand]
    private void Back()
    {
        if (((IInnerHistory)this).TryGoBack()) return;
        _navigation.GoBack();
    }

    /// <summary>本体DBから読み込んで表示する。</summary>
    /// <param name="knownReplayId">読み直すときは表示しているリプレイの番号。走査し直すとマッチの番号が変わるのでリプレイの番号で探す。</param>
    private void Load(long? knownReplayId)
    {
        Rows.Clear();
        Headers.Clear();
        // 前に表示した区分の幅を残さない
        RoundsWidth = 0;
        Files.Clear();
        Header = null;
        StatusText = null;
        FilesNote = null;
        _countedRounds = 0;

        try
        {
            if (!TrackerDb.MainDbExists)
            {
                StatusText = TrackerDb.MainDbPath is null
                    ? L.T("本体DBの場所が未設定です。")
                    : L.T("本体DBが見つかりません: {0}", TrackerDb.MainDbPath);
                // 空のままだと「置き場所が1つもない」と区別できない
                FilesNote = StatusText;
            }
            else
            {
                var read = ReadDetail(Request, knownReplayId);
                var detail = read.Detail;
                Header = detail.Header;
                StatusText = detail.Status;
                _countedRounds = detail.CountedRounds;
                foreach (var row in detail.Rows) Rows.Add(row);
                // 行が作り直されたので選んでいるラウンドを新しい行に付け替える
                if (CurrentRound is { } kept) SetCurrentRound(SameRound(kept));
                if (detail.Header is ReplayDetailHeader h) BuildRoundHeaders(h);
                foreach (var f in read.Files) Files.Add(f);
                FilesNote = Files.Count == 0 ? L.T(ReplayFileLabels.NoFiles) : null;
            }
        }
        catch (Exception ex)
        {
            StatusText = L.T("本体DBを読み込めませんでした: {0}", ex.Message);
            FilesNote = StatusText;
        }

        NotifyDetailLoaded();
    }

    private void NotifyDetailLoaded()
    {
        OnPropertyChanged(nameof(IsMatch));
        OnPropertyChanged(nameof(HasHeader));
        OnPropertyChanged(nameof(HasFiles));
        OnPropertyChanged(nameof(Heading));
        OnPropertyChanged(nameof(CountNote));
    }

    /// <summary>区分に合わせてラウンド表の見出しと幅を作る。</summary>
    private void BuildRoundHeaders(ReplayDetailHeader header)
    {
        var cols = ReplayDetailColumns.For(header.Section);
        Headers.Clear();
        foreach (var col in cols) Headers.Add(new ReplayDetailHeaderCell(col));
        RoundsWidth = TableSidePadding * 2 + cols.Sum(c => c.Width);
    }

    /// <summary>本体DBから1回に読む内容。</summary>
    private sealed record DetailRead(ReplayDetail Detail, List<ReplayFileRow> Files);

    private static DetailRead ReadDetail(ReplayDetailRequest request, long? knownReplayId)
    {
        using var db = TrackerDb.OpenMainDb();
        // Layer 0の場所は引数で渡す。診断が存在しない場所に差し替えて、本物のLayer 0を開かずに済む
        var replayId = request.ReplayId ?? knownReplayId;
        var detail = ReplayDetailQuery.Load(db, replayId, request.SessionId, TrackerDb.Layer0DbPath);
        // detail.Headerにマッチの番号があれば、画面を開くときに渡された番号より優先する
        var files = ReplayDetailQuery.LoadFiles(
            db, replayId, detail.Header?.SessionId ?? request.SessionId);
        return new DetailRead(detail, files);
    }

    // ---- 本体DBが更新されたときの読み直し ----

    /// <summary>本体DBが更新されたとき、ラウンド表・題・ファイルの場所を読み直す。<c>ShellViewModel</c>が詳細ビューを表示している間に呼ぶ。</summary>
    /// <remarks>
    /// 本体DBは別スレッドで読む。前の読み直しが終わっていなければ、終わった後にもう1回読む。
    /// 表示中の面、選んでいるラウンドと被弾窓は変えない。
    /// 数値推移と被弾窓の一覧はLayer 0の内容なので普段は読み直さない。マッチが入れ替わったときと、記録中のマッチだったときは読み直す。
    /// 読めなければ表示を残して理由を出す。読んでいる間に別のリプレイへ移っていたら結果を捨てる。
    /// </remarks>
    public void ReloadOnDbUpdate(DbUpdateCause cause)
    {
        if (!TrackerDb.MainDbExists) return;
        if (Request.SessionId is null && Request.ReplayId is null) return;
        if (_reloadBusy)
        {
            _reloadAgain = cause;
            return;
        }
        _reloadBusy = true;
        var request = Request;
        var knownReplayId = Header?.ReplayId;
        ReloadReading = Task.Run(() =>
        {
            DetailRead? read = null;
            Exception? error = null;
            try { read = ReadDetail(request, knownReplayId); }
            catch (Exception ex) { error = ex; }
            Dispatcher.UIThread.Post(() => ApplyReload(cause, request, read, error));
        });
    }

    // 別スレッドで読み直している最中か
    private bool _reloadBusy;

    // 読み直している最中に来た更新。来ていなければnull
    private DbUpdateCause? _reloadAgain;

    /// <summary>読み直しのタスク。診断が終わりを待つのに使う。</summary>
    internal Task? ReloadReading { get; private set; }

    private void ApplyReload(DbUpdateCause cause, ReplayDetailRequest request, DetailRead? read, Exception? error)
    {
        _reloadBusy = false;
        if (_reloadAgain is DbUpdateCause next)
        {
            _reloadAgain = null;
            ReloadOnDbUpdate(next);
        }
        // 読んでいる間に別のリプレイへ移った
        if (!request.Equals(Request)) return;
        if (error is not null || read is null)
        {
            var why = error is null ? null : LogSource.Describe(error);
            LogSource.Error("リプレイ詳細", "[DB更新後の読み直し] " + (why ?? "中身を取得できませんでした"));
            StatusText = L.T("リロードに失敗しました（表示は更新前のままです）: {0}", why ?? L.T("中身を取得できませんでした"));
            return;
        }
        var detail = read.Detail;
        var sectionBefore = Header?.Section;
        var sessionBefore = Header?.SessionId;
        var wasRecording = Header?.IsRecording == true;
        Header = detail.Header;
        var sessionChanged = sessionBefore != Header?.SessionId;
        // 記録中に読んだ数値推移と被弾窓の一覧は途中までしかないので次に面を表示したときに読み直す
        if (wasRecording || sessionChanged)
        {
            _trendLoadedSession = null;
            _windowIndexSession = null;
        }
        StatusText = detail.Status;
        _countedRounds = detail.CountedRounds;

        // 列が変わるときに限って見出しを作り直す
        if (detail.Header is ReplayDetailHeader h)
        {
            if (Headers.Count == 0 || sectionBefore != h.Section) BuildRoundHeaders(h);
        }
        else
        {
            Headers.Clear();
            RoundsWidth = 0;
        }

        // 行をすべて消すとスクロールの位置が先頭に戻るので1行ずつ差し替える
        var requested = CurrentRound;
        SyncByIndex(Rows, detail.Rows);
        if (requested is not null) SetCurrentRound(SameRound(requested));

        var keptFile = SelectedFile;
        SyncByIndex(Files, read.Files);
        if (keptFile is not null)
            SelectedFile = Files.FirstOrDefault(f => f.ReplayId == keptFile.ReplayId
                                                     && f.FullPath == keptFile.FullPath);
        FilesNote = Files.Count == 0 ? L.T(ReplayFileLabels.NoFiles) : null;

        NotifyDetailLoaded();
        // マッチが入れ替わったら表示中の面は前のマッチの内容なので読み直す
        if (sessionChanged && IsTrend) LoadTrend();
        if (sessionChanged && IsHitWindow) LoadHitWindows();
        LogSource.Info("リプレイ詳細", DbUpdateCauses.Label(cause) + "を受けて読み直した（ラウンド"
                       + Rows.Count.ToString("N0", CultureInfo.InvariantCulture) + "行）");
    }

    /// <summary>読み直した表で<paramref name="was"/>と同じラウンドの行。見つからなければ<paramref name="was"/>を返す。</summary>
    /// <remarks>走査し直すと行の番号が変わるので番号で見つからなければ面とラウンドで探す。</remarks>
    private ReplayDetailRow SameRound(ReplayDetailRow was)
        => Rows.FirstOrDefault(r => r.RoundRecordId == was.RoundRecordId)
           ?? Rows.FirstOrDefault(r => r.StageNumber == was.StageNumber && r.RoundNumber == was.RoundNumber)
           ?? was;

    /// <summary><paramref name="target"/>の行を消さずに1つずつ差し替え、<paramref name="desired"/>と同じ内容にする。</summary>
    private static void SyncByIndex<T>(ObservableCollection<T> target, IReadOnlyList<T> desired)
    {
        for (var i = 0; i < desired.Count; i++)
        {
            if (i < target.Count) target[i] = desired[i];
            else target.Add(desired[i]);
        }
        while (target.Count > desired.Count) target.RemoveAt(target.Count - 1);
    }

    /// <summary>エクスプローラーで開くフォルダを返す。開けないときは理由を<see cref="FilesNote"/>に出して<c>null</c>を返す。</summary>
    /// <remarks>フォルダを開くにはウィンドウが要るので開くのは画面の側（<c>Views/FolderOpener.RevealAsync</c>）で行う。</remarks>
    public string? RevealDirectory(ReplayFileRow? row)
    {
        // 行のない所を右クリックしたとき
        if (row is null) return null;
        var target = ReplayFileReveal.For(row);
        FilesNote = target.Note;
        return target.Directory;
    }

    partial void OnPageChanged(DetailPage value)
    {
        // 戻る・進むで移ったときは履歴に足さない
        if (!_restoringPage)
        {
            PushPageHistory(value);
            OnPropertyChanged(nameof(CanGoBackInDetail));
            OnPropertyChanged(nameof(CanGoForwardInDetail));
        }
        BuildPages();
        OnPropertyChanged(nameof(IsOverview));
        OnPropertyChanged(nameof(IsHitWindow));
        OnPropertyChanged(nameof(IsTrend));
        OnPropertyChanged(nameof(IsFiles));
        if (value != DetailPage.HitWindow && _hitWindow is not null) _hitWindow.Playing = false;
        if (value == DetailPage.Trend) LoadTrend();
        if (value == DetailPage.HitWindow) LoadHitWindows();
    }

    partial void OnSelectedRowChanged(ReplayDetailRow? value)
    {
        if (value is null) return;
        // 選択を外す。外さないと同じ行をもう一度押しても反応しない
        SetCurrentRound(value);
        SelectedRow = null;
        Page = DetailPage.HitWindow;
    }

    partial void OnSelectedHitWindowChanged(HitWindowChoice? value)
    {
        // 開けなかった被弾窓でも位置は変わるので先に更新する
        NotifyHitWindowNav();
        if (value is null || Layer0Path is null)
        {
            IsHitWindowBodyShown = false;
            HitWindowIncomplete = false;
            return;
        }
        OpenHitWindow(Layer0Path, value);
    }

    /// <summary>被弾窓を開いて盤面を表示する。</summary>
    /// <remarks>ウィンドウを開かない診断（<c>HitWindowNoteDump</c>）も使えるようにLayer 0の場所を引数にしてある。</remarks>
    internal void OpenHitWindow(string layer0Path, HitWindowChoice value)
    {
        if (_hitWindow is null) return;
        if (IsNewScanRunning())
        {
            CloseForNewScan();
            return;
        }
        // 異常終了したときの記録に、どの被弾窓を開いていたかを残す
        Data.CrashLog.Doing = string.Create(CultureInfo.InvariantCulture,
            $"被弾窓を開く session={value.SessionId} window={value.WindowNo} side={value.Side}");
        try
        {
            _hitWindow.Load(layer0Path, value.SessionId, value.WindowNo, value.Side);
            _hitWindow.SetReplayNames(Header?.P1Name, Header?.P2Name);
            HitWindowNote = _roundNote;
            HitWindowIncomplete = false;
            IsHitWindowBodyShown = true;
        }
        catch (HitWindowIncompleteException)
        {
            // 再走査すれば表示できるようになるのでほかの失敗とは別の案内を出す
            _hitWindow.Playing = false;
            IsHitWindowBodyShown = false;
            HitWindowIncomplete = true;
            HitWindowNote = L.T("この被弾窓は記録が欠損しているため表示できません。表示するにはリプレイを再走査してください。");
        }
        catch (Exception ex)
        {
            _hitWindow.Playing = false;
            IsHitWindowBodyShown = false;
            HitWindowIncomplete = false;
            HitWindowNote = L.T("この被弾窓を開けませんでした: {0}", ex.Message);
        }
    }

    // ---- 中の2面 ----

    private HitWindowViewModel? _hitWindow;
    private TimelineViewModel? _trend;
    private long? _trendLoadedSession;
    private long? _windowIndexSession;
    private List<RoundWindows> _roundWindows = [];

    /// <summary>被弾窓と数値推移のViewModelを入れる。<c>ShellViewModel.Create()</c>が呼ぶ。</summary>
    public void AttachPanes(HitWindowViewModel hitWindow, TimelineViewModel trend)
    {
        _hitWindow = hitWindow;
        _trend = trend;
        HitWindowContent = hitWindow;
        TrendContent = trend;
    }

    /// <summary>Layer 0のファイルの場所。ファイルがなければ<c>null</c>。</summary>
    /// <remarks>
    /// <see cref="TrackerDb.Layer0DbPath"/>があれば使い、なければ<c>TH09.Settings.Paths</c>の場所を使う。
    /// <see cref="TrackerDb.Layer0DbPath"/>には起動時に<c>App</c>が本番の場所を入れ、診断が検査用の場所を入れる。
    /// </remarks>
    public static string? Layer0Path
        => TrackerDb.Layer0DbPath is string given
            ? (File.Exists(given) ? given : null)
            : OperatingSystem.IsWindows() && File.Exists(TH09.Settings.Paths.Default.Layer0Db)
                ? TH09.Settings.Paths.Default.Layer0Db : null;

    private void LoadTrend()
    {
        if (_trend is null) return;
        if (Header?.SessionId is not long sid)
        {
            _trend.Clear();
            _trendLoadedSession = null;
            _trend.StatusText = L.T("対応するマッチの記録がないため、数値推移を表示できません（リプレイのみの記録です）。");
            return;
        }
        RoundKey? key = CurrentRound is { RoundNumber: int n } cur ? new RoundKey(cur.StageNumber, n) : null;
        // 読み込みが重いので同じマッチなら読み直さない
        if (_trendLoadedSession == sid)
        {
            // 選んでいるラウンドが変わっていたら合わせる。数値推移の面でラウンドを切り替えた後は選んでいるラウンドが変わるまで動かさない
            if (key is RoundKey k && _trendAlignedRound != CurrentRound!.RoundRecordId)
            {
                _trend.SelectRound(k);
                _trendAlignedRound = CurrentRound.RoundRecordId;
            }
            return;
        }
        if (Layer0Path is not string path)
        {
            _trend.Clear();
            _trendLoadedSession = null;
            _trend.StatusText = L.T("Layer 0が見つかりません。");
            return;
        }
        _trend.Load(path, sid, key);
        // ラウンドを1つも読めなければ次に表示したときに読み直す。記録中のマッチはtickがまだ書かれていないことがある
        _trendLoadedSession = _trend.HasRounds ? sid : null;
        _trendAlignedRound = CurrentRound?.RoundRecordId;
    }

    // ラウンドを並び順で対応づけたことの注記。被弾窓を開いた後も表示する
    private string? _roundNote;

    // 数値推移を最後に合わせたラウンド（rounds.round_record_id）
    private long? _trendAlignedRound;

    /// <summary>選んでいるラウンドの被弾窓の一覧を作り、最初の1本を開く。</summary>
    private void LoadHitWindows()
    {
        HitWindows.Clear();
        SelectedHitWindow = null;
        HitWindowNote = null;
        OnPropertyChanged(nameof(HasHitWindows));
        if (_hitWindow is null) return;
        if (IsNewScanRunning())
        {
            CloseForNewScan();
            return;
        }
        if (CurrentRound is not ReplayDetailRow row)
        {
            HitWindowNote = L.T("「概要」でラウンドの行を押すと、そのラウンドの被弾窓が表示されます。");
            return;
        }
        if (Header?.SessionId is not long sid)
        {
            HitWindowNote = L.T("対応するマッチの記録がないため、被弾窓を表示できません（リプレイのみの記録です）。");
            return;
        }
        if (Layer0Path is not string path)
        {
            HitWindowNote = L.T("Layer 0が見つかりません。");
            return;
        }
        try
        {
            if (_windowIndexSession != sid)
            {
                using var l0 = new AnalysisDb(path);
                _roundWindows = HitWindowIndex.ForSession(l0, sid);
                _windowIndexSession = _roundWindows.Count > 0 ? sid : null;
            }
        }
        catch (Exception ex)
        {
            _roundWindows = [];
            _windowIndexSession = null;
            HitWindowNote = L.T("Layer 0を読み込めませんでした: {0}", ex.Message);
            return;
        }
        if (_roundWindows.Count == 0)
        {
            // 被弾窓がないのではなく、tickの記録がないのでラウンドを区切れない
            HitWindowNote = L.T("Layer 0にこのマッチのtickがありません（session {0}）。", sid);
            return;
        }
        BuildHitWindowChoices(row, pickLast: false);
    }

    /// <summary><paramref name="row"/>の被弾窓の一覧を作り、最初の1本（<paramref name="pickLast"/>なら最後の1本）を開く。</summary>
    private void BuildHitWindowChoices(ReplayDetailRow row, bool pickLast)
    {
        var sid = Header?.SessionId ?? throw new InvalidOperationException("マッチが分からないまま被弾窓を作ろうとした");
        var (match, byIndex) = MatchRound(row);
        if (match is null)
        {
            HitWindowNote = L.T("このラウンド（{0}）に対応する記録がLayer 0にありません（Layer 0のラウンドは{1}本）。",
                                row.LabelText, _roundWindows.Count);
            return;
        }
        // 両サイドが被弾した被弾窓は一覧に2行ある。どちらも同じ「n本目」にするため被弾窓の番号が変わったときに数える
        long prevWindow = long.MinValue;
        int no = 0;
        foreach (var w in match.Windows)
        {
            if (w.WindowNo != prevWindow) { no++; prevWindow = w.WindowNo; }
            HitWindows.Add(new HitWindowChoice(sid, w, no));
        }
        OnPropertyChanged(nameof(HasHitWindows));
        _roundNote = byIndex ? L.T("面番号で特定できなかったため、ラウンドの並び順で対応づけました。") : null;
        HitWindowNote = HitWindows.Count == 0
            ? L.T("このラウンド（{0}）に被弾窓はありません。", row.LabelText)
            : _roundNote;
        if (HitWindows.Count > 0) SelectedHitWindow = HitWindows[pickLast ? HitWindows.Count - 1 : 0];
        // 被弾窓が1本もないと選択が変わらず、移動ボタンが更新されないため
        NotifyHitWindowNav();
    }

    /// <summary>ラウンド表の行に対応するLayer 0のラウンド。並び順で対応づけたときは<c>ByIndex</c>が<c>true</c>。</summary>
    /// <remarks>
    /// 面番号とラウンド番号で探し、見つからないときに限って並び順を使う。
    /// 本体DBとLayer 0でラウンドの数が違うと、並び順では1つずれた記録を開いても気づけないため。
    /// </remarks>
    private (RoundWindows? Match, bool ByIndex) MatchRound(ReplayDetailRow row)
    {
        var found = RoundKeyMatch.IndexOf([.. _roundWindows.Select(w => (w.Stage, w.Round))],
                                          row.StageNumber, row.RoundNumber);
        if (found >= 0) return (_roundWindows[found], false);
        int at = Rows.IndexOf(row);
        return at >= 0 && at < _roundWindows.Count ? (_roundWindows[at], true) : (null, false);
    }

    private void BuildPages()
    {
        (DetailPage Page, string Label)[] defs =
        [
            (DetailPage.Overview, L.T("概要")),
            (DetailPage.Trend, L.T("数値推移")),
            (DetailPage.HitWindow, L.T("被弾窓")),
            (DetailPage.Files, L.T("ファイル場所")),
        ];
        Pages.Clear();
        foreach (var d in defs)
            Pages.Add(new DetailPageButton(d.Page, d.Label) { IsActive = d.Page == Page });
    }
}
