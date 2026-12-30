using System.Collections.Frozen;
using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Data.Sqlite;
using TH09.Record;
using TH09.Record.Generated;
using TH09.Replay;

using Cols = TH09.Generated.DbColumns;
using IOPath = System.IO.Path;
using static TH09.Drive.DriveText;

namespace TH09.Drive;

/// <summary><c>replays</c>の1行のうち対象選びと表示に使う列。</summary>
/// <param name="IsOwn">自分のリプレイなら1、他人のリプレイなら0。<c>is_own</c>列ではなく<see cref="ScanTargets.OwnFlag"/>で決めた値。</param>
public sealed record ReplayRow(long ReplayId, long? Mode, long? Difficulty,
                               long? P1Char, long? IsOwn, string? DecodedJson);

/// <summary>走査の対象になったリプレイ1本。</summary>
/// <param name="Path">走査に使うファイル。</param>
/// <param name="Decoded"><c>decoded_json</c>を読んだもの。</param>
/// <param name="Stages">1P側の面。</param>
/// <param name="Done">走査済みか。</param>
[SupportedOSPlatform("windows")]
public sealed record ScanTarget(long ReplayId, ReplayRow Row, string Path,
                                CanonJson.Node Decoded,
                                IReadOnlyList<ReplayStages.P1Stage> Stages, bool Done);

/// <summary>走査の対象を絞る条件。全部を満たすリプレイだけが対象になる。</summary>
/// <remarks><c>--list</c>・<c>--dry-run</c>・<c>--batch</c>はどれもこの条件を<see cref="ScanTargets.SelectTargets"/>に渡して対象を選ぶ。予定に出した対象と実際に走査する対象が食い違わないようにするため。</remarks>
/// <param name="Dirs">このフォルダの下にあるものだけ。空なら絞らない。</param>
/// <param name="Recurse"><paramref name="Dirs"/>のサブフォルダの中も含めるかどうか。</param>
/// <param name="Modes">このモードのものだけ（0 = Story、1 = Extra、2 = Match）。空なら絞らない。</param>
/// <param name="Own">自分のリプレイだけ。</param>
/// <param name="MinStages">1P側の面の数がこの値以上のものだけ。0なら絞らない。</param>
/// <param name="SkipDone">走査済みのものを除く。</param>
/// <param name="Limit">本数の上限。nullか0なら上限なし。<c>--max</c>の値を入れる。<c>--list</c>のときだけは表示件数の<c>--limit</c>を入れる。</param>
/// <param name="Order">並べ方。<see cref="ScanTargets.OrderId"/>・<see cref="ScanTargets.OrderSize"/>・<see cref="ScanTargets.OrderMtime"/>のどれか。</param>
/// <param name="Chars">1Pか2Pがこのキャラのものだけ。空なら絞らない。</param>
/// <param name="Difficulties">この難易度のものだけ。空なら絞らない。</param>
/// <param name="MatchKinds">Matchのうちこの対戦区分のものだけ。空なら絞らない。
/// StoryとExtraには対戦区分がないので除かない。対戦区分を読めなかったMatchも除かない。除くと件数が足りない理由が利用者に分からないため。</param>
/// <param name="MinRecordVersion">Layer 0の記録のバージョンがこの値以上のものを除く。途中で止まった再走査を続きから始めるために使う。nullか0なら除かない。</param>
/// <param name="Layer0Path"><paramref name="MinRecordVersion"/>を調べるLayer 0。nullなら<see cref="Paths.Default"/>のもの。</param>
/// <param name="IncludeHigan">HiganRToolのリプレイ（末尾にタグがHGRTのUSERチャンクがある）も対象にする。</param>
/// <param name="IncludeThprac">thpracのリプレイ（末尾のUSERチャンクのタグがPRACで本文がJSON）も対象にする。</param>
/// <param name="SkipUnrepairedHigan">HiganRTool v1.0.0以前で保存して修復していないリプレイ（<see cref="FixedCopies.SqlUnrepaired"/>）を除く。本番の値は<see cref="ScanCommand.SharedFilter"/>が設定から入れる。</param>
/// <param name="FailedLast">前回の走査で記録できなかったものを最後に並べる。一括走査は失敗が続くと止まるので、失敗するものが先頭に並んだままだと残りをいつまでも走査できないため。本番では<see cref="ScanCommand.SharedFilter"/>がtrueにする。</param>
public sealed record ScanFilter(
    IReadOnlyList<string>? Dirs = null,
    bool Recurse = true,
    IReadOnlyList<long>? Modes = null,
    bool Own = false,
    int MinStages = 0,
    bool SkipDone = true,
    int? Limit = null,
    string Order = ScanTargets.OrderId,
    IReadOnlyList<long>? Chars = null,
    IReadOnlyList<long>? Difficulties = null,
    IReadOnlyList<MatchSides>? MatchKinds = null,
    int? MinRecordVersion = null,
    string? Layer0Path = null,
    bool IncludeHigan = false,
    bool IncludeThprac = false,
    bool SkipUnrepairedHigan = false,
    bool FailedLast = false);

/// <summary>走査の対象を選び、一覧や予定を出す。</summary>
/// <remarks>本体DBもLayer 0も読むだけで変更しない。</remarks>
[SupportedOSPlatform("windows")]
public static class ScanTargets
{
    /// <summary><c>replay_id</c>の小さい順。</summary>
    public const string OrderId = "id";

    /// <summary>ファイルの小さい順。</summary>
    public const string OrderSize = "size";

    /// <summary>更新時刻の古い順。</summary>
    public const string OrderMtime = "mtime";

    /// <summary>復号できたリプレイの<c>replays.decode_status</c>の値。復号する側（TH09.Replayの<c>ReplayDecode</c>）が書く値とそろえる。</summary>
    public const string DecodedStatus = "decoded";

    /// <summary>最後まで記録できた走査の<c>replay_scan_items.status</c>の値。<see cref="CaptureStatus.Captured"/>とそろえる。</summary>
    public const string CapturedStatus = "captured";

    /// <summary>見出しの罫線の幅（文字数）。</summary>
    public const int RuleWidth = 72;

