using System.Diagnostics;
using System.Globalization;
using TH09.Generated;
using TH09.TickBus;

namespace TH09.Record;

/// <summary><see cref="Snapshot"/>を作れないtickが続いているか、ゲームが終了した。</summary>
/// <remarks>今のマッチの記録はここで終わる。フックの故障（<see cref="TickHookLostException"/>）とは違い、走査や監視の失敗とはみなさない。</remarks>
public sealed class SnapshotUnavailableException(string message) : Exception(message);

/// <summary>tickフックが共有メモリにレコードを書かなくなった。</summary>
/// <remarks>捕捉ループは記録中の1本を失敗として終える。別の読み取り方には切り替えない（<see cref="LiveTickSource"/>）。</remarks>
public sealed class TickHookLostException(string message) : Exception(message);

/// <summary>動いているゲームのtickを共有メモリから読み、<see cref="Snapshot"/>にして返す。</summary>
/// <remarks>
/// ゲームの1tickが<see cref="Snapshot"/>1つになる。ゲームのスレッドで動くtickフックがレコードを書くので読むのが遅れてもリングに残っている分は後から読める。
/// <see cref="Read"/>を呼ぶ間隔は呼び出し元が決める。倍速の再生では16ミリ秒の間に数十tick進むので間隔は短くする。
/// 共有メモリは読み取り専用で開く。作るのは<c>TH09.BusHost</c>。ゲームの起動・終了・入力・メモリの読み取りは行わない。
/// tickフックが止まったら<see cref="TickHookLostException"/>を出す。<c>ReadProcessMemory</c>で定期的に読む方法（ポーリング）には切り替えない。Layer 0の<c>source_kind</c>も<c>tick</c>だけになる。
/// </remarks>
public sealed class LiveTickSource : IDisposable
{
    /// <summary>Layer 0の<c>session_ticks.source_kind</c>に入れる値。</summary>
    public const string Kind = "tick";

    /// <summary><see cref="Status"/>に出す名前。</summary>
    public const string Label = "tick同期フック";

    /// <summary>tickが来ないことをログに繰り返し出す間隔（秒）。</summary>
    public const double QuietNoticeSeconds = 10.0;

    /// <summary><see cref="Snapshot"/>を作ってよいレコードの<c>flags</c>。</summary>
    /// <remarks>ゲームのplayersとstatsの2つのポインタが両方有効なことを表す。statsが無効なレコードでは残機とスコアが0になり、残機が減ったと誤って記録される。</remarks>
    public const uint RequiredFlags = TickReplay.RequiredFlags;

    /// <summary>読み方の設定。</summary>
    /// <param name="RingRewind">読み始めるときに前へ戻るtick数。戻しすぎると前のリプレイのtickまで読み、その開始を新しいマッチと取り違える。</param>
    /// <param name="Margin">もうすぐ上書きされるとみなして避けるレコードの数。本番では既定値のまま使う。変えるのは検査で読み遅れを再現するときだけ。</param>
    /// <param name="InvalidTicks"><see cref="Snapshot"/>を作れないレコードが何tick続いたら<see cref="SnapshotUnavailableException"/>を出すか。</param>
    /// <param name="InvalidSeconds">同じく何秒続いたら出すか。<paramref name="InvalidTicks"/>と両方を満たしたときだけ例外を出す。倍速では30tickが12ミリ秒で過ぎるのでtick数だけで決めると続いているマッチを閉じてしまうため。</param>
    /// <param name="StallSeconds">レコードが何秒来なければゲームとフックの状態を調べるか。</param>
    /// <param name="ReplaceRewinds">ロールバック式のネット対戦（HiganRTool）で巻き戻してやり直したtickを、後から来た方で置き換えるか（<see cref="RewindReplacer"/>）。HiganRTool.dllが読み込まれたゲームを監視するときだけ<c>true</c>にする。</param>
    public sealed record Options(
        int RingRewind = 0,
        int Margin = RingReader.DefaultMargin,
        int InvalidTicks = 30,
        double InvalidSeconds = 0.5,
        double StallSeconds = 3.0,
        bool ReplaceRewinds = false);

