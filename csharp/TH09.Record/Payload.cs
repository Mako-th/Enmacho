using System.Globalization;
using System.Text;

namespace TH09.Record;

/// <summary><c>events.payload_json</c>に入れるJSONを組み立てる。鍵は足した順に並ぶ。</summary>
/// <remarks>
/// 小数は必ず<see cref="AddFloat"/>で足す。JSONでは3.0を<c>3</c>と書くと整数として読まれるため。
/// 型ごとにメソッドを分け、<c>object</c>では受け取らない。<c>long</c>が<c>double</c>に変わってもコンパイルエラーにならないため。
/// <c>Add</c>は同じ鍵が既にあっても調べずに足す。値を置き換えるときは<c>Set</c>を使う。
/// </remarks>
public sealed class Payload
{
    private readonly List<KeyValuePair<string, string>> _items = [];

    public int Count => _items.Count;

    /// <summary>鍵<c>side</c>の値。<c>events.side</c>列に入れる。鍵がないか値が<c>null</c>（<c>ROUND_COMPLETED</c>の引き分け）なら<c>null</c>。</summary>
    public long? Side
    {
        get
        {
            var at = _items.FindIndex(kv => kv.Key == "side");
            if (at < 0) return null;
            var text = _items[at].Value;
            return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
        }
    }

    public Payload Add(string key, long value) => Put(key, value.ToString(CultureInfo.InvariantCulture));

    public Payload Add(string key, long? value) =>
        value is null ? Put(key, "null") : Add(key, value.Value);

    public Payload Add(string key, bool value) => Put(key, value ? "true" : "false");

    public Payload Add(string key, string? value) =>
        Put(key, value is null ? "null" : JsonString(value));

    /// <summary>小数を足す。整数と同じ値でも小数点か指数を付ける。</summary>
    public Payload AddFloat(string key, double value) => Put(key, FloatText(value));

    public Payload AddStrings(string key, IEnumerable<string> values) =>
        Put(key, "[" + string.Join(",", values.Select(JsonString)) + "]");

    /// <summary>空の配列を足す。値がまだなくても鍵だけは書いておく（<c>candidates</c>）。</summary>
    public Payload AddEmptyArray(string key) => Put(key, "[]");

    /// <summary>鍵が既にあれば値を置き換える。なければ末尾に足す。</summary>
    public Payload Set(string key, long value) => Replace(key, value.ToString(CultureInfo.InvariantCulture));

    public Payload Set(string key, long? value) =>
        value is null ? Replace(key, "null") : Set(key, value.Value);

    public Payload Set(string key, string? value) =>
        Replace(key, value is null ? "null" : JsonString(value));

    public Payload Set(string key, bool value) => Replace(key, value ? "true" : "false");

    public Payload Clone()
    {
        var copy = new Payload();
        copy._items.AddRange(_items);
        return copy;
    }

    public bool Has(string key) => _items.Any(kv => kv.Key == key);

    /// <summary>空白なしのJSONにする。日本語はエスケープしない。</summary>
    public string ToJson()
    {
        var sb = new StringBuilder("{");
        for (var i = 0; i < _items.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(JsonString(_items[i].Key)).Append(':').Append(_items[i].Value);
        }
        return sb.Append('}').ToString();
    }

    private Payload Put(string key, string json)
    {
        _items.Add(new KeyValuePair<string, string>(key, json));
        return this;
    }

    private Payload Replace(string key, string json)
    {
        var at = _items.FindIndex(kv => kv.Key == key);
        if (at < 0) return Put(key, json);
        _items[at] = new KeyValuePair<string, string>(key, json);
        return this;
    }

    /// <summary>小数をJSONの数値にする。読み戻すと同じ値になる最短の表記を使う。小数点も指数もなければ<c>.0</c>を付ける。</summary>
    /// <remarks><c>NaN</c>と無限大はJSONの規格では書けないのでPythonの<c>json</c>と同じ表記にする。本来は出ない値。</remarks>
    internal static string FloatText(double v)
    {
        if (double.IsNaN(v)) return "NaN";
        if (double.IsPositiveInfinity(v)) return "Infinity";
        if (double.IsNegativeInfinity(v)) return "-Infinity";
        var s = v.ToString("R", CultureInfo.InvariantCulture);
        return s.Contains('.') || s.Contains('e') || s.Contains('E') ? s : s + ".0";
    }

    /// <summary>文字列をJSONの文字列にする。エスケープするのはJSONで必ず要る文字（<c>"</c>・<c>\</c>・制御文字）だけ。</summary>
    internal static string JsonString(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (var ch in s)
        {
            switch (ch)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(ch);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }
}
