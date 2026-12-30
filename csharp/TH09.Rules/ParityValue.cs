using System.Globalization;
using System.Text;

namespace TH09.Rules;

/// <summary>SQLiteの値を文字列（トークン）にする。2つのDBの中身を行ごとに比べるために使う。</summary>
/// <remarks>
/// 先頭の文字で型を分ける。
/// <c>~</c> = NULL / <c>i:</c> = 整数 / <c>f:</c> = 小数 / <c>s:</c> = 文字列 / <c>b:</c> = バイト列 / <c>j:</c> = JSON / <c>j!:</c> = JSONとして読めない文字列
/// 小数は10進ではなくビット列で書く。10進は最後の桁が実装の丸め方で変わることがあり、値の違いか書式の違いかを区別できないため。
/// 形式を変えると保存してある期待値と一致しなくなる。変えるときは<c>ParitySpec.FormatVersion</c>を上げて期待値を作り直す。
/// </remarks>
public static class ParityValue
{
    /// <summary>SQLiteの<c>typeof()</c>が返す型の名前。</summary>
    /// <remarks>SQLiteでは<c>INTEGER</c>の列にも小数が入ることがある。列の宣言ではなく入っている値の型を使う。</remarks>
    public const string TypeNull = "null";

    public const string TypeInteger = "integer";

    public const string TypeReal = "real";

    public const string TypeText = "text";

    public const string TypeBlob = "blob";

    public const string NullToken = "~";

    /// <summary>小数をIEEE 754のビット列（ビッグエンディアンの16進16桁）で書く。</summary>
    public static string FloatToken(double v)
    {
        var bits = BitConverter.DoubleToInt64Bits(v);
        var buf = new byte[8];
        for (var i = 0; i < 8; i++) buf[i] = (byte)(bits >> ((7 - i) * 8));
        return "f:" + Convert.ToHexStringLower(buf);
    }

    /// <summary>トークンの区切りのタブと改行をエスケープする。</summary>
    public static string EscapeText(string s) =>
        s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");

    public static string IntToken(long v) => "i:" + v.ToString(CultureInfo.InvariantCulture);

    public static string StringToken(string v) => "s:" + EscapeText(v);

    public static string BlobToken(byte[] v) => "b:" + Convert.ToHexStringLower(v);

    /// <summary>パスのファイル名だけをトークンにする。フォルダが違う環境どうしでも比べられるようにするため。</summary>
    public static string BasenameToken(string? v)
    {
        if (v is null) return NullToken;
        var s = v.Replace('\\', '/');
        var i = s.LastIndexOf('/');
        return "s:" + EscapeText(i < 0 ? s : s[(i + 1)..]);
    }

    /// <summary>ISO 8601の時刻から秒の小数部分だけを取り除いてトークンにする（<c>2025-10-30T20:38:15.133879+09:00</c> → <c>2025-10-30T20:38:15+09:00</c>）。</summary>
    public static string TruncateSecondsToken(string? v)
    {
        if (v is null) return NullToken;
        var i = v.IndexOf('.', StringComparison.Ordinal);
        if (i < 0) return "s:" + EscapeText(v);
        var j = i + 1;
        while (j < v.Length && char.IsAsciiDigit(v[j])) j++;
        return "s:" + EscapeText(v[..i] + v[j..]);
    }

    /// <summary>JSONを書式の違いに左右されない形のトークンにする。読めなければ<c>j!:</c>を付けて元の文字列をそのまま出す。</summary>
    public static string CanonJsonToken(string? text)
    {
        if (text is null) return NullToken;
        return CanonJson.TryParse(text, out var node)
            ? "j:" + EscapeText(CanonJson.Canon(node))
            : "j!:" + EscapeText(text);
    }

    /// <summary>値を型に応じたトークンにする。</summary>
    /// <param name="sqliteType"><c>typeof()</c>が返した型の名前。</param>
    /// <param name="value"><c>null</c> / <c>long</c> / <c>double</c> / <c>string</c> / <c>byte[]</c>のどれか。</param>
    public static string ValueToken(string sqliteType, object? value)
    {
        if (value is null || sqliteType == TypeNull) return NullToken;
        return sqliteType switch
        {
            TypeInteger => IntToken((long)value),
            TypeReal => FloatToken((double)value),
            TypeBlob => BlobToken((byte[])value),
            _ => StringToken((string)value),
        };
    }

    /// <summary>自動採番のidを順位に置き換えるときの鍵。型も含むので整数の1と文字列の"1"は別の鍵になる。</summary>
    public static string RankKey(string sqliteType, object? value) => ValueToken(sqliteType, value);

    /// <summary>1行ぶんのトークンをタブでつなぐ。</summary>
    public static string JoinRow(string head, IEnumerable<string> tokens)
    {
        var sb = new StringBuilder(head);
        foreach (var t in tokens) { sb.Append('\t'); sb.Append(t); }
        return sb.ToString();
    }
}
