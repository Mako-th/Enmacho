using System.Globalization;
using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>設定の「目標」タブ（TargetとWRの表）に並べる項目と、入力欄の文字列の変換。</summary>
/// <remarks>
/// 値はStory / Extraがスコア、Matchが時間。Matchの時間は内部ではフレーム数、入力欄と<c>EnmaCho.ini</c>では秒。
/// 入力するスコアはクリアボーナスを抜いた値。面のクリアボーナスは別の欄（<see cref="StreamTargetEntry.ClearBonus"/>）に入れる。
/// 利用者が動画から読むスコアはクリアボーナス込みなので2つを足した数も画面に出す（<see cref="WithClearBonus"/>）。
/// </remarks>
internal static class StreamTargetForm
{
    /// <summary><c>session_metadata.game_mode</c>の値。0 = Story、1 = Extra、2 = Match。</summary>
    public const long StoryMode = 0;

    /// <inheritdoc cref="StoryMode"/>
    public const long ExtraMode = 1;

    /// <inheritdoc cref="StoryMode"/>
    public const long MatchMode = 2;

    /// <summary>画面に並べるモード。</summary>
    /// <remarks>統計ではMatchを対CPU・ローカル・ネットの3つに分ける。目標はMatchで1つしか持たない。分けて並べると同じ値の欄が3つできてしまう。</remarks>
    public static readonly long[] Modes = [StoryMode, ExtraMode, MatchMode];

    /// <summary>Extraの難易度の番号。Extraにはこの1つしかない。</summary>
    public const long ExtraDifficulty = 4;

    /// <summary>Story / Matchの難易度。遊んでいない難易度の目標も先に入力できるよう4つとも並べる。</summary>
    public static readonly long[] Difficulties = [0, 1, 2, 3];

    /// <summary>Story / Extraの面の数。</summary>
    public const long StageCount = 9;

    /// <summary>Story / Extraで画面に並べるラウンドの数。Storyの<c>round_number</c>の最大が6。</summary>
    public const long StoryMaxRound = 6;

    /// <summary>Matchで画面に並べるラウンドの数。<c>round_number</c>の最大が3。</summary>
    public const long MatchMaxRound = 3;

    /// <summary>Matchの1秒のフレーム数。</summary>
    public const long FramesPerSecond = StreamTargets.MatchFramesPerSecond;

    /// <summary>未入力の欄の文字列。0とは区別する。</summary>
    public const string Empty = "";

    public static string ModeLabel(long mode) => LiveFormat.ModeOrUnknown(mode);

    public static string DifficultyLabel(long difficulty) =>
        LiveFormat.DifficultyOrUnknown(difficulty);

    public static IReadOnlyList<long> DifficultiesOf(long mode) =>
        mode == ExtraMode ? [ExtraDifficulty] : Difficulties;

    /// <summary>そのモードで選べる面。Matchには面がないので空（<c>stages.stage_number</c>もNULL）。</summary>
    public static IReadOnlyList<long> StagesOf(long mode)
    {
        if (mode == MatchMode) return [];
        var list = new List<long>();
        for (var i = 1L; i <= StageCount; i++) list.Add(i);
        return list;
    }

    public static long MaxRoundOf(long mode) => mode == MatchMode ? MatchMaxRound : StoryMaxRound;

    /// <summary>面全体（Matchではマッチ全体）の行の名前。入力する値は面が終わった時点の通しスコアなので、面全体で得たスコアと読める名前にしない。</summary>
    public static string WholeLabel(long mode) => mode == MatchMode ? L.T("マッチ全体") : L.T("面終了時");

    /// <summary>行の名前。<paramref name="round"/>が<c>null</c>なら面全体かマッチ全体の行。</summary>
    public static string RoundLabel(long mode, long? round) =>
        round is long r ? "R" + r.ToString(CultureInfo.InvariantCulture) : WholeLabel(mode);

    /// <summary>クリアボーナスの欄を出すか。Matchにはクリアボーナスがない。</summary>
    public static bool HasClearBonus(long mode) => mode != MatchMode;

    /// <summary>入力欄に添える単位。</summary>
    public static string UnitLabel(long mode) => mode == MatchMode ? L.T("秒") : L.T("スコア");

