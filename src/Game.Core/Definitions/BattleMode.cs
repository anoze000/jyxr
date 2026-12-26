using Game.Expressions;
using Game.Core.Model;

namespace Game.Core.Definitions;

// Resolved once at load time. An entry supplies the original option, never the battlefield name.
public sealed record BattleModeParameters(
    GameDifficulty? Difficulty,
    bool? RoundScaling,
    double? ExperienceMultiplier,
    IReadOnlyDictionary<string, ExpressionValue> InitialFields)
{
    public BattleDeployment? Deployment { get; init; }
    public BattleEncounter? Encounter { get; init; }
    public BattleCandidateRules? Candidates { get; init; }
    public IReadOnlyList<BattleStrategy>? Strategy { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<BattleExchange>? Exchange { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BattleAdaptation? Adaptation { get; init; }
    public BattleControl? Control { get; init; }
    public BattleObjectives? Objectives { get; init; }
    public BattleFieldRules? Field { get; init; }
}

public sealed record BattleAdaptation(string Actor, string? MirrorSkill = null, bool Refresh = false,
    string? CleanTarget = null, string? CleanBuff = null, string? SelfBuff = null);

public sealed record BattleEntry(string Id, string ModeId, string BattleId, string OptionId,
    BattleModeParameters Parameters)
{
    public BattleDefinition? Formation { get; init; }
    public Game.Core.Battle.BattleStatisticsPolicy? Statistics { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BattleRewards? Rewards { get; init; }
    public BattleSeries? Series { get; init; }
}

// Runtime identity is allocated by the session. Copies cannot reopen a concluded stage.
public sealed record BattleInstance(Guid ChallengeId, int Stage, BattleEntry Entry)
{
    public BattleSeriesPosition? SeriesPosition { get; init; }
}
