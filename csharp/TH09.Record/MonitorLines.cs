namespace TH09.Record;

/// <summary>監視の子プロセス（<c>th09_drive --monitor</c>）が標準出力に出す行のうちアプリ本体が読み取るもの。</summary>
/// <remarks>
/// アプリ本体はゲームのメモリを読まない。ゲームが動いているかと記録中かはこの行から知る。
/// 書く側（<c>TH09.Drive</c>）と読む側（<c>TH09.Shell</c>）は互いに参照しないので両方が参照するこのプロジェクトに置く。
/// </remarks>
public static class MonitorLines
{
    /// <summary>ゲームが終了した。監視は終了せずに次の起動を待つ。</summary>
    public const string GameGone = "th09.exeが終了しました。次の起動を待機します。";

    /// <summary>tickフックを設定できないので記録できない。理由は次の行に出る。</summary>
    public const string HookFailed = "記録できません: tickフックを設定できません。詳細はログを確認してください。";

    /// <summary>別のバージョンのtickフックのDLLがゲームに読み込まれている。</summary>
    public const string HookOtherBuild =
        "記録できません: 花映塚に別のバージョンのDLLが読み込まれています。花映塚を終了して起動し直してください。";

    /// <summary>ゲームが管理者権限で動いている。</summary>
    public const string HookAccessDenied =
        "記録できません: 花映塚が管理者権限で起動しています。花映塚を通常の権限で起動し直してください。";

    /// <summary>ゲームを見つけたときの行の先頭。後ろにpidが続く。ゲームを起動し直したことがpidの違いで分かる。</summary>
    public const string GameFoundPrefix = "th09.exeを見つけました（pid=";

    /// <summary>ゲームを見つけたときの行の末尾。</summary>
    public const string GameFoundSuffix = "）。";

    /// <summary>マッチの記録を始めたときの行の先頭（<see cref="CaptureLoop"/>が出す）。後ろに<c>&lt;番号&gt; (遊び方 / モード 難易度 / キャラ)</c>が続く。</summary>
    public const string SessionOpenedPrefix = "再生を検出しました: session=";

    /// <summary>マッチを閉じたときの行の先頭。後ろにマッチの番号が続く。</summary>
    public const string SessionClosedPrefix = "session=";

    /// <summary>マッチを閉じたときの行の末尾。</summary>
    public const string SessionClosedSuffix = " を閉じました";

    /// <summary>前回の監視や走査が閉じずに終わったマッチを閉じたときの行の先頭（<see cref="StaleSessions"/>）。アプリ本体の上段には出さない。ログには残る。</summary>
    public const string StaleSessionsHead = "閉じられていなかったマッチ";

    /// <summary>前回の監視や走査が閉じずに終わったマッチを閉じたときの行。</summary>
    public static string StaleSessionsClosed(IReadOnlyList<long> sessionIds)
    {
        ArgumentNullException.ThrowIfNull(sessionIds);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return StaleSessionsHead + ": " + sessionIds.Count.ToString(inv) + "件を中断として閉じました（session="
               + string.Join(", ", sessionIds.Select(id => id.ToString(inv))) + "）";
    }

    /// <summary>ゲームを見つけたときの行。</summary>
    public static string GameFound(int pid) =>
        GameFoundPrefix + pid.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + GameFoundSuffix;

    /// <summary>マッチを閉じたときの行。</summary>
    public static string SessionClosed(long sessionId) =>
        SessionClosedPrefix
        + sessionId.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + SessionClosedSuffix;

    /// <summary>記録の始まりか終わりを知らせる行かを調べる。<c>true</c> = 始まった、<c>false</c> = 終わった、<c>null</c> = どちらでもない。</summary>
    /// <remarks>ゲームが終了した行も「終わった」とみなす。監視はそのとき必ずマッチを閉じるため。マッチを閉じた行が出なくても画面が記録中のまま残らない。</remarks>
    public static bool? SessionMark(string? line)
    {
        if (string.IsNullOrEmpty(line)) return null;
        if (line.StartsWith(SessionOpenedPrefix, StringComparison.Ordinal)) return true;
        if (line.StartsWith(SessionClosedPrefix, StringComparison.Ordinal)
            && line.EndsWith(SessionClosedSuffix, StringComparison.Ordinal)) return false;
        if (string.Equals(line, GameGone, StringComparison.Ordinal)) return false;
        return null;
    }

