using System.Collections.Frozen;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.Sqlite;
using TH09.Layer0;
using TH09.Record.Generated;

using ScanItems = TH09.Generated.DbColumns.ReplayScanItems;

namespace TH09.Record;

/// <summary>捕捉1回（<see cref="CaptureLoop.Run"/>）の結果。</summary>
/// <remarks>走査では<see cref="Status"/>と<see cref="Health"/>を<see cref="ScanLedger"/>が<c>replay_scan_items</c>に書く。</remarks>
public sealed class CaptureResult
{
    /// <summary>捕捉がまだ終わっていないことを表す最初の値。</summary>
    /// <remarks>最初の値を<c>timeout</c>にすると、捕捉の前にメニュー操作で失敗した回まで時間切れとして記録され、DBを見ても原因が分からなくなる。</remarks>
    public const string NotRun = CaptureStatus.NotRun;

    /// <summary>記録したマッチの番号。マッチが始まらなければ<c>null</c>。</summary>
    public long? SessionId { get; set; }

    /// <summary>終わり方。<see cref="CaptureStatus"/>の値のどれか。</summary>
    public string Status { get; set; } = NotRun;

    /// <summary>主リングから読む前に上書きされて失ったtickの数。</summary>
    public long GapCount { get; set; }

    /// <summary>監視の次の捕捉が最初に読むレコードの通し番号。<see cref="CaptureLoop.Options.ResumeSeq"/>に渡す。</summary>
    public uint? ResumeSeq { get; set; }

    /// <summary>tickの取得方法（<c>tick</c>）。読み取り元を作る前に終われば<c>null</c>。</summary>
    public string? SourceKind { get; set; }

    /// <summary>かかった秒数。</summary>
    public double Elapsed { get; set; }

    /// <summary>失敗の理由。</summary>
    public string? Error { get; set; }

    /// <summary>マッチの開始時に見つかったリプレイとの食い違い（<see cref="EarlyMismatchRule"/>）。</summary>
    public string? EarlyMismatch { get; set; }

    /// <summary>リザルト画面に着いた面の数（<see cref="StateMachine.ResultsReached"/>）。</summary>
    /// <remarks>短くても最後まで終わった回を<see cref="CaptureHealth.Problem"/>が見分けるのに使う。</remarks>
    public int ResultsReached { get; set; }

    /// <summary>記録の品質を表す数。鍵は<see cref="ScanLedger.HealthColumns"/>の列名。</summary>
    /// <remarks><see cref="Status"/>が<c>captured</c>でも中身が空のことがある。<see cref="CaptureHealth.Problem"/>がこの数で見つける。</remarks>
    public IReadOnlyDictionary<string, long?> Health { get; set; } =
        new Dictionary<string, long?>(StringComparer.Ordinal);
}

/// <summary>捕捉の終わり方。<c>replay_scan_items.status</c>に入る値。</summary>
public static class CaptureStatus
{
    /// <summary>捕捉がまだ終わっていない。</summary>
    public const string NotRun = "not-run";

    /// <summary>マッチを1つ記録して閉じた。</summary>
    public const string Captured = "captured";

    /// <summary>マッチの途中でゲームが終了した。</summary>
    public const string Disconnected = "disconnected";

    /// <summary>利用者が止めた。</summary>
    public const string Interrupted = "interrupted";

    /// <summary>制限時間（<see cref="CaptureLoop.Options.Timeout"/>）を過ぎた。</summary>
    public const string Timeout = "timeout";

    /// <summary>再生を始める準備ができなかった（フックが入っていない、メニューの選ぶ場所にリプレイがない、replayフォルダが分からない）。<c>TH09.Drive</c>が付ける。</summary>
    public const string SetupFailed = "setup-failed";

    /// <summary>メニュー操作に失敗した。<c>TH09.Drive</c>が付ける。</summary>
    public const string MenuFailed = "menu-failed";

    /// <summary>それ以外の失敗。</summary>
    public const string Error = "error";

    /// <summary>終わり方ごとの、マッチを閉じるときに書くstatus。</summary>
    /// <remarks><c>Reason</c>は閉じる時点で終わっていない<c>stages</c>と<c>rounds</c>に書く。<c>SessionStatus</c>は<c>sessions</c>に書く。</remarks>
    public static readonly FrozenDictionary<string, (string Reason, string SessionStatus)> SessionClose =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            [Captured] = ("aborted", "completed"),
            [Disconnected] = ("disconnected", "disconnected"),
            [Interrupted] = ("stopped", "stopped"),
            [Timeout] = ("timeout", "timeout"),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary><see cref="SessionClose"/>にない終わり方（<c>error</c>など）で書くstatus。</summary>
    public static readonly (string Reason, string SessionStatus) Fallback = ("aborted", "aborted");

