using TH09.Record.Generated;

namespace TH09.Settings;

/// <summary>遊び方の区分と、その遊び方の被弾窓を取るかの判定。</summary>
/// <remarks>tickがどの遊び方かは<c>TH09.Record</c>の<c>CaptureScopeJudge</c>が決める。</remarks>
public static class CaptureScope
{
    /// <summary>Adonisのネット対戦。</summary>
    public const string Net = HitWindowConst.ScopeNet;

    /// <summary>HiganRToolのネット対戦。</summary>
    public const string Higan = HitWindowConst.ScopeHigan;

    /// <summary>同じPCでの人どうしの対戦。</summary>
    public const string Local = HitWindowConst.ScopeLocal;

    /// <summary>MatchモードのCPUとの対戦。</summary>
    public const string Cpu = HitWindowConst.ScopeCpu;

    public const string Story = HitWindowConst.ScopeStory;

    public const string Extra = HitWindowConst.ScopeExtra;

    /// <summary>人どうしの対戦だが<see cref="Net"/>・<see cref="Higan"/>・<see cref="Local"/>のどれか分からない。設定の項目にはない。</summary>
    public const string Unknown = HitWindowConst.ScopeUnknown;

    /// <summary>設定に出す6つの遊び方。設定画面とログにもこの順で並べる。</summary>
    public static IReadOnlyList<string> All => HitWindowConst.CaptureScopes;

    public static string Label(string scope) =>
        HitWindowConst.ScopeLabels.TryGetValue(scope, out var s) ? s : scope;

    /// <summary>設定の値を6つの遊び方が全部そろった辞書にする。</summary>
    /// <remarks>書かれていない遊び方は「取る」にする。取らなかった被弾窓は再走査しないと作れないため。<paramref name="raw"/>が<c>null</c>なら全部「取る」。</remarks>
    public static Dictionary<string, bool> Normalize(IReadOnlyDictionary<string, bool>? raw)
    {
        var outMap = new Dictionary<string, bool>(All.Count, StringComparer.Ordinal);
        foreach (var s in All)
            outMap[s] = raw is null || !raw.TryGetValue(s, out var v) || v;
        return outMap;
    }

    /// <summary>その遊び方の被弾窓を取るか。<paramref name="scopes"/>が<c>null</c>なら全部取る。</summary>
    /// <remarks><see cref="Unknown"/>は<see cref="Net"/>・<see cref="Higan"/>・<see cref="Local"/>のうち1つでも「取る」なら取る。取らなかった被弾窓は再走査しないと作れないため。</remarks>
    public static bool IsEnabled(string scope, IReadOnlyDictionary<string, bool>? scopes)
    {
        if (scopes is null) return true;
        if (string.Equals(scope, Unknown, StringComparison.Ordinal))
            return HitWindowConst.ScopeUnknownMembers.Any(s => !scopes.TryGetValue(s, out var v) || v);
        return !scopes.TryGetValue(scope, out var got) || got;
    }

    /// <summary>設定の内容をログに出す1行にする。</summary>
    public static string Note(IReadOnlyDictionary<string, bool>? scopes)
    {
        if (scopes is null) return "すべて取得します";
        var on = All.Where(s => !scopes.TryGetValue(s, out var v) || v).Select(Label).ToList();
        var off = All.Where(s => scopes.TryGetValue(s, out var v) && !v).Select(Label).ToList();
        if (off.Count == 0) return "すべて取得します";
        if (on.Count == 0) return "取得しません";
        return "取得する: " + string.Join(" ", on) + " ／ 取得しない: " + string.Join(" ", off);
    }
}
