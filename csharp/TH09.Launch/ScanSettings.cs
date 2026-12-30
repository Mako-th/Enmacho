using System.Globalization;

namespace TH09.Launch;

/// <summary>どのリプレイを走査し、前の記録をどうするか（<c>--run</c>）。「リプレイの登録のみ」は<see cref="LaunchKind.ImportOnly"/>で起動する。</summary>
public enum ScanRun
{
    /// <summary>追加走査。まだ走査していないリプレイだけを走査する。</summary>
    AddNew,

    /// <summary>再走査。走査済みのリプレイも走査し直して上書きする。</summary>
    Rescan,

    /// <summary>走査の結果をすべて消してから走査する。リプレイの登録は残す。</summary>
    ResetScans,

    /// <summary>新規走査。本体DBを作り直してリプレイの登録からやり直す。実際のプレイの記録も消える。</summary>
    ResetAll,
}

/// <summary>走査する順番（<c>--order</c>）。</summary>
public enum ScanOrder
{
    /// <summary>登録の番号の順。何度実行しても同じ順になる。</summary>
    Id,

    /// <summary>ファイルの小さい順。短いリプレイから走査する。</summary>
    Size,

    /// <summary>更新日時の古い順。</summary>
    Mtime,
}

/// <summary>走査するゲームモード（<c>--mode</c>）。値は本体DBの<c>game_mode</c>と同じ。</summary>
/// <remarks>このプロジェクトはほかのプロジェクトを参照しないので値をコピーしている。</remarks>
public enum ScanMode
{
    Story = 0,

    Extra = 1,

    Match = 2,
}

/// <summary>走査するMatchの対戦区分（<c>--match-kind</c>）。名前は1P対2Pの順。</summary>
/// <remarks>値はゲームのメニューの選択値（<c>0x004A7EA4</c>）と同じ。<c>TH09.Rules.MatchSides</c>とそろえる。区分が分からないリプレイを選ぶ値はない。</remarks>
public enum ScanMatchKind
{
    HumanVsHuman = 0,

    HumanVsCpu = 1,

    CpuVsHuman = 2,

    CpuVsCpu = 3,
}

/// <summary>被弾窓を取るかを別々に決められる遊び方（<c>--hit-window-scopes</c>）。</summary>
/// <remarks>
/// 並びは<c>TH09.Settings.CaptureScope.All</c>とそろえる。画面が同じ位置の名前を使うため。
/// ネット対戦かローカル2Pかを決められなかったリプレイ（<c>unknown</c>）は設定できる項目がないので入れていない。
/// </remarks>
public enum ScanScope
{
    /// <summary>Adonisのネット対戦。</summary>
    Net,

    /// <summary>HiganRToolのネット対戦。</summary>
    Higan,

    /// <summary>同じPCでの人対人。</summary>
    Local,

    /// <summary>MatchのCPU戦。</summary>
    Cpu,

    Story,

    Extra,
}

/// <summary><c>th09_drive</c>に渡すオプションの文字。</summary>
/// <remarks>Driveの定数を参照できないのでコピーしている。Driveの<c>ScanCommand.Parse</c>が受け取る文字とそろえる。</remarks>
internal static class DriveFlags
{
    // 最初の引数。Program.csがこれで動作を選ぶ
    internal const string Monitor = "--monitor";
    internal const string Watch = "--watch";
    internal const string Scan = "--scan";

