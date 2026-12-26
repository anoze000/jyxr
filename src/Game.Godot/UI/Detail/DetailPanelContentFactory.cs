using Game.Application.Formatters;
using Game.Application;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Godot.Resources;
using Game.Presentation.Items;
using Godot;

namespace Game.Godot.UI;

public static class DetailPanelContentFactory
{
	public static DetailPanelContent CreateSkill(SkillInstance skill, DetailPanelAction? action = null)
	{
		ArgumentNullException.ThrowIfNull(skill);

		return new DetailPanelContent(
			Game.Display.Name(skill),
			ResolveSkillCategory(skill),
			ResolveSkillIcon(skill),
			SkillDescriptionFormatter.FormatBbCodeCn(skill, Game.ContentRepository, Game.SkillMaxLevelPolicy, Game.Display),
			ResolveSkillTitleColor(skill),
			action,
			Game.ContentRepository.Panels.Has(InfoPage.Skill) ? reader => reader.Skill(skill) : null);
	}

	public static DetailPanelContent CreateInventoryEntry(
		InventoryEntry entry,
		DetailPanelAction? action = null)
	{
		ArgumentNullException.ThrowIfNull(entry);

		var content = entry switch
		{
			EquipmentInstanceInventoryEntry equipmentEntry => CreateEquipment(equipmentEntry.Equipment, action),
			StackInventoryEntry { Item: EquipmentDefinition } stack when Game.ContentRepository.Panels.Has(InfoPage.Equipment)
				=> CreateItem(entry.Definition, action) with { ReadInfo = reader => reader.Stack(stack) },
			StackInventoryEntry { IsEquipmentStack: false } item when Game.ContentRepository.Panels.Has(InfoPage.Item)
				=> CreateItem(item.Item, action) with { ReadInfo = reader => reader.Item(item) },
			_ => CreateItem(entry.Definition, action),
		};
		return entry is EquipmentInstanceInventoryEntry
			? content with { Category = $"{content.Category}   ◇ {entry.EntryNumber}" }
			: content;
	}

	public static DetailPanelContent CreateShopProduct(
		ShopProductView product,
		DetailPanelAction? action = null)
	{
		ArgumentNullException.ThrowIfNull(product);

		var item = product.Item;
		var price = ShopItemBox.FormatProductPrice(product);
		if (product.Definition.PaymentKey == null && product.Price is int actual && item != null && item.Price > actual)
			price += $"    {Game.Ui["book.regular"]} {item.Price}";
		if (product.RemainingClaims is int left) price += $"    {Game.Ui["book.left"]} {left}";
		var description = item == null ? product.Description : ItemDescriptionFormatter.FormatBbCodeCn(item, Game.ContentRepository, Game.Display);
		if (product.Definition.PaymentKey != null)
			description += Game.Display.Ui("shop.combined_hint", product.CombinedPrice);
		if (product.RemainingClaims == 0) description += "\n" + Game.Display.Ui("shop.sold_out");
		else if (action is { IsEnabled: false })
			description += "\n" + Game.Display.Ui(product.Price is int due && !Game.State.Currency.CanSpendSilver(due)
				? "shop.no_silver" : "shop.no_premium");
		return new DetailPanelContent(
			product.DisplayName,
			item == null ? Game.Display.Ui("shop.special_product") : ItemCatalogPresentation.FormatCategory(item, Game.Display),
			AssetResolver.LoadTexture(product.Picture),
			$"[color=red]{price}[/color]\n\n{description}",
			item == null ? Colors.Gold : ResolveItemTitleColor(item),
			action);
	}

	public static DetailPanelContent CreateItem(
		ItemDefinition item,
		DetailPanelAction? action = null)
	{
		ArgumentNullException.ThrowIfNull(item);

		return new DetailPanelContent(
			Game.Display.Name(item),
			ItemCatalogPresentation.FormatCategory(item, Game.Display),
			AssetResolver.LoadTexture(item.Picture),
			ItemDescriptionFormatter.FormatBbCodeCn(item, Game.ContentRepository, Game.Display),
			ResolveItemTitleColor(item),
			action);
	}

	public static DetailPanelContent CreateEquipment(
		EquipmentInstance equipment,
		DetailPanelAction? action = null,
		global::Game.Core.Model.Character.CharacterInstance? holder = null)
	{
		ArgumentNullException.ThrowIfNull(equipment);

		return new DetailPanelContent(
			Game.Display.Name(equipment.Definition),
			ItemCatalogPresentation.FormatCategory(equipment.Definition, Game.Display),
			AssetResolver.LoadTexture(equipment.Definition.Picture),
			ItemDescriptionFormatter.FormatBbCodeCn(equipment, Game.ContentRepository, Game.Display),
			ResolveEquipmentTitleColor(equipment),
			action,
			Game.ContentRepository.Panels.Has(InfoPage.Equipment) ? reader => reader.Equipment(equipment, holder) : null);
	}

	private static string ResolveSkillCategory(SkillInstance skill) =>
		skill switch
		{
			InternalSkillInstance => Game.Display.Ui("hero.internal"),
			ExternalSkillInstance => Game.Display.Ui("hero.external"),
			FormSkillInstance => Game.Display.Ui("hero.form"),
			LegendSkillInstance => Game.Display.Ui("hero.legend"),
			SpecialSkillInstance => Game.Display.Ui("hero.special"),
			_ => Game.Display.Ui("hero.skill"),
		};

	private static Texture2D? ResolveSkillIcon(SkillInstance skill)
	{
		var icon = AssetResolver.LoadTexture(skill.Icon);
		if (icon is not null)
		{
			return icon;
		}

		return skill is FormSkillInstance formSkill
			? AssetResolver.LoadTexture(formSkill.Parent.Icon)
			: null;
	}

	private static Color ResolveSkillTitleColor(SkillInstance skill) =>
		skill switch
		{
			InternalSkillInstance => Colors.Magenta,
			SpecialSkillInstance => Colors.CornflowerBlue,
			FormSkillInstance => Colors.Red,
			LegendSkillInstance => Colors.Orange,
			_ => Colors.White,
		};

	private static Color ResolveItemTitleColor(ItemDefinition item) =>
		item.Type switch
		{
			ItemType.TalentBook => Colors.Magenta,
			ItemType.Booster => Colors.Red,
			ItemType.SkillBook or ItemType.SpecialSkillBook => Colors.Yellow,
			ItemType.Equipment => Colors.White,
			_ => Colors.White,
		};

	private static Color ResolveEquipmentTitleColor(EquipmentInstance equipment) =>
		EquipmentAffixGroupCounter.Count(equipment.ExtraAffixes) switch
		{
			>= 4 => Colors.Magenta,
			3 => Colors.Yellow,
			2 => Colors.Green,
			1 => Colors.CornflowerBlue,
			_ => Colors.White,
		};
}
