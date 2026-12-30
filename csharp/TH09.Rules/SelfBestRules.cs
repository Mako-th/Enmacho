using System.Globalization;

namespace TH09.Rules;

/// <summary>自己ベストの出どころ。</summary>
/// <remarks>
/// <see cref="Kind"/>によって入る番号が違う。
/// <see cref="Live"/>: <see cref="SessionId"/>だけ
/// <see cref="Scan"/>: 両方
/// <see cref="Replay"/>: <see cref="ReplayId"/>だけ
/// </remarks>
public sealed record BestSource(string Kind, long? SessionId, long? ReplayId)
{
    /// <summary>走査で作ったものではないマッチ。</summary>
    public const string Live = "live";

    /// <summary>リプレイを走査して作ったマッチ。</summary>
    public const string Scan = "scan";

    /// <summary>まだ走査していないリプレイ。スコアは復号結果から求めた概算。</summary>
    public const string Replay = "replay";

    /// <summary>マッチの出どころを作る。<paramref name="scanBySession"/>にあるマッチは<see cref="Scan"/>になる。</summary>
    public static BestSource OfSession(long sessionId, IReadOnlyDictionary<long, long> scanBySession)
    {
        ArgumentNullException.ThrowIfNull(scanBySession);
        return scanBySession.TryGetValue(sessionId, out var rid)
            ? new BestSource(Scan, sessionId, rid)
            : new BestSource(Live, sessionId, null);
    }

    public static BestSource OfReplay(long replayId) => new(Replay, null, replayId);

    /// <summary>診断の出力に使う文字列（<c>live:12</c> / <c>scan:12:34</c> / <c>replay:34</c>）。</summary>
    public string Text() => Kind switch
    {
        Scan => Scan + ":" + N(SessionId) + ":" + N(ReplayId),
        Replay => Replay + ":" + N(ReplayId),
        _ => Kind + ":" + N(SessionId),
    };

    private static string N(long? v) =>
        v is null ? "~" : v.Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>まだ走査していないリプレイの、1つの面で稼いだスコア。</summary>
/// <remarks>復号結果には各面の開始スコアしかないので、次の面の開始スコアとの差で求める。最後の面は次の面がないので求められない。</remarks>
/// <param name="Mode"><c>replays.mode</c>（0 = Story / 1 = Extra）。</param>
/// <param name="Stage">面（1始まり）。</param>
/// <param name="Delta">その面で稼いだスコア。クリアボーナスを含む。</param>
/// <param name="ScoreAtEnd">その面を終えたときの通しのスコア（次の面の開始スコア）。</param>
/// <param name="IsOwn">自分のリプレイかどうか（<see cref="ReplayOwn.Of"/>）。未判定なら<c>false</c>。</param>
public sealed record ReplaySegmentScore(long? Mode, long? Character, long? Difficulty, long Stage,
                                        long Delta, long ScoreAtEnd, long ReplayId, long? Opponent,
                                        bool IsOwn);

/// <summary>まだ走査していないリプレイの最終スコアの概算。</summary>
/// <remarks>最後の面で稼いだスコアとクリアボーナスを含まないので実際のスコアはこれ以上になる。画面では<c>≥</c>を付ける。</remarks>
/// <param name="Score">各面の開始スコアの最大。</param>
public sealed record ReplayFinalScore(long? Mode, long? Character, long? Difficulty,
                                      long Score, long ReplayId, bool IsOwn);

/// <summary>クリアボーナスを除いた面ごとの自己ベスト1行。配信パネルのSBに使う。</summary>
/// <remarks>要約カードに使う<see cref="BestTableRow"/>はクリアボーナスを含むので値は一致しない。</remarks>
/// <param name="Opponent">相手キャラ。6面までは相手ごとに別の行になる。7面以降は自分のキャラごとに相手が決まっているので相手では分けない。</param>
/// <param name="Score">クリアボーナスを除いたスコアのベスト。未走査のリプレイはクリアボーナスが分からないので対象に入らない。</param>
/// <param name="ScoreSource"><paramref name="Score"/>の出どころ。<see cref="BestSource.Replay"/>にはならない。</param>
/// <param name="Time">最短の時間（フレーム）。</param>
public sealed record SegmentBestRawRow(long? Mode, long? Character, long? Difficulty, long? Stage,
                                       long? Opponent, long? Score, BestSource? ScoreSource,
                                       long? Time, BestSource? TimeSource);

/// <summary>面のクリアボーナスを探すための表。<c>clear_bonuses</c>を1回読むだけで多数のマッチに使えるようにする。</summary>
/// <param name="ById"><c>clear_bonus_id</c>ごとの<c>total_bonus</c>。</param>
/// <param name="ByStage"><c>session_id</c>と面（1始まり）の組ごとの<c>total_bonus</c>。</param>
public readonly record struct ClearBonusIndex(IReadOnlyDictionary<long, long> ById,
                                                IReadOnlyDictionary<(long Sid, long Stage), long> ByStage)
{
    /// <summary>面のクリアボーナスを返す。<paramref name="clearBonusId"/>で見つからなければマッチと面で探す。</summary>
    /// <returns>どちらでも見つからなければ<c>null</c>。クリアしていない面にはクリアボーナスがない。</returns>
    public long? Resolve(long sessionId, long? clearBonusId, long? stageNumber)
    {
        if (clearBonusId is long cbid && ById.TryGetValue(cbid, out var byId)) return byId;
        if (stageNumber is long sn && ByStage.TryGetValue((sessionId, sn), out var byStage)) return byStage;
        return null;
    }
}

/// <summary>クリアボーナスを含む面ごとの自己ベスト1行。</summary>
/// <param name="Opponent">相手キャラ。7面以降の扱いは<see cref="SegmentBestRawRow"/>と同じ。</param>
/// <param name="Score">その面で稼いだスコアのベスト。マッチの記録と未走査のリプレイの概算のうち大きい方。</param>
/// <param name="Time">最短の時間（フレーム）。リプレイには時間が入っていないのでマッチの記録だけから求める。</param>
public sealed record BestTableRow(long? Mode, long? Character, long? Difficulty, long? Stage,
                                  long? Opponent, long? Score, BestSource? ScoreSource,
                                  long? Time, BestSource? TimeSource);

/// <summary>統計タブが自己ベストを計算するための材料。</summary>
/// <param name="ReplaySegments">未走査のリプレイの面ごとのスコア。他人のリプレイも含む。</param>
/// <param name="ReplayFinals">未走査のリプレイの最終スコアの概算。他人のリプレイも含む。</param>
/// <param name="ScanBySession">走査で作ったマッチから元のリプレイへの対応。</param>
public sealed record SelfBestSources(IReadOnlyList<ReplaySegmentScore> ReplaySegments,
                                     IReadOnlyList<ReplayFinalScore> ReplayFinals,
                                     IReadOnlyDictionary<long, long> ScanBySession);


/// <summary>自己ベストの計算。DBの読み取りは<c>TH09.Record</c>の<c>SelfBests</c>が行う。</summary>
public static class SelfBestRules
{
    /// <summary>隣り合う面の開始スコアの差を取る数。Storyは9面なので8つになる。</summary>
    public const int SegmentPairs = 8;

