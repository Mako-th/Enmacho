using TH09.Layer0;
using TH09.TickBus;

using ScanItems = TH09.Generated.DbColumns.ReplayScanItems;

namespace TH09.Record;

/// <summary><see cref="CaptureLoop"/>に被弾窓の記録を加える。被弾窓を取らない設定では何もしない。</summary>
/// <remarks>
/// 記録の途中で例外を出さず、失敗はログに書く。Layer 0の書き手に合わせて次の順に呼ぶ。
/// 1. <see cref="Attach"/>: 読み取り元にLayer 0を登録した後
/// 2. <see cref="Begin"/>: <c>Layer0Writer.BeginSession</c>の後
/// 3. <see cref="End"/>: <c>Layer0Writer.EndSession</c>の前。書き先が開いている間に残りを保存する
/// 4. <see cref="Detach"/>: <c>Layer0Writer.Dispose</c>の後
/// 5. <see cref="Close"/>: プロセスを終えるとき
/// 座標リングはプロセスに1つだけで、マッチごとに作り直さない。DLLが座標リングを開くのは<c>TickHookSetState(RUNNING)</c>の中だけなので作り直すと2回目からは誰も書かない。使用中のリングの<c>write_index</c>も戻ってしまう。
/// </remarks>
public sealed class HitWindows
{
    /// <summary>被弾窓にtickを渡す行き先の名前。</summary>
    public const string SinkName = "hitwin";

    private readonly CoordBusReader? _bus;
    private readonly Action<string> _log;
    private readonly IReadOnlyList<string>? _triggers;
    private readonly int? _before, _after;
    private readonly int _margin;
    private readonly CoordRingReader? _reader;

    private HitWindowCollector? _collector;
    private (uint, uint, uint, uint)? _hookErrors;
    private LiveTickSource? _source;
    private long? _coordTicks0;

    /// <summary>遊び方ごとに被弾窓を取るか。<c>null</c>なら全部取る。</summary>
    private readonly IReadOnlyDictionary<string, bool>? _scopes;

    /// <summary>再生しているリプレイの<c>replays.source</c>。分からなければ<c>null</c>。</summary>
    /// <remarks>走査は同じ<see cref="HitWindows"/>を使い回すのでリプレイごとに入れ直す。前の値が残ると別のリプレイの出どころで遊び方を判定してしまうので<see cref="End"/>と<see cref="Detach"/>で消す。</remarks>
    public string? ReplaySource { get; set; }

    /// <summary>再生しているリプレイにHiganRToolのネット対戦の印（<c>replay_marks.status = 'net'</c>）があるか。<see cref="ReplaySource"/>と同じくリプレイごとに入れ直す。</summary>
    public bool ReplayHiganMark { get; set; }

    /// <summary>ゲームに<c>adonis2.dll</c>が読み込まれているか。呼び出し側が調べて入れる。</summary>
    public bool AdonisLoaded { get; set; }

    /// <summary>直前のマッチの記録の品質を表す数（<see cref="BuildHealth"/>）。</summary>
    public IReadOnlyDictionary<string, long?> Health { get; private set; } =
        new Dictionary<string, long?>(StringComparer.Ordinal);


    public bool Enabled => _reader is not null;

    /// <param name="bus">座標リング。<c>null</c>なら被弾窓を取らない。</param>
    /// <param name="triggers">起点の種類。<c>null</c>なら既定の3つ。</param>
    /// <param name="scopes">遊び方ごとに取るか。<c>null</c>なら全部取る。</param>
    /// <param name="margin">もうすぐ上書きされるとみなす残りtick数。読むときの判定と警告の両方に同じ値を使う。</param>
    public HitWindows(CoordBusReader? bus, Action<string>? log = null,
                      IReadOnlyList<string>? triggers = null,
                      int? before = null, int? after = null,
                      IReadOnlyDictionary<string, bool>? scopes = null,
                      int margin = CoordRingReader.DefaultMargin)
    {
        _bus = bus;
        _log = log ?? (static _ => { });
        _triggers = triggers;
        _before = before;
        _after = after;
        _scopes = scopes;
        _margin = margin;
        _reader = bus is null ? null : new CoordRingReader(bus, margin);
    }


