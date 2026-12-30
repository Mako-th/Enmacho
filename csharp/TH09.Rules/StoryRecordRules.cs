namespace TH09.Rules;

/// <summary>Story / Extraの1プレイの記録。</summary>
/// <remarks>1マッチ（<c>sessions</c>の1行）を1プレイとして数える。1マッチに複数のプレイが入るとミス数などが合算されてしまう。そうなったらこのクラスではなくマッチを分ける側を直し、<c>events</c>も同じ所で分ける。</remarks>
/// <param name="Mode"><c>session_metadata.game_mode</c>（0 = Story / 1 = Extra）。</param>
/// <param name="StageMax">到達した面（1始まり）。</param>
/// <param name="FinalScore">最終スコア。面ごとの<c>stages.score_at_end</c>の最大。</param>
/// <param name="Misses">残機を失った回数（<c>events</c>の<c>LIVES_LOST</c>の件数）。</param>
/// <param name="Extends">残機が増えた回数（<c>events</c>の<c>EXTEND</c>の件数）。</param>
/// <param name="InitialLives">始めたときの残機。記録がなければ<c>null</c>。</param>
/// <param name="FinalLives">終えたときの残機（<see cref="StoryRecordRules.FinalLivesOf"/>）。<paramref name="InitialLives"/>が<c>null</c>なら<c>null</c>。</param>
public sealed record StoryPlay(long SessionId, long? Mode, long? Character, long? Difficulty,
                               long? StageMax, long? FinalScore, int Misses, int Extends,
                               double? InitialLives, double? FinalLives);

/// <summary>モードとキャラごとの記録。</summary>
/// <param name="Plays">プレイ回数。</param>
/// <param name="BestScore">最高スコア。すべてのプレイから選ぶ。</param>
/// <param name="MinMisses">最も少ないミス数。9面まで到達したプレイだけから選ぶ。</param>
/// <param name="MaxFinalLives">終えたときの残機の最大。9面まで到達したプレイだけから選ぶ。</param>
/// <param name="StageMax">最も先まで到達した面。すべてのプレイから選ぶ。</param>
public sealed record StoryCharacterRecord(long Mode, long Character, int Plays,
                                          long? BestScore, long? BestScoreSession,
                                          int? MinMisses, long? MinMissSession,
                                          double? MaxFinalLives, long? MaxFinalLivesSession,
                                          long? StageMax);

/// <summary>Story / Extraのキャラ別の記録の計算。DBの読み取りは<c>TH09.Record</c>の<c>StoryRecords</c>が行う。</summary>
public static class StoryRecordRules
{
    /// <summary>Storyの面数。</summary>
    public const int FinalStage = 9;

    /// <summary>終えたときの残機を、始めたときの残機と増減の回数から求める。</summary>
    public static double? FinalLivesOf(double? initialLives, int extends, int misses)
        => initialLives is double init ? init + extends - misses : null;

    /// <summary>プレイの一覧をモードとキャラごとの記録にまとめる。</summary>
    public static List<StoryCharacterRecord> StoryCharacterRecords(IEnumerable<StoryPlay> plays)
    {
        ArgumentNullException.ThrowIfNull(plays);
        var acc = new Dictionary<(long Mode, long Character), Agg>();
        foreach (var p in plays)
        {
            // モードかキャラが分からないプレイは外す。0とみなすとStoryや霊夢の記録に混ざる
            if (p.Mode is not (0L or 1L) || p.Character is not long ch) continue;
            var key = (p.Mode.Value, ch);
            if (!acc.TryGetValue(key, out var a)) acc[key] = a = new Agg();
            a.Plays++;
            if (p.FinalScore is long score && (a.BestScore is null || score > a.BestScore))
            {
                a.BestScore = score;
                a.BestScoreSession = p.SessionId;
            }
            if (p.StageMax is long sm && (a.StageMax is null || sm > a.StageMax)) a.StageMax = sm;

            // 途中で終わったプレイはミスが少なくて当然なので、9面まで到達したプレイだけで比べる
            if (p.StageMax is long reached && reached >= FinalStage)
            {
                if (a.MinMisses is null || p.Misses < a.MinMisses)
                {
                    a.MinMisses = p.Misses;
                    a.MinMissSession = p.SessionId;
                }
                if (p.FinalLives is double fl && (a.MaxFinalLives is null || fl > a.MaxFinalLives))
                {
                    a.MaxFinalLives = fl;
                    a.MaxFinalLivesSession = p.SessionId;
                }
            }
        }

        var rows = new List<StoryCharacterRecord>();
        foreach (var (key, a) in acc)
            rows.Add(new StoryCharacterRecord(key.Mode, key.Character, a.Plays, a.BestScore,
                                              a.BestScoreSession, a.MinMisses, a.MinMissSession,
                                              a.MaxFinalLives, a.MaxFinalLivesSession, a.StageMax));
        rows.Sort((x, y) =>
        {
            var c1 = x.Mode.CompareTo(y.Mode);
            return c1 != 0 ? c1 : x.Character.CompareTo(y.Character);
        });
        return rows;
    }

    /// <summary>集計の途中の値。</summary>
    private sealed class Agg
    {
        public int Plays;
        public long? BestScore;
        public long? BestScoreSession;
        public int? MinMisses;
        public long? MinMissSession;
        public double? MaxFinalLives;
        public long? MaxFinalLivesSession;
        public long? StageMax;
    }
}
