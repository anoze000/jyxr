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
        ShopCurrencyKind? currencyKind = null) =>
        BuyCore(shopId, productId, quantity, currencyKind, null);

    internal ShopTransactionResult ConfirmOffer(string shopId, string productId, StoryRequestTicket ticket) =>
        BuyCore(shopId, productId, 1, ShopCurrencyKind.Combined, ticket);

    private ShopTransactionResult BuyCore(string shopId, string productId, int quantity,
        ShopCurrencyKind? currencyKind, StoryRequestTicket? ticket)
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
            return ShopTransactionResult.Failed(_session.Display.Ui("shop.locked"));
        }
        if (!IsAvailable(productDefinition.Reward))
        {
            return ShopTransactionResult.Failed(_session.Display.Ui("shop.max_level", _session.RewardGrantService.GetDisplayName(productDefinition.Reward)));
        }

        var product = CreateProductView(shop.Id, productDefinition);
        if (productDefinition.PaymentKey is { } key)
        {
            if (ticket != _session.Execution.Pending ||
                ticket != null && (!_session.Execution.InExecution || ticket.Result != null))
                return ShopTransactionResult.Failed(_session.Display.Ui("shop.stale_request"));
            if (quantity != 1 || currencyKind is not (null or ShopCurrencyKind.Combined))
                return ShopTransactionResult.Failed(_session.Display.Ui("shop.combined_once"));
            if (product.RemainingClaims == 0 || _session.Profile.HasPayment(key))
                return ShopTransactionResult.Failed(_session.Display.Ui("shop.sold_out"));
            if (!_session.Payments.CanPay(key, product.PremiumPrice!.Value) ||
                !State.Currency.CanSpendSilver(product.Price!.Value))
                return ShopTransactionResult.Failed(_session.Display.Ui("shop.insufficient", product.CombinedPrice));
            if (product.PurchasedQuantity == int.MaxValue ||
                !State.Inventory.CanAddItem(product.Item!, productDefinition.Reward.Quantity))
                return ShopTransactionResult.Failed(_session.Display.Ui("shop.full_or_limit"));

            var state = State;
            var profile = _session.Profile;
            using (var scope = _session.Execution.InExecution ? null : _session.Execution.Begin("buy_offer"))
            {
                if (state != State || profile != _session.Profile || !IsUnlocked(productDefinition) ||
                    CreateProductView(shop.Id,productDefinition).RemainingClaims == 0 ||
                    !State.Currency.CanSpendSilver(product.Price.Value) ||
                    !_session.Payments.CanPay(key, product.PremiumPrice.Value) ||
                    !State.Inventory.CanAddItem(product.Item!,productDefinition.Reward.Quantity))
                    return ShopTransactionResult.Failed(_session.Display.Ui("shop.stale"));
                _session.Payments.Charge(key, product.PremiumPrice.Value);
                state.Currency.SpendSilver(product.Price.Value);
                state.Shop.AddPurchasedQuantity(shop.Id,productDefinition.Id,1);
                state.Inventory.AddItem(product.Item!,productDefinition.Reward.Quantity);
                scope?.Complete();
            }
            _session.Events.Publish(new InventoryChangedEvent());
            if (State == state) _session.Events.Publish(new CurrencyChangedEvent());
            if (State == state) _session.Events.Publish(new ProfileChangedEvent());
            return ShopTransactionResult.Succeeded(FormatTransactionMessage(_session.Display.Ui("shop.bought"), product.DisplayName, 1));
        }
        if (currencyKind == ShopCurrencyKind.Combined)
            return ShopTransactionResult.Failed(_session.Display.Ui("shop.cannot_combine"));
        var selectedCurrency = currencyKind ?? product.DefaultCurrencyKind;
        var unitPrice = product.GetUnitPrice(selectedCurrency);
        if (unitPrice is null)
        {
            throw new InvalidOperationException($"Shop product '{product.DisplayName}' cannot be bought with {selectedCurrency}.");
        }

        if (product.RemainingClaims is not null && quantity > product.RemainingClaims.Value)
        {
            return ShopTransactionResult.Failed(_session.Display.Ui("shop.item_limit", product.DisplayName));
        }

        var price = (long)unitPrice.Value * quantity;
        if (price > int.MaxValue || !CanSpend(selectedCurrency, (int)price))
        {
            return ShopTransactionResult.Failed(selectedCurrency == ShopCurrencyKind.Silver ? _session.Display.Ui("shop.no_silver") : _session.Display.Ui("shop.no_premium"));
        }

        // 在扣款前解析整单，并检查库存、跨档货币和限购记录能否同时容纳。
        if (quantity > int.MaxValue - product.PurchasedQuantity ||
            (long)productDefinition.Reward.Quantity * quantity > int.MaxValue)
        {
            return ShopTransactionResult.Failed(_session.Display.Ui("shop.purchase_limit"));
        }
        var reward = _session.RewardGrantService.Resolve(productDefinition.Reward, quantity);
        if (reward is StackItemRewardGrant stack && !State.Inventory.CanAddItem(stack.Item, stack.Quantity))
        {
            return ShopTransactionResult.Failed(_session.Display.Ui("bag.full"));
        }
        var yuanbaoCost = selectedCurrency == ShopCurrencyKind.Gold ? (int)price : 0;
        if (reward is YuanbaoRewardGrant yuanbao && yuanbao.Quantity > int.MaxValue - (_session.Profile.Yuanbao - yuanbaoCost))
        {
            return ShopTransactionResult.Failed(_session.Display.Ui("shop.premium_overflow"));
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

        return ShopTransactionResult.Succeeded(FormatTransactionMessage(_session.Display.Ui("shop.bought"), product.DisplayName, quantity));
    }

    public ShopTransactionResult Sell(InventoryEntry entry, int quantity = 1) => SellCore(entry, quantity, null);

    private ShopTransactionResult SellCore(InventoryEntry entry, int quantity, List<InventoryEntry>? buyback)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        if (!State.Inventory.ContainsEntry(entry))
        {
            return ShopTransactionResult.Failed(_session.Display.Ui("bag.gone"));
        }
        if (!CanSell(entry.Definition))
        {
            return ShopTransactionResult.Failed(_session.Display.Ui("shop.cannot_sell_item", _session.Display.Name(entry.Definition)));
        }

        var totalPrice = (long)GetSellPrice(entry.Definition) * quantity;
        if (totalPrice > int.MaxValue - State.Currency.Silver)
        {
            return ShopTransactionResult.Failed(_session.Display.Ui("shop.silver_overflow"));
        }

        switch (entry)
        {
            case StackInventoryEntry stack:
                if (quantity > stack.Quantity)
                {
                    return ShopTransactionResult.Failed(_session.Display.Ui("bag.insufficient", _session.Display.Name(entry.Definition)));
                }

                State.Inventory.RemoveItem(stack.Definition, quantity);
                buyback?.Add(new StackInventoryEntry(stack.EntryNumber, stack.Definition, quantity));
                break;

            case EquipmentInstanceInventoryEntry equipment:
                if (quantity != 1)
                {
                    return ShopTransactionResult.Failed(_session.Display.Ui("shop.single_gear"));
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
        return ShopTransactionResult.Succeeded(FormatTransactionMessage(_session.Display.Ui("shop.sold"), _session.Display.Name(entry.Definition), quantity));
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
        if (product.PaymentKey is { } key)
            remainingClaims = _session.Profile.HasPayment(key) || purchasedQuantity > 0 ? 0 : 1;
        if (product.Pool is { } pool)
        {
            var period = GetPeriodStartDay(product);
            long claimed = pool.Products.Sum(key => (long)State.Shop.GetPurchasedQuantity(key.ShopId, key.ProductId, period));
            remainingClaims = Math.Min(remainingClaims ?? int.MaxValue, (int)Math.Max(0, pool.Limit - claimed));
        }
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
            remainingClaims) { Display = _session.Display, Period = GetPeriodStartDay(product) };
    }

    private bool IsAvailable(RewardDefinition reward) =>
        reward is not SkillMaxLevelRewardDefinition fragment ||
        _session.RewardGrantService.GetRemainingSkillMaxLevelBonus(fragment.SkillKind, fragment.SkillId) > 0;

    private (string Picture, string Description) ResolvePresentation(
        RewardDefinition reward,
        ItemDefinition? item) =>
        reward switch
        {
            ItemRewardDefinition => (item!.Picture, _session.Display.Description(item)),
            YuanbaoRewardDefinition yuanbao => (
                "物品.元宝",
                _session.Display.Ui("shop.shared", yuanbao.Quantity)),
            SkillMaxLevelRewardDefinition fragment => (
                ResolveSkillIcon(fragment),
                _session.Display.Ui("shop.raise_limit", ResolveSkillName(fragment), fragment.Quantity)),
            _ => throw new NotSupportedException($"Unsupported shop reward '{reward.GetType().Name}'."),
        };

    private string ResolveSkillName(SkillMaxLevelRewardDefinition fragment) =>
        fragment.SkillKind switch
        {
            SkillFragmentKind.External => _session.Display.Name(_session.ContentRepository.GetExternalSkill(fragment.SkillId)),
            SkillFragmentKind.Internal => _session.Display.Name(_session.ContentRepository.GetInternalSkill(fragment.SkillId)),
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

        // The button only owns this one confirmation, never a reusable permission to trade.
        public bool IsCurrentOffer(ShopProductView shown)
        {
            if (!IsOpen) return false;
            var product = Definition.Products.FirstOrDefault(p => p.Id == shown.ProductId);
            if (product == null || !ReferenceEquals(product, shown.Definition) ||
                !_service.IsUnlocked(product) || !_service.IsAvailable(product.Reward)) return false;
            var current = _service.CreateProductView(Definition.Id, product);
            // The premium tab hides the silver alternative for a dual-price product.
            return shown.Period == current.Period && shown.PurchasedQuantity == current.PurchasedQuantity &&
                shown.RemainingClaims == current.RemainingClaims && shown.PremiumPrice == current.PremiumPrice &&
                (shown.Price == current.Price || shown.Price == null && product.PaymentKey == null && current.PremiumPrice != null);
        }

        public Func<ShopTransactionResult> QuoteProduct(ShopProductView shown) =>
            ConfirmOnce(() => IsCurrentOffer(shown), () => Buy(shown.ProductId, shown.DefaultCurrencyKind));

        public Func<ShopTransactionResult> QuoteEntry(InventoryEntry entry, bool repurchase)
        {
            long revision = entry.Revision;
            return ConfirmOnce(() => entry.Revision == revision && (repurchase
                ? _buyback.Any(item => ReferenceEquals(item, entry))
                : _service.State.Inventory.ContainsEntry(entry)),
                () => repurchase ? BuyBack(entry) : Sell(entry));
        }

        private Func<ShopTransactionResult> ConfirmOnce(Func<bool> current, Func<ShopTransactionResult> commit)
        {
            var profile = _service._session.Profile;
            var money = _service.State.Currency;
            long silver = money.Revision, gold = profile.YuanbaoRevision;
            bool spent = false;
            return () =>
            {
                if (spent) return ShopTransactionResult.Failed(_service._session.Display.Ui("shop.stale_request"));
                spent = true;
                if (!IsOpen) return Closed();
                if (profile != _service._session.Profile || money != _service.State.Currency ||
                    silver != money.Revision || gold != profile.YuanbaoRevision)
                    return ShopTransactionResult.Failed(_service._session.Display.Ui("shop.state_changed"));
                if (!current()) return ShopTransactionResult.Failed(_service._session.Display.Ui("shop.stale"));
                return commit();
            };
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
                return ShopTransactionResult.Failed(_service._session.Display.Ui("shop.no_buyback"));

            var state = _service.State;
            var price = (long)GetSellPrice(entry.Definition) * quantity;
            if (price > state.Currency.Silver) return ShopTransactionResult.Failed(_service._session.Display.Ui("shop.no_silver"));

            if (entry is EquipmentInstanceInventoryEntry equipment)
            {
                state.Inventory.AddEquipmentInstance(equipment.Equipment);
            }
            else
            {
                if (!state.Inventory.CanAddItem(entry.Definition, quantity))
                    return ShopTransactionResult.Failed(_service._session.Display.Ui("bag.full"));
                state.Inventory.AddItem(entry.Definition, quantity);
            }
            if (available == quantity) _buyback.Remove(entry);
            else ((StackInventoryEntry)entry).RemoveQuantity(quantity);
            state.Currency.SpendSilver((int)price);
            _service._session.Events.Publish(new InventoryChangedEvent());
            _service._session.Events.Publish(new CurrencyChangedEvent());
            return ShopTransactionResult.Succeeded(FormatTransactionMessage(_service._session.Display.Ui("shop.bought_back"), _service._session.Display.Name(entry.Definition), quantity));
        }

        private ShopTransactionResult Closed() => ShopTransactionResult.Failed(_service._session.Display.Ui("shop.closed"));
    }
}

public enum ShopCurrencyKind
{
    Silver,
    Gold,
    Combined,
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
    internal int? Period { get; init; }
    internal DataText Display { get; init; }
    public string CombinedPrice => Display.Ui("shop.combined_price", Price, PremiumPrice);
    public ShopCurrencyKind DefaultCurrencyKind =>
        Definition.PaymentKey != null ? ShopCurrencyKind.Combined :
        Price is not null ? ShopCurrencyKind.Silver : ShopCurrencyKind.Gold;

    public int? GetUnitPrice(ShopCurrencyKind currencyKind) =>
        currencyKind switch
        {
            ShopCurrencyKind.Combined => null,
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
