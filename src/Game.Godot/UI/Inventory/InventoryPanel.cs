using Game.Application;
using Game.Core.Model;
using Game.Presentation.Items;
using Godot;

namespace Game.Godot.UI;

public partial class InventoryPanel : JyPanel
{
	[Export]
	public PackedScene InventoryItemBoxScene { get; set; } = null!;

	[Export]
	public PackedScene ItemTargetSelectionPanelScene { get; set; } = null!;

	private static readonly IReadOnlyList<ItemCategoryOption> Categories = ItemCatalogPresentation.Categories;

	private readonly List<IDisposable> _subscriptions = [];
	private readonly Dictionary<string, Button> _buttonsByCategoryKey = [];

	private readonly Button _switch = new() { Name = "ViewMode", FocusMode = FocusModeEnum.All };
	private readonly Dictionary<Button, InventoryEntry> _rows = [];
	private bool _list;
	private InventoryEntry? _selection;
	private VirtualGrid _gridContainer = null!;
	private Label _emptyLabel = null!;
	private Label _countLabel = null!;
	private ItemTagBar _tagBar = null!;
	private ItemCategoryOption _selectedCategory = Categories[0];

	public override void _Ready()
	{
		base._Ready();
		GetNode<Label>("ContentRoot/TitleLabel").Text = Game.Display.Ui("panel.inventory");
		GetNode<Label>("%EmptyLabel").Text = Game.Display.Ui("panel.empty_items");
		_gridContainer = GetNode<VirtualGrid>("%VirtualGrid");
		_emptyLabel = GetNode<Label>("%EmptyLabel");
		_countLabel = GetNode<Label>("%CountLabel");
		_tagBar = GetNode<ItemTagBar>("%TagButtons");
		_tagBar.SelectionChanged += Refresh;

		InitializeCategoryButtons();
		var root = GetNode<Control>("ContentRoot");
		var title = root.GetNode<Label>("TitleLabel");
		JianghuBook.LabelStyle(title, true);
		JianghuBook.LabelStyle(_emptyLabel);
		JianghuBook.LabelStyle(_countLabel);
		JianghuBook.Place(title, 494, 142, 820, 78);
		JianghuBook.Place(_countLabel, 213, 150, 185, 68);
		JianghuBook.Place(root.GetNode<Control>("GoodsLayout"), 475, 242, 1248, 665);
		var categories = root.GetNode<VBoxContainer>("CategoryButtons");
		JianghuBook.Place(categories, 186, 244, 216, 652);
		categories.AddThemeConstantOverride("separation", 8);
		foreach (var button in _buttonsByCategoryKey.Values) JianghuBook.ActionStyle(button, 29);
		root.AddChild(_switch);
		JianghuBook.Place(_switch, 1320, 144, 174, 70);
		_switch.Pressed += ToggleView;
		JianghuBook.Open(this, "inventory", Presentation.Reading.VisualArea.Item, 438);
		var themes = UIRoot.Instance.Themes;
		themes.Identify(_gridContainer, "grid", "inventory.grid");
		themes.Identify(_countLabel, "label", "inventory.count");
		themes.Identify(_emptyLabel, "label", "inventory.empty");
		themes.Identify(GetNode<Label>("ContentRoot/TitleLabel"), "label", "inventory.heading");
		foreach (var button in _buttonsByCategoryKey.Values) themes.Identify(button, "tab");

		_subscriptions.Add(Game.Session.Events.Subscribe<InventoryChangedEvent>(OnInventoryChanged));
		_subscriptions.Add(Game.Session.Events.Subscribe<SaveLoadedEvent>(OnSaveLoaded));
		Refresh();
		EnableLayout("inventory", Refresh, _ =>
		{
			if (CustomPage?.OpenEntry() is { } entry) OnEntrySelected(entry);
		});
		Game.OnLanguageChanged(this, () =>
		{
			title.Text = Game.Display.Ui("panel.inventory");
			_emptyLabel.Text = Game.Display.Ui("panel.empty_items");
			foreach (var category in Categories) _buttonsByCategoryKey[category.Key].Text = category.Label(Game.Display);
			Refresh();
		});
	}

