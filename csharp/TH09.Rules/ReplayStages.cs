using System.Globalization;

namespace TH09.Rules;

/// <summary>Matchの1Pと2Pが人かCPUかの組み合わせ。</summary>
/// <remarks>番号はゲームのMatch Modeのメニューの選択値（<c>0x004A7EA4</c>）と同じ。</remarks>
public enum MatchSides
{
    HumanVsHuman = 0,

    HumanVsCpu = 1,

    /// <summary>1PがCPU、2Pが人。vpatchの倍速は働かないが、走査では倍速になる。</summary>
    CpuVsHuman = 2,

    CpuVsCpu = 3,
}

/// <summary>復号したリプレイ（<c>replays.decoded_json</c>）の面の情報を読む。</summary>
/// <remarks>
/// 走査の突き合わせと自己ベストの計算が同じ面の数え方をするように共通にしている。
/// JSONは<c>System.Text.Json</c>ではなく<see cref="CanonJson"/>で読む。<c>decoded_json</c>にはPythonの<c>json.dumps</c>が書いたものもあり、<c>NaN</c>や64bitを超える整数、重複した鍵の扱いが違うと面の数が変わってしまうため。
/// </remarks>
public static class ReplayStages
{
    /// <summary><c>index</c>がない面に使う値。<see cref="P1IndexLimit"/>以上なので1P側の面として数えない。</summary>
    public const long MissingIndex = 99;

    /// <summary>この値未満の<c>index</c>が1P側の面。</summary>
    /// <remarks>
    /// リプレイの面の表（<c>stage_offsets</c>）は0〜9が1P側、10〜19が2P側。
    /// Storyは9面なので0〜8と10〜18の18件、Matchは9と19の2件が入る。
    /// </remarks>
    public const long P1IndexLimit = 10;

    /// <summary>1P側の面1つ。</summary>
    public sealed record P1Stage(long Index, CanonJson.Node Node)
    {
        /// <summary>その面を始めたときのスコア。鍵がなければ<c>null</c>。</summary>
        public CanonJson.Node? Score =>
            Node.Members.TryGetValue("score", out var v) ? v : null;
    }

    private static readonly CanonJson.Node EmptyObject =
        CanonJson.Node.FromObject(new Dictionary<string, CanonJson.Node>(StringComparer.Ordinal));

    private static readonly CanonJson.Node EmptyArray = CanonJson.Node.FromArray([]);


    /// <summary><c>decoded_json</c>の文字列を読む。NULLと空文字は空のオブジェクトとして扱う。</summary>
    /// <remarks>壊れたJSONは例外にする。空とみなすと「面が0件のリプレイ」と区別できず、突き合わせで見逃すため。</remarks>
    public static CanonJson.Node Parse(string? decodedJson)
    {
        var text = string.IsNullOrEmpty(decodedJson) ? "{}" : decodedJson;
        if (!CanonJson.TryParse(text, out var node))
            throw new InvalidDataException(
                "decoded_jsonがJSONとして読めない（原本もjson.loadsがここで落ちる）");
        return node;
    }


    /// <summary>1P側の面を<c>index</c>の順に返す。データのない面も含む。</summary>
    /// <exception cref="InvalidDataException">JSONの構造が想定と違う。</exception>
    public static IReadOnlyList<P1Stage> RawP1Stages(CanonJson.Node decoded)
    {
        // nullや空の値は「面がない」とみなす。値があるのにオブジェクトでなければ壊れているので例外にする
        var root = Truthy(decoded) ? decoded : EmptyObject;
        if (root.Kind != CanonJson.Kind.Object)
            throw new InvalidDataException(
                "decoded_jsonの中身がオブジェクトでない（原本は .get() でAttributeError）");

        var stages = root.Members.TryGetValue("stages", out var v) ? v : EmptyArray;
        if (stages.Kind != CanonJson.Kind.Array)
            throw new InvalidDataException(
                "decoded_jsonのstagesが配列でない（原本はforが回らずに落ちる）");

        var picked = new List<P1Stage>();
        foreach (var s in stages.Items)
        {
            var index = IndexOf(s);
            if (index < P1IndexLimit) picked.Add(new P1Stage(index, s));
        }
        return picked.OrderBy(x => x.Index).ToList();
    }

    public static IReadOnlyList<P1Stage> RawP1Stages(string? decodedJson) =>
        RawP1Stages(Parse(decodedJson));

