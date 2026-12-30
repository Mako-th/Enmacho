using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using TH09.Record.Generated;

using ReplayPathCols = TH09.Generated.DbColumns.ReplayPaths;

namespace TH09.Record;

/// <summary>本体DBへの書き込み（<c>session_id</c>の採番・マッチの追加・削除の記録）と区間ベストの集計。</summary>
/// <remarks>
/// マッチを追加するときは必ず<see cref="InsertSession"/>を使い、<c>INSERT INTO sessions</c>を直接書かない。
/// <c>sessions.session_id</c>は<c>AUTOINCREMENT</c>のない<c>INTEGER PRIMARY KEY</c>なので最新のマッチを消すとSQLiteは次のマッチに同じ番号を付ける。
/// Layer 0は別のDBで外部キーもない。消したマッチのtickがLayer 0に残っているときに番号を再利用すると2つのプレイがエラーも出さずに1つのマッチに混ざる。
/// </remarks>
public static class Repository
{

    /// <summary>現在の置き場所にあるリプレイのファイル（<c>replay_paths.is_current = 1</c>で実在するもの）をパスの順に返す。</summary>
    /// <remarks>
    /// 走査前のバックアップでコピーするファイルの一覧に使う。リプレイはゲームの<c>replay</c>のほか<c>ReplayAutoSaveTest</c>の下などにもあるのでフォルダではなくDBから集める。
    /// 実在しない行は除く。ファイルを移動すると古い行が残るため。
    /// アプリ自身のデータのフォルダにあるファイル（<see cref="Paths.IsUnderAppDataRoot"/>）も除く。バックアップの中のファイルをコピーする元にすると、古いバックアップを消したときにそのファイルも消えて後の確認で<c>FileNotFoundException</c>になる。
    /// 表がなければ空（リプレイを1本も登録していない本体DB）。
    /// </remarks>
    /// <param name="paths">アプリ自身のデータのフォルダを決める置き場所。<c>null</c>なら<see cref="Paths.Default"/>。</param>
    /// <exception cref="SqliteException">読み取りに失敗した。途中まで読んだ一覧は返さない。抜けのある一覧でバックアップを完成とみなさないため。</exception>
    public static List<string> CurrentReplayFiles(SqliteConnection c, Paths? paths = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        var p = paths ?? Paths.Default;
        var found = new List<string>();
        if (!TH09.Layer0.Layer0Stamp.HasTable(c, ReplayPathCols.Table)) return found;
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {ReplayPathCols.FullPath} FROM {ReplayPathCols.Table}"
                        + $" WHERE {ReplayPathCols.IsCurrent}=1"
                        + $" ORDER BY {ReplayPathCols.FullPath}";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r.IsDBNull(0)) continue;
            var path = r.GetString(0);
            if (p.IsUnderAppDataRoot(path)) continue;
            if (File.Exists(path)) found.Add(path);
        }
        return found;
    }


    /// <summary><c>db_meta</c>の値。鍵がないか読めなければ<c>null</c>。</summary>
    public static string? MetaGet(SqliteConnection c, string key)
    {
        try
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT value FROM db_meta WHERE key=$0";
            cmd.Parameters.AddWithValue("$0", key);
            var v = cmd.ExecuteScalar();
            return v is null || v is DBNull ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    /// <summary><c>db_meta</c>に書く。失敗しても例外にしない。</summary>
    /// <returns>書けたかどうか。</returns>
    public static bool MetaSet(SqliteConnection c, string key, string value)
    {
        try
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT OR REPLACE INTO db_meta(key,value) VALUES($0,$1)";
            cmd.Parameters.AddWithValue("$0", key);
            cmd.Parameters.AddWithValue("$1", value);
            cmd.ExecuteNonQuery();
            return true;
        }
        catch (SqliteException)
        {
            return false;
        }
    }


    /// <summary>Layer 0に残っている最大の<c>session_id</c>。Layer 0がないか読めなければ0。</summary>
    /// <remarks>
    /// 採番の高水位（これまでに使った最大の番号）は本体DBの<c>db_meta</c>にしかない。本体DBだけを古いバックアップに戻すと高水位も戻り、Layer 0にtickが残っている番号を再利用してしまう。これを防ぐためにLayer 0の側の番号も調べる。
    /// 読めなかったときは<paramref name="warn"/>に理由を渡す。0だけを返すと「Layer 0が空だった」と区別できないため。
    /// </remarks>
    /// <param name="layer0Path">Layer 0のDB。<c>null</c>なら調べずに0を返す。</param>
    /// <param name="warn">読めなかった理由の出力先。</param>
    public static long Layer0SessionFloor(string? layer0Path, Action<string>? warn = null)
    {
        if (layer0Path is null) return 0;
        if (!File.Exists(layer0Path)) return 0; // Layer 0をまだ使っていない
        try
        {
            var cs = new SqliteConnectionStringBuilder
            {
                DataSource = layer0Path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
                // `Layer0Schema`はinternalで参照できないので同じ値（5000ms）の`RecordDb.BusyTimeoutMs`を使う
                DefaultTimeout = RecordDb.BusyTimeoutMs / 1000,
            }.ToString();
            using var conn = new SqliteConnection(cs);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT MAX(session_id) FROM session_ticks";
            var v = cmd.ExecuteScalar();
            return v is null or DBNull ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture);
        }
        catch (Exception e) // ファイルの破損・権限・設定の誤り。処理は止めずに理由を知らせる
        {
            warn?.Invoke($"[DB] 警告: Layer 0 ({layer0Path}) の最大session_idを読めませんでした"
                         + $"（{e.GetType().Name}: {e.Message}）。"
                         + "本体DBだけ古い状態へ戻していた場合、session_idが再利用されるおそれがあります");
            return 0;
        }
    }

    /// <summary>採番の高水位を本体DBにある最大の<c>session_id</c>と<paramref name="floor"/>の大きい方まで引き上げる。下げることはない。</summary>
    /// <param name="floor">本体DBの外で使われている最大の番号（<see cref="Layer0SessionFloor"/>）。</param>
    /// <returns>高水位を書いたかどうか。</returns>
    public static bool SeedSessionHighWater(SqliteConnection c, long floor = 0)
    {
        long top;
        try
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT MAX(session_id) FROM sessions";
            var v = cmd.ExecuteScalar();
            top = v is null or DBNull ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture);
        }
        catch (SqliteException)
        {
            return false; // `sessions`がまだないDB
        }
        top = Math.Max(top, floor);
        var cur = MetaGet(c, RecordLabels.SessionIdHighWater);
        var mark = cur is not null && long.TryParse(cur, NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) ? m : 0;
        if (cur is not null && mark >= top) return false;
        return MetaSet(c, RecordLabels.SessionIdHighWater,
                       Math.Max(top, mark).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>次に使う<c>session_id</c>を決め、採番の高水位として<c>db_meta</c>に記録する。</summary>
    /// <remarks>使った番号はマッチを消しても再利用しない。マッチを消すときではなく番号を決めるときに記録するので外部のツールで行を直接消されても再利用しない。</remarks>
    public static long NextSessionId(SqliteConnection c)
    {
        long top;
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT MAX(session_id) FROM sessions";
            var v = cmd.ExecuteScalar();
            top = v is null or DBNull ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture);
        }
        var cur = MetaGet(c, RecordLabels.SessionIdHighWater);
        var mark = cur is not null && long.TryParse(cur, NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) ? m : 0;
        var sid = Math.Max(top, mark) + 1;
        // 書けないまま進むと、このマッチを消した後に同じ番号をもう一度使ってしまう
        if (!MetaSet(c, RecordLabels.SessionIdHighWater, sid.ToString(CultureInfo.InvariantCulture)))
            throw new InvalidOperationException("本体DBのdb_metaに書けないため、マッチの番号を決められません。");
        return sid;
    }

    /// <summary><c>sessions</c>に1行追加して<c>session_id</c>を返す。</summary>
    public static long InsertSession(SqliteConnection c, string startedAt,
                                     string status = "running", string? loggerVersion = null)
    {
        var sid = NextSessionId(c);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO sessions(session_id,started_at,status,logger_version)"
                        + " VALUES($0,$1,$2,$3)";
        cmd.Parameters.AddWithValue("$0", sid);
        cmd.Parameters.AddWithValue("$1", startedAt);
        cmd.Parameters.AddWithValue("$2", status);
        cmd.Parameters.AddWithValue("$3", (object?)loggerVersion ?? DBNull.Value);
        cmd.ExecuteNonQuery();
        return sid;
    }


    /// <summary>表があるかどうか。読み取りに失敗したときも<c>false</c>。</summary>
    internal static bool TableExists(SqliteConnection c, string name)
    {
        try
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$0";
            cmd.Parameters.AddWithValue("$0", name);
            return cmd.ExecuteScalar() is not null;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    /// <summary>1つのマッチの削除の記録に入れるJSON（<c>{"format","tables","refs"}</c>）を作る。</summary>
    /// <remarks>
    /// <c>tables</c>: 表ごとの行。Layer 0の生tickから作り直せない表（<c>RecordLabels.TombstoneTables</c>）だけを入れる。<c>stages</c> / <c>rounds</c> / <c>events</c> / <c>clear_bonuses</c>は作り直せるので入れない。
    /// <c>refs</c>: このマッチを参照している行（<c>RecordLabels.SessionRefNullable</c>）の<c>rowid</c>。主キーの名前は表ごとに違うので<c>rowid</c>を使う。
    /// </remarks>
    public static string TombstonePayload(SqliteConnection c, long sessionId)
    {
        var sb = new StringBuilder("{");
        sb.Append(Payload.JsonString("format")).Append(':').Append(RecordLabels.TombstoneFormat);
        sb.Append(',').Append(Payload.JsonString("tables")).Append(":{");
        var firstTable = true;
        foreach (var table in RecordLabels.TombstoneTables)
        {
            if (!TableExists(c, table)) continue;
            if (!firstTable) sb.Append(',');
            firstTable = false;
            sb.Append(Payload.JsonString(table)).Append(":[");
            AppendRows(c, sb, $"SELECT * FROM \"{table}\" WHERE session_id=$0", sessionId);
            sb.Append(']');
        }
        sb.Append("},").Append(Payload.JsonString("refs")).Append(":{");
        var firstRef = true;
        foreach (var (table, col) in RecordLabels.SessionRefNullable)
        {
            if (!TableExists(c, table)) continue;
            if (!firstRef) sb.Append(',');
            firstRef = false;
            sb.Append(Payload.JsonString(table)).Append(":[");
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT rowid FROM \"{table}\" WHERE \"{col}\"=$0";
            cmd.Parameters.AddWithValue("$0", sessionId);
            using var r = cmd.ExecuteReader();
            var first = true;
            while (r.Read())
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append(r.GetInt64(0).ToString(CultureInfo.InvariantCulture));
            }
            sb.Append(']');
        }
        return sb.Append("}}").ToString();
    }

    /// <summary>SQLの結果の行をJSONのオブジェクトにして<paramref name="sb"/>に足す。</summary>
    /// <remarks>値の型は列の宣言ではなく実際に入っている値で決める。SQLiteでは同じ列に違う型の値が入りうるため。実数は必ず小数点の付く形で書く。</remarks>
    private static void AppendRows(SqliteConnection c, StringBuilder sb, string sql, long sessionId)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$0", sessionId);
        using var r = cmd.ExecuteReader();
        var names = new string[r.FieldCount];
        for (var i = 0; i < r.FieldCount; i++) names[i] = r.GetName(i);
        var firstRow = true;
        while (r.Read())
        {
            if (!firstRow) sb.Append(',');
            firstRow = false;
            sb.Append('{');
            for (var i = 0; i < r.FieldCount; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(Payload.JsonString(names[i])).Append(':');
                sb.Append(JsonOfSqliteValue(r, i));
            }
            sb.Append('}');
        }
    }

    private static string JsonOfSqliteValue(SqliteDataReader r, int i)
    {
        if (r.IsDBNull(i)) return "null";
        return r.GetFieldType(i) switch
        {
            var t when t == typeof(long) => r.GetInt64(i).ToString(CultureInfo.InvariantCulture),
            var t when t == typeof(double) => Payload.FloatText(r.GetDouble(i)),
            var t when t == typeof(byte[]) =>
                throw new InvalidDataException(
                    $"削除の記録にBLOB列（{r.GetName(i)}）が出てきました。基準側の書き出しも落ちるので、"
                    + "扱いを決めてからコピーしてください"),
            _ => Payload.JsonString(r.GetString(i)),
        };
    }

    /// <summary>削除の記録を1件書く。</summary>
    /// <returns>書いたかどうか。</returns>
    /// <remarks><c>sessions</c>に行がなければ書かない。すでに消えたマッチをもう一度消したときに前に書いた削除の記録を空の内容で上書きしないため。</remarks>
    public static bool WriteTombstone(SqliteConnection c, long sessionId, string deletedAt)
    {
        long n;
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM sessions WHERE session_id=$0";
            cmd.Parameters.AddWithValue("$0", sessionId);
            n = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        if (n == 0) return false;
        var payload = TombstonePayload(c, sessionId);
        using var ins = c.CreateCommand();
        ins.CommandText = "INSERT OR REPLACE INTO deleted_sessions(session_id,deleted_at,payload_json)"
                        + " VALUES($0,$1,$2)";
        ins.Parameters.AddWithValue("$0", sessionId);
        ins.Parameters.AddWithValue("$1", deletedAt);
        ins.Parameters.AddWithValue("$2", payload);
        ins.ExecuteNonQuery();
        return true;
    }

    /// <summary>削除の記録がある<c>session_id</c>を昇順で返す。表がないか読めなければ空。</summary>
    /// <remarks>復元したマッチのものも含む。復元したかは<c>sessions</c>に同じ番号の行があるかで分かる。</remarks>
    public static List<long> TombstoneIds(SqliteConnection c)
    {
        var ids = new List<long>();
        try
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT session_id FROM deleted_sessions";
            using var r = cmd.ExecuteReader();
            while (r.Read()) ids.Add(r.GetInt64(0));
        }
        catch (SqliteException)
        {
            return [];
        }
        ids.Sort();
        return ids;
    }

    /// <summary>削除の記録の中身（<c>payload_json</c>）。記録がないか読めなければ<c>null</c>。</summary>
    public static string? TombstoneJson(SqliteConnection c, long sessionId)
    {
        try
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT payload_json FROM deleted_sessions WHERE session_id=$0";
            cmd.Parameters.AddWithValue("$0", sessionId);
            var v = cmd.ExecuteScalar();
            return v is null or DBNull ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
        }
        catch (SqliteException)
        {
            return null;
        }
    }


    /// <summary>区間ベストを比べる単位。モード・難易度・1Pのキャラ・面と、6面までは相手のキャラも含む。</summary>
    /// <remarks>Story / Extraの相手は1〜5面がランダムで6面が2択。相手が違うとスコアも時間も比べられないので分ける。7面以降の相手は1Pのキャラごとに決まっているので鍵に入れない。</remarks>
    public readonly record struct SegKey(long? Mode, long? Diff, long? Ch, long? Stage, long? Opp)
    {
        public static SegKey Of(long? mode, long? diff, long? ch, long? stage, long? opp) =>
            new(mode, diff, ch, stage,
                stage is not null && stage <= RecordLabels.OpponentKeyedMaxStage ? opp : null);

        /// <summary>並べ替えと比較に使う文字列。値がない項目は<c>~</c>にする。</summary>
        public string Text() => string.Join("/", N(Mode), N(Diff), N(Ch), N(Stage), N(Opp));

        private static string N(long? v) => v is null ? "~" : v.Value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>1つの項目（スコアか時間）のベスト。</summary>
    /// <param name="Holders">この値を出したマッチ（<c>session_id</c>）。同じ値なら複数になる。</param>
    /// <param name="Sid"><paramref name="Holders"/>のうち最初に見つかったマッチ。</param>
    /// <param name="Opp"><paramref name="Sid"/>の相手のキャラ。</param>
    public sealed record Best(long Value, SortedSet<long> Holders, long Sid, long? Opp);

    /// <summary>1つの区間のベスト。スコアはその面で増えた点の最大、時間はその面にかかったフレーム数の最小。</summary>
    public sealed class SegmentBest
    {
        public Best? Score { get; set; }
        public Best? Time { get; set; }
    }

    /// <summary>Story / Extraの区間ベストを集計する。鍵は<see cref="SegKey.Text"/>。</summary>
    /// <remarks>
    /// スコア: <c>score_at_end - score_at_start</c>。クリアボーナスを含む。増えていない面は数えない。
    /// 時間: その面の全ラウンドの<c>duration_frames</c>の合計。<c>RecordLabels.MinStageTimeFrames</c>より短い面と、長さの分からないラウンドがある面は数えない。
    /// </remarks>
    /// <param name="excludeSid">集計に入れないマッチ。</param>
    /// <param name="ownOnly">自分のプレイではないマッチ（<see cref="ForeignSessionIds"/>）を除くかどうか。</param>
    public static SortedDictionary<string, SegmentBest> SegmentBests(
        SqliteConnection c, long? excludeSid = null, bool ownOnly = true)
    {
        var data = new SortedDictionary<string, SegmentBest>(StringComparer.Ordinal);
        HashSet<long> skip = ownOnly ? ForeignSessionIds(c) : [];
        var times = StageTimeFrames(c);

        using var cmd = c.CreateCommand();
        var q = "SELECT st.session_id sid,st.stage_record_id srid,st.stage_number stage,"
              + "st.score_at_start ss,st.score_at_end se,st.opponent_character opp,"
              + "m.game_mode mode,m.p1_character ch,m.difficulty diff "
              + "FROM stages st JOIN session_metadata m USING(session_id) "
              + "WHERE m.game_mode IN (0,1) AND st.stage_number IS NOT NULL";
        if (excludeSid is not null)
        {
            q += " AND st.session_id<>$0";
            cmd.Parameters.AddWithValue("$0", excludeSid.Value);
        }
        cmd.CommandText = q;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var sid = r.GetInt64(0);
            if (skip.Contains(sid)) continue;
            var srid = r.GetInt64(1);
            long? stage = r.IsDBNull(2) ? null : r.GetInt64(2);
            long? ss = r.IsDBNull(3) ? null : r.GetInt64(3);
            long? se = r.IsDBNull(4) ? null : r.GetInt64(4);
            long? opp = r.IsDBNull(5) ? null : r.GetInt64(5);
            long? mode = r.IsDBNull(6) ? null : r.GetInt64(6);
            long? ch = r.IsDBNull(7) ? null : r.GetInt64(7);
            long? diff = r.IsDBNull(8) ? null : r.GetInt64(8);

            var key = SegKey.Of(mode, diff, ch, stage, opp).Text();
            if (!data.TryGetValue(key, out var d)) data[key] = d = new SegmentBest();

            if (ss is not null && se is not null && se - ss > 0)
                d.Score = Update(d.Score, se.Value - ss.Value, sid, opp, better: (a, b) => a > b);
            if (times.TryGetValue(srid, out var t) && t >= RecordLabels.MinStageTimeFrames)
                d.Time = Update(d.Time, t, sid, opp, better: (a, b) => a < b);
        }
        return data;
    }

    private static Best Update(Best? cur, long val, long sid, long? opp, Func<long, long, bool> better)
    {
        if (cur is null) return new Best(val, [sid], sid, opp);
        if (val == cur.Value) { cur.Holders.Add(sid); return cur; }
        return better(val, cur.Value) ? new Best(val, [sid], sid, opp) : cur;
    }

    /// <summary>面ごとの全ラウンドの<c>duration_frames</c>の合計。鍵は<c>stage_record_id</c>。</summary>
    /// <remarks>長さの分からない（<c>NULL</c>の）ラウンドが1つでもある面は入れない。</remarks>
    internal static Dictionary<long, long> StageTimeFrames(SqliteConnection c)
    {
        var outMap = new Dictionary<long, long>();
        using var cmd = c.CreateCommand();
        cmd.CommandText =
            "SELECT stage_record_id, COUNT(*) n, SUM(duration_frames) d,"
            + " SUM(CASE WHEN duration_frames IS NULL THEN 1 ELSE 0 END) z"
            + " FROM rounds WHERE stage_record_id IS NOT NULL GROUP BY stage_record_id";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var n = r.GetInt64(1);
            var z = r.GetInt64(3);
            if (n == 0 || z != 0 || r.IsDBNull(2)) continue;
            outMap[r.GetInt64(0)] = r.GetInt64(2);
        }
        return outMap;
    }

    /// <summary>自分のプレイではないマッチの<c>session_id</c>。</summary>
    /// <remarks>
    /// 自分のプレイかは<see cref="SessionSide.Of"/>が判定する。SQLは判定に使う値を集めるだけ。
    /// 当てはまるのはリプレイを再生した記録（<c>execution_type</c>が<c>Replay Playback</c>）だけ。紐付いたリプレイが他人のものか、紐付いたリプレイがないときに自分のプレイではないとみなす。紐付けのない再生は途中で終わった走査の残りか他人のリプレイの再生とみなせるため。
    /// <c>Live Play</c>と<c>Network Play</c>の記録は必ず自分のプレイになる。
    /// </remarks>
    public static HashSet<long> ForeignSessionIds(SqliteConnection c)
    {
        var names = OwnNameReader.OwnReplayNames(c).Names;
        var ids = new HashSet<long>();
        using var cmd = c.CreateCommand();
        // 1マッチに複数のリプレイが紐付くときは1本に決める。統計の`StatsLeafQuery`と同じ選び方
        cmd.CommandText =
            "SELECT s.session_id,m.execution_type,sr.replay_id,r.p1_name,r.p2_name,r.owner_side,r.own_override"
            + " FROM sessions s JOIN session_metadata m USING(session_id)"
            + " LEFT JOIN session_replays sr ON sr.session_id=s.session_id AND sr.replay_id=" + ScanLink.PrimaryReplaySql
            + " LEFT JOIN replays r ON r.replay_id=sr.replay_id";
        using var rd = cmd.ExecuteReader();
        while (rd.Read())
        {
            var sid = rd.GetInt64(0);
            var execType = rd.IsDBNull(1) ? null : rd.GetString(1);
            long? replayId = rd.IsDBNull(2) ? null : rd.GetInt64(2);
            var p1Name = rd.IsDBNull(3) ? null : rd.GetString(3);
            var p2Name = rd.IsDBNull(4) ? null : rd.GetString(4);
            long? ownerSide = rd.IsDBNull(5) ? null : rd.GetInt64(5);
            long? ownOverride = rd.IsDBNull(6) ? null : rd.GetInt64(6);
            // CPUかどうかと席は自分の側を決める値で自分のプレイかの判定には使われないのでnullを渡す
            var (_, own, _) = SessionSide.Of(ownOverride, ownerSide, p1Name, p2Name, names,
                                             replayId, null, null, null, execType);
            if (!own) ids.Add(sid);
        }
        return ids;
    }

}
