using System.Runtime.CompilerServices;
using static TH09.Layer0.Floats;

namespace TH09.Layer0;

/// <summary>飛んでいる弾の動きが変わる所。<c>P</c>と<c>Q</c>の意味は変わり方ごとに違う。</summary>
/// <remarks>
/// <c>Turn</c> = true: 向きを<c>P</c>だけ変えて速さを<c>Q</c>にする
/// <c>Turn</c> = false: それから毎tick、速さに<c>P</c>を、向きに<c>Q</c>を足す
/// <c>Turn</c> = falseで<c>Q</c> = <see cref="Push"/>: それから毎tick、変わったときに進んでいた向きへ<c>P</c>ずつ加速する
/// <c>Turn</c> = falseで<c>Q</c> = <see cref="Brake"/>: <c>P</c> tickかけて減速して止まる
/// </remarks>
/// <param name="Age">出現から何tick目に変わるか。ゲームが止まっている間は数えない。</param>
/// <param name="Again">減速中に<c>Turn</c>で向きを変えたときに新しい速さから<c>Again</c> tickかけて減速し直す。0なら減速をやめる。</param>
internal readonly record struct Turning(int Age, bool Turn, float P, float Q, float Again = 0)
{
    // Qに入れる目印。回転量としては現れない無限大とNaNを使う
    public static readonly float Push = float.PositiveInfinity, Brake = Float(0x7FC00000);
    public bool IsPush => float.IsInfinity(Q);
    public bool IsBrake => float.IsNaN(Q);
}

/// <summary>弾1発の動きの状態。<see cref="Step"/>で1tickずつ進める。</summary>
/// <remarks>ゲームは24ビット精度で計算するので足し算や掛け算のたびに<c>float</c>へ丸める。式をまとめると末尾の桁が合わなくなる。</remarks>
internal struct Motion
{
    // SpeedStep・AngleStep = 1tickごとに速さと向きに足す量。ただし減速中のSpeedStepは減速にかけるtick数。Vx・Vy = 1tickに進む量
    public float Angle, Speed, SpeedStep, AngleStep, Vx, Vy;
    // Spawn = 出現演出の種類（0 = なし。1〜3 = 弾の状態2〜4）。SpawnTicks = 演出の長さ。Age = 出現からのtick数。Next = 次に見るTurningの添字
    public int Spawn, SpawnTicks, Age, Next;
    // Ax・Ay = このtickに位置に足す量。Bx・By = 出現演出が終わるtickにだけ続けて足す量
    public float Ax, Ay, Bx, By;
    public int Mode, BrakeTick;   // Mode: 0 = 一定の加速と回転。1 = 一定の向きへの加速。2 = 減速。BrakeTick = 減速を始めてからのtick数
    // Mode 1の1tickごとの加速度
    public float Gx, Gy;

    // 出現演出の間の速さの倍率。添字はSpawn
    private static readonly float[] Slow = [1f, 0.5f, 0.4f, 0.33333334f];
    public static float SlowOf(int spawn) => Slow[spawn];

    public void Aim(float angle, float speed)
    {
        (Angle, Speed) = (angle, speed);
        var (sin, cos) = Trig.SinCos(angle);
        (Vx, Vy) = ((float)(cos * speed), (float)(sin * speed));
    }

    public void Apply(in Turning e)
    {
        if (e.Turn && e.Again != 0 && Mode == 2)
        {
            // 向きを変えたtickと次のtickは新しい速さのまま進む。減速はその次のtickから始まる
            (BrakeTick, SpeedStep) = (-2, e.Again);
            Aim(Trig.Wrap((double)Angle + e.P), e.Q);
            return;
        }
        Mode = 0;
        if (!e.Turn)
        {
            (SpeedStep, AngleStep) = (e.P, e.Q);
            if (e.IsPush)
            {
                (Mode, AngleStep) = (1, 0);
                var (sin, cos) = Trig.SinCos(Angle);
                (Gx, Gy) = ((float)(cos * e.P), (float)(sin * e.P));
            }
            else if (e.IsBrake) (Mode, AngleStep, SpeedStep, BrakeTick) = (2, 0, e.P, 0);
            return;
        }
        (SpeedStep, AngleStep) = (0, 0);
        Aim(Trig.Wrap((double)Angle + e.P), e.Q);
    }

    /// <summary>1tick進めて位置に足す量（<c>Ax</c>・<c>Ay</c>・<c>Bx</c>・<c>By</c>）を決める。</summary>
    /// <param name="like">この弾に起きる動きの変化。なければ<c>null</c>。</param>
    /// <param name="dying">消滅の演出中か。</param>
    public void Step(List<Turning>? like, bool dying = false)
    {
        Age++;
        if (like is not null)
            for (; Next < like.Count && like[Next].Age <= Age; Next++)
                if (like[Next].Age == Age) Apply(like[Next]);
        (Bx, By) = (0, 0);
        if (Spawn != 0)
        {
            (Ax, Ay) = ((float)((double)Vx * Slow[Spawn]), (float)((double)Vy * Slow[Spawn]));
            if (Age < SpawnTicks) return;
            // 出現演出が終わるtickは演出の動きに続けて通常の動きも1回する
            Spawn = 0;
            Bend();
            (Bx, By) = (Vx, Vy);
            return;
        }
        // 消滅の演出の間は半分の速さで進み、加速も回転もしない
        if (dying) { (Ax, Ay) = (Vx * 0.5f, Vy * 0.5f); return; }
        Bend();
        (Ax, Ay) = (Vx, Vy);
    }

    /// <summary>画面の端で跳ね返った向きにする。</summary>
    /// <param name="up"><c>true</c> = 上下の端。<c>false</c> = 左右の端。</param>
    public void Flip(bool up) => Aim(up ? -Angle : Trig.Wrap((double)-Angle - Trig.Pi), Speed);

    /// <summary>1tickごとの加速と回転を決める。</summary>
    public void Set(float gain, float turn) => (Mode, SpeedStep, AngleStep) = (0, gain, turn);

    /// <summary>加速・回転・減速を1tick分進める。</summary>
    private void Bend()
    {
        if (Mode == 1)
        {
            (Vx, Vy) = ((float)((double)Vx + Gx), (float)((double)Vy + Gy));
            Speed = (float)((double)Speed + SpeedStep);
            return;
        }
        if (Mode == 2)
        {
            int tick = ++BrakeTick < 0 ? 0 : BrakeTick;
            float speed = Speed, now = (float)((double)speed - (float)((double)(float)((double)tick * speed) / SpeedStep));
            Aim(Angle, now);
            // 次のtickも減速を始めたときの速さから計算するのでSpeedには元の速さを残す
            Speed = speed;
            return;
        }
        if (SpeedStep != 0 || AngleStep != 0)
            Aim(AngleStep != 0 ? Trig.Wrap((double)Angle + AngleStep) : Angle, (float)((double)Speed + SpeedStep));
    }

    /// <summary>位置（floatのビット列）に移動量を足す。ゲームと同じ桁に丸めるために2つの量を1つずつ足す。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Moved(uint last, float a, float b)
    {
        float p = (float)((double)Float(last) + a);
        if (b != 0) p = (float)((double)p + b);
        return Bits(p, last);
    }
}

/// <summary>枠に入っている弾1発。敵を処理するときは敵1体。</summary>
internal sealed class Bullet
{
    public Motion Now;
    // コピー元の弾に起きた動きの変化。同じ変化をする間はblobに書かなくてよい
    public List<Turning>? Like;
    // この弾に起きた動きの変化。後から出る弾のコピー元になる
    public readonly List<Turning> Log = [];
    // Fitted = 式で動かす（falseならPositionPredictorで予測する）。Paused = 時止めなどで止まっている。Dead = 消えたことをBulletSide.Deadに記録した
    public bool Fitted, Paused, Dead;
    // 活性化した幽霊の横揺れ。Sway: 0 = 揺れない。1・2 = 揺れ方の番号 + 1。SwayAge = 揺れ始めてからのtick数（120で止める）
    public int Sway, SwayAge;
    // 「消える」という予測が最後に外れたtick
    public int Stays = -1;
    public int Born, Recent, Fading;   // Born = 出現したtick。Recent = 最近の予測が外れたか（1 = 外れ、bit0が直前のtick）。Fading = 消滅の演出に入ってからのtick数
    // 出現したときの向き・速さ・発射位置
    public float Angle, Speed, CenterX, CenterY;
    // 直前のtickの記録の値。X・Yはfloatのビット列
    public uint X, Y, Kind, State;
    public PositionPredictor Px, Py;
}

/// <summary>同じ種類の弾が前に出たときの向き・速さ・動きの記録。次に出る弾を短く書くために使う。</summary>
internal sealed class BulletBook
{
    /// <summary>コピー元に選べる弾の数。コピー元の番号がこの値ならコピー元なし。</summary>
    public const int Likes = 7;
    // 前に使った値。最近使ったものが先頭。Basesは乱数の揺れを足す前の速さ
    public readonly List<uint> Speeds = [], Bases = [];
    public readonly List<Bullet> Recent = [];
    public Bullet? Last;
    public readonly List<float> Angles = [];
    // ある弾の次に出た弾の向き（NextAngle）と速さ（NextSpeed）。鍵はNextAngleが前の弾の向き、NextSpeedが前の弾のKey
    public readonly Dictionary<uint, float> NextAngle = [], NextSpeed = [];

    public static uint Key(Bullet f) => BitConverter.SingleToUInt32Bits(f.Speed) * 31 + BitConverter.SingleToUInt32Bits(f.Angle);
    public float LastAngle => Last?.Angle ?? 0;
    public float LastSpeed => Last?.Speed ?? 0;
    /// <summary>直前の弾と同じ向き・速さの弾が前にも出ていればその次に出た弾の速さ。なければ直前の弾の速さ。</summary>
    public float SpeedAfter => Last is { } l && NextSpeed.TryGetValue(Key(l), out float s) ? s : LastSpeed;

