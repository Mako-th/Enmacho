using System.Globalization;
using System.Runtime.CompilerServices;

namespace TH09.Analysis;

/// <summary>吸霊範囲の大きさ。何の大きさかは形で違うので意味の合うプロパティでしか読めない。</summary>
/// <remarks>
/// ゲームは1つのfloat（<c>eff+0x7C</c>か<c>eff+0x84</c>）を毎フレーム変えていて、形によって半径・半幅・扇の開き角・コーンの幅の係数のどれかを表す。<c>double</c>のまま渡すと扇の開き角を半径として描いても気づけない。
/// 意味の合わないプロパティを読むと例外を出す。元の値をそのまま返すプロパティは作らない。
/// structにすると<c>default</c>で形のない大きさ0の値を作れてしまうのでclassにする。
/// </remarks>
public sealed class SpiritSize
{
    private readonly double _v;

    internal SpiritSize(string shape, double v)
    {
        Shape = shape;
        Meaning = SpiritField.MeaningOf(shape);
        _v = v;
    }

    /// <summary>形の名前（<c>AnalysisTables.SpiritShape*</c>）。</summary>
    public string Shape { get; }

    public SpiritSizeMeaning Meaning { get; }

    /// <summary>円・上にずらす円・レンズ・花・星の半径。</summary>
    public double Radius => Only(SpiritSizeMeaning.Radius);

    /// <summary>縦帯・横帯・十字の半幅。中心から両側へ同じだけ広がる。</summary>
    public double HalfWidth => Only(SpiritSizeMeaning.HalfWidth);

    /// <summary>扇の開き角の全体（ラジアン）。</summary>
    public double FanAngleFull => Only(SpiritSizeMeaning.FanAngleFull);

    /// <summary>扇の開き角の半分（ラジアン）。</summary>
    public double FanAngleHalf => FanAngleFull / 2.0;

    /// <summary>上方コーンの幅の係数。長さではない。描く側が形の式で半幅にする。</summary>
    public double ConeWidthFactor => Only(SpiritSizeMeaning.ConeWidthFactor);

    public override string ToString() =>
        string.Format(CultureInfo.InvariantCulture, "{0}({1}={2})", Shape, Meaning, _v);

    private double Only(SpiritSizeMeaning want) =>
        Meaning == want ? _v
        : throw new InvalidOperationException(
            $"{Shape}の大きさは{Meaning}であって{want}ではない（形ごとに意味が違う）");
}

/// <summary>吸霊範囲の大きさが何を表すか。</summary>
public enum SpiritSizeMeaning
{
    Radius,
    HalfWidth,
    FanAngleFull,
    ConeWidthFactor,
}

/// <summary>1キャラの吸霊範囲の形と育ち方。</summary>
public sealed class SpiritShape
{
    private readonly Dictionary<string, double> _params;
    private readonly SpiritSize[] _ramp;

    internal SpiritShape(int charid, string name, string? aim, int delay, double? angleInitial,
                         Dictionary<string, double> pars, double[] ramp, IReadOnlyList<string> drawKeys)
    {
        Char = charid; Name = name; Aim = aim; Delay = delay; AngleInitial = angleInitial;
        _params = pars;
        _ramp = new SpiritSize[ramp.Length];
        for (int i = 0; i < ramp.Length; i++) _ramp[i] = new SpiritSize(name, ramp[i]);
        DrawKeys = drawKeys;
    }

    /// <summary>キャラID。</summary>
    public int Char { get; }

    /// <summary>形の名前（<c>AnalysisTables.SpiritShape*</c>）。</summary>
    public string Name { get; }

    /// <summary>向き（<c>eff+0x80</c>）の決まり方（<c>AnalysisTables.SpiritAim*</c>）。向きのない形は<c>null</c>。</summary>
    public string? Aim { get; }

    /// <summary>出てから大きさが変わり始めるまでのフレーム数。待たない形は0。</summary>
    public int Delay { get; }

    /// <summary>出た瞬間の向き（<c>eff+0x80</c>）。向きのない形と移動方向から決める形では<c>null</c>。移動方向から決める形は<see cref="SpiritField.AngleInit"/>で求める。</summary>
    public double? AngleInitial { get; }

    /// <summary>大きさが変わる回数。待機のフレームは数えない。</summary>
    public int Steps => _ramp.Length - 1;

    /// <summary>変わり終わったときの大きさ。</summary>
    /// <remarks>ゲームは上限に達していなければ増分を足すだけなので最後の1回で上限を超えることがある。上限の値ではなくこの値を使う。</remarks>
    public SpiritSize Final => _ramp[^1];

    /// <summary>描くときに要る補助値の鍵。<see cref="Param"/>に渡す。補助値の要らない形は空。</summary>
    public IReadOnlyList<string> DrawKeys { get; }

