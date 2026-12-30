namespace TH09.Drive;

/// <summary>メニュー操作の失敗。失敗の種類ごとの型はこの型を継承する。</summary>
/// <remarks>
/// 型名を<c>Exception</c>で終わらせない。検査が型名を期待値と比べているため。
/// <see cref="MenuMapException"/>は定数の表の間違いを表し、操作の失敗ではないので継承しない。
/// </remarks>
public class MenuDriverError : Exception
{
    public MenuDriverError(string message) : base(message) { }
}

public sealed class UnexpectedScreen : MenuDriverError
{
    public UnexpectedScreen(string message) : base(message) { }
}

/// <summary>キーを送り直しても時間内に期待した状態にならなかった。</summary>
public sealed class MenuTimeout : MenuDriverError
{
    public MenuTimeout(string message) : base(message) { }
}

/// <summary>タイトルへ戻れなかった。利用者に操作してもらうのでゲームは終了させない。</summary>
public sealed class MenuLost : MenuDriverError
{
    public MenuLost(string message) : base(message) { }
}

public sealed class EmptyCell : MenuDriverError
{
    public EmptyCell(string message) : base(message) { }
}

/// <summary>skipの保持が届かず、早送りを始められなかった。</summary>
public sealed class SkipHoldFailed : MenuDriverError
{
    public SkipHoldFailed(string message) : base(message) { }
}

/// <summary>走査のリプレイの再生を終わらせられなかった。利用者にタイトルへ戻してもらうのでゲームは終了させない。</summary>
public sealed class PlaybackAbortFailed : MenuDriverError
{
    public PlaybackAbortFailed(string message) : base(message) { }
}
