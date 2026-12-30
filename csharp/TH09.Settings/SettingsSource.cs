namespace TH09.Settings;

/// <summary><see cref="SettingsSource.Read(string)"/>の結果。</summary>
/// <param name="Value">設定の値。iniがないか読めなければ既定値。</param>
/// <param name="FromIni"><paramref name="Value"/>がiniから読んだ値か。</param>
/// <param name="Blocker">iniがあるのに読めないときの理由。iniが読めたときとiniがないときは<c>null</c>。</param>
public sealed record SettingsRead(IniSettings Value, bool FromIni, string? Blocker);

/// <summary>EnmaCho.iniから設定を読み、変えた鍵だけを書く。</summary>
/// <remarks>
/// iniがなければ既定値で動く。前のバージョンの設定ファイルは読まない。
/// 書くときにiniがなければ既定値でコメント付きの全文を作ってから変更を書く。変えた鍵だけのiniを作ると残りの鍵の行がないままになるため。
/// </remarks>
public static class SettingsSource
{
    public static SettingsRead Read(string iniPath)
    {
        ArgumentNullException.ThrowIfNull(iniPath);
        var file = SettingsFile.Read(iniPath);
        if (file.Exists)
        {
            if (file.Doc is null)
            {
                // 既定値で動く。利用者が直すまでこのiniには書かない
                var broken = Defaults(Note(true, iniPath));
                return new SettingsRead(broken, false, "iniを読み込めません（UTF-8ではない可能性があります）: " + iniPath);
            }
            return new SettingsRead(SettingsCodec.Decode(file.Doc).Value, true, null);
        }
        return new SettingsRead(Defaults(Note(false, iniPath)), false, null);
    }

    /// <summary><paramref name="before"/>と<paramref name="after"/>で値が違う鍵だけをiniに書く。</summary>
    /// <remarks>書けない値があるときとiniを読めないときは何も書かずに理由を返す。</remarks>
    public static SaveOutcome Save(string iniPath, IniSettings before, IniSettings after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var problems = new List<string>();
        var edits = SettingsCodec.Diff(before, after, problems);
        if (problems.Count > 0)
            return new SaveOutcome(false, false, "保存できない値が含まれているため、保存を中止しました: " + string.Join(" / ", problems));

        var existed = File.Exists(iniPath);
        string? newText = null;
        if (!existed)
        {
            var full = SettingsCodec.ToIni(Read(iniPath).Value);
            if (full.Problems.Count > 0)
            {
                return new SaveOutcome(false, false,
                    "既定の設定をiniに変換できないため、保存を中止しました（" + full.Problems.Count + "件）: " + string.Join(" / ", full.Problems));
            }
            newText = full.Text;
        }
        if (existed) edits.AddRange(StaleNumberedRows(iniPath, after, edits));
        var r = SettingsFile.Update(iniPath, edits, newFileText: newText);
        return r.Ok
            ? new SaveOutcome(true, !existed && r.Changed, null) { Refused = r.Refused }
            : new SaveOutcome(false, false, "書き込めませんでした: " + r.Error);
    }

    /// <summary>変更する一覧について、iniに残っている古い1要素1行の行（<c>鍵.5</c>など）を消す書き換えを返す。</summary>
    /// <remarks>
    /// <see cref="SettingsCodec.Diff"/>は読んだ一覧に番号を1から振り直して比べる。手で書かれた番号の飛んだ行は差分に出ない。
    /// 読むときは1要素1行の行が優先されるので、残すと消したはずの要素が戻ってしまう。
    /// </remarks>
    private static IEnumerable<IniEdit> StaleNumberedRows(string iniPath, IniSettings after,
                                                          IReadOnlyList<IniEdit> edits)
    {
        var doc = SettingsFile.Read(iniPath).Doc;
        if (doc is null || edits.Count == 0) return [];
        var changed = edits.Where(e => !e.Section.StartsWith(SettingsLayout.UiSectionPrefix, StringComparison.OrdinalIgnoreCase))
                           .Select(e => (e.Section.ToUpperInvariant(), BaseKey(e.Key)))
                           .ToHashSet();
        var keep = SettingsCodec.Encode(after, [])
                                .Select(r => (r.Section.ToUpperInvariant(), r.Key.ToUpperInvariant()))
                                .ToHashSet();
        var listed = edits.Select(e => (e.Section.ToUpperInvariant(), e.Key.ToUpperInvariant())).ToHashSet();
        var stale = new List<IniEdit>();
        foreach (var (section, key, _) in doc.Entries())
        {
            var id = (section.ToUpperInvariant(), key.ToUpperInvariant());
            var basic = BaseKey(key);
            if (basic == key.ToUpperInvariant() || !changed.Contains((id.Item1, basic))) continue;
            if (!keep.Contains(id) && listed.Add(id)) stale.Add(IniEdit.Remove(section, key));
        }
        return stale;
    }

    /// <summary>鍵から末尾の<c>.数字</c>を外して大文字にする。</summary>
    private static string BaseKey(string key)
    {
        var dot = key.LastIndexOf('.');
        var numbered = dot > 0 && dot < key.Length - 1 && key[(dot + 1)..].All(char.IsAsciiDigit);
        return (numbered ? key[..dot] : key).ToUpperInvariant();
    }

    /// <summary>iniを読めないときに登録・走査・監視を始めない理由の文を返す。始めてよければ<c>null</c>。</summary>
    /// <remarks>読めないまま始めると既定値で動き、登録しないリプレイや自分の名前の設定が使われない。iniがないだけなら始めてよい。</remarks>
    /// <param name="what">始めようとしているものの名前（「監視」など）。</param>
    public static string? StartRefusal(string what, string iniPath) =>
        Read(iniPath).Blocker is null
            ? null
            : what + "を開始できません: 設定ファイルを読み込めません（UTF-8ではない可能性があります）。"
              + "UTF-8で保存し直すか、削除して再作成してください: " + iniPath;

    private static SettingNote Note(bool broken, string path) =>
        broken
            ? new SettingNote("(config)", ConfigStore.NoteUnreadable, "設定を読み込めませんでした。UTF-8で保存し直すか、削除して再作成してください: " + path)
              { Form = NoteForm.ConfigBroken, Used = path }
            : new SettingNote("(config)", ConfigStore.NoteUnreadable, "設定がまだありません（既定値で動作します）: " + path)
              { Form = NoteForm.ConfigAbsent, Used = path };

    /// <summary>すべて既定値の設定を返す。記録は<paramref name="note"/>だけにする。</summary>
    /// <remarks>空のiniを読んだ結果を使う。そのままでは鍵の数だけ「設定されていない」の記録が付くので差し替える。</remarks>
    private static IniSettings Defaults(SettingNote note)
    {
        var none = SettingsCodec.Decode("").Value;
        return none with { Settings = none.Settings with { Notes = [note] } };
    }
}
