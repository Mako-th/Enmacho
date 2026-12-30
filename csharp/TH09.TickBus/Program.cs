using System.Globalization;
using System.Text;
using System.Text.Json;

namespace TH09.TickBus;

/// <summary>主リングと座標リングの中身を表示・出力する診断用のコマンド。</summary>
/// <remarks>
/// 共有メモリは読み取り専用で開くのでゲームには影響しない。
/// <c>--parity</c>と<c>--coord-parity</c>は読んだ内容をJSONに書く。検査がこれを別に読んだ結果と比べる。2つのプロセスが同じ瞬間に読むことはできないので、時刻ではなく通し番号で対応付ける。
/// </remarks>
public static class Program
{
    public static int Main(string[] args)
    {
        // 端末の文字コードがcp932でも日本語が文字化けしないようにする
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch (IOException) { }
        try
        {
            return Run(args);
        }
        catch (TickBusLayoutException exc)
        {
            Console.Error.WriteLine("レイアウト: " + exc.Message);
            return 1;
        }
        catch (Exception exc)
        {
            Console.Error.WriteLine(exc.GetType().Name + ": " + exc.Message);
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        if (args.Length == 0 || args.Contains("--help") || args.Contains("-h"))
        {
            Help();
            return args.Length == 0 ? 2 : 0;
        }

        string mode = args[0];
        var opt = ParseOptions(args.Skip(1));

        return mode switch
        {
            "--selftest" => SelfTest.Run(Console.Out) == 0 ? 0 : 1,
            "--constants" => DumpConstants(),
            "--header" => DumpHeader(opt),
            "--parity" => Parity(opt),
            "--coord-header" => DumpCoordHeader(opt),
            "--coord-parity" => CoordParity(opt),
            _ => Usage($"未知のモードです: {mode}"),
        };
    }

    private static void Help()
    {
        Console.WriteLine("""
th09_tickbus — Tick Bus / 座標リングを読み取り専用で読む

  --selftest                            共有メモリを触らずに走る自己検査
  --constants                           実行時の定数をkey=value で出す（コピーの検査用）
  --header       --name <名前>          主リングのヘッダを出す（検証もする）
  --parity       --name <名前> --out <json> [--start N | --from-head | --seconds S] [--limit N]
                                        レコードをseqごとにJSONへ出力する（突き合わせ用）
  --coord-header --name <名前>          座標リングのヘッダを出す
  --coord-parity --name <名前> --out <json> --first N --count M
                                        被弾窓を1本読んで内訳とdigestをJSONへ出力する

  共通: --margin N（既定64） --adonis（Execution TypeをNetwork Play側にする）
        --rewind N（--from-head / --seconds のときheadから何tick戻って読み始めるか）

名前を省くと本物のバス（Local\TH09TickBus / Local\TH09TickCoord）を読みます。
  **読み取り専用でしか開きません**。作る機能を持たないので、居なければ素直に失敗します。
合成のバスは必ず別名にしてください（本物の名前で作ると本番の記録を壊すおそれがあります）。
""");
    }

    private static int Usage(string message)
    {
        Console.Error.WriteLine(message);
        Console.Error.WriteLine("--help を見てください。");
        return 2;
    }

    private sealed class Options
    {
        public string? Name;
        public string? Out;
        public uint? Start;
        public double? Seconds;
        public int Limit = 100000;
        public int Margin = RingReader.DefaultMargin;
        public int Rewind;
        public bool FromHead;
        public uint First;
        public int Count;
        public bool Adonis;
    }

    private static Options ParseOptions(IEnumerable<string> args)
    {
        var o = new Options();
        var list = args.ToList();
        for (int i = 0; i < list.Count; i++)
        {
            string a = list[i];
            string Next(string what)
            {
                if (i + 1 >= list.Count) throw new TickBusLayoutException($"{what}に値がありません");
                return list[++i];
            }
            switch (a)
            {
                case "--name": o.Name = Next(a); break;
                case "--out": o.Out = Next(a); break;
                case "--start": o.Start = uint.Parse(Next(a), CultureInfo.InvariantCulture); break;
                case "--seconds": o.Seconds = double.Parse(Next(a), CultureInfo.InvariantCulture); break;
                case "--limit": o.Limit = int.Parse(Next(a), CultureInfo.InvariantCulture); break;
                case "--margin": o.Margin = int.Parse(Next(a), CultureInfo.InvariantCulture); break;
                case "--rewind": o.Rewind = int.Parse(Next(a), CultureInfo.InvariantCulture); break;
                case "--first": o.First = uint.Parse(Next(a), CultureInfo.InvariantCulture); break;
                case "--count": o.Count = int.Parse(Next(a), CultureInfo.InvariantCulture); break;
                case "--from-head": o.FromHead = true; break;
                case "--adonis": o.Adonis = true; break;
                default: throw new TickBusLayoutException($"未知の引数です: {a}");
            }
        }
        return o;
    }

    /// <summary>実行中のexeが使っている定数を<c>key=value</c>で出力する。</summary>
    /// <remarks>座標リングの定数は手でコピーしたものなので、<c>csharp/tools/test_tickbus_constants.py</c>がこの出力をtickbus.hと比べる。</remarks>
    private static int DumpConstants()
    {
        Console.WriteLine($"tick.name={TickBusReader.DefaultName}");
        Console.WriteLine($"tick.magic={TickBusLayout.Magic}");
        Console.WriteLine($"tick.version={TickBusLayout.Version}");
        Console.WriteLine($"tick.header_size={TickBusLayout.HeaderSize}");
        Console.WriteLine($"tick.record_size={TickBusLayout.RecordSize}");
        Console.WriteLine($"tick.capacity={TickBusLayout.Capacity}");
        Console.WriteLine($"tick.index_mask={TickBusLayout.IndexMask}");
        Console.WriteLine($"tick.total_size={TickBusLayout.TotalSize}");
        Console.WriteLine($"tick.seq_building={TickBusLayout.SeqBuilding}");
        Console.WriteLine($"tick.flag_replaymgr_valid={TickBusBits.FlagReplaymgrValid}");
        foreach (var (name, off) in TickBusLayout.HeaderFields) Console.WriteLine($"tick.header.{name}={off}");
        foreach (var (name, off) in TickBusLayout.RecordFields) Console.WriteLine($"tick.field.{name}={off}");
        Console.WriteLine($"coord.name={CoordLayout.DefaultName}");
        Console.WriteLine($"coord.magic={CoordLayout.Magic}");
        Console.WriteLine($"coord.version={CoordLayout.Version}");
        Console.WriteLine($"coord.header_size={CoordLayout.HeaderSize}");
        Console.WriteLine($"coord.record_size={CoordLayout.RecordSize}");
        Console.WriteLine($"coord.capacity={CoordLayout.Capacity}");
        Console.WriteLine($"coord.bullet_slots={CoordLayout.BulletSlots}");
        Console.WriteLine($"coord.enemy_slots={CoordLayout.EnemySlots}");
        Console.WriteLine($"coord.laser_slots={CoordLayout.LaserSlots}");
        Console.WriteLine($"coord.laser_total={CoordLayout.LaserTotal}");
        Console.WriteLine($"coord.ex_slots={CoordLayout.ExSlots}");
        Console.WriteLine($"coord.shot_slots={CoordLayout.ShotSlots}");
        Console.WriteLine($"coord.shot_total={CoordLayout.ShotTotal}");
        Console.WriteLine($"coord.blast_slots={CoordLayout.BlastSlots}");
        Console.WriteLine($"coord.side_slots={CoordLayout.SideSlots}");
        Console.WriteLine($"coord.slots={CoordLayout.Slots}");
        Console.WriteLine($"coord.index_mask={CoordLayout.IndexMask}");
        Console.WriteLine($"coord.total_size={CoordLayout.TotalSize}");
        foreach (var (name, off) in CoordLayout.HeaderFields) Console.WriteLine($"coord.header.{name}={off}");
        foreach (var (name, off) in CoordLayout.RecordFields) Console.WriteLine($"coord.field.{name}={off}");
        for (int i = 0; i < CoordLayout.ColumnBlocks.Length; i++)
        {
            var b = CoordLayout.ColumnBlocks[i];
            Console.WriteLine($"coord.block.{i}={b.Name},{b.Offset},{b.Slots},{(b.IsU16 ? 2 : 4)}");
        }
        return 0;
    }

    // -- 主リング ------------------------------------------------------------

    private static int DumpHeader(Options o)
    {
        string name = o.Name ?? TickBusReader.DefaultName;
        using var bus = TickBusReader.Open(name);
        var h = bus.ReadHeader();
        foreach (var (word, off) in TickBusLayout.HeaderFields)
            Console.WriteLine($"  {word,-18} 0x{off:X03}  {h.At(off)}");
        var bad = TickBusLayout.RejectReason(h);
        if (bad is null)
        {
            Console.WriteLine("ヘッダはTick Bus v" + TickBusLayout.Version + "として正当です。");
            return 0;
        }
        // 検査が「reject=」の後ろの名前を読む
        Console.Error.WriteLine($"拒否しました（reject={RejectField(bad.Value)}）。");
        return 1;
    }

    private static int Parity(Options o)
    {
        if (o.Out is null) return Usage("--out が要ります。");
        string name = o.Name ?? TickBusReader.DefaultName;
        using var bus = TickBusReader.OpenVerified(name);
        var reader = new RingReader(bus, o.Margin);
        var records = new List<TickRecord>();

        if (o.Start is not null)
        {
            // 書き込みの止まった検査用のバスを決まった位置から読む
            reader.NextIndex = o.Start;
            records.AddRange(reader.Poll(o.Limit));
        }
        else if (o.FromHead)
        {
            // 書き込みの止まったバスで巻き戻しを検査する。--secondsを使うと経過時間の影響で何tick戻ったかが分からなくなる
            reader.StartAtHead(o.Rewind);
            records.AddRange(reader.Poll(o.Limit));
        }
        else
        {
            // 書き込みが続いているバスを指定した秒数だけ追いかけて読む（実機用）
            reader.StartAtHead(o.Rewind);
            var deadline = DateTime.UtcNow.AddSeconds(o.Seconds ?? 3.0);
            while (DateTime.UtcNow < deadline && records.Count < o.Limit)
            {
                var got = reader.Poll(o.Limit - records.Count);
                if (got.Count == 0) Thread.Sleep(1);
                else records.AddRange(got);
            }
        }

        var header = bus.ReadHeader();
        using var stream = File.Create(o.Out);
        using var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false });
        w.WriteStartObject();
        w.WriteString("impl", "csharp");
        w.WriteString("name", name);
        w.WriteStartObject("header");
        foreach (var (word, off) in TickBusLayout.HeaderFields) w.WriteNumber(word, header.At(off));
        w.WriteEndObject();
        w.WriteStartObject("counters");
        w.WriteNumber("gap_events", reader.GapEvents);
        w.WriteNumber("lost_records", reader.LostRecords);
        w.WriteNumber("torn_records", reader.TornRecords);
        w.WriteNumber("read_records", reader.ReadRecords);
        w.WriteNumber("rewound", reader.Rewound);
        if (reader.NextIndex is null) w.WriteNull("next_index"); else w.WriteNumber("next_index", reader.NextIndex.Value);
        w.WriteEndObject();
        w.WriteStartArray("records");
        foreach (var rec in records)
        {
            w.WriteStartObject();
            w.WriteNumber("seq", rec.Seq);
            w.WriteStartObject("words");
            foreach (var (word, off) in TickBusLayout.RecordFields) w.WriteNumber(word, rec.At(off));
            w.WriteEndObject();
            w.WriteStartObject("snapshot");
            foreach (var (key, value) in SnapshotMapper.FromRecord(rec, o.Adonis)) WriteSnap(w, key, value);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
        w.Flush();
        Console.WriteLine($"{name}: {records.Count}レコードを{o.Out}へ書きました"
            + $"（torn {reader.TornRecords} / 欠落{reader.LostRecords} / 再同期{reader.GapEvents}）");
        return 0;
    }

