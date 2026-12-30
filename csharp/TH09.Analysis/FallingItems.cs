namespace TH09.Analysis;

/// <summary>落ちているアイテム1個。</summary>
/// <param name="Slot">サイドごとの枠の番号（0〜3）。</param>
/// <param name="Kind">種類の番号。名前は<see cref="FallingItems.KindLabel"/>で求める。</param>
/// <param name="X">盤内座標。</param>
/// <param name="Y">盤内座標。</param>
public readonly record struct FallingItem(int Slot, int Kind, double X, double Y);

/// <summary>落ちているアイテムを被弾窓の記録から読む。</summary>
/// <remarks>
/// ゲームはサイドごとに4枠を<c>Player+0x30454</c>に持つ（1枠<c>0x2C4</c>バイト）。
/// <c>valid</c>が0なら空き枠で残りの3つの値は前にあったアイテムのもの。必ず<c>valid</c>を先に見る。
/// 両方のサイドを記録するのはv16から。v14とv15はLevel 60のCPUのサイドだけで記録していないサイドは全部0なので空の一覧になる。
/// </remarks>
public static class FallingItems
{
    public const int SlotCount = 4;

    public const int KindCount = 4;

    // 種類の番号の意味。アイテムを取ったときの処理（0x0041DC20）が枠の+0x00の値で4つに分岐する（0x0041DCDD: jmp *0x41df50(,%eax,4)、分岐先の表は0x0041DF50）
    // 0 = G: チャージゲージ（+0x30388）に400を足し、400で止める（0x0041DCE4: push 0x43c80000、call 0x41bc90、上限は0x0041BCF6）
    // 1 = 弾: 相手のサイドに弾を出す。0x0040CCC0を0xA + 内部ランク + 2×難易度 回呼ぶ（0x0041DCF5〜）
    // 2 = EX: EXポイント400を渡す（0x0041DEB6: call 0x41d150(…, 1, 0, 0x190, 0)）
    // 3 = 点: スペルポイント70000を渡す（0x0041DECA: call 0x41d150(…, 0, 0, 0, 0x11170)）
    // 0・2・3はアイテムが消えたtickにそれぞれゲージ・白弾ポイント・スペルポイントが増えた記録とも合う（EXは同じ呼び出しで白弾ポイントも1増やす）。
    // 1はほかの3つを除いた残りとして決めた（推定）
    private static readonly string[] KindLabels = ["G", "弾", "EX", "点"];

    /// <summary>種類の名前。知らない番号は<c>?</c>。</summary>
    public static string KindLabel(int kind) =>
        (uint)kind < (uint)KindLabels.Length ? KindLabels[kind] : "?";

    private static string Word(int side, int slot, string tail) => "p" + side + "_item" + slot + "_" + tail;

    /// <summary>tick <paramref name="i"/>に<paramref name="side"/>のサイドで落ちているアイテム。1個もなければ空の一覧。</summary>
    /// <remarks>値を読めないtickは<c>null</c>。</remarks>
    public static List<FallingItem>? At(Window w, int i, int side)
    {
        var outList = new List<FallingItem>();
        for (int k = 0; k < SlotCount; k++)
        {
            var valid = w.MainAt(Word(side, k, "valid"), i);
            if (valid is null) return null;        // このtickの記録を読めない
            if (valid.Value == 0) continue;
            var kind = w.MainAt(Word(side, k, "kind"), i);
            var x = w.MainAt(Word(side, k, "x"), i);
            var y = w.MainAt(Word(side, k, "y"), i);
            if (kind is null || x is null || y is null) continue;     // アイテムはあるが値を読めないので描けない
            outList.Add(new FallingItem(k, (int)kind.Value, x.Value, y.Value));
        }
        return outList;
    }

    /// <summary>落ちているアイテムの自己検査。合成した被弾窓を使う。<c>null</c> = 合格、文字列 = 不合格の理由。</summary>
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        // 1tickだけの記録。枠1にG、枠3に点がある
        // 操作の種別（p2_control）の列は入れない。CPUのサイドだけを読む実装に変わるとnullになり、検査で分かる
        Dictionary<string, TickValue[]> Ring()
        {
            var m = new Dictionary<string, TickValue[]>(StringComparer.Ordinal);
            // 枠ごとの (kind, x, y, valid)。空き枠には前にあったアイテムの値を入れる
            (long K, double X, double Y, long V)[] slots =
                [(2, 99.0, 99.0, 0), (0, 0.0, 54.5, 1), (1, -88.0, 300.0, 0), (3, 40.25, 200.0, 1)];
            for (int k = 0; k < SlotCount; k++)
            {
                m["p2_item" + k + "_kind"] = [TickValue.Int(slots[k].K)];
                m["p2_item" + k + "_x"] = [TickValue.Float(slots[k].X)];
                m["p2_item" + k + "_y"] = [TickValue.Float(slots[k].Y)];
                m["p2_item" + k + "_valid"] = [TickValue.Int(slots[k].V)];
            }
            return m;
        }

