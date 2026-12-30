using System.Buffers.Binary;
using System.Text;

namespace TH09.Replay;

/// <summary>リプレイからHiganRToolの印を読んだ結果の種類。</summary>
public enum HiganMarkStatus
{
    /// <summary>印がない（タグ<c>HGRT</c>のUSERチャンクがない）。</summary>
    Absent,

    /// <summary>リプレイの平文の部分（<c>T9RP</c>のヘッダとUSERチャンクの並び）を読めない。理由は<see cref="HiganMarkRead.Error"/>。</summary>
    Unreadable,

    /// <summary>印はあるがどれも知らないバージョン。バージョン2で<c>kind</c>が<c>menu</c>でないものも含む。</summary>
    UnknownVersion,

    /// <summary>知っているバージョンの印だが本文が壊れている。理由は<see cref="HiganMarkRead.Error"/>。</summary>
    Broken,

    /// <summary>バージョン1。ネット対戦のリプレイの印。</summary>
    Net,

    /// <summary>バージョン2。ゲームのメニューで保存したリプレイの印。対戦の記録は入っていない。</summary>
    Menu,
}

/// <summary>印に書かれた1ラウンドの記録（<c>r1</c>〜<c>r16</c>）。<c>null</c>はHiganRToolが読めなかった値（印には<c>-</c>と書かれる）。</summary>
/// <param name="Frames">ラウンドの時間（フレーム）。</param>
/// <param name="Winner">勝ったサイド（1 / 2）。決まらなかったときは<c>null</c>。</param>
/// <param name="Life">ラウンドの境目のtickでのライフ。</param>
/// <param name="C23">このラウンドのC2とC3の数。</param>
/// <param name="Boss">このラウンドのボスアタックの数。</param>
/// <param name="Rev">このラウンドのリバーサルの数。<paramref name="Boss"/>の数にも含まれる。</param>
/// <param name="Score">画面に出るスコア（ゲームの内部値 × 10）。ラウンドごとではなくマッチの通算。</param>
public sealed record HiganMarkRound(
    long Frames,
    int? Winner,
    (long? P1, long? P2) Life,
    (long? P1, long? P2) C23,
    (long? P1, long? P2) Boss,
    (long? P1, long? P2) Rev,
    (long? P1, long? P2) Score);

/// <summary>1本のリプレイから読んだHiganRToolの印。</summary>
/// <remarks>
/// 書かれている値をそのまま入れる。名前の照合や勝敗の解釈はしない。印に書かれていない項目は<c>null</c>。
/// 観戦の印（<see cref="Role"/>が<c>watch</c>）は意味が変わる。<see cref="Self"/>は観戦した人の名前になる。<see cref="Result"/>は1Pから見た結果になる。<see cref="Peer"/>は空で<see cref="Side"/>は1。<see cref="Lat"/>と<see cref="PingMs"/>は0。
/// 値の意味はHiganRToolの<c>src/core/src/replay.rs</c>と<c>replay_detail.rs</c>が決めている。
/// </remarks>
public sealed record HiganMarkRead(HiganMarkStatus Status)
{
    /// <summary>印の本文（最初のNULまで）の原文。1バイトを1文字（Latin-1）にしてある。印に項目が増えても後から読み直せるように残す。</summary>
    public string RawBody { get; init; } = "";

    /// <summary>印のバージョン。数字として読めなければ<c>null</c>。</summary>
    public int? Version { get; init; }

    /// <summary><see cref="HiganMarkStatus.Unreadable"/>と<see cref="HiganMarkStatus.Broken"/>の理由。HiganRToolの<c>ReplayError</c>と<c>MarkError</c>の名前を使う。ファイルを開けなかったときは<c>Io:</c>と例外の名前。</summary>
    public string? Error { get; init; }

    /// <summary>相手の名前。</summary>
    public string? Peer { get; init; }
    /// <summary>リプレイを保存した人の名前。</summary>
    public string? Self { get; init; }
    /// <summary>保存した人のサイド（1 / 2）。</summary>
    public int? Side { get; init; }
    /// <summary>latencyの設定（0〜9）。</summary>
    public int? Lat { get; init; }
    public long? PingMs { get; init; }
    /// <summary>保存した人から見た結果。<c>win</c> / <c>lose</c> / <c>draw</c> / <c>abort</c>のどれか。</summary>
    public string? Result { get; init; }

