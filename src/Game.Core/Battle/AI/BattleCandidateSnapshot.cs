using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed record BattleCandidateTarget(BattleUnit Unit, long Life, int Team, GridPosition Position);

// Only valid inside this decision. Never persist or look a source up by display name.
public sealed class BattleCandidateSnapshot
{
    private readonly BattleState _state;
    private readonly BattleActionContext? _action;
    private readonly long _serial;
    private readonly BattleCandidateTarget _actor;
    private readonly string? _phase;
    private readonly BattleAiType _strategy;
    private readonly long? _revision;
    private readonly BattleCandidateTarget? _occupant;
    internal bool Occupied => _occupant != null;
    public IReadOnlyList<BattleCandidateTarget> Targets { get; }
    public SkillInstance? Skill { get; }
    public StackInventoryEntry? Item { get; }

    internal BattleCandidateSnapshot(BattleState state, BattleUnit actor, GridPosition destination,
        BattleUnit? occupant, IEnumerable<BattleUnit> targets, SkillInstance? skill = null,
        StackInventoryEntry? item = null)
    {
        _state = state;
        _action = state.CurrentAction;
        _serial = state.ActionSerial;
        _phase = state.FieldPhase;
        _strategy = actor.AiType;
        _actor = Capture(actor);
        _occupant = occupant == null ? null : Capture(occupant);
        Targets = Array.AsReadOnly(targets.Select(Capture).ToArray());
        Skill = skill;
        Item = item;
        _revision = item?.Revision;

        BattleCandidateTarget Capture(BattleUnit u) =>
            new(u, u.LifeGeneration, u.Team, u == actor ? destination : u.Position);
    }

    internal bool Matches(BattleCandidateSnapshot? fresh) =>
        fresh != null && ReferenceEquals(_state, fresh._state) && ReferenceEquals(_action, fresh._action) &&
        _serial == fresh._serial && _actor == fresh._actor && _phase == fresh._phase && _strategy == fresh._strategy &&
        _occupant == fresh._occupant && ReferenceEquals(Skill, fresh.Skill) &&
        ReferenceEquals(Item, fresh.Item) && _revision == fresh._revision &&
        Targets.SequenceEqual(fresh.Targets);

    // A self-centred spell can affect a nearby party, or a fallen unit, independently of the centre.
    internal static IEnumerable<BattleUnit> Recipients(BattleState state, BattleUnit actor, GridPosition landing,
        GridPosition center, BattleSkillExecutionPlan plan, IReadOnlyList<BattleUnit> primary)
    {
        foreach (var step in plan.Steps)
        {
            if (step is ResolveSkillDamageStep or ApplySkillBuffsStep)
                foreach (var unit in primary) yield return unit;
            if (step is not ApplyDefinedSkillEffectsStep defined) continue;
            foreach (var effect in defined.Effects)
            {
                if (effect is ReviveEffect revive)
                {
                    foreach (var row in state.PreviewRevival(actor, revive, center, landing))
                        if (row.Destination != null) yield return state.GetUnit(row.Fallen.UnitId);
                }
                else
                    foreach (var unit in BattleUnitSelectorResolver.ResolveSkillEffect(state, actor, primary, effect, landing))
                        yield return unit;
            }
        }
    }
}
