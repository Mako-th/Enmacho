using System.Text;

namespace TH09.Settings;

/// <summary><see cref="IniDocument"/>の1つの鍵の書き換え。<see cref="Value"/>が<c>null</c>なら鍵の行を消す。</summary>
public readonly record struct IniEdit(string Section, string Key, string? Value)
{
    public static IniEdit Set(string section, string key, string value) => new(section, key, value);

    public static IniEdit Remove(string section, string key) => new(section, key, null);

    /// <summary>書けない形なら理由を返す。読み直したときに同じ節・鍵・値になる形だけを認める。</summary>
    public string? Validate()
    {
        if (Section.Length == 0 || HasEdgeSpace(Section) || HasControl(Section) || Section.Contains(']'))
            return "節の名前が書けない形です: " + Section;
        if (Key.Length == 0 || HasEdgeSpace(Key) || HasControl(Key) || Key.Contains('=')
            || Key[0] is ';' or '#' or '[')
            return "鍵の名前が書けない形です: " + Key;
        if (Value is null) return null;
        // 前後の空白は読むときに削られる。改行があると続きが別の行になる
        if (HasEdgeSpace(Value)) return "値の前後に空白があります";
        if (HasControl(Value)) return "値に制御文字（改行・タブなど）があります";
        return null;
    }

    private static bool HasEdgeSpace(string s) =>
        s.Length > 0 && (char.IsWhiteSpace(s[0]) || char.IsWhiteSpace(s[^1]));

    private static bool HasControl(string s) => s.Any(char.IsControl);
}

/// <summary><see cref="IniDocument.Apply"/>の結果。</summary>
/// <param name="Changed">文書が変わったか。</param>
/// <param name="Refused">行わなかった書き換えと理由。ほかの書き換えは済んでいる。</param>
/// <param name="Error">書けない形の書き換えがあったときの理由。1件も書き換えていない。</param>
public sealed record IniApplyResult(bool Changed, IReadOnlyList<string> Refused, string? Error);

/// <summary>iniの内容を行の並びで持つ。書き換えた行以外は元と同じバイト列で書き戻せる。ファイルは読み書きしない。</summary>
/// <remarks>
/// 行頭の<c>;</c>と<c>#</c>だけがコメント（前に空白があってもよい）。行の途中の<c>;</c>は値の一部になる。
/// 節と鍵は大文字と小文字を区別しない。同じ節に同じ鍵が2回あれば最初の行を使い、<see cref="Warnings"/>に入れる。
/// 読めない行（<c>=</c>がない・鍵が空・節の名前が閉じていない）もそのまま残す。
/// 閉じていない節の行から次の節の行までにある鍵は、どの節の鍵か分からないので使わない。
/// </remarks>
public sealed class IniDocument
{
    private enum Kind { Blank, Comment, Header, BadHeader, Key, Unreadable }

