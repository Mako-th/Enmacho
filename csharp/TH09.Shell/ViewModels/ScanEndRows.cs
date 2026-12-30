namespace TH09.Shell.ViewModels;

/// <summary>走査の終了のウィンドウに出す項目名と値の1行。</summary>
internal sealed record ScanEndRow(string Label, string Value);

/// <summary>走査の終了のウィンドウに出す1行の文。</summary>
/// <param name="Text">画面の言語の文。</param>
/// <param name="Tone">文の色分け。</param>
internal sealed record ScanEndLine(string Text, ScanEndTone Tone)
{
    public bool IsOk => Tone == ScanEndTone.Ok;

    public bool IsWarn => Tone == ScanEndTone.Warn;
}

/// <summary>走査の終了のウィンドウの文の色分け。</summary>
internal enum ScanEndTone
{
    /// <summary>説明の文。</summary>
    Plain,
    /// <summary>照合した結果、変わっていなかった。</summary>
    Ok,
    /// <summary>照合した結果、変わっていたか読めなかった。</summary>
    Warn,
}
