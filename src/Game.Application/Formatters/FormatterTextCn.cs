using System.Globalization;
using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Application.Formatters;

internal static class FormatterTextCn
{
    public static string ResolveTalentName(string talentId, IContentRepository contentRepository, DataText display = default)
        => contentRepository.TryGetTalent(talentId, out var talent)
            ? display.Name(talent)
            : talentId;

    public static string ResolveExternalSkillName(string skillId, IContentRepository contentRepository, DataText display = default)
        => contentRepository.TryGetExternalSkill(skillId, out var skill)
            ? display.Name(skill)
            : skillId;

    public static string ResolveInternalSkillName(string skillId, IContentRepository contentRepository, DataText display = default)
        => contentRepository.TryGetInternalSkill(skillId, out var skill)
            ? display.Name(skill)
            : skillId;

    public static string ResolveSpecialSkillName(string skillId, IContentRepository contentRepository, DataText display = default)
        => contentRepository.TryGetSpecialSkill(skillId, out var skill)
            ? display.Name(skill)
            : skillId;

    public static string ResolveSkillName(string skillId, IContentRepository contentRepository, DataText display = default)
    {
        if (contentRepository.TryGetExternalSkill(skillId, out var externalSkill))
        {
            return display.Name(externalSkill);
        }

        if (contentRepository.TryGetInternalSkill(skillId, out var internalSkill))
        {
            return display.Name(internalSkill);
        }

        if (contentRepository.TryGetSpecialSkill(skillId, out var specialSkill))
        {
            return display.Name(specialSkill);
        }

        var legendSkill = contentRepository.GetLegendSkills()
            .FirstOrDefault(definition =>
                string.Equals(definition.Id, skillId, StringComparison.Ordinal) ||
                string.Equals(definition.Name, skillId, StringComparison.Ordinal));

        return legendSkill == null ? skillId : display.Name(legendSkill);
    }

    public static string ResolveBuffName(string buffId, IContentRepository contentRepository, DataText display = default)
        => contentRepository.TryGetBuff(buffId, out var buff)
            ? display.Name(buff)
            : buffId;

    public static string GetStatNameCn(StatType statType, DataText display = default) => display.Stat(statType);

    public static string GetGenderNameCn(CharacterGender gender, DataText display = default) =>
        gender switch
        {
            CharacterGender.Male => display.Ui("kind.male"),
            CharacterGender.Female => display.Ui("kind.female"),
            CharacterGender.Neutral => display.Ui("kind.neutral"),
            CharacterGender.Animal => display.Ui("kind.animal"),
            CharacterGender.Eunuch => display.Ui("kind.eunuch"),
            _ => throw new ArgumentOutOfRangeException(nameof(gender), gender, null)
        };

    public static string GetWeaponTypeNameCn(WeaponType weaponType, DataText display = default) =>
        weaponType switch
        {
            WeaponType.Quanzhang => display.Ui("kind.fist"),
            WeaponType.Jianfa => display.Ui("kind.sword"),
            WeaponType.Daofa => display.Ui("kind.blade"),
            WeaponType.Qimen => display.Ui("kind.odd"),
            WeaponType.InternalSkill => display.Ui("effect.internal"),
            WeaponType.Unknown => display.Ui("kind.unknown"),
            _ => throw new ArgumentOutOfRangeException(nameof(weaponType), weaponType, null)
        };

    public static string GetSkillSchoolNameCn(WeaponType weaponType, DataText display = default) =>
        weaponType switch
        {
            WeaponType.Jianfa => display.Ui("kind.jian"),
            WeaponType.Daofa => display.Ui("kind.dao"),
            _ => GetWeaponTypeNameCn(weaponType, display)
        };

    public static string FormatNumber(double value) =>
        Math.Round(value, 6, MidpointRounding.AwayFromZero).ToString("0.######", CultureInfo.InvariantCulture);

    public static string FormatPercent(double ratio) => $"{FormatNumber(ratio * 100d)}%";
}
