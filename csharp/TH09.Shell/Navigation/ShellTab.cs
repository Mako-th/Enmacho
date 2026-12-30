namespace TH09.Shell.Navigation;

/// <summary>タブの種類。</summary>
/// <remarks>画面に並ぶタブと順番は<c>ShellViewModel.Create</c>が決める。</remarks>
internal enum ShellTab
{
    /// <summary>プレイ中の情報を表示する。</summary>
    Play,

    /// <summary>最近のマッチとリプレイを表示する。</summary>
    History,

    /// <summary>すべてのリプレイから目的の1本を探して開く。</summary>
    Replay,

    /// <summary>集計を表示し、条件を絞り込んで調べる。自己ベストもここに表示する。</summary>
    Stats,

    /// <summary>ゲームのメモリの値をそのまま表示する（開発者版だけ）。</summary>
    Monitor,

    /// <summary>エラーを調べるためのログを表示する（開発者版だけ）。</summary>
    Log,
}
