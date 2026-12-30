namespace TH09.TickBus;

/// <summary>座標リング（Coord Bus）の共有メモリの構造。弾・敵・レーザー・Ex・自機ショットの座標を1tickに1レコード書くリングバッファ。</summary>
/// <remarks>
/// 被弾窓を取得するときに読む。書くのはゲームに注入したDLL。通し番号は主リング（<see cref="TickBusLayout"/>）と共通なので番号が同じレコードは同じtickのもの。
/// 定数は<c>native/th09_tickhook/tickbus.h</c>の<c>COORDBUS_*</c>を手でコピーしている。<c>TH09.Generated.TickWords</c>には主リングの定数しかない。
/// 値がずれても例外は出ない。座標を別のスロットのものとして読んでしまう。<c>csharp/tools/test_tickbus_constants.py</c>がtickbus.hと同じ値かを検査する。
/// </remarks>
public static class CoordLayout
{
    public const string DefaultName = @"Local\TH09TickCoord";

    public const uint Magic = 0x43543954u;
    public const uint Version = 11u;
    public const int HeaderSize = 256;
    public const int RecordSize = 44040;
    public const int Capacity = 8192;

    // ゲームの配列の要素数。Exは1Pと2Pの共有で、ほかはサイドごとの数
    // BlastSlotsだけはゲームの配列と関係なく1tickに記録できる爆風の数
    public const int BulletSlots = 537;
    public const int EnemySlots = 128;
    public const int LaserSlots = 48;
    public const int ExSlots = 256;
    public const int ShotSlots = 128;
    public const int BlastSlots = 32;
    public const int HitlistSlots = 128;

    /// <summary>1サイドの弾と敵のスロット数。</summary>
    public const int SideSlots = BulletSlots + EnemySlots;

    /// <summary>両サイドのレーザーのスロット数。<c>laser_*</c>の要素数。前半が1P。</summary>
    public const int LaserTotal = 2 * LaserSlots;

    /// <summary>両サイドの自機ショットのスロット数。<c>shot_*</c>の要素数。前半（0〜127）が1P。</summary>
    public const int ShotTotal = 2 * ShotSlots;

    /// <summary>両サイドの危険物リスト（当たり判定の候補の一覧）の要素数。<c>hitlist_*</c>の要素数。前半（0〜127）が1P。</summary>
    /// <remarks>
    /// 添字はスロット番号ではなくそのtickに登録された順番。ゲームは毎フレーム件数を0に戻して前から詰め直す。同じ添字でも次のtickには別の物が入る。
    /// 件数は主リングの<c>pN_hit_list_count</c>にある（bit31が1のときだけ有効）。
    /// </remarks>
    public const int HitlistTotal = 2 * HitlistSlots;

    /// <summary><c>x</c> / <c>y</c> / <c>kind</c> / <c>state</c>の要素数。</summary>
    /// <remarks>
    /// スロットの並び:
    /// 0〜536 = 1Pの弾 / 537〜664 = 1Pの敵
    /// 665〜1201 = 2Pの弾 / 1202〜1329 = 2Pの敵
    /// 1330〜1377 = 1Pのレーザー / 1378〜1425 = 2Pのレーザー
    /// 1426〜1681 = Ex（撃ったサイドは<c>ex_side</c>で見る）
    /// 1682〜1809 = 1Pの自機ショット / 1810〜1937 = 2Pの自機ショット
    /// 爆風と危険物リストは専用の区画だけにありこの並びには入らない。
    /// </remarks>
    public const int Slots = 2 * SideSlots + LaserTotal + ExSlots + ShotTotal;

    /// <summary>通し番号をリングの中の位置に直すマスク。</summary>
    public const uint IndexMask = Capacity - 1u;
    public const long TotalSize = HeaderSize + (long)RecordSize * Capacity;

    /// <summary>ヘッダの項目の名前とバイト位置。tickbus.hの<c>COORDBUS_HEADER_FIELDS</c>と同じ順。</summary>
    /// <remarks>
    /// <c>*_error</c>: フックの設置結果。0 = 成功
    /// <c>*_hits</c>: 記録した回数
    /// <c>*_dropped</c>: 記録できずに捨てた回数
    /// <c>*</c>に入る名前: <c>origin</c> = 弾の出どころ / <c>blast</c> = 撃破の爆風 / <c>laser_origin</c> = レーザーを作った敵 / <c>ex_type</c> = Exの種類番号
    /// <c>enemy_kind_clash</c>と<c>hitlist_clamped</c>は0のはずの値。増えたら敵の種別番号と危険物リストの記録に欠けがある。
    /// </remarks>
    public static readonly (string Name, int Offset)[] HeaderFields =
    [
        ("magic", 0x00),
        ("version", 0x04),
        ("record_size", 0x08),
        ("capacity", 0x0C),
        ("write_index", 0x10),
        ("coord_state", 0x14),
        ("last_error", 0x18),
        ("game_pid", 0x1C),
        ("slot_count", 0x20),
        ("enable", 0x24),
        ("coord_ticks", 0x28),
        ("skipped_ticks", 0x2C),
        ("origin_hits", 0x30),
        ("origin_dropped", 0x34),
        ("origin_error", 0x38),
        ("enemy_kind_clash", 0x3C),
        ("blast_hits", 0x40),
        ("blast_dropped", 0x44),
        ("blast_error", 0x48),
        ("hitlist_clamped", 0x4C),
        ("laser_origin_hits", 0x50),
        ("laser_origin_dropped", 0x54),
        ("laser_origin_error", 0x58),
        ("ex_type_hits", 0x5C),
        ("ex_type_dropped", 0x60),
        ("ex_type_error", 0x64),
    ];