	public override void _ExitTree()
	{
		foreach (var subscription in _subscriptions)
		{
			subscription.Dispose();
		}

		_subscriptions.Clear();
		base._ExitTree();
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
			button.CustomMinimumSize = new Vector2(200, category.ItemType is null ? 70 : 62);
			button.Pressed += () => SelectCategory(category);
			container.AddChild(button);
			_buttonsByCategoryKey.Add(category.Key, button);
		}
	}

	private void Refresh()
	{
		var sourceEntries = Game.State.Inventory.Entries;
		_tagBar.SetItems(sourceEntries.Select(entry => entry.Definition), _selectedCategory.ItemType);
		UpdateCategoryButtons();
		var entries = sourceEntries
			.Where(EntryMatchesSelectedCategory)
			.OrderBy(entry => entry.EntryNumber)
			.ToList();

		_countLabel.Text = Game.Display.Ui("bag.count", entries.Count);
		_emptyLabel.Visible = entries.Count == 0;

		_switch.Text = Game.Ui[_list ? "book.grid" : "book.list"];
		if (_list)
			_gridContainer.SetItems(entries, CreateRow, (row, entry, _) =>
			{
				_rows[row] = entry;
				var number = entry is StackInventoryEntry stack ? $"× {stack.Quantity}" : $"◇ {entry.EntryNumber}";
				row.Icon = Resources.AssetResolver.LoadTexture(entry.Definition.Picture);
				row.Text = $"  {number}     {ItemCatalogPresentation.FormatCategory(entry.Definition, Game.Display)}    {Game.Display.Name(entry.Definition)}";
				row.TooltipText = row.Text;
			});
		else
			_gridContainer.SetItems(entries, CreateItemBox, (box, entry, _) => box.Setup(entry));
		CustomPage?.Inventory(entries);
	}

	private Button CreateRow()
	{
		var row = new Button { ClipText = true, ExpandIcon = true, Alignment = HorizontalAlignment.Left,
			TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
		row.AddThemeConstantOverride("icon_max_width", 54);
		row.FocusEntered += () =>
		{
			if (_rows.TryGetValue(row, out var entry)) _selection = entry;
		};
		row.Pressed += () =>
		{
			if (row.IsVisibleInTree() && _rows.TryGetValue(row, out var entry)) OnEntrySelected(entry);
		};
		row.TreeExiting += () => _rows.Remove(row);
		return row;
	}

	private void ToggleView()
	{
		_list = !_list;
		UIRoot.Instance.Themes.Restyle(_gridContainer, () =>
		{
			_gridContainer.Columns = _list ? 1 : 6;
			_gridContainer.CellSize = _list ? new(1170, 84) : new(180, 180);
			_gridContainer.Separation = _list ? new(0, 8) : new(18, 34);
		});
		Refresh();
		var selected = _selection;
		Callable.From(() =>
		{
			if (!IsInsideTree() || IsQueuedForDeletion() || CustomPage != null || !UIRoot.Instance.CanRestoreFocus(this)) return;
			int index = Game.State.Inventory.Entries.Where(EntryMatchesSelectedCategory).OrderBy(x => x.EntryNumber)
				.ToList().FindIndex(x => ReferenceEquals(x, selected));
			_gridContainer.FocusItem(Math.Max(index, 0));
		}).CallDeferred();
	}

	private bool EntryMatchesSelectedCategory(InventoryEntry entry) =>
		_tagBar.Matches(entry.Definition);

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

		itemBox.FocusEntered += () => _selection = itemBox.Entry;
		itemBox.EntrySelected += OnEntrySelected;
		return itemBox;
	}

	private void OnEntrySelected(InventoryEntry entry)
	{
		if (!Game.State.Inventory.ContainsEntry(entry)) { Refresh(); return; }
		_selection = entry;
		var revision = entry.Revision;
		var category = _selectedCategory;
		var tag = _tagBar.SelectedTagId;
		bool list = _list;
		var owner = Game.CaptureOwner();
		var page = CustomPage;
		var valid = page?.Confirmation();
		var analysis = Game.ItemUseService.Analyze(entry);
		var action = new DetailPanelAction(
			analysis.IsSupported ? ResolveEntryActionLabel(entry) : Game.Display.Ui("bag.cannot_use"),
			analysis.IsSupported,
			() =>
			{
				if (owner.IsAlive(this) && page == CustomPage && list == _list && _selection == entry &&
					category == _selectedCategory && tag == _tagBar.SelectedTagId &&
					(valid == null || valid() && ReferenceEquals(page!.OpenEntry(), entry)) &&
					Game.State.Inventory.ContainsEntry(entry) && entry.Revision == revision &&
					Game.ItemUseService.Analyze(entry).IsSupported)
					ShowTargetSelectionPanel(entry);
				else if (owner.IsAlive(this)) UIRoot.Instance.ShowSuggestion(Game.Ui["book.stale"]);
				return Task.CompletedTask;
			}, DisabledReason: analysis.IsSupported ? null : analysis.Message);
		var detail = UIRoot.Instance.ShowInventoryEntryDetailPanel(entry, action);
		if (page != null)
			detail.TreeExited += () =>
			{
				if (IsInstanceValid(page) && ReferenceEquals(page, CustomPage) && page.IsVisibleInTree() &&
					!IsQueuedForDeletion() && UIRoot.Instance.CanRestoreFocus(this)) page.FocusStart();
			};
	}

	private void ShowTargetSelectionPanel(InventoryEntry entry)
	{
		if (ItemTargetSelectionPanelScene is null)
		{
			throw new InvalidOperationException("ItemTargetSelectionPanelScene is not assigned.");
		}

		var instance = ItemTargetSelectionPanelScene.Instantiate();
		if (instance is not ItemTargetSelectionPanel panel)
		{
			instance.QueueFree();
			throw new InvalidOperationException("ItemTargetSelectionPanel scene root must be ItemTargetSelectionPanel.");
		}

		panel.Configure(entry);
		UIRoot.Instance.ShowModalPanel(panel);
	}

	private static string ResolveEntryActionLabel(InventoryEntry entry) =>
		entry.Definition.Type == ItemType.Equipment ? Game.Display.Ui("bag.equip") : Game.Display.Ui("bag.use");

	private void UpdateCategoryButtons()
	{
		foreach (var category in Categories)
		{
			var button = _buttonsByCategoryKey[category.Key];
			var isSelected = category.Key == _selectedCategory.Key;
			button.Disabled = isSelected && _tagBar.SelectedTagId is null;
			UIRoot.Instance.Themes.Mark(button, Content.Themes.VisualState.Selected, isSelected);
			button.Modulate = isSelected
				? new Color(1.0f, 0.92f, 0.68f)
				: Colors.White;
		}
	}

	private void OnInventoryChanged(InventoryChangedEvent _) => Refresh();

	private void OnSaveLoaded(SaveLoadedEvent _) => Refresh();

}