    private sealed class Line(string text, string eol)
    {
        public string Text = text;
        public string Eol = eol;
        public Kind Kind;
        /// <summary>節の行なら節の名前。鍵の行なら鍵の名前。</summary>
        public string Name = "";
        /// <summary>鍵の行が属する節。最初の節より前なら空文字。閉じていない節の下なら<c>null</c>。</summary>
        public string? Section;
    }

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];
    private const string DefaultEol = "\r\n";

    private readonly List<Line> _lines = [];
    private readonly List<string> _warnings = [];

    private IniDocument(bool bom) => HasBom = bom;

    public static IniDocument Empty() => new(false);

    /// <summary>UTF-8として読む。UTF-8でなければ<c>null</c>を返す。読み違えた文字を書き戻してファイルを壊さないため。</summary>
    public static IniDocument? Parse(ReadOnlySpan<byte> bytes)
    {
        var bom = bytes.StartsWith(Bom);
        string text;
        try { text = StrictUtf8.GetString(bom ? bytes[Bom.Length..] : bytes); }
        catch (DecoderFallbackException) { return null; }

        var doc = new IniDocument(bom);
        var pos = 0;
        while (pos < text.Length)
        {
            var nl = text.IndexOf('\n', pos);
            if (nl < 0)
            {
                doc._lines.Add(new Line(text[pos..], ""));
                break;
            }
            var crlf = nl > pos && text[nl - 1] == '\r';
            doc._lines.Add(new Line(text[pos..(crlf ? nl - 1 : nl)], crlf ? "\r\n" : "\n"));
            pos = nl + 1;
        }
        doc.Reindex();
        return doc;
    }

    public bool HasBom { get; }

    /// <summary>最初に出てくる改行コード。1つもなければCRLF。前の行に改行がないときに足す行で使う。</summary>
    public string DominantEol => _lines.Select(l => l.Eol).FirstOrDefault(e => e.Length > 0) ?? DefaultEol;

    /// <summary>重複した鍵の警告。</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    public int LineCount => _lines.Count;
    public int KeyCount => _lines.Count(l => l.Kind == Kind.Key);
    public int HeaderCount => _lines.Count(l => l.Kind == Kind.Header);
    public int CommentCount => _lines.Count(l => l.Kind == Kind.Comment);
    public int BlankCount => _lines.Count(l => l.Kind == Kind.Blank);
    /// <summary>読めない行の数。閉じていない節の行も含む。</summary>
    public int UnreadableCount => _lines.Count(l => l.Kind is Kind.Unreadable or Kind.BadHeader);
    /// <summary>閉じていない節の下にあり、どの節にも属さない鍵の行の数。</summary>
    public int OrphanKeyCount => _lines.Count(l => l.Kind == Kind.Key && l.Section is null);

    public byte[] ToBytes()
    {
        var sb = new StringBuilder();
        foreach (var l in _lines) sb.Append(l.Text).Append(l.Eol);
        var body = StrictUtf8.GetBytes(sb.ToString());
        if (!HasBom) return body;
        var all = new byte[Bom.Length + body.Length];
        Bom.CopyTo(all, 0);
        body.CopyTo(all, Bom.Length);
        return all;
    }

    public bool TryGet(string section, string key, out string value)
    {
        var i = Find(section, key);
        value = i < 0 ? "" : ValueOf(_lines[i]);
        return i >= 0;
    }

    /// <summary>鍵と値をファイルに書かれている順に返す。重複した鍵は最初の行だけを返す。閉じていない節の下の鍵は返さない。</summary>
    public IEnumerable<(string Section, string Key, string Value)> Entries()
    {
        var seen = new HashSet<(string, string)>();
        var section = "";
        foreach (var l in _lines)
        {
            if (l.Kind == Kind.Header) section = l.Name;
            if (l.Kind != Kind.Key || l.Section is null) continue;
            if (seen.Add((l.Section.ToUpperInvariant(), l.Name.ToUpperInvariant())))
                yield return (section, l.Name, ValueOf(l));
        }
    }

    /// <summary>書き換えを順に行う。書けない形が1件でもあれば1件も行わない。</summary>
    public IniApplyResult Apply(IReadOnlyList<IniEdit> edits)
    {
        foreach (var e in edits)
        {
            var bad = e.Validate();
            if (bad is not null) return new IniApplyResult(false, [], bad);
        }
        var before = ToBytes();
        var refused = new List<string>();
        foreach (var e in edits)
        {
            if (e.Value is null) Remove(e, refused);
            else Set(e.Section, e.Key, e.Value);
            Reindex();
        }
        return new IniApplyResult(!before.AsSpan().SequenceEqual(ToBytes()), refused, null);
    }

    private void Set(string section, string key, string value)
    {
        var i = Find(section, key);
        if (i >= 0)
        {
            var l = _lines[i];
            var (vs, ve) = ValueSpan(l.Text);
            l.Text = string.Concat(l.Text.AsSpan(0, vs), value, l.Text.AsSpan(ve));
            return;
        }
        var text = key + " = " + value;
        var at = LastKeyOf(section);
        if (at >= 0) { InsertAfter(at, text); return; }
        var header = _lines.FindIndex(l => l.Kind == Kind.Header
                                           && string.Equals(l.Name, section, StringComparison.OrdinalIgnoreCase));
        if (header >= 0) { InsertAfter(header, text); return; }

        // 節がないので末尾に節ごと足す。直前が空行でなければ空行を1つ入れる
        if (_lines.Count > 0 && _lines[^1].Text.Trim().Length > 0) InsertAfter(_lines.Count - 1, "");
        InsertAfter(_lines.Count - 1, "[" + section + "]");
        InsertAfter(_lines.Count - 1, text);
    }

    /// <summary>鍵の行がなければ説明文のコメントと一緒に足す。</summary>
    /// <returns>足したかどうか。</returns>
    /// <remarks>
    /// 節の最後の鍵の後ろに足す。節に鍵がなければ節の行の後ろに足す。節がなければファイルの末尾に節ごと足す。
    /// <c>false</c>のとき、<paramref name="error"/>が<c>null</c>なら鍵が既にある。<c>null</c>でなければ書けない形で、その理由が入る。
    /// </remarks>
    public bool TryAddDocumented(string section, string key, string value, IReadOnlyList<string> comments,
                                 out string? error)
    {
        error = new IniEdit(section, key, value).Validate();
        // 説明文に改行があると続きがコメントでない行になり、鍵として読まれることがある
        if (error is null && comments.Any(c => c.Any(char.IsControl))) error = "説明文に制御文字（改行・タブなど）があります";
        if (error is not null) return false;
        if (Find(section, key) >= 0) return false;

        var at = LastKeyOf(section);
        if (at < 0)
            at = _lines.FindIndex(l => l.Kind == Kind.Header
                                       && string.Equals(l.Name, section, StringComparison.OrdinalIgnoreCase));
        if (at < 0)
        {
            // 節がないので末尾に節ごと足す。直前が空行でなければ空行を1つ入れる
            if (_lines.Count > 0 && _lines[^1].Text.Trim().Length > 0) InsertAfter(_lines.Count - 1, "");
            InsertAfter(_lines.Count - 1, "[" + section + "]");
            at = _lines.Count - 1;
        }
        foreach (var text in comments.Select(c => "; " + c).Append(key + " = " + value))
        {
            InsertAfter(at, text);
            at++;
        }
        return true;
    }

    private void Remove(IniEdit e, List<string> refused)
    {
        var i = Find(e.Section, e.Key);
        if (i < 0) return;
        // 最初の行を消すと、使われていなかった2つ目の行の値が有効になってしまうので消さない
        if (DuplicateCount(e.Section, e.Key) > 1)
        {
            refused.Add($"[{e.Section}] {e.Key} は重複しているので消しません");
            return;
        }
        var line = _lines[i];
        _lines.RemoveAt(i);
        // 改行のない最後の行を消したら新しい最後の行も改行なしにする。足した行を消すと元のバイト列に戻るようにするため
        if (line.Eol.Length == 0 && i > 0) _lines[i - 1].Eol = "";
    }

    /// <summary>行<paramref name="index"/>の後ろに1行足す。改行コードは前の行に合わせる。</summary>
    /// <remarks>ファイルの最後に改行がなければ、足した後も最後の改行はないままにする。</remarks>
    private void InsertAfter(int index, string text)
    {
        if (index < 0)
        {
            _lines.Add(new Line(text, DominantEol));
            return;
        }
        var prev = _lines[index];
        if (prev.Eol.Length == 0)
        {
            prev.Eol = DominantEol;
            _lines.Insert(index + 1, new Line(text, ""));
        }
        else
        {
            _lines.Insert(index + 1, new Line(text, prev.Eol));
        }
        Reindex();
    }

    private int Find(string section, string key) =>
        _lines.FindIndex(l => l.Kind == Kind.Key && l.Section is not null
                              && string.Equals(l.Section, section, StringComparison.OrdinalIgnoreCase)
                              && string.Equals(l.Name, key, StringComparison.OrdinalIgnoreCase));

    private int DuplicateCount(string section, string key) =>
        _lines.Count(l => l.Kind == Kind.Key && l.Section is not null
                          && string.Equals(l.Section, section, StringComparison.OrdinalIgnoreCase)
                          && string.Equals(l.Name, key, StringComparison.OrdinalIgnoreCase));

    private int LastKeyOf(string section) =>
        _lines.FindLastIndex(l => l.Kind == Kind.Key && l.Section is not null
                                  && string.Equals(l.Section, section, StringComparison.OrdinalIgnoreCase));

    private static string ValueOf(Line l)
    {
        var (vs, ve) = ValueSpan(l.Text);
        return l.Text[vs..ve];
    }

    /// <summary>鍵の行のうち値の範囲。前後の空白は含まない。</summary>
    private static (int Start, int End) ValueSpan(string text)
    {
        var eq = text.IndexOf('=');
        var vs = eq + 1;
        while (vs < text.Length && char.IsWhiteSpace(text[vs])) vs++;
        var ve = text.Length;
        while (ve > vs && char.IsWhiteSpace(text[ve - 1])) ve--;
        return (vs, ve);
    }

    private void Reindex()
    {
        _warnings.Clear();
        string? section = "";
        var first = new Dictionary<(string, string), int>();
        for (var i = 0; i < _lines.Count; i++)
        {
            var l = _lines[i];
            var t = l.Text.Trim();
            l.Section = null;
            l.Name = "";
            if (t.Length == 0) { l.Kind = Kind.Blank; continue; }
            if (t[0] is ';' or '#') { l.Kind = Kind.Comment; continue; }
            if (t[0] == '[')
            {
                var name = t.EndsWith(']') ? t[1..^1].Trim() : "";
                if (name.Length == 0) { l.Kind = Kind.BadHeader; section = null; continue; }
                l.Kind = Kind.Header;
                l.Name = name;
                section = name;
                continue;
            }
            var eq = t.IndexOf('=');
            var key = eq > 0 ? t[..eq].Trim() : "";
            if (key.Length == 0) { l.Kind = Kind.Unreadable; continue; }
            l.Kind = Kind.Key;
            l.Name = key;
            l.Section = section;
            if (section is null) continue;
            var id = (section.ToUpperInvariant(), key.ToUpperInvariant());
            if (first.TryGetValue(id, out var at))
                _warnings.Add($"[{section}] {key} が{at + 1}行目と{i + 1}行目に重複しています（最初の行を使います）");
            else
                first[id] = i;
        }
    }
}
