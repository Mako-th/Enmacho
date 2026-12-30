using System.Runtime.CompilerServices;

namespace TH09.Shell;

// 被弾窓の「読み方と根拠」（折りたたんである説明）の英語。1行ずつ登録し、数や並びが入る所は {n} にする。
internal static partial class En
{
    [ModuleInitializer]
    internal static void AddHitWindowDefs() => Add(
        // ---- 描き方 ----
        Tr("チャージゲージ … 塗り＝ゲージ（0〜{0}）、バーの下の細い線＝溜め、右の数字＝カードアタック / ボスカードアタックのレベル、縦線＝境目（{1}）。取得できなかったtickにはバーを表示しません。",
           "Charge gauge … Fill = gauge (0-{0}), thin line under the bar = charge, number on the right = card attack / boss card attack level, vertical lines = thresholds ({1}). Ticks that could not be read draw no bar."),
        Tr("{0}＝{1}", "{0} = {1}"),
        Tr("弾 … 判定サイズの矩形で表示します（すべて実寸）。当たった1発だけは軌跡の終端をサイドの色で塗ります。判定サイズが不明な弾は一辺{0}で表示します。",
           "Bullets … Drawn as hitbox-sized rectangles (all at real size). Only the one that hit has its trail end repainted in the side color. Bullets whose hitbox size is not measured yet are drawn with a side of {0}."),
        Tr("記号の輪 … 破線の輪は当たった弾・当たったEx・当たった敵・候補・被弾位置に付きます（実寸ではありません）。",
           "Marker rings … A dashed ring is added to the bullet that hit, the Ex that hit, the enemy that hit, candidates, and the hit position (not real size)."),
        Tr("レーザー … 線の太さは判定の幅と同じです。致死でないものは点線で表示します（点線の太さは実寸ではありません）。",
           "Lasers … Line thickness is the hitbox width itself. Non-lethal ones are drawn dotted (the dotted thickness is not real size)."),
        Tr("敵 … 判定サイズが分かるものは実寸の矩形と実線、当たり判定のないものは点線と淡い塗り、大きさが不明なものは実線で表示します（後ろの2つは実寸ではありません）。色は分類を表します。",
           "Enemies … Those with a known hitbox size are drawn as real-size rectangles with solid lines, those without a hitbox as dotted lines with a light fill, and those with an unknown size with solid lines (the last two are marker size). The color shows the class."),
        Tr("自機 … 中央の正方形が実寸です。周囲の余白と輪は目印で、判定ではありません。",
           "Player … The inner square is real size. The margin and ring around it are markers, not the hitbox."),
        Tr("帯 … 弾数の2本は上限を固定しています（軸の右端が上限です）。上限を固定していない2本（敵数・Exの数）は被弾窓ごとに伸縮するため、両端に数字を表示します。",
           "Bands … The two bullet-count bands have fixed upper limits (the right end of the axis is that limit). Only the two without a fixed limit (enemy count and Ex count) stretch per hit window, so numbers are shown at both ends."),
        Tr("記録のない列 … 線を引かず、記録がないことを文字で表示します。",
           "Columns with no record … No line is drawn; \"not recorded\" is written instead."),

        // ---- 確度 ----
        Tr("確度 … 弾はゲーム内のポインタ、レーザーは記録した始点、敵とExは当たった判定要素の座標で1つに特定します。特定できない場合はすべてを候補として表示します。線は「実線＝確定・点線＝未確定」の2種類です。",
           "Certainty … For bullets it is decided by the slot pointer the game holds, for lasers by the recorded origin, and for enemies and Ex by the coordinates of the hit element. If it cannot be decided, all are kept as candidates. Lines have two levels: \"solid = confirmed, dotted = not confirmed\"."),
        Tr("軌跡が途中で切れる … 別のものに入れ替わったと判断したところで線を切ります。判別できない入れ替わりはつながったまま表示されます。",
           "Trails that break midway … The line is cut where a different object is found to have entered the same slot. Swaps that cannot be told apart stay connected."),
        Tr("候補 … 候補にも破線の輪を付けます。確定も候補もない被弾窓は、被弾位置の1点だけを×で示し、盤面の下に理由を表示します。",
           "Candidates … Candidates also get a dashed ring. For a hit window with neither a confirmed answer nor candidates, only the hit point is marked with × and the reason is shown under the board."),
        Tr("Ex本体（円・矩形） … 判定がある間は実線、効果だけで判定がないものは点線、判定を持たないもの（親など）は十字で表示します（十字の大きさは実寸ではありません）。当たった1個には輪も付けます。",
           "Ex bodies (circle / rectangle) … Drawn the same way as trails: solid while the hitbox is alive, dotted for effect-only ones without a hitbox, and a marker-sized cross for ones with no hitbox (such as parents). The one that hit also gets a ring."),

        // ---- 一時停止 ----
        Tr("帯 … 帯の塗りは種別によらず同じです。",
           "Bands … The fill of a band does not change by type."),
        Tr("決着後の省略 … この被弾窓はラウンドの決着の少し後で終わります。表示を省略しているだけで、記録は残っています。",
           "Cut at the round result … This hit window ends a little after the round result. The record was not discarded; only the displayed length is cut."),
        Tr("被弾窓の先頭 … 被弾窓がラウンド開始前まで続く場合、ラウンド開始の帯より前は表示を省略します（記録は残っています）。",
           "Hit window start … When a hit window extended back before the round start, it is cut just before that band (display length only)."),
        Tr("咲夜ミラー … 両方が時止めを使用している場合は、先に使用したほうの時止めとして表示します。",
           "Sakuya mirror … When both are firing, the one that fired first is taken as the lead."),
        Tr("帯の入れ子 … カットインの帯は時止めの帯の内側に表示します（外側の帯は内側の帯の分だけ長くなります）。盤面には最も内側の帯の名前を表示します。",
           "Nested bands … A cut-in band is drawn nested inside a time-stop band (the outer one grows by the number of inner ones). The text on the board shows the name of the innermost band."),
        Tr("一時停止の表示 … 帯の間は盤面全体を薄暗く表示します。強調を「枠」にすると薄暗くなりません。",
           "How pauses are shown … The whole board is dimmed while a band is active. Setting Highlight to \"Outline\" removes this dimming."),

        // ---- グラフ・Exの説明 ----
        Tr("このサイドのEx … 相手が撃ったExのうち、このサイドに出ているものの数です。",
           "Ex count on this side … The number of Ex fired by the opponent that are present on this side."),
        Tr("「Ex軌跡」 … 「被弾のみ」は確定した1本だけを実線で表示します。「すべて」は残りも淡い点線で表示します。「なし」でもEx本体は表示されます。",
           "\"Ex trails\" … \"Hit only\" draws just the confirmed one as a solid line, and \"All\" also draws the rest dotted and faint. Ex bodies do not disappear even with \"None\"."),

        // ---- 再生と操作 ----
        Tr("設定 … 選択した設定は、次に被弾窓を開いたときも引き継がれます。",
           "Settings: the options you choose are kept the next time you open a hit window."),
        Tr("被弾時の停止 … 被弾とクイックカードアタックの起点で、再生を{0}秒間一時停止します（再生速度にかかわらず同じ長さです）。",
           "Stopping on a hit does not change with speed … Playback stops for {0} seconds at hits and at quick card attack triggers (not divided by speed)."),
        Tr("キー操作 … ← →は1tick、Shift＋← →は10tick移動します。Spaceで再生・一時停止、Homeで被弾窓の先頭へ移動、Hで被弾の瞬間へ移動、Escで再生を停止して再生開始点へ戻ります。",
           "Key controls … ← → = 1 tick, Shift + ← → = 10 ticks. Space = play / pause, Home = hit window start, H = the moment of the hit, Esc = stop playback and return to the start point."),

        // ---- カードアタックと弾消しリング ----
        Tr("弾消しリング … 記録がないため、発動の起点から固定の表で大きさを計算して表示しています。",
           "Bullet-clear rings are not recorded … They are drawn from the trigger point, building the shape from a static table."),
        Tr("リングの拡大 … そのサイドの自機の処理が進んだフレームだけ拡大します（停止中は拡大しません）。",
           "No growth while stopped … A ring advances only on frames where that side's player update ran."),
        Tr("シークバーの点 … 色は発動タイミングを表します。塗りつぶしは盤面にリングが出る発動、中抜きは出ない発動です。",
           "Seek bar dots … Color = trigger timing. Filled = a ring appears on the board, hollow = none."),
        Tr("演出の帯の名前 … 帯の先頭に発動が見つかった場合は、どちらのサイドが何を使用したかを表示します。見つからない場合（ボスの攻撃宣言など）は種別の名前を表示します。",
           "Names of effect bands … A band whose start has a matching trigger gets a name saying who fired what. Bands with no match (such as a boss attack declaration) keep the type name."),
        Tr("点と帯の名前 … サイドと発動の名前です（例: サイド＋レベル）。括弧の中はその発動の由来です。",
           "Dot and band names … The side plus the trigger name (example: side + level). The parentheses show where that trigger came from."),
        Tr("被弾窓の開始前から続くリング … 被弾窓の開始時点で出ていたリングも表示します。シークバーに点は表示されません。",
           "Rings continuing from before the hit window start … Rings already out when the hit window began are also drawn. No dot appears on the seek bar."),

        // ---- 無敵 ----
        Tr("無敵の定義 … ゲームが被弾を判定する条件（通常の状態で、かつ無敵タイマーが残っていない）を満たさない状態です。",
           "What counts as invincible … The inverse of the condition under which the game checks for a hit (normal state and no invincibility timer left)."),
        Tr("無敵の表示 … 無敵の間は自機を淡く表示し、位置を示す輪を外側にもう1本追加します（二重）。",
           "Display … While invincible the player is drawn faint and the position ring gets one more ring outside it (double)."),
        Tr("表示されない無敵 … {0}", "Invincibility not shown here … {0}"));
}
