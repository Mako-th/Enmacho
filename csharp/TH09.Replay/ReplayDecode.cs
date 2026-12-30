using System.Buffers.Binary;
using System.Text;
using TH09.Generated; // .NETのcp932にない文字の表（Cp932Extra）

namespace TH09.Replay;

/// <summary>TH09のリプレイ（<c>.rpy</c>）を復号し、名前・日付・難易度と面ごとの記録を読む。</summary>
/// <remarks>
/// 1. 先頭の24バイト（生ヘッダ）は平文。暗号化された部分の終わりの位置（<c>comp_size</c>）と鍵が入っている
/// 2. その後ろから<c>comp_size</c>までを<see cref="Decrypt06"/>で復号する
/// 3. 復号した先頭の168バイト（前置き）を除いた残りを<see cref="Unlzss"/>で展開する
/// 名前は展開したデータの+14にある。ファイルのバイト列をそのままcp932で読んでも出てこない。
/// <c>comp_size</c>より後ろは平文のUSERチャンクで復号には使わない（<see cref="HiganMark"/>が読む）。
/// 結果は基準にするPythonの実装の出力と比べる（<see cref="ParityCompare"/>）。項目や値の決め方を変えると一致しなくなる。
/// </remarks>
public static class ReplayDecode
{
    private static ReadOnlySpan<byte> Magic => "T9RP"u8;

    // 生ヘッダ（平文）の長さ
    public const int HeaderSize = 24;
    // 前置き（復号はするが展開はしない部分）の長さ
    public const int DecryptedPrefixSize = 168;

    // ここから下の位置はどれもファイルの先頭から数える。comp_size（u32）は生ヘッダと暗号化された部分を合わせた長さ。後ろにUSERチャンクが続くのでファイルの長さとは違う
    public const int HeaderOffCompSize = 0x0C;
    // チェックサム（u32）。ChecksumSeedに復号後のバイト列の[ChecksumStart, comp_size)を足した値。ゲームも読み込むときに照合する（0x0042063B）
    public const int HeaderOffChecksum = 0x10;
    public const uint ChecksumSeed = 0x3F000318;
    public const int ChecksumStart = 0x15;
    // 展開後の長さ（u32）。前置きの中にあるので復号してから読む。ゲームはこの値を展開の処理に渡す（0x00420694）
    public const int OffBodySize = 0x1C;

    // ZUNのLZSSの設定。コピー元の位置は13ビットで長さは4ビット。長さは3を引いて書かれている。復号の方法は32th-System氏のpy-tsadecodeを参考にした
    public const int LzssIndexSize = 13;
    public const int LzssLengthSize = 4;
    public const int LzssMinLength = 3;
    public const int LzssInitialWriteIndex = 1;   // 位置0は終わりの印なので1から書く
    private const int LzssHistorySize = 1 << LzssIndexSize;
    private const int LzssHistoryMask = LzssHistorySize - 1;

    // 面ごとの構造体（stage構造体）の中の位置
    // 面の開始時の累計スコア（u32）。画面に出る値の1/10
    public const int StageOffScore = 0x00;
    // 面の開始時の乱数の状態（u16）。再生するときにゲームが乱数へ書き戻す
    public const int StageOffRngSeed = 0x04;
    public const int StageOffPair = StageOffRngSeed;   // 解析ツールKaitaiの定義での名前。実体はRngSeedと同じ2バイト
    // キャラクターのID（u8）
    public const int StageOffShot = 0x06;
    // CPUが操作していれば1（u8）
    public const int StageOffAi = 0x07;
    // 面の開始時の体力（u8）。調べたリプレイの2P側の面ではどれも0。詳しい意味は未確認
    public const int StageOffLives = 0x08;
    // 背景のID（u8）。相手のキャラクターのIDではない。2P側の面では常に0
    public const int StageOffFieldId = 0x0C;
    // 面を読むのに要る長さ。Kaitaiの定義で面として読む長さと同じ
    public const int StageBodySize = 0x0A;

    // 面ごとの構造体の位置を並べた表（u32 × 20）。0〜9番が1P側で10〜19番が2P側。値が0ならその面はない。位置は復号後のバッファの先頭から数える
    public const int FileHdrStagePtrs = 0x20;
    public const int StagePtrCount = 20;

