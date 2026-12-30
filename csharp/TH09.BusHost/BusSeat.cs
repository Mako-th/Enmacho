using System.IO.MemoryMappedFiles;
using System.Runtime.Versioning;
using TH09.TickBus;

// 名前付き共有メモリはWindowsにしかない。CA1416の警告は抑止せずこの属性で消す
[assembly: SupportedOSPlatform("windows")]

namespace TH09.BusHost;

/// <summary>Tick Busの共有メモリをどう用意したか。</summary>
public enum SeatOutcome
{
    /// <summary>まだなかったか残骸だったので初期化した。</summary>
    Initialized,

    /// <summary><c>forceReset</c>の指定があったので使用中かを見ずに初期化した。</summary>
    ForcedReset,

    /// <summary>使用中だったので初期化せずに開いた。何も書いていない。</summary>
    Joined,

    /// <summary>使用中なので初期化せずに開いたが、フックがARMED。取り付け済みでも記録を書かない状態なのでtickは届かない。</summary>
    JoinedArmed,
}

/// <summary>Tick Busや座標リングの共有メモリ（名前付きセクション）を残しておくためのハンドル。</summary>
/// <remarks>
/// 名前付きセクションは開いているハンドルとビューがすべてなくなると消える。DLLは共有メモリを開くだけで作らないので記録している間はこのオブジェクトを閉じない。
/// 書き込めるビューは<see cref="TickBusHost"/>が初期化する間だけ開く。このクラスから取れるのは<see cref="OpenReadOnlyView"/>の読み取り専用ビューだけなので受け取った側は共有メモリに書けない。
/// </remarks>
public sealed class BusSeat : IDisposable
{
    // 公開しない。公開するとこのクラスの外で書き込めるビューを開けてしまう
    private MemoryMappedFile? _section;

    internal BusSeat(string name, long size, SeatOutcome outcome, MemoryMappedFile section)
    {
        Name = name;
        Size = size;
        Outcome = outcome;
        _section = section;
    }

    /// <summary>セクションの名前。</summary>
    public string Name { get; }

    /// <summary>要求した大きさ（バイト）。Windowsが切り上げるので実際の大きさはこれ以上になる。</summary>
    public long Size { get; }

    public SeatOutcome Outcome { get; }

    /// <summary>ヘッダを初期化したか。<c>false</c>なら既にあった共有メモリに何も書いていない。</summary>
    public bool Initialized => Outcome is SeatOutcome.Initialized or SeatOutcome.ForcedReset;

    public bool IsOpen => _section is not null;

    /// <summary>読み取り専用のビューを開く。閉じるのは呼び出し側。このオブジェクトを閉じてもビューは開いたまま残る。</summary>
    public SharedMemoryView OpenReadOnlyView()
    {
        ObjectDisposedException.ThrowIf(_section is null, this);
        return SharedMemoryView.OpenReadOnly(Name);
    }

    /// <summary>共有メモリを手放す。ほかに開いているプロセスがなければ共有メモリは消える。</summary>
    public void Dispose()
    {
        _section?.Dispose();
        _section = null;
    }
}
