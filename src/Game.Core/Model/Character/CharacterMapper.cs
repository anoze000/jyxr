using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Model.Skills;
using Game.Core.Persistence;

namespace Game.Core.Model.Character;

public static class CharacterMapper
{
    public static CharacterInstance CreateInitial(
        string id,
        CharacterDefinition definition,
        EquipmentInstanceFactory equipmentInstanceFactory,
        GameConfig? config = null)
    {
        ArgumentNullException.ThrowIfNull(equipmentInstanceFactory);
        var character = new CharacterInstance
        {
            Id = id,
            Definition = definition,
            Name = definition.Name,
            UsesDefinitionName = true,
            Portrait = definition.Portrait,
            Model = definition.Model,
            GrowTemplateId = definition.GrowTemplate
        };
        character.SetGender(definition.Gender);
        character.SetLevel(definition.Level);
        character.InitializeGrowth();
        EnsureMinimumExperienceForCurrentLevel(character);
        CopyStats(definition.Stats, character.BaseStats);

        EnsureSingleEquippedInternalSkill(definition.InternalSkills.Count(skill => skill.Equipped));
        character.ExternalSkills.AddRange(definition.ExternalSkills.Select(skill =>
            new ExternalSkillInstance(skill.Skill, character, true)
            {
                Level = skill.Level,
                Exp = 0,
            }));
        character.InternalSkills.AddRange(definition.InternalSkills.Select(skill =>
            new InternalSkillInstance(skill.Skill, character)
            {
                Level = skill.Level,
                Exp = 0,
            }));

        var equippedInternalSkill = definition.InternalSkills.FirstOrDefault(skill => skill.Equipped);
        if (equippedInternalSkill is not null)
        {
            character.EquipInternalSkill(equippedInternalSkill.Skill.Id);
        }

        character.UnlockedTalents.AddRange(definition.Talents);
        character.SpecialSkills.AddRange(definition.SpecialSkills.Select(skill => new SpecialSkillInstance(skill, character, true)));
        foreach (var equipmentDefinition in definition.Equipments)
        {
            character.AddEquipmentInstance(equipmentInstanceFactory.Create(equipmentDefinition));
        }

        character.RebuildSnapshot();
        return character;
    }

    public static CharacterInstance FromRecord(
        CharacterRecord record,
        IContentRepository contentRepository,
        GameConfig? config = null)
    {
        var character = new CharacterInstance
        {
            Id = record.Id,
            Definition = contentRepository.GetCharacter(record.DefinitionId),
            Name = record.Name,
            UsesDefinitionName = record.UsesDefinitionName,
            Portrait = record.Portrait,
            Model = record.Model,
            GrowTemplateId = record.GrowTemplateId,
        };
        character.RestoreMarks(record.Marks);
        character.SetGender(record.Gender ?? character.Definition.Gender);
        character.SetAiType(record.AiType);
        
        character.SetLevel(record.Level);
        character.GrantExperience(record.Experience);
        character.RestoreGrowth(record.Growth);
        character.SetUnspentStatPoints(record.UnspentStatPoints);
        CopyStats(record.BaseStats, character.BaseStats);

        EnsureSingleEquippedInternalSkill(record.InternalSkills.Count(skill => skill.Equipped));
        character.UnlockedTalents.AddRange(record.UnlockedTalentIds.Select(contentRepository.GetTalent));
        character.SpecialSkills.AddRange(record.SpecialSkills.Select(skill =>
            new SpecialSkillInstance(
                contentRepository.GetSpecialSkill(skill.SpecialSkillDefinitionId),
                character,
                skill.IsActive)));
        character.ExternalSkills.AddRange(record.ExternalSkills.Select(skill =>
            new ExternalSkillInstance(
                contentRepository.GetExternalSkill(skill.ExternalSkillDefinitionId),
                character,
                skill.IsActive,
                skill.DisabledFormSkillIds)
            {
                Level = skill.Level,
                Exp = skill.Exp,
            }));
        character.InternalSkills.AddRange(record.InternalSkills.Select(skill =>
            new InternalSkillInstance(
                contentRepository.GetInternalSkill(skill.InternalSkillDefinitionId),
                character,
                skill.DisabledFormSkillIds)
            {
                Level = skill.Level,
                Exp = skill.Exp,
            }));

        static void CheckPlan(SkillInstance skill, string? id)
        {
            if (skill.Mastery?.Id != id || skill.Mastery is { } plan &&
                (skill.Level > plan.MaxLevel || skill.Exp > plan.Cost(skill.Level) ||
                skill.Level == plan.MaxLevel && !plan.KeepAtCap && skill.Exp > 0))
                throw new InvalidDataException($"武学 {skill.Id} 方案、等级或经验无效。");
        }
        for (int i = 0; i < character.ExternalSkills.Count; i++)
            CheckPlan(character.ExternalSkills[i], record.ExternalSkills[i].Mastery);
        for (int i = 0; i < character.InternalSkills.Count; i++)
            CheckPlan(character.InternalSkills[i], record.InternalSkills[i].Mastery);

        var equippedInternalSkill = record.InternalSkills.FirstOrDefault(skill => skill.Equipped);
        if (equippedInternalSkill is not null)
        {
            character.EquipInternalSkill(equippedInternalSkill.InternalSkillDefinitionId);
        }

        foreach (var equipment in record.EquippedItems)
        {
            var instance = EquipmentMapper.FromRecord(equipment.Value, contentRepository);
            if ((instance.GrantedSkill != null || instance.Definition.Practice != null) && instance.Definition.SlotType != equipment.Key)
                throw new InvalidDataException($"装备 {instance.Id} 的借招部位与定义不符。");
            character.AddEquipmentInstance(instance);
        }

        character.RebuildSnapshot();
        return character;
    }

