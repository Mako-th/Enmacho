using System.Globalization;
using System.Runtime.Versioning;
using TH09.Record;

namespace TH09.Drive;

/// <summary>セーブデータの比較結果を出力する。</summary>
/// <remarks><c>--compare-save-data</c>（<see cref="SaveDataCommand.RunCompare"/>）と、走査の終わりの比較（<see cref="ScanSaveData"/>）の両方が使う。</remarks>
[SupportedOSPlatform("windows")]
internal static class SaveDataCompareReport
{
    /// <summary>変更・追加・削除のそれぞれで、名前を出すファイルの上限。残りは「ほかN本」とまとめる。</summary>
    private const int DetailLimit = 20;

    /// <summary>走査がスロットのフォルダに置く一時ファイルか。正常に終われば残らない。残っていたら走査の後始末が終わっていない。</summary>
    public static bool IsScanTemp(string key)
        => key.EndsWith(ReplaySlots.BackupSuffix, StringComparison.OrdinalIgnoreCase)
           || key.EndsWith(ReplaySlots.OwnedSuffix, StringComparison.OrdinalIgnoreCase)
           || key.EndsWith(ReplaySlots.TempSuffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>件数の1行と変更・追加・削除されたファイルの名前を出す。</summary>
    public static void Write(TextWriter w, SaveDataComparison c)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(c);
        w.WriteLine(ScanProgressLines.SaveDataCompareLine(c.Changed.Count, c.Added.Count, c.Removed.Count,
                                                          c.Checked, c.ScanLeftovers.Count));
        Detail(w, "変更", c.Changed);
        Detail(w, "追加", c.Added);
        Detail(w, "削除", c.Removed);
    }

    private static void Detail(TextWriter w, string kind, IReadOnlyList<string> keys)
    {
        foreach (var k in keys.Take(DetailLimit)) w.WriteLine("  " + kind + ": " + k);
        if (keys.Count > DetailLimit)
            w.WriteLine("  " + kind + ": ほか" + (keys.Count - DetailLimit).ToString(CultureInfo.InvariantCulture) + "本");
    }
}
