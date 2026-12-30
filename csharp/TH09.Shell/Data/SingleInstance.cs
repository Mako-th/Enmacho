using System.Diagnostics;
using System.Runtime.InteropServices;
using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>アプリを2つ同時に起動できないようにする。</summary>
/// <remarks>
/// 2つ起動するとどちらも同じ本体DBとLayer 0を使って監視や走査の子プロセスを起動しようとする。<c>ExclusiveLocks</c>が防ぐのは子プロセスどうしの書き込みだけ。
/// データの置き場所にロックファイルを作り、共有なしで開いたままにする。プロセスが強制終了されてもOSがハンドルを閉じるのでロックは残らない。置き場所はインストール先ごとに違うので開発者版と配布版は互いに影響しない。
/// 名前付きMutexは使わない。Mutexの名前はOS全体で共通で、<c>ScanLedger</c>・<c>SessionWriter</c>・<c>Layer1Build</c>が使っている名前と同じ空間に入るため。
/// 自動更新でアプリを開き直すときは古いアプリが閉じ切る前に新しいアプリが起動することがある。取れなければ<see cref="Grace"/>の間は取り直す。
/// ロックファイルを作れないときは確認せずに起動する（<see cref="Outcome.Unavailable"/>）。二重起動を防ぐ処理の不具合でアプリが使えなくなるのを避けるため。
/// 引数なしの起動だけで使う。診断や検査のコマンドは同時に何本も起動するため。
/// </remarks>
internal sealed class SingleInstance : IDisposable
{
    internal const string LockFileName = "enmacho.instance.lock";

    /// <summary>ロックを取り直す時間の上限。古いアプリは閉じるときに子プロセスの終了を最大5秒待ち、その後で強制終了する（<c>DriveProcessController</c>）。その時間に余裕を足した値で、実際にかかる時間は測っていない。</summary>
    internal static readonly TimeSpan Grace = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(100);

    internal enum Outcome
    {
        /// <summary>ロックを取れた。</summary>
        Held,
        /// <summary>取り直しても、別のアプリがロックを持ったままだった。</summary>
        AlreadyRunning,
        /// <summary>ロックファイルを作れないか開けない。二重起動かを確認せずに起動する。</summary>
        Unavailable,
    }

    private FileStream? _hand;

    /// <param name="hand">開いたロックファイル。二重起動かを確認せずに起動するときはnull。</param>
    private SingleInstance(FileStream? hand) => _hand = hand;

    internal static string LockPathOf(Paths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return Path.Combine(paths.AppDataRoot, LockFileName);
    }

    /// <summary>ロックを取る。</summary>
    /// <param name="lockPath">ロックファイルのパス。親フォルダがなければ作る。</param>
    /// <param name="grace">取れないときに取り直す時間。0なら1回だけ試す。</param>
    /// <param name="holder">取れたロック。Disposeするまで持ち続ける。</param>
    /// <param name="detail"><see cref="Outcome.Unavailable"/>のときの理由。</param>
    internal static Outcome Take(string lockPath, TimeSpan grace, out SingleInstance? holder,
                                 out string? detail)
    {
        ArgumentException.ThrowIfNullOrEmpty(lockPath);
        holder = null;
        detail = null;
        var clock = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(lockPath))!);
                // 共有なしで開いている間がロックを持っている状態になる。手放すときはハンドルを閉じるだけでファイルは消さない。
                // 閉じたときに消える指定（DeleteOnClose）にもしない。削除が終わる前に次のアプリが開こうとするとアクセス拒否になって取れないため
                var hand = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                                          FileShare.None, 1);
                holder = new SingleInstance(hand);
                return Outcome.Held;
            }
            catch (IOException ex) when (IsSharingViolation(ex))
            {
                // 別のアプリが持っている。古いアプリが閉じる途中かもしれないので取り直す
                if (clock.Elapsed >= grace) return Outcome.AlreadyRunning;
            }
            catch (UnauthorizedAccessException ex)
            {
                // 置き場所に書き込めない。ファイルの削除が終わる前に開いたときも同じ例外になるのですぐに諦めずに取り直す。
                // 別のアプリが持っていると分かったわけではないので時間切れになっても起動は止めない
                if (clock.Elapsed >= grace)
                {
                    detail = ex.Message;
                    return Outcome.Unavailable;
                }
            }
            catch (IOException ex)
            {
                // フォルダを作れない・ディスクの不具合など。起動は止めない
                detail = ex.Message;
                return Outcome.Unavailable;
            }
            Thread.Sleep(Poll);
        }
    }

    /// <summary>別のプロセスが開いているための失敗か。32 = <c>ERROR_SHARING_VIOLATION</c>、33 = <c>ERROR_LOCK_VIOLATION</c>。</summary>
    private static bool IsSharingViolation(IOException ex)
    {
        var code = ex.HResult & 0xFFFF;
        return code is 32 or 33;
    }

    /// <summary>ロックを手放す。</summary>
    public void Dispose()
    {
        _hand?.Dispose();
        _hand = null;
    }


    /// <summary>アプリの起動の最初に呼んでロックを取る。別のアプリが起動していれば利用者に知らせる。</summary>
    /// <param name="tell">すでに起動していることを利用者に見せる関数。</param>
    /// <returns>起動を続けてよければロック。プロセスが終わるまで持っておく。別のアプリが起動していればnullなので呼び出し元は終了する。</returns>
    internal static SingleInstance? Guard(Paths paths, Action<string> tell)
    {
        ArgumentNullException.ThrowIfNull(tell);
        var path = LockPathOf(paths);
        switch (Take(path, Grace, out var holder, out var detail))
        {
            case Outcome.Held:
                return holder;
            case Outcome.Unavailable:
                // 確認できなかったことを、利用者が後でログタブで読めるようにする
                LogSource.Warn("起動", "二重起動の確認ができませんでした（確認せずに起動します）: " + detail);
                return new SingleInstance(null);
            default:
                tell(AlreadyRunningText);
                return null;
        }
    }

    internal const string AlreadyRunningText =
        "幻想閻魔帳は既に起動しています。開いているウィンドウを使用してください。\n"
        + "終了した直後の場合は、しばらく待ってから再度起動してください。";

    internal const string Title = "幻想閻魔帳";

    /// <summary>OSのメッセージボックスで利用者に見せる。起動の最初に呼ぶのでAvaloniaのウィンドウはまだ使えない。</summary>
    internal static void ShowAlreadyRunning(string text)
    {
        _ = MessageBox(IntPtr.Zero, text, Title, MbOk | MbIconInformation);
    }

    private const uint MbOk = 0x0, MbIconInformation = 0x40;

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);
}
