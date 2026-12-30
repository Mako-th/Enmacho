namespace TH09.Record;

/// <summary>HiganRToolの印に書かれた1ラウンドの記録（<c>replay_mark_rounds</c>の1行）。</summary>
/// <remarks>
/// 名前の末尾の1と2は1Pと2P。<c>C231</c>は1P、<c>C232</c>は2Pの<c>C23</c>（C2とC3の数）。<c>null</c>はHiganRToolが読めなかった値。
/// 各値の意味は<c>TH09.Replay.HiganMarkRound</c>を参照。
/// </remarks>
public sealed record ReplayMarkRoundFacts(
    long RoundNo, long Frames, long? Winner,
    long? Life1, long? Life2, long? C231, long? C232,
    long? Boss1, long? Boss2, long? Rev1, long? Rev2,
    long? Score1, long? Score2);

/// <summary>HiganRToolがリプレイの末尾に付ける「印」を本体DBに入れる形にしたもの（<c>replay_marks</c>の1行と<c>replay_mark_rounds</c>の行）。</summary>
/// <remarks>
/// 印を読むのは<c>TH09.Replay.HiganMark</c>。<c>TH09.Record</c>は<c>TH09.Replay</c>を参照しないので<c>TH09.Drive.HiganMarkFacts</c>がこの型に入れ替えて渡す。
/// 各値の意味は<c>TH09.Replay.HiganMarkRead</c>を参照。
/// </remarks>
/// <param name="Status">印の種類。<see cref="StatusNet"/>・<see cref="StatusMenu"/>・<see cref="StatusUnknownVersion"/>・<see cref="StatusBroken"/>のどれか。</param>
/// <param name="RawBody">印の本文（最初のNULまで）の原文。1バイトを1文字にしてある。</param>
public sealed record ReplayMarkFacts(
    string Status,
    long? MarkVersion,
    string RawBody,
    string? Error,
    string? Peer, string? SelfName, long? Side, long? Lat, long? PingMs, string? Result, string? AtLocal,
    string? Role, string? WatchP1, string? WatchP2,
    string? Sync, long? Build, long? StartUtc, long? MatchNo,
    long? NetPingMedianMs, long? NetPingMaxMs, long? NetStalls, long? NetRewinds, long? NetResimTicks,
    long? RoundsDropped, long? ChargeP1, long? ChargeP2, string? MenuVer,
    IReadOnlyList<ReplayMarkRoundFacts> Rounds)
{
    /// <summary>ネット対戦のリプレイの印（バージョン1）。</summary>
    public const string StatusNet = "net";

    /// <summary>ゲームのメニューで保存したリプレイの印（バージョン2）。</summary>
    public const string StatusMenu = "menu";

    /// <summary>知らないバージョンの印。</summary>
    public const string StatusUnknownVersion = "unknown_version";

    /// <summary>知っているバージョンだが本文が壊れている印。</summary>
    public const string StatusBroken = "broken";

    /// <summary>ネット対戦のリプレイを保存した人のサイド（1 / 2）。観戦の印とネット対戦以外の印では<c>null</c>。</summary>
    public int? PlaySide => Status == StatusNet && Role is null or "play" && Side is 1 or 2 ? (int)Side.Value : null;
}
