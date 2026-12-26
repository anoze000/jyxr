using System.Text.Json;
using Game.Application;
using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Serialization;

namespace Game.Tests;

public sealed class ShopServiceTests
{
    [Fact]
    public void PriceConfirmation_RejectsChangedWalletEvenAfterRefundAndConsumesOnlyOnce()
    {
        var herb = CreateItem("herb", price: 30);
        var shop = CreateShop("market", new ShopProductDefinition
        {
            Id = "discount", Reward = new ItemRewardDefinition { ItemId = herb.Id }, Price = 8, MaxClaims = 1,
        });
        var session = CreateSession([herb], [shop], silver: 40);
        using var visit = session.ShopService.BeginVisit(shop.Id);
        var product = Assert.Single(session.ShopService.Open(shop.Id).Products);
        var stale = visit.QuoteProduct(product);
        session.State.Currency.SpendSilver(1);
        session.State.Currency.AddSilver(1);
        Assert.False(stale().Success);
        Assert.False(session.State.Inventory.ContainsStack(herb));
        var buy = visit.QuoteProduct(product);
        Assert.True(buy().Success);
        Assert.False(buy().Success);
        Assert.False(visit.QuoteProduct(product)().Success);
        Assert.Equal(32, session.State.Currency.Silver);
        Assert.Equal(0, Assert.Single(session.ShopService.Open(shop.Id).Products).RemainingClaims);
    }

    [Fact]
    public void PriceConfirmation_RejectsSameStockInNewPeriodAndSupportsPremiumView()
    {
        var herb = CreateItem("herb", price: 30);
        var shop = CreateShop("market", new ShopProductDefinition
        {
            Id = "offer", Reward = new ItemRewardDefinition { ItemId = herb.Id },
            Price = 10, PremiumPrice = 2, MaxClaims = 3, RefreshDays = 1,
        });
        var session = CreateSession([herb], [shop], silver: 20, yuanbao: 5);
        using var visit = session.ShopService.BeginVisit(shop.Id);
        ShopProductView Premium() => Assert.Single(session.ShopService.Open(shop.Id).Products) with { Price = null };
        var old = Premium();
        session.State.Clock.AdvanceDays(1);
        Assert.False(visit.QuoteProduct(old)().Success);
        Assert.True(visit.QuoteProduct(Premium())().Success);
        Assert.Equal(20, session.State.Currency.Silver);
        Assert.Equal(3, session.Profile.Yuanbao);
    }

    [Fact]
    public void TransferConfirmation_BindsToEntryRevisionAndVisit()
    {
        var herb = CreateItem("herb", price: 30);
        var shop = CreateShop("market") with { EnableBuyback = true };
        var session = CreateSession([herb], [shop], silver: 0);
        using var visit = session.ShopService.BeginVisit(shop.Id);
        var stack = session.State.Inventory.AddItem(herb, 2);
        var old = visit.QuoteEntry(stack, false);
        session.State.Inventory.AddItem(herb, 1);
        Assert.False(old().Success);
        var sell = visit.QuoteEntry(stack, false);
        Assert.True(sell().Success);
        Assert.False(sell().Success);
        var buyBack = visit.QuoteEntry(Assert.Single(visit.BuybackEntries), true);
        using var next = session.ShopService.BeginVisit(shop.Id);
        Assert.False(buyBack().Success);
        Assert.Equal(15, session.State.Currency.Silver);
        Assert.Equal(2, stack.Quantity);
    }

    [Fact]
    public void PeriodicStock_RefreshesOnCalendarBoundaryAndSurvivesReload()
    {
        var herb = CreateItem("herb", price: 5);
        var product = new ShopProductDefinition
        {
            Id = "herb", Reward = new ItemRewardDefinition { ItemId = herb.Id },
            MaxClaims = 2, RefreshDays = 3, RequiredStoryId = "intro",
        };
        var shop = CreateShop("village", product);
        var session = CreateSession([herb], [shop], silver: 20);
        var service = session.ShopService;
        int? Remaining() => Assert.Single(service.Open(shop.Id).Products).RemainingClaims;
        Assert.Empty(service.Open(shop.Id).Products);
        Assert.False(service.Buy(shop.Id, product.Id).Success);
        Assert.Equal(20, session.State.Currency.Silver);
        session.State.Story.MarkCompleted("intro");
        session.State.Clock.AdvanceDays(2);
        Assert.True(service.Buy(shop.Id, product.Id, 2).Success);
        Assert.Equal(0, Remaining());
        session.State.Clock.AdvanceTimeSlots(8); // Initial 辰 to 子 on the next day.
        Assert.Equal(2, Remaining());
        Assert.True(service.Buy(shop.Id, product.Id).Success);
        var json = JsonSerializer.Serialize(session.SaveGameService.CreateSave(), GameJson.Default);
        session.SaveGameService.LoadSave(JsonSerializer.Deserialize<SaveGame>(json, GameJson.Default)!);
        Assert.Equal(1, Remaining());
        Assert.False(service.Buy(shop.Id, product.Id, 2).Success);
        Assert.Equal(5, session.State.Currency.Silver);
        session.State.Clock.AdvanceDays(6);
        Assert.True(service.Buy(shop.Id, product.Id).Success);
        Assert.Equal(1, Remaining());
        Assert.Single(session.State.Shop.ToRecord().Purchases!);
    }

