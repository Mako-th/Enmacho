/* ---------------------------------------------------------------------------
 * TH09 tick hook - フック（inline detour）の設置と復元、DLLの中で共有する変数と関数の宣言
 * ------------------------------------------------------------------------- */
#ifndef TH09_DETOUR_H
#define TH09_DETOUR_H

#include "tickbus.h"

/* --- フック地点の番号 -------------------------------------
 * detour.cのサイトテーブル（k_sites）の添字。アドレス・書き換える長さ・元のバイト列・引数に使うレジスタはその表で決める。
 * th09.exeはImageBase = 0x00400000でASLRがないのでアドレスは固定。
 *
 *   CAPTURE    0x0042C700  UpdateFuncRegistry::run_all_on_tickのエントリ。1tickに1回
 *   INPUT_FEED 0x0042AD3F  InputManager::feed（ecx = index、edx = マスク）の中。引数のマスクを入力として書き込む関数
 *                          実プレイでは呼ばれない（リプレイ再生用と思われる）。this = ecx
 *   INPUT_POLL 0x0042BE0B  InputManager::poll（ecx = index）の中。DirectInputを自分で読む関数。実プレイで動くのはこちら
 *                          this = edi（0x0042B865のimulで計算した値）
 *   HIT        0x0041E8DA  被弾判定0x0041E8B0の中。被弾したときだけ通る
 *                          eax = 直前のcall 0x0041DA70が返した「当たった要素」
 *   SPEED_RESET 0x0041BA80 1フレーム分の一時的な状態を1.0に戻す関数のエントリ。1tickに2回（1Pと2P）
 *                          呼び出し元はPlayer::on_tickの末尾の0x0041EAE0だけ
 *                          メディスンの速度係数と危険物リスト（当たり判定の候補）の両方がまだ残っているのはこの時点だけ
 *                          この関数はthisを取らず、呼び出し元のesiをzPlayerとして使う。そのためesiを渡す
 *   BULLET_LO  0x00413164  弾を出す関数0x004130F0（低プール）がアロケータ0x00412960から戻った直後
 *                          eax = 確保したzBullet*、esi = shooter、ebp = 0x004130F0のフレーム
 *   BULLET_HI  0x00413234  高プール用の関数0x004131C0の同じ場所
 *   ALLOC_FAIL_LO 0x00412A33 / ALLOC_FAIL_HI 0x00412B43
 *                          アロケータに空き枠がないときのreturn
 *                          このときは使用中の別の弾が返る。ここで記録しておかないとその弾に誤った由来を書いてしまう
 *   ENEMY_BLAST 0x0041D110: 撃破の爆風を作る関数のエントリ。呼び出し元は0x004104AFだけなので実際に出た爆風だけを記録できる
 *                          esi = 死んだzEnemy、edi = 中心の座標
 *   LASER_BORN 0x00413366  レーザーを出す関数0x00413290の中。使用中を表す値に1を書く直前。呼び出し元は0x0040A58Fだけ
 *                          esi = 新しいレーザー、edi = 撃つ設定（敵 + 0x30C4）
 *   EX_BORN    0x00415309  Exを作る関数0x004151F0の中。枠を書き終えてtype別の初期化関数を呼ぶ直前。Exを作るのはこの関数だけ
 *                          esi = 新しいEx枠、ebp = 0x004151F0のフレーム
 *
 * 入力の2か所はどちらも1tickに3回（InputManagerの[0]・[1]・[2]）通る。
 * 入力を書き込むのはthisが0x004ACF34（[2]。キーボードとパッドの合成）のときだけ。 */
#define DETOUR_SITE_CAPTURE       0u
#define DETOUR_SITE_INPUT_FEED    1u
#define DETOUR_SITE_INPUT_POLL    2u
#define DETOUR_SITE_HIT           3u
#define DETOUR_SITE_SPEED_RESET   4u
#define DETOUR_SITE_BULLET_LO     5u
#define DETOUR_SITE_BULLET_HI     6u
#define DETOUR_SITE_ALLOC_FAIL_LO 7u
#define DETOUR_SITE_ALLOC_FAIL_HI 8u
#define DETOUR_SITE_ENEMY_BLAST   9u
#define DETOUR_SITE_LASER_BORN    10u
#define DETOUR_SITE_EX_BORN       11u
#define DETOUR_SITE_COUNT         12u

/* 1つのサイトからフックの関数へ渡せる引数の最大数。
 * 表のpush_opsの順にpushしてcallし、戻ったら`add esp,4*n`で捨てる。cdeclなので表の先頭がC側の最後の引数になる。
 * 最多はBULLET_LO / BULLET_HIの3つ（eax・esi・ebp）。ENEMY_BLASTとLASER_BORN（edi・esi）とEX_BORN（ebp・esi）は2つ。 */
