using Microsoft.Data.Sqlite;
using TH09.Layer0.Generated;

namespace TH09.Layer0;

/// <summary>書き込み先のDBの開き方。それぞれの条件の理由は<see cref="Layer0Writer"/>を参照。</summary>
public enum Layer0OpenMode
{
    /// <summary>新しいDBを作る。ファイルが既にあれば例外を出す。</summary>
    Create,

    /// <summary>既にあるDBへ書き足す。印の表（<see cref="Layer0Writer.StampTable"/>）がなければ例外を出す。</summary>
    Append,
}

/// <summary>Layer 0のDBへセグメントと被弾窓を書き足す。</summary>
/// <remarks>
/// セグメントは続いたtickをまとめた<c>session_ticks</c>の1行。被弾窓は被弾の前後の座標などを記録した<c>session_hit_windows</c>の1行。
/// 記録済みのLayer 0を誤って書き換えないように開くときに条件を調べる。
/// 1. 新規作成ではファイルがないこと
/// 2. 追記では印の表があること。書き込める接続を開く前に読み取り専用の接続で調べる
/// 行を書くSQLは<c>INSERT</c>だけ。<c>INSERT OR REPLACE</c>も使わない。気づかないうちに記録を置き換えるより例外で止まる方がよいため。
/// 同じマッチを録り直すときは新しいDBを作る。行を消す処理は<see cref="Layer0Delete"/>にある。
/// DBの読み書きは呼び出し元のスレッドで行う。途中のセグメントと<see cref="QueueHitWindow"/>の符号化は別のスレッドで進む。
/// </remarks>
public sealed class Layer0Writer : IDisposable
{
    /// <summary>印の表の名前。この表があるファイルにだけ追記できる。DBを開いたときと閉じたときにも1行ずつ足す。</summary>
    /// <remarks>記録済みのLayer 0がこの名前の表を持っているので名前を変えない。</remarks>
    public const string StampTable = Layer0Stamp.Table;

    /// <summary><c>session_ticks.source_kind</c>に書く値。常に<c>tick</c>。</summary>
    /// <remarks>
    /// ゲームの中のフックからtickを受け取れなくなっても外からメモリを一定間隔で読む方式（<c>polling</c>）には切り替えない。その記録では集計をやり直すときの元のデータにならないため。
    /// 受け取れなくなったマッチは呼び出し元が失敗として記録する。
    /// </remarks>
    public static string SourceKind => Layer0Schema.SourceKindTick;

    /// <summary>Layer 0の列1本。呼び出し元が<c>TickBusLayout.RecordFields</c>から作る。このプロジェクトは<c>TH09.TickBus</c>を参照しないため。</summary>
    /// <param name="Name">列名。</param>
    /// <param name="WordIndex">1tickのレコードをu32の並びとして見たときの位置（0から）。</param>
    public sealed record FieldSlot(string Name, int WordIndex);

    /// <summary><see cref="Layer0Writer"/>の設定。</summary>
    /// <param name="DbPath">書き込み先のDB。</param>
    /// <param name="Mode">開き方。</param>
    /// <param name="RecordVersion"><c>session_ticks.record_version</c>に書くtickのレコードのバージョン。</param>
    /// <param name="Fields">書き込む列。この順に並ぶ。</param>
    /// <param name="MaxSegmentTicks">1セグメントに入れるtick数の上限。</param>
    /// <param name="PendingTickLimit"><see cref="BeginSession"/>の前にためておくtick数の上限。超えると古いtickから捨てる。0なら捨てない。</param>
    /// <param name="Verify">書いた直後に読み戻して検証するか。</param>
    /// <param name="ZeroFields">値を0にして書く列の名前。列は残すので列名の一覧と<c>record_version</c>は変わらない。<c>null</c>ならすべて元の値を書く。<paramref name="Fields"/>にない名前があれば開くときに例外を出す。</param>
    public sealed record Options(
        string DbPath,
        Layer0OpenMode Mode,
        int RecordVersion,
        IReadOnlyList<FieldSlot> Fields,
        int MaxSegmentTicks,
        int PendingTickLimit = Layer0Schema.PendingTickLimit,
        bool Verify = Layer0Schema.VerifyDefault,
        IReadOnlySet<string>? ZeroFields = null);

    /// <summary>これまでに書いた量と失った量。被弾窓は含まない。</summary>
    /// <param name="Segments">書いたセグメントの数。</param>
    /// <param name="Ticks">書いたtickの数。</param>
    /// <param name="Bytes">圧縮した後のバイト数。0なら何も記録できていない。</param>
    /// <param name="Lost">リングで取りこぼしたtickと書けずに捨てたtickの合計。</param>
    /// <param name="Torn">リングから読む途中で壊れていたtickの数。</param>
    /// <param name="VerifyChecked">読み戻したセグメントの数。0なら<paramref name="VerifyFailures"/>が0でも検証できていない。</param>
    /// <param name="VerifyFailures">読み戻せなかったセグメントの数。</param>
    public sealed record Stats(long Segments, long Ticks, long Bytes,
                               long Lost, long Torn, long VerifyChecked, long VerifyFailures);

