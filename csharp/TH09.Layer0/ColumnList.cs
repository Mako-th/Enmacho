using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace TH09.Layer0;

/// <summary>列の名前から決まる役割。書き込む方式とOSの時刻の刻みを決めるのに使う。</summary>
internal enum ColumnRole : byte
{
    Other,
    Position,
    Rng,
    Player,
    /// <summary>画面に表示される得点。対になるのは実際の得点の列。</summary>
    Shown,
    /// <summary>OSの時刻。</summary>
    Clock,
}

/// <summary>列の名前の一覧。列の役割・対になる列・枠の組み合わせも名前から決める。</summary>
/// <remarks>Layer 0には同じ一覧を1回だけ書き、セグメントと被弾窓の行は番号（<see cref="Id"/>）で指す。</remarks>
public sealed class ColumnList
{
    /// <summary>列の名前。blobの中の列もこの順に並ぶ。</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>一覧の番号。中身のSHA-256の先頭8バイトなので別のLayer 0でも同じ一覧なら同じ番号になる。</summary>
    public long Id { get; }

    /// <summary>DBに保存する文字列（名前を改行でつないだもの）。</summary>
    public string Text { get; }

    /// <summary>一覧の文字列のCRC-32。blobのチェックサムの計算に入れるので違う一覧で読むと例外になる。</summary>
    internal uint Crc { get; }

    internal ColumnRole[] Roles { get; }

    /// <summary>対になる列の番号。自機の座標には同じサイドの入力、画面の得点には実際の得点、ほかの列には同じ枠のxが対になる。なければ-1。</summary>
    internal int[] Partners { get; }

    internal SlotLayout Slots { get; }

    /// <summary>役割ごとの列の本数と種類ごとの枠の本数。列の名前が変わると専用の方式がエラーなしで使われなくなるので自己検査で本数を見る。</summary>
    internal string RoleSummary
    {
        get
        {
            static int Sum(SlotLayout.Slot[][] both) => both.Sum(side => side.Length);
            var roles = Roles.Where(r => r != ColumnRole.Other).GroupBy(r => r).OrderBy(g => g.Key).Select(g => $"{g.Key}={g.Count()}");
            string slots = !Slots.Complete ? "枠=なし"
                : $"敵={Sum(Slots.Enemies)} 弾={Sum(Slots.Bullets)} レーザー={Sum(Slots.Lasers)} Ex={Slots.Exes.Length}"
                  + $" ショット={Sum(Slots.Shots)} 危険物={Sum(Slots.Hazards)} 爆風={Slots.Blasts.Length}";
            return string.Join(' ', roles) + " " + slots;
        }
    }

    public ColumnList(IReadOnlyList<string> names)
    {
        Names = [.. names];
        if (Names.Count == 0) throw new InvalidDataException("列の名前が0本です");
        var at = new Dictionary<string, int>(Names.Count, StringComparer.Ordinal);
        for (int i = 0; i < Names.Count; i++)
        {
            if (Names[i].Length == 0 || Names[i].Contains('\n'))
                throw new InvalidDataException($"列の名前にできない文字です（{i}本目）");
            if (!at.TryAdd(Names[i], i)) throw new InvalidDataException("同じ名前の列が2本あります: " + Names[i]);
        }

        Text = string.Join('\n', Names);
        var utf8 = System.Text.Encoding.UTF8.GetBytes(Text);
        Id = BinaryPrimitives.ReadInt64BigEndian(SHA256.HashData(utf8));
        Crc = Crc32.Compute(utf8);

        Roles = new ColumnRole[Names.Count];
        Partners = new int[Names.Count];
        for (int i = 0; i < Names.Count; i++) (Roles[i], Partners[i]) = RoleOf(Names[i], at);
        Slots = new SlotLayout(Names);
    }

    // 座標の列はどれも名前が`_x`か`_y`で終わる（大きさの`half_x`と`half_y`を除く）。
    private static (ColumnRole Role, int Partner) RoleOf(string name, Dictionary<string, int> at)
    {
        if (name == "rng_state") return (ColumnRole.Rng, -1);
        if (name == "os_interrupt_time_lo") return (ColumnRole.Clock, -1);
        if (name is "p1_score_raw" or "p2_score_raw" && at.TryGetValue(name[..3] + "score_mirror", out int real)) return (ColumnRole.Shown, real);
        bool isX = name.EndsWith("_x", StringComparison.Ordinal);
        if (!isX && !name.EndsWith("_y", StringComparison.Ordinal)
            || name.EndsWith("half" + name[^2..], StringComparison.Ordinal))
            return (ColumnRole.Other, XOfSlot(name, at));

        var stem = name[..^2];
        if (stem is "p1_pos" or "p2_pos" && at.TryGetValue(stem[..3] + "input_replay", out int input))
            return (ColumnRole.Player, input);
        return (ColumnRole.Position, isX ? -1 : XOfSlot(name, at));
    }

    /// <summary>同じ枠のxの列。<c>p1_b12_y</c>や<c>p1_b12_state</c>なら<c>p1_b12_x</c>。なければ-1。</summary>
    private static int XOfSlot(string name, Dictionary<string, int> at)
    {
        for (int i = name.LastIndexOf('_'); i > 0; i = name.LastIndexOf('_', i - 1))
            if (SlotKind(name[..i]) is not null && at.TryGetValue(name[..i] + "_x", out int x)) return x;
        return -1;
    }

    /// <summary>枠の種類。<c>p1_b12</c>なら<c>b</c>、<c>ex3</c>なら<c>ex</c>。枠の名前でなければ<c>null</c>。</summary>
    private static string? SlotKind(string slot)
    {
        var head = slot.TrimEnd("0123456789".ToCharArray());
        if (head.Length == slot.Length) return null;
        return head.StartsWith("p1_", StringComparison.Ordinal) || head.StartsWith("p2_", StringComparison.Ordinal)
            ? head[3..] : head;
    }

    // ------------------------------------------------------------------ 表

    // 番号は一覧の中身から決まるので読み込んだ一覧はどのLayer 0でも使い回せる
    private static readonly ConcurrentDictionary<long, ColumnList> Known = new();

    /// <summary>番号から一覧を取得する。</summary>
    /// <exception cref="InvalidDataException">一覧がないか、中身が番号と合わない。</exception>
    public static ColumnList Read(SqliteConnection conn, long id)
    {
        if (Known.TryGetValue(id, out var known)) return known;
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT names FROM column_lists WHERE id=$i";
        cmd.Parameters.AddWithValue("$i", id);
        var text = cmd.ExecuteScalar() as string
                   ?? throw new InvalidDataException($"列の名前の一覧{id}がLayer 0にありません");
        var list = new ColumnList(text.Split('\n'));
        if (list.Id != id) throw new InvalidDataException($"列の名前の一覧{id}の中身が番号と合いません");
        return Known.GetOrAdd(id, list);
    }
}
