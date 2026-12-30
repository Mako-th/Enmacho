using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using W = TH09.Generated.TickWords;

namespace TH09.BusHost;

/// <summary><c>th09_inject.exe</c>を実行できなかった（ファイルがない・起動できない・時間内に終わらない）。</summary>
public sealed class InjectorException : Exception
{
    /// <param name="message">失敗の理由。そのままログに出せる文にする。</param>
    public InjectorException(string message) : base(message) { }

    public InjectorException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>ゲームの中のフックの状態。<c>th09_inject.exe</c>の出力から読み取る。</summary>
/// <remarks>出力になかった項目は<c>null</c>になる。DLLがまだゲームに読み込まれていないときは<c>State</c>から<c>Ticks</c>までがすべて<c>null</c>。</remarks>
/// <param name="State"><c>hook_state</c>。値は<c>TickWords.HookStates</c>。</param>
/// <param name="Error"><c>last_error</c>。値は<c>tickbus.h</c>の<c>TICKBUS_ERR_*</c>で、0 = エラーなし。</param>
/// <param name="ErrorName"><c>th09_inject.exe</c>が<c>last_error : 2 (signature mismatch …)</c>の括弧の中に出したエラーの説明。</param>
/// <param name="Mapped">DLLがTick Busの共有メモリを開けているか。</param>
/// <param name="Ticks">フックが呼ばれた回数の下位19ビット。</param>
/// <param name="Raw">出力の全文。接続できない理由の判定と原因の調査に使う。</param>
/// <param name="OtherBuild">ゲームに読み込まれているDLLが手元のDLLと違うバージョンか（<c>dll_mismatch</c>）。</param>
public sealed record HookStatus(uint? State, uint? Error, string? ErrorName,
                                bool? Mapped, uint? Ticks, string Raw, bool OtherBuild = false)
{
    /// <summary>フックがRUNNINGで、Tick Busも開けているか。ARMEDは取り付け済みでも記録を書かずtickが届かないので<c>false</c>。</summary>
    public bool Running => State == W.HookStates.Running && Mapped == true;

    public string ErrorText()
        => Error is null ? "?"
           : Error.Value.ToString(CultureInfo.InvariantCulture)
             + (string.IsNullOrEmpty(ErrorName) ? "" : $"（{ErrorName}）");

    public override string ToString()
        => State is null
           ? "状態不明"
           : $"hook_state={W.HookStates.Text(State.Value)} / last_error={ErrorText()}"
             + $" / bus={(Mapped == true ? "mapped" : "not mapped")}";
}

/// <summary><see cref="InjectorControl.EnsureHookRunning"/>の結果。</summary>
/// <param name="Ok">フックがRUNNINGになってTick Busも開けたか。</param>
/// <param name="Detail">画面にそのまま出す説明。成功したときも注入したのか最初から動いていたのかを書く。</param>
/// <param name="Status">最後に読めた状態。1度も読めなければ<c>null</c>。</param>
/// <param name="Injected">今回の呼び出しでDLLを注入したか。</param>
public sealed record HookRun(bool Ok, string Detail, HookStatus? Status, bool Injected = false);

/// <summary><c>th09_inject.exe</c>を起動して、ゲームへのDLLの注入・フックの状態の取得・切り替えを行う。</summary>
/// <remarks>
/// 注入を別の32bitのexeに分けているのは64bitのアプリから32bitのゲームに注入すると32bitのkernel32の関数の場所を自分で調べることになるため。このクラスはexeを起動して出力を読む。
/// 注入する前に<see cref="TickBusHost"/>で共有メモリを作っておく。DLLは共有メモリを開くだけで作らない。共有メモリがないとフックがARMEDで始まりtickが届かない。
/// </remarks>
public static partial class InjectorControl
{
    /// <summary><c>th09_inject.exe</c>が終わるのを待つ上限（秒）。exeの中でもゲーム側のスレッドの終了を最大10秒待つのでそれより長くする。</summary>
    public const int TimeoutSeconds = 25;

    /// <summary><c>tickbus.h</c>の<c>TICKBUS_ERR_ALREADY</c>と同じ値。別のインスタンスが既に接続しているだけなので失敗とみなさない。</summary>
    private const uint ErrorAlready = 1u;

    /// <summary>手元と違うバージョンのDLLがゲームに読み込まれていて接続しないときの文。</summary>
    /// <remarks>DLLの関数は手元のファイルから求めた位置で呼ぶので違うDLLに対して呼ぶとゲームが落ちることがある。監視の画面はこの文と一致するかで表示を切り替える。</remarks>
    public const string OtherBuildDetail =
        "花映塚に別のバージョンのDLLが読み込まれています。花映塚を終了して起動し直してください。";

