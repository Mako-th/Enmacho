using System.Security.Cryptography;
using System.Text;

namespace TH09.Update;

/// <summary>更新の目録（Releasesに置く<c>Enmacho-manifest.txt</c>）の署名を検証して読む。</summary>
/// <remarks>
/// 目録は新しいバージョンの番号とzipの大きさ・SHA-256を書いたファイル。UTF-8・LFの4行:
/// 1. <c>Enmacho-manifest 1</c>
/// 2. <c>version 0.2.0</c>
/// 3. <c>file Enmacho-v0.2.0.zip 大きさ SHA-256</c>
/// 4. <c>signature 128桁の16進</c>
/// 署名の対象は1〜3行目の前に<see cref="SignContext"/>を付けたもの。
/// 署名の方式はECDSA P-256 + SHA-256で、値はIEEE P1363形式の64バイト（rとs）。.NET 10の標準ライブラリに単独で使えるEd25519がなく、外部の暗号ライブラリを足さずに済む方式を選んだ。
/// 署名ツール（<c>csharp/tools/update_sign</c>）もこのファイルをビルドに含め、署名する前に同じ関数で形式を検証する。
/// </remarks>
internal static class UpdateManifest
{
    /// <summary>Releasesに置く目録のファイル名。Shellの<c>UpdateNotice.ManifestAssetName</c>と<c>export_dist.py</c>の<c>APP_MANIFEST_NAME</c>とそろえる。</summary>
    public const string AssetName = "Enmacho-manifest.txt";

    /// <summary>zipの名前のうちバージョンの前まで。<c>UpdateNotice.ZipAssetPrefix</c>と<c>export_dist.py</c>の<c>APP_ZIP_PREFIX</c>とそろえる。</summary>
    public const string ZipAssetPrefix = "Enmacho-v";

    /// <summary>目録の1行目。形式の名前と番号。</summary>
    public const string Magic = "Enmacho-manifest 1";

    /// <summary>署名するときに本文の前に付ける文字。同じ鍵で別の用途に付けた署名を目録の署名として使えないようにする。</summary>
    public static ReadOnlySpan<byte> SignContext => "Enmacho update manifest v1\n"u8;

    /// <summary>目録の大きさの上限（バイト）。ネットから届くデータなので上限を決めておく。形式どおりの目録なら300バイト未満。</summary>
    public const int MaxBytes = 4096;

    /// <summary>zipの大きさの上限（バイト）。目録に署名があってもこれを超える大きさは断る。実際のzipは数十MBの想定。</summary>
    public const long MaxZipBytes = 500L * 1024 * 1024;

    /// <summary>公開鍵の16進の桁数（P-256の点のXとYを並べた64バイト）。</summary>
    public const int PublicKeyHexLength = 128;

    /// <summary>署名の16進の桁数（P-256のrとsを並べた64バイト）。</summary>
    public const int SignatureHexLength = 128;

    /// <summary>目録の中身。</summary>
    /// <param name="Version">新しいバージョンの番号。</param>
    /// <param name="ZipName">zipのファイル名。</param>
    /// <param name="ZipSize">zipの大きさ（バイト）。</param>
    /// <param name="ZipSha256">zipのSHA-256（小文字の16進）。</param>
    public sealed record Content(Version Version, string ZipName, long ZipSize, string ZipSha256);

    /// <summary>目録を読んだ結果。失敗なら<see cref="Value"/>が<c>null</c>で<see cref="Error"/>に理由が入る。</summary>
    public sealed record Result(Content? Value, string? Error);

    /// <summary>署名の対象になるバイト列を作る。</summary>
    public static byte[] SigningMessage(ReadOnlySpan<byte> body)
    {
        var m = new byte[SignContext.Length + body.Length];
        SignContext.CopyTo(m);
        body.CopyTo(m.AsSpan(SignContext.Length));
        return m;
    }

    /// <summary>本文に署名の行を足して、配布する目録の全体を作る。<paramref name="body"/>はLFで終わること。</summary>
    public static string Compose(string body, ReadOnlySpan<byte> signature)
        => body + "signature " + Convert.ToHexString(signature).ToLowerInvariant() + "\n";

    /// <summary>目録に書けるzipの名前。バージョンが目録の2行目と違う名前は署名があっても断る。</summary>
    private static string ZipNameFor(Version version) => ZipAssetPrefix + version.ToString(3) + ".zip";

    /// <summary>公開鍵として読める形か。未設定の「UNSET」は<c>false</c>。</summary>
    public static bool IsPublicKeyUsable(string? hex) => TryHex(hex, PublicKeyHexLength / 2, out _);

