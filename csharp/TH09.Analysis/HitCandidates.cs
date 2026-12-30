using System.Runtime.CompilerServices;
using TH09.Generated;

namespace TH09.Analysis;

/// <summary>被弾の種別。<c>hit_kind</c>のbit16〜17の値。</summary>
/// <remarks>番号はゲームに注入したDLLが書く値（<c>tickbus.h</c>の<c>TICKBUS_HIT_TYPE_*</c>）なので変えない。DLLは当たった判定要素の中身から種別を決める。</remarks>
public enum HitTypeKind
{
    /// <summary>弾。当たった弾のアドレス（<c>hit_obj_ptr</c>）が入るのはこの種別だけ。</summary>
    Bullet = 0,
    /// <summary>Exアタックの円。判定要素の半径（<c>+0x24</c>）が0以外。</summary>
    ExCircle = 1,
    /// <summary>レーザー。判定要素の角度（<c>+0x28</c>）が0以外で、回転した矩形になる。</summary>
    Laser = 2,
    /// <summary>敵への体当たりかExアタックの矩形。判定要素の中身では区別できないので同じ番号になる。</summary>
    Contact = 3,
}

/// <summary>当たったものの答えがどこまで確かか。画面はこの値で「確定」と「候補」を描き分ける。</summary>
/// <remarks>推定を<see cref="Resolved"/>にしない。画面に確定と出ると推定が外れていても気付けないため。</remarks>
public enum HitConfidence
{
    /// <summary>ゲームが記録した値（<c>hit_obj_ptr</c> / <c>hit_laser_*</c> / <c>hit_x,hit_y</c>）で1つに決まった。</summary>
    Resolved,
    /// <summary>ゲームが記録した値で複数まで絞れた（同じ始点から出たレーザー、同じ位置に重なった敵など）。</summary>
    Narrowed,
    /// <summary>位置関係からの推定。自機の位置と判定の大きさから、当たっていたはずのものを選んだ。</summary>
    Guessed,
    /// <summary>1件も出せなかった。理由は<see cref="HitCandidateSet.WhyKey"/>に入る。</summary>
    Unavailable,
}

/// <summary>当たったレーザーを選んだ根拠。</summary>
/// <remarks>
/// <see cref="Pivot"/>と<see cref="PivotAngle"/>はゲームの値だけで決まり、確かさは同じ。残りの2つは位置関係からの推定。
/// v8〜v10はTick Busの記録のバージョン。始点（<c>hit_laser_x,y</c>）はv9、角度（<c>hit_laser_angle</c>）はv10から記録している。
/// </remarks>
public enum LaserHow
{
    /// <summary>ゲームが記録した始点と一致するレーザーが1本だけだった。</summary>
    Pivot,
    /// <summary>同じ始点のレーザーが複数あり、角度まで一致する1本に決まった。</summary>
    PivotAngle,
    /// <summary>同じ始点のレーザーが複数あり、自機にいちばん近いものを選んだ。角度の記録がない（v9以前）か、角度でも1本に決まらなかったとき。</summary>
    PivotGeometry,
    /// <summary>始点が一致するレーザーがなく、自機に近いものを選んだ。v8以前は始点の記録がないので必ずこれになる。</summary>
    GeometryOnly,
}

/// <summary>被弾窓から「何に当たったか」を求める。1つに決まらなければ候補を返す。軌跡も作る。</summary>
/// <remarks>
/// 1. ゲームが記録した被弾の値（<c>hit_*</c>）と盤面の枠を突き合わせる
/// 2. 決まらなければ自機の位置と判定の大きさから当たっていたはずのものを推定する。弾とExでは推定しない
/// 候補が複数あれば複数のまま返す。1件も出せないときは<see cref="HitCandidateSet.WhyKey"/>に理由を入れる。
/// これとは別に、ゲームの危険物リストから求める<see cref="HazardListCulprit(Window, int?, int?)"/>もある。
/// 多くの関数には<see cref="Window"/>を渡す形と、検査が合成した値を渡す<see cref="IHitSource"/>の形がある。Exの確定は枠の列を直接読むので<see cref="Window"/>を渡す形でだけ動く。
/// </remarks>
public static partial class HitCandidates
{
    // `hit_kind`のビットの並び。値は`native/th09_tickhook/tickbus.h`の`TICKBUS_HIT_*`と同じ
    private const uint HitValid = AnalysisTables.HitValid;
    private const int HitTypeShift = AnalysisTables.HitTypeShift;
    private const uint HitTypeMask = AnalysisTables.HitTypeMask;

    // 弾配列の場所。当たった弾のアドレス（`hit_obj_ptr`）を枠の番号に直すのに使う。
    // 先頭は BulletManager + 0x1A900（`0x00414705: lea 0x1a900(%edi),%esi`）、1発は0x10C4バイト（`0x00414b27: add $0x10c4,%esi`）
    private const long BulletArrayBase = AnalysisTables.BulletArrayBase;
    private const long BulletStride = AnalysisTables.BulletArrayStride;

    // `hit_*`の値を起点の前後で探す順。`hit_kind`の起点のtickに値がなく、1つ後の`life_raw`の起点のtickに入っていることがあるので±2tickまで見る。
    // 盤面を見るtickを1つ戻す補正（`AnalysisTables.HitDelayTicks`）とは別のもの
    private static readonly int[] NearTicks = [0, 1, -1, 2, -2];

    // ゲームが記録した座標と枠の座標を同じとみなす差。元は同じfloat32なので丸めの差だけを許す。枠どうしは数十離れているので取り違えない
    private const double PivotTol = AnalysisTables.HitXyTol;

    // 被弾と同じtickに消えた敵を、直前の位置と動きから求めた位置で探すときに許す差。
    // 消えていない敵で測ると、計算との差はほとんどが0.5以内で、別の敵との差は4.78以上だった
    private const double VanishedTol = 0.5;

    // 危険物リストの要素と敵の判定の半幅を同じとみなす差。敵の半幅はいちばん近いものどうしでも0.66違う
    private const double HalfTol = 0.01;

    // 同じ始点から出たレーザー（7〜9本）を角度で1本に決めるときの差（ラジアン）。角度は1本ずつ違う
    private const double AngleTol = AnalysisTables.HitAngleTol;

    /// <summary>レーザーを推定するときの余裕。自機から線分までの距離が「半幅 + この値」以内なら候補にする。</summary>
    public const double DefaultMargin = 6.0;

    /// <summary>敵を推定するとき起点の前後何tickの盤面まで見るか。</summary>
    /// <remarks>起点の種別（<c>hit_kind</c>か<c>life_raw</c>）で<see cref="WindowEvent.Index"/>の補正が違うので当たったtickは±1ずれうる。起点のtickだけを見ると候補が0件になる被弾が残る。</remarks>
    public const int DefaultSpan = 1;

    // 候補を出せなかった理由の鍵。画面に出す文は`WhyJa`で取得する

    /// <summary>1つに決まったので候補はない。</summary>
    public const string WhyResolved = "resolved";
    /// <summary>この被弾窓はExの枠を記録していない（座標リングv3以前）。</summary>
    public const string WhyNoExSlots = "no_ex_slots";
    /// <summary>自機と重なっていた敵がいない。</summary>
    public const string WhyEnemyNotFound = "enemy_not_found";
    /// <summary>自機の判定の大きさ（一辺）が渡されていない。</summary>
    public const string WhyNoPlayerSide = "no_player_side";
    /// <summary>自機の近くに当たり判定の出ているレーザーがない。</summary>
    public const string WhyLaserNotFound = "laser_not_found";
    /// <summary>当たった弾のアドレスを読めないか、弾の枠に直せない。</summary>
    public const string WhyBulletNoPtr = "bullet_no_ptr";
    /// <summary>被弾の種別を読めない。クイックだけの被弾窓もこれになる。</summary>
    public const string WhyUnknownType = "unknown_type";
    /// <summary>ゲームの値と一致するExがない。Exでは位置関係からの推定をまだ実装していない。</summary>
    /// <remarks><see cref="HitCandidateSet.ExPathChecked"/>が<c>false</c>ならExの枠との突き合わせもしていない。</remarks>
    public const string WhyExNotPorted = "ex_not_ported";

    /// <summary>同じ始点から出た複数のレーザー（始点まではゲームの値）。</summary>
    public const string HowLaserFan = "laser_fan";
    public const string HowLaserGeometry = "laser_geometry";
    /// <summary><c>hit_x,hit_y</c>と一致した敵（ゲームの値）。</summary>
    /// <remarks>文の表の鍵が日本語なのでそのまま使う。Exの表にも同じ鍵で別の文がある（<see cref="HowExHit"/>）。</remarks>
    public const string HowEnemyHitXy = "hit座標";
    /// <summary><c>hit_x,hit_y</c>と一致した敵が複数いて、危険物リストの要素の大きさで1体に決まった（ゲームの値）。</summary>
    public const string HowEnemyHitSize = "hit座標+大きさ";
    /// <summary>被弾と同じtickに消えた敵が、直前の位置と動きから求めた位置で<c>hit_x,hit_y</c>と一致した。</summary>
    public const string HowEnemyVanished = "hit座標（直前の動き）";
    /// <summary>そのtickに自機と重なっていた敵（位置関係からの推定）。</summary>
    public const string HowEnemy = "enemy";
    /// <summary>同じ推定で、妖精の判定の大きさを最小にするか最大にするかで候補が変わったもの。</summary>
    public const string HowEnemyRanged = "enemy_ranged";

    /// <summary>当たったExの位置が<c>hit_x,hit_y</c>と一致した（ゲームの値）。</summary>
    /// <remarks>敵の<see cref="HowEnemyHitXy"/>と同じ文字列だが画面に出す文は違う。Exの鍵の文は<see cref="ExHowJa"/>で取得する。</remarks>
    public const string HowExHit = "hit座標";
    /// <summary>文のExが1tick先の位置で一致した。文のExだけは判定が1tick先の位置に置かれる（<c>ExHitbox.Center == "next_tick"</c>）。</summary>
    public const string HowExHitNextTick = "hit座標+1tick";
    /// <summary>文のExが、直前3tickから計算した1tick先の位置で一致した。凍結中で記録上の1tick先が動いていないときに使う。</summary>
    public const string HowExHitNextTickExtrapolated = "hit座標+1tick(外挿)";
    /// <summary>咲夜のExが過去に通った位置（トレイル）で一致した。咲夜のExの判定は円5個で、通った位置に並ぶ。</summary>
    public const string HowExHitTrail = "hit座標（トレイル）";
    /// <summary><c>hit_x,hit_y</c>がExの枠とも敵の枠とも一致し、1つに決まらなかった。</summary>
    public const string HowExOrEnemy = "hit座標（Exと敵）";

    // 鍵と画面に出す文の表。1行は「鍵TAB文」。`resolved`のように文が空の行もある
    private const char Tab = (char)9;

