using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    private static BattleUnit ClockActor(CooldownClock? clock, EarlyCooldown[]? early = null,
        HookAffix? hook = null, int decay = 1)
    {
        FormSkillDefinition Form(string id) => new(id, id, "", null, 1, 4, new(0, 0),
            new SkillTargetingDefinition(CastSize: 1, ImpactType: SkillImpactType.SingleTarget), 0, "", "", []);
        var art = TestContentFactory.CreateExternalSkill("blade", formSkills: [Form("cut")]);
        var hot = TestContentFactory.CreateInternalSkill("fire", formSkills: [Form("red")]);
        var cold = TestContentFactory.CreateInternalSkill("ice", formSkills: [Form("blue")]);
        var actor = CreateUnit("a", 1, new(0, 0),
            externalSkills: [new InitialExternalSkillEntryDefinition(art, 1)],
            internalSkills: [new InitialInternalSkillEntryDefinition(hot, 1, Equipped: true),
                new InitialInternalSkillEntryDefinition(cold, 1, Equipped: false)],
            specialSkills: [CreateCustomSpecialSkill("secret", "mutual_destruction_sword")],
            talents: hook == null ? [] : [EventTalent("clock", hook)]);
        actor.Character.Definition.BindRules(new CharacterRules
        {
            Stats = Array.Empty<StatBinding>().ToLookup(s => s.Stat), CooldownClock = clock,
            EarlyCooldowns = early ?? [],
            Budgets = new Dictionary<string,SkillBudget>
            {
                ["blade"] = Fee(SkillChargePoint.Hit) with { DecayEvery = decay },
                ["cut"] = Fee(SkillChargePoint.Hit)
            }
        });
        foreach (var s in ClockSkills(actor)) s.CurrentCooldown = 2;
        actor.AddItemCooldown(3);
        return actor;
    }

    private static SkillInstance[] ClockSkills(BattleUnit a) =>
        [a.Character.ExternalSkills.Single(),a.Character.ExternalSkills.Single().GetFormSkills().Single(),
            a.Character.InternalSkills.Single(x=>x.IsEquipped).GetFormSkills().Single(),
            a.Character.InternalSkills.Single(x=>!x.IsEquipped).GetFormSkills().Single(),
            a.Character.GetBattleSpecialSkills().Single(),a.Character.InternalSkills.Single(x=>x.IsEquipped)];

    private static int[] ClockValues(BattleUnit a) => ClockSkills(a).Select(s=>s.CurrentCooldown)
        .Append(a.ItemCooldown).ToArray();

    private static void Ticks(BattleEngine engine, BattleState field, int count)
    {
        for (int i=0; i<count; i++)
        {
            foreach (var unit in field.Units) unit.ActionGauge = 0;
            engine.AdvanceUntilNextAction(field, 1);
        }
    }

    [Theory]
    [InlineData(9, 50)]
    [InlineData(10, 10)]
    [InlineData(50, 50)]
    [InlineData(55, 55)]
    [InlineData(100, 100)]
    [InlineData(101, 50)]
    public void T210_ConfiguredCadenceHasInclusiveBoundsAndItsOwnDeadline(int interval, int expected)
    {
        var actor = ClockActor(new("natural", interval, IncludeInternal: false, ThroughTick: expected));
        ClockSkills(actor)[0].CurrentCooldown = 1;
        ClockSkills(actor)[4].CurrentCooldown = 0;
        var field = ReedField(actor);
        var engine = FeeEngine();
        Ticks(engine,field,expected-1);
        Assert.Equal(new[]{1,2,2,2,0,2,3},ClockValues(actor));
        Ticks(engine,field,1);
        Assert.Equal(new[]{0,1,1,1,0,2,2},ClockValues(actor));
        Ticks(engine,field,expected);
        Assert.Equal(new[]{0,1,1,1,0,2,2},ClockValues(actor));
    }

    [Theory]
    [InlineData(0,2)]
    [InlineData(2,1)]
    public void T210_DecayIsCountedInConfiguredPeriods(int decay, int expected)
    {
        var actor = ClockActor(new("fast", 10), decay: decay);
        var field = ReedField(actor);
        Ticks(FeeEngine(),field,20);
        Assert.Equal(new[]{expected,0,0,0,0,0,1},ClockValues(actor));
    }

    [Fact]
    public void T235_AdvanceCreditIsLocalAndSkipsInactiveFormsSpecialsAndInternalBody()
    {
        var actor = ClockActor(new("distinct", 80), [new("early",new("internal","fire"),25)]);
        var engine = FeeEngine();
        var field = ReedField(actor);
        CooldownReceipt BeginAfter(int ticks)
        {
            Ticks(engine,field,ticks);
            actor.ActionGauge = 100;
            var begin = engine.BeginAction(field,actor.Id);
            Assert.True(begin.Success);
            var decision = Assert.Single(begin.Messages.OfType<BattleTrace>().Where(t=>t.Cooldown!=null));
            Assert.True(engine.EndAction(field,actor.Id).Success);
            return decision.Cooldown!;
        }
        // One prior credit plus a second short interval, then another ten points settle the credit.
        Assert.Equal(25, BeginAfter(20).Remainder);
        Assert.Equal(40, BeginAfter(35).Remainder);
        Assert.Equal(0, BeginAfter(40).Remainder);
        Assert.Equal(new[]{0,0,0,1,1,1,1},ClockValues(actor));
        var fresh = ReedField(actor);
        Ticks(engine,fresh,50);
        CompleteTurn(engine,fresh,actor);
        Assert.Equal(new[]{0,0,0,1,1,1,1},ClockValues(actor));
    }

    [Fact]
    public void T235_ThirtyFivePlusFifteenPaysOnlyOneRecovery()
    {
        // At tick 5 earn 10 from a temporary source. At 20 and 55 earn 25 and 15.
        var actor = ClockActor(new("independent", 100),
            [new("first",new("buff","first"),10), new("second",new("buff","second"),25)]);
        var state = ReedField(actor);
        var engine = FeeEngine();
        actor.TryApplyBuff(new(MistStatus(new(){Clock="actionEnd"},id:"first"),1,1,actor.Id,0));
        Ticks(engine,state,5);
        CompleteTurn(engine,state,actor);
        actor.TryApplyBuff(new(MistStatus(new(){Clock="actionEnd"},id:"second"),1,3,actor.Id,state.ActionSerial));
        Ticks(engine,state,15);
        actor.ActionGauge = 100;
        var first = Assert.Single(engine.BeginAction(state,actor.Id).Messages.OfType<BattleTrace>()
            .Where(t=>t.Cooldown!=null)).Cooldown!;
        Assert.Equal((20L,25,35),(state.Tick,first.Credit,first.Remainder));
        Assert.True(engine.EndAction(state,actor.Id).Success);
        Assert.Equal(new[]{2,2,2,2,2,2,3},ClockValues(actor));
        Ticks(engine,state,35);
        actor.ActionGauge = 100;
        var receipt = Assert.Single(engine.BeginAction(state,actor.Id).Messages.OfType<BattleTrace>()
            .Where(t=>t.Cooldown!=null)).Cooldown!;
        Assert.Equal((55L,15,0), (state.Tick,receipt.Credit,receipt.Remainder));
        Assert.Equal(new[]{1,1,1,2,2,2,2},ClockValues(actor));
    }

    private static HookAffix CoolHook(CooldownEffect effect, HookTiming timing = HookTiming.BeforeActionStart) =>
        new() { Timing = timing, Effects = [effect], WindowKey = "clear", EventRule = new(),
            Continuation = new() { CheckOnly = true, Limit = 1, Counter = "clear" } };

    [Theory]
    [InlineData("all","secret",2,1,1,1,1)]
    [InlineData("external","blade",1,2,2,2,2)]
    [InlineData("externalForms","cut",2,1,2,2,2)]
    [InlineData("internalAndSpecial","missing",2,2,1,1,2)]
    [InlineData("internalAndSpecial","secret",2,2,1,1,1)]
    [InlineData("byParent","blade",2,1,2,2,2)]
    [InlineData("byParent",null,2,1,2,2,2)]
    [InlineData("byParent","cut",2,2,2,2,2)]
    public void T235_ActiveReductionUsesTheDeclaredFamilyAndFilter(string family, string? name,
        int outer,int form,int active,int inactive,int special)
    {
        var hook = CoolHook(new(family,1,Names:name == null ? null : [name]));
        var actor = ClockActor(null,hook:hook);
        var state = ReedField(actor);
        var engine = FeeEngine();
        CompleteTurn(engine,state,actor);
        CompleteTurn(engine,state,actor);
        Assert.Equal(new[]{outer,form,active,inactive,special,2,3},ClockValues(actor));
        Assert.Equal(outer+form+active+inactive+special==10 ? 0 : 1, actor.GetAbilityUsageCount("hook:success:clear"));
    }

    [Theory]
    [InlineData("skill",0,2)]
    [InlineData("group",0,0)]
    [InlineData("empty",2,2)]
    public void CooldownRefreshNeverClearsTheItemOrUnrelatedSkills(string scope, int outer,int form)
    {
        CooldownEffect effect = scope switch
        {
            "group" => new("group",Group:"school"),
            "skill" => new("skill",int.MaxValue,Skill:"blade"),
            _ => new("externalForms",Names:[])
        };
        var actor=ClockActor(null,hook:CoolHook(effect));
        CompleteTurn(FeeEngine(),ReedField(actor),actor);
        Assert.Equal(new[]{outer,form,2,2,2,2,3},ClockValues(actor));
    }

    [Theory]
    [InlineData("group", 0, 0)]
    [InlineData("selected", 0, 3)]
    [InlineData("skill", 3, 0)]
    public void KillingBlowUsesTheSamePaidGroupInPreviewAndLivePlay(string scope, int own, int peer)
    {
        var hook = CoolHook(new(scope, Skill:scope=="skill"?"other":null, Group:scope=="group"?"school":null),
            HookTiming.OnKillConfirmed);
        var actor = CreateUnit("actor",1,new(0,1),maxMp:40,talents:[EventTalent("kill",hook)],
            externalSkills: new[]{"art","other"}.Select(id=>new InitialExternalSkillEntryDefinition(
                TestContentFactory.CreateExternalSkill(id,mpCost:3,castSize:3,impactType:SkillImpactType.SingleTarget),1)).ToArray());
        actor.Character.Definition.BindRules(new CharacterRules
        {
            Stats = Array.Empty<StatBinding>().ToLookup(s=>s.Stat),
            Budgets = new Dictionary<string,SkillBudget>
            {
                ["art"]=Fee(SkillChargePoint.EachHit), ["other"]=Fee(SkillChargePoint.EachHit)
            },
            DamagePlans = new Dictionary<string,SkillDamagePlan> { ["art"]=new("fatal",[Direct(20)]) }
        });
        var target = LifeTarget(10,0);
        var state = ReedField(actor,target);
        var engine = FeeEngine();
        actor.ActionGauge=100;
        Assert.True(engine.BeginAction(state,actor.Id).Success);
        var skill = actor.Character.ExternalSkills.Single(x=>x.Id=="art");
        var other = actor.Character.ExternalSkills.Single(x=>x.Id=="other");
        var view = engine.PreviewCast(state,actor.Id,skill,target.Position);
        Assert.True(view.Resolved,view.Unavailable);
        Assert.Equal((own,0,0),(view.Cooldown,skill.CurrentCooldown,other.CurrentCooldown));
        Assert.Equal(1,view.Units.Single(x=>x.Id=="actor").Uses["hook:success:clear"]);
        Assert.True(engine.CastSkill(state,actor.Id,skill,target.Position).Success);
        Assert.Equal((own,peer,1),(skill.CurrentCooldown,other.CurrentCooldown,
            actor.GetAbilityUsageCount("hook:success:clear")));
    }

    [Theory]
    [InlineData(false, false, 0, 1)]
    [InlineData(true, false, 3, 0)]
    [InlineData(false, true, 3, 0)]
    public void ConfirmedKillRefreshesOnlyAfterPaymentAndNeverDuringPreview(bool revive, bool survives,
        int cooldown, int count)
    {
        var hook = CoolHook(new("selected"),HookTiming.OnKillConfirmed);
        var actor=StageCaster([Direct(20)],Fee(SkillChargePoint.EachHit),talents:[EventTalent("kill",hook)]);
        var target=LifeTarget(survives?30:10,0,revive?[ReviewReturn()]:[]);
        var state=ReedField(actor,target);
        var engine=FeeEngine();
        var skill=Ready(engine,state);
        for (int i=0;i<3;i++)
        {
            var view=engine.PreviewCast(state,actor.Id,skill,target.Position);
            Assert.True(view.Resolved,view.Unavailable);
            Assert.Equal(cooldown,view.Cooldown);
            Assert.Equal(0,skill.CurrentCooldown);
            Assert.Empty(actor.AbilityUsageCounts);
        }
        var result=engine.CastSkill(state,actor.Id,skill,target.Position);
        Assert.True(result.Success);
        Assert.Equal((37,cooldown,count),(actor.Mp,skill.CurrentCooldown,actor.GetAbilityUsageCount("hook:success:clear")));
        Assert.Equal(count,result.Messages.OfType<BattleTrace>().Count(x=>x.Cooldown!=null));
        Assert.Equal(1,actor.GetAbilityUsageCount("skill:shared:shared"));
    }
}

