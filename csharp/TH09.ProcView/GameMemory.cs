using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using TH09.ProcView.Interop;

namespace TH09.ProcView;

/// <summary>ゲームのメモリを読むインターフェース。書くメソッドはない。</summary>
/// <remarks>用意した値を返す実装に差し替えるとゲームを起動せずにアドレスの計算や表示を検査できる（<c>--dump-monitor … --mem</c>）。</remarks>
public interface IGameMemory
{
    /// <summary><paramref name="address"/>から4バイトをint32として読む。読めなければ<paramref name="value"/>は0になる。</summary>
    /// <returns>読めたかどうか。0は実際にある値（CPU設定表のレベル0など）なので、<paramref name="value"/>が0かどうかでは判断できない。</returns>
    bool TryReadInt32(uint address, out int value);

    /// <summary><paramref name="address"/>から<paramref name="size"/>バイトをまとめて読む。読めなければ<paramref name="value"/>は空になる。</summary>
    /// <remarks>組で使う値（メニューの<c>stage_offsets</c>の40バイトや<c>cell_occupancy</c>の200バイト）を読むのに使う。1つずつ読むと読んでいる間にゲームが書き換えて新旧の値が混ざるため。</remarks>
    /// <returns>全部読めたかどうか。</returns>
    bool TryReadBytes(uint address, int size, out byte[] value);
}

/// <summary>動いている<c>th09.exe</c>のメモリを読む。</summary>
/// <remarks>
/// プロセスは読み取りと問い合わせの権限だけで開く。書き込み・メモリの確保・実行の権限は要求しない。
/// pidは呼ぶ側が渡す。ゲームが終わると同じpidが別のプロセスに使われることがある。呼ぶ側は毎回pidを調べ、変わっていたら開き直す。
/// このクラスは<c>th09.exe</c>を探さない。呼ぶ側が選んだものとは別の<c>th09.exe</c>を読まないようにするため。
/// 読むアドレスは呼ぶ側が渡す。ネット対戦の接続先のIPアドレス（<c>adonis2 + 0x3BB94</c>）は個人情報なので読まない。
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class ProcessMemory : IGameMemory, IDisposable
{
    private nint _handle;

    private ProcessMemory(nint handle, int pid)
    {
        _handle = handle;
        Pid = pid;
    }

    /// <summary>開いているプロセスのpid。</summary>
    public int Pid { get; }

    /// <summary>まだ閉じていないか。</summary>
    public bool IsOpen => _handle != 0;

    /// <summary>プロセスを開く。開けなければ<c>null</c>。画面の更新（15Hz）のたびに呼ばれるので例外は投げない。</summary>
    /// <param name="pid"><c>th09.exe</c>のpid。<see cref="ProcessLookup.FindPid"/>で調べる。</param>
    /// <param name="error">開けなかったときのWin32のエラー番号。開けたときと<paramref name="pid"/>が0以下のときは0。</param>
    public static ProcessMemory? TryOpen(int pid, out int error)
    {
        error = 0;
        if (pid <= 0) return null;
        var handle = NativeMethods.OpenProcess(
            NativeMethods.ProcessVmRead | NativeMethods.ProcessQueryLimitedInformation,
            0, (uint)pid);
        if (handle == 0)
        {
            error = Marshal.GetLastWin32Error();
            return null;
        }
        return new ProcessMemory(handle, pid);
    }

    /// <inheritdoc/>
    public bool TryReadInt32(uint address, out int value)
    {
        value = 0;
        // ReadProcessMemoryの宣言はバイト列用の1つだけなので4バイト読んで組み立てる
        Span<byte> word = stackalloc byte[sizeof(int)];
        if (!TryRead(address, word)) return false;
        value = BinaryPrimitives.ReadInt32LittleEndian(word);
        return true;
    }

    /// <inheritdoc/>
    public bool TryReadBytes(uint address, int size, out byte[] value)
    {
        value = [];
        if (size <= 0) return false;
        var buffer = new byte[size];
        if (!TryRead(address, buffer)) return false;
        value = buffer;
        return true;
    }

    /// <summary><paramref name="buffer"/>の長さの分だけ読む。一部しか読めなければ<paramref name="buffer"/>を0に戻す。</summary>
    /// <returns>全部読めたかどうか。</returns>
    private bool TryRead(uint address, Span<byte> buffer)
    {
        if (_handle == 0 || buffer.Length == 0) return false;
        var ok = NativeMethods.ReadProcessMemory(_handle, (nint)address, ref buffer[0],
                                                 (nuint)buffer.Length, out var read);
        if (ok != 0 && read == (nuint)buffer.Length) return true;
        buffer.Clear();
        return false;
    }

    /// <summary>プロセスのハンドルを閉じる。閉じた後に読むと例外ではなく<c>false</c>が返る。</summary>
    public void Dispose()
    {
        var handle = _handle;
        _handle = 0;
        if (handle != 0) NativeMethods.CloseHandle(handle);
        GC.SuppressFinalize(this);
    }

    /// <summary><see cref="Dispose"/>を呼び忘れてもハンドルを閉じる。監視の画面は何度も開閉されるため。</summary>
    ~ProcessMemory() => Dispose();
}
