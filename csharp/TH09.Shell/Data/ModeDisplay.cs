using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>遊び方（Story・Extra・Matchの4種類）と統計の区分を画面に並べる順序と名前。</summary>
/// <remarks>
/// Matchの名前は統計の区分（<see cref="StatsSections.Title(StatsSection)"/>）と同じにする。StoryとExtraは統計では1つの区分なのでこのクラスで名前を決める。
/// <see cref="CaptureScope.Label(string)"/>はログに書く名前なので画面では知らない遊び方が来たときだけ使う。知らない遊び方は末尾に並べる。
/// </remarks>
internal static class ModeDisplay
{
    public const string StoryLabel = "Story";

    public const string ExtraLabel = "Extra";

    // 画面に並べる順
    private static readonly string[] Ranked =
    [
        CaptureScope.Story, CaptureScope.Extra,
        CaptureScope.Cpu, CaptureScope.Local, CaptureScope.Net, CaptureScope.Higan,
    ];

    /// <summary>並べるときの位置。知らない遊び方は末尾になる。</summary>
    public static int Rank(string scope)
    {
        var i = Array.IndexOf(Ranked, scope);
        return i < 0 ? Ranked.Length : i;
    }

    /// <summary>設定画面に並べる遊び方。<see cref="CaptureScope.All"/>の6つを並べ替えたもの。</summary>
    public static IReadOnlyList<string> Scopes { get; } =
        [.. CaptureScope.All.OrderBy(Rank)];

    /// <summary>画面に出す名前。</summary>
    public static string Label(string scope)
    {
        if (string.Equals(scope, CaptureScope.Story, StringComparison.Ordinal)) return StoryLabel;
        if (string.Equals(scope, CaptureScope.Extra, StringComparison.Ordinal)) return ExtraLabel;
        if (string.Equals(scope, CaptureScope.Cpu, StringComparison.Ordinal))
            return StatsSections.Title(StatsSection.MatchCpu);
        if (string.Equals(scope, CaptureScope.Local, StringComparison.Ordinal))
            return StatsSections.Title(StatsSection.MatchLocal);
        if (string.Equals(scope, CaptureScope.Net, StringComparison.Ordinal))
            return StatsSections.Title(StatsSection.MatchNet);
        if (string.Equals(scope, CaptureScope.Higan, StringComparison.Ordinal))
            return StatsSections.Title(StatsSection.MatchHigan);
        return CaptureScope.Label(scope);
    }

    /// <summary>統計の区分に対応する遊び方。並べる位置を決めるのに使う。</summary>
    private static string ScopeOf(StatsSection s) => s switch
    {
        // StoryとExtraを合わせた区分なので先に並ぶStoryの位置に置く
        StatsSection.StoryExtra => CaptureScope.Story,
        StatsSection.MatchCpu => CaptureScope.Cpu,
        StatsSection.MatchNet => CaptureScope.Net,
        StatsSection.MatchHigan => CaptureScope.Higan,
        _ => CaptureScope.Local,
    };

    /// <summary>画面に並べる統計の区分。<see cref="StatsSections.All"/>の5つを並べ替えたもの。</summary>
    /// <remarks><see cref="StatsSections.All"/>の順序は変えない。統計の検証用の正解データ（<c>golden/stats_leaf_synth.json</c>）がその順序で作られている。</remarks>
    public static IReadOnlyList<StatsSection> Sections { get; } =
        [.. StatsSections.All.OrderBy(s => Rank(ScopeOf(s)))];
}
