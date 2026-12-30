using System.Runtime.Versioning;
using Microsoft.Data.Sqlite;
using TH09.Record;
using TH09.Replay;

namespace TH09.Drive;

/// <summary>監視の1周期で数えた件数。</summary>
/// <param name="Scanning">走査中だったか。</param>
/// <param name="Seen">監視先にあったリプレイ。変わっていないものも含む。</param>
/// <param name="Registered">登録したもの。</param>
/// <param name="Held">登録に失敗したもの。</param>
/// <param name="SkippedSlots">走査中なので登録しなかったスロットのファイル。</param>
/// <param name="Missing">前の周期にはあったが、なくなったもの。</param>
/// <param name="Swept"><paramref name="Missing"/>のうち、本体DBで<c>is_current</c>を0にした行。</param>
/// <param name="Deferred">書き込み中などの理由で登録を見送り、次の周期でまた調べるもの。</param>
public sealed record ReplayWatchCycle(bool Scanning, int Seen, int Registered, int Held,
                                      int SkippedSlots, int Missing, int Swept, int Deferred = 0);

/// <summary>リプレイのファイルを登録してよいか決める規則。書き込みの途中のファイルと空のファイルを登録しないために使う。</summary>
/// <remarks>HiganRToolは保存したファイルを開き直して末尾に印を書き足す。試合の前には0バイトのファイルも置く。</remarks>
/// <param name="MinSize">これより小さいファイルは登録しない（バイト）。</param>
/// <param name="Settle">最後に書かれてからこの時間がたつまで登録しない。</param>
/// <param name="UtcNow">いまの時刻（UTC）を返す関数。<c>null</c>なら実際の時刻。</param>
public sealed record ReplayReadiness(long MinSize, TimeSpan Settle, Func<DateTime>? UtcNow = null)
{
    /// <summary>本番の規則。大きさが0xC0バイト（見出しの24バイト + 復号した先頭の168バイト）以上で、最後に書かれてから3秒たったファイルを登録する。</summary>
    /// <remarks>0xC0バイトより小さいと復号もHiganRToolの印の読み取りもできない。</remarks>
    public static readonly ReplayReadiness Default =
        new(TH09.Replay.ReplayDecode.HeaderOff, TimeSpan.FromSeconds(3));

    /// <summary>どのファイルもすぐに登録する規則。検査だけが使う。</summary>
    public static readonly ReplayReadiness None = new(0, TimeSpan.Zero);

    /// <summary>登録してよいか。</summary>
    /// <remarks>更新時刻が未来なら時計がずれているとみなし、待たない。書き込み中だったとしても登録の直前に大きさと更新時刻をもう一度比べるので登録されない。</remarks>
    public bool IsReady(long size, long stampUtcTicks)
    {
        if (size < MinSize) return false;
        var now = (UtcNow ?? (() => DateTime.UtcNow))();
        var age = now - new DateTime(stampUtcTicks, DateTimeKind.Utc);
        return age < TimeSpan.Zero || age >= Settle;
    }
}

