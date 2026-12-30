using System.Globalization;
using System.Text;
using TH09.Record.Generated;

namespace TH09.Settings;

/// <summary>設定を読んだときに書いてある値をそのまま使えなかったことの記録1件。</summary>
/// <remarks>設定したのに反映されていないことに利用者が気付けるように、既定値や丸めた値に変えたら必ず残す。</remarks>
/// <param name="Key">鍵の名前。<c>hit_window_scopes.net</c>のように点でつないだ鍵もある。</param>
/// <param name="Kind">理由の分類。<see cref="ConfigStore.NoteMissing"/>など<c>ConfigStore.Note…</c>の6つの定数のどれか。画面に出すかどうかはこの値で決める。</param>
/// <param name="Text">日本語の1行。英語の画面ではこの文を訳さずに<see cref="Form"/>と<see cref="Used"/>と<see cref="Alt"/>から文を組み直す（<c>TH09.Shell</c>の<c>SettingNoteText</c>）。</param>
public sealed record SettingNote(string Key, string Kind, string Text)
{
    /// <summary>文の形（<see cref="NoteForm"/>の定数）。同じ<see cref="Kind"/>でも文が違うことがあるので分けて持つ。<c>null</c>なら英語の画面にも日本語の文を出す。</summary>
    public string? Form { get; init; }

    /// <summary>文に入れる値。何が入るかは<see cref="NoteForm"/>の定数ごとに違う。「無制限」のような日本語の言い方のこともあり、英語の画面はそれを訳の表で置き換える。</summary>
    public string? Used { get; init; }

    /// <summary>文に入れる2つ目の値（範囲外だった元の値、または書ける値の一覧）。</summary>
    public string? Alt { get; init; }
}

/// <summary><see cref="SettingNote.Form"/>に入る値。英語の画面はこれで文の形を選ぶ。</summary>
public static class NoteForm
{
    /// <summary>設定ファイルが壊れていて読めない。<c>Used</c> = パス。</summary>
    public const string ConfigBroken = "config-broken";

    /// <summary>設定ファイルがまだない。<c>Used</c> = パス。</summary>
    public const string ConfigAbsent = "config-absent";

    /// <summary>鍵が書かれていないので既定値を使う。<c>Used</c> = 既定値の表示。</summary>
    public const string DefaultUsed = "default-used";

    /// <summary>遊び方の鍵が書かれていないので被弾窓を取る。<c>Used</c> = 遊び方の名前（<c>net</c>など）。</summary>
    public const string ScopeMissing = "scope-missing";

    /// <summary>数として読めないので別の値にした。<c>Used</c> = 使った値。</summary>
    public const string NotNumberUsed = "not-number-used";

    /// <summary>真偽として読めないので別の値にした。<c>Used</c> = 使った値（ON / OFF）。</summary>
    public const string NotBoolUsed = "not-bool-used";

    /// <summary>鍵や行の形が違うので読み飛ばした。</summary>
    public const string NotObjectSkipped = "not-object-skipped";

    /// <summary>数でないので読み飛ばした。</summary>
    public const string NotNumberSkipped = "not-number-skipped";

    /// <summary><c>[excluded_replays]</c>の行の形が違うので読み飛ばした。</summary>
    public const string ExcludedNeedsSha = "excluded-needs-sha";

    /// <summary>0未満なので0にした。<c>Alt</c> = 元の値。</summary>
    public const string BelowZero = "below-zero";

    /// <summary>範囲外なので丸めた。<c>Alt</c> = 元の値、<c>Used</c> = 丸めた後の値。</summary>
    public const string OutOfRange = "out-of-range";

    /// <summary>決まった値のどれでもないので既定値にした。<c>Alt</c> = 書ける値の一覧（<c> / </c>区切り）、<c>Used</c> = 既定値。</summary>
    public const string WordSet = "word-set";

    /// <summary>クリアボーナスがMatchに書いてあったので読み飛ばした。</summary>
    public const string ClearBonusMatch = "clear-bonus-match";

    /// <summary>クリアボーナスがラウンドの行に書いてあったので読み飛ばした。</summary>
    public const string ClearBonusRoundRow = "clear-bonus-round-row";
}

/// <summary>統計タブの1つの節の並び。節は段（面やマッチなど）とカードか列かの組み合わせ（<c>play.cards</c> / <c>stage.cols</c>など）。</summary>
/// <remarks>節の名前の意味は<c>TH09.Shell</c>の<c>StatsLayout</c>が決める。この型は文字列のまま保持する。</remarks>
/// <param name="Items">並びなら項目の名前と区切り。隠す列の設定なら隠す項目の名前。</param>
public sealed record StatsOrderSection(string Name, IReadOnlyList<string> Items);

/// <summary>統計タブの1ページ分の並び。</summary>
/// <param name="Name">ページの名前（<c>story</c> / <c>cpu</c> / <c>net</c> / <c>higan</c> / <c>local</c>）。</param>
public sealed record StatsOrderPage(string Name, IReadOnlyList<StatsOrderSection> Sections);

/// <summary>統計タブの列の並びか隠す列の設定（<c>stats_column_order</c> / <c>stats_hidden_columns</c>）。</summary>
/// <remarks>
/// 同じページでも段によって出る項目が違うので、並びはページと節の組ごとに持つ。
/// 辞書ではなく一覧にしたのは読んだ順のまま書き戻すため。<c>Dictionary</c>は列挙の順が決まっていないので、保存するだけで<c>EnmaCho.ini</c>に差分が出ることがある。
/// </remarks>
/// <param name="Pages">設定に書かれていたページ。空なら既定の並びを使う。列が0本という意味ではない。</param>
public sealed record StatsOrderMap(IReadOnlyList<StatsOrderPage> Pages)
{
    public static readonly StatsOrderMap Empty = new([]);

