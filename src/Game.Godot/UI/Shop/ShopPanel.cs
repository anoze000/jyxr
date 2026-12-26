using System.Globalization;
using Game.Application;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Godot.Resources;
using Game.Presentation.Items;
using Godot;

namespace Game.Godot.UI;

public partial class ShopPanel : JyPanel
{
	[Export]
	public PackedScene ShopItemBoxScene { get; set; } = null!;
	[Export]
	public PackedScene TagButtonScene { get; set; } = null!;

	private static readonly ItemCategoryOption SpecialCategory = new("Special", "特殊", null);
	private static readonly ItemCategoryOption[] Categories =
		ItemCatalogPresentation.Categories.Append(SpecialCategory).ToArray();

	private readonly Dictionary<string, Button> _buttonsByCategoryKey = [];
	private string _shopId = string.Empty;
	private ShopService.ShopVisit? _visit;
	private Game.StateOwner _owner;
	private ShopMode _mode = ShopMode.Buy;
	private ItemCategoryOption _selectedCategory = Categories[0];
	private string? _selectedTagId;

	private TextureRect _backgroundTexture = null!;
	private Label _titleLabel = null!;
	private Button _buyModeButton = null!;
	private Button _sellModeButton = null!;
	private Button _buybackModeButton = null!;
	private Button _leaveButton = null!;
	private CheckBox _quickBuyCheckBox = null!;
	private CheckBox _quickSellCheckBox = null!;
	private Label _countLabel = null!;
	private VirtualGrid _gridContainer = null!;
	private Label _emptyLabel = null!;
	private Label _promptLabel = null!;
	private Label _silverLabel = null!;
	private Label _goldLabel = null!;
	private HFlowContainer _tagButtons = null!;
	private IDisposable? _saveLoadedSubscription;

	public override void _Ready()
	{
		base._Ready();
		_backgroundTexture = GetNode<TextureRect>("%BackgroundTexture");
		_titleLabel = GetNode<Label>("%TitleLabel");
		_buyModeButton = GetNode<Button>("%BuyModeButton");
		_sellModeButton = GetNode<Button>("%SellModeButton");
		_buybackModeButton = GetNode<Button>("%BuybackModeButton");
		_leaveButton = GetNode<Button>("%LeaveButton");
		_quickBuyCheckBox = GetNode<CheckBox>("%QuickBuyCheckBox");
		_quickSellCheckBox = GetNode<CheckBox>("%QuickSellCheckBox");
		_countLabel = GetNode<Label>("%CountLabel");
		_gridContainer = GetNode<VirtualGrid>("%VirtualGrid");
		_emptyLabel = GetNode<Label>("%EmptyLabel");
		_promptLabel = GetNode<Label>("%PromptLabel");
		_silverLabel = GetNode<Label>("%SilverLabel");
		_goldLabel = GetNode<Label>("%GoldLabel");
		_tagButtons = GetNode<HFlowContainer>("%TagButtons");

		InitializeCategoryButtons();

		_buyModeButton.Pressed += () => SelectMode(ShopMode.Buy);
		_sellModeButton.Pressed += () => SelectMode(ShopMode.Sell);
		_buybackModeButton.Pressed += () => SelectMode(ShopMode.Buyback);
		_leaveButton.Pressed += CloseShop;
		_saveLoadedSubscription = Game.Session.Events.Subscribe<SaveLoadedEvent>(_ => CloseShop());

		if (!string.IsNullOrWhiteSpace(_shopId))
		{
			LoadShop();
		}
	}

	public override void _ExitTree()
	{
		_visit?.Dispose();
		_saveLoadedSubscription?.Dispose();
		_saveLoadedSubscription = null;
		base._ExitTree();
	}

	private void CloseShop()
	{
		_visit?.Dispose();
		QueueFree();
	}

