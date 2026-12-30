using System.Buffers.Binary;
using System.Text;
using TH09.Generated; // .NETのcp932にない文字の表（Cp932Extra）

namespace TH09.Replay;

/// <summary>リプレイの復号の検査（<c>th09_replay --selftest</c>）。検査用のリプレイを自分で組み立てるので本物のリプレイもPythonも要らない。</summary>
/// <remarks>
/// 正しい入力が通ることのほかに、間違ったものを見つけられることも検査する。通ることだけを見ていると比べ方が甘くなっても気づけないため。
/// 1. LZSSの展開を省いた復号と1バイトを変えたリプレイは不一致になる
/// 2. 比べたリプレイが0本なら合格にしない
/// 3. <c>PyStrip</c>の代わりに<c>string.Trim()</c>を使うと結果が違う。<c>Cp932Extra</c>を使わない変換も結果が違う
/// 4. 壊れたLZSSのデータと壊れたファイルは例外になる
/// </remarks>
public static class SelfTest
{
    private static int _failures;
    private static int _skips;

    private static void Check(bool cond, string msg)
    {
        Console.WriteLine((cond ? "  ok   " : "  FAIL ") + msg);
        if (!cond) _failures++;
    }

    private static void Skip(string msg)
    {
        Console.WriteLine("  SKIP " + msg);
        _skips++;
    }

    private static void Head(string title) => Console.WriteLine("\n=== " + title + " ===");

    /// <summary>全部の検査を実行して終了コード（0 = 合格）を返す。</summary>
    /// <param name="realReplay">本物のリプレイのパス。渡すと本物でも不一致を見つけられるかを検査する。</param>
    public static int Run(string? realReplay)
    {
        _failures = 0;
        _skips = 0;
        SuiteConstants();
        SuiteDecrypt06();
        SuiteUnlzssEdges();
        SuiteCp932();
        SuiteCp932ExtraTable();
        SuiteStrip();
        SuiteSynthetic();
        SuiteBrokenFile();
        SuiteNegativeLegacyNoLzss(realReplay);
        SuiteNegativeOneByte(realReplay);
        SuiteComparator();
        _failures += HiganMarkSelfTest.Run();
        _failures += ReplayKeySelfTest.Run();

        Console.WriteLine();
        if (_failures > 0)
        {
            Console.WriteLine($"FAILED: {_failures}件");
            return 1;
        }
        Console.WriteLine(_skips > 0 ? $"PASS（ただしSKIP {_skips}件）" : "すべてPASS");
        return 0;
    }

    // -----------------------------------------------------------------------
    private static void SuiteConstants()
    {
        Head("構造定数の整合");
        Check(ReplayDecode.HeaderOff == 0xC0,
            $"リプレイヘッダは0xC0（生ヘッダ24 + 復号済み前置き168）: 0x{ReplayDecode.HeaderOff:X}");
        Check(ReplayDecode.FileHdrStagePtrs + 4 * ReplayDecode.StagePtrCount * 2 == ReplayDecode.HeaderOff,
            "stage_offsets[20] + unknown_offsets[20]でちょうど0xC0に届く");
        Check(ReplayDecode.StageOffPair == ReplayDecode.StageOffRngSeed && ReplayDecode.StageOffRngSeed == 0x04,
            "pairとrng_seedは同じ +0x04を指す");
        Check(ReplayDecode.StageOffLives + 1 < ReplayDecode.StageBodySize && ReplayDecode.StageBodySize <= ReplayDecode.StageOffFieldId,
            $"Stageの読み取り長0x{ReplayDecode.StageBodySize:X}はlivesを含み、field_id(+0x0C) には掛からない");
        Check((1 << ReplayDecode.LzssIndexSize) == 8192 && ReplayDecode.LzssLengthSize == 4
              && ReplayDecode.LzssMinLength == 3 && ReplayDecode.LzssInitialWriteIndex == 1,
            "ZUN_LZSS_PARAMSが基準の値{13,4,3,1}と同じ");
        Check(ReplayDecode.HeaderOffName == 206 && ReplayDecode.HeaderOffDate == 196 && ReplayDecode.HeaderOffDiff == 215,
            $"名前は展開後バッファの +14（絶対{ReplayDecode.HeaderOffName}）/ 日付 +4 / 難易度 +23");
    }

    private static void SuiteDecrypt06()
    {
        Head("decrypt06（基準の復号の移植）");
        // 暗号化は復号の逆。鍵を足してから鍵を7増やす。復号して元に戻ることを見る（鍵もバイトも256で0に戻る）
        var plain = new byte[256 * 3];
        for (int i = 0; i < plain.Length; i++) plain[i] = (byte)(i & 0xFF);
        byte k0 = 0x9B;
        var enc = (byte[])plain.Clone();
        byte k = k0;
        for (int i = 0; i < enc.Length; i++) { enc[i] = (byte)(enc[i] + k); k = (byte)(k + 7); }
        ReplayDecode.Decrypt06(enc, k0);
        Check(enc.AsSpan().SequenceEqual(plain), "自前で暗号化した列を元に戻せる（鍵は256で回る）");

        var part = Encoding.ASCII.GetBytes("ABCDEF");
        ReplayDecode.Decrypt06(part, 1, start: 2);
        Check(part[0] == (byte)'A' && part[1] == (byte)'B' && part[2] != (byte)'C',
            $"startより前は触らない（実際{Encoding.Latin1.GetString(part)}）");
    }