    private static readonly Dictionary<string, string> WhyJaMap = LoadJa(AnalysisTables.CandidateWhyJaPacked);
    private static readonly Dictionary<string, string> EnemyHowJaMap = LoadJa(AnalysisTables.EnemyHowJaPacked);
    private static readonly Dictionary<string, string> EnemyIdentifyHowJaMap =
        LoadJa(AnalysisTables.EnemyIdentifyHowJaPacked);
    private static readonly Dictionary<string, string> LaserHowJaMap = LoadJa(AnalysisTables.LaserHowJaPacked);
    private static readonly Dictionary<string, string> ExHowJaMap = LoadJa(AnalysisTables.ExHowJaPacked);
    private static readonly Dictionary<string, string> HitTypeJaMap = LoadJa(AnalysisTables.HitTypeJaPacked);

    /// <summary>表の件数。0なら表を読めていない。</summary>
    public static int WhyJaCount => WhyJaMap.Count;
    public static int EnemyHowJaCount => EnemyHowJaMap.Count;
    public static int EnemyIdentifyHowJaCount => EnemyIdentifyHowJaMap.Count;
    public static int ExHowJaCount => ExHowJaMap.Count;
    public static int HitTypeJaCount => HitTypeJaMap.Count;

    private static Dictionary<string, string> LoadJa(string packed)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in Packed.Lines(packed))
        {
            int t = line.IndexOf(Tab);
            // 区切りがない行は表の形が変わったということなので例外にする
            if (t < 0) throw new InvalidDataException($"語の表の行に区切りが無い: {line}");
            map[line[..t]] = line[(t + 1)..];
        }
        return map;
    }

    /// <summary>候補を出せなかった理由の鍵を画面に出す文に直す。</summary>
    /// <remarks>空文字は文が要らないという意味（<see cref="WhyResolved"/>）。表にない鍵はそのまま返す。空文字にすると表に足し忘れた鍵と区別できなくなるため。</remarks>
    public static string WhyJa(string? key) =>
        key is not null && WhyJaMap.TryGetValue(key, out var ja) ? ja : (key ?? "");

    /// <summary>候補の選び方の鍵を画面に出す文に直す。表にない鍵はそのまま返す。</summary>
    /// <remarks>Exの表は見ない。<see cref="HowEnemyHitXy"/>と同じ鍵で別の文を持つため。Exの鍵には<see cref="ExHowJa"/>を使う。</remarks>
    public static string HowJa(string? key)
    {
        if (key is null) return "";
        if (EnemyHowJaMap.TryGetValue(key, out var a)) return a;
        if (LaserHowJaMap.TryGetValue(key, out var c)) return c;
        return EnemyIdentifyHowJaMap.TryGetValue(key, out var b) ? b : key;
    }

    /// <summary>被弾の種別を画面に出す語に直す。種別を読めていなければ<c>null</c>、表にない番号ならその番号を返す。</summary>
    public static string? TypeJa(HitTypeKind? kind)
    {
        if (kind is null) return null;
        var key = ((int)kind.Value).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return HitTypeJaMap.TryGetValue(key, out var ja) ? ja : key;
    }

    /// <summary>Exを選んだ根拠の鍵を画面に出す文に直す。表にない鍵はそのまま返す。</summary>
    public static string ExHowJa(string? key) =>
        key is not null && ExHowJaMap.TryGetValue(key, out var ja) ? ja : (key ?? "");

    // 列名は文字列を組み立てずに`TickWords`の定数で書く。綴りの誤りがコンパイルエラーになる

    private static string HitKindName(int side) => side == 1 ? TickWords.Record.P1HitKind : TickWords.Record.P2HitKind;
    private static string HitObjPtrName(int side) => side == 1 ? TickWords.Record.P1HitObjPtr : TickWords.Record.P2HitObjPtr;
    private static string BulletMgrName(int side) => side == 1 ? TickWords.Record.P1BulletMgr : TickWords.Record.P2BulletMgr;
    private static string HitXName(int side) => side == 1 ? TickWords.Record.P1HitX : TickWords.Record.P2HitX;
    private static string HitYName(int side) => side == 1 ? TickWords.Record.P1HitY : TickWords.Record.P2HitY;
    private static string HitLaserXName(int side) => side == 1 ? TickWords.Record.P1HitLaserX : TickWords.Record.P2HitLaserX;
    private static string HitLaserYName(int side) => side == 1 ? TickWords.Record.P1HitLaserY : TickWords.Record.P2HitLaserY;
    private static string HitLaserAngleName(int side) => side == 1 ? TickWords.Record.P1HitLaserAngle : TickWords.Record.P2HitLaserAngle;
    private static string PosXName(int side) => side == 1 ? TickWords.Record.P1PosX : TickWords.Record.P2PosX;
    private static string PosYName(int side) => side == 1 ? TickWords.Record.P1PosY : TickWords.Record.P2PosY;

    private static uint? Word(IHitSource src, string name, int i) => BulletOrigin.MainWord(src.MainAt(name, i));

    /// <summary><c>hit_kind</c>の値から被弾の種別を取り出す。被弾がなければ<c>null</c>。</summary>
    /// <remarks>弾の種別は0で、被弾がないtickの値も0になる。先にVALID（bit31）を見て区別する。</remarks>
    public static HitTypeKind? TypeOf(uint hitKind) =>
        (hitKind & HitValid) == 0 ? null : (HitTypeKind)((hitKind >> HitTypeShift) & HitTypeMask);

    /// <summary>被弾の種別。分からなければ<c>null</c>。</summary>
    /// <remarks><paramref name="eventIndex"/>を渡さなければ被弾窓を代表する起点（<see cref="Window.PrimaryEventIndex"/>）の種別を返す。先頭の起点を使うと、先頭がクイックの被弾窓で本当の被弾の種別が分からなくなる。</remarks>
    public static HitTypeKind? HitType(IHitSource src, int? side = null, int? eventIndex = null)
    {
        int? k = PickEventIndex(src, side, eventIndex);
        if (k is null) return null;
        var e = src.Events[k.Value];
        return FindHitKindTick(src, e.Side, e.Raw) is int at
            ? TypeOf(Word(src, HitKindName(e.Side), at) ?? 0u)
            : null;
    }

    public static HitTypeKind? HitType(Window w, int? side = null, int? eventIndex = null) =>
        HitType(WindowHits.For(w), side, eventIndex);

    /// <summary>ゲームが記録した被弾の位置（<c>pN_hit_x/y</c>）。画面の盤面に×で描く。</summary>
    /// <remarks>
    /// 当たったものが決まらない被弾でも使える。次の3つでは<c>null</c>を返す。
    /// クイックの起点: 当たったものがない
    /// 種別を読めない: レーザーかもしれない
    /// レーザー: <c>hit_x,hit_y</c>が当たった位置を表さない
    /// 座標は<c>hit_kind</c>のVALIDが立っているtickから読む。別のtickから読むと種別と座標が別の被弾のものになる。
    /// </remarks>
    public static HitPointAt? HitPointOf(IHitSource src, int? side = null, int? eventIndex = null)
    {
        int? k = PickEventIndex(src, side, eventIndex);
        if (k is null) return null;
        var e = src.Events[k.Value];
        if (Window.NonHitTriggers.Contains(e.Trigger, StringComparer.Ordinal)) return null;
        var ht = HitType(src, side, eventIndex);
        if (ht is null || ht == HitTypeKind.Laser) return null;
        if (FindHitKindTick(src, e.Side, e.Raw) is not int at) return null;
        var hx = src.MainAt(HitXName(e.Side), at);
        var hy = src.MainAt(HitYName(e.Side), at);
        if (hx is null || hy is null) return null;
        return new HitPointAt(hx.Value, hy.Value, at);
    }

    public static HitPointAt? HitPointOf(Window w, int? side = null, int? eventIndex = null) =>
        HitPointOf(WindowHits.For(w), side, eventIndex);

    /// <summary>当たった弾の枠の通し番号。弾に当たっていないか、枠を求められなければ<c>null</c>。</summary>
    /// <remarks>これまでの記録では弾の被弾に必ずアドレスが入っていたので位置関係からの推定はしない。推定で埋めるとアドレスを読めなかったことに気付けなくなる。</remarks>
    public static int? BulletCulprit(IHitSource src, int? side = null, int? eventIndex = null) =>
        BulletCulpritFrom(src, side, eventIndex)?.Slot;

    /// <summary><see cref="BulletCulprit(IHitSource, int?, int?)"/>の本体。代表の起点とは別の被弾で決まることがあるので答えが出た起点も返す。</summary>
    private static (int Slot, WindowEvent From)? BulletCulpritFrom(IHitSource src, int? side, int? eventIndex)
    {
        foreach (var e in EventFan(src, side, eventIndex))
        {
            var mgr = Word(src, BulletMgrName(e.Side), e.Raw);
            foreach (var d in NearTicks)
            {
                var n = BulletSlotOfPtr(Word(src, HitObjPtrName(e.Side), e.Raw + d), mgr);
                // `n`はその側の弾配列の中の番号。座標リングの通し番号は1Pと2Pで違うので直す
                if (n is not null)
                    return GlobalBulletSlot(e.Side, n.Value, src.SlotCount) is int slot ? (slot, e) : null;
            }
        }
        return null;
    }

    public static int? BulletCulprit(Window w, int? side = null, int? eventIndex = null) =>
        BulletCulprit(WindowHits.For(w), side, eventIndex);

    /// <summary>当たった弾のアドレスをその側の弾配列の中の番号に直す。直せなければ<c>null</c>。</summary>
    /// <remarks>アドレスが0なら弾に当たっていない。1発の大きさで割り切れないアドレスは弾を指していないので近い番号に丸めない。</remarks>
    /// <param name="ptr"><c>hit_obj_ptr</c>。当たった弾のアドレス。</param>
    /// <param name="mgr"><c>bullet_mgr</c>。その側のBulletManagerのアドレス。</param>
    public static int? BulletSlotOfPtr(uint? ptr, uint? mgr)
    {
        if (ptr is null or 0 || mgr is null or 0) return null;
        long off = (long)ptr.Value - mgr.Value - BulletArrayBase;
        if (off < 0 || off % BulletStride != 0) return null;
        long slot = off / BulletStride;
        return slot < AnalysisTables.CoordBulletSlots ? (int)slot : null;
    }

    /// <summary>弾配列の中の番号を座標リングの通し番号に直す。範囲外か、その被弾窓が記録していない枠なら<c>null</c>。</summary>
    public static int? GlobalBulletSlot(int side, int n, int slotCount)
    {
        if (n < 0 || n >= AnalysisTables.CoordBulletSlots) return null;
        int b = side switch
        {
            1 => AnalysisTables.CoordBaseP1Bullet,
            2 => AnalysisTables.CoordBaseP2Bullet,
            _ => -1,
        };
        if (b < 0) return null;
        int gs = b + n;
        return gs < slotCount && gs < CoordRing.SlotCount ? gs : null;
    }

    /// <summary>当たったレーザーを求める。レーザーの被弾でないか、候補がなければ<c>null</c>。</summary>
    /// <remarks>
    /// <c>hit_laser_x,y</c>は当たった判定要素の回転の中心で、座標リングのレーザー枠の<c>x,y</c>（始点）と同じ値になる。
    /// 1. 始点が一致するレーザーを探す。1本ならそれに決める
    /// 2. 同じ始点から7〜9本が扇形に出ていれば<c>hit_laser_angle</c>も一致する1本に決める
    /// 3. 角度で決まらなければ自機にいちばん近いものを選ぶ。扇の全部も<see cref="LaserIdentity.FanSlots"/>で返す
    /// 4. 始点が一致するレーザーがなければ位置関係だけで選ぶ
    /// 始点が動くレーザーは1tickずれると一致しないので前後のtickも順に見る。
    /// 4は種別がレーザーのときだけ行う。<c>hit_laser_*</c>はv8以前の記録にもレーザー以外の被弾にも入っていないので種別を見ないと弾の被弾にもレーザーの候補が出る。
    /// </remarks>
    public static LaserIdentity? LaserIdentify(IHitSource src, int? side = null, int? eventIndex = null,
                                               double margin = DefaultMargin)
    {
        var fanEvents = EventFan(src, side, eventIndex);
        if (fanEvents.Count == 0) return null;
        foreach (var e in fanEvents)
        {
            int sd = e.Side;
            foreach (var d in NearTicks)
            {
                var lx = src.MainAt(HitLaserXName(sd), e.Raw + d);
                var ly = src.MainAt(HitLaserYName(sd), e.Raw + d);
                if (lx is null || ly is null) continue;
                // DLLはレーザーに当たったtickにだけ値を入れる。ほかのtickは0,0になる
                if (lx.Value == 0.0 && ly.Value == 0.0) continue;
                foreach (var j in new[] { e.Index + d, e.Raw + d, e.Index + d - 1, e.Index + d + 1 })
                {
                    var fan = LaserSlotsAt(src, sd, lx.Value, ly.Value, j);
                    if (fan.Count == 1)
                        return new LaserIdentity(fan[0], LaserHow.Pivot, 1, fan, null) { From = e };
                    if (fan.Count <= 1) continue;
                    // `hit_laser_angle`は判定要素の`+0x28`で、座標リングのレーザーの角度と同じ値になる
                    var ang = src.MainAt(HitLaserAngleName(sd), e.Raw + d);
                    if (ang is not null)
                    {
                        var exact = ByAngle(src, sd, fan, ang.Value, j);
                        if (exact is not null)
                            return new LaserIdentity(exact, LaserHow.PivotAngle, fan.Count, fan, null) { From = e };
                    }
                    var pick = NearestLaser(src, sd, e.Index + d, fan, margin);
                    // 1本に決まらなくても扇の全部を返す
                    return new LaserIdentity(pick?.Slot, LaserHow.PivotGeometry, fan.Count, fan, pick?.Distance) { From = e };
                }
            }
        }
        // 始点が一致するレーザーがなかった
        if (HitType(src, eventIndex is null ? side : null, eventIndex) != HitTypeKind.Laser) return null;
        var c = LaserCandidatesOf(src, side, margin, eventIndex);
        if (c.Count == 0) return null;
        return new LaserIdentity(c[0].Slot, LaserHow.GeometryOnly, c.Count,
                                 c.Select(r => r.Slot).ToList(), c[0].Distance);
    }

    public static LaserIdentity? LaserIdentify(Window w, int? side = null, int? eventIndex = null,
                                               double margin = DefaultMargin) =>
        LaserIdentify(WindowHits.For(w), side, eventIndex, margin);

    /// <summary>tick <paramref name="i"/>に<c>(lx, ly)</c>を始点とするレーザーの枠を全部返す。</summary>
    public static List<int> LaserSlotsAt(IHitSource src, int side, double lx, double ly, int i)
    {
        var found = new List<int>();
        foreach (var it in src.BoardAt(i, side).Lasers)
            if (it.X is not null && it.Y is not null
                && Math.Abs(it.X.Value - lx) <= PivotTol && Math.Abs(it.Y.Value - ly) <= PivotTol)
                found.Add(it.Slot);
        return found;
    }

    /// <summary><paramref name="slots"/>のうち角度が一致するレーザー。1本に決まらなければ<c>null</c>。</summary>
    private static int? ByAngle(IHitSource src, int side, List<int> slots, double angle, int i)
    {
        int? one = null;
        int n = 0;
        foreach (var it in src.BoardAt(i, side).Lasers)
        {
            if (!slots.Contains(it.Slot)) continue;
            var a = it.Laser?.Angle;
            if (a is null || Math.Abs(a.Value - angle) > AngleTol) continue;
            one = it.Slot;
            n++;
        }
        return n == 1 ? one : null;
    }

    /// <summary><paramref name="slots"/>のうち自機にいちばん近く、当たり判定の出ているレーザー。「半幅 + <paramref name="margin"/>」より遠いものは選ばない。なければ<c>null</c>。</summary>
    private static LaserCandidate? NearestLaser(IHitSource src, int side, int i, List<int> slots, double margin)
    {
        var px = src.MainAt(PosXName(side), i);
        var py = src.MainAt(PosYName(side), i);
        if (px is null || py is null) return null;
        LaserCandidate? best = null;
        foreach (var it in src.BoardAt(i, side).Lasers)
        {
            // 生きていても当たり判定が出ていないレーザーがある（`CoordRing.LaserIsLethal`）
            if (!slots.Contains(it.Slot) || it.Laser?.Lethal != true) continue;
            var seg = LaserSegmentOf(it);
            double dd = PointSegmentDistance(px.Value, py.Value, seg.X1, seg.Y1, seg.X2, seg.Y2);
            if (dd <= seg.Half + margin && (best is null || dd < best.Value.Distance))
                best = new LaserCandidate(it.Slot, Math.Round(dd, 1), Math.Round(seg.Half, 1));
        }
        return best;
    }

    /// <summary>自機の近くにあり、当たり判定の出ているレーザーを近い順に返す。位置関係からの推定。</summary>
    /// <remarks>
    /// 始点の記録（<c>hit_laser_*</c>）がない被弾窓のためにある。
    /// <c>hit_x,hit_y</c>は使わない。弾では当たった弾の座標と一致するが、レーザーでは当たった位置を表さない。
    /// </remarks>
    public static List<LaserCandidate> LaserCandidatesOf(IHitSource src, int? side = null,
                                                         double margin = DefaultMargin, int? eventIndex = null)
    {
        var outv = new List<LaserCandidate>();
        // 先頭の起点はクイックのことがあるので代表の起点を使う
        if (PickEventIndex(src, side, eventIndex) is not int k) return outv;
        var e = src.Events[k];
        if (side is int s && e.Side != s) return outv;
        var px = src.MainAt(PosXName(e.Side), e.Index);
        var py = src.MainAt(PosYName(e.Side), e.Index);
        if (px is null || py is null) return outv;
        foreach (var it in src.BoardAt(e.Index, e.Side).Lasers)
        {
            if (it.Laser?.Lethal != true) continue;
            var seg = LaserSegmentOf(it);
            double d = PointSegmentDistance(px.Value, py.Value, seg.X1, seg.Y1, seg.X2, seg.Y2);
            if (d <= seg.Half + margin)
                outv.Add(new LaserCandidate(it.Slot, Math.Round(d, 1), Math.Round(seg.Half, 1)));
        }
        outv.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        return outv;
    }

    public static List<LaserCandidate> LaserCandidatesOf(Window w, int? side = null,
                                                         double margin = DefaultMargin, int? eventIndex = null) =>
        LaserCandidatesOf(WindowHits.For(w), side, margin, eventIndex);

    /// <summary>レーザー1本の中心線の両端と半幅。</summary>
    /// <remarks>
    /// <c>x,y</c>は始点。判定があるのは、始点から角度の向きに<c>Tail</c>から<c>Head</c>まで進んだ区間。
    /// 画面が描くときもこの関数を使う。半幅の係数が<c>internal</c>で画面側からは読めないため。
    /// 座標を読めなければ線分が原点になる。自機から遠くなるので候補には入らない。
    /// </remarks>
    public static LaserSeg LaserSegmentOf(BoardItem it)
    {
        double x = it.X ?? 0.0, y = it.Y ?? 0.0;
        var L = it.Laser;
        double a = L?.Angle ?? 0.0, tail = L?.Tail ?? 0.0, head = L?.Head ?? 0.0, width = L?.Width ?? 0.0;
        double dx = Math.Cos(a), dy = Math.Sin(a);
        return new LaserSeg(x + dx * tail, y + dy * tail, x + dx * head, y + dy * head,
                            width * AnalysisTables.LaserHalfFactor);
    }

    /// <summary>点と線分の距離。レーザーの判定は幅のある線分なのでこの距離と半幅で当たりを調べる。</summary>
    public static double PointSegmentDistance(double px, double py, double x1, double y1, double x2, double y2)
    {
        double dx = x2 - x1, dy = y2 - y1;
        double l2 = dx * dx + dy * dy;
        if (l2 <= 1e-9) return Math.Sqrt((px - x1) * (px - x1) + (py - y1) * (py - y1));
        double t = Math.Clamp(((px - x1) * dx + (py - y1) * dy) / l2, 0.0, 1.0);
        double qx = x1 + t * dx, qy = y1 + t * dy;
        return Math.Sqrt((px - qx) * (px - qx) + (py - qy) * (py - qy));
    }

    // ゲームの危険物リスト（自機と当たるかを調べる判定要素の並び）から当たったものを求める。リストの読み方と重なりの式は`HazardList`にある

    /// <summary>危険物リストの要素に対応する盤面のものの種類。</summary>
    public enum HazardMatchKind { Bullet, Enemy, Laser, Ex }

    /// <summary>要素と突き合わせる盤面のもの1個。<c>X</c>と<c>Y</c>は弾・敵・Exなら中心、レーザーなら始点。<c>Angle</c>はレーザーのときだけ入る。</summary>
    /// <remarks><c>SeenAt</c>は枠にそのものが入っていたtick。要素を読んだtickと同じなら<c>null</c>。</remarks>
    public readonly record struct HazardBoardCandidate(HazardMatchKind Kind, int Slot, double X, double Y, double? Angle,
                                                       int? SeenAt = null);

    /// <summary>危険物リストのうち自機と重なっていた要素1個。</summary>
    /// <param name="ListIndex">危険物リストの中の番号（0始まり）。</param>
    /// <param name="Element">要素の形と座標。</param>
    /// <param name="Match">位置が一致した盤面のもの。なければ<c>null</c>。</param>
    public readonly record struct HazardOverlap(int ListIndex, HazardElement Element, HazardBoardCandidate? Match);

    /// <summary>危険物リストのうち自機と重なっていた要素と、それに対応する盤面のもの。</summary>
    /// <remarks>
    /// ゲームはリストを先頭から調べ、最初に重なった要素を被弾とする。
    /// 2番目以降も自機と重なっていて当たるはずだったものなので全部を返して画面ですべて強調する。
    /// </remarks>
    /// <param name="TickIndex">要素と自機の座標を読んだtick。</param>
    /// <param name="ListIndex">最初に重なった要素の番号。<c>All[0]</c>と同じ。</param>
    /// <param name="Element">最初に重なった要素。<c>All[0]</c>と同じ。</param>
    /// <param name="OverlapCount">重なった要素の数。</param>
    /// <param name="Match">最初に重なった要素に対応する盤面のもの。なければ<c>null</c>。<c>All[0]</c>と同じ。</param>
    /// <param name="All">重なった要素の全部。リストの順。</param>
    public sealed record HazardCulprit(
        int TickIndex, int ListIndex, HazardElement Element, int OverlapCount, HazardBoardCandidate? Match,
        IReadOnlyList<HazardOverlap> All);

    // `player_state`の値。0 = 通常、3 = 無敵
    private const uint StateNormal = 0;
    private const uint StateInvincible = 3;

    /// <summary>被弾またはクイックのtickに、危険物リストのどの要素が自機と重なっていたかを求める。なければ<c>null</c>。</summary>
    /// <remarks>
    /// リストはゲームが当たり判定に使うものなので位置関係からの推定とは違う。ただし<c>hit_x,hit_y</c>のようにゲームが当たったものとして記録した値でもないので<see cref="HitConfidence.Resolved"/>とは区別する。
    /// <see cref="Resolve(Window, int?, int?, double?, double, int)"/>とは独立に動く。そちらで1つに決まらなかった被弾や、クイックでも答えが出る。
    /// 読むtickは、被弾なら<c>hit_kind</c>のVALIDが立ったtick、クイックなら<c>player_state</c>が0から3に変わったtick。クイックの起点はボムのビットが立ちゲージが減ったtickなのでこれとは一致しない。
    /// 要素と自機の座標は同じtickから読む。別のtickから読むと別の被弾のものが混ざる。
    /// </remarks>
    public static HazardCulprit? HazardListCulprit(Window w, int? side = null, int? eventIndex = null)
    {
        var src = WindowHits.For(w);
        int? k = PickEventIndex(src, side, eventIndex);
        if (k is null) return null;
        var e = src.Events[k.Value];
        bool isQuick = Window.NonHitTriggers.Contains(e.Trigger, StringComparer.Ordinal);
        return HazardListCulprit(w, e.Side, e.Raw, isQuick);
    }

    /// <summary>起点の番号ではなく位置を渡す形。</summary>
    /// <param name="raw">起点の位置（起点の通し番号 − 被弾窓の先頭の通し番号）。</param>
    /// <param name="isQuick">クイックの起点かどうか。</param>
    public static HazardCulprit? HazardListCulprit(Window w, int side, int raw, bool isQuick)
    {
        var src = WindowHits.For(w);
        int? bas = isQuick ? FindQuickTick(src, side, raw) : FindHitKindTick(src, side, raw);
        if (bas is null) return null;
        if (OverlapsAt(w, side, bas.Value) is not var (elems, overlaps)) return null;
        var candidates = BoardCandidatesOf(src, w, side, bas.Value);
        var usedFoes = new HashSet<int>();
        HazardBoardCandidate? MatchOf(HazardElement el)
        {
            var m = MatchOnBoard(el, candidates);
            // 回転した矩形を使うのはレーザーだけなのでExを探さない。円は必ずExで、軸に平行な矩形もExのことがある（チルノなど）
            if (m is null && el.Kind != HazardKind.Obb)
                m = MatchExHazard(w, side, bas.Value, el.X, el.Y);
            if (el.Kind != HazardKind.Aabb || m is { Kind: not HazardMatchKind.Enemy }) return m;
            // 敵は大きさでも見分ける。同じ大きさの敵が同じ位置に重なっているときは、要素ごとに別の敵を割り当てる
            var (foes, _, seen) = EnemiesAtPoint(src, side, bas.Value, el.X, el.Y, el);
            if (foes.Count == 0 || (seen != bas.Value && foes.Count > 1)) return m;
            var foe = foes.Find(o => !usedFoes.Contains(o.Slot)) ?? foes[0];
            usedFoes.Add(foe.Slot);
            return new HazardBoardCandidate(HazardMatchKind.Enemy, foe.Slot, el.X, el.Y, null,
                                            seen == bas.Value ? null : seen);
        }
        var all = new List<HazardOverlap>(overlaps.Count);
        foreach (var idx in overlaps)
            all.Add(new HazardOverlap(idx, elems[idx], MatchOf(elems[idx])));
        var head = all[0];
        return new HazardCulprit(bas.Value, head.ListIndex, head.Element, overlaps.Count, head.Match, all);
    }

    /// <summary>tick <paramref name="bas"/>の危険物リストと、そのうち自機と重なっていた要素の番号（リストの順）。読めないか重なりがなければ<c>null</c>。</summary>
    private static (IReadOnlyList<HazardElement> Elements, IReadOnlyList<int> Overlaps)? OverlapsAt(Window w, int side, int bas)
    {
        var src = WindowHits.For(w);
        var px = src.MainAt(PosXName(side), bas);
        var py = src.MainAt(PosYName(side), bas);
        if (px is null || py is null) return null;
        // キャラの番号も座標と同じtickから読む。ラウンドの始まりで先頭を切った被弾窓では先頭のtickを読めないため
        var chId = Word(src, side == 1 ? TickWords.Record.P1Character : TickWords.Record.P2Character, bas);
        if (chId is null) return null;
        var hitRadius = HazardList.CharHitRadius((int)chId.Value);
        if (hitRadius is null) return null;
        var elems = HazardList.RealElementsOf(w, side, bas);
        if (elems is null || elems.Count == 0) return null;
        var overlaps = HazardList.Overlaps(elems, px.Value, py.Value, hitRadius.Value);
        return overlaps.Count == 0 ? null : (elems, overlaps);
    }

    /// <summary>tick <paramref name="bas"/>の危険物リストで最初に自機と重なった要素。ゲームが被弾にするのはこの要素。読めないか重なりがなければ<c>null</c>。</summary>
    internal static HazardElement? FirstOverlapAt(Window w, int side, int bas) =>
        OverlapsAt(w, side, bas) is var (elems, overlaps) ? elems[overlaps[0]] : null;

    /// <summary>起点の前後で<c>hit_kind</c>のVALIDが立っているtickを探す。</summary>
    private static int? FindHitKindTick(IHitSource src, int side, int raw)
    {
        foreach (var d in NearTicks)
        {
            int j = raw + d;
            if (((Word(src, HitKindName(side), j) ?? 0u) & HitValid) != 0) return j;
        }
        return null;
    }

    /// <summary>起点の前後で<c>player_state</c>が0（通常）から3（無敵）に変わったtickを探す。</summary>
    private static int? FindQuickTick(IHitSource src, int side, int raw)
    {
        string name = side == 1 ? TickWords.Record.P1PlayerState : TickWords.Record.P2PlayerState;
        foreach (var d in NearTicks)
        {
            int j = raw + d;
            if (j < 1) continue;
            var cur = Word(src, name, j);
            var prev = Word(src, name, j - 1);
            if (cur == StateInvincible && prev == StateNormal) return j;
        }
        return null;
    }

    /// <summary>そのtickの弾・敵・レーザーを、要素と突き合わせる形で返す。Exは<see cref="MatchExHazard"/>が別に探す。</summary>
    /// <remarks>
    /// 弾は<see cref="Window.BoardAt"/>を使わず枠を直接読む。当たった弾はそのtickにはもう消滅演出に入っているのが普通で、<see cref="Window.BoardAt"/>は消滅演出中の弾を返さないため。
    /// <paramref name="w"/>が<c>null</c>なら枠を読めないので弾も盤面から取得する。
    /// </remarks>
    private static List<HazardBoardCandidate> BoardCandidatesOf(IHitSource src, Window? w, int side, int index)
    {
        var outv = new List<HazardBoardCandidate>();
        var board = src.BoardAt(index, side);
        if (w is not null)
            outv.AddRange(RawBulletCandidatesOf(w, side, index));
        else
            foreach (var it in board.Bullets)
                if (it.X is double bx && it.Y is double by)
                    outv.Add(new HazardBoardCandidate(HazardMatchKind.Bullet, it.Slot, bx, by, null));
        foreach (var it in board.Enemies)
            if (it.X is double ex && it.Y is double ey)
                outv.Add(new HazardBoardCandidate(HazardMatchKind.Enemy, it.Slot, ex, ey, null));
        foreach (var it in board.Lasers)
            if (it.X is double lx && it.Y is double ly)
                outv.Add(new HazardBoardCandidate(HazardMatchKind.Laser, it.Slot, lx, ly, it.Laser?.Angle));
        return outv;
    }

    /// <summary>その側の弾を消滅演出中のものも含めて全部返す。</summary>
    private static IEnumerable<HazardBoardCandidate> RawBulletCandidatesOf(Window w, int side, int index)
    {
        int baseSlot = side == 1 ? AnalysisTables.CoordBaseP1Bullet : AnalysisTables.CoordBaseP2Bullet;
        for (int s = 0; s < AnalysisTables.CoordBulletSlots; s++)
        {
            int slot = baseSlot + s;
            var st = w.Raw(CoordRing.ColState(slot), index);
            if (st is null || !CoordRing.SlotIsAlive(slot, st.Value)) continue;
            var x = w.Float(CoordRing.ColX(slot), index);
            var y = w.Float(CoordRing.ColY(slot), index);
            if (x is null || y is null) continue;
            yield return new HazardBoardCandidate(HazardMatchKind.Bullet, slot, x.Value, y.Value, null);
        }
    }

    /// <summary>要素の位置と一致するExを探す。1枠に決まらなければ<c>null</c>。</summary>
    /// <remarks>同じtickの位置と比べるだけでは見つからないExがある（文は1tick先、咲夜は過去の位置）。そのため<see cref="ExIdentify(Window, int?, int?)"/>と同じ<see cref="ExIdentifyCore"/>で比べる。</remarks>
    private static HazardBoardCandidate? MatchExHazard(Window w, int side, int bas, double x, double y)
    {
        if (!HasExSlots(w)) return null;
        return MatchExHazardCore(bas, x, y, ExAtTick(w, side),
                                 (slot, bb, back) => ExItems.TrailTick(w, slot, bb, back),
                                 (slot, i) => SlotSegments.At(w, slot, i));
    }

    /// <summary>tickを渡すとそのtickのEx（枠の番号 → <see cref="ExItem"/>）を返す関数を作る。同じtickを何度も読むので結果を保存する。</summary>
    private static Func<int, IReadOnlyDictionary<int, ExItem>> ExAtTick(Window w, int side)
    {
        var memo = new Dictionary<int, Dictionary<int, ExItem>>();
        return j =>
        {
            if (!memo.TryGetValue(j, out var got))
            {
                got = new Dictionary<int, ExItem>();
                foreach (var o in ExItems.At(w, j, side)) got[o.Slot] = o;
                memo[j] = got;
            }
            return got;
        };
    }

    /// <summary><see cref="MatchExHazard(Window, int, int, double, double)"/>の本体。検査が<see cref="Window"/>なしで呼べるように分けてある。</summary>
    /// <remarks>
    /// <paramref name="bas"/>で探し、なければ1つ前のtickで探す。
    /// ほとんどのExは<paramref name="bas"/>で一致する。霊夢の陰陽玉（<c>ex_type</c>が0）は1つ前で一致する。1つ前だけで探すと大半のExが見つからなくなる。
    /// </remarks>
    public static HazardBoardCandidate? MatchExHazardCore(int bas, double x, double y,
        Func<int, IReadOnlyDictionary<int, ExItem>> at,
        Func<int, int, int, int?> trailTickOf,
        Func<int, int, (int Start, int End)?> segmentAt)
    {
        int? slot = ExIdentifyNear(bas, x, y, at, trailTickOf, segmentAt)?.Slot;
        return slot is int s ? new HazardBoardCandidate(HazardMatchKind.Ex, s, x, y, null) : null;
    }

    /// <summary><see cref="ExIdentifyCore"/>を<paramref name="bas"/>で試し、1枠に決まらなければ1つ前のtickで試す。</summary>
    /// <remarks>どちらでも決まらなければ<paramref name="bas"/>の答え（一致した枠が複数か0件）を返す。</remarks>
    internal static ExIdentity? ExIdentifyNear(int bas, double x, double y,
        Func<int, IReadOnlyDictionary<int, ExItem>> at,
        Func<int, int, int, int?> trailTickOf,
        Func<int, int, (int Start, int End)?> segmentAt)
    {
        var now = ExIdentifyCore(bas, x, y, at, trailTickOf, segmentAt);
        if (now?.Slot is not null) return now;
        var prev = ExIdentifyCore(bas - 1, x, y, at, trailTickOf, segmentAt);
        return prev?.Slot is not null ? prev : now;
    }

    /// <summary>要素の位置と一致する弾・敵・レーザーを探す。なければ<c>null</c>。</summary>
    /// <remarks>回転した矩形（<see cref="HazardKind.Obb"/>）を使うのはレーザーだけなので始点と角度をレーザーと比べる。ほかの形は中心の座標を弾と敵と比べる。</remarks>
    private static HazardBoardCandidate? MatchOnBoard(HazardElement e, IEnumerable<HazardBoardCandidate> candidates)
    {
        if (e.Kind == HazardKind.Obb)
        {
            foreach (var c in candidates)
            {
                if (c.Kind != HazardMatchKind.Laser) continue;
                if (Math.Abs(c.X - e.PivotX) > PivotTol || Math.Abs(c.Y - e.PivotY) > PivotTol) continue;
                if (c.Angle is double a && Math.Abs(a - e.Angle) <= AngleTol) return c;
            }
            return null;
        }
        foreach (var c in candidates)
        {
            if (c.Kind is HazardMatchKind.Laser or HazardMatchKind.Ex) continue;
            if (Math.Abs(c.X - e.X) <= PivotTol && Math.Abs(c.Y - e.Y) <= PivotTol) return c;
        }
        return null;
    }

    /// <summary>体当たりした敵をゲームの値から求める。体当たりの被弾でないか、座標を読めなければ<c>null</c>。</summary>
    /// <remarks>
    /// <c>hit_x,hit_y</c>は当たった判定要素の座標で、敵の判定要素は敵の座標から作られる。同じ座標の敵を探せば当たった敵が分かる。
    /// 同じ位置に重なった敵は、危険物リストで最初に自機と重なった要素の大きさで見分ける。大きさも同じなら一致した枠を全部返して1体には決めない。
    /// 被弾と同じtickに消えた敵は枠が空になっているので、直前の位置と動きから求めた位置で探す。
    /// <c>hit_x,hit_y</c>は弾などの被弾でも入るので先に種別を見る。見ないと弾の被弾にも敵の答えが出る。
    /// </remarks>
    public static EnemyIdentity? EnemyIdentify(IHitSource src, int? side = null, int? eventIndex = null)
    {
        if (src.Events.Count == 0) return null;
        if (HitType(src, side, eventIndex) != HitTypeKind.Contact) return null;
        // 種別を読んだ起点と同じ起点の座標を使う
        int? k = PickEventIndex(src, side, eventIndex);
        if (k is null) return null;
        var e = src.Events[k.Value];
        int sd = e.Side;
        if (FindHitKindTick(src, sd, e.Raw) is not int bas) return null;
        var hx = src.MainAt(HitXName(sd), bas);
        var hy = src.MainAt(HitYName(sd), bas);
        if (hx is null || hy is null || bas < 0 || bas >= src.TickCount) return null;
        // リストの要素が`hit_x,hit_y`と違う位置なら別の被弾のものなので使わない
        var el = src.HitElementAt(bas, sd) is { Kind: HazardKind.Aabb } h
                 && Math.Abs(h.X - hx.Value) <= PivotTol && Math.Abs(h.Y - hy.Value) <= PivotTol
            ? h : (HazardElement?)null;
        var (found, how, seen) = EnemiesAtPoint(src, sd, bas, hx.Value, hy.Value, el);
        var slots = found.Select(o => o.Slot).Distinct().OrderBy(x => x).ToList();
        return slots.Count == 1
            ? new EnemyIdentity(found[0].Slot, slots.Count, slots, found[0].EnemyClass, found[0].KindIndex, how, seen)
            : new EnemyIdentity(null, slots.Count, slots, null, null, how, seen);
    }

    /// <summary>tick <paramref name="bas"/>に位置（<paramref name="x"/>, <paramref name="y"/>）で当たり判定を置いた敵を探す。</summary>
    /// <param name="el">その位置にある危険物リストの要素。大きさで敵を見分けるのに使う。読めなければ<c>null</c>で、位置だけで探す。</param>
    /// <returns>見つかった敵、根拠の鍵、敵が枠にいたtick。消えた敵を見つけたときは1つ前のtickになる。</returns>
    private static (List<BoardItem> Found, string How, int SeenAt) EnemiesAtPoint(
        IHitSource src, int side, int bas, double x, double y, HazardElement? el)
    {
        var here = src.BoardAt(bas, side).Enemies
            .Where(o => o.X is double ox && o.Y is double oy
                        && Math.Abs(ox - x) <= PivotTol && Math.Abs(oy - y) <= PivotTol)
            .ToList();
        if (here.Count == 1) return (here, HowEnemyHitXy, bas);
        if (here.Count > 1)
        {
            var same = el is { } e ? here.Where(o => SameSize(o, e)).ToList() : [];
            return same.Count > 0 && same.Count < here.Count ? (same, HowEnemyHitSize, bas) : (here, HowEnemyHitXy, bas);
        }
        if (bas < 1) return ([], HowEnemyHitXy, bas);
        var before = src.BoardAt(bas - 2, side).Enemies;
        var gone = new List<BoardItem>();
        foreach (var a in src.BoardAt(bas - 1, side).Enemies)
        {
            if (a.X is not double ax || a.Y is not double ay) continue;
            // 敵には消えるtickにも同じ速さで動くものと動かずに消えるものがある。先に動かなかった場合の位置（直前の位置）と比べる
            bool near = Math.Abs(ax - x) <= VanishedTol && Math.Abs(ay - y) <= VanishedTol;
            // 枠は使い回されるので2tickとも同じ種類の敵だったときだけ動きを使う
            var b = before.Find(o => o.Slot == a.Slot && o.EnemyClass == a.EnemyClass && o.KindIndex == a.KindIndex);
            if (!near && b is { X: double bx, Y: double by })
                near = Math.Abs(2 * ax - bx - x) <= VanishedTol && Math.Abs(2 * ay - by - y) <= VanishedTol;
            if (!near) continue;
            if (el is { } e && !SameSize(a, e)) continue;
            gone.Add(a);
        }
        return (gone, HowEnemyVanished, bas - 1);
    }

    /// <summary>危険物リストの要素の大きさが、その敵の判定の大きさと合うか。敵の大きさが分からなければ<c>true</c>。</summary>
    private static bool SameSize(BoardItem o, HazardElement e)
    {
        var box = EnemySize.Of(o);
        if (box is null) return true;
        return !box.None
            && e.HalfX >= box.HalfW - HalfTol && e.HalfX <= box.HalfWMax + HalfTol
            && e.HalfY >= box.HalfH - HalfTol && e.HalfY <= box.HalfHMax + HalfTol;
    }

    public static EnemyIdentity? EnemyIdentify(Window w, int? side = null, int? eventIndex = null) =>
        EnemyIdentify(WindowHits.For(w), side, eventIndex);

    /// <summary>自機と重なっていた敵を位置関係から推定する。</summary>
    /// <remarks>
    /// <see cref="EnemyIdentify(IHitSource, int?, int?)"/>で決まらなかったときに使う。推定なので当たった敵が候補に入らないこともある。
    /// 妖精の大きさは種類とbit9で決まる。どちらかを読めない被弾窓では大きさが1つに決まらないので最小と最大の両方で調べる。
    /// 判定は敵の矩形と自機の矩形の重なり（<c>0x0041BDF0</c>。敵は半径も角度も0で登録される）。楕円で調べると矩形の角での被弾を見落とす。
    /// 判定を持たないと分かっている敵（<see cref="EnemyHitbox.None"/>）と、分類を読めない敵は候補にしない。
    /// </remarks>
    public static EnemyCandidateSet EnemyCandidatesOf(IHitSource src, WindowEvent e, int side,
                                                      double playerSide, int span = DefaultSpan)
    {
        var found = new List<int>();
        var sure = new List<int>();
        for (int k = e.Index - span; k <= e.Index + span; k++)
        {
            if (k < 0 || k >= src.TickCount) continue;
            var px = src.MainAt(PosXName(side), k);
            var py = src.MainAt(PosYName(side), k);
            if (px is null || py is null) continue;
            // 自機に体当たりするのは同じサイドの盤面にいる敵なので`side`の盤面を見る
            foreach (var o in src.BoardAt(k, side).Enemies)
            {
                var box = EnemySize.Of(o);
                if (box is null || box.None || o.X is null || o.Y is null) continue;
                if (!CoversRect(px.Value, py.Value, o.X.Value, o.Y.Value,
                                box.HalfWMax, box.HalfHMax, playerSide)) continue;
                if (!found.Contains(o.Slot)) found.Add(o.Slot);
                if (!sure.Contains(o.Slot)
                    && CoversRect(px.Value, py.Value, o.X.Value, o.Y.Value,
                                  box.HalfW, box.HalfH, playerSide))
                    sure.Add(o.Slot);
            }
        }
        found.Sort();
        sure.Sort();
        return new EnemyCandidateSet(found, sure, !found.SequenceEqual(sure));
    }

    public static EnemyCandidateSet EnemyCandidatesOf(Window w, WindowEvent e, int side,
                                                      double playerSide, int span = DefaultSpan) =>
        EnemyCandidatesOf(WindowHits.For(w), e, side, playerSide, span);

    /// <summary>自機の判定が矩形の判定と重なっているか。</summary>
    /// <remarks>矩形との判定（<c>0x0041BDF0</c>）では相手の半幅に自機の一辺の半分を足す。円との判定（<c>0x0041BE70</c>）では一辺をそのまま足すのでこの関数は使えない。</remarks>
    /// <param name="halfW">相手の判定の半幅。</param>
    /// <param name="halfH">相手の判定の半高。</param>
    /// <param name="playerSide">自機の判定の一辺。半分にするのはこの関数の中。</param>
    public static bool CoversRect(double px, double py, double cx, double cy,
                                  double halfW, double halfH, double playerSide) =>
        Math.Abs(px - cx) <= halfW + playerSide * 0.5
        && Math.Abs(py - cy) <= halfH + playerSide * 0.5;

    /// <summary>当たったExをゲームの値から求める。種別がExサークルでも体当たりでもないか、枠か座標の記録がなければ<c>null</c>。</summary>
    /// <remarks>
    /// <c>hit_x,hit_y</c>は当たった判定要素の座標（<c>+0x00</c> / <c>+0x04</c>）で、Exの判定要素はExの座標から作られる。同じ座標のExを探せば当たったExが分かる。
    /// 比べるのは<c>hit_kind</c>が入っていたtick（<c>base</c>）の位置。被弾はその1つ前のtickに起きるが、Exは動いた後に判定を置くので<c>base</c>の記録と一致する。例外は3つ。
    /// 霊夢の陰陽玉（<c>ex_type</c>が0）: 1つ前のtickの位置と一致することがあるので、<c>base</c>で決まらなければ<c>base - 1</c>でも比べる（<see cref="ExIdentifyNear"/>）
    /// 文: 動いた後の位置に速度をもう1回足して判定を置く（<c>0x449503</c>〜<c>0x449531</c>）ので<c>base + 1</c>の位置と比べる
    /// 咲夜: 判定は円5個で、そのExが過去に通った位置に並ぶ（<see cref="ExHitbox.Trail"/>）。凍結中は進まないのでtickではなく更新の回数で遡る（<see cref="ExItems.TrailTick"/>）
    /// どの位置と比べるかはExの種類ごとの表（<see cref="ExHitbox"/>）で決める。前後のtickを全部試すとたまたま同じ座標にいた別のExと一致しても気付けない。
    /// 判定を作らないEx（毒霧・弾幕裁判・咲夜の親など）は位置が一致しても選ばない。そのtickに判定が出ていたかは見ない。その条件が誤っていると当たったExを外してしまうため。
    /// 種別が体当たりのときも調べる。チルノのExは矩形なのでこの種別になる。
    /// 1枠に決まらなければ<see cref="ExIdentity.Slot"/>を<c>null</c>にし、一致した枠を<see cref="ExIdentity.MatchedSlots"/>に入れる。
    /// </remarks>
    public static ExIdentity? ExIdentify(Window w, int? side = null, int? eventIndex = null)
    {
        var src = WindowHits.For(w);
        if (src.Events.Count == 0) return null;
        // 座標リングv3以前はExの枠を記録していない
        if (!HasExSlots(w)) return null;
        var ht = HitType(src, side, eventIndex);
        if (ht != HitTypeKind.ExCircle && ht != HitTypeKind.Contact) return null;
        int? k = PickEventIndex(src, side, eventIndex);
        if (k is null) return null;
        var e = src.Events[k.Value];
        int sd = e.Side;
        // 種別と座標を同じtickから読む
        if (FindHitKindTick(src, sd, e.Raw) is not int b) return null;
        var hx = src.MainAt(HitXName(sd), b);
        var hy = src.MainAt(HitYName(sd), b);
        if (hx is null || hy is null || b < 0 || b >= w.TickCount) return null;
        return ExIdentifyNear(b, hx.Value, hy.Value, ExAtTick(w, sd),
                              (slot, bb, back) => ExItems.TrailTick(w, slot, bb, back),
                              (slot, i) => SlotSegments.At(w, slot, i));
    }

    /// <summary><see cref="ExIdentify(Window, int?, int?)"/>の本体。検査が<see cref="Window"/>なしで呼べるように分けてある。</summary>
    /// <param name="bas"><c>hit_kind</c>が入っていたtick。</param>
    /// <param name="at">tickを渡すとそのtickにいるEx（枠の番号 → <see cref="ExItem"/>）を返す関数。</param>
    /// <param name="trailTickOf">枠・tick・段数を渡すとその段数だけ前に更新されたtickを返す関数。遡れなければ<c>null</c>。</param>
    /// <param name="segmentAt">枠とtickを渡すと同じExがその枠を使っていた区間を返す関数。</param>
    public static ExIdentity? ExIdentifyCore(int bas, double hx, double hy,
        Func<int, IReadOnlyDictionary<int, ExItem>> at,
        Func<int, int, int, int?> trailTickOf,
        Func<int, int, (int Start, int End)?> segmentAt)
    {
        double tol = PivotTol;
        var found = new List<(ExItem Item, string How)>();

        // 判定が1tick先の位置に置かれるEx（文）
        foreach (var o in at(bas + 1).Values)
        {
            var how = ExHitHow(o.Hitbox, 1);
            if (how is null) continue;
            if (Math.Abs(o.X - hx) <= tol && Math.Abs(o.Y - hy) <= tol) found.Add((o, how));
        }
        // 判定が記録された位置に置かれるEx（ほとんどのEx）
        var baseItems = at(bas);
        foreach (var o in baseItems.Values)
        {
            var how = ExHitHow(o.Hitbox, 0);
            if (how is null) continue;
            if (Math.Abs(o.X - hx) <= tol && Math.Abs(o.Y - hy) <= tol) found.Add((o, how));
        }
        // 判定が過去の位置に並ぶEx（咲夜）。`bas`にいないExは判定を置いていないので調べない
        foreach (var (slot, o0) in baseItems)
        {
            var trail = o0.Hitbox?.Trail;
            if (trail is null) continue;
            foreach (var back in trail)
            {
                if (back <= 0) continue;       // 0は今の位置で、上で調べた
                var j = trailTickOf(slot, bas, back);
                if (j is null) continue;
                if (!at(j.Value).TryGetValue(slot, out var o)) continue;
                var how = ExHitHow(o.Hitbox, -back);
                if (how is null) continue;
                if (Math.Abs(o.X - hx) <= tol && Math.Abs(o.Y - hy) <= tol) found.Add((o, how));
            }
        }
        // 1tick先の記録が凍結で動いていないと、文のExは上の比較で一致しない。一致した枠がないときだけ、計算した1tick先の位置で比べる
        if (found.Count == 0)
            found = ExHitNextTickExtrapolated(bas, hx, hy, at, segmentAt);

        var slots = found.Select(f => f.Item.Slot).Distinct().OrderBy(x => x).ToList();
        if (slots.Count != 1)
            // 1枠に決まらないので一致した枠だけを返す
            return new ExIdentity(null, HowExHit, slots.Count, slots, null, null);
        var (item, how1) = found[0];
        return new ExIdentity(item.Slot, how1, 1, slots, item.ExType, item.Name);
    }

    /// <summary>判定が1tick先の位置に置かれるEx（文）を、計算した1tick先の位置で比べる。</summary>
    /// <remarks>許す差は<see cref="PivotTol"/>のまま広げない。広げると無関係なExとも一致する。</remarks>
    private static List<(ExItem Item, string How)> ExHitNextTickExtrapolated(
        int bas, double hx, double hy,
        Func<int, IReadOnlyDictionary<int, ExItem>> at,
        Func<int, int, (int Start, int End)?> segmentAt)
    {
        var outList = new List<(ExItem, string)>();
        double tol = PivotTol;
        foreach (var o in at(bas).Values)
        {
            if (ExHitHow(o.Hitbox, 1) != HowExHitNextTick) continue;
            var p = ExExtrapolatedXy(o.Slot, bas, at, segmentAt);
            if (p is null) continue;
            if (Math.Abs(p.Value.X - hx) <= tol && Math.Abs(p.Value.Y - hy) <= tol)
                outList.Add((o, HowExHitNextTickExtrapolated));
        }
        return outList;
    }

    /// <summary>直前3tickの位置から次のtickの位置を計算する。3tickそろわなければ<c>null</c>。</summary>
    /// <remarks>
    /// 文のExは向きが一定で速さが毎フレーム0.1ずつ増える（<c>0x0044940E: fadds 0x48e4b0</c>。<c>0x0048E4B0</c>の値は<c>0.1f</c>）ので次の位置は2次式で正確に求まる。
    /// 枠は使い回されるので3tickとも同じExだったことを<paramref name="segmentAt"/>で調べる。
    /// </remarks>
    private static (double X, double Y)? ExExtrapolatedXy(int slot, int bas,
        Func<int, IReadOnlyDictionary<int, ExItem>> at,
        Func<int, int, (int Start, int End)?> segmentAt)
    {
        if (bas - 2 < 0) return null;
        var seg = segmentAt(slot, bas);
        if (seg is null || seg.Value.Start > bas - 2) return null;
        var pts = new (double X, double Y)[3];
        int idx = 0;
        foreach (var j in new[] { bas, bas - 1, bas - 2 })
        {
            if (!at(j).TryGetValue(slot, out var o)) return null;   // 座標を読めないか、別のサイドにいる
            pts[idx++] = (o.X, o.Y);
        }
        return ExItems.ExtrapolateNext(pts[0], pts[1], pts[2]);
    }

    /// <summary>Exの種類の表を見て、判定が<paramref name="off"/>の位置に置かれるなら根拠の鍵を返す。置かれなければ<c>null</c>。</summary>
    /// <param name="off">1 = 1tick先、0 = 記録された位置、負 = その段数だけ前の位置（tickではなく更新の回数）。</param>
    private static string? ExHitHow(ExHitbox? box, int off)
    {
        if (box is null || box.EffectOnly) return null;      // 判定要素を作らないEx
        if (box.Center == "next_tick") return off == 1 ? HowExHitNextTick : null;
        if (box.Trail is { Count: > 0 } trail)
        {
            if (!trail.Contains(-off)) return null;
            return off == 0 ? HowExHit : HowExHitTrail;
        }
        return off == 0 ? HowExHit : null;
    }

    /// <summary>被弾窓がExの枠を記録しているか（座標リングv4以降か）。</summary>
    public static bool HasExSlots(IHitSource src) => CoordRing.SlotCountHasEx(src.SlotCount);

    public static bool HasExSlots(Window w) => CoordRing.SlotCountHasEx(w.Meta.SlotCount);

    /// <summary>当たったものを求める。被弾窓に起点がなければ<c>null</c>。</summary>
    /// <remarks>
    /// 1つに決まれば<see cref="HitCandidateSet.ResolvedSlot"/>に入れ、<see cref="HitCandidateSet.Slots"/>は空にする。
    /// <paramref name="side"/>の側に起点がなければ被弾窓全体から起点を選ぶ。どちらの側の答えかは<see cref="HitCandidateSet.Side"/>に入る。
    /// <see cref="IHitSource"/>を渡す形ではExの枠を調べない。
    /// </remarks>
    /// <param name="playerSide">自機の判定の一辺。表が画面側にあるので呼び出し元が渡す。渡さなければ敵の推定をせず<see cref="WhyNoPlayerSide"/>を返す。</param>
    public static HitCandidateSet? Resolve(IHitSource src, int? side = null, int? eventIndex = null,
                                           double? playerSide = null, double margin = DefaultMargin,
                                           int span = DefaultSpan) =>
        ResolveCore(src, side, eventIndex, playerSide, margin, span, exIdentify: null);

    /// <inheritdoc cref="Resolve(IHitSource, int?, int?, double?, double, int)"/>
    /// <remarks>Exの枠も調べる（<see cref="ExIdentify"/>）。本番ではこの形を使う。</remarks>
    public static HitCandidateSet? Resolve(Window w, int? side = null, int? eventIndex = null,
                                           double? playerSide = null, double margin = DefaultMargin,
                                           int span = DefaultSpan) =>
        ResolveCore(WindowHits.For(w), side, eventIndex, playerSide, margin, span,
                   exIdentify: () => ExIdentify(w, side, eventIndex));

    /// <summary>2つの<c>Resolve</c>の本体。</summary>
    /// <param name="exIdentify">当たったExをゲームの値から求める関数。<c>null</c>ならExの枠を調べない。</param>
    private static HitCandidateSet? ResolveCore(IHitSource src, int? side, int? eventIndex,
                                                double? playerSide, double margin, int span,
                                                Func<ExIdentity?>? exIdentify)
    {
        int? k = PickEventIndex(src, side, eventIndex);
        if (k is null) return null;
        var e = src.Events[k.Value];
        int sd = e.Side;
        var ht = HitType(src, side, eventIndex);
        bool hasEx = HasExSlots(src);

        HitCandidateSet Out(HitConfidence conf, int? resolved, IReadOnlyList<int> slots, string how,
                            string? why, bool ranged = false, IReadOnlyList<int>? sure = null,
                            bool exChecked = true, bool howFromEx = false, WindowEvent? from = null,
                            int? seenAt = null)
        {
            var other = from is { } f && HitNumber(src, f) is int n && HitNumber(src, e) is int p && n != p
                ? f : (WindowEvent?)null;
            return new()
            {
                OtherHitNumber = other is { } o ? HitNumber(src, o) : null,
                OtherHitIndex = other?.Index,
                Type = ht,
                Side = sd,
                EventIndex = k.Value,
                Confidence = conf,
                ResolvedSlot = resolved,
                Slots = slots,
                SureSlots = sure ?? [],
                SizeRanged = ranged,
                HowKey = how,
                HowFromEx = howFromEx,
                WhyKey = why,
                ExPathChecked = exChecked,
                SeenAt = seenAt,
            };
        }

        if (ht == HitTypeKind.Laser)
        {
            var got = LaserIdentify(src, side, eventIndex, margin);
            if (got is not null && (got.How == LaserHow.Pivot || got.How == LaserHow.PivotAngle))
                return Out(HitConfidence.Resolved, got.Slot, [], "", WhyResolved, from: got.From);
            if (got is not null && got.FanSlots.Count > 0)
                // 始点が一致した扇はゲームの値での絞り込みで、それ以外は推定
                return got.How == LaserHow.PivotGeometry
                    ? Out(HitConfidence.Narrowed, null, got.FanSlots, HowLaserFan, null, from: got.From)
                    : Out(HitConfidence.Guessed, null, got.FanSlots, HowLaserGeometry, null);
            var c = LaserCandidatesOf(src, sd, margin, k.Value);
            var slots = c.Select(r => r.Slot).ToList();
            return c.Count > 0
                ? Out(HitConfidence.Guessed, null, slots, HowLaserGeometry, null)
                : Out(HitConfidence.Unavailable, null, [], "", WhyLaserNotFound);
        }

        if (ht is HitTypeKind.ExCircle or HitTypeKind.Contact)
        {
            bool wantRect = ht == HitTypeKind.Contact;
            // 敵はExの枠の記録がなくても調べられるので体当たりなら先へ進む
            if (!hasEx && !wantRect)
                return Out(HitConfidence.Unavailable, null, [], "", WhyNoExSlots);

            // Exを敵より先に調べる。`exIdentify`がなければ調べられないので`exChecked`は`false`のままになる
            ExIdentity? exGot = null;
            bool exChecked = false;
            if (hasEx && exIdentify is not null)
            {
                exGot = exIdentify();
                exChecked = true;                       // 一致したExが0件でも調べたことにする
                if (exGot is not null && exGot.Slot is not null)
                    // 1つに決まったときも`howFromEx`を`true`にする。画面が「Exの矩形」と「敵」のどちらに決まったのかを見分けるのに使う
                    return Out(HitConfidence.Resolved, exGot.Slot, [], "", WhyResolved,
                               exChecked: true, howFromEx: true);
            }

            var foe = wantRect ? EnemyIdentify(src, side, eventIndex) : null;
            if (exGot is not null && exGot.MatchedSlots.Count > 0)
            {
                // Exと一致したが1枠に決まらない。ゲームの値での絞り込みなので推定より優先する。
                // 同じ位置に敵もいれば、その敵に当たったのかもしれないので候補に加える
                bool both = foe is { How: not HowEnemyVanished, MatchedSlots.Count: > 0 };
                return Out(HitConfidence.Narrowed, null,
                           both ? [.. exGot.MatchedSlots, .. foe!.MatchedSlots] : exGot.MatchedSlots,
                           both ? HowExOrEnemy : exGot.How, null, exChecked: true, howFromEx: true);
            }
            if (foe is { Slot: not null })
                return Out(HitConfidence.Resolved, foe.Slot, [], "", WhyResolved, exChecked: exChecked,
                           seenAt: foe.SeenAt);
            if (foe is not null && foe.MatchedSlots.Count > 0)
                return Out(HitConfidence.Narrowed, null, foe.MatchedSlots, foe.How, null,
                           exChecked: exChecked, seenAt: foe.SeenAt);
            if (playerSide is null)
                return Out(HitConfidence.Unavailable, null, [], "", WhyNoPlayerSide, exChecked: exChecked);
            // Exでは位置関係からの推定をまだ実装していない
            if (!wantRect)
                return Out(HitConfidence.Unavailable, null, [], "", WhyExNotPorted, exChecked: exChecked);
            var enemy = EnemyCandidatesOf(src, e, sd, playerSide.Value, span);
            if (enemy.Slots.Count > 0)
                return Out(HitConfidence.Guessed, null, enemy.Slots,
                           enemy.Ranged ? HowEnemyRanged : HowEnemy, null,
                           ranged: enemy.Ranged, sure: enemy.SureSlots, exChecked: exChecked);
            // Exの枠の記録がなければExに当たっていたのかもしれない
            return Out(HitConfidence.Unavailable, null, [], "",
                       hasEx ? WhyEnemyNotFound : WhyNoExSlots, exChecked: exChecked);
        }

        if (ht == HitTypeKind.Bullet)
        {
            var got = BulletCulpritFrom(src, side, eventIndex);
            return got is { } b
                ? Out(HitConfidence.Resolved, b.Slot, [], "", WhyResolved, from: b.From)
                : Out(HitConfidence.Unavailable, null, [], "", WhyBulletNoPtr);
        }
        return Out(HitConfidence.Unavailable, null, [], "", WhyUnknownType);
    }

    /// <summary>枠の位置を被弾窓の先頭から<paramref name="upto"/>まで並べた軌跡。</summary>
    /// <remarks>
    /// 弾が消えた枠にはすぐ別の弾が入るので同じものが枠を使っていた区間（<see cref="SlotSegments"/>）ごとに分ける。
    /// <paramref name="at"/>を渡すとそのtickにいたものの区間だけを返す。
    /// <paramref name="at"/>を渡さないか、そのtickに何もいなければ全区間を返す。枠が空かないまま別のものに替わったtickは<c>null</c>にして線を切る（そのtickの位置は描かれない）。
    /// Exの枠を渡すと例外になる。Exの座標は画面座標で入っているtickがあり補正が要るので<see cref="ExItems.Trail"/>を使う。
    /// </remarks>
    /// <returns>長さは<c>min(upto, TickCount - 1) + 1</c>。要素が<c>null</c> = 何もいないか別のものだった、<c>X</c>と<c>Y</c>が<c>null</c> = いたが座標を読めなかった。</returns>
    public static TrailPoint?[] Trail(Window w, int slot, int upto, int? at = null)
    {
        if (CoordRing.IsExSlot(slot))
            throw new NotSupportedException(
                $"slot {slot}はExの枠です。軌跡はExItems.Trailで作ってください");
        return TrailCore(w.TickCount, upto, at,
                         i => SlotSegments.At(w, slot, i),
                         i => new TrailPoint(w.Float(CoordRing.ColX(slot), i),
                                             w.Float(CoordRing.ColY(slot), i)));
    }

    /// <summary>軌跡を作る本体。<see cref="ExItems.Trail"/>と検査も使う。</summary>
    /// <param name="segmentAt">tickを渡すと同じものが枠を使っていた区間を返す関数。</param>
    /// <param name="pointAt">tickを渡すと位置を返す関数。</param>
    public static TrailPoint?[] TrailCore(int tickCount, int upto, int? at,
                                          Func<int, (int Start, int End)?> segmentAt,
                                          Func<int, TrailPoint> pointAt)
    {
        int end = Math.Min(upto, tickCount - 1);
        // `at`に何もいなければ`keep`は`null`になり、全区間を返す
        var keep = at is null ? null : segmentAt(at.Value);
        var outv = new TrailPoint?[Math.Max(0, end + 1)];
        for (int i = 0; i <= end; i++)
        {
            var seg = segmentAt(i);
            // 何もいないか、`at`とは別のもの
            if (seg is null || (keep is not null && seg.Value != keep.Value)) { outv[i] = null; continue; }
            // 空きを挟まずに別のものが入った最初のtick
            if (keep is null && i == seg.Value.Start && segmentAt(i - 1) is not null)
            {
                outv[i] = null;
                continue;
            }
            outv[i] = pointAt(i);
        }
        return outv;
    }

    /// <summary>使う起点の番号。<paramref name="eventIndex"/>を渡さなければ被弾窓を代表する起点（<see cref="Window.PrimaryEventIndex"/>）。起点がなければ<c>null</c>。</summary>
    private static int? PickEventIndex(IHitSource src, int? side, int? eventIndex)
    {
        if (eventIndex is int k && k >= 0 && k < src.Events.Count) return k;
        return src.PrimaryEventIndex(side);
    }

    /// <summary>1回の被弾とみなす起点の幅（tick）。</summary>
    /// <remarks>同じ被弾でも<c>life_raw</c>の起点と<c>hit_kind</c>の起点は数tickずれて入る。<c>TH09.Record</c>の<c>HitClusterTicks</c>と同じ値にする。</remarks>
    private const int SameHitTicks = 4;

    /// <summary>その起点がその側の何回目の被弾か（1始まり）。被弾でない起点は<c>null</c>。</summary>
    private static int? HitNumber(IHitSource src, WindowEvent e)
    {
        int n = 0, start = -SameHitTicks;
        foreach (var x in src.Events.Where(x => x.Side == e.Side
                     && !Window.NonHitTriggers.Contains(x.Trigger, StringComparer.Ordinal)).OrderBy(x => x.Raw))
        {
            if (x.Raw - start >= SameHitTicks) { n++; start = x.Raw; }
            if (x == e) return n;
        }
        return null;
    }

    /// <summary>弾とレーザーを求めるときに試す起点の並び。</summary>
    /// <remarks>先頭から順に試し、最初に答えが出たものを使う。<see cref="PickEventIndex"/>のように1つに絞らないのは、代表の起点では値を読めず次の起点で読めることがあるため。</remarks>
    private static List<WindowEvent> EventFan(IHitSource src, int? side, int? eventIndex)
    {
        var ev = src.Events;
        if (eventIndex is int k && k >= 0 && k < ev.Count) return [ev[k]];
        var byside = ev.Where(x => side is null || x.Side == side.Value).ToList();
        return byside.Count > 0 ? byside : ev.ToList();
    }
}

