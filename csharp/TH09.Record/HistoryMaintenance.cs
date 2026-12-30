using System.Globalization;
using Microsoft.Data.Sqlite;
using TH09.Record.Generated;

namespace TH09.Record;

/// <summary>履歴の整理で消さないマッチを決める。DBには書かない。</summary>
/// <remarks>消すのは<see cref="SessionDelete"/>。</remarks>
public static class SessionProtection
{
    /// <summary>最終スコアの自己ベスト1つ。</summary>
    /// <param name="Source"><c>live</c> = その場で記録したプレイ、<c>scan</c> = 走査したリプレイ、<c>replay</c> = 走査していないリプレイ（スコアは概算）。</param>
    /// <param name="SessionId">マッチの番号。<c>replay</c>なら<c>null</c>。</param>
    /// <param name="ReplayId">リプレイの番号。<c>live</c>なら<c>null</c>。</param>
    public sealed record FinalScoreBest(long? Mode, long? Character, long? Difficulty, long Score,
                                        string Source, long? SessionId, long? ReplayId);

    /// <summary>走査したリプレイとマッチの対応。</summary>
    /// <param name="ReplacedReplayIds">全部の面がマッチに記録されているリプレイ。正確な記録があるのでスコアの概算は使わない。</param>
    /// <param name="ReplayBySession">走査で作った全部のマッチの番号と、そのリプレイの番号。</param>
    public sealed record ScannedLinks(HashSet<long> ReplacedReplayIds, Dictionary<long, long> ReplayBySession);

    /// <summary>整理で消さないマッチ。</summary>
    /// <remarks>
    /// 1. 区間ベスト（スコアか時間）のマッチ。同じ記録のマッチが複数あれば全部
    /// 2. 最終スコアの自己ベストのマッチ
    /// 3. 走査で作ったマッチ
    /// 対戦の最長ラウンドのベストは対象にしていないので消えることがある。
    /// </remarks>
    public static HashSet<long> ProtectedSessionIds(SqliteConnection c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var prot = new HashSet<long>();
        foreach (var d in Repository.SegmentBests(c).Values)
        {
            if (d.Score is { } s) prot.UnionWith(s.Holders);
            if (d.Time is { } t) prot.UnionWith(t.Holders);
        }
        foreach (var r in FinalScoreBests(c, ownOnly: true))
        {
            // スコアが0のベスト（そのキャラと難易度のプレイが1つしかないときなど）は残す価値がない
            if (r.Source is "live" or "scan" && r.SessionId is long sid && r.Score > 0) prot.Add(sid);
        }
        prot.UnionWith(Scanned(c).ReplayBySession.Keys);
        return prot;
    }

    /// <summary>モード・キャラ・難易度ごとの最終スコアの自己ベスト。</summary>
    /// <remarks>
    /// マッチは<c>score_at_end</c>の最大を使うので正確。
    /// 走査していないリプレイは各面の開始時のスコアしか分からないのでその最大を使う。最後の面で得た分が入らず、実際より低い概算になる。
    /// </remarks>
    /// <param name="excludeSid">比べる対象から外すマッチ。</param>
    public static List<FinalScoreBest> FinalScoreBests(SqliteConnection c, bool ownOnly = true,
                                                       long? excludeSid = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        var links = Scanned(c);
        HashSet<long> skip = ownOnly ? Repository.ForeignSessionIds(c) : [];

        var live = new Dictionary<(long?, long?, long?), (long Score, long Sid)>();
        using (var cmd = c.CreateCommand())
        {
            var q = "SELECT s.session_id sid,m.game_mode mode,m.p1_character ch,m.difficulty diff,"
                  + "MAX(st.score_at_end) fin FROM sessions s JOIN session_metadata m USING(session_id)"
                  + " JOIN stages st ON st.session_id=s.session_id"
                  + " WHERE m.game_mode IN (0,1) AND st.score_at_end IS NOT NULL";
            if (excludeSid is long ex)
            {
                q += " AND s.session_id<>$0";
                cmd.Parameters.AddWithValue("$0", ex);
            }
            cmd.CommandText = q + " GROUP BY s.session_id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var sid = r.GetInt64(0);
                if (r.IsDBNull(4) || skip.Contains(sid)) continue;
                var fin = r.GetInt64(4);
                var k = (Long(r, 1), Long(r, 2), Long(r, 3));
                if (!live.TryGetValue(k, out var cur) || fin > cur.Score) live[k] = (fin, sid);
            }
        }

