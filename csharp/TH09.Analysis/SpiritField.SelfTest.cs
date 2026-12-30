using System.Globalization;
using System.Runtime.CompilerServices;

namespace TH09.Analysis;

public static partial class SpiritField
{
    /// <summary>自己検査の中身（<c>SelfTest.cs</c>が呼ぶ）。</summary>
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ("吸霊の表が空でない（母数）", () =>
            ByChar.Count > 0 && DrawKeysByShape.Count > 0 && AimVxTable.Count > 0
                ? null
                : $"キャラ{ByChar.Count} / 形{DrawKeysByShape.Count} / aim_vx {AimVxTable.Count}");

        yield return ("全キャラで形・育ち・補助値がそろっている", () =>
        {
            foreach (var c in ByChar.Keys.OrderBy(k => k))
            {
                var sh = Of(c);
                if (sh is null) return $"charid {c}が引けない";
                if (sh.Steps < 0) return $"charid {c}の育ちが空";
                foreach (var k in new[] { "r0", "cap", "dr" })
                    try { _ = sh.Param(k); }
                    catch (KeyNotFoundException) { return $"charid {c}に{k}が無い"; }
            }
            return null;
        });

        yield return ("描くのに要る鍵が、その形のキャラ全員にある", () =>
        {
            int checkedKeys = 0;
            foreach (var sh in ByChar.Values.OrderBy(s => s.Char))
                foreach (var k in sh.DrawKeys)
                {
                    try { _ = sh.Param(k); checkedKeys++; }
                    catch (KeyNotFoundException) { return $"charid {sh.Char}（{sh.Name}）に{k}が無い"; }
                }
            return checkedKeys > 0 ? null : "引いた鍵が0個（この検査は何も見ていない）";
        });

        yield return ("どの形も『大きさが何を指すか』が決まっている", () =>
        {
            foreach (var shape in DrawKeysByShape.Keys.OrderBy(s => s, StringComparer.Ordinal))
                try { _ = MeaningOf(shape); }
                catch (InvalidDataException) { return $"意味の決まっていない形: {shape}"; }
            // 意味が1種類しかなければ型で分けても間違いを防げない
            var kinds = DrawKeysByShape.Keys.Select(MeaningOf).Distinct().Count();
            if (kinds <= 1) return $"意味が{kinds}通りしか無い";
            // 半径を補助値として持つ形では大きさのほうは半径ではない
            foreach (var (shape, keys) in DrawKeysByShape)
                if (keys.Contains("radius", StringComparer.Ordinal)
                    && MeaningOf(shape) == SpiritSizeMeaning.Radius)
                    return $"{shape}は半径を別に持っているのに、育つ語まで半径と読んでいる";
            return null;
        });

        yield return ("表に無いキャラはnull（0に倒さない）", () =>
        {
            int alien = Enumerable.Range(0, 4096).First(k => !ByChar.ContainsKey(k));
            if (Of(alien) is not null) return $"charid {alien}に形を返した";
            if (Size(alien, 1) is not null) return $"charid {alien}に大きさを返した";
            if (Label(alien, 0.0) is not null) return $"charid {alien}に名前を返した";
            if (Center(alien, 0, 0, null) is not null) return $"charid {alien}に中心を返した";
            if (Of(null) is not null || Size(null, 1) is not null || Label(null, 0.0) is not null)
                return "charidがnullのときに答えを返した";
            return null;
        });

        yield return ("frame < 1はnull。0は答えとして正しい（縮む形がある）", () =>
        {
            var c = ByChar.Keys.OrderBy(k => k).First();
            if (Size(c, 0) is not null || Size(c, -5) is not null || Size(c, null) is not null)
                return "frame < 1に答えを返した";
            // 0まで縮むキャラがいるので0を「ない」の意味に使えない
            var shrink = ByChar.Values.Where(s => Math.Abs(Value(s.Final)) < 1e-12).ToList();
            if (shrink.Count == 0) return "0まで縮むキャラが1人も居ない（この検査は何も見ていない）";
            foreach (var sh in shrink)
                if (Size(sh.Char, sh.Steps + sh.Delay) is null) return $"charid {sh.Char}の0がnullになった";
            return null;
        });

        yield return ("大きさは意味を取り違えると落ちる（0を返さない）", () =>
        {
            foreach (var sh in ByChar.Values.OrderBy(s => s.Char))
            {
                var size = Size(sh.Char, 1 + sh.Delay);
                if (size is null) return $"charid {sh.Char}の大きさが引けない";
                foreach (SpiritSizeMeaning m in Enum.GetValues<SpiritSizeMeaning>())
                {
                    if (m == size.Meaning) continue;
                    try { _ = Read(size, m); return $"charid {sh.Char}が{m}として読めてしまった"; }
                    catch (InvalidOperationException) { }
                }
            }
            return null;
        });

        yield return ("位相: 立った最初のレコードで1回ぶん育っている", () =>
        {
            foreach (var sh in ByChar.Values.OrderBy(s => s.Char))
            {
                if (sh.Steps < 1) continue;
                var first = Size(sh.Char, 1 + sh.Delay);
                if (first is null) return $"charid {sh.Char}の1枚目が引けない";
                if (!Near(Value(first), Value(sh.AtStep(1))))
                    return $"charid {sh.Char}の1枚目が0段目のまま（位相が1つ遅い）";
                // 待機のあるキャラは待機中に変わらない
                if (sh.Delay > 0 && !Near(Value(Size(sh.Char, sh.Delay)!), Value(sh.AtStep(0))))
                    return $"charid {sh.Char}が待機中に育っている";
            }
            return null;
        });

