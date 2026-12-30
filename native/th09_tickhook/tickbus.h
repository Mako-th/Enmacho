/* ---------------------------------------------------------------------------
 * TH09 tick hook - Tick Busの共有メモリの構造（C側の原本）
 *
 * ゲームに注入したDLLがゲームの状態を1tickに1レコード書き、別のプロセスのアプリ（C#のTH09.TickBus）が読む。
 * 共有メモリは2つある。
 *   主リング（Tick Bus）    対戦の状態。このファイルの前半のTICKBUS_*
 *   座標リング（Coord Bus） 弾・敵・レーザー・Ex・自機ショットの座標。後半のCOORDBUS_*
 * C#側にも同じ値の定義がある。レイアウトを変えるときは両方を直してバージョンを上げる。読む側はバージョンが違う共有メモリを拒否する。
 *
 * レコードに入れる値の約束:
 *   - 言語に固有の型は使わずu32だけを入れる
 *   - floatは計算せずIEEE754のビットのままu32で書く。フックの中でx87 / SSEのレジスタを変えないため
 *   - 文字列と64bitの値は入れない。ポインタはアドレスをu32のまま入れ、OSの時刻は下位32bitだけを入れる
 *
 * このファイルは <windows.h> を使わない。フックの中で動くcapture.cがWin32 APIを呼ばないため。
 * ------------------------------------------------------------------------- */
#ifndef TH09_TICKBUS_H
#define TH09_TICKBUS_H

#include <stddef.h>   /* offsetof（静的アサート用。実行時コードは出ない） */

/* --- 名前とサイズ ------------------------------------------------------- */
#define TICKBUS_NAME_W          L"Local\\TH09TickBus"
#define TICKBUS_MUTEX_NAME_W    L"Local\\TH09TickHook"   /* 二重注入ガード */

#define TICKBUS_MAGIC           0x42543954u   /* 'T9TB' (LE) */
/* レイアウトか値の入る条件を変えたら1つ上げる。Layer 0に保存するrecord_versionにも同じ番号を使う。
 * 語は意味の近い所に挿入してよい。Layer 0は列の名前も保存するのでオフセットが変わっても保存済みの記録を読める。 */
#define TICKBUS_VERSION         16u
#define TICKBUS_HEADER_SIZE     256u
#define TICKBUS_RECORD_SIZE     1088u
/* レコードの数。2の累乗にする。
 * 倍速のときは最大で毎秒約4300tick書くので約7.6秒分。アプリがLayer 0に書き出している間に未読のレコードが上書きされないための余裕。 */
#define TICKBUS_CAPACITY        32768u
#define TICKBUS_INDEX_MASK      (TICKBUS_CAPACITY - 1u)
#define TICKBUS_TOTAL_SIZE      (TICKBUS_HEADER_SIZE + TICKBUS_RECORD_SIZE * TICKBUS_CAPACITY)

/* seq_beginがこの値なら書いている途中。通し番号がこの値になったら0に飛ばす。 */
#define TICKBUS_SEQ_BUILDING    0xFFFFFFFFu

/* --- hook_state (off 0x14) ----------------------------------------- */
#define TICKBUS_STATE_IDLE      0u
#define TICKBUS_STATE_ARMED     1u   /* フックは入っているがレコードを書かない */
#define TICKBUS_STATE_RUNNING   2u
#define TICKBUS_STATE_DETACHED  3u
#define TICKBUS_STATE_ERROR     0xFu

/* --- last_error (off 0x18) ----------------------------------------- */
#define TICKBUS_ERR_NONE            0u
#define TICKBUS_ERR_ALREADY         1u  /* 二重注入。パッチは1回だけ当たっている */
#define TICKBUS_ERR_SIGNATURE       2u  /* 0x0042C700の7バイトが想定と違う → 中止 */
#define TICKBUS_ERR_ALLOC           3u  /* トランポリンのVirtualAlloc失敗 */
#define TICKBUS_ERR_EIP_IN_RANGE    4u  /* EIPがパッチ範囲内のままリトライ上限 */
#define TICKBUS_ERR_PROTECT         5u  /* VirtualProtect失敗 */
#define TICKBUS_ERR_NO_THREADS      6u  /* スレッドを1本もサスペンドできなかった */
#define TICKBUS_ERR_SNAPSHOT        7u  /* CreateToolhelp32Snapshot失敗 */
#define TICKBUS_ERR_NOT_ATTACHED    8u  /* detachしたがattachされていない */
#define TICKBUS_ERR_FOREIGN_PATCH   9u  /* 現在のバイトが自分のパッチと違う → 復元しない */
#define TICKBUS_ERR_BUS_MISSING    10u  /* Tick Busがない（作る側のアプリが未起動）。フックはARMEDのまま何も書かない */
#define TICKBUS_ERR_BUS_LAYOUT     11u  /* magic/version/record_size/capacity不一致 */
#define TICKBUS_ERR_MULTITHREAD    12u  /* SPSC違反: 別スレッドがフックを実行した (M2) */
#define TICKBUS_ERR_UNREADABLE     13u  /* フック対象アドレスが読めない（別プロセス？） */
#define TICKBUS_ERR_TOO_MANY_THREADS 14u
#define TICKBUS_ERR_BAD_SITE       15u  /* detour_* に範囲外のフック地点番号を渡した */

/* --- cmd_fields（ヘッダoff 0x30）。入力コマンドの書き方 --------------------
 * bit0〜4: cmd_maskをInputManager[2]（0x004ACF34）のどのフィールドにORするか。1つも立っていなければ +0x00だけ。
 *   bit0 = +0x00 / bit1 = +0x04 / bit2 = +0x06 / bit3 = +0x2C / bit4 = +0x32（capture.cのg_im_offset[]と同じ順） */

/* bit5〜7は走査のための指示。どれもコマンドを受け取ってから30秒（capture.cのLOCK_LEASE_MS。ゲームのtickではなくOSの実時間）で切れる。
 * 走査が強制終了されると後始末が実行されない。期限がないと、入力を受け付けず画面も動かないゲームが残る。
 * cmd_ticksで切れるのはcmd_maskのキーだけで、この3つは切れない。メニューのキーを1つ押すたびに描画や待ちが戻らないようにするため。
 * 走査中は10秒ごとに送り直して期限を延ばす（C#のMenuDriver.RenewSec）。cmd_ticksが0のコマンドを送るとすぐに取り消せる。
 *
 * bit5: 立てている間、フレームの待ちを飛ばして進める。速さの上限はTickHookFastScanに渡す。
 * 飛ばせるのは走査中の書き換え（TickHookFastScan）をしてある間だけ。 */
#define TICKBUS_CMD_FIELD_NO_WAIT     0x20u

/* bit6: InputManager[2]のフィールドにORではなく代入する。そのフレームのパッドとキーボードの入力がすべて消える。
 * パッドの入力は花映塚が前面でなくても届く（キーボードは前面のときだけ届く）。走査中にパッドでポーズされないように走査の間ずっと立てる。
 * 期限が過ぎたらORに戻る。 */
#define TICKBUS_CMD_FIELD_EXCLUSIVE   0x40u

/* bit7: 立てている間、描画と画面の表示（Present）と音（効果音・BGM）を飛ばす。
 * 描画は、前に描画してからのフレーム数を数えているゲームの変数（capture.cのA_DRAW_COUNTER）に1バイト書いて飛ばす。書くのをやめると次のtickから元どおり描画する。
 * 表示と音を飛ばせるのは走査中の書き換え（TickHookFastScan）をしてある間だけ。書き換えていなければ描画だけが止まる。 */
#define TICKBUS_CMD_FIELD_NO_DRAW     0x80u

/* --- 走査中の書き換え（TickHookFastScanの引数と戻り値）--------------------
 * 走査の間だけ、フレームの待ち・画面の表示・効果音・BGMをこのDLLが引き受ける。vpatchやHiganRToolが先に書き換えていても上から書き換える。
 * 書き換えただけでは何も変わらず、元の処理に進む。飛ばすのはcmd_fieldsのbit5とbit7が立っている間だけ。
 * 走査以外では書き換えない。そのときの待ちと表示は読み込まれているツールかゲームが行う。
 * 書き換えるのはゲームのプロセスのメモリだけなので、ゲームを閉じれば元に戻る。場所とバイト列の原本はdetour.hのFAST_*。
 *
 * 引数:   下位4bit = 0なら状態を調べるだけ / 1 = 書き換える / 2 = 元に戻す
 *         bit4〜   = 待ちを飛ばしている間の速さの上限（1秒のフレーム数）。0 = 上限なし。書き換えるときだけ使う
 * 戻り値: 下位8bit = TICKBUS_ERR_*（0 = 成功）、bit8〜11 = 今の状態
 *   失敗したときの状態も1回の呼び出しで返す。呼び直すとその間に状態が変わることがある。 */
#define TICKBUS_FAST_QUERY    0u
#define TICKBUS_FAST_APPLY    1u
#define TICKBUS_FAST_RESTORE  2u
#define TICKBUS_FAST_OP(v)    ((v) & 0xFu)
#define TICKBUS_FAST_FPS(v)   ((v) >> 4)

/* 状態のビット。待ちを引き受けていれば全速にできる。 */
#define TICKBUS_FAST_WAIT     1u  /* フレームの待ち */
#define TICKBUS_FAST_PRESENT  2u  /* 画面の表示 */
#define TICKBUS_FAST_SE       4u  /* 効果音 */
#define TICKBUS_FAST_BGM      8u  /* BGM */

#define TICKBUS_FAST_PACK(err, state) \
    (((unsigned int)(state) & 0xFu) << 8 | ((unsigned int)(err) & 0xFFu))
#define TICKBUS_FAST_ERROR(v)   ((v) & 0xFFu)
#define TICKBUS_FAST_STATE(v)   (((v) >> 8) & 0xFu)

/* --- hit_kind / hit_objのビット割り当て（レコードoff 0x1F4 / 0x204側）------
 * 被弾フック0x0041E8DA（DETOUR_SITE_HIT）が書く。値を作るのはcapture.cのtickhook_hit()。
 *
 * `hit_kind`:
 *   bit31    VALID       このtickに被弾があった。種別0（弾）の被弾と被弾なしを区別する
 *   bit18    OBJ_VALID   弾のデータ（zBullet）を読めた。0ならhit_objに意味はない
 *   bit16-17 TYPE        下のTICKBUS_HIT_TYPE_*
 *   bit0-15 / bit19-30   予備（常に0）
 *
 * `hit_obj`:
 *   bit0-15  スプライト番号  zBullet+0x10C0（u16）
 *   bit16-31 色              zBullet+0x10C2（u16） */
#define TICKBUS_HIT_VALID             0x80000000u
#define TICKBUS_HIT_OBJ_VALID         0x00040000u
#define TICKBUS_HIT_TYPE_SHIFT        16u
#define TICKBUS_HIT_TYPE_MASK         0x3u
#define TICKBUS_HIT_OBJ_SPRITE_MASK   0xFFFFu
#define TICKBUS_HIT_OBJ_COLOR_SHIFT   16u
/* 種別の決め方。当たった要素（0x0041DA70の戻り値）を上から順に調べて、最初に条件に合ったものにする。
 * 弾は半径（+0x24）も0ではないので先に +0x2Cを調べないとExになる。
 * 体当たりとExの矩形は要素だけでは区別できないのでどちらもOTHERにする。 */
#define TICKBUS_HIT_TYPE_BULLET       0u   /* [+0x2C] != 0（弾へのポインタ。入るのは弾だけ） */
#define TICKBUS_HIT_TYPE_EX_CIRCLE    1u   /* [+0x24] != 0（半径。円で判定するEx） */
#define TICKBUS_HIT_TYPE_LASER        2u   /* [+0x28] != 0（角度。回転した矩形で判定するレーザー） */
#define TICKBUS_HIT_TYPE_OTHER        3u   /* 体当たりかExの矩形（区別できない） */

/* --- pN_hit_list_countのビット割り当て（レコードoff 0x26C / 0x270）---------
 * 危険物リスト（当たり判定の候補の一覧）の件数`zPlayer+0x1B70`。
 *
 *   bit31   VALID  このtickにそのサイドの`Player::on_tick`が末尾まで実行された
 *   bit0-8  COUNT  件数（0〜128）。ゲームは128件を超えた分を登録せずに捨てる（`0x0041DA70`の`cmp $0x80`）
 *   bit9-30        予備（常に0）
 *
 * VALIDは、件数が0だったtickとフックが実行されなかったtickを区別するためにある。
 * ポーズ中と対戦していない間は`Player::on_tick`（0x0041E900）が`0x0041E90B` / `0x0041E920`で先に終わり、フックを置いた末尾の`call 0x41ba80`まで進まない。
 * `pN_speed_mult`も同じフックが書くので有効かどうかはVALIDで判定する。係数は0.4^Nで、Nが約112以上だと0.0になりうるので値が0かどうかでは判定しない。 */
#define TICKBUS_HITLIST_VALID         0x80000000u
#define TICKBUS_HITLIST_COUNT_MASK    0x1FFu

/* --- coord_ring_stateのビット割り当て（レコードoff 0x218）-------------------
 * このtickに座標リングへ書いたかどうか。
 * 座標リングは別の共有メモリで、読むのが遅れると上書きされて消える。書かなかったtick数（`skipped_ticks`）も座標リングのヘッダにしかなく、Layer 0に残らない。
 * 座標のないtickが、書かなかったもの（間引き・enableが0）か上書きで失ったものかを後から区別するために、主リングに入れる。
 *
 *   bit0     PRESENT   DLLが座標リングを開いている
 *   bit1     ENABLE    座標リングのヘッダの`enable`が0以外
 *   bit2     WRITTEN   このtickに座標レコードを書いた
 *   bit3-7             予備（常に0）
 *   bit8-19  DECIMATE  何tickに1回書くか（N）。1 = 毎tick、0 = 不明
 *   bit20-31 PHASE     このtickの位相（idx % N）。間引きなしなら0
 *
 * 間引きは未実装で、DECIMATE = 1 / PHASE = 0が入る。
 * 実装するときはcapture.cのcoord_write()の中だけを直す。この語はcoord_write()の戻り値なのでレイアウトと呼び出し側は変わらない。
 * 12bitあるのは、約2200fpsの倍速を1fpsまで間引くN = 2200を入れるため（8bitは255まで）。 */
