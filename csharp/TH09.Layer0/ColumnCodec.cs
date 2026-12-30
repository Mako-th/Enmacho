using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace TH09.Layer0;

/// <summary>Layer 0のblob（<c>predict-brotli-v2</c>）の符号化と復号。u32の列を1ビットも失わずに圧縮する。</summary>
/// <remarks>
/// 列ごとに次の値を予測し、予測との差だけを書く。復号は同じ予測をやり直して元の値に戻す。
/// 予測の式やバイト列の並びを変えると既存のblobを戻せなくなるので変えるときは<see cref="Encoding"/>の名前も変える。
/// 列ごとの方式（<see cref="Method"/>）はblobに書く。枠の組み合わせ（<see cref="SlotLayout"/>）と対になる列（<see cref="ColumnList.Partners"/>）は列の名前から決まるので書かない。この2つの決め方を変えるときも名前を変える。
/// blobの並びは、ヘッダ（<see cref="HeaderBytes"/>）、brotliで圧縮したバイト列（<see cref="BlobWriter.Join"/>）、確率を使って書いた分（<see cref="BlobWriter.Model"/>）の順。
/// </remarks>
public static class ColumnCodec
{
    /// <summary><c>encoding</c>列に入れる名前。</summary>
    public const string Encoding = "predict-brotli-v2";

    /// <summary>ヘッダのバイト数（展開後のバイト数4B ＋ 値のCRC-32 4B ＋ この後ろ全部のCRC-32 4B）。</summary>
    public const int HeaderBytes = 12;

    /// <summary>1本に入るtick数の上限。壊れたblobのtick数をそのまま使って巨大なメモリを確保しないため。</summary>
    public const int MaxTicks = 1 << 24;

    // brotliの品質。10以上は圧縮が何倍も遅くなり、走査に間に合わなくなるおそれがある
    private const int Quality = 9;
    private const int Window = 22;

    /// <summary>列ごとの方式。値はblobに書くので変えない。</summary>
    internal enum Method : byte
    {
        Constant = 0,
        /// <summary>予測しない。<see cref="EncodeChecked"/>が書き直すときだけ使う。</summary>
        Words = 1,
        /// <summary>値が変わったtickと変わった量を書く（<see cref="ChangeCoder"/>）。</summary>
        Changes = 2,
        /// <summary>乱数の状態。進んだ回数に直してから<see cref="Changes"/>と同じ方法で書く。</summary>
        Rng = 3,
        /// <summary>画面に表示される得点。実際の得点の列から計算する。</summary>
        Shown = 4,
        /// <summary>座標（<see cref="PositionPredictor"/>）。</summary>
        Position = 5,
        /// <summary>同じ枠のxに合わせて変わる値（レーザーやExの種類・状態など）。</summary>
        Linked = 6,
        /// <summary>自機の座標。同じtickの入力から予測する。</summary>
        Player = 7,
        /// <summary>レーザーとExの経過tick数。</summary>
        Timer = 8,
        /// <summary>Exの座標。相手サイドへ飛んでいる間は曲線の式で予測する。</summary>
        ExPosition = 9,
        // ここから下は被弾窓の枠の列。WindowCoderが枠の種類ごとにまとめて書く
        Enemy = 10,
        Shot = 11,
        Bullet = 12,
        Hazard = 13,
        Blast = 14,
    }

    // 通常の予測の残差がTryOthersAboveビットを超えたら代わりの予測も試す。予測の番号も書くことになるので使うのはOtherGainビット以上減るときだけ
    private const int TryOthersAbove = 5, OtherGain = 4;
    // 変わった回数がtick数の1/LinkedDivisor以下の列だけを枠のxに合わせて変わる列とみなす
    private const int LinkedDivisor = 4;

    // ------------------------------------------------------------------ 書く

    /// <summary>列を1本のblobにし、読み戻してすべての値を照合する。1つでも違えば予測を使わない方式で書き直す。</summary>
    /// <param name="plain">予測を使わない方式で書き直したかどうか。</param>
    public static byte[] EncodeChecked(ColumnList list, IReadOnlyList<uint[]> columns, int ticks, out bool plain) =>
        EncodeChecked(list, columns, ticks, values => Encode(list, values, ticks, plain: false), out plain);

