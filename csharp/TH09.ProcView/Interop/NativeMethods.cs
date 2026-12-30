using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace TH09.ProcView.Interop;

/// <summary>このアセンブリが呼ぶWin32 API。メモリの読み取り用が3つとプロセスやモジュールの列挙用が5つ。</summary>
/// <remarks>
/// ゲームに影響するAPIは宣言しない（メモリへの書き込み・メモリの確保・保護の変更・スレッドの作成・入力の送信・ウィンドウの操作・プロセスの起動と終了）。宣言がなければ誤って呼ぶこともできない。
/// 宣言の一覧と<c>OpenProcess</c>に渡す権限は<c>test_procview.py</c>が検査する。
/// <c>[LibraryImport]</c>は<c>AllowUnsafeBlocks</c>を要求する（SYSLIB1062）ので<c>[DllImport]</c>を使う。
/// 引数と戻り値はマーシャリングの要らない型だけにする。BOOLは<c>bool</c>にするとマーシャリングが要るので<c>int</c>で受けて0と比べる。
/// </remarks>
[SupportedOSPlatform("windows")]
internal static class NativeMethods
{
    /// <summary><c>PROCESS_VM_READ</c>。プロセスのメモリを読む権限。</summary>
    /// <remarks>書き込みに要る<c>PROCESS_VM_WRITE</c>（<c>0x0020</c>）と<c>PROCESS_VM_OPERATION</c>（<c>0x0008</c>）は定数も置かない。後から使われるのを防ぐため。</remarks>
    public const uint ProcessVmRead = 0x0010;

    /// <summary><c>PROCESS_QUERY_LIMITED_INFORMATION</c>。プロセスの名前と終了コードだけを問い合わせる権限。</summary>
    /// <remarks>
    /// もっと広い<c>PROCESS_QUERY_INFORMATION</c>（<c>0x0400</c>）はなくても足りるので使わない。
    /// メモリを読むには<c>PROCESS_VM_READ</c>も要る。<see cref="ProcessMemory"/>は両方を付けて開く。
    /// </remarks>
    public const uint ProcessQueryLimitedInformation = 0x1000;

    /// <summary>ハンドルを開く。開けなければ0。</summary>
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    public static extern nint OpenProcess(uint desiredAccess, int inheritHandle, uint processId);

    /// <summary>メモリをバイト列として読む。失敗したら0を返す。<paramref name="read"/>（読めたバイト数）が<paramref name="size"/>と同じかも見る。</summary>
    /// <remarks>4バイト読む形などの別の宣言を足さない。長さの照合を<see cref="ProcessMemory"/>の1か所で済ませるため。同じ名前の宣言を足すと<c>test_procview.py</c>も落ちる。</remarks>
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    public static extern int ReadProcessMemory(nint process, nint address,
                                               ref byte buffer, nuint size, out nuint read);

    /// <summary>ハンドルを閉じる。</summary>
    [DllImport("kernel32.dll", ExactSpelling = true)]
    public static extern int CloseHandle(nint handle);

    // ── プロセスとモジュールの列挙（Toolhelp） ───────────────────────────────────
    //   pidを渡すだけで動くのでプロセスのハンドルは開かない。
    //   構造体の並びとフラグの値はWindowsの定義（tlhelp32.h）と同じにする。

    /// <summary><c>INVALID_HANDLE_VALUE</c>。<see cref="CreateToolhelp32Snapshot"/>が失敗したときの戻り値。</summary>
    public static readonly nint InvalidHandle = -1;

    public const uint Th32csSnapProcess = 0x00000002;

    public const uint Th32csSnapModule = 0x00000008;

    // 64bitのアプリから32bitのプロセス（th09.exe）のモジュールを列挙するのに要る
    public const uint Th32csSnapModule32 = 0x00000010;

    /// <summary>プロセス／モジュールの一覧のスナップショットを1つ作る。失敗すると<see cref="InvalidHandle"/>。</summary>
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    public static extern nint CreateToolhelp32Snapshot(uint flags, uint processId);

    /// <summary>一覧の1件目を取得する。0なら取得に失敗した。プロセスが存在しないという意味ではない。</summary>
    [DllImport("kernel32.dll", ExactSpelling = true)]
    public static extern int Process32FirstW(nint snapshot, ref ProcessEntry32W entry);

    /// <summary>一覧の次の1件を取得する。0なら終わり。</summary>
    [DllImport("kernel32.dll", ExactSpelling = true)]
    public static extern int Process32NextW(nint snapshot, ref ProcessEntry32W entry);

    /// <summary>モジュールの一覧の1件目を取得する。0なら取得に失敗した。</summary>
    [DllImport("kernel32.dll", ExactSpelling = true)]
    public static extern int Module32FirstW(nint snapshot, ref ModuleEntry32W entry);

    /// <summary>モジュールの一覧の次の1件を取得する。0なら終わり。</summary>
    [DllImport("kernel32.dll", ExactSpelling = true)]
    public static extern int Module32NextW(nint snapshot, ref ModuleEntry32W entry);

    // 固定長のWCHAR配列。charにするとCharSetの指定でマーシャリングが変わるのでushortにする
    [InlineArray(260)]
    internal struct Wchar260
    {
        private ushort _element0;
    }

    [InlineArray(256)]
    internal struct Wchar256
    {
        private ushort _element0;
    }

    // PROCESSENTRY32W。Windowsの定義と同じ並びにする。th32DefaultHeapIDはULONG_PTR（64bitでは8バイト）。Sizeは呼ぶ前に入れる
    [StructLayout(LayoutKind.Sequential)]
    internal struct ProcessEntry32W
    {
        public uint Size;
        public uint CntUsage;
        public uint ProcessId;
        public nuint DefaultHeapId;
        public uint ModuleId;
        public uint CntThreads;
        public uint ParentProcessId;
        public int PriClassBase;
        public uint Flags;
        public Wchar260 ExeFile;
    }

    // MODULEENTRY32W。Windowsの定義と同じ並びにする。Sizeは呼ぶ前に入れる。ModBaseAddrとHModuleは使わない
    [StructLayout(LayoutKind.Sequential)]
    internal struct ModuleEntry32W
    {
        public uint Size;
        public uint ModuleId;
        public uint ProcessId;
        public uint GlblCntUsage;
        public uint ProcCntUsage;
        public nint ModBaseAddr;
        public uint ModBaseSize;
        public nint HModule;
        public Wchar256 Module;
        public Wchar260 ExePath;
    }
}
