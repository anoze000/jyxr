using Game.Content.Loading;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    private static BattleState Bazaar(GameState state, BattleUnit actor, BattleUnit[] others,
        BattleExchange[]? exchange = null, BattleQuote? quote = null, Func<bool>? current = null)
    {
        var spec = new BattleModeParameters(null,null,null,new Dictionary<string,Game.Expressions.ExpressionValue>())
        {
            Exchange = exchange, Candidates = Clinic(false,BattleFallback.Rest),
            Strategy = quote == null ? null : [new BattleStrategy("test",Quotes:[quote])]
        };
        var field = new BattleState(new BattleGrid(9,4),[actor,..others],new()
        {
            Instance = new(Guid.NewGuid(),1,new("entry","test","yard","one",spec))
        });
        field.BindEconomy(state,current ?? (() => true));
        var engine = new BattleEngine();
        engine.StartBattle(field);
        actor.ActionGauge = 100;
        Assert.True(engine.BeginAction(field,actor.Id).Success);
        return field;
    }

    [Theory]
    [InlineData(true,0,0)]
    [InlineData(false,0,0)]
    [InlineData(true,10,1)]
    [InlineData(false,10,2)]
    public void T289_FirstGroupOrSeparatePerTargetOnce(bool exclusive, int damage, int grants)
    {
        var state = new GameState();
        var actor = StageCaster([Direct(damage),Direct(damage)],
            talents:[new TalentDefinition{Id="stealth",Name="行",Affixes=[]}]);
        var foe = CreateUnit("foe",2,new(2,1));
        var field = Bazaar(state,actor,[foe],[
            new("hit","team:1","team:2",17,Skill:"echo",Group:"one"),
            new("bonus","team:1","team:2",17,Talent:"stealth",Group:exclusive?"one":null),
            new("blocked","team:1","team:2",177,Exclude:"team:2")]);
        var rng = new CellDraws();
        var engine = new BattleEngine(new BattleDamageCalculator(rng),random:rng);
        var skill = actor.Character.ExternalSkills.Single();
        for (int n=0;n<5;n++) engine.PreviewCast(field,actor.Id,skill,foe.Position);
        Assert.Empty(rng.Trace);
        Assert.Equal(0,state.Currency.Silver);
        Assert.Empty(field.ExchangeReceipts);
        Assert.True(engine.CastSkill(field,actor.Id,skill,foe.Position).Success);
        Assert.False(engine.CastSkill(field,actor.Id,skill,foe.Position).Success);
        Assert.Equal(grants,field.ExchangeReceipts.Count);
        Assert.Equal(17 * grants,state.Currency.Silver);
        Assert.Equal(100 - 2 * damage,foe.Hp);
    }

    [Fact]
    public void T290_ActualDebitAndRetiredOwner()
    {
        foreach (bool current in new[]{true,false})
        {
            var state = new GameState();
            state.Currency.AddSilver(57);
            var actor = new BattleUnit("second",StageCaster([Direct(10)]).Character,2,new(0,1));
            var foe = CreateUnit("foe",1,new(2,1));
            var field = Bazaar(state,actor,[foe],[new("coin","team:2","team:1",-500,Until:-300)],
                current:()=>current);
            var rng = new CellDraws();
            var engine = new BattleEngine(new BattleDamageCalculator(rng),random:rng);
            Assert.True(engine.CastSkill(field,actor.Id,actor.Character.ExternalSkills.Single(),foe.Position).Success);
            if (current)
            {
                var r=Assert.Single(field.ExchangeReceipts);
                Assert.Equal((-500,-57,0),(r.Requested,r.Actual,state.Currency.Silver));
                Assert.Contains("i:-500:-299",rng.Trace);
            }
            else
            {
                Assert.Empty(field.ExchangeReceipts);
                Assert.Equal(57,state.Currency.Silver);
                Assert.DoesNotContain("i:-500:-299",rng.Trace);
            }
        }
    }

    [Theory]
    [InlineData(true,true)]
    [InlineData(true,false)]
    [InlineData(false,true)]
    public void T291_T3692_EquipmentAndNotificationAreIndependent(bool equipped,bool bag)
    {
        var state = new GameState();
        var actor = new BattleUnit("second",StageCaster([Direct(10),Direct(10)]).Character,2,new(0,1));
        var foe = CreateUnit("foe",1,new(2,1));
        var token = TestContentFactory.CreateEquipment("行云佩",EquipmentSlotType.Accessory);
        var old = state.EquipmentInstanceFactory.Create(token,[new StatModifierAffix(StatType.Attack,ModifierValue.Add(3))]);
        state.Inventory.AddEquipmentInstance(old);
        var worn = new EquipmentInstanceFactory().Create(token,[new StatModifierAffix(StatType.Attack,ModifierValue.Add(12))]);
        Assert.Equal(old.Id,worn.Id);
        var initial = foe.GetStat(StatType.Attack);
        if (equipped)
        {
            foe.Character.AddEquipmentInstance(worn);
            foe.Character.RebuildSnapshot();
            Assert.Equal(initial+12,foe.GetStat(StatType.Attack));
        }
        var field = Bazaar(state,actor,[foe],[
            new("piece","team:2","team:1",Slot:"accessory",Group:"take",ToBag:bag),
            new("coins","team:2","team:1",80,Group:"take")]);
        var engine = new BattleEngine();
        var skill = actor.Character.ExternalSkills.Single();
        engine.PreviewCast(field,actor.Id,skill,foe.Position);
        Assert.Single(state.Inventory.Entries);
        Assert.Equal(equipped?worn:null,foe.Character.GetEquipment(EquipmentSlotType.Accessory));
        Assert.True(engine.CastSkill(field,actor.Id,skill,foe.Position).Success);
        var r = Assert.Single(field.ExchangeReceipts);
        Assert.Equal(!equipped?"empty":bag?"bag":"removed",r.Result);
        Assert.Null(foe.Character.GetEquipment(EquipmentSlotType.Accessory));
        Assert.Equal(initial,foe.GetStat(StatType.Attack));
        Assert.Equal(0,state.Currency.Silver);
        if (equipped && bag)
        {
            Assert.NotEqual(old.Id,r.Stored);
            var copy=state.Inventory.GetEquipmentInstanceEntry(r.Stored!).Equipment;
            Assert.Equal(worn.ExtraAffixes,copy.ExtraAffixes);
            Assert.Throws<FormatException>(()=>int.Parse(copy.Definition.Id));
        }
        Assert.False(engine.CastSkill(field,actor.Id,skill,foe.Position).Success);
        Assert.Equal(equipped && bag?2:1,state.Inventory.Entries.Count);
        Assert.Same(old,state.Inventory.GetEquipmentInstanceEntry(old.Id).Equipment);
    }

    private static BattleUnit Quoter()
    {
        var spell=new SpecialSkillDefinition("wind","wind","",SpecialSkillIntent.Offensive,"",0,
            new SkillCostDefinition(),new SkillTargetingDefinition(CanCastAtSelf:true,CastSize:3),"","",null,[],
            [new SetActionGaugeBattleEffectDefinition(new AllEnemiesBattleUnitSelectorDefinition(),0)]);
        return CreateUnit("source",1,new(1,1),maxHp:501,specialSkills:[spell]);
    }

    [Fact]
    public void T393_T396_WalletQuoteIsReadOnlyAndRechecked()
    {
        var state = new GameState();
        state.Currency.AddSilver(120000);
        var actor = Quoter();
        var foe = CreateUnit("foe",2,new(3,1));
        var field = Bazaar(state,actor,[foe],quote:new("wind","silver",Cap:100000,Side:"enemy"));
        var engine = new BattleEngine(random:new NoDecisionDraw());
        var plan = PassAgent(engine).Decide(field,actor.Id);
        Assert.Equal(100000,plan.Assessment!.Total);
        Assert.Equal(foe.Position,plan.MainAction.TargetPosition);
        Assert.True(BattleCandidatePlanner.IsCurrent(engine,field,plan,[]));
        Assert.Equal((120000,100),(state.Currency.Silver,foe.Hp));
        state.Currency.SpendSilver(119960);
        Assert.False(BattleCandidatePlanner.IsCurrent(engine,field,plan,[]));
        Assert.Equal(40,PassAgent(engine).Decide(field,actor.Id).Assessment!.Total);
        Assert.Equal((40,100),(state.Currency.Silver,foe.Hp));
    }

    [Theory]
    [InlineData(-1,"any",-501,-501)]
    [InlineData(0.5,"ally",250,0)]
    public void T394_SignedPriceCannotCommitNegative(double scale, string side, int own, int other)
    {
        var actor = Quoter();
        var foe = CreateUnit("foe",2,new(3,1));
        var field = Bazaar(new(),actor,[foe],quote:new("wind","maxHp",scale,Side:side));
        var engine = new BattleEngine(random:new NoDecisionDraw());
        var rows = new BattleTurnCandidateGenerator(engine).InspectCenterValues(field,actor.Id);
        Assert.Equal(own,Assert.Single(rows,x=>x.Center==actor.Position).Score!.Total);
        Assert.Equal(other,Assert.Single(rows,x=>x.Center==foe.Position).Score!.Total);
        Assert.Equal(own>0?BattleMainActionKind.CastSkill:BattleMainActionKind.Rest,
            PassAgent(engine).Decide(field,actor.Id).MainAction.Kind);
        Assert.Equal(501,actor.Hp);
        Assert.Equal(100,foe.Hp);
    }

    [Fact]
    public void T395_ProjectWholeVectorToFirstBlockedStep()
    {
        var actor = Quoter();
        var foe = CreateUnit("foe",2,new(3,1));
        var field = Bazaar(new(),actor,[foe,CreateUnit("wall",1,new(4,1)),CreateUnit("end",1,new(7,1))],
            quote:new("wind","blockedStep",100,Side:"enemy",Steps:4));
        var plan=PassAgent(new(random:new NoDecisionDraw())).Decide(field,actor.Id);
        Assert.Equal(200,plan.Assessment!.Total);
        Assert.Equal(new GridPosition(3,1),plan.MainAction.TargetPosition);
        Assert.Equal(new GridPosition(3,1),foe.Position);
        Assert.Null(field.GetUnitAt(new(5,1)));
    }
}

