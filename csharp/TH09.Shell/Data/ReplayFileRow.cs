using System.Globalization;

namespace TH09.Shell.Data;

/// <summary>「ファイルの場所」の表の列の種類。</summary>
/// <remarks>値を足したら<see cref="ReplayFileRow.Text"/>のswitchにも足す。足さないと表示するときに例外になる。この表は今の置き場所を先にした順で固定で、並べ替えられない。</remarks>
internal enum ReplayFileField
{
    /// <summary><c>replays.replay_id</c>。</summary>
    Id,
    /// <summary>置き場所のパス（<see cref="ReplayFileRow.ShownPath"/>）。</summary>
    Path,
    /// <summary>保存元（<c>replays.source</c>）。</summary>
    Source,
    /// <summary>今の置き場所か（<c>replay_paths.is_current</c>）。</summary>
    Current,
    /// <summary>マッチとの紐付けの確度（<c>session_replays.link_confidence</c>）。</summary>
    Confidence,
    /// <summary>リプレイの復号の結果（<c>replays.decode_status</c>）。</summary>
    Decode,
}

/// <summary>「ファイルの場所」の表の列1つ。</summary>
internal sealed record ReplayFileColumn(string Label, ReplayFileField Field, double Width,
                                        bool RightAligned = false,
                                        CellStyle Style = CellStyle.Normal)
{
    public bool IsMuted => Style == CellStyle.Muted;

    /// <summary>画面の言語にした見出し。列の表を初期化するときに<c>L.T</c>を呼ばないように、<see cref="Label"/>は日本語のままにして表示するときに訳す。</summary>
    public string Display => L.T(Label);
}

/// <summary>「ファイルの場所」の表の列の並び・幅・見出し。見出しの行とデータの行の両方をこの表から作る。</summary>
internal static class ReplayFileColumns
{
    public static readonly ReplayFileColumn[] All =
    [
        new("ID", ReplayFileField.Id, 56, RightAligned: true),
        new("Replayパス", ReplayFileField.Path, 560),
        new("保存元", ReplayFileField.Source, 90),
        new("現在", ReplayFileField.Current, 60),
        new("信頼度", ReplayFileField.Confidence, 80, RightAligned: true),
        new("デコード", ReplayFileField.Decode, 90, Style: CellStyle.Muted),
    ];
}

/// <summary>「ファイルの場所」の表の1マス。</summary>
internal sealed record ReplayFileCell(string Text, double Width, bool RightAligned, CellStyle Style)
{
    public bool IsMuted => Style == CellStyle.Muted;
}

/// <summary>「ファイルの場所」の表の1行。リプレイの置き場所1つを表す。</summary>
internal sealed class ReplayFileRow
{
    /// <summary><c>replays.replay_id</c>。</summary>
    public required long ReplayId { get; init; }

    /// <summary>置き場所のフルパス（<c>replay_paths.full_path</c>）。記録がなければnull。</summary>
    public required string? FullPath { get; init; }

    /// <summary>画面に出すパス。長いので<c>replay</c>などのフォルダから下だけにする。</summary>
    public string ShownPath => DisplayPath(FullPath) ?? ReplayFormat.Missing;

    /// <summary>保存元（<c>replays.source</c>）。</summary>
    public required string? Source { get; init; }

    public string SourceText => Source ?? ReplayFormat.Missing;

    /// <summary><c>replay_paths.is_current</c>。</summary>
    public required int? IsCurrent { get; init; }

    /// <summary>今の置き場所なら「有」。それ以外は0とNULLを区別せずに「旧」にする。</summary>
    public string CurrentText => IsCurrent is int v && v != 0 ? L.T("有") : L.T("旧");

    /// <summary>マッチとの紐付けの確度（<c>session_replays.link_confidence</c>）。0〜1。マッチが分からなければnull。</summary>
    public required double? Confidence { get; init; }

    /// <summary>確度の表示。整数でも<c>1.0</c>のように小数点以下を付ける。</summary>
    public string ConfidenceText => Confidence is double d ? PythonFloat(d) : ReplayFormat.Missing;

    /// <summary>リプレイの復号の結果（<c>replays.decode_status</c>）。</summary>
    public required string? DecodeStatus { get; init; }

    public string DecodeText => string.IsNullOrEmpty(DecodeStatus) ? ReplayFormat.Missing : DecodeStatus;

    private ReplayFileCell[]? _cells;

    /// <summary>行のマス。<see cref="ReplayFileColumns"/>の並びから作るので見出しとずれない。</summary>
    public IReadOnlyList<ReplayFileCell> Cells
    {
        get
        {
            if (_cells is not null) return _cells;
            var cols = ReplayFileColumns.All;
            var cells = new ReplayFileCell[cols.Length];
            for (var i = 0; i < cols.Length; i++)
                cells[i] = new ReplayFileCell(Text(cols[i].Field), cols[i].Width,
                                              cols[i].RightAligned, cols[i].Style);
            return _cells = cells;
        }
    }

