namespace TH09.TickBus;

/// <summary>座標リングの共有メモリを読み取り専用で開く。共有メモリを作ることも<c>enable</c>を書き換えることもできない。</summary>
public sealed class CoordBusReader : IDisposable
{
    private readonly SharedMemoryView _view;

    public string Name { get; }

    private CoordBusReader(string name, SharedMemoryView view)
    {
        Name = name;
        _view = view;
    }

    /// <summary>ヘッダを検証せずに開く。</summary>
    public static CoordBusReader Open(string name)
    {
        var view = SharedMemoryView.OpenReadOnly(name);
        try
        {
            if (view.Capacity < CoordLayout.TotalSize)
                throw new TickBusLayoutException(
                    $"座標リングが小さすぎます（{view.Capacity}B / 期待{CoordLayout.TotalSize}B以上）。");
        }
        catch
        {
            view.Dispose();
            throw;
        }
        return new CoordBusReader(name, view);
    }

    /// <summary>開いてヘッダを検証する。</summary>
    public static CoordBusReader OpenVerified(string name)
    {
        var bus = Open(name);
        try
        {
            CoordLayout.VerifyHeader(bus.ReadHeader());
        }
        catch
        {
            bus.Dispose();
            throw;
        }
        return bus;
    }

    public CoordBusHeader ReadHeader()
    {
        var words = new uint[CoordLayout.HeaderSize / 4];
        _view.ReadWords(0, words);
        return new CoordBusHeader(words);
    }

    /// <summary>DLLが次に書く通し番号。</summary>
    public uint ReadWriteIndex() => _view.ReadUInt32(0x10);

    /// <summary>レコードの先頭と末尾にある通し番号を読む。</summary>
    /// <remarks>
    /// DLLは書き始めに先頭を0xFFFFFFFFにして、書き終わったら末尾・先頭の順に通し番号を書く。
    /// 両方が読みたい番号と同じならそのレコードは書き終わっていてまだ上書きされていない。
    /// </remarks>
    public (uint Begin, uint End) ReadSeqPair(uint index)
    {
        long off = CoordLayout.RecordOffset(index);
        return (_view.ReadUInt32(off), _view.ReadUInt32(off + CoordLayout.RecordSize - 4));
    }

    public void ReadRecordBytes(uint index, Span<byte> dest) => _view.ReadBytes(CoordLayout.RecordOffset(index), dest);

    /// <summary>連続した<paramref name="count"/>件のレコードを1つの配列にコピーする。</summary>
    public byte[] ReadBytesRun(uint first, int count)
    {
        var buf = new byte[(long)count * CoordLayout.RecordSize];
        int head = (int)(first & CoordLayout.IndexMask);
        int room = CoordLayout.Capacity - head;
        long off = CoordLayout.RecordOffset(first);
        if (count <= room)
        {
            _view.ReadBytes(off, buf);
            return buf;
        }
        // リングの末尾まで読んだら続きを先頭から読む
        int firstBytes = room * CoordLayout.RecordSize;
        _view.ReadBytes(off, buf.AsSpan(0, firstBytes));
        int rest = count - room;
        _view.ReadBytes(CoordLayout.HeaderSize, buf.AsSpan(firstBytes, rest * CoordLayout.RecordSize));
        return buf;
    }

    public void Dispose() => _view.Dispose();
}

/// <summary>被弾窓を1tickも読めなかった理由。</summary>
/// <remarks>
/// 対処が違うので分ける。<see cref="Overrun"/>は読むのが遅いかリングが小さいと起きる。
/// <see cref="Unwritten"/>は読むのが早すぎると起きる。リングを大きくしても直らない。
/// </remarks>
public enum CoordMiss
{
    /// <summary>読む前か読んでいる間に新しいレコードで上書きされた。</summary>
    Overrun,

    /// <summary>要求したtickがまだ書かれていない。</summary>
    Unwritten,
}

/// <summary>座標リングから読んだ連続するtickのレコード。</summary>
/// <remarks>
/// 要求した件数より少ないときの内訳は次の3つ。合計は<c>RequestedCount - Count</c>と同じになる。
/// <c>SkippedHead</c> = 先頭で上書きされていた件数
/// <c>StoppedTicks</c> = 途中の壊れたレコードから後ろの使わなかった件数
/// <c>UnwrittenTail</c> = まだ書かれていなかった件数
/// </remarks>
public sealed class CoordWindow
{
    /// <summary>読めた先頭のレコードの通し番号。</summary>
    public required uint First { get; init; }
    public required int Count { get; init; }
    /// <summary><see cref="Count"/>件のレコードをつないだバイト列。</summary>
    public required byte[] Raw { get; init; }
    public required uint RequestedFirst { get; init; }
    public required int RequestedCount { get; init; }
    public required int SkippedHead { get; init; }
    public required int StoppedTicks { get; init; }
    public required int UnwrittenTail { get; init; }
    /// <summary>読み終えた時点で先頭のレコードが上書きされるまでの残りtick数。測れなければ<c>null</c>。</summary>
    public required long? Slack { get; init; }
    /// <summary>途中で見つけた壊れたレコードの通し番号。なければ<c>null</c>。</summary>
    public required uint? StoppedAt { get; init; }
}

/// <summary>座標リングから連続するtickのレコードを読む。</summary>
/// <remarks>
/// DLLは読む側を待たずに書き続けるので、読む前にも読んでいる間にも古いレコードから上書きされる。
/// 壊れた座標を返さないようにコピーの前と後に通し番号を調べる。
/// 通し番号は主リングと共通なので主リングのレコードの<c>seq_begin</c>をそのまま渡せる。
/// </remarks>
public sealed class CoordRingReader(CoordBusReader bus, int margin = CoordRingReader.DefaultMargin)
{
    /// <summary>もうすぐ上書きされるとみなして避けるレコードの数。被弾窓を1つコピーする間にDLLが書き進む分の余裕。</summary>
    public const int DefaultMargin = 64;

