using System.Globalization;
using TH09.Generated;

namespace TH09.Analysis;

/// <summary>危険物の当たり判定の形。ゲーム（<c>0x0041D900</c>から）と同じく要素の半径と角度で決まる。</summary>
public enum HazardKind
{
    /// <summary>軸に平行な矩形（<c>0x0041BDF0</c>）。半径も角度も0の要素。</summary>
    Aabb,
    /// <summary>円（<c>0x0041BE70</c>）。半径が0以外の要素。</summary>
    Circle,
    /// <summary>回転した矩形（<c>0x0041BFC0</c>）。角度が0以外の要素。この形になるのはレーザーだけ。</summary>
    Obb,
}

/// <summary>危険物リストの要素1件。値は座標リングに記録した8列と同じ。</summary>
/// <remarks>
/// <c>X</c> / <c>Y</c>は中心。回転した矩形では回す前の中心で、<c>PivotX</c> / <c>PivotY</c>のまわりに<c>Angle</c>（ラジアン）だけ回した位置が実際の位置になる。
/// <c>HalfX</c> / <c>HalfY</c>は幅と高さの半分。
/// <c>PivotX</c> / <c>PivotY</c>はレーザーだけが書く。ほかの形では前に使われたときの値が残っているので使わない。
/// </remarks>
public readonly record struct HazardElement(
    HazardKind Kind, double X, double Y, double HalfX, double HalfY,
    double Radius, double Angle, double PivotX, double PivotY);

/// <summary>ゲームが当たり判定に使う危険物リストを記録から読み、自機に当たる要素を求める。</summary>
/// <remarks>
/// 危険物リストは自機の近くにある弾・レーザー・敵などの当たり判定をゲームが毎フレーム集めたもの。<c>zPlayerBomb+0x1804</c>が件数で、要素は<c>+0x04</c>から<c>0x30</c>バイトごとに並ぶ。CPUの弾避けも同じリストを使う。座標リングv9の<c>p1_h0_x</c>などの列に128件まで記録している。
/// ゲームの判定（<c>0x0041D900</c>〜<c>0x0041D9DC</c>）はリストを順に調べ、最初に当たった要素で終わる（<c>0x0041D96B</c>など）。当たる要素が2つ以上あるときに被弾の原因になるのは自機に近い要素ではなくリストで先にある要素。
/// ゲームが当たったと記録した位置（<c>hit_x</c> / <c>hit_y</c>、<c>hit_laser_x</c> / <c>hit_laser_y</c>）が、<see cref="Overlaps"/>の先頭の要素と一致することは確認済み。
/// </remarks>
public static class HazardList
{
    // キャラID → 被弾の判定サイズ
    private static readonly double[] CharHitRadiusTable = BuildCharHitRadius();

    private static double[] BuildCharHitRadius()
    {
        var lines = Packed.Lines(AnalysisTables.CharHitRadiusPacked);
        var arr = new double[lines.Length];
        foreach (var line in lines)
        {
            int t = line.IndexOf('\t');
            if (t < 0) throw new InvalidDataException("キャラ別の被弾サイズの表の行に区切りが無い: " + line);
            int id = int.Parse(line[..t], CultureInfo.InvariantCulture);
            double v = double.Parse(line[(t + 1)..], CultureInfo.InvariantCulture);
            if ((uint)id >= (uint)arr.Length)
                throw new InvalidDataException($"キャラ別の被弾サイズの表にキャラID範囲外の行: {id}");
            arr[id] = v;
        }
        return arr;
    }

    /// <summary>被弾の判定サイズの表の件数。0なら表を読めていない。</summary>
    public static int CharHitRadiusCount => CharHitRadiusTable.Length;

    /// <summary>キャラの被弾の判定サイズ（キャラのファイル<c>plNN.sht</c>の<c>+0x04</c>）。範囲外のIDなら<c>null</c>。</summary>
    public static double? CharHitRadius(int charId) =>
        (uint)charId < (uint)CharHitRadiusTable.Length ? CharHitRadiusTable[charId] : null;