    /// <summary>Snapshotの値を1つ書く。floatはdoubleのビットを16進で書く。10進では丸め方の違いで同じ値でも文字列が変わることがあるため。</summary>
    private static void WriteSnap(Utf8JsonWriter w, string key, SnapValue v)
    {
        switch (v.Kind)
        {
            case SnapValue.K.Int: w.WriteNumber(key, v.IntValue); break;
            case SnapValue.K.Float: w.WriteString(key, "f:" + BitConverter.DoubleToUInt64Bits(v.FloatValue).ToString("x16", CultureInfo.InvariantCulture)); break;
            default: w.WriteString(key, "s:" + v.StrValue); break;
        }
    }

    // -- 座標リング ----------------------------------------------------------

    private static int DumpCoordHeader(Options o)
    {
        string name = o.Name ?? CoordLayout.DefaultName;
        using var bus = CoordBusReader.Open(name);
        var h = bus.ReadHeader();
        foreach (var (word, off) in CoordLayout.HeaderFields)
            Console.WriteLine($"  {word,-18} 0x{off:X02}  {h.At(off)}");
        var bad = CoordLayout.RejectReason(h);
        if (bad is null)
        {
            Console.WriteLine("ヘッダはCoord Bus v" + CoordLayout.Version + "として正当です。"
                + (h.Enable == 0 ? "enable=0 なのでDLLは開きますが書きません。" : ""));
            return 0;
        }
        Console.Error.WriteLine($"拒否しました（reject={bad.Value.Field} 理由: {bad.Value.Message}）。");
        return 1;
    }