    /// <summary>次の弾の向きの予測。</summary>
    /// <param name="way">
    /// 0 = 直前の弾と同じ
    /// 1 = 直前の2発の差をもう1回足す
    /// 2 = 2つ前と4つ前の弾の差を2つ前の弾に足す
    /// 3 = 前に直前の弾と同じ向きの弾が出たときの次の弾と同じ
    /// 4 = 直前の弾の上下を逆にした向き。5 = 直前の弾の左右を逆にした向き
    /// 6 = 2つ前の弾と同じ
    /// </param>
    public float AngleGuess(int way) => way switch
    {
        0 => LastAngle,
        1 => Angles.Count < 2 ? 0 : Trig.Wrap(2.0 * Angles[^1] - Angles[^2]),
        2 => Angles.Count < 4 ? 0 : Trig.Wrap(2.0 * Angles[^2] - Angles[^4]),
        3 => Last is { } l && NextAngle.TryGetValue(BitConverter.SingleToUInt32Bits(l.Angle), out float a) ? a : LastAngle,
        4 => Trig.Wrap(-(double)LastAngle),
        5 => Trig.Wrap(Math.PI - LastAngle),
        6 => Angles.Count < 2 ? 0 : Angles[^2],
        _ => 0,
    };

    /// <summary>出た弾を記録に加える。<paramref name="like"/>番目のコピー元はこの弾で置き換える。</summary>
    public void Learn(Bullet f, int like)
    {
        if (Last is { } l)
        {
            NextAngle[BitConverter.SingleToUInt32Bits(l.Angle)] = f.Angle;
            NextSpeed[Key(l)] = f.Speed;
        }
        Angles.Add(f.Angle);
        if (Angles.Count > 8) Angles.RemoveAt(0);
        if (like < Likes) Recent.RemoveAt(like);
        Recent.Insert(0, f);
        if (Recent.Count > Likes) Recent.RemoveAt(Likes);
        Last = f;
    }

    /// <summary>値を一覧の先頭に移す。最近使った値ほど番号が小さくなって短く書ける。</summary>
    public static void ToFront(List<uint> list, uint v)
    {
        int i = list.IndexOf(v);
        if (i >= 0) list.RemoveAt(i);
        else if (list.Count >= 512) list.RemoveAt(list.Count - 1);
        list.Insert(0, v);
    }
}

/// <summary>弾が出たときの位置・向き・速さの書き方。書き込みでは<see cref="BulletPlanner"/>が決める。読み取りでは空の値から始めてblobから読んだ値を入れる。</summary>
internal struct BulletPlan
{
    // Fitted = 式で動かす。Starts = 出たときから動きが変わっている（中身はStart）。Waited = 出たtickにはまだ動いていない。Gift = おくりものの弾。Slow = 落ち始めの速さが0.93倍
    public bool Fitted, Starts, Waited, Gift, Slow;
    public int Sway, SwayAge;   // 0 = 横に揺れない。1・2 = 揺れ方の番号 + 1
    // Land = おくりものの弾が落ち始めるときの乱数の位置
    // Depth = 落ち始めの書き方。0 = 向きと速さを書く。1 = Landと元の速さの番号From。2 = Landと元の速さBase。Nudge = 元の速さの末尾の桁のずれ
    // ExSlot = 撃ったExの添字。Clone = 元になった弾の枠 + 1（0 = なし）。CloneBy = 元になった弾の速さに足す量
    public int Land, From, Depth, Nudge, ExSlot, Clone;
    public float CloneBy;
    public Turning Start;
    // Like = コピー元の番号。Center = 発射位置の決め方（Placeのway）。CenterState = 行き先を決める乱数の位置
    // SpeedWay・AngleWay = 速さと向きの決め方（Aimを参照）。SpeedIndex = 前に使った値の番号。State = 速さと向きを決める乱数の位置
    public int Like, Center, CenterState, SpeedWay, SpeedIndex, State, AngleWay;
    public float Speed, Base, Angle;
}

/// <summary>1サイドの弾（または敵）の枠と予測に使うこれまでの記録。</summary>
/// <param name="number">0 = 1P。1 = 2P。</param>
/// <param name="x">枠ごとのxの列の番号。y・種類・状態も同じ並び。</param>
internal sealed class BulletSide(int number, int[] x, int[] y, int[] kind, int[] state)
{
    public readonly int Number = number;
    public readonly int[] X = x, Y = y, Kind = kind, State = state;
    public readonly Bullet?[] Bullets = new Bullet?[x.Length];
    public byte[][]? Events;   // 敵のときだけ使う。枠ごと・tickごとのイベント（SlotEventsの番号）
    public readonly Dictionary<uint, BulletBook> Books = [];
    // 消えた弾の速さ。相手サイドに出るおくりものの弾の元の速さの候補になる
    public readonly List<(int Tick, float Speed, uint Sprite)> Dead = [];
    // 消滅の演出が始まった位置。近くの弾が消えるかの予測に使う
    public readonly List<(int Tick, float X, float Y)> Fades = [];
    public readonly List<(int Tick, int Slot, uint X, uint Y)> Ghosts = [];   // 消えた物のこのtickも動いたとして求めた位置
    // Low・High = 次に弾が出ると予測する枠の添字。Lowは直前に175未満の枠に出た弾の次、Highは175以上の枠に出た弾の次
    // 添字は枠の番号ではなく、使っている弾の枠だけを詰めた並びの番号。境目の175はゲームの弾幕系の枠の上限から借りた値なので、詰めた並びでは境目がずれることがある
    // 予測が外れても圧縮が悪くなるだけで、復元は正しい
    // PausedAt = このtickに弾が止まるか動き出すかしたらそのtick。なければ-1
    public int Low, High = 175, LastTick = -9, LastBorn = -1, PausedAt = -1;
    // PauseOn = 弾が止まっているか。Slow = 直前のおくりものの弾の速さが0.93倍だったか
    public bool PauseOn, Slow;
    public int Flying;   // このtickに飛んでいた弾のうち式で動かしているものの数
    // ゲームが止まっていなかったtickの一覧
    public readonly List<int> Live = [];
    public (uint Kind, uint State) LastKind;
    public Bullet? LastBullet;
    public double AimX, AimY = 400;   // 青い弾の向きから推定した自機の位置
}

/// <summary>弾の枠の列（x・y・種類・状態）をまとめてtickの順に読み書きする。敵の枠にも使う。</summary>
/// <remarks>
/// 1. 弾が出たtickに発射位置・向き・速さを書く
/// 2. その後はゲームと同じ式で動かして次のtickの値を予測する。当たれば「当たり」とだけ書く
/// 3. 外れたら理由（<see cref="Sign"/>）を書いて予測し直す
/// 式で表せない弾は<see cref="PositionPredictor"/>で予測して差を書く。
/// 書き込みと読み取りが同じ計算をしないと元に戻せない。式・確率の選び方・読み書きの順番を変えるときは<see cref="ColumnCodec.Encoding"/>の名前も変える。
/// </remarks>
/// <param name="enemies">サイドと敵の枠ごとのxとyの列の番号。なければ-1。</param>
/// <param name="exes">Exのxとyの列の番号。</param>
/// <param name="trail">tickごとの乱数の位置。敵の処理で分かった位置を弾の処理で使う。</param>
internal sealed class BulletCoder(uint[][] columns, int ticks, (int X, int Y)[][] enemies, (int X, int Y)[] exes, int[] trail)
{
    /// <summary>予測が外れた理由。番号をblobに書くので並びを変えない。</summary>
    /// <remarks>
    /// <c>Miss</c> = 位置だけがずれた。<c>Gone</c> = 消えた。<c>Reborn</c> = 消えて同じ枠に別の弾が出た
    /// <c>State</c> = 状態か種類が変わった。<c>Pause</c> = 止まったか動き出した
    /// <c>Program</c> = 加速や回転を始めた。<c>Turn</c> = 向きと速さが変わった
    /// <c>Alone</c> = コピー元と違う動きになった。<c>Leave</c> = 式で表せなくなった
    /// <c>SpawnEnd</c> = 出現演出が終わった。<c>SpawnWait</c> = 出現演出がまだ続く
    /// <c>FlipX</c> = 左右の端で跳ね返った。<c>FlipY</c> = 上下の端で跳ね返った
    /// <c>Sway</c> = 幽霊の横揺れが始まった
    /// </remarks>
    internal enum Sign { Miss, Gone, Reborn, State, Pause, Program, Turn, Alone, Leave, SpawnEnd, SpawnWait, FlipX, FlipY, Sway }

    // 確率の表。用途ごとに使う場所を分ける。名前がAtで終わる定数は_bitsの位置。Sixで終わる定数は_sixの組の番号
    private readonly BitModels _bits = new(4096), _six = new(64 * 80);
    // 前に使った値の一覧。最近使ったものが先頭。_programsは毎tickの加速と回転。_turnsは変える角度と新しい速さ
    private readonly List<(uint Kind, uint State)> _kinds = [];
    private readonly List<(uint Speed, uint Angle)> _programs = [(0, 0)];
    private readonly List<(uint Turn, uint Speed)> _turns = [];
    // 出現演出の長さの予測（tick）。添字はMotion.Spawn。違う長さで終わったらその長さに直す
    private readonly int[] _spawnTicks = [0, 9, 15, 15];
    private int _lastState;

