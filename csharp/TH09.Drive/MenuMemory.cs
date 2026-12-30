namespace TH09.Drive;

/// <summary>ゲームのメモリを読む。書き込む関数は持たない。</summary>
/// <remarks>
/// 読めたかは必ず戻り値で見る。0は実際にありうる値なので読めなかったことを値では区別できない。
/// 読めなかった理由は<c>error</c>に入る。<see cref="MenuState.Reason"/>にそのまま入り、検査がその文を比べる。
/// </remarks>
public interface IMenuMemory
{
    /// <summary><paramref name="address"/>から4バイトをu32として読む。読めなければ<paramref name="value"/>は0になる。</summary>
    /// <returns>読めたかどうか。</returns>
    bool TryReadUInt32(uint address, out uint value, out string error);

    /// <summary><paramref name="address"/>から<paramref name="size"/>バイトを読む。読めなければ<paramref name="value"/>は空になる。</summary>
    /// <remarks>指定より短い配列を返すことがある。長さは呼び出し側が確認する。</remarks>
    /// <returns>読めたかどうか。</returns>
    bool TryReadBytes(uint address, int size, out byte[] value, out string error);
}
