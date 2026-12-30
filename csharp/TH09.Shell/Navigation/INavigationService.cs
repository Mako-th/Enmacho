namespace TH09.Shell.Navigation;

/// <summary>タブの切り替え、リプレイの詳細の表示、戻る・進むを行う。各タブはこのインターフェースだけで画面を移動する。</summary>
/// <remarks>
/// リプレイの詳細は1つだけで、履歴・リプレイ・統計の3つのタブから開く。戻り先はこのサービスが覚える。
/// <c>WeakReferenceMessenger</c>は使わない。どのタブが開いたのかをコードで追えなくなるため。
/// プレイタブからは詳細を開けないようにする。プレイ中に見るタブに、プレイ後に見る画面を出すことになるため。
/// タブを足すときは次をそろえる。
/// 1. <see cref="ShellTab"/>の値
/// 2. <c>TabViewModelBase</c>の派生クラス
/// 3. <c>UserControl</c>（<c>x:DataType</c>が必須）
/// 4. <c>ShellViewModel.Create</c>のタブの一覧
/// 5. <c>MainWindow.axaml</c>の<c>DataTemplate</c>。開発者版だけのタブは<c>App.axaml.cs</c>で足す
/// </remarks>
internal interface INavigationService
{
    /// <summary>リプレイの詳細を開く。既に開いていれば内容を入れ替える。</summary>
    void OpenReplayDetail(ReplayDetailRequest request);

    /// <summary>指定したタブを表示する。リプレイの詳細が開いていれば閉じる。タブがなければ例外になる。</summary>
    void ShowTab(ShellTab tab);

    /// <summary>指定したタブがあれば<see cref="ShowTab"/>と同じことをする。なければ何もしない。</summary>
    /// <remarks>配布版には監視モードとログのタブがない。開発者版にしかないタブへ移るときに使う。</remarks>
    /// <returns>指定したタブがあったか。</returns>
    bool TryShowTab(ShellTab tab);

    /// <summary>戻り先があるか。</summary>
    bool CanGoBack { get; }

    /// <summary>移動する前の画面へ戻る。戻り先がなければ何もしない。</summary>
    void GoBack();

    /// <summary>戻った後に、進む先があるか。</summary>
    bool CanGoForward { get; }

    /// <summary>戻る前の画面へ進む。進む先がなければ何もしない。</summary>
    void GoForward();
}

/// <summary>画面の中に独自の戻る・進むを持つことを示す。</summary>
/// <remarks>
/// マウスの戻る・進むは、表示している画面（リプレイの詳細を開いていれば詳細、開いていなければタブ）の中を先に動かす。
/// <c>false</c>が返ったときだけ<see cref="INavigationService"/>の履歴を動かす。
/// </remarks>
internal interface IInnerHistory
{
    /// <summary>画面の中で1つ戻る。戻り値: 戻れたかどうか。</summary>
    bool TryGoBack();

    /// <summary>画面の中で1つ進む。戻り値: 進めたかどうか。</summary>
    bool TryGoForward();
}
