using System.Globalization;
using System.Text;
using TH09.Record.Generated;

namespace TH09.Record;

/// <summary>実際のLayer 0にはほとんどない場面を集めた検査用の生tick。</summary>
/// <remarks>
/// <see cref="Snapshot"/>ではなくレコードの生の値で作ってファイルに書く。検査も同じファイルを読んで自分で変換するので、レコードから<see cref="Snapshot"/>への変換（スコアの10倍 / 符号付きの値 / floatのビット列）も突き合わせられる。
/// 実際のLayer 0にその場面があるかは<see cref="PathCounts"/>で数える。数えられるのは1つの値だけで決まる条件で、ほかの場面が実際にないかは検証していない。
/// </remarks>
public static class SyntheticTicks
{
    /// <summary>ファイルの形式を表す文字列。形式を変えたら番号を上げる。</summary>
    public const string FormatVersion = "th09-record-syntick-v1";

    /// <summary>1つの場面。</summary>
    /// <param name="Name">出力の見出しになる短い名前。</param>
    /// <param name="Why">何を通すための場面か。</param>
    /// <param name="Rows">1行が1tick。値の順は<see cref="TickReplay.NeededWords"/>。</param>
    public sealed record Case(string Name, string Why, List<uint[]> Rows);

    /// <summary>1tick分の値を列の名前で組み立てる。</summary>
    /// <remarks>位置で書くと<see cref="TickReplay.NeededWords"/>の順を変えたときに気付かないままずれるので名前で書く。ない名前を渡すと例外になる。</remarks>
    public sealed class Tick
    {
        private readonly Dictionary<string, uint> _w;

        /// <summary><c>flags</c>だけが有効でほかはすべて0のtick。</summary>
        public Tick()
        {
            _w = new Dictionary<string, uint>(StringComparer.Ordinal);
            foreach (var name in TickReplay.NeededWords) _w[name] = 0;
            _w["flags"] = RecordLabels.RequiredFlags;
        }

        private Tick(Dictionary<string, uint> w) => _w = new Dictionary<string, uint>(w, StringComparer.Ordinal);

        /// <summary>同じ値の次のtickを作る。</summary>
        public Tick Next() => new(_w);

        /// <summary>値を入れる。負の値は符号なし32bitの値に直す。</summary>
        public Tick Set(string word, long value)
        {
            if (!_w.ContainsKey(word))
                throw new KeyNotFoundException($"合成に無い語です: {word}"
                    + "（TickReplay.NeededWordsに足すか、綴りを見直すこと）");
            _w[word] = unchecked((uint)value);
            return this;
        }

        /// <summary>floatの値をビット列にして入れる（<c>gauge</c> / <c>lives</c>）。</summary>
        public Tick SetFloat(string word, float value) =>
            Set(word, BitConverter.SingleToUInt32Bits(value));

        /// <summary>floatのビット列を直接入れる。-0.0や非正規化数を作るのに使う。</summary>
        public Tick SetBits(string word, uint bits) => Set(word, bits);

        public long Get(string word) => _w[word];

        /// <summary><see cref="TickReplay.NeededWords"/>の順に並べた1行。</summary>
        public uint[] Row() => [.. TickReplay.NeededWords.Select(n => _w[n])];
    }

    /// <summary>普通の対戦の最初のtick。各場面はこのtickから値を変えて作る。</summary>
    /// <param name="mode">0 = Story / 1 = Extra / 2 = Match。</param>
    private static Tick Base(long mode)
    {
        var t = new Tick()
            .Set("mode", mode)
            .Set("difficulty", 1)
            .Set("stage_index", mode == 2 ? 9 : 0)
            .Set("field_id", 3)
            .Set("battle_bgm_id", 4)
            .Set("p1_character", 0)
            .Set("p2_character", 1)
            .Set("p1_control", 0)
            .Set("p2_control", 1)
            .Set("p1_cpu_level", 2)
            .Set("p2_cpu_level", 3)
            .Set("rounds_required", mode == 2 ? 2 : 1)
            .Set("p1_life_raw", 10)
            .Set("p2_life_raw", 10)
            .Set("p1_spell_points", 5)
            .Set("p2_spell_points", 5)
            .Set("p1_combo_gauge_cur", 20)
            .Set("p2_combo_gauge_cur", 20)
            .SetFloat("p1_gauge", 100.0f)
            .SetFloat("p2_gauge", 120.0f)
            .SetFloat("p1_lives", 3.0f)
            .SetFloat("p2_lives", 3.0f)
            // Snapshotのスコアはmirror（+0x08）から作る
            .Set("p1_score_mirror", 1000)
            .Set("p2_score_mirror", 2000);
        return t;
    }

