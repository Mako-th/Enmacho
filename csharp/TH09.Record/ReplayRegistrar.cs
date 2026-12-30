using System.Globalization;
using Microsoft.Data.Sqlite;
using TH09.Generated;
using TH09.Record.Generated;

using Replays = TH09.Generated.DbColumns.Replays;
using PathRows = TH09.Generated.DbColumns.ReplayPaths;
using Links = TH09.Generated.DbColumns.SessionReplays;
using Sessions = TH09.Generated.DbColumns.Sessions;
using Marks = TH09.Generated.DbColumns.ReplayMarks;
using MarkRounds = TH09.Generated.DbColumns.ReplayMarkRounds;

namespace TH09.Record;

/// <summary>登録するリプレイ1本から読んだ値。</summary>
/// <remarks>リプレイの復号と、所有・出どころの判定は<c>TH09.Replay</c>が行う。<c>TH09.Record</c>は<c>TH09.Replay</c>を参照しないので結果をこの型で受け取る。</remarks>
/// <param name="Status"><c>replays.decode_status</c>に入れる値（<c>decoded</c> / <c>decode_failed</c>）。</param>
/// <param name="Decoded">復号できたか。</param>
/// <param name="Source">このファイルだけを見て判定した出どころ（<c>Adonis</c> / <c>Game</c>）。DBに書く値は登録済みの値も見て決めるのでこれと違うことがある。</param>
/// <param name="OwnerSideAuto">所有の自動判定の結果。1 = 自分（1P）、2 = 自分（2P）、0 = 他人、<c>null</c> = 判定できない。復号できなかったリプレイでは使わない。</param>
/// <param name="DecodedJson"><c>replays.decoded_json</c>にそのまま入れる文字列。</param>
/// <param name="Sha256">ファイル全体のSHA-256（<c>TH09.Replay.ReplayKey</c>の結果）。同じリプレイかはこの値で判断する。</param>
/// <param name="Mark">HiganRToolの印。<c>null</c>なら前に登録した印の行も消す。</param>
public sealed record ReplayFacts(
    string Status,
    bool Decoded,
    string Source,
    int? OwnerSideAuto,
    long? Mode,
    long? Difficulty,
    string? PlayerName,
    string? ReplayDate,
    long? P1Char,
    long? P2Char,
    string? P1Name,
    string? P2Name,
    string DecodedJson,
    string Sha256,
    ReplayMarkFacts? Mark = null);

/// <summary>更新時刻から推測してマッチに紐付けた結果。</summary>
/// <param name="SessionId">リプレイの更新時刻にいちばん近い時刻に終わったマッチ。</param>
/// <param name="Confidence">推測の確度。時刻が近い順に0.95 / 0.85 / 0.65。</param>
/// <param name="Seconds">更新時刻とマッチの終了時刻の差（秒）。</param>
/// <param name="Written">紐付けを書いたかどうか。確度1.0以上の紐付けが既にあれば書かない。</param>
public sealed record ReplayLinkResult(long SessionId, double Confidence, double Seconds, bool Written);

/// <summary>リプレイ1本を登録した結果。</summary>
/// <remarks><paramref name="Excluded"/>か<paramref name="Deferred"/>が真なら何も書いていない。<paramref name="ReplayId"/>は0になり、ほかの値も意味を持たない。</remarks>
/// <param name="ReplayInserted">初めて見る中身のリプレイなので<c>replays</c>に行を足したか。</param>
/// <param name="PathInserted">初めて見る置き場所なので<c>replay_paths</c>に行を足したか。</param>
/// <param name="Source">DBに書いた出どころ。登録済みの値とHiganRToolの印も見て決める。</param>
/// <param name="OwnerSide">DBに書いた所有の自動判定。利用者の指定（<c>own_override</c>）は入っていない。</param>
/// <param name="IsOwn">DBに書いた<c>is_own</c>。1 = 自分、0 = 他人、<c>null</c> = 判定できない。利用者の指定があればそれに従う。</param>
/// <param name="Link">更新時刻から推測したマッチとの紐付け。候補のマッチがないか、走査の紐付けが既にあれば<c>null</c>。</param>
/// <param name="Excluded">利用者が「以後も登録しない」とした（設定の<c>excluded_replays</c>にある）リプレイだったか。</param>
/// <param name="Deferred">読んでいる間にファイルが変わったので見送ったか。呼ぶ側は次の周期でもう一度試す。</param>
public sealed record ReplayRegistration(
    long ReplayId,
    bool ReplayInserted,
    bool PathInserted,
    string Source,
    int? OwnerSide,
    long? IsOwn,
    ReplayLinkResult? Link,
    bool Excluded = false,
    bool Deferred = false);