    /// <summary>ゲームが管理者として動いていて開けないときの文。監視の画面はこの文と一致するかで表示を切り替える。</summary>
    public const string AccessDeniedDetail =
        "花映塚が管理者として動いているため接続できません。花映塚を通常の権限で起動し直してください。";

    /// <summary>exeやDLLがないときの対処。ウイルス対策ソフトに隔離されていることが多い。</summary>
    private const string MissingFileAdvice =
        "配布版のzipを展開し直してください。ウイルス対策ソフトが隔離していれば、このフォルダを除外に追加してください。";

    /// <summary><c>th09_inject.exe</c>の出力の文字コード（cp932）。</summary>
    /// <remarks>出力のほとんどはASCIIだがDLLのパスに日本語が入ることがある。読めない文字は置き換えて、文字が読めないだけで注入を失敗にしない。</remarks>
    private static readonly Encoding OutputEncoding = MakeOutputEncoding();

    private static Encoding MakeOutputEncoding()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932, EncoderFallback.ReplacementFallback,
                                        DecoderFallback.ReplacementFallback);
        }
        catch (Exception) // cp932が使えない環境。日本語が読めなくなるだけなので続ける
        {
            return new UTF8Encoding(false);
        }
    }

    // ここからの正規表現はinject.cのprint_status()とmain()が出す書式に合わせてある
    //   `  hook_state : 2 (RUNNING)` / `  last_error : 0 (none)` /
    //   `  tick bus   : mapped` / `  ticks      : 12 (…)` / `result     : 1 (already …)`
    [GeneratedRegex(@"hook_state\s*:\s*(\d+)(?:\s*\(([^)]*)\))?", RegexOptions.CultureInvariant)]
    private static partial Regex StateRegex();

    [GeneratedRegex(@"last_error\s*:\s*(\d+)(?:\s*\(([^)]*)\))?", RegexOptions.CultureInvariant)]
    private static partial Regex ErrorRegex();

    [GeneratedRegex(@"tick bus\s*:\s*(mapped|not mapped)", RegexOptions.CultureInvariant)]
    private static partial Regex MappedRegex();

    [GeneratedRegex(@"ticks\s*:\s*(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex TicksRegex();

    [GeneratedRegex(@"dll_mismatch\s*:\s*1\b", RegexOptions.CultureInvariant)]
    private static partial Regex MismatchRegex();

    // inject.cのmain()が出すOpenProcessの失敗。5 = アクセス拒否
    [GeneratedRegex(@"OpenProcess failed \(error 5\)", RegexOptions.CultureInvariant)]
    private static partial Regex AccessDeniedRegex();

    [GeneratedRegex(@"DLL not found: ([^\r\n]+)", RegexOptions.CultureInvariant)]
    private static partial Regex MissingDllRegex();

    [GeneratedRegex(@"result\s*:\s*(\d+)(?:\s*\(([^)]*)\))?", RegexOptions.CultureInvariant)]
    private static partial Regex ResultRegex();

    // inject.cのprint_fast()の出力。`  fast_scan   : 7 (wait=1 present=1 sound=1)`
    [GeneratedRegex(@"fast_scan\s*:\s*(\d+)\s*\(([^)]*)\)", RegexOptions.CultureInvariant)]
    private static partial Regex FastScanRegex();

    /// <summary>フックの状態を取得する。DLLがまだゲームに読み込まれていなければ<c>State</c>が<c>null</c>になる。</summary>
    /// <param name="nativeDir"><c>native</c>フォルダ（<c>TH09.Settings.Paths.NativeDir</c>）。</param>
    /// <param name="pid">ゲームのプロセスの番号。</param>
    /// <exception cref="InjectorException">exeがない・起動できない・時間内に終わらない。</exception>
    public static HookStatus QueryStatus(string nativeDir, int pid)
        => ParseStatus(Run(nativeDir, ["--status", "--pid", Num(pid)]).Output);

    /// <summary>走査の間、フレームの待ち・画面の表示・音を飛ばせるようにする。または元に戻す。</summary>
    /// <remarks>
    /// 注入済みのDLL（<c>TickHookFastScan</c>）がゲームのプロセスの中で3か所の命令を書き換える。vpatchやHiganRToolが先に書き換えていれば、その上から書き換える。
    /// 書き換えただけでは何も飛ばさない。飛ばすのはcmd_fieldsの<c>NoWait</c>と<c>NoDraw</c>を送っている間だけで、それ以外は元の処理がそのまま動く。
    /// 変わるのはメモリの中だけなので、ゲームを閉じれば元に戻る。待ちの命令が知らない形なら何も書き換えずに失敗を返す。
    /// </remarks>
    /// <param name="nativeDir"><c>native</c>フォルダ（<c>TH09.Settings.Paths.NativeDir</c>）。</param>
    /// <param name="pid">ゲームのプロセスの番号。</param>
    /// <param name="fps">1秒あたりのフレーム数の上限。0なら上限なし。<c>null</c>なら元に戻す。</param>
    /// <returns>成功したかと、そのままログに出せる1行の説明。</returns>
    /// <exception cref="InjectorException">exeがない・起動できない・時間内に終わらない。</exception>
    public static (bool Ok, string Detail) SetFastScan(string nativeDir, int pid, int? fps)
    {
        var (code, output) = Run(nativeDir, fps is int limit
            ? ["--fast-on", "--fps", Num(limit), "--pid", Num(pid)]
            : ["--fast-off", "--pid", Num(pid)]);
        if (MismatchRegex().IsMatch(output)) return (false, OtherBuildDetail);
        var state = FastScanRegex().Match(output);
        string now = state.Success ? state.Groups[2].Value : "状態不明";
        if (code == 0 && state.Success)
        {
            return (true, fps is not int set ? "待ちと描画の処理を元に戻しました"
                : "待ちと描画の処理を引き受けました（" + now + "、上限" + (set > 0 ? Num(set) + "fps" : "なし") + "）");
        }
        var error = ErrorRegex().Match(output);
        return (false, (fps is null ? "待ちと描画の処理を元に戻せません" : "待ちと描画の処理を引き受けられません")
                       + "（" + now + " / last_error="
                       + (error.Success ? error.Groups[1].Value + " " + error.Groups[2].Value : "不明") + "）");
    }

    /// <summary>フックをRUNNINGにして、Tick Busも開かせる。</summary>
    /// <param name="seat">先に作った共有メモリ（<see cref="TickBusHost.EnsureHosted(Action{string}, bool)"/>の戻り値）。作る前に注入できないように引数で受け取る。</param>
    /// <param name="pid">ゲームのプロセスの番号。</param>
    /// <param name="nativeDir"><c>native</c>フォルダ（<c>TH09.Settings.Paths.NativeDir</c>）。</param>
    /// <remarks>
    /// 1. <c>--status</c>で状態を見る
    /// 2. フックがARMEDでもRUNNINGでもなければ<c>--attach</c>で注入する。これでRUNNINGになれば終わり
    /// 3. <c>--run</c>でRUNNINGにする。既にRUNNINGでも呼ぶ。座標リングを開くのは<c>--attach</c>と<c>--run</c>だけなので呼ばないと監視の途中で被弾窓をオンにしても1つも記録されない
    /// 4. <c>--status</c>で結果を見る
    /// ゲームの命令が想定と違えばDLLは何も書かずに失敗する。失敗しても何度でも呼び直せる。
    /// </remarks>
    public static HookRun EnsureHookRunning(BusSeat seat, int pid, string nativeDir)
    {
        ArgumentNullException.ThrowIfNull(seat);
        // 共有メモリがもうないかもしれない。このまま注入するとフックがARMEDで始まる
        ObjectDisposedException.ThrowIf(!seat.IsOpen, seat);

        HookStatus status;
        try
        {
            status = QueryStatus(nativeDir, pid);
        }
        catch (InjectorException exc)
        {
            return new HookRun(false, exc.Message, null);
        }
        if (Refusal(status.Raw) is { } refused) return new HookRun(false, refused, status);

        var wasRunning = status.Running;
        // DLLなし・IDLE・DETACHED・ERRORのどれか。既に取り付け済みでもDLLはALREADYを返すだけで何も壊さない
        if (status.State != W.HookStates.Armed && status.State != W.HookStates.Running)
        {
            int code;
            string output;
            try
            {
                (code, output) = Run(nativeDir, ["--attach", "--pid", Num(pid)]);
            }
            catch (InjectorException exc)
            {
                return new HookRun(false, exc.Message, status);
            }
            status = ParseStatus(output);
            if (status.Running) return new HookRun(true, $"注入しました（{status}）", status, Injected: true);
            if (Refusal(output) is { } why) return new HookRun(false, why, status);

            var result = ResultRegex().Match(output);
            uint? resultCode = result.Success
                ? uint.Parse(result.Groups[1].Value, CultureInfo.InvariantCulture) : null;
            if (code != 0 && resultCode is not null
                && resultCode != 0 && resultCode != ErrorAlready)
            {
                string name = result.Groups[2].Success ? result.Groups[2].Value : "";
                return new HookRun(false, "注入に失敗しました: "
                    + resultCode.Value.ToString(CultureInfo.InvariantCulture)
                    + (name.Length > 0 ? $"（{name}）" : ""), status);
            }
            if (code != 0 && resultCode is null)
                return new HookRun(false, "注入に失敗しました:" + Environment.NewLine + Indent(output),
                                   status);
        }

        // --runではDLLがTick Busと座標リングを開いてからRUNNINGになる
        try
        {
            Run(nativeDir, ["--run", "--pid", Num(pid)]);
            status = QueryStatus(nativeDir, pid);
        }
        catch (InjectorException exc)
        {
            return new HookRun(false, exc.Message, status);
        }
        return status.Running
            ? new HookRun(true, (wasRunning ? "既に稼働中" : "RUNNINGへ切り替えました") + $"（{status}）", status)
            : new HookRun(false, $"RUNNINGにできませんでした（{status}）", status);
    }

    /// <summary>接続できない理由を、利用者が次にすることの分かる文で返す。当てはまる理由がなければ<c>null</c>。</summary>
    private static string? Refusal(string output)
    {
        if (MismatchRegex().IsMatch(output)) return OtherBuildDetail;
        if (AccessDeniedRegex().IsMatch(output)) return AccessDeniedDetail;
        var dll = MissingDllRegex().Match(output);
        return dll.Success
            ? "tickフックのDLLがありません: " + dll.Groups[1].Value.Trim() + Environment.NewLine + "       " + MissingFileAdvice
            : null;
    }


    /// <summary>出力から状態を読む。読めなかった項目は<c>null</c>にする。0にするとDLLが読み込まれていないときも正常なIDLE（0）に見えてしまう。</summary>
    internal static HookStatus ParseStatus(string text)
    {
        var state = StateRegex().Match(text);
        var error = ErrorRegex().Match(text);
        var mapped = MappedRegex().Match(text);
        var ticks = TicksRegex().Match(text);
        return new HookStatus(
            state.Success ? uint.Parse(state.Groups[1].Value, CultureInfo.InvariantCulture) : null,
            error.Success ? uint.Parse(error.Groups[1].Value, CultureInfo.InvariantCulture) : null,
            error.Success && error.Groups[2].Success ? error.Groups[2].Value : null,
            mapped.Success ? mapped.Groups[1].Value == "mapped" : null,
            ticks.Success ? uint.Parse(ticks.Groups[1].Value, CultureInfo.InvariantCulture) : null,
            text.Trim(), MismatchRegex().IsMatch(text));
    }

    /// <summary><c>th09_inject.exe</c>を1回実行して、終了コードと出力（標準出力の後に標準エラーをつないだもの）を返す。</summary>
    private static (int Code, string Output) Run(string nativeDir, string[] args)
    {
        string exe = InjectorPaths.ExistingInjectorExe(nativeDir)
            ?? throw new InjectorException(
                $"{InjectorPaths.InjectorExeName}がありません: {InjectorPaths.InjectorExe(nativeDir)}"
                + Environment.NewLine
                + "       " + MissingFileAdvice);

        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = OutputEncoding,
            StandardErrorEncoding = OutputEncoding,
            WorkingDirectory = InjectorPaths.InjectorDir(nativeDir),
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);

        Process? proc;
        try
        {
            proc = Process.Start(info);
        }
        catch (Exception exc) when (exc is System.ComponentModel.Win32Exception
                                        or InvalidOperationException or IOException)
        {
            throw new InjectorException(
                $"{InjectorPaths.InjectorExeName}を起動できません: {exc.Message}", exc);
        }
        if (proc is null)
            throw new InjectorException($"{InjectorPaths.InjectorExeName}を起動できません（プロセスが返りませんでした）");

        using (proc)
        {
            // 終わるのを待つ前に読み始める。読まずに待つとパイプがいっぱいになったところでexeが止まる
            var outText = proc.StandardOutput.ReadToEndAsync();
            var errText = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(TimeoutSeconds * 1000))
            {
                // 時間切れのexeを残さない。終わらせるのはth09_inject.exeでゲームではない
                try { proc.Kill(entireProcessTree: true); }
                catch (Exception) { /* 既に終わっているか権限がない。止められなくても時間切れの例外は出す */ }
                throw new InjectorException(
                    $"{InjectorPaths.InjectorExeName}が{TimeoutSeconds}秒で終わりませんでした"
                    + $"（{string.Join(" ", args)}）");
            }
            // WaitForExit(ms)は出力の読み取りが終わるのを待たないのでもう1回待つ
            proc.WaitForExit();
            return (proc.ExitCode, outText.GetAwaiter().GetResult() + errText.GetAwaiter().GetResult());
        }
    }

    private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Indent(string text)
        => string.Join(Environment.NewLine,
                       text.Trim().Split('\n').Select(line => "       " + line.TrimEnd('\r')));
}
