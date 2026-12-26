using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

// One decision only: movement is hypothetical until the engine commits it.
internal sealed class BattleAiEvaluationContext
{
    private readonly BattleState _state;
    private readonly BattleUnit _source;
    private readonly Dictionary<GridPosition, BattleUnit> _others = [];
    private readonly List<GridPosition> _enemyPositions = [];

    public BattleAiEvaluationContext(BattleState state, BattleUnit source)
    {
        _state = state;
        _source = source;
        foreach (var unit in state.Units)
        {
            if (unit == source || !unit.IsAlive) continue;
            _others.Add(unit.Position, unit);
            if (BattleState.AreEnemies(source, unit)) _enemyPositions.Add(unit.Position);
        }
    }

    public int NearestEnemy(GridPosition destination)
    {
        if (_enemyPositions.Count == 0) return 0;
        var min = int.MaxValue;
        foreach (var position in _enemyPositions)
            min = Math.Min(min, destination.ManhattanDistanceTo(position));
        return min;
    }

    internal BattleUnit? Occupant(GridPosition destination, GridPosition cell) =>
        cell == destination ? _source : _others.GetValueOrDefault(cell);

    internal BattleFacing FacingAt(GridPosition destination) =>
        destination.X.CompareTo(_source.Position.X) switch
        {
            -1 => BattleFacing.Left,
            1 => BattleFacing.Right,
            _ => _source.Facing
        };

    public IReadOnlyList<BattleUnit> PrimaryTargets(
        SkillInstance skill, GridPosition destination, GridPosition target, int impactSize, out bool hasEnemy)
    {
        var facing = FacingAt(destination);
        List<BattleUnit>? targets = null;
        hasEnemy = false;
        foreach (var position in BattleSkillTargeting.Impact(
                     _state, skill, destination, target, impactSize, facing))
        {
            var unit = Occupant(destination, position);
            if (unit is null || !BattleSkillTargeting.ShouldIncludeTarget(_state, _source, unit, skill)) continue;
            (targets ??= []).Add(unit);
            hasEnemy |= BattleState.AreEnemies(_source, unit);
        }
        return targets ?? (IReadOnlyList<BattleUnit>)Array.Empty<BattleUnit>();
    }
}
