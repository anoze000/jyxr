using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Presentation.Battle;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    internal static BattleState PassField(BattleUnit actor, BattleUnit[] others, BattleStrategy[] rules,
        bool move = false, BattleFallback fallback = BattleFallback.Rest, BattleFieldRules? phases = null,
        EnemyOrigin? boss = null, GameDifficulty difficulty = GameDifficulty.Normal)
    {
        var parameters = new BattleModeParameters(null,null,null,new Dictionary<string,Game.Expressions.ExpressionValue>())
        {
            Candidates = Clinic(move, fallback), Strategy = rules, Field = phases
        };
        var state = new BattleState(new BattleGrid(8,4), [actor,..others], new()
        {
            Instance = new(Guid.NewGuid(),1,new("entry","pass","yard","one",parameters)),
            DeployedMemberUnits = new HashSet<string> { actor.Id },
            EnemyOrigins = boss == null ? [] : [boss],
            Difficulty = difficulty
        });
        var engine = new BattleEngine();
        engine.StartBattle(state);
        actor.ActionGauge = 100;
        Assert.True(engine.BeginAction(state,actor.Id).Success);
        return state;
    }

    private static BasicEnemyBattleAgent PassAgent(BattleEngine engine, InventoryEntry? item = null) =>
        new(new(engine, inventory: () => item == null ? [] : [item]), new BattleAiPolicyResolver(_ => 10));

    private static BattleUnit Archer(string id, int team, GridPosition cell, params (string Id, double Power)[] arts)
    {
        var unit = CreateUnit(id,team,cell,externalSkills:arts.Select(a =>
            new InitialExternalSkillEntryDefinition(TestContentFactory.CreateExternalSkill(a.Id,
                powerBase:a.Power,castSize:6,impactType:SkillImpactType.SingleTarget,impactSize:0),1)).ToArray());
        unit.Character.Definition.BindRules(new CharacterRules
        {
            Stats = Array.Empty<StatBinding>().ToLookup(s=>s.Stat),
            DamagePlans = arts.ToDictionary(a=>a.Id, _=>new SkillDamagePlan("fixed",[Direct(10)]))
        });
        return unit;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Strategy_T42HalfCutUsesIntegerBoundaryAfterSorting(bool half)
    {
        var actor = Archer("bow",1,new(0,1),("weak",49),("strong",101),("edge",50));
        var enemy = LifeTarget(80,0);
        var field = PassField(actor,[enemy],[new("range",Rank:new(KeepHalf:half))]);
        var rows = new BattleTurnCandidateGenerator(new()).Generate(field,actor.Id).ToArray();
        Assert.Equal(half ? new[] {101,50} : new[] {101,50,49},
            rows.Select(r=>r.Plan.Assessment!.Rank!.Value).ToArray());
        Assert.All(rows,r=>Assert.Equal(10,r.Plan.Assessment!.Total));
        actor.AddDisabledSkill("strong");
        var retry = new BattleTurnCandidateGenerator(new()).Generate(field,actor.Id).ToArray();
        Assert.Equal(["edge","weak"],retry.Select(r=>r.Plan.MainAction.SkillId));
    }

    [Theory]
    [InlineData("left","north")]
    [InlineData("right","south")]
    public void Strategy_ProtectingAnotherAllyReversesTheChoice(string protect,string expected)
    {
        var actor = Archer("bow",1,new(0,1),("shot",80));
        var left = CreateUnit("left",1,new(2,0));
        var right = CreateUnit("right",1,new(2,3));
        var north = CreateUnit("north",2,new(3,0));
        var south = CreateUnit("south",2,new(3,3));
        var field = PassField(actor,[left,right,north,south],
            [new("escort",Protect:"character:"+protect,Weights:new(Intercept:60))]);
        var agent = PassAgent(new(random:new NoDecisionDraw()));
        var turn = agent.Decide(field,actor.Id);
        Assert.Equal(expected,Assert.Single(turn.Snapshot!.Targets).Unit.Id);
        Assert.Equal(70,turn.Assessment!.Total);
        Assert.True(field.TryChangeTeam(protect,2));
        Assert.False(BattleCandidatePlanner.IsCurrent(new(),field,turn,[]));
        Assert.Equal(0,agent.Decide(field,actor.Id).Assessment!.Priority);
    }

    [Fact]
    public void Strategy_BossSwitchesOnCrossingAndOnlyForTheBoss()
    {
        var origin = new EnemyOrigin(1,"chief",true,"chief",0,[]);
        var boss = Archer(origin.UnitId,2,new(0,1),("arrow",12));
        var upper = CreateUnit("upper",1,new(2,0));
        var lower = CreateUnit("lower",1,new(2,2));
        var phases = new BattleFieldRules("watch",[],
            new Dictionary<string,IReadOnlyList<FieldModifier>> { ["watch"]=[], ["rush"]=[] },
            [new("charge",FieldTrigger.BelowHp,"boss",5000,1,null,"rush",[])]);
        BattleStrategy[] rules = [
            new("rush","boss","rush","character:lower",Weights:new(Focus:50)),
            new("watch","boss",Focus:"character:upper",Weights:new(Focus:50))];
        var field = PassField(boss,[upper,lower],rules,phases:phases,boss:origin);
        Assert.Null(field.StrategyFor(upper));
        var engine = new BattleEngine();
        var agent = PassAgent(engine);
        foreach (var amount in new[]{50,1})
        {
            boss.TakeDamage(amount);
            Assert.True(engine.EndAction(field,boss.Id).Success);
            boss.ActionGauge=100;
            Assert.True(engine.BeginAction(field,boss.Id).Success);
            var plan=agent.Decide(field,boss.Id);
            Assert.Equal(amount==50?"watch":"rush",plan.Assessment!.Strategy);
            Assert.Equal(amount==50?upper.Position:lower.Position,plan.MainAction.TargetPosition);
        }
    }

    [Theory]
    [InlineData(0,1)]
    [InlineData(2,2)]
    [InlineData(4,4)]
    public void Strategy_DistanceAndExposureAffectMovementOnly(int desired,int expected)
    {
        var actor = Archer("archer",1,new(1,1),("arrow",10));
        var enemy = CreateUnit("foe",2,new(3,1));
        var field = PassField(actor,[enemy],[new("ranged",PreferredDistance:desired,
            Weights:new(Distance:2),Tie:"shortest")],move:true);
        var plan = PassAgent(new()).Decide(field,actor.Id);
        Assert.Equal(expected,plan.MoveDestination.ManhattanDistanceTo(enemy.Position));
        Assert.Equal(10,plan.Assessment!.Effect);
        Assert.Equal(0,plan.Assessment.Risk);
    }

    [Theory]
    [InlineData(0,1)]
    [InlineData(3,2)]
    public void Strategy_AvoidsExposedCellsWhenRiskExceedsDistanceGain(int risk,int expected)
    {
        var actor = Archer("archer",1,new(1,1),("arrow",10));
        var enemy = CreateUnit("foe",2,new(3,1));
        var field = PassField(actor,[enemy],[new("ranged",PreferredDistance:1,
            Weights:new(Distance:2,Risk:risk))],move:true);
        var plan = PassAgent(new()).Decide(field,actor.Id);
        Assert.Equal(expected,plan.MoveDestination.ManhattanDistanceTo(enemy.Position));
    }

    [Theory]
    [InlineData(BattleFallback.Rest)]
    [InlineData(BattleFallback.MoveRest)]
    [InlineData(BattleFallback.End)]
    public void Strategy_UnprofitableMoveFallsBackWithoutSpending(BattleFallback fallback)
    {
        var actor=StageCaster([Direct(10)]);
        var enemy=CreateUnit("foe",2,new(3,1));
        var field=PassField(actor,[enemy],[new("guard",Post:new(1,0),Weights:new(Guard:2,Mp:4))],true,fallback);
        var engine=new BattleEngine(random:new NoDecisionDraw());
        var plan=PassAgent(engine).Decide(field,actor.Id);
        Assert.Equal(fallback==BattleFallback.End?BattleMainActionKind.End:BattleMainActionKind.Rest,plan.MainAction.Kind);
        Assert.Equal(fallback==BattleFallback.MoveRest?new GridPosition(1,0):actor.Position,plan.MoveDestination);
        Assert.True(BattleCandidatePlanner.IsCurrent(engine,field,plan,[]));
        Assert.Equal((40,100),(actor.Mp,enemy.Hp));
    }

    [Theory]
    [InlineData(0,"hit")]
    [InlineData(1,"heal")]
    public void Strategy_HealWeightChangesAttackToRescue(int heal,string expected)
    {
        var cure=new SpecialSkillDefinition("heal","heal","",SpecialSkillIntent.Support,"",0,
            new SkillCostDefinition(2,0),new SkillTargetingDefinition(CanCastAtSelf:true,CanImpactSelf:true,CastSize:2),
            "","",null,[],[new AddHpBattleEffectDefinition(new TargetBattleUnitSelectorDefinition(),100)]);
        var attack=TestContentFactory.CreateExternalSkill("hit",powerBase:10,castSize:2,
            impactType:SkillImpactType.SingleTarget,impactSize:0);
        var actor=CreateUnit("healer",1,new(1,1),specialSkills:[cure],externalSkills:[new(attack,1)]);
        actor.Character.Definition.BindRules(new CharacterRules
        {
            Stats=Array.Empty<StatBinding>().ToLookup(s=>s.Stat),
            DamagePlans=new Dictionary<string,SkillDamagePlan>{["hit"]=new("hit",[Direct(10)])}
        });
        var friend=CreateUnit("friend",1,new(2,1),hp:30);
        var foe=CreateUnit("enemy",2,new(1,2));
        var field=PassField(actor,[friend,foe],[new("triage",Weights:new(Heal:heal))]);
        var plan=PassAgent(new(random:new NoDecisionDraw())).Decide(field,actor.Id);
        Assert.Equal(expected,plan.MainAction.SkillId);
        Assert.Equal(heal==0?10:70,plan.Assessment!.Total);
        Assert.Equal((30,30,100),(actor.Mp,friend.Hp,foe.Hp));
    }

    [Theory]
    [InlineData(true,193)]
    [InlineData(false,133)]
    public void Strategy_T43MedicineTruncatesMpAndPreservesStock(bool poisoned,int expected)
    {
        var actor=CreateUnit("medic",1,new(1,1),maxHp:1000,hp:910,maxMp:100,mp:81);
        var foe=CreateUnit("other",2,new(4,1));
        var field=PassField(actor,[foe],[new("medicine",Medicine:new(5,0.03,0.03,0.02))]);
        actor.TryApplyBuff(new(MistStatus(new(),id:poisoned?"中毒":"boon"),1,3,actor.Id,0));
        var stack=new StackInventoryEntry(2,new NormalItemDefinition
        {
            Id="mist",Name="mist",Type=ItemType.Consumable,ConsumeOnUse=true,
            UseEffects=[new AddHpItemUseEffectDefinition(100),new AddMpItemUseEffectDefinition(50),
                new AddBuffItemUseEffectDefinition("boon"),new DetoxifyItemUseEffectDefinition([1,1]),
                new AddRageItemUseEffectDefinition(2)]
        },1);
        var engine=new BattleEngine(random:new NoDecisionDraw());
        var agent=PassAgent(engine,stack);
        var before=(actor.Hp,actor.Mp,actor.Rage,actor.ActiveBuffs.Count,stack.Quantity,stack.Revision);
        var plan=agent.Decide(field,actor.Id);
        Assert.Equal(expected,plan.Assessment!.Total);
        Assert.Equal(BattleMainActionKind.UseItem,plan.MainAction.Kind);
        Assert.True(BattleCandidatePlanner.IsCurrent(engine,field,plan,[stack]));
        Assert.Equal(before,(actor.Hp,actor.Mp,actor.Rage,actor.ActiveBuffs.Count,stack.Quantity,stack.Revision));
    }

    [Fact]
    public void Strategy_T44SpecialBaseReplacesTargetValue()
    {
        var spell=new SpecialSkillDefinition("wind","wind","",SpecialSkillIntent.Offensive,"",0,
            new SkillCostDefinition(),new SkillTargetingDefinition(CanCastAtSelf:true,CastSize:0),"","",null,[],
            [new SetActionGaugeBattleEffectDefinition(new AllEnemiesBattleUnitSelectorDefinition(),0)]);
        var actor=CreateUnit("source",1,new(0,0),specialSkills:[spell]);
        var first=CreateUnit("first",2,new(2,0),maxHp:400);
        var second=CreateUnit("second",2,new(2,2),maxHp:600);
        var field=PassField(actor,[first,second],[new("base",SpecialBase:new("wind",EnemyHp:0.5))]);
        first.ActionGauge=second.ActionGauge=80;
        var plan=PassAgent(new(random:new NoDecisionDraw())).Decide(field,actor.Id);
        Assert.Equal(500,plan.Assessment!.Total);
        Assert.Equal(500,plan.Assessment.SpecialBase);
        Assert.Equal(80,first.ActionGauge);
    }

    [Fact]
    public void Strategy_PreviewDoesNotRollPayChargeOrOccupyCooldown()
    {
        var fee=Fee(SkillChargePoint.Cast,1);
        var actor=StageCaster([Direct(40)],fee);
        var foe=LifeTarget(80,0);
        var field=PassField(actor,[foe],[new("strike",Weights:new(Mp:2,Cooldown:3))]);
        var engine=new BattleEngine(random:new NoDecisionDraw());
        var agent=PassAgent(engine);
        var skill=actor.Character.ExternalSkills.Single();
        var first=agent.Decide(field,actor.Id);
        Assert.Equal(15,first.Assessment!.Cost);
        Assert.Equal(25,first.Assessment.Total);
        Assert.Equal(first.Assessment,agent.Decide(field,actor.Id).Assessment);
        Assert.True(BattleCandidatePlanner.IsCurrent(engine,field,first,[]));
        Assert.Equal((40,0,0,80),(actor.Mp,skill.CurrentCooldown,actor.GetAbilityUsageCount(fee.UsageKey(skill)),foe.Hp));
        Assert.True(FeeEngine().CastSkill(field,actor.Id,skill,foe.Position).Success);
        Assert.Equal((37,3,1,40),(actor.Mp,skill.CurrentCooldown,actor.GetAbilityUsageCount(fee.UsageKey(skill)),foe.Hp));
        Assert.False(BattleCandidatePlanner.IsCurrent(engine,field,first,[]));
    }

    [Theory]
    [InlineData("first","slow")]
    [InlineData("rank","quick")]
    public void Strategy_EqualBenefitCanPreferPreRankOverEarlierCast(string tie,string expected)
    {
        // Support is collected first. Rank is only a tie breaker, not damage.
        var heal=new SpecialSkillDefinition("slow","slow","",SpecialSkillIntent.Support,"",0,
            new SkillCostDefinition(),new SkillTargetingDefinition(CanCastAtSelf:true,CanImpactSelf:true,CastSize:0),
            "","",null,[],[new AddHpBattleEffectDefinition(new TargetBattleUnitSelectorDefinition(),10)]);
        var art=TestContentFactory.CreateExternalSkill("quick",powerBase:80,castSize:2,
            impactType:SkillImpactType.SingleTarget,impactSize:0);
        var actor=CreateUnit("self",1,new(0,1),hp:80,specialSkills:[heal],externalSkills:[new(art,1)]);
        actor.Character.Definition.BindRules(new CharacterRules
        {
            Stats=Array.Empty<StatBinding>().ToLookup(s=>s.Stat),
            DamagePlans=new Dictionary<string,SkillDamagePlan>{["quick"]=new("hit",[Direct(10)])}
        });
        var field=PassField(actor,[LifeTarget(80,0)],[new("ties",Tie:tie,Rank:new())]);
        var choice=PassAgent(new(random:new NoDecisionDraw())).Decide(field,actor.Id);
        Assert.Equal(10,choice.Assessment!.Total);
        Assert.Equal(expected,choice.MainAction.SkillId);
    }

    [Theory]
    [InlineData(0,0,2)]
    [InlineData(2,0,2)]
    [InlineData(8,0,1)]
    [InlineData(8,30,2)]
    public void Strategy_DistinguishesExtraEnemyFromFriendlyFire(int harm,int area,int count)
    {
        var actor=StageCaster([Direct(10)],area:true);
        var ally=CreateUnit("ally",1,new(2,0));
        var left=CreateUnit("left",2,new(1,1));
        var right=CreateUnit("right",2,new(3,1));
        var field=PassField(actor,[left,right,ally],
            [new("sweep",Weights:new(Area:area,FriendlyFire:harm))],difficulty:GameDifficulty.Hard);
        var choice=PassAgent(new(random:new NoDecisionDraw())).Decide(field,actor.Id);
        Assert.Equal(count,choice.Snapshot!.Targets.Count(t=>t.Unit.Team==2));
        Assert.Equal(count==2?area:0,choice.Assessment!.Area);
        // The battle rules apply 25% friendly fire and truncate 10 * 0.25 before AI weights.
        Assert.Equal(count==2?2*harm:0,choice.Assessment.Collateral);
        Assert.Equal((100,100,100),(left.Hp,right.Hp,ally.Hp));
    }

    [Fact]
    public void Strategy_RejectsOldScoreWhenMedicineBecameLessUseful()
    {
        var u=CreateUnit("patient",1,new(0,0),hp:20);
        var field=PassField(u,[LifeTarget(80,0)],[new("save",Weights:new(Item:15))]);
        var item=new NormalItemDefinition { Id="mist",Name="mist",Type=ItemType.Consumable,
            ConsumeOnUse=true,UseEffects=[new AddHpItemUseEffectDefinition(80)] };
        var stack=new StackInventoryEntry(1,item,2);
        var engine=new BattleEngine(random:new NoDecisionDraw());
        var agent=PassAgent(engine,stack);
        var plan=agent.Decide(field,u.Id);
        Assert.Equal(65,plan.Assessment!.Total);
        u.RestoreHp(55);
        Assert.False(BattleCandidatePlanner.IsCurrent(engine,field,plan,[stack]));
        Assert.Equal(10,agent.Decide(field,u.Id).Assessment!.Total);
        u.RestoreHp(10);
        Assert.Equal(BattleMainActionKind.Rest,agent.Decide(field,u.Id).MainAction.Kind);
        Assert.Equal(2,stack.Quantity);
    }

    [Fact]
    public async Task Strategy_AfterMovingReconsidersEvenALegalTarget()
    {
        var second=CreateUnit("second",2,new(2,2),hp:40);
        var scene=new ControlScene(auto:true,candidates:Clinic(true),extraEnemy:second,
            strategy:[new("guard",Post:new(0,0),Weights:new(Guard:30))])
        {
            Pick=s=>PassAgent(s.Engine).Decide(s.State,s.Hero.Id)
        };
        scene.HoldSkill.SetResult();
        var task=new BattleFlowStateMachine(scene).StartAsync();
        Assert.Equal(1,scene.Moves);
        Assert.Equal(scene.Landing,scene.Hero.Position);
        second.TakeDamage(35);
        scene.HoldMove.SetResult();
        await task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal((1,2,1,0,1),(scene.Moves,scene.Choices,scene.Casts,scene.Rests,scene.Ends));
        Assert.Equal((80,0,37),(scene.Enemy.Hp,second.Hp,scene.Hero.Mp));
    }
}

