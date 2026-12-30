/* ---------------------------------------------------------------------------
 * TH09 tick hook - ゲームの状態を1tickに1回読み、共有メモリのリングに書く
 *
 * フックから呼ばれる関数（tickhook_capture / tickhook_inputなど）は、ゲームのスレッドで命令の途中に割り込んで動く。
 * detour.cが作るスタブがpushad / pushfd / cldをしてからcdeclで呼ぶ。
 * ゲームを止めたりレジスタを壊したりしないように、これらの関数では次のことをしない:
 *   - ヒープの確保（malloc / new）
 *   - 待つ処理（クリティカルセクション・ミューテックス・Sleep・待機API）
 *   - Win32 APIの呼び出し（QueryPerformanceCounterとGetCurrentThreadIdも含む）。スレッドIDはTEBから、OSの時刻はKUSER_SHARED_DATAから直接読む
 *   - 浮動小数点の演算。x87とSSEのレジスタを使わないようにfloatはu32としてビットのままコピーする
 *   - 例外（SEH）に頼る処理。MinGWでは__tryを使えないので例外が起きない書き方にする
 *   - memcpyとmemsetの呼び出し。SSEを使う実装のことがあるのでu32ずつ代入する
 * ポインタはNULLと範囲を調べてから読む。不正ならその項目に0を書き、flagsの対応するビットを0にする。
 *
 * 読んだ値は解釈せずにそのまま書く。値の意味を決めるのは読む側。
 * DLLの中で選んだり数えたりするのは、外のプロセスでは間に合わないか後からでは分からないものだけ:
 *   - 敵128体×2サイドから代表の1体を選び、種類ごとに数える（pick_boss）
 *   - 新しく出たExを数える。前のtickの使用中フラグと比べる
 *   - 弾・レーザー・Exの出どころを、作られた瞬間に記録する
 * cpu_settingsの表の値（quick_seconds / hit_seconds / damage_floor）は書かない。cpu_levelで決まる固定の値なので後から引ける。
 *
 * 被弾（tickhook_hit）と速度係数（tickhook_speed_reset）のフックは、そのtickのレコードを書いた後に動く。
 * 読んだ値をDLLの変数に置き、次のtickのレコードに書く。そのため1tick遅れる。
 * ------------------------------------------------------------------------- */

#include "detour.h"

/* ---------------------------------------------------------------------------
 * ゲームのアドレスとオフセット
 *
 * 行末のADDR["..."] / PLAYER["..."] / GUI["..."]は、同じ値を定義しているth09_monitor.pyの表のキー。
 * ImageBaseが0x00400000でASLRもないのでアドレスは固定でよい。
 * ------------------------------------------------------------------------- */

/* --- ADDR（静的グローバル） --- */
#define A_P1_PLAYER_PTR         0x004A7D94u  /* ADDR["p1_player_ptr"] */
#define A_P2_PLAYER_PTR         0x004A7DCCu  /* ADDR["p2_player_ptr"] */
#define A_P1_STATS_PTR          0x004A7DACu  /* ADDR["p1_stats_ptr"] */
#define A_P2_STATS_PTR          0x004A7DE4u  /* ADDR["p2_stats_ptr"] */
#define A_P1_CHARACTER          0x004A7DB0u  /* ADDR["p1_character"] */
#define A_P2_CHARACTER          0x004A7DE8u  /* ADDR["p2_character"] */
#define A_P1_HUMAN_CPU          0x004A7DB8u  /* ADDR["p1_human_cpu"]  → p1_control */
#define A_P2_HUMAN_CPU          0x004A7DF0u  /* ADDR["p2_human_cpu"]  → p2_control */
#define A_P1_CPU_LEVEL          0x004A7DBCu  /* ADDR["p1_cpu_level"] */
#define A_P2_CPU_LEVEL          0x004A7DF4u  /* ADDR["p2_cpu_level"] */
#define A_GUI_PTR               0x004A7E38u  /* ADDR["gui_ptr"] */
#define A_ROUND_FRAMES_A        0x004A7E40u  /* ADDR["round_frames_a"] → round_frames */
#define A_FIELD_ID              0x004A7E84u  /* ADDR["field_id"] */
#define A_STORY_STAGE_INDEX     0x004A7E8Cu  /* ADDR["story_stage_index"] → stage_index */
#define A_COMPLETED_ROUNDS      0x004A7E90u  /* ADDR["completed_rounds"] */
#define A_ROUNDS_REQUIRED       0x004A7E94u  /* ADDR["rounds_required"] */
#define A_P1_WINS               0x004A7E98u  /* ADDR["p1_wins"] */
#define A_P2_WINS               0x004A7E9Cu  /* ADDR["p2_wins"] */
#define A_GAME_MODE             0x004A7EA8u  /* ADDR["game_mode"] → mode */
#define A_DIFFICULTY            0x004A7EACu  /* ADDR["difficulty"] */
#define A_PAUSE_USED            0x004A7EC0u  /* ADDR["pause_used"] */
#define A_INPUT_MASK            0x004ACF34u  /* ADDR["input_mask"]（u16で読む） */
/* InputManagerは1要素が0x8Eバイトの配列で、[0] = 1P / [1] = 2P / [2] = キーボードとパッドの合成。
 * 要素の大きさと先頭は0x0042B865の`imul $0x8e,%edi`と`add $0x4ace18,%edi`から分かる。
 * A_INPUT_MASKは[2]の先頭なので[0]は2要素分前の0x004ACE18になる。 */
#define IM_ELEMENT_SIZE         0x8Eu
#define A_INPUT_MASK_P1         (A_INPUT_MASK - 2u * IM_ELEMENT_SIZE)
/* 最後に描画してからのフレーム数（符号付き1バイト）。
 * 1フレームの処理0x0042DC40のthis+0x10にある。thisは唯一の呼び出し元0x0042E6A6が渡す0x004B30B0で固定。
 * 0x0042DCEAが1を足し、結果が描画の間隔（0x004B353A）以下ならその回は描画しない。描画した回は0x0042DD5Fが0に戻す。 */
#define A_DRAW_COUNTER          0x004B30C0u
/* 効果音の設定（1バイト。0 = 鳴らさない）。th09.cfgの0xAFをコピーした値で、終了時に保存されるので書き換えない。 */
#define A_SE_MODE               0x004B3537u
/* BGMの設定（1バイト。0 = 鳴らさない、1 = WAV、2 = MIDI）。効果音の設定と同じ理由で書き換えない。 */
#define A_BGM_MODE              0x004B3536u
/* まだ鳴らしていない効果音の要求（SoundManager 0x004DC698の+0x620と+0x650）。番号が12個（-1 = 空き）と、要求された回数が12個。
 * 0x0043E2F0が足し、0x0043F640からの処理が鳴らしながら空にする。効果音の設定が0のときは足されるだけで空にならない。 */
#define A_SE_QUEUE_ID           0x004DCCB8u
#define A_SE_QUEUE_COUNT        0x004DCCE8u
#define SE_QUEUE_SLOTS          12u
#define A_BATTLE_BGM_ID         0x004DC690u  /* ADDR["battle_bgm_id"] */
#define A_REPLAY_MANAGER_PTR    0x004A7E64u  /* ADDR["replay_manager_ptr"] */

/* 計算した[0]のアドレスが正しいことを固定する。A_INPUT_MASKを書き換えたときに、入力を別の場所へ書かないようにするため。 */
TICKBUS_STATIC_ASSERT(A_INPUT_MASK_P1 == 0x004ACE18u, im_p1_addr);

/* リプレイから再生された1Pと2Pの入力（u16）。
 * 再生された入力はInputManager[0]と[1]の+0x2C（今押されているキー）にだけ書かれる。
 * A_INPUT_MASKは人が押しているキーなのでリプレイの再生中も再生された入力にはならない。 */
#define O_IM_RAW_CUR            0x2Cu
#define A_INPUT_REPLAY_P1       (A_INPUT_MASK_P1 + O_IM_RAW_CUR)
#define A_INPUT_REPLAY_P2       (A_INPUT_MASK_P1 + IM_ELEMENT_SIZE + O_IM_RAW_CUR)
TICKBUS_STATIC_ASSERT(A_INPUT_REPLAY_P1 == 0x004ACE44u, im_replay_p1_addr);
TICKBUS_STATIC_ASSERT(A_INPUT_REPLAY_P2 == 0x004ACED2u, im_replay_p2_addr);

/* 敵と弾を管理するオブジェクトへのポインタ。
 * CPUが被弾した瞬間の状態を調べるのに使う。外のプロセスから一定の間隔で読むと倍速の再生ではその瞬間を取り逃す。 */
#define A_P1_ENEMY_PTR          0x004A7DA0u  /* EnemyManager* */
#define A_P2_ENEMY_PTR          0x004A7DD8u
#define A_P1_BULLET_PTR         0x004A7D98u  /* BulletManager* */
#define A_P2_BULLET_PTR         0x004A7DD0u

/* 内部ランク。高いほど攻撃が激しい。 */
#define A_INTERNAL_RANK         0x004A7E44u  /* 1〜22 */
#define A_RANK_INTERVAL         0x004A7E54u  /* このフレーム数ごとに +1 */
#define A_RANK_MAX              0x004A7E58u  /* ステージ・難易度ごとの上限 */

/* リリーのカウンタ。毎フレーム増え、10000を超えるとリリーホワイトが出て10000引かれる。
 * ほかに被弾で1500、カットインで500、ラウンドの消化で1000引かれる。0より下にはならない。
 * 書く命令はどれも固定のアドレスを使うので1Pと2Pで共通の1個だけ。 */
#define A_LILY_COUNTER          0x004A7E5Cu

/* 被弾の基本ダメージ（0〜6）。初期値は2で720フレームごとに1増え、被弾のたびに減る（0x0041E6DD〜0x0041E6F2）。
 * 実際のダメージはこの値に[0x004A7E4C]（cpu_settingsのdamage_floor）を足したもの。 */
#define A_HIT_DAMAGE_BASE       0x004A7E48u  /* ADDR["hit_damage_base"] */
/* 乱数のオブジェクト。+0x00 = 状態（u16） / +0x04 = 乱数を取り出した回数。
 * 0x0042AE20が状態をxor / sub / rotateして書き戻す。+0x02は使われていないのでu16で読む。 */
#define A_RNG_STATE             0x004ACE0Cu  /* ADDR["rng_state"] */

/* サイドごとのフラグ。bit0が1の間は咲夜の時止め。
 * zGameManagerSide（0x004A7D90 + side*0x38）の+0x34にある。
 * bit0を調べる命令:
 *   0x0041E914 `mov 0x34(%eax),%ecx`         Player::on_tick。1ならキャラID 2（咲夜）以外は何もせずに戻る
 *   0x0042266E `testb $0x1,0x4a7dc4(%eax)`   敵の側。eax = side*0x38
 * 1にする命令は未特定。0にする命令は初期化の0x0041B21Fと0x0041B5F9だけが見つかっている。
 * その2つは`esi=0x4A7DC4`から`add $0x38`で両サイドを回るループの中にある（終端は`cmp $0x4A7E34`）。
 * 対戦中に0に戻す命令も未特定なのでいつ変わるかは記録した値で調べる。 */
#define A_P1_GAME_FLAGS         0x004A7DC4u  /* ADDR["p1_game_flags"] */
#define A_P2_GAME_FLAGS         0x004A7DFCu  /* ADDR["p2_game_flags"] */
/* ゲーム全体の状態のビット。
 * bit1 = タイトルのデモ / bit3 = リプレイの再生 / bit11・12 = 攻撃宣言の演出 / bit13・14 = コンティニュー済み
 * 演出の間は0x00410739が敵を数え直さないので敵の数が32フレーム変わらない。
 * サイドごとのフラグと合わせて見ると止まったのが時止めか演出かを区別できる。
 * DLLは値をそのまま書く。ビットの定義は読む側のth09_menu_map（GS_*）にある。 */
#define A_GLOBAL_STATE          0x004A7EC4u  /* ADDR["global_state"] */

/* OSの時計。Windowsが0x7FFE0000に置く読み取り専用のページKUSER_SHARED_DATAから読む。th09.exeのメモリではない。
 * すべてのプロセスから見えるのでWin32 APIを呼ばずに時刻が分かる。
 * `(TickCount.LowPart * TickCountMultiplier) >> 24`はGetTickCount64()と同じ値（ms）になる。GetTickCountがこのページを読んでいるかは未確認。
 * InterruptTime.LowPartの単位は100ns。更新の間隔は1msだった。timerBeginPeriod(1)が効いているときの値なので保証はない。
 * 平均のfpsと数ms以上の停止を調べるのに使う。60fpsの1フレームは測れるが、2000fpsの倍速の1フレーム（0.5ms）は短すぎて測れない。
 * ページは必ずあるのでNULLは調べない。ptr_ok()は0x7FFE0000以上を拒否するので使えない。 */
#define A_KUSER_SHARED_DATA     0x7FFE0000u  /* KUSER_SHARED_DATA */
#define O_KSHARED_INTERRUPT_LO  0x0008u      /* InterruptTime.LowPart（100ns単位） */
#define O_KSHARED_TICK_COUNT_LO 0x0320u      /* TickCount.LowPart（15.625ms単位） */
/* TickCountの1単位の長さを決める係数。0x0FA00000なら1単位は15.625ms。変わる可能性があるので毎回読む。 */
#define O_KSHARED_TICK_MULT     0x0004u
#define A_INTERRUPT_TIME_LO     (A_KUSER_SHARED_DATA + O_KSHARED_INTERRUPT_LO)
#define A_OS_TICK_COUNT_LO      (A_KUSER_SHARED_DATA + O_KSHARED_TICK_COUNT_LO)
#define A_OS_TICK_MULT          (A_KUSER_SHARED_DATA + O_KSHARED_TICK_MULT)
TICKBUS_STATIC_ASSERT(A_INTERRUPT_TIME_LO == 0x7FFE0008u, kshared_interrupt_addr);
TICKBUS_STATIC_ASSERT(A_OS_TICK_COUNT_LO == 0x7FFE0320u, kshared_tick_addr);

/* Exを管理するオブジェクト（zExAttackManager）へのポインタ。対戦中だけ有効でメニューではNULL。 */
#define A_EX_MANAGER_PTR        0x004A7E3Cu
#define O_EX_ACTIVE             0x000Cu      /* +0x0C + side*4 = サイド別のアクティブ数 */
#define O_EX_ARRAY              0x001Cu      /* zExAttackManagerItem[0x101] */
#define EX_ITEM_SIZE            0x4Cu
/* 配列は0x101個ある。最後の1個は確保に失敗したときに返す番兵なので読まない。 */
#define EX_ITEM_SCAN            0x100u
#define O_EX_ITEM_SIDE          0x08u        /* 所有サイド0/1 */
/* 使用中かどうか。0 = 空き / 1 = 使用中。
 * 解放の処理0x004153D2はこの値だけを0にし、タイマー（+0x10）は残す。Exが出たことはこの値が0から1に変わったことで調べる。 */
#define O_EX_ITEM_INUSE         0x0Cu
/* 読む側もこの値かどうかで空きを判定する。片方だけ変えると使用中なのに中身が0のスロットができる。 */
#define EX_ITEM_INUSE_FREE      0u
/* Exの座標・経過フレーム・更新関数。Exを作る関数0x004151F0が次の順に書く:
 *   0x004152B9 `rep stos`             スロット全体（u32が0x13個 = 0x4C）を0にする
 *   0x004152BE `movl $0x1,0xc(%esi)`  使用中にする（値は0か1だけ）
 *   0x004152C7 `lea 0x20(%esi),%ecx`  +0x20から座標（x / y / z）をコピーする
 *   0x004152E5 `mov %ebx,0x8(%esi)`   +0x08に撃ったサイドを書く（0 = 1P / 1 = 2P）
 *   0x004152F4 `mov %edx,0x40(%esi)`  +0x40に種類ごとの更新関数を書く（`[0x004A0F7C + type*0x10]`）
 * 経過フレームは+0x10のタイマー（zTimer）の+0x08。
 * 毒霧が効く区間`20 < timer < 300`を調べる0x0044A52Dと0x0044A53Dも同じ値を読む。 */
#define O_EX_ITEM_POS_X         0x20u
#define O_EX_ITEM_POS_Y         0x24u
#define O_EX_ITEM_TIMER_I       0x18u
#define O_EX_ITEM_UPDATE        0x40u
/* 幽香のExの向きと大きさを決める値（0〜3の乱数、u16）。
 * スロットの+0x34が指す、種類ごとのデータの+0x4Cにある。ほかの種類では別の値が入っている。
 * 書くのは0x004485E1の`mov %ax,0x4c(%edi)`（ediは0x0044849Dの`mov 0x34(%esi),%edi`で決まり0x00448541まで変わらない）。
 * グラフィックの回転方向（0x004485F1 `add $0x9`）と半径（0x00448541 `cmpw $0x2`。18.0か28.0）がこの値で決まる。
 * DLLは種類を調べずに全部のスロットから読む。読む側がkind（更新関数）を見て幽香のときだけ使う。 */
#define O_EX_ITEM_STATE_BLOCK   0x34u
#define O_EX_STATE_VARIANT      0x4Cu
/* ptr_ok()に渡す長さ。読むのは+0x4Cのu16だけ。 */
#define EX_STATE_SPAN           (O_EX_STATE_VARIANT + 2u)
/* 構造体の長さ。末尾のhead[3]とtail[3]（+0x4C74から3*4バイト）まで含む。 */
#define EX_SPAN                 0x4C80u
/* 座標リングのExのスロット数と同じことを固定する。違うとExの座標が別のスロットに入る。 */
TICKBUS_STATIC_ASSERT(EX_ITEM_SCAN == COORDBUS_EX_SLOTS, coord_ex_slots);
/* 読む値がスロット（0x4C）に収まり、4バイト境界にあることを固定する。
 * いちばん後ろの+0x40が収まればほかも収まる。配列の先頭+0x1Cとスロットの大きさ0x4Cは4の倍数なのでどのスロットでも境界に合う。
 * +0x34のポインタの先は別の領域なので読むときにptr_ok()とEX_STATE_SPANで調べる。 */
TICKBUS_STATIC_ASSERT(O_EX_ITEM_UPDATE + 4u <= EX_ITEM_SIZE, ex_item_fields_fit);
TICKBUS_STATIC_ASSERT(((O_EX_ITEM_POS_X | O_EX_ITEM_POS_Y | O_EX_ITEM_TIMER_I
                        | O_EX_ITEM_UPDATE | O_EX_ITEM_SIDE | O_EX_ITEM_INUSE
                        | O_EX_ITEM_STATE_BLOCK
                        | O_EX_ARRAY | EX_ITEM_SIZE) & 3u) == 0u, ex_item_aligned);
/* 種類ごとのデータの+0x4Cも4バイト境界にある。ptr_ok()は4の倍数のポインタだけを通す。 */
TICKBUS_STATIC_ASSERT((O_EX_STATE_VARIANT & 3u) == 0u, ex_state_variant_aligned);
TICKBUS_STATIC_ASSERT(EX_STATE_SPAN == O_EX_STATE_VARIANT + 2u, ex_state_span_fits);
/* 番兵を含む257個の配列が、ptr_ok(ex, EX_SPAN)で調べる範囲に収まることを固定する。 */
TICKBUS_STATIC_ASSERT(O_EX_ARRAY + (EX_ITEM_SCAN + 1u) * EX_ITEM_SIZE <= EX_SPAN,
                      ex_array_span);

/* 0 = 通常のプレイ / 1 = リプレイの再生。 */
#define O_REPLAY_FLAG           0x114u

/* --- PLAYER（[p1/p2_player_ptr]からのオフセット） --- */
#define O_LIFE_RAW              0xA8u        /* PLAYER["life_raw"] */
#define O_SPELL_ATTACKS         0xB0u        /* PLAYER["spell_attacks"] */
#define O_BOSS_ATTACKS          0xB4u        /* PLAYER["boss_attacks"] */
#define O_BOSS_REVERSALS        0xB8u        /* PLAYER["boss_reversals"] */
#define O_GAUGE                 0x30388u     /* PLAYER["gauge"]（float） */
#define O_CURRENT_COMBO         0x30414u     /* PLAYER["current_combo"] */
#define O_MAXIMUM_COMBO         0x30418u     /* PLAYER["maximum_combo"] */
#define O_SPELL_POINTS_A        0x3041Cu     /* PLAYER["spell_points_a"] */
/* スペルポイントのもう1つのコピー。普段はSPELL_POINTS_Aと同じ値。
 * 撃破の加算と被弾のリセット（0x0041D7E0がAとBを0にする）が同じフレームに起きるとAの加算は記録に現れない。
 * Bには加算した値が残る可能性があるので両方を記録する。 */
#define O_SPELL_POINTS_B        0x30420u     /* PLAYER["spell_points_b"] */
/* ショットボタンを押し続けて溜めた量。通常のチャージとクイックを見分けるのに使う。 */
#define O_CHARGE                0x30384u
#define O_CARD_ATK_LEVEL        0xA0u
#define O_BOSS_CARD_ATK_LEVEL   0xA4u
#define O_CPU_QUICK_TIMER       0x80u        /* 詰みクイックを無効にするタイマーの1フレーム前の値（60fps） */
#define O_CPU_STAND_TIMER       0x8Cu        /* 棒立ちを解除するタイマーの1フレーム前の値（60fps） */
/* 0 = 詰みクイック / 1 = 詰み被弾 / 3 = 棒立ち。 */
#define O_CPU_DODGE_MODE        0x98u        /* 弾避けモード */
#define O_COMBO_GAUGE_RAW       0x30424u
#define O_ZERO_HIT_TIMER        0x3044Cu     /* 被弾していないフレーム数。360を超えている間は相手のCPUのタイマーが進まない（0x00404A6C）。300は棒立ち解除の別の閾値（0x00405562） */
/* タイマー（zTimer）の今の値。+0x80 / +0x8C / +0x30424は同じタイマーの1フレーム前の値。
 * ゲームがタイマーに値を設定すると1フレーム前の値は-999999になり、経過時間としては使えない。
 * 画面の「待機」の表示が-999999を目印に使っているので1フレーム前の値も記録する。 */
#define O_CPU_QUICK_TIMER_CUR   0x88u        /* 詰みクイックを無効にするタイマーの今の値 */
#define O_CPU_STAND_TIMER_CUR   0x94u        /* 棒立ちを解除するタイマーの今の値 */
#define O_COMBO_GAUGE_CUR       0x3042Cu     /* SPタイマーの今の値。有効なのは0〜105 */
/* 自機の座標（float）。Player::update_movement（0x0041C170）が毎フレームこの座標から当たり判定を作る。
 * 描画用の座標（+0x2C8）もこの座標から毎フレーム作られる。 */
#define O_POS_X                 0x1B88u      /* x ∈ [-136,136]（原点は上辺中央） */
#define O_POS_Y                 0x1B8Cu      /* y ∈ [16,432]（下向きが正） */
/* 白弾・幽霊・Exを相手に送るためのポイント（int32）。書くのは0x0041D150だけ（thisはPlayer+0x30410）。
 * しきい値に達すると相手に送り、しきい値の分を引く。そのため記録に残るのは引いた後の値になる。
 * しきい値は内部ランクKで決まる。白弾は4*(30-K)、幽霊は60-⌊3K/2⌋、Exはキャラごとに違う。 */
