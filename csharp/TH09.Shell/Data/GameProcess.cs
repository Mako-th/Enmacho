// 同じ意味の列挙型を2つ作らないように別名にする。ほかのファイルでもAdonisStateと書けるようにglobal usingにしている
global using AdonisState = TH09.ProcView.ModuleState;

using System.Runtime.Versioning;
using TH09.ProcView;

namespace TH09.Shell.Data;

/// <summary>ゲームを1回調べた結果。</summary>
/// <param name="Pid">見つかった<c>th09.exe</c>のpid。0 = 起動していない、-1 = プロセスの一覧を取得できず分からない。</param>
/// <param name="Adonis"><c>adonis2.dll</c>が読み込まれているか。</param>
internal readonly record struct GameProbe(int Pid, AdonisState Adonis)
{
    /// <summary>ゲームが起動していたか。</summary>
    public bool Running => Pid > 0;

    /// <summary>ゲームが起動していないと確認できたかどうか。一覧を取得できなかったときは<c>false</c>。</summary>
    public bool Missing => Pid == 0;
}

/// <summary>ゲームが起動しているかと、ネット対戦ツールのAdonisを使っているかを調べる。</summary>
/// <remarks>
/// <c>adonis2.dll</c>が読み込まれていれば<c>execution_type</c>を<c>Network Play (Adonis)</c>にする。tickの記録には入っていないのでこの方法でしか分からない。調べられなかったときに<c>Live Play</c>と決めつけない。
/// 調べるのはプロセスとモジュールの名前だけ。ゲームには書き込まず、入力も送らず、ウィンドウの操作も起動も終了もしない。
/// 対戦相手のIPアドレス（<c>adonis2 + 0x3BB94</c>）は個人情報なので読まない。
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class GameProcess
{
    public const string ExeName = "th09.exe";

    // Adonisがゲームに注入するDLL
    public const string AdonisModule = "adonis2.dll";

    /// <summary>調べる間隔（ミリ秒）。</summary>
    /// <remarks>
    /// 監視モードの画面は1秒に15回更新するが、プロセスの一覧をそのたびに取る必要はない。
    /// Adonisで起動したゲームは対人のMatchから抜けられず、<c>adonis2.dll</c>の有無はゲームが終わるまで変わらない。
    /// </remarks>
    public const int IntervalMs = 1000;

    /// <summary>プロセスの一覧を取得できなかったことを表すpid。</summary>
    public const int NotProbed = ProcessLookup.NotProbed;

    private long _at;
    private bool _probed;
    private GameProbe _last;

    /// <summary>ゲームを調べる。前に調べてから<see cref="IntervalMs"/>たっていなければ前の結果を返す。</summary>
    public GameProbe Poll()
    {
        var now = Environment.TickCount64;
        // TickCount64はPCの起動からの時間なのでPCの起動直後は_atの初期値0との差が小さい。最初の1回は必ず調べる
        if (_probed && now - _at < IntervalMs) return _last;
        _at = now;
        _probed = true;
        _last = ProbeOnce();
        return _last;
    }

    /// <summary>すぐにゲームを調べる。失敗しても例外は出さず「分からない」を返す。</summary>
    /// <remarks>pidは毎回探す。覚えておくとゲームが終わって同じpidが別のプロセスに割り当てられたときに「Adonisを使っていない」と誤って判定する。</remarks>
    public static GameProbe ProbeOnce()
    {
        try
        {
            var pid = ProcessLookup.FindPid(ExeName);
            // 「読み込まれていない」にすると画面にLive Playと出てしまうので「分からない」にする
            if (pid <= 0) return new GameProbe(pid, AdonisState.Unknown);
            return new GameProbe(pid, ProcessLookup.FindModule(pid, AdonisModule));
        }
        catch (Exception)
        {
            return new GameProbe(NotProbed, AdonisState.Unknown);
        }
    }
}
