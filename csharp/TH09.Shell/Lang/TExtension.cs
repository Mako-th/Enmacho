using Avalonia.Markup.Xaml;

namespace TH09.Shell;

/// <summary>axamlに書いた日本語を画面の言語の文字にするマークアップ拡張。<c>{l:T 日本語の文字}</c>と書く。</summary>
/// <remarks>
/// 文字は画面を読み込んだときに決まり、後から変わらない。言語は起動時に1回だけ決まる（<see cref="L.Init"/>）ので問題ない。
/// 空白や<c>,</c>を含む文字は<c>{l:T '文字, 続き'}</c>のように引用符で囲む。
/// </remarks>
internal sealed class TExtension(string key) : MarkupExtension
{
    /// <summary>日本語の文字（表の鍵）。</summary>
    public string Key { get; } = key;

    /// <summary>文脈。同じ日本語を別の英語に訳し分けるときだけ<c>{l:T 記録, Ctx=menu}</c>のように書く。</summary>
    public string? Ctx { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider)
        => Ctx is null ? L.T(Key) : L.T(Key, ctx: Ctx);
}
