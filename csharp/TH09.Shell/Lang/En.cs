using System.Runtime.CompilerServices;

namespace TH09.Shell;

/// <summary>画面に出す日本語の文と英語の文の対応表。項目は画面ごとの<c>En.&lt;画面&gt;.cs</c>に書く。</summary>
/// <remarks>
/// 項目は<see cref="Tr"/>（英語にする）か<see cref="Keep"/>（ゲームの用語なので英語の画面でも日本語のまま出す）で書く。
/// 画面ごとのファイルは<c>[ModuleInitializer]</c>の付いたメソッドから<see cref="Add"/>を呼ぶ。起動時に自動で実行されるので、ファイルを足すときにこのファイルを直さなくてよい。
/// <c>Tr(</c>と<c>Keep(</c>の引数には文字列リテラルだけを書く。検査（<c>test_ui_lang.py</c>）がソースの文字を読んで表と突き合わせるので、変数を使うと読み取れない。
/// </remarks>
internal static partial class En
{
    /// <summary>表の1項目。<c>Ctx</c>は同じ日本語を文脈で訳し分けるときの名前。<c>English</c>が<c>null</c>なら日本語のまま出す。</summary>
    internal readonly record struct Row(string Ja, string? Ctx, string? English);

    private static readonly Dictionary<(string, string?), Row> Table = [];
    private static readonly List<Row> AllRows = [];
    private static readonly List<Row> DuplicateRows = [];

    /// <summary>追加した順の全項目。重複して使われなかった項目も含む。</summary>
    public static IReadOnlyList<Row> Rows => AllRows;

    /// <summary>日本語と文脈の組が前の項目と重複したために使われなかった項目。検査は空であることを見る。</summary>
    public static IReadOnlyList<Row> Duplicates => DuplicateRows;

    /// <summary>英語の文を返す。表にない文と<see cref="Keep"/>の項目は<c>null</c>。</summary>
    public static string? Find(string ja, string? ctx)
        => Table.TryGetValue((ja, ctx), out var row) ? row.English : null;

    private static Row Tr(string ja, string en, string? ctx = null) => new(ja, ctx, en);

    private static Row Keep(string ja, string? ctx = null) => new(ja, ctx, null);

    private static void Add(params Row[] rows)
    {
        foreach (var row in rows)
        {
            AllRows.Add(row);
            // 重複しても例外にしない。起動時に例外になるとアプリの画面が開かなくなるため。重複は検査がDuplicatesで見つける
            if (!Table.TryAdd((row.Ja, row.Ctx), row)) DuplicateRows.Add(row);
        }
    }
}
