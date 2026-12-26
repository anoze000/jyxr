using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    private sealed class PlanningTime(params long[] times) : TimeProvider
    {
        private int _next;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => times[_next++];
    }

    [Fact]
    public void T68_FirstFiveAreNotACapOnOrdinarySkills()
    {
        int[] Pick(bool training, int form)
        {
            var search=new BattleSearch(FormLimit:5,Training:training);
            return search.Pool(Enumerable.Range(0,7), i=>i==6, i=>new[]{2,2,3,4,5,1,form}[i]).ToArray();
        }
        Assert.Equal([0,1,2,3,4,6],Pick(false,6));
        Assert.Equal([0,1,2,3,4,5],Pick(true,6));
        Assert.Equal([0,1,2,3,4,5],Pick(false,1));
    }

    [Fact]
    public void T68_SeparateDisposableBudgetsWithNoLivePlan()
    {
        var search=new BattleSearch();
        var actor=Archer("archer",1,new(0,1),("fire",20));
        var foe=Archer("enemy",2,new(3,1),("air",20));
        var field=PassField(actor,[foe],[new("fast",Search:search)]);
        var engine=new BattleEngine(random:new NoDecisionDraw());
        var generator=new BattleTurnCandidateGenerator(engine);
        Assert.Empty(generator.Preflight(field,new PlanningTime()));
        Assert.True(engine.EndAction(field,actor.Id).Success);
        var before=field.ActionSerial;
        Assert.Equal("continue",search.Budget(TimeSpan.FromMilliseconds(749),TimeSpan.FromMilliseconds(1499)));
        var times=generator.Preflight(field,new PlanningTime(0,0,750,751,1500));
        Assert.Equal([new BattlePlanningSample("archer",1,"next"),new("enemy",1,"stop")],times);
        Assert.Null(field.CurrentAction);
        Assert.Equal(before,field.ActionSerial);
        Assert.Equal((100,100),(actor.Hp,foe.Hp));
    }

    [Theory]
    [InlineData(6,9,10,15,"second")]
    [InlineData(6,9,14,10,"first")]
    [InlineData(10,15,10,15,null)]
    public void T45_GapAndFallbackWithPrivatePositionOrder(int a,int b,int limitA,int limitB,string? choice)
    {
        var wind = Quoter().Character.SpecialSkills.Single().Definition;
        var actor = CreateUnit("unit",1,new(0,1),externalSkills:[
            new(TestContentFactory.CreateExternalSkill("first",powerBase:50,castSize:3),a),
            new(TestContentFactory.CreateExternalSkill("second",powerBase:50,castSize:3),b)],specialSkills:[wind]);
        var search = new BattleSearch(PreferLevel:true,Positions:20);
        var field = PassField(actor,[CreateUnit("enemy",2,new(2,1))],
            [new("training",Search:search,Quotes:[new("wind","maxHp",Side:"enemy")])]);
        var engine = new BattleEngine(random:new NoDecisionDraw(),
            skillMaxLevelResolver:s=>s.Id=="first"?limitA:limitB);
        var plan = PassAgent(engine).Decide(field,actor.Id);
        if (choice != null) Assert.Equal(choice,plan.MainAction.SkillId);
        else Assert.Equal("wind",plan.MainAction.SkillId);
        Assert.True(BattleCandidatePlanner.IsCurrent(engine,field,plan,[]));
        var positions = Enumerable.Range(0,21).Select(i=>new GridPosition(i,1)).ToArray();
        var selected = search.Sample(actor.Position,positions);
        Assert.Equal(20,selected.Count);
        Assert.Equal(2,selected.Count(x=>x==actor.Position));
        Assert.Equal(positions.Take(19),selected.Skip(1));
        Assert.Equal(positions.Take(20),search.Sample(actor.Position,positions[..20]));
    }

    [Fact]
    public void T45_AnUnpricedZeroEffectFallbackDoesNotInventValue()
    {
        var actor=Quoter();
        var field=PassField(actor,[CreateUnit("enemy",2,new(2,1))],[new("training",Search:new(PreferLevel:true))]);
        var agent=PassAgent(new(random:new NoDecisionDraw()));
        Assert.Equal(BattleMainActionKind.Rest,agent.Decide(field,actor.Id).MainAction.Kind);
    }

    [Fact]
    public void T45_OnlyEnemiesInFirstFiveDoesNotCast()
    {
        var archer=Archer("a",1,new(0,1),("a",1),("b",2),("c",3),("d",4),("e",5),("f",6));
        var field=PassField(archer,[CreateUnit("enemy",2,new(2,1))],[new("confused",Search:new(AllyLimit:5))]);
        var agent=PassAgent(new(random:new NoDecisionDraw()));
        Assert.Equal(BattleMainActionKind.Rest,agent.Decide(field,archer.Id).MainAction.Kind);
    }

    [Fact]
    public void T3478_T3479_IndependentAllyAndNegativeDrawsAreReadOnly()
    {
        var cases = new HashSet<double>();
        for (var seed=0;seed<32;seed++)
        {
            var cure=new SpecialSkillDefinition("heal","heal","",SpecialSkillIntent.Support,"",0,
                new SkillCostDefinition(2,0),new SkillTargetingDefinition(CanCastAtSelf:true,CanImpactSelf:true,CastSize:2),
                "","",null,[],[new AddHpBattleEffectDefinition(new TargetBattleUnitSelectorDefinition(),100)]);
            var actor=CreateUnit("healer",1,new(1,1),specialSkills:[cure]);
            var friend=CreateUnit("friend",1,new(2,1),hp:30);
            var foe=CreateUnit("enemy",2,new(1,2));
            var search=new BattleSearch(AllyChance:0.3,Negative:["negative"],StatusChance:0.5,StatusValue:41,Seed:seed);
            var field=PassField(actor,[friend,foe],[new("triage",Search:search)]);
            foreach (var id in new[]{"zero","negative"})
                friend.TryApplyBuff(new(new BuffDefinition{Id=id,Name=id,IsDebuff=true,Affixes=[]},1,4,friend.Id,0));
            var engine=new BattleEngine(random:new NoDecisionDraw());
            var agent=PassAgent(engine);
            var plan=agent.Decide(field,actor.Id);
            double score=plan.Assessment?.Total??0;
            cases.Add(score);
            if (score==0) Assert.Equal(BattleMainActionKind.Rest,plan.MainAction.Kind);
            else
            {
                Assert.Equal(friend.Position,plan.MainAction.TargetPosition);
                Assert.True(BattleCandidatePlanner.IsCurrent(engine,field,plan,[]));
            }
            Assert.Equal(plan.Assessment,agent.Decide(field,actor.Id).Assessment);
            Assert.Equal((30,30,100,2),(actor.Mp,friend.Hp,foe.Hp,friend.Buffs.Count));
        }
        Assert.Equal(new double[]{0,70,111},cases.Order());
    }
}

