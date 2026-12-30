using System.Globalization;

namespace TH09.Layer0;

/// <summary>列名の一覧から組み立てた、枠ごとの列の番号。</summary>
/// <remarks>
/// 枠は敵や弾などを1つ入れる場所。列名は<c>p1_b0_x</c>のようにサイド・種類・枠の番号・項目の順に並ぶ。Exと爆風の列名にはサイドがない。
/// 列名だけから決まるのでblobには書かない。決め方を変えると書いてあるblobを読めなくなるので<c>ColumnCodec.Encoding</c>の名前も変える。
/// </remarks>
internal sealed class SlotLayout
{
    public const int X = 0, Y = 1, Kind = 2, State = 3;

    // 1枠に必要な項目（種類ごと）
    private static readonly string[] EnemyParts = ["x", "y", "kind"];
    private static readonly string[] BulletParts = ["x", "y", "kind", "state"];
    private static readonly string[] LaserParts = ["x", "y", "kind", "angle", "tail", "head", "width", "phase", "timer", "gate0", "gate2"];
    private static readonly string[] ExParts = ["x", "y", "kind", "side", "timer"];
    private static readonly string[] ShotParts = ["x", "y", "kind", "state", "w", "h"];
    private static readonly string[] HazardParts = ["x", "y", "pivot_x", "pivot_y", "half_x", "half_y", "radius", "angle"];
    private static readonly string[] BlastParts = ["x", "y", "kind", "word"];

    /// <summary>枠1つ。</summary>
    /// <param name="Number">枠の番号。列名に入っている数字。</param>
    /// <param name="Columns">列の番号。並びは種類ごとの<c>Parts</c>と同じ。列がなければ-1。</param>
    internal readonly record struct Slot(int Number, int[] Columns);

    /// <summary>サイドごとの枠。0 = 1P、1 = 2P。</summary>
    public readonly Slot[][] Enemies, Bullets, Lasers, Shots, Hazards;

    public readonly Slot[] Exes, Blasts;

    /// <summary>敵のxとyの列。添字はサイドと枠の番号。枠がなければ-1。</summary>
    public readonly (int X, int Y)[][] EnemyAt;

    /// <summary>Exのxとyの列。先頭の64枠だけ。</summary>
    public readonly (int X, int Y)[] ExAt;

    /// <summary>危険物のリストに載る可能性がある物（サイドごと）。ゲームがリストに載せる順（敵 → 弾 → レーザー → Ex）に並べる。</summary>
    public readonly Thing[][] Things;

    /// <summary>枠ごとにまとめて読み書きできるかどうか。</summary>
    /// <remarks>枠が1つもない、必要な列が足りない枠がある、枠の番号が扱える並びでない、のどれかに当たるとできない。</remarks>
    public readonly bool Complete = true;

    private readonly HashSet<int> _timers = [];
    private readonly Dictionary<int, (int Y, int Timer)> _exes = [];

    /// <summary>物が出てからのtick数が入っている列か（レーザーとExの<c>timer</c>）。</summary>
    public bool IsTimer(int column) => _timers.Contains(column);

    /// <summary>Exのxの列の番号から同じ枠のyの列と<c>timer</c>の列の番号を取得する。</summary>
    public (int Y, int Timer) PartnersOfEx(int x) => _exes[x];

    public SlotLayout(IReadOnlyList<string> names)
    {
        var at = new Dictionary<string, int>(names.Count, StringComparer.Ordinal);
        for (int i = 0; i < names.Count; i++) at[names[i]] = i;
        bool complete = true, any = false;

        Slot[] Find(string stem, string[] parts)
        {
            var found = new List<Slot>();
            for (int i = 0; i < 1024; i++)
            {
                string slot = stem + i.ToString(CultureInfo.InvariantCulture) + "_";
                if (!at.ContainsKey(slot + "x")) continue;
                int[] columns = [.. parts.Select(p => at.GetValueOrDefault(slot + p, -1))];
                if (columns.Contains(-1)) complete = false;
                found.Add(new Slot(i, columns));
                any = true;
            }
            return [.. found];
        }
        Slot[][] Both(string kind, string[] parts) => [Find("p1_" + kind, parts), Find("p2_" + kind, parts)];

        (Enemies, Bullets, Lasers) = (Both("e", EnemyParts), Both("b", BulletParts), Both("l", LaserParts));
        (Shots, Hazards) = (Both("s", ShotParts), Both("h", HazardParts));
        (Exes, Blasts) = (Find("ex", ExParts), Find("blast", BlastParts));

        // 危険物と爆風は先頭から詰めて並ぶリストなので枠の番号が0から続いていなければならない
        foreach (var list in (Slot[][])[.. Hazards, Blasts])
            for (int i = 0; i < list.Length; i++) if (list[i].Number != i) complete = false;
        if (Enemies.Any(s => s.Length > 0 && s[^1].Number >= 255)) complete = false;
        Complete = complete && any;
        if (!Complete) { EnemyAt = Empty(); ExAt = []; Things = [[], []]; return; }

        EnemyAt = Empty();
        foreach (var (side, list) in Enemies.Index()) foreach (var s in list) EnemyAt[side][s.Number] = (s.Columns[X], s.Columns[Y]);
        foreach (var s in Lasers.SelectMany(l => l)) _timers.Add(s.Columns[8]);
        foreach (var s in Exes)
        {
            _timers.Add(s.Columns[4]);
            _exes[s.Columns[X]] = (s.Columns[Y], s.Columns[4]);
        }
        ExAt = [.. Exes.Take(64).Select(s => (s.Columns[X], s.Columns[Y]))];
        // Thingの1番目の引数は種類。0 = 敵、1 = 弾、2 = レーザー、3 = Ex
        Things = [.. Enumerable.Range(0, 2).Select(side => (Thing[])
        [
            .. Enemies[side].Select(s => new Thing(0, s.Number, s.Columns[X], s.Columns[Y], s.Columns[Kind])),
            .. Bullets[side].Select(s => new Thing(1, s.Number, s.Columns[X], s.Columns[Y], s.Columns[Kind], Phase: s.Columns[State])),
            .. Lasers[side].Select(s => new Thing(2, s.Number, s.Columns[X], s.Columns[Y], s.Columns[Kind], s.Columns[3], s.Columns[4], s.Columns[5], s.Columns[6],
                                                  Phase: s.Columns[7], Timer: s.Columns[8], Gate2: s.Columns[10])),
            .. Exes.Select(s => new Thing(3, s.Number, s.Columns[X], s.Columns[Y], s.Columns[Kind], Side: s.Columns[3])),
        ])];

        static (int, int)[][] Empty() => [.. Enumerable.Range(0, 2).Select(_ => Enumerable.Repeat((-1, -1), 256).ToArray())];
    }
}
