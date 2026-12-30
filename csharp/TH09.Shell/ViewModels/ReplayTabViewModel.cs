using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Shell.Data;
using TH09.Shell.Navigation;
// using TH09.Record; とは書かず、使う型を1つずつ指定する。Shell.Dataの同じ名前の型と混ざるのを防ぐため
using ExcludedReplayEntry = TH09.Settings.ExcludedReplayEntry;
using HitWindowPrune = TH09.Record.HitWindowPrune;
using HitWindowPruneDescription = TH09.Record.HitWindowPruneDescription;
using HitWindowPruneResult = TH09.Record.HitWindowPruneResult;
using Layer0CompactOutcome = TH09.Record.Layer0CompactOutcome;
using Layer0CompactResult = TH09.Record.Layer0CompactResult;
using ReplayDeleteResult = TH09.Record.ReplayDeleteResult;
using ReplayDescribeRow = TH09.Record.ReplayDescribeRow;
using ReplayDescription = TH09.Record.ReplayDescription;
using ReplayMaintenance = TH09.Record.ReplayMaintenance;
using ReplayOwnershipResult = TH09.Record.ReplayOwnershipResult;

namespace TH09.Shell.ViewModels;

/// <summary>絞り込みの選択肢1つ。</summary>
/// <param name="Label">画面に出す文字。</param>
/// <param name="Value">絞り込む値。<c>null</c> = すべて。文字の「すべて」で判定すると文言を変えたときに絞り込めなくなる。</param>
internal sealed record FilterOption(string Label, int? Value);

/// <summary>プレイヤー名の選択肢1つ。<paramref name="Value"/>が<c>null</c>なら「すべて」。</summary>
internal sealed record NameOption(string Label, string? Value);

/// <summary>右クリックの「エクスプローラーで表示」の下に並べる置き場所1つ。</summary>
/// <remarks>フォルダを開くにはウィンドウが要るのでコマンドは持たない。画面（<c>ReplayTabView</c>）が<c>Click</c>を受けて<see cref="ReplayTabViewModel.RevealDirectory"/>に渡す。</remarks>
/// <param name="Label">メニューに出す文字。</param>
/// <param name="Directory">選んだら開くフォルダ。</param>
internal sealed record RevealChoice(string Label, string Directory);

/// <summary>表の見出し1つ。</summary>
/// <param name="Column">列。</param>
/// <param name="IsActive">この列で並べ替えているか。</param>
/// <param name="Arrow">並べ替えの向きの印。この列で並べ替えていなければ空。</param>
internal sealed record ReplayHeader(ReplayColumn Column, bool IsActive, string Arrow)
{
    /// <summary>画面の言語の見出し。<see cref="ReplayColumn.Label"/>は翻訳の鍵になる日本語。</summary>
    public string Label => Column.Ctx is null ? L.T(Column.Label) : L.T(Column.Label, ctx: Column.Ctx);
    public double Width => Column.Width;
    public bool RightAligned => Column.RightAligned;
    /// <summary>並べ替えの鍵。<c>null</c>なら押しても何もしない。</summary>
    public ReplaySortKey? Key => Column.Key;

    /// <summary>並べ替えの印のために左に空ける幅。印がないときも空けておき、押したときに見出しが動かないようにする。</summary>
    public double LeftSeat => Data.SortMark.LeftSeat(RightAligned);

    public double RightSeat => Data.SortMark.RightSeat(RightAligned);
}

/// <summary>「リプレイ」タブ。登録したリプレイの一覧から1本を探して詳細ビューを開く。</summary>
/// <remarks>
/// Story/ExtraとMatchで表を切り替える。列が違うので並べ替えと難易度の絞り込みは区分ごとに覚える。
/// 右クリックのメニューで、所有の変更・記録の削除・被弾窓の削除ができる。
/// </remarks>
internal sealed partial class ReplayTabViewModel : TabViewModelBase, IReloadsOnDbUpdate, ISyncsRows
{
    // 読み込んだすべての行。絞り込みと並べ替えはこの一覧から作り直す
    private readonly List<ReplayListRow> _all = [];

    // 一覧や選択肢を作り直している間はtrue。選択が変わるたびに絞り込みが動くのを防ぐ
    private bool _applying;

    private ReplayListRow? _contextRow;

    // 選んでいる難易度（区分ごと）
    private int? _storyDifficulty;
    private int? _matchDifficulty;

    // 今後登録しないリプレイを設定ファイルに書く関数
    private readonly Func<IReadOnlyList<ExcludedReplayEntry>, ExcludedSaveResult> _saveExcluded;

    /// <param name="navigation">画面の移動。</param>
    /// <param name="saveExcluded">今後登録しないリプレイを設定ファイルに書く関数。<c>null</c>なら<see cref="ExcludedReplaysSave.Add"/>。設定ファイルに書けないときは記録を消さないことを、診断が差し替えて検証する。</param>
    public ReplayTabViewModel(INavigationService navigation,
                              Func<IReadOnlyList<ExcludedReplayEntry>, ExcludedSaveResult>? saveExcluded = null)
        : base(navigation)
    {
        _saveExcluded = saveExcluded ?? SaveExcludedForReal;
        Gate = new DestructiveGate { IsCompacting = () => IsCompacting };
        // 起動時に1度読む。タブを表示するたびには読まない
        Reload();
    }

    public override ShellTab Key => ShellTab.Replay;
    public override string Title => L.T("リプレイ");

    public ObservableCollection<ReplayListRow> Rows { get; } = [];

    [ObservableProperty]
    public partial bool IsMatch { get; set; }

    /// <summary>他人のリプレイも表示するか。</summary>
    [ObservableProperty]
    public partial bool IncludeForeign { get; set; } = true;

    /// <summary>一覧を読めなかった理由。読めていれば<c>null</c>。</summary>
    [ObservableProperty]
    public partial string? StatusText { get; set; }

    /// <summary>選択中の行。左クリックで選ぶと詳細ビューを開く。</summary>
    [ObservableProperty]
    public partial ReplayListRow? SelectedRow { get; set; }

    /// <summary>右ボタンが押されているか。画面が押した瞬間に入れる。</summary>
    /// <remarks>ListBoxは右クリックでも行を選択するので詳細ビューを開いてよい選択かを見分けるのに使う。</remarks>
    public bool ContextHeld
    {
        get => _contextHeld;
        set
        {
            _contextHeld = value;
            // 前に右クリックした行を捨てる。行の上で押したなら、この直後にListBoxが行を選択して入れ直される
            if (value) ContextRow = null;
        }
    }

    private bool _contextHeld;

    /// <summary>右クリックした行。メニューの対象になる。行のない所を右クリックしたときは<c>null</c>。</summary>
    /// <remarks>行の選択はすぐに外すので別に覚えておく。</remarks>
    public ReplayListRow? ContextRow
    {
        get => _contextRow;
        private set
        {
            if (ReferenceEquals(_contextRow, value)) return;
            _contextRow = value;
            // 置き場所は一覧を読むときにすべての行の分を読まず、右クリックした行の分を読む
            RebuildRevealOptions(value);
            OnPropertyChanged(nameof(HasContextRow));
            NotifyTargetChanged();
        }
    }

    public bool HasContextRow => _contextRow is not null;

    // ── チェックとメニューの対象 ──
    // メニューの対象はチェックした行。1つもチェックしていなければ右クリックした行

    // チェックした行のreplay_id。行は読み直すたびに作り直されるので行ではなくこの集合に覚える。絞り込みで隠れた行の分も残る
    private readonly HashSet<long> _checked = [];