    [Fact]
    public void FragmentStock_LimitsWholeClaimsAgainstCurrentProfile()
    {
        var skill = TestContentFactory.CreateExternalSkill("dragon");
        var shop = CreateShop("master", new ShopProductDefinition
        {
            Id = "fragment", PremiumPrice = 1, MaxClaims = 9,
            Reward = new SkillMaxLevelRewardDefinition
            {
                SkillId = skill.Id, SkillKind = SkillFragmentKind.External, Quantity = 3,
            },
        });
        var session = CreateSession([], [shop], silver: 0, yuanbao: 10, externalSkills: [skill]);
        var service = session.ShopService;
        Assert.Equal(3, Assert.Single(service.Open(shop.Id).Products).RemainingClaims);
        Assert.True(service.Buy(shop.Id, "fragment", 3).Success);
        Assert.Equal(0, Assert.Single(service.Open(shop.Id).Products).RemainingClaims);
        Assert.False(service.Buy(shop.Id, "fragment").Success);
        Assert.Equal(7, session.Profile.Yuanbao);
    }

    [Fact]
    public void Buyback_PreservesEquipmentAndRejectsReplayedOrForeignSales()
    {
        var sword = TestContentFactory.CreateEquipment("sword") with { Price = 31 };
        var shop = CreateShop("village") with { EnableBuyback = true };
        var session = CreateSession([sword], [shop], silver: 0);
        var visit = session.ShopService.BeginVisit(shop.Id);
        var item = session.State.EquipmentInstanceFactory.Create(sword,
            [new StatModifierAffix(StatType.Bili, ModifierValue.Add(3))]);
        var entry = session.State.Inventory.AddEquipmentInstance(item);
        Assert.False(visit.BuyBack(entry).Success);
        Assert.True(visit.Sell(entry).Success);
        Assert.Equal(15, session.State.Currency.Silver);
        Assert.False(visit.BuyBack(entry, 2).Success);
        Assert.True(visit.BuyBack(Assert.Single(visit.BuybackEntries)).Success);
        Assert.Same(item, session.State.Inventory.GetEquipmentInstanceEntry(item.Id).Equipment);
        Assert.Empty(visit.BuybackEntries);
        Assert.False(visit.BuyBack(entry).Success);
        Assert.Equal(0, session.State.Currency.Silver);
    }

    [Fact]
    public void Buyback_OnlyWithinOneEnabledVisitAndOneState()
    {
        var herb = CreateItem("herb", price: 30);
        var plain = CreateShop("plain");
        var shop = CreateShop("market") with { EnableBuyback = true };
        var session = CreateSession([herb], [plain, shop], silver: 0);
        var stack = session.State.Inventory.AddItem(herb, 5);
        var first = session.ShopService.BeginVisit(plain.Id);
        Assert.True(first.Sell(stack).Success);
        Assert.Empty(first.BuybackEntries);
        var visit = session.ShopService.BeginVisit(shop.Id);
        Assert.False(first.Sell(stack).Success);
        Assert.True(visit.Sell(stack, 2).Success);
        first.Dispose();
        Assert.True(visit.IsOpen);
        var sale = Assert.Single(visit.BuybackEntries);
        Assert.False(visit.BuyBack(stack).Success);
        Assert.True(visit.BuyBack(sale).Success);
        Assert.Equal(1, Assert.IsType<StackInventoryEntry>(sale).Quantity);
        visit.Dispose();
        Assert.False(visit.BuyBack(sale).Success);
        var reopened = session.ShopService.BeginVisit(shop.Id);
        Assert.False(reopened.BuyBack(sale).Success);
        Assert.True(reopened.Sell(stack).Success);
        var pending = Assert.Single(reopened.BuybackEntries);
        session.SaveGameService.LoadSave(session.SaveGameService.CreateSave());
        Assert.Empty(reopened.BuybackEntries);
        Assert.False(reopened.BuyBack(pending).Success);
        Assert.False(reopened.Sell(session.State.Inventory.GetStack(herb)).Success);
        Assert.Equal(2, session.State.Inventory.GetStack(herb).Quantity);
        Assert.Equal(45, session.State.Currency.Silver);
    }

