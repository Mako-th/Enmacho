/* TH09 tick hook - DllMainとエクスポート関数
 *
 * フックの設置・解除と状態の切り替えを、ゲームの外のプロセスから行うための関数。
 * どれもLPTHREAD_START_ROUTINEと同じ形なのでCreateRemoteThreadで直接呼べる。名前の装飾はリンカの -Wl,--kill-atで消す。
 *
 *   TickHookAttach(param)     フックを入れる
 *                             param 0 = Tick BusがあればRUNNING、なければARMED
 *                             param 1 = 必ずARMED（レコードを書かない。原因の切り分け用）
 *                             CAPTURE（0x0042C700）だけは必須。入力（0x0042AD3F / 0x0042BE0B）・被弾（0x0041E8DA）・
 *                             速度係数（0x0041BA80）・弾の由来・爆風・レーザーの由来・Exの種類番号は入らなくても続ける
 *   TickHookDetach(param)     入れたフックを全部外して元のバイト列に戻す。paramは使わない
 *   TickHookStatus(param)     状態をTICKBUS_STATUS_PACK()の形で返す。paramは使わない
 *   TickHookSetState(param)   param 1 = ARMED、2 = RUNNING（共有メモリをまだ開いていなければ開く）
 *   TickHookFastScan(param)  走査中の書き換え（tickbus.hのTICKBUS_FAST_*）。戻り値はTICKBUS_FAST_PACKの形
 *                             param 0 = 調べるだけ、1 = 切り替える、2 = 戻す
 *                             1のときはth09.exeのPresentの呼び出しも差し替える。走査中に描画を飛ばす指示（NoDraw）で使う
 *
 * 戻り値は0 = 成功、それ以外 = TICKBUS_ERR_*（TickHookStatusとTickHookVpatchSkipを除く）。
 *
 * 二重の注入は名前付きミューテックス（Local\TH09TickHook）で防ぐ。DllMainで作り、既にあればTickHookAttachは何もせずにTICKBUS_ERR_ALREADYを返す。
 *
 * フックを外した後もトランポリンは解放せず、FreeLibraryもしない。Tick Busのビューも閉じない。
 * フックの中を実行しているスレッドがないことを保証できないため。どれもプロセスが終われば解放される。 */

#include <windows.h>

#include "detour.h"

static HANDLE g_map;
static HANDLE g_coord_map;        /* 座標リング（任意） */
static unsigned int g_coord_error;
static HANDLE g_mutex;
static int    g_already;          /* 別の花映塚が先に同じ名前のミューテックスを持っていた */
static unsigned int g_input_error; /* 入力のフックの設置結果。入らなくても注入は成功とするのでg_last_errorとは別に持つ */
static unsigned int g_hit_error;   /* 被弾のフックの設置結果。別に持つ理由は同じ */
static unsigned int g_speed_error; /* 速度係数のフックの設置結果。別に持つ理由は同じ */
/* 弾の由来のフック4つの設置結果。一部だけ入ると誤った由来を書くので4つをまとめて1つの結果にする。 */
static unsigned int g_origin_error;
/* 撃破の爆風のフック（0x0041D110）の設置結果 */
static unsigned int g_blast_error;
/* レーザーの由来のフック（0x00413366）の設置結果 */
static unsigned int g_laser_origin_error;
/* Exの種類番号のフック（0x00415309）の設置結果 */
static unsigned int g_ex_type_error;

/* 弾の由来のフックを入れる順。空き枠がなかったことを記録するALLOC_FAILを先に入れる。
 * BULLETを先に入れるとALLOC_FAILが入るまでの間に空き枠がなくなったとき、使用中の別の弾に誤った由来を書く。
 * ALLOC_FAILだけが入っている間はその記録を読む関数がまだ動かないので害はない。 */
static const unsigned int k_origin_site_order[4] = {
    DETOUR_SITE_ALLOC_FAIL_LO, DETOUR_SITE_ALLOC_FAIL_HI,
    DETOUR_SITE_BULLET_LO,     DETOUR_SITE_BULLET_HI,
};

