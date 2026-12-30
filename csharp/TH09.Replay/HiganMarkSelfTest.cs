using System.Buffers.Binary;
using System.Text;

namespace TH09.Replay;

/// <summary><see cref="HiganMark"/>の検査（<c>th09_replay --selftest</c>の一部）。印の付いたリプレイを登録する検査は<c>csharp/tools/test_higan_mark.py</c>にある。</summary>
/// <remarks>
/// 検査用のリプレイは本物の平文の部分と同じ形に組み立てる。24バイトのヘッダ（<c>T9RP</c>と<c>comp_size</c>）・ゲームのUSERチャンク（190バイト。本文の178バイトは本物からコピーした）・<c>HGRT</c>のUSERチャンクの順。
/// 暗号化された部分は<see cref="HiganMark"/>が読まないので0で埋める。
/// </remarks>
internal static class HiganMarkSelfTest
{
    private static int _failures;

    private static void Check(bool cond, string msg)
    {
        Console.WriteLine((cond ? "  ok   " : "  FAIL ") + msg);
        if (!cond) _failures++;
    }

    /// <summary>本物のリプレイから取ったゲームのUSERチャンクの本文（178バイト）。</summary>
    private const string GameUserBodyHex =
        "8376838c83438384815b96bc0931363a31303a33390d0a8376838c83438e9e8d8f0932362f30392f32380d0a93ef88d5937809094c756e617469630d0a"
        + "8382815b836809094d6174636820906c20767320906c0d0a91ce90ed834c83838389090997ec96b2207673209682979d8db90d0a8f898afa91cc97cd09"
        + "09302e3520767320352e300d0a8351815b838082cc836f815b83578387839309938c95fb89d4896692cb2076657220312e3530610d0a0000";

    /// <summary>印の本文の見本。実際に保存された2ラウンドのネット対戦のもの。</summary>
    private const string SampleBody =
        "HIGANR\t1\tpeer=Rival1\tself=Mako\tside=2\tlat=1\tping=262\tresult=win\tat=2026-10-16T23%3A59%3A56"
        + "\tsync=rollback\tbuild=413868\tstart=1792162508\tn=1\tnet=255.280.161.16972.90402\tcharge=0.0"
        + "\tr1=6432.2.0.10.9.8.7.8.7.7.2054660.1983850\tr2=10424.2.0.10.25.23.17.16.16.16.8567410.7461320";

    private const string MinimalV1 =
        "HIGANR\t1\tpeer=p\tself=s\tside=2\tlat=0\tping=0\tresult=abort\tat=2026-01-02T03%3A04%3A05";

    private static byte[] GameChunk()
    {
        var body = Convert.FromHexString(GameUserBodyHex);
        return Chunk(body, [0, 0, 0, 0]);
    }

