using System.Buffers.Binary;
using System.Globalization;
using System.IO.MemoryMappedFiles;
using TH09.TickBus;
using W = TH09.Generated.TickWords;

namespace TH09.BusHost;

/// <summary>Tick Busと座標リングの共有メモリを用意する。なければ作り、使用中ならそのまま開き、残骸なら初期化する。</summary>
/// <remarks>
/// DLLは共有メモリを開くだけで作らないので監視や走査をするDriveのプロセスが先に作る。戻り値の<see cref="BusSeat"/>は記録が終わるまで持っておく。
/// このクラスが書くのは初期ヘッダの256バイトだけ。ヘッダには入力コマンドの項目（<c>cmd_*</c>）もあるが、コマンドを書くのは<c>TH09.Drive</c>の役目。
/// </remarks>
public static class TickBusHost
{
    /// <summary><c>write_index</c>が進むかを見るときに待つ時間（ミリ秒）。使い方は<see cref="LiveWriterProbe"/>を参照。</summary>
    public const int LiveProbeMilliseconds = 250;

    /// <summary>本番のTick Bus（<c>Local\TH09TickBus</c>）を用意する。</summary>
    public static BusSeat EnsureHosted(Action<string> log, bool forceReset = false)
        => EnsureHosted(TickBusReader.DefaultName, log, forceReset);

    /// <summary>名前を指定してTick Busを用意する。検査では必ず本番と違う名前を渡す。</summary>
    /// <param name="name">共有メモリの名前。本番は<see cref="TickBusReader.DefaultName"/>。</param>
    /// <param name="log">初期化したか既にあるものを開いたかを書くログ。気づかないうちに初期化されるのを防ぐため省略できない。</param>
    /// <param name="forceReset">使用中かを見ずに初期化するかどうか。残骸のプロセス番号が別のプロセスに使い回されて使用中と誤判定されたときに使う。</param>
    public static BusSeat EnsureHosted(string name, Action<string> log, bool forceReset = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(log);
        var section = OpenSection(name, TickBusLayout.TotalSize, "共有メモリ");
        try
        {
            if (!forceReset)
            {
                // 使用中のものを初期化するとwrite_indexとcmd_*が巻き戻り、先に動いていた監視がエラーも出さずに記録できなくなる
                string reason = LiveWriterProbe.TickBusLiveReason(section);
                if (reason.Length > 0)
                {
                    var live = new TickBusHeader(
                        LiveWriterProbe.ReadHeaderWords(section, TickBusLayout.HeaderSize));
                    string brief = LiveWriterProbe.TickBusBrief(live);
                    if (live.HookState == W.HookStates.Armed)
                    {
                        // ARMEDのままではtickが届かないので警告する。使用中なので初期化はしない
                        log($"警告: ARMEDのTick Busに相乗りしました（初期化しません: {reason} / {brief}）。"
                            + "フックは接続済みですがレコードをpublishしていないので **tickは来ません**。"
                            + "th09_inject.exe --run でRUNNINGにするか、"
                            + "このBusを使っている別ツールを終了してください。");
                        return new BusSeat(name, TickBusLayout.TotalSize, SeatOutcome.JoinedArmed, section);
                    }
                    log($"稼働中のTick Busに相乗りしました（初期化しません: {reason} / {brief}）。");
                    return new BusSeat(name, TickBusLayout.TotalSize, SeatOutcome.Joined, section);
                }
            }
            // write_indexが巻き戻って読み手やフックと食い違うことがあるので消える値をログに残す
            var old = new TickBusHeader(
                LiveWriterProbe.ReadHeaderWords(section, TickBusLayout.HeaderSize));
            log($"Tick Busを初期化します（{(forceReset ? "force_reset指定 / " : "")}"
                + $"旧ヘッダ: {LiveWriterProbe.TickBusBrief(old)}）");
            WriteInitialHeader(section, InitialTickBusHeader());
            return new BusSeat(name, TickBusLayout.TotalSize,
                               forceReset ? SeatOutcome.ForcedReset : SeatOutcome.Initialized, section);
        }
        catch
        {
            section.Dispose();
            throw;
        }
    }

    /// <summary>本番の座標リング（<c>Local\TH09TickCoord</c>）を用意する。Tick Busとは別の共有メモリ。</summary>
    public static BusSeat EnsureCoordHosted(Action<string> log, bool forceReset = false, bool enable = true)
        => EnsureCoordHosted(CoordLayout.DefaultName, log, forceReset, enable);