static void *origin_site_fn(unsigned int site)
{
    if (site == DETOUR_SITE_BULLET_LO)
        return (void *)tickhook_bullet_lo;
    if (site == DETOUR_SITE_BULLET_HI)
        return (void *)tickhook_bullet_hi;
    return (void *)tickhook_alloc_fail;   /* ALLOC_FAIL_LOと_HIは同じ関数を使う */
}

/* 弾の由来のフックを4つとも入れる。1つでも失敗したら入れた分を外す。 */
static unsigned int install_bullet_origin(void)
{
    unsigned int i, rc;

    for (i = 0u; i < 4u; i++) {
        rc = detour_install(k_origin_site_order[i],
                            origin_site_fn(k_origin_site_order[i]));
        if (rc != TICKBUS_ERR_NONE) {
            /* 一部だけ残ると危険なので入れた分を外す。外せなかったフックがあっても次へ進む。
             * ここで止めるとほかのフックの後始末ができない。 */
            while (i > 0u) {
                i--;
                if (detour_is_installed(k_origin_site_order[i]))
                    (void)detour_remove(k_origin_site_order[i]);
            }
            return rc;
        }
    }
    return TICKBUS_ERR_NONE;
}

static unsigned int remove_bullet_origin(void)
{
    unsigned int i, rc = TICKBUS_ERR_NONE;

    /* 入れたときと逆の順に外す（BULLETが先）。
     * ALLOC_FAILを先に外すとその間に空き枠がなくなったとき誤った由来を書く。 */
    for (i = 4u; i > 0u; i--) {
        unsigned int site = k_origin_site_order[i - 1u];
        if (detour_is_installed(site)) {
            unsigned int r = detour_remove(site);
            if (rc == TICKBUS_ERR_NONE)
                rc = r;
        }
    }
    return rc;
}

/* Tick Bus（主リング）の共有メモリを開く。作るのは読み取り側で、DLLは開くだけ。
 * なければフックは入ったまま何も書かない。 */
static unsigned int open_tickbus(void)
{
    volatile TickBusHeader *h;

    if (g_tickbus)
        return TICKBUS_ERR_NONE;

    if (!g_map) {
        g_map = OpenFileMappingW(FILE_MAP_WRITE, FALSE, TICKBUS_NAME_W);
        if (!g_map)
            return TICKBUS_ERR_BUS_MISSING;
    }

    h = (volatile TickBusHeader *)MapViewOfFile(g_map, FILE_MAP_WRITE, 0, 0,
                                                TICKBUS_TOTAL_SIZE);
    if (!h) {
        CloseHandle(g_map);
        g_map = NULL;
        return TICKBUS_ERR_BUS_MISSING;
    }

    /* 構造が違う共有メモリには書かない。読み取り側がずれた値を正しい値として読んでしまうため。 */
    if (!tickbus_header_ok(h)) {
        UnmapViewOfFile((LPCVOID)h);
        CloseHandle(g_map);
        g_map = NULL;
        return TICKBUS_ERR_BUS_LAYOUT;
    }

    g_tickbus = h;
    return TICKBUS_ERR_NONE;
}

/* 座標リングの共有メモリを開く。作るのは読み取り側で、DLLは開くだけ。
 * なければ`g_coordbus`がNULLのままになり、座標は書かれない。
 * フックの中からWin32 APIは呼べないので開くのはTickHookAttachとTickHookSetStateのときだけ。
 * 注入した後に座標リングが作られたらTickHookSetState(RUNNING)をもう一度呼んで開かせる。 */