    /// <summary>マスに表示する文字列。</summary>
    public string Text(ReplayFileField field) => field switch
    {
        ReplayFileField.Id => ReplayId.ToString(CultureInfo.InvariantCulture),
        ReplayFileField.Path => ShownPath,
        ReplayFileField.Source => SourceText,
        ReplayFileField.Current => CurrentText,
        ReplayFileField.Confidence => ConfidenceText,
        ReplayFileField.Decode => DecodeText,
        _ => throw new InvalidOperationException(
                 "ReplayFileField." + field + "のマス目の字が書かれていない"),
    };

    // DisplayPathが表示を始めるフォルダの名前。1つのパスに2つ以上含まれていればこの配列で前にある名前を使う。
    // replayautosavetest / replayautosave: adonis2の自動保存先
    // replay: ゲームのリプレイフォルダ
    // replay_higanrtool: HiganRToolの自動保存先（Replay_HiganRTool\<相手との対戦>\…）
    // 名前は完全一致で比べるのでここにない保存先のリプレイはファイル名だけの表示になる
    public static readonly string[] Markers = ["replayautosavetest", "replayautosave", "replay", "replay_higanrtool"];

    /// <summary>パスを<see cref="Markers"/>のフォルダから下だけにする。どのフォルダも含まなければファイル名だけにする。</summary>
    public static string? DisplayPath(string? fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath)) return null;
        var parts = fullPath.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        foreach (var marker in Markers)
            for (var i = 0; i < parts.Length; i++)
                if (string.Equals(parts[i], marker, StringComparison.OrdinalIgnoreCase))
                    return string.Join('\\', parts[i..]);
        return parts[^1];
    }

    /// <summary>整数でも小数点以下を付けた文字列にする。</summary>
    /// <remarks><c>"R"</c>は元の値に戻せる最短の文字列なので<c>1</c>には小数点が付かない。大きな値は<c>1E+16</c>のような指数表記になるが、確度は0〜1なので当てはまらない。</remarks>
    private static string PythonFloat(double d)
    {
        var s = d.ToString("R", CultureInfo.InvariantCulture);
        return s.AsSpan().IndexOfAny('.', 'E', 'e') >= 0 || !char.IsAsciiDigit(s[^1])
            ? s : s + ".0";
    }
}

/// <summary>「エクスプローラーで表示」の結果。開くフォルダと開けない理由のどちらか一方が入る。</summary>
internal readonly record struct RevealTarget(string? Directory, string? Note);

/// <summary>「エクスプローラーで表示」で開くフォルダを決める。詳細画面・リプレイの一覧・検査用の出力が使う。</summary>
/// <remarks>フォルダを開くだけでファイルは選択しない。Avaloniaの<c>ILauncher</c>にはファイルを選択する機能がなく、選択するには<c>Process.Start</c>が要る。OSを直接操作する処理はShellに置かない決まりなので使わない。</remarks>
internal static class ReplayFileReveal
{
    /// <summary>ファイルが実在すればその親フォルダを開く先にする。</summary>
    public static RevealTarget For(string? fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            return new RevealTarget(null, L.T(ReplayFileLabels.NoPathRecorded));
        if (!File.Exists(fullPath))
            return new RevealTarget(null, L.T(ReplayFileLabels.NotFound) + "\n" + fullPath);
        var dir = Path.GetDirectoryName(fullPath);
        return string.IsNullOrEmpty(dir)
            ? new RevealTarget(null, L.T(ReplayFileLabels.NotFound) + "\n" + fullPath)
            : new RevealTarget(dir, null);
    }

    /// <inheritdoc cref="For(string?)"/>
    public static RevealTarget For(ReplayFileRow? row) => For(row?.FullPath);

    /// <summary>右クリックのメニューに並べる置き場所1つ。</summary>
    /// <param name="Label">メニューに出すパス。<see cref="ReplayFileRow.DisplayPath"/>で短くする。短くするとほかの候補と同じになるときだけフルパスにする。</param>
    public readonly record struct RevealCandidate(string Label, string Directory);

    /// <summary>実在する置き場所だけを、渡された順のままメニューの候補にする。</summary>
    /// <remarks>候補の数は制限しない。2つ未満のときにメニューを出さないのは呼び出し元の<c>ReplayTabViewModel</c>が決める。</remarks>
    public static IReadOnlyList<RevealCandidate> Candidates(IEnumerable<ReplayFileRow> rows)
    {
        var hits = new List<(string FullPath, string Directory)>();
        foreach (var row in rows)
        {
            var target = For(row.FullPath);
            if (target.Directory is string dir) hits.Add((row.FullPath!, dir));
        }
        if (hits.Count == 0) return [];

        // 短くすると同じになる候補は見分けられないのでフルパスにする
        var labels = new string[hits.Count];
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < hits.Count; i++)
        {
            labels[i] = ReplayFileRow.DisplayPath(hits[i].FullPath) ?? hits[i].FullPath;
            counts[labels[i]] = counts.GetValueOrDefault(labels[i]) + 1;
        }

        var result = new RevealCandidate[hits.Count];
        for (var i = 0; i < hits.Count; i++)
            result[i] = new RevealCandidate(
                counts[labels[i]] > 1 ? hits[i].FullPath : labels[i],
                hits[i].Directory);
        return result;
    }
}
