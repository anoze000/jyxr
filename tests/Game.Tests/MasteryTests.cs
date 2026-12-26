using Game.Application;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string Lessons = """
        [{"id":"palm","kind":"external","skill":"basic_attack","costs":[3,5,6,2,7,3,9,4,6,1,90],"points":{"5":2,"10":4}},
         {"id":"fire","kind":"external","skill":"fireball","costs":[30,60,90]},
         {"id":"water","kind":"internal","skill":"spring","costs":[5,7,3,15],"chance":50,"bonus":10,"insightDivisor":15}]
        """;
    private static ModContentInput LessonInput(string body = Lessons)
    {
        var input = TableInput("[]") with { EnableMastery=true };
        WriteFoundationSkills(input);
        File.WriteAllText(Path.Combine(input.DataDirectoryPath,"mastery.json"),body);
        File.WriteAllText(Path.Combine(input.DataDirectoryPath,"practice.json"),
            """[{"id":"text","equipment":"iron_blade","kind":"external","skill":"fireball","cost":12,"limit":2}]""");
        return input;
    }

    private static GameSession LessonSession()
    {
        var input = LessonInput();
        WriteStory(input.ModDirectoryPath,"class.story","# lesson\ntrain_skill('a','external','basic_attack',32)\nprogress = mastery_value('a','external','basic_attack','level')");
        var repo = new JsonContentLoader().LoadFromMods([TableBase,input]);
        var s = new GameSession(new GameState(),repo,config:new GameConfig {MaximizeNewPartyCharacterSkills=false},
            capabilities:ConfigCapabilities("skill.mastery"));
        s.PartyService.Join("a","ally_warrior");
        return s;
    }

    [Fact]
    public async Task OneGrantAcrossFiveAndTenMatchesSevenLessonsAndDoesNotRepeatOnReload()
    {
        var s = LessonSession();
        s.PartyService.Join("b","ally_warrior");
        var a = s.State.Party.GetMember("a");
        var b = s.State.Party.GetMember("b");
        foreach (var x in new[]{a,b}) s.CharacterService.GrantExternalSkill(x,"basic_attack",4);
        var skill = a.ExternalSkills.Single(x => x.Id == "basic_attack");
        Assert.Equal((2,11),(skill.LevelUpExp,s.SkillMaxLevelPolicy.GetMaxLevel(skill)));
        await s.StoryService.ExecuteAsync("lesson");
        Assert.Equal((11,0,6,0),(skill.Level,skill.Exp,a.UnspentStatPoints,b.UnspentStatPoints));
        foreach (var cost in new[]{2,7,3,9,4,6,1}) s.CharacterService.TrainSkill("b","external","basic_attack",cost);
        Assert.Equal(6,b.UnspentStatPoints);
        var save = RoundTripTask(s);
        Assert.Throws<InvalidDataException>(()=>new GameSession(new GameState(),s.ContentRepository).SaveGameService.LoadSave(save));
        s.SaveGameService.LoadSave(save);
        await s.StoryService.ExecuteAsync("lesson");
        Assert.Equal(6,s.State.Party.GetMember("a").UnspentStatPoints);
    }

    [Fact]
    public void CostIsInclusiveAndOverflowIsCapped()
    {
        var s = LessonSession();
        var a = s.State.Party.GetMember("a");
        s.CharacterService.GrantExternalSkill(a,"fireball");
        var skill = a.ExternalSkills.Single(x=>x.Id=="fireball");
        var result = SkillExperienceProgression.TryAddExperience(skill,90,20)!;
        Assert.Equal((3,0),(result.NewLevel,skill.Exp));
        Assert.False(SkillExperienceProgression.TryAddExperience(skill,100,20)!.LeveledUp);
        Assert.Equal((90,90),(skill.Exp,skill.LevelUpExp));
        s.CharacterService.GrantExternalSkill(a,"fireball",20);
        Assert.Equal(3,skill.Level);
    }

    private sealed class LessonRoll(int ticket) : IRandomService
    {
        public int Calls { get; private set; }
        public double NextDouble() => throw new InvalidOperationException();
        public int NextInt(int minInclusive,int maxExclusive) { Calls++; return ticket; }
    }

    [Theory]
    [InlineData(49,22)]
    [InlineData(50,12)]
    public void InternalFormAwardsItsParentAndDrawsOncePerGrant(int ticket,int expected)
    {
        var s = LessonSession();
        var a = s.State.Party.GetMember("a");
        a.BaseStats[StatType.Wuxing] = 60;
        s.CharacterService.GrantInternalSkill(a,"spring");
        var parent = a.InternalSkills.Single(x=>x.Id=="spring");
        var roll = new LessonRoll(ticket);
        var result = SkillExperienceProgression.TryAddExperience(parent.GetFormSkills().Single(),8,20,roll)!;
        Assert.Same(parent,result.Skill);
        Assert.Equal((expected,1),(result.AddedExperience,roll.Calls));
        Assert.True(parent.Level >= 3);
    }

    [Fact]
    public void PracticeFollowsTheExactEquipmentAndLearningDoesNotLevelTheActor()
    {
        var s = LessonSession();
        var a = s.State.Party.GetMember("a");
        var gear = a.EquippedItems.Values.Single(x=>x.Definition.Id=="iron_blade");
        s.CharacterService.GainExperience("a",10);
        Assert.Equal(10,gear.PracticeExperience);
        var fresh = s.State.EquipmentInstanceFactory.Create(gear.Definition);
        Assert.Equal(0,fresh.PracticeExperience);
        s.SaveGameService.LoadSave(RoundTripTask(s));
        a = s.State.Party.GetMember("a");
        var change = CharacterExperienceProgression.TryAddExperience(a,2,30,()=>throw new Exception(),inBattle:true);
        Assert.Equal(gear.Id,Assert.Single(change.Practice).EquipmentId);
        Assert.False(change.LeveledUp);
        Assert.Equal(1,a.GetExternalSkillLevel("fireball"));
        s.CharacterService.SetGrowTemplate("a","sample_growth");
        s.CharacterService.GainExperience("a",12);
        Assert.Equal(2,a.GetExternalSkillLevel("fireball"));
        Assert.Empty(CharacterExperienceProgression.TryAddExperience(a,1,30,()=>throw new Exception()).Practice);
        Assert.Equal(0,Assert.Single(CharacterExperienceProgression.TryAddExperience(a,1,30,()=>throw new Exception(),inBattle:true).Practice).Added);
    }

    [Fact]
    public void CharacterMultiplierIsAppliedOnceAndDoesNotLeakIntoEquipment()
    {
        var s = LessonSession();
        var a = s.State.Party.GetMember("a");
        a.LearnTalent(new Game.Core.Definitions.TalentDefinition
        {
            Id="double", Name="Double", Affixes=[new Game.Core.Affix.TraitAffix(Game.Core.Affix.TraitId.DoubleExperienceGain)]
        });
        a.RebuildSnapshot();
        s.CharacterService.SetGrowTemplate("a","sample_growth");
        s.CharacterService.GainExperience("a",10);
        Assert.Equal((20,10),(a.Experience,a.EquippedItems.Values.Single(x=>x.Definition.Id=="iron_blade").PracticeExperience));
        a.BaseStats[StatType.Wuxing] = 60;
        s.CharacterService.GrantInternalSkill(a,"spring");
        var parent = a.InternalSkills.Single(x=>x.Id=="spring");
        var roll = new LessonRoll(0);
        var change = SkillExperienceProgression.TryAddExperience(parent,8,20,roll)!;
        Assert.Equal((30,1),(change.AddedExperience,roll.Calls));
    }

    [Fact]
    public void BadMasteryDataAndMissingDeclarationFailBeforePlay()
    {
        foreach (var input in new[]{LessonInput() with {EnableMastery=false}, LessonInput(Lessons.Replace("30,60","0,60")),
            LessonInput(Lessons.Replace("fireball","basic_attack")),LessonInput(Lessons.Replace("spring","missing"))})
            Assert.Throws<ContentLoadException>(()=>new JsonContentLoader().LoadFromMods([TableBase,input]));
    }
}