    /// <summary>被弾窓の<paramref name="index"/>番目のtickの危険物リスト。そのtickにゲームがリストを更新していなければ<c>null</c>。</summary>
    /// <remarks>
    /// 件数は主リングの<c>pN_hit_list_count</c>の下位9ビット。bit31は<c>Player::on_tick</c>が最後まで動いたtickだけ1になる。0なら凍結やポーズでリストが更新されていないので「0件」とは区別する。
    /// 要素の値は座標リングにfloatのビット列のまま入っている。
    /// 要素の座標を読めなければ<c>null</c>を返す。飛ばすと、後ろの要素の番号がゲームのリストの順番とずれるため。
    /// </remarks>
    public static IReadOnlyList<HazardElement>? RealElementsOf(Window w, int side, int index)
    {
        if (side is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(side), side, "サイドは1か2だけ");
        var rawCount = w.MainAt(side == 1 ? TickWords.Record.P1HitListCount : TickWords.Record.P2HitListCount, index);
        if (rawCount is null) return null;
        uint word = unchecked((uint)(long)Math.Round(rawCount.Value));
        if ((word & AnalysisTables.HitlistValid) == 0) return null;
        int count = (int)Math.Min(word & AnalysisTables.HitlistCountMask, (uint)AnalysisTables.CoordHitlistSlots);

        var outv = new List<HazardElement>(count);
        for (int i = 0; i < count; i++)
        {
            string basename = "p" + side.ToString(CultureInfo.InvariantCulture)
                               + "_h" + i.ToString(CultureInfo.InvariantCulture);
            double? Get(string suffix)
            {
                var bits = w.Raw(basename + suffix, index);
                return bits is null ? null : CoordRing.UnpackF32(bits.Value);
            }
            var x = Get("_x");
            var y = Get("_y");
            if (x is null || y is null) return null;
            double halfX = Get("_half_x") ?? 0.0;
            double halfY = Get("_half_y") ?? 0.0;
            double radius = Get("_radius") ?? 0.0;
            double angle = Get("_angle") ?? 0.0;
            double pivotX = Get("_pivot_x") ?? 0.0;
            double pivotY = Get("_pivot_y") ?? 0.0;
            var kind = radius != 0.0 ? HazardKind.Circle : angle != 0.0 ? HazardKind.Obb : HazardKind.Aabb;
            outv.Add(new HazardElement(kind, x.Value, y.Value, halfX, halfY, radius, angle, pivotX, pivotY));
        }
        return outv;
    }

    /// <summary>自機が要素に当たるか。CPUの弾避けの2段目（実際の当たり判定）と同じ式で調べる。</summary>
    /// <remarks>
    /// 軸に平行な矩形（<c>0x0041BDF0</c>）: 横と縦の距離がどちらも「半分の幅 + <paramref name="hitRadius"/> × 0.5」以下なら当たる。
    /// 円（<c>0x0041BE70</c>）: 中心の距離が「半径 + <paramref name="hitRadius"/>」より小さければ当たる。ちょうど同じ距離では当たらない。
    /// 回転した矩形（<c>0x0041BFC0</c>）: 自機を<c>Pivot</c>のまわりに−角度だけ回してから軸に平行な矩形と同じ式を使う。
    /// 判定サイズを矩形では半分にし（<c>0x0041EF42</c>）円ではそのまま足す（<c>0x0041BEA0</c>）のはゲームの式のとおり。同じ式にそろえてはいけない。
    /// </remarks>
    /// <param name="hitRadius">自機の判定サイズ（<see cref="CharHitRadius"/>）。</param>
    public static bool Hits(HazardElement e, double vx, double vy, double hitRadius)
    {
        switch (e.Kind)
        {
            case HazardKind.Circle:
            {
                double rr = e.Radius + hitRadius;
                double dx = e.X - vx, dy = e.Y - vy;
                return dx * dx + dy * dy < rr * rr;
            }
            case HazardKind.Obb:
            {
                double half = hitRadius * 0.5;
                double c = Math.Cos(-e.Angle), s = Math.Sin(-e.Angle);
                double dx = vx - e.PivotX, dy = vy - e.PivotY;
                double rx = e.PivotX + dx * c - dy * s;
                double ry = e.PivotY + dx * s + dy * c;
                return Math.Abs(e.X - rx) <= e.HalfX + half && Math.Abs(e.Y - ry) <= e.HalfY + half;
            }
            default:    // 軸に平行な矩形
            {
                double half = hitRadius * 0.5;
                return Math.Abs(e.X - vx) <= e.HalfX + half && Math.Abs(e.Y - vy) <= e.HalfY + half;
            }
        }
    }

