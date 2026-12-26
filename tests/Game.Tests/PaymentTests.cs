using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Serialization;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static ModContentInput MarketInput(bool joint = true)
    {
        var input = TableInput("[]") with { EnablePayments = joint };
        File.WriteAllText(Path.Combine(input.DataDirectoryPath, "shops.json"), """
            [{"id":"market","name":"集市","products":[{"id":"once","price":25000,"premiumPrice":20,
            "reward":{"kind":"item","itemId":"healing_potion","quantity":1}}]}]
            """);
        if (!joint) return input;
        File.WriteAllText(Path.Combine(input.DataDirectoryPath, "payment-offers.json"), """
            [{"id":"pass","shop":"market","product":"once"}]
            """);
        WriteStory(input.ModDirectoryPath, "payment.story", """
            # order
            buy_offer('market','once','work')
            if offer_paid('market','once')
              received = 1
            # abort_order
            buy_offer('market','once','work')
            change_silver(-1)
            """);
        return input;
    }

    private static GameSession Market(ModGameplayTests.Host host, int silver = 25000, int gold = 20, bool joint = true)
    {
        var data = new JsonContentLoader().LoadFromMods([TableBase, MarketInput(joint)]);
        var s = new GameSession(new GameState(), data, host,
            capabilities: joint ? ConfigCapabilities("economy.payments") : null);
        s.State.Currency.AddSilver(silver);
        s.Profile.AddYuanbao(gold);
        return s;
    }

    [Fact]
    public async Task JointPriceCannotBeSplitAndOldSlotCannotClaimAgain()
    {
        var s = Market(new(0));
        var old = RoundTripTask(s);
        foreach (var kind in new[] { ShopCurrencyKind.Silver, ShopCurrencyKind.Gold })
            Assert.False(s.ShopService.Buy("market","once", currencyKind:kind).Success);
        Assert.False(s.ShopService.Buy("market","once",2).Success);
        int commits = 0;
        s.Payments.BindPersistence((save, profile) =>
        {
            Assert.Equal(Assert.Single(save.Payments!), Assert.Single(profile.Payments!));
            commits++;
        });
        await s.StoryService.ExecuteAsync("order");
        Assert.Equal(("applied",0,0,1), (StatusOf(s),s.State.Currency.Silver,s.Profile.Yuanbao,commits));
        Assert.True(s.State.Story.TryGetVariable("received",out _));
        var paid = RoundTripTask(s);
        Assert.True(s.ShopService.Sell(Assert.Single(s.State.Inventory.Entries)).Success);
        Assert.Equal(0,Assert.Single(s.ShopService.Open("market").Products).RemainingClaims);
        var other = Market(new());
        Assert.Throws<InvalidDataException>(() => other.SaveGameService.LoadSave(paid));
        other.ReplaceProfile(GameProfileRecord.Create(s.Profile).Restore());
        other.SaveGameService.LoadSave(paid);
        Assert.Single(other.State.Inventory.Entries);
        other.SaveGameService.LoadSave(old);
        other.Profile.AddYuanbao(20);
        await other.StoryService.ExecuteAsync("order");
        Assert.Equal(("replayed",25000,20), (StatusOf(other),other.State.Currency.Silver,other.Profile.Yuanbao));
        Assert.Empty(other.State.Inventory.Entries);
    }

    [Theory]
    [InlineData(24999,20,"insufficient")]
    [InlineData(25000,19,"insufficient")]
    [InlineData(25000,20,"cancelled")]
    public async Task RejectedPaymentDoesNotReserveStock(int silver,int gold,string status)
    {
        var s = Market(new(1),silver,gold);
        await s.StoryService.ExecuteAsync("order");
        Assert.Equal((status,silver,gold),(StatusOf(s),s.State.Currency.Silver,s.Profile.Yuanbao));
        Assert.Null(s.Profile.PaymentSnapshot());
        Assert.Empty(s.State.Inventory.Entries);
        Assert.Equal(1,Assert.Single(s.ShopService.Open("market").Products).RemainingClaims);
    }

    [Theory]
    [InlineData("silver")]
    [InlineData("yuanbao")]
    [InlineData("profile")]
    [InlineData("slot")]
    public async Task ConfirmationCannotMoveToDifferentPaymentContext(string change)
    {
        var reply = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var s = Market(new() {Pending = reply.Task});
        var save = RoundTripTask(s);
        var pending = s.StoryService.ExecuteAsync("order");
        Assert.False(s.ShopService.Buy("market","once").Success);
        switch (change)
        {
            case "silver": s.State.Currency.AddSilver(1); s.State.Currency.SpendSilver(1); break;
            case "yuanbao": s.Profile.AddYuanbao(1); s.Profile.SpendYuanbao(1); break;
            case "profile": s.ReplaceProfile(GameProfileRecord.Create(s.Profile).Restore()); break;
            case "slot": s.SaveGameService.LoadSave(save); break;
        }
        reply.SetResult(0);
        try { await pending; } catch (OperationCanceledException) when (change == "slot") { }
        if (change != "slot") Assert.Equal("stale",StatusOf(s));
        Assert.Equal((25000,20),(s.State.Currency.Silver,s.Profile.Yuanbao));
        Assert.Empty(s.State.Inventory.Entries);
        Assert.Null(s.Profile.PaymentSnapshot());
    }

    [Fact]
    public async Task StoryFailureAndWriteFailureBothUndoJointPurchase()
    {
        var s = Market(new(0,0));
        await Assert.ThrowsAnyAsync<Exception>(() => s.StoryService.ExecuteAsync("abort_order"));
        Assert.Equal((25000,20),(s.State.Currency.Silver,s.Profile.Yuanbao));
        Assert.Empty(s.State.Inventory.Entries);
        Assert.Null(s.Profile.PaymentSnapshot());
        s.Payments.BindPersistence((_,_) => throw new IOException("disk"));
        await Assert.ThrowsAsync<IOException>(() => s.StoryService.ExecuteAsync("order"));
        Assert.Equal((25000,20),(s.State.Currency.Silver,s.Profile.Yuanbao));
        Assert.False(s.Payments.Pending);
        Assert.Empty(s.State.Inventory.Entries);
        Assert.Null(s.Profile.PaymentSnapshot());
        Assert.Null(s.State.PaymentSnapshot());
    }

    [Fact]
    public void RecoverCommittedOrderBetweenReplacementsTwiceWithoutRecharging()
    {
        var paths = new ModStoragePaths(CreateTempProjectDataRoot().Path, "market");
        var s = Market(new());
        Directory.CreateDirectory(paths.ProfilePath);
        s.Payments.BindPersistence((save,profile) => PaymentJournal.Write(paths,
            JsonSerializer.Serialize(new { SaveGame = save }, GameJson.Default), profile));
        Assert.True(s.ShopService.Buy("market","once").Success);
        Assert.True(File.Exists(paths.AutoSavePath));
        Assert.True(File.Exists(paths.ProfilePath + ".payment"));
        Directory.Delete(paths.ProfilePath);
        PaymentJournal.Recover(paths);
        PaymentJournal.Recover(paths);
        Assert.False(File.Exists(paths.ProfilePath + ".payment"));
        var p = JsonSerializer.Deserialize<GameProfileRecord>(File.ReadAllText(paths.ProfilePath),GameJson.Default)!;
        var loaded = Market(new());
        loaded.ReplaceProfile(p.Restore());
        using var doc = JsonDocument.Parse(File.ReadAllText(paths.AutoSavePath));
        loaded.SaveGameService.LoadSave(doc.RootElement.GetProperty("SaveGame").Deserialize<SaveGame>(GameJson.Default)!);
        Assert.Equal((0,0),(loaded.State.Currency.Silver,loaded.Profile.Yuanbao));
        Assert.Single(loaded.State.Inventory.Entries);
        Assert.Single(p.Payments!);
        Assert.False(loaded.ShopService.Buy("market","once").Success);
        Assert.Throws<InvalidDataException>(() => PaymentJournal.Write(paths,File.ReadAllText(paths.AutoSavePath),
            p with { Payments = null }));
    }

    [Fact]
    public void PreviousAutoCheckpointAndStaleProfileCannotOverwritePaidResult()
    {
        var s = Market(new());
        var profileBefore = GameProfileRecord.Create(s.Profile);
        AutoSaveRequestedEvent? checkpoint = null;
        using var sub = s.Events.Subscribe<AutoSaveRequestedEvent>(e => checkpoint = e);
        s.Execution.RequestAutoSave("before");
        Assert.True(s.Execution.IsCurrentCheckpoint(checkpoint!));
        var storage = new ModStoragePaths(CreateTempProjectDataRoot().Path, "market");
        s.Payments.BindPersistence((save, profile) => PaymentJournal.Write(storage,
            JsonSerializer.Serialize(new { SaveGame = save }, GameJson.Default), profile));
        Assert.True(s.ShopService.Buy("market","once").Success);
        Assert.False(s.Execution.IsCurrentCheckpoint(checkpoint!));
        Assert.Throws<InvalidDataException>(() => PaymentJournal.CheckPriorReceipts(storage.ProfilePath, profileBefore));
        PaymentJournal.CheckPriorReceipts(storage.ProfilePath, GameProfileRecord.Create(s.Profile));
    }

    [Fact]
    public void LegacyDualPriceStillAllowsAlternativesAndPaymentPermissionCannotBeBorrowed()
    {
        var s = Market(new(), joint:false);
        Assert.True(s.ShopService.Buy("market","once",currencyKind:ShopCurrencyKind.Gold).Success);
        Assert.Equal((25000,0),(s.State.Currency.Silver,s.Profile.Yuanbao));
        Assert.True(s.ShopService.Buy("market","once",currencyKind:ShopCurrencyKind.Silver).Success);
        Assert.Null(RoundTripTask(s).Payments);
        Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods(
            [TableBase with { EnablePayments = true }, MarketInput() with { EnablePayments = false }]));
        var bad = MarketInput();
        var path = Path.Combine(bad.DataDirectoryPath,"shops.json");
        File.WriteAllText(path,File.ReadAllText(path).Replace("25000","0"));
        Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods([TableBase,bad]));
    }
}
