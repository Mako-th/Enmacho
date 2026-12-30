using TH09.Analysis;
using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>マッチやリプレイの記録がどうやってできたか。履歴タブとリプレイタブの「種別」の列に出す。</summary>
internal enum RecordKind
{
    /// <summary>走査がリプレイを再生して記録した。</summary>
    Scan,

    /// <summary>走査した記録ではないが、リプレイが登録されている。</summary>
    Replay,

    /// <summary>走査した記録ではなく、紐付いたリプレイもない。</summary>
    SessionOnly,
}

/// <summary>種別の決め方と名前。履歴タブとリプレイタブで同じものを使う。</summary>
internal static class RecordKinds
{
    public const string Header = "種別";

    /// <summary>種別の列の幅。いちばん長い「マッチ記録のみ」が入る大きさ。</summary>
    public const double Width = 140;

    public const string ScanText = "走査";

    public const string ReplayText = "リプレイ";

    public const string SessionOnlyText = "マッチ記録のみ";

    /// <summary>リプレイタブで、修復したコピーの行の種別に付ける文字。「リプレイ」の後ろに付けても<see cref="Width"/>に収まる長さにする。</summary>
    public const string FixedCopySuffix = "・修復";

    /// <summary>種別を決める。</summary>
    /// <param name="scanLinked">
    /// 走査が付けた紐付け（<c>session_replays.link_method</c>が<see cref="ScanLink.Method"/>）があるか。
    /// 更新日時から推測した紐付け（<c>mtime-nearest-session-end</c>）は中身を照合していないので含めない。
    /// </param>
    /// <param name="hasReplay">リプレイがあるか。リプレイタブでは常に<c>true</c>。</param>
    /// <remarks>走査した記録にもリプレイが紐付いているので先に走査かどうかを見る。</remarks>
    public static RecordKind Of(bool scanLinked, bool hasReplay)
        => scanLinked ? RecordKind.Scan
         : hasReplay ? RecordKind.Replay
                     : RecordKind.SessionOnly;

    /// <summary>走査が付けた紐付けか。</summary>
    public static bool IsScanLink(string? linkMethod)
        => string.Equals(linkMethod, ScanLink.Method, StringComparison.Ordinal);

    public static string Text(RecordKind kind) => kind switch
    {
        RecordKind.Scan => ScanText,
        RecordKind.Replay => ReplayText,
        _ => SessionOnlyText,
    };

    /// <summary>すべての紐付けを読むSQL。走査が付けた紐付けは<see cref="IsScanLink"/>で選ぶ。</summary>
    public const string SqlLinks = """
        SELECT sr.session_id,
               sr.replay_id,
               sr.link_method,
               sr.link_confidence
          FROM session_replays sr
         ORDER BY sr.session_id, sr.replay_id
        """;

    /// <summary>走査が付けた紐付けのあるマッチとリプレイのIDを読む。</summary>
    /// <remarks>
    /// 紐付けがあるかだけを見る。
    /// <see cref="TH09.Record.SessionProtection.Scanned"/>は走査した記録がリプレイの内容を全部含んでいるかまで照合する。
    /// </remarks>
    public static ScanLinkIds ReadScanLinks(AnalysisDb db)
    {
        ArgumentNullException.ThrowIfNull(db);
        var sessions = new HashSet<long>();
        var replays = new HashSet<long>();
        var pairs = new HashSet<(long, long)>();
        TrackerDb.ForEachRow(db, SqlLinks, r =>
        {
            if (!IsScanLink(TrackerDb.StringOrNull(r, 2))) return;
            sessions.Add(r.GetInt64(0));
            replays.Add(r.GetInt64(1));
            pairs.Add((r.GetInt64(0), r.GetInt64(1)));
        });
        return new ScanLinkIds(sessions, replays, pairs);
    }
}

/// <summary>走査が付けた紐付けのID。</summary>
/// <param name="Sessions">マッチのID。</param>
/// <param name="Replays">リプレイのID。</param>
/// <param name="Pairs">マッチとリプレイのIDの組。1本のリプレイに走査の紐付けと推測の紐付けの両方が付くことがあるので、紐付けが走査のものかどうかはこの組で調べる。</param>
internal sealed record ScanLinkIds(IReadOnlySet<long> Sessions, IReadOnlySet<long> Replays,
                                   IReadOnlySet<(long Session, long Replay)> Pairs)
{
    /// <summary>走査が付けた紐付けが1つもない。</summary>
    public static ScanLinkIds Empty { get; } =
        new(new HashSet<long>(), new HashSet<long>(), new HashSet<(long, long)>());
}