    /// <summary>形ごとの補助値。表にない鍵なら例外を出す。</summary>
    public double Param(string key) =>
        _params.TryGetValue(key, out var v) ? v
        : throw new KeyNotFoundException(
            $"charid {Char}（{Name}）の吸霊範囲の表にその鍵はありません: {key}");

    /// <summary><paramref name="step"/>回変わった後の大きさ。フレーム数から待機を引いた数を渡す。</summary>
    internal SpiritSize AtStep(int step) => _ramp[step];
}

/// <summary>あるtickに出ている1つの吸霊範囲。出ていないtickはこの型ではなく<c>null</c>で表す。</summary>
public sealed class SpiritTick
{
    /// <summary>そのキャラの形と育ち方。</summary>
    public required SpiritShape Shape { get; init; }

    /// <summary>育ったフレーム数。低速を押した最初のtickが1。凍結中は増えない。</summary>
    public required int Frame { get; init; }

    /// <summary>中心のx。</summary>
    public required double X { get; init; }

    /// <summary>中心のy。下向きが正。中心を上にずらす形ではずらした後の値。</summary>
    public required double Y { get; init; }

    /// <summary>大きさ。何の大きさかは<see cref="SpiritSize.Meaning"/>。</summary>
    public required SpiritSize Size { get; init; }

    /// <summary>向き（<c>eff+0x80</c>）。向きのない形と向きが分からない場合は<c>null</c>。</summary>
    public required double? Angle { get; init; }

    /// <summary>描く向き。向きが分かれば1つ、分からなければ候補の全部。描く側は全部を重ねて描く。向きのない形では空。</summary>
    public required IReadOnlyList<double> Angles { get; init; }

    /// <summary>向きが分かっているか。向きのない形では常に<c>true</c>。<see cref="Angles"/>の数では判断できない。</summary>
    public required bool AngleKnown { get; init; }

    /// <summary>画面に出す名前。向きが分からなければそのことを示す語が付く。</summary>
    public required string Label { get; init; }
}

/// <summary>キャラごとの吸霊範囲の形・大きさ・向きを求める。</summary>
/// <remarks>
/// 吸霊範囲は低速の間だけ自機に付いて出て、同じサイドの幽霊を活性化する。
/// 大きさは低速を押してからのフレーム数で決まるので被弾窓の先頭より前の記録から1tickずつ計算する（<see cref="Track(Window, int)"/>）。被弾窓の中だけを見ると先頭で既に押していた場合にフレーム数が足りなくなる。
/// 弾消しリングと違って時間では消えない。変わり終わった後も低速を離すまで同じ大きさで出続ける。
/// 表にないキャラには<c>null</c>を返す。小町の範囲は0まで縮むので大きさ0を「ない」の意味に使わない。
/// </remarks>
public static partial class SpiritField
{

    private static readonly Dictionary<string, string[]> DrawKeysByShape = BuildDrawKeys();
    private static readonly Dictionary<int, SpiritShape> ByChar = BuildByChar();
    private static readonly Dictionary<(int Char, int Sign), (double Target, double Rate)> AimVxTable =
        BuildAimVx();

    // 読めない行があれば例外にする。飛ばすと補助値の要らない形として扱われ、描く側が何も描かなくなる
    private static Dictionary<string, string[]> BuildDrawKeys() =>
        Packed.Map(AnalysisTables.SpiritDrawKeysPacked, nameof(AnalysisTables.SpiritDrawKeysPacked),
                   s => s, s => s.Length == 0 ? [] : s.Split(','));

    private static Dictionary<int, SpiritShape> BuildByChar()
    {
        // 大きさの並びは作成ツールがゲームと同じ順に1フレームずつfloat32で足した結果。ここで式やfloat64で計算し直すと値が変わる
        var ramps = new Dictionary<int, double[]>();
        foreach (var f in Packed.Rows(AnalysisTables.SpiritRampPacked, 2, nameof(AnalysisTables.SpiritRampPacked)))
        {
            var vs = f[1].Split(' ');
            var ramp = new double[vs.Length];
            for (int i = 0; i < vs.Length; i++) ramp[i] = D(vs[i]);
            ramps[I(f[0])] = ramp;
        }

        var pars = new Dictionary<int, Dictionary<string, double>>();
        foreach (var f in Packed.Rows(AnalysisTables.SpiritParamsPacked, 3, nameof(AnalysisTables.SpiritParamsPacked)))
        {
            int c = I(f[0]);
            if (!pars.TryGetValue(c, out var box)) pars[c] = box = new Dictionary<string, double>(StringComparer.Ordinal);
            box[f[1]] = D(f[2]);
        }

        var map = new Dictionary<int, SpiritShape>();
        foreach (var f in Packed.Rows(AnalysisTables.SpiritFieldPacked, 5, nameof(AnalysisTables.SpiritFieldPacked)))
        {
            int c = I(f[0]);
            var shape = f[1];
            if (!ramps.TryGetValue(c, out var ramp))
                throw new InvalidDataException($"charid {c}の育ちの並びが表に無い（作成物が食い違っている）");
            if (!pars.TryGetValue(c, out var box))
                throw new InvalidDataException($"charid {c}の補助値が表に無い（作成物が食い違っている）");
            if (!DrawKeysByShape.TryGetValue(shape, out var keys))
                throw new InvalidDataException($"描き方の分からない形: {shape}");
            // 空欄はその形にない項目
            map[c] = new SpiritShape(c, shape, f[2].Length == 0 ? null : f[2], I(f[3]),
                                     f[4].Length == 0 ? null : D(f[4]), box, ramp, keys);
        }
        return map;
    }