    /// <summary>項目が1つも書かれていないかどうか。ページや節だけがあって中身が空のときも<c>true</c>。</summary>
    public bool IsEmpty
    {
        get
        {
            foreach (var page in Pages)
            {
                foreach (var section in page.Sections)
                {
                    if (section.Items.Count > 0) return false;
                }
            }
            return true;
        }
    }

    /// <summary>指定したページと節の並び。書かれていなければ空。</summary>
    public IReadOnlyList<string> Of(string page, string section)
    {
        foreach (var p in Pages)
        {
            if (!string.Equals(p.Name, page, StringComparison.Ordinal)) continue;
            foreach (var s in p.Sections)
            {
                if (string.Equals(s.Name, section, StringComparison.Ordinal)) return s.Items;
            }
        }
        return [];
    }

    /// <summary>1つの節を差し替えたコピーを返す。その節がなければ末尾に足す。ほかのページと節は順も変えない。</summary>
    public StatsOrderMap With(string page, string section, IReadOnlyList<string> items)
    {
        var pages = new List<StatsOrderPage>(Pages.Count + 1);
        var donePage = false;
        foreach (var p in Pages)
        {
            if (!string.Equals(p.Name, page, StringComparison.Ordinal)) { pages.Add(p); continue; }
            donePage = true;
            var sections = new List<StatsOrderSection>(p.Sections.Count + 1);
            var doneSection = false;
            foreach (var s in p.Sections)
            {
                if (string.Equals(s.Name, section, StringComparison.Ordinal))
                {
                    sections.Add(new StatsOrderSection(section, items));
                    doneSection = true;
                }
                else sections.Add(s);
            }
            if (!doneSection) sections.Add(new StatsOrderSection(section, items));
            pages.Add(new StatsOrderPage(p.Name, sections));
        }
        if (!donePage) pages.Add(new StatsOrderPage(page, [new StatsOrderSection(section, items)]));
        return new StatsOrderMap(pages);
    }

    public IEnumerable<(string Page, string Section, IReadOnlyList<string> Items)> All()
    {
        foreach (var p in Pages)
        {
            foreach (var s in p.Sections) yield return (p.Name, s.Name, s.Items);
        }
    }
}