    private const int BirthAt = 0, SameKindAt = 16, FittedAt = 24, LikeAt = 32, CenterAt = 600, ExactAt = 740, SpeedAt = 160, AngleAt = 256, NegativeAt = 400, WaitedAt = 440, GiftAt = 480, SlowAt = 484, ClampAt = 487, DepthAt = 488, FollowAt = 2000, StartAt = 404,
        SignAt = 800, HitAt = 1200, YAt = 3000, LeaveAt = 2100;
    private const int KindSix = 0, IndexSix = 1, SpeedSix = 2, AngleSix = 3, StateSix = 12, ProgramSix = 13, BaseSix = 14, TurnSix = 15, PickSix = 64, FlagSix = 65, LookSix = 66, AgainSix = 68,
        PlaceSix = 16, NearSix = 20, MissSix = 24;

    // ------------------------------------------------------------------ 数値の読み書き

    /// <summary><paramref name="bits"/>ビットの値を上の桁から1ビットずつ確率を使って読み書きする。</summary>
    private int Tree<T>(ref T c, int at, int bits, int value) where T : IBlobCoder, allows ref struct
    {
        int node = 1;
        for (int b = bits - 1; b >= 0; b--) node = node << 1 | (c.Bit(ref _bits[at + node], (value >> b & 1) != 0) ? 1 : 0);
        return node - (1 << bits);
    }

    /// <summary>値をビット数と残りのビットに分けて読み書きする。小さい値ほど短くなる。</summary>
    private uint Number<T>(ref T c, int six, uint value) where T : IBlobCoder, allows ref struct
    {
        int length = c.Six(_six, six * 64, ColumnCodec.BitLength(value));
        if (length > 32) throw new InvalidDataException("弾の数が長すぎます");
        return length < 2 ? (uint)length : 1u << (length - 1) | c.Raw(value & ((1u << (length - 1)) - 1), length - 1);
    }

    /// <summary>予測との差を読み書きして値を返す。</summary>
    private uint Near<T>(ref T c, int six, uint value, uint guess) where T : IBlobCoder, allows ref struct =>
        ColumnCodec.Restore(Number(ref c, six, ColumnCodec.MissOf(value, guess)), guess);

    private float Near<T>(ref T c, int six, float value, float guess) where T : IBlobCoder, allows ref struct =>
        Float(Near(ref c, six, BitConverter.SingleToUInt32Bits(value), BitConverter.SingleToUInt32Bits(guess)));

    private static uint At(List<uint> list, uint index) =>
        index < list.Count ? list[(int)index] : throw new InvalidDataException("弾の表の外を指しています");

    // ------------------------------------------------------------------ tickごとの処理

    /// <summary>全部の枠の全tickを読み書きする。</summary>
    /// <param name="plan">書き込みで弾の動きを位置から逆算する。読み取りでは<c>null</c>。</param>
    public void Run<T>(ref T c, List<BulletSide> sides, BulletPlanner? plan) where T : IBlobCoder, allows ref struct
    {
        for (int i = 0; i < _anchors.Length; i++) _anchors[i] = _sentLow[i] = int.MinValue;
        // 弾の処理では先に処理した敵の横揺れから分かった乱数の位置を使う
        if (sides.Count > 0 && sides[0].Events is null) trail.CopyTo(_anchors.AsSpan(Early));
        _other = [null, null];
        foreach (var side in sides) _other[1 - side.Number] = side;
        for (int t = 0; t < ticks; t++)
        {
            foreach (var side in sides) { _now = side; Tick(ref c, side, t, plan); }
            // 式で動く弾が飛んでいないサイドは止まっているか分からないのでもう片方のサイドに合わせる
            foreach (var side in sides) if (!(side.Flying > 0 || sides.Count < 2 ? side.PauseOn : sides[side == sides[0] ? 1 : 0].PauseOn)) side.Live.Add(t);
        }
    }

    private void Tick<T>(ref T c, BulletSide side, int t, BulletPlanner? plan) where T : IBlobCoder, allows ref struct
    {
        var bullets = side.Bullets;
        bool waitLow = false, waitHigh = false, bornNow = false;
        side.PausedAt = -1;
        side.Flying = 0;
        for (int s = 0; s < bullets.Length; s++)
        {
            _slot = s;
            // 弾は前に出た枠の次から数えて最初の空き枠に出ると予測する
            if (s == side.Low) waitLow = true;
            if (s == side.High) { waitHigh = true; waitLow = false; }
            uint[] x = columns[side.X[s]], y = columns[side.Y[s]], k = columns[side.Kind[s]], st = columns[side.State[s]];
            bool born = false;
            if (bullets[s] is { } bullet)
            {
                _event = 0;
                if (bullet.Fitted) side.Flying++;
                var end = Live(ref c, bullet, x, y, k, st, t, plan);
                if (side.Events is { } log) log[s][t] = end == Sign.Miss ? _event : (byte)SlotEvents.Gone;
                if (end == Sign.Miss) continue;
                bullets[s] = null;
                born = end == Sign.Reborn;
                if (!born) continue;
            }
            else
            {
                bool expected = waitLow || waitHigh;
                waitLow = waitHigh = false;
                int context = (expected ? 1 : 0) | (bornNow ? 2 : 0) | (side.LastTick == t - 1 ? 4 : 0);
                born = c.Bit(ref _bits[BirthAt + context], (x[t] | y[t] | k[t] | st[t]) != 0);
                if (side.Events is { } log) log[s][t] = (byte)(born ? SlotEvents.Born : SlotEvents.Empty);
                if (!born) continue;
            }
            bullets[s] = Birth(ref c, x, y, k, st, t, plan);
            if (s < 175) { side.Low = s + 1; } else side.High = s + 1;
            bornNow = true;
            side.LastTick = t;
        }
    }

    // このtickに敵に起きたイベント（SlotEventsの番号）
    private byte _event;

    // ------------------------------------------------------------------ 横揺れ

    /// <summary>tickごとの乱数の位置を入れる配列を作る。不明を表す<see cref="int.MinValue"/>で埋める。</summary>
    /// <remarks>乱数の位置とは65,536回で1周する乱数列の何番目まで進んだかを表す。1周した分も足す。</remarks>
    public static int[] Unknown(int ticks) { var a = new int[ticks]; Array.Fill(a, int.MinValue); return a; }

    // 横揺れの乱数の位置が最後に分かったtickとその位置
    private int _swayTick = -1, _swayAt;
    // 1tickに進む乱数の数の見積もり
    private double _swayRate = 60;

    // 横揺れは1体につき乱数を2つ使うので同じtickに揺れる次の敵の乱数は2つ先になる
    private int SwayGuess(int t) => _swayTick == t ? _swayAt + 2 : _swayTick < 0 ? 0 : _swayAt + (int)((t - _swayTick) * _swayRate);

    /// <summary>この横の動きになる乱数を予測に近い順に探して予測した位置からの差を返す。見つからなければ<c>null</c>。書き込みだけが使う。</summary>
    public int? FindSway(uint from, uint to, int t)
    {
        float a = Float(from), b = Float(to);
        if (!(Math.Abs((double)b - a) < 0.1001)) return null;
        int guess = SwayGuess(t);
        for (int n = 0; n < 65536; n++)
        {
            int off = (n & 1) == 0 ? n / 2 : -(n + 1) / 2;
            if ((float)((double)a + Sway.Move[(guess + off) & 0xFFFF]) == b) return off;
        }
        return null;
    }

    /// <summary>横揺れに使った乱数の位置を読み書きする。</summary>
    /// <param name="off"><see cref="FindSway"/>が返した差。読み取りでは使わない。</param>
    private int SwayAt<T>(ref T c, int t, int off) where T : IBlobCoder, allows ref struct
    {
        int guess = SwayGuess(t);
        int at = guess + (int)ColumnCodec.UnZigZag(Number(ref c, _swayTick == t ? SwaySix : SwaySix + 1, ColumnCodec.ZigZag((uint)off)));
        if (_swayTick >= 0 && _swayTick < t && t - _swayTick < 8) _swayRate += (Math.Clamp((double)(at - _swayAt) / (t - _swayTick), 2, 4000) - _swayRate) * 0.3;
        // 同じtickで最初に分かった位置をそのtickの乱数の位置として残す
        if (_swayTick != t) trail[t] = at;
        (_swayAt, _swayTick) = (at, t);
        return at & 0xFFFF;
    }

    private const int NudgeSix = 71, SwaySix = 69, SwayBit = 2500;

    private BulletSide _now = null!;
    private BulletSide?[] _other = [];

    // ------------------------------------------------------------------ おくりもの
    // 相手サイドへ送られて上から落ちてくる弾（白弾）。乱数の位置が2つ分かれば動きが決まる。
    // 送り出しの乱数: 行き先と届くまでの時間。落ち始めの乱数: 色・向き・速さ（青い弾の向きは自機の位置でも変わる）

    // 記録の最初のtickより前を扱うための余白。弾は届く最大160tick前に送り出される
    private const int Early = 170;

    // ゲームが止まっていなかったtickの一覧。止まっている間は弾が届くまでの時間も進まない
    private List<int> Lived => _now.Live;
    // ゲームが止まっていたtickを数えずにtよりagoだけ前のtickを返す
    private int Before(int t, int ago)
    {
        int at = Lived.Count - ago;
        return at >= 0 ? Lived[at] : (Lived.Count > 0 ? Lived[0] : t) + at;
    }
    private readonly int[] _anchors = new int[ticks + Early];   // tickごとの乱数の位置。分からないtickはint.MinValue
    // 送り出しがagoだけ前だった場合の乱数の位置の見積もり
    private readonly int[] _expected = new int[256];
    private int _lastAnchor = -1;
    // 1tickに進む乱数の数の見積もり
    private double _rate = 60;

    private int _landTick = -1, _land;

