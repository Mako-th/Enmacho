namespace TH09.Launch;

/// <summary>子を起動するときの設定。</summary>
public sealed record LaunchOptions
{
    public static LaunchOptions Default { get; } = new();

    /// <summary>走査を止めるときに待つ時間の既定値。セーブデータの比較やスロットの復元（数秒）が終わり、固まった子をいつまでも残さない長さにする。</summary>
    public static readonly TimeSpan DefaultStopGrace = TimeSpan.FromSeconds(120);

    /// <summary>監視を止めるときに待つ時間の既定値。</summary>
    /// <remarks>
    /// 監視は停止の合図に気づくまで最大1秒かかる（ゲームがないときに待つ時間）。その後にマッチを閉じてLayer 0の最後のセグメントを書く。
    /// 書き出しにかかる時間は測っていないので余裕を見ている。長くするとアプリを閉じるときと走査を始めるときの待ち時間も延びる。
    /// </remarks>
    public static readonly TimeSpan DefaultMonitorStopGrace = TimeSpan.FromSeconds(5);

    /// <summary>停止を伝えてから強制終了するまで待つ時間。<c>null</c>なら種別ごとの既定値（<see cref="GraceFor"/>）。停止の合図を受け取る監視と走査だけで使う。</summary>
    public TimeSpan? StopGrace { get; init; }

    public TimeSpan GraceFor(LaunchKind kind)
        => StopGrace ?? (kind == LaunchKind.Monitor ? DefaultMonitorStopGrace : DefaultStopGrace);

    /// <summary>走査の設定。<see cref="LaunchKind.Scan"/>では必須。</summary>
    /// <remarks>
    /// <see cref="LaunchKind.ImportOnly"/>で使うのは<c>Directories</c>と<c>NoRecurse</c>だけ。<c>null</c>なら監視先をすべて探す。
    /// ほかの種別に付けると<see cref="Validate"/>が例外を出す。無視すると設定したのに使われていないことに気づけない。
    /// </remarks>
    public ScanSettings? Scan { get; init; }

    /// <summary>この種別で起動できる設定かを調べ、できなければ例外を出す。</summary>
    /// <exception cref="ArgumentOutOfRangeException">待つ時間が0〜10分の範囲にない。</exception>
    /// <exception cref="ArgumentException">種別に合わない設定か、範囲外の値がある。</exception>
    internal void Validate(LaunchKind kind)
    {
        if (StopGrace is { } grace && (grace < TimeSpan.Zero || grace > TimeSpan.FromMinutes(10)))
            throw new ArgumentOutOfRangeException(nameof(StopGrace));

        if (kind == LaunchKind.Scan)
        {
            // 設定のない--scanは使い方を出して終了コード1で終わる。利用者には始まってすぐ失敗したようにしか見えないので起動する前に断る
            if (Scan is null) throw new ArgumentException("走査の設定がありません。");
            Scan.Validate();
        }
        else if (kind == LaunchKind.ImportOnly)
        {
            // 設定は省略できる。付いていれば走査と同じように調べる
            Scan?.Validate();
        }
        else if (Scan is not null)
        {
            throw new ArgumentException("走査の設定は走査と一括登録にだけ渡せます: " + kind);
        }
    }
}
