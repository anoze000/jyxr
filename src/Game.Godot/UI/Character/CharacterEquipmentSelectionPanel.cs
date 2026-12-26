using Game.Application;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Presentation.Items;
using Godot;

namespace Game.Godot.UI;

public partial class CharacterEquipmentSelectionPanel : JyPanel
{
	[Export]
	public PackedScene InventoryItemBoxScene { get; set; } = null!;

	private VirtualGrid _gridContainer = null!;
	private Label _titleLabel = null!;
	private Label _emptyLabel = null!;
	private Label _hintLabel = null!;

	private string _characterId = string.Empty;
	private EquipmentSlotType _slotType;
	private int _selection;
	private IDisposable? _saveLoadedSubscription;

	public override void _Ready()
	{
		base._Ready();
		GetNode<Label>("%EmptyLabel").Text = Game.Display.Ui("panel.no_equip");
		_gridContainer = GetNode<VirtualGrid>("%VirtualGrid");
		_titleLabel = GetNode<Label>("%TitleLabel");
		_emptyLabel = GetNode<Label>("%EmptyLabel");
		_hintLabel = GetNode<Label>("%HintLabel");
		JianghuBook.LabelStyle(_titleLabel, true);
		JianghuBook.LabelStyle(_hintLabel);
		JianghuBook.LabelStyle(_emptyLabel);
		JianghuBook.Place(_titleLabel, 525, 139, 830, 70);
		JianghuBook.Place(_hintLabel, 298, 218, 1310, 54);
		JianghuBook.Place(_gridContainer.GetParent<ScrollContainer>(), 310, 305, 1350, 599);
		JianghuBook.Open(this, "equipment", Presentation.Reading.VisualArea.Item);
		Game.OnLanguageChanged(this, () => { _emptyLabel.Text = Game.Display.Ui("panel.no_equip"); Refresh(); });
		_saveLoadedSubscription = Game.Session.Events.Subscribe<SaveLoadedEvent>(_ => QueueFree());
		Refresh();
	}

	public override void _ExitTree()
	{
		_saveLoadedSubscription?.Dispose();
		_saveLoadedSubscription = null;
		base._ExitTree();
	}

	public void Configure(string characterId, EquipmentSlotType slotType)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(characterId);
		_selection++;
		_characterId = characterId;
		_slotType = slotType;
		Refresh();
	}

	private void Refresh()
	{
		if (!IsInsideTree() || string.IsNullOrWhiteSpace(_characterId))
		{
			return;
		}

		var character = Game.State.Party.GetMember(_characterId);
		var entries = Game.State.Inventory.Entries
			.Where(IsMatchingEquipmentSlot)
			.Where(entry => Game.ItemUseService.AnalyzeTarget(entry, character).CanUse)
			.OrderBy(entry => entry.EntryNumber)
			.ToList();

		var slot = ItemCatalogPresentation.FormatSlotName(_slotType, Game.Display);
		_titleLabel.Text = Game.Display.Ui("bag.choose_slot", slot);
		_hintLabel.Text = Game.Display.Ui("bag.choose_equip", Game.Display.Name(character), slot);
		_emptyLabel.Visible = entries.Count == 0;

		_gridContainer.SetItems(entries, CreateItemBox, (box, entry, _) => box.Setup(entry));
	}

	private bool IsMatchingEquipmentSlot(InventoryEntry entry) =>
		entry.Definition is EquipmentDefinition equipment &&
		equipment.SlotType == _slotType;

	private InventoryItemBox CreateItemBox()
	{
		if (InventoryItemBoxScene is null)
		{
			throw new InvalidOperationException("InventoryItemBoxScene is not assigned.");
		}

		var instance = InventoryItemBoxScene.Instantiate();
		if (instance is not InventoryItemBox itemBox)
		{
			instance.QueueFree();
			throw new InvalidOperationException("InventoryItemBox scene root must be InventoryItemBox.");
		}

		itemBox.EntrySelected += OnEntrySelected;
		return itemBox;
	}

	private void OnEntrySelected(InventoryEntry entry)
	{
		if (!Game.State.Party.TryGetMember(_characterId, out var character) || !Game.State.Inventory.ContainsEntry(entry)) return;
		var owner = Game.CaptureOwner();
		var revision = entry.Revision;
		var selected = ++_selection;
		var previous = character.GetEquipment(_slotType);
		var candidate = Game.ItemUseService.AnalyzeTarget(entry, character);
		Control? detailPanel = null;
		var action = new DetailPanelAction(
			candidate.CanUse ? Game.Display.Ui("bag.equip") : Game.Display.Ui("bag.cannot_equip"),
			candidate.CanUse,
			() =>
			{
				if (owner.IsAlive(this) && selected == _selection && IsMatchingEquipmentSlot(entry) &&
					Game.State.Party.TryGetMember(_characterId, out var member) && ReferenceEquals(member, character) &&
					ReferenceEquals(previous, character.GetEquipment(_slotType)) &&
					Game.State.Inventory.ContainsEntry(entry) && entry.Revision == revision &&
					Game.ItemUseService.AnalyzeTarget(entry, character).CanUse)
					return EquipEntryAsync(entry, detailPanel);
				detailPanel?.QueueFree();
				if (owner.IsAlive(this)) UIRoot.Instance.ShowSuggestion(Game.Ui["book.stale"]);
				return Task.CompletedTask;
			},
			CloseAfterExecute: false);
		detailPanel = UIRoot.Instance.ShowInventoryEntryDetailPanel(entry, action);
	}

	private async Task EquipEntryAsync(InventoryEntry entry, Control? detailPanel)
	{
		var owner = Game.CaptureOwner();
		try
		{
			var result = await Game.ItemUseService.UseAsync(entry, _characterId);
			if (!owner.IsAlive(this)) return;
			if (!result.Success)
			{
				UIRoot.Instance.ShowSuggestion(result.Message);
				return;
			}

			Game.Audio.PlaySfx("音效.装备");
			UIRoot.Instance.ShowToast(result.Message);
			if (detailPanel is not null && GodotObject.IsInstanceValid(detailPanel))
			{
				detailPanel.QueueFree();
			}

			QueueFree();
		}
		catch (Exception exception)
		{
			Game.Logger.Error("Equipping character equipment failed.", exception);
			if (owner.IsAlive(this)) UIRoot.Instance.ShowSuggestion(Game.Display.Ui("panel.unexpected"));
		}
	}
}
