using System.Globalization;
using System.Runtime.CompilerServices;
using TH09.Generated;

namespace TH09.Analysis;

/// <summary>弾1発がどこから出たか（由来）と、見た目の番号（sprite）の名前を調べる。盤面の弾の色は由来から決まる。</summary>
/// <remarks>
/// 由来はゲームのメモリにはない。DLLが弾の作成を記録して、座標リングの弾の<c>state</c>の使われていないビットに書く（座標リングv6から）。
/// bit0〜2: ゲームが書いた状態（<see cref="CoordRing.SlotIsAlive"/>）
/// bit3〜7: 弾源ID。弾を作る関数を呼んだ命令ごとの番号で1〜18。0 = 記録がない
/// bit8〜15: 撃った敵の枠の番号 + 1。0 = 分からない
/// 弾源IDの1と2は敵スクリプトの発射命令、9〜13はミスティアの設置物。敵の枠の番号が入るのは1と2だけ。
/// </remarks>
public static partial class BulletOrigin
{

    /// <summary>敵が撃った弾。ミスティアの設置物が撃った弾も含む。</summary>
    public const string OriginEnemy = "enemy";
    /// <summary>白弾ポイントがたまって相手に送った弾。画面の名前は「おくりもの」。見た目が白弾（<c>sprite == 0</c>）の弾と同じではない。</summary>
    public const string OriginWhiteBullet = "white_bullet";
    /// <summary>幽霊の自爆による撃ち返し。</summary>
    public const string OriginGhostPenalty = "ghost_penalty";
    /// <summary>弾アイテムと送り返しの弾。</summary>
    public const string OriginBulletItem = "bullet_item";
    public const string OriginEx = "ex";

    // 色を決める段。TH09.ShellのBoardPalette.PaletteRowsの鍵と同じ文字列にする

    public const string TierBoss = "boss";
    public const string TierEx = "ex";
    public const string TierCard = "card";
    public const string TierLily = "lily";
    public const string TierOther = "other";
    /// <summary><see cref="OriginWhiteBullet"/>の弾。見た目が白弾とは限らない。</summary>
    public const string TierWhiteOrigin = "white_origin";
    public const string TierGhostPenalty = "ghost_penalty";

    private static readonly Dictionary<uint, string> Sites = LoadSites();
    private static readonly Dictionary<string, string> Labels = LoadLabels();
    private static readonly Dictionary<int, (string Name, int Owner)> Sprites = LoadSprites();
    private static readonly HashSet<int> DegenerateChars = LoadDegenerateChars();
    private static readonly Dictionary<uint, (string EnemyClass, int? CardLevel)> ForcedClass = LoadForcedClass();

    /// <summary>弾源IDの表の行数。0なら表を読めていない。</summary>
    public static int SiteCount => Sites.Count;
    public static int LabelCount => Labels.Count;
    /// <summary>名前の分かっているspriteの数。見たことのないspriteは表に入れていないので弾の種類の総数ではない。</summary>
    public static int SpriteCount => Sprites.Count;

    /// <summary>敵の<c>kind</c>でC2とC3を区別できないキャラの数（鈴仙・チルノ・てゐ・幽香・メディスンの5人）。</summary>
    public static int DegenerateCharCount => DegenerateChars.Count;

    /// <summary>撃った敵の記録がなく弾源IDだけで分類を決める弾源の数。</summary>
    public static int ForcedClassCount => ForcedClass.Count;

    private static Dictionary<uint, string> LoadSites() =>
        Packed.Map(AnalysisTables.BulletOriginSitesPacked, nameof(AnalysisTables.BulletOriginSitesPacked),
                   s => uint.Parse(s, CultureInfo.InvariantCulture), s => s);

    private static Dictionary<string, string> LoadLabels() =>
        Packed.Map(AnalysisTables.BulletOriginLabelsPacked, nameof(AnalysisTables.BulletOriginLabelsPacked),
                   s => s, s => s);

    private static Dictionary<int, (string Name, int Owner)> LoadSprites()
    {
        var map = new Dictionary<int, (string, int)>();
        foreach (var f in Packed.Rows(AnalysisTables.BulletSpritesPacked, 3, nameof(AnalysisTables.BulletSpritesPacked)))
        {
            map[int.Parse(f[0], CultureInfo.InvariantCulture)] =
                (f[1], int.Parse(f[2], CultureInfo.InvariantCulture));
        }
        return map;
    }

