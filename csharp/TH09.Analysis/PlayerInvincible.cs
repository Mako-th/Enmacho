namespace TH09.Analysis;

/// <summary>その側の自機が無敵かをtickごとに判定する。</summary>
/// <remarks>
/// <c>player_state == 0</c>かつ<c>invincible_timer &lt;= 0</c>なら被弾しうる。それ以外を無敵とする。ゲームの被弾判定<c>0x0041E8B0</c>と同じ条件。
/// <c>player_state</c>: 0 = 通常、3 = 被弾した後の点滅など、4 = 被弾ダウン。3はクイックカードアタックでも入る。
/// <c>invincible_timer</c>: 無敵の残り。ゲームは符号付きで比べる（<c>setg</c>）ので負の値も無敵ではない。
/// 無敵のtick数は攻撃宣言の演出で延びるので被弾したtickからは計算できない。
/// ExtraのCPUにはこの2つの値に出ない無敵が別にある（ゲームのどの処理かは未確認）。画面には必ず<see cref="LimitNote"/>を出す。
/// </remarks>
public static class PlayerInvincible
{
    /// <summary>ここで判定できない無敵があることを画面で伝える注記。</summary>
    public static string LimitNote => AnalysisTables.InvincibleLimitNote;

    private static readonly Dictionary<string, string> ReasonJa = BuildReasonJa();

    private static Dictionary<string, string> BuildReasonJa() =>
        Packed.Map(AnalysisTables.InvincibleReasonJaPacked, nameof(AnalysisTables.InvincibleReasonJaPacked), s => s, s => s);

    /// <summary>無敵の理由の鍵。state = <c>player_state</c>が0でない、timer = <c>invincible_timer</c>が残っている、both = 両方。</summary>
    public const string ReasonState = "state";
    public const string ReasonTimer = "timer";
    public const string ReasonBoth = "both";

    /// <summary>理由の鍵を日本語にする。知らない鍵はそのまま返す。</summary>
    public static string ReasonLabel(string reason) =>
        ReasonJa.TryGetValue(reason, out var ja) ? ja : reason;

    private static double?[] Required(Window w, string name) =>
        w.Series(name) ?? throw new KeyNotFoundException("被弾窓に列がありません: " + name);

    /// <summary>tickごとに無敵か。2つの値のどちらかが読めないtickは<c>null</c>。</summary>
    /// <remarks>列がない被弾窓では例外を出す。<c>false</c>を返すと「無敵ではない」と区別できないため。</remarks>
    public static bool?[] Flags(Window w, int side)
    {
        var st = Required(w, "p" + side + "_player_state");
        var iv = Required(w, "p" + side + "_invincible_timer");
        var outv = new bool?[w.TickCount];
        for (int i = 0; i < outv.Length; i++)
        {
            var got = CanBeHit(i < st.Length ? st[i] : null, i < iv.Length ? iv[i] : null);
            outv[i] = got is null ? null : !got.Value;
        }
        return outv;
    }

    /// <summary>そのtickに被弾しうるか。どちらかの値が読めなければ<c>null</c>。</summary>
    /// <remarks>残機（<c>life_raw</c>）はゲームの条件に入っていない。</remarks>
    public static bool? CanBeHit(double? playerState, double? invincibleTimer)
    {
        if (playerState is null || invincibleTimer is null) return null;
        return (int)playerState.Value == AnalysisTables.PlayerStateNormal
               && (int)invincibleTimer.Value <= 0;
    }

