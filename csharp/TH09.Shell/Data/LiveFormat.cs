using System.Globalization;

namespace TH09.Shell.Data;

/// <summary>プレイタブと配信パネルの整形。</summary>
internal static class LiveFormat
{

    /// <summary>モード名。不明は<c>Unknown</c>。リプレイや履歴の一覧では<c>—</c>になる。</summary>
    public static string ModeOrUnknown(long? v) => v switch
    {
        0 => "Story", 1 => "Extra", 2 => "Match", _ => "Unknown",
    };

    /// <summary>難易度名。不明は<c>Unknown</c>。</summary>
    public static string DifficultyOrUnknown(long? v)
        => v is long i && i >= 0 && i < ReplayLabels.Difficulties.Length
            ? ReplayLabels.Difficulties[i]
            : "Unknown";

    /// <summary>ライフ。本体DBには実際の2倍の値（ゲームの値のまま）が入っているので2で割る。残機を出す<c>ReplayFormat.Lives</c>は割らない。</summary>
    public static string Life(double? v)
        => v is double d ? (d / 2).ToString("0.0", CultureInfo.InvariantCulture) : ReplayFormat.Missing;

    public static string Grouped(long v) => v.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>符号を付けた桁区切り。0には<c>+</c>を付ける。</summary>
    public static string SignedGrouped(long v)
        => (v < 0 ? "-" : "+") + Math.Abs(v).ToString("N0", CultureInfo.InvariantCulture);
}