    private static HashSet<int> LoadDegenerateChars()
    {
        var set = new HashSet<int>();
        foreach (var line in Packed.Lines(AnalysisTables.CardLevelDegenerateCharsPacked))
            set.Add(int.Parse(line, CultureInfo.InvariantCulture));
        return set;
    }

    private static Dictionary<uint, (string, int?)> LoadForcedClass()
    {
        var map = new Dictionary<uint, (string, int?)>();
        foreach (var f in Packed.Rows(AnalysisTables.BulletOriginForcedClassPacked, 3, nameof(AnalysisTables.BulletOriginForcedClassPacked)))
        {
            map[uint.Parse(f[0], CultureInfo.InvariantCulture)] =
                (f[1], f[2].Length == 0 ? null : int.Parse(f[2], CultureInfo.InvariantCulture));
        }
        return map;
    }

    /// <summary>弾の<c>state</c>から弾源IDを取り出す。0なら記録がない。</summary>
    public static uint SiteId(uint state) =>
        (state >> AnalysisTables.CoordOriginSiteShift) & AnalysisTables.CoordOriginSiteMask;

    /// <summary>弾の<c>state</c>から由来を取り出す。弾以外の枠では<c>state</c>の意味が違うので使わない。</summary>
    /// <remarks>使用中の枠かは調べない。先に<see cref="CoordRing.SlotIsAlive"/>で調べる。座標リングv5以前の被弾窓では弾源IDが常に0になる。</remarks>
    public static BulletOriginParts Parts(uint state)
    {
        uint siteId = SiteId(state);
        uint rawEnemy = (state >> AnalysisTables.CoordOriginEnemyShift) & AnalysisTables.CoordOriginEnemyMask;
        Sites.TryGetValue(siteId, out var origin);
        return new BulletOriginParts(
            siteId, origin, LabelOf(origin),
            // 枠0もあるので記録では1を足してある。0（記録なし）と敵の枠が入らない弾源ではnullにする
            origin == OriginEnemy && rawEnemy != 0 ? (int)rawEnemy - 1 : null);
    }

    /// <summary>由来の画面に出す日本語名。</summary>
    public static string? LabelOf(string? origin) =>
        origin is not null && Labels.TryGetValue(origin, out var ja) ? ja : null;

    /// <summary>弾のspriteの名前と持ち主のキャラ。</summary>
    /// <remarks>
    /// 表にない番号は名前が<c>null</c>になる。見たことのない番号に推測で名前を付けない。
    /// 表の持ち主が-1の弾は複数のキャラが使う共通弾なので<c>Shared</c>が<c>true</c>になる。共通弾にキャラの色を塗ると別のキャラの弾に見える。
    /// 違うspriteが同じ名前になることがある（星弾は12と13、小弾は1と3）。
    /// </remarks>
    public static BulletSpriteParts SpriteParts(int sprite)
    {
        if (!Sprites.TryGetValue(sprite, out var row)) return new BulletSpriteParts(sprite, null, null, false);
        bool shared = row.Owner < 0;
        return new BulletSpriteParts(sprite, row.Name, shared ? null : row.Owner, shared);
    }

    /// <summary>由来と撃った敵の分類から色の段を決める。</summary>
    /// <remarks>
    /// 敵の弾はボス・C2/C3・リリーホワイトだけを分ける。妖精・幽霊・分類が分からない敵の弾は<see cref="TierOther"/>になる。
    /// 由来の記録がない弾は<c>null</c>を返す。<see cref="TierOther"/>にすると「その他の弾」と「記録がない弾」が同じ色になる。
    /// </remarks>
    public static string? Tier(string? origin, string? enemyClass)
    {
        if (origin is null) return null;
        if (origin == OriginEx) return TierEx;
        if (origin == OriginWhiteBullet) return TierWhiteOrigin;
        if (origin == OriginEnemy)
        {
            if (enemyClass == AnalysisTables.EnemyClassBoss) return TierBoss;
            if (enemyClass == AnalysisTables.EnemyClassC2C3) return TierCard;
            if (enemyClass == AnalysisTables.EnemyClassLily) return TierLily;
            return TierOther;
        }
        if (origin == OriginGhostPenalty) return TierGhostPenalty;
        // 弾アイテムと送り返しには専用の色がない
        return TierOther;
    }