    /// <param name="encode">列を予測つきでblobにする関数。渡すのは列のコピー。自己検査では壊れたblobを返す関数に差し替える。</param>
    internal static byte[] EncodeChecked(ColumnList list, IReadOnlyList<uint[]> columns, int ticks, Func<uint[][], byte[]> encode, out bool plain)
    {
        plain = false;
        try
        {
            var blob = encode(CopyOf(columns));
            if (Same(blob, list, columns, ticks)) return blob;
        }
        catch (Exception e) when (e is InvalidDataException || IsBroken(e)) { }
        plain = true;
        var words = EncodePlain(list, columns, ticks);
        return Same(words, list, columns, ticks) ? words : throw new InvalidDataException("書いた値を読み戻せません");
    }

    // 予測を使う符号化は復号と同じ手順で列へ値を書き戻しながら進む
    // 元の列を渡すと書き戻しが誤っていたときに照合の相手まで同じ誤りになって気づけない
    private static uint[][] CopyOf(IReadOnlyList<uint[]> columns) => [.. columns.Select(c => (uint[])c.Clone())];

    /// <summary>予測を使わない方式でblobを作る。</summary>
    internal static byte[] EncodePlain(ColumnList list, IReadOnlyList<uint[]> columns, int ticks) => Encode(list, columns, ticks, plain: true);

    private static bool Same(byte[] blob, ColumnList list, IReadOnlyList<uint[]> columns, int ticks)
    {
        var back = Decode(blob, Encoding, list);
        if (back.TickCount != ticks) return false;
        for (int i = 0; i < columns.Count; i++)
            if (!back[list.Names[i]].AsSpan().SequenceEqual(columns[i])) return false;
        return true;
    }

    /// <summary>列を1本のblobにする。渡した列は書き換えない。</summary>
    /// <param name="list">列の名前の一覧。並びは<paramref name="columns"/>と同じ。</param>
    /// <param name="columns">列の値。長さはすべて<paramref name="ticks"/>。</param>
    /// <param name="ticks">tick数。0でもよい。</param>
    public static byte[] Encode(ColumnList list, IReadOnlyList<uint[]> columns, int ticks) => Encode(list, CopyOf(columns), ticks, plain: false);

    private static byte[] Encode(ColumnList list, IReadOnlyList<uint[]> columns, int ticks, bool plain)
    {
        int n = list.Names.Count;
        if (columns.Count != n)
            throw new InvalidDataException($"列が{columns.Count}本です（名前は{n}本）");
        if (ticks is < 0 or > MaxTicks)
            throw new InvalidDataException($"tick数が範囲外です: {ticks}（上限{MaxTicks}）");
        var all = columns as uint[][] ?? [.. columns];
        for (int i = 0; i < n; i++)
            if (all[i].Length != ticks)
                throw new InvalidDataException(
                    $"列{list.Names[i]}の長さが{all[i].Length}です（tick数は{ticks}）");

        var methods = plain ? [.. all.Select(c => IsConstant(c) ? Method.Constant : Method.Words)] : ChooseMethods(list, all, ticks);
        var w = new BlobWriter();
        w.Head.Add(MemoryMarshal.AsBytes(methods.AsSpan()));
        var events = new SlotEvents(all, ticks);
        var into = new BlobEncoder(w);
        var window = list.Slots.Complete ? new WindowCoder(list.Slots, all, ticks, methods, writing: true) : null;
        window?.Before(ref into, events);
        var flights = new FlightCoder();
        var changes = new ChangeCoder(n, ticks);
        for (int i = 0; i < n; i++)
        {
            var c = all[i];
            switch (methods[i])
            {
                case Method.Constant: w.Constants.U32(ConstantOf(c)); break;
                case Method.Words: w.Words.Add(MemoryMarshal.AsBytes(c.AsSpan())); break;
                case Method.Changes or Method.Rng:
                {
                    if (methods[i] == Method.Rng) c = RngOrder.Steps(c);
                    var (first, second) = changes.Choose(i, c);
                    w.Head.Var((uint)first);
                    w.Head.Var((uint)second);
                    w.Constants.U32(c[0]);
                    changes.Run(ref into, i, first, second, c, UnitOf(list, i));
                    break;
                }
                case Method.Position: WritePosition(w, events, events.Begin(i, XOf(list, events, i)), c, null); break;
                case Method.ExPosition:
                {
                    int x = XOf(list, events, i);
                    var finder = new Curves(flights, i, x, x < 0 ? list.Slots.PartnersOfEx(i) is var (y, timer) ? (all[y], all[timer]) : null : null);
                    WritePosition(w, events, events.Begin(i, x), c, finder);
                    break;
                }
                case Method.Timer: window!.Timers.Run(ref into, c, events.Of(list.Partners[i])); break;
                case Method.Linked: WriteLinked(w, events.BeginLinked(i, list.Partners[i]), c); break;
                case Method.Player: WritePlayer(w, c, all[list.Partners[i]]); break;
            }
        }
        for (int i = 0; i < n; i++)
            if (methods[i] == Method.Shown) { w.Constants.U32(all[i][0]); changes.Shown(ref into, all[i], all[list.Partners[i]]); }
        window?.After(ref into);

        var body = w.Join(n, ticks);
        var model = w.Model.Finish();
        var blob = new byte[HeaderBytes + BrotliEncoder.GetMaxCompressedLength(body.Length) + model.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(blob, (uint)body.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(4), Checksum(list, all, methods));
        if (!BrotliEncoder.TryCompress(body, blob.AsSpan(HeaderBytes), out int packed, Quality, Window))
            throw new InvalidOperationException($"brotliの圧縮に失敗しました（入力{body.Length}B）");
        model.CopyTo(blob.AsSpan(HeaderBytes + packed));
        blob = blob.AsSpan(0, HeaderBytes + packed + model.Length).ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(8), WholeChecksum(blob));
        return blob;
    }