    /// <summary>保存した人のPCの時刻（<c>YYYY-MM-DDTHH:MM:SS</c>）。時差は書かれていない。</summary>
    public string? AtLocal { get; init; }

    /// <summary><c>play</c>（対戦した）か<c>watch</c>（観戦した）。</summary>
    public string? Role { get; init; }

    /// <summary>観戦した対戦の1Pの名前。<see cref="Role"/>が<c>watch</c>のときだけ入る。</summary>
    public string? WatchP1 { get; init; }
    /// <summary>観戦した対戦の2Pの名前。<see cref="Role"/>が<c>watch</c>のときだけ入る。</summary>
    public string? WatchP2 { get; init; }

    /// <summary>通信の同期方式。<c>rollback</c>か<c>delay</c>。</summary>
    public string? Sync { get; init; }

    /// <summary>HiganRToolのビルド番号。</summary>
    public long? Build { get; init; }
    /// <summary>マッチの開始時刻（UNIX時刻の秒）。</summary>
    public long? StartUtc { get; init; }
    /// <summary>1回の接続の中で何マッチ目か。</summary>
    public long? MatchNo { get; init; }
    public long? NetPingMedianMs { get; init; }
    public long? NetPingMaxMs { get; init; }
    /// <summary>相手の入力を待って止まった回数。<c>delay</c>では止まったフレームの数。</summary>
    public long? NetStalls { get; init; }
    /// <summary>相手の入力が届いてから過去に戻って進め直した回数。</summary>
    public long? NetRewinds { get; init; }
    /// <summary>進め直しのために余分に進めたtickの数。</summary>
    public long? NetResimTicks { get; init; }
    /// <summary>記録の上限を超えて印に残せなかったラウンドの数。</summary>
    public long? RoundsDropped { get; init; }
    /// <summary>1Pのチャージ型（0 = slow / 1 = charge）。</summary>
    public int? ChargeP1 { get; init; }
    /// <summary>2Pのチャージ型（0 = slow / 1 = charge）。</summary>
    public int? ChargeP2 { get; init; }

    /// <summary>バージョン2の印に書かれたHiganRToolのバージョン名。ビルド番号は<see cref="Build"/>に入る。</summary>
    public string? MenuVer { get; init; }

    public IReadOnlyList<HiganMarkRound> Rounds { get; init; } = [];

    /// <summary>リプレイに印があるか。壊れた印と知らないバージョンの印も含む。本体DBの印の表には<c>true</c>のときだけ行を作る。</summary>
    public bool HasMark => Status is HiganMarkStatus.Net or HiganMarkStatus.Menu
        or HiganMarkStatus.UnknownVersion or HiganMarkStatus.Broken;
}

/// <summary>HiganRToolがリプレイの末尾に付けた「印」（ネット対戦の記録など）を読む。</summary>
/// <remarks>
/// 印は<c>comp_size</c>の位置から後ろに平文で並ぶUSERチャンクの1つ。暗号化された部分より後ろなので<see cref="ReplayDecode"/>で復号しなくても読める。
/// チャンクの形: <c>USER</c>（4バイト）・全長（u32。ヘッダの12バイトを含む）・タグ（4バイト。印は<c>HGRT</c>）・本文。
/// 本文の形: <c>HIGANR</c>・バージョン・<c>key=値</c>の並びをタブで区切りNULで終える。値は<c>%XX</c>でエスケープされている。
/// 判定の規則と順番はHiganRToolの<c>replay.rs</c>と<c>replay_detail.rs</c>に合わせてある。HiganRToolの規則が増えたらここにも足す。足さなくても登録は続くがその印は<see cref="HiganMarkStatus.Broken"/>になる。
/// どんなバイト列でも例外を投げない。壊れた1本のために登録を止めないため。
/// </remarks>
public static class HiganMark
{
    // 以下の値はHiganRToolのreplay.rsとreplay_detail.rsの定数と同じにする
    // comp_size（u32）は最初のUSERチャンクの位置。ゲームがチェックサムを照合する範囲（0x0042063B）の終わりでもある
    private const int CompSizeOffset = 0x0C;
    private const int MinFileLen = 0x18;
    // 圧縮したデータが0バイトでもその前に0xC0バイトある
    private const uint MinCompSize = 0xC0;
    internal const int UserHeaderLen = 12;
    private const int NameMax = 32;           // 名前の最大バイト数
    private const int MenuVerMax = 32;        // バージョン2のverの最大バイト数
    private const int MaxDelay = 9;           // latの最大値
    private const int RoundFields = 12;       // r1〜r16の値の項目の数
    private const int NetFields = 5;          // netの値の項目の数
    private const int MaxRoundKeys = 16;      // ラウンドのkeyの数（r1〜r16）

