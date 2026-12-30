using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Analysis;

namespace TH09.Shell.ViewModels;

/// <summary>被弾窓の設定1つの定義。</summary>
internal sealed class HitOption
{
    public required string Key { get; init; }
    public required string Ja { get; init; }
    /// <summary>選べる値。設定ファイルに保存する内部の表記。</summary>
    public required string[] Picks { get; init; }
    /// <summary>既定値。</summary>
    public required string Def { get; init; }
    /// <summary>内部の表記から画面の文言への対応。連続値の設定では空。</summary>
    public Dictionary<string, string> Text { get; init; } = new(StringComparer.Ordinal);
    /// <summary>連続値の下限・上限・刻みと、既定値に付ける印の文言。選択肢だけの設定では<c>null</c>。</summary>
    public (double Min, double Max, double Step, string StdJa)? Slider { get; init; }
    /// <summary>連続値を1刻み減らすボタンと増やすボタンの文言。</summary>
    public (string Dec, string Inc)? StepJa { get; init; }

    public bool IsSlider => Slider is not null;
}

/// <summary>被弾窓の設定の一覧と、フッターの行の並び。</summary>
internal static class HitWindowOptions
{
    // 盤面の倍率。1.0ならゲームの1ドットを1pxで描く。
    public const double ZoomMin = 0.6, ZoomMax = 3.0, ZoomStep = 0.1;

    /// <summary>既定の倍率。ウィンドウの幅の下限の計算にも使う。</summary>
    public static double ZoomDefault =>
        double.Parse(Of("zoom").Def, CultureInfo.InvariantCulture);

    // 「初期化」は値を持たないボタンなのでAllには入れずBarsに置く。
    public const string ResetKey = "reset";
    public const string ResetJa = "初期化";

    /// <summary>設定の一覧。検査が並びを比べる。</summary>
    public static readonly HitOption[] All =
    [
        new HitOption
        {
            Key = "theme", Ja = "テーマ", Picks = ["light", "dark"], Def = "dark",
            Text = new(StringComparer.Ordinal) { ["light"] = "ライト", ["dark"] = "ダーク" },
        },
        new HitOption
        {
            Key = "zoom", Ja = "サイズ", Picks = ["0.75", "1.0", "1.25", "1.5", "2.0"], Def = "1.25",
            Slider = (ZoomMin, ZoomMax, ZoomStep, "標準"),
            StepJa = ("縮小", "拡大"),
        },
        new HitOption
        {
            Key = "speed", Ja = "再生速度", Picks = ["0.25", "0.5", "1.0", "1.25", "1.5"], Def = "1.0",
            Slider = (0.25, 2.00, 0.05, "標準"),
            StepJa = ("−", "＋"),
        },
        new HitOption
        {
            Key = "colorby", Ja = "弾色", Picks = ["kind", "origin"], Def = "origin",
            Text = new(StringComparer.Ordinal) { ["kind"] = "種類", ["origin"] = "由来" },
        },
        new HitOption
        {
            Key = "emph", Ja = "強調", Picks = ["frame", "fill"], Def = "fill",
            Text = new(StringComparer.Ordinal) { ["frame"] = "枠", ["fill"] = "全体" },
        },
        new HitOption
        {
            Key = "extrail", Ja = "Ex軌跡", Picks = ["hit", "all", "off"], Def = "hit",
            Text = new(StringComparer.Ordinal)
            { ["hit"] = "被弾のみ", ["all"] = "すべて", ["off"] = "なし" },
        },
        // C#にしかない設定。検査が並びを比べるので末尾に足し、検査の側の除外の一覧（CS_ONLY_OPT）にも登録する。
        new HitOption
        {
            Key = "loop", Ja = "ループ", Picks = ["on", "off"], Def = "on",
            Text = new(StringComparer.Ordinal) { ["on"] = "する", ["off"] = "しない" },
        },
        new HitOption
        {
            Key = "startat", Ja = "再生開始点", Picks = ["head", "hit"], Def = "head",
            Text = new(StringComparer.Ordinal) { ["head"] = "先頭", ["hit"] = "被弾" },
        },
        // loopと同じくC#にしかない設定。
        new HitOption
        {
            Key = "sides", Ja = "盤面", Picks = ["one", "both"], Def = "one",
            Text = new(StringComparer.Ordinal) { ["one"] = "このサイドだけ", ["both"] = "両サイド" },
        },
    ];

    // フッターの行ごとの設定の並び。載せない設定は画面に出ない。
    public static readonly string[][] Bars =
    [
        // sidesは画面の構成を変えるので描き方の設定の行とは分ける。
        ["theme", "sides"],
        ["zoom", "speed"],
        ["colorby", "emph", "extrail", "startat", "loop"],
        [ResetKey],
    ];

    public static HitOption Of(string key) =>
        All.FirstOrDefault(o => o.Key == key)
        ?? throw new KeyNotFoundException("そんな設定の組はありません: " + key);
}

/// <summary>選択肢のボタン1つ。</summary>
internal sealed partial class OptionPick : ObservableObject
{
    public required string Value { get; init; }
    public required string Text { get; init; }
    /// <summary>既定値のボタンの下に付ける印。ほかのボタンでは空にし、高さを揃えるため場所は残す。</summary>
    public required string StdJa { get; init; }
    public required IRelayCommand ChooseCommand { get; init; }

    /// <summary>選ばれているか。<c>SyncOptionGroups()</c>が設定の値に合わせる。</summary>
    [ObservableProperty]
    public partial bool IsOn { get; set; }
}

/// <summary>フッターの設定1つの表示。選択肢のボタンかスライダーを持つ。</summary>
internal sealed partial class OptionGroupRow : ObservableObject
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public bool HasLabel => Label.Length > 0;
    public required bool IsSlider { get; init; }
    public bool IsPickList => !IsSlider;
    public required List<OptionPick> Picks { get; init; }
    public string DecJa { get; init; } = "";
    public string IncJa { get; init; } = "";
    public double Min { get; init; }
    public double Max { get; init; }
    public double Step { get; init; }

    /// <summary>スライダーの値。変わると<see cref="OnValue"/>を呼ぶ。</summary>
    [ObservableProperty]
    public partial double Value { get; set; }

    /// <summary>いまの値の表示（例: <c>1.25x</c>）。</summary>
    [ObservableProperty]
    public partial string NowText { get; set; } = "";

    public IRelayCommand? DecCommand { get; init; }
    public IRelayCommand? IncCommand { get; init; }
    public Action<double>? OnValue { get; init; }

    partial void OnValueChanged(double value) => OnValue?.Invoke(value);
}

/// <summary>フッターの1行。</summary>
internal sealed class OptionBarRow
{
    public required List<OptionGroupRow> Groups { get; init; }
}