    // リプレイヘッダ（不明4バイト・日付10バイト・名前9バイト・難易度1バイト）の位置。生ヘッダと前置きのすぐ後ろ（24 + 168 = 0xC0）
    public const int HeaderOff = HeaderSize + DecryptedPrefixSize;
    public const int HeaderOffDate = HeaderOff + 0x04;
    public const int HeaderLenDate = 10;
    public const int HeaderOffName = HeaderOffDate + HeaderLenDate;
    public const int HeaderLenName = 9;
    public const int HeaderOffDiff = HeaderOffName + HeaderLenName;

    /// <summary>cp932の変換器。変換できないバイトはU+FFFDにする。</summary>
    /// <remarks>.NETの既定の<c>?</c>のままだと名前が壊れたリプレイの結果だけ基準（Pythonの<c>errors="replace"</c>）と食い違う。</remarks>
    private static readonly Encoding Cp932 = MakeCp932();

    private static Encoding MakeCp932()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(932,
            EncoderFallback.ReplacementFallback,
            new DecoderReplacementFallback("�"));
    }

    /// <summary>cp932の変換が動いているかを調べる。<c>0x93 0x8C 0x95 0xFB</c>が「東方」になれば正しい。</summary>
    /// <remarks>AOTと<c>InvariantGlobalization</c>の設定で変換表が使えなくなっていないかを見る。本物のリプレイの名前はASCIIだけなので名前が読めてもcp932が動いている証拠にはならない。</remarks>
    public static (bool Ok, string Decoded) SelfCheckCp932()
    {
        var s = DecodeCp932([0x93, 0x8C, 0x95, 0xFB]);
        return (s == "東方", s);
    }

    /// <summary>2バイト文字の1バイト目になるバイト（0x81〜0x9Fと0xE0〜0xFC）かどうか。</summary>
    /// <remarks>1バイトだけ変換してU+FFFDになるものを起動時に集める。範囲を定数で書くと.NETの変換表と違っていても気づけないため。</remarks>
    private static readonly bool[] IsLeadByte = BuildLeadTable();

    private static bool[] BuildLeadTable()
    {
        var table = new bool[256];
        Span<byte> one = stackalloc byte[1];
        for (int b = 0; b < 256; b++)
        {
            one[0] = (byte)b;
            var s = Cp932.GetString(one);
            table[b] = s.Length == 1 && s[0] == '�';
        }
        return table;
    }

    /// <summary>cp932のバイト列を文字列にする。壊れたバイト列でもPythonの<c>bytes.decode("cp932", errors="replace")</c>と同じ結果にする。</summary>
    /// <remarks>
    /// .NETの変換をそのまま使うと次の2つが違う。
    /// 1. 2バイト文字の2バイト目が不正なら.NETは2バイトをまとめてU+FFFDにする。Pythonは1バイト目だけをU+FFFDにして次のバイトから読み直す。<c>81 20 93 8C</c>の結果は.NETだと「U+FFFD・東」、Pythonだと「U+FFFD・空白・東」
    /// 2. .NETの表には人名用の漢字などの一部がない。<c>Cp932Extra</c>で補う
    /// </remarks>
    public static string DecodeCp932(ReadOnlySpan<byte> raw)
    {
        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length;)
        {
            if (IsLeadByte[raw[i]] && i + 1 < raw.Length)
            {
                // .NETの表にない文字を先に調べる
                if (Cp932Extra.TryGet((raw[i] << 8) | raw[i + 1], out char mapped))
                {
                    sb.Append(mapped);
                    i += 2;
                    continue;
                }
                var pair = Cp932.GetString(raw.Slice(i, 2));
                // 1文字になれば正しい2バイト文字。ならなければ1バイト目だけを捨てて次のバイトから読み直す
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
            sb.Append(Cp932.GetString(raw.Slice(i, 1)));   // 2バイト文字の1バイト目で終わっていればU+FFFDになる
            i += 1;
        }
        return sb.ToString();
    }

    /// <summary>cp932の変換結果を全部の入力について1行ずつ返す。基準の実装の表と比べるのに使う。</summary>
    /// <remarks>1バイトの256通りの後に2バイト文字の1バイト目と2バイト目の全部の組み合わせが続く。</remarks>
    public static IEnumerable<string> Cp932Table()
    {
        for (int b = 0; b < 256; b++)
            yield return $"{b:X2}\t{Escape(DecodeCp932([(byte)b]))}";
        for (int lead = 0; lead < 256; lead++)
        {
            if (!IsLeadByte[lead]) continue;
            for (int trail = 0; trail < 256; trail++)
                yield return $"{lead:X2}{trail:X2}\t{Escape(DecodeCp932([(byte)lead, (byte)trail]))}";
        }
    }

    private static string Escape(string s) => string.Join(",", s.Select(c => ((int)c).ToString("X4")));

    // ----------------------------------------------------------------------- 復号

    /// <summary><paramref name="start"/>以降のバイトから鍵を引いて復号する。<paramref name="buf"/>を書き換える。鍵は1バイトごとに7増える（256で0に戻る）。</summary>
    public static void Decrypt06(Span<byte> buf, byte key, int start = 0)
    {
        for (int i = start; i < buf.Length; i++)
            buf[i] -= (byte)(key + 7 * (i - start));
    }

    /// <summary>上位ビットから順に読むビット列。</summary>
    /// <remarks>終わりを過ぎると0を返し続ける。<see cref="ReadBits"/>は総ビット数で止まる。<see cref="Unlzss"/>の終わりの判定はこの動きを前提にしている。</remarks>
    private ref struct BitStream
    {
        private readonly ReadOnlySpan<byte> _data;
        private long _bitPos;

        public BitStream(ReadOnlySpan<byte> data)
        {
            _data = data;
            _bitPos = 0;
        }

        public readonly long TotalBits => (long)_data.Length * 8;

        /// <summary>読んだビット数。<see cref="TotalBits"/>は超えない。</summary>
        public readonly long ReadBits => Math.Min(_bitPos, TotalBits);

        /// <summary>上位ビット側から<paramref name="count"/>ビットを1つの整数にして返す。</summary>
        public int Read(int count)
        {
            int value = 0;
            for (int i = 0; i < count; i++)
            {
                long byteIndex = _bitPos >> 3;
                int bit = byteIndex < _data.Length ? (_data[(int)byteIndex] >> (7 - (int)(_bitPos & 7))) & 1 : 0;
                value = (value << 1) | bit;
                _bitPos++;
            }
            return value;
        }
    }

    /// <summary>ZUNのLZSSを展開する。</summary>
    /// <remarks>
    /// 1ビット目が1なら続く8ビットがそのまま1バイトになる。0なら続く位置と長さを読んで過去の出力を入れた輪（<c>ring</c>）からコピーする。位置0は終わりの印。
    /// 終わりの印の後ろに1バイト以上余っていれば例外を投げる。
    /// データが途中で切れていても0が続いて終わりの印になるので例外にはならない。展開後の長さは<see cref="DecodeBytes"/>がヘッダの値と比べる。
    /// </remarks>
    public static byte[] Unlzss(ReadOnlySpan<byte> data)
    {
        var bits = new BitStream(data);
        var ring = new byte[LzssHistorySize];
        int head = LzssInitialWriteIndex;
        // 入力の4倍を目安に確保する。intで掛けるとあふれて負の長さになることがあるのでlongで計算する
        var output = new GrowBuffer((int)Math.Clamp(data.Length * 4L, 64L, 1L << 24));

        // 1バイトを出力する。後でコピー元にするために輪にも入れる
        void Emit(byte b)
        {
            output.Add(b);
            ring[head] = b;
            head = (head + 1) & LzssHistoryMask;
        }

        while (true)
        {
            if (bits.Read(1) == 1)
            {
                Emit((byte)bits.Read(8));
                continue;
            }
            int from = bits.Read(LzssIndexSize);
            if (from == 0) break;
            int length = bits.Read(LzssLengthSize) + LzssMinLength;
            for (int n = 0; n < length; n++)
                Emit(ring[(from + n) & LzssHistoryMask]);
        }
        if (bits.TotalBits - bits.ReadBits >= 8)
            throw new InvalidDataException("LZSSデータが壊れています（末尾まで消費できませんでした）");
        return output.ToArray();
    }

    /// <summary>1バイトずつ後ろに足していくバッファ。大量のリプレイを続けて復号するので専用に書いてある。</summary>
    private struct GrowBuffer
    {
        private byte[] _buf;
        private int _len;

        public GrowBuffer(int capacity)
        {
            _buf = new byte[capacity];
            _len = 0;
        }

        public void Add(byte b)
        {
            if (_len == _buf.Length) Array.Resize(ref _buf, _buf.Length * 2);
            _buf[_len++] = b;
        }

        public readonly byte[] ToArray() => _buf.AsSpan(0, _len).ToArray();
    }

    /// <summary>リプレイのバイト列を復号し、生ヘッダ・前置き・展開したデータをつなげて返す。壊れていれば<see cref="InvalidDataException"/>を投げる。</summary>
    /// <remarks>展開したデータだけを返さないのは面ごとの構造体の位置（<see cref="FileHdrStagePtrs"/>）がつなげたバッファの先頭から数えた値になっているため。</remarks>
    public static byte[] DecodeBytes(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < HeaderSize || !raw[..4].SequenceEqual(Magic))
            throw new InvalidDataException("TH09識別子T9RPがありません");
        // intで持つと2GBを超える値が負になって下の範囲の検査が正しく働かない
        long compSize = BinaryPrimitives.ReadUInt32LittleEndian(raw[HeaderOffCompSize..]);
        // 復号の鍵は生ヘッダの+0x15にある
        byte key = raw[21];
        if (compSize < HeaderOff || compSize > raw.Length)
            throw new InvalidDataException($"ヘッダのサイズ値が不正: comp_size={compSize}, file={raw.Length}");
        var enc = raw[HeaderSize..(int)compSize].ToArray();
        Decrypt06(enc, key);
        // 途中が壊れていても展開は成功することがあるので先にゲームと同じチェックサムで調べる
        if (Checksum(raw, enc) != BinaryPrimitives.ReadUInt32LittleEndian(raw[HeaderOffChecksum..]))
            throw new InvalidDataException("チェックサムが合いません（ファイルが壊れています）");
        var body = Unlzss(enc.AsSpan(DecryptedPrefixSize));
        uint bodySize = BinaryPrimitives.ReadUInt32LittleEndian(enc.AsSpan(OffBodySize - HeaderSize));
        if (body.Length != bodySize)
            throw new InvalidDataException($"展開後の長さがヘッダと合いません: {body.Length}（ヘッダは{bodySize}）");
        var outBuf = new byte[HeaderSize + DecryptedPrefixSize + body.Length];
        raw[..HeaderSize].CopyTo(outBuf);
        enc.AsSpan(0, DecryptedPrefixSize).CopyTo(outBuf.AsSpan(HeaderSize));
        body.CopyTo(outBuf.AsSpan(HeaderSize + DecryptedPrefixSize));
        return outBuf;
    }

    /// <summary>ゲームと同じチェックサム。</summary>
    /// <param name="raw">ファイルのバイト列。足すのは<see cref="ChecksumStart"/>から生ヘッダの終わりまで。</param>
    /// <param name="decrypted">生ヘッダの後ろを復号したバイト列（展開前）。</param>
    public static uint Checksum(ReadOnlySpan<byte> raw, ReadOnlySpan<byte> decrypted)
    {
        uint sum = ChecksumSeed;
        foreach (byte b in raw[ChecksumStart..HeaderSize]) sum += b;
        foreach (byte b in decrypted) sum += b;
        return sum;
    }

    // ----------------------------------------------------------------------- 構造の読み取り

    /// <summary>範囲を検査して切り出す。足りなければ例外を投げる。</summary>
    /// <remarks>ファイルから読んだ位置（u32）をそのまま渡せるように<paramref name="off"/>は<c>long</c>にする。<c>int</c>だと足し算があふれて範囲の検査を通ってしまう。</remarks>
    private static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> buf, long off, int size)
    {
        if (off < 0 || off + size > buf.Length)
            throw new InvalidDataException($"復号済みデータの範囲外を読もうとしました: off={off}, size={size}, len={buf.Length}");
        return buf.Slice((int)off, size);
    }

    /// <summary>面ごとの構造体の位置（20個）。0ならその面はない。</summary>
    public static uint[] StageOffsets(ReadOnlySpan<byte> decoded)
    {
        var raw = Slice(decoded, FileHdrStagePtrs, 4 * StagePtrCount);
        var values = new uint[StagePtrCount];
        for (int i = 0; i < StagePtrCount; i++)
            values[i] = BinaryPrimitives.ReadUInt32LittleEndian(raw.Slice(i * 4, 4));
        return values;
    }

    /// <summary>最初のNULまでをcp932で読んで前後の空白を<see cref="PyStrip"/>で除く。</summary>
    public static string Text(ReadOnlySpan<byte> raw)
    {
        int nul = raw.IndexOf((byte)0);
        if (nul >= 0) raw = raw[..nul];
        return PyStrip(DecodeCp932(raw));
    }

    /// <summary>Pythonの<c>str.strip()</c>と同じ文字を前後から除く。</summary>
    /// <remarks>PythonはU+001C〜U+001Fも空白とみなすが<c>string.Trim()</c>は除かない。壊れた名前にはこの4文字も入りうるので<c>Trim()</c>だと基準の結果と食い違う。</remarks>
    public static string PyStrip(string s)
    {
        int i = 0, j = s.Length;
        while (i < j && IsPythonSpace(s[i])) i++;
        while (j > i && IsPythonSpace(s[j - 1])) j--;
        return s[i..j];
    }

    private static bool IsPythonSpace(char c) => char.IsWhiteSpace(c) || (c >= '\u001c' && c <= '\u001f');

    /// <summary>面ごとの構造体を1つ読む。</summary>
    private static (uint Score, ushort Pair, byte Shot, byte AiByte, byte Lives) StageBody(ReadOnlySpan<byte> decoded, long off)
    {
        var b = Slice(decoded, off, StageBodySize);
        return (BinaryPrimitives.ReadUInt32LittleEndian(b[..4]),
                BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(4, 2)),
                b[6], b[7], b[8]);
    }

    // リプレイのキャラクターのIDはゲームのメモリのIDと同じ番号（0〜15）。1を足さない
    private static int? ShotId(int v) => v is >= 0 and < 16 ? v : null;

    // 対になる面（同じ面の1P側と2P側は番号が10違う）のキャラクターのID。対になる面がなければnull
    private static int? PartnerShot(int index, IReadOnlyDictionary<int, int> shotByIndex)
    {
        int partner = index < 10 ? index + 10 : index - 10;
        return shotByIndex.TryGetValue(partner, out int shot) ? shot : null;
    }

    // リプレイのスコアは画面に出る値の1/10。実際のプレイの記録と単位をそろえるため10倍する
    private static long Score10(uint v) => (long)v * 10;

    /// <summary>リプレイのファイルを復号して読む。失敗しても例外は投げず<see cref="ReplayResult.Status"/>を<c>decode_failed</c>にする。</summary>
    public static ReplayResult DecodeReplay(string path) => DecodeReplayWith(path, raw => DecodeBytes(raw));

    /// <summary>復号の処理を差し替えられる<see cref="DecodeReplay"/>。<see cref="SelfTest"/>だけが使う。</summary>
    /// <remarks>わざと展開を省いた処理を渡して結果が一致しなくなることを見るため。</remarks>
    public static ReplayResult DecodeReplayWith(string path, Func<byte[], byte[]> decodeBytes)
    {
        try
        {
            var raw = File.ReadAllBytes(path);
            var decoded = decodeBytes(raw);

            string name = Text(Slice(decoded, HeaderOffName, HeaderLenName));
            string date = Text(Slice(decoded, HeaderOffDate, HeaderLenDate));
            int difficulty = Slice(decoded, HeaderOffDiff, 1)[0];

            var stages = new List<StageInfo>();
            var offsets = StageOffsets(decoded);
            for (int i = 0; i < offsets.Length; i++)
            {
                long off = offsets[i];
                if (off == 0) continue;
                var b = StageBody(decoded, off);

                // 背景のIDは相手のキャラクターを求めるのには使えないので値のまま残す
                int? fieldId = null;
                if (off + StageOffFieldId + 1 <= decoded.Length)
                    fieldId = decoded[(int)(off + StageOffFieldId)];
                // 今はStageBodyが読めていれば必ず範囲内。読む長さを変えても例外ではなくnullになるように検査を残してある
                int? rngSeed = null;
                if (off + StageOffRngSeed + 2 <= decoded.Length)
                    rngSeed = BinaryPrimitives.ReadUInt16LittleEndian(decoded.AsSpan((int)(off + StageOffRngSeed), 2));

                stages.Add(new StageInfo(
                    Index: i,
                    Score: Score10(b.Score),
                    Shot: ShotId(b.Shot),
                    // ゲームが書くのはbit0。0x80を見るといつもfalseになる
                    Ai: (b.AiByte & 0x01) != 0,
                    Lives: b.Lives,
                    Pair: b.Pair,
                    RngSeed: rngSeed,
                    FieldId: fieldId,
                    Opponent: null));   // 全部の面を読んだ後に入れる
            }

            // 相手のキャラクターは対になる面から取るので全部の面を読み終えてから入れる
            var shotByIndex = new Dictionary<int, int>();
            foreach (var s in stages)
                if (s.Shot is int shot) shotByIndex[s.Index] = shot;
            for (int k = 0; k < stages.Count; k++)
                stages[k] = stages[k] with { Opponent = PartnerShot(stages[k].Index, shotByIndex) };

            // Matchのリプレイには9（1P）と19（2P）の面だけがある。modeは0 = Story、1 = Extra、2 = Match
            bool isMatch = stages.Exists(s => s.Index == 9) || stages.Exists(s => s.Index == 19);
            int mode = isMatch ? 2 : (difficulty == 4 ? 1 : 0);
            int? p1, p2;
            if (isMatch)
            {
                p1 = stages.Find(s => s.Index == 9)?.Shot;
                p2 = stages.Find(s => s.Index == 19)?.Shot;
            }
            else
            {
                p1 = stages.Count > 0 ? stages[0].Shot : null;
                p2 = null;
            }
            var names = isMatch ? MatchPlayerNames(path) : (P1: null, P2: null);

            return new ReplayResult
            {
                Status = "decoded",
                Stages = stages,
                Name = name,
                Date = date,
                Difficulty = difficulty,
                Mode = mode,
                P1Char = p1,
                P2Char = p2,
                P1Name = names.P1,
                P2Name = names.P2,
            };
        }
        catch (Exception e)
        {
            // 例外の種類で分けずにすべて復号の失敗にする。失敗とみなすリプレイを基準の実装と同じにするため
            return new ReplayResult { Status = "decode_failed", Error = e.GetType().Name + ": " + e.Message };
        }
    }

    /// <summary>対戦リプレイの親フォルダの名前<c>A vs B</c>から（1Pの名前, 2Pの名前）を取る。この形でなければ両方<c>null</c>。</summary>
    /// <remarks>
    /// <c>vs</c>の位置は小文字にした文字列で探す。元の文字列をその位置で分ける。<c>ToLowerInvariant</c>は長さを変えないので位置はずれない。
    /// Pythonの<c>lower()</c>は一部の文字（U+0130など）で長さが変わるので基準の結果と食い違うことがありうる。実際のフォルダの名前では差が出ていない。
    /// </remarks>
    public static (string? P1, string? P2) MatchPlayerNames(string? fullPath)
    {
        if (string.IsNullOrEmpty(fullPath)) return (null, null);
        string? dir = Path.GetDirectoryName(fullPath);
        string parent = string.IsNullOrEmpty(dir) ? "" : new DirectoryInfo(dir).Name;
        // HiganRToolが修復したコピー（fix_replay\<A vs B>\<型>-<型>\名前）は1つ上のフォルダの名前を使う
        if (FixCopyNameFolder(dir) is { } named) parent = named;
        string low = parent.ToLowerInvariant();
        int i = low.IndexOf(" vs ", StringComparison.Ordinal);
        if (i < 0) return (null, null);
        string a = PyStrip(parent[..Math.Min(i, parent.Length)]);
        string b = PyStrip(i + 4 <= parent.Length ? parent[(i + 4)..] : "");
        return (a.Length == 0 ? null : a, b.Length == 0 ? null : b);
    }

    /// <summary>HiganRToolが修復したリプレイのコピーを入れるフォルダの名前（<c>replay_fix/src/model.rs</c>の<c>FIX_DIR</c>）。大文字と小文字は区別しない。</summary>
    public const string FixDirName = "fix_replay";

    /// <summary>修復したコピーを1Pと2Pのチャージ型で分けるフォルダの名前（<c>model.rs</c>の<c>pair_dir_name</c>）。</summary>
    private static readonly string[] FixPairDirNames = ["slow-slow", "slow-charge", "charge-slow", "charge-charge"];

    /// <summary><paramref name="dir"/>が<c>fix_replay\&lt;名前&gt;\&lt;型&gt;-&lt;型&gt;</c>の形なら&lt;名前&gt;のフォルダ名を返す。違えば<c>null</c>。</summary>
    /// <remarks>元のリプレイが<c>fix_replay</c>の下にあるとHiganRToolは<c>fix_replay</c>を重ねずに元のフォルダの中へ型のフォルダを作る。この形からは名前のフォルダを決められないので<c>null</c>にする。</remarks>
    internal static string? FixCopyNameFolder(string? dir)
    {
        if (string.IsNullOrEmpty(dir)) return null;
        var pair = new DirectoryInfo(dir);
        if (!FixPairDirNames.Contains(pair.Name, StringComparer.OrdinalIgnoreCase)) return null;
        var name = pair.Parent;
        var fix = name?.Parent;
        if (name is null || fix is null) return null;
        return string.Equals(fix.Name, FixDirName, StringComparison.OrdinalIgnoreCase) ? name.Name : null;
    }
}

