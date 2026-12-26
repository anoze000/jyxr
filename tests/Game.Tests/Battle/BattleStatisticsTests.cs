using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Story;
using Game.Expressions;
using BattleOutcome = Game.Core.Story.BattleOutcome;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    private static BattleState ScoreField(params BattleUnit[] units)
    {
        var entry = new BattleEntry("north", "test", "yard", "sixth",
            new(null, false, null, new Dictionary<string, ExpressionValue>())) { Statistics = new() };
        return new(new BattleGrid(8,6), units, new()
        {
            EnableDefeatRules = true, EnableGuardRules = true, Instance = new(Guid.NewGuid(),1,entry)
        });
    }

    [Theory]
    [InlineData(30,40,30,1)]
    [InlineData(40,40,40,1)]
    [InlineData(80,40,40,0)]
    [InlineData(1,100,1,1)]
    public void Stats_DamageDoesNotCreditCapOrOverkill(int hp, int cap, int actual, int kills)
    {
        var actor = StageCaster([Direct(100) with { Cap=cap }]);
        var victim = CreateUnit("other",2,new(1,1),hp:hp);
        var state = ScoreField(actor,victim);
        var before = state.ReadStatistics()!;
        StrikeStages(FeeEngine(),state,actor,victim);
        var result = state.ReadStatistics()!;
        var row = result.Rank().Best!;
        Assert.Empty(before.Events);
        Assert.Equal((100L,(long)actual,kills),(row.Requested,row.Damage,row.Kills));
        var e = Assert.Single(result.Events.Where(e=>e.Origin!=null));
        Assert.Equal((cap,actual,"actor","other","echo"),(e.Incoming,e.Actual,e.Source,e.Target,e.Cast!.SelectionKey));
        Assert.Equal(row.Damage,result.Rank().Rows.Single(x=>x.Participant.Unit=="other").Taken);
        Assert.Equal(result.Events.Length,state.ReadStatistics()!.Events.Length);
    }

    [Theory]
    [InlineData(true,true)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(false,false)]
    public void Stats_SecondaryRecipientsNeverDuplicateRequest(bool include,bool share)
    {
        var move = new RouteDamageEffect(new NearbyAlliesBattleUnitSelectorDefinition(1,false),
            share?"share":"transfer", Rate:share?1:0.5, IncludeInAttack:include);
        var a = StageCaster([Direct(100)]);
        var b = CreateUnit("b",2,new(1,1),talents:[EventTalent("link",Settle(move))]);
        var c = CreateUnit("c",2,new(2,1),hp:30);
        var state = ScoreField(a,b,c);
        StrikeStages(FeeEngine(),state,a,b);
        var stats = state.ReadStatistics()!;
        var row = stats.Rank().Best!;
        Assert.Equal((100L,80L,1),(row.Requested,row.Damage,row.Kills));
        Assert.Equal(80,stats.Rank().Rows.Sum(x=>x.Taken));
        var loss = Assert.Single(stats.Events,e=>e.Kill);
        Assert.Equal(("actor","c",30),(loss.Source,loss.Target,loss.Actual));
        Assert.Equal(share?BattleDamageOrigin.Share:BattleDamageOrigin.Transfer, loss.Origin);
    }

    [Theory]
    [InlineData(10,10)]
    [InlineData(50,10)]
    [InlineData(500,10)]
    public void Stats_OverflowIsNotHealing(int request,int actual)
    {
        var rule = new ResourceFlowEffect("hp",new("fixed",request));
        var actor = StageCaster([Direct(50)],talents:[EventTalent("drink",Settle(rule))]);
        actor.RestoreHp(790);
        var victim = CreateUnit("other",2,new(1,1));
        var field = ScoreField(actor,victim);
        StrikeStages(FeeEngine(),field,actor,victim);
        var stats = field.ReadStatistics()!;
        var row = stats.Rank().Best!;
        Assert.Equal(((long)request,(long)actual),(row.HealingRequested,row.Healing));
        var noSelf = stats with { Policy = stats.Policy with { SelfHealing=false } };
        Assert.Equal(0,noSelf.Rank().Best!.Healing);
        Assert.Equal(50,noSelf.Rank().Best!.Damage);
    }

    [Fact]
    public void Stats_OnlyHealerGetsActualItemCredit()
    {
        var actor = CreateUnit("medic",1,new(0,0),talents:[new TalentDefinition
            { Id="aid",Name="aid",Affixes=[new TraitAffix(TraitId.CanUseItemOnAlly)] }]);
        var target = CreateUnit("ally",1,new(1,0),hp:91);
        var state = ScoreField(actor,target,CreateUnit("foe",2,new(2,0)));
        var pill = new NormalItemDefinition {Id="pill",Name="pill",Type=ItemType.Consumable,
            ConsumeOnUse=true,UseEffects=[new AddHpItemUseEffectDefinition(40)]};
        actor.ActionGauge=100;
        var engine = new BattleEngine();
        Assert.True(engine.BeginAction(state,actor.Id).Success);
        Assert.True(engine.UseItem(state,actor.Id,pill,target.Id).Success);
        Assert.False(engine.UseItem(state,actor.Id,pill,target.Id).Success);
        var stats = state.ReadStatistics()!;
        var e = Assert.Single(stats.Events);
        Assert.Equal(("medic","ally","pill",40,9),(e.Source,e.Target,e.Detail,e.Requested,e.Actual));
        Assert.Equal("medic",stats.Rank().Best!.Participant.Unit);
    }

    [Fact]
    public void Stats_SameHitRevivalIsNotAKill()
    {
        var comeback = new HookAffix
        {
            Timing=HookTiming.AfterDefeat,Effects=[new ReviveEffect(5000)],
            Continuation=new() { Limit=1,Counter="back",CheckOnly=true }
        };
        var actor=StageCaster([Direct(100)]);
        var target=LifeTarget(20,0,comeback);
        var field=ScoreField(actor,target);
        LifeHit(field,target);
        var first=field.ReadStatistics()!;
        Assert.Equal(50,target.Hp);
        Assert.Equal(0,first.Rank().Best!.Kills);
        Assert.Equal(0,first.Rank().Rows.Sum(x=>x.Healing));
        LifeHit(field,target);
        var last=field.ReadStatistics()!;
        Assert.Equal((70L,1),(last.Rank().Best!.Damage,last.Rank().Best!.Kills));
        Assert.Equal(1,Assert.Single(last.Events,e=>e.Kill).Generation);
        Assert.False(Assert.Single(first.Events).Kill);
    }

    [Fact]
    public void Stats_PreventedDeathIsNotAKillOrHealingWrite()
    {
        var target=LifeTarget(20,0,SaveLife(new("anchor","write")));
        var field=ScoreField(StageCaster([Direct(100)]),target);
        LifeHit(field,target);
        var stats=field.ReadStatistics()!;
        Assert.Equal(1,target.Hp);
        Assert.Equal((20L,0),(stats.Rank().Best!.Damage,stats.Rank().Best!.Kills));
        Assert.Equal(0,stats.Rank().Rows.Sum(x=>x.Healing));
    }

    [Fact]
    public void Stats_CounterCreditsResponderAndRetainsOriginalCast()
    {
        var session=EventSession();
        using var battle=session.ModState.Enter("battle");
        var actor=StageCaster([Direct(40)]);
        var defender=CreateUnit("guard",2,new(1,1),talents:
            [EventTalent("reply",Reaction(HookTiming.OnDamageResolved,"reply"))]);
        var field=ScoreField(actor,defender);
        StrikeStages(EventEngine(session),field,actor,defender);
        var snapshot=field.ReadStatistics()!;
        var reply=Assert.Single(snapshot.Events,e=>e.Origin==BattleDamageOrigin.Counter);
        Assert.Equal(("guard","actor","actor",20),(reply.Source,reply.Target,reply.Cast!.Caster,reply.Actual));
        var row=snapshot.Rank().Rows.Single(r=>r.Participant.Unit=="guard");
        Assert.Equal((20L,40L),(row.Damage,row.Taken));
    }

    [Fact]
    public void Stats_ForecastOrRejectedActionCannotPublish()
    {
        var a=StageCaster([Direct(65)]);
        var b=CreateUnit("b",2,new(1,1));
        var field=ScoreField(a,b);
        var engine=new BattleEngine();
        var skill=a.Character.ExternalSkills.Single();
        Assert.False(engine.CastSkill(field,a.Id,skill,b.Position).Success);
        Assert.True(engine.BeginAction(field,a.Id).Success);
        engine.PreviewCast(field,a.Id,skill,b.Position);
        Assert.Empty(field.ReadStatistics()!.Events);
        Assert.Equal(100,b.Hp);
        Assert.True(engine.CastSkill(field,a.Id,skill,b.Position).Success);
        Assert.Single(field.ReadStatistics()!.Events);
        field.CloseStage();
        Assert.False(engine.BeginAction(field,a.Id).Success);
    }

    [Theory]
    [InlineData(60,40,40,60,false,"z")]
    [InlineData(60,40,40,60,true,"a")]
    [InlineData(49999,50001,0,0,false,"a")]
    [InlineData(0,0,0,0,false,"z")]
    public void Stats_T698To700CompareUnroundedSharesAndKeepFirst(int x,int y,int tx,int ty,bool kill,string best)
    {
        var field=ScoreField(CreateUnit("z",1,new(0,0)),CreateUnit("a",1,new(1,0)),CreateUnit("e",2,new(2,0)));
        BattleContributionEvent Hit(int n,string source,string target,int amount,bool finish=false) =>
            new(n,0,1,null,null,source,target,source=="e"?2:1,target=="e"?2:1,0,
                BattleDamageOrigin.Skill,null,null,null,amount,amount,amount,finish);
        var stats=field.ReadStatistics()! with
            {Events=[Hit(1,"z","e",x),Hit(2,"a","e",y,kill),Hit(3,"e","z",tx),Hit(4,"e","a",ty)]};
        var ranking=stats.Rank();
        Assert.Equal(best,ranking.Best!.Participant.Unit);
        if (kill) Assert.Equal(100.01m,ranking.Best.Score);
        if (x==49999) Assert.Equal(50.001m,ranking.Best.Score);
        Assert.Null((stats with {Units=[],Events=[]}).Rank().Best);
    }

    [Fact]
    public void Stats_LegacyFieldDoesNotAllocateReport()
    {
        var a=StageCaster([Direct(50)]);
        var b=CreateUnit("b",2,new(1,1));
        var field=LifeField(a,b);
        StrikeStages(FeeEngine(),field,a,b);
        Assert.Null(field.ReadStatistics());
    }
}

