/* ---------------------------------------------------------------------------
 * TH09 tick hook - フックの設置と取り外し
 *
 * ゲームのコードを途中の5〜10バイトだけ書き換え、DLLの関数を呼ぶコード（スタブ）に飛ばす。
 * DLLをつなぐときと外すときに、リモートスレッドから呼ばれる。フックの中では動かないのでWin32 APIとSleepを使ってよい。
 * フックの中で使えないものはcapture.cの先頭にある。
 * 書き換えるアドレス・長さ・元のバイト列・渡すレジスタは、下のk_sitesで決める。
 *
 * === どのフックにも共通の形 ===
 *
 * ゲーム側: E9 <スタブへのrel32>を書き、残りを90（NOP）で埋める。
 *
 * スタブ（VirtualAllocのPAGE_EXECUTE_READWRITEで確保し、解放しない）:
 *   60                pushad
 *   9C                pushfd
 *   FC                cld                 ; gccが作るrep系の命令のために向きを決める
 *   50〜57            push <レジスタ>     ; 渡す引数の数だけ並べる
 *   E8 <rel32>        call <DLLの関数>    ; cdecl
 *   83 C4 <4 * 引数>  add esp,4 * 引数    ; 引数がなければ入れない
 *   9D                popfd
 *   61                popad
 *   <元のバイト列>
 *   E9 <rel32>        jmp <書き換えた範囲の次の命令>
 *
 * 元のバイト列は別の場所にそのままコピーして実行する。そのためcall・jmp・jccのような相対アドレスの命令を含めてはいけない。
 * 飛び先がずれて、関係のない場所を実行する。
 * 書き換える範囲は命令の切れ目で終わらせる。途中で切ると戻り先が命令の途中になってゲームが落ちる。
 * 書き換える範囲の途中に飛んでくる分岐もあってはいけない。
 * 下のどの元のバイト列にも相対アドレスの命令はない。
 * 途中に飛んでくる分岐がないことは、CAPTUREとINPUT_FEED以外を調べてある（この2つは未確認）。
 *
 * === DETOUR_SITE_CAPTURE: 0x0042C700（毎tickの記録）===
 *
 *   0042C700: E9 <rel32> 90 90                    （7バイト）
 *   引数: なし。tickhook_captureを呼ぶ
 *   元のバイト列: 55 8B EC 51 89 4D FC
 *   戻り先: 0x0042C707
 *
 * === DETOUR_SITE_INPUT_FEED: 0x0042AD3F（リプレイ再生の入力）===
 *
 *   0042AD3F: E9 <rel32>                          （5バイト）
 *   引数: ecx = InputManager。tickhook_inputを呼ぶ
 *   元のバイト列: 33 F6 66 8B 31
 *   戻り先: 0x0042AD44
 *
 * InputManager::feed 0x0042ACE0（ecx = this / edx = 新しい入力）は、入力を引数で受け取る。
 * 呼び出し元は0x004310CC / 0x004310DB / 0x004310E9の3か所で、通常のゲームのループからは呼ばれない。リプレイの再生用と思われる（推定）。
 * 実プレイではここを通らず、下のINPUT_POLLを通る。
 * どちらも設置し、どちらを通ったかはinput_ticksとinput_poll_ticksで分かる。
 *
 * 0x0042ACFBが+0x00（今の入力）を引数で上書きし、0x0042AD3Fがそれを読んで、押した瞬間のビット +0x06 = (今 ^ 前) & 今 を作る。
 * 入力を足せるのは上書きの後で読む前の0x0042AD3Fだけ。
 * ここで+0x00にORすれば直後の`mov si,[ecx]`が足した後の値を読む。押した瞬間・前の入力・リピートはゲームが計算する。
 *
 * 3か所の呼び出し元がindex = 0, 1, 2を順に渡すのでこのフックは1tickに3回動く。
 * [2]（0x004ACF34）だけに入力を足す判断は、tickhook_inputがecxを見て行う。
 *
 * === DETOUR_SITE_INPUT_POLL: 0x0042BE0B（実プレイの入力）===
 *
 *   0042BE0B: E9 <rel32>                          （5バイト）
 *   引数: edi = InputManager。tickhook_input_pollを呼ぶ
 *   元のバイト列: 33 C0 66 8B 07
 *   戻り先: 0x0042BE10
 *
 * InputManager::poll 0x0042B850（ecx = index）はDirectInput（0x0042B88Fの`call *0x48E228`）を読んで、同じ構造体を更新する。
 *
 *   0042B865  imul $0x8e,%edi,%edi / add $0x4ace18,%edi   ; ediがthisになる
 *   0042BE0B  xor %eax,%eax / mov (%edi),%ax              ; 今の入力を読む。ここで入力を足す
 *   0042BE21  mov %ax,0x8(%edi)                           ; 離した瞬間
 *   0042BE25  mov %dx,0x6(%edi)                           ; 押した瞬間（メニューが読む）
 *
 * 呼び出し元は0x0042E9C0だけで、ecx = 0でcall / ecx = 1でcall / ecx = 2でjmpと続くのでこのフックも1tickに3回動く。
 *
 * === DETOUR_SITE_HIT: 0x0041E8DA（被弾）===
 *
 *   0041E8DA: E9 <rel32>                          （5バイト）
 *   引数: eax = 当たった要素。tickhook_hitを呼ぶ
 *   元のバイト列: 8B 40 2C 85 C0
 *   戻り先: 0x0041E8DF
 *
 * 被弾を判定する0x0041E8B0の中にある。0x0041E8B0の呼び出し元はPlayer::on_tickの0x0041EADBだけ。
 *
 *   41e8cb  lea    0x36c(%esi),%ecx   ; esi = 被弾する側のzPlayer
 *   41e8d1  call   0x0041da70         ; eax = 当たった要素。当たっていなければ0
 *   41e8d8  je     0x41e8f7
 *   41e8da  mov    0x2c(%eax),%eax    ; ここから5バイトを書き換える
 *   41e8dd  test   %eax,%eax
 *   41e8df  je     0x41e8ea           ; 74 09（相対アドレスの分岐）
 *
 * 長さを5から変えてはいけない。7にすると`74 09`もコピーされ、弾以外に被弾したときにスタブの中の0xCCで埋めた所に飛んでゲームが落ちる。
 * 0x0041E8DFのjeが読むフラグは、スタブの最後で実行し直す`test %eax,%eax`が作る。
 *
 * === DETOUR_SITE_SPEED_RESET: 0x0041BA80（メディスンの速度係数と危険物リストの件数）===
 *
 *   0041BA80: E9 <rel32> 90                       （6バイト）
 *   引数: esi = zPlayer。tickhook_speed_resetを呼ぶ
 *   元のバイト列: 55 8B EC 83 EC 0C
 *   戻り先: 0x0041BA86
 *
 * Player::on_tick（0x0041E900。esi = zPlayer）の末尾で呼ばれる関数の先頭にある。
 *
 *   41eadb  e8 d0 fd ff ff  call 0x41e8b0            ; 被弾の判定（HITのフックはこの中）
 *   41eae0  e8 9b cf ff ff  call 0x41ba80
 *   41eae5  8b 4e 0c        mov  0xc(%esi),%ecx
 *   41eaf9  c7 86 70 1b ..  movl $0x0,0x1b70(%esi)   ; 危険物リストの件数を0に戻す
 *
 * 呼び出す側の0x0041EAE0は書き換えられない。
 *   1. 相対アドレスのcall（E8 rel32）なのでコピーすると関係のない場所を呼ぶ
 *   2. 前に広げることもできない。`41eaca: jne 0x41eae0`と`41ead9: jne 0x41eae0`が飛んでくる
 * 呼ばれる側の先頭でも、読みたい値はまだ残っている。
 * +0x1CE4を1.0に戻すのは0x0041BAE9 / 0x0041BAEF、件数を0に戻すのは0x0041EAF9で、どちらもこの後に動く。
 *
 *   41ba80  55           push %ebp
 *   41ba81  8b ec        mov  %esp,%ebp
 *   41ba83  83 ec 0c     sub  $0xc,%esp      ; ここまでの6バイトを書き換える
 *   41ba86  6a 00        push $0x0
 *
 * 長さを6から変えてはいけない。5にすると`83 ec 0c`の途中で切れる。
 * この関数はthisを受け取らず、呼び出し元のesiをそのままzPlayerとして使う（0x0041BA9Cの`lea 0x30364(%esi),%ecx`など）。
 * 1tickに1Pと2Pで2回動く。どちらのサイドかはtickhook_speed_resetが[0x004A7D94]と[0x004A7DCC]の値と比べて決める。
 *
 * === DETOUR_SITE_BULLET_LO / _HI: 0x00413164 / 0x00413234（弾の出どころ）===
 *
 *   00413164: E9 <rel32>                          （5バイト。0x00413234も同じ）
 *   引数: eax = 確保したzBullet / esi = 撃つ設定 / ebp = 弾を作る関数のフレーム
 *   元のバイト列: 8B F8 8B 45 FC（どちらも同じ）
 *   戻り先: 0x00413169 / 0x00413239
 *
 * 弾を作る関数は、低プール用の0x004130F0と高プール用の0x004131C0の2つある。違うのは`push $0x0`と`push $0x1`の1命令だけ。
 * どちらも、スロットを確保する0x00412960を呼んだ直後にフックを置く。
 *
 *   4130f0  55 8b ec        push %ebp / mov %esp,%ebp
 *   4130f8  8b 75 08        mov 0x8(%ebp),%esi          ; 撃つ設定（引数）
 *   41310c  89 4d fc        mov %ecx,-0x4(%ebp)         ; BulletManager
 *   41315f  e8 ..           call 0x412960
 *   413164  8b f8           mov %eax,%edi               ; ここから5バイトを書き換える
 *   413166  8b 45 fc        mov -0x4(%ebp),%eax
 *   4131b5  8b e5 5d        mov %ebp,%esp / pop %ebp    ; ebpが呼び出し元の値に戻るのはここ
 *
 * フックの時点のebpは弾を作る関数のフレームなので次の2つを読める。
 *   [ebp+4] = 戻りアドレス。18か所ある呼び出し元のどれかが分かる
 *   [ebp-4] = BulletManager。どちらのサイドの弾かが分かる
 *
 * 書き換える範囲の途中（0x00413165〜68 / 0x00413235〜38）に飛んでくる分岐はない。
 *
 * === DETOUR_SITE_ALLOC_FAIL_LO / _HI: 0x00412A33 / 0x00412B43（弾のスロットが空いていないとき）===
 *
 *   00412A33: E9 <rel32>                          （5バイト。0x00412B43も同じ）
 *   引数: なし。フラグを立てるだけ
 *   元のバイト列: 8B C3 5B 8B E5（どちらも同じ）
 *   戻り先: 0x00412A38 / 0x00412B48
 *
 * このフックがないと弾の出どころを別の弾に間違えて記録する。落ちないので気づけない。
 *
 * 0x00412960は、空きがないときに失敗を表す値を返さない。
 * 調べ始める位置[BulletManager+0x25E1B0]は0x004123E0が配列の先頭に置いたまま変わらない（書き込むのは0x004123E0と0x004124A3だけ）。
 * 低プールはスロット0から175個、高プールはスロット176から360個を調べる。
 * 終端（state == 6のスロット175 / 536）で先頭に戻り、次のreturnに来る。
 *
 *   412a33  8b c3 5b 8b e5  mov %ebx,%eax / pop %ebx / mov %ebp,%esp   ; 低プール。スロット0を返す
 *   412b43  8b c3 5b 8b e5  同じ                                       ; 高プール。スロット176を返す
 *
 * 返すのはプールの先頭にある、使用中の弾になる。
 * 呼び出す側は失敗を表す値（0x0041316Eの`+0xD1EFC` / 0x0041323Eの`+0x24C360`）と比べるが、この値が返ることはない。
 * 新しい弾の値を書くのは0x00412B6Cからの共通の処理で、この2つのreturnはそこを通らない。そのため返ったスロットの弾は前のまま残る。
 * スロットの番号は正しい範囲に入っているので番号を調べても見つけられない。弾がプールの上限まで増えることは実際にある。
 *
 * そこで、ここでフラグを立て、この後に必ず動くBULLET_LO / _HIがフラグを見て、何も記録せずにフラグを下ろす。
 * 0x00412960を呼ぶのは0x0041315Fと0x0041322Fの2か所だけなのでフラグが次の弾まで残ることはない。
 * ゲームのメインスレッドだけが動かすのでフラグは1個で足りる。
 *
 * 書き換える範囲（0x00412A33〜37 / 0x00412B43〜47）に飛んでくる分岐はない。ここには前の命令から続けて来るだけ。
 *
 * === DETOUR_SITE_ENEMY_BLAST: 0x0041D110（撃破の爆風）===
 *
 *   0041D110: E9 <rel32> 90                       （6バイト）
 *   引数: esi = 倒されたzEnemy / edi = 爆風の中心の座標。tickhook_enemy_blastを呼ぶ
 *   元のバイト列: 55 8B EC 8B 45 1C
 *   戻り先: 0x0041D116
 *
 * 呼び出す側の0x004104AFは書き換えられない。
 *   1. 相対アドレスのcall（E8 5C CC 00 00）なのでコピーすると関係のない場所を呼ぶ
 *   2. callの次の0x004104B4にも置けない。幽霊が爆風を出さないときに`0x004103E4 jmp 0x4104b4`が飛んでくるので爆風が出なかった撃破まで記録してしまう
 * 呼ばれる側の先頭なら爆風が作られたときだけ動く。`call 0x41d110`はexe全体で0x004104AFの1か所だけ。
 *
 *   41d110  55           push %ebp
 *   41d111  8b ec        mov  %esp,%ebp
 *   41d113  8b 45 1c     mov  0x1c(%ebp),%eax   ; ここまでの6バイトを書き換える
 *
 * 長さを6から変えてはいけない。5にすると`8b 45 1c`の途中で切れる。
 *
 * この関数は`__stdcall f(pos, r0, dr, dmg, life, wait)`で、thisを受け取らない（`0x0041D13E ret $0x18`）。
 * 渡すのは呼び出し元0x004102B0が使っているレジスタ。esiとediは呼ばれた側が元に戻す決まりなので先頭ではまだ呼び出し元の値が入っている。
 *   esi = 倒されたzEnemy。`0x004102BE mov %ecx,%esi`の後は書き換わらない（`0x004104B4 mov 0x3380(%esi),%ecx`も同じesiを使う）
 *   edi = 爆風の中心。`0x0041039B lea 0x2dd4(%esi),%edi`で入り、`0x004104AE push %edi`で渡される
 *
 * === DETOUR_SITE_LASER_BORN: 0x00413366（レーザーを作った敵）===
 *
 *   00413366: E9 <rel32> 90 90 90 90 90           （10バイト）
 *   引数: esi = 新しいレーザー / edi = 撃つ設定。tickhook_laser_bornを呼ぶ
 *   元のバイト列: C7 86 84 05 00 00 01 00 00 00
 *   戻り先: 0x00413370
 *
 * レーザーを作る関数は0x00413290だけで、呼び出し元も0x0040A58Fだけ。
 *
 *   413366  c7 86 84 05 00 00 01 00 00 00  movl $0x1,0x584(%esi)   ; スロットを使用中にする
 *
 * この1命令で10バイトある。フックの時点では次のレジスタを読める。
 *   esi = 新しく確保したレーザー
 *   edi = 撃つ設定 = 敵 + 0x30C4（呼び出し元の`0x0040A41F lea 0x30c4(%edi),%esi` → `0x0040A579 push %esi`）
 * 空きがなければ`0x004132DC ret`で戻り、ここを通らない。弾のように空きがなかったことを調べるフックは要らない。
 *
 * === DETOUR_SITE_EX_BORN: 0x00415309（Exの種類番号）===
 *
 *   00415309: E9 <rel32>                          （5バイト）
 *   引数: esi = 新しいExのスロット / ebp = Exを作る関数のフレーム。tickhook_ex_bornを呼ぶ
 *   元のバイト列: 6A 00 8D 4E 10
 *   戻り先: 0x0041530E
 *
 * Exを作る関数0x004151F0の中で、空きスロットに値を書いた後、種類ごとの初期化を呼ぶ前にある。
 *
 *   4151f0  55           push %ebp
 *   4151f1  8b ec        mov  %esp,%ebp
 *   4151fd  89 4d fc     mov  %ecx,-0x4(%ebp)      ; this = zExAttackManager
 *   415306  89 4e 48     mov  %ecx,0x48(%esi)
 *   415309  6a 00        push $0x0                 ; 0x401500（zTimerの初期化）の引数。ここから5バイトを書き換える
 *   41530b  8d 4e 10     lea  0x10(%esi),%ecx
 *   41530e  e8 ...       call 0x401500
 *   415315  ff 97 ...    call *0x4a0f78(%edi)      ; 種類ごとの初期化
 *
 * フックの時点では次の値を読める。
 *   esi     = 新しいExのスロット
 *   [ebp+8] = 種類番号（関数の1つ目の引数。関数の中で書き換わらない）
 *   [ebp-4] = zExAttackManager
 * 空きがないときと上限に達したときは手前のret（0x00415267 / 0x004152AA）で戻り、ここを通らない。
 * 元の`push $0x0`はpopadの後に実行されるのでスタックはずれない。
 * ------------------------------------------------------------------------- */