#define O_WHITE_BULLET_POINTS   0x3043Cu     /* PLAYER["white_bullet_points"] */
#define O_GHOST_POINTS          0x30440u     /* PLAYER["ghost_points"] */
#define O_EX_POINTS             0x30444u     /* PLAYER["ex_points"] */
/* CPUが次に撃つチャージ攻撃のゲージの値（float）。CpuAI+0x58にある。 */
#define O_CPU_CHARGE_INSTR      0x7Cu        /* PLAYER["cpu_charge_instruction"] */
/* 自機が被弾する状態かどうかを決める2つの値。
 * player_stateが0でinvincible_timerが0以下なら被弾する。life_rawは見ていない。
 * 被弾判定0x0041E8B0の先頭:
 *   41e8b2: call 0x435ec0         ; `mov (%ecx),%eax; ret`。Player+0x0000を返す
 *   41e8b9: jne  0x41e8f7         ; 0以外なら当たらない
 *   41e8bc: lea  0x1b74(%esi),%ecx
 *   41e8c2: call 0x403de0         ; `mov 0x8(%ecx),%ecx; cmp; setg`。Player+0x1B7Cが正かを返す（符号付き）
 *   41e8c9: jne  0x41e8f7         ; 正なら当たらない
 * 無敵時間の長さは一定のtick数ではないので記録しないと後から復元できない。 */
#define O_PLAYER_STATE          0x0000u      /* PLAYER["player_state"] */
#define O_INVINCIBLE_TIMER      0x1B7Cu      /* PLAYER["invincible_timer"] */
/* メディスンのEx（毒霧）による移動速度の係数（float）。毒霧1つにつき0.4倍になる。
 * 書く命令は3か所だけ:
 *   0x0041EC9E / 0x0041ECA4    ラウンドの初期化で1.0にする
 *   0x0041BAE9 / 0x0041BAEF    毎フレーム1.0に戻す
 *   0x0044A58C〜0x0044A5B6     毒霧の中（半径64.0）なら0.4を掛ける
 * 使うのは0x0041C3ABと0x0041C3BC（`v = dir * [+0x1CE4] * [+0x1CDC]`）。
 * 毒霧が0.4を掛け、自機が動き、同じtickのPlayer::on_tickの末尾で1.0に戻る。
 * tickhook_capture()が動くときには必ず1.0なので戻る直前のtickhook_speed_reset()で読む。
 * yの係数（+0x1CE8）は読まない。どの命令もxとyに同じ値を続けて書くので常にxと等しい。
 * 毒霧の0x0044A58A〜0x0044A5BCにも片方だけを書く分岐はない（`jp 0x44a5bc`は両方を飛ばす）。 */
#define O_SPEED_MULT            0x1CE4u      /* SPEED_MULT_X */
/* 自機の移動方向の角度（float）。書く命令は18個だけ:
 *   0x0041C34C〜0x0041C58B（16個）  方向キーと低速の有無ごとに決まった値
 *   0x0041EDBD                      出撃したときに-pi/2
 *   0x0041E663                      被弾したときに0以上pi未満の乱数
 * 方向キーを押していないフレームでは書かれず、前のフレームの値が残る。
 * 被弾したフレームの乱数は入力の記録から復元できないのでこの値を記録する。
 * 8方向と角度の対応表は読む側にある。 */
#define O_MOVE_DIR_ANGLE        0x1CD8u   /* PLAYER["move_dir_angle"] */
/* CPUの移動判断（CpuAI::on_tick = 0x004049A0）が使う値。
 * CpuAIはPlayer+0x24に埋め込まれている（0x0041E99Aの`lea 0x24(%esi),%ecx`から`call 0x4049a0`。esi = Player）。
 * ここではPlayerの先頭からのオフセットで書く。
 * CPU_DIR_LOCK: 今の方向に動き続ける残りフレーム数。0x00405135が8を書き、0x00404CF7が毎tick書き戻す。
 *   0でない間は今の方向が安全かだけを調べ、CPU_DODGE_DIR_HISTをずらさない。
 * CPU_PREV_DIR: 前のtickの方向。方向の表0x004A0150のentry[1]に毎tick書かれる（0x00404CC3）。
 * CPU_DIR_HIST / CPU_DODGE_DIR_HIST: 選んだ方向の履歴。それぞれ8個。
 *   入るのは座標ではなく、0x0048E340の表にある入力のビット（`{0,0x10,0x20,0x40,0x80,0x50,0x90,0x60,0xA0}`）。 */
#define O_CPU_DIR_LOCK          0x74u     /* PLAYER["cpu_dir_lock"] = CpuAI+0x50 */
#define O_CPU_PREV_DIR          0x78u     /* PLAYER["cpu_prev_dir"] = CpuAI+0x54 */
#define O_CPU_DIR_HIST          0x34u     /* CPU_DIR_HIST           = CpuAI+0x10 */
#define O_CPU_DODGE_DIR_HIST    0x54u     /* CPU_DODGE_DIR_HIST     = CpuAI+0x30 */
#define CPU_HIST_SLOTS          8u        /* CPU_HIST_SLOTS */
#define CPU_HIST_STRIDE         4u        /* CPU_HIST_STRIDE */
/* 2つの履歴・DIR_LOCK・PREV_DIR・CHARGE_INSTRが隙間なく並んでいることを固定する。
 * 並びは+0x34〜+0x50 / +0x54〜+0x70 / +0x74 / +0x78 / +0x7C。
 * 方向の値は0x10〜0xA0の小さい整数なのでオフセットを間違えて隣を読んでも値からは気づけない。 */
TICKBUS_STATIC_ASSERT(O_CPU_DIR_HIST + CPU_HIST_SLOTS * CPU_HIST_STRIDE
                      == O_CPU_DODGE_DIR_HIST, cpu_dir_hist_adjacent);
TICKBUS_STATIC_ASSERT(O_CPU_DODGE_DIR_HIST + CPU_HIST_SLOTS * CPU_HIST_STRIDE
                      == O_CPU_DIR_LOCK, cpu_dodge_hist_adjacent);
TICKBUS_STATIC_ASSERT(O_CPU_DIR_LOCK + 4u == O_CPU_PREV_DIR, cpu_dir_lock_before_prev);
TICKBUS_STATIC_ASSERT(O_CPU_PREV_DIR + 4u == O_CPU_CHARGE_INSTR, cpu_prev_dir_before_instr);
/* CpuAIの位置。別に見つけた2つの値がどちらも同じ0x24を指すことを固定する。
 * cpu_charge_instructionはCpuAI+0x58、cpu_dodge_modeはCpuAI+0x74にある。 */
#define CPU_AI_OFFSET           0x24u     /* CPU_AI_OFFSET */
TICKBUS_STATIC_ASSERT(O_CPU_CHARGE_INSTR - CPU_AI_OFFSET == 0x58u, cpu_ai_offset_by_instr);
TICKBUS_STATIC_ASSERT(O_CPU_DODGE_MODE - CPU_AI_OFFSET == 0x74u, cpu_ai_offset_by_dodge_mode);
/* 落ちているアイテムの配列（4個）。0x0041DC20が調べる。
 * 0x0041DC40 `lea 0x30454(%esi),%ebx` / 0x0041DF35 `add $0x2c4,%ebx` / 0x0041DF3B `cmp $0x4`
 * +0x00 = 種類 / +0x04 = x / +0x08 = y / +0x1C = 有効かどうか（0なら0x0041DC60が次へ進む）
 * 無効なスロットの種類と座標には前のアイテムの値が残っている。DLLはそのまま書くので読む側は先に_validを調べる。 */
#define O_ITEM_ARRAY            0x30454u  /* ITEM_ARRAY */
#define ITEM_STRIDE             0x2C4u    /* ITEM_STRIDE */
#define ITEM_SLOTS              4u        /* ITEM_SLOTS */
#define O_ITEM_KIND             0x00u     /* ITEM_KIND */
#define O_ITEM_X                0x04u     /* ITEM_X（float） */
#define O_ITEM_Y                0x08u     /* ITEM_Y（float） */
#define O_ITEM_VALID            0x1Cu     /* ITEM_VALID */
/* CPUが向かう目標の座標（float）。
 * 0x0041DC4Bが最初に-1000.0（目標なし）を書き、アイテムがあれば0x0041DF16がxを、0x0041DF2Bがyを書く。
 * yは`200 + y/2`になる（0x0041DF1Fが0.5を掛ける）。
 * アイテムの配列のすぐ後ろにあることを固定する。オフセットを間違えて隣を読んでも座標に見えるので気づけないため。 */
#define O_CPU_TARGET_X          0x30F64u  /* PLAYER["cpu_target_x"] */
#define O_CPU_TARGET_Y          0x30F68u  /* PLAYER["cpu_target_y"] */
TICKBUS_STATIC_ASSERT(O_ITEM_ARRAY + ITEM_SLOTS * ITEM_STRIDE == O_CPU_TARGET_X,
                      item_array_ends_at_target);
TICKBUS_STATIC_ASSERT(O_CPU_TARGET_X + 4u == O_CPU_TARGET_Y, cpu_target_xy_adjacent);
/* 低速移動（Shift）の係数（float）。毒霧の係数O_SPEED_MULT（+0x1CE4）とは別の値。
 * 自機の移動量（0x0041C3AB / 0x0041C3BC）は`v = dir * [+0x1CE4] * [+0x1CDC]`で、CPUが予測する1tick後の位置（0x00404845〜0x00404864）にも両方が掛かる。
 * 毎フレーム1.0に戻る値ではないのでtickhook_capture()で読める。 */
#define O_SLOW_MULT_X           0x1CDCu   /* PLAYER["slow_mult_x"] */
#define O_SLOW_MULT_Y           0x1CE0u   /* PLAYER["slow_mult_y"] */
TICKBUS_STATIC_ASSERT(O_SLOW_MULT_Y + 4u == O_SPEED_MULT, slow_mult_before_speed_mult);
/* CPUの移動判断の値を書く条件。Level 60のCPUのサイドにだけ書き、ほかのサイドには0を書く。
 * 人間のサイドの値は解析に使えず、0にそろえるとLayer 0の圧縮でほとんど容量を取らない。
 * 落ちているアイテムの4個だけは、人間のサイドにもあるのでどちらのサイドにも書く。
 * 0x0041DC20と呼び出し元0x0041E92Cには人間とCPUで分かれる命令がない。人間のサイドで実際に値が入るかは未確認。
 * CONTROL_CPUは読む側の定数と同じ値にする。 */
#define CONTROL_CPU             1u
#define CPU_GATE_LEVEL          60u
/* 自機ショットの配列。サイドごとに128個あり、`zPlayer + 0xC11C + i*0x484`にある。
 * 初期化の0x0041F0C9が`push $0x41f030`（要素のコンストラクタ）/ `push $0x80`（個数）/ `push $0x484`（大きさ）/ `lea 0xc11c(%esi),%edx`で0x00401470を呼ぶ。
 * 末尾の0x3031CはPLAYER_SPANより手前なので`ptr_ok(p, PLAYER_SPAN)`だけで読める。 */
#define O_SHOTS                 0xC11Cu
#define SHOT_STRIDE             0x484u
#define SHOT_SLOTS              128u
/* 今の座標（float）。出たときに0x0041F368が自機の座標をコピーし、0x0041F5DDが毎フレーム`+= v*k`する。
 * +0x2B0にある軌跡の32点は使わない。魔理沙のレーザー専用でほかのショットでは0のまま。 */
#define O_S_POS_X               0x2A4u
#define O_S_POS_Y               0x2A8u
/* 0 = 空き / 1 = 生存（0x0041F525が書く） / 2 = 命中後の消滅演出（0x0041FE5Aが書く）。u16。 */
#define O_S_STATE               0x462u
#define S_STATE_FREE            0u
/* 当たり判定の幅と高さ（float）。0x0041F2C2が0.5を掛けてから使うので半分の値ではない。
 * 魔理沙のC1だけは撃っている間に伸びる（16×48から16×255.4〜408.6）。ショットの定義の表からは分からないので毎tick読む。 */
#define O_S_BOX_W               0x430u
#define O_S_BOX_H               0x434u
/* kindに入れる3つの値:
 *   +0x464 u16  挙動の種類。0 = 当たったら消える / 2・3 = 貫通 / 4 = 消えて追加の演出
 *   +0x46C i16  スプライト番号
 *   +0x480 ptr  ショットの定義（0x0041F52Cが書く）。O_SHOT_TABLEからの距離で通常ショットかC1かが決まる */
#define O_S_BEHAV               0x464u
#define O_S_SPRITE              0x46Cu
#define O_S_ENTRY               0x480u
/* そのキャラのショットの定義の表へのポインタ（0x0041EE9Fが読み込む）。
 * O_S_ENTRYとの差を取るだけで中は読まないのでptr_ok()は要らない。0なら不明として扱う。 */
#define O_SHOT_TABLE            0x30338u
/* zPlayerの中で読む範囲。いちばん後ろの目標の座標（+0x30F64 / +0x30F68）まで含む。
 * 短すぎるとptr_ok()を通ったポインタでも配列の末尾がユーザー空間の外に出ることがある。
 * 0x0041DF16と0x0041DF2Bが目標の座標に書くのでzPlayerがここまであることは確か。 */
#define PLAYER_SPAN             0x30F70u     /* 上のオフセットのうち最大のものに余白を足した大きさ */
/* ショットの配列と定義の表のポインタ（+0x30338）が、`ptr_ok(p, PLAYER_SPAN)`で調べる範囲に収まることを固定する。 */
TICKBUS_STATIC_ASSERT(O_SHOTS + SHOT_SLOTS * SHOT_STRIDE <= PLAYER_SPAN, shot_array_span);
TICKBUS_STATIC_ASSERT(O_SHOT_TABLE + 4u <= PLAYER_SPAN, shot_table_in_player);
/* アイテムと目標の座標も同じ範囲に収まることを固定する。ここでエラーになったらPLAYER_SPANを広げる。 */
TICKBUS_STATIC_ASSERT(O_CPU_TARGET_Y + 4u <= PLAYER_SPAN, cpu_target_in_player);
TICKBUS_STATIC_ASSERT(O_ITEM_ARRAY + (ITEM_SLOTS - 1u) * ITEM_STRIDE + O_ITEM_VALID + 4u
                      <= PLAYER_SPAN, item_array_in_player);
TICKBUS_STATIC_ASSERT(O_CPU_DIR_HIST + CPU_HIST_SLOTS * CPU_HIST_STRIDE <= PLAYER_SPAN,
                      cpu_dir_hist_in_player);
/* 座標リングのスロット数と同じことを固定する。違うと座標が別のスロットに入る。 */
TICKBUS_STATIC_ASSERT(SHOT_SLOTS == COORDBUS_SHOT_SLOTS, coord_shot_slots);
/* u32で読む値が4バイト境界にあることを固定する。+0x462 / +0x464 / +0x46Cはu16で読むので含めない。 */
TICKBUS_STATIC_ASSERT(((O_SHOTS | SHOT_STRIDE | O_S_POS_X | O_S_POS_Y
                        | O_S_BOX_W | O_S_BOX_H | O_S_ENTRY | O_SHOT_TABLE) & 3u) == 0u,
                      shot_fields_aligned);

/* 危険物リスト（当たり判定の候補の一覧）。`zPlayerBomb = zPlayer + 0x36C`にあり、ゲームが毎フレーム作り直す。
 * 被弾のフック（0x0041E8DA）で受け取るeaxは、このリストの要素のアドレス。
 * 0x0041DA70が`lea 0x4(%edi),%esi`から`add $0x30,%esi`で順に調べ、当たった要素を返す。
 * フックで分かるのはeaxだけなのでどちらのzPlayerの中かで被弾したサイドを決める。
 * 件数（zPlayer+0x1B70）はPlayer::on_tickの末尾0x0041EAF9で0に戻る。
 * そのためtickhook_capture()でも外のプロセスからも読めない。tickhook_speed_reset()で読む。 */
#define O_HIT_LIST              0x36Cu       /* zPlayerBomb */
#define O_HIT_LIST_COUNT        0x1804u      /* 件数。配列のすぐ後ろにある */
#define O_HIT_ELEM_BASE         0x04u        /* 要素 i = zPlayerBomb + 0x04 + i*0x30 */
#define HIT_ELEM_STRIDE         0x30u
#define HIT_ELEM_SLOTS          0x80u        /* 最大128（0x0041DA70の上限） */
/* 配列のすぐ後ろに件数があることを固定する。値を1つだけ書き換えたときに調べる範囲がずれないようにするため。 */
TICKBUS_STATIC_ASSERT(O_HIT_ELEM_BASE + HIT_ELEM_SLOTS * HIT_ELEM_STRIDE
                      == O_HIT_LIST_COUNT, hit_list_span);
/* リスト全体が`ptr_ok(p, PLAYER_SPAN)`で調べる範囲に収まることを固定する。 */
TICKBUS_STATIC_ASSERT(O_HIT_LIST + O_HIT_LIST_COUNT < PLAYER_SPAN, hit_list_in_player);
/* 速度係数と移動方向の角度も同じ範囲に収まることを固定する。 */
TICKBUS_STATIC_ASSERT(O_SPEED_MULT + 4u < PLAYER_SPAN, speed_mult_in_player);
TICKBUS_STATIC_ASSERT(O_MOVE_DIR_ANGLE + 4u < PLAYER_SPAN, move_dir_angle_in_player);
/* 件数の最大値（128）がTICKBUS_HITLIST_COUNT_MASKに収まることを固定する。マスクが足りないと件数の上位のビットが消え、0件に見えることがある。 */
TICKBUS_STATIC_ASSERT(HIT_ELEM_SLOTS <= TICKBUS_HITLIST_COUNT_MASK, hit_list_count_fits);
TICKBUS_STATIC_ASSERT((TICKBUS_HITLIST_COUNT_MASK & TICKBUS_HITLIST_VALID) == 0u,
                      hit_list_count_bits);
/* 座標リングの危険物リストの要素数と同じことを固定する。座標リングの方が少ないと入らない要素を気づかずに捨てる。
 * hitlist_clampedはゲームの件数が128を超えたことを数える値で、この食い違いを見つけるためのものではない。 */
TICKBUS_STATIC_ASSERT(HIT_ELEM_SLOTS == COORDBUS_HITLIST_SLOTS, hit_list_slots_match);

/* リストの要素（0x30バイト）。座標はどの種類の要素にも入っている。
 * 半径が0でなければ円、角度が0でなければ回転した矩形。ゲームの0x0041DB10も0.0f（定数0x0048E314）と比べて分けている。
 * DLLはfloatのビットが0かどうかで調べる。-0.0f（0x80000000）だけはゲームと結果が変わるが、書くのは0x0040F8E0の即値0なので現れない。 */
#define O_HIT_ELEM_X            0x00u        /* zFloat3.x。弾ならzBullet+0xD4Cと同じ値 */
#define O_HIT_ELEM_Y            0x04u        /* zFloat3.y */
#define O_HIT_ELEM_LASER_X      0x0Cu        /* レーザーの始点（回転の中心）のx。レーザーのときだけ有効 */
#define O_HIT_ELEM_LASER_Y      0x10u        /* 同y */
/* 矩形の幅と高さの半分。0x0041D810が0x0041D926の`lea 0x18(%edi),%eax`でアドレスを渡し、矩形の判定で必ず読む。 */
#define O_HIT_ELEM_HALF_X       0x18u
#define O_HIT_ELEM_HALF_Y       0x1Cu
#define O_HIT_ELEM_RADIUS       0x24u        /* != 0 なら円判定（Exアタック） */
#define O_HIT_ELEM_ANGLE        0x28u        /* 0でなければ回転した矩形の判定（レーザー） */
#define O_HIT_ELEM_OBJ          0x2Cu        /* 当たったオブジェクト。弾のときだけ入る */
/* 当たった弾（zBullet）の絵と色。0x00412E0Aと0x00412E15がzEnemyBulletShooterの+0x00と+0x02からコピーする。 */
#define O_BULLET_SPRITE         0x10C0u      /* u16。弾の絵 */
#define O_BULLET_COLOR          0x10C2u      /* u16。弾の色 */
#define BULLET_OBJ_SPAN         0x10C4u      /* zBullet 1個の大きさ。配列の間隔と同じ */

/* EnemyManager / BulletManager */
#define O_ENEMY_TOTAL           0x2AC3ACu
#define O_ENEMY_FAIRY           0x2AC3B0u
#define O_ENEMY_BOSS            0x2AC3B4u    /* C2とC3も数えるのでボスがいるかどうかの判定には使えない */
#define O_ENEMY_CHARGE          0x2AC3B8u
/* CPUが狙う敵（zEnemyへのポインタ）。0x00410824〜0x00410842が、敵の数の4つと一緒に0に戻す。
 *   AI_PRIO   優先して狙う敵。妖精の列の先頭（bit9）/ Shiftで近づいた幽霊（bit12）/ リリーホワイト（bit13）/ ボス（bit10-11が3）
 *   AI_FIRST  最初に見つかった敵。条件はない
 * CPUは0x004051DCでAI_PRIOを調べ、NULLなら0x0040522DでAI_FIRSTを使う。
 * どちらもCPU自身のサイドのEnemyManagerにある。CPUは[Player+0x0C]+0x10でEnemyManagerを読む。
 * Player+0x0Cは自分のサイドのzGameManagerSideなのでA_P1_ENEMY_PTR / A_P2_ENEMY_PTR（0x004A7D90 + side*0x38 + 0x10）と同じになる。
 * Player+0x10は相手のサイド。0x00405562〜0x0040556Bが相手のzero_hit_timerを300と比べている。 */
#define O_ENEMY_AI_PRIO         0x2AC444u  /* ENEMY["ai_target_prio"] */
#define O_ENEMY_AI_FIRST        0x2AC448u  /* ENEMY["ai_target_first"] */
/* 狙う敵から読む範囲。+0x2D74（x）/ +0x2D78（y）/ +0x3380（種別のフラグ）を読むので種別のフラグの終わりまで。
 * 敵1体の大きさより長くすると正しいポインタもptr_ok()が拒否することがある。 */
#define AI_TARGET_SPAN          (O_Z_CAT + 4u)
#define ENEMY_SPAN              0x2AC3C0u

/* 敵の配列。`[EnemyManager] + 0x5758 + i*0x5430`に128体（0x0040F1FF `cmp $0x80,%eax` / 0x0040F7FF `cmp $0x80,%ecx`）。
 * 末尾の0x2A6F58はENEMY_SPANより手前なので`ptr_ok(e, ENEMY_SPAN)`だけで読める。 */
#define O_ENEMIES               0x5758u
#define ENEMY_STRIDE            0x5430u
#define ENEMY_SLOTS             0x80u
TICKBUS_STATIC_ASSERT(O_ENEMIES + ENEMY_SLOTS * ENEMY_STRIDE <= ENEMY_SPAN, enemy_array_span);

/* 敵（zEnemy）のオフセット */
#define O_Z_FLAGS               0x337Cu      /* bit0 = スロットが使用中 */
#define Z_INUSE_BIT             0x0001u
/* 種別のフラグ。bit10-11は1つの数で、0 = 雑魚 / 1 = C2 / 2 = C3 / 3 = ボス。
 * 0x0040BC8Aが`引数 << 10`を書き、0x0040F7D0（find_by_class）が`((cat >> 10) & 3) == n`で探す。
 * 主レコードのpN_boss_typeにはこの数を書く。ビットの取り出し方を読む側と二重に持たないため。 */
#define O_Z_CAT                 0x3380u
#define Z_CAT_SHIFT             10
#define Z_CAT_MASK              3u
/* 種別番号（u8）。敵のスクリプトの命令op138（0x0040A28D）が、引数の下位3バイトを+0x3368 / +0x3369 / +0x336Aに書く。
 * 敵が出たときに0x0040FBA7が3つとも0にする。この番号で決まるもの:
 *   撃破の爆風の大きさ（0x00410413）  0 = 5.0 / 1 = 5.5 / 2 = 6.0 / ほか = 6.25
 *   妖精の当たり判定の大きさ          0 = 青24 / 1 = 赤28 / 2 = 緑32 / 3 = 大36（sub 10だけは26）
 * ゲームは符号付きの1バイトとして読む（0x004103E9 / 0x004112CD / 0x004112EBの`movsbl`）。
 * 値を落とさないように8bitのままkindのbit16-23に入れる。 */