public sealed partial class ModSystemTests
{
    [Fact]
    public async Task Strategy_T42RealLoanSeparatesPreRankBenefitAndMovement()
    {
        var session=LinkSession(ranked:true);
        await session.StoryService.ExecuteAsync("lend");
        var party=session.State.Party;
        var u=new BattleUnit("a",party.GetMember("a"),1,new(0,0),rage:3);
        var v=new BattleUnit("c",party.GetMember("c"),2,new(3,0));
        var hit=new DamageStage(new("zero",[new("add",10)]),
            BattleDamageSpec.Ordinary with { Mitigation=BattleMitigation.True });
        u.Character.Definition.BindRules(new CharacterRules
        {
            Stats=Array.Empty<StatBinding>().ToLookup(s=>s.Stat),
            DamagePlans=new Dictionary<string,SkillDamagePlan> { ["circle"]=new("hit",[hit]) }
        });
        var rules = new BattleStrategy("sample",Weights:new(Move:2,Borrowed:2.5),
            Rank:new(1.078125,0.0625,1,1,10,false,new(Star:3)));
        var state=BattleEngineTests.PassField(u,[v],[rules],true);
        var engine=new BattleEngine();
        var generator=new BattleTurnCandidateGenerator(engine);
        var rows=generator.Generate(state,u.Id).Where(c=>c.Plan.Snapshot?.Skill?.Id=="circle" &&
            c.Plan.MainAction.TargetPosition==v.Position && c.Plan.MoveDestination==new GridPosition(1,0)).ToArray();
        var own=rows.Single(x=>x.Plan.Snapshot!.Skill!.Loan==null).Plan;
        var loan=rows.Single(x=>x.Plan.Snapshot!.Skill!.Loan!=null).Plan;
        Assert.Equal(75,own.Assessment!.Rank);
        Assert.Equal(750,loan.Assessment!.Rank);
        Assert.Equal((10d,25d),(own.Assessment.Effect,loan.Assessment.Effect));
        Assert.Equal((-2d,-2d),(own.Assessment.Movement,loan.Assessment.Movement));
        Assert.Equal((8d,23d),(own.Assessment.Total,loan.Assessment.Total));
        Assert.True(BattleCandidatePlanner.IsCurrent(engine,state,loan,[]));
        party.AllowSkill("b","circle",false);
        Assert.False(BattleCandidatePlanner.IsCurrent(engine,state,loan,[]));
        Assert.True(BattleCandidatePlanner.IsCurrent(engine,state,own,[]));
        Assert.Equal(3,u.Rage);
    }

