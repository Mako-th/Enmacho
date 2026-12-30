using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia;

namespace TH09.Shell.Data;

/// <summary>被弾窓の再生がどう進んだかを記録してTSVファイルに書く。開発者版だけで動く。</summary>
/// <remarks>
/// 利用者のPCでだけ起きるカクつきを調べるために使う。次の2つが分かる。
/// 再生を進める処理が呼ばれた間隔: 16.7 msが並べば毎フレーム、33 msが並べば1フレームおき（見た目は30 fps）
/// 1回に進めたtickの数: 0と2が交互なら進み方にむらがある
/// 再生の邪魔をしないように再生中はメモリに溜めるだけにする。再生を止めたときと画面を離れたときにファイルに書く。書けなくても何もしない。
/// </remarks>
internal static class PlaybackTrace
{
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet =
        System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string name);

    /// <summary>計測ファイルのパス（<c>StateDir</c>からの相対パス）。</summary>
    public const string RelativePath = TH09.Settings.Paths.PerfDirName + "/playback.tsv";

    /// <summary>溜める回数の上限。超えたら古いものから捨てる。60 fpsなら約2分で上限になる。</summary>
    public const int Capacity = 8000;

    private record struct Beat(double AtMs, short Steps, int Tick, double Speed,
                               double UiMs, int Gc0, int Gc1, int Gc2);

    private static readonly Beat[] _ring = new Beat[Capacity];
    private static int _n;
    // 最後に記録した位置。NoteUiが後から時間を書き込む
    private static int _last = -1;
    private static readonly Stopwatch _clock = Stopwatch.StartNew();

    /// <summary>再生を1回進めたことを記録する。再生中に何度も呼ばれるのでメモリを割り当てない。</summary>
    public static void Beat1(int steps, int tick, double speed)
    {
        if (!BuildInfo.IsDev) return;
        int at = _n % Capacity;
        // 再生が止まった原因がガベージコレクションかを調べるために回数も残す
        _ring[at] = new Beat(_clock.Elapsed.TotalMilliseconds,
                             (short)Math.Clamp(steps, short.MinValue, short.MaxValue), tick, speed,
                             double.NaN,
                             GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
        _last = at;
        _n++;
    }

    /// <summary>UIスレッドの手が空くまでの時間を最後の記録に書き込む。</summary>
    /// <remarks>この時間が再生を進める処理の呼ばれた間隔と同じくらいならUIスレッドの処理に時間がかかっている。間隔のほうがずっと長ければ画面に表示されるのを待っている。</remarks>
    public static void NoteUi(double ms)
    {
        if (_last >= 0) _ring[_last].UiMs = ms;
    }

    // UIとは別のスレッドでも一定の間隔で時刻を記録する。こちらの間隔も飛んでいればプロセスかPC全体の問題で、規則正しければUIスレッドだけの問題と分かる
    private static readonly double[] _bg = new double[6000];
    private static int _bgN;
    private static System.Threading.Timer? _bgTimer;

    /// <summary>別のスレッドで時刻を記録する間隔（ミリ秒）。</summary>
    public const int BackgroundMs = 4;

    /// <summary>再生に使ったタイマーの種類（<see cref="FineClock.Kind"/>）。</summary>
    public static string ClockKind { get; set; } = "まだ再生していない";

    /// <summary>Windowsに要求したタイマーの分解能（ミリ秒）。</summary>
    private static uint Milliseconds1 => TimerResolution.Milliseconds;

    private static void StartBackground()
    {
        _bgN = 0;
        _bgTimer?.Dispose();
        _bgTimer = new System.Threading.Timer(_ =>
        {
            // いっぱいになったら記録をやめる。古いものを捨てるとUIスレッドの記録と時刻を対応させられなくなる
            int at = _bgN;
            if (at >= _bg.Length) return;
            _bg[at] = _clock.Elapsed.TotalMilliseconds;
            _bgN = at + 1;
        }, null, 0, BackgroundMs);
    }

    private static void StopBackground()
    {
        _bgTimer?.Dispose();
        _bgTimer = null;
    }

    public static void Reset()
    {
        if (!BuildInfo.IsDev) return;
        StartBackground();
        _n = 0;
        _last = -1;
        _clock.Restart();
    }

    /// <summary>計測ファイルに書き添える説明。描画の重さはウィンドウの大きさで変わるので画面が大きさなどを入れる。</summary>
    public static string Note { get; set; } = "";

    /// <summary>読み込まれている描画用のDLLの名前。ソフトウェア描画になっていないかを調べるために書く。</summary>
    private static string GraphicsName()
    {
        try
        {
            // Process.Modulesの一覧には漏れがあるので名前を1つずつ指定して調べる
            string[] want =
            [
                "av_libGLESv2.dll", "av_libEGL.dll", "libGLESv2.dll", "libEGL.dll",
                "opengl32.dll", "d3d11.dll", "d3d9.dll", "vulkan-1.dll", "libSkiaSharp.dll",
            ];
            var hit = new List<string>();
            foreach (var w in want)
                if (GetModuleHandleW(w) != IntPtr.Zero) hit.Add(w);
            return hit.Count == 0
                   ? "GPUのDLLが1つも入っていません"
                   : string.Join(", ", hit);
        }
        catch { return "分からない（引けなかった）"; }
    }

    /// <summary>計測ファイルの名前の末尾に付ける文字。空なら前の計測ファイルに上書きする。</summary>
    /// <remarks>前の計測と比べたいときに指定する。環境変数の<c>TH09_TRACE_SUFFIX</c>でも指定できる。</remarks>
    public static string Suffix { get; set; } =
        Environment.GetEnvironmentVariable("TH09_TRACE_SUFFIX")?.Trim() is { Length: > 0 } v
        && v.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 ? v : "";

    /// <summary>計測ファイルを書いて行数を返す。0 = 記録がないか書けなかった。</summary>
    public static int Dump()
    {
        if (!BuildInfo.IsDev || _n == 0) return 0;
        try
        {
            var name = Suffix.Length == 0 ? RelativePath
                                          : RelativePath.Replace(".tsv", "_" + Suffix + ".tsv");
            var path = TH09.Settings.Paths.Default.StatePath(name.Replace('/', Path.DirectorySeparatorChar));
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            int count = Math.Min(_n, Capacity);
            int from = _n <= Capacity ? 0 : _n % Capacity;

            var sb = new StringBuilder();
            sb.AppendLine("# 被弾窓の再生の進め方（いちばん新しい1回ぶん。上書き）");
            if (Note.Length > 0) sb.Append("# ").AppendLine(Note);
            // ソフトウェア描画ではウィンドウが広いほど1フレームが重くなる
            sb.Append("# 描く経路: ").Append(GraphicsName())
              .Append("  / 頼んだ経路: ").AppendLine(Program.RenderModeAsked);
            // 要求しただけでは分解能が変わらないことがあるのでWindowsの返事も書く
            sb.Append("# 細かいタイマ: 頼む=").Append(TimerResolution.Wanted)
              .Append(" / OSの返事=").Append(TimerResolution.LastResult == 0 ? "受け入れた" : "拒否された(" + TimerResolution.LastResult + ")")
              .Append(" / 頼んだ間隔=").Append(Milliseconds1).Append("ms")
              .Append(" / 電力スロットリングの除外=").Append(TimerResolution.ThrottleNote)
              .Append(" / 起動する側=").AppendLine(ClockKind);
            sb.AppendLine("# gap_msは前回からの実時間。16.7が並べば毎フレーム、"
                          + "33が並べば1フレームおき、まだらなら取りこぼし");
            sb.AppendLine("i\tat_ms\tgap_ms\tui_ms\tsteps\ttick\tspeed"
                          + "\tgc0\tgc1\tgc2");
            double prev = double.NaN;
            for (var k = 0; k < count; k++)
            {
                var b = _ring[(from + k) % Capacity];
                double gap = double.IsNaN(prev) ? 0 : b.AtMs - prev;
                prev = b.AtMs;
                sb.Append(k.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(b.AtMs.ToString("F2", CultureInfo.InvariantCulture)).Append('\t')
                  .Append(gap.ToString("F2", CultureInfo.InvariantCulture)).Append('\t')
                  .Append(double.IsNaN(b.UiMs) ? ""
                          : b.UiMs.ToString("F2", CultureInfo.InvariantCulture)).Append('\t')
                  .Append(b.Steps.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(b.Tick.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(b.Speed.ToString("F2", CultureInfo.InvariantCulture)).Append('\t')
                  .Append(b.Gc0.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(b.Gc1.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(b.Gc2.ToString(CultureInfo.InvariantCulture)).AppendLine();
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            DumpBackground(path);
            return count;
        }
        catch { return 0; }        // 計測の失敗でアプリを止めない
    }

    /// <summary>別のスレッドの記録を<c>_bg.tsv</c>で終わる名前のファイルに書く。書けなくても何もしない。</summary>
    private static void DumpBackground(string mainPath)
    {
        StopBackground();
        try
        {
            int n = Math.Min(_bgN, _bg.Length);
            if (n < 2) return;
            var sb = new StringBuilder();
            sb.AppendLine("# UIとは別のスレッドで鼓動させた時計（" + BackgroundMs + "ms間隔を頼んだ）");
            sb.AppendLine("# こちらも飛んでいればプロセス/機械全体 / 規則正しければUIスレッドだけが待ち");
            sb.AppendLine("k	at_ms	gap_ms");
            for (var k = 1; k < n; k++)
                sb.Append(k.ToString(CultureInfo.InvariantCulture)).Append('	')
                  .Append(_bg[k].ToString("F2", CultureInfo.InvariantCulture)).Append('	')
                  .Append((_bg[k] - _bg[k - 1]).ToString("F2", CultureInfo.InvariantCulture))
                  .AppendLine();
            File.WriteAllText(mainPath.Replace(".tsv", "_bg.tsv"), sb.ToString(),
                              new UTF8Encoding(false));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
