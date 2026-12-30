namespace TH09.Launch;

/// <summary>画面から起動できる<c>th09_drive</c>の動作の種別。</summary>
/// <remarks>増やすときは末尾に足す。<c>DriveControlSnapshot</c>が値を配列の添字に使うので途中に入れると既存の値がずれる。</remarks>
public enum LaunchKind
{
    /// <summary>プレイを監視して記録する（<c>--monitor</c>）。</summary>
    Monitor,
    /// <summary>リプレイの保存を監視して登録する（<c>--watch</c>）。</summary>
    Watch,
    /// <summary>リプレイを登録するだけで走査しない（<c>--scan --run import-only</c>）。</summary>
    ImportOnly,
    /// <summary>登録したリプレイを走査する（<c>--scan</c>）。</summary>
    Scan,

    /// <summary>前回の走査が戻さずに残したリプレイ（<c>.tickscan.bak</c>と<c>.tickscan.owned</c>）を元に戻す（<c>--scan --restore-slots</c>）。アプリの起動時に1回実行する。</summary>
    RestoreSlots,
}
