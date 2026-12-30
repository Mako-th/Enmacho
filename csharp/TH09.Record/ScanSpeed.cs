using System.Globalization;
using TH09.Settings;

namespace TH09.Record;

/// <summary>走査の速さの設定と、そこから出す所要の見積もり。</summary>
/// <param name="NoDraw">ゲームの音と描画を止めるか。</param>
/// <param name="Fps">1秒に進めるフレーム数の上限。0なら上限なし。</param>
public readonly record struct ScanSpeed(bool NoDraw, int Fps)
{
    /// <summary>リプレイ1本ごとに足す秒数。メニューの操作と登録にかかる。</summary>
    public const double SecPerReplay = 1.0;

    /// <summary>1面の平均の長さ（フレーム）。</summary>
    /// <remarks>手元のリプレイ1,666本・2,485面の平均は19,713だった。</remarks>
    public const double FramesPerStage = 20000;

    /// <summary>音と描画を止めたときに出る速さ（fps）。1,891本の実測は約11,300で、見積もりが実際より短くならないように下げてある。</summary>
    public const double FullFpsNoDraw = 11000;

    /// <summary>描画したまま上限なしにしたときに出る速さ（fps）。描画したままvpatchの上限を6000にした実測の約4,300から下げてある。</summary>
    public const double FullFpsDraw = 4000;

    /// <summary>設定から作る。音と描画を止めるかどうかで、使う上限が変わる。</summary>
    /// <param name="noDraw">その回だけの指定。<c>null</c>なら設定の値。</param>
    /// <param name="fps">その回だけの指定。<c>null</c>なら設定の値。</param>
    public static ScanSpeed From(AppSettings settings, bool? noDraw = null, int? fps = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var stop = noDraw ?? settings.ScanNoDraw;
        return new(stop, fps ?? (stop ? settings.ScanFpsNoDraw : settings.ScanFps));
    }

    /// <summary>1面にかかる時間の見積もり（秒）。</summary>
    public double SecPerStage
    {
        get
        {
            var full = NoDraw ? FullFpsNoDraw : FullFpsDraw;
            return FramesPerStage / (Fps == 0 ? full : Math.Min(Fps, full));
        }
    }

    /// <summary>リプレイ1本にかかる時間の見積もり（秒）。面が0でも1面とみなす。</summary>
    public double Seconds(int stages) => SecPerReplay + SecPerStage * Math.Max(1, stages);

    /// <summary>約1,900本を走査するときの見積もり（時間）。1時間単位に丸める。画面の案内に出す。</summary>
    /// <remarks>1本あたりの面の数は平均の1.5とする。</remarks>
    public int HoursFor1900 =>
        Math.Max(1, (int)Math.Round((1900 * SecPerReplay + 1900 * 1.5 * SecPerStage) / 3600, MidpointRounding.AwayFromZero));

    /// <summary>走査の記録（<c>replay_scan_jobs.speed_setting</c>）に残す文字。</summary>
    public string Label =>
        "fps=" + Fps.ToString(CultureInfo.InvariantCulture) + (NoDraw ? " no_draw=1" : " no_draw=0");
}