    /// <summary>その終わり方で書くstatus。</summary>
    /// <remarks>表にない値でも例外を出さない。例外を出すと失敗したマッチが<c>status='running'</c>のまま残る。</remarks>
    public static (string Reason, string SessionStatus) CloseFor(string status) =>
        SessionClose.TryGetValue(status, out var v) ? v : Fallback;
}

/// <summary>捕捉の例外を<c>replay_scan_items.status</c>の値に変える。</summary>
/// <remarks><c>setup-failed</c>と<c>menu-failed</c>になる例外は<c>TH09.Drive</c>にあるのでこの型では判定できない。<c>TH09.Drive</c>の<c>AutoPlay.StatusOf</c>が先に判定し、残りをこの型に渡す。</remarks>
public static class FailureStatus
{
    public static string Of(Exception exc) =>
        exc is OperationCanceledException ? CaptureStatus.Interrupted : CaptureStatus.Error;
}

/// <summary>マッチの最初のtickをリプレイの内容と比べ、別のリプレイを再生していないか調べる。</summary>
/// <remarks>
/// 難易度と1Pのキャラは最初のtickで決まるので最後まで再生しなくても間違いに気づける。
/// 食い違いを見つけても捕捉は止めない。誤検出で記録を失わないため結果とログに残して利用者に任せる。
/// </remarks>
public static class EarlyMismatchRule
{
    /// <summary>食い違いの説明。なければ<c>null</c>。</summary>
    /// <param name="s">マッチの最初のtick。</param>
    /// <param name="decoded">リプレイの<c>decoded_json</c>を<see cref="ReplayStages.Parse"/>で読んだもの。</param>
    public static string? Of(Snapshot s, CanonJson.Node decoded)
    {
        var bad = new List<string>();
        var difficulty = Member(decoded, "difficulty");
        if (difficulty is not null && !SameNumber(s.Difficulty, difficulty))
        {
            bad.Add("難易度 実測=" + MonitorRules.Name(RecordLabels.Difficulties, s.Difficulty)
                    + " / リプレイ=" + DifficultyName(difficulty));
        }
        var p1 = Member(decoded, "p1_char");
        if (p1 is not null && !SameNumber(s.P1Character, p1))
            bad.Add("1Pキャラ 実測=" + MonitorRules.Char(s.P1Character) + " / リプレイ=" + CharName(p1));
        return bad.Count > 0 ? string.Join(" / ", bad) : null;
    }

    /// <summary>項目の値。項目がないか値が<c>null</c>なら<c>null</c>。</summary>
    private static CanonJson.Node? Member(CanonJson.Node decoded, string name) =>
        decoded.Members.TryGetValue(name, out var v) && v.Kind != CanonJson.Kind.Null ? v : null;

    /// <summary>tickの値とリプレイの値が等しいか。</summary>
    /// <remarks>真偽値は1と0として比べる。整数でない値と64bitに収まらない整数は等しくないとみなす。</remarks>
    private static bool SameNumber(long got, CanonJson.Node want) => want.Kind switch
    {
        CanonJson.Kind.Bool => got == (want.Bool ? 1 : 0),
        CanonJson.Kind.Int => long.TryParse(want.Text, NumberStyles.Integer,
                                            CultureInfo.InvariantCulture, out var n) && n == got,
        _ => false,
    };

