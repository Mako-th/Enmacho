using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;
using TH09.Layer0.Generated;

namespace TH09.Layer0;

/// <summary>Layer 0の自己検査（<c>th09_layer0 --selftest</c>）。合成データと一時フォルダの中のDBだけを使い、ゲームにも利用者のDBにも触らない。</summary>
public static class SelfTest
{
    private static int _pass;
    private static readonly List<string> Failures = [];

    public static int Run()
    {
        _pass = 0;
        Failures.Clear();

        Action[] tests =
        [
            FixedBlobDecodesToFixedValues,
            SyntheticRoundTrips,
            PlainFallbackRoundTrips,
            NegativeBrokenBlobIsRejected,
            NegativeBrokenInsideIsRejected,
            OnlyEmptyMeansNothing,
            NegativeCompareRejectsEmptyAndTampered,
            Crc32CheckValue,
            WriterAndReaderRoundTrip,
            QueuedWindowsAreAllWritten,
            ColumnListAndRowStayTogether,
            NegativeOldFormatIsRefused,
            ServeAnswers,
            FailedCreateLeavesNoFile,
            CompactChecksTheTempDrive,
        ];
        foreach (var test in tests)
        {
            // 1つが例外を出しても残りの検査と集計まで進める。
            try { test(); }
            catch (Exception e) { Check(false, $"{test.Method.Name}が例外で抜けた: {e.GetType().Name} {e.Message}"); }
        }

        Console.WriteLine();
        Console.WriteLine($"自己検査: {_pass}件が通り、{Failures.Count}件が落ちた");
        foreach (var f in Failures) Console.WriteLine("  NG: " + f);
        return Failures.Count == 0 ? 0 : 1;
    }

    private static void Check(bool ok, string what)
    {
        if (ok) { _pass++; Console.WriteLine("  ok   " + what); }
        else { Failures.Add(what); Console.WriteLine("  NG   " + what); }
    }

    // ------------------------------------------------------------------ 符号化と復号

    // SyntheticのFixed()・Window()・Rules()を1回ずつ符号化したもの。予測の式を変えると元の値に戻らなくなり、この検査が失敗する。
    // 符号化し直したバイト列とは比べない。brotliの実装が変わると値が同じでもバイト列が変わるため
    private const string FixedBlob =
        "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";

    private const string FixedDigest = "ee1ddbf65d350a18ef98fe5fe84ac1e78bce4c9107b533df6b85e361f54d1f72";

    private const string WindowBlob =
        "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";

    private const string WindowDigest = "7da2e3b3a26e6c90d486411d13dc41be52aa22dd55b635c465840327ae379bb0";

    private const string RulesBlob =
        "0AkAAJloIjs88l/3G88JAAQieK93gieicErxUphfVkrpduhcOsYpFlXQbhZJFUBTrfpvGv2DWSs8+5va9TbEBC+Wtr3W09/g1+5NXrs7A9cc3fdvbg95JHeBu3lcXMBZ" +
        "B8tPp0R8h3xvY0Q2KHvyh+PyccV+bfQts0KP9+/UeF5lxfB1PiMyy5MVYEXBXiFieeK37M2kFTN0aNW+/bWb3Z8q/0TeQHr9BhViVum8k4ubN3UqFa9wQH+QiOXF7qhZ" +
        "JTEeyagJvrSKDs19sWGEwg9wD6zr6pMAreTkDX+FT08LlFfxhuUXJt30T8F6JFFZLmzue+IOZiRvHOSf3SYDGNTpR7QTzpc2jMDidn9IobbdZ81aXqioo8TJZy2siMLh" +
        "dv5L9+o+mFFEg9oLTsumh554Y3iBKXI+8hknhDZmN8uhkK5uXHICHAF92xMwFVo5gSG2pnV1Pv0V5Z4SrRL8T54mKAwwPwF2KTR0hoazN9neZ5Fs6XniDgwBAlcVr9gq" +
        "y+xmzZTlhyKI3LnOmUdOJOT67E8yfb7OZo1XioFZ6pN08OqjwnBHfLfk4ZQdSictpwuWjJ5wRbIeRYEFCUy7qBMtL/bCmCPFtj+e4TpaAY/Ets2pSIw4Xef9lcVbCrLi" +
        "p/zdpRk63r9s3rVVQ0Sx0fRNdhUoD/9U1FRI3yRG8pZ5BIFf8vBdaU8mFXcsFovTO6z34JVCqabZo8rNuSqK4cwlJ3vPrpNEdseAyDjHEpgRXNI2VUqZxSZgzNPv6KJK" +
        "BCmioKCgKZBN4YUPbUhR+aThQKtfcrKqyju7zT6ACcyX9RQGNF458OuRwiWJEcqm3h3kw1ID/zDfg2RuFcX9/i+bX2qYr4I73YD1W5eGK/eruEz4MMsoF/plaCfb6DKZ" +
        "ORoOhK2bEo2pF9BvdvHsM7N3xvNhx9Yf238qJ7x4+eFORTK/JgAA+fTfvr5/jpdhIps66KE1QzMV91WpaoWPOowTyTJJrZdGuIHG0h0mF3NmKCw1h+AeEjv72Y9c1B5F" +
        "iaSm3h4MR9T+5PyBz2USkp7Nmtow9Um8OFYxy6A+GaSRTvM8tHVUY3CKNLDYIgL+oDPBmKDPKY2eIF5i4kH0NJ3zG8v7MSHDrqqcENtErbYk8HF8I6umyjKWOtbOgiRw" +
        "SJ9ToO3Kq5DBsB/i0m0IXe5cfpBWwOYXsoIGqW+n3/hYBxchSLHT90APqtzgWArS3M73DtGItdiaZyWSavydFUppOMjzYKz1klGNe42C7tDBTHJlOOKbHkirAmg0DQxp" +
        "+qdKYPPYM/IjRD4kzX2bNSA9sm7dB/u+Eznj7ZNSx4NvnQNYoQNr7OI2PA+ltbsKTCbzin87AN7wHWg1Nr0rDnNjiIpDj9a5rckR7pA8RIvGQXr7aVOhP/DUAC/4SnW/" +
        "55PLBk6qY88=";

