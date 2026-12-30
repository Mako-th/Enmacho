using Microsoft.Data.Sqlite;
using TH09.Layer0;

namespace TH09.Record;

/// <summary>マッチの生tickをLayer 0の<c>session_ticks</c>から読む。</summary>
internal static class SegmentReader
{
    /// <summary>セグメント1つ。1マッチの生tickは複数のセグメントに分けて保存されている。</summary>
    public sealed record Row(long SegmentNo, int RecordVersion, int TickCount, ColumnList Columns,
                             string Encoding, byte[] Blob)
    {
        /// <summary><see cref="Blob"/>を復号する。</summary>
        /// <remarks><see cref="TickCount"/>が0のセグメントは<see cref="Blob"/>が空で、復号すると例外になる。呼び出し側で先に除く。</remarks>
        /// <param name="only">取り出す列の名前。<c>null</c>なら全部の列。</param>
        public TickColumns Decode(IReadOnlySet<string>? only = null) =>
            ColumnCodec.Decode(Blob, Encoding, Columns, only);
    }

    /// <summary>マッチの全セグメントを<c>segment_no</c>の順に返す。</summary>
    public static List<Row> SegmentsOf(SqliteConnection layer0, long sessionId)
    {
        var list = new List<Row>();
        using var cmd = layer0.CreateCommand();
        cmd.CommandText = "SELECT segment_no,record_version,tick_count,columns_id,encoding,blob"
                         + " FROM session_ticks WHERE session_id=$0 ORDER BY segment_no";
        cmd.Parameters.AddWithValue("$0", sessionId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new Row(r.GetInt64(0), r.GetInt32(1), r.GetInt32(2), ColumnList.Read(layer0, r.GetInt64(3)),
                             r.GetString(4), (byte[])r.GetValue(5)));
        return list;
    }
}
