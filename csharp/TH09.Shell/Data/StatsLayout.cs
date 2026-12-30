using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>内訳表か要約カードの並びの1要素。項目（列かカード）か区切りのどちらか。</summary>
/// <remarks>区切りも項目と同じ並びに入れる。区切りの追加・削除・移動を並びの変更として扱えるようにするため。</remarks>
/// <param name="Name">項目なら列かカードの名前、区切りなら群の名前（空でもよい）。</param>
internal sealed record StatsLayoutEntry(string Name, bool IsSeparator)
{
    /// <summary>設定ファイル（<c>stats_column_order</c>）に書く文字列。</summary>
    public string Text => IsSeparator ? ConfigStore.StatsSeparatorPrefix + Name : Name;

    public static StatsLayoutEntry Item(string name) => new(name, false);

    public static StatsLayoutEntry Separator(string name) => new(name, true);

    /// <summary><see cref="Text"/>の文字列から元に戻す。</summary>
    public static StatsLayoutEntry Parse(string text)
        => text.StartsWith(ConfigStore.StatsSeparatorPrefix, StringComparison.Ordinal)
            ? Separator(text[ConfigStore.StatsSeparatorPrefix.Length..])
            : Item(text);
}

/// <summary>設定画面の一覧に出す項目。</summary>
/// <param name="Name">設定ファイルに保存する名前。</param>
/// <param name="Where">その列が出る表の名前。要約カードなら空。</param>
internal sealed record StatsLayoutItem(string Name, string Where);

/// <summary>並びの設定の単位（節）。区分・段・要約カードか列かの組み合わせごとに1つ。</summary>
/// <remarks>段でも分けるのは同じ区分でも段によって出るカードと列が違うため。設定ファイルでは<c>story.play.cards</c>のように<see cref="PageKey"/>と<see cref="Key"/>をつないで書く。</remarks>
/// <param name="Level">段の名前（<see cref="StatsLayout.LevelPlay"/>など）。</param>
/// <param name="Cards"><c>true</c> = 要約カード、<c>false</c> = 内訳表の列。</param>
internal sealed record StatsLayoutPart(StatsSection Page, string Level, bool Cards)
{
    /// <summary>設定ファイルのページの名前（<c>story</c> / <c>cpu</c> / <c>net</c> / <c>higan</c> / <c>local</c>）。</summary>
    public string PageKey => StatsSections.Key(Page);

    /// <summary>設定ファイルの節の名前（<c>play.cards</c>や<c>stage.cols</c>）。</summary>
    public string Key => Level + "." + (Cards ? StatsLayout.KindCards : StatsLayout.KindColumns);

    /// <summary>設定画面の一覧に出す小見出し。</summary>
    public string Title
        => StatsLayout.LevelTitle(Level)
           + (Cards ? StatsLayout.CardsTitle : StatsLayout.ColumnsTitle);
}

/// <summary>設定を適用した後の左の列。</summary>
/// <param name="Name">設定ファイルに保存する名前。行の名前の列は空。</param>
/// <param name="Band">2段見出しの上段に出す群の名前。画面に出るのは群の先頭の列だけ。</param>
/// <param name="IsGroupStart">群の先頭か。先頭の列にだけ上段の名前と区切り線を描く。</param>
internal sealed record StatsLayoutLead(StatsGroupColumn Column, string Name,
                                       string Band, bool IsGroupStart);

/// <summary>設定を適用した後の集計列。</summary>
/// <param name="Column">群の名前・区切り・見出し・幅を設定に合わせて変えた列。</param>
/// <param name="Name">設定ファイルに保存する名前。群を変えると<see cref="StatsAggColumn.Label"/>も変わるので元の名前を別に持つ。</param>
internal sealed record StatsLayoutAgg(StatsAggColumn Column, string Name);

/// <summary><see cref="StatsLayout.Apply"/>の途中で使う集計列の群。</summary>
/// <param name="IsStart">前に区切り線を描く群か。</param>
/// <param name="Continued">左の列の群に続く群か。</param>
internal sealed record StatsLayoutBand(string Band, bool IsStart, bool Continued)
{
    public List<StatsAggColumn> Columns { get; } = [];
}