    private const string RulesDigest = "709cd5ad9dffefd31bb33554d26ac93824cd82a82a788179a6b8078529edce42";

    private static (byte[] Blob, ColumnList List) FixedSample() =>
        (Convert.FromBase64String(FixedBlob), new ColumnList(Synthetic.Fixed().Names));

    private static (byte[] Blob, ColumnList List) WindowSample() =>
        (Convert.FromBase64String(WindowBlob), new ColumnList(Synthetic.Window().Names));

    private static (byte[] Blob, ColumnList List) RulesSample() =>
        (Convert.FromBase64String(RulesBlob), new ColumnList(Synthetic.Rules().Names));

    private static void FixedBlobDecodesToFixedValues()
    {
        Console.WriteLine("[1] 固定のblobが固定の値に戻る");
        var kinds = new HashSet<byte>();
        foreach (var ((blob, list), digest) in new[] { (FixedSample(), FixedDigest), (WindowSample(), WindowDigest), (RulesSample(), RulesDigest) })
        {
            kinds.UnionWith(MethodsOf(blob));
            try
            {
                var cols = ColumnCodec.Decode(blob, ColumnCodec.Encoding, list);
                Check(Parity.ColumnDigest(cols) == digest, $"復号した列のフィンガープリントが固定の値と同じ（{list.Names.Count}列・{blob.Length}B）");
            }
            catch (InvalidDataException e)
            {
                Check(false, "固定のblobを復号できる: " + e.Message);
            }
        }
        Check(kinds.Count == 14 && kinds.Max() == Synthetic.Blast, $"固定のblobに、書き直し用を除く全部の方式が入っている（14種のうち{kinds.Count}種）");
    }

    private static void SyntheticRoundTrips()
    {
        Console.WriteLine("[2] 合成の列を符号化して、同じ値に戻る");
        long words = 0;
        int cases = 0;
        foreach (var c in Synthetic.All())
        {
            cases++;
            try
            {
                var list = new ColumnList(c.Names);
                uint[][] before = [.. c.Columns.Select(v => (uint[])v.Clone())];
                var blob = ColumnCodec.Encode(list, c.Columns, c.Ticks);
                var cols = ColumnCodec.Decode(blob, ColumnCodec.Encoding, list);
                words += cols.WordCount;
                var bad = c.Names.Where((name, i) => !cols[name].AsSpan().SequenceEqual(before[i])
                                                    || !c.Columns[i].AsSpan().SequenceEqual(before[i])).ToList();
                var methods = MethodsOf(blob);
                var other = c.Names.Where((name, i) => c.Methods.TryGetValue(name, out var m) && methods[i] != m)
                                   .ToList();
                Check(bad.Count == 0 && cols.Count == c.Names.Length && cols.TickCount == c.Ticks,
                      $"往復: {c.Label}（{c.Names.Length}列・{c.Ticks}tick・{blob.Length}B）"
                      + (bad.Count == 0 ? "" : " 違う列 " + string.Join(" ", bad)));
                if (c.Methods.Count > 0)
                    Check(other.Count == 0, $"方式が想定どおり: {c.Label}"
                                            + (other.Count == 0 ? "" : " 違う列 " + string.Join(" ", other)));
            }
            catch (Exception e)
            {
                Check(false, $"往復: {c.Label} で{e.GetType().Name}: {e.Message}");
            }
        }
        Check(cases > 0 && words > 0, $"往復の母数（{cases}件 / {words:N0}語）");
    }

    private static void PlainFallbackRoundTrips()
    {
        Console.WriteLine("[2-B] 読み戻して照合する書き方と、予測を使わない書き直し");
        var c = Synthetic.Window();
        var list = new ColumnList(c.Names);
        var blob = ColumnCodec.EncodeChecked(list, c.Columns, c.Ticks, out bool plain);
        Check(!plain && blob.AsSpan().SequenceEqual(ColumnCodec.Encode(list, c.Columns, c.Ticks)), "照合が通れば、予測を使ったblobをそのまま返す");
        // 値が1か所だけ違う列を符号化させて、blobが元の値に戻らない場合を作る
        uint[][] wrong = [.. c.Columns.Select(v => (uint[])v.Clone())];
        wrong[0][5] ^= 1;
        var safe = ColumnCodec.EncodeChecked(list, c.Columns, c.Ticks, _ => ColumnCodec.Encode(list, wrong, c.Ticks), out plain);
        Check(plain && MethodsOf(safe).All(m => m is Synthetic.Constant or Synthetic.Words), "照合で1マスでも違えば、予測を使わずに書き直す");
        safe = ColumnCodec.EncodeChecked(list, c.Columns, c.Ticks, _ => throw new InvalidDataException("試し"), out plain);
        Check(plain && MethodsOf(safe).All(m => m is Synthetic.Constant or Synthetic.Words), "予測の途中で例外が出ても、予測を使わずに書き直す");
        // 渡された列を符号化の途中で書き換える場合。書き換わった後の列と比べると一致してしまうので元の値と比べているかを検査する
        uint[][] original = [.. c.Columns.Select(v => (uint[])v.Clone())];
        safe = ColumnCodec.EncodeChecked(list, c.Columns, c.Ticks, values =>
        {
            values[0][5] ^= 1;
            return ColumnCodec.Encode(list, values, c.Ticks);
        }, out plain);
        var kept = ColumnCodec.Decode(safe, ColumnCodec.Encoding, list);
        Check(plain && c.Names.Select((n, i) => kept[n].AsSpan().SequenceEqual(original[i])).All(ok => ok),
              "符号化が渡された列を書き換えても、元の値と照合して書き直す");
        var words = ColumnCodec.EncodePlain(list, c.Columns, c.Ticks);
        var methods = MethodsOf(words).Distinct().Order().ToArray();
        Check(methods is [Synthetic.Constant, Synthetic.Words], "書き直しは予測を使わない方式だけ");
        var back = ColumnCodec.Decode(words, ColumnCodec.Encoding, list);
        Check(c.Names.Select((n, i) => back[n].AsSpan().SequenceEqual(c.Columns[i])).All(ok => ok), $"書き直しも同じ値に戻る（{blob.Length}B → {words.Length}B）");
    }