        yield return ("育ちは表の並びそのまま（全段）。伸び切った後は同じ値が続く", () =>
        {
            int compared = 0;
            foreach (var sh in ByChar.Values.OrderBy(s => s.Char))
            {
                for (int k = 0; k <= sh.Steps; k++)
                {
                    var got = Size(sh.Char, k + sh.Delay < 1 ? 1 : k + sh.Delay);
                    if (got is null) return $"charid {sh.Char}の{k}段目が引けない";
                    if (k >= 1 && !Near(Value(got), Value(sh.AtStep(k))))
                        return $"charid {sh.Char}の{k}段目が表と違う: {Value(got)} ≠ {Value(sh.AtStep(k))}";
                    compared++;
                }
                // 変わり終わった後も同じ大きさが続く
                foreach (int extra in new[] { 1, 60, 6000 })
                {
                    var late = Size(sh.Char, sh.Steps + sh.Delay + extra);
                    if (late is null) return $"charid {sh.Char}が{extra} F後に消えた（寿命を作っている）";
                    if (!Near(Value(late), Value(sh.Final)))
                        return $"charid {sh.Char}が伸び切った後も動いた";
                }
            }
            return compared > 0 ? null : "1段も比べていない";
        });

        yield return ("否定: 誤った実装（押した瞬間を0とする位相）なら伸び切りが1 F遅れる", () =>
        {
            int differ = 0, sized = 0;
            foreach (var sh in ByChar.Values.OrderBy(s => s.Char))
            {
                if (sh.Steps < 1) continue;
                sized++;
                int last = sh.Steps + sh.Delay;                    // 正しい数え方で変わり終わるフレーム
                // 誤った実装の再現: フレームを0から数えるので1つ前の大きさになる
                int k = Math.Clamp(last - sh.Delay - 1, 0, sh.Steps);
                if (!Near(Value(sh.AtStep(k)), Value(Size(sh.Char, last)!))) differ++;
            }
            if (sized == 0) return "育つキャラが1人も居ない（この検査は何も見ていない）";
            return differ == sized ? null
                : $"誤った実装と同じ答えになるキャラが{sized - differ}人（位相の違いが見えていない）";
        });

        yield return ("否定: 閉じた式（r0 + dr*nを上限で止める）は表と食い違う", () =>
        {
            var differ = new List<int>();
            foreach (var sh in ByChar.Values.OrderBy(s => s.Char))
            {
                double r0 = sh.Param("r0"), dr = sh.Param("dr"), cap = sh.Param("cap");
                for (int n = 1; n <= sh.Steps; n++)
                {
                    // 誤った実装の再現: 上限で止めるので最後の1回で上限を超えた分がなくなる。表ではなくSize()と比べる。表と比べるとSize()がこの式に書き換わっても気づけない
                    double legacy = dr > 0 ? Math.Min(cap, r0 + dr * n) : Math.Max(cap, r0 + dr * n);
                    if (!Near(legacy, Value(Size(sh.Char, n + sh.Delay)!))) { differ.Add(sh.Char); break; }
                }
            }
            if (differ.Count == 0)
                return "閉じた式が全キャラで一致した（否定になっていない ——表かコピーがおかしい）";
            // 食い違うのは最後の1回で上限を超えるキャラ
            var over = ByChar.Values.Where(s => !Near(Value(s.Final), s.Param("cap")))
                                    .Select(s => s.Char).OrderBy(k => k).ToList();
            if (over.Count == 0) return "伸び切りが上限と一致しないキャラが居ない（表がおかしい）";
            return over.All(differ.Contains) ? null
                : $"上限をまたぐ{Show(over)}のうち、閉じた式で食い違わないものがある（{Show(differ)}）";
        });

        yield return ("否定: float64で積むと、伸び切るまでのFがずれる", () =>
        {
            var differ = new List<int>();
            foreach (var sh in ByChar.Values.OrderBy(s => s.Char))
            {
                double r0 = sh.Param("r0"), dr = sh.Param("dr"), cap = sh.Param("cap");
                // 誤った実装の再現: ゲームは毎フレームfloat32にするがdoubleのまま足す
                double v = r0;
                int n = 0;
                while (n < 4096 && ((dr > 0 && v < cap) || (dr < 0 && v > cap))) { v += dr; n++; }
                if (n != sh.Steps) differ.Add(sh.Char);
            }
            return differ.Count > 0 ? null
                : "float64で積んでも段数が全キャラで一致した（否定になっていない）";
        });

        yield return ("中心は自機座標そのもの（上へずれる形だけが例外）", () =>
        {
            var moved = new List<int>();
            foreach (var sh in ByChar.Values.OrderBy(s => s.Char))
            {
                var size = Size(sh.Char, 1 + sh.Delay);
                var got = Center(sh.Char, 10.0, 100.0, size);
                if (got is null) return $"charid {sh.Char}の中心が引けない";
                if (!Near(got.Value.X, 10.0)) return $"charid {sh.Char}のxがずれた";
                if (!Near(got.Value.Y, 100.0)) moved.Add(sh.Char);
            }
            if (moved.Count == 0) return "中心がずれるキャラが1人も居ない（この検査は何も見ていない）";
            foreach (var c in moved)
                if (!string.Equals(Of(c)!.Name, AnalysisTables.SpiritShapeCircleUp, StringComparison.Ordinal))
                    return $"charid {c}（{Of(c)!.Name}）の中心がずれた";
            // yは下向きが正なので上にずれると小さくなる
            foreach (var c in moved)
                if (Center(c, 10.0, 100.0, Size(c, 1 + Of(c)!.Delay))!.Value.Y >= 100.0)
                    return $"charid {c}が下へずれている（yの向きを取り違えている）";
            return null;
        });