#define DETOUR_MAX_PUSH_OPS 3u

/* 書き換える長さの最大。元のバイト列を入れる固定長配列の大きさに使う。
 * 最長はLASER_BORNの10バイト（1命令が10バイトなので短くできない）。
 * CAPTUREは7バイト。HITは5バイトで、7にすると直後の相対分岐までトランポリンへコピーすることになるので広げない。SPEED_RESETは6バイトで、5にすると命令の途中で切れる。 */
#define DETOUR_MAX_PATCH_LEN 10u

/* 止めたスレッドが書き換える範囲を実行中だったときにやり直す回数と待ち時間（ms） */
#define DETOUR_SUSPEND_RETRIES 20
#define DETOUR_RETRY_WAIT_MS   4

/* 一度に止められるスレッド数の上限。ヒープを使わないので固定長の配列に入れる。超えたら何も書き換えない。 */
#define DETOUR_MAX_THREADS 256

/* トランポリン1つの大きさ（バイト）。最長はLASER_BORNの3+2+5+3+2+10+5 = 30バイト。
 * 解放はしない。実行中のスレッドが中にいるかもしれないため。 */
#define DETOUR_TRAMPOLINE_SIZE 64

/* --- フックの設置と復元 --------------------------------------------------
 * siteはDETOUR_SITE_*。戻り値: 0 = 成功、それ以外 = TICKBUS_ERR_*（siteが範囲外ならTICKBUS_ERR_BAD_SITE）。
 *
 * fnはフック地点を通るたびに呼ばれる関数。どれもcdeclで戻り値はvoid、引数はunsigned int。
 * 渡す引数はサイトごとに違う（フックした時点のレジスタの値。detour.cのpush_ops）:
 *   CAPTURE             なし
 *   INPUT_FEED          (ecx)
 *   INPUT_POLL          (edi)
 *   HIT                 (eax)
 *   SPEED_RESET         (esi)
 *   BULLET_LO/HI        (eax, esi, ebp)
 *   ALLOC_FAIL_LO/HI    なし
 *   ENEMY_BLAST         (esi, edi) = (死んだzEnemy, 中心の座標)
 *   LASER_BORN          (esi, edi) = (新しいレーザー, 撃つ設定)
 *   EX_BORN             (esi, ebp) = (新しいEx枠, 0x004151F0のフレーム) */
unsigned int detour_install(unsigned int site, void *fn);
unsigned int detour_remove(unsigned int site);
int          detour_is_installed(unsigned int site);
unsigned int detour_site_addr(unsigned int site);   /* siteが範囲外なら0 */

/* --- 走査中の書き換え（tickbus.hのTICKBUS_FAST_*） ------------------------
 * param: TICKBUS_FAST_QUERY = 調べるだけ、APPLY = 書き換える、RESTORE = 戻す。APPLYのときは速さの上限も入れる
 * 戻り値: TICKBUS_FAST_PACK(err, state)
 * Win32 APIを呼ぶのでフックの中からは呼ばない。呼ぶのはhook_main.cのエクスポート関数だけ（注入した側のスレッドで動く）。 */
unsigned int fast_scan(unsigned int param);

#define FAST_CALL_LEN         5u        /* 書き換える長さ（`E8 rel32`か、同じ長さの命令） */

/* 1フレームの始まりの待ち。素のゲームは`call 0x42cc90`（時計）の後、次の時刻になるまで先へ進まない。
 * vpatchとAdonisは`E8 rel32` + `EB 42`にして自分の関数で待ち、HiganRToolは呼び先だけを変えて自分の関数で待つ。
 * どれも`E8 rel32`なので呼び先を`wait_stub`に変えれば同じように引き受けられる。
 * 飛ばすときに進む先は、3つのツールが待った後に進む先と同じ。 */
#define FAST_WAIT_ADDR        0x0042DC44u
#define FAST_WAIT_RESUME      0x0042DC8Du

/* 画面の表示。素のゲームは`mov 0x4b3108,%eax`からの命令の並びでPresentを呼ぶ。
 * vpatchとAdonisは`E8 rel32` + `EB 3A`にして自分の関数で表示する。 */
#define FAST_PRESENT_ADDR     0x0042DB59u
#define FAST_PRESENT_RESUME   0x0042DB9Au

/* 効果音とBGMを鳴らす処理が、設定を読む命令（`mov <設定>,%al` = `A0 imm32`）。
 * 効果音は処理のエントリで、直後の`test %al,%al`と`je`により0なら1つも鳴らさない。
 * BGMは曲を鳴らす0x00431930の中で、1（WAV）でも2（MIDI）でもなければ何も鳴らさずに戻る。曲を止める処理（0x0042FD30）は別に設定を読むので、
 * 走査の前から鳴っているタイトルの曲は、リプレイが始まるときにゲームが止める。
 * 読む場所をこのDLLの`g_se_mode`と`g_bgm_mode`に変える。設定の値は書き換えない。
 * ゲームは終了時に設定をth09.cfgへ保存するので、書き換えると走査中にゲームを閉じた人の設定が変わってしまう。 */