    /// <summary>そのtickの起点を取らないなら遊び方の名前、取るなら<c>null</c>を返す。</summary>
    /// <remarks>判定に失敗したら取る。取らなかった被弾窓は後から作れないため。</remarks>
    private string? ScopeGate(TickRecord rec)
    {
        if (_scopes is null) return null;
        try
        {
            var scope = CaptureScopeJudge.OfRecord(rec, AdonisLoaded, ReplaySource, ReplayHiganMark);
            return CaptureScope.IsEnabled(scope, _scopes) ? null : scope;
        }
        catch (Exception)
        {
            return null;
        }
    }


    /// <summary>読み取り元のレコードを被弾窓の記録にも渡すようにする。Layer 0を登録した後に呼ぶ。</summary>
    /// <remarks>読み取り元が変わったら<see cref="HitWindowCollector"/>を作り直す。ゲームを起動し直すと通し番号が0に戻る。前のゲームのtickを覚えたままだと、最初のtickとの差から実際にはない被弾が見つかる。</remarks>
    public void Attach(LiveTickSource source, Layer0Writer? writer, string reason = "")
    {
        if (_reader is null) return;
        if (writer is null)
        {
            _source = null;
            _log("[hitwin] 書き先がありません（Layer 0が無効）。被弾窓は採りません。"
                 + (reason.Length > 0 ? "（" + reason + "）" : ""));
            return;
        }
        WarnFailedHooks();
        try
        {
            if (_collector is null || !ReferenceEquals(source, _source))
            {
                _collector = new HitWindowCollector(_reader, writer, new HitWindowCollector.Options(
                    Before: _before ?? Generated.HitWindowConst.WindowBeforeTicks,
                    After: _after ?? Generated.HitWindowConst.WindowAfterTicks,
                    Triggers: _triggers,
                    Margin: _margin), _log);
                _collector.ScopeGate = ScopeGate;
            }
            source.AddSink(SinkName, recs =>
            {
                _collector.Feed(recs);
                // 毎回呼ぶ。座標リングは8,192tick分しかなく、倍速ではtickがそろってから上書きされるまでの時間が短い。保存する被弾窓がなければすぐに戻る
                _collector.Pump();
            });
            _source = source;
        }
        catch (Exception exc)
        {
            _log("[hitwin] 取得経路の切り替えに失敗しました: " + exc.Message);
        }
    }

    /// <summary>座標リングのフックを置けなかったらログに出す。</summary>
    /// <remarks>置けなくてもDLLは記録を続け、その列は全部0になる。値を見ても本当になかったのかを区別できない。監視は読み取り元を何度も作り直すので内容が変わったときだけ出す。</remarks>
    private void WarnFailedHooks()
    {
        try
        {
            var h = _bus!.ReadHeader();
            // ヘッダのorigin_error・blast_error・laser_origin_error・ex_type_error。0 = 成功
            var errors = (h.At(0x38), h.At(0x48), h.At(0x58), h.At(0x64));
            if (errors == (_hookErrors ?? (0u, 0u, 0u, 0u))) return;
            _hookErrors = errors;
            if (errors == (0u, 0u, 0u, 0u)) return;
            _log($"[hitwin] 一部のフックを設置できませんでした（弾の由来={errors.Item1} / 爆風={errors.Item2} / レーザーの由来={errors.Item3} / Exの種類={errors.Item4}）。"
                 + "その分は被弾窓に入りません。別のツールが同じ場所を書き換えているかもしれません。");
        }
        catch (Exception exc) { _log("[hitwin] 座標リングのフックの状態を読めません: " + exc.Message); }
    }

    /// <summary>Layer 0の書き手を手放す。<c>Layer0Writer</c>を閉じた直後に呼ぶ。閉じた接続に被弾窓を書かないため。座標リングは次のマッチでも使うので閉じない。</summary>
    public void Detach()
    {
        _source = null;
        _collector = null;
        ReplaySource = null;
        ReplayHiganMark = false;
        // 残しておくと次のリプレイの記録に前のリプレイの数が入る
        Health = new Dictionary<string, long?>(StringComparer.Ordinal);
    }