/// <summary>ゲームが記録した被弾の位置と、それを読んだtick（<c>At</c>）。</summary>
public readonly record struct HitPointAt(double X, double Y, int At);

/// <summary>当たったものを求めるのに使う被弾窓の値。</summary>
/// <remarks>本番は<see cref="WindowHits"/>を使う。検査は合成した値を渡す。</remarks>
public interface IHitSource
{
    /// <summary>被弾窓の長さ。</summary>
    int TickCount { get; }
    /// <summary>被弾窓が記録している枠の数。</summary>
    int SlotCount { get; }
    /// <summary>被弾窓の起点。1回の被弾が2件入ることがある（<see cref="Window.Events"/>）。</summary>
    IReadOnlyList<WindowEvent> Events { get; }
    /// <summary>主リングの値。列がない・範囲外・読めなかったtickは<c>null</c>。</summary>
    double? MainAt(string name, int i);
    /// <summary>tick <paramref name="i"/>の盤面（生きているものだけ）。</summary>
    Board BoardAt(int i, int side);
    /// <summary>被弾窓を代表する起点の番号。先頭がクイックなら後の被弾を選ぶ。</summary>
    int? PrimaryEventIndex(int? side);
    /// <summary>tick <paramref name="i"/>の危険物リストで最初に自機と重なった要素。記録がないか重なりがなければ<c>null</c>。</summary>
    HazardElement? HitElementAt(int i, int side);
}

