using Game.Application;
using Game.Core.Model;
using Game.Godot.Resources;
using Game.Presentation.Items;
using Godot;

namespace Game.Godot.UI;

public partial class ChestPanel : JyPanel
{
	[Export]
	public PackedScene ItemBoxScene { get; set; } = null!;

	private static readonly ItemCategoryOption[] Categories = ItemCatalogPresentation.Categories
		.Where(category => category.ItemType != ItemType.QuestItem)
		.ToArray();

	private readonly Dictionary<string, Button> _buttonsByCategoryKey = [];
	private ChestMode _mode = ChestMode.Deposit;
	private ItemCategoryOption _selectedCategory = Categories[0];

	private Button _depositModeButton = null!;
	private Button _withdrawModeButton = null!;
	private Button _leaveButton = null!;
	private CheckBox _quickTransferCheckBox = null!;
	private Label _titleLabel = null!;
	private Label _countLabel = null!;
	private Label _promptLabel = null!;
	private Label _capacityLabel = null!;
	private VirtualGrid _gridContainer = null!;
	private Label _emptyLabel = null!;
	private ItemTagBar _tagBar = null!;
	private IDisposable? _saveLoadedSubscription;

	public override void _Ready()
	{
		base._Ready();
		GetNode<TextureRect>("%Background").Texture = AssetResolver.LoadTexture("场景.商店");
		_depositModeButton = GetNode<Button>("%DepositModeButton");
		_withdrawModeButton = GetNode<Button>("%WithdrawModeButton");
		_leaveButton = GetNode<Button>("%LeaveButton");
		_quickTransferCheckBox = GetNode<CheckBox>("%QuickTransferCheckBox");
		_titleLabel = GetNode<Label>("%TitleLabel");
		_countLabel = GetNode<Label>("%CountLabel");
		_promptLabel = GetNode<Label>("%PromptLabel");
		_capacityLabel = GetNode<Label>("%CapacityLabel");
		_gridContainer = GetNode<VirtualGrid>("%VirtualGrid");
		_emptyLabel = GetNode<Label>("%EmptyLabel");
		_tagBar = GetNode<ItemTagBar>("%TagButtons");
		_tagBar.SelectionChanged += Refresh;

		InitializeCategoryButtons();
		var root = GetNode<Control>("ContentRoot");
		JianghuBook.Goods(root, _titleLabel, _gridContainer, _countLabel, _promptLabel);
		JianghuBook.Place(_quickTransferCheckBox, 164, 235, 218, 70);
		_quickTransferCheckBox.AddThemeFontSizeOverride("font_size", 24);
		_quickTransferCheckBox.RemoveThemeColorOverride("font_color");
		JianghuBook.Place(_capacityLabel, 1190, 881, 536, 60);
		_capacityLabel.AddThemeFontSizeOverride("font_size", 30);
		JianghuBook.Open(this, "chest", Presentation.Reading.VisualArea.Item, 600);
		CloseButton.Hide();
		void Translate()
		{
			_quickTransferCheckBox.Text = Game.Display.Ui("panel.quick_transfer");
			_depositModeButton.Text = Game.Display.Ui("chest.deposit");
			_withdrawModeButton.Text = Game.Display.Ui("chest.withdraw");
			_leaveButton.Text = Game.Display.Ui("panel.leave");
			_emptyLabel.Text = Game.Display.Ui("panel.empty_items");
			foreach (var category in Categories) _buttonsByCategoryKey[category.Key].Text = category.Label(Game.Display);
			Refresh();
		}
		Game.OnLanguageChanged(this, Translate);

		_depositModeButton.Pressed += () => SelectMode(ChestMode.Deposit);
		_withdrawModeButton.Pressed += () => SelectMode(ChestMode.Withdraw);
		_leaveButton.Pressed += QueueFree;
		_saveLoadedSubscription = Game.Session.Events.Subscribe<SaveLoadedEvent>(_ => QueueFree());

		Translate();
	}

	public override void HandleBack() => QueueFree();

	public override void _ExitTree()
	{
		_saveLoadedSubscription?.Dispose();
		_saveLoadedSubscription = null;
		base._ExitTree();
	}

	private void SelectMode(ChestMode mode)
	{
		_mode = mode;
		Refresh();
	}

	private void SelectCategory(ItemCategoryOption category)
	{
		_selectedCategory = category;
		_tagBar.ResetSelection();
		Refresh();
	}

	private void InitializeCategoryButtons()
	{
		var container = GetNode<VBoxContainer>("ContentRoot/CategoryButtons");
		var template = container.GetChildren().OfType<Button>().First();
		foreach (var child in container.GetChildren())
		{
			container.RemoveChild(child);
			child.QueueFree();
		}

		foreach (var category in Categories)
		{
			var button = (Button)template.Duplicate();
			button.Name = $"{category.Key}Button";
			button.UniqueNameInOwner = false;
			button.Text = category.Label(Game.Display);
			button.CustomMinimumSize = new Vector2(200, category.ItemType is null ? 62 : 56);
			button.AddThemeFontSizeOverride("font_size", category.ItemType is null ? 42 : 30);
			button.Pressed += () => SelectCategory(category);
			container.AddChild(button);
			_buttonsByCategoryKey.Add(category.Key, button);
		}
	}