public sealed partial class ModSystemTests
{
    [Theory]
    [InlineData("""{"formLimit":5,"positions":20,"unitMs":750,"totalMs":1500}""",true)]
    [InlineData("""{"preferLevel":true,"allyLimit":5}""",false)]
    [InlineData("""{"positions":1}""",false)]
    [InlineData("""{"unitMs":1501}""",false)]
    [InlineData("""{"formLimit":0}""",false)]
    [InlineData("""{"statusChance":0.5}""",false)]
    [InlineData("""{"negative":["missing"]}""",false)]
    [InlineData("""{"allyChance":-0.1}""",false)]
    public void SearchPolicyIsOwnedAndChecked(string row,bool valid)
    {
        var input=StrategyPack("[{\"id\":\"forecast\",\"search\":"+row+"}]");
        var loader=new JsonContentLoader();
        Assert.Contains("1.12",Assert.Throws<ContentLoadException>(()=>loader.LoadFromMods([TableBase,input])).Message);
        var allowed=input with { EnableCenterValues=true };
        if (!valid) Assert.Throws<ContentLoadException>(()=>loader.LoadFromMods([TableBase,allowed]));
        else Assert.Equal(5,loader.LoadFromMods([TableBase,allowed]).BattleEntries["raid"].Parameters.Strategy![0].Search!.FormLimit);
    }
}
