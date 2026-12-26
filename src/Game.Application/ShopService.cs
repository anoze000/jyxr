using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Application;

public sealed class ShopService
{
    private const decimal SellPriceRatio = 0.5m;
    private readonly GameSession _session;
    private List<InventoryEntry>? _activeBuyback;

    public ShopService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    private GameState State => _session.State;

    // Each visit owns a distinct ledger, even when revisiting the same shop.
    // Keep the ledger as its identity; the panel owns the disposable visit.
    public ShopVisit BeginVisit(string shopId)
    {
        var shop = _session.ContentRepository.GetShop(shopId);
        _activeBuyback?.Clear();
        _activeBuyback = [];
        return new ShopVisit(this, shop, _activeBuyback);
    }

    public ShopView Open(string shopId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shopId);

        var shop = _session.ContentRepository.GetShop(shopId);
        var products = shop.Products
            .Where(product => IsUnlocked(product) && IsAvailable(product.Reward))
            .Select(product => CreateProductView(shop.Id, product))
            .ToList();

        return new ShopView(shop, products);
    }

    public ShopTransactionResult Buy(
        string shopId,
        string productId,
        int quantity = 1,
        ShopCurrencyKind? currencyKind = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shopId);
        ArgumentException.ThrowIfNullOrWhiteSpace(productId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        var shop = _session.ContentRepository.GetShop(shopId);
        var productDefinition = shop.Products.SingleOrDefault(product =>
            string.Equals(product.Id, productId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Shop '{shopId}' has no product '{productId}'.");
        if (!IsUnlocked(productDefinition))
        {
            return ShopTransactionResult.Failed("该商品尚未解锁。");
        }
        if (!IsAvailable(productDefinition.Reward))
        {
            return ShopTransactionResult.Failed($"【{_session.RewardGrantService.GetDisplayName(productDefinition.Reward)}】已达等级上限。");
        }

        var product = CreateProductView(shop.Id, productDefinition);
        var selectedCurrency = currencyKind ?? product.DefaultCurrencyKind;
        var unitPrice = product.GetUnitPrice(selectedCurrency);
        if (unitPrice is null)
        {
            throw new InvalidOperationException($"Shop product '{product.DisplayName}' cannot be bought with {selectedCurrency}.");
        }

        if (product.RemainingClaims is not null && quantity > product.RemainingClaims.Value)
        {
            return ShopTransactionResult.Failed($"【{product.DisplayName}】已达购买上限。");
        }

        var price = (long)unitPrice.Value * quantity;
        if (price > int.MaxValue || !CanSpend(selectedCurrency, (int)price))
        {
            return ShopTransactionResult.Failed(selectedCurrency == ShopCurrencyKind.Silver ? "银两不足。" : "元宝不足。");
        }

        // 在扣款前解析整单，并检查库存、跨档货币和限购记录能否同时容纳。
        if (quantity > int.MaxValue - product.PurchasedQuantity ||
            (long)productDefinition.Reward.Quantity * quantity > int.MaxValue)
        {
            return ShopTransactionResult.Failed("购买数量超出上限。");
        }
        var reward = _session.RewardGrantService.Resolve(productDefinition.Reward, quantity);
        if (reward is StackItemRewardGrant stack && !State.Inventory.CanAddItem(stack.Item, stack.Quantity))
        {
            return ShopTransactionResult.Failed("物品数量超出背包上限。");
        }
        var yuanbaoCost = selectedCurrency == ShopCurrencyKind.Gold ? (int)price : 0;
        if (reward is YuanbaoRewardGrant yuanbao && yuanbao.Quantity > int.MaxValue - (_session.Profile.Yuanbao - yuanbaoCost))
        {
            return ShopTransactionResult.Failed("元宝数量超出上限。");
        }

        Spend(selectedCurrency, (int)price);
        State.Shop.AddPurchasedQuantity(shop.Id, productDefinition.Id, quantity, GetPeriodStartDay(productDefinition));
        _session.RewardGrantService.Apply(reward);
        if (selectedCurrency == ShopCurrencyKind.Silver)
        {
            _session.Events.Publish(new CurrencyChangedEvent());
        }
        else if (reward is not (YuanbaoRewardGrant or SkillMaxLevelRewardGrant))
        {
            _session.Events.Publish(new ProfileChangedEvent());
        }

        return ShopTransactionResult.Succeeded(FormatTransactionMessage("买入", product.DisplayName, quantity));
    }

    public ShopTransactionResult Sell(InventoryEntry entry, int quantity = 1) => SellCore(entry, quantity, null);

    private ShopTransactionResult SellCore(InventoryEntry entry, int quantity, List<InventoryEntry>? buyback)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        if (!State.Inventory.ContainsEntry(entry))
        {
            return ShopTransactionResult.Failed("物品已不在背包中。");
        }
        if (!CanSell(entry.Definition))
        {
            return ShopTransactionResult.Failed($"【{entry.Definition.Name}】不能出售。");
        }

        var totalPrice = (long)GetSellPrice(entry.Definition) * quantity;
        if (totalPrice > int.MaxValue - State.Currency.Silver)
        {
            return ShopTransactionResult.Failed("银两数量超出上限。");
        }

        switch (entry)
        {
            case StackInventoryEntry stack:
                if (quantity > stack.Quantity)
                {
                    return ShopTransactionResult.Failed($"【{entry.Definition.Name}】数量不足。");
                }

                State.Inventory.RemoveItem(stack.Definition, quantity);
                buyback?.Add(new StackInventoryEntry(stack.EntryNumber, stack.Definition, quantity));
                break;

            case EquipmentInstanceInventoryEntry equipment:
                if (quantity != 1)
                {
                    return ShopTransactionResult.Failed("独立装备一次只能出售 1 件。");
                }

                State.Inventory.RemoveEquipmentInstance(equipment.Equipment.Id);
                buyback?.Add(equipment);
                break;

            default:
                throw new InvalidOperationException($"Unsupported inventory entry type '{entry.GetType().Name}'.");
        }

        State.Currency.AddSilver((int)totalPrice);
        _session.Events.Publish(new InventoryChangedEvent());
        _session.Events.Publish(new CurrencyChangedEvent());
        return ShopTransactionResult.Succeeded(FormatTransactionMessage("卖出", entry.Definition.Name, quantity));
    }

    public static int GetSellPrice(ItemDefinition item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Price <= 0 ? 0 : Math.Max(1, (int)Math.Floor(item.Price * SellPriceRatio));
    }

    public static bool CanSell(ItemDefinition item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Price > 0;
    }

    private bool IsUnlocked(ShopProductDefinition product) =>
        product.RequiredStoryId is null || State.Story.IsStoryCompleted(product.RequiredStoryId);

    private int? GetPeriodStartDay(ShopProductDefinition product) =>
        product.RefreshDays is int days ? State.Clock.TotalDays / days * days : null;

    private ShopProductView CreateProductView(string shopId, ShopProductDefinition product)
    {
        var purchasedQuantity = State.Shop.GetPurchasedQuantity(shopId, product.Id, GetPeriodStartDay(product));
        int? remainingClaims = product.MaxClaims is null
            ? null
            : Math.Max(0, product.MaxClaims.Value - purchasedQuantity);
        if (product.Reward is SkillMaxLevelRewardDefinition fragment)
        {
            var levels = _session.RewardGrantService.GetRemainingSkillMaxLevelBonus(fragment.SkillKind, fragment.SkillId);
            remainingClaims = Math.Min(remainingClaims ?? int.MaxValue, levels / fragment.Quantity);
        }
        var item = product.Reward is ItemRewardDefinition itemReward
            ? _session.ContentRepository.GetItem(itemReward.ItemId)
            : null;
        int? price = product.PremiumPrice is not null && product.Price is null
            ? null
            : product.Price ?? item?.Price;
        var displayName = _session.RewardGrantService.GetDisplayName(product.Reward);
        var (picture, description) = ResolvePresentation(product.Reward, item);

        return new ShopProductView(
            product.Id,
            product,
            item,
            displayName,
            picture,
            description,
            product.Reward is not ItemRewardDefinition,
            price,
            product.PremiumPrice,
            purchasedQuantity,
            remainingClaims);
    }

    private bool IsAvailable(RewardDefinition reward) =>
        reward is not SkillMaxLevelRewardDefinition fragment ||
        _session.RewardGrantService.GetRemainingSkillMaxLevelBonus(fragment.SkillKind, fragment.SkillId) > 0;

    private (string Picture, string Description) ResolvePresentation(
        RewardDefinition reward,
        ItemDefinition? item) =>
        reward switch
        {
            ItemRewardDefinition => (item!.Picture, item.Description),
            YuanbaoRewardDefinition yuanbao => (
                "物品.元宝",
                $"兑换 {yuanbao.Quantity} 枚跨存档、跨周目共享的元宝。"),
            SkillMaxLevelRewardDefinition fragment => (
                ResolveSkillIcon(fragment),
                $"立即永久提高【{ResolveSkillName(fragment)}】等级上限 {fragment.Quantity} 级。"),
            _ => throw new NotSupportedException($"Unsupported shop reward '{reward.GetType().Name}'."),
        };

    private string ResolveSkillName(SkillMaxLevelRewardDefinition fragment) =>
        fragment.SkillKind switch
        {
            SkillFragmentKind.External => _session.ContentRepository.GetExternalSkill(fragment.SkillId).Name,
            SkillFragmentKind.Internal => _session.ContentRepository.GetInternalSkill(fragment.SkillId).Name,
            _ => throw new ArgumentOutOfRangeException(nameof(fragment), fragment.SkillKind, null),
        };

    private string ResolveSkillIcon(SkillMaxLevelRewardDefinition fragment)
    {
        var icon = fragment.SkillKind switch
        {
            SkillFragmentKind.External => _session.ContentRepository.GetExternalSkill(fragment.SkillId).Icon,
            SkillFragmentKind.Internal => _session.ContentRepository.GetInternalSkill(fragment.SkillId).Icon,
            _ => throw new ArgumentOutOfRangeException(nameof(fragment), fragment.SkillKind, null),
        };
        return string.IsNullOrWhiteSpace(icon) ? "物品.剑谱" : icon;
    }

    private bool CanSpend(ShopCurrencyKind currencyKind, int amount) =>
        currencyKind switch
        {
            ShopCurrencyKind.Silver => State.Currency.CanSpendSilver(amount),
            ShopCurrencyKind.Gold => _session.ProfileService.CanSpendYuanbao(amount),
            _ => throw new ArgumentOutOfRangeException(nameof(currencyKind), currencyKind, null)
        };

    private void Spend(ShopCurrencyKind currencyKind, int amount)
    {
        switch (currencyKind)
        {
            case ShopCurrencyKind.Silver:
                State.Currency.SpendSilver(amount);
                return;
            case ShopCurrencyKind.Gold:
                _session.Profile.SpendYuanbao(amount);
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(currencyKind), currencyKind, null);
        }
    }

    private static string FormatTransactionMessage(string verb, string itemName, int quantity) =>
        quantity == 1
            ? $"{verb}【{itemName}】"
            : $"{verb}【{itemName}】 x{quantity}";

    public sealed class ShopVisit : IDisposable
    {
        private readonly ShopService _service;
        private readonly ShopState _stock;
        private readonly List<InventoryEntry> _buyback;

        internal ShopVisit(ShopService service, ShopDefinition shop, List<InventoryEntry> buyback)
        {
            _service = service;
            _stock = service.State.Shop;
            _buyback = buyback;
            Definition = shop;
        }

        public ShopDefinition Definition { get; }
        public bool IsOpen => ReferenceEquals(_service._activeBuyback, _buyback) && ReferenceEquals(_service.State.Shop, _stock);
        public IReadOnlyList<InventoryEntry> BuybackEntries => IsOpen ? _buyback.AsReadOnly() : [];

        public void Dispose()
        {
            _buyback.Clear();
            if (ReferenceEquals(_service._activeBuyback, _buyback)) _service._activeBuyback = null;
        }

        public ShopTransactionResult Buy(string productId, ShopCurrencyKind currency) =>
            IsOpen ? _service.Buy(Definition.Id, productId, currencyKind: currency) : Closed();

        public ShopTransactionResult Sell(InventoryEntry entry, int quantity = 1) =>
            IsOpen ? _service.SellCore(entry, quantity, Definition.EnableBuyback ? _buyback : null) : Closed();

        public ShopTransactionResult BuyBack(InventoryEntry entry, int quantity = 1)
        {
            ArgumentNullException.ThrowIfNull(entry);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
            if (!IsOpen) return Closed();
            var available = entry is StackInventoryEntry stack ? stack.Quantity : 1;
            if (!_buyback.Contains(entry) || quantity > available)
                return ShopTransactionResult.Failed("该物品已无法回购。");

            var state = _service.State;
            var price = (long)GetSellPrice(entry.Definition) * quantity;
            if (price > state.Currency.Silver) return ShopTransactionResult.Failed("银两不足。");

            if (entry is EquipmentInstanceInventoryEntry equipment)
            {
                state.Inventory.AddEquipmentInstance(equipment.Equipment);
            }
            else
            {
                if (!state.Inventory.CanAddItem(entry.Definition, quantity))
                    return ShopTransactionResult.Failed("物品数量超出背包上限。");
                state.Inventory.AddItem(entry.Definition, quantity);
            }
            if (available == quantity) _buyback.Remove(entry);
            else ((StackInventoryEntry)entry).RemoveQuantity(quantity);
            state.Currency.SpendSilver((int)price);
            _service._session.Events.Publish(new InventoryChangedEvent());
            _service._session.Events.Publish(new CurrencyChangedEvent());
            return ShopTransactionResult.Succeeded(FormatTransactionMessage("回购", entry.Definition.Name, quantity));
        }

        private static ShopTransactionResult Closed() => ShopTransactionResult.Failed("商店已关闭。");
    }
}

public enum ShopCurrencyKind
{
    Silver,
    Gold,
}

public sealed record ShopView(
    ShopDefinition Definition,
    IReadOnlyList<ShopProductView> Products);

public sealed record ShopProductView(
    string ProductId,
    ShopProductDefinition Definition,
    ItemDefinition? Item,
    string DisplayName,
    string Picture,
    string Description,
    bool IsSpecial,
    int? Price,
    int? PremiumPrice,
    int PurchasedQuantity,
    int? RemainingClaims)
{
    public ShopCurrencyKind DefaultCurrencyKind =>
        Price is not null ? ShopCurrencyKind.Silver : ShopCurrencyKind.Gold;

    public int? GetUnitPrice(ShopCurrencyKind currencyKind) =>
        currencyKind switch
        {
            ShopCurrencyKind.Silver => Price,
            ShopCurrencyKind.Gold => PremiumPrice,
            _ => throw new ArgumentOutOfRangeException(nameof(currencyKind), currencyKind, null)
        };
}

public sealed record ShopTransactionResult(
    bool Success,
    string Message)
{
    public static ShopTransactionResult Succeeded(string message) => new(true, message);

    public static ShopTransactionResult Failed(string message) => new(false, message);
}