	public void Configure(string shopId)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(shopId);
		_shopId = shopId;
		if (IsInsideTree())
		{
			LoadShop();
		}
	}

	private void LoadShop()
	{
		_owner = Game.CaptureOwner();
		_visit = Game.ShopService.BeginVisit(_shopId);
		_mode = ShopMode.Buy;
		_selectedTagId = null;
		var shop = _visit.Definition;
		_buybackModeButton.Visible = shop.EnableBuyback;
		_titleLabel.Text = shop.Name;
		_backgroundTexture.Texture = AssetResolver.LoadTexture(shop.Background);
		if (!string.IsNullOrWhiteSpace(shop.Music))
		{
			Game.Audio.PlayBgm(shop.Music);
		}

		Refresh();
	}

	private void SelectMode(ShopMode mode)
	{
		_mode = mode;
		_selectedTagId = null;
		if (_mode != ShopMode.Buy && _selectedCategory.Key == SpecialCategory.Key)
		{
			_selectedCategory = Categories[0];
		}
		Refresh();
	}

	private void SelectCategory(ItemCategoryOption category)
	{
		_selectedCategory = category;
		_selectedTagId = null;
		Refresh();
	}

	private void InitializeCategoryButtons()
	{
		foreach (var category in Categories)
		{
			var button = GetNode<Button>($"%{category.Key}Button");
			button.Pressed += () => SelectCategory(category);
			_buttonsByCategoryKey.Add(category.Key, button);
		}
	}

	private void Refresh()
	{
		UpdateModeButtons();
		UpdateCurrencyLabels();

		if (_visit is not { IsOpen: true })
		{
			UpdateCategoryButtons();
			return;
		}

		_promptLabel.Text = _mode switch
		{
			ShopMode.Buy => "客官，挑件趁手的吧。",
			ShopMode.Buyback => "按卖出价回购，离开后失效。",
			_ => "有什么宝贝要出手？",
		};

		if (_mode == ShopMode.Buy)
		{
			RefreshProducts();
			return;
		}

		RefreshInventoryEntries(_mode == ShopMode.Buyback ? _visit.BuybackEntries : Game.State.Inventory.Entries);
	}

	private void RefreshProducts()
	{
		var sourceProducts = Game.ShopService.Open(_shopId).Products;
		var products = sourceProducts.Where(MatchesSelectedCategory).ToList();
		if (_selectedCategory == Categories[0])
		{
			ClearChildren(_tagButtons);
			var premium = products.Any(product => product.PremiumPrice is not null);
			var exchange = products.Any(product => product.Definition.Reward is YuanbaoRewardDefinition);
			if ((_selectedTagId == "premium" && !premium) || (_selectedTagId == "exchange" && !exchange))
				_selectedTagId = null;
			if (premium || exchange) AddTagButton(null, "全部");
			if (premium) AddTagButton("premium", "元宝购买");
			if (exchange) AddTagButton("exchange", "兑换元宝");
			if (_selectedTagId == "premium")
				products = products.Where(product => product.PremiumPrice is not null)
					.Select(product => product with { Price = null }).ToList();
			else if (_selectedTagId == "exchange")
				products = products.Where(product => product.Definition.Reward is YuanbaoRewardDefinition).ToList();
		}
		else
		{
			UpdateTagButtons(ResolveAvailableTags(sourceProducts.Select(product => product.Item).OfType<ItemDefinition>()));
		}
		UpdateCategoryButtons();
		_countLabel.Text = $"{products.Count} 项";
		_emptyLabel.Visible = products.Count == 0;

		_gridContainer.SetItems(products, CreateItemBox,
			(box, product, _) => box.SetupProduct(product, CanBuy(product)));
	}

	private void RefreshInventoryEntries(IReadOnlyList<InventoryEntry> sourceEntries)
	{
		var tags = ResolveAvailableTags(sourceEntries.Select(entry => entry.Definition));
		UpdateCategoryButtons();
		UpdateTagButtons(tags);
		var entries = sourceEntries
			.Where(entry => MatchesSelectedCategory(entry.Definition))
			.OrderBy(entry => entry.EntryNumber)
			.ToList();
		_countLabel.Text = $"{entries.Count} 项";
		_emptyLabel.Visible = entries.Count == 0;

		_gridContainer.SetItems(entries, CreateItemBox, (box, entry, _) =>
		{
			var price = ShopService.GetSellPrice(entry.Definition);
			if (_mode == ShopMode.Buyback)
				box.SetupTransferEntry(entry, $"购回 {price}", Game.State.Currency.CanSpendSilver(price));
			else
				box.SetupInventoryEntry(entry, price, ShopService.CanSell(entry.Definition));
		});
	}

	private ShopItemBox CreateItemBox()
	{
		if (ShopItemBoxScene is null)
		{
			throw new InvalidOperationException("ShopItemBoxScene is not assigned.");
		}

		var instance = ShopItemBoxScene.Instantiate();
		if (instance is not ShopItemBox itemBox)
		{
			instance.QueueFree();
			throw new InvalidOperationException("ShopItemBox scene root must be ShopItemBox.");
		}

		itemBox.ProductSelected += OnProductSelected;
		itemBox.InventoryEntrySelected += OnInventoryEntrySelected;
		return itemBox;
	}

	private void OnProductSelected(ShopProductView product)
	{
		if (_visit is not { IsOpen: true } visit) return;
		Task Buy() => TradeAsync(() => visit.Buy(product.ProductId, product.DefaultCurrencyKind), showToast: false);
		var canBuy = CanBuy(product);
		if (_quickBuyCheckBox.ButtonPressed)
		{
			if (!canBuy)
			{
				UIRoot.Instance.ShowSuggestion("当前不可购买。");
				return;
			}

			_ = Buy();
			return;
		}

		UIRoot.Instance.ShowShopProductDetailPanel(
			product,
			new DetailPanelAction(
				canBuy ? "购买" : "不可购买",
				canBuy,
				Buy));
	}

	private void OnInventoryEntrySelected(InventoryEntry entry)
	{
		if (_visit is not { IsOpen: true } visit) return;
		var sellPrice = ShopService.GetSellPrice(entry.Definition);
		if (_mode == ShopMode.Buyback)
		{
			UIRoot.Instance.ShowInventoryEntryDetailPanel(entry, new DetailPanelAction(
				$"回购 {sellPrice}", Game.State.Currency.CanSpendSilver(sellPrice),
				() => TradeAsync(() => visit.BuyBack(entry))));
			return;
		}

		Task Sell() => TradeAsync(() => visit.Sell(entry));
		var canSell = ShopService.CanSell(entry.Definition);
		if (_quickSellCheckBox.ButtonPressed)
		{
			if (!canSell)
			{
				UIRoot.Instance.ShowSuggestion("当前不可卖。");
				return;
			}

			_ = Sell();
			return;
		}

		UIRoot.Instance.ShowInventoryEntryDetailPanel(
			entry,
			new DetailPanelAction(
				canSell ? $"卖出 {sellPrice}" : "不可卖",
				canSell,
				Sell));
	}

	private Task TradeAsync(Func<ShopTransactionResult> trade, bool showToast = true)
	{
		if (!_owner.IsAlive(this)) return Task.CompletedTask;
		try
		{
			HandleTransactionResult(trade(), showToast);
		}
		catch (Exception exception)
		{
			Game.Logger.Error("Shop transaction failed.", exception);
			UIRoot.Instance.ShowSuggestion(exception.Message);
		}
		return Task.CompletedTask;
	}

	private void HandleTransactionResult(ShopTransactionResult result, bool showToast)
	{
		if (result.Success)
		{
			Game.Audio.PlaySfx("音效.装备");
			if (showToast)
			{
				UIRoot.Instance.ShowToast(result.Message);
			}

			Refresh();
			return;
		}

		UIRoot.Instance.ShowSuggestion(result.Message);
	}

	private static bool CanBuy(ShopProductView product)
	{
		if (product.RemainingClaims == 0)
		{
			return false;
		}

		var price = product.GetUnitPrice(product.DefaultCurrencyKind);
		return price is not null && product.DefaultCurrencyKind switch
		{
			ShopCurrencyKind.Silver => Game.State.Currency.CanSpendSilver(price.Value),
			ShopCurrencyKind.Gold => Game.ProfileService.CanSpendYuanbao(price.Value),
			_ => false,
		};
	}

	private bool MatchesSelectedCategory(ItemDefinition item) =>
		ItemCatalogPresentation.Matches(item, _selectedCategory.ItemType, _selectedTagId);

	private bool MatchesSelectedCategory(ShopProductView product)
	{
		if (_selectedCategory.Key == SpecialCategory.Key)
		{
			return product.IsSpecial;
		}

		if (_selectedCategory.ItemType is null)
		{
			return true;
		}

		return product.Item is not null && MatchesSelectedCategory(product.Item);
	}

	private IReadOnlyList<ItemTagDefinition> ResolveAvailableTags(IEnumerable<ItemDefinition> items)
	{
		var tags = ItemCatalogPresentation.GetAvailableTags(items, _selectedCategory.ItemType);
		if (_selectedTagId is not null && !tags.Any(tag => tag.Id == _selectedTagId))
		{
			_selectedTagId = null;
		}
		return tags;
	}

	private void UpdateTagButtons(IReadOnlyList<ItemTagDefinition> tags)
	{
		ClearChildren(_tagButtons);
		if (_selectedCategory.ItemType is null)
		{
			return;
		}

		foreach (var tag in tags)
		{
			AddTagButton(tag.Id, tag.Name);
		}
	}

	private void AddTagButton(string? tagId, string displayName)
	{
		if (TagButtonScene is null)
		{
			throw new InvalidOperationException("TagButtonScene is not assigned.");
		}

		var instance = TagButtonScene.Instantiate();
		if (instance is not InventoryTagButton button)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Tag button scene root must be InventoryTagButton.");
		}

		button.Configure(
			displayName,
			string.Equals(_selectedTagId, tagId, StringComparison.Ordinal),
			() =>
			{
				_selectedTagId = tagId;
				Refresh();
			});
		_tagButtons.AddChild(button);
	}

	private void UpdateModeButtons()
	{
		_buyModeButton.Disabled = _mode == ShopMode.Buy;
		_sellModeButton.Disabled = _mode == ShopMode.Sell;
		_buybackModeButton.Disabled = _mode == ShopMode.Buyback;
		_buyModeButton.Modulate = _mode == ShopMode.Buy ? new Color(1.0f, 0.92f, 0.68f) : Colors.White;
		_sellModeButton.Modulate = _mode == ShopMode.Sell ? new Color(1.0f, 0.92f, 0.68f) : Colors.White;
		_buybackModeButton.Modulate = _mode == ShopMode.Buyback ? new Color(1.0f, 0.92f, 0.68f) : Colors.White;
	}

	private void UpdateCategoryButtons()
	{
		foreach (var category in Categories)
		{
			var button = _buttonsByCategoryKey[category.Key];
			button.Visible = category.Key != SpecialCategory.Key || _mode == ShopMode.Buy;
			var isSelected = category.Key == _selectedCategory.Key;
			button.Disabled = isSelected && _selectedTagId is null;
			button.Modulate = isSelected
				? new Color(1.0f, 0.92f, 0.68f)
				: Colors.White;
		}
	}

	private void UpdateCurrencyLabels()
	{
		_silverLabel.Text = Game.State.Currency.Silver.ToString(CultureInfo.InvariantCulture);
		_goldLabel.Text = Game.Profile.Yuanbao.ToString(CultureInfo.InvariantCulture);
	}

	private static void ClearChildren(Node parent)
	{
		foreach (var child in parent.GetChildren())
		{
			parent.RemoveChild(child);
			child.QueueFree();
		}
	}

	private enum ShopMode
	{
		Buy,
		Sell,
		Buyback,
	}

}
