using System.Runtime.CompilerServices;

namespace TH09.Shell;

// リプレイタブの英語（一覧・絞り込み・右クリックのメニュー・記録の削除と被弾窓を消す確認・結果の1行）。
// リプレイの詳細でも使う文（本体DBを読めないときの文など）もここに置く。
internal static partial class En
{
    [ModuleInitializer]
    internal static void AddReplay() => Add(
        // ---- タブの見出し・絞り込み ----
        Tr("リプレイ", "Replay"),
        Tr("絞り込み解除", "Reset filters"),
        Tr("ラウンド別時間", "Round times"),
        Tr("難易度 すべて", "Difficulty: All"),
        Tr("キャラ すべて", "Character: All"),
        Tr("1Pキャラ すべて", "1P character: All"),
        Tr("2Pキャラ すべて", "2P character: All"),
        Tr("Match Mode すべて", "Match Mode: All"),
        Tr("プレイヤー名 すべて", "Player name: All"),
        Tr("{0}件中{1}件", "{1} of {0}"),

        // ---- 一覧の列（ReplayColumnsが日本語のまま持ち、画面に出すときに訳す） ----
        Tr("日時", "Date"),
        Tr("スコア", "Score", ctx: "column"),
        Tr("残機", "Lives"),
        Tr("到達", "Reach"),
        Tr("時間", "Time"),
        Tr("結果", "Result"),
        Tr("合計", "Total"),
        Tr("種別", "Kind"),

        // ---- 列の値（結果・種別・Match Mode） ----
        Tr("完走", "Cleared"),
        Tr("中断", "Aborted"),
        Tr("走査", "Scan"),
        Tr("マッチ記録のみ", "Match record only"),
        Tr("・修復", " (repaired)"),
        Tr("人対人", "Human vs Human"),
        Tr("人対式", "Human vs CPU"),
        Tr("式対人", "CPU vs Human"),
        Tr("式対式", "CPU vs CPU"),

        // ---- 読み取りの失敗（リプレイの詳細でも使う） ----
        Tr("本体DBの場所が未設定です。", "The main DB location is not set (TrackerDb.MainDbPath)."),
        Tr("本体DBが見つかりません: {0}", "Main DB not found: {0}"),
        Tr("本体DBを読み込めませんでした: {0}", "Could not read the main DB: {0}"),
        Tr("リロードに失敗しました（表示は更新前のままです）: {0}", "Reload failed (the display is unchanged): {0}"),
        Tr("行を取得できませんでした", "No rows were returned"),
        Tr("中身を取得できませんでした", "No content was returned"),

        // ---- 右クリックのメニュー ----
        Tr("所有の手動設定", "Set ownership manually"),
        Tr("自動判定", "Back to automatic"),
        Tr("自分以外", "Not mine"),
        Tr("1P指定", "Mine as 1P"),
        Tr("2P指定", "Mine as 2P"),
        Tr("自分指定", "Mark as mine"),
        Tr("記録削除", "Delete record"),
        Tr("被弾窓のみ削除", "Delete hit windows only"),
        Tr("エクスプローラーで表示", "Show in Explorer"),
        Tr("表示を全チェック", "Check all shown rows"),
        Tr("チェック解除", "Clear checks"),
        Tr("チェック{0}件", "{0} checked"),
        Tr("対象の行がありません", "No target rows"),
        Tr("対象{0}件（{1}）", "{0} target(s) ({1})"),
        Tr("チェックした行", "checked rows"),
        Tr("右クリックした行", "right-clicked row"),
        Tr("（{0}件）", " ({0})"),

        // ---- 記録の削除の確認 ----
        Tr("リプレイ記録削除", "Delete replay records"),
        Tr("今後の一括登録から除外", "Delete, and exclude it from future bulk registrations"),
        Tr("記録のみ削除", "Delete the record only"),
        Tr("キャンセル", "Cancel"),
        Tr("{0}件のリプレイの記録を削除します。走査で作成した記録は削除されます。監視で記録したプレイは残り、リプレイとの紐付けだけが解除されます。.rpyファイルは削除されません。",
           "{0} replay record(s) will be deleted. Records made by scanning are erased. "
           + "Plays recorded by monitoring remain, and only their link to the replay is removed. "
           + ".rpy files are not deleted."),
        Tr("「・修復」の行の記録を削除すると、元のリプレイの行が一覧に戻ります。",
           "Deleting the record of a \"(repaired)\" row brings the original replay's row back to the list."),
        Tr("本体DBの場所が不明なため、記録を削除できません。",
           "Cannot delete records because the main DB location is unknown."),
        Tr("Layer 0の場所が未設定です。走査で作成した生tickを削除できないため、記録を削除できません。",
           "The Layer 0 location is not set. Records are not deleted, because the raw ticks of scan-made records cannot be erased."),
        Tr("理由不明", "unknown reason"),
        Tr("{0}の準備に失敗しました: {1}", "Could not prepare \"{0}\": {1}"),

        // ---- 被弾窓だけ消す確認 ----
        Tr("被弾窓削除", "Delete hit windows"),
        Tr("スコア・ラウンドなどの記録と生tick、走査済みの印は残ります。",
           "Records such as scores and rounds, the raw ticks, and the scanned marks remain."),
        Tr("削除した被弾窓は元に戻せません。", "Deleted hit windows cannot be restored."),
        Tr("削除後にLayer 0のファイルサイズを縮小します。数分かかる場合があり、その間は削除や、走査・監視の開始ができません（監視中は縮小しません）。",
           "Layer 0 is compacted after the deletion. This can take several minutes, during which deleting and starting scans or monitoring are unavailable"
           + " (it is not compacted while monitoring is running)."),
        Tr("本体DBの場所が不明なため、被弾窓を削除できません。",
           "Cannot delete hit windows because the main DB location is unknown."),
        Tr("Layer 0の場所が未設定のため、被弾窓を削除できません。",
           "Cannot delete hit windows because the Layer 0 location is not set."),
        Tr("走査中は削除と整理ができません。",
           "Deleting and tidying are unavailable while a scan is running."),
        Tr("Layer 0を縮小しています…（数分かかる場合があります）",
           "Compacting Layer 0… (this can take several minutes)"),
        Tr("Layer 0の縮小中は、削除や、走査・監視の開始ができません。",
           "Deleting, and starting scans or monitoring, are unavailable while Layer 0 is being compacted."),
        Tr("監視中のため、Layer 0は縮小していません。監視を停止してから被弾窓を削除すると縮小します。",
           "Layer 0 was not compacted because monitoring is running. Stop monitoring before deleting hit windows to have it compacted."),
        Tr("ドライブの空き容量を取得できなかったため、Layer 0は縮小していません。",
           "Layer 0 was not compacted because the drive's free space could not be read."),
        Tr("Layer 0のファイルが見つからないため、縮小していません。",
           "Layer 0 was not compacted because its file does not exist."),
        Tr("結果を取得できませんでした", "No result was returned"),

        // ---- 所有の手動設定 ----
        Tr("本体DBの場所が不明なため、所有の設定を変更できません。",
           "Cannot change ownership because the main DB location is unknown."),
        Tr("{0}に失敗しました: {1}", "\"{0}\" failed: {1}"),

        // ---- 書き込みの失敗（履歴の削除・記録の削除・所有の設定で使う。日本語はSchemaVersion.TooNewTemplateとNotUpgradedTemplate） ----
        Tr("本体DBが新しいバージョンのアプリで更新されているため書き込めません（DBの形式番号は{0} / このバージョンが扱える形式番号は{1}）。アプリを最新バージョンに更新してから再度実行してください。",
           "The main DB was updated by a newer version of the app, so it cannot be written"
           + " (DB format number {0} / format number supported by this version {1}). Update the app to the latest version and try again."),
        Tr("本体DBの形式を更新できませんでした（DBの形式番号は{0} / このバージョンの形式番号は{1}）。監視または走査の終了後に再度実行してください。",
           "The main DB format could not be updated (DB format number {0} / format number of this version {1})."
           + " Try again after the monitor or the scan has finished."),

        // ---- ファイルの場所（一覧の右クリックと詳細で使う） ----
        Tr("ファイルが見つかりません。", "File not found."),
        Tr("この記録にはリプレイの保存場所が登録されていません。",
           "This record has no replay location (there is no row in replay_paths)."),
        Tr("このマッチに紐付いたリプレイはありません。", "No replay is linked to this match."));
}