#define TICKBUS_COORD_STATE_PRESENT     0x1u
#define TICKBUS_COORD_STATE_ENABLE      0x2u
#define TICKBUS_COORD_STATE_WRITTEN     0x4u
#define TICKBUS_COORD_STATE_DECIM_SHIFT 8u
#define TICKBUS_COORD_STATE_DECIM_MASK  0xFFFu
#define TICKBUS_COORD_STATE_PHASE_SHIFT 20u
#define TICKBUS_COORD_STATE_PHASE_MASK  0xFFFu
/* 間引きなし。0は「不明」に使う。 */
#define TICKBUS_COORD_DECIM_NONE        1u

/* --- flags (レコードoff 0x04) ------------------------------------------ */
#define TICKBUS_FLAG_PLAYERS_VALID    0x1u
#define TICKBUS_FLAG_GUI_VALID        0x2u
#define TICKBUS_FLAG_STATS_VALID      0x4u
#define TICKBUS_FLAG_REPLAYMGR_VALID  0x8u

/* --- TickHookStatus()の戻り値 -------------------------------------------
 * リモートスレッドの終了コードで返せるのはDWORD 1個だけなので4つの値を1つにまとめる。
 * Tick Busがない状態でもフックの実行回数を確認できる。 */
#define TICKBUS_STATUS_PACK(state, err, mapped, ticks) \
    (((unsigned int)(state) & 0xFu) << 28 | \
     ((unsigned int)(err) & 0xFFu) << 20 | \
     ((unsigned int)(mapped) & 0x1u) << 19 | \
     ((unsigned int)(ticks) & 0x7FFFFu))
#define TICKBUS_STATUS_STATE(v)   (((v) >> 28) & 0xFu)
#define TICKBUS_STATUS_ERROR(v)   (((v) >> 20) & 0xFFu)
#define TICKBUS_STATUS_MAPPED(v)  (((v) >> 19) & 0x1u)
#define TICKBUS_STATUS_TICKS(v)   ((v) & 0x7FFFFu)

/* --- 静的アサート（C99。実行時のコードは出ない） ------------------------- */
#define TICKBUS_STATIC_ASSERT(cond, tag) \
    typedef char tickbus_static_assert_##tag[(cond) ? 1 : -1]

/* ---------------------------------------------------------------------------
 * 主リングのヘッダ（256B）
 *
 * X(オフセット, 名前)の一覧がレイアウトの原本。構造体と静的アサートはこの一覧から作る。
 * [P] = 読む側（アプリ）が書く / [D] = DLLが書く
 * ------------------------------------------------------------------------- */
#define TICKBUS_HEADER_FIELDS(X) \
    X(0x00, magic)        /* [P] 'T9TB' */ \
    X(0x04, version)      /* [P] TICKBUS_VERSION */ \
    X(0x08, record_size)  /* [P] TICKBUS_RECORD_SIZE */ \
    X(0x0C, capacity)     /* [P] 32768（2の冪） */ \
    X(0x10, write_index)  /* [D] 次に書くレコードの通し番号（単調増加、2^32でラップ） */ \
    X(0x14, hook_state)   /* [D] TICKBUS_STATE_* */ \
    X(0x18, last_error)   /* [D] TICKBUS_ERR_* */ \
    X(0x1C, game_pid)     /* [D] */ \
    X(0x20, hook_addr)    /* [D] 実際にパッチしたアドレス（監査用） */ \
    X(0x24, writer_tid)   /* [D] 最初にフックを実行したTID（SPSC自己検査M2） */ \
    X(0x28, dropped)      /* [D] 常に0。DLLは読む側を待たずに全部書くので捨てるレコードがない */ \
    X(0x2C, armed_ticks)  /* [D] ARMEDの間にフックが実行された回数 */ \
    X(0x30, cmd_fields)   /* [P] 入力コマンドの書き方。TICKBUS_CMD_FIELD_*（0 = InputManager[2]の +0x00だけ） */  \
    X(0x34, input_hook_addr) /* [D] 実際にパッチした入力フック地点（0=未設置） */ \
    X(0x38, input_ticks)  /* [D] 入力フックがInputManager[2]で発火した回数 */ \
    X(0x3C, input_error)  /* [D] 入力フックの設置結果。TICKBUS_ERR_*。失敗しても記録は続くのでlast_errorと分けてある */ \
    X(0x40, cmd_seq)      /* [P] 入力コマンドの番号。変わるとDLLが新しいコマンドとして受け取る。cmd_mask / cmd_ticks / cmd_fieldsを書いた後に書く */ \
    X(0x44, cmd_mask)     /* [P] 押すキーのビット */ \
    X(0x48, cmd_ticks)    /* [P] 押し続けるtick数 */ \
    X(0x4C, cmd_ack)      /* [D] 最後に受け取ったcmd_seq */ \
    X(0x50, input_hits)   /* [D] 入力フックが実行された回数。InputManager[0]〜[2]の全部を数える */ \
    X(0x54, input_last_ecx) /* [D] 最後に受け取ったthis（InputManagerのアドレス） */ \
    X(0x58, input_poll_ticks) /* [D] POLL 0x0042BE0Bが[2]で実行された回数 */ \
    /* --- 被弾フックの設置の確認 ---
     * `hit_kind`は被弾するまで0のままなので、レコードだけでは「まだ被弾していない」と「フックがない」を区別できない。 */ \
    X(0x5C, hit_hook_addr)    /* [D] 実際にパッチした被弾フック地点（0=未設置） */ \
    X(0x60, hit_error)        /* [D] 被弾フックの設置結果。TICKBUS_ERR_* */ \
    X(0x64, hit_ticks)        /* [D] 被弾フックの発火数（＝両サイドの被弾の総数） */ \
    /* --- 速度係数フック（0x0041BA80）の設置の確認 ---
     * `speed_ticks`は`Player::on_tick`の末尾を通った回数。対戦中は毎tick 2ずつ増える（1Pと2P）。
     * 増えないのは、フックがないか対戦していないとき。どちらかは`speed_hook_addr`で分かる。
     * どちらのサイドの`zPlayer`か分からなかった呼び出しも数える。`speed_ticks`が増えるのにレコードが0のままなら、サイドを決められていない。 */ \
    X(0x68, speed_hook_addr)  /* [D] 実際にパッチした速度係数フック地点（0=未設置） */ \
    X(0x6C, speed_error)      /* [D] 速度係数フックの設置結果。TICKBUS_ERR_* */ \
    X(0x70, speed_ticks)      /* [D] 速度係数フックの発火数（1P/2P合計） */

#define TICKBUS_HEADER_TAIL_COUNT 35u   /* 0x74 .. 0xFC */

typedef struct TickBusHeader {
#define TICKBUS_X(off, name) unsigned int name;
    TICKBUS_HEADER_FIELDS(TICKBUS_X)
#undef TICKBUS_X
    unsigned int reserved_tail[TICKBUS_HEADER_TAIL_COUNT];
} TickBusHeader;