    /// <summary>サイドとサイド内の敵の番号を座標リングの枠番号にする。その被弾窓にない枠なら<c>null</c>。</summary>
    /// <remarks>由来に入っているのはサイド内の番号で、そのまま枠番号に使うと別の枠を読む。由来の番号は8ビットあり、敵の枠の数（128）を超える値も入りうるので範囲を調べる。</remarks>
    public static int? GlobalEnemySlot(int side, int n, int slotCount)
    {
        if (n < 0 || n >= AnalysisTables.CoordEnemySlots) return null;
        int b = side switch
        {
            1 => AnalysisTables.CoordBaseP1Enemy,
            2 => AnalysisTables.CoordBaseP2Enemy,
            _ => -1,
        };
        if (b < 0) return null;
        int gs = b + n;
        // slotCountがCoordRing.SlotCountより大きくても枠の名前の配列からはみ出さないようにする
        return gs < slotCount && gs < CoordRing.SlotCount ? gs : null;
    }

    // C2 / C3のレベル。enemy_catの値（C2 = 1、C3 = 2）とは違うので「cat + 1」とは計算しない
    private const int CardLevel2 = 2;
    private const int CardLevel3 = 3;

    /// <summary>C2/C3の敵がC2かC3かを返す（2か3）。分からなければ<c>null</c>。</summary>
    /// <param name="kind">敵の<c>kind</c>。分類が<c>EnemyClassC2C3</c>の敵だけを渡す。</param>
    /// <param name="foeChar">その敵を送ったキャラのID。敵がいるサイドの相手側。</param>
    /// <param name="classCounts">同じtickにそのサイドにいる敵の数（<see cref="UnpackClassCounts"/>）。</param>
    /// <remarks>
    /// ふつうは<c>enemy_cat</c>（<c>zEnemy+0x3380</c>のbit10〜11）で決まる。1 = C2、2 = C3。
    /// 鈴仙・チルノ・てゐ・幽香・メディスンはC3でも<c>enemy_cat</c>が1になる。そのため同じtickにいるC2とC3の数で決める。片方だけがいればそのレベルになる。両方いるとどちらの敵か分からないので<c>null</c>を返す。
    /// 弾の見た目では分けない。多くのキャラがC2とC3で同じ見た目の弾を撃つため。
    /// </remarks>
    public static int? CardLevelOf(uint kind, int? foeChar, IReadOnlyList<int>? classCounts)
    {
        // bit16〜23に別の値を入れて記録したバージョンもあるのでゲームが書いた部分だけを残してから読む
        uint cat = ((kind & AnalysisTables.CoordEnemyKindWordMask) >> AnalysisTables.CoordEnemyCatShift)
                   & AnalysisTables.CoordEnemyCatMask;
        if (foeChar is null || !DegenerateChars.Contains(foeChar.Value))
            // 1と2以外はC2/C3ではない
            return cat == AnalysisTables.EnemyCatC2 ? CardLevel2
                 : cat == AnalysisTables.EnemyCatC3 ? CardLevel3 : null;
        if (classCounts is null) return null;
        int c2 = classCounts[0], c3 = classCounts[1];
        if (c2 != 0 && c3 == 0) return CardLevel2;
        if (c3 != 0 && c2 == 0) return CardLevel3;
        // どちらの敵が撃ったかは記録にない。数の多いほうとはみなさない
        return null;
    }

    /// <summary><c>pN_enemy_class_counts</c>をC2・C3・ボスの数に分ける。1つの数は8ビットで下位からこの順に入っている。</summary>
    public static int[] UnpackClassCounts(uint word)
    {
        int bits = AnalysisTables.EnemyClassCountsBits;
        uint mask = (1u << bits) - 1u;
        var outv = new int[AnalysisTables.EnemyClassCountsFields];
        for (int k = 0; k < outv.Length; k++) outv[k] = (int)((word >> (k * bits)) & mask);
        return outv;
    }

