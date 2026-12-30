using System.Globalization;

using Microsoft.Data.Sqlite;

using Aliases = TH09.Generated.DbColumns.PlayerAliases;
using Players = TH09.Generated.DbColumns.Players;

namespace TH09.Record;

/// <summary>利用者が1人にまとめた相手。</summary>
/// <param name="DisplayName">統計に出す名前。利用者が入力した文字。</param>
/// <param name="Names">まとめた元の名前。記録に入っている文字のまま。</param>
public sealed record PlayerGroup(long PlayerId, string DisplayName, IReadOnlyList<string> Names);

/// <summary>まとめ方を保存した結果。<see cref="NameEmpty"/>から下の値では本体DBに何も書いていない。</summary>
public enum PlayerGroupStatus
{
    /// <summary>まとめた（または中身を変えた）。</summary>
    Saved,
    /// <summary>元の名前1つをそのまま使う指定だったので、まとまりを作らなかった（既にあれば削除した）。</summary>
    Cleared,
    /// <summary>表示する名前が空。</summary>
    NameEmpty,
    /// <summary>元の名前が1つも選ばれていない。</summary>
    NoneSelected,
    /// <summary>表示する名前を別のまとまりが使っている。</summary>
    NameUsedByGroup,
    /// <summary>表示する名前が、まとまりに含めない相手の元の名前と同じ。</summary>
    NameUsedByOpponent,
}

/// <summary>同じ人の別の名前を利用者が1つにまとめた指定（<c>players</c>・<c>player_aliases</c>）を読み書きする。</summary>
/// <remarks>
/// 元の記録（<c>replays</c>・<c>session_net_play</c>・<c>replay_marks</c>）の名前は書き換えない。集計する側が読むときに置き換える。
/// 名前の一致は統計の集計と同じく文字がすべて同じかどうかで見る（大文字と小文字も区別する）。
/// 書き手のロックは取らない。このロックは<c>sessions</c>に書くもの同士の排他であり、このクラスは<c>sessions</c>に書かないため。監視や走査の間も保存できる。
/// </remarks>
public static class PlayerGroups
{
    /// <summary>表示する名前を保存する形にする。制御文字と前後の空白を除く。</summary>
    public static string CleanName(string? name) =>
        name is null ? "" : string.Concat(name.Where(c => !char.IsControl(c))).Trim();

    /// <summary>本体DBを読み取り専用で開いてまとまりを全部読む。</summary>
    /// <exception cref="IOException">開けない。</exception>
    /// <exception cref="SqliteException">表がないか読めない。</exception>
    public static IReadOnlyList<PlayerGroup> Read(string mainDb)
    {
        using var db = RecordDb.OpenReadOnly(mainDb)
                       ?? throw new IOException("本体DBを開けませんでした: " + mainDb);
        return Load(db.Connection);
    }