    /// <summary>増える量がほぼ決まった数の倍数になる列ではその数を返す。OSの時刻は割り込みの間隔（0.5ミリ秒 = 5000）の倍数に近い量だけ増える。ほかの列は0。</summary>
    private static uint UnitOf(ColumnList list, int column) => list.Roles[column] == ColumnRole.Clock ? 5000u : 0;

    // ヘッダの3つ目のCRC-32。このCRC-32の4バイトを除いたblob全体から計算する
    private static uint WholeChecksum(ReadOnlySpan<byte> blob) => Crc32.Append(Crc32.Compute(blob[..8]), blob[HeaderBytes..]);

    /// <summary>同じ枠のxの列の番号。xがないか、座標の列として先に処理していなければ-1。</summary>
    private static int XOf(ColumnList list, SlotEvents events, int column) =>
        list.Partners[column] is >= 0 and var x && events.Has(x) ? x : -1;

    private static Method[] ChooseMethods(ColumnList list, uint[][] columns, int ticks)
    {
        var methods = new Method[columns.Length];
        for (int i = 0; i < methods.Length; i++) methods[i] = Choose(columns[i], list.Roles[i]);
        if (list.Slots.Complete) WindowCoder.Choose(list.Slots, columns, ticks, methods);
        for (int i = 0; i < methods.Length; i++)
        {
            if (methods[i] != Method.Changes || list.Partners[i] is not (>= 0 and var x) || x >= i) continue;
            if (list.Slots.IsTimer(i) && methods[x] is Method.Position or Method.ExPosition) methods[i] = Method.Timer;
            else if (methods[x] is Method.Position or Method.ExPosition or Method.Enemy && IsRare(columns[i])) methods[i] = Method.Linked;
        }
        return methods;
    }

    private static Method Choose(uint[] column, ColumnRole role)
    {
        if (IsConstant(column)) return Method.Constant;
        return role switch
        {
            ColumnRole.Position => Method.Position,
            ColumnRole.Player => Method.Player,
            ColumnRole.Shown => Method.Shown,
            ColumnRole.Rng when !column.AsSpan().ContainsAnyExceptInRange(0u, 0xFFFFu) => Method.Rng,
            _ => Method.Changes,
        };
    }

    private static bool IsConstant(uint[] column) => !column.AsSpan().ContainsAnyExcept(ConstantOf(column));

    private static bool IsRare(uint[] column)
    {
        int changes = 0;
        for (int t = 1; t < column.Length; t++) if (column[t] != column[t - 1]) changes++;
        return changes <= column.Length / LinkedDivisor;
    }

    private static uint ConstantOf(uint[] column) => column.Length > 0 ? column[0] : 0;

