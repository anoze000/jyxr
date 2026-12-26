using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Story;
using BattleOutcome = Game.Core.Story.BattleOutcome;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string CampField = """
        [{"id":"yard_map","name":"Camp","background":"battle_bg/sample_map",
          "participants":[{"team":1,"partyIndex":7,"position":{"x":2,"y":1}}],
          "randomParticipants":[{"team":2,"position":{"x":8,"y":1},"facing":1},
            {"team":2,"position":{"x":9,"y":2},"boss":true,"name":"Captain"}]}]
        """;
    private const string CampPools = """
        {"slots":["guard","chief"],"unique":true,"retries":1,"pools":{
          "guard":{"templates":[{"id":"enemy_brute","weight":2},{"id":"enemy_brute"},{"id":"enemy_acolyte"}]},
          "chief":{"templates":[{"id":"enemy_acolyte"},{"id":"enemy_brute"}],"fallback":"enemy_scout",
            "talents":[{"id":"bloodlust"},{"id":"battle_focus"}],"talentCount":1,
            "stats":{"max_hp":20,"max_mp":5},"skillBonus":2,"levelBonus":3}
        }}
        """;
    private const string CampStory = """
        # camp
        battle_entry raid
        - win
          change_silver(100)
        - lose
          change_silver(10)
        - cancel
          change_silver(1)
        """;

    private static ModContentInput EncounterPack(string pools = CampPools, string map = CampField,
        string? story = null, string settings = "\"deployment\":{},\"roundScaling\":false,")
    {
        var input = ModePack("""
            {"modes":[{"id":"camp","parameters":{SETTINGS"encounter":POOLS}},{"id":"night","extends":"camp"}],
             "entries":[{"id":"raid","mode":"night","battle":"yard_map"},
                        {"id":"siege","mode":"night","battle":"yard_map","parameters":{"difficulty":"hard"}}]}
            """.Replace("SETTINGS", settings).Replace("POOLS", pools), story) with
            { EnableDeployment = true, EnableEncounter = true };
        File.WriteAllText(Path.Combine(input.ModDirectoryPath, "data", "battles.json"), map);
        return input;
    }

    private sealed class EncounterDraws(params int[] draws) : IRandomService
    {
        internal List<int> Edges { get; } = [];
        public double NextDouble() => throw new InvalidOperationException("Unexpected float draw.");
        public int NextInt(int minInclusive, int maxExclusive)
        {
            Assert.Equal(0, minInclusive);
            var draw = draws[Edges.Count];
            Assert.InRange(draw, 0, maxExclusive - 1);
            Edges.Add(maxExclusive);
            return draw;
        }
    }

    private static GameSession CampSession(EncounterDraws random, string pools = CampPools,
        string map = CampField, IRuntimeHost? host = null, bool scaling = false)
    {
        var input = EncounterPack(pools, map, host == null ? null : CampStory,
            scaling ? "\"deployment\":{}," : "\"deployment\":{},\"roundScaling\":false,");
        var repo = new JsonContentLoader().LoadFromMods([TableBase, input]);
        var game = CreateContext(CreateTempProjectDataRoot(), "yard", ModType.Game);
        var caps = new ModLoadout(game with { Manifest = game.Manifest with
            { Capabilities = [new("battle.modes","1.2"), new("story.flow","1.0")] } }, []).Capabilities;
        var s = host == null ? new GameSession(new GameState(), repo, randomService: random, capabilities: caps)
            : new GameSession(new GameState(), repo, host, randomService: random, capabilities: caps);
        s.PartyService.Join("a", "ally_warrior");
        return s;
    }

    private static BattleState Raid(GameSession s, string entry = "raid")
    {
        using var run = s.BattleService.BeginChallenge(entry);
        using var stage = run.OpenStage();
        return s.BattleService.BuildBattleState(StageRequest(stage));
    }

    [Theory]
    [InlineData(0,0,"enemy_brute","enemy_acolyte",28)]
    [InlineData(1,0,"enemy_brute","enemy_acolyte",28)]
    [InlineData(2,1,"enemy_brute","enemy_acolyte",28)]
    [InlineData(3,2,"enemy_acolyte","enemy_brute",48)]
    public void Encounter_WeightedBoundaryDuplicateRowsAndBossIdentity(int draw, int index,
        string guard, string captain, int hp)
    {
        var rng = new EncounterDraws(draw,0,1);
        var s = CampSession(rng);
        var field = Raid(s);
        var origins = field.RuleSettings.EnemyOrigins;
        Assert.Equal(2, origins.Count);
        Assert.False(origins[0].Boss);
        Assert.Equal((guard, (int?)index), (origins[0].Template, origins[0].CandidateIndex));
        Assert.Equal(BattleFacing.Right, field.GetUnitAt(new(8,1))!.Facing);
        var chief = origins[1];
        Assert.True(chief.Boss);
        Assert.False(chief.UsedFallback);
        Assert.Equal(("chief",captain), (chief.Pool,chief.Template));
        var unit = field.GetUnitAt(new(9,2))!;
        Assert.Equal(chief.UnitId, unit.Id);
        Assert.Equal("Captain", unit.Character.Name);
        Assert.Equal(hp + 20, unit.Character.GetBaseStat(StatType.MaxHp));
        Assert.Equal(4, unit.Character.Level);
        Assert.All(unit.Character.ExternalSkills, skill => Assert.Equal(3, skill.Level));
        Assert.Equal("battle_focus", Assert.Single(chief.AddedTalents));
        Assert.True(unit.Character.HasTalent("battle_focus"));
        Assert.Equal([4,2,2], rng.Edges);
        Assert.Equal(3, s.Sampling.Consumed);
    }

    [Fact]
    public void Encounter_RetryRemovesOnlyRejectedPositionAndHonorsLimit()
    {
        var rng = new EncounterDraws(0,1,0);
        var s = CampSession(rng);
        var field = Raid(s);
        Assert.Equal("enemy_acolyte", field.RuleSettings.EnemyOrigins[1].Template);
        Assert.False(s.Sampling.Trace[1].Accepted);
        Assert.Equal("bloodlust", Assert.Single(field.RuleSettings.EnemyOrigins[1].AddedTalents));
        Assert.Equal([4,2,2], rng.Edges);
        var other = CampSession(new EncounterDraws(0,1,0), CampPools.Replace("\"retries\":1","\"retries\":0"));
        var fallback = Raid(other).RuleSettings.EnemyOrigins[1];
        Assert.True(fallback.UsedFallback);
        Assert.Equal("enemy_scout", fallback.Template);
        Assert.Equal("bloodlust", Assert.Single(fallback.AddedTalents));
    }

    [Fact]
    public void Encounter_ReplaysBySessionAndResetsUniquenessBetweenStages()
    {
        var s = CampSession(new EncounterDraws(0,0,1, 0,0,1));
        using var run = s.BattleService.BeginChallenge("raid");
        var first = run.OpenStage();
        var one = s.BattleService.BuildBattleState(StageRequest(first));
        var npc = one.Units[2].Character;
        npc.AddBaseStat(StatType.MaxHp,500);
        npc.Name = "changed";
        npc.ExternalSkills[0].Level = 9;
        first.Dispose();
        using var second = run.OpenStage();
        var two = s.BattleService.BuildBattleState(StageRequest(second));
        var next = two.Units[2].Character;
        Assert.NotSame(npc, next);
        Assert.NotSame(npc.EquippedItems.Values.Single(),next.EquippedItems.Values.Single());
        Assert.Equal(48, next.GetBaseStat(StatType.MaxHp));
        Assert.Equal("Captain", next.Name);
        Assert.Equal(3, next.ExternalSkills[0].Level);
        Assert.Equal(28, next.Definition.Stats[StatType.MaxHp]);
        Assert.Empty(next.Definition.TalentIds);
        Assert.Equal(1, next.Definition.ExternalSkills[0].Level);
        Assert.Equal(one.RuleSettings.EnemyOrigins.Select(x => x.UnitId),two.RuleSettings.EnemyOrigins.Select(x => x.UnitId));
        Assert.Equal(6, s.Sampling.Consumed);
        var replay = CampSession(new EncounterDraws(0,0,1));
        var third = Raid(replay);
        Assert.Equal(next.UnlockedTalents.Select(t => t.Id), third.Units[2].Character.UnlockedTalents.Select(t => t.Id));
        Assert.Equal(s.Sampling.Trace.Take(3), replay.Sampling.Trace);
    }

    private const string SimplePools = """
        {"slots":["crew","crew"],"pools":{"crew":{"templates":[{"id":"enemy_brute"}]}}}
        """;

    [Theory]
    [InlineData(false,0)]
    [InlineData(true,2)]
    public void Encounter_FixedDrawPolicyAndRepeatedTemplatesCreateIndependentUnits(bool fixedDraw, int count)
    {
        var s = CampSession(new EncounterDraws(0,0), SimplePools.Replace("\"slots\"", $"\"drawFixed\":{(fixedDraw ? "true" : "false")},\"slots\""));
        var field = Raid(s);
        var first = field.Units[1];
        var other = field.Units[2];
        Assert.NotEqual(first.Id, other.Id);
        Assert.NotSame(first.Character, other.Character);
        Assert.NotSame(first.Character.ExternalSkills[0],other.Character.ExternalSkills[0]);
        Assert.Equal(count,s.Sampling.Consumed);
        Assert.Same(first.Character.Definition, other.Character.Definition);
    }

    [Theory]
    [InlineData("raid","enemy_acolyte")]
    [InlineData("siege","enemy_brute")]
    public void Encounter_DifficultyFiltersBeforeSamplingAndZeroWeightCannotWin(string id, string expected)
    {
        var s = CampSession(new EncounterDraws(), """
            {"slots":["crew","crew"],"pools":{"crew":{"templates":[{"id":"enemy_scout","weight":0},
              {"id":"enemy_brute","difficulty":"hard"},{"id":"enemy_acolyte","difficulty":"normal"}]}}}
            """);
        var field = Raid(s,id);
        Assert.All(field.RuleSettings.EnemyOrigins, x => Assert.Equal(expected, x.Template));
        Assert.Equal(0, s.Sampling.Consumed);
        Assert.Equal(GameDifficulty.Normal, s.State.Adventure.Difficulty);
    }

    [Fact]
    public void Encounter_InsufficientTalentsRejectOrKeepExistingWithoutDuplicates()
    {
        var pools = """
            {"slots":["crew","crew"],"pools":{"crew":{"templates":[{"id":"enemy_scout"}],
              "talentCount":1,"talents":[{"id":"battle_focus"}]}}}
            """;
        var refused = CampSession(new EncounterDraws(),pools);
        Assert.Contains("天赋", Assert.ThrowsAny<InvalidOperationException>(() => Raid(refused)).Message);
        Assert.False(refused.BattleService.InChallenge);
        var allowed = CampSession(new EncounterDraws(),pools.Replace("\"talentCount\"", "\"allowFewerTalents\":true,\"talentCount\""));
        var field = Raid(allowed);
        Assert.All(field.RuleSettings.EnemyOrigins,x => Assert.Empty(x.AddedTalents));
        Assert.All(field.Units.Skip(1),u => Assert.Single(u.Character.UnlockedTalents));
        Assert.Equal(0,allowed.Sampling.Consumed);
    }

    [Fact]
    public void Encounter_TalentsRetryExistingThenDoNotRepeatOnSecondDraw()
    {
        var rng = new EncounterDraws(0,1,1,0);
        var s = CampSession(rng, """
            {"slots":["crew","crew"],"retries":1,"pools":{"crew":{"templates":[{"id":"enemy_scout"}],
              "allowFewerTalents":true,"talentCount":2,"talents":[{"id":"battle_focus"},{"id":"bloodlust"}]}}}
            """);
        var field = Raid(s);
        Assert.All(field.RuleSettings.EnemyOrigins, x => Assert.Equal("bloodlust",Assert.Single(x.AddedTalents)));
        Assert.All(field.Units.Skip(1),u => Assert.Equal(2, u.Character.UnlockedTalents.Count));
        Assert.Equal([2,2,2,2],rng.Edges);
    }

    [Fact]
    public void Encounter_NpcLevelAndSkillCapsAndRoundScalingAreAppliedOnce()
    {
        var pools = SimplePools.Replace("\"templates\"", "\"levelBonus\":70,\"skillBonus\":50,\"stats\":{\"max_hp\":12},\"templates\"");
        var s = CampSession(new EncounterDraws(), pools, scaling:true);
        s.State.Adventure.SetRound(3);
        var unit = Raid(s).Units[1];
        Assert.Equal(78,unit.Character.GetBaseStat(StatType.MaxHp));
        Assert.Equal(s.Config.MaxLevel, unit.Character.Level);
        Assert.All(unit.Character.ExternalSkills,x => Assert.Equal(s.Config.AbsoluteSkillMaxLevel,x.Level));
        Assert.Equal(48, unit.Character.Definition.Stats[StatType.MaxHp]);
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("stale")]
    [InlineData("ally")]
    [InlineData("duplicate")]
    public void Encounter_RejectedSelectionsAndDuplicateSubmissionsNeverDraw(string scenario)
    {
        var map = scenario == "ally" ? CampField.Replace("\"team\":2","\"team\":1") : CampField;
        var s = CampSession(new EncounterDraws(0,0,0), map:map);
        using var run = s.BattleService.BeginChallenge("raid");
        var stage = run.OpenStage();
        var req = StageRequest(stage);
        Assert.Equal(0, s.Sampling.Consumed);
        if (scenario == "stale") stage.Dispose();
        if (scenario == "invalid") req = req with { SelectedCharacterIds = ["a","a"] };
        if (scenario == "duplicate") s.BattleService.BuildBattleState(req);
        var counter = s.Sampling.Consumed;
        Assert.ThrowsAny<InvalidOperationException>(() => s.BattleService.BuildBattleState(req));
        Assert.Equal(counter,s.Sampling.Consumed);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("zero")]
    [InlineData("usedFallback")]
    [InlineData("fixed")]
    public void Encounter_ExhaustionRejectsBeforeSettlementAndClosesStage(string kind)
    {
        var pools = SimplePools;
        var map = CampField;
        if (kind == "empty") pools = pools.Replace("[{\"id\":\"enemy_brute\"}]","[]");
        if (kind == "zero") pools = pools.Replace("\"id\":\"enemy_brute\"", "\"id\":\"enemy_brute\",\"weight\":0");
        if (kind is "usedFallback" or "fixed")
            pools = pools.Replace("\"slots\"", "\"unique\":true,\"retries\":64,\"slots\"")
                .Replace("\"templates\"", "\"fallback\":\"enemy_brute\",\"templates\"");
        if (kind == "fixed") map = map.Replace("\"participants\":[",
            "\"participants\":[{\"team\":2,\"position\":{\"x\":6,\"y\":1},\"characterId\":\"enemy_brute\"},");
        var s = CampSession(new EncounterDraws(),pools,map);
        using var run = s.BattleService.BeginChallenge("raid");
        var request = StageRequest(run.OpenStage());
        var error = Assert.ThrowsAny<InvalidOperationException>(() => s.BattleService.BuildBattleState(request));
        Assert.Contains(kind == "usedFallback" ? "第 2" : "第 1",error.Message);
        Assert.Null(run.CurrentStage);
        Assert.Equal(0,s.Sampling.Consumed);
        Assert.Throws<InvalidOperationException>(() => s.BattleService.BuildBattleState(request));
        Assert.Single(s.State.Party.Members);
        Assert.Equal(0,s.State.Currency.Silver);
    }

    [Theory]
    [InlineData("\"retries\":1","\"retries\":65","重抽")]
    [InlineData("\"retries\":1","\"retries\":-1","重抽")]
    [InlineData("\"weight\":2","\"weight\":-1","权重")]
    [InlineData("\"weight\":2","\"weight\":2147483647","权重")]
    [InlineData("\"weight\":2","\"difficulty\":\"medium\"","难度")]
    [InlineData("\"guard\",\"chief\"","\"guard\"","随机位数量")]
    [InlineData("\"guard\",\"chief\"","\"guard\",\"missing\"","未知候选池")]
    [InlineData("\"enemy_acolyte\"","\"missing\"","未知人物模板")]
    [InlineData("\"bloodlust\"","\"bad\"","未知天赋")]
    [InlineData("\"enemy_scout\"","\"bad\"","回退模板")]
    [InlineData("\"max_hp\":20","\"max_hp\":-1","属性强化")]
    [InlineData("\"max_hp\":20","\"max_hp\":2147483647","溢出")]
    [InlineData("\"levelBonus\":3","\"levelBonus\":-3","强化")]
    [InlineData("\"talentCount\":1","\"talentCount\":65","天赋抽取数")]
    [InlineData("\"talentCount\":1","\"talentCount\":0","天赋抽取数")]
    [InlineData("\"unique\":true","\"notAPolicy\":true","notAPolicy")]
    public void Encounter_BadDataFailsAtLoadWithOwner(string oldText, string newText, string reason)
    {
        var input = EncounterPack(CampPools.Replace(oldText,newText));
        var error = Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods([TableBase,input]));
        Assert.Contains("yard", error.Message);
        Assert.Contains(reason, error.Message);
    }

    [Fact]
    public void Encounter_DefinitionAndCallerMustEachDeclareTheVersion()
    {
        var writer = EncounterPack() with { EnableEncounter = false };
        Assert.Contains("1.2", Assert.Throws<ContentLoadException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase, writer])).Message);
        var noDeploy = EncounterPack(settings:"");
        Assert.Contains("deployment", Assert.Throws<ContentLoadException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase, noDeploy])).Message);
        var dir = CreateSparseAddonDirectory();
        WriteStory(dir,"other.story",CampStory);
        var reader = new ModContentInput("other",dir,false)
            {EnableBattleModes=true,EnableDeployment=true,EnableStoryFlow=true};
        Assert.Contains("1.2", Assert.Throws<InvalidOperationException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase,EncounterPack(),reader])).Message);
    }

    [Theory]
    [InlineData("1.1",false,false)]
    [InlineData("1.2",true,false)]
    [InlineData("1.2",false,true)]
    public void Encounter_OptionalOrOlderDeclarationsCannotEnableGeneration(string version,bool optional,bool enabled)
    {
        var manifest = CreateContext(CreateTempProjectDataRoot(), "yard", ModType.Game).Manifest with
        {
            Capabilities = [new("battle.modes",version,optional)]
        };
        Assert.Equal(enabled, ModCapabilities.RequestsEncounter(manifest));
    }

    private sealed class CampHost(bool cancel) : IRuntimeHost
    {
        public GameSession Session { get; set; } = null!;
        public List<string> Messages { get; } = [];
        public ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext context,CancellationToken token)
        {
            if (cancel) return new(BattleOutcome.Cancel);
            Session.BattleService.BuildBattleState(new OrdinaryBattleRequest(context.BattleId,["a"])
            {
                Instance = context.Instance
            });
            return new(BattleOutcome.Win);
        }
        public ValueTask DialogueAsync(DialogueContext dialogue,CancellationToken token)
        {
            Messages.Add(dialogue.Text);
            return ValueTask.CompletedTask;
        }
        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice,CancellationToken token) => new(0);
    }

    [Theory]
    [InlineData("cancel",1,0)]
    [InlineData("empty",1,0)]
    [InlineData("ok",100,3)]
    public async Task Encounter_StoryRejectsGracefullyOrCompletesOnce(string path,int silver,int samples)
    {
        var host = new CampHost(path == "cancel");
        var pools = path == "empty" ? SimplePools.Replace("[{\"id\":\"enemy_brute\"}]","[]") : CampPools;
        var s = host.Session = CampSession(new EncounterDraws(0,0,0),pools,host:host);
        Assert.Equal(StoryOutcome.Completed, await s.StoryService.ExecuteAsync("camp"));
        Assert.Equal(silver,s.State.Currency.Silver);
        Assert.Equal(samples,s.Sampling.Consumed);
        Assert.False(s.BattleService.InChallenge);
        Assert.Null(s.Execution.Pending);
        if (path == "empty") Assert.Contains("没有可用模板", Assert.Single(host.Messages));
        else Assert.Empty(host.Messages);
    }
}
