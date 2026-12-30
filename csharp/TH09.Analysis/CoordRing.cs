namespace TH09.Analysis;

/// <summary>座標リング（弾・敵・レーザー・Ex・自機ショットの座標と状態をtickごとに書いた記録）の列の名前と値の意味。</summary>
/// <remarks>
/// 枠はゲームの配列の要素1つに当たる。枠番号は全種類の通し番号で、1Pの弾・1Pの敵・2Pの弾・2Pの敵・レーザー・Ex・自機ショットの順に並ぶ。
/// 枠が使用中かは<see cref="SlotIsAlive"/>で調べる。使用中の妖精でも<c>kind</c>は0になりうるので<c>kind</c>では判定できない。
/// </remarks>
public static class CoordRing
{
    public const string SuffixX = "_x";
    public const string SuffixY = "_y";
    public const string SuffixKind = "_kind";
    public const string SuffixState = "_state";

    /// <summary>レーザー枠だけにある列の接尾辞。並びは座標リングのレコードと同じ。</summary>
    /// <remarks>
    /// 列の<c>_x</c>と<c>_y</c>はレーザーの始点。レーザーはこの点を中心に回る。
    /// <c>_angle</c>（<c>zLaser+0x554</c>）: 角度（ラジアン）
    /// <c>_tail</c>（<c>+0x558</c>）と<c>_head</c>（<c>+0x55C</c>）: 始点から測った尾と頭の位置
    /// <c>_width</c>（<c>+0x564</c>）: 幅
    /// <c>_timer</c>（<c>+0x590</c>）: 経過フレーム
    /// <c>_gate0</c>（<c>+0x574</c>）と<c>_gate2</c>（<c>+0x580</c>）: 当たるかを決めるしきい値（<see cref="LaserIsLethal"/>）
    /// <c>_phase</c>（<c>+0x598</c>）: 下位8ビットがフェーズ（0〜2）。上位8ビットは用途不明
    /// </remarks>
    public static readonly string[] LaserSuffixes =
        ["_angle", "_tail", "_head", "_width", "_timer", "_gate0", "_gate2", "_phase"];

    private static readonly string[] Bases = Packed.Lines(AnalysisTables.SlotBasesPacked);

    /// <summary>すべての種類を合わせた枠の数。</summary>
    public static int SlotCount => Bases.Length;

    /// <summary>枠の名前（<c>p1_b0</c>など）。列の名前はこの後ろに接尾辞を付けたもの。</summary>
    public static string BaseName(int slot) => Bases[slot];

    public static string ColX(int slot) => Bases[slot] + SuffixX;
    public static string ColY(int slot) => Bases[slot] + SuffixY;
    public static string ColKind(int slot) => Bases[slot] + SuffixKind;
    public static string ColState(int slot) => Bases[slot] + SuffixState;

    /// <summary>レーザー枠だけにある列の名前。<paramref name="which"/>は<see cref="LaserSuffixes"/>の添字。</summary>
    /// <remarks>レーザー以外の枠は例外にする。存在しない列の名前を返すと枠を取り違えたことに気づけないため。</remarks>
    public static string LaserCol(int slot, int which)
    {
        if (!IsLaserSlot(slot)) throw new ArgumentException($"slot {slot}はレーザー枠ではありません");
        return Bases[slot] + LaserSuffixes[which];
    }

    public static bool IsBulletSlot(int slot) =>
        (slot >= AnalysisTables.CoordBaseP1Bullet && slot < AnalysisTables.CoordBaseP1Bullet + AnalysisTables.CoordBulletSlots)
        || (slot >= AnalysisTables.CoordBaseP2Bullet && slot < AnalysisTables.CoordBaseP2Bullet + AnalysisTables.CoordBulletSlots);

    public static bool IsEnemySlot(int slot) =>
        (slot >= AnalysisTables.CoordBaseP1Enemy && slot < AnalysisTables.CoordBaseP1Enemy + AnalysisTables.CoordEnemySlots)
        || (slot >= AnalysisTables.CoordBaseP2Enemy && slot < AnalysisTables.CoordBaseP2Enemy + AnalysisTables.CoordEnemySlots);

