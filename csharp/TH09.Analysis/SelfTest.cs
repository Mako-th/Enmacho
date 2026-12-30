using System.Text;
using TH09.Layer0;

namespace TH09.Analysis;

/// <summary>解析の自己検査（<c>--selftest</c>）。本物のDBもゲームも使わない。Layer 0が要る検査は一時フォルダに書く。</summary>
/// <remarks>
/// 見るのは次の3種類。
/// 1. 合成した値。実際の記録に1件もないものも入れる
/// 2. 否定。誤った実装を再現し、その答えが間違っていることを見てから今の実装を見る
/// 3. 埋め込んだ表の件数。別の表や定数と一致するかを見る
/// 保存済みのデータ全部との比較は<c>csharp/tools/test_analysis_parity.py</c>でする。
/// </remarks>
public static class SelfTest
{
    private static int _ng;
    private static int _ran;

    public static int Run()
    {
        _ng = 0; _ran = 0;
        Console.WriteLine("=== 分析・集計の自己検査 ===");

        TableSanity();
        FloatBits();
        IntNormalize();
        Escapes();
        KeyOrder();
        JsonKinds();
        DecodeValues();
        CoordPredicates();
        BoardLayers();
        Display();
        HitWindowSides();
        HitWindowShown();
        HitWindowRounds();
        Negative();

        Console.WriteLine();
        Console.WriteLine($"{_ran}件検査してNG {_ng}件");
        if (_ran == 0)
        {
            Console.WriteLine("1件も検査していません。これは『全部通った』ではありません。");
            return 2;
        }
        Console.WriteLine(_ng == 0 ? "すべてok" : "失敗あり");
        Console.WriteLine("これは全数の突き合わせではありません（csharp/tools/test_analysis_parity.py を実行してください）");
        return _ng == 0 ? 0 : 1;
    }

    private static void Check(string label, Func<string?> body)
    {
        _ran++;
        string? why;
        try { why = body(); }
        catch (Exception e) { why = $"{e.GetType().Name}: {e.Message}"; }
        if (why is null) { Console.WriteLine("  ok   " + label); return; }
        _ng++;
        Console.WriteLine($"  NG   {label} —— {why}");
    }

    private static string? Eq<T>(string what, T got, T want) =>
        EqualityComparer<T>.Default.Equals(got, want) ? null : $"{what}: {got} ≠ {want}";

    private static void TableSanity()
    {
        Console.WriteLine("[表の母数]（別の方法で数え直します。0件は「測れていない」の兆候です）");
        Check("主リングの語と解き方の表が同じ数", () =>
            Eq("語数", TimelineDecode.SpecCount, TimelineDecode.RecordFields.Length));
        Check("語が1つ以上ある", () =>
            TimelineDecode.SpecCount > 0 ? null : "0語。作成物を引けていない");
        Check("floatの語の数が、作成ツールの数え上げと一致", () =>
        {
            int n = TimelineDecode.RecordFields.Count(x => TimelineDecode.SpecOf(x).Kind == 'f');
            return Eq("float語", n, AnalysisTables.FloatFieldCount);
        });
        Check("符号付きの語の数が、作成ツールの数え上げと一致", () =>
        {
            int n = TimelineDecode.RecordFields.Count(x => TimelineDecode.SpecOf(x).Kind == 's');
            return Eq("符号付き語", n, AnalysisTables.SignedFieldCount);
        });
        Check("flagsの区画の数が、作成ツールの数え上げと一致", () =>
        {
            int n = TimelineDecode.RecordFields.Select(x => TimelineDecode.SpecOf(x).FlagMask)
                                               .Where(m => m != 0).Distinct().Count();
            return Eq("区画", n, AnalysisTables.FlagGroupCount);
        });
        Check("座標リングの枠の数が、作成ツールの定数と一致", () =>
            Eq("枠", CoordRing.SlotCount, AnalysisTables.CoordSlots));
        Check("枠の種別が全部で1938枠を覆う（隙間も重なりも無い）", () =>
        {
            for (int s = 0; s < CoordRing.SlotCount; s++)
            {
                int kinds = (CoordRing.IsBulletSlot(s) ? 1 : 0) + (CoordRing.IsEnemySlot(s) ? 1 : 0)
                          + (CoordRing.IsLaserSlot(s) ? 1 : 0) + (CoordRing.IsExSlot(s) ? 1 : 0)
                          + (CoordRing.IsShotSlot(s) ? 1 : 0);
                if (kinds != 1) return $"枠{s}（{CoordRing.BaseName(s)}）が{kinds}種に当たる";
            }
            return null;
        });
        Check("出力形式のバージョンが1（基準側のFORMAT_VERSIONと揃える）", () =>
            Eq("format", ParityDump.FormatVersion, 1));
    }

