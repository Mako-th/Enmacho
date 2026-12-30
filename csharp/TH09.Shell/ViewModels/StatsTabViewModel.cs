using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Record;
using TH09.Shell.Data;
using TH09.Shell.Navigation;

namespace TH09.Shell.ViewModels;

/// <summary>区分のボタン1つ。<c>IsActive</c>は表示中の区分か。</summary>
internal sealed record StatsSectionTab(StatsSection Section, string Label, bool IsActive);

/// <summary>移動の履歴の1件。表示していた区分と段。</summary>
/// <param name="Path">区分の先頭から選んだ項目の鍵。後で<c>_path</c>を変えても履歴が変わらないようにコピーを渡す。</param>
internal sealed record StatsNavState(StatsSection Section, string[] Path);

/// <summary>個別の一覧の見出し1つ。<see cref="StatsLeafColumn"/>に並べ替えの状態を足したもの。</summary>
/// <param name="IsActive">この列で並べ替えているか。</param>
internal sealed record StatsLeafHeader(StatsLeafColumn Column, bool IsActive, bool Descending)
{
    public string Label => StatsText.Word(Column.Label);
    /// <summary>列の幅。並べ替えの印の幅を含む。</summary>
    public double Width => Column.Width;
    public bool RightAligned => Column.RightAligned;
    /// <summary>並べ替えに使う列。並べ替えられない列では<c>null</c>。</summary>
    public StatsLeafField? Key => Column.Sortable ? Column.Field : null;
    /// <summary>並べ替えの向きの印。この列で並べ替えていなければ空にする。その場合も印の幅は空けておく。</summary>
    public string Arrow => SortMark.Of(IsActive, Descending);
    public double LeftSeat => SortMark.LeftSeat(RightAligned);
    public double RightSeat => SortMark.RightSeat(RightAligned);
    /// <summary>見出しの吹き出しに出す説明。空の吹き出しが出ないように説明のない列は<c>null</c>にする。</summary>
    public string? Tip => Column.Tip.Length == 0 ? null : StatsText.Tip(Column.Tip);
}

/// <summary>内訳表の左側の列（名前や件数）の見出し1つ。上の行に列のグループ名、下の行に列の名前を出す。</summary>
/// <param name="Lead">列と、設定の並び順を反映した後のグループ。</param>
/// <param name="Label">列の名前。最初の列は段によって「自キャラ」や「面」などに変わるので外から渡す。</param>
/// <param name="IsActive">この列で並べ替えているか。</param>
internal sealed record StatsGroupHeader(StatsLayoutLead Lead, string Label,
                                        bool IsActive, bool Descending)
{
    public StatsGroupColumn Column => Lead.Column;
    /// <summary>グループ名。グループの先頭の列だけに出す。利用者が設定で付けた名前は既定の名前と同じときだけ訳される。</summary>
    public string Top => Lead.IsGroupStart ? StatsText.Word(Lead.Band) : "";
    public bool IsGroupStart => Lead.IsGroupStart;
    /// <summary>列の幅。並べ替えの印の幅を含む。</summary>
    public double Width => Column.Width;
    public bool RightAligned => Column.RightAligned;
    public StatsGroupSortKey Key => new(Column.Field);
    public string Arrow => SortMark.Of(IsActive, Descending);
    public double LeftSeat => SortMark.LeftSeat(RightAligned);
    public double RightSeat => SortMark.RightSeat(RightAligned);
}

/// <summary>内訳表の集計の列（最高・平均・最低など）の見出し1つ。上の行に列のグループ名、下の行に列の名前を出す。</summary>
/// <param name="IsActive">この列で並べ替えているか。</param>
internal sealed record StatsAggHeader(StatsAggColumn Column, bool IsActive, bool Descending)
{
    /// <summary>グループ名。グループの先頭の列だけに出す。</summary>
    public string Top => Column.TopDisplay;
    public string Head => Column.HeadDisplay;
    /// <summary>列の幅。並べ替えの印は上の行に置くので印の幅は含まない。</summary>
    public double Width => Column.Width;
    /// <summary>グループの先頭の列か。先頭には区切りの線を描く。</summary>
    public bool IsGroupStart => Column.IsGroupStart;
    /// <summary>見出しの吹き出しに出す説明。なければ<c>null</c>。</summary>
    public string? TipOrNull => Column.TipDisplayOrNull;
    /// <summary>並べ替えに使う値。段によって列が変わるので列の番号ではなく値と集計の種類で表す。</summary>
    public StatsGroupSortKey Key => new(null, Column.Value, Column.Stat);
    public string Arrow => SortMark.Of(IsActive, Descending);
    /// <summary>上の行の右端に空ける並べ替えの印の幅。集計の列は数が多いので下の行に印を置くと表がウィンドウに収まらなくなる。上の行はグループの先頭以外が空いている。</summary>
    public double MarkSeat => SortMark.SeatWidth;
}

/// <summary>キャラで絞り込むボタン1つ。</summary>
/// <param name="Id">キャラの番号（<c>ReplayLabels.Characters</c>の添字）。</param>
/// <param name="IsFoe">相手キャラのボタンか。<c>false</c>なら自キャラ。</param>
internal sealed record StatsCharChip(int Id, string Label, bool IsFoe, bool IsSelected);

/// <summary>統計タブのViewModel。区分を選んで難易度やキャラなどの段を順に選び、集計と個別の一覧を表示する。</summary>
/// <remarks>
/// 段は区分ごとに<see cref="StatsLevels"/>が決める。最後の段まで選ぶと内訳表の代わりに個別の一覧が出る。一覧の行を押すとリプレイの詳細画面を開く。
/// 表の中身は<see cref="StatsView"/>が作る。検査用の出力（<see cref="StatsLeafDump"/>）も同じクラスを使うので画面と数が食い違わない。
/// 本体DBは最初に全部読んでおく。段の移動・絞り込み・並べ替えのときはメモリの中のデータから<see cref="Apply"/>で画面を作り直す。
/// 集計の値はプレイ・面・マッチのどれを1件と数えるかが段で違うのでマスごとに件数を吹き出しで出す。行の件数と違っていても誤りではない。
/// </remarks>
internal sealed partial class StatsTabViewModel : TabViewModelBase, IInnerHistory, IReloadsOnDbUpdate
{
    private const string Category = "統計";