/// <summary><see cref="Window"/>を<see cref="IHitSource"/>として使うためのラッパー。被弾窓1本に1つだけ作る。</summary>
/// <remarks>
/// <c>Window.Events()</c>は呼ぶたびに一覧を作り直すので結果を保存して使い回す。
/// <see cref="ConditionalWeakTable{TKey,TValue}"/>に入れるのは、使い終わった被弾窓をメモリに残さないため。
/// </remarks>
public sealed class WindowHits : IHitSource
{
    private readonly Window _w;
    // `_w`はロックに使わない。外からも見えるのでほかの場所のlockとぶつかりうる
    private readonly object _gate = new();
    private List<WindowEvent>? _events;

    private WindowHits(Window w) => _w = w;

    private static readonly ConditionalWeakTable<Window, WindowHits> Cached = new();

    public static WindowHits For(Window w) => Cached.GetValue(w, static x => new WindowHits(x));

    public int TickCount => _w.TickCount;
    public int SlotCount => _w.Meta.SlotCount;

    public IReadOnlyList<WindowEvent> Events
    {
        get { lock (_gate) { return _events ??= _w.Events(); } }
    }

    public double? MainAt(string name, int i) => _w.MainAt(name, i);
    public Board BoardAt(int i, int side) => _w.BoardAt(i, side);
    public int? PrimaryEventIndex(int? side) => _w.PrimaryEventIndex(side);
    public HazardElement? HitElementAt(int i, int side) => HitCandidates.FirstOverlapAt(_w, side, i);
}

