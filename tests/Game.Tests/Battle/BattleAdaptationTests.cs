using Game.Content.Loading;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    private static BattleState Adapting(BattleAdaptation rule,BattleUnit actor,BattleUnit[] others,bool member=false)
    {
        var parameters = new BattleModeParameters(null,null,null,new Dictionary<string,Game.Expressions.ExpressionValue>())
            { Adaptation=rule };
        return new BattleState(new BattleGrid(9,4),[actor,..others],new()
        {
            Instance = new(Guid.NewGuid(),1,new("entry","test","yard","one",parameters)),
            DeployedMemberUnits = new HashSet<string>(member?[actor.Id]:[])
        });
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void T261_DesignatedOrFirstStrongestWithPrivateLoadout(bool explicitTarget,bool member)
    {
        var actor=Quoter();
        var original=actor.Character;
        BattleUnit Competitor(string id,int x,int power)
        {
            var u=CreateUnit(id,2,new(x,1),stats:new Dictionary<StatType,int>{[StatType.Attack]=power},
                talents:[new TalentDefinition{Id="talent"+id,Name="叶",Affixes=[]}],
                externalSkills:[new(TestContentFactory.CreateExternalSkill("art"+id),3)],
                internalSkills:[new(TestContentFactory.CreateInternalSkill("inner"+id),4,Equipped:true)]);
            var gear=new EquipmentInstanceFactory().Create(TestContentFactory.CreateEquipment("坠",EquipmentSlotType.Accessory),
                [new StatModifierAffix(StatType.Fuyuan,ModifierValue.Add(12))]);
            u.Character.AddEquipmentInstance(gear);
            u.Character.RebuildSnapshot();
            return u;
        }
        var first=Competitor("alpha",5,500);
        var second=Competitor("beta",6,500);
        var designated=Competitor("third",3,100);
        var field=Adapting(new("all","wind"),actor,[first,second,designated],member);
        var engine=new BattleEngine();
        engine.StartBattle(field);
        actor.ActionGauge=100;
        Assert.True(engine.BeginAction(field,actor.Id).Success);
        var skill=actor.Character.SpecialSkills.Single();
        var cell=explicitTarget?designated.Position:new GridPosition(2,1);
        engine.PreviewCast(field,actor.Id,skill,cell);
        Assert.Same(original,actor.Character);
        Assert.Empty(field.Adaptations);
        Assert.True(engine.CastSkill(field,actor.Id,skill,cell).Success);
        if (member)
        {
            Assert.Same(original,actor.Character);
            Assert.Empty(field.Adaptations);
            return;
        }
        var expected=explicitTarget?designated:first;
        Assert.Equal(expected.Id,Assert.Single(field.Adaptations).Source);
        Assert.NotSame(original,actor.Character);
        Assert.Same(actor.Character,actor.Character.SpecialSkills.Single().Owner);
        Assert.Equal("wind",actor.Character.SpecialSkills.Single().Id);
        Assert.Equal("art"+expected.Id,actor.Character.ExternalSkills.Single().Id);
        Assert.Equal("inner"+expected.Id,actor.Character.EquippedInternalSkillId);
        Assert.True(actor.Character.HasTalent("talent"+expected.Id));
        var item=actor.Character.GetEquipment(EquipmentSlotType.Accessory)!;
        var source=expected.Character.GetEquipment(EquipmentSlotType.Accessory)!;
        Assert.NotSame(item,source);
        Assert.Equal(source.ExtraAffixes,item.ExtraAffixes);
        item.ReplaceExtraAffixes([]);
        Assert.Single(source.ExtraAffixes);
        field.CloseStage();
        Assert.Same(original,actor.Character);
        Assert.Empty(original.EquippedItems);
        Assert.Empty(original.ExternalSkills);
    }

    [Theory]
    [InlineData(true,true)]
    [InlineData(false,true)]
    [InlineData(false,false)]
    public void T234_RefreshOnceForTheFirstNewEffectiveGrant(bool innerGrant,bool outerGrant)
    {
        SkillAffixDefinition Grant(string id)
        {
            var talent = new TalentDefinition{Id=id,Name=id,Affixes=[
                new StatModifierAffix(StatType.Fuyuan,ModifierValue.Add(3))]};
            var source = new GrantTalentAffix(id);
            source.Resolve(TestContentFactory.CreateRepository(talents:[talent]));
            return new(source,2);
        }
        var inner = TestContentFactory.CreateInternalSkill("inner",affixes:innerGrant?[Grant("light")]:[]);
        var outer = TestContentFactory.CreateExternalSkill("outer",affixes:outerGrant?[Grant("fire")]:[]);
        var actor = CreateUnit("actor",1,new(0,1),internalSkills:[new(inner,1,Equipped:true)],externalSkills:[new(outer,1)]);
        var foe = CreateUnit("foe",2,new(3,1));
        var field = Adapting(new("team:1",Refresh:true,CleanTarget:"team:2",CleanBuff:"lost",SelfBuff:"daze"),actor,[foe]);
        var engine = new BattleEngine();
        engine.StartBattle(field);
        var before=actor.GetStat(StatType.Fuyuan);
        actor.Character.UpgradeExternalSkillLevel(outer,1,10);
        actor.Character.UpgradeInternalSkillLevel(inner,1,10);
        actor.TryApplyBuff(new(new BuffDefinition{Id="daze",Name="daze",IsDebuff=true,Affixes=[]},1,4,actor.Id,0));
        foe.TryApplyBuff(new(new BuffDefinition{Id="lost",Name="lost",IsDebuff=true,Affixes=[]},1,4,foe.Id,0));
        actor.ActionGauge=100;
        Assert.True(engine.BeginAction(field,actor.Id).Success);
        if (innerGrant || outerGrant)
            Assert.Equal(innerGrant?"inner":"outer",Assert.Single(field.Adaptations).Source);
        else Assert.Empty(field.Adaptations);
        Assert.Equal(before+(innerGrant?3:0)+(outerGrant?3:0),actor.GetStat(StatType.Fuyuan));
        Assert.False(actor.HasBuff("daze"));
        Assert.False(foe.HasBuff("lost"));
        Assert.True(engine.EndAction(field,actor.Id).Success);
        actor.ActionGauge=100;
        Assert.True(engine.BeginAction(field,actor.Id).Success);
        Assert.Equal(innerGrant||outerGrant?1:0,field.Adaptations.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void T234_AlreadyPresentOrSkippedDoesNotRefresh(bool skipped)
    {
        var existing = new TalentDefinition{Id="leaf",Name="leaf",Affixes=[]};
        var source = new GrantTalentAffix(existing.Id);
        source.Resolve(TestContentFactory.CreateRepository(talents:[existing]));
        var outer = TestContentFactory.CreateExternalSkill("outer",affixes:[new(source,2)]);
        var actor = CreateUnit("actor",1,new(0,1),talents:skipped?[]:[existing],externalSkills:[new(outer,1)]);
        var foe = CreateUnit("foe",2,new(3,1));
        var field = Adapting(new("team:1",Refresh:true,SelfBuff:"wine"),actor,[foe]);
        var engine = new BattleEngine();
        engine.StartBattle(field);
        actor.Character.UpgradeExternalSkillLevel(outer,1,10);
        foreach (var id in skipped ? new[]{"晕眩","wine"} : new[]{"wine"})
            actor.TryApplyBuff(new(new BuffDefinition{Id=id,Name=id,IsDebuff=true,Affixes=[]},1,4,actor.Id,0));
        actor.ActionGauge=100;
        engine.BeginAction(field,actor.Id);
        Assert.Equal(skipped,field.CurrentAction==null);
        Assert.Equal(skipped,actor.HasBuff("wine"));
        Assert.Empty(field.Adaptations);
    }
}

public sealed partial class ModSystemTests
{
    [Theory]
    [InlineData("""{"actor":"team:2","mirrorSkill":"basic_attack","refresh":true}""",true)]
    [InlineData("""{"actor":"team:2","mirrorSkill":"no-such"}""",false)]
    [InlineData("""{"actor":"member:a","mirrorSkill":"basic_attack"}""",false)]
    [InlineData("""{"actor":"team:1","cleanTarget":"all"}""",false)]
    public void AdaptationPolicyValidatesAuthorAndTarget(string spec,bool valid)
    {
        var input=EncounterPack(SimplePools,settings:"\"deployment\":{},\"adaptation\":"+spec+",");
        var loader=new JsonContentLoader();
        Assert.Contains("1.12",Assert.Throws<ContentLoadException>(()=>loader.LoadFromMods([TableBase,input])).Message);
        var allowed=input with {EnableCenterValues=true};
        if (!valid) Assert.Throws<ContentLoadException>(()=>loader.LoadFromMods([TableBase,allowed]));
        else Assert.Equal("basic_attack",loader.LoadFromMods([TableBase,allowed])
            .BattleEntries["raid"].Parameters.Adaptation!.MirrorSkill);
    }
}
