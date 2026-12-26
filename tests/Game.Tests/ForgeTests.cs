using Game.Application;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string ForgeRules = """
        [{"id":"carve","item":"iron_blade","mode":"replace","locked":[2],"stats":{"max_hp":7},"silver":4},
         {"id":"rank","item":"iron_blade","mode":"upgrade","stats":{"max_hp":9},"silver":5},
         {"id":"next","item":"iron_blade","mode":"upgrade","fromRank":1,"stats":{"max_hp":12},"silver":6},
         {"id":"pay","item":"iron_blade","mode":"append","stats":{"max_mp":2},"silver":6,
          "failureSilver":2,"material":"healing_potion","quantity":3,"failureQuantity":1,"chance":0.25},
         {"id":"pick","item":"iron_blade","mode":"append","table":"blue","rolls":2,"silver":4,"maxGroups":4}]
        """;
    private const string ForgeStory = """
        # carve
        forge_equipment('carve','work')
        # rank
        forge_equipment('rank','work','a')
        # next
        forge_equipment('next','work','a')
        # pay
        forge_equipment('pay','work')
        # pick
        forge_equipment('pick','work')
        """;

    private sealed class ForgeRandom : IRandomService
    {
        public int Calls { get; private set; }
        public double NextDouble() { Calls++; return 0.8; }
        public int NextInt(int minInclusive, int maxExclusive) { Calls++; return minInclusive; }
    }

    private static ModContentInput ForgeInput(string rules = ForgeRules)
    {
        var input = TableInput("[]") with { EnableForge = true };
        File.WriteAllText(Path.Combine(input.DataDirectoryPath, "forge-recipes.json"), rules);
        File.WriteAllText(Path.Combine(input.DataDirectoryPath, "random-affix-tables.json"), """
            [{"id":"blue","when":"item_level >= 1","options":[
            {"kind":"speed","weight":1,"pool":["3","5"]}]}]
            """);
        WriteStory(input.ModDirectoryPath, "forge.story", ForgeStory);
        return input;
    }

    private static GameSession Smith(ModGameplayTests.Host host, ForgeRandom? random = null)
    {
        var data = new JsonContentLoader().LoadFromMods([TableBase, ForgeInput()]);
        var s = new GameSession(new GameState(), data, host, randomService: random,
            capabilities: ConfigCapabilities("equipment.crafting"));
        s.State.Currency.AddSilver(20);
        return s;
    }

    private static StatModifierAffix Bonus(StatType stat, int amount) => new(stat, ModifierValue.Add(amount));
    private static string StatusOf(GameSession s) => s.State.Story.TryGetVariable("work", out var v) ? v.Text! : "";

    [Fact]
    public async Task ReplaceTargetsSecondInstanceAndPreservesLockedPair()
    {
        var s = Smith(new ModGameplayTests.Host(0,0) { ItemIndex = 1 });
        var gear = s.ContentRepository.GetEquipment("iron_blade");
        var factory = s.State.EquipmentInstanceFactory;
        var one = factory.Create(gear, [Bonus(StatType.Speed, 1)]);
        var two = factory.Create(gear, [Bonus(StatType.Speed, 2), Bonus(StatType.Attack, 3), Bonus(StatType.CritChance, 4)]);
        s.State.Inventory.AddEquipmentInstance(one);
        s.State.Inventory.AddEquipmentInstance(two);
        await s.StoryService.ExecuteAsync("carve");
        Assert.Equal("changed", StatusOf(s));
        Assert.Equal(Bonus(StatType.Speed, 1), Assert.Single(one.ExtraAffixes));
        Assert.Equal(new AffixDefinition[] {Bonus(StatType.MaxHp, 7),Bonus(StatType.Attack, 3),Bonus(StatType.CritChance, 4)},two.ExtraAffixes);
        Assert.Equal(16, s.State.Currency.Silver);
    }

    [Fact]
    public async Task SplitOnlyOneAndFailedAttemptOnlySpendsItsOwnFee()
    {
        var random = new ForgeRandom();
        var s = Smith(new(0,0),random);
        var gear = s.ContentRepository.GetEquipment("iron_blade");
        var stack = s.State.Inventory.AddItem(gear,2);
        var old = s.State.EquipmentInstanceFactory.Create(gear,[Bonus(StatType.Speed, 1)]);
        s.State.Inventory.AddEquipmentInstance(old);
        var materials = s.State.Inventory.AddItem(s.ContentRepository.GetItem("healing_potion"),3);
        await s.StoryService.ExecuteAsync("carve");
        Assert.Equal("changed", StatusOf(s));
        Assert.Equal(1,stack.Quantity);
        Assert.Equal(2,s.State.Inventory.Entries.OfType<EquipmentInstanceInventoryEntry>().Count());
        Assert.Equal(Bonus(StatType.Speed,1),Assert.Single(old.ExtraAffixes));
        await s.StoryService.ExecuteAsync("pay");
        Assert.Equal("failed_paid", StatusOf(s));
        Assert.Equal((14,2,1,1),(s.State.Currency.Silver,materials.Quantity,stack.Quantity,random.Calls));
        await s.StoryService.ExecuteAsync("pay");
        Assert.Equal("insufficient",StatusOf(s));
        Assert.Equal(1,random.Calls);
    }

    [Fact]
    public async Task EquippedUpgradeRebuildsOwnerSurvivesReloadAndReplacesRankContribution()
    {
        var s = Smith(new(0,0));
        s.PartyService.Join("a","ally_warrior");
        var before = s.State.Party.GetMember("a").GetStat(StatType.MaxHp);
        await s.StoryService.ExecuteAsync("rank");
        var a = s.State.Party.GetMember("a");
        Assert.Equal(before + 9,a.GetStat(StatType.MaxHp));
        var id = Assert.Single(a.EquippedItems.Values).Id;
        var save = RoundTripTask(s);
        Assert.Throws<InvalidDataException>(() => new GameSession(new GameState(), s.ContentRepository).SaveGameService.LoadSave(save));
        s.SaveGameService.LoadSave(save);
        await s.StoryService.ExecuteAsync("rank");
        Assert.Equal("rank",StatusOf(s));
        await s.StoryService.ExecuteAsync("next");
        var restored = s.State.Party.GetMember("a");
        Assert.Equal(before + 12,restored.GetStat(StatType.MaxHp));
        var upgraded = Assert.Single(restored.EquippedItems.Values);
        Assert.Equal((2,id,9),(upgraded.Rank,upgraded.Id,s.State.Currency.Silver));
        var copy = s.State.EquipmentInstanceFactory.Copy(upgraded);
        Assert.Equal(2,copy.Rank);
        Assert.NotEqual(id,copy.Id);
    }

    [Fact]
    public async Task NamedPoolDrawsOnlyAfterConfirmAndEmptyPoolDoesNotCharge()
    {
        var rnd = new ForgeRandom();
        var host = new ModGameplayTests.Host(1,0);
        var s = Smith(host,rnd);
        var gear = s.ContentRepository.GetEquipment("iron_blade");
        s.State.Inventory.AddItem(gear);
        await s.StoryService.ExecuteAsync("pick");
        Assert.Equal(("cancelled",0,20),(StatusOf(s),rnd.Calls,s.State.Currency.Silver));
        await s.StoryService.ExecuteAsync("pick");
        Assert.Equal("changed",StatusOf(s));
        var item = Assert.IsType<EquipmentInstanceInventoryEntry>(Assert.Single(s.State.Inventory.Entries)).Equipment;
        Assert.Equal(2,item.ExtraAffixes.Distinct().Count());
        var calls = rnd.Calls;
        await s.StoryService.ExecuteAsync("pick");
        Assert.Equal(("no_pool",calls,16),(StatusOf(s),rnd.Calls,s.State.Currency.Silver));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DelayedForgeReplyCannotSplitAgainOrSpendInAnotherSave(bool reload)
    {
        var answer = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new ModGameplayTests.Host {Pending = answer.Task};
        var s = Smith(host);
        var old = s.State;
        var stack = old.Inventory.AddItem(s.ContentRepository.GetEquipment("iron_blade"),2);
        var save = RoundTripTask(s);
        var pending = s.StoryService.ExecuteAsync("carve");
        Assert.Single(host.Choices);
        if (reload) s.SaveGameService.LoadSave(save);
        else { stack.AddQuantity(1); stack.RemoveQuantity(1); }
        answer.SetResult(0);
        try { await pending; } catch (OperationCanceledException) when (reload) { }
        Assert.False(answer.TrySetResult(0));
        Assert.Equal((20,20,2),(old.Currency.Silver,s.State.Currency.Silver,stack.Quantity));
        Assert.Single(s.State.Inventory.Entries);
        if (!reload) Assert.Equal("stale",StatusOf(s));
    }

    [Fact]
    public void InvalidRecipeCannotBorrowPermissionOrSkipRank()
    {
        foreach (var addon in new[] {ForgeInput() with { EnableForge = false },
            ForgeInput(ForgeRules.Replace("fromRank\":1","fromRank\":2")),
            ForgeInput(ForgeRules.Replace("failureSilver\":2","failureSilver\":7"))})
            Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods(
                [TableBase with { EnableForge = true },addon]));
    }

    [Fact]
    public async Task RemovingAndReequippingSameGearInvalidatesUpgradeConfirmation()
    {
        var answer = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new ModGameplayTests.Host { Pending = answer.Task };
        var s = Smith(host);
        s.PartyService.Join("a", "ally_warrior");
        var owner = s.State.Party.GetMember("a");
        var gear = Assert.Single(owner.EquippedItems.Values);
        var pending = s.StoryService.ExecuteAsync("rank");
        Assert.Single(host.Choices);
        owner.AddEquipmentInstance(owner.RemoveEquipment(gear.Definition.SlotType));
        answer.SetResult(0);
        await pending;
        Assert.Equal(("stale",20,0), (StatusOf(s),s.State.Currency.Silver,gear.Rank));
    }
}