    // 主リングの値はdoubleで返る。元がu32の値はdoubleで正確に表せるので誤差は出ない
    private static int? MainInt(double? v) => v is null ? null : (int)Math.Round(v.Value);

    internal static uint? MainWord(double? v) => v is null ? null : (uint)Math.Round(v.Value);

    /// <summary>tick <paramref name="i"/>の時点の情報で弾の由来と撃った敵の分類を調べる。弾の枠でなければ<c>null</c>。</summary>
    /// <remarks>
    /// 撃った敵の分類は次の順に決める。
    /// 1. ミスティアの設置物（弾源9〜13）は撃った敵の記録がないので弾源IDだけで決める
    /// 2. 撃った敵の枠が使用中ならその敵の<c>kind</c>で決める（<see cref="CoordRing.EnemyClass"/>）
    /// 3. 咲夜が送った敵が発射台（<c>kind</c>のbit14）ならボスにする。ボスのs6が出す子で<c>kind</c>にはボスの印がない。魔理沙の発射台はボスのs5・s6の子とExの子の2通りあって区別できないのでボスにしない
    /// 撃った敵の枠がもう空いていれば分類は<c>null</c>のままにする。空いた枠の<c>kind</c>は0なのでそのまま調べると妖精になってしまう。
    /// 弾源IDが0になるのは座標リングv5以前の被弾窓、フックを入れる前に作られた弾、DLLが撃った敵やスロットを特定できなかった弾。
    /// </remarks>
    public static BulletOriginInfo? At(IBulletOriginSource src, int slot, int i)
    {
        if (!src.IsBulletSlot(slot)) return null;
        var st = src.Raw(CoordRing.ColState(slot), i);
        if (st is null) return null;
        var parts = Parts(st.Value);
        var got = new BulletOriginInfo
        {
            Origin = parts.Origin,
            Label = parts.Label,
            SiteId = parts.SiteId,
            Recorded = parts.SiteId != 0 || src.HasBulletOrigin(),
        };
        // 撃った敵の記録がない弾源
        if (ForcedClass.TryGetValue(parts.SiteId, out var forced))
        {
            got.EnemyClass = forced.EnemyClass;
            got.CardLevel = forced.CardLevel;
            return got;
        }
        if (parts.EnemySlot is not int n) return got;
        int? side = src.SideOf(slot);
        int? gs = side is null ? null : GlobalEnemySlot(side.Value, n, src.SlotCount);
        got.EnemySlot = gs;
        if (gs is null) return got;
        // 空いた枠のkindは0で妖精と区別できない
        var est = src.Raw(CoordRing.ColState(gs.Value), i);
        if (est is null || !CoordRing.SlotIsAlive(gs.Value, est.Value)) return got;
        var kd = src.Raw(CoordRing.ColKind(gs.Value), i);
        if (kd is null) return got;
        got.EnemyKind = kd;
        var cls = CoordRing.EnemyClass(kd.Value);
        // 咲夜のボスのs6が出す発射台
        if (cls != AnalysisTables.EnemyClassBoss
            && (kd.Value & AnalysisTables.CoordEnemyLauncherBit) != 0 && side is int launcherSide)
        {
            var launcherFoe = MainInt(src.MainAt(launcherSide == 1 ? TickWords.Record.P2Character
                                                                   : TickWords.Record.P1Character, i));
            if (launcherFoe == AnalysisTables.CharSakuya) cls = AnalysisTables.EnemyClassBoss;
        }
        got.EnemyClass = cls;
        if (got.EnemyClass == AnalysisTables.EnemyClassBoss)
        {
            // pN_boss_subはサイドのボス1体のsub。ボスは同時に1体だけという前提でこの弾を撃ったボスのsubとみなす
            got.BossSub = src.MainAt(side!.Value == 1 ? TickWords.Record.P1BossSub
                                                      : TickWords.Record.P2BossSub, i);
        }
        else if (got.EnemyClass == AnalysisTables.EnemyClassC2C3)
        {
            int sd = side!.Value;
            // 敵を送ったのは相手側のキャラ
            var foe = MainInt(src.MainAt(sd == 1 ? TickWords.Record.P2Character
                                                 : TickWords.Record.P1Character, i));
            // 敵の数は敵がいるサイドの値
            var word = MainWord(src.MainAt(sd == 1 ? TickWords.Record.P1EnemyClassCounts
                                                   : TickWords.Record.P2EnemyClassCounts, i));
            got.CardLevel = CardLevelOf(kd.Value, foe,
                                        word is uint w ? UnpackClassCounts(w) : null);
        }
        return got;
    }

