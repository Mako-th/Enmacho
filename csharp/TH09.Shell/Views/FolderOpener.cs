using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace TH09.Shell.Views;

/// <summary>フォルダをエクスプローラーで開く。</summary>
/// <remarks>
/// Avaloniaの<see cref="ILauncher"/>の<c>LaunchDirectoryInfoAsync</c>だけを使う。
/// ファイルを既定のアプリで実行する<c>LaunchFileAsync</c>と<c>Process.Start</c>は使わない。
/// <see cref="ILauncher"/>にはファイルを選択した状態で開く機能がないのでフォルダを開くだけになる。
/// </remarks>
internal static class FolderOpener
{
    /// <summary>フォルダを開く。開けなければログに残す。</summary>
    /// <param name="top">Viewが載っているウィンドウ。</param>
    /// <param name="directory">開くフォルダ。nullか空なら何もしない。</param>
    public static async Task RevealAsync(TopLevel? top, string? directory)
    {
        if (top is null || string.IsNullOrWhiteSpace(directory)) return;
        try
        {
            var dir = new DirectoryInfo(directory);
            // フォルダがないとLauncherはfalseを返すだけなので先に調べて理由をログに残す
            if (!dir.Exists)
            {
                Data.LogSource.Warn("リプレイ", "フォルダがありません: " + directory);
                return;
            }
            var ok = await top.Launcher.LaunchDirectoryInfoAsync(dir);
            if (!ok) Data.LogSource.Warn("リプレイ", "フォルダを開けませんでした: " + directory);
        }
        catch (Exception ex)
        {
            Data.LogSource.Error("リプレイ", "フォルダを開けませんでした: " + ex.Message);
        }
    }
}