/// <summary>設定画面と走査のウィンドウで変える<c>EnmaCho.ini</c>の値。</summary>
/// <remarks>
/// <c>EnmaCho.ini</c>の鍵の全部ではない。本体DBやLayer 0の置き場所の鍵は<see cref="Paths"/>が読む。
/// 鍵の名前と既定値とその理由は<see cref="ConfigStore"/>の定数にある。
/// 保存するときは変えない値も読んだときの値のまま渡す。末尾の省略できる引数を省くと、利用者の設定が既定値で上書きされる。
/// </remarks>
/// <param name="RecordReplayPlayback">ゲームで再生したリプレイも記録するか。</param>
/// <param name="HistoryRetentionAborted">中断したプレイとリプレイの履歴を何件残すか（0 = 無制限）。</param>
/// <param name="HistoryRetentionCompleted">最後まで終えたプレイの履歴を何件残すか（0 = 無制限）。</param>
/// <param name="HitWindows">被弾窓を取るか。</param>
/// <param name="HitWindowBefore">被弾の前を何フレーム取るか。被弾した側の盤面が進んだフレームだけを数える（<see cref="HitWindowLengths"/>）。範囲に丸めた後の値。</param>
/// <param name="HitWindowAfter">被弾の後を何フレーム取るか。数え方は<paramref name="HitWindowBefore"/>と同じ。</param>
/// <param name="HitWindowScopes">遊び方ごとに被弾窓を取るか。<see cref="CaptureScope.All"/>の6つの鍵が必ずそろっている。</param>
/// <param name="HitWindowQuick">被弾だけでなくクイックカードアタックの前後も被弾窓として取るか。</param>
/// <param name="AutoMonitorOnGame">ゲームの起動と終了に合わせて監視を自動で開始・停止するか。</param>
/// <param name="WatchReplaysWithMonitor">監視が始まったらリプレイの保存監視も始めるか。監視が止まったときはこの設定に関係なく保存監視も止まる。</param>
/// <param name="BackupKeepOne">走査のバックアップを最新の1つだけ残すか。</param>
/// <param name="StatsHiddenItems">統計タブで隠す項目の名前。</param>
/// <param name="StatsColumnOrder">統計の要約カードと内訳表の並び。</param>
/// <param name="StatsHiddenColumns">統計の要約カードと内訳表で隠す列。空なら全部出す。</param>
/// <param name="StreamPanelHiddenItems">配信パネルで隠す項目（SB / PB / Target / WR）。</param>
/// <param name="PlayTabHiddenItems">プレイタブで隠す項目（SB / PB / Target / WR）。</param>
/// <param name="StreamMode">配信パネルの見た目。</param>
/// <param name="StreamTargets">利用者が入力したTargetとWRの表。</param>
/// <param name="AutoImportOnStart">起動時に「リプレイの一括登録」を確認なしで実行するか。</param>
/// <param name="OwnPlayerNames">利用者が使っている名前。リプレイが自分のものかの判定に使う（<c>TH09.Replay</c>の<c>ReplayOwner.OwnerSide</c>）。書いてあるとおりの文字で持ち、表記の違いは判定するときにそろえる。</param>
/// <param name="ScanDirs">走査のウィンドウで選んだ「対象にするフォルダ」。起動時の自動登録もこのフォルダを読む。空なら1つも選んでいない。</param>
/// <param name="ScanNoRecurse">「フォルダは直下だけ」。<c>true</c> = 直下だけ、<c>false</c> = 下位のフォルダも見る。</param>
/// <param name="OwnReplayDirs">「自分のフォルダ」。名前で自分のものと分からなかったリプレイも、この下にあれば自分のものとして登録する。</param>
/// <param name="OwnNameIgnoreCase">自分の名前を大文字と小文字を区別せずに比べるか。設定画面の項目は「区別する」なので画面の値とは反対になる。</param>
/// <param name="ExcludedReplays">登録しないリプレイ。</param>
/// <param name="UiLang">画面の言語。必ず<see cref="ConfigStore.UiLangWords"/>のどれかになる。</param>
/// <param name="LogDetail">アプリ本体のログ（<c>data\logs\th09_log_*.tsv</c>）に<c>th09_drive</c>の出力を全部残すか。開発者版はこの値に関係なく全部残す。</param>
/// <param name="RecordResearchWords">Layer 0に調査用の列を記録するか（<see cref="ConfigStore.RecordResearchWordsKey"/>）。設定画面には出ず、保存しても書かれない。</param>
/// <param name="Notes">書いてある値をそのまま使えなかったことの記録。空なら全部そのまま使っている。</param>
/// <param name="ScanIncludeHigan">HiganRToolのリプレイも走査するか。末尾のUSERチャンクにタグ<c>HGRT</c>の印があるものを指す。</param>
/// <param name="ScanIncludeThprac">thpracのリプレイも走査するか。タグ<c>PRAC</c>の印があり、その本文がJSONのものを指す。</param>
/// <param name="ScanSaveDataBackup">走査の前にゲームのセーブデータのバックアップを取り、走査の後に比べるか。どの走査で取るかは<c>TH09.Drive</c>の<c>ScanSaveDataPolicy</c>が決める。</param>
/// <param name="ScanSkipUnrepairedHigan">HiganRToolで保存して修復していないリプレイを走査から外すか。ネット対戦の印があり、2人分の<c>charge</c>がどちらも入っていないものを指す。</param>
/// <param name="ScanNoDraw">走査中にゲームの音と描画を止めるか。</param>
/// <param name="ScanFps">音と描画を止めないときの走査の速さの上限（fps。0 = 上限なし）。</param>
/// <param name="ScanFpsNoDraw">音と描画を止めるときの走査の速さの上限（fps。0 = 上限なし）。</param>
public sealed record AppSettings(
    bool RecordReplayPlayback,
    int HistoryRetentionAborted,
    int HistoryRetentionCompleted,
    bool HitWindows,
    int HitWindowBefore,
    int HitWindowAfter,
    IReadOnlyDictionary<string, bool> HitWindowScopes,
    bool HitWindowQuick,
    bool AutoMonitorOnGame,
    bool WatchReplaysWithMonitor,
    bool BackupKeepOne,
    IReadOnlyList<string> StatsHiddenItems,
    StatsOrderMap StatsColumnOrder,
    StatsOrderMap StatsHiddenColumns,
    StreamModeSettings StreamMode,
    IReadOnlyList<string> StreamPanelHiddenItems,
    IReadOnlyList<string> PlayTabHiddenItems,
    IReadOnlyList<StreamTargetEntry> StreamTargets,
    bool AutoImportOnStart,
    IReadOnlyList<string> OwnPlayerNames,
    IReadOnlyList<string> ScanDirs,
    bool ScanNoRecurse,
    IReadOnlyList<string> OwnReplayDirs,
    bool OwnNameIgnoreCase,
    IReadOnlyList<ExcludedReplayEntry> ExcludedReplays,
    string UiLang,
    bool LogDetail,
    bool RecordResearchWords,
    IReadOnlyList<SettingNote> Notes,
    bool ScanIncludeHigan = true,
    bool ScanIncludeThprac = false,
    bool ScanSaveDataBackup = true,
    bool ScanSkipUnrepairedHigan = true,
    bool ScanNoDraw = true,
    int ScanFps = 600,
    int ScanFpsNoDraw = 0);

/// <summary>配信パネルの見た目（<c>EnmaCho.ini</c>の<c>stream_mode.*</c>）。</summary>
/// <param name="Width">ウィンドウの幅（px）。</param>
/// <param name="Height">ウィンドウの高さ（px）。</param>
/// <param name="FontScale">文字の倍率。</param>
/// <param name="Background">背景色（<c>#rrggbb</c>）。</param>
/// <param name="Topmost">常に手前に出すか。</param>
/// <param name="Borderless">枠なし表示か。</param>
public sealed record StreamModeSettings(int Width, int Height, double FontScale, string Background,
                                        bool Topmost, bool Borderless)
{
    public const int DefaultWidth = 480;
    public const int DefaultHeight = 1080;
    public const double DefaultFontScale = 1.5;
    public const string DefaultBackground = "#0b0b12";

    public static readonly StreamModeSettings Default =
        new(Width: DefaultWidth, Height: DefaultHeight, FontScale: DefaultFontScale, Background: DefaultBackground,
            Topmost: false, Borderless: false);
}

/// <summary><see cref="ConfigStore.Save"/>の結果。</summary>
/// <param name="Written">書けたかどうか。書けなければ元のファイルは1バイトも変わっていない。</param>
/// <param name="Created">ファイルがなかったので新しく作ったか。</param>
/// <param name="Reason">書かなかった理由。書けたなら<c>null</c>。</param>
public sealed record SaveOutcome(bool Written, bool Created, string? Reason)
{
    /// <summary>消せずに残った行（重複した鍵など）。</summary>
    public IReadOnlyList<string> Refused { get; init; } = [];
}