    // 落ち始めの乱数の位置を予測する。1発で乱数を6つ使うので同じtickに続けて落ち始めた弾の乱数は6つ先になる
    private int LandGuess(int t)
    {
        if (_landTick == t) return _land + 6;
        if (_guessTick == t) return _guess;
        (_guessTick, _away) = (t, 999);
        int left = t, right = t + 1;
        while (left >= -Early && _anchors[left + Early] == int.MinValue) left--;
        while (right < ticks && right < t + 200 && _anchors[right + Early] == int.MinValue) right++;
        bool before = left >= -Early, after = right < ticks && right < t + 200;
        if (before && after && _anchors[right + Early] > _anchors[left + Early]) _guess = _anchors[left + Early] + (int)((double)(_anchors[right + Early] - _anchors[left + Early]) * (t - left) / (right - left));
        else if (before) _guess = _anchors[left + Early] + (int)((t - left) * _rate);
        else _guess = after ? _anchors[right + Early] - (int)((right - t) * _rate) : 0;
        if (before) _away = t - left;
        if (after && right - t < _away) _away = right - t;
        return _guess;
    }

    // _away = 予測のもとにしたtickまでの離れ方。999 = 乱数の位置が分かっているtickが近くにない
    private int _guessTick = -1, _guess, _away = 999;

    /// <summary>落ち始めの乱数の位置が予測に近いか。もとにしたtickが離れているほど大きなずれを許す。</summary>
    public bool Close(int t, int land)
    {
        int off = Math.Abs((int)(short)(land - LandGuess(t)));
        return (_landTick == t || _away < 999) && off < 400 + (int)(_rate * 2 * (_landTick == t ? 0 : Math.Min(_away, 8)));
    }

    // 分かった乱数の位置を記録する。同じtickで何度も分かったら小さい方を残す
    private void Anchor(int t, int at)
    {
        ref int now = ref _anchors[t + Early];
        _guessTick = -1;
        if (now == int.MinValue || at < now) now = at;
        if (t > _lastAnchor) _lastAnchor = t;
    }

    // 送り出しがagoだけ前だった場合の乱数の位置を見積もって_expectedに入れる。位置が分かっているtickどうしを直線で結んで間を埋める
    private void Expect(int t, int now)
    {
        int right = t, rightAt = now, left = t - 1;
        double slope = _rate;
        bool open = true;
        for (int ago = 1; ago <= 160; ago++)
        {
            int u = Math.Max(-Early, Before(t, ago));
            if (open)
            {
                left = u;
                while (left >= -Early && (left >= ticks || _anchors[left + Early] == int.MinValue || _anchors[left + Early] > rightAt)) left--;
                if (left >= -Early) slope = (double)(rightAt - _anchors[left + Early]) / (right - left);
                open = false;
            }
            _expected[ago] = rightAt - (int)((right - u) * slope);
            if (ago <= 160) _when[ago] = u;
            if (u <= left && left >= -Early) (right, rightAt, open) = (left, _anchors[left + Early], true);
        }
    }

    /// <summary>送り出しの乱数の位置を探す。見積もりからのずれが<paramref name="off"/>で、届くまでの時間も合うものを候補として数える。</summary>
    /// <remarks>見つかった位置は<c>_foundAt</c>に、何tick前かは<c>_foundAgo</c>に入れる。</remarks>
    /// <param name="find">書き込みで探す乱数の位置（1周の中での番号）。読み取りでは-1。</param>
    /// <param name="index">読み取りで選ぶ候補の番号。</param>
    /// <returns>候補の番号。見つからなければ-1。</returns>
    private int Pick(int off, int find, int index)
    {
        for (int ago = 61, seen = 0; ago <= 160; ago++)
        {
            int at = _expected[ago] + off;
            if (Gift.Flight[at & 0xFFFF] != ago) continue;
            if (find >= 0 ? (at & 0xFFFF) == find : seen == index) { (_foundAt, _foundAgo) = (at, ago); return seen; }
            seen++;
        }
        return -1;
    }

    // 同じtickに送り出された弾の続きになる乱数の位置を探す。送り出しは1発で乱数を14使う。way 1 = 最後の弾の14後ろ。way 2 = 最初の弾の14前。ほかの引数と戻り値はPickと同じ
    private int Follow(int way, int find, int index)
    {
        for (int ago = 61, seen = 0; ago <= 160; ago++)
        {
            int u = _when[ago] + Early;
            if (u < 0 || _sentLow[u] == int.MinValue) continue;
            int at = way == 1 ? _sentHigh[u] + 14 : _sentLow[u] - 14;
            if (Gift.Flight[at & 0xFFFF] != ago) continue;
            if (find >= 0 ? (at & 0xFFFF) == find : seen == index) { (_foundAt, _foundAgo) = (at, ago); return seen; }
            seen++;
        }
        return -1;
    }

    // tickごとの送り出しの乱数の位置のうち最小と最大
    private readonly int[] _sentLow = new int[ticks + Early], _sentHigh = new int[ticks + Early];
    private int _follow;
    // 送り出しがagoだけ前だった場合のtick
    private readonly int[] _when = new int[256];
    private int _foundAt, _foundAgo;

    /// <summary>おくりものの弾の元の速さの候補。<paramref name="index"/>番目がなければ<c>null</c>。</summary>
    /// <remarks>
    /// 前半は送り出したtickに相手サイドで消えた弾の速さ。難易度は-1になる。
    /// 後半は難易度と内部ランクの式（<see cref="Gift.Order"/>）で求めた速さ。
    /// </remarks>
    /// <param name="sprite">弾の絵の番号。3（小弾）は落ち始めるときに変わった絵なので消えた弾の絵とは比べない。</param>
    public (float Speed, int Difficulty, int Rank)? Sources(int t, uint sprite, int index)
    {
        if (_sourceAt != (t, _foundAgo, _now.Number, sprite))
        {
            _sourceAt = (t, _foundAgo, _now.Number, sprite);
            _dead.Clear();
            int when = Before(t, _foundAgo);
            if (_other[_now.Number] is { } o)
                for (int i = o.Dead.Count - 1; i >= 0 && o.Dead[i].Tick >= when; i--)
                    if (o.Dead[i].Tick == when && (sprite == 3 || o.Dead[i].Sprite == sprite) && !_dead.Contains(o.Dead[i].Speed)) _dead.Add(o.Dead[i].Speed);
            // ゲームが止まっていた長さは1tickずれることがある。途中で止まったときは前後のtickに消えた弾も候補にする
            _late = _early = _dead.Count;
            if (when + _foundAgo < t && _other[_now.Number] is { } q)
            {
                Add(q, when + 1);
                _early = _dead.Count;
                Add(q, when - 1);
            }
            void Add(BulletSide q, int at)
            {
                for (int i = q.Dead.Count - 1; i >= 0 && q.Dead[i].Tick >= at; i--)
                    if (q.Dead[i].Tick == at && (sprite == 3 || q.Dead[i].Sprite == sprite) && !_dead.Contains(q.Dead[i].Speed)) _dead.Add(q.Dead[i].Speed);
            }
        }
        if (index < _dead.Count) return (_dead[index], -1, 0);
        var ranked = Gift.Order(_difficulty, _rank);
        return index - _dead.Count < ranked.Length ? ranked[index - _dead.Count] : null;
    }

    private readonly List<float> _dead = [];
    // _deadの_late番目からは停止が1tick短い場合の候補。_early番目からは1tick長い場合の候補
    private int _late, _early;

    // 最後の停止の長さを1tick伸ばすか縮める。16tick以上の間が空いた所を停止とみなす
    private void Resize(bool longer)
    {
        _sourceAt = (-1, 0, 0, 0);   // 候補の一覧は停止の長さで変わるので次に使うときに作り直す
        for (int i = Lived.Count - 1; i > 0; i--)
        {
            if (Lived[i] - Lived[i - 1] < 16) continue;
            if (longer) Lived.RemoveAt(i - 1); else Lived.Insert(i, Lived[i - 1] + 1);
            return;
        }
    }
    // _deadを作ったときの条件。同じ条件なら作り直さない
    private (int, int, int, uint) _sourceAt = (-1, 0, 0, 0);
    // 最後に当たった難易度と内部ランク。難易度の-1 = 不明
    private int _difficulty = -1, _rank = 22;

    /// <summary>送り出しの乱数の位置から届くまでの時間を決める。<see cref="Sources"/>より先に呼ぶ。書き込みだけが使う。</summary>
    public void Aimed(int target) => _foundAgo = Gift.Flight[target];

    /// <summary>横に揺れる物（敵）を処理しているか。</summary>
    public bool Sways => _now.Events is not null;
    public int LandGuessFor(int t) => LandGuess(t) & 0xFFFF;
    /// <summary>落ち始めの乱数の位置を予測するもとになるtickが近くにあるか。</summary>
    public bool Anchored(int t) { LandGuess(t); return _landTick == t || _away < 999; }
    public bool Slows => _now.Slow;
    /// <summary>(x, y)から自機への向き。自機の位置は推定した値を使う。</summary>
    public double AimAt(float x, float y) => Trig.Atan2(_now.AimY - y, _now.AimX - x);