    private static ReadOnlySpan<byte> Magic => "T9RP"u8;
    private static ReadOnlySpan<byte> UserMagic => "USER"u8;
    private static ReadOnlySpan<byte> MarkTag => "HGRT"u8;
    private static ReadOnlySpan<byte> Head => "HIGANR"u8;

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>バージョン1のkey。先頭の7つは必須。足りないものはこの順に調べる。後ろの3つは観戦の印に付く任意のkey。</summary>
    private static readonly string[] MainKeys = ["peer", "self", "side", "lat", "ping", "result", "at", "role", "p1", "p2"];

    private const int KeyPeer = 0, KeySelf = 1, KeySide = 2, KeyLat = 3, KeyPing = 4, KeyResult = 5, KeyAt = 6,
        KeyRole = 7, KeyP1 = 8, KeyP2 = 9;

    /// <summary>マッチの情報のkey。全部任意。<c>replay_detail.rs</c>の<c>ALLOWED_KEYS</c>と同じ並びにする。</summary>
    private static readonly string[] DetailKeys =
    [
        "sync", "build", "start", "n", "net", "rx", "charge",
        "r1", "r2", "r3", "r4", "r5", "r6", "r7", "r8", "r9", "r10", "r11", "r12", "r13", "r14", "r15", "r16",
    ];

    private const int DKeySync = 0, DKeyBuild = 1, DKeyStart = 2, DKeyN = 3, DKeyNet = 4, DKeyRx = 5, DKeyCharge = 6,
        DKeyRounds = 7;

    // ---------------------------------------------------------------- エントリ

