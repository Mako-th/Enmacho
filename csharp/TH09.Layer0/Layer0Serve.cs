using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace TH09.Layer0;

/// <summary><c>th09_layer0 --serve</c>の応答。1行の要求ごとに指定された列の値を返す。調査用のPythonのツールが使う。</summary>
/// <remarks>
/// 要求: <c>segment &lt;session_id&gt; &lt;segment_no&gt; &lt;列の名前&gt;…</c>か<c>window &lt;session_id&gt; &lt;window_no&gt; &lt;列の名前&gt;…</c>。列の名前を<c>*</c>1つにすると全部の列。
/// 応答: <c>ok &lt;tick数&gt; &lt;列の数&gt;</c>の行に続けて列の値を要求の順に並べる（u32のリトルエンディアン）。失敗したら<c>error &lt;理由&gt;</c>の行だけを返す。
/// 応答の1行目も<c>Console.Out</c>を通さず同じストリームへ書く。別々に書くと後ろのバイト列と順番が入れ替わるため。
/// </remarks>
public static class Layer0Serve
{
    /// <summary><paramref name="input"/>が終わるまで応答する。</summary>
    public static void Run(Layer0Reader db, TextReader input, Stream output)
    {
        while (input.ReadLine() is { } line)
        {
            Answer(db, line, output);
            output.Flush();
        }
    }

    private static void Answer(Layer0Reader db, string line, Stream output)
    {
        int ticks;
        uint[][] columns;
        try
        {
            (ticks, columns) = Load(db, line);
        }
        catch (Exception e) // 1本が読めなくても次の要求は受ける
        {
            Head(output, "error " + e.Message.ReplaceLineEndings(" "));
            return;
        }
        Head(output, string.Create(CultureInfo.InvariantCulture, $"ok {ticks} {columns.Length}"));
        foreach (var column in columns) output.Write(MemoryMarshal.AsBytes(column.AsSpan()));
    }

    private static void Head(Stream output, string text) => output.Write(Encoding.UTF8.GetBytes(text + "\n"));

    // 全部の列をそろえてから返す。途中で失敗したときに半端な応答を出さないため
    private static (int Ticks, uint[][] Columns) Load(Layer0Reader db, string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 4 || parts[0] is not ("segment" or "window")
            || !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var session)
            || !long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var no))
            throw new InvalidDataException(
                "頼みの形が違います（segmentかwindow、session_id、番号、列の名前か*）");

        bool all = parts.Length == 4 && parts[3] == "*";
        var wanted = all ? null : parts[3..];
        var only = wanted is null ? null : new HashSet<string>(wanted, StringComparer.Ordinal);

        ColumnList list;
        TickColumns cols;
        if (parts[0] == "segment")
        {
            var row = db.ReadSegment(session, no)
                      ?? throw new InvalidDataException($"セグメントがありません: {session}/{no}");
            list = row.Columns;
            cols = row.Decode(only);
        }
        else
        {
            var row = db.ReadWindow(session, no)
                      ?? throw new InvalidDataException($"被弾窓がありません: {session}/{no}");
            list = row.Columns;
            cols = row.Decode(only);
        }

        IReadOnlyList<string> names = wanted ?? list.Names;
        var columns = new uint[names.Count][];
        for (int i = 0; i < columns.Length; i++)
        {
            if (!cols.Has(names[i])) throw new InvalidDataException("列がありません: " + names[i]);
            columns[i] = cols[names[i]];
        }
        return (cols.TickCount, columns);
    }
}