    [Fact]
    public void TradeAndStorageRejectForeignEntriesAndOverflowWithoutChangingBalances()
    {
        var herb = CreateItem("herb", price: 30);
        var shop = CreateShop("village", new ShopProductDefinition
        {
            Id = "herb", Reward = new ItemRewardDefinition { ItemId = herb.Id }, Price = 1,
        });
        var session = CreateSession([herb], [shop], silver: int.MaxValue);
        var stale = new Inventory().AddItem(herb);
        var stack = session.State.Inventory.AddItem(herb, int.MaxValue);
        var stored = session.State.Chest.Inventory.AddItem(herb);

        Assert.False(session.ShopService.Sell(stale).Success);
        Assert.False(session.ShopService.Sell(stack).Success);
        Assert.False(session.ShopService.Buy(shop.Id, herb.Id).Success);
        Assert.False(session.ChestService.Deposit(stale).Success);
        Assert.False(session.ChestService.Withdraw(stored).Success);
        Assert.Throws<OverflowException>(() => stack.AddQuantity(1));
        Assert.Equal(int.MaxValue, stack.Quantity);
        Assert.Equal(1, stored.Quantity);
        Assert.Equal(int.MaxValue, session.State.Currency.Silver);
        Assert.Empty(session.State.Shop.PurchasedQuantities);
    }

    [Fact]
    public void Buy_SpendsSilverAddsItemAndTracksMaxClaims()
    {
        var herb = CreateItem("herb", price: 30);
        var shop = CreateShop("village_shop", new ShopProductDefinition
        {
            Id = "herb",
            Reward = new ItemRewardDefinition { ItemId = herb.Id },
            MaxClaims = 2,
            Price = 40,
        });
        var session = CreateSession([herb], [shop], silver: 100);
        var publishedEvents = CollectPublishedEvents(session);

        var result = session.ShopService.Buy(shop.Id, "herb");

        Assert.True(result.Success);
        Assert.Equal("买入【herb】", result.Message);
        Assert.Equal(60, session.State.Currency.Silver);
        Assert.True(session.State.Inventory.ContainsStack(herb));
        Assert.Equal(1, session.State.Shop.PurchasedQuantities.Single().Value);
        Assert.Contains(publishedEvents, static sessionEvent => sessionEvent is CurrencyChangedEvent);
        Assert.Contains(publishedEvents, static sessionEvent => sessionEvent is InventoryChangedEvent);
        Assert.Contains(
            publishedEvents,
            static sessionEvent => sessionEvent is ItemAcquiredEvent { ItemId: "herb", Quantity: 1 });
    }

    [Fact]
    public void Buy_RejectsInsufficientCurrencyWithoutChangingState()
    {
        var herb = CreateItem("herb", price: 30);
        var shop = CreateShop("village_shop", new ShopProductDefinition
        {
            Id = "herb",
            Reward = new ItemRewardDefinition { ItemId = herb.Id },
            Price = 40,
        });
        var session = CreateSession([herb], [shop], silver: 20);

        var result = session.ShopService.Buy(shop.Id, "herb");

        Assert.False(result.Success);
        Assert.Equal("银两不足。", result.Message);
        Assert.Equal(20, session.State.Currency.Silver);
        Assert.Empty(session.State.Inventory.Entries);
        Assert.Empty(session.State.Shop.PurchasedQuantities);
    }

    [Fact]
    public void Buy_PremiumProductSpendsYuanbaoAndDoesNotPublishCurrencyChangedEvent()
    {
        var herb = CreateItem("herb", price: 30);
        var shop = CreateShop("premium_shop", new ShopProductDefinition
        {
            Id = "herb",
            Reward = new ItemRewardDefinition { ItemId = herb.Id },
            PremiumPrice = 2,
        });
        var session = CreateSession([herb], [shop], silver: 100, yuanbao: 5);
        var publishedEvents = CollectPublishedEvents(session);

        var result = session.ShopService.Buy(shop.Id, "herb");

        Assert.True(result.Success);
        Assert.Equal(3, session.Profile.Yuanbao);
        Assert.Equal(100, session.State.Currency.Silver);
        Assert.True(session.State.Inventory.ContainsStack(herb));
        Assert.Contains(publishedEvents, static sessionEvent => sessionEvent is ProfileChangedEvent);
        Assert.DoesNotContain(publishedEvents, static sessionEvent => sessionEvent is CurrencyChangedEvent);
    }