        yield return ("座標が読めなければ中心もnull。別の形の大きさは受け取らない", () =>
        {
            var up = ByChar.Values.First(s =>
                string.Equals(s.Name, AnalysisTables.SpiritShapeCircleUp, StringComparison.Ordinal));
            if (Center(up.Char, null, 100.0, Size(up.Char, 1)) is not null) return "xがnullでも答えた";
            if (Center(up.Char, 10.0, null, Size(up.Char, 1)) is not null) return "yがnullでも答えた";
            if (Center(up.Char, 10.0, 100.0, null) is not null) return "大きさが無いのに中心を答えた";
            var other = ByChar.Values.First(s => !string.Equals(s.Name, up.Name, StringComparison.Ordinal));
            try
            {
                Center(up.Char, 10.0, 100.0, Size(other.Char, 1 + other.Delay));
                return "別の形の大きさを黙って受け取った";
            }
            catch (ArgumentException) { return null; }
        });

        yield return ("向きを持たない形は、出現時も1フレーム後もnull", () =>
        {
            var plain = ByChar.Values.Where(s => s.Aim is null).OrderBy(s => s.Char).ToList();
            if (plain.Count == 0) return "向きを持たない形が1つも無い（この検査は何も見ていない）";
            foreach (var sh in plain)
            {
                if (AngleInit(sh.Char, 0.0) is not null) return $"charid {sh.Char}が出現時の角を返した";
                if (AngleStep(sh.Char, 0.0, 0.0, 1) is not null) return $"charid {sh.Char}が角を進めた";
                if (Label(sh.Char, null) != AnalysisTables.SpiritFieldJa)
                    return $"charid {sh.Char}に『向き不明』の接尾が付いた";
            }
            return null;
        });

        yield return ("fixedは前の値を見ない（毎フレーム書き直す）", () =>
        {
            var fixedOnes = Aimed(AnalysisTables.SpiritAimFixed);
            if (fixedOnes.Count == 0) return "fixedのキャラが居ない（この検査は何も見ていない）";
            foreach (var sh in fixedOnes)
            {
                if (sh.AngleInitial is null) return $"charid {sh.Char}に出現時の角が無い";
                var got = AngleStep(sh.Char, 999.0, null, null);
                if (got is null || !Near(got.Value, sh.AngleInitial.Value))
                    return $"charid {sh.Char}が前の値に引きずられた: {Show(got)}";
            }
            return null;
        });

        yield return ("move_back: 移動方向が分からなければnull（初期値で埋めない）", () =>
        {
            var back = Aimed(AnalysisTables.SpiritAimMoveBack);
            if (back.Count == 0) return "move_backのキャラが居ない（この検査は何も見ていない）";
            int fromMove = 0;
            foreach (var sh in back)
            {
                if (AngleStep(sh.Char, 0.0, null, null) is not null)
                    return $"charid {sh.Char}が移動方向なしで角を進めた";
                if (sh.AngleInitial is null)
                {
                    fromMove++;
                    if (AngleInit(sh.Char, null) is not null)
                        return $"charid {sh.Char}が移動方向なしで出現時の角を答えた";
                    var got = AngleInit(sh.Char, 0.0);          // 移動方向の逆なのでpi
                    if (got is null || !Near(got.Value, Math.PI))
                        return $"charid {sh.Char}の出現時の角が逆向きでない: {Show(got)}";
                }
                else if (AngleInit(sh.Char, null) is null)
                    return $"charid {sh.Char}は出現時の角が表にあるのにnullを返した";
            }
            return fromMove > 0 ? null : "移動方向から出現時の角を作るキャラが居ない（この検査は薄い）";
        });

        yield return ("move_backは目標へ寄っていき、行き過ぎない", () =>
        {
            foreach (var sh in Aimed(AnalysisTables.SpiritAimMoveBack))
            {
                double move = 0.0, target = Math.PI;             // 目標は移動方向 + pi
                double? a = AngleInit(sh.Char, Math.PI);         // 目標からいちばん遠い向きで始める
                if (a is null) a = sh.AngleInitial;
                if (a is null) return $"charid {sh.Char}の初期の角が出ない";
                double prev = Math.Abs(NormAngle(target - a.Value));
                // 1フレームで近づく割合がlerpと一致するか
                var one = AngleStep(sh.Char, a, move, null);
                if (one is null) return $"charid {sh.Char}が1フレームも進まない";
                if (!Near(Math.Abs(NormAngle(target - one.Value)), prev * (1.0 - sh.Param("lerp"))))
                    return $"charid {sh.Char}の寄せ率が表と違う";
                for (int k = 0; k < 200; k++)
                {
                    a = AngleStep(sh.Char, a, move, null);
                    if (a is null) return $"charid {sh.Char}が途中でnullになった";
                    double now = Math.Abs(NormAngle(target - a.Value));
                    if (now > prev + 1e-9) return $"charid {sh.Char}が目標から遠ざかった";
                    prev = now;
                }
                if (prev > 1e-3) return $"charid {sh.Char}が200 Fでも目標に寄り切らない（残り{prev}）";
            }
            return null;
        });

        yield return ("spinは毎フレーム同じだけ回り、畳まれる", () =>
        {
            var spin = Aimed(AnalysisTables.SpiritAimSpin);
            if (spin.Count == 0) return "spinのキャラが居ない（この検査は何も見ていない）";
            foreach (var sh in spin)
            {
                double? a = sh.AngleInitial;
                if (a is null) return $"charid {sh.Char}に出現時の角が無い";
                double step = sh.Param("spin");
                for (int k = 0; k < 1000; k++)
                {
                    var next = AngleStep(sh.Char, a, null, null);
                    if (next is null) return $"charid {sh.Char}がnullになった";
                    if (next.Value <= -Math.PI - 1e-9 || next.Value > Math.PI + 1e-9)
                        return $"charid {sh.Char}の角が畳まれていない: {next.Value}";
                    if (!Near(NormAngle(next.Value - a!.Value), NormAngle(step)))
                        return $"charid {sh.Char}の回り方が変わった";
                    a = next;
                }
                return null;
            }
            return null;
        });

