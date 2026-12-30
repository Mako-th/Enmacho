using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace TH09.Shell.Data;

/// <summary>GitHubのReleasesのJSONから新しいバージョンがあるかを判定する。ネットには接続しない。</summary>
/// <remarks>JSONやリリースのバージョン（<c>tag_name</c>）が読めないときは「新しいバージョンはない」とみなす。間違った案内を出さないため。</remarks>
internal static class UpdateNotice
{
    /// <summary>更新のしかたを書いたファイル。配布版のフォルダからの相対パス。</summary>
    /// <remarks>ファイル名は<c>export_dist.py</c>の<c>UPDATE_NAME</c>とそろえる。</remarks>
    public const string UpdateFileName = "docs\\UPDATE.md";

    /// <summary>画面の帯に出す案内。</summary>
    public const string Message = "新しいバージョンがあります。更新方法は" + UpdateFileName + "を見てください。";

    /// <summary>動いているexeのバージョン（<c>Directory.Build.props</c>の<c>&lt;Version&gt;</c>）。</summary>
    /// <remarks>読めなければ<c>0.0.0</c>。このときはどのリリースも新しく見えるので、毎回案内が出る。</remarks>
    public static string CurrentVersionText
        => typeof(UpdateNotice).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>自動更新で使ってよいURLの先頭。更新用のexeも同じ条件で断るので、<c>TH09.Update</c>の<c>Installer.DownloadUrlPrefix</c>とそろえる。</summary>
    public const string DownloadUrlPrefix = "https://github.com/Mako-th/Enmacho/releases/download/";

    /// <summary>Releasesに置くzipの名前のうちバージョンの前まで。<c>export_dist.py</c>の<c>APP_ZIP_PREFIX</c>、<c>TH09.Update</c>の<c>UpdateManifest.ZipAssetPrefix</c>とそろえる。</summary>
    public const string ZipAssetPrefix = "Enmacho-v";

    /// <summary>Releasesに置く署名付きの目録の名前。<c>export_dist.py</c>の<c>APP_MANIFEST_NAME</c>、<c>TH09.Update</c>の<c>UpdateManifest.AssetName</c>とそろえる。</summary>
    public const string ManifestAssetName = "Enmacho-manifest.txt";

    /// <summary>更新するかを尋ねる文。</summary>
    public const string PromptMessage =
        "新しいバージョンがあります。今すぐ更新しますか？\n（このツールを終了して新しいバージョンに入れ替え、再起動します）";

    /// <summary>新しいバージョンのダウンロード先。</summary>
    /// <remarks>GitHubが返すzipの大きさとSHA-256は使わない。Releasesを書き換えられる人ならこの2つも変えられるため。更新用のexeは署名を検証した目録の値と比べる。</remarks>
    /// <param name="ZipUrl">zipのURL。ないか<see cref="DownloadUrlPrefix"/>で始まらなければ<c>null</c>。</param>
    /// <param name="ManifestUrl">署名付きの目録のURL。<c>null</c>になる条件は<paramref name="ZipUrl"/>と同じ。</param>
    public sealed record Offer(string? ZipUrl, string? ManifestUrl);

    /// <summary><c>/releases/latest</c>のJSONを今のバージョンと比べ、新しければダウンロード先を返す。同じか古いか、読めなければ<c>null</c>。</summary>
    public static Offer? Parse(string? releaseJson, string? currentVersionText)
    {
        if (string.IsNullOrWhiteSpace(releaseJson)) return null;
        if (!TryParseVersion(currentVersionText, out var current)) return null;

        try
        {
            using var doc = JsonDocument.Parse(releaseJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("tag_name", out var tagProp) || tagProp.ValueKind != JsonValueKind.String) return null;
            if (!TryParseVersion(tagProp.GetString(), out var latest)) return null;
            if (latest <= current) return null;

            string zipName = ZipAssetPrefix + latest + ".zip";
            string? zipUrl = null, manifestUrl = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    if (a.ValueKind != JsonValueKind.Object) continue;
                    if (!a.TryGetProperty("name", out var n) || n.ValueKind != JsonValueKind.String) continue;
                    string? name = n.GetString();
                    if (name != zipName && name != ManifestAssetName) continue;
                    if (!a.TryGetProperty("browser_download_url", out var u) || u.ValueKind != JsonValueKind.String
                        || u.GetString() is not { } us || !us.StartsWith(DownloadUrlPrefix, StringComparison.Ordinal)) continue;
                    if (name == zipName) zipUrl ??= us;
                    else manifestUrl ??= us;
                }
            }
            return new Offer(zipUrl, manifestUrl);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary><c>v0.1.2</c>か<c>0.1.2</c>の形の文字列を読む。<c>0.2.0-beta</c>のようなプレリリースの表記は読めずに<c>false</c>になる。</summary>
    private static bool TryParseVersion(string? text, [NotNullWhen(true)] out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var trimmed = text.Trim();
        if (trimmed.Length > 0 && (trimmed[0] is 'v' or 'V')) trimmed = trimmed[1..];
        return Version.TryParse(trimmed, out version);
    }
}
