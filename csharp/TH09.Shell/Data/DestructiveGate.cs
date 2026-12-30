using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>本体DBとLayer 0の記録を消す操作（削除・整理・被弾窓の削除・Layer 0の縮小）を、いま実行してよいか判定する。</summary>
/// <remarks>
/// 次のときは断る。
/// Layer 0を縮小している間: <c>VACUUM</c>の間はほかの接続が書き込めない
/// 走査が動いている間: 書いている途中の記録を消すと食い違う。別のプロセスの走査も調べる
/// 記録中のマッチを消すとき: <see cref="RecordingRefusal"/>で調べる
/// 状態を値ではなく関数で受け取る。確認を出してから「はい」が押されるまでの間に走査が始まることがあるため。
/// 履歴とリプレイのタブには同じインスタンスを渡す。別々にすると片方に走査の状態が伝わらない。
/// </remarks>
internal sealed class DestructiveGate
{
    /// <summary>このアプリが起動した走査が動いているか。<c>DriveControlViewModel</c>の値を使う。</summary>
    internal Func<bool> IsScanRunning { get; set; } = () => false;

    /// <summary>別のプロセスの走査が動いているか。診断では差し替える。</summary>
    internal Func<bool> ScanActiveOutside { get; set; } = ScanActiveOutsideReal;

    /// <summary>Layer 0を縮小している間か。<c>ReplayTabViewModel</c>の値を使う。</summary>
    internal Func<bool> IsCompacting { get; set; } = () => false;

    private static bool ScanActiveOutsideReal()
        => OperatingSystem.IsWindows() && BackupLayout.ScanIsActiveElsewhere();

    /// <summary>監視か走査が本体DBに書くためのロックを取っているか。診断では差し替える。</summary>
    internal Func<bool> IsRecording { get; set; } = RecordingReal;

    private static bool RecordingReal() => HistoryMaintenance.IsWriterBusy();

    public const string BlockedByRecording = "監視で記録中のマッチは削除できません。監視を停止してから削除してください。";

    /// <summary>記録中のマッチを消そうとしているなら断る理由を返す。消してよければ<c>null</c>。</summary>
    /// <param name="includesRunning">消すマッチに<c>running</c>のものがあるか。</param>
    /// <remarks>監視も走査も書いていなければ<c>running</c>は前回の記録が閉じずに終わった残りなので消してよい。</remarks>
    internal string? RecordingRefusal(bool includesRunning)
        => includesRunning && IsRecording() ? BlockedByRecording : null;

    /// <summary>走査が動いているか、動いているならどこで動いているか。バックアップの削除では場所によって断る文を変える。</summary>
    internal ScanBlock ScanBlocking()
        => IsScanRunning() ? ScanBlock.Own : ScanActiveOutside() ? ScanBlock.Outside : ScanBlock.None;

    /// <summary>消す操作を断る理由。実行してよければ<c>null</c>。呼び出し側は断るとき必ずこの文を画面に出す。</summary>
    internal string? Refusal()
    {
        if (IsCompacting()) return ReplayOwnLabels.BlockedByCompact;
        if (ScanBlocking() != ScanBlock.None) return ReplayOwnLabels.BlockedByScan;
        return null;
    }
}

/// <summary>走査が動いている場所。</summary>
internal enum ScanBlock
{
    /// <summary>走査は動いていない。</summary>
    None,

    /// <summary>このアプリが起動した走査が動いている。</summary>
    Own,

    /// <summary>他のプロセスの走査が動いている。</summary>
    Outside,
}