    [Fact]
    public void Buy_RejectsSoldOutLimitedProduct()
    {
        var herb = CreateItem("herb", price: 30);
        var shop = CreateShop("village_shop", new ShopProductDefinition
        {
            Id = "herb",
            Reward = new ItemRewardDefinition { ItemId = herb.Id },
            MaxClaims = 1,
            Price = 40,
        });
        var session = CreateSession([herb], [shop], silver: 100);

        Assert.True(session.ShopService.Buy(shop.Id, "herb").Success);
        var result = session.ShopService.Buy(shop.Id, "herb");

        Assert.False(result.Success);
        Assert.Equal(60, session.State.Currency.Silver);
        Assert.Equal(1, session.State.Inventory.GetStack(herb).Quantity);
    }

    [Fact]
    public void Buy_MultipliesRewardQuantityByClaimCount()
    {
        var herb = CreateItem("herb", price: 30);
        var shop = CreateShop("village_shop", new ShopProductDefinition
        {
            Id = "herb",
            Reward = new ItemRewardDefinition { ItemId = herb.Id, Quantity = 3 },
            MaxClaims = 2,
            Price = 10,
        });
        var session = CreateSession([herb], [shop], silver: 100);

        var result = session.ShopService.Buy(shop.Id, "herb", quantity: 2);
        var rejected = session.ShopService.Buy(shop.Id, "herb");

        Assert.True(result.Success);
        Assert.Equal(6, session.State.Inventory.GetStack(herb).Quantity);
        Assert.Equal(2, session.State.Shop.PurchasedQuantities.Single().Value);
        Assert.Equal(80, session.State.Currency.Silver);
        Assert.False(rejected.Success);
    }

    [Fact]
    public void Buy_TracksProductsWithTheSameRewardIndependentlyById()
    {
        var herb = CreateItem("herb", price: 30);
        var shop = CreateShop(
            "village_shop",
            new ShopProductDefinition
            {
                Id = "daily_herb",
                Reward = new ItemRewardDefinition { ItemId = herb.Id },
                MaxClaims = 1,
                Price = 10,
            },
            new ShopProductDefinition
            {
                Id = "special_herb",
                Reward = new ItemRewardDefinition { ItemId = herb.Id },
                MaxClaims = 1,
                Price = 20,
            });
        var session = CreateSession([herb], [shop], silver: 100);

        Assert.True(session.ShopService.Buy(shop.Id, "daily_herb").Success);
        Assert.True(session.ShopService.Buy(shop.Id, "special_herb").Success);

        Assert.Equal(1, session.State.Shop.GetPurchasedQuantity(shop.Id, "daily_herb"));
        Assert.Equal(1, session.State.Shop.GetPurchasedQuantity(shop.Id, "special_herb"));
        Assert.Equal(2, session.State.Inventory.GetStack(herb).Quantity);
    }

    [Fact]
    public void Open_PresentsItemAndSpecialRewardProducts()
    {
        var herb = CreateItem("herb", price: 30);
        var externalSkill = TestContentFactory.CreateExternalSkill("dragon_palm");
        var shop = CreateShop(
            "village_shop",
            new ShopProductDefinition
            {
                Id = "yuanbao",
                Reward = new YuanbaoRewardDefinition(),
                Price = 1000,
            },
            new ShopProductDefinition
            {
                Id = "dragon_palm_fragment",
                Reward = new SkillMaxLevelRewardDefinition
                {
                    SkillKind = SkillFragmentKind.External,
                    SkillId = externalSkill.Id,
                },
                PremiumPrice = 4,
            },
            new ShopProductDefinition
            {
                Id = "herb",
                Reward = new ItemRewardDefinition { ItemId = herb.Id },
                Price = 40,
            });
        var session = CreateSession([herb], [shop], silver: 100, externalSkills: [externalSkill]);

        var view = session.ShopService.Open(shop.Id);

        Assert.Collection(
            view.Products,
            product =>
            {
                Assert.Equal("yuanbao", product.ProductId);
                Assert.Equal("元宝", product.DisplayName);
                Assert.True(product.IsSpecial);
            },
            product =>
            {
                Assert.Equal("dragon_palm_fragment", product.ProductId);
                Assert.Equal("dragon_palm残章", product.DisplayName);
                Assert.True(product.IsSpecial);
            },
            product =>
            {
                Assert.Equal("herb", product.ProductId);
                Assert.Equal("herb", product.Item!.Id);
                Assert.False(product.IsSpecial);
            });
    }

