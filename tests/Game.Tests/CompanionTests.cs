using Game.Application;
using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string LinkPlans = """
        [{"id":"school","actor":"ally_warrior","skills":["circle"],"requirements":{"wuxing":20},
          "castBase":15,"insightDivisor":2,"onFailure":"retain","sharePercent":100,"restoreOnLevel":true}]
        """;

    private static ModContentInput LinkInput(string plans)
    {
        var input = TableInput("[]") with { EnableCompanions=true, EnableMastery=true };
        WriteFoundationSkills(input);
        File.WriteAllText(Path.Combine(input.DataDirectoryPath,"external-skills.json"),"""
            [{"id":"circle","name":"圆","cooldown":3,"cost":{"mp":1,"rage":0},
             "targeting":{"castSize":3,"impactType":"square","impactSize":3},"formSkills":[
              {"id":"half","name":"半圆","description":"","icon":"","unlockLevel":1,"cooldown":2,"cost":{"mp":0,"rage":0},
               "targeting":{},"animation":"","audio":"","powerExtra":0,"buffs":[]}]}]
            """);
        File.WriteAllText(Path.Combine(input.DataDirectoryPath,"mastery.json"),"""
            [{"id":"ring","kind":"external","skill":"circle","costs":[100,150]},
             {"id":"well","kind":"internal","skill":"spring","costs":[100,150]}]
            """);
        File.WriteAllText(Path.Combine(input.DataDirectoryPath,"companions.json"),plans);
        WriteStory(input.ModDirectoryPath,"borrow.story","""
            # lend
            companion_bind('b','a','link_status')
            if companion_master('b','a')
              companion_allow('b','circle',true)
            # unbind
            companion_bind('b','','link_status')
            """);
        return input;
    }

    private static GameSession LinkSession(string policy = "retain", bool ranked = false)
    {
        var pack = LinkInput(LinkPlans.Replace("retain",policy));
        if (ranked)
        {
            var path = Path.Combine(pack.DataDirectoryPath, "external-skills.json");
            var skills = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
            var circle = skills[0]!;
            circle["powerBase"] = 64;
            circle["isHarmony"] = true;
            circle["affinity"] = 99;
            circle["cost"]!["rage"] = 2;
            circle["cooldown"] = 1;
            circle["targeting"]!["impactType"] = "star";
            circle["targeting"]!["impactSize"] = 1;
            File.WriteAllText(path, skills.ToJsonString());
        }
        var data = new JsonContentLoader().LoadFromMods([TableBase,pack]);
        var s = new GameSession(new GameState(),data,config:new GameConfig {MaximizeNewPartyCharacterSkills=false},
            capabilities:ConfigCapabilities("party.companions","skill.mastery"));
        foreach (var id in new[]{"a","b","c"})
        {
            s.PartyService.Join(id,"ally_warrior");
            var x = s.State.Party.GetMember(id);
            x.BaseStats[StatType.Wuxing] = id == "a" ? 21 : id == "b" ? 40 : 5;
            s.CharacterService.SetGrowTemplate(id,"sample_growth");
            s.CharacterService.GrantExternalSkill(x,"circle");
            s.CharacterService.GrantInternalSkill(x,"spring");
            x.EquipInternalSkill("spring");
        }
        s.State.Party.MoveToFollowers("b");
        return s;
    }

    [Theory]
    [InlineData("retain","rejected","a")]
    [InlineData("clear","cleared",null)]
    [InlineData("assign","assigned_ineligible","c")]
    public void SwitchRevalidatesBothOwnersAndPreservesSettings(string policy,string status,string? expected)
    {
        var p = LinkSession(policy).State.Party;
        Assert.True(p.CompanionEnabled("b"));
        Assert.False(p.SkillAllowed("b","circle"));
        Assert.Equal("bound",p.BindCompanion("b","a"));
        p.AllowSkill("b","circle",true);
        Assert.False(p.CanBind("b","c"));
        Assert.Equal("a",p.MasterOf("b"));
        Assert.Equal(status,p.BindCompanion("b","c"));
        Assert.Equal(expected,p.MasterOf("b"));
        Assert.Equal("bound",p.BindCompanion("b","a"));
        p.GetMember("a").BaseStats[StatType.Wuxing]=2;
        Assert.Equal("cleared",p.BindCompanion("b","c"));
        Assert.Null(p.MasterOf("b"));
        Assert.True(p.SkillAllowed("b","circle"));
        Assert.True(p.HasCompanion("b"));
        p.GetMember("c").BaseStats[StatType.Wuxing]=20;
        Assert.Equal("bound",p.BindCompanion("b","c"));
        p.MoveToMembers("b");
        Assert.Equal("cycle",p.BindCompanion("c","b"));
    }

    [Fact]
    public async Task ALoanCostsTheCasterAndTrainsThreeActualSourcesOnceForThreeTargets()
    {
        var s = LinkSession();
        await s.StoryService.ExecuteAsync("lend");
        var p = s.State.Party;
        var a = p.GetMember("a");
        var b = p.Followers.Single();
        var u = new BattleUnit("a",a,1,new(0,1)) {ActionGauge=100};
        var targets = Enumerable.Range(0,3).Select(i =>
        {
            s.PartyService.Join("e"+i,"ally_mage");
            return new BattleUnit("e"+i,p.GetMember("e"+i),2,new(2,i));
        }).ToArray();
        var state = new BattleState(new BattleGrid(5,5),[u,..targets]);
        var engine = new BattleEngine();
        var loans = BattleSkillCatalog.CollectSelectableSkills(u).Where(x=>x.Id=="circle").ToArray();
        var loan = loans.Single(x=>x.Loan!=null);
        var own = loans.Single(x=>x.Loan==null);
        Assert.NotEqual(own.SelectionKey,loan.SelectionKey);
        engine.BeginAction(state,u.Id);
        var before = u.Mp;
        var result = engine.CastSkill(state,u.Id,loan,new(2,1));
        Assert.True(result.Success);
        Assert.Equal(3,result.Value!.AffectedUnitIds.Count);
        Assert.Equal((before-1,3,0),(u.Mp,loan.CurrentCooldown,own.CurrentCooldown));
        Assert.Equal((25,35,25,0),(b.ExternalSkills.Single(x=>x.Id=="circle").Exp,
            b.InternalSkills.Single().Exp,a.InternalSkills.Single().Exp,own.Exp));
        Assert.Equal((3,3),(a.Experience,b.Experience));
    }

    [Fact]
    public async Task RevokeStopsTheOldFormAndBorrowedSkillButKeepsKnowledgeAndCooldown()
    {
        var s = LinkSession();
        await s.StoryService.ExecuteAsync("lend");
        var p = s.State.Party;
        var u = new BattleUnit("a",p.GetMember("a"),1,new(0,0)) {ActionGauge=100};
        var v = new BattleUnit("c",p.GetMember("c"),2,new(1,0));
        var state = new BattleState(new BattleGrid(5,5),[u,v]);
        var engine = new BattleEngine();
        engine.BeginAction(state,u.Id);
        SkillInstance Loan(string id) => BattleSkillCatalog.CollectSelectableSkills(u).Single(x=>x.Id==id && x.Loan!=null);
        var first = Loan("circle");
        var form = Loan("half");
        first.CurrentCooldown=3;
        form.CurrentCooldown=2;
        p.EnableCompanion("b",false);
        Assert.Equal("a",p.MasterOf("b"));
        Assert.False(engine.CastSkill(state,u.Id,form,v.Position).Success);
        Assert.Single(BattleSkillCatalog.CollectSelectableSkills(u),x=>x.Id=="circle");
        p.EnableCompanion("b",true);
        Assert.Equal((3,2),(Loan("circle").CurrentCooldown,Loan("half").CurrentCooldown));
        Assert.False(first.IsActive);
        Assert.False(form.IsActive);
        var fresh = Loan("circle");
        p.AllowSkill("b","circle",false);
        Assert.False(fresh.IsActive);
        p.AllowSkill("b","circle",true);
        p.MoveToReserves("b");
        Assert.DoesNotContain(BattleSkillCatalog.CollectSelectableSkills(u),x=>x.Loan!=null);
        p.MoveToFollowers("b");
        Assert.Equal(3,Loan("circle").CurrentCooldown);
        var save = RoundTripTask(s);
        Assert.Throws<InvalidDataException>(()=>new GameSession(new GameState(),s.ContentRepository,
            capabilities:ConfigCapabilities("skill.mastery")).SaveGameService.LoadSave(save));
        s.SaveGameService.LoadSave(save);
        p = s.State.Party;
        var restored = new BattleUnit("a",p.GetMember("a"),1,new(0,0));
        Assert.Contains(BattleSkillCatalog.CollectSelectableSkills(restored),x=>x.Id=="circle" && x.Loan!=null);
        await s.StoryService.ExecuteAsync("unbind");
        Assert.Null(p.MasterOf("b"));
        Assert.True(p.CompanionEnabled("b") && p.SkillAllowed("b","circle"));
        Assert.DoesNotContain(BattleSkillCatalog.CollectSelectableSkills(restored),x=>x.Loan!=null);
        Assert.Equal(1,p.GetMember("a").GetExternalSkillLevel("circle"));
    }

    [Fact]
    public void SharedGrowthOnlyHealsTheEnabledLearnerAndDoesNotChain()
    {
        var s = LinkSession();
        var p = s.State.Party;
        p.MoveToMembers("b");
        p.BindCompanion("b","a");
        p.BindCompanion("c","b");
        var a = p.GetMember("a");
        var b = p.GetMember("b");
        var c = p.GetMember("c");
        a.ApplyBattleCarryover(9,1,0);
        b.ApplyBattleCarryover(8,2,0);
        b.GrantExperience(19);
        s.CharacterService.GainExperience("a",3);
        Assert.Equal((1,2,0),(a.Level,b.Level,c.Experience));
        Assert.Equal((9,46),(a.CurrentHp!.Value,b.CurrentHp!.Value));
        p.EnableCompanion("b",false);
        s.CharacterService.GainExperience("a",3);
        Assert.Equal(22,b.Experience);
    }

    [Fact]
    public void SharedPassiveAndSpecialFollowOnlyTheEffectiveMaster()
    {
        var input = LinkInput(LinkPlans) with {EnableFoundation=true,EnableTables=true};
        File.WriteAllText(Path.Combine(input.DataDirectoryPath,"rule-tables.json"),
            """[{"id":"bonus","formula":{"start":"current","steps":[{"id":"plus","op":"add","value":10}]}}]""");
        File.WriteAllText(Path.Combine(input.DataDirectoryPath,"rule-bindings.json"),"""
            {"stats":[{"id":"life","stat":"maxhp","source":{"kind":"companion","id":"school"},"table":"bonus","order":1}],
             "derived":[{"id":"river_link","source":{"kind":"companion","id":"school"},"skill":"river","level":3}]}
            """);
        var repo = new JsonContentLoader().LoadFromMods([TableBase,input]);
        var s = new GameSession(new GameState(),repo,capabilities:ConfigCapabilities("party.companions","skill.mastery","rules.foundation","data.tables"));
        var p = s.State.Party;
        foreach (var id in new[]{"a","b","c"})
        {
            s.PartyService.Join(id,"ally_warrior");
            p.GetMember(id).BaseStats[StatType.Wuxing]=20;
        }
        var a = p.GetMember("a");
        a.LearnSpecialSkill(repo.GetSpecialSkill("river"));
        p.BindCompanion("b","a");
        a.RestoreBattleResources();
        Assert.Equal((54,2),(a.CurrentHp!.Value,a.GetBattleSpecialSkills().Count));
        p.BindCompanion("b","c");
        Assert.Equal((44,1),(a.CurrentHp!.Value,a.GetBattleSpecialSkills().Count));
        var c = p.GetMember("c");
        c.RestoreBattleResources();
        Assert.Equal(54,c.CurrentHp);
        p.MoveToReserves("b");
        Assert.Equal(44,c.CurrentHp);
        Assert.Empty(c.GetBattleSpecialSkills());
    }

    [Fact]
    public async Task AnInvalidMasterOrAChangedSkillCannotResurrectAnOldLoan()
    {
        var s = LinkSession();
        await s.StoryService.ExecuteAsync("lend");
        var p = s.State.Party;
        var oldState = s.State;
        var save = RoundTripTask(s);
        var link = Assert.Single(save.Party.Companions!);
        foreach (var bad in new[]{link with {Master="absent"},link with {Master="b"},
            link with {Skills=["missing"]},link with {Skills=["circle","circle"]}})
        {
            var corrupt = save with {Party=save.Party with {Companions=[bad]}};
            Assert.Throws<InvalidDataException>(()=>s.SaveGameService.LoadSave(corrupt));
            Assert.Same(oldState,s.State);
        }
        var u = new BattleUnit("a",p.GetMember("a"),1,new(0,0));
        var loan = BattleSkillCatalog.CollectSelectableSkills(u).Single(x=>x.Id=="circle" && x.Loan!=null);
        var b = p.Followers.Single();
        b.RemoveExternalSkill("circle");
        Assert.False(loan.IsActive);
        b.SetExternalSkillState(s.ContentRepository.GetExternalSkill("circle"),1,0,true);
        var next = BattleSkillCatalog.CollectSelectableSkills(u).Single(x=>x.Id=="circle" && x.Loan!=null);
        Assert.NotSame(loan,next);
        Assert.False(loan.IsActive);
    }

    [Fact]
    public void OrdinaryGameCreatesNoCompanionAndInvalidLinksFailAtLoad()
    {
        var plain = SchoolSession(new());
        Assert.False(plain.State.Party.HasCompanion("a"));
        Assert.Null(plain.State.Party.ToRecord().Companions);
        foreach (var input in new[]{LinkInput(LinkPlans) with { EnableCompanions=false },
            LinkInput(LinkPlans.Replace("circle","missing")),LinkInput(LinkPlans.Replace("retain","other"))})
            Assert.Throws<ContentLoadException>(()=>new JsonContentLoader().LoadFromMods([TableBase,input]));
    }
}