    private static Dictionary<(int, int), (double, double)> BuildAimVx()
    {
        var map = new Dictionary<(int, int), (double, double)>();
        foreach (var f in Packed.Rows(AnalysisTables.SpiritAimVxPacked, 4, nameof(AnalysisTables.SpiritAimVxPacked)))
        {
            map[(I(f[0]), I(f[1]))] = (D(f[2]), D(f[3]));
        }
        return map;
    }

    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    private static int I(string s) => int.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>表にあるキャラID。</summary>
    public static IReadOnlyCollection<int> Chars => ByChar.Keys;

    /// <summary>画面に出す名前。向きが分からないことを示す語は付かない。</summary>
    public static string FieldJa => AnalysisTables.SpiritFieldJa;

    /// <summary>そのキャラの吸霊範囲の形。表になければ<c>null</c>。</summary>
    public static SpiritShape? Of(int? charid) =>
        charid is not null && ByChar.TryGetValue(charid.Value, out var sh) ? sh : null;

    /// <summary>その形の大きさが何を表すか。知らない形なら例外を出す。</summary>
    internal static SpiritSizeMeaning MeaningOf(string shape) => shape switch
    {
        AnalysisTables.SpiritShapeCircle or AnalysisTables.SpiritShapeCircleUp
            or AnalysisTables.SpiritShapeLens or AnalysisTables.SpiritShapeFlower
            or AnalysisTables.SpiritShapeStar => SpiritSizeMeaning.Radius,
        AnalysisTables.SpiritShapeBandV or AnalysisTables.SpiritShapeBandH
            or AnalysisTables.SpiritShapeCross => SpiritSizeMeaning.HalfWidth,
        AnalysisTables.SpiritShapeFan => SpiritSizeMeaning.FanAngleFull,
        AnalysisTables.SpiritShapeConeUp => SpiritSizeMeaning.ConeWidthFactor,
        _ => throw new InvalidDataException(
            $"この形の大きさが何を指すか決めていない: {shape}（形を足したらここも足す）"),
    };

    /// <summary><paramref name="frame"/>フレーム目の大きさ。低速を押した最初のtickを1と数える。表にないキャラと1より小さいフレームは<c>null</c>。</summary>
    /// <remarks>
    /// 1フレーム目で既に1回変わっている。ゲームではエフェクトの更新が自機の更新より後に動くので出たフレームのうちに1回目の更新を受けるため。
    /// 変わり終わった後は同じ大きさを返し続ける。
    /// </remarks>
    public static SpiritSize? Size(int? charid, int? frame)
    {
        var sh = Of(charid);
        if (sh is null || frame is null) return null;
        int n = frame.Value;
        if (n < 1) return null;
        int k = n - sh.Delay;                       // 待機中は最初の大きさのまま
        if (k < 0) k = 0;
        else if (k > sh.Steps) k = sh.Steps;
        return sh.AtStep(k);
    }

    /// <summary>吸霊範囲の中心。求められなければ<c>null</c>。</summary>
    /// <remarks>
    /// ゲームは毎フレーム自機の座標（<c>zPlayer+0x1B88</c>）を直接読む（<c>0x00440DFE</c>）ので中心は遅れずに自機に付いていく。弾消しリングは出た場所から動かない。
    /// 上にずらす円だけは大きさに比例して中心が上にずれる（<c>0x00445E82</c>）。yは下向きが正。
    /// </remarks>
    public static (double X, double Y)? Center(int? charid, double? x, double? y, SpiritSize? size)
    {
        var sh = Of(charid);
        if (sh is null || x is null || y is null) return null;
        // 別の形の大きさを渡すとずらす量を間違えるので例外を出す
        if (size is not null && !string.Equals(size.Shape, sh.Name, StringComparison.Ordinal))
            throw new ArgumentException($"{sh.Name}に{size.Shape}の大きさを渡している");
        if (!string.Equals(sh.Name, AnalysisTables.SpiritShapeCircleUp, StringComparison.Ordinal))
            return (x.Value, y.Value);
        if (size is null) return null;              // ずらす量が決まらない
        return (x.Value, y.Value - sh.Param("offset") * size.Radius);
    }

