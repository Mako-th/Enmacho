namespace TH09.Launch;

/// <summary>子の標準出力または標準エラーから届いた1行。</summary>
public sealed class LaunchOutputEventArgs(string line) : EventArgs
{
    public string Line { get; } = line;
}
