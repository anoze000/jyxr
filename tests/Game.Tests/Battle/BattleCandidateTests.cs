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
    private static BattleCandidateRules Clinic(bool move = false, BattleFallback fallback = BattleFallback.Rest) =>
        new(move, true, true, true, true, new HashSet<string> { "mist" }, fallback);

    internal static BattleState ClinicField(BattleCandidateRules rules, BattleUnit actor, params BattleUnit[] units)
    {
        var p = new BattleModeParameters(null,null,null,new Dictionary<string, Game.Expressions.ExpressionValue>())
            { Candidates = rules };
        actor.ActionGauge = 100;
        var state = new BattleState(new BattleGrid(8,5), [actor,..units], new()
        {
            Instance = new(Guid.NewGuid(),1,new("clinic","clinic","map","one",p)),
            DeployedMemberUnits = new HashSet<string> { actor.Id }
        });
        Assert.True(new BattleEngine().BeginAction(state,actor.Id).Success);
        return state;
    }

    private sealed class NoDecisionDraw : IRandomService
    {
        public double NextDouble() => throw new InvalidOperationException("AI roll");
        public int NextInt(int minInclusive,int maxExclusive) => throw new InvalidOperationException("AI roll");
    }

    [Theory]
    [InlineData("mp")]
    [InlineData("disabled")]
    [InlineData("cooldown")]
    [InlineData("target")]
    [InlineData("team")]
    [InlineData("closed")]
    [InlineData("reissued")]
    public void Candidate_RejectsStaleOrUnaffordableAttack(string reason)
    {
        var u = StageCaster([Direct(10)]);
        var v = LifeTarget(80,0);
        var field = ClinicField(Clinic(),u,v,CreateUnit("third",2,new(7,4)));
        var engine = new BattleEngine(random:new NoDecisionDraw());
        var generator = new BattleTurnCandidateGenerator(engine);
        var plan = Assert.Single(generator.Generate(field,u.Id)).Plan;
        Assert.Same(v,Assert.Single(plan.Snapshot!.Targets).Unit);
        Assert.True(BattleCandidatePlanner.IsCurrent(engine,field,plan,[]));
        Assert.Equal((40,80,0),(u.Mp,v.Hp,u.Character.ExternalSkills.Single().CurrentCooldown));
        switch (reason)
        {
            case "mp": u.SpendMp(40); break;
            case "disabled": u.AddDisabledSkill("echo"); break;
            case "cooldown": u.Character.ExternalSkills.Single().CurrentCooldown=1; break;
            case "target": v.TakeDamage(80); break;
            case "team": Assert.True(field.TryChangeTeam(v.Id,1)); break;
            case "closed": field.CloseStage(); break;
            case "reissued":
                Assert.True(engine.EndAction(field,u.Id).Success);
                u.ActionGauge=100;
                Assert.True(engine.BeginAction(field,u.Id).Success);
                break;
        }
        Assert.False(BattleCandidatePlanner.IsCurrent(engine,field,plan,[]));
        if (reason is not ("reissued" or "closed"))
            Assert.Equal(BattleMainActionKind.Rest,Assert.Single(generator.Generate(field,u.Id)).Plan.MainAction.Kind);
    }

    [Fact]
    public void Candidate_RejectsOccupiedLandingAndUsesMoveBudgetOnlyOnce()
    {
        var u=StageCaster([Direct(8)]);
        var v=CreateUnit("foe",2,new(4,1));
        var friend=CreateUnit("friend",1,new(1,1));
        var field=ClinicField(Clinic(true),u,v,friend);
        var engine=new BattleEngine();
        var generator=new BattleTurnCandidateGenerator(engine);
        var all=generator.Generate(field,u.Id).ToList();
        Assert.DoesNotContain(all,c=>c.Plan.MoveDestination==friend.Position);
        var plan=all.First(c=>c.Plan.MoveDestination==new GridPosition(2,1)).Plan;
        Assert.True(BattleCandidatePlanner.IsCurrent(engine,field,plan,[]));
        Assert.True(BattleSpace.Displace(field,u,friend,new(1)).Success);
        Assert.False(BattleCandidatePlanner.IsCurrent(engine,field,plan,[]));
        Assert.True(engine.MoveTo(field,u.Id,new(0,0)).Success);
        Assert.All(generator.Generate(field,u.Id),row=>Assert.Equal(u.Position,row.Plan.MoveDestination));
    }

    [Fact]
    public void Candidate_EmptyCenterRetainsAllVictimsAndChecksSideAgain()
    {
        var u=StageCaster([Direct(10)],area:true);
        var near=LifeTarget(80,0);
        var far=CreateUnit("other",2,new(3,1));
        var field=ClinicField(Clinic(),u,near,far);
        var engine=new BattleEngine();
        var plan=new BattleTurnCandidateGenerator(engine).Generate(field,u.Id)
            .Single(c=>c.Plan.MainAction.TargetPosition==new GridPosition(2,1)).Plan;
        Assert.Equal(2,plan.Snapshot!.Targets.Count);
        Assert.True(field.TryChangeTeam(far.Id,1));
        Assert.False(BattleCandidatePlanner.IsCurrent(engine,field,plan,[]));
        Assert.Equal(40,u.Mp);
    }

    [Fact]
    public void Candidate_UsesOccupiedCenterRestriction()
    {
        var u=StageCaster([Direct(10)],area:true,space:new("echo",new(RequireOccupied:true)));
        var v=LifeTarget(80,0);
        var field=ClinicField(Clinic(),u,v);
        var plans=new BattleTurnCandidateGenerator(new()).Generate(field,u.Id).ToList();
        Assert.Contains(plans,x=>x.Plan.MainAction.TargetPosition==v.Position);
        Assert.DoesNotContain(plans,x=>x.Plan.MainAction.TargetPosition==new GridPosition(2,1));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Candidate_HealingAndAttackCoexistWithoutUsingRandom(bool support,bool full)
    {
        var heal=new SpecialSkillDefinition("heal","heal","",SpecialSkillIntent.Support,"",0,
            new SkillCostDefinition(2,0),new SkillTargetingDefinition(CanCastAtSelf:true,CanImpactSelf:true,CastSize:2),
            "","",null,[],[new AddHpBattleEffectDefinition(new TargetBattleUnitSelectorDefinition(),100)]);
        var strike=TestContentFactory.CreateExternalSkill("strike",powerBase:10,castSize:2,
            impactType:SkillImpactType.SingleTarget,impactSize:0);
        var u=CreateUnit("healer",1,new(1,1),specialSkills:[heal],externalSkills:[new(strike,1)]);
        var friend=CreateUnit("friend",1,new(2,1),hp:full?100:10);
        var enemy=CreateUnit("enemy",2,new(1,2),hp:1);
        var field=ClinicField(Clinic() with { Support=support },u,friend,enemy);
        var engine=new BattleEngine(random:new NoDecisionDraw());
        var all=new BattleTurnCandidateGenerator(engine).Generate(field,u.Id).ToList();
        Assert.Contains(all,c=>c.Plan.MainAction.SkillId=="strike");
        var heals=all.Where(c=>c.Plan.MainAction.SkillId=="heal").ToList();
        if (!support || full) Assert.Empty(heals);
        else
        {
            var plan=Assert.Single(heals).Plan;
            Assert.Same(friend,Assert.Single(plan.Snapshot!.Targets).Unit);
            Assert.Equal(30,u.Mp);
            friend.RestoreHp(100);
            Assert.False(BattleCandidatePlanner.IsCurrent(engine,field,plan,[]));
        }
    }

    [Fact]
    public void Candidate_SelfCastCapturesIndependentTargets()
    {
        var slow=new SpecialSkillDefinition("slow","slow","",SpecialSkillIntent.Offensive,"",0,
            new SkillCostDefinition(),new SkillTargetingDefinition(CanCastAtSelf:true,CastSize:0),"","",null,[],
            [new SetActionGaugeBattleEffectDefinition(new AllEnemiesBattleUnitSelectorDefinition(),0)]);
        var u=CreateUnit("actor",1,new(1,1),specialSkills:[slow]);
        var first=CreateUnit("first",2,new(6,4));
        var last=CreateUnit("last",2,new(7,4));
        first.ActionGauge=last.ActionGauge=50;
        var field=ClinicField(Clinic(),u,first,last);
        var engine=new BattleEngine(random:new NoDecisionDraw());
        var plan=Assert.Single(new BattleTurnCandidateGenerator(engine).Generate(field,u.Id)).Plan;
        Assert.Equal(u.Position,plan.MainAction.TargetPosition);
        Assert.Equal(2,plan.Snapshot!.Targets.Count);
        last.TakeDamage(100);
        Assert.False(BattleCandidatePlanner.IsCurrent(engine,field,plan,[]));
    }

    [Theory]
    [InlineData("full")]
    [InlineData("dead")]
    [InlineData("enemy")]
    [InlineData("cooldown")]
    [InlineData("removed")]
    [InlineData("revision")]
    [InlineData("replaced")]
    [InlineData("defect")]
    public void Candidate_ProjectsMedicineAndRejectsStaleRecipientsOrStock(string reason)
    {
        var u=Doctor();
        var v=CreateUnit("ally",1,new(3,1),hp:50);
        var near=CreateUnit("near",1,new(1,1),hp:30);
        var field=ClinicField(Clinic(),u,v,near,CreateUnit("foe",2,new(7,4)));
        var engine=new BattleEngine(random:new NoDecisionDraw());
        var stack=new StackInventoryEntry(3,Mist(),2);
        var bag=new List<InventoryEntry>{stack};
        var generator=new BattleTurnCandidateGenerator(engine,inventory:()=>bag);
        var plan=generator.Generate(field,u.Id).Single(x=>x.Plan.MainAction.TargetPosition==new GridPosition(2,1)).Plan;
        var manual=BattleItemTargeting.Plan(field,u,stack.Definition,plan.MainAction.TargetPosition!.Value);
        Assert.Equal(manual.PreviewIds,plan.Snapshot!.Targets.Select(t=>t.Unit.Id));
        Assert.True(BattleCandidatePlanner.IsCurrent(engine,field,plan,bag));
        Assert.Equal((50,30,2,0),(v.Hp,near.Hp,stack.Quantity,v.ItemCooldown));
        switch (reason)
        {
            case "full": v.RestoreHp(50); break;
            case "dead": v.TakeDamage(50); break;
            case "enemy": Assert.True(field.TryChangeTeam(v.Id,2)); break;
            case "cooldown": v.AddItemCooldown(2); break;
            case "removed": bag.Clear(); break;
            case "revision": stack.RemoveQuantity(1); stack.AddQuantity(1); break;
            case "replaced": bag[0]=new StackInventoryEntry(3,stack.Definition,2); break;
            case "defect": Assert.True(field.TryChangeTeam(u.Id,2)); break;
        }
        Assert.False(BattleCandidatePlanner.IsCurrent(engine,field,plan,bag));
        Assert.Equal(2,stack.Quantity);
    }

    [Theory]
    [InlineData("enemy")]
    [InlineData("guest")]
    [InlineData("forbidden")]
    [InlineData("empty")]
    [InlineData("nonMedic")]
    public void Candidate_BagIsNotAGlobalResource(string mode)
    {
        var u=mode=="nonMedic"?CreateUnit("guest",1,new(0,1)):Doctor();
        var other=CreateUnit("ally",1,new(1,1),hp:20);
        var foe=CreateUnit("foe",2,new(2,1),hp:20);
        var rules=mode=="forbidden"?Clinic() with {Items=new HashSet<string>()}:Clinic();
        var actor=mode=="guest"?other:mode=="enemy"?foe:u;
        var field=ClinicField(rules,mode=="guest"?u:actor,
            new[]{u,other,foe}.Where(x=>x!=(mode=="guest"?u:actor)).ToArray());
        var engine=new BattleEngine(random:new NoDecisionDraw());
        if (mode=="guest")
        {
            Assert.True(engine.EndAction(field,u.Id).Success);
            actor.ActionGauge=100;
            Assert.True(engine.BeginAction(field,actor.Id).Success);
        }
        var generator=new BattleTurnCandidateGenerator(engine,inventory:()=>mode=="empty"?[]:[new StackInventoryEntry(1,Mist(),1)]);
        var plan=new BasicEnemyBattleAgent(generator,new BattleAiPolicyResolver(_=>10)).Decide(field,actor.Id);
        Assert.Equal(BattleMainActionKind.Rest,plan.MainAction.Kind);
    }

    [Theory]
    [InlineData(BattleFallback.Rest)]
    [InlineData(BattleFallback.End)]
    [InlineData(BattleFallback.MoveRest)]
    public void Candidate_NoLegalActionUsesDeclaredFallback(BattleFallback fallback)
    {
        var u=CreateUnit("actor",1,new(0,1));
        var field=ClinicField(Clinic(true,fallback),u,CreateUnit("foe",2,new(7,1)));
        var engine=new BattleEngine(random:new NoDecisionDraw());
        var plan=new BasicEnemyBattleAgent(new(engine),new BattleAiPolicyResolver(_=>10)).Decide(field,u.Id);
        Assert.Equal(fallback==BattleFallback.MoveRest,plan.MoveDestination!=u.Position);
        Assert.Equal(fallback==BattleFallback.End?BattleMainActionKind.End:BattleMainActionKind.Rest,plan.MainAction.Kind);
        Assert.True(BattleCandidatePlanner.IsCurrent(engine,field,plan,[]));
    }

    [Theory]
    [InlineData("use")]
    [InlineData("cooldown")]
    [InlineData("removed")]
    [InlineData("switched")]
    [InlineData("replaced")]
    [InlineData("ended")]
    public async Task Candidate_ArrivalRechecksBagAndSubmitsOnce(string cause)
    {
        var item=new NormalItemDefinition { Id="mist",Name="mist",Type=ItemType.Consumable,
            ConsumeOnUse=true,UseEffects=[new AddHpItemUseEffectDefinition(20)] };
        var session=new GameSession(new GameState(),TestContentFactory.CreateRepository(items:[item]));
        var stack=session.InventoryService.AddItem(item,2);
        var scene=new ControlScene(auto:true,candidates:Clinic(true,BattleFallback.End) with { Ordinary=false })
        {
            Session=session,
            Pick=s=>
            {
                var generator=new BattleTurnCandidateGenerator(s.Engine,inventory:()=>s.InventoryEntries);
                var landing=s.State.CurrentAction!.HasMoved?s.Hero.Position:s.Landing;
                return generator.Generate(s.State,s.Hero.Id).Single(x=>x.Plan.MoveDestination==landing).Plan;
            }
        };
        var flow=new BattleFlowStateMachine(scene);
        var run=flow.StartAsync();
        Assert.Equal((1,0,2),(scene.Moves,scene.Items,stack.Quantity));
        switch (cause)
        {
            case "removed": session.InventoryService.RemoveItem(item,2); break;
            case "cooldown": scene.Hero.AddItemCooldown(2); break;
            case "switched": await flow.DispatchAsync(new BattleUiIntent.ToggleAutoBattle()); break;
            case "replaced":
                session.InventoryService.RemoveItem(item,2);
                stack=session.InventoryService.AddItem(item,2);
                break;
            case "ended": scene.State.CloseStage(); break;
        }
        scene.HoldMove.SetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        var used=cause is "use" or "replaced";
        Assert.Equal(used?1:0,scene.Items);
        Assert.Equal(used?220:200,scene.Hero.Hp);
        if (cause!="removed") Assert.Equal(used?1:2,stack.Quantity);
        Assert.Equal(cause is "replaced" or "removed" or "cooldown"?2:1,scene.Choices);
        Assert.Equal((1,0,0),(scene.Moves,scene.Casts,scene.Rests));
        Assert.Equal(cause is "switched" or "ended"?0:1,scene.Ends);
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("cooldown")]
    [InlineData("mp")]
    [InlineData("disabled")]
    [InlineData("rejected")]
    public async Task Candidate_ArrivalDoesNotSpendTwiceOrMoveAgain(string cause)
    {
        var scene=new ControlScene(auto:true,candidates:Clinic(true))
        {
            FailMove=cause=="rejected",
            Pick=s=>new BattleTurnCandidateGenerator(s.Engine).Generate(s.State,s.Hero.Id)
                .Single(x=>x.Plan.MoveDestination==s.Landing).Plan
        };
        scene.HoldSkill.SetResult();
        var run=new BattleFlowStateMachine(scene).StartAsync();
        Assert.Equal(1,scene.Moves);
        if (cause=="mp") scene.Hero.SpendMp(40);
        if (cause=="disabled") scene.Hero.AddDisabledSkill("echo");
        if (cause=="cooldown") scene.Hero.Character.ExternalSkills.Single().CurrentCooldown=2;
        scene.HoldMove.SetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal((1,1),(scene.Moves,scene.Ends));
        Assert.Equal(cause=="valid"?(1,0):(0,1),(scene.Casts,scene.Rests));
        Assert.Equal(cause is "mp" or "disabled" or "cooldown"?2:1,scene.Choices);
        if (cause=="valid") Assert.Equal(37,scene.Hero.Mp);
    }
}

