using System.Runtime.Versioning;
using TH09.ProcView;

namespace TH09.Drive;

/// <summary>設定のゲームのフォルダにある<c>th09.exe</c>を探した結果の種類（<see cref="GamePid.PickInFolder"/>）。</summary>
public enum FolderPickKind
{
    /// <summary>プロセスの一覧を取得できなかった。</summary>
    NotProbed = 0,

    /// <summary>th09.exeが動いていない。</summary>
    Absent = 1,

    /// <summary>設定のフォルダのth09.exeを選べた。</summary>
    Matched = 2,

    /// <summary>th09.exeは動いているが、すべて別のフォルダのもの。</summary>
    OtherFolder = 3,

    /// <summary>th09.exeは動いているが、実行ファイルの場所を読めないので設定のフォルダのものか分からない。</summary>
    PathUnreadable = 4,
}

/// <summary>設定のゲームのフォルダにある<c>th09.exe</c>を探した結果。</summary>
/// <param name="Kind">結果の種類。</param>
/// <param name="Pid">見つけたゲームのpid。<see cref="FolderPickKind.Matched"/>以外は0。<see cref="FolderPickKind.NotProbed"/>なら<see cref="GamePid.NotProbed"/>。</param>
/// <param name="OtherDirs">動いている<c>th09.exe</c>のうち設定と違うフォルダ。場所を読めたものだけ。</param>
/// <param name="Unreadable">実行ファイルの場所を読めなかったプロセスの数。</param>
public readonly record struct FolderPick(FolderPickKind Kind, int Pid, IReadOnlyList<string> OtherDirs, int Unreadable);

/// <summary>動いているゲームのプロセスを探し、読み込まれているDLLを調べ、読み取り用に開く。</summary>
/// <remarks>
/// TH09.Driveの中でTH09.ProcViewを使うのはこのクラスと<see cref="ProcViewMenuMemory"/>（アドレスを指定してメモリを読む側）の2つに限る。
/// ゲームには書き込まず、起動・終了・入力・ウィンドウの操作もしない。プロセスのハンドルを開くのは<see cref="OpenMemory"/>だけで、ほかはToolhelpの一覧を見る。
/// pidを指定する<c>--pid</c>のような引数は作らない。走査は1本ごとにpidを調べ直して接続するので途中でゲームが再起動しても続けられる。pidを固定すると数時間かかる一括の走査が途中で失敗する。
/// </remarks>
[SupportedOSPlatform("windows")]
public static class GamePid
{
    /// <summary>ゲームの実行ファイルの名前。</summary>
    /// <remarks><c>TH09.Shell/Data/GameProcess.cs</c>の値とそろえる。Shellのクラスは参照できないので同じ値を2か所に書いている。</remarks>
    public const string ExeName = "th09.exe";

    /// <summary>ネット対戦ツールのAdonis2で起動したゲームにだけ読み込まれるDLL。</summary>
    /// <remarks>読み込まれているかだけを調べて<c>execution_type</c>を決める。対戦相手のIPアドレス（<c>adonis2 + 0x3BB94</c>）は個人情報なので読まない。</remarks>
    public const string AdonisModule = "adonis2.dll";

    /// <summary>プロセスの一覧を取得できなかったことを表すpid。</summary>
    public const int NotProbed = ProcessLookup.NotProbed;

    /// <summary>動いているゲームのpidを名前で探す。0 = 動いていない、<see cref="NotProbed"/> = 一覧を取得できなかった。</summary>
    public static int Find() => ProcessLookup.FindPid(ExeName);

    /// <summary>設定のゲームのフォルダ（<c>game_dir</c>）にある<c>th09.exe</c>を探す。走査で使う。監視は<see cref="Find"/>を使う。</summary>
    /// <remarks>
    /// <paramref name="gameDir"/>がnullか空白なら比べるフォルダがないので<see cref="Find"/>と同じく名前だけで選ぶ。
    /// 戻り値はTH09.ProcViewの型を<see cref="FolderPick"/>に入れ直したもの。TH09.ProcViewの型をほかのクラスに使わせないため。
    /// </remarks>
    public static FolderPick PickInFolder(string? gameDir) => PickInFolderOf(ExeName, gameDir);

