using System.Globalization;
using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Application.Formatters;

public static class AffixFormatter
{
    private enum ValueDisplayKind
    {
        Plain,
        Percentage
    }

    private readonly record struct ValueDisplaySpec(ValueDisplayKind Kind, double AdditiveScale = 1d);

    public static string FormatCn(AffixDefinition affix, IContentRepository contentRepository, DataText display = default)
    {
        ArgumentNullException.ThrowIfNull(affix);
        ArgumentNullException.ThrowIfNull(contentRepository);

        return affix switch
        {
            StatModifierAffix statModifier => $"{display.Stat(statModifier.Stat)}{FormatStatModifierValueCn(statModifier.Stat, statModifier.Value, display)}",
            BuffLevelStatModifierAffix buffLevelStatModifier => FormatBuffLevelStatModifierCn(buffLevelStatModifier, display),
            GrantTalentAffix grantTalent => FormatGrantTalentCn(grantTalent, contentRepository, display),
            GrantModelAffix grantModel => display.Ui("affix.outfit", GetModelDisplayText(grantModel, display)),
            SkillBonusModifierAffix skillBonus => display.Ui("affix.bonus", FormatterTextCn.ResolveSkillName(skillBonus.SkillId, contentRepository, display), FormatModifierValueCn(skillBonus.Value, new ValueDisplaySpec(ValueDisplayKind.Percentage, 100), display)),
            WeaponBonusModifierAffix weaponBonus => display.Ui("affix.school", FormatterTextCn.GetSkillSchoolNameCn(weaponBonus.WeaponType, display), FormatModifierValueCn(weaponBonus.Value, new ValueDisplaySpec(ValueDisplayKind.Percentage, 100), display)),
            LegendSkillChanceModifierAffix legendChance => display.Ui("affix.legend", FormatterTextCn.ResolveSkillName(legendChance.SkillId, contentRepository, display), FormatModifierValueCn(legendChance.Value, new ValueDisplaySpec(ValueDisplayKind.Percentage, 100), display)),
            _ => throw new NotSupportedException($"Unsupported affix type '{affix.GetType().Name}'.")
        };
    }

    public static string FormatCn(SkillAffixDefinition affix, IContentRepository contentRepository, DataText display = default)
    {
        ArgumentNullException.ThrowIfNull(contentRepository);

        var effectText = FormatCn(affix.Effect, contentRepository, display);
        var parts = new List<string>(2);

        if (affix.MinimumLevel > 1)
        {
            parts.Add(display.Ui("affix.unlock", affix.MinimumLevel));
        }

        if (affix.RequiresEquippedInternalSkill)
        {
            parts.Add(display.Ui("affix.equip"));
        }

        return parts.Count == 0
            ? effectText
            : $"{string.Join('，', parts)}：{effectText}";
    }

    public static IReadOnlyList<string> FormatLinesCn(
        IEnumerable<AffixDefinition> affixes,
        IContentRepository contentRepository, DataText display = default)
    {
        ArgumentNullException.ThrowIfNull(affixes);
        ArgumentNullException.ThrowIfNull(contentRepository);

        return affixes.Select(affix => FormatCn(affix, contentRepository, display)).ToList();
    }

    public static IReadOnlyList<string> FormatEquipmentLinesCn(
        IEnumerable<AffixDefinition> affixes,
        IContentRepository contentRepository, DataText display = default)
    {
        ArgumentNullException.ThrowIfNull(affixes);
        ArgumentNullException.ThrowIfNull(contentRepository);

        var list = affixes.ToList();
        var groups = EquipmentAffixGroups.Group(list);
        var lines = new List<string>(groups.Count);

        foreach (var group in groups)
        {
            if (TryFormatMergedLineCn(list, group.StartIndex, contentRepository, out var mergedLine, out _, display))
            {
                lines.Add(mergedLine);
                continue;
            }

            lines.Add(FormatCn(group.Affixes.Single(), contentRepository, display));
        }

        return lines;
    }