    /// <summary>おくりものの弾の行き先・向き・速さを読み書きする。</summary>
    private void Gifted<T>(ref T c, Bullet f, in BulletPlan p, uint[] x, uint[] y, int t) where T : IBlobCoder, allows ref struct
    {
        uint sprite = f.Kind & 0xFFFF;
        int depth = Tree(ref c, DepthAt + (Anchored(t) ? 0 : 4) + (t < 160 ? 8 : 0), 2, p.Depth), land = 0;
        if (depth != 0)
        {
            int guess = LandGuess(t);
            land = guess + (int)ColumnCodec.UnZigZag(Number(ref c, StateSix, ColumnCodec.ZigZag((uint)(short)(p.Land - guess))));
        }
        Expect(t, depth != 0 ? land : LandGuess(t));
        if (depth == 2) Settle(t, land);
        // way: 0 = 送り出しの乱数の位置を見積もりからのずれで書く。1・2 = 同じtickに送り出された弾の続き（Follow）
        int way = 0, place = 0;
        if (p.Gift)
            for (way = 2; way > 0 && (place = Follow(way, p.CenterState, 0)) < 0; way--) ;
        way = _follow = Tree(ref c, FollowAt + _follow * 4, 2, way);
        if (way == 0)
        {
            int off = _expected[Gift.Flight[p.CenterState]];
            off = (int)ColumnCodec.UnZigZag(Number(ref c, BaseSix, ColumnCodec.ZigZag((uint)(short)(p.CenterState - off))));
            place = (int)Number(ref c, PickSix, (uint)Math.Max(0, p.Gift ? Pick(off, p.CenterState, 0) : 0));
            if (Pick(off, -1, place) < 0) throw new InvalidDataException("行き先の乱数が見つかりません");
        }
        else if (Follow(way, -1, (int)Number(ref c, PickSix + 3, (uint)Math.Max(0, place))) < 0) throw new InvalidDataException("行き先の乱数が見つかりません");
        // 分かった乱数の位置を記録して後から出る弾の予測に使う
        int sent = _when[_foundAgo] + Early;
        if (sent >= 0)
        {
            Anchor(_when[_foundAgo], _foundAt);
            if (_sentLow[sent] == int.MinValue) _sentLow[sent] = _sentHigh[sent] = _foundAt;
            else { _sentLow[sent] = Math.Min(_sentLow[sent], _foundAt); _sentHigh[sent] = Math.Max(_sentHigh[sent], _foundAt); }
        }
        (f.CenterX, f.CenterY) = Gift.Target(_foundAt & 0xFFFF);

        int state = land & 0xFFFF;
        if (depth != 1 && c.Bit(ref _bits[ClampAt], p.Speed == 0.8f)) f.Speed = 0.8f;
        else if (depth == 0) f.Speed = Near(ref c, SpeedSix, p.Speed, 2.5f);
        else
        {
            _now.Slow = c.Bit(ref _bits[SlowAt + (_now.Slow ? 1 : 0)], p.Slow);
            float from;
            if (depth == 1)
            {
                int index = (int)Number(ref c, IndexSix, (uint)p.From);
                (from, int difficulty, int rank) = Sources(t, sprite, index) ?? throw new InvalidDataException("元の速さがありません");
                if (index >= _late && index < _dead.Count) Resize(index >= _early);
                if (difficulty >= 0) (_difficulty, _rank) = (difficulty, rank);
                else from = Float(BitConverter.SingleToUInt32Bits(from) + ColumnCodec.UnZigZag(Number(ref c, NudgeSix, ColumnCodec.ZigZag((uint)p.Nudge))));
                if (sprite == 3 || Gift.IsPink(state) || Close(t, land)) Settle(t, land);
            }
            else from = Near(ref c, SpeedSix, p.Base, 2.5f);
            f.Speed = Gift.SpeedOf(state, from, sprite == 3, _now.Slow);
        }

        if (depth != 0 && sprite == 3) f.Angle = Gift.SmallAngle(state);
        else if (depth != 0 && f.Kind >> 16 == 3) f.Angle = Gift.PinkAngle(state);
        else
        {
            // 青い弾は自機の方向に乱数の揺れを足した向きに飛ぶ
            float noise = depth != 0 ? Gift.AimNoise(state) : 0;
            f.Angle = Near(ref c, AngleSix + (depth != 0 ? 7 : 8), p.Angle, (float)(AimAt(f.CenterX, f.CenterY) + noise));
            if (depth != 0)
            {
                // 揺れを除いた向きの直線の上に自機がいるはずなので推定した位置をその直線の上に移す
                var (sin, cos) = Trig.SinCos((double)f.Angle - noise);
                double side = (_now.AimX - f.CenterX) * sin - (_now.AimY - f.CenterY) * cos;
                _now.AimX -= side * sin;
                _now.AimY += side * cos;
            }
        }
        f.Now.Spawn = 2;
        f.Now.SpawnTicks = _spawnTicks[2];
        f.Now.Aim(f.Angle, f.Speed);
        uint gx = From(f.CenterX, f.Now.Vx, 2, true), gy = From(f.CenterY, f.Now.Vy, 2, true);
        if (c.Bit(ref _bits[ExactAt + 48 + depth], x[t] == gx && y[t] == gy)) (f.X, f.Y) = (gx, gy);
        else (f.X, f.Y) = (Near(ref c, NearSix, x[t], gx), Near(ref c, NearSix, y[t], gy));
        (x[t], y[t]) = (f.X, f.Y);
    }

    // 落ち始めの乱数の位置を記録して1tickに進む乱数の数も見積もり直す。位置が確実に分かったときだけ呼ぶ
    private void Settle(int t, int land)
    {
        if (_landTick >= 0 && t > _landTick)
        {
            double now = Math.Clamp((double)(land - _land) / (t - _landTick), 2, 4000);
            _rate += (now - _rate) * (_landings++ < 4 ? 0.5 : 0.2);
        }
        (_landTick, _land) = (t, land);
        Anchor(t, land);
    }

    private int _landings;

    /// <summary>消えた弾の速さを記録する。</summary>
    private void Died(Bullet f, int t)
    {
        if (f.Dead) return;
        f.Dead = true;
        if (!f.Fitted) return;
        // 位置から逆算した速さは末尾の桁がずれることがある。0.001刻みの値に近ければその値とみなす
        float speed = f.Now.Speed, round = (float)((int)((double)speed * 1000 + 0.5) / 1000.0);
        _now.Dead.Add((t, Math.Abs((double)speed - round) < 3e-6 ? round : speed, f.Kind & 0xFFFF));
    }

    /// <summary>枠に出た弾を読み書きする。</summary>
    private Bullet Birth<T>(ref T c, uint[] x, uint[] y, uint[] k, uint[] st, int t, BulletPlanner? plan) where T : IBlobCoder, allows ref struct
    {
        int same = _now.LastBorn == t ? 1 : 0;
        (uint Kind, uint State) key = (k[t], st[t]);
        if (c.Bit(ref _bits[SameKindAt + same], key == _now.LastKind)) key = _now.LastKind;
        else
        {
            int i = (int)Number(ref c, KindSix, (uint)(_kinds.IndexOf(key) + 1));
            if (i > _kinds.Count) throw new InvalidDataException("弾の種類の表の外を指しています");
            if (i > 0) { key = _kinds[i - 1]; _kinds.RemoveAt(i - 1); }
            else key = (c.Raw(key.Kind, 32), c.Raw(key.State, 32));
            _kinds.Insert(0, key);
        }
        _now.LastKind = key;
        (k[t], st[t]) = key;
        uint name = key.Kind << 5 ^ (key.State & 0xFF);
        if (!_now.Books.TryGetValue(name, out var book)) _now.Books[name] = book = new BulletBook();
        var f = new Bullet { Born = t, Kind = key.Kind, State = key.State };
        // 状態2〜4は出現演出。spawnは1〜3になる
        int spawn = (key.State & 7) is >= 2 and <= 4 and var low ? (int)low - 1 : 0;

        var p = plan?.Birth(book, x, y, k, st, t, spawn, _spawnTicks[spawn], StateGuess, _programs, this) ?? default;
        if (_now.Events is not null && c.Bit(ref _bits[SwayBit], p.Sway > 0))
        {
            (f.Fitted, f.Sway) = (true, c.Bit(ref _bits[SwayBit + 1], p.Sway == 2) ? 2 : 1);
            f.SwayAge = (int)c.Raw((uint)p.SwayAge, 7);
            var (px, py) = _now.LastBullet is { } o ? (o.X, o.Y) : (BirthPredictor.NoClue, BirthPredictor.NoClue);
            x[t] = f.X = Near(ref c, PlaceSix + same, x[t], px);
            y[t] = f.Y = Near(ref c, PlaceSix + same, y[t], py);
            (_now.LastBorn, _now.LastBullet, f.CenterX, f.CenterY) = (t, f, Float(f.X), Float(f.Y));
            return f;
        }
        f.Fitted = c.Bit(ref _bits[FittedAt + (spawn != 0 ? 1 : 0)], p.Fitted);
        // 弾源の番号3がおくりもの。出現演出は状態3
        bool gift = f.Fitted && spawn == 2 && (f.State >> 3 & 31) == 3 && c.Bit(ref _bits[GiftAt], p.Gift);
        if (gift) { _like = BulletBook.Likes; Gifted(ref c, f, p, x, y, t); }
        else
        {
            if (f.Fitted) Aim(ref c, f, book, ref p, spawn, same);
            Place(ref c, f, book, p, spawn, same, x, y, t);
        }
        if (f.Fitted) book.Learn(f, _like);
        _now.LastBorn = t;
        _now.LastBullet = f;
        f.Px.Born(f.X);
        f.Py.Born(f.Y);
        return f;
    }

    /// <summary>出現したtickの位置が発射位置から速度の何倍進んだ所か。引数は<see cref="From"/>と同じ。</summary>
    public static double Back(int spawn, bool waited) => spawn == 0 ? waited ? 0 : 1 : waited ? -4 : (double)Motion.SlowOf(spawn) - 4;

    public Bullet? LastBullet => _now.LastBullet;
    private int _like;
    private int StateGuess => _lastState;