#define FAST_READ_LEN         5u        /* 書き換える長さ（`A0 imm32`） */
#define FAST_SE_ADDR          0x0043F633u
#define FAST_SE_MODE          0x004B3537u
#define FAST_BGM_ADDR         0x0043196Bu
#define FAST_BGM_MODE         0x004B3536u

/* --- DLLの中で共有する変数（定義はcapture.c） ----------------------------
 * フックの中（ゲームのスレッド）とエクスポート関数（注入した側のスレッド）の両方から使うのでvolatileにする。フックの中から読む変数は最小限にする。 */
extern volatile unsigned int g_no_draw;       /* 0以外なら画面を表示しない */
extern volatile unsigned int g_no_wait;       /* 0以外ならフレームの待ちを飛ばす */
extern volatile unsigned int g_battle_idle;   /* 0以外なら試合が進んでいない（読み込み中・メニューなど） */
extern volatile unsigned char g_se_mode;      /* 効果音を鳴らすかどうか。ゲームが設定の代わりに読む */
extern volatile unsigned char g_bgm_mode;     /* BGMの鳴らし方。ゲームが設定の代わりに読む */
void capture_update_sound_modes(void);        /* g_se_modeとg_bgm_modeを今の設定に合わせる */
void capture_drop_command(void);              /* 受け取ってある入力コマンドを取り消す */
extern volatile TickBusHeader *g_tickbus;     /* Tick Bus。開いていなければNULLで何も書かない */
/* 座標リング（Coord Bus）。任意なので、なければNULLのままで何も書かない。
 * ヘッダの`enable`を0にすると開いたまま書き込みだけが止まる。 */
extern volatile CoordBusHeader *g_coordbus;
extern volatile unsigned int   g_coord_ticks;    /* 座標レコードを書いた回数 */
extern volatile unsigned int   g_coord_skipped;  /* ヘッダのenableが0なので書かなかった回数 */
extern volatile unsigned int   g_hook_state;  /* TICKBUS_STATE_* */
extern volatile unsigned int   g_last_error;  /* TICKBUS_ERR_* */
extern volatile unsigned int   g_tick_count;  /* CAPTUREのフックが動いた回数。Tick Busがなくても数える */
extern volatile unsigned int   g_input_ticks;      /* FEEDのフックがInputManager[2]で動いた回数 */
extern volatile unsigned int   g_input_poll_ticks; /* POLLのフックがInputManager[2]で動いた回数 */
extern volatile unsigned int   g_input_hits;       /* 2つの入力フックが動いた回数の合計。InputManager[2]以外の分も入る */
extern volatile unsigned int   g_hit_ticks;        /* 被弾のフックが動いた回数（1Pと2Pの合計） */
extern volatile unsigned int   g_speed_ticks;      /* 速度係数のフックが動いた回数（1Pと2Pの合計） */
/* 弾の由来。弾が出た瞬間にDLLの中の配列（影配列）へ記録し、座標リングに書くときに弾の`state`へ入れる。
 * hitsが増えない = 対戦していない、droppedだけが増える = 空き枠がないか、どの枠の弾かを特定できない。 */
extern volatile unsigned int   g_origin_hits;      /* 影配列に由来を書いた回数 */
extern volatile unsigned int   g_origin_dropped;   /* 由来を書かずに捨てた回数（空き枠がない場合を含む） */
/* 4つのフックが全部入っているか。レコードのCOORDBUS_FLAG_BULLET_ORIGINになる。 */
extern volatile unsigned int   g_origin_armed;
/* 敵の`kind`に種別インデックス（`zEnemy+0x3368`）を入れられなかった枠の延べ数。座標リングのヘッダの`enemy_kind_clash`にも書く。
 * 種別インデックスは`kind`の元の値がbit15以上を使わないという前提で上位のビットに入れている。
 * 使っている枠（COORDBUS_ENEMY_KIND_CLASH_MASK）は元の値のまま書いて数える。0なら前提は成り立っている。 */
