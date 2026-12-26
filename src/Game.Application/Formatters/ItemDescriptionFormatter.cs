using System.Text;
using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Application.Formatters;

public static class ItemDescriptionFormatter
{
    private const string NormalLinePrefix = "◇";
    private const string ExtraLinePrefix = "◆";
    private const char ContinuationIndent = '　';

    public static string FormatBbCodeCn(ItemDefinition item, IContentRepository contentRepository, DataText display = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(contentRepository);

        return item switch
        {
            EquipmentDefinition equipment => FormatEquipmentBbCodeCn(equipment, [], contentRepository, display),
            _ => FormatItemBbCodeCn(item, contentRepository, display)
        };
    }

    public static string FormatBbCodeCn(EquipmentInstance equipment, IContentRepository contentRepository, DataText display = default)
    {
        ArgumentNullException.ThrowIfNull(equipment);
        ArgumentNullException.ThrowIfNull(contentRepository);

        var description = FormatEquipmentBbCodeCn(equipment.Definition, equipment.ExtraAffixes, contentRepository, display);
        if (equipment.Rank == 0) return description;
        var bonuses = AffixFormatter.FormatEquipmentLinesCn(equipment.RankBonuses, contentRepository, display);
        return description + display.Ui("iteminfo.rank", equipment.Rank, string.Join("、", bonuses));
    }

    private static string FormatItemBbCodeCn(ItemDefinition item, IContentRepository contentRepository, DataText display = default)
    {
        var builder = new StringBuilder();
        AppendDescription(builder, display.Description(item));
        AppendSection(builder, display.Ui("iteminfo.require"), ItemRequirementFormatter.FormatLinesCn(item.Requirements, contentRepository, display), "red");
        AppendPrefixedSection(builder, display.Ui("iteminfo.effect"), ItemUseEffectFormatter.FormatLinesCn(item.UseEffects, contentRepository, display), "yellow", NormalLinePrefix);
        AppendCooldown(builder, item.Cooldown, display);
        return builder.ToString().TrimEnd('\n');
    }

    private static string FormatEquipmentBbCodeCn(
        EquipmentDefinition equipment,
        IReadOnlyList<Game.Core.Affix.AffixDefinition> extraAffixes,
        IContentRepository contentRepository, DataText display = default)
    {
        var builder = new StringBuilder();
        AppendDescription(builder, display.Description(equipment));
        AppendSection(builder, display.Ui("iteminfo.equip"), ItemRequirementFormatter.FormatLinesCn(equipment.Requirements, contentRepository, display), "red");
        AppendPrefixedSection(builder, display.Ui("iteminfo.effect"), ItemUseEffectFormatter.FormatLinesCn(equipment.UseEffects, contentRepository, display), "yellow", NormalLinePrefix);
        AppendPrefixedSection(builder, display.Ui("iteminfo.affixes"), AffixFormatter.FormatEquipmentLinesCn(equipment.Affixes, contentRepository, display), "yellow", NormalLinePrefix);
        AppendPrefixedSection(builder, display.Ui("iteminfo.extra"), AffixFormatter.FormatEquipmentLinesCn(extraAffixes, contentRepository, display), "green", ExtraLinePrefix);
        AppendCooldown(builder, equipment.Cooldown, display);
        return builder.ToString().TrimEnd('\n');
    }

    private static void AppendDescription(StringBuilder builder, string description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return;
        }

        AppendLine(builder, Colorize("white", description));
    }

    private static void AppendSection(
        StringBuilder builder,
        string title,
        IReadOnlyList<string> lines,
        string color)
    {
        if (lines.Count == 0)
        {
            return;
        }

        if (builder.Length > 0)
        {
            builder.Append('\n');
        }

        AppendLine(builder, Colorize(color, title));
        foreach (var line in lines)
        {
            AppendLine(builder, Colorize(color, line));
        }
    }

    private static void AppendPrefixedSection(
        StringBuilder builder,
        string title,
        IReadOnlyList<string> lines,
        string color,
        string prefix)
    {
        if (lines.Count == 0)
        {
            return;
        }

        if (builder.Length > 0)
        {
            builder.Append('\n');
        }

        AppendLine(builder, Colorize(color, title));
        foreach (var line in lines)
        {
            AppendLine(builder, Colorize(color, PrefixLine(prefix, line)));
        }
    }

    private static string PrefixLine(string prefix, string line)
    {
        var normalizedLine = line.Replace("\r\n", "\n").Replace('\r', '\n');
        var parts = normalizedLine.Split('\n');
        if (parts.Length == 1)
        {
            return prefix + normalizedLine;
        }

        var builder = new StringBuilder(prefix.Length + normalizedLine.Length + parts.Length * 2);
        builder.Append(prefix);
        builder.Append(parts[0]);
        for (var index = 1; index < parts.Length; index++)
        {
            builder.Append('\n');
            builder.Append(ContinuationIndent);
            builder.Append(parts[index]);
        }

        return builder.ToString();
    }

    private static void AppendCooldown(StringBuilder builder, int cooldown, DataText display)
    {
        if (cooldown <= 0)
        {
            return;
        }

        if (builder.Length > 0)
        {
            builder.Append('\n');
        }

        AppendLine(builder, Colorize("white", display.Ui("iteminfo.cd", cooldown)));
    }

    private static void AppendLine(StringBuilder builder, string text)
    {
        builder.Append(text);
        builder.Append('\n');
    }

    private static string Colorize(string color, string text) =>
        $"[color={color}]{text}[/color]";
}