    /// <summary><see cref="PickInFolder"/>の本体。検査では自分自身のプロセスを探せるように実行ファイルの名前を引数にしてある。</summary>
    public static FolderPick PickInFolderOf(string exeName, string? gameDir)
    {
        var pick = ProcessLookup.PickInFolder(exeName, gameDir);
        var kind = pick.Kind switch
        {
            GamePickKind.Matched => FolderPickKind.Matched,
            GamePickKind.OtherFolder => FolderPickKind.OtherFolder,
            GamePickKind.PathUnreadable => FolderPickKind.PathUnreadable,
            GamePickKind.Absent => FolderPickKind.Absent,
            _ => FolderPickKind.NotProbed,
        };
        return new FolderPick(kind, pick.Pid, pick.OtherDirs, pick.Unreadable);
    }

    /// <summary>「ゲームが動いていない」を返す検査用の差し替え。<see cref="ScanCommand.Run"/>の<c>gamePick</c>に渡す。</summary>
    /// <remarks>差し替えないと、利用者が動かしている本物のゲームを見つけて検査の結果が変わる。</remarks>
    public static FolderPick NoGame(string? gameDir) => new(FolderPickKind.Absent, 0, [], 0);

    /// <summary>「ゲームは動いているがpidは0」を返す検査用の差し替え。</summary>
    /// <remarks>本体DBを空にする走査モードはゲームが動いていないと断る。その先の処理を検査するときに使う。pidが0なのでゲームには接続しない。</remarks>
    public static FolderPick ListedOnly(string? gameDir) => new(FolderPickKind.Matched, 0, [], 0);

    /// <summary><see cref="StillAlive"/>と同じ判定を、実行ファイルの名前を指定して行う。検査が使う。</summary>
    public static bool StillListed(int pid, string exeName) => ProcessLookup.StillListed(pid, exeName);

    /// <summary>走査を始めてはいけない結果なら断るメッセージを返す。始めてよければnull。</summary>
    /// <remarks>
    /// 断るのは<see cref="FolderPickKind.OtherFolder"/>と<see cref="FolderPickKind.PathUnreadable"/>だけ。<c>th09.exe</c>が動いていないことは後の処理が知らせる。
    /// メッセージは「エラー: 」で始まる1行にする。アプリ本体が標準エラーの最後の1行を理由として画面に出すため。
    /// </remarks>
    public static string? Refusal(FolderPick pick, string? gameDir)
    {
        switch (pick.Kind)
        {
            case FolderPickKind.OtherFolder:
                return "エラー: 設定のゲームのフォルダ（" + gameDir + "）のth09.exeが動いていません。"
                    + "動いているのは別のフォルダのth09.exeです（" + string.Join("、", pick.OtherDirs) + "）。"
                    + (pick.Unreadable > 0
                        ? "場所を読めなかったth09.exeも" + pick.Unreadable.ToString(System.Globalization.CultureInfo.InvariantCulture) + "個あります。"
                        : "")
                    + "そのゲームを走査するなら、設定の「ゲームフォルダ」をそのフォルダに変えてください。";
            case FolderPickKind.PathUnreadable:
                return "エラー: th09.exeが動いていますが、実行ファイルの場所を読めなかったため、"
                    + "設定のゲームのフォルダ（" + gameDir + "）の物か判定できません。"
                    + "ゲームを起動し直してからやり直してください。";
            default:
                return null;
        }
    }