    private static int CoordParity(Options o)
    {
        if (o.Out is null) return Usage("--out が要ります。");
        string name = o.Name ?? CoordLayout.DefaultName;
        using var bus = CoordBusReader.OpenVerified(name);
        var reader = new CoordRingReader(bus, o.Margin);
        var win = reader.ReadWindow(o.First, o.Count);
        var header = bus.ReadHeader();

        using var stream = File.Create(o.Out);
        using var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false });
        w.WriteStartObject();
        w.WriteString("impl", "csharp");
        w.WriteString("name", name);
        w.WriteStartObject("header");
        foreach (var (word, off) in CoordLayout.HeaderFields) w.WriteNumber(word, header.At(off));
        w.WriteEndObject();
        if (win is null)
        {
            w.WriteNull("window");
        }
        else
        {
            w.WriteStartObject("window");
            w.WriteNumber("first", win.First);
            w.WriteNumber("count", win.Count);
            w.WriteNumber("requested_first", win.RequestedFirst);
            w.WriteNumber("requested_count", win.RequestedCount);
            w.WriteNumber("skipped_head", win.SkippedHead);
            w.WriteNumber("stopped_ticks", win.StoppedTicks);
            w.WriteNumber("unwritten_tail", win.UnwrittenTail);
            if (win.Slack is null) w.WriteNull("slack"); else w.WriteNumber("slack", win.Slack.Value);
            if (win.StoppedAt is null) w.WriteNull("stopped_at"); else w.WriteNumber("stopped_at", win.StoppedAt.Value);
            w.WriteString("raw_sha256", CoordColumns.Sha256Hex(win.Raw));
            w.WriteStartObject("blocks");
            foreach (var (block, digest) in CoordColumns.BlockDigests(win.Raw, win.Count)) w.WriteString(block, digest);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        w.WriteStartObject("counters");
        w.WriteNumber("torn_records", reader.TornRecords);
        w.WriteNumber("read_ticks", reader.ReadTicks);
        w.WriteNumber("raced_reads", reader.RacedReads);
        if (reader.MinSlack is null) w.WriteNull("min_slack"); else w.WriteNumber("min_slack", reader.MinSlack.Value);
        if (reader.LastSlack is null) w.WriteNull("last_slack"); else w.WriteNumber("last_slack", reader.LastSlack.Value);
        if (reader.LastMiss is null) w.WriteNull("last_miss"); else w.WriteString("last_miss", MissName(reader.LastMiss.Value));
        w.WriteEndObject();
        w.WriteEndObject();
        w.Flush();
        Console.WriteLine($"{name}: 被弾窓{(win is null ? "取れず" : win.Count + " tick")}を{o.Out}へ書きました"
            + (reader.LastMiss is null ? "" : $"（miss={MissName(reader.LastMiss.Value)}）"));
        return 0;
    }

    /// <summary>合わなかったヘッダの項目の名前。</summary>
    private static string RejectField(TickBusLayout.HeaderReject r) => r switch
    {
        TickBusLayout.HeaderReject.Magic => "magic",
        TickBusLayout.HeaderReject.Version => "version",
        TickBusLayout.HeaderReject.RecordSize => "record_size",
        _ => "capacity",
    };

    private static string MissName(CoordMiss miss) => miss switch
    {
        CoordMiss.Overrun => "overrun",
        _ => "unwritten",
    };
}
