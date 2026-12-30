using System.Runtime.Versioning;
using TH09.Record;
using TH09.Replay;

namespace TH09.Drive;

/// <summary>HiganRToolがリプレイに書き足した対戦の情報（印）を、TH09.Replayの型から本体DBに書くTH09.Recordの型に入れ直す。</summary>
/// <remarks>TH09.RecordはTH09.Replayを参照しないので両方を参照できるTH09.Driveに置く。値は変えない（勝者を1Pか2Pに直すなどの解釈はしない）。</remarks>
[SupportedOSPlatform("windows")]
internal static class HiganMarkFacts
{
    /// <summary>リプレイから印を読む。印がないか、印のある部分を読めなければnull。</summary>
    /// <remarks>登録のときnullを渡すと本体DBに前に書いた印の行は消える。</remarks>
    public static ReplayMarkFacts? Read(string path) => Of(HiganMark.ReadFile(path));

    public static ReplayMarkFacts? Of(HiganMarkRead m)
    {
        ArgumentNullException.ThrowIfNull(m);
        if (!m.HasMark) return null;
        var status = m.Status switch
        {
            HiganMarkStatus.Net => ReplayMarkFacts.StatusNet,
            HiganMarkStatus.Menu => ReplayMarkFacts.StatusMenu,
            HiganMarkStatus.UnknownVersion => ReplayMarkFacts.StatusUnknownVersion,
            HiganMarkStatus.Broken => ReplayMarkFacts.StatusBroken,
            // HasMarkがtrueになるのは上の4つだけ。種類が増えたときに誤った文字を書き込まないよう例外にする
            _ => throw new InvalidOperationException("HiganMarkStatus." + m.Status + "の文字が決まっていない"),
        };
        var rounds = new List<ReplayMarkRoundFacts>(m.Rounds.Count);
        for (var i = 0; i < m.Rounds.Count; i++)
        {
            var r = m.Rounds[i];
            rounds.Add(new ReplayMarkRoundFacts(
                RoundNo: i + 1, Frames: r.Frames, Winner: r.Winner,
                Life1: r.Life.P1, Life2: r.Life.P2, C231: r.C23.P1, C232: r.C23.P2,
                Boss1: r.Boss.P1, Boss2: r.Boss.P2, Rev1: r.Rev.P1, Rev2: r.Rev.P2,
                Score1: r.Score.P1, Score2: r.Score.P2));
        }
        return new ReplayMarkFacts(
            Status: status, MarkVersion: m.Version, RawBody: m.RawBody, Error: m.Error,
            Peer: m.Peer, SelfName: m.Self, Side: m.Side, Lat: m.Lat, PingMs: m.PingMs, Result: m.Result,
            AtLocal: m.AtLocal, Role: m.Role, WatchP1: m.WatchP1, WatchP2: m.WatchP2,
            Sync: m.Sync, Build: m.Build, StartUtc: m.StartUtc, MatchNo: m.MatchNo,
            NetPingMedianMs: m.NetPingMedianMs, NetPingMaxMs: m.NetPingMaxMs, NetStalls: m.NetStalls,
            NetRewinds: m.NetRewinds, NetResimTicks: m.NetResimTicks,
            RoundsDropped: m.RoundsDropped, ChargeP1: m.ChargeP1, ChargeP2: m.ChargeP2, MenuVer: m.MenuVer,
            Rounds: rounds);
    }
}
