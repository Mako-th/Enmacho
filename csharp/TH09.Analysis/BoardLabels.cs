using System.Globalization;
namespace TH09.Analysis;

/// <summary>画面に出す日本語の名前。敵の分類の名前と、C2・C3の名前がある。</summary>
/// <remarks>表を持つ<c>AnalysisTables</c>は<c>internal</c>なので画面（<c>TH09.Shell</c>）はこのクラスから名前を取得する。</remarks>
public static class BoardLabels
{
    private static readonly Dictionary<string, string> Enemy = Load(AnalysisTables.EnemyJaPacked);
    private static readonly Dictionary<string, string> FairyKind = Load(AnalysisTables.FairyKindJaPacked);
    private static readonly Dictionary<string, string> CardLevel = Load(AnalysisTables.CardLevelJaPacked);

    private static Dictionary<string, string> Load(string packed) =>
        Packed.Map(packed, "語の表", s => s, s => s);

    /// <summary>表の行数。0なら表を読めていない。</summary>
    public static int EnemyCount => Enemy.Count;
    public static int CardLevelCount => CardLevel.Count;

    /// <summary>敵の分類の日本語名。<c>null</c>なら空文字、表にない分類ならそのまま返す。</summary>
    /// <remarks>表にない分類まで空文字にすると表への足し忘れに気づけない。</remarks>
    public static string EnemyJa(string? cls) =>
        cls is not null && Enemy.TryGetValue(cls, out var ja) ? ja : (cls ?? "");

    /// <summary>敵の日本語名。妖精は種類の名前（青妖精など）にする。種類を読めないか表にない番号なら<see cref="EnemyJa(string?)"/>と同じ名前になる。</summary>
    /// <param name="kindIndex">妖精の種類の番号（<see cref="BoardItem.KindIndex"/>）。</param>
    public static string EnemyJa(string? cls, int? kindIndex) =>
        cls == AnalysisTables.EnemyClassFairy && kindIndex is int k
        && FairyKind.TryGetValue(k.ToString(CultureInfo.InvariantCulture), out var ja)
            ? ja : EnemyJa(cls);

    /// <summary>C2 / C3の画面に出す名前。レベルが決まらなければ<c>null</c>。</summary>
    /// <remarks>呼び出し側は<c>null</c>なら分類の名前（<c>C2/C3</c>）を出す。どちらか分からないことがその名前で伝わるので「不明」という名前は用意しない。</remarks>
    public static string? CardLevelJa(int? level) =>
        level is not null
        && CardLevel.TryGetValue(level.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                                 out var ja)
            ? ja : null;

    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ($"母数（敵の分類{EnemyCount} / C2・C3 {CardLevelCount}）", () =>
            EnemyCount > 0 && CardLevelCount > 0 ? null : "0件。作成物を引けていない");
        yield return ("分類の表が、分類の語の全部を覆っている", () =>
        {
            string[] all = [AnalysisTables.EnemyClassFairy, AnalysisTables.EnemyClassGhost,
                            AnalysisTables.EnemyClassLily, AnalysisTables.EnemyClassBoss,
                            AnalysisTables.EnemyClassC2C3, AnalysisTables.EnemyClassOther];
            var miss = all.Where(x => EnemyJa(x) == x).ToList();
            return miss.Count == 0 ? null : "日本語が無い分類: " + string.Join(",", miss);
        });
        yield return ("表に無い鍵は鍵をそのまま返す（黙って空にしない）", () =>
            EnemyJa("no_such_class") == "no_such_class" ? null : "空になった");
        yield return ("nullは空文字（落ちない）", () =>
            EnemyJa(null) == "" ? null : "nullで落ちるか別の答えになる");
        yield return ("妖精は種類の名前になり、種類を読めない妖精と、妖精でない敵は分類の名前のまま", () =>
        {
            string fairy = AnalysisTables.EnemyClassFairy, ghost = AnalysisTables.EnemyClassGhost;
            var got = string.Join(",", Enumerable.Range(0, 4).Select(k => EnemyJa(fairy, k)));
            if (got != "青妖精,赤妖精,緑妖精,ひまわり妖精") return got;
            if (EnemyJa(fairy, null) != "妖精" || EnemyJa(fairy, 9) != "妖精") return "読めない番号で種類の名前が出た";
            // 幽霊のzEnemy+0x3368は妖精の種類の番号ではない
            return EnemyJa(ghost, 2) == "幽霊" ? null : "幽霊に妖精の種類の名前が付いた";
        });
        yield return ("C2 / C3の語が引ける", () =>
            CardLevelJa(2) is not null && CardLevelJa(3) is not null ? null : "引けない");
        yield return ("決まらないレベルはnull（『不明』という語を足さない）", () =>
            CardLevelJa(null) is null && CardLevelJa(4) is null ? null : "nullにならない");
    }
}