public sealed partial class ModSystemTests
{
    [Theory]
    [InlineData("1.8",false,false)]
    [InlineData("1.9",true,false)]
    [InlineData("1.9",false,true)]
    public void KillHookInEquipmentPatchChecksItsOwnVersion(string version,bool optional,bool enabled)
    {
        var manifest = CreateContext(CreateTempProjectDataRoot(),"clock",ModType.Game).Manifest with
            { Capabilities = [new("rules.foundation",version,optional)] };
        var patch = ConditionalPatch("""
            {"type":"hook","windowKey":"kill","eventRule":{},"timing":"OnKillConfirmed",
             "effects":[{"type":"reduce_cooldown","scope":"selected"}],"continuation":{"checkOnly":true}}
            """) with { EnableCooldownRules=ModCapabilities.RequestsCooldownRules(manifest),
                EnableWindows=true,EnableBattleEvents=true };
        var primary=TableBase with { EnableFoundation=true,EnableCooldownRules=true };
        if (!enabled)
        {
            Assert.Contains("1.9",Assert.Throws<ContentLoadException>(
                ()=>new JsonContentLoader().LoadFromMods([primary,patch])).Message);
            return;
        }
        var repo=new JsonContentLoader().LoadFromMods([primary,patch]);
        var hook=Assert.Single(repo.Equipments["iron_blade"].Affixes.OfType<HookAffix>());
        Assert.Equal("selected",Assert.IsType<CooldownEffect>(Assert.Single(hook.Effects)).Scope);
    }

