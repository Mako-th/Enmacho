using System.Runtime.CompilerServices;

namespace TH09.Shell;

// 上段（監視・配信パネル・走査・設定のボタン、走査の進み具合と終了結果、各種の確認、更新の通知）の英語。
// 子プロセスは日本語の行を出力する。アプリ本体が行から値を読み取り、「子の行」の文で英語に組み直す（Data/ChildLineText.cs）。
internal static partial class En
{
    [ModuleInitializer]
    internal static void AddTopBar() => Add(
        // ---- 名前（ボタンと終了結果の先頭に出す。ログでは英語の画面でも日本語） ----
        // アプリの名前はGensou Enmachou。花映塚はPoFVと書く。
        Tr("幻想閻魔帳", "Gensou Enmachou"),
        Tr("幻想閻魔帳（開発者版）", "Gensou Enmachou (Developer build)"),
        Tr("設定", "Settings"),
        Tr("監視", "Monitor"),
        Tr("Replay保存監視", "Replay save watching"),
        Tr("リプレイの一括登録", "Bulk registration of replays"),
        Tr("退避リプレイの復元", "Replay restore"),
        Tr("配信パネル", "Stream panel"),
        Tr("停止", "Stop"),

        // ---- 上段の帯（走査の進み具合・監視の状態） ----
        Tr("走査: 実行中", "Scan: running"),
        Tr("走査: 停止中…", "Scan: stopping…"),
        Tr("走査{0} / {1}本", "Scanning {0} / {1}"),
        Tr("Layer 1作り直し{0} / {1}", "Layer 1 rebuild {0} / {1}"),
        Tr("監視: {0}", "Monitor: {0}"),
        Tr("走査中", "Scanning"),
        Tr("停止しました", "Stopped"),

        // ---- 終了結果と失敗の理由（子プロセスや例外が出した日本語の理由は、英語の文の後ろにそのまま付く） ----
        Tr("前回の走査で退避したリプレイを元に戻しました: {0}",
           "Restored the replays that the previous scan had set aside: {0}"),
        Tr("前回の走査で退避したリプレイを元に戻しました（{0}件）",
           "Restored the replays that the previous scan had set aside ({0})"),
        Tr("{0}: 停止できませんでした", "{0}: could not stop"),
        Tr("{0}: 停止できません（{1}）", "{0}: Could not stop ({1})"),
        Tr("{0}: 開始できません（{1}）", "{0}: Could not start ({1})"),
        Tr("{0}: 正常に終了しました", "{0}: finished successfully"),
        Tr("{0}: 正常に終了しました。{1}", "{0}: finished successfully. {1}"),
        Tr("{0}: エラーで終了しました。{1}（{2}）", "{0}: ended with an error. {1} ({2})"),
        Tr("{0}: エラーで終了しました（{1}）", "{0}: ended with an error ({1})"),
        Tr("走査の予定を確認できませんでした（{0}）。", "The scan plan could not be checked ({0})."),
        Tr("終了コード{0}: {1}", "exit code {0}: {1}"),
        // 終了コードの名前（ChildExit.CodeName）
        Tr("正常終了", "success"),
        Tr("強制終了", "terminated"),
        Tr("記録できなかったリプレイあり", "some replays could not be recorded"),
        Tr("処理の失敗", "operation failed"),
        Tr("起動時の指定の誤り", "invalid launch options"),
        Tr("未登録のリプレイあり", "unregistered replays found"),
        Tr("セーブデータのバックアップ失敗", "save data backup failed"),
        Tr("異常終了", "crashed"),
        // 走査の終わり方。後ろに本数の内訳が続く
        Tr("途中で停止しました。", "stopped before the end."),
        Tr("終了しました（記録できなかったリプレイがあります）。", "finished (some replays could not be recorded)."),
        Tr("終了しました（照合不一致のリプレイがあります）。", "finished (some replays were mismatched)."),
        Tr("エラーで終了しました（{0}）。", "ended with an error ({0})."),
        Tr("正常に終了しました。", "finished successfully."),
        Tr("{0}: {1}済{2} / 不一致{3} / 失敗{4} / 中身が空{5} / 未処理{6}（全{7}件）",
           "{0}: {1} {2} done / {3} mismatched / {4} failed / {5} empty / {6} unprocessed (of {7})"),
        Tr(" ／ 停止理由: {0}", " / Stop reason: {0}"),
        Tr("／ {0}秒後に再起動します（{1}回目 / {2}回）", " / Restarting in {0}s (attempt {1} of {2})"),
        Tr("／ {0}回再起動しても異常終了が続いたため停止しました。「監視」を押すと再起動します",
           " / Stopped: it kept crashing after {0} restarts. Press [Monitor] to restart"),
        Tr("フォルダが指定されていません。", "No folder is selected."),
        Tr("設定の「リプレイのフォルダ」（ゲームフォルダ・ユーザーデータ・追加の置き場）の外にあるフォルダが選択されています: {0}。走査のウィンドウで外すか、設定の「基本」タブの「追加の置き場」に登録してください。",
           "Folders outside the \"Replay folders\" in Settings (the game folder, user data, and additional locations) "
           + "are selected: {0}. Remove them in the scan window, or add them to the additional locations on the Basic tab in Settings."),
        Tr("監視を停止できなかったため、走査を開始しませんでした。",
           "The scan was not started because monitoring could not be stopped."),
        Tr("監視の終了を待っています…", "Waiting for monitoring to stop…"),
        Tr("／ 「監視」を押すと再度開始します", " / Press \"Monitor\" to try again"),

        // ---- 子の行（監視の節目・一括登録の結果・対象0件の内訳・予定） ----
        Tr("th09.exeを検出しました（pid={0}）。", "Found th09.exe (pid={0})."),
        Tr("th09.exeが終了しました。次の起動を待機します。", "th09.exe has exited. Waiting for the next launch."),
        Tr("記録できません: tickフックを設定できません。詳細はログを確認してください。",
           "Not recording: the tick hook could not be set up. See the log for the reason."),
        Tr("記録できません: 花映塚に別のバージョンのDLLが読み込まれています。花映塚を終了して起動し直してください。",
           "Not recording: a different version of the DLL is loaded in the game. Close the game and start it again."),
        Tr("記録できません: 花映塚が管理者権限で起動しています。花映塚を通常の権限で起動し直してください。",
           "Not recording: the game is running as administrator. Start the game again without administrator rights."),
        Tr("再生を検出しました: session={0}", "Playback detected: match {0}"),
        Tr("session={0} を閉じました", "Match {0} closed"),
        Tr("対象0件の内訳（絞り込み後{0}件のうち）: 面数不足{1}件 / 対戦区分{2}件 / 実ファイルなし{3}件 / 対象フォルダ外{4}件 / "
           + "修復のコピーがある元のリプレイ{5}件 / 走査済み{6}件 / バージョンが最新{7}件 / 選定{8}件（その他{9}）",
           "Breakdown of 0 targets (of {0} after filters): too few stages {1} / match type {2} / no file {3} / "
           + "outside the target folders {4} / originals with a repaired copy {5} / already scanned {6} / version up to date {7} / selected {8} (other {9})"),
        Tr("走査しない種類: HiganRTool{0}件・thprac{1}件・未修復のHiganRTool{2}件",
           "excluded types: HiganRTool {0}, thprac {1}, unrepaired HiganRTool {2}"),
        Tr("走査するリプレイ: {0}本", "Replays to scan: {0}"),
        Tr("所要時間の目安: 約{0}分", "Estimated time: about {0} min"),
        Tr("所要時間の目安: 約{0}時間", "Estimated time: about {0} hours"),
        Tr("新しく登録したリプレイ: {0}件", "New replays registered: {0}"),
        Tr("走査するリプレイを確認中…", "Checking the replays to scan…"),
        Tr("走査対象のリプレイはありません。", "There are no replays to scan."),
        Tr("ファイル操作: コピー{0}件 / 配置済み{1}件", "File operations: {0} to copy / {1} already in place"),
        Tr("走査予定", "Scan plan"),
        Tr("走査の予定を読み込めませんでした。", "The scan plan could not be read."),

        // ---- 確認 ----
        Tr("「対象フォルダ」にある既存の.rpyファイルをすべて読み込んで登録します。\n件数が多いと時間がかかります。",
           "Decodes and registers all existing .rpy files in the \"Target folders\".\n"
           + "This can take a while when there are many files. The count appears in the top bar when it finishes."),
        Tr("監視停止", "Stop monitoring"),
        Tr("プレイ中です。停止しますか？現在のマッチの記録は途中で途切れます。",
           "A match is in progress. Stop anyway? The recording of the current match will be interrupted."),
        Tr("走査中です。閉じると走査が中断されます。閉じますか？",
           "A scan is in progress. Closing will interrupt it. Close anyway?"),
        Tr("プレイ中です。閉じますか？現在のマッチの記録は途中で途切れます。",
           "A match is in progress. Close anyway? The recording of the current match will be interrupted."),
        Tr("記録用データベース", "Recording database"),
        Tr("作成場所: {0}", "Location to create: {0}"),
        Tr("途中で停止するときは、上段の「停止」を押してください。", "To stop partway, press \"Stop\" in the top bar."),
        Tr("バックアップ空き不足", "Not enough space for the backup"),
        Tr("バックアップの保存先の空き容量が不足しています（必要{0} ／ 空き{1}）。前回のバックアップ（{2}件 / {3}）を先に削除すると保存できます。\n\n先に削除してからバックアップを作成し、走査を開始しますか？\n※作成が完了するまでの間、完成したバックアップが1つもない状態になります。",
           "There is not enough space at the backup location (needs {0} / free {1}). "
           + "Deleting the previous backup ({2} item(s) / {3}) first will make it fit.\n\n"
           + "Delete it first, then make the backup and start the scan?\n"
           + "Note: until the new backup is finished, no complete backup will exist."),
        Tr("監視を停止してから走査します。", "Monitoring will be stopped before the scan starts."),
        Tr("現在のマッチの記録は途中で途切れます。", "The recording of the current match will be interrupted."),
        Tr("このフォルダは、設定の「リプレイのフォルダ」（ゲームフォルダ・ユーザーデータ・追加の置き場）の外にあります。\n追加の置き場にも登録してから選択しますか？",
           "This folder is outside the \"Replay folders\" in Settings (the game folder, user data, and additional locations).\n"
           + "Add it to the additional locations too, and then select it?"),
        Tr("作成して登録", "Create and register"),
        Tr("後で", "Later"),

        // ---- 初回設定 ----
        Tr("初回設定", "First-time setup"),
        Tr("ゲームフォルダ", "Game folder"),
        Tr("未登録", "Not set"),
        Tr("選択…", "Select…"),
        Tr("ユーザーデータ: {0}", "User data: {0}"),
        Tr("プレイヤー名", "Player name"),
        Tr("リプレイの保存名", "Name used when saving replays"),
        Tr("追加", "Add"),
        Tr("データベース", "Database"),
        Tr("作成して一括登録", "Create and bulk register"),
        Tr("パス: {0}", "Path: {0}"),
        Tr("ゲームフォルダを保存できませんでした。設定ファイルの保存先に書き込めるか確認してください。",
           "Could not write the game folder. Check that the settings file location is writable."),

        // ---- 更新の通知 ----
        Tr("新しいバージョンがあります。今すぐ更新しますか？\n（このツールを終了して新しいバージョンに入れ替え、再起動します）",
           "A new version is available. Update now?\n(This tool will close, install the new version, and reopen.)"),
        Tr("更新中です。完了するまでお待ちください。", "An update is in progress. Please wait until it finishes."),
        Tr("前回の更新が中断されたままになっており、元に戻す処理を開始できませんでした。\n「{0}」の中身をすべて「{1}」へ上書きコピーし、update_pending.txtを削除してから再起動してください。\n理由: {2}",
           "The previous update stopped partway, and the process that restores the files could not be started.\n"
           + "Copy everything in \"{0}\" into \"{1}\", overwriting the files, delete update_pending.txt, and then start the tool again.\n"
           + "Reason: {2}"),

        // ---- フォルダを選ぶウィンドウの題 ----
        Tr("走査対象フォルダ", "Folders to scan"),
        Tr("ゲームフォルダ（th09.exeのあるフォルダ）", "Game folder (the folder containing th09.exe)"),
        Tr("追加リプレイの監視フォルダ", "Additional replay watch folders"),
        Tr("自分のリプレイフォルダ", "Your replay folders"));
}
