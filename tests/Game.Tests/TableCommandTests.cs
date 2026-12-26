using Game.Application;
using Game.Content.Loading;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static GameSession TableSession(string json, string script, ModGameplayTests.Host host)
    {
        var input = TableInput(json);
        WriteStory(input.ModDirectoryPath, "test_table.story", script);
        var loaded = new JsonContentLoader().LoadModContent([TableBase, input]);
        return new GameSession(new GameState(), loaded.Repository, host,
            config: new GameConfig { MaxHpMp = 1000000 }, capabilities: TableLoadout().Capabilities);
    }

    private const string MenuTable = """
        [{"id":"choices","links":[
          {"id":"actors","kind":"character","target":"ally_warrior","group":"team"},
          {"id":"stock","kind":"item","target":"healing_potion","group":"items"}]}]
        """;

    [Fact]
    public async Task SameNameMultiPickSurvivesReorderAndCancelClearsResult()
    {
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new ModGameplayTests.Host(0, 2) { Pending = pending.Task };
        var session = TableSession(MenuTable, """
            # members_menu
            table_pick('choices', 1, 'members', 'pick', 2, 2, 'team')
            winner = picked_key(pick_keys, 0)
            """, host);
        session.PartyService.Join("a", "ally_warrior");
        session.PartyService.Join("b", "ally_warrior");
        var running = session.StoryService.ExecuteAsync("members_menu");
        Assert.Contains("（a）", Assert.Single(host.Choices).Options[0].Text);
        Assert.True(session.State.Party.MoveMember("b", 0));
        host.Pending = null;
        pending.SetResult(0);
        await running;
        var values = session.State.Story.Variables;
        Assert.Equal("a", values["winner"].Text);
        Assert.Equal(["a","b"], values["pick_keys"].List!.Select(v => v.Text));
        await session.StoryService.ExecuteAsync("members_menu");
        Assert.Equal("cancelled", values["pick"].Text);
        Assert.Empty(values["pick_keys"].List!);
    }

    [Fact]
    public async Task QuantityRevisionRejectsEvenIfRefilledBeforeClick()
    {
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new ModGameplayTests.Host { Pending = pending.Task };
        var session = TableSession(MenuTable, """
            # sale
            table_pick('choices',1,'bag','selection',1,1,'items',2)
            if selection == 'selected'
              change_silver(3)
            """, host);
        var potion = session.ContentRepository.GetItem("healing_potion");
        await session.StoryService.ExecuteAsync("sale");
        Assert.Equal("empty", session.State.Story.Variables["selection"].Text);
        var bag = session.State.Inventory;
        bag.AddItem(potion);
        await session.StoryService.ExecuteAsync("sale");
        Assert.Equal("insufficient", session.State.Story.Variables["selection"].Text);
        bag.AddItem(potion);
        var running = session.StoryService.ExecuteAsync("sale");
        bag.RemoveItem(potion);
        bag.AddItem(potion);
        pending.SetResult(0);
        await running;
        Assert.Equal("stale", session.State.Story.Variables["selection"].Text);
        Assert.Equal(2, bag.GetStack(potion).Quantity);
        Assert.Equal(0, session.State.Currency.Silver);
    }

    [Theory]
    [InlineData("batch",2,800000,0,0,"limit")]
    [InlineData("each",2,800000,200000,200000,"partial")]
    [InlineData("clip",1,950000,50000,200000,"applied")]
    public async Task ExchangeConsumesOnlyCommittedWholeItemsAndReplaysAcrossSave(
        string mode, int amount, int start, int hp, int mp, string code)
    {
        var session = TableSession($$"""
            [{"id":"lesson","recipe":{"material":"healing_potion","product":"iron_blade","mode":"{{mode}}"},
              "columns":{"silver":{"type":"integer","default":3},"hp":{"type":"integer","default":200000},
                         "mp":{"type":"integer","default":200000} } }]
            """, $$"""
            # pay
            table_exchange('lesson',1,'pupil',{{amount}},'paid','gate')
            # duplicate
            table_exchange('lesson',2,'pupil',1,'paid','gate')
            """, new());
        session.PartyService.Join("pupil", "ally_warrior");
        var actor = session.State.Party.GetMember("pupil");
        actor.BaseStats[StatType.MaxHp] = start;
        actor.BaseStats[StatType.MaxMp] = 500000;
        var item = session.ContentRepository.GetItem("healing_potion");
        var product = session.ContentRepository.GetItem("iron_blade");
        session.State.Currency.AddSilver(6);
        session.State.Inventory.AddItem(item, 2);
        await session.StoryService.ExecuteAsync("pay");
        var values = session.State.Story.Variables;
        Assert.Equal(code, values["paid"].Text);
        Assert.Equal(hp, values["paid_hp"].Number);
        Assert.Equal(mp, values["paid_mp"].Number);
        Assert.Equal(start + hp, actor.GetBaseStat(StatType.MaxHp));
        Assert.Equal(500000 + mp, actor.GetBaseStat(StatType.MaxMp));
        Assert.Equal(hp != 0, session.State.Inventory.ContainsStack(product));
        Assert.Equal(hp == 0 ? 2 : 1, session.State.Inventory.GetStack(item).Quantity);
        Assert.Equal(hp == 0 ? 6 : 3, session.State.Currency.Silver);
        if (hp == 0) { Assert.Null(session.State.Story.Exchange("gate")); return; }
        var snapshot = session.SaveGameService.CreateSave();
        session.SaveGameService.LoadSave(System.Text.Json.JsonSerializer.Deserialize<Game.Core.Persistence.SaveGame>(
            System.Text.Json.JsonSerializer.Serialize(snapshot, Game.Core.Serialization.GameJson.Default),
            Game.Core.Serialization.GameJson.Default)!);
        await session.StoryService.ExecuteAsync("pay");
        Assert.Equal("replayed", session.State.Story.Variables["paid"].Text);
        await session.StoryService.ExecuteAsync("duplicate");
        Assert.Equal("conflict", session.State.Story.Variables["paid"].Text);
        Assert.Equal(3, session.State.Currency.Silver);
        Assert.Equal(1, session.State.Inventory.GetStack(product).Quantity);
    }
}
