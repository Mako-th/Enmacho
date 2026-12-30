using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Analysis;
using TH09.Shell.Data;
using TH09.Shell.Navigation;

namespace TH09.Shell.ViewModels;

/// <summary>「数値の推移」に出す項目の順・名前・縦軸の範囲・グループの表と、値を文字にする処理。</summary>
/// <remarks>項目の名前はLayer 0の列の名前から<c>p1_</c>と<c>p2_</c>を除いたもの。検査（<c>test_timeline_view.py</c>）にも同じ表があるので変えるときは両方を直す。</remarks>
internal static class TrendTables
{
    /// <summary>左の一覧の折れ線の順。</summary>
    public static readonly string[] Order =
    [
        "life_raw", "gauge", "spell_points", "score_mirror", "current_combo",
        "charge", "enemy_total", "bullet_fairy", "bullet_rival",
        "internal_rank", "lily_counter",
    ];

    /// <summary><see cref="Order"/>での位置。ない項目は末尾に並べるために99を返す。</summary>
    public static int OrderIndex(string b)
    {
        int i = Array.IndexOf(Order, b);
        return i < 0 ? 99 : i;
    }

    /// <summary>最初から表示する折れ線。</summary>
    public static readonly string[] DefaultOn = ["life_raw", "gauge", "spell_points"];

    /// <summary>縦軸の範囲と基準線を固定する項目。<c>null</c>ならラウンドの最小値と最大値に合わせる。</summary>
    /// <remarks>基準線はゲームの中で効果が変わる値。範囲をラウンドごとに変えると同じ高さが別の値になり、しきい値に届いたかを見比べられない。</remarks>
    public static (double Lo, double Hi, (double V, string T)[] Marks)? Domain(string b) => b switch
    {
        // 100でゲージ1本。200以上でクイックカードアタックを使える
        "gauge" => (0.0, 400.0, [(100, "1本"), (200, "クイック可"), (300, "3本")]),
        // 10万・30万・50万を超えた瞬間に相手へボスを送る。999,990が上限
        "spell_points" => (0.0, 999990.0,
            [(100000, "10万"), (300000, "30万"), (500000, "50万"), (999990, "カンスト＝開花")]),
        // 画面での残りライフ。ゲームの中の値（0〜10）の半分
        "life_raw" => (0.0, 5.0, [(1, ""), (2, ""), (3, ""), (4, "")]),
        // ショットの長押しで溜めた量。単位はゲージと同じ
        "charge" => (0.0, 400.0, []),
        // 1Pと2Pで共通。大きいほど弾が出やすく、ゲージの回復とスペルポイントの増加が速い。実測の範囲は0〜22
        "internal_rank" => (0.0, 22.0, []),
        // 1Pと2Pで共通。10000を超えるとリリーホワイトが出て10000減る
        "lily_counter" => (0.0, 10000.0, [(10000, "リリー出現")]),
        _ => null,
    };

    /// <summary>左の一覧の折れ線のグループ。どこにもない項目は「その他」に入る。</summary>
    public static readonly (string Name, string[] Bases)[] SeriesGroups =
    [
        ("基本", ["life_raw", "gauge", "spell_points", "score_mirror", "current_combo", "charge"]),
        ("自サイドの敵", ["enemy_total", "enemy_fairy", "enemy_charge", "enemy_boss",
                      "c2_count", "c3_count", "boss_count", "boss_hp"]),
        ("弾", ["bullet_fairy", "bullet_rival"]),
        ("Ex / カード", ["ex_active", "ex_triggered",
                         "card_attack_level", "boss_card_attack_level"]),
        ("タイマー", ["zero_hit_timer", "invincible_timer", "combo_gauge_cur"]),
        ("CPU", ["cpu_dodge_mode", "cpu_quick_timer_cur", "cpu_stand_timer_cur", "cpu_charge_instruction"]),
        ("共通", ["internal_rank", "lily_counter", "hit_damage_base"]),
    ];