#define O_Z_KIND_IDX            0x3368u
#define Z_CAT_BOSS              3u           /* 代表の敵を選ぶときに最優先にする */
#define O_Z_SUB                 0xA1Cu       /* 実行中のsubの番号（u16）。攻撃の種類を表す */
/* C3が実行するスクリプトの番号（sub）。
 * 種別のフラグだけではC2とC3を区別できない。鈴仙・チルノ・てゐ・メディスン・幽香ではC3も1になる。
 * どのキャラでもC2は0x00441350がsub 0で、C3は0x004413D0がsub 1で出すのでsubで分ける:
 *   ボス = フラグが3
 *   C3   = フラグが1か2でsubが1
 *   C2   = フラグが1か2でsubが0 */
#define Z_SUB_C3                1u
/* pN_enemy_sub_maskの最後のビット。31以上のsubはすべてこのビットにまとめる。subの最大値は測っていない。 */
#define Z_SUB_MASK_TOP          31u
/* スクリプトの呼び出しの深さ（u16）。4バイト境界にない。
 * 4の倍数に丸めてu32で読むと下位に隣の+0x2D28の値が入るので必ずrd16z()で読む。 */
#define O_Z_ECL_DEPTH           0x2D2Au
#define O_Z_HP                  0x2E48u      /* 体力。ボス1400 / C2C3 30 / 雑魚20〜30 */
/* 座標（x / y / z）。敵が消えた後も値が残るので使用中（O_Z_FLAGSのbit0）かどうかを調べてから読む。 */
#define O_Z_POS_X               0x2D74u      /* Z_POS_X */
#define O_Z_POS_Y               0x2D78u      /* Z_POS_Y */
/* CPUが狙う敵から読む範囲が敵1体の大きさに収まることを固定する。 */
TICKBUS_STATIC_ASSERT(AI_TARGET_SPAN <= ENEMY_STRIDE, ai_target_span_fits);
TICKBUS_STATIC_ASSERT(O_Z_POS_X + 4u == O_Z_POS_Y, z_pos_xy_adjacent);
#define O_BULLET_FAIRY          0x25E164u    /* 弾幕系。配列は176個（上限175 + 1） */
#define O_BULLET_RIVAL          0x25E168u    /* その他の攻撃。配列は361個（上限360 + 1） */
#define BULLET_SPAN             0x25E170u

/* 弾の配列。`[BulletManager] + 0x1A900 + i*0x10C4`に537個（0x00414705 `lea 0x1a900(%edi),%esi`）。
 * 弾幕系の176個（上限175 + 1）と、その他の攻撃の361個（上限360 + 1）が続けて並ぶ。
 * 末尾（0x1A900 + 537*0x10C4 = 0x24D424）はレーザーの配列の先頭と一致する。 */
#define O_BULLETS               0x1A900u
#define BULLET_STRIDE           0x10C4u
#define BULLET_SLOTS            537u
#define O_B_POS_X               0x0D4Cu      /* zFloat3.x（当たり判定が使う座標） */
#define O_B_POS_Y               0x0D50u      /* zFloat3.y。zはいつも0.1なので記録しない */
/* 0 = 空き / 1〜5 = 使用中（5は消滅演出）/ 6 = 配列の終端の目印。空きになっても座標は残る。 */
#define O_B_STATE               0x0DBEu
/* 弾がないとみなす2つの値。読む側の判定（`state not in (0, 6)`）と同じにする。
 * 判定が違うと読む側が使用中とみなした弾の座標が0になる。
 * `(st - 1) < 5`にまとめない。7以上の値も使用中として扱うので結果が変わる。 */
#define B_STATE_FREE            0u
#define B_STATE_TERM            6u
/* 弾の絵と色。隣り合うu16なのでu32で1回読むだけで`sprite | color << 16`になる。主レコードのpN_hit_objと同じ形。 */
#define O_B_KIND                O_BULLET_SPRITE
/* 配列全体が`ptr_ok(b, BULLET_SPAN)`で調べる範囲に収まることを固定する。 */
TICKBUS_STATIC_ASSERT(O_BULLETS + BULLET_SLOTS * BULLET_STRIDE <= BULLET_SPAN,
                      bullet_array_span);
/* 絵と色をu32で1回で読めることを固定する。隣り合っていて、どの弾でも4バイト境界にある必要がある。 */
TICKBUS_STATIC_ASSERT(O_BULLET_COLOR == O_BULLET_SPRITE + 2u, bullet_kind_adjacent);
TICKBUS_STATIC_ASSERT(((O_B_KIND | O_BULLETS | BULLET_STRIDE) & 3u) == 0u,
                      bullet_kind_aligned);
/* 座標リングのスロット数と同じことを固定する。違うと座標が別のスロットに入る。 */
TICKBUS_STATIC_ASSERT(BULLET_SLOTS == COORDBUS_BULLET_SLOTS, coord_bullet_slots);
TICKBUS_STATIC_ASSERT(ENEMY_SLOTS == COORDBUS_ENEMY_SLOTS, coord_enemy_slots);

/* 弾の配列は、弾を確保する範囲（プール）2つと終端の目印2つに分かれている。
 * 確保する関数0x00412960と、配列の初期化の命令から分かる:
 *   0〜174    低プール。先頭は`lea 0x1a900(%ecx)`で個数は`cmp $0xaf`（175）
 *   175       終端。`mov %cx,0xd2cba(%edx)`がstateを6にする。確保されない
 *   176〜535  高プール。先頭は`lea 0xd2fc0(%ecx)`で個数は`cmp $0x168`（360）
 *   536       終端。`mov %cx,0x24d11e(%edx)`がstateを6にする。確保されない
 * 高プールの始まりは175ではなく176。
 * 弾の出どころのフックは、プールごとにこの範囲の弾だけを記録する。 */
#define BULLET_POOL_LO_BASE     0u
#define BULLET_POOL_LO_COUNT    175u
#define BULLET_POOL_HI_BASE     176u
#define BULLET_POOL_HI_COUNT    360u
/* 終端2つの位置が、弾を作る関数が比較に使う値（0x0041316E / 0x0041323E）と一致することを固定する。 */
TICKBUS_STATIC_ASSERT(O_BULLETS + 175u * BULLET_STRIDE == 0xD1EFCu, bullet_term_lo);
TICKBUS_STATIC_ASSERT(O_BULLETS + 536u * BULLET_STRIDE == 0x24C360u, bullet_term_hi);
/* 高プールの先頭（`lea 0xd2fc0(%ecx),%ebx`）が176番のスロットと一致することを固定する。 */
TICKBUS_STATIC_ASSERT(O_BULLETS + BULLET_POOL_HI_BASE * BULLET_STRIDE == 0xD2FC0u,
                      bullet_pool_hi_base);
/* 2つのプールと終端2つを合わせると537個になることを固定する。 */
TICKBUS_STATIC_ASSERT(BULLET_POOL_LO_COUNT + 1u + BULLET_POOL_HI_COUNT + 1u == BULLET_SLOTS,
                      bullet_pool_partition);
TICKBUS_STATIC_ASSERT(BULLET_POOL_LO_BASE + BULLET_POOL_LO_COUNT + 1u == BULLET_POOL_HI_BASE,
                      bullet_pool_gap);

/* レーザーの配列。`[BulletManager] + 0x24D424 + i*0x59C`にサイドごとに48個。根拠の命令:
 *   0x00414B4D `lea 0x24d424(%edi),%esi`     先頭
 *   0x00414B53 `movl $0x30,-0xc(%ebp)`       個数（48）
 *   0x00414B60 `mov 0x584(%esi),%eax`と`test`  使用中かどうか（u32）
 *   0x00414F40 `add $0x59c,%esi`             1個の大きさ
 * 弾の配列のすぐ後ろにあり、末尾は弾の数（O_BULLET_FAIRY）に接する。
 * BULLET_SPANの中なので弾と同じptr_ok()で読める。 */
#define O_LASERS                0x24D424u
#define LASER_STRIDE            0x59Cu
#define LASER_SLOTS             48u
/* 0 = 空き / 0以外 = 使用中。弾と違って終端の目印はない。ゲームと同じようにu32で読んで調べる。 */
#define O_L_ALIVE               0x584u
#define L_ALIVE_FREE            0u
/* 始点の座標。レーザーの回転の中心でもある。 */
#define O_L_POS_X               0x548u
#define O_L_POS_Y               0x54Cu
/* 線分の形を決める値（float）。角度 / 軸の上の尾の位置 / 軸の上の頭の位置 / 幅。 */
#define O_L_ANGLE               0x554u
#define O_L_TAIL                0x558u
#define O_L_HEAD                0x55Cu
#define O_L_WIDTH               0x564u
/* 当たるかどうかを決める値。使用中でも、当たり判定に登録されるのは次のときだけ:
 *   phase 0（0x00414D52）  timerが+0x574以上
 *   phase 1（0x00414DEC）  常に登録される
 *   phase 2（0x00414EB7）  timerが+0x580より小さい
 * 比較の関数は0x00401520（`>=`）と0x00401540（`<`）で、どちらも符号付き。
 * timerは+0x588のタイマー（zTimer）の+0x08。DLLは値を書くだけで、当たるかどうかは読む側が決める。 */
#define O_L_TIMER_I             0x590u
#define O_L_GATE0               0x574u
#define O_L_GATE2               0x580u
/* phase（0 / 1 / 2）。1バイトだが隣の+0x599と合わせてu16で読む。分けるのは読む側。 */
#define O_L_PHASE               0x598u
/* 種別。+0x594のtransform_flags（u16）と+0x596の色（u16）をu32で1回で読む。 */
#define O_L_KIND                0x594u
#define O_L_TRANSFORM_FLAGS     0x594u
#define O_L_COLOR               0x596u
/* 配列の末尾が弾の数（O_BULLET_FAIRY）に接することを固定する。 */
TICKBUS_STATIC_ASSERT(O_LASERS + LASER_SLOTS * LASER_STRIDE == O_BULLET_FAIRY,
                      laser_array_end);
/* 配列全体が`ptr_ok(b, BULLET_SPAN)`で調べる範囲に収まることを固定する。 */
TICKBUS_STATIC_ASSERT(O_LASERS + LASER_SLOTS * LASER_STRIDE <= BULLET_SPAN,
                      laser_array_span);
/* transform_flagsと色をu32で1回で読めることを固定する。 */
TICKBUS_STATIC_ASSERT(O_L_COLOR == O_L_TRANSFORM_FLAGS + 2u, laser_kind_adjacent);
TICKBUS_STATIC_ASSERT(((O_L_KIND | O_LASERS | LASER_STRIDE) & 3u) == 0u,
                      laser_kind_aligned);
TICKBUS_STATIC_ASSERT(LASER_SLOTS == COORDBUS_LASER_SLOTS, coord_laser_slots);

/* --- スコアと残機（[p1/p2_stats_ptr]からのオフセット） ---
 * 残機はfloat。スコアは画面に出る値の1/10。
 * SCORE_MIRRORには加点がすぐに入る。SCOREは画面の表示用で、数tickかけて追い付く。 */
#define O_STATS_LIVES           0x00u
#define O_STATS_SCORE           0x04u
#define O_STATS_SCORE_MIRROR    0x08u
#define STATS_SPAN              0x10u

/* --- GUI（[gui_ptr]からのオフセット） --- */
#define O_RESULT_STATE          0x1095Cu     /* GUI["result_state"] */
#define O_RESULT_WINNER         0x10964u     /* GUI["result_winner"] */
#define O_LIFE_BONUS            0x11E88u     /* GUI["life_bonus"] */
#define O_MAX_COMBO_BONUS       0x11E8Cu     /* GUI["max_combo_bonus"] */
#define O_SPELL_ATTACK_BONUS    0x11E90u     /* GUI["spell_attack_bonus"] */
#define O_BOSS_ATTACK_BONUS     0x11E94u     /* GUI["boss_attack_bonus"] */
#define O_BOSS_REVERSAL_BONUS   0x11E98u     /* GUI["boss_reversal_bonus"] */
#define O_REMAINING_PLAYERS_BON 0x11E9Cu     /* GUI["remaining_players_bonus"] */
#define O_CLEAR_BONUS_TOTAL     0x11EA0u     /* GUI["clear_bonus_total"] */
#define GUI_SPAN                0x11EB0u

/* ---------------------------------------------------------------------------
 * DLL内部の実行時状態（宣言はdetour.h）
 * ------------------------------------------------------------------------- */
volatile TickBusHeader *g_tickbus;
volatile CoordBusHeader *g_coordbus;          /* 座標リング。NULLなら座標は記録しない */
volatile unsigned int   g_coord_ticks;
volatile unsigned int   g_coord_skipped;
volatile unsigned int   g_hook_state = TICKBUS_STATE_IDLE;
volatile unsigned int   g_last_error = TICKBUS_ERR_NONE;
volatile unsigned int   g_tick_count;
volatile unsigned int   g_input_ticks;
volatile unsigned int   g_input_poll_ticks;
volatile unsigned int   g_input_hits;
volatile unsigned int   g_hit_ticks;
volatile unsigned int   g_speed_ticks;
volatile unsigned int   g_origin_hits;
volatile unsigned int   g_origin_dropped;
/* 敵の種別番号をkindに入れられなかった回数。kindのbit15以上がすでに使われていた敵を数える。0のはずの値。 */
volatile unsigned int   g_enemy_kind_clash;
/* 弾の出どころのフック4本がすべて設置できたかどうか。
 * 1のときだけレコードのflagsにビットを立てる。読む側はレコードだけを見て、出どころが入っているかを判断できる。 */
volatile unsigned int   g_origin_armed;
/* 撃破の爆風。hits = 記録した回数 / dropped = 記録できずに捨てた回数 / armed = フックを設置できたかどうか。
 * 記録がないときの原因の見分け方:
 *   hitsが増えない      まだ撃破がない
 *   droppedだけ増える   1tickに32個を超えたか、どちらのサイドの敵か分からない
 *   armedが0            フックを設置できていない */
volatile unsigned int   g_blast_hits;
volatile unsigned int   g_blast_dropped;
volatile unsigned int   g_blast_armed;
/* 危険物リスト。専用のフックはなく、速度係数のフック（DETOUR_SITE_SPEED_RESET）で一緒に読む。
 *   armed    そのフックを設置できたかどうか。0なら要素は記録されない
 *   clamped  ゲームの件数が128を超えたので先頭の128個だけを記録した回数
 * 件数は主レコードのpN_hit_list_countにある。 */
volatile unsigned int   g_hitlist_armed;
volatile unsigned int   g_hitlist_clamped;
/* レーザーを作った敵。3つの意味は爆風と同じ。
 * hitsが増えないのはレーザーがないとき。droppedはどちらのサイドか分からないとき（対戦中でないtickも含む）に増える。 */
volatile unsigned int   g_laser_origin_hits;
volatile unsigned int   g_laser_origin_dropped;
volatile unsigned int   g_laser_origin_armed;
/* Exの種類番号。3つの意味は爆風と同じ。
 * hitsが増えないのはExがないとき。droppedはスロットか種類番号が範囲の外のときに増える。0のはずの値。 */
volatile unsigned int   g_ex_type_hits;
volatile unsigned int   g_ex_type_dropped;
volatile unsigned int   g_ex_type_armed;

/* ---------------------------------------------------------------------------
 * メモリの読み取り
 *
 * volatileを付けて読む。付けないとコンパイラが複数の読み取りをSSEの命令にまとめることがある。
 * ------------------------------------------------------------------------- */
static unsigned int rd32(unsigned int addr)
{
    return *(const volatile unsigned int *)(unsigned int *)addr;
}

static unsigned int rd16z(unsigned int addr)
{
    return (unsigned int)*(const volatile unsigned short *)(unsigned short *)addr;
}

/* 1バイトを符号拡張せずに読む。
 * ゲームはzEnemy+0x3368を符号付きで読むが、kindの8bitにはビットのまま入れる。符号の扱いは読む側が決める。 */
static unsigned int rd8z(unsigned int addr)
{
    return (unsigned int)*(const volatile unsigned char *)(unsigned char *)addr;
}

/* ポインタの先のspanバイトを読んでよいかどうか。32bitのユーザー空間に収まり、4バイト境界にあれば1。
 * 拒否できるのはNULLと明らかに壊れた値だけ。 */
static int ptr_ok(unsigned int p, unsigned int span)
{
    if (p < 0x00010000u)          /* NULLページ + 予約領域 */
        return 0;
    if ((p & 3u) != 0u)           /* 整列していないポインタは壊れている */
        return 0;
    if (p > 0x7FFE0000u)          /* 32bitプロセスのユーザ空間上限 */
        return 0;
    if ((0x7FFE0000u - p) < span)
        return 0;
    return 1;
}

/* ---------------------------------------------------------------------------
 * 代表の敵と、種類ごとの数
 *
 * 1サイドの敵は最大128体なのでレコードには代表の1体だけを書く。
 * 種別のフラグの数が大きい敵を選ぶ（3 > 2 > 1）。同じ数なら配列の前にいる敵を選ぶ。
 * C2もC3も1か2のどちらかになるので代表を選ぶときは区別しない。
 * C2・C3・ボスのどれもいなければ代表の値はすべて0になる。
 *
 * 種類ごとの数も数えるのでボスが見つかっても最後まで調べる。
 * ------------------------------------------------------------------------- */
typedef struct BossPick {
    unsigned int type;    /* 0 = なし / 1か2 = C2かC3 / 3 = ボス。C2とC3はsubで分ける */
    unsigned int sub;     /* 実行中のsubの番号。攻撃の種類を表す */
    unsigned int depth;   /* ECLの呼び出しの深さ。0 = 移動か待機 / 1以上 = 攻撃中 */
    unsigned int hp;
    unsigned int n_c2;    /* このサイドにいるC2・C3・ボスの数 */
    unsigned int n_c3;
    unsigned int n_boss;
    /* このサイドにいるすべての敵のsub。bit kが1ならsub kの敵がいる（bit31は31以上）。 */
    unsigned int sub_mask;
    /* 代表の敵の座標（floatのビット）。 */
    unsigned int pos_x;
    unsigned int pos_y;
} BossPick;

static void clear_boss(BossPick *out)
{
    out->type = 0u; out->sub = 0u; out->depth = 0u; out->hp = 0u;
    out->n_c2 = 0u; out->n_c3 = 0u; out->n_boss = 0u;
    out->pos_x = 0u; out->pos_y = 0u; out->sub_mask = 0u;
}

static void pick_boss(unsigned int mgr, BossPick *out)
{
    unsigned int i, best_type = 0u, best_addr = 0u;

    clear_boss(out);
    for (i = 0u; i < ENEMY_SLOTS; i++) {
        unsigned int e = mgr + O_ENEMIES + i * ENEMY_STRIDE;
        unsigned int type, sub;
        /* 敵が消えた後も値は残る。使用中かどうかを調べないと消えたボスのsubを読み続ける。 */
        if ((rd32(e + O_Z_FLAGS) & Z_INUSE_BIT) == 0u)
            continue;
        /* subは雑魚も含めて読む。フラグが0の敵を先に除くと魔理沙のレーザーを撃つ敵のsubが抜けることがある。 */
        sub = rd16z(e + O_Z_SUB);
        out->sub_mask |= 1u << (sub < Z_SUB_MASK_TOP ? sub : Z_SUB_MASK_TOP);
        type = (rd32(e + O_Z_CAT) >> Z_CAT_SHIFT) & Z_CAT_MASK;
        if (type == 0u)
            continue;             /* 雑魚は数えず、代表にもしない（maskには入る） */
        if (type == Z_CAT_BOSS) {
            out->n_boss++;
        } else if (sub == Z_SUB_C3) {
            out->n_c3++;          /* 種別番号ではC2とC3を分けられないのでsubで分ける */
        } else {
            out->n_c2++;
        }
        if (type <= best_type)
            continue;
        best_type = type;
        best_addr = e;
    }
    if (best_type == 0u)
        return;
    out->type  = best_type;
    out->sub   = rd16z(best_addr + O_Z_SUB);
    out->depth = rd16z(best_addr + O_Z_ECL_DEPTH);   /* 4バイトで読むと隣の値が混ざる */
    out->hp    = rd32(best_addr + O_Z_HP);
    out->pos_x = rd32(best_addr + O_Z_POS_X);   /* float */
    out->pos_y = rd32(best_addr + O_Z_POS_Y);
}

/* ---------------------------------------------------------------------------
 * 座標リングへのコピー
 *
 * 弾・敵・レーザー・Ex・自機ショットの座標・種類・状態を、1938スロットのレコードにコピーする。
 * floatはビットのまま書く。丸めるのは保存するとき。
 *
 * 速くするために、状態を先に読んで使用中のスロットだけ残りを読む。大半のスロットは空き。
 * 空きかどうかの判定は読む側と同じ式にする。
 * 空きのスロットも詰めずに同じ位置に書く。詰めると同じ弾の値がtickごとに別の位置へ移り、圧縮が効かなくなる。
 * 空きのスロットには0を書く。書かないとリングを1周する前の値が残り、前の対戦の弾があるように見える。
 * 0を書いても圧縮は効くはず（推定。測っていない）。
 *
 * レコードにはvolatileを付けて書く。コンパイラがループをmemcpyやmemsetに置き換えないようにするため。
 * build.batは、capture.oがこれらの関数を呼んでいないかを調べる。
 * ------------------------------------------------------------------------- */
static void coord_zero_slot(volatile CoordRecord *r, unsigned int s)
{
    r->x[s] = 0u;
    r->y[s] = 0u;
    r->kind[s] = 0u;
    r->state[s] = 0u;
}

/* 空きのレーザー。レーザー専用の8つの値も0にする。残すと前の対戦の形と今の状態が混ざったスロットになる。 */
static void coord_zero_laser(volatile CoordRecord *r, unsigned int s, unsigned int l)
{
    coord_zero_slot(r, s);
    r->laser_angle[l] = 0u;
    r->laser_tail[l] = 0u;
    r->laser_head[l] = 0u;
    r->laser_width[l] = 0u;
    r->laser_timer[l] = 0u;
    r->laser_gate0[l] = 0u;
    r->laser_gate2[l] = 0u;
    r->laser_phase[l] = 0u;
}

/* 空きのEx。Ex専用の3つの値も0にする（理由はレーザーと同じ）。
 * ex_variantは使用中のスロットでも0になることがあるので空きかどうかは必ずstateで調べる。 */
static void coord_zero_ex(volatile CoordRecord *r, unsigned int s, unsigned int e)
{
    coord_zero_slot(r, s);
    r->ex_timer[e] = 0u;
    r->ex_side[e] = 0u;
    r->ex_variant[e] = 0u;
}

/* 空きの自機ショット。判定の幅と高さも0にする（理由はレーザーと同じ）。 */
static void coord_zero_shot(volatile CoordRecord *r, unsigned int s, unsigned int k)
{
    coord_zero_slot(r, s);
    r->shot_w[k] = 0u;
    r->shot_h[k] = 0u;
}

/* ---------------------------------------------------------------------------
 * 弾の出どころの記録
 *
 * 弾（zBullet）にはどこから撃たれたかを表す値がない。
 * そこで弾が作られた瞬間に、弾を作る関数を呼んだ命令（出どころ）をDLLの配列に記録する。
 * 座標リングに書くときに、stateの空いているビットに入れる（ビットの配置はtickbus.hのCOORDBUS_ORIGIN_*）。
 *
 * 撃った敵のポインタでは区別できない。幽霊のペナルティ（0x00410A65）では渡される撃つ設定（shooter）がスタック上の一時的な構造体で、敵の情報がない。
 * 呼び出した命令なら18種類すべてを区別できる。
 * DLLが記録するのは番号（1〜18）だけ。白弾・Ex・ボスなどの意味は読む側の表（BULLET_ORIGIN_SITES）にある。
 * 配列はDLLの変数で、ゲームのメモリには書かない。
 * ------------------------------------------------------------------------- */