#include <windows.h>
#include <tlhelp32.h>

#include "detour.h"

/* フックする場所の一覧。expectの先頭からlenバイトがゲームの元のバイト列。
 * push_opsは引数として渡すレジスタのpush命令。並べた順にpushし、0で終わる。
 * 最初にpushしたものがC側の最後の引数になる。引数がなければすべて0にする。 */
typedef struct DetourSite {
    unsigned int  addr;        /* パッチするアドレス */
    unsigned int  len;         /* 書き換える長さ（DETOUR_MAX_PATCH_LEN以下） */
    /* 0x50 = eax / 0x51 = ecx / 0x55 = ebp / 0x56 = esi / 0x57 = edi */
    unsigned char push_ops[DETOUR_MAX_PUSH_OPS];
    unsigned char expect[DETOUR_MAX_PATCH_LEN];
} DetourSite;

/* 元のバイト列が違えば設置しない。別のツールが先に書き換えたか、ゲームのバージョンが違う。 */
static const DetourSite k_sites[DETOUR_SITE_COUNT] = {
    /* CAPTURE: push ebp / mov ebp,esp / push ecx / mov [ebp-4],ecx */
    { 0x0042C700u, 7u, { 0x00, 0x00, 0x00 },
      { 0x55, 0x8B, 0xEC, 0x51, 0x89, 0x4D, 0xFC, 0x00 } },
    /* INPUT_FEED: xor esi,esi / mov si,[ecx]。渡すのはecx = InputManager。 */
    { 0x0042AD3Fu, 5u, { 0x51, 0x00, 0x00 },
      { 0x33, 0xF6, 0x66, 0x8B, 0x31, 0x00, 0x00, 0x00 } },
    /* INPUT_POLL: xor eax,eax / mov ax,[edi]。渡すのはedi = InputManager。 */
    { 0x0042BE0Bu, 5u, { 0x57, 0x00, 0x00 },
      { 0x33, 0xC0, 0x66, 0x8B, 0x07, 0x00, 0x00, 0x00 } },
    /* HIT: mov eax,[eax+0x2C] / test eax,eax。渡すのはeax = 当たった要素。
     * lenは5から変えない。次の0x0041E8DFは相対アドレスの分岐（74 09）で、コピーすると弾以外の被弾でゲームが落ちる。 */
    { 0x0041E8DAu, 5u, { 0x50, 0x00, 0x00 },
      { 0x8B, 0x40, 0x2C, 0x85, 0xC0, 0x00, 0x00, 0x00 } },
    /* SPEED_RESET: push ebp / mov ebp,esp / sub esp,0xC。渡すのはesi = zPlayer。
     * lenは6から変えない。5にすると83 EC 0Cの途中で切れ、戻り先の0x0041BA85が命令の途中になってゲームが落ちる。 */
    { 0x0041BA80u, 6u, { 0x56, 0x00, 0x00 },
      { 0x55, 0x8B, 0xEC, 0x83, 0xEC, 0x0C, 0x00, 0x00 } },
    /* BULLET_LO（低プール）: mov edi,eax / mov eax,[ebp-4]。
     * ebp、esi、eaxの順にpushし、C側では(eax, esi, ebp)で受け取る。 */
    { 0x00413164u, 5u, { 0x55, 0x56, 0x50 },
      { 0x8B, 0xF8, 0x8B, 0x45, 0xFC, 0x00, 0x00, 0x00 } },
    /* BULLET_HI（高プール）: 低プールと同じバイト列。 */
    { 0x00413234u, 5u, { 0x55, 0x56, 0x50 },
      { 0x8B, 0xF8, 0x8B, 0x45, 0xFC, 0x00, 0x00, 0x00 } },
    /* ALLOC_FAIL_LO（低プール）: mov eax,ebx / pop ebx / mov esp,ebp。スロットが空いていないときのreturn。 */
    { 0x00412A33u, 5u, { 0x00, 0x00, 0x00 },
      { 0x8B, 0xC3, 0x5B, 0x8B, 0xE5, 0x00, 0x00, 0x00 } },
    /* ALLOC_FAIL_HI（高プール）: 低プールと同じバイト列。 */
    { 0x00412B43u, 5u, { 0x00, 0x00, 0x00 },
      { 0x8B, 0xC3, 0x5B, 0x8B, 0xE5, 0x00, 0x00, 0x00 } },
    /* ENEMY_BLAST: push ebp / mov ebp,esp / mov eax,[ebp+0x1C]。
     * edi、esiの順にpushし、C側では(esi, edi) = (倒されたzEnemy, 爆風の中心)で受け取る。
     * lenは6から変えない。5にすると8B 45 1Cの途中で切れ、戻り先の0x0041D115が命令の途中になってゲームが落ちる。 */
    { 0x0041D110u, 6u, { 0x57, 0x56, 0x00 },
      { 0x55, 0x8B, 0xEC, 0x8B, 0x45, 0x1C, 0x00, 0x00, 0x00, 0x00 } },
    /* LASER_BORN: movl $0x1,0x584(%esi)。
     * edi、esiの順にpushし、C側では(esi, edi) = (新しいレーザー, 撃つ設定)で受け取る。
     * lenは10から変えない。1命令で10バイトある。 */
    { 0x00413366u, 10u, { 0x57, 0x56, 0x00 },
      { 0xC7, 0x86, 0x84, 0x05, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00 } },
    /* EX_BORN: push $0x0 / lea ecx,[esi+0x10]。
     * ebp、esiの順にpushし、C側では(esi, ebp) = (新しいExのスロット, Exを作る関数のフレーム)で受け取る。
     * lenは5から変えない。次の0x0041530Eは相対アドレスのcallなのでコピーできない。 */
    { 0x00415309u, 5u, { 0x55, 0x56, 0x00 },
      { 0x6A, 0x00, 0x8D, 0x4E, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00 } },
};

