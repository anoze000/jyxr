using Game.Application;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string RefiningRules = """
        [{"id":"pay","item":"iron_blade","mode":"append","maxGroups":16,"table":"blue",
          "material":"healing_potion","offers":[
           {"label":"普通","success":{"quantity":1,"yuanbao":1},"chance":0.9,"failure":{"quantity":1,"yuanbao":1}},
           {"label":"七星","minGroups":7,"maxGroups":7,"success":{"yuanbao":17,"quantity":4}},
           {"label":"九星","minGroups":9,"maxGroups":9,"success":{"yuanbao":100,"quantity":20}}]},
         {"id":"pick","item":"iron_blade","mode":"replace","table":"blue","maxGroups":10,"locked":[3],
          "offers":[{"label":"重抽","maxDraws":2,"success":{"yuanbao":5}}]},
         {"id":"carve","item":"iron_blade","mode":"replace","material":"healing_potion",
          "targets":{"max_mp":3,"max_hp":5},"offers":[
           {"label":"定向","minRound":6,"maxDraws":1,"success":{"quantity":2},"keep":{"quantity":1}}]},
         {"id":"rank","item":"iron_blade","mode":"upgrade","stats":{"max_hp":7},
          "offers":[{"label":"进阶","wearerLevel":1,"minRank":0,"maxRank":0,"success":{"silver":2,"yuanbao":2}}]},
         {"id":"next","item":"iron_blade","mode":"upgrade","fromRank":1,"stats":{"max_hp":9},"silver":1}]
        """;

    private sealed class RefineRandom(bool firstSuccess = false) : IRandomService
    {
        public int Samples { get; private set; }
        public int Integers { get; private set; }
        public double NextDouble() { Samples++; return firstSuccess && Samples == 1 ? 0.1 : 0.95; }
        public int NextInt(int minInclusive,int maxExclusive)
        {
            if (maxExclusive - minInclusive == 2) return minInclusive + Integers++ % 2;
            return minInclusive;
        }
    }

    private static ModContentInput RefiningInput(string rules = RefiningRules) =>
        ForgeInput(rules) with { EnableRefining = true, EnablePayments = true };

    private static GameSession Workshop(ModGameplayTests.Host host, int gold, int count = 0, int supplies = 0,
        RefineRandom? random = null, string rules = RefiningRules)
    {
        var content = new JsonContentLoader().LoadFromMods([TableBase, RefiningInput(rules)]);
        var s = new GameSession(new GameState(),content,host,randomService:random ?? new RefineRandom(),
            capabilities:ConfigCapabilities("equipment.crafting","equipment.refining","economy.payments"));
        s.Profile.SetYuanbao(gold);
        s.State.Currency.AddSilver(10);
        if (count > 0)
            s.State.Inventory.AddEquipmentInstance(s.State.EquipmentInstanceFactory.Create(
                content.GetEquipment("iron_blade"),Enumerable.Range(1,count).Select(i => Bonus(StatType.MaxHp,i)).ToArray()));
        if (supplies > 0) s.State.Inventory.AddItem(content.GetItem("healing_potion"),supplies);
        return s;
    }

    private static EquipmentInstance Refined(GameSession s) =>
        Assert.Single(s.State.Inventory.Entries.OfType<EquipmentInstanceInventoryEntry>()).Equipment;

    [Theory]
    [InlineData(6,1,1,0,"failed_paid",0,0,6)]
    [InlineData(7,17,4,1,"changed",0,0,8)]
    [InlineData(9,99,20,1,"insufficient",99,20,9)]
    [InlineData(9,100,19,1,"insufficient",100,19,9)]
    [InlineData(16,1,1,0,"ineligible",1,1,16)]
    [InlineData(6,1,1,1,"cancelled",1,1,6)]
    public async Task WholePriceDependsOnGroupsNoFallbackOrDoubleFee(int count,int gold,int supply,int choice,
        string expected,int remaining,int left,int groups)
    {
        var rng = new RefineRandom();
        var host = new ModGameplayTests.Host(choice);
        var s = Workshop(host,gold,count,supply,rng);
        var id = Refined(s).Id;
        await s.StoryService.ExecuteAsync("pay");
        Assert.Equal((expected,remaining,groups,id),
            (StatusOf(s),s.Profile.Yuanbao,EquipmentAffixGroups.Count(Refined(s).ExtraAffixes),Refined(s).Id));
        Assert.Equal(left,s.State.Inventory.Entries.OfType<StackInventoryEntry>().Sum(e => e.Quantity));
        if (expected == "failed_paid") Assert.Equal((1,0),(rng.Samples,rng.Integers));
        if (expected != "changed") Assert.Equal(0,rng.Integers);
        if (count == 9)
        {
            var label = Assert.Single(host.Choices).Options[1].Text;
            Assert.Contains("100 元宝",label);
            Assert.Contains("×20",label);
            Assert.DoesNotContain("0 两",label);
        }
        if (count == 16) Assert.Empty(host.Choices);
        Assert.Equal(remaining < gold, s.Profile.PaymentSnapshot() != null);
    }

    [Theory]
    [InlineData(0,3)]
    [InlineData(1,5)]
    [InlineData(2,2)]
    public async Task SelectEitherDrawOrKeepOldOnlyChangesSecondGroupOnce(int option,int value)
    {
        var host = new ModGameplayTests.Host(1,0,1,option);
        var s = Workshop(host,10,3);
        var id = Refined(s).Id;
        int planned = 0;
        s.Payments.BindPersistence((_,_) => planned++);
        await s.StoryService.ExecuteAsync("pick");
        Assert.Equal((option == 2 ? "kept_paid" : "changed",0,1),(StatusOf(s),s.Profile.Yuanbao,planned));
        Assert.Equal(4,host.Choices.Count);
        Assert.Equal(3,host.Choices[3].Options.Count);
        var save = RoundTripTask(s);
        s.SaveGameService.LoadSave(save);
        Assert.Equal(id,Refined(s).Id);
        Assert.Equal(new AffixDefinition[]{Bonus(StatType.MaxHp,1),Bonus(option == 2 ? StatType.MaxHp : StatType.Speed,value),
            Bonus(StatType.MaxHp,3)},Refined(s).ExtraAffixes);
        Assert.Single(s.Profile.PaymentSnapshot()!);
        Assert.Equal(1,planned);
    }

    [Fact]
    public async Task SpecialTargetExcludesOtherGroupsAndUsesOnlyChosenKeepPrice()
    {
        var host = new ModGameplayTests.Host(0,0,0,1);
        var s = Workshop(host,0,2,2);
        await s.StoryService.ExecuteAsync("carve");
        Assert.Equal("ineligible", StatusOf(s));
        s.State.Adventure.SetRound(6);
        var old = Refined(s).ExtraAffixes.ToArray();
        await s.StoryService.ExecuteAsync("carve");
        Assert.Equal("kept_paid",StatusOf(s));
        Assert.Equal(2,host.Choices[1].Options.Count);
        Assert.Equal(old,Refined(s).ExtraAffixes);
        Assert.Equal(1,Assert.Single(s.State.Inventory.Entries.OfType<StackInventoryEntry>()).Quantity);
        Assert.Null(s.Profile.PaymentSnapshot());
    }

    [Fact]
    public async Task CancellingBeforeQuoteAndInvalidatingAfterDrawCannotSplitOrPay()
    {
        var reply = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new ModGameplayTests.Host(1,0) { Pending = reply.Task, DelayUntil = 3 };
        var rng = new RefineRandom();
        var s = Workshop(host,10,random:rng);
        var stack = s.State.Inventory.AddItem(s.ContentRepository.GetEquipment("iron_blade"),2);
        await s.StoryService.ExecuteAsync("pick");
        Assert.Equal(("cancelled",0,10),(StatusOf(s),rng.Integers,s.Profile.Yuanbao));
        var pending = s.StoryService.ExecuteAsync("pick");
        Assert.Equal(3,host.Choices.Count);
        Assert.Equal(1,rng.Integers);
        stack.AddQuantity(1);
        stack.RemoveQuantity(1);
        reply.SetResult(0);
        await pending;
        Assert.False(reply.TrySetResult(0));
        Assert.Equal(("stale",10,2),(StatusOf(s),s.Profile.Yuanbao,stack.Quantity));
        Assert.Single(s.State.Inventory.Entries);
    }

    [Fact]
    public async Task FailedPaidUpgradeCommitRestoresWornItemAndBothBalances()
    {
        var s = Workshop(new(0,0),2);
        s.PartyService.Join("a","ally_warrior");
        EquipmentInstance Armor() => Assert.Single(s.State.Party.GetMember("a").EquippedItems.Values);
        var id = Armor().Id;
        s.Payments.BindPersistence((_,_) => throw new IOException("write"));
        await Assert.ThrowsAsync<IOException>(() => s.StoryService.ExecuteAsync("rank"));
        Assert.Equal((id,0,10,2),(Armor().Id,Armor().Rank,s.State.Currency.Silver,s.Profile.Yuanbao));
        Assert.Null(s.Profile.PaymentSnapshot());
        s.Payments.BindPersistence((_,_) => { });
        await s.StoryService.ExecuteAsync("rank");
        Assert.Equal((id,1,8,0),(Armor().Id,Armor().Rank,s.State.Currency.Silver,s.Profile.Yuanbao));
    }

    [Fact]
    public async Task FailedSecondDrawStillOffersFirstCandidateAndChargesOneFailure()
    {
        var rules = RefiningRules.Replace("\"maxDraws\":2",
            "\"maxDraws\":2,\"chance\":0.5,\"failure\":{\"yuanbao\":2},\"keep\":{\"yuanbao\":1}");
        var rng = new RefineRandom(true);
        var s = Workshop(new(0,0,1,0),7,1,random:rng,rules:rules);
        await s.StoryService.ExecuteAsync("pick");
        Assert.Equal(("changed",0,2,1),(StatusOf(s),s.Profile.Yuanbao,rng.Samples,rng.Integers));
        Assert.Equal(Bonus(StatType.Speed,3),Assert.Single(Refined(s).ExtraAffixes));
        Assert.Single(s.Profile.PaymentSnapshot()!);
    }

    [Theory]
    [InlineData("stock")]
    [InlineData("gold")]
    [InlineData("slot")]
    public async Task ChangedResourcesWhileReviewingCandidatesDoNotCommit(string what)
    {
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new ModGameplayTests.Host(0,0,0) {Pending=pending.Task,DelayUntil=4};
        var s = Workshop(host,1,2,2);
        s.State.Adventure.SetRound(6);
        var save = RoundTripTask(s);
        var op = s.StoryService.ExecuteAsync("carve");
        Assert.Equal(4,host.Choices.Count);
        var bag = s.State.Inventory;
        var supply = s.ContentRepository.GetItem("healing_potion");
        switch (what)
        {
            case "stock": bag.RemoveItem(supply,2); bag.AddItem(supply,2); break;
            case "gold": s.Profile.SpendYuanbao(1); s.Profile.AddYuanbao(1); break;
            case "slot": s.SaveGameService.LoadSave(save); break;
        }
        pending.SetResult(0);
        try { await op; } catch (OperationCanceledException) when (what == "slot") { }
        if (what != "slot") Assert.Equal("stale",StatusOf(s));
        Assert.Equal((1,2),(s.Profile.Yuanbao,s.State.Inventory.GetStack(supply).Quantity));
        Assert.Equal(Bonus(StatType.MaxHp,1),Refined(s).ExtraAffixes[0]);
        Assert.Null(s.Profile.PaymentSnapshot());
    }

    [Fact]
    public async Task TargetCanBeRechosenAtItsOwnMinimumAndOtherGroupIsExcluded()
    {
        var host = new ModGameplayTests.Host(0,0,0,0);
        var s = Workshop(host,0,supplies:2);
        s.State.Adventure.SetRound(6);
        var gear = s.ContentRepository.GetEquipment("iron_blade");
        var item = s.State.EquipmentInstanceFactory.Create(gear,[Bonus(StatType.MaxHp,2),Bonus(StatType.MaxMp,1)]);
        s.State.Inventory.AddEquipmentInstance(item);
        await s.StoryService.ExecuteAsync("carve");
        Assert.Equal("changed",StatusOf(s));
        Assert.Equal(2,host.Choices[1].Options.Count);
        Assert.Equal(new AffixDefinition[]{Bonus(StatType.MaxHp,5),Bonus(StatType.MaxMp,1)},item.ExtraAffixes);
        Assert.Single(s.State.Inventory.Entries);
        Assert.Null(s.Profile.PaymentSnapshot());
    }

    [Fact]
    public void InvalidAdvancedOffersCannotBorrowPermissionsOrMixPrices()
    {
        foreach (var bad in new[] {RefiningInput() with {EnablePayments = false},RefiningInput() with {EnableRefining = false},
            RefiningInput(RefiningRules.Replace("maxDraws\":2","maxDraws\":13")),
            RefiningInput(RefiningRules.Replace("maxGroups\":16","silver\":1,\"maxGroups\":16")),
            RefiningInput(RefiningRules.Replace("keep\":{\"quantity\":1","keep\":{\"quantity\":3"))})
            Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods(
                [TableBase with { EnablePayments = true,EnableRefining = true },bad]));
    }
}