    public static bool IsLaserSlot(int slot) =>
        slot >= AnalysisTables.CoordBaseP1Laser && slot < AnalysisTables.CoordBaseP1Laser + AnalysisTables.CoordLaserTotal;

    public static bool IsExSlot(int slot) =>
        slot >= AnalysisTables.CoordBaseEx && slot < AnalysisTables.CoordBaseEx + AnalysisTables.CoordExSlots;

    public static bool IsShotSlot(int slot) =>
        slot >= AnalysisTables.CoordBaseP1Shot && slot < AnalysisTables.CoordBaseP1Shot + AnalysisTables.CoordShotTotal;

    /// <summary>枠の数が<paramref name="slotCount"/>の被弾窓にEx枠があるか。</summary>
    /// <remarks>
    /// Ex枠は座標リングv4で加わり、v7でその後ろに自機ショットの枠が加わった。最新の枠の数と比べるとEx枠のあるv4〜v6の被弾窓（枠の数は1682）まで「ない」と判定してしまうのでEx枠の先頭の番号と比べる。
    /// Ex枠の値がすべて0かでは判定できない。Ex枠があってもExが1つも出なかった被弾窓があるため。
    /// </remarks>
    public static bool SlotCountHasEx(int slotCount) => slotCount > AnalysisTables.CoordBaseEx;

    /// <summary>枠が使用中か。</summary>
    /// <remarks>
    /// <paramref name="state"/>の意味は種類ごとに違う。
    /// 弾（<c>zBullet+0xDBE</c>）: 0 = 空き、1〜5 = 使用中（5は消滅演出）、6 = 配列の終端の目印。bit3以上には弾の出どころ（<see cref="BulletOrigin"/>）が入っているので下位3ビットだけを比べる
    /// 敵（<c>zEnemy+0x337C</c>）: bit0が1なら使用中
    /// レーザー（<c>zLaser+0x584</c>）とEx: 0以外なら使用中
    /// 自機ショット: 0 = 空き、1 = 生存、2 = 命中後の消滅演出
    /// 使用中でも当たるとは限らない。レーザーが当たるかは<see cref="LaserIsLethal"/>、消滅演出中かは<see cref="SlotIsVanishing"/>で調べる。
    /// </remarks>
    public static bool SlotIsAlive(int slot, uint state)
    {
        if (IsBulletSlot(slot))
        {
            var masked = state & AnalysisTables.CoordStateAliveMask;
            return masked != AnalysisTables.CoordBulletStateFree
                && masked != AnalysisTables.CoordBulletStateTerm;
        }
        if (IsLaserSlot(slot)) return state != AnalysisTables.CoordLaserStateFree;
        if (IsExSlot(slot)) return state != AnalysisTables.CoordExStateFree;
        // 「== 1」にすると命中後（2）の枠が空き扱いになり、ショットが何に当たったかを調べられなくなる
        if (IsShotSlot(slot)) return state != AnalysisTables.CoordShotStateFree;
        return (state & 1) != 0;
    }

    /// <summary>消滅演出中の枠か。枠は使用中だがもう当たらない。</summary>
    /// <remarks>
    /// 弾消しリングや連鎖爆発で消された弾がこの状態になる。そのまま描くとリングが通り過ぎた後も弾が残って見える。
    /// 弾と自機ショット以外は常に<c>false</c>。敵とレーザーに同じ段階があるかは未確認。
    /// </remarks>
    public static bool SlotIsVanishing(int slot, uint state)
    {
        if (IsShotSlot(slot)) return state == AnalysisTables.CoordShotStateVanish;
        if (IsBulletSlot(slot))
            return (state & AnalysisTables.CoordStateAliveMask) == AnalysisTables.CoordBulletStateVanish;
        return false;
    }

    /// <summary><c>_phase</c>列の値からフェーズ（0〜2）を取り出す。</summary>
    public static uint LaserPhase(uint phaseWord) => phaseWord & AnalysisTables.CoordLaserPhaseMask;