static void        *g_trampoline[DETOUR_SITE_COUNT];   /* 解放しない */
static int          g_installed[DETOUR_SITE_COUNT];
static unsigned char g_orig[DETOUR_SITE_COUNT][DETOUR_MAX_PATCH_LEN];  /* 元に戻すときに書くバイト列。設置するときにメモリから読む */
static unsigned char g_patch[DETOUR_SITE_COUNT][DETOUR_MAX_PATCH_LEN]; /* 書き換えた後のバイト列 */

/* --- 共通の関数 ---------------------------------------------------------- */

static void put32(unsigned char *p, unsigned int v)
{
    p[0] = (unsigned char)(v & 0xFFu);
    p[1] = (unsigned char)((v >> 8) & 0xFFu);
    p[2] = (unsigned char)((v >> 16) & 0xFFu);
    p[3] = (unsigned char)((v >> 24) & 0xFFu);
}

/* E8 / E9命令の相対アドレスを求める。飛び先から、次の命令のアドレスを引いた値。 */
static unsigned int rel32(unsigned int target, unsigned int next_ip)
{
    return (unsigned int)(target - next_ip);
}

/* addrからlenバイトを読めるかを調べる。読めれば1、読めなければ0。
 * DLLを間違って別のプロセスに入れたときに、読もうとして落ちるのを防ぐ。 */
