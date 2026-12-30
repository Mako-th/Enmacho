using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using TH09.Analysis;
using TH09.Shell.ViewModels;

namespace TH09.Shell.Views;

/// <summary>被弾窓のView。キー操作と再生の進行を持つ（描画はBoardCanvasなど）。</summary>
/// <remarks>
/// キー: <c>← →</c>: 1tick ／ <c>Shift + ← →</c>: 10tick ／ <c>Space</c>: 再生・停止 ／ <c>Esc</c>: 再生をやめて再生開始点へ戻る ／ <c>Home</c>: 被弾窓の先頭 ／ <c>H</c>: 被弾の瞬間 ／ <c>-</c><c>+</c>: 再生速度
/// 再生は専用スレッドの時計で<see cref="Advance"/>を呼び、実時間で経った分だけtickを進める。
/// </remarks>
internal partial class HitWindowView : UserControl
{
    public HitWindowView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDownPreview, RoutingStrategies.Tunnel);
        // キーはこのViewにフォーカスがあるときだけ届くので表示したときと被弾窓を替えたときにフォーカスを取る
        Focusable = true;
        AttachedToVisualTree += (_, _) => TakeFocus();
        DataContextChanged += (_, _) => Rewire();
        DetachedFromVisualTree += (_, _) =>
            { StopPostClock(); EndFineTimer(); Data.PlaybackTrace.Dump(); };
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private HitWindowViewModel? Vm => DataContext as HitWindowViewModel;

    // 再生の時計。UIスレッドとは別のスレッドで動く
    private Data.FineClock? _postTimer;

    // UIスレッドへ送った呼び出しが残っていれば1。詰まっている間に溜めると後でまとめて実行されるので1件までにする
    private int _posted;

    // DispatcherTimerは分解能が約15.6msで優先度も低く、描画に合わせると描画が詰まったときに再生も止まる。
    // そのため専用の時計からDispatcher.Postで呼ぶ
    private void StartPostClock()
    {
        StopPostClock();
        var period = PollMs;
        _postTimer = new Data.FineClock(period, () =>
        {
            if (System.Threading.Interlocked.Exchange(ref _posted, 1) == 1) return;
            Dispatcher.UIThread.Post(() =>
            {
                System.Threading.Volatile.Write(ref _posted, 0);
                Advance();
            });
        });
        Data.PlaybackTrace.ClockKind = _postTimer.Kind;
    }

    private void StopPostClock()
    {
        _postTimer?.Dispose();
        _postTimer = null;
        System.Threading.Volatile.Write(ref _posted, 0);
    }

    private void Rewire()
    {
        StopPostClock();
        // 前の被弾窓で止めたtickを残すと同じ番号のtickで止まらなくなる
        _pausedAt = -1;
        _resumeAtMs = 0;
        if (Vm is null) return;
        Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(HitWindowViewModel.Playing)
                               or nameof(HitWindowViewModel.Speed)) ApplyPlaying();
            // 同じViewModelに別の被弾窓が読み込まれた
            if (e.PropertyName is nameof(HitWindowViewModel.Revision))
            {
                _pausedAt = -1;
                _resumeAtMs = 0;
            }
        };
        Vm.FocusRequested += TakeFocus;
        ApplyPlaying();
        TakeFocus();
    }

    // 表示される前はフォーカスを取れないのでレイアウトの後に行う
    private void TakeFocus() => Dispatcher.UIThread.Post(() =>
    {
        if (IsEffectivelyVisible) Focus();
    }, DispatcherPriority.Background);

    private void ApplyPlaying()
    {
        var vm = Vm;
        if (vm is null) return;
        // 速度を切り替えたときに位置が飛ばないように端数を捨てる
        _carry = 0.0;
        _clock.Restart();
        if (!vm.Playing)
        {
            StopPostClock();
            EndFineTimer();
            Data.PlaybackTrace.Dump();
            return;
        }
        // 再生し直したら同じ被弾でもう一度止まる
        _pausedAt = -1;
        _resumeAtMs = 0;
        // 記録は最後の再生の分だけを残す
        Data.PlaybackTrace.Reset();
        if (TopLevel.GetTopLevel(this) is TopLevel t)
            Data.PlaybackTrace.Note = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"ウィンドウ{t.Bounds.Width:F0}x{t.Bounds.Height:F0} / 表示倍率{t.RenderScaling:F2}"
                + $" / 盤面{vm.BoardWidth:F0}x{vm.BoardHeight:F0}×{vm.Zoom:F2}"
                + $" / {vm.SubHeading}");
        BeginFineTimer();
        StartPostClock();
    }

    // 細かいタイマー分解能を要求している間はtrue（要求と解除の回数を揃えるため）
    private bool _fineTimer;

    /// <summary>前回の呼び出しから実時間で経った分だけtickを進める。</summary>
    /// <remarks>
    /// 時計は要求した間隔どおりには届かないので呼ばれた回数では進めない。
    /// 1tickに満たない端数は<see cref="_carry"/>で次へ持ち越す（捨てると再生が遅くなる）。
    /// 1回に進めるのは<see cref="MaxCatchUp"/>まで。
    /// </remarks>
    private void Advance()
    {
        var vm = Vm;
        if (vm is null) return;
        // 停止した後に1回遅れて届くことがある
        if (!vm.Playing) return;
        // ほかの画面に移ってもViewは隠れるだけで残るので再生を止める
        if (!IsEffectivelyVisible) { vm.Playing = false; return; }
        // 手で前へ戻したら同じ被弾でもう一度止まる
        if (vm.TickIndex < _pausedAt) _pausedAt = -1;
        // 被弾や詰みクイックで止まっている間。_clockを計り直さないと再開したときに止まっていた時間の分だけ一気に進む
        if (_wall.Elapsed.TotalMilliseconds < _resumeAtMs)
        {
            _clock.Restart();
            return;
        }
        if (vm.TickIndex >= vm.SeekMax)
        {
            // ループの戻り先は再生開始点（先頭か被弾の瞬間）
            if (string.Equals(vm.Loop, "on", StringComparison.Ordinal))
            {
                vm.TickIndex = vm.StartIndex();
                _carry = 0.0;
                _clock.Restart();
                _pausedAt = -1;
                return;
            }
            vm.Playing = false;
            _clock.Restart();
            return;
        }
        double ms = _clock.Elapsed.TotalMilliseconds;
        _clock.Restart();
        double per = vm.TickMs;
        if (per <= 0) return;
        _carry += ms / per;
        int steps = (int)_carry;
        // 0tickの回も記録する（呼ばれなかった回と区別するため）
        Data.PlaybackTrace.Beat1(steps, vm.TickIndex, vm.Speed);
        if (steps <= 0) return;
        _carry -= steps;
        if (steps > MaxCatchUp) { steps = MaxCatchUp; _carry = 0.0; }

        // 進む範囲に止めるtickがあればそこで止める（一度に何tickも進むと通り過ぎるため範囲で見る）
        int to = Math.Min(vm.TickIndex + steps, vm.SeekMax);
        int holdAt = -1;
        for (int t = vm.TickIndex + 1; t <= to; t++)
        {
            // 止めたtickを除かないと再開できない
            if (t == _pausedAt) continue;
            if (HoldHere(vm, t)) { holdAt = t; break; }
        }
        if (holdAt >= 0)
        {
            vm.StepBy(holdAt - vm.TickIndex);
            _pausedAt = holdAt;
            _resumeAtMs = _wall.Elapsed.TotalMilliseconds + HoldMs;
            _carry = 0.0;
            return;
        }

        vm.StepBy(steps);
        // UIスレッドが空くまでの時間を記録する。呼び出しの間隔との差が大きければ画面への表示を待っている
        var t0 = System.Diagnostics.Stopwatch.StartNew();
        Dispatcher.UIThread.Post(() => Data.PlaybackTrace.NoteUi(t0.Elapsed.TotalMilliseconds),
                                 DispatcherPriority.Background);
    }

    private static readonly double PollMs = PollMsAsked();

    /// <summary>時計の間隔（ミリ秒）を決める。環境変数<c>TH09_POLL_MS</c>（0.5〜16）があればそれを使う。</summary>
    private static double PollMsAsked()
    {
        var v = Environment.GetEnvironmentVariable("TH09_POLL_MS");
        return double.TryParse(v, System.Globalization.NumberStyles.Float,
                               System.Globalization.CultureInfo.InvariantCulture, out var ms)
               && ms >= 0.5 && ms <= 16.0 ? ms : DefaultPollMs;
    }

    /// <summary>時計の間隔の既定値（ミリ秒）。1tickの16.7msより十分短くする。</summary>
    internal const double DefaultPollMs = 4.0;

    private void BeginFineTimer()
    {
        if (_fineTimer) return;
        _fineTimer = true;
        Data.TimerResolution.Begin();
    }

    private void EndFineTimer()
    {
        if (!_fineTimer) return;
        _fineTimer = false;
        Data.TimerResolution.End();
    }

    // 1回に進めるtickの上限。描画が詰まった後などに大きく飛ぶと目で追えないため
    private const int MaxCatchUp = 8;

    // 前回のAdvanceからの経過時間
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    // 1tickに満たない端数
    private double _carry;

    // 被弾や詰みクイックで再生を止める時間（ミリ秒）。盤面を見るための時間なので再生速度では変えない
    public const double HoldMs = 700;
    // 直前に止めたtick。-1 = なし
    private int _pausedAt = -1;
    // 止めた再生を再開する時刻を測る時計。_clockは毎回計り直すので使えない
    private readonly System.Diagnostics.Stopwatch _wall = System.Diagnostics.Stopwatch.StartNew();
    private double _resumeAtMs;

    /// <summary>再生を一時停止するtickかどうか。</summary>
    /// <remarks>
    /// 止めるのは被弾・詰みクイックの起点（<see cref="HitWindowViewModel.Events"/>）とクイックのカードアタック。
    /// 通常のカードアタックとスペルポイントによるものは回数が多く再生が進まなくなるので止めない。
    /// </remarks>
    private static bool HoldHere(HitWindowViewModel vm, int tick)
    {
        foreach (var e in vm.Events)
            if (e.Index == tick) return true;
        var w = vm.Window;
        if (w is null) return false;
        foreach (var a in CardEvents.For(w).Cards())
            if (a.Index == tick && a.Source == CardSource.Quick) return true;
        return false;
    }

    private void OnKeyDownPreview(object? sender, KeyEventArgs e)
    {
        var vm = Vm;
        if (vm is null) return;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.Left: vm.StepBy(shift ? -10 : -1); break;
            case Key.Right: vm.StepBy(shift ? 10 : 1); break;
            case Key.Space: vm.Playing = !vm.Playing; break;
            case Key.Escape: vm.StopPlayCommand.Execute(null); break;
            case Key.Home: vm.TickIndex = 0; break;
            case Key.H: vm.GoHitCommand.Execute(null); break;
            // テンキーと通常のキーの両方を受ける
            case Key.OemMinus or Key.Subtract: vm.SpeedBump(-1); break;
            case Key.OemPlus or Key.Add: vm.SpeedBump(1); break;
            default: return;
        }
        e.Handled = true;
    }
}