    /// <summary>小数の文字列と期待する64bitのビット列。ビット列は期待値を作る側の出力から取った。</summary>
    private static readonly (string Literal, string Hex)[] FloatFixtures =
    [
        ("0.0", "0000000000000000"),
        ("-0.0", "8000000000000000"),
        ("0.1", "3fb999999999999a"),
        ("0.3333333333333333", "3fd5555555555555"),
        ("1e-5", "3ee4f8b588e368f1"),
        ("1E308", "7fe1ccf385ebc8a0"),
        ("1e999", "7ff0000000000000"),          // 大きすぎる値は無限大になる。例外にしない
        ("-86.410400390625", "c0559a4400000000"),
    ];

    private static void FloatBits()
    {
        Console.WriteLine("[小数のビット]（実データに無い極値・指数表記を合成で通す）");
        foreach (var (lit, hex) in FloatFixtures)
        {
            Check($"{lit} → {hex}", () =>
            {
                var (type, text) = FeatureJson.Value.Float(lit).Cells();
                return type != "f64" ? $"型が{type}" : Eq("16進", text, hex);
            });
        }
    }

    private static void IntNormalize()
    {
        Console.WriteLine("[整数の正規化]（longを超える桁も落とさない）");
        (string, string)[] cases =
        [
            ("0", "0"), ("-0", "0"), ("-1", "-1"),
            ("9223372036854775807", "9223372036854775807"),
            ("-9223372036854775808", "-9223372036854775808"),
            ("18446744073709551616", "18446744073709551616"),   // longに入らない桁
        ];
        foreach (var (lit, want) in cases)
            Check($"{lit} → {want}", () => Eq("整数", FeatureJson.Value.Int(lit).Cells().Text, want));
    }

    private static void Escapes()
    {
        Console.WriteLine("[逃がし]（実データに0件。合成でしか通らない）");
        Check("バックスラッシュ", () => Eq("", FeatureJson.Escape("a\\b"), "a\\\\b"));
        Check("タブ", () => Eq("", FeatureJson.Escape("a\tb"), "a\\tb"));
        Check("CR", () => Eq("", FeatureJson.Escape("a\rb"), "a\\rb"));
        Check("LF", () => Eq("", FeatureJson.Escape("a\nb"), "a\\nb"));
        Check("4つ全部（順序が要点）", () => Eq("", FeatureJson.Escape("\\\t\r\n"), "\\\\\\t\\r\\n"));
        Check("二重引用符は逃がさない（JSONのエスケープは使わない）", () =>
            Eq("", FeatureJson.Escape("a\"b"), "a\"b"));
        Check("空文字", () => Eq("", FeatureJson.Escape(""), ""));
        Check("非ASCIIはそのまま（UTF-8で書く）", () => Eq("", FeatureJson.Escape("弾"), "弾"));
    }

    /// <summary>コードポイント順と大文字・小文字を区別しない順とで並びが変わる鍵。</summary>
    private static readonly string[] KeyProbe = ["ab", "aB", "a_b", "A_b", "Ab", "a", "_a", "zz", "Zz"];

    private static void KeyOrder()
    {
        Console.WriteLine("[鍵の並び]（Ordinal固定。基準のsorted() と揃える）");
        Check("Ordinal昇順になる", () =>
        {
            var map = KeyProbe.ToDictionary(k => k, _ => FeatureJson.Value.Int("0"), StringComparer.Ordinal);
            var got = string.Join(",", FeatureJson.SortedKeys(map));
            // 期待値を作る側で合成したDBから得た並び
            return Eq("並び", got, "A_b,Ab,Zz,_a,a,aB,a_b,ab,zz");
        });
    }

