namespace TH09.Rules;

/// <summary>1tickぶんのゲームの状態。記録の処理が使う値だけを持つ。</summary>
/// <remarks>
/// 共有メモリかLayer 0のレコードから作る。<c>StateMachine</c>が前後のtickを比べてラウンドやイベントを記録する。
/// ゲームの符号なし32bitの値は<c>long</c>で持つ。<c>int</c>では2^31以上が負になるため。
/// コンボゲージとCPUの内部状態は負の値が入るので<c>int</c>にしている。
/// </remarks>
public sealed class Snapshot
{
    // ---- 呼び出し側が決める値（レコードには入っていない） -------------------
    /// <summary>実際の時刻（ISO 8601）。</summary>
    public required string WallTime { get; init; }

    /// <summary>経過時間（秒）。共有メモリから読むときは単調時計の値。Layer 0からの再生ではtick数 / 60。</summary>
    public required double Monotonic { get; init; }

    // ---- 対戦の枠組み -------------------------------------------------------
    /// <summary>0 = Story / 1 = Extra / 2 = Match。</summary>
    public required long Mode { get; init; }
    public required long Difficulty { get; init; }
    /// <summary>面（0始まり）。Matchは常に9。</summary>
    public required long StageIndex { get; init; }
    /// <summary>背景の番号（<c>RecordLabels.Fields</c>）。</summary>
    public required long FieldId { get; init; }
    /// <summary>対戦BGMの番号。0〜13以外はまだ決まっていない。</summary>
    public required long BattleBgmId { get; init; }
    public required long P1Character { get; init; }
    public required long P2Character { get; init; }
    /// <summary>1Pの操作（0 = 人 / 1 = CPU）。</summary>
    public required long P1Control { get; init; }
    public required long P2Control { get; init; }
    public required long P1CpuLevel { get; init; }
    public required long P2CpuLevel { get; init; }

    // ---- ラウンドの進行 -----------------------------------------------------
    /// <summary>ラウンドが始まってからのフレーム数。</summary>
    public required long RoundFrames { get; init; }
    /// <summary>終わったラウンドの数。Story / Extraで次の面に進むと0に戻る。</summary>
    public required long CompletedRounds { get; init; }
    /// <summary>勝つのに必要なラウンド数（Matchは2。Story / Extraは1）。</summary>
    public required long RoundsRequired { get; init; }
    public required long P1Wins { get; init; }
    public required long P2Wins { get; init; }
    /// <summary>0 = ラウンド中 / 1 = 次のラウンドへの切り替わり中 / 2 = 面か対戦の決着がついた結果画面。</summary>
    public required long ResultState { get; init; }
    /// <summary>決着の勝者（0 = 1P / 1 = 2P）。<see cref="ResultState"/>が2になったtickで読む。それ以外の値なら不明。</summary>
    public required long ResultWinner { get; init; }
    /// <summary>このラウンドでポーズを使ったか。0 = 使っていない。</summary>
    public required long PauseUsed { get; init; }

    // ---- 得点・体力・ゲージ -------------------------------------------------
    /// <summary>1Pのライフ（0〜10）。減ったtickが被弾。残機（<see cref="P1Lives"/>）とは別の値。</summary>
    public required long P1LifeRaw { get; init; }
    public required long P2LifeRaw { get; init; }
    /// <summary>1Pのカードアタックのゲージ（0〜400）。</summary>
    public required double P1Gauge { get; init; }
    public required double P2Gauge { get; init; }
    /// <summary>1Pの残機。ゲームがfloatで持っている。</summary>
    public required double P1Lives { get; init; }
    public required double P2Lives { get; init; }
    /// <summary>1Pのスコア。ゲームのメモリの値を10倍して画面に出るスコアと同じにした値。</summary>
    public required long P1Score { get; init; }
    public required long P2Score { get; init; }
    public required long P1MaxCombo { get; init; }
    public required long P2MaxCombo { get; init; }
    /// <summary>1Pのスペルポイント。被弾するかコンボゲージが切れると0に戻る。</summary>
    public required long P1SpellPoints { get; init; }
    public required long P2SpellPoints { get; init; }
    /// <summary>1Pのコンボゲージ。<c>-999999</c>は0とみなす（<see cref="MonitorRules.NormalizeComboGauge"/>）。</summary>
    public required int P1ComboGaugeCur { get; init; }
    public required int P2ComboGaugeCur { get; init; }

