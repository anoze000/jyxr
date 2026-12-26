using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Tests;

// Permanent F36 regression cases. Retain the original Review36_ names for comparison.
public sealed partial class BattleEngineTests
{
    private static HookAffix ReviewReturn() => new()
    {
        Timing = HookTiming.AfterDefeat, Effects = [new ReviveEffect(5000, 5000)],
        Continuation = new() { Limit = 1, Counter = "return", CheckOnly = true }
    };

    [Theory]
    [InlineData(0.1, 200)]
    [InlineData(0.9, 217)]
    public void Review36_RandomRageMustNotPromiseAnUncertainHeal(double sample, int expected)
    {
        var self = new SelfBattleUnitSelectorDefinition();
        var hook = MistHook(HookTiming.AfterSkillCast, new AddRageBattleEffectDefinition(self, 1)) with
        {
            Continuation = new() { OnSuccess = [new AddHpBattleEffectDefinition(self, 17)] }
        };
        var a = StageCaster([Direct(10)], talents:[EventTalent("gift", hook)]);
        a.SetRage(BattleUnit.MaxRage - 1);
        var b = LifeTarget(90, 0);
        var field = ReedField(a, b);
        var engine = new BattleEngine(random: new FixedRandomService(sample));
        var skill = Ready(engine, field);
        var view = engine.PreviewCast(field, a.Id, skill, b.Position);
        Assert.Equal((200, 5, 40), (a.Hp, a.Rage, a.Mp));
        var cast = engine.CastSkill(field, a.Id, skill, b.Position);
        Assert.True(cast.Success);
        Assert.Equal((expected, 6, 37), (a.Hp, a.Rage, a.Mp));
        var quoted = view.Units.SingleOrDefault(u => u.Id == a.Id)?.Hp;
        Assert.True(!view.Resolved && view.Failure == null && view.Unavailable != null,
            $"review: random rage sample={sample}; resolved={view.Resolved}, pending={view.RagePending}, hp={quoted}, actual={a.Hp}. Expected unknown.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Review36_ReturnMustStopTheRemainingOldFollowups(bool singleList)
    {
        var session = EventSession();
        using var lease = session.ModState.Enter("battle");
        var engine = EventEngine(session);
        HookAffix[] hooks = singleList
            ? [MistHook(HookTiming.OnHitConfirmed, new ExtraStrikeBattleHookEffectDefinition(
                new TargetBattleUnitSelectorDefinition(), [0.5,0.5], Chance:100))]
            : [Reaction(HookTiming.OnHitConfirmed, "follow1") with { Priority = 10 },
               Reaction(HookTiming.OnHitConfirmed, "follow2")];
        var a = StageCaster([Direct(10)], Fee(SkillChargePoint.EachHit), talents:[EventTalent("echoes",hooks)]);
        var b = LifeTarget(14, 10, ReviewReturn());
        var field = ReedField(a,b);
        var skill = Ready(engine,field);
        var view = engine.PreviewCast(field,a.Id,skill,b.Position);
        var result = engine.CastSkill(field,a.Id,skill,b.Position);
        SameOutcome(view,field,result);
        var amounts = result.Messages.OfType<BattleFact>().Where(f=>f.Damage!=null).Select(f=>f.Damage!.Amount).ToArray();
        Assert.Equal((1L,37,1,0),(b.LifeGeneration,a.Mp,b.GetAbilityUsageCount("hook:success:return"),field.Fallen.Count));
        Assert.True(b.Hp==50 && amounts.SequenceEqual(new[]{10,4}),
            $"review: list={singleList} old hit must stop; amounts={string.Join(",",amounts)}, returned HP={b.Hp}, expected=50.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Review36_OldCastCannotBillTheRebornCaster(bool returns)
    {
        var session = EventSession();
        using var lease = session.ModState.Enter("battle");
        var engine = EventEngine(session);
        var a = StageCaster([Direct(20),Direct(20)],Fee(SkillChargePoint.EachHit),
            talents:returns ? [EventTalent("return",ReviewReturn())] : []);
        a.TakeDamage(190);
        var b = LifeTarget(100,0,Reaction(HookTiming.OnDamageResolved,"back"));
        var field = ReedField(a,b);
        var skill = Ready(engine,field);
        var view = engine.PreviewCast(field,a.Id,skill,b.Position);
        var cast = engine.CastSkill(field,a.Id,skill,b.Position);
        Assert.True(cast.Success);
        var charges = Payments(cast.Messages).Count(p=>p.Outcome=="charged");
        Assert.Equal(returns ? 1L : 0L, a.LifeGeneration);
        Assert.True(b.Hp==80 && charges==1,
            $"review: returned={returns} hp={a.Hp} mp={a.Mp}, target={b.Hp}, charges={charges}, projected charges={view.Payments.Count(p=>p.Outcome=="charged")}, expected target 80, one charge.");
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 0, 0)]
    [InlineData(0, 4, 0)]
    [InlineData(3, 4, 0)]
    [InlineData(3, 4, 5)]
    public void Review36_PartitionAbsorbAndGuardAcrossTheBoundary(int shift, int shield, int guardCost)
    {
        // Independent arithmetic oracle: constant request, no random mitigation, one recipient.
        foreach (int hp in new[]{1, 2, 28, 29, 30, 31, 99, 100})
        foreach (int debt in new[]{0,1,4,5,27,28,29,30,31,35,36,37,100,120})
        foreach (int bank in new[]{0,5})
        {
            var hooks = new List<HookAffix>{ReedGuard(cost:guardCost)};
            if(shift>0) hooks.Add(Settle(new RouteDamageEffect(new AllAlliesBattleUnitSelectorDefinition(false),Cap:shift),40));
            var a=StageCaster([Direct(debt)],Fee(SkillChargePoint.Success),
                talents:[EventTalent("drain",Settle(new ResourceFlowEffect("hp",new("actual",0.5))))]);
            var b=LifeTarget(hp,bank,hooks.ToArray());
            if(shield>0)
            {
                var wall=MistStatus(new(){PerSource=true},false,"wall",Settle(new AbsorbDamageEffect(PerUnit:shield,BuffId:"wall")));
                b.TryApplyBuff(new(wall,1,2,b.Id,0));
            }
            var c=CreateUnit("ally",2,new(2,1));
            var field=ReedField(a,b,c);
            var engine=FeeEngine();
            var skill=Ready(engine,field);
            var view=engine.PreviewCast(field,a.Id,skill,b.Position);
            Assert.Equal((hp,bank,40,100,0),(b.Hp,b.Mp,a.Mp,c.Hp,field.Fallen.Count));
            var cast=engine.CastSkill(field,a.Id,skill,b.Position);
            SameOutcome(view,field,cast);
            int incoming=Math.Max(0,debt-shift-shield);
            bool save=hp<30 && incoming>=hp && bank>=guardCost;
            int loss=save ? hp-1 : Math.Min(hp,incoming);
            Assert.Equal((hp-loss,save?bank-guardCost:bank,save?1:0,save),
                         (b.Hp,b.Mp,b.GetAbilityUsageCount(GuardKey),b.HasBuff("reed")));
            Assert.Equal((200+loss/2,loss>0?37:40,100-Math.Min(shift,debt),loss==hp?1:0),
                         (a.Hp,a.Mp,c.Hp,field.Fallen.Count));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2147483646)]
    [InlineData(2147483647)]
    public void Review36_FieldErrorsCannotSplitTheRequiredGuard(int value)
    {
        var session=EventSession();
        using var lease=session.ModState.Enter("battle");
        session.ModState.SetRule("bell:battle",Game.Expressions.ExpressionValue.FromNumber(value));
        var engine=EventEngine(session);
        var a=StageCaster([Direct(29)],Fee(SkillChargePoint.Success));
        var b=LifeTarget(29,20,ReedGuard() with {
            WindowKey="check", EventRule=new(Write:Field("battle","add",1))});
        var state=ReedField(a,b);
        var skill=Ready(engine,state);
        var error=Record.Exception(()=>engine.CastSkill(state,a.Id,skill,b.Position));
        Assert.Null(state.CurrentAction);
        Assert.Null(state.CurrentExecutionScope);
        var written=session.ModState.Read("bell:battle").Number;
        var all=b.Hp==1 && b.Mp==15 && b.HasBuff("reed") && b.GetAbilityUsageCount(GuardKey)==1 && a.Mp==37;
        var none=b.Hp==29 && b.Mp==20 && !b.HasBuff("reed") && b.GetAbilityUsageCount(GuardKey)==0 && a.Mp==40;
        if(value!=int.MaxValue)
        {
            Assert.Null(error);
            Assert.True(all);
            Assert.Equal(value+1,written);
            return;
        }
        Assert.Equal(value,written);
        Assert.True(none || all,
            $"review: field={written}, error={error?.GetType().Name}, hp={b.Hp}, mp={b.Mp}, ward={b.HasBuff("reed")}, used={b.GetAbilityUsageCount(GuardKey)}, attacker MP={a.Mp}.");
    }

    [Fact]
    public void Review36_T11_ThreeTargetsPayOnceAfterTenViews()
    {
        (int mp,int[] hp,int draws,int receipt) Play(int previews)
        {
            var art=TestContentFactory.CreateExternalSkill("r_three",mpCost:10,powerBase:1,
                castSize:4,impactType:SkillImpactType.Plus,impactSize:1);
            var a=CreateUnit("actor",1,new(0,1),maxMp:15,externalSkills:[new InitialExternalSkillEntryDefinition(art,1)]);
            a.Character.Definition.BindRules(new CharacterRules
            {
                Stats=Array.Empty<StatBinding>().ToLookup(x=>x.Stat),
                Budgets=new Dictionary<string,SkillBudget>{{"r_three",Fee(SkillChargePoint.Cast)}},
                DamagePlans=new Dictionary<string,SkillDamagePlan>{{"r_three",new("r_triple",[Direct(7)])}}
            });
            var foes=Enumerable.Range(0,3).Select(i=>CreateUnit("b"+i,2,new(2,i))).ToArray();
            var state=ReedField(a,foes[0],foes[1],foes[2]);
            var rng=new HookDraws(0.4);
            var engine=new BattleEngine(random:rng);
            var skill=Ready(engine,state);
            int before=rng.Count;
            for(int i=0;i<previews;i++)
            {
                var view=engine.PreviewCast(state,a.Id,skill,foes[1].Position);
                Assert.True(view.Resolved);
                Assert.Equal(5,view.Units.Single(x=>x.Id=="actor").Mp);
                Assert.Equal((15,before,0),(a.Mp,rng.Count,skill.CurrentCooldown));
            }
            var result=engine.CastSkill(state,a.Id,skill,foes[1].Position);
            Assert.True(result.Success);
            Assert.False(engine.CastSkill(state,a.Id,skill,foes[1].Position).Success);
            return(a.Mp,foes.Select(b=>b.Hp).ToArray(),rng.Count,Payments(result.Messages).Count(x=>x.Outcome=="charged"));
        }
        var direct=Play(0);
        var viewed=Play(10);
        Assert.Equal((5,direct.draws,1),(viewed.mp,viewed.draws,viewed.receipt));
        Assert.Equal(new[]{93,93,93},viewed.hp);
        Assert.Equal(direct.hp,viewed.hp);
        Assert.Equal((direct.mp,direct.receipt),(viewed.mp,viewed.receipt));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Review36_T3658_RejectedCastThenCommit(int previews)
    {
        var gift=MistStatus(new(){IgnoreResistance=true},true,"echo-mark");
        var attack=StageCaster([Direct(15),Direct(15)],Fee(SkillChargePoint.EachHit,1),
            talents:[EventTalent("drain",Settle(new ResourceFlowEffect("hp",new("actual",0.5))))],
            buffs:[new SkillBuffDefinition(gift,1,3,100)]);
        var victim=LifeTarget(55,10);
        var field=ReedField(attack,victim);
        var engine=FeeEngine();
        var skill=Ready(engine,field);
        for(int i=0;i<previews;i++)
        {
            var view=engine.PreviewCast(field,attack.Id,skill,victim.Position);
            Assert.True(view.Resolved);
            Assert.Equal(207,view.Units.Single(u=>u.Id==attack.Id).Hp);
            Assert.False(victim.HasBuff("echo-mark"));
        }
        Assert.False(engine.CastSkill(field,attack.Id,skill,new(6,5)).Success);
        Assert.Equal((200,40,55,0),(attack.Hp,attack.Mp,victim.Hp,skill.CurrentCooldown));
        var result=engine.CastSkill(field,attack.Id,skill,victim.Position);
        Assert.True(result.Success);
        Assert.Equal((207,37,40,1),(attack.Hp,attack.Mp,victim.Hp,victim.TryGetBuff("echo-mark")!.Level));
        Assert.Single(Payments(result.Messages),p=>p.Outcome=="charged");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Review36_OnlyCompleteTurnsConsumeTheExampleWard(bool stun)
    {
        var a = StageCaster([Direct(29)]);
        var b = LifeTarget(29,20,ReedGuard());
        var state = ReedField(a,b);
        var engine = FeeEngine();
        LifeHit(state,b,engine);
        Assert.Equal(2,b.TryGetBuff("reed")!.RemainingTurns);
        // F34 general actionEnd timers still tick on a skipped action.
        b.TryApplyBuff(new(MistStatus(new(){Clock="actionEnd"},id:"clock"),1,3,b.Id,state.ActionSerial));
        if (stun)
            b.TryApplyBuff(new(new BuffDefinition{ Id="晕眩", Name="Stun", IsDebuff=true },1,3,a.Id,state.ActionSerial));
        var turns = new List<int>{2};
        for (int i=0; i<2; ++i)
        {
            b.ActionGauge=100;
            var start=engine.BeginAction(state,b.Id);
            Assert.True(start.Success);
            Assert.Equal(stun,start.Messages.OfType<BattleFact>().Any(f=>f.Kind==BattleFactKind.ActionSkipped));
            if (!stun) Assert.True(engine.EndAction(state,b.Id).Success);
            Assert.Null(state.CurrentAction);
            turns.Add(b.TryGetBuff("reed")?.RemainingTurns ?? 0);
        }
        Assert.Equal(1,b.TryGetBuff("clock")!.RemainingTurns);
        Assert.Equal(1,b.GetAbilityUsageCount(GuardKey));
        Assert.True(turns.SequenceEqual(stun ? new[]{2,2,2} : new[]{2,1,0}),
            $"review: skipped={stun}, ward turns={string.Join(",",turns)}, ordinary actionEnd=1.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Review36_NewCommandAfterReturnHasANewTarget(bool early)
    {
        var a = StageCaster([Direct(10),Direct(10)]);
        var b = LifeTarget(early?10:20,10,ReviewReturn());
        var state = ReedField(a,b);
        var engine=FeeEngine();
        var before=LifeHit(state,b,engine);
        Assert.Equal(early?1:2,before.Count(f=>f.Damage!=null));
        Assert.Equal((1L,50,37),(b.LifeGeneration,b.Hp,a.Mp));
        var after=LifeHit(state,b,engine);
        Assert.Equal(2,after.Count(f=>f.Damage!=null));
        Assert.Equal((1L,30,34),(b.LifeGeneration,b.Hp,a.Mp));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Review36_CombinedBudgetWindowAndGeometry(bool live)
    {
        var session=EventSession();
        using var lease=session.ModState.Enter("battle");
        var engine=EventEngine(session);
        var success = CountAt(HookTiming.OnHitConfirmed,"confirm","battle") with
        {
            Conditions=[Group("any",new DamagePositiveBattleHookConditionDefinition(),
                new ChanceBattleHookConditionDefinition(0.25))],
            EventRule = new(Write:Field("battle","add",1),Chain:new()),
            Effects=[new ReactionStrikeBattleEffectDefinition(0.5)],
            Continuation=new(){CheckOnly=true,Counter="credit",Limit=1}
        };
        var a=StageCaster([Direct(10),Direct(10)],Fee(SkillChargePoint.EachHit),
            talents:[EventTalent("combo",success)],space:new("shove",new(Live:live),Move:new(1)));
        var b=LifeTarget(50,10);
        var field=ReedField(a,b);
        var skill=Ready(engine,field);
        var view=engine.PreviewCast(field,a.Id,skill,b.Position);
        Assert.Equal(0,session.ModState.Read("bell:battle").Number);
        Assert.Equal((40,50,1),(a.Mp,b.Hp,b.Position.X));
        var result=engine.CastSkill(field,a.Id,skill,b.Position);
        SameOutcome(view,field,result);
        Assert.Equal((37,35,2),(a.Mp,b.Hp,b.Position.X));
        Assert.Equal(1,session.ModState.Read("bell:battle").Number);
        Assert.Equal(1,a.GetAbilityUsageCount("hook:success:credit"));
        Assert.Single(Payments(result.Messages),p=>p.Outcome=="charged");
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(0.9)]
    public void Review36_RandomRageWithoutDownstreamReadDoesNotAffectHp(double sample)
    {
        var a=StageCaster([Direct(10)],Fee(SkillChargePoint.EachHit));
        a.SetRage(5);
        var b=LifeTarget(50,10);
        var state=ReedField(a,b);
        var engine=new BattleEngine(random:new FixedRandomService(sample));
        var skill=Ready(engine,state);
        var view=engine.PreviewCast(state,a.Id,skill,b.Position);
        Assert.True(view.RagePending);
        SameOutcome(view,state,engine.CastSkill(state,a.Id,skill,b.Position));
        Assert.Equal((200,37,40),(a.Hp,a.Mp,b.Hp));
    }
}

public sealed partial class ModSystemTests
{
    private sealed class ReviewDraw(double value) : Game.Core.Abstractions.IRandomService
    {
        public double NextDouble()=>value;
        public int NextInt(int minInclusive,int maxExclusive)=>minInclusive;
    }

    [Theory]
    [InlineData("chase")]
    [InlineData("counter")]
    [InlineData("rage")]
    [InlineData("stun")]
    [InlineData("plain")]
    [InlineData("field")]
    [InlineData("valid")]
    public void Review36_PackagePath(string variant)
    {
        var root=CreateTempProjectDataRoot();
        var dir=Path.Combine(root.ModsDirectoryPath,"review");
        var data=Path.Combine(dir,"data");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(dir,"mod.json"),"""
            {"id":"review","name":"战斗联验","version":"1","type":"addon","saveImpact":"structural","dependencies":[],
             "capabilities":[{"id":"rules.foundation","minVersion":"1.8"},{"id":"rules.windows","minVersion":"1.2"},
              {"id":"state.scoped","minVersion":"1.0"}],
             "states":[{"key":"count","scope":"battle","type":"int","initial":0,"writer":"rule"}]}
            """);
        void Write(string name,string body)=>File.WriteAllText(Path.Combine(data,name+".json"),body);
        Write("talents","""
            [
              {"id":"r_back","name":"复起","description":"首次阵亡复起","point":0,"affixes":[
                {"type":"hook","timing":"AfterDefeat","effects":[{"type":"revive","hpRate":5000,"mpRate":5000}],
                 "continuation":{"checkOnly":true,"limit":1,"counter":"r_back"}}]},
              {"id":"r_echo","name":"追击","description":"追击两次","point":0,"affixes":[
                {"type":"hook","timing":"OnHitConfirmed","effects":[{"type":"extra_strike","chance":100,
                  "target":{"type":"target"},"damageFactors":[0.5,0.5]}]}]},
              {"id":"r_counter","name":"反击","description":"每受击反击","point":0,"affixes":[
                {"type":"hook","timing":"OnDamageResolved","windowKey":"r_reply","eventRule":{"chain":{}},
                 "effects":[{"type":"reaction_strike","factor":0.5}],"continuation":{"checkOnly":true}}]},
              {"id":"r_gain","name":"行气","description":"增怒成功后回血","point":0,"affixes":[
                {"type":"hook","timing":"AfterSkillCast","effects":[{"type":"add_rage","target":{"type":"self"},"value":1}],
                 "continuation":{"onSuccess":[{"type":"add_hp","target":{"type":"self"},"value":17}]}}]},
              {"id":"r_guard","name":"场次保护","description":"护体记次","point":0,"affixes":[
                {"type":"hook","timing":"BeforeLethalDamage","windowKey":"r_field",
                 "eventRule":{"write":{"key":"review:count","op":"add","value":1}},
                 "effects":[{"type":"lethal_guard","id":"r_bound","mode":"limit","mpCost":5,
                  "below":3000,"hp":1,"requiredBuff":{"buffId":"r_ice","duration":2}}],
                 "continuation":{"checkOnly":true,"counter":"r_field","limit":1}}]},
              {"id":"r_live","name":"保命","description":"护体","point":0,"affixes":[
                {"type":"hook","timing":"BeforeLethalDamage","effects":[{"type":"lethal_guard","id":"r_save",
                 "mode":"limit","below":3000,"hp":1,"requiredBuff":{"buffId":"r_ice","duration":2}}],
                 "continuation":{"checkOnly":true,"counter":"r_live","limit":1}}]}
            ]
            """);
        Write("buffs","""
            [{"id":"r_ice","name":"保护","isDebuff":false,"buffRules":{"clock":"actionEnd",
               "skipCurrentAction":true,"damageImmunity":["Skill","ExtraStrike"]}}]
            """);
        Write("external-skills","""
            [{"id":"r_art","name":"试招","cooldown":0,"cost":{"mp":3,"rage":0},
              "targeting":{"castSize":3,"impactType":"single","impactSize":0},"powerBase":1,"powerStep":0}]
            """);
        const string hit="""{"channel":"true","hit":"guaranteed","formula":{"start":"zero","steps":[{"op":"add","value":10}]}}""";
        var hits=variant=="counter"?hit+","+hit:hit;
        Write("rule-bindings",$$$"""
            {"budgets":[{"id":"r_fee","skill":"r_art","chargeAt":"eachHit"}],
             "damage":[{"id":"r_segments","skill":"r_art","hits":[{{{hits}}}]}]}
            """);
        var atk=variant switch{"chase"=>"r_echo","counter"=>"r_back","rage"=>"r_gain",_=>null};
        var def=variant switch{"chase"=>"r_back","counter"=>"r_counter","stun"=>"r_live","field" or "valid"=>"r_guard",_=>null};
        var characters=new[]{("r_a",atk),("r_b",def)}.Select(pair=>new
        {
            id=pair.Item1,name=pair.Item1,stats=new{max_hp=100,max_mp=40,speed=30,movement=3},
            externalSkills=Array.Empty<string>(),internalSkills=Array.Empty<string>(),
            talentIds=pair.Item2==null?Array.Empty<string>():new[]{pair.Item2},
            equipmentIds=Array.Empty<string>(),specialSkillIds=Array.Empty<string>()
        });
        Write("characters",System.Text.Json.JsonSerializer.Serialize(characters));
        var main=CreateContext(root,"test-base",ModType.Game) with {ModDirectoryPath=PrimaryModDirectoryPath};
        var mod=ModRegistry.LoadMod(root,dir);
        var m=mod.Manifest;
        var loadout=new ModLoadoutResolver([main,mod]).Resolve(main.ModId,[mod.ModId]);
        var input=new ModContentInput(mod.ModId,dir,false)
        {
            EnableFoundation=m.Capabilities!.Any(x=>x.Id==ModCapabilities.Foundation&&!x.Optional),
            EnableWindows=m.Capabilities!.Any(x=>x.Id==ModCapabilities.RuleWindows&&!x.Optional),
            EnableBattleConditions=ModCapabilities.RequestsBattleConditions(m),
            EnableEffectChains=ModCapabilities.RequestsEffectChains(m),
            EnableBattleEvents=ModCapabilities.RequestsBattleEvents(m),
            BattleFields=ModStateDeclaration.BattleFields(m),
            EnableBattleSpace=ModCapabilities.RequestsBattleSpace(m),
            EnableSkillPayments=ModCapabilities.RequestsSkillPayments(m),
            EnableDamageStages=ModCapabilities.RequestsDamageStages(m),
            EnableSettlement=ModCapabilities.RequestsSettlement(m),
            EnableBuffRules=ModCapabilities.RequestsBuffRules(m),
            EnableGuardRules=ModCapabilities.RequestsGuardRules(m),
            EnableDefeatRules=ModCapabilities.RequestsDefeatRules(m)
        };
        var content=new JsonContentLoader().LoadModContent([TableBase,input]);
        Assert.Empty(loadout.Capabilities.Warnings);
        Assert.Empty(content.Report.Warnings);
        var session=new GameSession(new GameState(),content.Repository,config:content.Config,capabilities:loadout.Capabilities);
        session.PartyService.Join("actor","r_a");
        session.PartyService.Join("victim","r_b");
        var a=new BattleUnit("actor",session.State.Party.GetMember("actor"),1,new(0,1),
            hp:variant=="counter"?5:50,mp:40,rage:5);
        var b=new BattleUnit("victim",session.State.Party.GetMember("victim"),2,new(1,1),
            hp:variant switch{"chase"=>14,"stun" or "field" or "valid"=>10,_=>100});
        session.CharacterService.GrantExternalSkill(a.Character,"r_art",1);
        var skill=a.Character.ExternalSkills.Single(x=>x.Id=="r_art");
        var field=new BattleState(new BattleGrid(5,4),[a,b],new(){
            EnableGuardRules=loadout.Capabilities.UsesGuardRules,EnableDefeatRules=loadout.Capabilities.UsesDefeatRules});
        using var lease=session.ModState.Enter("battle");
        var engine=new BattleEngine(random:new ReviewDraw(0.1),ruleWindows:session.ModState.BattleWindows);
        a.ActionGauge=100;
        Assert.True(engine.BeginAction(field,a.Id).Success);
        if(variant is "field" or "valid")
        {
            int initial=variant=="field"?int.MaxValue:int.MaxValue-1;
            session.ModState.SetRule("review:count",Game.Expressions.ExpressionValue.FromNumber(initial));
            var error=Record.Exception(()=>engine.CastSkill(field,a.Id,skill,b.Position));
            int used=b.GetAbilityUsageCount("hook:success:r_field");
            bool ward=b.HasBuff("r_ice");
            double v=session.ModState.Read("review:count").Number;
            bool complete=b.Hp==1 && b.Mp==35 && ward && used==1 && a.Mp==37;
            bool none=b.Hp==10 && b.Mp==40 && !ward && used==0 && a.Mp==40;
            Assert.Equal(int.MaxValue,v);
            if(variant=="valid")Assert.Null(error);
            Assert.True(complete || variant=="field" && none,
                $"review: package={variant}, field={v}, error={error?.GetType().Name}, hp={b.Hp}, mp={b.Mp}, ward={ward}, used={used}, attacker MP={a.Mp}");
            return;
        }
        var view=engine.PreviewCast(field,a.Id,skill,b.Position);
        Assert.Equal(40,a.Mp);
        var cast=engine.CastSkill(field,a.Id,skill,b.Position);
        Assert.True(cast.Success);
        var losses=cast.Messages.OfType<BattleFact>().Where(f=>f.Damage!=null).Select(f=>f.Damage!.Amount);
        var charges=cast.Messages.OfType<BattleTrace>().Count(t=>t.Payment?.Outcome=="charged");
        string report=$"review: package={variant}, hit={string.Join(",",losses)}, attacker={a.Hp}/{a.Mp}, target={b.Hp}, charges={charges}, previewHp={view.Units.SingleOrDefault(u=>u.Id==a.Id)?.Hp}, resolved={view.Resolved}";
        if(variant=="stun")
        {
            Assert.Equal(2,b.TryGetBuff("r_ice")!.RemainingTurns);
            b.TryApplyBuff(new(new BuffDefinition{Id="晕眩",Name="晕眩",IsDebuff=true},1,3,a.Id,field.ActionSerial));
            b.ActionGauge=100;
            var start=engine.BeginAction(field,b.Id);
            Assert.Contains(start.Messages.OfType<BattleFact>(),f=>f.Kind==BattleFactKind.ActionSkipped);
            Assert.True(b.TryGetBuff("r_ice")?.RemainingTurns==2,report+$", remaining={b.TryGetBuff("r_ice")?.RemainingTurns}");
        }
        else if(variant=="counter") Assert.True(charges==1 && b.Hp==90 && a.Hp==50,report);
        else if(variant=="chase") Assert.True(charges==1 && b.Hp==50 && b.LifeGeneration==1,report);
        else if(variant=="rage") Assert.True(!view.Resolved && view.Unavailable!=null && a.Hp==50,report);
        else Assert.True(view.Resolved && b.Hp==90 && a.Mp==37 && charges==1,report);
    }
}