    /// <summary>統計タブの中で1つ前の表示に戻る。</summary>
    /// <returns>戻れたかどうか。<c>false</c>ならアプリ全体の履歴で戻る。</returns>
    public bool TryGoBack()
    {
        if (!CanGoBack) return false;
        GoBack();
        return true;
    }

    /// <summary>統計タブの中で1つ先の表示に進む。戻り値: 進めたかどうか。</summary>
    public bool TryGoForward()
    {
        if (!CanGoForward) return false;
        GoForward();
        return true;
    }

    private StatsPayload? _payload;

    // Applyの実行中はtrue。選択を消したことで段の移動や詳細画面を開く処理が動かないようにする
    private bool _applying;

    // 区分の先頭から選んだ項目の鍵。空なら区分の先頭
    private readonly List<string> _path = [];

    private readonly List<StatsNavState> _history = [];

    // _historyの中で表示中の位置。-1 = まだ空
    private int _historyAt = -1;

    /// <summary>段を移ったことをViewに伝える。Viewは表の横スクロールを左端へ戻す。並べ替えや絞り込みでは発生しない。</summary>
    /// <remarks>表のコントロールは使い回されるので中身が変わっても前の段のスクロール位置が残る。</remarks>
    public event EventHandler? ScrollToHomeRequested;

    // 個別の一覧の並べ替え。既定は日時の新しい順
    private StatsLeafField _leafSort = StatsLeafQuery.DefaultLeafSort;
    private bool _leafDescending = true;

    // 内訳表の並べ替え。null = 既定の順（件数の多い順か軸の値の順）。既定の順は1つの列では表せないので見出しに印を出さない
    private StatsGroupSortKey? _groupSort;
    private bool _groupDescending = true;

    // 絞り込みで選んでいるキャラ。全部選んだ状態が「絞り込まない」。段の移動ではないので履歴には入れない
    private readonly HashSet<int> _selfChars = [.. Enumerable.Range(0, StatsCharFilter.CharacterCount)];
    private readonly HashSet<int> _foeChars = [.. Enumerable.Range(0, StatsCharFilter.CharacterCount)];

    // 画面に出す区分。設定を読むのは起動時だけなので設定を変えたら再起動するまで反映されない
    private readonly StatsSection[] _visibleSections = OperatingSystem.IsWindows()
        ? StatsSections.Visible(AppSettingsSource.Current.StatsHiddenItems)
        : StatsSections.Visible(null);

    // 要約カードと内訳表の列の順と、隠す列。区分と同じく起動時だけ読む。
    // 区分と段ごとの設定が全部入っていて、使う部分はStatsViewが選ぶ
    private readonly StatsOrderMap _columnOrder = OperatingSystem.IsWindows()
        ? AppSettingsSource.Current.StatsColumnOrder : StatsOrderMap.Empty;

    private readonly StatsOrderMap _hiddenColumns = OperatingSystem.IsWindows()
        ? AppSettingsSource.Current.StatsHiddenColumns : StatsOrderMap.Empty;

    public StatsTabViewModel(INavigationService navigation) : base(navigation)
    {
        // 設定で隠した区分を選んだまま始めると、ボタンのない区分の中身が表示されてしまう
        if (Array.IndexOf(_visibleSections, Section) < 0) Section = _visibleSections[0];
        Reload();
    }

    public override ShellTab Key => ShellTab.Stats;
    public override string Title => L.T("統計");

    [ObservableProperty]
    public partial StatsSection Section { get; set; }

    /// <summary>他人のリプレイも含めるか。</summary>
    [ObservableProperty]
    public partial bool IncludeForeign { get; set; }

    /// <summary>本体DBを読めなかった理由。「0件」と区別できるように出す。</summary>
    [ObservableProperty]
    public partial string? StatusText { get; set; }

    [ObservableProperty]
    public partial string? EmptyText { get; set; }

    /// <summary>個別の一覧で選んだ行。選ぶと詳細画面を開く。</summary>
    [ObservableProperty]
    public partial IStatsLeafRow? SelectedRow { get; set; }

    /// <summary>内訳表で選んだ行。選ぶと次の段へ進む。</summary>
    [ObservableProperty]
    public partial StatsGroup? SelectedGroup { get; set; }

    public ObservableCollection<StatsSectionTab> Sections { get; } = [];

    public ObservableCollection<StatsCrumb> Crumbs { get; } = [];

    public ObservableCollection<StatsCardGroup> Cards { get; } = [];

    /// <summary>内訳表の行。個別の一覧を出す段では空。</summary>
    public ObservableCollection<StatsGroup> Groups { get; } = [];

    /// <summary>内訳表の集計の列の見出し。</summary>
    public ObservableCollection<StatsAggHeader> GroupColumns { get; } = [];

    /// <summary>内訳表の左側の列の見出し。</summary>
    public ObservableCollection<StatsGroupHeader> GroupHeaders { get; } = [];

    // ── 2枚目の内訳表（区間スコア）──
    // StoryとExtraで面ごとに分ける段とその下の段に出す。行は1枚目と同じで順もそろえる。

    public ObservableCollection<StatsGroup> GroupsGain { get; } = [];

    public ObservableCollection<StatsAggHeader> GroupColumnsGain { get; } = [];

    public ObservableCollection<StatsGroupHeader> GroupHeadersGain { get; } = [];

    [ObservableProperty]
    public partial bool ShowGain { get; set; }

    /// <summary>1枚目の表の題。2枚とも出す段だけに出す。</summary>
    [ObservableProperty]
    public partial string GroupCaption { get; set; } = "";

    [ObservableProperty]
    public partial string GainCaption { get; set; } = "";

    // ── 表の幅 ──
    // ウィンドウより広い表は横にスクロールさせる。幅は列の幅の合計から求める。見出しと行がずれないように同じScrollViewerに入れてある。