    /// <summary>ファイルを読んで印を返す。ファイルを読めなければ<see cref="HiganMarkStatus.Unreadable"/>。</summary>
    public static HiganMarkRead ReadFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            return Read(File.ReadAllBytes(path));
        }
        catch (Exception e) // ファイルがない・使用中・権限がない・パスの文字が不正。登録は止めない
        {
            return new HiganMarkRead(HiganMarkStatus.Unreadable) { Error = "Io:" + e.GetType().Name };
        }
    }

    /// <summary>バイト列から印を読む。</summary>
    /// <remarks>
    /// 印が複数あるときは知っているバージョンの最初の1つの結果を返す。その印が壊れていれば後ろに正しい印があっても<see cref="HiganMarkStatus.Broken"/>になる（HiganRToolの<c>read_mark</c>と同じ）。
    /// 知らないバージョンの印しかなければ最初の1つを返す。
    /// </remarks>
    public static HiganMarkRead Read(ReadOnlySpan<byte> file)
    {
        var layoutError = ParseLayout(file, out var chunks);
        if (layoutError is not null)
            return new HiganMarkRead(HiganMarkStatus.Unreadable) { Error = layoutError };

        HiganMarkRead? unknown = null;
        foreach (var (offset, length) in chunks)
        {
            if (!file.Slice(offset + 8, 4).SequenceEqual(MarkTag)) continue;
            // 範囲はParseLayoutが検査してある
            var read = ParseBody(file.Slice(offset + UserHeaderLen, length - UserHeaderLen));
            if (read.Status == HiganMarkStatus.UnknownVersion)
            {
                unknown ??= read;
                continue;
            }
            return read;
        }
        return unknown ?? new HiganMarkRead(HiganMarkStatus.Absent);
    }

    // ---------------------------------------------------------------- 平文の部分

    /// <summary>平文の部分を検査してUSERチャンクの位置と全長を<paramref name="chunks"/>に入れる。正しければ<c>null</c>を返す。読めなければ理由（HiganRToolの<c>ReplayError</c>の名前）を返す。</summary>
    internal static string? ParseLayout(ReadOnlySpan<byte> file, out List<(int Offset, int Length)> chunks)
    {
        chunks = [];
        var len = file.Length;
        if (len < MinFileLen) return "TooShort";
        if (!file[..4].SequenceEqual(Magic)) return "BadMagic";
        var compSize = BinaryPrimitives.ReadUInt32LittleEndian(file.Slice(CompSizeOffset, 4));
        if (compSize < MinCompSize) return "CompSizeTooSmall";
        if (compSize > (uint)len) return "CompSizeBeyondEnd";

        var pos = (int)compSize;
        while (pos < len)
        {
            var remaining = len - pos;
            if (remaining < UserHeaderLen) return "TrailingBytes";
            if (!file.Slice(pos, 4).SequenceEqual(UserMagic)) return "NotUser";
            var total = BinaryPrimitives.ReadUInt32LittleEndian(file.Slice(pos + 4, 4));
            if (total < UserHeaderLen) return "ChunkTooShort";
            if (total > (uint)remaining) return "ChunkBeyondEnd";
            chunks.Add((pos, (int)total));
            pos += (int)total;
        }
        return chunks.Count == 0 ? "NoUserChunk" : null;
    }

    // ---------------------------------------------------------------- 本文

    /// <summary>印の本文を読む。壊れている所が複数あるときは最初に見つけた理由を返す。調べる順番はHiganRToolの<c>parse_mark_body</c>と同じ。</summary>
    private static HiganMarkRead ParseBody(ReadOnlySpan<byte> body)
    {
        var nul = body.IndexOf((byte)0);
        var text = nul >= 0 ? body[..nul] : body;
        var raw = Encoding.Latin1.GetString(text);
        HiganMarkRead Broken(string error, int? version = null) =>
            new(HiganMarkStatus.Broken) { RawBody = raw, Error = error, Version = version };

        var fields = SplitTab(text);
        if (!fields[0].AsSpan().SequenceEqual(Head)) return Broken("NotHiganr");
        if (fields.Count < 2) return Broken("MissingVersion");
        var versionField = fields[1];
        int? version = TryDigits(versionField, int.MaxValue, out var vNum) ? (int)vNum : null;

        if (versionField.AsSpan().SequenceEqual("2"u8)) return ParseMenu(raw, fields);
        if (!versionField.AsSpan().SequenceEqual("1"u8))
            return new HiganMarkRead(HiganMarkStatus.UnknownVersion) { RawBody = raw, Version = version };

        var main = new byte[MainKeys.Length][];
        var detail = new byte[DetailKeys.Length][];
        for (var i = 2; i < fields.Count; i++)
        {
            var field = fields[i];
            var eq = Array.IndexOf(field, (byte)'=');
            if (eq < 0) return Broken("FieldWithoutEquals", 1);
            var key = field.AsSpan(0, eq);
            var value = field.AsSpan(eq + 1);

            var idx = KeyIndex(MainKeys, key);
            if (idx < 0)
            {
                // マッチの情報のkeyでもなければ無視する。値のエスケープが壊れていてもエラーにしない
                var dIdx = KeyIndex(DetailKeys, key);
                if (dIdx >= 0)
                {
                    var bytes = Unescape(value);
                    if (bytes is null) return Broken("BadEscape(" + DetailKeys[dIdx] + ")", 1);
                    if (detail[dIdx] is not null) return Broken("DuplicateKey(" + DetailKeys[dIdx] + ")", 1);
                    detail[dIdx] = bytes;
                }
                continue;
            }
            if (main[idx] is not null) return Broken("DuplicateKey(" + MainKeys[idx] + ")", 1);
            var unescaped = Unescape(value);
            if (unescaped is null) return Broken("BadEscape(" + MainKeys[idx] + ")", 1);
            main[idx] = unescaped;
        }

        for (var k = KeyPeer; k <= KeyAt; k++)
        {
            if (main[k] is null) return Broken("MissingKey(" + MainKeys[k] + ")", 1);
        }
        var roleValue = main[KeyRole];
        var p1 = main[KeyP1];
        var p2 = main[KeyP2];

        var detailError = ParseDetail(detail, out var info);
        if (detailError is not null) return Broken(detailError, 1);

        int side;
        var sideBytes = main[KeySide]!;
        if (sideBytes.AsSpan().SequenceEqual("1"u8)) side = 1;
        else if (sideBytes.AsSpan().SequenceEqual("2"u8)) side = 2;
        else return Broken("BadValue(side)", 1);

        var latBytes = main[KeyLat]!;
        if (latBytes.Length != 1 || latBytes[0] < (byte)'0' || latBytes[0] > (byte)'9'
            || latBytes[0] - (byte)'0' > MaxDelay)
            return Broken("BadValue(lat)", 1);
        var lat = latBytes[0] - (byte)'0';

        // 数字だけを受け付ける。+や空白が付いていれば壊れているとみなす
        if (!TryDigits(main[KeyPing]!, uint.MaxValue, out var ping)) return Broken("BadValue(ping)", 1);

        string result;
        var resultBytes = main[KeyResult]!;
        if (resultBytes.AsSpan().SequenceEqual("win"u8)) result = "win";
        else if (resultBytes.AsSpan().SequenceEqual("lose"u8)) result = "lose";
        else if (resultBytes.AsSpan().SequenceEqual("draw"u8)) result = "draw";
        else if (resultBytes.AsSpan().SequenceEqual("abort"u8)) result = "abort";
        else return Broken("BadValue(result)", 1);

        if (!IsTimestamp(main[KeyAt]!)) return Broken("BadValue(at)", 1);
        var at = Encoding.ASCII.GetString(main[KeyAt]!);

        string role;
        string? watchP1 = null, watchP2 = null;
        if (roleValue is null || roleValue.AsSpan().SequenceEqual("play"u8))
        {
            role = "play";
        }
        else if (roleValue.AsSpan().SequenceEqual("watch"u8))
        {
            role = "watch";
            if (p1 is null) return Broken("MissingKey(p1)", 1);
            if (p2 is null) return Broken("MissingKey(p2)", 1);
            if (!TryName(p1, out watchP1)) return Broken("BadValue(p1)", 1);
            if (!TryName(p2, out watchP2)) return Broken("BadValue(p2)", 1);
        }
        else
        {
            return Broken("BadValue(role)", 1);
        }

        if (!TryName(main[KeyPeer]!, out var peer)) return Broken("BadValue(peer)", 1);
        if (!TryName(main[KeySelf]!, out var self)) return Broken("BadValue(self)", 1);

        return info with
        {
            RawBody = raw,
            Version = 1,
            Peer = peer,
            Self = self,
            Side = side,
            Lat = lat,
            PingMs = (long)ping,
            Result = result,
            AtLocal = at,
            Role = role,
            WatchP1 = watchP1,
            WatchP2 = watchP2,
        };
    }

    /// <summary>バージョン2の印の本文を読む。知らないkeyは無視する。</summary>
    private static HiganMarkRead ParseMenu(string raw, List<byte[]> fields)
    {
        HiganMarkRead Broken(string error) => new(HiganMarkStatus.Broken) { RawBody = raw, Error = error, Version = 2 };
        byte[]? kind = null, ver = null, build = null;
        for (var i = 2; i < fields.Count; i++)
        {
            var field = fields[i];
            var eq = Array.IndexOf(field, (byte)'=');
            if (eq < 0) return Broken("FieldWithoutEquals");
            var key = field.AsSpan(0, eq);
            string name;
            if (key.SequenceEqual("kind"u8)) name = "kind";
            else if (key.SequenceEqual("ver"u8)) name = "ver";
            else if (key.SequenceEqual("build"u8)) name = "build";
            else continue;
            var slot = name == "kind" ? kind : name == "ver" ? ver : build;
            if (slot is not null) return Broken("DuplicateKey(" + name + ")");
            var value = Unescape(field.AsSpan(eq + 1));
            if (value is null) return Broken("BadEscape(" + name + ")");
            if (name == "kind") kind = value;
            else if (name == "ver") ver = value;
            else build = value;
        }
        if (kind is null) return Broken("MissingKey(kind)");
        if (!kind.AsSpan().SequenceEqual("menu"u8))
            return new HiganMarkRead(HiganMarkStatus.UnknownVersion) { RawBody = raw, Version = 2 };
        if (ver is null) return Broken("MissingKey(ver)");
        if (ver.Length == 0 || ver.Length > MenuVerMax) return Broken("BadValue(ver)");
        string verText;
        try { verText = StrictUtf8.GetString(ver); }
        catch (ArgumentException) { return Broken("BadValue(ver)"); }
        if (build is null) return Broken("MissingKey(build)");
        if (!TryDigits(build, uint.MaxValue, out var buildNum)) return Broken("BadValue(build)");
        return new HiganMarkRead(HiganMarkStatus.Menu)
        {
            RawBody = raw,
            Version = 2,
            MenuVer = verText,
            Build = (long)buildNum,
        };
    }

    /// <summary>マッチの情報を<paramref name="info"/>に入れる。正しければ<c>null</c>を返す。値が壊れていれば理由を返す。</summary>
    /// <remarks>どのkeyもなければ<paramref name="info"/>は空のまま成功にする。これらのkeyがなかった頃の印も読むため。</remarks>
    private static string? ParseDetail(byte[][] detail, out HiganMarkRead info)
    {
        info = new HiganMarkRead(HiganMarkStatus.Net);
        if (detail.All(d => d is null)) return null;
        string? sync = null;
        long? build = null, start = null, matchNo = null, rx = null;
        long? median = null, max = null, stalls = null, rewinds = null, resim = null;
        int? charge1 = null, charge2 = null;

        if (detail[DKeySync] is { } s)
        {
            if (s.AsSpan().SequenceEqual("rollback"u8)) sync = "rollback";
            else if (s.AsSpan().SequenceEqual("delay"u8)) sync = "delay";
            else return "BadValue(sync)";
        }
        if (detail[DKeyBuild] is { } b)
        {
            if (!TryDigits(b, uint.MaxValue, out var v)) return "BadValue(build)";
            build = (long)v;
        }
        if (detail[DKeyStart] is { } st)
        {
            if (!TryDigits(st, ulong.MaxValue, out var v) || v > long.MaxValue) return "BadValue(start)";
            start = (long)v;
        }
        if (detail[DKeyN] is { } n)
        {
            if (!TryDigits(n, uint.MaxValue, out var v)) return "BadValue(n)";
            matchNo = (long)v;
        }
        if (detail[DKeyNet] is { } net)
        {
            var f = SplitDot(net);
            if (f.Count != NetFields) return "BadValue(net)";
            if (!TryDashU32(f[0], out median) || !TryDashU32(f[1], out max)
                || !TryDigits(f[2], uint.MaxValue, out var a) || !TryDigits(f[3], uint.MaxValue, out var c)
                || !TryDigits(f[4], uint.MaxValue, out var d))
                return "BadValue(net)";
            stalls = (long)a;
            rewinds = (long)c;
            resim = (long)d;
        }
        if (detail[DKeyRx] is { } r)
        {
            if (!TryDigits(r, uint.MaxValue, out var v)) return "BadValue(rx)";
            rx = (long)v;
        }
        if (detail[DKeyCharge] is { } ch)
        {
            var f = SplitDot(ch);
            if (f.Count != 2 || !TryDigits(f[0], byte.MaxValue, out var c1) || !TryDigits(f[1], byte.MaxValue, out var c2))
                return "BadValue(charge)";
            charge1 = (int)c1;
            charge2 = (int)c2;
        }

        var rounds = new List<HiganMarkRound>();
        var gap = false;
        for (var i = 0; i < MaxRoundKeys; i++)
        {
            var value = detail[DKeyRounds + i];
            if (value is null)
            {
                gap = true;
                continue;
            }
            var name = DetailKeys[DKeyRounds + i];
            // ラウンドはr1から続いていること。r1がないのにr2があれば壊れている
            if (gap) return "BadValue(" + name + ")";
            var round = ParseRound(value);
            if (round is null) return "BadValue(" + name + ")";
            rounds.Add(round);
        }

        info = new HiganMarkRead(HiganMarkStatus.Net)
        {
            Sync = sync,
            Build = build,
            StartUtc = start,
            MatchNo = matchNo,
            RoundsDropped = rx,
            NetPingMedianMs = median,
            NetPingMaxMs = max,
            NetStalls = stalls,
            NetRewinds = rewinds,
            NetResimTicks = resim,
            ChargeP1 = charge1,
            ChargeP2 = charge2,
            Rounds = rounds,
        };
        return null;
    }

    /// <summary><c>r1</c>〜<c>r16</c>の値を読む。項目が12個でない・数字でない・範囲を超えるときは<c>null</c>。</summary>
    /// <remarks>項目は<c>.</c>区切りでフレーム数・勝者・ライフ・C2とC3・ボスアタック・リバーサル・スコアの順。ライフから後ろは1Pと2Pの2つずつ並ぶ。</remarks>
    internal static HiganMarkRound? ParseRound(byte[] value)
    {
        var f = SplitDot(value);
        if (f.Count != RoundFields) return null;
        int? winner;
        if (f[1].AsSpan().SequenceEqual("1"u8)) winner = 1;
        else if (f[1].AsSpan().SequenceEqual("2"u8)) winner = 2;
        else if (f[1].AsSpan().SequenceEqual("-"u8)) winner = null;
        else return null;
        if (!TryDigits(f[0], uint.MaxValue, out var frames)) return null;
        if (!TryDashU32(f[2], out var l1) || !TryDashU32(f[3], out var l2)
            || !TryDashU32(f[4], out var c1) || !TryDashU32(f[5], out var c2)
            || !TryDashU32(f[6], out var b1) || !TryDashU32(f[7], out var b2)
            || !TryDashU32(f[8], out var r1) || !TryDashU32(f[9], out var r2)
            || !TryDashU64(f[10], out var s1) || !TryDashU64(f[11], out var s2))
            return null;
        return new HiganMarkRound((long)frames, winner, (l1, l2), (c1, c2), (b1, b2), (r1, r2), (s1, s2));
    }

    // ---------------------------------------------------------------- 部品

    internal static List<byte[]> SplitTab(ReadOnlySpan<byte> text) => Split(text, (byte)'\t');

    internal static List<byte[]> SplitDot(ReadOnlySpan<byte> text) => Split(text, (byte)'.');

    /// <summary>区切り文字で分ける。空の項目も1つに数えるので空の文字列は空の項目1つになる（Rustの<c>split</c>と同じ）。</summary>
    private static List<byte[]> Split(ReadOnlySpan<byte> text, byte separator)
    {
        var list = new List<byte[]>();
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] != separator) continue;
            list.Add(text[start..i].ToArray());
            start = i + 1;
        }
        return list;
    }

    private static int KeyIndex(string[] keys, ReadOnlySpan<byte> key)
    {
        for (var i = 0; i < keys.Length; i++)
        {
            if (keys[i].Length == key.Length && IsAscii(keys[i], key)) return i;
        }
        return -1;
    }

    private static bool IsAscii(string name, ReadOnlySpan<byte> key)
    {
        for (var i = 0; i < name.Length; i++)
        {
            if (key[i] != (byte)name[i]) return false;
        }
        return true;
    }

    /// <summary><c>%XX</c>のエスケープを戻す。<c>%</c>の後ろが16進2桁（大文字も小文字も可）でなければ<c>null</c>。</summary>
    internal static byte[]? Unescape(ReadOnlySpan<byte> value)
    {
        var output = new List<byte>(value.Length);
        for (var i = 0; i < value.Length;)
        {
            if (value[i] != (byte)'%')
            {
                output.Add(value[i]);
                i++;
                continue;
            }
            if (i + 2 >= value.Length) return null;
            var hi = Hex(value[i + 1]);
            var lo = Hex(value[i + 2]);
            if (hi < 0 || lo < 0) return null;
            output.Add((byte)((hi << 4) | lo));
            i += 3;
        }
        return [.. output];
    }

    private static int Hex(byte c) => c switch
    {
        >= (byte)'0' and <= (byte)'9' => c - (byte)'0',
        >= (byte)'A' and <= (byte)'F' => c - (byte)'A' + 10,
        >= (byte)'a' and <= (byte)'f' => c - (byte)'a' + 10,
        _ => -1,
    };

    /// <summary>数字だけの10進数を読む。空・<c>+</c>・空白を含むもの・<paramref name="max"/>を超えるものは失敗にする。</summary>
    private static bool TryDigits(ReadOnlySpan<byte> bytes, ulong max, out ulong value)
    {
        value = 0;
        if (bytes.Length == 0) return false;
        foreach (var c in bytes)
        {
            if (c < (byte)'0' || c > (byte)'9') return false;
            var digit = (ulong)(c - (byte)'0');
            if (value > (ulong.MaxValue - digit) / 10) return false;
            value = value * 10 + digit;
        }
        return value <= max;
    }

    internal static bool TryDigits(byte[] bytes, ulong max, out ulong value) => TryDigits(bytes.AsSpan(), max, out value);

    /// <summary>u32の値か<c>-</c>を読む。<c>-</c>はHiganRToolが読めなかった値なので成功にして<paramref name="value"/>を<c>null</c>にする。</summary>
    internal static bool TryDashU32(byte[] bytes, out long? value)
    {
        value = null;
        if (bytes.AsSpan().SequenceEqual("-"u8)) return true;
        if (!TryDigits(bytes, uint.MaxValue, out var v)) return false;
        value = (long)v;
        return true;
    }

    internal static bool TryDashU64(byte[] bytes, out long? value)
    {
        value = null;
        if (bytes.AsSpan().SequenceEqual("-"u8)) return true;
        // HiganRToolではu64。画面のスコア（内部値 × 10）がlongを超えることはないので超えた値は壊れているとみなす
        if (!TryDigits(bytes, long.MaxValue, out var v)) return false;
        value = (long)v;
        return true;
    }

    /// <summary>名前を読む（UTF-8で32バイトまで）。表示用の無害化はしない。</summary>
    private static bool TryName(byte[] bytes, out string name)
    {
        name = "";
        if (bytes.Length > NameMax) return false;
        try
        {
            name = StrictUtf8.GetString(bytes);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary><c>YYYY-MM-DDTHH:MM:SS</c>の形で暦にある日時か。HiganRToolの<c>Timestamp::from_text</c>と同じ判定。</summary>
    private static bool IsTimestamp(byte[] t)
    {
        if (t.Length != 19) return false;
        if (t[4] != (byte)'-' || t[7] != (byte)'-' || t[10] != (byte)'T' || t[13] != (byte)':' || t[16] != (byte)':')
            return false;
        if (!Num(t, 0, 4, out var year) || !Num(t, 5, 7, out var month) || !Num(t, 8, 10, out var day)
            || !Num(t, 11, 13, out var hour) || !Num(t, 14, 16, out var minute) || !Num(t, 17, 19, out var second))
            return false;
        if (month is < 1 or > 12 || day < 1 || day > DaysInMonth(year, month)) return false;
        return hour <= 23 && minute <= 59 && second <= 59;
    }

    private static bool Num(byte[] t, int from, int to, out int value)
    {
        value = 0;
        for (var i = from; i < to; i++)
        {
            if (t[i] < (byte)'0' || t[i] > (byte)'9') return false;
            value = value * 10 + (t[i] - (byte)'0');
        }
        return true;
    }

    private static int DaysInMonth(int year, int month)
    {
        var leap = (year % 4 == 0 && year % 100 != 0) || year % 400 == 0;
        return month switch
        {
            1 or 3 or 5 or 7 or 8 or 10 or 12 => 31,
            4 or 6 or 9 or 11 => 30,
            2 => leap ? 29 : 28,
            _ => 0,
        };
    }
}
