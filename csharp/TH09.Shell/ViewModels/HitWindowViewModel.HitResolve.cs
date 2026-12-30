using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TH09.Analysis;

namespace TH09.Shell.ViewModels;

internal sealed partial class HitWindowViewModel
{
    // ショットの種別の番号。0 = 通常、1 = C1、2 = 不明。
    // リリカとルナサは判別の表がないので不明になる。
    private static int ShotKeyOf(bool? c1) => c1 is null ? 2 : (c1.Value ? 1 : 0);

    private static bool? ShotC1Of(int key) => key == 2 ? null : key == 1;

    /// <summary>そのtickに自機が無敵か。読めなければ<c>null</c>。</summary>
    /// <remarks>判定は<see cref="PlayerInvincible.CanBeHit"/>。毎tick呼ばれるので作成済みの結果を返す。</remarks>
    public bool? InvAt(int i) =>
        (uint)i < (uint)_invFlags.Length ? _invFlags[i] : null;

    /// <summary>この被弾窓にある無敵の区間の数。</summary>
    public int InvSpanCount => _invSpans.Count;

    /// <summary>当たった敵の枠と、その敵が枠にいた区間。1体に特定できなければ<c>null</c>。</summary>
    /// <remarks>
    /// 枠は使い回されるので別の敵と区別するために区間を持つ。
    /// <c>Span</c>が<c>null</c>なのは被弾のtickに枠が空だった場合で、描画では区間を制限しない。
    /// </remarks>
    public (int Slot, (int Start, int End)? Span)? HitEnemy { get; private set; }

    /// <summary><see cref="HitEnemy"/>を求める。体当たりで、ゲームの値から1体に特定できたときに入る。</summary>
    private void ResolveHitEnemy()
    {
        HitEnemy = null;
        var w = _window;
        var set = _hitSet;
        if (w is null || set is null) return;
        if (set.Type != HitTypeKind.Contact || set.ResolvedSlot is not int slot) return;
        HitEnemy = (slot, SlotSegments.At(w, slot, AnswerIndex));
    }

    /// <summary>当たったレーザーの枠と、そのレーザーが枠にあった区間。1本に特定できなければ<c>null</c>。</summary>
    /// <remarks>位置関係で選んだレーザーは推定なので入れない。</remarks>
    public (int Slot, (int Start, int End)? Span)? HitLaser { get; private set; }

    /// <summary><see cref="HitLaser"/>を求める。</summary>
    private void ResolveHitLaser()
    {
        HitLaser = null;
        var w = _window;
        var set = _hitSet;
        if (w is null || set is null) return;
        if (set.Type != HitTypeKind.Laser || set.ResolvedSlot is not int slot) return;
        HitLaser = (slot, SlotSegments.At(w, slot, AnswerIndex));
    }

    /// <summary>当たったExの枠と、そのExが枠にあった区間。1つに特定できなければ<c>null</c>。</summary>
    public (int Slot, (int Start, int End)? Span)? HitEx { get; private set; }

    /// <summary><see cref="HitEx"/>を求める。</summary>
    /// <remarks>
    /// 体当たりの種別はExボックスと敵の両方を含む。
    /// どちらで特定したかは<see cref="HitCandidateSet.HowFromEx"/>で見分ける。
    /// </remarks>
    private void ResolveHitEx()
    {
        HitEx = null;
        var w = _window;
        var set = _hitSet;
        if (w is null || set is null) return;
        if (set.Type is not (HitTypeKind.ExCircle or HitTypeKind.Contact)) return;
        if (!set.HowFromEx || set.ResolvedSlot is not int slot) return;
        HitEx = (slot, SlotSegments.At(w, slot, HitIndex));
    }

    /// <summary><see cref="HazardCulprit"/>と<see cref="HazardCulpritEx"/>を求める。</summary>
    private void ResolveHazardCulprit()
    {
        HazardCulprit = null;
        HazardCulpritWanted = false;
        HazardCulpritEx = [];
        var w = _window;
        if (w is null) return;
        var set = _hitSet;
        HazardCulpritWanted = Events.Any(e => e.Side == Side)
            && (IsNonHitWindow || set is null || set.Confidence != HitConfidence.Resolved);
        if (!HazardCulpritWanted) return;
        HazardCulprit = HitCandidates.HazardListCulprit(w, Side);
        // 重なったExは全部入れる。枠は使い回されるので区間も持たせる。
        if (HazardCulprit is { } hc)
        {
            var exList = new List<(int, (int, int)?)>();
            foreach (var o in hc.All)
                if (o.Match is { Kind: HitCandidates.HazardMatchKind.Ex } m)
                    exList.Add((m.Slot, SlotSegments.At(w, m.Slot, hc.TickIndex)));
            HazardCulpritEx = exList;
        }
    }

