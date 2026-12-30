namespace TH09.Rules;

/// <summary>数えるイベント1件（<c>events</c>の<c>event_type</c>とサイド）。</summary>
public readonly record struct RoundEvent(string Type, int? Side);

/// <summary>カードアタックなどの回数を、マッチのイベントの並びからラウンドごと・サイドごとに数える。</summary>
/// <remarks>
/// イベントは<c>event_id</c>の順に渡す。<c>ROUND_COMPLETED</c>をラウンドの区切りにする。
/// イベントに入っている<c>value</c>はマッチを通した累計でラウンドごとの回数にならない。そのためイベントの件数を数える。
/// </remarks>
public sealed class RoundEventFold
{
    public const string RoundCompleted = "ROUND_COMPLETED";
    public const string Spell = "SPELL_ATTACK";
    public const string Boss = "BOSS_ATTACK";
    public const string Reversal = "BOSS_REVERSAL";

    /// <summary>1ラウンドの配列の長さ。位置は<c>(サイド - 1) * 3 + 種別</c>で、種別は0 = <see cref="Spell"/>、1 = <see cref="Boss"/>、2 = <see cref="Reversal"/>。</summary>
    public const int Width = 6;

    /// <summary>終わったラウンドごとの回数。並びは<see cref="Width"/>を参照。</summary>
    public IReadOnlyList<int[]> Rounds { get; }

    /// <summary>最後の<see cref="RoundCompleted"/>より後の回数。どのラウンドのものか決められない。</summary>
    public IReadOnlyList<int> Residue { get; }

    /// <summary>数える対象のイベントが1件でもあったか。</summary>
    public bool AnyAttack { get; }

    /// <summary>サイドごとに、k番目の<see cref="Spell"/>が何番目のラウンドで起きたか（どちらも0始まり）。配列の0が1P、1が2P。</summary>
    public IReadOnlyList<int>[] SpellRounds { get; }

    /// <summary><see cref="Boss"/>について<see cref="SpellRounds"/>と同じもの。</summary>
    public IReadOnlyList<int>[] BossRounds { get; }

    public bool HasResidue => Residue.Any(v => v != 0);

    private RoundEventFold(List<int[]> rounds, int[] residue, bool anyAttack, List<int>[] spell, List<int>[] boss)
    {
        Rounds = rounds;
        Residue = residue;
        AnyAttack = anyAttack;
        SpellRounds = spell;
        BossRounds = boss;
    }

    public static RoundEventFold Of(IEnumerable<RoundEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var rounds = new List<int[]>();
        var current = new int[Width];
        var any = false;
        var spellRounds = new List<int>[] { [], [] };
        var bossRounds = new List<int>[] { [], [] };
        var roundIndex = 0;

        foreach (var e in events)
        {
            if (string.Equals(e.Type, RoundCompleted, StringComparison.Ordinal))
            {
                rounds.Add(current);
                current = new int[Width];
                roundIndex++;
                continue;
            }
            if (e.Side is not (1 or 2)) continue;
            var side = e.Side.Value;
            var kind = e.Type switch
            {
                Spell => 0,
                Boss => 1,
                Reversal => 2,
                _ => -1,
            };
            if (kind < 0) continue;
            if (kind == 0) spellRounds[side - 1].Add(roundIndex);
            if (kind == 1) bossRounds[side - 1].Add(roundIndex);
            current[(side - 1) * 3 + kind]++;
            any = true;
        }
        return new RoundEventFold(rounds, current, any, spellRounds, bossRounds);
    }
}