    /// <summary>無敵が続いた区間。</summary>
    /// <remarks>理由が変わったtickと値が読めないtickで区間を分ける。被弾すると理由は「やられ → 点滅 → タイマーだけ」のように途中で変わる。</remarks>
    public static List<InvincibleSpan> Spans(Window w, int side)
    {
        var st = Required(w, "p" + side + "_player_state");
        var iv = Required(w, "p" + side + "_invincible_timer");
        var outv = new List<InvincibleSpan>();
        var flags = Flags(w, side);

        string? ReasonAt(int i)
        {
            if (flags[i] != true) return null;
            var a = i < st.Length ? st[i] : null;
            var b = i < iv.Length ? iv[i] : null;
            bool byState = a is not null && (int)a.Value != AnalysisTables.PlayerStateNormal;
            bool byTimer = b is not null && (int)b.Value > 0;
            if (byState && byTimer) return ReasonBoth;
            return byState ? ReasonState : ReasonTimer;
        }

        int start = -1; string? cur = null;
        for (int i = 0; i < flags.Length; i++)
        {
            var v = ReasonAt(i);
            if (v is null) { Flush(i); cur = null; continue; }
            if (cur is not null && string.Equals(cur, v, StringComparison.Ordinal)) continue;
            Flush(i);
            cur = v; start = i;
        }
        Flush(flags.Length);
        return outv;

        void Flush(int end)
        {
            if (cur is null || start < 0) return;
            outv.Add(new InvincibleSpan(start, end - start, cur, ReasonLabel(cur)));
            start = -1;
        }
    }

    /// <summary>自己検査の中身。<c>SelfTest.cs</c>が呼ぶ。</summary>
    public static IEnumerable<(string Label, Func<string?> Body)> SelfTestCases()
    {
        yield return ("無敵の理由の表が空でない（母数）", () =>
            ReasonJa.Count > 0 ? null : "0件。作成物を引けていない");
        yield return ("理由の鍵が3つとも表にある", () =>
            ReasonJa.ContainsKey(ReasonState) && ReasonJa.ContainsKey(ReasonTimer)
            && ReasonJa.ContainsKey(ReasonBoth) ? null : "鍵が足りない: " + string.Join(",", ReasonJa.Keys));
        yield return ("限界の注記が空でない", () =>
            !string.IsNullOrEmpty(LimitNote) ? null : "空。凡例で断れない");

        yield return ("無敵の列が無ければ例外にする", () =>
        {
            var w = WindowCut.Synth(4, new Dictionary<string, TickValue[]>(StringComparer.Ordinal));
            try { Flags(w, 1); }
            catch (KeyNotFoundException e) when (e.Message.Contains("p1_player_state", StringComparison.Ordinal))
            { return null; }
            return "例外にならない";
        });

        // 合成した値。実際の記録にない組み合わせも入れる
        yield return ("player_state 0かつtimer 0は被弾しうる", () =>
            CanBeHit(0, 0) == true ? null : "被弾しうるにならない");
        yield return ("timerが正なら被弾しない", () =>
            CanBeHit(0, 1) == false ? null : "無敵にならない");
        yield return ("timerが負でも被弾しうる（<= 0で書く理由）", () =>
            CanBeHit(0, -5) == true ? null : "負のtimerを無敵に倒している");
        yield return ("player_stateが0でなければ被弾しない", () =>
            CanBeHit(2, 0) == false ? null : "無敵にならない");
        yield return ("片方でも読めなければnull（falseに倒さない）", () =>
            CanBeHit(null, 0) is null && CanBeHit(0, null) is null ? null : "nullにならない");

        // 誤った実装（`timer > 0`だけを見る）を再現し、その答えが間違っていることを先に見る
        yield return ("否定: 誤った実装（timerだけ見る）なら『やられ中』を無敵と言えない", () =>
        {
            bool LegacyInvincible(double state, double timer) => timer > 0;      // 誤った条件の再現
            bool oldSays = LegacyInvincible(2, 0);
            bool newSays = CanBeHit(2, 0) == false;
            if (oldSays) return "誤った実装が落ちません（再現が間違っています。否定テストの意味がありません）";
            return newSays ? null : "本番の実装も『やられ中』を無敵と言えていない";
        });
        yield return ("否定: 誤った実装（timer >= 0）ならtimer=0 が無敵に化ける", () =>
        {
            bool LegacyInvincible(double timer) => timer >= 0;                    // 誤った条件の再現
            if (!LegacyInvincible(0)) return "誤った実装が落ちない（再現が間違っている）";
            return CanBeHit(0, 0) == true ? null : "本番の実装でもtimer=0 が無敵になっている";
        });
    }
}

/// <summary>無敵が続いた1つの区間。<c>Index</c>は始まりのtick（被弾窓の先頭が0）、<c>Frames</c>はtick数、<c>Reason</c>は理由の鍵、<c>Label</c>は画面に出す日本語。</summary>
public readonly record struct InvincibleSpan(int Index, int Frames, string Reason, string Label);