    /// <summary>内訳表に必要な幅。</summary>
    [ObservableProperty]
    public partial double GroupsWidth { get; set; }

    /// <summary>個別の一覧に必要な幅。</summary>
    [ObservableProperty]
    public partial double LeafWidth { get; set; }

    // 表の左右の余白（片側）。axamlの見出しと行の余白と同じ値にする
    private const double TableSidePadding = 16;

    /// <summary>個別の一覧の行。</summary>
    public ObservableCollection<IStatsLeafRow> Rows { get; } = [];

    public ObservableCollection<StatsLeafHeader> Headers { get; } = [];

    /// <summary>最後の段まで選んで個別の一覧を出しているか。</summary>
    [ObservableProperty]
    public partial bool IsLeaf { get; set; }

    /// <summary>全組み合わせ表のボタンがオンか。出せない段へ移ってもオンのまま残り、出せる段に戻るとまた表示される。</summary>
    [ObservableProperty]
    public partial bool MatrixOn { get; set; }

    /// <summary>この段で全組み合わせ表を出せるか。出せなければボタンも隠す。</summary>
    [ObservableProperty]
    public partial bool CanShowMatrix { get; set; }

    [ObservableProperty]
    public partial bool ShowMatrix { get; set; }

    /// <summary>内訳表を出しているか。全組み合わせ表やキャラ別記録とは同じ場所に出すので同時には出さない。</summary>
    [ObservableProperty]
    public partial bool ShowGroups { get; set; }

    [ObservableProperty]
    public partial string MatrixTitle { get; set; } = "";

    /// <summary>全組み合わせ表の行。最初の行は列の見出し。</summary>
    public ObservableCollection<StatsMatrixRow> MatrixRows { get; } = [];

    public ObservableCollection<string> MatrixLegend { get; } = [];

    // ── キャラ別記録 ──

    /// <summary>キャラ別記録のボタンがオンか。<see cref="MatrixOn"/>と同じく段を移っても残る。</summary>
    [ObservableProperty]
    public partial bool RecordsOn { get; set; }

    /// <summary>この段でキャラ別記録を出せるか。出せなければボタンも隠す。</summary>
    [ObservableProperty]
    public partial bool CanShowRecords { get; set; }

    [ObservableProperty]
    public partial bool ShowRecords { get; set; }

    [ObservableProperty]
    public partial string RecordsTitle { get; set; } = "";

    /// <summary>キャラ別記録の表に必要な幅。</summary>
    [ObservableProperty]
    public partial double RecordsWidth { get; set; }

    public ObservableCollection<StatsRecordColumn> RecordColumns { get; } = [];

    public ObservableCollection<StatsRecordRow> RecordRows { get; } = [];

    /// <summary>キャラ別記録の注記。数えた件数と、難易度を分けずに集計していることを書く。</summary>
    public ObservableCollection<string> RecordNotes { get; } = [];

    /// <summary>キャラ別記録のボタンの文字。</summary>
    public string RecordsToggleText => L.T(StatsRecords.ToggleLabel);

    /// <summary>内訳表が分けている軸の名前。</summary>
    [ObservableProperty]
    public partial string GroupTitle { get; set; } = "";

    /// <summary>「N件中M件」の文字。</summary>
    [ObservableProperty]
    public partial string CountText { get; set; } = "";

    /// <summary>1つ上の段へ戻れるか。</summary>
    public bool CanGoUp => _path.Count > 0;

    /// <summary>選んだ段のコピー。診断用。</summary>
    public IReadOnlyList<string> CurrentPath => [.. _path];

    /// <summary>履歴の件数。診断用。</summary>
    public int HistoryCount => _history.Count;

    /// <summary>表のすぐ上に出す、すでに1つに決まっている軸とその値。</summary>
    public ObservableCollection<StatsFixed> Fixed { get; } = [];

    [ObservableProperty]
    public partial bool HasFixed { get; set; }

    /// <summary>要約カードを出すか。設定ですべて隠すと0枚になるので枠ごと消す。</summary>
    [ObservableProperty]
    public partial bool HasCards { get; set; }

    // ── 絞り込み（キャラ）──

    /// <summary>キャラの絞り込みを開いているか。</summary>
    /// <remarks>キャラのボタンを常に出すと表の高さが減るので普段は閉じておく。絞り込んだまま忘れないように閉じている間も<see cref="FilterSummary"/>を出す。</remarks>
    [ObservableProperty]
    public partial bool IsFilterOpen { get; set; }

    /// <summary>自キャラのボタン。</summary>
    public ObservableCollection<StatsCharChip> SelfChips { get; } = [];

    /// <summary>相手キャラのボタン。</summary>
    public ObservableCollection<StatsCharChip> FoeChips { get; } = [];

    /// <summary>選んでいるキャラの数を示す1行。絞り込みを閉じていても出す。</summary>
    [ObservableProperty]
    public partial string FilterSummary { get; set; } = "";

    /// <summary>相手キャラのボタンの横に出す補足。Storyの区分だけに出す。</summary>
    public const string FoeHintStory = "（Storyでは「面の相手」）";

    [ObservableProperty]
    public partial string FoeHint { get; set; } = "";

    // ── この画面の数字について ──

    /// <summary>「この画面の数字について」を開いているか。</summary>
    [ObservableProperty]
    public partial bool IsNotesOpen { get; set; }

    /// <summary>「この画面の数字について」の文。読んだ件数・除いた件数・本体DBの場所・読んだ時刻。</summary>
    public ObservableCollection<string> Notes { get; } = [];

    /// <summary>用語の定義と集計の根拠の文。<see cref="Notes"/>の下に出す。</summary>
    public ObservableCollection<string> Definitions { get; } = [];

    /// <summary><see cref="Definitions"/>の見出し。</summary>
    public const string DefinitionsTitle = "定義・根拠";

    public string DefinitionsTitleText => L.T(DefinitionsTitle);

    /// <summary>「この画面の数字について」の見出しの横に出す、本体DBを読んだ時刻。閉じていても見える。</summary>
    [ObservableProperty]
    public partial string NotesSummary { get; set; } = "";

