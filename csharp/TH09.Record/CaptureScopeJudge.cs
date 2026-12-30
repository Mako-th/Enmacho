using TH09.Record.Generated;
using TH09.TickBus;
using R = TH09.Generated.TickWords.Record;

namespace TH09.Record;

/// <summary>1tickのレコードから遊び方（<see cref="CaptureScope"/>）を決める。</summary>
/// <remarks>
/// 記録している最中に呼ぶのでDBは読まない。
/// リプレイの再生中はレコードだけではネット対戦と同じPCでの対戦を区別できない。どちらも両側を人が操作しているように見えるためリプレイの出どころを引数で受け取る。
/// <c>replays.source</c>はAdonisのリプレイを別のフォルダに移すと正しく決まらない。そのときは遊び方を間違え、取るはずの被弾窓を取らないことがある。
/// HiganRToolのネット対戦が分かるのはリプレイの再生中だけ。実際のプレイの監視では印がないので<see cref="CaptureScope.Local"/>になる。
/// </remarks>
public static class CaptureScopeJudge
{
    /// <summary>そのtickの遊び方。</summary>
    /// <param name="adonisLoaded">ゲームに<c>adonis2.dll</c>が読み込まれているか。Adonisから起動したゲームは対人のMatchから抜けられないので実際のプレイならネット対戦と決まる。</param>
    /// <param name="replaySource">再生しているリプレイの<c>replays.source</c>。分からなければ<c>null</c>。</param>
    /// <param name="replayHiganMark">再生しているリプレイにHiganRToolのネット対戦の印（<c>replay_marks.status = 'net'</c>）があるか。HiganRToolのリプレイは<c>replays.source</c>が通常のリプレイと同じなのでこの印で見分ける。</param>
    public static string OfRecord(TickRecord rec, bool adonisLoaded, string? replaySource, bool replayHiganMark)
    {
        uint mode = rec.At(R.ModeOffset);
        var (_label, replayActive, _flag) = SnapshotMapper.ExecutionType(rec, adonisLoaded);
        if (mode == HitWindowConst.ModeStory) return CaptureScope.Story;
        if (mode == HitWindowConst.ModeExtra) return CaptureScope.Extra;
        if (rec.At(R.P1ControlOffset) == HitWindowConst.ControlCpu
            || rec.At(R.P2ControlOffset) == HitWindowConst.ControlCpu) return CaptureScope.Cpu;
        // 再生中はadonisLoadedを使わない。ゲームがAdonisから起動されたことは分かるが、再生しているリプレイの出どころは分からない
        if (replayActive != 0)
        {
            if (string.Equals(replaySource, HitWindowConst.ReplaySourceAdonis, StringComparison.Ordinal))
                return CaptureScope.Net;
            if (replayHiganMark) return CaptureScope.Higan;
            if (string.Equals(replaySource, HitWindowConst.ReplaySourceGame, StringComparison.Ordinal))
                return CaptureScope.Local;
            return CaptureScope.Unknown;
        }
        if (adonisLoaded) return CaptureScope.Net;
        return CaptureScope.Local;
    }
}