    /// <summary>内部の値を入力欄の文字列にする。<see cref="TryParse"/>で読み直しても同じ値になる。</summary>
    public static string Format(long mode, long? value)
    {
        if (value is not long v) return Empty;
        if (mode != MatchMode) return LiveFormat.Grouped(v);
        if (v % FramesPerSecond == 0)
            return LiveFormat.Grouped(v / FramesPerSecond);
        return (v / (double)FramesPerSecond).ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>クリアボーナスを入力欄の文字列にする。</summary>
    public static string FormatClearBonus(long? value) =>
        value is long v ? LiveFormat.Grouped(v) : Empty;

    /// <summary>入力欄の文字列を内部の値にする。空欄は未入力として受け付け、値を<c>null</c>にする。</summary>
    /// <remarks>
    /// 動画の文字をそのまま貼れるように全角の数字・コンマ・ピリオドを半角に直し、空白と桁区切りのコンマを除く。負の数は受け付けない。
    /// Matchは秒からフレーム数に直す。丸め方は<see cref="StreamTargets.Load"/>と同じ。
    /// </remarks>
    /// <param name="where">エラーの文に入れる欄の名前（<c>Story / Lunatic / 霊夢 / S7 / R2 の Target</c>など）。</param>
    /// <param name="error">受け付けない理由。読めたときは空。</param>
    /// <returns>受け付けたかどうか。</returns>
    public static bool TryParse(long mode, string text, string where, out long? value, out string error)
    {
        value = null;
        error = "";
        var typed = Halfwidth(text);
        var clean = typed.Replace(",", "");
        if (clean.Length == 0) return true;
        // 「90,5」のように小数点のつもりで打ったコンマを除くと905秒になるので断る
        if (mode == MatchMode && !CommasAreGrouping(typed))
        {
            error = L.T("{0}には0以上の秒数を入力してください: {1}", where, text);
            return false;
        }
        if (mode != MatchMode)
        {
            if (!long.TryParse(clean, NumberStyles.Integer, CultureInfo.InvariantCulture, out var score)
                || score < 0)
            {
                error = L.T("{0}には0以上のスコアを入力してください: {1}", where, text);
                return false;
            }
            value = score;
            return true;
        }
        if (!double.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out var sec)
            || double.IsNaN(sec) || double.IsInfinity(sec) || sec < 0)
        {
            error = L.T("{0}には0以上の秒数を入力してください: {1}", where, text);
            return false;
        }
        value = (long)Math.Round(sec * FramesPerSecond, MidpointRounding.AwayFromZero);
        return true;
    }

    /// <summary>クリアボーナスの欄を読む。読み方はスコアと同じ。</summary>
    public static bool TryParseClearBonus(string text, string where, out long? value, out string error)
        => TryParse(StoryMode, text, where, out value, out error);

    /// <summary>入力したスコアにクリアボーナスを足した数。動画に出ているスコアと同じになるはず。</summary>
    /// <remarks>どちらかが未入力なら<c>null</c>。0として足すと違う数を見せてしまう。Matchも<c>null</c>。</remarks>
    public static string? WithClearBonus(long mode, long? raw, long? clearBonus)
    {
        if (mode == MatchMode || raw is not long v || clearBonus is not long cb) return null;
        return LiveFormat.Grouped(v + cb);
    }

    /// <summary>Matchの入力欄の秒が配信パネルとプレイタブに出るときの文字列（<c>01:30.5</c>）。</summary>
    /// <remarks>入力は秒で表示は分秒なので入力欄の下に添えて見比べられるようにする。Story / Extraと未入力は<c>null</c>。</remarks>
    public static string? PanelText(long mode, long? raw)
        => mode == MatchMode && raw is long v ? ReplayFormat.FineFrames(v) : null;

    /// <summary><see cref="WithClearBonus"/>か<see cref="PanelText"/>の文字列の前に付ける見出し。</summary>
    public static string HintLabel(long mode) => mode == MatchMode ? L.T("配信パネル ") : L.T("見たまま ");

    /// <summary>全角の数字・コンマ・ピリオドを半角に直し、空白とタブを除く。</summary>
    private static string Halfwidth(string text)
    {
        var chars = new List<char>(text.Length);
        foreach (var ch in text)
        {
            if (ch is ' ' or '\t' or '　') continue;
            chars.Add(ch switch
            {
                >= '０' and <= '９' => (char)('0' + (ch - '０')),
                '，' => ',',
                '．' => '.',
                _ => ch,
            });
        }
        return new string([.. chars]);
    }

    /// <summary>コンマが3桁ごとの区切りになっているか。</summary>
    private static bool CommasAreGrouping(string text)
    {
        if (!text.Contains(',')) return true;
        var parts = text.Split('.');
        if (parts.Skip(1).Any(p => p.Contains(','))) return false;
        var groups = parts[0].Split(',');
        return groups[0].Length is >= 1 and <= 3 && groups.Skip(1).All(g => g.Length == 3);
    }
}
