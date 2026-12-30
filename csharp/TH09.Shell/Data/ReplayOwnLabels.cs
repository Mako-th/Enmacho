using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>リプレイタブの所有の設定・チェック・削除と、設定画面の「自分の名前」などの文言（日本語）。</summary>
/// <remarks>
/// 日本語の定数は訳の鍵にもなる。そのまま画面に出すと英語の画面でも日本語になるので画面には末尾が<c>Text</c>のプロパティか<see cref="ReplayOwnText"/>を使う。
/// 文を組み立てる関数は日本語の文を返す。ログにはこの文をそのまま書く。
/// </remarks>
internal static class ReplayOwnLabels
{
    /// <summary>右クリックのメニューの見出し。この下に<see cref="Auto"/>・<see cref="Foreign"/>・<see cref="OwnP1"/>・<see cref="OwnP2"/>が並ぶ。</summary>
    public const string Menu = "所有の手動設定";

    /// <summary>手動の設定をやめて自動判定に戻す（<c>own_override</c>を<c>NULL</c>にする）。</summary>
    public const string Auto = "自動判定";

    public const string Foreign = "自分以外";

    public const string OwnP1 = "1P指定";

    public const string OwnP2 = "2P指定";

    /// <summary>ログに付ける分類の名前。</summary>
    public const string Category = "リプレイ";

    public const string Mark = "●";

    /// <summary>選ばれていない項目の先頭に入れる空白。<see cref="Mark"/>がある項目と文字の位置をそろえる。</summary>
    public const string Seat = "　";

    /// <summary>メニューの1項目の文字列。今の設定の項目には<see cref="Mark"/>を付ける。</summary>
    public static string Item(string label, bool active) => (active ? Mark : Seat) + " " + label;

    // 複数の行への操作と、記録の削除の文言

    /// <summary>対象の行を自分のリプレイにする。1Pか2Pかはリプレイごとに自動で決める。</summary>
    public const string MarkOwn = "自分指定";

    /// <summary>記録を削除するメニュー。件数は<see cref="ReplayOwnText.DeleteMenu"/>が付ける。</summary>
    public const string Delete = "記録削除";

    /// <summary>見出しの行のチェックの説明。表示中の行だけをチェックする。</summary>
    public const string CheckAllTip = "表示を全チェック";

    public const string ClearChecks = "チェック解除";

    /// <summary>削除の確認画面の3つのボタン。</summary>
    public const string DeleteAndExclude = "今後の一括登録から除外";

    /// <inheritdoc cref="DeleteAndExclude"/>
    public const string DeleteOnly = "記録のみ削除";

    /// <inheritdoc cref="DeleteAndExclude"/>
    public const string DeleteCancel = "キャンセル";

    public const string DeleteHeader = "リプレイ記録削除";

    /// <summary>メニューの対象が1件もないときの見出し。</summary>
    public const string NoTarget = "対象の行がありません";

    /// <summary>本体DBの場所が分からないとき。</summary>
    public const string NoDbDelete = "本体DBの場所が不明なため、記録を削除できません。";

    /// <summary>Layer 0の場所が未設定のとき。</summary>
    public const string NoLayer0Delete =
        "Layer 0の場所が未設定です。走査で作成した生tickを削除できないため、記録を削除できません。";

    /// <summary>確認を出す前に、対象のリプレイがすべて本体DBから消えていたとき。</summary>
    public static string AllMissing(int n)
        => "対象の" + n.ToString(System.Globalization.CultureInfo.InvariantCulture)
           + "件は、本体DBに登録されていません（削除対象がありません）。";

    /// <summary>除外の設定を保存できなかったので削除もやめたとき。</summary>
    public static string ExcludeSaveFailed(string? reason)
        => "設定（EnmaCho.ini）に書き込めなかったため、記録は削除していません: " + (reason ?? "理由不明");