    /// <summary>自機に当たる要素の番号をリストの順に返す。先頭がゲームで被弾の原因になる要素なので距離の順に並べ替えない。</summary>
    public static IReadOnlyList<int> Overlaps(
        IReadOnlyList<HazardElement> elements, double vx, double vy, double hitRadius)
    {
        var outv = new List<int>();
        for (int i = 0; i < elements.Count; i++)
            if (Hits(elements[i], vx, vy, hitRadius)) outv.Add(i);
        return outv;
    }

    /// <summary>自己検査の一覧（<c>SelfTest.cs</c>が実行する）。合成した値だけを使う。</summary>
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ($"母数: キャラ別の被弾サイズの表が16行（{CharHitRadiusCount}）", () =>
            CharHitRadiusCount == 16 ? null : $"{CharHitRadiusCount}行（16のはず）");

        yield return ("実測との一致: 霊夢(0)=2.0 ／ てゐ等(8-13)=2.2 ／ 他(1,14,15)=2.3", () =>
        {
            static string? Near(double? got, double want, string who) =>
                got is double g && Math.Abs(g - want) < 1e-4 ? null : $"{who}: {got}（{want}のはず）";
            var errs = new List<string?>
            {
                Near(CharHitRadius(0), 2.0, "id0霊夢"),
                Near(CharHitRadius(8), 2.2, "id8てゐ"),
                Near(CharHitRadius(13), 2.2, "id13映姫"),
                Near(CharHitRadius(1), 2.3, "id1"),
                Near(CharHitRadius(14), 2.3, "id14"),
                Near(CharHitRadius(15), 2.3, "id15"),
            }.Where(e => e is not null).ToList();
            return errs.Count == 0 ? null : string.Join(" / ", errs);
        });

        yield return ("範囲外のキャラIDはnull（推測しない）", () =>
            CharHitRadius(-1) is null && CharHitRadius(16) is null
                ? null : "範囲外なのに値が返った");

        yield return ("合成: 軸平行矩形は境界ちょうどで当たる（≤）", () =>
        {
            var e = new HazardElement(HazardKind.Aabb, 100, 100, 10, 10, 0, 0, 0, 0);
            // 判定サイズ4の半分を足すので端は100±12
            return Hits(e, 112.0, 100.0, 4.0) ? null : "境界ちょうどで当たらない（≤ のはず）";
        });
        yield return ("否定: 境界の外は当たらない", () =>
        {
            var e = new HazardElement(HazardKind.Aabb, 100, 100, 10, 10, 0, 0, 0, 0);
            return !Hits(e, 112.01, 100.0, 4.0) ? null : "境界の外なのに当たった";
        });

        yield return ("合成: 円は境界ちょうどでは当たらない（厳密な不等号）", () =>
        {
            var e = new HazardElement(HazardKind.Circle, 0, 0, 0, 0, 10, 0, 0, 0);
            // 半径10 + 判定サイズ2 = 12
            return !Hits(e, 12.0, 0.0, 2.0) ? null : "円の境界ちょうどで当たった（< のはず）";
        });
        yield return ("否定: 円は境界のわずか内側なら当たる", () =>
            Hits(new HazardElement(HazardKind.Circle, 0, 0, 0, 0, 10, 0, 0, 0), 11.99, 0.0, 2.0)
                ? null : "境界のわずか内側なのに当たらない");