    /// <summary><c>round_frames</c>だけが進むtickを<paramref name="n"/>個足して最後のtickを返す。</summary>
    private static Tick Run(List<uint[]> rows, Tick t, int n)
    {
        for (var i = 0; i < n; i++)
        {
            t = t.Next().Set("round_frames", t.Get("round_frames") + 1);
            rows.Add(t.Row());
        }
        return t;
    }

    /// <summary>すべての場面を作る。</summary>
    public static List<Case> All()
    {
        var cases = new List<Case>();

        {
            // ポーズを使った場面。実際のLayer 0にはpause_usedが0でないtickがあるが、rounds.pause_usedとROUND_COMPLETEDはどれも0になっている。
            // 0になる理由は分かっていない（未確認）
            var rows = new List<uint[]>();
            var t = Base(0);
            rows.Add(t.Row());
            t = Run(rows, t, 5);
            t = t.Next().Set("pause_used", 1).Set("round_frames", t.Get("round_frames") + 1);
            rows.Add(t.Row());
            t = Run(rows, t, 5);
            // ラウンドの完了まで進める。pause_usedはrounds.pause_usedとROUND_COMPLETEDの両方に出る
            t = t.Next().Set("result_state", 1);
            rows.Add(t.Row());
            t = t.Next().Set("completed_rounds", 1).Set("p1_wins", 1);
            rows.Add(t.Row());
            t = Run(rows, t, 3);
            cases.Add(new Case("pause_used", "ポーズを挟んだ回（rounds.pause_used=1 は実データ0件）", rows));
        }

        {
            // 2本先取のMatchが2-1で終わる場面
            var rows = new List<uint[]>();
            var t = Base(2);
            rows.Add(t.Row());
            t = Run(rows, t, 4);
            // 1ラウンド目は2Pの勝ち
            t = t.Next().Set("result_state", 1); rows.Add(t.Row());
            t = t.Next().Set("completed_rounds", 1).Set("p2_wins", 1); rows.Add(t.Row());
            // 2ラウンド目の開始。result_stateが1から0になってround_framesが0に戻る
            t = t.Next().Set("result_state", 0).Set("round_frames", 0); rows.Add(t.Row());
            t = Run(rows, t, 4);
            // 2ラウンド目は1Pの勝ち
            t = t.Next().Set("result_state", 1); rows.Add(t.Row());
            t = t.Next().Set("completed_rounds", 2).Set("p1_wins", 1); rows.Add(t.Row());
            t = t.Next().Set("result_state", 0).Set("round_frames", 0); rows.Add(t.Row());
            t = Run(rows, t, 4);
            // 3ラウンド目も1Pが勝って結果画面になる
            t = t.Next().Set("result_state", 1); rows.Add(t.Row());
            t = t.Next().Set("completed_rounds", 3).Set("p1_wins", 2); rows.Add(t.Row());
            t = t.Next().Set("result_state", 2).Set("result_winner", 0)
                 .Set("clear_life_bonus", 1000).Set("clear_max_combo_bonus", 2000)
                 .Set("clear_spell_bonus", 300).Set("clear_boss_bonus", 400)
                 .Set("clear_reversal_bonus", 500).Set("clear_lives_bonus", 600)
                 .Set("clear_total", 4800)
                 .Set("p1_score_mirror", 1480); // 結果画面になったtickでクリアボーナスを含む（1000 + 4800 / 10）
            rows.Add(t.Row());
            t = Run(rows, t, 3);
            cases.Add(new Case("match_三本勝負", "Matchの2本先取とMATCH_FINAL", rows));
        }

        {
            // Storyで2Pがラウンドを取る場面。負けても同じ面が続く。Matchと同じく多い方の勝ち数で判定すると2ラウンド目の行ができない
            var rows = new List<uint[]>();
            var t = Base(0);
            rows.Add(t.Row());
            t = Run(rows, t, 3);
            t = t.Next().Set("result_state", 1); rows.Add(t.Row());
            t = t.Next().Set("completed_rounds", 1).Set("p2_wins", 1); rows.Add(t.Row());
            t = t.Next().Set("result_state", 0).Set("round_frames", 0)
                 .SetFloat("p1_lives", 2.0f); // 残機が1つ減る（LIVES_LOST）
            rows.Add(t.Row());
            t = Run(rows, t, 3);
            t = t.Next().Set("result_state", 1); rows.Add(t.Row());
            t = t.Next().Set("completed_rounds", 2).Set("p1_wins", 1); rows.Add(t.Row());
            t = Run(rows, t, 2);
            cases.Add(new Case("story_2P勝ち", "Storyで2Pが取った回（R2が開くか）", rows));
        }

        {
            // 生き残る被弾。ゲージは61tick後に増える。その前にカードアタックを使うので喰らいC2にもなる
            var rows = new List<uint[]>();
            var t = Base(0);
            rows.Add(t.Row());
            t = Run(rows, t, 3);
            t = t.Next().Set("round_frames", t.Get("round_frames") + 1)
                 .Set("p1_life_raw", 4)  // 一度に複数本減る
                 .Set("p1_spell_points", 0) // 被弾に伴うリセット
                 .Set("p1_combo_gauge_cur", unchecked((uint)-999999)); // ゲームが残り時間を設定し直したときに書く値。0とみなす
            rows.Add(t.Row());
            // 被弾から3tick後にカードアタックを使う
            t = Run(rows, t, 2);
            t = t.Next().Set("p1_spell_attacks", 1).Set("round_frames", t.Get("round_frames") + 1);
            rows.Add(t.Row());
            // ゲージを毎tick変えて61tick後とその1つ前の値が記録されることを見る
            for (var i = 0; i < 70; i++)
            {
                t = t.Next().Set("round_frames", t.Get("round_frames") + 1)
                     .SetFloat("p1_gauge", 100.0f + i);
                rows.Add(t.Row());
            }
            cases.Add(new Case("被弾_生存", "生存被弾（+61）＋喰らいC2 ＋番兵のコンボゲージ", rows));
        }

        {
            // ライフが0になる被弾。ゲージは71tick後に増える。同じtickでcompleted_roundsが1になり、HITはROUND_COMPLETEDの後に書かれる
            var rows = new List<uint[]>();
            var t = Base(0);
            rows.Add(t.Row());
            t = Run(rows, t, 3);
            t = t.Next().Set("round_frames", t.Get("round_frames") + 1)
                 .Set("p1_life_raw", 0).Set("completed_rounds", 1).Set("p2_wins", 1)
                 .Set("result_state", 1);
            rows.Add(t.Row());
            for (var i = 0; i < 75; i++)
            {
                // round_framesを途中で止める。round_framesで数えると71に届かない
                var rf = t.Get("round_frames");
                t = t.Next().Set("round_frames", i < 55 ? rf + 1 : rf).SetFloat("p1_gauge", 200.0f + i);
                rows.Add(t.Row());
            }
            cases.Add(new Case("被弾_致命", "致命被弾（+71）とround_framesの凍り", rows));
        }

        {
            // ゲージが増える前に面が変わる場面（stage_changed）。ゲージの値は欠けるが被弾したことは記録に残る
            var rows = new List<uint[]>();
            var t = Base(0);
            rows.Add(t.Row());
            t = Run(rows, t, 2);
            t = t.Next().Set("round_frames", t.Get("round_frames") + 1).Set("p1_life_raw", 6);
            rows.Add(t.Row());
            t = Run(rows, t, 5); // まだ61tickたっていない
            t = t.Next().Set("stage_index", 1).Set("round_frames", 0).Set("p2_character", 4);
            rows.Add(t.Row());
            t = Run(rows, t, 3);
            cases.Add(new Case("被弾_跳ね前に面が変わる", "flush（stage_changed）とROUND/STAGE_ABANDONED", rows));
        }

        {
            // 被弾の直後にライフがもう一度減る場面。同じ被弾とみなして新しいHITは作らない
            var rows = new List<uint[]>();
            var t = Base(0);
            rows.Add(t.Row());
            t = Run(rows, t, 2);
            t = t.Next().Set("round_frames", t.Get("round_frames") + 1).Set("p1_life_raw", 8);
            rows.Add(t.Row());
            t = t.Next().Set("round_frames", t.Get("round_frames") + 1).Set("p1_life_raw", 6)
                 .Set("p1_spell_points", 0);
            rows.Add(t.Row());
            t = Run(rows, t, 75);
            cases.Add(new Case("被弾_畳み込み", "HIT_CLUSTER_TICKS以内の追加信号", rows));
        }

        {
            // スペルポイントとコンボゲージのリセットだけでは被弾にしない。コンボが切れただけでも起きるため
            var rows = new List<uint[]>();
            var t = Base(0);
            rows.Add(t.Row());
            t = Run(rows, t, 2);
            t = t.Next().Set("round_frames", t.Get("round_frames") + 1)
                 .Set("p1_spell_points", 0).Set("p1_combo_gauge_cur", 0)
                 .Set("p2_spell_points", 0).Set("p2_combo_gauge_cur", unchecked((uint)-999999));
            rows.Add(t.Row());
            t = Run(rows, t, 3);
            cases.Add(new Case("被弾でない信号", "spell_points / combo_gaugeのリセット単独", rows));
        }

        {
            // 表にない番号（Unknown(値)になる）の場面。BGMは範囲外から有効な値に変わるとBATTLE_BGM_SELECTEDを書く
            var rows = new List<uint[]>();
            var t = Base(0).Set("mode", 7).Set("field_id", 99).Set("p1_character", 99)
                           .Set("p2_character", 98).Set("difficulty", 9).Set("battle_bgm_id", 99);
            rows.Add(t.Row());
            t = Run(rows, t, 2);
            t = t.Next().Set("battle_bgm_id", 13).Set("round_frames", t.Get("round_frames") + 1);
            rows.Add(t.Row());
            t = Run(rows, t, 2);
            cases.Add(new Case("知らないid", "Unknown(値) の綴りとBGMの後追い", rows));
        }

        {
            // 符号なし32bitの2^31以上の値。intで受けると負になる
            var rows = new List<uint[]>();
            var t = Base(0)
                .Set("p1_score_mirror", 0xFFFFFFFFL)
                .Set("p2_score_mirror", 0x80000000L)
                .Set("p1_max_combo", 0xFFFFFFFFL)
                .Set("round_frames", 0x7FFFFFFFL)
                .Set("p1_life_raw", 0x80000001L);
            rows.Add(t.Row());
            t = Run(rows, t, 3);
            cases.Add(new Case("u32_上半分", "2^31以上のu32（符号の反転が起きないか）", rows));
        }

        {
            // CPUの内部の値が負の場面。被弾の1tick前の値がHITのpayloadに入る
            var rows = new List<uint[]>();
            var t = Base(0)
                .Set("p2_cpu_dodge_mode", -3)
                .Set("p2_cpu_quick_timer_cur", -999999)
                .Set("p2_cpu_stand_timer_cur", -1);
            rows.Add(t.Row());
            t = Run(rows, t, 2);
            t = t.Next().Set("round_frames", t.Get("round_frames") + 1).Set("p1_life_raw", 2);
            rows.Add(t.Row());
            t = Run(rows, t, 75);
            cases.Add(new Case("i32_負値", "CPUの内部値が負のままpayloadへ入るか", rows));
        }

        {
            // floatの端の値（-0.0 / 非正規化数 / 非常に大きい値）。ゲージはビット列のままpayloadに入る
            var rows = new List<uint[]>();
            var t = Base(0)
                .SetBits("p1_gauge", 0x80000000u)
                .SetBits("p2_gauge", 0x00000001u) // 最小の非正規化数
                .SetFloat("p1_lives", 2.5f) // REALの列に小数のまま入る
                .SetFloat("p2_lives", 1e30f);
            rows.Add(t.Row());
            t = Run(rows, t, 2);
            t = t.Next().Set("round_frames", t.Get("round_frames") + 1).Set("p1_life_raw", 2);
            rows.Add(t.Row());
            t = Run(rows, t, 75);
            cases.Add(new Case("float_端", "-0.0 / 非正規化数 / 巨大な値の生ビット", rows));
        }

        {
            // 結果画面から次の面に進む場面。最後の面では次の面が始まらないので下の「最終面」で別に見る
            var rows = new List<uint[]>();
            var t = Base(0);
            rows.Add(t.Row());
            t = Run(rows, t, 3);
            t = t.Next().Set("result_state", 1); rows.Add(t.Row());
            t = t.Next().Set("completed_rounds", 1).Set("p1_wins", 1); rows.Add(t.Row());
            t = t.Next().Set("result_state", 2).Set("result_winner", 0)
                 .Set("clear_life_bonus", 11).Set("clear_max_combo_bonus", 22)
                 .Set("clear_spell_bonus", 33).Set("clear_boss_bonus", 44)
                 .Set("clear_reversal_bonus", 55).Set("clear_lives_bonus", 66)
                 .Set("clear_total", 231)
                 // 結果画面になったtickでクリアボーナスを含む。メモリのスコアは画面の10分の1なので231点は表せず、23（230点）で近似する
                 .Set("p1_score_mirror", 1023);
            rows.Add(t.Row());
            t = Run(rows, t, 2);
            t = t.Next().Set("stage_index", 1).Set("result_state", 0).Set("round_frames", 0)
                 .Set("p1_score_mirror", 5000).Set("completed_rounds", 0).Set("p1_wins", 0)
                 .Set("p2_character", 5).Set("battle_bgm_id", 6).Set("field_id", 1);
            rows.Add(t.Row());
            t = Run(rows, t, 3);
            cases.Add(new Case("面の切り替わり", "STAGE_RESULT_READY → STAGE_COMPLETED → STAGE_CHANGED", rows));
        }

        {
            // 最後の面が結果画面のまま終わる場面。StateMachine.Closeが面の完了を書く
            var rows = new List<uint[]>();
            var t = Base(0).Set("stage_index", 8);
            rows.Add(t.Row());
            t = Run(rows, t, 3);
            t = t.Next().Set("result_state", 1); rows.Add(t.Row());
            t = t.Next().Set("completed_rounds", 1).Set("p1_wins", 1); rows.Add(t.Row());
            t = t.Next().Set("result_state", 2).Set("result_winner", 0).Set("clear_total", 777)
                 .Set("p1_score_mirror", 1078); // 1000 + 777 / 10を四捨五入
            rows.Add(t.Row());
            t = Run(rows, t, 2);
            cases.Add(new Case("最終面", "close() がpending_resultを確定させる枝", rows));
        }

        {
            // result_winnerが0でも1でもなく勝者が分からない場面。クリアボーナスは1Pの値で書く
            var rows = new List<uint[]>();
            var t = Base(2);
            rows.Add(t.Row());
            t = Run(rows, t, 2);
            t = t.Next().Set("result_state", 2).Set("result_winner", 7).Set("clear_total", 5);
            rows.Add(t.Row());
            t = Run(rows, t, 2);
            cases.Add(new Case("勝者不明", "result_winnerが0/1でないとき", rows));
        }

        {
            // 残機が増えて（EXTEND）から減る（LIVES_LOST）
            var rows = new List<uint[]>();
            var t = Base(0);
            rows.Add(t.Row());
            t = Run(rows, t, 2);
            t = t.Next().SetFloat("p1_lives", 4.0f).Set("round_frames", t.Get("round_frames") + 1);
            rows.Add(t.Row());
            t = t.Next().SetFloat("p1_lives", 3.0f).Set("round_frames", t.Get("round_frames") + 1);
            rows.Add(t.Row());
            t = Run(rows, t, 2);
            cases.Add(new Case("残機の増減", "EXTENDとLIVES_LOST", rows));
        }

        {
            // 6種類の回数が同じtickで増える場面。イベントの順を見る
            var rows = new List<uint[]>();
            var t = Base(2);
            rows.Add(t.Row());
            t = Run(rows, t, 1);
            t = t.Next().Set("round_frames", t.Get("round_frames") + 1)
                 .Set("p1_spell_attacks", 3).Set("p1_boss_attacks", 2).Set("p1_boss_reversals", 1)
                 .Set("p2_spell_attacks", 5).Set("p2_boss_attacks", 4).Set("p2_boss_reversals", 6);
            rows.Add(t.Row());
            t = Run(rows, t, 2);
            cases.Add(new Case("カウンタ一斉", "SPELL/BOSS/REVERSAL 6件が同じtickに出る順", rows));
        }

        {
            // flagsが無効なtickが混ざる場面。無効なtickは使わず数えない
            var rows = new List<uint[]>();
            var t = Base(0);
            rows.Add(t.Row());
            for (var i = 0; i < 6; i++)
            {
                t = t.Next().Set("round_frames", t.Get("round_frames") + 1)
                     .Set("flags", i % 2 == 0 ? 0 : RecordLabels.RequiredFlags);
                rows.Add(t.Row());
            }
            t = t.Next().Set("flags", RecordLabels.RequiredFlags)
                 .Set("round_frames", t.Get("round_frames") + 1);
            rows.Add(t.Row());
            cases.Add(new Case("フラグ落ち混在", "採らないtickが挟まる（母数とmonotonic）", rows));
        }

        {
            // 使えるtickが1つもない場面。StateMachine.Closeにnullが渡る
            var rows = new List<uint[]>();
            var t = Base(0).Set("flags", 0);
            for (var i = 0; i < 5; i++) { t = t.Next(); rows.Add(t.Row()); }
            cases.Add(new Case("有効tickなし", "close(None) ——行が1つも開かない", rows));
        }

        {
            // リプレイを再生中のtick。execution_typeがReplay Playbackになる
            var rows = new List<uint[]>();
            var t = Base(2)
                .Set("flags", RecordLabels.RequiredFlags | RecordLabels.FlagReplayMgrValid)
                .Set("replay_flag", 1);
            rows.Add(t.Row());
            t = Run(rows, t, 3);
            cases.Add(new Case("再生中", "execution_type = Replay Playback", rows));
        }

        return cases;
    }