public sealed partial class ModSystemTests
{
    private static GameSession ScoreSession(TrekHost host)
    {
        var s=TrekSession(host,statistics:true);
        host.OnBoard=field=>
        {
            var unit=field.Units[0];
            unit.TakeDamage(1);
            unit.ActionGauge=100;
            var engine=new BattleEngine();
            Assert.True(engine.BeginAction(field,unit.Id).Success);
            Assert.True(engine.Rest(field,unit.Id).Success);
        };
        return s;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stats_SameMapKeepsOriginalChallengeAndReportsAcrossLoad(bool retry)
    {
        var host=new TrekHost(2,0,0);
        if (retry) host.Answers.Enqueue(BattleOutcome.Lose);
        var s=ScoreSession(host);
        var slot=await PauseTrek(s);
        var earlier=slot.Challenge!.Report!;
        Assert.Single(earlier.Stages);
        s.SaveGameService.LoadSave(slot);
        var end=await FinishLadder(s);
        var report=s.State.LastBattleReport!;
        int openings=retry?4:3;
        Assert.Equal(openings,report.Stages.Length);
        Assert.Equal(openings,report.Rank().Best!.Healing);
        Assert.Equal(openings,report.Find(end.Settlement!)!.Statistics.Reference.Stage);
        Assert.Null(report.Find(end.Settlement! with {OptionId="fifth"}));
        Assert.Single(earlier.Stages);
        Assert.Equal(Enumerable.Range(1,openings),report.Stages.Select(r=>r.Statistics.Reference.Stage));
        Assert.All(report.Stages,r=>{
            var key=r.Statistics.Reference;
            Assert.Equal((slot.Challenge.ChallengeId,"six","sixth","five","yard_map"),
                (key.ChallengeId,key.EntryId,key.OptionId,key.SourceEntryId,key.BattleId));
        });
        Assert.Equal(retry?2:1,report.Stages[1].Statistics.Attempt);
        Assert.Equal(retry?1:2,report.Stages[1].Statistics.Slot);
        Assert.Equal(retry?BattleOutcome.Lose:BattleOutcome.Win,report.Stages[0].Outcome);
        Assert.Equal(101,s.State.Currency.Silver);
        Assert.Equal(0,s.Profile.KillCount);
        var old=report.Stages[0].Statistics.Reference;
        if (!retry) host.Choices.Clear();
        host.Choices.Enqueue(0);
        await FinishLadder(s);
        Assert.Null(s.State.LastBattleReport!.Find(old));
        Assert.Equal(3,s.State.LastBattleReport!.Stages.Length);
        Assert.Equal(202,s.State.Currency.Silver);
    }

    [Theory]
    [InlineData("id")]
    [InlineData("source")]
    [InlineData("stage")]
    [InlineData("entry")]
    [InlineData("option")]
    [InlineData("outcome")]
    [InlineData("slot")]
    [InlineData("attempt")]
    [InlineData("duplicate")]
    [InlineData("missing")]
    [InlineData("policy")]
    [InlineData("actual")]
    [InlineData("healKill")]
    [InlineData("unit")]
    [InlineData("sequence")]
    [InlineData("roster")]
    public async Task Stats_InvalidReportCannotReplaceCurrentSlot(string kind)
    {
        var h=new TrekHost(2);
        var s=ScoreSession(h);
        var slot=await PauseTrek(s);
        var old=s.State;
        var p=slot.Challenge!;
        var row=Assert.Single(p.Report!.Stages);
        var stats=row.Statistics;
        var key=stats.Reference;
        var e=Assert.Single(stats.Events);
        var invalid=kind switch
        {
            "id"=>stats with {Reference=key with {ChallengeId=Guid.NewGuid()}},
            "source"=>stats with {Reference=key with {SourceEntryId="six"}},
            "stage"=>stats with {Reference=key with {Stage=2}},
            "entry"=>stats with {Reference=key with {EntryId="five"}},
            "option"=>stats with {Reference=key with {OptionId="fifth"}},
            "slot"=>stats with {Slot=2},
            "attempt"=>stats with {Attempt=2},
            "policy"=>stats with {Policy=new(Kill:5)},
            "actual"=>stats with {Events=[e with {Actual=e.Incoming+1}]},
            "healKill"=>stats with {Events=[e with {Kill=true}]},
            "unit"=>stats with {Events=[e with {Source="absent"}]},
            "sequence"=>stats with {Events=[e,e]},
            "roster"=>stats with {Units=[stats.Units[0],stats.Units[0]]},
            _=>stats
        };
        BattleReport? bad=kind switch
        {
            "duplicate"=>new([row,row]),
            "missing"=>null,
            "outcome"=>new([row with {Outcome=BattleOutcome.Lose}]),
            _=>new([row with {Statistics=invalid}])
        };
        Assert.Throws<InvalidDataException>(()=>s.SaveGameService.LoadSave(slot with {Challenge=p with {Report=bad}}));
        Assert.Same(old,s.State);
    }

    [Theory]
    [InlineData("""{"damage":-1}""")]
    [InlineData("""{"kill":1000001}""")]
    [InlineData("""{"damage":0,"taken":0,"healing":0,"kill":0}""")]
    [InlineData("""{"healing":1.5}""")]
    [InlineData("""{"show":1}""")]
    [InlineData("""{"damage":1,"damage":2}""")]
    public void Stats_RejectsMalformedWeights(string policy)
    {
        var json=ModeBindings.Replace("\"option\":\"sixth\"","\"option\":\"sixth\",\"statistics\":"+policy);
        var pack=ModePack(json) with {EnableStatistics=true};
        Assert.Throws<ContentLoadException>(()=>new JsonContentLoader().LoadFromMods([TableBase,pack]));
    }

    [Fact]
    public void Stats_OwnerAndCallerMustBothOptIn()
    {
        var loader=new JsonContentLoader();
        var pack=LadderPack(Trek,statistics:true) with {EnableCarry=true};
        Assert.Contains("1.10",Assert.Throws<ContentLoadException>(()=>loader.LoadFromMods([TableBase,pack])).Message);
        var dir=CreateSparseAddonDirectory();
        WriteStory(dir,"other.story",LadderStory);
        var reader=new ModContentInput("other",dir,false)
            {EnableBattleModes=true,EnableDeployment=true,EnableCarry=true,EnableSeries=true,EnableStoryFlow=true};
        Assert.Contains("1.10",Assert.Throws<InvalidOperationException>(()=>
            loader.LoadFromMods([TableBase,pack with {EnableStatistics=true},reader])).Message);
    }
}
