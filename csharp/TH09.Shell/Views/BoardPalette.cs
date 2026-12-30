using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using TH09.Analysis;
using TH09.Shell.ViewModels;

namespace TH09.Shell.Views;

// 盤面の色と描画の寸法・濃さ。
// 色の要素ごとに役割を分ける: 色相 = 種類（段や群）、彩度 = 目立つ順、明度 = 同じ段の中の枝分かれ、濃さ = 消せる弾や層ごとの重なり
// 段 = TierOrderに並べた分類（ボス・Ex・カードなど）、群 = PaletteRowsにあるそれ以外の分類（妖精など）
// 段と群の色はPaletteRowsの値からOKLChの式で計算する。

/// <summary>盤面の色一式（テーマごとに1つ）と描画の寸法・濃さの定数。</summary>
internal sealed class BoardPalette
{
    // 自機の位置を示す輪の半径（画素）。判定と関係ない目印なので盤面を拡大しても変えない
    public const double SelfRingPx = 11;
    // 太くすると判定に見えるので細くする
    public const double SelfRingW = 1.4;
    // 自機の四角より目立たないように薄くする
    public const double SelfRingA = 0.55;

    // 無敵の自機の四角の濃さと2本目の輪までの間隔（画素）。四角は判定の実寸なので大きさでは示さない
    public const double SelfInvA = 0.35;
    public const double InvRingGap = 4;

    // 自機の下敷きが自機の外側へ広がる幅（画素）
    public const double SelfMatPx = 3;
    // 当たり判定のない敵と大きさが分からない敵を示す四角の、幅の半分（画素）。実寸ではない
    public const double EnemyMarkPx = 4;
    // 致死でないレーザーの線の太さ（画素）。判定の幅がないので固定
    public const double DeadLaserPx = 1;
    // 致死のレーザーの濃さ（当たったものとそれ以外）。色の違いだけでは見分けにくい被弾窓があるので濃さも変える
    public const double LaserHitA = 0.95, LaserFoeA = 0.5;

    // 消せる弾（白弾）の濃さの倍率。色は変えないので凡例の色見本と一致する
    public const double ErasableAlpha = 0.45;

    // 当たり判定のない敵の塗りの濃さ。小さい四角を見つけやすくするための塗りで、当たらないことは点線で示す
    public const double EnemyNoHitFillA = 0.13;

    // 当たらない物と確定でない物に使う点線の刻み。線種は実線とこの点線の2つだけにする
    public static readonly double[] ClearRingDash = [5, 4];

    // 当たった物や候補に付ける輪の破線の刻み
    public static readonly double[] MarkRingDash = [2, 3];
    // 輪の太さ（画素）。太くすると判定に見えるので細くする
    public const double MarkRingW = 1;
    // 輪の最小の半径と塗りの四隅からの間隔（画素）。塗りの中に入ると判定の大きさに見えるので必ず外側に出す
    public const double MarkRingMinR = 7, MarkRingPad = 3;

    // レーザーの幅の値に掛けて判定の半幅にする係数
    public static double LaserHalfFactor => TH09.Analysis.BoardGeometry.LaserHalfFactor;

    // ===== 層ごとの太さと濃さ =====
    // 濃さはどのテーマでも同じにし、テーマの違いは色で付ける。

    // 弾消しリング。最大444.5ドットあり盤より大きいので塗りをExより薄くする
    public const double ClearRingW = 2.6, ClearRingFillA = 0.05, ClearRingLineA = 0.85;

    // 爆風。最大94.5ドットでリングより小さいので塗りをリングより濃くしてよい。Exよりは薄くする
    public const double BlastW = 1.2, BlastFillA = 0.08, BlastLineA = 0.7;

    // 自機ショット。C1をほかの2倍の濃さにする。差を広げるときはShotAを下げる。ShotAC1を上げると重なった所が濃くなりすぎる。
    // C1か分からないショットもShotAで描く。濃くすると「C1だった」と見えるため。
    public const double ShotAC1 = 0.30, ShotA = 0.15;

    // 吸霊範囲。最大640ドットと広いので縁も塗りもいちばん目立たないようにする
    public const double SpiritW = 1.0, SpiritFillA = 0.035, SpiritLineA = 0.5;
    // 上方コーンを近似する多角形の段数。盤の高さ480ドットで20ドットごとになる
    public const int SpiritConeSteps = 24;

