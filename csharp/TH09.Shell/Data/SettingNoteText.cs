using System.Globalization;
using TH09.Record;

namespace TH09.Shell.Data;

/// <summary>設定の値をそのまま使えなかったことを知らせる文を、画面の言語で作る。</summary>
/// <remarks>
/// 日本語の画面には<see cref="SettingNote.Text"/>をそのまま出す。
/// 英語の画面では日本語の文を訳さず、<see cref="SettingNote.Form"/>で文の形を選んで値を入れる。<see cref="SettingNote.Form"/>がnullか知らない値なら、設定の鍵の後ろに日本語の文を付ける。
/// </remarks>
internal static class SettingNoteText
{
    public static string Of(SettingNote note) => L.Pick(ja: note.Text, en: English(note));

    /// <summary>英語の文を作る。検査からも直接呼ぶ。</summary>
    internal static string English(SettingNote n)
    {
        var key = n.Key;
        var used = Phrase(n.Used);
        var alt = n.Alt ?? "";
        return n.Form switch
        {
            NoteForm.ConfigBroken => Fmt("Could not read the settings file. Save it again as UTF-8, or delete it and create it again: {0}", n.Used),
            NoteForm.ConfigAbsent => Fmt("There is no settings file yet (running with the defaults): {0}", n.Used),
            NoteForm.ScopeMissing => Fmt("{0} is not set, so it is taken", ScopeName(n.Used)),
            NoteForm.DefaultUsed => n.Used is null
                ? Fmt("{0} is not set; using the default", key)
                : Fmt("{0} is not set; using the default ({1})", key, used),
            NoteForm.NotNumberUsed => Fmt("{0} cannot be read as a number; using {1}", key, used),
            NoteForm.NotBoolUsed => Fmt("{0} is not true or false; using {1}", key, used),
            NoteForm.NotObjectSkipped => Fmt("{0} is not in the {{…}} form; skipped", key),
            NoteForm.NotNumberSkipped => Fmt("{0} is not a number; skipped", key),
            NoteForm.ExcludedNeedsSha => Fmt("{0} is not a {{…}} with sha256; skipped", key),
            NoteForm.BelowZero => Fmt("{0}: {1} is below 0, so it was set to 0 (no limit)", key, alt),
            NoteForm.OutOfRange => Fmt("{0}: {1} is out of range, so it was set to {2}", key, alt, used),
            NoteForm.WordSet => Fmt("{0} must be one of: {1}. Set to {2}", key, alt, used),
            NoteForm.ClearBonusMatch => Fmt("{0} does not exist for Match; skipped", key),
            NoteForm.ClearBonusRoundRow => Fmt("{0} is only read on the whole-stage row (a row without round); skipped", key),
            _ => Fmt("{0}: {1}", key, n.Text),
        };
    }

    /// <summary>文に入れる値。「無制限」のような日本語の言い方は訳す。数やON / OFFは訳がないのでそのまま返る。</summary>
    private static string Phrase(string? used) => used is null ? "" : L.T(used);

    /// <summary>遊び方の名前（<c>net</c>など）を画面の表示名にする。</summary>
    private static string ScopeName(string? scope) => scope is null ? "" : L.T(ModeDisplay.Label(scope));

    private static string Fmt(string template, params object?[] args)
        => string.Format(CultureInfo.InvariantCulture, template, args);
}
