using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Presentation.Items;

public sealed record ItemCategoryOption(string Key, string LabelKey, ItemType? ItemType)
{
    public string DisplayName => Label(default);
    public string Label(DataText display) => display.Ui(LabelKey);
}

public static class ItemCatalogPresentation
{
    public static IReadOnlyList<ItemCategoryOption> Categories { get; } =
    [
        new("All", "bag.all", null),
        new("Equipment", "bag.equipment", ItemType.Equipment),
        new("SkillBook", "bag.skillbook", ItemType.SkillBook),
        new("SpecialSkillBook", "bag.specialbook", ItemType.SpecialSkillBook),
        new("TalentBook", "bag.talentbook", ItemType.TalentBook),
        new("Consumable", "bag.consumable", ItemType.Consumable),
        new("Booster", "bag.booster", ItemType.Booster),
        new("Utility", "bag.utility", ItemType.Utility),
        new("QuestItem", "bag.questitem", ItemType.QuestItem),
    ];

    public static IReadOnlyList<ItemTagDefinition> GetAvailableTags(
        IEnumerable<ItemDefinition> items,
        ItemType? itemType)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (itemType is null)
        {
            return [];
        }

        return items
            .Where(item => item.Type == itemType.Value)
            .SelectMany(item => item.Tags)
            .DistinctBy(tag => tag.Id, StringComparer.Ordinal)
            .OrderBy(tag => tag.Order)
            .ThenBy(tag => tag.Id, StringComparer.Ordinal)
            .ToList();
    }

    public static bool Matches(ItemDefinition item, ItemType? itemType, string? tagId)
    {
        ArgumentNullException.ThrowIfNull(item);
        return (itemType is null || item.Type == itemType.Value) &&
               (tagId is null || item.Tags.Any(tag => string.Equals(tag.Id, tagId, StringComparison.Ordinal)));
    }

    public static string FormatCategory(ItemDefinition item, DataText display = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        var itemTypeName = GetItemTypeName(item.Type, display);
        if (item.Tags.Count == 0)
        {
            return itemTypeName;
        }

        var tagNames = item.Tags
            .OrderBy(tag => tag.Order)
            .ThenBy(tag => tag.Id, StringComparer.Ordinal)
            .Select(tag => display.Name(tag));
        return $"{itemTypeName} · {string.Join(" / ", tagNames)}";
    }

    public static string FormatSlotName(EquipmentSlotType slotType, DataText display) =>
        slotType switch
        {
            EquipmentSlotType.Weapon => display.Ui("bag.weapon"),
            EquipmentSlotType.Armor => display.Ui("bag.armor"),
            EquipmentSlotType.Accessory => display.Ui("bag.accessory"),
            _ => slotType.ToString(),
        };

    public static string GetItemTypeName(ItemType itemType, DataText display = default) =>
        Categories.First(category => category.ItemType == itemType).Label(display);
}