    /// <summary>目録の全体を受け取り、署名を検証してから本文を読む。</summary>
    /// <remarks>
    /// 失敗したら呼び出し元は更新を中止する。
    /// 公開鍵が未設定のときや署名がないときも失敗にする。検証せずに読む分岐を作ると、偽の目録を受け入れてしまう。
    /// </remarks>
    public static Result Verify(byte[] bytes, string? publicKeyHex)
    {
        if (!TryHex(publicKeyHex, PublicKeyHexLength / 2, out var q))
            return Err("更新の公開鍵が設定されていません（この配布版では自動更新を使用できません）");
        if (bytes.Length > MaxBytes)
            return Err("目録が大きすぎます（" + MaxBytes + "バイトまで）");
        var split = SplitSigned(bytes);
        if (split.Error is not null) return Err(split.Error);

        try
        {
            using var key = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = q![..32], Y = q[32..] },
            });
            bool ok = key.VerifyData(SigningMessage(split.Body), split.Signature, HashAlgorithmName.SHA256,
                                     DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            if (!ok) return Err("目録の署名が一致しません（改ざんされているか、別の鍵で署名されています）");
        }
        catch (CryptographicException ex)
        {
            return Err("公開鍵を使用できません: " + ex.Message);
        }

        string text;
        try { text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(split.Body); }
        catch (ArgumentException) { return Err("目録がUTF-8ではありません"); }
        return ParseBody(text);
    }

    /// <summary>署名の行を除いた本文を読む。署名は検証しない。</summary>
    /// <remarks>署名ツールは形式の違う目録に署名しないよう、署名する前に呼ぶ。</remarks>
    public static Result ParseBody(string text)
    {
        if (!text.EndsWith('\n') || text.Contains('\r')) return Err("目録の本文がLF区切りではありません");
        var lines = text[..^1].Split('\n');
        if (lines.Length != 3) return Err("目録の本文が3行ではありません（" + lines.Length + "行）");
        if (lines[0] != Magic) return Err("1行目が" + Magic + "ではありません（知らない形式の目録）");

        if (!lines[1].StartsWith("version ", StringComparison.Ordinal)) return Err("2行目がversionの行ではありません");
        if (!TryParseVersion(lines[1]["version ".Length..], out var version))
            return Err("versionが「数.数.数」の形ではありません");

        if (!lines[2].StartsWith("file ", StringComparison.Ordinal)) return Err("3行目がfileの行ではありません");
        var parts = lines[2]["file ".Length..].Split(' ');
        if (parts.Length != 3) return Err("fileの行が「file 名前 大きさ SHA-256」の形ではありません");
        if (parts[0] != ZipNameFor(version!)) return Err("目録のzipの名前が" + ZipNameFor(version!) + "ではありません");
        if (!TryParseSize(parts[1], out long size)) return Err("zipの大きさが1以上、上限以下の整数ではありません");
        if (!TryHex(parts[2], 32, out _)) return Err("SHA-256が小文字の16進64文字ではありません");

        return new Result(new Content(version!, parts[0], size, parts[2]), null);
    }

    /// <summary><c>数.数.数</c>の形のバージョンだけを読む。</summary>
    /// <remarks>
    /// 先頭の<c>v</c>・空白・余分な0・プレリリースの表記・4つ目の数があるものは断る。
    /// 必ず3つの数で返すので結果どうしを<c>&gt;</c>で比べられる。<see cref="Version"/>の比較では「0.2.0」が「0.2.0.0」より古いことになるため、数の個数が混ざると正しく比べられない。
    /// </remarks>
    public static bool TryParseVersion(string? text, out Version? version)
    {
        version = null;
        if (text is null) return false;
        var seg = text.Split('.');
        if (seg.Length != 3) return false;
        var n = new int[3];
        for (int i = 0; i < 3; i++)
        {
            string s = seg[i];
            if (s.Length is 0 or > 5 || !s.All(char.IsAsciiDigit) || (s.Length > 1 && s[0] == '0')) return false;
            n[i] = int.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
        }
        version = new Version(n[0], n[1], n[2]);
        return true;
    }

    private static bool TryParseSize(string s, out long size)
    {
        size = 0;
        if (s.Length is 0 or > 12 || !s.All(char.IsAsciiDigit) || s[0] == '0') return false;
        size = long.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
        return size <= MaxZipBytes;
    }

    private readonly record struct Split(byte[] Body, byte[] Signature, string? Error);

    /// <summary>目録を本文と署名に分ける。最後の1行が署名で、その前までが本文。</summary>
    private static Split SplitSigned(byte[] bytes)
    {
        const string noSig = "目録に署名の行がありません（署名のない目録は使用しません）";
        if (bytes.Length == 0 || bytes[^1] != (byte)'\n') return new Split([], [], noSig);
        int lastLf = Array.LastIndexOf(bytes, (byte)'\n', bytes.Length - 2);
        int lineStart = lastLf + 1;
        var line = Encoding.ASCII.GetString(bytes, lineStart, bytes.Length - 1 - lineStart);
        const string prefix = "signature ";
        if (!line.StartsWith(prefix, StringComparison.Ordinal)
            || !TryHex(line[prefix.Length..], SignatureHexLength / 2, out var sig))
            return new Split([], [], noSig);
        return new Split(bytes[..lineStart], sig!, null);
    }

    /// <summary>小文字の16進を<paramref name="byteCount"/>バイトに変換する。桁数が違うときと、大文字など小文字の16進でない文字があるときは変換しない。</summary>
    /// <returns>変換できたかどうか。</returns>
    private static bool TryHex(string? s, int byteCount, out byte[]? bytes)
    {
        bytes = null;
        if (s is null || s.Length != byteCount * 2) return false;
        foreach (char c in s)
            if (!(c is >= '0' and <= '9' || c is >= 'a' and <= 'f')) return false;
        bytes = Convert.FromHexString(s);
        return true;
    }

    private static Result Err(string why) => new(null, why);
}