        // 同じスコアなら先に出たリプレイを残す
        var rep = new Dictionary<(long?, long?, long?), (long Score, long Rid)>();
        foreach (var x in SelfBests.ReplayFinalScores(c, ownOnly))
        {
            var k = (x.Mode, x.Character, x.Difficulty);
            if (!rep.TryGetValue(k, out var cur) || x.Score > cur.Score) rep[k] = (x.Score, x.ReplayId);
        }

        var rows = new List<FinalScoreBest>();
        var keys = new HashSet<(long?, long?, long?)>(live.Keys);
        keys.UnionWith(rep.Keys);
        foreach (var k in keys)
        {
            var hasLive = live.TryGetValue(k, out var lv);
            var hasRep = rep.TryGetValue(k, out var rp);
            FinalScoreBest row;
            if (hasLive && (!hasRep || lv.Score >= rp.Score))
                row = links.ReplayBySession.TryGetValue(lv.Sid, out var linked)
                    ? new FinalScoreBest(k.Item1, k.Item2, k.Item3, lv.Score, "scan", lv.Sid, linked)
                    : new FinalScoreBest(k.Item1, k.Item2, k.Item3, lv.Score, "live", lv.Sid, null);
            else
                row = new FinalScoreBest(k.Item1, k.Item2, k.Item3, rp.Score, "replay", null, rp.Rid);
            rows.Add(row);
        }
        // キャラ・難易度・モードの順に並べる。nullは99とみなして後ろに置く
        rows.Sort((a, b) =>
        {
            var x = N(a.Character).CompareTo(N(b.Character));
            if (x != 0) return x;
            x = N(a.Difficulty).CompareTo(N(b.Difficulty));
            return x != 0 ? x : N(a.Mode).CompareTo(N(b.Mode));
        });
        return rows;