    private readonly Options _o;
    private readonly TextWriter _log;
    private readonly SqliteConnection _conn;
    private readonly List<uint>[] _cols;
    private readonly ColumnList _list;
    // 列ごとに0にして書くか。毎tick 1,000を超える列を処理するので名前で調べずに済むようにしておく
    private readonly bool[] _zero;

    private long? _sessionId;
    private long _segmentNo;
    private int _tickCount;
    // _lostと_tornは今のセグメントの分。_lostBaseと_tornBaseは書き終えたセグメントまでの累計
    private long _lostBase, _tornBase, _lost, _torn;
    // 書けずに捨てたtickの数。_droppedは次に書けたセグメントのlost_recordsに足して0に戻す。_droppedTotalは累計
    private long _dropped, _droppedTotal;
    // 書き込みに失敗したら_tickCountがこの値になるまで書き直さない
    private int _retryAt;
    // 別のスレッドで符号化しているセグメント。1つだけ持ち、終わったら次のAddかFlushで書く
    private PendingSegment? _encoding;
    private long _segments, _ticks, _bytes, _verifyChecked, _verifyFailures;
    private bool _disposed;

    // ------------------------------------------------------------------ 開く

    private Layer0Writer(Options o, ColumnList list, TextWriter log, SqliteConnection conn)
    {
        _o = o;
        _list = list;
        _log = log;
        _conn = conn;
        _cols = new List<uint>[o.Fields.Count];
        for (int i = 0; i < _cols.Length; i++) _cols[i] = [];
        _zero = [.. o.Fields.Select(f => o.ZeroFields?.Contains(f.Name) ?? false)];
    }

