using TH09.Launch;

namespace TH09.Shell.Data;

/// <summary>更新の確認で［はい］が押されたときに更新用のexe（<c>TH09.Update</c>）を起動する。</summary>
/// <remarks>zipのダウンロードとファイルの入れ替えは更新用のexeが行う。本体は起動した後に終了する。</remarks>
internal static class UpdateLauncher
{
    /// <summary>「今すぐ更新しますか」を出さない理由。出してよければ<c>null</c>。</summary>
    /// <remarks>出さないときは、更新方法を案内する帯だけを画面に出す。</remarks>
    public static string? WhyNotOffer(UpdateNotice.Offer offer)
    {
        if (BuildInfo.IsDev) return "開発者版なので確認を出さない";
        if (offer.ZipUrl is null) return "Releasesに配るzipが見つからない";
        // 目録がないと更新用のexeがzipを検証できない
        if (offer.ManifestUrl is null) return "Releasesに署名付きの目録が見つからない";
        if (!DriveLauncher.UpdaterExists) return "入れ替え役が本体の隣に無い";
        return null;
    }

    /// <summary>更新用のexeに渡す引数を返す。起動はしない。診断で使う。</summary>
    public static IReadOnlyList<string> BuildArgs(UpdateNotice.Offer offer, string destDir, string shellExePath)
        => DriveLauncher.PreviewUpdaterArguments(Request(offer, destDir, shellExePath));

    private static UpdaterRequest Request(UpdateNotice.Offer offer, string destDir, string shellExePath)
        => new(destDir, offer.ZipUrl!, offer.ManifestUrl!, shellExePath);

    /// <summary>更新用のexeを起動する。失敗したら理由をログに書く。</summary>
    /// <returns>起動できたかどうか。<c>true</c>なら呼び出し元は本体を閉じる。</returns>
    public static bool TryStart(UpdateNotice.Offer offer)
    {
        try
        {
            string? me = Environment.ProcessPath;
            if (me is null)
            {
                LogSource.Warn("更新", "入れ替え役を起動できませんでした: 自分のexeの場所が分からない");
                return false;
            }
            string runDir = DriveLauncher.StartUpdater(
                Request(offer, AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar), me));
            LogSource.Info("更新", "入れ替え役を起動しました: " + runDir);
            return true;
        }
        catch (Exception ex)
        {
            LogSource.Warn("更新", "入れ替え役を起動できませんでした: " + LogSource.Describe(ex));
            return false;
        }
    }

    /// <summary><c>%TEMP%</c>の下に残った更新用のexeのコピーを消す。</summary>
    /// <remarks>10分以内のものは残す。別の更新が動いているかもしれないため。</remarks>
    public static void CleanOldCopies()
        => Clean(Path.GetTempPath(), TimeSpan.FromMinutes(10));

    /// <summary><paramref name="tempRoot"/>の直下にある更新用のexeのコピーのうち<paramref name="minAge"/>より古いものを消し、消した数を返す。</summary>
    public static int Clean(string tempRoot, TimeSpan minAge)
    {
        int n = UpdaterRuns.Clean(tempRoot, minAge, m => LogSource.Info("更新", m));
        if (n > 0) LogSource.Info("更新", "入れ替え役の古いコピーを" + n + "件消しました");
        return n;
    }
}