/// <summary>設定を適用した結果。</summary>
/// <param name="Lead">左の列。先頭は必ず行の名前の列。</param>
internal sealed record StatsLayoutResult(IReadOnlyList<StatsLayoutLead> Lead,
                                         IReadOnlyList<StatsLayoutAgg> Agg);

/// <summary>内訳表の列の並び・表示と非表示・区切りの設定を表に適用する。</summary>
/// <remarks>
/// 見出しは2段ある。上段は群（区切り）の名前、下段は列の名前。
/// 設定は列を名前で保存する。段によって列が違うので適用するときにその表にある列だけを使う。
/// 行の名前の列（自キャラ・面など）は動かすことも隠すこともできない。見出しが段ごとに変わるので名前で保存できず、隠すと何の行か分からなくなるため。設定画面にも出さない。
/// いちばん左の区切りは消せない。
/// 設定を使うのは画面に描くときだけ。出力（<see cref="StatsLeafDump"/>）は設定に左右されない。
/// </remarks>
internal static class StatsLayout
{
    /// <summary>プレイ単位の表の名前。設定画面で列が出る表を示すのに使う。</summary>
    public const string WherePlay = "プレイ";

    /// <summary>面ごとの1枚目の表（終了スコアと時間）の名前。</summary>
    public const string WhereStage = "面";

    /// <summary>面ごとの2枚目の表（区間スコア）の名前。</summary>
    public const string WhereGain = "区間";

    /// <summary>対戦の表の名前。</summary>
    public const string WhereMatch = "対戦";

    public const string WhereSeparator = " / ";

    /// <summary>設定ファイルの節の名前で要約カードを表す部分。変えると保存済みの設定が読めなくなる。</summary>
    public const string KindCards = "cards";

    /// <summary>設定ファイルの節の名前で内訳表の列を表す部分。</summary>
    public const string KindColumns = "cols";

    /// <summary>設定ファイルの節の名前で段を表す部分。Story / Extraのプレイ単位。</summary>
    public const string LevelPlay = "play";

    /// <summary>Story / Extraの面ごとに分ける段から先。</summary>
    public const string LevelStage = "stage";

    /// <summary>対戦。どの深さでもこの段になる。</summary>
    public const string LevelMatch = "match";

    public const string CardsTitle = "要約カード";

    public const string ColumnsTitle = "内訳表の列";

    /// <summary>画面に出す段の名前。</summary>
    public static string LevelTitle(string level) => level switch
    {
        LevelPlay => WherePlay,
        LevelStage => WhereStage,
        _ => WhereMatch,
    };

    /// <summary>区分とパンくずの深さから段の名前を決める。</summary>
    /// <param name="depth">選んだ段の数。Story / Extraの2はモード / 難易度と自キャラを選んで次に面で分けるところ。</param>
    /// <remarks>要約カード（<see cref="StatsView.Cards"/>）と集計列（<see cref="StatsAggColumns.For"/>）も同じ深さで切り替わる。変えるときはそろえる。</remarks>
    public static string LevelOf(StatsSection page, int depth)
        => page != StatsSection.StoryExtra ? LevelMatch
           : depth >= 2 ? LevelStage : LevelPlay;

    public static StatsLayoutPart PartOf(StatsSection page, int depth, bool cards)
        => new(page, LevelOf(page, depth), cards);

    private static IReadOnlyList<StatsLayoutPart>? parts;

    /// <summary>すべての節。設定画面に並ぶ順でカードが先、列が後。</summary>
    public static IReadOnlyList<StatsLayoutPart> AllParts => parts ??= BuildParts();

    private static List<StatsLayoutPart> BuildParts()
    {
        var list = new List<StatsLayoutPart>();
        foreach (var page in ModeDisplay.Sections)
        {
            foreach (var level in LevelsOf(page))
            {
                list.Add(new StatsLayoutPart(page, level, Cards: true));
                list.Add(new StatsLayoutPart(page, level, Cards: false));
            }
        }
        return list;
    }

    /// <summary>区分にある段。</summary>
    public static IReadOnlyList<string> LevelsOf(StatsSection page)
        => page == StatsSection.StoryExtra ? [LevelPlay, LevelStage] : [LevelMatch];

