using Game.Core.Affix;
using Game.Core.Model;

namespace Game.Core.Persistence;

public sealed record ExternalSkillRecord(
    string ExternalSkillDefinitionId,
    int Level,
    int Exp,
    bool IsActive,
    IReadOnlyList<string>? DisabledFormSkillIds = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Mastery { get; init; }
}

public sealed record InternalSkillRecord(
    string InternalSkillDefinitionId,
    int Level,
    int Exp,
    bool Equipped,
    IReadOnlyList<string>? DisabledFormSkillIds = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Mastery { get; init; }
}

public sealed record SpecialSkillRecord(
    string SpecialSkillDefinitionId,
    bool IsActive);

public sealed record EquipmentRecord(
    string Id,
    string EquipmentDefinitionId,
    IReadOnlyList<AffixDefinition> ExtraAffixes)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EquipmentSkillRecord? GrantedSkill { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? UpgradeId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PracticeRecord? Practice { get; init; }
}

public sealed record PracticeRecord(string Plan, int Experience);
public sealed record EquipmentSkillRecord(string DefinitionId, int Level);

public sealed record CharacterRecord(
    string Id,
    string DefinitionId,
    string Name,
    string? Portrait,
    string? Model,
    string? GrowTemplateId,
    int Level,
    int Experience,
    int UnspentStatPoints,
    IReadOnlyDictionary<StatType, int> BaseStats,
    IReadOnlyList<string> UnlockedTalentIds,
    IReadOnlyList<SpecialSkillRecord> SpecialSkills,
    IReadOnlyList<ExternalSkillRecord> ExternalSkills,
    IReadOnlyList<InternalSkillRecord> InternalSkills,
    IReadOnlyDictionary<EquipmentSlotType, EquipmentRecord> EquippedItems,
    CharacterGender? Gender = null,
    BattleAiType AiType = BattleAiType.Basic)
{
    // Absent in old saves: treat the recorded spelling as the player's own.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool UsesDefinitionName { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CharacterMarkRecord>? Marks { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GrowthRecord? Growth { get; init; }
}

public sealed record GrowthRecord(string Plan, int Unlocked, Dictionary<string, int> Credits,
    Dictionary<string, string> Selections);

public sealed record CharacterMarkRecord(string Id, bool Active);