/* 敵の中にある、弾を撃つ設定（shooter）の位置（0x0040A3A0 `lea 0x2e74(%edi),%ecx`）。
 * 敵のスクリプトから撃つ弾ならこのアドレスから撃った敵のスロットを計算できる。 */
#define O_ENEMY_SHOOTER         0x2E74u

/* 呼び出しの命令のアドレスを戻りアドレスに直す。どの命令も5バイト（`e8 rel32`）なので5を足す。
 * 表に命令のアドレスを書いて計算で足すのは、手で足すと間違えても気づけないため。 */
#define ORIGIN_RET(call_addr)   ((call_addr) + 5u)

/* 弾を作る関数を呼ぶ命令の一覧。低プール用の`call 0x4130f0`が14個、高プール用の`call 0x4131c0`が4個。
 * 番号は添字 + 1で、0は不明を表す。行末には番号とプール（高 / 低）を書いた。
 * 並べ替えると読む側の名前の表とずれるので足すときは末尾に足す。 */
static const unsigned int k_origin_sites[COORDBUS_ORIGIN_SITE_COUNT] = {
    ORIGIN_RET(0x00408171u),  /*  1高 */
    ORIGIN_RET(0x0040A3AAu),  /*  2高 */
    ORIGIN_RET(0x0040D8FAu),  /*  3低 */
    ORIGIN_RET(0x00410A65u),  /*  4低 */
    ORIGIN_RET(0x0041439Fu),  /*  5低 */
    ORIGIN_RET(0x0044584Bu),  /*  6低 */
    ORIGIN_RET(0x0044588Bu),  /*  7低 */
    ORIGIN_RET(0x004461C2u),  /*  8低 */
    ORIGIN_RET(0x0044663Cu),  /*  9低 */
    ORIGIN_RET(0x0044667Au),  /* 10低 */
    ORIGIN_RET(0x00446AC7u),  /* 11低 */
    ORIGIN_RET(0x0044705Eu),  /* 12低 */
    ORIGIN_RET(0x0044732Bu),  /* 13低 */
    ORIGIN_RET(0x0044AEDCu),  /* 14高 */
    ORIGIN_RET(0x0044B72Bu),  /* 15低 */
    ORIGIN_RET(0x0044B86Bu),  /* 16高 */
    ORIGIN_RET(0x0044BF77u),  /* 17低 */
    ORIGIN_RET(0x0044C5DAu),  /* 18低 */
};
/* 撃った敵が分かる出どころの番号（k_origin_sitesの添字 + 1）。ほかの出どころではshooterが敵の中にない。
 * k_origin_sitesの並びを変えたらここも直す。 */
#define ORIGIN_SITE_ECL_UPDATE  1u   /* 0x00408171 */
#define ORIGIN_SITE_ECL_SHOOT   2u   /* 0x0040A3AA */
TICKBUS_STATIC_ASSERT(ORIGIN_SITE_ECL_UPDATE <= COORDBUS_ORIGIN_SITE_COUNT
                      && ORIGIN_SITE_ECL_SHOOT <= COORDBUS_ORIGIN_SITE_COUNT,
                      origin_ecl_ids);

/* 弾のスロットごとの出どころ。
 * volatileは外さない。外すと-O2が0で埋めるループをmemsetの呼び出しに置き換え、build.batの検査でエラーになる。 */
static volatile unsigned short g_bullet_origin[2][BULLET_SLOTS];
/* 両サイドのBulletManagerとEnemyManager。弾や敵がどちらのサイドのものかを調べるのに使う。
 * tickhook_capture()が毎tick読んで検証した値を入れる。
 * フックの中でゲームの変数を読み直さないのは、検査（gathertest）が偽の値に差し替えられるようにするためでもある。 */
static unsigned int g_side_bullet_mgr[2];
static unsigned int g_side_enemy_mgr[2];
/* 弾を確保できなかった直後なら1。
 * 空きがないと確保の関数は番兵ではなくプールの先頭にある使用中の弾を返す。初期化（0x00412B6C）も通らないので中身は元の弾のまま。
 * 気づかずに記録すると0番か176番の弾の出どころを間違った値で上書きする。
 * 空きがないときのreturnに置いたフックが1にする。直後に必ず動くtickhook_bullet_lo / _hiが、何も記録せずに0に戻す。
 * ゲームのメインスレッドだけが使うのでvolatileもメモリバリアも要らない。 */
static int g_alloc_failed;

/* 戻りアドレスに対応する出どころの番号（1〜18）。表にないアドレスなら0。 */
static unsigned int origin_site_id(unsigned int ret_addr)
{
    unsigned int i;
    for (i = 0u; i < COORDBUS_ORIGIN_SITE_COUNT; i++) {
        if (k_origin_sites[i] == ret_addr)
            return i + 1u;
    }
    return 0u;
}

/* shooterのアドレスから撃った敵のスロット番号 + 1を計算する。敵の配列の中でないか、EnemyManagerが不明なら0。
 * 1を足すのは、0番の敵と不明を区別するため。 */
static unsigned int origin_enemy_slot(unsigned int side, unsigned int shooter)
{
    unsigned int base = g_side_enemy_mgr[side];
    unsigned int off, idx;

    if (!base || shooter < O_ENEMY_SHOOTER)
        return 0u;
    off = (shooter - O_ENEMY_SHOOTER) - (base + O_ENEMIES);
    idx = off / ENEMY_STRIDE;
    /* 範囲を先に調べる。idxが大きいままだと掛け算があふれる。 */
    if (idx >= ENEMY_SLOTS || idx * ENEMY_STRIDE != off)
        return 0u;
    return idx + 1u;
}

/* 弾の出どころを記録する。pool_baseとpool_countはプールの範囲。
 * frameは弾を作る関数のebp。[frame+4] = 呼び出し元への戻りアドレス / [frame-4] = BulletManager。 */
static void bullet_origin_record(unsigned int bullet_ptr, unsigned int shooter,
                                 unsigned int frame, unsigned int pool_base,
                                 unsigned int pool_count)
{
    unsigned int mgr, off, slot, side, site, word;

    /* 返ってきたのは前からある別の弾なので記録しない。どの分岐でも必ず0に戻るように最初に調べる。 */
    if (g_alloc_failed) {
        g_alloc_failed = 0;
        g_origin_dropped++;
        return;
    }
    mgr = rd32(frame - 4u);
    if (!mgr) {
        g_origin_dropped++;
        return;
    }
    if (mgr == g_side_bullet_mgr[0])
        side = 0u;
    else if (mgr == g_side_bullet_mgr[1])
        side = 1u;
    else {
        /* 対戦中でないか、tickhook_capture()がまだ動いていない。どちらのサイドか決められない。 */
        g_origin_dropped++;
        return;
    }
    off  = bullet_ptr - (mgr + O_BULLETS);
    slot = off / BULLET_STRIDE;
    if (slot < pool_base || slot >= pool_base + pool_count
            || slot * BULLET_STRIDE != off) {
        g_origin_dropped++;
        return;
    }
    site = origin_site_id(rd32(frame + 4u));
    word = site << COORDBUS_ORIGIN_SITE_SHIFT;
    /* この2つ以外のshooterは敵の中にない。計算すると偶然どれかの敵と一致することがあるので計算しない。 */
    if (site == ORIGIN_SITE_ECL_UPDATE || site == ORIGIN_SITE_ECL_SHOOT)
        word |= origin_enemy_slot(side, shooter) << COORDBUS_ORIGIN_ENEMY_SHIFT;
    /* 出どころが不明なときも0を書く。書かないと前にこのスロットにあった弾の出どころが残る。 */
    g_bullet_origin[side][slot] = (unsigned short)word;
    g_origin_hits++;
}

void tickhook_bullet_lo(unsigned int bullet_ptr, unsigned int shooter, unsigned int frame)
{
    bullet_origin_record(bullet_ptr, shooter, frame,
                         BULLET_POOL_LO_BASE, BULLET_POOL_LO_COUNT);
}

void tickhook_bullet_hi(unsigned int bullet_ptr, unsigned int shooter, unsigned int frame)
{
    bullet_origin_record(bullet_ptr, shooter, frame,
                         BULLET_POOL_HI_BASE, BULLET_POOL_HI_COUNT);
}

void tickhook_alloc_fail(void)
{
    g_alloc_failed = 1;
}

static void clear_bullet_origin_side(unsigned int side)
{
    unsigned int i;
    for (i = 0u; i < BULLET_SLOTS; i++)
        g_bullet_origin[side][i] = 0u;
}

void tickhook_reset_bullet_origin(void)
{
    unsigned int side;
    for (side = 0u; side < 2u; side++) {
        clear_bullet_origin_side(side);
        g_side_bullet_mgr[side] = 0u;
        g_side_enemy_mgr[side] = 0u;
    }
    g_alloc_failed = 0;
    g_origin_hits = 0u;
    g_origin_dropped = 0u;
}

/* ---------------------------------------------------------------------------
 * 撃破の爆風の記録
 *
 * 爆風を作るのは0x0041D110だけで、それを呼ぶのも0x004104AFの1か所だけ。爆風が出ない撃破はそこを通らない。
 * この関数の先頭にフックを置けば、実際に出た爆風だけを記録できる。
 * リリー・幽霊・ボスのリバーサル・攻撃を終えて消えるボスなど、爆風が出るかどうかの条件をDLLで判定しなくてよい。
 *
 * 座標リングの敵からは分からない。倒されたフレームの終わりには敵のスロットが空いている。
 * 弾の出どころは弾が消えるまで残すが、爆風はそのtickの分をレコードに書いたら空にする。
 * 配列はDLLの変数で、ゲームのメモリには書かない。
 * ------------------------------------------------------------------------- */
/* 爆風の中心として渡される座標の位置（0x0041039B `lea 0x2dd4(%esi),%edi`）。座標リングに書く敵の座標（+0x2D74）とは別の値。
 * 渡されたアドレスがこの位置だったかどうかをCOORDBUS_BLAST_POS_OKに残す。0なら想定と違う場所の座標を記録している。 */
#define O_Z_BLAST_POS           0x2DD4u
TICKBUS_STATIC_ASSERT(O_Z_BLAST_POS + 8u <= ENEMY_STRIDE, blast_pos_in_enemy);

/* このtickに出た爆風。volatileは外さない（理由はg_bullet_originと同じ）。 */
static volatile unsigned int g_blast_x[COORDBUS_BLAST_SLOTS];
static volatile unsigned int g_blast_y[COORDBUS_BLAST_SLOTS];
static volatile unsigned int g_blast_kind[COORDBUS_BLAST_SLOTS];
static volatile unsigned int g_blast_word[COORDBUS_BLAST_SLOTS];
/* このtickに記録した爆風の数（0〜COORDBUS_BLAST_SLOTS）。ゲームのメインスレッドだけが使うのでvolatileは要らない。 */
static unsigned int g_blast_count;

/* ---------------------------------------------------------------------------
 * 危険物リスト（当たり判定の候補の一覧）の要素の記録
 *
 * ゲームはPlayer::on_tickの末尾で件数（zPlayer+0x1B70）を0に戻す:
 *   41eae0  call 0x41ba80             ; tickhook_speed_reset()はこの先頭で動く
 *   41eaf9  movl $0x0,0x1b70(%esi)    ; 件数を0に戻す
 * tickhook_capture()が動くときには必ず0件なのでtickhook_speed_reset()で件数と要素を一緒に読み、次のtickのレコードに書く。
 * リストを作る0x0040F8E0（弾と敵の処理）と、CPUの弾避けがリストを読む0x0041D810は、どちらもこれより前に動く。
 * そのため記録されるのは、そのtickにCPUが見たリストと同じものになる。
 *
 * 要素は登録順に前から詰まっている。0に戻るのは件数だけで、件数より後ろには前のフレームの要素が残っている。
 * 配列は前半（0〜127）が1Pで後半（128〜255）が2P。
 * volatileは外さない（理由はg_bullet_originと同じ）。
 * ------------------------------------------------------------------------- */
static volatile unsigned int g_hl_x[COORDBUS_HITLIST_TOTAL];
static volatile unsigned int g_hl_y[COORDBUS_HITLIST_TOTAL];
static volatile unsigned int g_hl_pivot_x[COORDBUS_HITLIST_TOTAL];
static volatile unsigned int g_hl_pivot_y[COORDBUS_HITLIST_TOTAL];
static volatile unsigned int g_hl_half_x[COORDBUS_HITLIST_TOTAL];
static volatile unsigned int g_hl_half_y[COORDBUS_HITLIST_TOTAL];
static volatile unsigned int g_hl_radius[COORDBUS_HITLIST_TOTAL];
static volatile unsigned int g_hl_angle[COORDBUS_HITLIST_TOTAL];
/* サイドごとの、このtickにコピーした要素の数。0 = なし。tickhook_capture()が毎回0に戻す。 */
static unsigned int g_hl_count[2];

/* 危険物リストの要素をレコードに書く。件数より後ろは0で埋める。
 * 件数を引数で受け取るのは、tickhook_capture()がg_hl_countを先に0に戻しているため。
 * baseはサイドの先頭（0かCOORDBUS_HITLIST_SLOTS）。 */
static void coord_write_hitlist(volatile CoordRecord *r, unsigned int base,
                                unsigned int count)
{
    unsigned int i, k;
    for (i = 0u; i < COORDBUS_HITLIST_SLOTS; i++) {
        k = base + i;
        if (i < count) {
            r->hitlist_x[k]       = g_hl_x[k];
            r->hitlist_y[k]       = g_hl_y[k];
            r->hitlist_pivot_x[k] = g_hl_pivot_x[k];
            r->hitlist_pivot_y[k] = g_hl_pivot_y[k];
            r->hitlist_half_x[k]  = g_hl_half_x[k];
            r->hitlist_half_y[k]  = g_hl_half_y[k];
            r->hitlist_radius[k]  = g_hl_radius[k];
            r->hitlist_angle[k]   = g_hl_angle[k];
        } else {
            r->hitlist_x[k]       = 0u;
            r->hitlist_y[k]       = 0u;
            r->hitlist_pivot_x[k] = 0u;
            r->hitlist_pivot_y[k] = 0u;
            r->hitlist_half_x[k]  = 0u;
            r->hitlist_half_y[k]  = 0u;
            r->hitlist_radius[k]  = 0u;
            r->hitlist_angle[k]   = 0u;
        }
    }
}

/* 危険物リストの要素をDLLの配列にコピーする。戻り値はコピーした件数。
 * player_ptrは、呼び出し元が1Pか2PのzPlayerと一致することを調べた値。
 * 128個を超えたら先頭の128個だけをコピーし、g_hitlist_clampedを増やす。ゲームの上限も128（0x0041DA70）なので起きないはず。 */
static unsigned int coord_gather_hitlist(unsigned int player_ptr, unsigned int side,
                                         unsigned int count)
{
    unsigned int i, elem = player_ptr + O_HIT_LIST + O_HIT_ELEM_BASE;
    unsigned int base = side * COORDBUS_HITLIST_SLOTS;
    if (count > COORDBUS_HITLIST_SLOTS) {
        count = COORDBUS_HITLIST_SLOTS;
        g_hitlist_clamped++;
    }
    for (i = 0u; i < count; i++, elem += HIT_ELEM_STRIDE) {
        g_hl_x[base + i]       = rd32(elem + O_HIT_ELEM_X);
        g_hl_y[base + i]       = rd32(elem + O_HIT_ELEM_Y);
        /* 始点を書くのはレーザーの登録（0x00412830）だけ。ほかの要素（角度が0）には前のフレームの値が残っている。
         * そのまま書き、読む側が角度を見て使うかを決める。 */
        g_hl_pivot_x[base + i] = rd32(elem + O_HIT_ELEM_LASER_X);
        g_hl_pivot_y[base + i] = rd32(elem + O_HIT_ELEM_LASER_Y);
        g_hl_half_x[base + i]  = rd32(elem + O_HIT_ELEM_HALF_X);
        g_hl_half_y[base + i]  = rd32(elem + O_HIT_ELEM_HALF_Y);
        g_hl_radius[base + i]  = rd32(elem + O_HIT_ELEM_RADIUS);
        g_hl_angle[base + i]   = rd32(elem + O_HIT_ELEM_ANGLE);
    }
    return count;
}

void tickhook_reset_hitlist(void)
{
    unsigned int i;
    for (i = 0u; i < COORDBUS_HITLIST_TOTAL; i++) {
        g_hl_x[i] = 0u;
        g_hl_y[i] = 0u;
        g_hl_pivot_x[i] = 0u;
        g_hl_pivot_y[i] = 0u;
        g_hl_half_x[i] = 0u;
        g_hl_half_y[i] = 0u;
        g_hl_radius[i] = 0u;
        g_hl_angle[i] = 0u;
    }
    g_hl_count[0] = 0u;
    g_hl_count[1] = 0u;
    g_hitlist_clamped = 0u;
}

/* 敵のポインタからスロット番号 + 1を計算する。このサイドの敵でなければ0。1を足す理由はorigin_enemy_slotと同じ。 */
static unsigned int blast_enemy_slot(unsigned int side, unsigned int enemy)
{
    unsigned int base = g_side_enemy_mgr[side];
    unsigned int off, idx;

    if (!base)
        return 0u;
    base += O_ENEMIES;
    if (enemy < base)
        return 0u;
    off = enemy - base;
    idx = off / ENEMY_STRIDE;
    /* 範囲を先に調べる。idxが大きいままだと掛け算があふれる。 */
    if (idx >= ENEMY_SLOTS || idx * ENEMY_STRIDE != off)
        return 0u;
    return idx + 1u;
}

void tickhook_enemy_blast(unsigned int enemy_ptr, unsigned int pos_ptr)
{
    unsigned int side, slot = 0u, word;

    /* いっぱいのときは記録済みの爆風を上書きせずに新しい方を捨てて数える。 */
    if (g_blast_count >= COORDBUS_BLAST_SLOTS) {
        g_blast_dropped++;
        return;
    }
    if (!ptr_ok(pos_ptr, 8u) || !ptr_ok(enemy_ptr, O_Z_CAT + 4u)) {
        g_blast_dropped++;
        return;
    }
    /* どちらのサイドの敵かを調べる。対戦中でないかtickhook_capture()がまだ動いていなければ決められないので捨てる。 */
    for (side = 0u; side < 2u; side++) {
        slot = blast_enemy_slot(side, enemy_ptr);
        if (slot)
            break;
    }
    if (!slot) {
        g_blast_dropped++;
        return;
    }
    word = COORDBUS_BLAST_PRESENT
         | ((side & COORDBUS_BLAST_SIDE_MASK) << COORDBUS_BLAST_SIDE_SHIFT)
         | ((slot & COORDBUS_BLAST_ENEMY_MASK) << COORDBUS_BLAST_ENEMY_SHIFT)
         | ((rd8z(enemy_ptr + O_Z_KIND_IDX) & COORDBUS_BLAST_IDX_MASK)
            << COORDBUS_BLAST_IDX_SHIFT);
    /* 座標の位置が想定と違ってもビットを0にするだけで記録は残す。捨てると爆風が出なかったときと区別できない。 */
    if (pos_ptr == enemy_ptr + O_Z_BLAST_POS)
        word |= COORDBUS_BLAST_POS_OK;

    g_blast_x[g_blast_count] = rd32(pos_ptr);
    g_blast_y[g_blast_count] = rd32(pos_ptr + 4u);
    /* 倒される直前の種別のフラグ。同じフレームで敵のスロットが空くので座標リングには残らない。 */
    g_blast_kind[g_blast_count] = rd32(enemy_ptr + O_Z_CAT);
    g_blast_word[g_blast_count] = word;
    g_blast_count++;
    g_blast_hits++;
}

/* 爆風をレコードに書く。残りは0で埋める。
 * 件数を引数で受け取る理由はcoord_write_hitlistと同じ。
 * フックが終わるまでゲームのコードは動かないので件数だけを渡せば配列の中身は変わらない。 */
static void coord_write_blasts(volatile CoordRecord *r, unsigned int count)
{
    unsigned int i;
    for (i = 0u; i < COORDBUS_BLAST_SLOTS; i++) {
        if (i < count) {
            r->blast_x[i]    = g_blast_x[i];
            r->blast_y[i]    = g_blast_y[i];
            r->blast_kind[i] = g_blast_kind[i];
            r->blast_word[i] = g_blast_word[i];
        } else {
            r->blast_x[i]    = 0u;
            r->blast_y[i]    = 0u;
            r->blast_kind[i] = 0u;
            r->blast_word[i] = 0u;   /* PRESENTのビットも0になるので空きと分かる */
        }
    }
}

void tickhook_reset_enemy_blast(void)
{
    unsigned int i;
    for (i = 0u; i < COORDBUS_BLAST_SLOTS; i++) {
        g_blast_x[i] = 0u;
        g_blast_y[i] = 0u;
        g_blast_kind[i] = 0u;
        g_blast_word[i] = 0u;
    }
    g_blast_count = 0u;
    g_blast_hits = 0u;
    g_blast_dropped = 0u;
}

/* ---------------------------------------------------------------------------
 * レーザーを作った敵の記録
 *
 * レーザーを作る関数0x00413290を呼ぶのは0x0040A58Fの1か所だけなので弾のように呼び出した命令では区別できない。
 * 作った敵のスロットと、その敵が実行しているsubを記録する。座標リングに書くときにstateの空いているビットに入れるのは弾と同じ。
 *
 * フックは、使用中の印を書く`movl $1,+0x584(%esi)`（10バイト）に置く。
 * そのときのesiは新しいレーザー、ediは撃つ設定（敵 + 0x30C4）。
 * 撃つ設定は0x0040A41Fの`lea 0x30c4(%edi),%esi`で決まり、0x0040A579の`push %esi`で渡される。
 * 配列はDLLの変数で、ゲームのメモリには書かない。
 * ------------------------------------------------------------------------- */
/* 敵の中にある、レーザーを撃つ設定の位置。弾の設定（O_ENEMY_SHOOTER）とは別にある。 */
#define O_ENEMY_LASER_CFG   0x30C4u
TICKBUS_STATIC_ASSERT(O_ENEMY_LASER_CFG < ENEMY_STRIDE, laser_cfg_in_enemy);

/* レーザーのスロット（サイドごとに0〜47）ごとの、作った敵とsub。volatileは外さない（理由はg_bullet_originと同じ）。 */
static volatile unsigned short g_laser_origin[2][LASER_SLOTS];

static void clear_laser_origin_side(unsigned int side)
{
    unsigned int i;
    for (i = 0u; i < LASER_SLOTS; i++)
        g_laser_origin[side][i] = 0u;
}

void tickhook_reset_laser_origin(void)
{
    unsigned int side;
    for (side = 0u; side < 2u; side++)
        clear_laser_origin_side(side);
    g_laser_origin_hits = 0u;
    g_laser_origin_dropped = 0u;
}

/* レーザーを作った敵を記録する。どちらのBulletManagerのレーザーの配列にあるかでサイドを決める。
 * どちらにもなければ捨てる（対戦中でないtickも含む）。 */
