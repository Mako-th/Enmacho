namespace TH09.Settings;

/// <summary>起動時に設定ファイルを自動で直した結果（<see cref="SettingsUpgrade"/>）を知らせる1行。<see cref="Paths.LayoutNotes"/>からログに出す。</summary>
/// <param name="Warn"><c>true</c> = 直せなかったという警告 / <c>false</c> = 直したという記録。</param>
public sealed record LayoutNote(bool Warn, string Text);
