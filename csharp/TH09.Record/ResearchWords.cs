using TH09.Generated;

namespace TH09.Record;

/// <summary>Layer 0の主リング（<c>session_ticks</c>）に常に0で書く調査用の30語。設定の<c>record_research_words</c>がオフのときに使う。</summary>
/// <remarks>
/// 配布版の画面とLayer 1が読まない語を選んである。配布版では容量を減らすために記録しない。
/// 列は消さずに値を0にする。全部が0の列は1語で書けるので容量が減る。列の一覧と<c>record_version</c>が変わらないので読む側を直さなくてよい。
/// 次の語は似た名前でも画面かLayer 1が読むので入れない:
/// <c>pN_cpu_dodge_mode</c>・<c>*_cur</c>・<c>pN_zero_hit_timer</c>・<c>pN_cpu_charge_instruction</c>・<c>pN_item0..3_*</c>・<c>pN_score_mirror</c>・<c>pN_spell_points</c>
/// Layer 0に書かない語（<see cref="ArchiveFields.Dropped"/>）はここに入れない。
/// 名前は<c>TickWords</c>（<c>tickbus.h</c>から作成）の定数で書く。綴りの間違いをコンパイルエラーにするため。
/// </remarks>
public static class ResearchWords
{
    /// <summary>語の数。検査が<see cref="Names"/>の数と比べる。</summary>
    public const int Count = 30;

    /// <summary>0で書く語の名前。</summary>
    public static readonly IReadOnlySet<string> Names = new HashSet<string>(
    [
        // CPUがtickごとに選んだ方向コードのいちばん新しい1つ
        TickWords.Record.P1CpuDirHist0, TickWords.Record.P2CpuDirHist0,
        // 弾避けで選んだ方向コードのいちばん新しい1つ
        TickWords.Record.P1CpuDodgeDirHist0, TickWords.Record.P2CpuDodgeDirHist0,
        // CPUが向かう目標の座標
        TickWords.Record.P1CpuTargetX, TickWords.Record.P1CpuTargetY,
        TickWords.Record.P2CpuTargetX, TickWords.Record.P2CpuTargetY,
        // CPUが狙う敵2体（優先目標と最初に見つけた敵）の座標と種別フラグ
        TickWords.Record.P1EnemyPrioX, TickWords.Record.P1EnemyPrioY, TickWords.Record.P1EnemyPrioFlags,
        TickWords.Record.P2EnemyPrioX, TickWords.Record.P2EnemyPrioY, TickWords.Record.P2EnemyPrioFlags,
        TickWords.Record.P1EnemyFirstX, TickWords.Record.P1EnemyFirstY, TickWords.Record.P1EnemyFirstFlags,
        TickWords.Record.P2EnemyFirstX, TickWords.Record.P2EnemyFirstY, TickWords.Record.P2EnemyFirstFlags,
        // 乱数の状態
        TickWords.Record.RngState,
        // 相手へ送る白弾・幽霊・Exのために溜めたポイント
        TickWords.Record.P1WhiteBulletPoints, TickWords.Record.P2WhiteBulletPoints,
        TickWords.Record.P1GhostPoints, TickWords.Record.P2GhostPoints,
        TickWords.Record.P1ExPoints, TickWords.Record.P2ExPoints,
        // サイドにいる敵の種類（sub）を1ビットずつ表したマスクと座標リングの状態
        TickWords.Record.P1EnemySubMask, TickWords.Record.P2EnemySubMask,
        TickWords.Record.CoordRingState,
    ], StringComparer.Ordinal);
}