    /// <summary>出た瞬間の向き（<c>eff+0x80</c>）。向きのない形と向きが分からない場合は<c>null</c>。</summary>
    /// <remarks>
    /// 移動方向から決める形では移動方向の角（<c>Player+0x1CD8</c>。<c>0x00442FB2</c>で読む）にpiを足して逆向きにする（<c>0x00442FBE</c>）。
    /// <paramref name="moveAngle"/>には1つ前のtickの角を渡す。ゲームでは吸霊範囲を作る処理（<c>0x0041C32E</c>）が移動方向を決める処理（<c>0x0041C339</c>以降）より前にあるため。
    /// </remarks>
    public static double? AngleInit(int? charid, double? moveAngle)
    {
        var sh = Of(charid);
        if (sh?.Aim is null) return null;
        if (string.Equals(sh.Aim, AnalysisTables.SpiritAimMoveBack, StringComparison.Ordinal)
            && sh.AngleInitial is null)
            return moveAngle is null ? null : NormAngle(moveAngle.Value + Math.PI);
        return sh.AngleInitial;
    }

    /// <summary>向き（<c>eff+0x80</c>）を1フレーム進める。向きのない形と必要な値が分からない場合は<c>null</c>。</summary>
    /// <param name="angle">前のフレームの向き。</param>
    /// <param name="moveAngle">このtickの移動方向の角（<c>Player+0x1CD8</c>）。分からなければ<c>null</c>。</param>
    /// <param name="vxSign">このtickの自機のx速度（<c>Player+0x1CCC</c>）の符号（-1 / 0 / 1）。分からなければ<c>null</c>。</param>
    /// <remarks>
    /// 進め方は<see cref="SpiritShape.Aim"/>で決まる。
    /// <c>fixed</c>: 毎フレーム決まった角にする
    /// <c>move_back</c>: 移動方向の逆へ差の<c>lerp</c>倍だけ近づく
    /// <c>spin</c>: 毎フレーム同じ角だけ回る
    /// <c>vx</c>: x速度の符号で決まる目標へ近づく。ゲームはこの形だけ角を-piからpiの範囲に収めない（<c>0x00449C32</c>）のでここでも収めない
    /// </remarks>
    public static double? AngleStep(int? charid, double? angle, double? moveAngle, int? vxSign)
    {
        var sh = Of(charid);
        if (sh?.Aim is null) return null;
        if (string.Equals(sh.Aim, AnalysisTables.SpiritAimFixed, StringComparison.Ordinal))
            return sh.AngleInitial;                 // 前の向きは使わない
        if (angle is null) return null;
        if (string.Equals(sh.Aim, AnalysisTables.SpiritAimSpin, StringComparison.Ordinal))
            return NormAngle(angle.Value + sh.Param("spin"));
        if (string.Equals(sh.Aim, AnalysisTables.SpiritAimMoveBack, StringComparison.Ordinal))
        {
            if (moveAngle is null) return null;
            double target = NormAngle(moveAngle.Value + Math.PI);
            double d = target - angle.Value;
            // 近いほうへ回るように差を直す。ゲームと同じく目標が大きい場合（`0x0044237C`）とそれ以外（`0x00442391`）で分ける
            if (target > angle.Value)
            {
                if (d > Math.PI) d -= 2 * Math.PI;
            }
            else if (d < -Math.PI) d += 2 * Math.PI;
            return NormAngle(angle.Value + sh.Param("lerp") * d);
        }
        if (string.Equals(sh.Aim, AnalysisTables.SpiritAimVx, StringComparison.Ordinal))
        {
            if (vxSign is null) return null;
            if (!AimVxTable.TryGetValue((sh.Char, vxSign.Value), out var t)) return null;
            return angle.Value + t.Rate * (t.Target - angle.Value);   // -piからpiの範囲に収めない
        }
        return null;
    }

    /// <summary>被弾で移動方向が分からなくなったときに使う角の候補。</summary>
    /// <remarks>被弾したフレームの移動方向の角（<c>Player+0x1CD8</c>）は0以上pi未満の乱数になり（<c>0x0041E658</c>）、記録から復元できない。範囲を等分した角を全部計算し、重ねて描く。</remarks>
    public static double[] SweepOptions()
    {
        double lo = AnalysisTables.MoveAngleHitLo, hi = AnalysisTables.MoveAngleHitHi;
        int n = AnalysisTables.SpiritSweepSteps;
        var outv = new double[n];
        for (int j = 0; j < n; j++) outv[j] = lo + (hi - lo) * j / n;
        return outv;
    }

    /// <summary>画面に出す名前。向きのある形で向きが分からない場合だけそのことを示す語を付ける。表にないキャラは<c>null</c>。</summary>
    public static string? Label(int? charid, double? angle)
    {
        var sh = Of(charid);
        if (sh is null) return null;
        return sh.Aim is not null && angle is null
            ? AnalysisTables.SpiritFieldJa + AnalysisTables.SpiritAngleUnknownSuffix
            : AnalysisTables.SpiritFieldJa;
    }

