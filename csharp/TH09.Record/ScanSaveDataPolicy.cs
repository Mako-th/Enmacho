using Microsoft.Data.Sqlite;
using TH09.Record.Generated;

using Links = TH09.Generated.DbColumns.SessionReplays;

namespace TH09.Record;

/// <summary>走査の種類をセーブデータのバックアップを取る条件で分けたもの。</summary>
public enum SaveDataBackupRunKind
{
    /// <summary>取らない。リプレイの登録だけをするときと、一括の走査ではないとき（<c>--single</c> / <c>--auto</c> / <c>--list</c> / <c>--verify</c> / <c>--backup</c>）。</summary>
    Never,

    /// <summary>初回の走査のときだけ取る。未走査のリプレイだけを走査するとき（<c>--run new</c>）。</summary>
    FirstOnly,

    /// <summary>毎回取る。既存の記録を置き換えるとき（<c>--run rescan</c> / <c>reset-scans</c> / <c>reset-all</c>）。</summary>
    Always,
}

/// <summary>バックアップを取るかの答え。取らないときは理由も分かる。</summary>
public enum SaveDataBackupDecision
{
    Take,

    /// <summary>設定（<c>scan_save_data_backup</c>）か<c>--save-data-backup off</c>でオフになっている。</summary>
    SettingOff,

    /// <summary>初回の走査ではない。<see cref="SaveDataBackupRunKind.FirstOnly"/>のときだけ返る。</summary>
    NotFirstScan,

    /// <summary>バックアップを取らない種類の走査だった（<see cref="SaveDataBackupRunKind.Never"/>）。</summary>
    ModeNever,
}

/// <summary>走査の前にゲームのセーブデータのバックアップを取るかを決める。</summary>
/// <remarks>走査の子プロセス（<c>TH09.Drive.ScanSaveData</c>）と、走査の前に注意書きを出すアプリ本体の両方が使う。別々に判定すると画面で「取る」と案内したのに取らないことが起きるため。</remarks>
public static class ScanSaveDataPolicy
{
    /// <summary>走査の種類・設定・初回かどうかの順に見てバックアップを取るかを決める。</summary>
    /// <param name="settingOn">設定か<c>--save-data-backup</c>で取ることになっているか。</param>
    /// <param name="isFirstScan">初回の走査かを調べる関数（<see cref="IsFirstScan"/>）。本体DBを開くので必要なときだけ呼ぶ。</param>
    public static SaveDataBackupDecision Decide(bool settingOn, SaveDataBackupRunKind run, Func<bool> isFirstScan)
    {
        ArgumentNullException.ThrowIfNull(isFirstScan);
        if (run == SaveDataBackupRunKind.Never) return SaveDataBackupDecision.ModeNever;
        if (!settingOn) return SaveDataBackupDecision.SettingOff;
        if (run == SaveDataBackupRunKind.FirstOnly && !isFirstScan()) return SaveDataBackupDecision.NotFirstScan;
        return SaveDataBackupDecision.Take;
    }

    /// <summary>初めての走査かどうか。走査で紐付けたマッチ（<c>session_replays.link_method='replay-scan'</c>）が本体DBに1本もなければ初めてとみなす。</summary>
    /// <remarks>DBや表がないときと読めないときも初めてとみなす。余分に取っても容量を使うだけで済むが、取り損ねた走査前のセーブデータは後から取れないため。</remarks>
    public static bool IsFirstScan(string mainDb)
    {
        ArgumentException.ThrowIfNullOrEmpty(mainDb);
        using var db = RecordDb.OpenReadOnly(mainDb);
        if (db is null) return true;
        try
        {
            if (!db.TableNames().Contains(Links.Table, StringComparer.Ordinal)) return true;
            using var cmd = db.Connection.CreateCommand();
            cmd.CommandText = $"SELECT 1 FROM {Links.Table} WHERE {Links.LinkMethod}=$0 LIMIT 1";
            cmd.Parameters.AddWithValue("$0", ScanLink.Method);
            return cmd.ExecuteScalar() is null;
        }
        catch (SqliteException)
        {
            return true;
        }
    }
}