    /// <summary>読んだレコードの行き先。</summary>
    /// <param name="Name">失敗したときにログに出す名前。</param>
    /// <param name="Feed">レコードを受け取る関数。<see cref="Snapshot"/>を作れないレコードも渡される。</param>
    private sealed record Sink(string Name, Action<IReadOnlyList<TickRecord>> Feed);

    private readonly TickBusReader _bus;
    private readonly Options _o;
    private readonly Action<string> _log;
    private readonly List<Sink> _sinks = [];
    private readonly RewindReplacer? _rewind;
    private bool _disposed;

    // 区切り（Readのcut）から後のレコード。行き先にも呼び出し元にもまだ渡していない
    private List<TickRecord>? _held;
    private uint? _cutAt;
    private readonly List<uint> _lastSeqs = [];
    private readonly List<uint> _lastGlobalStates = [];

    private double _lastRecordAt, _quietWarnedAt, _rateAt;
    private long _rateCount;
    private long _invalidRun;
    private double? _invalidSince;

    /// <summary>作っただけでは読み始めない。読み始める位置は<see cref="Start"/>で決める。</summary>
    public LiveTickSource(TickBusReader bus, Options? options = null, Action<string>? log = null)
    {
        _bus = bus;
        _o = options ?? new Options();
        _log = log ?? (static _ => { });
        Ring = new RingReader(bus, _o.Margin) { Log = m => _log("[tick] " + m) };
        _rewind = _o.ReplaceRewinds ? new RewindReplacer() : null;
        var now = MonotonicSeconds();
        _lastRecordAt = now;
        _quietWarnedAt = now;
        _rateAt = now;
    }

    /// <summary>リングからレコードを読む部品。欠落した数と壊れていた数もLayer 0に記録するので公開している。</summary>
    public RingReader Ring { get; }

    /// <summary>次に読むレコードの通し番号。読み始める前と閉じた後は<c>null</c>。</summary>
    /// <remarks>共有メモリを読まないので別のスレッドから呼んでもよい。</remarks>
    public uint? NextIndex => _disposed ? null : Ring.NextIndex;

    /// <summary><c>adonis2.dll</c>がゲームに読み込まれているか。呼び出し元が調べて入れる。</summary>
    /// <remarks>
    /// <c>execution_type</c>だけに影響する。<c>true</c>ならリプレイの再生中を除いて<c>Network Play (Adonis)</c>になる。分からないときは<c>false</c>のままにする。
    /// このクラスで調べないのはゲームのプロセスを探す処理を<c>TH09.Record</c>に入れないため。
    /// </remarks>
    public bool AdonisLoaded { get; set; }

    /// <summary>ゲームがまだ動いているかを返す関数。呼び出し元が入れる。<c>null</c> = 分からない。終了したとはみなさない。</summary>
    /// <remarks>レコードが来なくなったときに調べ、<c>false</c>なら<see cref="SnapshotUnavailableException"/>を出す。</remarks>
    public Func<bool>? GameAlive { get; set; }

    /// <summary>1秒あたりのtick数。<see cref="Status"/>に出す。</summary>
    public double Rate { get; private set; }

    /// <summary>行き先の名前。足した順に並ぶ。</summary>
    public IReadOnlyList<string> SinkNames => [.. _sinks.Select(s => s.Name)];