public sealed partial class ModSystemTests
{
    private static ModContentInput ClinicPack(string rules) =>
        EncounterPack(SimplePools,settings:"\"deployment\":{},\"candidates\":"+rules+",")
            with { EnableCandidates = true };

    [Theory]
    [InlineData("1.5",false,false)]
    [InlineData("1.6",true,false)]
    [InlineData("1.6",false,true)]
    public void Candidate_RequiresOptIn(string version,bool optional,bool enabled)
    {
        var manifest=CreateContext(CreateTempProjectDataRoot(),"yard",ModType.Game).Manifest with
            { Capabilities=[new("battle.modes",version,optional)] };
        Assert.Equal(enabled,ModCapabilities.RequestsCandidates(manifest));
    }

    [Theory]
    [InlineData("{\"fallback\":\"skip\"}")]
    [InlineData("{\"move\":false,\"fallback\":\"moveRest\"}")]
    [InlineData("{\"items\":[\"missing\"]}")]
    [InlineData("{\"items\":[\"healing_potion\",\"healing_potion\"]}")]
    [InlineData("{\"items\":[null]}")]
    public void Candidate_RejectsBadSettings(string rules)
    {
        Assert.Throws<ContentLoadException>(()=>new JsonContentLoader().LoadFromMods([TableBase,ClinicPack(rules)]));
    }

