using System.Runtime.Versioning;
using TH09.Record;
using TH09.Record.Generated;
using TH09.Replay;

using Cols = TH09.Generated.DbColumns;
using static TH09.Drive.DriveText;

namespace TH09.Drive;

/// <summary>走査モード（<c>--run</c>）。</summary>
/// <remarks>
/// 複数のオプションの組み合わせではなく1つだけを選ぶ形にして、矛盾する組み合わせを作れないようにしている。
/// <c>--rescan</c>は<see cref="Rescan"/>を選ぶ別の書き方。
/// </remarks>
public enum ScanRunMode
{
    /// <summary>追加走査。まだ走査していないリプレイだけを走査する。既定。</summary>
    AddNew,

    /// <summary>再走査。走査済みのリプレイも走査し、同じリプレイの前の記録を新しい記録に置き換える。</summary>
    Rescan,

    /// <summary>走査結果のリセット。走査で作った記録を消してから走査し直す。実プレイの記録とリプレイの登録は残す。Layer 0のファイルは入れ替えない。</summary>
    ResetScans,

    /// <summary>新規走査。本体DBとLayer 0を空から作り直し、リプレイの登録もやり直してから走査する。実プレイの記録も消える。</summary>
    ResetAll,

    /// <summary>リプレイの登録だけを行う。走査はしない。</summary>
    ImportOnly,
}

/// <summary>選んだ走査モードで何をして何を消すかの予定。作るだけでは何も変更しない。</summary>
/// <param name="Name"><c>--run</c>に書く文字列。</param>
/// <param name="Label">見出しに出す名前。</param>
/// <param name="IncludesDone">走査済みのリプレイも対象にするか。</param>
/// <param name="Capture">走査するか。登録だけの走査モードではfalse。</param>
/// <param name="ImportReplays">リプレイを登録するか。</param>
/// <param name="ReplaceOlder">再走査で前の記録を置き換えることを見出しに出すための値。実際に置き換えるかはこの値では決まらない。</param>
/// <param name="Clearing">消すもの。見出しに1つずつ出す文。</param>
/// <param name="Keeping">残すもの。見出しに1つずつ出す文。</param>
/// <param name="Blocked">この走査モードを実行できない理由。実行できるならnull。</param>
/// <param name="DoneNote"><c>--dry-run</c>の「対象N件（…）」の括弧に入れる文。
/// アプリ本体は「＝」の後の説明を文字で照合して英語にする。変えるときは<c>TH09.Shell</c>の<c>ChildLineText</c>も同じ文にする。</param>
public sealed record ScanRunPlan(ScanRunMode Mode, string Name, string Label,
                                 bool IncludesDone, bool Capture, bool ImportReplays,
                                 bool ReplaceOlder, IReadOnlyList<string> Clearing,
                                 IReadOnlyList<string> Keeping, string? Blocked,
                                 string DoneNote);

/// <summary>走査モードの一覧と、選んだ走査モードの予定を作る。</summary>
/// <remarks>DBもLayer 0も開かない。実際に消すのは<see cref="ScanCommand"/>。</remarks>
[SupportedOSPlatform("windows")]
public static class ScanRunModes
{
    public const string Flag = "--run";

    public const string NameAddNew = "new";

    public const string NameRescan = "rescan";

    public const string NameResetScans = "reset-scans";

    public const string NameResetAll = "reset-all";

    public const string NameImportOnly = "import-only";

    /// <summary><c>--run</c>に書ける文字列。<see cref="All"/>と同じ順に並べる。同じ位置にあるものどうしが対応する。</summary>
    public static readonly IReadOnlyList<string> Names =
        [NameAddNew, NameRescan, NameResetScans, NameResetAll, NameImportOnly];

    /// <summary>走査モードの一覧。<see cref="Names"/>と同じ順に並べる。</summary>
    public static readonly IReadOnlyList<ScanRunMode> All =
        [ScanRunMode.AddNew, ScanRunMode.Rescan, ScanRunMode.ResetScans,
         ScanRunMode.ResetAll, ScanRunMode.ImportOnly];

