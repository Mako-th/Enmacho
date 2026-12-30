using System.Runtime.CompilerServices;

namespace TH09.Shell;

// 配信パネルの右クリックのメニューの英語。ウィンドウの題「配信パネル」はEn.TopBar.csにある。
// メニューの「背景色」「黒」「濃紺」「緑（クロマキー）」「マゼンタ（クロマキー）」「閉じる」はEn.Settings.cs、本文の「（R{0}）」などはEn.Play.csにある。
// SB / PB / Target / WRは設定ファイルに保存する名前なので訳さない。本文のほかの文字は日本語の画面でも英字。
internal static partial class En
{
    [ModuleInitializer]
    internal static void AddStreamPanel() => Add(
        Tr("表示項目", "Items to show"),
        Tr("文字拡大", "Larger text"),
        Tr("文字縮小", "Smaller text"),
        Tr("常に手前の切り替え（排他フルスクリーンと併用しないでください）", "Toggle always on top (do not use with exclusive fullscreen)"),
        Tr("枠なし表示の切り替え（ドラッグで移動）", "Toggle borderless (drag to move)"),
        Tr("サイズ初期化（{0}x{1}）", "Reset size to {0}x{1}"),
        Tr("画面外へ退避", "Move off-screen"),
        Tr("画面に復帰", "Bring back on-screen"));
}
