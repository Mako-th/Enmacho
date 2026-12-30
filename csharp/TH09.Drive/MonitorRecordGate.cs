using System.Diagnostics;
using TH09.Record;
using TH09.Record.Generated;

namespace TH09.Drive;

/// <summary>監視で始まりを見つけた対戦を記録するか決める。</summary>
/// <remarks>
/// リプレイの再生のうち、次の2つを記録しない。利用者のプレイとネット対戦は必ず記録する。
/// 1. 設定の<c>record_replay_playback</c>がfalseのとき
/// 2. タイトルデモ。タイトルで20秒放置すると始まるので記録すると履歴がデモで埋まる
/// 設定は呼ばれるたびに読み直す。監視を止めずに切り替えられるようにするため。呼ばれるのは対戦の始まりに見えるtickが3回続いたときだけなのでファイルを読む回数は少ない。
/// デモかは始まりのtickに入っている<c>global_state</c>で判定する。今のメモリを読むとデモの始めにキーを押してメニューへ抜けた回ではデモのビットが消えていて記録してしまう。
/// </remarks>
public sealed class MonitorRecordGate
{
    /// <summary>同じ通知をもう一度出すまでの間隔（秒）。</summary>
    /// <remarks>記録しない間ずっと何も出さないと利用者には監視が壊れたように見えるため。</remarks>
    public const double NoticeSeconds = 10.0;

    /// <summary>設定によりリプレイの再生を記録しないときの通知。</summary>
    public const string ReplaySkipNotice =
        "リプレイ再生を検出しました（record_replay_playback=false のため記録しません）。"
        + " 記録したい場合は設定の「リプレイ再生も記録」をオンにしてください。";

    /// <summary>タイトルデモなので記録しないときの通知の先頭。後ろに判定の根拠が続く。</summary>
    public const string DemoSkipHead = "タイトルデモとみなして記録しません（";

    /// <summary>タイトルデモなので記録しないときの通知の末尾。</summary>
    public const string DemoSkipTail = "）。 人が始めた再生ならこれは誤判定です。";

    /// <summary>判定の根拠の先頭。</summary>
    public const string StrictPrefix = "厳密判定: ";

    /// <summary>設定により記録しないときに<see cref="Skip"/>が返す理由。</summary>
    public const string ReplaySkipReason = "record_replay_playback=false";

    /// <summary>タイトルデモなので記録しないときに<see cref="Skip"/>が返す理由。</summary>
    public const string DemoSkipReason = "title demo";

    private readonly Func<bool> _recordReplay;
    private readonly Func<uint, DemoCheck> _demo;
    private readonly Action<string> _log;
    private readonly Func<double> _clock;
    private readonly Notice _replayNotice = new(NoticeSeconds);
    private readonly Notice _demoNotice = new(NoticeSeconds);

    /// <param name="recordReplay">設定を読み、リプレイの再生を記録するかを返す関数（<see cref="Paths.ReadRecordReplayPlayback"/>）。</param>
    /// <param name="demo"><c>global_state</c>からタイトルデモかを判定する関数。</param>
    /// <param name="clock">時刻（秒）。<c>null</c>なら<see cref="Stopwatch"/>で測る。</param>
    public MonitorRecordGate(Func<bool> recordReplay, Func<uint, DemoCheck> demo, Action<string> log,
                             Func<double>? clock = null)
    {
        ArgumentNullException.ThrowIfNull(recordReplay);
        ArgumentNullException.ThrowIfNull(demo);
        ArgumentNullException.ThrowIfNull(log);
        _recordReplay = recordReplay;
        _demo = demo;
        _log = log;
        _clock = clock ?? (() => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency);
    }

    /// <summary>この対戦を記録しない理由。記録するなら<c>null</c>。</summary>
    /// <param name="s">対戦の始まりに見えるtick。</param>
    /// <param name="globalState">そのtickに入っている<c>global_state</c>。</param>
    public string? Skip(Snapshot s, uint globalState)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (!string.Equals(s.ExecutionType, RecordLabels.ExecReplay, StringComparison.Ordinal))
        {
            return Record();
        }
        if (!_recordReplay())
        {
            // 間隔を空けて出し続ける。1回だけだと、設定をオフにしたのを忘れた利用者が記録されない理由に気付けない
            if (_replayNotice.Due(_clock())) _log(ReplaySkipNotice);
            return ReplaySkipReason;
        }
        var check = _demo(globalState);
        if (!check.Demo) return Record();
        // 判定の根拠も出す。誤判定だったときに利用者が気付けるようにするため
        if (_demoNotice.Due(_clock())) _log(DemoSkipHead + StrictPrefix + check.Text() + DemoSkipTail);
        return DemoSkipReason;
    }

    /// <summary>記録するときの戻り値を返す。次に記録しない対戦が来たら間隔を待たずに通知する。</summary>
    private string? Record()
    {
        _replayNotice.Reset();
        _demoNotice.Reset();
        return null;
    }

    /// <summary>同じ通知を、間隔を空けて出すための時計。</summary>
    private sealed class Notice(double interval)
    {
        private double? _lastAt;

        /// <summary>いま出してよいか。<c>true</c>を返したときは出したものとして時刻を覚える。</summary>
        public bool Due(double now)
        {
            if (_lastAt is { } last && now - last < interval) return false;
            _lastAt = now;
            return true;
        }

        public void Reset() => _lastAt = null;
    }
}