    /// <summary>弾の動きの変化・速さ・向きを読み書きする。</summary>
    private void Aim<T>(ref T c, Bullet f, BulletBook book, ref BulletPlan p, int spawn, int same) where T : IBlobCoder, allows ref struct
    {
        _like = p.Like = Tree(ref c, LikeAt + same * 16 + (spawn != 0 ? 32 : 0), 3, p.Like);
        if (p.Like < BulletBook.Likes) f.Like = p.Like < book.Recent.Count ? book.Recent[p.Like].Log : throw new InvalidDataException("コピー元の弾がありません");

        if (p.Like == BulletBook.Likes && c.Bit(ref _bits[StartAt + same], p.Starts))
        {
            f.Log.Add(Program(ref c, 1, p.Start.P, p.Start.Q));
            f.Now.Apply(f.Log[0]);
        }

        // 飛んでいる弾から出た弾（映姫の卒塔婆弾など）。向きは元の弾と同じ。速さは元の弾に決まった量を足した値
        if (spawn == 0 && c.Bit(ref _bits[CloneAt + (int)(f.State >> 3 & 31)], p.Clone > 0))
        {
            // 元の弾は前に使った元の弾の位置に近い順の番号で書く
            int rank = (int)Number(ref c, CloneSix, (uint)(p.Clone > 0 ? RankOf(p.Clone - 1, -1) : 0)), from = RankOf(-1, rank);
            p.Clone = from + 1;
            var (_, _, angle, speed) = CloneOf(from);
            float by = Near(ref c, CloneSix + 1, p.CloneBy, _cloneBy);
            (_cloneBy, f.Speed, f.Angle) = (by, (float)((double)speed + by), angle);
            f.Now.Aim(f.Angle, f.Speed);
            BulletBook.ToFront(book.Speeds, BitConverter.SingleToUInt32Bits(f.Speed));
            return;
        }
        int context = (f.State >> 3 & 31) == 3 && spawn == 2 ? 2 : same;
        p.SpeedWay = Tree(ref c, SpeedAt + context * 8, 3, p.SpeedWay);
        if (p.SpeedWay >= 4)
        {
            p.State = _lastState + (int)ColumnCodec.UnZigZag(Number(ref c, StateSix, ColumnCodec.ZigZag((uint)(short)(p.State - _lastState)))) & 0xFFFF;
            _lastState = p.State;
        }
        // 0 = 直前の弾と同じ。1 = BulletBook.SpeedAfter。2 = 前に使った速さの番号。3 = 直前の弾との差。4・5 = 元の速さに乱数の揺れを足す（元の速さは4が前に使った値の番号、5が直前の弾との差）
        switch (p.SpeedWay)
        {
            case 0: f.Speed = book.LastSpeed; break;
            case 1: f.Speed = book.SpeedAfter; break;
            case 2: f.Speed = Float(At(book.Speeds, Number(ref c, IndexSix, (uint)p.SpeedIndex))); break;
            case 3: f.Speed = Near(ref c, SpeedSix, p.Speed, book.LastSpeed); break;
            case 4 or 5:
                p.Base = p.SpeedWay == 4 ? Float(At(book.Bases, Number(ref c, BaseSix, (uint)p.SpeedIndex))) : Near(ref c, SpeedSix, p.Base, book.LastSpeed);
                BulletBook.ToFront(book.Bases, BitConverter.SingleToUInt32Bits(p.Base));
                f.Speed = (float)((double)Gift.SpeedNoise(p.State) + p.Base);
                break;
            default: throw new InvalidDataException("知らない速さの決め方です");
        }
        BulletBook.ToFront(book.Speeds, BitConverter.SingleToUInt32Bits(f.Speed));

        // 0〜6 = BulletBook.AngleGuessの予測との差。7 = 乱数で決まるピンクの弾の向き
        p.AngleWay = Tree(ref c, AngleAt + context * 8, 3, p.AngleWay);
        f.Angle = p.AngleWay == 7 && p.SpeedWay >= 4 ? Gift.PinkAngle(p.State)
            : p.AngleWay == 7 ? throw new InvalidDataException("知らない向きの決め方です")
            : Near(ref c, AngleSix + p.AngleWay, p.Angle, book.AngleGuess(p.AngleWay));
        f.Now.Spawn = spawn;
        f.Now.SpawnTicks = _spawnTicks[spawn];
        f.Now.Aim(f.Angle, f.Speed);
    }

    /// <summary>発射位置から出現したtickの位置を求める。</summary>
    /// <remarks>出現演出のある弾は発射位置から速度の4倍だけ手前に置かれる（<c>0x00413041</c>）。</remarks>
    /// <param name="waited">出たtickにまだ動いていないか。ゲームが弾を動かす処理より前に出た弾はそのtickのうちに1回動くので<c>false</c>。</param>
    public static uint From(float origin, float v, int spawn, bool waited)
    {
        float p = spawn == 0 ? origin : (float)((double)origin - (float)((double)v * 4));
        if (!waited) p = (float)((double)p + (float)((double)v * Motion.SlowOf(spawn)));
        return BitConverter.SingleToUInt32Bits(p);
    }

    private const int CloneAt = 2520, CloneExact = 2560, CloneSix = 72, ExSix = 74;
    // 前に使った元の弾の位置と速さに足した量
    private float _cloneBy = 1, _cloneX, _cloneY;
    // _slot = いま処理している枠
    private int _slot, _lastEx;

    /// <summary>飛んでいる弾のこのtickに動いた後の位置・向き・速さ。</summary>
    public (uint X, uint Y, float Angle, float Speed) CloneOf(int slot)
    {
        var q = _now.Bullets[slot] ?? throw new InvalidDataException("元の弾がありません");
        // 前の番号の枠はこのtickの処理が済んでいるのでそのまま使う。後の番号の枠は1tick進めて求める
        if (slot < _slot || q.Paused) return (q.X, q.Y, q.Now.Angle, q.Now.Speed);
        var m = q.Now;
        m.Step(q.Like, (q.State & 7) == 5);
        return (Motion.Moved(q.X, m.Ax, m.Bx), Motion.Moved(q.Y, m.Ay, m.By), m.Angle, m.Speed);
    }

    private bool CanClone(int s) => s != _slot && _now.Bullets[s] is { Fitted: true, Sway: 0 };

    /// <summary>同じ位置を同じ向きに飛んでいる弾の枠を、<paramref name="after"/>の次の枠から探す。なければ-1。書き込みだけが使う。</summary>
    public int FindClone(uint x, uint y, float angle, double tol, int after)
    {
        float fx = Float(x), fy = Float(y);
        for (int s = after + 1; s < _now.Bullets.Length; s++)
        {
            if (!CanClone(s) || Math.Abs(Float(_now.Bullets[s]!.X) - fx) > 20 || Math.Abs(Float(_now.Bullets[s]!.Y) - fy) > 20) continue;
            var o = CloneOf(s);
            if (Math.Abs((double)Float(o.X) - fx) < 2e-4 && Math.Abs((double)Float(o.Y) - fy) < 2e-4 && Math.Abs(Math.IEEERemainder((double)o.Angle - angle, 2 * Math.PI)) < tol + 1e-5) return s;
        }
        return -1;
    }

    // slotが0以上ならその弾が近い順の何番目かを返す。負ならrank番目に近い弾の枠を返す。距離は前に使った元の弾の位置から測る
    private int RankOf(int slot, int rank)
    {
        var order = new List<(double Far, int Slot)>();
        for (int s = 0; s < _now.Bullets.Length; s++)
            if (CanClone(s)) { double dx = (double)Float(_now.Bullets[s]!.X) - _cloneX, dy = (double)Float(_now.Bullets[s]!.Y) - _cloneY; order.Add((dx * dx + dy * dy, s)); }
        order.Sort();
        if (slot >= 0) return order.FindIndex(o => o.Slot == slot);
        return rank < order.Count ? order[rank].Slot : throw new InvalidDataException("元の弾がありません");
    }

    // Exのagoだけ前のtickの座標。Exがないか記録の最初より前ならnull
    private (float X, float Y)? ExOn(int i, int t, int ago)
    {
        if (i < 0 || i >= exes.Length || t < ago) return null;
        var (cx, cy) = (columns[exes[i].X], columns[exes[i].Y]);
        return (Float(cx.Length == 1 ? cx[0] : cx[t - ago]), Float(cy.Length == 1 ? cy[0] : cy[t - ago]));
    }

    /// <summary>この位置に出る弾を撃てるExを探す。書き込みだけが使う。</summary>
    public (float X, float Y)? FindEx(uint x, uint y, float vx, float vy, int spawn, bool waited, int t, int ago, out int slot)
    {
        for (slot = 0; slot < exes.Length; slot++)
            if (ExOn(slot, t, ago) is { } o && (o.X != 0 || o.Y != 0) && Math.Abs((double)Float(From(o.X, vx, spawn, waited)) - Float(x)) < 2e-4 && Math.Abs((double)Float(From(o.Y, vy, spawn, waited)) - Float(y)) < 2e-4) return o;
        slot = 0;
        return null;
    }
    /// <summary>弾を撃った敵の<paramref name="ago"/> tick前の位置。分からなければ<c>null</c>。</summary>
    /// <param name="state">弾の状態。bit8〜15が撃った敵の枠 + 1。</param>
    public (float X, float Y)? Shooter(uint state, int t, int ago)
    {
        int e = (int)(state >> 8 & 0xFF) - 1;
        if (e < 0 || t < ago || enemies[_now.Number][e] is not (>= 0 and var ex, var ey) || columns[ex] is null || columns[ey] is null) return null;
        return (Float(Of(columns[ex], t - ago)), Float(Of(columns[ey], t - ago)));

        // 値が変わらない列は読み取りのときは要素が1つしかない
        static uint Of(uint[] c, int t) => c.Length == 1 ? c[0] : c[t];
    }