    /// <summary>角に2piを足し引きして-piからpiの範囲に収める。ゲームの<c>0x0042AED0</c>に当たる。</summary>
    /// <remarks>ゲームは足し引きの回数に上限がある（<c>0x0042AEF9</c>と<c>0x0042AF29</c>の<c>cmp $0x10</c>）。剰余で計算すると範囲に収まりきらない大きな角で答えが変わる。</remarks>
    private static double NormAngle(double a)
    {
        for (int k = 0; k < 17 && a > Math.PI; k++) a -= 2 * Math.PI;
        for (int k = 0; k < 17 && a < -Math.PI; k++) a += 2 * Math.PI;
        return a;
    }

    // 低速ボタンのビット。ゲームはpN_input_replayのこのビットを調べ（`0x0041C2B6`から`0x00415CB0`を呼ぶ）、立っている間だけ吸霊範囲を出す。
    // ゲームの設定がチャージタイプのサイドではこのビットを見ず、ショットを押し続けて8フレーム目から低速になる（`0x0041C29F`）。その吸霊範囲はここでは求められない
    private const uint SlowBit = AnalysisTables.InputReplaySlow;

    // player_stateの被弾ダウン。ゲームは被弾したフレームに移動方向を乱数にし（`0x0041E663`）、吸霊範囲を消す（`0x0041E6BC`）
    private const int StateDown = AnalysisTables.PlayerStateDown;

    // round_framesがこの値以下ならラウンドの始まり。向きの初期値が分かるのはこのときだけ
    private const int RoundHead = AnalysisTables.RoundHeadFrames;

    // 候補がないことを表す空の配列
    private static readonly double[] NoOptions = [];

    // 移動方向が更新されないplayer_state。被弾ダウンも含むが移動方向が乱数になるので先に別に判定する
    private static readonly HashSet<int> SkipStates = BuildSkipStates();

    // 方向コード → 移動方向の角。方向コード0（方向キーなし）では角が書き換わらないので表に0はない
    private static readonly Dictionary<int, double> DirAngle = BuildIntMap(AnalysisTables.MoveDirAnglePacked);

    // 方向コード → x速度の符号。方向コード0では速度が0と決まるので角の表と違って0もある
    private static readonly Dictionary<int, int> DirVxSign = BuildVxSign();

    // まだ方向キーの入力が見つかっていない場合の候補。方向キーで決まる角の全部
    private static readonly double[] AngleOptions = BuildAngleOptions();

    // 被弾で乱数になった場合の候補
    private static readonly double[] SweepShared = SweepOptions();

    // 記録の先頭より前の移動方向の候補。方向キーで決まった角か被弾の乱数かも分からないので両方を入れる
    private static readonly double[] EdgeOptions = [.. AngleOptions, .. SweepShared];

    private static HashSet<int> BuildSkipStates()
    {
        var set = new HashSet<int>();
        foreach (var line in Packed.Lines(AnalysisTables.MoveSkipStatesPacked)) set.Add(I(line));
        return set;
    }

    private static Dictionary<int, double> BuildIntMap(string packed) => Packed.Map(packed, "方向の表", I, D);

    private static Dictionary<int, int> BuildVxSign() =>
        Packed.Map(AnalysisTables.MoveDirVxSignPacked, nameof(AnalysisTables.MoveDirVxSignPacked), I, I);

    private static double[] BuildAngleOptions()
    {
        var lines = Packed.Lines(AnalysisTables.MoveAngleOptionsPacked);
        var outv = new double[lines.Length];
        for (int i = 0; i < lines.Length; i++) outv[i] = D(lines[i]);
        return outv;
    }

    /// <summary>記録の値をビットごとに調べられるよう整数に戻す。</summary>
    private static uint Bits(double v) => unchecked((uint)(long)v);

    /// <summary>そのtickに低速ボタンを押していたか。読めないtickは<c>false</c>にして吸霊範囲を出さない。</summary>
    internal static bool SlowHeld(double? inputReplay) =>
        inputReplay is not null && (Bits(inputReplay.Value) & SlowBit) != 0;

    /// <summary>入力から8方向の方向コード（<c>Player+0x30358</c>）を求める。0 = 方向キーなし。読めなければ<c>null</c>。</summary>
    /// <remarks>ゲームの<c>Player::update_movement</c>（<c>0x0041C1AF</c>以降）と同じく斜めを先に調べる。</remarks>
    internal static int? MoveDirCode(double? inputReplay)
    {
        if (inputReplay is null) return null;
        uint v = Bits(inputReplay.Value);
        const uint up = AnalysisTables.InputReplayUp, down = AnalysisTables.InputReplayDown;
        const uint left = AnalysisTables.InputReplayLeft, right = AnalysisTables.InputReplayRight;
        if ((v & (up | left)) == (up | left)) return 5;
        if ((v & (down | left)) == (down | left)) return 7;
        if ((v & (up | right)) == (up | right)) return 6;
        if ((v & (down | right)) == (down | right)) return 8;
        if ((v & down) != 0) return 2;
        if ((v & up) != 0) return 1;
        if ((v & left) != 0) return 3;
        if ((v & right) != 0) return 4;
        return 0;
    }

