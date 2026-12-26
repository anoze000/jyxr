using Game.Core.Abstractions;
using Game.Core.Definitions;

namespace Game.Application.Formatters;

public static class ItemRequirementFormatter
{
    public static string FormatCn(ItemRequirementDefinition requirement, IContentRepository contentRepository, DataText display = default)
    {
        ArgumentNullException.ThrowIfNull(requirement);
        ArgumentNullException.ThrowIfNull(contentRepository);

        return requirement switch
        {
            StatItemRequirementDefinition statRequirement =>
                $"{display.Stat(statRequirement.StatId)} >= {statRequirement.Value}",
            TalentItemRequirementDefinition talentRequirement =>
                display.Ui("require.talent", FormatterTextCn.ResolveTalentName(talentRequirement.TalentId, contentRepository, display)),
            GenderItemRequirementDefinition genderRequirement =>
                display.Ui("require.gender", string.Join("、", genderRequirement.Genders.Select(g => FormatterTextCn.GetGenderNameCn(g, display)))),
            _ => throw new NotSupportedException($"Unsupported item requirement type '{requirement.GetType().Name}'.")
        };
    }

    public static IReadOnlyList<string> FormatLinesCn(
        IEnumerable<ItemRequirementDefinition> requirements,
        IContentRepository contentRepository, DataText display = default)
    {
        ArgumentNullException.ThrowIfNull(requirements);
        ArgumentNullException.ThrowIfNull(contentRepository);

        return requirements.Select(requirement => FormatCn(requirement, contentRepository, display)).ToList();
    }
}
