using System.Globalization;
using TH09.Record.Generated;

namespace TH09.Rules;

/// <summary>対戦（<c>game_mode</c>が2）の1マッチを自分の側から見た情報。</summary>
/// <remarks>自分の側が決まらなかったマッチも捨てない。<see cref="Side"/>・<see cref="Me"/>・<see cref="Foe"/>を<c>null</c>にして返し、件数を数えられるようにする。</remarks>
/// <param name="Bucket">区分（ネット対戦（Adonis） / ネット対戦（HiganRTool） / 対CPU / ローカル対人）。</param>
/// <param name="Side">自分の側（1か2）。決まらなければ<c>null</c>。</param>
/// <param name="Own">自分のプレイかどうか。他人のリプレイを再生した記録なら<c>false</c>。</param>
/// <param name="Provisional">側が仮の判定か（<see cref="SessionSide.Of"/>）。</param>
/// <param name="Me">自分のキャラ。</param>
/// <param name="Foe">相手のキャラ。</param>
/// <param name="Difficulty">難易度。ベストは難易度で分けない。</param>
public sealed record MatchSessionInfo(long Sid, SessionBucket Bucket, int? Side, bool Own, bool Provisional,
                                      long? Me, long? Foe, long? ReplayId, long? Difficulty);

/// <summary>対戦のPB（相手キャラを問わない自己ベスト）を分ける鍵。</summary>
public readonly record struct MatchPlayerKey(SessionBucket Bucket, long? Me)
{
    public string Text() => string.Join("/", SessionSide.Text(Bucket), N(Me));

    private static string N(long? v) => v is null ? "~" : v.Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>対戦のSBとPB。<c>rounds</c>の走査を1回で済ませるため一緒に作る。</summary>
/// <param name="WithOpponent">SB（相手キャラごとの自己ベスト）。</param>
/// <param name="ByPlayer">PB（相手キャラを問わない自己ベスト）。</param>
public sealed record MatchBestsBoth(IReadOnlyDictionary<MatchKey, MatchBestCell> WithOpponent,
                                    IReadOnlyDictionary<MatchPlayerKey, MatchBestCell> ByPlayer);

/// <summary>対戦のSB（相手キャラごとの自己ベスト）を分ける鍵。</summary>
/// <remarks>区分も鍵に入れる。対CPUと対人の記録を混ぜないため。</remarks>
public readonly record struct MatchKey(SessionBucket Bucket, long? Me, long? Foe)
{
    public string Text() => string.Join("/", SessionSide.Text(Bucket), N(Me), N(Foe));

    private static string N(long? v) => v is null ? "~" : v.Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>1つの鍵のベスト。最も長く続いたラウンドの時間を競う。</summary>
/// <remarks>何本から選んだベストかを画面に出せるように数えた本数も返す。</remarks>
public sealed class MatchBestCell
{
    /// <summary>最も長いラウンドの長さ（フレーム。60で1秒）。数えられるラウンドがなければ<c>null</c>。</summary>
    public long? Time { get; set; }

    public long? Round { get; set; }

    /// <summary>この記録を最初に出したマッチの<c>session_id</c>。</summary>
    public long? Sid { get; set; }

    public BestSource? Src { get; set; }

    /// <summary>同じ長さの記録を持つすべてのマッチの<c>session_id</c>。</summary>
    public SortedSet<long> Holders { get; } = [];

    /// <summary>数えたラウンドが1本以上あるマッチの数。</summary>
    public int Sessions { get; set; }

    /// <summary>数えたラウンドの数。</summary>
    public int Rounds { get; set; }

    /// <summary>数えなかったラウンドの数。最後まで終わっていないか、長さの記録がないもの。</summary>
    public int Skipped { get; set; }
}

/// <summary>進行中の対戦と比べるベスト（<c>LiveProgress</c>が使う）。</summary>
/// <remarks>作るたびに<c>replays</c>を全件読む。配信パネルは何度も描き直すので呼び出し側で結果を保持して使い回す。数秒古くても支障はない。</remarks>
/// <param name="Names">側の判定に使った自分の名前。もう一度<c>replays</c>を読まずに済むよう一緒に返す。</param>
public sealed record MatchProgressBests(IReadOnlyDictionary<MatchKey, MatchBestCell> Bests,
                                        IReadOnlyList<string> Names);


/// <summary>対戦のベストの計算。DBの読み取りは<c>TH09.Record</c>の<c>MatchBests</c>が行う。</summary>
public static class MatchBestRules
{
    /// <summary>DBから読んだ1マッチの値を自分の側から見た情報にする。</summary>
    /// <param name="higanMark">紐付いたリプレイにHiganRToolのネット対戦の印があるか。</param>
    /// <param name="seat"><c>session_net_play.seat</c>。行がなければ<c>null</c>。</param>
    public static MatchSessionInfo SessionInfoOf(
        long sid, long? gameMode, long? difficulty, long? p1Char, long? p2Char,
        long? p1Control, long? p2Control, string? execType, long? replayId, string? source,
        string? p1Name, string? p2Name, long? ownerSide, long? ownOverride, bool higanMark,
        IReadOnlyList<string> names, long? seat, bool ignoreCase, bool partial)
    {
        var bucket = SessionSide.Bucket(gameMode, source, execType, p1Control, p2Control, higanMark);
        var (side, own, prov) = SessionSide.Of(ownOverride, ownerSide, p1Name, p2Name, names,
                                               replayId, p1Control, p2Control, seat,
                                               execType, ignoreCase, partial);
        long? me = side is null ? null : (side == 1 ? p1Char : p2Char);
        long? foe = side is null ? null : (side == 1 ? p2Char : p1Char);
        return new MatchSessionInfo(sid, bucket, side, own, prov, me, foe, replayId, difficulty);
    }

    /// <summary>DBの<c>seat</c>の値を整数にする。数として読めなければ<c>null</c>。</summary>
    public static long? SeatOf(object v) => v switch
    {
        long l => l,
        double dd => (long)dd,
        string t when long.TryParse(t, NumberStyles.AllowLeadingSign,
                                    CultureInfo.InvariantCulture, out var p) => p,
        _ => null,
    };

    /// <summary>ラウンド1本を<paramref name="key"/>のベストに反映する。</summary>
    /// <param name="seen">鍵ごとの数え終わったマッチ。同じマッチを2回数えないために使う。</param>
    /// <param name="scanBySid">走査で作ったマッチから元のリプレイへの対応。</param>
    public static void Bump<TKey>(Dictionary<TKey, MatchBestCell> data, Dictionary<TKey, HashSet<long>> seen,
                                  TKey key, long sid, string? status, long? frames, long? round,
                                  Dictionary<long, long> scanBySid) where TKey : notnull
    {
        if (!data.TryGetValue(key, out var d)) data[key] = d = new MatchBestCell();
        if (status != RecordLabels.MatchRoundStatus || frames is null) { d.Skipped++; return; }
        d.Rounds++;
        if (!seen.TryGetValue(key, out var bag)) seen[key] = bag = [];
        if (bag.Add(sid)) d.Sessions++;

        if (d.Time is null || frames > d.Time)
        {
            d.Time = frames;
            d.Round = round;
            d.Sid = sid;
            d.Src = BestSource.OfSession(sid, scanBySid);
            d.Holders.Clear();
            d.Holders.Add(sid);
        }
        else if (frames == d.Time)
        {
            d.Holders.Add(sid);
        }
    }
}
