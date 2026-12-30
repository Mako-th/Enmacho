namespace TH09.Analysis;

/// <summary>弾の当たり判定の幅と高さ（ドット）。キーは弾の見た目の番号（sprite）。</summary>
/// <remarks>
/// <c>zBullet+0x0D38</c>と<c>+0x0D3C</c>を実機で読み取った値。色が違っても同じでspriteだけで決まる。
/// 配布版には表のJSONを入れないのでコードに書いている。
/// </remarks>
public static class BulletSizes
{
    public static IReadOnlyDictionary<int, (double W, double H)> BySprite { get; } =
        new Dictionary<int, (double W, double H)>
        {
            [0] = (4, 4), [1] = (6, 6), [2] = (4, 4), [3] = (6, 6), [5] = (4, 4), [6] = (4, 4),
            [7] = (10, 10), [8] = (5, 5), [9] = (8, 8), [11] = (4, 4), [12] = (4, 4), [13] = (4, 4),
            [16] = (4, 4), [18] = (5, 5), [19] = (5, 5), [20] = (5, 5), [21] = (4, 4), [22] = (5, 5),
        };
}