    /// <summary>tick <paramref name="i"/>の時点の情報で弾の由来を調べる。色を決めるときは<see cref="AtBirth(Window, int, int)"/>を使う。</summary>
    public static BulletOriginInfo? At(Window w, int slot, int i) => At(WindowOrigins.For(w), slot, i);

    /// <summary>弾が作られたtickの情報で由来を調べる。弾の色はこの結果で決める。</summary>
    /// <remarks>
    /// 撃った敵について記録にあるのは枠の番号だけ。弾が飛んでいる間に敵の枠が空いたり別の敵が入ったりすると<see cref="At(Window, int, int)"/>の分類が途中で変わる。作られたtickで調べれば弾が消えるまで変わらない。
    /// 作られたtickは枠に同じ弾が入っていた区間（<see cref="SlotSegments"/>）の先頭とする。区間が見つからなければ<paramref name="i"/>で調べる。
    /// 被弾窓の先頭からいた弾は作られたtickが分からない。撃った敵の枠に別の敵が入っているかもしれないので分類は<c>null</c>にする（<see cref="AtBirthCore"/>）。
    /// </remarks>
    public static BulletOriginInfo? AtBirth(Window w, int slot, int i)
    {
        var seg = SlotSegments.At(w, slot, i);
        var got = At(w, slot, seg?.Start ?? i);
        return AtBirthCore(got, seg?.Start);
    }

    /// <summary>被弾窓の先頭からいた弾なら撃った敵の分類を消す。</summary>
    /// <param name="got">作られたtickで調べた結果。</param>
    /// <param name="segStart">弾が枠に入っていた区間の先頭のtick。0 = 被弾窓の先頭からいた弾、<c>null</c> = 区間が見つからなかった（分類は消さない）。</param>
    /// <remarks>
    /// 由来や敵の枠番号は弾の<c>state</c>から分かるので消さない。
    /// ミスティアの設置物の弾（<see cref="ForcedClass"/>）は敵の枠を読まずに分類を決めているので消さない。
    /// </remarks>
    public static BulletOriginInfo? AtBirthCore(BulletOriginInfo? got, int? segStart)
    {
        if (got is null || segStart != 0) return got;
        if (ForcedClass.ContainsKey(got.SiteId)) return got;
        got.EnemyClass = null;
        got.EnemyKind = null;
        got.CardLevel = null;
        got.BossSub = null;
        return got;
    }

    /// <summary>この被弾窓に弾の由来が1つでも記録されているか。</summary>
    /// <remarks>弾の<c>state</c>に弾源IDの入った弾があるかで判定する。由来を記録していても、弾がないか弾源IDが0の弾しかない被弾窓では<c>false</c>になる。</remarks>
    public static bool HasRecorded(Window w) => WindowOrigins.For(w).HasBulletOrigin();
}

/// <summary>弾の由来を調べるのに要る値を渡すインターフェース。本番では<see cref="WindowOrigins"/>を使う。検査では被弾窓がなくても値を渡せるように差し替える。</summary>
public interface IBulletOriginSource
{
    int SlotCount { get; }
    /// <summary>座標リングの列の生の値。列がないか範囲外なら<c>null</c>。</summary>
    uint? Raw(string name, int i);
    /// <summary>主リングの列の値。列がないか読めていなければ<c>null</c>。</summary>
    double? MainAt(string name, int i);
    bool HasBulletOrigin();
    /// <summary>枠のサイド（1か2）。サイドのない枠なら<c>null</c>。</summary>
    int? SideOf(int slot);
    bool IsBulletSlot(int slot);
}