    /// <summary>読んだレコードの行き先を足す。足した順に呼ばれる。</summary>
    /// <remarks>
    /// Layer 0を被弾窓の収集より先に足す。元になる生tickを先に保存しておくため。
    /// 1つの行き先が例外を出しても残りの行き先は呼ばれる。
    /// </remarks>
    public void AddSink(string name, Action<IReadOnlyList<TickRecord>> sink)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(sink);
        if (_sinks.Any(s => string.Equals(s.Name, name, StringComparison.Ordinal)))
            throw new InvalidOperationException("同じ名前の行き先が既に挿さっています: " + name);
        _sinks.Add(new Sink(name, sink));
    }

    /// <summary>行き先をすべて外す。行き先のファイルを閉じる前に呼ぶ。</summary>
    public void ClearSinks() => _sinks.Clear();

    /// <summary>区切りになったレコードの通し番号。<c>null</c> = 区切っていない。</summary>
    public uint? CutAt => _cutAt;

    /// <summary>直前の<see cref="Read"/>が返した<see cref="Snapshot"/>の通し番号。並びは戻り値と同じ。</summary>
    public IReadOnlyList<uint> LastSeqs => _lastSeqs;

    /// <summary>直前の<see cref="Read"/>が返した<see cref="Snapshot"/>のゲームの状態（<c>global_state</c>）。並びは戻り値と同じ。</summary>
    public IReadOnlyList<uint> LastGlobalStates => _lastGlobalStates;

    /// <summary>区切りを解除する。次の<see cref="Read"/>は区切りになったレコードから続きを返す。</summary>
    public void Resume() => _cutAt = null;

    /// <summary>読み始める位置を決める。</summary>
    /// <remarks>最初の<see cref="Read"/>より前に呼ぶ。呼ばないと1回目の<see cref="Read"/>は位置を決めるだけで何も返さず、それまでのtickを失う。</remarks>
    /// <param name="resumeSeq">前の読み取りの続きから読むときの通し番号。リングに残っていなければ使わない。ゲームを起動し直して通し番号が戻ったときも使わない。</param>
    public void Start(uint? resumeSeq = null)
    {
        WarnFailedHooks();
        Ring.StartAtHead(_o.RingRewind);
        if (resumeSeq is uint from && unchecked(_bus.ReadWriteIndex() - from) <= TickBusLayout.Capacity)
        {
            Ring.NextIndex = from;
            _log($"[tick] 前の1本の続き（seq={from}）から読み始めます。");
            return;
        }
        if (Ring.Rewound > 0)
            _log($"[tick] リングを{Ring.Rewound}tick巻き戻して読み始めます"
                 + "（読み手を作るまでに書かれたぶんの取り戻し）。");
    }

    // 被弾・入力・速度係数のフックは失敗しても全体の状態がRUNNINGになる。記録が欠けた理由が分かるようにログに出す
    private void WarnFailedHooks()
    {
        var header = _bus.ReadHeader();
        var failed = new[]
        {
            (Name: "被弾", Error: header.At(TickWords.Header.HitErrorOffset)),
            (Name: "入力", Error: header.At(TickWords.Header.InputErrorOffset)),
            (Name: "速度係数", Error: header.At(TickWords.Header.SpeedErrorOffset)),
        }.Where(x => x.Error != 0).ToList();
        if (failed.Count == 0) return;
        _log("[tick] 一部のフックを設置できませんでした（"
             + string.Join(" / ", failed.Select(x => x.Name + "=" + x.Error.ToString(CultureInfo.InvariantCulture)))
             + "）。その分の記録は欠けます。別のツールが同じ場所を書き換えているかもしれません。");
    }

    /// <summary>まだ読んでいないtickを<see cref="Snapshot"/>にして返す。</summary>
    /// <param name="cut">マッチの区切りかを<see cref="Snapshot"/>と通し番号から判定する関数。<c>true</c>を返したレコードから後は行き先にも戻り値にも渡さずに残し、<see cref="CutAt"/>に通し番号を入れる。<see cref="Resume"/>を呼ぶまで<see cref="Read"/>は空を返す。</param>
    /// <exception cref="TickHookLostException">フックがレコードを書かなくなった。</exception>
    /// <exception cref="SnapshotUnavailableException">ゲームが終了した。または<see cref="Snapshot"/>を作れないレコードが続いている。</exception>
    public IReadOnlyList<Snapshot> Read(Func<Snapshot, uint, bool>? cut = null)
    {
        _lastSeqs.Clear();
        _lastGlobalStates.Clear();
        if (_cutAt is not null) return [];
        IReadOnlyList<TickRecord> recs;
        double now;
        if (_held is { } held)
        {
            (recs, _held) = (held, null);
            now = _lastRecordAt = MonotonicSeconds();
        }
        else
        {
            recs = Ring.Poll();
            now = MonotonicSeconds();
            if (now - _rateAt >= 1.0)
            {
                Rate = _rateCount / (now - _rateAt);
                _rateCount = 0;
                _rateAt = now;
            }
            if (recs.Count == 0)
            {
                CheckAlive(now);
                return [];
            }
            _lastRecordAt = now;
            _rateCount += recs.Count;
            if (_rewind is not null)
            {
                // 1秒あたりのtick数と最後に来た時刻は置き換えのために留める分も含めて決める
                recs = _rewind.Push(recs);
                if (recs.Count == 0) return [];
            }
        }
        // 時刻は1回の読み取りで1つだけ作る。倍速では1秒に数千tickあり、1件ずつ文字列にすると重いため
        var wall = NowIso();
        var outList = new List<Snapshot>(recs.Count);
        var take = recs.Count;
        for (var i = 0; i < recs.Count; i++)
        {
            var rec = recs[i];
            if ((rec.At(TickWords.Record.FlagsOffset) & RequiredFlags) != RequiredFlags)
            {
                _invalidRun++;
                _invalidSince ??= now;
                continue;
            }
            _invalidRun = 0;
            _invalidSince = null;
            var snap = ToSnapshot(rec, wall, now);
            if (cut is not null && cut(snap, rec.Seq))
            {
                take = i;
                break;
            }
            outList.Add(snap);
            _lastSeqs.Add(rec.Seq);
            _lastGlobalStates.Add(rec.At(TickWords.Record.GlobalStateOffset));
        }
        if (take < recs.Count)
        {
            // 区切りから後は次のマッチのtickなので今のLayer 0と被弾窓には渡さない
            _cutAt = recs[take].Seq;
            _held = [.. recs.Skip(take)];
            recs = [.. recs.Take(take)];
        }
        if (recs.Count > 0) FanOut(recs);
        if (outList.Count > 0 || _cutAt is not null) return outList;
        if (_invalidRun >= _o.InvalidTicks && _invalidSince is double since
            && now - since >= _o.InvalidSeconds)
        {
            throw new SnapshotUnavailableException(
                $"players/statsが無効なレコードが{_invalidRun}tick"
                + $"（{(now - since).ToString("F1", CultureInfo.InvariantCulture)}秒）続いています");
        }
        return [];
    }

    /// <summary>巻き戻しの置き換えのために留めていたレコードを行き先に渡し、<see cref="Snapshot"/>にして返す。</summary>
    /// <remarks>
    /// マッチを閉じる直前に呼ぶ。呼ばないと最後の<see cref="RewindReplacer.HoldFrames"/>フレームがLayer 0にも本体DBにも入らない。置き換えを使っていなければ何もしない。
    /// <see cref="Read"/>と違い、<see cref="Snapshot"/>を作れないレコードが続いていても例外を出さない。
    /// </remarks>
    public IReadOnlyList<Snapshot> Drain()
    {
        // 区切った後に留めているのは次のマッチのレコード
        if (_rewind is null || _cutAt is not null) return [];
        var recs = _rewind.Flush();
        _log($"[tick] 巻き戻しの置き換え: {_rewind.Rewinds}回（捨てた予測のtick {_rewind.Dropped}件・"
             + $"同じフレームの重複を畳んだ{_rewind.Collapsed}件・"
             + $"戻った先が手元に無く置き換えなかった{_rewind.Unresolved}回）。閉じる前に留めていた{recs.Count}件を流します。");
        if (recs.Count == 0) return [];
        FanOut(recs);
        var wall = NowIso();
        var now = MonotonicSeconds();
        var outList = new List<Snapshot>(recs.Count);
        foreach (var rec in recs)
        {
            if ((rec.At(TickWords.Record.FlagsOffset) & RequiredFlags) != RequiredFlags) continue;
            outList.Add(ToSnapshot(rec, wall, now));
        }
        return outList;
    }

    /// <summary>読み取りの状況を表す1行。</summary>
    public string Status() =>
        Label + "（" + Rate.ToString("F0", CultureInfo.InvariantCulture) + "tick/秒 / 累計"
        + Ring.ReadRecords.ToString(CultureInfo.InvariantCulture) + "件 / 取りこぼし"
        + Ring.LostRecords.ToString(CultureInfo.InvariantCulture) + "件・千切れ"
        + Ring.TornRecords.ToString(CultureInfo.InvariantCulture) + "件・再同期"
        + Ring.GapEvents.ToString(CultureInfo.InvariantCulture) + "回）"
        + (_rewind is null ? "" : "【巻き戻しを後勝ちで置き換えます。記録は"
           + RewindReplacer.HoldFrames.ToString(CultureInfo.InvariantCulture) + "フレーム遅れて入ります】");

    /// <summary>共有メモリを閉じる。共有メモリそのものは作った側が開いているので残る。</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ClearSinks();
        _bus.Dispose();
    }


    // ------------------------------------------------------------------ 生存確認
    /// <summary>レコードが来ない理由を調べ、ゲームの終了かフックの故障なら例外を出す。</summary>
    /// <remarks>ゲームは非アクティブ・ロード中・ポーズ中にtickを進めない。フックがRUNNINGでエラーもなければ故障ではないのでそのまま待つ。</remarks>
    private void CheckAlive(double now)
    {
        if (now - _lastRecordAt < _o.StallSeconds) return;
        if (GameAlive is { } alive && !alive())
        {
            // _lastRecordAtを進めず、呼ばれるたびに例外を出す。次の回に空を返すと捕捉ループがマッチを閉じられない
            throw new SnapshotUnavailableException("th09.exeが終了しました");
        }
        var hdr = _bus.ReadHeader();
        if (hdr.HookState == TickWords.HookStates.Running && hdr.LastError == 0)
        {
            if (now - _quietWarnedAt >= QuietNoticeSeconds)
            {
                _quietWarnedAt = now;
                _log($"[tick] {(now - _lastRecordAt).ToString("F0", CultureInfo.InvariantCulture)}"
                     + "秒tickが来ていません（フックはRUNNING）。ゲームが停止中とみなして待機します。");
            }
            return;
        }
        _lastRecordAt = now; // 次に例外を出すのはStallSeconds秒後
        throw new TickHookLostException(
            $"{_o.StallSeconds.ToString("F0", CultureInfo.InvariantCulture)}秒write_indexが進みません"
            + $"（hook_state={TickWords.HookStates.Text(hdr.HookState)}"
            + $" / last_error={hdr.LastError.ToString(CultureInfo.InvariantCulture)}）。");
    }


    /// <summary>レコードを行き先に足した順に渡す。</summary>
    /// <remarks>行き先の失敗で記録を止めないよう例外は行き先の名前と一緒にログに出して次へ進む。</remarks>
    private void FanOut(IReadOnlyList<TickRecord> recs)
    {
        foreach (var sink in _sinks)
        {
            try { sink.Feed(recs); }
            catch (Exception exc)
            {
                _log($"[tick] 行き先{sink.Name}への書き出しに失敗しました: {exc.Message}");
            }
        }
    }


    /// <summary><see cref="SnapshotMapper.FromRecord"/>の結果の中での項目の位置。並びは変わらないので1回だけ作る。</summary>
    private static readonly Dictionary<string, int> _slotOf = BuildSlots();

    private static Dictionary<string, int> BuildSlots()
    {
        var probe = SnapshotMapper.FromRecord(new TickRecord(new uint[TickBusLayout.RecordWordCount]));
        var map = new Dictionary<string, int>(probe.Count, StringComparer.Ordinal);
        for (var i = 0; i < probe.Count; i++) map[probe[i].Name] = i;
        return map;
    }

    /// <summary>項目を1つ取り出す。名前か型が違えば例外を出す。</summary>
    private static SnapValue Take(List<(string Name, SnapValue Value)> vals, string name, SnapValue.K kind)
    {
        if (!_slotOf.TryGetValue(name, out var i) || i >= vals.Count
            || !string.Equals(vals[i].Name, name, StringComparison.Ordinal))
        {
            throw new KeyNotFoundException(
                "SnapshotMapperの出力に語がありません（並びが変わった？）: " + name);
        }
        if (vals[i].Value.Kind != kind)
            throw new InvalidDataException($"語{name}の型が違います（{vals[i].Value.Kind} / 期待{kind}）");
        return vals[i].Value;
    }

    /// <summary>レコードを<see cref="Snapshot"/>にする。倍率や符号の変換は<see cref="SnapshotMapper"/>が行う。</summary>
    /// <param name="wall">実際の時刻（ISO 8601）。</param>
    /// <param name="monotonic">単調時計の値（秒）。</param>
    /// <remarks>値を別のプロパティに入れる間違いは<see cref="CheckAgainstMapper"/>で見つける。</remarks>
    public static Snapshot FromRecord(TickRecord rec, string wall, double monotonic, bool adonisLoaded = false)
    {
        var vals = SnapshotMapper.FromRecord(rec, adonisLoaded);
        long U(string n) => Take(vals, n, SnapValue.K.Int).IntValue;
        int S(string n) => checked((int)Take(vals, n, SnapValue.K.Int).IntValue);
        double F(string n) => Take(vals, n, SnapValue.K.Float).FloatValue;
        return new Snapshot
        {
            WallTime = wall,
            Monotonic = monotonic,
            Mode = U("mode"),
            Difficulty = U("difficulty"),
            StageIndex = U("stage_index"),
            FieldId = U("field_id"),
            BattleBgmId = U("battle_bgm_id"),
            P1Character = U("p1_character"),
            P2Character = U("p2_character"),
            P1Control = U("p1_control"),
            P2Control = U("p2_control"),
            P1CpuLevel = U("p1_cpu_level"),
            P2CpuLevel = U("p2_cpu_level"),
            RoundFrames = U("round_frames"),
            CompletedRounds = U("completed_rounds"),
            RoundsRequired = U("rounds_required"),
            P1Wins = U("p1_wins"),
            P2Wins = U("p2_wins"),
            ResultState = U("result_state"),
            ResultWinner = U("result_winner"),
            PauseUsed = U("pause_used"),
            P1LifeRaw = U("p1_life_raw"),
            P2LifeRaw = U("p2_life_raw"),
            P1Gauge = F("p1_gauge"),
            P2Gauge = F("p2_gauge"),
            P1Lives = F("p1_lives"),
            P2Lives = F("p2_lives"),
            P1Score = U("p1_score"),
            P2Score = U("p2_score"),
            P1MaxCombo = U("p1_max_combo"),
            P2MaxCombo = U("p2_max_combo"),
            P1SpellPoints = U("p1_spell_points"),
            P2SpellPoints = U("p2_spell_points"),
            P1ComboGaugeCur = S("p1_combo_gauge_cur"),
            P2ComboGaugeCur = S("p2_combo_gauge_cur"),
            P1SpellAttacks = U("p1_spell_attacks"),
            P2SpellAttacks = U("p2_spell_attacks"),
            P1BossAttacks = U("p1_boss_attacks"),
            P2BossAttacks = U("p2_boss_attacks"),
            P1BossReversals = U("p1_boss_reversals"),
            P2BossReversals = U("p2_boss_reversals"),
            ClearLifeBonus = U("clear_life_bonus"),
            ClearMaxComboBonus = U("clear_max_combo_bonus"),
            ClearSpellBonus = U("clear_spell_bonus"),
            ClearBossBonus = U("clear_boss_bonus"),
            ClearReversalBonus = U("clear_reversal_bonus"),
            ClearLivesBonus = U("clear_lives_bonus"),
            ClearTotal = U("clear_total"),
            P1CpuDodgeMode = S("p1_cpu_dodge_mode"),
            P2CpuDodgeMode = S("p2_cpu_dodge_mode"),
            P1CpuQuickDisableTimerCur = S("p1_cpu_quick_disable_timer_cur"),
            P2CpuQuickDisableTimerCur = S("p2_cpu_quick_disable_timer_cur"),
            P1CpuStandstillTimerCur = S("p1_cpu_standstill_timer_cur"),
            P2CpuStandstillTimerCur = S("p2_cpu_standstill_timer_cur"),
            ExecutionType = Take(vals, "execution_type", SnapValue.K.Str).StrValue!,
        };
    }

    private Snapshot ToSnapshot(TickRecord rec, string wall, double monotonic) =>
        FromRecord(rec, wall, monotonic, AdonisLoaded);


    /// <summary><see cref="Snapshot"/>の値を名前で取り出す表。検査の出力と<see cref="CheckAgainstMapper"/>で使う。</summary>
    /// <remarks>
    /// 値は型の印（<c>i:</c> / <c>f:</c> / <c>s:</c>）を付けた文字列にする。整数と小数の取り違えも文字の違いで分かる。
    /// <see cref="Snapshot"/>のプロパティをすべて入れる。足りないと<c>csharp/tools/test_live_source.py</c>が失敗する。
    /// </remarks>
    public static readonly (string Name, Func<Snapshot, string> Token)[] Fields =
    [
        ("wall_time", s => ParityValue.StringToken(s.WallTime)),
        ("monotonic", s => ParityValue.FloatToken(s.Monotonic)),
        ("mode", s => ParityValue.IntToken(s.Mode)),
        ("difficulty", s => ParityValue.IntToken(s.Difficulty)),
        ("stage_index", s => ParityValue.IntToken(s.StageIndex)),
        ("field_id", s => ParityValue.IntToken(s.FieldId)),
        ("battle_bgm_id", s => ParityValue.IntToken(s.BattleBgmId)),
        ("p1_character", s => ParityValue.IntToken(s.P1Character)),
        ("p2_character", s => ParityValue.IntToken(s.P2Character)),
        ("p1_control", s => ParityValue.IntToken(s.P1Control)),
        ("p2_control", s => ParityValue.IntToken(s.P2Control)),
        ("p1_cpu_level", s => ParityValue.IntToken(s.P1CpuLevel)),
        ("p2_cpu_level", s => ParityValue.IntToken(s.P2CpuLevel)),
        ("round_frames", s => ParityValue.IntToken(s.RoundFrames)),
        ("completed_rounds", s => ParityValue.IntToken(s.CompletedRounds)),
        ("rounds_required", s => ParityValue.IntToken(s.RoundsRequired)),
        ("p1_wins", s => ParityValue.IntToken(s.P1Wins)),
        ("p2_wins", s => ParityValue.IntToken(s.P2Wins)),
        ("result_state", s => ParityValue.IntToken(s.ResultState)),
        ("result_winner", s => ParityValue.IntToken(s.ResultWinner)),
        ("pause_used", s => ParityValue.IntToken(s.PauseUsed)),
        ("p1_life_raw", s => ParityValue.IntToken(s.P1LifeRaw)),
        ("p2_life_raw", s => ParityValue.IntToken(s.P2LifeRaw)),
        ("p1_gauge", s => ParityValue.FloatToken(s.P1Gauge)),
        ("p2_gauge", s => ParityValue.FloatToken(s.P2Gauge)),
        ("p1_lives", s => ParityValue.FloatToken(s.P1Lives)),
        ("p2_lives", s => ParityValue.FloatToken(s.P2Lives)),
        ("p1_score", s => ParityValue.IntToken(s.P1Score)),
        ("p2_score", s => ParityValue.IntToken(s.P2Score)),
        ("p1_max_combo", s => ParityValue.IntToken(s.P1MaxCombo)),
        ("p2_max_combo", s => ParityValue.IntToken(s.P2MaxCombo)),
        ("p1_spell_points", s => ParityValue.IntToken(s.P1SpellPoints)),
        ("p2_spell_points", s => ParityValue.IntToken(s.P2SpellPoints)),
        ("p1_combo_gauge_cur", s => ParityValue.IntToken(s.P1ComboGaugeCur)),
        ("p2_combo_gauge_cur", s => ParityValue.IntToken(s.P2ComboGaugeCur)),
        ("p1_spell_attacks", s => ParityValue.IntToken(s.P1SpellAttacks)),
        ("p2_spell_attacks", s => ParityValue.IntToken(s.P2SpellAttacks)),
        ("p1_boss_attacks", s => ParityValue.IntToken(s.P1BossAttacks)),
        ("p2_boss_attacks", s => ParityValue.IntToken(s.P2BossAttacks)),
        ("p1_boss_reversals", s => ParityValue.IntToken(s.P1BossReversals)),
        ("p2_boss_reversals", s => ParityValue.IntToken(s.P2BossReversals)),
        ("clear_life_bonus", s => ParityValue.IntToken(s.ClearLifeBonus)),
        ("clear_max_combo_bonus", s => ParityValue.IntToken(s.ClearMaxComboBonus)),
        ("clear_spell_bonus", s => ParityValue.IntToken(s.ClearSpellBonus)),
        ("clear_boss_bonus", s => ParityValue.IntToken(s.ClearBossBonus)),
        ("clear_reversal_bonus", s => ParityValue.IntToken(s.ClearReversalBonus)),
        ("clear_lives_bonus", s => ParityValue.IntToken(s.ClearLivesBonus)),
        ("clear_total", s => ParityValue.IntToken(s.ClearTotal)),
        ("p1_cpu_dodge_mode", s => ParityValue.IntToken(s.P1CpuDodgeMode)),
        ("p2_cpu_dodge_mode", s => ParityValue.IntToken(s.P2CpuDodgeMode)),
        ("p1_cpu_quick_disable_timer_cur", s => ParityValue.IntToken(s.P1CpuQuickDisableTimerCur)),
        ("p2_cpu_quick_disable_timer_cur", s => ParityValue.IntToken(s.P2CpuQuickDisableTimerCur)),
        ("p1_cpu_standstill_timer_cur", s => ParityValue.IntToken(s.P1CpuStandstillTimerCur)),
        ("p2_cpu_standstill_timer_cur", s => ParityValue.IntToken(s.P2CpuStandstillTimerCur)),
        ("execution_type", s => ParityValue.StringToken(s.ExecutionType)),
    ];

    private static readonly Dictionary<string, Func<Snapshot, string>> _tokenOf =
        Fields.ToDictionary(f => f.Name, f => f.Token, StringComparer.Ordinal);

    /// <summary>値を名前で取り出す。知らない名前なら例外を出す。</summary>
    public static string Token(Snapshot s, string name) => _tokenOf[name](s);

    /// <summary><see cref="FromRecord"/>が値を別のプロパティに入れていないかを調べる。</summary>
    /// <remarks>同じレコードを<see cref="SnapshotMapper"/>で変換した結果と名前ごとに比べる。1Pと2Pを取り違えても値が同じだと見つからないので1Pと2Pで値が違うレコードを渡す。</remarks>
    /// <returns>値が違った項目。空 = すべて一致。</returns>
    public static IReadOnlyList<(string Name, string FromSnapshot, string FromMapper)>
        CheckAgainstMapper(TickRecord rec, bool adonisLoaded = false)
    {
        var snap = FromRecord(rec, "", 0.0, adonisLoaded);
        var vals = SnapshotMapper.FromRecord(rec, adonisLoaded);
        var byName = new Dictionary<string, SnapValue>(vals.Count, StringComparer.Ordinal);
        foreach (var (name, value) in vals) byName[name] = value;

        var bad = new List<(string, string, string)>();
        foreach (var (name, token) in Fields)
        {
            if (!byName.TryGetValue(name, out var v)) continue; // wall_timeとmonotonicはレコードにない
            var mapper = v.Kind switch
            {
                SnapValue.K.Int => ParityValue.IntToken(v.IntValue),
                SnapValue.K.Float => ParityValue.FloatToken(v.FloatValue),
                _ => ParityValue.StringToken(v.StrValue ?? ""),
            };
            var mine = token(snap);
            if (!string.Equals(mine, mapper, StringComparison.Ordinal))
                bad.Add((name, mine, mapper));
        }
        return bad;
    }

    /// <summary><see cref="CheckAgainstMapper"/>が比べる項目の数。</summary>
    public static int MapperBackedFieldCount =>
        Fields.Count(f => _slotOf.ContainsKey(f.Name));


    /// <summary>現在の時刻をミリ秒までのISO 8601の文字列にする。</summary>
    /// <remarks><c>ScanLedger.NowIso()</c>は秒までで桁が違う。1つにまとめるとDBに入る文字列の形が変わる。</remarks>
    public static string NowIso() =>
        DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture);

    /// <summary>単調時計の値（秒）。PCの時刻を合わせ直しても飛ばない。</summary>
    private static double MonotonicSeconds() =>
        (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
}
