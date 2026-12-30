namespace TH09.TickBus;

/// <summary>主リング（Tick Bus）の共有メモリを読み取り専用で開く。共有メモリを作ることはできない。</summary>
public sealed class TickBusReader : IDisposable
{
    /// <summary>本番の共有メモリの名前。検査で作る共有メモリには使わない。動作中の記録を壊すおそれがあるため。</summary>
    public const string DefaultName = @"Local\TH09TickBus";

    private readonly SharedMemoryView _view;

    public string Name { get; }

    private TickBusReader(string name, SharedMemoryView view)
    {
        Name = name;
        _view = view;
    }

    /// <summary>開いてヘッダを検証する。合わなければレコードを読まずに例外を出す。</summary>
    public static TickBusReader OpenVerified(string name)
    {
        var bus = Open(name);
        try
        {
            TickBusLayout.VerifyHeader(bus.ReadHeader());
        }
        catch
        {
            bus.Dispose();
            throw;
        }
        return bus;
    }

    /// <summary>ヘッダを検証せずに開く。拒否する前にヘッダの中身を表示したいときに使う。</summary>
    public static TickBusReader Open(string name)
    {
        var view = SharedMemoryView.OpenReadOnly(name);
        try
        {
            // 小さすぎる共有メモリはヘッダを読めてもレコードが範囲の外になるので先に調べる
            if (view.Capacity < TickBusLayout.TotalSize)
                throw new TickBusLayoutException(
                    $"共有メモリが小さすぎます（{view.Capacity}B / 期待{TickBusLayout.TotalSize}B以上）。" +
                    "Tick Busではないか、世代が違います。");
        }
        catch
        {
            view.Dispose();
            throw;
        }
        return new TickBusReader(name, view);
    }

    public TickBusHeader ReadHeader()
    {
        var words = new uint[TickBusLayout.HeaderWordCount];
        _view.ReadWords(0, words);
        return new TickBusHeader(words);
    }

    /// <summary>DLLが次に書く通し番号。</summary>
    public uint ReadWriteIndex()
        => _view.ReadUInt32(TH09.Generated.TickWords.Header.WriteIndexOffset);

    /// <summary>通し番号<paramref name="index"/>の位置にあるレコードをコピーする。書き終わっているかと上書きされていないかは調べない。</summary>
    public void ReadRecordWords(uint index, Span<uint> dest)
        => _view.ReadWords(TickBusLayout.RecordOffset(index), dest);

    public void Dispose() => _view.Dispose();
}

/// <summary>主リングから未読のレコードを順に読む。</summary>
/// <remarks>
/// DLLは読む側を待たずに書き続けるので読むのが遅れると未読のレコードが上書きされる。
/// レコードの先頭と末尾の通し番号が読みたい番号と違えば壊れているとみなして捨てる。
/// 壊れたレコードは読み直さずに必ず先へ進む。読み直すと同じレコードを読み続けることになるため。
/// </remarks>
public sealed class RingReader(TickBusReader bus, int margin = RingReader.DefaultMargin)
{
    /// <summary>もうすぐ上書きされるとみなして避けるレコードの数。</summary>
    /// <remarks>Layer 0が1回に書くtick数の上限はこの余裕を引いた長さから決めている（<c>th09_monitor.layer0_ring_budgets()</c>）。変えるときはその上限も見直す。</remarks>
    public const int DefaultMargin = 64;

    private readonly TickBusReader _bus = bus;

    /// <summary>次に読む通し番号。<c>null</c> = まだ決まっていない。</summary>
    public uint? NextIndex { get; set; }

    /// <summary>欠落を見つけて読む位置を進めた回数。</summary>
    public long GapEvents { get; private set; }

    /// <summary>失ったレコードの数（推定）。</summary>
    public long LostRecords { get; private set; }

    /// <summary>先頭か末尾の通し番号が読みたい番号と違ったレコードの数。</summary>
    public long TornRecords { get; private set; }

    public long ReadRecords { get; private set; }

    /// <summary><see cref="StartAtHead"/>で実際に戻った件数。</summary>
    public int Rewound { get; private set; }