    public static IReadOnlyList<string> FormatLinesCn(
        IEnumerable<SkillAffixDefinition> affixes,
        IContentRepository contentRepository, DataText display = default)
    {
        ArgumentNullException.ThrowIfNull(affixes);
        ArgumentNullException.ThrowIfNull(contentRepository);

        return affixes.Select(affix => FormatCn(affix, contentRepository, display)).ToList();
    }

    private static string FormatGrantTalentCn(GrantTalentAffix affix, IContentRepository contentRepository, DataText display = default)
    {
        if (!contentRepository.TryGetTalent(affix.TalentId, out var talent))
        {
            return display.Ui("affix.talent", affix.TalentId);
        }

        var line = display.Ui("affix.talent", display.Name(talent));
        return string.IsNullOrWhiteSpace(talent.Description)
            ? line
            : $"{line}\n{display.Description(talent).Trim()}";
    }

    private static string GetModelDisplayText(GrantModelAffix affix, DataText display) =>
        string.IsNullOrWhiteSpace(affix.Description) ? affix.ModelId : display.Read(affix, "description", affix.Description);

    public static bool TryFormatMergedLineCn(
        IReadOnlyList<AffixDefinition> affixes,
        int index,
        IContentRepository contentRepository,
        out string line,
        out int consumedCount, DataText display = default)
    {
        line = string.Empty;
        consumedCount = 0;

        if (index + 1 >= affixes.Count)
        {
            return false;
        }

        if (affixes[index] is StatModifierAffix attack
            && attack.Stat == StatType.Attack
            && affixes[index + 1] is StatModifierAffix critChance
            && critChance.Stat == StatType.CritChance)
        {
            line = display.Ui("affix.attack", FormatStatModifierValueCn(StatType.Attack, attack.Value, display), FormatStatModifierValueCn(StatType.CritChance, critChance.Value, display));
            consumedCount = 2;
            return true;
        }

        if (affixes[index] is StatModifierAffix defence
            && defence.Stat == StatType.Defence
            && affixes[index + 1] is StatModifierAffix antiCritChance
            && antiCritChance.Stat == StatType.AntiCritChance)
        {
            line = display.Ui("affix.defence", FormatStatModifierValueCn(StatType.Defence, defence.Value, display), FormatStatModifierValueCn(StatType.AntiCritChance, antiCritChance.Value, display));
            consumedCount = 2;
            return true;
        }

        if (affixes[index] is SkillBonusModifierAffix legendSkillBonus
            && affixes[index + 1] is LegendSkillChanceModifierAffix legendSkillChance
            && string.Equals(legendSkillBonus.SkillId, legendSkillChance.SkillId, StringComparison.Ordinal))
        {
            var skillName = FormatterTextCn.ResolveSkillName(legendSkillBonus.SkillId, contentRepository, display);
            line = display.Ui("affix.legend_bonus", skillName, FormatModifierValueCn(legendSkillBonus.Value, new ValueDisplaySpec(ValueDisplayKind.Percentage, 100), display), FormatModifierValueCn(legendSkillChance.Value, new ValueDisplaySpec(ValueDisplayKind.Percentage, 100), display));
            consumedCount = 2;
            return true;
        }

        return false;
    }

    private static string FormatStatModifierValueCn(StatType statType, ModifierValue value, DataText display) =>
        FormatModifierValueCn(value, GetStatValueDisplaySpec(statType), display);

