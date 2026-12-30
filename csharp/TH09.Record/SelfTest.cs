using System.Globalization;
using System.Reflection;
using System.Text;
using Microsoft.Data.Sqlite;
using TH09.Layer0;
using TH09.Record.Generated;
using TH09.TickBus;

namespace TH09.Record;

/// <summary>自己検査。ゲームにも本体DBにも触らず、一時フォルダの中だけで動く。</summary>
/// <remarks>実データに1件もない値を合成データで試す。わざと壊した入力が不合格になることも検証する。期待値との比較は<c>csharp/tools/test_record_*.py</c>が行う。</remarks>
public static class SelfTest
{
    private static bool _ok = true;
    private static int _checks;

    private static void Chk(string label, bool cond)
    {
        _checks++;
        Console.WriteLine($"  {(cond ? "ok  " : "NG  ")}{label}");
        _ok = _ok && cond;
    }

    /// <returns>0 = 合格、1 = 不合格、2 = 1つも検査しなかった。</returns>
    public static int Run()
    {
        _ok = true;
        _checks = 0;
        var work = Path.Combine(Path.GetTempPath(), "th09_record_selftest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            PathsTests(work);
            SaveDataBackupTests(work);
            SchemaTests(work);
            OpenFailureTests(work);
            TokenTests();
            SyntheticDumpTests(work);
            EmptySegmentTests(work);
            ColumnRoleTests();
            ArchiveFieldTests();
            LegacyTests();
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch (IOException) { }
        }

        Console.WriteLine();
        if (_checks == 0)
        {
            Console.WriteLine("1つも検査していません。これは『全部通った』ではありません。");
            return 2;
        }
        Console.WriteLine(_ok ? $"すべてok（{_checks}件）" : $"失敗あり（{_checks}件中）");
        Console.WriteLine("これで基準と一致したわけではありません。基準側で突き合わせます。");
        return _ok ? 0 : 1;
    }