	private void Refresh()
	{
		UpdateModeButtons();

		var chest = Game.ChestService.Open();
		var sourceEntries = GetEntriesForCurrentMode();
		_tagBar.SetItems(sourceEntries.Select(entry => entry.Definition), _selectedCategory.ItemType);
		UpdateCategoryButtons();
		var entries = sourceEntries
			.Where(EntryMatchesSelectedCategory)
			.OrderBy(entry => entry.EntryNumber)
			.ToList();

		_titleLabel.Text = Game.Display.Ui("chest.title");
		_countLabel.Text = Game.Display.Ui("bag.count", entries.Count);
		_promptLabel.Text = _mode == ChestMode.Deposit
			? Game.Display.Ui("chest.deposit_prompt")
			: Game.Display.Ui("chest.withdraw_prompt");
		_capacityLabel.Text = Game.Display.Ui("chest.capacity", chest.StoredItemCount, chest.Capacity);
		_emptyLabel.Visible = entries.Count == 0;

		_gridContainer.SetItems(entries, CreateItemBox, (box, entry, _) =>
			box.SetupTransferEntry(entry, _mode == ChestMode.Deposit ? Game.Display.Ui("chest.deposit") : Game.Display.Ui("chest.withdraw"), CanSelectEntry(entry, chest)));
	}

	private IReadOnlyList<InventoryEntry> GetEntriesForCurrentMode() =>
		_mode == ChestMode.Deposit
			? Game.State.Inventory.Entries
			: Game.State.Chest.Inventory.Entries;

	private bool EntryMatchesSelectedCategory(InventoryEntry entry) =>
		_tagBar.Matches(entry.Definition);

	private bool CanSelectEntry(InventoryEntry entry, ChestView chest)
	{
		if (_mode == ChestMode.Withdraw)
		{
			return true;
		}

		return ChestService.CanStore(entry.Definition) && chest.StoredItemCount < chest.Capacity;
	}

	private ShopItemBox CreateItemBox()
	{
		if (ItemBoxScene is null)
		{
			throw new InvalidOperationException("ItemBoxScene is not assigned.");
		}

		var instance = ItemBoxScene.Instantiate();
		if (instance is not ShopItemBox itemBox)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Chest item box scene root must be ShopItemBox.");
		}

		itemBox.InventoryEntrySelected += OnInventoryEntrySelected;
		return itemBox;
	}

	private void OnInventoryEntrySelected(InventoryEntry entry)
	{
		var chest = Game.ChestService.Open();
		var canTransfer = CanSelectEntry(entry, chest);
		var selection = Game.ChestService.Select(entry, _mode == ChestMode.Deposit);
		if (_quickTransferCheckBox.ButtonPressed)
		{
			if (!canTransfer)
			{
				UIRoot.Instance.ShowSuggestion(Game.Display.Ui("chest.cannot_transfer"));
				return;
			}

			TransferEntry(selection);
			return;
		}

		var owner = Game.CaptureOwner();
		var category = _selectedCategory;
		var tag = _tagBar.SelectedTagId;
		var actionLabel = _mode == ChestMode.Deposit ? Game.Display.Ui("chest.deposit") : Game.Display.Ui("chest.withdraw");
		UIRoot.Instance.ShowInventoryEntryDetailPanel(
			entry,
			new DetailPanelAction(
				canTransfer ? actionLabel : Game.Display.Ui("chest.cannot_deposit"),
				canTransfer,
				() =>
				{
					if (owner.IsAlive(this) && IsVisibleInTree() && _selectedCategory == category &&
						_tagBar.SelectedTagId == tag && selection.Deposit == (_mode == ChestMode.Deposit))
						TransferEntry(selection);
					return Task.CompletedTask;
				}));
	}

	private void TransferEntry(ChestTransfer selection)
	{
		try
		{
			var result = Game.ChestService.Confirm(selection);

			if (result.Success)
			{
				Game.Audio.PlaySfx("音效.装备");
				UIRoot.Instance.ShowToast(result.Message);
				Refresh();
				return;
			}

			UIRoot.Instance.ShowSuggestion(result.Message);
		}
		catch (Exception exception)
		{
			Game.Logger.Error("Chest transfer failed.", exception);
			UIRoot.Instance.ShowSuggestion(Game.Display.Ui("panel.unexpected"));
		}
	}

	private void UpdateModeButtons()
	{
		_depositModeButton.Disabled = _mode == ChestMode.Deposit;
		_withdrawModeButton.Disabled = _mode == ChestMode.Withdraw;
		_depositModeButton.Modulate = _mode == ChestMode.Deposit ? new Color(1.0f, 0.92f, 0.68f) : Colors.White;
		_withdrawModeButton.Modulate = _mode == ChestMode.Withdraw ? new Color(1.0f, 0.92f, 0.68f) : Colors.White;
	}

	private void UpdateCategoryButtons()
	{
		foreach (var category in Categories)
		{
			var button = _buttonsByCategoryKey[category.Key];
			var isSelected = category.Key == _selectedCategory.Key;
			button.Disabled = isSelected && _tagBar.SelectedTagId is null;
			button.Modulate = isSelected
				? new Color(1.0f, 0.92f, 0.68f)
				: Colors.White;
		}
	}

	private enum ChestMode
	{
		Deposit,
		Withdraw,
	}

}
