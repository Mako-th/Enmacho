using TH09.Record;

namespace TH09.Shell.ViewModels;

/// <summary>設定画面の「登録しないリプレイ」の1行。</summary>
/// <param name="Entry">設定に保存されている値。保存するときにそのまま書き戻す。</param>
internal sealed record ExcludedReplayRow(ExcludedReplayEntry Entry)
{
    /// <summary>一覧に出す文字。ファイル名と除外した日。</summary>
    public string Text => L.T("{0}　（除外{1}）", Entry.FileName, Entry.ExcludedDay);
}
