namespace TH09.Shell.Data;

/// <summary>前回の自動更新が途中で止まっていたら、更新用のexeを起動して元に戻す。</summary>
/// <remarks>
/// 本体のexeは最後に入れ替わる。途中で止まったときはまだ古いままなので次の起動では古い本体が動く。
/// 動いている本体のexeやDLLも戻す対象なので本体は更新用のexeを起動したらすぐに終了する。
/// 起動の最初に呼ぶ。Avaloniaの初期化もまだなので、利用者に見せる文にAvaloniaのウィンドウは使えない。
/// </remarks>
internal static class UpdateRecovery
{
    /// <summary>入れ替えの途中であることを示すファイル。<c>TH09.Update</c>の<c>Installer.PendingFileName</c>とそろえる。更新用のexeは入れ替えの間このファイルを開いたままにする。</summary>
    internal const string PendingFileName = "update_pending.txt";

    /// <summary>自動更新の状態。</summary>
    internal enum State
    {
        /// <summary>更新の途中ではない。</summary>
        None,
        /// <summary>ファイルが残っていて、更新用のexeは動いていない。</summary>
        Interrupted,
        /// <summary>更新用のexeが入れ替えている。</summary>
        InProgress,
    }

    /// <summary>更新が途中かを調べる。更新用のexeが動いていれば共有なしで開けず<see cref="IOException"/>になる。</summary>
    internal static State Check(string appDir)
    {
        string path = Path.Combine(appDir, PendingFileName);
        if (!File.Exists(path)) return State.None;
        try
        {
            using var mark = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return State.Interrupted;
        }
        catch (FileNotFoundException) { return State.None; }
        catch (IOException) { return State.InProgress; }
        // 権限がなくて開けないときも更新用のexeを起動する。理由は更新用のexeが利用者に示す
        catch (UnauthorizedAccessException) { return State.Interrupted; }
    }

    /// <summary>更新が途中なら対処する。</summary>
    /// <param name="shellExePath">元に戻した後に開き直す本体のexe。</param>
    /// <param name="tell">利用者に文を見せる処理。</param>
    /// <param name="startRestore">更新用のexeを起動する処理。引数は<paramref name="appDir"/>と<paramref name="shellExePath"/>。</param>
    /// <returns>本体の起動を続けてよいかどうか。</returns>
    internal static bool Handle(string appDir, string shellExePath, Action<string> tell, Action<string, string> startRestore)
    {
        switch (Check(appDir))
        {
            case State.InProgress:
                tell(L.T("更新中です。完了するまでお待ちください。"));
                return false;
            case State.Interrupted:
                try
                {
                    startRestore(appDir, shellExePath);
                }
                catch (Exception ex)
                {
                    // 新旧のファイルが混ざったまま起動すると異常終了しうるので手で戻す手順を見せて終わる
                    tell(L.T("前回の更新が中断されたままになっており、元に戻す処理を開始できませんでした。\n"
                             + "「{0}」の中身をすべて「{1}」へ上書きコピーし、update_pending.txtを削除してから再起動してください。\n理由: {2}",
                             Path.Combine(appDir, "update_backup"), appDir, ex.Message));
                }
                return false;
            default:
                return true;
        }
    }
}