/// <summary>盤面を描くときに使う数値。</summary>
/// <remarks>値を持つ<c>AnalysisTables</c>は<c>internal</c>なので画面（<c>TH09.Shell</c>）はこのクラスから値を取得する。</remarks>
public static class BoardGeometry
{
    /// <summary>盤面の座標の範囲。自機が動ける範囲と同じ。</summary>
    /// <remarks>原点は盤の上辺の中央で、yは下に行くほど大きい。</remarks>
    public static double FieldX0 => AnalysisTables.FieldX0;
    public static double FieldX1 => AnalysisTables.FieldX1;
    public static double FieldY0 => AnalysisTables.FieldY0;
    public static double FieldY1 => AnalysisTables.FieldY1;

    /// <summary>サイドにボスがいるときの<c>pN_boss_type</c>の値。</summary>
    /// <remarks>
    /// <c>pN_boss_type</c>の値は次のとおり。
    /// 0 = いない
    /// 1 = C2
    /// 2 = C3
    /// 3 = ボス
    /// 敵ごとの<c>enemy_cat</c>（<c>zEnemy+0x3380</c>のbit10〜11）も1〜3は同じ意味だが0は「通常の敵」になる。
    /// </remarks>
    public static int BossTypeBoss => AnalysisTables.BossTypeBoss;

    /// <summary>C1のショットを描くときに側の色から下げる明度。</summary>
    /// <remarks>通常のショットは側の色のまま描く。C1かどうか分からないショットは明度ではなく彩度を変えて描く。</remarks>
    public static double ShotC1LDrop => AnalysisTables.ShotC1LDrop;

    /// <summary>レーザーの<c>width</c>に掛けると当たり判定の半幅になる係数。</summary>
    public static double LaserHalfFactor => AnalysisTables.LaserHalfFactor;

    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ("盤の広さが0でない（母数）", () =>
            FieldX1 > FieldX0 && FieldY1 > FieldY0 ? null
            : $"広さが取れていない: x[{FieldX0},{FieldX1}] y[{FieldY0},{FieldY1}]");
        yield return ("盤は横より縦が長い（軸の取り違えの見張り）", () =>
            FieldY1 - FieldY0 > FieldX1 - FieldX0 ? null : "縦横が入れ替わっている");
        yield return ("レーザーの係数が0でも1でもない（母数）", () =>
            LaserHalfFactor > 0 && LaserHalfFactor < 1 ? null
            : $"係数が{LaserHalfFactor}。0なら幅が消え、1なら全幅を半幅と読んでいる");
        // 表の値が変わったことに気づくための検査。通っても盤の範囲が正しい証拠にはならない
        yield return ("釘付け: 原本が動いたら落ちる（否定テストではない）", () =>
        {
            // 表とは別に書いた値
            const double legacyX0 = -136.0, legacyX1 = 136.0, legacyY0 = 16.0, legacyY1 = 432.0;
            const double legacyLaser = 0.25;
            if (legacyX0 != FieldX0 || legacyX1 != FieldX1
                || legacyY0 != FieldY0 || legacyY1 != FieldY1)
                return "盤の広さがコピーと違います。原本が変わった場合は、この検査の値も一緒に見直してください。";
            return legacyLaser == LaserHalfFactor ? null
                : "レーザーの係数がコピーと違います。原本が変わった場合は、この検査の値も一緒に見直してください。";
        });
    }
}