/// <summary><c>EnmaCho.ini</c>の読み書きと、設定画面が扱う鍵の名前と既定値。</summary>
/// <remarks>
/// 設定画面・走査のウィンドウ・配信パネルなど、同じファイルを書く所が複数ある。
/// 開いたときの値で全部の鍵を書くと、その間にほかの所で変えた鍵まで元に戻ってしまう。そのため変えた鍵の行だけを書く（<see cref="Save(string, AppSettings, AppSettings)"/>）。
/// 書けない値があるときとiniが壊れているときは1バイトも書かない。
/// 渡されたパスが利用者の本物のiniでもそのまま書く。診断のコマンドから本物に書かせないためのチェックは<see cref="RealDbGuard.InConfigDir"/>で呼び出し側が行う。
/// </remarks>
public static class ConfigStore
{

    /// <summary>中断したプレイとリプレイの履歴を何件残すかの鍵。</summary>
    public const string HistoryRetentionAbortedKey = "history_retention_aborted";

    public const int HistoryRetentionAbortedDefault = 30;

    /// <summary>最後まで終えたプレイの履歴を何件残すかの鍵。</summary>
    public const string HistoryRetentionCompletedKey = "history_retention_completed";

    /// <summary>0 = 無制限。</summary>
    public const int HistoryRetentionCompletedDefault = 0;

    /// <summary>被弾窓を取るかの鍵。</summary>
    public const string HitWindowsKey = "hit_windows";

    /// <summary>オフで走査すると後から被弾窓を見るのに再走査が要るので既定はオン。</summary>
    public const bool HitWindowsDefault = true;

    /// <summary>被弾の前を何フレーム取るかの鍵。</summary>
    public const string HitWindowBeforeKey = "hit_window_before";

    /// <summary>被弾の後を何フレーム取るかの鍵。</summary>
    public const string HitWindowAfterKey = "hit_window_after";

    /// <summary>遊び方ごとに被弾窓を取るかの鍵。iniでは<c>hit_window_scopes.net</c>のように1つずつ書く。</summary>
    public const string HitWindowScopesKey = "hit_window_scopes";

    /// <summary>クイックカードアタックの前後も被弾窓として取るかの鍵。</summary>
    public const string HitWindowQuickKey = "hit_window_quick";

    public const bool HitWindowQuickDefault = true;

    /// <summary>ゲームの起動と終了に合わせて監視を自動で開始・停止するかの鍵。</summary>
    public const string AutoMonitorOnGameKey = "auto_monitor_on_game";

    /// <summary>利用者が知らないうちに監視が動き出さないように既定はオフ。</summary>
    public const bool AutoMonitorOnGameDefault = false;

    /// <summary>監視と一緒にリプレイの保存監視も始めるかの鍵。</summary>
    public const string WatchReplaysWithMonitorKey = "watch_replays_with_monitor";

    /// <summary>利用者が知らないうちに保存監視が動き出さないように既定はオフ。</summary>
    public const bool WatchReplaysWithMonitorDefault = false;

    /// <summary>起動時に「リプレイの一括登録」を確認なしで実行するかの鍵。</summary>
    public const string AutoImportOnStartKey = "auto_import_on_start";

    /// <summary>一括登録が終わるまで走査を始められないので既定はオフ。</summary>
    public const bool AutoImportOnStartDefault = false;

    /// <summary>ログに<c>th09_drive</c>の出力を全部残すかの鍵。開発者版はこの鍵に関係なく全部残す。</summary>
    public const string LogDetailKey = "log_detail";

    /// <summary>全部残すとログが大きくなるので既定はオフ。</summary>
    public const bool LogDetailDefault = false;

    /// <summary>Layer 0に調査用の列（<c>TH09.Record</c>の<c>ResearchWords</c>）を記録するかの鍵。</summary>
    /// <remarks>
    /// オフにすると調査用の列を0で書く。被弾窓を作るのに要らない列で容量が増えるのを防ぐ。列そのものは残る。
    /// 開発者版だけの鍵。配布版は書いてあっても読まない。
    /// 設定画面には出さないので<see cref="OwnedKeys"/>に入れない。保存しても利用者が書いた値はそのまま残る。
    /// </remarks>
    public const string RecordResearchWordsKey = "record_research_words";

    /// <summary>鍵が書かれていないときの値。開発者版は記録する。配布版は常に記録しない。</summary>
    public static bool RecordResearchWordsDefaultFor(bool isDistribution) => !isDistribution;

    /// <summary>このビルドでの既定値。</summary>
    public static bool RecordResearchWordsDefault => RecordResearchWordsDefaultFor(SettingsBuildInfo.IsDistribution);

    /// <summary>HiganRToolのリプレイも走査するかの鍵。</summary>
    public const string ScanIncludeHiganKey = "scan_include_higan";

    public const bool ScanIncludeHiganDefault = true;

    /// <summary>thpracのリプレイも走査するかの鍵。</summary>
    public const string ScanIncludeThpracKey = "scan_include_thprac";

    /// <summary>thpracの練習のリプレイは開始スコアが実際のプレイと違い、走査した記録とリプレイの照合に通らないので既定はオフ。</summary>
    public const bool ScanIncludeThpracDefault = false;

    /// <summary>走査の前にセーブデータのバックアップを取り、走査の後に比べるかの鍵。</summary>
    /// <remarks>走査の<c>--save-data-backup on|off</c>でその回だけ変えられる。</remarks>
    public const string ScanSaveDataBackupKey = "scan_save_data_backup";

    /// <summary>走査がセーブデータ（score.dat・th09.cfg・リプレイ）を変えていないことを後から確認できるように既定はオン。</summary>
    public const bool ScanSaveDataBackupDefault = true;

