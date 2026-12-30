namespace TH09.Shell.Data;

/// <summary>「ファイルの場所」の表とリプレイの一覧で使う、置き場所についての文言。</summary>
internal static class ReplayFileLabels
{
    public const string RevealInExplorer = "エクスプローラーで表示";

    /// <summary>画面の言語にした<see cref="RevealInExplorer"/>。XAMLの<c>x:Static</c>ではこちらを使う。定数の方を使うと英語の画面でも日本語になる。</summary>
    public static string RevealInExplorerText => L.T(RevealInExplorer);

    /// <summary>記録された場所にファイルがないとき。後ろに改行とパスを付けて表示する。</summary>
    public const string NotFound = "ファイルが見つかりません。";

    /// <summary><c>replay_paths</c>にリプレイの行がないとき。何も出さないと押しても動かない不具合に見えるので理由を出す。</summary>
    public const string NoPathRecorded = "この記録にはリプレイの保存場所が登録されていません。";

    /// <summary>マッチに紐付いたリプレイが1本もないとき。</summary>
    public const string NoFiles = "このマッチに紐付いたリプレイはありません。";
}
