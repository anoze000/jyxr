using Game.Core.Model;

namespace Game.Core.Battle;

public sealed record BattleTurnPlan(
    string UnitId,
    GridPosition MoveDestination,
    BattleMainActionPlan MainAction)
{
    public BattleCandidateSnapshot? Snapshot { get; internal init; }
    public BattleDecisionScore? Assessment { get; internal init; }
}
