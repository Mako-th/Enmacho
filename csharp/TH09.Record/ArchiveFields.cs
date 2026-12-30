using TH09.Layer0;
using TH09.TickBus;

using W = TH09.Generated.TickWords.Record;

namespace TH09.Record;

/// <summary>Layer 0の<c>session_ticks</c>へ書く列。共有メモリのレコード（<see cref="TickBusLayout.RecordFields"/>）の語を、書く語（<see cref="Names"/>）と書かない語（<see cref="Dropped"/>）に分ける。</summary>
/// <remarks>
/// 列は意味のまとまりの順に並べ、1Pと2Pがある語は隣同士にする。読む側はLayer 0に保存した列の名前で探すので、並びを変えても直さなくてよい。
/// DLLに語を足したら<see cref="Names"/>か<see cref="Dropped"/>の片方に入れる。どちらにもない語か両方にある語があると自己検査が失敗する。
/// </remarks>
public static class ArchiveFields
{
    /// <summary>書く列の数。検査が<see cref="Names"/>の数と比べる。</summary>
    public const int Count = 200;

    /// <summary>書く列の名前。この順に並ぶ。</summary>
    public static readonly IReadOnlyList<string> Names =
    [
        // 対戦の設定
        W.Mode,
        W.Difficulty,
        W.StageIndex,
        W.FieldId,
        W.BattleBgmId,
        W.RoundsRequired,
        W.P1Character, W.P2Character,
        W.P1Control, W.P2Control,
        W.P1CpuLevel, W.P2CpuLevel,
        W.ReplayFlag,
        // 進行と勝敗
        W.RoundFrames,
        W.CompletedRounds,
        W.P1Wins, W.P2Wins,
        W.ResultState,
        W.ResultWinner,
        W.PauseUsed,
        W.GlobalState,
        W.P1GameFlags, W.P2GameFlags,
        // ライフとスコア
        W.P1LifeRaw, W.P2LifeRaw,
        W.P1Lives, W.P2Lives,
        W.P1ScoreMirror, W.P2ScoreMirror,
        W.HitDamageBase,
        // クリアボーナス
        W.ClearLifeBonus,
        W.ClearMaxComboBonus,
        W.ClearSpellBonus,
        W.ClearBossBonus,
        W.ClearReversalBonus,
        W.ClearLivesBonus,
        W.ClearTotal,
        // コンボとスペルポイント
        W.P1CurrentCombo, W.P2CurrentCombo,
        W.P1MaxCombo, W.P2MaxCombo,
        W.P1ComboGaugeCur, W.P2ComboGaugeCur,
        W.P1ZeroHitTimer, W.P2ZeroHitTimer,
        W.P1SpellPoints, W.P2SpellPoints,
        // ゲージと攻撃
        W.P1Gauge, W.P2Gauge,
        W.P1Charge, W.P2Charge,
        W.P1SpellAttacks, W.P2SpellAttacks,
        W.P1BossAttacks, W.P2BossAttacks,
        W.P1BossReversals, W.P2BossReversals,
        W.P1CardAttackLevel, W.P2CardAttackLevel,
        W.P1BossCardAttackLevel, W.P2BossCardAttackLevel,
        // 自機
        W.P1PosX, W.P2PosX,
        W.P1PosY, W.P2PosY,
        W.P1MoveDirAngle, W.P2MoveDirAngle,
        W.P1InputReplay, W.P2InputReplay,
        W.P1PlayerState, W.P2PlayerState,
        W.P1InvincibleTimer, W.P2InvincibleTimer,
        W.P1SpeedMult, W.P2SpeedMult,
        // サイドにいる敵とボス
        W.P1EnemyTotal, W.P2EnemyTotal,
        W.P1EnemyFairy, W.P2EnemyFairy,
        W.P1EnemyCharge, W.P2EnemyCharge,
        W.P1EnemyBoss, W.P2EnemyBoss,
        W.P1EnemyClassCounts, W.P2EnemyClassCounts,
        W.P1EnemySubMask, W.P2EnemySubMask,
        W.P1BossType, W.P2BossType,
        W.P1BossSub, W.P2BossSub,
        W.P1BossDepth, W.P2BossDepth,
        W.P1BossHp, W.P2BossHp,
        W.LilyCounter,
        // 弾とEx
        W.P1BulletFairy, W.P2BulletFairy,
        W.P1BulletRival, W.P2BulletRival,
        W.P1BulletMgr, W.P2BulletMgr,
        W.P1ExActive, W.P2ExActive,
        W.P1ExTriggered, W.P2ExTriggered,
        W.P1HitListCount, W.P2HitListCount,
        // 相手へ送るポイント
        W.P1WhiteBulletPoints, W.P2WhiteBulletPoints,
        W.P1GhostPoints, W.P2GhostPoints,
        W.P1ExPoints, W.P2ExPoints,
        // 落ちているアイテム
        W.P1Item0Kind, W.P2Item0Kind,
        W.P1Item0X, W.P2Item0X,
        W.P1Item0Y, W.P2Item0Y,
        W.P1Item0Valid, W.P2Item0Valid,
        W.P1Item1Kind, W.P2Item1Kind,
        W.P1Item1X, W.P2Item1X,
        W.P1Item1Y, W.P2Item1Y,
        W.P1Item1Valid, W.P2Item1Valid,
        W.P1Item2Kind, W.P2Item2Kind,
        W.P1Item2X, W.P2Item2X,
        W.P1Item2Y, W.P2Item2Y,
        W.P1Item2Valid, W.P2Item2Valid,
        W.P1Item3Kind, W.P2Item3Kind,
        W.P1Item3X, W.P2Item3X,
        W.P1Item3Y, W.P2Item3Y,
        W.P1Item3Valid, W.P2Item3Valid,
        // 被弾したときに当たった物
        W.P1HitKind, W.P2HitKind,
        W.P1HitX, W.P2HitX,
        W.P1HitY, W.P2HitY,
        W.P1HitObj, W.P2HitObj,
        W.P1HitObjPtr, W.P2HitObjPtr,
        W.P1HitLaserX, W.P2HitLaserX,
        W.P1HitLaserY, W.P2HitLaserY,
        W.P1HitLaserAngle, W.P2HitLaserAngle,
        W.P1HitElemRadius, W.P2HitElemRadius,
        // CPUの動き
        W.P1CpuDodgeMode, W.P2CpuDodgeMode,
        W.P1CpuQuickTimerCur, W.P2CpuQuickTimerCur,
        W.P1CpuStandTimerCur, W.P2CpuStandTimerCur,
        W.P1CpuChargeInstruction, W.P2CpuChargeInstruction,
        W.P1CpuDirHist0, W.P2CpuDirHist0,
        W.P1CpuDodgeDirHist0, W.P2CpuDodgeDirHist0,
        W.P1CpuTargetX, W.P2CpuTargetX,
        W.P1CpuTargetY, W.P2CpuTargetY,
        W.P1EnemyPrioX, W.P2EnemyPrioX,
        W.P1EnemyPrioY, W.P2EnemyPrioY,
        W.P1EnemyPrioFlags, W.P2EnemyPrioFlags,
        W.P1EnemyFirstX, W.P2EnemyFirstX,
        W.P1EnemyFirstY, W.P2EnemyFirstY,
        W.P1EnemyFirstFlags, W.P2EnemyFirstFlags,
        // 内部ランクと乱数
        W.InternalRank,
        W.RankInterval,
        W.RankMax,
        W.RngState,
        // 記録の管理
        W.SeqBegin,
        W.SeqEnd,
        W.Flags,
        W.CoordRingState,
    ];