    private static void PathsTests(string work)
    {
        Console.WriteLine("=== 置き場所（配布時のパス規約）===");

        var portable = Path.Combine(work, "portable");
        Directory.CreateDirectory(portable);
        var pBare = Paths.Resolve(portable);
        Chk("dataがまだ無いフォルダでも、状態の置き場所はdataの下（前のバージョンの並びの判定はもう無い）",
            string.Equals(pBare.MainDb, Path.Combine(portable, Paths.StateDirName, Paths.MainDbDefault), StringComparison.OrdinalIgnoreCase)
            && string.Equals(pBare.StateDir, Path.Combine(portable, Paths.StateDirName), StringComparison.OrdinalIgnoreCase));
        Directory.CreateDirectory(Path.Combine(portable, Paths.StateDirName));
        var p1 = Paths.Resolve(portable);
        Chk("目印が無ければポータブル（exeの隣）", p1.Mode == PathMode.Portable);
        Chk("置き場所はexeの隣", string.Equals(p1.DataRoot, portable, StringComparison.OrdinalIgnoreCase));
        Chk("本体DBはexeの隣のdataの下（直下を減らす）",
            string.Equals(p1.MainDb, Path.Combine(portable, Paths.StateDirName, Paths.MainDbDefault), StringComparison.OrdinalIgnoreCase));
        Chk("Layer 0も同じ置き場所の下（分けない）",
            p1.Layer0Db.StartsWith(portable + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        Chk("設定はexeの隣の設定のini",
            string.Equals(p1.ConfigPath, Path.Combine(portable, Paths.SettingsFileName), StringComparison.OrdinalIgnoreCase));
        Chk("セーブデータのバックアップもdataの下（Layer 0のバックアップのdata\\backupとは別のフォルダ）",
            string.Equals(p1.SaveDataBackupRoot, Path.Combine(portable, Paths.StateDirName, Paths.SaveDataBackupDirName), StringComparison.OrdinalIgnoreCase)
            && !string.Equals(p1.SaveDataBackupRoot, p1.BackupRoot, StringComparison.OrdinalIgnoreCase));
        var oldLayout = Path.Combine(work, "old_layout");
        Directory.CreateDirectory(oldLayout);
        File.WriteAllText(Path.Combine(oldLayout, Paths.MainDbDefault), "x", new UTF8Encoding(false));
        Chk("exeの直下に本体DBがあっても旧の並びとは見ず、dataの下を答える",
            string.Equals(Paths.Resolve(oldLayout).MainDb, Path.Combine(oldLayout, Paths.StateDirName, Paths.MainDbDefault), StringComparison.OrdinalIgnoreCase));
        // 一時フォルダが%LOCALAPPDATA%の下にあるので実際のパスを見ても判定できない。既定値が相対パスであることを見る
        Chk("既定の置き場所は相対（絶対の既定＝%LOCALAPPDATA% 等を持たない）",
            !Path.IsPathRooted(Paths.MainDbDefault) && !Path.IsPathRooted(Paths.Layer0DbDefault));

        // .gitだけでリポジトリとみなすと別のリポジトリの下に置いた配布版がそのリポジトリにデータを書いてしまう
        var gitOnly = Path.Combine(work, "gitonly");
        Directory.CreateDirectory(Path.Combine(gitOnly, ".git"));
        Directory.CreateDirectory(Path.Combine(gitOnly, "app"));
        Chk("`.git` があるだけならポータブルのまま（配布物がgitの下でも巻き込まれない）",
            Paths.Resolve(Path.Combine(gitOnly, "app")).Mode == PathMode.Portable);

        var repo = Path.Combine(work, "repo");
        Directory.CreateDirectory(Path.Combine(repo, "python"));
        Directory.CreateDirectory(Path.Combine(repo, "project_material_documents"));
        var exeDir = Path.Combine(repo, "csharp", "TH09.Record", "bin");
        Directory.CreateDirectory(exeDir);
        var p2 = Paths.Resolve(exeDir, distribution: false);
        Chk("目印2つでリポジトリ扱い", p2.Mode == PathMode.Repository);
        Chk("置き場所はリポジトリ直下", string.Equals(p2.DataRoot, repo, StringComparison.OrdinalIgnoreCase));
        Chk("設定はリポジトリ直下の設定のini",
            string.Equals(p2.ConfigPath, Path.Combine(repo, Paths.SettingsFileName), StringComparison.OrdinalIgnoreCase));

        // 配布版の書き出し先dist\はリポジトリの中にあるので目印がそろった場所でもポータブルにする
        Directory.CreateDirectory(Path.Combine(exeDir, Paths.StateDirName));
        var pDist = Paths.Resolve(exeDir, distribution: true);
        Chk("配布版は目印が揃っていてもポータブル", pDist.Mode == PathMode.Portable);
        Chk("配布版の置き場所はexeのフォルダ（リポジトリ直下ではない）",
            string.Equals(pDist.DataRoot, exeDir, StringComparison.OrdinalIgnoreCase));
        Chk("配布版の本体DBはexeの隣のdataの下（本物のDBを向かない）",
            string.Equals(pDist.MainDb, Path.Combine(exeDir, Paths.StateDirName, Paths.MainDbDefault), StringComparison.OrdinalIgnoreCase));
        Chk("開発者版の置き場所は変えない（StateDirはリポジトリ直下）",
            string.Equals(p2.StateDir, repo, StringComparison.OrdinalIgnoreCase)
            && string.Equals(p2.MainDb, Path.Combine(repo, Paths.MainDbDefault), StringComparison.OrdinalIgnoreCase));
        Chk("開発者版のセーブデータのバックアップもdata\\save_backup（同じ規則）",
            string.Equals(p2.SaveDataBackupRoot, Path.Combine(repo, Paths.StateDirName, Paths.SaveDataBackupDirName), StringComparison.OrdinalIgnoreCase));
        Chk("開発者版は同じ入力でリポジトリ扱いのまま",
            Paths.Resolve(exeDir, distribution: false).Mode == PathMode.Repository);
        Chk("1引数版はこのビルドのバージョンに従う",
            Paths.Resolve(exeDir).Mode == (RecordBuildInfo.IsDistribution ? PathMode.Portable : PathMode.Repository));

        var elsewhere = Path.Combine(work, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        var otherDb = Path.Combine(elsewhere, "other.sqlite3");
        File.WriteAllText(Path.Combine(repo, Paths.SettingsFileName),
            "[paths]\ndatabase = " + otherDb + "\nlayer0_db_path = data/l0.db\n",
            new UTF8Encoding(false));
        var p3 = Paths.Resolve(exeDir, distribution: false);
        var report = p3.Diagnose(probe: false);
        var saysOutside = report.Lines.Any(l => l.Contains("保存先の外", StringComparison.Ordinal));
        // 設定で場所を変えられるのは開発者版だけなので配布版のビルドでは期待する結果が逆になる
        if (RecordBuildInfo.IsDistribution)
        {
            Chk("配布版はiniに本体DBの場所が書いてあっても既定の場所を使う",
                string.Equals(p3.MainDb, Path.Combine(repo, Paths.MainDbDefault), StringComparison.OrdinalIgnoreCase)
                && !p3.MainDbFromConfig);
            Chk("配布版はLayer 0の場所も既定のまま",
                string.Equals(p3.Layer0Db, Path.Combine(repo, Paths.Layer0DbDefault), StringComparison.OrdinalIgnoreCase));
            Chk("配布版は読まない鍵のことで保存先の外だと言わない", !saysOutside);
        }
        else
        {
            Chk("iniの絶対パスで本体DBを差し替えられる",
                string.Equals(p3.MainDb, otherDb, StringComparison.OrdinalIgnoreCase) && p3.MainDbFromConfig);
            Chk("相対パスは置き場所を基準にする",
                string.Equals(p3.Layer0Db, Path.Combine(repo, "data", "l0.db"), StringComparison.OrdinalIgnoreCase));
            Chk("置き場所の外を指したら、黙って通さずに言う（分けないのが既定）",
                report.Severity == PathSeverity.Warn && saysOutside);
        }

        // UTF-8として読めないバイト列を書く
        File.WriteAllBytes(Path.Combine(repo, Paths.SettingsFileName), [0xC3, 0x28, 0xFF, 0xFE]);
        var p4 = Paths.Resolve(exeDir, distribution: false);
        Chk("読めないiniは既定値で動く（落ちない）",
            !p4.ConfigLoaded
            && string.Equals(p4.MainDb, Path.Combine(repo, Paths.MainDbDefault), StringComparison.OrdinalIgnoreCase));

        // 親がファイルなのでフォルダを作れない場所
        var blocker = Path.Combine(work, "blocker");
        File.WriteAllBytes(blocker, [0x54]);
        var probe = Paths.Probe(Path.Combine(blocker, "inside"));
        Chk("書けない場所を、書いてみて見つける", probe.Writable == false && probe.Reason is not null);
        var p5 = Paths.Resolve(Path.Combine(blocker, "inside"));
        var rep5 = p5.Diagnose();
        Chk("書けないならFatal", rep5.Severity == PathSeverity.Fatal);
        Chk("『別の場所へ黙って書かない』とはっきり言う",
            rep5.Lines.Any(l => l.Contains("別の場所への書き込みも行いません", StringComparison.Ordinal)));
        Chk("直し方（書き込める場所へ移す）を出す",
            rep5.Lines.Any(l => l.Contains("書き込める場所", StringComparison.Ordinal)));
        Chk("iniに絶対パスを指定する直し方は、その鍵を読む開発者版でだけ出す",
            rep5.Lines.Any(l => l.Contains("絶対パス", StringComparison.Ordinal)) == !RecordBuildInfo.IsDistribution);
        var threw = false;
        try { p5.EnsureWritable(); } catch (IOException) { threw = true; }
        Chk("書けない場所ではEnsureWritableが止める", threw);

        var notYet = Path.Combine(work, "notyet", "deep");
        var probe2 = Paths.Probe(notYet);
        Chk("まだ無いフォルダは、上へ辿って実在する所で試す",
            probe2.Writable == true
            && string.Equals(probe2.Probed, work, StringComparison.OrdinalIgnoreCase));
        Chk("診断はフォルダを作らない（作ると『見ただけ』で物が増える）",
            !Directory.Exists(Path.Combine(work, "notyet")));
        Chk("途中に同じ名前のファイルがあれば、そう言う",
            probe.Reason is not null && probe.Reason.Contains("同じ名前のファイル", StringComparison.Ordinal));

        Chk("書ける場所はOk", Paths.Resolve(portable).Diagnose().Severity == PathSeverity.Ok);

        // VirtualStoreの中に同じフォルダがある場合
        var fakeStore = Path.Combine(work, "fakeVirtualStore");
        var target = Path.Combine(work, "portable");
        var root = Path.GetPathRoot(Path.GetFullPath(target))!;
        var shadow = Path.Combine(fakeStore, Path.GetFullPath(target)[root.Length..]);
        Directory.CreateDirectory(shadow);
        Chk("VirtualStoreに影があれば見つける",
            Paths.FindVirtualStoreShadow(target, fakeStore) is not null);
        Chk("影が無ければnull（『無い』を作らない）",
            Paths.FindVirtualStoreShadow(Path.Combine(work, "repo"), fakeStore) is null);
        var rep8 = Paths.Resolve(target).Diagnose(probe: true, virtualStoreRoot: fakeStore);
        Chk("影が見つかったらFatalにして、その場所を出す",
            rep8.Severity == PathSeverity.Fatal
            && rep8.Lines.Any(l => l.Contains("別の場所にあります", StringComparison.Ordinal)));
        Directory.Delete(shadow, recursive: true);

        Chk("守られたフォルダの判定が効く（Program Files）",
            Paths.IsUnderProtectedRoot(Path.Combine(
                Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files", "TH09")));
        Chk("普通の場所は守られたフォルダではない", !Paths.IsUnderProtectedRoot(work));
    }

    private static void SaveDataBackupTests(string work)
    {
        Console.WriteLine("=== セーブデータのバックアップ（確定の名前の変更が一時的に拒否されるとき）===");
        var src = Path.Combine(work, "sdb_src");
        Directory.CreateDirectory(src);
        File.WriteAllText(Path.Combine(src, "score.dat"), "score", new UTF8Encoding(false));
        var plan = new SaveDataPlan([new SaveDataSource(SaveDataBackup.GameDirSection, src,
                                                        [new SaveDataFile("score.dat", 5)], [])]);
        var when = new DateTime(2026, 11, 5, 12, 0, 0);
        Func<string, long?> plenty = _ => 1L << 40;

        // 2回続けて拒否され、3回目で成功する
        var root1 = Path.Combine(work, "sdb_retry_ok");
        var calls1 = 0;
        var sleeps1 = new List<int>();
        SaveDataBackupResult? r1 = null;
        Exception? e1 = null;
        try
        {
            r1 = SaveDataBackup.Run(plan, root1, when, plenty, (from, to) =>
            {
                calls1++;
                if (calls1 == 1) throw new IOException("合成の拒否");
                if (calls1 == 2) throw new UnauthorizedAccessException("合成の拒否");
                Directory.Move(from, to);
            }, sleeps1.Add);
        }
        catch (Exception e) { e1 = e; }
        Chk("一時的な拒否（IOExceptionとUnauthorizedAccessException）が2回続いても、3回目で取れる",
            e1 is null && r1 is { Outcome: SaveDataBackupOutcome.Done } && calls1 == 3);
        Chk("取れたフォルダに目録とコピーがあり、作業用フォルダは残らない",
            r1?.Folder is { } f1 && File.Exists(Path.Combine(f1, SaveDataBackup.ManifestName))
            && File.ReadAllText(Path.Combine(f1, SaveDataBackup.GameDirSection, "score.dat")) == "score"
            && Directory.GetDirectories(root1).Length == 1);
        Chk("やり直しの前に待つ（1回目の後・2回目の後の2回、間隔は短い方から）",
            sleeps1.Count == 2 && sleeps1[0] > 0 && sleeps1[1] > sleeps1[0]);

        // ずっと拒否される
        var root2 = Path.Combine(work, "sdb_retry_never");
        var calls2 = 0;
        var sleeps2 = new List<int>();
        Exception? e2 = null;
        try
        {
            SaveDataBackup.Run(plan, root2, when, plenty, (_, _) =>
            {
                calls2++;
                throw new UnauthorizedAccessException("合成の拒否");
            }, sleeps2.Add);
        }
        catch (Exception e) { e2 = e; }
        Chk("ずっと拒否なら元の例外のまま失敗する", e2 is UnauthorizedAccessException);
        Chk("やり直しは数回で諦める（試行が2回以上10回以下・待ちの合計が10秒以内）",
            calls2 >= 2 && calls2 <= 10 && sleeps2.Count == calls2 - 1 && sleeps2.Sum() <= 10_000);
        Chk("ずっと拒否でも作業用フォルダも完成した名前のフォルダも残らない",
            Directory.GetFileSystemEntries(root2).Length == 0);

        // 一時的な拒否ではない失敗
        var root3 = Path.Combine(work, "sdb_no_retry");
        var calls3 = 0;
        Exception? e3 = null;
        try
        {
            SaveDataBackup.Run(plan, root3, when, plenty, (_, _) =>
            {
                calls3++;
                throw new InvalidOperationException("合成の失敗");
            }, _ => { });
        }
        catch (Exception e) { e3 = e; }
        Chk("IOException・UnauthorizedAccessException以外はやり直さずそのまま失敗し、作業用フォルダも残らない",
            e3 is InvalidOperationException && calls3 == 1 && Directory.GetFileSystemEntries(root3).Length == 0);
    }


    private static void OpenFailureTests(string work)
    {
        Console.WriteLine("=== 開くのに失敗した本体DBは掴み続けない ===");
        var broken = Path.Combine(work, "broken.sqlite3");
        var garbage = Encoding.ASCII.GetBytes(new string('x', 4096));
        File.WriteAllBytes(broken, garbage);

        Exception? failed = null;
        try { RecordDb.OpenReadWrite(broken).Dispose(); }
        catch (SqliteException e) { failed = e; }
        Chk("壊れたファイルは開いた後のPRAGMAで失敗する（下の検査の母数）", failed is not null);
        Chk("失敗した後のファイルは消せる（接続を閉じている）", CanDelete(broken));

        // 開いたままなら消せないことを見る。消せてしまうと上の検査では閉じ忘れが分からない
        var other = Path.Combine(work, "held.sqlite3");
        using (RecordDb.OpenReadWrite(other))
            Chk("開いたままなら消せない", File.Exists(other) && !CanDelete(other));
    }

    private static bool CanDelete(string path)
    {
        try { File.Delete(path); return true; }
        catch (IOException) { return false; }
    }

    private static void SchemaTests(string work)
    {
        Console.WriteLine("=== スキーマの原本（定義元から作った形と作成物のフィンガープリントを突き合わせる）===");
        Chk($"フィンガープリントが作成物と一致（{RecordSchema.Sha256[..12]}…）",
            string.Equals(Schema.Fingerprint(), RecordSchema.Sha256, StringComparison.Ordinal));

        using var refDb = Schema.CreateFrom(Path.Combine(work, "reference.sqlite3"));
        var want = Schema.Shapes(refDb);
        Chk($"定義元だけから{RecordSchema.TableCount}表を組める（実測{want.Count}表）",
            want.Count == RecordSchema.TableCount);
        var cols = want.Sum(kv => kv.Value.Count);
        Chk($"列は{cols}本（0なら何も見ていない）", cols > 0);
        Chk("同じ形どうしなら差は0件（誤検出しない）",
            Schema.Compare(want, want).Fatal.Count == 0);

        // 形を1か所ずつ壊し、どれも違いとして見つかることを見る
        foreach (var (label, mutate) in Mutations())
        {
            var got = Clone(want);
            var changed = mutate(got);
            Chk($"素材を壊せた（{label}）——壊せないなら次の行は何も見ていない", changed);
            if (!changed) continue;
            var diff = Schema.Compare(want, got);
            Chk($"{label} → 落ちる（差{diff.Fatal.Count}件）", diff.Fatal.Count > 0);
        }

        // 足りない列はEnsureShapeでは足されない
        var older = Clone(want);
        older["replay_scan_items"].RemoveAll(c => c.Name == "coord_ticks");
        var d1 = Schema.Compare(want, older);
        Chk("列が1本無い実DBは致命的（移行待ちに回さない）",
            d1.Fatal.Count > 0 && d1.Pending.Count == 0);

        // 表が足りない古いDBを実際に作ってEnsureShapeで足せることを見る
        var oldPath = Path.Combine(work, "old.sqlite3");
        using (var old = Schema.CreateFrom(oldPath))
        {
            const string dropped = "replay_marks";
            RecordDb.Exec(old.Connection, $"DROP TABLE \"{dropped}\"");
            var before = Schema.Compare(want, Schema.Shapes(old));
            Chk($"表{dropped}を落としたDBは「移行待ち」として見える"
                + $"（致命{before.Fatal.Count} / 移行待ち{before.Pending.Count}）",
                before.Fatal.Count == 0 && before.Pending.Count == 1);
            Schema.EnsureShape(old);
            var after = Schema.Compare(want, Schema.Shapes(old));
            Chk($"EnsureShapeが表{dropped}を作り直し、定義元との差が0件になる"
                + $"（致命{after.Fatal.Count} / 移行待ち{after.Pending.Count}）",
                after.Fatal.Count == 0 && after.Pending.Count == 0);
            var twice = Schema.Shapes(old);
            Schema.EnsureShape(old);
            Chk("もう一度EnsureShapeしても何も起きない（冪等）",
                Schema.Compare(twice, Schema.Shapes(old)).Fatal.Count == 0
                && Schema.Shapes(old).Sum(kv => kv.Value.Count) == twice.Sum(kv => kv.Value.Count));
        }

        var extra = Clone(want);
        extra["th09_stray"] = [new ColumnShape("x", "INTEGER", 0, null, 0)];
        Chk("定義元に無い表が実DBにあったら致命的",
            Schema.Compare(want, extra).Fatal.Count > 0);
    }

    private static Dictionary<string, List<ColumnShape>> Clone(Dictionary<string, List<ColumnShape>> src) =>
        src.ToDictionary(kv => kv.Key, kv => new List<ColumnShape>(kv.Value), StringComparer.Ordinal);

    /// <summary>形の壊し方の一覧。各関数の戻り値は実際に変えられたかどうか。</summary>
    private static List<(string, Func<Dictionary<string, List<ColumnShape>>, bool>)> Mutations() =>
    [
        ("列を1本落とす", m => m["sessions"].RemoveAll(c => c.Name == "notes") > 0),
        ("型を変える（TEXT → INTEGER）", m => Replace(m, "events", "wall_time", c => c with { Type = "INTEGER" })),
        ("NOT NULLを外す", m => Replace(m, "clear_bonuses", "total_bonus", c => c with { NotNull = 0 })),
        ("既定値を変える", m => Replace(m, "replay_paths", "is_current", c => c with { Default = "0" })),
        ("主キーを外す", m => Replace(m, "db_meta", "key", c => c with { Pk = 0 })),
        ("表を1つ増やす", m => m.TryAdd("th09_stray", [new ColumnShape("x", "INTEGER", 0, null, 0)])),
        ("列の並びを入れ替える", m => Swap(m, "sessions", 1, 2)),
    ];

    private static bool Replace(Dictionary<string, List<ColumnShape>> m, string table, string column,
                                Func<ColumnShape, ColumnShape> f)
    {
        var i = m[table].FindIndex(c => c.Name == column);
        if (i < 0) return false;
        var before = m[table][i];
        m[table][i] = f(before);
        return m[table][i] != before;
    }

    private static bool Swap(Dictionary<string, List<ColumnShape>> m, string table, int a, int b)
    {
        if (m[table].Count <= Math.Max(a, b)) return false;
        (m[table][a], m[table][b]) = (m[table][b], m[table][a]);
        return true;
    }


    private static void TokenTests()
    {
        Console.WriteLine("=== 値の書き方（基準側の表と同じ規則か）===");
        Chk("0.0 → f:0000000000000000", ParityValue.FloatToken(0.0) == "f:0000000000000000");
        Chk("-0.0は0.0と別（f:8000000000000000）",
            ParityValue.FloatToken(-0.0) == "f:8000000000000000");
        Chk("+∞ → f:7ff0000000000000", ParityValue.FloatToken(double.PositiveInfinity) == "f:7ff0000000000000");
        Chk("最小の非正規化数 → f:0000000000000001", ParityValue.FloatToken(double.Epsilon) == "f:0000000000000001");
        Chk("0.1+0.2は0.3と別のビット",
            ParityValue.FloatToken(0.1 + 0.2) != ParityValue.FloatToken(0.3));

        Chk(@"TABと改行と円記号だけを退避する",
            ParityValue.EscapeText("a\tb\r\nc\\d") == @"a\tb\r\nc\\d");
        Chk("退避の順（円記号を先にしないと \\tが \\\\tになる）",
            ParityValue.EscapeText("\\t") == @"\\t");
        Chk(@"パスは \ でも / でも末尾だけ",
            ParityValue.BasenameToken(@"C:\a\b.rpy") == "s:b.rpy"
            && ParityValue.BasenameToken("/x/y/b.rpy") == "s:b.rpy"
            && ParityValue.BasenameToken("b.rpy") == "s:b.rpy");
        Chk("パスがNULLなら ~", ParityValue.BasenameToken(null) == "~");
        Chk("時刻は秒までに落とす（時間帯は残す）",
            ParityValue.TruncateSecondsToken("2025-10-30T20:38:15.133879+09:00")
            == "s:2025-10-30T20:38:15+09:00");
        Chk("小数が末尾でも落とせる（時間帯なし）",
            ParityValue.TruncateSecondsToken("2025-10-30T20:38:15.5") == "s:2025-10-30T20:38:15");
        Chk("小数点が無ければそのまま",
            ParityValue.TruncateSecondsToken("2025-10-30T20:38:15+09:00") == "s:2025-10-30T20:38:15+09:00");
        Chk("BLOBは16進小文字", ParityValue.BlobToken([0x00, 0xFF, 0x10]) == "b:00ff10");

        Console.WriteLine("=== JSONの正規形（実データに無い処理フロー）===");
        Chk("素直な形（鍵はUTF-8のバイト順）",
            ParityValue.CanonJsonToken("""{"b":1,"a":2}""") == """j:{"a":2,"b":1}""");
        Chk("NaN / Infinityを読める（System.Text.Jsonは落とす）",
            ParityValue.CanonJsonToken("""{"n":NaN,"i":Infinity,"m":-Infinity}""")
            == "j:{\"i\":f:7ff0000000000000,\"m\":f:fff0000000000000,\"n\":f:7ff8000000000000}");
        Chk("64bitを超える整数をそのまま持つ",
            ParityValue.CanonJsonToken("""{"b":123456789012345678901234567890}""")
            == """j:{"b":123456789012345678901234567890}""");
        Chk("-0（整数）は0に畳む", ParityValue.CanonJsonToken("[-0]") == "j:[0]");
        Chk("-0.0（小数）はビットで残る",
            ParityValue.CanonJsonToken("[-0.0]") == "j:[f:8000000000000000]");
        Chk("1e400は +∞", ParityValue.CanonJsonToken("[1e400]") == "j:[f:7ff0000000000000]");
        Chk("鍵が重なったら後勝ち", ParityValue.CanonJsonToken("""{"a":1,"a":2}""") == """j:{"a":2}""");
        // 出力の円記号はEscapeTextでさらに二重になる
        Chk("非ASCIIは \\uXXXX（小文字）。退避でさらに二重になる",
            ParityValue.CanonJsonToken("""{"\u3042":1}""")
            == """j:{"\\u3042":1}""");
        // 入力はエスケープではなく文字そのもの
        Chk("非BMPはサロゲート2つに分けて書く",
            ParityValue.CanonJsonToken("[\"\U00020BB7\"]")
            == """j:["\\ud842\\udfb7"]""");
        Chk("壊れたJSONはj!: で生のまま（TABは退避される）",
            ParityValue.CanonJsonToken("{oops\there") == @"j!:{oops\there");
        Chk("根がオブジェクトでなくてもよい",
            ParityValue.CanonJsonToken("123") == "j:123" && ParityValue.CanonJsonToken("null") == "j:null");
        Chk("値の後ろにごみがあれば読めない扱い", ParityValue.CanonJsonToken("{} x") == @"j!:{} x");
        Chk("01は読めない（基準のNUMBER_REと同じ）", ParityValue.CanonJsonToken("[01]").StartsWith("j!:", StringComparison.Ordinal));
        Chk("+1 / .5 / 1. も読めない",
            ParityValue.CanonJsonToken("[+1]").StartsWith("j!:", StringComparison.Ordinal)
            && ParityValue.CanonJsonToken("[.5]").StartsWith("j!:", StringComparison.Ordinal)
            && ParityValue.CanonJsonToken("[1.]").StartsWith("j!:", StringComparison.Ordinal));
        Chk("文字列の中の生の制御文字は読めない（strict=True と同じ）",
            ParityValue.CanonJsonToken("[\"a\u0001b\"]").StartsWith("j!:", StringComparison.Ordinal));
        Chk("空白は4種だけ飛ばす", ParityValue.CanonJsonToken(" \t\r\n{} \n") == "j:{}");
        Chk("垂直タブは空白ではない",
            ParityValue.CanonJsonToken("\u000b{}").StartsWith("j!:", StringComparison.Ordinal));
        Chk("NULLは ~", ParityValue.CanonJsonToken(null) == "~");
    }


    private static void SyntheticDumpTests(string work)
    {
        Console.WriteLine("=== 合成DBの出力（実データに無い処理フローを通す）===");
        var dbPath = Path.Combine(work, "synthetic.sqlite3");
        var counts = Synthetic.Build(dbPath);
        Chk($"合成DBに{counts.Sum(c => c.Rows)}行入れた（{counts.Count}表）", counts.Sum(c => c.Rows) > 0);

        var text = DumpToString(dbPath, out var stats);
        var data = DataLines(text);
        Chk($"値の行が{data.Count}行出た（0なら測れていない）", data.Count > 0);
        Chk("runningのマッチを外し、ヘッダに出す",
            stats.ExcludedSessions.Count == 1 && stats.ExcludedSessions[0] == 3
            && text.Contains("# excluded-sessions 1 [3]", StringComparison.Ordinal));
        Chk("コーパス外のリプレイは出てこない",
            !text.Contains("th9_99.rpy", StringComparison.Ordinal)
            && !text.Contains("コーパス外", StringComparison.Ordinal));
        Chk("表ごと除外の3表は1行も出さない（行はあるのに）",
            !data.Any(l => l.StartsWith("deleted_sessions\t", StringComparison.Ordinal))
            && !data.Any(l => l.StartsWith("replay_scan_jobs\t", StringComparison.Ordinal))
            && !data.Any(l => l.StartsWith("replay_scan_items\t", StringComparison.Ordinal)));
        Chk("表ごと除外でも「DBには何行あるか」は出す",
            text.Contains("# table deleted_sessions rows-in-db=1 emitted=0", StringComparison.Ordinal));

        // 合成データに入れた値が出力まで届いているかを見る
        Chk("BLOBの値が出ている（実データ0件）", data.Any(l => l.Contains("\tb:", StringComparison.Ordinal)));
        Chk("壊れたJSONが出ている（実データ0件）", data.Any(l => l.Contains("\tj!:", StringComparison.Ordinal)));
        Chk("NaNが出ている（実データ0件）", text.Contains("f:7ff8000000000000", StringComparison.Ordinal));
        Chk("-0.0が出ている（実データ0件）", text.Contains("f:8000000000000000", StringComparison.Ordinal));
        Chk("64bit超の整数が出ている（実データ0件）",
            text.Contains("123456789012345678901234567890", StringComparison.Ordinal));
        Chk("round_metrics / players / player_aliases / session_net_playの行が出ている（実データのコーパスでは0行）",
            stats.RowsPerTable.Where(x => x.Table is "round_metrics" or "players"
                                                  or "player_aliases" or "session_net_play")
                 .All(x => x.Rows > 0));

        var mutated = Path.Combine(work, "synthetic_mutated.sqlite3");
        File.Copy(dbPath, mutated, overwrite: true);
        using (var w = RecordDb.OpenReadWrite(mutated))
            RecordDb.Exec(w.Connection, "UPDATE session_metadata SET field_id=99 WHERE session_id=1");
        Chk("比べる列を1つ変えたら、出力が変わる",
            DataLines(DumpToString(mutated, out _)).SequenceEqual(data) == false);

        var clock = Path.Combine(work, "synthetic_clock.sqlite3");
        File.Copy(dbPath, clock, overwrite: true);
        using (var w = RecordDb.OpenReadWrite(clock))
        {
            RecordDb.Exec(w.Connection, "UPDATE sessions SET started_at='9999-01-01T00:00:00+09:00'");
            RecordDb.Exec(w.Connection, "UPDATE sessions SET logger_version='まったく別の実装'");
            RecordDb.Exec(w.Connection, "UPDATE events SET wall_time='9999-01-01T00:00:00+09:00'");
        }
        Chk("除外した列（時刻・記録した側の素性）を変えても、出力は1行も変わらない",
            DataLines(DumpToString(clock, out _)).SequenceEqual(data));

        var renum = Path.Combine(work, "synthetic_renum.sqlite3");
        File.Copy(dbPath, renum, overwrite: true);
        using (var w = RecordDb.OpenReadWrite(renum))
        {
            RecordDb.Exec(w.Connection, "PRAGMA foreign_keys=OFF");
            RecordDb.Exec(w.Connection, "UPDATE events SET event_id=event_id+1000");
        }
        Chk("自動採番のidが全部ずれても、順位が同じなら一致する",
            DataLines(DumpToString(renum, out _)).SequenceEqual(data));

        var reorder = Path.Combine(work, "synthetic_reorder.sqlite3");
        File.Copy(dbPath, reorder, overwrite: true);
        using (var w = RecordDb.OpenReadWrite(reorder))
        {
            RecordDb.Exec(w.Connection, "PRAGMA foreign_keys=OFF");
            // いちばん小さい番号をさらに小さくしても順位は変わらないのでほかより大きくする
            RecordDb.Exec(w.Connection, "UPDATE events SET event_id=9999 WHERE event_id=40");
        }
        Chk("順位の並びが変われば差が出る（順位で見るのは『何でも一致する』ではない）",
            !DataLines(DumpToString(reorder, out _)).SequenceEqual(data));

        Chk("同じDBからは必ず同じバイト列（決定的）",
            string.Equals(DumpToString(dbPath, out _), text, StringComparison.Ordinal));

        // SQLiteはTEXTの列に入れた整数を文字列に直す。BLOBは直さない（合成データのsessions.notesがその例）
        var wrongType = Path.Combine(work, "synthetic_wrongtype.sqlite3");
        File.Copy(dbPath, wrongType, overwrite: true);
        using (var w = RecordDb.OpenReadWrite(wrongType))
        {
            RecordDb.Exec(w.Connection, "PRAGMA foreign_keys=OFF");
            RecordDb.Exec(w.Connection, "UPDATE replay_paths SET full_path=12345 WHERE replay_path_id=70");
        }
        var coerced = DumpToString(wrongType, out _);
        Chk("TEXTの列に整数を入れてもtextに直る（＝『型が違う』は起きない）",
            coerced.Contains("	s:12345", StringComparison.Ordinal));

        // 合成DBは定義から作るので分類表と過不足なく一致するはず
        using (var db = RecordDb.OpenReadOnly(dbPath)!)
        {
            var (missSpec, missDb, tables, columns) = ParityDump.CheckAgainstDb(db);
            Chk($"{tables}表{columns}列のうち、分類漏れは0件"
                + $"（漏れ{missSpec.Count}件: {string.Join(" ", missSpec)} / DBに無い列{missDb.Count}件）",
                missDb.Count == 0 && missSpec.Count == 0);
        }
    }

    private static string DumpToString(string dbPath, out ParityStats stats)
    {
        using var db = RecordDb.OpenReadOnly(dbPath)
                       ?? throw new FileNotFoundException("合成DBを開けない", dbPath);
        var body = new StringWriter { NewLine = "\n" };
        stats = ParityDump.Dump(db, body);
        return string.Join("\n", ParityDump.HeaderLines(stats, db)) + "\n" + body;
    }

    private static List<string> DataLines(string text) =>
        text.Split('\n').Where(l => !l.StartsWith('#') && l.Length > 0).ToList();



    /// <summary>tickが0件のセグメントがあっても流せることを検証する。</summary>
    /// <remarks>0件のセグメントは<c>blob</c>も0バイトで、復号すると例外になる。</remarks>
    private static void EmptySegmentTests(string work)
    {
        Console.WriteLine("=== 0tickのセグメント（流すtickが1つも無い）===");
        var l0Path = Path.Combine(work, "empty_seg_layer0.sqlite3");
        BuildLayer0WithEmptySegment(l0Path);

        using var db = ScratchRun.Create(Path.Combine(work, "empty_seg_scratch.sqlite3"), l0Path);
        using var layer0 = TickReplay.OpenLayer0(l0Path);
        List<ScratchRun.Line> lines;
        try
        {
            lines = ScratchRun.ReplayLayer0(db, layer0, [7L]);
        }
        catch (Exception ex)
        {
            Chk($"0tickのセグメントで落ちた（{ex.GetType().Name}: {ex.Message}）", false);
            return;
        }
        Chk("0tickのセグメントを含むマッチを流せる", lines.Count == 1);
        // 0件のセグメントと一緒に隣のセグメントまで飛ばしていないかを見る
        Chk($"中身のあるセグメントは読めている（読んだtick {(lines.Count == 1 ? lines[0].TotalTicks : -1)} ／ 期待4）",
            lines.Count == 1 && lines[0].TotalTicks == 4);
        Chk($"セグメントは2本とも数えている（{(lines.Count == 1 ? lines[0].Note : "")}）",
            lines.Count == 1 && lines[0].Note.Contains("seg=2", StringComparison.Ordinal));
    }

    /// <summary>tickが0件のセグメントと中身のあるセグメントを1つずつ持つLayer 0を作る。</summary>
    private static void BuildLayer0WithEmptySegment(string path)
    {
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            // ロックを待つ上限をRecordDbとそろえる
            DefaultTimeout = RecordDb.BusyTimeoutMs / 1000,
        };
        var list = new ColumnList(TickReplay.NeededWords);
        using var conn = new SqliteConnection(csb.ToString());
        conn.Open();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText =
                "CREATE TABLE column_lists (id INTEGER PRIMARY KEY, names TEXT NOT NULL);"
                + "CREATE TABLE session_ticks (session_id INTEGER NOT NULL, segment_no INTEGER NOT NULL,"
                + " record_version INTEGER NOT NULL, source_kind TEXT NOT NULL,"
                + " lost_records INTEGER NOT NULL, torn_records INTEGER NOT NULL,"
                + " tick_count INTEGER NOT NULL, columns_id INTEGER NOT NULL,"
                + " encoding TEXT NOT NULL, blob BLOB NOT NULL,"
                + " PRIMARY KEY (session_id, segment_no));"
                + "INSERT INTO column_lists(id,names) VALUES($i,$n);";
            cmd.Parameters.AddWithValue("$i", list.Id);
            cmd.Parameters.AddWithValue("$n", list.Text);
            cmd.ExecuteNonQuery();
        }

        // tickが0件のセグメント
        Insert(conn, 0, 0, list.Id, []);

        // 中身のあるセグメント。本番と同じ符号化を使う
        var columns = list.Names.Select(_ => new uint[4]).ToArray();
        Insert(conn, 1, 4, list.Id, ColumnCodec.Encode(list, columns, 4));
    }

    private static void Insert(SqliteConnection conn, long segmentNo, int tickCount, long columnsId, byte[] blob)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "INSERT INTO session_ticks(session_id,segment_no,record_version,source_kind,"
            + "lost_records,torn_records,tick_count,columns_id,encoding,blob)"
            + " VALUES(7,$g,13,'polling',0,0,$t,$i,$e,$b)";
        cmd.Parameters.AddWithValue("$g", segmentNo);
        cmd.Parameters.AddWithValue("$t", tickCount);
        cmd.Parameters.AddWithValue("$i", columnsId);
        cmd.Parameters.AddWithValue("$e", ColumnCodec.Encoding);
        cmd.Parameters.AddWithValue("$b", blob);
        cmd.ExecuteNonQuery();
    }

    /// <summary>実際の列の名前から決まる役割ごとの本数と枠の本数が変わっていないことを検証する。</summary>
    /// <remarks>
    /// 役割は名前から決まる。列の名前を変えると専用の方式が使われなくなり、例外が出ないまま記録だけが大きくなる。
    /// <c>RoleSummary</c>は<c>TH09.Layer0</c>の<c>internal</c>なのでリフレクションで読む。
    /// </remarks>
    private static void ColumnRoleTests()
    {
        Console.WriteLine("=== 列の役の本数（名前が変わると圧縮が効かなくなる）===");
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var summary = typeof(ColumnList).GetProperty("RoleSummary", hidden);
        if (summary is null)
        {
            Chk("ColumnListの役を読める（RoleSummaryの名前が変わった）", false);
            return;
        }

        void Expect(string what, ColumnList list, string expected)
        {
            var got = (string)summary.GetValue(list)!;
            Chk($"{what}（{list.Names.Count}列）: {got} ／ 期待 {expected}", got == expected);
        }

        Expect("被弾窓", CoordColumnNames.List, "Position=4964 敵=256 弾=1074 レーザー=96 Ex=256 ショット=256 危険物=256 爆風=32");
        Expect("主リング", new ColumnList(ArchiveFields.Names), "Position=36 Rng=1 Player=4 枠=なし");
    }

    private static void ArchiveFieldTests()
    {
        Console.WriteLine("=== 主リングの列の一覧（書く列と外した列）===");
        var all = TickBusLayout.RecordFields.Select(f => f.Name).ToList();
        var names = ArchiveFields.Names.ToList();
        var problems = ArchiveFieldProblems(names, ArchiveFields.Dropped, all);
        Chk($"共有メモリの{all.Count}語を書く{names.Count}列と外した{ArchiveFields.Dropped.Count}語に分けている"
            + (problems.Count == 0 ? "" : ": " + string.Join(" / ", problems)), problems.Count == 0);
        Chk($"書く列は{ArchiveFields.Count}", names.Count == ArchiveFields.Count);
        Chk($"調査用の{ResearchWords.Count}語はすべて書く列",
            ResearchWords.Names.Count == ResearchWords.Count && ResearchWords.Names.All(names.Contains));
        var offsets = TickBusLayout.RecordFields.ToDictionary(f => f.Name, f => f.Offset, StringComparer.Ordinal);
        Chk("列は名前の順に並び、位置は共有メモリの語の位置",
            ArchiveFields.Slots.Select(s => s.Name).SequenceEqual(names)
            && ArchiveFields.Slots.All(s => s.WordIndex == offsets[s.Name] >> 2));

        // 否定テスト。壊した一覧で同じ検査が問題を返すことを見る
        List<string> Broken(Action<List<string>> breakIt)
        {
            var copy = names.ToList();
            breakIt(copy);
            return ArchiveFieldProblems(copy, ArchiveFields.Dropped, all);
        }

        Chk("外した語が混ざったら落ちる", Broken(l => l.Add(ArchiveFields.Dropped.First())).Count > 0);
        Chk("語がどちらにも無かったら落ちる", Broken(l => l.Remove("rng_state")).Count > 0);
        Chk("同じ語が2回あったら落ちる", Broken(l => l.Add("rng_state")).Count > 0);
        Chk("1Pと2Pが離れたら落ちる", Broken(l =>
        {
            int at = l.IndexOf("p2_wins");
            l.RemoveAt(at);
            l.Add("p2_wins");
        }).Count > 0);
    }

    /// <summary>書く列の一覧の誤りを返す。</summary>
    private static List<string> ArchiveFieldProblems(
        IReadOnlyList<string> names, IReadOnlySet<string> dropped, IReadOnlyList<string> all)
    {
        var problems = new List<string>();
        var twice = names.GroupBy(n => n, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (twice.Count > 0) problems.Add("2回ある: " + string.Join(" ", twice));
        var both = names.Where(dropped.Contains).ToList();
        if (both.Count > 0) problems.Add("両方にある: " + string.Join(" ", both));
        var neither = all.Where(n => !names.Contains(n) && !dropped.Contains(n)).ToList();
        if (neither.Count > 0) problems.Add("どちらにもない: " + string.Join(" ", neither));
        var unknown = names.Concat(dropped).Where(n => !all.Contains(n)).ToList();
        if (unknown.Count > 0) problems.Add("共有メモリに無い: " + string.Join(" ", unknown));
        for (int i = 0; i < names.Count; i++)
        {
            if (!names[i].StartsWith("p1_", StringComparison.Ordinal)) continue;
            var other = "p2_" + names[i][3..];
            if (i + 1 >= names.Count || names[i + 1] != other) problems.Add($"{names[i]}の次が{other}でない");
        }
        return problems;
    }


    private static void LegacyTests()
    {
        Console.WriteLine("=== 以前の実装のコピーを置いて、旧なら落ちること（否定テスト）===");

        // 小数を10進の文字列で書くとNaNのビットの違いが消える。C#のdouble.NaN（0xfff8…）もPythonのfloat('nan')（0x7ff8…）も"NaN"になる。-0.0は10進でも符号が残るのでこの検査には使えない
        static string LegacyFloat(double v) => "f:" + v.ToString("R", CultureInfo.InvariantCulture);
        var pyNaN = BitConverter.Int64BitsToDouble(0x7FF8000000000000L);
        var netNaN = double.NaN;
        Chk("旧: 10進で書くと2つのNaNが同じ文字列に潰れる",
            LegacyFloat(pyNaN) == LegacyFloat(netNaN));
        Chk("新: ビットで書けば潰れない（どちらのNaNかが見える）",
            ParityValue.FloatToken(pyNaN) != ParityValue.FloatToken(netNaN));

        // 鍵をUTF-16の順で並べるとBMPの外の文字があるときにUTF-8の順と違ってしまう
        var keys = new List<string> { "\ue000", "\U00020BB7" };
        var utf16 = new List<string>(keys);
        utf16.Sort(StringComparer.Ordinal);
        var utf8 = new List<string>(keys);
        utf8.Sort(CanonJson.CompareByUtf8Bytes);
        Chk("旧: UTF-16の順（.NETの既定）はUTF-8の順と違う", !utf16.SequenceEqual(utf8));
        Chk("新: UTF-8のバイト順で並ぶ（基準と同じ）",
            utf8[0] == "\ue000" && utf8[1] == "\U00020BB7");

        // System.Text.JsonはNaNを読めず壊れたJSONとして扱う
        var legacyBroke = false;
        try { using var _ = System.Text.Json.JsonDocument.Parse("""{"n":NaN}"""); }
        catch (System.Text.Json.JsonException) { legacyBroke = true; }
        Chk("旧: System.Text.JsonはNaNを落とす（j!: に化ける）", legacyBroke);
        Chk("新: 読めてj: になる",
            ParityValue.CanonJsonToken("""{"n":NaN}""").StartsWith("j:", StringComparison.Ordinal));
    }
}