    private static void JsonKinds()
    {
        Console.WriteLine("[JSONのリテラルの姿]（0と0.0を区別できているか）");
        Check("0は整数、0.0は小数", () =>
        {
            var m = FeatureJson.Parse("{\"i\":0,\"f\":0.0}", "selftest");
            var a = m["i"].Cells(); var b = m["f"].Cells();
            if (a.Type != "i") return "0が" + a.Type;
            if (b.Type != "f64") return "0.0が" + b.Type;
            return null;
        });
        Check("真偽値（実データに0件）", () =>
        {
            var m = FeatureJson.Parse("{\"t\":true,\"f\":false}", "selftest");
            return Eq("true", m["t"].Cells().Text, "true") ?? Eq("false", m["f"].Cells().Text, "false");
        });
        Check("nullは空セル", () =>
        {
            var (type, text) = FeatureJson.Parse("{\"n\":null}", "selftest")["n"].Cells();
            return Eq("型", type, "null") ?? Eq("値", text, "");
        });
        Check("鍵の重複は後勝ち（基準のdictと同じ）", () =>
            Eq("", FeatureJson.Parse("{\"d\":1,\"d\":2.0,\"d\":\"last\"}", "selftest")["d"].Cells().Text, "last"));
        Check("代理対（サロゲートペア）が壊れない", () =>
            Eq("", FeatureJson.Parse("{\"s\":\"\\ud83c\\udf38\"}", "selftest")["s"].Cells().Text, "🌸"));
        Check("空のJSON / null列は {} として扱う", () =>
            Eq("鍵の数", FeatureJson.Parse(null, "selftest").Count, 0));
    }

    private static void DecodeValues()
    {
        Console.WriteLine("[主リングの値]（層で -999999の扱いが違います。ここは欠測にする側です）");
        Check("floatの語はfloatになる", () =>
        {
            var v = TimelineDecode.Decode("p1_gauge", BitConverter.SingleToUInt32Bits(1.5f), 0xFFFF_FFFF);
            return v.Kind != TickKind.Float ? "floatにならない" : Eq("値", v.AsDouble, 1.5);
        });
        Check("符号付きの語の番兵は欠測（Tick Busの層は -999999のまま通す。混ぜない）", () =>
        {
            var v = TimelineDecode.Decode("p1_cpu_quick_timer_cur", unchecked((uint)-999999), 0xFFFF_FFFF);
            return v.IsMissing ? null : "欠測にならない: " + v;
        });
        Check("flagsの区画が落ちていれば欠測（0は「0だった」ではない）", () =>
        {
            var spec = TimelineDecode.SpecOf("p1_gauge");
            if (spec.FlagMask == 0) return "p1_gaugeにflagsのガードが無い（表が壊れている）";
            return TimelineDecode.Decode(spec, 0, 0).IsMissing ? null : "欠測にならない";
        });
        Check("ガードの無い語はflagsに関係なく読める", () =>
        {
            var spec = TimelineDecode.SpecOf("seq_begin");
            return spec.FlagMask != 0 ? "seq_beginにガードが付いている"
                 : Eq("値", TimelineDecode.Decode(spec, 42, 0).AsLong, 42L);
        });
    }