    /// <summary>1P側の面から、プレイしていない先頭の面を除いて返す。</summary>
    /// <remarks>
    /// <c>score</c>は面の開始時のスコアなので、最初にプレイした面は必ず0になる。
    /// 途中の面から始めたリプレイ（ステージスキップで作ったもの）では、始める前の面にも0の空のデータが入っている。
    /// そのため、<c>score</c>が0でない最初の面の1つ手前をプレイの始まりとみなす。どの面も0なら、プレイしたのは最後の面だけ。
    /// </remarks>
    public static IReadOnlyList<P1Stage> P1Stages(CanonJson.Node decoded) =>
        DropEmptyHead(RawP1Stages(decoded));

    public static IReadOnlyList<P1Stage> P1Stages(string? decodedJson) =>
        P1Stages(Parse(decodedJson));


    /// <summary>Matchの1P側の面の<c>index</c>。</summary>
    public const long MatchP1Index = 9;

    /// <summary>Matchの2P側の面の<c>index</c>。</summary>
    public const long MatchP2Index = 19;

    /// <summary>Matchの1Pと2PがCPUかを返す。どちらか一方でも読めなければ<c>null</c>。</summary>
    /// <remarks>
    /// <c>ai</c>はリプレイの面ヘッダの<c>+0x07</c>のbit0。リプレイだけで分かるので、マッチの記録がないリプレイにも使える。
    /// Story / Extraには<c>index</c>が9と19の面がないので<c>null</c>になる。
    /// <c>ai</c>が真偽値でないときも読めない扱いにする。<c>false</c>とみなすと人どうしの対戦に見えてしまうため。
    /// </remarks>
    public static (bool P1, bool P2)? MatchAi(CanonJson.Node decoded)
    {
        var root = Truthy(decoded) ? decoded : EmptyObject;
        if (root.Kind != CanonJson.Kind.Object) return null;
        var stages = root.Members.TryGetValue("stages", out var v) ? v : EmptyArray;
        if (stages.Kind != CanonJson.Kind.Array) return null;

        bool? p1 = null, p2 = null;
        foreach (var s in stages.Items)
        {
            if (s.Kind != CanonJson.Kind.Object) continue;
            if (!s.Members.TryGetValue("index", out var idxNode)
                || idxNode.Kind != CanonJson.Kind.Int
                || !long.TryParse(idxNode.Text, NumberStyles.AllowLeadingSign,
                                  CultureInfo.InvariantCulture, out var index)) continue;
            if (index != MatchP1Index && index != MatchP2Index) continue;
            if (!s.Members.TryGetValue("ai", out var ai) || ai.Kind != CanonJson.Kind.Bool) continue;
            if (index == MatchP1Index) p1 = ai.Bool; else p2 = ai.Bool;
        }
        return p1 is bool a && p2 is bool b ? (a, b) : null;
    }

    /// <summary>JSONの文字列から読む。壊れたJSONでも例外にせず<c>null</c>を返す。</summary>
    /// <remarks>リプレイの一覧は多数の行をまとめて作る。1行が壊れていても一覧全体を表示できるようにするため。</remarks>
    public static (bool P1, bool P2)? MatchAi(string? decodedJson)
        => CanonJson.TryParse(string.IsNullOrEmpty(decodedJson) ? "{}" : decodedJson, out var node)
               ? MatchAi(node)
               : null;

    /// <summary>Matchの人とCPUの組み合わせを返す。Story / Extraと、読めないリプレイは<c>null</c>。</summary>
    public static MatchSides? MatchSidesOf(CanonJson.Node decoded)
        => MatchAi(decoded) is { } ai
               ? (ai.P1, ai.P2) switch
               {
                   (false, false) => MatchSides.HumanVsHuman,
                   (false, true) => MatchSides.HumanVsCpu,
                   (true, false) => MatchSides.CpuVsHuman,
                   (true, true) => MatchSides.CpuVsCpu,
               }
               : null;

    /// <summary>JSONの文字列から読む。壊れたJSONでも例外にせず<c>null</c>を返す。</summary>
    public static MatchSides? MatchSidesOf(string? decodedJson)
        => CanonJson.TryParse(string.IsNullOrEmpty(decodedJson) ? "{}" : decodedJson, out var node)
               ? MatchSidesOf(node)
               : null;