    [Theory]
    [InlineData("1.8", false, false)]
    [InlineData("1.9", true, false)]
    [InlineData("1.9", false, true)]
    public void ClockRequiresNonOptionalDeclarationOnDefiningPackage(string version,bool optional,bool enabled)
    {
        var manifest = CreateContext(CreateTempProjectDataRoot(),"clock",ModType.Game).Manifest with
            { Capabilities = [new("rules.foundation", version, optional)] };
        Assert.Equal(enabled, ModCapabilities.RequestsCooldownRules(manifest));
        var input=BoundInput("""
            {"cooldownClock":{"id":"pulse","interval":55,"includeInternal":false},
             "earlyCooldowns":[{"id":"early","source":{"kind":"actor"},"credit":25,"actor":"ally_warrior"}]}
            """) with { EnableCooldownRules = enabled };
        var main = TableBase with { EnableFoundation = true, EnableCooldownRules = true };
        if (!enabled)
        {
            Assert.Contains("1.9",Assert.Throws<ContentLoadException>(()=>new JsonContentLoader().LoadFromMods([main,input])).Message);
            return;
        }
        var repo = new JsonContentLoader().LoadFromMods([main,input]);
        var rules = repo.Characters["ally_warrior"].Rules!;
        Assert.Equal(55,rules.CooldownClock!.Period);
        Assert.Equal(25,Assert.Single(rules.EarlyCooldowns).Credit);
    }

    [Theory]
    [InlineData("""{"cooldownClock":{"id":"w","throughTick":-1}}""")]
    [InlineData("""{"earlyCooldowns":[{"id":"e","source":{"kind":"actor"},"credit":0}]}""")]
    [InlineData("""{"earlyCooldowns":[{"id":"e","source":{"kind":"internal","id":"absent"},"credit":20}]}""")]
    public void InvalidCooldownBindingsAreRejected(string body)
    {
        var input=BoundInput(body) with { EnableCooldownRules=true };
        Assert.Throws<ContentLoadException>(()=>new JsonContentLoader().LoadFromMods([TableBase,input]));
    }
}