    private static void CoordPredicates()
    {
        Console.WriteLine("[枠の述語]（生存・消滅演出・レーザーの致死）");
        int bullet = AnalysisTables.CoordBaseP1Bullet;
        int enemy = AnalysisTables.CoordBaseP1Enemy;
        int laser = AnalysisTables.CoordBaseP1Laser;
        int shot = AnalysisTables.CoordBaseP1Shot;

        Check("弾: 由来が相乗りした6は死んでいる（マスクしてから見る）", () =>
            CoordRing.SlotIsAlive(bullet, 6u | (5u << 3)) ? "生きていることになった" : null);
        Check("弾: 由来が相乗りした1は生きている", () =>
            CoordRing.SlotIsAlive(bullet, 1u | (5u << 3)) ? null : "死んでいることになった");
        Check("弾: state 5は生きているが消滅演出中", () =>
            CoordRing.SlotIsAlive(bullet, 5u | (3u << 3)) && CoordRing.SlotIsVanishing(bullet, 5u | (3u << 3))
                ? null : "消滅演出として拾えていない");
        Check("ショット: state 2は生きているが消滅演出中", () =>
            CoordRing.SlotIsAlive(shot, 2u) && CoordRing.SlotIsVanishing(shot, 2u) ? null : "拾えていない");
        Check("弾以外・ショット以外は消滅演出の段を持たない（検証していないものを混ぜない）", () =>
            !CoordRing.SlotIsVanishing(enemy, 5u) && !CoordRing.SlotIsVanishing(laser, 5u)
                ? null : "敵かレーザーが消滅演出になった");
        Check("敵: bit0が生死", () =>
            CoordRing.SlotIsAlive(enemy, 1u) && !CoordRing.SlotIsAlive(enemy, 2u) ? null : "判定が逆");

        Check("レーザーphase1は無条件に当たる", () =>
            CoordRing.LaserIsLethal(1u, 0, 999, 0) ? null : "当たらないことになった");
        Check("レーザーphase0はtimer >= gate0", () =>
            CoordRing.LaserIsLethal(0u, 10, 10, 0) && !CoordRing.LaserIsLethal(0u, 9, 10, 0)
                ? null : "setgeになっていない");
        Check("レーザーphase2はtimer < gate2", () =>
            CoordRing.LaserIsLethal(2u, 9, 0, 10) && !CoordRing.LaserIsLethal(2u, 10, 0, 10)
                ? null : "setlになっていない");
        Check("知らないphaseは当たらない", () =>
            CoordRing.LaserIsLethal(3u, 0, 0, 0) ? "当たることになった" : null);

        Check("敵の分類: リリーは妖精より先に見る", () =>
            Eq("", CoordRing.EnemyClass(AnalysisTables.CoordEnemyLilyBit), AnalysisTables.EnemyClassLily));
        Check("敵の分類: 本物のボスは列挙3", () =>
            Eq("", CoordRing.EnemyClass(AnalysisTables.CoordEnemyBossMask), AnalysisTables.EnemyClassBoss));
        Check("敵の分類: kind==0 は妖精（これは仕様。生死は呼ぶ側が見る）", () =>
            Eq("", CoordRing.EnemyClass(0), AnalysisTables.EnemyClassFairy));

        Check("幽霊の活性化: bit12（0x1000）が立っていれば真、無ければ偽", () =>
        {
            uint ghost = AnalysisTables.CoordEnemyGhostMask;
            if (CoordRing.EnemyGhostActivated(ghost)) return "bit12を立てていないのに真になった";
            return CoordRing.EnemyGhostActivated(ghost | 0x1000u) ? null : "bit12を立てても偽のまま";
        });
        Check("幽霊の活性化: 由来ビットが相乗りする高位（bit16以上）があっても答えは変わらない", () =>
        {
            uint kind = AnalysisTables.CoordEnemyGhostMask | 0x1000u | (0xABu << 16);
            return CoordRing.EnemyGhostActivated(kind) ? null : "高位ビットに引かれて偽になった";
        });
        Check("否定: 誤った実装（＝常に偽を返す）なら、bit12を立てても活性化を見落とす", () =>
        {
            static bool LegacyAlwaysFalse(uint _) => false;
            uint activated = AnalysisTables.CoordEnemyGhostMask | 0x1000u;
            if (LegacyAlwaysFalse(activated)) return "誤った実装の再現が真を返した（否定テストが効いていない）";
            return CoordRing.EnemyGhostActivated(activated) ? null : "本番の実装でも活性化を見落とした";
        });
    }

    private static void Display()
    {
        Console.WriteLine("[表示種]（人手で作った表。C# は写さずに引くだけ）");
        Check("項目が1つ以上ある", () =>
            FieldDisplay.Count > 0 ? null : "0項目。作成物を引けていない");
        Check("表示種の表と主リングの語が同じ数（別の方法で数え直す）", () =>
            Eq("項目", FieldDisplay.Count, TimelineDecode.RecordFields.Length));
        Check("横軸はround_framesの1本だけ（あちらのdocstringが明記）", () =>
        {
            var axis = FieldDisplay.NamesOf("AXIS");
            return axis.Count != 1 ? $"{axis.Count}本ある"
                 : Eq("語", axis[0], "round_frames");
        });
        Check("表に無い語はNONE", () => Eq("", FieldDisplay.Kind("そんな語は無い"), "NONE"));
        Check("表示倍率（ライフは /2、スコアは *10）", () =>
            Eq("life", FieldDisplay.Scale("p1_life_raw"), 0.5)
            ?? Eq("score", FieldDisplay.Scale("p2_score_mirror"), 10.0)
            ?? (FieldDisplay.Scale("p1_gauge") is null ? null : "倍率の無い語に倍率が付いた"));
        Check("1P/2Pの対を1つの系列名にまとめる", () =>
            Eq("p1_gauge", FieldDisplay.PairBase("p1_gauge"), "gauge")
            ?? Eq("internal_rank", FieldDisplay.PairBase("internal_rank"), "internal_rank"));
        Check("側の判定", () =>
            Eq("p1", FieldDisplay.SideOf("p1_gauge"), 1) ?? Eq("p2", FieldDisplay.SideOf("p2_gauge"), 2)
            ?? Eq("共通", FieldDisplay.SideOf("internal_rank"), 0));
    }