void tickhook_laser_born(unsigned int laser_ptr, unsigned int shooter_cfg)
{
    unsigned int side, lbase, loff, lidx = 0u;
    unsigned int word = 0u;

    for (side = 0u; side < 2u; side++) {
        unsigned int mgr = g_side_bullet_mgr[side];
        if (!mgr)
            continue;
        lbase = mgr + O_LASERS;
        if (laser_ptr < lbase)
            continue;
        loff = laser_ptr - lbase;
        lidx = loff / LASER_STRIDE;
        if (lidx < LASER_SLOTS && lidx * LASER_STRIDE == loff)
            break;
    }
    if (side >= 2u) {
        g_laser_origin_dropped++;
        return;
    }

    /* 作った敵は同じサイドのEnemyManagerにいるとみなす。
     * 敵の配列の中でないかEnemyManagerが不明なら敵もsubも0（不明）を書く。その場合もhitsを増やす。 */
    {
        unsigned int ebase = g_side_enemy_mgr[side];
        if (ebase && shooter_cfg >= O_ENEMY_LASER_CFG) {
            unsigned int eoff = (shooter_cfg - O_ENEMY_LASER_CFG) - (ebase + O_ENEMIES);
            unsigned int eidx = eoff / ENEMY_STRIDE;
            if (eidx < ENEMY_SLOTS && eidx * ENEMY_STRIDE == eoff) {
                unsigned int enemy_ptr = ebase + O_ENEMIES + eidx * ENEMY_STRIDE;
                unsigned int sub = rd16z(enemy_ptr + O_Z_SUB);
                unsigned int sub_word = (sub >= COORDBUS_LASER_ORIGIN_SUB_CAP)
                                       ? COORDBUS_LASER_ORIGIN_SUB_MASK : sub + 1u;
                word = (sub_word << COORDBUS_LASER_ORIGIN_SUB_SHIFT)
                     | ((eidx + 1u) << COORDBUS_LASER_ORIGIN_ENEMY_SHIFT);
            }
        }
    }
    g_laser_origin[side][lidx] = (unsigned short)word;
    g_laser_origin_hits++;
}

/* ---------------------------------------------------------------------------
 * Exの種類番号の記録
 *
 * 種類番号はExを作る関数0x004151F0の第1引数。キャラのExとボスの攻撃を区別できる唯一の値になる。
 * Exのスロットには残らないので作られた瞬間に記録する。配列はDLLの変数で、ゲームのメモリには書かない。
 * ------------------------------------------------------------------------- */
/* Exを作る関数のebpから見た位置。0x004151FD `mov %ecx,-0x4(%ebp)` / 0x004152BB `mov 0x8(%ebp),%edi` */
#define O_EX_FRAME_MANAGER  4u    /* ebp - 4 = zExAttackManager */
#define O_EX_FRAME_TYPE     8u    /* ebp + 8 = 種類番号 */

/* Exのスロット（0〜255）ごとの種類番号 + 1。0 = 不明。volatileは外さない（理由はg_bullet_originと同じ）。 */
static volatile unsigned char g_ex_type[EX_ITEM_SCAN];

static void clear_ex_type(void)
{
    unsigned int i;
    for (i = 0u; i < EX_ITEM_SCAN; i++)
        g_ex_type[i] = 0u;
}

void tickhook_reset_ex_type(void)
{
    clear_ex_type();
    g_ex_type_hits = 0u;
    g_ex_type_dropped = 0u;
}

/* Exの種類番号を記録する。zExAttackManagerはフックした関数のフレームから読む。
 * 前のtickに読んだアドレスを使わないのでマッチの最初のtickに出たExも記録できる。 */
void tickhook_ex_born(unsigned int item_ptr, unsigned int frame)
{
    unsigned int base = rd32(frame - O_EX_FRAME_MANAGER) + O_EX_ARRAY;
    unsigned int type = rd32(frame + O_EX_FRAME_TYPE);
    unsigned int off = item_ptr - base;
    unsigned int idx = off / EX_ITEM_SIZE;

    if (item_ptr < base || idx >= EX_ITEM_SCAN || idx * EX_ITEM_SIZE != off) {
        g_ex_type_dropped++;
        return;
    }
    if (type >= COORDBUS_EX_TYPE_COUNT) {
        /* 前にこのスロットにあったExの番号を残さない */
        g_ex_type[idx] = 0u;
        g_ex_type_dropped++;
        return;
    }
    g_ex_type[idx] = (unsigned char)(type + 1u);
    g_ex_type_hits++;
}

static void coord_gather_bullets(unsigned int mgr, volatile CoordRecord *r,
                                 unsigned int base, unsigned int side)
{
    unsigned int i, p = mgr + O_BULLETS;
    for (i = 0u; i < BULLET_SLOTS; i++, p += BULLET_STRIDE) {
        /* 状態を先に読む。空きならここで終わるので読むキャッシュラインが3本（+0xD4C / +0xDBE / +0x10C0）から1本に減る。 */
        unsigned int st = rd16z(p + O_B_STATE);
        if (st == B_STATE_FREE || st == B_STATE_TERM) {
            coord_zero_slot(r, base + i);
            /* 出どころの記録も消す。スロットが空きから使用中に変わるのは0x00412960を通ったときだけなので次の弾の出どころは改めて記録される。 */
            g_bullet_origin[side][i] = 0u;
            continue;
        }
        r->x[base + i] = rd32(p + O_B_POS_X);
        r->y[base + i] = rd32(p + O_B_POS_Y);
        /* 絵と色をu32で1回で読む。 */
        r->kind[base + i] = rd32(p + O_B_KIND);
        /* 下位3bitは弾の状態のまま残し、空いているbit3以上に出どころを入れる。
         * 読む側は`state & COORDBUS_STATE_ALIVE_MASK`で状態を取り出す。
         * フックを設置できなかったときは出どころが0のままなのでstateはゲームの値と同じになる。 */
        r->state[base + i] = (unsigned short)(st | g_bullet_origin[side][i]);
    }
}

/* 敵の座標・種別・状態をコピーする。戻り値は種別番号を入れられなかった敵の数（普段は0）。
 * kindには種別のフラグ（+0x3380）を書き、空いているbit16-23に種別番号（+0x3368）を入れる。今までに使われていたのはbit14まで（`0x00007EC0`）。
 * bit15以上が使われている敵がいたら種別番号を入れずにフラグだけを書いて数える。
 * 呼び出し元はその数が0でなければflagsのCOORDBUS_FLAG_ENEMY_KIND_CLASHを立てる。読む側はそのレコードの種別番号を1体も使わない。 */
static unsigned int coord_gather_enemies(unsigned int mgr, volatile CoordRecord *r,
                                         unsigned int base)
{
    unsigned int clash = 0u;
    unsigned int i, p = mgr + O_ENEMIES;
    for (i = 0u; i < ENEMY_SLOTS; i++, p += ENEMY_STRIDE) {
        /* 使用中かどうかは+0x337Cのbit0で調べる。隣の+0x3380は種別のフラグなので取り違えないこと。 */
        unsigned int st = rd16z(p + O_Z_FLAGS);
        if ((st & Z_INUSE_BIT) == 0u) {
            coord_zero_slot(r, base + i);
            continue;
        }
        r->x[base + i] = rd32(p + O_Z_POS_X);
        r->y[base + i] = rd32(p + O_Z_POS_Y);
        /* 種別のフラグをそのまま書く。敵の種類はこの値だけで分かる:
         *   幽霊 = bit6-8 / リリーホワイト = bit13 / ボス = bit10-11 / 妖精 = `(cat & 0x4DC0) == 0`
         * 種類に直すのは読む側。ここで直すとbit9やbit12が失われるうえに、フックの中の計算も増える。
         * 代表の1体だけを書くpN_boss_typeは、逆にDLLで直した数を書く。 */
        {
            unsigned int cat = rd32(p + O_Z_CAT);
            if (cat & COORDBUS_ENEMY_KIND_CLASH_MASK) {
                /* 種別番号を入れるとフラグが壊れるのでフラグだけを書く。 */
                clash++;
                r->kind[base + i] = cat;
            } else {
                r->kind[base + i] = cat
                    | ((rd8z(p + O_Z_KIND_IDX) & COORDBUS_ENEMY_KIND_IDX_MASK)
                       << COORDBUS_ENEMY_KIND_IDX_SHIFT);
            }
        }
        /* +0x337Cの下位16bitをそのまま書く。bit0以外も残す。 */
        r->state[base + i] = (unsigned short)st;
    }
    return clash;
}

/* 自機ショットの座標・種類・当たり判定の大きさ・状態をコピーする。
 * 生存（1）だけでなく命中後の消滅演出（2）も書く。
 * 2は当たり判定の0x0041FE5Aが当たった瞬間に書く値で、ショットが何に当たったかを調べるのに使う。
 * 敵に当たるのは生存のショットだけ（0x0041FD40 `cmp $0x1`）なので区別が要るときは読む側がstateで分ける。
 *
 * kindに入れるのはスプライト番号・挙動の種類・ショットの定義の位置（定義の表の先頭からu32で何個目か）。
 * 表のアドレスが0か、位置が12bitに収まらなければ0（不明）にする。
 *
 * baseは共通の値（x / y / kind / state）の先頭。kbaseは自機ショット専用の値の先頭（1P = 0 / 2P = 128）。 */
static void coord_gather_shots(unsigned int player, volatile CoordRecord *r,
                               unsigned int base, unsigned int kbase)
{
    unsigned int i, p = player + O_SHOTS;
    unsigned int table = rd32(player + O_SHOT_TABLE);
    for (i = 0u; i < SHOT_SLOTS; i++, p += SHOT_STRIDE) {
        unsigned int st = rd16z(p + O_S_STATE);
        unsigned int entry, off, kind;
        if (st == S_STATE_FREE) {
            coord_zero_shot(r, base + i, kbase + i);
            continue;
        }
        r->x[base + i] = rd32(p + O_S_POS_X);
        r->y[base + i] = rd32(p + O_S_POS_Y);
        kind = rd16z(p + O_S_SPRITE) & COORDBUS_SHOT_KIND_SPRITE_MASK;
        kind |= (rd16z(p + O_S_BEHAV) & COORDBUS_SHOT_KIND_BEHAV_MASK)
                << COORDBUS_SHOT_KIND_BEHAV_SHIFT;
        /* 通常ショットかC1かを見分けられるのはこの値だけ。境目はキャラごとに違うので読む側がキャラごとの表で調べる。 */
        entry = rd32(p + O_S_ENTRY);
        if (table && entry > table) {
            off = (entry - table) >> 2;
            if (off <= COORDBUS_SHOT_KIND_ENTRY_MASK)
                kind |= off << COORDBUS_SHOT_KIND_ENTRY_SHIFT;
        }
        r->kind[base + i] = kind;
        /* 当たり判定の幅と高さ。 */
        r->shot_w[kbase + i] = rd32(p + O_S_BOX_W);
        r->shot_h[kbase + i] = rd32(p + O_S_BOX_H);
        /* 値は0 / 1 / 2だけなのでu16にしても変わらない。 */
        r->state[base + i] = (unsigned short)st;
    }
}

/* レーザーの座標・種別・形・状態をコピーする。
 * 当たるかどうかは判定せず、判定に使う値（timer / gate0 / gate2 / phase）をそのまま書く。
 *
 * baseは共通の値（x / y / kind / state）の先頭。lbaseはレーザー専用の値の先頭（1P = 0 / 2P = 48）。
 * side（0 = 1P / 1 = 2P）は、作った敵の記録を読むのに使う。 */
static void coord_gather_lasers(unsigned int mgr, volatile CoordRecord *r,
                                unsigned int base, unsigned int lbase,
                                unsigned int side)
{
    unsigned int i, p = mgr + O_LASERS;
    for (i = 0u; i < LASER_SLOTS; i++, p += LASER_STRIDE) {
        /* ゲーム（0x00414B60）と同じようにu32の全体で調べる。 */
        unsigned int st = rd32(p + O_L_ALIVE);
        if (st == L_ALIVE_FREE) {
            coord_zero_laser(r, base + i, lbase + i);
            /* 作った敵の記録も消す。スロットが空きから使用中に変わるのはフックのある0x00413366を通ったときだけなので次のレーザーの分は改めて記録される。 */
            g_laser_origin[side][i] = 0u;
            continue;
        }
        r->x[base + i] = rd32(p + O_L_POS_X);
        r->y[base + i] = rd32(p + O_L_POS_Y);
        r->kind[base + i] = rd32(p + O_L_KIND);
        r->laser_angle[lbase + i] = rd32(p + O_L_ANGLE);
        r->laser_tail[lbase + i]  = rd32(p + O_L_TAIL);
        r->laser_head[lbase + i]  = rd32(p + O_L_HEAD);
        r->laser_width[lbase + i] = rd32(p + O_L_WIDTH);
        r->laser_timer[lbase + i] = rd32(p + O_L_TIMER_I);
        r->laser_gate0[lbase + i] = rd32(p + O_L_GATE0);
        r->laser_gate2[lbase + i] = rd32(p + O_L_GATE2);
        r->laser_phase[lbase + i] = rd16z(p + O_L_PHASE);
        /* 今までに現れた値は0と1だけなのでu16にする。bit3以上に作った敵を入れるのは弾の出どころと同じ。 */
        r->state[base + i] = (unsigned short)(st | g_laser_origin[side][i]);
    }
}

/* Exの座標・種類・経過フレーム・撃ったサイド・状態をコピーする。
 * 配列は1Pと2Pで共通の1本で、前から探して空いていたスロットに入る（0x00415256）。撃ったサイドはex_sideに書く。
 * サイドごとに詰め直さない。詰め直すと同じExがtickごとに別のスロットへ移り、同じExだと分からなくなるうえに圧縮も効かない。
 *
 * baseは共通の値（x / y / kind / state）の先頭。ebaseはEx専用の値の先頭（配列が1本なので常に0）。 */
static void coord_gather_ex(unsigned int mgr, volatile CoordRecord *r,
                            unsigned int base, unsigned int ebase)
{
    unsigned int i, sb, p = mgr + O_EX_ARRAY;
    for (i = 0u; i < EX_ITEM_SCAN; i++, p += EX_ITEM_SIZE) {
        /* ゲーム（0x004153A0 / 0x00415660）と同じようにu32の全体で調べる。 */
        unsigned int st = rd32(p + O_EX_ITEM_INUSE);
        if (st == EX_ITEM_INUSE_FREE) {
            coord_zero_ex(r, base + i, ebase + i);
            g_ex_type[i] = 0u;
            continue;
        }
        r->x[base + i] = rd32(p + O_EX_ITEM_POS_X);
        r->y[base + i] = rd32(p + O_EX_ITEM_POS_Y);
        /* 種類ごとに決まっている更新関数のアドレスを書く。種類に直すには16個のアドレスと比べるのでフックの中ではなく読む側で行う。 */
        r->kind[base + i] = rd32(p + O_EX_ITEM_UPDATE);
        r->ex_timer[ebase + i] = rd32(p + O_EX_ITEM_TIMER_I);
        r->ex_side[ebase + i] = rd32(p + O_EX_ITEM_SIDE);
        /* 下位16bitは種類ごとのデータの+0x4C。意味があるのは幽香だけだが、種類を調べずに全部のExで読む。ポインタが壊れていれば0にする。
         * bit16以上はExの種類番号 + 1。 */
        sb = rd32(p + O_EX_ITEM_STATE_BLOCK);
        r->ex_variant[ebase + i] = (ptr_ok(sb, EX_STATE_SPAN)
                                    ? rd16z(sb + O_EX_STATE_VARIANT) : 0u)
                                 | ((unsigned int)g_ex_type[i] << COORDBUS_EX_TYPE_SHIFT);
        /* 値は0か1だけなのでu16にしても変わらない。 */
        r->state[base + i] = (unsigned short)st;
    }
}

/* 読めなかった区画を0で埋める。埋めないとリングを1周する前の値が残り、前の対戦の弾があるように見える。 */
static void coord_clear(volatile CoordRecord *r, unsigned int base, unsigned int n)
{
    unsigned int i;
    for (i = 0u; i < n; i++)
        coord_zero_slot(r, base + i);
}

/* coord_clearのレーザー用。レーザー専用の値も0にする。 */
static void coord_clear_lasers(volatile CoordRecord *r, unsigned int base,
                               unsigned int lbase, unsigned int n)
{
    unsigned int i;
    for (i = 0u; i < n; i++)
        coord_zero_laser(r, base + i, lbase + i);
}

/* coord_clearのEx用。Ex専用の値も0にする。メニューではzExAttackManagerがNULLなので毎tickここを通る。 */
static void coord_clear_ex(volatile CoordRecord *r, unsigned int base,
                           unsigned int ebase, unsigned int n)
{
    unsigned int i;
    for (i = 0u; i < n; i++)
        coord_zero_ex(r, base + i, ebase + i);
}

/* coord_clearの自機ショット用。判定の幅と高さも0にする。メニューではzPlayerがNULLなので毎tickここを通る。 */
static void coord_clear_shots(volatile CoordRecord *r, unsigned int base,
                              unsigned int kbase, unsigned int n)
{
    unsigned int i;
    for (i = 0u; i < n; i++)
        coord_zero_shot(r, base + i, kbase + i);
}

/* 座標レコードを1つ書く。通し番号（idx）は主レコードと同じ。
 * 主レコードを公開するtickbus_end_write()の前に呼ぶ。読む側は、主レコードNを読めたら座標レコードNも書き終わっているとみなせる。
 *
 * 戻り値は主レコードのcoord_ring_state（TICKBUS_COORD_STATE_*）。
 * 座標リングのヘッダはLayer 0に保存されない。座標がないtickが意図したものか欠落かを後から区別できるように、主レコードに状態を残す。 */
static unsigned int coord_write(unsigned int idx, unsigned int b1, unsigned int b2,
                                unsigned int e1, unsigned int e2, unsigned int ex,
                                unsigned int p1p, unsigned int p2p,
                                unsigned int blast_n,
                                unsigned int hl_n1, unsigned int hl_n2)
{
    volatile CoordBusHeader *h = g_coordbus;
    volatile CoordRecord *r;
    unsigned int flags = 0u;
    /* このtickで種別番号を入れられなかった敵の数。 */
    unsigned int clash = 0u;
    /* 座標は毎tick書くので間引きの間隔は1で位相は0。
     * 間引くように変えるならこの値と、下でTICKBUS_COORD_STATE_WRITTENを立てる条件を直す。 */
    unsigned int state = (TICKBUS_COORD_DECIM_NONE << TICKBUS_COORD_STATE_DECIM_SHIFT);

    if (!h)
        return 0u;                    /* 座標リングはなくてもよい。なければ何も書かず、状態は0になる */
    state |= TICKBUS_COORD_STATE_PRESENT;
    if (h->enable == 0u) {
        /* 座標リングへの書き込みを止める指定。ヘッダのenableを0にするだけで、DLLを注入し直さずに止められる。
         * 書かなかった回数を外から見えるように数える。 */
        g_coord_skipped++;
        h->skipped_ticks = g_coord_skipped;
        return state;                 /* PRESENTだけを立て、わざと書かなかったことを表す */
    }
    state |= TICKBUS_COORD_STATE_ENABLE;

    r = coordbus_begin_write(h, idx);
    /* レーザーの配列は弾と同じBulletManagerの中にあるのでptr_ok()は弾と共通の1回でよい。flagsの2つのビットは常に同じ値になる。 */
    if (ptr_ok(b1, BULLET_SPAN)) {
        coord_gather_bullets(b1, r, COORDBUS_BASE_P1_BULLET, 0u);
        coord_gather_lasers(b1, r, COORDBUS_BASE_P1_LASER, 0u, 0u);
        flags |= COORDBUS_FLAG_P1_BULLETS | COORDBUS_FLAG_P1_LASERS;
    } else {
        coord_clear(r, COORDBUS_BASE_P1_BULLET, BULLET_SLOTS);
        coord_clear_lasers(r, COORDBUS_BASE_P1_LASER, 0u, LASER_SLOTS);
        /* 弾の出どころとレーザーを作った敵の記録も消す。残すと次に同じスロットに入った弾に前の対戦の値が付く。 */
        clear_bullet_origin_side(0u);
        clear_laser_origin_side(0u);
    }
    if (ptr_ok(e1, ENEMY_SPAN)) {
        clash += coord_gather_enemies(e1, r, COORDBUS_BASE_P1_ENEMY);
        flags |= COORDBUS_FLAG_P1_ENEMIES;
    } else {
        coord_clear(r, COORDBUS_BASE_P1_ENEMY, ENEMY_SLOTS);
    }
    if (ptr_ok(b2, BULLET_SPAN)) {
        coord_gather_bullets(b2, r, COORDBUS_BASE_P2_BULLET, 1u);
        coord_gather_lasers(b2, r, COORDBUS_BASE_P2_LASER, LASER_SLOTS, 1u);
        flags |= COORDBUS_FLAG_P2_BULLETS | COORDBUS_FLAG_P2_LASERS;
    } else {
        coord_clear(r, COORDBUS_BASE_P2_BULLET, BULLET_SLOTS);
        coord_clear_lasers(r, COORDBUS_BASE_P2_LASER, LASER_SLOTS, LASER_SLOTS);
        clear_bullet_origin_side(1u);
        clear_laser_origin_side(1u);
    }
    if (ptr_ok(e2, ENEMY_SPAN)) {
        clash += coord_gather_enemies(e2, r, COORDBUS_BASE_P2_ENEMY);
        flags |= COORDBUS_FLAG_P2_ENEMIES;
    } else {
        coord_clear(r, COORDBUS_BASE_P2_ENEMY, ENEMY_SLOTS);
    }
    /* 自機ショット。配列はzPlayerの中にあるのでサイドごとに調べる。 */
    if (ptr_ok(p1p, PLAYER_SPAN)) {
        coord_gather_shots(p1p, r, COORDBUS_BASE_P1_SHOT, 0u);
        flags |= COORDBUS_FLAG_P1_SHOTS;
    } else {
        coord_clear_shots(r, COORDBUS_BASE_P1_SHOT, 0u, SHOT_SLOTS);
    }
    if (ptr_ok(p2p, PLAYER_SPAN)) {
        coord_gather_shots(p2p, r, COORDBUS_BASE_P2_SHOT, SHOT_SLOTS);
        flags |= COORDBUS_FLAG_P2_SHOTS;
    } else {
        coord_clear_shots(r, COORDBUS_BASE_P2_SHOT, SHOT_SLOTS, SHOT_SLOTS);
    }
    /* Ex。配列は1Pと2Pで共通なのでflagsのビットも1つだけ。 */
    if (ptr_ok(ex, EX_SPAN)) {
        coord_gather_ex(ex, r, COORDBUS_BASE_EX, 0u);
        flags |= COORDBUS_FLAG_EX;
    } else {
        coord_clear_ex(r, COORDBUS_BASE_EX, 0u, EX_ITEM_SCAN);
        clear_ex_type();
    }
    /* このtickに出た撃破の爆風。
     * フックを設置できているときだけflagsのビットを立てる。爆風が0個のtickとフックがないtickを、読む側が区別できるようにするため。 */
    coord_write_blasts(r, blast_n);
    if (g_blast_armed)
        flags |= COORDBUS_FLAG_ENEMY_BLAST;
    /* 危険物リストの要素。速度係数のフックが前のtickにコピーした分を書く。flagsのビットの意味は爆風と同じ。
     * そのtickのそのサイドの値が有効かどうかは、主レコードのpN_hit_list_countのbit31で分かる。 */
    coord_write_hitlist(r, 0u, hl_n1);
    coord_write_hitlist(r, COORDBUS_HITLIST_SLOTS, hl_n2);
    if (g_hitlist_armed)
        flags |= COORDBUS_FLAG_HITLIST;
    /* 弾の出どころ。フックが4本とも設置できているときだけ立てる。0なら読む側はstateのbit3以上を使わない。 */
    if (g_origin_armed)
        flags |= COORDBUS_FLAG_BULLET_ORIGIN;
    /* レーザーを作った敵。ビットの意味は弾の出どころと同じ。 */
    if (g_laser_origin_armed)
        flags |= COORDBUS_FLAG_LASER_ORIGIN;
    /* Exの種類番号。ビットの意味は弾の出どころと同じ。 */
    if (g_ex_type_armed)
        flags |= COORDBUS_FLAG_EX_TYPE;
    /* 敵の種別番号。フックを使わずに入れるので必ず立てる。ビットが0のレコードは、種別番号を入れる前のバージョンで記録したもの。 */
    flags |= COORDBUS_FLAG_ENEMY_KIND_IDX;
    if (clash) {
        /* 種別番号のない敵が混ざっているので読む側はこのレコードのbit16-23を使わない。
         * 記録している間にも気づけるように、ヘッダにも合計を書く。 */
        flags |= COORDBUS_FLAG_ENEMY_KIND_CLASH;
        g_enemy_kind_clash += clash;
        h->enemy_kind_clash = g_enemy_kind_clash;
    }
    r->flags = flags;
    coordbus_end_write(h, r, idx);

    g_coord_ticks++;
    h->coord_ticks = g_coord_ticks;
    return state | TICKBUS_COORD_STATE_WRITTEN;
}