    [Fact]
    public void Sell_RemovesInventoryEntryAndAddsSilver()
    {
        var herb = CreateItem("herb", price: 30);
        var shop = CreateShop("village_shop", new ShopProductDefinition
        {
            Id = "herb",
            Reward = new ItemRewardDefinition { ItemId = herb.Id },
            Price = 40,
        });
        var session = CreateSession([herb], [shop], silver: 0);
        var entry = session.State.Inventory.AddItem(herb, 2);
        var publishedEvents = CollectPublishedEvents(session);

        var result = session.ShopService.Sell(entry);

        Assert.True(result.Success);
        Assert.Equal("卖出【herb】", result.Message);
        Assert.Equal(15, session.State.Currency.Silver);
        Assert.Equal(1, session.State.Inventory.GetStack(herb).Quantity);
        Assert.Contains(publishedEvents, static sessionEvent => sessionEvent is CurrencyChangedEvent);
        Assert.Contains(publishedEvents, static sessionEvent => sessionEvent is InventoryChangedEvent);
    }

    [Fact]
    public void TransactionMessages_IncludeQuantityOnlyWhenGreaterThanOne()
    {
        var herb = CreateItem("herb", price: 30);
        var shop = CreateShop("village_shop", new ShopProductDefinition
        {
            Id = "herb",
            Reward = new ItemRewardDefinition { ItemId = herb.Id },
            Price = 40,
        });
        var session = CreateSession([herb], [shop], silver: 100);

        var buyResult = session.ShopService.Buy(shop.Id, "herb", quantity: 2);
        var entry = session.State.Inventory.GetStack(herb);
        var sellResult = session.ShopService.Sell(entry, quantity: 2);

        Assert.Equal("买入【herb】 x2", buyResult.Message);
        Assert.Equal("卖出【herb】 x2", sellResult.Message);
    }

    [Fact]
    public void SaveGame_RoundTripsShopPurchaseState()
    {
        var herb = CreateItem("herb", price: 30);
        var shop = CreateShop("village_shop", new ShopProductDefinition
        {
            Id = "herb",
            Reward = new ItemRewardDefinition { ItemId = herb.Id },
            MaxClaims = 2,
            Price = 40,
        });
        var session = CreateSession([herb], [shop], silver: 100);
        session.ShopService.Buy(shop.Id, "herb");

        var saveGame = session.SaveGameService.CreateSave();
        var json = JsonSerializer.Serialize(saveGame, GameJson.Default);
        Assert.DoesNotContain("PeriodStartDay", json);
        var roundTripped = JsonSerializer.Deserialize<SaveGame>(json, GameJson.Default);

        Assert.NotNull(roundTripped);
        var restoredShop = roundTripped!.RestoreShopState();
        Assert.Equal(1, restoredShop.GetPurchasedQuantity("village_shop", "herb"));
        var purchase = Assert.Single(roundTripped.ShopState!.Purchases!);
        Assert.Equal(new ShopPurchaseRecord("village_shop", "herb", 1), purchase);
    }

    private static GameSession CreateSession(
        IReadOnlyList<ItemDefinition> items,
        IReadOnlyList<ShopDefinition> shops,
        int silver,
        int yuanbao = 0,
        IReadOnlyList<ExternalSkillDefinition>? externalSkills = null)
    {
        var repository = TestContentFactory.CreateRepository(
            items: items,
            externalSkills: externalSkills,
            shops: shops);
        var state = new GameState();
        state.Currency.AddSilver(silver);
        var profile = new GameProfile();
        profile.SetYuanbao(yuanbao);
        return new GameSession(state, repository, initialProfile: profile);
    }

    private static NormalItemDefinition CreateItem(string id, int price) =>
        new()
        {
            Id = id,
            Name = id,
            Type = ItemType.Consumable,
            ConsumeOnUse = true,
            Price = price,
            CanDrop = true,
        };

    private static ShopDefinition CreateShop(string id, params ShopProductDefinition[] products) =>
        new()
        {
            Id = id,
            Name = id,
            Products = products,
        };

    private static List<object> CollectPublishedEvents(GameSession session)
    {
        var publishedEvents = new List<object>();
        session.Events.SubscribeAll(publishedEvents.Add);
        return publishedEvents;
    }
}