extern volatile unsigned int   g_enemy_kind_clash;
/* 撃破の爆風。hits / dropped / armedの3つで、記録がない理由を弾の由来と同じように見分ける。 */
extern volatile unsigned int   g_blast_hits;     /* 影配列に記録した爆風の数 */
extern volatile unsigned int   g_blast_dropped;  /* 捨てた爆風の数（枠が足りない・どの敵か特定できない・ポインタが無効） */
/* フックが入っているか。レコードのCOORDBUS_FLAG_ENEMY_BLASTになる。 */
extern volatile unsigned int   g_blast_armed;
/* 危険物リストの要素。速度係数のフック（SPEED_RESET）で一緒に読むので専用のフックはない。
 * armed = 速度係数のフックが入っているか
 * clamped = ゲーム側の件数が枠の数（128）を超えた延べ数。0なら1度も超えていない */
extern volatile unsigned int   g_hitlist_armed;
extern volatile unsigned int   g_hitlist_clamped;
/* レーザーの由来。3つの変数の意味は爆風と同じ。 */
extern volatile unsigned int   g_laser_origin_hits;     /* 影配列に由来を書いた回数 */
extern volatile unsigned int   g_laser_origin_dropped;  /* 由来を書かずに捨てた回数（1P / 2Pか枠を特定できない） */
/* フックが入っているか。レコードのCOORDBUS_FLAG_LASER_ORIGINになる。 */
extern volatile unsigned int   g_laser_origin_armed;
/* Exの種類番号。3つの変数の意味は爆風と同じ。 */
extern volatile unsigned int   g_ex_type_hits;     /* 影配列に種類番号を書いた回数 */
extern volatile unsigned int   g_ex_type_dropped;  /* 枠か種類番号が範囲外なので捨てた回数 */
/* フックが入っているか。レコードのCOORDBUS_FLAG_EX_TYPEになる。 */
extern volatile unsigned int   g_ex_type_armed;

/* トランポリンから呼ばれる関数。中でしてはいけないことはcapture.cの先頭にある。 */
void tickhook_capture(void);
void tickhook_input(unsigned int im_ptr);        /* FEED: im_ptr = フック地点のecx */
void tickhook_input_poll(unsigned int im_ptr);   /* POLL: im_ptr = フック地点のedi */
void tickhook_hit(unsigned int elem_ptr);        /* HIT:  elem_ptr = フック地点のeax */
/* SPEED_RESET: player_ptr = フック時点のesi（zPlayer） */
void tickhook_speed_reset(unsigned int player_ptr);
/* BULLET_LO / BULLET_HI: eax = 確保したzBullet*、esi = shooter、ebp = 弾を出す関数のフレーム。
 * 受け付ける枠番号がプールで違うので関数を分ける（低 = 0〜174、高 = 176〜535）。
 * まとめると配列の終端の目印の枠や隣のプールの枠まで受け付けてしまう。 */
void tickhook_bullet_lo(unsigned int bullet_ptr, unsigned int shooter, unsigned int frame);
void tickhook_bullet_hi(unsigned int bullet_ptr, unsigned int shooter, unsigned int frame);
/* ALLOC_FAIL_LO / ALLOC_FAIL_HI: 空き枠がなかったことを記録するだけ。
 * 直後に必ず動くtickhook_bullet_*がこの記録を見て、由来を書かずに記録を消す。 */
void tickhook_alloc_fail(void);
/* 弾の由来の影配列を0にする。注入するときにフックの外から呼ぶ。 */
void tickhook_reset_bullet_origin(void);
/* ENEMY_BLAST: esi = 死んだzEnemy、edi = 爆風の中心の座標。
 * そのtickに出た爆風を影配列に足す。次のtickhook_captureがレコードにコピーして空にする。 */
void tickhook_enemy_blast(unsigned int enemy_ptr, unsigned int pos_ptr);
/* 爆風の影配列を空にする。注入するときにフックの外から呼ぶ。 */
void tickhook_reset_enemy_blast(void);
/* 危険物リストの影配列を空にする。注入するときにフックの外から呼ぶ。 */
void tickhook_reset_hitlist(void);
/* LASER_BORN: esi = 新しいレーザー、edi = 撃つ設定（敵 + 0x30C4）。
 * レーザーを出した敵の枠番号とその敵が実行中のsub番号を影配列に記録する。座標リングに書くときにレーザーの`state`の使われていないビットへ入れる。 */
void tickhook_laser_born(unsigned int laser_ptr, unsigned int shooter_cfg);
/* レーザーの由来の影配列を空にする。注入するときにフックの外から呼ぶ。 */
void tickhook_reset_laser_origin(void);
/* EX_BORN: esi = 新しいEx枠、ebp = Exを作る関数0x004151F0のフレーム。
 * 種類番号を影配列に記録する。座標リングに書くときに`ex_variant`の上位16bitへ入れる。 */
void tickhook_ex_born(unsigned int item_ptr, unsigned int frame);
/* Exの種類番号の影配列を空にする。注入するときにフックの外から呼ぶ。 */
void tickhook_reset_ex_type(void);

#endif /* TH09_DETOUR_H */