    [Fact]
    public void Candidate_ValidatesPackAndCaller()
    {
        var pack=ClinicPack("""{"items":["healing_potion"],"fallback":"end"}""");
        var loader=new JsonContentLoader();
        var repo=loader.LoadFromMods([TableBase,pack]);
        var settings=repo.BattleEntries["raid"].Parameters.Candidates!;
        Assert.Contains("healing_potion",settings.Items);
        Assert.Equal(BattleFallback.End,settings.Fallback);
        Assert.Contains("1.6",Assert.Throws<ContentLoadException>(()=>
            loader.LoadFromMods([TableBase,pack with {EnableCandidates=false}])).Message);
        var dir=CreateSparseAddonDirectory();
        WriteStory(dir,"other.story",CampStory);
        var reader=new ModContentInput("other",dir,false)
            { EnableBattleModes=true,EnableDeployment=true,EnableEncounter=true,EnableStoryFlow=true };
        Assert.Contains("1.6",Assert.Throws<InvalidOperationException>(()=>
            loader.LoadFromMods([TableBase,pack,reader])).Message);
    }

    [Fact]
    public async Task Candidate_RevocationAndRegrantCannotReuseOldLoan()
    {
        var s=LinkSession();
        await s.StoryService.ExecuteAsync("lend");
        var p=s.State.Party;
        var u=new BattleUnit("a",p.GetMember("a"),1,new(0,0));
        var v=new BattleUnit("c",p.GetMember("c"),2,new(1,0));
        // The companion fixture only defines experience and targeting. Give both copies a real hit.
        Assert.Equal(0,u.Character.ExternalSkills.Single(x=>x.Id=="circle").Power);
        var hit=new DamageStage(new("zero",[new("add",10)]),
            BattleDamageSpec.Ordinary with { Mitigation=BattleMitigation.True });
        u.Character.Definition.BindRules(new CharacterRules
        {
            Stats=Array.Empty<StatBinding>().ToLookup(s=>s.Stat),
            DamagePlans=new Dictionary<string,SkillDamagePlan> { ["circle"]=new("hit",[hit]) }
        });
        var rules=new BattleCandidateRules(false,true,true,true,true,new HashSet<string>(),BattleFallback.Rest);
        var field=BattleEngineTests.ClinicField(rules,u,v);
        var engine=new BattleEngine();
        var generator=new BattleTurnCandidateGenerator(engine);
        var plans=generator.Generate(field,u.Id).Where(c=>c.Plan.Snapshot?.Skill?.Id=="circle" &&
            c.Plan.MainAction.TargetPosition==v.Position).ToList();
        var loan=plans.Single(c=>c.Plan.Snapshot!.Skill!.Loan!=null).Plan;
        var own=plans.Single(c=>c.Plan.Snapshot!.Skill!.Loan==null).Plan;
        Assert.NotEqual(own.MainAction.SkillId,loan.MainAction.SkillId);
        Assert.True(BattleCandidatePlanner.IsCurrent(engine,field,loan,[]));
        p.AllowSkill("b","circle",false);
        Assert.False(BattleCandidatePlanner.IsCurrent(engine,field,loan,[]));
        p.AllowSkill("b","circle",true);
        Assert.False(BattleCandidatePlanner.IsCurrent(engine,field,loan,[]));
        Assert.True(BattleCandidatePlanner.IsCurrent(engine,field,own,[]));
    }
}