    /// <summary>当たったものの軌跡。特定できていなければ候補の軌跡を全部入れる。</summary>
    /// <remarks>
    /// <c>Points</c>は被弾窓の全tickぶんの位置で、描くときにいまのtickまでを使う。
    /// <c>Fixed</c>は確定として実線で描く軌跡、<c>Est</c>は位置関係から1本に選んだレーザー。
    /// 危険物リストの重なりが対応づいた物も<c>Fixed</c>として入れる。
    /// Exの軌跡は<see cref="HitExTrail"/>と<see cref="HazardCulpritExTrail"/>に分けて持つ。
    /// </remarks>
    public IReadOnlyList<(int Slot, TrailPoint?[] Points, bool Fixed, bool Est, (int Start, int End)? Span)> HitTrails
    { get; private set; } = [];

    /// <summary>当たったものを特定できず候補もないか。<c>true</c>なら盤面に被弾の位置を×で示す。</summary>
    public bool HitHasNoCandidate { get; private set; }

    /// <summary>ゲームが記録した被弾の位置。クイック・種別不明・レーザーでは<c>null</c>。</summary>
    public HitPointAt? HitPoint { get; private set; }

    /// <summary>当たった弾の枠。弾に当たったのでなければ<c>null</c>。盤面ではサイドの色で塗る。</summary>
    public int? CulpritBulletSlot { get; private set; }

    /// <summary>当たった弾の判定の半サイズ。分からなければ<c>null</c>で、盤面には輪を描く。</summary>
    public (double HalfW, double HalfH)? CulpritHalf { get; private set; }

    /// <summary>危険物リストの重なりが対応づいた弾・敵・レーザーの枠と区間。なければ空。</summary>
    /// <remarks>
    /// 盤面では枠に輪を付けて本体の色も変える。描き方が違うので種別を持つ。
    /// ゲームの値で特定した<see cref="CulpritBulletSlot"/>とは根拠が違うので分ける。
    /// </remarks>
    public IReadOnlyList<(int Slot, HitCandidates.HazardMatchKind Kind, (int Start, int End)? Span)> HazardCulpritTrailSlots
    { get; private set; } = [];

    /// <summary><see cref="HitTrails"/>と、被弾の位置・当たった弾の情報を求める。</summary>
    private void ResolveHitTrails()
    {
        HitTrails = [];
        HitPoint = null;
        HitHasNoCandidate = false;
        CulpritBulletSlot = null;
        CulpritHalf = null;
        HazardCulpritTrailSlots = [];
        var w = _window;
        var set = _hitSet;
        if (w is null || set is null) return;
        HitPoint = HitCandidates.HitPointOf(w, Side);
        bool fixedOne = set.ResolvedSlot is not null;
        var slots = fixedOne ? new[] { set.ResolvedSlot!.Value } : [.. set.Slots];
        // 位置関係から1本に選んだレーザーがあれば候補の中で目立たせる。
        int? estSlot = null;
        if (!fixedOne && set.Type == HitTypeKind.Laser)
        {
            var laserId = HitCandidates.LaserIdentify(w, Side);
            if (laserId is { Slot: int es }
                && laserId.How is LaserHow.PivotGeometry or LaserHow.GeometryOnly)
                estSlot = es;
        }
        var outList = new List<(int, TrailPoint?[], bool, bool, (int, int)?)>(slots.Length);
        foreach (var slot in slots)
        {
            // Ex枠を渡すとTrailが例外を投げる。
            if (CoordRing.IsExSlot(slot)) continue;
            outList.Add((slot, HitCandidates.Trail(w, slot, w.TickCount - 1, at: AnswerIndex),
                         fixedOne, slot == estSlot, SlotSegments.At(w, slot, AnswerIndex)));
        }
        // 危険物リストの重なりが対応づいた物も実線で描く。
        // 候補として追加済みの枠は、同じ線を二重に描かないように足さない。
        if (HazardCulprit is { } hc)
        {
            var trailSlots = new List<(int, HitCandidates.HazardMatchKind, (int, int)?)>();
            foreach (var o in hc.All)
            {
                if (o.Match is not { } m) continue;
                if (m.Kind is not (HitCandidates.HazardMatchKind.Bullet or HitCandidates.HazardMatchKind.Enemy
                                   or HitCandidates.HazardMatchKind.Laser)) continue;
                // 枠は使い回されるので重なりを調べたtickの区間に限る。
                int seen = m.SeenAt ?? hc.TickIndex;
                var span = SlotSegments.At(w, m.Slot, seen);
                trailSlots.Add((m.Slot, m.Kind, span));
                if (!outList.Exists(x => x.Item1 == m.Slot))
                    outList.Add((m.Slot, HitCandidates.Trail(w, m.Slot, w.TickCount - 1, at: seen),
                                 true, false, span));
            }
            HazardCulpritTrailSlots = trailSlots;
        }
        HitTrails = outList;
        HitHasNoCandidate = !fixedOne && set.Slots.Count == 0;
        // 弾には位置関係の候補を作らないので枠があれば確定している。
        if (set.Type == HitTypeKind.Bullet && set.ResolvedSlot is int culprit)
        {
            CulpritBulletSlot = culprit;
            CulpritHalf = ResolveCulpritHalf(w, culprit);
        }
    }

