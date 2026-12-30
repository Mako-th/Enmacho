namespace TH09.Layer0;

/// <summary><c>round_frames</c>の列をラウンドごとに分ける。</summary>
public static class RoundSplit
{
    /// <summary>ラウンドとみなす最小の長さ（フレーム）。</summary>
    /// <remarks><c>TH09.Analysis</c>の<c>AnalysisTables.MinRoundFrames</c>と同じ値にする。このプロジェクトからは参照できないので別に書いている（<c>test_timeline_view.py</c>が一致を見る）。</remarks>
    public const int MinRoundFrames = 60;

    /// <summary>ラウンドごとに<paramref name="roundFrames"/>の添字の並びを返す。ラウンドがなければ空。</summary>
    /// <remarks>
    /// <c>round_frames</c>はラウンドが始まってからのフレーム数で、ラウンドの外（メニュー・ロード・結果画面）では0になる。
    /// 0のtickは捨てる。ほかの列に前のラウンドの値が残っていて、混ぜるとラウンドの途中で値が変わったように見えるため。
    /// 値が減った所をラウンドの切れ目とする。値が変わらない所では分けない。ポーズ中とリザルト表示中はtickが進んでも<c>round_frames</c>が止まるため。
    /// 値が止まったまま残ったtickなど、<see cref="MinRoundFrames"/>より短い区間は捨てる。
    /// </remarks>
    public static List<int[]> Groups(uint[] roundFrames)
    {
        ArgumentNullException.ThrowIfNull(roundFrames);
        var rf = roundFrames;
        var live = new List<int>();
        for (int i = 0; i < rf.Length; i++) if (rf[i] > 0) live.Add(i);
        if (live.Count == 0) return [];

        var groups = new List<List<int>>();
        var cur = new List<int> { live[0] };
        for (int k = 1; k < live.Count; k++)
        {
            int a = live[k - 1], b = live[k];
            if (rf[b] < rf[a]) { groups.Add(cur); cur = []; }
            cur.Add(b);
        }
        groups.Add(cur);
        return groups.Where(g => g.Count >= 2 && rf[g[^1]] - rf[g[0]] >= MinRoundFrames)
                     .Select(g => g.ToArray()).ToList();
    }
}
