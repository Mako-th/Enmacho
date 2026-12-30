using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Data.Sqlite;
using TH09.Generated;
using TH09.Record.Generated;

// Tick Busの共有メモリ（Windowsの名前付きセクション）を使うのでWindows専用と宣言する
[assembly: SupportedOSPlatform("windows")]

namespace TH09.Record;

/// <summary><c>th09_record</c>コマンド。引数で選んだ機能を1つ動かす。</summary>
/// <remarks>
/// 本体DBの読み書きを検査や診断から動かすためのコマンド。ゲームには触らない。
/// 本物の本体DBに書くのは<c>--build-layer1</c>だけ。ほかの書き込む機能は検査用に作ったDBや設定に使う。
/// 例外で終わったときの終了コードは2。それ以外の終了コードは機能ごとに違う（<see cref="Usage"/>）。
/// </remarks>
public static class Program
{
    private const string Usage = """
        TH09記録。基準と同じ形で出力します。

          th09_record --paths [--no-probe]
              いまアプリのデータをどこへ置くつもりかと、そこへ書けるかを出力します。
              書けない場所に居たら、はっきり言って終了コード2で止まります（別の場所へは逃げません）。
              --no-probe を付けると、実際に書いてみる確認だけを飛ばします。

          th09_record --schema-shape --out <shape.tsv>
              C# 側のスキーマの原本だけから空のDBを組み、その形（表・列・型・NOT NULL・
              既定値・主キー・並び）を出力します。基準側の定義元から組んだ形と突き合わせる用です。

          th09_record --schema-check --main <tracker.sqlite3>
              その実DBが「定義元から作れる形か」を見ます。
              差は向きで意味が違う: 実DBにあって定義元に無い＝致命的 /
              定義元にあって実DBに無い＝表ごとなら次に開けば作られる（移行待ち）。列だけ無いのは致命的。

          th09_record --spec-check --main <tracker.sqlite3>
              その実DBの全列が突き合わせの分類表に載っているかを見ます（載っていない列は
              黙って比較から漏れます）。

          th09_record --dump --main <tracker.sqlite3> --out <csharp.txt> [--limit N]
              分類表に従って、行を正規化して出力します。基準側の --dump と同じ形式です。
              --limit は動作確認用で、合否の判定には使えません。

          th09_record --make-synthetic --out <synthetic.sqlite3>
              実データに1件も無い処理フローを通すための合成DBを作ります（一時フォルダで使ってください）。

          th09_record --make-synthetic-ticks --out <synthetic_ticks.txt>
              合成の「生tick」を1本のファイルに書きます。両側がこれを読んで同じ列を流します
              （C# 側が原本です。基準側は数え直さず、このファイルを読みます）。

          th09_record --replay --out-dir <dir> [--corpus <corpus.txt>] [--ticks <ticks.txt>]
              書く側の突き合わせ。<dir> にscratch DBを作り、生tickを状態機械へ流して
              Layer 1を書き、その行を分類表の形で出力します。実DBには1バイトも書きません。
              --corpus  Layer 0のどのマッチを流すかを書いた表（基準側が作ります）。
              --ticks   --make-synthetic-ticks が書いた合成の生tick。
              どちらも与えれば1つのscratch DBへ続けて流します（Layer 0 → 合成の順）。
              出すもの（<dir> の中）: scratch.sqlite3 / rows.txt / runs.txt / tombstones.txt
              名前は基準側と同じなので、
              両側で別のフォルダを渡してください。

          th09_record --live-source --name <共有メモリ名> --script <台本.tsv> --out <live.txt>
              tickを読み続ける機能（LiveTickSource）を台本どおりに動かして、
              出てきたSnapshotと申告（取りこぼし・千切れ・再同期）を出力します。
              共有メモリは開くだけです（読み取り専用。作らず、書きません）。
              ゲームには一切触りません（起動も終了も入力の送信も、探しに行くこともしません）。
              本物のTick Busの名前は受け付けません ——合成のリングを指してください。
              台本は基準側が書き、両側が同じものを読みます。

          th09_record --hit-window-collect --coord-name <共有メモリ名> --script <台本.tsv>
                      --db <新しいlayer0.sqlite3> --out <hitwin.txt>
              被弾窓を集めて書く機能（HitWindowCollector）を台本どおりに動かします。
              座標リングは開くだけです（読み取り専用。作らず、書きません）。
              ゲームには一切触りません（起動も終了も入力の送信も、探しに行くこともしません）。
              本物の座標リング／Tick Busの名前は受け付けません ——合成のリングを指してください。
              --db は「まだ無いファイル」を渡してください（書き手のロック①。本物のLayer 0は開けません）。
              台本は基準側が書き、両側が同じものを読みます。

          th09_record --capture-loop --script <台本.tsv> --out <capture.txt>
                      [--name <共有メモリ名>] [--coord-name <共有メモリ名>]
                      [--db <新しいtracker.sqlite3>] [--layer0 <新しいlayer0.sqlite3>]
              マッチを1つ捕捉するループ（CaptureLoop）を台本どおりに動かします。
              出すもの: 状態の語と閉じ方の表 / 走行1回ぶんの結果と健康値 / そのあとのDBの姿。
              共有メモリは開くだけです（読み取り専用。作らず、書きません）。
              ゲームには一切触りません（起動も終了も入力の送信も、探しに行くこともしません）。
              本物のTick Bus ／座標リングの名前は受け付けません ——合成のリングを指してください。
              --db と --layer0 は「まだ無いファイル」を渡してください（本体DBと本物のLayer 0を
              行き先にできないため）。@runの無い台本なら、そのどれも要りません（純関数だけを出力します）。
              台本は基準側が書き、両側が同じものを読みます。

          th09_record --count-paths --layer0 <th09_ticks.db> [--out <counts.tsv>]
              合成（--make-synthetic-ticks）が「実データに1件も無い処理フロー」だと言うための
              数え上げ。Layer 0を1度なめて、合成5件ぶんの条件に当たるtickを数えます。
              数えられるのは20件のうち5件だけ（1語で決まる条件だけ）。
              数えていないものを「0件だった」と書かないでください。

          th09_record --dump-replay-watch [--root <フォルダ>] [--cwd <フォルダ>] [--virtual-store-root <フォルダ>]
              監視先フォルダと自分の名前を出力します。DBは開きません。

          th09_record --scan-ledger --db <tracker.sqlite3> --script <台本.tsv>
                      --writer-lock <名前> --scan-lock <名前>
              走査の作業履歴（replay_scan_jobs / replay_scan_items）を書く機能を動かします。
              検査用の機能。本物のロックの名前は受け付けません（動いている監視・走査・
              watcherを実際に止めてしまうため）。ゲームには一切触りません。
              終了コード: 0 = 書けた / 1 = 引数が変 / 3 = 先に居る書き手が居て開けなかった。

          th09_record --session-delete --db <tracker.sqlite3> --script <台本.tsv>
                （マッチの削除の台本。本物のDBは開かずに拒否します）
          th09_record --session-restore --db <tracker.sqlite3> --layer0 <ticks.db|-> --session <id>[,<id>...] [--dry-run] [--no-tombstone]
                （開発者向け。消したマッチを削除の記録（tombstone）＋ Layer 0の生tickから戻します。
                GUIには配線しません。本物の本体DB・Layer 0のフォルダは開かずに拒否します。終了コード3。
                --dry-run は読み取り専用で計画だけ出力します。--no-tombstoneは削除の記録の無い孤児も生tickだけから戻します）
          th09_record --history-plan --db <tracker.sqlite3> --keep-aborted <N> --keep-completed <M>
                （履歴の整理の計画と保護の分類を出力します。読むだけなので本物も指せます）
          th09_record --history-prune --db <tracker.sqlite3> --layer0 <ticks.db|-> --keep-aborted <N> --keep-completed <M>
                （計画どおりに消します。本物の本体DB・Layer 0のフォルダは開かずに拒否します。終了コード3）
          th09_record --session-writer --db <tracker.sqlite3> --writer-lock <名前>
              監視が本体DBへ書く機能を、合成DBと検査用の別名ロックで動かす機能。
              本物の書き手ロック名は受け付けません。走査中の印は取りません。
              終了コード: 0 = 開けた / 1 = 引数が変 / 3 = 先に書き手が居る。

          th09_record --schema-version --db <tracker.sqlite3> [--fake-steps N] [--fail-at K]
                      [--unlocked --writer-lock <名前> [--wait-ms M]]
              本体DBの形の番号（PRAGMA user_version）を整える機能を、合成DBだけで動かします。
              既定では書き手のロックは取りません。本物の本体DBのフォルダは開かずに拒否します。
              --fake-steps はN個の偽の手順（fake_step_k表を作るだけ）で進む番号を作り、--fail-at はその番号の手順を失敗させます。
              --unlocked はロックを持たない口（登録・削除など）の動きで、別名のロックを取って進めます（本物の名前は拒否）。
              --wait-ms はそのロックを待つ上限です。
              終了コード: 0 = 流れた / 1 = 引数が変 / 3 = 本物を指していた / 4 = 新しい番号のDBや手順の失敗で断った。

          th09_record --replay-register --db <tracker.sqlite3> --script <台本.tsv>
              リプレイ登録の書き込み機能（ReplayRegistrar）を台本どおりに動かします。
              書くのはreplays / replay_paths / session_replaysの3表だけ（sessionsは読むだけ）。
              ロックを1本も取りません（設計判断です。原本のwatcherも取りません）。
              走査中の合図は「読む」だけで立てません。本物のロックの名前は受け付けません。
              本物の本体DBのフォルダは開かずに拒否します（合成のDBを渡してください）。
              ゲームには一切触りません。
              終了コード: 0 = 流れた / 1 = 引数か台本が変 / 3 = 本物を指していた。

          th09_record --replay-maintenance --db <tracker.sqlite3> --script <台本.tsv>
              リプレイの所有（ReplayOwn / ReplayOwnership.MarkOwn）と、記録から外す
              （ReplayMaintenance.Describe / Delete）を台本どおりに動かします。ファイルは消しません。
              本物の本体DB / Layer 0のフォルダは1行も流す前に拒否します（合成のDBを渡してください）。
              ゲームには一切触りません。
              終了コード: 0 = 流れた / 1 = 引数か台本が変 / 3 = 本物を指していた。

          th09_record --replay-stages --db <tracker.sqlite3> [--script <台本.tsv>]
          th09_record --replay-stages --json <台本.tsv>
              面の数え方（ReplayStages）と突き合わせ（VerifySession）を動かす機能。
              --db だけならreplaysを全件なめて、1本ごとにraw / p1 / 空面ありかを出力します。
              台本を渡すと、その行だけを流します（@case = decoded_jsonを直に食わせる /
              @verify = 合成DBのマッチと突き合わせます。@verifyには --db が要ります）。
              本体DBは必ず読み取り専用で開きます（1バイトも書きません）。ゲームには一切触りません。

          th09_record --dump-settings <ini>
              設定画面が扱う鍵を型付きで読んで、値と倒れ方（既定へ倒した・丸めた）を出力します。
              ウィンドウもDBも開かず、ゲームには一切触りません。
              本物の設定のiniのフォルダは受け付けません（合成の設定を渡してください）。
              終了コード: 0 = 読んだ / 3 = 本物を指していた。

          th09_record --write-settings <ini> <鍵>=<値> …
              検査用の書き込み機能。型付きで差し替えて、扱う鍵だけを書き戻します
              （他の鍵と並び順は1つも失いません。読めないJSONなら書かずに拒否します）。
              遊び方のガードはhit_window_scopes.net=false のように1語ずつ。
              stats_hidden_itemsは | 区切り（空の文字なら0件）。
              ui_langはauto / ja / enの3語だけ（それ以外は引数が変として拒否します）。
              上下限で丸めた値で書き戻します（丸めた事実はnote行に出ます）。
              本物の設定のiniのフォルダは受け付けません。
              終了コード: 0 = 書けた / 1 = 引数が変 / 3 = 本物を指していた / 4 = 書かずに拒否した。

          th09_record --ini-roundtrip <ini> […] | --ini-dump <ini>
              iniの形式の検査用。読んで書き直したものが元と同じバイト列になるか（複数可）／読める鍵を出します（読むだけ）。
              終了コード: 0 = 同じ・読んだ / 4 = 違う・読めない。

          th09_record --settings-read <ini> | --settings-root <フォルダ> | --settings-stale <フォルダ>
          th09_record --settings-gamedir <フォルダ> <ゲームのフォルダ> | --settings-race <フォルダ> <child|app> <回数> <開始のUnixミリ秒>
              設定の読み書きをiniへ切り替えた検査用。合成のフォルダだけを受け付けます（本物の記録・設定・exeのフォルダは断ります）。
              iniがあればiniだけを読み、無ければ既定で読みます。書くのは変えた鍵の行だけです。

          th09_record --ini-update <ini> [attempts=N] <[節]鍵=値 | rm:[節]鍵> …
              検査用の書き込み。行だけを書き換え、他の行・コメント・並びは変えません。
              ロックの中で読み直して書き、中身が変わらなければ書きません。本物のフォルダは断ります。
              終了コード: 0 = 終わった / 1 = 引数が変 / 3 = 本物を指していた / 4 = 書かずに断った。

          th09_record --settings-init <ini> | --settings-decode <ini> | --settings-layout
              iniの鍵の表・読みの検査用。1つめは全部の鍵が既定の値のiniを作り（既にあれば書かない）、2つめはiniを読んだ値を1行ずつ、3つめは鍵の表を出します。本物のフォルダは断ります。
              終了コード: 0 = 作った・読んだ / 1 = 引数が変 / 3 = 本物を指していた / 4 = 読めない・書かなかった。

          th09_record --settings-upgrade <ini> <dist|dev> [old:<鍵>=<値>|<値>…] [wait=<ミリ秒>]
              検査用。iniに無い鍵を説明文つきの行で足し、値が過去の既定のままの鍵を今の既定へ書き換えます（配布版の起動時の補完と同じ関数。開発者版のiniはこれで手で直します）。
              dist / devで既定のビルドを選び、old:でその鍵の過去の既定を差し替えます（本番の表の過去の既定はまだ空）。本物のフォルダは断ります。
              終了コード: 0 = 終わった（変えなかった場合を含む） / 1 = 引数が変 / 3 = 本物を指していた / 4 = 書かずに断った。

          th09_record --ini-hammer <ini> <タグ> <回数> <開始のUnixミリ秒>
          th09_record --ini-hold <ini> <delete|nodelete> <待つミリ秒>
              検査用。前者は別の鍵を1回ずつ書く（2プロセスの同時書き込み用）。後者はiniを読み手として開いたまま待ちます。

          th09_record --dump-self-bests --db <tracker.sqlite3> [--own-only 0|1] [--skip-scanned 0|1]
              自己ベスト（未走査リプレイの区間スコア / 最終スコアの概算 / 区間ベストの表）を出力します。
              読むだけなので本物の本体DBも指せます。ゲームには一切触りません。
              既定（どちらも1）だと実DBでは区間スコアが0行になります ——
              全部が走査済みだからです。中身を見たいときは --skip-scanned 0を付けてください。

          th09_record --dump-live-progress --db <tracker.sqlite3> [--own-only 0|1] [--sids 12,34]
              ベスト比較（対戦の最長ラウンド／進行中のプレイと自己ベストの突き合わせ）を出力します。
              読むだけなので本物の本体DBも指せます。ゲームには一切触りません。
              --sids を省くと「いちばん新しいマッチ1本」＝ 原本のsid=None。

          th09_record --dump-stream-panel --db <tracker.sqlite3> [--config <ini>]
                      [--own-only 0|1] [--sids 12,34]
              配信パネルの塊（SB・PB・Target・WRの4数と差分）を出力します。
              読むだけなので本物の本体DBも設定のiniも指せます。ゲームには一切触りません。
              --config を省くとTarget / WRは0件で読みます（母数のcount行に出ます）。
              --sids を省くと「いちばん新しいマッチ1本」＝ 原本のsid=None。

          th09_record --dump-story-records --db <tracker.sqlite3>
              Story / Extraのキャラ別記録を出力します。
              プレイごとの「ミス数 / 最高残機 / 到達面 / 最終スコア」と、（Mode×キャラ）へ畳んだもの。
              Layer 0はなめません ——ミス数・エクステンドは本体DBのevents表を数えるだけです。
              対CPUの16×16制覇表はここに無い（Layer 0を要るので対象外）。
              読むだけなので本物の本体DBも指せます。ゲームには一切触りません。

          th09_record --dump-mark-rounds-check --db <tracker.sqlite3>
              HiganRToolの印のラウンド（勝者・スコア・ライフ）と、同じリプレイを走査して捕ったroundsを突き合わせて数えます。
              走査の紐付き（link_method='replay-scan'）があるリプレイだけ。
              出力はTSV（count / field / diffの行）。0本のときはscanned_pairsが0と出ます（「一致」ではなく「測れていない」）。
              読むだけなので本物の本体DBも指せます。ゲームには一切触りません。

          th09_record --dump-round-ranges <th09_ticks.db> [--session N]
              Layer 0のvalid tickを `（面, ラウンド）` の区間へ切って吐く
              （Layer 1 = round_metricsを作る集計は --dump-round-metrics が受け持つ）。
              --session を省くとLayer 0に居る全マッチ。
              出力はTSV 1行1区間（session_id / stage_number / round_number / start / end）。
              読むだけ（Mode=ReadOnly）。本体DBは開きません。ゲームには一切触りません。

          th09_record --dump-round-metrics <th09_ticks.db> --db <tracker.sqlite3> [--session N]
              round_rangesが切った区間からround_metricsの列を作って出力します。
              --session を省くとLayer 0に居る全マッチ。
              出力はTSV 1行1ラウンド（session_id / round_record_id / 集計の列）。
              NULLは空文字列、0は "0"（未計算の6列は常に空欄）。
              読むだけ（Layer 0・本体DBともReadOnly）。round_metrics表へは書きません。
              ゲームには一切触りません。

          th09_record --build-layer1 [--db <tracker.sqlite3>] [--layer0 <th09_ticks.db>]
                      [--check] [--all] [--session N]
                      [--writer-lock <名前> --scan-lock <名前>]
              Layer 1（round_metrics）をLayer 0から作って本体DBへ書きます。
              本番の機能（基準側の集計の移植）。
              --db / --layer0 を省くと本物の場所（--pathsが出すもの）。行き先は必ず1行目に出します。
              既定は差分（無い行とanalysis_versionが違う行だけ）。--allで全部、
                --session Nでそのマッチだけ作り直します。孤児（roundsに無い行）は毎回消します。
              --check は1バイトも書かずに「作る/作り直す/消す」を数えるだけです（ロックも取りません）。
              書く走り方は走査と同じロック2本を取ります ——監視・走査と同時には走れません。
              --writer-lock / --scan-lock は検査用（別名。本物の名前は受け付けません。
                そのときは本物の本体DBのフォルダも指せません）。
              ゲームには一切触りません。Layer 0は読み取り専用で開きます。

          th09_record --selftest
              自己検査。合成 ＋ 否定テスト。DBもゲームも触りません。

          th09_record --rewind-selftest
              ロールバック式のネット対戦（HiganRTool）の巻き戻しを後勝ちで置き換える部品（RewindReplacer）の検査。
              合成のtickの列だけを使います。DBもゲームも触りません。
        """;