    /// <summary>その方向コードのときにゲームが書く移動方向の角（<c>Player+0x1CD8</c>）。方向コード0では書かないので<c>null</c>。その場合は呼び出し側が前の角を使い続ける。</summary>
    internal static double? MoveDirAngleOf(int? code) =>
        code is not null && DirAngle.TryGetValue(code.Value, out var a) ? a : null;

    /// <summary>その方向コードのときのx速度（<c>Player+0x1CCC</c>）の符号。符号は方向だけで決まるので座標の差を取らなくてよい。</summary>
    internal static int? MoveVxSign(int? code) =>
        code is not null && DirVxSign.TryGetValue(code.Value, out var s) ? s : null;

    /// <summary>移動方向の角（<c>Player+0x1CD8</c>）を入力の記録から復元する。</summary>
    /// <remarks>
    /// 1. 方向キーを押したtickはその方向の角になる
    /// 2. 押していないtickは前の角のまま
    /// 3. 移動方向が更新されない<c>player_state</c>の間は押していても前の角のまま
    /// 角が分からないtickは<c>Angles</c>が<c>null</c>で、<c>Options</c>に候補が入る。被弾した後なら乱数の範囲の候補、まだ入力が見つかっていなければ方向キーの候補。
    /// </remarks>
    internal static (double?[] Angles, double[][] Options) RestoreMoveAngles(
        double?[] inputReplay, double?[] playerState, bool roundHead)
    {
        int n = inputReplay.Length;
        var angles = new double?[n];
        var opts = new double[n][];
        double? angle = roundHead ? AnalysisTables.MoveAngleInit : null;
        double[] cur = roundHead ? NoOptions : AngleOptions;
        for (int k = 0; k < n; k++)
        {
            var state = Get(playerState, k);
            if (state is not null && (int)state.Value == StateDown)
            {
                angle = null; cur = SweepShared;         // 乱数なので復元できない
            }
            else if (state is not null && !SkipStates.Contains((int)state.Value))
            {
                var a = MoveDirAngleOf(MoveDirCode(Get(inputReplay, k)));
                if (a is not null) { angle = a; cur = NoOptions; }
            }
            angles[k] = angle; opts[k] = cur;
        }
        return (angles, opts);
    }

