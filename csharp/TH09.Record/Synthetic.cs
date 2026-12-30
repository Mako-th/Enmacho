using Microsoft.Data.Sqlite;
using TH09.Record.Generated;

namespace TH09.Record;

/// <summary>実際のDBにはほとんどない値を集めた検査用のDBを作る。</summary>
/// <remarks>
/// 実際のDBを突き合わせるだけでは通らない処理を通すために使う。BLOBや壊れたJSON、実際には空の表などを入れる。
/// <c>NaN</c>はJSONの中にだけ入れる。SQLiteはREALの<c>NaN</c>をNULLとして保存するので列に入れても読み戻せない。
/// リプレイのsha256には突き合わせの対象（<c>ParitySpec.CorpusReplaySha256</c>）と同じ値を使う。違う値だと絞り込みで全部外れて0行どうしが一致したことになってしまう。1本だけ対象外の値にして外れることも見る。
/// </remarks>
public static class Synthetic
{
    /// <summary>検査用のDBを作って表ごとに入れた行数を返す。</summary>
    public static List<(string Table, int Rows)> Build(string path)
    {
        using var db = Schema.CreateFrom(path);
        var conn = db.Connection;
        using var tx = conn.BeginTransaction();
        var counts = new List<(string, int)>();

        Ins(conn, tx, "INSERT INTO sessions(session_id,started_at,ended_at,status,logger_version,notes)"
                    + " VALUES(@a,@b,@c,@d,@e,@f)",
            [1L, "2026-01-01T00:00:00+09:00", "2026-01-01T00:10:00+09:00", "completed", "synthetic-v1", null]);
        Ins(conn, tx, "INSERT INTO sessions(session_id,started_at,ended_at,status,logger_version,notes)"
                    + " VALUES(@a,@b,@c,@d,@e,@f)",
            // notesにBLOBを入れる。型はTEXTだがSQLiteは違う型の値も受け付ける
            [2L, "2026-01-01T01:00:00+09:00", null, "completed", "synthetic-v1", new byte[] { 0x00, 0x7F, 0xFF, 0x10 }]);
        Ins(conn, tx, "INSERT INTO sessions(session_id,started_at,ended_at,status,logger_version,notes)"
                    + " VALUES(@a,@b,@c,@d,@e,@f)",
            // runningのマッチは突き合わせから外れて出力の見出しにidだけが出る
            [3L, "2026-01-01T02:00:00+09:00", null, "running", "synthetic-v1", "この行は外れる"]);
        Ins(conn, tx, "INSERT INTO sessions(session_id,started_at,ended_at,status,logger_version,notes)"
                    + " VALUES(@a,@b,@c,@d,@e,@f)",
            // 対象外のリプレイに紐付くので出力に出ないマッチ
            [4L, "2026-01-01T03:00:00+09:00", null, "completed", "synthetic-v1", "コーパス外"]);
        counts.Add(("sessions", 4));

        Ins(conn, tx, "INSERT INTO session_metadata(session_id,game_mode,difficulty,p1_character,"
                    + "p2_character,p1_control,p2_control,p1_cpu_level,p2_cpu_level,initial_lives,"
                    + "initial_life_raw,initial_lives_option_modified,field_id,battle_bgm_id,execution_type)"
                    + " VALUES(@a,@b,@c,@d,@e,@f,@g,@h,@i,@j,@k,@l,@m,@n,@o)",
            [1L, 1L, 2L, 3L, 4L, 0L, 1L, null, 5L, 2.5, 5L, 0L, 8L, 12L, ""]);
        Ins(conn, tx, "INSERT INTO session_metadata(session_id,game_mode,difficulty,p1_character,"
                    + "p2_character,p1_control,p2_control,p1_cpu_level,p2_cpu_level,initial_lives,"
                    + "initial_life_raw,initial_lives_option_modified,field_id,battle_bgm_id,execution_type)"
                    + " VALUES(@a,@b,@c,@d,@e,@f,@g,@h,@i,@j,@k,@l,@m,@n,@o)",
            // TAB・改行・円記号・非BMPの文字（𠮷）を入れて文字列のエスケープをすべて通す。2^53を超える整数と-0.0も入れる
            [2L, 1L, 2L, 3L, 4L, 0L, 1L, -1L, 9007199254740993L, -0.0,
             5L, 0L, 8L, 12L, "a\tb\r\nc\\d\U00020BB7"]);
        counts.Add(("session_metadata", 2));

        Ins(conn, tx, "INSERT INTO session_net_play(session_id,recorded_at,local_name,remote_name,"
                    + "seat,module_base,read_status) VALUES(@a,@b,@c,@d,@e,@f,@g)",
            [1L, "2026-01-01T00:00:01+09:00", "自分", "†", 1L, 123456789L, "ok"]);
        counts.Add(("session_net_play", 1));

        // remaining_playersは無限大 / score_before_bonusは2^53を超える整数 / score_after_bonusは負の数
        Ins(conn, tx, "INSERT INTO clear_bonuses(clear_bonus_id,session_id,wall_time,mode,stage_index,"
                    + "winner_side,life_raw,maximum_combo,spell_attack_count,boss_attack_count,"
                    + "boss_reversal_count,remaining_players,life_bonus,maximum_combo_bonus,"
                    + "spell_attack_bonus,boss_attack_bonus,boss_reversal_bonus,remaining_players_bonus,"
                    + "total_bonus,score_before_bonus,score_after_bonus)"
                    + " VALUES(@a,@b,@c,@d,@e,@f,@g,@h,@i,@j,@k,@l,@m,@n,@o,@p,@q,@r,@s,@t,@u)",
            [10L, 1L, "2026-01-01T00:05:00+09:00", 1L, 0L, 1L, 4L, 12L, 3L, 2L, 1L,
             double.PositiveInfinity, 1000L, 2000L, 3000L, 4000L, 5000L, 6000L, 21000L,
             9007199254740993L, -1L]);
        counts.Add(("clear_bonuses", 1));

        Ins(conn, tx, "INSERT INTO stages(stage_record_id,session_id,stage_number,started_at,ended_at,"
                    + "status,opponent_character,field_id,battle_bgm_id,score_at_start,score_at_end,"
                    + "lives_at_start,lives_at_end,winner_side,clear_bonus_id,rng_seed)"
                    + " VALUES(@a,@b,@c,@d,@e,@f,@g,@h,@i,@j,@k,@l,@m,@n,@o,@p)",
            [20L, 1L, 1L, "2026-01-01T00:00:10+09:00", "2026-01-01T00:05:00+09:00", "completed",
             // 0.1+0.2は2進数の誤差で0.3とは違うビット列になる
             5L, 8L, 12L, 0L, 12345L, 0.1 + 0.2, double.MaxValue, 1L, 10L, null]);
        Ins(conn, tx, "INSERT INTO stages(stage_record_id,session_id,stage_number,started_at,ended_at,"
                    + "status,opponent_character,field_id,battle_bgm_id,score_at_start,score_at_end,"
                    + "lives_at_start,lives_at_end,winner_side,clear_bonus_id,rng_seed)"
                    + " VALUES(@a,@b,@c,@d,@e,@f,@g,@h,@i,@j,@k,@l,@m,@n,@o,@p)",
            // clear_bonus_idがNULLの面。lives_at_startは最小の非正規化数
            [21L, 2L, 1L, "2026-01-01T01:00:10+09:00", null, "aborted",
             null, null, null, 0L, 0L, double.Epsilon, -0.0, null, null, 65535L]);
        counts.Add(("stages", 2));

        Ins(conn, tx, "INSERT INTO rounds(round_record_id,session_id,stage_record_id,round_number,"
                    + "started_at,ended_at,status,duration_frames,winner_side,score_1_at_start,"
                    + "score_2_at_start,score_1_at_end,score_2_at_end,life_1_raw_at_start,"
                    + "life_2_raw_at_start,life_1_raw_at_end,life_2_raw_at_end,lives_1_at_start,"
                    + "lives_1_at_end,pause_used) VALUES(@a,@b,@c,@d,@e,@f,@g,@h,@i,@j,@k,@l,@m,@n,@o,@p,@q,@r,@s,@t)",
            // pause_usedに1を入れて出力を見る。ポーズの記録が正しいかを見る検査ではない
            [30L, 1L, 20L, 1L, "2026-01-01T00:00:10+09:00", "2026-01-01T00:02:00+09:00", "completed",
             6000L, 1L, 0L, 0L, 12345L, 999L, 8L, 8L, 8L, 0L, 1.0 / 3.0, 2.0, 1L]);
        counts.Add(("rounds", 1));

        // 2^53を超える整数・NULL・0を混ぜる
        Ins(conn, tx, "INSERT INTO round_metrics(round_record_id,p1_spell_points_total,p2_spell_points_total,"
                    + "p1_boss_present_ticks,p2_boss_present_ticks,analysis_version) VALUES(@a,@b,@c,@d,@e,@f)",
            [30L, 240L, 9007199254740993L, 0L, null, 3L]);
        counts.Add(("round_metrics", 1));

        // JSONの読み取りで扱いが分かれやすい値
        var payloads = new (long Id, long Session, string Json)[]
        {
            (40, 1, """{"delta":1,"side":2}"""),
            (41, 1, "{oops"), // 壊れたJSON（出力ではj!:が付く）
            (42, 1, """{"nan":NaN,"inf":Infinity,"ninf":-Infinity}"""), // 規格にはない値。Pythonのjsonは読める
            (43, 1, """{"big":123456789012345678901234567890}"""), // 64bitを超える整数
            (44, 1, """{"a":1,"a":2}"""), // 同じ鍵が2回（後の値が残る）
            // 鍵はUTF-8のバイト順に並べる。非BMPの文字はエスケープせずにそのまま入れる
            (45, 1, "{\"\u3042\":1,\"\U00020BB7\":2,\"\ue000\":3,\"z\":4}"),
            (46, 1, "123"), // 根が整数
            (47, 1, "\"\\u0000\\u007f\\ud800\""), // 制御文字・DEL・孤立サロゲート
            (48, 1, "null"), // 根がnull
            (49, 1, "[]"),
            (50, 1, "{}"),
            (51, 1, """{"e":[1.0,1e400,-0.0,5e-324,0.1]}"""), // 小数の端（1e400はinf）
            (52, 1, "  \t\r\n {\"pad\":1} \n"), // 前後の空白（JSONの空白の4種）
            (53, 2, "{\"tab\":\"a\\tb\",\"nl\":\"a\\nb\"}"), // 値の中のTAB / 改行
        };
        foreach (var (id, session, json) in payloads)
        {
            Ins(conn, tx, "INSERT INTO events(event_id,session_id,wall_time,event_type,game_frame,"
                        + "side,payload_json) VALUES(@a,@b,@c,@d,@e,@f,@g)",
                [id, session, "2026-01-01T00:00:20+09:00", "SYNTH", 1234L, 1L, json]);
        }
        // payload_jsonにBLOB（Pythonのjson.loadsはbytesも読む）
        Ins(conn, tx, "INSERT INTO events(event_id,session_id,wall_time,event_type,game_frame,"
                    + "side,payload_json) VALUES(@a,@b,@c,@d,@e,@f,@g)",
            [54L, 1L, "2026-01-01T00:00:21+09:00", "SYNTH_BLOB", null, null,
             System.Text.Encoding.UTF8.GetBytes("""{"blob":true}""")]);
        counts.Add(("events", payloads.Length + 1));

        var corpus = ParitySpec.CorpusReplaySha256;
        Ins(conn, tx, ReplaySql,
            [60L, corpus[0], 1234L, "2026-01-01T00:00:00.123456+09:00", "x", "y", "Game",
             1L, 2L, "名前\t改行\n", "2026/01/01", 3L, 4L, "", "\U00020BB7", 1L, 2L, "decoded",
             """{"ok":true,"f":0.30000000000000004}""", null]);
        Ins(conn, tx, ReplaySql,
            // この行から3本でmtimeの形を変える。NULL / 小数なし / 小数で終わり時間帯なし
            [61L, corpus[1], 0L, null, "x", "y", "Adonis",
             null, null, null, null, null, null, null, null, null, null, "decode_failed", null, 1L]);
        Ins(conn, tx, ReplaySql,
            [62L, corpus[2], 2L, "2026-01-01T00:00:00+09:00", "x", "y", "Adonis",
             1L, 2L, "p", "d", 3L, 4L, "a", "b", 0L, 1L, "decoded", "こわれたJSON", 0L]);
        Ins(conn, tx, ReplaySql,
            [63L, corpus[3], 3L, "2026-01-01T00:00:00.5", "x", "y", "Game",
             1L, 2L, "p", "d", 3L, 4L, "a", "b", 1L, 1L, "decoded", "[1,2,3]", null]);
        Ins(conn, tx, ReplaySql,
            // 対象外のリプレイ。出力に出たら絞り込みが働いていない
            [64L, "0000000000000000000000000000000000000000000000000000000000000000", 4L,
             "2026-01-01T00:00:00+09:00", "x", "y", "Game",
             1L, 2L, "外", "d", 3L, 4L, "a", "b", 1L, 1L, "decoded", "{}", null]);
        // 残りの対象のリプレイも入れる。入れないとcorpus-missingになって突き合わせる行が減る
        for (var i = 4; i < corpus.Length; i++)
        {
            Ins(conn, tx, ReplaySql,
                [65L + i - 4, corpus[i], (long)i, "2026-01-01T00:00:00+09:00", "x", "y", "Game",
                 1L, 2L, "p" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                 "d", 3L, 4L, "a", "b", 1L, 1L, "decoded", "{}", null]);
        }
        counts.Add(("replays", 5 + corpus.Length - 4));

        var paths = new (long Id, long Replay, string Full, string Name, string? Hint)[]
        {
            (70, 60, @"C:\a\b\th9_01.rpy", "th9_01.rpy", "replay"),
            (71, 60, "/mnt/c/a/b/th9_02.rpy", "th9_02.rpy", null), // 区切りが / だけ
            (72, 61, "th9_03.rpy", "th9_03.rpy", ""), // 区切りがない
            (73, 64, @"C:\out\th9_99.rpy", "th9_99.rpy", "out"), // 対象外のリプレイのパス
        };
        foreach (var (id, replay, full, name, hint) in paths)
        {
            Ins(conn, tx, "INSERT INTO replay_paths(replay_path_id,replay_id,full_path,filename,"
                        + "parent_hint,first_seen_at,last_seen_at,is_current) VALUES(@a,@b,@c,@d,@e,@f,@g,@h)",
                [id, replay, full, name, hint, "x", "y", 1L]);
        }
        counts.Add(("replay_paths", paths.Length));

        foreach (var (session, replay) in new (long, long)[] { (1, 60), (1, 61), (2, 62), (2, 63), (4, 64) })
        {
            Ins(conn, tx, "INSERT INTO session_replays(session_id,replay_id,link_confidence,link_method)"
                        + " VALUES(@a,@b,@c,@d)", [session, replay, 1.0, "replay-scan"]);
        }
        counts.Add(("session_replays", 5));

        // 表ごと突き合わせから外す3表。行があっても出力されないことを見る
        Ins(conn, tx, "INSERT INTO deleted_sessions(session_id,deleted_at,payload_json)"
                    + " VALUES(@a,@b,@c)", [999L, "x", "{}"]);
        Ins(conn, tx, "INSERT INTO replay_scan_jobs(job_id,started_at,ended_at,status,speed_setting,note)"
                    + " VALUES(@a,@b,@c,@d,@e,@f)", [90L, "x", "y", "done", 4L, null]);
        Ins(conn, tx, "INSERT INTO replay_scan_items(item_id,job_id,replay_id,started_at,status)"
                    + " VALUES(@a,@b,@c,@d,@e)", [91L, 90L, 60L, "x", "done"]);
        counts.Add(("deleted_sessions", 1));
        counts.Add(("replay_scan_jobs", 1));
        counts.Add(("replay_scan_items", 1));

        Ins(conn, tx, "INSERT INTO db_meta(key,value) VALUES(@a,@b)", ["session_id_high_water", "4"]);
        Ins(conn, tx, "INSERT INTO db_meta(key,value) VALUES(@a,@b)", ["synthetic_extra", "12"]);
        counts.Add(("db_meta", 2));

        Ins(conn, tx, "INSERT INTO players(player_id,display_name,created_at)"
                    + " VALUES(@a,@b,@c)", [100L, "自分", "x"]);
        Ins(conn, tx, "INSERT INTO players(player_id,display_name,created_at)"
                    + " VALUES(@a,@b,@c)", [101L, "\U00020BB7", "y"]);
        counts.Add(("players", 2));

        Ins(conn, tx, "INSERT INTO player_aliases(name,player_id)"
                    + " VALUES(@a,@b)", ["†", 100L]);
        Ins(conn, tx, "INSERT INTO player_aliases(name,player_id)"
                    + " VALUES(@a,@b)", ["", 101L]);
        counts.Add(("player_aliases", 2));

        tx.Commit();
        return counts;
    }

    private const string ReplaySql =
        "INSERT INTO replays(replay_id,sha256,file_size,mtime,first_seen_at,last_seen_at,source,"
        + "mode,difficulty,player_name,replay_date,p1_char,p2_char,p1_name,p2_name,is_own,owner_side,"
        + "decode_status,decoded_json,own_override)"
        + " VALUES(@a,@b,@c,@d,@e,@f,@g,@h,@i,@j,@k,@l,@m,@n,@o,@p,@q,@r,@s,@t)";

    /// <summary>1行入れる。パラメーターの名前は<c>@a</c>から始まる英字1文字。</summary>
    private static void Ins(SqliteConnection conn, SqliteTransaction tx, string sql,
                            IReadOnlyList<object?> values)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        for (var i = 0; i < values.Count; i++)
        {
            cmd.Parameters.AddWithValue("@" + (char)('a' + i), values[i] ?? DBNull.Value);
        }
        cmd.ExecuteNonQuery();
    }
}
