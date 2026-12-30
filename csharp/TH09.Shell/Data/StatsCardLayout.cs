namespace TH09.Shell.Data;

/// <summary>要約カードの並び・非表示・区切りの設定を、画面に出すカードに反映する。</summary>
/// <remarks>
/// 設定の形は内訳表の列（<see cref="StatsLayout"/>）と同じで、<c>区切り:</c>で始まる項目が区切りになる。カードの区切りは線だけなので名前は表示しない。先頭の区切りも表示しない。
/// 反映するのは画面に出すときだけ。検査用の出力は設定の影響を受けない。
/// </remarks>
internal static class StatsCardLayout
{
    /// <summary>設定を反映する前のカードの並び。</summary>
    /// <remarks>
    /// カードを作る関数を0件の行で呼ぶ。値は「—」になるが、使うのは名前（<see cref="StatsCard.Key"/>）だけなので構わない。名前の一覧を別に書くと、カードを増やしたときに食い違う。
    /// 仮確定のカードは1件以上あるときしか作られないので最後の群に足しておく。足さないと設定画面に出ず、非表示にできない。
    /// </remarks>
    public static IReadOnlyList<StatsCardGroup> NaturalOf(StatsLayoutPart part)
    {
        ArgumentNullException.ThrowIfNull(part);
        if (part.Page != StatsSection.StoryExtra)
        {
            var groups = StatsLeafQuery.MatchCards([]);
            if (groups.Count > 0)
            {
                var last = groups[^1];
                groups[^1] = new StatsCardGroup([.. last.Cards,
                    new StatsCard(StatsLeafQuery.ProvisionalCardKey, "", "")]);
            }
            return groups;
        }
        return part.Level == StatsLayout.LevelStage
            ? StatsLeafQuery.StoryStageCards([])
            : StatsLeafQuery.StoryPlayCards([]);
    }

    /// <summary>カードに設定の並び・非表示・区切りを反映する。</summary>
    /// <remarks>
    /// 1. 設定の並びの順にカードを並べて区切りの所で群を分ける。非表示のカードは除く
    /// 2. 設定の並びにないカードを元の順と元の群のまま後ろに足す。アプリの更新で増えたカードが前からの設定で出なくなるのを防ぐため
    /// カードのない群は作らない。区切りの線が2本並んだり左端に出たりするのを防ぐため。
    /// </remarks>
    /// <param name="groups">元のカード。</param>
    /// <param name="order">設定の並び。空なら元の並び。</param>
    /// <param name="hidden">表示しないカードの名前。</param>
    public static List<StatsCardGroup> Apply(IReadOnlyList<StatsCardGroup> groups,
                                             IReadOnlyList<string>? order,
                                             IEnumerable<string>? hidden)
    {
        ArgumentNullException.ThrowIfNull(groups);
        var hide = new HashSet<string>(hidden ?? [], StringComparer.Ordinal);
        // 設定がなければ元の並びのまま返す
        if ((order is null || order.Count == 0) && hide.Count == 0) return [.. groups];

        // 同じ名前のカードは2枚ない前提
        var byName = new Dictionary<string, StatsCard>(StringComparer.Ordinal);
        foreach (var group in groups)
        {
            foreach (var card in group.Cards) byName.TryAdd(card.Key, card);
        }

        var outGroups = new List<StatsCardGroup>();
        var current = new List<StatsCard>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        void Flush()
        {
            if (current.Count == 0) return;
            outGroups.Add(new StatsCardGroup(current));
            current = [];
        }
        // 並びの設定が空で非表示の設定だけがあるときは渡されたカードの並びを使う
        var entries = order is { Count: > 0 } ? StatsLayout.ParseOrder(order) : NaturalEntries(groups);
        foreach (var entry in entries)
        {
            if (entry.IsSeparator) { Flush(); continue; }
            if (!used.Add(entry.Name)) continue;
            if (hide.Contains(entry.Name)) continue;
            // 当てはまるカードがない名前は無視する。別の段のカード・古い設定・手で書いた文字列がありうる
            if (byName.TryGetValue(entry.Name, out var card)) current.Add(card);
        }
        Flush();

        // 設定の並びになかったカードを元の群で分けたまま後ろに足す
        var tail = -1;
        for (var g = 0; g < groups.Count; g++)
        {
            foreach (var card in groups[g].Cards)
            {
                if (used.Contains(card.Key) || hide.Contains(card.Key)) continue;
                if (tail != g) { Flush(); tail = g; }
                current.Add(card);
            }
        }
        Flush();
        return outGroups;
    }

    /// <summary>カードの並びを設定と同じ形にする。群と群の間に区切りを1つ入れる。</summary>
    private static List<StatsLayoutEntry> NaturalEntries(IReadOnlyList<StatsCardGroup> groups)
    {
        var list = new List<StatsLayoutEntry>();
        for (var i = 0; i < groups.Count; i++)
        {
            if (i > 0) list.Add(StatsLayoutEntry.Separator(""));
            foreach (var card in groups[i].Cards) list.Add(StatsLayoutEntry.Item(card.Key));
        }
        return list;
    }
}
