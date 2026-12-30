using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using TH09.Record.Generated;

using BonusCols = TH09.Generated.DbColumns.ClearBonuses;
using EventCols = TH09.Generated.DbColumns.Events;
using MetaCols = TH09.Generated.DbColumns.SessionMetadata;
using RoundCols = TH09.Generated.DbColumns.Rounds;
using StageCols = TH09.Generated.DbColumns.Stages;

namespace TH09.Record;

/// <summary>突き合わせの結果。</summary>
/// <param name="Status"><c>ok</c>か<c>mismatch</c>。<c>replay_scan_items.verify_status</c>に書く。</param>
/// <param name="Lines">人が読む明細。項目ごとに1行で、先頭に<c>  OK   </c>か<c>  NG   </c>が付く。<c>session_metadata</c>がないときの1行だけは付かない。</param>
public sealed record VerifyResult(string Status, IReadOnlyList<string> Lines);

/// <summary>記録したマッチを復号したリプレイ（<c>decoded_json</c>）と突き合わせる。</summary>
/// <remarks>
/// 比べるのは難易度・1Pのキャラ・面の数・面ごとの開始時のスコア。面は自己ベストの計算と同じ数え方になるように<see cref="ReplayStages"/>で数える。
/// 明細の書式は空白の数も含めて変えない。アプリ本体のログ（<c>TH09.Shell</c>の<c>LogBrief</c>）が<c>NG</c>の行を見分けるのに使う。
/// </remarks>
public static class VerifySession
{
    /// <summary>すべて一致した。</summary>
    public const string StatusOk = "ok";

    /// <summary>1つでも食い違ったか、<c>session_metadata</c>の行がない。</summary>
    public const string StatusMismatch = "mismatch";

    private const string MarkOk = "  OK   ";

    private const string MarkNg = "  NG   ";

    /// <summary>1マッチを突き合わせる。</summary>
    /// <param name="conn">本体DB。読むだけ。</param>
    /// <param name="decoded"><see cref="ReplayStages.Parse"/>で読んだ<c>decoded_json</c>。</param>
    public static VerifyResult Run(SqliteConnection conn, long sessionId, CanonJson.Node decoded)
    {
        var meta = ReadMeta(conn, sessionId);
        if (meta is null)
            return new VerifyResult(StatusMismatch, ["session_metadataがありません"]);

        var checks = new List<(bool Ok, string Text)>();
        void Add(bool ok, string label, string got, string want) =>
            checks.Add((ok, $"{label}: 実測={got} / リプレイ={want}"));

        var wantDifficulty = Member(decoded, "difficulty");
        Add(SameNumber(meta.Difficulty, wantDifficulty), "難易度",
            DifficultyLabel(meta.Difficulty), DifficultyLabel(wantDifficulty));

        var wantChar = Member(decoded, "p1_char");
        Add(SameNumber(meta.P1Character, wantChar), "1Pキャラ",
            // 記録側のキャラがなければ例外にする。「?」と出すのはリプレイ側に値がないときだけ
            MonitorRules.Char(meta.P1Character ?? throw new InvalidDataException(
                "session_metadata.p1_characterがNULL（原本はM.char(None) でTypeError）")),
            wantChar is null || wantChar.Kind == CanonJson.Kind.Null
                ? "?" : MonitorRules.Char(ReplayStages.AsPythonInt(wantChar, "p1_char")));

        var want = ReplayStages.P1Stages(decoded);
        var got = ReadStages(conn, sessionId);
        Add(got.Count == want.Count, "ステージ数",
            got.Count.ToString(CultureInfo.InvariantCulture),
            want.Count.ToString(CultureInfo.InvariantCulture));

        for (var i = 0; i < want.Count; i++)
        {
            // scoreのない面があるリプレイは壊れているので例外にする
            var score = want[i].Score ?? throw new InvalidDataException(
                "リプレイの面にscoreが無い（原本はwant['score'] でKeyError）");
            var label = $"Stage {i + 1}開始スコア";
            if (i >= got.Count)
            {
                checks.Add((false, $"{label}: 実測なし / リプレイ={FormatScore(score)}"));
                continue;
            }
            Add(SameNumber(got[i], score), label,
                got[i] is { } v ? Grouped(v) : "None", FormatScore(score));
        }

        var status = checks.All(c => c.Ok) ? StatusOk : StatusMismatch;
        return new VerifyResult(status, checks.Select(c => (c.Ok ? MarkOk : MarkNg) + c.Text).ToList());
    }

