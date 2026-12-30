using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Data.Sqlite;
using TH09.Record;
using TH09.Shell.Data;

namespace TH09.Shell.ViewModels;

/// <summary>まとめるウィンドウに並べる相手の名前1つ分の行。</summary>
internal sealed partial class PlayerMergeName : ObservableObject
{
    public required string Name { get; init; }

    /// <summary>この名前の相手とのマッチの数。</summary>
    public required int Count { get; init; }

    /// <summary>右クリックした相手の名前（まとめた相手なら元の名前のどれか）に似ているかどうか。最初から選択済みの名前では<c>false</c>。</summary>
    public required bool IsSimilar { get; init; }

    /// <summary>この名前が今入っている別のまとまりの表示名。なければ<c>null</c>。</summary>
    public required string? OtherGroup { get; init; }

    /// <summary>すでにどれかのまとまり（このウィンドウで変えているまとまりを含む）に入っている名前かどうか。色を変える。</summary>
    public required bool IsMerged { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GroupText))]
    [NotifyPropertyChangedFor(nameof(NoteText))]
    public partial bool IsChecked { get; set; }

    public string CountText => L.T("{0}件", ctx: "merge", Count.ToString("N0", CultureInfo.InvariantCulture));

    public string SimilarText => IsSimilar ? L.T("似た名前") : "";

    /// <summary>名前の右に注記を出すかどうか。</summary>
    public bool HasNote => IsSimilar || OtherGroup is not null;

    /// <summary>別のまとまりに入っている名前の注記。選択中なら、保存するとこのまとまりへ移ることを知らせる。</summary>
    public string GroupText => OtherGroup is null ? ""
        : IsChecked ? L.T("保存すると「{0}」から移します。", OtherGroup) : L.T("「{0}」にまとめ済み", OtherGroup);

    /// <summary>名前の右に出す注記。</summary>
    public string NoteText => IsSimilar && OtherGroup is not null ? SimilarText + "  " + GroupText : SimilarText + GroupText;
}

/// <summary>同じ人の別の名前をまとめるウィンドウの中身。</summary>
internal sealed partial class PlayerMergeViewModel : ObservableObject
{
    private readonly string? _mainDb;
    private readonly long? _editing;
    private readonly List<PlayerMergeName> _all;
    private readonly List<string> _opponents;