    // ---- 攻撃の回数（送った回数の累計。ラウンドが変わっても0に戻らない） ----
    /// <summary>1Pのカードアタックの回数。</summary>
    public required long P1SpellAttacks { get; init; }
    public required long P2SpellAttacks { get; init; }
    /// <summary>1Pのボスアタックの回数。</summary>
    public required long P1BossAttacks { get; init; }
    public required long P2BossAttacks { get; init; }
    /// <summary>1Pのボスリバーサルの回数。</summary>
    public required long P1BossReversals { get; init; }
    public required long P2BossReversals { get; init; }

    // ---- クリアボーナス -----------------------------------------------------
    public required long ClearLifeBonus { get; init; }
    public required long ClearMaxComboBonus { get; init; }
    public required long ClearSpellBonus { get; init; }
    public required long ClearBossBonus { get; init; }
    public required long ClearReversalBonus { get; init; }
    public required long ClearLivesBonus { get; init; }
    public required long ClearTotal { get; init; }

    // ---- CPUの内部状態（被弾の記録には相手のCPUの1tick前の値を入れる）--------
    /// <summary>1PのCPUの避け方（0 = 詰みクイック / 1 = 詰み被弾 / 3 = 棒立ち）。</summary>
    public required int P1CpuDodgeMode { get; init; }
    public required int P2CpuDodgeMode { get; init; }
    /// <summary>1PのCPUの詰みクイック無効化タイマー（60fps）。</summary>
    /// <remarks>ゲームのタイマーは現在の値（<c>current</c>）と1つ前の値（<c>previous</c>）を持つ。これは<c>current</c>の方。<see cref="P1CpuStandstillTimerCur"/>も同じ。</remarks>
    public required int P1CpuQuickDisableTimerCur { get; init; }
    public required int P2CpuQuickDisableTimerCur { get; init; }
    /// <summary>1PのCPUの棒立ち解除タイマー（60fps）。</summary>
    public required int P1CpuStandstillTimerCur { get; init; }
    public required int P2CpuStandstillTimerCur { get; init; }

    /// <summary>記録の種類（<c>Live Play</c> / <c>Replay Playback</c> / <c>Network Play (Adonis)</c>）。</summary>
    public required string ExecutionType { get; init; }

    // ---- サイド（1か2）を指定して読む --------------------------------------

    public long LifeRaw(int side) => side == 1 ? P1LifeRaw : P2LifeRaw;

    public long SpellPoints(int side) => side == 1 ? P1SpellPoints : P2SpellPoints;

    public int ComboGaugeCur(int side) => side == 1 ? P1ComboGaugeCur : P2ComboGaugeCur;

    public double Gauge(int side) => side == 1 ? P1Gauge : P2Gauge;

    /// <summary>カードアタックとボスアタックの回数の合計。被弾の後に増えたかで喰らいC2を判定する。</summary>
    public long AttackTotal(int side) =>
        side == 1 ? P1SpellAttacks + P1BossAttacks : P2SpellAttacks + P2BossAttacks;

    public int CpuDodgeMode(int side) => side == 1 ? P1CpuDodgeMode : P2CpuDodgeMode;

    public int CpuQuickDisableTimerCur(int side) => side == 1 ? P1CpuQuickDisableTimerCur : P2CpuQuickDisableTimerCur;

    public int CpuStandstillTimerCur(int side) => side == 1 ? P1CpuStandstillTimerCur : P2CpuStandstillTimerCur;
}
