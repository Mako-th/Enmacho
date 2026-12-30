using System.Globalization;

namespace TH09.Drive;

/// <summary>走査まわりの出力で使う文字の小さな変換。<c>using static</c>で使う。</summary>
internal static class DriveText
{
    /// <summary>改行（LF）1文字。</summary>
    /// <remarks>
    /// 検査が出力を文字列で比べるのでOSで変わる<see cref="System.Environment.NewLine"/>は使わない。
    /// 円記号を含む文字列をソースに書かないように文字コードの10から作る。
    /// </remarks>
    public static readonly string Lf = ((char)10).ToString();

    public static string Num(long value) => value.ToString(CultureInfo.InvariantCulture);
}
