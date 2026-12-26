using Game.Core.Model;

namespace Game.Core.Definitions;

// Immutable, shared by entries. The mutable counters, roster and current phase belong to BattleState.
public sealed record BattleFieldRules(
    string Initial,
    IReadOnlyList<FieldModifier> Always,
    IReadOnlyDictionary<string, IReadOnlyList<FieldModifier>> Phases,
    IReadOnlyList<FieldEvent> Events);

public sealed record FieldModifier(
    string Target,
    IReadOnlyDictionary<StatType, int> Stats,
    IReadOnlySet<string> DisabledSkills,
    IReadOnlySet<string> DisabledSources);

public enum FieldTrigger { Start, Tick, BelowHp, Defeated }

public sealed record FieldEvent(
    string Id, FieldTrigger When, string? Watch, int Value, int Limit, string? From, string? To,
    IReadOnlyList<FieldReinforcement> Reinforcements);

public sealed record FieldReinforcement(
    CharacterDefinition Template, int Team, int Facing, IReadOnlyList<GridPosition> Positions);
