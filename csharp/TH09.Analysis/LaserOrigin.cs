using TH09.Generated;

namespace TH09.Analysis;

/// <summary>レーザーを作った敵を記録から取り出し、どの攻撃のレーザーかを判定する。</summary>
/// <remarks>
/// 座標リングv10からは、レーザー枠の<c>state</c>に作った敵の情報も入っている。
/// bit0〜2: 0 = 空き、0以外 = 使用中
/// bit3〜7: 作った敵のsub + 1。0 = 不明、31 = subが30以上
/// bit8〜15: 作った敵の枠 + 1。0 = 不明
/// subは敵の動作スクリプトの中の手続きの番号。
/// レーザーを出現させる関数を呼ぶ場所はゲームの中に1つしかなく、弾のように呼び出し元では見分けられない。そのため作った敵のsubで見分ける。
/// 枠が使用中かは調べない。先に<see cref="CoordRing.SlotIsAlive"/>で調べておく。
/// </remarks>
public static partial class LaserOrigin
{
    // 作った敵のsub。番号の意味はキャラごとに違うので`Classify`でキャラと組にして判定する。
    // 実戦でレーザーを撃つのは魔理沙と映姫だけ。ほかの14人は、スクリプトにレーザーの命令（`op114`）があっても実行されない。
    // 魔理沙のレーザーは、ボスかExが生んだ子の敵が撃つ。
    // 映姫のレーザーはボスがsub 3で自分で撃つ。sub 3には`op114`が`0x0C94`〜`0x0FEC`に9個あり、子の敵を生む`op93`はない。
    /// <summary>魔理沙のExが生んだ子の敵のsub。</summary>
    public const int SubExChild = 8;
    /// <summary>魔理沙のボスアタック（攻撃sub 5・6）が生んだ子の敵のsub。</summary>
    public const int SubBossChild = 9;
    /// <summary>映姫のボスの攻撃sub（審判「ラストジャッジメント」）。</summary>
    public const int SubBossDirect = 3;

    // キャラの番号。`project_material_documents/boss_attack_table.json`の`character_id`と同じ
    public const int CharMarisa = 1;
    public const int CharEiki = 13;

    // レーザーを撃つキャラとsubの組
    private static readonly Dictionary<(int Char, int Sub), LaserOriginKind> KindTable = new()
    {
        [(CharMarisa, SubBossChild)] = LaserOriginKind.BossChild,
        [(CharMarisa, SubExChild)] = LaserOriginKind.ExChild,
        [(CharEiki, SubBossDirect)] = LaserOriginKind.BossDirect,
    };

    /// <summary>レーザーを撃ったものの種類。表にない組なら<see cref="LaserOriginKind.Unknown"/>。</summary>
    /// <param name="foeCharId">レーザーを送ってきた相手のキャラの番号。</param>
    /// <param name="sub">作った敵のsub。</param>
    public static LaserOriginKind Classify(int foeCharId, int? sub) =>
        sub is int s && KindTable.TryGetValue((foeCharId, s), out var k) ? k : LaserOriginKind.Unknown;

    /// <summary><c>state</c>から「作った敵のsub + 1」を取り出す。0 = 不明。</summary>
    public static uint SubPlusOne(uint state) =>
        (state >> AnalysisTables.CoordLaserOriginSubShift) & AnalysisTables.CoordLaserOriginSubMask;

    /// <summary><c>state</c>から「作った敵の枠 + 1」を取り出す。0 = 不明。</summary>
    public static uint EnemySlotPlusOne(uint state) =>
        (state >> AnalysisTables.CoordLaserOriginEnemyShift) & AnalysisTables.CoordLaserOriginEnemyMask;

    /// <summary>レーザー枠の<c>state</c>から作った敵のsubと枠を取り出す。ほかの種類の枠には使えない。</summary>
    /// <remarks>v9以前の被弾窓にはこの記録がないのでどちらも<c>null</c>になる。</remarks>
    public static LaserOriginParts Parts(uint state)
    {
        uint subP1 = SubPlusOne(state);
        uint enemyP1 = EnemySlotPlusOne(state);
        return new LaserOriginParts(
            subP1 == 0 ? null : (int)subP1 - 1,
            subP1 == AnalysisTables.CoordLaserOriginSubMask,
            enemyP1 == 0 ? null : (int)enemyP1 - 1);
    }