        yield return ("否定: vxは畳まない（誤った実装のように畳むと星の向きが変わる）", () =>
        {
            var vx = Aimed(AnalysisTables.SpiritAimVx);
            if (vx.Count == 0) return "vxのキャラが居ない（この検査は何も見ていない）";
            foreach (var sh in vx)
            {
                if (AngleStep(sh.Char, 0.0, 0.0, null) is not null)
                    return $"charid {sh.Char}がx速度の符号なしで角を進めた";
                var got = AngleStep(sh.Char, 10.0, null, 0);     // (-pi, pi]の外から始める
                if (got is null) return $"charid {sh.Char}が答えない";
                if (got.Value <= Math.PI)
                    return $"charid {sh.Char}が畳まれている（{got.Value}）";
                // 誤った実装の再現: 角を-piからpiの範囲に収める。本番と同じ答えなら検査になっていない
                if (Near(NormAngle(got.Value), got.Value)) return "誤った実装と本番の実装が同じ答えになった";
                foreach (int sign in new[] { -1, 0, 1 })
                    if (AngleStep(sh.Char, 0.0, null, sign) is null)
                        return $"charid {sh.Char}が符号{sign}に答えない";
            }
            return null;
        });

        yield return ("向きを使う形だけ『向き不明』の接尾が付く", () =>
        {
            if (string.IsNullOrEmpty(AnalysisTables.SpiritFieldJa)
                || string.IsNullOrEmpty(AnalysisTables.SpiritAngleUnknownSuffix))
                return "名前か接尾が空（凡例に出せない）";
            int aimed = 0;
            foreach (var sh in ByChar.Values.OrderBy(s => s.Char))
            {
                bool suffixed = Label(sh.Char, null) != AnalysisTables.SpiritFieldJa;
                if (suffixed != (sh.Aim is not null))
                    return $"charid {sh.Char}（aim={sh.Aim ?? "なし"}）の接尾が合わない";
                if (Label(sh.Char, 0.0) != AnalysisTables.SpiritFieldJa)
                    return $"charid {sh.Char}は向きが分かっているのに接尾が付いた";
                if (sh.Aim is not null) aimed++;
            }
            return aimed > 0 ? null : "向きを使うキャラが居ない（この検査は何も見ていない）";
        });

        yield return ("掃きは表の本数ぶん・[lo, hi) の半開", () =>
        {
            var opts = SweepOptions();
            if (opts.Length != AnalysisTables.SpiritSweepSteps)
                return $"{opts.Length}本（表は{AnalysisTables.SpiritSweepSteps}本）";
            if (opts.Length == 0) return "0本（合併が描けない）";
            if (!Near(opts[0], AnalysisTables.MoveAngleHitLo)) return "始点が範囲の下端でない";
            if (opts[^1] >= AnalysisTables.MoveAngleHitHi) return "上端を含んでいる（半開でない）";
            for (int k = 1; k < opts.Length; k++)
                if (opts[k] <= opts[k - 1]) return "並びが単調でない";
            return null;
        });

        yield return ("入力語と移動方向の表が空でない（母数）", () =>
        {
            if (DirAngle.Count == 0 || DirVxSign.Count == 0 || AngleOptions.Length == 0
                || SkipStates.Count == 0)
                return $"方向{DirAngle.Count} / 符号{DirVxSign.Count} /"
                       + $" 候補{AngleOptions.Length} / 飛ばす状態{SkipStates.Count}";
            // 方向コード0では角は書き換わらないがx速度は0と決まるので符号の表のほうが1件多い
            if (DirAngle.ContainsKey(0)) return "角の表にコード0が在る（押していないと右が同じになる）";
            if (!DirVxSign.ContainsKey(0)) return "符号の表にコード0が無い（vxが0と言えない）";
            if (DirVxSign.Count != DirAngle.Count + 1)
                return $"符号{DirVxSign.Count}と 角{DirAngle.Count}の差が1でない"
                       + "（コード0のぶん以外に食い違いがある）";
            // 方向キーの候補は方向コードと同じ数だけある。被弾の候補はこれとは別に持つ
            if (AngleOptions.Length != DirAngle.Count)
                return $"候補{AngleOptions.Length}が方向の本数と違う";
            if (EdgeOptions.Length != AngleOptions.Length + SweepShared.Length)
                return "被弾窓の外の候補が「両方の和」になっていない";
            return null;
        });

        yield return ("方向コードと角・符号が、押したビットの幾何と合う", () =>
        {
            // 押した方向キーからベクトルを作り、atan2で求めた角が表の角と一致するかを見る。yは下向きが正
            var bits = new (uint Bit, int Dx, int Dy)[]
            {
                (AnalysisTables.InputReplayUp, 0, -1),
                (AnalysisTables.InputReplayDown, 0, 1),
                (AnalysisTables.InputReplayLeft, -1, 0),
                (AnalysisTables.InputReplayRight, 1, 0),
            };
            int seen = 0;
            var codes = new HashSet<int>();
            for (int mask = 1; mask < 16; mask++)
            {
                uint word = 0; int dx = 0, dy = 0, pressed = 0;
                for (int b = 0; b < bits.Length; b++)
                    if ((mask & (1 << b)) != 0)
                    { word |= bits[b].Bit; dx += bits[b].Dx; dy += bits[b].Dy; pressed++; }
                if (dx == 0 && dy == 0) continue;               // 上下や左右の同時押しは方向が決まらない
                if (pressed > 2) continue;                      // 3つ以上は8方向のどれでもない
                var code = MoveDirCode(word);
                if (code is null || code == 0) return $"ビット{word:X}でコードが出ない";
                codes.Add(code.Value);
                var a = MoveDirAngleOf(code);
                if (a is null) return $"コード{code}の角が表に無い";
                if (!Near(NormAngle(a.Value - Math.Atan2(dy, dx)), 0.0))
                    return $"コード{code}の角が幾何と合わない（{a.Value} vs {Math.Atan2(dy, dx)}）";
                var sign = MoveVxSign(code);
                if (sign is null || sign.Value != Math.Sign(dx))
                    return $"コード{code}のx速度の符号が{Show(sign is null ? null : (double)sign.Value)}";
                seen++;
            }
            if (codes.Count != DirAngle.Count)
                return $"作れた方向が{codes.Count}通り（表は{DirAngle.Count}通り）";
            if (MoveVxSign(0) != 0) return "何も押していないのにvxが0でない";
            if (MoveDirCode(0.0) != 0) return "何も押していないのにコードが0でない";
            if (MoveDirCode(null) is not null) return "読めない語にコードを返した";
            return seen > 0 ? null : "1通りも見ていない";
        });

