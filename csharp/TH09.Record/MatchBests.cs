using Microsoft.Data.Sqlite;

namespace TH09.Record;

/// <summary>対戦の自己ベスト（最も長く続いたラウンドの時間）をDBから読む。</summary>
/// <remarks>
/// 対戦は長く続くほど良いとする。Story / Extraの最短時間とは逆。対戦に制限時間はないので長すぎる値を除く上限は設けない。
/// 最後まで終わったラウンドだけを数える。中断したラウンドの<c>duration_frames</c>は記録が止まるまでの長さなので使えない。
/// 統計画面の「ラウンド最長時間」は中断したラウンドも数えるので値が一致しないことがある。
/// </remarks>
public static class MatchBests
{
    /// <summary>対戦のマッチを自分の側から見た情報にして<c>session_id</c>ごとに返す。</summary>
    /// <param name="names">側の判定に使う自分の名前。<c>null</c>ならDBから集める。</param>
    /// <param name="onlySid">このマッチだけを読む。<c>null</c> = 全部。</param>
    /// <param name="ignoreCase">名前の大文字と小文字を区別しないか。<c>null</c>なら設定の値（<see cref="OwnNameReader.IgnoreCaseFromConfig"/>）。</param>
    public static Dictionary<long, MatchSessionInfo> Sessions(
        SqliteConnection c, IReadOnlyList<string>? names = null, long? onlySid = null,
        bool? ignoreCase = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        names ??= OwnNameReader.OwnReplayNames(c).Names;
        var ic = ignoreCase ?? OwnNameReader.IgnoreCaseFromConfig();
        var partial = OwnNameReader.PartialFromConfig();
        var seats = Seats(c);
        const string cols = "r.source,r.p1_name,r.p2_name,r.owner_side,r.own_override";
        // 1つのマッチに複数のリプレイが紐付いていても1つだけ選ぶ。選ばないと同じマッチの行が増える
        var mark = ReplayMarkNet.ExistsSql("sr.replay_id");

        using var cmd = c.CreateCommand();
        var q = "SELECT s.session_id sid,m.game_mode,m.difficulty,m.p1_character,m.p2_character,"
              + "m.p1_control,m.p2_control,m.execution_type,sr.replay_id," + cols + "," + mark + " higan_mark"
              + " FROM sessions s JOIN session_metadata m USING(session_id)"
              + " LEFT JOIN session_replays sr ON sr.session_id=s.session_id AND sr.replay_id="
              + ScanLink.PrimaryReplaySql
              + " LEFT JOIN replays r ON r.replay_id=sr.replay_id"
              + " WHERE m.game_mode=2";
        if (onlySid is long only)
        {
            q += " AND s.session_id=$0";
            cmd.Parameters.AddWithValue("$0", only);
        }
        cmd.CommandText = q;

        var outMap = new Dictionary<long, MatchSessionInfo>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var sid = r.GetInt64(0);
            var gameMode = Long(r, 1);
            var diff = Long(r, 2);
            var p1Char = Long(r, 3);
            var p2Char = Long(r, 4);
            var p1Control = Long(r, 5);
            var p2Control = Long(r, 6);
            var execType = Text(r, 7);
            var replayId = Long(r, 8);
            var source = Text(r, 9);
            var p1Name = Text(r, 10);
            var p2Name = Text(r, 11);
            var ownerSide = Long(r, 12);
            var ownOverride = Long(r, 13);
            var higanMark = r.GetInt64(14) != 0;

            outMap[sid] = MatchBestRules.SessionInfoOf(
                sid, gameMode, diff, p1Char, p2Char, p1Control, p2Control, execType, replayId, source,
                p1Name, p2Name, ownerSide, ownOverride, higanMark, names,
                seats.TryGetValue(sid, out var seat) ? seat : null, ic, partial);
        }
        return outMap;
    }

    /// <summary>1マッチを自分の側から見た情報。対戦でなければ<c>null</c>。</summary>
    public static MatchSessionInfo? Context(SqliteConnection c, long sid, IReadOnlyList<string>? names = null)
        => Sessions(c, names, onlySid: sid).TryGetValue(sid, out var v) ? v : null;

    /// <summary>SB（区分・自分のキャラ・相手のキャラごとの自己ベスト）を読む。</summary>
    /// <param name="excludeSid">このマッチを除いて選ぶ。進行中の対戦と比べるときに使う。</param>
    /// <param name="ownOnly">他人のリプレイの記録を除くか。</param>
    /// <remarks>中断したラウンドしかない組み合わせは0本の結果として返す。対戦したことがない組み合わせと区別するため。</remarks>
    public static IReadOnlyDictionary<MatchKey, MatchBestCell> Bests(
        SqliteConnection c, long? excludeSid = null, bool ownOnly = true, IReadOnlyList<string>? names = null)
        => BestsBoth(c, excludeSid, ownOnly, names).WithOpponent;

    /// <summary>PB（区分・自分のキャラごとの自己ベスト）を読む。相手のキャラは問わない。引数は<see cref="Bests"/>と同じ。</summary>
    public static IReadOnlyDictionary<MatchPlayerKey, MatchBestCell> PlayerBests(
        SqliteConnection c, long? excludeSid = null, bool ownOnly = true, IReadOnlyList<string>? names = null)
        => BestsBoth(c, excludeSid, ownOnly, names).ByPlayer;

    /// <summary>SB（<see cref="Bests"/>）とPB（<see cref="PlayerBests"/>）を1回の読み取りでまとめて作る。</summary>
    public static MatchBestsBoth BestsBoth(
        SqliteConnection c, long? excludeSid = null, bool ownOnly = true, IReadOnlyList<string>? names = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        var ses = Sessions(c, names);
        var scanBySid = SessionProtection.Scanned(c).ReplayBySession;

        var withFoe = new Dictionary<MatchKey, MatchBestCell>();
        var withFoeSeen = new Dictionary<MatchKey, HashSet<long>>();
        var byPlayer = new Dictionary<MatchPlayerKey, MatchBestCell>();
        var byPlayerSeen = new Dictionary<MatchPlayerKey, HashSet<long>>();

        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT r.session_id sid,r.round_number rn,r.duration_frames f,r.status"
                        + " FROM rounds r JOIN session_metadata m USING(session_id)"
                        + " WHERE m.game_mode=2 ORDER BY r.round_record_id";
        using var rd = cmd.ExecuteReader();
        while (rd.Read())
        {
            var sid = rd.GetInt64(0);
            if (!ses.TryGetValue(sid, out var s) || s.Side is null) continue;
            if (excludeSid is long ex && sid == ex) continue;
            if (ownOnly && !s.Own) continue;

            var round = Long(rd, 1);
            var status = Text(rd, 3);
            var frames = Long(rd, 2);

            MatchBestRules.Bump(withFoe, withFoeSeen, new MatchKey(s.Bucket, s.Me, s.Foe), sid, status, frames, round, scanBySid);
            MatchBestRules.Bump(byPlayer, byPlayerSeen, new MatchPlayerKey(s.Bucket, s.Me), sid, status, frames, round, scanBySid);
        }
        return new MatchBestsBoth(withFoe, byPlayer);
    }

    /// <summary><see cref="Bests"/>の結果と側の判定に使った名前を返す。</summary>
    public static MatchProgressBests Progress(SqliteConnection c, long? excludeSid = null, bool ownOnly = true)
    {
        ArgumentNullException.ThrowIfNull(c);
        var names = OwnNameReader.OwnReplayNames(c).Names;
        return new MatchProgressBests(Bests(c, excludeSid, ownOnly, names), names);
    }

    /// <summary>マッチごとの<c>session_net_play.seat</c>。表を読めなければ空を返す。側の判定はこの値なしでもできる。</summary>
    private static Dictionary<long, long?> Seats(SqliteConnection c)
    {
        var outMap = new Dictionary<long, long?>();
        try
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT session_id,seat FROM session_net_play";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                // 数でない値が入っていることもある。数として読めなければnullにする
                long? seat = null;
                if (!r.IsDBNull(1)) seat = MatchBestRules.SeatOf(r.GetValue(1));
                outMap[r.GetInt64(0)] = seat;
            }
        }
        catch (SqliteException)
        {
            return [];
        }
        return outMap;
    }

    internal static long? Long(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt64(i);

    internal static string? Text(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}