    /// <summary>復号済みのリプレイ1本から面ごとのスコアを求める。JSONとして読めなければ空を返す。</summary>
    /// <remarks>面の順に返す。呼び出し側は同じスコアなら先に来た方をベストにするので、並びを変えると結果が変わる。</remarks>
    /// <exception cref="InvalidDataException">JSONとしては読めたが、<c>stages</c>の構造が想定と違う。</exception>
    public static List<ReplaySegmentScore> SegmentScoresOf(
        long rid, long? mode, long? diff, long? ch, bool isOwn, string? decodedJson)
    {
        var outRows = new List<ReplaySegmentScore>();
        if (!TryStages(decodedJson, out var root, out var stages)) return outRows;

        // indexごとの開始スコアと相手キャラ。2P側の面（10〜19）も入るが、下で読むのは0〜8だけ
        var score = new Dictionary<long, long?>();
        var oppo = new Dictionary<long, long?>();
        foreach (var s in stages)
        {
            if (s.Kind != CanonJson.Kind.Object)
                throw new InvalidDataException(
                    "stagesの要素がオブジェクトでない（原本は .get() でAttributeError）");
            if (!s.Members.TryGetValue("index", out var idx) || idx.Kind == CanonJson.Kind.Null)
                continue;
            var key = ReplayStages.AsPythonInt(idx, "index");
            score[key] = Member(s, "score");
            oppo[key] = Member(s, "opponent");
        }

        // 途中の面から始めたリプレイでは始める前の空の面との差をスコアとして数えない
        var raw = ReplayStages.RawP1Stages(root);
        var kept = ReplayStages.DropEmptyHead(raw);
        for (var i = kept.Count < raw.Count ? kept[0].Index : 0; i < SegmentPairs; i++)
        {
            if (!score.TryGetValue(i, out var a) || a is null) continue;
            if (!score.TryGetValue(i + 1, out var b) || b is null) continue;
            var delta = b.Value - a.Value;
            if (delta <= 0) continue;
            oppo.TryGetValue(i, out var opp);
            outRows.Add(new ReplaySegmentScore(mode, ch, diff, i + 1, delta, b.Value,
                                               rid, opp, isOwn));
        }
        return outRows;
    }

    /// <summary><c>stages</c>の配列を取り出す。</summary>
    /// <returns>取り出せたかどうか。JSONとして読めないかオブジェクトでなければ<c>false</c>。<c>stages</c>の鍵がなければ空の配列で<c>true</c>。</returns>
    private static bool TryStages(string? decodedJson, out CanonJson.Node root,
                                  out IReadOnlyList<CanonJson.Node> stages)
    {
        stages = [];
        root = default!;
        if (decodedJson is null) return false;
        try
        {
            root = ReplayStages.Parse(decodedJson);
        }
        catch (InvalidDataException)
        {
            return false;
        }
        if (root.Kind != CanonJson.Kind.Object) return false;
        if (!root.Members.TryGetValue("stages", out var v)) return true;
        if (v.Kind == CanonJson.Kind.Null)
        {
            throw new InvalidDataException("decoded_jsonのstagesがnull（原本はforがTypeError）");
        }
        if (v.Kind != CanonJson.Kind.Array)
            throw new InvalidDataException("decoded_jsonのstagesが配列でない（原本はforが落ちる）");
        stages = v.Items;
        return true;
    }

    /// <summary>面の項目を整数で返す。鍵がないか<c>null</c>なら<c>null</c>。</summary>
    private static long? Member(CanonJson.Node stage, string name)
        => stage.Members.TryGetValue(name, out var v) && v.Kind != CanonJson.Kind.Null
            ? ReplayStages.AsPythonInt(v, name)
            : null;
}