static int addr_readable(unsigned int addr, unsigned int len)
{
    MEMORY_BASIC_INFORMATION mbi;
    unsigned int end;
    const DWORD readable = PAGE_EXECUTE_READ | PAGE_EXECUTE_READWRITE
                         | PAGE_EXECUTE_WRITECOPY | PAGE_READONLY
                         | PAGE_READWRITE | PAGE_WRITECOPY | PAGE_EXECUTE;

    if (VirtualQuery((LPCVOID)(UINT_PTR)addr, &mbi, sizeof(mbi)) != sizeof(mbi))
        return 0;
    if (mbi.State != MEM_COMMIT)
        return 0;
    if ((mbi.Protect & readable) == 0)
        return 0;
    if (mbi.Protect & PAGE_GUARD)
        return 0;
    end = (unsigned int)(UINT_PTR)mbi.BaseAddress + (unsigned int)mbi.RegionSize;
    return (addr + len) <= end;
}

/* --- 全スレッドを止めてから書き換える ------------------------
 *
 *   1. スレッドの一覧を取って、ハンドルを開く
 *   2. 自分以外のスレッドをすべて止める
 *   3. 書き換える範囲[addr, addr+len)を実行中のスレッドがないかを調べる。あれば再開して、少し待ってからやり直す
 *   4. 書き込めるようにして書き換え、命令キャッシュを消して、保護属性を元に戻す
 *   5. 成功しても失敗しても、止めたスレッドをすべて再開する
 *
 * 1を2より先に行う。止めたスレッドがヒープのロックを持っているとその後にToolhelpを呼んだときにデッドロックすることがある。
 */