    /// <summary>誤った実装の再現: <c>\</c>を最後に置き換えるのでタブから作った<c>\t</c>の<c>\</c>がもう一度置き換わる。</summary>
    private static string LegacyEscapeWrongOrder(string text) =>
        text.Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\\", "\\\\");

    /// <summary>誤った実装の再現: リトルエンディアンの順で16進にする。</summary>
    private static string LegacyFloatBitsLittleEndian(double v) =>
        Convert.ToHexStringLower(BitConverter.GetBytes(v));

    /// <summary>誤った実装の再現: 整数も小数も<c>double</c>にする。</summary>
    private static string LegacyNumberAsDouble(string literal) =>
        double.Parse(literal, System.Globalization.CultureInfo.InvariantCulture)
              .ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>誤った実装の再現: 弾の<c>state</c>を下位3bitに絞らずに比べる。</summary>
    private static bool LegacyBulletAliveNoMask(uint state) => state != 0 && state != 6;

    /// <summary>検査用: 被弾窓の<c>hits</c>のJSONを作る。</summary>
    private static string Hits(params (int Side, string Trigger, long Seq)[] ev) =>
        "[" + string.Join(",", ev.Select(e =>
            $"{{\"seq\":{e.Seq},\"side\":{e.Side},\"trigger\":\"{e.Trigger}\"}}")) + "]";

    /// <summary><see cref="HitWindowIndex.PerSide"/>の検査。1本の被弾窓に両側の被弾が入っていれば側ごとに1件を返す。</summary>
    private static void HitWindowSides()
    {
        Console.WriteLine("[被弾窓の一覧]（1本の被弾窓に両側が入ったら、側ごとに1件）");
        Check("① 片側だけの被弾窓は1件（対象が生きていることのガード）", () =>
        {
            var got = HitWindowIndex.PerSide(Hits((1, "hit_kind", 10), (1, "life_raw", 11)));
            if (got.Count != 1) return $"件数{got.Count} ≠ 1";
            return Eq("側", got[0].Side, 1) ?? Eq("種別", got[0].Trigger, "hit_kind");
        });
        Check("② 1P→2Pの連続被弾は2件（両側が同じ被弾窓に入る形）", () =>
        {
            var got = HitWindowIndex.PerSide(Hits(
                (1, "life_raw", 10), (1, "hit_kind", 9),
                (2, "life_raw", 40), (2, "hit_kind", 39),
                (1, "life_raw", 70), (1, "hit_kind", 69)));
            if (got.Count != 2) return $"件数{got.Count} ≠ 2（側ごとに1件のはず）";
            return Eq("1件目の側", got[0].Side, 1) ?? Eq("2件目の側", got[1].Side, 2);
        });
        Check("③ 2Pが先なら2Pが先に出る（側の番号ではなく通し番号の順）", () =>
        {
            var got = HitWindowIndex.PerSide(Hits(
                (2, "hit_kind", 9), (1, "hit_kind", 39)));
            if (got.Count != 2) return $"件数{got.Count} ≠ 2";
            return Eq("1件目の側", got[0].Side, 2) ?? Eq("2件目の側", got[1].Side, 1);
        });
        Check("④ その側の先頭が詰みクイックでも、本当の被弾を種別に採る", () =>
        {
            var got = HitWindowIndex.PerSide(Hits(
                (1, "quick", 10), (1, "hit_kind", 30), (2, "quick", 50)));
            if (got.Count != 2) return $"件数{got.Count} ≠ 2";
            var p1 = got.First(x => x.Side == 1);
            var p2 = got.First(x => x.Side == 2);
            // 1Pは先に起きたクイック（10）ではなく被弾（30）になる
            return Eq("1Pの種別", p1.Trigger, "hit_kind") ?? Eq("1Pのseq", p1.Seq, 30L)
                   ?? Eq("2Pの種別", p2.Trigger, "quick");
        });
        Check("⑤ 読めないhitsは空（側を1に倒さない）", () =>
        {
            if (HitWindowIndex.PerSide("これはJSONではない").Count != 0) return "空でない";
            return HitWindowIndex.PerSide("").Count == 0 ? null : "空文字で空でない";
        });
    }

