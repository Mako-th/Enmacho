using Avalonia.Data.Converters;

namespace TH09.Shell.Data;

/// <summary>等幅フォントで描く文字（スコア・時間・日時・残機など数字と記号だけのもの）を見分ける。</summary>
/// <remarks>日本語や名前の入ったマスを等幅で描くと行の高さと見た目が変わるので列ではなくマスの中身で決める。描き方は<c>Theme.axaml</c>の<c>TextBlock.digits</c>にある。</remarks>
internal static class DigitText
{
    /// <summary>数字と一緒に使ってよい記号（<c>1:16.5</c>・<c>5 → 2.5</c>・<c>≥ 359,696,300</c>・<c>67.1%</c>など）。</summary>
    private const string Marks = " ,.:/%+-−→≥≤#";

    /// <summary>XAMLの<c>Classes.digits</c>が使うコンバーター。</summary>
    public static readonly FuncValueConverter<string?, bool> Converter = new(Is);

    /// <summary>数字が1つ以上あり、残りが記号だけか。到達した面とラウンドを表す<c>S9R1</c>も数字とみなす。</summary>
    public static bool Is(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        bool stageRound = text[0] == 'S' && text.Contains('R');
        int digits = 0, stage = 0, round = 0;
        foreach (var c in text)
        {
            if (char.IsAsciiDigit(c)) digits++;
            else if (stageRound && c == 'S') stage++;
            else if (stageRound && c == 'R') round++;
            else if (!Marks.Contains(c)) return false;
        }
        return digits > 0 && stage <= 1 && round <= 1;
    }
}