    public static int Main(string[] args)
    {
        // 既定のcp932では出力できない文字があるのでUTF-8にする
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch (IOException) { }

        var opt = ParseArgs(args);
        if (args.Length == 0 || opt.ContainsKey("help") || opt.ContainsKey("h"))
        {
            Console.WriteLine(Usage);
            return args.Length == 0 ? 1 : 0;
        }

        try
        {
            if (opt.ContainsKey("selftest")) return SelfTest.Run();
            if (opt.ContainsKey("rewind-selftest")) return RewindReplacerSelfTest.Run();
            if (opt.ContainsKey("paths")) return RunPaths(opt);
            if (opt.ContainsKey("schema-shape")) return RunSchemaShape(opt);
            if (opt.ContainsKey("schema-check")) return RunSchemaCheck(opt);
            if (opt.ContainsKey("spec-check")) return RunSpecCheck(opt);
            if (opt.ContainsKey("dump")) return RunDump(opt);
            if (opt.ContainsKey("make-synthetic-ticks")) return RunMakeSyntheticTicks(opt);
            if (opt.ContainsKey("make-synthetic")) return RunMakeSynthetic(opt);
            if (opt.ContainsKey("replay")) return RunReplay(opt);
            if (opt.ContainsKey("live-source")) return RunLiveSource(opt);
            if (opt.ContainsKey("hit-window-collect")) return RunHitWindowCollect(opt);
            if (opt.ContainsKey("capture-loop")) return RunCaptureLoop(opt);
            if (opt.ContainsKey("count-paths")) return RunCountPaths(opt);
            if (opt.ContainsKey("session-writer")) return RunSessionWriter(opt);
            if (opt.ContainsKey("schema-version")) return RunSchemaVersion(opt);
            if (opt.ContainsKey("scan-ledger")) return RunScanLedger(opt);
            if (opt.ContainsKey("session-delete")) return RunSessionDelete(opt);
            if (opt.ContainsKey("session-restore")) return RunSessionRestore(opt);
            if (opt.ContainsKey("history-plan")) return RunHistoryPlan(opt, prune: false);
            if (opt.ContainsKey("history-prune")) return RunHistoryPlan(opt, prune: true);
            if (opt.ContainsKey("replay-register")) return RunReplayRegister(opt);
            if (opt.ContainsKey("replay-maintenance")) return RunReplayMaintenance(opt);
            // 引数はPathsが直接読む
            if (opt.ContainsKey("dump-replay-watch"))
            {
                foreach (var line in Paths.ReplayWatchDumpLines(args)) Console.WriteLine(line);
                return 0;
            }
            if (opt.ContainsKey("replay-stages")) return RunReplayStages(opt);
            if (opt.ContainsKey("dump-self-bests")) return RunDumpSelfBests(opt);
            if (opt.ContainsKey("dump-live-progress")) return RunDumpLiveProgress(opt);
            if (opt.ContainsKey("dump-stream-panel")) return RunDumpStreamPanel(opt);
            if (opt.ContainsKey("dump-story-records")) return RunDumpStoryRecords(opt);
            if (opt.ContainsKey("dump-mark-rounds-check")) return RunDumpMarkRoundsCheck(opt);
            if (opt.ContainsKey("dump-round-ranges")) return RunDumpRoundRanges(opt);
            if (opt.ContainsKey("dump-round-metrics")) return RunDumpRoundMetrics(opt);
            if (opt.ContainsKey("build-layer1")) return RunBuildLayer1(opt);
            if (opt.ContainsKey("dump-settings")) return RunDumpSettings(opt);
            // ParseArgsは値の後に続く引数を捨てるので<鍵>=<値>の並びはargsから直接読む
            if (opt.ContainsKey("write-settings")) return RunWriteSettings(args);
            // 引数が2つ以上続くのでこれもargsから直接読む
            if (opt.ContainsKey("ini-roundtrip") || opt.ContainsKey("ini-dump") || opt.ContainsKey("ini-update")
                || opt.ContainsKey("ini-hammer") || opt.ContainsKey("ini-hold")
                || opt.ContainsKey("settings-init") || opt.ContainsKey("settings-decode")
                || opt.ContainsKey("settings-layout") || opt.ContainsKey("settings-read")
                || opt.ContainsKey("settings-root") || opt.ContainsKey("settings-gamedir")
                || opt.ContainsKey("settings-race") || opt.ContainsKey("settings-stale")
                || opt.ContainsKey("settings-upgrade"))
                return RunSettingsIni(args);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"落ちた: {e.GetType().Name}: {e.Message}");
            return 2;
        }