    /// <summary>人が操作している側（1か2）を返す。1つに決まらなければ<c>null</c>。</summary>
    /// <remarks>Matchの人どうし、CPUどうし、組み合わせが読めないものは<c>null</c>。1Pと推測すると、他人の側を自分の側として記録してしまうため。</remarks>
    /// <param name="mode"><c>replays.mode</c>。0 = Story、1 = Extra、2 = Match。</param>
    /// <param name="sides">Matchの組み合わせ。Story / Extraでは使わない。</param>
    public static int? HumanSideOf(long? mode, MatchSides? sides)
    {
        if (mode is 0 or 1) return 1;
        if (mode != 2) return null;
        return sides switch
        {
            MatchSides.HumanVsCpu => 1,
            MatchSides.CpuVsHuman => 2,
            _ => null,
        };
    }

    /// <summary>JSONの文字列から判定する。壊れたJSONでも例外にせず<c>null</c>を返す。</summary>
    public static int? HumanSideOf(long? mode, string? decodedJson)
        => HumanSideOf(mode, mode == 2 ? MatchSidesOf(decodedJson) : null);

    /// <summary><see cref="RawP1Stages(CanonJson.Node)"/>の結果から先頭の空の面を除く。規則は<see cref="P1Stages(CanonJson.Node)"/>を参照。</summary>
    public static IReadOnlyList<P1Stage> DropEmptyHead(IReadOnlyList<P1Stage> raw)
    {
        var scored = 0;
        while (scored < raw.Count && !(raw[scored].Score is { } score && Truthy(score))) scored++;
        return scored <= 1 ? raw : raw.Skip(scored - 1).ToList();
    }

    /// <summary>プレイしていない先頭の面があるか。今は診断だけが使う。</summary>
    public static bool HasEmptyStages(CanonJson.Node decoded)
    {
        var raw = RawP1Stages(decoded);
        return raw.Count != DropEmptyHead(raw).Count;
    }

    public static bool HasEmptyStages(string? decodedJson) => HasEmptyStages(Parse(decodedJson));


    /// <summary>面の<c>index</c>を返す。なければ<see cref="MissingIndex"/>。</summary>
    public static long IndexOf(CanonJson.Node stage)
    {
        if (stage.Kind != CanonJson.Kind.Object)
            throw new InvalidDataException(
                "stagesの要素がオブジェクトでない（原本は .get() でAttributeError）");
        return stage.Members.TryGetValue("index", out var v) ? AsPythonInt(v, "index") : MissingIndex;
    }

    /// <summary>JSONの整数を<c>long</c>で返す。真偽値は1と0として読む。</summary>
    /// <remarks>整数でない値や64bitに収まらない値は例外にする。近い値に丸めると、面の数や画面に出る番号が気付かないうちに変わるため。</remarks>
    public static long AsPythonInt(CanonJson.Node node, string what)
    {
        var text = IntText(node, what);
        if (long.TryParse(text, NumberStyles.AllowLeadingSign,
                          CultureInfo.InvariantCulture, out var v)) return v;
        throw new OverflowException($"{what}が64bitに収まらない: {text}");
    }

    /// <summary>整数か真偽値を10進の文字列で返す。それ以外は例外にする。</summary>
    private static string IntText(CanonJson.Node node, string what)
    {
        if (node.Kind == CanonJson.Kind.Bool) return node.Bool ? "1" : "0";
        if (node.Kind != CanonJson.Kind.Int)
            throw new InvalidDataException(
                $"{what}が整数でない（原本は比較でTypeError）: {CanonJson.Canon(node)}");
        return node.Text;
    }

    /// <summary>値をPythonの真偽の規則で判定する。<c>null</c>、0、空の文字列・配列・オブジェクトは偽。<c>NaN</c>は真。</summary>
    public static bool Truthy(CanonJson.Node node) => node.Kind switch
    {
        CanonJson.Kind.Null => false,
        CanonJson.Kind.Bool => node.Bool,
        // 整数は文字列で持っている。JSONで0を表す書き方は"0"と"-0"だけ
        CanonJson.Kind.Int => node.Text is not ("0" or "-0"),
        CanonJson.Kind.Float => node.Float != 0.0,
        CanonJson.Kind.String => node.Text.Length > 0,
        CanonJson.Kind.Array => node.Items.Count > 0,
        _ => node.Members.Count > 0,
    };
}