    /// <summary><paramref name="seq"/>より前の起点を捨てる（<see cref="HitWindowCollector.DropBefore"/>）。</summary>
    public void DropBefore(long seq)
    {
        try { _collector?.DropBefore(seq); }
        catch (Exception exc) { _log("[hitwin] 古い被弾窓を捨てられません: " + exc.Message); }
    }

    /// <summary>マッチの記録を始める。<c>Layer0Writer.BeginSession</c>の直後に呼ぶ。先に見つけた被弾窓もこのマッチに入る。</summary>
    public void Begin(long sessionId)
    {
        if (_collector is null) return;
        try
        {
            _collector.BeginSession(sessionId);
            _coordTicks0 = CoordTicks();
        }
        catch (Exception exc)
        {
            _log($"[hitwin] session={sessionId} の被弾窓を開始できません: {exc.Message}");
        }
    }

    /// <summary>保存を待つ被弾窓を書いてマッチの記録を終える。<c>Layer0Writer.EndSession</c>の直前に呼ぶ。呼ばないとマッチの最後の被弾が残らない。</summary>
    public void End()
    {
        // 被弾窓を取らないときも消すので次のreturnより前に置く
        ReplaySource = null;
        ReplayHiganMark = false;
        if (_collector is null) return;
        try
        {
            _collector.EndSession();
            Health = BuildHealth(_collector);
            _log("[hitwin] " + _collector.Status());
        }
        catch (Exception exc)
        {
            _log("[hitwin] 被弾窓を書き出せません: " + exc.Message);
        }
    }

    /// <summary>座標リングを閉じる。プロセスを終えるときにだけ呼ぶ。</summary>
    public void Close()
    {
        Detach();
        _bus?.Dispose();
    }


    /// <summary>DLLが座標リングに書いたtickの累計。読めなければ<c>null</c>。</summary>
    private long? CoordTicks()
    {
        try
        {
            return _bus is null ? null : _bus.ReadHeader().CoordTicks;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>このマッチの記録の品質を表す数。<c>replay_scan_items</c>に入る。</summary>
    /// <remarks>
    /// 被弾窓が0本の理由は次の2つで区別する。
    /// <c>coord_ticks</c> = マッチの間にDLLが座標リングに書いたtick数。0ならDLLが書いていない
    /// <c>hits_seen</c> = 主リングで見つけた起点の数。0なら被弾もクイックもなかった
    /// ほかに意味が分かりにくいもの:
    /// <c>quicks_seen</c> = 起点のうちクイックの数。保存が間に合わず捨てた分も含む
    /// <c>hit_window_min_slack</c> = 座標リングが上書きされるまでの残りtick数の最小値
    /// <c>hit_window_skipped_hits</c> = 遊び方の設定で取らなかった起点の数。設定は後で変えられるので被弾窓が少ない理由が分かるように残す
    /// </remarks>
    private Dictionary<string, long?> BuildHealth(HitWindowCollector c)
    {
        long? now = CoordTicks();
        long? delta = now is null || _coordTicks0 is null ? null : now - _coordTicks0;
        return new Dictionary<string, long?>(StringComparer.Ordinal)
        {
            [ScanItems.HitWindows] = c.WindowsWritten,
            [ScanItems.HitWindowTicks] = c.TicksWritten,
            [ScanItems.HitWindowBytes] = c.BytesWritten,
            [ScanItems.HitWindowLostTicks] = c.LostTicks,
            [ScanItems.HitsSeen] = c.HitsSeen,
            [ScanItems.CoordTicks] = delta,
            [ScanItems.HitWindowSkippedHits] = c.HitsSkipped,
            [ScanItems.QuicksSeen] = c.HitsByTrigger.GetValueOrDefault(
                Generated.HitWindowConst.TriggerQuick),
            [ScanItems.HitWindowMinSlack] = c.MinSlack,
            [ScanItems.HitWindowVerifyFailures] = c.VerifyFailures,
        };
    }
}
