using Microsoft.Data.Sqlite;
using TH09.Layer0.Generated;

namespace TH09.Layer0;

/// <summary>Layer 0のDB（<c>data/layer0/th09_ticks.db</c>）を読み取り専用で開き、セグメントと被弾窓を読む。</summary>
/// <remarks>Layer 0は取り直しに時間がかかるので書き込む機能は置かず、接続も公開しない。</remarks>
public sealed class Layer0Reader : IDisposable
{
    private readonly SqliteConnection _conn;

    /// <exception cref="FileNotFoundException">ファイルがない。</exception>
    /// <exception cref="Layer0OldFormatException">前の形式の記録。</exception>
    public Layer0Reader(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Layer 0のDBが見つかりません: " + path, path);
        _conn = ReadOnlyDb.Open(path);
        try { Layer0Format.RequireCurrent(_conn); }
        catch
        {
            _conn.Dispose();
            throw;
        }
    }

    public void Dispose() => _conn.Dispose();

    /// <summary>1セグメント（<c>session_ticks</c>の1行）。</summary>
    public sealed record Segment(long SessionId, long SegmentNo, int RecordVersion,
                                 int TickCount, ColumnList Columns, string Encoding, byte[] Blob)
    {
        /// <summary>列に戻す。<paramref name="only"/>は<see cref="ColumnCodec.Decode"/>と同じ。</summary>
        public TickColumns Decode(IReadOnlySet<string>? only = null) =>
            ColumnCodec.Decode(Blob, Encoding, Columns, only);
    }

    /// <summary>1被弾窓（<c>session_hit_windows</c>の1行）。</summary>
    public sealed record Window(long SessionId, long WindowNo, int TickCount, int SlotCount,
                                string Quant, ColumnList Columns, string Encoding, byte[] Blob)
    {
        /// <summary>列に戻す。<paramref name="only"/>は<see cref="ColumnCodec.Decode"/>と同じ。</summary>
        public TickColumns Decode(IReadOnlySet<string>? only = null) =>
            ColumnCodec.Decode(Blob, Encoding, Columns, only);
    }

    /// <summary>1セグメントを読む。なければ<c>null</c>。</summary>
    public Segment? ReadSegment(long sessionId, long segmentNo)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText =
            "SELECT record_version,tick_count,columns_id,encoding,blob FROM session_ticks"
            + " WHERE session_id=$s AND segment_no=$g";
        cmd.Parameters.AddWithValue("$s", sessionId);
        cmd.Parameters.AddWithValue("$g", segmentNo);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new Segment(sessionId, segmentNo, r.GetInt32(0), r.GetInt32(1),
                           ColumnList.Read(_conn, r.GetInt64(2)), r.GetString(3), (byte[])r.GetValue(4));
    }

    /// <summary>Layer 0に生tickがあるマッチの<c>session_id</c>を小さい順に返す。</summary>
    public IReadOnlyList<long> SessionIds()
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT session_id FROM session_ticks ORDER BY session_id";
        var list = new List<long>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(r.GetInt64(0));
        return list;
    }

    /// <summary>マッチの<c>segment_no</c>を小さい順に返す。番号は飛んでいることがある。</summary>
    public IReadOnlyList<long> SegmentNumbers(long sessionId)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT segment_no FROM session_ticks WHERE session_id=$s ORDER BY segment_no";
        cmd.Parameters.AddWithValue("$s", sessionId);
        var list = new List<long>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(r.GetInt64(0));
        return list;
    }

    /// <summary>1被弾窓を読む。なければ<c>null</c>。</summary>
    public Window? ReadWindow(long sessionId, long windowNo)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText =
            "SELECT tick_count,slot_count,quant,columns_id,encoding,blob"
            + " FROM session_hit_windows WHERE session_id=$s AND window_no=$w";
        cmd.Parameters.AddWithValue("$s", sessionId);
        cmd.Parameters.AddWithValue("$w", windowNo);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new Window(sessionId, windowNo, r.GetInt32(0), r.GetInt32(1), r.GetString(2),
                          ColumnList.Read(_conn, r.GetInt64(3)), r.GetString(4), (byte[])r.GetValue(5));
    }
}