#define TICKBUS_X(off, name) \
    TICKBUS_STATIC_ASSERT(offsetof(TickBusHeader, name) == (off), hdr_##name);
TICKBUS_HEADER_FIELDS(TICKBUS_X)
#undef TICKBUS_X
TICKBUS_STATIC_ASSERT(sizeof(TickBusHeader) == TICKBUS_HEADER_SIZE, hdr_size);

/* ---------------------------------------------------------------------------
 * 主リングのレコード（1088B）
 *
 * どのu32がどこにあるかの一覧。ゲームのどのアドレスから読むかはcapture.cにある。
 * 現在は1088B（272 u32）。予備の数はTICKBUS_RECORD_TAIL_COUNT。
 * `seq_end`だけは位置が固定なので一覧に入れず構造体に直接書く。
 * p1_ / p2_はサイド。相手が送ったものか自分が撃ったものかは語ごとに違う。
 *
 * 0x288から後ろはCPUの移動判断（`CpuAI::on_tick` = 0x004049A0）を調べるための語。
 * アイテムの4枠と`pN_enemy_sub_mask`はどちらのサイドにも入る。
 * ほかはLevel 60のCPUのサイド（`pN_control == 1 && pN_cpu_level == 60`）にだけ入り、ほかのサイドは0。
 * 人間のサイドの値は解析に使えない。0が続く列はLayer 0の圧縮でほとんど容量を使わない。
 * ------------------------------------------------------------------------- */
#define TICKBUS_RECORD_FIELDS(X) \
    X(0x000, seq_begin)          /* 通し番号。0xFFFFFFFF = 書いている途中 */ \
    X(0x004, flags)              /* TICKBUS_FLAG_* */ \
    /* --- 敵の種類ごとの数 -------------------------------
     * bit0-7 = C2 / bit8-15 = C3 / bit16-23 = ボス / bit24-31 = 予備（常に0）。
     * 敵の配列は128枠なのでu8に収まる。
     * C3は種別の値だけでは分からない（5キャラでC2と同じ値になる）ので、敵が実行中のスクリプトの番号（sub）も使う（capture.cのpick_boss()）。 */ \
    X(0x008, p1_enemy_class_counts) \
    X(0x00C, p2_enemy_class_counts) \
    X(0x010, mode)               \
    X(0x014, difficulty)         \
    X(0x018, stage_index)        \
    X(0x01C, field_id)           \
    X(0x020, battle_bgm_id)      \
    X(0x024, round_frames)       \
    X(0x028, completed_rounds)   \
    X(0x02C, rounds_required)    \
    X(0x030, pause_used)         \
    X(0x034, p1_wins)            \
    X(0x038, p2_wins)            \
    X(0x03C, result_state)       \
    X(0x040, result_winner)      \
    X(0x044, input_mask)         /* u16をゼロ拡張 */ \
    X(0x048, replay_flag)        /* [0x004A7E64]+0x114 */ \
    X(0x04C, p1_character)       \
    X(0x050, p2_character)       \
    X(0x054, p1_control)         \
    X(0x058, p2_control)         \
    X(0x05C, p1_cpu_level)       \
    X(0x060, p2_cpu_level)       \
    X(0x064, p1_life_raw)        \
    X(0x068, p2_life_raw)        \
    X(0x06C, p1_lives)           /* floatの生ビット */ \
    X(0x070, p2_lives)           /* floatの生ビット */ \
    X(0x074, p1_score_raw)       /* 表示の1/10。読む側で10倍する */ \
    X(0x078, p2_score_raw)       \
    X(0x07C, p1_score_mirror)    \
    X(0x080, p2_score_mirror)    \
    X(0x084, p1_current_combo)   \
    X(0x088, p2_current_combo)   \
    X(0x08C, p1_max_combo)       \
    X(0x090, p2_max_combo)       \
    X(0x094, p1_spell_attacks)   \
    X(0x098, p2_spell_attacks)   \
    X(0x09C, p1_boss_attacks)    \
    X(0x0A0, p2_boss_attacks)    \
    X(0x0A4, p1_boss_reversals)  \
    X(0x0A8, p2_boss_reversals)  \
    X(0x0AC, p1_spell_points)    \
    X(0x0B0, p2_spell_points)    \
    /* --- スペルポイントのもう1つのコピー`Player+0x30420`（spell_points_b）--
     * 普段は`+0x3041C`（`pN_spell_points`）と同じ値。
     * 同じフレームで加算（撃破報酬）と被弾のリセット（`0x0041D7E0`が両方を0にする）が起きると、加算後の値はこちらにしか残らない。
     * `pN_spell_points`からは復元できない場合があるので両方を記録する。 */ \
    X(0x0B4, p1_spell_points_mirror) \
    X(0x0B8, p2_spell_points_mirror) \
    X(0x0BC, p1_gauge)           /* floatの生ビット */ \
    X(0x0C0, p2_gauge)           /* floatの生ビット */ \
    X(0x0C4, clear_life_bonus)   \
    X(0x0C8, clear_max_combo_bonus) \
    X(0x0CC, clear_spell_bonus)  \
    X(0x0D0, clear_boss_bonus)   \
    X(0x0D4, clear_reversal_bonus) \
    X(0x0D8, clear_lives_bonus)  \
    X(0x0DC, clear_total)        \
    /* --- CPUの被弾の要因分析用 -----------------------------------------------
     * 後半面のCPUはほとんど被弾しない（9面とMatch LunaticはCPULevel60で常にmode 0）。
     * 等速の画面を見続けて被弾を待つのは現実的でないので、倍速でも取れるtickフックで記録する。 */ \
    X(0x0E0, p1_cpu_dodge_mode)  /* 0 = 詰みクイック / 1 = 詰み被弾 / 3 = 棒立ち */ \
    X(0x0E4, p2_cpu_dodge_mode)  \
    X(0x0E8, p1_cpu_quick_timer) /* 詰みクイック無効化タイマー（60fps）の1フレーム前の値 */ \
    X(0x0EC, p2_cpu_quick_timer) \
    X(0x0F0, p1_cpu_stand_timer) /* 棒立ち解除タイマー（60fps）の1フレーム前の値 */ \
    X(0x0F4, p2_cpu_stand_timer) \
    X(0x0F8, p1_zero_hit_timer)  /* 0hitタイマー。360fを超えると相手側のCPUタイマーが凍結する（300fは棒立ち解除の別の閾値） */ \
    X(0x0FC, p2_zero_hit_timer)  \
    X(0x100, p1_combo_gauge_raw) /* SPタイマーの1フレーム前の値。今の値は +0x3042C */ \
    X(0x104, p2_combo_gauge_raw) \
    X(0x108, p1_enemy_total)    /* 敵の数。そのサイドにいる敵を数える（EnemyManager） */ \
    X(0x10C, p2_enemy_total)    \
    X(0x110, p1_enemy_fairy)    \
    X(0x114, p2_enemy_fairy)    \
    X(0x118, p1_enemy_boss)     /* C2とC3も入る。ボスがいるかはboss_typeで見る */ \
    X(0x11C, p2_enemy_boss)     \
    X(0x120, p1_enemy_charge)   /* 幽霊の数（charge_attack_enemy_count） */ \
    X(0x124, p2_enemy_charge)   \
    X(0x128, p1_bullet_fairy)   /* 弾幕系の上限175（配列176） */ \
    X(0x12C, p2_bullet_fairy)   \
    X(0x130, p1_bullet_rival)   /* その他攻撃の上限360（配列361） */ \
    X(0x134, p2_bullet_rival)   \
    /* --- 内部ランクと溜め量 -------------------------------------------------
     * 内部ランクが上がるほど、弾が出やすくなりゲージの回復とスペルポイントの増加量も増える。
     * 溜め量は、通常のカードアタックとクイックを区別するのに使う。 */ \
    X(0x138, internal_rank)      /* 1〜22 */ \
    X(0x13C, rank_interval)      /* このフレーム数ごとにランクが1上がる */ \
    X(0x140, rank_max)           /* ステージ・難易度ごとの上限 */ \
    X(0x144, p1_charge)          /* ショット長押しの溜め量。floatの生ビット */ \
    X(0x148, p2_charge)          \
    X(0x14C, p1_card_attack_level) \
    X(0x150, p2_card_attack_level) \
    X(0x154, p1_boss_card_attack_level) \
    X(0x158, p2_boss_card_attack_level) \
    /* --- ボス・Ex・タイマーの今の値・リリー・自機の座標・再生された入力 ---
     * サイドの向きが語ごとに違う。
     * `pN_boss_*`: Nのサイドにいる敵（相手が送ったもの）のうち代表の1体
     * `pN_ex_*`: Nが撃ったEx */ \
    X(0x15C, p1_boss_type)       /* 0 = いない / 1・2 = C2かC3（C3はsub 1で区別する） / 3 = ボス。ゲームの値のまま */ \
    X(0x160, p2_boss_type)       \
    X(0x164, p1_boss_sub)        /* 代表の1体が実行中のスクリプトの番号（sub）。攻撃の種類が分かる */ \
    X(0x168, p2_boss_sub)        \
    X(0x16C, p1_boss_depth)      /* スクリプトの呼び出しの深さ。0 = 移動か待機 / 1以上 = 攻撃中 */ \
    X(0x170, p2_boss_depth)      \
    X(0x174, p1_boss_hp)         /* 代表の1体の体力（ボス1400 / C2とC3は30） */ \
    X(0x178, p2_boss_hp)         \
    X(0x17C, p1_ex_active)       /* そのサイドが撃ったExの今の数 */ \
    X(0x180, p2_ex_active)       \
    X(0x184, p1_ex_triggered)    /* このtickに使用中になったExの数（item+0x0Cが0から1になった） */ \
    X(0x188, p2_ex_triggered)    \
    X(0x18C, p1_cpu_quick_timer_cur) /* 今の値（+0x80は1フレーム前の値） */ \
    X(0x190, p2_cpu_quick_timer_cur) \
    X(0x194, p1_cpu_stand_timer_cur) /* 今の値（+0x8Cは1フレーム前の値） */ \
    X(0x198, p2_cpu_stand_timer_cur) \
    X(0x19C, p1_combo_gauge_cur)     /* 今の値（+0x30424は1フレーム前の値） */ \
    X(0x1A0, p2_combo_gauge_cur)     \
    X(0x1A4, lily_counter)       /* 1Pと2Pで共通 */ \
    X(0x1A8, p1_pos_x)           /* 自機座標。floatの生ビット。x∈[-136,136] */ \
    X(0x1AC, p2_pos_x)           \
    X(0x1B0, p1_pos_y)           /* 同y∈[16,432]（原点は上辺中央・下向き正） */ \
    X(0x1B4, p2_pos_y)           \
    X(0x1B8, p1_input_replay)    /* InputManager[0]+0x2C。リプレイから再生された入力はここにしかない */ \
    X(0x1BC, p2_input_replay)    /* InputManager[1]+0x2C */ \
    /* --- 相手に攻撃を送るためのポイント（白弾 / 幽霊 / Ex。int32）---
     * N自身が溜めた分。上の`pN_boss_*`と下の`pN_boss_pos_*`は相手が送ったものなので向きが逆。 */ \
    /* 送るのに必要な値は内部ランクKで変わるので、どこまで溜まったかは読む側で`値 ÷ 閾値(K)`にする。 */ \
    X(0x1C0, p1_white_bullet_points) \
    X(0x1C4, p2_white_bullet_points) \
    X(0x1C8, p1_ghost_points)    /* 妖精を倒したときだけ増える（幽霊を倒しても増えない） */ \
    X(0x1CC, p2_ghost_points)    \
    X(0x1D0, p1_ex_points)       /* 必要な値はキャラごとに違う（characterで表を引く） */ \
    X(0x1D4, p2_ex_points)       \
    /* 代表の1体（pick_bossが選んだ個体）の座標。floatのビットのまま。
     * `pN_boss_type == 0`ならいないので0が入る。 */ \
    X(0x1D8, p1_boss_pos_x)      \
    X(0x1DC, p2_boss_pos_x)      \
    X(0x1E0, p1_boss_pos_y)      \
    X(0x1E4, p2_boss_pos_y)      \
    /* CPUが次に撃つチャージ攻撃のゲージの値（100 / 200 / 300 / 400）。floatのビットのまま。
     * 人間のサイドでは初期値のまま変わらないので意味がない。 */ \
    X(0x1E8, p1_cpu_charge_instruction) \
    X(0x1EC, p2_cpu_charge_instruction) \
    /* 乱数の状態`0x004ACE0C`（u16をゼロ拡張）。抽選の結果を説明するのに使う。
     * 隣の抽選回数（+0x04）は記録しない。状態と乱数の関数0x0042AE20から計算できるため。 */ \
    X(0x1F0, rng_state)          \
    /* --- 被弾（フック0x0041E8DA = DETOUR_SITE_HIT）---
     * このレコードの1tick前の被弾。被弾の判定（Player::on_tick）はレコードを書いた後に実行されるため。読む側で1tick戻す（HitDelayTicks）。
     * `hit_kind` / `hit_obj`: ビットの意味は上のTICKBUS_HIT_*。`hit_kind`のbit31が0なら被弾なし。`hit_obj`はOBJ_VALIDが1のときだけ有効
     * `hit_x` / `hit_y`: 当たった要素の`+0x00` / `+0x04`（画面の座標。floatのビットのまま）。種別によらず値が入る */ \
    X(0x1F4, p1_hit_kind)        \
    X(0x1F8, p1_hit_obj)         /* sprite(u16) | color(u16)<<16 */ \
    X(0x1FC, p1_hit_x)           \
    X(0x200, p1_hit_y)           \
    X(0x204, p2_hit_kind)        \
    X(0x208, p2_hit_obj)         \
    X(0x20C, p2_hit_x)           \
    X(0x210, p2_hit_y)           \
    /* 被弾で受けるダメージの基本値`[0x004A7E48]`（0〜6）。1Pと2Pで共通。
     * 実際のダメージはこの値 + `[0x004A7E4C]`（cpu_settingsのdamage_floor）。 */ \
    X(0x214, hit_damage_base) \
    /* 座標リングへ書いたかどうか。ビットの意味は上のTICKBUS_COORD_STATE_*。0 = 座標リングがない。
     * ここから`os_tick_count_lo`までは再走査しても同じ値を取り直せない。 */ \
    X(0x218, coord_ring_state) \
    /* --- OSの時計2つ ---
     * KUSER_SHARED_DATA（0x7FFE0000）を読む。フックの中で使えないWin32 APIもFPUも要らない。
     * `os_interrupt_time_lo`: InterruptTime.LowPart。100ns単位。再生速度とフレームの止まりを測るのに使う。429.4967秒で0に戻る
     * `os_tick_count_lo`: TickCount.LowPart。1 = 15.625ms。`GetTickCount64()`は`(この値 * TickCountMultiplier) >> 24`。0に戻るのは約2.1年後
     *   os_interrupt_time_loが何回0に戻ったかを決めるのと、アプリのログとの突き合わせに使う
     * どちらも起動してからの経過で、スリープ中は進まない。 */ \
    X(0x21C, os_interrupt_time_lo) \
    X(0x220, os_tick_count_lo) \
    /* 当たった弾（zBullet）のアドレス。弾以外（体当たり / Ex / レーザー）と被弾なしのtickは0。
     * 座標リングのどの弾に当たったかを決めるのに使う。`hit_obj`の絵と色だけでは、同時に撃たれた同じ種類の弾を区別できない。
     * スロット番号 = (hit_obj_ptr - bullet_mgr - 0x1A900) / 0x10C4 */ \
    X(0x224, p1_hit_obj_ptr) \
    X(0x228, p2_hit_obj_ptr) \
    /* 当たったレーザーの始点（当たった要素の +0x0C / +0x10）。レーザー以外は0。
     * レーザーの要素には本体へのポインタがない（`+0x2C`は弾だけ）。
     * レーザーを登録する`0x00412830`が`+0x0C`に回転の中心 = 始点を書くので、座標リングのレーザーのx / yと比べてどの1本かを決める。
     * レーザー以外の要素の +0x0Cには前に登録された物の値が残っているので読まない。
     * `hit_x` / `hit_y`は、レーザーでは当たった位置を表さない。 */ \
    X(0x22C, p1_hit_laser_x) \
    X(0x230, p1_hit_laser_y) \
    X(0x234, p2_hit_laser_x) \
    X(0x238, p2_hit_laser_y) \
    /* 当たったレーザーの角度（当たった要素の +0x28。floatのビットのまま）。レーザー以外は0。
     * 同じ始点から7〜9本が扇形に出る攻撃は始点だけでは1本に決まらない。角度は全部違うので、座標リングの`laser_angle`とも比べて決める。
     * `+0x28`が0以外かどうかで種別をレーザーと決めている（TICKBUS_HIT_TYPE_LASER）。ほかの種別の要素には前に登録された物の値が残っているので入れない。 */ \
    X(0x23C, p1_hit_laser_angle) \
    X(0x240, p2_hit_laser_angle) \
    /* 当たった要素の半径（要素の`+0x24`。floatのビットのまま）。種別がEX_CIRCLEのときだけ入り、ほかは0。
     * 読む側が持つExの半径の表（C#のAnalysisTables.ExUpdateFpPacked。毒霧64.0 / 弾幕裁判32.0 / 幽香18.0と28.0）を、ゲームが実際に使った値で検算するため。
     * 表はexeの .rdataから読んだ値で、実行時の半径とは突き合わせていない（未確認）。
     * 弾の要素は`+0x2C`だけで種別が決まるので`+0x24`を読まない。レーザーと体当たりの`+0x24`は0。 */ \
    X(0x244, p1_hit_elem_radius) \
    X(0x248, p2_hit_elem_radius) \
    /* 被弾するかどうかの判定`0x0041E8B0`が見る値。
     * `Player+0x0000 == 0 && Player+0x1B7C <= 0`なら被弾しうる（0x41e8b2 → 0x435EC0 = `[this+0]` / 0x41e8c2 → 0x403DE0 = `[this+8] > arg`）。`life_raw`は使わない。
     * `pN_invincible_timer`は符号付きで比べる（setg）のでi32として読む。
     * 無敵の長さはtickの数では決まらない。被弾後の119Fは`[0x0048E4A4]=60.0f`と`push $0x3c`の和だが、攻撃宣言の演出の32Fの間はタイマーも止まる。
     * ほかの値から計算できないので記録する。 */ \
    X(0x24C, p1_player_state) \
    X(0x250, p2_player_state) \
    X(0x254, p1_invincible_timer) \
    X(0x258, p2_invincible_timer) \
    /* BulletManagerのアドレス`[0x004A7D98]` / `[0x004A7DD0]`。`pN_hit_obj_ptr`をスロット番号に直すのに使う。
     * 正しいアドレスかを調べず（ptr_ok）ゲームの値のまま入れる。0は対戦していないという意味になる。
     * 対戦中は変わらないので、Layer 0ではほとんど容量を使わない。 */ \
    X(0x25C, p1_bullet_mgr) \
    X(0x260, p2_bullet_mgr) \
    /* --- `Player::on_tick`の末尾で読む値（フック0x0041BA80）---
     * どちらもゲームが同じフレームのうちに元に戻すので、tickの始めに実行されるtickhook_captureからは見えない。
     * 1tick前の値が入る。有効なのは`pN_hit_list_count`のbit31が1のときだけ（TICKBUS_HITLIST_*）。
     * `pN_speed_mult`: メディスンの毒霧による移動速度の倍率`zPlayer+0x1CE4`（floatのビットのまま）
     *   `0.4^N`（N = 重なっている毒霧の枚数）。毒霧の半径64.0と倍率0.4は`0x0044A58C`〜`0x0044A5B6`にある。末尾で1.0に戻る
     *   yの倍率`+0x1CE8`は同じ命令の並び（0x0044A58A〜0x0044A5BC。分岐なし）で同じ値になるので記録しない
     * `pN_hit_list_count`: 危険物リスト（当たり判定の候補の一覧）の件数`zPlayer+0x1B70`。`0x0041EAF9`で0に戻る */ \
    X(0x264, p1_speed_mult) \
    X(0x268, p2_speed_mult) \
    X(0x26C, p1_hit_list_count) \
    X(0x270, p2_hit_list_count) \
    /* --- そのtickにゲームが止まっていたかを調べる3語 -----------
     * DLLは値をそのまま入れる。ビットの意味は読む側が決める（C#のMenuMapLayoutのGs*）。
     * `pN_game_flags`: `zGameManagerSide+0x34`（`0x004A7D90 + side*0x38 + 0x34`。1P `0x004A7DC4` / 2P `0x004A7DFC`）
     *   bit0 = 咲夜の時止め。1の間は咲夜（キャラID 2）以外の`Player::on_tick`が`0x0041E914`で先に終わる
     *   敵の側も`0x0042266E`の`testb $0x1,0x4a7dc4(%eax)`（eax = side*0x38）で同じ値を見る。書く場所は特定していない
     * `global_state`: `0x004A7EC4`
     *   bit11 / bit12 = 攻撃宣言の演出。演出の32Fは`0x00410739`が敵の数を数え直さない。時止めと演出を区別するのに使う
     *   bit1 = タイトルデモ / bit3 = リプレイの再生 / bit13・14 = コンティニュー済み */ \
    X(0x274, p1_game_flags) \
    X(0x278, p2_game_flags) \
    X(0x27C, global_state) \
    /* --- 移動方向の角度`Player+0x1CD8`（floatのビットのまま）------------------
     * 吸霊範囲の向きに使う。方向キーを押している間だけ書き換わり、離すと前の値が残る。
     * 書かれる条件: `Player::on_tick`が`update_movement`を呼ぶ（状態が1 / 2 / 4 / 5でない）・`Player+0xA8 != 0`・方向キーを押している
     * 被弾したフレームだけは乱数`[0, pi)`（`0x0041E663`）になる。入力からは計算できないので記録する。
     * 普段の値は8方向の角度で、`0x0041C34C`〜`0x0041C58B`の16命令が書く。方向と角度の対応表は読む側にある（C#のAnalysisTables.MoveDirAnglePacked）。 */ \
    X(0x280, p1_move_dir_angle) \
    X(0x284, p2_move_dir_angle) \
    /* ==== CPUの移動判断（`CpuAI::on_tick` = 0x004049A0）を調べるための語 ==========
     * アイテムの4枠のほかはLevel 60のCPUのサイドにだけ入る（ほかのサイドは0）。0が本当の値かは同じレコードの`pN_control` / `pN_cpu_level`で見る。
     * `CpuAI`は`Player+0x24`にあるので、CpuAI+NはPlayer+0x24+N。
     *
     * `pN_cpu_dir_lock` = CpuAI+0x50（Player+0x74）: 今の方向を続ける残りフレーム数
     *   `0x00405135`が8を入れ、`0x00404CF7`が毎tick 1減らして書き戻す
     *   0以外の間は、今の方向に進めるかを先に調べ（`0x00404CE9`）、`pN_cpu_dodge_dir_hist`をずらさない（`0x0040515D`）
     * `pN_cpu_prev_dir` = CpuAI+0x54（Player+0x78）: 前のtickの方向
     *   毎tick、方向表`0x004A0150`の`entry[1]`に書かれる（`0x00404CC3`）ので候補の並びを再現するのに使う */ \
    X(0x288, p1_cpu_dir_lock) \
    X(0x28C, p2_cpu_dir_lock) \
    X(0x290, p1_cpu_prev_dir) \
    X(0x294, p2_cpu_prev_dir) \
    /* `pN_cpu_dir_hist0..7` = CpuAI+0x10〜+0x2C（Player+0x34〜+0x50）: 選んだ方向の履歴。0が最新。
     * 値は方向の番号ではなく入力のビット。表`0x0048E340` = `{0,0x10,0x20,0x40,0x80,0x50,0x90,0x60,0xA0}`の値で、下位16bitが入力にORされる（`0x004054A4`）。
     * `0x004054DB: mov 0x48e340(,%ebx,4),%eax` → `0x004054E5: mov %eax,0x10(%esi)`で書く。
     * 弾を避けるときも目標へ向かうときも毎tickずらす。動けていないかの判定に使われる（`0x0040525A`が`[0]`と`[2]`を比べる）。 */ \
    X(0x298, p1_cpu_dir_hist0) \
    X(0x29C, p1_cpu_dir_hist1) \
    X(0x2A0, p1_cpu_dir_hist2) \
    X(0x2A4, p1_cpu_dir_hist3) \
    X(0x2A8, p1_cpu_dir_hist4) \
    X(0x2AC, p1_cpu_dir_hist5) \
    X(0x2B0, p1_cpu_dir_hist6) \
    X(0x2B4, p1_cpu_dir_hist7) \
    X(0x2B8, p2_cpu_dir_hist0) \
    X(0x2BC, p2_cpu_dir_hist1) \
    X(0x2C0, p2_cpu_dir_hist2) \
    X(0x2C4, p2_cpu_dir_hist3) \
    X(0x2C8, p2_cpu_dir_hist4) \
    X(0x2CC, p2_cpu_dir_hist5) \
    X(0x2D0, p2_cpu_dir_hist6) \
    X(0x2D4, p2_cpu_dir_hist7) \
    /* `pN_cpu_dodge_dir_hist0..7` = CpuAI+0x30〜+0x4C（Player+0x54〜+0x70）: 弾を避けるときに選んだ方向の履歴。値は`pN_cpu_dir_hist`と同じ。
     * 弾を避ける処理だけが書く。`cpu_dir_lock`が0以外の間はずらさず`[0]`だけを書き換える（`0x0040515D`）。
     * `[0]`〜`[5]`の6つが同じなら同じ方向が6フレーム続いたと判定し（`0x00405008`〜`0x00405038`）、別の方向を選んで8フレーム続ける。CPUが小刻みに左右に動くのはこのため。
     * `[6]` / `[7]`（`+0x48` / `+0x4C`）は`CpuAI::on_tick`では読まれないが、ずらす処理（`0x00405164`〜`0x0040518B`）が8個を扱うので全部記録する。 */ \
    X(0x2D8, p1_cpu_dodge_dir_hist0) \
    X(0x2DC, p1_cpu_dodge_dir_hist1) \
    X(0x2E0, p1_cpu_dodge_dir_hist2) \
    X(0x2E4, p1_cpu_dodge_dir_hist3) \
    X(0x2E8, p1_cpu_dodge_dir_hist4) \
    X(0x2EC, p1_cpu_dodge_dir_hist5) \
    X(0x2F0, p1_cpu_dodge_dir_hist6) \
    X(0x2F4, p1_cpu_dodge_dir_hist7) \
    X(0x2F8, p2_cpu_dodge_dir_hist0) \
    X(0x2FC, p2_cpu_dodge_dir_hist1) \
    X(0x300, p2_cpu_dodge_dir_hist2) \
    X(0x304, p2_cpu_dodge_dir_hist3) \
    X(0x308, p2_cpu_dodge_dir_hist4) \
    X(0x30C, p2_cpu_dodge_dir_hist5) \
    X(0x310, p2_cpu_dodge_dir_hist6) \
    X(0x314, p2_cpu_dodge_dir_hist7) \
    /* 落ちているアイテムの4枠`Player+0x30454 + i*0x2C4`。どちらのサイドにも入る。
     * `_kind` = `+0x00`: 種類（0〜3。`0x0041DCCE` → `jmp *0x41df50(,%eax,4)`）
     * `_x` = `+0x04` / `_y` = `+0x08`: 座標（floatのビットのまま）
     * `_valid` = `+0x1C`: 0 = 空き。`y > 464.0`になると`0x0041DC89`が消す
     * 空き枠にも前のアイテムの値が残っているので、先に`_valid`を見る。
     * CPUの移動目標はこの4枠から決まる（`0x0041DC20`）。`pN_cpu_target_*`と比べるとどれを選んだかが分かる。 */ \
    X(0x318, p1_item0_kind) \
    X(0x31C, p1_item0_x) \
    X(0x320, p1_item0_y) \
    X(0x324, p1_item0_valid) \
    X(0x328, p1_item1_kind) \
    X(0x32C, p1_item1_x) \
    X(0x330, p1_item1_y) \
    X(0x334, p1_item1_valid) \
    X(0x338, p1_item2_kind) \
    X(0x33C, p1_item2_x) \
    X(0x340, p1_item2_y) \
    X(0x344, p1_item2_valid) \
    X(0x348, p1_item3_kind) \
    X(0x34C, p1_item3_x) \
    X(0x350, p1_item3_y) \
    X(0x354, p1_item3_valid) \
    X(0x358, p2_item0_kind) \
    X(0x35C, p2_item0_x) \
    X(0x360, p2_item0_y) \
    X(0x364, p2_item0_valid) \
    X(0x368, p2_item1_kind) \
    X(0x36C, p2_item1_x) \
    X(0x370, p2_item1_y) \
    X(0x374, p2_item1_valid) \
    X(0x378, p2_item2_kind) \
    X(0x37C, p2_item2_x) \
    X(0x380, p2_item2_y) \
    X(0x384, p2_item2_valid) \
    X(0x388, p2_item3_kind) \
    X(0x38C, p2_item3_x) \
    X(0x390, p2_item3_y) \
    X(0x394, p2_item3_valid) \
    /* `pN_cpu_target_x` / `_y` = Player+0x30F64 / +0x30F68: CPUが向かう目標（floatのビットのまま）。
     * 目標がなければ -1000.0。`0x0041DC20`が始めに -1000.0にし（`0x0041DC4B`）、アイテムを見つけたときだけ書き換える。
     * yはアイテムのyではなく`200 + y/2`（`0x0041DF1F`が ×0.5）。アイテムと盤面の下端の中間へ先回りする。
     * CPUは -999.0以下なら目標なしとみなして敵を狙う（`0x004051A0`）。
     * Level 60のCPU以外のサイドではDLLが0を書く。0と -1000.0の区別は`pN_cpu_level`で見る。 */ \
    X(0x398, p1_cpu_target_x) \
    X(0x39C, p2_cpu_target_x) \
    X(0x3A0, p1_cpu_target_y) \
    X(0x3A4, p2_cpu_target_y) \
    /* CPUが狙う敵2体。EnemyManagerの`+0x2AC444`（prio = 優先する敵）と`+0x2AC448`（first = 先に見つけた敵）が指すzEnemyの値。
     * `_x` = `+0x2D74` / `_y` = `+0x2D78`（floatのビットのまま）/ `_flags` = `+0x3380`（種別フラグ。ゲームの値のまま）
     * ポインタがNULLか壊れていれば3つとも0。
     * どちらもそのサイドのEnemyManagerから読む。CPUは`[Player+0x0C]+0x10`でEnemyManagerを取り、`Player+0x0C`は自分のサイドのzGameManagerSide（`0x004A7D90 + side*0x38 + 0x10`）を指すため。
     * 相手のサイドを指すのは`Player+0x10`（`0x00405562`〜`0x0040556B`が相手の`zero_hit_timer`を300と比べている）。
     * CPUは幽霊の数`EnemyManager+0x2AC3B8`も見る（`0x00404C97`）が、`pN_enemy_charge`と同じ値なので足していない。
     * `_flags`の意味: bit10-11 = 種別の値 / 0x01C0 = 幽霊 / 0x2000 = リリー（判定はC#のCoordRing.EnemyClass） */ \
    X(0x3A8, p1_enemy_prio_x) \
    X(0x3AC, p1_enemy_prio_y) \
    X(0x3B0, p1_enemy_prio_flags) \
    X(0x3B4, p2_enemy_prio_x) \
    X(0x3B8, p2_enemy_prio_y) \
    X(0x3BC, p2_enemy_prio_flags) \
    X(0x3C0, p1_enemy_first_x) \
    X(0x3C4, p1_enemy_first_y) \
    X(0x3C8, p1_enemy_first_flags) \
    X(0x3CC, p2_enemy_first_x) \
    X(0x3D0, p2_enemy_first_y) \
    X(0x3D4, p2_enemy_first_flags) \
    /* `pN_slow_mult_x` / `_y` = Player+0x1CDC / +0x1CE0: 低速移動（Shift）の倍率（floatのビットのまま）。毒霧の`pN_speed_mult`（+0x1CE4）とは別。
     * 移動量は`v = dir * [+0x1CE4] * [+0x1CDC]`（`0x0041C3AB` / `0x0041C3BC`）。
     * CPUが1tick先の位置を計算するとき（`0x00404845`〜`0x00404864`）にも両方を掛ける。
     * xとyは別々に書かれるので両方を記録する。 */ \
    X(0x3D8, p1_slow_mult_x) \
    X(0x3DC, p2_slow_mult_x) \
    X(0x3E0, p1_slow_mult_y) \
    X(0x3E4, p2_slow_mult_y) \
    /* `pN_enemy_sub_mask`: そのサイドにいる敵が実行中のスクリプトの番号（sub。`zEnemy+0xA1C`）。どちらのサイドにも入る。
     * bit k = sub kの敵が1体以上いる（数は分からない）。bit31 = 31以上のsubの敵がいる（subの上限は測っていない）。
     * 魔理沙のレーザーがどの攻撃で出たかを調べるのに使う。レーザーを出す子のsubが、ボスアタックなら9でExなら8になる。
     * 親の`pN_boss_sub`では決まらない。Exの子も同じ時間にいることがあるため。
     * 子はボスでもC2 / C3でもないことがあるので、種別によらず全部の敵を数える。 */ \
    X(0x3E8, p1_enemy_sub_mask) \
    X(0x3EC, p2_enemy_sub_mask)

/* 名前のない予備のu32は0x3F0〜0x438の19個。
 * 使用253 u32（名前つき252 + seq_end 1）+ 予備19 = 272 u32 = 1088B。
 * 語を足したらこの数を減らす。0になったら構造体のreserved_tailも消す（C99では長さ0の配列を書けない）。 */
#define TICKBUS_RECORD_TAIL_COUNT 19u
#define TICKBUS_RECORD_SEQ_END_OFF 0x43Cu

typedef struct TickRecord {
#define TICKBUS_X(off, name) unsigned int name;
    TICKBUS_RECORD_FIELDS(TICKBUS_X)
#undef TICKBUS_X
    unsigned int reserved_tail[TICKBUS_RECORD_TAIL_COUNT];
    unsigned int seq_end;   /* 書き終わるとseq_beginと同じ値になる */
} TickRecord;

#define TICKBUS_X(off, name) \
    TICKBUS_STATIC_ASSERT(offsetof(TickRecord, name) == (off), rec_##name);
TICKBUS_RECORD_FIELDS(TICKBUS_X)
#undef TICKBUS_X
TICKBUS_STATIC_ASSERT(offsetof(TickRecord, seq_end) == TICKBUS_RECORD_SEQ_END_OFF, rec_seq_end);
TICKBUS_STATIC_ASSERT(sizeof(TickRecord) == TICKBUS_RECORD_SIZE, rec_size);
TICKBUS_STATIC_ASSERT((TICKBUS_CAPACITY & TICKBUS_INDEX_MASK) == 0u, capacity_pow2);

/* ---------------------------------------------------------------------------
 * レコードを書く手順
 *
 * x86では書き込みがプログラムの順番どおりに見える（TSO）のでコンパイラの並べ替えだけを止めればよい。
 * フックの中でバスをロックしないようにlock前置命令とMemoryBarrier()は使わない。
 * ------------------------------------------------------------------------- */
static __inline void tickbus_barrier(void)
{
    __asm__ __volatile__("" ::: "memory");
}

/* 今のスレッドID。フックの中ではWin32 APIのGetCurrentThreadId()を呼べないのでTEBから読む。
 * x86ではfsセグメントの先頭がTEBで、+0x24がClientId.UniqueThread。 */
static __inline unsigned int tickbus_current_tid(void)
{
    unsigned int tid;
    __asm__ __volatile__("movl %%fs:0x24, %0" : "=r"(tid));
    return tid;
}

static __inline volatile TickRecord *tickbus_record(volatile TickBusHeader *h,
                                                    unsigned int idx)
{
    volatile unsigned char *base = (volatile unsigned char *)h + TICKBUS_HEADER_SIZE;
    return (volatile TickRecord *)(base + (idx & TICKBUS_INDEX_MASK) * TICKBUS_RECORD_SIZE);
}

/* 読む側の作ったTick Busが、このDLLと同じバージョンと大きさかどうか。違うなら書かない。 */
static __inline int tickbus_header_ok(volatile TickBusHeader *h)
{
    if (!h)
        return 0;
    if (h->magic != TICKBUS_MAGIC)
        return 0;
    if (h->version != TICKBUS_VERSION)
        return 0;
    if (h->record_size != TICKBUS_RECORD_SIZE)
        return 0;
    if (h->capacity != TICKBUS_CAPACITY)
        return 0;
    return 1;
}

/* 書き始める。seq_beginを「書いている途中」にしてレコードを返す。読む側を待たずに上書きする。 */
static __inline volatile TickRecord *tickbus_begin_write(volatile TickBusHeader *h,
                                                         unsigned int *out_idx)
{
    volatile TickRecord *r;
    unsigned int idx = h->write_index;

    /* 0xFFFFFFFFは書いている途中の印なので通し番号に使わない。 */
    if (idx == TICKBUS_SEQ_BUILDING)
        idx = 0u;

    r = tickbus_record(h, idx);
    r->seq_begin = TICKBUS_SEQ_BUILDING;
    tickbus_barrier();
    *out_idx = idx;
    return r;
}

/* 書き終わる。seq_end → seq_begin → write_indexの順に書く。読む側は先頭と末尾の番号が同じレコードだけを使う。 */
static __inline void tickbus_end_write(volatile TickBusHeader *h,
                                       volatile TickRecord *r, unsigned int idx)
{
    tickbus_barrier();
    r->seq_end = idx;
    tickbus_barrier();
    r->seq_begin = idx;
    tickbus_barrier();
    h->write_index = idx + 1u;
}

/* ===========================================================================
 * 座標リング（Coord Bus）
 *
 * 弾・敵・レーザー・Ex・自機ショットの座標と、撃破の爆風と危険物リストを毎tick書く。アプリは被弾窓を取得するときに読む。
 * 主リングとは別の共有メモリにする。こちらが読む前に上書きされても失うのは被弾窓1個だけで、Layer 0に保存する主リングのレコードには影響しない。
 *
 * 主リングと同じ所と違う所:
 *   - 座標・大きさ・角度は計算せずfloatのビットのまま書く。値を丸めて小さくするのは保存するときだけ
 *   - DLLは読む側を待たない。書いている途中のレコードはseq_begin / seq_endで見分ける
 *   - 通し番号は主リングと共通（tickhook_captureが主レコードのidxを渡す）。リングの長さは違うので通し番号で突き合わせる
 *
 * このリングはなくてもよい。読む側が共有メモリを作っていなければDLLは何もしない（`g_coordbus == NULL`）。
 * 共有メモリがあってもヘッダの`enable`が0なら書かない。処理が重すぎるときにDLLを注入し直さずに座標だけを止めるため。
 * ------------------------------------------------------------------------- */

#define COORDBUS_NAME_W         L"Local\\TH09TickCoord"
#define COORDBUS_MAGIC          0x43543954u   /* 'T9TC' (LE) */
/* レイアウトか値の意味を変えたら1つ上げる。
 * この番号は共有メモリのヘッダにしかなく、保存した被弾窓には残らない。被弾窓に何が記録されているかはレコードのflags（COORDBUS_FLAG_*）で判定する。 */
#define COORDBUS_VERSION        11u
#define COORDBUS_HEADER_SIZE    256u

/* 1サイドの枠数。ゲームの配列の要素数と同じ。
 * 弾537: 弾幕系176 + その他攻撃361。BulletManager+0x1A900から0x10C4バイトずつ。175番と536番は配列の終端の目印で常にstate==6
 * 敵128: capture.cのENEMY_SLOTSと同じ（0x0040F1FFの`cmp $0x80`）
 * 空き枠も詰めずに同じ位置へ0を書く。詰めると同じ列に別の弾が入り、Layer 0の圧縮が効かなくなる。
 * 空き枠の座標は読まない。倍速のときの処理を減らすため（capture.cのcoord_gather_bullets）。空き枠を0にしても圧縮の効きは落ちないはず（測っていない）。 */
#define COORDBUS_BULLET_SLOTS   537u
#define COORDBUS_ENEMY_SLOTS    128u
/* 1サイドのレーザーの枠数。`zBulletManager::on_tick`のループ（0x00414B53の`movl $0x30,-0xc(%ebp)`）と、空き枠を探すループ（0x004132D1の`cmp $0x30,%eax`）がどちらも48回。
 * 配列の終わり`0x24D424 + 0x30*0x59C = 0x25E164`は、次にある`fairy_bullet_count`の位置と一致する。 */
#define COORDBUS_LASER_SLOTS    48u
#define COORDBUS_SIDE_SLOTS     (COORDBUS_BULLET_SLOTS + COORDBUS_ENEMY_SLOTS)  /* 665 */
/* 両サイドのレーザーの枠数。laser_*の要素数。前半が1P。 */
#define COORDBUS_LASER_TOTAL    (2u * COORDBUS_LASER_SLOTS)                     /* 96 */
/* Exの枠数。`zExAttackManager+0x1C`の257枠から、確保に失敗したときに返す末尾の1枠を除いた数。capture.cのEX_ITEM_SCANと同じ値（静的アサートで比べている）。
 * 配列は1Pと2Pの共有で1本しかない。サイドごとに分けられないので_TOTALは作らず、撃ったサイドは`ex_side`に入れる。 */
#define COORDBUS_EX_SLOTS       256u
/* 1サイドの自機ショットの枠数。`zPlayer+0xC11C`の配列。
 * 配列を初期化する`0x0041F0C9`の`push $0x80`（128枠）・`push $0x484`（1枠の大きさ）・`lea 0xc11c(%esi),%edx`（先頭）から。 */
#define COORDBUS_SHOT_SLOTS     128u
#define COORDBUS_SHOT_TOTAL     (2u * COORDBUS_SHOT_SLOTS)                      /* 256 */
/* 1tickに記録できる撃破の爆風の数。同時に存在する爆風の実測の最大（24）より多くしてある。入りきらない分はヘッダの`blast_dropped`に数える。
 * ゲームの枠ではなく、そのtickに作られた爆風を前から詰める。そのためCOORDBUS_SLOTSには入れない。
 * 出たサイドは位置ではなく`blast_word`のbit1で見る。 */
#define COORDBUS_BLAST_SLOTS    32u
/* 1サイドの危険物リスト（当たり判定の候補の一覧）の要素数。ゲームの上限（`0x0041DA70`）と同じ。capture.cのHIT_ELEM_SLOTSと静的アサートで比べている。
 * 添字は枠番号ではなくそのtickに登録された順番。ゲームは毎フレーム件数だけを0に戻して前から詰め直すので同じ添字でも次のtickには別の物が入る。
 * ゲームのメモリでは件数より後ろに前のフレームの値が残っている。
 * x / y / kind / stateを持たず専用の8列だけなのでCOORDBUS_SLOTSには入れない。 */
#define COORDBUS_HITLIST_SLOTS  128u
#define COORDBUS_HITLIST_TOTAL  (2u * COORDBUS_HITLIST_SLOTS)                   /* 256 */
#define COORDBUS_SLOTS          (2u * COORDBUS_SIDE_SLOTS + COORDBUS_LASER_TOTAL \
                                 + COORDBUS_EX_SLOTS + COORDBUS_SHOT_TOTAL)     /* 1938 */

/* スロットの並び（x / y / kind / stateの添字）:
 *     [   0 ..  536]  1Pの弾           537枠
 *     [ 537 ..  664]  1Pの敵           128枠
 *     [ 665 .. 1201]  2Pの弾           537枠
 *     [1202 .. 1329]  2Pの敵           128枠
 *     [1330 .. 1377]  1Pのレーザー      48枠
 *     [1378 .. 1425]  2Pのレーザー      48枠
 *     [1426 .. 1681]  Ex               256枠（1Pと2Pの共有）
 *     [1682 .. 1809]  1Pの自機ショット 128枠
 *     [1810 .. 1937]  2Pの自機ショット 128枠
 * 保存するときの列の名前（p1_b0など）もこの順に付ける。
 * ExだけBASE_P1_* / BASE_P2_*がない。枠の位置からは撃ったサイドが分からないため。 */
#define COORDBUS_BASE_P1_BULLET 0u
#define COORDBUS_BASE_P1_ENEMY  COORDBUS_BULLET_SLOTS
#define COORDBUS_BASE_P2_BULLET COORDBUS_SIDE_SLOTS
#define COORDBUS_BASE_P2_ENEMY  (COORDBUS_SIDE_SLOTS + COORDBUS_BULLET_SLOTS)
#define COORDBUS_BASE_P1_LASER  (2u * COORDBUS_SIDE_SLOTS)
#define COORDBUS_BASE_P2_LASER  (2u * COORDBUS_SIDE_SLOTS + COORDBUS_LASER_SLOTS)
#define COORDBUS_BASE_EX        (2u * COORDBUS_SIDE_SLOTS + COORDBUS_LASER_TOTAL)
#define COORDBUS_BASE_P1_SHOT   (2u * COORDBUS_SIDE_SLOTS + COORDBUS_LASER_TOTAL \
                                 + COORDBUS_EX_SLOTS)
