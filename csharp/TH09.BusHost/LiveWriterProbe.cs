using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using TH09.TickBus;
using W = TH09.Generated.TickWords;

namespace TH09.BusHost;

/// <summary>既にある共有メモリが使用中か、前の実行の残骸かを見分ける。</summary>
/// <remarks>
/// 1. ヘッダが今のレイアウトと違えば残骸
/// 2. フックがRUNNINGかARMEDで、書いたゲームのプロセスが生きていれば使用中
/// 3. 少し待って<c>write_index</c>が進めば使用中。進まなければ残骸
/// 3だけで判定するとゲームがロード中・ポーズ中・ウィンドウのドラッグ中でtickを止めているときに残骸と間違える。ARMEDのときも<c>write_index</c>は進まない。
/// 使用中のものを残骸と間違えて初期化すると動いている監視がエラーも出さずに記録できなくなる。逆の間違いなら読めないだけで<c>forceReset</c>で直せる。そのため迷ったら使用中とみなす。
/// </remarks>
internal static class LiveWriterProbe
{
    /// <summary>ヘッダ（256バイト）をu32の並びとして読む。</summary>
    /// <remarks><c>ReadArray&lt;T&gt;()</c>はNativeAOTで警告が出るのでストリームで読む。</remarks>
    internal static uint[] ReadHeaderWords(MemoryMappedFile section, int headerSize)
    {
        var bytes = new byte[headerSize];
        using (var stream = section.CreateViewStream(0, headerSize, MemoryMappedFileAccess.Read))
            stream.ReadExactly(bytes);
        return MemoryMarshal.Cast<byte, uint>(bytes).ToArray();
    }

    /// <summary>Tick Busが使用中ならその理由を返す。残骸なら空文字。</summary>
    internal static string TickBusLiveReason(MemoryMappedFile section)
    {
        var h = new TickBusHeader(ReadHeaderWords(section, TickBusLayout.HeaderSize));
        // magic / version / record_size / capacityのどれかが違う。作ったばかりで中身が空のときもここで決まる
        if (TickBusLayout.RejectReason(h) is not null) return "";
        // tickが止まっていても使用中とみなす。ここで決まれば待たないのでtickを取りこぼさない
        uint state = h.HookState;
        if ((state == W.HookStates.Running || state == W.HookStates.Armed) && PidAlive(h.GamePid))
            return $"hook_state={W.HookStates.Text(state)} かつpid={h.GamePid} が生存";
        // 等速（60Hz）なら0.25秒で約15tick進む
        uint first = h.WriteIndex;
        Thread.Sleep(TickBusHost.LiveProbeMilliseconds);
        var again = new TickBusHeader(ReadHeaderWords(section, TickBusLayout.HeaderSize));
        if (again.WriteIndex != first) return "write_indexが進行中";
        return "";
    }

    /// <summary>座標リングが使用中ならその理由を返す。残骸なら空文字。</summary>
    internal static string CoordLiveReason(MemoryMappedFile section)
    {
        var h = new CoordBusHeader(ReadHeaderWords(section, CoordLayout.HeaderSize));
        // slot_countも比べる。枠の数が違うリングに書かれると座標が別のスロットに入ってしまう
        if (CoordLayout.RejectReason(h) is not null) return "";
        uint state = h.CoordState;
        if ((state == W.HookStates.Running || state == W.HookStates.Armed) && PidAlive(h.GamePid))
            return $"coord_state={W.HookStates.Text(state)} かつpid={h.GamePid} が生存";
        uint first = h.WriteIndex;
        Thread.Sleep(TickBusHost.LiveProbeMilliseconds);
        var again = new CoordBusHeader(ReadHeaderWords(section, CoordLayout.HeaderSize));
        if (again.WriteIndex != first) return "write_indexが進行中";
        return "";
    }

    /// <summary>ログに出すヘッダの要点。初期化した理由と消えた値を後から追うために使う。</summary>
    internal static string TickBusBrief(TickBusHeader h)
        => $"magic=0x{h.Magic:X8} write_index={h.WriteIndex} "
           + $"hook_state={W.HookStates.Text(h.HookState)} game_pid={h.GamePid}";

    internal static string CoordBrief(CoordBusHeader h)
        => $"magic=0x{h.Magic:X8} write_index={h.WriteIndex} "
           + $"coord_state={W.HookStates.Text(h.CoordState)} game_pid={h.GamePid}";

    /// <summary>プロセスが生きているか。判断できなければ共有メモリを初期化しないように<c>true</c>を返す。</summary>
    /// <remarks><c>OpenProcess</c>を呼ばないのはほかのプロセスを読めるアセンブリを<c>TH09.ProcView</c>だけに限っているため。</remarks>
    internal static bool PidAlive(uint pid)
    {
        // intに入らない番号のプロセスはWindowsに存在しない
        if (pid == 0 || pid > int.MaxValue) return false;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return !proc.HasExited;
        }
        catch (ArgumentException)
        {
            return false; // プロセスが存在しない
        }
        catch (Exception)
        {
            return true; // 調べられないので生きているとみなす
        }
    }
}