    /// <summary><see cref="HitWindowIndex.ForSession"/>の検査。画面が切り落とす所にしか起点がないサイドは一覧に出さない。</summary>
    /// <remarks>列の選び方と帯の計算まで通して見るので、一時的なLayer 0を実際に書いて読む。</remarks>
    private static void HitWindowShown()
    {
        Console.WriteLine("[被弾窓の一覧と画面の切り方]（決着の後で切り落とす所にしか起点がないサイドは出さない）");
        var dir = Directory.CreateTempSubdirectory("th09_analysis_selftest_").FullName;
        try
        {
            var path = Path.Combine(dir, "layer0.db");
            // マッチ1: 決着はtick 100で、切る位置はそこからVALID 71個先のtick 171
            // マッチ2: 決着がない
            // マッチ3: 被弾窓の中に前のラウンドの決着（tick 20）と次のラウンドの開始（tick 100）がある
            WriteShownSample(path, 1, t => new(Result: t >= 100 ? 1u : 0u, RoundFrames: t),
                             [(1, 100), (2, 250)], [(2, 250)], [(1, 100), (2, 171)], [(1, 100), (2, 172)]);
            WriteShownSample(path, 2, t => new(Result: 0, RoundFrames: t), [(1, 100), (2, 250)]);
            WriteShownSample(path, 3, t => new(Result: t is >= 20 and < 80 ? 1u : 0u,
                                               RoundFrames: t < 60 ? t : t < 140 ? 0 : t - 140,
                                               PlayersOff: t is >= 60 and < 100,
                                               Frozen: t is >= 100 and < 140),
                             [(1, 250)]);

            using var l0 = new AnalysisDb(path);
            string Listed(long sid) => string.Join(' ', HitWindowIndex.ForSession(l0, sid)
                .SelectMany(r => r.Windows)
                .OrderBy(w => w.WindowNo).ThenBy(w => w.Side)
                .Select(w => $"{w.WindowNo}:{w.Side}P"));

            Check("① 決着の後で切り落とす所の起点は出さず、切る位置ちょうどの起点は出す", () =>
                Eq("一覧", Listed(1), "0:1P 2:1P 2:2P 3:1P"));
            Check("② 決着がなければ全部出す（否定の側）", () => Eq("一覧", Listed(2), "0:1P 0:2P"));
            Check("③ ラウンドの開始より前の決着は画面が先に切り落とすので、後の起点は残る", () =>
                Eq("一覧", Listed(3), "0:1P"));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(dir, recursive: true);
        }
    }

    private readonly record struct ShownTick(uint Result, int RoundFrames,
                                             bool PlayersOff = false, bool Frozen = false);

    // 1マッチ400tickと、その先頭から300tickの被弾窓を書く。被弾窓は`windows`の1要素につき1本で、要素は起点（サイド, 先頭からのtick）の並び
    private static void WriteShownSample(string path, long sessionId, Func<int, ShownTick> at,
                                         params (int Side, int Tick)[][] windows)
    {
        const long first = 1000;
        string[] names = [.. HitWindowIndex.RoundOnlyFields
            .Concat(["result_state", "p1_hit_list_count", "p2_hit_list_count"])
            .Concat(FreezeSpans.Fields).Distinct(StringComparer.Ordinal)];
        uint Word(string name, int t)
        {
            var v = at(t);
            return name switch
            {
                "seq_begin" => (uint)(first + t),
                "flags" => v.PlayersOff ? ~(uint)AnalysisTables.FlagPlayersValid : uint.MaxValue,
                "round_frames" => (uint)v.RoundFrames,
                "result_state" => v.Result,
                "p1_hit_list_count" or "p2_hit_list_count" => v.Frozen ? 0u : 0x80000000u,
                _ => 0u,
            };
        }

        var mode = File.Exists(path) ? Layer0OpenMode.Append : Layer0OpenMode.Create;
        using var writer = Layer0Writer.Open(new(
            DbPath: path, Mode: mode, RecordVersion: 14,
            Fields: [.. names.Select((n, i) => new Layer0Writer.FieldSlot(n, i))], MaxSegmentTicks: 128));
        writer.BeginSession(sessionId);
        writer.Add([.. Enumerable.Range(0, 400).Select(t => names.Select(n => Word(n, t)).ToArray())]);
        writer.EndSession();
        var list = new ColumnList(["ex0_x"]);
        for (int w = 0; w < windows.Length; w++)
            writer.WriteHitWindow(sessionId, w, first,
                new Dictionary<string, uint[]>(StringComparer.Ordinal) { ["ex0_x"] = new uint[300] }, list,
                Hits([.. windows[w].Select(e => (e.Side, "life_raw", first + e.Tick))]), null, 0, 1, "rawf32-v1");
    }