        yield return ("validが立つ枠だけを返す（枠1と3。valid=0 の残骸は返さない）", () =>
        {
            var got = At(WindowCut.Synth(1, Ring(), side: 2), 0, 2);
            if (got is null) return "null（記録しているサイドなのに）";
            return string.Join(",", got.Select(g => $"{g.Slot}:{g.Kind}")) == "1:0,3:3"
                ? null : "返った枠: " + string.Join(",", got.Select(g => $"{g.Slot}:{g.Kind}"));
        });
        yield return ("座標は一切変えずに返す（x=0 は0のまま。原点をずらさない）", () =>
        {
            var got = At(WindowCut.Synth(1, Ring(), side: 2), 0, 2)!;
            return got.Count == 2 && got[0].X == 0.0 && got[0].Y == 54.5 && got[1].X == 40.25 && got[1].Y == 200.0
                ? null : "座標が変わった";
        });
        yield return ("否定: validを見ない誤った実装なら4枠すべてを返してしまう", () =>
        {
            // validを見ない実装。validが0の枠0と枠2も数える
            var w = WindowCut.Synth(1, Ring(), side: 2);
            int legacy = Enumerable.Range(0, SlotCount).Count(k => w.MainAt(Word(2, k, "kind"), 0) is not null);
            var got = At(w, 0, 2)!;
            return legacy == 4 && got.Count == 2 ? null : $"誤った実装{legacy} / 本番の実装{got.Count}";
        });
        yield return ("CPUかどうかで出し分けない: 操作の語（control / cpu_level）が無くても枠1と3を返す", () =>
            At(WindowCut.Synth(1, Ring(), side: 2), 0, 2) is { Count: 2 } ? null : "返らない");
        yield return ("否定: 誤った実装（Level 60のCPUのサイドだけ）を足すと、人間のサイド（control=0）がnullになる", () =>
        {
            // CPUのサイドだけを読む実装なら人間のサイドが読めず、本番の実装なら読めることをチェックする
            var m = Ring();
            m["p2_control"] = [TickValue.Int(0)];
            m["p2_cpu_level"] = [TickValue.Int(0)];
            var w = WindowCut.Synth(1, m, side: 2);
            bool legacyRecords = w.MainAt("p2_control", 0) == 1 && w.MainAt("p2_cpu_level", 0) == 60;
            return !legacyRecords && At(w, 0, 2) is { Count: 2 } ? null : "誤った実装の条件が人間のサイドを落とさない／本番の実装が落とした";
        });
        yield return ("「無い」と「測っていない」を分ける: 全枠valid=0 は空の一覧（nullではない）", () =>
        {
            var m = Ring();
            for (int k = 0; k < SlotCount; k++) m["p2_item" + k + "_valid"] = [TickValue.Int(0)];
            var got = At(WindowCut.Synth(1, m, side: 2), 0, 2);
            return got is { Count: 0 } ? null : got is null ? "null（測っていない扱い）" : "空でない";
        });
        yield return ("区画が読めない（validが欠測）tickはnull", () =>
        {
            var m = Ring();
            m["p2_item1_valid"] = [TickValue.Missing];
            return At(WindowCut.Synth(1, m, side: 2), 0, 2) is null ? null : "nullにならない";
        });
        yield return ("反対のサイドの列を読まない（p1を引くとp1の列が無いのでnull）", () =>
            At(WindowCut.Synth(1, Ring(), side: 2), 0, 1) is null ? null : "p2の値をp1として返した");
        yield return ("種類の名前: 0=G 1=弾2=EX 3=点、範囲外は ?（推測で割り当てない）", () =>
            string.Join("/", KindLabel(0), KindLabel(1), KindLabel(2), KindLabel(3), KindLabel(4), KindLabel(-1))
            == "G/弾/EX/点/?/?" ? null : "名前が違う");
    }
}
