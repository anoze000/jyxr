using Game.Core.Model.Skills;

namespace Game.Core.Battle;

internal sealed class BattleSkillExecutor(
    BattleEngine engine,
    BattleEffectExecutor effectExecutor)
{
    public BattleSkillExecutionResult Execute(
        BattleState state,
        BattleUnit source,
        IReadOnlyList<BattleUnit> targets,
        BattleSkillExecutionPlan plan, BattleSkillPayment? payment,
        BattleTargetPlan? space, Displacement? move, SkillDamagePlan? damage, ImpactOpening? opening)
    {
        var result = new BattleSkillExecutionResult(source);
        // Special skills have their own effects. Process each selected target once, not once per effect.
        if (opening != null && plan.Skill is SpecialSkillInstance)
            foreach (var target in targets)
            {
                if (!state.IsCastLifeCurrent || !state.IsCastSourceCurrent()) break;
                opening.Apply(engine, state, source, target, plan.Skill);
            }
        foreach (var step in plan.Steps)
        {
            if (!state.IsCastLifeCurrent) break;
            using var stepScope = state.EnterEffect($"skill-step:{plan.Skill.Id}:{step.GetType().Name}");
            switch (step)
            {
                case ResolveSkillDamageStep:
                    engine.ExecuteSkillDamageStep(state, source, space?.Targets() ?? targets, plan.Skill,
                        result, payment, move, damage, space, opening);
                    break;
                case ApplySkillBuffsStep:
                    foreach (var target in targets)
                    {
                        foreach (var buff in plan.Skill.Buffs)
                            result.RecordTarget(BattleSkillBuffChanceResolver.Recipient(buff, source, target));
                        engine.ApplySkillBuffs(state, source, target, plan.Skill.Buffs, payment);
                    }
                    break;
                case ApplyDefinedSkillEffectsStep definedEffects:
                    ExecuteDefinedEffects(state, source, targets, plan.Skill, definedEffects.Effects, result, payment);
                    break;
                case AttemptAttackRageGainStep:
                    if (result.TargetedEnemy)
                        BattleRageGainResolver.TryGain(state, source, engine.RandomService, timing: null, detailSource: "attack");
                    break;
                default:
                    throw new NotSupportedException($"Unsupported skill execution step '{step.GetType().Name}'.");
            }
        }
        return result;
    }

    private void ExecuteDefinedEffects(
        BattleState state,
        BattleUnit source,
        IReadOnlyList<BattleUnit> targets,
        SkillInstance skill,
        IReadOnlyList<BattleEffectDefinition> effects,
        BattleSkillExecutionResult result, BattleSkillPayment? payment)
    {
        foreach (var effect in effects)
        {
            if (!state.IsCastLifeCurrent) break;
            using var effectScope = state.EnterEffect($"skill:{effect.GetType().Name}");
            result.RecordTargets(effectExecutor.ExecuteAbility(state, source, targets, effect, skill, payment));
        }
    }
}

// Track attempted recipients, even if the hit misses or a status is resisted.
internal sealed class BattleSkillExecutionResult(BattleUnit source)
{
    private readonly List<string> _targetIds = [];
    public IReadOnlyList<string> TargetIds => _targetIds;
    public bool TargetedEnemy { get; private set; }

    public void RecordTargets(IReadOnlyList<BattleUnit> targets)
    {
        foreach (var target in targets)
            RecordTarget(target);
    }

    public void RecordTarget(BattleUnit target)
    {
        TargetedEnemy |= BattleState.AreEnemies(source, target);
        if (!_targetIds.Contains(target.Id))
            _targetIds.Add(target.Id);
    }
}
