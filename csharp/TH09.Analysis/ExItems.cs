using System.Globalization;
using System.Runtime.CompilerServices;

namespace TH09.Analysis;

/// <summary>Exアタック1個の当たり判定の形。</summary>
/// <remarks>
/// 判定を持たないEx（魔理沙・咲夜の親・小町・リリカなど）は<c>null</c>で表す。表にないExも<c>null</c>になるので区別するときは<see cref="ExKindParts.ExType"/>を見る。
/// 値は<c>AnalysisTables.ExHitboxPacked</c>から読む。長さの単位は盤面の座標と同じ。
/// </remarks>
public sealed class ExHitbox
{
    /// <summary><c>"circle"</c> = 円、<c>"aabb"</c> = 軸に平行な矩形。</summary>
    public required string Kind { get; init; }
    /// <summary>円の半径。時間で変わる鈴仙（<see cref="Formula"/>）と変種で変わる幽香（<see cref="RByVariant"/>）は<c>null</c>。</summary>
    public double? R { get; init; }
    /// <summary>矩形の幅（半幅ではない）。</summary>
    public double? W { get; init; }
    /// <summary>矩形の高さ（半分の高さではない）。</summary>
    public double? H { get; init; }
    /// <summary>半径を時間から決めるときの式の名前。今は鈴仙の<c>"reisen"</c>だけ。</summary>
    public string? Formula { get; init; }
    /// <summary>判定がある時間の始まり。<see cref="ExItems.TimerInner"/>で直した<c>ex_timer</c>と比べる。<c>null</c> = 制限なし。</summary>
    public int? GateLo { get; init; }
    /// <summary>判定がある時間の終わり。この値のtickにも判定がある。<c>null</c> = 制限なし。</summary>
    public int? GateHi { get; init; }
    /// <summary>当たり判定ではなく効果が届く範囲か。</summary>
    /// <remarks>
    /// 毒霧（メディスン）は範囲の中にいる相手の移動速度を1枚につき0.4倍にする。
    /// 弾幕裁判（映姫）は範囲の中にある相手の弾を卒塔婆弾に変える。
    /// </remarks>
    public bool EffectOnly { get; init; }
    /// <summary>止まっている間だけ判定があるか（鈴仙）。飛行中も<c>ex_timer</c>が判定のある時間を通るので時間だけでは飛行中を除けない。</summary>
    public bool Still { get; init; }
    /// <summary>xが動かない間だけ判定があるか（チルノの氷柱）。弧を描いて飛ぶ間はxが動くので判定がない。実際の調べ方は<see cref="ExItems.LandedXCore"/>。</summary>
    public bool NotMovingX { get; init; }
    /// <summary>判定の中心。<c>"next_tick"</c> = 1フレーム先の位置（文）、<c>null</c> = 記録した位置。</summary>
    public string? Center { get; init; }
    /// <summary>円を置く過去の位置。updateの何回前の位置かで表す（咲夜の子の5個）。tickの数ではない理由は<see cref="ExItems.Frozen"/>。</summary>
    public IReadOnlyList<int>? Trail { get; init; }
    /// <summary>変種の番号ごとの半径（幽香だけ）。変種の番号は<see cref="ExItems.VariantOf"/>で求める。</summary>
    public IReadOnlyDictionary<int, double>? RByVariant { get; init; }
}

/// <summary>Ex枠の<c>kind</c>から分かるExの種類と判定の形。</summary>
/// <remarks><c>kind</c>はゲームのEx枠の<c>item+0x40</c>にあるupdate関数のアドレスで種類ごとに決まっている。</remarks>
public sealed class ExKindParts
{
    /// <summary><c>kind</c>の元の値。表にないアドレスでも残すので後から表に足せば種類が分かる。</summary>
    public required uint Raw { get; init; }
    /// <summary>Exの種類の番号。表になければ<c>null</c>。</summary>
    public int? ExType { get; init; }
    /// <summary>そのupdate関数を持つキャラの内部名。同じExをボスも出すので撃った者の名前ではない。</summary>
    /// <remarks>表にないExと画面での呼び名が決まっていない4種類（ミスティアの設置物）は<c>null</c>。</remarks>
    public string? ExName { get; init; }
    /// <summary>判定の形。判定を持たない種類と表にない種類は<c>null</c>。</summary>
    public ExHitbox? Hitbox { get; init; }
    /// <summary>円の半径。矩形、時間で変わる鈴仙、変種を読めない幽香は<c>null</c>。</summary>
    public double? Radius { get; init; }
    /// <summary>変種の番号。変種で半径が変わる種類（幽香）だけに入る。</summary>
    public int? Variant { get; init; }
}

/// <summary>1tickに描くExの判定の形。円か矩形のどちらかだけが入る。</summary>
public sealed class ExShape
{
    /// <summary>円の並び。ふつうは1個。咲夜の子だけはEx自身が通ってきた位置にも円があり最大5個になる。</summary>
    public IReadOnlyList<(double X, double Y, double R)>? Circles { get; init; }
    /// <summary>軸に平行な矩形（中心x, 中心y, 幅, 高さ）。ゲームが角度に0を書くので回転しない。</summary>
    public (double X, double Y, double W, double H)? Rect { get; init; }
}

/// <summary>1tickの盤面に出ているEx 1個。</summary>
public sealed class ExItem
{
    public required int Slot { get; init; }
    /// <summary>盤内座標での位置。画面座標で記録されたtickも直してある。</summary>
    public required double X { get; init; }
    public required double Y { get; init; }
    /// <summary><see cref="ExKindParts.Radius"/>の値。</summary>
    public double? Radius { get; init; }
    /// <summary>内部名（<c>reimu</c>、<c>medicine_mist</c>など）。<see cref="ExKindParts.ExName"/>の値。</summary>
    public string? Name { get; init; }
    public int? ExType { get; init; }
    /// <summary>記録した<c>ex_timer</c>。ゲームが判定の計算に使った値は<see cref="ExItems.TimerInner"/>で求める。</summary>
    public uint? Timer { get; init; }
    /// <summary>撃った側（0 = 1P、1 = 2P）。Exは相手のサイドに出る。</summary>
    public required int ExSide { get; init; }
    public int? Variant { get; init; }
    /// <summary>判定（効果だけの範囲を含む）を持つ種類か。持つ種類でもこのtickに判定があるかは<see cref="Shape"/>で見る。</summary>
    public required bool HasHitbox { get; init; }
    public ExHitbox? Hitbox { get; init; }
    /// <summary>このtickの判定の形。<c>null</c> = このtickには判定がない。</summary>
    public ExShape? Shape { get; init; }
    /// <summary>判定の形がなく、盤面に十字で描くか。</summary>
    public bool IsCross => Shape?.Circles is not { Count: > 0 } && Shape?.Rect is null;
    /// <summary>ボスの攻撃で出たExか。<c>null</c> = 分からない。</summary>
    /// <remarks>
    /// 種類番号の記録がない被弾窓では、被弾窓が始まる前に出たExが<c>null</c>になる。該当するExは多いので「ボスではない」とまとめずに表示を分ける。
    /// <c>required</c>にしたのは設定し忘れたときに「分からない」と見分けられなくなるため。
    /// </remarks>
    public required bool? FromBoss { get; init; }
}

/// <summary>被弾窓の記録から各tickに出ているExアタックの位置・判定の形・ボスの攻撃かを求める。</summary>
/// <remarks>
/// 座標系・凍結・鈴仙の炸裂かは1tickの記録だけでは決まらない。枠ごとに全tickを調べ、結果を被弾窓ごとに保持する。
/// <c>Compute*</c>と<c>*Core</c>は<see cref="Window"/>がなくても呼べる。<c>TickColumns</c>のコンストラクタが別アセンブリの<c>internal</c>で検査では列を組み立てた被弾窓を作れないため。
/// </remarks>
public static partial class ExItems
{