/// <summary>レーザー1本の中心線の両端と半幅。<c>X1,Y1</c>が<c>Tail</c>側、<c>X2,Y2</c>が<c>Head</c>側。</summary>
public readonly record struct LaserSeg(double X1, double Y1, double X2, double Y2, double Half);

/// <summary>推定したレーザーの候補1本。<c>Distance</c>は自機から中心線までの距離。</summary>
public readonly record struct LaserCandidate(int Slot, double Distance, double HalfWidth);

/// <summary>当たったレーザーの答え。</summary>
/// <param name="Slot">選んだ枠。選べなければ<c>null</c>。ゲームの値で決まったのか推定なのかは<paramref name="How"/>で分かる。</param>
/// <param name="How">選んだ根拠。</param>
/// <param name="Fan"><paramref name="FanSlots"/>の数。</param>
/// <param name="FanSlots">始点が一致した枠の全部。<see cref="LaserHow.GeometryOnly"/>なら自機の近くにあった枠の全部。</param>
/// <param name="Distance">推定で選んだときの自機からの距離。ゲームの値で決まったなら<c>null</c>。</param>
public sealed record LaserIdentity(int? Slot, LaserHow How, int Fan,
                                   IReadOnlyList<int> FanSlots, double? Distance)
{
    /// <summary>始点が一致した起点。<see cref="LaserHow.GeometryOnly"/>なら<c>null</c>。</summary>
    public WindowEvent? From { get; init; }
}