    /// <summary>弾が出たtickの位置を読み書きして発射位置を決める。</summary>
    private void Place<T>(ref T c, Bullet f, BulletBook book, BulletPlan p, int spawn, int same, uint[] x, uint[] y, int t) where T : IBlobCoder, allows ref struct
    {
        int site = (int)(f.State >> 3 & 31);
        if (!f.Fitted)
        {
            var (px, py) = _now.LastBullet is { } o ? (o.X, o.Y) : (BirthPredictor.NoClue, BirthPredictor.NoClue);
            x[t] = f.X = Near(ref c, PlaceSix + same, x[t], px);
            y[t] = f.Y = Near(ref c, PlaceSix + same, y[t], py);
        }
        else if (p.Clone > 0)
        {
            var o = CloneOf(p.Clone - 1);
            if (c.Bit(ref _bits[CloneExact], x[t] == o.X && y[t] == o.Y)) (f.X, f.Y) = (o.X, o.Y);
            else (f.X, f.Y) = (Near(ref c, NearSix, x[t], o.X), Near(ref c, NearSix, y[t], o.Y));
            (x[t], y[t]) = (f.X, f.Y);
            (f.CenterX, f.CenterY) = (_cloneX, _cloneY) = (Float(f.X), Float(f.Y));
        }
        else
        {
            bool waited = c.Bit(ref _bits[WaitedAt + site], p.Waited);
            double back = Back(spawn, waited);
            // 発射位置の決め方
            // 0 = 位置を直前の弾の発射位置との差で書く。1 = 同じ種類の直前の弾と同じ。2 = 乱数の行き先。3 = 直前の弾と同じ
            // 4・5 = 撃った敵の位置（このtick・1tick前）。6・7 = Exの位置（このtick・1tick前）
            int way = Tree(ref c, CenterAt + (_lastWay[site] + same * 8) * 8, 3, p.Center);
            _lastWay[site] = way;
            if (way == 2) p.CenterState = (int)c.Raw((uint)p.CenterState, 16);
            if (way >= 6) _lastEx = p.ExSlot = _lastEx + (int)ColumnCodec.UnZigZag(Number(ref c, ExSix, ColumnCodec.ZigZag((uint)(p.ExSlot - _lastEx))));
            var from = way switch
            {
                1 => book.Last is { } l ? (l.CenterX, l.CenterY) : throw new InvalidDataException("同じ種類の弾がまだありません"),
                2 => Gift.Target(p.CenterState),
                3 => _now.LastBullet is { } l ? (l.CenterX, l.CenterY) : throw new InvalidDataException("直前の弾がありません"),
                6 or 7 => ExOn(p.ExSlot, t, way - 6) ?? throw new InvalidDataException("Exの座標がありません"),
                4 or 5 => Shooter(f.State, t, way - 4) ?? throw new InvalidDataException("撃った敵の座標がありません"),
                _ => (0f, 0f),
            };
            if (way != 0)
            {
                (f.CenterX, f.CenterY) = from;
                uint gx = From(from.Item1, f.Now.Vx, spawn, waited), gy = From(from.Item2, f.Now.Vy, spawn, waited);
                bool exact = c.Bit(ref _bits[ExactAt + way * 4 + (_lastExact ? 1 : 0)], x[t] == gx && y[t] == gy);
                _lastExact = exact;
                if (exact) (f.X, f.Y) = (gx, gy);
                else (f.X, f.Y) = (Near(ref c, NearSix, x[t], gx), Near(ref c, NearSix, y[t], gy));
            }
            else
            {
                uint gx = _now.LastBullet is { } q ? BitConverter.SingleToUInt32Bits(q.CenterX) : BirthPredictor.NoClue, gy = _now.LastBullet is { } r ? BitConverter.SingleToUInt32Bits(r.CenterY) : BirthPredictor.NoClue;
                f.X = Near(ref c, PlaceSix + same, x[t], gx);
                f.Y = Near(ref c, PlaceSix + same, y[t], gy);
                (f.CenterX, f.CenterY) = ((float)(Float(f.X) - back * f.Now.Vx), (float)(Float(f.Y) - back * f.Now.Vy));
            }
            (x[t], y[t]) = (f.X, f.Y);
        }
        if (!f.Fitted) (f.CenterX, f.CenterY) = (Float(f.X), Float(f.Y));
    }

    private bool _lastExact;
    // 弾源の番号ごとの前の弾の発射位置の決め方
    private readonly int[] _lastWay = new int[32];

    /// <summary>毎tickの加速と回転を読み書きする。前に使った組み合わせなら番号だけを書く。</summary>
    private Turning Program<T>(ref T c, int age, float gain, float turn) where T : IBlobCoder, allows ref struct
    {
        bool negative = c.Bit(ref _bits[NegativeAt], turn < 0);
        var key = (BitConverter.SingleToUInt32Bits(gain), BitConverter.SingleToUInt32Bits(Math.Abs(turn)));
        int i = (int)Number(ref c, ProgramSix, (uint)(_programs.IndexOf(key) + 1));
        if (i > _programs.Count) throw new InvalidDataException("動きの表の外を指しています");
        if (i > 0) { key = _programs[i - 1]; _programs.RemoveAt(i - 1); }
        else key = (c.Raw(key.Item1, 32), c.Raw(key.Item2, 32));
        _programs.Insert(0, key);
        return new Turning(age, false, Float(key.Item1), negative ? -Float(key.Item2) : Float(key.Item2));
    }

    // ------------------------------------------------------------------ 出現した後の動き

    /// <summary>枠にある弾の1tick分を読み書きする。</summary>
    /// <returns><see cref="Sign.Miss"/> = 飛び続けている。<see cref="Sign.Gone"/> = 消えた。<see cref="Sign.Reborn"/> = 消えて別の弾が出た。</returns>
    private Sign Live<T>(ref T c, Bullet f, uint[] x, uint[] y, uint[] k, uint[] st, int t, BulletPlanner? plan) where T : IBlobCoder, allows ref struct
    {
        // 時止めでは1サイドの弾が同時に止まる。先に処理した弾がこのtickに止まるか動き出すかしていればこの弾も同じとみなす
        if (_now.PausedAt == t && f.Fitted) f.Paused = _now.PauseOn;
        var before = f.Now;
        uint state = f.State, change = 0;
        // 予測が外れるたびに理由を1つ読み書きして予測し直す。1tickに変化がいくつも重なることがある
        for (int round = 0; ; round++)
        {
            if (round > 12) throw new InvalidDataException("弾のイベントが多すぎます");
            uint gx = f.X, gy = f.Y, gs = state;
            if (!f.Fitted) (gx, gy) = (f.Px.Guess(), f.Py.Guess());
            else if (f.Sway > 0 && !f.Paused) gy = Motion.Moved(f.Y, Sway.Rise(f.Sway - 1, f.SwayAge), 0);
            else if (!f.Paused)
            {
                f.Now = before;
                f.Now.Step(f.Like, (f.State & 7) == 5);
                (gx, gy) = (Motion.Moved(f.X, f.Now.Ax, f.Now.Bx), Motion.Moved(f.Y, f.Now.Ay, f.Now.By));
                if (before.Spawn != 0 && f.Now.Spawn == 0) gs = gs & ~7u | 1;
            }
            gs ^= change;
            int context = (((f.Recent & 15) * 2 + (f.Fitted ? 1 : 0)) * 4 + Math.Min(round, 3)) * 2 + (f.Paused ? 1 : 0);
            uint look = f.Kind;
            bool leaving = round == 0 && Leaves(f, gx, gy, t);
            if (leaving) { (gx, gy, gs, look) = (0, 0, 0, 0); context = LeaveAt - HitAt; }
            else if (round == 0 && (f.State & 7) != 5) context += Danger(gx, gy, f.Kind, t) * 256;
            if (f.Sway > 0 && !f.Paused && !leaving)
            {
                int? off = plan is not null && y[t] == gy && st[t] == gs ? FindSway(f.X, x[t], t) : null;
                if (c.Bit(ref _bits[SwayBit + 2 + (f.Recent & 1)], off is not null))
                {
                    gx = Motion.Moved(f.X, Sway.Move[SwayAt(ref c, t, off ?? 0)], 0);
                    if (f.SwayAge < 120) f.SwayAge++;
                    Keep(f, x, y, k, st, t, gx, gy, f.Kind, gs, -1);
                    f.Recent <<= 1;
                    return Sign.Miss;
                }
            }
            bool hit = (f.Sway == 0 || f.Paused || leaving) && c.Bit(ref _bits[HitAt + context], x[t] == gx && y[t] == gy && k[t] == look && st[t] == gs);
            if (hit && leaving) { (x[t], y[t], k[t], st[t]) = (0, 0, 0, 0); Died(f, t); return Sign.Gone; }
            if (hit) { Keep(f, x, y, k, st, t, gx, gy, f.Kind, gs, -1); f.Recent <<= 1; return Sign.Miss; }
            if (leaving)
            {
                // 消えると予測した弾が残っていた。消える位置の見積もりを直して残る弾として予測し直す
                Stay(f, t);
                (f.Now, round) = (before, -1);
                continue;
            }

            f.Now = before;
            var e = plan?.Next(f, x, y, k, st, t, gx, gy, gs, _programs, _turns, this) ?? default;
            int at = (f.State & 7) != 5 && round == 0 && Danger(gx, gy, f.Kind, t) is > 0 and var near ? SignAt + 128 + near * 16 + (f.Fitted ? 64 : 0) : SignAt + ((f.Fitted ? 1 : 0) * 4 + (round > 0 ? 2 : 0) + (f.Recent & 1)) * 16;
            var sign = (Sign)Tree(ref c, at, 4, (int)e.Sign);
            // 敵のイベントはほかの列の確率を選ぶために使う。残差のビット数は調べず、理由ごとに決まった番号にする
            _event = (byte)(sign is Sign.Miss ? 4 : sign is Sign.Pause ? SlotEvents.FirstWay : sign is Sign.Sway ? 20 : 10);
            switch (sign)
            {
                case Sign.Gone: _now.Ghosts.Add((t, _slot, gx, gy)); Learn(f, gx, gy); Died(f, t); return Sign.Gone;
                case Sign.Reborn: _now.Ghosts.Add((t, _slot, gx, gy)); Learn(f, gx, gy); Died(f, t); return Sign.Reborn;
                case Sign.Miss:
                    int six = MissSix + (f.Fitted ? 0 : 8 + Math.Min(t - f.Born, 4) * 2) + (f.Recent & 1);
                    uint mx = Number(ref c, six, ColumnCodec.MissOf(x[t], gx));
                    uint vx = ColumnCodec.Restore(mx, gx), vy = ColumnCodec.Restore(Number(ref c, six + (mx == 0 ? 20 : 0), ColumnCodec.MissOf(y[t], gy)), gy);
                    if (f.Fitted && f.Sway > 0 && !f.Paused) { if (f.SwayAge < 120) f.SwayAge++; }
                    else if (f.Fitted && !f.Paused) f.Now.Step(f.Like, (f.State & 7) == 5);
                    Keep(f, x, y, k, st, t, vx, vy, f.Kind, gs, -1);
                    f.Recent = f.Recent << 1 | 1;
                    return Sign.Miss;
                case Sign.State:
                    uint turned = Number(ref c, FlagSix, (gs ^ st[t]) & 7) & 7;
                    change ^= turned;
                    f.Kind = Near(ref c, LookSix, k[t], f.Kind);
                    if (((gs ^ turned) & 7) == 5) { Died(f, t); _now.Fades.Add((t, Float(gx), Float(gy))); }
                    break;
                case Sign.Pause:
                    f.Paused = !f.Paused;
                    if (f.Fitted) (_now.PausedAt, _now.PauseOn) = (t, f.Paused);
                    break;
                case Sign.SpawnEnd: before.SpawnTicks = before.Age + 1; _spawnTicks[before.Spawn] = before.Age + 1; break;
                case Sign.SpawnWait: before.SpawnTicks = int.MaxValue; break;
                case Sign.Alone: f.Like = null; break;
                case Sign.FlipX: before.Flip(false); break;
                case Sign.FlipY: before.Flip(true); break;
                case Sign.Program:
                {
                    var bend = Program(ref c, before.Age + 1, e.P, e.Q);
                    f.Log.Add(bend);
                    before.Apply(bend);
                    break;
                }
                case Sign.Turn:
                {
                    bool negative = c.Bit(ref _bits[NegativeAt + 1], e.P < 0);
                    var key = (Turn: BitConverter.SingleToUInt32Bits(Math.Abs(e.P)), Speed: BitConverter.SingleToUInt32Bits(e.Q));
                    int i = (int)Number(ref c, TurnSix, (uint)(_turns.IndexOf(key) + 1));
                    if (i > _turns.Count) throw new InvalidDataException("向き直しの表の外を指しています");
                    if (i > 0) { key = _turns[i - 1]; _turns.RemoveAt(i - 1); }
                    else key = (c.Raw(key.Turn, 32), c.Raw(key.Speed, 32));
                    _turns.Insert(0, key);
                    float again = 0;
                    if (before.Mode == 2 && c.Bit(ref _bits[NegativeAt + 2], e.Again != 0))
                        again = c.Bit(ref _bits[NegativeAt + 3], e.Again == before.SpeedStep) ? before.SpeedStep : Number(ref c, AgainSix, (uint)e.Again);
                    var bend = new Turning(before.Age + 1, true, negative ? -Float(key.Turn) : Float(key.Turn), Float(key.Speed), again);
                    f.Log.Add(bend);
                    before.Apply(bend);
                    break;
                }
                case Sign.Sway: (f.Sway, f.SwayAge) = (c.Bit(ref _bits[SwayBit + 1], e.P > 0) ? 2 : 1, 0); break;
                case Sign.Leave:
                    f.Sway = 0;
                    f.Fitted = f.Paused = false;
                    Replay(f, x, y, t);
                    break;
                default: throw new InvalidDataException("知らない印です");
            }
        }
    }

