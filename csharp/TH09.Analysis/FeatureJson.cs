using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace TH09.Analysis;

/// <summary>本体DBの<c>hit_window_features</c>の<c>json</c>列を整数と小数の書き方を区別したまま読む。</summary>
/// <remarks>
/// 読んだ値は検査の期待値と文字列で比べる。数値に直すと<c>charge: 0.0</c>と<c>0</c>が同じになり、書き方の違いに気づけない。そのため数はJSONに書かれた文字列のまま持つ。
/// 値がオブジェクトか配列なら例外にする。出力の形式が入れ子を表せず、今の記録にも入れ子はない。
/// </remarks>
public static class FeatureJson
{
    public enum Kind { Null, Bool, Int, Float, String }

    /// <summary>JSONの値1つ。同じ数でも<c>0</c>と<c>0.0</c>は種類が違う。</summary>
    public readonly struct Value
    {
        public Kind Kind { get; }
        private readonly bool _bool;
        private readonly string _text;      // Int / Float / Stringの中身。数はJSONに書かれた文字列のまま

        private Value(Kind kind, bool b, string text) { Kind = kind; _bool = b; _text = text; }

        public static readonly Value Null = new(Kind.Null, false, "");
        public static Value Bool(bool v) => new(Kind.Bool, v, "");
        public static Value Int(string literal) => new(Kind.Int, false, literal);
        public static Value Float(string literal) => new(Kind.Float, false, literal);
        public static Value Str(string v) => new(Kind.String, false, v);

        /// <summary>出力の種類の欄と値の欄に入れる文字列。</summary>
        public (string Type, string Text) Cells() => Kind switch
        {
            Kind.Null => ("null", ""),
            Kind.Bool => ("bool", _bool ? "true" : "false"),
            // 整数に直してから文字列にするので-0は0になる。longに入らない整数はBigIntegerで読む
            Kind.Int => ("i", NormalizeInt(_text)),
            // 小数は64ビットの中身を16進16桁で書く。検査の期待値も同じ形
            Kind.Float => ("f64", BitConverter.DoubleToInt64Bits(ParseDouble(_text))
                                              .ToString("x16", CultureInfo.InvariantCulture)),
            Kind.String => ("s", Escape(_text)),
            _ => throw new InvalidOperationException("知らない値の種類: " + Kind),
        };

        private static string NormalizeInt(string literal) =>
            long.TryParse(literal, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)
                ? n.ToString(CultureInfo.InvariantCulture)
                : BigInteger.Parse(literal, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)
                            .ToString(CultureInfo.InvariantCulture);

        private static double ParseDouble(string literal) =>
            double.Parse(literal, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    /// <summary>タブ区切りの1つの欄に入れられるよう、<c>\</c>・タブ・CR・LFだけを置き換える。</summary>
    public static string Escape(string text)
    {
        if (text.AsSpan().IndexOfAny('\\', '\t', '\r') < 0 && !text.Contains('\n')) return text;
        var sb = new StringBuilder(text.Length + 8);
        foreach (var ch in text)
        {
            switch (ch)
            {
                case '\\': sb.Append("\\\\"); break;
                case '\t': sb.Append("\\t"); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                default: sb.Append(ch); break;
            }
        }
        return sb.ToString();
    }

    /// <summary>入れ子のないJSONオブジェクトを読む。</summary>
    /// <remarks><paramref name="json"/>が<c>null</c>か空なら<c>{}</c>とみなす。同じ鍵が2つあれば後の値を使う。<paramref name="where"/>は例外の文に入れる場所の説明。</remarks>
    public static Dictionary<string, Value> Parse(string? json, string where)
    {
        var text = string.IsNullOrEmpty(json) ? "{}" : json;
        var bytes = Encoding.UTF8.GetBytes(text);
        var reader = new Utf8JsonReader(bytes, isFinalBlock: true, state: default);
        var outMap = new Dictionary<string, Value>(StringComparer.Ordinal);

        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            throw new InvalidDataException($"特徴量のJSONがオブジェクトではありません: {where}");

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject) break;
            if (reader.TokenType != JsonTokenType.PropertyName)
                throw new InvalidDataException($"鍵が来るはずの所に{reader.TokenType}: {where}");
            var key = reader.GetString()!;
            if (!reader.Read()) throw new InvalidDataException($"値が途中で切れています: {where} key={key}");
            outMap[key] = ReadValue(ref reader, where, key);
        }
        return outMap;
    }

    private static Value ReadValue(ref Utf8JsonReader reader, string where, string key)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null: return Value.Null;
            case JsonTokenType.True: return Value.Bool(true);
            case JsonTokenType.False: return Value.Bool(false);
            case JsonTokenType.String: return Value.Str(reader.GetString()!);
            case JsonTokenType.Number:
            {
                // 小数点か指数があれば小数とみなす。数値に直すと区別できないので書かれた文字列で調べる
                ReadOnlySpan<byte> raw = reader.HasValueSequence
                    ? System.Buffers.BuffersExtensions.ToArray(reader.ValueSequence)
                    : reader.ValueSpan;
                var literal = Encoding.UTF8.GetString(raw);
                bool isFloat = raw.IndexOfAny((byte)'.', (byte)'e', (byte)'E') >= 0;
                return isFloat ? Value.Float(literal) : Value.Int(literal);
            }
            case JsonTokenType.StartObject:
            case JsonTokenType.StartArray:
                throw new InvalidDataException(
                    $"この形式は入れ子の値を出力できない: {where} key={key} ({reader.TokenType})");
            default:
                throw new InvalidDataException($"知らないJSONの種類{reader.TokenType}: {where} key={key}");
        }
    }

    /// <summary>鍵を文字コードの順に並べる。カルチャに合わせた順では<c>_</c>の位置が変わり、検査の期待値と順番が合わなくなる。</summary>
    public static List<string> SortedKeys(Dictionary<string, Value> map)
    {
        var keys = new List<string>(map.Keys);
        keys.Sort(StringComparer.Ordinal);
        return keys;
    }
}