    // 展開の検査に使う入力。例外になるはずのものはmustFailに名前がある。ほかは結果を表示するだけ
    private static readonly (string Label, byte[] Data)[] LzssCases =
    [
        ("空", []),
        ("終端のみ", [0x00, 0x00]),
        ("0埋め8バイト", [0, 0, 0, 0, 0, 0, 0, 0]),
        ("literalだけ", [.. Enumerable.Repeat((byte)0xFF, 16)]),
        ("乱雑", [.. Enumerable.Range(0, 200).Select(i => (byte)i)]),
        ("1バイト", [0x80]),
    ];

    private static void SuiteUnlzssEdges()
    {
        Head("unlzssの端（壊れた入力・境界）");
        var mustFail = new HashSet<string> { "0埋め8バイト" };
        foreach (var (label, data) in LzssCases)
        {
            string shown;
            bool threw = false;
            try { shown = ReplayDecode.Unlzss(data).Length + "バイト展開"; }
            catch (InvalidDataException) { shown = "例外:InvalidDataException"; threw = true; }
            if (mustFail.Contains(label))
                Check(threw, $"{label}は例外（末尾のビットを使い切れない。実際{shown}）");
            else
                Console.WriteLine($"      {label}: {shown}");
        }

        // 展開した中身まで決めてある入力。そのままのA・そのままのB・位置1から3バイト（書いたばかりのAも読む）・位置100から4バイト（まだ書いていないので0）・終わりの印の順
        // 書き込みを始める位置・最短の長さ・輪の初期値のどれが変わっても中身が変わる
        byte[] lzss = [0xA0, 0xD0, 0x80, 0x01, 0x00, 0x19, 0x04];
        byte[] expected = [0x41, 0x42, 0x41, 0x42, 0x41, 0x00, 0x00, 0x00, 0x00];
        byte[]? got = null;
        try { got = ReplayDecode.Unlzss(lzss); }
        catch (InvalidDataException) { }
        Check(got is not null && got.AsSpan().SequenceEqual(expected),
            "固定の入力7バイトが 41 42 41 42 41 00 00 00 00 に展開される（実際"
            + (got is null ? "例外" : Convert.ToHexString(got)) + "）");
        // この入力は68ビットで終わる。10バイト（80ビット）なら12ビット余るので例外になる。9バイト（72ビット）なら余りが4ビットなので通る
        bool Throws(byte[] data)
        {
            try { ReplayDecode.Unlzss(data); return false; }
            catch (InvalidDataException) { return true; }
        }
        Check(Throws([.. lzss, 0x00, 0x00, 0x00]), "終わりの印の後ろに1バイト以上余ると例外");
        Check(!Throws([.. lzss, 0x00, 0x00]), "余りが1バイト未満なら例外にしない（最後のバイトの詰め物）");
    }

    private static void SuiteCp932()
    {
        Head("cp932（InvariantGlobalizationと両立するか）");
        var (ok, decoded) = ReplayDecode.SelfCheckCp932();
        Check(ok, $"0x93 0x8C 0x95 0xFB → 東方（実際{decoded}）");
        // 本物のリプレイの名前はASCIIだけなので半角カナも読めるかを別に見る
        Check(ReplayDecode.Text([0xB1, 0xB2, 0xB3]) == "ｱｲｳ",
            "半角カナ0xB1 0xB2 0xB3 → ｱｲｳ（単バイト域もcp932として読めている）");

        // .NETの変換をそのまま使うと、81 20がまとめて1つのU+FFFDになり空白が消える
        Check(ReplayDecode.DecodeCp932([0x81, 0x20, 0x93, 0x8C]) == "� 東",
            "先導バイト + 不正な後続は「先導1バイトだけ捨てて読み直す」"
            + $"（81 20 93 8C → 実際{Quote(ReplayDecode.DecodeCp932([0x81, 0x20, 0x93, 0x8C]))}）");

        // 2バイト文字の1バイト目になるバイトがPythonのcp932と同じか
        var leads = ReplayDecode.Cp932Table().Take(256)
            .Where(l => l.EndsWith("	FFFD", StringComparison.Ordinal))
            .Select(l => Convert.ToInt32(l[..2], 16)).ToList();
        var expected = Enumerable.Range(0x81, 0x9F - 0x81 + 1).Concat(Enumerable.Range(0xE0, 0xFC - 0xE0 + 1)).ToList();
        Check(leads.SequenceEqual(expected),
            $"先導バイトは0x81-0x9Fと0xE0-0xFCの60個（実際{leads.Count}個）");
    }