#define COORDBUS_BASE_P2_SHOT   (COORDBUS_BASE_P1_SHOT + COORDBUS_SHOT_SLOTS)

/* 1レコード = 4 (seq_begin) + 4 (flags) + 1938*4 × 3本（x / y / kind）
 *           + 96*4 × 8本（laser_*）+ 256*4 × 3本（ex_*）+ 256*4 × 2本（shot_*）
 *           + 32*4 × 4本（blast_*）+ 256*4 × 8本（hitlist_*）
 *           + 1938*2 (state) + 4 (seq_end)
 * = 44,040B。u16のstateをu32の配列より後ろに置いてあるので詰め物は入らない。
 * 共有メモリは 256 + 44040*8192 = 360,775,936B（344.06MiB）。
 * 32bitのゲーム（使えるのは2GBまで。LAAなし）でも、実機の走査で確保できることを確認済み。
 * 確保に失敗すると`g_coordbus`がNULLになり座標だけが記録されない。主リングとLayer 0には影響せず、エラーも表示されない。
 * 再走査の初回は`last_error`と`coord_ring_state`のPRESENTを必ず1回見る。 */
#define COORDBUS_RECORD_SIZE    44040u
/* レコードの数。2の累乗にする。最大の毎秒約4300tickで約1.9秒分。
 * 必要な長さは、被弾窓が遡る240tickと被弾を見つけるまでの遅れの合計。
 * Layer 0が1回に書き出すtick数が多すぎると、書き出している間に被弾窓が上書きされる。
 * 書き出すtick数はC#側の固定値（Layer0SchemaのCaptureSegmentTicks）で、この長さからは計算していない。長さを変えるときは固定値も見直す。 */
