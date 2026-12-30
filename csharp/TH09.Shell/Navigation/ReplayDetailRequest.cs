namespace TH09.Shell.Navigation;

/// <summary>ラウンドの位置。MatchにはStageがないので<c>Stage</c>は<c>null</c>。</summary>
/// <remarks>
/// 行の番号ではなく面番号（<c>stages.stage_number</c>）とラウンド番号（<c>rounds.round_number</c>）で表す。
/// 本体DBとLayer 0のどちらのラウンドも同じ値で指せるようにするため。
/// </remarks>
internal readonly record struct RoundKey(int? Stage, int Round);

/// <summary>リプレイの詳細に何を表示するかの指定。</summary>
/// <remarks>
/// マッチとリプレイは片方だけでも指定できる。リプレイを保存していないマッチと、マッチの記録がない他人のリプレイがあるため。
/// 両方とも<c>null</c>なのは詳細をまだ1度も開いていないときの既定値。
/// </remarks>
internal readonly record struct ReplayDetailRequest
{
    private ReplayDetailRequest(long? sessionId, long? replayId, RoundKey? round = null)
    {
        SessionId = sessionId;
        ReplayId = replayId;
        Round = round;
    }

    /// <summary>開いたときに選ぶラウンド。<c>null</c>は指定なし。該当するラウンドがなければ指定なしと同じ。</summary>
    public RoundKey? Round { get; }

    /// <summary>同じ内容に、開いたときに選ぶラウンドを足す。</summary>
    public ReplayDetailRequest AtRound(int? stage, int round)
        => new(SessionId, ReplayId, new RoundKey(stage, round));

    /// <summary>マッチの番号（<c>sessions.session_id</c>）。他人のリプレイなどでマッチの記録がなければ<c>null</c>。</summary>
    public long? SessionId { get; }

    /// <summary>リプレイの番号（<c>replays.replay_id</c>）。リプレイを保存していないマッチなら<c>null</c>。</summary>
    public long? ReplayId { get; }

    /// <summary>マッチを指定して開く。履歴タブと統計タブが使う。</summary>
    public static ReplayDetailRequest FromSession(long sessionId, long? replayId = null)
        => new(sessionId, replayId);

    /// <summary>リプレイを指定して開く。リプレイタブが使う。</summary>
    public static ReplayDetailRequest FromReplay(long replayId, long? sessionId = null)
        => new(sessionId, replayId);

    /// <summary>DBから題を取得できないときに代わりに出す短い文字。</summary>
    public override string ToString()
        => (SessionId is long s ? "session " + s : L.T("sessionなし"))
           + " / " + (ReplayId is long r ? "replay " + r : L.T("replayなし"));
}