    /// <summary>HiganRToolのv1.0.0以前で保存した未修復のリプレイを走査から外すかの鍵。</summary>
    /// <remarks>走査の<c>--skip-unrepaired-higan on|off</c>でその回だけ変えられる。</remarks>
    public const string ScanSkipUnrepairedHiganKey = "scan_skip_unrepaired_higan";

    /// <summary>2人のチャージの設定が違ったマッチは再生がずれる。どれがそのマッチかは印から分からないので既定では全部外す。</summary>
    public const bool ScanSkipUnrepairedHiganDefault = true;

    /// <summary>走査中にゲームの音と描画を止めるかの鍵。</summary>
    /// <remarks>走査の始めから終わりまで止める。タイトルとリプレイの一覧も映らない。音は効果音とBGMの両方。</remarks>
    public const string ScanNoDrawKey = "scan_no_draw";

    /// <summary>走査が大幅に速くなり記録は変わらないので既定はオン。</summary>
    public const bool ScanNoDrawDefault = true;

    /// <summary>音と描画を止めないときの走査の速さの上限の鍵。</summary>
    public const string ScanFpsKey = "scan_fps";

    /// <summary>画面を目で追える程度の倍速（10倍）にする。</summary>
    public const int ScanFpsDefault = 600;

    /// <summary>音と描画を止めるときの走査の速さの上限の鍵。</summary>
    public const string ScanFpsNoDrawKey = "scan_fps_no_draw";

    /// <summary>見えないものを遅くする理由がないので、上限なしにする。</summary>
    public const int ScanFpsNoDrawDefault = 0;

    /// <summary>走査の速さの上限として選べる最小の値。ゲームの普段の速さ。</summary>
    public const int ScanFpsMin = 60;

    /// <summary>走査の速さの上限として使える値か。0は上限なし。</summary>
    public static bool ScanFpsValid(int fps) => fps == 0 || fps >= ScanFpsMin;

    /// <summary>走査のウィンドウの「対象にするフォルダ」の鍵。</summary>
    public const string ScanDirsKey = "scan_dirs";

    /// <summary>走査のウィンドウの「フォルダは直下だけ」の鍵。</summary>
    public const string ScanNoRecurseKey = "scan_no_recurse";

    public const bool ScanNoRecurseDefault = false;

    /// <summary>「自分のフォルダ」の鍵。</summary>
    public const string OwnReplayDirsKey = "own_replay_dirs";

    /// <summary>自分の名前を大文字と小文字を区別せずに比べるかの既定値。鍵は<see cref="Paths.OwnNameIgnoreCaseKey"/>。<c>ReplayOwner.OwnMatchOptions</c>の既定値と同じにしておく。</summary>
    public const bool OwnNameIgnoreCaseDefault = true;

    /// <summary>走査のバックアップを最新の1つだけ残すかの鍵。</summary>
    /// <remarks>
    /// オンなら次の2つを消す（<c>TH09.Drive</c>の<c>ScanBackup</c>）。
    /// 1. 未完成のバックアップ。完成の目印のファイルがないもの。取っている最中のものを消さないように、<c>StaleGraceMinutes</c>の間だれも書いていないものに限る
    /// 2. 新しいバックアップが完成した後の、古い完成したバックアップ。新しい方が極端に小さいとき（<c>ShrinkWarnRatio</c>）は消さない。空のLayer 0のバックアップで中身のあるものを失わないため。走査に<c>--drop-old-backups</c>を付けたときは極端に小さくても消す
    /// 対象は名前が<c>scan_&lt;日時&gt;</c>のフォルダだけ。<c>th09_ticks.before_newreplays_*.db</c>のように手で置いたバックアップは消さない。
    /// </remarks>
    public const string BackupKeepOneKey = "backup_keep_one";

    public const bool BackupKeepOneDefault = true;

    /// <summary>統計タブで隠す項目の鍵。</summary>
    public const string StatsHiddenItemsKey = "stats_hidden_items";

    /// <summary>統計の要約カードと内訳表の並びの鍵。</summary>
    /// <remarks>
    /// iniではページと節ごとに1行で書く。
    /// <code>
    /// stats_column_order.story.play.cards = 項目 | 区切り:名前 | 項目
    /// </code>
    /// ページと節の名前は<see cref="StatsOrderPage"/>と<see cref="StatsOrderSection"/>を参照。
    /// 区切りも項目と同じ並びに入れるので、区切りの追加・移動・削除も並びの変更として扱える。
    /// 書かれていなければ<c>StatsLayout</c>の既定の並びになる。
    /// </remarks>
    public const string StatsColumnOrderKey = "stats_column_order";

    /// <summary>統計の要約カードと内訳表で隠す列の鍵。iniの形は<see cref="StatsColumnOrderKey"/>と同じ。</summary>
    /// <remarks>隠した列も並びの設定には残しておく。また表示したときに元の位置へ戻せる。</remarks>
    public const string StatsHiddenColumnsKey = "stats_hidden_columns";

    /// <summary><see cref="StatsColumnOrderKey"/>の並びの中で区切りを表す文字列の先頭。後ろに区切りの名前が付く。名前はなくてもよい。</summary>
    /// <remarks>要素の区切りに使う<c>|</c>を含めない。含めるとiniと<c>--write-settings</c>で1つの要素として書けない。</remarks>
    public const string StatsSeparatorPrefix = "区切り:";

    /// <summary>配信パネルの見た目の鍵。iniでは<c>stream_mode.width</c>のように6つの鍵に分けて書く。</summary>
    public const string StreamModeKey = "stream_mode";

    /// <summary>配信パネルで隠す項目（SB / PB / Target / WR）の鍵。</summary>
    /// <remarks>表示する項目ではなく隠す項目を書く。後から項目が増えても、前から使っている設定で新しい項目が表示される。</remarks>
    public const string StreamPanelHiddenItemsKey = "stream_panel_hidden_items";

