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
    bool appliesSkillBuffsOnHit) : IBattleAbilityEffectContext
{
    public BattleUnit Source { get; } = source;

    public SkillInstance Skill { get; } = skill;

    public IReadOnlyList<BattleUnit> Targets { get; } = targets;

    public IRandomService Random { get; } = random;

    public BattleExecutionScope? ExecutionScope => state.CurrentExecutionScope;

    public bool IsCellAvailable(GridPosition position, BattleUnit movingUnit) =>
        state.Grid.IsWalkable(position) && !state.IsOccupied(position, movingUnit.Id);

    public bool TryRelocate(BattleUnit target, GridPosition destination) =>
        BattleEngine.TryRelocateByEffect(state, target, destination);

    public bool ApplyBuff(BattleUnit target, BuffDefinition buff, int level, int duration) =>
        engine.ApplyBuffByEffect(state, Source, target, buff, level, duration);

    public int ApplyHpRecovery(BattleUnit target, int amount) =>
        engine.ApplyDirectHpRecovery(state, Source, target, amount);

    public int ApplyDamage(BattleUnit target, int amount, BattleDamageSpec spec)
    {
        var hit = engine.ApplyDamage(state, Source, target, spec, Skill, amount, detail: Skill.Id);
        if (appliesSkillBuffsOnHit && hit.IsHitConfirmed && !hit.SuppressHitEffects)
            engine.ApplySkillBuffs(state, Source, hit.Target, Skill.Buffs);
        return hit.ActualAmount;
    }
}