    // Exの塗りと縁の濃さ。ExEffectFillAは効果だけのEx（毒霧と弾幕裁判）、ExHitLineAは当たったExに使う
    public const double ExEffectFillA = 0.11, ExArmFillA = 0.28;
    public const double ExArmLineA = 0.9, ExHitLineA = 0.95;
    // いま判定がないExを示す十字の、中心から端までの長さ（画素）。実寸ではない
    public const double ExCrossPx = 5;
    // 十字の濃さ。判定を持たない種類のExは濃く、判定を持つ種類は薄くする。
    // 薄い方は判定が出ていない時間と値が読めなかったtickの両方に使う。
    public const double ExCrossDarkA = 0.9, ExCrossFaintA = 0.35;
    /// <summary>十字の濃さ。</summary>
    /// <param name="hasHitbox">判定を持つ種類のExか。いま判定が出ているかではない。</param>
    public static double ExCrossAlpha(bool hasHitbox) => hasHitbox ? ExCrossFaintA : ExCrossDarkA;

    // 軌跡の線の太さ（画素）。確定・推定・候補で太さを変えると判定の大きさと紛らわしいので濃さで分ける
    public const double TrailW = 1.4;
    public static readonly double[] TrailDot = [1, 3];
    public const double TrailAFixed = 0.85, TrailAEst = 0.68, TrailACand = 0.5;
    // 被弾の位置を示す×の、中心から端までの縦と横の長さ（画素）
    public const double HitXPx = 5;

    // 盤面の文字の大きさ。入らなければBoardFontMinPxまで小さくする。それより小さいと読めない
    public const double BoardFontPx = 12, BoardFontMinPx = 9;
    // 盤の縁と文字の間隔（画素）
    public const double BoardTextPad = 4;
    public const double BoardTextLineH = 15;

    // 落ちているアイテムの札（色と形は仮）。大きさは画素で固定で、取れる範囲ではない。
    // ItemKindHueは種類（G / 弾 / EX / 点）ごとの色相。側の色やボス・Ex・カードの色と近いものもあるので縁の線と札の文字でも区別する。
    public const double ItemTagHalf = 8, ItemTagFontPx = 11, ItemOutlineW = 1.2;
    public static readonly double[] ItemKindHue = [195, 95, 330, 260];
    public const double ItemChroma = 0.17, ItemLDark = 0.82, ItemLLight = 0.62;

    private readonly Dictionary<int, IBrush> _itemBrush = [];

    /// <summary>落ちているアイテムの種類の色。知らない種類は灰色にする。</summary>
    public IBrush ItemBrush(int kind)
    {
        if (_itemBrush.TryGetValue(kind, out var got)) return got;
        var made = (uint)kind < (uint)ItemKindHue.Length
            ? Solid(OklchHex(Light ? ItemLLight : ItemLDark, ItemChroma, ItemKindHue[kind]))
            : Sub;
        _itemBrush[kind] = made;
        return made;
    }

    // 目立たせる順。前にあるほど彩度を高くする
    public static readonly string[] TierOrder =
        ["boss", "ex", "card", "lily", "other", "white_origin"];

    public const double TierChromaBase = 0.19, TierChromaStep = 0.03;
    public const double LightLDrop = 0.17;

    /// <summary>段・群ごとの色相、彩度、明度（ダークとライト）。</summary>
    /// <remarks>彩度が<c>null</c>なら<see cref="TierOrder"/>の順番から計算する。ライトの明度が<c>null</c>ならダークの明度から<see cref="LightLDrop"/>を引く。</remarks>
    public static readonly Dictionary<string, (double H, double? C, double LDark, double? LLight)> PaletteRows =
        new(StringComparer.Ordinal)
        {
            ["boss"] = (350.0, null, 0.72, null),
            ["ex"] = (311.0, null, 0.74, null),
            ["card"] = (158.0, null, 0.78, null),
            ["lily"] = (86.0, null, 0.88, null),
            ["other"] = (263.0, 0.03, 0.765, null),
            ["white_origin"] = (275.0, 0.006, 0.889, 0.424),
            ["fairy"] = (133.5, 0.18, 0.795, null),
            ["enemy_other"] = (267.4, 0.038, 0.607, null),
            ["ghost_penalty"] = (25.0, 0.17, 0.58, null),
        };