    /// <summary>本体DBを読んだ時刻の名前。</summary>
    public const string ReadAtLabel = "読み込み";

    /// <summary>本体DBの場所の名前。</summary>
    public const string DbLabel = "DB";

    // 本体DBを最後に読んだ時刻
    private DateTime? _readAt;

    // ── 移動の履歴（戻る / 進む）──

    /// <summary>戻る・進むの操作の説明。<c>csharp/tools/test_stats_leaf_query.py</c>にも同じ文があるので変えるときは両方を直す。</summary>
    public const string HistoryNote =
        "マウスの戻る / 進むで1段ずつ移動できます（Backspaceでも戻れます）。";

    public string HistoryNoteText => L.T(HistoryNote);

    public bool CanGoBack => _historyAt > 0;

    public bool CanGoForward => _historyAt >= 0 && _historyAt < _history.Count - 1;

    // ── 操作 ────────────────────────────────────────────────────────

    /// <summary>区分を切り替える。段の意味が区分ごとに違うので先頭の段から始める。</summary>
    [RelayCommand]
    private void ShowSection(StatsSection section) => Go(section, []);

    /// <summary>区分のすべての行を個別の一覧に出す。撮影と表示の検査用。</summary>
    internal void ShowAllLeaf(StatsSection section)
        => Go(section, Enumerable.Repeat(StatsLeafQuery.AnyKey, StatsLevels.For(section).Length));

    /// <summary>パンくずで選んだ段へ戻る。</summary>
    [RelayCommand]
    private void GoToDepth(int depth)
    {
        if (depth < 0 || depth >= _path.Count) return;
        Go(Section, _path.Take(depth));
    }

    /// <summary>1つ前に表示していた区分と段へ戻る。1つ上の段へ戻る<see cref="GoUp"/>とは違う。</summary>
    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void GoBack()
    {
        if (!CanGoBack) return;
        _historyAt--;
        Restore();
    }

    /// <summary><see cref="GoBack"/>で戻る前の表示へ進む。</summary>
    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void GoForward()
    {
        if (!CanGoForward) return;
        _historyAt++;
        Restore();
    }

    /// <summary>区分と段を移って履歴に加える。移動は必ずこのメソッドで行う。<c>_path</c>を直接変えると履歴に残らず、戻るときに1つ飛ばすことになる。</summary>
    private void Go(StatsSection section, IEnumerable<string> path)
    {
        var next = path.ToArray();
        if (section == Section && _path.SequenceEqual(next, StringComparer.Ordinal)) return;
        // ブラウザと同じく、戻った後に別の所へ移ったら進む先は捨てる
        if (_historyAt >= 0 && _historyAt < _history.Count - 1)
            _history.RemoveRange(_historyAt + 1, _history.Count - _historyAt - 1);
        _history.Add(new StatsNavState(section, next));
        _historyAt = _history.Count - 1;
        Move(section, next);
    }

    private void Restore() => Move(_history[_historyAt].Section, _history[_historyAt].Path);