    /// <summary>レーザーがそのtickに当たり判定へ登録されていたか。</summary>
    /// <remarks>
    /// ゲームと同じ条件で判定する。値は符号付きで比べる。
    /// フェーズ0: <paramref name="timer"/>が<paramref name="gate0"/>以上なら当たる
    /// フェーズ1: 常に当たる
    /// フェーズ2: <paramref name="timer"/>が<paramref name="gate2"/>より小さい間は当たる
    /// 空いた枠は全部の列が0なのでフェーズ0の条件を満たして<c>true</c>になる。先に<see cref="SlotIsAlive"/>で使用中かを調べる。
    /// </remarks>
    public static bool LaserIsLethal(uint phaseWord, uint timer, uint gate0, uint gate2)
    {
        var phase = LaserPhase(phaseWord);
        if (phase == AnalysisTables.CoordLaserPhase1) return true;
        if (phase == AnalysisTables.CoordLaserPhase0) return S32(timer) >= S32(gate0);
        if (phase == AnalysisTables.CoordLaserPhase2) return S32(timer) < S32(gate2);
        return false;
    }

    private static int S32(uint v) => unchecked((int)v);

    /// <summary>敵の<c>kind</c>（<c>zEnemy+0x3380</c>）から分類を決める。</summary>
    /// <remarks>
    /// 次の順に調べて最初に当てはまった分類を返す。
    /// 1. リリーホワイト: bit13が1
    /// 2. 幽霊: bit6〜8のどれかが1
    /// 3. ボスとC2/C3: bit10〜11が3ならボス、1か2ならC2/C3
    /// 4. 妖精: bit6〜8・bit10〜11・bit14がすべて0
    /// 5. その他: bit14だけが残ったもの（当たり判定を持たない発射台）
    /// リリーホワイトは妖精の条件も満たすので先に調べる。空いた枠の<c>kind</c>は0なので妖精になる。使用中かは呼び出し側が先に<see cref="SlotIsAlive"/>で調べる。
    /// </remarks>
    public static string EnemyClass(uint kind)
    {
        if ((kind & AnalysisTables.CoordEnemyLilyBit) != 0) return AnalysisTables.EnemyClassLily;
        if ((kind & AnalysisTables.CoordEnemyGhostMask) != 0) return AnalysisTables.EnemyClassGhost;
        if ((kind & AnalysisTables.CoordEnemyBossMask) != 0)
            return (kind & AnalysisTables.CoordEnemyBossMask) == AnalysisTables.CoordEnemyBossMask
                ? AnalysisTables.EnemyClassBoss : AnalysisTables.EnemyClassC2C3;
        if ((kind & AnalysisTables.CoordEnemyFairyZeroMask) == 0) return AnalysisTables.EnemyClassFairy;
        return AnalysisTables.EnemyClassOther;
    }

    // 幽霊が活性化したことを示すビット（zEnemy+0x3380のbit12 = 0x1000）。
    // Shiftを押している自機のキャラごとの範囲に幽霊が入ると0x004084E0が立てる。
    // このビットだけを0に戻す命令はゲームのどこにもないので「いま活性化しているか」ではなく「一度でも活性化したか」になる。
    // bit16以上に別の値を入れて記録したバージョンの被弾窓でも同じ位置で読める
    private const uint EnemyGhostActiveBit = 0x1000u;

    /// <summary>一度でも活性化した幽霊か（<c>zEnemy+0x3380</c>のbit12）。</summary>
    /// <remarks>
    /// 幽霊かどうかは調べない。幽霊以外の敵で立たないことは実測で確かめている。
    /// ビットは枠が次の敵に使われるときに<c>0x0040F220</c>のテンプレートのコピーで0に戻る。使用中の枠かは呼び出し側が先に<see cref="SlotIsAlive"/>で調べる。
    /// </remarks>
    public static bool EnemyGhostActivated(uint kind) => (kind & EnemyGhostActiveBit) != 0;

    /// <summary>列に保存されているビット列をfloatとして読む。</summary>
    public static double UnpackF32(uint bits) => BitConverter.UInt32BitsToSingle(bits);
}
