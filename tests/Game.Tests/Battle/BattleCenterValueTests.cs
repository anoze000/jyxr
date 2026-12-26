using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    private static (BattleState State, BattleUnit Actor, BattleUnit Target, SkillBudget FeeRule) CellField(
        double? empty, int damage = 10, bool occupiedOnly = false)
    {
        var fee = Fee(SkillChargePoint.Cast, 1);
        var actor = StageCaster([Direct(damage)], fee, area: true,
            space: new("echo", new(RequireOccupied: occupiedOnly)));
        var target = CreateUnit("guard", 2, new(4,1));
        var field = PassField(actor, [target],
            [new("line", Rank: new(), CenterValue: new("echo", empty))]);
        return (field, actor, target, fee);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(0d, false)]
    [InlineData(37d, true)]
    public void T3674_SeparateRankCellAndMovement(double? value, bool use)
    {
        var (field, actor, target, _) = CellField(value);
        var engine = new BattleEngine(random: new NoDecisionDraw());
        var generator = new BattleTurnCandidateGenerator(engine);
        var cells = generator.InspectCenterValues(field,actor.Id);
        Assert.Equal(2, cells.Count);
        var full = Assert.Single(cells, c => c.Occupied);
        var free = Assert.Single(cells, c => !c.Occupied);
        Assert.All(cells, c => Assert.Equal(10,c.Rank));
        Assert.Equal(target.Position, full.Center);
        Assert.Equal(0,full.Score!.Total);
        Assert.Equal(0,full.Score.Movement);
        Assert.Equal(0,full.Score.CenterValue);
        Assert.Equal(new GridPosition(3,1), free.Center);
        Assert.Equal(value, free.Score?.CenterValue);
        Assert.Equal(value, free.Score?.Total);
        if (value.HasValue) Assert.Equal(0, free.Score!.Movement);
        else Assert.Null(free.Score);
        var chosen = PassAgent(engine).Decide(field,actor.Id);
        Assert.Equal(use ? BattleMainActionKind.CastSkill : BattleMainActionKind.Rest, chosen.MainAction.Kind);
        if (use) Assert.Equal(free.Center, chosen.MainAction.TargetPosition);
        Assert.True(BattleCandidatePlanner.IsCurrent(engine, field, chosen, []));
        Assert.Equal((40,100), (actor.Mp,target.Hp));
    }

    [Fact]
    public void T3674_OccupancyInvalidatesAndDifferentFieldsDoNotReusePrices()
    {
        var (field,actor,target,_) = CellField(37);
        var engine = new BattleEngine(random: new NoDecisionDraw());
        var agent = PassAgent(engine);
        var plan = agent.Decide(field,actor.Id);
        Assert.Equal(new GridPosition(3,1),plan.MainAction.TargetPosition);
        Assert.True(BattleSpace.Displace(field,actor,target,new(1,Pull:true)).Success);
        Assert.Equal(plan.MainAction.TargetPosition,target.Position);
        Assert.False(BattleCandidatePlanner.IsCurrent(engine,field,plan,[]));
        var next = agent.Decide(field,actor.Id);
        Assert.NotEqual(target.Position,next.MainAction.TargetPosition);
        Assert.Equal(37,next.Assessment!.Total);
        foreach (var price in new double?[] {null, 0, 21, 37})
        {
            var other = CellField(price);
            Assert.False(BattleCandidatePlanner.IsCurrent(engine,other.State,next,[]));
            var choice = agent.Decide(other.State,other.Actor.Id);
            Assert.Equal(price > 0 ? price : null,choice.Assessment!.CenterValue);
        }
        var restricted = CellField(37, occupiedOnly:true);
        Assert.Equal(BattleMainActionKind.Rest,agent.Decide(restricted.State,actor.Id).MainAction.Kind);
        Assert.Equal((40,100), (actor.Mp,target.Hp));
    }

    [Fact]
    public void T3674_SwitchingRecipientsRebuildsTheEmptyCenterQuote()
    {
        var actor = StageCaster([Direct(10)],area:true,space:new("echo",new()));
        var first = CreateUnit("first",2,new(4,1));
        var other = CreateUnit("other",1,new(2,3));
        var field = PassField(actor,[first,other],[new("line",Rank:new(),CenterValue:new("echo",37))]);
        var engine = new BattleEngine(random:new NoDecisionDraw());
        var agent = PassAgent(engine);
        var plan = agent.Decide(field,actor.Id);
        Assert.Same(first,Assert.Single(plan.Snapshot!.Targets).Unit);
        Assert.Equal(new GridPosition(3,1),plan.MainAction.TargetPosition);
        Assert.True(field.TryChangeTeam(other.Id,2));
        Assert.True(field.TryChangeTeam(first.Id,1));
        Assert.False(BattleCandidatePlanner.IsCurrent(engine,field,plan,[]));
        var next = agent.Decide(field,actor.Id);
        Assert.Same(other,Assert.Single(next.Snapshot!.Targets).Unit);
        Assert.NotEqual(next.MainAction.TargetPosition,plan.MainAction.TargetPosition);
        Assert.Equal(37,next.Assessment!.CenterValue);
        Assert.Equal(0,next.Assessment.Movement);
        Assert.True(BattleCandidatePlanner.IsCurrent(engine,field,next,[]));
        Assert.Equal((100,100,40,3),(first.Hp,other.Hp,actor.Mp,field.Units.Count));
    }

    private sealed class CellDraws : IRandomService
    {
        public List<string> Trace { get; } = [];
        public int NextInt(int minInclusive, int maxExclusive)
        {
            Trace.Add($"i:{minInclusive}:{maxExclusive}");
            return minInclusive;
        }
        public double NextDouble()
        {
            Trace.Add("d");
            return 0.5;
        }
    }

    [Fact]
    public void T3674_TenEstimatesAndRechecksMatchDirectCastAndNeverSpendTwice()
    {
        static string Execute(int repetitions)
        {
            var (field,actor,target,fee) = CellField(37);
            var skill = actor.Character.ExternalSkills.Single();
            var stack = new StackInventoryEntry(4,Mist(),2);
            var rng = new CellDraws();
            var engine = new BattleEngine(new BattleDamageCalculator(rng),random:rng);
            var agent = PassAgent(engine,stack);
            var pos = new GridPosition(3,1);
            var before = (actor.Hp,actor.Position,target.Position,stack.Revision,actor.Rage);
            BattleTurnPlan? chosen = null;
            for (int i=0; i<repetitions; i++)
            {
                chosen = agent.Decide(field,actor.Id);
                Assert.Equal(pos,chosen.MainAction.TargetPosition);
                Assert.True(BattleCandidatePlanner.IsCurrent(engine,field,chosen,[stack]));
            }
            Assert.Empty(rng.Trace);
            Assert.Equal(before,(actor.Hp,actor.Position,target.Position,stack.Revision,actor.Rage));
            Assert.Equal(2,field.Units.Count);
            Assert.Null(field.GetUnitAt(pos));
            Assert.Equal((40,0,0,100,2),(actor.Mp,skill.CurrentCooldown,actor.GetAbilityUsageCount(fee.UsageKey(skill)),target.Hp,stack.Quantity));
            Assert.True(engine.CastSkill(field,actor.Id,skill,pos).Success);
            if (chosen != null) Assert.False(BattleCandidatePlanner.IsCurrent(engine,field,chosen,[stack]));
            Assert.False(engine.CastSkill(field,actor.Id,skill,pos).Success);
            Assert.Equal((37,3,1,90,2),(actor.Mp,skill.CurrentCooldown,actor.GetAbilityUsageCount(fee.UsageKey(skill)),target.Hp,stack.Quantity));
            Assert.Equal(2,field.Units.Count);
            Assert.Null(field.GetUnitAt(pos));
            return string.Join(",",rng.Trace);
        }
        var direct = Execute(0);
        Assert.NotEmpty(direct);
        Assert.Equal(direct, Execute(10));
    }
}

