using System.Runtime.CompilerServices;

namespace TH09.Shell;

// リプレイの詳細の英語（ラウンド表・面の見出し・ファイルの場所の表・被弾窓と推移の注意書き）。
// リプレイタブでも使う文はEn.Replay.csにある。
internal static partial class En
{
    [ModuleInitializer]
    internal static void AddReplayDetail() => Add(
        // ---- 画面の骨組み ----
        Tr("← 戻る", "← Back"),
        Tr("リプレイ詳細 — {0}", "Replay details — {0}"),
        Tr("概要", "Overview"),
        Tr("数値推移", "Value trend"),
        Tr("ファイル場所", "File locations"),
        Tr("{0}ラウンド", "{0} round(s)"),
        Tr("カード / ボス / リバサの回数は{0}ラウンド中{1}ラウンド分",
           "Card / Boss / Reversal counts are available for {1} of {0} rounds"),

        // ---- ラウンド表の列（ReplayDetailColumnsが日本語のまま持ち、画面に出すときに訳す） ----
        // 列の幅は日本語の画面と同じなので、英語も幅に収まる長さにする
        Tr("相手", "Opp."),
        Tr("ステージ", "Field"),
        Tr("戦闘曲", "Battle BGM"),
        Tr("終了スコア", "End score"),
        Tr("終了スコア（CB除く）", "End score (excl. CB)"),
        Tr("区間スコア", "Seg. score"),
        Tr("うちCB", "of which CB"),
        Tr("区間（CB除く）", "Seg. (excl. CB)"),
        Tr("残ライフ", "Life left"),
        Tr("カード", "Card"),
        Tr("ボス", "Boss"),
        Tr("リバサ", "Rev."),
        Tr("クイック（カード-ボス）", "Quick (card-boss)"),
        Tr("勝ち", "Win"),

        // ---- ファイルの場所の表 ----
        Tr("Replayパス", "Replay path"),
        Tr("保存元", "Source"),
        Tr("現在", "Current"),
        Tr("信頼度", "Confidence"),
        Tr("デコード", "Decode"),
        Tr("有", "Yes"),
        Tr("旧", "Old"),

        // ---- 被弾窓の選択肢 ----
        Tr("{0}本目", "Window {0}"),
        Tr("（{0}P）", " ({0}P)"),
        Tr("（{0}P・詰みクイック）", " ({0}P, quick only)"),

        // ---- ラウンド表を出せない理由 ----
        Tr("表示するリプレイが選択されていません。", "It has not been decided which replay to show."),
        Tr("このリプレイに紐付いた記録（session {0}）は更新時刻からの推測で紐付けたもので、キャラまたは難易度が一致しません（別の対戦の記録である可能性が高いです）。そのマッチの値（ラウンド表・時間）は表示していません。",
           "The link attached to this replay (session {0}) was guessed from the file modification time, and its character or difficulty does not match "
           + "(it is probably a record of a different match). "
           + "The match-side values (round table, time) are not shown."),
        Tr("該当する記録が本体DBに見つかりません（{0} / {1}）。", "That record is not in the main DB ({0} / {1})."),
        Tr("replayなし", "no replay"),
        Tr("sessionなし", "no session"),
        Tr("未走査のため、ラウンド表はHiganRToolの印（リプレイの末尾）をもとに表示しています。ステージ・戦闘曲・クイックは印に含まれないため — と表示します。",
           "This replay has not been scanned, so the round table comes from the HiganRTool marks (at the end of the replay). "
           + "Field, battle BGM, and quick are — because the marks do not have them."),
        Tr("このリプレイに紐付いたマッチがないため、ラウンド表を表示できません。",
           "No match is linked to this replay, so the round table cannot be shown."),
        Tr("このマッチにはラウンドの記録がありません。", "This match has no round records."),

        // ---- 被弾窓と推移の面の注意書き ----
        Tr("この被弾窓を開けませんでした: {0}", "Could not open this hit window: {0}"),
        Tr("対応するマッチの記録がないため、数値推移を表示できません（リプレイのみの記録です）。",
           "The trend cannot be shown because the match is unknown (replay-only record)."),
        Tr("対応するマッチの記録がないため、被弾窓を表示できません（リプレイのみの記録です）。",
           "Hit windows cannot be shown because the match is unknown (replay-only record)."),
        Tr("Layer 0が見つかりません。",
           "Layer 0 was not found."),
        Tr("「概要」でラウンドの行を押すと、そのラウンドの被弾窓が表示されます。",
           "Press a round row in the Overview to see that round's hit windows."),
        Tr("新規走査中は開けません。走査の終了後に開いてください。",
           "Hit windows can't be opened during a new scan. You can open them after the scan finishes."),
        Tr("Layer 0を読み込めませんでした: {0}", "Could not read Layer 0: {0}"),
        Tr("Layer 0にこのマッチのtickがありません（session {0}）。",
           "Layer 0 has no ticks for this match (session {0})."),
        Tr("このラウンド（{0}）に対応する記録がLayer 0にありません（Layer 0のラウンドは{1}本）。",
           "Nothing in Layer 0 matches this round ({0}) (Layer 0 has {1} round(s))."),
        Tr("このラウンド（{0}）に被弾窓はありません。", "This round ({0}) has no hit windows."),
        Tr("面番号で特定できなかったため、ラウンドの並び順で対応づけました。",
           "Rounds could not be matched by stage number, so they were matched by their order."));
}