/// <summary>1つの面の記録。</summary>
/// <param name="Index">面の番号。Story / Extraは0〜8が1P側で10〜18が2P側。Matchは9が1Pで19が2P。</param>
/// <param name="Score">面の開始時の累計スコア（画面に出る値）。</param>
/// <param name="Shot">キャラクターのID（0〜15）。範囲外の値なら<c>null</c>。</param>
/// <param name="Ai">CPUが操作しているかどうか。</param>
/// <param name="Lives"><see cref="ReplayDecode.StageOffLives"/>の値。</param>
/// <param name="Pair"><paramref name="RngSeed"/>と同じ値。基準の実装の出力に合わせて残してある。</param>
/// <param name="RngSeed">面の開始時の乱数の状態。</param>
/// <param name="FieldId">背景のID。</param>
/// <param name="Opponent">相手のキャラクターのID。対になる面がなければ<c>null</c>。</param>
public sealed record StageInfo(int Index, long? Score, int? Shot, bool Ai, int Lives, int Pair, int? RngSeed, int? FieldId, int? Opponent);

/// <summary>リプレイを復号した結果。失敗したときは<see cref="Status"/>と空の<see cref="Stages"/>と<see cref="Error"/>だけが入る。</summary>
public sealed class ReplayResult
{
    /// <summary><c>decoded</c>か<c>decode_failed</c>。</summary>
    public string Status { get; set; } = "decode_failed";
    public List<StageInfo> Stages { get; set; } = [];
    public string? Error { get; set; }
    /// <summary>リプレイの名前の欄。Adonisが保存したリプレイでは名前ではなく保存時刻が入っている。</summary>
    public string? Name { get; set; }
    public string? Date { get; set; }
    /// <summary>0 = Easy、1 = Normal、2 = Hard、3 = Lunatic、4 = Extra。</summary>
    public int? Difficulty { get; set; }
    /// <summary>0 = Story、1 = Extra、2 = Match。</summary>
    public int? Mode { get; set; }
    public int? P1Char { get; set; }
    public int? P2Char { get; set; }
    /// <summary>親フォルダの名前から取った1Pの名前（<see cref="ReplayDecode.MatchPlayerNames"/>）。Matchだけに入る。</summary>
    public string? P1Name { get; set; }
    /// <summary>親フォルダの名前から取った2Pの名前。Matchだけに入る。</summary>
    public string? P2Name { get; set; }

    public bool Decoded => Status == "decoded";
}