    /// <summary>まとまりを全部読む（<c>player_id</c>の順）。</summary>
    /// <exception cref="SqliteException">表がないか読めない。</exception>
    public static IReadOnlyList<PlayerGroup> Load(SqliteConnection conn, SqliteTransaction? tx = null)
    {
        ArgumentNullException.ThrowIfNull(conn);
        var names = new Dictionary<long, List<string>>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = $"SELECT {Aliases.PlayerId},{Aliases.Name} FROM {Aliases.Table}"
                            + $" ORDER BY {Aliases.Name}";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (!names.TryGetValue(r.GetInt64(0), out var list))
                    names.Add(r.GetInt64(0), list = []);
                list.Add(r.GetString(1));
            }
        }
        var groups = new List<PlayerGroup>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = $"SELECT {Players.PlayerId},{Players.DisplayName} FROM {Players.Table}"
                            + $" ORDER BY {Players.PlayerId}";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                if (names.TryGetValue(r.GetInt64(0), out var list))
                    groups.Add(new PlayerGroup(r.GetInt64(0), r.GetString(1), list));
        }
        return groups;
    }

    /// <summary><paramref name="names"/>を<paramref name="displayName"/>の1人にまとめる。</summary>
    /// <remarks>ほかのまとまりに入っている名前は、そこから外してこのまとまりに入れる。外した結果、元の名前が1つもなくなったまとまりと、表示名と同じ名前1つだけになったまとまりは削除する。</remarks>
    /// <param name="editing">中身を変えるまとまりの<c>player_id</c>。新しくまとめるなら<c>null</c>。</param>
    /// <param name="names">まとめる元の名前。<paramref name="editing"/>の中身はこれに置き換わる。</param>
    /// <param name="opponents">記録にある相手の元の名前。表示名がまとまりの外の相手と重なるかどうかを調べるのに使う。</param>
    /// <exception cref="FileNotFoundException">本体DBがない。</exception>
    /// <exception cref="SqliteException">ほかの処理がロックを持っているなど。</exception>
    /// <exception cref="RecordSchemaException">本体DBの形式が合わない。</exception>
    public static PlayerGroupStatus Save(string mainDb, long? editing, string displayName,
                                         IEnumerable<string> names, IEnumerable<string> opponents)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(opponents);
        var display = CleanName(displayName);
        if (display.Length == 0) return PlayerGroupStatus.NameEmpty;
        var members = new HashSet<string>(names.Where(n => n.Length > 0), StringComparer.Ordinal);
        if (members.Count == 0) return PlayerGroupStatus.NoneSelected;
        var single = members.Count == 1 && members.Contains(display);

        using var db = Open(mainDb);
        var c = db.Connection;
        using var tx = c.BeginTransaction();
        var groups = Load(c, tx);

        var emptied = new List<long>();
        var kept = new List<PlayerGroup>();
        foreach (var g in groups.Where(g => g.PlayerId != editing))
        {
            var rest = g.Names.Where(n => !members.Contains(n)).ToList();
            if (rest.Count == g.Names.Count) kept.Add(g);
            else if (rest.Count == 0 || (rest.Count == 1 && rest[0] == g.DisplayName)) emptied.Add(g.PlayerId);
            else kept.Add(g with { Names = rest });
        }
        if (!single)
        {
            if (kept.Any(g => g.DisplayName == display)) return PlayerGroupStatus.NameUsedByGroup;
            if (!members.Contains(display)
                && opponents.Concat(groups.SelectMany(g => g.Names)).Contains(display, StringComparer.Ordinal))
                return PlayerGroupStatus.NameUsedByOpponent;
        }

        // player_aliasesの行はplayersの行を参照するので先に削除する
        foreach (var name in members) Run(c, tx, $"DELETE FROM {Aliases.Table} WHERE {Aliases.Name}=$0", name);
        foreach (var id in emptied) Delete(c, tx, id);
        var keep = !single && editing is { } e && groups.Any(g => g.PlayerId == e);
        if (editing is { } old)
        {
            if (keep) Run(c, tx, $"DELETE FROM {Aliases.Table} WHERE {Aliases.PlayerId}=$0", old);
            else Delete(c, tx, old);
        }
        if (!single)
        {
            long id;
            if (keep)
            {
                id = editing!.Value;
                Run(c, tx, $"UPDATE {Players.Table} SET {Players.DisplayName}=$1 WHERE {Players.PlayerId}=$0",
                    id, display);
            }
            else
            {
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = $"INSERT INTO {Players.Table}({Players.DisplayName},{Players.CreatedAt})"
                                + " VALUES($0,$1) RETURNING " + Players.PlayerId;
                cmd.Parameters.AddWithValue("$0", display);
                cmd.Parameters.AddWithValue("$1", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            foreach (var name in members)
                Run(c, tx, $"INSERT INTO {Aliases.Table}({Aliases.Name},{Aliases.PlayerId}) VALUES($0,$1)",
                    name, id);
        }
        tx.Commit();
        return single ? PlayerGroupStatus.Cleared : PlayerGroupStatus.Saved;
    }

    /// <summary>まとまりを削除する。元の名前はそれぞれの名前で集計される状態に戻る。</summary>
    /// <remarks>例外は<see cref="Save"/>と同じ。</remarks>
    public static void Remove(string mainDb, long playerId)
    {
        using var db = Open(mainDb);
        using var tx = db.Connection.BeginTransaction();
        Delete(db.Connection, tx, playerId);
        tx.Commit();
    }

    /// <summary><paramref name="destination"/>のまとまりを<paramref name="source"/>の内容に置き換える。</summary>
    /// <remarks>
    /// 走査で作った新しい本体DBに入れ替える直前に呼ぶ。走査の間に画面で保存したまとめ方は今の本体DBにしかないため。
    /// どちらかがSQLiteのDBでないか、<paramref name="source"/>にまとまりの表がなければ何もしない。
    /// </remarks>
    /// <returns>コピーしたまとまりの数。</returns>
    public static int Copy(string source, string destination)
    {
        if (!RecordDb.IsSqliteFile(source) || !RecordDb.IsSqliteFile(destination)) return 0;
        IReadOnlyList<PlayerGroup> groups;
        var created = new Dictionary<long, string>();
        using (var from = RecordDb.OpenReadOnly(source)
                          ?? throw new IOException("本体DBを開けませんでした: " + source))
        {
            var tables = from.TableNames();
            if (!tables.Contains(Players.Table) || !tables.Contains(Aliases.Table)) return 0;
            groups = Load(from.Connection);
            using var cmd = from.Connection.CreateCommand();
            cmd.CommandText = $"SELECT {Players.PlayerId},{Players.CreatedAt} FROM {Players.Table}"
                            + $" WHERE {Players.CreatedAt} IS NOT NULL";
            using var r = cmd.ExecuteReader();
            while (r.Read()) created[r.GetInt64(0)] = r.GetString(1);
        }

        using var to = RecordDb.OpenReadWrite(destination);
        var c = to.Connection;
        using var tx = c.BeginTransaction();
        Run(c, tx, $"DELETE FROM {Aliases.Table}");
        Run(c, tx, $"DELETE FROM {Players.Table}");
        foreach (var g in groups)
        {
            Run(c, tx, $"INSERT INTO {Players.Table}({Players.PlayerId},{Players.DisplayName},{Players.CreatedAt})"
                       + " VALUES($0,$1,$2)",
                g.PlayerId, g.DisplayName, created.GetValueOrDefault(g.PlayerId) ?? (object)DBNull.Value);
            foreach (var name in g.Names)
                Run(c, tx, $"INSERT INTO {Aliases.Table}({Aliases.Name},{Aliases.PlayerId}) VALUES($0,$1)",
                    name, g.PlayerId);
        }
        tx.Commit();
        return groups.Count;
    }

    private static RecordDb Open(string mainDb)
    {
        ArgumentNullException.ThrowIfNull(mainDb);
        // OpenReadWriteはファイルがないと空のDBを作るので先に調べる
        if (!File.Exists(mainDb))
            throw new FileNotFoundException("本体DBがありません: " + mainDb, mainDb);
        var db = RecordDb.OpenReadWrite(mainDb);
        try
        {
            SchemaVersion.PrepareWithoutLock(db);
        }
        catch
        {
            db.Dispose();
            throw;
        }
        return db;
    }

    private static void Delete(SqliteConnection c, SqliteTransaction tx, long playerId)
    {
        Run(c, tx, $"DELETE FROM {Aliases.Table} WHERE {Aliases.PlayerId}=$0", playerId);
        Run(c, tx, $"DELETE FROM {Players.Table} WHERE {Players.PlayerId}=$0", playerId);
    }

    private static void Run(SqliteConnection c, SqliteTransaction tx, string sql, params object[] values)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        for (var i = 0; i < values.Length; i++)
            cmd.Parameters.AddWithValue("$" + i.ToString(CultureInfo.InvariantCulture), values[i]);
        cmd.ExecuteNonQuery();
    }
}
