using System.Globalization;
using System.Runtime.Versioning;

namespace TH09.Drive;

/// <summary>reset-allが本体DBの隣に作るコピーの名前と、入れ替えの判断まで進んだかを覚える。</summary>
/// <remarks>
/// reset-allは本体DBを直接空にしない。コピーを空にして登録と走査を行い、最後にLayer 0と一緒に入れ替える（<see cref="Layer0Swap.Finish"/>）。途中で止まったときに本体DBが空でLayer 0は古いという食い違いを残さないため。
/// 入れ替えの判断まで進まなかった回（対象が0件・バックアップが完成しない・例外）は誰も使わないコピーを<see cref="CleanUpUnused"/>が消す。
/// 判断まで進んだ回は消さない。入れ替えたならコピーは本体DBになっている。入れ替えなかったなら新しいLayer 0と組で残す。記録が0本の回のコピーは<see cref="Layer0Swap.Settle"/>が消す。
/// DBは開かない。コピーを作って空にするのは<see cref="ScanCommand"/>が行う。
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class ResetSiblingDb
{
    /// <summary>いま使っている本体DBのパス。<see cref="Begin"/>を呼ぶまでは<c>null</c>。</summary>
    public string? Live { get; private set; }

    /// <summary>コピーのパス（&lt;元の名前&gt;.scanning_&lt;日時&gt;&lt;拡張子&gt;）。<see cref="Begin"/>を呼ぶまでは<c>null</c>。</summary>
    public string? Scanning { get; private set; }

    /// <summary>空にする前にバックアップを取ったか。</summary>
    public bool BackupTaken { get; private set; }

    /// <summary>入れ替えるかどうかの判断まで進んだか。</summary>
    public bool Decided { get; private set; }

    /// <summary>コピーのパスを決める。コピーは呼び出し側が作る。</summary>
    /// <remarks>コピーを作る前に呼ぶ。作る途中で失敗しても<see cref="CleanUpUnused"/>が消せるようにするため。</remarks>
    public void Begin(string live, bool backupTaken)
    {
        ArgumentException.ThrowIfNullOrEmpty(live);
        if (Live is not null) throw new InvalidOperationException("隣の本体DBは1回の走査に1つだけです。");
        Live = Path.GetFullPath(live);
        Scanning = Layer0Swap.Scanning(Live, DateTime.Now.ToString(ScanBackup.StampFormat,
                                                                   CultureInfo.InvariantCulture));
        BackupTaken = backupTaken;
    }

    public void MarkDecided() => Decided = true;

    /// <summary>入れ替えの判断まで進まなかった回のコピーを消す。</summary>
    /// <remarks>消せなくても例外にせず、1行出すだけにする。<c>finally</c>から呼ばれ、例外を出すと走査の終了コードが分からなくなるため。</remarks>
    public void CleanUpUnused(TextWriter w)
    {
        if (Scanning is null || Decided) return;
        try
        {
            var removed = 0;
            foreach (var suffix in new[] { "" }.Concat(Layer0Swap.SidecarSuffixes))
            {
                var path = Scanning + suffix;
                if (!File.Exists(path)) continue;
                File.Delete(path);
                removed++;
            }
            if (removed > 0)
                w.Write("使われなかった隣の本体DBのコピーを消しました: " + Scanning + "\n");
        }
        catch (Exception exc) when (exc is IOException or UnauthorizedAccessException)
        {
            w.Write("使われなかった隣の本体DBのコピーを消せませんでした（手動で削除してかまいません）: "
                    + Scanning + "（" + exc.Message + "）\n");
        }
    }
}
