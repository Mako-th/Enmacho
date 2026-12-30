using Microsoft.Data.Sqlite;

namespace TH09.Record;

/// <summary>自分の名前をDBから集め、名前の比べ方を設定から読む。名前の数え方と側の判定は<see cref="SessionSide"/>にある。</summary>
public static class OwnNameReader
{
    /// <summary>名前の大文字と小文字を区別しないか（設定の<c>own_name_ignore_case</c>）。設定がないか読めなければ区別しない。</summary>
    /// <remarks>
    /// 起動時の値を持つ<see cref="Paths.OwnNames"/>は使わず、呼ぶたびに今の設定を調べる。設定画面で切り替えた値を再起動なしで統計に反映するため。
    /// リプレイを登録するとき（<c>TH09.Drive.WatchCommand</c>）も同じ設定で側を判定する。
    /// </remarks>
    /// <param name="paths"><c>null</c> = <see cref="Paths.Default"/>。</param>
    public static bool IgnoreCaseFromConfig(Paths? paths = null)
        => (paths ?? Paths.Default).ReadOwnNameIgnoreCase();

    /// <summary>名前の一部が同じなら自分とみなすか（設定の<c>own_name_partial_match</c>）。設定がなければ<c>true</c>。設定画面には出していない。</summary>
    /// <remarks>起動時の値のまま変わらない。</remarks>
    public static bool PartialFromConfig(Paths? paths = null)
        => (paths ?? Paths.Default).OwnNames.Partial ?? true;

    /// <summary>自分のリプレイで使われている名前を集める。DBを読めなければ空を返す。</summary>
    public static OwnNames OwnReplayNames(SqliteConnection c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var rows = new List<(string? P1Name, string? P2Name, long? OwnerSide, long? OwnOverride)>();
        try
        {
            using var cmd = c.CreateCommand();
            // is_ownは読まない。利用者が自分か他人かを直した後は古い値が残っているため（判定はReplayOwn.Ofが行う）
            cmd.CommandText = "SELECT p1_name,p2_name,owner_side,own_override FROM replays";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                rows.Add((r.IsDBNull(0) ? null : r.GetString(0),
                          r.IsDBNull(1) ? null : r.GetString(1),
                          r.IsDBNull(2) ? null : r.GetInt64(2),
                          r.IsDBNull(3) ? null : r.GetInt64(3)));
            }
        }
        catch (SqliteException)
        {
            return new OwnNames([], [], null);
        }
        return SessionSide.TallyOwnNames(rows);
    }

    /// <summary>本体DBのパスを指定して名前を集める。</summary>
    /// <exception cref="FileNotFoundException">本体DBがないか開けない。</exception>
    public static OwnNames OwnReplayNames(string mainDb)
    {
        using var db = RecordDb.OpenReadOnly(mainDb)
            ?? throw new FileNotFoundException("本体DBを読み取り専用で開けません: " + mainDb, mainDb);
        return OwnReplayNames(db.Connection);
    }
}
