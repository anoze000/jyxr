using Game.Core.Definitions;
using Game.Core.Abstractions;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

internal sealed class BattleAbilityEffectContext(
    BattleEngine engine,
    BattleState state,
    BattleUnit source,
    IReadOnlyList<BattleUnit> targets,
    SkillInstance skill,
    IRandomService random,
    bool appliesSkillBuffsOnHit,
    BattleSkillPayment? payment) : IBattleAbilityEffectContext
{
    public BattleUnit Source { get; } = source;

    public SkillInstance Skill { get; } = skill;

    public IReadOnlyList<BattleUnit> Targets { get; } = targets;

    public IRandomService Random { get; } = random;

    public BattleExecutionScope? ExecutionScope => state.CurrentExecutionScope;

    public bool IsCellAvailable(GridPosition position, BattleUnit movingUnit) =>
        state.Grid.IsWalkable(position) && !state.IsOccupied(position, movingUnit.Id);

    private bool Observe(BattleUnit target, bool applied)
    {
        if (applied) payment?.OnSuccess(target.Id);
        return applied;
    }

    public bool TryRelocate(BattleUnit target, GridPosition destination) =>
        Observe(target, BattleEngine.TryRelocateByEffect(state, target, destination));

    public bool ApplyBuff(BattleUnit target, BuffDefinition buff, int level, int duration) =>
        Observe(target, engine.ApplyBuffByEffect(state, Source, target, buff, level, duration));

    public int ApplyHpRecovery(BattleUnit target, int amount)
    {
        var actual = engine.ApplyDirectHpRecovery(state, Source, target, amount);
        Observe(target, actual > 0);
        return actual;
    }

    public int ApplyDamage(BattleUnit target, int amount, BattleDamageSpec spec)
    {
        var hit = engine.ApplyDamage(state, Source, target, spec, Skill, amount, detail: Skill.Id,
            payment: spec.Origin == BattleDamageOrigin.Skill ? payment : null);
        if (appliesSkillBuffsOnHit && hit.IsHitConfirmed && !hit.SuppressHitEffects)
            engine.ApplySkillBuffs(state, Source, hit.Target, Skill.Buffs, payment);
        return hit.ActualAmount;
    }
}