static unsigned int patch_bytes_safely(unsigned int addr, const unsigned char *data,
                                       unsigned int len)
{
    const DWORD my_tid = GetCurrentThreadId();
    const DWORD my_pid = GetCurrentProcessId();
    unsigned int last_rc = TICKBUS_ERR_EIP_IN_RANGE;
    int attempt;

    for (attempt = 0; attempt < DETOUR_SUSPEND_RETRIES; attempt++) {
        HANDLE handles[DETOUR_MAX_THREADS];
        int count = 0;
        int suspended = 0;
        int blocked = 0;
        int overflow = 0;
        int i;
        HANDLE snap;
        THREADENTRY32 te;
        unsigned int rc = TICKBUS_ERR_EIP_IN_RANGE;

        if (attempt > 0)
            Sleep(DETOUR_RETRY_WAIT_MS);

        /* 1. スレッドの一覧を取る */
        snap = CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0);
        if (snap == INVALID_HANDLE_VALUE)
            return TICKBUS_ERR_SNAPSHOT;
        te.dwSize = sizeof(te);
        if (Thread32First(snap, &te)) {
            do {
                HANDLE h;
                if (te.th32OwnerProcessID != my_pid)
                    continue;
                if (te.th32ThreadID == my_tid)
                    continue;               /* 自スレッドはサスペンドしない */
                if (count >= DETOUR_MAX_THREADS) {
                    overflow = 1;
                    break;
                }
                h = OpenThread(THREAD_SUSPEND_RESUME | THREAD_GET_CONTEXT
                               | THREAD_QUERY_INFORMATION, FALSE, te.th32ThreadID);
                if (h)
                    handles[count++] = h;
            } while (Thread32Next(snap, &te));
        }
        CloseHandle(snap);

        if (overflow) {
            for (i = 0; i < count; i++)
                CloseHandle(handles[i]);
            return TICKBUS_ERR_TOO_MANY_THREADS;
        }
        if (count == 0)
            return TICKBUS_ERR_NO_THREADS;

        /* 2. 止める */
        for (i = 0; i < count; i++) {
            if (SuspendThread(handles[i]) != (DWORD)-1) {
                suspended++;
            } else {
                /* 止められなかった（終了した直後など）。再開してはいけないのでハンドルを閉じる。
                 * この後はhandles[i]がNULLのものを飛ばす。 */
                CloseHandle(handles[i]);
                handles[i] = NULL;
            }
        }

        if (suspended == 0)
            return TICKBUS_ERR_NO_THREADS;   /* ハンドルは上のループですべて閉じてある */

        /* 3. 実行中の位置（EIP）を調べる。
         * 同じプロセスの中なのでGetThreadContextでよい。Wow64GetThreadContextは64bitのプロセスから調べるときに使う。 */
        for (i = 0; i < count; i++) {
            CONTEXT ctx;
            if (!handles[i])
                continue;
            ctx.ContextFlags = CONTEXT_CONTROL;
            /* 位置を取れないスレッドは範囲の中にいるとみなし、書き換えずにやり直す */
            if (!GetThreadContext(handles[i], &ctx) || (ctx.Eip >= addr && ctx.Eip < addr + len))
                blocked = 1;
        }

        /* 4. 書き換える */
        if (!blocked) {
            DWORD old = 0, tmp = 0;
            if (!VirtualProtect((LPVOID)(UINT_PTR)addr, len, PAGE_EXECUTE_READWRITE, &old)) {
                rc = TICKBUS_ERR_PROTECT;
            } else {
                volatile unsigned char *dst = (volatile unsigned char *)(UINT_PTR)addr;
                unsigned int k;
                for (k = 0; k < len; k++)   /* volatileなのでmemcpyは使わない */
                    dst[k] = data[k];
                FlushInstructionCache(GetCurrentProcess(), (LPCVOID)(UINT_PTR)addr, len);
                VirtualProtect((LPVOID)(UINT_PTR)addr, len, old, &tmp);
                rc = TICKBUS_ERR_NONE;
            }
        }

        /* 5. 成功しても失敗しても再開する */
        for (i = 0; i < count; i++) {
            if (!handles[i])
                continue;
            ResumeThread(handles[i]);
            CloseHandle(handles[i]);
        }

        if (!blocked)
            return rc;
        last_rc = TICKBUS_ERR_EIP_IN_RANGE;
    }
    return last_rc;
}