    /// <summary>1サイドの吸霊範囲を記録の先頭から1tickずつ計算する。出ていないtickとキャラか座標が分からないtickは<c>null</c>。</summary>
    /// <remarks>
    /// 出る・消える: 低速を押すと出て、離すか被弾すると消える（被弾は<c>0x0041E6BC</c>）。<see cref="SkipStates"/>の間はどちらも起きず、出ていたものは残る。
    /// 向き: 出たtickでは1つ前のtickの移動方向で初期の向きを決め（<c>0x0041C32E</c>）、さらに同じtickの移動方向で1回進める。ゲームではエフェクトの更新が自機の更新より後に動くため。
    /// 向きが分からない場合: 候補を全部同じように進めて<c>Angles</c>に入れる。被弾すると吸霊範囲は消えるので1回の吸霊で分からない角は1つしかない。
    /// 凍結中（<see cref="FrozenTick"/>）: 大きさと向きを進めない。中心は自機に付いていき、出る・消えるの判定も変わらない。凍結中に出た場合は凍結が終わったtickから描く（この場合の動きは未検証）。
    /// 凍結の列がなければ凍結していないものとする。
    /// </remarks>
    internal static SpiritTick?[] TrackCore(double?[] inputReplay, double?[] playerState, double?[] character,
                                            double?[] posX, double?[] posY,
                                            double?[] moveAngles, double[][] options,
                                            double?[]? p1GameFlags = null, double?[]? globalState = null)
    {
        int n = inputReplay.Length;
        var outv = new SpiritTick?[n];
        bool alive = false;
        int frame = 0;
        double? angle = null;
        double?[]? cand = null;
        double[] sweep = NoOptions;
        for (int k = 0; k < n; k++)
        {
            var state = Get(playerState, k);
            bool born = false;
            if (state is not null && (int)state.Value == StateDown) alive = false;
            else if (state is not null && !SkipStates.Contains((int)state.Value))
            {
                if (inputReplay[k] is null) alive = false;      // 読めないtickは出ていないとみなす
                else if (!SlowHeld(inputReplay[k])) alive = false;
                else if (!alive) { alive = true; born = true; }
            }
            if (!alive)
            {
                outv[k] = null; frame = 0; angle = null; cand = null; sweep = NoOptions;
                continue;
            }
            // 凍結中のゲームは吸霊範囲を更新しないので大きさと向きを進めない
            bool frozenTick = FrozenTick(GetOrNull(p1GameFlags, k), GetOrNull(globalState, k));
            if (!frozenTick) frame++;
            var sh = Of(ToInt(Get(character, k)));
            if (sh is null) { outv[k] = null; continue; }
            double? here = Get(moveAngles, k);
            int? vx = MoveVxSign(MoveDirCode(inputReplay[k]));
            if (born)
            {
                double? prev = k > 0 ? Get(moveAngles, k - 1) : null;
                angle = AngleInit(sh.Char, prev);
                // 候補は出たtickで1度だけ決める。このtickと1つ前のtickで分からない角は同じものなので空でないほうを使う
                var o = k < options.Length ? options[k] : NoOptions;
                sweep = o.Length > 0 ? o
                      : (k > 0 && k - 1 < options.Length ? options[k - 1] : EdgeOptions);
                if (string.Equals(sh.Aim, AnalysisTables.SpiritAimMoveBack, StringComparison.Ordinal)
                    && sweep.Length > 0)
                {
                    cand = new double?[sweep.Length];
                    for (int j = 0; j < sweep.Length; j++) cand[j] = AngleInit(sh.Char, prev ?? sweep[j]);
                }
                else cand = null;
            }
            if (!frozenTick)
            {
                angle = AngleStep(sh.Char, angle, here, vx);
                if (cand is not null)
                    for (int j = 0; j < cand.Length; j++)
                        cand[j] = AngleStep(sh.Char, cand[j], here ?? sweep[j], vx);
            }

            var size = Size(sh.Char, frame);
            var xy = Center(sh.Char, Get(posX, k), Get(posY, k), size);
            if (size is null || xy is null) { outv[k] = null; continue; }
            var angles = new List<double>();
            if (angle is not null) angles.Add(angle.Value);
            else if (cand is not null)
                foreach (var a in cand) if (a is not null) angles.Add(a.Value);
            outv[k] = new SpiritTick
            {
                Shape = sh,
                Frame = frame,
                X = xy.Value.X,
                Y = xy.Value.Y,
                Size = size,
                Angle = angle,
                Angles = angles,
                // 向きのない形は常にtrue
                AngleKnown = angle is not null || sh.Aim is null,
                Label = Label(sh.Char, angle)!,
            };
        }
        return outv;
    }

    /// <summary>計算に使う主リングの列。前に<c>p1_</c>か<c>p2_</c>が付く。</summary>
    private static readonly string[] WordSuffixes =
        ["input_replay", "player_state", "character", "pos_x", "pos_y"];

    private static string Word(int side, string suffix) => "p" + side + "_" + suffix;

    /// <summary>吸霊範囲の計算に使う列が両サイドともこの被弾窓に記録されているか。</summary>
    /// <remarks>列の値では判定できない。低速を1度も押さなかった被弾窓と区別できないため。</remarks>
    public static bool HasWords(Window w)
    {
        foreach (int side in new[] { 1, 2 })
            foreach (var s in WordSuffixes)
                if (!w.Main.Has(Word(side, s))) return false;
        return true;
    }

    /// <summary>そのサイドのtickごとの吸霊範囲。計算に使う列がなければ<c>null</c>。</summary>
    /// <remarks>被弾窓より前の記録も含むので添字は<c>Window.ExtIndex(i)</c>で求める。描けないtickの要素は<c>null</c>。被弾窓とサイドごとに1度だけ計算して覚える。</remarks>
    public static SpiritTick?[]? Track(Window w, int side) => Scan.For(w).Runs(side);

    /// <summary>tick <paramref name="i"/>に<paramref name="side"/>の自機が出している吸霊範囲。出ていなければ<c>null</c>。</summary>
    /// <remarks>自機1人に1つ（<c>zPlayer+0x368</c>）。同じサイドの幽霊だけを活性化するので相手サイドには描かない。</remarks>
    public static SpiritTick? At(Window w, int i, int side)
    {
        if (i < 0 || i >= w.TickCount) return null;
        var runs = Track(w, side);
        if (runs is null) return null;
        int k = w.ExtIndex(i);
        return (uint)k < (uint)runs.Length ? runs[k] : null;
    }

    /// <summary>被弾窓ごとの計算結果。画面が捨てた被弾窓がメモリに残らないよう<see cref="ConditionalWeakTable{TKey,TValue}"/>で覚える。</summary>
    private sealed class Scan
    {
        private static readonly ConditionalWeakTable<Window, Scan> Cached = new();

        public static Scan For(Window w) => Cached.GetValue(w, static x => new Scan(new WindowExt(x)));

