using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    internal static ModCapabilities ConfigCapabilities(params string[] ids)
    {
        var main = CreateContext(CreateTempProjectDataRoot(), "courtyard", ModType.Game);
        main = main with { Manifest = main.Manifest with { Capabilities = ids.Select(id => new ModCapabilityRequest(id, "1.0")).ToArray() } };
        return new ModLoadout(main, []).Capabilities;
    }

    private static GameSession ContextSession(string script)
    {
        var input = TableInput("[]") with { EnableContext = true };
        WriteStory(input.ModDirectoryPath, "context.story", script);
        var loaded = new JsonContentLoader().LoadModContent([TableBase, input]);
        return new GameSession(new GameState(), loaded.Repository, capabilities: ConfigCapabilities("rules.context"));
    }

    [Fact]
    public void HookWindowsRequireTheWritingPackageEvenForPatchValues()
    {
        var input = TableInput("[]");
        WritePatch(input.ModDirectoryPath, """
            {"format":2,"operations":[{"op":"append","target":{"kind":"item","id":"iron_blade"},"path":["affixes"],
             "values":[{"type":"hook","timing":"BeforeActionStart","windowKey":"rain","exclusiveGroup":"bell","floatText":{"text":"雨"}}]}]}
            """);
        var loader = new JsonContentLoader();
        var error = Assert.Throws<ContentLoadException>(() => loader.LoadModContent([TableBase, input]));
        Assert.Contains("rules.windows", error.Message);
        var loaded = loader.LoadModContent([TableBase, input with { EnableWindows = true }]);
        var hooks = loaded.Repository.Equipments["iron_blade"].Affixes.OfType<Game.Core.Affix.HookAffix>();
        Assert.Equal("rain", Assert.Single(hooks).WindowKey);
    }

    [Fact]
    public async Task RosterQueriesAndRelationsAreByInstanceAndSurviveTransfers()
    {
        var session = ContextSession("""
            # check_group
            party_relation('one','partner','two',true,true)
            if roster_count('all','twin') == 3 and roster_count('active','twin') == 1 and roster_has('recall','two','rain') and related('two','partner','one')
              change_silver(7)
            if roster_has('recall','three') and roster_has('invalid_dynamic' + 'scope','one')
              change_silver(1)
            """);
        var party = session.State.Party;
        var definition = TestContentFactory.CreateCharacterDefinition("twin");
        party.AddFollower(TestContentFactory.CreateCharacterInstance("one", definition));
        party.AddMember(TestContentFactory.CreateCharacterInstance("two", definition));
        party.AddReserve(TestContentFactory.CreateCharacterInstance("three", definition));
        Assert.True(party.MoveToReserveGroup("two", "rain"));
        await session.StoryService.ExecuteAsync("check_group");
        Assert.Equal(7, session.State.Currency.Silver);
        Assert.True(party.MoveToMembers("two"));
        var restored = Party.FromRecord(party.ToRecord(), party.GetAllCharacters().ToDictionary(c => c.Id));
        Assert.True(restored.Related("one", "partner", "two"));
        Assert.True(restored.Related("two", "partner", "one"));
        Assert.False(restored.Related("three", "partner", "one"));
        Assert.Null(restored.GetReserveGroup("two"));
    }

    [Fact]
    public async Task SlotDeadlineCrossesDayAndOldReceiptCannotFireTwice()
    {
        var session = ContextSession("""
            # dusk
            advance_to_slot('亥')
            set_slot_deadline('bell',1,'ring')
            set_slot_deadline('after',1,'ring',false)
            advance_to_slot('子')
            advance_to_slot('子')
            # ring
            change_silver(3)
            # evening
            advance_to_slot('亥')
            """);
        await session.StoryService.ExecuteAsync("dusk");
        var clock = session.State.Clock;
        Assert.Equal(1, clock.TotalDays);
        Assert.Equal(0, (int)clock.TimeSlot);
        var service = session.StoryTimeKeyExpirationService;
        var due = Assert.Single(service.CheckExpired());
        Assert.Equal("bell", due.TimeKey.Key);
        Assert.True(StoryTimeKeyState.Restore(due.TimeKey.ToRecord()).Inclusive);
        await service.ExecuteAsync(due);
        Assert.False(await service.ExecuteAsync(due));
        Assert.Equal(3, session.State.Currency.Silver);
        await session.StoryService.ExecuteAsync("evening");
        Assert.Equal(11, (int)clock.TimeSlot);
        Assert.Equal(1, clock.TotalDays);
        Assert.Equal("after", Assert.Single(service.CheckExpired()).TimeKey.Key);
    }

    [Theory]
    [InlineData("v = roster_count('typo')", "范围")]
    [InlineData("set_slot_deadline('bell',2,'missing_story')", "到期剧情")]
    [InlineData("advance_to_slot('凌晨')", "时辰")]
    public void BadContextFailsBeforePlay(string line, string reason)
    {
        var error = Assert.Throws<ContentLoadException>(() => ContextSession("# check_context\n" + line));
        Assert.Contains(reason, error.Message);
    }
}