    /// <summary>欠落を見つけたときのログの出力先。</summary>
    public Action<string> Log { get; set; } = static msg => Console.Error.WriteLine(msg);

    /// <summary>上書きされる心配をせずに読める、書き込み位置より前のレコードの数。</summary>
    private int Keep => Math.Max(0, TickBusLayout.Capacity - margin);

    /// <summary>読み始める位置をDLLが次に書く位置にする。<paramref name="rewind"/>を指定するとその件数だけ前に戻る。</summary>
    /// <remarks>
    /// 戻しすぎると前のリプレイのレコードまで読む。件数は呼び出し元が決める。
    /// 上書きされる範囲とまだ1度も書かれていない範囲には戻らない。
    /// </remarks>
    public void StartAtHead(int rewind = 0)
    {
        uint head = _bus.ReadWriteIndex();
        int back = Math.Max(0, (int)Math.Min(Math.Min((long)rewind, Keep), head));
        Rewound = back;
        NextIndex = unchecked(head - (uint)back);
    }

    /// <summary>未読のレコードを最大<paramref name="limit"/>件返す。</summary>
    /// <remarks><see cref="NextIndex"/>が決まっていなければ1回目は読み始める位置を決めるだけで何も返さない。</remarks>
    public List<TickRecord> Poll(int limit = 100000)
    {
        uint headWriteIndex = _bus.ReadWriteIndex();
        if (NextIndex is null)
        {
            NextIndex = headWriteIndex;
            return [];
        }

        // 遅れすぎて未読のレコードが上書きされている
        uint behind = unchecked(headWriteIndex - NextIndex.Value);
        if (behind > Keep)
            Resync(headWriteIndex, $"readerが{behind}件遅れています");

        var outList = new List<TickRecord>();
        while (NextIndex!.Value != headWriteIndex && outList.Count < limit)
        {
            uint idx = NextIndex.Value;
            if (idx == TickBusLayout.SeqBuilding)
            {
                // DLLは0xFFFFFFFFを使わずに0へ飛ばす（書いている途中の印と同じ値のため）
                NextIndex = 0;
                continue;
            }
            var words = new uint[TickBusLayout.RecordWordCount];
            _bus.ReadRecordWords(idx, words);
            var rec = new TickRecord(words);
            if (rec.Seq != idx || rec.SeqEnd != idx)
            {
                TornRecords++;
                behind = unchecked(headWriteIndex - idx);
                if (behind > Keep)
                {
                    // 遅れて上書きされた。読める所まで進む
                    Resync(headWriteIndex, $"idx={idx} のseqが不一致 (begin={rec.Seq} end={rec.SeqEnd})");
                    headWriteIndex = _bus.ReadWriteIndex();
                }
                else
                {
                    // 上書きされる位置ではないのに壊れているのはDLL側の異常。この1件だけを捨てて次へ進む
                    LostRecords++;
                    GapEvents++;
                    NextIndex = unchecked(idx + 1);
                    Log($"欠落を検出しました（idx={idx} のseqが不一致begin={rec.Seq} end={rec.SeqEnd}）: この1件を捨てます。"
                        + $"累計 欠落{LostRecords}件 / 再同期{GapEvents}回");
                }
                continue;
            }
            outList.Add(rec);
            ReadRecords++;
            NextIndex = unchecked(idx + 1);
        }
        return outList;
    }

    /// <summary>上書きされずに残っている所まで読む位置を進める。</summary>
    private void Resync(uint writeIndex, string reason)
    {
        uint newNext = unchecked(writeIndex - (uint)Keep);
        uint behind = unchecked(writeIndex - NextIndex!.Value);
        long lost = Math.Max(0, (long)behind - Keep);
        LostRecords += lost;
        GapEvents++;
        NextIndex = newNext;
        Log($"欠落を検出しました（{reason}）: write_index={writeIndex} → {lost}件を捨ててidx {newNext}から再同期します。"
            + $"累計 欠落{LostRecords}件 / 再同期{GapEvents}回");
    }
}
