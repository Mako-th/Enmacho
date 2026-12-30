using System.Text.RegularExpressions;

namespace TH09.Replay;

/// <summary>リプレイが自分のものか（<c>owner_side</c>）と何が保存したか（<c>replay_source</c>）を判定する。</summary>
/// <remarks>設定の値は引数で受け取る。設定ファイルを読むのは<c>TH09.Settings.Paths</c>。</remarks>
public static partial class ReplayOwner
{
    /// <summary>設定に<c>own_player_names</c>がないときの「自分の名前」。</summary>
    /// <remarks>空にしてあるので設定していない人のリプレイは自分のものかを判定しない。開発者の名前などを入れると設定していない全員がその人として扱われる。</remarks>
    public static readonly string[] DefaultOwnNames = [];

    /// <summary>adonis2が保存したリプレイ。</summary>
    public const string SourceAdonis = "Adonis";

    /// <summary>ゲーム本体が保存したリプレイ。adonis2が保存したと判断できないものは全部これになる。</summary>
    public const string SourceGame = "Game";

    // adonis2がリプレイを分けて入れるフォルダの名前（<1P名> vs <2P名>）。その上のフォルダの名前はadonis2.iniのSaveFolderで変えられるので判定に使わない
    // 式の文字はcsharp/tools/test_replay_owner.pyにも書いてある。変えるときは両方を直す
    [GeneratedRegex(@"^.+\s+vs\s+.+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AdonisFolder();

    // adonis2はリプレイの名前の欄に人の名前ではなく保存時刻（05:05:25など）を入れる
    // フォルダの名前だけで判定すると利用者が自分で作った「A vs B」フォルダも当たるので両方を条件にする
    [GeneratedRegex(@"^\d{1,2}:\d{2}:\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex AdonisTimeName();

    /// <summary>設定の値から「自分の名前」の一覧を作る。前後の空白を除いて空の名前と重複を捨てる。</summary>
    /// <remarks>
    /// 結果が空なら自分のリプレイかを判定しない（<c>is_own</c>がNULLになる）。
    /// 重複は大文字と小文字を区別して調べる。空白は<see cref="ReplayDecode.PyStrip"/>で除く。
    /// </remarks>
    /// <param name="ownPlayerNames"><c>own_player_names</c>の値。<c>null</c> = 設定に鍵がないので<see cref="DefaultOwnNames"/>を使う。空の並び = 利用者が空にしたので既定の名前も使わない。</param>
    public static IReadOnlyList<string> OwnNames(IReadOnlyList<string>? ownPlayerNames)
    {
        var names = new List<string>();
        IReadOnlyList<string> raw = ownPlayerNames ?? DefaultOwnNames;
        foreach (var item in raw)
        {
            if (item is null) continue;
            var n = ReplayDecode.PyStrip(item);
            if (n.Length == 0) continue;
            if (!names.Contains(n, StringComparer.Ordinal)) names.Add(n);
        }
        return names;
    }

    /// <summary>名前の比べ方を決める。設定にない（<c>null</c>）ものは<c>true</c>にする。</summary>
    /// <remarks>部分一致を設定で切れるのは短い名前（<c>ru</c>など）を登録すると他人の名前にも当たるため。</remarks>
    public static (bool IgnoreCase, bool Partial) OwnMatchOptions(bool? ignoreCase, bool? partial) =>
        (ignoreCase ?? true, partial ?? true);

    /// <summary>自分がどちらのサイドかを返す。1 = 1P、2 = 2P、0 = 自分のリプレイではない、<c>null</c> = 自分の名前が設定されていないので判定できない。</summary>
    /// <remarks>
    /// 親フォルダから取った1Pと2Pの名前とリプレイの名前の欄の3つを比べる。Adonisが保存したリプレイは名前の欄が時刻なので親フォルダの名前で当たる。ゲームが保存したリプレイは名前の欄で当たる。
    /// 両方のサイドに当たったら完全一致のほうを選ぶ。当たり方が同じなら1Pにする。名前の欄だけに当たったときも1Pにする。順番を決めておかないと登録し直すたびに結果が変わりうる。
    /// パスの全体とは比べない。Windowsのユーザー名に当たることがあるため。
    /// </remarks>
    public static int? OwnerSide(ReplayResult decoded, string? fullPath, IReadOnlyList<string>? names,
                                 bool ignoreCase = true, bool partial = true) =>
        OwnerSide(decoded.P1Name, decoded.P2Name, decoded.Name, fullPath, names, ignoreCase, partial);

    /// <summary>名前を直接渡す形。<paramref name="p1Name"/>と<paramref name="p2Name"/>が両方<c>null</c>なら<paramref name="fullPath"/>の親フォルダから取る。</summary>
    public static int? OwnerSide(string? p1Name, string? p2Name, string? name, string? fullPath,
                                 IReadOnlyList<string>? names, bool ignoreCase = true, bool partial = true)
    {
        // 使える名前が1つもなければ判定できない。0（自分のリプレイではない）とは区別する
        if (names is null) return null;
        var usable = false;
        foreach (var n in names)
        {
            if (n is not null && ReplayDecode.PyStrip(n).Length > 0) { usable = true; break; }
        }
        if (!usable) return null;

        var p1 = p1Name;
        var p2 = p2Name;
        if (p1 is null && p2 is null)
        {
            (p1, p2) = ReplayDecode.MatchPlayerNames(fullPath);
        }
        if (NameHit(p1, names, ignoreCase, partial: false)) return 1;
        if (NameHit(p2, names, ignoreCase, partial: false)) return 2;
        if (NameHit(p1, names, ignoreCase, partial)) return 1;
        if (NameHit(p2, names, ignoreCase, partial)) return 2;
        if (NameHit(name, names, ignoreCase, partial)) return 1;
        return 0;
    }

    /// <summary>HiganRToolのネット対戦の印から自分のサイドを決める。印の2人のどちらも自分の名前でなければ<c>null</c>。</summary>
    /// <remarks>HiganRToolが自動保存したリプレイは名前の欄に保存時刻が入るので<c>OwnerSide</c>が名前の欄と比べても当たらない。</remarks>
    /// <param name="selfName">印の<c>self_name</c>（保存した人）。</param>
    /// <param name="peer">印の<c>peer</c>（相手）。</param>
    /// <param name="markSide">保存した人のサイド（1 / 2）。ほかの値なら<c>null</c>を返す。</param>
    public static int? SideByMark(string? selfName, string? peer, int? markSide, IReadOnlyList<string>? names,
                                  bool ignoreCase = true, bool partial = true)
    {
        if (names is null || markSide is not (1 or 2)) return null;
        var other = 3 - markSide.Value;
        if (NameHit(selfName, names, ignoreCase, partial: false)) return markSide;
        if (NameHit(peer, names, ignoreCase, partial: false)) return other;
        if (NameHit(selfName, names, ignoreCase, partial)) return markSide;
        if (NameHit(peer, names, ignoreCase, partial)) return other;
        return null;
    }

    /// <summary>何が保存したリプレイかを返す（<see cref="SourceAdonis"/>か<see cref="SourceGame"/>）。</summary>
    /// <remarks>
    /// 親フォルダの名前が<c>A vs B</c>の形で名前の欄が時刻ならAdonis。
    /// パスに<c>replayautosave</c>が含まれるかでは判定しない。<c>SaveFolder</c>を変えた場合とリプレイを別のフォルダへ移した場合に外れるため。
    /// HiganRToolの自動保存も同じ形なのでここではAdonisになる。印を見て直すのは登録処理。
    /// 復号に失敗したリプレイは名前の欄が分からないので<see cref="SourceGame"/>になる。
    /// adonis rev4（<c>adonis.exe</c>など）は対象外。
    /// </remarks>
    public static string ReplaySource(string? fullPath, ReplayResult? decoded = null) =>
        ReplaySourceOf(fullPath, decoded?.Name);

    /// <summary>復号した名前の欄を直接渡す形。</summary>
    public static string ReplaySourceOf(string? fullPath, string? decodedName)
    {
        var parent = ParentName(fullPath);
        var name = decodedName is null ? "" : ReplayDecode.PyStrip(decodedName);
        return parent.Length > 0 && AdonisFolder().IsMatch(parent) && AdonisTimeName().IsMatch(name)
            ? SourceAdonis : SourceGame;
    }

    /// <summary><paramref name="candidate"/>が自分の名前のどれかに当たるか。</summary>
    /// <remarks>大文字と小文字を区別しないときは両方を小文字にして比べる。Pythonの<c>lower()</c>とは一部の文字（U+0130など）で結果が違うが、本体DBの全件では基準の結果と一致した。</remarks>
    private static bool NameHit(string? candidate, IReadOnlyList<string> names, bool ignoreCase, bool partial)
    {
        if (candidate is null) return false;
        var v = ReplayDecode.PyStrip(candidate);
        if (v.Length == 0) return false;
        if (ignoreCase) v = v.ToLowerInvariant();
        foreach (var item in names)
        {
            if (item is null) continue;
            var n = ReplayDecode.PyStrip(item);
            if (ignoreCase) n = n.ToLowerInvariant();
            if (n.Length == 0) continue;
            if (partial ? v.Contains(n, StringComparison.Ordinal)
                        : string.Equals(v, n, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <summary>親フォルダの名前。なければ空。</summary>
    /// <remarks>
    /// <c>ReplayDecode.MatchPlayerNames</c>の中に同じ処理がある。変えるときは両方を直す。
    /// ドライブや共有フォルダの直下のファイルでは空ではなく<c>C:\</c>などが返る。<c> vs </c>を探すだけなので結果は変わらない。
    /// </remarks>
    private static string ParentName(string? fullPath)
    {
        if (string.IsNullOrEmpty(fullPath)) return "";
        var dir = Path.GetDirectoryName(fullPath);
        return string.IsNullOrEmpty(dir) ? "" : new DirectoryInfo(dir).Name;
    }
}