        Console.Error.WriteLine("知らないオプションです。--help を見てください。");
        return 1;
    }


    private static int RunPaths(Dictionary<string, string?> opt)
    {
        var paths = Paths.Default;
        var report = paths.Diagnose(probe: !opt.ContainsKey("no-probe"));
        foreach (var line in report.Lines) Console.WriteLine(line);
        // 引数の誤り（1）と区別できるように2を返す
        return report.Severity == PathSeverity.Fatal ? 2 : 0;
    }


    private static int RunSchemaShape(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "out", out var outPath)) return 1;
        if (!string.Equals(Schema.Fingerprint(), RecordSchema.Sha256, StringComparison.Ordinal))
        {
            // ハッシュが合わなければスキーマの作成物が古いか壊れているので形を比べても意味がない
            Console.Error.WriteLine("スキーマのフィンガープリントが作成物と違います。ビルドが古い可能性があります。");
            return 2;
        }
        var work = Path.Combine(Path.GetTempPath(), "th09_record_shape_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            using var db = Schema.CreateFrom(Path.Combine(work, "reference.sqlite3"));
            var shapes = Schema.Shapes(db);
            var lines = Schema.WriteShapes(shapes, outPath);
            Console.WriteLine($"書き出し: {outPath}");
            Console.WriteLine($"  {shapes.Count}表 / {lines}列（フィンガープリント{RecordSchema.Sha256[..12]}…）");
            return lines > 0 ? 0 : 1; // 0列なら比べるものがないので失敗にする
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch (IOException) { }
        }
    }

    private static int RunSchemaCheck(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "main", out var mainPath)) return 1;
        using var real = RecordDb.OpenReadOnly(mainPath);
        if (real is null)
        {
            Console.Error.WriteLine($"本体DBを読み取り専用で開けません: {mainPath}");
            return 1;
        }
        var work = Path.Combine(Path.GetTempPath(), "th09_record_check_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            using var refDb = Schema.CreateFrom(Path.Combine(work, "reference.sqlite3"));
            var want = Schema.Shapes(refDb);
            var got = Schema.Shapes(real);
            var diff = Schema.Compare(want, got);
            Console.WriteLine($"実DB {got.Count}表 / {got.Sum(kv => kv.Value.Count)}列、"
                              + $"定義元から組んだDB {want.Count}表 / {want.Sum(kv => kv.Value.Count)}列");
            foreach (var m in diff.Pending) Console.WriteLine("  -- 移行待ち: " + m);
            foreach (var m in diff.Fatal) Console.WriteLine("  " + m);
            Console.WriteLine($"致命的な差{diff.Fatal.Count}件 / 移行待ち{diff.Pending.Count}件");
            return diff.Fatal.Count == 0 ? 0 : 1;
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch (IOException) { }
        }
    }

    private static int RunSpecCheck(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "main", out var mainPath)) return 1;
        using var db = RecordDb.OpenReadOnly(mainPath);
        if (db is null)
        {
            Console.Error.WriteLine($"本体DBを読み取り専用で開けません: {mainPath}");
            return 1;
        }
        var (missSpec, missDb, tables, columns) = ParityDump.CheckAgainstDb(db);
        Console.WriteLine($"実DB: {tables}表{columns}列");
        var pending = ParityDump.PendingAbsent(db);
        if (pending.Count > 0)
            Console.WriteLine($"  移行待ち（表ごと実DBにありません。次にDBを開けば作られます）{pending.Count}表: {string.Join(" ", pending)}");
        if (missSpec.Count > 0)
            Console.WriteLine($"  分類表に無い列{missSpec.Count}件: {string.Join(" ", missSpec.Take(30))}");
        if (missDb.Count > 0)
            Console.WriteLine($"  DBに無い列{missDb.Count}件: {string.Join(" ", missDb.Take(30))}");
        if (missSpec.Count == 0 && missDb.Count == 0) Console.WriteLine("  過不足なし");
        return missSpec.Count == 0 && missDb.Count == 0 ? 0 : 1;
    }


    private static int RunDump(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "main", out var mainPath) || !Require(opt, "out", out var outPath)) return 1;
        int? limit = opt.TryGetValue("limit", out var l) && l is not null
            ? int.Parse(l, CultureInfo.InvariantCulture) : null;
        using var db = RecordDb.OpenReadOnly(mainPath);
        if (db is null)
        {
            Console.Error.WriteLine($"本体DBを読み取り専用で開けません: {mainPath}");
            return 1;
        }
        var stats = ParityDump.WriteDump(db, outPath, limit);
        Console.WriteLine($"書き出し: {outPath}");
        foreach (var line in ParityDump.HeaderLines(stats, db)) Console.WriteLine("  " + line);
        var withRows = stats.RowsPerTable.Count(x => x.Rows > 0);
        Console.WriteLine($"  # 合計{stats.TotalRows}行（{stats.Tables}表のうち{withRows}表が1行以上）");
        if (stats.CorpusMissing.Count > 0)
        {
            // 一部が欠けたまま比べると残りが一致しただけで合格に見えてしまうので失敗にする
            Console.Error.WriteLine("コーパスの一部がDBにありません。母数が減っています。");
            return 1;
        }
        // 0行どうしの比較が「一致」にならないように失敗にする
        return stats.TotalRows > 0 ? 0 : 1;
    }

    private static int RunMakeSynthetic(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "out", out var outPath)) return 1;
        // 間違えて本物のDBを指定しても壊さないように既にあるファイルには書かない
        if (File.Exists(outPath))
        {
            Console.Error.WriteLine("既にあるファイルは上書きしません: " + outPath);
            return 1;
        }
        var counts = Synthetic.Build(outPath);
        Console.WriteLine($"作った: {outPath}");
        foreach (var (table, rows) in counts) Console.WriteLine($"  {table}: {rows}行");
        Console.WriteLine($"  合計{counts.Sum(c => c.Rows)}行 / {counts.Count}表");
        return counts.Sum(c => c.Rows) > 0 ? 0 : 1;
    }

    private static int RunMakeSyntheticTicks(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "out", out var outPath)) return 1;
        var (cases, ticks) = SyntheticTicks.Write(outPath);
        Console.WriteLine($"書き出し: {outPath}");
        Console.WriteLine($"  {cases}件 / {ticks}tick（{SyntheticTicks.FormatVersion}）");
        // 0件なら比べるものがないので失敗にする
        return cases > 0 && ticks > 0 ? 0 : 1;
    }


    /// <summary>記録済みの生tickを<see cref="StateMachine"/>に流して検査用のDBを作り、書かれた行を出力する（<c>--replay</c>）。</summary>
    /// <remarks>
    /// 別の実装に同じtickを流した結果と比べるための機能。ゲームを動かさずに同じ入力で何度でも比べられる。
    /// 流すマッチとLayer 0の場所は<see cref="RecordCorpus"/>のファイルで受け取る。ここで選び直すと比べる相手と対象がずれるため。
    /// </remarks>
    private static int RunReplay(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "out-dir", out var dir)) return 1;
        opt.TryGetValue("corpus", out var corpusPath);
        opt.TryGetValue("ticks", out var ticksPath);
        if (corpusPath is null && ticksPath is null)
        {
            Console.Error.WriteLine("--corpus か --ticks のどちらかが要ります（両方でもよい）。");
            return 1;
        }
        Directory.CreateDirectory(dir);

        // DBを作るときの番号の割り当てにもLayer 0の場所が要るので先に読む
        var corpus = corpusPath is null ? null : RecordCorpus.Load(corpusPath);
        using var db = ScratchRun.Create(Path.Combine(dir, "scratch.sqlite3"),
                                         corpus?.Layer0Path, Console.Error.WriteLine);

        var lines = new List<ScratchRun.Line>();
        if (corpus is not null)
        {
            using var layer0 = TickReplay.OpenLayer0(corpus.Layer0Path);
            lines.AddRange(ScratchRun.ReplayLayer0(db, layer0, corpus.Sessions));
        }
        if (ticksPath is not null)
        {
            lines.AddRange(ScratchRun.ReplaySynthetic(db, SyntheticTicks.Read(ticksPath)));
        }

        return WriteRunOutputs(db, dir, lines);
    }

    /// <summary>書いた行（<c>rows.txt</c>）・マッチごとの件数（<c>runs.txt</c>）・削除の記録（<c>tombstones.txt</c>）を出力する。</summary>
    /// <remarks>
    /// <c>rows.txt</c>を先に書く。削除の記録を書くと<c>deleted_sessions</c>の行が増え、<c>rows.txt</c>の見出しに出る行数が変わるため。
    /// 見出しにはDBのファイル名（<c>scratch.sqlite3</c>）も出るので比べる相手と同じ名前にしておく。
    /// </remarks>
    private static int WriteRunOutputs(RecordDb db, string dir, List<ScratchRun.Line> lines)
    {
        var rowsPath = Path.Combine(dir, "rows.txt");
        var stats = ParityDump.WriteDump(db, rowsPath, limit: null, useCorpus: false);
        ScratchRun.WriteLines(lines, Path.Combine(dir, "runs.txt"), "csharp");
        var (written, tombLines) =
            ScratchRun.DumpTombstones(db, Path.Combine(dir, "tombstones.txt"), ScratchRun.StartedAt);

        Console.WriteLine($"書き出し: {dir}");
        foreach (var line in ParityDump.HeaderLines(stats, db, useCorpus: false)) Console.WriteLine("  " + line);
        var withRows = stats.RowsPerTable.Count(x => x.Rows > 0);
        Console.WriteLine($"  # 流した{lines.Count}マッチ / 読んだ{lines.Sum(x => x.TotalTicks)}tick"
                          + $" / 流した{lines.Sum(x => x.KeptTicks)}tick"
                          + $" / イベント{lines.Sum(x => x.Events)}件");
        Console.WriteLine($"  # 書いた行 合計{stats.TotalRows}行（{stats.Tables}表のうち{withRows}表が1行以上）");
        Console.WriteLine($"  # 削除の記録{written}件を書き、{tombLines}件を出力した");
        // 1行も書けていなければ比べるものがないので失敗にする
        return stats.TotalRows > 0 && lines.Count > 0 ? 0 : 1;
    }


    /// <summary><see cref="LiveTickSource"/>を台本どおりに動かす（<c>--live-source</c>）。</summary>
    /// <remarks>検査用に作った共有メモリだけを読む。本物のTick Busと座標リングの名前は断る。利用者が動かしているゲームのデータを検査が読んでしまうため。</remarks>
    private static int RunLiveSource(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "name", out var name)) return 1;
        if (!Require(opt, "script", out var script)) return 1;
        if (!Require(opt, "out", out var outPath)) return 1;

        foreach (var real in new[] { TH09.TickBus.TickBusReader.DefaultName,
                                     TH09.TickBus.CoordLayout.DefaultName })
        {
            if (!string.Equals(name, real, StringComparison.Ordinal)) continue;
            Console.Error.WriteLine(
                "検査用の名前しか受け付けません（本物を指すと、いま動いているものへ"
                + "黙って相乗りする処理フローができる）: " + real);
            return 1;
        }
        return LiveSourceScript.Run(name, script, outPath, Console.Error.WriteLine);
    }

    /// <summary><see cref="HitWindowCollector"/>を台本どおりに動かす（<c>--hit-window-collect</c>）。</summary>
    /// <remarks>
    /// 共有メモリの名前は<see cref="RunLiveSource"/>と同じく検査用だけを受け付ける。
    /// <c>--db</c>に既にあるファイルを渡すと<see cref="Layer0Writer"/>が例外を出すので本物のLayer 0には書けない。
    /// </remarks>
    private static int RunHitWindowCollect(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "coord-name", out var name)) return 1;
        if (!Require(opt, "script", out var script)) return 1;
        if (!Require(opt, "db", out var dbPath)) return 1;
        if (!Require(opt, "out", out var outPath)) return 1;

        foreach (var real in new[] { TH09.TickBus.CoordLayout.DefaultName,
                                     TH09.TickBus.TickBusReader.DefaultName })
        {
            if (!string.Equals(name, real, StringComparison.Ordinal)) continue;
            Console.Error.WriteLine(
                "検査用の名前しか受け付けません（本物を指すと、いま動いているものへ"
                + "黙って相乗りする処理フローができる）: " + real);
            return 1;
        }
        return HitWindowScript.Run(name, script, dbPath, outPath);
    }

    /// <summary><see cref="CaptureLoop"/>を台本どおりに動かす（<c>--capture-loop</c>）。</summary>
    /// <remarks>
    /// 共有メモリの名前は<see cref="RunLiveSource"/>と同じく検査用だけを受け付ける。
    /// <c>--db</c>と<c>--layer0</c>はまだないファイルだけを受け付ける。<see cref="Schema.CreateFrom"/>は既にあるDBにも表を足すので呼ぶ前に調べないと本物の本体DBに書いてしまう。
    /// </remarks>
    private static int RunCaptureLoop(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "script", out var script) || !Require(opt, "out", out var outPath)) return 1;
        opt.TryGetValue("name", out var name);
        opt.TryGetValue("coord-name", out var coordName);
        opt.TryGetValue("db", out var dbPath);
        opt.TryGetValue("layer0", out var layer0Path);

        foreach (var given in new[] { name, coordName })
        {
            if (given is null) continue;
            foreach (var real in new[] { TH09.TickBus.TickBusReader.DefaultName,
                                         TH09.TickBus.CoordLayout.DefaultName })
            {
                if (!string.Equals(given, real, StringComparison.Ordinal)) continue;
                Console.Error.WriteLine(
                    "検査用の名前しか受け付けません（本物を指すと、いま動いているものへ"
                    + "黙って相乗りする処理フローができる）: " + real);
                return 1;
            }
        }
        foreach (var (label, path) in new[] { ("--db", dbPath), ("--layer0", layer0Path) })
        {
            if (path is not null && File.Exists(path))
            {
                Console.Error.WriteLine($"{label}は「まだ無いファイル」を渡してください"
                                        + "（既にあるものへは書きません）: " + path);
                return 1;
            }
        }
        return CaptureLoopScript.Run(name, coordName, script, dbPath, layer0Path,
                                     outPath, Console.Error.WriteLine);
    }

    /// <summary>合成のtickで試している条件に当たるtickがLayer 0に何件あるかを数える（<c>--count-paths</c>）。</summary>
    private static int RunCountPaths(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "layer0", out var layer0Path)) return 1;
        opt.TryGetValue("out", out var outPath);
        using var layer0 = TickReplay.OpenLayer0(layer0Path);
        var (counts, ticks, valid, sessions) =
            PathCounts.Scan(layer0, null, m => Console.Error.WriteLine(m));

        var lines = new List<string>
        {
            "# th09-record-pathcount-v1",
            "# 母数: Layer 0の" + sessions.ToString(CultureInfo.InvariantCulture) + "マッチ / "
              + ticks.ToString(CultureInfo.InvariantCulture) + "tick"
              + "（うちplayers+statsのフラグが立つ" + valid.ToString(CultureInfo.InvariantCulture) + "tickを数えた）",
            "# 数えたのは合成" + SyntheticTicks.All().Count.ToString(CultureInfo.InvariantCulture)
              + "件のうち" + counts.Count.ToString(CultureInfo.InvariantCulture)
              + "件（1語で決まる条件だけ。残りを『0件だった』と書かないこと）",
            "@name\thits\tsessions\tno_word\texample_sessions\twhy",
        };
        foreach (var c in counts)
            lines.Add(string.Join("\t", c.Name,
                                  c.Hits.ToString(CultureInfo.InvariantCulture),
                                  c.Sessions.ToString(CultureInfo.InvariantCulture),
                                  c.NoWord.ToString(CultureInfo.InvariantCulture),
                                  string.Join(",", c.Examples.Select(
                                      x => x.ToString(CultureInfo.InvariantCulture))),
                                  c.Why));
        foreach (var line in lines) Console.WriteLine(line);
        if (outPath is not null)
        {
            File.WriteAllText(outPath, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
            Console.WriteLine("書き出し: " + outPath);
        }
        // 1tickも読めなければ「0件だった」とは言えないので失敗にする
        return valid > 0 ? 0 : 1;
    }


    private static int RunSessionWriter(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "db", out var dbPath)) return 1;
        if (!Require(opt, "writer-lock", out var writerLock)) return 1;
        using var w = new StreamWriter(Console.OpenStandardOutput(),
                                       new UTF8Encoding(false), 1 << 16);
        var rc = SessionWriterDump.Run(w, dbPath, writerLock);
        w.Flush();
        return rc;
    }

    private static int RunSchemaVersion(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "db", out var dbPath)) return 1;
        var fake = 0;
        var failAt = 0;
        if (opt.TryGetValue("fake-steps", out var f) && f is not null
            && !int.TryParse(f, NumberStyles.None, CultureInfo.InvariantCulture, out fake))
        {
            Console.Error.WriteLine("--fake-steps は0以上の整数で指してください: " + f);
            return 1;
        }
        if (opt.TryGetValue("fail-at", out var a) && a is not null
            && !int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out failAt))
        {
            Console.Error.WriteLine("--fail-at は0以上の整数で指してください: " + a);
            return 1;
        }
        string? unlockedLock = null;
        var waitMs = SchemaVersion.LockWaitLimitMs;
        if (opt.ContainsKey("unlocked"))
        {
            if (!Require(opt, "writer-lock", out unlockedLock)) return 1;
            if (opt.TryGetValue("wait-ms", out var m) && m is not null
                && !int.TryParse(m, NumberStyles.None, CultureInfo.InvariantCulture, out waitMs))
            {
                Console.Error.WriteLine("--wait-ms は0以上の整数で指してください: " + m);
                return 1;
            }
        }
        using var w = new StreamWriter(Console.OpenStandardOutput(),
                                       new UTF8Encoding(false), 1 << 16);
        var rc = SchemaVersionDump.Run(w, dbPath, fake, failAt, unlockedLock, waitMs);
        w.Flush();
        return rc;
    }

    /// <summary>マッチの削除を台本どおりに動かす（<c>--session-delete</c>）。本物のDBは<see cref="SessionDeleteDump"/>が開かずに断る。</summary>
    private static int RunSessionDelete(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "db", out var dbPath)) return 1;
        if (!Require(opt, "script", out var scriptPath)) return 1;
        using var w = new StreamWriter(Console.OpenStandardOutput(),
                                       new UTF8Encoding(false), 1 << 16);
        int rc = SessionDeleteDump.Run(w, dbPath, scriptPath);
        w.Flush();
        return rc;
    }

    /// <summary>消したマッチを削除記録（tombstone）とLayer 0の生tickから戻す（<c>--session-restore</c>）。</summary>
    /// <remarks>開発用の機能で画面からは使えない。本物のDBは<see cref="SessionRestoreDump"/>が開かずに断る。</remarks>
    private static int RunSessionRestore(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "db", out var dbPath)) return 1;
        if (!Require(opt, "layer0", out var layer0Path)) return 1;
        if (!Require(opt, "session", out var sessionText)) return 1;
        var ids = new List<long>();
        foreach (var part in sessionText.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!long.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            {
                Console.Error.WriteLine("--session はsession_idをカンマ区切りで指してください: " + part);
                return 1;
            }
            ids.Add(id);
        }
        using var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 1 << 16);
        int rc = SessionRestoreDump.Run(w, dbPath, layer0Path, ids,
                                        dryRun: opt.ContainsKey("dry-run"),
                                        allowNoTombstone: opt.ContainsKey("no-tombstone"));
        w.Flush();
        return rc;
    }

    /// <summary>履歴の整理の計画を出す（<c>--history-plan</c>。読むだけ）。または計画どおりに消す（<c>--history-prune</c>）。</summary>
    /// <remarks>
    /// 残す件数は省略できない。省略を0（無制限）とみなすと計画が空になり、空の計画どうしが一致して合格に見えるため。
    /// 消すときは<see cref="HistoryPruneDump"/>が本物のDBを開かずに断る。
    /// </remarks>
    private static int RunHistoryPlan(Dictionary<string, string?> opt, bool prune)
    {
        if (!Require(opt, "db", out var dbPath)) return 1;
        if (!Require(opt, "keep-aborted", out var keepA) || !Require(opt, "keep-completed", out var keepC)) return 1;
        if (!int.TryParse(keepA, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ka)
            || !int.TryParse(keepC, NumberStyles.Integer, CultureInfo.InvariantCulture, out var kc))
        {
            Console.Error.WriteLine("--keep-aborted / --keep-completed は整数で指してください。");
            return 1;
        }
        using var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 1 << 16);
        int rc;
        if (prune)
        {
            if (!Require(opt, "layer0", out var layer0)) return 1;
            rc = HistoryPruneDump.RunPrune(w, dbPath, layer0 == HistoryPruneDump.NoLayer0 ? null : layer0, ka, kc);
        }
        else
        {
            rc = HistoryPruneDump.RunPlan(w, dbPath, ka, kc);
        }
        w.Flush();
        return rc;
    }

    /// <summary>自己ベストを出す（<c>--dump-self-bests</c>）。読むだけ。</summary>
    /// <remarks>省いたオプションは1とみなす。実際に使った値は出力の<c>opt</c>の行に出る。</remarks>
    private static int RunDumpSelfBests(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "db", out var dbPath)) return 1;
        if (!Flag01(opt, "own-only", out var ownOnly)) return 1;
        if (!Flag01(opt, "skip-scanned", out var skipScanned)) return 1;
        using var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 1 << 16);
        var rc = SelfBestsDump.Run(w, dbPath, ownOnly, skipScanned);
        w.Flush();
        return rc;
    }

    /// <summary>Story/Extraのキャラ別記録を出す（<c>--dump-story-records</c>）。読むだけ。</summary>
    private static int RunDumpStoryRecords(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "db", out var dbPath)) return 1;
        using var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 1 << 16);
        var rc = StoryRecordsDump.Run(w, dbPath);
        w.Flush();
        return rc;
    }

    /// <summary>HiganRToolの印のラウンドと走査のラウンドの突き合わせを出す（<c>--dump-mark-rounds-check</c>）。読むだけ。</summary>
    private static int RunDumpMarkRoundsCheck(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "db", out var dbPath)) return 1;
        using var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 1 << 16);
        var rc = ReplayMarkRoundsCheck.Run(w, dbPath);
        w.Flush();
        return rc;
    }

    /// <summary>Layer 0のtickをラウンドごとの区間に分けて出す（<c>--dump-round-ranges</c>）。本体DBは開かない。</summary>
    private static int RunDumpRoundRanges(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "dump-round-ranges", out var layer0Path)) return 1;
        long? onlySession = null;
        if (opt.TryGetValue("session", out var sessionText) && sessionText is not null)
        {
            if (!long.TryParse(sessionText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
                               out var v))
            {
                Console.Error.WriteLine("--session はsession_idの整数で指してください: " + sessionText);
                return 1;
            }
            onlySession = v;
        }
        using var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 1 << 16);
        var rc = RoundRangesDump.Run(w, layer0Path, onlySession);
        w.Flush();
        return rc;
    }

    /// <summary><c>round_metrics</c>の列を出す（<c>--dump-round-metrics</c>）。読むのはLayer 0と本体DBで、どちらも読み取り専用。</summary>
    private static int RunDumpRoundMetrics(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "dump-round-metrics", out var layer0Path)) return 1;
        if (!Require(opt, "db", out var dbPath)) return 1;
        long? onlySession = null;
        if (opt.TryGetValue("session", out var sessionText) && sessionText is not null)
        {
            if (!long.TryParse(sessionText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
                               out var v))
            {
                Console.Error.WriteLine("--session はsession_idの整数で指してください: " + sessionText);
                return 1;
            }
            onlySession = v;
        }
        using var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 1 << 16);
        var rc = RoundMetricsDump.Run(w, dbPath, layer0Path, onlySession);
        w.Flush();
        return rc;
    }

    /// <summary>Layer 1（<c>round_metrics</c>）をLayer 0から作って本体DBに書く（<c>--build-layer1</c>）。</summary>
    /// <remarks>
    /// 検査用ではなく本番の機能。<c>--db</c>と<c>--layer0</c>を省くと本物の本体DBとLayer 0を使うのでどのファイルを使うかを最初に出力する。
    /// <c>--writer-lock</c>と<c>--scan-lock</c>は検査用の別名のロック。別名のときは本物の本体DBのフォルダを断る。別名のロックでは動いている監視や走査と同時に書くのを防げないため。
    /// <c>--check</c>は何も書かないのでロックを取らない。
    /// </remarks>
    private static int RunBuildLayer1(Dictionary<string, string?> opt)
    {
        long? onlySession = null;
        if (opt.TryGetValue("session", out var sessionText) && sessionText is not null)
        {
            if (!long.TryParse(sessionText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
                               out var v))
            {
                Console.Error.WriteLine("--session はsession_idの整数で指してください: " + sessionText);
                return 1;
            }
            onlySession = v;
        }
        var rebuildAll = opt.ContainsKey("all");
        var dbPath = opt.TryGetValue("db", out var d) && d is not null ? d : Paths.Default.MainDb;
        var layer0Path = opt.TryGetValue("layer0", out var l) && l is not null ? l : Paths.Default.Layer0Db;

        using var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 1 << 16);
        // 途中で失敗しても何を開こうとしたかが分かるように先に出す
        w.WriteLine("本体DB : " + Path.GetFullPath(dbPath));
        w.WriteLine("Layer 0 : " + Path.GetFullPath(layer0Path));
        w.Flush();

        // 本物のフォルダを指していないかをファイルがあるかより先に調べる。こうすると本物のフォルダの中の存在しない名前を渡して断ることを検査できる
        var hasWriterLock = opt.TryGetValue("writer-lock", out var writerLock) && writerLock is not null;
        var hasScanLock = opt.TryGetValue("scan-lock", out var scanLock) && scanLock is not null;
        if (hasWriterLock != hasScanLock)
        {
            Console.Error.WriteLine("--writer-lock と --scan-lock は両方そろえて指してください"
                                    + "（片方だけだと、もう片方が本物のロックになります）。");
            return 1;
        }
        if (hasWriterLock && RealDbGuard.InMainDbDir(dbPath))
        {
            Console.Error.WriteLine(
                "別名のロック（＝検査の走り方）で、本物の本体DBのフォルダは指せません: " + dbPath);
            return 1;
        }
        if (!File.Exists(dbPath))
        {
            Console.Error.WriteLine("本体DBがありません: " + dbPath);
            return 2;
        }
        if (opt.ContainsKey("check"))
        {
            var rc = Layer1Build.RunCheck(w, dbPath, onlySession, rebuildAll);
            w.Flush();
            return rc;
        }

        void Log(string m) { w.WriteLine(m); w.Flush(); }

        var ledger = hasWriterLock
            ? ScanLedger.OpenWithSpareLocks(dbPath, writerLock!, scanLock!, Log)
            : ScanLedger.Open(dbPath, Log);
        if (ledger is null)
        {
            Console.Error.WriteLine("排他のロックを取れませんでした（監視・走査と同時には走れません）。監視か走査を止めてから実行してください。");
            return 1;
        }
        using (ledger)
        {
            Layer1Build.Run(ledger, layer0Path, onlySession, rebuildAll, Log);
        }
        w.Flush();
        return 0; // 集計を作れずに飛ばしたマッチがあっても0。飛ばしたことはLogの行に出る
    }

    /// <summary>ベスト比較を出す（<c>--dump-live-progress</c>）。読むだけ。</summary>
    /// <remarks><c>--sids</c>を省くと最新のマッチ1本。数字でない番号は無視せずに断る。無視して0本になると記録がないように見えるため。</remarks>
    private static int RunDumpLiveProgress(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "db", out var dbPath)) return 1;
        if (!Flag01(opt, "own-only", out var ownOnly)) return 1;
        var sids = new List<long>();
        if (opt.TryGetValue("sids", out var text) && !string.IsNullOrWhiteSpace(text))
        {
            foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries
                                                 | StringSplitOptions.TrimEntries))
            {
                if (!long.TryParse(part, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
                                   out var v))
                {
                    Console.Error.WriteLine($"--sids はsession_idをカンマで並べてください: {part}");
                    return 1;
                }
                sids.Add(v);
            }
        }
        using var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 1 << 16);
        var rc = LiveProgressDump.Run(w, dbPath, ownOnly, sids);
        w.Flush();
        return rc;
    }

    /// <summary>配信パネルのブロックを出す（<c>--dump-stream-panel</c>）。読むだけ。</summary>
    /// <remarks><c>--config</c>を省くとTargetとWRは0件になる。読めた件数は出力の<c>count</c>の行に出る。</remarks>
    private static int RunDumpStreamPanel(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "db", out var dbPath)) return 1;
        if (!Flag01(opt, "own-only", out var ownOnly)) return 1;
        opt.TryGetValue("config", out var configPath);
        var sids = new List<long>();
        if (opt.TryGetValue("sids", out var text) && !string.IsNullOrWhiteSpace(text))
        {
            foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries
                                                 | StringSplitOptions.TrimEntries))
            {
                if (!long.TryParse(part, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
                                   out var v))
                {
                    Console.Error.WriteLine($"--sids はsession_idをカンマで並べてください: {part}");
                    return 1;
                }
                sids.Add(v);
            }
        }
        using var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 1 << 16);
        var rc = StreamPanelDump.Run(w, dbPath, configPath, ownOnly, sids);
        w.Flush();
        return rc;
    }

    /// <summary><c>0</c>か<c>1</c>のオプションを<paramref name="value"/>に入れる。指定がなければ<c>true</c>とみなす。</summary>
    /// <returns>値を決められたかどうか。<c>0</c>と<c>1</c>以外なら理由を出して<c>false</c>を返す。</returns>
    private static bool Flag01(Dictionary<string, string?> opt, string key, out bool value)
    {
        value = true;
        if (!opt.TryGetValue(key, out var text) || text is null) return true;
        if (text is "1") { value = true; return true; }
        if (text is "0") { value = false; return true; }
        Console.Error.WriteLine($"--{key}は0か1で指してください: {text}");
        return false;
    }

    /// <summary><see cref="ReplayRegistrar"/>を台本どおりに動かす（<c>--replay-register</c>）。本物のDBは<see cref="ReplayRegistrarDump"/>が開かずに断る。</summary>
    private static int RunReplayRegister(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "db", out var dbPath)) return 1;
        if (!Require(opt, "script", out var scriptPath)) return 1;
        using var w = new StreamWriter(Console.OpenStandardOutput(),
                                       new UTF8Encoding(false), 1 << 16);
        int rc = ReplayRegistrarDump.Run(w, dbPath, scriptPath);
        w.Flush();
        return rc;
    }

    /// <summary>リプレイの所有の指定と記録から外す操作を台本どおりに動かす（<c>--replay-maintenance</c>）。本物のDBは<see cref="ReplayMaintenanceDump"/>が開かずに断る。</summary>
    private static int RunReplayMaintenance(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "db", out var dbPath)) return 1;
        if (!Require(opt, "script", out var scriptPath)) return 1;
        using var w = new StreamWriter(Console.OpenStandardOutput(),
                                       new UTF8Encoding(false), 1 << 16);
        int rc = ReplayMaintenanceDump.Run(w, dbPath, scriptPath);
        w.Flush();
        return rc;
    }

    /// <summary><see cref="ScanLedger"/>を台本どおりに動かす（<c>--scan-ledger</c>）。</summary>
    /// <remarks>
    /// 本物のロックの名前は断る。検査がそのロックを取ると利用者が動かしている監視・走査・リプレイの保存監視が止まるため。
    /// DBがなければ作り、台本に出てくるリプレイとマッチの行を先に入れる（<see cref="PrepareFixtures"/>）。
    /// </remarks>
    private static int RunScanLedger(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "db", out var dbPath)) return 1;
        if (!Require(opt, "script", out var scriptPath)) return 1;
        if (!Require(opt, "writer-lock", out var writerLock)) return 1;
        if (!Require(opt, "scan-lock", out var scanLock)) return 1;

        foreach (var name in new[] { writerLock, scanLock })
        {
            if (!ScanLedger.IsRealLockName(name)) continue;
            Console.Error.WriteLine(
                "検査用の名前しか受け付けません（本物のロックを握ると、"
                + "動いている監視・走査・watcherを実際に止めてしまう）: " + name);
            return 1;
        }
        // 開くと記録中のマッチを閉じる。別の名前のロックでは動いている監視を避けられないので本物のDBは断る
        if (RealDbGuard.Refuses(RealDbGuard.FileRefusal(dbPath))) return 1;

        var script = File.ReadAllLines(scriptPath);
        if (!File.Exists(dbPath))
        {
            using var fresh = Schema.CreateFrom(dbPath);
            PrepareFixtures(fresh.Connection, script);
        }

        var logs = new List<string>();
        using var ledger = ScanLedger.OpenWithLocks(dbPath, writerLock, scanLock, logs.Add);
        foreach (var line in logs) Console.WriteLine("log\t" + line);
        if (ledger is null)
        {
            // 引数の誤り（1）と区別できるように3を返す
            Console.Error.WriteLine("書き込み機能を開けませんでした（先に別の書き手がいます）");
            return 3;
        }

        Console.WriteLine("columns\t" + ScanLedger.ItemColumnCount.ToString(CultureInfo.InvariantCulture));
        Console.WriteLine("health\t" + ScanLedger.HealthColumns.Count.ToString(CultureInfo.InvariantCulture));
        Console.WriteLine("health_names\t" + string.Join(",", ScanLedger.HealthColumns));

        var jobId = 0L;
        foreach (var raw in script)
        {
            var f = raw.Split('\t');
            switch (f[0])
            {
                case "@job":
                    jobId = ledger.StartJob(Cell(f, 1), Cell(f, 2));
                    Console.WriteLine("job\t" + jobId.ToString(CultureInfo.InvariantCulture));
                    break;
                case "@item":
                {
                    var itemId = ledger.StartItem(
                        jobId, long.Parse(f[1], CultureInfo.InvariantCulture),
                        int.Parse(f[2], CultureInfo.InvariantCulture));
                    Console.WriteLine("item\t" + itemId.ToString(CultureInfo.InvariantCulture));
                    ledger.EndItem(itemId, new ScanItemResult(
                        f[3], Num(Cell(f, 4)), Cell(f, 5), Num(Cell(f, 6)), Cell(f, 7),
                        Health(Cell(f, 8))));
                    break;
                }
                case "@endjob":
                    ledger.EndJob(jobId, f[1]);
                    break;
                case "@plant-running":
                {
                    // 記録中のマッチを作る。@reopenでScanLedgerをもう1つ開いたときにこのマッチが閉じられないことを検査する
                    using var cmd = ledger.Connection.CreateCommand();
                    cmd.CommandText = "INSERT INTO sessions(session_id,started_at,status,logger_version)"
                                      + " VALUES($0,$1,'running','schema-version-test')";
                    cmd.Parameters.AddWithValue("$0", long.Parse(f[1], CultureInfo.InvariantCulture));
                    cmd.Parameters.AddWithValue("$1", "2026-11-10T12:00:00+09:00");
                    cmd.ExecuteNonQuery();
                    break;
                }
                case "@reopen":
                {
                    // 同じプロセスでScanLedgerをもう1つ開く。取得済みのロックを使うので開けるはず。開けなければ走査の--batchも2つ目のScanLedgerを開くときに自分のロックに止められる
                    using var again = ScanLedger.OpenWithLocks(dbPath, writerLock, scanLock, logs.Add);
                    Console.WriteLine("reopen\t" + (again is null ? "ng" : "ok"));
                    break;
                }
                default:
                    break;
            }
        }
        return 0;
    }

    /// <summary>台本に出てくるリプレイとマッチの行を先に入れる。</summary>
    /// <remarks><c>replay_scan_items</c>が両方を外部キーで参照していて、<see cref="RecordDb.OpenReadWrite"/>が外部キーを有効にするため。</remarks>
    private static void PrepareFixtures(SqliteConnection conn, IEnumerable<string> script)
    {
        foreach (var raw in script)
        {
            var f = raw.Split('\t');
            if (f.Length < 2) continue;
            if (f[0] == "@replay")
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO replays(replay_id,sha256,file_size,"
                                + "first_seen_at,last_seen_at) VALUES($0,$1,$2,$3,$4)";
                cmd.Parameters.AddWithValue("$0", long.Parse(f[1], CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$1", "fixture-" + f[1]);
                cmd.Parameters.AddWithValue("$2", 0L);
                cmd.Parameters.AddWithValue("$3", "fixture");
                cmd.Parameters.AddWithValue("$4", "fixture");
                cmd.ExecuteNonQuery();
            }
            else if (f[0] == "@session")
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO sessions(session_id,started_at,status)"
                                + " VALUES($0,$1,$2)";
                cmd.Parameters.AddWithValue("$0", long.Parse(f[1], CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$1", "fixture");
                cmd.Parameters.AddWithValue("$2", "fixture");
                cmd.ExecuteNonQuery();
            }
        }
    }

    /// <summary>台本の1項目。<c>~</c>か項目がなければ<c>null</c>。空文字は空文字のまま返す。</summary>
    private static string? Cell(string[] fields, int index) =>
        index < fields.Length && fields[index] != "~" ? fields[index] : null;

    private static long? Num(string? text) =>
        text is null ? null : long.Parse(text, CultureInfo.InvariantCulture);

    /// <summary><c>列=値;列=値</c>を健康値の辞書にする。書かれていない列は入れない（DBでは<c>NULL</c>になる）。</summary>
    private static Dictionary<string, long?>? Health(string? text)
    {
        if (text is null) return null;
        var map = new Dictionary<string, long?>(StringComparer.Ordinal);
        foreach (var pair in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=');
            map[kv[0]] = kv[1] == "~" ? null : long.Parse(kv[1], CultureInfo.InvariantCulture);
        }
        return map;
    }

    private static int RunDumpSettings(Dictionary<string, string?> opt)
    {
        if (!Require(opt, "dump-settings", out var path)) return 1;
        using var w = new StreamWriter(Console.OpenStandardOutput(),
                                       new UTF8Encoding(false), 1 << 16);
        int rc = AppSettingsDump.Dump(w, path);
        w.Flush();
        return rc;
    }

    private static int RunWriteSettings(string[] args)
    {
        // WriteFlagの次が書き込むini。その後ろは全部<鍵>=<値>
        var at = Array.IndexOf(args, AppSettingsDump.WriteFlag);
        if (at < 0 || at + 1 >= args.Length)
        {
            Console.Error.WriteLine(
                AppSettingsDump.WriteFlag + " <ini> <鍵>=<値> … の形で指してください。");
            return 1;
        }
        var assignments = args[(at + 2)..];
        using var w = new StreamWriter(Console.OpenStandardOutput(),
                                       new UTF8Encoding(false), 1 << 16);
        int rc = AppSettingsDump.Write(w, args[at + 1], assignments);
        w.Flush();
        return rc;
    }

    private static int RunSettingsIni(string[] args)
    {
        string[] flags =
        [
            SettingsIniDump.RoundtripFlag, SettingsIniDump.DumpFlag, SettingsIniDump.UpdateFlag,
            SettingsIniDump.HammerFlag, SettingsIniDump.HoldFlag,
            SettingsIniDump.InitFlag, SettingsIniDump.DecodeFlag, SettingsIniDump.LayoutFlag,
            SettingsSwitchDump.ReadFlag, SettingsSwitchDump.RootFlag, SettingsSwitchDump.GameDirFlag,
            SettingsSwitchDump.RaceFlag, SettingsSwitchDump.StaleFlag, SettingsIniDump.UpgradeFlag,
        ];
        var at = Array.FindIndex(args, a => flags.Contains(a));
        if (at >= 0 && args[at] == SettingsIniDump.LayoutFlag)
        {
            using var lw = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 1 << 16);
            var lrc = SettingsIniDump.Layout(lw);
            lw.Flush();
            return lrc;
        }
        if (at < 0 || at + 1 >= args.Length)
        {
            Console.Error.WriteLine(string.Join(" / ", flags) + " の次にファイルを指してください。--help を見てください。");
            return 1;
        }
        var flag = args[at];
        var path = args[at + 1];
        var rest = args[(at + 2)..];
        using var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 1 << 16);
        int rc;
        if (flag == SettingsIniDump.RoundtripFlag) rc = SettingsIniDump.Roundtrip(w, [path, .. rest]);
        else if (flag == SettingsIniDump.DumpFlag) rc = SettingsIniDump.Dump(w, path);
        else if (flag == SettingsIniDump.UpdateFlag) rc = SettingsIniDump.Update(w, path, rest);
        else if (flag == SettingsIniDump.DecodeFlag) rc = SettingsIniDump.Decode(w, path);
        else if (flag == SettingsIniDump.InitFlag) rc = SettingsIniDump.Init(w, path);
        else if (flag == SettingsIniDump.UpgradeFlag) rc = SettingsIniDump.Upgrade(w, path, rest);
        else if (flag == SettingsSwitchDump.ReadFlag) rc = SettingsSwitchDump.Read(w, path);
        else if (flag == SettingsSwitchDump.RootFlag) rc = SettingsSwitchDump.Root(w, path);
        else if (flag == SettingsSwitchDump.StaleFlag) rc = SettingsSwitchDump.Stale(w, path);
        else if (flag == SettingsSwitchDump.GameDirFlag)
        {
            if (rest.Length != 1)
            {
                Console.Error.WriteLine(flag + " <根のフォルダ> <ゲームのフォルダ> の形で指してください。");
                return 1;
            }
            rc = SettingsSwitchDump.WriteGameDir(w, path, rest[0]);
        }
        else if (flag == SettingsSwitchDump.RaceFlag)
        {
            if (rest.Length != 3 || !int.TryParse(rest[1], NumberStyles.None, CultureInfo.InvariantCulture, out var rn)
                || !long.TryParse(rest[2], NumberStyles.None, CultureInfo.InvariantCulture, out var rStart))
            {
                Console.Error.WriteLine(flag + " <根のフォルダ> <child|app> <回数> <開始のUnixミリ秒> の形で指してください。");
                return 1;
            }
            rc = SettingsSwitchDump.Race(w, path, rest[0], rn, rStart);
        }
        else if (flag == SettingsIniDump.HammerFlag)
        {
            if (rest.Length != 3 || !int.TryParse(rest[1], NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                || !long.TryParse(rest[2], NumberStyles.None, CultureInfo.InvariantCulture, out var startAt))
            {
                Console.Error.WriteLine(flag + " <ini> <タグ> <回数> <開始のUnixミリ秒> の形で指してください。");
                return 1;
            }
            rc = SettingsIniDump.Hammer(w, path, rest[0], n, startAt);
        }
        else
        {
            if (rest.Length != 2 || !int.TryParse(rest[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ms))
            {
                Console.Error.WriteLine(flag + " <ini> <delete|nodelete> <待つミリ秒> の形で指してください。");
                return 1;
            }
            rc = SettingsIniDump.Hold(w, path, rest[0], ms);
        }
        w.Flush();
        return rc;
    }

    /// <summary><see cref="ReplayStages"/>と<see cref="VerifySession"/>を動かす（<c>--replay-stages</c>）。</summary>
    /// <remarks>
    /// 本物の本体DBも渡されるのでDBは読み取り専用でしか開かない。
    /// 台本はタブ区切りで1行に1件。項目は次の2通り。
    /// <c>@case</c>・見出し・<c>decoded_json</c>
    /// <c>@verify</c>・見出し・<c>session_id</c>・<c>decoded_json</c>
    /// 壊れたJSONなどの例外では止めず、<c>error</c>の行を出して次へ進む。例外になるかどうかも比べるため。
    /// </remarks>
    private static int RunReplayStages(Dictionary<string, string?> opt)
    {
        opt.TryGetValue("db", out var dbPath);
        opt.TryGetValue("script", out var scriptPath);
        opt.TryGetValue("json", out var jsonPath);
        var script = scriptPath ?? jsonPath;
        if (dbPath is null && script is null)
        {
            Console.Error.WriteLine("--db か --json のどちらかが要ります。--help を見てください。");
            return 1;
        }

        RecordDb? db = null;
        try
        {
            if (dbPath is not null)
            {
                db = RecordDb.OpenReadOnly(dbPath);
                if (db is null)
                {
                    // 「0件だった」と区別できるように失敗にする
                    Console.Error.WriteLine("DBを読み取り専用で開けなかった: " + dbPath);
                    return 2;
                }
            }
            if (script is not null) return ReplayStagesScript(db, script);
            return ReplayStagesSweep(db!);
        }
        finally
        {
            db?.Dispose();
        }
    }

    /// <summary>本体DBの<c>replays</c>を全件調べる。最後の<c>count</c>の行に、全件数・空の面がある件数・読めなかった件数を出す。</summary>
    private static int ReplayStagesSweep(RecordDb db)
    {
        var seen = 0;
        var empty = 0;
        var broken = 0;
        var rows = new List<(long Id, string? Json)>();
        using (var cmd = db.Connection.CreateCommand())
        {
            cmd.CommandText = $"SELECT {DbColumns.Replays.ReplayId},{DbColumns.Replays.DecodedJson}"
                            + $" FROM {DbColumns.Replays.Table} ORDER BY {DbColumns.Replays.ReplayId}";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                rows.Add((r.GetInt64(0), r.IsDBNull(1) ? null : r.GetString(1)));
        }
        foreach (var (id, json) in rows)
        {
            seen++;
            var label = id.ToString(CultureInfo.InvariantCulture);
            if (!EmitStages(label, json, out var hasEmpty)) { broken++; continue; }
            if (hasEmpty) empty++;
        }
        Console.WriteLine("count\t" + seen.ToString(CultureInfo.InvariantCulture)
                          + "\t" + empty.ToString(CultureInfo.InvariantCulture)
                          + "\t" + broken.ToString(CultureInfo.InvariantCulture));
        return 0;
    }

    /// <summary>台本の行を順に処理する。最後の<c>count</c>の行に<c>@case</c>と<c>@verify</c>の件数を出す。</summary>
    private static int ReplayStagesScript(RecordDb? db, string scriptPath)
    {
        var cases = 0;
        var verifies = 0;
        foreach (var raw in File.ReadAllLines(scriptPath))
        {
            if (raw.Length == 0) continue;
            var f = raw.Split('\t');
            switch (f[0])
            {
                case "@case":
                    cases++;
                    EmitStages(f[1], f.Length > 2 ? f[2] : null, out _);
                    break;
                case "@verify":
                {
                    verifies++;
                    var label = f[1];
                    if (db is null)
                    {
                        Console.Error.WriteLine("@verifyには --db が要ります: " + label);
                        return 1;
                    }
                    try
                    {
                        var decoded = ReplayStages.Parse(f[3]);
                        var sid = long.Parse(f[2], CultureInfo.InvariantCulture);
                        var result = VerifySession.Run(db.Connection, sid, decoded);
                        Console.WriteLine("verify\t" + label + "\t" + result.Status);
                        foreach (var line in result.Lines)
                            Console.WriteLine("detail\t" + label + "\t" + line);
                        foreach (var line in VerifySession.CaptureSummary(db.Connection, sid))
                            Console.WriteLine("summary\t" + label + "\t" + line);
                    }
                    catch (Exception e) when (e is InvalidDataException or FormatException
                                                or OverflowException)
                    {
                        Console.WriteLine("error\t" + label + "\traised");
                    }
                    break;
                }
                default:
                    break;
            }
        }
        Console.WriteLine("count\t" + cases.ToString(CultureInfo.InvariantCulture)
                          + "\t" + verifies.ToString(CultureInfo.InvariantCulture));
        return 0;
    }

    /// <summary>リプレイ1本の面の数を出す。例外なら<c>error</c>の行を出す。</summary>
    /// <returns>面の数を出せたかどうか。</returns>
    /// <remarks>1回読めば全部計算できるが、3つの関数をそれぞれ呼ぶ。<see cref="ReplayStages.HasEmptyStages(string?)"/>も検査の対象にするため。</remarks>
    private static bool EmitStages(string label, string? json, out bool hasEmpty)
    {
        hasEmpty = false;
        try
        {
            var raw = ReplayStages.RawP1Stages(json);
            var p1 = ReplayStages.P1Stages(json);
            hasEmpty = ReplayStages.HasEmptyStages(json);
            Console.WriteLine(string.Join('\t',
                "stages", label,
                raw.Count.ToString(CultureInfo.InvariantCulture),
                p1.Count.ToString(CultureInfo.InvariantCulture),
                hasEmpty ? "1" : "0",
                string.Join(',', raw.Select(s => s.Index.ToString(CultureInfo.InvariantCulture))),
                string.Join(',', p1.Select(s => s.Index.ToString(CultureInfo.InvariantCulture))),
                // scoreがない面は~にして空文字と区別する
                string.Join(',', p1.Select(s => s.Score is { } v ? CanonJson.Canon(v) : "~"))));
            return true;
        }
        catch (Exception e) when (e is InvalidDataException or FormatException or OverflowException)
        {
            Console.WriteLine("error\t" + label + "\traised");
            return false;
        }
    }


    /// <summary><c>--鍵 値</c>の並びを読む。値がないか次の引数が<c>--</c>で始まれば値は<c>null</c>。</summary>
    /// <remarks>値の後にさらに続く引数は捨てる。2つ以上の引数を取る機能は<c>args</c>から直接読む。</remarks>
    private static Dictionary<string, string?> ParseArgs(string[] args)
    {
        var opt = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (!a.StartsWith("--", StringComparison.Ordinal))
            {
                if (!a.StartsWith('-')) continue;
                opt[a.TrimStart('-')] = null;
                continue;
            }
            var key = a[2..];
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                opt[key] = args[++i];
            }
            else
            {
                opt[key] = null;
            }
        }
        return opt;
    }

    private static bool Require(Dictionary<string, string?> opt, string key, out string value)
    {
        if (opt.TryGetValue(key, out var v) && v is not null) { value = v; return true; }
        Console.Error.WriteLine($"--{key}が要ります。--help を見てください。");
        value = "";
        return false;
    }
}