/* --- 設置と取り外し ------------------------------------------------------ */

unsigned int detour_install(unsigned int site, void *fn)
{
    const DetourSite *s;
    unsigned char *t;
    unsigned int tramp = 0;
    unsigned int n = 0;
    unsigned int i;
    unsigned int nargs = 0;
    unsigned int rc;

    if (site >= DETOUR_SITE_COUNT)
        return TICKBUS_ERR_BAD_SITE;
    s = &k_sites[site];

    if (g_installed[site])
        return TICKBUS_ERR_ALREADY;
    if (!fn)
        return TICKBUS_ERR_ALLOC;

    /* 元のバイト列を調べる。読めるかを先に調べる。 */
    if (!addr_readable(s->addr, s->len))
        return TICKBUS_ERR_UNREADABLE;
    for (i = 0; i < s->len; i++)
        g_orig[site][i] = ((const volatile unsigned char *)(UINT_PTR)s->addr)[i];
    for (i = 0; i < s->len; i++) {
        if (g_orig[site][i] != s->expect[i])
            return TICKBUS_ERR_SIGNATURE;   /* 別のツールが書き換えたか、ゲームのバージョンが違う */
    }

    /* スタブを作る場所。解放しない。 */
    g_trampoline[site] = VirtualAlloc(NULL, DETOUR_TRAMPOLINE_SIZE, MEM_COMMIT | MEM_RESERVE,
                                      PAGE_EXECUTE_READWRITE);
    if (!g_trampoline[site])
        return TICKBUS_ERR_ALLOC;
    /* 32bitのプロセスなのでアドレスは32bitに収まる。 */
    tramp = (unsigned int)(UINT_PTR)g_trampoline[site];

    t = (unsigned char *)g_trampoline[site];
    for (i = 0; i < DETOUR_TRAMPOLINE_SIZE; i++)
        t[i] = 0xCC;                        /* 間違って飛び込んだときにint3で止める */

    /* 引数の数を数える。0で終わるのでpush_opsの途中に0は置けない。 */
    while (nargs < DETOUR_MAX_PUSH_OPS && s->push_ops[nargs])
        nargs++;

    t[n++] = 0x60;                          /* pushad */
    t[n++] = 0x9C;                          /* pushfd */
    t[n++] = 0xFC;                          /* cld    */
    for (i = 0; i < nargs; i++)             /* 並べた順にpushする */
        t[n++] = s->push_ops[i];
    t[n++] = 0xE8;                          /* call rel32 */
    put32(&t[n], rel32((unsigned int)(UINT_PTR)fn, tramp + n + 4));
    n += 4;
    if (nargs) {
        t[n++] = 0x83;                      /* add esp,4*n。引数の分だけスタックを戻す */
        t[n++] = 0xC4;
        t[n++] = (unsigned char)(4u * nargs);
    }
    t[n++] = 0x9D;                          /* popfd  */
    t[n++] = 0x61;                          /* popad  */
    for (i = 0; i < s->len; i++)            /* 元のバイト列 */
        t[n++] = g_orig[site][i];
    t[n++] = 0xE9;                          /* jmp rel32 → addr + len */
    put32(&t[n], rel32(s->addr + s->len, tramp + n + 4));
    n += 4;

    FlushInstructionCache(GetCurrentProcess(), g_trampoline[site], DETOUR_TRAMPOLINE_SIZE);

    /* ゲーム側に書くバイト列。E9 <スタブへのrel32>の後を90で埋める。 */
    g_patch[site][0] = 0xE9;
    put32(&g_patch[site][1], rel32(tramp, s->addr + 5));
    for (i = 5; i < s->len; i++)
        g_patch[site][i] = 0x90;

    rc = patch_bytes_safely(s->addr, g_patch[site], s->len);
    if (rc != TICKBUS_ERR_NONE)
        return rc;                          /* スタブは解放しない */

    g_installed[site] = 1;
    return TICKBUS_ERR_NONE;
}

unsigned int detour_remove(unsigned int site)
{
    const DetourSite *s;
    unsigned int i;
    unsigned int rc;

    if (site >= DETOUR_SITE_COUNT)
        return TICKBUS_ERR_BAD_SITE;
    s = &k_sites[site];

    if (!g_installed[site])
        return TICKBUS_ERR_NOT_ATTACHED;

    /* 今あるのが自分の書いたバイト列か調べてから戻す。
     * 別のツールが後から書き換えていたら戻すとそのツールを壊すので何もしない。 */
    if (!addr_readable(s->addr, s->len))
        return TICKBUS_ERR_UNREADABLE;
    for (i = 0; i < s->len; i++) {
        if (((const volatile unsigned char *)(UINT_PTR)s->addr)[i] != g_patch[site][i])
            return TICKBUS_ERR_FOREIGN_PATCH;
    }

    rc = patch_bytes_safely(s->addr, g_orig[site], s->len);
    if (rc != TICKBUS_ERR_NONE)
        return rc;

    g_installed[site] = 0;
    /* スタブを解放せず、FreeLibraryも呼ばない。まだスタブの中を実行しているスレッドがあると落ちる。 */
    return TICKBUS_ERR_NONE;
}

int detour_is_installed(unsigned int site)
{
    if (site >= DETOUR_SITE_COUNT)
        return 0;
    return g_installed[site];
}

