using System.Runtime.CompilerServices;

namespace TH09.Shell;

// 数値の推移の画面の英語（操作の列・チェックリスト・基準線の文字・グラフ外のラベル・帯とイベントの名前・注意書き）。
// 系列の名前・束の見出し・ラベルの見出しはTrendTablesが日本語のまま持ち、画面に出すときに訳す。
// 帯とイベントの名前はTH09.Analysisが「1Pサイドのボス」のような日本語で返す。サイドの数字を {0} に置き換えた形で登録する（TrendTables.SideText）。
// 設定画面・被弾窓・リプレイの詳細と同じ日本語は、その画面のファイルにある。
// キャラ名・ステージ名・曲名は訳さない。表に入れず、L.Tにも渡さない。
internal static partial class En
{
    [ModuleInitializer]
    internal static void AddTimeline() => Add(
        // ---- 操作の列とチェックリスト ----
        Tr("重ねる", "Overlay"),
        Tr("積む", "Stack"),
        Tr("単体", "Single"),
        Tr("色＝プレイヤー", "Color = player"),
        Tr("色＝ステータス", "Color = status"),
        Tr("すべて表示", "All on"),
        Tr("すべて非表示", "All off"),
        Tr("全", "All"),
        Tr("無", "None"),
        Tr("マーカー", "Markers"),
        Tr("座布団（帯）", "Bands"),
        Tr("実線＝1P、破線＝2P", "Solid = 1P, dashed = 2P"),

        // ---- チェックリストの束（TrendTables.SeriesGroups） ----
        Tr("基本", "Basic"),
        Tr("自サイドの敵", "Own side"),
        Tr("Ex / カード", "Ex / Card"),
        Tr("タイマー", "Timers"),
        Tr("共通", "Common"),

        // ---- 系列の名前（TrendTables.SeriesJa） ----
        Tr("コンボ", "Combo"),
        Tr("溜め量", "Charge"),
        Tr("その他攻撃の弾数", "Other attack bullets"),
        Tr("内部ランク", "Internal rank"),
        Tr("リリーカウンタ", "Lily counter"),
        Tr("自サイドの妖精", "Fairies on own side"),
        Tr("自サイドのボス扱い数", "Boss-class on own side"),
        Tr("自サイドの幽霊", "Ghosts on own side"),
        Tr("ボスHP", "Boss HP"),
        Tr("Ex発生中", "Ex active"),
        Tr("Ex発動", "Ex triggered"),
        Tr("コンボゲージ", "Combo gauge"),
        Tr("ノーヒット継続時間", "No-hit streak"),
        Tr("カードLv", "Card Lv"),
        Tr("ボスカードLv", "Boss card Lv"),
        Tr("自サイドの内訳（パック）", "Own-side breakdown (packed)"),
        Tr("CPU回避モード", "CPU dodge mode"),
        Tr("CPUクイックTimer", "CPU quick timer"),
        Tr("CPU棒立ちTimer", "CPU standing timer"),
        Tr("CPU溜め指示", "CPU charge instruction"),
        Tr("被弾ダメージ段位", "Hit damage tier"),
        Tr("自機状態", "Player state"),
        Tr("自サイドのC2", "C2 on own side"),
        Tr("自サイドのC3", "C3 on own side"),
        Tr("自サイドのボス", "Bosses on own side"),

        // ---- グラフの軸に出す基準線の名前（TrendTables.Domain） ----
        Tr("1本", "1 bar"),
        Tr("クイック可", "Quick OK"),
        Tr("3本", "3 bars"),
        Tr("10万", "100k"),
        Tr("30万", "300k"),
        Tr("50万", "500k"),
        Tr("カンスト＝開花", "Cap = bloom"),
        Tr("リリー出現", "Lily appears"),

        // ---- グラフ外のラベル（TrendTables.LabelGroupsとLabelText） ----
        Tr("試合", "Match"),
        Tr("ランク", "Rank"),
        Tr("最大", "Max"),
        Tr("カード / ボス / リバサ", "Card / Boss / Rev."),
        Tr("クリアボーナス", "Clear bonus"),
        Tr("対戦時間", "Battle time"),
        Tr("初期ランク", "Initial rank"),
        Tr("{0}操作", "{0} control"),
        Tr("人間", "Human"),
        Tr("ポーズ", "Pause"),
        Tr("使用", "Used"),
        Tr("勝者", "Winner"),
        Tr("{0}取得R", "{0} rounds won"),
        Tr("ランク上昇間隔", "Rank-up interval"),
        Tr("ランク上限", "Rank cap"),
        Tr("ボーナス {0}", "Bonus {0}"),
        Tr("{0}残機", "{0} lives"),
        Tr("残機ボーナス", "Lives bonus"),
        // 1P・2Pの表の見出しと、通算に添える文字
        Tr("操作", "Control"),
        Tr("取得R", "Rounds won"),
        Tr("通算{0}", "{0} total"),
        Tr("最大コンボ", "Max combo"),
        Tr("ボスアタック", "Boss attack"),
        Tr("リバーサル", "Reversal"),
        Tr("{0}回（通算{1}）", "{0}x ({1} total)"),

        // ---- 母数の行（Layer 0にtickがないときと読めないときの文はEn.ReplayDetail.csにある） ----
        Tr("{0}ラウンド中{1}本目 ／ 系列{2}本のうち{3}本を表示 ／ {4}tick",
           "Round {1} of {0} / Showing {3} of {2} series / {4} ticks"),

        // ---- 帯とイベントの名前（サイドの数字を {0} にした形） ----
        // 組の見出しと短い名前はグラフの左の余白に描く。長いと余白が広がってグラフが狭くなるので短くする
        Tr("{0}Pサイド", "{0}P side"),
        Tr("CPU状態", "CPU"),
        Tr("{0}Pサイドのボス", "{0}P boss"),
        Tr("{0}PサイドのC2", "{0}P C2"),
        Tr("{0}PサイドのC3", "{0}P C3"),
        Tr("{0}P CPU状態", "{0}P CPU"),
        Tr("{0}P無敵", "{0}P inv."),
        Tr("{0}P被弾", "{0}P hit"),
        Tr("{0}P カードアタック", "{0}P Card attack"),
        Tr("{0}P ボスアタック", "{0}P Boss attack"),
        Tr("{0}P リバーサル", "{0}P Reversal"),
        Tr("{0}P Ex 発動", "{0}P Ex trigger"));
}
