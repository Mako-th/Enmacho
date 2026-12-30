using System.Globalization;
using Microsoft.Data.Sqlite;
using TH09.Record.Generated;

using Cols = TH09.Generated.DbColumns;

namespace TH09.Record;

/// <summary>印と走査で値が違った1項目。</summary>
/// <param name="Field"><c>winner</c> / <c>score_1</c> / <c>score_2</c> / <c>life_1</c> / <c>life_2</c>。</param>
public sealed record MarkRoundDiff(long ReplayId, long SessionId, long RoundNo, string Field, long? Mark, long? Scan);

/// <summary>印のラウンドと走査のラウンドを比べた結果。</summary>
/// <param name="MarkedReplays">ラウンドの記録が入ったネット対戦の印を持つリプレイの数。</param>
/// <param name="ScannedPairs">そのうち走査したリプレイと、走査で作ったマッチの組の数。0なら何も比べていない。</param>
/// <param name="RoundCountDiffers">ラウンドの数が違ったので項目を比べなかった組の数。</param>
/// <param name="Fields">項目ごとの、比べた数と一致した数。</param>
public sealed record MarkRoundCheck(
    int MarkedReplays, int ScannedPairs, int RoundCountDiffers,
    IReadOnlyDictionary<string, (int Compared, int Equal)> Fields, IReadOnlyList<MarkRoundDiff> Diffs);

/// <summary>HiganRToolの印に書かれたラウンドの結果と、同じリプレイを走査して記録した結果を比べる診断。読むだけ。</summary>
/// <remarks>
/// 印の値を統計に使ってよいかを調べるために使う。値が違えば、どちらかの読み方か単位が違う。
/// 走査で作ったマッチ（<see cref="RecordLabels.ScanLinkMethod"/>の紐付け）だけと比べる。更新時刻から推測して紐付けたマッチは別の試合かもしれないため。
/// ラウンドは印を<c>round_no</c>の順、走査を<c>rounds.status='completed'</c>の<c>round_record_id</c>の順に並べ、先頭から順に組にする。どちらかの値がない項目は比べない。
/// 勝者: <c>rounds.winner_side</c>
/// スコア: <c>score_N_at_end</c>。印も走査も画面に出る値（内部値 × 10）
/// ライフ: <c>life_N_raw_at_end</c>（ゲームの<c>stats+0xA8</c>）。印のライフと単位が同じかは未確認。ライフだけが食い違うなら単位の違いを疑う
/// ラウンドの時間は比べない。印は境目のtickの差、走査は記録した最後のtickまでの数なので始めと終わりの決め方が違う（未確認）。
/// </remarks>
public static class ReplayMarkRoundsCheck
{
    public const string Flag = "--dump-mark-rounds-check";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly string[] FieldNames = ["winner", "score_1", "score_2", "life_1", "life_2"];

    public static MarkRoundCheck Compute(SqliteConnection c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var marked = MarkedReplays(c);
        var fields = FieldNames.ToDictionary(f => f, _ => (Compared: 0, Equal: 0), StringComparer.Ordinal);
        var diffs = new List<MarkRoundDiff>();
        var pairs = 0;
        var countDiffers = 0;
        foreach (var replayId in marked)
        {
            var markRounds = MarkRounds(c, replayId);
            foreach (var sessionId in ScanSessions(c, replayId))
            {
                pairs++;
                var scanRounds = ScanRounds(c, sessionId);
                if (scanRounds.Count != markRounds.Count)
                {
                    countDiffers++;
                    continue;
                }
                for (var i = 0; i < markRounds.Count; i++)
                {
                    var m = markRounds[i];
                    var s = scanRounds[i];
                    Compare("winner", m.Winner, s.Winner);
                    Compare("score_1", m.Score1, s.Score1);
                    Compare("score_2", m.Score2, s.Score2);
                    Compare("life_1", m.Life1, s.Life1);
                    Compare("life_2", m.Life2, s.Life2);

                    void Compare(string field, long? mark, long? scan)
                    {
                        if (mark is null || scan is null) return;
                        var (compared, equal) = fields[field];
                        var same = mark.Value == scan.Value;
                        fields[field] = (compared + 1, equal + (same ? 1 : 0));
                        if (!same) diffs.Add(new MarkRoundDiff(replayId, sessionId, m.RoundNo, field, mark, scan));
                    }
                }
            }
        }
        return new MarkRoundCheck(marked.Count, pairs, countDiffers, fields, diffs);
    }