    /// <summary>履歴を変えずに区分と段を移る。</summary>
    private void Move(StatsSection section, IReadOnlyList<string> path)
    {
        _path.Clear();
        _path.AddRange(path);
        if (Section != section) Section = section;   // OnSectionChangedがApplyを呼ぶ
        else Apply();
        ScrollToHomeRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>全組み合わせ表のマスを押したときにその組み合わせの段まで進む。</summary>
    [RelayCommand]
    private void PickMatrix(StatsMatrixCell? cell)
    {
        if (_applying || cell?.Pick is not IReadOnlyList<string> next) return;
        var pick = next.ToList();
        // 押したマスも作り直されるので押下の処理が終わってから移る
        Dispatcher.UIThread.Post(() => Go(Section, pick), DispatcherPriority.Background);
    }

    /// <summary>個別の一覧を並べ替える。同じ列をもう一度押すと向きが逆になる。</summary>
    [RelayCommand]
    private void SortLeaf(StatsLeafField? key)
    {
        if (key is not StatsLeafField k) return;
        _leafDescending = _leafSort == k ? !_leafDescending : DefaultDescending(k);
        _leafSort = k;
        Apply();
    }

    /// <summary>内訳表を並べ替える。同じ列をもう一度押すと向きが逆になる。</summary>
    [RelayCommand]
    private void SortGroups(StatsGroupSortKey? key)
    {
        if (key is null) return;
        _groupDescending = _groupSort == key ? !_groupDescending : key.Lead != StatsGroupField.Name;
        _groupSort = key;
        Apply();
    }

    /// <summary>列を最初に押したときに降順にするか。数と日時は大きい方と新しい方を先に出す。</summary>
    private static bool DefaultDescending(StatsLeafField field) => field switch
    {
        StatsLeafField.When or StatsLeafField.Session or StatsLeafField.Time
            or StatsLeafField.SpellScore or StatsLeafField.Reach
            or StatsLeafField.ReachExBonus or StatsLeafField.Segment
            or StatsLeafField.ClearBonus or StatsLeafField.SegmentExBonus
            or StatsLeafField.Result or StatsLeafField.RoundScore => true,
        _ => false,
    };

    // ── キャラの絞り込み ──

    [RelayCommand]
    private void ToggleChar(StatsCharChip? chip)
    {
        if (_applying || chip is null) return;
        var set = chip.IsFoe ? _foeChars : _selfChars;
        if (!set.Remove(chip.Id)) set.Add(chip.Id);
        Apply();
    }

    [RelayCommand]
    private void SelectAllSelf() => SetAll(foe: false, on: true);

    [RelayCommand]
    private void ClearSelf() => SetAll(foe: false, on: false);

    [RelayCommand]
    private void SelectAllFoe() => SetAll(foe: true, on: true);

    [RelayCommand]
    private void ClearFoe() => SetAll(foe: true, on: false);

    private void SetAll(bool foe, bool on)
    {
        if (_applying) return;
        var set = foe ? _foeChars : _selfChars;
        set.Clear();
        if (on) for (var i = 0; i < StatsCharFilter.CharacterCount; i++) set.Add(i);
        Apply();
    }

    /// <summary>1つ上の段へ戻る。Backspaceでも動く。全組み合わせ表から一度に進んだ後は<see cref="GoBack"/>と行き先が違う。</summary>
    [RelayCommand]
    private void GoUp()
    {
        if (_path.Count == 0) return;
        Go(Section, _path.Take(_path.Count - 1));
    }

    [RelayCommand]
    private void Reload()
    {
        // 別のスレッドで読んでいる途中のデータは古くなるので捨てさせる
        _readGeneration++;
        _payload = null;
        StatusText = null;
        try
        {
            if (!TrackerDb.MainDbExists)
            {
                StatusText = TrackerDb.MainDbPath is null
                    ? L.T("本体DBの場所が未設定です。設定を確認してください。")
                    : L.T("本体DBが見つかりません: {0}（設定を確認してください）", TrackerDb.MainDbPath);
            }
            else
            {
                using var db = TrackerDb.OpenMainDb();
                _payload = StatsLeafQuery.LoadAll(db);
                _readAt = DateTime.Now;
            }
        }
        catch (Exception ex)
        {
            // 例外の文は日本語のことがあるので訳さずに付ける
            StatusText = L.T("本体DBを読み込めませんでした: {0}", ex.Message);
        }
        ResetNavigation();
        Apply();
    }

    /// <summary>履歴を捨てて区分の先頭へ戻る。読み直したデータにない段が残っていると、そこへ戻ったときの「0件」が読み込みの失敗と見分けられない。</summary>
    private void ResetNavigation()
    {
        _history.Clear();
        _history.Add(new StatsNavState(Section, []));
        _historyAt = 0;
        _path.Clear();
    }

    /// <summary>本体DBが更新されたときに読み直す。区分・段・絞り込み・並べ替え・スクロールの位置は変えない。</summary>
    /// <remarks>
    /// 別のスレッドで読み、画面への反映はUIスレッドで行う。読んでいる間に次の更新が来たら読み終えてからもう1回読む。
    /// 読めなければ前の表示を残して理由を出す。
    /// 表示中の段のデータがなくなったら区分の先頭へ戻す。残っていれば履歴からデータのなくなった段だけを除く。
    /// </remarks>
    public void ReloadOnDbUpdate(DbUpdateCause cause)
    {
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
            StatsPayload? payload = null;
            Exception? error = null;
            try
            {
                using var db = TrackerDb.OpenMainDb();
                payload = StatsLeafQuery.LoadAll(db);
            }
            catch (Exception ex) { error = ex; }
            Dispatcher.UIThread.Post(() => FinishReload(cause, payload, error, generation));
        });
    }

    private void FinishReload(DbUpdateCause cause, StatsPayload? payload, Exception? error, int generation)
    {
        _reloadBusy = false;
        if (generation == _readGeneration) ApplyReload(cause, payload, error);
        if (_reloadAgain is DbUpdateCause next)
        {
            _reloadAgain = null;
            ReloadOnDbUpdate(next);
        }
    }

    // 別のスレッドで読んでいる間はtrue
    private bool _reloadBusy;

    // 読んでいる間に来た更新の原因。なければnull
    private DbUpdateCause? _reloadAgain;

    // Reloadのたびに増やす。読み始めたときと値が違えば読んだデータは使わない
    private int _readGeneration;

    /// <summary>実行中の読み込み。診断が終わりを待つために使う。</summary>
    internal Task? ReloadReading { get; private set; }

    /// <summary>例外が出ていないのにデータを受け取れなかったときの理由。</summary>
    private const string NoPayloadReason = "中身を取得できませんでした";

    private void ApplyReload(DbUpdateCause cause, StatsPayload? payload, Exception? error)
    {
        if (error is not null || payload is null)
        {
            var why = error is null ? NoPayloadReason : LogSource.Describe(error);
            LogSource.Error(Category, "[DB更新後の読み直し] " + why);
            // ログは画面の言語に関係なく日本語で書く。例外の文は訳さない
            StatusText = L.T("リロードに失敗しました（表示は更新前のままです）: {0}", error is null ? L.T(why) : why);
            return;
        }
        _payload = payload;
        _readAt = DateTime.Now;
        StatusText = null;
        // 絞り込みで0件になっただけの段は残す。データがなくなったかだけを調べる
        var branchAlive = _path.Count == 0 || BranchHasRows(payload, Section, _path);
        var pruned = 0;
        if (!branchAlive) ResetNavigation();
        else pruned = PruneDeadHistory(payload);
        Apply();
        LogSource.Info(Category, DbUpdateCauses.Label(cause) + "を受けて読み直した"
                       + (branchAlive ? "" : "（降りていた枝が無くなったので区分の先頭へ戻した）")
                       + (pruned > 0
                           ? "（戻る/進むの履歴から0件になった段を"
                             + pruned.ToString(CultureInfo.InvariantCulture) + "つ抜いた）"
                           : ""));
    }

    /// <summary>その段にデータが1行でもあるか。キャラの絞り込みと他人のリプレイの設定は無視する。</summary>
    private static bool BranchHasRows(StatsPayload payload, StatsSection section, IReadOnlyList<string> path)
        => new StatsView(payload, section, path, foreign: true, StatsCharFilter.All).RowCount > 0;

    /// <summary>読み直してデータのなくなった段を履歴から除き、除いた数を返す。</summary>
    /// <remarks>
    /// 表示中の段と区分の先頭は除かない。
    /// 除いた結果で同じ段が続いたら1つにまとめる。残すと戻っても表示が変わらない履歴になる。
    /// </remarks>
    private int PruneDeadHistory(StatsPayload payload)
    {
        var kept = new List<StatsNavState>(_history.Count);
        var at = -1;
        for (var i = 0; i < _history.Count; i++)
        {
            var state = _history[i];
            var current = i == _historyAt;
            var alive = current || state.Path.Length == 0 || BranchHasRows(payload, state.Section, state.Path);
            if (!alive) continue;
            var same = kept.Count > 0 && kept[^1].Section == state.Section
                       && kept[^1].Path.SequenceEqual(state.Path, StringComparer.Ordinal);
            if (!same) kept.Add(state);
            if (current) at = kept.Count - 1;
        }
        var removed = _history.Count - kept.Count;
        if (removed == 0) return 0;
        _history.Clear();
        _history.AddRange(kept);
        _historyAt = at;
        return removed;
    }

    // ── 中身 ────────────────────────────────────────────────────────

    partial void OnSectionChanged(StatsSection value) => Apply();

    partial void OnIncludeForeignChanged(bool value) => Apply();

    partial void OnMatrixOnChanged(bool value) => Apply();

    partial void OnRecordsOnChanged(bool value) => Apply();

    partial void OnSelectedGroupChanged(StatsGroup? value)
    {
        if (value is null || _applying) return;
        // まとめるメニューを出す行の右クリックでは次の段へ進まない
        if (ContextHeld && value.CanMerge)
        {
            // 選択は後で消す。このメソッドの中で消しても一覧の選択は残り、次の左クリックが反応しない
            Dispatcher.UIThread.Post(() => SelectedGroup = null, DispatcherPriority.Background);
            return;
        }
        var steps = value.Drill;
        // 選択の処理が終わってから移る。このメソッドの中でGroupsを作り直すとAvaloniaが古い番号で行を参照してArgumentOutOfRangeExceptionになる
        Dispatcher.UIThread.Post(() => Go(Section, [.. _path, .. steps]), DispatcherPriority.Background);
    }

    /// <summary>マウスの右ボタンを押している間かどうか。Viewが押したときと離したときに設定する。</summary>
    public bool ContextHeld { get; set; }

    /// <summary>相手の行をほかの名前とまとめるウィンドウの中身を作る。まとめられない行か読み込みの前なら<c>null</c>。</summary>
    internal PlayerMergeViewModel? CreateMerge(StatsGroup row)
    {
        if (_payload is not StatsPayload payload || row.OpponentName is not { Length: > 0 } clicked) return null;
        IReadOnlyList<string> own = OperatingSystem.IsWindows() ? AppSettingsSource.Current.OwnPlayerNames : [];
        var ignoreCase = OperatingSystem.IsWindows() && OwnNameReader.IgnoreCaseFromConfig();
        return PlayerMergeViewModel.Create(
            TrackerDb.MainDbExists ? TrackerDb.MainDbPath : null,
            [.. payload.Matches.Values.SelectMany(x => x)], payload.PlayerGroups,
            row.PlayerId, clicked, IncludeForeign, own, ignoreCase);
    }

    /// <summary>まとめた相手を元の名前ごとに戻す。いつでもまとめ直せるため確認は出さない。</summary>
    internal void RemoveMerge(StatsGroup row)
    {
        if (row.PlayerId is not long playerId) return;
        if (TrackerDb.MainDbPath is not string main || !TrackerDb.MainDbExists)
        {
            StatusText = L.T("本体DBの場所が不明なため、まとめ方を保存できません。");
            return;
        }
        try
        {
            PlayerGroups.Remove(main, playerId);
        }
        catch (Exception ex)
        {
            LogSource.Error(PlayerMergeViewModel.Category, "まとめを外せませんでした: " + LogSource.Describe(ex));
            StatusText = L.T("まとめを解除できませんでした: {0}", PlayerMergeViewModel.Reason(ex));
            return;
        }
        LogSource.Info(PlayerMergeViewModel.Category, "まとめを外した");
        ReloadAfterMerge();
    }

    /// <summary>まとめ方を変えた後に集計し直す。区分と段は変えない。</summary>
    internal void ReloadAfterMerge() => ReloadOnDbUpdate(DbUpdateCause.PlayerGroupsEdited);

    partial void OnSelectedRowChanged(IStatsLeafRow? value)
    {
        if (value is null || _applying) return;
        var row = value;
        // 選択を消しておかないと同じ行をもう一度押しても開かない
        _applying = true;
        SelectedRow = null;
        _applying = false;
        Navigation.OpenReplayDetail(DetailRequestFor(row));
    }

    /// <summary>個別の一覧の行から詳細画面を開くための指定を作る。</summary>
    /// <remarks>
    /// HiganRToolの印だけから数えた行（走査していないリプレイ）にはマッチの番号がないのでリプレイの番号で指定する。
    /// StoryとExtraの行ではラウンドも指定する。
    /// </remarks>
    internal static ReplayDetailRequest DetailRequestFor(IStatsLeafRow row)
    {
        if (row.MarkReplayId is long rid) return ReplayDetailRequest.FromReplay(rid);
        var request = ReplayDetailRequest.FromSession(row.SessionId);
        return row is StatsStageRow { Round: int round } stage ? request.AtRound(stage.Stage, round) : request;
    }

    /// <summary>面の行と、その下の内訳の行を1つの並びにする。内訳は親の面のすぐ下に置く。</summary>
    /// <remarks>
    /// 並べ替えと2枚の表の順合わせは面の行だけで行うので、画面に出す直前にこのメソッドを通す。
    /// 背景の縞の色は面と内訳をまとめて交互に変える。内訳が1行もない表には縞を付けない。
    /// </remarks>
    private static IEnumerable<StatsGroup> Flatten(IReadOnlyList<StatsGroup> rows)
    {
        var hasSubs = false;
        foreach (var g in rows)
        {
            if (g.Subs.Count > 0) { hasSubs = true; break; }
        }
        var band = 0;
        foreach (var g in rows)
        {
            var odd = hasSubs && band % 2 == 1;
            yield return g with { IsBandOdd = odd };
            foreach (var sub in g.Subs) yield return sub with { IsBandOdd = odd };
            if (hasSubs) band++;
        }
    }

    /// <summary><paramref name="target"/>を<paramref name="model"/>と同じ順に並べる。<paramref name="model"/>にない行は消さずに末尾へ置く。</summary>
    private static void Align(List<StatsGroup> target, IReadOnlyList<StatsGroup> model)
    {
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < model.Count; i++) order[model[i].Key] = i;
        target.Sort((a, b) =>
        {
            var ia = order.TryGetValue(a.Key, out var x) ? x : int.MaxValue;
            var ib = order.TryGetValue(b.Key, out var y) ? y : int.MaxValue;
            return ia != ib ? ia.CompareTo(ib) : string.CompareOrdinal(a.Key, b.Key);
        });
    }

    /// <summary>本体DBを読んだ時刻の文字。まだ読めていなければ「—」。</summary>
    private string ReadAtText()
        => _readAt is DateTime t
           ? t.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture)
           : ReplayFormat.Missing;

    /// <summary><see cref="FilterSummary"/>の文字を作る。<c>8/16</c>のように全体の数も書く。1人も選んでいなければ<c>0/16</c>とし、表が空なのは絞り込みのためだと分かるようにする。</summary>
    private string MakeFilterSummary()
    {
        var n = StatsCharFilter.CharacterCount;
        string Part(string name, HashSet<int> set)
            => name + " " + (set.Count == n
                ? L.T("すべて")
                : set.Count.ToString(CultureInfo.InvariantCulture) + "/"
                  + n.ToString(CultureInfo.InvariantCulture));
        var parts = new List<string> { Part(L.T("自キャラ"), _selfChars), Part(L.T("相手キャラ"), _foeChars) };
        return string.Join(" / ", parts);
    }

    /// <summary>左側の列の見出しを作る。最初の列の名前は段で変わるので<see cref="GroupTitle"/>を使う。</summary>
    private StatsGroupHeader LeadHeader(StatsLayoutLead lead)
        => new(lead,
               lead.Column.Field == StatsGroupField.Name ? GroupTitle : StatsText.Word(lead.Column.Label),
               _groupSort?.Lead == lead.Column.Field, _groupDescending);

    /// <summary>読んであるデータから画面の中身をすべて作り直す。段・絞り込み・並べ替え・表示の切り替えのどれを変えたときも呼ぶ。</summary>
    private void Apply()
    {
        _applying = true;
        try
        {
            Sections.Clear();
            foreach (var s in _visibleSections)
                Sections.Add(new StatsSectionTab(s, StatsSections.Display(s), s == Section));

            SelfChips.Clear();
            FoeChips.Clear();
            foreach (var i in ReplayLabels.DisplayOrder)
            {
                var label = ReplayLabels.Characters[i];
                SelfChips.Add(new StatsCharChip(i, label, false, _selfChars.Contains(i)));
                FoeChips.Add(new StatsCharChip(i, label, true, _foeChars.Contains(i)));
            }
            FoeHint = Section == StatsSection.StoryExtra ? L.T(FoeHintStory) : "";

            Crumbs.Clear();
            Fixed.Clear();
            Cards.Clear();
            Groups.Clear();
            GroupColumns.Clear();
            GroupHeaders.Clear();
            GroupsGain.Clear();
            GroupColumnsGain.Clear();
            GroupHeadersGain.Clear();
            Rows.Clear();
            Headers.Clear();
            Notes.Clear();
            Definitions.Clear();
            MatrixRows.Clear();
            MatrixLegend.Clear();
            RecordColumns.Clear();
            RecordRows.Clear();
            RecordNotes.Clear();
            SelectedGroup = null;
            SelectedRow = null;

            FilterSummary = MakeFilterSummary();

            if (_payload is not StatsPayload payload)
            {
                // 読めていないのに「0件」と表示しないように件数を消す
                CountText = "";
                EmptyText = null;
                NotesSummary = "";
                HasFixed = false;
                HasCards = false;
                IsLeaf = false;
                CanShowMatrix = false;
                ShowMatrix = false;
                CanShowRecords = false;
                ShowRecords = false;
                ShowGroups = false;
                ShowGain = false;
                GroupCaption = "";
                GainCaption = "";
                MatrixTitle = "";
                RecordsTitle = "";
                return;
            }

            Notes.Add(StatsNotes.Sessions(payload));
            Notes.Add(StatsNotes.Counts(payload));
            Notes.Add(L.T("DB: {0}　読み込み: {1}", TrackerDb.MainDbPath ?? L.T("（未設定）"), ReadAtText()));
            NotesSummary = L.T("読み込み {0}", ReadAtText());
            foreach (var d in StatsDefinitions.All(payload)) Definitions.Add(d);

            var view = new StatsView(payload, Section, _path, IncludeForeign,
                                     new StatsCharFilter(_selfChars, _foeChars));
            // 設定の列の順と隠す列を反映する。検査用の出力では呼ばないので出力は利用者の設定で変わらない
            view.UseLayout(_columnOrder, _hiddenColumns);
            foreach (var c in view.Crumbs()) Crumbs.Add(c);
            foreach (var x in view.Fixed()) Fixed.Add(x);
            HasFixed = Fixed.Count > 0;
            // 最初のグループの左には区切りの線を出さない
            var groups = view.Cards();
            for (var i = 0; i < groups.Count; i++) Cards.Add(groups[i] with { IsFirst = i == 0 });
            HasCards = Cards.Count > 0;

            IsLeaf = view.IsLeaf;
            GroupTitle = view.NextLevel is StatsLevel nextLevel ? L.T(nextLevel.Title) : "";
            var aggCols = view.GroupColumns;
            var leadCols = view.LeadColumns;
            // 段が変わって並べ替えの列がなくなったら既定の順に戻す。2枚目の表だけにある列（区間スコア）でも並べ替えられるので両方の表を調べる
            var gainColsForSort = view.GroupColumnsGain;
            if (_groupSort is StatsGroupSortKey gk
                && !StatsSort.CanSort(gk, aggCols, leadCols)
                && !StatsSort.CanSort(gk, gainColsForSort, leadCols))
                _groupSort = null;
            foreach (var x in view.LeadLayout)
                GroupHeaders.Add(LeadHeader(x));
            foreach (var c in aggCols)
                GroupColumns.Add(new StatsAggHeader(
                    c, _groupSort is { Lead: null, Value: { } v, Stat: { } st }
                       && v == c.Value && st == c.Stat, _groupDescending));
            var groupRows = view.Groups();
            var gainCols = gainColsForSort;
            // 2枚の表は同じScrollViewerの中にあるので広い方に合わせる
            GroupsWidth = TableSidePadding * 2 + leadCols.Sum(c => c.Width)
                          + Math.Max(aggCols.Sum(c => c.Width), gainCols.Sum(c => c.Width));
            var matrix = view.Matrix();
            CanShowMatrix = matrix is not null;
            ShowMatrix = MatrixOn && matrix is not null;
            var records = view.Records();
            CanShowRecords = records is not null;
            // いまは同じ段で両方が出ることはない（全組み合わせ表はMatch、キャラ別記録はStoryとExtraだけ）。両方出せるようになっても重ねて描かないように全組み合わせ表を優先する
            ShowRecords = RecordsOn && records is not null && !ShowMatrix;
            ShowGroups = !view.IsLeaf && !ShowMatrix && !ShowRecords;
            ShowGain = ShowGroups && view.HasGain;
            GroupCaption = view.GroupCaption;
            GainCaption = view.GainCaption;
            var gainRows = ShowGain ? view.GroupsGain() : [];

            // 並べ替えの列がどちらの表にあるかで先に並べる表を決める
            var inLead = _groupSort is StatsGroupSortKey k1
                         && StatsSort.CanSort(k1, aggCols, leadCols);
            var inGain = _groupSort is StatsGroupSortKey k2 && ShowGain
                         && StatsSort.CanSort(k2, gainCols, leadCols);
            // 軸を渡すのは名前の列がキャラかどうかで並べ方が変わるため
            var groupAxis = view.NextLevel?.Axis;
            if (_groupSort is StatsGroupSortKey key && inLead)
                StatsSort.Groups(groupRows, key, _groupDescending, aggCols, groupAxis);

            // 上下で同じ行を見比べられるように、並べ替えていない方の表の順を合わせる
            if (ShowGain)
            {
                if (!inLead && inGain && _groupSort is StatsGroupSortKey gk2)
                {
                    StatsSort.Groups(gainRows, gk2, _groupDescending, gainCols, groupAxis);
                    Align(groupRows, gainRows);
                }
                else
                {
                    Align(gainRows, groupRows);
                }
                foreach (var x in view.LeadLayout)
                    GroupHeadersGain.Add(LeadHeader(x));
                foreach (var c in gainCols)
                    GroupColumnsGain.Add(new StatsAggHeader(
                        c, _groupSort is { Lead: null, Value: { } gv, Stat: { } gst }
                           && gv == c.Value && gst == c.Stat, _groupDescending));
                foreach (var g in Flatten(gainRows)) GroupsGain.Add(g);
            }

            foreach (var g in Flatten(groupRows)) Groups.Add(g);

            MatrixTitle = matrix?.Title ?? "";
            if (ShowMatrix && matrix is StatsMatrix mx)
            {
                foreach (var r in mx.Rows) MatrixRows.Add(r);
                foreach (var t in mx.Legend) MatrixLegend.Add(t);
            }
            RecordsTitle = records?.Title ?? "";
            if (ShowRecords && records is StatsRecordsTable rec)
            {
                RecordsWidth = TableSidePadding * 2 + rec.Width;
                foreach (var c in rec.Columns) RecordColumns.Add(c);
                foreach (var r in rec.Rows) RecordRows.Add(r);
                foreach (var t in rec.Notes) RecordNotes.Add(t);
            }

            if (view.IsLeaf)
            {
                var cols = view.Columns;
                // 区分によって列が違う。並べ替えの列がなくなったまま並べ替えると例外になるので既定の順に戻す
                if (!Array.Exists(cols, c => c.Field == _leafSort))
                {
                    _leafSort = StatsLeafQuery.DefaultLeafSort;
                    _leafDescending = true;
                }
                LeafWidth = TableSidePadding * 2 + cols.Sum(c => c.Width);
                foreach (var col in cols)
                    Headers.Add(new StatsLeafHeader(col, col.Field == _leafSort, _leafDescending));
                var leafRows = view.LeafRows();
                // LeafRowsは既定の順で返す。既定の順のままもう一度並べ替えると同じ日時の行が逆になる
                if (_leafSort != StatsLeafQuery.DefaultLeafSort || !_leafDescending)
                    StatsSort.Leaf(leafRows, _leafSort, _leafDescending, cols);
                foreach (var r in leafRows) Rows.Add(r);
            }

            // StoryとExtraは1行が1ラウンド。除いた件数の単位はどの区分でもマッチ
            var rounds = Section == StatsSection.StoryExtra;
            CountText = L.T(rounds ? "{0}ラウンド中{1}ラウンド" : "{0}件中{1}件",
                            view.BaseCount.ToString("N0", CultureInfo.InvariantCulture),
                            view.RowCount.ToString("N0", CultureInfo.InvariantCulture))
                        + (payload.Skips[Section] > 0
                           ? L.T("（自分のサイドを特定できず除外した{0}マッチを含みません）", payload.Skips[Section]) : "");

            // 記録がないのか絞り込みで0件になったのかを分けて書く
            EmptyText = view.RowCount > 0 ? null
                : view.SectionCount == 0
                    ? L.T("この区分にはまだ記録がありません。")
                    : L.T(rounds ? "絞り込み条件に該当する記録がありません（この区分には{0}ラウンドあります）。"
                                 : "絞り込み条件に該当する記録がありません（この区分には{0}件あります）。",
                          view.SectionCount.ToString("N0", CultureInfo.InvariantCulture));
        }
        finally
        {
            _applying = false;
            OnPropertyChanged(nameof(CanGoUp));
            OnPropertyChanged(nameof(CanGoBack));
            OnPropertyChanged(nameof(CanGoForward));
            GoBackCommand.NotifyCanExecuteChanged();
            GoForwardCommand.NotifyCanExecuteChanged();
        }
    }
}