    /// <summary>行の左端のチェックの上で左ボタンが押されているか。画面が押した瞬間に入れる。</summary>
    /// <remarks>ListBoxはチェックを押しても行を選択するので詳細ビューを開いてよい選択かを見分けるのに使う。</remarks>
    public bool CheckHeld { get; set; }

    public int CheckedCount => _checked.Count;

    public string CheckedCountText => ReplayOwnText.CheckedCount(_checked.Count);

    public bool HasChecked => _checked.Count > 0;

    /// <summary>表示中の行がすべてチェック済みか。行がなければ<c>false</c>。</summary>
    public bool AllShownChecked => Rows.Count > 0 && Rows.All(r => _checked.Contains(r.ReplayId));

    /// <summary>表示中の行をすべてチェックする。すべてチェック済みなら外す。絞り込みで隠れている行は変えない。</summary>
    [RelayCommand]
    private void ToggleAllShown()
    {
        var all = AllShownChecked;
        foreach (var r in Rows)
        {
            if (all) _checked.Remove(r.ReplayId); else _checked.Add(r.ReplayId);
            r.SetCheckedFromSet(!all);
        }
        NotifyChecksChanged();
    }

    /// <summary>すべてのチェックを外す。絞り込みで隠れている行の分も外す。</summary>
    [RelayCommand]
    private void ClearChecks()
    {
        _checked.Clear();
        foreach (var r in Rows) r.SetCheckedFromSet(false);
        NotifyChecksChanged();
    }

    private void OnRowToggled(ReplayListRow row, bool value)
    {
        if (value) _checked.Add(row.ReplayId); else _checked.Remove(row.ReplayId);
        NotifyChecksChanged();
    }

    private void NotifyChecksChanged()
    {
        OnPropertyChanged(nameof(CheckedCount));
        OnPropertyChanged(nameof(CheckedCountText));
        OnPropertyChanged(nameof(HasChecked));
        OnPropertyChanged(nameof(AllShownChecked));
        NotifyTargetChanged();
    }

    /// <summary>メニューの対象になる行。</summary>
    public IReadOnlyList<ReplayListRow> TargetRows()
    {
        if (_checked.Count > 0) return [.. _all.Where(r => _checked.Contains(r.ReplayId))];
        return _contextRow is null ? [] : [_contextRow];
    }

    public int TargetCount => _checked.Count > 0 ? _checked.Count : (_contextRow is null ? 0 : 1);

    public bool HasTarget => TargetCount > 0;

    /// <summary>メニューの先頭に出す文。対象の件数と、チェックと右クリックのどちらで選んだか。</summary>
    public string TargetLineText
        => TargetCount == 0 ? L.T(ReplayOwnLabels.NoTarget)
                            : ReplayOwnText.TargetLine(TargetCount, _checked.Count > 0);

    public string DeleteMenuText => ReplayOwnText.DeleteMenu(TargetCount);

    public string DeleteWindowsMenuText => ReplayOwnText.DeleteWindowsMenu(TargetCount);

    // メニューに今の所有の印を付けるための行。対象が複数なら印を付けないのでnull
    private ReplayListRow? MarkRow => TargetCount == 1 ? TargetRows()[0] : null;

    private void NotifyTargetChanged()
    {
        OnPropertyChanged(nameof(TargetCount));
        OnPropertyChanged(nameof(HasTarget));
        OnPropertyChanged(nameof(TargetLineText));
        OnPropertyChanged(nameof(DeleteMenuText));
        OnPropertyChanged(nameof(DeleteWindowsMenuText));
        OnPropertyChanged(nameof(OwnIsAuto));
        OnPropertyChanged(nameof(OwnIsForeign));
        OnPropertyChanged(nameof(OwnIsP1));
        OnPropertyChanged(nameof(OwnIsP2));
        OnPropertyChanged(nameof(OwnAutoText));
        OnPropertyChanged(nameof(OwnForeignText));
        OnPropertyChanged(nameof(OwnP1Text));
        OnPropertyChanged(nameof(OwnP2Text));
    }

    /// <summary>所有が自動判定か。対象が1行のときに限る。</summary>
    public bool OwnIsAuto => MarkRow is { OwnOverride: null };

    public bool OwnIsForeign => MarkRow?.OwnOverride == TH09.Record.ReplayOwnership.Foreign;

    public bool OwnIsP1 => MarkRow?.OwnOverride == TH09.Record.ReplayOwnership.OwnP1;

    public bool OwnIsP2 => MarkRow?.OwnOverride == TH09.Record.ReplayOwnership.OwnP2;

    /// <summary>メニューの「自動判定」。今の所有なら印が付く。</summary>
    /// <remarks>印は文字で付ける。<c>ToggleType="Radio"</c>を使うと押した瞬間に印が動き、書き換えに失敗しても選ばれたように見える。</remarks>
    public string OwnAutoText => ReplayOwnLabels.Item(L.T(ReplayOwnLabels.Auto), OwnIsAuto);

    /// <summary>メニューの「自分指定」。印は付かないが、文字の位置をほかの項目とそろえる。</summary>
    public string MarkOwnText => ReplayOwnLabels.Item(L.T(ReplayOwnLabels.MarkOwn), false);

    public string OwnForeignText => ReplayOwnLabels.Item(L.T(ReplayOwnLabels.Foreign), OwnIsForeign);

    public string OwnP1Text => ReplayOwnLabels.Item(L.T(ReplayOwnLabels.OwnP1), OwnIsP1);

    public string OwnP2Text => ReplayOwnLabels.Item(L.T(ReplayOwnLabels.OwnP2), OwnIsP2);

    /// <summary>所有の変更と削除の結果を出す1行。</summary>
    [ObservableProperty]
    public partial string? OwnNote { get; set; }

    /// <summary>置き場所を開けなかった理由。</summary>
    [ObservableProperty]
    public partial string? RevealNote { get; set; }

    /// <summary>「エクスプローラーで表示」の下に並べる置き場所。ファイルが実在する置き場所が2か所以上あるときに入る。</summary>
    /// <remarks>空なら「エクスプローラーで表示」を押したときに直接フォルダを開く。</remarks>
    public ObservableCollection<RevealChoice> RevealOptions { get; } = [];

    /// <summary>今の区分の件数と、絞り込んだ後の件数。</summary>
    public string CountText
    {
        get
        {
            var total = 0;
            foreach (var r in _all) if (SectionOf(r)) total++;
            return L.T("{0}件中{1}件", total.ToString("N0", CultureInfo.InvariantCulture),
                       Rows.Count.ToString("N0", CultureInfo.InvariantCulture));
        }
    }

    // ── 絞り込みの選択肢（Match Mode以外は登録したリプレイにある値を並べる）──

    public ObservableCollection<FilterOption> DifficultyOptions { get; } = [];

    /// <summary>キャラ（Story / Extra。どちら側でもよい）。</summary>
    public ObservableCollection<FilterOption> CharacterOptions { get; } = [];

    /// <summary>1Pキャラ（Match）。</summary>
    public ObservableCollection<FilterOption> P1CharacterOptions { get; } = [];

    /// <summary>2Pキャラ（Match）。</summary>
    public ObservableCollection<FilterOption> P2CharacterOptions { get; } = [];

    /// <summary>Match Mode（人対人 / 人対式 / 式対人 / 式対式）。</summary>
    public ObservableCollection<FilterOption> MatchModeOptions { get; } = [];