        yield return ("否定: コード0に「右」を割り当てる誤った実装なら、押していないフレームで向きが化ける", () =>
        {
            // 誤った実装の再現: 表にない方向コードの角を0.0（右）にする
            static double LegacyAngle(int code) =>
                DirAngle.TryGetValue(code, out var a) ? a : 0.0;

            int rightCode = MoveDirCode((double)AnalysisTables.InputReplayRight)!.Value;
            int leftCode = MoveDirCode((double)AnalysisTables.InputReplayLeft)!.Value;
            if (!Near(LegacyAngle(0), DirAngle[rightCode]))
                return "誤った実装の再現が「右」になっていない（否定テストの意味が無い）";

            // 左を1tick押して離す。離したtickでは移動方向の角（0x1CD8）が書き換わらないので左のまま
            var ir = new double?[] { AnalysisTables.InputReplayLeft, 0.0, 0.0 };
            var st = new double?[] { 0.0, 0.0, 0.0 };
            var (angles, opts) = RestoreMoveAngles(ir, st, roundHead: false);
            for (int k = 0; k < angles.Length; k++)
            {
                if (angles[k] is null) return $"{k}で角が出ない";
                if (opts[k].Length != 0) return $"{k}で候補が残っている（分かっているのに）";
                if (!Near(angles[k]!.Value, DirAngle[leftCode]))
                    return $"{k}が左のままでない（{angles[k]}）";
            }
            // 誤った実装では離した2tickが右になる
            double legacy = DirAngle[leftCode]; int flipped = 0;
            foreach (var v in ir)
            {
                legacy = LegacyAngle(MoveDirCode(v)!.Value);
                if (Near(legacy, DirAngle[rightCode])) flipped++;
            }
            return flipped > 0 ? null : "誤った実装でも化けなかった（否定になっていない）";
        });

        yield return ("復元の3つの規則（押した／押していない／向きが書かれない状態）", () =>
        {
            int upCode = MoveDirCode((double)AnalysisTables.InputReplayUp)!.Value;
            int skip = SkipStates.First(s => s != StateDown);
            // ラウンドの始まりなら初期値になる。そうでなければ分からないので方向キーの候補を入れる
            var head = RestoreMoveAngles([0.0], [0.0], roundHead: true);
            if (head.Angles[0] is null || !Near(head.Angles[0]!.Value, AnalysisTables.MoveAngleInit))
                return "ラウンドの頭で初期値から始まっていない";
            if (head.Options[0].Length != 0) return "頭なのに候補が残っている";
            var cold = RestoreMoveAngles([0.0], [0.0], roundHead: false);
            if (cold.Angles[0] is not null) return "頭でないのに角を名乗った（-pi/2で埋めている）";
            if (cold.Options[0].Length != AngleOptions.Length)
                return $"未見の候補が{cold.Options[0].Length}本（表は{AngleOptions.Length}本）";
            // 移動方向が更新されない状態では押しても変わらない
            var got = RestoreMoveAngles(
                [AnalysisTables.InputReplayUp, AnalysisTables.InputReplayUp],
                [skip, 0.0], roundHead: false);
            if (got.Angles[0] is not null) return "飛ばす状態で角が書かれた";
            if (got.Angles[1] is null || !Near(got.Angles[1]!.Value, DirAngle[upCode]))
                return "状態が戻った次のフレームで書かれていない";
            // 被弾したtickは乱数になり、候補も被弾の候補に変わる
            var hit = RestoreMoveAngles(
                [AnalysisTables.InputReplayUp, AnalysisTables.InputReplayUp],
                [0.0, StateDown], roundHead: false);
            if (hit.Angles[1] is not null) return "被弾フレームで角を名乗った（復元できないのに）";
            if (hit.Options[1].Length != SweepShared.Length) return "被弾の候補が掃きになっていない";
            return null;
        });

        yield return ("低速を押している間だけ出て、枚数は押し始めから数え直す", () =>
        {
            var sh = ByChar.Values.OrderBy(s => s.Char).First();
            // 押す3F → 離す1F → 押す2F
            double?[] ir = [Slow(), Slow(), Slow(), 0.0, Slow(), Slow()];
            var track = Synth(sh.Char, ir);
            int?[] want = [1, 2, 3, null, 1, 2];
            for (int k = 0; k < ir.Length; k++)
            {
                if (want[k] is null) { if (track[k] is not null) return $"{k}で消えていない"; continue; }
                if (track[k] is null) return $"{k}で出ていない";
                if (track[k]!.Frame != want[k]!.Value)
                    return $"{k}の枚数が{track[k]!.Frame}（{want[k]}のはず）";
            }
            // 出ている間は大きさ・名前・形がそろっている
            var one = track[2]!;
            if (!Near(Value(one.Size), Value(Size(sh.Char, 3)!))) return "大きさが育ちと合わない";
            if (one.Label.Length == 0) return "名前が空";
            if (!ReferenceEquals(one.Shape, sh)) return "形が別のキャラのものになっている";
            return null;
        });