static unsigned int open_coordbus(void)
{
    volatile CoordBusHeader *h;

    if (g_coordbus)
        return TICKBUS_ERR_NONE;

    if (!g_coord_map) {
        g_coord_map = OpenFileMappingW(FILE_MAP_WRITE, FALSE, COORDBUS_NAME_W);
        if (!g_coord_map)
            return TICKBUS_ERR_BUS_MISSING;
    }

    h = (volatile CoordBusHeader *)MapViewOfFile(g_coord_map, FILE_MAP_WRITE, 0, 0,
                                                 COORDBUS_TOTAL_SIZE);
    if (!h) {
        CloseHandle(g_coord_map);
        g_coord_map = NULL;
        return TICKBUS_ERR_BUS_MISSING;
    }

    /* magic / version / record_size / capacity / slot_countのどれかが違えば書かない。
     * 座標は1938スロットの何番目かで種類と枠を表す。枠の数が違うリングに書くとエラーが出ないまま全部が別のスロットに入る。 */
    if (!coordbus_header_ok(h)) {
        UnmapViewOfFile((LPCVOID)h);
        CloseHandle(g_coord_map);
        g_coord_map = NULL;
        return TICKBUS_ERR_BUS_LAYOUT;
    }

    g_coordbus = h;
    return TICKBUS_ERR_NONE;
}

/* 座標リングの状態と、座標リングに書く値を集めるフックの状態をヘッダに書く。
 * 主リングのヘッダに足さないのは新旧のDLLと読み取り側を組み合わせても動くように大きさを変えないため。
 * `coord_state`が0のままなら、座標リングに対応していないDLLが動いている。 */
static void publish_coord_state(void)
{
    volatile CoordBusHeader *c = g_coordbus;
    if (!c)
        return;
    c->coord_state    = g_hook_state;
    c->last_error     = g_coord_error;
    c->game_pid       = (unsigned int)GetCurrentProcessId();
    c->coord_ticks    = g_coord_ticks;
    c->skipped_ticks  = g_coord_skipped;
    c->origin_hits    = g_origin_hits;
    c->origin_dropped = g_origin_dropped;
    c->origin_error   = g_origin_error;
    /* 記録している間に気づけるようにヘッダにも書く。保存した被弾窓ではCOORDBUS_FLAG_ENEMY_KIND_CLASHで分かる。 */
    c->enemy_kind_clash = g_enemy_kind_clash;
    c->blast_hits    = g_blast_hits;
    c->blast_dropped = g_blast_dropped;
    c->blast_error   = g_blast_error;
    c->laser_origin_hits    = g_laser_origin_hits;
    c->laser_origin_dropped = g_laser_origin_dropped;
    c->laser_origin_error   = g_laser_origin_error;
    c->ex_type_hits    = g_ex_type_hits;
    c->ex_type_dropped = g_ex_type_dropped;
    c->ex_type_error   = g_ex_type_error;
    /* 危険物リストの件数が枠の数（128）を超えた延べ数（サイド×tick）。0なら1度も超えていない。
     * 危険物リストは速度係数のフックで読むのでフックが入ったかは主リングのヘッダの`speed_error`で見る。 */
    c->hitlist_clamped = g_hitlist_clamped;
}

/* 主リングと座標リングのヘッダのうち、DLLが書く項目を更新する。フックの外からだけ呼ぶ。 */
static void publish_state(void)
{
    volatile TickBusHeader *h = g_tickbus;
    if (!h)
        return;
    h->hook_state = g_hook_state;
    h->last_error = g_last_error;
    h->game_pid   = (unsigned int)GetCurrentProcessId();
    h->hook_addr  = detour_is_installed(DETOUR_SITE_CAPTURE)
                  ? detour_site_addr(DETOUR_SITE_CAPTURE) : 0u;
    /* 入力のフックのアドレスと設置結果は実プレイで動くPOLLの分だけを書く。FEEDは実プレイで動かないので入らなくても支障がない。
     * どちらが動いたかはinput_ticks（FEED）とinput_poll_ticks（POLL）で分かる。 */
    h->input_hook_addr = detour_is_installed(DETOUR_SITE_INPUT_POLL)
                       ? detour_site_addr(DETOUR_SITE_INPUT_POLL) : 0u;
    h->input_ticks      = g_input_ticks;
    h->input_poll_ticks = g_input_poll_ticks;
    h->input_hits       = g_input_hits;
    h->input_error      = g_input_error;
    /* hit_ticksが0のままのとき、hit_hook_addrが0 = フックが入っていない、0以外 = まだ誰も被弾していない。 */
    h->hit_hook_addr = detour_is_installed(DETOUR_SITE_HIT)
                     ? detour_site_addr(DETOUR_SITE_HIT) : 0u;
    h->hit_error  = g_hit_error;
    h->hit_ticks  = g_hit_ticks;
    /* 対戦中は1tickに2ずつ増える。フックが入っているのに増えなければ対戦していない。 */
    h->speed_hook_addr = detour_is_installed(DETOUR_SITE_SPEED_RESET)
                       ? detour_site_addr(DETOUR_SITE_SPEED_RESET) : 0u;
    h->speed_error = g_speed_error;
    h->speed_ticks = g_speed_ticks;
    h->dropped    = 0u;   /* DLLは読む側を待たずに書くので、捨てるレコードはない */
    publish_coord_state();
}