    public ObservableCollection<NameOption> PlayerNameOptions { get; } = [];

    [ObservableProperty]
    public partial FilterOption? SelectedDifficulty { get; set; }

    [ObservableProperty]
    public partial FilterOption? SelectedCharacter { get; set; }

    [ObservableProperty]
    public partial FilterOption? SelectedP1Character { get; set; }

    [ObservableProperty]
    public partial FilterOption? SelectedP2Character { get; set; }

    [ObservableProperty]
    public partial FilterOption? SelectedMatchMode { get; set; }

    [ObservableProperty]
    public partial NameOption? SelectedPlayerName { get; set; }

    // ── 列と並べ替え ────────────────────────────────────────────────

    /// <summary>表示中の表の見出し。列は<see cref="ReplayColumns"/>が決める。</summary>
    public ObservableCollection<ReplayHeader> Headers { get; } = [];

    /// <summary>「ラウンドごとの時間」の列を表示するか。Matchの表にある列。</summary>
    public bool ShowRoundTimes => IsMatch;

    // 並べ替え（区分ごと）
    private ReplaySortKey _storySort = ReplaySortKey.DateTime;
    private bool _storyDescending = true;
    private ReplaySortKey _matchSort = ReplaySortKey.DateTime;
    private bool _matchDescending = true;

    public ReplaySortKey SortKey => IsMatch ? _matchSort : _storySort;

    public bool SortDescending => IsMatch ? _matchDescending : _storyDescending;

    // ── 操作 ────────────────────────────────────────────────────────

    [RelayCommand]
    private void ShowStory() => IsMatch = false;

    [RelayCommand]
    private void ShowMatch() => IsMatch = true;

    /// <summary>見出しを押した列で並べ替える。同じ列をもう一度押すと向きが変わる。</summary>
    [RelayCommand]
    private void SortBy(ReplaySortKey? key)
    {
        if (key is not ReplaySortKey k) return;
        if (IsMatch)
        {
            _matchDescending = _matchSort == k ? !_matchDescending : DefaultDescending(k);
            _matchSort = k;
        }
        else
        {
            _storyDescending = _storySort == k ? !_storyDescending : DefaultDescending(k);
            _storySort = k;
        }
        Apply();
    }

    [RelayCommand]
    private void ClearFilters()
    {
        _applying = true;
        IncludeForeign = true;
        // 覚えている難易度も消す。残すと区分を切り替えて戻ったときに難易度の絞り込みが元に戻る
        if (IsMatch) _matchDifficulty = null; else _storyDifficulty = null;
        SelectedDifficulty = DifficultyOptions.FirstOrDefault();
        SelectedCharacter = CharacterOptions.FirstOrDefault();
        SelectedP1Character = P1CharacterOptions.FirstOrDefault();
        SelectedP2Character = P2CharacterOptions.FirstOrDefault();
        SelectedMatchMode = MatchModeOptions.FirstOrDefault();
        SelectedPlayerName = PlayerNameOptions.FirstOrDefault();
        _applying = false;
        Apply();
    }

    [RelayCommand]
    private void Reload()
    {
        // 別スレッドで読んでいる途中の結果はこれから読む内容より古いので使わせない
        _readGeneration++;
        var rows = new List<ReplayListRow>();
        string? failure = null;
        try
        {
            if (!TrackerDb.MainDbExists)
            {
                failure = TrackerDb.MainDbPath is null
                    ? L.T("本体DBの場所が未設定です。")
                    : L.T("本体DBが見つかりません: {0}", TrackerDb.MainDbPath);
            }
            else
            {
                using var db = TrackerDb.OpenMainDb();
                rows = ReplayListQuery.LoadAll(db);
            }
        }
        catch (Exception ex)
        {
            failure = L.T("本体DBを読み込めませんでした: {0}", ex.Message);
        }
        RebuildKeepingFilters(() => ReplaceAll(rows, failure), inPlace: false);
        NotifyChecksChanged();
    }

    // すべての行と選択肢を入れ替える。一覧からなくなった行のチェックは捨てる
    private void ReplaceAll(IReadOnlyList<ReplayListRow> rows, string? status)
    {
        _all.Clear();
        _all.AddRange(rows);
        StatusText = status;
        var alive = new HashSet<long>(_all.Select(r => r.ReplayId));
        _checked.RemoveWhere(id => !alive.Contains(id));
        BuildOptions();
    }

    // ── 中身 ────────────────────────────────────────────────────────

