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
}

public sealed record BattleDamageEstimate(
    BattleUnit Target,
    int Damage,
    bool IsEnemy,
    bool IsKill);