    // ここからは--scanのオプション
    internal const string RestoreSlots = "--restore-slots";
    internal const string Run = "--run";
    internal const string Batch = "--batch";
    internal const string DryRun = "--dry-run";
    internal const string Mode = "--mode";
    internal const string Difficulty = "--difficulty";
    // Matchのリプレイだけを絞り込む
    internal const string MatchKind = "--match-kind";
    internal const string Chars = "--chars";
    internal const string Own = "--own";
    internal const string MinStages = "--min-stages";
    internal const string Dir = "--dir";
    internal const string NoRecurse = "--no-recurse";
    internal const string Order = "--order";
    internal const string Max = "--max";
    internal const string MaxMinutes = "--max-minutes";
    internal const string MinRecordVersion = "--min-record-version";
    // 外部ツールのリプレイも対象にする。付けなければ対象から外れる
    internal const string IncludeHigan = "--include-higan";
    internal const string IncludeThprac = "--include-thprac";
    // 外部ツールのリプレイのうち、修復していない古いHiganRToolのリプレイだけを外す
    internal const string SkipUnrepairedHigan = "--skip-unrepaired-higan";
    internal const string NoDraw = "--no-draw";
    internal const string Fps = "--fps";
    internal const string SaveDataBackup = "--save-data-backup";
    internal const string NoBackup = "--no-backup";
    internal const string DropOldBackups = "--drop-old-backups";
    internal const string KeepOldBackups = "--keep-old-backups";
    // 空き容量が足りないときに前の回のバックアップを先に消す
    internal const string DropOldBackupsFirst = "--drop-old-backups-first";
    // 新規走査でLayer 0を入れ替えた後に古いLayer 0を消す。元に戻せないので設定には置かず、ToArgumentsが新規走査のときだけ付ける。DriveのLayer0Swap.DropOldFlagとそろえる
    internal const string DropOldLayer0 = "--drop-old-layer0";

    // 停止の合図に使う名前付きイベントの名前。DriveLauncherが起動のたびに作る
    internal const string StopEvent = "--stop-event";

    // 被弾窓。付けた項目はその回の走査だけ設定ファイルの値の代わりに使われる
    internal const string HitWindows = "--hit-windows";
    internal const string HitWindowBefore = "--hit-window-before";
    internal const string HitWindowAfter = "--hit-window-after";
    internal const string HitWindowQuick = "--hit-window-quick";
    internal const string HitWindowScopes = "--hit-window-scopes";

    // オンとオフの値。「オフにする」と「設定のまま」を区別できるように、値のないオプションにはしない
    internal const string On = "on";
    internal const string Off = "off";

    // --hit-window-scopesの値
    internal const string ScopeNet = "net";
    internal const string ScopeHigan = "higan";
    internal const string ScopeLocal = "local";
    internal const string ScopeCpu = "cpu";
    internal const string ScopeStory = "story";
    internal const string ScopeExtra = "extra";

    // --match-kindの値。DriveのScanTargets.MatchKindWordsとそろえる
    internal const string MatchHumanVsHuman = "human-vs-human";
    internal const string MatchHumanVsCpu = "human-vs-cpu";
    internal const string MatchCpuVsHuman = "cpu-vs-human";
    internal const string MatchCpuVsCpu = "cpu-vs-cpu";

    // --runの値
    internal const string RunAddNew = "new";
    internal const string RunRescan = "rescan";
    internal const string RunResetScans = "reset-scans";
    internal const string RunResetAll = "reset-all";
    internal const string RunImportOnly = "import-only";

    // --orderの値
    internal const string OrderId = "id";
    internal const string OrderSize = "size";
    internal const string OrderMtime = "mtime";
}

/// <summary><see cref="LaunchKind.Scan"/>で起動するときの走査の設定。</summary>
/// <remarks>
/// 引数の文字は<see cref="ToArguments"/>が作る。項目を列挙型・数・真偽にして、画面の入力欄から知らないオプションが入らないようにしている。文字列の<see cref="Directories"/>は<see cref="Validate"/>が「-」で始まるものを断る。
/// 次のオプションは設定に置かない。
/// <c>--stamp-layer0</c>: 走査をせずにLayer 0に印を付けて終わる
/// <c>--drop-old-layer0</c>: 元に戻せない
/// <c>--single</c>と<c>--auto</c>: 1本だけ走査する。画面からは一括の走査だけを使う
/// </remarks>
public sealed record ScanSettings
{
    public static ScanSettings Default { get; } = new();

    public ScanRun Run { get; init; } = ScanRun.AddNew;

    /// <summary>対象のゲームモード。空なら絞り込まない。</summary>
    public IReadOnlyList<ScanMode> Modes { get; init; } = [];

    /// <summary>対象の難易度の番号。空なら絞り込まない。</summary>
    public IReadOnlyList<int> Difficulties { get; init; } = [];