        static long N(long? v) => v ?? 99;
    }

    /// <summary>走査したリプレイとマッチの対応を取る。</summary>
    /// <remarks><see cref="ScannedLinks.ReplacedReplayIds"/>に入れるのはモード・難易度・キャラがリプレイと同じで、記録した面の数がリプレイの1P側の面の数以上のものだけ。</remarks>
    public static ScannedLinks Scanned(SqliteConnection c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var rid = new HashSet<long>();
        var bySid = new Dictionary<long, long>();
        using var cmd = c.CreateCommand();
        cmd.CommandText =
            "SELECT sr.session_id sid,sr.replay_id rid,r.decoded_json dj,r.mode rm,r.difficulty rd,r.p1_char rc,"
            + "m.game_mode sm,m.difficulty sd,m.p1_character sc,"
            + "(SELECT COUNT(*) FROM stages st WHERE st.session_id=sr.session_id) nst"
            + " FROM session_replays sr JOIN sessions s USING(session_id) JOIN replays r USING(replay_id)"
            + " LEFT JOIN session_metadata m USING(session_id) WHERE sr.link_method=$0";
        cmd.Parameters.AddWithValue("$0", RecordLabels.ScanLinkMethod);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var sid = r.GetInt64(0);
            var replay = r.GetInt64(1);
            bySid.TryAdd(sid, replay);
            if (Long(r, 6) != Long(r, 3) || Long(r, 7) != Long(r, 4) || Long(r, 8) != Long(r, 5)) continue;
            int want;
            try
            {
                var dj = r.IsDBNull(2) ? null : r.GetString(2);
                want = ReplayStages.P1Stages(dj).Count;
            }
            catch (Exception exc) when (exc is InvalidDataException or OverflowException)
            {
                continue; // 読めない行は飛ばす
            }
            if (want > 0 && r.GetInt64(9) >= want) rid.Add(replay);
        }
        return new ScannedLinks(rid, bySid);
    }

    /// <summary>マッチの区分。リプレイの再生なら<c>replay</c>、最後まで終わった面が1つでもあれば<c>completed</c>、なければ<c>aborted</c>。</summary>
    public static string SessionCategory(SqliteConnection c, long sessionId, string? executionType)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (executionType == RecordLabels.ExecReplay) return "replay";
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM stages WHERE session_id=$0 AND status='completed' LIMIT 1";
        cmd.Parameters.AddWithValue("$0", sessionId);
        return cmd.ExecuteScalar() is not null ? "completed" : "aborted";
    }

    /// <summary>走査していないリプレイの最終スコアの概算を求める。1P側の面の開始時のスコアの最大を使う。</summary>
    /// <returns>求められたかどうか。面のデータがなければ求められない。</returns>
    internal static bool TryFinalOfReplay(string? decodedJson, out long fin)
    {
        fin = 0;
        CanonJson.Node root;
        try
        {
            if (decodedJson is null) return false;
            root = ReplayStages.Parse(decodedJson);
        }
        catch (InvalidDataException)
        {
            return false;
        }
        if (root.Kind != CanonJson.Kind.Object) return false;
        var stages = root.Members.TryGetValue("stages", out var v) ? v : null;
        if (stages is null || stages.Kind == CanonJson.Kind.Null) stages = null;
        if (stages is null) return false;
        if (stages.Kind != CanonJson.Kind.Array)
            throw new InvalidDataException("decoded_jsonのstagesが配列でない（原本はforが回らずに落ちる）");
        var found = false;
        foreach (var s in stages.Items)
        {
            if (s.Kind != CanonJson.Kind.Object)
                throw new InvalidDataException("stagesの要素がオブジェクトでない（原本は .get() でAttributeError）");
            if (!s.Members.TryGetValue("index", out var idx) || idx.Kind == CanonJson.Kind.Null) continue;
            if (ReplayStages.AsPythonInt(idx, "index") > 8) continue;
            if (!s.Members.TryGetValue("score", out var sc) || sc.Kind == CanonJson.Kind.Null) continue;
            var value = ReplayStages.AsPythonInt(sc, "score");
            if (!found || value > fin) { fin = value; found = true; }
        }
        return found;
    }

    private static long? Long(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt64(i);

}

/// <summary>整理の計画。</summary>
/// <param name="ToDelete">消すマッチ。中断したプレイとリプレイの再生が先で、完走したプレイが後。</param>
/// <param name="Protected">消さないと決めたマッチ（<see cref="SessionProtection.ProtectedSessionIds"/>）。</param>
public sealed record PrunePlan(IReadOnlyList<long> ToDelete, IReadOnlySet<long> Protected,
                               IReadOnlyList<long> AbortedOrReplay, IReadOnlyList<long> Completed);

/// <summary>本体DBのパスを受け取り、履歴の整理と削除をする。<c>TH09.Shell</c>が使う。</summary>
/// <remarks>
/// 消すマッチは<see cref="Plan(string, int, int)"/>が選ぶ。<see cref="Delete"/>は渡された番号をそのまま消し、選び直さない。利用者が確認したものと違うマッチを消さないため。
/// 利用者のDBを整理するための型なので本物の場所でも断らない。検査や診断のコマンドは先に<see cref="PointsAtRealData"/>で調べて断る。
/// </remarks>
public static class HistoryMaintenance
{
    /// <summary>整理で消さないマッチ。</summary>
    /// <exception cref="FileNotFoundException">本体DBがないか開けない。</exception>
    public static HashSet<long> ProtectedSessionIds(string mainDb)
    {
        using var db = OpenReadOnly(mainDb);
        return SessionProtection.ProtectedSessionIds(db.Connection);
    }

    /// <summary>整理の計画を作る。DBには書かない。</summary>
    /// <param name="keepAbortedReplay">中断したプレイとリプレイの再生を新しい順に残す数。0以下なら全部残す。</param>
    /// <param name="keepCompleted">完走したプレイを新しい順に残す数。0以下なら全部残す。</param>
    public static PrunePlan Plan(string mainDb, int keepAbortedReplay, int keepCompleted)
    {
        using var db = OpenReadOnly(mainDb);
        return Plan(db.Connection, keepAbortedReplay, keepCompleted);
    }