    /// <summary><c>--run</c>の文字列を走査モードにする。</summary>
    /// <exception cref="ScanUsageError">知らない文字列。既定の走査モードで代わりに実行することはしない。</exception>
    public static ScanRunMode Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        for (var i = 0; i < Names.Count; i++)
        {
            if (string.Equals(Names[i], text, StringComparison.Ordinal)) return All[i];
        }
        throw new ScanUsageError("取れない値です（" + Flag + " は"
                                 + string.Join(" / ", Names) + "）: " + text);
    }

    /// <summary>走査モードを<c>--run</c>の文字列にする。</summary>
    public static string Name(ScanRunMode mode)
    {
        for (var i = 0; i < All.Count; i++)
        {
            if (All[i] == mode) return Names[i];
        }
        throw new ScanUsageError("知らない走り方です: " + mode);
    }

    /// <summary>選んだ走査モードの予定を作る。</summary>
    /// <param name="paths">消すLayer 0のパスを文に入れるのに使う。nullなら<see cref="Paths.Default"/>。</param>
    public static ScanRunPlan Plan(ScanRunMode mode, Paths? paths = null)
    {
        var p = paths ?? Paths.Default;
        return mode switch
        {
            ScanRunMode.AddNew => new ScanRunPlan(
                mode, NameAddNew, "追加走査（未走査のリプレイのみ）",
                IncludesDone: false, Capture: true, ImportReplays: false, ReplaceOlder: false,
                Clearing: [], Keeping: [], Blocked: null,
                DoneNote: Flag + " " + NameAddNew + "＝記録済みは除外"),

            // 同じリプレイの前の記録は1本走査するごとに消える（ScanOne.Drop）
            ScanRunMode.Rescan => new ScanRunPlan(
                mode, NameRescan, "再走査（走査済みも上書き）",
                IncludesDone: true, Capture: true, ImportReplays: false, ReplaceOlder: true,
                Clearing: [], Keeping: [], Blocked: null,
                DoneNote: Flag + " " + NameRescan + "＝記録済み再登録"),

            // Layer 0を空のものに入れ替えると実プレイのtickの記録まで失われる。そのため入れ替えずに走査で作ったマッチの分だけを消す
            ScanRunMode.ResetScans => new ScanRunPlan(
                mode, NameResetScans, "走査結果のリセット（実プレイは残す）",
                IncludesDone: true, Capture: true, ImportReplays: false, ReplaceOlder: false,
                Clearing: ScanDerivedResults(), Keeping: [.. Registrations(), RealPlayKept],
                Blocked: null,
                DoneNote: Flag + " " + NameResetScans + "＝走査結果消去＋全件再走査"),

            // 本体DBもLayer 0も空から作って入れ替えるので実プレイの記録も消える
            ScanRunMode.ResetAll => new ScanRunPlan(
                mode, NameResetAll, "新規走査（DBを作り直し、実プレイも消去）",
                IncludesDone: true, Capture: true, ImportReplays: true, ReplaceOlder: false,
                Clearing: [.. AllResults(p), .. Registrations()], Keeping: [],
                Blocked: null,
                DoneNote: Flag + " " + NameResetAll + "＝DB消去＋登録からやり直し"),

            ScanRunMode.ImportOnly => new ScanRunPlan(
                mode, NameImportOnly, "リプレイの登録のみ",
                IncludesDone: false, Capture: false, ImportReplays: true, ReplaceOlder: false,
                Clearing: [], Keeping: [], Blocked: null,
                DoneNote: Flag + " " + NameImportOnly + "＝走査しない"),

            _ => throw new ScanUsageError("知らない走り方です: " + mode),
        };
    }

    /// <summary>選んだ走査モードと対象を絞る条件を見出しとして出す。</summary>
    /// <remarks>
    /// 消したものは元に戻せないので、何を消すかを走査の前に必ずここで知らせる。
    /// 消すものや条件が1つもないときも「（無し）」と出す。何も出さないと指定した条件が使われていないのと見分けられないため。
    /// </remarks>
    /// <param name="filter">対象を絞る条件。nullなら出さない。</param>
    /// <param name="paths">自分の名前の設定を調べるのに使う。nullなら<see cref="Paths.Default"/>。</param>
    public static void Describe(TextWriter w, ScanRunPlan plan, ScanFilter? filter, Paths? paths = null)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(plan);
        var rule = new string('=', ScanTargets.RuleWidth);
        w.Write(rule + "\n");
        w.Write("走り方: " + plan.Label + "（" + Flag + " " + plan.Name + "）\n");
        w.Write("  記録済みのリプレイ: " + (plan.IncludesDone ? "対象に含める" : "対象から外す") + "\n");
        w.Write("  走査: " + Yes(plan.Capture) + "\n");
        w.Write("  リプレイの登録: " + Yes(plan.ImportReplays) + "\n");
        w.Write("  古いマッチの置き換え: " + Yes(plan.ReplaceOlder) + "\n");
        Listing(w, "空にするもの", "空に", plan.Clearing);
        Listing(w, "残すもの", "残す", plan.Keeping);
        if (plan.Capture && plan.Mode != ScanRunMode.ResetAll) w.Write("  " + RealPlayReplaced + "\n");
        if (filter is not null) Filters(w, filter, paths ?? Paths.Default);
        w.Write(rule + "\n");
    }

    /// <summary>自分の名前が1つも設定されていないか。</summary>
    /// <remarks>
    /// 名前がないと全部のリプレイが他人のものになり、<c>--own</c>を付けると対象が0件になる。配布版を初めて使うときはこの状態になる。
    /// 対象がないという行だけでは理由が分からないので<see cref="Filters"/>が注意を出す。
    /// </remarks>
    internal static bool OwnNamesEmpty(Paths paths)
    {
        var own = paths.OwnNames;
        return ReplayOwner.OwnNames(own.Names).Count == 0;
    }


    /// <summary>reset-scansで消すもの。</summary>
    /// <remarks>Layer 0のファイルは残り、走査で作ったマッチのtickだけが消える。実プレイのtickも同じファイルに入っているので消すものにファイルを挙げない。</remarks>
    private static IReadOnlyList<string> ScanDerivedResults() =>
    [
        "本体DBの走査由来のマッチ（" + Cols.SessionReplays.LinkMethod + "=" + ScanLink.Method
            + "と、作業履歴にあって紐付けが確定しなかったもの）と"
            + Cols.Sessions.Table + "の連なり（表の一覧はSessionDeleteがDDLから集める）",
        "本体DBの" + Cols.ReplayScanJobs.Table + "と" + Cols.ReplayScanItems.Table
            + "（走査の作業履歴。丸ごと）",
    ];

    /// <summary>reset-allで消すもののうちリプレイの登録を除いたもの。</summary>
    private static IReadOnlyList<string> AllResults(Paths p) =>
    [
        "Layer 0のファイル: " + p.Layer0Db + "（空から作成して、走査が最後まで行けば入れ替えます）",
        "本体DBの" + Cols.Sessions.Table
            + "（実プレイも含め全部。とその連なり。表の一覧はSessionDeleteがDDLから集める）",
        "本体DBの" + Cols.ReplayScanJobs.Table + "と" + Cols.ReplayScanItems.Table
            + "（走査の作業履歴。丸ごと）",
    ];

    /// <summary>リプレイの登録。reset-allでは消え、reset-scansでは残る。</summary>
    private static IReadOnlyList<string> Registrations() =>
    [
        "本体DBの" + Cols.Replays.Table + "（リプレイの登録）",
        "本体DBの" + Cols.ReplayPaths.Table + "（リプレイの置き場所）",
    ];

    /// <summary>reset-scansの「残すもの」に出す文。</summary>
    private const string RealPlayKept = "実プレイ（走査由来ではないマッチ。Layer 0のファイルも残ります）";

    /// <summary>走査した試合の実プレイの記録は走査の記録に置き換わることを知らせる行。</summary>
    private const string RealPlayReplaced =
        "保存したリプレイを走査すると、同じマッチの実プレイの記録は走査の記録に置き換わります";

    /// <summary>件数に続けて1つずつ出す。</summary>
    private static void Listing(TextWriter w, string head, string mark,
                                IReadOnlyList<string> items)
    {
        w.Write("  " + head + ": " + items.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "件" + (items.Count == 0 ? "（無し）" : "") + "\n");
        foreach (var line in items) w.Write("    " + mark + ": " + line + "\n");
    }

    /// <summary>対象を絞る条件を1つずつ出す。全部を満たすリプレイだけが対象になる。</summary>
    private static void Filters(TextWriter w, ScanFilter f, Paths paths)
    {
        var lines = new List<string>();
        if (f.Modes is { Count: > 0 } modes)
        {
            lines.Add("--mode " + string.Join(
                " ", modes.Select(m => Num(m) + "（" + ScanTargets.LabelOf(RecordLabels.Modes, m) + "）")));
        }
        if (f.Difficulties is { Count: > 0 } diffs)
        {
            lines.Add("--difficulty " + string.Join(
                " ", diffs.Select(d => Num(d) + "（" + ScanTargets.LabelOf(RecordLabels.Difficulties, d) + "）")));
        }
        if (f.Chars is { Count: > 0 } chars)
        {
            lines.Add("--chars " + string.Join(
                " ", chars.Select(c => Num(c) + "（" + MonitorRules.Char(c) + "）")));
        }
        // 対戦区分のないリプレイ（Storyなど）はこの条件では除かない（ScanFilterのMatchKinds）
        if (f.MatchKinds is { Count: > 0 } kinds)
        {
            lines.Add("--match-kind " + string.Join(
                          " ", kinds.Select(k => Num((int)k) + "（" + ScanTargets.MatchKindWord(k) + "）"))
                      + "（Matchだけに効く）");
        }
        if (f.Own) lines.Add("--own（自分のリプレイだけ）");
        if (f.MinStages != 0) lines.Add("--min-stages " + Num(f.MinStages) + "（面数の下限）");
        if (f.Dirs is { Count: > 0 } dirs)
        {
            lines.Add("--dir " + string.Join(", ", dirs)
                      + "（" + (f.Recurse ? "配下も含む" : "直下のみ") + "）");
        }
        w.Write("絞り（すべてAND）: " + Num(lines.Count) + "件"
                + (lines.Count == 0 ? "（無し）" : "") + "\n");
        foreach (var line in lines) w.Write("  " + line + "\n");
        // 対象を選ぶ処理は正しく動くので止めずに注意だけを出す
        if (f.Own && OwnNamesEmpty(paths))
        {
            w.Write("注意: --own ですが、自分の名前が設定されていません"
                    + "（EnmaCho.iniのown_player_names）。"
                    + "すべて他人のリプレイ扱いになり、対象は0件になります。\n");
        }
    }

    private static string Yes(bool v) => v ? "する" : "しない";
}