    /// <summary>書き込み先のDBを開く。条件に合わなければ例外を出す。</summary>
    /// <exception cref="InvalidOperationException">ファイルの有無か印が開き方の条件に合わない。または設定が正しくない。</exception>
    /// <exception cref="Layer0OldFormatException">追記先が前の形式。</exception>
    public static Layer0Writer Open(Options o, TextWriter? log = null)
    {
        log ??= TextWriter.Null;
        Validate(o);
        // ファイルを作る前に組み立てる。使えない文字が列名にあれば何も作らずに例外になる
        var list = new ColumnList([.. o.Fields.Select(f => f.Name)]);

        bool exists = File.Exists(o.DbPath);
        if (o.Mode == Layer0OpenMode.Create && exists)
            throw new InvalidOperationException(
                "行き先が既にあります: " + o.DbPath
                + "。このツールは既にあるファイルへ新規に作成しません"
                + "（書き足すなら追記の指定で開いてください）。");
        if (o.Mode == Layer0OpenMode.Append && !exists)
            throw new InvalidOperationException("書き足す先がありません: " + o.DbPath);

        if (o.Mode == Layer0OpenMode.Append)
        {
            // 書き込める接続を開く前に調べる
            using var probe = ReadOnlyDb.Open(o.DbPath);
            // 前の形式は印があっても書き足せないので印より先に調べる
            Layer0Format.RequireCurrent(probe);
            if (!Layer0Stamp.HasTable(probe, StampTable))
                throw new InvalidOperationException(
                    $"行き先に印（{StampTable}）がありません: " + o.DbPath
                    + "。これは、このツールが作成したファイルではありません。");
        }

        // 配布版には最初はdata\layer0フォルダがない。フォルダがないとSQLiteはファイルを作れず「unable to open database file」になる。
        // 追記では作らない。追記先がないのはパスの間違いなので上で例外にしている
        if (o.Mode == Layer0OpenMode.Create
            && Path.GetDirectoryName(Path.GetFullPath(o.DbPath)) is { Length: > 0 } parent)
        {
            Directory.CreateDirectory(parent);
        }

        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = o.DbPath,
            // 追記ではファイルを作らない。パスを間違えたときに空のDBができるのを防ぐ
            Mode = o.Mode == Layer0OpenMode.Create
                ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            // プールに残ると閉じた後もファイルが開いたままになる。走査が終わったLayer 0を同じプロセスの中で改名して入れ替えられず、-walと-shmも残る
            Pooling = false,
            // PRAGMA busy_timeoutだけではMicrosoft.Data.Sqliteが既定の30秒まで待ち続ける
            DefaultTimeout = Layer0Schema.BusyTimeoutMs / 1000,
        };
        var conn = new SqliteConnection(csb.ToString());
        try
        {
            conn.Open();
            ApplyPragmas(conn);
            if (o.Mode == Layer0OpenMode.Create)
            {
                // まとめて確定する。途中で失敗して印のないファイルが残るとそのパスへは追記も新規作成もできなくなる
                Exec(conn, "BEGIN IMMEDIATE;");
                foreach (var sql in Layer0Schema.Statements) Exec(conn, sql);
                Layer0Stamp.Create(conn);
                Stamp(conn, Layer0Stamp.StateCreated);
                Exec(conn, "COMMIT;");
            }
            else
            {
                Stamp(conn, Layer0Stamp.StateOpened);
            }
        }
        catch
        {
            // 接続を閉じてから例外を渡す。開いたままだとWindowsでは呼び出し元がファイルを消せない
            conn.Dispose();
            if (o.Mode == Layer0OpenMode.Create) DeleteCreated(o.DbPath);
            throw;
        }
        return new Layer0Writer(o, list, log, conn);
    }

    /// <summary>新規作成に失敗したDBをSQLiteの付属ファイルごと消す。</summary>
    /// <remarks>新規作成はファイルがないことを調べてから始めるので消えるのは今作ったファイルだけ。</remarks>
    private static void DeleteCreated(string dbPath)
    {
        foreach (var suffix in (string[])["", "-wal", "-shm", "-journal"])
        {
            // 消せなくても作成に失敗した元の例外を渡す
            try { File.Delete(dbPath + suffix); }
            catch (Exception exc) when (exc is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>設定が正しくなければ例外を出す。自動で直すと呼び出し元が間違いに気づけないため直さない。</summary>
    private static void Validate(Options o)
    {
        if (!string.Equals(ColumnCodec.Encoding, Layer0Schema.Encoding, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"形式名が食い違っています（符号化{ColumnCodec.Encoding} / 表の定義{Layer0Schema.Encoding}）。");
        if (o.Fields.Count == 0)
            throw new InvalidOperationException("列が0本です。これは「空の記録」ではなく「渡し忘れ」です。");
        if (o.MaxSegmentTicks < 1)
            throw new InvalidOperationException("1セグメントの上限tick数は1以上にしてください。");
        if (o.PendingTickLimit < 0)
            throw new InvalidOperationException("抱えておくtick数は0以上にしてください。");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in o.Fields)
        {
            if (string.IsNullOrEmpty(f.Name))
                throw new InvalidOperationException("名前の無い列があります。");
            if (f.WordIndex < 0)
                throw new InvalidOperationException($"列{f.Name}の語の位置が負です。");
            if (!seen.Add(f.Name))
                throw new InvalidOperationException(
                    $"列{f.Name}が2本あります。列は名前で引くので、重なると片方が黙って消えます。");
        }
        // 綴りの間違いを見逃すと0にしたつもりの列が元の値のまま書かれて容量が減らない
        if (o.ZeroFields is { } zero)
        {
            foreach (var name in zero)
            {
                if (!seen.Contains(name))
                    throw new InvalidOperationException(
                        $"0にする列{name}が列の並びにありません（綴りの間違いか、レイアウトの世代違いです）。");
            }
        }
    }

    // ------------------------------------------------------------------ マッチ

    /// <summary>マッチの番号を決める。以後のtickはこのマッチのセグメントになる。</summary>
    /// <remarks>
    /// マッチの開始は数tick遅れて検出される。それまでに受け取ってためてあるtickも最初のセグメントに入れる。
    /// 同じ番号のセグメントが既にあれば続きの番号から書く。
    /// </remarks>
    public void BeginSession(long sessionId)
    {
        if (_sessionId is not null && sessionId != _sessionId)
        {
            Flush();
            _segmentNo = 0;
        }
        _sessionId = sessionId;
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT MAX(segment_no) FROM session_ticks WHERE session_id=$s";
        cmd.Parameters.AddWithValue("$s", sessionId);
        var v = cmd.ExecuteScalar();
        if (v is not null && v is not DBNull) _segmentNo = Convert.ToInt64(v) + 1;
    }

    /// <summary>最後のセグメントを書いてマッチを閉じる。</summary>
    /// <remarks>書けなければ残りのtickを捨てて欠落に数え、例外を出す。次のマッチに混ざるのを防ぐため。</remarks>
    public void EndSession()
    {
        try
        {
            Flush();
        }
        catch (Exception)
        {
            _droppedTotal += _tickCount;
            DropOldest(_tickCount);
            throw;
        }
        finally
        {
            _sessionId = null;
            _segmentNo = 0;
            _dropped = 0;
            _retryAt = 0;
        }
    }

    /// <summary>ためてあるtickのうち前の再生や対戦の分を捨てる。マッチを始める前に呼ぶ。</summary>
    /// <remarks>
    /// <paramref name="seq"/>のtickから前へさかのぼり、次のどちらかに最初に当てはまったtickより前を捨てる。
    /// 1. <c>round_frames</c>が1つ前のtickより減っている
    /// 2. 1つ前のtickが<paramref name="rejected"/>。0フレーム目で終わったデモの後は<c>round_frames</c>が減らないので1では見つからない
    /// <see cref="BeginSession"/>の後に呼んだときは何もしない。
    /// </remarks>
    /// <param name="seq">マッチを始めると決めたtickの通し番号。</param>
    /// <param name="rejected">記録しないと決めた再生の最後のtickの通し番号。</param>
    /// <returns>残った先頭のtickの通し番号。捨てなければ<c>null</c>。</returns>
    public uint? DropBeforeRewind(uint seq, uint? rejected = null)
    {
        if (_sessionId is not null) return null;
        var seqs = Column("seq_begin");
        var frames = Column("round_frames");
        for (var i = seqs.LastIndexOf(seq); i > 0; i--)
        {
            if (frames[i] >= frames[i - 1] && seqs[i - 1] != rejected) continue;
            DropOldest(i);
            return seqs[0];
        }
        return null;
    }

    private List<uint> Column(string name)
    {
        for (var i = 0; i < _list.Names.Count; i++)
            if (_list.Names[i] == name) return _cols[i];
        throw new InvalidOperationException("列がありません: " + name);
    }

    // ------------------------------------------------------------------ 取り込み

    /// <summary>tickを取り込む。上限までたまったらセグメントを書く。</summary>
    /// <remarks>レコードが短ければ例外を出す。足りない値を0で埋めると本物の0と区別できなくなるため。</remarks>
    /// <param name="records">tickごとのレコード。1つのレコードはu32の並び（<c>TickRecord.Words</c>）。</param>
    /// <param name="lostRecords">リングが取りこぼしたtickの累計。<c>null</c>なら前に渡された値のまま。</param>
    /// <param name="tornRecords">リングから読む途中で壊れていたtickの累計。<c>null</c>なら前に渡された値のまま。</param>
    public void Add(IReadOnlyList<uint[]> records, long? lostRecords = null, long? tornRecords = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (lostRecords is not null) _lost = lostRecords.Value - _lostBase;
        if (tornRecords is not null) _torn = tornRecords.Value - _tornBase;
        if (_encoding is { Work.IsCompleted: true }) WriteEncodedOrRetryLater();

        foreach (var words in records)
        {
            for (int i = 0; i < _cols.Length; i++)
            {
                int at = _o.Fields[i].WordIndex;
                if (at >= words.Length)
                    throw new InvalidDataException(
                        $"レコードが短すぎます（{words.Length}語）。"
                        + $"列{_o.Fields[i].Name}は{at}語目を見ます。");
                // wordsは書き換えない。同じ配列をLayer 1や被弾窓の処理も使う
                _cols[i].Add(_zero[i] ? 0u : words[at]);
            }
            _tickCount++;

            if (_sessionId is null)
            {
                // 先頭を1件消すと残り全部を前へずらすことになる。毎tickは消さず、上限を25%超えてからまとめて消す
                if (_o.PendingTickLimit > 0 && _tickCount > _o.PendingTickLimit * 5 / 4)
                    DropOldest(_tickCount - _o.PendingTickLimit);
            }
            else if (_tickCount >= _o.MaxSegmentTicks && _tickCount >= _retryAt)
            {
                // 前のセグメントを書けずに戻したら、そのtickも合わせて後でやり直す
                if (WriteEncodedOrRetryLater()) StartEncoding();
            }
        }
    }

    private sealed record PendingSegment(uint[][] Columns, int TickCount, long Lost, long Torn, long Dropped, Task<Encoded> Work);

    /// <summary>ためてあるtickをセグメントとして区切り、別のスレッドで符号化を始める。</summary>
    /// <remarks>符号化には0.2秒ほどかかる。終わるのを待つとその間に主リングと座標リングが進み、走査では倍速が止まる。</remarks>
    private void StartEncoding()
    {
        var columns = new uint[_cols.Length][];
        for (int i = 0; i < _cols.Length; i++) columns[i] = [.. _cols[i]];
        int ticks = _tickCount;
        _encoding = new(columns, ticks, _lost, _torn, _dropped,
                        Task.Run(() => new Encoded(ColumnCodec.EncodeChecked(_list, columns, ticks, out bool plain), ticks, plain)));
        ClearPending();
    }

    /// <summary>符号化しているセグメントを書く。終わっていなければ待つ。</summary>
    /// <remarks>失敗したらtickをためてある分の先頭へ戻してから例外を出す。</remarks>
    private void WriteEncoded()
    {
        if (_encoding is not { } seg) return;
        _encoding = null;
        try
        {
            var done = seg.Work.GetAwaiter().GetResult();
            if (done.Plain) NotePlain($"session={_sessionId} seg={_segmentNo}");
            WriteSegment(done.Blob, seg.TickCount, seg.Lost + seg.Dropped, seg.Torn);
        }
        catch (Exception)
        {
            for (int i = 0; i < _cols.Length; i++) _cols[i].InsertRange(0, seg.Columns[i]);
            _tickCount += seg.TickCount;
            _lostBase -= seg.Lost;
            _tornBase -= seg.Torn;
            _lost += seg.Lost;
            _torn += seg.Torn;
            _dropped += seg.Dropped;
            throw;
        }
    }

    // 途中のセグメントを書けなくても例外を出さない。例外を出すと受け取ったtickの残りが失われ、次のtickのたびに書き直すことになる
    private bool WriteEncodedOrRetryLater()
    {
        var step = Math.Max(1, _o.MaxSegmentTicks / 20);
        try
        {
            WriteEncoded();
            return true;
        }
        catch (Exception exc) // DBの失敗のほかに圧縮中のメモリ不足などもある
        {
            _log.WriteLine($"[layer0] セグメントを書けません（session={_sessionId}）: {exc.Message}。"
                           + $"{step}tick後にやり直します");
            // メモリを使い続けないように2セグメント分たまったら古い方を捨てて欠落に数える
            if (_tickCount >= (long)_o.MaxSegmentTicks * 2)
            {
                var drop = _tickCount - _o.MaxSegmentTicks;
                _dropped += drop;
                _droppedTotal += drop;
                DropOldest(drop);
            }
            _retryAt = _tickCount + step;
            return false;
        }
    }

    private void DropOldest(int count)
    {
        foreach (var col in _cols) col.RemoveRange(0, count);
        _tickCount -= count;
    }

    // ------------------------------------------------------------------ 区切り

    /// <summary>今までのtickでセグメントを区切る。tickの連続が途切れたときに呼ぶ。</summary>
    /// <param name="reason">ログに出す理由。</param>
    public void BreakSegment(string reason = "")
    {
        if (_tickCount > 0)
            _log.WriteLine("[layer0] セグメントを区切ります（"
                           + (string.IsNullOrEmpty(reason) ? "指定なし" : reason) + "）");
        Flush();
    }

    /// <summary>ためてあるtickを1セグメントとして書く。</summary>
    /// <returns>書いたかどうか。tickがないかマッチが始まっていなければ書かない。</returns>
    public bool Flush()
    {
        if (_sessionId is null) return false;
        bool wrote = _encoding is not null;
        WriteEncoded();
        if (_tickCount == 0) return wrote;
        StartEncoding();
        WriteEncoded();
        return true;
    }

    // ためてあるtickを空にする。欠けの数は次のセグメントから数え直す
    private void ClearPending()
    {
        foreach (var col in _cols) col.Clear();
        _tickCount = 0;
        _retryAt = 0;
        _lostBase += _lost;
        _tornBase += _torn;
        _lost = 0;
        _torn = 0;
        _dropped = 0;
    }

    private void NotePlain(string what) =>
        _log.WriteLine($"[layer0] 予測を使った値が元に戻らなかったので、予測を使わずに書きました（{what}）。容量が増えるだけで、記録は正しく残ります");

    private void WriteSegment(byte[] blob, int tickCount, long lost, long torn)
    {
        // 列名の一覧とそれを参照する行をまとめて確定する。片方だけが残るのを防ぐ
        using (var tx = _conn.BeginTransaction())
        {
            InsertColumnList(tx, _list);
            using var cmd = _conn.CreateCommand();
            cmd.Transaction = tx;
            // INSERT OR REPLACEにしない。同じ番号の行があれば例外で止める
            cmd.CommandText =
                "INSERT INTO session_ticks(session_id,segment_no,record_version,source_kind,"
                + "lost_records,torn_records,tick_count,columns_id,encoding,blob)"
                + " VALUES($s,$g,$v,$k,$l,$t,$n,$c,$e,$b)";
            cmd.Parameters.AddWithValue("$s", _sessionId!.Value);
            cmd.Parameters.AddWithValue("$g", _segmentNo);
            cmd.Parameters.AddWithValue("$v", _o.RecordVersion);
            cmd.Parameters.AddWithValue("$k", SourceKind);
            cmd.Parameters.AddWithValue("$l", lost);
            cmd.Parameters.AddWithValue("$t", torn);
            cmd.Parameters.AddWithValue("$n", tickCount);
            cmd.Parameters.AddWithValue("$c", _list.Id);
            cmd.Parameters.AddWithValue("$e", ColumnCodec.Encoding);
            cmd.Parameters.AddWithValue("$b", blob);
            cmd.ExecuteNonQuery();
            tx.Commit();
        }

        // 書けたつもりで空の行になっていないかを読み戻して検証する。失敗しても行は消さない。後から直して読める可能性がある
        if (_o.Verify)
        {
            _verifyChecked++;
            var err = VerifyRow(_conn, "セグメント", SegmentSql, _sessionId.Value, _segmentNo, tickCount, blob);
            if (err is not null)
            {
                _verifyFailures++;
                _log.WriteLine($"[layer0] 書いたセグメントを読み戻せません"
                               + $"（session={_sessionId} seg={_segmentNo}）: {err}。"
                               + "この回は保険が成立していません");
            }
        }

        _segmentNo++;
        _segments++;
        _ticks += tickCount;
        _bytes += blob.Length;
    }

    // 番号は一覧の中身から決まるので同じ番号の行があれば足さなくてよい。
    // 有無の判定と追加は1つのSQL文で行う。分けると別の接続が同時に足したときに重複する
    private void InsertColumnList(SqliteTransaction tx, ColumnList list)
    {
        using var cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO column_lists(id,names) SELECT $i,$n"
                          + " WHERE NOT EXISTS(SELECT 1 FROM column_lists WHERE id=$i)";
        cmd.Parameters.AddWithValue("$i", list.Id);
        cmd.Parameters.AddWithValue("$n", list.Text);
        cmd.ExecuteNonQuery();
    }

    public Stats GetStats() =>
        new(_segments, _ticks, _bytes, _lostBase + _lost + _droppedTotal, _tornBase + _torn,
            _verifyChecked, _verifyFailures);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            WritePendingWindows(wait: true);
            Flush();
        }
        finally
        {
            try { Stamp(_conn, Layer0Stamp.StateClosed); }
            catch (SqliteException) { /* 閉じた記録は書けなくてもよい */ }
            _conn.Dispose();
        }
    }

    // ------------------------------------------------------------------ 読み戻し

    /// <summary>書いたセグメントを読み戻して検証する。</summary>
    /// <returns>問題があればその理由。なければ<c>null</c>。</returns>
    public static string? VerifySegment(SqliteConnection conn, long sessionId, long segmentNo, long tickCount) =>
        VerifyRow(conn, "セグメント", SegmentSql, sessionId, segmentNo, tickCount);

    private const string RowSql = "SELECT tick_count,columns_id,encoding,blob,EXISTS(SELECT 1 FROM column_lists WHERE id=t.columns_id) FROM ";
    private const string SegmentSql = RowSql + "session_ticks t WHERE session_id=$s AND segment_no=$n";
    private const string WindowSql = RowSql + "session_hit_windows t WHERE session_id=$s AND window_no=$n";

    private static readonly HashSet<string> NoColumns = [];

    // 書いた行を読み戻し、問題があれば理由、なければnullを返す。例外は出さない。検証の失敗で記録を止めないため。
    // writtenを渡すとDBに同じバイト列が入ったかだけを調べる。書いた直後は値の照合がEncodeCheckedで済んでいる。
    // 渡さなければ復号する。列を1本も要求しなくても全部の列のチェックサムを照合する。
    // 列名の一覧はプロセスの中にも残っているのでこのDBに行があるかはSQLで調べる
    private static string? VerifyRow(SqliteConnection conn, string what, string sql,
                                     long sessionId, long no, long tickCount, byte[]? written = null)
    {
        try
        {
            long gotTicks, columnsId;
            string encoding;
            byte[] blob;
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = sql;
                cmd.Parameters.AddWithValue("$s", sessionId);
                cmd.Parameters.AddWithValue("$n", no);
                using var r = cmd.ExecuteReader();
                if (!r.Read()) return $"書いたはずの{what}が読み出せません";
                gotTicks = r.GetInt64(0);
                columnsId = r.GetInt64(1);
                encoding = r.GetString(2);
                blob = (byte[])r.GetValue(3);
                if (r.GetInt64(4) == 0) return $"列の名前の一覧{columnsId}がLayer 0にありません";
            }
            if (gotTicks != tickCount)
                return $"tick_countが{gotTicks}（書いたのは{tickCount}）";

            if (written is not null) return encoding == ColumnCodec.Encoding && blob.AsSpan().SequenceEqual(written) ? null : "入っているblobが書いたものと違います";

            var cols = ColumnCodec.Decode(blob, encoding, ColumnList.Read(conn, columnsId), NoColumns);
            if (cols.TickCount != tickCount)
                return $"blobのtick数が{cols.TickCount}（書いたのは{tickCount}）";
        }
        catch (Exception exc) // 壊れ方によって例外の種類が違う
        {
            return $"{exc.GetType().Name}: {exc.Message}";
        }
        return null;
    }

    /// <summary>DBの全セグメントを読み戻して検証する。読み取り専用で開くので本物のLayer 0を渡しても書き込まない。</summary>
    /// <returns>Checked = 読み戻した数。0なら何も検証できていない。Failed = そのうち読めなかった数。Declared = tick数が0なので飛ばした数。</returns>
    /// <exception cref="Layer0OldFormatException">前の形式の記録。</exception>
    public static (long Checked, long Failed, long Declared) Recheck(string path, TextWriter log)
    {
        using var conn = ReadOnlyDb.Open(path);
        Layer0Format.RequireCurrent(conn);
        var rows = new List<(long Session, long Segment, long Ticks)>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT session_id,segment_no,tick_count FROM session_ticks"
                              + " ORDER BY session_id, segment_no";
            using var r = cmd.ExecuteReader();
            while (r.Read()) rows.Add((r.GetInt64(0), r.GetInt64(1), r.GetInt64(2)));
        }

        long checkedCount = 0, failed = 0, declared = 0;
        foreach (var (session, segment, ticks) in rows)
        {
            if (ticks == 0) { declared++; continue; }
            checkedCount++;
            var err = VerifySegment(conn, session, segment, ticks);
            if (err is not null)
            {
                failed++;
                log.WriteLine($"  読み戻せませんsession={session} seg={segment}: {err}");
            }
        }
        return (checkedCount, failed, declared);
    }

    // ------------------------------------------------------------------ 被弾窓

    /// <summary>被弾窓1本を書いた結果。</summary>
    /// <param name="SessionId">マッチの番号。</param>
    /// <param name="WindowNo">マッチの中での被弾窓の番号。</param>
    /// <param name="FirstSeq">先頭のtickの通し番号。</param>
    /// <param name="TickCount">tick数。</param>
    /// <param name="CompressedBytes">圧縮した後のバイト数。</param>
    /// <param name="LostTicks">この被弾窓の中で欠けたtickの数。</param>
    /// <param name="Verified">読み戻して検証したか。</param>
    /// <param name="VerifyError">検証で見つかった問題。<c>null</c>は問題がなかったか、<paramref name="Verified"/>が<c>false</c>で検証していないとき。問題があっても行は残す。</param>
    public sealed record HitWindowInfo(long SessionId, long WindowNo, long FirstSeq, int TickCount,
                                       int CompressedBytes, long LostTicks,
                                       bool Verified, string? VerifyError);

    /// <summary>そのマッチで次に使う<c>window_no</c>。</summary>
    /// <remarks>記録を途中から続けても番号が重ならないようにDBにある最大の番号の次を返す。符号化を待っている被弾窓も数えるため先に全部書く。</remarks>
    public long NextHitWindowNo(long sessionId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        WritePendingWindows(wait: true);
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT MAX(window_no) FROM session_hit_windows WHERE session_id=$s";
        cmd.Parameters.AddWithValue("$s", sessionId);
        var v = cmd.ExecuteScalar();
        return v is null || v is DBNull ? 0 : Convert.ToInt64(v) + 1;
    }

    // 符号化を待つ被弾窓の上限。1本で数十MBのメモリを使う
    private const int MaxPendingWindows = 8;

    private readonly record struct Encoded(byte[] Blob, int TickCount, bool Plain);

    private readonly Queue<(Task<Encoded> Work, Func<Encoded, HitWindowInfo> Write, Action<HitWindowInfo?, Exception?> Done)> _windows = [];

    private static Encoded EncodeWindow(ColumnList list, IReadOnlyDictionary<string, uint[]> columns)
    {
        var values = new uint[list.Names.Count][];
        for (int i = 0; i < values.Length; i++) values[i] = columns[list.Names[i]];
        int tickCount = values[0].Length;
        return new(ColumnCodec.EncodeChecked(list, values, tickCount, out bool plain), tickCount, plain);
    }

    /// <summary>被弾窓1本の列作りと符号化を別のスレッドで始める。DBに書くのは<see cref="WritePendingWindows"/>。</summary>
    /// <remarks>
    /// 符号化には1本0.2秒ほどかかる。終わるのを待つとその間に座標リングが進み、次の被弾窓のtickが読む前に上書きされやすくなる。
    /// 符号化を待つ被弾窓が<see cref="MaxPendingWindows"/>本あるときはいちばん古い1本を書き終えるまで待つ。
    /// ほかの引数の意味は<see cref="WriteHitWindow"/>と同じ。
    /// </remarks>
    /// <param name="columns">列名ごとの値を作る関数。別のスレッドで1回だけ呼ぶ。</param>
    /// <param name="done">書き終えたか失敗したら1回だけ呼ぶ。DBに書くスレッドで呼ばれる。失敗なら結果が<c>null</c>で例外が入る。</param>
    public void QueueHitWindow(long sessionId, long windowNo, long firstSeq,
                               Func<IReadOnlyDictionary<string, uint[]>> columns,
                               ColumnList list, string hitsJson,
                               long? firstFrame, long lostTicks,
                               int slotCount, string quant, Action<HitWindowInfo?, Exception?> done)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        while (_windows.Count >= MaxPendingWindows) WriteOldestWindow();
        _windows.Enqueue((Task.Run(() => EncodeWindow(list, columns())),
                          e => InsertHitWindow(e, sessionId, windowNo, firstSeq, list, hitsJson, firstFrame, lostTicks, slotCount, quant), done));
    }

    /// <summary>符号化が終わった被弾窓を<see cref="QueueHitWindow"/>に渡された順にDBへ書く。</summary>
    /// <param name="wait">符号化が終わるのを待って全部書くかどうか。<c>false</c>なら終わっている分だけを書く。</param>
    public void WritePendingWindows(bool wait)
    {
        while (_windows.Count > 0 && (wait || _windows.Peek().Work.IsCompleted)) WriteOldestWindow();
    }

    private void WriteOldestWindow()
    {
        var (work, write, done) = _windows.Dequeue();
        HitWindowInfo info;
        try { info = write(work.GetAwaiter().GetResult()); }
        catch (Exception exc) { done(null, exc); return; }
        // tryの外で呼ぶ。doneの中で出た例外を書き込みの失敗とみなして2回呼ばないようにする
        done(info, null);
    }

    /// <summary>被弾窓1本を符号化してDBに書く。終わるまで戻らない。</summary>
    /// <remarks>同じマッチに同じ番号の被弾窓があれば例外になる。</remarks>
    /// <param name="sessionId">マッチの番号。<see cref="BeginSession"/>に渡した番号とは関係なく、この番号で書く。</param>
    /// <param name="windowNo">マッチの中での被弾窓の番号。</param>
    /// <param name="firstSeq">先頭のtickの通し番号。</param>
    /// <param name="columns">列名ごとの値。<paramref name="list"/>にある列が全部必要。</param>
    /// <param name="list">列名の一覧。1万個を超えるので呼び出し元は1つだけ作って使い回す。</param>
    /// <param name="hitsJson">この被弾窓に入っている被弾の一覧（JSON）。</param>
    /// <param name="firstFrame">先頭のtickの<c>round_frames</c>。分からなければ<c>null</c>。</param>
    /// <param name="lostTicks">この被弾窓の中で欠けたtickの数。</param>
    /// <param name="slotCount">座標リングの1tickにある枠の数（<c>COORD_SLOTS</c>）。</param>
    /// <param name="quant">座標をどの形で入れたかを表す名前。</param>
    public HitWindowInfo WriteHitWindow(long sessionId, long windowNo, long firstSeq,
                                        IReadOnlyDictionary<string, uint[]> columns,
                                        ColumnList list, string hitsJson,
                                        long? firstFrame, long lostTicks,
                                        int slotCount, string quant)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return InsertHitWindow(EncodeWindow(list, columns), sessionId, windowNo, firstSeq, list, hitsJson, firstFrame, lostTicks, slotCount, quant);
    }

    private HitWindowInfo InsertHitWindow(Encoded encoded, long sessionId, long windowNo, long firstSeq,
                                          ColumnList list, string hitsJson, long? firstFrame, long lostTicks,
                                          int slotCount, string quant)
    {
        var (blob, tickCount, plain) = encoded;
        if (plain) NotePlain($"session={sessionId} 被弾窓={windowNo}");
        using (var tx = _conn.BeginTransaction())
        {
            InsertColumnList(tx, list);
            using var cmd = _conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                "INSERT INTO session_hit_windows(session_id,window_no,first_seq,first_frame,"
                + "tick_count,slot_count,quant,hits,lost_ticks,columns_id,encoding,blob)"
                + " VALUES($s,$w,$q,$r,$n,$c,$u,$h,$l,$i,$e,$b)";
            cmd.Parameters.AddWithValue("$s", sessionId);
            cmd.Parameters.AddWithValue("$w", windowNo);
            cmd.Parameters.AddWithValue("$q", firstSeq);
            cmd.Parameters.AddWithValue("$r", firstFrame is null ? DBNull.Value : firstFrame.Value);
            cmd.Parameters.AddWithValue("$n", tickCount);
            cmd.Parameters.AddWithValue("$c", slotCount);
            cmd.Parameters.AddWithValue("$u", quant);
            cmd.Parameters.AddWithValue("$h", hitsJson);
            cmd.Parameters.AddWithValue("$l", lostTicks);
            cmd.Parameters.AddWithValue("$i", list.Id);
            cmd.Parameters.AddWithValue("$e", ColumnCodec.Encoding);
            cmd.Parameters.AddWithValue("$b", blob);
            cmd.ExecuteNonQuery();
            tx.Commit();
        }

        // 検証の結果は呼び出し元が数える。StatsのVerifyCheckedはセグメントだけの数にする
        string? err = _o.Verify ? VerifyRow(_conn, "被弾窓", WindowSql, sessionId, windowNo, tickCount, blob) : null;
        return new HitWindowInfo(sessionId, windowNo, firstSeq, tickCount, blob.Length,
                                 lostTicks, _o.Verify, err);
    }

    /// <summary>書いた被弾窓を読み戻して検証する。</summary>
    /// <returns>問題があればその理由。なければ<c>null</c>。</returns>
    public static string? VerifyHitWindow(SqliteConnection conn, long sessionId, long windowNo, long tickCount) =>
        VerifyRow(conn, "被弾窓", WindowSql, sessionId, windowNo, tickCount);

    // ------------------------------------------------------------------ 小物

    /// <summary>接続ごとの設定をする。</summary>
    /// <remarks><c>synchronous</c>を変えるのはWALになったと読み返して分かったときだけ。WALでないときに<c>NORMAL</c>にすると電源が落ちたときにDBが壊れることがある。</remarks>
    private static void ApplyPragmas(SqliteConnection conn)
    {
        Exec(conn, $"PRAGMA busy_timeout={Layer0Schema.BusyTimeoutMs};");
        Exec(conn, "PRAGMA journal_mode=WAL;");
        using var read = conn.CreateCommand();
        read.CommandText = "PRAGMA journal_mode;";
        var mode = read.ExecuteScalar() as string ?? "";
        if (string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
            Exec(conn, $"PRAGMA synchronous={Layer0Schema.SynchronousWal};");
    }

    /// <summary>印の表に1行足す。</summary>
    private static void Stamp(SqliteConnection conn, string state) =>
        Layer0Stamp.Write(conn, state,
                          $"th09_layer0 write / {ColumnCodec.Encoding}"
                          + $" / schema {Layer0Schema.Fingerprint}");

    private static void Exec(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