    // blobを展開し、先頭にある列の方式（1バイト × 列の数）を読む。
    private static byte[] MethodsOf(byte[] blob)
    {
        var (counts, parts) = SplitBody(Inflate(blob));
        return parts[0][..(int)counts[0]];
    }

    private static byte[] Inflate(byte[] blob)
    {
        var all = new byte[BinaryPrimitives.ReadUInt32LittleEndian(blob)];
        if (!BrotliDecoder.TryDecompress(blob.AsSpan(ColumnCodec.HeaderBytes), all, out int written)
            || written != all.Length)
            throw new InvalidDataException("自己検査の展開に失敗");
        return all;
    }

    // ------------------------------------------------------------------ 壊したblob

    // 壊れたblobを1回復号するときに使ってよいメモリの上限。値のCRCを照合する前にtick数を使って確保するので正しいblobより多く使うことがある
    private const long AllocationLimit = 256L << 20;

    // blob全体のCRCを計算し直す。古いままだと最初の照合で必ず失敗し、その先の処理を検査できない
    private static byte[] Reseal(byte[] blob)
    {
        if (blob.Length >= ColumnCodec.HeaderBytes)
            BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(8), Crc32.Append(Crc32.Compute(blob.AsSpan(0, 8)), blob.AsSpan(ColumnCodec.HeaderBytes)));
        return blob;
    }

    // 復号がInvalidDataExceptionになればnull、それ以外なら何が起きたかを返す。sameAsを渡すと同じ値に戻ったときもnullになる
    private static string? Outcome(byte[] blob, ColumnList list, string? sameAs = null)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        string? why;
        try
        {
            var cols = ColumnCodec.Decode(blob, ColumnCodec.Encoding, list);
            why = sameAs is not null && Parity.ColumnDigest(cols) == sameAs ? null : "復号が通った";
        }
        catch (InvalidDataException) { why = null; }
        catch (Exception e) { why = e.GetType().Name; }
        long used = GC.GetAllocatedBytesForCurrentThread() - before;
        return used > AllocationLimit ? $"{used >> 20}MBを確保した" : why;
    }

    // 読み残しを見つけたときの例外かを文で判定する。値は正しく戻る壊し方なので読み終わりの照合が働いたことはほかの方法では分からない
    private static bool RejectedAsLeftOver(byte[] blob, ColumnList list)
    {
        try { ColumnCodec.Decode(blob, ColumnCodec.Encoding, list); return false; }
        catch (InvalidDataException e) { return e.Message.Contains("blobの中身が余っています", StringComparison.Ordinal); }
    }

    // レンジコーダーで書いた分が始まる位置（brotliの直後）。
    private static int ModelStart(byte[] blob)
    {
        using var brotli = new BrotliDecoder();
        var body = new byte[BinaryPrimitives.ReadUInt32LittleEndian(blob)];
        brotli.Decompress(blob.AsSpan(ColumnCodec.HeaderBytes), body, out int packed, out _);
        return ColumnCodec.HeaderBytes + packed;
    }

    private static void CheckAllRejected(string what, IEnumerable<byte[]> blobs, ColumnList list, string? sameAs = null)
    {
        int n = 0;
        var bad = new List<string>();
        foreach (var blob in blobs)
        {
            if (Outcome(blob, list, sameAs) is { } why) bad.Add($"{n}番目 {why}");
            n++;
        }
        Check(n > 0 && bad.Count == 0, $"{what}（{n}通りのうち{bad.Count}通りが想定外）"
                                       + (bad.Count == 0 ? "" : " " + string.Join(" / ", bad.Take(5))));
    }

    private static void NegativeBrokenBlobIsRejected()
    {
        Console.WriteLine("[3] 否定: 壊したblobはInvalidDataException");
        var (blob, list) = FixedSample();
        CheckBroken("列ごと", blob, list, FixedDigest, step: 1);
        var window = WindowSample();
        CheckBroken("被弾窓", window.Blob, window.List, WindowDigest, step: 5);

        var renamed = list.Names.ToArray();
        renamed[^1] += "_";
        var swapped = list.Names.ToArray();
        (swapped[0], swapped[1]) = (swapped[1], swapped[0]);
        Check(Outcome(blob, new ColumnList(renamed)) is null, "名前が1本違う一覧は断る");
        Check(Outcome(blob, new ColumnList(swapped)) is null, "名前の並びが違う一覧は断る");
        Check(Outcome(blob, new ColumnList(list.Names.Skip(1).ToArray())) is null, "本数が少ない一覧は断る");
        Check(Outcome(blob, new ColumnList([.. list.Names, "extra"])) is null, "本数が多い一覧は断る");

        bool threw = false;
        try { ColumnCodec.Decode(blob, "colzlib-v1", list); }
        catch (InvalidDataException) { threw = true; }
        Check(threw, "知らないencodingは断る");
    }

    /// <param name="step">何バイトおきに壊すか。</param>
    private static void CheckBroken(string what, byte[] blob, ColumnList list, string digest, int step)
    {
        byte[] Changed(int i, Func<byte, int> change)
        {
            var b = (byte[])blob.Clone();
            b[i] = (byte)change(b[i]);
            return b;
        }
        var places = Enumerable.Range(0, (blob.Length + step - 1) / step).Select(k => k * step).ToArray();
        CheckAllRejected($"{what}: 1ビット反転（CRCはそのまま）", places.Select(i => Changed(i, v => v ^ 1 << (i % 8))), list);
        // brotliには変えても展開した中身が変わらないビットがある。同じ値に戻れば合格とする
        CheckAllRejected($"{what}: 1ビット反転", places.Where(i => i is < 8 or >= ColumnCodec.HeaderBytes)
                                                       .Select(i => Reseal(Changed(i, v => v ^ 1 << (i % 8)))), list, digest);
        CheckAllRejected($"{what}: 途中で切る", places.Select(n => Reseal(blob[..n])), list);
        CheckAllRejected($"{what}: 後ろに足す", new[] { 1, 4, 64 }.Select(n => Reseal([.. blob, .. new byte[n]])), list);

        // レンジコーダーの部分は読み終わりに残りの値が0かも調べるのでどのビットを変えても例外になる
        int at = ModelStart(blob);
        byte[] head = blob[..at], model = blob[at..];
        Check(model.Length > 100, $"{what}: 確率つきで書いた分がある（{model.Length}B）");
        byte[] With(IEnumerable<byte> changed) => Reseal([.. head, .. changed]);
        CheckAllRejected($"{what}: 確率つきの分の1バイトに1を足す", places.Where(i => i >= at).Select(i => Reseal(Changed(i, v => v + 1))), list);
        CheckAllRejected($"{what}: 確率つきの分をまとめて壊す", new[]
        {
            With([]), With(new byte[model.Length]), With(Enumerable.Repeat((byte)0xFF, model.Length)),
            With(model.Reverse()), With(model.Select(v => (byte)~v)), With([0, .. model]), With(model.Skip(1)),
        }, list);
        Check(RejectedAsLeftOver(Reseal(Changed(blob.Length - 1, v => v + 1)), list), $"{what}: 確率つきの分の最後の値が1大きければ、読み残しとして断る");
    }

    // 壊れたblobのほとんどはbrotliの展開で例外になる。その先の処理を検査するために展開した中身を壊してから詰め直す。
    // 使っていないビットを変えても値は変わらないので同じ値に戻れば合格とする
    private static void NegativeBrokenInsideIsRejected()
    {
        Console.WriteLine("[4] 否定: 展開した中身を壊しても、例外はInvalidDataExceptionだけ");
        var (blob, list) = FixedSample();
        var all = Inflate(blob);
        var model = blob[ModelStart(blob)..];

        byte[] Pack(byte[] body)
        {
            var packed = new byte[ColumnCodec.HeaderBytes + BrotliEncoder.GetMaxCompressedLength(body.Length)];
            BinaryPrimitives.WriteUInt32LittleEndian(packed, (uint)body.Length);
            blob.AsSpan(4, 4).CopyTo(packed.AsSpan(4));
            BrotliEncoder.TryCompress(body, packed.AsSpan(ColumnCodec.HeaderBytes), out int written, 1, 22);
            return Reseal([.. packed.AsSpan(0, ColumnCodec.HeaderBytes + written), .. model]);
        }

        IEnumerable<byte[]> Damaged()
        {
            for (int i = 0; i < all.Length; i++)
            {
                foreach (byte mask in (byte[])[(byte)(1 << (i % 8)), 0xFF])
                {
                    var body = (byte[])all.Clone();
                    body[i] ^= mask;
                    yield return Pack(body);
                }
            }
            for (int n = 0; n < all.Length; n += 7) yield return Pack(all[..n]);
            yield return Pack([.. all, 0]);
        }

        Check(Outcome(Pack(all), list, FixedDigest) is null, "詰め直しただけなら同じ値に戻る（足場の確認）");
        CheckAllRejected("中身を壊したblob", Damaged(), list, FixedDigest);

        // 値は変わらないのでバイト列ごとに読み終わりを照合しないと見つからない
        var (counts, parts) = SplitBody(all);
        var passed = Enumerable.Range(0, parts.Length).Where(k =>
        {
            var longer = parts.Select((p, i) => i == k ? [.. p, 0, 0, 0, 0] : p).ToArray();
            return !RejectedAsLeftOver(Pack(JoinBody(counts, longer)), list);
        }).ToList();
        Check(parts.Length == 6 && passed.Count == 0,
              "6本のバイト列のどれが余っても断る" + (passed.Count == 0 ? "" : " 通った番号 " + string.Join(" ", passed)));

        // 最後のバイト列は残差のビットで、最後の32ビットの上の桁は使っていない。
        var spare = (byte[])all.Clone();
        spare[^1] ^= 0x80;
        Check(parts[^1].Length > 0 && RejectedAsLeftOver(Pack(spare), list), "使っていない端のビットが立っていれば断る");
    }

    // 展開した中身を列数・tick数と6本のバイト列に分ける
    private static (uint[] Counts, byte[][] Parts) SplitBody(byte[] body)
    {
        int at = 0;
        var head = new uint[8];
        for (int i = 0; i < head.Length; i++) head[i] = ReadVar(body, ref at);
        var parts = new byte[6][];
        for (int i = 0; i < parts.Length; at += parts[i++].Length) parts[i] = body[at..(at + (int)head[2 + i])];
        return (head[..2], parts);
    }

    private static byte[] JoinBody(uint[] counts, byte[][] parts)
    {
        var all = new List<byte>();
        foreach (uint v in counts.Concat(parts.Select(p => (uint)p.Length)))
        {
            uint rest = v;
            for (; rest >= 0x80; rest >>= 7) all.Add((byte)(rest | 0x80));
            all.Add((byte)rest);
        }
        foreach (var p in parts) all.AddRange(p);
        return [.. all];
    }

    private static uint ReadVar(byte[] bytes, ref int at)
    {
        uint v = 0;
        for (int shift = 0; ; shift += 7)
        {
            byte b = bytes[at++];
            v |= (uint)(b & 0x7F) << shift;
            if (b < 0x80) return v;
        }
    }

    private static void OnlyEmptyMeansNothing()
    {
        Console.WriteLine("[5] only=[] とonly=null の分かれ目");
        var (blob, list) = FixedSample();
        TickColumns Decode(IReadOnlySet<string>? only) => ColumnCodec.Decode(blob, ColumnCodec.Encoding, list, only);
        Check(Decode(null).Count == list.Names.Count, "only=null は全部");
        var none = Decode(new HashSet<string>());
        Check(none.Count == 0 && none.TickCount == Synthetic.Fixed().Ticks, "only=[] は1本も返さず、tick数は分かる");
        var one = Decode(new HashSet<string> { "p1_pos_x" });
        Check(one.Count == 1 && one.Has("p1_pos_x"), "only=[1本] はその1本だけ");
        bool threw = false;
        try { _ = one["p1_pos_y"]; } catch (KeyNotFoundException) { threw = true; }
        Check(threw, "無い語を引いたら例外（既定値を返さない）");
    }

    private static void NegativeCompareRejectsEmptyAndTampered()
    {
        Console.WriteLine("[6] 否定: 突き合わせ側の0件と改竄");
        Check(!Parity.Compare([], []).Ok, "0件は「全部一致」ではなくNG");

        var row = new Parity.Row("T", 1, 0, 300, 4, 1200, new string('a', 64), new string('b', 64));
        Check(Parity.Compare([row], [row]).Ok, "同じ記録どうしはOK");

        var zero = row with { Words = 0 };
        Check(!Parity.Compare([zero], [zero]).Ok, "語数0の記録は、フィンガープリントが一致していてもNG");

        var flipped = row with { ColumnDigest = new string('a', 63) + "b" };
        Check(!Parity.Compare([row], [flipped]).Ok, "フィンガープリントが1文字違えばNG");

        Check(!Parity.Compare([row], []).Ok, "片方に無い記録はNG");
        Check(!Parity.Compare([], [row]).Ok, "もう片方に無い記録もNG");
    }

    // CRC-32の検算値: ASCIIの "123456789" → 0xCBF43926（zlibを含む多くの実装が使う標準値）。
    private static void Crc32CheckValue()
    {
        Console.WriteLine("[7] CRC-32の検算値");
        var check = Crc32.Compute(Encoding.ASCII.GetBytes("123456789"));
        Check(check == 0xCBF43926u, $"CRC-32の検算値が標準どおり（実測0x{check:X8}）");
    }

    // ------------------------------------------------------------------ DB

    private static void InTempFolder(Action<string> body)
    {
        var dir = Directory.CreateTempSubdirectory("th09_layer0_selftest_").FullName;
        try { body(dir); }
        catch (Exception e) { Check(false, $"途中で落ちた: {e.GetType().Name}: {e.Message}"); }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // 列の並びとレコードの中の位置をわざと違う順にする。2つを取り違えると検査が失敗する
    private static readonly Layer0Writer.FieldSlot[] SampleFields =
    [
        new("p1_b0_x", 2), new("seq_begin", 0), new("p1_b0_y", 3), new("round_frames", 1),
    ];

    private static readonly string[] WindowNames = ["ex0_x", "ex0_y", "p1_h0_x", "p1_h0_y"];

    private static uint[] SampleWords(int t) =>
        [(uint)(1000 + t), (uint)t, BitConverter.SingleToUInt32Bits(1.5f * t), BitConverter.SingleToUInt32Bits(200f - t)];

    private static Dictionary<string, uint[]> WindowColumns(int ticks) => WindowNames
        .Select((name, i) => (name, col: Enumerable.Range(0, ticks)
                                    .Select(t => BitConverter.SingleToUInt32Bits(t * 0.5f + i / 2)).ToArray()))
        .ToDictionary(p => p.name, p => p.col, StringComparer.Ordinal);

    private static Layer0Writer.Options SampleOptions(string db, Layer0OpenMode mode, int maxTicks = 16) =>
        new(DbPath: db, Mode: mode, RecordVersion: 14, Fields: SampleFields, MaxSegmentTicks: maxTicks);

    // セグメント2本（16 ＋ 14tick）と被弾窓1本を書く。
    private static (Layer0Writer.Stats Stats, Layer0Writer.HitWindowInfo Window) WriteSample(string db)
    {
        using var writer = Layer0Writer.Open(SampleOptions(db, Layer0OpenMode.Create));
        writer.BeginSession(7);
        writer.Add([.. Enumerable.Range(0, 30).Select(SampleWords)]);
        writer.EndSession();
        var info = writer.WriteHitWindow(7, 0, 1000, WindowColumns(20), new ColumnList(WindowNames), "[]",
                                         null, 0, 4, "rawf32-v1");
        return (writer.GetStats(), info);
    }

    private static long Scalar(string db, string sql)
    {
        using var conn = ReadOnlyDb.Open(db);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static void Sql(string db, string sql, params (string Name, object Value)[] args)
    {
        using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = db,
            Pooling = false,
            DefaultTimeout = Layer0Schema.BusyTimeoutMs / 1000,
        }.ToString());
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }

    private static bool SegmentMatches(Layer0Reader reader, long no, int from, int ticks)
    {
        var seg = reader.ReadSegment(7, no)!;
        var cols = seg.Decode();
        return seg.TickCount == ticks && seg.RecordVersion == 14 && cols.Count == SampleFields.Length
               && SampleFields.All(f => cols[f.Name].AsSpan().SequenceEqual(
                      Enumerable.Range(from, ticks).Select(t => SampleWords(t)[f.WordIndex]).ToArray()));
    }

    private static void WriterAndReaderRoundTrip() => InTempFolder(dir =>
    {
        Console.WriteLine("[8] 書いた行を読み戻す");
        var db = Path.Combine(dir, "layer0.db");
        var (stats, info) = WriteSample(db);
        Check(stats.Segments == 2 && stats.VerifyChecked == 2 && stats.VerifyFailures == 0,
              $"セグメント2本を書いて2本を読み戻した（{stats.Segments}本 / 読み戻し{stats.VerifyChecked}本 / 失敗{stats.VerifyFailures}本）");
        Check(info.Verified && info.VerifyError is null && info.TickCount == 20,
              "被弾窓1本を書いて読み戻した " + info.VerifyError);
        Check(Scalar(db, "SELECT COUNT(*) FROM column_lists") == 2, "名前の一覧は主リングと被弾窓の2行だけ");

        using (var writer = Layer0Writer.Open(SampleOptions(db, Layer0OpenMode.Append)))
        {
            writer.BeginSession(8);
            writer.Add([SampleWords(0)]);
            writer.EndSession();
        }
        Check(Scalar(db, "SELECT COUNT(*) FROM column_lists") == 2
              && Scalar(db, "SELECT COUNT(*) FROM session_ticks") == 3,
              "追記で同じ一覧を足し直さない");

        using (var reader = new Layer0Reader(db))
        {
            Check(SegmentMatches(reader, 0, 0, 16) && SegmentMatches(reader, 1, 16, 14),
                  "セグメントの列が書いた値と同じ");
            var win = reader.ReadWindow(7, 0)!;
            var cols = win.Decode();
            var want = WindowColumns(20);
            Check(win.TickCount == 20 && cols.Count == 4 && want.All(kv => cols[kv.Key].AsSpan().SequenceEqual(kv.Value)),
                  "被弾窓の列が書いた値と同じ");
        }

        var (checkedCount, failed, _) = Layer0Writer.Recheck(db, TextWriter.Null);
        Check(checkedCount == 3 && failed == 0, $"読み戻し（{checkedCount}本のうち{failed}本が失敗）");

        var removed = Layer0Delete.DeleteSessions(db, [7]);
        Check(removed == 3 && Scalar(db, "SELECT COUNT(*) FROM column_lists") == 2,
              $"マッチを消しても一覧は残る（消えた{removed}行）");
    });

    private static void QueuedWindowsAreAllWritten() => InTempFolder(dir =>
    {
        Console.WriteLine("[8-B] 別のスレッドで符号化した被弾窓");
        var db = Path.Combine(dir, "layer0.db");
        var list = new ColumnList(WindowNames);
        var done = new List<(long No, bool Ok, bool SameThread)>();
        int mine = Environment.CurrentManagedThreadId, early;
        using (var writer = Layer0Writer.Open(SampleOptions(db, Layer0OpenMode.Create)))
        {
            void Queue(long no) => writer.QueueHitWindow(7, no, 1000 + no, () => WindowColumns(20 + (int)no), list, "[]", null, 0, 4, "rawf32-v1",
                (info, exc) => done.Add((no, exc is null && info is { VerifyError: null } && info.WindowNo == no, Environment.CurrentManagedThreadId == mine)));
            for (int no = 0; no < 10; no++) Queue(no);
            early = done.Count;
            Check(writer.NextHitWindowNo(7) == 10, "次の番号は、書き終えていない分も数える");
            // 3番は既に書いてあるので失敗する。失敗が知らされ、次の10番は書けることを検査する
            Queue(3);
            Queue(10);
        }
        Check(early is >= 2 and <= 10, $"待たせるのは8本まで（10本を頼んだ時点で{early}本を書いた）");
        Check(done.Select(d => d.No).SequenceEqual([0L, 1, 2, 3, 4, 5, 6, 7, 8, 9, 3, 10]) && done.All(d => d.SameThread), "頼んだ順に、頼んだスレッドで知らせる");
        Check(done.Select(d => d.Ok).SequenceEqual([true, true, true, true, true, true, true, true, true, true, false, true]), "同じ番号の2本目だけが失敗になる");
        using var reader = new Layer0Reader(db);
        Check(Enumerable.Range(0, 11).All(no => reader.ReadWindow(7, no)!.Decode() is var cols
                                               && WindowColumns(20 + no).All(kv => cols[kv.Key].AsSpan().SequenceEqual(kv.Value))), "閉じるまでに全部を書き、値も同じ");
    });

    private static void ColumnListAndRowStayTogether() => InTempFolder(dir =>
    {
        Console.WriteLine("[9] 名前の一覧と、それを指す行は片方だけ残らない");
        var db = Path.Combine(dir, "layer0.db");
        Layer0Writer.Open(SampleOptions(db, Layer0OpenMode.Create)).Dispose();
        Sql(db, "CREATE TRIGGER fail_ticks BEFORE INSERT ON session_ticks BEGIN SELECT RAISE(ABORT,'x'); END");
        Sql(db, "CREATE TRIGGER fail_hits BEFORE INSERT ON session_hit_windows BEGIN SELECT RAISE(ABORT,'x'); END");

        int thrown = 0;
        using (var writer = Layer0Writer.Open(SampleOptions(db, Layer0OpenMode.Append)))
        {
            writer.BeginSession(7);
            writer.Add([SampleWords(0)]);
            try { writer.EndSession(); }
            catch (SqliteException) { thrown++; }
            try
            {
                writer.WriteHitWindow(7, 0, 0, WindowColumns(3), new ColumnList(WindowNames), "[]",
                                      null, 0, 4, "rawf32-v1");
            }
            catch (SqliteException) { thrown++; }
        }
        Check(thrown == 2, "行を足すのに失敗する状況を作れている");
        Check(Scalar(db, "SELECT COUNT(*) FROM column_lists") == 0, "行を足せなければ一覧も残らない");

        Sql(db, "DROP TRIGGER fail_ticks");
        var log = new StringWriter();
        using (var writer = Layer0Writer.Open(SampleOptions(db, Layer0OpenMode.Append), log))
        {
            writer.BeginSession(7);
            writer.Add([SampleWords(0)]);
            writer.EndSession();
        }
        using (var conn = ReadOnlyDb.Open(db))
            Check(Layer0Writer.VerifySegment(conn, 7, 0, 1) is null, "原因が無くなれば書ける");
        Sql(db, "DELETE FROM column_lists");
        using (var conn = ReadOnlyDb.Open(db))
            Check(Layer0Writer.VerifySegment(conn, 7, 0, 1) is not null, "一覧の行が無ければ読み戻しが失敗になる");
    });

    private static bool RefusesOld(Action open)
    {
        try { open(); return false; }
        catch (Layer0OldFormatException e) { return e.Message.Contains(Layer0Format.OldFormatMessage); }
        catch (Exception) { return false; }
    }

    private static void NegativeOldFormatIsRefused() => InTempFolder(dir =>
    {
        Console.WriteLine("[10] 否定: 前の形式の記録は断る");
        var db = Path.Combine(dir, "old.db");
        // 前の形式の表（列名の一覧の表がない）。印はあるので形式を調べないと追記できてしまう
        Sql(db, "CREATE TABLE session_ticks (session_id INTEGER NOT NULL, segment_no INTEGER NOT NULL,"
                + " tick_count INTEGER NOT NULL, field_order TEXT NOT NULL, blob BLOB NOT NULL,"
                + " PRIMARY KEY (session_id, segment_no))");
        Sql(db, "CREATE TABLE session_hit_windows (session_id INTEGER NOT NULL, window_no INTEGER NOT NULL,"
                + " PRIMARY KEY (session_id, window_no))");
        Sql(db, "CREATE TABLE hit_window_features (session_id INTEGER NOT NULL)");
        Sql(db, Layer0Stamp.CreateSql);
        Sql(db, "INSERT INTO session_ticks VALUES(7,0,1,'{}',x'00')");

        Check(RefusesOld(() => new Layer0Reader(db).Dispose()), "読む側が断る");
        Check(RefusesOld(() => Layer0Writer.Open(SampleOptions(db, Layer0OpenMode.Append)).Dispose()), "追記が断る");
        Check(RefusesOld(() => Layer0Writer.Recheck(db, TextWriter.Null)), "読み戻しが断る");
        Check(RefusesOld(() => Layer0Stamp.Press(db, "selftest")), "印を押す側が断る");
        var state = Layer0Stamp.Inspect(db);
        Check(state.OldFormat && !state.IsLayer0, "見た姿にも前の形式と出る");
        Check(Scalar(db, "SELECT COUNT(*) FROM " + Layer0Stamp.Table) == 0, "断った後のファイルに行を足していない");
        Check(Layer0Delete.DeleteSessions(db, [7]) == 1, "前の形式でもマッチは消せる");

        var now = Path.Combine(dir, "new.db");
        Layer0Writer.Open(SampleOptions(now, Layer0OpenMode.Create)).Dispose();
        using (new Layer0Reader(now)) { }
        Check(!Layer0Stamp.Inspect(now).OldFormat && Layer0Stamp.Inspect(now).IsLayer0, "今の形式は断らない");
        var other = Path.Combine(dir, "other.db");
        Sql(other, "CREATE TABLE something (a INTEGER)");
        Check(!Layer0Stamp.Inspect(other).OldFormat, "Layer 0でないファイルを前の形式と言わない");
    });

    // ------------------------------------------------------------------ --serve

    // 応答を先頭から順に読む。okなら列の値、errorなら理由の行。
    private static List<(string Head, uint[][] Columns)> Answers(byte[] bytes)
    {
        var list = new List<(string, uint[][])>();
        int at = 0;
        while (at < bytes.Length)
        {
            int end = Array.IndexOf(bytes, (byte)'\n', at);
            var head = Encoding.UTF8.GetString(bytes, at, end - at);
            at = end + 1;
            uint[][] columns = [];
            var parts = head.Split(' ');
            if (parts[0] == "ok")
            {
                int ticks = int.Parse(parts[1]);
                columns = new uint[int.Parse(parts[2])][];
                for (int i = 0; i < columns.Length; i++, at += 4 * ticks)
                {
                    columns[i] = new uint[ticks];
                    for (int t = 0; t < ticks; t++)
                        columns[i][t] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + 4 * t));
                }
            }
            list.Add((head, columns));
        }
        return list;
    }

    private static void ServeAnswers() => InTempFolder(dir =>
    {
        Console.WriteLine("[11] --serveの応答");
        var db = Path.Combine(dir, "layer0.db");
        WriteSample(db);
        // 2本目のセグメントを壊す。
        Sql(db, "UPDATE session_ticks SET blob=$b WHERE session_id=7 AND segment_no=1", ("$b", new byte[] { 1, 2, 3 }));

        string[] asks =
        [
            "segment 7 0 *",
            "segment 7 0 p1_b0_y seq_begin p1_b0_y",
            "window 7 0 *",
            "segment 7 1 *",
            "segment 7 9 *",
            "window 7 9 *",
            "segment 7 0 nosuch",
            "segment 7 0",
            "table 7 0 *",
            "",
            "segment 7 0 seq_begin",
        ];
        var output = new MemoryStream();
        using (var reader = new Layer0Reader(db))
            Layer0Serve.Run(reader, new StringReader(string.Join("\r\n", asks) + "\r\n"), output);
        var got = Answers(output.ToArray());
        Check(got.Count == asks.Length, $"頼み1行に応答1つ（頼み{asks.Length}行に応答{got.Count}つ）");
        if (got.Count != asks.Length) return;

        uint[] Words(int word) => Enumerable.Range(0, 16).Select(t => SampleWords(t)[word]).ToArray();
        bool Same(uint[][] columns, params uint[][] want) =>
            columns.Length == want.Length && columns.Zip(want).All(p => p.First.AsSpan().SequenceEqual(p.Second));

        Check(got[0].Head == "ok 16 4" && Same(got[0].Columns, Words(2), Words(0), Words(3), Words(1)),
              "*は一覧の順に全部返す");
        Check(got[1].Head == "ok 16 3" && Same(got[1].Columns, Words(3), Words(0), Words(3)), "頼んだ順に返す");
        var window = WindowColumns(20);
        Check(got[2].Head == "ok 20 4" && Same(got[2].Columns, [.. WindowNames.Select(n => window[n])]),
              "被弾窓を返す");
        Check(got.Skip(3).Take(7).All(a => a.Head.StartsWith("error ", StringComparison.Ordinal)),
              "壊れたblob・無い行・無い列・形の違う頼みはerrorの1行");
        Check(got[6].Head.Contains("nosuch"), "無い列は名前を言う");
        Check(got[10].Head == "ok 16 1" && Same(got[10].Columns, Words(0)), "errorの後も次の頼みに応える");
    });

    // ------------------------------------------------------------------ ファイル

    private static void FailedCreateLeavesNoFile() => InTempFolder(dir =>
    {
        Console.WriteLine("[12] 新規作成に失敗したら、印の無いファイルを残さない");
        var db = Path.Combine(dir, "layer0.db");
        // -walの場所にフォルダを置くとDBのファイルを作った後の書き込みで失敗する
        Directory.CreateDirectory(db + "-wal");
        var threw = false;
        try { Layer0Writer.Open(SampleOptions(db, Layer0OpenMode.Create)).Dispose(); }
        catch (SqliteException) { threw = true; }
        Check(threw, "作成が失敗する状況を作れている");
        Check(!File.Exists(db), "失敗した作成は本体を残さない");

        Directory.Delete(db + "-wal");
        Layer0Writer.Open(SampleOptions(db, Layer0OpenMode.Create)).Dispose();
        Layer0Writer.Open(SampleOptions(db, Layer0OpenMode.Append)).Dispose();
        Check(File.Exists(db), "原因が無くなれば同じ場所へ作成して追記できる");

        Directory.CreateDirectory(db + "-wal");
        var appendThrew = false;
        try { Layer0Writer.Open(SampleOptions(db, Layer0OpenMode.Append)).Dispose(); }
        catch (SqliteException) { appendThrew = true; }
        Check(appendThrew && File.Exists(db), "追記に失敗しても既にあるファイルは消さない");
    });

    private static void CompactChecksTheTempDrive() => InTempFolder(dir =>
    {
        Console.WriteLine("[13] 一時フォルダが別のドライブなら、そちらの空きも見る");
        var db = Path.Combine(dir, "layer0.db");
        Layer0Writer.Open(SampleOptions(db, Layer0OpenMode.Create)).Dispose();
        // DBとは違うドライブ文字。空き容量は渡した関数が答えるので実在しなくてよい
        var other = db.StartsWith("Z:", StringComparison.OrdinalIgnoreCase) ? @"Y:\tmp\" : @"Z:\tmp\";

        var shortTemp = Layer0Delete.Compact(db, p => p == other ? 0 : long.MaxValue / 4, other);
        Check(shortTemp.Outcome == Layer0Delete.CompactOutcome.NotEnoughSpace && shortTemp.FreeBytes == 0,
              "一時フォルダ側の空きが足りなければ縮めない");
        var enough = Layer0Delete.Compact(db, static _ => long.MaxValue / 4, other);
        Check(enough.Outcome == Layer0Delete.CompactOutcome.Compacted, "両方に空きがあれば縮める");
    });
}
