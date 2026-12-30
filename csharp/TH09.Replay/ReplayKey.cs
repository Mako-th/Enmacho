using System.Security.Cryptography;

namespace TH09.Replay;

/// <summary>リプレイを見分ける鍵（<c>replays.sha256</c>）を計算する。</summary>
/// <remarks>鍵はファイル全体のSHA-256（16進の小文字）。登録・Replay保存監視・未登録の数え上げ・除外の照合が同じ鍵で比べるのでどこでもこの計算を使う。</remarks>
public static class ReplayKey
{
    /// <summary>ファイルを読んで鍵を計算する。読めなければ例外を投げる。1本ごとの失敗は呼ぶ側が処理する。</summary>
    /// <remarks>ゲームやHiganRToolが書き込みで開いているファイルも読めるように<c>FileShare.ReadWrite</c>で開く。</remarks>
    public static string Sha256HexOfFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                                          1 << 16, FileOptions.SequentialScan);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Sha256Hex(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
    }

    /// <summary>バイト列から鍵（小文字16進）を返す。</summary>
    public static string Sha256Hex(ReadOnlySpan<byte> file) => Convert.ToHexStringLower(SHA256.HashData(file));
}
