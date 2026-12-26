using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Model;
using Game.Core.Story;
using BattleOutcome = Game.Core.Story.BattleOutcome;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string DeploymentMap = """
        [{"id":"yard_map","name":"Pass","background":"battle_bg/sample_map",
          "participants":[{"team":1,"partyIndex":7,"position":{"x":1,"y":1}},
                          {"team":1,"partyIndex":2,"position":{"x":1,"y":2}},
                          {"team":1,"partyIndex":5,"position":{"x":1,"y":3}},
                          {"team":2,"characterId":"enemy_brute","position":{"x":8,"y":1}}]}]
        """;
    private const string Pair = """
        {"minimum":2,"maximum":2,"bindings":{"b":7},"forbidden":["c"],
         "excludedPositions":[{"x":1,"y":3}],
         "placements":[{"participant":0,"position":{"x":3,"y":2},"facing":1}]}
        """;
    private const string DeploymentStory = """
        # pass
        battle_entry pair
        - win
          change_silver(7)
        - lose
          change_silver(2)
        - cancel
          change_silver(1)
        """;

    private static ModContentInput DeploymentPack(string policy, string map = DeploymentMap, string? script = null)
    {
        var bindings = """
            {"modes":[{"id":"parent","parameters":{"deployment":POLICY}},
                       {"id":"child","extends":"parent","parameters":{"roundScaling":false}}],
             "entries":[{"id":"pair","mode":"child","battle":"yard_map"},
                        {"id":"solo","mode":"child","battle":"yard_map",
                         "parameters":{"deployment":{"duel":true,"required":["a"]}}}]}
            """.Replace("POLICY", policy);
        var pack = ModePack(bindings, script) with { EnableDeployment = true };
        File.WriteAllText(Path.Combine(pack.ModDirectoryPath, "data", "battles.json"), map);
        return pack;
    }

    private static GameSession DeploymentSession(string policy = Pair, string map = DeploymentMap,
        IRuntimeHost? host = null, string? script = null, int player = 1)
    {
        var repository = new JsonContentLoader().LoadFromMods([TableBase, DeploymentPack(policy, map, script)]);
        var game = CreateContext(CreateTempProjectDataRoot(), "yard", ModType.Game);
        var context = game with { Manifest = game.Manifest with
        {
            Capabilities = [new("battle.modes","1.1"), new("story.flow","1.0")]
        }};
        var caps = new ModLoadout(context, []).Capabilities;
        var config = new GameConfig
        {
            BattlePlayerTeam = player, EnemyRandomTalentIds = [], EnemyRandomTalentCrazy1Ids = [],
            EnemyRandomTalentCrazy2Ids = [], EnemyRandomTalentCrazy3Ids = [],
            OrdinaryBattleDropChance = 0, BattleGoldDropChance = 0
        };
        var s = host == null ? new GameSession(new GameState(), repository, config: config, capabilities: caps)
            : new GameSession(new GameState(), repository, host, config: config, capabilities: caps);
        s.PartyService.Join("a", "ally_warrior");
        s.PartyService.Join("b", "ally_mage");
        s.PartyService.Join("c", "ally_cleric");
        return s;
    }

    private static OrdinaryBattleRequest Deploy(BattleStage stage, params string[] ids) =>
        new(stage.Instance.Entry.BattleId, ids) { Instance = stage.Instance };

    [Fact]
    public void Deployment_SparseSlotsBindOnceWithoutChangingTheSharedFieldOrParty()
    {
        var s = DeploymentSession();
        var party = s.State.Party;
        var revision = party.MembershipRevision;
        var original = s.ContentRepository.GetBattle("yard_map");
        using var run = s.BattleService.BeginChallenge("pair");
        using var stage = run.OpenStage();
        var plan = s.BattleService.GetDeployment(stage.Instance);
        Assert.Equal((2, 2), (plan.Minimum, plan.Maximum));
        Assert.Contains("b", plan.Required);
        Assert.Contains("c", plan.Forbidden);
        Assert.Null(plan.Validate(["b","a"]));
        var request = Deploy(stage, "b", "a");
        var field = s.BattleService.BuildBattleState(request);
        Assert.Equal(3, field.Units.Count);
        var front = field.GetUnitAt(new GridPosition(3, 2))!;
        Assert.Same(party.GetMember("b"), front.Character);
        Assert.Equal(BattleFacing.Right, front.Facing);
        Assert.Same(party.GetMember("a"), field.GetUnitAt(new GridPosition(1, 2))!.Character);
        Assert.Null(field.GetUnitAt(new GridPosition(1, 3)));
        Assert.Equal(new GridPosition(1, 1), original.Participants[0].Position);
        Assert.Equal(revision, party.MembershipRevision);
        Assert.Throws<InvalidOperationException>(() => s.BattleService.BuildBattleState(request));
        Assert.NotNull(plan.Problem);
    }

    [Fact]
    public void Deployment_UnboundMembersFollowRosterOrderAndSwapCoordinatesAtomically()
    {
        var s = DeploymentSession("""
            {"placements":[{"participant":0,"position":{"x":1,"y":2}},
                           {"participant":1,"position":{"x":1,"y":1}}]}
            """);
        using var run = s.BattleService.BeginChallenge("pair");
        using var stage = run.OpenStage();
        var field = s.BattleService.BuildBattleState(Deploy(stage, "c","a","b"));
        Assert.Equal("a", field.GetUnitAt(new(1, 1))!.Character.Id);
        Assert.Equal("b", field.GetUnitAt(new(1, 3))!.Character.Id);
        Assert.Equal("c", field.GetUnitAt(new(1, 2))!.Character.Id);
    }

    [Theory]
    [InlineData("a,a","重复")]
    [InlineData("b,c","不可选")]
    [InlineData("a","必选")]
    [InlineData("b","人数")]
    [InlineData("b,absent","正式队伍")]
    [InlineData("b,follower","正式队伍")]
    [InlineData("b,reserve","正式队伍")]
    public void Deployment_PanelAndDirectConstructionRejectTheSameInvalidDraft(string input, string reason)
    {
        var s = DeploymentSession();
        s.PartyService.Follow("follower","ally_mage");
        s.PartyService.Join("reserve","ally_mage");
        s.PartyService.Leave("reserve");
        using var run = s.BattleService.BeginChallenge("pair");
        using var stage = run.OpenStage();
        var ids = input.Split(',');
        var problem = stage.Deployment!.Validate(ids);
        Assert.Contains(reason, problem!);
        var error = Assert.Throws<InvalidOperationException>(() => s.BattleService.BuildBattleState(Deploy(stage, ids)));
        Assert.Equal(problem, error.Message);
        Assert.Null(run.CurrentStage);
        Assert.Equal(["a","b","c"], s.State.Party.Members.Select(m => m.Id));
    }

    [Theory]
    [InlineData("missing","必选人物")]
    [InlineData("follow","正式队伍")]
    [InlineData("down","倒下")]
    [InlineData("blocked","合法站位")]
    [InlineData("none","合法出战空位")]
    [InlineData("required","人数冲突")]
    [InlineData("small","不足")]
    [InlineData("wrongSide","玩家阵营")]
    [InlineData("base","同时必选与禁选")]
    public void Deployment_ExplainsImpossibleFormationBeforeShowingSelection(string kind, string reason)
    {
        var policy = kind switch
        {
            "blocked" => Pair.Replace("\"b\":7", "\"b\":5"),
            "none" => """{"excludedPositions":[{"x":1,"y":1},{"x":1,"y":2},{"x":1,"y":3}]}""",
            "required" => """{"maximum":1,"required":["a","b"]}""",
            "small" => """{"minimum":2,"forbidden":["a","b"]}""",
            "wrongSide" => """{"placements":[{"participant":1,"team":2}]}""",
            _ => Pair
        };
        var map = kind == "base" ? DeploymentMap.Replace("\"participants\"", "\"requiredCharacterIds\":[\"c\"],\"participants\"") : DeploymentMap;
        var s = DeploymentSession(policy, map);
        if (kind == "missing") s.PartyService.Leave("b");
        if (kind == "follow") s.PartyService.Follow("b", "ally_mage");
        if (kind == "down") s.State.Party.GetMember("b").ApplyBattleCarryover(0, 1, 0);
        using var run = s.BattleService.BeginChallenge("pair");
        using var stage = run.OpenStage();
        Assert.Contains(reason, stage.Deployment!.Problem!);
        Assert.Throws<InvalidOperationException>(() => s.BattleService.BuildBattleState(Deploy(stage, "a","b")));
    }

    [Theory]
    [InlineData("move")]
    [InlineData("leaveRejoin")]
    [InlineData("down")]
    [InlineData("load")]
    [InlineData("dispose")]
    public void Deployment_OldSelectionCannotOverwriteNewPartyOrNextStage(string change)
    {
        var s = DeploymentSession();
        using var run = s.BattleService.BeginChallenge("pair");
        var stage = run.OpenStage();
        var plan = stage.Deployment!;
        var request = Deploy(stage,"a","b");
        Assert.Null(plan.Validate(request.SelectedCharacterIds));
        switch (change)
        {
            case "move": s.PartyService.MoveMember("b", 0); break;
            case "leaveRejoin": s.PartyService.Leave("a"); s.PartyService.Join("a","ally_warrior"); break;
            case "down": s.State.Party.GetMember("a").ApplyBattleCarryover(0, 1, 0); break;
            case "load": s.ReplaceState(new GameState()); break;
            case "dispose": stage.Dispose(); run.OpenStage(); break;
        }
        var latest = s.State.Party.Members.ToArray();
        Assert.NotNull(plan.Validate(request.SelectedCharacterIds));
        Assert.Throws<InvalidOperationException>(() => s.BattleService.BuildBattleState(request));
        Assert.Equal(latest, s.State.Party.Members);
        if (change == "dispose")
        {
            Assert.Equal(2, run.CurrentStage!.Instance.Stage);
            Assert.Equal(3, s.BattleService.BuildBattleState(Deploy(run.CurrentStage,"a","b")).Units.Count);
        }
    }

    [Fact]
    public void Deployment_SoloOverridesPairRestrictionsWithoutLeakingBack()
    {
        var s = DeploymentSession();
        using (var solo = s.BattleService.BeginChallenge("solo"))
        {
            var stage = solo.OpenStage();
            Assert.NotNull(stage.Deployment!.Validate(["a","b"]));
            Assert.NotNull(stage.Deployment.Validate(["b"]));
            var field = s.BattleService.BuildBattleState(Deploy(stage,"a"));
            Assert.Equal(2, field.Units.Count);
            Assert.Equal("a", field.GetUnitAt(new(1,2))!.Character.Id);
        }
        using var pair = s.BattleService.BeginChallenge("pair");
        Assert.Contains("b", pair.OpenStage().Deployment!.Required);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Deployment_DuelRejectsAdditionalAlliesOrOpponents(int extraTeam)
    {
        var s = DeploymentSession("{}", map: DeploymentMap.Replace("\"team\":1,\"partyIndex\":7",
            $"\"team\":{extraTeam},\"characterId\":\"ally_warrior\""));
        using var solo = s.BattleService.BeginChallenge("solo");
        Assert.Contains("单挑", solo.OpenStage().Deployment!.Problem!);
    }

    [Fact]
    public void Deployment_PlayerSideComesFromConfigurationNotFromTeamOne()
    {
        var s = DeploymentSession("""
            {"placements":[{"participant":0,"team":2},{"participant":1,"team":2},
                           {"participant":2,"team":2},{"participant":3,"team":1}]}
            """, player: 2);
        using var run = s.BattleService.BeginChallenge("pair");
        var field = s.BattleService.BuildBattleState(Deploy(run.OpenStage(),"c"));
        Assert.Equal(2, field.GetUnitAt(new(1,2))!.Team);
        Assert.Equal(1, field.GetUnitAt(new(8,1))!.Team);
    }

    [Fact]
    public void Deployment_NamedAllyConsumesNoManualSlotAndCannotDeployTwice()
    {
        var map = DeploymentMap.Replace("\"partyIndex\":7","\"characterId\":\"a\"");
        var s = DeploymentSession("""{"required":["a","b"]}""", map);
        using var run = s.BattleService.BeginChallenge("pair");
        var stage = run.OpenStage();
        Assert.Contains("a", stage.Deployment!.Forbidden);
        Assert.NotNull(stage.Deployment.Validate(["a","b"]));
        var field = s.BattleService.BuildBattleState(Deploy(stage,"b"));
        Assert.Same(s.State.Party.GetMember("a"), field.GetUnitAt(new(1,1))!.Character);
        Assert.Equal(3, field.Units.Count);
    }

    [Fact]
    public void Deployment_FixedOnlyUsesTemplateInsteadOfBorrowingAReserveOrOpponent()
    {
        const string map = """
            [{"id":"yard_map","name":"Pass","background":"battle_bg/sample_map",
              "participants":[{"team":1,"characterId":"ally_mage","position":{"x":1,"y":1}},
                              {"team":2,"characterId":"ally_mage","position":{"x":8,"y":1}}]}]
            """;
        var s = DeploymentSession("{}", map);
        s.PartyService.Join("ally_mage");
        var original = s.State.Party.GetMember("ally_mage");
        s.PartyService.Leave("ally_mage");
        using var run = s.BattleService.BeginChallenge("pair");
        var stage = run.OpenStage();
        Assert.Null(stage.Deployment!.Validate([]));
        var field = s.BattleService.BuildBattleState(Deploy(stage));
        Assert.All(field.Units, unit => Assert.NotSame(original, unit.Character));
        Assert.NotSame(field.Units[0].Character, field.Units[1].Character);
    }

    [Theory]
    [InlineData("""{"minimum":3,"maximum":2}""","人数")]
    [InlineData("""{"duel":true,"maximum":2}""","单挑")]
    [InlineData("""{"required":["a","a"]}""","重复")]
    [InlineData("""{"bindings":{"a":7},"forbidden":["a"]}""","禁选")]
    [InlineData("""{"bindings":{"a":7,"b":7}}""","重复")]
    [InlineData("""{"bindings":{"a":77}}""","不存在")]
    [InlineData("""{"placements":[{"participant":6,"team":1}]}""","参战项")]
    [InlineData("""{"placements":[{"participant":0,"team":0}]}""","无效")]
    [InlineData("""{"placements":[{"participant":1,"position":{"x":11,"y":3}}]}""","越界")]
    [InlineData("""{"placements":[{"participant":0,"position":{"x":8,"y":1}}]}""","重复占格")]
    [InlineData("""{"excludedPositions":[{"x":8,"y":1}]}""","禁格")]
    public void Deployment_BadDataIdentifiesPackageAndReason(string policy, string reason)
    {
        var error = Assert.Throws<ContentLoadException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase, DeploymentPack(policy)]));
        Assert.Contains("yard", error.Message);
        Assert.Contains(reason, error.Message);
    }

    [Theory]
    [InlineData("duplicateSlot", "出战位")]
    [InlineData("both", "具名人物")]
    [InlineData("neither", "具名人物")]
    public void Deployment_RejectsAmbiguousOrDuplicateSlots(string kind, string reason)
    {
        var replacement = kind switch
        {
            "duplicateSlot" => "\"partyIndex\":2,",
            "both" => "\"partyIndex\":7,\"characterId\":\"ally_warrior\",",
            _ => ""
        };
        var map = DeploymentMap.Replace("\"partyIndex\":7,", replacement);
        var error = Assert.Throws<ContentLoadException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase, DeploymentPack("{}", map)]));
        Assert.Contains(reason, error.Message);
    }

    [Fact]
    public async Task Deployment_EndSessionWhileChoosingCannotRunLateCancellationOrApplyDraft()
    {
        var host = new ModeHost();
        var s = DeploymentSession(host: host, script: DeploymentStory);
        var before = s.State.Party.Members.ToArray();
        var execution = s.StoryService.ExecuteAsync("pass");
        var instance = host.Seen!.Instance!;
        var plan = s.BattleService.GetDeployment(instance);
        s.Execution.End(StoryOutcome.MainMenu);
        Assert.Equal(StoryOutcome.MainMenu, await execution.WaitAsync(TimeSpan.FromSeconds(4)));
        host.Result.SetResult(BattleOutcome.Cancel);
        Assert.NotNull(plan.Problem);
        Assert.Equal(0, s.State.Currency.Silver);
        Assert.False(s.BattleService.InChallenge);
        Assert.Equal(before, s.State.Party.Members);
        Assert.Throws<InvalidOperationException>(() => s.BattleService.GetDeployment(instance));
    }

    [Fact]
    public void Deployment_RejectsOverlapWithRandomSpawnBeforeGeneratingIt()
    {
        var map = DeploymentMap.Replace("\"participants\":", """
            "randomParticipants":[{"team":2,"position":{"x":3,"y":2}}],"participants":
            """);
        Assert.Contains("重复占格", Assert.Throws<ContentLoadException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase, DeploymentPack(Pair,map)])).Message);
    }

    [Fact]
    public void Deployment_RejectsUndeclaredFeatureAndAccidentalCancellationFallthrough()
    {
        var pack = DeploymentPack(Pair) with { EnableDeployment = false };
        Assert.Contains("1.1", Assert.Throws<ContentLoadException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase, pack])).Message);
        var noCancel = DeploymentPack(Pair, script:"# pass\nbattle_entry pair\n- win\n  change_silver(7)");
        Assert.Contains("cancel", Assert.Throws<InvalidOperationException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase, noCancel])).Message);
        var other = CreateSparseAddonDirectory();
        WriteStory(other, "other.story", DeploymentStory);
        var reader = new ModContentInput("other", other, false) { EnableBattleModes = true, EnableStoryFlow = true };
        Assert.Contains("1.1", Assert.Throws<InvalidOperationException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase, DeploymentPack(Pair), reader])).Message);
    }

    [Theory]
    [InlineData("cancel",1)]
    [InlineData("missing",1)]
    [InlineData("win",7)]
    [InlineData("lose",2)]
    public async Task Deployment_CancelOrRefusalDoesNotCountAsLossOrLeaveAClaim(string path, int silver)
    {
        var host = new ModeHost();
        var s = DeploymentSession(host: host, script: DeploymentStory);
        if (path == "missing") s.PartyService.Leave("b");
        var before = s.State.Party.Members.ToArray();
        long revision = s.State.Party.MembershipRevision;
        var task = s.StoryService.ExecuteAsync("pass");
        OrdinaryBattleRequest? request = null;
        if (path == "missing") Assert.Null(host.Seen);
        else
        {
            var instance = host.Seen!.Instance!;
            var plan = s.BattleService.GetDeployment(instance);
            Assert.Null(plan.Validate(["a","b"]));
            request = new OrdinaryBattleRequest("yard_map", ["a","b"]) { Instance = instance };
            if (path != "cancel") s.BattleService.BuildBattleState(request);
            host.Result.SetResult(path == "cancel" ? BattleOutcome.Cancel :
                path == "win" ? BattleOutcome.Win : BattleOutcome.Lose);
        }
        Assert.Equal(StoryOutcome.Completed, await task.WaitAsync(TimeSpan.FromSeconds(4)));
        Assert.Equal(silver, s.State.Currency.Silver);
        Assert.Equal(before, s.State.Party.Members);
        Assert.Equal(revision, s.State.Party.MembershipRevision);
        Assert.Null(s.Execution.Pending);
        Assert.False(s.BattleService.InChallenge);
        if (request != null)
            Assert.Throws<InvalidOperationException>(() => s.BattleService.BuildBattleState(request));
    }
}
