using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace TH09.Record;

/// <summary>検査用の一時的なDBを作り、Layer 0の生tickや合成したtickから記録を作る。</summary>
/// <remarks>
/// ゲームは使わず、同じ入力からは同じ記録ができる。
/// 時刻と記録したプログラムの名前には決まった値を入れる。行の比較ではこの2つを見ないが、削除記録は<c>sessions</c>の行を丸ごとコピーするので値が変わると比較が一致しなくなる。
/// </remarks>
public static class ScratchRun
{
    /// <summary><c>sessions.started_at</c>に入れる時刻。実際の時刻ではないと見て分かる値にする。</summary>
    public const string StartedAt = "1970-01-01T00:00:00+00:00";

    /// <summary><c>sessions.logger_version</c>に入れる値。検査の期待値とそろえる。</summary>
    /// <remarks>監視（<c>integrated-v18</c>）や走査（<c>replay-scan-v1</c>）と違う値にする。このDBが本体DBと取り違えられても合成した記録だと分かるようにするため。</remarks>
    public const string LoggerVersion = "record-parity";

    /// <summary>閉じたマッチの<c>sessions.status</c>。</summary>
    public const string SessionStatus = "completed";

    /// <summary>マッチを閉じるときに開いたままだったステージとラウンドの<c>status</c>。走査が<c>captured</c>で終わったときと同じ値にする。</summary>
    public const string CloseStatus = "aborted";

    /// <summary>1マッチを流した結果。</summary>
    /// <param name="Label">流したもの。Layer 0なら<c>L0:</c>と<c>session_id</c>、合成データなら<c>SYN:</c>と名前。</param>
    /// <param name="TotalTicks">読んだtickの数。</param>
    /// <param name="KeptTicks"><see cref="StateMachine"/>に渡したtickの数。</param>
    public sealed record Line(string Label, long SessionId, long TotalTicks, long KeptTicks,
                              long Events, string Note);

    /// <summary>一時的なDBを新しく作って<c>session_id</c>がLayer 0にある番号より後から始まるようにする。</summary>
    /// <param name="path">作るDBのパス。ファイルがあれば消して作り直すので、一時フォルダのパスだけを渡す。</param>
    /// <param name="layer0Path">番号を調べるLayer 0。<c>null</c>なら調べない。</param>
    public static RecordDb Create(string path, string? layer0Path, Action<string>? warn = null)
    {
        if (File.Exists(path)) File.Delete(path);
        var db = Schema.CreateFrom(path);
        var floor = Repository.Layer0SessionFloor(layer0Path, warn);
        Repository.SeedSessionHighWater(db.Connection, floor);
        return db;
    }

    /// <summary>Layer 0のマッチを順に流して記録を作る。</summary>
    /// <param name="layer0">読み取り専用で開いたLayer 0の接続。</param>
    /// <param name="sources">流すマッチのLayer 0での<c>session_id</c>。この順に新しい番号を付ける。</param>
    public static List<Line> ReplayLayer0(RecordDb db, SqliteConnection layer0,
                                          IEnumerable<long> sources, Action<string>? log = null)
    {
        var lines = new List<Line>();
        foreach (var src in sources)
        {
            // 1マッチを1つのトランザクションにまとめる。1件ずつ確定したときと行の中身も番号も変わらない
            using var tx = db.Connection.BeginTransaction();
            var sid = Repository.InsertSession(db.Connection, StartedAt, "running", LoggerVersion);
            var r = TickReplay.ReplayInto(db.Connection, sid, layer0, src, CloseStatus, log);
            CloseSession(db.Connection, sid);
            tx.Commit();
            lines.Add(new Line("L0:" + src.ToString(CultureInfo.InvariantCulture), sid,
                               r.TotalTicks, r.KeptTicks, r.Events,
                               $"seg={r.Segments} rv={string.Join("/", r.RecordVersions)}"));
        }
        return lines;
    }

