namespace TH09.Drive;

/// <summary>接続に成功するまでログの行をためておき、成功したときだけ出す。</summary>
/// <remarks>フックを設定できない間、監視は数秒ごとに接続をやり直す。そのたびに行を出すと同じ行でログが埋まる。</remarks>
/// <param name="hold">行をためておくかどうか。falseならすぐ出す。</param>
internal sealed class HeldLog(Action<string> log, bool hold)
{
    private List<string>? _held = hold ? [] : null;

    public void Write(string line)
    {
        if (_held is null) log(line);
        else _held.Add(line);
    }

    /// <summary>ためた行を順に出す。この後の行はすぐに出す。</summary>
    public void Release()
    {
        var held = _held;
        _held = null;
        foreach (var line in held ?? []) log(line);
    }
}