    private PlayerMergeViewModel(string? mainDb, long? editing, string displayName,
                                 List<PlayerMergeName> names, List<string> opponents)
    {
        _mainDb = mainDb;
        _editing = editing;
        _all = names;
        _opponents = opponents;
        DisplayName = displayName;
        Filter = "";
        foreach (var n in _all)
            n.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(PlayerMergeName.IsChecked)) return;
                Error = null;
                OnPropertyChanged(nameof(CanSave));
            };
        ApplyFilter();
    }

    /// <summary>ウィンドウの見出し。</summary>
    public string Heading => _editing is null ? L.T("ほかの名前とまとめる") : L.T("まとめ方を変える");

    /// <summary>「表示する名前」の欄。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    public partial string DisplayName { get; set; }

    [ObservableProperty]
    public partial string Filter { get; set; }

    /// <summary>一覧の並び順の名前。位置は<see cref="SortIndex"/>と同じ。</summary>
    public IReadOnlyList<string> SortChoices =>
    [
        L.T("似た名前を優先"), L.T("名前（昇順）"), L.T("名前（降順）"), L.T("件数（多い順）"), L.T("件数（少ない順）"),
    ];

    /// <summary>一覧の並び順。<see cref="SortChoices"/>の位置。</summary>
    [ObservableProperty]
    public partial int SortIndex { get; set; }

    /// <summary>保存できなかった理由。</summary>
    [ObservableProperty]
    public partial string? Error { get; set; }

    /// <summary>絞り込みの後に出す行。</summary>
    public ObservableCollection<PlayerMergeName> Names { get; } = [];

    /// <summary>すべての行。</summary>
    public IReadOnlyList<PlayerMergeName> AllNames => _all;

    public bool CanSave => PlayerGroups.CleanName(DisplayName).Length > 0 && _all.Any(n => n.IsChecked);

    partial void OnDisplayNameChanged(string value) => Error = null;

    partial void OnFilterChanged(string value) => ApplyFilter();

    partial void OnSortIndexChanged(int value) => ApplyFilter();

    // 名前は大文字と小文字・全角と半角を区別せずに比べる。同じになる名前と同じ件数の名前は、元の文字の順にして並びを決める
    private IEnumerable<PlayerMergeName> Sorted() => SortIndex switch
    {
        1 => _all.OrderBy(n => Fold(n.Name), StringComparer.Ordinal).ThenBy(n => n.Name, StringComparer.Ordinal),
        2 => _all.OrderByDescending(n => Fold(n.Name), StringComparer.Ordinal)
                 .ThenByDescending(n => n.Name, StringComparer.Ordinal),
        3 => _all.OrderByDescending(n => n.Count).ThenBy(n => n.Name, StringComparer.Ordinal),
        4 => _all.OrderBy(n => n.Count).ThenBy(n => n.Name, StringComparer.Ordinal),
        _ => _all,
    };

    // 選択した行は絞り込みで隠さない。見えない名前を保存しないようにするため
    private void ApplyFilter()
    {
        var want = Fold(Filter ?? "");
        Names.Clear();
        foreach (var n in Sorted())
            if (want.Length == 0 || n.IsChecked || Fold(n.Name).Contains(want, StringComparison.Ordinal))
                Names.Add(n);
    }

    /// <summary>まとめ方を保存する。</summary>
    /// <returns>保存できたかどうか。できなければ理由を<see cref="Error"/>に入れる。</returns>
    public bool TrySave()
    {
        if (_mainDb is null)
        {
            Error = L.T("本体DBの場所が不明なため、まとめ方を保存できません。");
            return false;
        }
        var display = PlayerGroups.CleanName(DisplayName);
        PlayerGroupStatus status;
        try
        {
            status = PlayerGroups.Save(_mainDb, _editing, display,
                                       _all.Where(n => n.IsChecked).Select(n => n.Name), _opponents);
        }
        catch (Exception ex)
        {
            LogSource.Error(Category, "まとめ方を保存できませんでした: " + LogSource.Describe(ex));
            Error = L.T("保存できませんでした: {0}", Reason(ex));
            return false;
        }
        Error = status switch
        {
            PlayerGroupStatus.NameEmpty => L.T("表示する名前を入力してください。"),
            PlayerGroupStatus.NoneSelected => L.T("まとめる名前を選択してください。"),
            PlayerGroupStatus.NameUsedByGroup =>
                L.T("「{0}」はほかのまとめの表示名です。別の名前を入力してください。", display),
            PlayerGroupStatus.NameUsedByOpponent =>
                L.T("「{0}」はまとめに含めていない相手の名前です。その名前も選択するか、別の名前を入力してください。", display),
            _ => null,
        };
        if (Error is not null) return false;
        LogSource.Info(Category, status == PlayerGroupStatus.Saved ? "まとめ方を保存した" : "まとめを外した");
        return true;
    }

    internal const string Category = "統計";

    /// <summary>保存や削除の失敗の理由。ほかの処理がロックを持っているときは例外の文ではなく次にすることを返す。</summary>
    internal static string Reason(Exception ex)
    {
        // 5 = SQLITE_BUSY、6 = SQLITE_LOCKED
        if (ex is SqliteException { SqliteErrorCode: 5 or 6 })
            return L.T("本体DBをほかの処理が使っています。時間をおいて再度実行してください。");
        return FailureReason.Of(ex);
    }

    /// <summary>ウィンドウの中身を作る。</summary>
    /// <param name="mainDb">保存先の本体DB。<c>null</c>なら保存は失敗する。</param>
    /// <param name="rows">統計が読んだ対戦の行。件数と記録にある相手の名前をここから取る。</param>
    /// <param name="groups">今のまとめ。</param>
    /// <param name="editing">右クリックした行がまとめた相手ならその<c>player_id</c>。違えば<c>null</c>。</param>
    /// <param name="clicked">右クリックした行の名前。まとめた相手なら表示名。</param>
    /// <param name="includeForeign">件数に他人のリプレイを含めるかどうか。</param>
    /// <param name="ownNames">自分の名前。選択していなければ一覧に出さない。</param>
    /// <param name="ignoreCase">自分の名前と比べるときに大文字と小文字を区別しないかどうか。</param>
    public static PlayerMergeViewModel Create(
        string? mainDb, IReadOnlyList<StatsMatchRow> rows, IReadOnlyList<PlayerGroup> groups,
        long? editing, string clicked, bool includeForeign, IReadOnlyList<string> ownNames, bool ignoreCase)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var opponents = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in rows)
        {
            if (r.RawOpponentName.Length == 0) continue;
            opponents.Add(r.RawOpponentName);
            if (includeForeign || r.IsOwn)
                counts[r.RawOpponentName] = counts.GetValueOrDefault(r.RawOpponentName) + 1;
        }

        var current = groups.FirstOrDefault(g => g.PlayerId == editing);
        var chosen = new HashSet<string>(current?.Names ?? [clicked], StringComparer.Ordinal);
        var groupOf = groups.Where(g => g.PlayerId != current?.PlayerId)
                            .SelectMany(g => g.Names.Select(n => (Name: n, g.DisplayName)))
                            .ToDictionary(x => x.Name, x => x.DisplayName, StringComparer.Ordinal);
        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var likeness = chosen.Append(clicked).Select(Fold).Where(s => s.Length > 0).Distinct().ToList();

        var names = counts.Keys.Concat(chosen).Concat(groupOf.Keys)
            .Distinct(StringComparer.Ordinal)
            .Where(n => chosen.Contains(n)
                        || !ownNames.Any(own => string.Equals(own.Trim(), n.Trim(), comparison)))
            .Select(n =>
            {
                var folded = Fold(n);
                return new PlayerMergeName
                {
                    Name = n,
                    Count = counts.GetValueOrDefault(n),
                    IsSimilar = !chosen.Contains(n) && folded.Length > 0 && likeness.Any(
                        x => folded.StartsWith(x, StringComparison.Ordinal)
                             || x.StartsWith(folded, StringComparison.Ordinal)),
                    OtherGroup = groupOf.GetValueOrDefault(n),
                    IsMerged = groupOf.ContainsKey(n) || (current is not null && chosen.Contains(n)),
                    IsChecked = chosen.Contains(n),
                };
            })
            .OrderByDescending(x => x.IsChecked)
            .ThenByDescending(x => x.IsSimilar)
            .ThenByDescending(x => x.Count)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .ToList();

        return new PlayerMergeViewModel(mainDb, current?.PlayerId, current?.DisplayName ?? clicked, names,
                                        [.. opponents]);
    }

    // 半角カタカナ（U+FF66〜U+FF9D）の並びに対応する全角の文字
    private const string Katakana = "ヲァィゥェォャュョッーアイウエオカキクケコサシスセソタチツテトナニヌネノハヒフヘホマミムメモヤユヨラリルレロワン";

    // Voiced = 濁点が付くと1つ後ろの文字になる文字、SemiVoiced = 半濁点が付くと2つ後ろの文字になる文字
    private const string Voiced = "カキクケコサシスセソタチツテトハヒフヘホ";
    private const string SemiVoiced = "ハヒフヘホ";

    /// <summary>似た名前の判定と絞り込みで比べる形にする。大文字と小文字、全角と半角、空白の違いをなくす。</summary>
    /// <remarks><c>InvariantGlobalization=true</c>でビルドしていて<c>String.Normalize</c>が使えないので自分で置き換える。</remarks>
    internal static string Fold(string name)
    {
        var folded = new StringBuilder(name.Length);
        foreach (var raw in name)
        {
            var c = raw;
            // 全角の英数字と記号
            if (c is >= '\uFF01' and <= '\uFF5E') c = (char)(c - 0xFEE0);
            else if (c is >= '\uFF66' and <= '\uFF9D') c = Katakana[c - '\uFF66'];
            else if (c is '\uFF9E' or '\uFF9F' && folded.Length > 0)
            {
                var last = folded[^1];
                if (c == '\uFF9E' && last == 'ウ') { folded[^1] = 'ヴ'; continue; }
                if (c == '\uFF9E' && Voiced.Contains(last)) { folded[^1] = (char)(last + 1); continue; }
                if (c == '\uFF9F' && SemiVoiced.Contains(last)) { folded[^1] = (char)(last + 2); continue; }
            }
            if (!char.IsWhiteSpace(c)) folded.Append(c);
        }
        return folded.ToString().ToLowerInvariant();
    }
}
