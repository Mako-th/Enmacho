using System.Globalization;
using System.Text;

namespace TH09.Record;

/// <summary>記録の処理を比べるときに流すLayer 0のマッチの一覧。</summary>
/// <remarks>
/// 検査が1つのファイルに書き、比べる両方が同じファイルを読む。それぞれが対象を選ぶと片方にだけあるマッチが不一致なのか選び方の違いなのか分からなくなるため。
/// タブ区切りで、<c>#</c>で始まる行は読み飛ばす。<c>S</c>の行は<c>session_id</c>と選んだ理由。
/// <code>
/// # th09-record-corpus-v1
/// @layer0&lt;TAB&gt;C:\…\data\layer0\th09_ticks.db
/// S&lt;TAB&gt;1439&lt;TAB&gt;record_version=8の最古
/// </code>
/// </remarks>
public sealed class RecordCorpus
{
    /// <summary>ファイルの形式の名前。<see cref="Load"/>は調べない。</summary>
    public const string Version = "th09-record-corpus-v1";

    public required string Layer0Path { get; init; }

    /// <summary>流す<c>session_id</c>。新しいDBではこの順に番号が付く。</summary>
    public required List<long> Sessions { get; init; }

    /// <summary>各マッチを選んだ理由。並びは<see cref="Sessions"/>と同じ。</summary>
    public required List<string> Why { get; init; }

    public static RecordCorpus Load(string path)
    {
        string? db = null;
        var sessions = new List<long>();
        var why = new List<string>();
        foreach (var raw in File.ReadLines(path, Encoding.UTF8))
        {
            var line = raw.TrimEnd('\r', '\n');
            if (line.Length == 0 || line[0] == '#') continue;
            var f = line.Split('\t');
            if (f[0] == "@layer0") { db = f[1]; continue; }
            if (f[0] != "S") throw new InvalidDataException("corpusの種別が読めません: " + line);
            sessions.Add(long.Parse(f[1], CultureInfo.InvariantCulture));
            why.Add(f.Length > 2 ? f[2] : "");
        }
        if (db is null)
            throw new InvalidDataException("corpusに @layer0の行がありません（DBの場所は基準側が決める）");
        if (sessions.Count == 0)
            throw new InvalidDataException("corpusに流すマッチが1つもありません（0件は『測れていない』）");
        return new RecordCorpus { Layer0Path = db, Sessions = sessions, Why = why };
    }
}