    /// <summary>ゲームを選べなかった理由をログに出す1行にする。出さなくてよければnull。</summary>
    /// <remarks>走査の途中で別のフォルダのゲームしかなくなると「動いていない」と同じ扱いになる。違いが分かるようにログに残す。</remarks>
    public static string? PickNote(FolderPick pick, string? gameDir) => pick.Kind switch
    {
        FolderPickKind.OtherFolder => "設定のゲームのフォルダ（" + gameDir + "）のth09.exeは居ません。別のフォルダのth09.exeだけが動いています（"
            + string.Join("、", pick.OtherDirs) + "）。",
        FolderPickKind.PathUnreadable => "th09.exeの実行ファイルの場所を読めませんでした。設定のゲームのフォルダ（" + gameDir + "）の物か判定できません。",
        _ => null,
    };

    /// <summary>そのpidのゲームがまだ動いているか。<see cref="Record.LiveTickSource.GameAlive"/>に渡す。</summary>
    /// <remarks>
    /// プロセスの一覧に同じpidの<c>th09.exe</c>があるかで判定する。ゲームが2つ動いていてもどちらのpidにもtrueを返す。
    /// 一覧を取得できなければtrueを返す。動いているゲームを「終了した」と誤って扱わないため。
    /// </remarks>
    public static bool StillAlive(int pid) => pid > 0 && ProcessLookup.StillListed(pid, ExeName);

    /// <summary>adonis2.dllが読み込まれているか。分からなければfalse。</summary>
    /// <remarks>Adonis2で起動したゲームは対人のMatchから抜けられず、動いている間に結果は変わらない。そのため読み取りを作るときに1回だけ調べる。</remarks>
    public static bool AdonisLoaded(int pid) =>
        ProcessLookup.FindModule(pid, AdonisModule) == ModuleState.Loaded;

    /// <summary>ロールバック方式のネット対戦ツールHiganRToolのDLL。</summary>
    /// <remarks>
    /// 名前はHiganRToolの<c>README.md</c>のビルド手順（<c>build/bin/HiganRTool.dll</c>）による。
    /// HiganRToolはゲームを停止した状態（<c>CREATE_SUSPENDED</c>）で起動し、動かす前にこのDLLを読み込ませる（<c>src/dll/src/lib.rs</c>）。そのため監視が読み取りを作るときには読み込みが終わっている。
    /// </remarks>
    public const string HiganRToolModule = "HiganRTool.dll";

    /// <summary>HiganRTool.dllが読み込まれているか。分からなければfalse。監視が巻き戻し（ロールバック）の置き換えをするかを決めるために使う。</summary>
    /// <remarks>分からないときにtrueを返すと、HiganRToolを使っていないゲームの記録まで置き換えてしまう。</remarks>
    public static bool HiganRToolLoaded(int pid) =>
        ProcessLookup.FindModule(pid, HiganRToolModule) == ModuleState.Loaded;

    /// <summary>DLLの状態の名前（Loaded / NotLoaded / Unknown）とフルパス。検査が使う。</summary>
    public static (string State, string? Path) ModulePath(int pid, string moduleName)
    {
        var (state, path) = ProcessLookup.FindModulePath(pid, moduleName);
        return (state.ToString(), path);
    }

    /// <summary>そのプロセスの実行ファイルの絶対パス。分からなければnull。ゲームのフォルダの自動検出に使う。</summary>
    public static string? GameExePath(int pid) => ProcessLookup.GameExePath(pid);

    /// <summary>そのプロセスのメモリを読み取り用に開く。開けなければ例外を出さずにnullを返す。戻り値は呼び出し側がDisposeする。</summary>
    /// <remarks>要求する権限は<c>PROCESS_VM_READ</c>と<c>PROCESS_QUERY_LIMITED_INFORMATION</c>だけで、書き込みの権限は要求しない。</remarks>
    /// <param name="pid">開くプロセス。0以下ならnullを返す。</param>
    public static ProcessMemory? OpenMemory(int pid, out int error) =>
        ProcessMemory.TryOpen(pid, out error);
}