    private static string FormatModifierValueCn(ModifierValue value, ValueDisplaySpec displaySpec, DataText display) =>
        value.Op switch
        {
            ModifierOp.Add => FormatAdditiveValueCn(value.Delta, displaySpec),
            ModifierOp.Increase => FormatMultiplierValueCn(value.Delta, display),
            ModifierOp.More => FormatMoreValueCn(value.Delta, display),
            ModifierOp.PostAdd => FormatAdditiveValueCn(value.Delta, displaySpec),
            ModifierOp.Override => FormatOverrideValueCn(value.Delta, displaySpec, display),
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, null)
        };

    private static string FormatAdditiveValueCn(double value, ValueDisplaySpec displaySpec)
    {
        var scaledValue = Math.Round(
            value * displaySpec.AdditiveScale,
            6,
            MidpointRounding.AwayFromZero);
        return displaySpec.Kind switch
        {
            ValueDisplayKind.Plain => $" {FormatSignedNumber(scaledValue)}",
            ValueDisplayKind.Percentage => $" {FormatSignedNumber(scaledValue)}%",
            _ => throw new ArgumentOutOfRangeException(nameof(displaySpec), displaySpec, null)
        };
    }

    private static string FormatMultiplierValueCn(double value, DataText display)
    {
        var percentText = FormatUnsignedNumber(Math.Round(Math.Abs(value) * 100d, 6, MidpointRounding.AwayFromZero));
        return value >= 0
            ? display.Ui("affix.up", percentText)
            : display.Ui("affix.down", percentText);
    }

    private static string FormatMoreValueCn(double value, DataText display)
    {
        var percentText = FormatUnsignedNumber(Math.Round(Math.Abs(value - 1d) * 100d, 6, MidpointRounding.AwayFromZero));
        return value >= 1d
            ? display.Ui("affix.up", percentText)
            : display.Ui("affix.down", percentText);
    }

    private static string FormatOverrideValueCn(double value, ValueDisplaySpec displaySpec, DataText display)
    {
        var scaledValue = Math.Round(
            value * displaySpec.AdditiveScale,
            6,
            MidpointRounding.AwayFromZero);
        return displaySpec.Kind switch
        {
            ValueDisplayKind.Plain => display.Ui("affix.set", FormatUnsignedNumber(scaledValue)),
            ValueDisplayKind.Percentage => display.Ui("affix.set_percent", FormatUnsignedNumber(scaledValue)),
            _ => throw new ArgumentOutOfRangeException(nameof(displaySpec), displaySpec, null)
        };
    }

    private static string FormatSignedNumber(double value)
    {
        var rounded = Math.Round(value, 6, MidpointRounding.AwayFromZero);
        var numberText = rounded.ToString("0.######", CultureInfo.InvariantCulture);
        return rounded >= 0 ? $"+{numberText}" : numberText;
    }

    private static string FormatUnsignedNumber(double value)
    {
        var rounded = Math.Round(value, 6, MidpointRounding.AwayFromZero);
        return rounded.ToString("0.######", CultureInfo.InvariantCulture);
    }

    private static string FormatBuffLevelStatModifierCn(BuffLevelStatModifierAffix affix, DataText display)
    {
        var parts = new List<string>(3);
        var displaySpec = GetStatValueDisplaySpec(affix.Stat);

        if (Math.Abs(affix.AddBase) > double.Epsilon)
        {
            parts.Add(FormatAdditiveValueCn(affix.AddBase, displaySpec).TrimStart());
        }

        if (Math.Abs(affix.AddPerLevel) > double.Epsilon)
        {
            parts.Add(display.Ui("affix.level", FormatAdditiveValueCn(affix.AddPerLevel, displaySpec)));
        }

        if (Math.Abs(affix.MulPerLevel) > double.Epsilon)
        {
            parts.Add(display.Ui("affix.level", FormatMultiplierValueCn(affix.MulPerLevel, display)));
        }

        if (parts.Count == 0)
        {
            parts.Add("+0");
        }

        return $"{display.Stat(affix.Stat)} {string.Join('，', parts)}";
    }

    private static ValueDisplaySpec GetStatValueDisplaySpec(StatType statType) =>
        statType switch
        {
            StatType.Evasion => new ValueDisplaySpec(ValueDisplayKind.Percentage, 100d),
            StatType.Accuracy => new ValueDisplaySpec(ValueDisplayKind.Percentage, 100d),
            StatType.CritChance => new ValueDisplaySpec(ValueDisplayKind.Percentage, 100d),
            StatType.CritMult => new ValueDisplaySpec(ValueDisplayKind.Percentage, 100d),
            StatType.AntiCritChance => new ValueDisplaySpec(ValueDisplayKind.Percentage, 100d),
            StatType.Lifesteal => new ValueDisplaySpec(ValueDisplayKind.Percentage, 100d),
            StatType.AntiDebuff => new ValueDisplaySpec(ValueDisplayKind.Percentage, 100d),
            _ => new ValueDisplaySpec(ValueDisplayKind.Plain)
        };

}
