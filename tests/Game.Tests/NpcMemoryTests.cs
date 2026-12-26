using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Serialization;
using Game.Expressions;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string MemoryStory = """
        # save_one
        npc_remember('leaf:rescue',who)
        # forget_one
        npc_forget('leaf:rescue',who)
        # ask_guide
        客：@text(leaf:reply)
        if npc_remembers('leaf:rescue',who)
          guided = true
        else
          guided = false
        # long_promise
        npc_remember('leaf:oath','a')
        npc_remember('leaf:met','a')
        if condition('leaf:profile')
          recalled = true
        # end_promise
        npc_forget('leaf:met','a')
        npc_forget('leaf:oath','a')
        # bad_target
        npc_remember('leaf:met','b')
        # bad_after
        npc_remember('leaf:rescue','a')
        npc_remember('leaf:met','a')
        npc_remember('leaf:rescue','missing')
        """;

    private static ModManifest WitnessManifest()
    {
        NpcIdentity guide = new("ferry", "a", "ally_warrior");
        return ReadingManifest() with
        {
            Capabilities = [.. ReadingManifest().Capabilities!, new("story.memories","1.0"),
                new("ui.rich-text","1.0"), new("ui.reading-history","1.0")],
            NpcMemories = [new("rescue"), new("oath","save",[guide]), new("met","profile",[guide])]
        };
    }

    private static ModLoadout WitnessLoadout(ModManifest manifest)
    {
        var root = new ProjectDataRoot(AppContext.BaseDirectory);
        var main = new ModContext(root, "test-base", new ModManifest("test-base", "Test", "1", ModType.Game,
            SaveImpact.Structural, Dependencies: []));
        return new ModLoadout(main, [new ModContext(root, "leaf", manifest)]);
    }

    private static GameSession WitnessSession(bool enabled = true)
    {
        var manifest = WitnessManifest();
        var pack = RichPack("""
            {"id":"reply","contexts":["game"],"fallback":"问路","parts":[
              {"if":"leaf:saved","then":["恩人，请随我来。"],"else":["客官，我也不熟。"]}]}
            """, """
            {"id":"saved","contexts":["game"],"when":"npc_remembers('leaf:rescue',input_text('who'))"},
            {"id":"profile","contexts":["game"],"when":"npc_remembers('leaf:met','a')"},
            {"id":"fromVar","contexts":["game"],"when":"npc_remembers('leaf:rescue',story_text('speaker'))"}
            """, manifest);
        WriteStory(pack.ModDirectoryPath, "memory.story", MemoryStory);
        var loadout = WitnessLoadout(manifest);
        var repository = enabled
            ? new JsonContentLoader { StoryCommandValidator = loadout.ValidateStoryCommand }.LoadFromMods(
                [new("test-base", PrimaryModDirectoryPath, true), pack])
            : MediaContent().Repository;
        var s = new GameSession(new GameState(), repository, new ReadingHost(),
            config: new GameConfig { InitialPartyCharacterIds = ["ally_warrior"] },
            randomService: new NoReadingDraw(), capabilities: enabled ? loadout.Capabilities : null);
        s.PartyService.Join("a","ally_warrior");
        s.PartyService.Follow("b","ally_warrior");
        return s;
    }

    private static StoryExecutionContext Witness(string id) =>
        new(new Dictionary<string,ExpressionValue> { ["who"] = ExpressionValue.FromString(id) });

    [Fact]
    public async Task Memory73a_OnlyTheRescuedTwinOffersToGuideEvenAfterRejoining()
    {
        var s = WitnessSession();
        var host = Assert.IsType<ReadingHost>(s.StoryService.Host);
        var a = s.State.Party.GetMember("a");
        Assert.Equal(a.Name, Assert.Single(s.State.Party.Followers).Name);
        await s.StoryService.ExecuteAsync("save_one", Witness("a"));
        await s.StoryService.ExecuteAsync("save_one", Witness("a"));
        Assert.Equal(1, Assert.Single(RoundTripTask(s).ModValues!).Value.GetArrayLength());
        s.PartyService.Leave("a");
        Assert.True(s.ModState.Remembers("leaf:rescue","a"));
        s.PartyService.Join("a","ally_warrior");
        Assert.Same(a,s.State.Party.GetMember("a"));
        s.PartyService.Join("new","ally_warrior");
        foreach (var who in new[] { "a", "b", "new" })
        {
            await s.StoryService.ExecuteAsync("ask_guide",Witness(who));
            Assert.Equal(who == "a" ? "恩人，请随我来。" : "客官，我也不熟。", host.Lines[^1].Text);
            Assert.Equal(who == "a",s.State.Story.Variables["guided"].AsBoolean("guided"));
        }
    }

    [Fact]
    public async Task Memory73a_SnapshotAndHistoryNeverWriteOrReadTheFuture()
    {
        var s = WitnessSession();
        var before = s.Conditions.Capture(ReadingContext.Game,Witness("a").Variables);
        Assert.False(before.Evaluate("leaf:saved"));
        Assert.Null(RoundTripTask(s).ModValues);
        await s.StoryService.ExecuteAsync("save_one",Witness("a"));
        s.State.Story.SetVariable("speaker",ExpressionValue.FromString("a"));
        var after = s.Conditions.Capture(ReadingContext.Game);
        Assert.True(after.Evaluate("leaf:fromVar"));
        Assert.False(after.TryEvaluate("leaf:saved",out _,out _));
        Assert.False(before.Evaluate("leaf:saved"));
        var line = s.Conditions.Capture(ReadingContext.Game,Witness("a").Variables)
            .BindText("leaf:reply").Render(ReadingLayout.Body).PlainText;
        s.History.RecordDialogue(s.Generation,"船家",line);
        await s.StoryService.ExecuteAsync("forget_one",Witness("a"));
        Assert.Equal("恩人，请随我来。",Assert.Single(s.History.Snapshot()).Text);
        Assert.Null(RoundTripTask(s).ModValues);
        Assert.False(s.Conditions.Capture(ReadingContext.Game).Evaluate("leaf:fromVar"));
        Assert.True(after.Evaluate("leaf:fromVar"));
        s.SaveGameService.LoadSave(RoundTripTask(s));
        Assert.False(after.IsCurrent);
    }

    [Fact]
    public async Task Memory73a_ForgetOneRestoreSlotAndSwitchWithoutBleed()
    {
        var s = WitnessSession();
        var empty = RoundTripTask(s);
        foreach (var who in new[] { "b", "a" }) await s.StoryService.ExecuteAsync("save_one",Witness(who));
        var old = RoundTripTask(s);
        await s.StoryService.ExecuteAsync("forget_one",Witness("a"));
        await s.StoryService.ExecuteAsync("forget_one",Witness("a"));
        Assert.True(s.ModState.Remembers("leaf:rescue","b"));
        Assert.False(s.ModState.Remembers("leaf:rescue","a"));
        s.SaveGameService.LoadSave(old);
        Assert.True(s.ModState.Remembers("leaf:rescue","a"));
        s.SaveGameService.LoadSave(empty);
        Assert.False(s.ModState.Remembers("leaf:rescue","a"));
        Assert.False(s.ModState.Remembers("leaf:rescue","b"));
    }

    [Fact]
    public async Task Memory73a_OnlyDeclaredIdentitiesSurviveRoundAndProfileBoundaries()
    {
        var s = WitnessSession();
        await s.StoryService.ExecuteAsync("save_one",Witness("a"));
        await s.StoryService.ExecuteAsync("long_promise");
        Assert.True(s.State.Story.Variables["recalled"].AsBoolean("recalled"));
        s.SessionFlowService.StartNextRound();
        Assert.False(s.ModState.Remembers("leaf:oath","a"));
        s.PartyService.Join("a","ally_warrior");
        Assert.False(s.ModState.Remembers("leaf:rescue","a"));
        Assert.True(s.ModState.Remembers("leaf:oath","a"));
        Assert.True(s.ModState.Remembers("leaf:met","a"));
        Assert.False(s.ModState.Remembers("leaf:met","ally_warrior"));
        s.SessionFlowService.StartNewGame();
        s.PartyService.Join("a","ally_warrior");
        Assert.False(s.ModState.Remembers("leaf:oath","a"));
        Assert.True(s.ModState.Remembers("leaf:met","a"));
        await s.StoryService.ExecuteAsync("end_promise");
        Assert.Null(s.Profile.ModValues);
    }

    [Fact]
    public async Task Memory73a_DisabledRecordsStayInertAndRevalidateOnReturn()
    {
        var s = WitnessSession();
        await s.StoryService.ExecuteAsync("save_one",Witness("a"));
        await s.StoryService.ExecuteAsync("long_promise");
        var off = WitnessSession(false);
        off.ProfileService.LoadProfile(JsonSerializer.Deserialize<GameProfileRecord>(
            JsonSerializer.Serialize(s.ProfileService.CreateProfileRecord(),GameJson.Default),GameJson.Default)!);
        off.SaveGameService.LoadSave(RoundTripTask(s));
        Assert.Throws<InvalidOperationException>(() => off.ModState.Remembers("leaf:met","a"));
        var on = WitnessSession();
        on.ProfileService.LoadProfile(off.ProfileService.CreateProfileRecord());
        on.SaveGameService.LoadSave(RoundTripTask(off));
        foreach (var key in new[] {"rescue","met","oath"}) Assert.True(on.ModState.Remembers("leaf:"+key,"a"));
    }

    [Theory]
    [InlineData("bad_target")]
    [InlineData("bad_after")]
    public async Task Memory73a_InvalidActorAbortsWithoutWritingTheProfile(string entry)
    {
        var s = WitnessSession();
        await Assert.ThrowsAnyAsync<Exception>(() => s.StoryService.ExecuteAsync(entry));
        Assert.Null(s.Profile.ModValues);
        Assert.Null(RoundTripTask(s).ModValues);
        Assert.False(s.ModState.Remembers("leaf:met","a"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Memory73a_OnlyCompletedOuterExecutionPublishesProfile(bool switchSlot)
    {
        var s = WitnessSession();
        var empty = RoundTripTask(s);
        using (s.Execution.Begin("ferry"))
        {
            await s.StoryService.ExecuteAsync("long_promise");
            Assert.True(s.ModState.Remembers("leaf:met","a"));
            Assert.Null(s.ProfileService.CreateProfileRecord().ModValues);
            Assert.Throws<InvalidOperationException>(() => s.ReplaceProfile(new()));
            if (switchSlot) s.SaveGameService.LoadSave(empty);
        }
        Assert.Null(s.Profile.ModValues);
        Assert.False(s.ModState.Remembers("leaf:met","a"));
        Assert.False(s.ModState.Remembers("leaf:oath","a"));
    }

    [Theory]
    [InlineData("scope")]
    [InlineData("actor")]
    [InlineData("duplicate")]
    [InlineData("version")]
    [InlineData("missing")]
    public async Task Memory73a_InvalidSaveNeverReplacesLiveState(string fault)
    {
        var s = WitnessSession();
        await s.StoryService.ExecuteAsync("long_promise");
        var slot = RoundTripTask(s);
        var row = Assert.Single(slot.ModValues!);
        var actor = row.Value[0].Deserialize<NpcIdentity>()!;
        var broken = fault switch
        {
            "scope" => row with { Scope = "round" },
            "actor" => row with { Value = JsonSerializer.SerializeToElement(new[]{actor with { Identity = "fake" }}) },
            "duplicate" => row with { Value = JsonSerializer.SerializeToElement(new[]{actor,actor}) },
            "version" => row with { Version = 2 },
            _ => row with { Value = JsonSerializer.SerializeToElement(new[]{actor with { Instance = "other" }}) }
        };
        var state = s.State;
        Assert.Throws<InvalidDataException>(() => s.SaveGameService.LoadSave(slot with { ModValues = [broken] }));
        Assert.Same(state,s.State);
        Assert.True(s.ModState.Remembers("leaf:oath","a"));
    }

    [Theory]
    [InlineData("save")]
    [InlineData("profile")]
    [InlineData("battle")]
    public void Memory73a_CannotInferPersistentIdentityFromTheTemplate(string scope)
    {
        var manifest = WitnessManifest() with { NpcMemories = [new("rescue",scope)] };
        Assert.Throws<InvalidOperationException>(() => WitnessLoadout(manifest));
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("renamed")]
    [InlineData("same_instance")]
    [InlineData("state")]
    [InlineData("optional")]
    public void Memory73a_ManifestRejectsAmbiguitiesAndKeyCollisions(string fault)
    {
        var m = WitnessManifest();
        var malformed = fault switch
        {
            "state" => m with { NpcMemories = [new("n")] },
            "optional" => m with { Capabilities = [new("state.scoped","1.0"),new("story.memories","1.0",true)] },
            "duplicate" => m with { NpcMemories = [new("rescue"),new("rescue")] },
            _ => m with { NpcMemories = [.. m.NpcMemories!, new("again","save",
                [new(fault == "renamed" ? "ferry" : "other",fault == "renamed" ? "b" : "a","ally_warrior")])] }
        };
        Assert.Throws<InvalidOperationException>(() => WitnessLoadout(malformed));
    }

    [Theory]
    [InlineData("title","npc_remembers('leaf:rescue','a')")]
    [InlineData("history","npc_remembers('leaf:rescue','a')")]
    [InlineData("game","npc_remember('leaf:rescue','a')")]
    [InlineData("game","npc_remembers('leaf:none','a')")]
    [InlineData("game","npc_remembers('leaf:rescue',input_number('who'))")]
    public void Memory73a_OnlyGameReadsUseDeclaredKeys(string context, string when)
    {
        var pack = ReadPack($$"""{"id":"entry","contexts":["{{context}}"],"when":"{{when}}"}""", WitnessManifest());
        Assert.Throws<ContentLoadException>(() => MediaContent(pack));
    }

    [Theory]
    [InlineData("npc_remember('leaf:missing','a')")]
    [InlineData("npc_forget(dynamic_key,'a')")]
    [InlineData("if npc_remembers('leaf:missing','a')\n  change_silver(1)")]
    public void Memory73a_RejectsDynamicAndUnknownEventsInStory(string body)
    {
        var pack = ReadPack("",WitnessManifest());
        WriteStory(pack.ModDirectoryPath,"try.story","# encounter\n" + body);
        Assert.Throws<ContentLoadException>(() => MediaContent(pack));
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void Memory73a_OtherPackageNeedsDependencyAndCannotWrite(bool depends, bool write)
    {
        var owner = ReadPack("",WitnessManifest());
        var guest = ReadPack("",WitnessManifest() with
        {
            Id = "guest", Dependencies = depends ? ["leaf"] : [], NpcMemories = []
        });
        WriteStory(guest.ModDirectoryPath,"visit.story",write
            ? "# other_visit\nnpc_forget('leaf:rescue','a')"
            : "# other_visit\nif npc_remembers('leaf:rescue','a')\n  change_silver(1)");
        if (depends && !write) Assert.NotNull(MediaContent(owner,guest).Repository.GetStorySegment("other_visit"));
        else Assert.Throws<ContentLoadException>(() => MediaContent(owner,guest));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Memory73a_PaymentAndMemoryShareOneCommitOrRollback(bool fail)
    {
        var manifest = WitnessManifest() with
        {
            Capabilities = [.. WitnessManifest().Capabilities!,new("economy.payments","1.0")]
        };
        var pack = ReadPack("",manifest);
        WriteStory(pack.ModDirectoryPath,"memo.story","# pledge\nnpc_remember('leaf:met','a')");
        var data = MediaContent(MarketInput(),pack).Repository;
        var s = new GameSession(new GameState(),data,new ModGameplayTests.Host(0),
            capabilities:WitnessLoadout(manifest).Capabilities);
        s.PartyService.Join("a","ally_warrior");
        s.State.Currency.AddSilver(25000);
        s.Profile.AddYuanbao(20);
        GameProfileRecord? candidate = null;
        s.Payments.BindPersistence((_,profile) =>
        {
            candidate = profile;
            if (fail) throw new IOException("模拟磁盘写入失败");
        });
        using var outer = s.Execution.Begin("order with pledge");
        await s.StoryService.ExecuteAsync("pledge");
        await s.StoryService.ExecuteAsync("order");
        Assert.Null(s.Profile.ModValues);
        if (fail) Assert.Throws<IOException>(() => outer.Complete());
        else outer.Complete();
        Assert.Equal("leaf:met", Assert.Single(candidate!.ModValues!).Key);
        Assert.Equal(!fail,s.ModState.Remembers("leaf:met","a"));
        Assert.Equal(fail ? 20 : 0,s.Profile.Yuanbao);
        Assert.Equal(fail ? 25000 : 0,s.State.Currency.Silver);
    }

    [Fact]
    public void Memory73a_MissingCharacterCannotBindADeclaredIdentity()
    {
        var manifest = WitnessManifest() with
        {
            NpcMemories = [new("met","save",[new("ferry","a","missing_actor")])]
        };
        Assert.Throws<ContentLoadException>(() => MediaContent(ReadPack("",manifest)));
    }

    [Fact]
    public async Task Memory73a_ReusedInstanceKeyWithAnotherCharacterCannotClaimPromise()
    {
        var s = WitnessSession();
        await s.StoryService.ExecuteAsync("long_promise");
        s.SessionFlowService.StartNextRound();
        s.PartyService.Join("a","ally_mage");
        Assert.False(s.ModState.Remembers("leaf:oath","a"));
        Assert.False(s.ModState.Remembers("leaf:met","a"));
        await Assert.ThrowsAnyAsync<Exception>(() => s.StoryService.ExecuteAsync("end_promise"));
        s.SessionFlowService.StartNextRound();
        s.PartyService.Join("a","ally_warrior");
        Assert.True(s.ModState.Remembers("leaf:oath","a"));
        Assert.True(s.ModState.Remembers("leaf:met","a"));
    }

    [Fact]
    public async Task Memory73a_ChangedProfileBindingIsRejectedBeforeReplacingProfile()
    {
        var s = WitnessSession();
        await s.StoryService.ExecuteAsync("long_promise");
        var profile = s.ProfileService.CreateProfileRecord();
        var row = Assert.Single(profile.ModValues!);
        var old = s.Profile;
        var wrong = row with { Value = JsonSerializer.SerializeToElement(
            new[] {new NpcIdentity("other","a","ally_warrior")}) };
        Assert.Throws<InvalidDataException>(() => s.ProfileService.LoadProfile(profile with { ModValues = [wrong] }));
        Assert.Same(old,s.Profile);
        Assert.True(s.ModState.Remembers("leaf:met","a"));
    }

    [Fact]
    public async Task Memory73a_LocalRecordMustMatchIncomingRosterNotOutgoingOne()
    {
        var s = WitnessSession();
        await s.StoryService.ExecuteAsync("save_one",Witness("a"));
        var first = RoundTripTask(s);
        var other = WitnessSession();
        other.SessionFlowService.StartNewGame();
        var second = RoundTripTask(other);
        Assert.Throws<InvalidDataException>(() => s.SaveGameService.LoadSave(second with { ModValues = first.ModValues }));
        other.SaveGameService.LoadSave(first);
        Assert.True(other.ModState.Remembers("leaf:rescue","a"));
    }
}