/// <summary>リプレイを本体DBに登録する。</summary>
/// <remarks>
/// <c>replays</c>には中身（sha256）ごとに1行、<c>replay_paths</c>には置き場所ごとに1行を作る。マッチとの紐付け（<c>session_replays</c>）とHiganRToolの印も書く。
/// 書き手のロックは取らない。このロックは<c>sessions</c>に書くものどうしの排他で、このクラスは<c>sessions</c>を読むだけ。取るようにすると監視や走査の間はリプレイを登録できなくなる。
/// 古い形式のDBを<see cref="Open"/>で更新するときだけ<see cref="SchemaVersion.PrepareWithoutLock"/>が一時的に取る。
/// </remarks>
public sealed class ReplayRegistrar : IDisposable
{

    // リプレイの更新時刻とマッチの終了時刻の差で紐付けの確度を決める
    /// <summary>差がこれより大きいマッチには紐付けない（秒）。</summary>
    public const double LinkWindowSeconds = 600.0;

    /// <summary>確度0.95にする差の上限（秒）。</summary>
    public const double LinkNearSeconds = 30.0;

    /// <summary>確度0.85にする差の上限（秒）。</summary>
    public const double LinkMidSeconds = 120.0;

    public const double LinkConfidenceNear = 0.95;

    public const double LinkConfidenceMid = 0.85;

    /// <summary>差が<see cref="LinkMidSeconds"/>を超え、<see cref="LinkWindowSeconds"/>以内のときの確度。</summary>
    public const double LinkConfidenceFar = 0.65;

    /// <summary>更新時刻から推測した紐付けの<c>link_method</c>。</summary>
    /// <remarks>走査の紐付けの<see cref="ScanLink.Method"/>とは必ず別の値にする。走査済みかの判定と自己ベストの計算は<see cref="ScanLink.Method"/>の紐付けだけを使う。</remarks>
    public static string MtimeLinkMethod => RecordLabels.MtimeLinkMethod;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly RecordDb _db;
    private readonly Func<string> _now;
    private readonly IReadOnlyList<string> _ownDirs;
    private readonly Func<IReadOnlySet<string>>? _excluded;
    private SqliteTransaction? _tx;
    private bool _closed;

    private ReplayRegistrar(RecordDb db, Func<string> now, IReadOnlyList<string> ownDirs,
                            Func<IReadOnlySet<string>>? excluded)
    {
        _db = db;
        _now = now;
        _ownDirs = ownDirs;
        _excluded = excluded;
    }

    /// <summary>本体DBを開く。なければ作る。古い形式なら更新し、足りない表と索引を足す。</summary>
    /// <param name="now">今の時刻の文字列を返す関数。検査が時刻を固定するときに渡す。<c>null</c>なら<see cref="ScanLedger.NowIso"/>。</param>
    /// <param name="ownDirs">自分のフォルダ（<see cref="Paths.OwnReplayDirs"/>）。名前で自分と分からないリプレイも、このフォルダの下にあれば自分のものとする。</param>
    /// <param name="excluded">登録しないsha256の集合を返す関数（<see cref="ExcludedReplays.Watcher"/>）。1本ごとに呼ぶ。<c>null</c>なら除外しない。</param>
    public static ReplayRegistrar Open(string dbPath, Func<string>? now = null,
                                       IReadOnlyList<string>? ownDirs = null,
                                       Func<IReadOnlySet<string>>? excluded = null)
    {
        var existed = File.Exists(dbPath);
        var db = RecordDb.OpenReadWrite(dbPath);
        try
        {
            // 表と索引を足す前に呼ぶ。古い形の表に新しい索引を作ると失敗するので先に形式を更新する。新しい形式のDBはここで断る
            SchemaVersion.PrepareWithoutLock(db);
            Schema.EnsureShape(db);
            if (!existed) SchemaVersion.StampNewlyCreated(db);
        }
        catch (Exception)
        {
            db.Dispose();
            throw;
        }
        return new ReplayRegistrar(db, now ?? ScanLedger.NowIso, ownDirs ?? [], excluded);
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        _tx?.Dispose();
        _tx = null;
        _db.Dispose();
    }


    /// <summary>リプレイ1本を登録する。</summary>
    /// <param name="fullPath">リプレイのパス。この文字列のまま<c>replay_paths.full_path</c>に入れる。</param>
    /// <param name="unchanged">ファイルが読む前から変わっていないかどうかを返す関数。変わっていれば何も書かずに見送る。<c>null</c>なら調べない。</param>
    /// <remarks>ファイルが読めなければ例外になる。途中で失敗したらそのリプレイについて書いた行を全部取り消す。</remarks>
    public ReplayRegistration Register(string fullPath, ReplayFacts facts, Func<bool>? unchanged = null)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var info = new FileInfo(fullPath);
        var size = info.Length; // ファイルがなければここで例外になる
        var mtime = new DateTimeOffset(info.LastWriteTime);
        var sha = facts.Sha256;
        // 呼ぶ側は復号・印・sha256で3回ファイルを読んでいる。その間に変わっていないかを、何も書かないうちに調べる
        // 書き込み途中のファイルを登録すると書き終わったファイルが別のリプレイとして登録され、途中の中身の行も残ってしまう
        if (unchanged is not null && !unchanged())
            return new ReplayRegistration(0, false, false, facts.Source, null, null, null, Deferred: true);
        // 行を足した後に調べると除外したリプレイの行ができてしまう
        if (_excluded?.Invoke().Contains(sha) == true)
            return new ReplayRegistration(0, false, false, facts.Source, null, null, null, Excluded: true);
        var t = _now();

