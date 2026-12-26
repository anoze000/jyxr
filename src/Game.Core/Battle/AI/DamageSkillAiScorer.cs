using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed class DamageSkillAiScorer : IBattleSkillAiScorer
{
    private readonly BattleDamageEstimator _damageEstimator;

    public DamageSkillAiScorer(BattleDamageEstimator? damageEstimator = null)
    {
        _damageEstimator = damageEstimator ?? new BattleDamageEstimator();
    }

    public bool CanScore(SkillInstance skill)
    {
        ArgumentNullException.ThrowIfNull(skill);
        return skill is not SpecialSkillInstance && (skill.Power > 0d || SkillDamagePlan.For(skill) != null);
    }

    public BattleSkillAiEvaluation Score(BattleSkillAiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var enemyDamage = 0;
        var allyDamage = 0;
        var enemyKills = 0;
        var allyKills = 0;
        var enemyHitCount = 0;
        var utility = 0d;

        // A confirmed lethal guard or displacement can invalidate a raw formula kill.
        // Do this once for the whole cast, never once per recipient.
        var projection = context.State.RuleSettings.EnableGuardRules && context.Targets.Count != 0 &&
            SkillDamagePlan.For(context.Skill) is { } plan && plan.Hits.All(static stage => !stage.Formula.NeedsRoll &&
                stage.BlockChance is 0 or 1)
            ? BattleEngine.Forecast(context.State, context.Source, context.Skill, context.MoveDestination,
                context.TargetPosition, null) : null;
        foreach (var target in context.Targets)
        {
            var estimate = projection is { Resolved: true }
                ? new BattleDamageEstimate(target,
                    (int)Math.Min(int.MaxValue, projection.Facts.Where(f => f.UnitId == target.Id &&
                        f.Damage?.SourceUnitId == context.Source.Id).Sum(f => (long)f.Damage!.Amount)),
                    context.Source.Team != target.Team, !projection.Units.First(u => u.Id == target.Id).Alive)
                : _damageEstimator.Estimate(context.Source, target, context.Skill, context.State.RuleSettings);
            if (context.Skill.Buffs.Count > 0)
                utility += BattleAiUtility.SkillBuffsForSource(context.Source, target, context.Skill.Buffs, context.Values);
            if (estimate.IsEnemy)
            {
                context.Values?.Include(target, estimate.Damage);
                enemyDamage = (int)Math.Min(int.MaxValue, (long)enemyDamage + estimate.Damage);
                if (estimate.Damage > 0)
                {
                    enemyHitCount++;
                }

                if (estimate.IsKill)
                {
                    enemyKills++;
                }
            }
            else
            {
                allyDamage = (int)Math.Min(int.MaxValue, (long)allyDamage + estimate.Damage);
                if (estimate.IsKill)
                {
                    allyKills++;
                }
            }
        }

        return new BattleSkillAiEvaluation(
            enemyDamage,
            allyDamage,
            enemyKills,
            allyKills,
            enemyHitCount,
            utility);
    }
}