    /// <summary>節の列の設定を使う表。要約カードの節なら空。</summary>
    /// <remarks>面の段には「面」と「区間」の2枚があり、左の列は同じものを使う。</remarks>
    public static IEnumerable<(string Where, StatsGroupColumn[] Lead, StatsAggColumn[] Agg)>
        TablesOf(StatsLayoutPart part)
    {
        ArgumentNullException.ThrowIfNull(part);
        if (part.Cards) yield break;
        var lead = StatsGroupColumns.For(part.Page);
        if (part.Level == LevelPlay)
        {
            yield return (WherePlay, lead, AggOf(part.Page, 0, gain: false));
        }
        else if (part.Level == LevelStage)
        {
            yield return (WhereStage, lead, AggOf(part.Page, 2, gain: false));
            yield return (WhereGain, lead, AggOf(part.Page, 2, gain: true));
        }
        else
        {
            yield return (WhereMatch, lead, AggOf(part.Page, 0, gain: false));
        }
    }

    /// <summary>すべての節の表（診断用）。</summary>
    public static IEnumerable<(StatsLayoutPart Part, string Where,
                               StatsGroupColumn[] Lead, StatsAggColumn[] Agg)> AllTables()
    {
        foreach (var part in AllParts)
        {
            foreach (var (where, lead, agg) in TablesOf(part))
                yield return (part, where, lead, agg);
        }
    }

    private static readonly Dictionary<string, IReadOnlyList<StatsLayoutEntry>> defaults = [];
    private static readonly Dictionary<string, IReadOnlyList<StatsLayoutItem>> catalogs = [];

    /// <summary>節の既定の並び。区切りも入っている。</summary>
    public static IReadOnlyList<StatsLayoutEntry> DefaultOf(StatsLayoutPart part)
    {
        ArgumentNullException.ThrowIfNull(part);
        var key = CacheKey(part);
        if (!defaults.TryGetValue(key, out var got))
            defaults[key] = got = part.Cards ? BuildCardDefault(part) : BuildDefault(part);
        return got;
    }

    /// <summary>設定画面の一覧に出す項目。行の名前の列と区切りは入らない。</summary>
    public static IReadOnlyList<StatsLayoutItem> CatalogOf(StatsLayoutPart part)
    {
        ArgumentNullException.ThrowIfNull(part);
        var key = CacheKey(part);
        if (!catalogs.TryGetValue(key, out var got))
            catalogs[key] = got = part.Cards ? BuildCardCatalog(part) : BuildCatalog(part);
        return got;
    }

    private static string CacheKey(StatsLayoutPart part) => part.PageKey + "/" + part.Key;

    /// <summary>設定ファイルに保存する列の名前。見出しの文字列と同じ。</summary>
    /// <remarks>行の名前の列は空になる。並びにも一覧にも入れない列なので保存されることはない。</remarks>
    public static string NameOf(StatsGroupColumn c) => c.Label;

    /// <summary>設定ファイルに保存する集計列の名前。上段と下段を合わせた文字列。</summary>
    public static string NameOf(StatsAggColumn c) => c.Label;

    /// <summary>動かすことも隠すこともできない列か。</summary>
    public static bool IsPinned(StatsGroupColumn c) => c.Field == StatsGroupField.Name;

    /// <summary>設定ファイルの並びを読む。設定がなければ空。</summary>
    public static IReadOnlyList<StatsLayoutEntry> ParseOrder(IReadOnlyList<string>? order)
    {
        if (order is null || order.Count == 0) return [];
        var list = new List<StatsLayoutEntry>(order.Count);
        foreach (var text in order) list.Add(StatsLayoutEntry.Parse(text));
        return list;
    }

    /// <summary>設定を適用しない表の並び。隠す列だけが設定されていて並びが空のときに使う。</summary>
    /// <remarks><see cref="DefaultOf"/>は節のすべての表をまとめた並びなので表1枚の並びはここで作る。</remarks>
    private static List<StatsLayoutEntry> NaturalEntries(StatsGroupColumn[] lead, StatsAggColumn[] agg)
    {
        var list = new List<StatsLayoutEntry> { StatsLayoutEntry.Separator(StatsGroupColumns.LeadBandName) };
        foreach (var c in lead)
        {
            if (!IsPinned(c)) list.Add(StatsLayoutEntry.Item(NameOf(c)));
        }
        foreach (var c in agg)
        {
            if (c.IsGroupStart) list.Add(StatsLayoutEntry.Separator(c.Band));
            list.Add(StatsLayoutEntry.Item(NameOf(c)));
        }
        return list;
    }

