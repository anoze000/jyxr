using Game.Core.Battle;

namespace Game.Presentation.Battle;

// Settings are a preference for future turns. Only a live action can grant control of this turn.
public sealed partial class BattleFlowStateMachine
{
    private BattleActionContext? _pinnedAction;
    private bool _pinnedAuto;
    private long _controlRevision;
    private bool _closed;

    public void Close() => _closed = true;
    internal bool Active => !_closed && Context.IsActive;
    internal bool MayContinue(IBattleFlowState origin) => Active && ReferenceEquals(origin, _current) &&
        Context.State is not { AcceptsCommands: false, Decision: null };

    private BattleDriver Driver(BattleUnit unit)
    {
        if (unit.Team != Context.PlayerTeam) return BattleDriver.Computer;
        var automatic = Context.IsAutoBattleEnabled;
        var state = Context.State;
        if (state?.Control == null) return automatic ? BattleDriver.Delegated : BattleDriver.Manual;
        if (state.Control.NextAction && state.CurrentAction is { } action)
        {
            if (!ReferenceEquals(action, _pinnedAction))
            {
                _pinnedAction = action;
                _pinnedAuto = automatic;
            }
            automatic = _pinnedAuto;
        }
        return state.ResolveDriver(unit, automatic);
    }

    public bool IsManual(BattleUnit unit) =>
        Driver(unit) is BattleDriver.Manual or BattleDriver.ForcedManual;

    internal readonly record struct DecisionKey(BattleState State, BattleActionContext? Action,
        long Serial, BattleUnit Unit, long Life, int Team, BattleDriver Driver, long Revision, string? Phase)
    {
        public bool SameAction(IBattleFlowContext context) =>
            ReferenceEquals(State, context.State) && ReferenceEquals(Action, State.CurrentAction) &&
            Serial == State.ActionSerial && ReferenceEquals(Unit, context.ActingUnit) &&
            Unit.LifeGeneration == Life && Unit.IsAlive;
    }

    internal DecisionKey Capture(BattleUnit unit) =>
        new(Context.State, Context.State.CurrentAction, Context.State.ActionSerial, unit, unit.LifeGeneration,
            unit.Team, Driver(unit), _controlRevision, Context.State.FieldPhase);

    internal bool IsCurrent(DecisionKey key) =>
        Active && !Context.IsSurrenderRequested && key.State.AcceptsCommands &&
        key.SameAction(Context) && key == Capture(key.Unit);

    internal void ToggleControl()
    {
        if (!Active || Context.IsSurrenderRequested || Context.State is { AcceptsCommands: false }) return;
        var unit = Context.ActingUnit;
        if (Context.State?.Control != null && unit is not { IsAlive: true } &&
            Context.State.CurrentAction != null) return;
        var before = unit == null ? (BattleDriver?)null : Driver(unit);
        Context.ToggleAutoBattle();
        if (unit != null && before != Driver(unit)) _controlRevision++;
    }

    internal Task TakeOverAsync(BattleUnit unit)
    {
        var waiting = new WaitingTimelineState();
        if (Context.State.Control?.Rollback == false || Context.State.CurrentAction?.HasMoved != true)
            return TransitionAsync(waiting);
        // A blocked return keeps the real landing cell. Neither path submits the old selection.
        return TransitionAsync(PresentingActionState.RollbackMove(unit, waiting, waiting));
    }

    internal IBattleFlowState ManualSelection(BattleUnit unit, bool confirmed = false)
    {
        if (!confirmed && Context.State.CurrentAction?.HasMoved != true) return new SelectingMoveState();
        var skill = Context.ResolveDefaultSkill(unit);
        return skill == null ? new UnitActingState() : new SelectingSkillTargetState(skill);
    }
}
