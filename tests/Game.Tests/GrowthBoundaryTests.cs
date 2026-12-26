using Game.Application;
using Game.Content.Loading;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Battle;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CapacityFallbackOnlyRestrictsNewLessonsWhenTableIsEnabled(bool enabled)
    {
        var input = GrowthInput(enabled ? """[{"id":"cap","actor":"ally_warrior","steps":[{"cost":3}],"capacities":[{"round":2,"external":3,"internal":1}]}]""" : "[]");
        WriteFoundationSkills(input);
        var repo = new JsonContentLoader().LoadFromMods([TableBase, input]);
        var s = new GameSession(new GameState(), repo, config:new GameConfig { MaxExternalSkillCount=1, MaxInternalSkillCount=0 });
        s.PartyService.Join("a", "ally_warrior");
        var a = s.State.Party.GetMember("a");
        var svc = s.CharacterService;
        Assert.Throws<InvalidOperationException>(() => svc.StudyExternalSkillFromBook(a, "fireball"));
        Assert.Throws<InvalidOperationException>(() => svc.StudyInternalSkillFromBook(a, "spring"));
        svc.UpgradeExternalSkillLevel("a", "basic_attack", 1);
        if (enabled)
        {
            Assert.Throws<InvalidOperationException>(() => svc.GrantExternalSkill(a, "fireball"));
            Assert.Throws<InvalidOperationException>(() => svc.GrantInternalSkill(a, "spring"));
            Assert.Throws<InvalidOperationException>(() => svc.UpgradeInternalSkillLevel("a", "spring", 1));
            Assert.Throws<InvalidOperationException>(() => svc.UpgradeExternalSkillLevel("a", "fireball", 1));
            s.State.Adventure.SetRound(2);
        }
        svc.GrantExternalSkill(a, "fireball");
        svc.GrantInternalSkill(a, "spring");
        Assert.NotNull(a.GetExternalSkillLevel("fireball"));
        Assert.NotNull(a.GetInternalSkillLevel("spring"));
    }

    [Fact]
    public void BothEndsLoseOnlyInactiveBonusesAndRecallDoesNotHeal()
    {
        var input = BoundInput("""
            {"stats":[
            {"id":"life","stat":"maxhp","source":{"kind":"relation","id":"pair"},"table":"plus","order":1},
            {"id":"extra","stat":"maxhp","source":{"kind":"relation","id":"aid"},"table":"plus","order":2},
            {"id":"mana","stat":"maxmp","source":{"kind":"relation","id":"pair"},"table":"plus","order":1}]}
            """, """[{"id":"plus","formula":{"start":"current","steps":[{"id":"more","op":"add","value":10}]}}]""")
            with { EnableContext = true };
        var s = new GameSession(new GameState(),new JsonContentLoader().LoadFromMods([TableBase,input]));
        foreach (var id in new[]{"a","b","c"}) s.PartyService.Join(id,"ally_warrior");
        var party = s.State.Party;
        var a = party.GetMember("a");
        var b = party.GetMember("b");
        var mana = (int)a.GetStat(StatType.MaxMp);
        party.SetRelation("a","aid","c",true,false);
        party.SetRelation("a","pair","b",true,true);
        foreach (var move in new Func<string,bool>[] {party.MoveToFollowers, party.MoveToReserves})
        {
            a.RestoreBattleResources();
            b.RestoreBattleResources();
            Assert.Equal((64,54,mana+10),(a.CurrentHp!.Value,b.CurrentHp!.Value,b.CurrentMp!.Value));
            Assert.True(move("b"));
            Assert.Equal((54,44,mana,mana),(a.CurrentHp.Value,b.CurrentHp.Value,a.CurrentMp!.Value,b.CurrentMp.Value));
            party.MoveToMembers("b");
            Assert.Equal(44,b.CurrentHp);
        }
        a.RestoreBattleResources();
        b.RestoreBattleResources();
        party.SetRelation("a","pair","b",false,true);
        Assert.Equal((54,44,mana,mana),(a.CurrentHp!.Value,b.CurrentHp!.Value,a.CurrentMp!.Value,b.CurrentMp!.Value));
    }

    [Fact]
    public void BattleAndRestoredGrowthReportOnlyPermanentGainsPerRound()
    {
        var input = GrowthInput("""
            [{"id":"cap","actor":"ally_warrior","steps":[{"cost":2,"stats":{"max_hp":3,"max_mp":5}},
             {"cost":1,"stats":{"max_hp":6,"max_mp":7}},{"cost":3,"stats":{"max_hp":8,"max_mp":9}}]}]
            """);
        var repo = new JsonContentLoader().LoadFromMods([TableBase,input]);
        var s = new GameSession(new GameState(),repo,config:new GameConfig {MaxHpMp=45,MaxHpMpPerRound=2},
            capabilities:ConfigCapabilities("rules.growth"));
        foreach (var id in new[]{"a","b"}) s.PartyService.Join(id,"ally_warrior");
        var a = s.State.Party.GetMember("a");
        var b = s.State.Party.GetMember("b");
        a.BaseStats[StatType.MaxMp] = b.BaseStats[StatType.MaxMp] = 44;
        var u = new BattleUnit("a",a,1,new(0,0)) { ActionGauge=100 };
        var v = new BattleUnit("b",b,2,new(1,0));
        var state = new BattleState(new BattleGrid(4,4),[u,v]);
        var engine = new BattleEngine();
        engine.BeginAction(state,u.Id);
        Assert.True(engine.CastSkill(state,u.Id,a.ExternalSkills.First(x=>x.Id=="basic_attack"),v.Position).Success);
        Assert.Equal((3,45,45),(a.Level,a.GetBaseStat(StatType.MaxHp),a.GetBaseStat(StatType.MaxMp)));
        var receipts = CharacterExperienceProgression.TryAddExperience(b,3,30,()=>throw new Exception()).Awards;
        Assert.Equal(new[]{1,0},receipts.Select(x=>x.Stats[StatType.MaxMp]));
        s.SaveGameService.LoadSave(RoundTripTask(s));
        s.State.Adventure.SetRound(2);
        var restored = s.State.Party.GetMember("a");
        CharacterExperienceProgression.TryAddExperience(restored,3,30,()=>throw new Exception());
        Assert.Equal((47,47),(restored.GetBaseStat(StatType.MaxHp),restored.GetBaseStat(StatType.MaxMp)));
    }
}