    public static List<Line> ReplaySynthetic(RecordDb db, IReadOnlyList<SyntheticTicks.Case> cases,
                                             Action<string>? log = null)
    {
        var lines = new List<Line>();
        foreach (var c in cases)
        {
            using var tx = db.Connection.BeginTransaction();
            var sid = Repository.InsertSession(db.Connection, StartedAt, "running", LoggerVersion);
            var sm = new StateMachine(db.Connection, sid, log);
            Snapshot? last = null;
            long kept = 0;
            foreach (var s in SyntheticTicks.Snapshots(c))
            {
                kept++;
                last = s;
                sm.Process(s);
            }
            sm.Close(last, CloseStatus, wallFallback: TickReplay.EpochWall(0));
            CloseSession(db.Connection, sid);
            tx.Commit();
            lines.Add(new Line("SYN:" + c.Name, sid, c.Rows.Count, kept, sm.EventCount, c.Why));
        }
        return lines;
    }

    private static void CloseSession(SqliteConnection c, long sid)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE sessions SET ended_at=$0,status=$1 WHERE session_id=$2";
        cmd.Parameters.AddWithValue("$0", StartedAt);
        cmd.Parameters.AddWithValue("$1", SessionStatus);
        cmd.Parameters.AddWithValue("$2", sid);
        cmd.ExecuteNonQuery();
    }

    /// <summary>マッチごとのtickとイベントの数をTSVに書く。</summary>
    /// <remarks>DBの行が同じでも、流したtickの数が違えば同じ処理をしたとは言えないので数も比べる。<c>session_id</c>の値は比べないので流した順番を書く。</remarks>
    public static void WriteLines(IReadOnlyList<Line> lines, string path, string side)
    {
        var sb = new StringBuilder();
        sb.Append("# th09-record-run-v1 side=").Append(side).Append('\n');
        sb.Append("# label\tseq\ttotal_ticks\tkept_ticks\tevents\n");
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            sb.Append(l.Label).Append('\t').Append(i.ToString(CultureInfo.InvariantCulture)).Append('\t')
              .Append(l.TotalTicks.ToString(CultureInfo.InvariantCulture)).Append('\t')
              .Append(l.KeptTicks.ToString(CultureInfo.InvariantCulture)).Append('\t')
              .Append(l.Events.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }
        sb.Append("# 合計").Append(lines.Count.ToString(CultureInfo.InvariantCulture)).Append("マッチ / ")
          .Append(lines.Sum(x => x.KeptTicks).ToString(CultureInfo.InvariantCulture)).Append("tick / ")
          .Append(lines.Sum(x => x.Events).ToString(CultureInfo.InvariantCulture)).Append("イベント\n");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    /// <summary>すべてのマッチの削除記録を作り、JSONの鍵の並びと空白をそろえて書き出す。</summary>
    /// <remarks>
    /// <c>deleted_sessions</c>の行は<c>--dump</c>の出力に入らないので別に出す。
    /// DBが読み取り専用なら削除記録を保存せずに中身だけを作って書き出す。
    /// </remarks>
    /// <returns>DBに保存した削除記録の数と、書き出した行数。</returns>
    public static (int Written, int Lines) DumpTombstones(RecordDb db, string path, string deletedAt)
    {
        var sids = new List<long>();
        using (var cmd = db.Connection.CreateCommand())
        {
            cmd.CommandText = "SELECT session_id FROM sessions ORDER BY session_id";
            using var r = cmd.ExecuteReader();
            while (r.Read()) sids.Add(r.GetInt64(0));
        }
        var written = 0;
        if (!db.ReadOnly)
        {
            using var tx = db.Connection.BeginTransaction();
            foreach (var sid in sids)
                if (Repository.WriteTombstone(db.Connection, sid, deletedAt)) written++;
            tx.Commit();
        }

        var sb = new StringBuilder();
        sb.Append("# th09-record-tombstone-v1\n");
        var n = 0;
        for (var i = 0; i < sids.Count; i++)
        {
            var text = db.ReadOnly
                ? Repository.TombstonePayload(db.Connection, sids[i])
                : Repository.TombstoneJson(db.Connection, sids[i]);
            if (text is null) continue;
            var canon = ParityValue.CanonJsonToken(text);
            // session_idの値は比べないので順番を書く
            sb.Append(i.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(canon).Append('\n');
            n++;
        }
        sb.Append("# 削除の記録").Append(n.ToString(CultureInfo.InvariantCulture)).Append("件（母数: sessions ")
          .Append(sids.Count.ToString(CultureInfo.InvariantCulture)).Append("行）\n");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        return (written, n);
    }
}
