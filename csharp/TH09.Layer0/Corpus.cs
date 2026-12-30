using System.Text;

namespace TH09.Layer0;

/// <summary>突き合わせの検査で復号するセグメントと被弾窓の一覧。検査が書いたファイルから読む。</summary>
/// <remarks>
/// C#側では対象を集め直さない。別々に集めると数がずれ、片方だけにある行が誤りなのか集め方の違いなのか分からなくなるため。
/// <para>
/// ファイルの形（<c>#</c>で始まる行は注記、<c>@</c>で始まる行は指示）:
/// <code>
/// # th09-layer0-corpus-v1
/// @db&lt;TAB&gt;C:\...\data\layer0\th09_ticks.db
/// T&lt;TAB&gt;1439&lt;TAB&gt;0        … session_ticks の 1 セグメント
/// W&lt;TAB&gt;1439&lt;TAB&gt;0        … session_hit_windows の 1 被弾窓
/// </code>
/// </para>
/// </remarks>
public sealed class Corpus
{
    public const string Version = "th09-layer0-corpus-v1";

    public enum Kind { Ticks, Window }

    public readonly record struct Item(Kind Kind, long SessionId, long No);

    public required string DbPath { get; init; }
    public required List<Item> Items { get; init; }

    public int TicksCount => Items.Count(x => x.Kind == Kind.Ticks);
    public int WindowCount => Items.Count(x => x.Kind == Kind.Window);

    public static Corpus Load(string path)
    {
        string? db = null;
        var items = new List<Item>();
        foreach (var raw in File.ReadLines(path, Encoding.UTF8))
        {
            var line = raw.TrimEnd('\r', '\n');
            if (line.Length == 0 || line[0] == '#') continue;
            var f = line.Split('\t');
            if (f[0] == "@db") { db = f[1]; continue; }
            var kind = f[0] switch
            {
                "T" => Kind.Ticks,
                "W" => Kind.Window,
                _ => throw new InvalidDataException("corpusの種別が読めません: " + line),
            };
            items.Add(new Item(kind, long.Parse(f[1]), long.Parse(f[2])));
        }
        if (db is null) throw new InvalidDataException("corpusに @dbの行がありません（DBの場所は基準側が決める）");
        return new Corpus { DbPath = db, Items = items };
    }
}
