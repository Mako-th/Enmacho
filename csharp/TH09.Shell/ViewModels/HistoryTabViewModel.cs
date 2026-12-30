using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Controls.Selection;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Record;
using TH09.Shell.Data;
using TH09.Shell.Navigation;

namespace TH09.Shell.ViewModels;

/// <summary>履歴の表の見出し1つ。列の定義に並べ替えの状態を付けたもの。</summary>
/// <param name="Column">列の定義。</param>
/// <param name="IsActive">この列で並べ替えているか。</param>
/// <param name="Arrow">並べ替えの向きの印。並べ替えていなければ空。</param>
internal sealed record HistoryHeader(HistoryColumn Column, bool IsActive, string Arrow)
{
    public string Label => L.T(Column.Label);
    public double Width => Column.Width;
    public bool RightAligned => Column.RightAligned;
    /// <summary>並べ替えのキー。<c>null</c>なら押しても並べ替えない。</summary>
    public HistorySortKey? Key => Column.Key;

    /// <summary>見出しの左に空けておく、並べ替えの印の幅。</summary>
    /// <remarks>印が出ていないときも空けておき、押しても見出しの位置が動かないようにする。</remarks>
    public double LeftSeat => Data.SortMark.LeftSeat(RightAligned);

    public double RightSeat => Data.SortMark.RightSeat(RightAligned);
}

/// <summary>「履歴」タブ。1行に1マッチを出し、詳細を開く操作と、削除・整理を受け持つ。</summary>
/// <remarks>
/// リプレイのないマッチも並ぶ。
/// 本体DBへの書き込みは<see cref="HistoryMaintenance"/>に任せ、このクラスは場所とidを渡す。
/// 整理で消さない行（自己ベストを持つマッチと走査由来のマッチ）は<see cref="SessionProtection"/>が判定し、画面では背景を薄く塗る。
/// 複数選択と「クリックで詳細を開く」を両立させるため詳細を開くのは修飾キーなしで1行を選んだときに限る。
/// 自動更新のタイマーは<see cref="Views.HistoryTabView"/>にあり、<see cref="AutoRefresh"/>を呼ぶ。
/// </remarks>
internal sealed partial class HistoryTabViewModel : TabViewModelBase, ISyncsRows
{
    private const string Category = "履歴";

    // ── 文言 ──────────────────

    public const string DeleteConfirmTitle = "マッチ削除";

    /// <summary>削除の確認の本文の後半。前半は<see cref="DeletePrompt"/>が作る。</summary>
    public const string DeleteConfirmTail =
        "\n\n生tick（Layer 0）も同時に削除されます。\nリプレイファイルとリプレイタブの登録は削除されません。";

    public const string DeleteFailedTitle = "削除失敗";

    /// <summary>整理の確認の見出し。ボタンの文字にも使う。</summary>
    public const string PruneTitle = "履歴整理";

    /// <summary>整理の対象がないときの本文。</summary>
    public const string PruneNothingText =
        "削除対象はありません。\n（自己ベストを含むマッチと保持件数以内のマッチは削除されません。）";

    /// <summary>右クリックのメニューで詳細を開く項目の文字。</summary>
    public const string OpenDetailMenuText = "個別詳細表示";

    /// <summary>背景を薄く塗った行の凡例。</summary>
    public const string LegendText = "薄い背景色の行 ＝ 履歴整理で削除されないマッチ（自己ベスト保持・走査由来）";

    /// <summary>削除の確認の本文の前半を作る。</summary>
    public static string DeletePrompt(IReadOnlyList<long> sids)
        => sids.Count > 1
            ? L.T("選択した{0}件のマッチのDB記録を削除しますか？", sids.Count.ToString(CultureInfo.InvariantCulture))
            : L.T("マッチ{0}のDB記録を削除しますか？", sids[0].ToString(CultureInfo.InvariantCulture));