    // Cp932Extraの3つの範囲から1つずつ選んである。1つの範囲だけが正しくても通らないようにするため
    private static readonly (byte Lead, byte Trail, string Want, string Where)[] Cp932ExtraProbes =
    [
        (0xEE, 0xE0, "髙", "0xED40-0xEEFC（NEC選定IBM拡張。人名用字）"),
        (0x87, 0x90, "≒", "0x8790-0x879C（NEC特殊文字）"),
        (0xFA, 0x4A, "Ⅰ", "0xFA4A-0xFA5B（IBM拡張）"),
    ];

    /// <summary><see cref="ReplayDecode.DecodeCp932"/>から<c>Cp932Extra</c>を調べる処理だけを除いたもの。</summary>
    /// <remarks><c>Cp932Extra</c>がないと読めない文字があることを同じ入力で見るために使う。</remarks>
    public static string LegacyDecodeCp932WithoutTable(ReadOnlySpan<byte> raw)
    {
        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length;)
        {
            if (LegacyIsLead(raw[i]) && i + 1 < raw.Length)
            {
                var pair = LegacyCp932.GetString(raw.Slice(i, 2));
                if (pair.Length == 1 && pair[0] != '�')
                {
                    sb.Append(pair);
                    i += 2;
                    continue;
                }
                sb.Append('�');
                i += 1;
                continue;
            }
            sb.Append(LegacyCp932.GetString(raw.Slice(i, 1)));
            i += 1;
        }
        return sb.ToString();
    }

    private static readonly Encoding LegacyCp932 = MakeLegacyCp932();

    private static Encoding MakeLegacyCp932()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(932, EncoderFallback.ReplacementFallback,
                                    new DecoderReplacementFallback("�"));
    }

    private static bool LegacyIsLead(byte b) =>
        LegacyCp932.GetString([b]) is { Length: 1 } s && s[0] == '�';

    /// <summary>1バイト目と2バイト目の全部の組み合わせ（60 × 256 = 15,360組）のうち正しい1文字になる数を数える。</summary>
    private static int CountOneCharPairs(Func<byte[], string> decode)
    {
        int n = 0;
        for (int lead = 0; lead < 256; lead++)
        {
            if (!LegacyIsLead((byte)lead)) continue;
            for (int trail = 0; trail < 256; trail++)
            {
                var s = decode([(byte)lead, (byte)trail]);
                if (s.Length == 1 && s[0] != '�') n++;
            }
        }
        return n;
    }

    private static void SuiteCp932ExtraTable()
    {
        Head("cp932の写像表（.NETのCP932表に無いセルを 基準から埋める）");

        foreach (var (lead, trail, want, where) in Cp932ExtraProbes)
        {
            var got = ReplayDecode.DecodeCp932([lead, trail]);
            Check(got == want, $"{lead:X2} {trail:X2} → {want}（実際{Quote(got)}）／ {where}");
        }

        // Cp932Extraを使わないと同じ3つの入力が読めないこと
        foreach (var (lead, trail, want, _) in Cp932ExtraProbes)
        {
            var old = LegacyDecodeCp932WithoutTable([lead, trail]);
            Check(old != want && old.Length >= 1 && old[0] == '�',
                $"表を引かないコピーでは{lead:X2} {trail:X2}が{want}にならない（実際{Quote(old)}）");
        }

        // 全部の組み合わせで数える
        int pairs = 60 * 256;
        int now = CountOneCharPairs(b => ReplayDecode.DecodeCp932(b));
        int old2 = CountOneCharPairs(b => LegacyDecodeCp932WithoutTable(b));
        Check(now == 9604,
            $"いまの実装は{pairs}組のうち{now}組が1文字になる（基準のcp932と同じ9,604を期待）");
        Check(old2 == 9206,
            $"表を引かないコピーでは{pairs}組のうち{old2}組しか1文字にならない（9,206を期待）");
        Check(now - old2 == 398,
            $"差はちょうど398組（実際{now - old2}）——cp932の写像表を足す前後で数えた差と同じ");
        Check(Cp932Extra.Count == 405 && Cp932Extra.RangeCellCount == 476,
            $"写像表は3範囲{Cp932Extra.RangeCellCount}セルのうち{Cp932Extra.Count}件"
            + "（405のうち398件が .NETと食い違っていたもの / 残り7件は元から一致していて同じ文字を上書きする）");

        // Cp932Extraに入っているのは3つの範囲だけ。ほかの文字は.NETの表で読む
        Check(!Cp932Extra.TryGet((0x93 << 8) | 0x8C, out _),
            "写像表は3範囲の外を持たない（0x93 0x8C =「東」は .NETの表から出る）");
    }

    private static void SuiteStrip()
    {
        Head("基準のstr.strip() との一致（string.Trim() では足りない）");
        const string s = "\u001cMako\u001c";
        Check(ReplayDecode.PyStrip(s) == "Mako", $"U+001Cを削る（実際{Quote(ReplayDecode.PyStrip(s))}）");
        // string.Trim()だとU+001Cが残る
        Check(s.Trim() != "Mako",
            $"string.Trim() はU+001Cを削らない ＝ PyStripが要る（実際{Quote(s.Trim())}）");
        Check(ReplayDecode.PyStrip(" \t\r\n　A　\n ") == "A", "全角スペース・タブ・改行はどちらでも削る");
    }

    // ----------------------------------------------------------------------- 合成リプレイ（csharp/tools/gen_synthetic_replays.pyも同じ組み立てで作る）

    /// <summary>どのバイトもコピーを使わずそのまま書くLZSSのデータを作る。検査用のリプレイを組み立てるのに使う。</summary>
    /// <remarks>
    /// 終わりの印がちょうどバイトの境目で終わる長さだけを受け付ける。
    /// 1バイトは9ビットで終わりの印は14ビットになるので 9n + 14 ≡ 0 (mod 8)、つまり長さを8で割った余りが2のときだけ。
    /// </remarks>
    public static byte[] LzssEncodeLiterals(ReadOnlySpan<byte> body)
    {
        if (body.Length % 8 != 2)
            throw new ArgumentException($"literal専用の符号化はバイト数 ≡ 2 (mod 8) でないと閉じない: {body.Length}");
        var bits = new List<byte>();
        int acc = 0, nacc = 0;
        void Put(int value, int width)
        {
            for (int i = width - 1; i >= 0; i--)
            {
                acc = (acc << 1) | ((value >> i) & 1);
                if (++nacc == 8) { bits.Add((byte)acc); acc = 0; nacc = 0; }
            }
        }
        foreach (var b in body) { Put(1, 1); Put(b, 8); }
        Put(0, 1);
        Put(0, ReplayDecode.LzssIndexSize);
        if (nacc != 0) throw new InvalidOperationException("ビット境界で閉じなかった（長さの条件が誤っている）");
        return [.. bits];
    }

    /// <summary>検査用のリプレイを組み立てる。<paramref name="stages"/>は面の番号と面ごとの構造体（16バイト）。</summary>
    public static byte[] BuildSyntheticRpy(byte[] date, byte[] name, byte difficulty,
                                           IReadOnlyList<(int Index, byte[] Bytes)> stages, byte key = 0x5A)
    {
        // 展開したデータ。先頭は復号後のバッファの192バイト目（0xC0）になる
        var body = new List<byte>();
        body.AddRange(new byte[4]);                                   // 使い道の分からない4バイト
        body.AddRange(Fixed(date, ReplayDecode.HeaderLenDate));
        body.AddRange(Fixed(name, ReplayDecode.HeaderLenName));
        body.Add(difficulty);
        var offsets = new uint[ReplayDecode.StagePtrCount];
        foreach (var (index, bytes) in stages)
        {
            offsets[index] = (uint)(ReplayDecode.HeaderOff + body.Count);
            body.AddRange(bytes);
        }
        while (body.Count % 8 != 2) body.Add(0x00);                   // LzssEncodeLiteralsが受け付ける長さにする

        var prefix = new byte[ReplayDecode.DecryptedPrefixSize];
        for (int i = 0; i < offsets.Length; i++)
        {
            // 面ごとの構造体の位置の表は復号後のバッファの0x20にある。前置きは24バイト目から始まるのでprefix[8]がその位置になる
            BinaryPrimitives.WriteUInt32LittleEndian(
                prefix.AsSpan(ReplayDecode.FileHdrStagePtrs - ReplayDecode.HeaderSize + i * 4, 4), offsets[i]);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(
            prefix.AsSpan(ReplayDecode.OffBodySize - ReplayDecode.HeaderSize, 4), (uint)body.Count);

        var lz = LzssEncodeLiterals([.. body]);
        var enc = new byte[prefix.Length + lz.Length];
        prefix.CopyTo(enc, 0);
        lz.CopyTo(enc, prefix.Length);

        var raw = new byte[ReplayDecode.HeaderSize + enc.Length];
        "T9RP"u8.CopyTo(raw);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(ReplayDecode.HeaderOffCompSize, 4), (uint)raw.Length);
        raw[21] = key;
        BinaryPrimitives.WriteUInt32LittleEndian(
            raw.AsSpan(ReplayDecode.HeaderOffChecksum, 4), ReplayDecode.Checksum(raw, enc));

        // 復号の逆（鍵を足してから鍵を7増やす）で暗号化して生ヘッダの後ろに置く
        byte k = key;
        for (int i = 0; i < enc.Length; i++) { enc[i] = (byte)(enc[i] + k); k = (byte)(k + 7); }
        enc.CopyTo(raw, ReplayDecode.HeaderSize);
        return raw;
    }

    private static byte[] Fixed(byte[] src, int size)
    {
        var b = new byte[size];
        src.AsSpan(0, Math.Min(src.Length, size)).CopyTo(b);
        return b;
    }

    /// <summary>面ごとの構造体を作る。<c>+0x0C</c>の背景のIDまで入る16バイト。</summary>
    public static byte[] StageBytes(uint score, ushort pair, byte shot, bool ai, byte lives, uint fieldId)
    {
        var b = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(ReplayDecode.StageOffScore, 4), score);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(ReplayDecode.StageOffRngSeed, 2), pair);
        b[ReplayDecode.StageOffShot] = shot;
        b[ReplayDecode.StageOffAi] = (byte)(ai ? 0x01 : 0xFE); // CPUかはbit0だけで決まる。ほかのビットが全部1でもfalseになることを見るため0xFEにする
        b[ReplayDecode.StageOffLives] = lives;
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(ReplayDecode.StageOffFieldId, 4), fieldId);
        return b;
    }

    private static void SuiteSynthetic()
    {
        Head("合成リプレイを最後まで通す（復号 → LZSS展開 → 名前 → stage）");
        using var tmp = new TempDir();
        var rpy = Path.Combine(tmp.Path, "synth_story.rpy");
        File.WriteAllBytes(rpy, BuildSyntheticRpy(
            Encoding.ASCII.GetBytes("26/08/25"),
            Encoding.ASCII.GetBytes("Mako"),
            difficulty: 3,
            stages: [(0, StageBytes(0x11223344, 0xBEEF, 13, ai: true, lives: 2, fieldId: 5))]));

        var r = ReplayDecode.DecodeReplay(rpy);
        Check(r.Status == "decoded", $"status = decoded（実際{r.Status} / {r.Error}）");
        Check(r.Name == "Mako" && r.Date == "26/08/25" && r.Difficulty == 3,
            $"名前・日付・難易度（実際{Quote(r.Name)} / {Quote(r.Date)} / {r.Difficulty}）");
        Check(r.Mode == 0 && r.P1Char == 13 && r.P2Char is null, $"mode/p1_char/p2_char（実際{r.Mode}/{r.P1Char}/{r.P2Char}）");
        Check(r.Stages.Count == 1, $"stage 1面（実際{r.Stages.Count}）");
        if (r.Stages.Count == 1)
        {
            var s = r.Stages[0];
            Check(s.Score == 0x11223344L * 10, $"scoreは内部値 ×10（実際{s.Score}）");
            Check(s.Pair == 0xBEEF && s.RngSeed == 0xBEEF, $"pairとrng_seedは同じ2バイト（実際{s.Pair}/{s.RngSeed}）");
            Check(s.Shot == 13, $"shotは +1しない（実際{s.Shot}）");
            Check(s.Ai, "aiは +0x07のbit0");
            Check(s.Lives == 2, $"lives（実際{s.Lives}）");
            // 相手のキャラクターは対になる面（番号10）から取る。このリプレイにはその面がないのでnullになる
            // 背景のIDは相手のキャラクターとは関係がない。渡した5のまま残る
            Check(s.Opponent is null, $"相方の面（index 10）が無いのでopponentはnull（実際{s.Opponent}）");
            Check(s.FieldId == 5, $"field_idは生値のまま残る（実際{s.FieldId}）");
        }
        // bit0が0ならほかのビットが立っていてもCPUとみなさない
        var rpy2 = Path.Combine(tmp.Path, "synth_ai0.rpy");
        File.WriteAllBytes(rpy2, BuildSyntheticRpy(
            Encoding.ASCII.GetBytes("26/08/25"), Encoding.ASCII.GetBytes("Mako"), 4,
            [(0, StageBytes(1, 2, 3, ai: false, lives: 1, fieldId: 15))]));
        var r2 = ReplayDecode.DecodeReplay(rpy2);
        Check(r2.Stages.Count == 1 && !r2.Stages[0].Ai, "0xFEでもaiはfalse（bit0以外は見ない）");
        Check(r2.Stages.Count == 1 && r2.Stages[0].Opponent is null,
            $"ここも相方が無いのでopponentはnull（実際{(r2.Stages.Count > 0 ? r2.Stages[0].Opponent : null)}）");
        Check(r2.Stages.Count == 1 && r2.Stages[0].FieldId == 15, "field_idは15のまま（16キャラ環で巡回しない）");
        Check(r2.Mode == 1, $"difficulty=4（Extra）はmode=1（実際{r2.Mode}）");

        // 対になる面が両方ある場合。背景のIDにはわざと違う値を入れ、相手のキャラクターに影響しないことも見る
        var rpy2b = Path.Combine(tmp.Path, "synth_partner.rpy");
        File.WriteAllBytes(rpy2b, BuildSyntheticRpy(
            Encoding.ASCII.GetBytes("26/08/25"), Encoding.ASCII.GetBytes("Mako"), 0,
            [(0, StageBytes(1, 2, shot: 2, ai: false, lives: 2, fieldId: 99)),
             (10, StageBytes(1, 2, shot: 9, ai: true, lives: 2, fieldId: 1))]));
        var r2b = ReplayDecode.DecodeReplay(rpy2b);
        Check(r2b.Stages.Count == 2, $"stage 2面（実際{r2b.Stages.Count}）");
        var s0 = r2b.Stages.Find(x => x.Index == 0);
        var s10 = r2b.Stages.Find(x => x.Index == 10);
        Check(s0 is not null && s0.Opponent == 9,
            $"index 0のopponentは相方（index 10）のshot=9（実際{s0?.Opponent}）");
        Check(s10 is not null && s10.Opponent == 2,
            $"index 10のopponentは相方（index 0）のshot=2（実際{s10?.Opponent}）");
        Check(s0 is not null && s0.FieldId == 99 && s10 is not null && s10.FieldId == 1,
            $"field_idは入れ違いのまま残りopponentに影響しない（実際{s0?.FieldId}/{s10?.FieldId}）");

        // 番号9と19の面があればMatchになる。親フォルダから1Pと2Pの名前を取る
        var vsDir = Path.Combine(tmp.Path, "PlayerB vs mako");
        Directory.CreateDirectory(vsDir);
        var rpy3 = Path.Combine(vsDir, "synth_match.rpy");
        File.WriteAllBytes(rpy3, BuildSyntheticRpy(
            Encoding.ASCII.GetBytes("26/08/25"), Encoding.ASCII.GetBytes("12:34:56"), 3,
            [(9, StageBytes(100, 7, 4, false, 2, 1)), (19, StageBytes(200, 7, 11, true, 2, 1))]));
        var r3 = ReplayDecode.DecodeReplay(rpy3);
        Check(r3.Mode == 2 && r3.P1Char == 4 && r3.P2Char == 11,
            $"index 9/19があればmode=2、p1/p2は各shot（実際{r3.Mode}/{r3.P1Char}/{r3.P2Char}）");
        Check(r3.P1Name == "PlayerB" && r3.P2Name == "mako",
            $"親フォルダA vs Bを割る（実際{Quote(r3.P1Name)} / {Quote(r3.P2Name)}）");
        // 9と19も対になる。背景のIDが同じでも相手のキャラクターはそれぞれ対の面のものになる
        var m9 = r3.Stages.Find(x => x.Index == 9);
        var m19 = r3.Stages.Find(x => x.Index == 19);
        Check(m9 is not null && m9.Opponent == 11, $"index 9のopponentはindex 19のshot=11（実際{m9?.Opponent}）");
        Check(m19 is not null && m19.Opponent == 4, $"index 19のopponentはindex 9のshot=4（実際{m19?.Opponent}）");
    }

    /// <summary>壊れたリプレイが例外になるか。どの壊れ方も、チェックサムや長さを照合しなければ読めたことになりうる。</summary>
    private static void SuiteBrokenFile()
    {
        Head("壊れた .rpyを断る（チェックサム・展開後の長さ・範囲）");
        var good = BuildSyntheticRpy(Encoding.ASCII.GetBytes("26/08/25"), Encoding.ASCII.GetBytes("Mako"), 3,
            [(0, StageBytes(1234, 5, 6, false, 3, 2))]);
        string Why(byte[] raw)
        {
            try { ReplayDecode.DecodeBytes(raw); return "読めた"; }
            catch (InvalidDataException ex) { return ex.Message; }
        }

        Check(Why(good) == "読めた", $"元のファイルは読める（実際{Why(good)}）");
        var decoded = ReplayDecode.DecodeBytes(good);
        uint bodySize = BinaryPrimitives.ReadUInt32LittleEndian(decoded.AsSpan(ReplayDecode.OffBodySize, 4));
        Check(decoded.Length == ReplayDecode.HeaderOff + bodySize,
            $"最後のバイトまで展開する（{decoded.Length}バイト、ヘッダは{ReplayDecode.HeaderOff} + {bodySize}）");

        // 後ろに平文のUSERチャンクが続いても復号するのはcomp_sizeまで
        Check(ReplayDecode.DecodeBytes([.. good, .. "USER"u8, 0x0C, 0, 0, 0, 0, 0, 0, 0]).AsSpan().SequenceEqual(decoded),
            "後ろにUSERブロックを足しても結果は同じ");

        var name = (byte[])good.Clone();
        name[FindNameByteInRaw(good)] ^= 0x01;
        Check(Why(name).Contains("チェックサム"), $"名前の1文字が化けたファイル（実際{Why(name)}）");

        var last = (byte[])good.Clone();
        last[^1] ^= 0x01;
        Check(Why(last).Contains("チェックサム"), $"最後の1バイトが化けたファイル（実際{Why(last)}）");

        Check(Why(good[..^1]).Contains("サイズ値が不正"), $"最後の1バイトが無いファイル（実際{Why(good[..^1])}）");

        // 展開後の長さだけが違うファイル。先にチェックサムの照合で例外にならないように長さと一緒にチェックサムも1増やす
        var size = (byte[])good.Clone();
        size[ReplayDecode.OffBodySize] += 1;
        BinaryPrimitives.WriteUInt32LittleEndian(size.AsSpan(ReplayDecode.HeaderOffChecksum, 4),
            BinaryPrimitives.ReadUInt32LittleEndian(size.AsSpan(ReplayDecode.HeaderOffChecksum, 4)) + 1);
        Check(Why(size).Contains("展開後の長さ"), $"展開後の長さがヘッダと違うファイル（実際{Why(size)}）");
    }

    // -----------------------------------------------------------------------
    /// <summary>LZSSの展開を省いた間違った復号。結果が不一致になることを見るために使う。</summary>
    public static byte[] LegacyDecodeBytesWithoutLzss(byte[] raw)
    {
        if (raw.Length < ReplayDecode.HeaderSize) throw new InvalidDataException("短すぎます");
        long compSize = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(ReplayDecode.HeaderOffCompSize, 4));
        byte key = raw[21];
        if (compSize <= ReplayDecode.HeaderSize || compSize > raw.Length) throw new InvalidDataException("ヘッダのサイズ値が不正");
        var enc = raw.AsSpan(ReplayDecode.HeaderSize, (int)compSize - ReplayDecode.HeaderSize).ToArray();
        ReplayDecode.Decrypt06(enc, key);
        var outBuf = new byte[ReplayDecode.HeaderSize + enc.Length];
        raw.AsSpan(0, ReplayDecode.HeaderSize).CopyTo(outBuf);
        enc.CopyTo(outBuf.AsSpan(ReplayDecode.HeaderSize));
        return outBuf; // Unlzssを呼ばずに返す
    }

    private static void SuiteNegativeLegacyNoLzss(string? realReplay)
    {
        Head("否定テスト: LZSS展開を飛ばしたコピーでは、突き合わせが落ちる");
        using var tmp = new TempDir();
        var rpy = Path.Combine(tmp.Path, "synth.rpy");
        File.WriteAllBytes(rpy, BuildSyntheticRpy(
            Encoding.ASCII.GetBytes("26/08/25"), Encoding.ASCII.GetBytes("Mako"), 3,
            [(0, StageBytes(1234, 5, 6, false, 3, 2))]));

        var good = ReplayDecode.DecodeReplay(rpy);
        var bad = ReplayDecode.DecodeReplayWith(rpy, LegacyDecodeBytesWithoutLzss);
        Check(good.Status == "decoded", "正しい実装ではdecoded");
        var rep = ParityCompare.CompareLines([RecordLine(rpy, good)], [RecordLine(rpy, bad)]);
        Check(!rep.Ok, $"以前の実装（unlzssなし）は不一致として検出される（一致{rep.Matched}/{rep.Total}）");
        Console.WriteLine($"      以前の実装の結果: status={bad.Status} name={Quote(bad.Name)}");

        if (realReplay is null || !File.Exists(realReplay))
        {
            Skip("実物の .rpyが渡されていないので、実ファイルでの以前の実装比較はしない（--file で渡せる）");
            return;
        }
        var g2 = ReplayDecode.DecodeReplay(realReplay);
        var b2 = ReplayDecode.DecodeReplayWith(realReplay, LegacyDecodeBytesWithoutLzss);
        var rep2 = ParityCompare.CompareLines([RecordLine(realReplay, g2)], [RecordLine(realReplay, b2)]);
        Check(g2.Status == "decoded", $"実物がdecoded（{Path.GetFileName(realReplay)} / 名前{Quote(g2.Name)}）");
        Check(!rep2.Ok, "実物でも以前の実装（unlzssなし）は不一致として検出される");
    }

    private static void SuiteNegativeOneByte(string? realReplay)
    {
        Head("否定テスト: 1バイト変えた .rpyを、突き合わせが検出する");
        using var tmp = new TempDir();
        var orig = Path.Combine(tmp.Path, "orig.rpy");
        var raw = BuildSyntheticRpy(Encoding.ASCII.GetBytes("26/08/25"), Encoding.ASCII.GetBytes("Mako"), 3,
            [(0, StageBytes(1234, 5, 6, false, 3, 2))]);
        File.WriteAllBytes(orig, raw);

        // 名前の1文字目に当たる暗号化されたバイトだけを変える
        var mutated = (byte[])raw.Clone();
        int nameByte = FindNameByteInRaw(raw);
        mutated[nameByte] = (byte)(mutated[nameByte] ^ 0x01);
        var mut = Path.Combine(tmp.Path, "mutated.rpy");
        File.WriteAllBytes(mut, mutated);

        var a = ReplayDecode.DecodeReplay(orig);
        var b = ReplayDecode.DecodeReplay(mut);
        // 両方に同じpathを付ける。違うpathだと値の違いではなく「片方にしかない」で不一致になるため
        var rep = ParityCompare.CompareLines([RecordLine(orig, a)], [RecordLine(orig, b)]);
        Check(!rep.Ok, $"1バイト違いを不一致として検出（一致{rep.Matched}/{rep.Total}）");
        Console.WriteLine($"      元name={Quote(a.Name)} / 1バイト変更後status={b.Status} name={Quote(b.Name)}");

        if (realReplay is null || !File.Exists(realReplay))
        {
            Skip("実物の .rpyが渡されていないので、実ファイルの1バイト改変はしない（--file で渡せる）");
            return;
        }
        var realRaw = File.ReadAllBytes(realReplay);
        var realMut = (byte[])realRaw.Clone();
        // 復号する範囲の真ん中を変える。ファイルの末尾は復号に使わない平文なので、変えてもファイルのsha256しか変わらない
        int inside = (int)(BinaryPrimitives.ReadUInt32LittleEndian(realRaw.AsSpan(ReplayDecode.HeaderOffCompSize)) / 2);
        realMut[inside] = (byte)(realMut[inside] ^ 0xFF);
        var mut2 = Path.Combine(tmp.Path, "real_mutated.rpy");
        File.WriteAllBytes(mut2, realMut);
        var ra = ReplayDecode.DecodeReplay(realReplay);
        var rb = ReplayDecode.DecodeReplay(mut2);
        var rep2 = ParityCompare.CompareLines([RecordLine(realReplay, ra)], [RecordLine(realReplay, rb)]);
        Check(!rep2.Ok, $"実物でも1バイト違いを検出（変更後status={rb.Status}）");
        Check(ParityJson.DecodedSha256Hex(realReplay) != ParityJson.DecodedSha256Hex(mut2), "実物の1バイト違いは復号した中身の違いとして出る");
    }

    /// <summary>名前の1文字目が入っているバイトのファイルの中での位置。</summary>
    /// <remarks><see cref="LzssEncodeLiterals"/>は1バイトを9ビットで書くので展開後のi番目のバイトは9i + 1ビット目から始まり2バイトにまたがる。1ビットを変えられれば足りるので前のほうのバイトを返す。</remarks>
    private static int FindNameByteInRaw(byte[] raw)
    {
        int bodyIndex = ReplayDecode.HeaderOffName - ReplayDecode.HeaderOff;   // = 14
        int bitPos = bodyIndex * 9 + 1;
        return ReplayDecode.HeaderSize + ReplayDecode.DecryptedPrefixSize + bitPos / 8;
    }

    private static void SuiteComparator()
    {
        Head("突き合わせそのものの検査（甘くなっていないか）");
        string a = "{\"path\":\"X\",\"sha256\":\"aa\",\"result\":{\"status\":\"decoded\",\"stages\":[],\"name\":\"Mako\",\"mode\":0}}";
        string same = "{\"path\":\"X\",\"result\":{\"mode\":0,\"name\":\"Mako\",\"stages\":[],\"status\":\"decoded\"},\"sha256\":\"aa\"}";
        Check(ParityCompare.CompareLines([a], [same]).Ok, "鍵の並び順が違うだけなら一致とみなす");

        string valDiff = a.Replace("\"mode\":0", "\"mode\":1");
        Check(!ParityCompare.CompareLines([a], [valDiff]).Ok, "値が1つ違えば落ちる（mode 0 → 1）");
        string strDiff = a.Replace("Mako", "mako");
        Check(!ParityCompare.CompareLines([a], [strDiff]).Ok, "文字列の大小が違えば落ちる（Mako → mako）");
        string keyMissing = a.Replace(",\"mode\":0", "");
        Check(!ParityCompare.CompareLines([a], [keyMissing]).Ok, "鍵が1つ足りなければ落ちる");
        string shaDiff = a.Replace("\"sha256\":\"aa\"", "\"sha256\":\"bb\"");
        Check(!ParityCompare.CompareLines([a], [shaDiff]).Ok, "同じpathで中身のハッシュが違えば落ちる");
        string floatish = a.Replace("\"mode\":0", "\"mode\":0.0");
        Check(!ParityCompare.CompareLines([a], [floatish]).Ok, "0と0.0を別物として落とす（数値は生テキストで比べる）");
        string extra = "{\"path\":\"Y\",\"sha256\":null,\"result\":{\"status\":\"decode_failed\",\"stages\":[],\"error\":\"x\"}}";
        Check(!ParityCompare.CompareLines([a], [a, extra]).Ok, "片方にしか無いpathがあれば落ちる");

        string errPy = "{\"path\":\"Z\",\"sha256\":null,\"result\":{\"status\":\"decode_failed\",\"stages\":[],\"error\":\"ValueError: ...\"}}";
        string errCs = "{\"path\":\"Z\",\"sha256\":null,\"result\":{\"status\":\"decode_failed\",\"stages\":[],\"error\":\"InvalidDataException: ...\"}}";
        Check(ParityCompare.CompareLines([errPy], [errCs]).Ok, "errorの文言だけは実装依存なので値を見ない");
        string errMissing = errCs.Replace(",\"error\":\"InvalidDataException: ...\"", "");
        Check(!ParityCompare.CompareLines([errPy], [errMissing]).Ok, "ただしerrorの鍵が無ければ落ちる（値を無視＝鍵も無視、にしない）");
        string statusDiff = errCs.Replace("decode_failed", "decoded");
        Check(!ParityCompare.CompareLines([errPy], [statusDiff]).Ok, "statusは必ず見る（失敗の集合がずれたら落ちる）");

        // 0本は「全部一致した」ではなく「比べていない」
        var empty = ParityCompare.CompareLines([], []);
        Check(!empty.Ok, $"リプレイ0件では合格にしない（Total={empty.Total}）");
    }

    private static string RecordLine(string path, ReplayResult r)
    {
        using var ms = new MemoryStream();
        using (var w = new System.Text.Json.Utf8JsonWriter(ms))
        {
            ParityJson.WriteRecord(w, path, ParityJson.Sha256Hex(path), ParityJson.DecodedSha256Hex(path), r);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static string Quote(string? s) => s is null ? "null" : "\"" + s + "\"";

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("th09_replay_selftest_").FullName;

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
