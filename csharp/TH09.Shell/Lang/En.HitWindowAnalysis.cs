using System.Runtime.CompilerServices;

namespace TH09.Shell;

// TH09.Analysisの表が返す決まった文字のうち、被弾窓の画面に出すものの英語。
// TH09.Analysisは言語を持たず日本語を返すので、アプリの側がその日本語を鍵にして訳す。
// Th09AnalysisTables.g.csの表に文字を足したらここにも足す。足さないと英語の画面に日本語のまま出る。
// ゲームの固有名（ボスの攻撃名・弾の名前・Exの名前・リリーホワイト以外のキャラ名）は訳さないので入れない。
internal static partial class En
{
    [ModuleInitializer]
    internal static void AddHitWindowAnalysis() => Add(
        // ---- 被弾の種別（HitTypeJa） ----
        Tr("弾", "Bullet"),
        // ---- 落ちるアイテムの種類（FallingItems.KindLabel） ----
        Tr("点", "Score"),
        Tr("Exサークル", "Ex circle"),
        Tr("体当たり/Exボックス", "Contact / Ex box"),

        // ---- 候補がない理由（CandidateWhyJa） ----
        Tr("当たった弾を指すポインタを取得できません", "Could not get a pointer to the bullet that hit"),
        Tr("当たった座標と一致するExがありません（重なりからの推定はしていません）", "No Ex matches the hit position (overlap not estimated)"),
        Tr("同じ始点から出た扇（始点まではゲームの値）", "Lasers fanning from one origin (the origin is a game value)"),
        Tr("自機に近い致死のレーザー（位置関係のみ）", "Lethal lasers near the player (geometry only)"),
        Tr("自機と重なっていた敵がいません（妖精は判定が最大の場合で計算しています）",
           "No enemy was overlapping the player (fairies are checked with their largest hitbox)"),
        Tr("自機の近くに致死のレーザーがありません", "No lethal laser near the player"),
        Tr("この被弾窓にはExの枠の記録がないためExは候補に出せません（古い記録形式）",
           "This hit window has no Ex slots recorded (old coordinate ring), so Ex cannot be a candidate"),
        Tr("自機の位置か判定の大きさを取得できません", "The player's position or size could not be read"),
        Tr("被弾の種別が不明です（詰みクイックなど、被弾以外を起点とした被弾窓を含みます）",
           "The hit type is unknown (includes hit windows that are not hits, such as cornered quick)"),

        // ---- 敵の候補の出し方・確定の出し方（EnemyHowJa / EnemyIdentifyHowJa / ExHowJa） ----
        Tr("そのtickに自機と重なっていた敵（判定の大きさは固定の表、重なりは位置関係から推定）",
           "Enemy overlapping the player at that tick (size from a static table; geometric fit)"),
        Tr("そのtickに自機と重なっていた敵（妖精は判定の大きさに幅があり、最小と最大で候補が変わるため1体に特定できません）",
           "Enemy overlapping the player at that tick (fairies have a range of hitbox sizes, so the candidates change between the smallest and the largest and cannot be narrowed to one)"),
        Tr("当たった判定要素の座標が敵の枠と一致（ゲームの値）",
           "Hit element coordinates matched the enemy slot (game value)"),
        Tr("当たった判定要素の座標と大きさが敵の枠と一致（同じ位置に別の敵もいたため大きさで区別）",
           "Hit element coordinates and size matched the enemy slot (another enemy was at the same position, so the size decided it)"),
        Tr("当たった判定要素の座標が、直前の位置と動きから求めた敵の位置と一致（被弾と同じtickに消えた敵）",
           "Hit element coordinates matched the enemy position derived from its last position and motion (the enemy disappeared on the hit tick)"),
        Tr("当たった判定要素の座標がEx枠と敵の枠の両方と一致（ゲームの値）",
           "Hit element coordinates matched both an Ex slot and an enemy slot (game value)"),
        Tr("当たった判定要素の座標がEx枠と一致（ゲームの値）",
           "Hit element coordinates matched the Ex slot (game value)"),
        Tr("当たった判定要素の座標が文のExの1tick先の位置と一致（文のExだけ判定が1tick先に置かれます）",
           "Hit element coordinates matched Aya's Ex 1 tick ahead (only Aya's Ex places its hitbox 1 tick ahead)"),
        Tr("当たった判定要素の座標が文のExの1tick先の位置と一致（停止中のため直前3tickから計算した位置）",
           "Hit element coordinates matched Aya's Ex 1 tick ahead (that tick is frozen, so the position is extrapolated at constant acceleration from the previous 3 ticks)"),
        Tr("当たった判定要素の座標が咲夜のEx自身の過去の位置と一致（咲夜のExは円5個）",
           "Hit element coordinates matched a past position of Sakuya's Ex itself (Sakuya's Ex has 5 circles)"),

        // ---- 敵の分類（BoardLabels.EnemyJa。ボスはEn.ReplayDetail.csにある） ----
        Tr("妖精", "Fairy"),
        Tr("青妖精", "Blue fairy"),
        Tr("赤妖精", "Red fairy"),
        Tr("緑妖精", "Green fairy"),
        Tr("ひまわり妖精", "Sunflower fairy"),
        Tr("幽霊", "Ghost"),
        Keep("リリーホワイト"),

        // ---- 弾の由来（BulletOriginLabels） ----
        Tr("弾アイテム・送り返し", "Bullet item / sent back"),
        Tr("敵の弾", "Enemy bullets"),
        Tr("Exアタック", "Ex attack"),
        Tr("幽霊のペナルティ", "Ghost penalty"),
        Tr("おくりもの", "Gift"),

        // ---- 無敵の理由・限界の注意書き（InvincibleReasonJa / InvincibleLimitNote） ----
        Tr("やられ／被弾後 ＋ 無敵タイマー", "Down / after a hit + invincibility timer"),
        Tr("やられ／被弾後（動けない）", "Down / after a hit (cannot move)"),
        Tr("無敵タイマー（動ける）", "Invincibility timer (can move)"),
        Tr("ExtraのCPUが持つ「真の無敵」は記録されないため、帯にも表示されません。",
           "The \"true invincibility\" that applies to the CPU in Extra does not appear in the records, so it is not shown in the bands either."),

        // ---- 弾消しリング・推定の注意書き（ClearRings） ----
        Tr("弾消しリング", "Bullet-clear rings"),
        Tr("発動が被弾窓の先頭より前", "triggered before the hit window start"),
        Tr("残ゲージが閾値の直前（±1）のため、1段上だった可能性があります",
           "The remaining gauge was just short of the threshold (±1), so it may have been one level higher"),
        Tr("相手にボスを送っている状態でゲージが4本のため、1本残してC3に変更しています",
           "Four bars while a boss was being sent to the opponent, so it was downgraded to C3 leaving 1 bar"),
        Tr("ボスアタックの回数が不明なため、C4とクイックのC3を区別できません",
           "The boss attack count could not be read, so C4 and quick C3 cannot be told apart"),

        // ---- 爆風・ショット・吸霊（EnemyBlasts / PlayerShots / SpiritField） ----
        Tr("撃破時の爆風", "Defeat blasts"),
        Tr("爆風は表示していません（妖精の色の記録なし）", "Blasts are not drawn (no fairy color recorded)"),
        Tr("ショット", "Shot"),
        Tr("通常かC1か不明", "Normal or C1 unknown"),
        Tr("被弾窓の途中で変化", "Varies within the window"),
        Tr("吸霊範囲", "Spirit absorb range"),
        Tr("吸霊範囲・向き不明", "Spirit absorb range (direction unknown)"),
        Tr("円（自機中心）", "Circle (on player)"),
        Tr("円（自機上部）", "Circle (above player)"),
        Tr("上下無限", "Infinite vertical"),
        Tr("左右無限", "Infinite horizontal"),
        Tr("十字", "Cross"),
        Tr("扇", "Fan"),
        Tr("上方コーン", "Upward cone"),
        Tr("レンズ", "Lens"),
        Tr("花", "Flower"),
        Tr("星", "Star"),

        // ---- カードアタックの源・Exの効果・一時停止（CardEvents / ExItems / FreezeSpans） ----
        Tr("カードアタック", "Card attack"),
        Tr("クイックカードアタック", "Quick card attack"),
        Tr("50万C3", "500K C3"),
        Tr("重なった枚数だけ移動速度が0.4^N", "Move speed is 0.4^N for N overlapping pieces"),
        Tr("時止めのフラグが片方のサイドにしかありません", "The time-stop flag is set on only one side"),
        Tr("（自機だけ動ける）", "(Only the player can move)"),
        Tr("（自機は両方とも動ける）", "(Both players can move)"),

        // ---- シークバーの点と帯の名前（AnalysisLabelTextが組み立てる。前に付く「1P 」と括弧は訳さない） ----
        // 一時停止の帯の種別（FreezeSpans.KindJa）。「%sP時止め」はサイドを除いた「時止め」で登録する。「10万 / 30万 / 50万」はEn.Timeline.csにある
        Tr("両サイドが停止", "Both sides stopped"),
        Tr("カットイン", "Cut-in"),
        Tr("ラウンドの決着", "Round decided"),
        Tr("ラウンド終了", "Round end"),
        Tr("ラウンド開始", "Round start"),
        Tr("時止め", "Time stop"),
        // 被弾したときの弾消しの点とゲージ回復の予定（GaugeRecovery）。「喰らいチャージ」は喰らいボム（deathbomb）にならってDeathchargeと訳す
        Tr("被弾弾消し", "Hit clear"),
        Tr("弾消しのみ", "Clear only"),
        Tr("ゲージ回復＆弾消し", "Gauge recovery & clear"),
        Tr("ゲージ回復", "Gauge recovery"),
        Tr("喰らいチャージ", "Deathcharge"),
        Tr("喰らい", "Deathcharge"));
}