    private static readonly Dictionary<uint, (int ExType, string? Name)> UpdateFp = BuildUpdateFp();
    private static readonly Dictionary<uint, ExHitbox?> Hitboxes = BuildHitboxes();
    private static readonly Dictionary<string, string> NamesJa = BuildPairs(AnalysisTables.ExNameJaPacked);
    private static readonly Dictionary<string, string> Colors = BuildPairs(AnalysisTables.ExColorsPacked);
    private static readonly Dictionary<string, string> Notes = BuildPairs(AnalysisTables.ExNotePacked);
    private static readonly Dictionary<int, int> HitboxArmTable = BuildHexIntMap(AnalysisTables.ExHitboxArmPacked, nameof(AnalysisTables.ExHitboxArmPacked));
    private static readonly Dictionary<long, double> ReisenRadiusTable = BuildReisenRadius();
    /// <summary>判定を持つExを出すが自分は判定を持たない種類（咲夜の親）。</summary>
    private static readonly HashSet<int> ParentTypes = BuildParentTypes();

    /// <summary>画面座標から盤内座標を引いた差。鍵は盤面のサイド（1 = 1P、2 = 2P）。</summary>
    private static readonly Dictionary<int, (double X, double Y)> ScreenOrigin = BuildScreenOrigin();

    /// <summary>出てから消えるまで画面座標で記録される種類（魔理沙・咲夜の親）。</summary>
    private static readonly HashSet<int> ScreenXyExTypes = BuildTypeSet(AnalysisTables.ScreenXyExTypesPacked);

    /// <summary>出てから消えるまで盤内座標で記録される種類（咲夜の子）。</summary>
    private static readonly HashSet<int> BoardXyExTypes = BuildTypeSet(AnalysisTables.BoardXyExTypesPacked);

    /// <summary>相手のサイドへ飛ぶ長さ。<c>ex_timer</c>がこの値になった次に1へ戻ると着弾。表にない種類は<c>ExFlightFramesDefault</c>。</summary>
    private static readonly Dictionary<int, int> ExFlightFrames = BuildHexIntMap(AnalysisTables.ExFlightFramesPacked, nameof(AnalysisTables.ExFlightFramesPacked));

    /// <summary>ボスの攻撃で出たExが出現したtickの<c>ex_timer</c>。鍵はupdate関数のアドレス。</summary>
    /// <remarks>
    /// 鍵がない = ボスの攻撃では出ない
    /// 値が<c>null</c> = ボスの攻撃でも出るが出現したtickの値がキャラのExと同じで区別できない（鈴仙）
    /// 値がある = 出現したtickの<c>ex_timer</c>がこの値ならボスの攻撃
    /// </remarks>
    private static readonly Dictionary<uint, int?> BossBirthTimer = BuildBossBirthTimer();

    /// <summary>ボスの攻撃で出るExの種類番号。</summary>
    private static readonly HashSet<int> BossTypes = BuildTypeSet(AnalysisTables.ExBossTypesPacked);

    /// <summary>C2・C3の設置物であるExの種類とカードのレベル（2 / 3）。</summary>
    /// <remarks>ミスティアのtype 7 / 8 / 9だけ。キャラのExにはない種類で敵スクリプトの<c>op136</c>がC2（sub 0）かC3（sub 1）で置く。そのため種類だけでレベルが決まる。</remarks>
    private static readonly Dictionary<int, int> CardLevelTable = BuildHexIntMap(AnalysisTables.ExCardLevelPacked, nameof(AnalysisTables.ExCardLevelPacked));

    /// <summary>Ex枠だけにある3つの列の名前の末尾。</summary>
    private static readonly string[] ExSuffixes = Packed.Lines(AnalysisTables.ExSuffixesPacked);

    /// <summary>C2・C3の設置物と分かる種類の数。</summary>
    public static int CardLevelTypeCount => CardLevelTable.Count;

    private static Dictionary<uint, (int, string?)> BuildUpdateFp()
    {
        var map = new Dictionary<uint, (int, string?)>();
        foreach (var f in Packed.Rows(AnalysisTables.ExUpdateFpPacked, 3, nameof(AnalysisTables.ExUpdateFpPacked)))
        {
            // 空欄の4種類は呼び名が決まっていない
            map[Hex(f[0])] = ((int)Hex(f[1]), f[2].Length == 0 ? null : f[2]);
        }
        return map;
    }

    /// <summary><c>ExHitboxPacked</c>を読む。空欄はその形にない項目。</summary>
    /// <remarks>判定を持たない種類も値を<c>null</c>にして鍵を残す。</remarks>
    private static Dictionary<uint, ExHitbox?> BuildHitboxes()
    {
        var map = new Dictionary<uint, ExHitbox?>();
        foreach (var f in Packed.Rows(AnalysisTables.ExHitboxPacked, 12, nameof(AnalysisTables.ExHitboxPacked)))
        {
            var fp = Hex(f[0]);
            if (f[1].Length == 0) { map[fp] = null; continue; }   // 判定を持たない
            var flags = f[8].Length == 0 ? [] : f[8].Split(',');
            map[fp] = new ExHitbox
            {
                Kind = f[1],
                R = Num(f[2]), W = Num(f[3]), H = Num(f[4]),
                Formula = Str(f[5]),
                GateLo = Int(f[6]), GateHi = Int(f[7]),
                EffectOnly = flags.Contains("effect_only"),
                Still = flags.Contains("still"),
                NotMovingX = flags.Contains("not_moving_x"),
                Center = Str(f[9]),
                Trail = Trail(f[10]),
                RByVariant = ByVariant(f[11]),
            };
        }
        return map;

        static IReadOnlyList<int>? Trail(string s) =>
            s.Length == 0 ? null
                          : s.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                             .Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();

        static IReadOnlyDictionary<int, double>? ByVariant(string s)
        {
            if (s.Length == 0) return null;
            var d = new Dictionary<int, double>();
            foreach (var pair in s.Split(','))
            {
                var kv = pair.Split(':');
                if (kv.Length != 2) throw new InvalidDataException("r_by_variantの形が違う: " + s);
                d[int.Parse(kv[0], CultureInfo.InvariantCulture)] =
                    double.Parse(kv[1], CultureInfo.InvariantCulture);
            }
            return d;
        }
    }

    private static Dictionary<string, string> BuildPairs(string packed) =>
        Packed.Map(packed, "2列の表", s => s, s => s);

    /// <summary>鍵が16進で値が整数の表を読む。</summary>
    private static Dictionary<int, int> BuildHexIntMap(string packed, string table) =>
        Packed.Map(packed, table, s => (int)Hex(s), s => int.Parse(s, CultureInfo.InvariantCulture));

    private static Dictionary<long, double> BuildReisenRadius() =>
        Packed.Map(AnalysisTables.ExReisenRadiusPacked, nameof(AnalysisTables.ExReisenRadiusPacked),
                   s => long.Parse(s, CultureInfo.InvariantCulture), s => double.Parse(s, CultureInfo.InvariantCulture));

    private static HashSet<int> BuildParentTypes() => BuildTypeSet(AnalysisTables.ExParentTypesPacked);

    /// <summary>1行に1つ16進の種類の番号が並ぶ表を読む。</summary>
    private static HashSet<int> BuildTypeSet(string packed)
    {
        var set = new HashSet<int>();
        foreach (var line in Packed.Lines(packed)) set.Add((int)Hex(line));
        return set;
    }

    private static Dictionary<int, (double X, double Y)> BuildScreenOrigin()
    {
        var map = new Dictionary<int, (double X, double Y)>();
        foreach (var f in Packed.Rows(AnalysisTables.ScreenOriginPacked, 3, nameof(AnalysisTables.ScreenOriginPacked)))
        {
            map[int.Parse(f[0], CultureInfo.InvariantCulture)] =
                (double.Parse(f[1], CultureInfo.InvariantCulture),
                 double.Parse(f[2], CultureInfo.InvariantCulture));
        }
        return map;
    }

    /// <summary>ボスの攻撃の<c>ex_timer</c>の表を読む。空欄は<c>null</c>にして鍵を残す（理由は<see cref="BossBirthTimer"/>）。</summary>
    private static Dictionary<uint, int?> BuildBossBirthTimer() =>
        Packed.Map(AnalysisTables.ExBossBirthTimerPacked, nameof(AnalysisTables.ExBossBirthTimerPacked), Hex, Int);