        yield return ("合成: 回転矩形はpivotを中心に −角度だけ自機を回してから判定する", () =>
        {
            // 原点のまわりに90°回す矩形。回す前の中心は(0,10)で半分の幅は(2,5)
            // 自機(-10,0)を−90°回すと矩形の中心(0,10)に重なる
            var e = new HazardElement(HazardKind.Obb, 0, 10, 2, 5, 0, Math.PI / 2, 0, 0);
            return Hits(e, -10.0, 0.0, 0.0) ? null : "回転を掛けずに判定している（当たるはず）";
        });
        yield return ("否定: 回転を掛けなければ上の点は当たらない（回転を忘れた誤った実装の形）", () =>
        {
            var e = new HazardElement(HazardKind.Obb, 0, 10, 2, 5, 0, Math.PI / 2, 0, 0);
            // 誤った実装: 自機を回さずに比べる
            bool Legacy(double vx, double vy) => Math.Abs(e.X - vx) <= e.HalfX && Math.Abs(e.Y - vy) <= e.HalfY;
            return !Legacy(-10.0, 0.0) ? null : "誤った実装の式でも当たってしまい、否定テストとして効いていない";
        });

        yield return ("合成: 重なりが複数あるとき、最初に一致した添字を返す（距離順ではない）", () =>
        {
            // 添字0（遠い）と添字1（近い）の両方が当たる位置。距離順なら1が先に来るがOverlapsの先頭はリストの順（添字0）
            var near = new HazardElement(HazardKind.Aabb, 0, 0, 50, 50, 0, 0, 0, 0);
            var far = new HazardElement(HazardKind.Aabb, 0, 0, 50, 50, 0, 0, 0, 0);
            var elems = new[] { far, near };
            var got = Overlaps(elems, 1.0, 1.0, 0.0);
            return got.Count == 2 && got[0] == 0 ? null : $"重なりが{string.Join(",", got)}（0,1のはずです。距離順に並べ替えている疑いがあります）";
        });
        yield return ("否定: 距離順に並べ替えると先頭が変わってしまう", () =>
        {
            var elems = new[]
            {
                new HazardElement(HazardKind.Circle, 100, 0, 0, 0, 150, 0, 0, 0),  // 遠いが、半径が大きいので当たる
                new HazardElement(HazardKind.Circle, 1, 0, 0, 0, 5, 0, 0, 0),      // 近い
            };
            // 誤った実装: 近い順に並べて番号1を返す
            int legacyIdx = Enumerable.Range(0, elems.Length)
                .Where(i => Hits(elems[i], 0, 0, 0.0))
                .OrderBy(i => Math.Abs(elems[i].X))
                .First();
            if (legacyIdx == 1)
            {
                var got = Overlaps(elems, 0, 0, 0.0);
                return got.Count == 2 && got[0] == 0 ? null : "距離順（誤った実装）と同じ答えになった（リスト順で見ていない）";
            }
            return "合成が狂っている（誤った実装の並べ替えが働いていない）";
        });

        yield return ("合成: 重なりが1つも無ければnull / 空", () =>
        {
            var elems = new[] { new HazardElement(HazardKind.Aabb, 1000, 1000, 1, 1, 0, 0, 0, 0) };
            return Overlaps(elems, 0, 0, 0.0).Count == 0 ? null : "重ならないのにOverlapsが空でない";
        });

        yield return ("合成: 有効印（bit31）が立っていなければnull（件数が0でなくても読まない）", () =>
        {
            var w = SynthHazardWindow(2, side: 1, index: 1,
                countWord: 5u /* VALIDを立てない */, elems: new Dictionary<int, HazardElement>());
            return RealElementsOf(w, 1, 1) is null ? null : "有効印が無いのに要素が返った";
        });
        yield return ("否定: 有効印を見ずにマスクだけで読むと、上の被弾窓でも要素が返ってしまう", () =>
        {
            // 誤った実装: bit31を見ずに件数だけで読めると判定する
            uint word = 5u;
            bool legacyReadable = (word & AnalysisTables.HitlistCountMask) > 0;
            return legacyReadable ? null : "合成が狂っている（マスクだけでは読めない値にした）";
        });