    public static CharacterRecord ToRecord(CharacterInstance character) =>
        new(
            character.Id,
            character.Definition.Id,
            character.Name,
            character.Portrait,
            character.Model,
            character.GrowTemplateId,
            character.Level,
            character.Experience,
            character.UnspentStatPoints,
            new Dictionary<StatType, int>(character.BaseStats),
            character.UnlockedTalents.Select(talent => talent.Id).ToList(),
            character.SpecialSkills.Select(skill => new SpecialSkillRecord(skill.Definition.Id, skill.IsActive)).ToList(),
            character.ExternalSkills.Select(skill => new ExternalSkillRecord(skill.Definition.Id, skill.Level, skill.Exp, skill.IsActive, skill.DisabledFormSkillIds.ToList()) { Mastery = skill.Mastery?.Id }).ToList(),
            character.InternalSkills.Select(skill => new InternalSkillRecord(skill.Definition.Id, skill.Level, skill.Exp, skill.IsEquipped, skill.DisabledFormSkillIds.ToList()) { Mastery = skill.Mastery?.Id }).ToList(),
            character.EquippedItems.ToDictionary(
                entry => entry.Key,
                entry => EquipmentMapper.ToRecord(entry.Value)),
            character.Gender,
            character.AiType)
        {
            UsesDefinitionName = character.UsesDefinitionName,
            Marks = character.SaveMarks(),
            Growth = character.SaveGrowth()
        };

    private static void CopyStats(IReadOnlyDictionary<StatType, int> source, Dictionary<StatType, int> target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        foreach (var entry in source)
        {
            if (entry.Key == StatType.Wuxue)
            {
                continue;
            }

            if (entry.Value < 0)
            {
                throw new InvalidOperationException($"Character stat '{entry.Key}' has invalid value '{entry.Value}'.");
            }

            if (entry.Value > 0)
            {
                target[entry.Key] = entry.Value;
            }
        }
    }

    private static void EnsureSingleEquippedInternalSkill(int equippedCount)
    {
        if (equippedCount > 1)
        {
            throw new InvalidOperationException("A character can equip only one internal skill.");
        }
    }

    private static void EnsureMinimumExperienceForCurrentLevel(CharacterInstance character)
    {
        var requiredExperience = character.Growth?.Minimum(character.Level)
            ?? CharacterLevelProgression.GetTotalExperienceRequiredForLevel(character.Level);
        if (character.Experience < requiredExperience)
        {
            character.GrantExperience(requiredExperience - character.Experience);
        }
    }
}
