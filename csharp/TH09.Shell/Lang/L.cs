using System.Globalization;
using System.Runtime.CompilerServices;

namespace TH09.Shell;

/// <summary>画面の言語。</summary>
internal enum Lang
{
    Ja,
    En,
}

/// <summary>画面の文字を画面の言語（日本語か英語）で返す。</summary>
/// <remarks>
/// 日本語の文をそのまま鍵にして<see cref="En"/>の表から英語を取得する。日本語の画面では渡された文をそのまま返す。
/// 言語は<see cref="Init"/>で起動時に1回だけ決める。途中で変えると、変える前に作った文字と後に作った文字が1つの画面に混ざるため。
/// <c>static readonly</c>やフィールドの初期化では呼ばない。<see cref="Init"/>より先に実行されると、英語の画面でも日本語の文字のままになる。
/// </remarks>
internal static class L
{
    /// <summary>英語の表が画面全体にそろっているか。<c>false</c>なら設定が<c>auto</c>や<c>en</c>でも日本語の画面にする。</summary>
    /// <remarks>訳が足りない間に日本語と英語が混ざった画面を出さないための定数。<c>--lang en</c>はこの値に関係なく英語になる。</remarks>
    public const bool EnglishReady = true;

    private static Lang? _lang;

    /// <summary><see cref="Init"/>を呼んだか。</summary>
    public static bool IsReady => _lang is not null;

    /// <summary>画面の言語。<see cref="Init"/>より前は日本語。</summary>
    public static Lang Current => _lang ?? Lang.Ja;

    /// <summary>画面の言語を決める。2回呼ぶと例外になる。</summary>
    public static void Init(Lang lang)
    {
        if (_lang is not null)
            throw new InvalidOperationException("画面の言語は1回だけ決める（Init は2回呼べない）");
        _lang = lang;
    }

    /// <summary><c>--lang</c>の値を言語にする。<c>ja</c>と<c>en</c>以外は<c>null</c>。</summary>
    public static Lang? Parse(string? word) => word switch
    {
        "ja" => Lang.Ja,
        "en" => Lang.En,
        _ => null,
    };

    /// <summary>設定の値（<c>auto</c> / <c>ja</c> / <c>en</c>）とOSの言語から画面の言語を決める。</summary>
    /// <remarks>
    /// <c>ja</c>と<c>en</c>以外の値は<c>auto</c>とみなしてOSの言語に合わせる。
    /// <paramref name="englishReady"/>が<c>false</c>なら設定に関係なく日本語にする（<see cref="EnglishReady"/>）。
    /// </remarks>
    public static Lang Resolve(string? setting, int osLangId, bool englishReady)
    {
        if (!englishReady) return Lang.Ja;
        return setting switch
        {
            "ja" => Lang.Ja,
            "en" => Lang.En,
            _ => OsLanguage.Of(osLangId),
        };
    }

    /// <summary>起動の種類に応じて画面の言語を決める。</summary>
    /// <remarks>
    /// 1. <paramref name="forced"/>（<c>--lang</c>）があればその言語にする。<paramref name="englishReady"/>は見ない。
    /// 2. 通常の起動でなければ（診断・自己検査・ベンチ）日本語にする。検査の結果がOSの言語や利用者の設定で変わらないよう、2つの読む関数も呼ばない。
    /// 3. 通常の起動なら設定とOSの言語から決める（<see cref="Resolve"/>）。
    /// </remarks>
    public static Lang Decide(bool normalStartup, Lang? forced, Func<string?> readSetting,
                              Func<int> readOsLangId, bool englishReady)
    {
        if (forced is Lang f) return f;
        if (!normalStartup) return Lang.Ja;
        return Resolve(readSetting(), readOsLangId(), englishReady);
    }

    /// <summary>日本語の文を画面の言語の文にする。英語の表になければ日本語のまま返す。</summary>
    public static string T(string ja) => Look(ja, null);

    /// <summary><c>{0}</c>に値を入れる形。<paramref name="ja"/>には値を入れる前の文全体を渡す。数の書式は呼ぶ側で整えてから渡す。</summary>
    public static string T(string ja, params object?[] args)
        => string.Format(CultureInfo.InvariantCulture, Look(ja, null), args);

    /// <summary>同じ日本語を文脈によって別の英語にする形。</summary>
    /// <remarks>
    /// 文脈は必ず<c>ctx:</c>と名前を付けて渡す。
    /// 優先度を下げてあるのは、<c>L.T("名前{0}", name)</c>の<c>name</c>が文字列のときに<paramref name="ctx"/>とみなされるのを防ぐため。
    /// </remarks>
    [OverloadResolutionPriority(-1)]
    public static string T(string ja, string ctx) => Look(ja, ctx);

    /// <summary>文脈を指定し、<c>{0}</c>に値も入れる形。優先度を下げた理由は上と同じ。</summary>
    [OverloadResolutionPriority(-1)]
    public static string T(string ja, string ctx, params object?[] args)
        => string.Format(CultureInfo.InvariantCulture, Look(ja, ctx), args);

    private static string Look(string ja, string? ctx)
        => Current == Lang.Ja ? ja : En.Find(ja, ctx) ?? ja;

    /// <summary>日本語と英語で組み立て方が違う文（子プロセスの行など）で、画面の言語のほうを返す。</summary>
    public static string Pick(string ja, string en) => Current == Lang.Ja ? ja : en;
}
