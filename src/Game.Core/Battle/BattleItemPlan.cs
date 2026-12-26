using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Core.Battle;

public sealed class BattleItemPlan
{
    private readonly BattleState _state;
    private readonly BattleActionContext? _action;
    private readonly GridPosition _origin;
    private readonly BattleTargetPlan _plan;
    private readonly BattleCommandFailure? _invalid;
    public BattleUnit Source { get; }
    public ItemDefinition Item { get; }
    public GridPosition Center { get; }
    public IReadOnlyList<GridPosition> Cells => _plan.Cells;
    public IReadOnlyList<string> PreviewIds { get; }

    internal BattleItemPlan(BattleState state, BattleUnit source, ItemDefinition item, GridPosition center)
    {
        _state = state;
        _action = state.CurrentAction;
        _origin = source.Position;
        Source = source;
        Item = item;
        Center = center;
        var area = item.Access?.Area;
        var policy = area?.Policy ?? new();
        _invalid = CenterFailure();
        IReadOnlyList<GridPosition> cells = _invalid != null ? [] :
            BattleItemTargeting.Coverage(state, item, _origin, center, source.Facing);
        _plan = new(state, cells, policy, unit => Source.IsAlive &&
            BattleItemTargeting.CheckRecipient(state, source, unit, item) == null);
        PreviewIds = Array.AsReadOnly(_plan.Targets().Select(t => t.Id).ToArray());
    }

    private BattleCommandFailure? CenterFailure()
    {
        if (!_state.Grid.Contains(Center)) return new(BattleCommandFailureReason.InvalidItemTarget);
        if (Item.Access?.Area is not { } area)
            return _state.GetUnitAt(Center) is { } unit ? BattleItemTargeting.Check(_state, Source, unit, Item)
                : new(BattleCommandFailureReason.InvalidItemTarget);
        if (_origin.ManhattanDistanceTo(Center) > area.Range ||
            !BattleSpace.AllowsCenter(_state, Source, _origin, Center, area.Policy))
            return new(BattleCommandFailureReason.InvalidItemTarget);
        return null;
    }

    internal IEnumerable<BattleUnit> Targets() => _plan.Targets();

    public BattleCommandFailure? Check(BattleState state)
    {
        if (state != _state || state.CurrentAction != _action || Source.Position != _origin ||
            state.GetUnitAt(_origin) != Source) return new(BattleCommandFailureReason.InvalidItemTarget);
        if ((_invalid ?? CenterFailure()) is { } failure) return failure;
        if (Targets().Any()) return null;
        int? least = null;
        foreach (var cell in Cells)
            if (state.GetUnitAt(cell) is { } unit &&
                BattleItemTargeting.CheckRecipient(state, Source, unit, Item)?.RemainingTurns is int turns &&
                (least == null || turns < least)) least = turns;
        return least == null ? new(BattleCommandFailureReason.NoItemRecipients)
            : new(BattleCommandFailureReason.ItemOnCooldown, least);
    }
}
