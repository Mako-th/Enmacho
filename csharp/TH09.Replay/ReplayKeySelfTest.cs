using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace TH09.Replay;

/// <summary><see cref="ReplayKey"/>の検査（<c>th09_replay --selftest</c>の一部）。登録まで通す検査は<c>csharp/tools/test_replay_key.py</c>にある。</summary>
/// <remarks>
/// 期待値は<see cref="ReplayKey"/>を使わず、ファイル全体を<c>SHA256.HashData</c>に渡して作る。
/// 検査用のリプレイには平文の部分（<c>T9RP</c>のヘッダとUSERチャンクの並び）だけを入れる。
/// </remarks>
internal static class ReplayKeySelfTest
{
    private static int _failures;

    private static void Check(bool cond, string msg)
    {
        Console.WriteLine((cond ? "  ok   " : "  FAIL ") + msg);
        if (!cond) _failures++;
    }

    private const int CompSize = 0xC0 + 400;

    private static byte[] Chunk(string body, byte[] tag)
    {
        var bytes = Encoding.Latin1.GetBytes(body + "\0");
        var total = (12 + bytes.Length + 3) & ~3;
        var chunk = new byte[total];
        "USER"u8.CopyTo(chunk);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(4), (uint)total);
        tag.CopyTo(chunk, 8);
        bytes.CopyTo(chunk.AsSpan(12));
        return chunk;
    }

    private static byte[] Game(string body = "game") => Chunk(body, [0, 0, 0, 0]);
    private static byte[] Higan(string body = "HIGANR\t1") => Chunk(body, "HGRT"u8.ToArray());
    private static byte[] Prac(string body = "{}") => Chunk(body, "PRAC"u8.ToArray());

    private static byte[] Build(params byte[][] chunks)
    {
        var head = new byte[CompSize];
        "T9RP"u8.CopyTo(head);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(12), CompSize);
        return [.. head, .. chunks.SelectMany(c => c)];
    }

    private static string Whole(byte[] file) => Convert.ToHexStringLower(SHA256.HashData(file));

    private static string KeyOrThrown(byte[] file)
    {
        try { return ReplayKey.Sha256Hex(file); }
        catch (Exception e) { return "例外:" + e.GetType().Name; }
    }

    private static void IsWhole(string label, byte[] file)
    {
        var key = KeyOrThrown(file);
        Check(key == Whole(file), label + (key == Whole(file) ? "" : $"（鍵{key[..Math.Min(12, key.Length)]} / 全体{Whole(file)[..12]}）"));
    }

    public static int Run()
    {
        _failures = 0;
        Console.WriteLine("\n=== ReplayKey（replays.sha256の鍵）===");

        // どんなチャンクが付いていても除かずにファイル全体のハッシュを鍵にする
        IsWhole("USERがゲームの1つだけ: 全体のハッシュ", Build(Game()));
        IsWhole("ゲーム ＋ HGRT: 全体のハッシュ", Build(Game(), Higan()));
        IsWhole("ゲーム ＋ PRAC: 全体のハッシュ", Build(Game(), Prac()));
        IsWhole("USERチャンクが無い（comp_sizeが末尾）: 全体のハッシュ", Build());
        IsWhole("末尾に足したチャンク（タグENMA）も除かない", Build(Game(), Chunk("Enmacho\t1", "ENMA"u8.ToArray())));
        IsWhole("チャンクの並びがファイルの終わりに合わない: 全体のハッシュ", [.. Build(Game(), Higan()), 1, 2, 3]);
        IsWhole("0バイト: 全体のハッシュ", []);
        IsWhole("1バイト: 全体のハッシュ", [0x54]);

        var a = Build(Game("a"), Higan());
        var b = Build(Game("b"), Higan());
        Check(KeyOrThrown(a) != KeyOrThrown(b), "中身が1バイトでも違えば鍵が違う");

        // ファイルから読んでもバイト列から計算した鍵と同じになる。ほかのプロセスが書き込みで開いていても読める
        var dir = Path.Combine(Path.GetTempPath(), "th09_replaykey_selftest_" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "a.rpy");
            File.WriteAllBytes(path, a);
            Check(ReplayKey.Sha256HexOfFile(path) == Whole(a), "ファイルから読んだ鍵は、ファイル全体のハッシュと同じ");
            using var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
            Check(ReplayKey.Sha256HexOfFile(path) == Whole(a), "書き込みで開かれているファイルも読める（FileShare.ReadWrite）");
        }
        finally
        {
            Directory.Delete(dir, true);
        }

        // ---- 壊したバイト列でも例外が出ない
        var rnd = new Random(20261115);
        var threw = 0;
        for (var i = 0; i < 2000; i++)
        {
            var bytes = (byte[])a.Clone();
            bytes[rnd.Next(bytes.Length)] = (byte)rnd.Next(256);
            if (rnd.Next(5) == 0) bytes = bytes[..rnd.Next(bytes.Length)];
            try { ReplayKey.Sha256Hex(bytes); }
            catch (Exception) { threw++; }
        }
        Check(threw == 0, $"壊したバイト列2千本で例外が出ない（出た{threw}本）");

        return _failures;
    }
}
