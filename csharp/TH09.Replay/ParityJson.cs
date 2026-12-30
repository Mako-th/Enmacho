using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TH09.Replay;

/// <summary>復号の結果を<see cref="ParityCompare"/>で比べるためのJSONLに書く。1行 = リプレイ1本。</summary>
/// <remarks>
/// 鍵は基準の実装の出力と同じにする。復号に成功したときと失敗したときで鍵が違う。いつも全部の鍵を書くと片方だけが失敗しても鍵の有無の違いとして見つけられない。
/// <c>JsonSerializer</c>はリフレクションに頼りAOTで動かないので<c>Utf8JsonWriter</c>で書く。
/// </remarks>
public static class ParityJson
{
    /// <summary>復号するリプレイの一覧（1行 = 1つのパス）を読む。空行と<c>#</c>で始まる行は飛ばす。</summary>
    /// <remarks>2つの実装で同じ一覧のファイルを使う。それぞれがフォルダを列挙すると対象がずれるため。</remarks>
    public static List<string> ReadCorpus(string path)
    {
        var list = new List<string>();
        foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
        {
            var line = raw.TrimEnd('\r', '\n');
            if (line.Length == 0 || line[0] == '#') continue;
            list.Add(line);
        }
        return list;
    }

    /// <summary>ファイルのSHA-256（16進の小文字）。読めなければ<c>null</c>。2つの実装が同じ中身のファイルを読んだことをチェックするために書く。</summary>
    public static string? Sha256Hex(string path)
    {
        try
        {
            return Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
        }
        catch (Exception)   // ファイルがない・権限がない・フォルダだった
        {
            return null;
        }
    }

    /// <summary>復号後のバイト列（<see cref="ReplayDecode.DecodeBytes"/>の結果）のSHA-256（16進の小文字）。復号に失敗したら<c>null</c>。</summary>
    /// <remarks><c>result</c>に出るのは名前や面の記録など一部の値だけなので復号した全体が同じかをこのハッシュで比べる。</remarks>
    public static string? DecodedSha256Hex(string path)
    {
        try
        {
            return Convert.ToHexStringLower(SHA256.HashData(ReplayDecode.DecodeBytes(File.ReadAllBytes(path))));
        }
        catch (Exception)   // 読めないか壊れている。失敗したかどうかはstatusで比べる
        {
            return null;
        }
    }

    /// <summary>一覧のリプレイを全部復号してJSONLに書く。戻り値は本数。</summary>
    public static int Dump(IReadOnlyList<string> corpus, string outPath)
    {
        using var stream = File.Create(outPath);
        // ASCII以外もエスケープせずに書く。基準側（json.dumps）はエスケープするが比べるときに戻すので差にならない
        var opts = new JsonWriterOptions { Indented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        using var w = new Utf8JsonWriter(stream, opts);
        foreach (var path in corpus)
        {
            var result = ReplayDecode.DecodeReplay(path);
            WriteRecord(w, path, Sha256Hex(path), DecodedSha256Hex(path), result);
            stream.WriteByte((byte)'\n');                    // WriteRecordがFlushしてあるので改行はJSONの後ろに入る
            w.Reset();                                       // 次の行も独立したJSONとして書けるようにする
        }
        return corpus.Count;
    }

    public static void WriteRecord(Utf8JsonWriter w, string path, string? sha256, string? decodedSha256, ReplayResult r)
    {
        w.WriteStartObject();
        w.WriteString("path", path);
        if (sha256 is null) w.WriteNull("sha256"); else w.WriteString("sha256", sha256);
        if (decodedSha256 is null) w.WriteNull("decoded_sha256"); else w.WriteString("decoded_sha256", decodedSha256);
        w.WritePropertyName("result");
        WriteResult(w, r);
        w.WriteEndObject();
        w.Flush();
    }

    public static void WriteResult(Utf8JsonWriter w, ReplayResult r)
    {
        w.WriteStartObject();
        w.WriteString("status", r.Status);
        w.WritePropertyName("stages");
        w.WriteStartArray();
        foreach (var s in r.Stages)
        {
            w.WriteStartObject();
            w.WriteNumber("index", s.Index);
            WriteNullableNumber(w, "score", s.Score);
            WriteNullableNumber(w, "shot", s.Shot);
            w.WriteBoolean("ai", s.Ai);
            w.WriteNumber("lives", s.Lives);
            w.WriteNumber("pair", s.Pair);
            WriteNullableNumber(w, "rng_seed", s.RngSeed);
            WriteNullableNumber(w, "field_id", s.FieldId);
            WriteNullableNumber(w, "opponent", s.Opponent);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        if (r.Decoded)
        {
            w.WriteString("name", r.Name);
            w.WriteString("date", r.Date);
            WriteNullableNumber(w, "difficulty", r.Difficulty);
            WriteNullableNumber(w, "mode", r.Mode);
            WriteNullableNumber(w, "p1_char", r.P1Char);
            WriteNullableNumber(w, "p2_char", r.P2Char);
            WriteNullableString(w, "p1_name", r.P1Name);
            WriteNullableString(w, "p2_name", r.P2Name);
        }
        else
        {
            // 値は比べないが失敗したことが分かるように鍵は必ず書く
            w.WriteString("error", r.Error ?? "");
        }
        w.WriteEndObject();
    }

    private static void WriteNullableNumber(Utf8JsonWriter w, string name, long? v)
    {
        if (v is null) w.WriteNull(name); else w.WriteNumber(name, v.Value);
    }

    private static void WriteNullableString(Utf8JsonWriter w, string name, string? v)
    {
        if (v is null) w.WriteNull(name); else w.WriteString(name, v);
    }

    /// <summary>1本の結果をJSONの文字列にする。<c>--decode</c>の表示に使う。</summary>
    public static string ResultToJson(ReplayResult r)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            WriteResult(w, r);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
