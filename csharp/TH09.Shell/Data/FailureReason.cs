using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>本体DBへの書き込みに失敗した理由を画面に出す文にする。</summary>
/// <remarks>
/// 画面の言語にするのは本体DBの形式番号が合わずに断られた失敗だけ。ディスクや権限などの失敗はWindowsなどが作った文なので<see cref="Exception.Message"/>をそのまま返す。
/// ログには例外の日本語の文を書くのでこの関数を使わない。
/// </remarks>
internal static class FailureReason
{
    public static string Of(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return ex switch
        {
            SchemaTooNewException tooNew => L.T(SchemaVersion.TooNewTemplate, tooNew.DbVersion, tooNew.CodeVersion),
            SchemaNotUpgradedException notUpgraded =>
                L.T(SchemaVersion.NotUpgradedTemplate, notUpgraded.DbVersion, notUpgraded.CodeVersion),
            _ => ex.Message,
        };
    }
}
