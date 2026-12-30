using System.Runtime.CompilerServices;

namespace TH09.Shell;

// 統計の画面の英語（帯・状態の通知・注と定義・全組み合わせ表・キャラ別記録・内訳の行と葉の文）。
// 列・群・カードの名前と定義はEn.StatsColumns.csにある。Data/Stats*.csの表が日本語のまま持ち、画面に出すときにStatsText.WordとTipで訳す。
// 日本語のまま持つのは、設定ファイルに保存する名前と検査で突き合わせる名前を兼ねるため。
// 設定画面やリプレイの詳細と同じ日本語は、その画面のファイルにある。
// キャラ名・ステージ名・プレイヤー名・利用者が付けた区切りの名前は訳さない。表に入れず、L.Tにも渡さない。
internal static partial class En
{
    [ModuleInitializer]
    internal static void AddStats() => Add(
        // ---- 区分の下の帯・状態の通知 ----
        Tr("絞り込み", "Filters"),
        Tr("相手キャラ", "Opponent character"),
        // 個別の一覧の列の見出しと絞り込みの行の先頭は幅が決まっているので短い英語を使う。幅に余裕のある所の「自キャラ」はEn.Settings.csにある
        Tr("自キャラ", "Your char.", ctx: "short"),
        Tr("相手キャラ", "Opp. char.", ctx: "short"),
        Tr("（自分のサイドを特定できず除外した{0}マッチを含みません）",
           "(excludes {0} matches left out because your side could not be determined)"),
        Tr("{0}ラウンド中{1}ラウンド", "{1} of {0} rounds"),
        Tr("絞り込み条件に該当する記録がありません（この区分には{0}ラウンドあります）。",
           "No records match the filters (this section has {0} rounds)."),
        Tr("相手キャラで絞り込むと、該当する面のない行は内訳表に表示されないため、内訳表のプレイ数の合計がカードのプレイ回数より少なくなる場合があります。",
           "When you filter by opponent character, rows with no matching stage are not shown in the breakdown table, so the plays listed there can add up to less than the play count on the card."),
        Tr("この区分にはまだ記録がありません。", "This section has no records yet."),
        Tr("絞り込み条件に該当する記録がありません（この区分には{0}件あります）。",
           "No records match the filters (this section has {0})."),
        Tr("（Storyでは「面の相手」）", "(In Story: the stage's opponent)"),
        Tr("本体DBの場所が未設定です。設定を確認してください。", "The location of the main DB is not set. Check the settings."),
        Tr("本体DBが見つかりません: {0}（設定を確認してください）", "Main DB not found: {0} (check the settings)"),
        Tr("（未設定）", "(not set)"),
        Tr("DB: {0}　読み込み: {1}", "DB: {0}  Loaded: {1}"),
        Tr("読み込み {0}", "Loaded {0}"),

        // ---- パンくず・操作の行 ----
        Tr("戻る（Alt+←）", "Go back to the previous location (Alt+←)"),
        Tr("進む（Alt+→）", "Go forward to the next location (Alt+→)"),
        Tr("マウスの戻る / 進むで1段ずつ移動できます（Backspaceでも戻れます）。",
           "Mouse back / forward moves one level at a time (Backspace also goes back)."),
        Tr("全組み合わせ表", "All combinations"),
        Tr("キャラ別記録", "Per-character records"),
        Tr("他人リプレイも含める", "Include other people's replays"),

        // ---- 要約カードの注 ----
        Tr("勝敗不明{0}", "{0} undecided"),
        Tr("未集計{0}", "{0} not tallied"),
        Tr("1Pと仮定", "counted as 1P"),
        Tr("プレイ{0}", "plays: {0}"),
        Tr("≥{0}fのみ", "only ≥{0}f"),

        // ---- 内訳・葉の文 ----
        Tr("（不明）", "(unknown)"),
        Tr("（難易度不明）", "(unknown difficulty)"),
        Tr("（モード不明）", "(unknown mode)"),
        // 見出しの「面」（Stage）の下に並ぶ値。「Stage Stage 1」と重ならないよう英語は数だけにする
        Tr("{0}面", "{0}"),
        Tr("進行中", "In progress"),
        Tr("印（HiganRTool）", "Mark (HiganRTool)"),
        Tr("仮（1Pとみなしています）", "Provisional (as 1P)"),
        Tr("確定", "Confirmed"),
        Tr("{0}・時間（{1}別）", "{0} and time (by {1})"),
        Tr("その面で稼いだスコア＝{0}（{1}別）", "Score gained in the stage = {0} (by {1})"),
        Tr(" ／ ", " / "),

        // ---- この画面の数字について ----
        Tr("数字の説明", "About the numbers on this screen"),
        Tr("定義・根拠", "Definitions and basis"),
        Tr("マッチ{0}本 / Adonis対戦{1} ・ HiganRTool対戦{2}{3} ・ Story/Extra {4} ・ 対CPU {5} ・ ローカル対人{6}",
           "Matches: {0} / Adonis {1} · HiganRTool {2}{3} · Story/Extra {4} · vs CPU {5} · Local {6}"),
        Tr("（うち印から{0}）", " (from marks: {0})"),
        Tr("自分のサイドを特定できず集計から除外した記録{0}件",
           "Records left out because your side could not be determined: {0}"),
        Tr("（内訳: {0}）", " (breakdown: {0})"),
        Tr(" ／ 名前で自分のサイドを判定した{0}件・そのうち記録済みの自分のサイドと不一致{1}件",
           " / Side decided by name: {0} (of which disagree with the recorded side: {1})"),
        Tr(" ／ 自分のものだがサイドを特定できず除外した{0}件（上の除外した記録の内数）",
           " / Yours but side unknown, left out: {0} (included in the left-out records above)"),
        Tr("自分の名前: {0}", "Your name: {0}"),
        Tr("  ＝ {0}", "  = {0}"),
        Tr("（名前の記録なし）", " (no name recorded)"),
        Tr("  相手のサイドにもある表記は判定に使用していません: {0}",
           "  Spellings that also appear on the opponent's side were not used: {0}"),
        Tr("自分のサイドを特定できないマッチは集計から除外しています。",
           "Matches where your side cannot be determined are left out of the totals."),
        Tr("「仮」と付いた記録は、自分のサイドを特定できないネット対戦の実プレイです。1Pとして集計しています。",
           "Records marked \"provisional\" are live net matches where your side could not be confirmed. They are counted as 1P."),
        Tr("表の真上の帯には、絞り込みで1つに決まる値のみを表示します。",
           "The strip right above the table shows only the values that the filters narrow down to one."),
        Tr("戻る / 進むの対象は階層（区分とパス）の移動のみです（キャラのチェックなどの表示設定は戻りません）。",
           "Back / forward only covers moves between levels (section and path). Display settings such as the character checkboxes are not undone."),
        Tr("プレイの最終スコアは、各面の終了スコアの最大値です（面ごとのスコアの合計とは異なります）。",
           "A play's final score is the largest end score among its stages (not the sum of the stage scores)."),
        Tr("面の内訳では表を2枚に分けています。上は終了スコアと時間、下は区間スコア（その面で稼いだスコア）で、どちらもラウンドごとの値です。最短時間にのみ、自己ベストと同じ下限{0}fを適用しています。",
           "Once you drill down to a stage, the table is split in two. The upper one shows end score and time, "
           + "the lower one segment score (the score gained in that stage); both are per-round values. "
           + "Only the shortest time has the same lower bound as personal bests ({0}f)."),
        Tr("クリアボーナスは、面をクリアしたラウンド（最後のラウンド）の行にのみ記録されるため、この列のnは他の列より小さくなります。「（CB除く）」の列は、その表の主な列からそのラウンドのクリアボーナスのみを引いた値です。",
           "The clear bonus appears only on the row of the round that cleared the stage (the last round), "
           + "so n in this column is smaller than in the other columns. "
           + "The \"(excl. CB)\" columns are the table's main column minus only that round's clear bonus."),
        Tr("残機は、{0}です（Matchの表には残機の列を表示しません）。",
           "Lives: {0} (the Match tables have no lives column)."),
        Tr("ローカル対人では相手プレイヤーの名前が記録されないため、相手プレイヤーの段は「（名前なし）」1つになります。",
           "Local versus matches do not record the opponent's name, "
           + "so the opponent player level is a single \"(no name)\" row."),
        Tr("「自サイドボス時間」は、自サイドにボスが出現していた時間です（相手にボスを送った時間ではありません）。",
           "\"Time with a boss on own side\" is how long a boss was present on your own side (not the time you sent a boss to the opponent)."),
        Tr("ラウンドごとの時間の列では、時間の記録がないラウンドを「—」と表示します（0とは表示しません）。中断・進行中のラウンドには（中断）（進行中）と付けます。",
           "The per-round time columns show \"—\" for rounds with no time recorded (never 0). "
           + "Aborted and in-progress rounds are marked (Aborted) and (In progress)."),
        Tr("「最高最終スコア」「終了スコア最高」「ラウンド最長時間」の3つのカードには出典（実プレイ #… または 走査 #…）を表示しています。未走査のリプレイにそのカードより大きい記録がある場合のみ、「未走査リプレイ #… に …」を追記します（最終スコアは下限のため≥が付きます）。",
           "The three cards \"Max final score\", \"Max end score\" and \"Longest round\" show their source (live play #… or scan #…). "
           + "Only when a replay that has not been scanned yet has a larger record than the card, "
           + "\"Unscanned replay #… : …\" follows (the final score is a lower bound, so ≥ is added)."),

        // ---- 出典 ----
        Tr("実プレイ #{0}", "Live play #{0}"),
        Tr("走査 #{0}", "Scan #{0}"),
        Tr("（Replay #{0}）", " (Replay #{0})"),
        Tr("リプレイ #{0}", "Replay #{0}"),
        Tr("リプレイ #{0}（最終面到達・以上）", "Replay #{0} (final stage reached, or more)"),
        Tr("未走査{0}に{1}{2}", "Unscanned {0}: {1}{2}"),
        Tr("出典 {0}", "Source {0}"),

        // ---- 全組み合わせ表 ----
        Tr("全組み合わせ（縦＝自キャラ / 横＝相手キャラ、マスは「勝 / n」）",
           "All combinations (rows = your character / columns = opponent character, cells show \"wins / n\")"),
        Tr("相手キャラ {0}", "Opponent character {0}"),
        Tr("自キャラ {0}", "Your character {0}"),
        Tr("{0}（未対戦）", "{0} (not played yet)"),
        Tr("{0}  {1}勝{2}敗 / n={3}  勝率{4}", "{0}  {1}W {2}L / n={3}  Win rate {4}"),
        Tr("—＝未対戦", "— = not played yet"),
        Tr("色＝一度でも勝利した組み合わせ、枠＝対戦したが勝利のない組み合わせ",
           "Color = pairs you have won at least once, outline = pairs played without a win"),
        Tr("色＝勝率（青が濃いほど勝ち越し / 橙が濃いほど負け越し / 50%付近は無色）",
           "Color = win rate (bluer = more wins than losses / more orange = more losses than wins / near 50% has no color)"),
        Tr("勝敗の付いた対戦がないマスは無色", "Cells with no decided match have no color"),
        Tr("行の見出し＝自キャラ、列の見出し＝相手キャラ、マス＝両方で絞り込みます。",
           "Click to filter (row header = your character, column header = opponent character, cell = both)."),
        Tr("キャラ不明の{0}件は、どのマスにも含まれていません。",
           "{0} rows with an unknown character are not in any cell"),

        // ---- キャラ別記録 ----
        Tr("Story / Extraのキャラ別記録（モード × 自キャラ）",
           "Story / Extra per-character records (mode × your character)"),
        Tr("回数", "Count"),
        Tr("最低ミス", "Min misses"),
        Tr("到達面", "Top stage"),
        Tr("最低ミスと最高残機は、9面まで到達したプレイのみで比較しています。—は9面到達がないことを表します。",
           "Min misses and max lives are compared only over plays that reached stage 9. — means no play reached stage 9."),
        Tr("難易度別には分けていません（モード × 自キャラで集計）。",
           "Not split by difficulty (totals are by mode × your character)."),
        Tr("集計したプレイ{0}本（1面以上終了したStory / Extraのプレイ{1}本のうち）。",
           "Plays counted: {0} (out of {1} Story / Extra plays with at least 1 stage closed)."),
        Tr("自分のサイドを特定できず除外した{0}マッチを含みません。",
           "Excludes {0} matches left out because your side could not be determined."),

        // ---- 相手の名前をまとめるメニューとウィンドウ ----
        Tr("ほかの名前とまとめる…", "Merge with other names…"),
        Tr("まとめ方を変える…", "Change merged names…"),
        Tr("まとめを解除", "Unmerge"),
        Tr("ほかの名前とまとめる", "Merge with other names"),
        Tr("まとめ方を変える", "Change merged names"),
        Tr("表示する名前", "Display name"),
        Tr("まとめる相手の名前", "Opponent names to merge"),
        Tr("名前で絞り込み", "Filter by name"),
        Tr("並び順", "Sort order"),
        Tr("似た名前を優先", "Similar names first"),
        Tr("名前（昇順）", "Name (A to Z)"),
        Tr("名前（降順）", "Name (Z to A)"),
        Tr("件数（多い順）", "Matches (most first)"),
        Tr("件数（少ない順）", "Matches (fewest first)"),
        Tr("似た名前", "Similar name"),
        Tr("「{0}」にまとめ済み", "Merged into \"{0}\""),
        Tr("保存すると「{0}」から移します。", "Saving moves it out of \"{0}\"."),
        Tr("{0}件", "Matches: {0}", ctx: "merge"),
        Tr("{0}：{1}件", "{0} (matches: {1})"),
        Tr("表示する名前を入力してください。", "Enter a display name."),
        Tr("まとめる名前を選択してください。", "Select the names to merge."),
        Tr("「{0}」はほかのまとめの表示名です。別の名前を入力してください。",
           "\"{0}\" is the display name of another merged group. Enter a different name."),
        Tr("「{0}」はまとめに含めていない相手の名前です。その名前も選択するか、別の名前を入力してください。",
           "\"{0}\" is the name of an opponent not in this group. Select that name too, or enter a different name."),
        Tr("本体DBの場所が不明なため、まとめ方を保存できません。",
           "Cannot save: the location of the main DB is unknown."),
        Tr("保存できませんでした: {0}", "Could not save: {0}"),
        Tr("まとめを解除できませんでした: {0}", "Could not unmerge: {0}"),
        Tr("本体DBをほかの処理が使っています。時間をおいて再度実行してください。",
           "The main DB is being used by another process. Try again after a while."));
}
