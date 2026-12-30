using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>配信パネルとプレイタブに出すSB / PB / Target / WRのブロックを本体DBから作る。</summary>
/// <remarks>値は<see cref="TH09.Record.StreamBests"/>が計算し、<see cref="StreamCompareFormat"/>が文字列にする。<c>TH09.Record</c>はWindows専用なのでほかのOSでは空を返す。</remarks>
internal static class StreamBlockSource
{
    /// <summary>画面は250msごとに読み直すので計算の途中の結果を使い回す。型は<see cref="StreamBestsCache"/>。Windows専用なので<c>object</c>で持つ。</summary>
    private static object? _cache;

    /// <summary>ブロックを作る。読めなければ空を返し、例外は出さない。</summary>
    /// <param name="sid">対象のマッチ。<c>null</c>ならいちばん新しいマッチ。</param>
    /// <param name="targets">TargetとWRの表。空ならこの2項目は「—」になる。</param>
    /// <param name="panel">計算した値。読めなければ<c>null</c>。診断が同じDBを開き直さずに使う。</param>
    /// <param name="hidden">出さない項目の名前。<c>null</c>なら4項目とも出す。</param>
    /// <param name="narrow">配信パネルの幅で作るか。<c>true</c>なら出所を省く（<see cref="StreamCompareFormat.ComposeItem"/>）。</param>
    public static IReadOnlyList<PlayInsertBlock> Load(string dbPath, long? sid,
        IReadOnlyList<StreamTargetEntry> targets, out StreamPanelView? panel,
        IReadOnlyList<string>? hidden = null, bool narrow = false)
    {
        panel = null;
        if (!OperatingSystem.IsWindows()) return [];
        try
        {
            using var record = RecordDb.OpenReadOnly(dbPath);
            if (record is null) return [];
            panel = StreamBests.BuildSessionPanel(record.Connection, sid, targets,
                                                  cache: (StreamBestsCache)(_cache ??= new StreamBestsCache()));
            return panel is null ? [] : StreamCompareFormat.ComposeBlocks(panel, hidden, narrow);
        }
        catch (Exception)
        {
            // ブロックがなくても本文は表示できるので理由は返さない
            panel = null;
            return [];
        }
    }
}
