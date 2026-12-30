using System.Runtime.Versioning;
using TH09.Layer0;
using TH09.Record;
using static TH09.Drive.DriveText;

namespace TH09.Drive;

/// <summary>印を付ける前に調べた結果。</summary>
/// <param name="State">Layer 0の状態（<see cref="Layer0Stamp.Inspect"/>）。</param>
/// <param name="Backup">今のLayer 0と同じ大きさのコピーが入った完成したバックアップ。なければnullで、印は付けない。</param>
/// <param name="Blocked">印を付けられない理由。付けられるか、既に付いていればnull。</param>
/// <param name="AlreadyStamped">既に印が付いているか。付いていれば何もしない。</param>
public sealed record Layer0StampPlan(string Layer0Db, Layer0StampState State, string? Backup,
                                     string? Blocked, bool AlreadyStamped);

/// <summary>今のLayer 0に「書き足してよい」という印（<c>writer_stamp</c>の表）を付ける。</summary>
/// <remarks>
/// 「追加走査」と「再走査」は今のLayer 0に書き足すのでこの印が必要。利用者が1回だけ付ける。
/// 印がなければ走査は理由を出して止まる（<see cref="CaptureParts.PrepareLayer0"/>）。走査が自分で印を付けると<see cref="Layer0Writer"/>が書く前に行う印の確認が必ず通り、確認の意味がなくなる。
/// 完成したバックアップがなければ印を付けない。付けても表が1つと行が1つ増えるだけで今までの記録は変わらないが、本物のLayer 0に書くことを必ず先に表示する。
/// 印の表の名前とSQLは同じ表を確認する<see cref="Layer0Writer"/>とそろうようにTH09.Layer0の<see cref="Layer0Stamp"/>にある。TH09.Layer0はバックアップを知らないので付けてよいかはこのクラスが決める。
/// </remarks>
[SupportedOSPlatform("windows")]
public static class Layer0StampCommand
{
    /// <summary>印を付けるコマンドの引数。</summary>
    public const string Flag = "--stamp-layer0";

    /// <summary><see cref="Flag"/>の説明。使い方の表示に使う。</summary>
    public const string Help =
        "いま生きているLayer 0に「書き足してよい」の印を押します"
        + "（追記の走り方に1度だけ要ります。バックアップを取ってからです。--dry-runで予定だけ見られます）";

    /// <summary>印の行の<c>tool</c>の列に入れる文字。どのツールが付けた印か後から分かるようにする。</summary>
    public const string ToolName = "th09_drive --scan " + Flag;

    /// <summary>印を付ける前に必ず出す行。</summary>
    public const string Warning =
        "これから、いま生きている本物のLayer 0に書きます"
        + "（表を1つと行を1本足すだけで、既存の行には1行も触りません）。";

    /// <summary>完成したバックアップがないので印を付けないときの理由。</summary>
    public const string NoBackup =
        "いまのLayer 0をそのままバックアップした「完成したバックアップ」が見つかりません。"
        + "先に " + ScanCommandBackupFlag + " でバックアップを取ってから、もう一度この1手を呼んでください。";

    /// <summary>バックアップを取る引数。<see cref="ScanCommand"/>が受け付ける文字とそろえる。</summary>
    public const string ScanCommandBackupFlag = "--backup";

    /// <summary><c>--dry-run</c>で予定だけを出したときの最後の行。</summary>
    public const string NotPressed = "印は押していません（--dry-run）。";

    // 予定

    /// <summary>印を付けられるかを調べる。何も書き込まない。</summary>
    /// <param name="paths">Layer 0とバックアップの置き場所。nullなら<see cref="Paths.Default"/>。</param>
    public static Layer0StampPlan Plan(Paths? paths = null)
    {
        var p = paths ?? Paths.Default;
        var state = Layer0Stamp.Inspect(p.Layer0Db);
        var backup = ScanBackup.LatestBackupOf(p.BackupRoot, p.Layer0Db);
        // 理由によって利用者が次にすることが違うので分けて返す
        string? blocked =
            !state.FileExists ? Layer0Stamp.NoFile + p.Layer0Db
            : !state.Readable ? "Layer 0を読めません（" + (state.Unreadable ?? "理由不明") + "）: "
                                + p.Layer0Db
            : state.OldFormat ? Layer0Format.OldFormatMessage + ": " + p.Layer0Db
            : !state.IsLayer0 ? Layer0Stamp.NotLayer0 + "（" + p.Layer0Db + " ／ 足りない表"
                                + string.Join(" ", state.MissingTables) + "）"
            // 既に印があるのは失敗ではない。DescribeとRunがAlreadyStampedを見て知らせる
            : state.Stamped ? null
            : backup is null ? NoBackup
            : null;
        return new Layer0StampPlan(p.Layer0Db, state, backup, blocked, state.Stamped);
    }

    /// <summary>印を付けるか付けないかと、その理由を出力する。</summary>
    public static void Describe(TextWriter w, Layer0StampPlan plan, bool dryRun)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(plan);
        var rule = new string('=', ScanTargets.RuleWidth);
        w.Write(rule + Lf);
        w.Write("Layer 0に印を押します（" + Layer0Stamp.Table + "）" + Lf);
        w.Write("  相手: " + plan.Layer0Db
                + (plan.State.FileExists ? "（" + ScanBackup.Size(plan.State.Bytes) + "）"
                                         : "（ありません）") + Lf);
        w.Write("  Layer 0の表: " + (plan.State.IsLayer0 ? "そろっています" : "足りません")
                + "（足りない表" + Num(plan.State.MissingTables.Count) + "個"
                + (plan.State.MissingTables.Count == 0
                   ? "" : "：" + string.Join(" ", plan.State.MissingTables)) + "）" + Lf);
        w.Write("  いまの印: " + (plan.State.Stamped
                                  ? "あります（" + Num(plan.State.StampRows) + "行）"
                                  : "ありません") + Lf);
        w.Write("  バックアップ: " + (plan.Backup ?? "（見つかりません）") + Lf);
        if (plan.Blocked is { } why)
        {
            w.Write("押しません: " + why + Lf);
            w.Write(rule + Lf);
            return;
        }
        if (plan.AlreadyStamped)
        {
            w.Write(Layer0Stamp.Already + plan.Layer0Db + Lf);
            w.Write(rule + Lf);
            return;
        }
        w.Write(Warning + Lf);
        w.Write("  足すもの: 表" + Layer0Stamp.Table + " 1つ ／ 行1本（state="
                + Layer0Stamp.StatePressed + " / tool=" + ToolName + "）" + Lf);
        if (dryRun) w.Write(NotPressed + Lf);
        w.Write(rule + Lf);
    }

    // 押す

    /// <summary>予定を出力してから印を付ける。<c>--dry-run</c>なら出力だけ。</summary>
    /// <returns>0 = 付けた、既に付いていた、予定だけを出した。1 = 付けられない。既に付いていても失敗にしないので何回実行してもよい。</returns>
    public static int Run(TextWriter w, Layer0StampPlan plan, bool dryRun)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(plan);
        Describe(w, plan, dryRun);
        if (plan.Blocked is not null) return 1;
        if (plan.AlreadyStamped || dryRun) return 0;
        var pressed = Layer0Stamp.Press(plan.Layer0Db, ToolName);
        w.Write(pressed
                ? "印を押しました: " + plan.Layer0Db + "（" + Layer0Stamp.Table + "）" + Lf
                : Layer0Stamp.Already + plan.Layer0Db + Lf);
        return 0;
    }

}