#define COORDBUS_CAPACITY       8192u
#define COORDBUS_INDEX_MASK     (COORDBUS_CAPACITY - 1u)
#define COORDBUS_TOTAL_SIZE     (COORDBUS_HEADER_SIZE + COORDBUS_RECORD_SIZE * COORDBUS_CAPACITY)

/* レコードのflags。主に区画を記録できたかどうか。区画が全部0でも立っていれば「何もなかった」と分かる。
 * P1 / P2に分かれたビット: そのサイドのポインタを読めた。読めなかった区画には0を書く（前に書いたレコードの座標を残さないため）
 * 1つしかないビット: 1Pと2Pを1つの配列かフックでまとめて記録しているもの。片方のサイドだけ記録できないことはない */
#define COORDBUS_FLAG_P1_BULLETS  0x1u
#define COORDBUS_FLAG_P1_ENEMIES  0x2u
#define COORDBUS_FLAG_P2_BULLETS  0x4u
#define COORDBUS_FLAG_P2_ENEMIES  0x8u
/* レーザーは弾と同じBulletManagerの中にあるので必ず弾のビットと同時に立つ。 */
#define COORDBUS_FLAG_P1_LASERS   0x10u
#define COORDBUS_FLAG_P2_LASERS   0x20u
/* Exの配列を読めた。 */
#define COORDBUS_FLAG_EX          0x40u
/* 弾の`state`のbit3以上に弾の出どころが入っている（COORDBUS_ORIGIN_*）。
 * フックを設置できなければ立たず、bit3以上は全部0になる。 */
#define COORDBUS_FLAG_BULLET_ORIGIN 0x80u
/* 自機ショットの配列を読めた。配列は`zPlayer`の中にある。
 * 立っていなければ枠が全部0でも「撃っていなかった」とは言えない。 */
#define COORDBUS_FLAG_P1_SHOTS    0x100u
#define COORDBUS_FLAG_P2_SHOTS    0x200u
/* 敵の`kind`のbit16-23に種別番号（`zEnemy+0x3368`）が入っている。常に立てる。読む前にCOORDBUS_FLAG_ENEMY_KIND_CLASHも見る。 */
#define COORDBUS_FLAG_ENEMY_KIND_IDX   0x400u
/* 撃破の爆風のフックを設置してある。
 * 立っていなければ`blast_*`は全部0で、爆風が出なかったのかは分からない。 */
#define COORDBUS_FLAG_ENEMY_BLAST      0x1000u
/* 危険物リストを読むフック（`DETOUR_SITE_SPEED_RESET`）を設置してある。
 * 立っていなければ`hitlist_*`は全部0で、危険物がなかったのかは分からない。
 * サイドごと・tickごとに有効かは主レコードの`pN_hit_list_count`のbit31（`TICKBUS_HITLIST_VALID`）で見る。同じフックが書くので0のサイドには要素も入っていない。 */
#define COORDBUS_FLAG_HITLIST          0x2000u
/* レーザーの`state`のbit3以上に作った敵が入っている（COORDBUS_LASER_ORIGIN_*）。
 * フックを設置できなければ立たず、bit3以上は全部0になる。 */
#define COORDBUS_FLAG_LASER_ORIGIN     0x4000u
/* `ex_variant`の上位16bitにExの種類番号が入っている（COORDBUS_EX_TYPE_*）。
 * フックを設置できなければ立たず、bit16以上は全部0になる。 */
#define COORDBUS_FLAG_EX_TYPE          0x8000u
/* 種別番号を入れられなかった敵の枠がある。`zEnemy+0x3380`のbit15以上は使われていない前提だが、1が立っている枠があった。
 * その枠の`kind`にはゲームの値をそのまま書く。このビットが立っているレコードでは、どの敵の`kind`もbit16-23を種別番号として読まない。
 * 立つことは想定していない（これまで立ったことはない）。走査中に気付けるようにヘッダの`enemy_kind_clash`にも数える。 */
#define COORDBUS_FLAG_ENEMY_KIND_CLASH 0x800u

