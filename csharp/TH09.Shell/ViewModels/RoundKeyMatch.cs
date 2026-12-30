namespace TH09.Shell.ViewModels;

/// <summary>本体DBのラウンドに対応するLayer 0のラウンドを探す。被弾窓と数値推移が使う。</summary>
internal static class RoundKeyMatch
{
    /// <summary><paramref name="keys"/>の中で面番号とラウンド番号が一致する最初の位置。なければ-1。</summary>
    /// <remarks>Matchは本体DBに面番号がないので<paramref name="stage"/>が<c>null</c>になる。そのときはラウンド番号で探す。</remarks>
    public static int IndexOf(IReadOnlyList<(int? Stage, int Round)> keys, int? stage, int? round)
    {
        if (round is not int n) return -1;
        for (var i = 0; i < keys.Count; i++)
        {
            if (keys[i].Round != n) continue;
            if (stage is not int s || keys[i].Stage == s) return i;
        }
        return -1;
    }
}