public sealed partial class ModSystemTests
{
    [Theory]
    [InlineData("""{"toBag":true}""",false)]
    [InlineData("""{"silver":1,"slot":"armor"}""",false)]
    [InlineData("""{"silver":-10,"until":-30}""",false)]
    [InlineData("""{"silver":1,"chance":1.1}""",false)]
    [InlineData("""{"slot":"jewel"}""",false)]
    [InlineData("""{"slot":"accessory","skill":"missing"}""",false)]
    [InlineData("""{"slot":"accessory","skill":"basic_attack"}""",true)]
    public void ExchangeAndQuotePermissions(string extra,bool valid)
    {
        var input=EncounterPack(SimplePools,settings:"""
          "deployment":{},"candidates":{},
          "strategy":[{"id":"wind","quotes":[{"skill":"river","basis":"silver","cap":100000}]}],
          "exchange":[{"id":"one","actor":"team:1","target":"team:2",EXTRA}],
          """.Replace("EXTRA",extra[1..^1])) with { EnableCandidates=true,EnableStrategy=true };
        WriteFoundationSkills(input);
        var loader=new JsonContentLoader();
        if (valid)
        {
            Assert.Contains("1.12",Assert.Throws<ContentLoadException>(()=>loader.LoadFromMods([TableBase,input])).Message);
            var repo=loader.LoadFromMods([TableBase,input with {EnableCenterValues=true}]);
            var rule=repo.BattleEntries["raid"].Parameters;
            Assert.Equal("accessory",Assert.Single(rule.Exchange!).Slot);
            Assert.Equal(100000,Assert.Single(Assert.Single(rule.Strategy!).Quotes!).Cap);
        }
        else Assert.Throws<ContentLoadException>(()=>loader.LoadFromMods([TableBase,input with {EnableCenterValues=true}]));
    }
}