    /// <summary>書かない語の名前。</summary>
    /// <remarks>1つ前の値のように書く語から分かるもの、書く語と同じ値のもの、画面も集計も読まない調査用の値を入れる。</remarks>
    public static readonly IReadOnlySet<string> Dropped = new HashSet<string>(
    [
        W.OsInterruptTimeLo, W.OsTickCountLo,
        W.InputMask,
        W.P1BossPosX, W.P2BossPosX,
        W.P1BossPosY, W.P2BossPosY,
        W.P1ScoreRaw, W.P2ScoreRaw,
        W.P1SpellPointsMirror, W.P2SpellPointsMirror,
        W.P1CpuPrevDir, W.P2CpuPrevDir,
        W.P1CpuDirLock, W.P2CpuDirLock,
        W.P1SlowMultX, W.P2SlowMultX,
        W.P1SlowMultY, W.P2SlowMultY,
        W.P1CpuQuickTimer, W.P2CpuQuickTimer,
        W.P1CpuStandTimer, W.P2CpuStandTimer,
        W.P1ComboGaugeRaw, W.P2ComboGaugeRaw,
        W.P1CpuDirHist1, W.P1CpuDirHist2, W.P1CpuDirHist3, W.P1CpuDirHist4, W.P1CpuDirHist5, W.P1CpuDirHist6, W.P1CpuDirHist7,
        W.P2CpuDirHist1, W.P2CpuDirHist2, W.P2CpuDirHist3, W.P2CpuDirHist4, W.P2CpuDirHist5, W.P2CpuDirHist6, W.P2CpuDirHist7,
        W.P1CpuDodgeDirHist1, W.P1CpuDodgeDirHist2, W.P1CpuDodgeDirHist3, W.P1CpuDodgeDirHist4, W.P1CpuDodgeDirHist5, W.P1CpuDodgeDirHist6, W.P1CpuDodgeDirHist7,
        W.P2CpuDodgeDirHist1, W.P2CpuDodgeDirHist2, W.P2CpuDodgeDirHist3, W.P2CpuDodgeDirHist4, W.P2CpuDodgeDirHist5, W.P2CpuDodgeDirHist6, W.P2CpuDodgeDirHist7,
    ], StringComparer.Ordinal);

    /// <summary><see cref="Layer0Writer"/>に渡す列。<see cref="Names"/>の順に並べ、共有メモリのレコードの何語目にあるかを付ける。</summary>
    public static readonly IReadOnlyList<Layer0Writer.FieldSlot> Slots = BuildSlots();

    private static Layer0Writer.FieldSlot[] BuildSlots()
    {
        var offsets = TickBusLayout.RecordFields.ToDictionary(f => f.Name, f => f.Offset, StringComparer.Ordinal);
        return [.. Names.Select(n => new Layer0Writer.FieldSlot(n, offsets[n] >> 2))];
    }
}