    private static readonly Dictionary<string, string> GroupIndex = BuildGroupIndex();

    private static Dictionary<string, string> BuildGroupIndex()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, bases) in SeriesGroups)
            foreach (var b in bases) map[b] = name;
        return map;
    }

    /// <summary>折れ線のグループの名前。表にない項目は消さずに「その他」に入れる。</summary>
    public static string GroupOf(string b) => GroupIndex.TryGetValue(b, out var g) ? g : "その他";

    /// <summary>グラフの外に出す値のグループ。画面にもこの順に出す。</summary>
    /// <remarks>
    /// <c>stage_index</c>は面（0始まり）。<c>rank_interval</c>は内部ランクが1上がるまでのフレーム数、<c>rank_max</c>は内部ランクの上限。
    /// <c>HideInMatch</c>が<c>true</c>のグループはMatchでは出さない。
    /// </remarks>
    public static readonly (string Name, string[] Fields, bool HideInMatch)[] LabelGroups =
    [
        ("試合", ["mode", "difficulty", "stage_index", "__duration__"], false),
        ("ランク", ["initial_rank", "rank_interval", "rank_max"], false),
        ("ステージ", ["field_id", "battle_bgm_id"], false),
        ("1P / 2P", ["p1_character", "p2_character", "p1_control", "p2_control",
                     "p1_cpu_level", "p2_cpu_level"], false),
        ("残機", ["p1_lives", "p2_lives"], true),
        ("最大", ["p1_max_combo", "p2_max_combo"], false),
        ("カード / ボス / リバサ", ["p1_spell_attacks", "p2_spell_attacks",
                                    "p1_boss_attacks", "p2_boss_attacks",
                                    "p1_boss_reversals", "p2_boss_reversals"], false),
        // 残機ボーナス（9面だけ）と合計だけを出す。ほかの内訳は回数やライフに決まった点を掛けた値で、上の項目から分かる
        ("クリアボーナス", ["clear_lives_bonus", "clear_total"], false),
        ("結果", ["p1_wins", "p2_wins", "result_winner", "pause_used"], false),
    ];

    /// <summary>画面に出さないクリアボーナスの内訳。「その他」に入らないように名前を挙げておく。</summary>
    public static readonly string[] DroppedClearBonus =
    [
        "clear_life_bonus", "clear_max_combo_bonus", "clear_spell_bonus",
        "clear_boss_bonus", "clear_reversal_bonus",
    ];

    /// <summary>Matchでは出さない項目。Matchには面と残機がなく、<c>stage_index</c>は9のまま変わらない。残機ボーナスも入らない。クリアボーナスの合計は勝った側に入るので出す。</summary>
    public static readonly HashSet<string> HideInMatch = BuildHideInMatch();

    private static HashSet<string> BuildHideInMatch()
    {
        var s = new HashSet<string>(StringComparer.Ordinal)
        {
            "stage_index", "p1_lives", "p2_lives", "clear_lives_bonus",
        };
        foreach (var n in DroppedClearBonus) s.Add(n);
        foreach (var (_n, fields, hide) in LabelGroups)
            if (hide) foreach (var f in fields) s.Add(f);
        return s;
    }

    /// <summary>サイドまで含めた日本語の名前（<c>1P ゲージ</c>）。</summary>
    public static string SeriesLabel(string name, string b)
    {
        string ja = SeriesNameKey(b);
        int side = FieldDisplay.SideOf(name);
        return side == 0 ? ja : side.ToString(CultureInfo.InvariantCulture) + "P " + ja;
    }

    /// <summary>サイドを除いた日本語の名前。翻訳表の鍵になる。</summary>
    public static string SeriesNameKey(string b) => SeriesJa.TryGetValue(b, out var v) ? v : b;

    /// <summary>項目の名前を画面の言語に訳す。</summary>
    /// <remarks>「スコア」は文の中と見出しで英語の大文字と小文字が違うので見出し用の訳を使う。</remarks>
    public static string SeriesName(string nameKey)
        => nameKey == "スコア" ? L.T(nameKey, ctx: "column") : L.T(nameKey);

    /// <summary><see cref="Domain"/>の基準線の名前を画面の言語に訳す。</summary>
    public static string MarkText(string ja) => L.T(ja);

    /// <summary>帯とマーカーの名前を画面の言語に訳す。</summary>
    /// <remarks><c>TH09.Analysis</c>は<c>1Pサイドのボス</c>のような日本語の名前を作る。先頭の数字を外した<c>{0}Pサイドのボス</c>を翻訳表の鍵にする。</remarks>
    public static string SideText(string name, int side)
    {
        string head = side.ToString(CultureInfo.InvariantCulture) + "P";
        return side != 0 && name.StartsWith(head, StringComparison.Ordinal)
            ? L.T("{0}P" + name[head.Length..], side)
            : L.T(name);
    }

    /// <summary>帯とマーカーの鍵（<c>boss_1</c>）からサイドの番号を除いたもの。1Pと2Pを1行にまとめる鍵になる。</summary>
    public static string KeyStem(string key)
        => key.EndsWith("_1", StringComparison.Ordinal) || key.EndsWith("_2", StringComparison.Ordinal) ? key[..^2] : key;

    /// <summary>帯とマーカーのサイドを除いた短い名前。</summary>
    /// <param name="fallback">知らない鍵のときに返す名前。</param>
    public static string ShortName(string key, string fallback) => KeyStem(key) switch
    {
        "boss" => L.T("ボス"),
        "c2_count" => "C2",
        "c3_count" => "C3",
        "cpu" => L.T("CPU状態"),
        "inv" => L.T("無敵"),
        "hit" => L.T("被弾"),
        "spell_attacks" => L.T("カードアタック"),
        "boss_attacks" => L.T("ボスアタック"),
        "boss_reversals" => L.T("リバーサル"),
        "ex_triggered" => L.T("Ex発動"),
        _ => fallback,
    };

    /// <summary>グラフの下に描く帯のサイドの見出し。</summary>
    public static string SideTitle(int side) => side == 0 ? L.T("共通") : L.T("{0}Pサイド", side);

    /// <summary>折れ線の日本語の名前。表にない項目は元の名前のまま出す。</summary>
    /// <remarks>
    /// 名前だけでは分からない値:
    /// <c>zero_hit_timer</c>: 最後にHitを出してからのフレーム数。Hitを出すと0に戻る
    /// <c>combo_gauge_cur</c>: コンボが切れるまでの残り
    /// <c>card_attack_level</c>・<c>boss_card_attack_level</c>: カードアタックとボスの強さ。試合中に上がる
    /// <c>cpu_dodge_mode</c>: 0 = 詰みクイック、1 = 詰み被弾、3 = 棒立ち
    /// <c>cpu_charge_instruction</c>: CPUが次に使うカードアタックのゲージ量（100〜400）
    /// <c>cpu_quick_timer_cur</c>: 動いている間は毎フレーム増え、しきい値に達するとCPUの回避モードが詰みクイックから詰み被弾に変わる
    /// <c>cpu_stand_timer_cur</c>: 詰みクイックが終わった後に毎フレーム増え、しきい値に達すると棒立ちに変わる
    /// </remarks>
    public static readonly Dictionary<string, string> SeriesJa = new(StringComparer.Ordinal)
    {
        ["life_raw"] = "ライフ", ["gauge"] = "ゲージ", ["spell_points"] = "スペルポイント",
        ["score_mirror"] = "スコア", ["current_combo"] = "コンボ", ["charge"] = "溜め量",
        ["enemy_total"] = "自サイドの敵数", ["bullet_fairy"] = "弾幕系の弾数",
        ["bullet_rival"] = "その他攻撃の弾数", ["internal_rank"] = "内部ランク",
        ["lily_counter"] = "リリーカウンタ", ["enemy_fairy"] = "自サイドの妖精",
        ["enemy_boss"] = "自サイドのボス扱い数", ["enemy_charge"] = "自サイドの幽霊",
        ["boss_hp"] = "ボスHP", ["ex_active"] = "Ex発生中", ["ex_triggered"] = "Ex発動",
        ["combo_gauge_cur"] = "コンボゲージ", ["zero_hit_timer"] = "ノーヒット継続時間",
        ["card_attack_level"] = "カードLv", ["boss_card_attack_level"] = "ボスカードLv",
        ["invincible_timer"] = "無敵時間", ["enemy_class_counts"] = "自サイドの内訳（パック）",
        ["cpu_dodge_mode"] = "CPU回避モード", ["cpu_quick_timer_cur"] = "CPUクイックTimer",
        ["cpu_stand_timer_cur"] = "CPU棒立ちTimer",
        ["cpu_charge_instruction"] = "CPU溜め指示", ["hit_damage_base"] = "被弾ダメージ段位",
        ["player_state"] = "自機状態",
        ["c2_count"] = "自サイドのC2", ["c3_count"] = "自サイドのC3",
        ["boss_count"] = "自サイドのボス",
    };

    /// <summary>ステージの名前。<c>field_id</c>の順。同じ名前のステージが2つずつあるのは誤りではない。</summary>
    public static readonly string[] Fields =
    [
        "迷いの竹林", "幻草原", "白玉楼階段", "永遠亭", "霧の湖", "幽明結界",
        "妖怪獣道", "迷いの竹林", "太陽の畑", "大蝦蟇の池", "無名の丘", "再思の道",
        "無縁塚", "太陽の畑", "無名の丘", "無縁塚",
    ];

    /// <summary>BGMの名前。<c>battle_bgm_id</c>の順。</summary>
    public static readonly string[] Bgms =
    [
        "春色小径 ～ Colorful Path", "オリエンタルダークフライト", "フラワリングナイト",
        "東方妖々夢 ～ Ancient Temple", "狂気の瞳 ～ Invisible Full Moon",
        "おてんば恋娘の冒険", "幽霊楽団 ～ Phantom Ensemble",
        "もう歌しか聞こえない ～ Flower Mix", "お宇佐さまの素い幡",
        "今昔幻想郷 ～ Flower Land", "風神少女 (Short Version)",
        "ポイズンボディ ～ Forsaken Doll", "彼岸帰航 ～ Riverside View",
        "六十年目の東方裁判 ～ Fate of Sixty Years",
    ];

    /// <summary>秒を<c>m:ss.s</c>の文字にする。先に0.1秒単位に丸めてから分と秒に分ける。逆にすると59.95秒以上が<c>0:60.0</c>になる。</summary>
    public static string Mmss(double sec)
    {
        double s = TimelineViewModel.Tidy(Math.Max(0.0, sec), 1);
        int m = (int)(s / 60);
        return m.ToString(CultureInfo.InvariantCulture) + ":"
               + (s - m * 60).ToString("00.0", CultureInfo.InvariantCulture);
    }

    /// <summary>グラフの外に出す値1つを、画面の言語の見出しと文字にする。</summary>
    public static KvRow LabelText(string name, TimelineLabel label)
    {
        var v = label.Value;
        string who = name.StartsWith("p1_", StringComparison.Ordinal) ? "1P" : "2P";
        if (name == "__duration__") return new(L.T("対戦時間"), Mmss(v.AsDouble));
        if (name == "initial_rank") return new(L.T("初期ランク"), Num(v));
        if (name is "p1_character" or "p2_character")
            return new(who, Pick(ReplayLabels.Characters, v));
        if (name == "mode") return new(L.T("モード"), Pick(ReplayLabels.Modes, v));
        if (name == "difficulty") return new(L.T("難易度"), Pick(ReplayLabels.Difficulties, v));
        if (name is "p1_control" or "p2_control")
            return new(L.T("{0}操作", who), !v.IsMissing && v.AsLong == 1 ? "CPU" : L.T("人間"));
        if (name == "pause_used")
            return new(L.T("ポーズ"), !v.IsMissing && v.AsLong != 0 ? L.T("使用") : L.T("なし"));
        if (name == "field_id") return new(L.T("ステージ"), Pick(Fields, v));
        if (name == "battle_bgm_id") return new("BGM", Pick(Bgms, v));
        // stage_indexは0始まり
        if (name == "stage_index")
            return new(L.T("面"), v.IsMissing ? ReplayFormat.Missing
                                  : (v.AsLong + 1).ToString(CultureInfo.InvariantCulture) + " / 9");
        if (name == "result_winner")
            return new(L.T("勝者"), !v.IsMissing && v.AsLong is 1 or 2
                                    ? v.AsLong.ToString(CultureInfo.InvariantCulture) + "P" : "—");
        if (name is "p1_wins" or "p2_wins") return new(L.T("{0}取得R", who), Num(v));
        if (name == "rank_interval") return new(L.T("ランク上昇間隔"), Num(v));
        if (name == "rank_max") return new(L.T("ランク上限"), Num(v));
        if (name is "p1_cpu_level" or "p2_cpu_level") return new(who + " CPU Lv", Num(v));
        if (name == "clear_total") return new(L.T("クリアボーナス"), Comma(v));
        if (name == "clear_lives_bonus") return new(L.T("残機ボーナス"), Comma(v));
        if (name.StartsWith("clear_", StringComparison.Ordinal))
            return new(L.T("ボーナス {0}", name["clear_".Length..]), Comma(v));
        foreach (var (suf, ja) in CounterSuffixes)
        {
            if (!name.EndsWith(suf, StringComparison.Ordinal)) continue;
            // マッチの通算で数える項目。このラウンドの回数を出して通算を添える
            if (label.IsCumulative)
                return new(who + " " + L.T(ja), L.T("{0}回（通算{1}）", label.RoundDelta!.Value, label.Total!.Value));
            return new(who + " " + L.T(ja), Comma(v));
        }
        if (name is "p1_lives" or "p2_lives") return new(L.T("{0}残機", who), G(v));
        return new(name, v.Kind == TickKind.Float ? G(v) : Num(v));
    }

    /// <summary>回数などの項目の名前の末尾と日本語の名前。<c>p1_</c>と<c>p2_</c>の両方に使う。</summary>
    public static readonly (string Suffix, string Ja)[] CounterSuffixes =
    [
        ("_max_combo", "最大コンボ"),
        ("_spell_attacks", "カードアタック"),
        ("_boss_attacks", "ボスアタック"),
        ("_boss_reversals", "リバーサル"),
    ];

    private static string Pick(string[] table, TickValue v)
    {
        if (v.IsMissing) return ReplayFormat.Missing;
        long i = v.AsLong;
        // 表にない番号は番号のまま出す
        return i >= 0 && i < table.Length ? table[i] : i.ToString(CultureInfo.InvariantCulture);
    }

    private static string Num(TickValue v) => v.IsMissing ? ReplayFormat.Missing
        : v.Kind == TickKind.Float ? G(v) : v.AsLong.ToString(CultureInfo.InvariantCulture);

    private static string Comma(TickValue v) => v.IsMissing ? ReplayFormat.Missing
        : ((long)v.AsDouble).ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>有効数字6桁の文字にする。末尾の0は付けない。</summary>
    private static string G(TickValue v) => v.IsMissing ? ReplayFormat.Missing
        : v.AsDouble.ToString("G6", CultureInfo.InvariantCulture);
}