/// <summary>被弾窓を<see cref="IBulletOriginSource"/>として使う。</summary>
/// <remarks><see cref="HasBulletOrigin"/>はすべての弾の枠をすべてのtickで調べるので被弾窓ごとに1つだけ作って結果を残す。</remarks>
public sealed class WindowOrigins : IBulletOriginSource
{
    private readonly Window _w;
    // Windowはほかのコードもロックできるのでこのクラスだけが使うオブジェクトでロックする
    private readonly object _gate = new();
    private bool? _seen;

    private WindowOrigins(Window w) => _w = w;

    private static readonly ConditionalWeakTable<Window, WindowOrigins> Cached = new();

    /// <summary>被弾窓に対応するオブジェクトを返す。なければ作る。</summary>
    public static WindowOrigins For(Window w) => Cached.GetValue(w, static x => new WindowOrigins(x));

    public int SlotCount => _w.Meta.SlotCount;
    public uint? Raw(string name, int i) => _w.Raw(name, i);
    public double? MainAt(string name, int i) => _w.MainAt(name, i);
    public int? SideOf(int slot) => SlotSegments.SideOf(_w, slot);
    public bool IsBulletSlot(int slot) => SlotSegments.IsBullet(_w, slot);

    /// <summary>由来が1つでも記録されているか。調べるのは最初の1回だけ。</summary>
    public bool HasBulletOrigin()
    {
        lock (_gate)
        {
            _seen ??= Scan();
            return _seen.Value;
        }
    }

    private bool Scan()
    {
        for (int side = 1; side <= 2; side++)
            foreach (var slot in _w.SlotsOf(side)["bullet"])
            {
                var name = CoordRing.ColState(slot);
                if (!_w.Cols.Has(name)) continue;
                foreach (var v in _w.Cols[name])
                    if (BulletOrigin.SiteId(v) != 0) return true;
            }
        return false;
    }
}

/// <summary>弾の<c>state</c>から取り出した由来。</summary>
/// <param name="SiteId">弾源ID。0なら記録がない。</param>
/// <param name="Origin">由来の鍵。弾源IDが0なら<c>null</c>。</param>
/// <param name="Label">由来の日本語名。</param>
/// <param name="EnemySlot">撃った敵のサイド内の番号。座標リングの枠番号にするには<see cref="BulletOrigin.GlobalEnemySlot"/>を使う。</param>
public readonly record struct BulletOriginParts(uint SiteId, string? Origin, string? Label, int? EnemySlot);

/// <summary>弾のspriteの名前と持ち主。</summary>
/// <param name="Sprite">弾の見た目の番号。</param>
/// <param name="Name">名前。表にない番号なら<c>null</c>。</param>
/// <param name="Owner">この弾を使うキャラのID。共通弾か表にない番号なら<c>null</c>。</param>
/// <param name="Shared">複数のキャラが使う共通弾か。</param>
public readonly record struct BulletSpriteParts(int Sprite, string? Name, int? Owner, bool Shared);

/// <summary>弾1発の由来と、撃った敵の分類。</summary>
public sealed class BulletOriginInfo
{
    /// <summary>由来の鍵（<see cref="BulletOrigin.OriginEnemy"/>など）。記録がなければ<c>null</c>。</summary>
    public required string? Origin { get; init; }
    /// <summary>由来の画面に出す日本語名。</summary>
    public required string? Label { get; init; }
    public required uint SiteId { get; init; }
    /// <summary>この弾か、同じ被弾窓のほかの弾に由来が記録されているか。<c>false</c>は「記録がない」で「由来がない」という意味ではない。</summary>
    public required bool Recorded { get; init; }

    /// <summary>撃った敵の座標リングの枠番号。撃った敵が記録されていなければ<c>null</c>。</summary>
    public int? EnemySlot { get; set; }
    /// <summary>撃った敵の分類。敵の枠が空いていたか読めなければ<c>null</c>。</summary>
    public string? EnemyClass { get; set; }
    public uint? EnemyKind { get; set; }

    /// <summary>C2なら2、C3なら3。分類がC2/C3でもどちらか決まらなければ<c>null</c>。</summary>
    public int? CardLevel { get; set; }
    /// <summary>分類がボスのとき、ボスが実行中の敵スクリプトの番号（sub）。どの攻撃かが分かる。0も有効な番号なので読めなければ0ではなく<c>null</c>。</summary>
    public double? BossSub { get; set; }
}