/* ---------------------------------------------------------------------------
 * 新しく出たExの数
 *
 * 使用中フラグ（+0x0C）が0から1に変わったスロットを数える。前のtickの値はDLLの変数に持つ。
 * 数えるのは発動した回数ではなくExの個数。ゲージが足りる限り、1回の発動で何個も出ることがある。
 * 発動の回数にまとめるのは読む側。
 * ------------------------------------------------------------------------- */
/* volatileは外さない（理由はg_bullet_originと同じ）。 */
static volatile unsigned char g_ex_prev[EX_ITEM_SCAN];  /* 前のtickのitem+0x0C（0 / 1） */
static unsigned int  g_ex_base;                 /* 前のtickのzExAttackManagerのアドレス */

static void clear_ex_prev(void)
{
    unsigned int i;
    for (i = 0u; i < EX_ITEM_SCAN; i++)
        g_ex_prev[i] = 0u;
}

/* ---------------------------------------------------------------------------
 * 入力コマンド
 *
 * 送る側がヘッダのcmd_maskとcmd_ticksを書いてからcmd_seqを進めると、その数のtickだけゲームの入力（0x004ACF34）にcmd_maskのキーを足す。
 * tickで数えるので倍速でも「Nフレーム押す」を正確に実行できる。
 * フックの中でゲームのメモリに書くのはこの処理だけ。コマンドが来なければ1バイトも書かない。
 *
 * 書く場所はtickhook_input()の0x0042AD3Fで、tickhook_capture()の0x0042C700ではない。
 * 0x0042C700はInputManager::feedより前にあり、書いても0x0042ACFBが+0x00を上書きする。
 * 0x0042AD3Fは上書きの後で、ゲームが+0x00を読む`mov si,[ecx]`の直前にある。
 * ここで足せば、押した瞬間（+0x06）・前のフレームの入力・リピートはゲームが自分で計算する。
 *
 * この場所は1tickに3回（InputManager[0] / [1] / [2]）動くのでecxが[2]の0x004ACF34のときだけコマンドを処理する。
 * ------------------------------------------------------------------------- */
/* InputManagerの項目。0x004ACF34は[2]の先頭で、67か所の命令がthisとして渡している。
 *   +0x00  今の入力
 *   +0x04  毎tick 0に戻る
 *   +0x06  押した瞬間のキー。メニューは主にこれを読む（67か所のうち52か所）
 *   +0x2C  今の入力（0x0042021Cが+0x00からコピーする） / +0x2E  前のフレームの入力
 *   +0x30  リピート / +0x32  押した瞬間のキー / +0x34  離した瞬間のキー / +0x38〜  リピートの回数
 *
 * 普段は+0x00だけに書く。FEED（0x0042AD3F）もPOLL（0x0042BE0B）もゲームが+0x00を読む直前なので+0x06はゲームが計算する。
 * ほかの項目に書いても効かない。+0x06は0x0042AD5Bと0x0042BE25が、+0x04は0x0042AD06が上書きする。+0x2Cと+0x32はタイトル画面では使われない。
 * 問題の原因を調べるときはcmd_fieldsで指定すると下の5つのどれにでも書ける。 */
#define IM_FIELD_COUNT 5
static const unsigned int g_im_offset[IM_FIELD_COUNT] = {
    0x00u, 0x04u, 0x06u, 0x2Cu, 0x32u
};
#define IM_FIELDS_MASK    0x1Fu       /* cmd_fieldsのうち、InputManager[2]のどの項目に書くかを選ぶビット */
#define IM_FIELDS_DEFAULT 0x01u       /* 1つも選んでいなければ+0x00だけに書く */
/* cmd_fieldsのビットの役割が重ならないことを固定する。g_im_offsetを増やしたらIM_FIELDS_MASKも直す。 */
TICKBUS_STATIC_ASSERT(IM_FIELDS_MASK == (1u << IM_FIELD_COUNT) - 1u, im_fields_mask);
TICKBUS_STATIC_ASSERT(
    IM_FIELDS_MASK + TICKBUS_CMD_FIELD_NO_WAIT + TICKBUS_CMD_FIELD_EXCLUSIVE + TICKBUS_CMD_FIELD_NO_DRAW
    == (IM_FIELDS_MASK | TICKBUS_CMD_FIELD_NO_WAIT | TICKBUS_CMD_FIELD_EXCLUSIVE | TICKBUS_CMD_FIELD_NO_DRAW),
    im_field_bits);

/* 待ちを飛ばす指定（bit5）・締め出し（bit6。ゲームパッドとキーボードの入力を無視する）・描画を止める指定（bit7）の有効期限。
 * 最後にコマンドを受け取ってからこの時間だけ効く。送る側が強制終了されてもゲームを操作できるようになる。
 * tick数ではなくOSの時刻で測る。tick数では倍速に合わせた期限が等速では何十分にもなる。
 * 送る側は10秒ごとに送り直す（MenuDriver.RenewSec）ので3倍の余裕がある。 */
#define LOCK_LEASE_MS  30000u

static unsigned int g_cmd_seq_seen;   /* 最後に受け取ったcmd_seq */
static unsigned int g_cmd_mask;       /* 今入れている入力のビット */
static unsigned int g_cmd_left;       /* 入れ続ける残りのtick数 */
static unsigned int g_cmd_fields;     /* 書き込む項目を選ぶビット */
static unsigned int g_cmd_tick_seen;  /* 最後に残りtick数を減らしたg_tick_count */
static unsigned int g_cmd_latch_ms;   /* 最後にコマンドを受け取ったOSの時刻（ms） */

/* このtickの画面の表示とフレームの待ちを飛ばすかどうか。入力のフックが毎tick決め直し、detour.cのスタブが読む。 */
volatile unsigned int g_no_draw;
volatile unsigned int g_no_wait;

/* このtickで試合が進まなかったかどうか。ラウンドの経過フレーム数が前のtickと同じなら進んでいない。 */
volatile unsigned int g_battle_idle = 1u;

/* 効果音とBGMを鳴らすかどうか（0 = 鳴らさない）。ゲームが読む場所をA_SE_MODEとA_BGM_MODEからここに変える（detour.cのfast_read_redirect）。
 * 普段は設定と同じ値で、描画を止めている間だけ0にする。 */
volatile unsigned char g_se_mode;
volatile unsigned char g_bgm_mode;

static void wr16(unsigned int addr, unsigned int value)
{
    *(volatile unsigned short *)(unsigned short *)addr = (unsigned short)value;
}

/* 鳴らさなかった効果音の要求を捨てる。残しておくと、音を元に戻したときに最大12個が一度に鳴る。ゲームのスレッドから呼ぶ。 */
static void drop_pending_se(void)
{
    volatile unsigned int *id = (volatile unsigned int *)A_SE_QUEUE_ID;
    volatile unsigned int *count = (volatile unsigned int *)A_SE_QUEUE_COUNT;
    unsigned int i;

    for (i = 0u; i < SE_QUEUE_SLOTS; i++) {
        id[i] = 0xFFFFFFFFu;
        count[i] = 0u;
    }
}

/* OSの時刻（ms）。GetTickCountと同じ式で計算する。フックの中ではWin32 APIを呼べないのでKUSER_SHARED_DATAから読む。
 * 49.7日で0に戻るが、符号なしの引き算なので30秒の差は正しく求まる。InterruptTimeは429秒で0に戻る。 */
static unsigned int os_millis(void)
{
    unsigned int lo   = rd32(A_OS_TICK_COUNT_LO);
    unsigned int mult = rd32(A_OS_TICK_MULT);
    return (unsigned int)(((unsigned long long)lo * (unsigned long long)mult) >> 24);
}

static void apply_input_command(volatile TickBusHeader *h)
{
    unsigned int seq = h->cmd_seq;

    /* 送る側はcmd_maskとcmd_ticksを書いてからcmd_seqを書く。x86では書いた順に見えるのでcmd_seqが新しければ中身も新しい。 */
    unsigned int i;
    /* 1ならキーを足さずに代入し、ほかの入力を消す（締め出し）。 */
    int exclusive;
    unsigned int asked;                   /* 期限の内側にあるbit5〜7の指定 */

    g_no_draw = g_no_wait = 0u;
    if (seq != g_cmd_seq_seen) {
        unsigned int fields = h->cmd_fields;
        /* [2]のどこに書くか（bit0〜4）の指定がなければ+0x00に書く。 */
        if (!(fields & IM_FIELDS_MASK))
            fields |= IM_FIELDS_DEFAULT;
        g_cmd_seq_seen = seq;
        g_cmd_mask     = h->cmd_mask;
        g_cmd_left     = h->cmd_ticks;
        g_cmd_fields   = g_cmd_left ? fields : 0u;      /* tick数が0なら取り消し */
        /* bit5〜7の指定の期限を延ばす。どの指定もないコマンドでも時刻を読むが、軽いので分けない。 */
        g_cmd_latch_ms = os_millis();
        h->cmd_ack     = seq;
    }

    /* キーはcmd_ticksで離す。bit5〜7の指定は期限まで続ける。 */
    if (g_cmd_left == 0u) {
        g_cmd_mask = 0u;
        if (!(g_cmd_fields & ~IM_FIELDS_MASK))
            return;                   /* コマンドがなければ何も書かずに戻る */
    }

    /* 期限が切れたらどの指定もなかったことにする。
     * 送る側が強制終了されて後始末ができなくても、30秒後には必ずゲームを操作できて画面も動く。 */
    asked = (os_millis() - g_cmd_latch_ms) <= LOCK_LEASE_MS ? g_cmd_fields : 0u;
    exclusive = (asked & TICKBUS_CMD_FIELD_EXCLUSIVE) != 0u;
    g_no_wait = (asked & TICKBUS_CMD_FIELD_NO_WAIT) != 0u;
    /* -1にしておくとゲームが1を足して0になる。描画の間隔（0以上）以下なのでゲームは描画を飛ばす。 */
    if (asked & TICKBUS_CMD_FIELD_NO_DRAW) {
        *(volatile unsigned char *)A_DRAW_COUNTER = 0xFFu;
        g_no_draw = 1u;
        drop_pending_se();
    }

    /* 残りのtick数は1tickに1回だけ減らす。入力のフックは2か所（FEED / POLL）あり、リプレイの再生中などは同じtickに両方が動く。
     * 新しいtickかどうかはtickhook_capture()が動いた回数で調べる。キーを足すのは毎回行う。 */
    if (g_cmd_tick_seen != g_tick_count) {
        g_cmd_tick_seen = g_tick_count;
        if (g_cmd_left)
            g_cmd_left--;
    }

    /* 締め出しのときは代入し、ゲームパッドとキーボードの入力を消す。普段はキーを足し、ほかの入力を残す。 */
    for (i = 0; i < IM_FIELD_COUNT; i++) {
        unsigned int addr;
        if (!(g_cmd_fields & (1u << i)))
            continue;
        addr = A_INPUT_MASK + g_im_offset[i];
        wr16(addr, exclusive ? g_cmd_mask : (rd16z(addr) | g_cmd_mask));
    }
}

void capture_drop_command(void)
{
    g_cmd_fields = g_cmd_mask = g_cmd_left = 0u;
    g_no_draw = g_no_wait = 0u;
}

/* 効果音とBGMを鳴らすかどうかを決め直す。 */
void capture_update_sound_modes(void)
{
    g_se_mode = g_no_draw ? 0u : (unsigned char)rd8z(A_SE_MODE);
    g_bgm_mode = g_no_draw ? 0u : (unsigned char)rd8z(A_BGM_MODE);
}

/* 2つの入力のフックに共通の処理。im_ptrはフックした場所のthis（FEED = ecx / POLL = edi）。
 * 1tickに3回（InputManager[0] / [1] / [2]）呼ばれる。戻り値: [2]の回だったかどうか。 */
static int input_site_common(unsigned int im_ptr)
{
    volatile TickBusHeader *h = g_tickbus;

    /* [2]の回かどうかを調べる前に数える。フックした場所が動いていないのか、動いているがthisが違うのかを外から区別するため。
     * 実際のプレイではFEEDの0x0042ACE0は呼ばれず、POLLの0x0042BE0Bが動く。 */
    g_input_hits++;
    if (h) {
        h->input_hits = g_input_hits;
        h->input_last_ecx = im_ptr;
    }

    if (im_ptr != A_INPUT_MASK)
        return 0;                     /* InputManager[0]と[1]ではコマンドを受け取らない */
    /* レコードを書かないARMEDの状態でも入力は送れる。問題の原因を調べるときに使う。 */
    if (h)
        apply_input_command(h);
    else
        g_no_draw = g_no_wait = 0u;   /* コマンドを送る側がTick Busを作っていない */
    capture_update_sound_modes();
    return 1;
}

/* FEED（0x0042AD3F）。thisはecx。実際のプレイでは動かない。 */
void tickhook_input(unsigned int im_ptr)
{
    volatile TickBusHeader *h;
    if (!input_site_common(im_ptr))
        return;
    g_input_ticks++;
    /* 毎tickヘッダに書く。publish_state()はDLLの関数が外から呼ばれたときしか動かないので任せると0のままに見える。 */
    h = g_tickbus;
    if (h)
        h->input_ticks = g_input_ticks;
}

/* POLL（0x0042BE0B）。thisはedi。実際のプレイで動くのはこちら。 */
void tickhook_input_poll(unsigned int im_ptr)
{
    volatile TickBusHeader *h;
    if (!input_site_common(im_ptr))
        return;
    g_input_poll_ticks++;
    h = g_tickbus;
    if (h)
        h->input_poll_ticks = g_input_poll_ticks;
}

/* ---------------------------------------------------------------------------
 * 被弾のフック（0x0041E8DA）
 *
 * ゲームが当たったと決めた危険物リストの要素を受け取り、当たった物の種類と座標などを記録する。
 * 被弾判定はPlayer::on_tickの中で動く。そのtickのtickhook_capture()は終わっているので次のtickのレコードに書く。
 * 書き終わったレコードを直してはいけない。読む側が、書き換えている途中のレコードを読むことがある。
 * 被弾したtickに直すのは読む側で、レコードの通し番号から1を引く。
 *
 * 同じtickに1Pと2Pの両方が被弾することがあるので値はサイドごとに持つ。
 * 値はtickhook_capture()が毎tick先頭で0に戻す。戻さないと1回の被弾が後のすべてのレコードに入る。
 * ゲームのメインスレッドだけが使うのでvolatileもメモリバリアも要らない。
 * ------------------------------------------------------------------------- */
static unsigned int g_hit_kind[2];   /* [0] = 1P / [1] = 2P。値が0なら被弾していない */
static unsigned int g_hit_obj[2];    /* 弾の絵（下位16bit）と色（上位16bit） */
static unsigned int g_hit_obj_ptr[2];/* 当たったzBulletのアドレス */
static unsigned int g_hit_x[2];      /* 要素の+0x00（float） */
static unsigned int g_hit_y[2];      /* 要素の+0x04（float） */
/* 当たったレーザーの始点（要素の+0x0C / +0x10）。レーザーに当たったときだけ入る。
 * レーザーには弾のhit_obj_ptrにあたるポインタがないのでこの座標と次の角度で特定する。 */
static unsigned int g_hit_laser_x[2];
static unsigned int g_hit_laser_y[2];
/* 当たったレーザーの角度（要素の+0x28）。同じ始点から7〜9本が扇形に出ることがあり、始点だけでは1本に決まらない。 */
static unsigned int g_hit_laser_angle[2];
/* 当たった円の半径（要素の+0x24）。Exの円に当たったときだけ入る。 */
static unsigned int g_hit_elem_radius[2];

/* 当たった要素のアドレスから被弾したサイドを求める。0 = 1P / 1 = 2P / -1 = どちらのリストの要素でもない（記録しない）。
 * 0x0041E8B0は`lea 0x36c(%esi),%ecx`（esi = 被弾する側のzPlayer）でリストを渡し、0x0041DA70がその中の要素を返す。
 * そのため要素は必ず被弾した側のzPlayerの中にある。 */
static int hit_side_of(unsigned int elem)
{
    unsigned int p;
    int side;

    for (side = 0; side < 2; side++) {
        p = rd32(side ? A_P2_PLAYER_PTR : A_P1_PLAYER_PTR);
        if (!ptr_ok(p, PLAYER_SPAN))
            continue;
        if (elem >= p + O_HIT_LIST + O_HIT_ELEM_BASE
                && elem < p + O_HIT_LIST + O_HIT_LIST_COUNT)
            return side;
    }
    return -1;
}

void tickhook_hit(unsigned int elem_ptr)
{
    volatile TickBusHeader *h;
    unsigned int obj, kind, objword = 0u, angle, radius;
    int side;

    /* Tick Busがなくても数える。まだ被弾していないのか、フックを設置できていないのかを外から区別するため。 */
    g_hit_ticks++;
    h = g_tickbus;
    if (h)
        h->hit_ticks = g_hit_ticks;

    side = hit_side_of(elem_ptr);
    if (side < 0)
        return;                       /* どちらのリストの要素でもないので記録しない */

    /* 種類は+0x2C（当たったオブジェクト）から先に調べる。0でないのは弾だけ。
     * 弾は半径（+0x24）も持つので半径を先に調べると弾をExと間違える。
     * 体当たりとExの矩形は要素だけでは区別できないのでOTHERにまとめる。区別するには0x00410250か0x0044527Dにもフックが要る。 */
    obj = rd32(elem_ptr + O_HIT_ELEM_OBJ);
    if (obj != 0u) {
        kind = TICKBUS_HIT_TYPE_BULLET << TICKBUS_HIT_TYPE_SHIFT;
        /* 絵と色は弾のオブジェクトから読む。
         * ポインタが壊れていたらOBJ_VALID（bit18）を立てない。絵が分からない弾と、絵の番号が0の弾を区別するため。 */
        if (ptr_ok(obj, BULLET_OBJ_SPAN)) {
            kind |= TICKBUS_HIT_OBJ_VALID;
            objword = rd16z(obj + O_BULLET_SPRITE)
                    | (rd16z(obj + O_BULLET_COLOR) << TICKBUS_HIT_OBJ_COLOR_SHIFT);
        }
    } else if ((radius = rd32(elem_ptr + O_HIT_ELEM_RADIUS)) != 0u) {
        kind = TICKBUS_HIT_TYPE_EX_CIRCLE << TICKBUS_HIT_TYPE_SHIFT;
        /* 読む側にあるExの半径の表が正しいかを、ゲームが実際に使った値で調べるために記録する。
         * 表（EX_UPDATE_FP / EX_HITBOX_ARM）はexeの.rdataの値だけから作ってある。 */
        g_hit_elem_radius[side] = radius;
    } else if ((angle = rd32(elem_ptr + O_HIT_ELEM_ANGLE)) != 0u) {
        kind = TICKBUS_HIT_TYPE_LASER << TICKBUS_HIT_TYPE_SHIFT;
        /* 始点はレーザーのときだけ読む。ほかの種類の要素には前のフレームの値が残っている。 */
        g_hit_laser_x[side] = rd32(elem_ptr + O_HIT_ELEM_LASER_X);
        g_hit_laser_y[side] = rd32(elem_ptr + O_HIT_ELEM_LASER_Y);
        /* 始点と角度を合わせると扇形に出たレーザーも1本に決まる。
         * 座標リングのlaser_angle（zLaser+0x554）と同じ値で、0x00412830が要素にコピーする。 */
        g_hit_laser_angle[side] = angle;
    } else {
        kind = TICKBUS_HIT_TYPE_OTHER << TICKBUS_HIT_TYPE_SHIFT;
    }

    /* 座標はどの種類の要素にも入っている。 */
    g_hit_kind[side] = kind | TICKBUS_HIT_VALID;
    g_hit_obj[side]  = objword;
    /* 当たった弾のアドレス。弾でなければ0になる。
     * 壊れたポインタもそのまま書く。使えるかどうかはhit_kindのOBJ_VALIDで分かる。 */
    g_hit_obj_ptr[side] = obj;
    g_hit_x[side]    = rd32(elem_ptr + O_HIT_ELEM_X);
    g_hit_y[side]    = rd32(elem_ptr + O_HIT_ELEM_Y);
}

/* ---------------------------------------------------------------------------
 * 速度係数のフック（0x0041BA80）
 *
 * Player::on_tickの末尾で、1フレーム分の一時的な値が消える直前に動く。ここでしか読めない値を記録する:
 *   zPlayer+0x1CE4  メディスンの毒霧による移動速度の係数（毒霧N個で0.4^N）。この関数がすぐ後に1.0へ戻す（0x0041BAE9 / 0x0041BAEF）
 *   zPlayer+0x1B70  危険物リストの件数。呼び出し元がすぐ後に0へ戻す（0x0041EAF9）
 *
 * 被弾と同じように、値はサイドごとに持って次のtickのレコードに書き、tickhook_capture()が毎tick 0に戻す。
 *
 * フックで受け取るesiはzPlayerの先頭なのでどちらのzPlayerと一致するかでサイドを決める。
 * 一致すればゲームが今使っているポインタなのでptr_ok()は要らない。
 * ------------------------------------------------------------------------- */
static unsigned int g_speed_mult[2];       /* +0x1CE4（float）。0 = 記録なし */
static unsigned int g_hit_list_count[2];   /* VALIDのビットと件数。0 = 記録なし */


void tickhook_speed_reset(unsigned int player_ptr)
{
    volatile TickBusHeader *h;
    unsigned int count;
    int side;

    /* サイドを調べる前に数える。フックした場所が動いていないのか、サイドが分からなかったのかを外から区別するため。 */
    g_speed_ticks++;
    h = g_tickbus;
    if (h)
        h->speed_ticks = g_speed_ticks;

    if (player_ptr == rd32(A_P1_PLAYER_PTR))
        side = 0;
    else if (player_ptr == rd32(A_P2_PLAYER_PTR))
        side = 1;
    else
        return;                       /* どちらのzPlayerとも一致しないので記録しない */

    g_speed_mult[side] = rd32(player_ptr + O_SPEED_MULT);   /* float */
    /* 件数は最大128なので下位9bitに収まる。VALID（bit31）は必ず立てる。
     * 0x0041E90Bか0x0041E920で処理が終わり、フックが動かないtickがある。VALIDがないと0件のtickと区別できない。 */
    count = rd32(player_ptr + O_HIT_LIST + O_HIT_LIST_COUNT);
    g_hit_list_count[side] = TICKBUS_HITLIST_VALID
                           | (count & TICKBUS_HITLIST_COUNT_MASK);

    /* 要素もここでしか読めない。 */
    g_hl_count[side] = coord_gather_hitlist(player_ptr, (unsigned int)side, count);
}

/* ---------------------------------------------------------------------------
 * 主レコードと座標レコードを書く。DETOUR_SITE_CAPTUREのフックから1tickに1回呼ばれる。
 * ------------------------------------------------------------------------- */
