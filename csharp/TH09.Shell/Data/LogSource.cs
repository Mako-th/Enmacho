using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using TH09.Launch;

namespace TH09.Shell.Data;

/// <summary>ログ1行の重さ。</summary>
internal enum LogLevel
{
    /// <summary>ふつうの記録（起動・読み込みの結果など）。</summary>
    Info = 0,

    Warning = 1,

    Error = 2,
}

/// <summary>ログ1行。</summary>
/// <param name="Seq">通し番号。同じ時刻の行の順序はこの番号で決まる。</param>
/// <param name="At">起きた時刻（PCの現地時刻）。</param>
/// <param name="Category">どの機能が出したか（<c>履歴</c> / <c>起動</c>など）。</param>
/// <param name="ToFile">ログファイルにも書くか。<c>false</c>でも画面のログには出る。<c>false</c>になるのは<see cref="LogBrief"/>が省いた子の出力だけ。</param>
internal sealed record LogEntry(long Seq, DateTime At, LogLevel Level, string Category, string Message,
                                bool ToFile = true)
{
    public string TimeText => At.ToString("yy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture);

    public string LevelText => Level switch
    {
        LogLevel.Error => "エラー",
        LogLevel.Warning => "警告",
        _ => "情報",
    };

    public bool IsError => Level == LogLevel.Error;

    public bool IsWarning => Level == LogLevel.Warning;
}

/// <summary>ログの絞り込み。</summary>
/// <param name="Minimum">この重さ以上だけ出す。</param>
/// <param name="Text">この文字列を含む行だけ出す（null / 空なら絞らない）。</param>
internal sealed record LogFilter(LogLevel Minimum = LogLevel.Info, string? Text = null);

/// <summary>アプリ全体のログ。画面に出すためにメモリに溜め、ログファイルにも書く。</summary>
/// <remarks>
/// ログファイルにも書くのは異常終了しなかった不具合もアプリを閉じた後で調べられるようにするため。
/// 画面の<c>StatusText</c>に出しただけの失敗は入らない。
/// Avaloniaの警告（バインディングの失敗など）も入らない。<see cref="System.Diagnostics.Trace"/>には出るが、文の形が未確認なので重さを正しく決められない。
/// </remarks>
internal static class LogSource
{
    /// <summary>メモリに溜める行数の上限。超えたら古い行から捨てる。</summary>
    /// <remarks>2秒ごとに1行出ても1時間分（1,800行）が入る。</remarks>
    public const int Capacity = 2000;

    private static readonly object Gate = new();
    private static readonly Queue<LogEntry> Entries = new();
    private static long _seq;
    private static int _dropped;
    private static bool _started;

    /// <summary>ログファイルに書かないか。診断・自己検査・ベンチでは起動時に<c>true</c>にする。</summary>
    /// <remarks>検査のために作った偽の行が本物のログ（<c>data/logs/th09_log_*.tsv</c>）に混ざらないようにするため。</remarks>
    internal static bool SuppressFileWrites { get; set; }

    /// <summary>行が増えたときに呼ばれる。行を足したスレッドで呼ばれるので画面を変えるときはUIスレッドに移す。</summary>
    public static event Action<LogEntry>? Added;

    /// <summary>上限を超えて捨てた行数。</summary>
    public static int Dropped { get { lock (Gate) return _dropped; } }

    public static int Count { get { lock (Gate) return Entries.Count; } }

    /// <summary>1行足す。時刻は今。</summary>
    public static LogEntry Add(LogLevel level, string category, string message)
        => Add(level, category, message, DateTime.Now);

    /// <summary>時刻を指定して1行足す。検査の見本を作るのに使う。</summary>
    public static LogEntry Add(LogLevel level, string category, string message, DateTime at)
        => Add(level, category, message, at, toFile: true);

    /// <summary>1行足す。</summary>
    /// <param name="toFile">ログファイルにも書くかどうか。</param>
    public static LogEntry Add(LogLevel level, string category, string message, DateTime at, bool toFile)
    {
        LogEntry entry;
        lock (Gate)
        {
            entry = new LogEntry(++_seq, at, level, category, message, toFile);
            Entries.Enqueue(entry);
            while (Entries.Count > Capacity)
            {
                Entries.Dequeue();
                _dropped++;
            }
        }
        Added?.Invoke(entry);
        AppendToDefaultFile(entry);
        return entry;
    }

    /// <inheritdoc cref="Add(LogLevel,string,string)"/>
    public static LogEntry Info(string category, string message) => Add(LogLevel.Info, category, message);

    /// <summary>「情報」の行を足す。</summary>
    /// <param name="toFile">ログファイルにも書くかどうか。</param>
    public static LogEntry Info(string category, string message, bool toFile)
        => Add(LogLevel.Info, category, message, DateTime.Now, toFile);

    /// <inheritdoc cref="Add(LogLevel,string,string)"/>
    public static LogEntry Warn(string category, string message) => Add(LogLevel.Warning, category, message);

    /// <inheritdoc cref="Add(LogLevel,string,string)"/>
    public static LogEntry Error(string category, string message) => Add(LogLevel.Error, category, message);

    /// <summary>いま溜まっている行（古い順）。</summary>
    public static LogEntry[] Snapshot() { lock (Gate) return [.. Entries]; }

    /// <summary>行を全部消し、捨てた行数も0に戻す。</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            Entries.Clear();
            _dropped = 0;
        }
    }

    /// <summary>重さと文字で絞り込む。文字は本文と<see cref="LogEntry.Category"/>の部分一致で、大文字と小文字を区別しない。</summary>
    /// <remarks><c>InvariantGlobalization=true</c>でビルドしているので言語ごとの比較は使えない。</remarks>
    public static List<LogEntry> Filter(IEnumerable<LogEntry> entries, LogFilter filter)
    {
        var text = string.IsNullOrWhiteSpace(filter.Text) ? null : filter.Text;
        var outRows = new List<LogEntry>();
        foreach (var e in entries)
        {
            if (e.Level < filter.Minimum) continue;
            if (text is not null
                && !e.Message.Contains(text, StringComparison.OrdinalIgnoreCase)
                && !e.Category.Contains(text, StringComparison.OrdinalIgnoreCase)) continue;
            outRows.Add(e);
        }
        return outRows;
    }

    /// <summary>起動時の情報をログに書き、処理されなかった例外もログに書くようにする。2回目からは何もしない。</summary>
    /// <remarks>書くのはアプリとWindowsのバージョン、本体DB・Layer 0・設定ファイルの場所と、そのファイルがあるか。「動かない」の原因は場所の違いがいちばん多いため。</remarks>
    public static void EnsureStarted()
    {
        lock (Gate)
        {
            if (_started) return;
            _started = true;
        }

        // 処理されなかった例外はアプリが終了する前に1行書く
        // クラスの中だがLogSource.を付けて呼ぶ。付いていると画面に出さない（訳さない）文だと検査が見分けられる
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogSource.Error("例外", "未処理: "
                + (e.ExceptionObject is Exception unhandled ? Describe(unhandled) : "（例外ではない）"));
        TaskScheduler.UnobservedTaskException += (_, e) =>
            LogSource.Error("例外", "拾われなかったTask: " + Describe(e.Exception));

        // PathsはWindows専用（CA1416）
        if (!OperatingSystem.IsWindows())
        {
            LogSource.Warn("起動", "置き場所を決められません（Windows専用です）");
            return;
        }

        try
        {
            LogSource.Info("起動", "幻想閻魔帳 v" + UpdateNotice.CurrentVersionText
                + (BuildInfo.IsDev ? "（開発者版）" : "（配布版）")
                + " / " + RuntimeInformation.OSDescription + " " + RuntimeInformation.OSArchitecture
                + " / " + RuntimeInformation.FrameworkDescription);
            var paths = TH09.Settings.Paths.Default;
            LogSource.Info("起動", "置き場所" + paths.Mode + " / exe " + paths.ExeDir);
            LogSource.Info("起動", "設定" + paths.ConfigPath + (paths.ConfigLoaded ? "（読めた）" : "（読めていない）"));
            LogSource.Info("起動", "本体DB " + paths.MainDb + (File.Exists(paths.MainDb) ? "（有り）" : "（無し）"));
            LogSource.Info("起動", "Layer 0 " + paths.Layer0Db + (File.Exists(paths.Layer0Db) ? "（有り）" : "（無し）"));
        }
        catch (Exception ex)
        {
            LogSource.Error("起動", "置き場所を決められませんでした: " + Describe(ex));
        }
    }

    /// <summary>例外を「型の名前: 文」の1行にする。スタックトレースは含めない。</summary>
    /// <remarks>英語の画面で失敗の理由としても使うので日本語の語を足さない。</remarks>
    public static string Describe(Exception ex)
        => ex.GetType().Name + ": " + ex.Message;

    // ---- TSVの書式。ログファイルと開発者版の診断（Dev/Data/LogDump.cs）が同じものを使う ----

    /// <summary>列の区切り。本文に含まれる区切りと改行は<see cref="Escape"/>で置き換える。</summary>
    public const char Separator = '\t';

    /// <summary>列の名前と順序。</summary>
    public static readonly string[] Columns = ["seq", "time", "level", "category", "message"];

    /// <summary>1行ぶんをTSVにする。</summary>
    public static string Row(LogEntry e)
        => string.Join(Separator,
                       e.Seq.ToString(CultureInfo.InvariantCulture),
                       e.At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                       e.LevelText,
                       Escape(e.Category),
                       Escape(e.Message));

    /// <summary>1件が1行に収まるように円記号・タブ・CR・LFを円記号の付いた2文字に置き換える。</summary>
    /// <remarks>円記号を最初に置き換える。後にするとタブや改行の置き換えで付いた円記号まで置き換わる。</remarks>
    public static string Escape(string s)
        => s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");

    // ---- ログファイルへの書き込み ----

    /// <summary>ログファイルの名前の先頭。日付と番号が後ろに付く。</summary>
    public const string FilePrefix = "th09_log_";

    /// <summary>ログファイルの名前に付ける日付の書式。1日に1ファイルで、<see cref="MaxFileBytes"/>に達したら同じ日の2つ目（<c>_002</c>）に続ける。</summary>
    public const string FileStampFormat = "yyyyMMdd";

    public const string FileExtension = ".tsv";

    /// <summary>ログファイルを残す日数。7日前のものは残し、8日前からは消す。</summary>
    public const int KeepDays = 7;

    /// <summary>ログファイル1つの大きさの上限。達したら次の行から同じ日の次の番号のファイルに書く。</summary>
    public const long MaxFileBytes = 4L * 1024 * 1024;

    /// <summary>ログファイルの合計の大きさの上限。超えたら<see cref="KeepDays"/>日以内でも古いものから消す。</summary>
    /// <remarks>書いている途中のファイルは消さないので<see cref="MaxFileBytes"/>の分だけ超えることがある。</remarks>
    public const long MaxTotalBytes = 20L * 1024 * 1024;

    private static readonly object FileGate = new();
    private static string? _fileDay;
    private static (string Directory, string Day, int Part) _filePart = ("", "", 1);

    /// <summary>最後にログファイルに書けたか。まだ書いていなければ<c>null</c>。</summary>
    public static bool? LastFileWriteOk { get; private set; }

    /// <summary>その日の<paramref name="part"/>番目のログファイルの名前。2番目からは日付の後ろに<c>_002</c>の形の番号が付く。</summary>
    public static string FileNameFor(DateTime at, int part = 1)
        => FilePrefix + at.ToString(FileStampFormat, CultureInfo.InvariantCulture)
           + (part > 1 ? "_" + part.ToString("D3", CultureInfo.InvariantCulture) : "") + FileExtension;

    /// <summary>ファイルの名前から日付と番号を読む。</summary>
    /// <returns>読めたかどうか。このアプリが付ける形の名前でなければ<c>false</c>。</returns>
    private static bool TryParseName(string name, out DateTime day, out int part)
    {
        day = default;
        part = 1;
        if (!name.StartsWith(FilePrefix, StringComparison.Ordinal)
            || !name.EndsWith(FileExtension, StringComparison.Ordinal)) return false;
        if (name.Length < FilePrefix.Length + FileStampFormat.Length + FileExtension.Length) return false;
        var stamp = name.AsSpan(FilePrefix.Length, FileStampFormat.Length);
        if (!DateTime.TryParseExact(stamp, FileStampFormat, CultureInfo.InvariantCulture,
                                    DateTimeStyles.None, out day)) return false;
        var rest = name.AsSpan()[(FilePrefix.Length + FileStampFormat.Length)..^FileExtension.Length];
        if (rest.Length != 0
            && !(rest[0] == '_' && int.TryParse(rest[1..], NumberStyles.None, CultureInfo.InvariantCulture, out part)
                 && part > 1)) return false;
        // 組み立て直して同じ名前になるものだけを認める。_2や_0002のような違う書き方を除くため
        return name == FileNameFor(day, part);
    }

    /// <summary><paramref name="directory"/>の直下にあるこのアプリのログファイルか。</summary>
    /// <remarks>古いログを消すときに使う。利用者が同じフォルダに置いたファイルを消さないように、名前が<see cref="FileNameFor"/>の形と完全に一致するものだけを<c>true</c>にする。</remarks>
    public static bool IsOwnLogFile(string directory, string path)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(path);
        if (!File.Exists(path)) return false;
        var full = Path.GetFullPath(path);
        var parent = Path.GetDirectoryName(full);
        var wantParent = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar);
        if (parent is null
            || !string.Equals(parent.TrimEnd(Path.DirectorySeparatorChar), wantParent,
                              StringComparison.OrdinalIgnoreCase)) return false;
        return TryParseName(Path.GetFileName(full), out _, out _);
    }

    /// <summary>フォルダの中のこのアプリのログファイル（新しい順）。</summary>
    private static List<(string Path, DateTime Day, int Part)> OwnFiles(string directory)
    {
        var own = new List<(string Path, DateTime Day, int Part)>();
        foreach (var f in Directory.EnumerateFiles(directory))
            if (IsOwnLogFile(directory, f) && TryParseName(Path.GetFileName(f), out var day, out var part))
                own.Add((f, day, part));
        own.Sort((a, b) => b.Day != a.Day ? b.Day.CompareTo(a.Day) : b.Part.CompareTo(a.Part));
        return own;
    }

    /// <summary>古いログファイルを消し、残した数と消した数を返す。</summary>
    /// <remarks>
    /// 消すのは<see cref="KeepDays"/>日より前のものと、合計が<paramref name="maxTotalBytes"/>を超えた分の古いもの。いちばん新しい1つは大きさを理由には消さない。
    /// 読めなくても消せなくても例外は出さない。
    /// </remarks>
    public static (int Kept, int Removed) PruneOldFiles(string directory, DateTime today,
                                                        long maxTotalBytes = MaxTotalBytes)
    {
        List<(string Path, DateTime Day, int Part)> own;
        try { own = OwnFiles(directory); }
        catch { return (0, 0); }

        var removed = 0;
        long total = 0;
        for (var i = 0; i < own.Count; i++)
        {
            try
            {
                total += new FileInfo(own[i].Path).Length;
                if ((today.Date - own[i].Day).Days <= KeepDays && (i == 0 || total <= maxTotalBytes)) continue;
                File.Delete(own[i].Path);
                removed++;
            }
            catch { /* 消せなくても続ける（消し漏れの実害は1ファイル分だけ） */ }
        }
        return (own.Count - removed, removed);
    }

    /// <summary>指定したフォルダのログファイルに1行書き、書けたかを返す。例外は出さない。</summary>
    /// <remarks>
    /// ファイルの1行目には列の名前を書く。大きさの上限に達していたら次の番号のファイルに移り、古いファイルを消す。
    /// 本文に含まれるWindowsのユーザー名は隠す（<see cref="LogText.HideUserName(string)"/>）。画面のログでは隠さない。
    /// フォルダを引数で受け取るのは検査が本物のログに書かないようにするため。
    /// </remarks>
    public static bool WriteEntryToFile(string directory, LogEntry entry, long maxFileBytes = MaxFileBytes)
    {
        try
        {
            lock (FileGate)
            {
                Directory.CreateDirectory(directory);
                var part = PartInUse(directory, entry.At);
                var file = new FileInfo(Path.Combine(directory, FileNameFor(entry.At, part)));
                var rolled = file.Exists && file.Length >= maxFileBytes;
                if (rolled)
                {
                    _filePart.Part = ++part;
                    file = new FileInfo(Path.Combine(directory, FileNameFor(entry.At, part)));
                }
                // 開くとファイルができて新しいかどうか分からなくなるので開く前に調べる
                var isNew = !file.Exists;
                using (var writer = new StreamWriter(file.FullName, append: true, new UTF8Encoding(false)))
                {
                    if (isNew) writer.Write(string.Join('\t', Columns) + "\n");
                    writer.Write(Row(entry with { Message = LogText.HideUserName(entry.Message) }) + "\n");
                }
                if (rolled) PruneOldFiles(directory, entry.At);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>その日のログファイルのうち、いま書いている番号。フォルダか日付が変わったときだけフォルダの中のいちばん大きい番号を調べる。<see cref="FileGate"/>の中で呼ぶ。</summary>
    private static int PartInUse(string directory, DateTime at)
    {
        var day = at.ToString(FileStampFormat, CultureInfo.InvariantCulture);
        if (_filePart.Directory != directory || _filePart.Day != day)
        {
            var last = 1;
            foreach (var f in OwnFiles(directory))
                if (f.Day == at.Date && f.Part > last) last = f.Part;
            _filePart = (directory, day, last);
        }
        return _filePart.Part;
    }

    /// <summary>本番のログファイルに1行書く。</summary>
    /// <remarks>
    /// 書けたかは<see cref="LastFileWriteOk"/>に残す。例外は出さない。
    /// 古いログを消すのは起動した後と日付が変わった後に最初の1行を書けたときだけ。毎行フォルダの中を調べないようにするため。
    /// </remarks>
    private static void AppendToDefaultFile(LogEntry entry)
    {
        // 次の2つでは書こうとしていないのでLastFileWriteOkを変えない
        if (SuppressFileWrites) return;
        if (!entry.ToFile) return;
        string? dir;
        try
        {
            // PathsはWindows専用（CA1416）
            dir = OperatingSystem.IsWindows() ? TH09.Settings.Paths.Default.LogsDir : null;
        }
        catch { dir = null; }
        if (string.IsNullOrEmpty(dir)) { LastFileWriteOk = false; return; }

        var ok = WriteEntryToFile(dir, entry);
        LastFileWriteOk = ok;
        if (!ok) return;

        var day = entry.At.ToString(FileStampFormat, CultureInfo.InvariantCulture);
        bool isNewDay;
        lock (FileGate) { isNewDay = day != _fileDay; if (isNewDay) _fileDay = day; }
        if (isNewDay) PruneOldFiles(dir, entry.At);
    }
}