    /// <summary>難易度の名前。表にない値は<c>Unknown(値)</c>。</summary>
    /// <remarks>64bitに収まらない整数はJSONに書かれた文字のまま出す。</remarks>
    private static string DifficultyName(CanonJson.Node v) =>
        v.Kind == CanonJson.Kind.Int
        && long.TryParse(v.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? MonitorRules.Name(RecordLabels.Difficulties, n)
            : "Unknown(" + PyText(v) + ")";

    private static string CharName(CanonJson.Node v) =>
        v.Kind == CanonJson.Kind.Int
        && long.TryParse(v.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? MonitorRules.Char(n)
            : "Unknown(" + PyText(v) + ")";

    /// <summary><c>Unknown(…)</c>の中に入れる文字。小数・配列・オブジェクトなら例外を出す。</summary>
    private static string PyText(CanonJson.Node v) => v.Kind switch
    {
        CanonJson.Kind.Bool => v.Bool ? "True" : "False",
        CanonJson.Kind.Int => v.Text,
        CanonJson.Kind.String => v.Text,
        _ => throw new InvalidDataException(
            "difficulty / p1_charが整数でも文字列でもない: " + CanonJson.Canon(v)),
    };
}

/// <summary><c>captured</c>で終わったのに記録の中身がない回を見つける。</summary>
/// <remarks>フックや座標リングの準備に失敗しても例外が出ず、空の記録が残ることがある。</remarks>
public static class CaptureHealth
{
    /// <summary>1面あたりのtick数の下限。これより少なければ中身が欠けているとみなす。</summary>
    /// <remarks>
    /// ゲームの時間で20秒。9面を通したリプレイの1面あたりのtick数の1/6にあたる。
    /// 倍速で再生してもゲームの1tickにつき1レコードが書かれるのでtick数は変わらない。
    /// </remarks>
    public const int MinTicksPerStage = 1200;

    /// <summary>Layer 0に書いた量を<see cref="CaptureResult.Health"/>の形で返す。書き手がないか数を読めなければ空。</summary>
    /// <remarks><c>VerifyChecked</c>は<c>replay_scan_items</c>に列がないので入れない。</remarks>
    public static Dictionary<string, long?> Layer0Health(Layer0Writer? writer)
    {
        var health = new Dictionary<string, long?>(StringComparer.Ordinal);
        if (writer is null) return health;
        try
        {
            var s = writer.GetStats();
            health[ScanItems.Layer0Segments] = s.Segments;
            health[ScanItems.Layer0Ticks] = s.Ticks;
            health[ScanItems.Layer0Bytes] = s.Bytes;
            health[ScanItems.Layer0Lost] = s.Lost;
            health[ScanItems.Layer0Torn] = s.Torn;
            health[ScanItems.Layer0VerifyFailures] = s.VerifyFailures;
        }
        catch (Exception)
        {
            return new Dictionary<string, long?>(StringComparer.Ordinal);
        }
        return health;
    }

    public static Dictionary<string, long?> Merge(IReadOnlyDictionary<string, long?> layer0,
                                                 IReadOnlyDictionary<string, long?> hit)
    {
        var all = new Dictionary<string, long?>(layer0, StringComparer.Ordinal);
        foreach (var (k, v) in hit) all[k] = v;
        return all;
    }

    /// <summary>読み取りが間に合わず被弾窓の一部を失った回か。</summary>
    /// <remarks>失ったtickがあるだけでは<c>true</c>にしない。マッチの最後の数tickがまだ書かれていないときも失ったtickに数えるため。座標リングが上書きされるまでの残りtick数が0以下になった回だけを<c>true</c>にする。</remarks>
    public static bool HitWindowsOverrun(CaptureResult result)
        => Get(result.Health, ScanItems.HitWindowLostTicks) is > 0
           && Get(result.Health, ScanItems.HitWindowMinSlack) is <= 0;

    /// <summary><c>captured</c>で終わったのに中身が欠けている理由。問題がなければ<c>null</c>。</summary>
    /// <param name="result">マッチを閉じた後の結果。</param>
    /// <param name="stageCount">リプレイの面の数（<see cref="ReplayStages.P1Stages(string?)"/>の数）。</param>
    /// <remarks>
    /// 次の順に調べ、最初に当てはまった理由を返す。
    /// 1. Layer 0に1tickも入っていない
    /// 2. Layer 0のtickが面の数に対して少ない（<see cref="MinTicksPerStage"/>）
    /// 3. Layer 0か被弾窓を、書いた直後に読み戻せなかった
    /// 4. DLLが座標リングに1tickも書いていない
    /// 5. 被弾窓の起点があったのに被弾窓が1本も保存されていない
    /// 被弾窓が0本というだけでは問題にしない。被弾もクイックもない回も0本になる。
    /// 数がない項目は調べない。Layer 0や被弾窓を使わない設定を異常とみなさないため。
    /// </remarks>
    public static string? Problem(CaptureResult result, int stageCount)
    {
        var h = result.Health;
        long stages = Math.Max(1, stageCount);
        if (Get(h, ScanItems.Layer0Ticks) is long ticks)
        {
            if (ticks == 0)
                return "Layer 0に1tickも入っていない（生レコードが来ていない）";
            long floor = MinTicksPerStage * stages;
            // 全部の面でリザルト画面に着いていれば短くても最後まで終わっている
            bool finished = result.ResultsReached >= stages;
            if (ticks < floor && !finished)
            {
                return string.Format(CultureInfo.InvariantCulture,
                    "Layer 0のtickが少なすぎる（{0}tick / {1}面。下限{2}）", ticks, stages, floor);
            }
        }
        foreach (var (key, what) in new[]
                 {
                     (ScanItems.Layer0VerifyFailures, "Layer 0のセグメント"),
                     (ScanItems.HitWindowVerifyFailures, "被弾窓"),
                 })
        {
            if (Get(h, key) is long n && n != 0)
            {
                return string.Format(CultureInfo.InvariantCulture,
                    "{0}を{1}本、書いた直後に読み戻せなかった", what, n);
            }
        }
        if (Get(h, ScanItems.CoordTicks) is long coord && coord == 0)
        {
            return "座標リングにDLLが1tickも書いていない"
                 + "（フック未注入か、注入より後に座標リングを作った）";
        }
        if (Get(h, ScanItems.HitsSeen) is long hits && hits > 0
            && (Get(h, ScanItems.HitWindows) ?? 0) == 0)
        {
            // 起点には被弾のほかにクイックも含まれるので内訳を出す
            return string.Format(CultureInfo.InvariantCulture,
                "被弾窓の起点を{0}件（うちクイック{1}件）検出したのに被弾窓が1本も保存されていない",
                hits, Quicks(h));
        }
        return null;
    }

    /// <summary>品質の数を1つ取る。<c>null</c>は分からないという意味で、0とは区別する。</summary>
    private static long? Get(IReadOnlyDictionary<string, long?> h, string key) =>
        h.TryGetValue(key, out var v) ? v : null;

    /// <summary>クイックの起点の数。列がなければ<c>—</c>、値が<c>NULL</c>なら<c>None</c>。</summary>
    private static string Quicks(IReadOnlyDictionary<string, long?> h) =>
        h.TryGetValue(ScanItems.QuicksSeen, out var v)
            ? v?.ToString(CultureInfo.InvariantCulture) ?? "None"
            : "—";
}

/// <summary>マッチが始まるのを待ち、1つだけ本体DBとLayer 0に記録する。走査と監視の両方が使う。</summary>
/// <remarks>
/// ゲームの起動・終了・入力はしない。共有メモリも開かず、<see cref="Options.MakeSource"/>が返す読み取り元を使う。
/// マッチを閉じるのは<see cref="Run"/>の<c>finally</c>だけ。どの終わり方でも<c>sessions.status</c>を<c>running</c>のまま残さないため。
/// tickはLayer 0、被弾窓の順に渡し、逆の順に閉じる。被弾窓はLayer 0と同じ接続に書くのでLayer 0を先に閉じると残りを書けない。
/// 品質の数は両方の記録を終えてから読む。最後のセグメントと書き出しを待つ被弾窓は終えるときに書かれる。
/// tickフックを失ったらその捕捉を失敗にする。ゲームのメモリを直接読む方法には切り替えない。
/// </remarks>
public static class CaptureLoop
{
    /// <summary>走査で作ったマッチの<c>sessions.logger_version</c>。監視は<see cref="Options.SessionLoggerVersion"/>で別の値を渡す。</summary>
    public const string LoggerVersion = "replay-scan-v1";

    /// <summary>新しいプレイの始まりに見えるtick（<see cref="NewGameRule"/>）が何回続いたらマッチを始めるか。</summary>
    /// <remarks>始めると決めるまでに読んだtickも記録に入る（<see cref="Layer0Writer.BeginSession"/>）。</remarks>
    public const int NewGameStreak = 3;

    /// <summary>Layer 0にtickを渡す行き先の名前。</summary>
    public const string Layer0SinkName = "layer0";

    /// <summary>1回読んだ後に待つ秒数。</summary>
    /// <remarks>待つ間のtickはリングに残る。倍速では16ミリ秒の間に数十tick進むので短くしてある。</remarks>
    public const double PollSleepSeconds = 0.002;

    /// <summary>値を読めない状態が続くときに待つ秒数。</summary>
    public const double UnavailableSleepSeconds = 0.1;

    /// <summary>ゲームが終了した後、読み取り元を作り直すまで待つ秒数。</summary>
    public const double AbsentSleepSeconds = 1.0;

    /// <summary>捕捉1回の設定。</summary>
    /// <param name="Conn">本体DB。</param>
    /// <param name="MakeSource">読み取り元を作る。<see cref="LiveTickSource.Start"/>は<see cref="Run"/>が呼ぶ。マッチが始まる前にゲームが終了したら読み取り元を閉じてもう一度呼ぶ。例外を出すとその捕捉は失敗になる。</param>
    /// <param name="Timeout">制限時間（秒）。</param>
    /// <param name="IdleClose">値を読めない状態が何秒続いたらマッチを閉じるか。0なら最初に読めなかったときに閉じる。<paramref name="AtTitleOrMenu"/>を渡したら使わない。</param>
    /// <param name="OpenArchive">Layer 0の書き手を開く。渡さないか<c>null</c>を返すとLayer 0には記録しない。書き手は捕捉1回ごとに開いて閉じる。使い回すと途中で異常終了したときに書きかけのセグメントが残る。</param>
    /// <param name="Windows">被弾窓の記録。<c>null</c>なら取らない。座標リングはプロセスに1つなので呼び出し側が作って使い回す。</param>
    /// <param name="Decoded">再生しているはずのリプレイの<c>decoded_json</c>。渡すと<see cref="EarlyMismatchRule"/>で比べる。</param>
    /// <param name="ShouldStop"><c>true</c>を返すとマッチを閉じる。走査の自動再生が、再生が終わったことを知らせるのに使う。渡さないと<paramref name="IdleClose"/>の秒数が過ぎるまで終わりが分からない。読み始めてから繰り返し呼ぶ。マッチが始まるまでは<c>true</c>でも閉じない。</param>
    /// <param name="SkipSession">
    /// 始まったプレイを記録しないならその理由、記録するなら<c>null</c>を返す。監視だけが渡す。
    /// 引数は判定するtickとそのtickの<c>global_state</c>。呼ぶときにはゲームが先へ進んでいるのでゲームのメモリではなくこの値で判定する。
    /// 設定ファイルを読むのでマッチを始める直前にだけ呼ぶ。理由はログに出さない。知らせるのは渡した側の役目。
    /// </param>
    /// <param name="AtTitleOrMenu">
    /// ゲームがタイトルかメニューに戻ったかどうかを返す関数。監視だけが渡す。
    /// 渡すと値を読めないときに時間では閉じない。閉じるのはタイトルかメニューに戻ったときとゲームが終了したときになる。面の切り替え中も値を読めないので時間で閉じると1回のプレイが面ごとに分かれてしまう。
    /// 分からないときは<c>false</c>を返す。メニューを読めないからといって<c>null</c>を渡すと時間で閉じるようになる。
    /// 渡したときは再戦（<see cref="RestartRule"/>）と読めない間に始まった別のプレイ（<see cref="SamePlayRule"/>）でもマッチを区切る。
    /// </param>
    /// <param name="Announce">リプレイの再生を始めるように求める行をログに出すか。手で再生するときに使う。</param>
    /// <param name="Cancel">利用者が止めた合図。<c>interrupted</c>で終わる。</param>
    /// <param name="Log">ログの出力先。</param>
    /// <param name="Idle">1回読んだ後の待ち。<c>null</c>なら<see cref="PollSleepSeconds"/>秒待つ。走査はもっと短く待つ関数を渡す。</param>
    /// <param name="ResumeSeq">前の捕捉の<see cref="CaptureResult.ResumeSeq"/>。最初の読み取り元はこの番号から読み、次のマッチの先頭のtickを落とさない。</param>
    public sealed record Options(
        SqliteConnection Conn,
        Func<LiveTickSource> MakeSource,
        double Timeout,
        double IdleClose = 2.0,
        Func<Layer0Writer?>? OpenArchive = null,
        HitWindows? Windows = null,
        CanonJson.Node? Decoded = null,
        Func<bool>? ShouldStop = null,
        Func<Snapshot, uint, string?>? SkipSession = null,
        Func<bool>? AtTitleOrMenu = null,
        bool Announce = true,
        CancellationToken Cancel = default,
        Action<string>? Log = null,
        Action? Idle = null,
        string SessionLoggerVersion = LoggerVersion,
        uint? ResumeSeq = null);

    /// <summary>マッチを1つ捕捉する。</summary>
    /// <remarks>予期しない例外はマッチを閉じてから呼び出し側へ出す。そのときのstatusは呼び出し側が<see cref="FailureStatus"/>で決める。</remarks>
    public static CaptureResult Run(Options o)
    {
        var result = new CaptureResult();
        var log = o.Log ?? (static _ => { });
        // nullなら何もしない被弾窓を使い、後の処理でnullを調べなくて済むようにする
        var hit = o.Windows ?? new HitWindows(null, log);
        var idle = o.Idle ?? (() => Sleep(PollSleepSeconds));

        LiveTickSource? source = null;
        Layer0Writer? writer = null;
        StateMachine? sm = null;
        long? sessionId = null;
        var started = Monotonic();
        double? unavailableSince = null;
        var candidate = 0;
        var broke = false;
        // 読めない状態から戻った直後のtickか。SamePlayRuleはこのtickだけで使う。毎tick使うとラウンドの間の普通の変化を別のプレイと間違えるおそれがある
        var backFromWait = false;
        var resumeSeq = o.ResumeSeq;
        // 記録しないと決めた再生の最後のtick。その続きではマッチを始めない
        Snapshot? rejected = null;
        uint? rejectedSeq = null;
        // 監視ではReadの中で区切りを判定する。次のマッチのtickをこのマッチのLayer 0と被弾窓に入れないため
        var monitor = o.AtTitleOrMenu is not null;
        Snapshot? seen = null;
        string? cutWhy = null;
        bool Cut(Snapshot s, uint seq)
        {
            // 読めない間に別のプレイが始まっていたら区切る。タイトルに戻ったことを見逃しても2つのプレイが1つのマッチに混ざらない
            var why = RestartRule.Restarted(seen, s) is { } again ? again + "が始まりました。"
                : backFromWait && SamePlayRule.Broken(seen, s) is { } changed
                    ? "別のプレイが始まったようです（" + changed + "）。"
                    : null;
            backFromWait = false;
            if (why is null)
            {
                seen = s;
                return false;
            }
            cutWhy = why;
            return true;
        }
        Func<Snapshot, uint, bool>? cut = monitor ? Cut : null;

        try
        {
            writer = o.OpenArchive?.Invoke();
            while (Monotonic() - started < o.Timeout)
            {
                if (o.Cancel.IsCancellationRequested)
                {
                    result.Status = CaptureStatus.Interrupted;
                    broke = true;
                    break;
                }
                // 読み始めたらマッチが始まる前から呼ぶ。走査は最初に呼ばれたときに全速にする
                if (source is not null && o.ShouldStop is { } shouldStop && shouldStop() && sessionId is not null)
                {
                    result.Status = CaptureStatus.Captured;
                    broke = true;
                    break;
                }
                if (source is null)
                {
                    source = o.MakeSource();
                    source.Start(resumeSeq);
                    resumeSeq = null;
                    // Layer 0を先に登録する
                    AttachLayer0(source, writer);
                    hit.Attach(source, writer);
                    result.SourceKind = LiveTickSource.Kind;
                    log("取得経路: " + source.Status());
                    if (o.Announce) log("リプレイの再生を開始してください。");
                }
                try
                {
                    var snaps = source.Read(cut);
                    if (snaps.Count > 0) unavailableSince = null;
                    for (var i = 0; i < snaps.Count; i++)
                    {
                        var s = snaps[i];
                        if (sessionId is null)
                        {
                            if (rejected is not null)
                            {
                                if (SameRun(rejected, s))
                                {
                                    rejected = s;
                                    rejectedSeq = source.LastSeqs[i];
                                    continue;
                                }
                                rejected = null;
                            }
                            candidate = NewGameRule.IsNewGame(s) ? candidate + 1 : 0;
                            if (candidate < NewGameStreak) continue;
                            // 候補の回数を0に戻さないと次のtickでまた始まりとみなす
                            if (o.SkipSession is { } skip && skip(s, source.LastGlobalStates[i]) is not null)
                            {
                                candidate = 0;
                                // 同じ再生が続く間はもう一度聞かない。聞くたびに設定ファイルを読むため
                                rejected = s;
                                rejectedSeq = source.LastSeqs[i];
                                continue;
                            }
                            // 走査ではためてあるtickを捨てない。Layer 1がラウンドの範囲を先頭のtickから数えるため
                            if (monitor) DropBeforeRewind(writer, hit, source.LastSeqs[i], rejectedSeq);
                            sessionId = OpenSession(o.Conn, hit, writer, s, o.Decoded, result, log,
                                                    o.SessionLoggerVersion);
                            sm = new StateMachine(o.Conn, sessionId.Value) { Warn = log };
                        }
                        sm!.Process(s);
                    }
                    if (source.CutAt is { } at)
                    {
                        // 次のマッチは呼び出し側が新しい捕捉で記録する
                        if (sessionId is not null)
                        {
                            log(cutWhy + "ここまでを1本として閉じます。");
                            result.Status = CaptureStatus.Captured;
                            result.ResumeSeq = at;
                            broke = true;
                            break;
                        }
                        // マッチを始める前なら閉じる物がないので区切らずに続きを読む
                        source.Resume();
                        seen = null;
                    }
                    idle();
                }
                catch (TickHookLostException exc)
                {
                    // ほかの取得方法に切り替えても正しい記録にならないのでこの捕捉を失敗にする
                    log("警告: " + exc.Message
                        + "ポーリングへは降格しません（この1本を失敗として返します）。");
                    result.Status = FailureStatus.Of(exc);
                    result.Error = exc.GetType().Name + ": " + exc.Message;
                    broke = true;
                    break;
                }
                catch (SnapshotUnavailableException)
                {
                    // 生きているか分からないとき（null）は生きているとみなす。動いているゲームを終了したと誤って扱わないため
                    if (source.GameAlive is not { } alive || alive())
                    {
                        unavailableSince ??= Monotonic();
                        if (sessionId is not null && CloseWhileUnavailable(o, unavailableSince.Value))
                        {
                            result.Status = CaptureStatus.Captured;
                            // 次の捕捉は今の位置から読む。手前に戻って読むと、すぐに抜けたプレイの始まりをもう1つのマッチとして記録してしまう
                            if (monitor) result.ResumeSeq = source.Ring.NextIndex;
                            broke = true;
                            break;
                        }
                        // 次に読めたtickが同じプレイの続きかをCutで調べる
                        if (sessionId is not null) backFromWait = true;
                        else rejected = null;
                        Sleep(UnavailableSleepSeconds);
                        continue;
                    }
                    if (sessionId is not null)
                    {
                        result.Status = CaptureStatus.Disconnected;
                        broke = true;
                        break;
                    }
                    // マッチが始まる前にゲームが終了した。読み取り元を閉じ、次の周回でMakeSourceに作り直させる
                    source.Dispose();
                    source = null;
                    Sleep(AbsentSleepSeconds);
                }
            }
            if (!broke)
            {
                // breakで抜けていないので制限時間を過ぎている
                result.Status = CaptureStatus.Timeout;
            }
        }
        finally
        {
            // HiganRToolのゲームの監視では読み取り元が巻き戻しに備えて最後の数十tickを残している。閉じる前に記録する。ほかではDrainは何も返さない
            if (source is not null)
            {
                try
                {
                    var rest = source.Drain();
                    if (sm is not null)
                        foreach (var s in rest) sm.Process(s);
                }
                catch (Exception exc)
                {
                    log("警告: 留めていたtickを流せませんでした: " + exc.GetType().Name + ": " + exc.Message);
                }
            }
            if (sm is not null) result.ResultsReached = sm.ResultsReached;
            if (sessionId is not null && sm is not null)
            {
                var (reason, sessionStatus) = CaptureStatus.CloseFor(result.Status);
                try
                {
                    sm.Close(sm.Prev, reason, wallFallback: LiveTickSource.NowIso());
                    CloseSession(o.Conn, sessionId.Value, sessionStatus);
                    // アプリ本体は記録中かどうかをログの行で判断するので閉じ終わったことを出す
                    log(MonitorLines.SessionClosed(sessionId.Value));
                }
                catch (Exception exc)
                {
                    // 例外を出すと後の処理でLayer 0と読み取り元を閉じられない。ログとErrorに残して続ける
                    log(string.Format(CultureInfo.InvariantCulture,
                        "警告: session={0} を閉じられませんでした: {1}: {2}",
                        sessionId.Value, exc.GetType().Name, exc.Message));
                    result.Error = "close failed: " + exc.GetType().Name + ": " + exc.Message;
                }
            }
            // 1つが失敗しても残りを閉じる
            void Cleanup(string what, Action step)
            {
                try
                {
                    step();
                }
                catch (Exception exc)
                {
                    log("警告: " + what + ": " + exc.GetType().Name + ": " + exc.Message);
                    result.Error ??= exc.GetType().Name + ": " + exc.Message;
                    if (result.Status != CaptureStatus.Interrupted) result.Status = CaptureStatus.Error;
                }
            }
            // 被弾窓の書き先はLayer 0の接続なので先に終える
            Cleanup("被弾窓を閉じられません", hit.End);
            Cleanup("Layer 0の最後のセグメントを書けません", () => writer?.EndSession());
            // 品質の数は記録を終えた後に読む。Detachで消えるのでその前に読む
            result.Health = CaptureHealth.Merge(CaptureHealth.Layer0Health(writer), hit.Health);
            Cleanup("Layer 0を閉じられません", () => writer?.Dispose());
            Cleanup("被弾窓を手放せません", hit.Detach); // 閉じた接続へ被弾窓を書かないため
            if (source is not null)
            {
                result.GapCount = source.Ring.LostRecords;
                Cleanup("読み取り元を閉じられません", source.Dispose);
            }
        }
        result.Elapsed = Monotonic() - started;
        return result;
    }

    /// <summary><paramref name="now"/>が<paramref name="before"/>と同じ再生の続きか。<c>round_frames</c>が減っておらず、再生か実際のプレイか・モード・難易度・1Pのキャラが同じなら続きとみなす。</summary>
    private static bool SameRun(Snapshot before, Snapshot now) =>
        now.RoundFrames >= before.RoundFrames && now.ExecutionType == before.ExecutionType
        && SamePlayRule.Broken(before, now) is null;

    /// <summary>マッチを始める前にためたtickと被弾窓から、前の再生や対戦の分を捨てる。</summary>
    private static void DropBeforeRewind(Layer0Writer? writer, HitWindows hit, uint openingSeq, uint? rejectedSeq)
    {
        if (writer?.DropBeforeRewind(openingSeq, rejectedSeq) is uint first) hit.DropBefore(first);
    }

    /// <summary>値を読めない状態が続くマッチを閉じてよいか。</summary>
    /// <remarks>
    /// 監視は時間を見ず、タイトルかメニューに戻ったときだけ閉じる（<see cref="Options.AtTitleOrMenu"/>）。
    /// 走査は<see cref="Options.IdleClose"/>秒続いたら閉じる。自分で再生した1本なので時間で終わりが分かる。
    /// </remarks>
    private static bool CloseWhileUnavailable(Options o, double unavailableSince) =>
        o.AtTitleOrMenu is { } atTitleOrMenu
            ? atTitleOrMenu()
            : Monotonic() - unavailableSince >= o.IdleClose;

    /// <summary>マッチの行を作り、Layer 0と被弾窓の記録を始める。</summary>
    /// <remarks>番号は<see cref="Repository.InsertSession"/>に決めさせる。素の<c>INSERT</c>では消したばかりの番号が再び使われ、Layer 0で別のマッチのtickと混ざることがある。</remarks>
    private static long OpenSession(SqliteConnection conn, HitWindows hit, Layer0Writer? writer,
                                    Snapshot s, CanonJson.Node? decoded, CaptureResult result,
                                     Action<string> log, string loggerVersion)
    {
        var sessionId = Repository.InsertSession(conn, ScanLedger.NowIso(),
                                                 ScanLedger.StatusRunning, loggerVersion);
        try
        {
            // ためてあるtickも最初のセグメントに入る
            writer?.BeginSession(sessionId);
            hit.Begin(sessionId); // 先に見つけた被弾もこのマッチに入る
        }
        catch
        {
            // 記録を始められなかったマッチをrunningのまま残さない
            try { CloseSession(conn, sessionId, CaptureStatus.Fallback.SessionStatus); }
            catch (SqliteException) { }
            throw;
        }
        result.SessionId = sessionId;
        // アプリ本体はこの行の先頭でマッチが始まったことを知る
        log(MonitorLines.SessionOpenedPrefix + string.Format(CultureInfo.InvariantCulture,
            "{0} ({1} / {2} {3} / {4})",
            sessionId, s.ExecutionType,
            MonitorRules.Name(RecordLabels.Modes, s.Mode),
            MonitorRules.Name(RecordLabels.Difficulties, s.Difficulty),
            MonitorRules.Char(s.P1Character)));
        if (decoded is not null && EarlyMismatchRule.Of(s, decoded) is { } why)
        {
            result.EarlyMismatch = why;
            log(new string('*', 68));
            log("警告: 指定したreplay_idと中身が食い違っています → " + why);
            log("      別のリプレイを選んでいませんか？ 続けても構いませんが、");
            log("      突合が通らないのでsession_replaysには紐付けません。");
            log("      やり直すなら中断してください（スロットは必ず元に戻ります）。");
            log(new string('*', 68));
        }
        return sessionId;
    }

    /// <summary>読み取り元のレコードをLayer 0にも渡すようにする。</summary>
    /// <remarks><see cref="Snapshot"/>にできないレコードも含めて全部渡る。そのためラウンドの間やリザルト画面のtickも残る。</remarks>
    private static void AttachLayer0(LiveTickSource source, Layer0Writer? writer)
    {
        if (writer is null) return;
        source.AddSink(Layer0SinkName, recs => writer.Add(
            [.. recs.Select(r => r.Words)], source.Ring.LostRecords, source.Ring.TornRecords));
    }

    private static void CloseSession(SqliteConnection conn, long sessionId, string status)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE sessions SET ended_at=$0,status=$1 WHERE session_id=$2";
        cmd.Parameters.AddWithValue("$0", ScanLedger.NowIso());
        cmd.Parameters.AddWithValue("$1", status);
        cmd.Parameters.AddWithValue("$2", sessionId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>経過時間を測るための時計（秒）。PCの時刻を直しても影響を受けない。</summary>
    private static double Monotonic() => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

    private static void Sleep(double seconds)
    {
        var ms = (int)Math.Round(seconds * 1000.0);
        if (ms > 0) Thread.Sleep(ms);
    }
}
