using CommunityToolkit.Mvvm.ComponentModel;
using TH09.Shell.Navigation;

namespace TH09.Shell.ViewModels;

/// <summary>本体DBが更新された原因。読み直すかの判定とログに使う。</summary>
internal enum DbUpdateCause
{
    /// <summary>走査が終わった。予定を出すだけの<c>--dry-run</c>では通知しない。</summary>
    ScanEnded,
    /// <summary>リプレイの一括登録が終わった。起動時の自動登録も含む。</summary>
    ImportEnded,
    /// <summary>監視がプレイ1回分の記録を書き終えた。</summary>
    PlayEnded,
    /// <summary>Replay保存監視がリプレイを1本登録した。</summary>
    ReplayRegistered,
    /// <summary>履歴タブで削除か整理をした。</summary>
    HistoryEdited,
    /// <summary>リプレイタブで所有を変えたか記録を削除した。リプレイタブ自身は書き込みの直後に読み直しているのでこの通知では読み直さない。</summary>
    ReplayEdited,
    /// <summary>統計タブで相手の名前のまとめ方を変えた。</summary>
    PlayerGroupsEdited,
    /// <summary>利用者が上段の「リロード」を押した。</summary>
    ReloadPressed,
}

/// <summary>更新の原因をログに書くときの名前。</summary>
internal static class DbUpdateCauses
{
    public static string Label(DbUpdateCause cause) => cause switch
    {
        DbUpdateCause.ScanEnded => "走査の終了",
        DbUpdateCause.ImportEnded => "リプレイの一括登録の終了",
        DbUpdateCause.PlayEnded => "プレイ1回ぶんの記録の終了",
        DbUpdateCause.ReplayRegistered => "Replay保存監視の登録",
        DbUpdateCause.HistoryEdited => "履歴の削除・整理",
        DbUpdateCause.ReplayEdited => "リプレイの所有・削除",
        DbUpdateCause.PlayerGroupsEdited => "相手の名前のまとめ方の変更",
        DbUpdateCause.ReloadPressed => "「リロード」",
        _ => cause.ToString(),
    };
}

/// <summary>本体DBが更新されたときに読み直す画面。自動では更新されない画面だけが実装する。</summary>
/// <remarks>履歴・プレイ・配信パネルは自分で更新するので実装しない。実装する側は絞り込み・並び順・スクロールの位置を変えないこと。</remarks>
internal interface IReloadsOnDbUpdate
{
    /// <summary>読み直す。UIスレッドから呼ばれるので時間のかかる読み込みは別のスレッドで行う。</summary>
    void ReloadOnDbUpdate(DbUpdateCause cause);
}

/// <summary>タブのViewModelの基底クラス。</summary>
internal abstract class TabViewModelBase : ObservableObject
{
    protected TabViewModelBase(INavigationService navigation) => Navigation = navigation;

    /// <summary>画面の移動。タブはほかのタブやウィンドウを直接操作せずにこれを使う。</summary>
    protected INavigationService Navigation { get; }

    public abstract ShellTab Key { get; }

    public abstract string Title { get; }
}

/// <summary>一覧の行を差分で更新する画面。更新の前後の通知を受けて<see cref="Views.ListAnchor"/>がスクロールの位置を保つ。</summary>
internal interface ISyncsRows
{
    /// <summary>行を変える直前に発生する。</summary>
    event Action? RowsSyncing;

    /// <summary>行と選択を更新し終えた直後に発生する。</summary>
    event Action? RowsSynced;
}
