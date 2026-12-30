using System.Runtime.CompilerServices;

namespace TH09.Shell;

// プレイタブの英語（タブの見出し・待機中の文・記録の状態の1行・本文の「相手」）。
// 本文のStage / Round / Score: / Diff: などは日本語の画面でも英字なので表に入れない。キャラ名はゲームの用語なので訳さない。
// 本体DBを読めなかったときの3つの文はEn.Replay.csにある。
internal static partial class En
{
    [ModuleInitializer]
    internal static void AddPlay() => Add(
        // ---- タブの見出し（統計の列の「プレイ」はPlaysと訳すので、ctxで分ける） ----
        Tr("プレイ", "Play", ctx: "tab"),

        // ---- 本文 ----
        Tr("マッチ待機中…", "Waiting for a match..."),
        Tr(" 相手: ", " Opp.: "),
        Tr("（R{0}）", "(R{0})"),
        Tr("（面終了時）", "(stage end)"),
        Tr("（マッチ全体）", "(whole match)"),

        // ---- 配信パネル ----
        Tr("設定を保存できませんでした。設定ファイルの保存先に書き込めるか確認してください（{0}）。",
           "Could not save the settings. Check that the settings file location is writable ({0})."),

        // ---- 記録の状態の1行 ----
        Tr("記録中のマッチです。", "Recording this match."),
        Tr("監視中です。マッチが始まると記録します。表示中の内容は最後に記録されたマッチです。",
           "Monitoring. Recording starts when a match begins. The match shown is the last one recorded."),
        Tr("現在は記録していません。上段の「監視」を押すと記録を開始します。表示中の内容は最後に記録されたマッチです。",
           "Not recording. Press Monitor at the top to record. The match shown is the last one recorded."));
}
