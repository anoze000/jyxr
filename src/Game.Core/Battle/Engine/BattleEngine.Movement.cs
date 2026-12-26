using Game.Core.Affix;
using Game.Core.Model;

namespace Game.Core.Battle;

public sealed partial class BattleEngine
{
    internal static bool TryRelocateByEffect(BattleState state, BattleUnit unit, GridPosition destination)
    {
        if (!unit.IsAlive || !state.Grid.IsWalkable(destination) || state.IsOccupied(destination, unit.Id))
        {
            return false;
        }

        unit.Position = destination;
        if (state.CurrentAction is { } action && action.ActingUnitId == unit.Id)
            action.CurrentPosition = destination;
        AddMessage(state, new BattleFact(BattleFactKind.Moved, unit.Id,
            detail: $"{destination.X},{destination.Y}", effectDestination: destination));
        return true;
    }

    public static IReadOnlyDictionary<GridPosition, int> GetReachablePositions(BattleState state, string unitId)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(unitId);

        var unit = state.GetUnit(unitId);
        var movePower = state.CurrentAction?.ActingUnitId == unit.Id
            ? state.CurrentAction.RemainingMovePower
            : unit.GetMovePower();

        return FindReachable(state, unit, unit.Position, movePower).Costs;
    }

    public BattleCommandResult<BattleActionResult> MoveTo(BattleState state, string unitId, GridPosition destination)
    {
        ArgumentNullException.ThrowIfNull(state);
        using var command = state.BeginCommand();
        if (ValidateActingUnit(state, unitId, requireMainActionAvailable: false) is { } failure)
        {
            return BattleCommandResult.Failed<BattleActionResult>(failure, command.Complete());
        }

        var unit = state.GetUnit(unitId);
        var context = state.CurrentAction!;
        if (context.HasCommittedMainAction)
        {
            return BattleCommandResult.Failed<BattleActionResult>(
                BattleCommandFailureReason.MainActionCommitted,
                command.Complete());
        }

        TriggerHooks(state, HookTiming.BeforeMove, unit);

        var reachable = FindReachable(state, unit, context.CurrentPosition, context.RemainingMovePower);
        if (!reachable.Costs.TryGetValue(destination, out var cost))
        {
            return BattleCommandResult.Failed<BattleActionResult>(
                BattleCommandFailureReason.DestinationUnreachable,
                command.Complete());
        }

        var path = RebuildPath(reachable.Previous, context.CurrentPosition, destination);
        context.RemainingMovePower -= cost;
        context.CurrentPosition = destination;
        context.HasMoved = context.HasMoved || destination != context.StartPosition;
        context.SetMovementTrace(path);
        UpdateFacingByMovement(unit, path);
        unit.Position = destination;

        var battleEvent = new BattleFact(BattleFactKind.Moved, unit.Id, detail: $"{destination.X},{destination.Y}");
        AddMessage(state, battleEvent);
        TriggerHooks(state, HookTiming.AfterMove, unit);
        return BattleCommandResult.Succeeded(
            new BattleActionResult([unit.Id], []), command.Commit(Game.Core.Definitions.ObjectiveCheck.Move));
    }

    public static BattleCommandResult<BattleActionResult> RollbackMove(BattleState state, string unitId)
    {
        ArgumentNullException.ThrowIfNull(state);
        using var command = state.BeginCommand();
        if (ValidateActingUnit(state, unitId, requireMainActionAvailable: false) is { } failure)
        {
            return BattleCommandResult.Failed<BattleActionResult>(failure, command.Complete());
        }

        var unit = state.GetUnit(unitId);
        var context = state.CurrentAction!;
        if (context.HasCommittedMainAction)
        {
            return BattleCommandResult.Failed<BattleActionResult>(
                BattleCommandFailureReason.MovementRollbackAfterMainAction,
                command.Complete());
        }

        if (!unit.IsAlive || !state.Grid.IsWalkable(context.StartPosition) || state.IsOccupied(context.StartPosition, unit.Id))
            return BattleCommandResult.Failed<BattleActionResult>(
                BattleCommandFailureReason.DestinationUnreachable, command.Complete());

        unit.Position = context.StartPosition;
        unit.Facing = context.StartFacing;
        context.CurrentPosition = context.StartPosition;
        context.RemainingMovePower = unit.GetMovePower();
        context.HasMoved = false;
        context.ClearMovementTrace();

        var battleEvent = new BattleFact(BattleFactKind.MovementRolledBack, unit.Id);
        AddMessage(state, battleEvent);
        return BattleCommandResult.Succeeded(
            new BattleActionResult([unit.Id], []), command.Complete());
    }

    private static Reachability FindReachable(
        BattleState state,
        BattleUnit unit,
        GridPosition start,
        int movePower)
    {
        var costs = new Dictionary<GridPosition, int>
        {
            [start] = 0,
        };
        var previous = new Dictionary<GridPosition, GridPosition>();
        var queue = new PriorityQueue<GridPosition, int>();
        queue.Enqueue(start, 0);

        while (queue.TryDequeue(out var current, out var currentCost))
        {
            if (currentCost != costs[current])
            {
                continue;
            }

            foreach (var next in current.GetOrthogonalNeighbors())
            {
                if (!state.Grid.IsWalkable(next) || state.IsOccupied(next, unit.Id))
                {
                    continue;
                }

                var nextCost = currentCost + GetStepCost(state, unit, next);
                if (nextCost > movePower)
                {
                    continue;
                }

                if (costs.TryGetValue(next, out var knownCost) && knownCost <= nextCost)
                {
                    continue;
                }

                costs[next] = nextCost;
                previous[next] = current;
                queue.Enqueue(next, nextCost);
            }
        }

        return new Reachability(costs, previous);
    }

    private static int GetStepCost(BattleState state, BattleUnit unit, GridPosition destination)
    {
        var cost = 1;
        if (unit.HasTrait(TraitId.IgnoreZoneOfControl))
        {
            return cost;
        }

        var entersEnemyZone = destination.GetOrthogonalNeighbors()
            .Select(neighbor => state.GetUnitAt(neighbor, unit.Id))
            .Any(other => other is not null && BattleState.AreEnemies(unit, other));
        return entersEnemyZone ? cost + 1 : cost;
    }

    private static List<GridPosition> RebuildPath(
        IReadOnlyDictionary<GridPosition, GridPosition> previous,
        GridPosition start,
        GridPosition destination)
    {
        if (destination == start)
        {
            return [];
        }

        var path = new List<GridPosition>();
        var current = destination;
        path.Add(current);
        while (current != start)
        {
            current = previous[current];
            if (current != start)
            {
                path.Add(current);
            }
        }

        path.Reverse();
        return path;
    }

    private sealed record Reachability(
        IReadOnlyDictionary<GridPosition, int> Costs,
        IReadOnlyDictionary<GridPosition, GridPosition> Previous);
}