        private readonly IExtSource _src;
        private readonly Dictionary<int, SpiritTick?[]?> _runs = [];
        private readonly Dictionary<int, (double?[] Angles, double[][] Options)?> _move = [];
        private (double?[]? P1GameFlags, double?[]? GlobalState)? _freezeWords;

        /// <summary>検査では合成した列を渡して作る。</summary>
        internal Scan(IExtSource src) => _src = src;

        public SpiritTick?[]? Runs(int side)
        {
            if (_runs.TryGetValue(side, out var cached)) return cached;
            SpiritTick?[]? outv = null;
            var ir = _src.ExtSeries(Word(side, "input_replay"));
            var st = _src.ExtSeries(Word(side, "player_state"));
            var ch = _src.ExtSeries(Word(side, "character"));
            var px = _src.ExtSeries(Word(side, "pos_x"));
            var py = _src.ExtSeries(Word(side, "pos_y"));
            var mv = MoveAngles(side);
            var (p1gf, gs) = FreezeWords();
            // 列が1つでもなければ計算できない
            if (ir is not null && st is not null && ch is not null
                && px is not null && py is not null && mv is not null)
                outv = TrackCore(ir, st, ch, px, py, mv.Value.Angles, mv.Value.Options, p1gf, gs);
            _runs[side] = outv;
            return outv;
        }

        /// <summary>凍結の判定に使う列。2Pの吸霊範囲にも1Pの<c>game_flags</c>を使う（理由は<see cref="FrozenTick"/>）。</summary>
        private (double?[]? P1GameFlags, double?[]? GlobalState) FreezeWords()
        {
            if (_freezeWords is not null) return _freezeWords.Value;
            var got = (_src.ExtSeries(Word(1, "game_flags")), _src.ExtSeries("global_state"));
            _freezeWords = got;
            return got;
        }

        private (double?[] Angles, double[][] Options)? MoveAngles(int side)
        {
            if (_move.TryGetValue(side, out var cached)) return cached;
            (double?[] Angles, double[][] Options)? got;
            var rec = _src.ExtSeries(Word(side, "move_dir_angle"));
            if (rec is not null)
            {
                // 移動方向の角が記録されている被弾窓（主リングv13以降）ではその値を使う。候補は空にし、読めなかったtickはnullのまま残す
                var opts = new double[rec.Length][];
                Array.Fill(opts, NoOptions);
                got = (rec, opts);
            }
            else
            {
                var ir = _src.ExtSeries(Word(side, "input_replay"));
                var st = _src.ExtSeries(Word(side, "player_state"));
                if (ir is null || st is null) got = null;       // 計算に使う列がない
                else
                {
                    // 記録の先頭がラウンドの始まりか
                    var rf = _src.ExtSeries("round_frames");
                    var first = rf is null || rf.Length == 0 ? null : rf[0];
                    got = RestoreMoveAngles(ir, st, first is not null && (int)first.Value <= RoundHead);
                }
            }
            _move[side] = got;
            return got;
        }
    }

    /// <summary>列の1つの値。範囲の外は<c>null</c>。</summary>
    private static double? Get(double?[] col, int k) => (uint)k < (uint)col.Length ? col[k] : null;

    /// <summary><see cref="Get"/>と同じ。列そのものがなくても<c>null</c>を返す。</summary>
    private static double? GetOrNull(double?[]? col, int k) =>
        col is not null && (uint)k < (uint)col.Length ? col[k] : null;

    private static int? ToInt(double? v) => v is null ? null : (int)v.Value;

    /// <summary>そのtickにゲームが吸霊範囲の更新を止めていたか。読めない値は止めていないとみなす。</summary>
    /// <remarks>
    /// <c>EffectManager::on_tick</c>（<c>0x0040CDD0</c>）は次のどちらかが立っていると何も更新せずに終わる（<c>0x40cfa0</c>へ飛ぶ）。
    /// <c>global_state</c>（<c>0x4a7ec4</c>）のbit11かbit12: 攻撃宣言の演出（カットイン）
    /// 1Pの<c>game_flags</c>（<c>0x4a7dc4</c>）のbit0: 咲夜の時止め
    /// 2Pの<c>game_flags</c>（<c>0x004A7DFC</c>）は見ないので2Pの吸霊範囲にも1Pの値を渡す。<c>FreezeSpans.TimeStopGateUp</c>は1Pと2Pの両方を見るので代わりに使うとゲームより長く止まる。
    /// </remarks>
    private static bool FrozenTick(double? p1GameFlags, double? globalState)
    {
        if (globalState is not null
            && (Bits(globalState.Value) & (AnalysisTables.GsFreezeP1 | AnalysisTables.GsFreezeP2)) != 0)
            return true;
        return p1GameFlags is not null && (Bits(p1GameFlags.Value) & AnalysisTables.GfTimeStop) != 0;
    }
}