/* --- エクスポート --------------------------------------------------------- */

__declspec(dllexport) DWORD WINAPI TickHookAttach(LPVOID param)
{
    unsigned int rc;
    unsigned int bus_rc;
    int force_armed = ((DWORD)(UINT_PTR)param == 1u);

    if (g_already) {
        /* DllMainの時点では先に動いていた花映塚が同じ名前のミューテックスを持っていた。
         * その花映塚が終わっていてもこちらのハンドルが開いている間はミューテックスが残る。
         * 一度閉じてから作り直し、それでも既にあるなら先の花映塚がまだ動いている。 */
        if (g_mutex)
            CloseHandle(g_mutex);
        g_mutex = CreateMutexW(NULL, FALSE, TICKBUS_MUTEX_NAME_W);
        if (g_mutex && GetLastError() != ERROR_ALREADY_EXISTS)
            g_already = 0;
    }
    if (g_already) {
        g_last_error = TICKBUS_ERR_ALREADY;
        return TICKBUS_ERR_ALREADY;
    }
    if (detour_is_installed(DETOUR_SITE_CAPTURE)) {
        g_last_error = TICKBUS_ERR_ALREADY;
        publish_state();
        return TICKBUS_ERR_ALREADY;
    }

    /* Tick Busがなくてもフックは入れ、ARMEDで動かす。 */
    bus_rc = open_tickbus();
    /* 座標リングも任意。開けなくてもフックは入れ、座標を書かないだけにする。 */
    g_coord_ticks   = 0u;
    g_coord_skipped = 0u;
    g_enemy_kind_clash = 0u;
    g_coord_error   = open_coordbus();

    /* 元のバイト列が想定と違うときと書き換える範囲を実行中のスレッドがいるときは失敗する。 */
    rc = detour_install(DETOUR_SITE_CAPTURE, (void *)tickhook_capture);
    if (rc != TICKBUS_ERR_NONE) {
        g_hook_state = TICKBUS_STATE_ERROR;
        g_last_error = rc;
        publish_state();
        return rc;
    }

    /* 入力のフックは任意。入らなくてもゲームの状態は記録できるので注入は成功とする。入ったかはTick Busのinput_hook_addr（0 = 入っていない）で分かる。
     * 入力を更新する関数が2つあるので両方に入れる。
     * 実プレイで動くのはPOLL。FEEDは引数でマスクを受け取る関数（リプレイ再生用と思われる）。 */
    g_input_ticks      = 0u;
    g_input_poll_ticks = 0u;
    g_input_hits       = 0u;
    (void)detour_install(DETOUR_SITE_INPUT_FEED, (void *)tickhook_input);
    g_input_error  = detour_install(DETOUR_SITE_INPUT_POLL, (void *)tickhook_input_poll);

    /* 被弾のフックも任意。入らなければhit_kindなどの被弾の項目が0のままになる。理由はhit_errorに書く。 */
    g_hit_ticks = 0u;
    g_hit_error = detour_install(DETOUR_SITE_HIT, (void *)tickhook_hit);

    /* 速度係数のフックも任意。入らなければ`pN_speed_mult`と`pN_hit_list_count`が0のままになる（0は有効を表すVALIDのビットも立っていない値）。
     * 理由はspeed_errorに書く。 */
    g_speed_ticks = 0u;
    /* 危険物リストの要素も速度係数のフックで読む。要素を読めるのはこの地点だけなので専用のフックはない。
     * フックが入らなければ座標レコードの`hitlist_*`は全部0で`COORDBUS_FLAG_HITLIST`も立たない。 */
    tickhook_reset_hitlist();
    g_hitlist_armed = 0u;
    g_speed_error = detour_install(DETOUR_SITE_SPEED_RESET,
                                   (void *)tickhook_speed_reset);
    if (g_speed_error == TICKBUS_ERR_NONE)
        g_hitlist_armed = 1u;

    /* 弾の由来のフック（4つ）も任意。入らなければ弾の`state`に由来が入らないだけになる。
     * 4つは「全部入れる」か「1つも入れない」のどちらかにする。
     * ALLOC_FAILがないままBULLETだけが入ると弾の枠が埋まるたびにプールの先頭にいる別の弾へ誤った由来を書く。エラーは出ないので気づけない。
     * 全部入ったときだけ`g_origin_armed`を1にし、レコードのCOORDBUS_FLAG_BULLET_ORIGINで読み取り側に伝える。 */
    tickhook_reset_bullet_origin();
    g_origin_armed = 0u;
    g_origin_error = install_bullet_origin();
    if (g_origin_error == TICKBUS_ERR_NONE)
        g_origin_armed = 1u;

    /* 撃破の爆風のフックも任意。入らなければ座標レコードの`blast_*`が全部0のままになる。
     * 値だけでは「爆風が0個だったtick」と「フックが入っていないtick」を区別できないのでレコードのCOORDBUS_FLAG_ENEMY_BLASTで伝える。 */
    tickhook_reset_enemy_blast();
    g_blast_armed = 0u;
    g_blast_error = detour_install(DETOUR_SITE_ENEMY_BLAST,
                                   (void *)tickhook_enemy_blast);
    if (g_blast_error == TICKBUS_ERR_NONE)
        g_blast_armed = 1u;

    /* レーザーの由来のフックも任意。入らなければレーザーの`state`に由来が入らないだけになる。
     * 空き枠がないときはこの地点を通らないので弾のALLOC_FAILに当たるフックは要らない。 */
    tickhook_reset_laser_origin();
    g_laser_origin_armed = 0u;
    g_laser_origin_error = detour_install(DETOUR_SITE_LASER_BORN,
                                          (void *)tickhook_laser_born);
    if (g_laser_origin_error == TICKBUS_ERR_NONE)
        g_laser_origin_armed = 1u;

    /* Exの種類番号のフックも任意。入らなければ`ex_variant`の上位16bitが0のままになる。 */
    tickhook_reset_ex_type();
    g_ex_type_armed = 0u;
    g_ex_type_error = detour_install(DETOUR_SITE_EX_BORN, (void *)tickhook_ex_born);
    if (g_ex_type_error == TICKBUS_ERR_NONE)
        g_ex_type_armed = 1u;

    if (g_tickbus) {
        g_tickbus->writer_tid = 0u;   /* 次にフックを実行したスレッドを書き手として記録し直す */
        g_tickbus->armed_ticks = 0u;
    }
    g_last_error = (bus_rc == TICKBUS_ERR_NONE) ? TICKBUS_ERR_NONE : bus_rc;

    /* フックの関数は毎tick g_hook_stateを見る。準備が全部終わってから変える。 */
    g_hook_state = (g_tickbus && !force_armed)
                 ? TICKBUS_STATE_RUNNING : TICKBUS_STATE_ARMED;
    publish_state();
    return TICKBUS_ERR_NONE;
}

