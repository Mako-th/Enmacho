using System.Runtime.CompilerServices;

namespace TH09.Shell;

// 統計の列・群・カードの名前と定義の英語。
// 日本語はData/StatsLeafRow.csとData/StatsLeafQuery.csの表にある。統計の画面ではStatsText.WordとTip、設定画面ではSettingColumnEntry.Displayで訳す。
// 「最高」＋「スコア」のように組み合わせて作る名前は組み合わせた形で登録する。必要な名前の一覧は--dump-stats-textが出すkeyの行で分かる。
// 内訳表は面まで絞り込むと15列になる。下段の見出しは幅が決まっているので英語も日本語と同じ幅に収める。
internal static partial class En
{
    [ModuleInitializer]
    internal static void AddStatsColumns() => Add(
        // ---- 区分の段の名前 ----
        Tr("モード / 難易度", "Mode / Difficulty"),
        Tr("相手プレイヤー", "Opponent player"),

        // ---- 葉の列・内訳表の左の列 ----
        Tr("面のラウンド別", "Rounds in stage"),
        Tr("マッチのラウンド別", "Rounds in match"),
        Tr("SP由来スコア", "SP score"),
        Tr("自サイドの根拠", "Side basis"),
        Tr("プレイ", "Plays"),
        Tr("マッチ", "Matches"),
        Tr("勝", "Win"),
        Tr("負", "Loss"),
        Tr("勝率", "Win rate"),
        Tr("ラウンド勝率", "Round win rate"),
        Tr("うちクリアボーナス", "Clear bonus"),

        // ---- 群の名前（内訳表の上段） ----
        Tr("総合", "Overall"),
        Tr("最高", "Max"),
        Tr("平均", "Avg"),
        Tr("最低", "Min"),
        Tr("対戦", "Match"),
        Tr("区間", "Segment"),
        Tr("面 / 区間", "Stage / Segment"),

        // ---- 時間の列（下段） ----
        Tr("通し最長時間", "Longest play"),
        Tr("通し平均時間", "Avg play"),
        Tr("通し最短時間", "Shortest play"),
        Tr("ラウンド最長時間", "Longest round"),
        Tr("ラウンド平均時間", "Avg round"),
        Tr("ラウンド最短時間", "Shortest round"),
        Tr("マッチ最長時間", "Longest match"),
        Tr("マッチ平均時間", "Avg match"),
        Tr("マッチ最短時間", "Shortest match"),

        // ---- 組み合わせて作る列の名前（設定ファイルに保存する名前。2段目を伸ばした見出しにも出る） ----
        Tr("最高残機", "Max lives"),
        Tr("平均残機", "Avg lives"),
        Tr("最低残機", "Min lives"),
        Tr("最高スコア", "Max score"),
        Tr("平均スコア", "Avg score"),
        Tr("最低スコア", "Min score"),
        Tr("最高残ライフ", "Max life left"),
        Tr("平均残ライフ", "Avg life left"),
        Tr("最低残ライフ", "Min life left"),
        Tr("終了スコア 最高", "Max end score"),
        Tr("終了スコア 平均", "Avg end score"),
        Tr("終了スコア 最低", "Min end score"),
        Tr("区間スコア 最高", "Max segment score"),
        Tr("区間スコア 平均", "Avg segment score"),
        Tr("区間スコア 最低", "Min segment score"),
        Tr("うちクリアボーナス 最高", "Max clear bonus"),
        Tr("うちクリアボーナス 平均", "Avg clear bonus"),
        Tr("うちクリアボーナス 最低", "Min clear bonus"),
        Tr("終了スコア（CB除く） 最高", "Max end score (excl. CB)"),
        Tr("終了スコア（CB除く） 平均", "Avg end score (excl. CB)"),
        Tr("終了スコア（CB除く） 最低", "Min end score (excl. CB)"),
        Tr("区間（CB除く） 最高", "Max segment (excl. CB)"),
        Tr("区間（CB除く） 平均", "Avg segment (excl. CB)"),
        Tr("区間（CB除く） 最低", "Min segment (excl. CB)"),

        // ---- 設定の一覧の小見出し（段 × 種類） ----
        Tr("プレイ要約カード", "Play summary cards"),
        Tr("プレイ内訳表の列", "Play breakdown table columns"),
        Tr("面要約カード", "Stage summary cards"),
        Tr("面内訳表の列", "Stage breakdown table columns"),
        Tr("対戦要約カード", "Match summary cards"),
        Tr("対戦内訳表の列", "Match breakdown table columns"),

        // ---- 要約カードの見出し ----
        Tr("プレイ回数", "Plays"),
        Tr("最高最終スコア", "Max final score"),
        Tr("最長プレイ時間", "Longest play time"),
        Tr("平均最終スコア", "Avg final score"),
        Tr("平均プレイ時間", "Avg play time"),
        Tr("最低最終スコア", "Min final score"),
        Tr("最短プレイ時間", "Shortest play time"),
        Tr("SP由来スコア（1プレイ平均）", "SP score (avg per play)"),
        Tr("ラウンド記録n", "Rounds recorded"),
        Tr("終了スコア最高（＝その地点での自己ベスト）", "Max end score (= personal best at this point)"),
        Tr("終了スコア平均", "Avg end score"),
        Tr("終了スコア最低", "Min end score"),
        Tr("ラウンド最長時間", "Longest round time", ctx: "stage-card"),
        Tr("ラウンド平均時間", "Avg round time", ctx: "stage-card"),
        Tr("ラウンド最短時間", "Shortest round time", ctx: "stage-card"),
        Tr("区間スコア合計", "Total segment score"),
        Tr("うちクリアボーナス合計", "Total clear bonus"),
        Tr("対戦回数", "Matches played"),
        Tr("勝 / 負", "Win / Loss"),
        Tr("勝率（マッチ）", "Win rate (matches)"),
        Tr("勝率（ラウンド）", "Win rate (rounds)"),
        Tr("平均マッチ時間", "Avg match time"),
        Tr("SP由来スコア（1対戦平均）", "SP score (avg per match)"),
        Tr("自サイドボス時間（平均）", "Avg time with a boss on own side"),
        Tr("うち仮確定（自サイド未確定）", "Provisional (your side not confirmed)"),

        // ---- 列の定義（吹き出し） ----
        Tr("終了スコア＝そのラウンドを終えた時点の通しスコア",
           "End score = the cumulative score at the end of the round"),
        Tr("終了スコア − そのラウンドのクリアボーナス（ボーナスのないラウンドは終了スコアと同じ。それまでの面のボーナスの累計は含んだまま）",
           "End score − this round's clear bonus "
           + "(a round without a bonus is just the end score; bonuses from earlier stages are not subtracted)"),
        Tr("区間スコア＝そのラウンドの終了スコア − そのラウンド開始時のスコア（面の全ラウンドの合計が面の増分）",
           "Segment score = end score of the round − score at the start of the round "
           + "(adding up every round of a stage gives the stage's gain)"),
        Tr("面をクリアしたラウンド（最後のラウンド）にのみ記録",
           "Appears only on the round that cleared the stage (the last round)"),
        Tr("区間スコア − クリアボーナス（ボーナスのないラウンドは区間スコアと同じ）",
           "Segment score − clear bonus (a round without a bonus is just the segment score)"),
        Tr("面の全ラウンドの時間をラウンド順に並べたもの。太字がこの行のラウンド",
           "Times of every round of the stage in round order. Bold is this row's round"),
        Tr("マッチの全ラウンドの時間の合計", "Total time of all rounds in the match"),
        Tr("マッチの全ラウンドの時間をラウンド順に並べたもの", "Times of every round of the match in round order"),
        Tr("最後の面の終了時の残機", "Lives left when the last stage ended"),
        Tr("＝その地点での自己ベスト", "= personal best at this point"),
        Tr("自己ベストと同じ下限{0}f", "Same lower bound as personal bests: {0}f"),
        Tr("ラウンドが終わった時点の自分の残ライフ（0〜10）。残機とは別",
           "Your life left when the round ended (0–10). Not the same as lives."),
        Tr("ラウンド1本ずつの時間（マッチ全体の合計とは別）", "Time of each round (separate from the match total)"),
        Tr("そのマッチの全ラウンドの時間の合計", "Total time of all rounds in that match"));
}
