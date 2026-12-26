using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public enum CellOrder { Shape, Row, Near, Far }
public enum TargetSide { Default, Enemies, Allies, Self }
public enum CollisionRule { Stop, Return }
public sealed record Displacement(int Steps, bool Pull = false, CollisionRule Collision = CollisionRule.Stop);
public sealed record SpacePolicy(CellOrder Order = CellOrder.Shape, bool Sight = false,
    bool Live = false, bool Repeat = false, bool RequireOccupied = false);
public sealed record ItemArea(int Range, SkillImpactType Shape, int Size, SpacePolicy Policy,
    bool SelfOnly = false, bool InjuredOnly = false);
public sealed record SkillSpace(string Id, SpacePolicy Policy, TargetSide Side = TargetSide.Default,
    Displacement? Move = null)
{
    public static SkillSpace? For(SkillInstance skill) =>
        skill.Owner.Definition.Rules?.Spaces.GetValueOrDefault(skill.Id);
}

public static class BattleSpace
{
    // Trace centre-to-centre. A diagonal cannot cut through a blocked corner.
    public static bool Visible(BattleGrid grid, GridPosition from, GridPosition to)
    {
        if (!grid.IsWalkable(from) || !grid.IsWalkable(to)) return false;
        var dx = Math.Abs(to.X - from.X);
        var dy = Math.Abs(to.Y - from.Y);
        var sx = Math.Sign(to.X - from.X);
        var sy = Math.Sign(to.Y - from.Y);
        int x = from.X, y = from.Y, i = 0, j = 0;
        while (i < dx || j < dy)
        {
            var cross = (2L * i + 1) * dy - (2L * j + 1) * dx;
            if (cross == 0 && (grid.IsBlocked(new(x + sx, y)) || grid.IsBlocked(new(x, y + sy)))) return false;
            if (cross <= 0) { x += sx; i++; }
            if (cross >= 0) { y += sy; j++; }
            if (grid.IsBlocked(new(x, y))) return false;
        }
        return true;
    }

    internal static bool AllowsCenter(BattleState state, BattleUnit actor, GridPosition origin,
        GridPosition center, SpacePolicy policy) =>
        (!policy.Sight || Visible(state.Grid, origin, center)) &&
        (!policy.RequireOccupied || center == origin || state.IsOccupied(center, actor.Id));

    internal static IReadOnlyList<GridPosition> Cells(BattleGrid grid, GridPosition origin, GridPosition center,
        SkillImpactType shape, int size, BattleFacing facing, SpacePolicy policy)
    {
        var anchor = shape == SkillImpactType.Line ? origin : center;
        var cells = BattleEngine.EnumerateImpactPositions(origin, center, shape, size, facing, grid)
            .Where(p => grid.Contains(p) && (!policy.Sight || Visible(grid, anchor, p)));
        // Ties keep the shape's encounter order, independent of unit registration order.
        return (policy.Order switch
        {
            CellOrder.Row => cells.OrderBy(p => p.Y).ThenBy(p => p.X),
            CellOrder.Near => cells.OrderBy(p => origin.ManhattanDistanceTo(p)),
            CellOrder.Far => cells.OrderByDescending(p => origin.ManhattanDistanceTo(p)),
            _ => cells
        }).ToArray();
    }

    public static IReadOnlyList<GridPosition> PreviewMove(BattleState state, BattleUnit actor,
        BattleUnit target, Displacement move)
    {
        if (move.Steps is < 1 or > 256 || !actor.IsAlive || !target.IsAlive || actor == target || actor.Position == target.Position ||
            state.GetUnitAt(target.Position) != target || state.GetUnitAt(actor.Position) != actor) return [];
        var (dx, dy) = BattleEngine.ResolvePrimaryDirection(actor.Position, target.Position, actor.Facing);
        var path = new List<GridPosition>();
        var position = target.Position;
        for (var i = 0; i < move.Steps; i++)
        {
            position = new(position.X + (move.Pull ? -dx : dx), position.Y + (move.Pull ? -dy : dy));
            if (!state.Grid.IsWalkable(position) || state.IsOccupied(position) ||
                move.Pull && position.ManhattanDistanceTo(actor.Position) >= target.Position.ManhattanDistanceTo(actor.Position) - i)
                return move.Collision == CollisionRule.Return ? [] : path;
            path.Add(position);
        }
        return path;
    }

    // Forced movement is an effect, not a voluntary MoveTo or a paid action.
    public static BattleCommandResult<BattleActionResult> Displace(BattleState state, BattleUnit actor,
        BattleUnit target, Displacement move)
    {
        using var command = state.BeginCommand();
        var travelled = new List<GridPosition>();
        // Return is all-or-nothing: validate the full path before publishing movement facts.
        foreach (var step in PreviewMove(state, actor, target, move))
        {
            if (!actor.IsAlive || !target.IsAlive || target.Position.ManhattanDistanceTo(step) != 1 ||
                state.GetUnitAt(target.Position) != target || !BattleEngine.TryRelocateByEffect(state, target, step)) break;
            travelled.Add(step);
        }
        return travelled.Count == 0
            ? BattleCommandResult.Failed<BattleActionResult>(BattleCommandFailureReason.DestinationUnreachable, command.Complete())
            : BattleCommandResult.Succeeded(new BattleActionResult([target.Id], travelled), command.Complete());
    }
}

// Freeze geometry once. Snapshot follows the original identities only within those cells;
// live reads a cell when its turn arrives. Never buffer this enumeration before applying effects.
internal sealed class BattleTargetPlan
{
    private readonly BattleState _state;
    private readonly HashSet<GridPosition> _coverage;
    private readonly BattleUnit[]? _snapshot;
    private readonly Dictionary<BattleUnit, long>? _generations;
    private readonly Func<BattleUnit, bool> _eligible;
    private readonly bool _repeat;
    public IReadOnlyList<GridPosition> Cells { get; }

    internal BattleTargetPlan(BattleState state, IReadOnlyList<GridPosition> cells, SpacePolicy policy,
        Func<BattleUnit, bool> eligible, IReadOnlyList<BattleUnit>? orderedSnapshot = null)
    {
        _state = state;
        Cells = Array.AsReadOnly(cells.ToArray());
        _coverage = cells.ToHashSet();
        _eligible = eligible;
        _repeat = policy.Repeat;
        if (!policy.Live)
        {
            _snapshot = orderedSnapshot?.ToArray() ?? Occupants().Where(eligible).ToArray();
            if (state.RuleSettings.EnableDefeatRules)
                _generations = _snapshot.Distinct().ToDictionary(unit => unit, unit => unit.LifeGeneration);
        }
    }

    private IEnumerable<BattleUnit> Occupants()
    {
        foreach (var cell in Cells)
            if (_state.GetUnitAt(cell) is { } unit) yield return unit;
    }

    internal bool StillEligible(BattleUnit unit) => unit.IsAlive && _coverage.Contains(unit.Position) &&
        (_generations == null || _generations.GetValueOrDefault(unit, -1) == unit.LifeGeneration) &&
        _state.GetUnitAt(unit.Position) == unit && _eligible(unit);

    internal IEnumerable<BattleUnit> Targets()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var unit in _snapshot ?? Occupants())
            if (StillEligible(unit) && (_repeat || seen.Add(unit.Id)))
                yield return unit;
    }
}
