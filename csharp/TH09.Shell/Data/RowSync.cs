using System.Collections.ObjectModel;

namespace TH09.Shell.Data;

/// <summary>一覧の行を、変わった行だけ直して読み直した内容に合わせる。</summary>
/// <remarks>Clearして入れ直すとListBoxの表示位置が先頭に戻る。自動で読み直すたびに、利用者が見ていた位置が失われてしまう。</remarks>
internal static class RowSync
{
    /// <summary><paramref name="rows"/>を<paramref name="desired"/>の並びに合わせる。</summary>
    /// <param name="key">行の番号（<c>replay_id</c>など）。読み直した行は別のインスタンスなので同じ行かどうかを番号で決める。</param>
    /// <param name="same">2つの行の中身が同じか。同じなら前のインスタンスを残す。nullなら必ず新しい行に替える。</param>
    public static void SyncRows<T>(ObservableCollection<T> rows, IReadOnlyList<T> desired,
                                   Func<T, long> key, Func<T, T, bool>? same = null)
    {
        var keep = new HashSet<long>(desired.Select(key));
        for (var i = rows.Count - 1; i >= 0; i--)
            if (!keep.Contains(key(rows[i]))) rows.RemoveAt(i);

        for (var i = 0; i < desired.Count; i++)
        {
            var want = desired[i];
            var id = key(want);
            if (i < rows.Count && key(rows[i]) == id)
            {
                if (same is null || !same(rows[i], want)) rows[i] = want;
                continue;
            }
            // 後ろにある同じ番号の行を外して、この位置に入れる
            for (var j = i + 1; j < rows.Count; j++)
            {
                if (key(rows[j]) != id) continue;
                if (same is not null && same(rows[j], want)) want = rows[j];
                rows.RemoveAt(j);
                break;
            }
            rows.Insert(i, want);
        }
        // 同じ番号の行が重複していると末尾に余ることがある
        while (rows.Count > desired.Count) rows.RemoveAt(rows.Count - 1);
    }
}