    partial void OnIsMatchChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowRoundTimes));
        // 難易度の選択肢は区分で違う（ExtraはStory/Extraにしかない）
        BuildDifficultyOptions();
        Apply();
    }

    partial void OnIncludeForeignChanged(bool value) => Apply();

    partial void OnSelectedDifficultyChanged(FilterOption? value)
    {
        // 区分ごとに覚える。_applyingの間の変更は選択肢の作り直しによるものなので覚えない
        if (!_applying)
        {
            if (IsMatch) _matchDifficulty = value?.Value;
            else _storyDifficulty = value?.Value;
        }
        Apply();
    }
    partial void OnSelectedCharacterChanged(FilterOption? value) => Apply();
    partial void OnSelectedP1CharacterChanged(FilterOption? value) => Apply();
    partial void OnSelectedP2CharacterChanged(FilterOption? value) => Apply();
    partial void OnSelectedMatchModeChanged(FilterOption? value) => Apply();
    partial void OnSelectedPlayerNameChanged(NameOption? value) => Apply();

    partial void OnSelectedRowChanged(ReplayListRow? value)
    {
        if (value is null || _applying) return;
        var row = value;
        // 選択を外す。外さないと同じ行をもう一度押しても反応しない
        _applying = true;
        SelectedRow = null;
        _applying = false;
        // チェックを押したとき
        if (CheckHeld) return;
        // 右クリックしたとき
        if (ContextHeld) { ContextRow = row; return; }
        ContextRow = null;
        // マッチの記録がないリプレイもあるのでリプレイの番号で開く
        Navigation.OpenReplayDetail(ReplayDetailRequest.FromReplay(row.ReplayId, row.SessionId));
    }

    /// <summary>エクスプローラーで開くフォルダを返す。開けないときは理由を<see cref="RevealNote"/>に出して<c>null</c>を返す。</summary>
    /// <remarks>置き場所が2か所以上あるときはメニューから選ぶので<paramref name="chosenDirectory"/>がなければ何もしない。</remarks>
    public string? RevealDirectory(ReplayListRow? row, string? chosenDirectory = null)
    {
        if (chosenDirectory is not null)
        {
            RevealNote = null;
            return chosenDirectory;
        }
        // 行のない所を右クリックしたとき
        if (row is null) return null;
        var candidates = LoadRevealCandidates(row.ReplayId);
        if (candidates.Count >= 2)
        {
            RevealNote = null;
            return null;
        }
        // 一覧に出ている置き場所（row.FullPath）のファイルが消えていて、別の置き場所に残っていることがある
        var target = candidates.Count == 1
            ? new RevealTarget(candidates[0].Directory, null)
            // どこにも残っていなければ一覧に出ている置き場所について理由を作る
            : ReplayFileReveal.For(row.FullPath);
        RevealNote = target.Note;
        return target.Directory;
    }

    /// <summary>右クリックした行の置き場所で<see cref="RevealOptions"/>を作り直す。2か所未満なら空にする。</summary>
    private void RebuildRevealOptions(ReplayListRow? row)
    {
        RevealOptions.Clear();
        if (row is null) return;
        var candidates = LoadRevealCandidates(row.ReplayId);
        if (candidates.Count < 2) return;
        foreach (var c in candidates) RevealOptions.Add(new RevealChoice(c.Label, c.Directory));
    }

    /// <summary>リプレイの置き場所（<c>replay_paths</c>）のうち、ファイルが実在するもの。本体DBを読めなければ空。</summary>
    /// <remarks>マッチの番号は渡さない。渡すと同じマッチに結びついた別のリプレイの置き場所も返る。</remarks>
    private static IReadOnlyList<ReplayFileReveal.RevealCandidate> LoadRevealCandidates(long replayId)
    {
        if (!TrackerDb.MainDbExists) return [];
        try
        {
            using var db = TrackerDb.OpenMainDb();
            var rows = ReplayDetailQuery.LoadFiles(db, replayId, sessionId: null);
            return ReplayFileReveal.Candidates(rows);
        }
        catch
        {
            return [];
        }
    }

    // ── 所有の変更 ──

    /// <summary>自動判定に戻す（<c>own_override</c>を<c>NULL</c>にする）。</summary>
    [RelayCommand]
    private void SetOwnAuto() => ApplyOwnOverride(null, ReplayOwnLabels.Auto);

    [RelayCommand]
    private void SetOwnForeign()
        => ApplyOwnOverride(TH09.Record.ReplayOwnership.Foreign, ReplayOwnLabels.Foreign);

    [RelayCommand]
    private void SetOwnP1()
        => ApplyOwnOverride(TH09.Record.ReplayOwnership.OwnP1, ReplayOwnLabels.OwnP1);

    [RelayCommand]
    private void SetOwnP2()
        => ApplyOwnOverride(TH09.Record.ReplayOwnership.OwnP2, ReplayOwnLabels.OwnP2);

    /// <summary>自分のものにする。どちらのサイドが自分かは<c>ReplayOwnership.MarkOwn</c>が決める。1P指定か2P指定の行は変えない。</summary>
    [RelayCommand]
    private void MarkOwn()
        => RunOwnVerb(ReplayOwnLabels.MarkOwn,
                      (main, ids, log) => TH09.Record.ReplayOwnership.MarkOwn(main, ids, log));

    // ── 記録の削除の確認 ──

    // 確認を出した時点の対象。確認を出している間に一覧が読み直されても消す対象が変わらないように覚えておく
    private PendingDelete? _pendingDelete;

    private sealed record PendingDelete(IReadOnlyList<long> Ids, ReplayDescription Description);

    /// <summary>削除の確認（<c>MainWindow.axaml</c>の<c>ReplayDeleteConfirm</c>）を表示しているか。</summary>
    [ObservableProperty]
    public partial bool IsDeleteConfirmOpen { get; set; }

    /// <summary>削除の確認の本文。</summary>
    [ObservableProperty]
    public partial string DeleteConfirmText { get; set; } = "";

    /// <summary>記録を削除する前の確認を出す。記録が既にないときと調べられないときは確認の代わりに理由を出す。</summary>
    /// <remarks>Layer 0の場所が未設定なら削除させない。本体DBの記録だけを消すとLayer 0に持ち主のないtickが残るため。</remarks>
    [RelayCommand]
    private void Delete()
    {
        var ids = TargetRows().Select(t => t.ReplayId).ToList();
        if (ids.Count == 0) return;
        // 走査の途中とLayer 0を縮めている間は消さない
        if (Refused(ReplayOwnLabels.Delete)) return;
        if (TrackerDb.MainDbPath is not string main || !TrackerDb.MainDbExists)
        {
            OwnNote = L.T(ReplayOwnLabels.NoDbDelete);
            return;
        }
        if (TrackerDb.Layer0DbPath is null)
        {
            OwnNote = L.T(ReplayOwnLabels.NoLayer0Delete);
            LogSource.Warn(ReplayOwnLabels.Category, ReplayOwnLabels.Delete + ": " + ReplayOwnLabels.NoLayer0Delete);
            return;
        }
        ReplayDescription d;
        try
        {
            d = ReplayMaintenance.Describe(main, ids);
        }
        catch (Exception ex)
        {
            LogSource.Error(ReplayOwnLabels.Category, ReplayOwnLabels.Delete + ": " + LogSource.Describe(ex));
            OwnNote = L.T("{0}の準備に失敗しました: {1}", L.T(ReplayOwnLabels.Delete), ex.Message);
            return;
        }
        if (d.Rows.Count == 0)
        {
            // 対象の行が、ほかのツールですべて消されていた
            OwnNote = ReplayOwnText.AllMissing(ids.Count);
            LogSource.Warn(ReplayOwnLabels.Category, "[GUI] " + ReplayOwnLabels.Delete + ": " + ReplayOwnLabels.AllMissing(ids.Count));
            ReloadNowInPlace(DbUpdateCause.ReplayEdited);
            return;
        }
        _pendingDelete = new PendingDelete(ids, d);
        DeleteConfirmText = ReplayOwnText.DeleteConfirmText(d.Rows.Count, ReplayOwnText.SessionsLine(d));
        // 元のリプレイは一覧で「・修復」のコピーの行にまとめてあり、コピーの記録を消すと一覧に戻る
        if (TargetRows().Any(t => t.FixedCopy)) DeleteConfirmText += "\n" + L.T(ReplayOwnLabels.FixedCopyReturns);
        IsDeleteConfirmOpen = true;
    }

    /// <summary>記録を消し、今後の一括登録でも登録しないようにする。</summary>
    [RelayCommand]
    private void ConfirmDeleteAndExclude() => RunDelete(exclude: true);

    [RelayCommand]
    private void ConfirmDeleteOnly() => RunDelete(exclude: false);

    /// <summary>削除をやめる。</summary>
    [RelayCommand]
    private void CancelDelete()
    {
        IsDeleteConfirmOpen = false;
        _pendingDelete = null;
    }

    /// <summary>確認した対象の記録を消す。</summary>
    /// <remarks>
    /// 1. <paramref name="exclude"/>なら、今後登録しないリプレイとして設定ファイルに書く。書けなければ消さずに終える。消すと次の一括登録で戻ってくるため
    /// 2. 本体DBとLayer 0から記録を消す
    /// 3. 一覧を読み直し、<see cref="DbEdited"/>でほかの画面に知らせる
    /// 設定ファイルに書く<c>Sha256</c>は確認のときに読んだもの。消した後では読めない。置き場所は画面に出すためのもので、照合には使わない。
    /// </remarks>
    private void RunDelete(bool exclude)
    {
        IsDeleteConfirmOpen = false;
        var pending = _pendingDelete;
        _pendingDelete = null;
        // 画像を撮るために開いた確認には対象がない
        if (pending is null) return;
        // 確認を出している間に走査が始まっていることがある
        if (Refused(ReplayOwnLabels.Delete)) return;
        if (TrackerDb.MainDbPath is not string main || !TrackerDb.MainDbExists)
        {
            OwnNote = L.T(ReplayOwnLabels.NoDbDelete);
            return;
        }
        var d = pending.Description;
        var excludedAdded = 0;
        var excludedAlready = 0;
        if (exclude)
        {
            var stamp = DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
            var entries = d.Rows.Select(r => new ExcludedReplayEntry(r.Sha256, CurrentPathOf(r), stamp)).ToList();
            var save = _saveExcluded(entries);
            if (!save.Saved)
            {
                OwnNote = ReplayOwnText.ExcludeSaveFailed(save.Reason);
                LogSource.Error(ReplayOwnLabels.Category, "[GUI] " + ReplayOwnLabels.Delete + ": "
                                                           + ReplayOwnLabels.ExcludeSaveFailed(save.Reason));
                return;
            }
            excludedAdded = save.Added;
            excludedAlready = save.AlreadyThere;
        }
        ReplayDeleteResult r;
        try
        {
            r = ReplayMaintenance.Delete(main, TrackerDb.Layer0DbPath, pending.Ids,
                                         line => LogSource.Warn(ReplayOwnLabels.Category, line));
        }
        catch (Exception ex)
        {
            LogSource.Error(ReplayOwnLabels.Category, ReplayOwnLabels.Delete + ": " + LogSource.Describe(ex));
            OwnNote = ReplayOwnText.DeleteFailed(FailureReason.Of(ex), exclude && (excludedAdded + excludedAlready) > 0);
            ReloadNowInPlace(DbUpdateCause.ReplayEdited);
            return;
        }
        _checked.ExceptWith(pending.Ids);
        OwnNote = ReplayOwnText.Deleted(pending.Ids.Count, r.ReplayRows, r.Missing.Count,
                                        r.ScanSessions.Deleted.Count, r.GuessedLinksDetached,
                                        exclude ? excludedAdded : null, excludedAlready);
        LogSource.Info(ReplayOwnLabels.Category, "[GUI] " + ReplayOwnLabels.Delete + ": "
                       + ReplayOwnLabels.Deleted(pending.Ids.Count, r.ReplayRows, r.Missing.Count,
                                                 r.ScanSessions.Deleted.Count, r.GuessedLinksDetached,
                                                 exclude ? excludedAdded : null, excludedAlready));
        ReloadNowInPlace(DbUpdateCause.ReplayEdited);
        DbEdited?.Invoke();
    }

    // ── 被弾窓だけ消す ──

    // 確認を出した時点の対象（_pendingDeleteと同じ）
    private HitWindowPruneDescription? _pendingWindows;

    /// <summary>削除してよい状態かの判定。<c>ShellViewModel.Create</c>が履歴タブと同じものを入れる。</summary>
    /// <remarks>入れなければこのアプリの走査が動いていても分からない（診断と自己検査がこのタブを単体で使うとき）。</remarks>
    internal DestructiveGate Gate { get; set; }

    /// <summary>このアプリの走査が動いているか。</summary>
    /// <remarks>値ではなく関数にしてあるのは確認を出した後にもう一度調べるため。</remarks>
    internal Func<bool> IsScanRunning { get => Gate.IsScanRunning; set => Gate.IsScanRunning = value; }

    /// <summary>ほかのプロセスの走査が動いているか。診断が差し替える。</summary>
    internal Func<bool> ScanActiveOutside { get => Gate.ScanActiveOutside; set => Gate.ScanActiveOutside = value; }

    // 削除できない状態かどうかを返す。削除できないときは理由を画面とログに出す
    private bool Refused(string action)
    {
        if (Gate.Refusal() is not { } why) return false;
        OwnNote = L.T(why);
        LogSource.Warn(ReplayOwnLabels.Category, "[GUI] " + action + ": " + why);
        return true;
    }

    /// <summary>被弾窓の削除の確認（<c>MainWindow.axaml</c>の<c>ReplayDeleteWindowsConfirm</c>）を表示しているか。</summary>
    [ObservableProperty]
    public partial bool IsDeleteWindowsConfirmOpen { get; set; }

    /// <summary>被弾窓の削除の確認の本文。</summary>
    [ObservableProperty]
    public partial string DeleteWindowsConfirmText { get; set; } = "";

    /// <summary>被弾窓を削除する前の確認を出す。消せる被弾窓がなければ確認の代わりに理由を出す。</summary>
    [RelayCommand]
    private void DeleteWindows()
    {
        var ids = TargetRows().Select(t => t.ReplayId).ToList();
        if (ids.Count == 0) return;
        if (Refused(ReplayOwnLabels.DeleteWindows)) return;
        if (TrackerDb.MainDbPath is not string main || !TrackerDb.MainDbExists)
        {
            OwnNote = L.T(ReplayOwnLabels.NoDbWindows);
            return;
        }
        if (TrackerDb.Layer0DbPath is not string layer0)
        {
            OwnNote = L.T(ReplayOwnLabels.NoLayer0Windows);
            LogSource.Warn(ReplayOwnLabels.Category, ReplayOwnLabels.DeleteWindows + ": " + ReplayOwnLabels.NoLayer0Windows);
            return;
        }
        HitWindowPruneDescription d;
        try
        {
            d = HitWindowPrune.Describe(main, layer0, ids);
        }
        catch (Exception ex)
        {
            LogSource.Error(ReplayOwnLabels.Category, ReplayOwnLabels.DeleteWindows + ": " + LogSource.Describe(ex));
            OwnNote = L.T("{0}の準備に失敗しました: {1}", L.T(ReplayOwnLabels.DeleteWindows), ex.Message);
            return;
        }
        if (d.ReplayIds.Count == 0)
        {
            OwnNote = ReplayOwnText.AllMissing(ids.Count);
            LogSource.Warn(ReplayOwnLabels.Category, "[GUI] " + ReplayOwnLabels.DeleteWindows + ": " + ReplayOwnLabels.AllMissing(ids.Count));
            ReloadNowInPlace(DbUpdateCause.ReplayEdited);
            return;
        }
        if (d.Windows == 0)
        {
            OwnNote = ReplayOwnText.WindowsNothing(d);
            LogSource.Info(ReplayOwnLabels.Category, "[GUI] " + ReplayOwnLabels.DeleteWindows + ": "
                                                      + ReplayOwnLabels.WindowsNothing(HitWindowPrune.Line(d)));
            return;
        }
        _pendingWindows = d;
        DeleteWindowsConfirmText = ReplayOwnText.DeleteWindowsConfirmText(d);
        IsDeleteWindowsConfirmOpen = true;
    }

    /// <summary>被弾窓の削除をやめる。</summary>
    [RelayCommand]
    private void CancelDeleteWindows()
    {
        IsDeleteWindowsConfirmOpen = false;
        _pendingWindows = null;
    }

    /// <summary>確認した対象の被弾窓をLayer 0から消し、Layer 0を縮める。</summary>
    /// <remarks>本体DBは変わらないので<see cref="DbEdited"/>は発生させない。詳細ビューは開くたびに被弾窓の一覧を読み直す。</remarks>
    [RelayCommand]
    private void ConfirmDeleteWindows()
    {
        IsDeleteWindowsConfirmOpen = false;
        var pending = _pendingWindows;
        _pendingWindows = null;
        // 画像を撮るために開いた確認には対象がない
        if (pending is null) return;
        // 確認を出している間に走査が始まっていることがある
        if (Refused(ReplayOwnLabels.DeleteWindows)) return;
        if (TrackerDb.Layer0DbPath is not string layer0)
        {
            OwnNote = L.T(ReplayOwnLabels.NoLayer0Windows);
            return;
        }
        HitWindowPruneResult r;
        try
        {
            r = HitWindowPrune.Run(layer0, pending);
        }
        catch (Exception ex)
        {
            LogSource.Error(ReplayOwnLabels.Category, ReplayOwnLabels.DeleteWindows + ": " + LogSource.Describe(ex));
            OwnNote = ReplayOwnText.WindowsDeleteFailed(ex.Message);
            return;
        }
        // 画面の言語の文。Layer 0を縮め終わった後の文にも使う
        var deletedShown = ReplayOwnText.WindowsDeleted(pending, pending.Windows, r.Windows, r.DependentRows);
        OwnNote = deletedShown;
        LogSource.Info(ReplayOwnLabels.Category, "[GUI] " + ReplayOwnLabels.DeleteWindows + ": "
                       + ReplayOwnLabels.WindowsDeleted(HitWindowPrune.Line(pending), pending.Windows, r.Windows,
                                                        r.DependentRows));
        // 何も消えていなければ数分かけて縮めても大きさが変わらない
        if (r.Windows == 0 && r.DependentRows == 0) return;
        StartCompact(layer0, deletedShown);
    }

    // ── 被弾窓を消した後にLayer 0を縮める ──

    /// <summary>Layer 0を縮めている最中か。UIスレッドで読み書きする。</summary>
    /// <remarks>縮めている間は履歴とリプレイの削除、走査と監視の開始を断る。<c>VACUUM</c>の間はほかの接続がLayer 0へ書けないため。</remarks>
    internal bool IsCompacting { get; private set; }

    /// <summary>監視が動いているか。<c>ShellViewModel.Create</c>が設定する。</summary>
    /// <remarks>動いていればLayer 0を縮めない。監視はLayer 0へ書き続けるが、<c>VACUUM</c>の間は書けないため。</remarks>
    internal Func<bool> IsMonitorRunning { get; set; } = () => false;

    /// <summary>空き容量を返す関数。<c>null</c>ならドライブの空きを調べる。診断が空き不足を試すために差し替える。</summary>
    internal Func<string, long?>? FreeBytesOf { get; set; }

    /// <summary>縮め始めたときと縮め終わったときに発生する。</summary>
    internal event Action? CompactChanged;

    /// <summary>Layer 0を縮めるタスク。診断が終わりを待つのに使う。</summary>
    internal Task? CompactRunning { get; private set; }

    /// <summary>Layer 0を縮める処理を別スレッドで始める。監視が動いていれば縮めない。</summary>
    /// <remarks>被弾窓は既に消えているので縮められなくても失敗とはせず理由を1行足す。</remarks>
    private void StartCompact(string layer0, string deletedShown)
    {
        if (IsMonitorRunning())
        {
            OwnNote = deletedShown + "\n" + L.T(ReplayOwnLabels.CompactSkippedMonitor);
            LogSource.Info(ReplayOwnLabels.Category, "[GUI] " + ReplayOwnLabels.DeleteWindows + ": "
                                                      + ReplayOwnLabels.CompactSkippedMonitor);
            return;
        }
        IsCompacting = true;
        OwnNote = deletedShown + "\n" + L.T(ReplayOwnLabels.Compacting);
        CompactChanged?.Invoke();
        var freeBytesOf = FreeBytesOf;
        // 数分かかることがあるのでUIスレッドで実行しない
        CompactRunning = Task.Run(() =>
        {
            Layer0CompactResult? result = null;
            Exception? error = null;
            try
            {
                result = HitWindowPrune.Compact(layer0, freeBytesOf);
            }
            catch (Exception ex) { error = ex; }
            Dispatcher.UIThread.Post(() => EndCompact(deletedShown, result, error));
        });
    }

    private void EndCompact(string deletedShown, Layer0CompactResult? result, Exception? error)
    {
        // 例外が出てもフラグを戻す。戻さないと削除も走査も始められなくなる
        try
        {
            EndCompactCore(deletedShown, result, error);
        }
        finally
        {
            IsCompacting = false;
            CompactChanged?.Invoke();
        }
    }

    private void EndCompactCore(string deletedShown, Layer0CompactResult? result, Exception? error)
    {
        string shown;
        if (error is not null || result is null)
        {
            LogSource.Error(ReplayOwnLabels.Category, ReplayOwnLabels.DeleteWindows + ": Layer 0を縮める: "
                                                       + (error is null ? ReplayOwnLabels.NoResult : LogSource.Describe(error)));
            shown = ReplayOwnText.CompactFailed(error?.Message);
        }
        else
        {
            shown = ReplayOwnText.Compact(result);
            LogSource.Info(ReplayOwnLabels.Category, "[GUI] " + ReplayOwnLabels.DeleteWindows + ": "
                                                      + ReplayOwnLabels.Compact(result));
        }
        OwnNote = deletedShown + "\n" + shown;
    }

    // 設定ファイルに書く置き場所。現在の置き場所がなければ先頭のもの、1つもなければ空
    private static string CurrentPathOf(ReplayDescribeRow row)
    {
        foreach (var (path, isCurrent) in row.Paths) if (isCurrent) return path;
        return row.Paths.Count > 0 ? row.Paths[0].Path : "";
    }

    // 設定の型がWindows専用なので分岐する
    private static ExcludedSaveResult SaveExcludedForReal(IReadOnlyList<ExcludedReplayEntry> entries)
        => OperatingSystem.IsWindows()
            ? ExcludedReplaysSave.Add(entries)
            : new ExcludedSaveResult(false, 0, 0, "設定の保存はWindowsでだけ動きます。");

    /// <summary>画像を撮るために仮の行を入れ、先頭から<paramref name="checkedCount"/>件をチェックする。本体DBには書かない。</summary>
    internal void PreviewRowsForShot(IReadOnlyList<ReplayListRow> rows, int checkedCount)
    {
        _all.Clear();
        _all.AddRange(rows);
        StatusText = null;
        _checked.Clear();
        foreach (var r in rows.Take(checkedCount)) _checked.Add(r.ReplayId);
        BuildOptions();
        Apply();
        NotifyChecksChanged();
    }

    /// <summary>画像を撮るために、右クリックした行を指定する。</summary>
    internal void PreviewContextForShot(ReplayListRow? row)
    {
        ContextRow = row;
    }

    /// <summary>画像を撮るために、削除の確認を開閉する。</summary>
    internal void PreviewDeleteConfirmForShot(bool open)
    {
        if (!open)
        {
            IsDeleteConfirmOpen = false;
            return;
        }
        // 仮の行は本体DBにないので本文も仮の内容で作る。
        // _pendingDeleteを入れないので確認のボタンを押しても何も書かない
        var n = Math.Max(1, TargetCount);
        var rows = Enumerable.Range(0, n).Select(i => new ReplayDescribeRow(
            i + 1, new string((char)('a' + i % 6), 64),
            [(@"D:\TH09\replay\th9_" + (i + 1).ToString("00", CultureInfo.InvariantCulture) + ".rpy", true)],
            ScanSessions: 1, GuessedLinks: i == 0 ? 1 : 0)).ToList();
        DeleteConfirmText = ReplayOwnText.DeleteConfirmText(
            n, ReplayOwnText.SessionsLine(new ReplayDescription(rows, [])));
        IsDeleteConfirmOpen = true;
    }

    /// <summary>所有を<paramref name="value"/>に変える。<c>null</c>なら自動判定に戻す。</summary>
    /// <remarks>いつでも元に戻せるので確認は出さない。</remarks>
    private void ApplyOwnOverride(int? value, string label)
        => RunOwnVerb(label, (main, ids, log) =>
            TH09.Record.ReplayOwnership.SetOverride(main, ids, value, log));

    /// <summary>所有を変える5つの操作に共通の処理。</summary>
    /// <remarks>
    /// 本体DBに書くのは<c>TH09.Record.ReplayOwnership</c>。Shellは本体DBに直接書かない。
    /// 対象の一部が本体DBからなくなっていても残りの行は書き換わる。
    /// 所有が変わると絞り込みの結果とプレイヤー名の選択肢も変わるので一覧をすべて読み直す。
    /// 1行でも変わったら<see cref="DbEdited"/>を発生させる。統計の自己ベストなどが変わるため。
    /// </remarks>
    private void RunOwnVerb(string label,
                            Func<string, IReadOnlyList<long>, Action<string>, ReplayOwnershipResult> verb)
    {
        // 行のない所を右クリックしたとき
        var targets = TargetRows();
        if (targets.Count == 0) return;
        var ids = targets.Select(t => t.ReplayId).ToList();
        if (TrackerDb.MainDbPath is not string main || !TrackerDb.MainDbExists)
        {
            OwnNote = L.T(ReplayOwnLabels.NoDb);
            return;
        }
        ReplayOwnershipResult r;
        try
        {
            r = verb(main, ids, line => LogSource.Warn(ReplayOwnLabels.Category, line));
        }
        catch (Exception ex)
        {
            LogSource.Error(ReplayOwnLabels.Category,
                            ReplayOwnLabels.Menu + ": " + LogSource.Describe(ex));
            OwnNote = L.T("{0}に失敗しました: {1}", L.T(ReplayOwnLabels.Menu), FailureReason.Of(ex));
            return;
        }
        // 本体DBにない行か、自分のサイドが決まらない行があれば件数の内訳を出す
        OwnNote = ids.Count == 1 && r.Missing.Count == 0 && r.WithoutSide == 0
            ? ReplayOwnText.Applied(ids[0], label, r.Changed > 0)
            : ReplayOwnText.AppliedMany(ids.Count, label, r.Changed, r.Unchanged, r.Missing.Count, r.WithoutSide);
        LogSource.Info(ReplayOwnLabels.Category,
                       "[GUI] " + label + ": " + ReplayOwnLabels.OwnResultLine(
                           ids.Count, r.Changed, r.Unchanged, r.Missing.Count, r.WithoutSide)
                       + "（replay_id " + string.Join(", ", ids.Take(5).Select(
                           i => i.ToString(CultureInfo.InvariantCulture)))
                       + (ids.Count > 5 ? "ほか" : "") + "）");
        ReloadNowInPlace(DbUpdateCause.ReplayEdited);
        if (r.Changed > 0) DbEdited?.Invoke();
    }

    /// <summary>本体DBが更新されたとき一覧を読み直す。絞り込み・並べ替え・スクロールの位置は変えない。</summary>
    /// <remarks>
    /// 監視が同じDBに書いていると待たされることがあるので別スレッドで読む。
    /// 読んでいる間に次の更新が来たら読み終えてからもう一度読む。
    /// 読めなければ表示を残して理由を出す。手動の「リロード」で読めなかったときは一覧を空にする。
    /// </remarks>
    public void ReloadOnDbUpdate(DbUpdateCause cause)
    {
        // このタブの操作による更新は書いた直後に読み直してある（ReloadNowInPlace）
        if (cause == DbUpdateCause.ReplayEdited) return;
        if (!TrackerDb.MainDbExists) return;
        if (_reloadBusy)
        {
            _reloadAgain = cause;
            return;
        }
        _reloadBusy = true;
        var generation = _readGeneration;
        ReloadReading = Task.Run(() =>
        {
            List<ReplayListRow>? rows = null;
            Exception? error = null;
            try
            {
                using var db = TrackerDb.OpenMainDb();
                rows = ReplayListQuery.LoadAll(db);
            }
            catch (Exception ex) { error = ex; }
            Dispatcher.UIThread.Post(() => FinishReload(cause, rows, error, generation));
        });
    }

    private void FinishReload(DbUpdateCause cause, List<ReplayListRow>? rows, Exception? error, int generation)
    {
        _reloadBusy = false;
        if (generation == _readGeneration) ApplyReload(cause, rows, error);
        if (_reloadAgain is DbUpdateCause next)
        {
            _reloadAgain = null;
            ReloadOnDbUpdate(next);
        }
    }

    // 別スレッドで読み直している最中か
    private bool _reloadBusy;

    // 読み直している間に来た更新
    private DbUpdateCause? _reloadAgain;

    // UIスレッドで読んだ回数。別スレッドで読んでいる間に増えたら別スレッドの結果は古いので捨てる
    private int _readGeneration;

    /// <summary>所有の変更か記録の削除で本体DBが変わった後に発生する。</summary>
    /// <remarks>受けるのは<c>ShellViewModel</c>で、ほかの画面を読み直す。このタブは発生する前に読み直してある。</remarks>
    internal event Action? DbEdited;

    /// <summary>本体DBに書いた直後に一覧を読み直す。スクロールの位置は変えない。</summary>
    /// <remarks>結果の1行（<see cref="OwnNote"/>）と一覧の印を同時に変えるためUIスレッドで読む。</remarks>
    private void ReloadNowInPlace(DbUpdateCause cause)
    {
        if (!TrackerDb.MainDbExists) return;
        // 書く前に始まった読み直しの結果を使わせない。使うと消した行が一覧に戻る
        _readGeneration++;
        List<ReplayListRow>? rows = null;
        Exception? error = null;
        try
        {
            using var db = TrackerDb.OpenMainDb();
            rows = ReplayListQuery.LoadAll(db);
        }
        catch (Exception ex) { error = ex; }
        ApplyReload(cause, rows, error);
    }

    /// <summary>読み直しのタスク。診断が終わりを待つのに使う。</summary>
    internal Task? ReloadReading { get; private set; }

    private void ApplyReload(DbUpdateCause cause, List<ReplayListRow>? rows, Exception? error)
    {
        if (error is not null || rows is null)
        {
            var why = error is null ? null : LogSource.Describe(error);
            LogSource.Error(ReplayOwnLabels.Category, "[DB更新後の読み直し] " + (why ?? "行を取得できませんでした"));
            StatusText = L.T("リロードに失敗しました（表示は更新前のままです）: {0}", why ?? L.T("行を取得できませんでした"));
            return;
        }
        RebuildKeepingFilters(() => ReplaceAll(rows, null), inPlace: true);
        NotifyChecksChanged();
        LogSource.Info(ReplayOwnLabels.Category, DbUpdateCauses.Label(cause) + "を受けて"
                       + rows.Count.ToString("N0", CultureInfo.InvariantCulture) + "件を読み直した");
    }

    public event Action? RowsSyncing;

    public event Action? RowsSynced;

    // 行を消さずに差分で更新するか。スクロールの位置を変えないときにtrueにする
    private bool _syncRowsInPlace;

    /// <summary><paramref name="rebuild"/>で行と選択肢を作り直し、選んでいた絞り込みの値を選び直す。なくなった値は「すべて」にする。</summary>
    private void RebuildKeepingFilters(Action rebuild, bool inPlace)
    {
        var ch = SelectedCharacter?.Value;
        var p1 = SelectedP1Character?.Value;
        var p2 = SelectedP2Character?.Value;
        var mode = SelectedMatchMode?.Value;
        var name = SelectedPlayerName?.Value;

        rebuild();

        _applying = true;
        SelectedCharacter = CharacterOptions.FirstOrDefault(o => o.Value == ch) ?? CharacterOptions[0];
        SelectedP1Character = P1CharacterOptions.FirstOrDefault(o => o.Value == p1) ?? P1CharacterOptions[0];
        SelectedP2Character = P2CharacterOptions.FirstOrDefault(o => o.Value == p2) ?? P2CharacterOptions[0];
        SelectedMatchMode = MatchModeOptions.FirstOrDefault(o => o.Value == mode) ?? MatchModeOptions[0];
        SelectedPlayerName = PlayerNameOptions.FirstOrDefault(o => o.Value == name) ?? PlayerNameOptions[0];
        _applying = false;

        // 行が作り直されたので右クリックした行も捨てる。古い行を使うとメニューに前の所有の印が付く
        ContextRow = null;
        _syncRowsInPlace = inPlace;
        try { Apply(); }
        finally { _syncRowsInPlace = false; }
    }

    private bool SectionOf(ReplayListRow row)
        => row.Section == (IsMatch ? ReplaySection.Match : ReplaySection.StoryExtra);

    private void Apply()
    {
        if (_applying) return;
        var section = IsMatch ? ReplaySection.Match : ReplaySection.StoryExtra;
        var filter = new ReplayListFilter(
            Section: section,
            OwnOnly: !IncludeForeign,
            Difficulty: SelectedDifficulty?.Value,
            AnyCharacter: IsMatch ? null : SelectedCharacter?.Value,
            P1Character: IsMatch ? SelectedP1Character?.Value : null,
            P2Character: IsMatch ? SelectedP2Character?.Value : null,
            Mode: IsMatch && SelectedMatchMode?.Value is int m ? (MatchMode)m : null,
            PlayerName: IsMatch ? SelectedPlayerName?.Value : null);

        var rows = ReplayListQuery.Filter(_all, filter);
        ReplayListQuery.Sort(rows, SortKey, SortDescending);

        _applying = true;
        if (_syncRowsInPlace)
        {
            // 行は読み直すたびに別のオブジェクトになるので内容が同じ行も差し替わる
            RowsSyncing?.Invoke();
            RowSync.SyncRows(Rows, rows, r => r.ReplayId);
            RowsSynced?.Invoke();
        }
        else
        {
            Rows.Clear();
            foreach (var r in rows) Rows.Add(r);
        }
        _applying = false;

        // 作り直した行に、覚えているチェックを付け直す
        foreach (var r in Rows)
        {
            r.Toggled = OnRowToggled;
            r.SetCheckedFromSet(_checked.Contains(r.ReplayId));
        }
        OnPropertyChanged(nameof(AllShownChecked));

        BuildHeaders(section);
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(SortKey));
        OnPropertyChanged(nameof(SortDescending));
    }

    private void BuildHeaders(ReplaySection section)
    {
        Headers.Clear();
        foreach (var col in ReplayColumns.For(section))
        {
            var active = col.Key == SortKey;
            Headers.Add(new ReplayHeader(col, active,
                                         Data.SortMark.Of(active, SortDescending)));
        }
    }

    /// <summary>難易度の選択肢を今の区分の行から作り、区分ごとに覚えている難易度を選び直す。</summary>
    /// <remarks>今の区分にない難易度は選択肢に残さない。選ぶと必ず0件になり、記録がないのと区別できないため。</remarks>
    private void BuildDifficultyOptions()
    {
        var was = _applying;
        _applying = true;
        var section = IsMatch ? ReplaySection.Match : ReplaySection.StoryExtra;
        Fill(DifficultyOptions, L.T("難易度 すべて"),
             Distinct(_all.Where(r => r.Section == section).Select(r => r.Difficulty)).OrderBy(v => v)
                 .Select(v => new FilterOption(ReplayLabels.Difficulty(v), v)));
        var want = IsMatch ? _matchDifficulty : _storyDifficulty;
        // 覚えている難易度が今の区分になければ「すべて」にする
        SelectedDifficulty = DifficultyOptions.FirstOrDefault(o => o.Value == want)
                             ?? DifficultyOptions[0];
        _applying = was;
    }

    /// <summary>絞り込みの選択肢を作り直す。難易度は区分ごとに覚えている値、ほかは「すべて」を選ぶ。</summary>
    private void BuildOptions()
    {
        _applying = true;

        BuildDifficultyOptions();

        // キャラはReplayLabels.DisplayOrderの順に並べる
        Fill(CharacterOptions, L.T("キャラ すべて"),
             Distinct(_all.Where(r => r.Section == ReplaySection.StoryExtra)
                          .SelectMany(r => new[] { r.P1Character, r.P2Character }))
                 .OrderBy(v => ReplayLabels.DisplayRank(v) ?? int.MaxValue)
                 .Select(v => new FilterOption(ReplayLabels.Character(v), v)));

        // 自分と相手ではなく1Pと2Pで絞り込む。自分がいないマッチも探せるようにするため
        Fill(P1CharacterOptions, L.T("1Pキャラ すべて"),
             Distinct(_all.Where(r => r.Section == ReplaySection.Match).Select(r => r.P1Character))
                 .OrderBy(v => ReplayLabels.DisplayRank(v) ?? int.MaxValue)
                 .Select(v => new FilterOption(ReplayLabels.Character(v), v)));

        Fill(P2CharacterOptions, L.T("2Pキャラ すべて"),
             Distinct(_all.Where(r => r.Section == ReplaySection.Match).Select(r => r.P2Character))
                 .OrderBy(v => ReplayLabels.DisplayRank(v) ?? int.MaxValue)
                 .Select(v => new FilterOption(ReplayLabels.Character(v), v)));

        // 4つの分類は0件でも出す。出さないとそのマッチがないのか絞り込めないのか分からない
        Fill(MatchModeOptions, L.T("Match Mode すべて"),
        [
            new FilterOption(L.T(ReplayLabels.HumanVsHumanText), (int)MatchMode.HumanVsHuman),
            new FilterOption(L.T(ReplayLabels.HumanVsCpuText), (int)MatchMode.HumanVsCpu),
            new FilterOption(L.T(ReplayLabels.CpuVsHumanText), (int)MatchMode.CpuVsHuman),
            new FilterOption(L.T(ReplayLabels.CpuVsCpuText), (int)MatchMode.CpuVsCpu),
        ]);

        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var r in _all)
        {
            if (r.Section != ReplaySection.Match) continue;
            if (r.P1Name is string a) names.Add(a);
            if (r.P2Name is string b) names.Add(b);
        }
        PlayerNameOptions.Clear();
        PlayerNameOptions.Add(new NameOption(L.T("プレイヤー名 すべて"), null));
        foreach (var n in names) PlayerNameOptions.Add(new NameOption(n, n));

        SelectedCharacter = CharacterOptions[0];
        SelectedP1Character = P1CharacterOptions[0];
        SelectedP2Character = P2CharacterOptions[0];
        SelectedMatchMode = MatchModeOptions[0];
        SelectedPlayerName = PlayerNameOptions[0];

        _applying = false;
    }

    private static IEnumerable<int> Distinct(IEnumerable<int?> values)
    {
        var seen = new HashSet<int>();
        foreach (var v in values) if (v is int i && seen.Add(i)) yield return i;
    }

    private static void Fill(ObservableCollection<FilterOption> target, string allLabel,
                             IEnumerable<FilterOption> options)
    {
        target.Clear();
        target.Add(new FilterOption(allLabel, null));
        foreach (var o in options) target.Add(o);
    }

    /// <summary>列を最初に押したときに降順にするか。日時・スコア・残機・時間などは大きいものを先に出す。</summary>
    private static bool DefaultDescending(ReplaySortKey key) => key switch
    {
        ReplaySortKey.DateTime or ReplaySortKey.Score or ReplaySortKey.Lives
            or ReplaySortKey.Reach or ReplaySortKey.Time => true,
        _ => false,
    };
}