    // 1tickごとに「空のまま・出た・動いた・消えた」と残差を書く。ReadPositionは同じ順で確率を使うので変えるときは両方を直す
    private static void WritePosition(BlobWriter w, SlotEvents events, SlotEvents.Column slot, uint[] c, Curves? curves)
    {
        var p = new PositionPredictor();
        Flying fly = default;
        Mates mates = default;
        uint previousLife = BirthPredictor.NoClue;
        for (int t = 0; t < c.Length; t++)
        {
            uint v = c[t];
            if (p.Empty)
            {
                w.Model.Bit(ref slot.Birth(t), v != 0);
                if (v == 0) { slot.StayEmpty(t); continue; }
                mates = slot.Appear(t);
                uint guess = BirthPredictor.Guess(mates, t, previousLife);
                if (curves?.Write(w, c, t) is { } f)
                {
                    fly.Start(f, curves.IsY);
                    guess = fly.Guess(0);
                }
                uint miss = MissOf(v, guess);
                int way = -1, length = BitLength(miss);
                if (length > TryOthersAbove && !fly.On)
                    for (int k = 0; k < BirthPredictor.Ways; k++)
                    {
                        uint other = MissOf(v, BirthPredictor.Other(k, guess, mates, t));
                        if (other < miss && BitLength(other) + OtherGain <= length) (miss, way) = (other, k);
                    }
                WriteMiss(w, events, slot.SymbolsAt(t), way, SlotEvents.BirthWayAt(way), miss);
                slot.Appeared(t, way);
                p.Born(v);
                if (fly.On) fly.See(v, 0);
            }
            else if (v == 0)
            {
                w.Model.Bit(ref slot.Miss(t), true);
                w.Model.Six(events.Symbols, slot.SymbolsAt(t), SlotEvents.Gone);
                slot.See(t, SlotEvents.Gone);
                previousLife = p.Last;
                p = default;
                fly = default;
            }
            else
            {
                uint miss = MissOf(v, fly.On ? fly.Guess(p.Last) : p.Guess());
                int way = -1, length = BitLength(miss);
                if (fly.On && length > 0) { uint other = MissOf(v, fly.Other(p.Last)); if (other < miss) (miss, way) = (other, 0); }
                else if (length > TryOthersAbove)
                    for (int k = 0; k < PositionPredictor.Ways; k++)
                    {
                        uint other = MissOf(v, p.Other(k, mates, t));
                        if (other < miss && BitLength(other) + OtherGain <= length) (miss, way) = (other, k);
                    }
                int e = way < 0 ? length : SlotEvents.FirstWay + way;
                w.Model.Bit(ref slot.Miss(t), e != 0);
                if (e != 0) WriteMiss(w, events, slot.SymbolsAt(t), way, SlotEvents.WayAt(way), miss);
                slot.See(t, e);
                if (fly.On) { fly.See(v, p.Last); p.Born(v); } else p.See(v, way);
            }
        }
    }

    // 残差のビット数と下の桁を書く。代わりの予測を使ったときはその前に予測の番号を書く
    private static void WriteMiss(BlobWriter w, SlotEvents events, int symbolsAt, int way, int wayAt, uint miss)
    {
        int length = BitLength(miss);
        w.Model.Six(events.Symbols, symbolsAt, way < 0 ? length : SlotEvents.FirstWay + way);
        if (way >= 0) w.Model.Six(events.Lengths, wayAt, length);
        w.Bits.Value(miss, length);
    }

    private static void WriteLinked(BlobWriter w, SlotEvents.Linked slot, uint[] c)
    {
        w.Constants.U32(ConstantOf(c));
        bool changed = false;
        for (int t = 1; t < c.Length; t++)
        {
            uint v = c[t], old = c[t - 1];
            w.Model.Bit(ref slot.Change(t, changed), v != old);
            changed = v != old;
            if (!changed) continue;
            bool asBefore = v == slot.Next(t, old);
            w.Model.Bit(ref slot.SameAsBefore(t), asBefore);
            if (asBefore) continue;
            bool asNear = v == slot.Near(t);
            w.Model.Bit(ref slot.SameAsNear(t), asNear);
            if (!asNear) w.Varints.Var(ZigZag(v - old));
            slot.Learn(t, old, v);
        }
    }

