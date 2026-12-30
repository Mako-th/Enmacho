using System.IO.MemoryMappedFiles;
using System.Runtime.Versioning;

// 名前付き共有メモリはWindowsでしか使えない。警告CA1416を抑止せずに対象のOSを宣言する
[assembly: SupportedOSPlatform("windows")]

namespace TH09.TickBus;

/// <summary>名前付き共有メモリを読み取り専用で開く。</summary>
/// <remarks>
/// 共有メモリがなければ例外を出す。新しく作らない。作るとゲームの中のDLLが空の共有メモリを本物の<c>Local\TH09TickBus</c>として開いてしまう。
/// 共有メモリには読む側が書く項目（入力コマンドと座標リングの<c>enable</c>）もあるが、このクラスからは書けないように読み取りの権限だけで開く。
/// ポインタは開いたときに1回だけ取得して<see cref="Dispose"/>で解放する。<c>ReadArray&lt;T&gt;</c>はAOTの警告が出るうえに272個の値を1個ずつ読むので使わない。
/// </remarks>
public sealed unsafe class SharedMemoryView : IDisposable
{
    private readonly MemoryMappedFile _mmf;
    private readonly MemoryMappedViewAccessor _view;
    private byte* _ptr;
    private bool _disposed;

    private SharedMemoryView(MemoryMappedFile mmf, MemoryMappedViewAccessor view)
    {
        _mmf = mmf;
        _view = view;
        _view.SafeMemoryMappedViewHandle.AcquirePointer(ref _ptr);
        // ビューの先頭は割り当て粒度に合わせて前にずれることがある。offset 0で開くのでずれは0のはずだが念のため足す
        _ptr += _view.PointerOffset;
    }

    /// <summary>読み取り専用で開く。共有メモリがなければ<see cref="TickBusLayoutException"/>を出す。</summary>
    public static SharedMemoryView OpenReadOnly(string name)
    {
        MemoryMappedFile mmf;
        try
        {
            mmf = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
        }
        catch (FileNotFoundException exc)
        {
            throw new TickBusLayoutException(
                $"共有メモリがありません（{name}）: {exc.Message}。" +
                "作りません ——所有者の側が動いていない状態で作ると、DLLが偽のBusを掴みます。");
        }
        MemoryMappedViewAccessor view;
        try
        {
            // 長さ0は全体を表す。大きさはバージョンで変わるので指定しない
            view = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
        }
        catch
        {
            mmf.Dispose();
            throw;
        }
        return new SharedMemoryView(mmf, view);
    }

    /// <summary>ビューの大きさ（バイト）。Windowsが切り上げるので作ったときに指定した大きさより大きいことがある。</summary>
    public long Capacity => _view.Capacity;

    public uint ReadUInt32(long offset)
    {
        EnsureRange(offset, 4);
        return *(uint*)(_ptr + offset);
    }

    /// <summary>u32をまとめて読む。x86 / x64だけで動くのでバイト順は変換しない。</summary>
    public void ReadWords(long offset, Span<uint> dest)
    {
        EnsureRange(offset, (long)dest.Length * 4);
        new ReadOnlySpan<uint>(_ptr + offset, dest.Length).CopyTo(dest);
    }

    public void ReadBytes(long offset, Span<byte> dest)
    {
        EnsureRange(offset, dest.Length);
        new ReadOnlySpan<byte>(_ptr + offset, dest.Length).CopyTo(dest);
    }

    // ポインタで直接読むので範囲の外や解放した後に読むとプロセスごと落ちる。読む前に必ず調べる
    private void EnsureRange(long offset, long length)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (offset < 0 || length < 0 || offset + length > Capacity)
            throw new TickBusLayoutException(
                $"共有メモリの範囲外を読もうとしました（offset={offset} length={length} capacity={Capacity}）");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ptr != null)
        {
            _view.SafeMemoryMappedViewHandle.ReleasePointer();
            _ptr = null;
        }
        _view.Dispose();
        _mmf.Dispose();
    }
}
