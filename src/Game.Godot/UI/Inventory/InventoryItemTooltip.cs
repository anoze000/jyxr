using Game.Application.Formatters;
using Game.Core.Definitions;
using Game.Core.Model;
using Godot;

namespace Game.Godot.UI;

public partial class InventoryItemTooltip : PanelContainer
{
	private Label _nameLabel = null!;
	private RichTextLabel _contentLabel = null!;
	private InventoryEntry? _entry;
	private EquipmentInstance? _equipment;
	private ItemDefinition? _item;

	public override void _Ready()
	{
		_nameLabel = GetNode<Label>("%NameLabel");
		_contentLabel = GetNode<RichTextLabel>("%ContentLabel");
		Theme = JianghuTheme.Create(Presentation.Reading.VisualArea.Item, ReadingTypography.Current, Game.TextLanguage);
		RemoveThemeStyleboxOverride("panel");
		JianghuBook.LabelStyle(_nameLabel, true);
		_nameLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		Refresh();
	}

	public void Setup(InventoryEntry entry)
	{
		ArgumentNullException.ThrowIfNull(entry);
		_entry = entry;
		_equipment = null;
		_item = null;
		Refresh();
	}

	public void Setup(EquipmentInstance equipment)
	{
		ArgumentNullException.ThrowIfNull(equipment);
		_equipment = equipment;
		_entry = null;
		_item = null;
		Refresh();
	}

	public void Setup(ItemDefinition item)
	{
		ArgumentNullException.ThrowIfNull(item);
		_item = item;
		_entry = null;
		_equipment = null;
		Refresh();
	}

	private void Refresh()
	{
		if (!IsInsideTree()) return;
		Read();
		_contentLabel.Text = JianghuBook.Ink(_contentLabel.Text);
	}

	private void Read()
	{
		if (!IsInsideTree())
		{
			return;
		}

		if (_equipment is not null)
		{
			_nameLabel.Text = Game.Display.Name(_equipment.Definition);
			_contentLabel.Text = ItemDescriptionFormatter.FormatBbCodeCn(_equipment, Game.ContentRepository, Game.Display);
			return;
		}

		if (_item is not null)
		{
			_nameLabel.Text = Game.Display.Name(_item);
			_contentLabel.Text = ItemDescriptionFormatter.FormatBbCodeCn(_item, Game.ContentRepository, Game.Display);
			return;
		}

		if (_entry is null)
		{
			return;
		}

		_nameLabel.Text = Game.Display.Name(_entry.Definition);
		_contentLabel.Text = _entry switch
		{
			EquipmentInstanceInventoryEntry equipment => ItemDescriptionFormatter.FormatBbCodeCn(equipment.Equipment, Game.ContentRepository, Game.Display),
			_ => ItemDescriptionFormatter.FormatBbCodeCn(_entry.Definition, Game.ContentRepository, Game.Display),
		};
	}
}