    /// <summary>名前を指定して座標リングを用意する。検査では必ず本番と違う名前を渡す。</summary>
    /// <param name="enable">DLLに座標を書かせるか。<c>false</c>ならDLLは座標リングを開いても書かない。初期化するときに書く値なので、使用中の座標リングをそのまま開いたときは変わらない。</param>
    public static BusSeat EnsureCoordHosted(string name, Action<string> log,
                                            bool forceReset = false, bool enable = true)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(log);
        var section = OpenSection(name, CoordLayout.TotalSize, "座標リング");
        try
        {
            if (!forceReset)
            {
                // 使用中のものを初期化するとwrite_indexが巻き戻り、動いている監視の被弾窓が壊れる
                string reason = LiveWriterProbe.CoordLiveReason(section);
                if (reason.Length > 0)
                {
                    var live = new CoordBusHeader(
                        LiveWriterProbe.ReadHeaderWords(section, CoordLayout.HeaderSize));
                    // ARMEDでも同じ文にする。ARMEDであることはreasonに入っている
                    log($"稼働中の座標リングに相乗りしました（初期化しません: {reason}）");
                    return new BusSeat(name, CoordLayout.TotalSize,
                                       live.CoordState == W.HookStates.Armed
                                           ? SeatOutcome.JoinedArmed : SeatOutcome.Joined,
                                       section);
                }
            }
            var old = new CoordBusHeader(
                LiveWriterProbe.ReadHeaderWords(section, CoordLayout.HeaderSize));
            string mb = (CoordLayout.TotalSize / 1e6).ToString("F1", CultureInfo.InvariantCulture);
            log($"座標リングを初期化します（{CoordLayout.Slots}スロット / {mb}MB / enable={(enable ? 1 : 0)}）"
                + $"（{(forceReset ? "force_reset指定 / " : "")}"
                + $"旧ヘッダ: {LiveWriterProbe.CoordBrief(old)}）");
            WriteInitialHeader(section, InitialCoordHeader(enable));
            return new BusSeat(name, CoordLayout.TotalSize,
                               forceReset ? SeatOutcome.ForcedReset : SeatOutcome.Initialized, section);
        }
        catch
        {
            section.Dispose();
            throw;
        }
    }


    private static MemoryMappedFile OpenSection(string name, long size, string what)
    {
        try
        {
            return MemoryMappedFile.CreateOrOpen(name, size);
        }
        catch (Exception exc) when (exc is IOException or UnauthorizedAccessException
                                        or ArgumentException)
        {
            throw new TickBusLayoutException($"{what}を開けません（{name}）: {exc.Message}");
        }
    }

    /// <summary>初期ヘッダを1回で書く。</summary>
    /// <remarks>書き込めるビューはこの中で閉じる。項目を選んで書く引数は付けない。付けると入力コマンドも書けてしまう。</remarks>
    private static void WriteInitialHeader(MemoryMappedFile section, byte[] blob)
    {
        using var stream = section.CreateViewStream(0, blob.Length, MemoryMappedFileAccess.ReadWrite);
        stream.Write(blob, 0, blob.Length);
        stream.Flush();
    }

    /// <summary>Tick Busの初期ヘッダ。レイアウトを表す4つの値を入れる。DLLが書く項目は0のままにする。</summary>
    private static byte[] InitialTickBusHeader()
    {
        var blob = new byte[TickBusLayout.HeaderSize];
        Put(blob, TickBusHeaderOffset(W.Header.Magic), TickBusLayout.Magic);
        Put(blob, TickBusHeaderOffset(W.Header.Version), TickBusLayout.Version);
        Put(blob, TickBusHeaderOffset(W.Header.RecordSize), (uint)TickBusLayout.RecordSize);
        Put(blob, TickBusHeaderOffset(W.Header.Capacity), (uint)TickBusLayout.Capacity);
        return blob;
    }

    /// <summary>座標リングの初期ヘッダ。レイアウトを表す5つの値と<c>enable</c>を入れる。</summary>
    /// <remarks><c>TickWords</c>にはTick Busの項目名しかないので名前を文字で書く。間違えると<see cref="CoordHeaderOffset"/>が例外を出す。</remarks>
    private static byte[] InitialCoordHeader(bool enable)
    {
        var blob = new byte[CoordLayout.HeaderSize];
        Put(blob, CoordHeaderOffset("magic"), CoordLayout.Magic);
        Put(blob, CoordHeaderOffset("version"), CoordLayout.Version);
        Put(blob, CoordHeaderOffset("record_size"), (uint)CoordLayout.RecordSize);
        Put(blob, CoordHeaderOffset("capacity"), (uint)CoordLayout.Capacity);
        Put(blob, CoordHeaderOffset("slot_count"), (uint)CoordLayout.Slots);
        Put(blob, CoordHeaderOffset("enable"), enable ? 1u : 0u);
        return blob;
    }

    private static int TickBusHeaderOffset(string name)
        => Offset(TickBusLayout.HeaderFields, name, "Tick Bus");

    private static int CoordHeaderOffset(string name)
        => Offset(CoordLayout.HeaderFields, name, "座標リング");

    private static int Offset((string Name, int Offset)[] table, string name, string what)
    {
        foreach (var (n, off) in table)
            if (string.Equals(n, name, StringComparison.Ordinal))
                return off;
        throw new TickBusLayoutException($"{what}のヘッダに{name}という語がありません");
    }

    private static void Put(byte[] blob, int offset, uint value)
        => BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(offset, 4), value);
}