    /// <summary>すべての場面を1つのファイルに書いて場面の数と全tick数を返す。</summary>
    public static (int Cases, int Ticks) Write(string path)
    {
        var cases = All();
        var sb = new StringBuilder();
        sb.Append("# ").Append(FormatVersion).Append('\n');
        sb.Append("# 実データに1件も無い処理フローを通すための合成。原本はcsharp/TH09.Record/SyntheticTicks.cs\n");
        sb.Append("@words\t").Append(string.Join("\t", TickReplay.NeededWords)).Append('\n');
        var ticks = 0;
        foreach (var c in cases)
        {
            sb.Append("@case\t").Append(c.Name).Append('\t')
              .Append(c.Rows.Count.ToString(CultureInfo.InvariantCulture)).Append('\t')
              .Append(c.Why).Append('\n');
            foreach (var row in c.Rows)
            {
                sb.Append(string.Join("\t", row.Select(v => v.ToString(CultureInfo.InvariantCulture))))
                  .Append('\n');
                ticks++;
            }
        }
        // 改行は\nに固定する。環境によって変わると同じファイルにならない
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        return (cases.Count, ticks);
    }


    /// <summary><see cref="Write"/>が書いたファイルを読む。</summary>
    /// <remarks>C#も<see cref="All"/>を直接使わずファイルから読む。検査が読むデータとC#が処理するデータを必ず同じにするため。ファイルの列の順が<see cref="TickReplay.NeededWords"/>と違えば例外になる。</remarks>
    public static List<Case> Read(string path)
    {
        var cases = new List<Case>();
        string[]? words = null;
        Case? cur = null;
        foreach (var raw in File.ReadLines(path, System.Text.Encoding.UTF8))
        {
            var line = raw.TrimEnd('\r', '\n');
            if (line.Length == 0 || line[0] == '#') continue;
            if (line.StartsWith("@words	", StringComparison.Ordinal))
            {
                words = line.Split('	')[1..];
                if (!words.SequenceEqual(TickReplay.NeededWords))
                    throw new InvalidDataException(
                        $"合成ファイルの語の並びが違う（ファイル{words.Length}語 / いまの定数"
                        + $"{TickReplay.NeededWords.Length}語）。作り直すこと");
                continue;
            }
            if (line.StartsWith("@case	", StringComparison.Ordinal))
            {
                var f = line.Split('	');
                cur = new Case(f[1], f.Length > 3 ? f[3] : "", []);
                cases.Add(cur);
                continue;
            }
            if (words is null) throw new InvalidDataException("@words行より前にtickの行が来た");
            if (cur is null) throw new InvalidDataException("@case行より前にtickの行が来た");
            var cells = line.Split('	');
            if (cells.Length != words.Length)
                throw new InvalidDataException($"語の数が合わない（{cells.Length}個 / 期待{words.Length}個）");
            cur.Rows.Add([.. cells.Select(x => uint.Parse(x, CultureInfo.InvariantCulture))]);
        }
        if (cases.Count == 0) throw new InvalidDataException("合成が1件も読めなかった（0件は『測れていない』）");
        return cases;
    }

