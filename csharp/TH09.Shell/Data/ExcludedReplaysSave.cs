using System.Runtime.Versioning;
using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>「登録しないリプレイ」に足した結果。</summary>
/// <param name="Saved"><c>true</c> = 保存できたか、全部が既に入っていて保存する必要がなかった。<c>false</c> = 保存できず、設定ファイルは変わっていない。</param>
/// <param name="Added">新しく足した件数。</param>
/// <param name="AlreadyThere">同じsha256が既にあり、足さなかった件数。</param>
/// <param name="Reason">保存できなかった理由。</param>
internal sealed record ExcludedSaveResult(bool Saved, int Added, int AlreadyThere, string? Reason);

/// <summary>リプレイを削除するときの「以後の一括登録でも登録しない」を設定の<c>excluded_replays</c>に保存する。</summary>
/// <remarks>
/// この鍵は設定画面も保存する。設定画面は開くたびに<see cref="AppSettingsSource.Current"/>を読み直し、ここで足した行を古い一覧で消さないようにしている。
/// 保存する前に設定ファイルを読み直してこの鍵だけを変える。起動時に読んだ値で保存すると後から変わったほかの設定が元に戻ってしまう。
/// 同じリプレイかどうかはsha256で比べる。
/// 診断・自己検査・ベンチで設定ファイルの差し替えを忘れていたら本物の設定に書かずに失敗を返す。失敗したとき呼び出し側はリプレイを消さない。
/// </remarks>
[SupportedOSPlatform("windows")]
internal static class ExcludedReplaysSave
{
    /// <summary>一覧に足して保存する。例外は出さず、保存できなければ理由を返す。</summary>
    public static ExcludedSaveResult Add(IReadOnlyList<ExcludedReplayEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if ((TestLaunchGuard.Active || LogSource.SuppressFileWrites) && !AppSettingsSource.HasRedirected)
            return new ExcludedSaveResult(false, 0, 0,
                "診断・自己検査・ベンチの走行で、設定の読み先を差し替えていないので、書きませんでした。");
        try
        {
            var path = AppSettingsSource.ConfigPath;
            var current = ConfigStore.Load(path);
            var have = new HashSet<string>(current.ExcludedReplays.Select(e => e.Sha256.ToLowerInvariant()),
                                           StringComparer.Ordinal);
            var next = new List<ExcludedReplayEntry>(current.ExcludedReplays);
            var already = 0;
            foreach (var e in entries)
            {
                if (have.Add(e.Sha256.ToLowerInvariant())) next.Add(e); else already++;
            }
            // 足すものがなければ書かない。設定ファイルの更新日時を変えないため
            if (next.Count == current.ExcludedReplays.Count)
                return new ExcludedSaveResult(true, 0, already, null);
            var updated = current with { ExcludedReplays = next };
            var outcome = ConfigStore.Save(path, current, updated);
            if (!outcome.Written)
                return new ExcludedSaveResult(false, 0, already, outcome.Reason ?? L.T("理由不明"));
            AppSettingsSource.Adopt(updated);
            return new ExcludedSaveResult(true, next.Count - current.ExcludedReplays.Count, already, null);
        }
        catch (Exception ex)
        {
            return new ExcludedSaveResult(false, 0, 0, ex.Message);
        }
    }
}
