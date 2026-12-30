using W = TH09.Generated.TickWords;

namespace TH09.TickBus;

/// <summary>主リングのヘッダ（256B）をu32の配列で持つ。</summary>
/// <remarks>項目は<c>W.Header.*Offset</c>の定数で読む。添字を数字で書くと、ヘッダに項目が増えたときに別の項目を読んでも気づけない。</remarks>
public readonly struct TickBusHeader(uint[] words)
{
    /// <summary>ヘッダのすべてのu32（64個）。名前のない予備も含む。</summary>
    public uint[] Words { get; } = words;

    /// <summary>バイト位置を指定して1つ読む。</summary>
    public uint At(int byteOffset) => Words[byteOffset >> 2];

    public uint Magic => At(W.Header.MagicOffset);
    public uint Version => At(W.Header.VersionOffset);

    /// <summary>ヘッダの<c>record_size</c>。定数の<see cref="TickBusLayout.RecordSize"/>と区別するためにWordを付けている。</summary>
    public uint RecordSizeWord => At(W.Header.RecordSizeOffset);

    /// <summary>ヘッダの<c>capacity</c>。</summary>
    public uint CapacityWord => At(W.Header.CapacityOffset);

    public uint WriteIndex => At(W.Header.WriteIndexOffset);
    public uint HookState => At(W.Header.HookStateOffset);
    public uint LastError => At(W.Header.LastErrorOffset);
    public uint GamePid => At(W.Header.GamePidOffset);
    public uint CmdSeq => At(W.Header.CmdSeqOffset);
    public uint CmdAck => At(W.Header.CmdAckOffset);
}

/// <summary>主リングの1レコード（1088B）をu32の配列で持つ。</summary>
/// <remarks>
/// floatや符号付きの値もビットのまま入っている。型に合わせた変換は<see cref="SnapshotMapper"/>で行う。
/// 共有メモリは読んでいる間にも上書きされる。そのため全体をコピーしてから<see cref="Seq"/>と<see cref="SeqEnd"/>を調べる。
/// </remarks>
public readonly struct TickRecord(uint[] words)
{
    /// <summary>レコードのすべてのu32（272個）。名前のない予備も含む。</summary>
    public uint[] Words { get; } = words;

    /// <summary>バイト位置を指定して1つ読む。</summary>
    public uint At(int byteOffset) => Words[byteOffset >> 2];

    /// <summary>レコードの先頭の通し番号（<c>seq_begin</c>）。</summary>
    public uint Seq => At(W.Record.SeqBeginOffset);

    /// <summary>レコードの末尾の通し番号（<c>seq_end</c>）。<see cref="Seq"/>と違えば書いている途中か壊れているので使わない。</summary>
    public uint SeqEnd => At(W.Record.SeqEndOffset);
}
