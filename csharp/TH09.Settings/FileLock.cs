namespace TH09.Settings;

/// <summary>ロックファイルによる排他。別のプロセスとも同じプロセスの別のスレッドとも排他になる。</summary>
/// <remarks>
/// ロックファイルを共有なしで開いている間がロック中になる。
/// <see cref="FileOptions.DeleteOnClose"/>で開くのでロックを放すとファイルも消える。プロセスが異常終了してもOSがハンドルを閉じるのでロックは残らない。
/// </remarks>
public sealed class FileLock : IDisposable
{
    private readonly FileStream _stream;

    private FileLock(FileStream stream) => _stream = stream;

    /// <summary>アクセス拒否がこの時間続いたら書く権限がないとみなす。</summary>
    /// <remarks>ほかのプロセスが放したロックファイルが消える途中でもアクセス拒否になる。1回の拒否では権限の問題と区別できない。</remarks>
    private static readonly TimeSpan DeniedWait = TimeSpan.FromSeconds(1);

    /// <summary>ロックを取る。使用中なら<paramref name="wait"/>まで待つ。取れなければ<c>null</c>。</summary>
    /// <param name="denied">取れなかったときの理由。<c>true</c> = 書く権限がない、<c>false</c> = 待ち時間が切れた。</param>
    public static FileLock? Take(string path, TimeSpan wait, out bool denied)
    {
        denied = false;
        var until = DateTime.UtcNow + wait;
        DateTime? deniedSince = null;
        while (true)
        {
            try
            {
                return new FileLock(new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1,
                                                   FileOptions.DeleteOnClose));
            }
            catch (IOException)
            {
                deniedSince = null;
            }
            catch (UnauthorizedAccessException)
            {
                deniedSince ??= DateTime.UtcNow;
                if (DateTime.UtcNow - deniedSince >= DeniedWait)
                {
                    denied = true;
                    return null;
                }
            }
            if (DateTime.UtcNow >= until) return null;
            Thread.Sleep(50);
        }
    }

    public void Dispose() => _stream.Dispose();
}