    /// <summary><c>--limit</c>を指定しないときの表示件数。</summary>
    public const int DefaultShow = 30;

    // 対象選択

    /// <summary>走査済みか。</summary>
    /// <remarks>
    /// 次のどちらかなら走査済み。
    /// - 走査で作ったマッチが紐付いている（<c>session_replays</c>）
    /// - 作業履歴（<c>replay_scan_items</c>）に最後まで記録できて突合も一致した行があり、そのマッチが残っている
    /// 履歴からマッチを消すと作業履歴の<c>session_id</c>がNULLになる。その行は数えないので、リプレイはまた対象になる。
    /// </remarks>
    public static bool AlreadyScanned(SqliteConnection conn, long replayId)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"SELECT 1 FROM {Cols.SessionReplays.Table}"
                            + $" WHERE {Cols.SessionReplays.ReplayId}=$0"
                            + $" AND {Cols.SessionReplays.LinkMethod}=$1";
            cmd.Parameters.AddWithValue("$0", replayId);
            cmd.Parameters.AddWithValue("$1", RecordLabels.ScanLinkMethod);
            if (cmd.ExecuteScalar() is not null) return true;
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"SELECT 1 FROM {Cols.ReplayScanItems.Table}"
                            + $" WHERE {Cols.ReplayScanItems.ReplayId}=$0"
                            + $" AND {Cols.ReplayScanItems.Status}=$1"
                            + $" AND {Cols.ReplayScanItems.VerifyStatus}=$2"
                            + $" AND {Cols.ReplayScanItems.SessionId} IS NOT NULL";
            cmd.Parameters.AddWithValue("$0", replayId);
            cmd.Parameters.AddWithValue("$1", CapturedStatus);
            cmd.Parameters.AddWithValue("$2", VerifySession.StatusOk);
            return cmd.ExecuteScalar() is not null;
        }
    }

    /// <summary>修復のコピーを元のリプレイの代わりに走査できるか（復号できていてファイルがある）。</summary>
    /// <remarks>falseなら元のリプレイを対象から外さない。外すとその試合がどちらからも走査されなくなるため。</remarks>
    internal static bool CopyIsUsable(SqliteConnection conn, long copyId)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"SELECT {Cols.Replays.DecodeStatus} FROM {Cols.Replays.Table}"
                            + $" WHERE {Cols.Replays.ReplayId}=$0";
            cmd.Parameters.AddWithValue("$0", copyId);
            if (!string.Equals(cmd.ExecuteScalar() as string, DecodedStatus, StringComparison.Ordinal))
                return false;
        }
        return ExistingPaths(conn, copyId).Count > 0;
    }

    /// <summary>バックアップするリプレイの一覧。読み込めなければ走査もバックアップも止める。</summary>
    /// <remarks>途中まで読んだ一覧でバックアップを取ると、抜けたリプレイがあっても完成したバックアップとみなされる。</remarks>
    internal static List<string> ReplayFilesFor(SqliteConnection conn, Paths paths)
    {
        try
        {
            return Repository.CurrentReplayFiles(conn, paths);
        }
        catch (SqliteException exc)
        {
            throw new ScanSetupFailed("エラー: バックアップするリプレイの一覧を本体DBから読み込めませんでした。"
                                      + "本体DBを確認してください（" + exc.Message + "）。");
        }
    }

    /// <summary>走査の記録を消してよい元のリプレイ。走査できる修復のコピーがあり、元とコピーの両方が走査済みのもの。</summary>
    /// <remarks>
    /// コピーが走査済みになるまでは含めない。先に元の記録を消すとコピーを走査できなかったときにその試合の記録がなくなるため。
    /// 実際に消すのは<see cref="ScanOne.ClearSupersededOriginals"/>。
    /// </remarks>
    public static IReadOnlyList<long> SupersededScannedOriginals(SqliteConnection conn)
    {
        ArgumentNullException.ThrowIfNull(conn);
        var result = new List<long>();
        foreach (var (original, copy) in FixedCopies.Read(conn).OrderBy(kv => kv.Key))
        {
            if (!AlreadyScanned(conn, original)) continue;
            if (!CopyIsUsable(conn, copy)) continue;
            if (!AlreadyScanned(conn, copy)) continue;
            result.Add(original);
        }
        return result;
    }

    /// <summary>走査に使うファイル。実在するものがなければnull。</summary>
    /// <remarks>ファイルを移動すると本体DBに古いパスが残るので、登録されたパスのうち実在する最初のものを返す。</remarks>
    public static string? CurrentPath(SqliteConnection conn, long replayId, Paths? paths = null)
    {
        var all = ExistingPaths(conn, replayId, paths);
        return all.Count > 0 ? all[0] : null;
    }

    /// <summary>リプレイの置き場所のうち実在するものを全部返す。現在の置き場所（<c>is_current</c>）が先で、その中では新しく登録したものが先。</summary>
    /// <remarks>アプリ自身のデータのフォルダにあるものは除く。バックアップの中のリプレイを選ぶと走査が古いバックアップを消したときに一緒に消えて<c>FileNotFoundException</c>になるため。</remarks>
    /// <param name="paths">アプリ自身のデータのフォルダを調べるのに使う。nullなら<see cref="Paths.Default"/>。</param>
    internal static List<string> ExistingPaths(SqliteConnection conn, long replayId, Paths? paths = null)
    {
        var p = paths ?? Paths.Default;
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Cols.ReplayPaths.FullPath} FROM {Cols.ReplayPaths.Table}"
                        + $" WHERE {Cols.ReplayPaths.ReplayId}=$0"
                        + $" ORDER BY {Cols.ReplayPaths.IsCurrent} DESC,"
                        + $" {Cols.ReplayPaths.ReplayPathId} DESC";
        cmd.Parameters.AddWithValue("$0", replayId);
        var result = new List<string>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r.IsDBNull(0)) continue;
            var path = r.GetString(0);
            if (p.IsUnderAppDataRoot(path)) continue;
            if (File.Exists(path)) result.Add(path);
        }
        return result;
    }

    /// <summary><c>--chars 1,13</c>を<c>[1, 13]</c>にする。空ならnull（絞らない）。</summary>
    /// <exception cref="FormatException">数でない文字列。</exception>
    public static IReadOnlyList<long>? CharsArg(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return null;
        var seen = new HashSet<long>();
        var outList = new List<long>();
        foreach (var part in raw.Split(','))
        {
            if (part.Trim().Length == 0) continue;
            if (!long.TryParse(part.Trim(), NumberStyles.AllowLeadingSign,
                               CultureInfo.InvariantCulture, out var v))
                throw new ScanUsageError("取れない値です（キャラは番号で書いてください）: " + part.Trim());
            if (seen.Add(v)) outList.Add(v);
        }
        return outList.Count == 0 ? null : outList;
    }

    /// <summary><c>--difficulty 3,Lunatic</c>を<c>[3]</c>にする。空ならnull（絞らない）。</summary>
    /// <remarks>数でも表示名でも書ける。数は表にない値も受ける。表にない難易度のリプレイも選べるようにするため。</remarks>
    /// <exception cref="ScanUsageError">数でも表示名でもない文字列。</exception>
    public static IReadOnlyList<long>? DifficultyArg(string? raw)
        => LabelArg(raw, RecordLabels.Difficulties, "--difficulty", DifficultyChoices);

    /// <summary><c>--mode 0,2</c>や<c>--mode Story,Match</c>を<c>[0, 2]</c>にする。空ならnull（絞らない）。</summary>
    /// <remarks>書き方は<see cref="DifficultyArg"/>と同じ。</remarks>
    /// <exception cref="ScanUsageError">数でも表示名でもない文字列。</exception>
    public static IReadOnlyList<long>? ModesArg(string? raw)
        => LabelArg(raw, RecordLabels.Modes, "--mode", ModeChoices);

    /// <summary>カンマで区切った数か表示名を数の一覧にする。</summary>
    private static IReadOnlyList<long>? LabelArg(string? raw, IEnumerable<KeyValuePair<int, string>> labels,
                                                 string option, Func<string> choices)
    {
        if (string.IsNullOrEmpty(raw)) return null;
        var seen = new HashSet<long>();
        var outList = new List<long>();
        foreach (var part in raw.Split(','))
        {
            var text = part.Trim();
            if (text.Length == 0) continue;
            long value;
            if (long.TryParse(text, NumberStyles.AllowLeadingSign,
                              CultureInfo.InvariantCulture, out var n))
            {
                value = n;
            }
            else
            {
                var hit = labels
                    .Where(kv => string.Equals(kv.Value, text, StringComparison.OrdinalIgnoreCase))
                    .Select(kv => (long?)kv.Key).FirstOrDefault();
                value = hit ?? throw new ScanUsageError(
                    "取れない値です（" + option + " は" + choices() + "か数）: " + text);
            }
            if (seen.Add(value)) outList.Add(value);
        }
        return outList.Count == 0 ? null : outList;
    }

    /// <summary><c>--match-kind</c>に書ける語と対戦区分。</summary>
    /// <remarks>画面の呼び名（人対式など）とは別の語にしている。この語はログに残り、後でプログラムが読むため。</remarks>
    public static readonly (string Word, MatchSides Kind)[] MatchKindWords =
    [
        ("human-vs-human", MatchSides.HumanVsHuman),
        ("human-vs-cpu", MatchSides.HumanVsCpu),
        ("cpu-vs-human", MatchSides.CpuVsHuman),
        ("cpu-vs-cpu", MatchSides.CpuVsCpu),
    ];

    /// <summary><c>--match-kind human-vs-human,cpu-vs-cpu</c>を対戦区分の一覧にする。空ならnull（絞らない）。</summary>
    /// <remarks>
    /// 語でも数でも書ける。数はゲームのメニューの選択値と同じ（式はCPUのこと）。
    /// 0 = 人対人
    /// 1 = 人対式
    /// 2 = 式対人
    /// 3 = 式対式
    /// <c>--mode</c>や<c>--difficulty</c>と違い、表にない数はエラーにする。対戦区分はこの4つだけなので、ほかの数を受けても当てはまるリプレイがない。
    /// </remarks>
    /// <exception cref="ScanUsageError">語でも0〜3の数でもない文字列。</exception>
    public static IReadOnlyList<MatchSides>? MatchKindsArg(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return null;
        var seen = new HashSet<MatchSides>();
        var outList = new List<MatchSides>();
        foreach (var part in raw.Split(','))
        {
            var text = part.Trim();
            if (text.Length == 0) continue;
            MatchSides value;
            if (long.TryParse(text, NumberStyles.AllowLeadingSign,
                              CultureInfo.InvariantCulture, out var n))
            {
                value = n is >= 0 and <= int.MaxValue && Enum.IsDefined((MatchSides)(int)n)
                    ? (MatchSides)(int)n
                    : throw new ScanUsageError(
                        "取れない値です（--match-kind は" + MatchKindChoices() + "）: " + text);
            }
            else
            {
                var hit = MatchKindWords
                    .Where(p => string.Equals(p.Word, text, StringComparison.OrdinalIgnoreCase))
                    .Select(p => (MatchSides?)p.Kind).FirstOrDefault();
                value = hit ?? throw new ScanUsageError(
                    "取れない値です（--match-kind は" + MatchKindChoices() + "）: " + text);
            }
            if (seen.Add(value)) outList.Add(value);
        }
        return outList.Count == 0 ? null : outList;
    }

    public static string MatchKindChoices() =>
        string.Join(" / ", MatchKindWords.Select(p => Num((int)p.Kind) + "=" + p.Word));

    /// <summary>対戦区分を<c>--match-kind</c>の語にする。表にない値は数のまま返す。</summary>
    public static string MatchKindWord(MatchSides kind)
    {
        foreach (var (word, k) in MatchKindWords)
        {
            if (k == kind) return word;
        }
        return Num((int)kind);
    }

    public static string ModeChoices() =>
        string.Join(" / ", RecordLabels.Modes.OrderBy(kv => kv.Key)
                                       .Select(kv => Num(kv.Key) + "=" + kv.Value));

    public static string DifficultyChoices() =>
        string.Join(" / ", RecordLabels.Difficulties.OrderBy(kv => kv.Key)
                                       .Select(kv => Num(kv.Key) + "=" + kv.Value));

    /// <summary>走査の対象を選ぶ。</summary>
    /// <param name="warn">Layer 0が見つからないときの警告を出す関数。</param>
    public static IReadOnlyList<ScanTarget> SelectTargets(
        SqliteConnection conn, ScanFilter filter, Action<string>? warn = null) =>
        SelectTargets(conn, filter, warn, out _);

    /// <summary>走査の対象を選び、条件ごとに除いた本数も返す。</summary>
    /// <param name="counts">対象がない理由や除いた本数を利用者に知らせるのに使う。</param>
    public static IReadOnlyList<ScanTarget> SelectTargets(
        SqliteConnection conn, ScanFilter filter, Action<string>? warn, out SelectionCounts counts)
    {
        var rows = ReadRows(conn, filter);
        var dirs = (filter.Dirs ?? []).Select(IOPath.GetFullPath).ToList();

        // 記録のバージョンは本体DBにないのでLayer 0を開いて読む
        var doneVersion = Truthy(filter.MinRecordVersion)
            ? Layer0MinRecordVersions(filter.Layer0Path ?? Paths.Default.Layer0Db, warn)
            : null;

        // 修復のコピーがあるリプレイ（元のreplay_id → コピーのreplay_id）。同じ試合なのでコピーだけを走査する
        var fixedPairs = FixedCopies.Read(conn);
        IReadOnlySet<long> unrepaired = filter.SkipUnrepairedHigan ? FixedCopies.ReadUnrepaired(conn) : new HashSet<long>();
        var targets = new List<ScanTarget>();
        // リプレイは最初に外れた条件でだけ数える。1本を2回数えるとSelectionCounts.Residualが0にならない
        var dropMinStages = 0;
        var dropMatchKind = 0;
        var dropNoFile = 0;
        var dropDir = 0;
        var dropFixedOriginal = 0;
        var dropDone = 0;
        var dropVersion = 0;
        var dropHigan = 0;
        var dropThprac = 0;
        var dropUnrepaired = 0;
        foreach (var row in rows)
        {
            var decoded = ReplayStages.Parse(row.DecodedJson);
            var stages = ReplayStages.P1Stages(decoded);
            if (filter.MinStages != 0 && stages.Count < filter.MinStages) { dropMinStages++; continue; }
            // 対戦区分はdecoded_jsonを読まないと分からないのでSQLでは絞れない。対戦区分がないものは除かない（理由はScanFilterのMatchKinds）
            if (filter.MatchKinds is { Count: > 0 } kinds
                && ReplayStages.MatchSidesOf(decoded) is { } sides
                && !kinds.Contains(sides)) { dropMatchKind++; continue; }
            var existing = ExistingPaths(conn, row.ReplayId);
            if (existing.Count == 0) { dropNoFile++; continue; }
            var path = PickPath(existing, dirs, filter.Recurse);
            if (path is null) { dropDir++; continue; }
            // 走査済みかどうかより先に調べる。走査済みも対象にする走査モードでも、コピーがあれば元は走査しない
            if (fixedPairs.TryGetValue(row.ReplayId, out var copyId) && CopyIsUsable(conn, copyId))
            {
                dropFixedOriginal++;
                continue;
            }
            // 外部ツールのリプレイはどの走査モードでも除く。種類はファイルの末尾を読んで調べるので、両方とも対象にするなら読まない
            if (!filter.IncludeHigan || !filter.IncludeThprac)
            {
                // 両方の印があるリプレイは、どちらかを対象にしないなら除く。途中の面から始まる練習のリプレイは、再生するとゲームが落ちる（0x004208E6）
                var kind = ReplayTrailer.OfFile(path);
                if (kind.HasFlag(ReplayTrailerKind.Thprac) && !filter.IncludeThprac) { dropThprac++; continue; }
                if (kind.HasFlag(ReplayTrailerKind.Higan) && !filter.IncludeHigan) { dropHigan++; continue; }
            }
            // これも走査済みかどうかより先に調べ、どの走査モードでも除く
            if (unrepaired.Contains(row.ReplayId)) { dropUnrepaired++; continue; }
            var done = AlreadyScanned(conn, row.ReplayId) || ScanOrphanSweep.MismatchDone(conn, row.ReplayId);
            if (filter.SkipDone && done) { dropDone++; continue; }
            // 走査で作った記録のバージョンだけを見る。実プレイの記録が新しくても走査し直したことにはならない
            if (doneVersion is not null
                && ScanLinkedSessionIds(conn, row.ReplayId).Any(
                    s => doneVersion.TryGetValue(s, out var v) && v >= filter.MinRecordVersion!.Value))
                { dropVersion++; continue; }
            targets.Add(new ScanTarget(row.ReplayId, row, path, decoded, stages, done));
        }

        counts = new SelectionCounts(rows.Count, dropMinStages, dropMatchKind, dropNoFile,
                                     dropDir, dropDone, dropVersion, targets.Count, dropFixedOriginal,
                                     dropHigan, dropThprac, dropUnrepaired);

        IReadOnlyList<ScanTarget> ordered = filter.Order switch
        {
            // 大きさや更新時刻が同じものはreplay_idの順のまま（OrderByは同じ値の順を変えない）
            OrderSize => targets.OrderBy(SizeOf).ToList(),
            OrderMtime => targets.OrderBy(MTimeOf).ToList(),
            _ => targets,
        };
        if (filter.FailedLast) ordered = ordered.OrderBy(t => FailedLastTime(conn, t.ReplayId)).ToList();
        return Truthy(filter.Limit) ? Slice(ordered, filter.Limit!.Value) : ordered;
    }

    /// <summary>対象を選ぶときに条件ごとに除いた本数。</summary>
    /// <remarks>1本のリプレイは最初に外れた条件でだけ数える。モード・難易度・キャラ・自分のリプレイで除いた本数は分けて数えていない。</remarks>
    /// <param name="SqlRows">復号できていて、モード・難易度・キャラ・自分のリプレイの条件を満たした本数。ほかの本数はこの中から除いたもの。</param>
    /// <param name="DroppedNoFile">実在するファイルがなかった本数。</param>
    /// <param name="DroppedDir"><c>--dir</c>の下になかった本数。</param>
    /// <param name="DroppedVersion">Layer 0の記録が<c>--min-record-version</c>以上だった本数。</param>
    /// <param name="DroppedFixedOriginal">修復のコピーの方を走査するので除いた元のリプレイの本数。</param>
    /// <param name="DroppedUnrepaired">HiganRTool v1.0.0以前で保存して修復していないので除いた本数。</param>
    public sealed record SelectionCounts(
        int SqlRows, int DroppedMinStages, int DroppedMatchKind, int DroppedNoFile,
        int DroppedDir, int DroppedDone, int DroppedVersion, int Selected, int DroppedFixedOriginal = 0,
        int DroppedHigan = 0, int DroppedThprac = 0, int DroppedUnrepaired = 0)
    {
        /// <summary>条件ごとの本数の合計と<see cref="SqlRows"/>の差。0でなければ数え方に誤りがある。</summary>
        public int Residual => SqlRows - (DroppedMinStages + DroppedMatchKind + DroppedNoFile
                                          + DroppedDir + DroppedFixedOriginal + DroppedHigan
                                          + DroppedThprac + DroppedUnrepaired + DroppedDone
                                          + DroppedVersion + Selected);
    }

    /// <summary>外部ツールのリプレイを除いた本数を知らせる行。どちらも0本ならnull。</summary>
    /// <remarks>対象があるときにも出す。<see cref="DescribeZeroCounts"/>は対象が0件のときしか出ないため。</remarks>
    public static string? DescribeTrailerDrops(SelectionCounts c)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (c.DroppedHigan == 0 && c.DroppedThprac == 0) return null;
        return TrailerDropsPrefix + "HiganRToolのリプレイ" + Num(c.DroppedHigan) + "本 / thpracのリプレイ"
             + Num(c.DroppedThprac) + "本（走査のウィンドウの「…も走査」で対象にできます）";
    }

    /// <summary>修復していないリプレイを除いた本数を知らせる行。0本ならnull。対象があるときにも出す。</summary>
    public static string? DescribeUnrepairedDrops(SelectionCounts c)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (c.DroppedUnrepaired == 0) return null;
        return TrailerDropsPrefix + "HiganRTool v1.0.0以前で保存した未修復のリプレイ" + Num(c.DroppedUnrepaired)
             + "本（リプレイ修復ツールで直すと走査できます）";
    }

    /// <summary>除いたリプレイの本数を知らせる行の先頭の文。</summary>
    public const string TrailerDropsPrefix = "走査から外したリプレイ: ";

    /// <summary>対象が0件のときに条件ごとの本数を知らせる行。アプリ本体も読む。</summary>
    public static string DescribeZeroCounts(SelectionCounts c) =>
        ScanProgressLines.ZeroTargetsLine(new ScanProgressLines.ZeroTargetCounts(
            c.SqlRows, c.DroppedMinStages, c.DroppedMatchKind, c.DroppedNoFile, c.DroppedDir,
            c.DroppedFixedOriginal, c.DroppedDone, c.DroppedVersion, c.Selected, c.Residual,
            c.DroppedHigan, c.DroppedThprac, c.DroppedUnrepaired));

    /// <summary>走査にかかる時間の見積もり（秒）。</summary>
    public static double EstimateSeconds(IEnumerable<ScanTarget> targets, ScanSpeed speed) =>
        targets.Sum(t => speed.Seconds(t.Stages.Count));

    // 出力

    /// <summary>リプレイ1本を表す行。<c>--list</c>と走査の見出しに出す。</summary>
    /// <remarks>モードと難易度は表にない値も<c>?</c>と出す。キャラが<c>?</c>になるのはNULLのときだけで、表にない値は<c>Unknown(値)</c>と出す。検査が文字を比べるのでこの違いを直さない。</remarks>
    public static string DescribeReplay(ReplayRow row, int stages)
    {
        var chr = row.P1Char is long c ? MonitorRules.Char(c) : "?";
        return "replay_id=" + Num(row.ReplayId)
             + "  " + LabelOf(RecordLabels.Modes, row.Mode)
             + "  " + LabelOf(RecordLabels.Difficulties, row.Difficulty)
             + "  " + chr
             + "  stages=" + Num(stages) + "  " + (Truthy(row.IsOwn) ? "自分" : "他人");
    }

    /// <summary>番号に対応する表示名。表になければ<c>?</c>。</summary>
    internal static string LabelOf(FrozenDictionary<int, string> map, long? key)
    {
        if (key is not long k) return "?";
        var i = unchecked((int)k);
        // intに入らない値は上の桁が切り捨てられ、別の番号の表示名になってしまうので「?」を返す
        if (i != k) return "?";
        return map.TryGetValue(i, out var v) ? v : "?";
    }

    /// <summary>走査の予定（対象・所要時間・ファイル操作）を出す（<c>--dry-run</c>）。再生はしない。</summary>
    /// <remarks><c>--limit</c>（<paramref name="show"/>）で減らすのは表示だけ。本数や時間は全部の対象で計算する。対象選びや計算にも使うと、予定に出る本数が実際に走査する本数より少なくなるため。</remarks>
    /// <param name="filter">対象を選ぶのに使った条件。見出しに出す。</param>
    /// <param name="show">対象を何件まで並べるか。0なら<see cref="DefaultShow"/>。</param>
    /// <param name="slot">走査に使うスロットの番号。</param>
    /// <param name="replayDir">ゲームのreplayフォルダ。見つからなければnull。</param>
    /// <param name="plan">選んだ走査モード。nullなら見出しの文を<paramref name="rescan"/>から決める。</param>
    /// <param name="noDraw">再生中にゲームの描画を止めるか。所要時間の見積もりに使う。</param>
    /// <returns>出した内容の要約。呼び手が<see cref="ScanProgressLines.ScanPlanLine"/>の行にしてアプリ本体へ渡す。ここで出すと、この関数の出力を期待値と比べる検査が一致しなくなる。</returns>
    public static ScanProgressLines.ScanPlanSummary WriteDryRun(
        TextWriter w, IReadOnlyList<ScanTarget> targets, ScanFilter filter, bool rescan, int show,
        int slot, string? replayDir, ScanRunPlan? plan = null, ScanSpeed speed = default)
    {
        var doneNote = plan is not null ? plan.DoneNote
            : rescan ? "--rescan あり＝記録済みもやり直す" : "--rescan なし＝記録済みは除外";
        w.Write(new string('=', RuleWidth) + "\n");
        w.Write("対象" + Num(targets.Count) + "件（" + doneNote + "）\n");
        if (Truthy(filter.MinRecordVersion))
            w.Write("  --min-record-version " + Num(filter.MinRecordVersion!.Value)
                    + ": Layer 0が既にこのバージョン以上のものは飛ばす（再開）\n");
        if (Truthy(filter.Limit))
            w.Write("  --max " + Num(filter.Limit!.Value) + ": 上限を掛けている\n");
        if (filter.Dirs is { Count: > 0 } dirs)
            w.Write("フォルダ指定: " + string.Join(", ", dirs)
                    + "（" + (filter.Recurse ? "配下も含む" : "直下のみ") + "）\n");
        // 内訳は対戦区分で絞ったときだけ出す。対戦区分がないリプレイも対象に残るので「区分なし」の本数を必ず並べる
        if (filter.MatchKinds is { Count: > 0 })
        {
            var counted = 0L;
            var parts = new List<string>();
            foreach (var (word, kind) in MatchKindWords)
            {
                var n = targets.Count(t => ReplayStages.MatchSidesOf(t.Decoded) == kind);
                counted += n;
                parts.Add(word + " " + Num(n));
            }
            var none = targets.Count(t => ReplayStages.MatchSidesOf(t.Decoded) is null);
            counted += none;
            w.Write("対戦区分の内訳: " + string.Join(" / ", parts)
                    + " / 区分なし" + Num(none) + "（Story・Extraと、読めなかったMatch）"
                    + "  ——残差" + Num(counted - targets.Count) + "\n");
        }
        w.Write(new string('=', RuleWidth) + "\n");

        var slots = targets.Select(t => (Target: t, Slot: SlotIfIn(t.Path, replayDir))).ToList();
        var inSlot = slots.Count(x => x.Slot is not null);
        var shown = show != 0 ? show : DefaultShow;
        foreach (var (t, n) in Slice(slots, shown))
        {
            w.Write("  replay_id=" + Pad(Num(t.ReplayId), 5)
                    + " stages=" + Pad(Num(t.Stages.Count), 2)
                    + " " + Pad(IOPath.GetFileName(t.Path), 40)
                    + " " + (n is int s
                             ? "スロット" + Pad2(s) + "在中＝ファイル操作なし"
                             : "スロット" + Pad2(slot) + "へコピー") + "\n");
        }
        if (targets.Count > shown)
            w.Write("  … 他" + Num(targets.Count - shown) + "件（表示は --limit "
                    + Num(shown) + "件まで。**対象は上の" + Num(targets.Count) + "件全部**）\n");
        var sec = EstimateSeconds(targets, speed);
        w.Write(new string('-', RuleWidth) + "\n");
        w.Write("所要見積: " + F(sec, 0) + "秒 = " + F(sec / 3600.0, 1)
                + "時間（1本あたり" + F(ScanSpeed.SecPerReplay, 1) + "秒 + "
                + F(speed.SecPerStage, 1) + "秒/面）\n");
        w.Write("ファイル操作: コピー" + Num(targets.Count - inSlot)
                + "件 / 在中でそのまま" + Num(inSlot) + "件\n");
        w.Write("**再生はしていません。**\n");
        return new ScanProgressLines.ScanPlanSummary(targets.Count, doneNote, sec / 3600.0,
                                                      targets.Count - inSlot, inSlot);
    }

    /// <summary>候補の一覧を出す（<c>--list</c>）。</summary>
    public static void WriteList(TextWriter w, IReadOnlyList<ScanTarget> targets, string? replayDir)
    {
        foreach (var t in targets)
        {
            var n = SlotIfIn(t.Path, replayDir);
            var slot = n is int v ? "  ← スロット" + Pad2(v) + "に在中" : "";
            w.Write(DescribeReplay(t.Row, t.Stages.Count) + slot + (t.Done ? "  [済]" : "") + "\n");
        }
        w.Write("\n");
        w.Write(Num(targets.Count) + "件（--mode 0でStory、--own で自分のもの、"
                + "--min-stages 9で通し、--dir でフォルダ指定）\n");
    }

    /// <summary><c>--list</c>の条件を作る。</summary>
    /// <remarks>実際に走査する対象とは一致しない。<paramref name="hideDone"/>がfalseなら走査済みも入り、本数は表示件数の<paramref name="limit"/>で切る。走査する対象は<c>--dry-run</c>で分かる。</remarks>
    /// <param name="rescan">走査済みも対象にする走査モードか（<see cref="ScanRunPlan.IncludesDone"/>）。</param>
    public static ScanFilter ForList(ScanFilter shared, bool rescan, bool hideDone, int limit) =>
        shared with { SkipDone = !rescan && hideDone, Limit = limit };

    /// <summary><c>--dry-run</c>と<c>--batch</c>の条件を作る。</summary>
    public static ScanFilter ForBatch(ScanFilter shared, bool rescan, int? max) =>
        shared with { SkipDone = !rescan, Limit = max };

    // Layer 0

    /// <summary>Layer 0にあるマッチごとの記録のバージョン（<c>record_version</c>）。1つのマッチに違うバージョンがあれば小さい方。</summary>
    /// <remarks>
    /// Layer 0が見つからなければ警告を出して空を返す。読めなければ例外を投げる。
    /// 知らせずに空を返すと、再走査を続きから始めたつもりで全部を走査し直すことになるため。
    /// </remarks>
    public static IReadOnlyDictionary<long, long> Layer0MinRecordVersions(
        string layer0Path, Action<string>? warn = null)
    {
        var found = new Dictionary<long, long>();
        if (!File.Exists(layer0Path))
        {
            warn?.Invoke("警告: Layer 0が見つかりません（" + layer0Path
                         + "）。--min-record-version による再開が効きません。");
            return found;
        }
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = layer0Path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,   // 閉じたときにファイルも閉じる（接続を使い回さない）
            // ロックを待つ上限（秒）。本体DBと同じにする
            DefaultTimeout = RecordDb.BusyTimeoutMs / 1000,
        }.ToString();
        using var conn = new SqliteConnection(cs);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT session_id,MIN(record_version) FROM session_ticks"
                        + " GROUP BY session_id";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r.IsDBNull(0) || r.IsDBNull(1)) continue;
            found[r.GetInt64(0)] = r.GetInt64(1);
        }
        return found;
    }


    /// <summary><c>replays</c>から条件に合う行を<c>replay_id</c>の順に読む。ファイルや<c>decoded_json</c>を調べる条件は<see cref="SelectTargets"/>で絞る。</summary>
    private static List<ReplayRow> ReadRows(SqliteConnection conn, ScanFilter filter)
    {
        var where = new List<string> { Cols.Replays.DecodeStatus + "=$s" };
        var values = new List<(string Name, object Value)> { ("$s", DecodedStatus) };
        if (filter.Modes is { Count: > 0 } modes)
        {
            var names = modes.Select((_, i) => "$m" + Num(i)).ToList();
            for (var i = 0; i < modes.Count; i++) values.Add((names[i], modes[i]));
            where.Add(Cols.Replays.Mode + " IN (" + string.Join(",", names) + ")");
        }
        if (filter.Difficulties is { Count: > 0 } diffs)
        {
            var names = diffs.Select((_, i) => "$d" + Num(i)).ToList();
            for (var i = 0; i < diffs.Count; i++) values.Add((names[i], diffs[i]));
            where.Add(Cols.Replays.Difficulty + " IN (" + string.Join(",", names) + ")");
        }
        if (filter.Chars is { Count: > 0 } chars)
        {
            var names = chars.Select((_, i) => "$c" + Num(i)).ToList();
            for (var i = 0; i < chars.Count; i++) values.Add((names[i], chars[i]));
            var ph = string.Join(",", names);
            where.Add("(" + Cols.Replays.P1Char + " IN (" + ph + ") OR "
                      + Cols.Replays.P2Char + " IN (" + ph + "))");
        }
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT " + Cols.Replays.ReplayId + "," + Cols.Replays.Mode + ","
                        + Cols.Replays.Difficulty + "," + Cols.Replays.P1Char + ","
                        + Cols.Replays.OwnerSide + "," + Cols.Replays.OwnOverride + ","
                        + Cols.Replays.DecodedJson
                        + " FROM " + Cols.Replays.Table
                        + " WHERE " + string.Join(" AND ", where)
                        + " ORDER BY " + Cols.Replays.ReplayId;
        foreach (var (name, value) in values) cmd.Parameters.AddWithValue(name, value);
        var rows = new List<ReplayRow>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var isOwn = OwnFlag(r.IsDBNull(5) ? null : r.GetInt64(5), r.IsDBNull(4) ? null : r.GetInt64(4));
            if (filter.Own && isOwn == 0) continue;
            rows.Add(new ReplayRow(
                r.GetInt64(0),
                r.IsDBNull(1) ? null : r.GetInt64(1),
                r.IsDBNull(2) ? null : r.GetInt64(2),
                r.IsDBNull(3) ? null : r.GetInt64(3),
                isOwn,
                r.IsDBNull(6) ? null : r.GetString(6)));
        }
        return rows;
    }

    /// <summary>自分のリプレイなら1、他人のリプレイなら0。</summary>
    /// <remarks><c>is_own</c>列は登録したときの判定なので使わない。利用者が後から直した判定（<c>own_override</c>）と、自分だが1Pか2Pか分からないもの（3）も反映する。</remarks>
    internal static long OwnFlag(long? ownOverride, long? ownerSide)
        => ReplayOwn.Of(ownOverride, ownerSide).Own ? 1 : 0;

    /// <summary>このリプレイに走査で紐付いたマッチの<c>session_id</c>。</summary>
    private static List<long> ScanLinkedSessionIds(SqliteConnection conn, long replayId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Cols.SessionReplays.SessionId} FROM {Cols.SessionReplays.Table}"
                        + $" WHERE {Cols.SessionReplays.ReplayId}=$0 AND {Cols.SessionReplays.LinkMethod}=$1";
        cmd.Parameters.AddWithValue("$0", replayId);
        cmd.Parameters.AddWithValue("$1", RecordLabels.ScanLinkMethod);
        using var r = cmd.ExecuteReader();
        var ids = new List<long>();
        while (r.Read()) if (!r.IsDBNull(0)) ids.Add(r.GetInt64(0));
        return ids;
    }

    /// <summary>いちばん新しい走査でこのリプレイを記録できなかったか。走査したことがなければfalse。</summary>
    /// <remarks>利用者が止めた走査は失敗に数えない。突合が不一致だった走査も、記録はできているので数えない。</remarks>
    private static bool FailedLastTime(SqliteConnection conn, long replayId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Cols.ReplayScanItems.Status}, {Cols.ReplayScanItems.VerifyStatus}"
                        + $" FROM {Cols.ReplayScanItems.Table} WHERE {Cols.ReplayScanItems.ReplayId}=$0"
                        + $" ORDER BY {Cols.ReplayScanItems.ItemId} DESC LIMIT 1";
        cmd.Parameters.AddWithValue("$0", replayId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return false;
        var status = r.IsDBNull(0) ? null : r.GetString(0);
        var verify = r.IsDBNull(1) ? null : r.GetString(1);
        if (status == CaptureStatus.Interrupted) return false;
        return status != CapturedStatus || verify is not (VerifySession.StatusOk or VerifySession.StatusMismatch);
    }

    /// <summary><paramref name="dir"/>が監視先（<see cref="Paths.ReplayWatchDirs"/>）のどれかと同じか、その下にあるか。</summary>
    /// <remarks>監視先の外にあるリプレイは「リプレイの一括登録」では登録されない。対象が0件になる理由として利用者に知らせるために調べる。</remarks>
    public static bool UnderAnyWatchRoot(string dir, IReadOnlyList<string> watchRoots) =>
        watchRoots.Any(root => IsUnder(dir, root));

    /// <summary>実在する置き場所から走査に使うものを1つ選ぶ。</summary>
    /// <remarks><paramref name="dirs"/>があればその下にある最初のもの（なければnull）で、なければ先頭のもの。先頭だけを見て判定すると、<c>--dir</c>の下にもあるリプレイが対象から外れたり<c>--dir</c>の外のファイルを走査したりするため。</remarks>
    internal static string? PickPath(IReadOnlyList<string> existing, IReadOnlyList<string> dirs, bool recurse)
    {
        if (existing.Count == 0) return null;
        return dirs.Count > 0 ? existing.FirstOrDefault(p => UnderAny(p, dirs, recurse)) : existing[0];
    }

    /// <summary>1本だけの走査（<c>--single</c> / <c>--auto</c>）で使うファイル。<c>--dir</c>がなければnullを返し、<see cref="ScanOne"/>に選ばせる。</summary>
    /// <exception cref="ScanSetupFailed"><c>--dir</c>の下に実在するファイルがない。</exception>
    public static string? SinglePath(SqliteConnection conn, long replayId, IReadOnlyList<string>? dirs, bool recurse)
    {
        if (dirs is not { Count: > 0 }) return null;
        return PickPath(ExistingPaths(conn, replayId), dirs, recurse)
            ?? throw new ScanSetupFailed(
                "エラー: replay_id=" + replayId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "は --dir のフォルダにありません。");
    }

    /// <summary>1本だけの走査で使うファイルがなければ例外を投げる。走査結果を消す前に呼ぶ。</summary>
    /// <exception cref="ScanSetupFailed">実在するファイルがない。<c>--dir</c>があるときはその下にない。</exception>
    internal static void RequireSingleFile(SqliteConnection conn, long replayId, IReadOnlyList<string>? dirs, bool recurse)
    {
        if (SinglePath(conn, replayId, dirs, recurse) is null && ExistingPaths(conn, replayId).Count == 0)
            throw new ScanSetupFailed(
                "エラー: replay_id=" + replayId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "の実ファイルが見つかりません。");
    }

    /// <summary><paramref name="path"/>が<paramref name="dirs"/>のどれかの中にあるか。</summary>
    /// <remarks>大文字と小文字は区別しない。シンボリックリンクの先は調べない。</remarks>
    /// <param name="recurse">サブフォルダの中も含めるかどうか。falseなら直下だけ。</param>
    private static bool UnderAny(string path, IReadOnlyList<string> dirs, bool recurse)
    {
        foreach (var d in dirs)
        {
            if (recurse)
            {
                if (IsUnder(path, d)) return true;
            }
            else if (ReplaySlots.SameDir(IOPath.GetDirectoryName(path) ?? path, d))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsUnder(string path, string dir)
    {
        var p = Parts(IOPath.GetFullPath(path));
        var d = Parts(dir);
        if (p.Count < d.Count) return false;
        for (var i = 0; i < d.Count; i++)
            if (!string.Equals(p[i], d[i], StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private static List<string> Parts(string full) =>
        full.Split([IOPath.DirectorySeparatorChar, IOPath.AltDirectorySeparatorChar],
                   StringSplitOptions.RemoveEmptyEntries).ToList();

    /// <summary>ゲームのreplayフォルダにあるスロットのファイルならスロットの番号。違えばnull。</summary>
    private static int? SlotIfIn(string path, string? replayDir)
    {
        if (replayDir is null) return null;
        if (!ReplaySlots.SameDir(IOPath.GetDirectoryName(path) ?? path, replayDir)) return null;
        return ReplaySlots.SlotOf(path);
    }

    private static long SizeOf(ScanTarget t) =>
        File.Exists(t.Path) ? new FileInfo(t.Path).Length : 0L;

    /// <summary>更新時刻（秒）。ファイルがなければ0。</summary>
    /// <remarks>Pythonの<c>st_mtime</c>と同じ式で計算する。検査がPythonで並べた順と比べるので、丸め方が違うと更新時刻の近い2本の順が入れ替わる。</remarks>
    private static double MTimeOf(ScanTarget t)
    {
        if (!File.Exists(t.Path)) return 0.0;
        var ticks = File.GetLastWriteTimeUtc(t.Path).Ticks - DateTime.UnixEpoch.Ticks;
        var sec = ticks / TimeSpan.TicksPerSecond;
        var nsec = (ticks % TimeSpan.TicksPerSecond) * 100;
        return sec + 1e-9 * nsec;
    }

    /// <summary>先頭の<paramref name="n"/>個を返す。負の数なら、末尾からその個数を除いた残りを返す。</summary>
    private static IReadOnlyList<T> Slice<T>(IReadOnlyList<T> seq, int n)
    {
        var take = n >= 0 ? Math.Min(n, seq.Count) : Math.Max(0, seq.Count + n);
        return take >= seq.Count ? seq : seq.Take(take).ToList();
    }

    /// <summary>nullでも0でもないか。オプションの0は指定なしと同じに扱う。</summary>
    private static bool Truthy(int? v) => v is int n && n != 0;

    private static bool Truthy(long? v) => v is long n && n != 0;

    private static string Pad2(int v) => v.ToString("00", CultureInfo.InvariantCulture);

    /// <summary>幅に足りない分だけ右に空白を足す。長い文字列は切らない。</summary>
    private static string Pad(string s, int width) => s.Length >= width ? s : s.PadRight(width);

    /// <summary>C言語の<c>%.Nf</c>と同じ文字にする。</summary>
    /// <remarks>.NETのF書式は、ちょうど半分の値を偶数に丸める点も<c>%.0f</c>と同じ。先に<c>Math.Round</c>で丸めると、2進数で半分に少し足りない値（0.35など）の結果が変わる。</remarks>
    internal static string F(double value, int digits) =>
        value.ToString("F" + digits.ToString(CultureInfo.InvariantCulture),
                       CultureInfo.InvariantCulture);
}
