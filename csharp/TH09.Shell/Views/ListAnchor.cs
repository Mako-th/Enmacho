using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using TH09.Shell.ViewModels;

namespace TH09.Shell.Views;

/// <summary>一覧の行を更新しても見えている行の画面上の位置が変わらないようにする。</summary>
/// <remarks>
/// スクロール量は変わらないので上に行が増えると見ている行が下へずれる。更新の前に位置を覚え、更新の後にスクロール量を直す。
/// 選択した行へListBoxが自動でスクロールした分も元に戻る。
/// 一覧の先頭を見ているときは増えた行が見えるように先頭のままにする。
/// </remarks>
internal sealed class ListAnchor
{
    private readonly ListBox _list;
    private readonly Func<object?, long?> _keyOf;
    private readonly List<(long Key, double Y)> _seen = [];
    private ISyncsRows? _source;
    private bool _taken;
    private Vector _offset;

    private ListAnchor(ListBox list, Func<object?, long?> keyOf) => (_list, _keyOf) = (list, keyOf);

    /// <summary>一覧に取り付ける。更新の前後は<c>DataContext</c>の<see cref="ISyncsRows"/>が知らせる。</summary>
    /// <param name="list">対象の一覧。</param>
    /// <param name="keyOf">行の番号を返す関数。更新すると行のオブジェクトが別のものになるため番号で対応を取る。</param>
    public static void Attach(ListBox list, Func<object?, long?> keyOf)
    {
        var anchor = new ListAnchor(list, keyOf);
        list.AttachedToVisualTree += (_, _) => anchor.Watch(list.DataContext as ISyncsRows);
        list.DetachedFromVisualTree += (_, _) => anchor.Watch(null);
        list.DataContextChanged += (_, _) => anchor.Watch(list.IsAttachedToVisualTree() ? list.DataContext as ISyncsRows : null);
    }

    private void Watch(ISyncsRows? source)
    {
        if (ReferenceEquals(source, _source)) return;
        if (_source is not null)
        {
            _source.RowsSyncing -= Take;
            _source.RowsSynced -= Restore;
        }
        _source = source;
        if (source is null) return;
        source.RowsSyncing += Take;
        source.RowsSynced += Restore;
    }

    private void Take()
    {
        _seen.Clear();
        _taken = _list.IsEffectivelyVisible && _list.Scroll is not null;
        if (!_taken) return;
        _offset = _list.Scroll!.Offset;
        if (_offset.Y <= 0) return;
        foreach (var row in _list.GetRealizedContainers())
            if (row.IsVisible && _keyOf(row.DataContext) is long key && row.TranslatePoint(default, _list) is { } at
                && at.Y + row.Bounds.Height > 0 && at.Y < _list.Bounds.Height)
                _seen.Add((key, at.Y));
        _seen.Sort((a, b) => a.Y.CompareTo(b.Y));
    }

    private void Restore()
    {
        if (!_taken || _list.Scroll is not { } scroll) return;
        _taken = false;
        _list.UpdateLayout();
        if (_offset.Y <= 0)
        {
            scroll.Offset = _offset;
            return;
        }
        var places = new Dictionary<long, int>();
        for (var i = 0; i < _list.ItemCount; i++)
            if (_keyOf(_list.Items[i]) is long key) places.TryAdd(key, i);
        // 見えていた行のうち、残っているいちばん上の行で合わせる
        foreach (var (key, y) in _seen)
        {
            if (!places.TryGetValue(key, out var index)) continue;
            // 画面の外の行にはコントロールがないのでいったん画面に入れてから元の高さに合わせる
            _list.ScrollIntoView(index);
            _list.UpdateLayout();
            if (_list.ContainerFromIndex(index)?.TranslatePoint(default, _list) is { } at)
                scroll.Offset = new Vector(_offset.X, scroll.Offset.Y + at.Y - y);
            return;
        }
    }
}