    /// <summary>リプレイに保存されない値（ラウンドの時間やクリアボーナスなど）を記録できたかを人が見るための要約。</summary>
    /// <remarks>値がなければ0ではなく<c>None</c>と書く。0件だったのか記録できていないのかを区別するため。</remarks>
    public static IReadOnlyList<string> CaptureSummary(SqliteConnection conn, long sessionId)
    {
        var lines = new List<string>();

        var rounds = Row(conn,
            $"SELECT COUNT(*), SUM({RoundCols.DurationFrames}),"
            + $" SUM(CASE WHEN {RoundCols.Status}='completed' THEN 1 ELSE 0 END)"
            + $" FROM {RoundCols.Table} WHERE {RoundCols.SessionId}=$0", sessionId);
        // 表示する順はSELECTの列の順と違う
        lines.Add($"ラウンド: {PyStr(rounds[0])}件（completed {PyStr(rounds[2])}件）"
                  + $"/ 合計{PyStr(rounds[1])}フレーム = {MonitorRules.FmtFrames(OrZero(rounds[1]))}");

        var bonus = Row(conn,
            $"SELECT COUNT(*), MAX({BonusCols.MaximumCombo}), SUM({BonusCols.SpellAttackCount}),"
            + $" SUM({BonusCols.BossAttackCount}), SUM({BonusCols.BossReversalCount}),"
            + $" MAX({BonusCols.ScoreAfterBonus})"
            + $" FROM {BonusCols.Table} WHERE {BonusCols.SessionId}=$0", sessionId);
        // 最後の列（score_after_bonus）は使っていない
        lines.Add($"クリアボーナス: {PyStr(bonus[0])}件 / 最大コンボ{PyStr(bonus[1])} /"
                  + $" カードアタック計{PyStr(bonus[2])} / ボスカード計{PyStr(bonus[3])} /"
                  + $" リバーサル計{PyStr(bonus[4])}");

        var final = Row(conn,
            $"SELECT MAX({StageCols.ScoreAtEnd}) FROM {StageCols.Table}"
            + $" WHERE {StageCols.SessionId}=$0", sessionId)[0];
        lines.Add("最終通しスコア: " + (final is null ? "—" : Grouped(Convert.ToInt64(final, CultureInfo.InvariantCulture))));

        var kinds = new List<string>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"SELECT {EventCols.EventType}, COUNT(*) FROM {EventCols.Table}"
                            + $" WHERE {EventCols.SessionId}=$0 GROUP BY {EventCols.EventType}"
                            + " ORDER BY 2 DESC";
            cmd.Parameters.AddWithValue("$0", sessionId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                kinds.Add(PyStr(r.IsDBNull(0) ? null : r.GetValue(0)) + "×"
                          + PyStr(r.GetValue(1)));
        }
        lines.Add("イベント: " + string.Join(", ", kinds));
        return lines;
    }


    /// <summary><c>session_metadata</c>のうち突き合わせに使う値。</summary>
    private sealed record Meta(long? Difficulty, long? P1Character);

    private static Meta? ReadMeta(SqliteConnection conn, long sessionId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {MetaCols.Difficulty},{MetaCols.P1Character}"
                        + $" FROM {MetaCols.Table} WHERE {MetaCols.SessionId}=$0";
        cmd.Parameters.AddWithValue("$0", sessionId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new Meta(r.IsDBNull(0) ? null : r.GetInt64(0),
                        r.IsDBNull(1) ? null : r.GetInt64(1));
    }

    /// <summary>記録した面ごとの開始時のスコア。面を記録した順（<c>stage_record_id</c>の順）に並べる。</summary>
    private static List<long?> ReadStages(SqliteConnection conn, long sessionId)
    {
        var list = new List<long?>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {StageCols.ScoreAtStart} FROM {StageCols.Table}"
                        + $" WHERE {StageCols.SessionId}=$0 ORDER BY {StageCols.StageRecordId}";
        cmd.Parameters.AddWithValue("$0", sessionId);
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(r.IsDBNull(0) ? null : r.GetInt64(0));
        return list;
    }

    /// <summary>1行の値を型を変えずに返す。<c>SUM</c>が返す<c>NULL</c>を0と区別するため。</summary>
    private static object?[] Row(SqliteConnection conn, string sql, long sessionId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$0", sessionId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return new object?[r.FieldCount];
        var row = new object?[r.FieldCount];
        for (var i = 0; i < row.Length; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i);
        return row;
    }


    /// <summary>値を文字にする。<c>NULL</c>は<c>None</c>。</summary>
    private static string PyStr(object? v) => v switch
    {
        null => "None",
        long n => n.ToString(CultureInfo.InvariantCulture),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "None",
    };

    private static long OrZero(object? v) =>
        v is null ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture);