        yield return ("被弾したフレームで消える（低速を押しっぱなしでも）", () =>
        {
            var sh = ByChar.Values.OrderBy(s => s.Char).First();
            double?[] ir = [Slow(), Slow(), Slow(), Slow()];
            double?[] st = [0.0, 0.0, StateDown, 0.0];
            var track = TrackCore(ir, st, Fill(ir.Length, sh.Char), Fill(ir.Length, 10.0),
                                  Fill(ir.Length, 100.0), new double?[ir.Length],
                                  Options(ir.Length));
            if (track[1] is null) return "被弾の前から出ていない";
            if (track[2] is not null) return "被弾したフレームで消えていない";
            if (track[3] is null) return "次のフレームで生まれ直していない";
            if (track[3]!.Frame != 1) return $"生まれ直した枚数が{track[3]!.Frame}（1のはず）";
            return null;
        });

        yield return ("否定: 低速ビットを見ない誤った実装なら、離しても出っぱなしになる", () =>
        {
            var sh = ByChar.Values.OrderBy(s => s.Char).First();
            double?[] ir = [Slow(), 0.0, 0.0];
            // 誤った実装の再現: 入力が読めれば押しているとみなし、低速のビットを見ない
            static bool LegacySlow(double? v) => v is not null;
            if (!LegacySlow(0.0)) return "誤った実装の再現が落ちている（否定テストの意味が無い）";
            int legacyAlive = ir.Count(LegacySlow);
            var track = Synth(sh.Char, ir);
            int alive = track.Count(t => t is not null);
            if (legacyAlive != ir.Length) return "誤った実装が出っぱなしになっていない";
            return alive == 1 ? null : $"本番の実装も{alive}フレーム出している（ビットを見ていない）";
        });

        yield return ("表に無いキャラ・座標が読めないtickは描かない（0を作らない）", () =>
        {
            int alien = Enumerable.Range(0, 4096).First(k => !ByChar.ContainsKey(k));
            double?[] ir = [Slow(), Slow()];
            var track = TrackCore(ir, Fill(ir.Length, 0.0), Fill(ir.Length, (double)alien),
                                  Fill(ir.Length, 10.0), Fill(ir.Length, 100.0),
                                  new double?[ir.Length], Options(ir.Length));
            if (track.Any(t => t is not null)) return "表に無いキャラを描いた";
            var sh = ByChar.Values.OrderBy(s => s.Char).First();
            var noPos = TrackCore(ir, Fill(ir.Length, 0.0), Fill(ir.Length, sh.Char),
                                  new double?[ir.Length], Fill(ir.Length, 100.0),
                                  new double?[ir.Length], Options(ir.Length));
            if (noPos.Any(t => t is not null)) return "自機の座標が読めないのに描いた";
            var noWord = TrackCore(new double?[2], Fill(2, 0.0), Fill(2, sh.Char),
                                   Fill(2, 10.0), Fill(2, 100.0), new double?[2], Options(2));
            return noWord.All(t => t is null) ? null : "入力語が読めないtickで「出ている」と言った";
        });

        yield return ("向きが分からない回は、候補を全部育てて名前に接尾が付く", () =>
        {
            // 向きが分からないと候補が要るのは移動方向から向きを決める形
            var back = Aimed(AnalysisTables.SpiritAimMoveBack)
                       .Where(s => s.AngleInitial is null).ToList();
            if (back.Count == 0) return "移動方向から向きを作るキャラが居ない（この検査は薄い）";
            foreach (var sh in back)
            {
                double?[] ir = [Slow(), Slow(), Slow()];
                // 角は全部分からないものとし、方向キーの候補を渡す
                var opts = new double[ir.Length][];
                Array.Fill(opts, AngleOptions);
                var track = TrackCore(ir, Fill(ir.Length, 0.0), Fill(ir.Length, sh.Char),
                                      Fill(ir.Length, 10.0), Fill(ir.Length, 100.0),
                                      new double?[ir.Length], opts);
                foreach (var t in track)
                {
                    if (t is null) return $"charid {sh.Char}が出ていない";
                    if (t.Angle is not null) return "分からないのに1値へ倒した";
                    if (t.AngleKnown) return "分からないのに「分かっている」と言った";
                    if (t.Angles.Count != AngleOptions.Length)
                        return $"候補が{t.Angles.Count}本（{AngleOptions.Length}本のはず）";
                    if (!t.Label.EndsWith(AnalysisTables.SpiritAngleUnknownSuffix, StringComparison.Ordinal))
                        return "名前に『向き不明』が付いていない";
                }
                // 向きが分かっていれば候補は1つで、名前に語も付かない。向きは1つ前のtickの移動方向で決まるので2つ目のtickから押す
                double?[] late = [0.0, Slow(), Slow(), Slow()];
                var known = TrackCore(late, Fill(late.Length, 0.0), Fill(late.Length, sh.Char),
                                      Fill(late.Length, 10.0), Fill(late.Length, 100.0),
                                      Fill(late.Length, 0.0), Options(late.Length));
                if (known[0] is not null) return "低速を押していないのに出ている";
                for (int k = 1; k < known.Length; k++)
                {
                    var t = known[k];
                    if (t is null || t.Angle is null) return "分かっているのに角が出ない";
                    if (!t.AngleKnown || t.Angles.Count != 1) return "候補が1本に決まっていない";
                    if (t.Label.EndsWith(AnalysisTables.SpiritAngleUnknownSuffix, StringComparison.Ordinal))
                        return "分かっているのに接尾が付いた";
                }
                // 記録の先頭で出ると1つ前の移動方向が分からないので方向キーと被弾の両方の候補が入る
                var edge = TrackCore([Slow()], Fill(1, 0.0), Fill(1, sh.Char), Fill(1, 10.0),
                                     Fill(1, 100.0), Fill(1, 0.0), Options(1));
                if (edge[0] is null) return "先頭で生まれた回が出ていない";
                if (edge[0]!.AngleKnown) return "1つ前の角が無いのに「分かっている」と言った";
                if (edge[0]!.Angles.Count != EdgeOptions.Length)
                    return $"被弾窓の外の候補が{edge[0]!.Angles.Count}本（{EdgeOptions.Length}本のはず）";
            }
            return null;
        });