    /// <summary><see cref="HitWindowIndex.RoundFor"/>の検査。被弾窓をどのラウンドに入れるかを見る。</summary>
    /// <remarks>起点（その側を代表する被弾）があるラウンドに入れる。なければ被弾窓の先頭があるラウンドに入れる。どちらもなければどこにも入れない。</remarks>
    private static void HitWindowRounds()
    {
        Console.WriteLine("[被弾窓のラウンド割り当て]（起点のあるラウンドを先に、無ければ頭のあるラウンド）");
        var one = new List<(long FirstSeq, long LastSeq)> { (100, 199) };
        var two = new List<(long FirstSeq, long LastSeq)> { (100, 199), (200, 299) };
        Check("① 頭が最初のラウンドより前で、起点が中なら、そのラウンドに載る", () =>
            Eq("ラウンド", HitWindowIndex.RoundFor(one, 120, 90), (int?)0));
        Check("② 頭が前のラウンドで、起点が今のラウンドなら、今のラウンドに載る", () =>
            Eq("ラウンド", HitWindowIndex.RoundFor(two, 210, 190), (int?)1));
        Check("③ 起点が外で、頭が中なら、頭のラウンドに載る（今載っている行が消えない）", () =>
            Eq("ラウンド", HitWindowIndex.RoundFor(one, 250, 150), (int?)0));
        Check("④ 起点も頭もどのラウンドにも無ければ載らない（幽霊はここで消える）", () =>
            Eq("ラウンド", HitWindowIndex.RoundFor(two, 50, 40), (int?)null)
            ?? Eq("ラウンドの隙間", HitWindowIndex.RoundFor(
                new List<(long FirstSeq, long LastSeq)> { (100, 199), (300, 399) }, 250, 240), (int?)null));
        Check("⑤ 起点が無く（側が読めない）、頭が中なら、頭のラウンドに載る", () =>
            Eq("ラウンド", HitWindowIndex.RoundFor(two, null, 250), (int?)1));
        Check("⑥ 既存の形（頭も起点も同じラウンド）は変わらない", () =>
            Eq("ラウンド", HitWindowIndex.RoundFor(two, 150, 140), (int?)0)
            ?? Eq("頭が境目の1番手前", HitWindowIndex.RoundFor(two, 200, 199), (int?)1));
        Check("⑦ 通し番号が読めていないラウンド（−1）には割り当てない", () =>
            Eq("ラウンド", HitWindowIndex.RoundFor(
                new List<(long FirstSeq, long LastSeq)> { (-1, -1), (100, 199) }, -1, -1), (int?)null)
            ?? Eq("読めるラウンド", HitWindowIndex.RoundFor(
                new List<(long FirstSeq, long LastSeq)> { (-1, -1), (100, 199) }, 150, 140), (int?)1));
    }

    private static void Negative()
    {
        Console.WriteLine("[否定]（誤った実装のコピーを置いて『誤った実装なら落ちる』ことを見る）");

        Check("誤った実装: 逃がす順を間違えると二重に逃がされる（本番の実装は正しい）", () =>
        {
            var legacy = LegacyEscapeWrongOrder("a\tb");
            var now = FeatureJson.Escape("a\tb");
            if (legacy == now) return "以前の実装でも同じ答えになった（否定テストが効いていない）";
            return Eq("本番の実装", now, "a\\tb");
        });
        Check("誤った実装: リトルエンディアンで出力すると 基準と揃わない（本番の実装は揃う）", () =>
        {
            var legacy = LegacyFloatBitsLittleEndian(1.0);
            var now = FeatureJson.Value.Float("1.0").Cells().Text;
            if (legacy == now) return "以前の実装でも同じ答えになった";
            return Eq("誤った実装", legacy, "000000000000f03f") ?? Eq("本番の実装", now, "3ff0000000000000");
        });
        Check("誤った実装: 全部doubleにすると0.0と0が同じになる（本番の実装は分かれる）", () =>
        {
            if (LegacyNumberAsDouble("0") != LegacyNumberAsDouble("0.0"))
                return "以前の実装でも分かれてしまった（否定テストが効いていない）";
            var a = FeatureJson.Value.Int("0").Cells();
            var b = FeatureJson.Value.Float("0.0").Cells();
            return a.Type == b.Type ? "本番の実装でも同じ型になった" : null;
        });
        Check("誤った実装: マスク無しだと由来つきの6が生きているに化ける（本番の実装は死んでいる）", () =>
        {
            uint state = 6u | (5u << 3);
            if (!LegacyBulletAliveNoMask(state)) return "以前の実装でも死んでいた（否定テストが効いていない）";
            return CoordRing.SlotIsAlive(AnalysisTables.CoordBaseP1Bullet, state)
                ? "本番の実装でも生きていることになった" : null;
        });
        Check("誤った実装: 大小を無視して並べると 基準のsorted() と変わる（本番の実装はOrdinal）", () =>
        {
            var legacy = KeyProbe.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            var map = KeyProbe.ToDictionary(k => k, _ => FeatureJson.Value.Int("0"), StringComparer.Ordinal);
            var now = FeatureJson.SortedKeys(map);
            return string.Join(",", legacy) == string.Join(",", now)
                ? "以前の実装でも同じ並びになった（否定テストが効いていない）" : null;
        });

        Check("入れ子は落とす（黙って平たくしない）", () =>
            Throws(() => FeatureJson.Parse("{\"a\":[1,2]}", "selftest")) ? null : "落ちなかった");
        Check("入れ子のオブジェクトも落とす", () =>
            Throws(() => FeatureJson.Parse("{\"a\":{\"b\":1}}", "selftest")) ? null : "落ちなかった");
        Check("オブジェクトでないJSONは落とす", () =>
            Throws(() => FeatureJson.Parse("[1,2]", "selftest")) ? null : "落ちなかった");
        Check("知らない語は落とす（既定値で黙って埋めない）", () =>
            Throws(() => TimelineDecode.SpecOf("p1_score")) ? null : "落ちなかった");
        Check("主リングに無い列を引いたら落ちる", () =>
            Throws(() => { var _ = MainColumns.Empty["p1_gauge"]; }) ? null : "落ちなかった");
        Check("欠測を数として読んだら落ちる（0で埋めない）", () =>
            Throws(() => { var _ = TickValue.Missing.AsDouble; }) ? null : "落ちなかった");
        Check("レーザー以外にlaser_column_namesを引いたら落ちる", () =>
            Throws(() => CoordRing.LaserCol(AnalysisTables.CoordBaseP1Bullet, 0)) ? null : "落ちなかった");
    }

