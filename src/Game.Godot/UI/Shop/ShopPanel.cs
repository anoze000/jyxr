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

	private static readonly ItemCategoryOption SpecialCategory = new("Special", "shop.special", null);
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
		Localize();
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

		StyleBook();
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
		EnableLayout("shop", RefreshShopPage, _ => OpenSelectedProduct());
		Game.OnLanguageChanged(this, () =>
		{
			Localize();
			if (_visit is not { IsOpen: true }) return;
			_titleLabel.TooltipText = _titleLabel.Text = Game.Display.Name(_visit.Definition);
			foreach (var category in Categories) _buttonsByCategoryKey[category.Key].Text = category.Label(Game.Display);
			Refresh();
		});
	}

	private void Localize()
	{
		GetNode<CheckBox>("%QuickBuyCheckBox").Text = Game.Display.Ui("panel.quick_buy");
		GetNode<CheckBox>("%QuickSellCheckBox").Text = Game.Display.Ui("panel.quick_sell");
		GetNode<Button>("%BuyModeButton").Text = Game.Display.Ui("shop.bought");
		GetNode<Button>("%SellModeButton").Text = Game.Display.Ui("shop.sold");
		GetNode<Button>("%BuybackModeButton").Text = Game.Display.Ui("shop.bought_back");
		GetNode<Button>("%LeaveButton").Text = Game.Display.Ui("panel.leave");
		GetNode<Label>("%EmptyLabel").Text = Game.Display.Ui("panel.empty_items");
		GetNode<Label>("ContentRoot/CurrencyBar/SilverTitle").Text = Game.Display.Ui("panel.silver");
		GetNode<Label>("ContentRoot/CurrencyBar/GoldTitle").Text = Game.Display.Ui("panel.gold");
	}

	private void StyleBook()
	{
		var root = GetNode<Control>("ContentRoot");
		JianghuBook.Goods(root, _titleLabel, _gridContainer, _countLabel, _promptLabel);
		JianghuBook.Place(_quickBuyCheckBox, 164, 202, 210, 62);
		JianghuBook.Place(_quickSellCheckBox, 164, 286, 210, 62);
		foreach (var check in new[] { _quickBuyCheckBox, _quickSellCheckBox })
		{
			check.RemoveThemeColorOverride("font_color");
			check.RemoveThemeConstantOverride("outline_size");
			check.AddThemeFontSizeOverride("font_size", 24);
		}
		var wallet = root.GetNode<HBoxContainer>("CurrencyBar");
		wallet.AddThemeConstantOverride("separation", 17);
		foreach (var label in wallet.GetChildren().OfType<Label>()) label.AddThemeFontSizeOverride("font_size", 32);
		JianghuBook.Place(wallet, 1094, 880, 633, 60);
		JianghuBook.Open(this, "shop", Presentation.Reading.VisualArea.Item, 600);
	}

	private void RefreshShopPage()
	{
		if (CustomPage == null || _visit is not { IsOpen: true }) return;
		var view = Game.ShopService.Open(_shopId);
		CustomPage.Shop(Game.Display.Name(view.Definition), view.Products, CanBuy);
	}

	private void OpenSelectedProduct()
	{
		if (CustomPage is not { Product: { } product } page || _visit is not { IsOpen: true } visit) return;
		var valid = page.Confirmation();
		if (!visit.IsCurrentOffer(product))
		{
			RefreshShopPage();
			UIRoot.Instance.ShowSuggestion(Game.Display.Ui("shop.stale"));
			return;
		}
		var quote = visit.QuoteProduct(product);
		bool CurrentOffer() => _owner.IsAlive(this) && IsVisibleInTree() && _visit == visit && visit.IsOpen &&
			page == CustomPage && ReferenceEquals(page.Product, product);
		var canBuy = CanBuy(product);
		Control? detail = null;
		Task Submit()
		{
			if (!CurrentOffer() || !valid() || !canBuy || !CanBuy(product) || detail == null ||
				!_owner.IsAlive(detail) || !detail.IsVisibleInTree() || !UIRoot.Instance.CanRestoreFocus(detail))
				return Task.CompletedTask;
			return TradeAsync(quote, showToast: false);
		}
		detail = UIRoot.Instance.ShowShopProductDetailPanel(product, new DetailPanelAction(
			Game.Display.Ui(canBuy ? "shop.buy" : "shop.cannot_buy"), canBuy, Submit));
		detail.TreeExited += () =>
		{
			if (_owner.IsAlive(this) && page == CustomPage && IsInstanceValid(page) && page.IsVisibleInTree() &&
				UIRoot.Instance.CanRestoreFocus(this)) page.FocusStart();
		};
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
		_visit?.Dispose();
		_owner = Game.CaptureOwner();
		_visit = Game.ShopService.BeginVisit(_shopId);
		_mode = ShopMode.Buy;
		_selectedTagId = null;
		var shop = _visit.Definition;
		_selectedCategory = Categories[0];
		_buybackModeButton.Visible = shop.EnableBuyback;
		_titleLabel.TooltipText = _titleLabel.Text = Game.Display.Name(shop);
		_backgroundTexture.Texture = AssetResolver.LoadTexture(shop.Background);
		if (!Game.Audio.TrySceneMusic(SoundEvent.Shop, _shopId) && !string.IsNullOrWhiteSpace(shop.Music))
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
			button.Text = category.Label(Game.Display);
			button.Pressed += () => SelectCategory(category);
			_buttonsByCategoryKey.Add(category.Key, button);
		}
	}

	private void Refresh()
	{
		RefreshShopPage();
		UpdateModeButtons();
		UpdateCurrencyLabels();

		if (_visit is not { IsOpen: true })
		{
			UpdateCategoryButtons();
			return;
		}

		_promptLabel.Text = _mode switch
		{
			ShopMode.Buy => Game.Display.Ui("shop.buy_prompt"),
			ShopMode.Buyback => Game.Display.Ui("shop.buyback_prompt"),
			_ => Game.Display.Ui("shop.sell_prompt"),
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
			if (premium || exchange) AddTagButton(null, Game.Display.Ui("bag.all"));
			if (premium) AddTagButton("premium", Game.Display.Ui("shop.premium"));
			if (exchange) AddTagButton("exchange", Game.Display.Ui("shop.exchange"));
			if (_selectedTagId == "premium")
				products = products.Where(product => product.PremiumPrice is not null)
					.Select(product => product.Definition.PaymentKey != null ? product : product with { Price = null }).ToList();
			else if (_selectedTagId == "exchange")
				products = products.Where(product => product.Definition.Reward is YuanbaoRewardDefinition).ToList();
		}
		else
		{
			UpdateTagButtons(ResolveAvailableTags(sourceProducts.Select(product => product.Item).OfType<ItemDefinition>()));
		}
		UpdateCategoryButtons();
		_countLabel.Text = Game.Display.Ui("bag.count", products.Count);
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
		_countLabel.Text = Game.Display.Ui("bag.count", entries.Count);
		_emptyLabel.Visible = entries.Count == 0;

		_gridContainer.SetItems(entries, CreateItemBox, (box, entry, _) =>
		{
			var price = ShopService.GetSellPrice(entry.Definition);
			if (_mode == ShopMode.Buyback)
				box.SetupTransferEntry(entry, Game.Display.Ui("shop.repurchase", price), Game.State.Currency.CanSpendSilver(price));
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
		if (!visit.IsCurrentOffer(product))
		{
			Refresh();
			UIRoot.Instance.ShowSuggestion(Game.Display.Ui("shop.stale"));
			return;
		}
		var quote = visit.QuoteProduct(product);
		var category = _selectedCategory;
		var tag = _selectedTagId;
		Task Buy() => TradeAsync(() => _mode == ShopMode.Buy && category == _selectedCategory && tag == _selectedTagId &&
			CustomPage == null && visit == _visit ? quote() : ShopTransactionResult.Failed(Game.Display.Ui("shop.stale")), false);
		var canBuy = CanBuy(product);
		if (_quickBuyCheckBox.ButtonPressed && product.Definition.PaymentKey == null)
		{
			if (!canBuy)
			{
				UIRoot.Instance.ShowSuggestion(Game.Display.Ui("shop.buy_error"));
				return;
			}

			_ = Buy();
			return;
		}

		UIRoot.Instance.ShowShopProductDetailPanel(
			product,
			new DetailPanelAction(
				canBuy ? Game.Display.Ui("shop.buy") : Game.Display.Ui("shop.cannot_buy"),
				canBuy,
				Buy));
	}

	private void OnInventoryEntrySelected(InventoryEntry entry)
	{
		if (_visit is not { IsOpen: true } visit) return;
		var mode = _mode;
		if (mode == ShopMode.Buy) return;
		var category = _selectedCategory;
		var tag = _selectedTagId;
		var quote = visit.QuoteEntry(entry, mode == ShopMode.Buyback);
		Task Transfer() => TradeAsync(() => _mode == mode && category == _selectedCategory && tag == _selectedTagId &&
			CustomPage == null && visit == _visit ? quote() : ShopTransactionResult.Failed(Game.Display.Ui("shop.stale")));
		var sellPrice = ShopService.GetSellPrice(entry.Definition);
		if (_mode == ShopMode.Buyback)
		{
			UIRoot.Instance.ShowInventoryEntryDetailPanel(entry, new DetailPanelAction(
				Game.Display.Ui("shop.buyback", sellPrice) + " " + Game.Display.Ui("panel.silver"),
				Game.State.Currency.CanSpendSilver(sellPrice), Transfer, DisabledReason: Game.Display.Ui("shop.no_silver")));
			return;
		}

		var canSell = ShopService.CanSell(entry.Definition);
		if (_quickSellCheckBox.ButtonPressed)
		{
			if (!canSell)
			{
				UIRoot.Instance.ShowSuggestion(Game.Display.Ui("shop.sell_error"));
				return;
			}

			_ = Transfer();
			return;
		}

		UIRoot.Instance.ShowInventoryEntryDetailPanel(
			entry,
			new DetailPanelAction(
				canSell ? Game.Display.Ui("shop.sell", sellPrice) + " " + Game.Display.Ui("panel.silver") : Game.Display.Ui("shop.cannot_sell"),
				canSell,
				Transfer));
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
			UIRoot.Instance.ShowSuggestion(Game.Display.Ui("panel.unexpected"));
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

		Refresh();
		UIRoot.Instance.ShowSuggestion(result.Message);
	}

	private static bool CanBuy(ShopProductView product)
	{
		if (product.RemainingClaims == 0)
		{
			return false;
		}

		if (product.Definition.PaymentKey != null)
			return Game.State.Currency.CanSpendSilver(product.Price!.Value) &&
				Game.ProfileService.CanSpendYuanbao(product.PremiumPrice!.Value);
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
			AddTagButton(tag.Id, Game.Display.Name(tag));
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