    // キャラ16人の色。並びはキャラの番号順。この16色は変えない
    public static readonly string[] CharColors =
    [
        "#ff8a8a", "#ffd166", "#8ab4ff", "#a0e8b0", "#f2a3ff", "#7fe3ff",
        "#ffb37a", "#c792ea", "#b8d47a", "#8fe36b", "#5f9fcc", "#6fe0c4",
        "#ff9ec4", "#e3a3ff", "#d4b483", "#9ad6c8",
    ];

    // 複数のキャラが使う弾の色。小弾と中弾は色ではなく大きさで見分ける
    public const string SharedBulletColor = "#8b93a6";
    // 表にない弾の色
    public const string UnknownBulletColor = "#5a6172";

    /// <summary>段・群の彩度。表になければ<c>null</c>。</summary>
    public static double? PaletteChroma(string key)
    {
        if (!PaletteRows.TryGetValue(key, out var row)) return null;
        if (row.C is not null) return row.C;
        return TierChromaBase - TierChromaStep * Array.IndexOf(TierOrder, key);
    }

    /// <summary>段・群の色（<c>#rrggbb</c>）。<paramref name="dl"/>は明度に足す値。表になければ<c>null</c>。</summary>
    public static string? PaletteColor(string key, double dl = 0.0, bool light = false)
    {
        if (!PaletteRows.TryGetValue(key, out var row)) return null;
        double c = PaletteChroma(key)!.Value;
        double baseL = !light ? row.LDark : (row.LLight ?? row.LDark - LightLDrop);
        return OklchHex(baseL + dl, c, row.H);
    }