/// <summary>体当たりした敵の答え。</summary>
/// <param name="Slot">1体に決まったときの枠。決まらなければ<c>null</c>。</param>
/// <param name="Matched"><c>hit_x,hit_y</c>と一致した枠の数。</param>
/// <param name="MatchedSlots">一致した枠。複数なら同じ位置に敵が重なっていて、大きさが同じか大きさを比べられないので見分けられない。</param>
/// <param name="EnemyClass">1体に決まったときの敵の分類。</param>
/// <param name="KindIndex">1体に決まったときの種別インデックス。妖精なら種類の番号。読めなければ<c>null</c>。</param>
/// <param name="How">根拠の鍵（<see cref="HitCandidates.HowEnemyHitXy"/>など）。</param>
/// <param name="SeenAt">その敵が枠にいたtick。被弾と同じtickに消えた敵では1つ前になる。</param>
public sealed record EnemyIdentity(int? Slot, int Matched, IReadOnlyList<int> MatchedSlots, string? EnemyClass,
                                   int? KindIndex, string How, int SeenAt);

/// <summary>当たったExの答え。</summary>
/// <param name="Slot">1枠に決まったときの枠。決まらなければ<c>null</c>。</param>
/// <param name="How">根拠の鍵（<see cref="HitCandidates.HowExHit"/>など）。1枠に決まらないときは常に<see cref="HitCandidates.HowExHit"/>。</param>
/// <param name="Matched"><c>hit_x,hit_y</c>と一致した枠の数。</param>
/// <param name="MatchedSlots">一致した枠。複数なら同じ位置に重なっていて見分けられない。</param>
/// <param name="ExType">1枠に決まったときのExの種類の番号。</param>
/// <param name="Name">1枠に決まったときのExの内部名。</param>
public sealed record ExIdentity(int? Slot, string How, int Matched, IReadOnlyList<int> MatchedSlots,
                                int? ExType, string? Name);

