using Game.Core.Abstractions;
using Game.Core.Persistence;

namespace Game.Core.Model;

public static class EquipmentMapper
{
    public static EquipmentInstance FromRecord(EquipmentRecord record, IContentRepository contentRepository)
    {
        var definition = contentRepository.GetEquipment(record.EquipmentDefinitionId);
        foreach (var affix in record.ExtraAffixes)
        {
            affix.Resolve(contentRepository);
        }

        var equipment = new EquipmentInstance(record.Id, definition, record.ExtraAffixes);
        if (definition.Practice?.Id != record.Practice?.Plan ||
            record.Practice is { } p && (p.Experience < 0 || p.Experience >= definition.Practice!.Cost))
            throw new InvalidDataException($"装备 {record.Id} 研习记录无效。");
        equipment.PracticeExperience = record.Practice?.Experience ?? 0;
        equipment.RestoreUpgrade(record.UpgradeId);
        if (record.GrantedSkill is { } grant)
        {
            if (grant.Level <= 0 || !contentRepository.TryGetSpecialSkill(grant.DefinitionId, out var skill))
                throw new InvalidDataException($"装备 {record.Id} 的招式 {grant.DefinitionId} 或等级无效。");
            equipment.GrantSkill(skill, grant.Level);
        }
        return equipment;
    }

    public static EquipmentRecord ToRecord(EquipmentInstance equipment) =>
        new(equipment.Id, equipment.Definition.Id, equipment.ExtraAffixes.ToArray())
        {
            Practice = equipment.Definition.Practice is { } plan ? new(plan.Id,equipment.PracticeExperience) : null,
            UpgradeId = equipment.UpgradeId,
            GrantedSkill = equipment.GrantedSkill is { } skill ? new(skill.Id, equipment.GrantedLevel) : null,
        };
}
