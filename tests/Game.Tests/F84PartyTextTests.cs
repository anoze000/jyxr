using Game.Application;
using Game.Application.Formatters;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    [Theory]
    [InlineData(null, "攻击力", "午时", "2天1个时辰")]
    [InlineData("zh-Hans", "攻击力", "午时", "2天1个时辰")]
    [InlineData("zh-Hant", "攻擊力", "午時", "2天1個時辰")]
    [InlineData("zh-Hant-TW", "攻擊力", "午時", "2天1個時辰")]
    [InlineData("zh-TW", "攻击力", "午时", "2天1个时辰")]
    public void F84_ClockAndUnitsAreReadOnly(string? language, string attack, string hour, string travel)
    {
        DataText display = language == null ? default : DataTextCatalog.Empty.For(language);
        var clock = new ClockState();
        clock.AdvanceTimeSlots(2);
        var before = clock.ToRecord();
        Assert.Equal(attack, display.Stat(StatType.Attack));
        Assert.Equal(hour == "午時" ? "一億零一萬" : "一亿零一万", ClockFormatter.FormatPositiveInteger(100_010_000, display));
        Assert.Equal("江湖一年一月一日 " + hour, ClockFormatter.FormatDateTime(clock, display));
        Assert.Equal("江湖一年一月一日，" + hour, ClockFormatter.FormatLogPrefix(clock, display));
        Assert.Equal(travel, InfoPanelFormatter.FormatTravel(25, display));
        Assert.Equal(before, clock.ToRecord());
        Assert.Equal("【甲{@1}】使用【乙{@0}】×1/2", display.Ui("bag.batch", "甲{@1}", "乙{@0}", 1, 2));
    }

    [Fact]
    public void F84_JournalUsesEntryClockAndKeepsRecordedWords()
    {
        var state = new GameState();
        const string line = "旧事：付银 2 两 {@1}";
        const string panel = """{"page":"journal","key":"history","list":"journal","text":"{entry}","detail":"{time}"}""";
        state.Clock.AdvanceTimeSlots(2);
        state.Journal.Append(state.Clock, line);
        state.Clock.AdvanceTimeSlots(25);
        var cn = Assert.Single(Reader(state, panel, "zh-Hans").Journal());
        var tw = Assert.Single(Reader(state, panel, "zh-Hant").Journal());
        Assert.Equal(cn.Identity, tw.Identity);
        Assert.Equal(line, cn.Text);
        Assert.Equal(line, tw.Text);
        Assert.Equal("江湖一年一月一日，午时", cn.Detail);
        Assert.Equal("江湖一年一月一日，午時", tw.Detail);
        Assert.Equal(line, Assert.Single(state.Journal.Entries).Text);
    }

    [Fact]
    public void F84_PartyAndStackRowsKeepSourceIdentityAcrossLanguages()
    {
        var state = new GameState();
        var actor = TestContentFactory.CreateCharacterInstance("a",
            TestContentFactory.CreateCharacterDefinition("templ", new Dictionary<StatType, int>
                { [StatType.Bili] = 60 }));
        var left = TestContentFactory.CreateEquipment("left") with { Name = "刀" };
        var right = TestContentFactory.CreateEquipment("right") with { Name = "刀" };
        var a = state.Inventory.AddItem(left, 2);
        var b = state.Inventory.AddItem(right, 2);
        var next = state.EquipmentInstanceFactory.NextNumber;
        const string body = """
            {"page":"character","key":"strength","text":"{base.Bili} → {stat.Bili}","detail":"{sources.Bili}"},
            {"page":"equipment","key":"piece","text":"{name} {source} {quantity} {instance}"}
            """;
        var cn = Reader(state, body, "zh-Hans");
        var tw = Reader(state, body, "zh-Hant-TW");
        var simple = Assert.Single(cn.Character(actor));
        var traditional = Assert.Single(tw.Character(actor));
        Assert.Equal("60 → 60", simple.Text);
        Assert.Equal(simple.Text, traditional.Text);
        Assert.Equal("基础值", simple.Detail);
        Assert.Equal("基礎值", traditional.Detail);
        var first = Assert.Single(cn.Stack(a));
        var second = Assert.Single(cn.Stack(b));
        Assert.Equal("刀 背包合栈 2 —", first.Text);
        Assert.Equal(first.Text, second.Text);
        Assert.NotEqual(first.Identity, second.Identity);
        var cursor = new InfoCursor();
        cursor.Replace([first, second]);
        Assert.True(cursor.Select(second.Identity));
        cursor.Replace([Assert.Single(tw.Stack(b)), Assert.Single(tw.Stack(a))]);
        Assert.Equal(second.Identity, cursor.Current!.Identity);
        Assert.Equal("刀 背包合棧 2 —", cursor.Current!.Text);
        Assert.Equal("right", cursor.Current!.Identity.Id);
        Assert.Equal(next, state.EquipmentInstanceFactory.NextNumber);
        Assert.Equal(2, state.Inventory.GetStack(left).Quantity);
        Assert.Equal(2, state.Inventory.GetStack(right).Quantity);
    }

    [Theory]
    [InlineData("zh-Hans", "买入", "银两不足。")]
    [InlineData("zh-Hant-TW", "買入", "銀兩不足。")]
    public void F84_ShopMessagesDoNotChangePaymentOrProductIdentity(string language, string verb, string denied)
    {
        var a = new NormalItemDefinition
        {
            Id = "a", Name = "茶{@0}", Type = ItemType.Consumable, ConsumeOnUse = true, Price = 3
        };
        var b = a with { Id = "b", Price = 4 };
        var shop = new ShopDefinition
        {
            Id = "tea", Name = "茶",
            Products = [
                new ShopProductDefinition { Id = "one", Reward = new ItemRewardDefinition { ItemId = a.Id } },
                new ShopProductDefinition { Id = "two", Reward = new ItemRewardDefinition { ItemId = b.Id } }
            ]
        };
        var session = new GameSession(new(), TestContentFactory.CreateRepository(items: [a, b], shops: [shop]));
        session.State.Currency.AddSilver(9);
        session.SetDisplayLanguage(language);
        var products = session.ShopService.Open(shop.Id).Products;
        Assert.Equal(products[0].DisplayName, products[1].DisplayName);
        var purchase = session.ShopService.Buy(shop.Id, "two", 2);
        Assert.True(purchase.Success);
        Assert.Equal(verb + "【茶{@0}】 x2", purchase.Message);
        Assert.Equal(1, session.State.Currency.Silver);
        var rejected = session.ShopService.Buy(shop.Id, "one");
        Assert.False(rejected.Success);
        Assert.Equal(denied, rejected.Message);
        session.SetDisplayLanguage(language == "zh-Hans" ? "zh-Hant" : "zh-Hans");
        Assert.Equal(2, session.ShopService.Open(shop.Id).Products.Single(p => p.ProductId == "two").PurchasedQuantity);
        Assert.Equal(0, session.State.Shop.GetPurchasedQuantity(shop.Id, "one"));
        Assert.Equal(1, session.State.Currency.Silver);
        Assert.False(session.State.Inventory.ContainsStack(a));
        Assert.Equal(2, session.State.Inventory.GetStack(b).Quantity);
    }
}