/// <summary>自機と重なっていた敵（位置関係からの推定）。</summary>
/// <param name="Slots">判定の大きさが最大なら重なっていた枠。</param>
/// <param name="SureSlots">判定の大きさが最小でも重なっていた枠。</param>
/// <param name="Ranged"><paramref name="Slots"/>と<paramref name="SureSlots"/>が違うかどうか。妖精の判定の大きさによって候補が変わるときに違う。</param>
public readonly record struct EnemyCandidateSet(IReadOnlyList<int> Slots, IReadOnlyList<int> SureSlots, bool Ranged);

/// <summary>軌跡の1点。<c>X</c>と<c>Y</c>の<c>null</c>は「いたが座標を読めなかった」を表す。</summary>
public readonly record struct TrailPoint(double? X, double? Y);

/// <summary>当たったものの答え。1つに決まった枠か候補の枠が入る。</summary>
public sealed class HitCandidateSet
{
    /// <summary>被弾の種別。読めなければ<c>null</c>（クイックの起点など）。</summary>
    public required HitTypeKind? Type { get; init; }
    /// <summary>どちらのサイドの被弾か。</summary>
    public required int Side { get; init; }
    /// <summary>答えを求めた起点（<see cref="IHitSource.Events"/>の番号）。</summary>
    public required int EventIndex { get; init; }
    public required HitConfidence Confidence { get; init; }
    /// <summary>ゲームの値で1つに決まった枠。決まらなければ<c>null</c>。入っているとき<see cref="Slots"/>は空。</summary>
    public required int? ResolvedSlot { get; init; }
    /// <summary>候補の枠の全部。</summary>
    public required IReadOnlyList<int> Slots { get; init; }
    /// <summary>候補のうち、判定の大きさが最小でも自機と重なっていた枠。敵の推定のとき以外は空。</summary>
    public required IReadOnlyList<int> SureSlots { get; init; }
    /// <summary>判定の大きさを最小にするか最大にするかで候補が変わるか。敵の推定のときだけ<c>true</c>になりうる。</summary>
    public required bool SizeRanged { get; init; }
    /// <summary>候補の選び方の鍵（<c>HitCandidates.How*</c>）。候補がなければ空文字。画面に出す文は、<see cref="HowFromEx"/>が<c>true</c>なら<see cref="HitCandidates.ExHowJa"/>、<c>false</c>なら<see cref="HitCandidates.HowJa"/>で取得する。</summary>
    public required string HowKey { get; init; }
    /// <summary>Exの枠との一致から出た答えか。</summary>
    /// <remarks>種別が体当たりの答えにはExの矩形と敵の両方がありうる。根拠の鍵（<c>hit座標</c>）も同じなのでこの値で見分ける。</remarks>
    public required bool HowFromEx { get; init; }
    /// <summary>候補がない理由の鍵（<c>HitCandidates.Why*</c>）。候補があれば<c>null</c>。画面に出す文は<see cref="HitCandidates.WhyJa"/>で取得する。</summary>
    public required string? WhyKey { get; init; }
    /// <summary>Exの枠との一致を調べたか。<c>false</c>は「Exではなかった」という意味ではない。</summary>
    /// <remarks>
    /// 一致したExが0件でも調べたなら<c>true</c>。種別が弾やレーザーなら調べる必要がないので<c>true</c>。<c>false</c>になるのは次の2つ。
    /// 種別がExサークルか体当たりで、<see cref="HitCandidates.Resolve(IHitSource, int?, int?, double?, double, int)"/>を使った（Exの枠を読めない）
    /// 種別が体当たりで、被弾窓がExの枠を記録していない
    /// </remarks>
    public required bool ExPathChecked { get; init; }
    /// <summary>代表の起点とは別の被弾から答えが出たときの、その被弾の番号（その側で1始まり）。代表の起点と同じ被弾なら<c>null</c>。</summary>
    public int? OtherHitNumber { get; init; }
    /// <summary><see cref="OtherHitNumber"/>の被弾を盤面で見るtick。枠は使い回されるので軌跡や由来はこのtickにいたものを見る。</summary>
    public int? OtherHitIndex { get; init; }
    /// <summary>体当たりした敵が枠にいたtick。敵に決まったか敵で絞れたとき以外は<c>null</c>。枠は使い回されるので、軌跡と区間はこのtickにいたものを見る。</summary>
    public int? SeenAt { get; init; }
}