    /// <summary>USERチャンクを1つ作る。全長はゲームと同じく偶数に切り上げて余りは0で埋める。</summary>
    private static byte[] Chunk(ReadOnlySpan<byte> body, byte[] tag)
    {
        var total = (12 + body.Length + 1) & ~1;
        if (total < 12 + body.Length) total += 2;
        var chunk = new byte[total];
        "USER"u8.CopyTo(chunk);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(4), (uint)total);
        tag.CopyTo(chunk, 8);
        body.CopyTo(chunk.AsSpan(12));
        return chunk;
    }

    private static byte[] MarkChunk(string text) => Chunk(Encoding.Latin1.GetBytes(text + "\0"), "HGRT"u8.ToArray());

    /// <summary>平文の部分だけのリプレイを作る。<c>comp_size</c>は本物と同じく<c>0xC0 + 暗号化された部分の長さ</c>。</summary>
    private static byte[] Build(params byte[][] chunks)
    {
        var head = new byte[CompSize];
        "T9RP"u8.CopyTo(head);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(12), CompSize);
        return [.. head, .. chunks.SelectMany(c => c)];
    }

    private const int CompSize = 0xC0 + 400;

    private static HiganMarkRead ReadMarkBody(string text) => HiganMark.Read(Build(GameChunk(), MarkChunk(text)));

    private static void Expect(string label, string text, HiganMarkStatus status, string? error = null)
    {
        var r = ReadMarkBody(text);
        Check(r.Status == status && r.Error == error,
            $"{label}: {r.Status}{(r.Error is null ? "" : " / " + r.Error)}"
            + (r.Status == status && r.Error == error ? "" : $"（期待{status} / {error ?? "-"}）"));
    }

    public static int Run()
    {
        _failures = 0;

        Console.WriteLine("\n=== HiganMark（HiganRToolの印）の読み手 ===");

        // ---- 実物の形
        var sample = ReadMarkBody(SampleBody);
        Check(sample.Status == HiganMarkStatus.Net && sample.HasMark, $"見本の本文はバージョン1のネット対戦の印として読める: {sample.Status}/{sample.Error}");
        Check(sample.Peer == "Rival1" && sample.Self == "Mako" && sample.Side == 2 && sample.Lat == 1
              && sample.PingMs == 262 && sample.Result == "win" && sample.AtLocal == "2026-10-16T23:59:56",
              "必須7つの値（atの %3Aは戻る）");
        Check(sample.Sync == "rollback" && sample.Build == 413868 && sample.StartUtc == 1792162508 && sample.MatchNo == 1
              && sample.Role == "play" && sample.Version == 1,
              "任意の値（sync・build・start・n。roleが無ければplay）");
        Check(sample.NetPingMedianMs == 255 && sample.NetPingMaxMs == 280 && sample.NetStalls == 161
              && sample.NetRewinds == 16972 && sample.NetResimTicks == 90402 && sample.ChargeP1 == 0 && sample.ChargeP2 == 0,
              "netの5欄とchargeの2欄");
        Check(sample.Rounds.Count == 2
              && sample.Rounds[0] == new HiganMarkRound(6432, 2, (0, 10), (9, 8), (7, 8), (7, 7), (2054660, 1983850))
              && sample.Rounds[1] == new HiganMarkRound(10424, 2, (0, 10), (25, 23), (17, 16), (16, 16), (8567410, 7461320)),
              "r1・r2の12欄（フレーム・勝者・ライフ・C2C3・ボス・リバーサル・スコアが1P . 2Pの順）");
        Check(sample.RawBody == SampleBody, "原文（最初のNULまで）がそのまま残る");

        var minimal = ReadMarkBody(MinimalV1);
        Check(minimal.Status == HiganMarkStatus.Net && minimal.Rounds.Count == 0 && minimal.Sync is null && minimal.Build is null
              && minimal.NetStalls is null && minimal.ChargeP1 is null,
              "古いビルドの印（必須7つだけ）は読めて、任意の値とラウンドは空");

        // ---- バージョン2
        var menu = ReadMarkBody("HIGANR\t2\tkind=menu\tver=0.9.1\tbuild=413868");
        Check(menu.Status == HiganMarkStatus.Menu && menu.MenuVer == "0.9.1" && menu.Build == 413868 && menu.Version == 2
              && menu.Peer is null && menu.Rounds.Count == 0,
              "バージョン2（メニューの保存）はverとbuildだけを持つ");
        Expect("バージョン2のkindがmenuでない（後で足す種類）は読み飛ばす", "HIGANR\t2\tkind=future\tver=1\tbuild=1", HiganMarkStatus.UnknownVersion);
        Expect("バージョン2の知らないkeyは無視する", "HIGANR\t2\tkind=menu\tver=1\tbuild=0\tfuture=1", HiganMarkStatus.Menu);
        Expect("バージョン2のverが空", "HIGANR\t2\tkind=menu\tver=\tbuild=0", HiganMarkStatus.Broken, "BadValue(ver)");
        Expect("バージョン2のverが33バイト", "HIGANR\t2\tkind=menu\tver=" + new string('v', 33) + "\tbuild=0", HiganMarkStatus.Broken, "BadValue(ver)");
        Expect("バージョン2のbuildが数字でない", "HIGANR\t2\tkind=menu\tver=1\tbuild=x", HiganMarkStatus.Broken, "BadValue(build)");
        Expect("バージョン2のbuildが無い", "HIGANR\t2\tkind=menu\tver=1", HiganMarkStatus.Broken, "MissingKey(build)");
        Expect("バージョン2のkindが無い", "HIGANR\t2\tver=1\tbuild=1", HiganMarkStatus.Broken, "MissingKey(kind)");
        Expect("バージョン2のkeyが2回", "HIGANR\t2\tkind=menu\tver=1\tbuild=1\tbuild=2", HiganMarkStatus.Broken, "DuplicateKey(build)");

        // ---- 知らないバージョン・知らないkey
        var unknown = ReadMarkBody("HIGANR\t9\twhatever=1");
        Check(unknown.Status == HiganMarkStatus.UnknownVersion && unknown.HasMark && unknown.Version == 9
              && unknown.RawBody == "HIGANR\t9\twhatever=1",
              "知らないバージョンはUnknownVersion。原文とバージョンを残す");
        Expect("知らないkeyは無視する（値は逃がしを戻さない）", MinimalV1 + "\tfuture=%ZZ\tzzz=", HiganMarkStatus.Net);
        Expect("r17は知らないkeyなので無視する", MinimalV1 + "\tr17=garbage", HiganMarkStatus.Net);
        Expect("小文字の %3aも読める", MinimalV1.Replace("%3A", "%3a"), HiganMarkStatus.Net);

        // ---- 壊れた本文（理由の名前と調べる順番はHiganRToolのMarkErrorと同じ）
        Expect("必須keyが無い", MinimalV1.Replace("\tping=0", ""), HiganMarkStatus.Broken, "MissingKey(ping)");
        Expect("必須keyが2回", MinimalV1 + "\tside=1", HiganMarkStatus.Broken, "DuplicateKey(side)");
        Expect("sideが3", MinimalV1.Replace("side=2", "side=3"), HiganMarkStatus.Broken, "BadValue(side)");
        Expect("latが10", MinimalV1.Replace("lat=0", "lat=10"), HiganMarkStatus.Broken, "BadValue(lat)");
        Expect("pingがu32を越える", MinimalV1.Replace("ping=0", "ping=4294967296"), HiganMarkStatus.Broken, "BadValue(ping)");
        Expect("pingが +1", MinimalV1.Replace("ping=0", "ping=%2B1"), HiganMarkStatus.Broken, "BadValue(ping)");
        Expect("resultが大文字", MinimalV1.Replace("abort", "Abort"), HiganMarkStatus.Broken, "BadValue(result)");
        Expect("atが24時", MinimalV1.Replace("T03", "T24"), HiganMarkStatus.Broken, "BadValue(at)");
        Expect("atが暦に無い日（2026-02-29）", MinimalV1.Replace("2026-01-02", "2026-02-29"), HiganMarkStatus.Broken, "BadValue(at)");
        Expect("peerが33バイト", MinimalV1.Replace("peer=p", "peer=" + new string('q', 33)), HiganMarkStatus.Broken, "BadValue(peer)");
        Expect("selfがUTF-8でない", MinimalV1.Replace("self=s", "self=%FF"), HiganMarkStatus.Broken, "BadValue(self)");
        Expect("逃がしが壊れている（%G1）", MinimalV1.Replace("peer=p", "peer=%G1"), HiganMarkStatus.Broken, "BadEscape(peer)");
        Expect("逃がしが途中で切れている（%4）", MinimalV1.Replace("peer=p", "peer=%4"), HiganMarkStatus.Broken, "BadEscape(peer)");
        Expect("= の無い欄（末尾のタブ）", MinimalV1 + "\t", HiganMarkStatus.Broken, "FieldWithoutEquals");
        Expect("先頭がHIGANRでない", "HIGANX\t1", HiganMarkStatus.Broken, "NotHiganr");
        Expect("バージョンの欄が無い", "HIGANR", HiganMarkStatus.Broken, "MissingVersion");
        Expect("roleが知らない値", MinimalV1 + "\trole=ghost", HiganMarkStatus.Broken, "BadValue(role)");
        Expect("観戦の印にp2が無い", MinimalV1 + "\trole=watch\tp1=a", HiganMarkStatus.Broken, "MissingKey(p2)");
        var edge = ReadMarkBody(MinimalV1.Replace("lat=0", "lat=9").Replace("ping=0", "ping=4294967295").Replace("2026-01-02", "2024-02-29"));
        Check(edge.Status == HiganMarkStatus.Net && edge.Lat == 9 && edge.PingMs == uint.MaxValue && edge.AtLocal == "2024-02-29T03:04:05",
              "境目は通る（lat 9・ping u32の最大・閏日）");

        // ---- 名前とエスケープ
        var named = ReadMarkBody(MinimalV1.Replace("peer=p", "peer=100%25%09tab%3Deq%20sp").Replace("self=s", "self=%E8%A6%8B%E3%82%8B%E4%BA%BA"));
        Check(named.Status == HiganMarkStatus.Net && named.Peer == "100%\ttab=eq sp" && named.Self == "見る人",
              "% ・タブ・= ・空白・UTF-8の名前が戻る");
        var watch = ReadMarkBody(MinimalV1 + "\trole=watch\tp1=%E4%B8%80%E9%83%8E\tp2=B%20b");
        Check(watch.Status == HiganMarkStatus.Net && watch.Role == "watch" && watch.WatchP1 == "一郎" && watch.WatchP2 == "B b",
              "観戦の印はrole・p1・p2を持つ");
        Check(ReadMarkBody(MinimalV1 + "\tp1=zz\tp2=yy\trole=play").WatchP1 is null, "role=play のときp1・p2は使わない");

        // ---- ラウンド
        var dashes = ReadMarkBody(MinimalV1 + "\tr1=3600.-.-.-.-.-.-.-.-.-.-.-");
        Check(dashes.Status == HiganMarkStatus.Net && dashes.Rounds.Count == 1
              && dashes.Rounds[0] == new HiganMarkRound(3600, null, (null, null), (null, null), (null, null), (null, null), (null, null)),
              "- は読めなかった値（勝者もNULL）");
        var goodRound = "3600.2.0.7.2.1.0.1.0.0.1234560.98760";
        Check(ReadMarkBody(MinimalV1 + "\tr1=" + goodRound).Status == HiganMarkStatus.Net, "12欄のラウンドは読める");
        foreach (var bad in new[]
                 {
                     "1.2.3", goodRound + ".0", goodRound.Replace("3600", "36x0"), goodRound.Replace("3600", "+3600"),
                     goodRound.Replace("3600", "4294967296"), goodRound.Replace(".2.", ".3."), goodRound.Replace("98760", "-1"),
                     goodRound.Replace("1234560", ""), "",
                 })
            Expect($"壊れたラウンド{bad}", MinimalV1 + "\tr1=" + bad, HiganMarkStatus.Broken, "BadValue(r1)");
        Expect("r1が無いのにr2がある（途切れている）", MinimalV1 + "\tr2=" + goodRound, HiganMarkStatus.Broken, "BadValue(r2)");
        Expect("r1とr3（r2が抜けている）", MinimalV1 + "\tr1=" + goodRound + "\tr3=" + goodRound, HiganMarkStatus.Broken, "BadValue(r3)");
        Expect("r1が2回", MinimalV1 + "\tr1=" + goodRound + "\tr1=" + goodRound, HiganMarkStatus.Broken, "DuplicateKey(r1)");
        var sixteen = ReadMarkBody(MinimalV1 + string.Concat(Enumerable.Range(1, 16).Select(i => $"\tr{i}={goodRound}")));
        Check(sixteen.Status == HiganMarkStatus.Net && sixteen.Rounds.Count == 16, "r16まで読める（HiganRToolの上限）");

        // ---- 任意の値の壊れ方
        Expect("syncが知らない語", MinimalV1 + "\tsync=Rollback", HiganMarkStatus.Broken, "BadValue(sync)");
        Expect("buildが -1", MinimalV1 + "\tbuild=-1", HiganMarkStatus.Broken, "BadValue(build)");
        Expect("nが空", MinimalV1 + "\tn=", HiganMarkStatus.Broken, "BadValue(n)");
        Expect("netが4欄", MinimalV1 + "\tnet=1.2.3.4", HiganMarkStatus.Broken, "BadValue(net)");
        Expect("chargeが256", MinimalV1 + "\tcharge=256.0", HiganMarkStatus.Broken, "BadValue(charge)");
        var rx = ReadMarkBody(MinimalV1 + "\trx=3\tnet=-.-.0.0.0");
        Check(rx.Status == HiganMarkStatus.Net && rx.RoundsDropped == 3 && rx.NetPingMedianMs is null && rx.NetStalls == 0,
              "rx（捨てたラウンドの数）と、測れなかったping（-）はNULL");

        // ---- チャンクの並びとNUL
        // 全長を偶数に切り上げた余り（NUL）も付かないように本文を偶数の長さにする。3バイトのフィールドを1つ足すと偶奇が変わる
        var noNulText = MinimalV1.Length % 2 == 0 ? MinimalV1 : MinimalV1 + "\tx=";
        var noNulChunk = Chunk(Encoding.Latin1.GetBytes(noNulText), "HGRT"u8.ToArray());
        var noNul = HiganMark.Read(Build(GameChunk(), noNulChunk));
        Check(!noNulChunk.AsSpan(12).Contains((byte)0) && noNul.Status == HiganMarkStatus.Net && noNul.RawBody == noNulText,
              "NULが無い本文（チャンクの端まで）も読める");
        Check(HiganMark.Read(Build(GameChunk(), Chunk(Encoding.Latin1.GetBytes(MinimalV1 + "\0JUNK"), "HGRT"u8.ToArray()))).Status == HiganMarkStatus.Net,
              "最初のNULより後ろは見ない");
        Check(HiganMark.Read(Build(GameChunk())).Status == HiganMarkStatus.Absent, "印の無いファイル（ゲームのUSERだけ）はAbsent");
        Check(!HiganMark.Read(Build(GameChunk())).HasMark, "Absentは表に行を作らない");
        Check(HiganMark.Read(Build(Chunk(Encoding.Latin1.GetBytes(MinimalV1 + "\0"), "PRAC"u8.ToArray()))).Status == HiganMarkStatus.Absent,
              "タグがHGRTでないUSERは、本文が印に見えても読まない");
        var both = HiganMark.Read(Build(GameChunk(), MarkChunk("HIGANR\t9\tx"), MarkChunk(MinimalV1)));
        Check(both.Status == HiganMarkStatus.Net, "知らないバージョンの後にバージョン1があればバージョン1で決める");
        var brokenFirst = HiganMark.Read(Build(GameChunk(), MarkChunk(MinimalV1 + "\tside=1"), MarkChunk(MinimalV1)));
        Check(brokenFirst.Status == HiganMarkStatus.Broken, "最初の知っているバージョンが壊れていれば、後ろの良い印があってもBroken（向こうのread_markと同じ）");
        var onlyUnknown = HiganMark.Read(Build(GameChunk(), MarkChunk("HIGANR\t7\ta"), MarkChunk("HIGANR\t8\tb")));
        Check(onlyUnknown.Status == HiganMarkStatus.UnknownVersion && onlyUnknown.Version == 7, "知らないバージョンだけならUnknownVersion（最初の1つの原文を残す）");

        // ---- 平文の部分が読めない（理由の名前はHiganRToolのReplayErrorと同じ）
        var good = Build(GameChunk(), MarkChunk(MinimalV1));
        const int comp = CompSize;
        void Unreadable(string label, byte[] bytes, string reason)
        {
            var r = HiganMark.Read(bytes);
            Check(r.Status == HiganMarkStatus.Unreadable && r.Error == reason && !r.HasMark,
                  $"{label}: {r.Status} / {r.Error}" + (r.Error == reason ? "" : $"（期待{reason}）"));
        }
        Unreadable("0x17バイトしか無い", good[..0x17], "TooShort");
        Unreadable("空", [], "TooShort");
        var f = (byte[])good.Clone();
        "T8RP"u8.CopyTo(f);
        Unreadable("先頭がT9RPでない", f, "BadMagic");
        f = (byte[])good.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(12), 0xBF);
        Unreadable("comp_sizeが0xC0未満", f, "CompSizeTooSmall");
        f = (byte[])good.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(12), (uint)good.Length + 1);
        Unreadable("comp_sizeがファイルの長さを超える", f, "CompSizeBeyondEnd");
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(12), uint.MaxValue);
        Unreadable("comp_sizeがu32の最大", f, "CompSizeBeyondEnd");
        f = (byte[])good.Clone();
        "USEr"u8.CopyTo(f.AsSpan(comp));
        Unreadable("USERがUSEr", f, "NotUser");
        f = (byte[])good.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(comp + 4), 11);
        Unreadable("チャンクの全長が11", f, "ChunkTooShort");
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(comp + 4), 0);
        Unreadable("チャンクの全長が0（次が同じ位置で止まらなくなる形）", f, "ChunkTooShort");
        f = (byte[])good.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(comp + 4), (uint)(good.Length - comp) + 2);
        Unreadable("チャンクの全長が残りを超える", f, "ChunkBeyondEnd");
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(comp + 4), uint.MaxValue);
        Unreadable("チャンクの全長がu32の最大", f, "ChunkBeyondEnd");
        Unreadable("末尾が1バイト欠けている", good[..^1], "ChunkBeyondEnd");
        Unreadable("最後のチャンクの後ろに5バイトの余り", [.. good, 0, 0, 0, 0, 0], "TrailingBytes");
        Unreadable("最後のチャンクの後ろに12バイトの0", [.. good, .. new byte[12]], "NotUser");
        Unreadable("USERが1つも無い", good[..comp], "NoUserChunk");

        // ---- どんなバイト列でも例外にならない
        var rng = new Random(20261020);
        var thrown = 0;
        var kinds = new Dictionary<HiganMarkStatus, int>();
        for (var i = 0; i < 20000; i++)
        {
            var b = (byte[])(i % 2 == 0 ? good : Build(GameChunk(), MarkChunk(SampleBody))).Clone();
            var edits = 1 + rng.Next(4);
            for (var e = 0; e < edits; e++)
            {
                // 暗号化された部分は読まないのでUSERチャンクのほうを多く壊す
                var pos = rng.Next(3) == 0 ? rng.Next(b.Length) : comp + rng.Next(b.Length - comp);
                b[pos] = (byte)rng.Next(256);
            }
            var cut = rng.Next(8) == 0 ? rng.Next(b.Length) : b.Length;
            try
            {
                var r = HiganMark.Read(b.AsSpan(0, cut));
                kinds[r.Status] = kinds.GetValueOrDefault(r.Status) + 1;
            }
            catch (Exception)
            {
                thrown++;
            }
        }
        Check(thrown == 0, $"壊したバイト列20000本（乱数2026-10-20固定）で例外{thrown}件");
        Check(kinds.Count >= 4, $"壊し方が偏っていない（出た種類{kinds.Count}: " + string.Join(" ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}")) + "）");
        var missingFile = HiganMark.ReadFile(Path.Combine(Path.GetTempPath(), "higan_mark_no_such_file_" + Guid.NewGuid().ToString("N") + ".rpy"));
        Check(missingFile.Status == HiganMarkStatus.Unreadable && missingFile.Error is { } err && err.StartsWith("Io:", StringComparison.Ordinal),
              "無いファイルは例外にせずUnreadable");

        return _failures;
    }
}