/* --- `ex_variant`に入れるExの種類番号 ---------------------------------------
 *   bit  0-15  種類ごとのデータ`[item+0x34]+0x4C`のu16（意味はレコードの説明の`ex_variant`）
 *   bit 16-23  種類番号 + 1    1〜27 / 0 = 不明
 *
 * 種類番号はExを作る関数`0x004151F0`の第1引数（関数テーブル`0x004A0F78`の添字。0〜26）。+1するのは0番（霊夢のEx）があるため。
 * キャラのExアタックで出たExとボスの攻撃で出たExを区別するために入れる。霊夢・チルノ・てゐ・文・鈴仙は`kind`（更新関数のアドレス）がどちらも同じで区別できない。
 * 番号はExの枠に残らないので作った瞬間に取る。フックは`0x00415309`（空き枠の`+0x04`〜`+0x48`を書き終えて、種類ごとの初期化を呼ぶ前）。
 * そこでは`%esi` = 新しい枠、`[ebp+8]` = 種類番号、`[ebp-4]` = zExAttackManager。 */
#define COORDBUS_EX_VARIANT_MASK   0x0000FFFFu
#define COORDBUS_EX_TYPE_SHIFT     16u
#define COORDBUS_EX_TYPE_MASK      0x000000FFu
#define COORDBUS_EX_TYPE_COUNT     27u   /* 関数テーブル`0x004A0F78`の要素数 */
TICKBUS_STATIC_ASSERT(COORDBUS_EX_TYPE_COUNT <= COORDBUS_EX_TYPE_MASK, cex_type_fits);
TICKBUS_STATIC_ASSERT(((COORDBUS_EX_TYPE_MASK << COORDBUS_EX_TYPE_SHIFT)
                       & COORDBUS_EX_VARIANT_MASK) == 0u, cex_type_variant);

/* --- 敵の`kind`に入れる種別番号 ----------------------------------------------
 *
 *   bit  0-14  ゲームの種別フラグ`zEnemy+0x3380`（実測で立っていたビットは0x7EC0の範囲）
 *   bit 15     使わない（下のCLASHの判定用に空けてある）
 *   bit 16-23  種別番号`zEnemy+0x3368`のu8
 *   bit 24-31  予備（常に0）
 *
 * 種別番号は敵スクリプトのop138（`0x0040A28D`）が書く。引数の下位3バイトが`+0x3368` / `+0x3369` / `+0x336A`に入り、その先頭。
 * 種別番号で決まるもの:
 *   - 撃破の爆風の大きさ（`0x00410413`が読む）: 0 = 5.0 / 1 = 5.5 / 2 = 6.0 / 他 = 6.25
 *   - 妖精の色と判定サイズ（`zEnemy+0x2DBC`の値）: 0 = 青24 / 1 = 赤28 / 2 = 緑32 / 3 = 大36（sub 10だけ26）。判定の幅はこの値の2/3
 *   - 幽霊の色: 0 = 緑
 * 0〜3しか使われていなくても2bitに縮めない。ゲームは符号付きバイトとして読む（`0x004103E9` / `0x004112CD` / `0x004112EB`の`movsbl`）ので敵スクリプトがほかの値を書いたときに元の値が分からなくなる。
 * 読んでよいのは`COORDBUS_FLAG_ENEMY_KIND_IDX`が立っていて`COORDBUS_FLAG_ENEMY_KIND_CLASH`が立っていないレコードだけ。
 * 種別フラグだけを見るときは`kind & COORDBUS_ENEMY_KIND_WORD_MASK`にする。 */
#define COORDBUS_ENEMY_KIND_WORD_MASK  0x00007FFFu  /* ゲームの種別フラグ（bit0-14）。敵の種別を分ける`Z_CAT_MASK`（bit10-11）とは別 */
#define COORDBUS_ENEMY_KIND_IDX_SHIFT  16u
#define COORDBUS_ENEMY_KIND_IDX_MASK   0x000000FFu
/* `zEnemy+0x3380`にこのビットが1つでも立っていたら種別番号を入れない。 */
#define COORDBUS_ENEMY_KIND_CLASH_MASK (~COORDBUS_ENEMY_KIND_WORD_MASK)
/* 種別フラグと種別番号のビットが重ならない。 */
TICKBUS_STATIC_ASSERT((COORDBUS_ENEMY_KIND_WORD_MASK
                       & (COORDBUS_ENEMY_KIND_IDX_MASK
                          << COORDBUS_ENEMY_KIND_IDX_SHIFT)) == 0u,
                      cenemy_idx_no_overlap);
TICKBUS_STATIC_ASSERT((COORDBUS_ENEMY_KIND_WORD_MASK
                       & COORDBUS_ENEMY_KIND_CLASH_MASK) == 0u,
                      cenemy_clash_no_overlap);
/* bit15は種別フラグにも種別番号にも使わない。 */
TICKBUS_STATIC_ASSERT((COORDBUS_ENEMY_KIND_WORD_MASK & 0x8000u) == 0u, cenemy_bit15_free);
TICKBUS_STATIC_ASSERT(((COORDBUS_ENEMY_KIND_IDX_MASK
                        << COORDBUS_ENEMY_KIND_IDX_SHIFT) & 0x8000u) == 0u,
                      cenemy_bit15_not_idx);

/* --- 自機ショットの`kind` / `state` / `shot_w` / `shot_h` --------------------
 *
 * `kind`:
 *   bit  0- 7  スプライト番号`+0x46C`（実測では0 / 2 / 4だけ）
 *   bit  8-11  挙動の種類`+0x464`（0 = 当たったら消える / 2・3 = 貫通 / 4 = 消えて追加の演出）
 *   bit 12-23  ショットの定義の位置`(+0x480 - [zPlayer+0x30338]) >> 2`。0 = 不明
 *   bit 24-31  予備（常に0）
 * 通常ショットかC1かは定義の位置でしか確実に区別できない。
 * 境界はキャラごとに違う（`0x590` / `0x598` / `0x638` / `0x640`）ので読む側がキャラIDで表を引いて判定する。
 * 位置は実測で`0x43C`〜`0x13C8`（`>> 2`で271〜1266）なので12bitに収まる。
 * 位置を求められないか12bitに収まらないときは0にする。下位だけを入れると別のショットの定義に見える。位置0に定義はないので0と混ざらない。
 *
 * `state`は`+0x462`のまま。0 = 空き / 1 = 生存 / 2 = 命中後の消滅演出。
 * 2の枠も捨てずに記録する。2はショットが当たった瞬間に当たり判定の処理（`0x0041FE5A`）が書く値で、何に当たったかを知る唯一の材料になる。
 *
 * `shot_w` / `shot_h`は判定の全幅`+0x430`と全高`+0x434`（floatのビットのまま）。
 * 魔理沙のC1は高さが自機から当たった所までの長さで毎フレーム変わるので静的な表からは分からない。
 * u16に丸めて1つの語にまとめない。丸めるにはFPUを使うが、フックの中では使えない。 */
#define COORDBUS_SHOT_KIND_SPRITE_MASK  0x000000FFu
#define COORDBUS_SHOT_KIND_BEHAV_SHIFT  8u
#define COORDBUS_SHOT_KIND_BEHAV_MASK   0x0000000Fu
#define COORDBUS_SHOT_KIND_ENTRY_SHIFT  12u
#define COORDBUS_SHOT_KIND_ENTRY_MASK   0x00000FFFu
/* `+0x462`の値。 */
#define COORDBUS_SHOT_STATE_FREE        0u
#define COORDBUS_SHOT_STATE_ALIVE       1u
#define COORDBUS_SHOT_STATE_VANISH      2u
/* 3つの区画が重ならず、予備のbit24-31にもはみ出さない。 */
TICKBUS_STATIC_ASSERT((COORDBUS_SHOT_KIND_SPRITE_MASK
                       & (COORDBUS_SHOT_KIND_BEHAV_MASK
                          << COORDBUS_SHOT_KIND_BEHAV_SHIFT)) == 0u,
                      cshot_behav_no_overlap);
TICKBUS_STATIC_ASSERT(((COORDBUS_SHOT_KIND_BEHAV_MASK
                        << COORDBUS_SHOT_KIND_BEHAV_SHIFT)
                       & (COORDBUS_SHOT_KIND_ENTRY_MASK
                          << COORDBUS_SHOT_KIND_ENTRY_SHIFT)) == 0u,
                      cshot_entry_no_overlap);
TICKBUS_STATIC_ASSERT((((unsigned long)COORDBUS_SHOT_KIND_ENTRY_MASK
                        << COORDBUS_SHOT_KIND_ENTRY_SHIFT)
                       | (COORDBUS_SHOT_KIND_BEHAV_MASK
                          << COORDBUS_SHOT_KIND_BEHAV_SHIFT)
                       | COORDBUS_SHOT_KIND_SPRITE_MASK) <= 0xFFFFFFuL,
                      cshot_kind_fits_u24);
/* 3つの値が互いに違う（0以外を使用中とみなすため）。 */
TICKBUS_STATIC_ASSERT(COORDBUS_SHOT_STATE_FREE != COORDBUS_SHOT_STATE_ALIVE
                      && COORDBUS_SHOT_STATE_ALIVE != COORDBUS_SHOT_STATE_VANISH,
                      cshot_state_distinct);

/* --- 弾の`state`に入れる弾の出どころ（弾のスロットだけ）----------------------
 *
 *   bit  0- 2  ゲームの値`zBullet+0xDBE`。0 = 空き / 1〜5 = 使用中 / 6 = 配列の終端の目印
 *   bit  3- 7  弾源ID    1〜18 / 0 = 不明
 *   bit  8-15  撃った敵の枠 + 1    1〜128 / 0 = 不明（+1するのは枠0があるため）
 *
 * 使用中かは必ず`state & COORDBUS_STATE_ALIVE_MASK`で判定する。stateをそのまま0や6と比べると弾源IDの入った終端の目印を使用中の弾と間違える。
 *
 * 弾源IDは、弾を出現させる関数を呼んだ18か所のどこから来たか。DLLは戻りアドレスを番号にするだけで、白弾・Ex・ボスのような意味は付けない。
 * 番号と意味の対応表は読む側にある（C#のAnalysisTables.BulletOriginSitesPacked）。
 * 撃った敵の枠が入るのは敵スクリプトの2つの弾源（`0x0040A3AA` / `0x00408171`）だけ。ほかの弾源は0。
 * 撃った敵の種類（C2 / C3 / ボス / 妖精 / 幽霊 / リリー）は、同じtickの敵の`kind`を見れば分かるのでここには入れない。 */
#define COORDBUS_STATE_ALIVE_MASK   0x0007u
#define COORDBUS_ORIGIN_SITE_SHIFT  3u
#define COORDBUS_ORIGIN_SITE_MASK   0x001Fu
#define COORDBUS_ORIGIN_SITE_COUNT  18u      /* 弾を出現させる関数を呼ぶ所の数。call 0x4130f0が14 / 0x4131c0が4 */
#define COORDBUS_ORIGIN_ENEMY_SHIFT 8u
#define COORDBUS_ORIGIN_ENEMY_MASK  0x00FFu
/* 3つの区画が重ならず、弾源IDが5bitに収まる。弾源を足したらSITE_COUNTも直す（31まで）。 */
TICKBUS_STATIC_ASSERT(COORDBUS_ORIGIN_SITE_COUNT <= COORDBUS_ORIGIN_SITE_MASK,
                      corigin_site_fits);
TICKBUS_STATIC_ASSERT((COORDBUS_STATE_ALIVE_MASK
                       & (COORDBUS_ORIGIN_SITE_MASK << COORDBUS_ORIGIN_SITE_SHIFT)) == 0u,
                      corigin_site_no_overlap);
TICKBUS_STATIC_ASSERT(((COORDBUS_ORIGIN_SITE_MASK << COORDBUS_ORIGIN_SITE_SHIFT)
                       & (COORDBUS_ORIGIN_ENEMY_MASK << COORDBUS_ORIGIN_ENEMY_SHIFT)) == 0u,
                      corigin_enemy_no_overlap);
/* 枠番号 + 1が8bitに収まる。 */
TICKBUS_STATIC_ASSERT(COORDBUS_ENEMY_SLOTS <= COORDBUS_ORIGIN_ENEMY_MASK,
                      corigin_enemy_fits);
/* 全部入れてもu16に収まる（`state`はu16の配列）。 */
TICKBUS_STATIC_ASSERT(((COORDBUS_ORIGIN_ENEMY_MASK << COORDBUS_ORIGIN_ENEMY_SHIFT)
                       | (COORDBUS_ORIGIN_SITE_MASK << COORDBUS_ORIGIN_SITE_SHIFT)
                       | COORDBUS_STATE_ALIVE_MASK) <= 0xFFFFu,
                      corigin_fits_u16);

/* --- レーザーの`state`に入れる作った敵（レーザーのスロットだけ）--------------
 *
 *   bit  0- 2  ゲームの値`zLaser+0x584`。0 = 空き / 0以外 = 使用中（終端の目印はない）
 *   bit  3- 7  作った敵が実行中のスクリプトの番号（sub）+ 1    1〜31 / 0 = 不明（30以上は31にする）
 *   bit  8-15  作った敵の枠 + 1    1〜128 / 0 = 不明（+1するのは枠0があるため）
 *
 * 使用中かは必ず`state & COORDBUS_STATE_ALIVE_MASK`で判定する。
 * 魔理沙のレーザーがどの攻撃で出たかを知るために入れる。
 * レーザーを作る関数`0x00413290`を呼ぶのは`0x0040A58F`の1か所だけなので弾と違って呼び出し元では区別できない。代わりに作った敵を記録する。
 * ビットの位置と幅は弾の出どころと同じなのでCOORDBUS_ORIGIN_*を使う。
 *
 * フックはこの関数の中の`0x00413366`（`movl $0x1,0x584(%esi)`の10バイト）。命令の途中（+1〜+9）に来る分岐がないことは調べてある。
 * そこでは`%esi` = 新しいレーザー、`%edi` = 撃つ設定 = 敵 + 0x30C4（`0x0040A41F`の`lea 0x30c4(%edi),%esi` → `0x0040A579`の`push %esi`）。 */