    /// <summary>このサイドに出たExの軌跡。当たったEx（<see cref="HitEx"/>）は<see cref="HitExTrail"/>に分ける。</summary>
    public IReadOnlyDictionary<int, TrailPoint?[]> ExTrails { get; private set; } =
        new Dictionary<int, TrailPoint?[]>();

    /// <summary>Exの軌跡を求める。<see cref="HitEx"/>を使うので<see cref="ResolveHitEx"/>の後に呼ぶ。</summary>
    private void ResolveExTrails()
    {
        ExTrails = EmptyExTrails;
        HazardCulpritExTrail = [];
        HitExTrail = null;
        var w = _window;
        if (w is null || !ExItems.HasExSlots(w)) return;
        // 被弾のtickにいなかったExも含めるのでatを渡さない。
        var all = ExItems.TrailsFor(w, Side, w.TickCount - 1);
        // 危険物リストの重なりが対応づいたExは、ExTrailsにも残したまま実線の軌跡を別に作る。
        // ExTrailsの本数は検査が比べるので除かない。
        // 枠は使い回されるのでatを渡して対応づいたExの区間に限る。
        if (HazardCulprit is { } hcFull && HazardCulpritEx.Count > 0)
        {
            var exTrailList = new List<(int, TrailPoint?[])>(HazardCulpritEx.Count);
            foreach (var (slot, _) in HazardCulpritEx)
                exTrailList.Add((slot, ExItems.Trail(w, slot, w.TickCount - 1, at: hcFull.TickIndex)));
            HazardCulpritExTrail = exTrailList;
        }
        if (HitEx is { } he) HitExTrail = ExItems.Trail(w, he.Slot, w.TickCount - 1, at: HitIndex);
        ExTrails = all.Count == 0 || HitEx is not { } hitEx
            ? all
            : all.Where(kv => kv.Key != hitEx.Slot).ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    private static readonly Dictionary<int, TrailPoint?[]> EmptyExTrails = new();

    /// <summary>当たったExの軌跡。盤面では実線で描く。</summary>
    public TrailPoint?[]? HitExTrail { get; private set; }

    /// <summary>当たった弾の判定の半サイズを、被弾のtickの盤面から求める。</summary>
    /// <remarks>そのtickに弾がなければ1つ前、1つ後の順に探す。枠は使い回されるので離れたtickは探さない。</remarks>
    private (double HalfW, double HalfH)? ResolveCulpritHalf(Window w, int culpritSlot)
    {
        int Clamp(int k) => Math.Max(0, Math.Min(w.TickCount - 1, k));
        foreach (var k in new[] { Clamp(AnswerIndex), Clamp(AnswerIndex - 1), Clamp(AnswerIndex + 1) })
        {
            var got = w.BoardAt(k, Side).Bullets.FirstOrDefault(x => x.Slot == culpritSlot);
            if (got is not null && got.Kind is uint kind) return BulletHalf(kind);
        }
        return null;
    }
}
