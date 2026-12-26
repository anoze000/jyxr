using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Serialization;
using Game.Core.Story;
using Game.Expressions;
using BattleOutcome = Game.Core.Story.BattleOutcome;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string Trek = """
        {"count":3,"firstCountField":"yard:score","retries":1,"restoreOnRetry":true,
         "carry":{"hp":true,"mp":true,"rage":true,"buffs":true,"limits":true,
                  "uses":true,"cooldowns":true,"roster":true,"pauseAfter":[1]},
         "stages":[{"entries":["six","six","five"],"lose":"retry"}]}
        """;

    private sealed class TrekHost(params int[] choices) : IRuntimeHost
    {
        internal GameSession Session = null!;
        internal readonly List<BattleInstance> Openings = [];
        internal readonly Queue<int> Choices = new(choices);
        internal readonly Queue<BattleOutcome> Answers = new();
        internal Action<int,BattleUnit>? Visit;
        internal Action<BattleState>? OnBoard;
        internal TaskCompletionSource<int>? Wait;
        internal readonly List<string> Menus = [];
        internal readonly List<string> Notices = [];
        internal string Member = "a";

        public ValueTask DialogueAsync(DialogueContext line, CancellationToken token)
        {
            Notices.Add(line.Text);
            return ValueTask.CompletedTask;
        }

        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken token)
        {
            Assert.False(Session.Execution.CanSave);
            Menus.Add(Session.Execution.Pending!.Owner);
            return Wait == null ? new(Choices.Dequeue()) : new(Wait.Task);
        }

        public ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken token)
        {
            var instance = Assert.IsType<BattleInstance>(battle.Instance);
            Assert.False(Session.Execution.CanSave);
            Assert.Null(Session.State.PendingChallenge);
            Openings.Add(instance);
            var request = new OrdinaryBattleRequest(battle.BattleId,[Member]) { Instance=instance };
            var board = Session.BattleService.BuildBattleState(request);
            Assert.Throws<InvalidOperationException>(() => Session.BattleService.BuildBattleState(request));
            OnBoard?.Invoke(board);
            Visit?.Invoke(Openings.Count, board.Units.Single(u=>u.Team==1));
            Session.BattleService.ApplyPlayerBattleCarryover(board);
            return new(Answers.TryDequeue(out var outcome) ? outcome : BattleOutcome.Win);
        }
    }

    private static GameSession TrekSession(TrekHost host, string series = Trek, string script = LadderStory,
        IRandomService? random = null, string extra = "", bool statistics = false)
    {
        var pack = LadderPack(series,script,extra,statistics) with { EnableCarry = true, EnableStatistics = statistics };
        var repo = new JsonContentLoader().LoadFromMods([TableBase,pack]);
        var game = CreateContext(CreateTempProjectDataRoot(),"yard",ModType.Game);
        var manifest = game.Manifest with
        {
            Capabilities = [new("battle.modes",statistics ? "1.10" : "1.9"),new("story.flow","1.0"),new("state.scoped","1.0"),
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
            randomService:random ?? new LadderRandom(),capabilities:caps);
        session.PartyService.Join("a","ally_warrior");
        session.PartyService.Join("b","ally_mage");
        return session;
    }

    private static async Task<SaveGame> PauseTrek(GameSession s)
    {
        var events = new List<StoryEvent>();
        await foreach (var e in s.StoryService.RunAsync("climb")) events.Add(e);
        Assert.Empty(events.OfType<BattleResolvedEvent>());
        Assert.True(s.Execution.CanSave);
        Assert.False(s.BattleService.InChallenge);
        Assert.False(s.State.Story.Variables.ContainsKey("verdict"));
        Assert.Equal(0,s.State.Currency.Silver);
        Assert.Throws<InvalidOperationException>(()=>s.ModState.Read("yard:total"));
        var json = JsonSerializer.Serialize(s.SaveGameService.CreateSave(),GameJson.Default);
        var save = JsonSerializer.Deserialize<SaveGame>(json,GameJson.Default)!;
        Assert.NotNull(save.Challenge);
        return save;
    }

    [Theory]
    [InlineData(true,true)]
    [InlineData(true,false)]
    [InlineData(false,true)]
    [InlineData(false,false)]
    public async Task Carry_DeclarationControlsLiveAndReloadedUnits(bool carry, bool reload)
    {
        var h = reload ? new TrekHost(2,0) : new TrekHost(0);
        var rng = new LadderRandom();
        var s = TrekSession(h,carry ? Trek : Trek.Replace(":true",":false"),random:rng);
        h.Visit = (n,u) =>
        {
            var skill = u.Character.ExternalSkills.First();
            if (n==1)
            {
                u.TakeDamage(u.Hp-17);
                u.SpendMp(u.Mp);
                u.SetRage(7);
                u.AddItemCooldown(4);
                skill.CurrentCooldown=3;
                u.RecordAbilityUsage("shared");
                u.TryApplyBuff(new(s.ContentRepository.GetBuff("burning"),2,3,u.Id,0));
                s.ModState.SetRule("yard:total",ExpressionValue.FromNumber(71));
                s.ModState.SetRule("yard:score",ExpressionValue.FromNumber(3));
            }
            else
            {
                Assert.Equal(carry ? 17 : u.MaxHp,u.Hp);
                Assert.Equal(carry ? 0 : u.MaxMp,u.Mp);
                Assert.Equal(carry ? BattleUnit.MaxRage : 0,u.Rage);
                Assert.Equal(carry ? 4 : 0,u.ItemCooldown);
                Assert.Equal(carry ? 3 : 0,skill.CurrentCooldown);
                Assert.Equal(carry ? 1 : 0,u.GetAbilityUsageCount("shared"));
                Assert.Equal(carry ? 1 : 0,u.ActiveBuffs.Count);
                if (carry) Assert.Equal((2,3,u.Id),(u.ActiveBuffs[0].Level,u.ActiveBuffs[0].RemainingTurns,u.ActiveBuffs[0].SourceUnitId));
                Assert.Equal(71,s.ModState.Read("yard:total").Number);
                Assert.Equal(0,s.ModState.Read("yard:score").Number);
                s.ModState.SetRule("yard:score",ExpressionValue.FromNumber(1));
            }
        };
        if (reload)
        {
            var slot = await PauseTrek(s);
            s.SaveGameService.LoadSave(slot);
            slot.Challenge!.History[0]=new("bad",BattleOutcome.Cancel);
        }
        var result = await FinishLadder(s);
        Assert.Equal(1,rng.Draws);
        Assert.Equal([1,2,3],h.Openings.Select(x=>x.Stage));
        Assert.All(h.Openings,x=>{
            Assert.Equal(h.Openings[0].ChallengeId,x.ChallengeId);
            Assert.Equal("five",x.SeriesPosition!.SourceEntryId);
            Assert.Equal("sixth",x.Entry.OptionId);
        });
        Assert.Equal(h.Openings[0].ChallengeId,result.Settlement!.ChallengeId);
        Assert.Equal(3,result.Settlement.Stage);
        Assert.Equal(101,s.State.Currency.Silver);
        Assert.Equal(0,s.State.Party.GetMember("a").ExternalSkills.First().CurrentCooldown);
        Assert.DoesNotContain("\"Challenge\":",JsonSerializer.Serialize(s.SaveGameService.CreateSave(),GameJson.Default));
    }

    [Theory]
    [InlineData("retry")]
    [InlineData("exhaust")]
    [InlineData("down")]
    public async Task Carry_KnockoutAndRetryBudgetsSurviveLoad(string mode)
    {
        var h=new TrekHost(2,0,0);
        var s=TrekSession(h,mode=="down"?Trek.Replace("\"restoreOnRetry\":true","\"restoreOnRetry\":false"):Trek);
        s.State.Party.GetMember("a").ApplyBattleCarryover(19,3,0);
        h.Answers.Enqueue(BattleOutcome.Lose);
        if (mode=="exhaust") h.Answers.Enqueue(BattleOutcome.Lose);
        h.Visit=(n,u)=>{
            if (n==1) u.TakeDamage(u.Hp);
            else Assert.Equal(19,u.Hp);
        };
        s.SaveGameService.LoadSave(await PauseTrek(s));
        var final=await FinishLadder(s);
        Assert.Equal(mode=="down"?BattleOutcome.Cancel:mode=="exhaust"?BattleOutcome.Lose:BattleOutcome.Win,final.Outcome);
        Assert.Equal(mode=="down"?1:mode=="exhaust"?2:4,h.Openings.Count);
        if (mode!="down") Assert.Equal(new BattleSeriesPosition(1,3,2,"five"),h.Openings[1].SeriesPosition);
        else Assert.Single(h.Notices);
        Assert.Null(s.State.PendingChallenge);
    }

    [Fact]
    public async Task Carry_LaterThenAbandonAndRestartDoesNotLeak()
    {
        var h=new TrekHost(2,2,1,0);
        var s=TrekSession(h);
        h.Visit=(_,u)=>u.RecordAbilityUsage("old");
        var slot=await PauseTrek(s);
        var next=await PauseTrek(s);
        Assert.Equal(slot.Challenge!.ChallengeId,next.Challenge!.ChallengeId);
        Assert.Equal(BattleOutcome.Cancel,(await FinishLadder(s)).Outcome);
        Assert.Null(s.State.PendingChallenge);
        Assert.Single(h.Openings);
        Assert.Equal(21,s.State.Currency.Silver);
        h.Visit=(_,u)=>Assert.Equal(0,u.GetAbilityUsageCount("old"));
        var finished=await FinishLadder(s);
        Assert.NotEqual(slot.Challenge.ChallengeId,finished.Settlement!.ChallengeId);
        Assert.Equal(1,h.Openings[1].Stage);
    }

    [Fact]
    public async Task Carry_BacktrackUsesOriginalDrawAndAttemptAfterSecondPause()
    {
        var h=new TrekHost(2,0,2,0,0);
        var s=TrekSession(h,"""
            {"carry":{"pauseAfter":[1,2]},"retries":1,
             "stages":[{"entries":["five"]},{"entries":["six"],"lose":"previous"}]}
            """);
        h.Answers.Enqueue(BattleOutcome.Win);
        h.Answers.Enqueue(BattleOutcome.Lose);
        s.SaveGameService.LoadSave(await PauseTrek(s));
        s.SaveGameService.LoadSave(await PauseTrek(s));
        await FinishLadder(s);
        Assert.Equal([1,2,1,2],h.Openings.Select(o=>o.SeriesPosition!.Slot));
        Assert.Equal([1,1,2,2],h.Openings.Select(o=>o.SeriesPosition!.Attempt));
        Assert.Equal([1,2,3,4],h.Openings.Select(o=>o.Stage));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Carry_RosterCannotOverrideNewField(bool locked)
    {
        var h=new TrekHost();
        var s=TrekSession(h,"""
            {"carry":{"roster":LOCK},"stages":[{"entries":["six"]},{"entries":["east"]}]}
            """.Replace("LOCK",locked?"true":"false"));
        h.Visit=(n,u)=>h.Member="b";
        Assert.Equal(locked?BattleOutcome.Cancel:BattleOutcome.Win,(await FinishLadder(s)).Outcome);
        Assert.Equal(locked?1:2,h.Openings.Count);
    }

    [Theory]
    [InlineData("id")]
    [InlineData("option")]
    [InlineData("schedule")]
    [InlineData("version")]
    [InlineData("entry")]
    [InlineData("total")]
    [InlineData("source")]
    [InlineData("terminal")]
    [InlineData("reroll")]
    [InlineData("budget")]
    [InlineData("member")]
    [InlineData("roster")]
    [InlineData("dup")]
    [InlineData("clock")]
    [InlineData("sourceActor")]
    [InlineData("unknown")]
    [InlineData("negative")]
    [InlineData("uses")]
    [InlineData("scope")]
    [InlineData("field")]
    [InlineData("retry")]
    public async Task Carry_BadCheckpointRejectedBeforeReplacingState(string issue)
    {
        var h=new TrekHost(2);
        var s=TrekSession(h);
        var slot=await PauseTrek(s);
        var old=s.State;
        var p=slot.Challenge!;
        var actor=p.Members[0];
        var buff=new SeriesBuff("burning","a",1,1,1,false);
        SeriesCheckpoint With(SeriesMember m)=>p with {Members=[m]};
        var bad=issue switch
        {
            "id"=>p with {ChallengeId=Guid.Empty},
            "option"=>p with {OptionId="fifth"},
            "schedule"=>p with {Schedule="old"},
            "version"=>p with {Version=2},
            "entry"=>p with {EntryId="five"},
            "total"=>p with {Total=1},
            "source"=>p with {History=[new("east",BattleOutcome.Win)]},
            "terminal"=>p with {History=[new("six",BattleOutcome.Cancel)]},
            "reroll"=>p with {History=[new("six",BattleOutcome.Lose),new("five",BattleOutcome.Win)]},
            "budget"=>p with {History=[new("six",BattleOutcome.Lose),new("six",BattleOutcome.Lose)]},
            "member"=>With(actor with {Definition="ally_mage"}),
            "roster"=>p with {LastRoster=["b"]},
            "dup"=>p with {Members=[actor,actor]},
            "clock"=>With(actor with {Buffs=[buff with {Ticks=0}]}),
            "sourceActor"=>With(actor with {Buffs=[buff with {Source="other"}]}),
            "unknown"=>With(actor with {Buffs=[buff with {Id="no-buff"}]}),
            "negative"=>With(actor with {Hp=-1}),
            "uses"=>With(actor with {Uses=new() {["once"]=-1}}),
            "scope" or "field"=>p with {Fields=[new(issue=="scope"?"yard:score":"yard:absent",
                "challenge",1,"int",JsonSerializer.SerializeToElement(1))]},
            _=>p with { RetryHp=new() {["a"]=55} }
        };
        Assert.Throws<InvalidDataException>(()=>s.SaveGameService.LoadSave(slot with {Challenge=bad}));
        Assert.Same(old,s.State);
        Assert.Equal("five",s.State.PendingChallenge!.History[0].Source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Carry_LateMenuCannotWriteIntoAnotherSlot(bool resume)
    {
        var h=new TrekHost(2);
        var s=TrekSession(h);
        if (resume) await PauseTrek(s);
        h.Wait=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var run=s.StoryService.ExecuteAsync("climb");
        var old=Assert.IsType<StoryRequestTicket>(s.Execution.Pending);
        Assert.Equal(resume?"battle_resume":"battle_continue",old.Owner);
        s.ReplaceState(new());
        Assert.Equal(StoryOutcome.StateReplaced,await run.WaitAsync(TimeSpan.FromSeconds(5)));
        h.Wait.TrySetResult(resume?0:2);
        Assert.False(s.Execution.CancelRequest(old));
        Assert.Null(s.State.PendingChallenge);
        Assert.False(s.BattleService.InChallenge);
    }

    [Theory]
    [InlineData("[0]")]
    [InlineData("[1,1]")]
    [InlineData("[129]")]
    [InlineData("[3]")]
    public void Carry_RejectsBadPauseNodes(string nodes)
    {
        var pack=LadderPack("""{"carry":{"pauseAfter":NODES},"stages":[{"entries":["six"]},{"entries":["five"]}]}"""
            .Replace("NODES",nodes)) with {EnableCarry=true};
        Assert.Throws<ContentLoadException>(()=>new JsonContentLoader().LoadFromMods([TableBase,pack]));
    }

    [Fact]
    public async Task Carry_RestoresClockAndTemporaryLimitsExactlyOnce()
    {
        var h=new TrekHost(2,0);
        var s=TrekSession(h);
        int hp=0,mp=0;
        h.Visit=(_,u)=>{ hp=u.MaxHp; mp=u.MaxMp; };
        var slot=await PauseTrek(s);
        var p=slot.Challenge!;
        p.Members[0]=p.Members[0] with
        {
            HpLimit=13, MpLimit=5, Hp=hp+13, Mp=mp+5,
            Buffs=[new("burning","a",1,3,13,false)]
        };
        s.SaveGameService.LoadSave(slot);
        h.Visit=(_,u)=>{
            Assert.Equal((hp+13,mp+5),(u.MaxHp,u.MaxMp));
            Assert.Equal((hp+13,mp+5),(u.Hp,u.Mp));
            var b=Assert.Single(u.ActiveBuffs);
            Assert.Equal((13,3,u.Id),(b.TicksUntilRound,b.RemainingTurns,b.SourceUnitId));
        };
        await FinishLadder(s);
        Assert.Equal(hp,s.State.Party.GetMember("a").CurrentHp);
    }

    [Fact]
    public async Task Carry_InterruptedResumeRollsBackToLastCheckpoint()
    {
        var h=new TrekHost(2,0,0);
        var s=TrekSession(h);
        var slot=await PauseTrek(s);
        h.Visit=(_,_)=>throw new InvalidOperationException("interrupted");
        await Assert.ThrowsAnyAsync<Exception>(async ()=>await s.StoryService.ExecuteAsync("climb"));
        Assert.True(s.Execution.CanSave);
        Assert.Equal(slot.Challenge!.ChallengeId,s.State.PendingChallenge!.ChallengeId);
        h.Visit=null;
        var final=await FinishLadder(s);
        Assert.Equal(3,final.Settlement!.Stage);
        Assert.Equal([1,2,2,3],h.Openings.Select(o=>o.Stage));
        Assert.Equal(101,s.State.Currency.Silver);
    }

    [Fact]
    public async Task Carry_DoesNotCarryEnemyBuffOrChargeAnotherMember()
    {
        var h=new TrekHost(2,0);
        var s=TrekSession(h,Trek.Replace("\"roster\":true","\"roster\":false"));
        h.Visit=(n,u)=>{
            if (n==1)
            {
                u.TryApplyBuff(new(s.ContentRepository.GetBuff("burning"),1,2,"participant_1_enemy_brute",0));
                u.RecordAbilityUsage("limit");
                h.Member="b";
            }
            else
            {
                Assert.Empty(u.ActiveBuffs);
                Assert.Equal(n==2?0:1,u.GetAbilityUsageCount("limit"));
                h.Member="a";
            }
        };
        s.SaveGameService.LoadSave(await PauseTrek(s));
        await FinishLadder(s);
    }

    [Fact]
    public async Task Carry_RestoreRequiresAllowedBoundary()
    {
        var h=new TrekHost(2);
        var s=TrekSession(h);
        var slot=await PauseTrek(s);
        var p=slot.Challenge!;
        var invalid=p with { History=[p.History[0],p.History[0]] };
        Assert.Throws<InvalidDataException>(()=>s.SaveGameService.LoadSave(slot with {Challenge=invalid}));
    }

    [Fact]
    public void Carry_RequiresOwnDeclarationOnBothSides()
    {
        var loader=new JsonContentLoader();
        var pack=LadderPack(Trek);
        Assert.Contains("1.9",Assert.Throws<ContentLoadException>(()=>loader.LoadFromMods([TableBase,pack])).Message);
        var dir=CreateSparseAddonDirectory();
        WriteStory(dir,"other.story",LadderStory);
        var reader=new ModContentInput("other",dir,false)
            { EnableBattleModes=true, EnableSeries=true, EnableDeployment=true, EnableStoryFlow=true };
        Assert.Contains("1.9",Assert.Throws<InvalidOperationException>(()=>
            loader.LoadFromMods([TableBase,pack with { EnableCarry=true },reader])).Message);
    }
}
