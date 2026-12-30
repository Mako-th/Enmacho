using System.Text.Json;

namespace TH09.Replay;

/// <summary>リプレイの末尾に印を書いた外部ツール。両方が印を書いたリプレイもある。</summary>
[Flags]
public enum ReplayTrailerKind
{
    /// <summary>どちらでもない。印がない・末尾を読めない・thpracの印の本文が壊れているものを含む。</summary>
    None = 0,

    /// <summary>HiganRTool（タグ<c>HGRT</c>）。本文が壊れた印と知らないバージョンの印も含む（<see cref="HiganMarkRead.HasMark"/>）。</summary>
    Higan = 1,

    /// <summary>thprac（タグ<c>PRAC</c>で本文がJSONのオブジェクト）。</summary>
    Thprac = 2,
}

/// <summary>リプレイの末尾のUSERチャンクからHiganRToolかthpracが印を書いたリプレイかを見分ける。</summary>
/// <remarks>
/// 走査の対象から外すために使う。thpracの印は本体DBに記録していないので毎回ファイルから読む。
/// thpracの印の本文は<c>{"version":"2.3.1.0","game":"th09","mode":1,"stage":5,...,"score":35000000}</c>の後ろをNULで埋めた形。チャンクの形は<see cref="HiganMark"/>を参照。
/// thpracで練習したプレイをHiganRToolのメニューから保存すると、thpracの印の後にHiganRToolの印が付く。このときは両方を返す。
/// どんなバイト列でも例外を投げない。壊れた1本のために登録や対象選びを止めないため。
/// </remarks>
public static class ReplayTrailer
{
    private static ReadOnlySpan<byte> PracTag => "PRAC"u8;

    /// <summary>ファイルを読んで種類を返す。読めなければ<see cref="ReplayTrailerKind.None"/>。</summary>
    public static ReplayTrailerKind OfFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            return Of(File.ReadAllBytes(path));
        }
        catch (Exception)   // ファイルがない・使用中・権限がない。対象選びは止めない
        {
            return ReplayTrailerKind.None;
        }
    }

    /// <summary>バイト列から種類を返す。</summary>
    public static ReplayTrailerKind Of(ReadOnlySpan<byte> file)
    {
        if (HiganMark.ParseLayout(file, out var chunks) is not null) return ReplayTrailerKind.None;
        var kind = HiganMark.Read(file).HasMark ? ReplayTrailerKind.Higan : ReplayTrailerKind.None;
        foreach (var (offset, length) in chunks)
        {
            if (!file.Slice(offset + 8, 4).SequenceEqual(PracTag)) continue;
            if (IsJsonObject(file.Slice(offset + HiganMark.UserHeaderLen,
                                        length - HiganMark.UserHeaderLen)))
                return kind | ReplayTrailerKind.Thprac;
        }
        return kind;
    }

    /// <summary>本文（最初のNULまで）がJSONのオブジェクトか。</summary>
    private static bool IsJsonObject(ReadOnlySpan<byte> body)
    {
        var nul = body.IndexOf((byte)0);
        var text = nul >= 0 ? body[..nul] : body;
        if (text.Length == 0 || text[0] != (byte)'{') return false;
        try
        {
            var reader = new Utf8JsonReader(text);
            return JsonDocument.TryParseValue(ref reader, out var doc) && Dispose(doc);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary><paramref name="doc"/>を閉じて中身がオブジェクトだったかを返す。</summary>
    private static bool Dispose(JsonDocument? doc)
    {
        if (doc is null) return false;
        var isObject = doc.RootElement.ValueKind == JsonValueKind.Object;
        doc.Dispose();
        return isObject;
    }
}