    /// <summary>レーザーを撃った子の敵が生まれたtickの、ボスの攻撃sub（<c>pN_boss_sub</c>）。分からなければ<c>null</c>。</summary>
    /// <remarks>
    /// 魔理沙のボスアタック（<see cref="LaserOriginKind.BossChild"/>）だけに使う。映姫は子の敵を作らないので必ず<c>null</c>になる。
    /// 今のtickの<c>boss_sub</c>を使うと、ボスが次の攻撃に移ったときに残っているレーザーの色と攻撃名が変わってしまう。
    /// レーザーが生まれたtickの値も使えない。子の敵が撃つまでの間にボスが次の動作に進み、sub 1・2になっていることがある。sub 1・2のレーザーは存在しない（利用者の観察による。ゲームのデータでは未確認）。
    /// 1. レーザーが生まれたtickを求める。撃った子の敵はこのtickにはまだ生きている（推定）
    /// 2. そのtickに子の敵の枠が使われていた区間を求める
    /// 3. 区間の先頭（子の敵が生まれたtick）の<c>boss_sub</c>を読む
    /// 区間が被弾窓の先頭から始まっていれば本当に生まれたtickが分からないので<c>null</c>にする。
    /// 読んだ値が5・6でなくてもそのまま返す。レーザーを撃つ攻撃subはキャラごとに違い、自動では判定できないため。
    /// </remarks>
    public static int? AttackSubAtChildBirth(Window w, int side, int laserSlot, LaserOriginParts origin, int i)
    {
        if (origin.EnemySlot is not int localSlot) return null;
        var enemySlot = BulletOrigin.GlobalEnemySlot(side, localSlot, w.Meta.SlotCount);
        if (enemySlot is null) return null;
        // レーザーが生まれたtick
        var laserSeg = SlotSegments.At(w, laserSlot, i);
        int laserBirth = laserSeg?.Start ?? i;
        var childSeg = SlotSegments.At(w, enemySlot.Value, laserBirth);
        if (childSeg is not { } seg || seg.Start == 0) return null;
        if (w.MainAt(side == 1 ? TickWords.Record.P1BossSub : TickWords.Record.P2BossSub, seg.Start)
            is not double av) return null;
        return (int)av;
    }

    /// <summary>レーザーの攻撃sub。色の明るさと攻撃名を決めるのに使う。</summary>
    /// <remarks>
    /// 魔理沙のボスアタック: 子の敵が生まれたtickのボスの攻撃sub（<see cref="AttackSubAtChildBirth"/>）
    /// 映姫: 作った敵がボス自身なのでそのsubがそのまま攻撃sub
    /// それ以外: 攻撃名を出さないので<c>null</c>
    /// </remarks>
    public static int? AttackSub(Window w, int side, int laserSlot, int foeCharId, LaserOriginParts origin, int i) =>
        Classify(foeCharId, origin.Sub) switch
        {
            LaserOriginKind.BossChild => AttackSubAtChildBirth(w, side, laserSlot, origin, i),
            LaserOriginKind.BossDirect => origin.Sub,
            _ => null,
        };

    // 検査用。レーザー枠の`state`の値を作る

    private static uint Compose(uint alive, uint subPlus1, uint enemyPlus1) =>
        alive | (subPlus1 << AnalysisTables.CoordLaserOriginSubShift)
              | (enemyPlus1 << AnalysisTables.CoordLaserOriginEnemyShift);
}

/// <summary>レーザーを作った敵のsubと枠。</summary>
/// <param name="Sub">作った敵のsub。<c>null</c> = 不明（v9以前の被弾窓か、記録を始める前からあったレーザー）。</param>
/// <param name="SubFolded">subが30以上かどうか。30以上は1つの値にまとめて記録するので正確な番号は分からない。</param>
/// <param name="EnemySlot">作った敵の枠。その側の敵の配列の中の番号なので<see cref="BulletOrigin.GlobalEnemySlot"/>で座標リングの通し番号に直して使う。<c>null</c> = 不明。</param>
public readonly record struct LaserOriginParts(int? Sub, bool SubFolded, int? EnemySlot);

/// <summary>レーザーを撃ったものの種類。</summary>
public enum LaserOriginKind
{
    /// <summary>作った敵を読めないか、表にない組。</summary>
    Unknown,
    /// <summary>魔理沙のボスアタック（攻撃sub 5・6）が生んだ子の敵（sub 9）。</summary>
    BossChild,
    /// <summary>魔理沙のExが生んだ子の敵（sub 8）。</summary>
    ExChild,
    /// <summary>映姫のボス自身（攻撃sub 3、審判）。</summary>
    BossDirect,
}