    /// <summary>削除に失敗したとき。先に保存した除外の設定が残っていればそれも知らせる。</summary>
    public static string DeleteFailed(string reason, bool excludeSaved)
        => "記録を削除できませんでした: " + reason
           + (excludeSaved ? "（登録しない設定は保存済みです。設定画面の除外の一覧から外せます。）" : "");

    /// <summary>削除の結果。</summary>
    /// <param name="total">削除しようとした件数。</param>
    /// <param name="deleted">削除したリプレイの行数。</param>
    /// <param name="missing">行がなかった件数。</param>
    /// <param name="scanSessions">削除した走査のマッチの数。</param>
    /// <param name="detached">紐付けだけを外したマッチの数。</param>
    /// <param name="excludedAdded">除外に追加した件数。除外しない削除ではnull。</param>
    /// <param name="excludedAlready">すでに除外されていた件数。</param>
    public static string Deleted(int total, int deleted, int missing, int scanSessions, int detached,
                                 int? excludedAdded, int excludedAlready)
    {
        static string N(int v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var s = "記録を削除しました: " + N(total) + "件のうち削除" + N(deleted) + "件・対象なし" + N(missing)
                + "件 ／ 走査のマッチ" + N(scanSessions) + "本を削除、紐付けのみ解除したマッチ"
                + N(detached) + "本";
        if (excludedAdded is int added)
            s += " ／ 今後登録しないリプレイ: " + N(added) + "件を追加（追加済み" + N(excludedAlready) + "件）";
        return s + "。";
    }

    /// <summary>修復したコピーの行を削除するときに確認の文に添える。</summary>
    public const string FixedCopyReturns = "「・修復」の行の記録を削除すると、元のリプレイの行が一覧に戻ります。";

    // 被弾窓だけを削除するときの文言

    /// <summary>被弾窓だけを削除するメニュー。件数は<see cref="ReplayOwnText.DeleteWindowsMenu"/>が付ける。</summary>
    public const string DeleteWindows = "被弾窓のみ削除";

    public const string DeleteWindowsHeader = "被弾窓削除";

    /// <summary>被弾窓の削除の確認画面のボタン。</summary>
    public const string DeleteWindowsYes = "はい";

    /// <inheritdoc cref="DeleteWindowsYes"/>
    public const string DeleteWindowsNo = "いいえ";

    /// <summary>走査中に削除や整理を断るとき。履歴タブでも使う。</summary>
    /// <remarks>走査はLayer 0に被弾窓を書き足している。同時に削除すると書きかけの被弾窓と食い違う。</remarks>
    public const string BlockedByScan = "走査中は削除と整理ができません。";

    public const string NoDbWindows = "本体DBの場所が不明なため、被弾窓を削除できません。";

    public const string NoLayer0Windows = "Layer 0の場所が未設定のため、被弾窓を削除できません。";

    /// <summary>対象のリプレイのマッチに被弾窓が1本もないとき。</summary>
    public static string WindowsNothing(string line)
        => "削除する被弾窓はありません（" + line + "）。";

    /// <summary>被弾窓を削除した結果。</summary>
    /// <param name="line">対象の内訳（<see cref="HitWindowPrune.Line"/>）。</param>
    /// <param name="expected">確認を出したときに数えた本数。</param>
    /// <param name="deleted">実際に削除した本数。</param>
    /// <param name="dependent">索引など、被弾窓と一緒に削除した行の数。</param>
    public static string WindowsDeleted(string line, long expected, long deleted, long dependent)
    {
        static string N(long v) => v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        return "被弾窓を削除しました: " + N(expected) + "本のうち" + N(deleted)
               + "本（付随する行" + N(dependent) + "行）。対象: " + line;
    }

    public static string WindowsDeleteFailed(string reason)
        => "被弾窓を削除できませんでした: " + reason;

    // 被弾窓を削除した後に、Layer 0のファイルを縮小するときの文言。削除の結果に続けて出す

    public const string Compacting = "Layer 0を縮小しています…（数分かかる場合があります）";

    /// <summary>縮小している間にほかの操作を断るとき。</summary>
    public const string BlockedByCompact =
        "Layer 0の縮小中は、削除や、走査・監視の開始ができません。";

    public const string CompactSkippedMonitor =
        "監視中のため、Layer 0は縮小していません。監視を停止してから被弾窓を削除すると縮小します。";

    public const string CompactSkippedUnknown =
        "ドライブの空き容量を取得できなかったため、Layer 0は縮小していません。";

    public const string CompactNoFile = "Layer 0のファイルが見つからないため、縮小していません。";

    public static string CompactSkippedSpace(long freeBytes, long neededBytes)
        => "ドライブの空き容量が不足しているため、Layer 0は縮小していません（空き" + BackupLayout.Size(freeBytes)
           + "・必要な容量の目安" + BackupLayout.Size(neededBytes) + "）。";

    /// <summary>縮小の結果。<paramref name="beforeBytes"/>と<paramref name="afterBytes"/>は本体と<c>-wal</c>の合計。</summary>
    public static string CompactDone(long beforeBytes, long afterBytes, long walLeftBytes, TimeSpan elapsed)
        => "Layer 0を縮小しました: " + BackupLayout.Size(beforeBytes) + " → " + BackupLayout.Size(afterBytes)
           + "（所要時間" + Duration(elapsed) + "）。"
           + (walLeftBytes > 0
               ? "-walが" + BackupLayout.Size(walLeftBytes) + "残っています（他のプログラムが開いている間は縮小できません）。"
               : "");

    /// <summary>縮小の結果の文。ログに使う。画面には<see cref="ReplayOwnText.Compact"/>を使う。</summary>
    public static string Compact(Layer0CompactResult result)
        => result.Outcome switch
        {
            Layer0CompactOutcome.Compacted => CompactDone(
                result.BeforeBytes, result.AfterBytes, result.WalBytesLeft, result.Elapsed),
            Layer0CompactOutcome.NotEnoughSpace => CompactSkippedSpace(result.FreeBytes, result.NeededBytes),
            Layer0CompactOutcome.FreeSpaceUnknown => CompactSkippedUnknown,
            Layer0CompactOutcome.NoFile => CompactNoFile,
            _ => throw new InvalidOperationException("未対応のLayer0CompactOutcome: " + result.Outcome),
        };

    /// <summary>縮小に失敗したとき。被弾窓の削除は終わっていることも知らせる。</summary>
    /// <param name="reason">理由。縮小の処理が結果を返さなかったときはnull。</param>
    public static string CompactFailed(string? reason)
        => "被弾窓は削除しましたが、Layer 0を縮小できませんでした: " + (reason ?? NoResult);

    public const string NoResult = "結果を取得できませんでした";

    private static string Duration(TimeSpan t)
    {
        var s = (long)Math.Round(t.TotalSeconds);
        return s < 60
            ? s.ToString(System.Globalization.CultureInfo.InvariantCulture) + "秒"
            : (s / 60).ToString(System.Globalization.CultureInfo.InvariantCulture) + "分"
              + (s % 60).ToString(System.Globalization.CultureInfo.InvariantCulture) + "秒";
    }

    // 設定画面の「自分の名前」「自分のフォルダ」「除外中のリプレイ」の文言
    public const string OwnNameExplain =
        "登録した名前はそれぞれ個別に照合し、いずれか1つがリプレイの名前の一部に含まれていれば自分のリプレイと判定します（部分一致。"
        + "ワイルドカードは使用できません）。「mako」と登録すると「mako@th」「mako_Win」とも一致します。"
        + "短すぎる名前は他人の名前とも一致するため、名前の主要部分を登録してください。";

    public static string OwnNameExplainText => L.T(OwnNameExplain);

    public const string CaseSensitive = "大文字小文字の区別";

    public static string CaseSensitiveText => L.T(CaseSensitive);

    public const string OwnDirsHeader = "自分のフォルダ（複数可）";

    public static string OwnDirsHeaderText => L.T(OwnDirsHeader);

    public const string OwnDirsNote =
        "このフォルダ内（サブフォルダを含む）のリプレイは、名前が一致しなくても自分のリプレイとして登録します。"
        + "設定を解除した後に上段の「リロード」を押すと元に戻ります。";

    public static string OwnDirsNoteText => L.T(OwnDirsNote);

    public const string ExcludedHeader = "除外中のリプレイ（登録しません）";

    public static string ExcludedHeaderText => L.T(ExcludedHeader);

    /// <summary>「外す」を押しても保存するまでは設定ファイルが変わらないことの説明。書かないと外せていない不具合に見える。</summary>
    public const string ExcludedSaveNote = "「外す」の変更は「保存」を押すと反映されます。";

    public static string ExcludedSaveNoteText => L.T(ExcludedSaveNote);

    public const string ExcludedNote =
        "外すと次回の一括登録で再登録されます。走査の記録は復元されないため、再走査してください。";

    public static string ExcludedNoteText => L.T(ExcludedNote);

    public const string ExcludedWhere = "この一覧は設定ファイル（EnmaCho.ini）にのみ保存されます。";

    public static string ExcludedWhereText => L.T(ExcludedWhere);

    /// <summary>本体DBの場所が分からないとき。</summary>
    public const string NoDb = "本体DBの場所が不明なため、所有の設定を変更できません。";

    /// <summary>1件の所有を変えた結果。</summary>
    /// <remarks>元から同じ値だったときは「変わっていません」と出す。変えたときと同じ文にすると設定できなかったのか元から同じだったのかを区別できない。</remarks>
    /// <param name="label">設定した項目の文言（<see cref="Auto"/>など）。</param>
    /// <param name="changed">値が変わったか。</param>
    public static string Applied(long replayId, string label, bool changed)
        => "replay_id " + replayId.ToString(System.Globalization.CultureInfo.InvariantCulture)
           + "に「" + label + "」を"
           + (changed ? "しました。" : "していました（変わっていません）。");

    /// <summary>複数の行の所有を変えた結果。件数の意味は<see cref="OwnResultLine"/>を参照。</summary>
    public static string AppliedMany(int total, string label, int changed, int unchanged, int missing,
                                     int withoutSide)
        => "「" + label + "」: " + OwnResultLine(total, changed, unchanged, missing, withoutSide) + "。";

    /// <summary>所有を変えた結果の件数。</summary>
    /// <param name="total">対象の件数。</param>
    /// <param name="changed">値が変わった件数。</param>
    /// <param name="unchanged">元から同じ値だった件数。</param>
    /// <param name="missing">行がなかった件数。</param>
    /// <param name="withoutSide">「自分だが側は不明」になった件数。元からそうだった行も含む。これらの行は統計の集計に入らない。</param>
    public static string OwnResultLine(int total, int changed, int unchanged, int missing, int withoutSide)
    {
        static string N(int v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var s = "対象" + N(total) + "件のうち 変更" + N(changed) + "件・変更済み" + N(unchanged)
                + "件・対象なし" + N(missing) + "件";
        if (withoutSide > 0)
            s += "（うち サイドを特定できず「自分・サイド不明」になったもの" + N(withoutSide) + "件。統計の集計には入りません）";
        return s;
    }

    // 画面の言語にした文言。XAMLのx:Staticで使う

    public static string ClearChecksText => L.T(ClearChecks);

    public static string CheckAllTipText => L.T(CheckAllTip);

    public static string DeleteHeaderText => L.T(DeleteHeader);

    public static string DeleteAndExcludeText => L.T(DeleteAndExclude);

    public static string DeleteOnlyText => L.T(DeleteOnly);

    public static string DeleteCancelText => L.T(DeleteCancel);

    public static string DeleteWindowsHeaderText => L.T(DeleteWindowsHeader);

    public static string DeleteWindowsYesText => L.T(DeleteWindowsYes);

    public static string DeleteWindowsNoText => L.T(DeleteWindowsNo);
}