__declspec(dllexport) DWORD WINAPI TickHookDetach(LPVOID param)
{
    unsigned int rc;
    unsigned int in_rc;
    (void)param;

    if (!detour_is_installed(DETOUR_SITE_CAPTURE)) {
        g_last_error = TICKBUS_ERR_NOT_ATTACHED;
        publish_state();
        return TICKBUS_ERR_NOT_ATTACHED;
    }

    /* 先にフックの関数がレコードを書かないようにしてからバイト列を戻す。
     * 逆の順にすると戻した直後にまだトランポリンの中にいるスレッドが1レコード書くことがある。 */
    g_hook_state = TICKBUS_STATE_DETACHED;
    tickbus_barrier();

    /* 走査中の書き換えが残っていれば戻す。失敗してもフックを外す処理は続ける。
     * 残っても元の処理に進むだけで、ゲームを閉じれば消える。戻せたかは --fast-stateで見られる。 */
    (void)fast_scan(TICKBUS_FAST_RESTORE);

    /* ゲームへの書き込みを先に止めるため入力のフックから外す。
     * 失敗してもCAPTUREは必ず外そうとする。書き換えた7バイトを残すほうが危険なため。 */
    in_rc = detour_is_installed(DETOUR_SITE_INPUT_POLL)
          ? detour_remove(DETOUR_SITE_INPUT_POLL) : TICKBUS_ERR_NONE;
    if (detour_is_installed(DETOUR_SITE_INPUT_FEED)) {
        unsigned int feed_rc = detour_remove(DETOUR_SITE_INPUT_FEED);
        if (in_rc == TICKBUS_ERR_NONE)
            in_rc = feed_rc;
    }
    /* g_no_drawを決め直すのは入力のフックなので外したらここで0にする。Presentの呼び出しを戻せなかった場合も画面が更新される。 */
    g_no_draw = 0u;
    /* 被弾のフックはゲームに何も書き込まないが外し損ねるとゲームがトランポリンを通り続けるので同じように外す。以下のフックも同じ。 */
    if (detour_is_installed(DETOUR_SITE_HIT)) {
        unsigned int hit_rc = detour_remove(DETOUR_SITE_HIT);
        if (in_rc == TICKBUS_ERR_NONE)
            in_rc = hit_rc;
    }
    /* 先にarmedを0にしてから外す。外している途中のレコードにCOORDBUS_FLAG_HITLISTを立てないため。以下のフックのarmedも同じ。 */
    g_hitlist_armed = 0u;
    if (detour_is_installed(DETOUR_SITE_SPEED_RESET)) {
        unsigned int sp_rc = detour_remove(DETOUR_SITE_SPEED_RESET);
        if (in_rc == TICKBUS_ERR_NONE)
            in_rc = sp_rc;
    }
    g_origin_armed = 0u;
    {
        unsigned int or_rc = remove_bullet_origin();
        if (in_rc == TICKBUS_ERR_NONE)
            in_rc = or_rc;
    }
    g_blast_armed = 0u;
    if (detour_is_installed(DETOUR_SITE_ENEMY_BLAST)) {
        unsigned int bl_rc = detour_remove(DETOUR_SITE_ENEMY_BLAST);
        if (in_rc == TICKBUS_ERR_NONE)
            in_rc = bl_rc;
    }
    g_laser_origin_armed = 0u;
    if (detour_is_installed(DETOUR_SITE_LASER_BORN)) {
        unsigned int lo_rc = detour_remove(DETOUR_SITE_LASER_BORN);
        if (in_rc == TICKBUS_ERR_NONE)
            in_rc = lo_rc;
    }
    g_ex_type_armed = 0u;
    if (detour_is_installed(DETOUR_SITE_EX_BORN)) {
        unsigned int ex_rc = detour_remove(DETOUR_SITE_EX_BORN);
        if (in_rc == TICKBUS_ERR_NONE)
            in_rc = ex_rc;
    }

    rc = detour_remove(DETOUR_SITE_CAPTURE);
    if (rc == TICKBUS_ERR_NONE)
        rc = in_rc;                   /* ほかのフックを1つでも戻せなかったらエラーを返す */
    if (rc != TICKBUS_ERR_NONE) {
        g_hook_state = TICKBUS_STATE_ERROR;
        g_last_error = rc;
        publish_state();
        return rc;
    }
    g_last_error = TICKBUS_ERR_NONE;
    publish_state();
    return TICKBUS_ERR_NONE;
}

