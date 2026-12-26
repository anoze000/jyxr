using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed class BattleDamageEstimator
{
    private readonly IBattleDamageCalculator _damageCalculator;

    public BattleDamageEstimator(IBattleDamageCalculator? damageCalculator = null)
    {
        _damageCalculator = damageCalculator ?? new BattleDamageCalculator();
    }

    public BattleDamageEstimate Estimate(
        BattleUnit source, BattleUnit target, SkillInstance skill, BattleRuleSettings? rules = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(skill);

        if (SkillDamagePlan.For(skill) is { } plan)
            return EstimateStages(source, target, skill, plan, rules);
        var context = _damageCalculator.CreateSkillDamageContext(new BattleDamageContext(source, target, skill, rules));
        var result = _damageCalculator.EstimateSkillDamage(context);
        var multiplier = BattleDamageRules.GetSkillDamageMultiplier(source, target);
        var damage = (int)Math.Floor(result.Amount * multiplier);
        return new BattleDamageEstimate(
            target,
            damage,
            IsEnemy: source.Team != target.Team,
            IsKill: damage >= target.Hp);
    }

    // Read-only expected attack and block. Assume hits, no reaction hooks and no change of position.
    private BattleDamageEstimate EstimateStages(BattleUnit source, BattleUnit target, SkillInstance skill,
        SkillDamagePlan plan, BattleRuleSettings? rules)
    {
        var stages = new List<DamageStageEstimate>();
        DamageSample? sample = null;
        var multiplier = BattleDamageRules.GetSkillDamageMultiplier(source, target);
        int hp = target.Hp, previous = 0;
        long total = 0;
        for (var i = 0; i < plan.Hits.Count && hp > 0; i++)
        {
            var stage = plan.Hits[i];
            if (sample == null || stage.Refresh)
                sample = new(_damageCalculator.CreateSkillDamageContext(new(source, target, skill, rules)), i + 1, hp);
            var inputs = sample.Read(stage.Formula, _damageCalculator, preview: true);
            int request = stage.Formula.Evaluate(inputs, i + 1, previous, multiplier);
            int full = stage.Resolve(request, false);
            int blocked = stage.Resolve(request, true);
            int estimated = (int)Math.Floor(full + stage.BlockChance * (blocked - full));
            previous = Math.Min(hp, estimated);
            hp -= previous;
            total += estimated;
            stages.Add(new(i + 1, request, estimated, inputs));
        }
        return new(target, (int)Math.Min(total, int.MaxValue), source.Team != target.Team, hp == 0)
        {
            Stages = stages.AsReadOnly()
        };
    }
}

public sealed record DamageStageEstimate(int Index, int Requested, int Estimated, DamageSnapshot Snapshot);

public sealed record BattleDamageEstimate(
    BattleUnit Target,
    int Damage,
    bool IsEnemy,
    bool IsKill)
{
    public IReadOnlyList<DamageStageEstimate> Stages { get; init; } = [];
}
