using System.Runtime.CompilerServices;

namespace TH09.Shell;

// 履歴タブの英語（見出し・種別のラベル・削除と整理の確認・通知・右クリックのメニュー）。
// 本体DBを読めなかったときの3つの文はEn.Replay.cs、「有」はEn.ReplayDetail.csにある。
internal static partial class En
{
    [ModuleInitializer]
    internal static void AddHistory() => Add(
        // ---- 表の見出し（HistoryColumnsが日本語のまま持ち、画面に出すときに訳す） ----
        Tr("開始日時", "Started"),
        Tr("最終残機", "Final lives"),
        Tr("最終スコア", "Final score"),
        Tr("状態", "Status"),

        // ---- 表示種別のラベル・絞り込み ----
        Tr("実プレイ", "Live play"),
        Tr("リプレイ再生", "Replay playback"),
        Tr("リプレイ欄外のみ", "Only those not in the Replay tab"),

        // ---- 列の値・件数 ----
        Tr("無", "No", ctx: "replay"),
        Tr("全{0}件中{1}件", "{1} of all {0}"),

        // ---- 凡例・右クリックのメニュー ----
        Tr("薄い背景色の行 ＝ 履歴整理で削除されないマッチ（自己ベスト保持・走査由来）",
           "Shaded rows = matches kept when tidying (personal best holders, made by automatic scans)"),
        Tr("個別詳細表示", "Open details"),
        Tr("選択{0}件のDB記録削除", "Delete DB records of {0} selected matches"),
        Tr("このマッチのDB記録削除", "Delete DB record of this match"),

        // ---- 削除の確認 ----
        Tr("マッチ削除", "Delete matches"),
        Tr("選択した{0}件のマッチのDB記録を削除しますか？", "Delete the DB records of the {0} selected matches?"),
        Tr("マッチ{0}のDB記録を削除しますか？", "Delete the DB record of match {0}?"),
        Tr("\n\n生tick（Layer 0）も同時に削除されます。\nリプレイファイルとリプレイタブの登録は削除されません。",
           "\n\nThe raw ticks (Layer 0) are deleted together with them.\nThe replay files and their registration in the Replay tab are not deleted."),
        Tr("削除失敗", "Delete failed"),
        Tr("監視で記録中のマッチは削除できません。監視を停止してから削除してください。",
           "A match that is being recorded by monitoring cannot be deleted. Stop monitoring first, then delete it."),

        // ---- 整理の確認 ----
        Tr("履歴整理", "Tidy history"),
        Tr("全件", "all"),
        Tr("最新{0}件", "the latest {0}"),
        Tr("中断・リプレイは{0}、完走は{1}を保持し、それより古い{2}件のDB記録を削除します。\n自己ベスト（区間スコア・時間・最終スコア）を含むマッチと走査由来のマッチは削除されません。\n\n実行しますか？",
           "Keeps {0} of the aborted / replay matches and {1} of the completed matches, and deletes the {2} older DB records.\n"
           + "Matches that hold a personal best (segment score / time / final score) and "
           + "matches made by scans are kept.\n\nProceed?"),
        Tr("削除対象はありません。\n（自己ベストを含むマッチと保持件数以内のマッチは削除されません。）",
           "Nothing to delete.\n(Matches that hold a personal best and matches within the retention count are kept.)"));
}