    public static PrunePlan Plan(SqliteConnection c, int keepAbortedReplay, int keepCompleted)
    {
        ArgumentNullException.ThrowIfNull(c);
        var protectedIds = SessionProtection.ProtectedSessionIds(c);
        var abrep = new List<long>();
        var completed = new List<long>();
        var listed = new List<(long Sid, string? ExecutionType)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT s.session_id sid,m.execution_type et FROM sessions s"
                            + " LEFT JOIN session_metadata m USING(session_id) ORDER BY s.session_id DESC";
            using var r = cmd.ExecuteReader();
            while (r.Read()) listed.Add((r.GetInt64(0), r.IsDBNull(1) ? null : r.GetString(1)));
        }
        foreach (var (sid, et) in listed)
        {
            var cat = SessionProtection.SessionCategory(c, sid, et);
            (cat == "completed" ? completed : abrep).Add(sid);
        }
        var toDelete = new List<long>();
        toDelete.AddRange(Over(abrep, keepAbortedReplay, protectedIds));
        toDelete.AddRange(Over(completed, keepCompleted, protectedIds));
        return new PrunePlan(toDelete, protectedIds, abrep, completed);
    }

    /// <summary>マッチを本体DBとLayer 0から消す。</summary>
    /// <param name="mainDb">本体DB。なければ例外を出す。</param>
    /// <param name="layer0Db">Layer 0。<c>null</c>ならLayer 0を使っていないとみなす。</param>
    /// <param name="isRecording">監視か走査が書き込み中かを返す。<c>null</c>なら<see cref="IsWriterBusy"/>を使う。検査と診断だけが渡す。</param>
    /// <exception cref="RecordingSessionException">記録中のマッチが含まれている。1つも消していない。</exception>
    public static SessionDeleteResult Delete(string mainDb, string? layer0Db, IReadOnlyList<long> sessionIds,
                                             Action<string>? log = null, Func<bool>? isRecording = null)
    {
        ArgumentNullException.ThrowIfNull(sessionIds);
        // OpenReadWriteはファイルがなければ空のDBを作るので先に調べる
        if (!File.Exists(mainDb)) throw new FileNotFoundException("本体DBがありません: " + mainDb, mainDb);
        using var db = RecordDb.OpenReadWrite(mainDb);
        // 古い形のDBは今の形に直してから消す。このアプリより新しい形のDBなら例外が出る
        SchemaVersion.PrepareWithoutLock(db);
        return SessionDelete.Run(db.Connection, sessionIds, layer0Db, log,
                                 isRecording: isRecording ?? IsWriterBusy);
    }

    /// <summary>監視か走査が本体DBに書くためのロックを持っているか。</summary>
    public static bool IsWriterBusy() => OperatingSystem.IsWindows() && ScanLedger.WriterIsBusy();

    /// <summary>本物の記録の場所を指しているか。検査と診断のコマンドが断るのに使う。</summary>
    /// <remarks>Layer 0の<c>-</c>は「使わない」という指定なので調べない。パスとみなすと作業フォルダの下のファイルになる。</remarks>
    public static bool PointsAtRealData(string mainDb, string? layer0Db)
        => RealDbGuard.FileRefusal(mainDb, layer0Db == SessionDeleteDump.NoLayer0 ? null : layer0Db) is not null;

    /// <summary>新しい順の<paramref name="ordered"/>から<paramref name="keep"/>件を残し、超えた分を返す。消さないと決めたマッチは数に入れず、返しもしない。</summary>
    private static List<long> Over(List<long> ordered, int keep, HashSet<long> protectedIds)
    {
        var extra = new List<long>();
        if (keep <= 0) return extra;
        var kept = 0;
        foreach (var sid in ordered)
        {
            if (protectedIds.Contains(sid)) continue;
            kept++;
            if (kept > keep) extra.Add(sid);
        }
        return extra;
    }

    private static RecordDb OpenReadOnly(string mainDb)
        => RecordDb.OpenReadOnly(mainDb)
           ?? throw new FileNotFoundException("本体DBを読み取り専用で開けません: " + mainDb, mainDb);
}