__declspec(dllexport) DWORD WINAPI TickHookStatus(LPVOID param)
{
    (void)param;
    publish_state();
    return TICKBUS_STATUS_PACK(g_hook_state, g_last_error,
                               g_tickbus ? 1u : 0u, g_tick_count);
}

__declspec(dllexport) DWORD WINAPI TickHookSetState(LPVOID param)
{
    DWORD want = (DWORD)(UINT_PTR)param;

    if (!detour_is_installed(DETOUR_SITE_CAPTURE)) {
        g_last_error = TICKBUS_ERR_NOT_ATTACHED;
        return TICKBUS_ERR_NOT_ATTACHED;
    }
    if (want == TICKBUS_STATE_ARMED) {
        g_hook_state = TICKBUS_STATE_ARMED;
        publish_state();
        return TICKBUS_ERR_NONE;
    }
    if (want == TICKBUS_STATE_RUNNING) {
        unsigned int bus_rc = open_tickbus();
        if (bus_rc != TICKBUS_ERR_NONE) {
            g_last_error = bus_rc;
            return bus_rc;            /* Tick Busを開けないのでRUNNINGにできない */
        }
        /* 座標リングは任意なので開けなくてもRUNNINGにする。 */
        g_coord_error = open_coordbus();
        g_tickbus->writer_tid = 0u;
        g_last_error = TICKBUS_ERR_NONE;
        g_hook_state = TICKBUS_STATE_RUNNING;
        publish_state();
        return TICKBUS_ERR_NONE;
    }
    return TICKBUS_ERR_NOT_ATTACHED;
}