    /// <summary>アプリ本体の上段に出す行か。ゲームの発見と終了、記録の始まりと終わり、記録できない理由だけを出す。ほかの行はログタブで見られる。</summary>
    public static bool IsNotice(string? line) =>
        !string.IsNullOrEmpty(line)
        && (SessionMark(line) is not null
            || line.StartsWith(GameFoundPrefix, StringComparison.Ordinal)
            || line is HookFailed or HookOtherBuild or HookAccessDenied);

    /// <summary>アプリ本体が読み取る行の種類。</summary>
    public enum NoticeKind
    {
        GameFound,

        GameGone,

        SessionOpened,

        SessionClosed,

        HookFailed,

        HookOtherBuild,

        HookAccessDenied,
    }

    /// <summary>行から読み取った種類と番号。</summary>
    /// <param name="Number"><see cref="NoticeKind.GameFound"/>はpid、<see cref="NoticeKind.SessionOpened"/>と<see cref="NoticeKind.SessionClosed"/>はマッチの番号。ほかは0。</param>
    public readonly record struct Notice(NoticeKind Kind, long Number);

    /// <summary>行から種類と番号を読み取る。アプリ本体は種類と番号から表示言語の文を作る。</summary>
    /// <remarks><see cref="IsNotice"/>が<c>true</c>の行でも番号を読み取れないことがある。呼び出し元はその行をそのまま表示する。</remarks>
    /// <returns>読み取れたかどうか。</returns>
    public static bool TryParseNotice(string? line, out Notice notice)
    {
        notice = default;
        if (string.IsNullOrEmpty(line)) return false;
        if (string.Equals(line, GameGone, StringComparison.Ordinal))
        {
            notice = new Notice(NoticeKind.GameGone, 0);
            return true;
        }
        NoticeKind? hook = line switch
        {
            HookFailed => NoticeKind.HookFailed,
            HookOtherBuild => NoticeKind.HookOtherBuild,
            HookAccessDenied => NoticeKind.HookAccessDenied,
            _ => null,
        };
        if (hook is { } kind)
        {
            notice = new Notice(kind, 0);
            return true;
        }
        if (line.StartsWith(GameFoundPrefix, StringComparison.Ordinal)
            && line.EndsWith(GameFoundSuffix, StringComparison.Ordinal)
            && line.Length > GameFoundPrefix.Length + GameFoundSuffix.Length
            && long.TryParse(line[GameFoundPrefix.Length..^GameFoundSuffix.Length],
                             System.Globalization.NumberStyles.None,
                             System.Globalization.CultureInfo.InvariantCulture, out var pid))
        {
            notice = new Notice(NoticeKind.GameFound, pid);
            return true;
        }
        if (line.StartsWith(SessionOpenedPrefix, StringComparison.Ordinal))
        {
            var rest = line[SessionOpenedPrefix.Length..];
            var digits = 0;
            while (digits < rest.Length && rest[digits] is >= '0' and <= '9') digits++;
            if (digits > 0
                && long.TryParse(rest[..digits], System.Globalization.NumberStyles.None,
                                 System.Globalization.CultureInfo.InvariantCulture, out var opened))
            {
                notice = new Notice(NoticeKind.SessionOpened, opened);
                return true;
            }
            return false;
        }
        if (line.StartsWith(SessionClosedPrefix, StringComparison.Ordinal)
            && line.EndsWith(SessionClosedSuffix, StringComparison.Ordinal)
            && line.Length > SessionClosedPrefix.Length + SessionClosedSuffix.Length
            && long.TryParse(line[SessionClosedPrefix.Length..^SessionClosedSuffix.Length],
                             System.Globalization.NumberStyles.None,
                             System.Globalization.CultureInfo.InvariantCulture, out var closed))
        {
            notice = new Notice(NoticeKind.SessionClosed, closed);
            return true;
        }
        return false;
    }
}