        yield return ("合成: 件数・形の振り分け（円/矩形/回転矩形）が本物の列から正しく読める", () =>
        {
            var elems = new Dictionary<int, HazardElement>
            {
                [0] = new HazardElement(HazardKind.Aabb, 10, 20, 3, 4, 0, 0, 0, 0),
                [1] = new HazardElement(HazardKind.Circle, -5, 6, 0, 0, 7, 0, 0, 0),
                [2] = new HazardElement(HazardKind.Obb, 1, 2, 3, 4, 0, 0.5, 9, 9),
            };
            var w = SynthHazardWindow(1, side: 2, index: 0,
                countWord: AnalysisTables.HitlistValid | 3u, elems: elems);
            var got = RealElementsOf(w, 2, 0);
            if (got is null) return "有効印を立てたのにnull";
            if (got.Count != 3) return $"要素数{got.Count}（3のはず）";
            if (got[0].Kind != HazardKind.Aabb) return $"添字0の形{got[0].Kind}（Aabbのはず）";
            if (got[1].Kind != HazardKind.Circle) return $"添字1の形{got[1].Kind}（Circleのはず）";
            if (got[2].Kind != HazardKind.Obb) return $"添字2の形{got[2].Kind}（Obbのはず）";
            if (Math.Abs(got[1].Radius - 7.0) > 1e-4) return "円の半径が化けた";
            if (Math.Abs(got[2].PivotX - 9.0) > 1e-4 || Math.Abs(got[2].PivotY - 9.0) > 1e-4)
                return "回転矩形のpivotが化けた";
            return null;
        });

        yield return ("合成: 途中の要素の座標を読めなければnull（飛ばして番号をずらさない）", () =>
        {
            var elems = new Dictionary<int, HazardElement>
            {
                [1] = new HazardElement(HazardKind.Aabb, 1, 1, 1, 1, 0, 0, 0, 0),
            };
            var w = SynthHazardWindow(1, side: 1, index: 0,
                countWord: AnalysisTables.HitlistValid | 2u, elems: elems);
            return RealElementsOf(w, 1, 0) is null ? null : "読めない要素を飛ばして返した";
        });

        yield return ("合成: 件数は下位9ビットだけを見る（HitlistCountMask）", () =>
        {
            var elems = new Dictionary<int, HazardElement>
            {
                [0] = new HazardElement(HazardKind.Aabb, 1, 1, 1, 1, 0, 0, 0, 0),
            };
            // 件数の9ビットより上にほかの値が入っていても無視する
            var w = SynthHazardWindow(1, side: 1, index: 0,
                countWord: AnalysisTables.HitlistValid | 0x00FE0000u | 1u, elems: elems);
            var got = RealElementsOf(w, 1, 0);
            return got is { Count: 1 } ? null : $"要素数{got?.Count}（1のはずです。マスクを見ていない疑いがあります）";
        });
    }

    /// <summary>危険物リストの列を持つ合成の被弾窓を作る。値が入るのは<paramref name="index"/>のtickだけ。</summary>
    private static Window SynthHazardWindow(
        int tickCount, int side, int index, uint countWord,
        IReadOnlyDictionary<int, HazardElement> elems)
    {
        var meta = new WindowMeta
        {
            SessionId = 1, WindowNo = 1, FirstSeq = 1000, FirstFrame = null,
            TickCount = tickCount, SlotCount = 0, Quant = "synth",
            Hits = [], LostTicks = 0,
        };
        var main = new Dictionary<string, TickValue[]>(StringComparer.Ordinal);
        var col = new TickValue[tickCount];
        for (int i = 0; i < tickCount; i++) col[i] = TickValue.Missing;
        col[index] = TickValue.Int(countWord);
        main["p" + side + "_hit_list_count"] = col;

        var raw = new Dictionary<string, uint[]>(StringComparer.Ordinal);
        void Put(int i, string suffix, double v)
        {
            var arr = new uint[tickCount];
            arr[index] = BitConverter.SingleToUInt32Bits((float)v);
            raw["p" + side + "_h" + i + suffix] = arr;
        }
        foreach (var (i, e) in elems)
        {
            Put(i, "_x", e.X); Put(i, "_y", e.Y);
            Put(i, "_half_x", e.HalfX); Put(i, "_half_y", e.HalfY);
            Put(i, "_radius", e.Radius); Put(i, "_angle", e.Angle);
            Put(i, "_pivot_x", e.PivotX); Put(i, "_pivot_y", e.PivotY);
        }
        return new Window(meta, new WindowColumns(raw), new MainColumns(main), MainColumns.Empty);
    }
}