unsigned int detour_site_addr(unsigned int site)
{
    if (site >= DETOUR_SITE_COUNT)
        return 0u;
    return k_sites[site].addr;
}

/* --- 走査中の書き換え（detour.hのFAST_*） -------------------------------- */

/* 書き換える前の呼び先と、飛ばすときに進む先。下のasmが名前で参照するのでstaticにしない。 */
volatile unsigned int g_wait_target;
volatile unsigned int g_present_target;
volatile unsigned int g_wait_resume    = FAST_WAIT_RESUME;
volatile unsigned int g_present_resume = FAST_PRESENT_RESUME;

/* ゲームが計算に使うFPUの設定（単精度）。
 * どのツールも待った後に必ずこの値へ戻す。待ちを飛ばすときも同じにしないと計算の結果が変わり、リプレイがずれることがある。 */
const unsigned short g_fpu_word = 0x007Fu;

/* 速さの上限。1フレームの長さをQueryPerformanceCounterの単位で持つ。0 = 上限なし。 */
static volatile unsigned int g_pace_step;

/* 試合が進んでいない間の上限（fps）。面の読み込みは別のスレッドが行い、かかる時間はゲームを速く回しても変わらない。
 * 上限なしでは1面の読み込みを待つ間に約15,000tick空回りし、それも記録される。 */
#define FAST_IDLE_FPS 3000u
static volatile unsigned int g_idle_step;

/* 上限の速さを超えないように、前のフレームから1フレーム分の時間がたつまで待つ。
 * 遅れたときは取り戻さない。取り戻すと、重い場面の後に上限より速く進んでしまう。 */
__attribute__((used)) static void fast_pace(void)
{
    static LONGLONG next;
    LARGE_INTEGER now;
    unsigned int step = g_pace_step;

    if (g_battle_idle && step < g_idle_step)
        step = g_idle_step;

    if (step == 0u)
        return;
    QueryPerformanceCounter(&now);
    /* 遅れたときと、上限が速い値に変わったときは今から数え直す。 */
    if (next < now.QuadPart - (LONGLONG)step || next > now.QuadPart + (LONGLONG)step)
        next = now.QuadPart;
    while (now.QuadPart < next) {
        SwitchToThread();
        QueryPerformanceCounter(&now);
    }
    next += (LONGLONG)step;
}

static void set_pace(unsigned int fps)
{
    LARGE_INTEGER freq;

    QueryPerformanceFrequency(&freq);
    g_pace_step = fps ? freq.LowPart / fps : 0u;
    g_idle_step = freq.LowPart / FAST_IDLE_FPS;
}

/* 飛ばすなら戻り先を捨ててresumeに進む。飛ばさないなら元の呼び先に進む。
 * スタックを呼ばれたときのまま渡すので、元の関数は直接呼ばれたときと同じように動く（HiganRToolの関数は戻り先を捨てる）。 */
__attribute__((naked)) static void wait_stub(void)
{
    __asm__ volatile("cmpl $0, _g_no_wait\n\t"
                     "je 1f\n\t"
                     "call _fast_pace\n\t"
                     "fldcw _g_fpu_word\n\t"
                     "addl $4, %esp\n\t"
                     "jmp *_g_wait_resume\n"
                     "1:\n\t"
                     "jmp *_g_wait_target\n\t");
}

__attribute__((naked)) static void present_stub(void)
{
    __asm__ volatile("cmpl $0, _g_no_draw\n\t"
                     "je 1f\n\t"
                     "addl $4, %esp\n\t"
                     "jmp *_g_present_resume\n"
                     "1:\n\t"
                     "jmp *_g_present_target\n\t");
}

/* 素のゲームで書き換えた5バイト（`mov 0x4b3108,%eax`）の代わり。戻った先でゲームが続きを実行する。 */
__attribute__((naked)) static void present_stock(void)
{
    __asm__ volatile("movl 0x4b3108, %eax\n\t"
                     "ret\n\t");
}

/* 引き受けられる形。codeは先頭からの7バイトで、呼び先（rel32）の4バイトは比べない。 */
typedef struct {
    unsigned char code[FAST_CALL_LEN + 2u];
    void (*stock)(void);                  /* `E8`でない形のとき、元の命令の代わりをする関数 */
} FastShape;

typedef struct {
    unsigned int addr;
    void (*stub)(void);
    volatile unsigned int *target;        /* 元の呼び先を入れる変数 */
    FastShape shapes[2];
    unsigned char saved[FAST_CALL_LEN];   /* 書き換える前のバイト列 */
} FastCall;

static FastCall g_fast_wait = {
    FAST_WAIT_ADDR, wait_stub, &g_wait_target,
    { { { 0xE8u, 0, 0, 0, 0, 0xDCu, 0x56u }, NULL },              /* 素のゲーム・HiganRTool */
      { { 0xE8u, 0, 0, 0, 0, 0xEBu, 0x42u }, NULL } },            /* vpatch・Adonis */
    { 0 }
};
static FastCall g_fast_present = {
    FAST_PRESENT_ADDR, present_stub, &g_present_target,
    { { { 0xA1u, 0x08u, 0x31u, 0x4Bu, 0x00u, 0x8Bu, 0x08u }, present_stock },   /* 素のゲーム */
      { { 0xE8u, 0, 0, 0, 0, 0xEBu, 0x3Au }, NULL } },            /* vpatch・Adonis */
    { 0 }
};

/* `E8 rel32`の呼び先。`E8`でなければ0。 */
static unsigned int fast_call_target(const FastCall *c)
{
    const volatile unsigned char *p = (const volatile unsigned char *)(UINT_PTR)c->addr;

    if (!addr_readable(c->addr, FAST_CALL_LEN + 2u) || p[0] != 0xE8u)
        return 0u;
    return c->addr + FAST_CALL_LEN
         + ((unsigned int)p[1] | (unsigned int)p[2] << 8
            | (unsigned int)p[3] << 16 | (unsigned int)p[4] << 24);
}

static int fast_call_is_ours(const FastCall *c)
{
    return fast_call_target(c) == (unsigned int)(UINT_PTR)c->stub;
}

