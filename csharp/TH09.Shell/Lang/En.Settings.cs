using System.Runtime.CompilerServices;

namespace TH09.Shell;

// 設定画面の英語（記録・被弾窓・履歴・統計・配信・目標のタブと、バックアップの確認）。
internal static partial class En
{
    [ModuleInitializer]
    internal static void AddSettings() => Add(
        // ---- 画面の言語 ----
        Tr("表示言語", "Display language"),
        Tr("自動（OS言語）", "Auto (OS language)"),
        Keep("日本語"),
        Tr("再起動すると反映されます", "Takes effect after a restart"),

        // ---- 下の帯・タブの見出し ----
        Tr("保存", "Save"),
        Tr("閉じる", "Close"),
        Tr("被弾窓", "Hit windows"),
        Tr("履歴", "History"),
        Tr("統計", "Stats"),
        Tr("配信", "Stream"),
        Tr("目標", "Targets"),
        Tr("はい", "Yes"),
        Tr("いいえ", "No"),

        // ---- 保存の結果・入力エラー ----
        Tr("保存しました。変更は次のタイミングで反映されます。\n・次回の起動時: 統計表示の区分と要約カード・内訳表の列\n・次に開始する監視・Replay保存監視・一括登録・走査から: ゲームフォルダと追加の置き場\n・次に開始する監視から: 被弾窓の設定",
           "Saved. The changes take effect as follows.\n- Next app start: stats sections, summary card / breakdown table columns\n"
           + "- Next monitoring, Replay save watching, bulk registration, or scan you start: game folder and additional locations\n"
           + "- Next monitoring you start: hit window settings"),
        Tr("保存を中止しました: {0}", "Not saved: {0}"),
        Tr("ゲームフォルダ・追加の置き場を保存できませんでした: {0}", "Could not save the game folder and additional locations: {0}"),
        Tr("次の行を削除できませんでした。設定ファイルを直接修正してください: {0}",
           "These lines could not be removed. Edit the settings file directly: {0}"),
        Tr("設定ファイルに記載のない{0}項目は、既定値で動作しています。",
           "{0} setting(s) not written in the settings file are running with their default values."),
        Tr("統計表示の区分を1つ以上選択してください（すべて非表示にすると区分のボタンがなくなります）。",
           "Select at least one section to show in Stats (hiding all of them removes the section buttons)."),
        Tr("配信パネルの背景色を選択してください。", "Select a background color for the stream panel."),
        Tr("{0}は1以上の数値で入力してください: {1}", "{0} must be a number of 1 or more: {1}"),
        Tr("{0}は数値で入力してください: {1}", "{0} must be a number: {1}"),
        Tr("{0}は{1}〜{2}の範囲で入力してください: {3}", "{0} must be between {1} and {2}: {3}"),
        Tr("（空欄）", "(empty)"),
        Tr("中断・リプレイ履歴の件数", "Aborted / replay history count"),
        Tr("完走履歴の件数", "Completed-run history count"),
        Tr("被弾窓の前", "Hit window before"),
        Tr("被弾窓の後", "Hit window after"),
        Tr("配信パネル幅", "Stream panel width"),
        Tr("配信パネル高さ", "Stream panel height"),
        Tr("配信パネルの文字サイズ", "Stream panel text size"),
        Tr("名前を入力してください（空欄・空白のみは追加できません）。",
           "Enter a name (an empty or whitespace-only name cannot be added)."),
        Tr("同じ名前が既に登録されています: {0}", "That name already exists: {0}"),

        // ---- 基本タブ・走査タブ ----
        Tr("リプレイ再生も記録", "Also record replay playback"),
        Tr("自動", "Auto"),
        Tr("監視を自動でオン・オフ（花映塚の自動検出）",
           "Turn monitoring on and off automatically (detects PoFV)"),
        Tr("監視のオン・オフに合わせてReplay保存監視も切り替え",
           "Turn Replay save watching on and off together with monitoring"),
        Tr("完成したバックアップを1つだけ残す（未完成のバックアップは削除）",
           "Keep only one complete backup (incomplete backups are deleted)"),
        Tr("バックアップ", "Backups"),
        Tr("削除", "Delete"),
        Tr("リロード", "Reload"),
        Tr("起動時に新しいリプレイを自動で登録", "Register new replays automatically at startup"),
        Tr("詳細ログ", "Keep detailed logs"),
        Tr("走査1本ごとの詳細な経過も記録します。",
           "Also keeps the fine-grained progress of each scanned replay (the log becomes larger)."),
        Tr("プレイヤー名（複数可。1つもない場合は「自分のリプレイ」を判定しません）",
           "Your names (multiple allowed; if there are none, your own replays are not detected)"),
        Tr("外す", "Remove"),
        Tr("登録済みのリプレイには、上段の「リロード」を押すと反映されます。",
           "For replays that are already registered, this takes effect after you press \"Reload\" in the top bar."),
        Tr("ユーザーデータ", "User data"),
        Tr("追加の置き場（複数可）", "Additional locations (multiple allowed)"),
        Tr("リプレイの登録では、この3つのフォルダをすべて対象にします。",
           "Replay registration looks through everything under these three (the game folder, user data, and additional locations)."),
        Tr("未検出です（監視で花映塚を検出すると自動で登録されます）。",
           "Not known yet (it is remembered automatically when monitoring finds PoFV)."),
        Tr("見つかりません（ゲームフォルダがProgram Filesの外にある場合、通常は作成されません）。",
           "None (normally it is not created if the game folder is outside Program Files)."),
        Tr("このフォルダにth09.exeが見つかりません（このまま保存することもできます）。",
           "th09.exe was not found in this folder (you can still save)."),
        Tr("除外中のリプレイはありません。", "There are no replays excluded from registration."),

        // ---- 自分の名前・フォルダ・除外（日本語はReplayOwnLabelsにある） ----
        Tr("登録した名前はそれぞれ個別に照合し、いずれか1つがリプレイの名前の一部に含まれていれば自分のリプレイと判定します（部分一致。ワイルドカードは使用できません）。「mako」と登録すると「mako@th」「mako_Win」とも一致します。短すぎる名前は他人の名前とも一致するため、名前の主要部分を登録してください。",
           "Each registered name is checked separately, and a replay counts as yours if any one of them is contained in the replay's player name "
           + "(partial match; no wildcards). "
           + "Registering \"mako\" also matches \"mako@th\" and \"mako_Win\". "
           + "A name that is too short also matches other people's names, so register the main part of your name."),
        Tr("大文字小文字の区別", "Match upper and lower case separately"),
        Tr("自分のフォルダ（複数可）", "Your folders (multiple allowed)"),
        Tr("このフォルダ内（サブフォルダを含む）のリプレイは、名前が一致しなくても自分のリプレイとして登録します。設定を解除した後に上段の「リロード」を押すと元に戻ります。",
           "Replays under these folders are registered as yours even if the name does not match. "
           + "If you remove a folder, press \"Reload\" in the top bar to undo it."),
        Tr("除外中のリプレイ（登録しません）", "Replays excluded from registration"),
        Tr("「外す」の変更は「保存」を押すと反映されます。", "\"Remove\" only takes effect after you press [Save]."),
        Tr("外すと次回の一括登録で再登録されます。走査の記録は復元されないため、再走査してください。",
           "Removing an entry registers the replay again at the next bulk registration. Scan records do not come back, so scan again."),
        Tr("この一覧は設定ファイル（EnmaCho.ini）にのみ保存されます。",
           "This list exists only in this settings file (EnmaCho.ini)."),
        Tr("{0}　（除外{1}）", "{0} (excluded {1})"),

        // ---- バックアップの一覧と確認 ----
        Tr("完成", "Complete"),
        Tr("未完成", "Incomplete"),
        Tr("{0} / ファイル{1}個", "{0} / {1} file(s)"),
        Tr("{0}　{1}　{2}", "{0}  {1}  {2}"),
        Tr("バックアップを削除します", "Delete backup"),
        Tr("バックアップはありません", "There are no backups"),
        Tr("削除すると復元できるバックアップがなくなります。", "Deleting it leaves no backup to restore from."),
        Tr("走査中のため削除できません", "Cannot delete while a scan is running"),
        Tr("別のプロセスが走査中のため削除できません", "Cannot delete: another process is running a scan"),
        Tr("作成中のバックアップがあるため削除できません。", "Cannot delete: a backup is being made."),
        Tr("バックアップの削除処理中のため実行できません。", "Not available while a backup is being deleted."),
        Tr("バックアップの保存先を読み込めませんでした: {0}", "Could not read the backup location: {0}"),
        Tr("合計{0}（{1}件）／ 保存先の空き{2}", "Total {0} ({1} items) / Free space at the location: {2}"),
        Tr("不明", "unknown"),
        Tr("{0}（{1}）を削除します", "Delete {0} ({1})"),
        Tr("削除していません: {0}", "Not deleted: {0}"),
        Tr("削除しています: {0}（{1}）", "Deleting: {0} ({1})"),
        Tr("削除しました: {0}（{1}）", "Deleted: {0} ({1})"),

        // ---- 被弾窓タブ ----
        Tr("被弾窓取得", "Capture hit windows"),
        Tr("クイックカードアタックも被弾窓起点", "Also use quick card attacks as hit window starting points"),
        Tr("被弾窓の前（tick）", "Hit window before (ticks)"),
        Tr("被弾窓の後（tick）", "Hit window after (ticks)"),
        Tr("被弾窓取得モード", "Modes to capture hit windows in"),
        // 統計の区分の名前。設定ファイルに保存する名前も兼ねるので日本語のまま持ち、画面に出すときに訳す。「Match（ローカル）」はEn.Scan.csにある
        Tr("Match（対CPU）", "Match (vs CPU)"),
        Tr("Match（Adonis）", "Match (Adonis)"),
        Tr("Match（HiganRTool）", "Match (HiganRTool)"),

        // ---- 履歴タブ ----
        Tr("中断・リプレイの履歴整理で残す件数", "Aborted / replay entries kept by history cleanup"),
        Tr("完走の履歴整理で残す件数", "Completed-run entries kept by history cleanup"),
        Tr("上限なし", "No limit"),

        // ---- 統計タブ ----
        Tr("統計表示の区分", "Sections shown in Stats"),
        Tr("プレイタブの表示項目", "Items shown in the Play tab"),
        Tr("要約カード・内訳表の列（並び・表示・区切り）", "Summary cards and breakdown table columns (order, visibility, dividers)"),
        Tr("上へ ▲", "Up ▲"),
        Tr("下へ ▼", "Down ▼"),
        Tr("区切り追加", "Add divider"),
        Tr("区切り削除", "Remove divider"),
        Tr("ページ初期化", "Reset this page to default"),
        Tr("選択区切り名", "Name of the selected divider"),
        Tr("区切り", "Divider"),
        Tr("区切り {0}", "Divider {0}"),
        Tr("（名前なし）", "(no name)"),
        Tr("区切り（線だけ）", "Divider (line only)"),
        Tr("小見出しをまたぐ移動はできません。各段の内訳表の一番上の区切りは移動・削除できません（名前のみ変更できます）。要約カードの区切りは線だけで、名前は付きません。行の名前の列（自キャラ・面など）は常に左端に固定されるため、この一覧には含まれません。",
           "Rows cannot be moved across subheadings. "
           + "The top divider of each tier's breakdown table cannot be moved or removed (you can only rename it). "
           + "Dividers in the summary cards are lines only and have no name. "
           + "The row-name columns (your character, stage, and so on) are not in this list; they always appear at the left edge."),

        // ---- 配信タブ ----
        Tr("配信パネルの表示項目", "Items shown in the stream panel"),
        Tr("ウィンドウサイズ・背景色・文字サイズ・常に手前・枠なしは、配信パネルを右クリックしても変更できます。後から保存したほうが有効になります。",
           "The window size, background color, text size, always on top, and borderless can be changed here or by right-clicking the stream panel window. Whichever you save last is kept."),
        Tr("ウィンドウ幅（px）", "Window width (px)"),
        Tr("ウィンドウ高さ（px）", "Window height (px)"),
        Tr("文字サイズ（倍率）", "Text size (scale)"),
        Tr("背景色", "Background color"),
        Tr("常に手前（排他フルスクリーンと併用しないでください）", "Always on top (do not use with exclusive fullscreen)"),
        Tr("枠なし表示（ドラッグで移動）", "Borderless (drag to move)"),
        Tr("黒", "Black"),
        Tr("濃紺", "Dark navy"),
        Tr("緑（クロマキー）", "Green (chroma key)"),
        Tr("マゼンタ（クロマキー）", "Magenta (chroma key)"),

        // ---- 目標タブ ----
        Tr("モード", "Mode"),
        Tr("難易度", "Difficulty"),
        Tr("自キャラ", "Your character"),
        Tr("面", "Stage"),
        Tr("クリアボーナス", "Stage clear bonus", ctx: "stage"),
        Tr("この面消去", "Clear this stage"),
        Tr("ラウンド", "Round"),
        Tr("面終了時", "Stage end"),
        Tr("マッチ全体", "Whole match"),
        Tr("秒", "seconds"),
        Tr("スコア", "score"),
        Tr("配信パネル ", "Stream panel "),
        Tr("見たまま ", "As shown "),
        Tr("{0}（単位: {1}）", "{0} (unit: {1})"),
        Tr("{0}の{1}", "{0} {1}"),
        Tr("{0}のクリアボーナス", "{0} clear bonus"),
        Tr("{0}には0以上のスコアを入力してください: {1}", "{0}: enter a score of 0 or more: {1}"),
        Tr("{0}には0以上の秒数を入力してください: {1}", "{0}: enter a number of seconds of 0 or more: {1}"),
        Tr("Target・WRには「クリアボーナスを除いた値」を入力します。クリアボーナスを入力すると、その行の下に「見たまま（除いた値 ＋ CB）」が表示されます。空欄は未入力として扱います（配信パネル・プレイタブでは「—」）。",
           "Enter the raw value for Target / WR, without the clear bonus. "
           + "If you enter the stage clear bonus, \"As shown (raw value + CB)\" appears under each row. "
           + "A blank field means not entered (shown as \"—\" in the stream panel and Play tab)."),
        Tr("Target・WRは秒で入力します（配信パネル・プレイタブでは 分:秒 で表示されます）。空欄は未入力として扱います（配信パネル・プレイタブでは「—」）。",
           "Enter Target / WR in seconds (they appear as minutes:seconds in the stream panel and Play tab). "
           + "A blank field means not entered (shown as \"—\" in the stream panel and Play tab)."));
}
