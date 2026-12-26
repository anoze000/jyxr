using Game.Core.Abstractions;
using Game.Core.Definitions;

namespace Game.Application.Formatters;

public static class ItemUseEffectFormatter
{
    public static string FormatCn(ItemUseEffectDefinition useEffect, IContentRepository contentRepository, DataText display = default)
    {
        ArgumentNullException.ThrowIfNull(useEffect);
        ArgumentNullException.ThrowIfNull(contentRepository);

        return useEffect switch
        {
            AddBuffItemUseEffectDefinition addBuff => FormatAddBuffCn(addBuff, contentRepository, display),
            AddRageItemUseEffectDefinition addRage => display.Ui("effect.rage", addRage.Value),
            DetoxifyItemUseEffectDefinition detoxify => FormatDetoxifyCn(detoxify, display),
            AddStatsItemUseEffectDefinition addStats => string.Join("、", addStats.Values.Select(entry =>
                $"{display.Stat(entry.Key)} {entry.Value:+0;-0;0}")),
            AddHpItemUseEffectDefinition addHp => display.Ui("effect.hp", addHp.Value),
            AddMpItemUseEffectDefinition addMp => display.Ui("effect.mp", addMp.Value),
            AddHpPercentItemUseEffectDefinition addHpPercent => display.Ui("effect.hp_percent", addHpPercent.Value),
            AddMpPercentItemUseEffectDefinition addMpPercent => display.Ui("effect.mp_percent", addMpPercent.Value),
            GrantExternalSkillItemUseEffectDefinition externalSkill => FormatGrantSkillCn(
                display.Ui("effect.external"),
                FormatterTextCn.ResolveExternalSkillName(externalSkill.SkillId, contentRepository, display),
                externalSkill.Level, display),
            GrantInternalSkillItemUseEffectDefinition internalSkill => FormatGrantSkillCn(
                display.Ui("effect.internal"),
                FormatterTextCn.ResolveInternalSkillName(internalSkill.SkillId, contentRepository, display),
                internalSkill.Level, display),
            GrantSpecialSkillItemUseEffectDefinition specialSkill =>
                display.Ui("effect.special", FormatterTextCn.ResolveSpecialSkillName(specialSkill.SkillId, contentRepository, display)),
            GrantTalentItemUseEffectDefinition talent => FormatGrantTalentCn(talent, contentRepository, display),
            SetGenderItemUseEffectDefinition setGender =>
                display.Ui("effect.gender", FormatterTextCn.GetGenderNameCn(setGender.Gender, display)),
            ReduceMaxResourceRatioItemUseEffectDefinition reduction =>
                display.Ui("effect.reduce", display.Stat(reduction.StatId), FormatterTextCn.FormatPercent(reduction.Ratio)),
            RunStoryItemUseEffectDefinition => display.Ui("effect.story"),
            ForgetSkillItemUseEffectDefinition => display.Ui("effect.forget"),
            _ => throw new NotSupportedException($"Unsupported item use effect type '{useEffect.GetType().Name}'.")
        };
    }

    public static IReadOnlyList<string> FormatLinesCn(
        IEnumerable<ItemUseEffectDefinition> useEffects,
        IContentRepository contentRepository, DataText display = default)
    {
        ArgumentNullException.ThrowIfNull(useEffects);
        ArgumentNullException.ThrowIfNull(contentRepository);

        return useEffects.Select(useEffect => FormatCn(useEffect, contentRepository, display)).ToList();
    }

    private static string FormatAddBuffCn(AddBuffItemUseEffectDefinition addBuff, IContentRepository contentRepository, DataText display = default)
    {
        var text = display.Ui("effect.buff", FormatterTextCn.ResolveBuffName(addBuff.BuffId, contentRepository, display));
        return display.Ui("effect.duration", text, addBuff.Level, addBuff.Duration);
    }

    private static string FormatDetoxifyCn(DetoxifyItemUseEffectDefinition detoxify, DataText display)
        => display.Ui("effect.detox", detoxify.Values![0], detoxify.Values[1]);

    private static string FormatGrantTalentCn(
        GrantTalentItemUseEffectDefinition grantTalent,
        IContentRepository contentRepository, DataText display = default)
    {
        if (!contentRepository.TryGetTalent(grantTalent.TalentId, out var talent))
        {
            return display.Ui("effect.talent", grantTalent.TalentId);
        }

        var line = display.Ui("effect.talent", display.Name(talent));
        return string.IsNullOrWhiteSpace(talent.Description)
            ? line
            : $"{line}\n{display.Description(talent).Trim()}";
    }

    private static string FormatGrantSkillCn(string kind, string skillName, int? level, DataText display) =>
        level is null
            ? display.Ui("effect.learn", kind, skillName)
            : display.Ui("effect.learn_level", kind, skillName, level.Value);
}