    /// <summary>プレイタブで隠す項目（SB / PB / Target / WR）の鍵。配信パネルとは別に設定する。</summary>
    public const string PlayTabHiddenItemsKey = "play_tab_hidden_items";

    /// <summary>画面の言語の鍵。書ける値は<see cref="UiLangWords"/>。</summary>
    public const string UiLangKey = "ui_lang";

    /// <summary>OSの言語に合わせる。</summary>
    public const string UiLangDefault = "auto";

    public static readonly string[] UiLangWords = ["auto", "ja", "en"];

    /// <summary>鍵が書かれていない。</summary>
    public const string NoteMissing = "missing";

    /// <summary>値を数や真偽として読めない、または行の形が違う。</summary>
    public const string NoteType = "type";

    /// <summary>範囲外なので丸めた。</summary>
    public const string NoteClamped = "clamped";

    /// <summary>決まった値のどれでもない。</summary>
    public const string NoteWord = "word";

    /// <summary>設定ファイルそのものがないか壊れている。</summary>
    public const string NoteUnreadable = "unreadable";

    /// <summary>使っていない鍵や項目が書いてある。</summary>
    public const string NoteUnknown = "unknown";

    /// <summary>設定画面と走査のウィンドウで変えられる鍵の一覧。</summary>
    public static readonly string[] OwnedKeys =
    [
        Paths.RecordReplayPlaybackKey,
        HistoryRetentionAbortedKey,
        HistoryRetentionCompletedKey,
        HitWindowsKey,
        HitWindowBeforeKey,
        HitWindowAfterKey,
        HitWindowScopesKey,
        HitWindowQuickKey,
        AutoMonitorOnGameKey,
        WatchReplaysWithMonitorKey,
        BackupKeepOneKey,
        StatsHiddenItemsKey,
        StatsColumnOrderKey,
        StatsHiddenColumnsKey,
        StreamModeKey,
        StreamPanelHiddenItemsKey,
        PlayTabHiddenItemsKey,
        StreamTargets.Key,
        Paths.OwnPlayerNamesKey,
        AutoImportOnStartKey,
        ScanDirsKey,
        ScanNoRecurseKey,
        OwnReplayDirsKey,
        Paths.OwnNameIgnoreCaseKey,
        ExcludedReplays.Key,
        // 新しい鍵は最後の2つ（UiLangKeyとLogDetailKey）より前に足す。この2つが末尾にあることを前提にした検査がある
        ScanIncludeHiganKey,
        ScanIncludeThpracKey,
        ScanSaveDataBackupKey,
        ScanSkipUnrepairedHiganKey,
        ScanNoDrawKey,
        ScanFpsKey,
        ScanFpsNoDrawKey,
        UiLangKey,
        LogDetailKey,
    ];

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>被弾窓を取るきっかけの一覧。</summary>
    /// <remarks>
    /// 外せるのは<c>quick</c>だけ。<c>life_raw</c>と<c>hit_kind</c>は被弾を見つけるためのものなので、外すと取れない被弾が出る。
    /// 並びはログなどの記録に出るので変えない。
    /// </remarks>
    /// <param name="quick">クイックカードアタックも含めるか。</param>
    public static IReadOnlyList<string> HitWindowTriggers(bool quick) =>
        quick
            ? HitWindowConst.DefaultTriggers
            : [.. HitWindowConst.DefaultTriggers.Where(
                t => !string.Equals(t, HitWindowConst.TriggerQuick,
                                    StringComparison.Ordinal))];

    /// <summary><c>EnmaCho.ini</c>を読む。例外は出さない。</summary>
    /// <remarks>ファイルがないときや読めない値は既定値にして、そのことを<see cref="AppSettings.Notes"/>に残す。</remarks>
    public static AppSettings Load(string path) => SettingsSource.Read(path).Value.Settings;

    /// <summary>数として読めなかったことを、代わりに使った値と一緒に残す。<paramref name="kind"/>が<c>null</c>なら読めているので何もしない。</summary>
    internal static void NoteFall(string key, string? kind, int used, List<SettingNote> notes)
    {
        if (kind is null) return;
        notes.Add(string.Equals(kind, NoteMissing, StringComparison.Ordinal)
            ? Missing(key, used.ToString(Inv))
            : new SettingNote(key, NoteType,
                              $"{key}を数値として読み込めないため、{used.ToString(Inv)}にしました")
            {
                Form = NoteForm.NotNumberUsed,
                Used = used.ToString(Inv),
            });
    }

    internal static int NonNegative(string key, int value, List<SettingNote> notes)
    {
        if (value >= 0) return value;
        // 0は「無制限」。負の数もそれと同じに扱う
        notes.Add(new SettingNote(key, NoteClamped,
                                  $"{key}の{value.ToString(Inv)}は0未満のため、0（無制限）にしました")
        {
            Form = NoteForm.BelowZero,
            Alt = value.ToString(Inv),
        });
        return 0;
    }

    internal static void NoteClamp(string key, int? raw, int used, List<SettingNote> notes)
    {
        if (raw is not int r || r == used) return;
        notes.Add(new SettingNote(key, NoteClamped,
                                  $"{key}の{r.ToString(Inv)}は範囲外のため、"
                                  + $"{used.ToString(Inv)}にしました")
        {
            Form = NoteForm.OutOfRange,
            Alt = r.ToString(Inv),
            Used = used.ToString(Inv),
        });
    }

    internal static SettingNote Missing(string key, string used) =>
        new(key, NoteMissing, $"{key}は設定されていないため、既定（{used}）を使用します")
        {
            Form = NoteForm.DefaultUsed,
            Used = used,
        };

