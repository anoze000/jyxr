using Game.Core.Model;

namespace Game.Core.Definitions;

// Slot order is the battlefield's randomParticipants order. Reusing a pool never shares a runtime character.
public sealed record BattleEncounter(
    IReadOnlyList<EnemyPool> Slots, bool Unique, int Retries, bool DrawFixed);

public sealed record EnemyPool(
    string Id,
    IReadOnlyList<EnemyChoice> Templates,
    string? Fallback,
    IReadOnlyList<EnemyChoice> Talents,
    int TalentCount,
    bool AllowFewerTalents,
    int LevelBonus,
    int SkillBonus,
    IReadOnlyDictionary<StatType, int> Stats);

public sealed record EnemyChoice(string Id, int Weight, GameDifficulty? Difficulty);

// Keep the original position in a weighted list even when multiple rows refer to the same template.
public sealed record EnemyOrigin(
    int Slot, string Pool, bool Boss, string Template, int? CandidateIndex,
    IReadOnlyList<string> AddedTalents)
{
    public bool UsedFallback => CandidateIndex == null;
    public string CharacterId => $"encounter_{Slot}_{Template}";
    public string UnitId => $"random_{Slot}_{CharacterId}";
}
