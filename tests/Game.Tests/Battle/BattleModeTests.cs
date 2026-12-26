using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Model;
using Game.Core.Story;
using Game.Expressions;
using BattleOutcome = Game.Core.Story.BattleOutcome;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string ModeBindings = """
        {
          "modes":[
            {"id":"trial","extends":"common","parameters":{"difficulty":"hard","experienceMultiplier":2}},
            {"id":"common","parameters":{"roundScaling":false,"initialFields":{"yard:score":3}}},
            {"id":"arena","extends":"common","parameters":{"roundScaling":true,"difficulty":"crazy"}}
          ],
          "entries":[
            {"id":"six","mode":"trial","battle":"yard_map","option":"sixth","parameters":{"initialFields":{"yard:score":6}}},
            {"id":"five","mode":"trial","battle":"yard_map","option":"fifth"},
            {"id":"duel","mode":"arena","battle":"yard_map","parameters":{"experienceMultiplier":0}},
            {"id":"missingTeam","mode":"trial","battle":"sample_battle"}
          ]
        }
        """;

    private static ModContentInput ModePack(string bindings = ModeBindings, string? script = null)
    {
        var dir = CreateSparseAddonDirectory();
        File.WriteAllText(Path.Combine(dir, "data", "battle-modes.json"), bindings);
        File.WriteAllText(Path.Combine(dir, "data", "battles.json"), """
            [{"id":"yard_map","name":"Yard","background":"battle_bg/sample_map",
              "participants":[{"team":1,"partyIndex":0,"position":{"x":1,"y":1}},
                              {"team":2,"characterId":"enemy_brute","position":{"x":7,"y":1}}]}]
            """);
        if (script != null) WriteStory(dir, "yard.story", script);
        return new("yard", dir, false)
        {
            EnableBattleModes = true, EnableStoryFlow = true,
            BattleFields = new Dictionary<string, BattleStateField>
            {
                ["yard:score"] = new("battle", "int", true),
                ["yard:readonly"] = new("battle", "int", false),
                ["yard:action"] = new("action", "int", true)
            }
        };
    }

    private static GameSession ModeSession(IRuntimeHost? host = null, string? script = null)
    {
        var repo = new JsonContentLoader().LoadFromMods([TableBase, ModePack(script: script)]);
        var game = CreateContext(CreateTempProjectDataRoot(), "yard", ModType.Game);
        var zero = JsonSerializer.SerializeToElement(0);
        var pack = game with { Manifest = game.Manifest with
        {
            Capabilities = [new("battle.modes","1.0"),new("story.flow","1.0"),new("state.scoped","1.0"),
                new("rules.windows","1.1")],
            States = [new("score","battle","int",zero,"rule"), new("total","challenge","int",zero,"rule")]
        }};
        var caps = new ModLoadout(pack, []).Capabilities;
        var config = new GameConfig
        {
            EnemyRandomTalentIds = [], EnemyRandomTalentCrazy1Ids = [],
            EnemyRandomTalentCrazy2Ids = [], EnemyRandomTalentCrazy3Ids = [],
            OrdinaryBattleDropChance = 0, BattleGoldDropChance = 0
        };
        var session = host == null ? new GameSession(new GameState(), repo, config: config, capabilities: caps)
            : new GameSession(new GameState(), repo, host, config: config, capabilities: caps);
        session.PartyService.Join("a", "ally_warrior");
        return session;
    }

    private static OrdinaryBattleRequest StageRequest(BattleStage stage) =>
        new(stage.Instance.Entry.BattleId, ["a"]) { Instance = stage.Instance };

    [Theory]
    [InlineData("six", "trial", "sixth", 6, GameDifficulty.Hard, false, 2)]
    [InlineData("five", "trial", "fifth", 3, GameDifficulty.Hard, false, 2)]
    [InlineData("duel", "arena", "duel", 3, GameDifficulty.Crazy, true, 0)]
    public void Mode_SharedBattleUsesOnlyExplicitEntry(string entry, string mode, string option,
        int score, GameDifficulty difficulty, bool scale, int factor)
    {
        var s = ModeSession();
        var service = s.BattleService;
        var plain = new OrdinaryBattleRequest("yard_map", ["a"]);
        var original = s.ContentRepository.GetBattle("yard_map");
        var before = service.BuildBattleState(plain);
        Assert.Null(before.RuleSettings.Instance);
        int baseXp = service.PreviewVictorySettlement(before, plain).ExperiencePerMember;
        Assert.True(baseXp > 0);
        using (var run = service.BeginChallenge(entry))
        {
            using var stage = run.OpenStage();
            var request = StageRequest(stage);
            var state = service.BuildBattleState(request);
            var instance = state.RuleSettings.Instance!;
            Assert.Same(stage.Instance, instance);
            Assert.Equal((run.Id, 1, entry, mode, option), (instance.ChallengeId, instance.Stage,
                instance.Entry.Id, instance.Entry.ModeId, instance.Entry.OptionId));
            Assert.Equal((difficulty, scale), (state.RuleSettings.Difficulty, state.RuleSettings.EnableRoundEnemyAttackDefenceScaling));
            Assert.Equal(score, s.ModState.Read("yard:score").Number);
            Assert.Equal(baseXp * factor, service.PreviewVictorySettlement(state, request).ExperiencePerMember);
            Assert.Throws<InvalidOperationException>(() => service.PreviewVictorySettlement(state, plain));
            Assert.Throws<InvalidOperationException>(() => service.PreviewVictorySettlement(before, request));
            Assert.Throws<InvalidOperationException>(() => service.BuildBattleState(request));
            Assert.Throws<InvalidOperationException>(() => service.BuildBattleState(plain));
            Assert.False(s.Execution.CanSave);
        }
        Assert.True(s.Execution.CanSave);
        var after = service.BuildBattleState(plain);
        Assert.Equal(before.RuleSettings, after.RuleSettings);
        Assert.Same(original, s.ContentRepository.GetBattle("yard_map"));
        Assert.Equal(1, original.ExperienceMultiplier);
        Assert.Equal(baseXp, service.PreviewVictorySettlement(after, plain).ExperiencePerMember);
        Assert.Throws<InvalidOperationException>(() => s.ModState.Read("yard:score"));
    }

    [Fact]
    public void Mode_RoundSettingControlsNpcResourcesWithoutChangingWorldRound()
    {
        var s = ModeSession();
        var plain = new OrdinaryBattleRequest("yard_map", ["a"]);
        var first = s.BattleService.BuildBattleState(plain).Units.Single(u => u.Team == 2);
        s.State.Adventure.SetRound(5);
        var scaled = s.BattleService.BuildBattleState(plain).Units.Single(u => u.Team == 2);
        Assert.True(scaled.MaxHp > first.MaxHp);
        using (var run = s.BattleService.BeginChallenge("six"))
        {
            using var stage = run.OpenStage();
            var field = s.BattleService.BuildBattleState(StageRequest(stage));
            var npc = field.Units.Single(u => u.Team == 2);
            Assert.False(field.RuleSettings.EnableRoundEnemyAttackDefenceScaling);
            Assert.Equal((first.MaxHp, first.MaxMp), (npc.MaxHp, npc.MaxMp));
            Assert.Equal(first.Character.ExternalSkills.Select(x => x.Level), npc.Character.ExternalSkills.Select(x => x.Level));
        }
        Assert.Equal(5, s.State.Adventure.Round);
        Assert.Equal(GameDifficulty.Normal, s.State.Adventure.Difficulty);
        Assert.Equal(scaled.MaxHp, s.BattleService.BuildBattleState(plain).Units.Single(u => u.Team == 2).MaxHp);
    }

    [Fact]
    public void Mode_StageAndChallengeWindowsExpireSeparately()
    {
        var s = ModeSession();
        var service = s.BattleService;
        using var run = service.BeginChallenge("six");
        var first = run.OpenStage();
        var lease = Assert.IsAssignableFrom<IBattleEventWindows>(s.ModState.BattleWindows);
        var old = StageRequest(first);
        var state = service.BuildBattleState(old);
        s.ModState.SetRule("yard:score", ExpressionValue.FromNumber(88));
        s.ModState.SetRule("yard:total", ExpressionValue.FromNumber(9));
        Assert.Throws<InvalidOperationException>(() => run.OpenStage());
        Assert.Throws<InvalidOperationException>(() => service.BeginChallenge("duel"));
        first.Dispose();
        Assert.False(lease.IsCurrent);
        Assert.Throws<InvalidOperationException>(() => s.ModState.Read("yard:score"));
        using var second = run.OpenStage();
        first.Dispose();
        Assert.Equal(6, s.ModState.Read("yard:score").Number);
        Assert.Equal(9, s.ModState.Read("yard:total").Number);
        Assert.Equal((run.Id, 2, "sixth"), (second.Instance.ChallengeId, second.Instance.Stage, second.Instance.Entry.OptionId));
        Assert.Throws<InvalidOperationException>(() => service.BuildBattleState(old));
        Assert.Throws<InvalidOperationException>(() => service.ApplyPlayerBattleCarryover(state));
        Assert.Throws<InvalidOperationException>(() => service.RecordDefeatedEnemies(state));
        var request = StageRequest(second);
        Assert.Throws<InvalidOperationException>(() => service.BuildBattleState(request with { BattleId = "sample_battle" }));
        Assert.Throws<InvalidOperationException>(() => service.BuildBattleState(request with { Instance = second.Instance with { } }));
        service.BuildBattleState(request);
        run.Dispose();
        Assert.Throws<InvalidOperationException>(() => s.ModState.Read("yard:total"));
        Assert.Throws<ObjectDisposedException>(() => run.OpenStage());
        using var next = service.BeginChallenge("five");
        using var stage = next.OpenStage();
        run.Dispose();
        Assert.NotEqual(run.Id, next.Id);
        Assert.Equal(1, stage.Instance.Stage);
        Assert.Equal(0, s.ModState.Read("yard:total").Number);
        Assert.Equal(3, s.ModState.Read("yard:score").Number);
        service.BuildBattleState(StageRequest(stage));
    }

    [Theory]
    [InlineData("replace")]
    [InlineData("retire")]
    [InlineData("end")]
    public void Mode_InvalidationClosesEvenWhenOldCallerIsAlive(string kind)
    {
        var s = ModeSession();
        using var run = s.BattleService.BeginChallenge("six");
        using var stage = run.OpenStage();
        var request = StageRequest(stage);
        if (kind == "replace") s.ReplaceState(new GameState());
        if (kind == "end") s.Execution.End(StoryOutcome.MainMenu);
        if (kind == "retire") s.Retire();
        Assert.False(s.BattleService.InChallenge);
        Assert.Null(s.ModState.BattleWindows);
        Assert.Null(run.CurrentStage);
        Assert.Throws<InvalidOperationException>(() => s.BattleService.BuildBattleState(request));
        Assert.Throws<ObjectDisposedException>(() => run.OpenStage());
    }

    [Fact]
    public void Mode_BadDeploymentClosesWindowAndRejectsRebuild()
    {
        var s = ModeSession();
        using var run = s.BattleService.BeginChallenge("missingTeam");
        var stage = run.OpenStage();
        Assert.Throws<ArgumentException>(() => s.BattleService.BuildBattleState(StageRequest(stage)));
        Assert.Null(run.CurrentStage);
        Assert.Null(s.ModState.BattleWindows);
        Assert.Throws<InvalidOperationException>(() => s.BattleService.BuildBattleState(StageRequest(stage)));
    }

    private sealed class ModeHost : IRuntimeHost
    {
        public BattleContext? Seen { get; private set; }
        internal TaskCompletionSource<BattleOutcome> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext context, CancellationToken token)
        {
            Seen = context;
            return new(Result.Task);
        }
        public ValueTask DialogueAsync(DialogueContext dialogue, CancellationToken token) => ValueTask.CompletedTask;
        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken token) => new(0);
    }

    [Theory]
    [InlineData("battle_entry six", BattleOutcome.Win, 7)]
    [InlineData("battle_entry five", BattleOutcome.Lose, 2)]
    [InlineData("battle_entry duel", BattleOutcome.Timeout, 3)]
    [InlineData("battle yard_map", BattleOutcome.Win, 7)]
    public async Task Mode_DslPassesOriginThroughSelectionAndReturnsOnce(string command, BattleOutcome outcome, int silver)
    {
        var host = new ModeHost();
        var s = ModeSession(host, $"""
            # ford
            {command}
            - win
              change_silver(7)
            - lose
              change_silver(2)
            - timeout
              change_silver(3)
            """);
        var execution = s.StoryService.ExecuteAsync("ford");
        var seen = Assert.IsType<BattleContext>(host.Seen);
        Assert.Equal("yard_map", seen.BattleId);
        Assert.Equal(command.Split(' ')[1], s.Execution.Pending!.Target);
        Assert.Equal(command.StartsWith("battle_entry"), s.BattleService.InChallenge);
        var request = new OrdinaryBattleRequest(seen.BattleId, ["a"]) { Instance = seen.Instance };
        var state = s.BattleService.BuildBattleState(request);
        Assert.Equal(seen.EntryId, state.RuleSettings.Instance?.Entry.Id);
        host.Result.SetResult(outcome);
        Assert.Equal(StoryOutcome.Completed, await execution);
        Assert.Equal(silver, s.State.Currency.Silver);
        Assert.False(s.BattleService.InChallenge);
        Assert.Null(s.ModState.BattleWindows);
        if (seen.Instance != null) Assert.Throws<InvalidOperationException>(() => s.BattleService.BuildBattleState(request));
    }

    [Fact]
    public async Task Mode_TerminalWhileChoosingIgnoresLateWin()
    {
        var host = new ModeHost();
        var s = ModeSession(host, "# ford\nbattle_entry six\n- win\n  change_silver(9)");
        var task = s.StoryService.ExecuteAsync("ford");
        Assert.True(s.BattleService.InChallenge);
        s.Execution.End(StoryOutcome.MainMenu);
        Assert.Equal(StoryOutcome.MainMenu, await task.WaitAsync(TimeSpan.FromSeconds(3)));
        host.Result.SetResult(BattleOutcome.Win);
        Assert.Equal(0, s.State.Currency.Silver);
        Assert.Null(s.ModState.BattleWindows);
        Assert.False(s.BattleService.InChallenge);
    }

    [Theory]
    [InlineData("mode")]
    [InlineData("optional")]
    [InlineData("flow")]
    [InlineData("reference")]
    public void Mode_ScriptCannotBorrowOtherPackagePermission(string bad)
    {
        var definitions = ModePack();
        var other = CreateSparseAddonDirectory();
        var manifest = CreateContext(CreateTempProjectDataRoot(), "other", ModType.Game).Manifest with
            { Capabilities = bad == "mode" ? [] : [new("battle.modes", "1.0", bad == "optional")] };
        WriteStory(other,"other.story",bad == "reference" ? "# wrong\nbattle_entry absent" : "# wrong\nbattle_entry six");
        var script = new ModContentInput("other", other, false)
            { EnableBattleModes = ModCapabilities.RequestsBattleModes(manifest), EnableStoryFlow = bad != "flow" };
        var error = Assert.Throws<InvalidOperationException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase, definitions, script]));
        Assert.Contains(bad == "reference" ? "absent" : "battle.modes", error.Message);
    }

    [Theory]
    [InlineData("id\":\"common\"", "id\":\"common\",\"extends\":\"trial\"", "循环")]
    [InlineData("extends\":\"common", "extends\":\"absent", "父模式")]
    [InlineData("mode\":\"trial", "mode\":\"absent", "未知模式")]
    [InlineData("yard_map", "other_map", "未知战场")]
    [InlineData("duel", "five", "重复入口")]
    [InlineData("arena", "common", "重复模式")]
    [InlineData("hard", "invalid", "难度")]
    [InlineData("Multiplier\":2", "Multiplier\":-2", "经验倍率")]
    [InlineData("yard:score", "other:score", "本包")]
    [InlineData("yard:score", "yard:readonly", "可写")]
    [InlineData("yard:score", "yard:action", "战斗域")]
    [InlineData("score\":6", "score\":6.5", "int")]
    [InlineData("roundScaling", "unknown", "unknown")]
    public void Mode_BindingErrorsIdentifyOwner(string from, string to, string message)
    {
        var input = ModePack(ModeBindings.Replace(from, to));
        var error = Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods([TableBase, input]));
        Assert.Contains("yard", error.Message);
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void Mode_DuplicateEntryAndUndeclaredDefinitionRejectedBeforeActivation()
    {
        var input = ModePack();
        var second = CreateSparseAddonDirectory();
        File.WriteAllText(Path.Combine(second,"data","battle-modes.json"),
            """{"entries":[{"id":"six","mode":"common","battle":"yard_map"}]}""");
        var writer = new ModContentInput("other",second,false);
        var loader = new JsonContentLoader();
        Assert.Contains("battle.modes", Assert.Throws<ContentLoadException>(() =>
            loader.LoadFromMods([TableBase, input, writer])).Message);
        var error = Assert.Throws<ContentLoadException>(() =>
            loader.LoadFromMods([TableBase, input, writer with { EnableBattleModes = true }]));
        Assert.Contains("other", error.Message);
        Assert.Contains("yard", error.Message);
    }
}