/// <summary>リプレイのフォルダを監視し、新しく保存されたリプレイを本体DBに登録する（Replay保存監視）。</summary>
/// <remarks>
/// 監視を始める前に<see cref="Baseline"/>を呼ぶ。そのときにあったファイルは登録しない。既にあるファイルを登録するのは<see cref="ImportExisting"/>。
/// 1周期（<see cref="RunCycle"/>）ごとに監視先を全部調べ、大きさか更新時刻が前の周期から変わったファイルを登録する。
/// 走査中はスロット（th9_NN.rpy）を登録しない。走査が何百回も書き換えるので登録すると<c>replay_paths</c>に余計な行が残るため。
/// 登録に失敗したファイルは次に変わるまで試さない。時間がたてば直る失敗（DBのロック待ちなど）と、まだ登録してよい状態でないファイル（<see cref="ReplayReadiness"/>）は次の周期でまた試す。
/// なくなったファイルは<c>is_current</c>を0にする。行は消さない。
/// 復号は<see cref="ReplayDecode"/>、所有者と保存元の判定は<see cref="ReplayOwner"/>、本体DBへの書き込みは<see cref="ReplayRegistrar"/>が行う。
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class ReplayWatchLoop
{
    /// <summary>登録したときに出す行の先頭。アプリ本体もこの行を読む。</summary>
    public const string RegisteredPrefix = WatchLines.RegisteredPrefix;

    /// <summary>登録に失敗したときに出す行の先頭。後ろにパスと例外の内容が続く。</summary>
    public const string HeldPrefix = "保留: ";

    /// <summary>リプレイの拡張子。大文字と小文字は区別しない。</summary>
    public const string ReplaySuffix = ".rpy";

    /// <summary>監視先を調べる間隔。</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(2);

    private readonly ReplayRegistrar _registrar;
    private readonly IReadOnlyList<string> _roots;
    private readonly IReadOnlyList<string> _ownNames;
    private readonly bool _ignoreCase;
    private readonly bool _partial;
    private readonly Func<bool> _scanIsActive;
    private readonly Action<string> _log;
    // アプリ自身のデータのフォルダ（Paths.AppDataRoot）。中を探さず、登録済みのパスがあれば外す
    private readonly string? _excludedDir;
    private readonly ReplayReadiness _readiness;
    private readonly Action<string>? _afterRead;

    // 前の周期までに見たファイル。大きさと更新時刻が同じなら登録しない
    private Dictionary<string, FileSig> _known = new(StringComparer.Ordinal);

    /// <param name="roots">監視先のフォルダ（<c>Paths.ReplayWatchDirs</c>）。まだないフォルダが入っていてもよい。VirtualStoreのフォルダのように後からできるものもあるため毎周期調べる。</param>
    /// <param name="ownNames">自分の名前（<see cref="ReplayOwner.OwnNames"/>の結果）。</param>
    /// <param name="scanIsActive">走査中かを返す関数。<c>null</c>なら<see cref="ScanLedger.ScanIsActive"/>。検査では差し替える。検査が本物の合図を立てると動いているReplay保存監視と一括登録がスロットを登録しなくなるため。</param>
    /// <param name="log">1本ごとの行の出力先。<c>null</c>なら標準出力。</param>
    /// <param name="excludedDir">中を探さないフォルダ（<c>Paths.AppDataRoot</c>）。<c>null</c>なら全部を探す。本番では必ず渡す。</param>
    /// <param name="readiness">登録してよい状態の規則。<c>null</c>なら<see cref="ReplayReadiness.Default"/>。</param>
    /// <param name="afterRead">ファイルを読んでから登録するまでの間に呼ぶ。検査が、読んでいる間の変化を作るために使う。</param>
    public ReplayWatchLoop(ReplayRegistrar registrar, IReadOnlyList<string> roots,
                           IReadOnlyList<string>? ownNames, bool ignoreCase, bool partial,
                           Func<bool>? scanIsActive = null, Action<string>? log = null,
                           string? excludedDir = null, ReplayReadiness? readiness = null,
                           Action<string>? afterRead = null)
    {
        ArgumentNullException.ThrowIfNull(registrar);
        ArgumentNullException.ThrowIfNull(roots);
        _registrar = registrar;
        _roots = roots;
        _ownNames = ownNames ?? [];
        _ignoreCase = ignoreCase;
        _partial = partial;
        _scanIsActive = scanIsActive ?? ScanLedger.ScanIsActive;
        _log = log ?? (line => Console.WriteLine(line));
        _excludedDir = excludedDir;
        _readiness = readiness ?? ReplayReadiness.Default;
        _afterRead = afterRead;
    }

    /// <summary>アプリ自身のデータのフォルダか、その中か。</summary>
    /// <remarks>アプリをゲームのフォルダの中に置くと<c>data\backup</c>なども監視先に入る。除かないとバックアップの中のリプレイまで登録してしまう。</remarks>
    private bool IsExcluded(string path) => IsExcludedUnder(path, _excludedDir);

    private static bool IsExcludedUnder(string path, string? excludedDir)
    {
        if (excludedDir is null) return false;
        if (string.Equals(path, excludedDir, StringComparison.OrdinalIgnoreCase)) return true;
        var prefix = excludedDir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>一括登録をすると新しく登録されるリプレイのパスを返す。登録はしない。</summary>
    /// <remarks>
    /// 探し方と登録する条件は<see cref="ImportExisting"/>とそろえる。
    /// 違うのは先頭が「T9RP」でないファイルだけ。一括登録は復号の失敗として登録するが、走査できないのでここでは数えない。
    /// 本体DBがなくても使えるように、登録済みのパスは引数で受け取る。
    /// </remarks>
    /// <param name="roots">監視先のフォルダ。</param>
    /// <param name="scopedDirs">探すフォルダ（<c>--dir</c>）。<c>null</c>か空なら<paramref name="roots"/>の全部。</param>
    /// <param name="recurse"><paramref name="scopedDirs"/>のサブフォルダも探すか。<paramref name="roots"/>を探すときはこの値に関係なくサブフォルダも探す。</param>
    /// <param name="registered">登録済みで<c>is_current</c>が1の絶対パス。大文字と小文字を区別しない集合を渡す。</param>
    /// <param name="scanning">走査中か。走査中はスロットのファイルを数えない。</param>
    /// <param name="excludedShas">「登録しない」に指定されたリプレイのsha256を返す関数。<c>null</c>なら指定なし。</param>
    public static IReadOnlyList<string> FindUnregistered(
        IReadOnlyList<string> roots, IReadOnlyList<string>? scopedDirs, bool recurse, string? excludedDir,
        IReadOnlySet<string> registered, bool scanning, ReplayReadiness readiness,
        Func<IReadOnlySet<string>>? excludedShas)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(registered);
        ArgumentNullException.ThrowIfNull(readiness);
        var found = new List<string>();
        var scoped = scopedDirs is { Count: > 0 };
        foreach (var root in scoped ? scopedDirs! : roots)
        {
            if (!DirectoryExists(root) || IsExcludedUnder(root, excludedDir)) continue;
            var walkRecurse = !scoped || recurse;
            foreach (var path in walkRecurse ? RglobUnder(root, excludedDir) : MatchesIn(root))
            {
                if (scanning && ReplaySlots.IsSlotFile(path, roots)) continue;
                if (FullPathOrNull(path) is { } here && registered.Contains(here)) continue;
                var sig = Signature(path);
                if (sig is not { } now) continue;
                if (!readiness.IsReady(now.Size, now.Stamp)) continue;
                if (!File.Exists(path) || !HasReplayMagic(path)) continue;
                if (excludedShas?.Invoke() is { Count: > 0 } shas
                    && shas.Contains(ReplayKey.Sha256HexOfFile(path))) continue;
                found.Add(path);
            }
        }
        return found;
    }

    private static bool HasReplayMagic(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Span<byte> head = stackalloc byte[4];
            return stream.Read(head) == 4 && head.SequenceEqual("T9RP"u8);
        }
        catch (Exception)   // 読めないファイルは登録も走査もできない
        {
            return false;
        }
    }

    /// <summary>前の周期までに見たファイルの数。</summary>
    public int KnownCount => _known.Count;

    // 起動時

    /// <summary>いまあるリプレイを「見たもの」として覚える。覚えたファイルは変わるまで登録しない。</summary>
    /// <returns>覚えた数。</returns>
    /// <remarks>まだ登録してよい状態でないファイルは覚えない。覚えると書き終わった後も次に変わるまで登録されないため。</remarks>
    public int Baseline()
    {
        var state = new Dictionary<string, FileSig>(StringComparer.Ordinal);
        var count = 0;
        foreach (var root in _roots)
        {
            if (!DirectoryExists(root)) continue;
            foreach (var path in Rglob(root))
            {
                var sig = Signature(path);
                if (sig is null) continue;     // 読めないファイル
                if (!_readiness.IsReady(sig.Value.Size, sig.Value.Stamp)) continue;
                // 時間がたてば直る失敗でまだ登録できていないファイル
                if (_retry.Contains(path)) continue;
                state[path] = sig.Value;
                count++;
            }
        }
        _known = state;
        return count;
    }

    /// <summary>既にあるリプレイを登録する（一括登録）。</summary>
    /// <param name="roots">探すフォルダ（<c>--dir</c>）。<c>null</c>か空なら監視先の全部。監視先の外でもよい。</param>
    /// <param name="recurse"><paramref name="roots"/>のサブフォルダも探すか。監視先の全部を探すときはこの値に関係なくサブフォルダも探す。</param>
    /// <param name="skipUnchanged">
    /// 登録済みで変わっていないファイルを読まずに飛ばすか。飛ばすのは次の3つがそろったときだけ。
    /// 1. 登録済みで<c>is_current</c>が1
    /// 2. 大きさと更新時刻が登録したときと同じ
    /// 3. 前回、同じフォルダを同じ規則（<see cref="RulesStamp"/>）で最後まで調べ終えている
    /// 規則が変わると登録済みの所有者などの判定が古くなるので全部を読み直す。
    /// 飛ばしたリプレイがどのマッチにも紐付いていなければ更新時刻による紐付けだけをやり直す（<see cref="ReplayRegistrar.RelinkUnlinked"/>）。
    /// </param>
    /// <param name="progress">1本ごとに（何本目か, 全部で何本か）を受け取る。全部の数は始めに数えるので途中でファイルが増減するとずれる。<c>null</c>なら数えない。</param>
    /// <returns>登録した数。失敗したもの・見送ったもの・飛ばしたものは入らない。</returns>
    /// <remarks>
    /// 走査中はスロットを登録しない。
    /// まだ登録してよい状態でないファイル（<see cref="ReplayReadiness"/>）は見送る。見送ったファイルは<see cref="Baseline"/>も覚えないので後の周期が登録する。
    /// </remarks>
    public int ImportExisting(IReadOnlyList<string>? roots = null, bool recurse = true,
                              bool skipUnchanged = false, Action<int, int>? progress = null)
    {
        var scanning = _scanIsActive();
        var n = 0;
        var scoped = roots is { Count: > 0 };
        var stamps = skipUnchanged ? _registrar.CurrentStamps() : null;
        var rules = skipUnchanged ? RulesStamp() : "";
        var relink = new List<(long ReplayId, long MtimeUtcTicks)>();
        var walkRoots = scoped ? roots! : _roots;
        var seen = 0;
        var walkTotal = 0;
        if (progress is not null)
        {
            foreach (var root in walkRoots)
            {
                if (!DirectoryExists(root) || IsExcluded(root)) continue;
                walkTotal += (!scoped || recurse ? Rglob(root) : MatchesIn(root)).Count();
            }
        }
        foreach (var root in walkRoots)
        {
            if (!DirectoryExists(root) || IsExcluded(root)) continue;
            var walkRecurse = !scoped || recurse;
            var stampKey = skipUnchanged ? StampKey(root, walkRecurse) : null;
            var mayskip = stampKey is not null && _registrar.MetaGet(stampKey) == rules;
            // 登録済みのファイルを1本でも読み直せなければ調べ終えた印を付けない。古い規則の判定が残っているため。
            // 未登録のファイルは数えない。HiganRToolの0バイトのファイルが残っているだけで毎回全部を読み直すことになるため
            var clean = true;
            foreach (var path in walkRecurse ? Rglob(root) : MatchesIn(root))
            {
                // 数えた後にファイルが増えても全部の数を超えないようにする
                if (progress is not null && seen < walkTotal) progress(++seen, walkTotal);
                // 走査中のスロットはすぐに上書きされるので登録しない
                if (scanning && ReplaySlots.IsSlotFile(path, _roots))
                {
                    if (IsRegistered(stamps, path)) clean = false;
                    continue;
                }
                var sig = Signature(path);
                if (mayskip && sig is { } now && FullPathOrNull(path) is { } there
                    && stamps!.TryGetValue(there, out var known)
                    && known.Size == now.Size
                    && Math.Abs(known.MtimeUtcTicks - now.Stamp) <= ReplayRegistrar.StampToleranceTicks)
                {
                    UnchangedCount++;
                    if (known.Unlinked) relink.Add((known.ReplayId, now.Stamp));
                    continue;
                }
                // 読めないファイルは大きさ0・時刻0で渡す。本番の規則では見送りになり、待たない規則では登録に失敗する
                var outcome = TryRegister(path, sig ?? new FileSig(0, 0));
                if (outcome == Outcome.Registered) n++;
                else if (outcome is Outcome.Held or Outcome.Deferred && IsRegistered(stamps, path)) clean = false;
            }
            // 途中で例外が出ると印は付かず、次回は全部を読み直す
            if (stampKey is not null && clean) _registrar.MetaSet(stampKey, rules);
        }
        if (relink.Count > 0) _registrar.RelinkUnlinked(relink);
        return n;
    }

    /// <summary>初めて見る中身のリプレイを登録した数。この型を作ってからの合計。</summary>
    public int AddedCount { get; private set; }

    /// <summary>変わっていないので読まずに飛ばした数。この型を作ってからの合計。</summary>
    public int UnchangedCount { get; private set; }

    private static bool IsRegistered(Dictionary<string, ReplayRegistrar.RegisteredStamp>? stamps, string path)
        => stamps is not null && FullPathOrNull(path) is { } full && stamps.ContainsKey(full);

    /// <summary>フォルダを調べ終えた印に使う<c>db_meta</c>の鍵。</summary>
    /// <remarks>フォルダごとに分け、サブフォルダを含めたかでも分ける。一部だけを調べた回に、残りも調べ終えたことにしないため。</remarks>
    private static string StampKey(string root, bool recurse)
    {
        var full = FullPathOrNull(root) ?? root;
        return "replay_import_walked|" + full.ToLowerInvariant() + (recurse ? "|tree" : "|top");
    }

    /// <summary>登録するときの規則を表すハッシュ。前回と違えば登録済みのファイルも全部を読み直す。</summary>
    /// <remarks>
    /// アプリのバージョンと、所有者の判定に使う設定（自分の名前・比べ方・自分のフォルダ）から作る。
    /// 開発中はビルドし直してもバージョンが変わらない。復号や判定の規則を直したら"rules2"の数字を進める。
    /// </remarks>
    private string RulesStamp()
    {
        var version = typeof(ReplayWatchLoop).Assembly.GetName().Version?.ToString() ?? "";
        var text = string.Join("\n", "rules2", version, string.Join("\u0001", _ownNames),
                               _ignoreCase ? "i1" : "i0", _partial ? "p1" : "p0",
                               string.Join("\u0001", _registrar.OwnDirs));
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>登録を見送った数。この型を作ってからの合計。</summary>
    public int DeferredCount { get; private set; }

    /// <summary>絶対パスにする。長すぎるなど、直せないパスは<c>null</c>。</summary>
    private static string? FullPathOrNull(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception) { return null; }
    }

    /// <summary>移動や削除でなくなったリプレイのパスを<c>is_current</c> = 0にする。</summary>
    /// <remarks>
    /// リプレイを別の場所へ移すと新しいパスが足されるだけで、元のパスも<c>is_current</c> = 1のまま残る。元のパスを外すために一括登録の後に呼ぶ。
    /// いまある監視先の中のパスだけを調べる。監視先のフォルダごとないときは外さない。外付けドライブを抜いただけで全部を外さないため。
    /// 走査中はスロットも外さない。走査が書き換える間、一時的にないように見えるため。
    /// アプリ自身のデータのフォルダの中を指すパスはファイルがあっても外す。
    /// </remarks>
    /// <returns><c>is_current</c>を0にした行の数。</returns>
    public int SweepMoved()
    {
        var existingRoots = _roots.Where(DirectoryExists).ToList();
        if (existingRoots.Count == 0) return 0;
        var scanning = _scanIsActive();
        var stale = new List<string>();
        foreach (var path in _registrar.CurrentPaths())
        {
            if (!UnderAny(path, existingRoots)) continue;
            if (scanning && ReplaySlots.IsSlotFile(path, _roots)) continue;
            if (IsExcluded(path)) { stale.Add(path); continue; }
            // Signatureはパスが実在しなくてもnullにならないことがあるので、ファイルの有無を調べるのには使わない
            if (StillExists(path)) continue;
            stale.Add(path);
        }
        return stale.Count > 0 ? _registrar.SweepMissing(stale) : 0;
    }

    /// <summary>ファイルかフォルダがあるか。</summary>
    private static bool StillExists(string path)
    {
        try { return File.Exists(path) || Directory.Exists(path); }
        catch (Exception) { return false; }    // 文字列が長すぎる・権限。実在しない扱いにする
    }

    /// <summary><paramref name="path"/>が<paramref name="dirs"/>のどれかの中にあるか。大文字と小文字は区別しない。</summary>
    private static bool UnderAny(string path, IReadOnlyList<string> dirs)
    {
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception) { return false; }    // 文字列が長すぎる・不正。配下ではない扱いにする
        foreach (var dir in dirs)
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
            if (full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // ループ

    /// <summary>監視先を1回調べ、変わったファイルを登録する。</summary>
    public ReplayWatchCycle RunCycle()
    {
        var current = new Dictionary<string, FileSig>(StringComparer.Ordinal);
        // 途中で始まった走査にも対応できるように毎周期調べる
        var scanning = _scanIsActive();
        int seen = 0, registered = 0, held = 0, skipped = 0, deferred = 0;
        foreach (var root in _roots)
        {
            if (!DirectoryExists(root))
            {
                // 外付けドライブを抜いたときなど。前に見たファイルを「なくなった」と扱わない
                foreach (var (path, before) in _known)
                {
                    if (UnderAny(path, [root])) current.TryAdd(path, before);
                }
                continue;
            }
            foreach (var path in Rglob(root))
            {
                var sig = Signature(path);
                if (sig is null) continue;          // 読めないファイル
                // 登録を見送るスロットもここで入れる。入れないと「なくなった」と扱われ、is_currentが0になる
                current[path] = sig.Value;
                seen++;
                if (scanning && ReplaySlots.IsSlotFile(path, _roots))
                {
                    skipped++;
                    continue;
                }
                // 変わったかは中身ではなく大きさと更新時刻で見る
                if (_known.TryGetValue(path, out var old) && old == sig.Value) continue;
                // 「登録しない」に指定されたもの（Excluded）は周期の件数に入れずExcludedCountで数える
                switch (TryRegister(path, sig.Value))
                {
                    case Outcome.Registered: registered++; break;
                    case Outcome.Held: held++; break;
                    case Outcome.Deferred:
                        // 前の周期の値に戻し、次の周期でも「変わった」と判定されるようにする。
                        // 前の値を戻さずに消すと登録済みのファイルが「なくなった」と扱われ、is_currentが0になる
                        deferred++;
                        if (_known.TryGetValue(path, out var before)) current[path] = before;
                        else current.Remove(path);
                        break;
                }
            }
        }
        var missing = new List<string>();
        foreach (var path in _known.Keys)
        {
            if (!current.ContainsKey(path)) missing.Add(path);
        }
        var swept = missing.Count > 0 ? _registrar.SweepMissing(missing) : 0;
        _known = current;
        return new ReplayWatchCycle(scanning, seen, registered, held, skipped,
                                    missing.Count, swept, deferred);
    }

    /// <summary>止められるまで周期をくり返す。先に<see cref="Baseline"/>を呼んでおく。</summary>
    /// <param name="waitForNext">次の周期まで待つ関数。<c>false</c>を返すと終わる。</param>
    /// <param name="afterCycle">1周期ごとの結果を受け取る関数。本番では使わない。</param>
    /// <returns>くり返した回数。</returns>
    public int Run(Func<bool> waitForNext, Action<ReplayWatchCycle>? afterCycle = null)
    {
        ArgumentNullException.ThrowIfNull(waitForNext);
        var cycles = 0;
        while (true)
        {
            var done = RunCycle();
            cycles++;
            afterCycle?.Invoke(done);
            if (!waitForNext()) break;
        }
        return cycles;
    }

    /// <summary><paramref name="interval"/>ごとに周期をくり返す。待っている間でも<paramref name="token"/>が取り消されればすぐに終わる。</summary>
    public int Run(TimeSpan interval, CancellationToken token) =>
        Run(() => !token.WaitHandle.WaitOne(interval));

    // 1本の登録

    /// <summary>「登録しない」に指定されていて飛ばした数。この型を作ってからの合計。</summary>
    public int ExcludedCount { get; private set; }

    /// <summary>1本を登録した結果。</summary>
    /// <remarks>
    /// Registered = 登録した
    /// Held = 失敗した。次に変わるまで試さない
    /// Excluded = 「登録しない」に指定されている
    /// Deferred = 見送った。次の周期でまた試す
    /// </remarks>
    private enum Outcome { Registered, Held, Excluded, Deferred }

    /// <summary>時間がたてば直る失敗でまだ登録できていないパス。</summary>
    /// <remarks><see cref="Baseline"/>が覚えないようにするためと、同じ失敗の行を周期ごとに出さないために使う。</remarks>
    private readonly HashSet<string> _retry = new(StringComparer.Ordinal);

    /// <summary>時間がたてば直る失敗か（DBのロック待ちの時間切れと、ほかのプロセスが開いているファイル）。</summary>
    private static bool IsTemporary(Exception exc) => exc switch
    {
        // SQLITE_BUSY(5) / SQLITE_LOCKED(6)
        SqliteException sql => sql.SqliteErrorCode is 5 or 6,
        // ERROR_SHARING_VIOLATION(32) / ERROR_LOCK_VIOLATION(33)
        IOException io => (io.HResult & 0xFFFF) is 32 or 33,
        _ => false,
    };

    /// <summary>1本を登録する。失敗しても例外にせず、<see cref="HeldPrefix"/>の行を出す。</summary>
    /// <param name="sig">ファイルを読む前に取った大きさと更新時刻。</param>
    private Outcome TryRegister(string path, FileSig sig)
    {
        try
        {
            var outcome = Register(path, sig, out var status);
            if (outcome == Outcome.Deferred)
            {
                // 行は出さない。0バイトのファイルは何日も残ることがあり、周期ごとに出すとログが埋まる
                DeferredCount++;
                return Outcome.Deferred;
            }
            _retry.Remove(path);
            if (outcome == Outcome.Excluded)
            {
                ExcludedCount++;
                _log(ExcludedPrefix + path);
                return Outcome.Excluded;
            }
            _log(RegisteredPrefix + path + " [" + status + "]");
            return Outcome.Registered;
        }
        catch (Exception exc)
        {
            // 例外の種類では分けない。1本の失敗で監視全体を止めないため
            var line = HeldPrefix + path + " " + exc.GetType().Name + ": " + exc.Message;
            if (IsTemporary(exc))
            {
                if (_retry.Add(path)) _log(line);
                DeferredCount++;
                return Outcome.Deferred;
            }
            _retry.Remove(path);
            _log(line);
            return Outcome.Held;
        }
    }

    /// <summary>「登録しない」に指定されたリプレイを飛ばしたときに出す行の先頭。</summary>
    public const string ExcludedPrefix = "除外: ";

    /// <summary>リプレイを復号し、所有者と保存元を判定して登録する。</summary>
    /// <remarks>復号・HiganRToolの印・sha256で同じファイルを3回読む。その間に大きさか更新時刻が<paramref name="sig"/>から変わったら何も書かずに<c>Deferred</c>を返す。</remarks>
    private Outcome Register(string path, FileSig sig, out string status)
    {
        status = "";
        if (!_readiness.IsReady(sig.Size, sig.Stamp)) return Outcome.Deferred;
        var decoded = ReplayDecode.DecodeReplay(path);
        // Adonisが保存したかは名前の欄（保存時刻が入る）でも見分けるので復号の後に判定する
        var source = ReplayOwner.ReplaySource(path, decoded);
        // HiganRToolの印は暗号化されていない末尾にあるので復号に失敗しても読める。読めないか、印がなければnull
        var mark = HiganMarkFacts.Read(path);
        // 利用者が手で直した所有者（own_override）はここでは見ない。登録処理が扱う
        var side = decoded.Decoded
            ? ReplayOwner.OwnerSide(decoded, path, _ownNames, _ignoreCase, _partial)
            : null;
        // HiganRToolの印に自分の名前があれば印の側を優先する
        if (decoded.Decoded)
            side = ReplayOwner.SideByMark(mark?.SelfName, mark?.Peer, mark?.PlaySide, _ownNames, _ignoreCase, _partial)
                   ?? side;
        var facts = new ReplayFacts(
            Status: decoded.Status,
            Decoded: decoded.Decoded,
            Source: source,
            OwnerSideAuto: side,
            Mode: decoded.Mode,
            Difficulty: decoded.Difficulty,
            PlayerName: decoded.Name,
            ReplayDate: decoded.Date,
            P1Char: decoded.P1Char,
            P2Char: decoded.P2Char,
            P1Name: decoded.P1Name,
            P2Name: decoded.P2Name,
            DecodedJson: ReplayFactsJson.DecodedJson(decoded),
            Sha256: ReplayKey.Sha256HexOfFile(path),
            Mark: mark);
        _afterRead?.Invoke(path);
        var registration = _registrar.Register(path, facts, unchanged: () => Signature(path) == sig);
        status = decoded.Status;
        if (registration.ReplayInserted) AddedCount++;
        return registration.Deferred ? Outcome.Deferred
             : registration.Excluded ? Outcome.Excluded
             : Outcome.Registered;
    }

    // ファイルの列挙

    /// <summary>ファイルが変わったかを調べるための大きさと更新時刻（100ナノ秒単位）。</summary>
    private readonly record struct FileSig(long Size, long Stamp);

    /// <summary>大きさと更新時刻を取る。読めなければ<c>null</c>。</summary>
    /// <remarks>
    /// <c>.rpy</c>で終わる名前のフォルダは大きさ0として返す。本番の規則では登録されない。
    /// ないパスでも<c>null</c>にならないことがある。<c>FileInfo.Attributes</c>が-1（全部のビットが1）になり、フォルダと判定されるため。あるかどうかを調べるのには使えない。
    /// </remarks>
    private static FileSig? Signature(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if ((info.Attributes & FileAttributes.Directory) != 0)
            {
                return new FileSig(0, new DirectoryInfo(path).LastWriteTimeUtc.Ticks);
            }
            return new FileSig(info.Length, info.LastWriteTimeUtc.Ticks);
        }
        catch (IOException)                 // 使用中、パスが長すぎるなど
        {
            return null;
        }
        catch (UnauthorizedAccessException) // 権限がない
        {
            return null;
        }
    }

    private static bool DirectoryExists(string path)
    {
        try
        {
            return Directory.Exists(path);
        }
        catch (Exception)   // 文字列が長すぎる・権限。実在しない扱いにする
        {
            return false;
        }
    }

    /// <summary>フォルダとサブフォルダのリプレイを、Pythonの<c>Path.rglob("*.rpy")</c>と同じ順番で返す。</summary>
    /// <remarks>
    /// 登録はこの順番で行うので変えると<c>replay_id</c>の付き方が変わる。検査もこの順番を期待値と比べている。
    /// 1. <paramref name="root"/>の直下のリプレイを返し、<paramref name="root"/>をスタックに積む
    /// 2. スタックの最後に積んだフォルダを取り出す
    /// 3. そのサブフォルダごとに、直下のリプレイを返してからスタックに積む
    /// 4. スタックが空になるまで2と3をくり返す
    /// 深さ優先とも幅優先とも違う順番になる。例: r1 r2 a/a1 b/b1 b/x/x1 a/y/y1
    /// <c>.rpy</c>で終わる名前のフォルダと、「.」で始まる名前のファイルも返す。ジャンクション、シンボリックリンク、アプリ自身のデータのフォルダの中は探さない。
    /// </remarks>
    private IEnumerable<string> Rglob(string root) => RglobUnder(root, _excludedDir);

    private static IEnumerable<string> RglobUnder(string root, string? excludedDir)
    {
        if (IsExcludedUnder(root, excludedDir)) yield break;
        foreach (var path in MatchesIn(root)) yield return path;
        var stack = new List<string> { root };
        while (stack.Count > 0)
        {
            var dir = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            foreach (var child in ChildDirectories(dir))
            {
                if (IsExcludedUnder(child, excludedDir)) continue;
                foreach (var path in MatchesIn(child)) yield return path;
                stack.Add(child);
            }
        }
    }

    /// <summary>直下のリプレイ。名前だけで選ぶのでフォルダも入る。</summary>
    private static IReadOnlyList<string> MatchesIn(string dir)
    {
        var hits = new List<string>();
        foreach (var entry in Entries(dir))
        {
            if (entry.Name.EndsWith(ReplaySuffix, StringComparison.OrdinalIgnoreCase))
            {
                hits.Add(entry.FullName);
            }
        }
        return hits;
    }

    /// <summary>直下のサブフォルダ。ジャンクションとシンボリックリンク（再解析ポイント）は除く。</summary>
    private static IReadOnlyList<string> ChildDirectories(string dir)
    {
        var hits = new List<string>();
        foreach (var entry in Entries(dir))
        {
            var attrs = entry.Attributes;
            if ((attrs & FileAttributes.Directory) != 0 && (attrs & FileAttributes.ReparsePoint) == 0)
            {
                hits.Add(entry.FullName);
            }
        }
        return hits;
    }

    /// <summary>直下のファイルとフォルダを、並べ替えずにOSが返した順番で返す。読めなければ空。</summary>
    private static IReadOnlyList<FileSystemInfo> Entries(string dir)
    {
        try
        {
            return [.. new DirectoryInfo(dir).EnumerateFileSystemInfos()];
        }
        catch (Exception)   // ない、権限がない、パスが長すぎるなど
        {
            return [];
        }
    }
}