    private static uint Hex(string s) =>
        uint.Parse(s.StartsWith("0x", StringComparison.Ordinal) ? s[2..] : s,
                   NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static double? Num(string s) =>
        s.Length == 0 ? null : double.Parse(s, CultureInfo.InvariantCulture);

    private static int? Int(string s) =>
        s.Length == 0 ? null : int.Parse(s, CultureInfo.InvariantCulture);

    private static string? Str(string s) => s.Length == 0 ? null : s;

    /// <summary>Ex枠の<c>kind</c>から種類と判定の形を求める。</summary>
    /// <remarks><paramref name="variantWord"/>は<c>ex_variant</c>の列の値。v4以前の被弾窓には列がないので<c>null</c>を渡す。<c>null</c>だと幽香の半径は決まらない。</remarks>
    public static ExKindParts KindParts(uint kind, uint? variantWord = null)
    {
        int? exType = null;
        string? name = null;
        if (UpdateFp.TryGetValue(kind, out var ent)) { exType = ent.ExType; name = ent.Name; }
        Hitboxes.TryGetValue(kind, out var box);        // 表になければnull
        int? variant = VariantOf(kind, variantWord);
        double? r = null;
        if (box is not null && box.Kind == "circle")
        {
            r = box.R;
            // 幽香は変種で半径が決まる。変種が分からなければ半径も決めない
            if (box.RByVariant is not null)
                r = variant is not null && box.RByVariant.TryGetValue(variant.Value, out var rv) ? rv : null;
        }
        return new ExKindParts
        {
            Raw = kind, ExType = exType, ExName = name,
            Hitbox = box, Radius = r, Variant = variant,
        };
    }

    /// <summary><c>ex_variant</c>の列の値から変種の番号を取り出す。変種を持たない種類は<c>null</c>。</summary>
    /// <remarks>
    /// 列の値を直接使わず、必ずこの関数を通す。DLLは種類を見ずに256枠すべての<c>[item+0x34]+0x4C</c>（u16）を記録するがこの位置の意味は種類ごとに違う。変種が入っているのは幽香だけ。
    /// 幽香では0〜3の乱数で2より小さいかどうかで半径が決まる（<c>0x00448541</c>）。
    /// </remarks>
    public static int? VariantOf(uint kind, uint? variantWord)
    {
        if (variantWord is null) return null;
        if (!Hitboxes.TryGetValue(kind, out var box) || box?.RByVariant is null) return null;
        return (int)(variantWord.Value & AnalysisTables.ExVariantMask);
    }

    /// <summary><c>ex_variant</c>の列の値からExの種類番号を取り出す。<c>null</c> = 記録がない。</summary>
    /// <remarks>
    /// 番号が入るのは座標リングv11から。フックを取り付ける前に出ていたExにも番号は付かない。
    /// <see cref="ExKindParts.ExType"/>とは別の値。<c>ExType</c>はupdate関数から求めるので、キャラのExとボスの攻撃で出たExが同じ番号になる。
    /// </remarks>
    public static int? SpawnTypeOf(uint? variantWord)
    {
        if (variantWord is null) return null;
        uint plusOne = (variantWord.Value >> AnalysisTables.ExTypeShift) & AnalysisTables.ExTypeMask;
        return plusOne == 0 ? null : (int)plusOne - 1;
    }

    /// <summary>記録した<c>ex_timer</c>からゲームがそのtickの判定の計算に使った値を求める。</summary>
    /// <remarks>
    /// 記録した値は計算に使った値より必ず1大きい。ゲームは枠ごとにupdate（<c>0x004153AB</c>。判定の登録と半径の計算）を呼び、その後で<c>ex_timer</c>（<c>item+0x18</c>）を1増やす（<c>0x00415436</c>）。DLLは毎tickゲームのタスクが動く前に記録するので増やした後の値が残る。
    /// 記録が0なら−1を返す。0に直さない。判定があるかは呼び出し側が時間の範囲で決める。
    /// <c>ex_timer</c>は符号なし32ビットなので大きい値が負にならないよう<c>long</c>で返す。
    /// </remarks>
    public static long? TimerInner(uint? exTimer) =>
        exTimer is null ? null : (long)exTimer.Value + AnalysisTables.ExTimerInnerDelta;

    /// <summary>出現してから判定が付くまでの時間。<see cref="TimerInner"/>で直した<c>ex_timer</c>がこの値以上なら判定がある。</summary>
    /// <remarks>表になければ<c>null</c>。呼び出し側は時間の制限をかけない。</remarks>
    public static int? HitboxArm(int? exType) =>
        exType is not null && HitboxArmTable.TryGetValue(exType.Value, out var v) ? v : null;

    /// <summary>鈴仙の炸裂の半径。判定がない時間は<c>null</c>。</summary>
    /// <remarks>
    /// 半径は<c>51.2*(1-(1-t/48)^2)</c>。C#では計算せず、計算済みの表（<c>ExReisenRadiusPacked</c>）を使う。
    /// <paramref name="t"/>には<see cref="TimerInner"/>で直した値を渡す。記録した値を渡すと円が1フレーム分大きくなる。
    /// </remarks>
    public static double? ReisenRadius(long? t) =>
        t is not null && ReisenRadiusTable.TryGetValue(t.Value, out var r) ? r : null;

    /// <summary>内部名を画面に出す正式名称に直す。表になければ内部名のまま返す。</summary>
    public static string? NameJa(string? name) =>
        name is not null && NamesJa.TryGetValue(name, out var ja) ? ja : name;

    /// <summary>効果だけのEx（毒霧と弾幕裁判）に決めた色。それ以外は<c>null</c>。</summary>
    /// <remarks>盤面と凡例は<c>null</c>かどうかで効果だけのExを見分ける。盤面はこの色では描かない。</remarks>
    public static string? ColorOf(string? name) =>
        name is not null && Colors.TryGetValue(name, out var c) ? c : null;

    /// <summary>Exの効果の説明文。なければ<c>null</c>。</summary>
    public static string? NoteOf(string? name) =>
        name is not null && Notes.TryGetValue(name, out var n) ? n : null;

    /// <summary>効果だけのExの説明の一覧（内部名, 正式名称, 説明文）。画面の「読み方と根拠」に出す。</summary>
    public static IReadOnlyList<(string Name, string Ja, string Note)> EffectNotes()
    {
        var outList = new List<(string, string, string)>();
        foreach (var name in Colors.Keys)
        {
            var note = NoteOf(name);
            if (note is null) continue;
            outList.Add((name, NameJa(name) ?? name, note));
        }
        return outList;
    }

    /// <summary>C2・C3の設置物であるExのレベル（2 / 3）。それ以外は<c>null</c>。</summary>
    /// <remarks>ボスの設置物（type 0x0B / 0x0C）も<c>null</c>になる。ボスの攻撃かは<see cref="BornFromBoss"/>で調べる。</remarks>
    public static int? CardLevelOf(int? exType) =>
        exType is not null && CardLevelTable.TryGetValue(exType.Value, out var lv) ? lv : null;

    /// <summary>出現したtickの値からボスの攻撃で出たExかを求める。<c>null</c> = 分からない。</summary>
    /// <remarks>
    /// 同じ種類のExがキャラからもボスからも出るので<paramref name="kind"/>だけでは決まらない。出現したtickの<c>ex_timer</c>がボスの攻撃の値と一致し、同じtickの<c>pN_boss_type</c>が3（本物のボス）なら<c>true</c>。
    /// <c>ex_timer</c>は出現した後も増え続けるので<paramref name="birthTimer"/>には必ず出現したtickの値を渡す。
    /// <c>null</c>を返すのは次の3つ。
    /// 1. 種類が表にない
    /// 2. 出現したtickの値を読めない（列がない、被弾窓より前に出現した）
    /// 3. 鈴仙。敵スクリプトの<c>op136</c>で出すが出現したtickの<c>ex_timer</c>がキャラのExと同じ1になる
    /// ボスの攻撃の表にない種類を<c>false</c>とするのは敵スクリプトを全部調べてボスの攻撃では出ないと分かっているため。
    /// </remarks>
    public static bool? BornFromBoss(uint? kind, uint? birthTimer, double? bossType)
    {
        if (kind is null) return null;
        if (!UpdateFp.ContainsKey(kind.Value)) return null;                    // 1. 表にない種類
        if (!BossBirthTimer.TryGetValue(kind.Value, out var preset)) return false;
        if (preset is null) return null;                                       // 3. 鈴仙
        if (birthTimer is null || bossType is null) return null;               // 2. 読めない
        // 「以上」で比べると出現したtickでない値を渡されたときにキャラのExまでtrueになる。boss_typeはC2・C3の攻撃を除くために見る
        return birthTimer.Value == (uint)preset.Value
               && (int)bossType.Value == AnalysisTables.BossTypeBoss;
    }

    /// <summary>同じtickに同じサイドへ出た鈴仙のExの数と座標からボスの攻撃かを求める。<c>null</c> = 分からない。</summary>
    /// <remarks>
    /// 鈴仙のExは出現したtickの<c>ex_timer</c>がどちらも1なので1個だけ見ても区別できない。
    /// キャラのEx（<c>0x00444521</c>）は1個だけ出る。ボスの攻撃（sub 5の<c>op136[9]</c> = <c>0x0040C860</c>）はボスの座標から72° / 90° / 108°の3方向へ1個ずつ出す。3個の座標は同じで最初の速度の向きだけが違う。
    /// ボスの攻撃中に出た3個でも座標がそろわないものが少数ある（理由は未確認）。その場合は<c>null</c>になる。
    /// <paramref name="groupRawXy"/>には調べるEx自身も含めた全部の座標を記録した32ビットの値のまま渡す。ボスの3個は座標のコピーなのでビットまで一致する。
    /// </remarks>
    public static bool? ReisenBossGroup(IReadOnlyList<(uint X, uint Y)> groupRawXy)
    {
        int n = groupRawXy.Count;
        if (n == 1) return false;
        if (n == 3 && groupRawXy[0] == groupRawXy[1] && groupRawXy[1] == groupRawXy[2])
            return true;
        return null;
    }

    /// <summary><paramref name="birthTick"/>に<paramref name="side"/>のサイドへ出た鈴仙のExの座標を集める。調べるEx自身も含む。</summary>
    /// <remarks>枠の区間が<paramref name="birthTick"/>から始まるExだけを集める。<c>kind</c>だけで選ぶと前のtickから出ていた鈴仙のExも入ってしまう。</remarks>
    private static List<(uint X, uint Y)> ReisenBossSiblings(Window w, int side, int birthTick)
    {
        int want = 2 - side;
        var outList = new List<(uint, uint)>();
        foreach (var slot in Slots(w))
        {
            var kind = w.Raw(CoordRing.ColKind(slot), birthTick);
            if (kind is null || kind.Value != AnalysisTables.ExReisenUpdateFp) continue;
            var seg = SlotSegments.At(w, slot, birthTick);
            if (seg is null || seg.Value.Start != birthTick) continue;
            var sd = w.Raw(ColSide(slot), birthTick);
            if (sd is null || (int)sd.Value != want) continue;
            var x = w.Raw(CoordRing.ColX(slot), birthTick);
            var y = w.Raw(CoordRing.ColY(slot), birthTick);
            if (x is null || y is null) continue;
            outList.Add((x.Value, y.Value));
        }
        return outList;
    }

    /// <summary>tick <paramref name="i"/>に枠<paramref name="slot"/>にいるExがボスの攻撃で出たか。<c>null</c> = 分からない。</summary>
    /// <remarks>
    /// 種類番号の記録（<see cref="SpawnTypeOf"/>）があればそれだけで決まる。
    /// 記録がなければ出現したtickを探し、そのtickの値から<see cref="BornFromBoss"/>で推定する。鈴仙だけは<see cref="ReisenBossGroup"/>で推定する。
    /// 推定では被弾窓より前に出たExが<c>null</c>になる。枠が空いているtickは記録があってもなくても<c>null</c>。
    /// <paramref name="side"/>はExが出ている盤面のサイド（1 / 2）。Exを出したボスも同じサイドにいる。
    /// </remarks>
    public static bool? FromBoss(Window w, int slot, int i, int side)
    {
        var seg = SlotSegments.At(w, slot, i);
        if (seg is null) return null;
        if (SpawnTypeOf(w.Raw(ColVariant(slot), i)) is int type) return BossTypes.Contains(type);
        // 被弾窓の先頭から続くExは先頭で出たのか前からいたのか区別できない
        if (seg.Value.Start <= 0) return null;
        int head = seg.Value.Start;
        var cache = CacheOf(w);
        lock (cache)
        {
            var key = (slot, head, side);
            // nullも求めた結果なので保持しているかは値ではなくTryGetValueの戻り値で見る
            if (cache.Boss.TryGetValue(key, out var got)) return got;
            var kind = w.Raw(CoordRing.ColKind(slot), head);
            bool? made = kind is not null && kind.Value == AnalysisTables.ExReisenUpdateFp
                ? ReisenBossGroup(ReisenBossSiblings(w, side, head))
                : BornFromBoss(kind, w.Raw(ColTimer(slot), head), w.MainAt($"p{side}_boss_type", head));
            cache.Boss[key] = made;
            return made;
        }
    }

    /// <summary>この被弾窓にEx枠の列があるか。v3以前の被弾窓にはない。</summary>
    /// <remarks>Exが1個も出なかった被弾窓と区別するために使う。値が全部0かでは区別できない。</remarks>
    public static bool HasExSlots(Window w) => CoordRing.SlotCountHasEx(w.Meta.SlotCount);

    // ExSuffixesの何番目か
    // Exの配列は1Pと2Pで共通の1本。枠番号は空いている枠を先頭から探して決まる（0x00415256）。枠番号から撃った側は分からないので必ずex_sideの列を見る
    private const int SuffixTimerIdx = 0, SuffixSideIdx = 1, SuffixVariantIdx = 2;

    /// <summary>Ex枠の<c>ex_timer</c>の列名。Ex枠でない番号を渡すと例外になる。</summary>
    public static string ColTimer(int slot) => ExCol(slot, SuffixTimerIdx);
    /// <summary>Ex枠の<c>ex_side</c>（撃った側。0 = 1P、1 = 2P）の列名。</summary>
    public static string ColSide(int slot) => ExCol(slot, SuffixSideIdx);
    /// <summary>Ex枠の<c>ex_variant</c>の列名。v5で増えた列。</summary>
    public static string ColVariant(int slot) => ExCol(slot, SuffixVariantIdx);

    private static string ExCol(int slot, int which) => ExBase(slot) + ExSuffixes[which];

    private static string ExBase(int slot) =>
        CoordRing.IsExSlot(slot) ? CoordRing.BaseName(slot)
                                 : throw new ArgumentException($"slot {slot}はEx枠ではありません");

    /// <summary>この被弾窓に記録されているEx枠の番号。古い被弾窓は枠が少ないので列がない枠を読まないよう<c>slot_count</c>までにする。</summary>
    public static IReadOnlyList<int> Slots(Window w)
    {
        var cache = CacheOf(w);
        lock (cache)
        {
            if (cache.Slots is not null) return cache.Slots;
            var outList = new List<int>();
            int end = Math.Min(w.Meta.SlotCount, AnalysisTables.CoordBaseEx + AnalysisTables.CoordExSlots);
            for (int slot = AnalysisTables.CoordBaseEx; slot < end; slot++)
                if (CoordRing.IsExSlot(slot)) outList.Add(slot);
            cache.Slots = outList;
            return outList;
        }
    }

    /// <summary>枠の座標がtickごとにどちらの座標系で記録されているか。<c>true</c> = 画面座標、<c>false</c> = 盤内座標、<c>null</c> = 分からない。</summary>
    /// <remarks>
    /// Exの座標は相手のサイドへ飛ぶ間は画面座標で着弾したtickから盤内座標になる。着弾すると<c>ex_timer</c>が1に戻り、座標が一度に(−160, −16)か(−480, −16)ずれる。
    /// 1tickだけでは決まらないので同じExが枠にいる間（生存していて<c>kind</c>と<c>ex_side</c>が変わらない間）をまとめて調べる。
    /// 分からないtickの座標は直さずに使う。
    /// </remarks>
    public static bool?[] ScreenFlags(Window w, int slot)
    {
        var cache = CacheOf(w);
        lock (cache)
        {
            if (cache.Screen.TryGetValue(slot, out var got)) return got;
            var made = ComputeScreenFlags(
                w.TickCount, slot,
                Column(w, CoordRing.ColState(slot)), Column(w, CoordRing.ColKind(slot)),
                Column(w, ColTimer(slot)), Column(w, ColSide(slot)), Column(w, CoordRing.ColX(slot)));
            cache.Screen[slot] = made;
            return made;
        }
    }

    /// <summary><see cref="ScreenFlags"/>の計算。<c>kind</c>・<c>ex_timer</c>・<c>ex_side</c>のどれかの列がなければ全tickが<c>null</c>になる（v3以前の被弾窓と読む列を絞った被弾窓）。</summary>
    public static bool?[] ComputeScreenFlags(int n, int slot, uint[]? st, uint[]? kd,
                                             uint[]? tm, uint[]? sd, uint[]? xs)
    {
        var outv = new bool?[n];
        if (kd is null || tm is null || sd is null) return outv;
        var life = new List<int>();
        for (int i = 0; i <= n; i++)
        {
            bool ok = i < n;
            if (ok)
            {
                var s = At(st, i);
                ok = st is null || (s is not null && CoordRing.SlotIsAlive(slot, s.Value));
            }
            if (ok) ok = At(kd, i) is not null && At(tm, i) is not null && At(sd, i) is not null;
            // 枠は使い回されるのでkindかex_sideが変わったら別のExとして分ける。分けないと前にいたExの着弾を使ってしまう
            if (ok && life.Count > 0 && (At(kd, i) != At(kd, life[0]) || At(sd, i) != At(sd, life[0])))
            { JudgeLife(life); life.Clear(); }
            if (ok) life.Add(i);
            else if (life.Count > 0) { JudgeLife(life); life.Clear(); }
        }
        return outv;

        void JudgeLife(List<int> ln)
        {
            int exSide = (int)sd![ln[0]];
            int? exType = KindParts(kd![ln[0]]).ExType;
            if (exType is not null && ScreenXyExTypes.Contains(exType.Value)) { Fill(ln, true); return; }
            if (exType is not null && BoardXyExTypes.Contains(exType.Value)) { Fill(ln, false); return; }
            int frames = exType is not null && ExFlightFrames.TryGetValue(exType.Value, out var fr)
                         ? fr : AnalysisTables.ExFlightFramesDefault;
            // ex_sideは撃った側なので飛んでいく先のサイドの原点を使う
            double ox = ScreenOrigin.TryGetValue(2 - exSide, out var org) ? org.X : 0.0;
            // ex_timerが0のtickにはまだ座標が書かれていないので調べる対象から外してnullのままにする
            var live = ln.Where(k => tm![k] != 0).ToList();
            for (int pos = 1; pos < ln.Count; pos++)
            {
                int k = ln[pos], p = ln[pos - 1];
                long t = tm![k], pt = tm[p];
                if (!(t < pt && pt == frames)) continue;
                var x = Float(xs, k); var px = Float(xs, p);
                if (x is null || px is null || Math.Abs((x.Value - px.Value) + ox) > AnalysisTables.ExJumpTol) continue;
                Fill(live.Where(j => j < k), true);      // 着弾より前は画面座標
                Fill(live.Where(j => j >= k), false);    // 着弾から後は盤内座標
                return;
            }
            // 着弾が記録にない。ex_timerが飛ぶ長さを超えるのは着弾した後だけなので盤内座標
            if (live.Any(k => tm![k] > frames)) { Fill(live, false); return; }
            // 盤面の外のxがあれば画面座標
            foreach (var k in live)
            {
                var x = Float(xs, k);
                if (x is not null && Math.Abs(x.Value) > AnalysisTables.ExBoardXLimit) { Fill(live, true); return; }
            }
            // どれにも当てはまらなければnullのまま
        }

        void Fill(IEnumerable<int> idx, bool v) { foreach (var k in idx) outv[k] = v; }
    }

    /// <summary>画面座標で記録されたExの座標を盤内座標に直す。Ex枠でなければそのまま返す。</summary>
    /// <remarks>盤面・当たった相手の候補・軌跡で座標がずれないよう、Exの座標はどこで使うときもこの関数を通す。</remarks>
    public static (double? X, double? Y) BoardXy(Window w, int slot, int i, double? x, double? y)
    {
        if (x is null || y is null || !CoordRing.IsExSlot(slot)) return (x, y);
        return BoardXyCore(ScreenFlags(w, slot), Column(w, ColSide(slot)), i, x, y);
    }

    /// <summary><see cref="BoardXy"/>の計算。</summary>
    public static (double? X, double? Y) BoardXyCore(bool?[] screen, uint[]? sideCol,
                                                     int i, double? x, double? y)
    {
        if (x is null || y is null) return (x, y);
        if ((uint)i >= (uint)screen.Length || screen[i] != true) return (x, y);   // 盤内座標か、分からない
        var v = At(sideCol, i);
        if (v is null) return (x, y);
        // ex_sideの値が壊れていて原点が決まらないtickは直さない
        if (!ScreenOrigin.TryGetValue(2 - (int)v.Value, out var org)) return (x, y);
        return (x - org.X, y - org.Y);
    }

    /// <summary>相手のサイドへ飛んでいる途中か。座標系が分からないtickは判定を根拠なく消さないよう<c>false</c>にする。</summary>
    public static bool InFlight(Window w, int slot, int i)
    {
        var flags = ScreenFlags(w, slot);
        return (uint)i < (uint)flags.Length && flags[i] == true;
    }

    /// <summary>1tickの区分。<c>TickFrozen</c> = updateが動いていない、<c>TickStep</c> = updateが動いた、<c>TickBreak</c> = 前のtickから続いていない。</summary>
    public const int TickFrozen = 0, TickStep = 1, TickBreak = 2;

    /// <summary>枠の各tickでExのupdateが動いたかとそれまでに動いた回数を求める。</summary>
    /// <remarks>
    /// 咲夜の子の円の位置は32個の座標のバッファ（<c>state+0x10</c>〜<c>0x184</c>、12バイトずつ）から決まり、updateが動くたびに1つずれる（<c>0x00442C0A</c>〜）。凍結中はずれないのでtickの数でさかのぼると後ろの円が先頭に追いついてしまう。
    /// updateが動いたかは枠の<c>ex_timer</c>と前のtickの差で決める。
    /// 0 = 動いていない（凍結中）
    /// 1 = 動いた
    /// それ以外 = 動いたが状態が変わって0から数え直した（鈴仙の飛行→炸裂、チルノの弧→落下）
    /// 画面に出す凍結の区間（<c>FreezeSpans</c>）は使わない。片方のサイドが止まっただけでも凍結になり、推定も含むのでこの枠のupdateが動いたかは分からない。
    /// </remarks>
    public static ExFrozen Frozen(Window w, int slot)
    {
        var cache = CacheOf(w);
        lock (cache)
        {
            if (cache.Frozen.TryGetValue(slot, out var got)) return got;
            var made = ComputeFrozen(w.TickCount, slot,
                                     Column(w, CoordRing.ColState(slot)), Column(w, ColTimer(slot)));
            cache.Frozen[slot] = made;
            return made;
        }
    }

    /// <summary><see cref="Frozen"/>の計算。</summary>
    public static ExFrozen ComputeFrozen(int n, int slot, uint[]? st, uint[]? tm)
    {
        var marks = new int[n];
        var steps = new int[n];
        var lifeHead = new int[n];
        var pushAt = new List<int> { 0 };
        for (int i = 0; i < n; i++) marks[i] = TickBreak;   // 先頭のtickには前のtickがない
        for (int i = 1; i < n; i++)
        {
            var t = At(tm, i); var pt = At(tm, i - 1);
            // stateの列がない被弾窓では枠が空いているかを見ない
            var a = At(st, i); var b = At(st, i - 1);
            bool alive = st is null || (a is not null && a.Value != 0 && b is not null && b.Value != 0);
            int m;
            if (t is null || pt is null || !alive) m = TickBreak;
            else
            {
                long d = (long)t.Value - pt.Value;
                m = d == 0 ? TickFrozen : d == 1 ? TickStep : TickBreak;
            }
            marks[i] = m;
            steps[i] = steps[i - 1] + (m == TickFrozen ? 0 : 1);
            if (steps[i] != steps[i - 1]) pushAt.Add(i);
            // ここから別のExか数え直しになる
            lifeHead[i] = m == TickBreak ? i : lifeHead[i - 1];
        }
        return new ExFrozen(marks, steps, pushAt.ToArray(), lifeHead);
    }

    /// <summary>updateの<paramref name="back"/>回前のtick。0なら<paramref name="i"/>自身。</summary>
    /// <remarks><c>TickBreak</c>より前にはさかのぼらず<c>null</c>を返す。枠は使い回されるのでさかのぼると前にいたExの位置を読んでしまう。</remarks>
    public static int? TrailTickCore(ExFrozen fz, int i, int back)
    {
        if ((uint)i >= (uint)fz.Steps.Length) return null;
        if (back <= 0) return i;
        int head = fz.LifeHead[i];
        int want = fz.Steps[i] - back;
        return want >= fz.Steps[head] ? fz.PushAt[want] : null;
    }

    /// <summary>updateの<paramref name="back"/>回前のtick。出現してからの回数が足りなければ出現したtick。</summary>
    /// <remarks>
    /// 咲夜の子は32個の座標のバッファを出現した位置で埋めてから動き出す（<c>0x00442BD0</c>の初期化）。回数が足りない間は後ろの円も出現した位置にある。
    /// 出現したtickが記録になければ<c>null</c>。被弾窓の先頭の位置で代用しない。
    /// </remarks>
    public static int? TrailTick(Window w, int slot, int i, int back) =>
        (uint)i >= (uint)w.TickCount ? null
        : TrailTickWith(Frozen(w, slot), slot, Column(w, CoordRing.ColState(slot)),
                        Column(w, ColTimer(slot)), i, back);

    /// <summary><see cref="TrailTick"/>の計算。</summary>
    public static int? TrailTickWith(ExFrozen fz, int slot, uint[]? st, uint[]? tm, int i, int back)
    {
        if ((uint)i >= (uint)fz.Steps.Length) return null;
        return TrailTickCore(fz, i, back) ?? SpawnTickCore(slot, st, tm, fz.LifeHead[i]);
    }

    /// <summary><paramref name="head"/>でExが出現したなら座標が書かれた最初のtick。出現でなければ<c>null</c>。</summary>
    /// <remarks>
    /// 前のtickで枠が空いていたときだけ出現とみなす。<c>TickBreak</c>は状態が変わって数え直したときにも付くがそのときはバッファが埋め直されない。
    /// <c>ex_timer</c>が0のtickには前にいたExの座標が残っているので次のtickを返す。
    /// </remarks>
    public static int? SpawnTickCore(int slot, uint[]? st, uint[]? tm, int head)
    {
        if (head <= 0) return null;
        var prev = At(st, head - 1);
        if (prev is null || CoordRing.SlotIsAlive(slot, prev.Value)) return null;   // 前からいたか、読めない
        var t = At(tm, head);
        if (t is not null && t.Value == 0)
        {
            int nxt = head + 1;
            var s = At(st, nxt);
            if (s is null || !CoordRing.SlotIsAlive(slot, s.Value)) return null;
            return nxt;
        }
        return head;
    }

    /// <summary>出現した直後で座標がまだ書かれていないtickか。前にいたExの座標が残っている。</summary>
    public static bool PositionUnwrittenCore(int slot, uint[]? st, uint[]? tm, int i)
    {
        if (i <= 0 || At(tm, i) is not { } t || t != 0) return false;
        return At(st, i - 1) is { } prev && !CoordRing.SlotIsAlive(slot, prev);
    }

    private static bool PositionUnwritten(Window w, int slot, int i) =>
        PositionUnwrittenCore(slot, Column(w, CoordRing.ColState(slot)), Column(w, ColTimer(slot)), i);

    /// <summary>軌跡から撃った側が<paramref name="want"/>でないtickを消す。戻り値: 残ったtickがあるかどうか。</summary>
    /// <remarks>Ex枠は両方のサイドで使い回されるので枠ごとではなくtickごとに調べる。</remarks>
    public static bool KeepSideCore(TrailPoint?[] trail, uint[]? side, int want)
    {
        bool any = false;
        for (int i = 0; i < trail.Length; i++)
        {
            if (trail[i] is null) continue;
            if (At(side, i) is { } sd && (int)sd == want) any = true;
            else trail[i] = null;
        }
        return any;
    }

    /// <summary>枠のExが止まっているかをtickごとに求める。</summary>
    /// <remarks>
    /// updateが動いたのに座標が前のtickと完全に同じなら止まっているとみなす。
    /// 凍結中のtickは直前の結果を引き継ぐ。<c>false</c>にすると凍結している間だけ鈴仙の炸裂の円が盤面から消えてしまう。
    /// 座標は記録した値のまま比べる。座標系が変わる着弾のtickは<c>ex_timer</c>が1に戻るので<c>TickBreak</c>になり、比べる対象に入らない。
    /// </remarks>
    public static bool[] Still(Window w, int slot)
    {
        var cache = CacheOf(w);
        lock (cache)
        {
            if (cache.Still.TryGetValue(slot, out var got)) return got;
            var made = ComputeStill(w.TickCount, Frozen(w, slot).Marks,
                                    Column(w, CoordRing.ColX(slot)), Column(w, CoordRing.ColY(slot)));
            cache.Still[slot] = made;
            return made;
        }
    }

    /// <summary><see cref="Still"/>の計算。</summary>
    public static bool[] ComputeStill(int n, int[] marks, uint[]? xs, uint[]? ys)
    {
        var outv = new bool[n];
        bool prev = false;                 // 凍結中のtickに引き継ぐ結果
        for (int i = 1; i < n; i++)
        {
            int m = i < marks.Length ? marks[i] : TickBreak;
            if (m == TickFrozen) { outv[i] = prev; continue; }   // 凍結中
            if (m != TickStep) { prev = false; continue; }       // 数え直し・読めない・空き枠
            var px = Float(xs, i - 1); var cx = Float(xs, i);
            bool ok = px is not null && cx is not null && px.Value == cx.Value;
            if (ok)
            {
                var py = Float(ys, i - 1); var cy = Float(ys, i);
                ok = py is not null && cy is not null && py.Value == cy.Value;
            }
            outv[i] = prev = ok;
        }
        return outv;
    }

    /// <summary>チルノの氷柱に判定があるかどうか。飛んでいる途中でなく、xが盤面の中にあれば判定がある。</summary>
    /// <remarks>
    /// 氷柱は弧を描いて相手のサイドへ飛び（ボスの攻撃では直接置かれる）、その後は真下へ落ちる。判定があるのは落ちる間だけ。
    /// 前のtickのxと比べる方法（<see cref="ComputeStill"/>）は使わない。被弾窓の先頭と状態が変わったtickには比べる相手がなく、判定が消えてしまうため。
    /// yは条件に入れない。着弾した直後の氷柱はyがほぼ0で盤面の上端（<see cref="BoardGeometry.FieldY0"/> = 16）より上にあるため。
    /// <paramref name="x"/>には<see cref="BoardXy"/>で直した盤内座標を渡す。
    /// </remarks>
    public static bool LandedXCore(bool inFlight, double x) =>
        !inFlight && x >= BoardGeometry.FieldX0 && x <= BoardGeometry.FieldX1;

    /// <summary>鈴仙のExが止まっている区間の区分。</summary>
    /// <remarks>
    /// <c>BurstNone</c> = 止まっていない
    /// <c>BurstFirst</c> = 炸裂。判定がある
    /// <c>BurstLater</c> = 炸裂した後の後始末。判定がない
    /// <c>BurstUnknown</c> = 炸裂か後始末か分からない
    /// </remarks>
    public const int BurstNone = 0, BurstFirst = 1, BurstLater = 2, BurstUnknown = 3;

    /// <summary>鈴仙のExが止まっている区間が炸裂か後始末かをtickごとに求める。</summary>
    /// <remarks>
    /// 鈴仙のEx（<c>0x00443DF0</c>）はstate 2で30フレーム炸裂し、state 3の30フレームで後始末をする。state 3は判定を登録しない（<c>0x00444047</c>〜<c>0x00444109</c>に<c>call 0x440d30</c>がない）。
    /// どちらも同じ場所に止まっていてstate 3の前に<c>ex_timer</c>も0に戻る（<c>0x00444039: call 0x401500</c>）。時間と座標だけで描くと円が広がる様子を2回描いてしまう。
    /// Exが出てから消えるまでの止まっている区間を順に数え、上から順に当てはめる。
    /// 1. 2つ目以降の区間 = 後始末
    /// 2. 後ろに別の区間がある = 炸裂
    /// 3. 区間より前に座標が動いた（飛んでいた） = 炸裂
    /// 4. 区間の終わりで枠が空く = 後始末
    /// 5. どれでもない = 分からない
    /// </remarks>
    public static int[] Burst(Window w, int slot)
    {
        var cache = CacheOf(w);
        lock (cache)
        {
            if (cache.Burst.TryGetValue(slot, out var got)) return got;
            var made = ComputeBurst(w.TickCount, slot, Column(w, CoordRing.ColState(slot)),
                                    Still(w, slot),
                                    Column(w, CoordRing.ColX(slot)), Column(w, CoordRing.ColY(slot)));
            cache.Burst[slot] = made;
            return made;
        }
    }

    /// <summary><see cref="Burst"/>の計算。</summary>
    public static int[] ComputeBurst(int n, int slot, uint[]? st, bool[] still, uint[]? xs, uint[]? ys)
    {
        // stateの列がない被弾窓では枠が空いているかを見ない
        var alive = new bool[n];
        for (int i = 0; i < n; i++)
        {
            var s = At(st, i);
            alive[i] = st is null || (s is not null && s.Value != 0 && CoordRing.SlotIsAlive(slot, s.Value));
        }
        // 飛んでいたかは座標で調べる。stillは数え直しのtickでもfalseになるので使えない
        var moved = new bool[n];
        for (int i = 1; i < n; i++)
        {
            var px = Float(xs, i - 1); var cx = Float(xs, i);
            var py = Float(ys, i - 1); var cy = Float(ys, i);
            if (px is null || cx is null || py is null || cy is null) continue;
            moved[i] = px.Value != cx.Value || py.Value != cy.Value;
        }
        var outv = new int[n];
        int a0 = 0;
        while (a0 < n)
        {
            if (!alive[a0]) { a0++; continue; }
            int j = a0;
            while (j < n && alive[j]) j++;
            // 1つ目の区間の区分は後ろに別の区間があるかどうかで変わる。先に全部の区間を集める
            var runs = new List<(int A, int B, bool MovedBefore)>();
            bool seenMove = false;
            int k = a0;
            while (k < j)
            {
                if (!(k < still.Length && still[k]))
                {
                    // 先頭のtickは前のtickに別のExがいたかもしれないので動いたとみなさない
                    seenMove = seenMove || (k > a0 && moved[k]);
                    k++;
                    continue;
                }
                int m = k;
                while (m < j && m < still.Length && still[m]) m++;
                runs.Add((k, m, seenMove));
                k = m;
            }
            for (int nth = 0; nth < runs.Count; nth++)
            {
                var (a, b, movedBefore) = runs[nth];
                int v = nth > 0 ? BurstLater             // 2つ目以降
                      : runs.Count > 1 ? BurstFirst      // 後ろに別の区間がある
                      : movedBefore ? BurstFirst         // 飛んでいた
                      : (b == j && j < n) ? BurstLater   // 区間の終わりで枠が空く
                      : BurstUnknown;                    // 区間の両側が記録にない
                for (int t = a; t < b; t++) outv[t] = v;
            }
            a0 = j;
        }
        return outv;
    }

    /// <summary>文のExの判定の中心（1フレーム先の位置）。求められなければ<c>null</c>。</summary>
    /// <remarks>文のExは移動した後の座標に速度をもう一度足した位置へ円を登録する（<c>0x00449503</c>〜<c>0x00449531</c>）。この位置は次のtickに記録される座標と同じになる。次のtickの記録がなければ直前の3tickから計算する。</remarks>
    public static (double X, double Y)? NextTickCenter(Window w, int slot, int i)
    {
        var seg = SlotSegments.At(w, slot, i);
        if (seg is null) return null;
        // 枠は使い回されるので同じExがいる区間の外は使わない
        (double X, double Y)? PosAt(int j)
        {
            if (j < seg.Value.Start || j > seg.Value.End || j < 0 || j >= w.TickCount) return null;
            // 画面座標のtickもあるので盤内座標に直す
            var (qx, qy) = BoardXy(w, slot, j,
                                   w.Float(CoordRing.ColX(slot), j), w.Float(CoordRing.ColY(slot), j));
            return qx is null || qy is null ? null : (qx.Value, qy.Value);
        }
        var next = PosAt(i + 1);
        if (next is not null) return next;
        var p0 = PosAt(i); var p1 = PosAt(i - 1); var p2 = PosAt(i - 2);
        if (p0 is null || p1 is null || p2 is null) return null;
        return ExtrapolateNext(p0.Value, p1.Value, p2.Value);
    }

    /// <summary>続いた3tickの位置から次のtickの位置を計算する。<paramref name="p0"/>が最新。</summary>
    /// <remarks>文のExは向きが変わらず速さが毎フレーム0.1ずつ増える（<c>0x0044940E: fadds 0x48e4b0</c>）。位置の差の増え方が一定なので近似ではなく次の位置そのものになる。</remarks>
    public static (double X, double Y) ExtrapolateNext(
        (double X, double Y) p0, (double X, double Y) p1, (double X, double Y) p2)
        => (3.0 * p0.X - 3.0 * p1.X + p2.X, 3.0 * p0.Y - 3.0 * p1.Y + p2.Y);

    /// <summary>Ex 1個のこのtickの判定の形。判定がなければ<c>null</c>。</summary>
    /// <remarks>
    /// 次のどれかなら判定がない。
    /// 1. 判定を持たない種類
    /// 2. 相手のサイドへ飛んでいる途中
    /// 3. <c>ex_timer</c>が判定のある時間の外（<see cref="HitboxArm"/>と<see cref="ExHitbox.GateLo"/>〜<see cref="ExHitbox.GateHi"/>）
    /// 4. チルノで落ちる途中ではない
    /// 5. 鈴仙で止まっていないか炸裂と分からない
    /// 判定があっても中心か半径が分からなければ<c>null</c>を返す。
    /// </remarks>
    /// <param name="timer">記録した<c>ex_timer</c>。この関数の中で<see cref="TimerInner"/>を使って直す。</param>
    /// <param name="xStill">チルノの氷柱に判定があるか（<see cref="LandedXCore"/>の戻り値）。</param>
    /// <param name="trailAt">updateの指定した回数だけ前の位置を盤内座標で返す関数。分からなければ<c>null</c>を返す。<see cref="ExHitbox.Trail"/>を持つ種類だけで呼ぶ。</param>
    /// <param name="centerAt">判定の中心を返す関数。<see cref="ExHitbox.Center"/>を持つ種類だけで呼ぶ。</param>
    public static ExShape? ShapeCore(ExHitbox? box, int? exType, double x, double y, uint? timer,
                                     double? radius, bool inFlight, bool still, bool xStill,
                                     int burstPhase, Func<int, (double X, double Y)?>? trailAt,
                                     Func<(double X, double Y)?>? centerAt = null)
    {
        if (box is null) return null;
        if (inFlight) return null;
        var inner = TimerInner(timer);
        var arm = HitboxArm(exType);
        if (arm is not null && (inner is null || inner < arm.Value)) return null;   // 出現してしばらくは判定がない
        if (inner is not null
            && ((box.GateLo is not null && inner < box.GateLo.Value)
                || (box.GateHi is not null && inner > box.GateHi.Value))) return null;
        // チルノ。落ちる間もex_timerが0から数え直されるので時間では飛んでいる途中と区別できない
        if (box.NotMovingX && !xStill) return null;
        if (box.Still)
        {
            // 鈴仙。飛んでいる途中もex_timerが判定のある時間を通る
            if (!still) return null;
            // 後始末の区間と炸裂か分からない区間には描かない
            if (burstPhase != BurstFirst) return null;
        }
        if (box.Center is not null)
        {
            if (box.Center != "next_tick")
                throw new InvalidOperationException($"知らないcenterの指定です: {box.Center}");
            var c = centerAt?.Invoke();
            if (c is null) return null;      // 中心が分からなければ描かない
            (x, y) = (c.Value.X, c.Value.Y);
        }
        if (box.Kind == "aabb")
        {
            if (box.W is null || box.H is null) return null;
            return new ExShape { Rect = (x, y, box.W.Value, box.H.Value) };
        }
        // radiusには幽香の変種で決まる半径も入っている
        double? r = radius ?? box.R;
        if (box.Formula == "reisen") r = ReisenRadius(inner);
        if (r is null) return null;                     // 半径が分からなければ描かない
        if (box.Trail is null || box.Trail.Count == 0)
            return new ExShape { Circles = [(x, y, r.Value)] };
        if (trailAt is null) return null;
        // tickの数ではなくupdateの回数でさかのぼる（理由はFrozen）
        var circles = new List<(double, double, double)>();
        foreach (var back in box.Trail)
        {
            var p = trailAt(back);
            if (p is not null) circles.Add((p.Value.X, p.Value.Y, r.Value));
        }
        return circles.Count > 0 ? new ExShape { Circles = circles } : null;
    }

    /// <summary>tick <paramref name="i"/>に<paramref name="side"/>（1 / 2）の盤面に出ているEx。</summary>
    /// <remarks>
    /// <c>ex_side</c>は撃った側（0 = 1P、1 = 2P）でExは相手のサイドに出る。そのため<c>ex_side == 2 - side</c>のExを返す。
    /// 判定や半径が分からないExも返す。Exは弾・敵・レーザーの記録には入っていないので除くと当たった相手が盤面に出なくなる。
    /// </remarks>
    public static List<ExItem> At(Window w, int i, int side)
    {
        int want = 2 - side;
        var outList = new List<ExItem>();
        foreach (var slot in Slots(w))
        {
            var st = w.Raw(CoordRing.ColState(slot), i);
            if (st is null || !CoordRing.SlotIsAlive(slot, st.Value)) continue;
            // 読めなければ表にない種類として扱う
            var parts = KindParts(w.Raw(CoordRing.ColKind(slot), i) ?? 0u, w.Raw(ColVariant(slot), i));
            // 読めなければ0（1Pが撃った）として扱う
            int exSide = (int)(w.Raw(ColSide(slot), i) ?? 0u);
            if (exSide != want) continue;
            if (PositionUnwritten(w, slot, i)) continue;
            var (x, y) = BoardXy(w, slot, i,
                                 w.Float(CoordRing.ColX(slot), i), w.Float(CoordRing.ColY(slot), i));
            if (x is null || y is null) continue;
            var timer = w.Raw(ColTimer(slot), i);
            var box = parts.Hitbox;
            bool inFlight = InFlight(w, slot, i);
            // 半径はbox.Rではなくparts.Radiusを渡す。幽香の半径は変種で決まり、box.Rには入っていない
            var shape = ShapeCore(box, parts.ExType, x.Value, y.Value, timer, parts.Radius,
                                  inFlight, StillAt(w, slot, i, timer),
                                  LandedXCore(inFlight, x.Value), BurstAt(w, slot, i),
                                  back =>
                                  {
                                      var j = TrailTick(w, slot, i, back);
                                      if (j is null) return null;
                                      var s = w.Raw(CoordRing.ColState(slot), j.Value);
                                      // 枠が空いていたtickには円を置かない
                                      if (s is null || !CoordRing.SlotIsAlive(slot, s.Value)) return null;
                                      var (px, py) = BoardXy(w, slot, j.Value,
                                                             w.Float(CoordRing.ColX(slot), j.Value),
                                                             w.Float(CoordRing.ColY(slot), j.Value));
                                      return px is null || py is null ? null : (px.Value, py.Value);
                                  },
                                  () => NextTickCenter(w, slot, i));
            outList.Add(new ExItem
            {
                Slot = slot, X = x.Value, Y = y.Value,
                Radius = parts.Radius, Name = parts.ExName, ExType = parts.ExType,
                Timer = timer, ExSide = want, Variant = parts.Variant,
                HasHitbox = box is not null, Hitbox = box, Shape = shape,
                FromBoss = FromBoss(w, slot, i, side),
            });
        }
        return outList;
    }

    /// <summary>Ex枠1つの<paramref name="upto"/>までの軌跡（盤内座標）。</summary>
    /// <remarks>
    /// Exは座標を直す必要があるので<see cref="HitCandidates.Trail"/>では求められない。
    /// 別のExに替わったことは枠が空いたか<c>kind</c>が変わったことで見分ける。弾や敵と違い座標が大きく動いても区切らない。
    /// </remarks>
    public static TrailPoint?[] Trail(Window w, int slot, int upto, int? at = null)
    {
        if (!CoordRing.IsExSlot(slot))
            throw new ArgumentException($"slot {slot}はEx枠ではありません");
        return HitCandidates.TrailCore(w.TickCount, upto, at,
            i => SlotSegments.At(w, slot, i),
            i =>
            {
                if (PositionUnwritten(w, slot, i)) return new TrailPoint(null, null);
                var (x, y) = BoardXy(w, slot, i,
                                     w.Float(CoordRing.ColX(slot), i), w.Float(CoordRing.ColY(slot), i));
                return new TrailPoint(x, y);
            });
    }

    /// <summary><paramref name="side"/>の盤面に出たすべてのExの軌跡。鍵は枠番号。</summary>
    /// <remarks>当たったExだけに絞らない。どれを描くかは呼び出し側が選ぶ。</remarks>
    public static Dictionary<int, TrailPoint?[]> TrailsFor(Window w, int side, int upto, int? at = null)
    {
        var outDict = new Dictionary<int, TrailPoint?[]>();
        int end = Math.Min(upto, w.TickCount - 1);
        int want = 2 - side;
        foreach (var slot in Slots(w))
        {
            var trail = Trail(w, slot, end, at);
            if (KeepSideCore(trail, Column(w, ColSide(slot)), want)) outDict[slot] = trail;
        }
        return outDict;
    }

    /// <summary>tick <paramref name="i"/>にExが止まっているか。先頭のtickと<c>ex_timer</c>を読めないtickは<c>false</c>。</summary>
    public static bool StillAt(Window w, int slot, int i, uint? timer)
    {
        if (i <= 0 || timer is null) return false;
        var flags = Still(w, slot);
        return (uint)i < (uint)flags.Length && flags[i];
    }

    /// <summary>tick <paramref name="i"/>の<see cref="Burst"/>の区分。</summary>
    public static int BurstAt(Window w, int slot, int i)
    {
        var flags = Burst(w, slot);
        return (uint)i < (uint)flags.Length ? flags[i] : BurstNone;
    }

    private static uint[]? Column(Window w, string name) => w.Cols.Has(name) ? w.Cols[name] : null;

    private static uint? At(uint[]? col, int i) =>
        col is not null && (uint)i < (uint)col.Length ? col[i] : null;

    private static double? Float(uint[]? col, int i)
    {
        var v = At(col, i);
        return v is null ? null : CoordRing.UnpackF32(v.Value);
    }

    private sealed class Cache
    {
        public List<int>? Slots;
        public readonly Dictionary<int, bool?[]> Screen = new();
        public readonly Dictionary<int, ExFrozen> Frozen = new();
        public readonly Dictionary<int, bool[]> Still = new();
        public readonly Dictionary<int, int[]> Burst = new();
        // 値のnullは「分からない」という結果
        public readonly Dictionary<(int Slot, int Head, int Side), bool?> Boss = new();
    }

    private static readonly ConditionalWeakTable<Window, Cache> Caches = new();

    private static Cache CacheOf(Window w) => Caches.GetValue(w, static _ => new Cache());
}

/// <summary>Ex枠1つの凍結の区分とupdateが動いた回数（<see cref="ExItems.Frozen"/>の戻り値）。</summary>
/// <param name="Marks">tickごとの区分（<see cref="ExItems.TickFrozen"/> / <see cref="ExItems.TickStep"/> / <see cref="ExItems.TickBreak"/>）。</param>
/// <param name="Steps">被弾窓の先頭からそのtickまでにupdateが動いた回数。<c>TickBreak</c>のtickも1回と数える。</param>
/// <param name="PushAt">添字の回数に最初に達したtick。</param>
/// <param name="LifeHead">tickごとの、さかのぼってよい先頭のtick。各tickから前へ見て最初に当たる<c>TickBreak</c>で、そのtick自身のこともある。</param>
public readonly record struct ExFrozen(int[] Marks, int[] Steps, int[] PushAt, int[] LifeHead);