    public static int Run(TextWriter w, string dbPath)
    {
        ArgumentNullException.ThrowIfNull(w);
        using var db = RecordDb.OpenReadOnly(dbPath);
        if (db is null)
        {
            Console.Error.WriteLine("本体DBを読み取り専用で開けません: " + dbPath);
            return 1;
        }
        var r = Compute(db.Connection);
        Row(w, "fact", "marks_table", "あり");
        Row(w, "count", "marked_replays", N(r.MarkedReplays));
        Row(w, "count", "scanned_pairs", N(r.ScannedPairs));
        Row(w, "count", "round_count_differs", N(r.RoundCountDiffers));
        foreach (var f in FieldNames)
        {
            var (compared, equal) = r.Fields[f];
            Row(w, "field", f, "compared", N(compared), "equal", N(equal));
        }
        foreach (var d in r.Diffs)
            Row(w, "diff", N(d.ReplayId), N(d.SessionId), N(d.RoundNo), d.Field,
                "mark", d.Mark?.ToString(Inv) ?? "~", "scan", d.Scan?.ToString(Inv) ?? "~");
        return 0;
    }


    private sealed record MarkRound(long RoundNo, long? Winner, long? Score1, long? Score2, long? Life1, long? Life2);

    private sealed record ScanRound(long? Winner, long? Score1, long? Score2, long? Life1, long? Life2);

    private static List<long> MarkedReplays(SqliteConnection c)
    {
        var ids = new List<long>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {Cols.ReplayMarks.ReplayId} FROM {Cols.ReplayMarks.Table}"
                        + $" WHERE {Cols.ReplayMarks.Status}=$s AND {Cols.ReplayMarks.RoundCount}>0"
                        + $" ORDER BY {Cols.ReplayMarks.ReplayId}";
        cmd.Parameters.AddWithValue("$s", ReplayMarkFacts.StatusNet);
        using var r = cmd.ExecuteReader();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    private static List<MarkRound> MarkRounds(SqliteConnection c, long replayId)
    {
        var list = new List<MarkRound>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {Cols.ReplayMarkRounds.RoundNo},{Cols.ReplayMarkRounds.Winner},"
                        + $"{Cols.ReplayMarkRounds.Score1},{Cols.ReplayMarkRounds.Score2},"
                        + $"{Cols.ReplayMarkRounds.Life1},{Cols.ReplayMarkRounds.Life2}"
                        + $" FROM {Cols.ReplayMarkRounds.Table} WHERE {Cols.ReplayMarkRounds.ReplayId}=$r"
                        + $" ORDER BY {Cols.ReplayMarkRounds.RoundNo}";
        cmd.Parameters.AddWithValue("$r", replayId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new MarkRound(r.GetInt64(0), Nullable(r, 1), Nullable(r, 2), Nullable(r, 3), Nullable(r, 4), Nullable(r, 5)));
        return list;
    }

    private static List<long> ScanSessions(SqliteConnection c, long replayId)
    {
        var ids = new List<long>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {Cols.SessionReplays.SessionId} FROM {Cols.SessionReplays.Table}"
                        + $" WHERE {Cols.SessionReplays.ReplayId}=$r AND {Cols.SessionReplays.LinkMethod}=$m"
                        + $" ORDER BY {Cols.SessionReplays.SessionId}";
        cmd.Parameters.AddWithValue("$r", replayId);
        cmd.Parameters.AddWithValue("$m", RecordLabels.ScanLinkMethod);
        using var r = cmd.ExecuteReader();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    private static List<ScanRound> ScanRounds(SqliteConnection c, long sessionId)
    {
        var list = new List<ScanRound>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {Cols.Rounds.WinnerSide},{Cols.Rounds.Score1AtEnd},{Cols.Rounds.Score2AtEnd},"
                        + $"{Cols.Rounds.Life1RawAtEnd},{Cols.Rounds.Life2RawAtEnd}"
                        + $" FROM {Cols.Rounds.Table} WHERE {Cols.Rounds.SessionId}=$s AND {Cols.Rounds.Status}='completed'"
                        + $" ORDER BY {Cols.Rounds.RoundRecordId}";
        cmd.Parameters.AddWithValue("$s", sessionId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new ScanRound(Nullable(r, 0), Nullable(r, 1), Nullable(r, 2), Nullable(r, 3), Nullable(r, 4)));
        return list;
    }

    private static long? Nullable(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt64(i);

    private static string N(long v) => v.ToString(Inv);

    private static void Row(TextWriter w, params string[] cells) => w.Write(string.Join("\t", cells) + "\n");
}