    /// <summary><paramref name="before"/>と<paramref name="after"/>で違う鍵の行だけを<c>EnmaCho.ini</c>に書く。</summary>
    /// <remarks>
    /// 書くときはロックを取って今のiniを読み直し、違う鍵の行だけを書き換える（<see cref="SettingsFile.Update"/>）。
    /// 2つのプロセスが同時に保存しても別々の鍵なら両方の変更が残る。同じ鍵なら後から書いた方になる。
    /// iniがなければ説明のコメント付きの既定のiniを作ってから書く。
    /// </remarks>
    /// <param name="before">変更する前の値。画面なら開いたときに読んだ値を渡す。</param>
    /// <param name="after">変更した後の値。</param>
    public static SaveOutcome Save(string path, AppSettings before, AppSettings after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var net = SettingsSource.Read(path).Value;
        return SettingsSource.Save(path, net with { Settings = before }, net with { Settings = after });
    }

    /// <summary>今のiniを読み直した値と<paramref name="settings"/>で違う鍵の行だけを書く。</summary>
    /// <remarks>画面を開いた後に別のプロセスが変えた鍵も<paramref name="settings"/>の値に戻してしまう。開いたときの値があるなら3引数の方を使う。</remarks>
    public static SaveOutcome Save(string path, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Save(path, Load(path), settings);
    }
}

/// <summary>利用者が入力したTarget（目標）とWR（世界記録）1件。<c>EnmaCho.ini</c>の<c>[stream_targets]</c>の1行。</summary>
/// <remarks>
/// TargetとWRはクリアボーナスを除いた値で持つ。クリアボーナスは走りごとに違うので、除いた値どうしで比べないと差に意味がない。
/// 値の単位はStory / Extraがスコア、Matchがフレーム（iniには秒で書く）。
/// </remarks>
/// <param name="Mode">0 = Story / 1 = Extra / 2 = Match。</param>
/// <param name="Stage">面（1〜9）。Matchは<c>null</c>。</param>
/// <param name="Round">ラウンド（1〜6）。<c>null</c> = 面全体（Matchではマッチ全体）。</param>
/// <param name="Target">目標。未入力なら<c>null</c>。</param>
/// <param name="Wr">世界記録。未入力なら<c>null</c>。</param>
/// <param name="ClearBonus">
/// その面のクリアボーナス。未入力なら<c>null</c>。面全体の行にだけ書ける。Matchにはない。使い道は2つ。
/// 1. 設定画面で、動画などから読んだクリアボーナス込みのスコアから<paramref name="Target"/>と<paramref name="Wr"/>の値を計算する
/// 2. 勝った面の表示でTargetとWRに足す。未入力なら自分が得たクリアボーナスを足す（<c>TH09.Record</c>の<c>StreamBests.ComposeSpot</c>）
/// </param>
public sealed record StreamTargetEntry(long Mode, long Difficulty, long Character, long? Stage, long? Round,
                                       long? Target, long? Wr, long? ClearBonus = null);

/// <summary><see cref="StreamTargets.Load"/>の結果。</summary>
/// <param name="Notes">この表で読めなかった行や値と、設定ファイルそのものを読めなかったことの記録。</param>
public sealed record StreamTargetsResult(IReadOnlyList<StreamTargetEntry> Entries,
                                         IReadOnlyList<SettingNote> Notes);

/// <summary><see cref="StreamTargets.Lookup"/>で見つかったTargetかWRの1つ。</summary>
/// <param name="Value">値。単位は<see cref="StreamTargetEntry"/>と同じ。</param>
/// <param name="UsedRound">値が入力されていたラウンド。<c>null</c> = 面全体。</param>
/// <param name="Fallback">求めたラウンドには入力がなく、別のラウンドか面全体の値を使ったか。画面に「R2の値」のように出すために使う。</param>
public sealed record StreamTargetLookupValue(long Value, long? UsedRound, bool Fallback);

/// <summary><see cref="StreamTargets.Lookup"/>の結果。見つからなかった方は<c>null</c>。</summary>
public sealed record StreamTargetLookupResult(StreamTargetLookupValue? Target, StreamTargetLookupValue? Wr);

/// <summary>利用者が入力したTargetとWRの表（<c>EnmaCho.ini</c>の<c>[stream_targets]</c>）を読み、表示に使う値を探す。</summary>
/// <remarks>iniの行の形と書き込みは<see cref="SettingsCodec"/>にある。</remarks>
public static class StreamTargets
{
    public const string Key = "stream_targets";

    /// <summary>TargetとWRの表を読む。例外は出さない。</summary>
    public static StreamTargetsResult Load(string path)
    {
        var s = ConfigStore.Load(path);
        return new StreamTargetsResult(s.StreamTargets,
            [.. s.Notes.Where(n => n.Key.StartsWith(Key, StringComparison.Ordinal) || n.Key == "(config)")]);
    }