    /// <summary>対象のMatchの対戦区分。空なら絞り込まない。StoryとExtraのリプレイはこの設定では外れない。</summary>
    public IReadOnlyList<ScanMatchKind> MatchKinds { get; init; } = [];

    /// <summary>対象のキャラの番号。1Pか2Pのどちらかが当てはまればよい。空なら絞り込まない。</summary>
    public IReadOnlyList<int> Characters { get; init; } = [];

    /// <summary>自分のリプレイだけを対象にする。</summary>
    public bool OwnOnly { get; init; }

    /// <summary>対象にするリプレイのステージ数の下限。0なら絞り込まない。</summary>
    public int MinStages { get; init; }

    /// <summary>このフォルダのリプレイだけを対象にする。空なら絞り込まない。</summary>
    public IReadOnlyList<string> Directories { get; init; } = [];

    /// <summary><see cref="Directories"/>のサブフォルダを対象にしない。</summary>
    public bool NoRecurse { get; init; }

    public ScanOrder Order { get; init; } = ScanOrder.Id;

    /// <summary>走査する本数の上限。<c>null</c>なら上限なし。</summary>
    public int? MaxCount { get; init; }

    /// <summary>走査にかける時間の上限（分）。<c>null</c>なら上限なし。</summary>
    public double? MaxMinutes { get; init; }

    /// <summary>Layer 0の記録のバージョンがこの値以上のリプレイは走査しない。</summary>
    public int? MinRecordVersion { get; init; }

    /// <summary>HiganRToolのリプレイも対象にする。アプリの設定の<c>scan_include_higan</c>を入れる。</summary>
    public bool IncludeHigan { get; init; }

    /// <summary>thpracのリプレイも対象にする。アプリの設定の<c>scan_include_thprac</c>を入れる。</summary>
    public bool IncludeThprac { get; init; }

    /// <summary>HiganRTool v1.0.0以前で保存した未修復のリプレイを対象から外す。<c>null</c>なら設定ファイルの値を使う。</summary>
    public bool? SkipUnrepairedHigan { get; init; }

    /// <summary>走査中にゲームの音と描画を止める。<c>null</c>なら設定ファイルの値を使う。</summary>
    public bool? NoDraw { get; init; }

    /// <summary>走査の速さの上限（fps）。0は上限なし。<c>null</c>なら設定ファイルの値を使う。</summary>
    public int? Fps { get; init; }

    /// <summary><see cref="Fps"/>に指定できる最小の値。<c>ConfigStore.ScanFpsMin</c>とそろえる。</summary>
    public const int FpsMin = 60;

    /// <summary>走査の前後でセーブデータをバックアップして比べる。<c>null</c>なら設定ファイルの値を使う。</summary>
    public bool? SaveDataBackup { get; init; }

    /// <summary>走査の前にバックアップを取る。</summary>
    public bool Backup { get; init; } = true;

    /// <summary>設定に関係なく、バックアップを取った後に前の回のバックアップを消す。新しいバックアップが極端に小さくても消す。</summary>
    public bool DropOldBackups { get; init; }

    /// <summary>設定に関係なく、前の回のバックアップを残す。<see cref="DropOldBackups"/>と両方ともオフなら設定の<c>backup_keep_one</c>で決まる。</summary>
    public bool KeepOldBackups { get; init; }

    /// <summary>空き容量が足りないときに、前の回のバックアップを先に消してから取る。</summary>
    /// <remarks>保存する設定ではない。空き容量が足りずに走査が止まった後のダイアログで「はい」を押したときだけ、直前の設定にこれを足して起動し直す。</remarks>
    public bool DropOldBackupsFirst { get; init; }

    /// <summary>走査せずに対象・順番・かかる時間の見積もり・ファイル操作の予定だけを出す。</summary>
    public bool DryRun { get; init; }

    /// <summary>被弾窓を取るか。<c>null</c>なら設定ファイルの値を使う。</summary>
    /// <remarks>この項目から<see cref="HitWindowScopes"/>までの5つは指定するとその回の走査だけ設定ファイルの値の代わりに使われる。設定ファイルは書き換わらない。</remarks>
    public bool? HitWindows { get; init; }

