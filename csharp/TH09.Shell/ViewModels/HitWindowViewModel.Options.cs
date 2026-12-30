using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Analysis;

namespace TH09.Shell.ViewModels;

internal sealed partial class HitWindowViewModel
{
    /// <summary>フッターの設定。</summary>
    public List<OptionBarRow> OptionBars { get; } = [];

    private OptionGroupRow? _zoomGroup, _speedGroup;

    private void BuildOptionBars()
    {
        foreach (var row in HitWindowOptions.Bars)
        {
            var groups = new List<OptionGroupRow>();
            foreach (var key in row)
            {
                if (key == HitWindowOptions.ResetKey)
                {
                    // 「初期化」は値を選ぶ設定ではなくボタン1つなのでほかの設定と別に作る。名前はボタンに書くので見出しは空にする
                    groups.Add(new OptionGroupRow
                    {
                        Key = key, Label = "", IsSlider = false,
                        Picks =
                        [
                            new OptionPick
                            {
                                Value = key, Text = L.T(HitWindowOptions.ResetJa), StdJa = "",
                                ChooseCommand = new RelayCommand(ResetOptions),
                            },
                        ],
                    });
                    continue;
                }
                var o = HitWindowOptions.Of(key);
                if (o.IsSlider)
                {
                    var s = o.Slider!.Value;
                    bool isZoom = key == "zoom";
                    var g = new OptionGroupRow
                    {
                        Key = key, Label = L.T(o.Ja), IsSlider = true,
                        DecJa = L.T(o.StepJa!.Value.Dec), IncJa = L.T(o.StepJa.Value.Inc),
                        Min = s.Min, Max = s.Max, Step = s.Step,
                        // 「標準」の印は既定値のボタンに付ける。印を付ける値を別に書くと既定値を変えたときにずれるため
                        Picks = o.Picks.Select(v => new OptionPick
                        {
                            Value = v, Text = v, StdJa = v == o.Def ? L.T(s.StdJa) : "",
                            ChooseCommand = new RelayCommand(() =>
                            {
                                double q = double.Parse(v, CultureInfo.InvariantCulture);
                                if (isZoom) SetZoom(q); else SetSpeed(q);
                            }),
                        }).ToList(),
                        DecCommand = new RelayCommand(() => { if (isZoom) ZoomBump(-1); else SpeedBump(-1); }),
                        IncCommand = new RelayCommand(() => { if (isZoom) ZoomBump(1); else SpeedBump(1); }),
                        OnValue = q => { if (isZoom) SetZoom(q); else SetSpeed(q); },
                    };
                    if (isZoom) _zoomGroup = g; else _speedGroup = g;
                    groups.Add(g);
                    continue;
                }
                groups.Add(new OptionGroupRow
                {
                    Key = key, Label = L.T(o.Ja), IsSlider = false,
                    Picks = o.Picks.Select(v => new OptionPick
                    {
                        Value = v, Text = L.T(o.Text[v]), StdJa = "",
                        ChooseCommand = new RelayCommand(() => SetOption(key, v)),
                    }).ToList(),
                });
            }
            OptionBars.Add(new OptionBarRow { Groups = groups });
        }
        SyncOptionGroups();
    }

    /// <summary>選択肢から選ぶ設定の値を入れる。</summary>
    /// <remarks>
    /// サイズと再生速度は範囲に収める必要があるので<c>SetZoom</c>と<c>SetSpeed</c>を使う。
    /// 設定の種類を増やすときはこのswitchと<see cref="OptionValue"/>の両方に足す。
    /// </remarks>
    public void SetOption(string key, string value)
    {
        switch (key)
        {
            case "theme": Theme = value; break;
            case "colorby": ColorBy = value; break;
            case "emph": Emph = value; break;
            case "extrail": ExTrail = value; break;
            case "loop": Loop = value; break;
            case "startat": StartAt = value; break;
            case "sides": Sides = value; break;
            default: throw new KeyNotFoundException("そんな設定の組はありません: " + key);
        }
    }

    /// <summary>設定が1つ変わるたびに行う共通の処理。ボタンの表示を合わせ、保存し、盤面を描き直し、両サイド表示の相方にもコピーする。</summary>
    private void AfterOptionChanged()
    {
        SyncOptionGroups();
        SaveOptions();
        // 強調（Emph）は変わっても盤面が自動では描き直されない。どの設定が変わっても描き直すようにRevisionを増やす
        Revision++;
        if (Other is { } o) MirrorOptionsTo(o);
    }