    private static ModContentInput StrategyPack(string rows, bool candidates=true) =>
        EncounterPack(SimplePools,settings:"\"deployment\":{},"+(candidates?"\"candidates\":{},":"")+
            "\"strategy\":"+rows+",") with { EnableCandidates=true, EnableStrategy=true };

    [Theory]
    [InlineData("1.6",false,false)]
    [InlineData("1.7",true,false)]
    [InlineData("1.7",false,true)]
    public void Strategy_OnlyRequiredVersionUnlocksStrategy(string version,bool optional,bool enabled)
    {
        var manifest=CreateContext(CreateTempProjectDataRoot(),"yard",ModType.Game).Manifest with
            { Capabilities=[new("battle.modes",version,optional)] };
        Assert.Equal(enabled,ModCapabilities.RequestsStrategy(manifest));
    }

    [Fact]
    public void Strategy_PermissionAtDefinitionAndStoryAndInheritedEntry()
    {
        var pack=StrategyPack("""[{"id":"guard","post":{"x":4,"y":1},"weights":{"guard":8},"tie":"shortest"}]""");
        var loader=new JsonContentLoader();
        var repo=loader.LoadFromMods([TableBase,pack]);
        var row=Assert.Single(repo.BattleEntries["raid"].Parameters.Strategy!);
        Assert.Equal("guard",row.Id);
        Assert.Equal(8,row.Scale.Guard);
        Assert.Equal(new GridPosition(4,1),row.Post);
        Assert.Same(row,repo.BattleEntries["siege"].Parameters.Strategy!.Single());
        Assert.Contains("1.7",Assert.Throws<ContentLoadException>(()=>
            loader.LoadFromMods([TableBase,pack with {EnableStrategy=false}])).Message);
        var dir=CreateSparseAddonDirectory();
        WriteStory(dir,"other.story",CampStory);
        var reader=new ModContentInput("other",dir,false)
            {EnableBattleModes=true,EnableDeployment=true,EnableEncounter=true,EnableStoryFlow=true,EnableCandidates=true};
        Assert.Contains("1.7",Assert.Throws<InvalidOperationException>(()=>
            loader.LoadFromMods([TableBase,pack,reader])).Message);
        loader.LoadFromMods([TableBase,pack,reader with {EnableStrategy=true}]);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[null]")]
    [InlineData("""[{"id":"bad","weights":{"damage":-1}}]""")]
    [InlineData("""[{"id":"bad","weights":{"damage":1000001}}]""")]
    [InlineData("""[{"id":"bad","actor":"character:unknown"}]""")]
    [InlineData("""[{"id":"bad","focus":"team:0"}]""")]
    [InlineData("""[{"id":"bad","phase":"unknown"}]""")]
    [InlineData("""[{"id":"bad","protect":"member:"}]""")]
    [InlineData("""[{"id":"bad","post":{"x":11,"y":1}}]""")]
    [InlineData("""[{"id":"bad","protect":"member:a","post":{"x":1,"y":1}}]""")]
    [InlineData("""[{"id":"bad","tie":"random"}]""")]
    [InlineData("""[{"id":"bad","weights":{"intercept":1}}]""")]
    [InlineData("""[{"id":"bad","weights":{"focus":1}}]""")]
    [InlineData("""[{"id":"bad","weights":{"distance":1}}]""")]
    [InlineData("""[{"id":"same","actor":"team:1"},{"id":"same","actor":"team:2"}]""")]
    [InlineData("""[{"id":"any"},{"id":"never","actor":"team:1"}]""")]
    [InlineData("""[{"id":"bad","rank":{"shape":{"plus":-4}}}]""")]
    [InlineData("""[{"id":"bad","medicine":{"mpDivisor":0}}]""")]
    [InlineData("""[{"id":"bad","specialBase":{"skill":"missing"}}]""")]
    [InlineData("""[{"id":"bad","weights":{"unknown":2}}]""")]
    public void Strategy_InvalidConfigRejected(string rows) =>
        Assert.Throws<ContentLoadException>(()=>new JsonContentLoader().LoadFromMods([TableBase,StrategyPack(rows)]));

    [Fact]
    public void Strategy_RequiresCandidatePolicy() =>
        Assert.Contains("candidates",Assert.Throws<ContentLoadException>(()=>new JsonContentLoader()
            .LoadFromMods([TableBase,StrategyPack("""[{"id":"guard"}]""",false)])).Message);
}