/* 走査の間だけ、フレームの待ち・画面の表示・効果音・BGMを引き受ける。param・戻り値の意味はtickbus.hのTICKBUS_FAST_*。フックが入っていなくても使える。
 * ゲームの外から書き換えるとその命令を実行中のスレッドを止められない。そのためこのDLLの中で行う。
 * 戻すのは呼び出し側の役目。走査が異常終了したときに残らないようにTickHookDetachでも戻す。 */
__declspec(dllexport) DWORD WINAPI TickHookFastScan(LPVOID param)
{
    return (DWORD)fast_scan((unsigned int)(DWORD)(UINT_PTR)param);
}

/* --- DllMain -------------------------------------------------------------- */

BOOL WINAPI DllMain(HINSTANCE inst, DWORD reason, LPVOID reserved)
{
    (void)reserved;

    if (reason == DLL_PROCESS_ATTACH) {
        /* スレッドができるたびにDllMainが呼ばれるのを止める。ゲームの負荷になるうえ、ローダーロックの中なので呼ばれても何もしないほうがよい。 */
        DisableThreadLibraryCalls(inst);

        g_hook_state = TICKBUS_STATE_IDLE;
        g_last_error = TICKBUS_ERR_NONE;

        /* 二重の注入を調べるミューテックスを作るだけにする。ローダーロックの中なので共有メモリを開くこととフックの設置はしない。 */
        g_mutex = CreateMutexW(NULL, FALSE, TICKBUS_MUTEX_NAME_W);
        if (g_mutex && GetLastError() == ERROR_ALREADY_EXISTS)
            g_already = 1;
    }
    /* DLL_PROCESS_DETACHでは何もしない。
     * ここでフックを外すかトランポリンを解放すると実行中のスレッドがトランポリンの中にいたときにゲームが異常終了する。 */
    return TRUE;
}