        _tx = _db.Connection.BeginTransaction();
        try
        {
            var inserted = Exec(
                $"INSERT OR IGNORE INTO {Replays.Table}"
                + $"({Replays.Sha256},{Replays.FileSize},{Replays.Mtime},"
                + $"{Replays.FirstSeenAt},{Replays.LastSeenAt},{Replays.Source})"
                + " VALUES($0,$1,$2,$3,$4,$5)",
                [sha, size, IsoText(mtime), t, t, facts.Source]) > 0;
            var replayId = ScalarLong(
                $"SELECT {Replays.ReplayId} FROM {Replays.Table} WHERE {Replays.Sha256}=$0", [sha]);

            facts = KeepKnownNames(replayId, facts);

            // 出どころは置き場所で変わるので登録済みのリプレイでも毎回決め直す
            var source = EffectiveSource(replayId, facts);
            Exec($"UPDATE {Replays.Table} SET {Replays.LastSeenAt}=$0,{Replays.Source}=$1"
                 + $" WHERE {Replays.ReplayId}=$2",
                 [t, source, replayId]);

            var pathId = ScalarNullableLong(
                $"SELECT {PathRows.ReplayPathId} FROM {PathRows.Table} WHERE {PathRows.FullPath}=$0",
                [fullPath]);
            var pathInserted = pathId is null;
            if (pathId is not null)
            {
                // 同じ場所に別のリプレイが置かれたか、なくなっていたファイルが戻った
                Exec($"UPDATE {PathRows.Table} SET {PathRows.ReplayId}=$0,{PathRows.LastSeenAt}=$1,"
                     + $"{PathRows.IsCurrent}=1 WHERE {PathRows.ReplayPathId}=$2",
                     [replayId, t, pathId.Value]);
            }
            else
            {
                Exec($"INSERT INTO {PathRows.Table}"
                     + $"({PathRows.ReplayId},{PathRows.FullPath},{PathRows.Filename},"
                     + $"{PathRows.ParentHint},{PathRows.FirstSeenAt},{PathRows.LastSeenAt},"
                     + $"{PathRows.IsCurrent})"
                     + " VALUES($0,$1,$2,$3,$4,$5,1)",
                     [replayId, fullPath, FileName(fullPath), ParentName(fullPath), t, t]);
            }

            // owner_sideには自動判定だけを入れる。利用者の指定を入れると指定を取り消したときに自動判定へ戻せない
            var side = OwnSideFor(replayId, facts);
            var effective = OverrideOf(replayId) ?? side;
            // 0（他人）とnull（判定できない）を区別する
            long? isOwn = effective is null ? null : (effective.Value != 0 ? 1L : 0L);
            Exec($"UPDATE {Replays.Table} SET {Replays.Mode}=$0,{Replays.Difficulty}=$1,"
                 + $"{Replays.PlayerName}=$2,{Replays.ReplayDate}=$3,{Replays.P1Char}=$4,"
                 + $"{Replays.P2Char}=$5,{Replays.P1Name}=$6,{Replays.P2Name}=$7,"
                 + $"{Replays.IsOwn}=$8,{Replays.OwnerSide}=$9,{Replays.DecodeStatus}=$10,"
                 + $"{Replays.DecodedJson}=$11 WHERE {Replays.ReplayId}=$12",
                 [facts.Mode, facts.Difficulty, facts.PlayerName, facts.ReplayDate,
                  facts.P1Char, facts.P2Char, facts.P1Name, facts.P2Name,
                  isOwn, side is null ? null : (long)side.Value, facts.Status, facts.DecodedJson,
                  replayId]);

            // 登録済みのリプレイでも書き直す。印を読む規則が変わったときに「リプレイの一括登録」で古い規則の値を更新できるようにするため
            WriteMark(replayId, facts.Mark);

            var link = Link(replayId, mtime);
            _tx.Commit();
            return new ReplayRegistration(replayId, inserted, pathInserted, source, side, isOwn, link);
        }
        catch (Exception)
        {
            try { _tx.Rollback(); } catch (Exception) { }
            throw;
        }
        finally
        {
            _tx.Dispose();
            _tx = null;
        }
    }

    /// <summary>なくなったファイルの置き場所を「今はない」（<c>is_current=0</c>）にする。</summary>
    /// <returns>書き換えた行数。登録されていないパスは数えない。</returns>
    /// <remarks>行は消さない。同じ場所にファイルが戻れば<see cref="Register"/>が1に戻す。</remarks>
    public int SweepMissing(IEnumerable<string> fullPaths)
    {
        ArgumentNullException.ThrowIfNull(fullPaths);
        var n = 0;
        _tx = _db.Connection.BeginTransaction();
        try
        {
            foreach (var path in fullPaths)
            {
                n += Exec($"UPDATE {PathRows.Table} SET {PathRows.IsCurrent}=0,"
                          + $"{PathRows.LastSeenAt}=$0 WHERE {PathRows.FullPath}=$1",
                          [_now(), path]);
            }
            _tx.Commit();
        }
        catch (Exception)
        {
            try { _tx.Rollback(); } catch (Exception) { }
            throw;
        }
        finally
        {
            _tx.Dispose();
            _tx = null;
        }
        return n;
    }

    /// <summary><c>is_current=1</c>の置き場所を全部返す。</summary>
    /// <remarks>ファイルが今もあるかは調べない。呼ぶ側が調べ、なくなったものを<see cref="SweepMissing"/>に渡す。</remarks>
    public IReadOnlyList<string> CurrentPaths()
    {
        var list = new List<string>();
        using var cmd = Command(
            $"SELECT {PathRows.FullPath} FROM {PathRows.Table} WHERE {PathRows.IsCurrent}=1"
            + $" ORDER BY {PathRows.ReplayPathId}", []);
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) list.Add(reader.GetString(0));
        return list;
    }

    /// <summary>登録したときのファイルの大きさと更新時刻。</summary>
    /// <param name="MtimeUtcTicks">更新時刻（UTC。<see cref="DateTime.Ticks"/>と同じ100ナノ秒単位）。</param>
    /// <param name="Unlinked">どのマッチにも紐付いていないか。</param>
    public sealed record RegisteredStamp(long ReplayId, long Size, long MtimeUtcTicks, bool Unlinked);

    /// <summary>更新時刻を同じとみなす差の上限（100ナノ秒単位。20 = 2マイクロ秒）。</summary>
    /// <remarks>DBの更新時刻はマイクロ秒までなので同じファイルでも端数の分だけずれる。</remarks>
    public const long StampToleranceTicks = 20;

    /// <summary>今の置き場所ごとに、登録したときの大きさと更新時刻を返す。一括登録で変わっていないファイルを読まずに飛ばすために使う。</summary>
    /// <remarks>
    /// 鍵は絶対パス。大文字と小文字は区別しない。
    /// 大きさと更新時刻はリプレイ（<c>replays</c>）ごとに1つで、最初に見つけた場所のものが入っている。同じリプレイの更新時刻が違うコピーは変わったとみなされ、読み直しになる。
    /// 更新時刻かパスを読めない行は入れない。そのファイルも読み直しになる。
    /// </remarks>
    public Dictionary<string, RegisteredStamp> CurrentStamps()
    {
        var map = new Dictionary<string, RegisteredStamp>(StringComparer.OrdinalIgnoreCase);
        using var cmd = Command(
            $"SELECT p.{PathRows.FullPath},r.{Replays.ReplayId},r.{Replays.FileSize},r.{Replays.Mtime},"
            + $"NOT EXISTS(SELECT 1 FROM {Links.Table} l WHERE l.{Links.ReplayId}=r.{Replays.ReplayId})"
            + $" FROM {PathRows.Table} p JOIN {Replays.Table} r ON r.{Replays.ReplayId}=p.{PathRows.ReplayId}"
            + $" WHERE p.{PathRows.IsCurrent}=1", []);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (reader.IsDBNull(3) || reader.GetValue(3) is not string text) continue;
            // 登録するときは必ず時差を付けている。付いていなければこのPCの時刻とみなす
            if (!DateTimeOffset.TryParse(text, Inv, DateTimeStyles.AssumeLocal, out var mtime)) continue;
            string full;
            try { full = Path.GetFullPath(reader.GetString(0)); }
            catch (Exception) { continue; } // 入れなければ読み直しになるだけ
            map[full] = new RegisteredStamp(reader.GetInt64(1), reader.GetInt64(2), mtime.UtcTicks,
                                            reader.GetInt64(4) != 0);
        }
        return map;
    }

    /// <summary>読まずに飛ばしたリプレイのうち、どのマッチにも紐付いていないものを更新時刻で紐付け直す。</summary>
    /// <remarks>
    /// マッチの終了時刻より先に登録されたリプレイは、次の一括登録で初めて紐付く。ファイルを読まずに飛ばすとその機会がなくなるので紐付けだけをここで行う。
    /// 1本ずつコミットするとそのたびにディスクへの書き込みを待つので全部を1つのトランザクションで書く。
    /// </remarks>
    /// <param name="targets"><see cref="RegisteredStamp.Unlinked"/>が真のリプレイだけを渡す。</param>
    /// <returns>紐付けた本数。</returns>
    public int RelinkUnlinked(IReadOnlyList<(long ReplayId, long MtimeUtcTicks)> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        if (targets.Count == 0) return 0;
        var n = 0;
        _tx = _db.Connection.BeginTransaction();
        try
        {
            var ends = SessionEnds();
            foreach (var (replayId, ticks) in targets)
            {
                var link = Link(replayId, new DateTimeOffset(ticks, TimeSpan.Zero), ends);
                if (link is { Written: true }) n++;
            }
            _tx.Commit();
        }
        catch (Exception)
        {
            try { _tx.Rollback(); } catch (Exception) { }
            throw;
        }
        finally
        {
            _tx.Dispose();
            _tx = null;
        }
        return n;
    }

    /// <summary>自分のフォルダ。これが変わると所有の判定も変わるので一括登録は変わっていないファイルも読み直す。</summary>
    public IReadOnlyList<string> OwnDirs => _ownDirs;

    /// <summary><c>db_meta</c>の値。ないか読めなければ<c>null</c>。</summary>
    public string? MetaGet(string key) => Repository.MetaGet(_db.Connection, key);

    /// <summary><c>db_meta</c>に書く。</summary>
    /// <returns>書けたかどうか。</returns>
    public bool MetaSet(string key, string value) => Repository.MetaSet(_db.Connection, key, value);


    /// <summary>HiganRToolの印を書き直す。印がなければ前に書いた行を消すだけ。</summary>
    private void WriteMark(long replayId, ReplayMarkFacts? mark)
    {
        Exec($"DELETE FROM {MarkRounds.Table} WHERE {MarkRounds.ReplayId}=$0", [replayId]);
        Exec($"DELETE FROM {Marks.Table} WHERE {Marks.ReplayId}=$0", [replayId]);
        if (mark is null) return;

        Exec($"INSERT INTO {Marks.Table}"
             + $"({Marks.ReplayId},{Marks.Status},{Marks.MarkVersion},{Marks.RawBody},{Marks.Error},"
             + $"{Marks.Peer},{Marks.SelfName},{Marks.Side},{Marks.Lat},{Marks.PingMs},{Marks.Result},{Marks.AtLocal},"
             + $"{Marks.Role},{Marks.WatchP1},{Marks.WatchP2},"
             + $"{Marks.Sync},{Marks.Build},{Marks.StartUtc},{Marks.MatchNo},"
             + $"{Marks.NetPingMedianMs},{Marks.NetPingMaxMs},{Marks.NetStalls},{Marks.NetRewinds},{Marks.NetResimTicks},"
             + $"{Marks.RoundsDropped},{Marks.ChargeP1},{Marks.ChargeP2},{Marks.MenuVer},{Marks.RoundCount})"
             + " VALUES($0,$1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17,$18,$19,$20,$21,$22,$23,$24,$25,$26,$27,$28)",
             [replayId, mark.Status, mark.MarkVersion, mark.RawBody, mark.Error,
              mark.Peer, mark.SelfName, mark.Side, mark.Lat, mark.PingMs, mark.Result, mark.AtLocal,
              mark.Role, mark.WatchP1, mark.WatchP2,
              mark.Sync, mark.Build, mark.StartUtc, mark.MatchNo,
              mark.NetPingMedianMs, mark.NetPingMaxMs, mark.NetStalls, mark.NetRewinds, mark.NetResimTicks,
              mark.RoundsDropped, mark.ChargeP1, mark.ChargeP2, mark.MenuVer, (long)mark.Rounds.Count]);

        foreach (var r in mark.Rounds)
        {
            Exec($"INSERT INTO {MarkRounds.Table}"
                 + $"({MarkRounds.ReplayId},{MarkRounds.RoundNo},{MarkRounds.Frames},{MarkRounds.Winner},"
                 + $"{MarkRounds.Life1},{MarkRounds.Life2},{MarkRounds.C231},{MarkRounds.C232},"
                 + $"{MarkRounds.Boss1},{MarkRounds.Boss2},{MarkRounds.Rev1},{MarkRounds.Rev2},"
                 + $"{MarkRounds.Score1},{MarkRounds.Score2})"
                 + " VALUES($0,$1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13)",
                 [replayId, r.RoundNo, r.Frames, r.Winner, r.Life1, r.Life2, r.C231, r.C232,
                  r.Boss1, r.Boss2, r.Rev1, r.Rev2, r.Score1, r.Score2]);
        }
    }


    /// <summary>DBに書く出どころを決める。HiganRToolのネット対戦の印があれば必ず<c>Game</c>にする。なければ登録済みの<c>Adonis</c>を<c>Game</c>に変えない。</summary>
    /// <remarks>
    /// HiganRToolの自動保存は、フォルダの名前（<c>1P vs 2P</c>）も名前の欄（保存時刻）もAdonisと同じ形なので、印を見ないと<c>Adonis</c>になる。
    /// 出どころの判定にはフォルダの名前を使うので同じリプレイでも置き場所によって結果が変わる。どれか1つの場所で<c>Adonis</c>と判定されたら<c>Adonis</c>とする。
    /// 走査はゲームのスロット（<c>th9_NN.rpy</c>）にリプレイのコピーを置く。このコピーが登録されても<c>Adonis</c>のままになる。
    /// </remarks>
    private string EffectiveSource(long replayId, ReplayFacts facts)
    {
        if (facts.Mark?.Status == ReplayMarkFacts.StatusNet) return HitWindowConst.ReplaySourceGame;
        var current = ScalarString(
            $"SELECT {Replays.Source} FROM {Replays.Table} WHERE {Replays.ReplayId}=$0", [replayId]);
        // 出どころの定数がHitWindowConstにあるのは作成ツールがそのクラスに出力しているため。被弾窓とは関係ない
        return string.Equals(current, HitWindowConst.ReplaySourceAdonis, StringComparison.Ordinal)
            ? HitWindowConst.ReplaySourceAdonis : facts.Source;
    }

    /// <summary>このファイルから1Pと2Pの名前が分からなければ、登録済みの名前と所有の自動判定を引き継ぐ。</summary>
    /// <remarks>
    /// 名前は親フォルダの名前（<c>1P vs 2P</c>）から取る。同じリプレイのコピーが別のフォルダにもあると、そのコピーからは名前が分からない。
    /// 引き継がないと、後から登録したコピーが名前を消し、自分の対戦が他人のものになる。
    /// </remarks>
    private ReplayFacts KeepKnownNames(long replayId, ReplayFacts facts)
    {
        if (!facts.Decoded || facts.P1Name is not null || facts.P2Name is not null) return facts;
        using var cmd = Command(
            $"SELECT {Replays.P1Name},{Replays.P2Name},{Replays.OwnerSide} FROM {Replays.Table}"
            + $" WHERE {Replays.ReplayId}=$0", [replayId]);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read() || (reader.IsDBNull(0) && reader.IsDBNull(1))) return facts;
        // HiganRToolの印などでこのファイルだけから自分と分かったときは、その判定を使う
        var side = facts.OwnerSideAuto is null or 0 && !reader.IsDBNull(2) ? reader.GetInt32(2) : facts.OwnerSideAuto;
        return facts with
        {
            P1Name = reader.IsDBNull(0) ? null : reader.GetString(0),
            P2Name = reader.IsDBNull(1) ? null : reader.GetString(1),
            OwnerSideAuto = side,
        };
    }

    /// <summary>利用者が指定した所有（<c>own_override</c>）。指定がなければ<c>null</c>。</summary>
    private int? OverrideOf(long replayId)
        => (int?)ScalarNullableLong(
            $"SELECT {Replays.OwnOverride} FROM {Replays.Table} WHERE {Replays.ReplayId}=$0", [replayId]);

    /// <summary><c>owner_side</c>に書く所有の自動判定。判定できなければ<c>null</c>。</summary>
    private int? OwnSideFor(long replayId, ReplayFacts facts)
    {
        var side = facts.Decoded ? facts.OwnerSideAuto : null;
        // 名前で自分と分からなくても、自分のフォルダにあれば自分のものとする
        // 側はネット対戦の印、人が操作している側の順に調べる。どちらでも決まらなければ側は不明とする
        if (side is null or 0 && _ownDirs.Count > 0 && InOwnDir(replayId))
            return facts.Mark?.PlaySide ?? ReplayStages.HumanSideOf(facts.Mode, facts.DecodedJson)
                   ?? ReplayOwnership.OwnUnknownSide;
        return side;
    }

    /// <summary>リプレイの今の置き場所のうち、どれか1つでも自分のフォルダの下にあるか。</summary>
    /// <remarks>登録中の置き場所も調べるので<c>replay_paths</c>に書いた後で呼ぶ。</remarks>
    private bool InOwnDir(long replayId)
    {
        using var cmd = Command(
            $"SELECT {PathRows.FullPath} FROM {PathRows.Table}"
            + $" WHERE {PathRows.ReplayId}=$0 AND {PathRows.IsCurrent}=1", [replayId]);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var path = reader.GetString(0);
            foreach (var dir in _ownDirs)
                if (Paths.IsUnderDir(dir, path)) return true;
        }
        return false;
    }

    /// <summary>終了時刻がリプレイの更新時刻にいちばん近いマッチへ紐付ける。候補がなければ<c>null</c>を返す。</summary>
    /// <remarks>
    /// 走査で作ったマッチに紐付いているリプレイは、相手のマッチが分かっているので推測しない。
    /// 走査で作ったマッチと、モード・難易度・キャラが違うマッチは候補にしない。
    /// 選んだマッチとの間に確度1.0以上の紐付けが既にあれば書き換えない。
    /// 差が同じマッチが2つあれば先に読んだ方を選ぶ。読む順番は指定していない。
    /// </remarks>
    /// <param name="ends">マッチの一覧。<c>null</c>ならDBから読む。</param>
    private ReplayLinkResult? Link(long replayId, DateTimeOffset mtime,
                                   IReadOnlyList<SessionEnd>? ends = null)
    {
        if (ScalarLong($"SELECT EXISTS(SELECT 1 FROM {Links.Table} WHERE {Links.ReplayId}=$0"
                       + $" AND {Links.LinkMethod}=$1)", [replayId, ScanLink.Method]) != 0)
            return null;
        var replay = ReplayPick(replayId);

        var found = false;
        long bestSession = 0;
        var bestSeconds = 0.0;
        foreach (var session in ends ?? SessionEnds())
        {
            var seconds = Math.Abs((mtime - session.Ended).TotalSeconds);
            if (seconds > LinkWindowSeconds) continue;
            if (found && seconds >= bestSeconds) continue;
            if (session.Scanned || !SamePick(replay, session.Pick)) continue;
            found = true;
            bestSeconds = seconds;
            bestSession = session.SessionId;
        }
        if (!found) return null;

        var confidence = bestSeconds <= LinkNearSeconds ? LinkConfidenceNear
                       : bestSeconds <= LinkMidSeconds ? LinkConfidenceMid
                       : LinkConfidenceFar;

        var exists = false;
        double? currentConfidence = null;
        using (var cmd = Command(
            $"SELECT {Links.LinkConfidence} FROM {Links.Table}"
            + $" WHERE {Links.SessionId}=$0 AND {Links.ReplayId}=$1",
            [bestSession, replayId]))
        using (var reader = cmd.ExecuteReader())
        {
            if (reader.Read())
            {
                exists = true;
                currentConfidence = reader.IsDBNull(0) ? null : reader.GetDouble(0);
            }
        }

        var written = false;
        if (!exists)
        {
            Exec($"INSERT INTO {Links.Table}"
                 + $"({Links.SessionId},{Links.ReplayId},{Links.LinkConfidence},{Links.LinkMethod})"
                 + " VALUES($0,$1,$2,$3)",
                 [bestSession, replayId, confidence, MtimeLinkMethod]);
            written = true;
        }
        else if (!(currentConfidence is not null && currentConfidence.Value >= ScanLink.Confidence))
        {
            Exec($"UPDATE {Links.Table} SET {Links.LinkConfidence}=$0,{Links.LinkMethod}=$1"
                 + $" WHERE {Links.SessionId}=$2 AND {Links.ReplayId}=$3",
                 [confidence, MtimeLinkMethod, bestSession, replayId]);
            written = true;
        }
        // 前に推測で別のマッチに紐付けた行は消す。残すと1本のリプレイが2つのマッチに紐付いたままになる
        Exec($"DELETE FROM {Links.Table} WHERE {Links.ReplayId}=$0 AND {Links.SessionId}<>$1"
             + $" AND {Links.LinkMethod}=$2 AND ({Links.LinkConfidence} IS NULL OR {Links.LinkConfidence}<$3)",
             [replayId, bestSession, MtimeLinkMethod, ScanLink.Confidence]);
        return new ReplayLinkResult(bestSession, confidence, bestSeconds, written);
    }

    /// <summary>対戦の条件。分からない項目は<c>null</c>。</summary>
    private readonly record struct MatchPick(long? Mode, long? Difficulty, long? P1Char, long? P2Char);

    /// <summary>紐付けの候補になるマッチ。</summary>
    /// <param name="Scanned">走査で作ったマッチか。</param>
    private readonly record struct SessionEnd(long SessionId, DateTimeOffset Ended, bool Scanned, MatchPick Pick);

    /// <summary>対戦の条件が一致するか。どちらかが<c>null</c>の項目は比べない。</summary>
    /// <remarks>2PのキャラはMatchのときだけ比べる。Story / Extraの2Pは面ごとの相手なので比べられない。</remarks>
    private static bool SamePick(MatchPick replay, MatchPick session)
    {
        static bool Same(long? a, long? b) => a is null || b is null || a == b;
        return Same(replay.Mode, session.Mode) && Same(replay.Difficulty, session.Difficulty)
               && Same(replay.P1Char, session.P1Char)
               && (replay.Mode != HitWindowConst.ModeMatch || Same(replay.P2Char, session.P2Char));
    }

    /// <summary>登録したリプレイの対戦の条件。復号できなかったリプレイでは全部<c>null</c>になり、どのマッチとも一致する。</summary>
    private MatchPick ReplayPick(long replayId)
    {
        using var cmd = Command(
            $"SELECT {Replays.Mode},{Replays.Difficulty},{Replays.P1Char},{Replays.P2Char}"
            + $" FROM {Replays.Table} WHERE {Replays.ReplayId}=$0", [replayId]);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? PickAt(reader, 0) : default;
    }

    private static MatchPick PickAt(SqliteDataReader reader, int first)
    {
        long? At(int i) => reader.IsDBNull(first + i) ? null : reader.GetInt64(first + i);
        return new MatchPick(At(0), At(1), At(2), At(3));
    }

    /// <summary>終了したマッチの一覧。終了時刻に時差が書かれていないマッチは含まない。</summary>
    private List<SessionEnd> SessionEnds()
    {
        var list = new List<SessionEnd>();
        using var cmd = Command(
            $"SELECT s.{Sessions.SessionId},s.{Sessions.EndedAt},"
            + $"EXISTS(SELECT 1 FROM {Links.Table} l WHERE l.{Links.SessionId}=s.{Sessions.SessionId}"
            + $" AND l.{Links.LinkMethod}=$0),"
            + "m.game_mode,m.difficulty,m.p1_character,m.p2_character"
            + $" FROM {Sessions.Table} s LEFT JOIN session_metadata m ON m.session_id=s.{Sessions.SessionId}"
            + $" WHERE s.{Sessions.EndedAt} IS NOT NULL", [ScanLink.Method]);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (reader.GetValue(1) is not string text) continue;
            if (!TryParseAware(text, out var ended)) continue;
            list.Add(new SessionEnd(reader.GetInt64(0), ended, reader.GetInt64(2) != 0, PickAt(reader, 3)));
        }
        return list;
    }


    /// <summary>更新時刻を<c>replays.mtime</c>に入れる文字列にする。</summary>
    /// <remarks>
    /// マイクロ秒が0なら小数点以下を書かない。
    /// マイクロ秒より下の桁は切り捨てる。DBには丸めて書いた値もあり、同じ更新時刻でも最後の桁が1違うことがある。
    /// </remarks>
    public static string IsoText(DateTimeOffset value)
    {
        var micro = value.Ticks % TimeSpan.TicksPerSecond / 10;
        return micro == 0
            ? value.ToString("yyyy-MM-ddTHH:mm:sszzz", Inv)
            : value.ToString("yyyy-MM-ddTHH:mm:ss.ffffffzzz", Inv);
    }

    /// <summary>時差の付いたISO形式の日時を読む。</summary>
    /// <returns>読めたかどうか。時差がなければ<c>false</c>。</returns>
    /// <remarks>分のない時差（<c>+09</c>）と序数週の表記は考えていない。<c>sessions.ended_at</c>には入らないため。</remarks>
    private static bool TryParseAware(string text, out DateTimeOffset value)
    {
        value = default;
        if (!HasOffset(text)) return false;
        return DateTimeOffset.TryParse(text, Inv, DateTimeStyles.RoundtripKind, out value);
    }

    /// <summary>日時の文字列に時差（<c>Z</c>か<c>+</c> / <c>-</c>）が付いているか。</summary>
    /// <remarks>日付の区切りの<c>-</c>を時差と間違えないように時刻の部分だけを調べる。</remarks>
    private static bool HasOffset(string text)
    {
        if (text.EndsWith('Z') || text.EndsWith('z')) return true;
        var sep = text.IndexOfAny(['T', 't', ' ']);
        if (sep < 0) return false;
        return text.AsSpan(sep + 1).LastIndexOfAny('+', '-') >= 0;
    }

    private static string FileName(string fullPath) => Path.GetFileName(fullPath);

    /// <summary>親フォルダの名前（<c>replay_paths.parent_hint</c>に入れる）。ドライブや共有フォルダの直下なら空文字。</summary>
    /// <remarks><c>TH09.Replay.ReplayOwner.ParentName</c>は直下のときに<c>C:\</c>などを返すので同じ名前でも結果が違う。</remarks>
    private static string ParentName(string fullPath)
    {
        var dir = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(dir)) return "";
        var info = new DirectoryInfo(dir);
        return info.Parent is null ? "" : info.Name;
    }


    private SqliteCommand Command(string sql, IReadOnlyList<object?> values)
    {
        var cmd = _db.Connection.CreateCommand();
        cmd.Transaction = _tx;
        cmd.CommandText = sql;
        for (var i = 0; i < values.Count; i++)
            cmd.Parameters.AddWithValue("$" + i.ToString(Inv), values[i] ?? DBNull.Value);
        return cmd;
    }

    private int Exec(string sql, IReadOnlyList<object?> values)
    {
        using var cmd = Command(sql, values);
        return cmd.ExecuteNonQuery();
    }

    private long ScalarLong(string sql, IReadOnlyList<object?> values)
    {
        using var cmd = Command(sql, values);
        return Convert.ToInt64(cmd.ExecuteScalar(), Inv);
    }

    private long? ScalarNullableLong(string sql, IReadOnlyList<object?> values)
    {
        using var cmd = Command(sql, values);
        var raw = cmd.ExecuteScalar();
        return raw is null || raw is DBNull ? null : Convert.ToInt64(raw, Inv);
    }

    private string? ScalarString(string sql, IReadOnlyList<object?> values)
    {
        using var cmd = Command(sql, values);
        var raw = cmd.ExecuteScalar();
        return raw is null || raw is DBNull ? null : Convert.ToString(raw, Inv);
    }
}
