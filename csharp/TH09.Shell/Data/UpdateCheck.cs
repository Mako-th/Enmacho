using System.Net.Http;
using System.Threading;
using Avalonia.Threading;

namespace TH09.Shell.Data;

/// <summary>GitHubのReleasesを1回だけ見て、新しいバージョンがあれば知らせる。</summary>
/// <remarks>
/// 本体がネットに接続するのはこの処理だけ。バージョンとダウンロード先のURLを読み、記録や設定は送らない。zipは更新用のexeがダウンロードする。
/// 通常の起動のときだけ呼ぶ。自己検査や自動再生では呼ばない。
/// 起動を待たせないよう、呼び出し元は<c>await</c>しない。
/// </remarks>
internal static class UpdateCheck
{
    private const string ReleasesLatestUrl = "https://api.github.com/repos/Mako-th/Enmacho/releases/latest";

    // 接続できないときに長く待ち続けないようにする
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>Releasesを読み、新しいバージョンがあれば<paramref name="onNewer"/>をUIスレッドで呼ぶ。失敗したら画面には出さずログに書く。</summary>
    /// <param name="currentVersion">今のバージョン（<see cref="UpdateNotice.CurrentVersionText"/>）。</param>
    public static async Task RunAsync(string currentVersion, Action<UpdateNotice.Offer> onNewer)
    {
        try
        {
            using var http = new HttpClient { Timeout = Timeout };
            // GitHubのAPIはUser-Agentがない要求を拒否する
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Enmacho-UpdateCheck");
            using var cts = new CancellationTokenSource(Timeout);
            var json = await http.GetStringAsync(ReleasesLatestUrl, cts.Token).ConfigureAwait(false);
            if (UpdateNotice.Parse(json, currentVersion) is not { } offer) return;
            Dispatcher.UIThread.Post(() => onNewer(offer));
        }
        catch (Exception ex)
        {
            LogSource.Info("更新の確認", "新しいバージョンを確認できませんでした: " + LogSource.Describe(ex));
        }
    }
}