/* 飛ばさないときに進む先を返す。知らない形なら0。 */
static unsigned int fast_call_original(const FastCall *c)
{
    const volatile unsigned char *p = (const volatile unsigned char *)(UINT_PTR)c->addr;
    unsigned int n, k;

    if (!addr_readable(c->addr, FAST_CALL_LEN + 2u))
        return 0u;
    for (n = 0; n < sizeof(c->shapes) / sizeof(c->shapes[0]); n++) {
        const FastShape *s = &c->shapes[n];
        for (k = 0; k < sizeof(s->code); k++) {
            if (!s->stock && k >= 1u && k < FAST_CALL_LEN)
                continue;
            if (p[k] != s->code[k])
                break;
        }
        if (k == sizeof(s->code))
            return s->stock ? (unsigned int)(UINT_PTR)s->stock : fast_call_target(c);
    }
    return 0u;
}

/* on = 1なら呼び先をスタブにし、0なら書き換える前のバイト列に戻す。もうその状態なら何もしない。
 * 知らない形なら何も書かない。別のツールが書き換えている。 */
static unsigned int fast_call_redirect(FastCall *c, int on)
{
    unsigned char call[FAST_CALL_LEN];
    unsigned int original, k;

    if (on == fast_call_is_ours(c))
        return TICKBUS_ERR_NONE;
    if (!on)
        return patch_bytes_safely(c->addr, c->saved, FAST_CALL_LEN);
    original = fast_call_original(c);
    if (original == 0u)
        return TICKBUS_ERR_SIGNATURE;
    for (k = 0; k < FAST_CALL_LEN; k++)
        c->saved[k] = ((const volatile unsigned char *)(UINT_PTR)c->addr)[k];
    *c->target = original;                /* 命令を書き換える前に入れる。スタブがこの値を使う */
    call[0] = 0xE8u;
    put32(&call[1], rel32((unsigned int)(UINT_PTR)c->stub, c->addr + FAST_CALL_LEN));
    return patch_bytes_safely(c->addr, call, FAST_CALL_LEN);
}

/* 音の設定を読む命令（`A0 imm32`）が、srcを読む形かどうか。 */
static int fast_reads(unsigned int addr, unsigned int src)
{
    const volatile unsigned char *p = (const volatile unsigned char *)(UINT_PTR)addr;
    unsigned char want[FAST_READ_LEN];
    unsigned int i;

    if (!addr_readable(addr, FAST_READ_LEN))
        return 0;
    want[0] = 0xA0u;
    put32(&want[1], src);
    for (i = 0; i < FAST_READ_LEN; i++)
        if (p[i] != want[i])
            return 0;
    return 1;
}

/* 音の設定を読む場所を、設定（mode）とこのDLLの変数（ours）の間で切り替える。on = 1ならoursにし、0なら元に戻す。
 * 今の命令がどちらの形でもなければ何もしない。テストから偽の命令を渡せるように、アドレスは引数で受け取る。 */
static unsigned int fast_read_redirect(unsigned int addr, unsigned int mode, volatile unsigned char *ours, int on)
{
    unsigned int mine = (unsigned int)(UINT_PTR)ours;
    unsigned char code[FAST_READ_LEN];

    if (fast_reads(addr, on ? mine : mode))
        return TICKBUS_ERR_NONE;
    if (!fast_reads(addr, on ? mode : mine))
        return TICKBUS_ERR_SIGNATURE;
    code[0] = 0xA0u;
    put32(&code[1], on ? mine : mode);
    return patch_bytes_safely(addr, code, FAST_READ_LEN);
}

static unsigned int fast_state(void)
{
    return (fast_call_is_ours(&g_fast_wait) ? TICKBUS_FAST_WAIT : 0u)
         | (fast_call_is_ours(&g_fast_present) ? TICKBUS_FAST_PRESENT : 0u)
         | (fast_reads(FAST_SE_ADDR, (unsigned int)(UINT_PTR)&g_se_mode) ? TICKBUS_FAST_SE : 0u)
         | (fast_reads(FAST_BGM_ADDR, (unsigned int)(UINT_PTR)&g_bgm_mode) ? TICKBUS_FAST_BGM : 0u);
}

unsigned int fast_scan(unsigned int param)
{
    unsigned int op = TICKBUS_FAST_OP(param);
    unsigned int rc = TICKBUS_ERR_NONE;

    if (op == TICKBUS_FAST_APPLY) {
        /* 待ちを引き受けられなければ全速にならないので、ほかの場所も書き換えない。
         * 表示と音は引き受けられなくても遅くなるか音が鳴るだけなので、失敗しても続ける。結果は状態で分かる。 */
        set_pace(TICKBUS_FAST_FPS(param));
        rc = fast_call_redirect(&g_fast_wait, 1);
        if (rc == TICKBUS_ERR_NONE) {
            (void)fast_call_redirect(&g_fast_present, 1);
            capture_update_sound_modes(); /* 読む場所を変える前に、今の設定を入れておく */
            (void)fast_read_redirect(FAST_SE_ADDR, FAST_SE_MODE, &g_se_mode, 1);
            (void)fast_read_redirect(FAST_BGM_ADDR, FAST_BGM_MODE, &g_bgm_mode, 1);
        }
    } else if (op == TICKBUS_FAST_RESTORE) {
        capture_drop_command();
        (void)fast_read_redirect(FAST_BGM_ADDR, FAST_BGM_MODE, &g_bgm_mode, 0);
        (void)fast_read_redirect(FAST_SE_ADDR, FAST_SE_MODE, &g_se_mode, 0);
        (void)fast_call_redirect(&g_fast_present, 0);
        (void)fast_call_redirect(&g_fast_wait, 0);
        if (fast_state() != 0u)
            rc = TICKBUS_ERR_PROTECT;
    } else if (op != TICKBUS_FAST_QUERY) {
        rc = TICKBUS_ERR_BAD_SITE;
    }
    return TICKBUS_FAST_PACK(rc, fast_state());
}
