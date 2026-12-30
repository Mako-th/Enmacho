namespace TH09.Shell.Data;

/// <summary>プレイタブと配信パネルが1回に読む内容。</summary>
/// <param name="Progress">本文。読めなければ<c>null</c>。</param>
/// <param name="Error">読めなかった理由。</param>
/// <param name="NoDb">本体DBがないかどうか。なければ画面は本文を消す。読み取りに失敗しただけなら前の本文を残す。</param>
internal sealed record LiveRead(PlayProgress? Progress, string? Error, bool NoDb)
{
    /// <summary>本体DBを読んで本文を作る。例外は出さず、理由を<see cref="Error"/>に入れる。</summary>
    /// <param name="blockLookup">マッチのIDからSB / PB / Target / WRのブロックを作る関数。</param>
    public static LiveRead Load(int dots, bool narrow, Func<long, IReadOnlyList<PlayInsertBlock>> blockLookup)
    {
        try
        {
            if (!TrackerDb.MainDbExists)
                return new LiveRead(null,
                    TrackerDb.MainDbPath is null
                        ? L.T("本体DBの場所が未設定です。")
                        : L.T("本体DBが見つかりません: {0}", TrackerDb.MainDbPath),
                    NoDb: true);
            using var db = TrackerDb.OpenMainDb();
            return new LiveRead(PlayLiveQuery.Load(db, dots, narrow, blockLookup), null, NoDb: false);
        }
        catch (Exception ex)
        {
            return new LiveRead(null, L.T("本体DBを読み込めませんでした: {0}", ex.Message), NoDb: false);
        }
    }

    /// <summary>SB / PB / Target / WRのブロックを作る。目標の値はいまの設定（<see cref="AppSettingsSource.Current"/>）から読む。</summary>
    /// <param name="hidden">出さない項目。プレイタブと配信パネルで設定が分かれている。</param>
    public static IReadOnlyList<PlayInsertBlock> Blocks(long sid, IReadOnlyList<string>? hidden, bool narrow)
    {
        if (TrackerDb.MainDbPath is not string path || !OperatingSystem.IsWindows()) return [];
        return StreamBlockSource.Load(path, sid, AppSettingsSource.Current.StreamTargets, out _, hidden, narrow);
    }
}
