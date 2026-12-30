namespace TH09.Shell.Data;

/// <summary>自己検査・撮影・ベンチのために起動しているか。<c>true</c>なら本物のゲームのフォルダと設定に触らない。</summary>
/// <remarks>
/// <c>Program.cs</c>が<c>--selftest</c>と<c>--hitwindow-bench</c>のときに<c>true</c>にする。
/// 前回の走査が残したリプレイの復元、バックアップの片付け、設定への保存をしない。
/// <c>--dump-</c>の診断ではこちらを<c>true</c>にせず<see cref="LogSource.SuppressFileWrites"/>だけを使う。偽の起動役で復元の呼び出しを検査する診断があるため。
/// </remarks>
internal static class TestLaunchGuard
{
    public static bool Active { get; set; }
}