/// <summary>吸霊範囲の形の名前。</summary>
/// <remarks>画面（<c>TH09.Shell</c>）は<c>SpiritShape.Name</c>をこのクラスの名前と比べて形を描き分ける。名前を持つ<c>AnalysisTables</c>は<c>internal</c>なので画面からは使えない。</remarks>
public static class SpiritShapeNames
{
    public static string Circle => AnalysisTables.SpiritShapeCircle;
    public static string CircleUp => AnalysisTables.SpiritShapeCircleUp;
    public static string BandV => AnalysisTables.SpiritShapeBandV;
    public static string BandH => AnalysisTables.SpiritShapeBandH;
    public static string Cross => AnalysisTables.SpiritShapeCross;
    public static string Fan => AnalysisTables.SpiritShapeFan;
    public static string ConeUp => AnalysisTables.SpiritShapeConeUp;
    public static string Lens => AnalysisTables.SpiritShapeLens;
    public static string Flower => AnalysisTables.SpiritShapeFlower;
    public static string Star => AnalysisTables.SpiritShapeStar;

    /// <summary>すべての形。画面がどの形にも対応しているかを検査で調べるのに使う。</summary>
    public static IReadOnlyList<string> All =>
        [Circle, CircleUp, BandV, BandH, Cross, Fan, ConeUp, Lens, Flower, Star];

    /// <summary>形の名前と画面に出す日本語。</summary>
    /// <remarks>日本語は利用者が指定した文言なので言い換えない。</remarks>
    private static readonly Dictionary<string, string> ShapeJa = new(StringComparer.Ordinal)
    {
        [AnalysisTables.SpiritShapeCircle] = "円（自機中心）",
        [AnalysisTables.SpiritShapeCircleUp] = "円（自機上部）",
        [AnalysisTables.SpiritShapeBandV] = "上下無限",
        [AnalysisTables.SpiritShapeBandH] = "左右無限",
        [AnalysisTables.SpiritShapeCross] = "十字",
        [AnalysisTables.SpiritShapeFan] = "扇",
        [AnalysisTables.SpiritShapeConeUp] = "上方コーン",
        [AnalysisTables.SpiritShapeLens] = "レンズ",
        [AnalysisTables.SpiritShapeFlower] = "花",
        [AnalysisTables.SpiritShapeStar] = "星",
    };