    /// <summary>被弾の前を何tick取るか。記録が有効（VALID）なtickだけを数える。範囲外ならDriveが範囲内に直す。</summary>
    public int? HitWindowBefore { get; init; }

    /// <summary>被弾の後を何tick取るか。数え方は<see cref="HitWindowBefore"/>と同じ。</summary>
    public int? HitWindowAfter { get; init; }

    /// <summary>クイックカードアタックも被弾窓の起点にするか。</summary>
    public bool? HitWindowQuick { get; init; }

    /// <summary>遊び方ごとに被弾窓を取るか。入っていない遊び方は設定ファイルの値を使う。</summary>
    /// <remarks>入れた遊び方は設定ファイルの値を上書きする。走査のウィンドウは「設定と同じ」を外したときに6つ全部を入れる。</remarks>
    public IReadOnlyDictionary<ScanScope, bool>? HitWindowScopes { get; init; }

    /// <summary>範囲外の値や使えないフォルダがあれば例外を出す。既定値には直さない。</summary>
    /// <exception cref="ArgumentException">範囲外の値か、使えないフォルダがある。</exception>
    internal void Validate()
    {
        // 定義にない値を先に断る。引数を組み立てる途中で例外になると理由が分かりにくい
        if (!Enum.IsDefined(Run)) throw new ArgumentException("走り方の選択が範囲の外です: " + (int)Run);
        if (!Enum.IsDefined(Order)) throw new ArgumentException("処理順の選択が範囲の外です: " + (int)Order);
        foreach (ScanMode mode in Modes)
        {
            if (!Enum.IsDefined(mode))
                throw new ArgumentException("モードの選択が範囲の外です: " + (int)mode);
        }
        foreach (ScanMatchKind kind in MatchKinds)
        {
            if (!Enum.IsDefined(kind))
                throw new ArgumentException("対戦区分の選択が範囲の外です: " + (int)kind);
        }

        if (MinStages < 0) throw new ArgumentException("最小ステージ数は0以上です: " + MinStages);
        if (MaxCount is int max && max <= 0)
            throw new ArgumentException("対象の上限本数は1以上です: " + max);
        if (MinRecordVersion is int version && version < 0)
            throw new ArgumentException("Layer 0のバージョンは0以上です: " + version);
        if (MaxMinutes is double minutes && !(minutes > 0 && double.IsFinite(minutes)))
            throw new ArgumentException("総時間の上限は0より大きい数です: "
                                        + minutes.ToString("R", CultureInfo.InvariantCulture));

        foreach (int id in Difficulties)
        {
            if (id < 0) throw new ArgumentException("難易度の添字は0以上です: " + id);
        }
        foreach (int id in Characters)
        {
            if (id < 0) throw new ArgumentException("キャラの添字は0以上です: " + id);
        }
        if (Fps is int fps && fps != 0 && fps < FpsMin)
            throw new ArgumentException("走査の速さの上限は0か" + FpsMin + "以上です: " + fps);
        // 子も断る組み合わせ。起動してからではなく先に断る
        if (KeepOldBackups && (DropOldBackups || DropOldBackupsFirst))
            throw new ArgumentException("前回のバックアップを残す指定と消す指定は一緒に使えません。");
        // 0以下は入力の間違いなので断る。大きすぎる値や小さすぎる値はDriveのHitWindowLengths.Clampが範囲内に直す
        if (HitWindowBefore is int before && before <= 0)
            throw new ArgumentException("被弾窓の前は1以上です: " + before);
        if (HitWindowAfter is int after && after <= 0)
            throw new ArgumentException("被弾窓の後は1以上です: " + after);
        if (HitWindowScopes is { } scopes)
        {
            foreach (ScanScope scope in scopes.Keys)
            {
                if (!Enum.IsDefined(scope))
                    throw new ArgumentException("遊び方の選択が範囲の外です: " + (int)scope);
            }
        }
        foreach (string dir in Directories) ValidateDirectory(dir);
    }