    private static void WritePlayer(BlobWriter w, uint[] c, uint[] input)
    {
        var p = new PlayerPredictor();
        for (int t = 0; t < c.Length; t++)
        {
            w.Miss(MissOf(c[t], p.Guess(input[t])));
            p.See(c[t]);
        }
    }

    // ------------------------------------------------------------------ 読む

    /// <summary>blobを列に戻す。壊れているか、書いたときと違う名前の一覧を渡すと例外。</summary>
    /// <remarks>形式の名前はこの関数が検証する。Layer 0を自分の接続で読む側もblobはこの関数で戻す。</remarks>
    /// <param name="blob"><c>blob</c>列。</param>
    /// <param name="encoding"><c>encoding</c>列。<see cref="Encoding"/>でなければ例外。</param>
    /// <param name="list">行の<c>columns_id</c>が指す名前の一覧。</param>
    /// <param name="only">返す列。<c>null</c>なら全部、空なら1本も返さない。どちらでもチェックサムは全列で照合する。</param>
    /// <exception cref="InvalidDataException">知らない形式か、中身が壊れている。</exception>
    public static TickColumns Decode(byte[] blob, string encoding, ColumnList list, IReadOnlySet<string>? only = null)
    {
        if (encoding != Encoding) throw new InvalidDataException("未知のencodingです: " + encoding);
        try
        {
            return DecodeCore(blob, list, only);
        }
        catch (Exception e) when (IsBroken(e))
        {
            throw new InvalidDataException("Layer 0のblobが壊れています: " + e.Message, e);
        }
    }

    // blobが壊れていても予測の計算は途中まで進むので配列の範囲外などの例外になることがある
    private static bool IsBroken(Exception e) =>
        e is IndexOutOfRangeException or ArgumentException or OverflowException or OutOfMemoryException
            or NullReferenceException or KeyNotFoundException or InvalidOperationException;