    private const uint U32Max = 0xFFFFFFFFu;
    private const uint HalfSpace = U32Max / 2;   // 符号なしの差がこれ以上なら負の差とみなす

    private readonly CoordBusReader _bus = bus;

    /// <summary>通し番号が合わなかったレコードの数。上書きされていたレコードも含む。</summary>
    public long TornRecords { get; private set; }
    public long ReadTicks { get; private set; }

    /// <summary>コピーしている間に上書きされて結果を捨てた回数。</summary>
    public long RacedReads { get; private set; }

    /// <summary><see cref="LastSlack"/>の今までの最小値。</summary>
    public long? MinSlack { get; private set; }
    /// <summary>直近の<see cref="ReadWindow"/>で先頭のレコードが上書きされるまでに残っていたtick数（<see cref="SlackOf"/>）。測れなければ<c>null</c>。</summary>
    public long? LastSlack { get; private set; }

    /// <summary>直近の<see cref="ReadWindow"/>が<c>null</c>を返した理由。読めたら<c>null</c>。</summary>
    public CoordMiss? LastMiss { get; private set; }

    public uint WriteIndex => _bus.ReadWriteIndex();

    /// <summary>通し番号<paramref name="first"/>のレコードが上書きされるまでの残りtick数。0以下なら上書き済み。</summary>
    /// <remarks>通し番号は2^32で0に戻るので差は符号なしで計算する。</remarks>
    public long SlackOf(uint first, uint writeIndex)
    {
        uint behind = unchecked(writeIndex - first);
        if (behind >= HalfSpace) behind = 0;      // まだ書かれていない
        return CoordLayout.Capacity - (long)behind;
    }

    private void NoteSlack(long slack)
    {
        LastSlack = slack;
        if (MinSlack is null || slack < MinSlack) MinSlack = slack;
    }

    /// <summary>上書きされる心配をせずに読める最も古い通し番号。</summary>
    public uint OldestIndex(uint? writeIndex = null)
    {
        uint wi = writeIndex ?? WriteIndex;
        long keep = Math.Max(0, CoordLayout.Capacity - margin);
        return unchecked(wi - (uint)Math.Min(wi, keep));
    }

    private bool SeqOk(uint idx)
    {
        var (begin, end) = _bus.ReadSeqPair(idx);
        return begin == idx && end == idx;
    }

    /// <summary>通し番号<paramref name="first"/>から<paramref name="count"/>件を読む。1件も読めなければ<c>null</c>を返す。理由は<see cref="LastMiss"/>に入れる。</summary>
    /// <remarks>先頭が上書きされていたら残っているレコードから読む。途中に壊れたレコードがあればその手前までを返す。</remarks>
    public CoordWindow? ReadWindow(uint first, int count)
    {
        // 前回の値が残っていると残りtick数を測れなかったときに今回の値と取り違える
        LastSlack = null;
        LastMiss = null;
        int want = count;
        if (want <= 0) return null;

        uint wi = WriteIndex;
        // まだ書かれていないtickを除く
        uint lastWritten = unchecked(wi - 1);
        uint avail = unchecked(lastWritten - first);
        if (wi == 0 || avail >= HalfSpace)
        {
            LastMiss = CoordMiss.Unwritten;    // 先頭のtickがまだ書かれていない
            return null;
        }
        int usable = (int)Math.Min(want, (long)avail + 1);
        int unwrittenTail = want - usable;

        uint start = first;
        int skipped = 0;
        while (skipped < usable && !SeqOk(start))
        {
            // 古いレコードから上書きされるので上書きされたレコードは必ず先頭に集まる
            TornRecords++;
            start = unchecked(start + 1);
            skipped++;
        }
        if (skipped >= usable)
        {
            // すべて上書きされていた。残りtick数が負ならその分だけリングの長さが足りない
            NoteSlack(SlackOf(first, wi));
            LastMiss = CoordMiss.Overrun;
            return null;
        }

        int limit = usable - skipped;
        int got = 0;
        while (got < limit && SeqOk(unchecked(start + (uint)got))) got++;
        bool stopped = got < limit;
        if (stopped) TornRecords++; // 上書きされる位置ではないのに壊れているのはDLL側の異常。間を飛ばしてつなぐことはしない

        byte[] raw = _bus.ReadBytesRun(start, got);

        // コピーしている間も先頭から上書きされる。先頭が無事なら全部無事
        long? slack;
        try
        {
            slack = SlackOf(start, WriteIndex);
        }
        catch (Exception)   // ヘッダが読めない
        {
            slack = null;
        }
        if (!SeqOk(start))
        {
            RacedReads++;
            if (slack is not null) NoteSlack(slack.Value);
            LastMiss = CoordMiss.Overrun;
            return null;    // 壊れた座標を保存するより被弾窓を1つ失う方がよい
        }
        if (slack is not null) NoteSlack(slack.Value);
        ReadTicks += got;
        return new CoordWindow
        {
            First = start,
            Count = got,
            Raw = raw,
            RequestedFirst = first,
            RequestedCount = want,
            SkippedHead = skipped,
            Slack = slack,
            StoppedTicks = limit - got,
            UnwrittenTail = unwrittenTail,
            StoppedAt = stopped ? unchecked(start + (uint)got) : null,
        };
    }
}
