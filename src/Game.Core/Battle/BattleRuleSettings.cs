using Game.Core.Model;

namespace Game.Core.Battle;

public sealed record BattleRuleSettings
{
    public static BattleRuleSettings Neutral { get; } = new();

    public Game.Core.Definitions.BattleInstance? Instance { get; init; }
    public IReadOnlyList<Game.Core.Definitions.EnemyOrigin> EnemyOrigins { get; init; } = [];

    public long NextFieldEquipmentNumber { get; init; } = 1;
    public IReadOnlySet<string>? DeployedMemberUnits { get; init; }

    public bool EnableGuardRules { get; init; }
    public bool EnableDefeatRules { get; init; }

    public GameDifficulty Difficulty { get; init; } = GameDifficulty.Normal;

    public int Round { get; init; } = 1;

    public int PlayerTeam { get; init; } = 1;

    public double RoundEnemyAttackAddRatio { get; init; }

    public double RoundEnemyDefenceAddRatio { get; init; }

    public bool EnableRoundEnemyAttackDefenceScaling { get; init; }

    public bool EnableDifficultyDamageScaling { get; init; }

    public bool EnableDifficultyItemCooldownRules { get; init; }
}