    // ------------------------------------------------------------------ 弾が消えるときの予測

    // 画面の外へどれだけ出たら消えるか。鍵は弾の絵の番号
    private readonly Dictionary<uint, float> _edges = [];
    // 消滅の演出の長さ（tick）。鍵は弾の絵の番号
    private readonly Dictionary<uint, int> _fades = [];

    // 画面の外へどれだけ出たか。画面の中なら負になる。画面はxが-144〜144、yが0〜448
    private static float Outside(uint gx, uint gy)
    {
        float x = Float(gx), y = Float(gy);
        return Math.Max(Math.Max(x, -x) - 144, Math.Max(-y, y - 448));
    }

    /// <summary>このtickに弾が消えると予測するか。</summary>
    /// <remarks>弾は画像の大きさの分だけ画面の外へ出るか、消滅の演出が終わると消える。どちらの境目も実際に消えた弾から学習する。</remarks>
    private bool Leaves(Bullet f, uint gx, uint gy, int t)
    {
        if (f.Stays == t) return false;
        if ((f.State & 7) == 5 && _fades.TryGetValue(f.Kind & 0xFFFF, out int ticks) && f.Fading == ticks) return true;
        return _edges.TryGetValue(f.Kind & 0xFFFF, out float edge) && Outside(gx, gy) >= edge;
    }

    /// <summary>消えるという予測が外れた弾をこのtickは消えないものとして扱う。画面の外で消えると予測していたならその境目を広げる。</summary>
    private void Stay(Bullet f, int t)
    {
        f.Stays = t;
        uint sprite = f.Kind & 0xFFFF;
        if ((f.State & 7) == 5 && _fades.TryGetValue(sprite, out int ticks) && f.Fading == ticks) return;
        _edges[sprite] += 0.5f;
    }

    /// <summary>消えた弾から画面の外で消える境目か消滅の演出の長さを学習する。</summary>
    private void Learn(Bullet f, uint gx, uint gy)
    {
        uint sprite = f.Kind & 0xFFFF;
        float far = Outside(gx, gy);
        if (far > 0) { if (!_edges.TryGetValue(sprite, out float edge) || far < edge) _edges[sprite] = far; }
        else if ((f.State & 7) == 5) _fades[sprite] = f.Fading;
    }

    /// <summary>近く（距離40以内）の弾が最近消え始めたか。0 = 消え始めていない。1 = 8tick以内。2 = 2tick以内。</summary>
    private int Danger(uint gx, uint gy, uint kind, int t)
    {
        float x = Float(gx), y = Float(gy);
        var list = _now.Fades;
        int found = 0;
        for (int i = list.Count - 1; i >= 0 && t - list[i].Tick <= 8; i--)
        {
            float dx = list[i].X - x, dy = list[i].Y - y;
            if (dx * dx + dy * dy > 40 * 40) continue;
            if (t - list[i].Tick <= 2) return 2;
            found = 1;
        }
        return found;
    }

    /// <summary>このtickの値を列に入れて弾の状態を次のtickのために更新する。</summary>
    private static void Keep(Bullet f, uint[] x, uint[] y, uint[] k, uint[] st, int t, uint vx, uint vy, uint kind, uint state, int way)
    {
        (x[t], y[t], k[t], st[t]) = (vx, vy, kind, state);
        (f.X, f.Y, f.State) = (vx, vy, state);
        if ((state & 7) == 5) f.Fading++;
        // コピー元と同じ変化をしたらこの弾の記録にも残す。後から出る弾がこの弾をコピー元にできる
        if (f.Fitted)
        {
            if (f.Like is { } like && f.Now.Next > 0)
                for (int i = Math.Max(0, f.Now.Next - 2); i < f.Now.Next; i++)
                    if (like[i].Age == f.Now.Age && !f.Log.Contains(like[i])) f.Log.Add(like[i]);
        }
        else { f.Px.See(vx, way); f.Py.See(vy, way); }
    }

    // 式から外れた弾は直前の8tickを学習し直してからPositionPredictorの予測に切り替える
    private static void Replay(Bullet f, uint[] x, uint[] y, int t)
    {
        int from = Math.Max(f.Born, t - 8);
        f.Px.Born(x[from]);
        f.Py.Born(y[from]);
        for (int u = from + 1; u < t; u++)
        {
            f.Px.Guess(); f.Px.See(x[u], -1);
            f.Py.Guess(); f.Py.See(y[u], -1);
        }
        f.Px.Guess();
        f.Py.Guess();
    }

    /// <summary>予測が外れた理由とそれに付ける値。<see cref="BulletPlanner.Next"/>が決める。</summary>
    /// <remarks><c>P</c>・<c>Q</c>・<c>Again</c>の意味は<see cref="Turning"/>と同じ。<c>Sway</c>では<c>P</c>が0より大きければ2つ目の揺れ方。</remarks>
    internal readonly record struct Step(int Kind, float P, float Q, float Again = 0)
    {
        public Sign Sign => (Sign)Kind;
        private static Step Of(Sign s, float p = 0, float q = 0) => new((int)s, p, q);
        public static readonly Step Miss = Of(Sign.Miss), Gone = Of(Sign.Gone), Reborn = Of(Sign.Reborn), State = Of(Sign.State), Pause = Of(Sign.Pause),
            Alone = Of(Sign.Alone), Leave = Of(Sign.Leave), FlipX = Of(Sign.FlipX), FlipY = Of(Sign.FlipY), Sway1 = Of(Sign.Sway), Sway2 = Of(Sign.Sway, 1), SpawnEnd = Of(Sign.SpawnEnd), SpawnWait = Of(Sign.SpawnWait);
        public static Step Program(float p, float q) => Of(Sign.Program, p, q);
        public static Step Turn(float p, float q, float again = 0) => Of(Sign.Turn, p, q) with { Again = again };
    }
}