#define COORDBUS_LASER_ORIGIN_SUB_SHIFT    COORDBUS_ORIGIN_SITE_SHIFT
#define COORDBUS_LASER_ORIGIN_SUB_MASK     COORDBUS_ORIGIN_SITE_MASK    /* 0x1F ⇒ sub+1は1..31 */
#define COORDBUS_LASER_ORIGIN_ENEMY_SHIFT  COORDBUS_ORIGIN_ENEMY_SHIFT
#define COORDBUS_LASER_ORIGIN_ENEMY_MASK   COORDBUS_ORIGIN_ENEMY_MASK   /* 0xFF ⇒ 敵の枠+1は1..128 */
/* この値以上のsubは31（SUB_MASK）にする。sub + 1をそのまま入れると、31以上のときに5bitからあふれて0（不明）などの別の値になる。 */
#define COORDBUS_LASER_ORIGIN_SUB_CAP      30u
TICKBUS_STATIC_ASSERT(COORDBUS_LASER_ORIGIN_SUB_CAP < COORDBUS_LASER_ORIGIN_SUB_MASK,
                      claser_origin_sub_cap_below_mask);

/* ---------------------------------------------------------------------------
 * 撃破の爆風1個分の`blast_word`
 *
 *   bit  0     PRESENT   爆風が入っている。0 = 空き
 *   bit  1     SIDE      出たサイド。0 = 1P / 1 = 2P
 *   bit  2     POS_OK    爆風の中心が`zEnemy+0x2DD4`から渡されていた
 *   bit  8-15  ENEMY     撃破された敵の枠 + 1（1〜128 / 0 = 不明）。+1するのは枠0があるため
 *   bit 16-23  IDX       種別番号`zEnemy+0x3368`。爆風の大きさと寿命が決まる
 *
 * フックは爆風を作る関数`0x0041D110`に置く。呼び出し元は`0x004104AF`の1か所だけ（それを含む`0x004102B0`の呼び出し元も1か所だけ）。
 * 爆風を出すかどうかはゲームが決める（リリーは`0x004102DE`、幽霊は`0x004103C4` / `0x004103C8`、リバーサルで消えたボスは`0x004113AE`、撃ち切りで消えた敵は敵スクリプトのop1）。
 * 出ないときはこの関数が呼ばれないのでDLLは条件を調べなくてよい。
 * 敵の枠の変化からは推定できない。撃破したフレームの終わりには枠が空いていて座標も種別も残らない。
 *
 * POS_OKは中心の読み方が正しいかの検査用。
 * 中心には関数に渡された`pos`（`0x004104AE push %edi`）を使う。`edi`は`0x0041039B lea 0x2dd4(%esi),%edi`で作られるので必ず`zEnemy+0x2DD4`を指すはず。
 * 爆風が入っているのにPOS_OKが0なら、この前提が間違っている。座標は捨てない（捨てると爆風が出なかったtickと区別できない）。
 * `zEnemy+0x2DD4`は座標リングの敵のx / y（`zEnemy+0x2D74`）とは別の座標なので値が一致するとは限らない。
 *
 * 大きさ・寿命・威力は`IDX`と`blast_kind`から決まるので入れない（C#のEnemyBlasts.Shape）。
 * ゲームの値は`0x00410413`〜`0x004104AF`にある: drは5.0 / 5.5 / 6.0 / 6.25、lifeは`idx + 8`、r0 = 32.0、wait = 4、dmgは幽霊2 / 他3。
 * ------------------------------------------------------------------------- */
#define COORDBUS_BLAST_PRESENT      0x00000001u
#define COORDBUS_BLAST_SIDE_SHIFT   1u
#define COORDBUS_BLAST_SIDE_MASK    0x00000001u
#define COORDBUS_BLAST_POS_OK       0x00000004u
#define COORDBUS_BLAST_ENEMY_SHIFT  8u
#define COORDBUS_BLAST_ENEMY_MASK   0x000000FFu
#define COORDBUS_BLAST_IDX_SHIFT    16u
#define COORDBUS_BLAST_IDX_MASK     0x000000FFu
/* 枠番号 + 1が8bitに収まる。 */
TICKBUS_STATIC_ASSERT(COORDBUS_ENEMY_SLOTS <= COORDBUS_BLAST_ENEMY_MASK,
                      cblast_enemy_fits);
/* 区画が互いに重ならない。 */
TICKBUS_STATIC_ASSERT((COORDBUS_BLAST_PRESENT
                       & (COORDBUS_BLAST_SIDE_MASK << COORDBUS_BLAST_SIDE_SHIFT)) == 0u,
                      cblast_present_side);
TICKBUS_STATIC_ASSERT(((COORDBUS_BLAST_SIDE_MASK << COORDBUS_BLAST_SIDE_SHIFT)
                       & COORDBUS_BLAST_POS_OK) == 0u, cblast_side_posok);
TICKBUS_STATIC_ASSERT(((COORDBUS_BLAST_ENEMY_MASK << COORDBUS_BLAST_ENEMY_SHIFT)
                       & (COORDBUS_BLAST_IDX_MASK << COORDBUS_BLAST_IDX_SHIFT)) == 0u,
                      cblast_enemy_idx);
TICKBUS_STATIC_ASSERT(((COORDBUS_BLAST_ENEMY_MASK << COORDBUS_BLAST_ENEMY_SHIFT)
                       & (COORDBUS_BLAST_PRESENT | COORDBUS_BLAST_POS_OK
                          | (COORDBUS_BLAST_SIDE_MASK
                             << COORDBUS_BLAST_SIDE_SHIFT))) == 0u,
                      cblast_low_bits);

/* ---------------------------------------------------------------------------
 * 座標リングのヘッダ（256B）
 * [P] = 読む側（アプリ）が書く / [D] = DLLが書く
 * ------------------------------------------------------------------------- */
#define COORDBUS_HEADER_FIELDS(X) \
    X(0x00, magic)         /* [P] 'T9TC' */ \
    X(0x04, version)       /* [P] COORDBUS_VERSION */ \
    X(0x08, record_size)   /* [P] COORDBUS_RECORD_SIZE */ \
    X(0x0C, capacity)      /* [P] 8192（2の冪） */ \
    X(0x10, write_index)   /* [D] 次に書く通し番号。主リングと同じseq */ \
    X(0x14, coord_state)   /* [D] TICKBUS_STATE_*。主リングのhook_stateと同じ値 */ \
    X(0x18, last_error)    /* [D] TICKBUS_ERR_* */ \
    X(0x1C, game_pid)      /* [D] */ \
    X(0x20, slot_count)    /* [P] COORDBUS_SLOTS。違えばDLLは書かない */ \
    /* [P] 0 = 書かない。DLLを注入し直さずに座標だけを止められる。主リングとLayer 0には影響しない。 */ \
    X(0x24, enable)        \
    X(0x28, coord_ticks)   /* [D] 実際に書いたレコード数 */ \
    X(0x2C, skipped_ticks) /* [D] enableが0で書かなかったtick数 */ \
    /* --- 弾の出どころ。記録できない理由を調べるための3つ ---
     * `hits`が増えない: 対戦していないか、フックがない（`origin_error`）
     * `dropped`だけが増える: 弾の枠が足りなかったか、どちらのサイドか分からなかった
     * 捨てた弾の出どころは0（不明）になるだけで、ほかの弾の出どころは変わらない。 */ \
    X(0x30, origin_hits)   /* [D] 出どころを記録した回数 */ \
    X(0x34, origin_dropped)/* [D] 記録せずに捨てた回数（枠が足りない・サイドが不明・範囲の外の合計） */ \
    /* [D] フック4本の設置結果（TICKBUS_ERR_*）。0以外なら出どころは記録されず、COORDBUS_FLAG_BULLET_ORIGINも立たない。 */ \
    X(0x38, origin_error) \
    /* [D] 種別番号を入れられなかった敵の枠の延べ数（`zEnemy+0x3380`のbit15以上が使われていた）。0のはずの値。
     * 増えたら敵の`kind`のbit16-23を種別番号として読まない。レコードごとにはCOORDBUS_FLAG_ENEMY_KIND_CLASHで分かる。 */ \
    X(0x3C, enemy_kind_clash) \
    /* --- 撃破の爆風。3つの意味は弾の出どころと同じ ---
     * `blast_error`が0以外: フックがない
     * `hits`が増えない: 敵が撃破されていない
     * `dropped`だけが増える: 1tickに32個を超えたか、どちらのサイドか分からなかった */ \
    X(0x40, blast_hits)    \
    X(0x44, blast_dropped) \
    X(0x48, blast_error)   \
    /* [D] 危険物リストの件数が128を超えた回数（サイドごと・tickごと）。0のはずの値（ゲームの上限も128。`0x0041DA70`）。
     * 超えたtickには先頭の128個だけを記録する。
     * 危険物リストは速度係数フックで読むので、フックの状態は主リングのヘッダの`speed_error` / `speed_ticks`で見る。 */ \
    X(0x4C, hitlist_clamped) \
    /* --- レーザーを作った敵。3つの意味は弾の出どころと同じ ---
     * `laser_origin_error`が0以外: フックがない
     * `hits`が増えない: レーザーが1本も出ていない
     * `dropped`だけが増える: どちらのサイドか分からなかった（対戦していないtickを含む） */ \
    X(0x50, laser_origin_hits) \
    X(0x54, laser_origin_dropped) \
    X(0x58, laser_origin_error) \
    /* --- Exの種類番号。3つの意味は弾の出どころと同じ ---
     * `ex_type_error`が0以外: フックがない
     * `hits`が増えない: Exが1個も出ていない
     * `dropped`が増える: 枠か種類番号が想定の範囲の外にある */ \
    X(0x5C, ex_type_hits) \
    X(0x60, ex_type_dropped) \
    X(0x64, ex_type_error)

#define COORDBUS_HEADER_TAIL_COUNT 38u   /* 0x68 .. 0xFC */

typedef struct CoordBusHeader {
#define TICKBUS_X(off, name) unsigned int name;
    COORDBUS_HEADER_FIELDS(TICKBUS_X)
#undef TICKBUS_X
    unsigned int reserved_tail[COORDBUS_HEADER_TAIL_COUNT];
} CoordBusHeader;

