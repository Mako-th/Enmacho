namespace TH09.Shell.Data;

/// <summary>プレイタブと配信パネルの本文の各部分の役割。画面はこの役割で色を決める。</summary>
/// <remarks>
/// 色は<c>Views/PlayTabView.axaml.cs</c>が<c>Theme.axaml</c>から選ぶ。
/// 1行に見出しと値が並ぶ（<c>Score: 146,660 | Clear Bonus: 0</c>）ので行ではなく部分ごとに付ける。
/// 役割は行を組み立てる<see cref="PlayLiveQuery"/>と<see cref="StreamCompareFormat"/>が付ける。できあがった文字列から判断すると書式を変えたときに色がずれる。
/// </remarks>
internal enum PlayRole
{
    /// <summary>字下げや区切りの記号など、色を付けない文字。</summary>
    Body,

    /// <summary>見出し・項目名（<c>Player:</c> / <c>Stage</c> / <c>Score:</c> / <c>SB</c> …）。</summary>
    Label,

    /// <summary>値（数字・キャラ名・状態）。</summary>
    Value,

    /// <summary>罫線（<c>═</c> <c>─</c>）だけの行。</summary>
    Separator,

    /// <summary>1行目（モード / 難易度 / プレイの種類）。</summary>
    Title,

    /// <summary><c>+</c>の差分。</summary>
    Gain,

    /// <summary><c>-</c>の差分。</summary>
    Loss,
}

/// <summary>本文の一部分。文字と役割の組。</summary>
internal readonly record struct PlaySpan(string Text, PlayRole Role)
{
    public static PlaySpan Body(string text) => new(text, PlayRole.Body);
    public static PlaySpan Label(string text) => new(text, PlayRole.Label);
    public static PlaySpan Value(string text) => new(text, PlayRole.Value);
    public static PlaySpan Separator(string text) => new(text, PlayRole.Separator);
    public static PlaySpan Title(string text) => new(text, PlayRole.Title);

    /// <summary>差分。先頭の符号で役割を決める。</summary>
    /// <remarks>まだ決まっていない<c>—</c>は減ったように見えないよう<see cref="PlayRole.Value"/>にする。</remarks>
    public static PlaySpan Signed(string text) => new(text,
        text.StartsWith('+') ? PlayRole.Gain
        : text.StartsWith('-') ? PlayRole.Loss
        : PlayRole.Value);
}

/// <summary>本文の1行。</summary>
internal sealed class PlayTextLine
{
    public PlayTextLine(params PlaySpan[] spans) : this((IReadOnlyList<PlaySpan>)spans) { }

    public PlayTextLine(IReadOnlyList<PlaySpan> spans)
    {
        ArgumentNullException.ThrowIfNull(spans);
        Spans = spans;
        Text = string.Concat(spans.Select(s => s.Text));
    }

    public IReadOnlyList<PlaySpan> Spans { get; }

    public string Text { get; }

    /// <summary>先頭に字下げを足した行を返す。</summary>
    public PlayTextLine Indent(string pad)
        => pad.Length == 0 ? this : new PlayTextLine([PlaySpan.Body(pad), .. Spans]);
}
