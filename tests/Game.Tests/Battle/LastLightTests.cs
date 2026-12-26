using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    internal static TalentDefinition LoadLastLight()
    {
        var input = TableInput("[]") with { EnableFoundation = true, EnableGuardRules = true,
            EnableDefeatRules = true, EnableBattleConditions = true, EnableBuffRules = true };
        var data = Path.Combine(input.ModDirectoryPath, "data");
        File.WriteAllText(Path.Combine(data,"talents.json"), """
            [{"id":"lastLight","name":"残灯","description":"临危自护","point":0,
              "affixes":[{"type":"hook","timing":"BeforeLethalDamage",
                "effects":[{"type":"lethal_guard","id":"light","mode":"limit","below":3000,"hp":1,
                  "requiredBuff":{"buffId":"afterglow","duration":2}}],
                "continuation":{"checkOnly":true,"limit":1,"counter":"last.light"}}]}]
            """);
        File.WriteAllText(Path.Combine(data,"buffs.json"), """
            [{"id":"afterglow","name":"余辉","isDebuff":false,
              "buffRules":{"clock":"actionEnd","skipCurrentAction":true,"maxDuration":2,
                "reapply":"first","dispellable":false,
                "damageImmunity":["Skill","ExtraStrike","Counter","Reflection","Share","Transfer","Periodic"]}}]
            """);
        return new JsonContentLoader().LoadFromMods([TableBase,input]).GetTalent("lastLight");
    }
}

public sealed partial class BattleEngineTests
{
    [Theory]
    [InlineData(29,29,1,1)]
    [InlineData(30,40,0,0)]
    [InlineData(29,28,1,0)]
    [InlineData(1,1,1,1)]
    [InlineData(80,100,0,0)]
    public void LastLight_FromTalentJsonToLethalDecision(int hp, int damage, int left, int used)
    {
        var target = CreateUnit("guard",2,new(1,1),hp:hp,mp:0,talents:[ModSystemTests.LoadLastLight()]);
        var actor = StageCaster([Direct(damage)]);
        var state = ReedField(actor,target);
        var rng = new CellDraws();
        var engine = new BattleEngine(random:rng);
        var skill = Ready(engine,state);
        var before = rng.Trace.ToArray();
        for (int i=0; i<3; i++)
        {
            var view=engine.PreviewCast(state,actor.Id,skill,target.Position);
            Assert.True(view.Resolved,view.Unavailable);
            Assert.Equal(left,view.Units.Single(u=>u.Id==target.Id).Hp);
            Assert.Empty(target.ActiveBuffs);
            Assert.Empty(target.AbilityUsageCounts);
            Assert.Equal((hp,40),(target.Hp,actor.Mp));
            Assert.Equal(before,rng.Trace);
        }
        var quote=engine.PreviewCast(state,actor.Id,skill,target.Position);
        SameOutcome(quote,state,engine.CastSkill(state,actor.Id,skill,target.Position));
        Assert.False(engine.CastSkill(state,actor.Id,skill,target.Position).Success);
        Assert.Equal((left,0,used*2,used),(target.Hp,target.Mp,target.TryGetBuff("afterglow")?.RemainingTurns??0,
            target.GetAbilityUsageCount("hook:success:last.light")));
    }

    [Fact]
    public void LastLight_MultiHitExpiryExhaustionAndNextBattleUseOneLoadedTalent()
    {
        var target=CreateUnit("guard",2,new(1,1),hp:29,mp:0,talents:[ModSystemTests.LoadLastLight()]);
        var actor=StageCaster([Direct(29),Direct(60)]);
        var state=ReedField(actor,target);
        var engine=FeeEngine();
        var skill=Ready(engine,state);
        var quote=engine.PreviewCast(state,actor.Id,skill,target.Position);
        var cast=engine.CastSkill(state,actor.Id,skill,target.Position);
        SameOutcome(quote,state,cast);
        var hits=cast.Messages.OfType<BattleFact>().Where(f=>f.Damage!=null).Select(f=>f.Damage!).ToArray();
        Assert.Equal([28,0],hits.Select(d=>d.Amount));
        Assert.Equal("afterglow",hits[1].ImmunityBuffId);
        Assert.Equal(2,target.TryGetBuff("afterglow")!.RemainingTurns);
        CompleteTurn(engine,state,target);
        Assert.Equal(1,target.TryGetBuff("afterglow")!.RemainingTurns);
        var blocked=LifeHit(state,target,engine).Where(f=>f.Damage!=null).Select(f=>f.Damage!.Amount);
        Assert.Equal([0,0],blocked);
        CompleteTurn(engine,state,target);
        Assert.False(target.HasBuff("afterglow"));
        LifeHit(state,target,engine);
        Assert.Single(state.Fallen);
        Assert.Equal(1,target.GetAbilityUsageCount("hook:success:last.light"));
        var next=new BattleUnit("guard",target.Character,2,new(1,1),hp:29,mp:0);
        var second=ReedField(StageCaster([Direct(60)]),next);
        Assert.Empty(next.AbilityUsageCounts);
        LifeHit(second,next,engine);
        Assert.Equal(1,next.Hp);
        Assert.Equal(2,next.TryGetBuff("afterglow")!.RemainingTurns);
    }
}