    /// <summary>フォルダに使えない文字があれば例外を出す。</summary>
    /// <remarks>
    /// 「-」で始まるもの: 子が別のオプションとして読んでしまう
    /// 空白だけのもの: 子が<c>--dir</c>の値がないときと区別できない
    /// 制御文字: 改行などでログの行が分かれてしまう
    /// </remarks>
    private static void ValidateDirectory(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir))
            throw new ArgumentException("フォルダが空です。");
        if (dir.StartsWith('-'))
            throw new ArgumentException("フォルダの指定がオプションになっています: " + dir);
        foreach (char c in dir)
        {
            if (char.IsControl(c))
                throw new ArgumentException("フォルダに制御文字が入っています: " + dir);
        }
    }

    /// <summary><c>--scan</c>の後ろに付ける引数を組み立てる。</summary>
    /// <remarks>
    /// <c>--batch</c>（一括の走査）は<c>--dry-run</c>のときも付ける。子は<c>--dry-run</c>を先に見るので走査は始まらない。予定と本番の引数の違いを<c>--dry-run</c>だけにして、見せた予定と違う条件で走査しないようにする。
    /// 絞り込みは指定があるものだけ付ける。空の値を付けると、絞り込んだのに働いていない場合と見分けられない。
    /// <c>--order</c>は既定値でも付ける。ログに残る引数から順番が分かるようにするため。
    /// </remarks>
    internal IReadOnlyList<string> ToArguments()
    {
        List<string> argv = [DriveFlags.Run, RunName(Run), DriveFlags.Batch];
        if (DryRun) argv.Add(DriveFlags.DryRun);
        if (Modes.Count > 0)
        {
            argv.Add(DriveFlags.Mode);
            argv.Add(string.Join(",", Modes.Select(m => Num((int)m))));
        }
        if (Difficulties.Count > 0)
        {
            argv.Add(DriveFlags.Difficulty);
            argv.Add(Join(Difficulties));
        }
        // 番号でも通るが、ログを読む人に分かるように名前で渡す。選んだ順ではなく定義の順に並べて、同じ設定なら同じ引数にする
        if (MatchKinds.Count > 0)
        {
            var picked = Enum.GetValues<ScanMatchKind>().Where(MatchKinds.Contains);
            argv.Add(DriveFlags.MatchKind);
            argv.Add(string.Join(",", picked.Select(MatchKindName)));
        }
        if (Characters.Count > 0)
        {
            argv.Add(DriveFlags.Chars);
            argv.Add(Join(Characters));
        }
        if (OwnOnly) argv.Add(DriveFlags.Own);
        if (MinStages > 0)
        {
            argv.Add(DriveFlags.MinStages);
            argv.Add(Num(MinStages));
        }
        argv.AddRange(DirectoryArguments());
        argv.Add(DriveFlags.Order);
        argv.Add(OrderName(Order));
        if (MaxCount is int max)
        {
            argv.Add(DriveFlags.Max);
            argv.Add(Num(max));
        }
        if (MaxMinutes is double minutes)
        {
            argv.Add(DriveFlags.MaxMinutes);
            argv.Add(minutes.ToString("R", CultureInfo.InvariantCulture));
        }
        if (MinRecordVersion is int version)
        {
            argv.Add(DriveFlags.MinRecordVersion);
            argv.Add(Num(version));
        }
        if (IncludeHigan) argv.Add(DriveFlags.IncludeHigan);
        if (IncludeThprac) argv.Add(DriveFlags.IncludeThprac);
        if (SkipUnrepairedHigan is bool skip)
        {
            argv.Add(DriveFlags.SkipUnrepairedHigan);
            argv.Add(OnOff(skip));
        }
        if (NoDraw is bool noDraw)
        {
            argv.Add(DriveFlags.NoDraw);
            argv.Add(OnOff(noDraw));
        }
        if (Fps is int fps)
        {
            argv.Add(DriveFlags.Fps);
            argv.Add(Num(fps));
        }
        if (SaveDataBackup is bool saveData)
        {
            argv.Add(DriveFlags.SaveDataBackup);
            argv.Add(OnOff(saveData));
        }
        if (!Backup) argv.Add(DriveFlags.NoBackup);
        if (DropOldBackups) argv.Add(DriveFlags.DropOldBackups);
        if (KeepOldBackups) argv.Add(DriveFlags.KeepOldBackups);
        if (DropOldBackupsFirst) argv.Add(DriveFlags.DropOldBackupsFirst);
        // Layer 0を入れ替えるのは新規走査だけ。古いLayer 0は入れ替えが終わった後に消えるので走査が途中で終わった回は残る
        if (Run == ScanRun.ResetAll) argv.Add(DriveFlags.DropOldLayer0);
        if (HitWindows is bool windows)
        {
            argv.Add(DriveFlags.HitWindows);
            argv.Add(OnOff(windows));
        }
        if (HitWindowBefore is int before)
        {
            argv.Add(DriveFlags.HitWindowBefore);
            argv.Add(Num(before));
        }
        if (HitWindowAfter is int after)
        {
            argv.Add(DriveFlags.HitWindowAfter);
            argv.Add(Num(after));
        }
        if (HitWindowQuick is bool quick)
        {
            argv.Add(DriveFlags.HitWindowQuick);
            argv.Add(OnOff(quick));
        }
        // 定義の順に並べて、同じ設定なら同じ引数にする
        if (HitWindowScopes is { Count: > 0 } scopes)
        {
            var pairs = Enum.GetValues<ScanScope>()
                            .Where(scopes.ContainsKey)
                            .Select(s => ScopeName(s) + "=" + OnOff(scopes[s]));
            argv.Add(DriveFlags.HitWindowScopes);
            argv.Add(string.Join(",", pairs));
        }
        return argv;
    }

    /// <summary>対象のフォルダの引数を組み立てる。<see cref="LaunchKind.ImportOnly"/>ではこの引数だけを使う。</summary>
    internal IReadOnlyList<string> DirectoryArguments()
    {
        List<string> argv = [];
        foreach (string dir in Directories)
        {
            argv.Add(DriveFlags.Dir);
            argv.Add(dir);
        }
        if (NoRecurse) argv.Add(DriveFlags.NoRecurse);
        return argv;
    }

    internal static string OnOff(bool value) => value ? DriveFlags.On : DriveFlags.Off;

    internal static string MatchKindName(ScanMatchKind kind) => kind switch
    {
        ScanMatchKind.HumanVsHuman => DriveFlags.MatchHumanVsHuman,
        ScanMatchKind.HumanVsCpu => DriveFlags.MatchHumanVsCpu,
        ScanMatchKind.CpuVsHuman => DriveFlags.MatchCpuVsHuman,
        ScanMatchKind.CpuVsCpu => DriveFlags.MatchCpuVsCpu,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    internal static string ScopeName(ScanScope scope) => scope switch
    {
        ScanScope.Net => DriveFlags.ScopeNet,
        ScanScope.Higan => DriveFlags.ScopeHigan,
        ScanScope.Local => DriveFlags.ScopeLocal,
        ScanScope.Cpu => DriveFlags.ScopeCpu,
        ScanScope.Story => DriveFlags.ScopeStory,
        ScanScope.Extra => DriveFlags.ScopeExtra,
        _ => throw new ArgumentOutOfRangeException(nameof(scope)),
    };

    internal static string RunName(ScanRun run) => run switch
    {
        ScanRun.AddNew => DriveFlags.RunAddNew,
        ScanRun.Rescan => DriveFlags.RunRescan,
        ScanRun.ResetScans => DriveFlags.RunResetScans,
        ScanRun.ResetAll => DriveFlags.RunResetAll,
        _ => throw new ArgumentOutOfRangeException(nameof(run)),
    };

    internal static string OrderName(ScanOrder order) => order switch
    {
        ScanOrder.Id => DriveFlags.OrderId,
        ScanOrder.Size => DriveFlags.OrderSize,
        ScanOrder.Mtime => DriveFlags.OrderMtime,
        _ => throw new ArgumentOutOfRangeException(nameof(order)),
    };

    private static string Join(IReadOnlyList<int> ids) => string.Join(",", ids.Select(Num));

    private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);
}