    /// <summary>OKLChの色を<c>#rrggbb</c>に変換する。sRGBで表せない色は成分ごとに範囲の端へ丸める。</summary>
    /// <remarks>係数はBjörn OttossonのOKLab（2020）の行列M1とM2。</remarks>
    public static string OklchHex(double L, double C, double h)
    {
        double a = C * Math.Cos(h * Math.PI / 180.0);
        double b = C * Math.Sin(h * Math.PI / 180.0);
        double l1 = L + 0.3963377774 * a + 0.2158037573 * b;
        double m1 = L - 0.1055613458 * a - 0.0638541728 * b;
        double s1 = L - 0.0894841775 * a - 1.2914855480 * b;
        double l = l1 * l1 * l1, m = m1 * m1 * m1, s = s1 * s1 * s1;
        double[] lin =
        [
            4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
            -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
            -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s,
        ];
        var outv = new int[3];
        for (int k = 0; k < 3; k++)
        {
            double v = LinearToSrgb(lin[k]) * 255.0;
            outv[k] = Math.Max(0, Math.Min(255, (int)Math.Round(v, MidpointRounding.AwayFromZero)));
        }
        return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                             "#{0:x2}{1:x2}{2:x2}", outv[0], outv[1], outv[2]);
    }

    private static double LinearToSrgb(double c) =>
        c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;

    private static double SrgbToLinear(double c) =>
        c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    /// <summary><c>#rrggbb</c>をOKLChに変換する。<c>H</c>の単位は度。読めなければ<c>null</c>。</summary>
    public static (double L, double C, double H)? OklchOf(string hex)
    {
        var s = hex.TrimStart('#');
        if (s.Length != 6) return null;
        double[] v = new double[3];
        for (int k = 0; k < 3; k++)
        {
            if (!int.TryParse(s.AsSpan(k * 2, 2), System.Globalization.NumberStyles.HexNumber,
                              System.Globalization.CultureInfo.InvariantCulture, out var b)) return null;
            v[k] = SrgbToLinear(b / 255.0);
        }
        double l = 0.4122214708 * v[0] + 0.5363325363 * v[1] + 0.0514459929 * v[2];
        double m = 0.2119034982 * v[0] + 0.6806995451 * v[1] + 0.1073969566 * v[2];
        double sN = 0.0883024619 * v[0] + 0.2817188376 * v[1] + 0.6299787005 * v[2];
        double l1 = l > 0 ? Math.Cbrt(l) : 0.0, m1 = m > 0 ? Math.Cbrt(m) : 0.0,
               s1 = sN > 0 ? Math.Cbrt(sN) : 0.0;
        double L = 0.2104542553 * l1 + 0.7936177850 * m1 - 0.0040720468 * s1;
        double a = 1.9779984951 * l1 - 2.4285922050 * m1 + 0.4505937099 * s1;
        double bb = 0.0259040371 * l1 + 0.7827717662 * m1 - 0.8086757660 * s1;
        double h = Math.Atan2(bb, a) * 180.0 / Math.PI;
        return (L, Math.Sqrt(a * a + bb * bb), (h % 360.0 + 360.0) % 360.0);
    }

    // ---- 由来の色 ----

    // 「分からない」の色にするときの彩度の倍率。明度で示すと枝分かれの1つに見えるので彩度を使う
    public const double UnknownChromaScale = 0.5;

    // ボスの攻撃の番号（sub）1つあたりの明度の差。sub 5が段の基本色。攻撃は3〜7で、2は待機。
    // 出た順ではなく番号で決めるので同じ攻撃はどの被弾窓でも同じ色になる。
    public const double BossSubLStep = 0.05;
    public const int BossSubLo = 3, BossSubHi = 7;

    // カードアタックのC2とC3の明度の差。C2が段の基本色で、C3を暗くする
    public const double CardLevelLStep = 0.07;

    // 活性化した幽霊の明度の差。色相は幽霊と同じにする
    public const double GhostActivatedLDelta = -0.12;

    /// <summary>色を「分からない」の色にする。彩度だけを下げ、枝分かれを示す明度と種類を示す色相は変えない。色を読めなければそのまま返す。</summary>
    public static string FadeUnknown(string col)
    {
        var lch = OklchOf(col);
        return lch is null ? col : OklchHex(lch.Value.L, lch.Value.C * UnknownChromaScale, lch.Value.H);
    }

    /// <summary>ボスの攻撃の色。<paramref name="sub"/>が攻撃の番号でなければボスの基本色。</summary>
    public static string BossSubColor(int? sub, bool light) =>
        sub is null || sub.Value < BossSubLo || sub.Value > BossSubHi
            ? PaletteColor("boss", 0.0, light)!
            : PaletteColor("boss", BossSubLStep * (sub.Value - 5), light)!;

    /// <summary>カードアタックのレベルの色。2か3でなければ段の基本色。</summary>
    /// <remarks>C2とC3の敵が同時にいてレベルが分からないときなど<c>null</c>の場合は呼ぶ側で<see cref="FadeUnknown"/>を掛ける。</remarks>
    public static string CardLevelColor(int? level, bool light) =>
        level is not (2 or 3)
            ? PaletteColor("card", 0.0, light)!
            : PaletteColor("card", -CardLevelLStep * (level!.Value - 2), light)!;

    /// <summary>弾1発の由来の色。</summary>
    /// <remarks>
    /// 由来を記録していない弾は<see cref="UnknownBulletColor"/>にする。段の色にすると「その他の弾」と見分けられない。
    /// 段は分かるがレベルや攻撃の番号が分からない弾は段の色を<see cref="FadeUnknown"/>に通す。
    /// </remarks>
    /// <param name="cls">撃った敵の分類。</param>
    /// <param name="level">カードアタックのレベル（2か3）。</param>
    /// <param name="sub">ボスの攻撃の番号。</param>
    public static string OriginColor(string? origin, string? cls, int? level, int? sub, bool light)
    {
        var tier = BulletOrigin.Tier(origin, cls);
        if (tier is null) return UnknownBulletColor;
        if (tier == BulletOrigin.TierCard)
            return level is not null ? CardLevelColor(level, light)
                                     : FadeUnknown(PaletteColor("card", 0.0, light)!);
        if (tier == BulletOrigin.TierBoss)
            return sub is not null ? BossSubColor(sub, light)
                                   : FadeUnknown(PaletteColor("boss", 0.0, light)!);
        return PaletteColor(tier, 0.0, light)!;
    }

    /// <summary>弾の絵（sprite）ごとの色のブラシ。</summary>
    /// <remarks>消せる白弾は専用の色、複数のキャラが使う弾は1色、1人だけが使う弾はそのキャラの色にする。表にないspriteは灰色にする。</remarks>
    public IBrush BulletSpriteBrush(int sprite)
    {
        if (_spriteBrush.TryGetValue(sprite, out var got)) return got;
        var p = BulletOrigin.SpriteParts(sprite);
        IBrush b = p.Name is null ? _unknown
                 : sprite == 0 ? WhiteBullet  // 白弾の色はテーマで変わる
                 : p.Shared ? _shared
                 : CharColor(p.Owner!.Value);
        _spriteBrush[sprite] = b;
        return b;
    }

    /// <summary>弾1発の由来の色のブラシ。引数は<see cref="OriginColor"/>と同じ。</summary>
    public IBrush OriginBrush(string? origin, string? cls, int? level, int? sub)
    {
        var key = (origin, cls, level, sub);
        if (_originBrush.TryGetValue(key, out var got)) return got;
        var b = Solid(OriginColor(origin, cls, level, sub, Light));
        _originBrush[key] = b;
        return b;
    }

    /// <summary>敵の分類ごとの色。幽霊はExとC2 / C3の敵はカードアタックと同じ色にする。</summary>
    public static Dictionary<string, string> EnemyColors(bool light) =>
        new(StringComparer.Ordinal)
        {
            ["fairy"] = PaletteColor("fairy", 0.0, light)!,
            ["ghost"] = PaletteColor("ex", 0.0, light)!,
            ["lily"] = PaletteColor("lily", 0.0, light)!,
            ["boss"] = PaletteColor("boss", 0.0, light)!,
            ["c2c3"] = PaletteColor("card", 0.0, light)!,
            ["other"] = PaletteColor("enemy_other", 0.0, light)!,
        };

    // ---- テーマ ----

    private static readonly Dictionary<string, BoardPalette> Cache = new(StringComparer.Ordinal);

    /// <summary>テーマの色一式。1度作ったものを使い回す。</summary>
    public static BoardPalette Of(string themeName)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(themeName, out var p))
            {
                p = new BoardPalette(themeName == "light");
                Cache[themeName] = p;
            }
            return p;
        }
    }

    public bool Light { get; }
    public IBrush Bg { get; }
    public IBrush BoardBg { get; }
    public IBrush Frame { get; }
    public IBrush Dead { get; }
    /// <summary>盤面の文字に使う控えめな色。</summary>
    public IBrush Sub { get; }
    public IBrush WhiteBullet { get; }
    public IBrush HitTint1 { get; }
    public IBrush HitTint2 { get; }
    /// <summary>凍結中に盤面全体に重ねる薄い色。</summary>
    public IBrush FreezeTint { get; }

    // BoardBgと同じ色（#rrggbb）。予告線の色を計算するのに使う
    private readonly string _boardBgHex;
    private readonly IBrush _p1, _p2;
    private readonly Dictionary<string, IBrush> _enemy = new(StringComparer.Ordinal);
    private readonly IBrush[] _chars;
    private readonly IBrush _shared, _unknown;
    // 弾の色のブラシは1tickに数百回使うので作ったものを取っておく
    private readonly Dictionary<int, IBrush> _spriteBrush = [];
    private readonly Dictionary<(string?, string?, int?, int?), IBrush> _originBrush = [];
    private readonly Dictionary<IBrush, IBrush> _erasable = [];

    private BoardPalette(bool light)
    {
        Light = light;
        Bg = Solid(light ? "#eceef2" : "#0f1117");
        _boardBgHex = light ? "#f6f7fa" : "#0a0c12";
        BoardBg = Solid(_boardBgHex);
        Frame = Solid(light ? "#8a93a6" : "#c9cfdd");
        Dead = Solid(light ? "#c9ced8" : "#3a4152");
        Sub = Solid(light ? "#5c6474" : "#828a9e");
        WhiteBullet = Solid(light ? "#a8b6cc" : "#e8eef8");
        _p1 = Solid(light ? "#0a6fae" : "#5bc8ff");
        _p2 = Solid(light ? "#b8501c" : "#ff8a5b");
        // ダークの側の色（_p1と_p2）を薄くしたもの。ライトでも同じ色を使う
        HitTint1 = new SolidColorBrush(Color.FromArgb((byte)Math.Round(0.13 * 255), 91, 200, 255)).ToImmutable();
        HitTint2 = new SolidColorBrush(Color.FromArgb((byte)Math.Round(0.13 * 255), 255, 138, 91)).ToImmutable();
        // 被弾の薄塗りと見分けられるように青寄りの灰色にする
        FreezeTint = light
            ? new SolidColorBrush(Color.FromArgb((byte)Math.Round(0.14 * 255), 70, 110, 165)).ToImmutable()
            : new SolidColorBrush(Color.FromArgb((byte)Math.Round(0.14 * 255), 120, 165, 215)).ToImmutable();
        foreach (var kv in EnemyColors(light)) _enemy[kv.Key] = Solid(kv.Value);
        _chars = CharColors.Select(Solid).ToArray();
        _shared = Solid(SharedBulletColor);
        _unknown = Solid(UnknownBulletColor);
    }

    private static IBrush Solid(string hex) => new SolidColorBrush(Color.Parse(hex)).ToImmutable();

    /// <summary>自機ショットの色のブラシ。</summary>
    /// <param name="c1">C1のショットか。<c>true</c>なら側の色の明度を<see cref="TH09.Analysis.BoardGeometry.ShotC1LDrop"/>だけ下げる。分からない（<c>null</c>）ときは彩度を下げる。</param>
    public IBrush ShotBrush(int side, bool? c1)
    {
        var key = (side, c1);
        if (_shot.TryGetValue(key, out var got)) return got;
        // Color.ToString()は使わない。#aarrggbbの8桁を返すのでOklchOfがnullになり、通常・C1・不明が全部同じ色になる。
        var c0 = ((ISolidColorBrush)Side(side)).Color;
        var col = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                                $"#{c0.R:x2}{c0.G:x2}{c0.B:x2}");
        string hex;
        if (c1 is null)
        {
            hex = FadeUnknown(col);
        }
        else
        {
            var lch = OklchOf(col);
            hex = lch is null ? col
                : OklchHex(lch.Value.L - (c1.Value ? TH09.Analysis.BoardGeometry.ShotC1LDrop : 0.0), lch.Value.C, lch.Value.H);
        }
        var made = Solid(hex);
        _shot[key] = made;
        return made;
    }

    private readonly Dictionary<(int, bool?), IBrush> _shot = [];

    public IBrush Side(int side) => side == 2 ? _p2 : _p1;

    public IBrush CharColor(int charId) =>
        _chars[((charId % _chars.Length) + _chars.Length) % _chars.Length];

    /// <summary>キャラの色（<c>#rrggbb</c>）。</summary>
    private string CharHex(int charId) =>
        CharColors[((charId % CharColors.Length) + CharColors.Length) % CharColors.Length];

    /// <summary>判定のあるExと効果だけのExの色。</summary>
    /// <remarks>
    /// 上から順に当てはめる:
    /// 1. 当たったEx: この盤面の側の色
    /// 2. ボスアタックで出たEx: ボスの色
    /// 3. ミスティアのC2 / C3が置いたEx（type 7 / 8 / 9。op136のC2 / C3からしか置かれない）: そのレベルのカードアタックの色
    /// 4. それ以外: Exの色（紫）。ボスアタックで出たか分からないもの（<paramref name="fromBoss"/>が<c>null</c>）も含む
    /// </remarks>
    public IBrush ArmedExColor(int side, bool isHit, bool? fromBoss, int? cardLevel)
    {
        if (isHit) return Side(side);
        if (fromBoss == true) return Hex(PaletteColor("boss", 0.0, Light)!);
        if (cardLevel is not null) return Hex(CardLevelColor(cardLevel, Light));
        return Hex(PaletteColor("ex", 0.0, Light)!);
    }

    /// <summary>致死のレーザーの色。</summary>
    /// <remarks>
    /// 上から順に当てはめる:
    /// 1. 当たったレーザー: この盤面の側の色
    /// 2. ボスアタック（魔理沙の子の敵が撃つものと映姫が自分で撃つもの）: ボスの攻撃の色
    /// 3. 魔理沙のExの子の敵が撃つもの: Exの色
    /// 4. 誰が撃ったか分からないもの: 相手キャラの色を<see cref="FadeUnknown"/>に通した色
    /// </remarks>
    /// <param name="attackSub">ボスの攻撃の番号。魔理沙ではレーザーに記録された「撃った敵のsub」とは別の番号になる。</param>
    public IBrush LaserOriginColor(int side, bool isHit, LaserOriginKind kind, int? attackSub, int foeCharId)
    {
        if (isHit) return Side(side);
        if (kind is LaserOriginKind.BossChild or LaserOriginKind.BossDirect) return Hex(BossSubColor(attackSub, Light));
        if (kind == LaserOriginKind.ExChild)
            return ArmedExColor(side, isHit: false, fromBoss: false, cardLevel: null);
        return Hex(FadeUnknown(CharHex(foeCharId)));
    }

    // 鍵はキャラの番号
    private readonly Dictionary<int, IBrush> _deadLaser = [];

    /// <summary>致死でないレーザー（予告線）の色。盤面の地の色と相手キャラの色の中間。</summary>
    /// <remarks><see cref="Dead"/>は地の色に近くてほとんど見えない。判定がないことが分かるように致死のレーザーよりは弱い色にする。</remarks>
    public IBrush DeadLaserColor(int foeCharId)
    {
        int key = ((foeCharId % _chars.Length) + _chars.Length) % _chars.Length;
        if (_deadLaser.TryGetValue(key, out var got)) return got;
        var made = Hex(MidHex(_boardBgHex, CharHex(foeCharId)));
        _deadLaser[key] = made;
        return made;
    }

    /// <summary>2つの色（<c>#rrggbb</c>）の中間。sRGBの成分ごとに平均する。</summary>
    /// <remarks>OKLChでは平均しない。色相の角度を平均すると赤（0°）と青（240°）の中間が緑（120°）になるようにどちらとも関係ない色が出る。</remarks>
    public static string MidHex(string a, string b)
    {
        var (ar, ag, ab) = Rgb(a);
        var (br, bg, bb) = Rgb(b);
        return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                             "#{0:x2}{1:x2}{2:x2}",
                             (ar + br) / 2, (ag + bg) / 2, (ab + bb) / 2);
    }

    private static (int R, int G, int B) Rgb(string hex)
    {
        var s = hex.TrimStart('#');
        return (Convert.ToInt32(s.Substring(0, 2), 16),
                Convert.ToInt32(s.Substring(2, 2), 16),
                Convert.ToInt32(s.Substring(4, 2), 16));
    }

    /// <summary>敵の分類の色のブラシ。知らない分類は「その他」の色。</summary>
    public IBrush EnemyBrush(string? cls) =>
        cls is not null && _enemy.TryGetValue(cls, out var b) ? b : _enemy["other"];

    private IBrush? _ghostActivated;

    /// <summary>活性化した幽霊（吸霊した幽霊）のブラシ。幽霊と同じ色相で明度だけを変える。</summary>
    public IBrush GhostActivatedBrush =>
        _ghostActivated ??= Solid(PaletteColor("ex", GhostActivatedLDelta, Light)!);

    /// <summary>消せる弾（白弾）用に、色を変えずに薄くしたブラシ。</summary>
    public IBrush Erasable(IBrush b)
    {
        if (_erasable.TryGetValue(b, out var got)) return got;
        var c = ((ISolidColorBrush)b).Color;
        var faded = new SolidColorBrush(
            Color.FromArgb((byte)Math.Round(c.A * ErasableAlpha), c.R, c.G, c.B)).ToImmutable();
        _erasable[b] = faded;
        return faded;
    }

    /// <summary>色を変えずに濃さだけを<paramref name="alpha"/>倍にしたブラシ。</summary>
    public IBrush Fade(IBrush b, double alpha)
    {
        var key = (b, alpha);
        if (_faded.TryGetValue(key, out var got)) return got;
        var c = ((ISolidColorBrush)b).Color;
        var made = new SolidColorBrush(
            Color.FromArgb((byte)Math.Round(c.A * alpha), c.R, c.G, c.B)).ToImmutable();
        _faded[key] = made;
        return made;
    }

    /// <summary><c>#rrggbb</c>の色のブラシ。</summary>
    public IBrush Hex(string hex)
    {
        if (_hex.TryGetValue(hex, out var got)) return got;
        var made = new SolidColorBrush(Color.Parse(hex)).ToImmutable();
        _hex[hex] = made;
        return made;
    }

    private readonly Dictionary<(IBrush, double), IBrush> _faded = [];
    private readonly Dictionary<string, IBrush> _hex = new(StringComparer.Ordinal);
}