    /// <summary>形の日本語名。<c>null</c>なら空文字、表にない名前ならそのまま返す。</summary>
    public static string Ja(string? name) =>
        name is not null && ShapeJa.TryGetValue(name, out var ja) ? ja : (name ?? "");

    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ($"形の語が{All.Count}種そろっている（母数）", () =>
            All.Count > 0 && All.All(x => !string.IsNullOrEmpty(x)) ? null : "空の語がある");
        yield return ("語が重複していない（別の形が同じ文字にならない）", () =>
            All.Distinct(StringComparer.Ordinal).Count() == All.Count ? null
            : "重複: " + string.Join(",", All.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key)));
        yield return ("表に居る全キャラの形が、この一覧に入っている", () =>
        {
            var miss = SpiritField.Chars.Select(c => SpiritField.Of(c)!.Name)
                                        .Distinct(StringComparer.Ordinal)
                                        .Where(n => !All.Contains(n, StringComparer.Ordinal)).ToList();
            return miss.Count == 0 ? null : "一覧に無い形: " + string.Join(",", miss);
        });
        yield return ($"日本語の語が10種そろっている（母数{ShapeJa.Count}）", () =>
            ShapeJa.Count == All.Count ? null
            : $"{ShapeJa.Count}語しかない（形は{All.Count}種）");
        yield return ("指定どおりの語が引ける（言い換えていないか）", () =>
        {
            // 利用者が指定した文言
            (string Key, string Want)[] want =
            [
                (Circle, "円（自機中心）"), (CircleUp, "円（自機上部）"),
                (BandV, "上下無限"), (BandH, "左右無限"), (Cross, "十字"),
                (Fan, "扇"), (ConeUp, "上方コーン"), (Lens, "レンズ"),
                (Flower, "花"), (Star, "星"),
            ];
            var bad = want.Where(w => Ja(w.Key) != w.Want).ToList();
            return bad.Count == 0 ? null
                : "食い違い: " + string.Join(",", bad.Select(b => $"{b.Key}→{Ja(b.Key)}"));
        });
        // 表から1つでも抜けると画面に英語の名前がそのまま出る
        yield return ("全10種が日本語で引ける（英語キーが画面へ漏れない）", () =>
        {
            var raw = All.Where(k => Ja(k) == k).ToList();
            return raw.Count == 0 ? null
                : "日本語が無く鍵のまま出る形: " + string.Join(",", raw);
        });
        yield return ("表に無い鍵は鍵をそのまま返す（落ちない。新しい形が増えたときの受け）", () =>
            Ja("shape_that_does_not_exist") == "shape_that_does_not_exist" ? null
            : "知らない鍵で落ちるか別の答えになる");
        yield return ("nullは空文字（落ちない）", () =>
            Ja(null) == "" ? null : "nullで落ちるか別の答えになる");
    }
}

/// <summary>ボスの攻撃の名前。<c>project_material_documents/boss_attack_table.json</c>から作った表を使う。</summary>
/// <remarks>
/// 弾の色はボスの攻撃ごとに変わる。凡例に攻撃の名前を出さないと同じ名前の行が並んで重複しているように見える。
/// 攻撃はボスが実行中の敵スクリプトの番号（sub）で見分ける。攻撃ではないsub（移動・待機）・表にないsub・読めないsubでは<see cref="NameOf"/>が<c>null</c>を返す。
/// </remarks>
public static class BossAttacks
{
    private static readonly Dictionary<(int Char, int Sub), string> Names = LoadNames();

    private static Dictionary<(int, int), string> LoadNames()
    {
        var map = new Dictionary<(int, int), string>();
        foreach (var f in Packed.Rows(AnalysisTables.BossAttackNamesPacked, 3, nameof(AnalysisTables.BossAttackNamesPacked)))
        {
            map[(int.Parse(f[0], CultureInfo.InvariantCulture),
                 int.Parse(f[1], CultureInfo.InvariantCulture))] = f[2];
        }
        return map;
    }

    public static int NameCount => Names.Count;

    /// <summary>キャラIDとsubから攻撃の名前を返す。分からなければ<c>null</c>。</summary>
    public static string? NameOf(int? charId, int? sub) =>
        charId is not null && sub is not null
        && Names.TryGetValue((charId.Value, sub.Value), out var v) ? v : null;

    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ($"母数（攻撃名{NameCount}）", () => NameCount > 0 ? null : "0件。作成物を引けていない");
        yield return ("攻撃名が空の行が1つも無い（載せない決まり）", () =>
            Names.Values.All(v => !string.IsNullOrWhiteSpace(v)) ? null : "空の攻撃名がある");
        yield return ("知らない組み合わせはnull（推測で作らない）", () =>
            NameOf(0, 999) is null && NameOf(99, 3) is null ? null : "名前を作っている");
        yield return ("nullを渡しても落ちない", () =>
            NameOf(null, 3) is null && NameOf(0, null) is null
            ? null : "nullで落ちるか別の答えになる");
    }
}