    /// <summary>整理の確認の本文を作る。残す件数が0以下なら無制限の意味になる。</summary>
    public static string PrunePrompt(int keepAbortedReplay, int keepCompleted, int count)
    {
        var aborted = keepAbortedReplay <= 0
            ? L.T("全件") : L.T("最新{0}件", keepAbortedReplay.ToString(CultureInfo.InvariantCulture));
        var completed = keepCompleted <= 0
            ? L.T("全件") : L.T("最新{0}件", keepCompleted.ToString(CultureInfo.InvariantCulture));
        return L.T("中断・リプレイは{0}、完走は{1}を保持し、それより古い{2}件のDB記録を削除します。\n"
                   + "自己ベスト（区間スコア・時間・最終スコア）を含むマッチと走査由来のマッチは削除されません。\n\n実行しますか？",
                   aborted, completed, count.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>右クリックのメニューの削除の文字を作る。</summary>
    public static string DeleteMenuLabel(int n)
        => n > 1 ? L.T("選択{0}件のDB記録削除", n.ToString(CultureInfo.InvariantCulture))
                 : L.T("このマッチのDB記録削除");

    // 本体DBから読んだ全件。表示する行は、絞り込みと並べ替えのたびにこの一覧から作り直す。
    private readonly List<HistoryRow> _all = [];

    // 行や選択をプログラムから変えている間はtrue。選択の変更で詳細が開くのを防ぐ。
    private bool _applying;

    // 整理の確認に出している削除対象のid。「はい」ではこのidを消し、選び直さない。
    private IReadOnlyList<long> _prunePlan = [];

    // 削除の確認を出した時点の選択のid。確認中に選択が変わっても、消す対象は変わらない。
    private IReadOnlyList<long> _deletePlan = [];

    // 自動更新の読み取りが動いている間はtrue。2つ同時に走らせない。
    private bool _autoRefreshBusy;

    // いま表に出している内容のハッシュ。nullならまだ読めていない。
    private string? _lastSignature;

    // 最後にログへ書いた自動更新の失敗。同じ失敗を更新のたびに書かないために持つ。
    private string? _lastAutoRefreshError;

    // いま表に出している内容を読む直前の本体DBの印。同じ印なら読み直しを省く。nullなら必ず読む。
    private string? _lastStamp;

    // Reloadの回数。自動更新の読み取り中に読み直していたら、先に読み始めた古い結果を捨てる。
    private int _reloadCount;

    // 自動更新が本体DBを読んだ回数。診断用。
    private int _autoReads;

    internal int AutoReads => _autoReads;

    /// <summary>自動更新の読み取りの<see cref="Task"/>。診断が完了を待つために使う。</summary>
    internal Task? AutoRefreshReading { get; private set; }

    public HistoryTabViewModel(INavigationService navigation) : base(navigation)
    {
        // ListBoxにも同じRowsを結んであるので選択の番号が画面の行と一致する。
        Selection.Source = Rows;
        Selection.SelectionChanged += (_, _) => OnSelectionChanged();
        Reload();
    }

    public override ShellTab Key => ShellTab.History;
    public override string Title => L.T("履歴");

    public ObservableCollection<HistoryRow> Rows { get; } = [];

    /// <summary>表の見出し。列の定義は<see cref="HistoryColumns"/>。</summary>
    public ObservableCollection<HistoryHeader> Headers { get; } = [];

    /// <summary>表に必要な幅。ウィンドウがこれより狭いと横スクロールが出る。</summary>
    public static double RowsWidth
        => TableSidePadding * 2 + HistoryColumns.All.Sum(c => c.Width);

    // HistoryTabView.axamlの見出しと一覧のPadding="16,0"に合わせる。
    private const double TableSidePadding = 16;

    /// <summary>選択中の行。ListBoxと共有する。</summary>
    public SelectionModel<HistoryRow> Selection { get; } = new() { SingleSelect = false };

    /// <summary>Ctrl・Shift・右ボタンのどれかを伴って押している間は<c>true</c>。Viewが設定する。</summary>
    /// <remarks><c>true</c>の間は1行だけの選択になっても詳細を開かない。</remarks>
    public bool ModifierHeld { get; set; }

    /// <summary>整理で残す件数を返す関数。既定は設定の値を返す。診断が差し替える。</summary>
    public Func<(int KeepAbortedReplay, int KeepCompleted)> RetentionSource { get; set; } = ReadRetention;

    /// <summary>表示種別。保存しないので起動のたびに実プレイへ戻る。</summary>
    [ObservableProperty]
    public partial HistoryKind Kind { get; set; } = HistoryKind.LivePlay;

    /// <summary>リプレイ欄にないマッチだけを表示するか。表示種別と両方を満たす行が残る。</summary>
    [ObservableProperty]
    public partial bool OnlyOutsideReplayTab { get; set; }

    public const string OutsideReplayTabText = "リプレイ欄外のみ";

    /// <summary>本体DBを読めなかった理由。読めていれば<c>null</c>。</summary>
    [ObservableProperty]
    public partial string? StatusText { get; set; }

    /// <summary>削除の確認を表示しているか。</summary>
    [ObservableProperty]
    public partial bool IsDeleteConfirmOpen { get; set; }

    [ObservableProperty]
    public partial string DeleteConfirmText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsPruneConfirmOpen { get; set; }

    [ObservableProperty]
    public partial string PruneConfirmText { get; set; } = "";

    /// <summary>お知らせ（対象なし・失敗）を表示しているか。</summary>
    [ObservableProperty]
    public partial bool IsNoticeOpen { get; set; }

    [ObservableProperty]
    public partial string NoticeTitle { get; set; } = "";

    [ObservableProperty]
    public partial string NoticeText { get; set; } = "";

    /// <summary>最後に消したマッチのid。診断用。</summary>
    public IReadOnlyList<long> LastDeleted { get; private set; } = [];

    public string DeleteConfirmHeader => L.T(DeleteConfirmTitle);

    public string PruneConfirmHeader => L.T(PruneTitle);

    public string PruneButtonText => L.T(PruneTitle);

    public string Legend => L.T(LegendText);

    public string OpenDetailText => L.T(OpenDetailMenuText);

    /// <summary>右クリックのメニューの削除の文字。</summary>
    public string DeleteMenuText => DeleteMenuLabel(Math.Max(1, Selection.Count));

    public bool HasSelection => Selection.Count > 0;

    /// <summary>整理で消さない行の数。絞り込む前の全件から数える。</summary>
    public int ProtectedCount => _all.Count(r => r.IsProtected);

    /// <summary>整理で消さない行の件数の表示。母数は絞り込む前の全件。</summary>
    public string ProtectedText
        => L.T("全{0}件中{1}件", _all.Count.ToString("N0", CultureInfo.InvariantCulture),
               ProtectedCount.ToString("N0", CultureInfo.InvariantCulture));

    public bool IsLive => Kind == HistoryKind.LivePlay;

    public bool IsReplay => Kind == HistoryKind.ReplayPlayback;

    public bool IsAll => Kind == HistoryKind.All;

    /// <summary>表示中の行の件数の表示。母数は絞り込む前の全件。</summary>
    public string CountText
        => L.T("{0}件中{1}件", _all.Count.ToString("N0", CultureInfo.InvariantCulture),
               Rows.Count.ToString("N0", CultureInfo.InvariantCulture));

    private HistorySortKey _sort = HistorySortKey.SessionId;
    private bool _descending = true;

    public HistorySortKey SortKey => _sort;

    public bool SortDescending => _descending;

    // ── 操作 ────────────────────────────────────────────────────────

    [RelayCommand]
    private void ShowLive() => Kind = HistoryKind.LivePlay;

    [RelayCommand]
    private void ShowReplay() => Kind = HistoryKind.ReplayPlayback;

    [RelayCommand]
    private void ShowAll() => Kind = HistoryKind.All;

    /// <summary>押した見出しの列で並べ替える。同じ列をもう一度押すと向きを反転する。</summary>
    [RelayCommand]
    private void SortBy(HistorySortKey? key)
    {
        if (key is not HistorySortKey k) return;
        _descending = _sort == k ? !_descending : DefaultDescending(k);
        _sort = k;
        Apply();
    }

    /// <summary>本体DBを読み直して表に反映する。読めなければ理由を<see cref="StatusText"/>に出す。</summary>
    [RelayCommand]
    private void Reload()
    {
        _reloadCount++;
        _all.Clear();
        StatusText = null;
        _lastSignature = null;
        _lastStamp = null;
        try
        {
            if (!TrackerDb.MainDbExists)
            {
                // 画面には表示言語の文、ログには日本語の文を出す。
                // 場所が決まっていてDBがないのは初めて起動したときの正常な状態なのでエラーにしない。
                // 場所がnullになるのは初期化の誤りなのでエラーにする。
                if (TrackerDb.MainDbPath is null)
                {
                    StatusText = L.T("本体DBの場所が未設定です。");
                    LogSource.Error(Category, "本体DBの場所が未設定です。");
                }
                else
                {
                    StatusText = L.T("本体DBが見つかりません: {0}", TrackerDb.MainDbPath);
                    LogSource.Info(Category, "本体DBが見つかりません: " + TrackerDb.MainDbPath);
                }
            }
            else
            {
                // 印は読む前に取る。読んでいる間に書き込まれても、次の自動更新で印の違いに気づける。
                var stamp = HistoryDbStamp.Read(TrackerDb.MainDbPath!);
                var snap = HistoryQuery.Read(TrackerDb.MainDbPath!);
                _all.AddRange(snap.Rows);
                _lastSignature = snap.Signature;
                _lastStamp = stamp;
                _lastAutoRefreshError = null;
                LogSource.Info(Category, "マッチ"
                    + _all.Count.ToString("N0", CultureInfo.InvariantCulture) + "件を読んだ");
            }
        }
        catch (Exception ex)
        {
            StatusText = L.T("本体DBを読み込めませんでした: {0}", ex.Message);
            LogSource.Error(Category, LogSource.Describe(ex));
        }
        Apply(inPlace: true);
    }

    /// <summary>本体DBが変わっていれば読み直して表に反映する。Viewが2秒ごとに呼ぶ。</summary>
    /// <remarks>
    /// 監視の子プロセスの書き込みでロック待ちになりうるので本体DBはUIスレッドの外で読む。
    /// 確認やお知らせの表示中は動かない。表が変わると、確認中の選択や削除対象とずれるため。
    /// 本体DBの印（<see cref="HistoryDbStamp"/>）が前回と同じなら読まない。
    /// 詳細は開かない。
    /// </remarks>
    public void AutoRefresh()
    {
        if (_autoRefreshBusy) return;
        if (IsDeleteConfirmOpen || IsPruneConfirmOpen || IsNoticeOpen) return;
        if (TrackerDb.MainDbPath is not string main || !TrackerDb.MainDbExists) return;

        _autoRefreshBusy = true;
        var known = _lastStamp;
        int reloads = _reloadCount;
        AutoRefreshReading = Task.Run(() =>
        {
            string? stamp = null;
            HistorySnapshot? snapshot = null;
            Exception? error = null;
            try
            {
                stamp = HistoryDbStamp.Read(main);
                if (stamp is not null && stamp == known)
                {
                    Dispatcher.UIThread.Post(() => _autoRefreshBusy = false);
                    return;
                }
                Interlocked.Increment(ref _autoReads);
                snapshot = HistoryQuery.Read(main);
            }
            catch (Exception ex) { error = ex; }
            Dispatcher.UIThread.Post(() => ApplyAutoRefresh(snapshot, error, stamp, reloads));
        });
    }

    /// <summary><see cref="AutoRefresh"/>が読んだ結果を表に反映する。UIスレッドで呼ぶ。</summary>
    /// <remarks>内容のハッシュが前回と同じなら<see cref="Rows"/>を変えない。</remarks>
    private void ApplyAutoRefresh(HistorySnapshot? snapshot, Exception? error, string? stamp, int reloads)
    {
        _autoRefreshBusy = false;
        // 読んでいる間に削除などで読み直していたら、消したマッチが戻らないように捨てる。
        if (reloads != _reloadCount) return;
        if (error is not null)
        {
            // 表は前の内容のまま残す。
            var msg = LogSource.Describe(error);
            if (msg != _lastAutoRefreshError)
            {
                _lastAutoRefreshError = msg;
                LogSource.Error(Category, "[自動更新] " + msg);
            }
            return;
        }
        if (snapshot is not { } snap) return;
        _lastAutoRefreshError = null;
        // 読んでいる間に確認やお知らせが開いていたら反映しない。
        if (IsDeleteConfirmOpen || IsPruneConfirmOpen || IsNoticeOpen) return;
        StatusText = null;
        _lastStamp = stamp;
        if (snap.Signature == _lastSignature) return;
        _lastSignature = snap.Signature;

        _all.Clear();
        _all.AddRange(snap.Rows);
        Apply(inPlace: true);
    }

    // 確認かお知らせを表示しているか。表示中もキー入力は一覧に届くので操作を受ける側で断る。
    private bool IsOverlayOpen => IsDeleteConfirmOpen || IsPruneConfirmOpen || IsNoticeOpen;

    /// <summary>表示中の行を全部選ぶ（Ctrl+A）。詳細は開かない。</summary>
    [RelayCommand]
    private void SelectAll()
    {
        if (IsOverlayOpen) return;
        _applying = true;
        Selection.SelectAll();
        _applying = false;
        NotifySelection();
    }

    /// <summary>選択中の行の詳細を開く。</summary>
    [RelayCommand]
    private void OpenSelected()
    {
        if (Selection.SelectedItem is not HistoryRow row) return;
        OpenDetail(row);
    }

    /// <summary>選択中のマッチの削除の確認を出す。まだ消さない。</summary>
    [RelayCommand]
    private void RequestDelete()
    {
        if (IsOverlayOpen) return;
        var ids = SelectedIds();
        if (ids.Count == 0) return;
        // 「はい」を押しても断られる状態なら確認を出す前に断る。
        if (Refused(DeleteFailedTitle) || RefusedRecording(DeleteFailedTitle, ids)) return;
        _deletePlan = ids;
        DeleteConfirmText = DeletePrompt(ids) + L.T(DeleteConfirmTail);
        IsDeleteConfirmOpen = true;
    }

    /// <summary>削除・整理を断る条件の判定。リプレイタブと同じインスタンスを共有する。</summary>
    /// <remarks>既定のインスタンスはLayer 0を縮めている最中かどうかを判定できない。診断と自己検査の単体用。</remarks>
    internal DestructiveGate Gate { get; set; } = new();

    // 削除・整理を断る状態かどうかを返す。断るときは理由を出す。
    private bool Refused(string title) => Refused(title, Gate.Refusal());

    // 監視が記録中のマッチを含むなら断る。消すと監視の書き込みが失敗して止まる。
    private bool RefusedRecording(string title, IReadOnlyList<long> ids)
        => Refused(title, Gate.RecordingRefusal(_all.Any(r => r.IsRecordless && ids.Contains(r.SessionId))));

    // titleとwhyは日本語の原文で受け取る。ログには原文、お知らせには表示言語の文を出す。
    private bool Refused(string title, string? why)
    {
        if (why is null) return false;
        LogSource.Warn(Category, "[GUI] " + title + ": " + why);
        ShowNotice(L.T(title), L.T(why));
        return true;
    }

    /// <summary>削除の確認の「いいえ」。</summary>
    [RelayCommand]
    private void CancelDelete()
    {
        IsDeleteConfirmOpen = false;
        _deletePlan = [];
    }

    /// <summary>削除の確認の「はい」。確認に出したマッチを消す。</summary>
    [RelayCommand]
    private void ConfirmDelete()
    {
        IsDeleteConfirmOpen = false;
        var ids = _deletePlan;
        _deletePlan = [];
        if (ids.Count == 0) return;
        // 確認を出している間に走査やLayer 0の縮小が始まることがある。
        if (Refused(DeleteFailedTitle)) return;
        var deleted = false;
        try
        {
            Delete(ids);
            deleted = true;
            LogSource.Info(Category, "[GUI] マッチ削除: "
                + ids.Count.ToString(CultureInfo.InvariantCulture) + "件");
        }
        catch (RecordingSessionException)
        {
            // 確認を出している間に記録が始まった。1件も消えていない。
            Refused(DeleteFailedTitle, DestructiveGate.BlockedByRecording);
        }
        catch (Exception ex)
        {
            LogSource.Error(Category, DeleteFailedTitle + ": " + LogSource.Describe(ex));
            ShowNotice(L.T(DeleteFailedTitle), FailureReason.Of(ex));
        }
        Reload();
        if (deleted) DbEdited?.Invoke();
    }

    /// <summary>削除・整理で本体DBが変わったときに発生する。消せなかったときは発生しない。</summary>
    /// <remarks><c>ShellViewModel</c>が受けて、ほかのタブ（<see cref="IReloadsOnDbUpdate"/>）に読み直させる。</remarks>
    internal event Action? DbEdited;

    /// <summary>整理の対象を選んで確認を出す。まだ消さない。対象がなければお知らせを出す。</summary>
    [RelayCommand]
    private void RequestPrune()
    {
        if (Refused(PruneTitle)) return;
        if (TrackerDb.MainDbPath is not string main || !TrackerDb.MainDbExists)
        {
            ShowNotice(L.T(PruneTitle), StatusText ?? L.T("本体DBの場所が未設定です。"));
            return;
        }
        var (keepA, keepC) = RetentionSource();
        PrunePlan plan;
        try
        {
            plan = HistoryMaintenance.Plan(main, keepA, keepC);
        }
        catch (Exception ex)
        {
            LogSource.Error(Category, PruneTitle + ": " + LogSource.Describe(ex));
            ShowNotice(L.T(PruneTitle), ex.Message);
            return;
        }
        if (plan.ToDelete.Count == 0)
        {
            ShowNotice(L.T(PruneTitle), L.T(PruneNothingText));
            return;
        }
        _prunePlan = plan.ToDelete;
        PruneConfirmText = PrunePrompt(keepA, keepC, plan.ToDelete.Count);
        IsPruneConfirmOpen = true;
    }

    /// <summary>整理の確認の「いいえ」。</summary>
    [RelayCommand]
    private void CancelPrune()
    {
        IsPruneConfirmOpen = false;
        _prunePlan = [];
    }

    /// <summary>整理の確認の「はい」。確認に出した対象を消す。</summary>
    [RelayCommand]
    private void ConfirmPrune()
    {
        IsPruneConfirmOpen = false;
        var ids = _prunePlan;
        _prunePlan = [];
        if (ids.Count == 0) return;
        if (Refused(PruneTitle)) return;
        var deleted = false;
        try
        {
            Delete(ids);
            deleted = true;
            LogSource.Info(Category, "[GUI] 履歴整理: "
                + ids.Count.ToString(CultureInfo.InvariantCulture) + "件削除");
        }
        catch (RecordingSessionException)
        {
            Refused(PruneTitle, DestructiveGate.BlockedByRecording);
        }
        catch (Exception ex)
        {
            LogSource.Error(Category, PruneTitle + ": " + LogSource.Describe(ex));
            ShowNotice(L.T(PruneTitle), FailureReason.Of(ex));
        }
        Reload();
        if (deleted) DbEdited?.Invoke();
    }

    [RelayCommand]
    private void CloseNotice() => IsNoticeOpen = false;

    /// <summary>右クリックした行が選択に入っていなければその行だけの選択に変える。</summary>
    public void EnsureSelected(HistoryRow row)
    {
        var index = Rows.IndexOf(row);
        if (index < 0 || Selection.IsSelected(index)) return;
        _applying = true;
        Selection.Clear();
        Selection.Select(index);
        _applying = false;
        NotifySelection();
    }

    // ── 中身 ────────────────────────────────────────────────────────

    partial void OnKindChanged(HistoryKind value)
    {
        OnPropertyChanged(nameof(IsLive));
        OnPropertyChanged(nameof(IsReplay));
        OnPropertyChanged(nameof(IsAll));
        Apply();
    }

    partial void OnOnlyOutsideReplayTabChanged(bool value) => Apply();

    public string OutsideReplayTabLabel => L.T(OutsideReplayTabText);

    /// <summary>選択が変わったときの処理。修飾キーなしで1行だけの選択になったら詳細を開く。</summary>
    private void OnSelectionChanged()
    {
        if (_applying) return;
        NotifySelection();
        // 確認やお知らせの下で矢印キーが届いても詳細を開かない。
        if (ModifierHeld || IsOverlayOpen || Selection.Count != 1) return;
        if (Selection.SelectedItem is not HistoryRow row) return;
        OpenDetail(row);
    }

    private void OpenDetail(HistoryRow row)
    {
        // 選択を外しておかないと戻って同じ行を押したときに選択が変わらず、詳細が開かない。
        _applying = true;
        Selection.Clear();
        _applying = false;
        NotifySelection();
        // リプレイのないマッチもあるのでマッチのidで開く。
        Navigation.OpenReplayDetail(ReplayDetailRequest.FromSession(row.SessionId, row.ReplayId));
    }

    private void NotifySelection()
    {
        OnPropertyChanged(nameof(DeleteMenuText));
        OnPropertyChanged(nameof(HasSelection));
    }

    private List<long> SelectedIds() => Selection.SelectedItems.OfType<HistoryRow>().Select(r => r.SessionId).ToList();

    /// <summary>マッチをLayer 0の記録ごと消す。</summary>
    /// <remarks>
    /// Layer 0の場所が未設定なら例外にする。
    /// <see cref="HistoryMaintenance"/>は場所が<c>null</c>なら本体DBだけを消すのでLayer 0に持ち主のない記録が残る。
    /// </remarks>
    private void Delete(IReadOnlyList<long> ids)
    {
        if (TrackerDb.MainDbPath is not string main)
            throw new InvalidOperationException("本体DBの場所が未設定です。");
        if (TrackerDb.Layer0DbPath is not string layer0)
            throw new InvalidOperationException(
                "Layer 0の場所が未設定（TrackerDb.Layer0DbPath）。生tickを消せないので、本体の記録も消しません。");
        var r = HistoryMaintenance.Delete(main, layer0, ids, line => LogSource.Warn(Category, line),
                                          Gate.IsRecording);
        LastDeleted = r.Deleted;
    }

    private void ShowNotice(string title, string text)
    {
        NoticeTitle = title;
        NoticeText = text;
        IsNoticeOpen = true;
    }

    private static (int, int) ReadRetention()
        => OperatingSystem.IsWindows()
            ? (AppSettingsSource.Current.HistoryRetentionAborted, AppSettingsSource.Current.HistoryRetentionCompleted)
            : (ConfigStore.HistoryRetentionAbortedDefault, ConfigStore.HistoryRetentionCompletedDefault);

    public event Action? RowsSyncing;

    public event Action? RowsSynced;

    // 絞り込みと並べ替えを掛けてRowsを作り直す。
    // inPlaceなら行の差分だけを変え、スクロール位置と選択を残す。
    private void Apply(bool inPlace = false)
    {
        if (_applying) return;
        var rows = HistoryQuery.Filter(_all, new HistoryFilter(Kind, OnlyOutsideReplayTab));
        HistoryQuery.Sort(rows, _sort, _descending);
        var keepSelected = inPlace ? new HashSet<long>(SelectedIds()) : [];

        _applying = true;
        if (inPlace)
        {
            RowsSyncing?.Invoke();
            RowSync.SyncRows(Rows, rows, r => r.SessionId, (now, read) => now.SameAs(read));
            // 差し替えた行は選択から外れるので選び直す。
            for (var i = 0; i < Rows.Count; i++)
                if (keepSelected.Contains(Rows[i].SessionId)) Selection.Select(i);
            RowsSynced?.Invoke();
        }
        else
        {
            Selection.Clear();
            Rows.Clear();
            foreach (var r in rows) Rows.Add(r);
        }
        _applying = false;

        BuildHeaders();
        NotifySelection();
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(ProtectedCount));
        OnPropertyChanged(nameof(ProtectedText));
        OnPropertyChanged(nameof(SortKey));
        OnPropertyChanged(nameof(SortDescending));
    }

    private void BuildHeaders()
    {
        Headers.Clear();
        foreach (var col in HistoryColumns.All)
        {
            var active = col.Key == _sort;
            Headers.Add(new HistoryHeader(col, active,
                                          Data.SortMark.Of(active, _descending)));
        }
    }

    /// <summary>その列を最初に押したときに降順にするか。数・日時・リプレイの有無は降順から始める。</summary>
    private static bool DefaultDescending(HistorySortKey key) => key switch
    {
        HistorySortKey.SessionId or HistorySortKey.StartedAt or HistorySortKey.Lives
            or HistorySortKey.Score or HistorySortKey.Time or HistorySortKey.HasReplay => true,
        _ => false,
    };
}
