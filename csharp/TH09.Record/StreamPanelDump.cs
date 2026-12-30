using System.Globalization;

namespace TH09.Record;

/// <summary>配信パネルのSB / PB / Target / WRの計算結果（<see cref="StreamBests"/>）をTSVで出す。読み取り専用で開くので本物の本体DBを渡してもよい。</summary>
/// <remarks>件数の行（<c>count</c>）も出す。比べる側が「どちらも0行だったので一致した」を見分けられるようにするため。</remarks>
public static class StreamPanelDump
{
    public const string Flag = "--dump-stream-panel";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <param name="configPath">TargetとWRを読む設定ファイル。読むだけなので本物を渡してもよい。<c>null</c>なら0件とみなす。</param>
    /// <param name="sids">出すマッチ。空なら最も新しい1本。</param>
    /// <returns>0 = 出せた、1 = DBを開けない。</returns>
    public static int Run(TextWriter w, string dbPath, string? configPath, bool ownOnly, IReadOnlyList<long> sids)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(sids);
        using var db = RecordDb.OpenReadOnly(dbPath);
        if (db is null)
        {
            Console.Error.WriteLine("本体DBを読み取り専用で開けません: " + dbPath);
            return 1;
        }
        var c = db.Connection;

        Row(w, "opt", "own_only", ownOnly ? "1" : "0", "sids", sids.Count == 0 ? "~" : Join(sids),
            "config", configPath ?? "~");

        var targets = new List<StreamTargetEntry>();
        if (configPath is not null)
        {
            var loaded = StreamTargets.Load(configPath);
            targets.AddRange(loaded.Entries);
            foreach (var e in loaded.Entries)
                // クリアボーナスも出す。勝った面のTargetとWRに足した値が利用者の入力か自分のものかを出力から分かるようにするため
                Row(w, "target", N(e.Mode), N(e.Difficulty), N(e.Character), N(e.Stage), N(e.Round),
                    N(e.Target), N(e.Wr), N(e.ClearBonus));
            foreach (var note in loaded.Notes)
                Row(w, "note", note.Key, note.Kind, note.Text, note.Form ?? "", note.Used ?? "", note.Alt ?? "");
        }

        // クリアボーナスが見つかった面と見つからなかった面の行数。sidsで絞らない全体の数で、検査が別のSQLで数えた値と比べる
        var (_, cbWith, cbWithout) = SelfBests.BestTableRaw(c, ownOnly: ownOnly);
        Row(w, "cbstat", "with_bonus", N(cbWith), "without_bonus", N(cbWithout));

        // nullは最も新しい1本を表す
        long?[] live = sids.Count == 0 ? [null] : sids.Select(x => (long?)x).ToArray();
        var shown = 0;
        var stageRows = 0;
        var matchRows = 0;
        foreach (var sid in live)
        {
            var v = StreamBests.BuildSessionPanel(c, sid, targets, ownOnly);
            if (v is null)
            {
                Row(w, "panel", sid is null ? "~" : N(sid.Value), "none");
                continue;
            }
            shown++;
            Row(w, "panel", N(v.Session), "head", N(v.Mode), N(v.Difficulty), N(v.Character));
            foreach (var st in v.Stages)
            {
                stageRows++;
                // round = 面の途中のラウンドの終わり、stage = 面の終わり
                var spot = st.Round is null ? "stage" : "round";
                Row(w, spot, N(v.Session), N(st.Stage), N(st.Round), N(st.Opponent), B(st.Running),
                    B(st.Won));
                foreach (var item in st.Items)
                    Row(w, "item", N(v.Session), spot, N(st.Stage), N(st.Round), item.Kind, N(item.Value),
                        N(item.Delta), Src(item.Source), N(item.UsedRound), B(item.Fallback));
            }
            if (v.Match is { } m)
            {
                matchRows++;
                Row(w, "match", N(v.Session), N(m.Opponent), B(m.Running));
                foreach (var item in m.Items)
                    Row(w, "item", N(v.Session), "match", "~", "~", item.Kind, N(item.Value),
                        N(item.Delta), Src(item.Source), N(item.UsedRound), B(item.Fallback));
            }
        }

        Row(w, "count", "targets", N(targets.Count), "sessions", N(shown), "stages", N(stageRows),
            "match", N(matchRows));

        // 同じキャッシュを使い続けて同じマッチをもう一度計算する。キャッシュを作り直した回数の累計を出す。キャッシュなしの結果と一致したかどうかも出す
        var cache = new StreamBestsCache();
        var built = 0;
        foreach (var sid in live)
        {
            var before = StreamBestsCache.Builds;
            var kept = Text(StreamBests.BuildSessionPanel(c, sid, targets, ownOnly, cache));
            built += StreamBestsCache.Builds - before;
            var same = kept == Text(StreamBests.BuildSessionPanel(c, sid, targets, ownOnly));
            Row(w, "cache", sid is null ? "~" : N(sid.Value), N(built), B(same));
        }
        return 0;
    }

    /// <summary>2つの計算結果を比べるために1つの文字列にする。</summary>
    private static string Text(StreamPanelView? v) => v is null
        ? "~"
        : string.Join("\n", v.Stages.Append(v.Match).Where(s => s is not null).Select(s =>
            s!.ToString() + " " + string.Join(";", s.Items.Select(i => i.ToString()))));

    private static string Src(BestSource? s) => s is null ? "~" : s.Text();

    private static string N(long? v) => v is null ? "~" : v.Value.ToString(Inv);

    private static string N(long v) => v.ToString(Inv);

    private static string N(int v) => v.ToString(Inv);

    private static string B(bool v) => v ? "1" : "0";

    private static string Join(IEnumerable<long> ids) => string.Join(",", ids.Select(x => x.ToString(Inv)));

    private static void Row(TextWriter w, params string[] cells) => w.Write(string.Join("\t", cells) + "\n");
}
