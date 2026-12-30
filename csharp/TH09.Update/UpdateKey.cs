namespace TH09.Update;

/// <summary>更新の目録の署名を検証する公開鍵。このexeが信頼する鍵はこれだけ。</summary>
/// <remarks>
/// 秘密鍵はリポジトリ直下の<c>keys\update_signing.key</c>にある。git・配布物・公開用のソースには入れない。
/// 鍵は<c>csharp/tools/update_sign</c>の<c>keygen</c>で作る。標準出力に出る公開鍵をここに貼ってビルドし直す。
/// 鍵を変えると、配布済みのバージョンは新しい鍵で署名した更新を受け付けない。
/// 検査用の鍵はここに書かない。検査ではソースを一時フォルダへコピーし、鍵を差し替えてビルドする。
/// </remarks>
internal static class UpdateKey
{
    /// <summary>P-256の公開鍵の点のXとYを並べた128桁の小文字の16進。</summary>
    /// <remarks>未設定なら「UNSET」と書く。そのままだと<see cref="UpdateManifest.Verify"/>が必ず失敗し、自動更新は何も書かずに止まる。</remarks>
    public const string PublicKeyHex =
        "88ffb7ccc977a0f02e69c401612fe0cc065ce0118dda19a5414e82ea615f63f72c4e6a95dfdd3acaa039a4e003be4567b3f322fe23581c0297a82fc937f74b73";
}