    private static TickColumns DecodeCore(byte[] blob, ColumnList list, IReadOnlySet<string>? only)
    {
        if (blob.Length < HeaderBytes) throw new InvalidDataException($"blobが短すぎます: {blob.Length}B");
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(blob);
        uint expected = BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(4));
        if (WholeChecksum(blob) != BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(8))) throw new InvalidDataException("blobのCRC-32が一致しません。中身が壊れています");
        if (length > int.MaxValue) throw new InvalidDataException($"展開後のバイト数が大きすぎます: {length}");
        var body = new byte[length];
        using var brotli = new BrotliDecoder();
        var status = brotli.Decompress(blob.AsSpan(HeaderBytes), body, out int packed, out int written);
        if (status != OperationStatus.Done || written != length)
            throw new InvalidDataException($"brotliの展開に失敗しました（{blob.Length}B → 期待{length}B）");

        var r = new BlobReader(body, blob.AsSpan(HeaderBytes + packed));
        int n = list.Names.Count, ticks = r.Ticks;
        if (r.Columns != n) throw new InvalidDataException($"列が{r.Columns}本です（名前は{n}本）");
        if (ticks is < 0 or > MaxTicks) throw new InvalidDataException($"tick数が範囲外です: {ticks}");

        var methods = MemoryMarshal.Cast<byte, Method>(r.Head.Take(n)).ToArray();

        // 変化しない列は1語だけで持ち、最後に要求された列だけをtick数の長さに広げる
        var columns = new uint[n][];
        var events = new SlotEvents(columns, ticks);
        for (int i = 0; i < n; i++) if (methods[i] >= Method.Enemy) columns[i] = new uint[ticks];
        var window = list.Slots.Complete ? new WindowCoder(list.Slots, columns, ticks, methods, writing: false) : null;
        if (window is not null)
        {
            var from = new BlobDecoder(r.Model, r.Bits);
            window.Before(ref from, events);
            r.Model = from.Model;
            r.Bits = from.Bits;
        }
        var flights = new FlightCoder();
        var changes = new ChangeCoder(n, ticks);
        List<(int Column, int Input)>? players = null;
        for (int i = 0; i < n; i++)
        {
            switch (methods[i])
            {
                case Method.Constant: columns[i] = [r.Constants.U32()]; break;
                case Method.Words: columns[i] = MemoryMarshal.Cast<byte, uint>(r.Words.Take(4 * ticks)).ToArray(); break;
                case Method.Changes or Method.Rng:
                {
                    var c = columns[i] = new uint[ticks];
                    int first = changes.Known(r.Head.Var()), second = changes.Known(r.Head.Var());
                    c[0] = r.Constants.U32();
                    var from = new BlobDecoder(r.Model, r.Bits);
                    changes.Run(ref from, i, first, second, c, UnitOf(list, i));
                    r.Model = from.Model;
                    r.Bits = from.Bits;
                    if (methods[i] == Method.Rng) columns[i] = [.. c.Select(s => RngOrder.StateAt[s & 0xFFFF])];
                    break;
                }
                case Method.Position or Method.ExPosition:
                {
                    int x = XOf(list, events, i);
                    columns[i] = new uint[ticks];
                    ReadPosition(ref r, events, events.Begin(i, x), columns[i], methods[i] == Method.ExPosition ? new Curves(flights, i, x, null) : null);
                    break;
                }
                case Method.Timer:
                {
                    columns[i] = new uint[ticks];
                    var from = new BlobDecoder(r.Model, r.Bits);
                    window!.Timers.Run(ref from, columns[i], events.Of(list.Partners[i]));
                    r.Model = from.Model;
                    r.Bits = from.Bits;
                    break;
                }
                case Method.Linked:
                    columns[i] = new uint[ticks];
                    ReadLinked(ref r, events.BeginLinked(i, list.Partners[i]), columns[i]);
                    break;
                case Method.Player:
                {
                    // 予測に使う入力の列をまだ読んでいないことがあるので先に残差だけを読んでおく
                    var c = columns[i] = new uint[ticks];
                    for (int t = 0; t < ticks; t++) c[t] = r.Miss();
                    (players ??= []).Add((i, list.Partners[i]));
                    break;
                }
                case >= Method.Enemy and <= Method.Blast or Method.Shown: break;
                default: throw new InvalidDataException($"知らない方式です: {(byte)methods[i]}");
            }
        }
        if (players is not null)
            foreach (var (column, input) in players)
                RestorePlayer(columns[column],
                              columns[input] ?? throw new InvalidDataException("入力の列がありません"));
        for (int i = 0; i < n; i++)
            if (methods[i] == Method.Shown)
            {
                var real = columns[list.Partners[i]];
                if (real.Length != ticks) { uint v = real[0]; real = new uint[ticks]; Array.Fill(real, v); }
                columns[i] = new uint[ticks];
                columns[i][0] = r.Constants.U32();
                var from = new BlobDecoder(r.Model, r.Bits);
                changes.Shown(ref from, columns[i], real);
                r.Model = from.Model;
                r.Bits = from.Bits;
            }
        if (window is not null)
        {
            var from = new BlobDecoder(r.Model, r.Bits);
            window.After(ref from);
            r.Model = from.Model;
            r.Bits = from.Bits;
        }
        r.RequireEnd();

        uint actual = Checksum(list, columns, methods);
        if (actual != expected)
            throw new InvalidDataException(
                $"CRC-32が一致しません（記録は0x{expected:X8}、計算は0x{actual:X8}）。中身が壊れているか、列の名前の一覧が違います");

        var map = new Dictionary<string, uint[]>(only?.Count ?? n, StringComparer.Ordinal);
        for (int i = 0; i < n; i++)
        {
            var name = list.Names[i];
            if (only is not null && !only.Contains(name)) continue;
            if (methods[i] != Method.Constant) { map[name] = columns[i]; continue; }
            var wide = new uint[ticks];
            wide.AsSpan().Fill(columns[i][0]);
            map[name] = wide;
        }
        return new TickColumns(map, ticks);
    }

    private static void ReadPosition(ref BlobReader r, SlotEvents events, SlotEvents.Column slot, uint[] c, Curves? curves)
    {
        var p = new PositionPredictor();
        Flying fly = default;
        Mates mates = default;
        uint previousLife = BirthPredictor.NoClue;
        for (int t = 0; t < c.Length; t++)
        {
            if (p.Empty)
            {
                if (!r.Model.Bit(ref slot.Birth(t))) { slot.StayEmpty(t); continue; }
                mates = slot.Appear(t);
                uint guess = BirthPredictor.Guess(mates, t, previousLife);
                if (curves?.Read(ref r, t) is { } f)
                {
                    fly.Start(f, curves.IsY);
                    guess = fly.Guess(0);
                }
                int length = r.Model.Six(events.Symbols, slot.SymbolsAt(t)), way = length - SlotEvents.FirstWay;
                if (way >= 0)
                {
                    if (way >= BirthPredictor.Ways) throw new InvalidDataException($"知らない当て方です: {way}");
                    guess = BirthPredictor.Other(way, guess, mates, t);
                    length = r.Model.Six(events.Lengths, SlotEvents.BirthWayAt(way));
                }
                c[t] = Restore(r.Bits.Value(length), guess);
                slot.Appeared(t, way);
                p.Born(c[t]);
                if (fly.On) fly.See(c[t], 0);
                continue;
            }

            int e = r.Model.Bit(ref slot.Miss(t)) ? r.Model.Six(events.Symbols, slot.SymbolsAt(t)) : 0;
            slot.See(t, e);
            if (e == SlotEvents.Gone) { previousLife = p.Last; p = default; fly = default; }
            else
            {
                uint guess = fly.On ? fly.Guess(p.Last) : p.Guess();
                int length = e, way = e - SlotEvents.FirstWay;
                if (way >= 0)
                {
                    if (way >= PositionPredictor.Ways) throw new InvalidDataException($"知らない当て方です: {way}");
                    guess = fly.On ? fly.Other(p.Last) : p.Other(way, mates, t);
                    length = r.Model.Six(events.Lengths, SlotEvents.WayAt(way));
                }
                c[t] = Restore(r.Bits.Value(length), guess);
                if (fly.On) { fly.See(c[t], p.Last); p.Born(c[t]); } else p.See(c[t], way);
            }
        }
    }

    private static void ReadLinked(ref BlobReader r, SlotEvents.Linked slot, uint[] c)
    {
        uint v = r.Constants.U32();
        if (c.Length > 0) c[0] = v;
        bool changed = false;
        for (int t = 1; t < c.Length; t++)
        {
            changed = r.Model.Bit(ref slot.Change(t, changed));
            if (changed)
            {
                uint old = v;
                if (r.Model.Bit(ref slot.SameAsBefore(t))) v = slot.Next(t, old);
                else
                {
                    v = r.Model.Bit(ref slot.SameAsNear(t)) ? slot.Near(t) : old + UnZigZag(r.Varints.Var());
                    slot.Learn(t, old, v);
                }
            }
            c[t] = v;
        }
    }

    private static void RestorePlayer(uint[] c, uint[] input)
    {
        var p = new PlayerPredictor();
        for (int t = 0; t < c.Length; t++)
        {
            c[t] = Restore(c[t], p.Guess(input.Length == 1 ? input[0] : input[t]));
            p.See(c[t]);
        }
    }

    // ------------------------------------------------------------------ 書く側と読む側の共通

    /// <summary>名前の一覧と全列の値のCRC-32。変化しない列は1語だけを計算に入れる。</summary>
    private static uint Checksum(ColumnList list, uint[][] columns, ReadOnlySpan<Method> methods)
    {
        uint crc = list.Crc;
        for (int i = 0; i < methods.Length; i++)
        {
            if (methods[i] == Method.Constant)
            {
                uint v = ConstantOf(columns[i]);
                crc = Crc32.Append(crc, MemoryMarshal.AsBytes(new ReadOnlySpan<uint>(in v)));
            }
            else crc = Crc32.Append(crc, MemoryMarshal.AsBytes(columns[i].AsSpan()));
        }
        return crc;
    }

    /// <summary>予測値との残差。予測に近いほど小さい数になる。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint MissOf(uint value, uint guess) => ZigZag(Ordered(value) - Ordered(guess));

    /// <summary><see cref="MissOf"/>の逆。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint Restore(uint miss, uint guess) => Ordered(UnZigZag(miss) + Ordered(guess));

    /// <summary>floatのビット列を値の大小と同じ順に並ぶ整数へ替える。符号のビットは変わらないので2回通すと元に戻る。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Ordered(uint bits) => (uint)((int)bits >> 31 & 0x7FFFFFFF) ^ bits;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint ZigZag(uint d) => (d << 1) ^ (uint)((int)d >> 31);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint UnZigZag(uint z) => (z >> 1) ^ (uint)-(int)(z & 1);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int BitLength(uint z) => 32 - BitOperations.LeadingZeroCount(z);
}