#define TICKBUS_X(off, name) \
    TICKBUS_STATIC_ASSERT(offsetof(CoordBusHeader, name) == (off), chdr_##name);
COORDBUS_HEADER_FIELDS(TICKBUS_X)
#undef TICKBUS_X
TICKBUS_STATIC_ASSERT(sizeof(CoordBusHeader) == COORDBUS_HEADER_SIZE, chdr_size);

/* ---------------------------------------------------------------------------
 * 座標リングのレコード
 *
 * 構造体の配列にせず、x・y・stateなどをそれぞれ1本の配列にする。保存するときは列ごとに並べるので最初から列になっている方が変換しやすい。
 * u16の`state`はu32の配列より後ろに置く。前に置くと詰め物が入り、読む側が計算した位置とずれる。
 *
 * --- `state`: 使用中かどうか（スロットの種類ごとに意味が違う）---------------
 *   弾         `zBullet+0xDBE`。下位3bitが0 = 空き / 1〜5 = 使用中 / 6 = 配列の終端の目印。bit3以上は弾の出どころ（COORDBUS_ORIGIN_*）
 *   敵         `zEnemy+0x337C`の下位u16。bit0が1なら使用中
 *   レーザー   `zLaser+0x584`の下位u16。下位3bitが0 = 空き / 0以外 = 使用中（実測では1だけ）。bit3以上は作った敵（COORDBUS_LASER_ORIGIN_*）
 *   Ex         `zExAttackManagerItem+0x0C`。0 = 空き / 1 = 使用中
 *   自機ショット`zPlayerBullet+0x462`。0 = 空き / 1 = 生存 / 2 = 命中後の消滅演出（2も使用中として記録する）
 * 弾とレーザーは`state & COORDBUS_STATE_ALIVE_MASK`で判定する。
 * 使用中かを座標で判定しない。ゲームのメモリでは空き枠に最後の座標が残る。DLLは空き枠に0を書くが、以前に保存した被弾窓には残った座標が入っているものがある。
 * Exの`+0x0C`を書くのは確保（`0x004152BE movl $0x1,0xc(%esi)`）と解放（`0x004153D2`）だけ。確保は直前の`0x004152B9 rep stos`で枠の0x4Cバイト全部を0にする。
 * Exのタイマー`item+0x10`は使用中かの判定に使えない。解放した後も値が残る。
 *
 * --- `kind`: 種類（スロットの種類ごとに意味が違う）--------------------------
 *   弾         `zBullet+0x10C0`のu32。下位16bit = スプライト番号 / 上位16bit = 色。主レコードの`pN_hit_obj`と同じ並びなのでTICKBUS_HIT_OBJ_*で取り出せる
 *   敵         `zEnemy+0x3380`の種別フラグと種別番号（COORDBUS_ENEMY_KIND_*）。`state`の`+0x337C`とは別のアドレス
 *              幽霊 = bit6-8が0以外 / リリーホワイト = bit13 / ボス = bit10-11が3 / 妖精 = `(cat & 0x4DC0) == 0`
 *              この式はゲームが敵を数える処理から求めた。判定するのは読む側（C#のCoordRing.EnemyClass）
 *   レーザー   `zLaser+0x594`のu32。下位16bit = transform_flags / 上位16bit = 色
 *              `+0x594`・配列の先頭`0x24D424`・1枠の大きさ`0x59C`がどれも4の倍数なのでどの枠も4B境界で読める（capture.cの静的アサート）
 *   Ex         `zExAttackManagerItem+0x40`の更新関数のアドレス。Exの種類ごとに決まっている（`0x004152F4 mov %edx,0x40(%esi)`が`[0x004A0F7C + type*0x10]`からコピーする）
 *              アドレスからキャラ名と効果の半径を引く表は読む側にある（C#のExItems.KindParts）
 *   自機ショット スプライト番号・挙動の種類・ショットの定義の位置（COORDBUS_SHOT_KIND_*）
 * DLLは値から種類を判定しない。1938枠分の判定をフックの中でしないため。
 * `pN_hit_obj`には当たった1発しか入らないので周りに何が飛んでいたかはここにしか残らない。
 *
 * --- レーザー専用の8本（添字は0〜95。前半が1P）-------------------------------
 * x / yには始点（`zLaser+0x548`のzFloat3）が入る。始点は回転の中心でもある。
 *   `laser_angle`  `+0x554` 角度（ラジアン。float）
 *   `laser_tail`   `+0x558` 軸に沿った尾の位置（float）
 *   `laser_head`   `+0x55C` 軸に沿った頭の位置（float）
 *   `laser_width`  `+0x564` 幅。float（当たり判定の half.y はこの 0.25 倍）
 *   `laser_timer`  `+0x590` フレーム数。zTimer（`+0x588`）のint（0x00401520 / 0x00401540が`this+0x08`を読む）
 *   `laser_gate0`  `+0x574` フェーズ0で当たり判定が始まるフレーム（s32）
 *   `laser_gate2`  `+0x580` フェーズ2で当たり判定が終わるフレーム（s32）
 *   `laser_phase`  `+0x598` 下位8bit = フェーズ（0 / 1 / 2）。上位8bitは`+0x599`で用途は調べていない
 * 当たり判定の矩形は0x00412830が作る（0x00414BCB〜0x00414C11）:
 *   pos=(始点x + 尾 + 0.5*(頭-尾), 始点y) / half=(頭-尾, 0.5*幅)（内部で更に ×0.5）/ pivot=始点 / angle=+0x554
 * 使用中でも当たらない時間がある。当たるのは次のときだけ（0x00414D52 / 0x00414DEC / 0x00414EB7。符号付きで比べる）:
 *   フェーズ0: `timer >= gate0` / フェーズ1: 常に当たる / フェーズ2: `timer < gate2`
 * 判定するのは読む側（C#のCoordRing.LaserIsLethal）。
 *
 * --- Ex専用の3本（添字は0〜255。1Pと2Pの共有）--------------------------------
 * x / yには出現した位置（`item+0x20`のzFloat3。`0x004152C7`が引数からコピーする）が入る。
 *   `ex_timer`   `item+0x18` フレーム数。zTimer（`item+0x10`）のint
 *                毒霧が効くのは`20 < timer < 300`の間だけ（`0x0044A52D`が`timer < 300`、`0x0044A53D`が`timer > 20`）。見えていても効かない時間がある
 *   `ex_side`    `item+0x08` 撃ったサイド。0 = 1P / 1 = 2P（`0x004152E5`）。主リングの`pN_ex_active`のNと同じ向き
 *   `ex_variant` `[item+0x34]+0x4C`のu16。上位16bitは種類番号（COORDBUS_EX_TYPE_*）
 *                `item+0x34`は種類ごとのデータへのポインタ。壊れていれば（`ptr_ok`）0を入れる
 *                `+0x4C`の意味は種類ごとに違う。使えるのは幽香（更新関数`0x00448490`）だけなので読む側は先に`kind`で種類を調べる
 * 幽香の`+0x4C`は幻想春花の種類で、`0x004485D5`の乱数（0〜3）を`0x004485E1 mov %ax,0x4c(%edi)`が書く。
 *   `%edi`は`0x0044849D`の`mov 0x34(%esi),%edi`で決まり`0x00448541`まで変わらない。
 *   画像: `0x004485F1 add $0x9,%edx`でanmスクリプトの9〜12番になり、回転の向きが決まる
 *   半径: `0x00448541 cmpw $0x2,0x4c(%edi)`で18.0か28.0になる
 *   幽香のコード（`0x00448320`〜`0x00448640`）で`+0x4C`を書くのは`0x004485E1`だけなのでほかの値は入らない。
 * 毒霧（メディスン）と弾幕裁判（映姫）は当たり判定を登録しない。`pN_hit_*`には出てこないので盤面に描くにはこの配列が要る。
 * 効果の半径は定数なので記録しない。毒霧64.0（`.rdata 0x00491654`に64² = 4096.0）/ 弾幕裁判32.0（`0x00491660`に32² = 1024.0）。
 *
 * --- 自機ショット専用の2本（添字は0〜255。前半が1P）---------------------------
 * x / yには今の座標（`zPlayerBullet+0x2A4`のzFloat3）が入る。
 *   `shot_w` `+0x430`: 判定の全幅（float）
 *   `shot_h` `+0x434`: 判定の全高（float）
 * ゲームは全幅と全高を0.5倍して中心から足し引きする（`0x0041F2C2`）。半分にするのは読む側。
 * 魔理沙のC1の判定は16×48で出現し、16×255.4〜408.6まで伸びる（実測）。
 * 記録しないもの:
 *   速度・角度: 続く2tickの座標の差で分かる
 *   威力: `kind`の定義の位置とキャラIDで決まる
 *   z: `state`で決まる
 *   過去32点の座標（`+0x2B0`）: ゲームが使うのは魔理沙のレーザーだけ。ほかのショットは前のtickのレコードから分かる
 *
 * --- 危険物リスト専用の8本（添字は0〜255。前半が1P）---------------------------
 * CPUの弾避けが見た当たり判定の候補。`0x0040F8E0`が登録し、`0x0041D810`（CPUの弾避け）が読む。
 * 1件0x30バイトのうちCPUが読む8個の値だけを記録する。z（`+0x08` / `+0x14` / `+0x20`）と弾のポインタ（`+0x2C`）はCPUが読まないので記録しない。
 * 読めるのは`Player::on_tick`の末尾だけ。件数`pN_hit_list_count`も同じ所で読むので件数と要素は必ず同じtickのものになる。
 *   41eae0: call 0x41ba80                 ここで読む（DETOUR_SITE_SPEED_RESET）
 *   41eaf9: movl $0x0,0x1b70(%esi)        ゲームが件数（0x36C+0x1804）を0に戻す
 * tickhook_captureはもう件数が0になった後に実行されるので読んだ値は次のtickのレコードに入る（被弾・爆風・速度係数と同じ）。
 * 人間のサイドも記録する。ゲームが何を危険物とみなしていたかが分かるため。
 * ------------------------------------------------------------------------- */
#define COORDBUS_RECORD_FIELDS(X) \
    X(0x0000, seq_begin)   /* 主リングと同じ通し番号。0xFFFFFFFF = 書いている途中 */ \
    X(0x0004, flags)       /* COORDBUS_FLAG_* */ \
    X(0x0008, x)           /* u32 × 1938。floatのビットのまま（レーザーは始点 / Exは出現した位置） */ \
    X(0x1E50, y)           /* 同上 */ \
    X(0x3C98, kind)        /* u32 × 1938。スロットの種類ごとに意味が違う（上の説明） */ \
    X(0x5AE0, laser_angle) /* ここから8本はu32 × 96（レーザーだけ） */ \
    X(0x5C60, laser_tail)  \
    X(0x5DE0, laser_head)  \
    X(0x5F60, laser_width) \
    X(0x60E0, laser_timer) \
    X(0x6260, laser_gate0) \
    X(0x63E0, laser_gate2) \
    X(0x6560, laser_phase) \
    X(0x66E0, ex_timer)    /* ここから3本はu32 × 256（Exだけ） */ \
    X(0x6AE0, ex_side)     \
    X(0x6EE0, ex_variant)  /* 下位16bit = 種類ごとのデータ（使えるのは幽香だけ） / bit16-23 = 種類番号 + 1 */ \
    X(0x72E0, shot_w)      /* ここから2本はu32 × 256（自機ショットだけ）。floatのビットのまま */ \
    X(0x76E0, shot_h)      \
    X(0x7AE0, blast_x)     /* ここから4本はu32 × 32（そのtickに作られた爆風）。
                            * 添字は枠番号ではなく作られた順番なので、同じ添字でも次のtickには別の爆風が入る。空きは`blast_word == 0`。
                            * 中心は爆風を作る関数に渡された座標（floatのビットのまま）。 */ \
    X(0x7B60, blast_y)     \
    X(0x7BE0, blast_kind)  /* 撃破された敵の`zEnemy+0x3380`（種別番号は入れない）。
                            * 座標リングの敵の`kind`は撃破と同じフレームに0になるので、ここにしか残らない。
                            * 幽霊bit6-8 / リリーbit13 / ボスbit10-11 / 吸霊bit12（判定はC#のCoordRing.EnemyClass）。 */ \
    X(0x7C60, blast_word)  /* COORDBUS_BLAST_* */ \
    X(0x7CE0, hitlist_x)   /* ここから8本はu32 × 256（危険物リスト。1Pが0〜127 / 2Pが128〜255）。floatのビットのまま。
                            * 添字はそのtickに登録された順番。件数は主レコードの`pN_hit_list_count`で、件数より後ろは0。
                            * x / y = 要素の`+0x00` / `+0x04`（弾なら`zBullet+0xD4C`のコピー） */ \
    X(0x80E0, hitlist_y)      \
    X(0x84E0, hitlist_pivot_x) /* 要素の`+0x0C` / `+0x10`。回転した矩形の中心（`41d97e: lea 0xc(%edi),%edx`。`0x0041BFC0`の中は読んでいないので名前は推定）。
                                * `hitlist_angle`が0でない要素でだけ読む。書くのは`0x00412830`（レーザーの登録）だけで、ほかの要素には前に登録された物の値が残っている。 */ \
    X(0x88E0, hitlist_pivot_y) \
    X(0x8CE0, hitlist_half_x)  /* 要素の`+0x18` / `+0x1C`。大きさの半分（`41d926: lea 0x18(%edi),%eax`） */ \
    X(0x90E0, hitlist_half_y)  \
    X(0x94E0, hitlist_radius)  /* 要素の`+0x24`。0以外なら円で判定する（`41d906`） */ \
    X(0x98E0, hitlist_angle)   /* 要素の`+0x28`。0以外なら回転した矩形で判定する（`41d91c`） */ \
    X(0x9CE0, state)       /* u16 × 1938。u32の配列より後ろに置く。スロットの種類ごとに意味が違う（上の説明） */ \
    X(0xAC04, seq_end)

typedef struct CoordRecord {
    unsigned int   seq_begin;
    unsigned int   flags;
    unsigned int   x[COORDBUS_SLOTS];
    unsigned int   y[COORDBUS_SLOTS];
    unsigned int   kind[COORDBUS_SLOTS];
    unsigned int   laser_angle[COORDBUS_LASER_TOTAL];
    unsigned int   laser_tail[COORDBUS_LASER_TOTAL];
    unsigned int   laser_head[COORDBUS_LASER_TOTAL];
    unsigned int   laser_width[COORDBUS_LASER_TOTAL];
    unsigned int   laser_timer[COORDBUS_LASER_TOTAL];
    unsigned int   laser_gate0[COORDBUS_LASER_TOTAL];
    unsigned int   laser_gate2[COORDBUS_LASER_TOTAL];
    unsigned int   laser_phase[COORDBUS_LASER_TOTAL];
    unsigned int   ex_timer[COORDBUS_EX_SLOTS];
    unsigned int   ex_side[COORDBUS_EX_SLOTS];
    unsigned int   ex_variant[COORDBUS_EX_SLOTS];   /* 下位16bit = 種類ごとのデータ / bit16-23 = 種類番号 + 1 */
    unsigned int   shot_w[COORDBUS_SHOT_TOTAL];     /* floatのビットのまま */
    unsigned int   shot_h[COORDBUS_SHOT_TOTAL];
    unsigned int   blast_x[COORDBUS_BLAST_SLOTS];    /* floatのビットのまま */
    unsigned int   blast_y[COORDBUS_BLAST_SLOTS];
    unsigned int   blast_kind[COORDBUS_BLAST_SLOTS]; /* 撃破された敵の +0x3380 */
    unsigned int   blast_word[COORDBUS_BLAST_SLOTS]; /* COORDBUS_BLAST_* */
    /* 危険物リスト。前半（0〜127）が1P、後半（128〜255）が2P。どれもfloatのビットのまま。 */
    unsigned int   hitlist_x[COORDBUS_HITLIST_TOTAL];
    unsigned int   hitlist_y[COORDBUS_HITLIST_TOTAL];
    unsigned int   hitlist_pivot_x[COORDBUS_HITLIST_TOTAL];
    unsigned int   hitlist_pivot_y[COORDBUS_HITLIST_TOTAL];
    unsigned int   hitlist_half_x[COORDBUS_HITLIST_TOTAL];
    unsigned int   hitlist_half_y[COORDBUS_HITLIST_TOTAL];
    unsigned int   hitlist_radius[COORDBUS_HITLIST_TOTAL];
    unsigned int   hitlist_angle[COORDBUS_HITLIST_TOTAL];
    unsigned short state[COORDBUS_SLOTS];
    unsigned int   seq_end;
} CoordRecord;

#define TICKBUS_X(off, name) \
    TICKBUS_STATIC_ASSERT(offsetof(CoordRecord, name) == (off), crec_##name);
COORDBUS_RECORD_FIELDS(TICKBUS_X)
#undef TICKBUS_X
TICKBUS_STATIC_ASSERT(sizeof(CoordRecord) == COORDBUS_RECORD_SIZE, crec_size);
TICKBUS_STATIC_ASSERT((COORDBUS_CAPACITY & COORDBUS_INDEX_MASK) == 0u, ccapacity_pow2);
/* 読む側はレコードの末尾4バイトをseq_endとして読む。 */
TICKBUS_STATIC_ASSERT(offsetof(CoordRecord, seq_end) + 4u == COORDBUS_RECORD_SIZE,
                      crec_seq_end_tail);

/* --- 座標リングのレコードを書く手順 ----------------------------------------
 * 主リングと同じ順番で書く。違うのは通し番号を自分で決めず引数で受け取ること。
 * 同じtickのレコードを同じ番号にするためtickhook_captureが主レコードのidxを渡す。 */
static __inline volatile CoordRecord *coordbus_record(volatile CoordBusHeader *h,
                                                      unsigned int idx)
{
    volatile unsigned char *base = (volatile unsigned char *)h + COORDBUS_HEADER_SIZE;
    return (volatile CoordRecord *)(base + (idx & COORDBUS_INDEX_MASK) * COORDBUS_RECORD_SIZE);
}

static __inline int coordbus_header_ok(volatile CoordBusHeader *h)
{
    if (!h)
        return 0;
    if (h->magic != COORDBUS_MAGIC)
        return 0;
    if (h->version != COORDBUS_VERSION)
        return 0;
    if (h->record_size != COORDBUS_RECORD_SIZE)
        return 0;
    if (h->capacity != COORDBUS_CAPACITY)
        return 0;
    if (h->slot_count != COORDBUS_SLOTS)
        return 0;
    return 1;
}

static __inline volatile CoordRecord *coordbus_begin_write(volatile CoordBusHeader *h,
                                                           unsigned int idx)
{
    volatile CoordRecord *r = coordbus_record(h, idx);
    r->seq_begin = TICKBUS_SEQ_BUILDING;
    tickbus_barrier();
    return r;
}

static __inline void coordbus_end_write(volatile CoordBusHeader *h,
                                        volatile CoordRecord *r, unsigned int idx)
{
    tickbus_barrier();
    r->seq_end = idx;
    tickbus_barrier();
    r->seq_begin = idx;
    tickbus_barrier();
    h->write_index = idx + 1u;
}

#endif /* TH09_TICKBUS_H */