    /// <summary>盤面の表示に使うクラスごとの自己検査を実行する。</summary>
    /// <remarks>1つのクラスの検査が0件なら不合格にする。検査を呼べていないことに気づくため。</remarks>
    private static void BoardLayers()
    {
        Console.WriteLine("[盤面の層]（層ごとのファイルが持つ検査をここで回す）");
        RunLayer("画面の語", BoardLabels.SelfTestCases());
        RunLayer("敵の実寸", EnemySize.SelfTestCases());
        RunLayer("無敵", PlayerInvincible.SelfTestCases());
        RunLayer("枠の占有区間", SlotSegments.SelfTestCases());
        RunLayer("弾の由来", BulletOrigin.SelfTestCases());
        RunLayer("レーザーの由来", LaserOrigin.SelfTestCases());
        RunLayer("自機ショット", PlayerShots.SelfTestCases());
        RunLayer("盤の幾何", BoardGeometry.SelfTestCases());
        RunLayer("弾消しリング", ClearRings.SelfTestCases());
        RunLayer("被弾の弾消しの点／ゲージ回復の予定", GaugeRecovery.SelfTestCases());
        RunLayer("撃破の爆風", EnemyBlasts.SelfTestCases());
        RunLayer("吸霊範囲", SpiritField.SelfTestCases());
        RunLayer("吸霊の形の語", SpiritShapeNames.SelfTestCases());
        RunLayer("ボスの攻撃名", BossAttacks.SelfTestCases());
        RunLayer("Exアタック", ExItems.SelfTestCases());
        RunLayer("落ちているアイテム", FallingItems.SelfTestCases());
        RunLayer("凍結の沈め・帯", FreezeSpans.SelfTestCases());
        RunLayer("カードアタックの事象", CardEvents.SelfTestCases());
        RunLayer("被弾窓の打ち切り", WindowCut.SelfTestCases());
        RunLayer("軌跡・候補・被弾の確定", HitCandidates.SelfTestCases());
        RunLayer("危険物リストの重なり（本物のリスト）", HazardList.SelfTestCases());
    }

    private static void RunLayer(string name, IEnumerable<(string Label, Func<string?> Body)> cases)
    {
        int n = 0;
        foreach (var (label, body) in cases) { Check(name + ": " + label, body); n++; }
        Check(name + "の検査が1件以上ある", () =>
            n > 0 ? null : "0件（繋がっていないか、中身が空）");
    }

    private static bool Throws(Action body)
    {
        try { body(); return false; }
        catch { return true; }
    }

    private static bool Throws(Func<object?> body)
    {
        try { body(); return false; }
        catch { return true; }
    }
}
