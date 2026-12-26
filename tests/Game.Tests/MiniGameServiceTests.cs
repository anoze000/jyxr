using Game.Application;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Story;

namespace Game.Tests;

public sealed class MiniGameServiceTests
{
    [Fact]
    public async Task LoadingDuringMiniGameDialogueDoesNotGrantRewardsToTheNewState()
    {
        var session = CreateSession(heroShenfa: 30);
        var replacement = CreateSession(heroShenfa: 30).State;
        var host = new LightnessTrainingHost(5) { OnDialogue = () => session.ReplaceState(replacement) };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await session.MiniGameService.RunAsync(host, "qinggong"));
        Assert.Same(replacement, session.State);
        Assert.Empty(replacement.Inventory.Entries);
    }

    [Fact]
    public async Task UnknownMiniGamePublishesErrorToast()
    {
        var session = CreateSession(heroShenfa: 30);
        var toasts = new List<ToastRequestedEvent>();
        using var subscription = session.Events.Subscribe<ToastRequestedEvent>(toasts.Add);

        await session.MiniGameService.RunAsync(new LightnessTrainingHost(0), "unknown");

        var toast = Assert.Single(toasts);
        Assert.Equal("game指令暂未实现", toast.Message);
        Assert.Equal(ToastTone.Error, toast.Tone);
    }

    [Fact]
    public void ToastRequestDefaultsToNormalTone()
    {
        var toast = new ToastRequestedEvent("常规提示");

        Assert.Equal(ToastTone.Normal, toast.Tone);
    }

    [Fact]
    public async Task StoryCommandDispatcher_GameLightnessTrainingScriptArgumentRunsLightnessTraining()
    {
        var session = CreateSession(heroShenfa: 30);
        var host = new LightnessTrainingHost(5);
        var dispatcher = new StoryCommandDispatcher(session, host);

        await dispatcher.ExecuteCommandAsync("minigame", [ExpressionValue.FromString("qinggong")], default);

        Assert.Equal(1, host.RunCount);
        Assert.Contains(session.State.Inventory.Entries.OfType<StackInventoryEntry>(), entry =>
            entry.Definition.Id == "bun" &&
            entry.Quantity == 1);
        Assert.Contains(host.Dialogues, dialogue => dialogue.Text == "这次你撑了 5 秒。");
    }

    [Fact]
    public async Task LightnessTraining_AccumulatesPracticeAndIncreasesShenfaWhenThresholdReached()
    {
        var session = CreateSession(heroShenfa: 30);
        var dispatcher = new StoryCommandDispatcher(session, new LightnessTrainingHost(14));

        await dispatcher.ExecuteCommandAsync("minigame", [ExpressionValue.FromString("qinggong")], default);

        var hero = session.State.Party.GetMember(Party.HeroCharacterId);
        Assert.Equal(30, hero.GetBaseStat(StatType.Shenfa));
        Assert.Equal(28, session.State.MiniGame.GetPracticePoints("lightness_training"));

        dispatcher = new StoryCommandDispatcher(session, new LightnessTrainingHost(1));
        await dispatcher.ExecuteCommandAsync("minigame", [ExpressionValue.FromString("qinggong")], default);

        Assert.Equal(35, hero.GetBaseStat(StatType.Shenfa));
        Assert.Equal(0, session.State.MiniGame.GetPracticePoints("lightness_training"));
    }

    [Fact]
    public async Task LightnessTraining_DoesNotIncreaseShenfaAtMiniGameCap()
    {
        var session = CreateSession(heroShenfa: 70);
        var dispatcher = new StoryCommandDispatcher(session, new LightnessTrainingHost(30));

        await dispatcher.ExecuteCommandAsync("minigame", [ExpressionValue.FromString("qinggong")], default);

        var hero = session.State.Party.GetMember(Party.HeroCharacterId);
        Assert.Equal(70, hero.GetBaseStat(StatType.Shenfa));
        Assert.Equal(0, session.State.MiniGame.GetPracticePoints("lightness_training"));
    }

    [Fact]
    public async Task LightnessTraining_ClampsShenfaIncreaseAtMiniGameCap()
    {
        var session = CreateSession(heroShenfa: 68);
        var dispatcher = new StoryCommandDispatcher(session, new LightnessTrainingHost(34));

        await dispatcher.ExecuteCommandAsync("minigame", [ExpressionValue.FromString("qinggong")], default);

        var hero = session.State.Party.GetMember(Party.HeroCharacterId);
        Assert.Equal(70, hero.GetBaseStat(StatType.Shenfa));
        Assert.Equal(0, session.State.MiniGame.GetPracticePoints("lightness_training"));
    }

    [Fact]
    public async Task LightnessTraining_SkipsClaimedUniqueRewards()
    {
        var session = CreateSession(heroShenfa: 80);
        foreach (var itemId in new[] { "book-a", "book-b" })
        {
            session.State.MiniGame.MarkUniqueRewardClaimed(itemId);
        }

        for (var index = 0; index < 20; index += 1)
        {
            var dispatcher = new StoryCommandDispatcher(session, new LightnessTrainingHost(23));
            await dispatcher.ExecuteCommandAsync("minigame", [ExpressionValue.FromString("qinggong")], default);
        }

        Assert.DoesNotContain(session.State.Inventory.Entries.OfType<StackInventoryEntry>(), entry =>
            entry.Definition.Id is "book-a" or "book-b");
    }

    [Fact]
    public async Task StoryCommandDispatcher_GameStrengthTrainingScriptArgumentRunsStrengthTraining()
    {
        var session = CreateSession(heroShenfa: 30, heroBili: 20);
        var host = new LightnessTrainingHost(0)
        {
            StrengthScore = 6,
            StrengthItemCounts = new Dictionary<string, int>
            {
                ["tea"] = 2,
                ["pin"] = 1,
            },
        };
        var dispatcher = new StoryCommandDispatcher(session, host);

        await dispatcher.ExecuteCommandAsync("minigame", [ExpressionValue.FromString("dianxue")], default);

        Assert.Equal(1, host.StrengthRunCount);
        Assert.Contains("tea", host.StrengthItemCandidates);
        Assert.Contains(session.State.Inventory.Entries.OfType<StackInventoryEntry>(), entry =>
            entry.Definition.Id == "tea" &&
            entry.Quantity == 2);
        Assert.Contains(session.State.Inventory.Entries.OfType<StackInventoryEntry>(), entry =>
            entry.Definition.Id == "pin" &&
            entry.Quantity == 1);
        Assert.True(session.State.MiniGame.IsUniqueRewardClaimed("pin"));
    }

    [Fact]
    public async Task StrengthTraining_AccumulatesPracticeAndIncreasesBiliWhenThresholdReached()
    {
        var session = CreateSession(heroShenfa: 30, heroBili: 10);
        var dispatcher = new StoryCommandDispatcher(session, new LightnessTrainingHost(0) { StrengthScore = 9 });

        await dispatcher.ExecuteCommandAsync("minigame", [ExpressionValue.FromString("dianxue")], default);

        var hero = session.State.Party.GetMember(Party.HeroCharacterId);
        Assert.Equal(10, hero.GetBaseStat(StatType.Bili));
        Assert.Equal(9, session.State.MiniGame.GetPracticePoints("strength_training"));

        dispatcher = new StoryCommandDispatcher(session, new LightnessTrainingHost(0) { StrengthScore = 1 });
        await dispatcher.ExecuteCommandAsync("minigame", [ExpressionValue.FromString("dianxue")], default);

        Assert.Equal(15, hero.GetBaseStat(StatType.Bili));
        Assert.Equal(0, session.State.MiniGame.GetPracticePoints("strength_training"));
    }

    [Fact]
    public async Task StrengthTraining_PreservesNegativePracticeFromPenaltyScore()
    {
        var session = CreateSession(heroShenfa: 30, heroBili: 20);
        var dispatcher = new StoryCommandDispatcher(session, new LightnessTrainingHost(0) { StrengthScore = -2 });

        await dispatcher.ExecuteCommandAsync("minigame", [ExpressionValue.FromString("dianxue")], default);

        Assert.Equal(-2, session.State.MiniGame.GetPracticePoints("strength_training"));
    }

    [Fact]
    public async Task StrengthTraining_DoesNotIncreaseBiliAtMiniGameCap()
    {
        var session = CreateSession(heroShenfa: 30, heroBili: 70);
        session.State.MiniGame.SetPracticePoints("strength_training", 12);
        var dispatcher = new StoryCommandDispatcher(session, new LightnessTrainingHost(0) { StrengthScore = 30 });

        await dispatcher.ExecuteCommandAsync("minigame", [ExpressionValue.FromString("dianxue")], default);

        var hero = session.State.Party.GetMember(Party.HeroCharacterId);
        Assert.Equal(70, hero.GetBaseStat(StatType.Bili));
        Assert.Equal(0, session.State.MiniGame.GetPracticePoints("strength_training"));
    }

    [Fact]
    public async Task StrengthTraining_ClampsBiliIncreaseAtMiniGameCap()
    {
        var session = CreateSession(heroShenfa: 30, heroBili: 68);
        var dispatcher = new StoryCommandDispatcher(session, new LightnessTrainingHost(0) { StrengthScore = 68 });

        await dispatcher.ExecuteCommandAsync("minigame", [ExpressionValue.FromString("dianxue")], default);

        var hero = session.State.Party.GetMember(Party.HeroCharacterId);
        Assert.Equal(70, hero.GetBaseStat(StatType.Bili));
        Assert.Equal(0, session.State.MiniGame.GetPracticePoints("strength_training"));
    }

    [Fact]
    public async Task StrengthTraining_SkipsClaimedUniqueItemCandidates()
    {
        var session = CreateSession(heroShenfa: 30, heroBili: 20);
        session.State.MiniGame.MarkUniqueRewardClaimed("pin");
        session.State.MiniGame.MarkUniqueRewardClaimed("belt");
        session.State.MiniGame.MarkUniqueRewardClaimed("ring");
        session.State.MiniGame.MarkUniqueRewardClaimed("coat");
        var host = new LightnessTrainingHost(0);
        var dispatcher = new StoryCommandDispatcher(session, host);

        await dispatcher.ExecuteCommandAsync("minigame", [ExpressionValue.FromString("dianxue")], default);

        Assert.DoesNotContain("pin", host.StrengthItemCandidates);
        Assert.DoesNotContain("belt", host.StrengthItemCandidates);
        Assert.DoesNotContain("ring", host.StrengthItemCandidates);
        Assert.DoesNotContain("coat", host.StrengthItemCandidates);
        Assert.Contains("tea", host.StrengthItemCandidates);
    }

    private static GameSession CreateSession(int heroShenfa)
        => CreateSession(heroShenfa, heroBili: 30);

    private static GameSession CreateSession(int heroShenfa, int heroBili)
    {
        var heroDefinition = TestContentFactory.CreateCharacterDefinition(
            Party.HeroCharacterId,
            new Dictionary<StatType, int>
            {
                [StatType.Shenfa] = heroShenfa,
                [StatType.Bili] = heroBili,
            });
        var hero = TestContentFactory.CreateCharacterInstance(Party.HeroCharacterId, heroDefinition);
        var party = new Party();
        party.AddMember(hero);
        var state = new GameState();
        state.SetParty(party);
        var config = new GameConfig
        {
            MiniGameMaxAttribute = 70,
            UniqueTrainingRewardIds = ["pin", "belt", "ring", "coat", "book-a", "book-b"],
            StrengthTrainingItemIds = ["tea", "pin", "belt", "ring", "coat"],
            LightnessTrainingRewards =
            [
                new(5, 9, ["bun"], "初试过关。"),
                new(10, 22, ["tea", "belt"], "步子很稳。"),
                new(23, null, ["tea", "book-a", "book-b"], "好身手！"),
            ],
        };
        var items = config.LightnessTrainingRewards.SelectMany(tier => tier.ItemIds)
            .Concat(config.StrengthTrainingItemIds)
            .Distinct(StringComparer.Ordinal)
            .Select(static id => new NormalItemDefinition
            {
                Id = id,
                Name = id,
                Type = ItemType.Consumable,
                ConsumeOnUse = true,
            })
            .ToArray();
        var repository = TestContentFactory.CreateRepository(characters: [heroDefinition], items: items);
        return new GameSession(state, repository, config: config);
    }

    private sealed class LightnessTrainingHost : IRuntimeHost, IMiniGameRuntimeHost
    {
        private readonly int _survivedSeconds;

        public LightnessTrainingHost(int survivedSeconds)
        {
            _survivedSeconds = survivedSeconds;
        }

        public int RunCount { get; private set; }

        public int StrengthRunCount { get; private set; }

        public int StrengthScore { get; init; }

        public IReadOnlyDictionary<string, int> StrengthItemCounts { get; init; } =
            new Dictionary<string, int>();

        public IReadOnlyList<string> StrengthItemCandidates { get; private set; } = [];

        public List<DialogueContext> Dialogues { get; } = [];
        public Action? OnDialogue { get; init; }

        public ValueTask<int> RunLightnessTrainingAsync(CancellationToken cancellationToken)
        {
            RunCount++;
            return ValueTask.FromResult(_survivedSeconds);
        }

        public ValueTask<(int Score, IReadOnlyDictionary<string, int> ItemCounts)> RunStrengthTrainingAsync(
            IReadOnlyList<string> itemIds,
            CancellationToken cancellationToken)
        {
            StrengthRunCount++;
            StrengthItemCandidates = itemIds.ToArray();
            return ValueTask.FromResult((StrengthScore, StrengthItemCounts));
        }

        public ValueTask DialogueAsync(DialogueContext dialogue, CancellationToken cancellationToken)
        {
            Dialogues.Add(dialogue);
            OnDialogue?.Invoke();
            return ValueTask.CompletedTask;
        }

        public ValueTask<ExpressionValue> GetVariableAsync(string name, CancellationToken cancellationToken) =>
            ValueTask.FromException<ExpressionValue>(new InvalidOperationException($"Unknown variable '{name}'."));

        public ValueTask<bool> EvaluatePredicateAsync(
            string name,
            IReadOnlyList<ExpressionValue> args,
            CancellationToken cancellationToken) =>
            ValueTask.FromException<bool>(new InvalidOperationException($"Unknown predicate '{name}'."));

        public ValueTask<StoryCommandResult> ExecuteCommandAsync(
            string name,
            IReadOnlyList<ExpressionValue> args,
            CancellationToken cancellationToken) =>
            ValueTask.FromException<StoryCommandResult>(new InvalidOperationException($"Host command '{name}' should not be invoked."));

        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken cancellationToken) =>
            ValueTask.FromException<int>(new InvalidOperationException("Choice UI should not be invoked."));

        public ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken cancellationToken) =>
            ValueTask.FromException<BattleOutcome>(new InvalidOperationException("Battle resolution should not be invoked."));
    }
}
