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
                    utility += BattleAiUtility.SkillBuffsForSource(context.Source, target, skill.Buffs);
            }
            else if (step is ApplyDefinedSkillEffectsStep defined)
            {
                foreach (var effect in defined.Effects)
                {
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
                                utility += BattleAiUtility.SkillBuffsForSource(context.Source, target, skill.Buffs);
                            var preview = new BattleAbilityDamageEstimateContext(
                                context.State, context.Source, target, skill, context.MoveDestination);
                            if (custom.EstimateAbilityDamage(preview) is int damage && damage > 0)
                            {
                                damages ??= [];
                                damages[target] = damages.GetValueOrDefault(target) + damage;
                            }
                            utility += Sign(target) * (custom.Invocation.EstimateAbilityUtility?.Invoke(preview) ?? 0d);
                        }
                        else
                        {
                            utility += Sign(target) * BattleAiUtility.Effect(target, effect);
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
                if (context.State.AreEnemies(context.Source, target))
                {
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

        int Sign(BattleUnit target) => context.State.AreEnemies(context.Source, target) ? -1 : 1;
    }
}