        yield return ("向きを使わない形は、分からなくても『分かっている』（候補は空）", () =>
        {
            var plain = ByChar.Values.Where(s => s.Aim is null).OrderBy(s => s.Char).ToList();
            if (plain.Count == 0) return "向きを持たない形が1つも無い";
            foreach (var sh in plain)
            {
                var t = Synth(sh.Char, [Slow()])[0];
                if (t is null) return $"charid {sh.Char}が出ていない";
                if (!t.AngleKnown) return "向きを持たないのに「分からない」と言った";
                if (t.Angles.Count != 0) return "回す候補が無いのに候補が入っている";
                if (t.Label.EndsWith(AnalysisTables.SpiritAngleUnknownSuffix, StringComparison.Ordinal))
                    return "向きを持たないのに接尾が付いた";
            }
            return null;
        });

        yield return ("読む語の綴りがRECORD_FIELDSに在る（人の目で守らない）", () =>
        {
            var known = new HashSet<string>(Packed.Lines(AnalysisTables.RecordFieldsPacked),
                                            StringComparer.Ordinal);
            if (known.Count == 0) return "語の表が空（引けていない）";
            var want = new List<string> { "round_frames", "global_state", Word(1, "game_flags") };
            foreach (int side in new[] { 1, 2 })
            {
                foreach (var s in WordSuffixes) want.Add(Word(side, s));
                want.Add(Word(side, "move_dir_angle"));
            }
            var missing = want.Where(x => !known.Contains(x)).ToList();
            return missing.Count == 0 ? null : "RECORD_FIELDSに無い語: " + string.Join(",", missing);
        });

        yield return ("凍結中はframeが進まない", () =>
        {
            var sh = ByChar.Values.OrderBy(s => s.Char).First();
            // 4tick押し続け、間の2tickだけ1Pの時止めを立てる
            double?[] ir = [Slow(), Slow(), Slow(), Slow()];
            double?[] gf1 = [0.0, (double)AnalysisTables.GfTimeStop, (double)AnalysisTables.GfTimeStop, 0.0];
            var track = SynthFrozen(sh.Char, ir, gf1, null);
            int?[] want = [1, 1, 1, 2];       // 凍結の2tickは1のまま。凍結が終わったtickで2になる
            for (int k = 0; k < ir.Length; k++)
            {
                if (track[k] is null) return $"{k}で出ていない";
                if (track[k]!.Frame != want[k]) return $"{k}の枚数が{track[k]!.Frame}（{want[k]}のはず）";
            }
            return null;
        });

        yield return ("凍結が明けたら続きから育つ（リセットされない）", () =>
        {
            var sh = ByChar.Values.OrderBy(s => s.Char).FirstOrDefault(s => s.Steps >= 2);
            if (sh is null) return "育ちの段数が2以上のキャラが居ない（この検査は薄い）";
            // 1tick進める → 2tick凍結 → 2tick進める。凍結の後に1から数え直さないことを見る
            double?[] ir = [Slow(), Slow(), Slow(), Slow(), Slow()];
            double?[] gf1 = [0.0, (double)AnalysisTables.GfTimeStop, (double)AnalysisTables.GfTimeStop, 0.0, 0.0];
            var track = SynthFrozen(sh.Char, ir, gf1, null);
            int?[] want = [1, 1, 1, 2, 3];
            for (int k = 0; k < ir.Length; k++)
            {
                if (track[k] is null) return $"{k}で出ていない";
                if (track[k]!.Frame != want[k]) return $"{k}の枚数が{track[k]!.Frame}（{want[k]}のはず）";
            }
            return null;
        });

        yield return ("凍結中は向きが変わらない（AngleStepをスキップする）", () =>
        {
            var sh = Aimed(AnalysisTables.SpiritAimSpin).FirstOrDefault();
            if (sh is null) return "spinのキャラが居ない（この検査は薄い）";
            double?[] ir = [Slow(), Slow(), Slow()];
            // 時止めではなくカットイン（global_state）で凍結させる
            double?[] gs = [0.0, (double)AnalysisTables.GsFreezeP1, 0.0];
            var track = SynthFrozen(sh.Char, ir, null, gs);
            if (track[0]?.Angle is null || track[1]?.Angle is null || track[2]?.Angle is null)
                return "角が出ていない";
            if (!Near(track[0]!.Angle!.Value, track[1]!.Angle!.Value))
                return "凍結中に角が変わった";
            if (Near(track[1]!.Angle!.Value, track[2]!.Angle!.Value))
                return "明けても角が変わらない（凍結が解けていない）";
            return null;
        });

