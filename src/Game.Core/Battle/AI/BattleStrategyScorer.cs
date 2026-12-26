using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed partial class BattleState
{
    public BattleStrategy? StrategyFor(BattleUnit actor) =>
        RuleSettings.Instance?.Entry.Parameters.Strategy?.FirstOrDefault(row =>
            (row.Phase == null || row.Phase == FieldPhase) && MatchesCombatant(actor, row.Actor));
}

// Value-only explanation. Rank is an ordering key, never a contribution to Total.
public sealed record BattleDecisionScore(string Strategy, int? Rank, double Damage, double Healing,
    double Utility, double Area, double Priority, double Collateral, double Cost, double Multiplier,
    double Movement, double Risk, double? SpecialBase, double? CenterValue = null)
{
    public double Effect => (CenterValue ?? SpecialBase ?? (Damage + Healing + Utility + Area + Priority - Collateral)) * Multiplier;
    public double Total => Effect - Cost + Movement - Risk;
    public bool WorthUsing => double.IsFinite(Total) && Effect > Cost && Total > 0;
}

// One collector per scored centre. Do not count an uninjured bystander as a priority heal.
internal sealed class BattleTargetValues
{
    private readonly HashSet<BattleUnit> _beneficiaries = [];
    internal IEnumerable<BattleUnit> Beneficiaries => _beneficiaries;
    internal double Healing { get; private set; }

    internal void Include(BattleUnit unit, double benefit, bool healing = false)
    {
        if (benefit > 0) _beneficiaries.Add(unit);
        if (healing) Healing += benefit;
    }
}

internal sealed class BattleStrategyScorer
{
    private readonly BattleStrategy _rule;
    private readonly BattleUnit[] _enemies;
    private readonly GridPosition[] _anchors;
    private readonly HashSet<BattleUnit> _preferred;
    private readonly HashSet<BattleUnit> _intercept;
    private readonly double _special;
    private readonly Dictionary<GridPosition, (double Move, double Risk)> _positions = [];

    internal BattleStrategyScorer(BattleState state, BattleUnit actor, BattleStrategy rule)
    {
        _rule = rule;
        var living = state.GetLivingUnits();
        _enemies = living.Where(u => BattleState.AreEnemies(actor, u)).ToArray();
        _anchors = rule.Post is { } post ? [post] :
            rule.Protect == null ? [] : living.Where(u => u != actor && u.Team == actor.Team &&
                state.MatchesCombatant(u, rule.Protect)).Select(u => u.Position).ToArray();
        _preferred = rule.Focus == null ? [] : living.Where(u => state.MatchesCombatant(u, rule.Focus)).ToHashSet();
        _intercept = _enemies.Where(e => _anchors.Any(p => p.ManhattanDistanceTo(e.Position) <= rule.Radius)).ToHashSet();
        if (rule.SpecialBase is { } b)
            _special = living.Sum(u => u.MaxHp *
                (u == actor ? b.SelfHp : u.Team == actor.Team ? b.AllyHp : b.EnemyHp));
    }

    internal static int? PreRank(SkillInstance skill, BattleSkillRank? rank)
    {
        if (rank == null || skill is SpecialSkillInstance) return null;
        var s = rank.Shape;
        var shape = s == null ? 0 : skill.ImpactType switch
        {
            SkillImpactType.SingleTarget => s.Single,
            SkillImpactType.Plus => s.Plus,
            SkillImpactType.Star => s.Star,
            SkillImpactType.Line => s.Line,
            SkillImpactType.Square => s.Square,
            SkillImpactType.Fan => s.Fan,
            SkillImpactType.Ring => s.Ring,
            SkillImpactType.X => s.X,
            SkillImpactType.Cleave => s.Cleave,
            _ => 0
        };
        var factor = skill.IsHarmony ? rank.Harmony : 1 + Math.Abs(skill.Affinity) * rank.Affinity;
        double raw = skill.Power * factor + skill.RageCost * rank.Rage + skill.Cooldown * rank.Cooldown + shape;
        if (skill.Loan != null) raw *= rank.Borrowed;
        return double.IsNaN(raw) ? 0 : (int)Math.Clamp(raw, 0, int.MaxValue);
    }

    private (double Move, double Risk) Position(BattleTurnCandidate candidate)
    {
        var p = candidate.Plan.MoveDestination;
        if (_positions.TryGetValue(p, out var cached)) return cached;
        var w = _rule.Scale;
        double move = -w.Move * candidate.MoveCost;
        if (w.Guard != 0 && _anchors.Length > 0) move -= w.Guard * _anchors.Min(p.ManhattanDistanceTo);
        if (_rule.PreferredDistance is int desired && _enemies.Length > 0)
            move -= w.Distance * Math.Abs(candidate.DistanceToNearestEnemy - desired);
        var risk = w.Risk == 0 ? 0 : w.Risk * _enemies.Count(e => e.Position.ManhattanDistanceTo(p) == 1);
        return _positions[p] = (move, risk);
    }

    internal BattleTurnCandidate Evaluate(BattleTurnCandidate c, BattleTargetValues? values = null,
        int? rank = null, int mp = 0, double? centerValue = null)
    {
        var plan = c.Plan;
        var skill = plan.Snapshot?.Skill;
        var item = plan.Snapshot?.Item?.Definition;
        var w = _rule.Scale;
        var (movement, risk) = Position(c);
        var healing = values?.Healing ?? 0;
        double priority = 0;
        if (values != null)
            foreach (var unit in values.Beneficiaries)
            {
                if (_preferred.Contains(unit)) priority += w.Focus;
                if (_intercept.Contains(unit)) priority += w.Intercept;
            }
        var cost = skill != null
            ? mp * w.Mp + skill.RageCost * w.Rage + (SkillBudget.For(skill)?.NextCooldown(skill) ?? skill.Cooldown) * w.Cooldown
            : item == null ? 0 : (item.ConsumeOnUse ? w.Item : 0) + item.Cooldown * w.Cooldown;
        double? specialBase = skill is SpecialSkillInstance && _special > 0 && _rule.SpecialBase?.Skill == skill.Id
            ? _special : null;
        var score = new BattleDecisionScore(_rule.Id, rank,
            c.EnemyDamage * w.Damage + c.EnemyKills * w.Kill, healing * w.Heal, (c.Score - healing) * w.Utility,
            Math.Max(0, c.EnemyHitCount - 1) * w.Area, priority,
            c.AllyDamage * w.FriendlyFire + c.AllyKills * w.AllyDeath, cost,
            skill?.Loan == null ? 1 : w.Borrowed, movement, risk, specialBase, centerValue);
        return c with { Plan = plan with { Assessment = score } };
    }

    internal static bool Prefer(BattleStrategy rule, BattleTurnCandidate candidate, BattleTurnCandidate best)
    {
        var next = candidate.Plan.Assessment!;
        var current = best.Plan.Assessment!;
        if (next.Total != current.Total) return next.Total > current.Total;
        return rule.Tie switch
        {
            "shortest" => candidate.MoveCost < best.MoveCost,
            "rank" => next.Rank.GetValueOrDefault() > current.Rank.GetValueOrDefault(),
            _ => false
        };
    }
}