    /// <summary>レコードの区画の名前とバイト位置。tickbus.hの<c>COORDBUS_RECORD_FIELDS</c>と同じ順。</summary>
    /// <remarks>
    /// 座標・大きさ・角度はfloatのビットのまま入っている。<c>state</c>と<c>kind</c>の意味はスロットの種類ごとに違う。
    /// <c>state</c>:
    /// 弾: 下位3bitが0 = 空き / 1〜5 = 使用中 / 6 = 配列の終端の目印。bit3以上に弾の出どころが入っている
    /// 敵: bit0が1なら使用中
    /// レーザー: 下位3bitが0 = 空き / 0以外 = 使用中。bit3以上に作った敵が入っている
    /// Ex: 0 = 空き / 1 = 使用中
    /// 自機ショット: 0 = 空き / 1 = 生存 / 2 = 命中後の消滅演出
    /// <c>kind</c>:
    /// 弾: 下位16bitがスプライト番号で上位16bitが色
    /// 敵: 種別のフラグ（<c>zEnemy+0x3380</c>）。bit16〜23に種別番号（<c>zEnemy+0x3368</c>）が入っている
    /// レーザー: 下位16bitがtransform_flagsで上位16bitが色
    /// Ex: 更新関数のアドレス。Exの種類ごとに決まっている
    /// 自機ショット: スプライト番号・挙動の種類・ショットの定義の位置
    /// </remarks>
    public static readonly (string Name, int Offset)[] RecordFields =
    [
        ("seq_begin", 0x0000),
        ("flags", 0x0004),
        ("x", 0x0008),
        ("y", 0x1E50),
        ("kind", 0x3C98),
        ("laser_angle", 0x5AE0),
        ("laser_tail", 0x5C60),
        ("laser_head", 0x5DE0),
        ("laser_width", 0x5F60),
        ("laser_timer", 0x60E0),
        ("laser_gate0", 0x6260),
        ("laser_gate2", 0x63E0),
        ("laser_phase", 0x6560),
        ("ex_timer", 0x66E0),
        ("ex_side", 0x6AE0),
        ("ex_variant", 0x6EE0),
        ("shot_w", 0x72E0),
        ("shot_h", 0x76E0),
        ("blast_x", 0x7AE0),
        ("blast_y", 0x7B60),
        ("blast_kind", 0x7BE0),
        ("blast_word", 0x7C60),
        ("hitlist_x", 0x7CE0),
        ("hitlist_y", 0x80E0),
        ("hitlist_pivot_x", 0x84E0),
        ("hitlist_pivot_y", 0x88E0),
        ("hitlist_half_x", 0x8CE0),
        ("hitlist_half_y", 0x90E0),
        ("hitlist_radius", 0x94E0),
        ("hitlist_angle", 0x98E0),
        ("state", 0x9CE0),
        ("seq_end", 0xAC04),
    ];

    /// <summary><see cref="CoordColumns"/>で並べ替える区画の名前・バイト位置・要素数・u16か。</summary>
    /// <remarks><c>flags</c>はtickごとに1個。保存するときの列の名前は<c>coord_flags</c>になる。</remarks>
    public static readonly (string Name, int Offset, int Slots, bool IsU16)[] ColumnBlocks = MakeBlocks();

    private static (string, int, int, bool)[] MakeBlocks()
    {
        int Off(string name)
        {
            foreach (var (n, o) in RecordFields)
                if (string.Equals(n, name, StringComparison.Ordinal)) return o;
            throw new TickBusLayoutException($"座標リングに{name}という区画がありません");
        }
        var list = new List<(string, int, int, bool)>
        {
            ("x", Off("x"), Slots, false),
            ("y", Off("y"), Slots, false),
            ("kind", Off("kind"), Slots, false),
            ("state", Off("state"), Slots, true),
        };
        foreach (var n in (string[])["laser_angle", "laser_tail", "laser_head", "laser_width",
                                     "laser_timer", "laser_gate0", "laser_gate2", "laser_phase"])
            list.Add((n, Off(n), LaserTotal, false));
        foreach (var n in (string[])["ex_timer", "ex_side", "ex_variant"])
            list.Add((n, Off(n), ExSlots, false));
        foreach (var n in (string[])["shot_w", "shot_h"])
            list.Add((n, Off(n), ShotTotal, false));
        list.Add(("flags", Off("flags"), 1, false));
        foreach (var n in (string[])["blast_x", "blast_y", "blast_kind", "blast_word"])
            list.Add((n, Off(n), BlastSlots, false));
        foreach (var n in (string[])["hitlist_x", "hitlist_y", "hitlist_pivot_x", "hitlist_pivot_y",
                                     "hitlist_half_x", "hitlist_half_y", "hitlist_radius",
                                     "hitlist_angle"])
            list.Add((n, Off(n), HitlistTotal, false));
        return [.. list];
    }