void tickhook_capture(void)
{
    volatile TickBusHeader *h;
    volatile TickRecord *r;
    unsigned int idx, tid, flags;
    unsigned int p1p, p2p, s1, s2, gui, rm;
    unsigned int e1, e2, b1, b2, ex;
    unsigned int i;
    unsigned int hit_kind1, hit_obj1, hit_ptr1, hit_x1, hit_y1;
    unsigned int hit_lx1, hit_ly1, hit_lx2, hit_ly2;   /* 当たったレーザーの始点 */
    unsigned int hit_la1, hit_la2;                     /* 同じレーザーの角度 */
    unsigned int hit_er1, hit_er2;                     /* 当たった要素の半径 */
    unsigned int hit_kind2, hit_obj2, hit_ptr2, hit_x2, hit_y2;
    unsigned int speed1, speed2, hlist1, hlist2;
    unsigned int blast_n;                              /* このtickに作られた爆風の数 */
    unsigned int hl_n1, hl_n2;                         /* 危険物リストの要素の件数（サイドごと） */
    /* ai1 / ai2 = CPUの移動判断の値を読むzPlayer。そのサイドがLevel 60のCPUでなければ0。
     * ctrl / clev = その条件に使うpN_controlとpN_cpu_level。
     * ctl1という名前にはしない。dlgs.hに`#define ctl1 0x04A0`があり、windows.hを先に読むgathertest.cでコンパイルエラーになる。
     * DLLのソースはwindows.hを読まないのでDLLのビルドだけでは気づけない。 */
    unsigned int ctrl1, ctrl2, clev1, clev2, ai1, ai2;
    /* アイテムを読むzPlayer。人間のサイドも読む。PLAYERS_VALIDでなければ0。 */
    unsigned int ip1, ip2;
    unsigned int emgr1, emgr2;                         /* CPUの目標を読むEnemyManager */
    unsigned int prio1, prio2, first1, first2;         /* CPUが狙う2体の敵 */
    BossPick boss1, boss2;

    /* Tick Busがなくても数える。フックが動いているかを外から調べるのに使う。 */
    g_tick_count++;
    {
        static unsigned int last_frames;
        unsigned int frames = rd32(A_ROUND_FRAMES_A);

        g_battle_idle = frames == last_frames;
        last_frames = frames;
    }

    /* 前のtickに記録した被弾を取り出して0に戻す。
     * Tick BusがないときとARMEDのときは途中で戻るが、そのときも0に戻るように先に行う。 */
    hit_kind1 = g_hit_kind[0]; hit_obj1 = g_hit_obj[0]; hit_ptr1 = g_hit_obj_ptr[0];
    hit_lx1 = g_hit_laser_x[0]; hit_ly1 = g_hit_laser_y[0];
    hit_lx2 = g_hit_laser_x[1]; hit_ly2 = g_hit_laser_y[1];
    hit_la1 = g_hit_laser_angle[0]; hit_la2 = g_hit_laser_angle[1];
    hit_x1 = g_hit_x[0]; hit_y1 = g_hit_y[0];
    hit_kind2 = g_hit_kind[1]; hit_obj2 = g_hit_obj[1]; hit_ptr2 = g_hit_obj_ptr[1];
    hit_x2 = g_hit_x[1]; hit_y2 = g_hit_y[1];
    g_hit_kind[0] = 0u; g_hit_obj[0] = 0u; g_hit_obj_ptr[0] = 0u;
    g_hit_laser_x[0] = 0u; g_hit_laser_y[0] = 0u;
    g_hit_laser_x[1] = 0u; g_hit_laser_y[1] = 0u;
    /* 角度も0に戻す。残すと次に当たったレーザーの始点に前のレーザーの角度が組み合わさる。 */
    g_hit_laser_angle[0] = 0u; g_hit_laser_angle[1] = 0u;
    /* 半径も同じ。 */
    hit_er1 = g_hit_elem_radius[0]; hit_er2 = g_hit_elem_radius[1];
    g_hit_elem_radius[0] = 0u; g_hit_elem_radius[1] = 0u;
    g_hit_x[0] = 0u; g_hit_y[0] = 0u;
    g_hit_kind[1] = 0u; g_hit_obj[1] = 0u; g_hit_obj_ptr[1] = 0u;
    g_hit_x[1] = 0u; g_hit_y[1] = 0u;
    /* 速度係数と危険物リストの件数も、被弾と同じように取り出して0に戻す。 */
    speed1 = g_speed_mult[0]; hlist1 = g_hit_list_count[0];
    speed2 = g_speed_mult[1]; hlist2 = g_hit_list_count[1];
    g_speed_mult[0] = 0u; g_hit_list_count[0] = 0u;
    g_speed_mult[1] = 0u; g_hit_list_count[1] = 0u;
    /* 危険物リストの要素は数だけを取り出す。フックが終わるまでゲームのコードは動かないので配列の中身は変わらない。 */
    hl_n1 = g_hl_count[0]; hl_n2 = g_hl_count[1];
    g_hl_count[0] = 0u;    g_hl_count[1] = 0u;
    /* 爆風も数だけを取り出す。
     * 途中で戻るときに0に戻さないと32個まで溜まってdroppedが増え続け、記録を始めた最初のレコードに何百tickも前の爆風が入る。 */
    blast_n = g_blast_count;
    g_blast_count = 0u;

    h = g_tickbus;
    if (!h)
        return;                       /* Tick Busがまだ作られていない */

    if (g_hook_state != TICKBUS_STATE_RUNNING) {
        /* ARMED: フックは入っているがレコードは書かない */
        h->armed_ticks = g_tick_count;
        return;
    }

    /* リングに書くスレッドは1つだけという前提が守られているかを調べる。スレッドIDはTEBから読む。 */
    tid = tickbus_current_tid();
    if (h->writer_tid == 0u)
        h->writer_tid = tid;
    else if (h->writer_tid != tid)
        h->last_error = TICKBUS_ERR_MULTITHREAD;

    r = tickbus_begin_write(h, &idx);

    /* --- ポインタの取得と検証 ------------------------------------------- */
    p1p = rd32(A_P1_PLAYER_PTR);
    p2p = rd32(A_P2_PLAYER_PTR);
    s1  = rd32(A_P1_STATS_PTR);
    s2  = rd32(A_P2_STATS_PTR);
    gui = rd32(A_GUI_PTR);
    rm  = rd32(A_REPLAY_MANAGER_PTR);

    flags = 0u;
    if (ptr_ok(p1p, PLAYER_SPAN) && ptr_ok(p2p, PLAYER_SPAN))
        flags |= TICKBUS_FLAG_PLAYERS_VALID;
    if (ptr_ok(gui, GUI_SPAN))
        flags |= TICKBUS_FLAG_GUI_VALID;
    if (ptr_ok(s1, STATS_SPAN) && ptr_ok(s2, STATS_SPAN))
        flags |= TICKBUS_FLAG_STATS_VALID;
    if (ptr_ok(rm, O_REPLAY_FLAG + 4u))
        flags |= TICKBUS_FLAG_REPLAYMGR_VALID;

    r->flags = flags;

    /* --- 静的グローバル（常に読める） ------------------------------------ */
    r->mode             = rd32(A_GAME_MODE);
    r->difficulty       = rd32(A_DIFFICULTY);
    r->stage_index      = rd32(A_STORY_STAGE_INDEX);
    r->field_id         = rd32(A_FIELD_ID);
    r->battle_bgm_id    = rd32(A_BATTLE_BGM_ID);
    r->round_frames     = rd32(A_ROUND_FRAMES_A);
    r->completed_rounds = rd32(A_COMPLETED_ROUNDS);
    r->rounds_required  = rd32(A_ROUNDS_REQUIRED);
    r->pause_used       = rd32(A_PAUSE_USED);
    r->p1_wins          = rd32(A_P1_WINS);
    r->p2_wins          = rd32(A_P2_WINS);
    r->input_mask       = rd16z(A_INPUT_MASK);
    r->p1_character     = rd32(A_P1_CHARACTER);
    r->p2_character     = rd32(A_P2_CHARACTER);
    /* 後でCPUの移動判断の値を書く条件に使うので変数に入れてから書く。
     * rは共有メモリを指すvolatileなので書いた値をrから読み返すと共有メモリを読みに行く。
     * 変数の名前を変えたら記録項目の一覧を作るツール（gen_record_fields.py）の_C_READ_SITEも直す。 */
    ctrl1 = rd32(A_P1_HUMAN_CPU);
    ctrl2 = rd32(A_P2_HUMAN_CPU);
    clev1 = rd32(A_P1_CPU_LEVEL);
    clev2 = rd32(A_P2_CPU_LEVEL);
    r->p1_control       = ctrl1;
    r->p2_control       = ctrl2;
    r->p1_cpu_level     = clev1;
    r->p2_cpu_level     = clev2;
    /* 時止めのフラグと、ゲーム全体の状態のビット。 */
    r->p1_game_flags    = rd32(A_P1_GAME_FLAGS);
    r->p2_game_flags    = rd32(A_P2_GAME_FLAGS);
    r->global_state     = rd32(A_GLOBAL_STATE);

    /* --- GUI（result_state / クリアボーナス7値） -------------------------- */
    if (flags & TICKBUS_FLAG_GUI_VALID) {
        r->result_state           = rd32(gui + O_RESULT_STATE);
        r->result_winner          = rd32(gui + O_RESULT_WINNER);
        r->clear_life_bonus       = rd32(gui + O_LIFE_BONUS);
        r->clear_max_combo_bonus  = rd32(gui + O_MAX_COMBO_BONUS);
        r->clear_spell_bonus      = rd32(gui + O_SPELL_ATTACK_BONUS);
        r->clear_boss_bonus       = rd32(gui + O_BOSS_ATTACK_BONUS);
        r->clear_reversal_bonus   = rd32(gui + O_BOSS_REVERSAL_BONUS);
        r->clear_lives_bonus      = rd32(gui + O_REMAINING_PLAYERS_BON);
        r->clear_total            = rd32(gui + O_CLEAR_BONUS_TOTAL);
    } else {
        r->result_state           = 0u;
        r->result_winner          = 0u;
        r->clear_life_bonus       = 0u;
        r->clear_max_combo_bonus  = 0u;
        r->clear_spell_bonus      = 0u;
        r->clear_boss_bonus       = 0u;
        r->clear_reversal_bonus   = 0u;
        r->clear_lives_bonus      = 0u;
        r->clear_total            = 0u;
    }

    /* --- ReplayManager: Live=0 / Replay=1 -------------------------------- */
    r->replay_flag = (flags & TICKBUS_FLAG_REPLAYMGR_VALID)
                   ? rd32(rm + O_REPLAY_FLAG) : 0u;

    /* --- プレイヤー構造体 ------------------------------------------------- */
    if (flags & TICKBUS_FLAG_PLAYERS_VALID) {
        r->p1_life_raw       = rd32(p1p + O_LIFE_RAW);
        r->p2_life_raw       = rd32(p2p + O_LIFE_RAW);
        r->p1_spell_attacks  = rd32(p1p + O_SPELL_ATTACKS);
        r->p2_spell_attacks  = rd32(p2p + O_SPELL_ATTACKS);
        r->p1_boss_attacks   = rd32(p1p + O_BOSS_ATTACKS);
        r->p2_boss_attacks   = rd32(p2p + O_BOSS_ATTACKS);
        r->p1_boss_reversals = rd32(p1p + O_BOSS_REVERSALS);
        r->p2_boss_reversals = rd32(p2p + O_BOSS_REVERSALS);
        r->p1_current_combo  = rd32(p1p + O_CURRENT_COMBO);
        r->p2_current_combo  = rd32(p2p + O_CURRENT_COMBO);
        r->p1_max_combo      = rd32(p1p + O_MAXIMUM_COMBO);
        r->p2_max_combo      = rd32(p2p + O_MAXIMUM_COMBO);
        r->p1_spell_points   = rd32(p1p + O_SPELL_POINTS_A);
        r->p2_spell_points   = rd32(p2p + O_SPELL_POINTS_A);
        /* スペルポイントのもう1つのコピー */
        r->p1_spell_points_mirror = rd32(p1p + O_SPELL_POINTS_B);
        r->p2_spell_points_mirror = rd32(p2p + O_SPELL_POINTS_B);
        r->p1_gauge          = rd32(p1p + O_GAUGE);   /* float */
        r->p2_gauge          = rd32(p2p + O_GAUGE);   /* float */
        /* 自機の移動方向の角度（float）。 */
        r->p1_move_dir_angle = rd32(p1p + O_MOVE_DIR_ANGLE);
        r->p2_move_dir_angle = rd32(p2p + O_MOVE_DIR_ANGLE);
    } else {
        r->p1_life_raw       = 0u;
        r->p2_life_raw       = 0u;
        r->p1_spell_attacks  = 0u;
        r->p2_spell_attacks  = 0u;
        r->p1_boss_attacks   = 0u;
        r->p2_boss_attacks   = 0u;
        r->p1_boss_reversals = 0u;
        r->p2_boss_reversals = 0u;
        r->p1_current_combo  = 0u;
        r->p2_current_combo  = 0u;
        r->p1_max_combo      = 0u;
        r->p2_max_combo      = 0u;
        r->p1_spell_points   = 0u;
        r->p2_spell_points   = 0u;
        r->p1_spell_points_mirror = 0u;
        r->p2_spell_points_mirror = 0u;
        r->p1_gauge          = 0u;
        r->p2_gauge          = 0u;
        r->p1_move_dir_angle = 0u;
        r->p2_move_dir_angle = 0u;
    }

    /* --- スコア／残機（stats構造体） ------------------------------------- */
    if (flags & TICKBUS_FLAG_STATS_VALID) {
        r->p1_lives         = rd32(s1 + O_STATS_LIVES);  /* float */
        r->p2_lives         = rd32(s2 + O_STATS_LIVES);  /* float */
        r->p1_score_raw     = rd32(s1 + O_STATS_SCORE);
        r->p2_score_raw     = rd32(s2 + O_STATS_SCORE);
        r->p1_score_mirror  = rd32(s1 + O_STATS_SCORE_MIRROR);
        r->p2_score_mirror  = rd32(s2 + O_STATS_SCORE_MIRROR);
    } else {
        r->p1_lives         = 0u;
        r->p2_lives         = 0u;
        r->p1_score_raw     = 0u;
        r->p2_score_raw     = 0u;
        r->p1_score_mirror  = 0u;
        r->p2_score_mirror  = 0u;
    }

    /* --- CPUの内部の値と、敵と弾の数 ---------------------------------
     * CPUが被弾した瞬間の状態を調べるのに使う。ポインタが読めないときは0を書く。 */
    if (flags & TICKBUS_FLAG_PLAYERS_VALID) {
        r->p1_cpu_dodge_mode  = rd32(p1p + O_CPU_DODGE_MODE);
        r->p2_cpu_dodge_mode  = rd32(p2p + O_CPU_DODGE_MODE);
        r->p1_cpu_quick_timer = rd32(p1p + O_CPU_QUICK_TIMER);
        r->p2_cpu_quick_timer = rd32(p2p + O_CPU_QUICK_TIMER);
        r->p1_cpu_stand_timer = rd32(p1p + O_CPU_STAND_TIMER);
        r->p2_cpu_stand_timer = rd32(p2p + O_CPU_STAND_TIMER);
        r->p1_zero_hit_timer  = rd32(p1p + O_ZERO_HIT_TIMER);
        r->p2_zero_hit_timer  = rd32(p2p + O_ZERO_HIT_TIMER);
        r->p1_combo_gauge_raw = rd32(p1p + O_COMBO_GAUGE_RAW);
        r->p2_combo_gauge_raw = rd32(p2p + O_COMBO_GAUGE_RAW);
    } else {
        r->p1_cpu_dodge_mode  = 0u;
        r->p2_cpu_dodge_mode  = 0u;
        r->p1_cpu_quick_timer = 0u;
        r->p2_cpu_quick_timer = 0u;
        r->p1_cpu_stand_timer = 0u;
        r->p2_cpu_stand_timer = 0u;
        r->p1_zero_hit_timer  = 0u;
        r->p2_zero_hit_timer  = 0u;
        r->p1_combo_gauge_raw = 0u;
        r->p2_combo_gauge_raw = 0u;
    }

    e1 = rd32(A_P1_ENEMY_PTR);
    e2 = rd32(A_P2_ENEMY_PTR);
    if (ptr_ok(e1, ENEMY_SPAN) && ptr_ok(e2, ENEMY_SPAN)) {
        r->p1_enemy_total  = rd32(e1 + O_ENEMY_TOTAL);
        r->p2_enemy_total  = rd32(e2 + O_ENEMY_TOTAL);
        r->p1_enemy_fairy  = rd32(e1 + O_ENEMY_FAIRY);
        r->p2_enemy_fairy  = rd32(e2 + O_ENEMY_FAIRY);
        r->p1_enemy_boss   = rd32(e1 + O_ENEMY_BOSS);
        r->p2_enemy_boss   = rd32(e2 + O_ENEMY_BOSS);
        r->p1_enemy_charge = rd32(e1 + O_ENEMY_CHARGE);
        r->p2_enemy_charge = rd32(e2 + O_ENEMY_CHARGE);
        pick_boss(e1, &boss1);
        pick_boss(e2, &boss2);
        /* 弾・爆風・レーザーのフックが、撃った敵や倒された敵のスロットを計算するのに使う。 */
        g_side_enemy_mgr[0] = e1;
        g_side_enemy_mgr[1] = e2;
    } else {
        /* 前の対戦のアドレスを残さない。残すと次の対戦の敵を前の対戦の配列の中と間違えることがある。 */
        g_side_enemy_mgr[0] = 0u;
        g_side_enemy_mgr[1] = 0u;
        r->p1_enemy_total  = 0u;
        r->p2_enemy_total  = 0u;
        r->p1_enemy_fairy  = 0u;
        r->p2_enemy_fairy  = 0u;
        r->p1_enemy_boss   = 0u;
        r->p2_enemy_boss   = 0u;
        r->p1_enemy_charge = 0u;
        r->p2_enemy_charge = 0u;
        clear_boss(&boss1);
        clear_boss(&boss2);
    }
    r->p1_boss_type  = boss1.type;
    r->p2_boss_type  = boss2.type;
    r->p1_boss_sub   = boss1.sub;
    r->p2_boss_sub   = boss2.sub;
    r->p1_boss_depth = boss1.depth;
    r->p2_boss_depth = boss2.depth;
    r->p1_boss_hp    = boss1.hp;
    r->p2_boss_hp    = boss2.hp;
    /* このサイドにいるすべての敵のsub。pN_boss_subは代表の1体だけのsub。 */
    r->p1_enemy_sub_mask = boss1.sub_mask;
    r->p2_enemy_sub_mask = boss2.sub_mask;
    /* 種類ごとの数。bit0-7 = C2 / bit8-15 = C3 / bit16-23 = ボス。bit24-31は使わない。
     * ゲームが数えるenemy_bossは3つの合計で、出た直後の敵が抜けることがある。この数が正しいかを調べるのには使えない。 */
    r->p1_enemy_class_counts = (boss1.n_c2 & 0xFFu)
                             | ((boss1.n_c3 & 0xFFu) << 8)
                             | ((boss1.n_boss & 0xFFu) << 16);
    r->p2_enemy_class_counts = (boss2.n_c2 & 0xFFu)
                             | ((boss2.n_c3 & 0xFFu) << 8)
                             | ((boss2.n_boss & 0xFFu) << 16);
    /* 代表の敵の座標（float）。boss_typeが0なら0。 */
    r->p1_boss_pos_x = boss1.pos_x;
    r->p2_boss_pos_x = boss2.pos_x;
    r->p1_boss_pos_y = boss1.pos_y;
    r->p2_boss_pos_y = boss2.pos_y;

    r->internal_rank = rd32(A_INTERNAL_RANK);
    r->rank_interval = rd32(A_RANK_INTERVAL);
    r->rank_max      = rd32(A_RANK_MAX);
    if (flags & TICKBUS_FLAG_PLAYERS_VALID) {
        r->p1_charge = rd32(p1p + O_CHARGE);   /* float */
        r->p2_charge = rd32(p2p + O_CHARGE);
        r->p1_card_attack_level = rd32(p1p + O_CARD_ATK_LEVEL);
        r->p2_card_attack_level = rd32(p2p + O_CARD_ATK_LEVEL);
        r->p1_boss_card_attack_level = rd32(p1p + O_BOSS_CARD_ATK_LEVEL);
        r->p2_boss_card_attack_level = rd32(p2p + O_BOSS_CARD_ATK_LEVEL);
        /* 名前に_curが付くのはタイマーの今の値。付かない方は1フレーム前の値。 */
        r->p1_cpu_quick_timer_cur = rd32(p1p + O_CPU_QUICK_TIMER_CUR);
        r->p2_cpu_quick_timer_cur = rd32(p2p + O_CPU_QUICK_TIMER_CUR);
        r->p1_cpu_stand_timer_cur = rd32(p1p + O_CPU_STAND_TIMER_CUR);
        r->p2_cpu_stand_timer_cur = rd32(p2p + O_CPU_STAND_TIMER_CUR);
        r->p1_combo_gauge_cur     = rd32(p1p + O_COMBO_GAUGE_CUR);
        r->p2_combo_gauge_cur     = rd32(p2p + O_COMBO_GAUGE_CUR);
        r->p1_pos_x = rd32(p1p + O_POS_X);     /* float */
        r->p2_pos_x = rd32(p2p + O_POS_X);
        r->p1_pos_y = rd32(p1p + O_POS_Y);
        r->p2_pos_y = rd32(p2p + O_POS_Y);
        r->p1_white_bullet_points = rd32(p1p + O_WHITE_BULLET_POINTS);
        r->p2_white_bullet_points = rd32(p2p + O_WHITE_BULLET_POINTS);
        r->p1_ghost_points        = rd32(p1p + O_GHOST_POINTS);
        r->p2_ghost_points        = rd32(p2p + O_GHOST_POINTS);
        r->p1_ex_points           = rd32(p1p + O_EX_POINTS);
        r->p2_ex_points           = rd32(p2p + O_EX_POINTS);
        r->p1_cpu_charge_instruction = rd32(p1p + O_CPU_CHARGE_INSTR); /* float */
        r->p2_cpu_charge_instruction = rd32(p2p + O_CPU_CHARGE_INSTR);
        /* 自機が被弾する状態かどうかを決める2つの値。invincible_timerは符号付きだがビットのまま書く。 */
        r->p1_player_state = rd32(p1p + O_PLAYER_STATE);
        r->p2_player_state = rd32(p2p + O_PLAYER_STATE);
        r->p1_invincible_timer = rd32(p1p + O_INVINCIBLE_TIMER);
        r->p2_invincible_timer = rd32(p2p + O_INVINCIBLE_TIMER);
    } else {
        r->p1_charge = 0u;
        r->p2_charge = 0u;
        r->p1_card_attack_level = 0u;
        r->p2_card_attack_level = 0u;
        r->p1_boss_card_attack_level = 0u;
        r->p2_boss_card_attack_level = 0u;
        r->p1_cpu_quick_timer_cur = 0u;
        r->p2_cpu_quick_timer_cur = 0u;
        r->p1_cpu_stand_timer_cur = 0u;
        r->p2_cpu_stand_timer_cur = 0u;
        r->p1_combo_gauge_cur     = 0u;
        r->p2_combo_gauge_cur     = 0u;
        r->p1_pos_x = 0u;
        r->p2_pos_x = 0u;
        r->p1_pos_y = 0u;
        r->p2_pos_y = 0u;
        r->p1_white_bullet_points = 0u;
        r->p2_white_bullet_points = 0u;
        r->p1_ghost_points        = 0u;
        r->p2_ghost_points        = 0u;
        r->p1_ex_points           = 0u;
        r->p2_ex_points           = 0u;
        r->p1_cpu_charge_instruction = 0u;
        r->p2_cpu_charge_instruction = 0u;
        r->p1_player_state = 0u;
        r->p2_player_state = 0u;
        r->p1_invincible_timer = 0u;
        r->p2_invincible_timer = 0u;
    }

    b1 = rd32(A_P1_BULLET_PTR);
    b2 = rd32(A_P2_BULLET_PTR);
    /* 弾の配列があるオブジェクトのアドレス。読む側はpN_hit_obj_ptrとの差から、当たった弾のスロットを計算する。
     * メニューでの0や壊れた値も、pN_hit_obj_ptrと同じようにそのまま書く。そのためptr_ok()で調べる前に書く。 */
    r->p1_bullet_mgr = b1;
    r->p2_bullet_mgr = b2;
    if (ptr_ok(b1, BULLET_SPAN) && ptr_ok(b2, BULLET_SPAN)) {
        r->p1_bullet_fairy = rd32(b1 + O_BULLET_FAIRY);
        r->p2_bullet_fairy = rd32(b2 + O_BULLET_FAIRY);
        r->p1_bullet_rival = rd32(b1 + O_BULLET_RIVAL);
        r->p2_bullet_rival = rd32(b2 + O_BULLET_RIVAL);
        /* 弾とレーザーのフックが、どちらのサイドの弾かを調べるのに使う。どちらとも一致しない弾は記録されない。 */
        g_side_bullet_mgr[0] = b1;
        g_side_bullet_mgr[1] = b2;
    } else {
        g_side_bullet_mgr[0] = 0u;
        g_side_bullet_mgr[1] = 0u;
        r->p1_bullet_fairy = 0u;
        r->p2_bullet_fairy = 0u;
        r->p1_bullet_rival = 0u;
        r->p2_bullet_rival = 0u;
    }

    /* --- Ex（今の数と、このtickに新しく出た数） ----------------
     * zExAttackManagerは対戦中だけ有効で、メニューではNULL。 */
    ex = rd32(A_EX_MANAGER_PTR);
    if (ptr_ok(ex, EX_SPAN)) {
        unsigned int trig1 = 0u, trig2 = 0u;
        /* 別のzExAttackManagerになったら前のtickの値を消す。残すと同じスロットに最初に出たExを数え損なう。 */
        if (ex != g_ex_base) {
            g_ex_base = ex;
            clear_ex_prev();
        }
        for (i = 0u; i < EX_ITEM_SCAN; i++) {
            unsigned int item = ex + O_EX_ARRAY + i * EX_ITEM_SIZE;
            unsigned int inuse = (rd32(item + O_EX_ITEM_INUSE) != 0u) ? 1u : 0u;
            if (inuse && !g_ex_prev[i]) {
                /* 撃ったサイド（0 = 1P / 1 = 2P） */
                if (rd32(item + O_EX_ITEM_SIDE) == 0u)
                    trig1++;
                else
                    trig2++;
            }
            g_ex_prev[i] = (unsigned char)inuse;
        }
        r->p1_ex_active = rd32(ex + O_EX_ACTIVE);
        r->p2_ex_active = rd32(ex + O_EX_ACTIVE + 4u);
        r->p1_ex_triggered = trig1;
        r->p2_ex_triggered = trig2;
    } else {
        /* メニューなど。次の対戦の最初のExを数えられるように、前のtickの値を消す。 */
        if (g_ex_base != 0u) {
            g_ex_base = 0u;
            clear_ex_prev();
        }
        r->p1_ex_active = 0u;
        r->p2_ex_active = 0u;
        r->p1_ex_triggered = 0u;
        r->p2_ex_triggered = 0u;
    }

    /* --- リリーのカウンタ（1Pと2Pで共通）と、リプレイから再生された入力 --- */
    r->lily_counter = rd32(A_LILY_COUNTER);
    r->p1_input_replay = rd16z(A_INPUT_REPLAY_P1);
    r->p2_input_replay = rd16z(A_INPUT_REPLAY_P2);

    /* --- 乱数の状態。隣の+0x02を混ぜないようにu16で読む ---- */
    r->rng_state = rd16z(A_RNG_STATE);

    /* --- 被弾の基本ダメージ（0〜6） ---- */
    r->hit_damage_base = rd32(A_HIT_DAMAGE_BASE);

    /* --- 1つ前のtickの被弾 ----
     * 被弾していなければ0。被弾したかどうかはhit_kindのbit31で分かる。
     * 被弾していなくても必ず書く。書かないとリングを1周する前の値が残る。 */
    r->p1_hit_kind = hit_kind1;
    r->p1_hit_obj  = hit_obj1;
    r->p1_hit_laser_x = hit_lx1;
    r->p1_hit_laser_y = hit_ly1;
    r->p2_hit_laser_x = hit_lx2;
    r->p2_hit_laser_y = hit_ly2;
    /* 始点と角度を合わせると扇形に出たレーザーも1本に決まる。 */
    r->p1_hit_laser_angle = hit_la1;
    r->p2_hit_laser_angle = hit_la2;
    /* 当たった円の半径。Exの円に当たったときだけ0以外になる。 */
    r->p1_hit_elem_radius = hit_er1;
    r->p2_hit_elem_radius = hit_er2;
    r->p1_hit_x    = hit_x1;
    r->p1_hit_y    = hit_y1;
    r->p2_hit_kind = hit_kind2;
    r->p2_hit_obj  = hit_obj2;
    r->p2_hit_x    = hit_x2;
    r->p2_hit_y    = hit_y2;
    /* 当たった弾のアドレス。弾でなければ0。 */
    r->p1_hit_obj_ptr = hit_ptr1;
    r->p2_hit_obj_ptr = hit_ptr2;
    /* 1つ前のtickの速度係数と危険物リストの件数。どちらもpN_hit_list_countのbit31が1のときだけ有効。被弾と同じように必ず書く。 */
    r->p1_speed_mult = speed1;
    r->p2_speed_mult = speed2;
    r->p1_hit_list_count = hlist1;
    r->p2_hit_list_count = hlist2;

    /* ==== CPUの移動判断（CpuAI::on_tick = 0x004049A0）が使う値。両サイドで88個 =========
     * Level 60のCPUのサイドにだけ書き、ほかのサイドには0を書く。そのうちアイテムの32個だけはどちらのサイドにも書く。
     * 書かなかったための0か、値が0だったのかは、同じレコードのpN_controlとpN_cpu_levelで分かる。 */
    ai1 = ((flags & TICKBUS_FLAG_PLAYERS_VALID)
           && ctrl1 == CONTROL_CPU && clev1 == CPU_GATE_LEVEL) ? p1p : 0u;
    ai2 = ((flags & TICKBUS_FLAG_PLAYERS_VALID)
           && ctrl2 == CONTROL_CPU && clev2 == CPU_GATE_LEVEL) ? p2p : 0u;
    /* アイテムはCPUかどうかに関係なく読む。PLAYERS_VALIDは必ず調べる。調べないとNULLや壊れたポインタを読む。 */
    ip1 = (flags & TICKBUS_FLAG_PLAYERS_VALID) ? p1p : 0u;
    ip2 = (flags & TICKBUS_FLAG_PLAYERS_VALID) ? p2p : 0u;

    /* 今の方向に動き続ける残りフレーム数と、前のtickの方向。 */
    r->p1_cpu_dir_lock = ai1 ? rd32(ai1 + O_CPU_DIR_LOCK) : 0u;
    r->p2_cpu_dir_lock = ai2 ? rd32(ai2 + O_CPU_DIR_LOCK) : 0u;
    r->p1_cpu_prev_dir = ai1 ? rd32(ai1 + O_CPU_PREV_DIR) : 0u;
    r->p2_cpu_prev_dir = ai2 ? rd32(ai2 + O_CPU_PREV_DIR) : 0u;

    /* 選んだ方向の履歴。毎tickずれ、hist0が最新。 */
    r->p1_cpu_dir_hist0 = ai1 ? rd32(ai1 + O_CPU_DIR_HIST + 0u * CPU_HIST_STRIDE) : 0u;
    r->p1_cpu_dir_hist1 = ai1 ? rd32(ai1 + O_CPU_DIR_HIST + 1u * CPU_HIST_STRIDE) : 0u;
    r->p1_cpu_dir_hist2 = ai1 ? rd32(ai1 + O_CPU_DIR_HIST + 2u * CPU_HIST_STRIDE) : 0u;
    r->p1_cpu_dir_hist3 = ai1 ? rd32(ai1 + O_CPU_DIR_HIST + 3u * CPU_HIST_STRIDE) : 0u;
    r->p1_cpu_dir_hist4 = ai1 ? rd32(ai1 + O_CPU_DIR_HIST + 4u * CPU_HIST_STRIDE) : 0u;
    r->p1_cpu_dir_hist5 = ai1 ? rd32(ai1 + O_CPU_DIR_HIST + 5u * CPU_HIST_STRIDE) : 0u;
    r->p1_cpu_dir_hist6 = ai1 ? rd32(ai1 + O_CPU_DIR_HIST + 6u * CPU_HIST_STRIDE) : 0u;
    r->p1_cpu_dir_hist7 = ai1 ? rd32(ai1 + O_CPU_DIR_HIST + 7u * CPU_HIST_STRIDE) : 0u;
    r->p2_cpu_dir_hist0 = ai2 ? rd32(ai2 + O_CPU_DIR_HIST + 0u * CPU_HIST_STRIDE) : 0u;
    r->p2_cpu_dir_hist1 = ai2 ? rd32(ai2 + O_CPU_DIR_HIST + 1u * CPU_HIST_STRIDE) : 0u;
    r->p2_cpu_dir_hist2 = ai2 ? rd32(ai2 + O_CPU_DIR_HIST + 2u * CPU_HIST_STRIDE) : 0u;
    r->p2_cpu_dir_hist3 = ai2 ? rd32(ai2 + O_CPU_DIR_HIST + 3u * CPU_HIST_STRIDE) : 0u;
    r->p2_cpu_dir_hist4 = ai2 ? rd32(ai2 + O_CPU_DIR_HIST + 4u * CPU_HIST_STRIDE) : 0u;
    r->p2_cpu_dir_hist5 = ai2 ? rd32(ai2 + O_CPU_DIR_HIST + 5u * CPU_HIST_STRIDE) : 0u;
    r->p2_cpu_dir_hist6 = ai2 ? rd32(ai2 + O_CPU_DIR_HIST + 6u * CPU_HIST_STRIDE) : 0u;
    r->p2_cpu_dir_hist7 = ai2 ? rd32(ai2 + O_CPU_DIR_HIST + 7u * CPU_HIST_STRIDE) : 0u;

    /* 弾避けで選んだ方向の履歴。hist0が最新。
     * cpu_dir_lockが0でない間は、履歴がずれずにhist0だけが上書きされる。cpu_dir_lockと一緒に読むこと。 */
    r->p1_cpu_dodge_dir_hist0 = ai1 ? rd32(ai1 + O_CPU_DODGE_DIR_HIST + 0u * CPU_HIST_STRIDE) : 0u;
    r->p1_cpu_dodge_dir_hist1 = ai1 ? rd32(ai1 + O_CPU_DODGE_DIR_HIST + 1u * CPU_HIST_STRIDE) : 0u;
    r->p1_cpu_dodge_dir_hist2 = ai1 ? rd32(ai1 + O_CPU_DODGE_DIR_HIST + 2u * CPU_HIST_STRIDE) : 0u;
    r->p1_cpu_dodge_dir_hist3 = ai1 ? rd32(ai1 + O_CPU_DODGE_DIR_HIST + 3u * CPU_HIST_STRIDE) : 0u;
    r->p1_cpu_dodge_dir_hist4 = ai1 ? rd32(ai1 + O_CPU_DODGE_DIR_HIST + 4u * CPU_HIST_STRIDE) : 0u;
    r->p1_cpu_dodge_dir_hist5 = ai1 ? rd32(ai1 + O_CPU_DODGE_DIR_HIST + 5u * CPU_HIST_STRIDE) : 0u;
    r->p1_cpu_dodge_dir_hist6 = ai1 ? rd32(ai1 + O_CPU_DODGE_DIR_HIST + 6u * CPU_HIST_STRIDE) : 0u;
    r->p1_cpu_dodge_dir_hist7 = ai1 ? rd32(ai1 + O_CPU_DODGE_DIR_HIST + 7u * CPU_HIST_STRIDE) : 0u;
    r->p2_cpu_dodge_dir_hist0 = ai2 ? rd32(ai2 + O_CPU_DODGE_DIR_HIST + 0u * CPU_HIST_STRIDE) : 0u;
    r->p2_cpu_dodge_dir_hist1 = ai2 ? rd32(ai2 + O_CPU_DODGE_DIR_HIST + 1u * CPU_HIST_STRIDE) : 0u;
    r->p2_cpu_dodge_dir_hist2 = ai2 ? rd32(ai2 + O_CPU_DODGE_DIR_HIST + 2u * CPU_HIST_STRIDE) : 0u;
    r->p2_cpu_dodge_dir_hist3 = ai2 ? rd32(ai2 + O_CPU_DODGE_DIR_HIST + 3u * CPU_HIST_STRIDE) : 0u;
    r->p2_cpu_dodge_dir_hist4 = ai2 ? rd32(ai2 + O_CPU_DODGE_DIR_HIST + 4u * CPU_HIST_STRIDE) : 0u;
    r->p2_cpu_dodge_dir_hist5 = ai2 ? rd32(ai2 + O_CPU_DODGE_DIR_HIST + 5u * CPU_HIST_STRIDE) : 0u;
    r->p2_cpu_dodge_dir_hist6 = ai2 ? rd32(ai2 + O_CPU_DODGE_DIR_HIST + 6u * CPU_HIST_STRIDE) : 0u;
    r->p2_cpu_dodge_dir_hist7 = ai2 ? rd32(ai2 + O_CPU_DODGE_DIR_HIST + 7u * CPU_HIST_STRIDE) : 0u;

    /* 落ちているアイテム4個。_validが0ならほかの3つには前のアイテムの値が残っている。DLLでは調べずにそのまま書く。
     * レコードのバージョン（RECORD_VERSION）が15以前の記録ではLevel 60のCPUでないサイドは記録していないので0になっている。 */
    r->p1_item0_kind = ip1 ? rd32(ip1 + O_ITEM_ARRAY + 0u * ITEM_STRIDE + O_ITEM_KIND) : 0u;
    r->p1_item0_x = ip1 ? rd32(ip1 + O_ITEM_ARRAY + 0u * ITEM_STRIDE + O_ITEM_X) : 0u;
    r->p1_item0_y = ip1 ? rd32(ip1 + O_ITEM_ARRAY + 0u * ITEM_STRIDE + O_ITEM_Y) : 0u;
    r->p1_item0_valid = ip1 ? rd32(ip1 + O_ITEM_ARRAY + 0u * ITEM_STRIDE + O_ITEM_VALID) : 0u;
    r->p1_item1_kind = ip1 ? rd32(ip1 + O_ITEM_ARRAY + 1u * ITEM_STRIDE + O_ITEM_KIND) : 0u;
    r->p1_item1_x = ip1 ? rd32(ip1 + O_ITEM_ARRAY + 1u * ITEM_STRIDE + O_ITEM_X) : 0u;
    r->p1_item1_y = ip1 ? rd32(ip1 + O_ITEM_ARRAY + 1u * ITEM_STRIDE + O_ITEM_Y) : 0u;
    r->p1_item1_valid = ip1 ? rd32(ip1 + O_ITEM_ARRAY + 1u * ITEM_STRIDE + O_ITEM_VALID) : 0u;
    r->p1_item2_kind = ip1 ? rd32(ip1 + O_ITEM_ARRAY + 2u * ITEM_STRIDE + O_ITEM_KIND) : 0u;
    r->p1_item2_x = ip1 ? rd32(ip1 + O_ITEM_ARRAY + 2u * ITEM_STRIDE + O_ITEM_X) : 0u;
    r->p1_item2_y = ip1 ? rd32(ip1 + O_ITEM_ARRAY + 2u * ITEM_STRIDE + O_ITEM_Y) : 0u;
    r->p1_item2_valid = ip1 ? rd32(ip1 + O_ITEM_ARRAY + 2u * ITEM_STRIDE + O_ITEM_VALID) : 0u;
    r->p1_item3_kind = ip1 ? rd32(ip1 + O_ITEM_ARRAY + 3u * ITEM_STRIDE + O_ITEM_KIND) : 0u;
    r->p1_item3_x = ip1 ? rd32(ip1 + O_ITEM_ARRAY + 3u * ITEM_STRIDE + O_ITEM_X) : 0u;
    r->p1_item3_y = ip1 ? rd32(ip1 + O_ITEM_ARRAY + 3u * ITEM_STRIDE + O_ITEM_Y) : 0u;
    r->p1_item3_valid = ip1 ? rd32(ip1 + O_ITEM_ARRAY + 3u * ITEM_STRIDE + O_ITEM_VALID) : 0u;
    r->p2_item0_kind = ip2 ? rd32(ip2 + O_ITEM_ARRAY + 0u * ITEM_STRIDE + O_ITEM_KIND) : 0u;
    r->p2_item0_x = ip2 ? rd32(ip2 + O_ITEM_ARRAY + 0u * ITEM_STRIDE + O_ITEM_X) : 0u;
    r->p2_item0_y = ip2 ? rd32(ip2 + O_ITEM_ARRAY + 0u * ITEM_STRIDE + O_ITEM_Y) : 0u;
    r->p2_item0_valid = ip2 ? rd32(ip2 + O_ITEM_ARRAY + 0u * ITEM_STRIDE + O_ITEM_VALID) : 0u;
    r->p2_item1_kind = ip2 ? rd32(ip2 + O_ITEM_ARRAY + 1u * ITEM_STRIDE + O_ITEM_KIND) : 0u;
    r->p2_item1_x = ip2 ? rd32(ip2 + O_ITEM_ARRAY + 1u * ITEM_STRIDE + O_ITEM_X) : 0u;
    r->p2_item1_y = ip2 ? rd32(ip2 + O_ITEM_ARRAY + 1u * ITEM_STRIDE + O_ITEM_Y) : 0u;
    r->p2_item1_valid = ip2 ? rd32(ip2 + O_ITEM_ARRAY + 1u * ITEM_STRIDE + O_ITEM_VALID) : 0u;
    r->p2_item2_kind = ip2 ? rd32(ip2 + O_ITEM_ARRAY + 2u * ITEM_STRIDE + O_ITEM_KIND) : 0u;
    r->p2_item2_x = ip2 ? rd32(ip2 + O_ITEM_ARRAY + 2u * ITEM_STRIDE + O_ITEM_X) : 0u;
    r->p2_item2_y = ip2 ? rd32(ip2 + O_ITEM_ARRAY + 2u * ITEM_STRIDE + O_ITEM_Y) : 0u;
    r->p2_item2_valid = ip2 ? rd32(ip2 + O_ITEM_ARRAY + 2u * ITEM_STRIDE + O_ITEM_VALID) : 0u;
    r->p2_item3_kind = ip2 ? rd32(ip2 + O_ITEM_ARRAY + 3u * ITEM_STRIDE + O_ITEM_KIND) : 0u;
    r->p2_item3_x = ip2 ? rd32(ip2 + O_ITEM_ARRAY + 3u * ITEM_STRIDE + O_ITEM_X) : 0u;
    r->p2_item3_y = ip2 ? rd32(ip2 + O_ITEM_ARRAY + 3u * ITEM_STRIDE + O_ITEM_Y) : 0u;
    r->p2_item3_valid = ip2 ? rd32(ip2 + O_ITEM_ARRAY + 3u * ITEM_STRIDE + O_ITEM_VALID) : 0u;

    /* CPUが向かう目標の座標（float）。目標がなければ-1000.0。 */
    r->p1_cpu_target_x = ai1 ? rd32(ai1 + O_CPU_TARGET_X) : 0u;
    r->p2_cpu_target_x = ai2 ? rd32(ai2 + O_CPU_TARGET_X) : 0u;
    r->p1_cpu_target_y = ai1 ? rd32(ai1 + O_CPU_TARGET_Y) : 0u;
    r->p2_cpu_target_y = ai2 ? rd32(ai2 + O_CPU_TARGET_Y) : 0u;

    /* CPUが狙う敵の座標と種別のフラグ。敵のポインタはptr_ok()で調べ、読めなければ0を書く。
     * EnemyManagerは、上でptr_ok()を通したg_side_enemy_mgrを使う（読めないtickは0）。 */
    emgr1 = ai1 ? g_side_enemy_mgr[0] : 0u;
    emgr2 = ai2 ? g_side_enemy_mgr[1] : 0u;
    prio1 = emgr1 ? rd32(emgr1 + O_ENEMY_AI_PRIO) : 0u;
    prio2 = emgr2 ? rd32(emgr2 + O_ENEMY_AI_PRIO) : 0u;
    first1 = emgr1 ? rd32(emgr1 + O_ENEMY_AI_FIRST) : 0u;
    first2 = emgr2 ? rd32(emgr2 + O_ENEMY_AI_FIRST) : 0u;
    if (!ptr_ok(prio1, AI_TARGET_SPAN)) prio1 = 0u;
    if (!ptr_ok(prio2, AI_TARGET_SPAN)) prio2 = 0u;
    if (!ptr_ok(first1, AI_TARGET_SPAN)) first1 = 0u;
    if (!ptr_ok(first2, AI_TARGET_SPAN)) first2 = 0u;
    r->p1_enemy_prio_x = prio1 ? rd32(prio1 + O_Z_POS_X) : 0u;
    r->p1_enemy_prio_y = prio1 ? rd32(prio1 + O_Z_POS_Y) : 0u;
    r->p1_enemy_prio_flags = prio1 ? rd32(prio1 + O_Z_CAT) : 0u;
    r->p2_enemy_prio_x = prio2 ? rd32(prio2 + O_Z_POS_X) : 0u;
    r->p2_enemy_prio_y = prio2 ? rd32(prio2 + O_Z_POS_Y) : 0u;
    r->p2_enemy_prio_flags = prio2 ? rd32(prio2 + O_Z_CAT) : 0u;
    r->p1_enemy_first_x = first1 ? rd32(first1 + O_Z_POS_X) : 0u;
    r->p1_enemy_first_y = first1 ? rd32(first1 + O_Z_POS_Y) : 0u;
    r->p1_enemy_first_flags = first1 ? rd32(first1 + O_Z_CAT) : 0u;
    r->p2_enemy_first_x = first2 ? rd32(first2 + O_Z_POS_X) : 0u;
    r->p2_enemy_first_y = first2 ? rd32(first2 + O_Z_POS_Y) : 0u;
    r->p2_enemy_first_flags = first2 ? rd32(first2 + O_Z_CAT) : 0u;

    /* 低速移動の係数（float）。1.0 = 通常 / 0.5 = 低速中。
     * 書かないサイドには0が入る。どのサイドに書いたかは値ではなくpN_controlとpN_cpu_levelで調べる。 */
    r->p1_slow_mult_x = ai1 ? rd32(ai1 + O_SLOW_MULT_X) : 0u;
    r->p2_slow_mult_x = ai2 ? rd32(ai2 + O_SLOW_MULT_X) : 0u;
    r->p1_slow_mult_y = ai1 ? rd32(ai1 + O_SLOW_MULT_Y) : 0u;
    r->p2_slow_mult_y = ai2 ? rd32(ai2 + O_SLOW_MULT_Y) : 0u;

    /* OSの時刻。毎tick同じ位置で読むので前のtickとの差がtickの間隔になる。
     * この後の座標リングへのコピーにかかる時間は、この値からは分からない。 */
    r->os_interrupt_time_lo = rd32(A_INTERRUPT_TIME_LO);
    r->os_tick_count_lo     = rd32(A_OS_TICK_COUNT_LO);

    /* 名前のない予備も0で埋める。rはvolatileなのでこのループはmemsetに置き換わらない（build.batが調べる）。 */
    for (i = 0u; i < TICKBUS_RECORD_TAIL_COUNT; i++)
        r->reserved_tail[i] = 0u;

    /* --- 座標リング ------------------------------------
     * 主レコードを公開する直前に書く。主レコードNを読めたら座標レコードNも書き終わっているので読む側は主リングのwrite_indexだけを見ればよい。
     * 座標リングがなければcoord_ring_stateは0になる。 */
    r->coord_ring_state = coord_write(idx, b1, b2, e1, e2, ex, p1p, p2p, blast_n,
                                      hl_n1, hl_n2);

    tickbus_end_write(h, r, idx);
}
