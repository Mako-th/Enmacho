using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using TH09.Shell.Data;
using TH09.Shell.Navigation;

namespace TH09.Shell.ViewModels;

/// <summary>「プレイ」タブ。記録中のマッチの進行を文字で表示する。記録していないときは最後に記録したマッチを表示する。</summary>
/// <remarks>
/// このタブが画面にある間、<c>PlayTabView</c>がタイマーで<see cref="Refresh"/>を呼ぶ。
/// リプレイ詳細ビューを開く操作はわざと置いていない。
/// </remarks>
internal sealed partial class PlayTabViewModel : TabViewModelBase
{
    // 「Now Playing...」の点の数を変えるための連番
    private int _frame;

    // 最初に本体DBを読むまでは待機中の文を表示する
    public PlayTabViewModel(INavigationService navigation) : base(navigation)
    {
        Text = L.T(PlayLiveQuery.WaitingText);
        Rows = [new PlayTextLine(PlaySpan.Body(Text))];
    }

    public override ShellTab Key => ShellTab.Play;
    public override string Title => L.T("プレイ", ctx: "tab");

    /// <summary>本文の文字。等幅フォントで罫線の桁がそろうように組んである。</summary>
    /// <remarks>画面に表示するのは色分けした<see cref="Rows"/>。この文字は自己検査と診断が読む。</remarks>
    [ObservableProperty]
    public partial string Text { get; set; } = "";

    /// <summary>本文の行。色分けのための役割が付いている（<c>LiveSource.ComposeRows</c>が付ける）。</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PlayTextLine> Rows { get; set; } = [];

    /// <summary>本文の枠を表示するか。本体DBがないと本文が空になるので枠も隠す。</summary>
    public bool HasText => Rows.Count > 0;

    partial void OnRowsChanged(IReadOnlyList<PlayTextLine> value) => OnPropertyChanged(nameof(HasText));

    /// <summary>本文の上に出す1行。本体DBを読めたときは記録中かどうか、読めなかったときは理由。</summary>
    [ObservableProperty]
    public partial string? StatusText { get; set; }

    /// <summary>表示中のマッチの番号（「Session #番号」の形）。</summary>
    [ObservableProperty]
    public partial string SourceText { get; set; } = "";

    /// <summary>本文の上の帯（<see cref="StatusText"/>と<see cref="SourceText"/>）を表示するか。</summary>
    public bool HasBand => !string.IsNullOrEmpty(StatusText) || !string.IsNullOrEmpty(SourceText);

    partial void OnStatusTextChanged(string? value) => OnPropertyChanged(nameof(HasBand));

    partial void OnSourceTextChanged(string value) => OnPropertyChanged(nameof(HasBand));

    /// <summary>本体DBを読み直す。読み取りに失敗したら理由を出して前の本文を残す。本体DBがなければ本文も消す。</summary>
    public void Refresh()
    {
        _frame++;
        var read = LiveRead.Load(_frame % 4, narrow: false, blockLookup: PlayBlocks);
        if (read.Progress is not { } progress)
        {
            StatusText = read.Error;
            if (!read.NoDb) return;
            Text = "";
            Rows = [];
            SourceText = "";
            return;
        }
        StatusText = LiveState(progress.Running);
        Text = progress.Text;
        Rows = progress.Rows;
        SourceText = progress.SessionId is long sid
            ? "Session #" + sid.ToString(CultureInfo.InvariantCulture)
            : "";
    }

    /// <summary>本文に挟むSB / PB / Target / WRのブロック。出さない項目の設定（<c>play_tab_hidden_items</c>）は配信パネルと別にある。</summary>
    private static IReadOnlyList<PlayInsertBlock> PlayBlocks(long sid)
        => LiveRead.Blocks(sid, OperatingSystem.IsWindows()
                                    ? AppSettingsSource.Current.PlayTabHiddenItems
                                    : null, narrow: false);

    /// <summary>監視が動いているか。<see cref="ShellViewModel.Create"/>が設定する。</summary>
    public Func<bool>? IsMonitorRunning { get; set; }

    /// <summary>表示しているのが記録中のマッチか、最後に記録したマッチかを示す1行。</summary>
    /// <remarks>本文（<see cref="Text"/>）には入れない。検査が本文を1文字ずつ比べているため。</remarks>
    /// <param name="matchRunning">表示中のマッチがまだ終わっていないか。監視はマッチの合間も動き続けるので、監視が動いているだけでは記録中と言えない。</param>
    private string LiveState(bool matchRunning)
        => IsMonitorRunning?.Invoke() == true
            ? matchRunning
                ? L.T("記録中のマッチです。")
                : L.T("監視中です。マッチが始まると記録します。表示中の内容は最後に記録されたマッチです。")
            : L.T("現在は記録していません。上段の「監視」を押すと記録を開始します。表示中の内容は最後に記録されたマッチです。");
}