    /// <summary>1つの場面を<see cref="Snapshot"/>の並びにする。</summary>
    /// <remarks>使うtickの選び方と時刻の付け方は<see cref="TickReplay.ReplayInto"/>と同じにする。</remarks>
    public static IEnumerable<Snapshot> Snapshots(Case c)
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < TickReplay.NeededWords.Length; i++) index[TickReplay.NeededWords[i]] = i;
        long kept = 0;
        var wall = "";
        foreach (var row in c.Rows)
        {
            if ((row[index["flags"]] & RecordLabels.RequiredFlags) != RecordLabels.RequiredFlags) continue;
            if (kept % 60 == 0) wall = TickReplay.EpochWall(kept / 60);
            yield return FromRow(row, index, kept, wall);
            kept++;
        }
    }

    private static Snapshot FromRow(uint[] row, Dictionary<string, int> ix, long kept, string wall)
    {
        long U(string n) => row[ix[n]];
        int S(string n) => unchecked((int)row[ix[n]]);
        double F(string n) => BitConverter.UInt32BitsToSingle(row[ix[n]]);
        var replayActive = (row[ix["flags"]] & RecordLabels.FlagReplayMgrValid) != 0 && row[ix["replay_flag"]] == 1;
        return new Snapshot
        {
            WallTime = wall,
            Monotonic = kept / 60.0,
            Mode = U("mode"),
            Difficulty = U("difficulty"),
            StageIndex = U("stage_index"),
            FieldId = U("field_id"),
            BattleBgmId = U("battle_bgm_id"),
            P1Character = U("p1_character"),
            P2Character = U("p2_character"),
            P1Control = U("p1_control"),
            P2Control = U("p2_control"),
            P1CpuLevel = U("p1_cpu_level"),
            P2CpuLevel = U("p2_cpu_level"),
            RoundFrames = U("round_frames"),
            CompletedRounds = U("completed_rounds"),
            RoundsRequired = U("rounds_required"),
            P1Wins = U("p1_wins"),
            P2Wins = U("p2_wins"),
            ResultState = U("result_state"),
            ResultWinner = U("result_winner"),
            PauseUsed = U("pause_used"),
            P1LifeRaw = U("p1_life_raw"),
            P2LifeRaw = U("p2_life_raw"),
            P1Gauge = F("p1_gauge"),
            P2Gauge = F("p2_gauge"),
            P1Lives = F("p1_lives"),
            P2Lives = F("p2_lives"),
            P1Score = U("p1_score_mirror") * 10,
            P2Score = U("p2_score_mirror") * 10,
            P1MaxCombo = U("p1_max_combo"),
            P2MaxCombo = U("p2_max_combo"),
            P1SpellPoints = U("p1_spell_points"),
            P2SpellPoints = U("p2_spell_points"),
            P1SpellAttacks = U("p1_spell_attacks"),
            P2SpellAttacks = U("p2_spell_attacks"),
            P1BossAttacks = U("p1_boss_attacks"),
            P2BossAttacks = U("p2_boss_attacks"),
            P1BossReversals = U("p1_boss_reversals"),
            P2BossReversals = U("p2_boss_reversals"),
            ClearLifeBonus = U("clear_life_bonus"),
            ClearMaxComboBonus = U("clear_max_combo_bonus"),
            ClearSpellBonus = U("clear_spell_bonus"),
            ClearBossBonus = U("clear_boss_bonus"),
            ClearReversalBonus = U("clear_reversal_bonus"),
            ClearLivesBonus = U("clear_lives_bonus"),
            ClearTotal = U("clear_total"),
            P1ComboGaugeCur = S("p1_combo_gauge_cur"),
            P2ComboGaugeCur = S("p2_combo_gauge_cur"),
            P1CpuDodgeMode = S("p1_cpu_dodge_mode"),
            P2CpuDodgeMode = S("p2_cpu_dodge_mode"),
            P1CpuQuickDisableTimerCur = S("p1_cpu_quick_timer_cur"),
            P2CpuQuickDisableTimerCur = S("p2_cpu_quick_timer_cur"),
            P1CpuStandstillTimerCur = S("p1_cpu_stand_timer_cur"),
            P2CpuStandstillTimerCur = S("p2_cpu_stand_timer_cur"),
            ExecutionType = replayActive ? RecordLabels.ExecReplay : RecordLabels.ExecLive,
        };
    }
}