    private static string Grouped(long v) => v.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>リプレイのスコアを3桁区切りの文字にする。</summary>
    /// <remarks>整数は文字列のまま区切る。<c>long</c>にすると64bitを超える値を表せないため。真偽値は1か0にする。ほかの型は例外にする。</remarks>
    private static string FormatScore(CanonJson.Node score)
    {
        if (score.Kind == CanonJson.Kind.Bool) return score.Bool ? "1" : "0";
        if (score.Kind != CanonJson.Kind.Int)
            throw new InvalidDataException(
                $"リプレイのscoreが整数でない（原本は書式でここが落ちる）: {CanonJson.Canon(score)}");
        return GroupDigits(score.Text);
    }

    /// <summary>10進の文字に3桁区切りを入れる。</summary>
    private static string GroupDigits(string text)
    {
        var negative = text.StartsWith('-');
        var digits = negative ? text[1..] : text;
        var sb = new StringBuilder(digits.Length + digits.Length / 3 + 1);
        if (negative) sb.Append('-');
        var head = digits.Length % 3;
        if (head == 0) head = 3;
        sb.Append(digits, 0, head);
        for (var i = head; i < digits.Length; i += 3)
        {
            sb.Append(',');
            sb.Append(digits, i, 3);
        }
        return sb.ToString();
    }

    /// <summary>難易度の表示名。表にない番号は数字のまま、<c>NULL</c>は<c>None</c>。</summary>
    /// <remarks><see cref="MonitorRules.Name"/>は表にない番号を<c>Unknown(値)</c>にするので使わない。</remarks>
    private static string DifficultyLabel(long? v) =>
        v is { } n && n <= int.MaxValue && n >= int.MinValue
                   && RecordLabels.Difficulties.TryGetValue((int)n, out var name)
            ? name
            : PyStr(v);

    private static string DifficultyLabel(CanonJson.Node? v)
    {
        if (v is null || v.Kind == CanonJson.Kind.Null) return "None";
        if (v.Kind == CanonJson.Kind.Int || v.Kind == CanonJson.Kind.Bool)
            return DifficultyLabel(ReplayStages.AsPythonInt(v, "difficulty"));
        // 文字列はそのまま出す。小数や配列は例外にする
        if (v.Kind == CanonJson.Kind.String) return v.Text;
        throw new InvalidDataException(
            $"difficultyが数でも文字列でもない: {CanonJson.Canon(v)}");
    }

    private static CanonJson.Node? Member(CanonJson.Node decoded, string name) =>
        decoded.Members.TryGetValue(name, out var v) ? v : null;

    /// <summary>DBの値とJSONの値が等しいか。</summary>
    /// <remarks>
    /// 両方ともなければ等しい。片方だけないなら等しくない。
    /// 真偽値は1か0とみなす。文字列など数でない値と64bitに収まらない整数はどのDBの値とも等しくない。<see cref="ReplayStages.AsPythonInt"/>はこれらを例外にするので使わない。
    /// </remarks>
    private static bool SameNumber(long? dbValue, CanonJson.Node? jsonValue)
    {
        var jsonIsNone = jsonValue is null || jsonValue.Kind == CanonJson.Kind.Null;
        if (dbValue is null || jsonIsNone) return dbValue is null && jsonIsNone;
        if (jsonValue!.Kind == CanonJson.Kind.Bool) return dbValue.Value == (jsonValue.Bool ? 1 : 0);
        if (jsonValue.Kind != CanonJson.Kind.Int) return false;
        return long.TryParse(jsonValue.Text, NumberStyles.AllowLeadingSign,
                             CultureInfo.InvariantCulture, out var n) && dbValue.Value == n;
    }
}
