using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Story;
using Game.Expressions;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string RumorConditions = """
        {"id":"wet","contexts":["game"],"when":"has_var('rain') and story_bool('rain')"},
        {"id":"safe","contexts":["game"],"when":"current_time_slot == '亥' and condition('leaf:wet') and related('a','friend','b') and npc_remembers('leaf:rescued','b')"},
        {"id":"unknown","contexts":["game"],"when":"input_bool('not_supplied')"}
        """;

    private const string RumorText = """
        {"id":"view","contexts":["game"],"fallback":"渡口","parts":[{"variants":[
          {"id":"z","priority":5,"when":"leaf:wet","parts":["落雨"]},
          {"id":"a","priority":5,"when":"leaf:wet","parts":["微雨"]},
          {"id":"friend","priority":10,"when":"leaf:safe","parts":[
             {"term":"leaf:place:ford","text":"浅滩","style":"positive"},"有故人掌灯"]}
        ],"else":["天晴"]}]},
        {"id":"note","defines":"place:ford","contexts":["game"],"fallback":"渡口","parts":["水浅可行"]}
        """;

    private const string Rumors = """
        [{"id":"bank","fallback":"quiet","candidates":[
          {"id":"gated","weight":100,"when":"leaf:safe"},
          {"id":"zero","weight":0,"when":"leaf:unknown"},
          {"id":"fish","weight":2,"cooldownSlots":2,"limit":2},
          {"id":"bell","weight":3,"noRepeat":true}]},
         {"id":"dry","fallback":"quiet","candidates":[]}]
        """;

    private const string RumorStory = """
        # survey
        过客：@text(leaf:view)
        # draw
        encounter_pick('leaf:bank',visit,'roll')
        # collect
        encounter_claim('leaf:bank',visit,'give')
        if give == 'claimed'
          change_silver(7)
        # review
        recorded = encounter_result('leaf:bank',visit)
        times = encounter_count('leaf:bank','fish')
        # help
        party_relation('a','friend','b')
        npc_remember('leaf:rescued','b')
        # other
        encounter_pick('leaf:dry',visit,'roll')
        # old_draw
        sample_pool('legacy_draw',['x','y'],[2,3],[false,true],'nothing')
        """;

    private static ModManifest RumorManifest() => ReadingManifest() with
    {
        Capabilities = [
            new("ui.conditions","1.0"), new("ui.rich-text","1.1"),new("rules.context","1.0"),
            new("story.encounters","1.0"),new("story.memories","1.0"),new("ui.reading-history","1.0"),
            new("rules.sampling","1.0"),new("ui.inspection","1.0")],
        NpcMemories = [new("rescued")], States = []
    };

    private static ModContentInput RumorPack(string json = Rumors, string story = RumorStory,
        string text = RumorText, ModManifest? manifest = null, string conditions = RumorConditions)
    {
        var pack = RichPack(text,conditions,manifest ?? RumorManifest()) with { EnableContext = true };
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath,"encounters.json"),json);
        if (story != "") WriteStory(pack.ModDirectoryPath,"rumor.story",story);
        return pack;
    }

    private sealed class RumorRandom(params int[] results) : IRandomService
    {
        public List<int> Bounds { get; } = [];
        public double NextDouble() => throw new InvalidOperationException("unexpected draw");
        public int NextInt(int minInclusive,int maxExclusive)
        {
            Assert.Equal(0,minInclusive);
            int value = results[Bounds.Count];
            Assert.InRange(value,0,maxExclusive-1);
            Bounds.Add(maxExclusive);
            return value;
        }
    }

    private static GameSession RumorSession(IRandomService? rng = null, string json = Rumors,
        string story = RumorStory, IRuntimeHost? host = null, string text = RumorText)
    {
        var pack = RumorPack(json,story,text);
        var loadout = WitnessLoadout(RumorManifest());
        var repo = new JsonContentLoader { StoryCommandValidator = loadout.ValidateStoryCommand }
            .LoadFromMods([TableBase,pack]);
        var s = new GameSession(new GameState(),repo,host ?? new ReadingHost(),
            config:new GameConfig { InitialPartyCharacterIds = ["ally_warrior"] },
            randomService:rng ?? new NoReadingDraw(),capabilities:loadout.Capabilities);
        s.PartyService.Join("a","ally_warrior");
        s.PartyService.Join("b","ally_mage");
        return s;
    }

    private static StoryExecutionContext Visit(string id) =>
        new(new Dictionary<string,ExpressionValue> { ["visit"] = ExpressionValue.FromString(id) });

    private static string Message(GameSession s,string key = "roll_key") => s.State.Story.Variables[key].Text!;

    [Fact]
    public async Task Encounter73b_ViewChangesOnlyAtNewFrameAndKeepsTerms()
    {
        var s = RumorSession();
        IReadingText Bind() => s.Conditions.Capture(ReadingContext.Game).BindText("leaf:view");
        Assert.Equal("天晴",Bind().Render(ReadingLayout.Body).PlainText);
        s.State.Story.SetVariable("rain",ExpressionValue.FromBoolean(true));
        s.State.Clock.AdvanceTimeSlots(7);
        Assert.Equal("微雨",Bind().Render(ReadingLayout.Body).PlainText);
        await s.StoryService.ExecuteAsync("help");
        var line = Assert.IsAssignableFrom<IInspectableText>(Bind());
        var body = line.Render(ReadingLayout.Body);
        Assert.Equal("浅滩有故人掌灯",body.PlainText);
        Assert.Equal(ReadingStyle.Positive,body.Runs[0].Style);
        s.History.RecordDialogue(s.Generation,"过客",body.PlainText);
        s.State.Party.SetRelation("a","friend","b",false,false);
        Assert.Equal("微雨",Bind().Render(ReadingLayout.Body).PlainText);
        Assert.Equal("水浅可行",line.Describe(body.Runs[0].Term!)!.PlainText);
        Assert.Equal(body.PlainText,line.Render(ReadingLayout.Hint).PlainText);
        Assert.Equal(body.PlainText,line.Render(ReadingLayout.Label).PlainText);
        Assert.Equal(body.PlainText,Assert.Single(s.History.Snapshot()).Text);
        s.State.Party.SetRelation("a","friend","b",true,false);
        s.State.Clock.AdvanceTimeSlots(1);
        Assert.Equal("微雨",Bind().Render(ReadingLayout.Body).PlainText);
        Assert.Null(RoundTripTask(s).StoryState!.Encounters);
        Assert.Equal(0,s.Sampling.Consumed);
    }

    [Fact]
    public async Task Encounter73b_MissingReadIsDiagnosticNotAnElseBranch()
    {
        var s = RumorSession(text:RumorText.Replace("leaf:safe","leaf:unknown"));
        var output = s.Conditions.Capture(ReadingContext.Game).BindText("leaf:view").Render(ReadingLayout.Body);
        Assert.NotNull(output.Diagnostic);
        Assert.Equal("渡口",output.PlainText);
        await s.StoryService.ExecuteAsync("survey");
        Assert.Equal("渡口",Assert.Single(Assert.IsType<ReadingHost>(s.StoryService.Host).Lines).Text);
    }

    [Theory]
    [InlineData(0,"fish")]
    [InlineData(1,"fish")]
    [InlineData(2,"bell")]
    [InlineData(4,"bell")]
    public async Task Encounter73b_WeightsExcludeIneligibleBeforeTheSingleDraw(int offset,string expected)
    {
        var rng = new RumorRandom(offset);
        var s = RumorSession(rng);
        await s.StoryService.ExecuteAsync("draw",Visit("first"));
        Assert.Equal("picked",Message(s,"roll"));
        Assert.Equal(expected,Message(s));
        Assert.Equal(5,Assert.Single(rng.Bounds));
        Assert.Equal(expected,Assert.Single(s.Sampling.Trace).Candidate);
        Assert.Equal(1,s.Sampling.Consumed);
    }

    [Theory]
    [InlineData(0,"quiet")]
    [InlineData(1,"quiet")]
    [InlineData(2,"fish")]
    [InlineData(3,"fish")]
    public async Task Encounter73b_CooldownAcrossMidnightAndLastRealChoice(int elapsed,string expected)
    {
        var s = RumorSession(new RumorRandom(1));
        s.State.Clock.AdvanceTimeSlots(7);
        await s.StoryService.ExecuteAsync("draw",Visit("a"));
        await s.StoryService.ExecuteAsync("draw",Visit("b"));
        Assert.Equal("bell",Message(s));
        s.State.Clock.AdvanceTimeSlots(elapsed);
        s.SaveGameService.LoadSave(RoundTripTask(s));
        await s.StoryService.ExecuteAsync("draw",Visit("c"));
        Assert.Equal(expected,Message(s));
        Assert.Equal(1,s.Sampling.Consumed);
        if (elapsed < 2)
        {
            await s.StoryService.ExecuteAsync("draw",Visit("d"));
            Assert.Equal("quiet",Message(s));
            Assert.Equal("fallback",Message(s,"roll"));
            s.State.Clock.AdvanceTimeSlots(2);
            await s.StoryService.ExecuteAsync("draw",Visit("c"));
            Assert.Equal("quiet",Message(s));
            Assert.Equal("replayed",Message(s,"roll"));
            await s.StoryService.ExecuteAsync("collect",Visit("c"));
            Assert.Equal("fallback",Message(s,"give"));
            Assert.Equal(0,s.State.Currency.Silver);
        }
    }

    [Fact]
    public async Task Encounter73b_PickReloadThenClaimOnceAndReenterOldOccurrence()
    {
        var s = RumorSession(new RumorRandom(0));
        await s.StoryService.ExecuteAsync("collect",Visit("one"));
        Assert.Equal("missing",Message(s,"give"));
        await s.StoryService.ExecuteAsync("draw",Visit("one"));
        var selected = RoundTripTask(s);
        var next = RumorSession();
        next.SaveGameService.LoadSave(selected);
        await next.StoryService.ExecuteAsync("draw",Visit("one"));
        Assert.Equal("replayed",Message(next,"roll"));
        await next.StoryService.ExecuteAsync("draw",Visit("two"));
        Assert.Equal("bell",Message(next));
        await next.StoryService.ExecuteAsync("collect",Visit("one"));
        Assert.Equal("fish",Message(next,"give_key"));
        Assert.Equal("claimed",Message(next,"give"));
        next.SaveGameService.LoadSave(RoundTripTask(next));
        await next.StoryService.ExecuteAsync("collect",Visit("one"));
        Assert.Equal("closed",Message(next,"give"));
        await next.StoryService.ExecuteAsync("draw",Visit("one"));
        Assert.Equal("fish",Message(next));
        await next.StoryService.ExecuteAsync("review",Visit("one"));
        Assert.Equal("fish",Message(next,"recorded"));
        Assert.Equal(1,next.State.Story.Variables["times"].Number);
        Assert.Equal(7,next.State.Currency.Silver);
        Assert.Equal(0,next.Sampling.Consumed);
        Assert.False(Assert.Single(selected.StoryState!.Encounters!).Claimed);
        next.SessionFlowService.StartNextRound();
        Assert.Null(RoundTripTask(next).StoryState!.Encounters);
    }

    [Fact]
    public async Task Encounter73b_ReplaySkipsConditionsButNewEventUsesWeatherMemoryAndRelationship()
    {
        var rng = new RumorRandom(1,0);
        var s = RumorSession(rng);
        s.State.Clock.AdvanceTimeSlots(7);
        s.State.Story.SetVariable("rain",ExpressionValue.FromBoolean(true));
        await s.StoryService.ExecuteAsync("draw",Visit("a"));
        await s.StoryService.ExecuteAsync("help");
        await s.StoryService.ExecuteAsync("draw",Visit("a"));
        Assert.Equal("fish",Message(s));
        await s.StoryService.ExecuteAsync("draw",Visit("b"));
        Assert.Equal("gated",Message(s));
        Assert.Equal(new[]{5,103},rng.Bounds);
        await s.StoryService.ExecuteAsync("other",Visit("a"));
        Assert.Equal("quiet",Message(s));
    }

    [Fact]
    public async Task Encounter73b_LimitRemainsAfterCooldownExpiryAndFallbackDoesNotBreakNoRepeat()
    {
        var s = RumorSession(new RumorRandom(0));
        for(int i=0;i<4;i++)
        {
            await s.StoryService.ExecuteAsync("draw",Visit(i.ToString()));
            Assert.Equal(i%2==0?"fish":"bell",Message(s));
            if(i%2==1) s.State.Clock.AdvanceTimeSlots(10);
        }
        s.SaveGameService.LoadSave(RoundTripTask(s));
        await s.StoryService.ExecuteAsync("draw",Visit("another"));
        Assert.Equal("quiet",Message(s));
        Assert.Equal(2,s.State.Story.Encounters.Count("leaf:bank","fish"));
        Assert.Equal(1,s.Sampling.Consumed);
    }

    [Fact]
    public async Task Encounter73b_LegacySamplingStillChecksEligibilityAfterDrawing()
    {
        var s = RumorSession(new RumorRandom(0));
        await s.StoryService.ExecuteAsync("old_draw");
        Assert.Equal("nothing",Message(s,"legacy_draw"));
        Assert.False(Assert.Single(s.Sampling.Trace).Accepted);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""[{"id":"ghost","weight":0}]""")]
    public async Task Encounter73b_FallbackIsRecordedWithoutAnyDraw(string choices)
    {
        var s = RumorSession(json:$$"""[{"id":"bank","fallback":"none","candidates":{{choices}}}]""",
            story:"# draw\nencounter_pick('leaf:bank',visit,'roll')");
        await s.StoryService.ExecuteAsync("draw",Visit("fixed"));
        Assert.Equal("none",Message(s));
        Assert.Equal("fallback",Message(s,"roll"));
        Assert.True(Assert.Single(RoundTripTask(s).StoryState!.Encounters!).Fallback);
    }

    [Fact]
    public async Task Encounter73b_ChoiceCancelAndLateAnswerAfterSlotChangeDoNotPick()
    {
        var host = new ModGameplayTests.Host(1);
        var s = RumorSession(host:host, story:"""
            # listen
            过客：可想听听渡口见闻？
            - 打听
              encounter_pick('leaf:bank','meeting','roll')
            - 离开
              cancelled = true
            """);
        var original = RoundTripTask(s);
        await s.StoryService.ExecuteAsync("listen");
        Assert.Null(RoundTripTask(s).StoryState!.Encounters);
        var reply = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Pending = reply.Task;
        var pending = s.StoryService.ExecuteAsync("listen");
        Assert.False(pending.IsCompleted);
        s.SaveGameService.LoadSave(original);
        reply.SetResult(0);
        try { await pending; } catch (OperationCanceledException) { }
        Assert.Null(RoundTripTask(s).StoryState!.Encounters);
        Assert.Equal(0,s.Sampling.Consumed);
    }

    [Fact]
    public async Task Encounter73b_AbortedDeliveryRestoresUnclaimedReceipt()
    {
        var s = RumorSession(new RumorRandom(0));
        await s.StoryService.ExecuteAsync("draw",Visit("night"));
        using (s.Execution.Begin("aborted delivery"))
            await s.StoryService.ExecuteAsync("collect",Visit("night"));
        Assert.Equal(0,s.State.Currency.Silver);
        await s.StoryService.ExecuteAsync("collect",Visit("night"));
        Assert.Equal("claimed",Message(s,"give"));
        Assert.Equal(7,s.State.Currency.Silver);
        Assert.Equal(1,s.Sampling.Consumed);
    }

    [Theory]
    [InlineData("roll")]
    [InlineData("roll_key")]
    public async Task Encounter73b_RejectsInvalidResultBeforeRandom(string field)
    {
        var rng = new RumorRandom(1);
        var s = RumorSession(rng);
        s.State.Story.SetVariable(field,ExpressionValue.FromNumber(2));
        await Assert.ThrowsAnyAsync<Exception>(()=>s.StoryService.ExecuteAsync("draw",Visit("night")));
        Assert.Empty(rng.Bounds);
        Assert.Null(RoundTripTask(s).StoryState!.Encounters);
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("unknown")]
    [InlineData("time")]
    [InlineData("fallback")]
    [InlineData("blank")]
    [InlineData("claimedFallback")]
    public async Task Encounter73b_InvalidReceiptRejectedBeforeSwappingState(string fault)
    {
        var s = RumorSession(new RumorRandom(0));
        await s.StoryService.ExecuteAsync("draw",Visit("night"));
        var current = s.State;
        var save = RoundTripTask(s);
        var row = Assert.Single(save.StoryState!.Encounters!);
        EncounterRecord[] broken = fault switch
        {
            "duplicate" => [row,row],
            "time" => [row with { Slot = row.Slot+1 }],
            "fallback" => [row with { Fallback = true }],
            "blank" => [row with { Trigger = " " }],
            "claimedFallback" => [row with { Claimed = true,Choice = "quiet",Fallback = true }],
            _ => [row with { Choice = "gone" }]
        };
        Assert.Throws<InvalidDataException>(() => s.SaveGameService.LoadSave(save with
            { StoryState = save.StoryState with { Encounters = broken } }));
        Assert.Same(current,s.State);
    }

    [Theory]
    [InlineData("""{"id":"quiet","weight":1}""")]
    [InlineData("""{"id":"bad","weight":-1}""")]
    [InlineData("""{"id":"bad","weight":2,"limit":0}""")]
    [InlineData("""{"id":"bad","weight":1,"cooldownSlots":-2}""")]
    [InlineData("""{"id":"a","weight":2147483647},{"id":"b","weight":1}""")]
    [InlineData("""{"id":"a","weight":1},{"id":"a","weight":1}""")]
    [InlineData("""{"id":"a","weight":1,"when":"leaf:absent"}""")]
    [InlineData("""{"id":"a","weight":1,"chance":1}""")]
    public void Encounter73b_RejectsInvalidPool(string rows)
    {
        var pack = RumorPack($$"""[{"id":"bank","fallback":"quiet","candidates":[{{rows}}]}]""",story:"");
        Assert.Throws<ContentLoadException>(()=>MediaContent(pack));
    }

    [Theory]
    [InlineData("encounter_pick(dynamic_pool,'event','r')")]
    [InlineData("encounter_pick('leaf:bank',' ','r')")]
    [InlineData("encounter_pick('leaf:bank',chance(0.5),'r')")]
    [InlineData("encounter_claim('leaf:none','event','r')")]
    [InlineData("r = encounter_count('leaf:bank','quiet')")]
    public void Encounter73b_RejectsUnstableOrUnknownReferences(string command)
    {
        Assert.Throws<ContentLoadException>(()=>MediaContent(RumorPack(story:"# test\n"+command)));
    }

    [Theory]
    [InlineData("version")]
    [InlineData("condition")]
    [InlineData("duplicate")]
    [InlineData("missingElse")]
    [InlineData("relation")]
    public void Encounter73b_RejectsInvalidNarrative(string fault)
    {
        var m = RumorManifest();
        if (fault=="version")
            m = m with { Capabilities = [..m.Capabilities!.Where(c=>c.Id!="ui.rich-text"),new("ui.rich-text","1.0")] };
        var text = fault switch
        {
            "condition" => RumorText.Replace("leaf:wet","leaf:no"),
            "duplicate" => RumorText.Replace("\"z\"","\"a\""),
            "missingElse" => RumorText.Replace(",\"else\":[\"天晴\"]",""),
            _ => RumorText
        };
        var pack = RumorPack(story:"",text:text,manifest:m) with {EnableContext=fault!="relation"};
        Assert.Throws<ContentLoadException>(()=>MediaContent(pack));
    }

    [Theory]
    [InlineData("view",true)]
    [InlineData("view",false)]
    [InlineData("draw",true)]
    [InlineData("collect",true)]
    public void Encounter73b_ForeignSourceCanOnlyQueryADirectDependency(string operation,bool depends)
    {
        var owner = RumorPack(story:"");
        var guest = MediaPack("guest") with
        {
            ConditionSource = ModStateDeclaration.ReadingSource(RumorManifest() with
                { Id="guest",Dependencies=depends?["leaf"]:[],NpcMemories=[] })
        };
        var command = operation switch
        {
            "view" => "chosen = encounter_result('leaf:bank','day')",
            "draw" => "encounter_pick('leaf:bank','day','choice')",
            _ => "encounter_claim('leaf:bank','day','choice')"
        };
        WriteStory(guest.ModDirectoryPath,"other.story","# foreign\n"+command);
        if (operation=="view" && depends) Assert.NotNull(MediaContent(owner,guest).Repository.GetStorySegment("foreign"));
        else Assert.Throws<ContentLoadException>(()=>MediaContent(owner,guest));
    }

    [Fact]
    public async Task Encounter73b_InactivePoolRetainsSlotButMustRevalidateOnReturn()
    {
        var original = RumorSession(new RumorRandom(1));
        await original.StoryService.ExecuteAsync("draw",Visit("x"));
        var off = new GameSession(new GameState(),MediaContent().Repository);
        off.SaveGameService.LoadSave(RoundTripTask(original));
        var held = RoundTripTask(off);
        var changed = RumorSession(json:Rumors.Replace("fish","eel"),story:"");
        Assert.Throws<InvalidDataException>(()=>changed.SaveGameService.LoadSave(held));
        var restored = RumorSession();
        restored.SaveGameService.LoadSave(held);
        await restored.StoryService.ExecuteAsync("draw",Visit("x"));
        Assert.Equal("fish",Message(restored));
        Assert.Equal("replayed",Message(restored,"roll"));
    }

    [Fact]
    public async Task Encounter73b_ConditionFailureDoesNotCommitOrSilentlyRelaxEligibility()
    {
        var rng = new RumorRandom(0);
        var s = RumorSession(rng,json:Rumors.Replace("leaf:safe","leaf:unknown"));
        await Assert.ThrowsAnyAsync<Exception>(()=>s.StoryService.ExecuteAsync("draw",Visit("bad")));
        Assert.Null(RoundTripTask(s).StoryState!.Encounters);
        Assert.Empty(rng.Bounds);
    }
}
