using System.Globalization;
using TH09.Record.Generated;

namespace TH09.Rules;

/// <summary>記録の処理が使う判定と表示用の変換。状態は持たない。</summary>
public static class MonitorRules
{
    /// <summary>表から表示名を返す。表になければ<c>Unknown(値)</c>。</summary>
    public static string Name(System.Collections.Frozen.FrozenDictionary<int, string> map, long key)
    {
        var k = unchecked((int)key);
        // intに収まらない値は丸めると別の鍵に一致することがある。その場合は「表にない」とみなす
        if (k == key && map.TryGetValue(k, out var v)) return v;
        return "Unknown(" + key.ToString(CultureInfo.InvariantCulture) + ")";
    }

    /// <summary>キャラの表示名を返す。範囲外なら<c>Unknown(値)</c>。</summary>
    /// <remarks>イベントの<c>payload</c>に書く文字なので、画面用の表示（範囲外は<c>—</c>）とは分けている。</remarks>
    public static string Char(long i) =>
        i >= 0 && i < RecordLabels.Characters.Length
            ? RecordLabels.Characters[(int)i]
            : "Unknown(" + i.ToString(CultureInfo.InvariantCulture) + ")";

    /// <summary>フレーム数を<c>mm:ss.cc</c>にする（60フレーム = 1秒）。</summary>
    public static string FmtFrames(long f)
    {
        var m = f / 3600;
        var s = f / 60 % 60;
        var cs = (long)((f % 60) * 100 / 60);
        return m.ToString("00", CultureInfo.InvariantCulture) + ":"
             + s.ToString("00", CultureInfo.InvariantCulture) + "."
             + cs.ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary>対戦BGMの番号として正しいか。範囲外は、ゲームがまだBGMを決めていないとみなす。</summary>
    public static bool ValidBgmId(long value) => value is >= 0 and <= 13;

    /// <summary>コンボゲージの生の値を整える。</summary>
    /// <remarks>ゲームは残り時間を設定し直したときにこの値へ<c>-999999</c>を書く。ゲージの量ではないので0とみなす。</remarks>
    public static int NormalizeComboGauge(int value) =>
        value <= RecordLabels.ComboGaugeSentinelMax ? 0 : value;

    /// <summary>ゲージの値をfloat32のビット列にする。ゲームのメモリにある形のまま記録するため。</summary>
    public static long GaugeBits(double value) => BitConverter.SingleToUInt32Bits((float)value);

    /// <summary>同じ面か同じ対戦に次のラウンドがあるか。</summary>
    /// <remarks>Story / Extraは1Pが勝つまで同じ面を繰り返すので1Pの勝ち数だけを見る。Match（<paramref name="mode"/>が2）はどちらかが必要な数だけ勝てば終わる。</remarks>
    public static bool MoreRoundsToPlay(long mode, long p1Wins, long p2Wins, long roundsRequired) =>
        mode == 2 ? Math.Max(p1Wins, p2Wins) < roundsRequired : p1Wins < roundsRequired;
}
