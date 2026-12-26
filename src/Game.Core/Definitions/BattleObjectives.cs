using Game.Core.Model;

namespace Game.Core.Definitions;

public enum ObjectiveResult { Win, Lose, Draw, Timeout }
public enum SurrenderPolicy { Lose, Draw, Disabled }
public enum ObjectiveCheck { Any, Start, Tick, ActionStart, Move, ActionEnd, Surrender }
public enum ObjectiveKind { Ticks, Rounds, Actions, Alive, Defeated, Count, Occupy, Phase }

// Ordered by descending priority; ties preserve the declaration order within one entry.
public sealed record BattleObjectives(IReadOnlyList<BattleObjective> Rules, SurrenderPolicy Surrender);
public sealed record BattleObjective(string Id, string Reason, int Priority, ObjectiveResult Result,
    ObjectiveCheck At, bool RequireAll, IReadOnlyList<ObjectiveCondition> Conditions);
public sealed record ObjectiveCondition(ObjectiveKind Kind, string? Target = null,
    int Value = 0, int Minimum = 0, int Maximum = int.MaxValue,
    IReadOnlySet<GridPosition>? Positions = null);