public sealed partial class ModSystemTests
{
    [Theory]
    [InlineData("1.11",false,false)]
    [InlineData("1.12",true,false)]
    [InlineData("1.12",false,true)]
    public void T3674_RequiresCenterCapability(string version,bool optional,bool enabled)
    {
        var manifest=CreateContext(CreateTempProjectDataRoot(),"yard",ModType.Game).Manifest with
            { Capabilities=[new("battle.modes",version,optional)] };
        Assert.Equal(enabled,ModCapabilities.RequestsCenterValues(manifest));
    }

    [Fact]
    public void T3674_LoaderAndStoryRequirePermissionAndReplacePolicy()
    {
        var loader=new JsonContentLoader();
        var dir=CreateSparseAddonDirectory();
        WriteStory(dir,"other.story",CampStory);
        var reader=new ModContentInput("other",dir,false) {EnableBattleModes=true,EnableDeployment=true,
            EnableEncounter=true,EnableStoryFlow=true,EnableCandidates=true,EnableStrategy=true};
        foreach (var cost in new[] { "37", "0", "null" })
        {
            var pack=StrategyPack("""[{"id":"guard","centerValue":{"skill":"basic_attack","empty":PRICE}}]""".Replace("PRICE",cost));
            Assert.Contains("1.12",Assert.Throws<ContentLoadException>(()=>loader.LoadFromMods([TableBase,pack])).Message);
            var allowed=pack with { EnableCenterValues=true };
            Assert.Contains("1.12",Assert.Throws<InvalidOperationException>(()=>loader.LoadFromMods([TableBase,allowed,reader])).Message);
            var repo=loader.LoadFromMods([TableBase,allowed,reader with {EnableCenterValues=true}]);
            var center=Assert.Single(repo.BattleEntries["raid"].Parameters.Strategy!).CenterValue!;
            Assert.Equal(cost=="null" ? (double?)null : int.Parse(cost),center.Empty);
            Assert.Equal(0,center.Occupied);
        }
    }

    [Theory]
    [InlineData("""{"skill":"missing"}""")]
    [InlineData("""{"skill":"basic_attack","kind":"other"}""")]
    [InlineData("""{"skill":"basic_attack","empty":-1}""")]
    [InlineData("""{"skill":"basic_attack","occupied":1000001}""")]
    public void T3674_InvalidCenterValuesFailLoading(string cell)
    {
        var input=StrategyPack("""[{"id":"guard","centerValue":CELL}]""".Replace("CELL",cell));
        Assert.Throws<ContentLoadException>(()=>new JsonContentLoader().LoadFromMods([TableBase,input with {EnableCenterValues=true}]));
    }
}