    /// <summary>表の列に並び・隠す列・区切りの設定を適用する。</summary>
    /// <remarks>
    /// 1. 並びを先頭から見てこの表にある列を取り出す。隠す列は除く
    /// 2. 並びになかった列を元の順で後ろに足す。アプリの更新で増えた列が前に保存した設定でも表示されるようにするため
    /// 3. 左の列を集計列より左にまとめ、行の名前の列を先頭に置く。左の列は別のコントロールで描くので集計列の間には置けない
    /// 4. 群の名前が変わる所に区切りを入れる
    /// </remarks>
    /// <param name="order">設定の並び。空なら元の並び。</param>
    /// <param name="hidden">隠す列の名前。</param>
    public static StatsLayoutResult Apply(StatsGroupColumn[] lead, StatsAggColumn[] agg,
                                          IReadOnlyList<string>? order,
                                          IEnumerable<string>? hidden)
    {
        var hide = new HashSet<string>(hidden ?? [], StringComparer.Ordinal);
        if ((order is null || order.Count == 0) && hide.Count == 0) return Natural(lead, agg);

        var entries = order is { Count: > 0 } ? ParseOrder(order) : NaturalEntries(lead, agg);
        // 1つの表に同じ名前の列はない
        var leadBy = new Dictionary<string, StatsGroupColumn>(StringComparer.Ordinal);
        foreach (var c in lead)
        {
            if (!IsPinned(c)) leadBy[NameOf(c)] = c;
        }
        var aggBy = new Dictionary<string, StatsAggColumn>(StringComparer.Ordinal);
        foreach (var c in agg) aggBy[NameOf(c)] = c;

        // 左の群の名前は並びの最初の区切りの名前。区切りがなければ既定の名前
        var leadBand = StatsGroupColumns.LeadBandName;
        foreach (var e in entries)
        {
            if (!e.IsSeparator) continue;
            leadBand = e.Name;
            break;
        }

        var leadCols = new List<StatsGroupColumn>();
        var aggCols = new List<(StatsAggColumn Column, string Band)>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        var band = leadBand;
        foreach (var e in entries)
        {
            if (e.IsSeparator) { band = e.Name; continue; }
            if (!used.Add(e.Name)) continue;
            if (hide.Contains(e.Name)) continue;
            // 左の群は1つしかないので左の列の間にある区切りは無視する
            if (leadBy.TryGetValue(e.Name, out var lc)) { leadCols.Add(lc); continue; }
            if (aggBy.TryGetValue(e.Name, out var ac)) aggCols.Add((ac, band));
            // 左の列にも集計列にもない名前は無視する。ほかの表の列か、古い設定に残った名前
        }

        // 並びになかった列。集計列は元の群に入れる
        foreach (var c in lead)
        {
            if (IsPinned(c) || used.Contains(NameOf(c)) || hide.Contains(NameOf(c))) continue;
            leadCols.Add(c);
        }
        var tail = "";
        foreach (var c in agg)
        {
            if (c.IsGroupStart) tail = c.Band;
            if (used.Contains(NameOf(c)) || hide.Contains(NameOf(c))) continue;
            aggCols.Add((c, tail));
        }

        var outLead = new List<StatsLayoutLead>(leadCols.Count + 1);
        foreach (var c in lead)
        {
            if (IsPinned(c))
                outLead.Add(new StatsLayoutLead(c, NameOf(c), leadBand, IsGroupStart: true));
        }
        foreach (var c in leadCols)
            outLead.Add(new StatsLayoutLead(c, NameOf(c), leadBand, IsGroupStart: false));

        // 最初の要素は左の群の続き。最初の集計列の群が左の群と同じ名前ならここに入り、間に区切りを描かない。利用者が区切りを消したときにこうなる
        var bands = new List<StatsLayoutBand> { new(leadBand, IsStart: false, Continued: true) };
        foreach (var (c, b) in aggCols)
        {
            if (!string.Equals(b, bands[^1].Band, StringComparison.Ordinal))
                bands.Add(new StatsLayoutBand(b, IsStart: true, Continued: false));
            bands[^1].Columns.Add(c);
        }
        var outAgg = new List<StatsLayoutAgg>(aggCols.Count);
        foreach (var g in bands)
        {
            // 元の群が違う列が混ざると下段の「スコア」だけでは最高か平均か分からない。左の群に入った列も同じ。下段に列の名前を全部出す
            var kinds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in g.Columns) kinds.Add(c.Band);
            var mixed = g.Continued || kinds.Count > 1;
            for (var i = 0; i < g.Columns.Count; i++)
                outAgg.Add(Reband(g.Columns[i], g.Band, g.IsStart && i == 0, mixed));
        }
        return new StatsLayoutResult(outLead, outAgg);
    }

    /// <summary>設定を適用しない元の並び。</summary>
    private static StatsLayoutResult Natural(StatsGroupColumn[] lead, StatsAggColumn[] agg)
    {
        var outLead = new List<StatsLayoutLead>(lead.Length);
        for (var i = 0; i < lead.Length; i++)
        {
            outLead.Add(new StatsLayoutLead(lead[i], NameOf(lead[i]),
                                            StatsGroupColumns.LeadBandName, i == 0));
        }
        var outAgg = new List<StatsLayoutAgg>(agg.Length);
        foreach (var c in agg) outAgg.Add(new StatsLayoutAgg(c, NameOf(c)));
        return new StatsLayoutResult(outLead, outAgg);
    }

    /// <summary>集計列の見出しを入れる先の群に合わせる。</summary>
    /// <param name="mixed">
    /// 下段に列の名前を全部出すか。元と違う群に入った列で使う。
    /// 使わないと、最高スコアの列を「平均」の群に入れたときに下段が「スコア」だけになって平均スコアに見える。
    /// 群の名前が変わっただけなら短いままでよい。
    /// </param>
    private static StatsLayoutAgg Reband(StatsAggColumn c, string band, bool groupStart, bool mixed)
    {
        var name = NameOf(c);
        var col = c with { Band = band, IsGroupStart = groupStart };
        // HeadOnlyの列は下段が最初から名前の全部になっている
        if (mixed && c.Form != StatsAggNameForm.HeadOnly)
        {
            // 長くなった文字の分だけ幅を広げる。目安なので必ず収まるとは限らない
            col = col with
            {
                Head = name,
                Form = StatsAggNameForm.HeadOnly,
                Width = c.Width + Math.Max(0, name.Length - c.Head.Length) * HeaderCharWidth,
            };
        }
        return new StatsLayoutAgg(col, name);
    }

    /// <summary>見出しの1文字分の幅の目安。</summary>
    private const double HeaderCharWidth = 12;

    private static List<StatsLayoutEntry> BuildDefault(StatsLayoutPart part)
    {
        var list = new List<StatsLayoutEntry> { StatsLayoutEntry.Separator(StatsGroupColumns.LeadBandName) };
        var tables = TablesOf(part).ToList();
        // 「区間」の表の左の列は「面」と同じなのでMergeすると1つになる
        var lead = new List<List<string>>();
        foreach (var (_, cols, _) in tables)
        {
            var xs = new List<string>();
            foreach (var c in cols)
            {
                if (!IsPinned(c)) xs.Add(NameOf(c));
            }
            lead.Add(xs);
        }
        foreach (var name in Merge(lead)) list.Add(StatsLayoutEntry.Item(name));
        foreach (var (stat, name, _) in StatsAggColumns.Bands)
        {
            list.Add(StatsLayoutEntry.Separator(name));
            var agg = new List<List<string>>();
            foreach (var (_, _, cols) in tables)
            {
                var xs = new List<string>();
                foreach (var c in cols)
                {
                    if (c.Stat == stat) xs.Add(NameOf(c));
                }
                agg.Add(xs);
            }
            foreach (var n in Merge(agg)) list.Add(StatsLayoutEntry.Item(n));
        }
        return list;
    }

    /// <summary>要約カードの既定の並び。群の間に名前のない区切りを入れる。</summary>
    /// <remarks>先頭には区切りを入れない。いちばん左の群の前には線を描かないので置いても消しても見た目が変わらないため。</remarks>
    private static List<StatsLayoutEntry> BuildCardDefault(StatsLayoutPart part)
    {
        var list = new List<StatsLayoutEntry>();
        var groups = StatsCardLayout.NaturalOf(part);
        for (var i = 0; i < groups.Count; i++)
        {
            if (i > 0) list.Add(StatsLayoutEntry.Separator(""));
            foreach (var card in groups[i].Cards) list.Add(StatsLayoutEntry.Item(card.Key));
        }
        return list;
    }

    /// <summary>複数の表の列の並びをどの表の順も崩さずに1本にまとめる（トポロジカルソート）。</summary>
    /// <remarks>
    /// 出てきた順に足すだけでは同じ列が表によって違う位置にあるときに後の表の順が崩れる。設定を変えずに保存しただけで画面の列が動いてしまう。
    /// 次に置ける列が複数あれば先に出てきた列を選ぶ。表どうしの順が矛盾していたら残りを出てきた順に足す。
    /// </remarks>
    private static List<string> Merge(List<List<string>> sequences)
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var xs in sequences)
        {
            foreach (var x in xs)
            {
                if (!index.ContainsKey(x)) index[x] = index.Count;
            }
        }
        // 隣り合う2列の順だけを守ればよい。離れた列の順も間の列を通して守られる
        var after = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var waits = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var name in index.Keys)
        {
            after[name] = new HashSet<string>(StringComparer.Ordinal);
            waits[name] = 0;
        }
        foreach (var xs in sequences)
        {
            for (var i = 1; i < xs.Count; i++)
            {
                if (after[xs[i - 1]].Add(xs[i])) waits[xs[i]]++;
            }
        }
        var result = new List<string>(index.Count);
        var left = new List<string>(index.Keys);
        left.Sort((a, b) => index[a].CompareTo(index[b]));
        while (left.Count > 0)
        {
            // leftは出てきた順に並んでいる
            var pick = left.FindIndex(x => waits[x] == 0);
            // 表どうしの順が矛盾している
            if (pick < 0) { result.AddRange(left); break; }
            var name = left[pick];
            left.RemoveAt(pick);
            result.Add(name);
            foreach (var next in after[name]) waits[next]--;
        }
        return result;
    }

    private static List<StatsLayoutItem> BuildCatalog(StatsLayoutPart part)
    {
        // 列の名前 → その列が出る表
        var where = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        void Note(string name, string table)
        {
            if (!where.TryGetValue(name, out var xs)) where[name] = xs = [];
            if (!xs.Contains(table)) xs.Add(table);
        }
        foreach (var (table, lead, agg) in TablesOf(part))
        {
            // 「区間」の表の左の列は「面」と同じものなので数えない
            if (table != WhereGain)
            {
                foreach (var c in lead)
                {
                    if (!IsPinned(c)) Note(NameOf(c), table);
                }
            }
            foreach (var c in agg) Note(NameOf(c), table);
        }
        // 設定画面でも既定の並びと同じ順に出す
        var items = new List<StatsLayoutItem>(where.Count);
        foreach (var e in DefaultOf(part))
        {
            if (e.IsSeparator || !where.TryGetValue(e.Name, out var xs)) continue;
            items.Add(new StatsLayoutItem(e.Name, string.Join(WhereSeparator, xs)));
        }
        return items;
    }

    /// <summary>要約カードの一覧。1つの節にしか出ないので<see cref="StatsLayoutItem.Where"/>は空。</summary>
    private static List<StatsLayoutItem> BuildCardCatalog(StatsLayoutPart part)
    {
        var items = new List<StatsLayoutItem>();
        foreach (var e in DefaultOf(part))
        {
            if (!e.IsSeparator) items.Add(new StatsLayoutItem(e.Name, ""));
        }
        return items;
    }

    private static StatsAggColumn[] AggOf(StatsSection section, int depth, bool gain)
        => gain ? StatsAggColumns.Gain(section, depth) : StatsAggColumns.For(section, depth);
}