    /// <summary>指定したラウンドに出すTargetとWRを探す。</summary>
    /// <remarks>
    /// 次の順に探し、最初に見つかった値を使う。どこにもなければ0ではなく<c>null</c>。
    /// 1. そのラウンド
    /// 2. 面の終わりと比べるとき（<paramref name="stageEnd"/>）は面全体
    /// 3. 同じ面の手前のラウンド。近い方から探す（7面の3ラウンド目なら2ラウンド目、1ラウンド目の順）
    /// 4. 面全体（Matchではマッチ全体）
    /// 片方だけ入力されていることがあるのでTargetとWRは別々に探す。見つかるラウンドが違うこともある。
    /// </remarks>
    /// <param name="stage">面。Matchは<c>null</c>。</param>
    /// <param name="round">ラウンド。<c>null</c> = 面全体。</param>
    /// <param name="stageEnd">面の終わりの値と比べるか。面全体の入力は面の終わりの値なので手前のラウンドより先に使う。</param>
    public static StreamTargetLookupResult Lookup(IReadOnlyList<StreamTargetEntry> entries,
                                                  long mode, long difficulty, long character,
                                                  long? stage, long? round, bool stageEnd = false)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var byRound = new Dictionary<long, (long? Target, long? Wr)>();
        foreach (var e in entries)
        {
            if (e.Mode != mode || e.Difficulty != difficulty || e.Character != character || e.Stage != stage)
                continue;
            // 同じ行が2つあったら後の行を使う（Normalizeも同じ）
            byRound[e.Round ?? WholeStageRound] = (e.Target, e.Wr);
        }
        return new StreamTargetLookupResult(
            Resolve(byRound, round, stageEnd, static v => v.Target),
            Resolve(byRound, round, stageEnd, static v => v.Wr));
    }

    /// <summary>利用者が入力したその面のクリアボーナス。未入力なら<c>null</c>。</summary>
    public static long? ClearBonusOf(IReadOnlyList<StreamTargetEntry> entries,
                                     long mode, long difficulty, long character, long stage)
    {
        ArgumentNullException.ThrowIfNull(entries);
        long? found = null;
        foreach (var e in entries)
        {
            if (e.Mode != mode || e.Difficulty != difficulty || e.Character != character
                || e.Stage != stage || e.Round is not null)
                continue;
            // 同じ面の行が2つあったら後の行を使う
            if (e.ClearBonus is long cb) found = cb;
        }
        return found;
    }

    /// <summary>面全体の行（<c>null</c>）を表す番号。辞書の鍵と並べ替えに<c>null</c>を使えないので置き換える。面もラウンドも1始まりなので0は重ならない。</summary>
    private const long WholeStageRound = 0;

    private static StreamTargetLookupValue? Resolve(
        Dictionary<long, (long? Target, long? Wr)> byRound, long? round, bool stageEnd,
        Func<(long? Target, long? Wr), long?> pick)
    {
        if (round is long r0 && byRound.TryGetValue(r0, out var here) && pick(here) is long v0)
            return new StreamTargetLookupValue(v0, r0, false);

        if (stageEnd && byRound.TryGetValue(WholeStageRound, out var end) && pick(end) is long v1)
            return new StreamTargetLookupValue(v1, null, round is not null);

        if (round is long r1)
        {
            for (var back = r1 - 1; back >= 1; back--)
            {
                if (byRound.TryGetValue(back, out var e) && pick(e) is long v)
                    return new StreamTargetLookupValue(v, back, true);
            }
        }

        if (byRound.TryGetValue(WholeStageRound, out var whole) && pick(whole) is long v2)
            return new StreamTargetLookupValue(v2, null, round is not null);

        return null;
    }

    /// <summary>iniの数を内部の値にする。Matchは秒からフレームに直す。ほかは小数点以下を切り捨てる。</summary>
    internal static long FromFileUnit(long mode, double d) =>
        mode == 2
            ? (long)Math.Round(d * MatchFramesPerSecond, MidpointRounding.AwayFromZero)
            : (long)Math.Truncate(d);

    /// <summary>内部の値をiniに書く文字列にする。<see cref="FromFileUnit"/>の逆。</summary>
    internal static string FileUnitText(long mode, long v)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (mode != 2) return v.ToString(inv);
        return v % MatchFramesPerSecond == 0
            ? (v / MatchFramesPerSecond).ToString(inv)
            : (v / (double)MatchFramesPerSecond).ToString("R", inv);
    }

    /// <summary>クリアボーナスの欄の名前。読めない値があったときの注意に出す。</summary>
    public const string ClearBonusField = "clear_bonus";

    public const long MatchFramesPerSecond = 60;

    /// <summary>書く前に表を整える。空の行と重複を除き、鍵の順に並べる。</summary>
    /// <remarks>
    /// TargetとWRとクリアボーナスが3つとも未入力の行を書くと、設定画面で一度触っただけの行がiniに増えていく。
    /// 並べ替えないと最後に触った順になり、保存のたびに行の位置が変わってiniの差分から何を変えたか読めなくなる。
    /// 順はモード・難易度・自キャラ・面・ラウンド。面全体の行はその面のラウンドより先に置く。
    /// 同じ鍵の行が2つあったら後の行を残す（<see cref="Lookup"/>と同じ）。
    /// </remarks>
    public static IReadOnlyList<StreamTargetEntry> Normalize(IEnumerable<StreamTargetEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var byKey = new Dictionary<(long, long, long, long, long), StreamTargetEntry>();
        var order = new List<(long, long, long, long, long)>();
        foreach (var e in entries)
        {
            var key = (e.Mode, e.Difficulty, e.Character, e.Stage ?? WholeStageRound,
                       e.Round ?? WholeStageRound);
            if (!byKey.ContainsKey(key)) order.Add(key);
            byKey[key] = e;
        }
        var kept = new List<StreamTargetEntry>();
        foreach (var key in order)
        {
            var e = byKey[key];
            if (e.Target is null && e.Wr is null && e.ClearBonus is null) continue;
            kept.Add(e);
        }
        kept.Sort(static (a, b) =>
        {
            var c = a.Mode.CompareTo(b.Mode);
            if (c != 0) return c;
            c = a.Difficulty.CompareTo(b.Difficulty);
            if (c != 0) return c;
            c = a.Character.CompareTo(b.Character);
            if (c != 0) return c;
            c = (a.Stage ?? WholeStageRound).CompareTo(b.Stage ?? WholeStageRound);
            if (c != 0) return c;
            return (a.Round ?? WholeStageRound).CompareTo(b.Round ?? WholeStageRound);
        });
        return kept;
    }
}