    /// <summary>通し番号<paramref name="index"/>のレコードのバイト位置。</summary>
    /// <remarks>通し番号は主リングと共通だがリングの長さは違う（主リングは32768で座標リングは8192）。</remarks>
    public static long RecordOffset(uint index) => HeaderSize + (long)(index & IndexMask) * RecordSize;

    /// <summary>ヘッダを受け付けない理由を返す。問題がなければ<c>null</c>。</summary>
    /// <remarks>
    /// DLLの<c>coordbus_header_ok</c>と同じ5項目を同じ順に調べる。<c>Field</c>は合わなかった項目の名前。DLLと同じ理由で拒否したかを検査が比べる。
    /// スロット数が違うと座標が別のスロットに入るので<c>slot_count</c>も調べる。
    /// </remarks>
    public static (string Field, string Message)? RejectReason(CoordBusHeader h)
    {
        if (h.Magic != Magic) return ("magic", $"magicが違います: {h.Magic}（期待{Magic}）");
        if (h.Version != Version) return ("version", $"versionが違います: {h.Version}（期待{Version}）");
        if (h.RecordSizeWord != RecordSize) return ("record_size", $"record_sizeが違います: {h.RecordSizeWord}（期待{RecordSize}）");
        if (h.CapacityWord != Capacity) return ("capacity", $"capacityが違います: {h.CapacityWord}（期待{Capacity}）");
        if (h.SlotCount != Slots) return ("slot_count", $"slot_countが違います: {h.SlotCount}（期待{Slots}）");
        return null;
    }

    /// <summary>ヘッダを検証する。合わなければ例外を出す。</summary>
    public static void VerifyHeader(CoordBusHeader h)
    {
        var bad = RejectReason(h);
        if (bad is not null)
            throw new TickBusLayoutException($"座標リングの{bad.Value.Message}。DLLと読む側の世代が食い違っています。");
    }

    /// <summary><see cref="RecordFields"/>と<see cref="ColumnBlocks"/>の書き間違いを見つける。</summary>
    public static void SelfCheck()
    {
        int prev = -1;
        foreach (var (name, off) in RecordFields)
        {
            if (off % 4 != 0) throw new TickBusLayoutException($"座標{name}: オフセット0x{off:X}が4の倍数ではありません");
            if (off <= prev) throw new TickBusLayoutException($"座標{name}: オフセットが昇順ではありません");
            prev = off;
        }
        // 読む側はレコードの末尾の4Bをseq_endとして読む
        int seqEnd = RecordFields[^1].Offset;
        if (seqEnd + 4 != RecordSize)
            throw new TickBusLayoutException($"座標レコードのseq_endがレコード末尾に接していません（0x{seqEnd:X} + 4 != {RecordSize}）");
        // 区画の合計がレコードの大きさと同じ（隙間がない）
        long sum = 4 + 4 + 4;   // seq_begin + flags + seq_end
        foreach (var (name, _off, slots, isU16) in ColumnBlocks)
        {
            if (string.Equals(name, "flags", StringComparison.Ordinal)) continue;  // 上で数えた
            sum += (long)slots * (isU16 ? 2 : 4);
        }
        if (sum != RecordSize)
            throw new TickBusLayoutException($"座標レコードの区画の合計が{sum}Bで、RecordSize {RecordSize}Bと合いません");
        if ((Capacity & (int)IndexMask) != 0)
            throw new TickBusLayoutException($"COORDBUS_CAPACITYは2の冪でなければなりません: {Capacity}");
    }
}

/// <summary>座標リングのヘッダ（256B）。</summary>
public readonly struct CoordBusHeader(uint[] words)
{
    public uint[] Words { get; } = words;

    public uint At(int byteOffset) => Words[byteOffset >> 2];

    public uint Magic => At(0x00);
    public uint Version => At(0x04);
    public uint RecordSizeWord => At(0x08);
    public uint CapacityWord => At(0x0C);
    public uint WriteIndex => At(0x10);
    public uint CoordState => At(0x14);
    public uint LastError => At(0x18);
    public uint GamePid => At(0x1C);
    public uint SlotCount => At(0x20);

    /// <summary>0ならDLLは座標リングを開くが書かない。0以外なら書く。</summary>
    public uint Enable => At(0x24);

    public uint CoordTicks => At(0x28);
    public uint SkippedTicks => At(0x2C);
}