    /// <summary>つまみの位置・現在値の文字・選択中のボタンの表示を今の値に合わせる。</summary>
    private void SyncOptionGroups()
    {
        if (_zoomGroup is not null)
        {
            _zoomGroup.Value = Zoom;
            _zoomGroup.NowText = Zoom.ToString("F2", CultureInfo.InvariantCulture) + "x";
        }
        if (_speedGroup is not null)
        {
            _speedGroup.Value = Speed;
            _speedGroup.NowText = SpeedText;
        }
        foreach (var row in OptionBars)
        {
            foreach (var g in row.Groups)
            {
                var now = OptionValue(g.Key);
                foreach (var p in g.Picks)
                    p.IsOn = g.IsSlider ? SameNumber(now, p.Value, g.Step)
                                        : string.Equals(now, p.Value, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>サイズや再生速度の今の値がボタンの値と同じか。差が刻みの半分より小さければ同じとみなす。</summary>
    /// <remarks>文字で比べると<c>1.5</c>と<c>1.50</c>が違う値になるので数で比べる。数として読めない値は同じとみなさない。</remarks>
    private static bool SameNumber(string now, string pick, double step)
    {
        if (!double.TryParse(now, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
            || !double.TryParse(pick, NumberStyles.Float, CultureInfo.InvariantCulture, out var b))
            return false;
        return Math.Abs(a - b) < (step > 0 ? step / 2.0 : 1e-9);
    }

    // ================= 設定の保存と読み込み =================

    // 保存を止めるフラグ。一度trueにしたら戻さない。
    // 被弾窓を開く前から保存を止めておくときは_suppressSaveではなくこのフラグを使う。_suppressSaveは設定を読み込むとfalseに戻る（LoadOptions）
    private bool _neverSave;

    /// <summary>このViewModelでは設定を保存しないようにする。計測と検査が利用者の設定ファイルを書き換えるのを防ぐ。</summary>
    /// <remarks>元に戻すメソッドは作らない。戻した後の操作で設定ファイルに書いてしまうため。</remarks>
    public void DisableOptionSaving() => _neverSave = true;

    /// <summary>今の設定を設定ファイルに保存する。書けなくても通知しない。</summary>
    /// <remarks>保存するのは<c>origin</c>のような内部の値。画面の文字を保存すると文言を変えたときに前回の値を読めなくなる。</remarks>
    public void SaveOptions()
    {
        if (_neverSave) return;         // 計測と検査、両サイド表示の相方
        if (_suppressSave) return;      // 設定を読み込んでいる間と自己検査
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var o in HitWindowOptions.All) map[o.Key] = OptionValue(o.Key);
        Data.UiSettings.Save(Data.UiSettings.HitWindowSection, map);
    }

    // 設定を読み込んだか。読み込むのは最初の被弾窓を開くときの1回
    private bool _optionsLoaded;

    // 一時的に保存を止めるフラグ。設定を読み込んでいる間と自己検査で使う。
    // 自己検査は範囲外の値も入れるので保存すると利用者の設定ファイルを壊す
    private bool _suppressSave;

    /// <summary>前回保存した設定を読み込む。保存されていない設定と、使えない値の設定は既定のままにする。</summary>
    /// <remarks>サイズと再生速度は数として読めれば使う。範囲外の値は<c>SetZoom</c>と<c>SetSpeed</c>が上限か下限に収める。</remarks>
    public void LoadOptions()
    {
        var saved = Data.UiSettings.Load(Data.UiSettings.HitWindowSection);
        if (saved.Count == 0) return;
        // 値を入れるたびに保存が動いてファイルを何度も書くのを防ぐ
        _suppressSave = true;
        try
        {
        foreach (var o in HitWindowOptions.All)
        {
            if (!saved.TryGetValue(o.Key, out var v) || string.IsNullOrEmpty(v)) continue;
            if (o.IsSlider)
            {
                if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    continue;                       // 数でなければ既定のまま
                SetOptionValue(o.Key, d);
            }
            else
            {
                if (!o.Picks.Contains(v, StringComparer.Ordinal)) continue;   // 選択肢にない値は使わない
                SetOption(o.Key, v);
            }
        }
        }
        finally { _suppressSave = false; }
    }

    /// <summary>設定の鍵に対応する今の値（内部の値）。知らない鍵なら空文字列。</summary>
    private string OptionValue(string key) => key switch
    {
        "theme" => Theme,
        "colorby" => ColorBy,
        "emph" => Emph,
        "extrail" => ExTrail,
        "loop" => Loop,
        "startat" => StartAt,
        "sides" => Sides,
        "zoom" => Zoom.ToString(CultureInfo.InvariantCulture),
        "speed" => Speed.ToString(CultureInfo.InvariantCulture),
        _ => "",
    };

    /// <summary>サイズか再生速度を入れる。範囲に収めるのは<c>SetZoom</c>と<c>SetSpeed</c>。</summary>
    private void SetOptionValue(string key, double v)
    {
        if (key == "zoom") SetZoom(v);
        else if (key == "speed") SetSpeed(v);
    }
}
