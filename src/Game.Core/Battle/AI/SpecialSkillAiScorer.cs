using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed class SpecialSkillAiScorer : IBattleSkillAiScorer
{
    public bool CanScore(SkillInstance skill) => skill is SpecialSkillInstance;

    public BattleSkillAiEvaluation Score(BattleSkillAiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var skill = context.Skill as SpecialSkillInstance
            ?? throw new InvalidOperationException("Special skill scorer requires a special skill.");
        var plan = context.Plan ?? BattleSkillExecutionPlanFactory.Create(skill);
        var utility = 0d;
        Dictionary<BattleUnit, int>? damages = null;

        foreach (var step in plan.Steps)
        {
            if (step is ApplySkillBuffsStep)
            {
                foreach (var target in context.Targets)
                    utility += BattleAiUtility.SkillBuffsForSource(context.Source, target, skill.Buffs, context.Values);
            }
            else if (step is ApplyDefinedSkillEffectsStep defined)
            {
                foreach (var effect in defined.Effects)
                {
                    if (effect is ReviveEffect revive)
                    {
                        var rows = context.State.PreviewRevival(context.Source, revive,
                            context.TargetPosition, context.MoveDestination);
                        double value = rows.Sum(r => (double)r.Hp);
                        var divisor = revive.Pick == 0 && rows.Count > 0 ? rows.Count : 1;
                        utility += value / divisor;
                        if (context.Values != null)
                            foreach (var row in rows)
                                context.Values.Include(context.State.GetUnit(row.Fallen.UnitId),
                                    (double)row.Hp / divisor, healing: true);
                        continue;
                    }
                    var targets = BattleUnitSelectorResolver.ResolveSkillEffect(
                        context.State, context.Source, context.Targets, effect, context.MoveDestination);
                    if (targets.Count == 0) continue;

                    if (effect is CustomAbilityBattleEffectDefinition ability &&
                        ability.Invocation.CastHpCost?.Invoke(context.Source) is int cost && cost > 0)
                    {
                        damages ??= [];
                        damages[context.Source] = damages.GetValueOrDefault(context.Source) + cost;
                    }
                    foreach (var target in targets)
                    {
                        if (effect is CustomAbilityBattleEffectDefinition custom)
                        {
                            if (custom.Invocation.AppliesSkillBuffsOnHit)
                                utility += BattleAiUtility.SkillBuffsForSource(context.Source, target, skill.Buffs, context.Values);
                            var preview = new BattleAbilityDamageEstimateContext(
                                context.State, context.Source, target, skill, context.MoveDestination);
                            if (custom.EstimateAbilityDamage(preview) is int damage && damage > 0)
                            {
                                damages ??= [];
                                damages[target] = damages.GetValueOrDefault(target) + damage;
                            }
                            var benefit = Sign(target) * (custom.Invocation.EstimateAbilityUtility?.Invoke(preview) ?? 0d);
                            utility += benefit;
                            context.Values?.Include(target, benefit);
                        }
                        else
                        {
                            var benefit = Sign(target) * BattleAiUtility.Effect(target, effect, context.Source);
                            utility += benefit;
                            context.Values?.Include(target, benefit, effect is AddHpBattleEffectDefinition { Value: > 0 });
                        }
                    }
                }
            }
        }

        var enemyDamage = 0;
        var allyDamage = 0;
        var enemyKills = 0;
        var allyKills = 0;
        var enemyHitCount = 0;
        if (damages is not null)
        {
            foreach (var (target, damage) in damages)
            {
                if (BattleState.AreEnemies(context.Source, target))
                {
                    context.Values?.Include(target, damage);
                    enemyDamage += damage;
                    enemyHitCount++;
                    if (damage >= target.Hp) enemyKills++;
                }
                else
                {
                    allyDamage += damage;
                    if (damage >= target.Hp) allyKills++;
                }
            }
        }
        return new BattleSkillAiEvaluation(enemyDamage, allyDamage, enemyKills, allyKills, enemyHitCount, utility);

        int Sign(BattleUnit target) => BattleState.AreEnemies(context.Source, target) ? -1 : 1;
    }
}
