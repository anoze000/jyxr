using Game.Application;
using Game.Content.Loading;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Story;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string School = """
        [{"id":"school","actor":"ally_warrior","strict":true,"steps":[
            {"cost":20,"points":1,"stats":{"max_hp":3},"credits":{"art":2}},
            {"cost":30,"points":3,"stats":{"max_hp":5},"credits":{"art":1}},
            {"cost":40,"points":4,"gate":{"round":2,"silver":4,"item":"healing_potion","quantity":1}}],
          "capacities":[{"external":12,"internal":7},{"external":14,"internal":7,"template":"sample_growth"},
            {"external":13,"internal":8,"round":2}]}]
        """;

    private static ModContentInput GrowthInput(string plans, string story = "")
    {
        var input = TableInput("[]") with { EnableGrowth = true };
        File.WriteAllText(Path.Combine(input.DataDirectoryPath, "growth-plans.json"), plans);
        File.WriteAllText(Path.Combine(input.DataDirectoryPath, "grow-templates.json"), """[{"id":"other","name":"Other","statGrowth":{}}]""");
        if (story != "") WriteStory(input.ModDirectoryPath, "school.story", story);
        return input;
    }

    private static GameSession SchoolSession(ModGameplayTests.Host host, string plans = School,
        string script = "# school\nbreakthrough('a','outcome')")
    {
        var data = new JsonContentLoader().LoadFromMods([TableBase, GrowthInput(plans, script)]);
        var s = new GameSession(new GameState(), data, host, capabilities: ConfigCapabilities("rules.growth"));
        s.PartyService.Join("a", "ally_warrior");
        return s;
    }

    [Fact]
    public void StrictCurveBoundaryAndPerLevelAwardsAreIndependentOfBatchSize()
    {
        var s = SchoolSession(new());
        var a = s.State.Party.GetMember("a");
        s.CharacterService.GainExperience("a", 20);
        Assert.Equal(1, a.Level);
        s.CharacterService.GainExperience("a", 1);
        Assert.Equal((2, 1), (a.Level, a.ExperienceProgress(30).CurrentExperience));
        s.CharacterService.GainExperience("a", 30);
        s.PartyService.Join("b", "ally_warrior");
        var b = s.State.Party.GetMember("b");
        var receipt = CharacterExperienceProgression.TryAddExperience(b, 51, 30, () => throw new Exception());
        Assert.Equal(new[] { 2, 3 }, receipt.Awards.Select(row => row.Level));
        Assert.Equal(new[] { 1, 3 }, receipt.Awards.Select(row => row.Points));
        Assert.Equal(52, b.GetBaseStat(StatType.MaxHp));
        Assert.Equal(a.GetBaseStat(StatType.MaxHp), b.GetBaseStat(StatType.MaxHp));
        Assert.Equal((3, 4), (b.Credit("art"), b.UnspentStatPoints));
        var fresh = SchoolSession(new());
        var c = fresh.State.Party.GetMember("a");
        c.SetUnspentStatPoints(int.MaxValue - 1);
        Assert.Throws<OverflowException>(() => fresh.CharacterService.GainExperience("a", 51));
        Assert.Equal((1,0,44), (c.Level, c.Experience, c.GetBaseStat(StatType.MaxHp)));
    }

    [Fact]
    public async Task GateRetainsExperienceAndOnlyPaysOnceAfterRoundAndConfirmation()
    {
        var s = SchoolSession(new(1,0));
        var a = s.State.Party.GetMember("a");
        s.CharacterService.GainExperience("a", 100);
        Assert.Equal(3, a.Level);
        s.State.Currency.AddSilver(4);
        var book = s.ContentRepository.GetItem("healing_potion");
        s.State.Inventory.AddItem(book);
        await s.StoryService.ExecuteAsync("school");
        Assert.Equal(3, a.Level);
        s.State.Adventure.SetRound(2);
        await s.StoryService.ExecuteAsync("school");
        Assert.Equal((3,4), (a.Level,s.State.Currency.Silver));
        Assert.True(s.State.Inventory.ContainsStack(book));
        await s.StoryService.ExecuteAsync("school");
        Assert.Equal((4,8,0), (a.Level,a.UnspentStatPoints,s.State.Currency.Silver));
        Assert.False(s.State.Inventory.ContainsStack(book));
        var save = RoundTripTask(s);
        Assert.Throws<InvalidDataException>(() => new GameSession(new GameState(), s.ContentRepository).SaveGameService.LoadSave(save));
        s.SaveGameService.LoadSave(save);
        await s.StoryService.ExecuteAsync("school");
        s.CharacterService.GainExperience("a", 1000);
        var after = s.State.Party.GetMember("a");
        Assert.Equal((4,100,8,3), (after.Level,after.Experience,after.UnspentStatPoints,after.Credit("art")));
    }

    [Fact]
    public void ChangingCapacityNeverSilentlyForgetsASkill()
    {
        var s = SchoolSession(new());
        var a = s.State.Party.GetMember("a");
        var service = s.CharacterService;
        Assert.Equal(new CapacityView(12,7,0,0), service.Capacity(a));
        service.SetGrowTemplate("a", "sample_growth");
        Assert.Equal(new CapacityView(14,7,0,0), service.Capacity(a));
        for (int i = 2; i < 13; i++)
            a.SetExternalSkillState(TestContentFactory.CreateExternalSkill("art" + i), 1, 0, true);
        service.SetGrowTemplate("a", "other");
        Assert.Equal(new CapacityView(12,7,1,0), service.Capacity(a));
        Assert.Equal(13, a.ExternalSkills.Count);
        Assert.Throws<InvalidOperationException>(() => service.LearnExternalSkill("a", "fireball"));
        service.StudyExternalSkillFromBook(a, "basic_attack", 2);
        Assert.Equal(s.SkillMaxLevelPolicy.GetMaxLevel(s.ContentRepository.GetExternalSkill("basic_attack")), a.GetExternalSkillLevel("basic_attack"));
        s.State.Adventure.SetRound(2);
        Assert.Equal(new CapacityView(13,8,0,0), service.Capacity(a));
    }

    [Fact]
    public void GrowthRequiresOwnerAndCoherentSteps()
    {
        foreach (var input in new[] {GrowthInput(School) with {EnableGrowth = false},
            GrowthInput(School.Replace("\"cost\":30", "\"cost\":0")),
            GrowthInput(School.Replace("healing_potion","iron_blade")),
            GrowthInput(School.Replace("sample_growth","bad"))})
            Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods([TableBase with { EnableGrowth = true }, input]));
    }

    private static string ChoicePlan => School.Replace("\"strict\":true", """
        "strict":true,"choices":[
          {"id":"lake","group":"origin","label":"湖畔","template":"sample_growth","stats":{"max_hp":2},
           "points":1,"credit":"art","spend":2,"gift":"healing_potion","quantity":1},
          {"id":"hill","group":"origin","label":"山间","stats":{"max_mp":2}}]
        """);

    [Fact]
    public async Task PreviewCancelAndReloadNeverRepeatCharacterCreationGifts()
    {
        var host = new ModGameplayTests.Host(0,1,0,0);
        var s = SchoolSession(host, ChoicePlan, "# choose\ngrowth_choose('a','origin','answer')");
        var a = s.State.Party.GetMember("a");
        s.CharacterService.GainExperience("a", 21);
        await s.StoryService.ExecuteAsync("choose");
        Assert.Equal((47,1,2), (a.GetBaseStat(StatType.MaxHp),a.UnspentStatPoints,a.Credit("art")));
        Assert.Null(a.Selection("origin"));
        Assert.Empty(s.State.Inventory.Entries);
        await s.StoryService.ExecuteAsync("choose");
        Assert.Equal((49,0,0), (a.GetBaseStat(StatType.MaxHp),a.UnspentStatPoints,a.Credit("art")));
        Assert.Equal(14, s.CharacterService.Capacity(a).External);
        var save = RoundTripTask(s);
        s.SaveGameService.LoadSave(save);
        await s.StoryService.ExecuteAsync("choose");
        Assert.Equal("lake", s.State.Party.GetMember("a").Selection("origin"));
        Assert.Equal(1, Assert.IsType<StackInventoryEntry>(Assert.Single(s.State.Inventory.Entries)).Quantity);
        Assert.Equal(4, host.Choices.Count);
        save.Characters.Single().Growth!.Credits["art"] = 2;
        var before = s.State;
        Assert.Throws<InvalidDataException>(() => s.SaveGameService.LoadSave(save));
        Assert.Same(before, s.State);
    }

    [Fact]
    public async Task ChoiceRefusesInsufficientBudgetAndChangedOwner()
    {
        var host = new ModGameplayTests.Host(0);
        var s = SchoolSession(host, ChoicePlan, "# choose\ngrowth_choose('a','origin','answer')");
        await s.StoryService.ExecuteAsync("choose");
        Assert.True(s.State.Story.TryGetVariable("answer", out var failure));
        Assert.Equal("insufficient", failure.Text);
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Pending = pending.Task;
        s.CharacterService.GainExperience("a", 21);
        var choice = s.StoryService.ExecuteAsync("choose");
        s.State.Party.MoveToReserves("a");
        s.State.Party.MoveToMembers("a");
        pending.SetResult(0);
        await choice;
        Assert.True(s.State.Story.TryGetVariable("answer", out var stale));
        Assert.Equal("stale", stale.Text);
        Assert.Empty(s.State.Inventory.Entries);
    }

    [Fact]
    public void JoiningAtHigherLevelDoesNotCreatePhantomAwardsWhenRestoring()
    {
        var input = GrowthInput(School.Replace("ally_warrior","senior"));
        File.WriteAllText(Path.Combine(input.DataDirectoryPath, "characters.json"), """
            [{"id":"senior","name":"Senior","level":2,"stats":{"max_hp":40},"externalSkills":[],
              "internalSkills":[],"talentIds":[],"equipmentIds":[]}]
            """);
        var data = new JsonContentLoader().LoadFromMods([TableBase,input]);
        var s = new GameSession(new GameState(),data,capabilities: ConfigCapabilities("rules.growth"));
        s.PartyService.Join("c","senior");
        s.SaveGameService.LoadSave(RoundTripTask(s));
        Assert.Equal(0, s.State.Party.GetMember("c").Credit("art"));
        s.CharacterService.LevelUp("c");
        s.SaveGameService.LoadSave(RoundTripTask(s));
        var restored = s.State.Party.GetMember("c");
        Assert.Equal((3,1,3,45), (restored.Level,restored.Credit("art"),restored.UnspentStatPoints,restored.GetBaseStat(StatType.MaxHp)));
    }

    [Fact]
    public void BattleUseAndStoryGrantConsumeTheSameExperienceCurve()
    {
        var s = SchoolSession(new());
        s.PartyService.Join("b","ally_warrior");
        s.CharacterService.GainExperience("a",18);
        var a = s.State.Party.GetMember("a");
        var u = new Game.Core.Battle.BattleUnit("a",a,1,new(0,0)) { ActionGauge = 100 };
        var v = new Game.Core.Battle.BattleUnit("b",s.State.Party.GetMember("b"),2,new(1,0));
        var state = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(4,4),[u,v]);
        var engine = new Game.Core.Battle.BattleEngine();
        engine.BeginAction(state,u.Id);
        Assert.True(engine.CastSkill(state,u.Id,a.ExternalSkills.First(x => x.Id == "basic_attack"),v.Position).Success);
        Assert.Equal((2,21,2), (a.Level,a.Experience,a.Credit("art")));
    }
}