        yield return ("否定: 語が無い被弾窓では今までどおり育つ（補正が効いていないことを見る）", () =>
        {
            var sh = ByChar.Values.OrderBy(s => s.Char).First();
            // 同じ入力で凍結の列を渡さない。列がない被弾窓と同じになる
            double?[] ir = [Slow(), Slow(), Slow(), Slow()];
            var track = Synth(sh.Char, ir);
            int?[] want = [1, 2, 3, 4];
            for (int k = 0; k < ir.Length; k++)
            {
                if (track[k] is null) return $"{k}で出ていない";
                if (track[k]!.Frame != want[k])
                    return $"{k}の枚数が{track[k]!.Frame}（{want[k]}のはず ——語が無いのに補正が効いた）";
            }
            return null;
        });

        yield return ("凍結ゲートは常に1Pの語（2Pだけ立っていても凍結扱いにしない）", () =>
        {
            var sh = ByChar.Values.OrderBy(s => s.Char).First();
            const int n = 3;
            CardEvents.FakeExt Build() => new CardEvents.FakeExt(0, 0)
                .With(Word(1, "input_replay"), Fill(n, Slow()))
                .With(Word(2, "input_replay"), Fill(n, Slow()))
                .With(Word(1, "player_state"), Fill(n, 0.0))
                .With(Word(2, "player_state"), Fill(n, 0.0))
                .With(Word(1, "character"), Fill(n, sh.Char))
                .With(Word(2, "character"), Fill(n, sh.Char))
                .With(Word(1, "pos_x"), Fill(n, 10.0))
                .With(Word(2, "pos_x"), Fill(n, 10.0))
                .With(Word(1, "pos_y"), Fill(n, 100.0))
                .With(Word(2, "pos_y"), Fill(n, 100.0))
                .With(Word(1, "move_dir_angle"), Fill(n, 0.0))
                .With(Word(2, "move_dir_angle"), Fill(n, 0.0))
                // 時止めのフラグは2Pの値だけに立てる
                .With(Word(1, "game_flags"), Fill(n, 0.0))
                .With(Word(2, "game_flags"), [0.0, (double)AnalysisTables.GfTimeStop, 0.0]);
            // サイドごとに別のScanを使う。同じScanだと1Pの計算で読んだ凍結の列が使い回され、2Pで2Pの列を読む間違いがあっても見つからない
            var p1 = new Scan(Build()).Runs(1);
            var p2 = new Scan(Build()).Runs(2);
            if (p1 is null || p2 is null) return "組み立てられない（この検査の合成が壊れている）";
            // 1Pの値は立っていないのでどちらのサイドも凍結しない。1Pと2Pの両方を見る実装なら2tick目で止まる
            if (p1[2]?.Frame != 3) return $"1Pの枚数が{p1[2]?.Frame}（3のはず ——1P以外は見ない）";
            if (p2[2]?.Frame != 3)
                return $"2Pの枚数が{p2[2]?.Frame}（3のはずです。2Pの語だけでは凍りません。"
                       + "『1P∨2P』か『sideなりの語』を採っています）";
            return null;
        });
    }

    /// <summary>検査用: 低速ボタンだけを押した入力。</summary>
    private static double Slow() => AnalysisTables.InputReplaySlow;

    private static double?[] Fill(int n, double v)
    {
        var outv = new double?[n];
        Array.Fill(outv, v);
        return outv;
    }

    /// <summary>検査用: 向きが分かっている場合の空の候補。</summary>
    private static double[][] Options(int n)
    {
        var outv = new double[n][];
        Array.Fill(outv, NoOptions);
        return outv;
    }

    /// <summary>検査用: 入力だけを変えて1サイドを計算する。通常の状態で、座標も向きも分かるものとする。</summary>
    private static SpiritTick?[] Synth(int charid, double?[] inputReplay) =>
        TrackCore(inputReplay, Fill(inputReplay.Length, 0.0), Fill(inputReplay.Length, charid),
                  Fill(inputReplay.Length, 10.0), Fill(inputReplay.Length, 100.0),
                  Fill(inputReplay.Length, 0.0), Options(inputReplay.Length));

    /// <summary>検査用: <see cref="Synth"/>に凍結の列も渡せるようにしたもの。</summary>
    private static SpiritTick?[] SynthFrozen(
        int charid, double?[] inputReplay, double?[]? p1GameFlags, double?[]? globalState) =>
        TrackCore(inputReplay, Fill(inputReplay.Length, 0.0), Fill(inputReplay.Length, charid),
                  Fill(inputReplay.Length, 10.0), Fill(inputReplay.Length, 100.0),
                  Fill(inputReplay.Length, 0.0), Options(inputReplay.Length),
                  p1GameFlags, globalState);

    /// <summary>検査用: 向きの決まり方が<paramref name="aim"/>のキャラ。</summary>
    private static List<SpiritShape> Aimed(string aim) =>
        ByChar.Values.Where(s => string.Equals(s.Aim, aim, StringComparison.Ordinal))
                     .OrderBy(s => s.Char).ToList();

    /// <summary>検査用: 大きさを意味に関係なく取り出す。公開すると意味を調べずに値を使えてしまう。</summary>
    private static double Value(SpiritSize s) => Read(s, s.Meaning);

    private static double Read(SpiritSize s, SpiritSizeMeaning m) => m switch
    {
        SpiritSizeMeaning.Radius => s.Radius,
        SpiritSizeMeaning.HalfWidth => s.HalfWidth,
        SpiritSizeMeaning.FanAngleFull => s.FanAngleFull,
        SpiritSizeMeaning.ConeWidthFactor => s.ConeWidthFactor,
        _ => throw new InvalidDataException($"知らない意味: {m}"),
    };

    /// <summary>大きさの並びはfloat32の値なので誤差を許して比べる。</summary>
    private static bool Near(double a, double b) => Math.Abs(a - b) < 1e-6;

    private static string Show(double? x) =>
        x is null ? "null" : x.Value.ToString(CultureInfo.InvariantCulture);

    private static string Show(IEnumerable<int> xs) => "{" + string.Join(",", xs) + "}";
}
