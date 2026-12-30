namespace TH09.Settings;

/// <summary>「登録しないリプレイ」1件。<c>EnmaCho.ini</c>の<c>[excluded_replays]</c>の1行。</summary>
/// <param name="Sha256">リプレイの中身のSHA-256（小文字の16進）。照合にはこれだけを使うのでファイルを移動しても除外されたままになる。</param>
/// <param name="Path">除外したときの置き場所。画面に出すためのもの。</param>
/// <param name="ExcludedAt">除外した日時（ISO 8601）。</param>
public sealed record ExcludedReplayEntry(string Sha256, string Path, string ExcludedAt)
{
    public string FileName
    {
        get
        {
            var trimmed = Path.TrimEnd('\\', '/');
            var i = trimmed.LastIndexOfAny(['\\', '/']);
            return i >= 0 ? trimmed[(i + 1)..] : trimmed;
        }
    }

    public string ExcludedDay => ExcludedAt.Length >= 10 ? ExcludedAt[..10] : ExcludedAt;
}

/// <summary>「登録しないリプレイ」の表（<c>EnmaCho.ini</c>の<c>[excluded_replays]</c>）を読む。書き込みは<see cref="SettingsCodec"/>にある。</summary>
/// <remarks>除外の記録はDBにはない。設定ファイルを消すかDBだけを別のPCへ移すと、除外したリプレイも次の一括登録で登録される。</remarks>
public static class ExcludedReplays
{
    public const string Key = "excluded_replays";

    /// <summary>表を読む。例外は出さない。</summary>
    /// <returns><c>Notes</c>はこの表で読めなかった行の記録。</returns>
    public static (IReadOnlyList<ExcludedReplayEntry> Entries, IReadOnlyList<SettingNote> Notes) Load(
        string path)
    {
        var s = ConfigStore.Load(path);
        return (s.ExcludedReplays,
            [.. s.Notes.Where(n => n.Key.StartsWith(Key, StringComparison.Ordinal))]);
    }

    /// <summary>登録しないリプレイのSHA-256の集合。設定ファイルがないか読めなければ空になり、除外なしで登録される。</summary>
    public static IReadOnlySet<string> ShaSet(string path)
        => new HashSet<string>(Load(path).Entries.Select(e => e.Sha256.ToLowerInvariant()),
                               StringComparer.Ordinal);

    /// <summary>呼ぶたびに今の除外の集合を返す関数を作る。リプレイの登録（<c>TH09.Record</c>の<c>ReplayRegistrar</c>）に渡す。</summary>
    /// <remarks>
    /// リプレイの保存監視は何日も動き続ける。起動時に1回読むだけだと、後から設定画面で除外したリプレイが登録されてしまう。
    /// 毎回読むと1本ごとに設定ファイルの解析が走るので、更新時刻と大きさが変わったときだけ読み直す。
    /// 読めなかったときは前の集合を返し、次の呼び出しで読み直す。空にすると除外したリプレイが登録されるため。ファイルがなくなったときは空にする。
    /// </remarks>
    public static Func<IReadOnlySet<string>> Watcher(string path)
    {
        (DateTime Stamp, long Size)? seen = null;
        IReadOnlySet<string> cached = new HashSet<string>(StringComparer.Ordinal);
        return () =>
        {
            (DateTime, long)? now = null;
            try
            {
                var info = new FileInfo(path);
                if (info.Exists) now = (info.LastWriteTimeUtc, info.Length);
            }
            catch (Exception) // 権限がないかパスの文字が不正
            {
                return cached;
            }
            if (now is null) { seen = null; cached = new HashSet<string>(StringComparer.Ordinal); return cached; }
            if (seen != now && SettingsSource.Read(path).Blocker is null) { cached = ShaSet(path); seen = now; }
            return cached;
        };
    }
}
