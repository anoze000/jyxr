using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;
using Game.Expressions;
using BattleOutcome = Game.Core.Story.BattleOutcome;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string Ladder = """
        {"count":3,"firstCountField":"yard:score","stages":[{"entries":["six"]}]}
        """;

    private const string LadderStory = """
        # climb
        battle_entry six
          result verdict
        - win
          change_silver(100)
        - lose
          change_silver(10)
        - cancel
          change_silver(20)
        change_silver(1)
        """;

    private static string SingleBattleStory(string entry) =>
        LadderStory.ReplaceLineEndings("\n").Replace("six\n  result verdict", entry, StringComparison.Ordinal);

    private static ModContentInput LadderPack(string series, string? script = null, string extra = "", bool statistics = false)
    {
        var text = """
            {"modes":[{"id":"base","parameters":{"deployment":{},"roundScaling":false}}],
             "entries":[{"id":"six","mode":"base","option":"sixth","battle":"yard_map","series":SERIES},
                        {"id":"five","mode":"base","option":"fifth","battle":"yard_map",
                         "parameters":{"difficulty":"hard","initialFields":{"yard:score":0}}},
                        {"id":"east","mode":"base","battle":"east_map",
                         "parameters":{"deployment":{"required":["b"],"forbidden":["a"]}}},
                        {"id":"plain3","mode":"base","battle":"yard_map"}EXTRA]}
            """.Replace("SERIES", series).Replace("EXTRA",extra);
        if (statistics) text = text.Replace("\"series\":", "\"statistics\":{},\"series\":");
        var pack = ModePack(text,script) with { EnableDeployment = true, EnableSeries = true, EnableObjectives = true };
        var file = Path.Combine(pack.ModDirectoryPath,"data","battles.json");
        var map = File.ReadAllText(file).Trim()[1..^1];
        File.WriteAllText(file,"[" + map + "," + map.Replace("yard_map","east_map") + "]");
        return pack;
    }

    private sealed class LadderHost(params BattleOutcome[] answers) : IRuntimeHost
    {
        internal GameSession Session = null!;
        internal readonly List<StoryRequestTicket> Tickets = [];
        internal readonly List<BattleInstance> Openings = [];
        internal readonly List<BattleState> Boards = [];
        internal readonly List<StoryRequestTicket> Prompts = [];
        internal Action<int, BattleState>? AtBattle;
        internal int StopAt;
        internal int HoldAt;
        internal TaskCompletionSource<BattleOutcome> Held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<int>? HeldMenu;
        public ValueTask DialogueAsync(DialogueContext dialogue, CancellationToken token) => ValueTask.CompletedTask;

        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken token)
        {
            var current = Assert.IsType<StoryRequestTicket>(Session.Execution.Pending);
            Assert.Equal("battle_continue",current.Owner);
            Assert.True(Session.BattleService.InChallenge);
            Assert.False(Boards[^1].AcceptsCommands);
            Assert.Throws<InvalidOperationException>(() => Session.ModState.Read("yard:score"));
            Prompts.Add(current);
            return HeldMenu == null ? new(Prompts.Count == StopAt ? choice.CancelIndex!.Value : 0) : new(HeldMenu.Task);
        }

        public ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken token)
        {
            var ticket = Assert.IsType<StoryRequestTicket>(Session.Execution.Pending);
            Assert.Equal(battle.EntryId,ticket.Target);
            Assert.False(Session.Execution.CanSave);
            Assert.False(Session.State.Story.Variables.ContainsKey("verdict"));
            var instance = Assert.IsType<BattleInstance>(battle.Instance);
            Assert.Equal(instance.Entry.BattleId,battle.BattleId);
            if (Openings.Count > 0)
            {
                Assert.NotSame(Tickets[^1],ticket);
                Assert.False(Session.Execution.CancelRequest(Tickets[^1]));
                Assert.False(Boards[^1].AcceptsCommands);
                var previous = new OrdinaryBattleRequest(Openings[^1].Entry.BattleId,["a"]) { Instance=Openings[^1] };
                Assert.Throws<InvalidOperationException>(() => Session.BattleService.BuildBattleState(previous));
            }
            Tickets.Add(ticket);
            Openings.Add(instance);
            int number = Openings.Count;
            var answer = answers.Length == 0 ? BattleOutcome.Win : answers[number-1];
            if (answer == BattleOutcome.Cancel) return new(answer);
            var request = new OrdinaryBattleRequest(battle.BattleId,[battle.BattleId=="east_map"?"b":"a"])
                { Instance=instance };
            var state = Session.BattleService.BuildBattleState(request);
            Boards.Add(state);
            AtBattle?.Invoke(number,state);
            return HoldAt == number ? new(Held.Task) : new(answer);
        }
    }

    private sealed class LadderRandom : IRandomService
    {
        public int Draws;
        public double NextDouble() => throw new InvalidOperationException("Unexpected random call");
        public int NextInt(int minInclusive,int maxExclusive)
        {
            Assert.Equal((0,3),(minInclusive,maxExclusive));
            Draws++;
            return 2;
        }
    }

    private static GameSession LadderSession(LadderHost host, string series = Ladder, string script = LadderStory,
        IRandomService? random = null, string extra = "")
    {
        var pack = LadderPack(series,script,extra);
        var repo = new JsonContentLoader().LoadFromMods([TableBase,pack]);
        var game = CreateContext(CreateTempProjectDataRoot(),"yard",ModType.Game);
        var manifest = game.Manifest with
        {
            Capabilities = [new("battle.modes","1.8"),new("story.flow","1.0"),new("state.scoped","1.0"),
                new("rules.windows","1.1")],
            States = [new("score","battle","int",JsonSerializer.SerializeToElement(0),"rule"),
                new("total","challenge","int",JsonSerializer.SerializeToElement(0),"rule")]
        };
        var caps = new ModLoadout(game with {Manifest=manifest},[]).Capabilities;
        var config = new GameConfig
        {
            EnemyRandomTalentIds=[], EnemyRandomTalentCrazy1Ids=[], EnemyRandomTalentCrazy2Ids=[],
            EnemyRandomTalentCrazy3Ids=[], OrdinaryBattleDropChance=0, BattleGoldDropChance=0
        };
        var session = host.Session = new GameSession(new GameState(),repo,host,config:config,
            randomService:random,capabilities:caps);
        session.PartyService.Join("a","ally_warrior");
        session.PartyService.Join("b","ally_mage");
        return session;
    }

    private static async Task<BattleResolvedEvent> FinishLadder(GameSession s)
    {
        var events = new List<StoryEvent>();
        await foreach (var e in s.StoryService.RunAsync("climb")) events.Add(e);
        Assert.Single(events.OfType<BattleStartedEvent>());
        Assert.Equal(StoryOutcome.Completed,Assert.Single(events.OfType<StoryEndedEvent>()).Outcome);
        Assert.True(s.Execution.CanSave);
        Assert.False(s.BattleService.InChallenge);
        Assert.Null(s.Execution.Pending);
        Assert.Throws<InvalidOperationException>(() => s.ModState.Read("yard:total"));
        return Assert.Single(events.OfType<BattleResolvedEvent>());
    }

    [Theory]
    [InlineData(3,3)]
    [InlineData(0,3)]
    [InlineData(1,1)]
    [InlineData(5,5)]
    public async Task Series_T22FirstWriteReplacesOnceAndWindowsExpire(int value,int expected)
    {
        var host = new LadderHost();
        var s = LadderSession(host);
        host.AtBattle = (n,_) =>
        {
            Assert.Equal(0,s.ModState.Read("yard:score").Number);
            Assert.Equal(n-1,s.ModState.Read("yard:total").Number);
            s.ModState.SetRule("yard:total",ExpressionValue.FromNumber(n));
            s.ModState.SetRule("yard:score",ExpressionValue.FromNumber(n==1?value:9));
        };
        var end = await FinishLadder(s);
        Assert.Equal(expected,host.Openings.Count);
        Assert.Equal(Enumerable.Range(0,expected).Reverse(),host.Tickets.Select(t=>t.Remaining!.Value));
        Assert.Equal(Enumerable.Range(1,expected),host.Openings.Select(o=>o.Stage));
        Assert.Single(host.Openings.Select(x=>x.ChallengeId).Distinct());
        Assert.All(host.Tickets,t=>Assert.Equal("Win",t.Result));
        Assert.All(host.Boards,b=>Assert.False(b.AcceptsCommands));
        Assert.Equal(101,s.State.Currency.Silver);
        var reference = Assert.IsType<BattleSettlementReference>(end.Settlement);
        Assert.Equal((host.Openings[0].ChallengeId,expected,"sixth"),(reference.ChallengeId,reference.Stage,reference.OptionId));
        Assert.Equal(reference.Key,s.State.Story.Variables["verdict_ref"].Text);
        Assert.Equal("win",s.State.Story.Variables["verdict"].Text);
    }

    [Fact]
    public async Task Series_T22OrdinaryEntryWithSuffixDoesNotRepeat()
    {
        var host = new LadderHost();
        var s = LadderSession(host, script: SingleBattleStory("plain3"), random: new LadderRandom());
        var end = await FinishLadder(s);
        Assert.Null(Assert.Single(host.Openings).SeriesPosition);
        Assert.Null(Assert.Single(host.Tickets).Remaining);
        Assert.Null(end.Settlement);
        Assert.Equal(101,s.State.Currency.Silver);
    }

    [Theory]
    [InlineData("win",101,3)]
    [InlineData("lose",11,2)]
    [InlineData("cancel",21,2)]
    [InlineData("timeout",11,2)]
    [InlineData("draw",11,2)]
    [InlineData("surrender",11,2)]
    public async Task Series_OnlyTerminalBranchPublishesReceipt(string verdict,int silver,int count)
    {
        var host = new LadderHost(BattleOutcome.Win,Enum.Parse<BattleOutcome>(verdict,true),BattleOutcome.Win);
        var s = LadderSession(host);
        var end = await FinishLadder(s);
        Assert.Equal(count,host.Tickets.Count);
        Assert.Equal(verdict,end.Outcome.ToString().ToLowerInvariant());
        Assert.Equal(verdict,s.State.Story.Variables["verdict"].Text);
        Assert.Equal(verdict=="cancel",end.Settlement==null);
        Assert.Equal(verdict=="cancel",s.State.Story.Variables["verdict_ref"].Text=="");
        Assert.Equal(silver,s.State.Currency.Silver);
        Assert.Equal(0,host.Tickets[^1].Remaining);
    }

    [Fact]
    public async Task Series_T575LossMayAdvanceAndOnlyLastResultReachesStory()
    {
        var host = new LadderHost(BattleOutcome.Lose,BattleOutcome.Win);
        var s = LadderSession(host,"""{"count":2,"stages":[{"entries":["six"],"lose":"next"}]}""");
        Assert.Equal(BattleOutcome.Win,(await FinishLadder(s)).Outcome);
        Assert.Equal(new[]{"Lose","Win"},host.Tickets.Select(t=>t.Result));
        Assert.Equal(101,s.State.Currency.Silver);
    }

    [Theory]
    [InlineData("east",0,"east_map","east")]
    [InlineData("",1,"yard_map","five")]
    public async Task Series_ExplicitSelectionOrOneDrawKeepsSixthOption(string selected,int draws,string map,string key)
    {
        var rng = new LadderRandom();
        var host = new LadderHost();
        var s = LadderSession(host,"""{"count":2,"stages":[{"entries":["east","east","five"]}]}""",
            LadderStory.Replace("battle_entry six","rounds = 5\npick = '"+selected+"'\nbattle_entry six\n  count rounds\n  select pick"),rng);
        var end = await FinishLadder(s);
        Assert.Equal(draws,rng.Draws);
        Assert.Equal(5,host.Openings.Count);
        Assert.All(host.Openings,x=>Assert.Equal(("six","sixth",map,key),
            (x.Entry.Id,x.Entry.OptionId,x.Entry.BattleId,x.SeriesPosition!.SourceEntryId)));
        Assert.Equal(("sixth",key,map),(end.Settlement!.OptionId,end.Settlement.SourceEntryId,end.Settlement.BattleId));
    }

    [Theory]
    [InlineData(1,"1,2,1,2",11)]
    [InlineData(2,"1,2,1,2,1,2,3",101)]
    public async Task Series_RollbackHasGlobalBudgetAndDoesNotRedraw(int retries,string slots,int silver)
    {
        var host = new LadderHost(BattleOutcome.Win,BattleOutcome.Lose,BattleOutcome.Win,
            BattleOutcome.Lose,BattleOutcome.Win,BattleOutcome.Win,BattleOutcome.Win);
        var rng = new LadderRandom();
        var s = LadderSession(host,"""
            {"retries":N,"stages":[{"entries":["six","six","five"]},{"entries":["east"],"lose":"previous"},
             {"entries":["six"]}]}
            """.Replace("N",retries.ToString()),random:rng);
        await FinishLadder(s);
        Assert.Equal(slots,string.Join(",",host.Openings.Select(x=>x.SeriesPosition!.Slot)));
        Assert.Equal(1,rng.Draws);
        Assert.Equal(silver,s.State.Currency.Silver);
        Assert.Equal(retries+1,host.Openings.Last(o=>o.SeriesPosition!.Slot==1).SeriesPosition!.Attempt);
    }

    [Theory]
    [InlineData(0,3,101)]
    [InlineData(1,1,21)]
    [InlineData(2,2,21)]
    public async Task Series_RetryOrLeaveBetweenStages(int stop,int count,int silver)
    {
        var host = new LadderHost(BattleOutcome.Lose,BattleOutcome.Win,BattleOutcome.Win) { StopAt=stop };
        var s = LadderSession(host,"""{"retries":1,"count":2,"confirm":true,"stages":[{"entries":["six"],"lose":"retry"}]}""");
        var end = await FinishLadder(s);
        Assert.Equal(silver,s.State.Currency.Silver);
        Assert.Equal(count,host.Tickets.Count);
        Assert.Equal(stop==0?2:stop,host.Prompts.Count);
        Assert.Equal(stop!=0,end.Settlement==null);
        if (stop==0) Assert.Equal(new[]{2,1,0},host.Tickets.Select(x=>x.Remaining!.Value));
    }

    [Fact]
    public async Task Series_ActualSurrenderStopsEvenWithRetryAndLegacyLoss()
    {
        var host = new LadderHost(BattleOutcome.Lose);
        var s = LadderSession(host,"""{"count":2,"retries":1,"stages":[{"entries":["six"],"lose":"retry"}]}""",
            LadderStory.Replace("- lose","- surrender\n  change_silver(30)\n- lose"));
        host.AtBattle = (_,board) =>
        {
            new BattleEngine().StartBattle(board);
            Assert.True(board.TrySurrender());
            Assert.False(board.TrySurrender());
            var request = new OrdinaryBattleRequest("yard_map",["a"]) { Instance=board.RuleSettings.Instance };
            Assert.Throws<InvalidOperationException>(()=>s.BattleService.PreviewVictorySettlement(board,request));
        };
        Assert.Equal(BattleOutcome.Surrender,(await FinishLadder(s)).Outcome);
        Assert.Single(host.Tickets);
        Assert.Equal(31,s.State.Currency.Silver);
    }

    [Fact]
    public async Task Series_StaleTicketCannotAdvanceNextRound()
    {
        var host = new LadderHost { HoldAt=1 };
        var s = LadderSession(host);
        var execution = FinishLadder(s);
        var old = Assert.Single(host.Tickets);
        var first = host.Held;
        host.Held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        host.HoldAt=2;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.AtBattle = (_,_)=>ready.TrySetResult();
        first.SetResult(BattleOutcome.Win);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(s.Execution.CancelRequest(old));
        Assert.False(first.TrySetResult(BattleOutcome.Win));
        Assert.Equal(2,host.Tickets.Count);
        Assert.Same(host.Tickets[1],s.Execution.Pending);
        host.Held.SetResult(BattleOutcome.Win);
        await execution.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(3,host.Openings.Count);
        Assert.Equal(101,s.State.Currency.Silver);
    }

    [Theory]
    [InlineData("replace")]
    [InlineData("end")]
    [InlineData("menu")]
    public async Task Series_InvalidationDuringBattleOrPromptNeverResumes(string kind)
    {
        var host = new LadderHost { HoldAt=kind=="menu"?0:2 };
        if (kind=="menu") host.HeldMenu = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var s = LadderSession(host,Ladder.Replace("\"count\":3","\"count\":3,\"confirm\":"+(kind=="menu"?"true":"false")));
        var execution = s.StoryService.ExecuteAsync("climb");
        var old = Assert.IsType<StoryRequestTicket>(s.Execution.Pending);
        if (kind=="end") s.Execution.End(StoryOutcome.MainMenu);
        else s.ReplaceState(new GameState());
        Assert.Equal(kind=="end"?StoryOutcome.MainMenu:StoryOutcome.StateReplaced,
            await execution.WaitAsync(TimeSpan.FromSeconds(5)));
        host.Held.TrySetResult(BattleOutcome.Win);
        host.HeldMenu?.TrySetResult(0);
        Assert.False(s.Execution.CancelRequest(old));
        Assert.Equal(kind=="menu"?1:2,host.Tickets.Count);
        Assert.Null(s.Execution.Pending);
        Assert.False(s.BattleService.InChallenge);
        Assert.False(s.State.Story.Variables.ContainsKey("verdict"));
        Assert.Equal(0,s.State.Currency.Silver);
    }

    [Theory]
    [InlineData("1.7",false,false)]
    [InlineData("1.8",true,false)]
    [InlineData("1.8",false,true)]
    public void Series_RequiresExplicitVersion(string version,bool optional,bool expected)
    {
        var manifest = CreateContext(CreateTempProjectDataRoot(),"yard",ModType.Game).Manifest with
            { Capabilities=[new("battle.modes",version,optional)] };
        Assert.Equal(expected,ModCapabilities.RequestsSeries(manifest));
    }

    [Fact]
    public void Series_DeclaringAndCallingPackagesRequirePermission()
    {
        var loader = new JsonContentLoader();
        var pack = LadderPack(Ladder);
        Assert.Contains("1.8",Assert.Throws<ContentLoadException>(() =>
            loader.LoadFromMods([TableBase,pack with { EnableSeries=false }])).Message);
        var dir = CreateSparseAddonDirectory();
        WriteStory(dir,"other.story",LadderStory);
        var reader = new ModContentInput("other",dir,false)
            {EnableBattleModes=true,EnableDeployment=true,EnableStoryFlow=true};
        Assert.Contains("1.8",Assert.Throws<InvalidOperationException>(() =>
            loader.LoadFromMods([TableBase,pack,reader])).Message);
        loader.LoadFromMods([TableBase,pack,reader with {EnableSeries=true}]);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"stages":[]}""")]
    [InlineData("""{"stages":[null]}""")]
    [InlineData("""{"stages":[{"entries":[]}]}""")]
    [InlineData("""{"stages":[{"entries":["missing"]}]}""")]
    [InlineData("""{"stages":[{"entries":["five"],"win":"retry"}],"retries":2}""")]
    [InlineData("""{"stages":[{"entries":["six"],"lose":"retry"}]}""")]
    [InlineData("""{"stages":[{"entries":["six"],"lose":"previous"}],"retries":1}""")]
    [InlineData("""{"count":0,"stages":[{"entries":["six"]}]}""")]
    [InlineData("""{"count":129,"stages":[{"entries":["six"]}]}""")]
    [InlineData("""{"retries":17,"stages":[{"entries":["six"]}]}""")]
    [InlineData("""{"count":3,"stages":[{"entries":["six"]},{"entries":["five"]}]}""")]
    [InlineData("""{"firstCountField":"yard:readonly","stages":[{"entries":["six"]}]}""")]
    [InlineData("""{"firstCountField":"yard:action","stages":[{"entries":["six"]}]}""")]
    [InlineData("""{"firstCountField":"other:score","stages":[{"entries":["six"]}]}""")]
    public void Series_InvalidScheduleRefusedAtAssembly(string spec) =>
        Assert.Throws<ContentLoadException>(()=>new JsonContentLoader().LoadFromMods([TableBase,LadderPack(spec)]));

    [Theory]
    [InlineData("  count 0\n")]
    [InlineData("  select 'other'\n")]
    [InlineData("  count 2.5\n")]
    public void Series_LiteralArgumentsValidatedAtAssembly(string arg) =>
        Assert.Throws<InvalidOperationException>(()=>new JsonContentLoader().LoadFromMods([TableBase,
            LadderPack(Ladder,LadderStory.Replace("  result",arg+"  result"))]));

    [Theory]
    [InlineData("  count n","n = 0")]
    [InlineData("  select pick","pick = 'outside'")]
    [InlineData("  count n","n = 129")]
    [InlineData("  count n","n = 1.5")]
    [InlineData("  count 1","verdict_ref = 1")]
    public async Task Series_InvalidDynamicInputsCannotOpenBattle(string option,string prepare)
    {
        var host = new LadderHost();
        var s = LadderSession(host,script:LadderStory.Replace("battle_entry six",
            prepare+"\nbattle_entry six\n"+option));
        await Assert.ThrowsAnyAsync<Exception>(()=>s.StoryService.ExecuteAsync("climb"));
        Assert.Empty(host.Openings);
        Assert.False(s.BattleService.InChallenge);
        Assert.Null(s.Execution.Pending);
    }

    [Theory]
    [InlineData("retry",101,2)]
    [InlineData("leave",21,1)]
    [InlineData("draft",21,2)]
    [InlineData("off",21,1)]
    [InlineData("exhaust",11,2)]
    public async Task Series_DefeatCarryoverOnlyRestoresAnActualRetry(string mode,int silver,int openings)
    {
        var host = new LadderHost(BattleOutcome.Lose,mode switch {
            "draft"=>BattleOutcome.Cancel, "exhaust"=>BattleOutcome.Lose, _=>BattleOutcome.Win })
            { StopAt=mode=="leave"?1:0 };
        var plan = """
            {"retries":1,"confirm":true,"restoreOnRetry":true,"stages":[{"entries":["solo"],"lose":"retry"}]}
            """;
        var s = LadderSession(host,mode=="off"?plan.Replace("\"restoreOnRetry\":true","\"restoreOnRetry\":false"):plan,
            extra:""",{"id":"solo","mode":"base","battle":"yard_map","parameters":{"deployment":{"required":["a"]}}}""");
        var member=s.State.Party.GetMember("a");
        member.ApplyBattleCarryover(18,2,1);
        var other=s.State.Party.GetMember("b");
        other.ApplyBattleCarryover(0,0,0);
        host.AtBattle = (n,board) =>
        {
            var player = board.Units.Single(u=>u.Team==1);
            Assert.Equal(18,player.Hp);
            if (n==2)
            {
                Assert.Equal(0,member.CurrentHp);
                Assert.Equal(0,player.Mp);
            }
            if (n==1 || mode=="exhaust")
            {
                player.TakeDamage(player.Hp);
                player.SpendMp(player.Mp);
            }
            s.BattleService.ApplyPlayerBattleCarryover(board);
        };
        await FinishLadder(s);
        Assert.Equal(openings,host.Openings.Count);
        Assert.Equal(silver,s.State.Currency.Silver);
        Assert.Equal(mode=="retry"?18:0,member.CurrentHp);
        Assert.Equal(0,other.CurrentHp);
    }

    [Theory]
    [InlineData("timeout",30)]
    [InlineData("draw",40)]
    public async Task Series_ObjectiveOverridesLegacyWin(string outcome,int silver)
    {
        var host = new LadderHost(BattleOutcome.Win);
        var s = LadderSession(host,"""{"count":3,"stages":[{"entries":["clock"]}]}""",
            LadderStory.Replace("- lose","- timeout\n  change_silver(29)\n- draw\n  change_silver(39)\n- lose"),
            extra:"""
                ,{"id":"clock","mode":"base","battle":"yard_map","parameters":{"objectives":{"rules":[
                    {"id":"time","result":"OUTCOME","at":"tick","all":[{"kind":"ticks","value":1}]}]}}}
                """.Replace("OUTCOME",outcome));
        host.AtBattle = (_,board) =>
        {
            var engine=new BattleEngine();
            engine.StartBattle(board);
            engine.AdvanceUntilNextAction(board);
            Assert.NotNull(board.Decision);
        };
        var final = await FinishLadder(s);
        Assert.Single(host.Tickets);
        Assert.Equal(outcome,final.Outcome.ToString().ToLowerInvariant());
        Assert.Equal(silver,s.State.Currency.Silver);
    }

    [Fact]
    public async Task Series_ClosingConfirmationExitsWithoutNextDraw()
    {
        var host = new LadderHost { HeldMenu=new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var rng = new LadderRandom();
        var s = LadderSession(host,"""{"confirm":true,"stages":[{"entries":["six"]},{"entries":["six","five","five"]}]}""",
            random:rng);
        var task = FinishLadder(s);
        Assert.True(s.Execution.CancelRequest(Assert.Single(host.Prompts)));
        var final = await task.WaitAsync(TimeSpan.FromSeconds(5));
        host.HeldMenu.SetResult(0);
        Assert.Equal(BattleOutcome.Cancel,final.Outcome);
        Assert.Equal(0,rng.Draws);
        Assert.Single(host.Tickets);
        Assert.Equal(21,s.State.Currency.Silver);
    }

    [Fact]
    public void Series_NestedScheduleRefused()
    {
        var pack = LadderPack("""{"stages":[{"entries":["nested"]}]}""",
            extra:""",{"id":"nested","mode":"base","battle":"yard_map","series":{"stages":[{"entries":["six"]}]}}""");
        Assert.Contains("嵌套",Assert.Throws<ContentLoadException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase,pack])).Message);
    }

    [Theory]
    [InlineData("win")]
    [InlineData("lose")]
    [InlineData("cancel")]
    public void Series_ScriptRequiresExplicitContinuation(string branch)
    {
        var script = LadderStory[..LadderStory.IndexOf("- win",StringComparison.Ordinal)] +
            string.Join("\n",new[]{"win","lose","cancel"}.Where(b=>b!=branch).Select(b=>"- "+b+"\n  change_silver(1)"));
        Assert.Contains("win",Assert.Throws<InvalidOperationException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase,LadderPack(Ladder,script)])).Message);
    }
}
