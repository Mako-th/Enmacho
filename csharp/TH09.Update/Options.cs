using System.Globalization;

namespace TH09.Update;

/// <summary>コマンドラインの引数。本体（Shell）が<c>TH09.Launch.DriveLauncher</c>を通して渡す。</summary>
/// <remarks>検査用の引数は配布版でも使えるが、ダウンロードを許すURLの制限（<see cref="Installer.IsAcceptedUrl"/>）と目録の署名の検証を外す引数はない。</remarks>
internal sealed class Options
{
    /// <summary>入れ替えるファイルが書き込めるようになるまで待つ秒数の上限。過ぎたら利用者に再試行するかを聞く。</summary>
    /// <remarks>本体のexeは実行中だと書き込めないので、本体の終了もこの時間の中で待つ。</remarks>
    public int LockWaitSeconds { get; private set; } = 30;

    /// <summary>入れ替え先のフォルダ。本体のexeがある場所。</summary>
    public string Dest { get; private set; } = "";

    /// <summary>ダウンロードするzipのURL。<see cref="ZipFile"/>とどちらか一方だけを指定する。</summary>
    public string? Url { get; private set; }

    /// <summary>ダウンロードの代わりに使うローカルのzip（検査用）。</summary>
    public string? ZipFile { get; private set; }

    /// <summary>ダウンロードする署名付きの目録のURL。<see cref="ManifestFile"/>とどちらか一方を必ず指定する。</summary>
    public string? ManifestUrl { get; private set; }

    /// <summary>ダウンロードの代わりに使うローカルの目録（検査用）。署名の検証はダウンロードした目録と同じ。</summary>
    public string? ManifestFile { get; private set; }

    /// <summary>本体のexeのファイル名。省略すると<see cref="Relaunch"/>のファイル名になる。</summary>
    public string ShellExe { get; private set; } = "";

    /// <summary>最後に開き直す本体のexeのパス。<c>null</c>なら開き直さない（検査用）。</summary>
    public string? Relaunch { get; private set; }

    /// <summary>ダイアログを出さずメッセージをコンソールだけに出す（検査用）。</summary>
    public bool NoDialog { get; private set; }

    /// <summary>更新せずに途中で止まった入れ替えを元に戻す。</summary>
    public bool Restore { get; private set; }

    public bool Help { get; private set; }

    /// <summary>引数を読む。</summary>
    /// <returns>読めなかった理由。読めたら<c>null</c>。</returns>
    public static string? TryParse(string[] args, out Options o)
    {
        o = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string? Next() => i + 1 < args.Length ? args[++i] : null;
            switch (a)
            {
                case "--help" or "-h" or "/?":
                    o.Help = true;
                    break;
                case "--restore":
                    o.Restore = true;
                    break;
                case "--no-dialog":
                    o.NoDialog = true;
                    break;
                case "--lock-wait-sec":
                    if (!TryInt(Next(), 0, out var lw)) return "--lock-wait-sec には0以上の整数が要ります";
                    o.LockWaitSeconds = lw;
                    break;
                case "--dest":
                    o.Dest = Next() ?? "";
                    if (o.Dest.Length == 0) return "--dest にフォルダが要ります";
                    break;
                case "--url":
                    o.Url = Next();
                    if (string.IsNullOrEmpty(o.Url)) return "--url にURLが要ります";
                    break;
                case "--zip-file":
                    o.ZipFile = Next();
                    if (string.IsNullOrEmpty(o.ZipFile)) return "--zip-file にファイルが要ります";
                    break;
                case "--manifest-url":
                    o.ManifestUrl = Next();
                    if (string.IsNullOrEmpty(o.ManifestUrl)) return "--manifest-url にURLが要ります";
                    break;
                case "--manifest-file":
                    o.ManifestFile = Next();
                    if (string.IsNullOrEmpty(o.ManifestFile)) return "--manifest-file にファイルが要ります";
                    break;
                case "--shell-exe":
                    o.ShellExe = Next() ?? "";
                    if (o.ShellExe.Length == 0) return "--shell-exe にファイル名が要ります";
                    break;
                case "--relaunch":
                    o.Relaunch = Next();
                    if (string.IsNullOrEmpty(o.Relaunch)) return "--relaunch にexeのパスが要ります";
                    break;
                default:
                    return "知らない引数です: " + a;
            }
        }

        if (o.Help) return null;
        if (o.Dest.Length == 0) return "--dest が要ります";
        if (o.Restore)
        {
            if (o.Url is not null || o.ZipFile is not null || o.ManifestUrl is not null || o.ManifestFile is not null)
                return "--restore には、zipと目録を指定できません";
        }
        else if ((o.Url is null) == (o.ZipFile is null)) return "--url と --zip-file は、どちらか1つだけ指定してください";
        // 目録がないと配布物を検証できないので必須にする
        else if ((o.ManifestUrl is null) == (o.ManifestFile is null)) return "--manifest-url と --manifest-file は、どちらか1つだけ指定してください";
        if (o.ShellExe.Length == 0 && o.Relaunch is not null) o.ShellExe = Path.GetFileName(o.Relaunch);
        if (o.ShellExe.Length == 0) return "--shell-exe（または --relaunch）が要ります";
        return null;
    }

    private static bool TryInt(string? s, int min, out int v)
        => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) && v >= min;
}
