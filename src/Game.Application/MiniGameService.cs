using Game.Core.Definitions;
using Game.Core.Model.Character;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

public sealed class MiniGameService
{
    private const string LightnessTrainingScriptId = "qinggong";
    private const string StrengthTrainingScriptId = "dianxue";
    private const string LevelUpTrainingScriptId = "levelup";
    private const string LightnessTrainingPracticeKey = "lightness_training";
    private const string StrengthTrainingPracticeKey = "strength_training";
    private const string HeroSpeaker = "主角";
    private const string LevelUpEffectId = "音效.升级";
    private const string DarkShadowStoryId = "mainStory_黑暗的阴影1";
    private const string MysteriousSwordsmanStoryId = "mainStory_神秘剑客1";
    private const string EmergencyStoryId = "mainStory_紧急1";
    private const int LightnessTrainingStatIncrease = 5;
    private const int LightnessTrainingPracticeMultiplier = 2;
    private const int StrengthTrainingStatIncrease = 5;
    private const int LevelUpTrainingInitialThreshold = 12;
    private const int LevelUpTrainingDarkShadowThreshold = 18;
    private const int LevelUpTrainingMysteriousSwordsmanThreshold = 22;
    private const int LevelUpTrainingEmergencyThreshold = 25;

    private readonly GameSession _session;

    public MiniGameService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    private GameState State => _session.State;
    private GameConfig Config => _session.Config;

    public async ValueTask<StoryCommandResult> RunAsync(
        IRuntimeHost host,
        string gameId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        cancellationToken.ThrowIfCancellationRequested();

        return gameId.Trim() switch
        {
            LightnessTrainingScriptId => await RunLightnessTrainingAsync(host, cancellationToken),
            StrengthTrainingScriptId => await RunStrengthTrainingAsync(host, cancellationToken),
            LevelUpTrainingScriptId => await RunLevelUpTrainingAsync(host, cancellationToken),
            _ => ReportUnknownMiniGame(),
        };
    }

    internal async ValueTask TrainAsync(IRuntimeHost host, TrainingGrowth policy, CancellationToken cancellationToken)
    {
        using var request = _session.Execution.BeginRequest("train_growth", cancellationToken);
        var training = new Training(policy, Recipient(policy));
        if (policy.Exercise == LightnessTrainingScriptId)
            await RunLightnessTrainingAsync(host, request.Token, training);
        else
            await RunStrengthTrainingAsync(host, request.Token, training);
        if (!request.Complete("trained")) throw new OperationCanceledException("训练请求已失效。");
    }

    private sealed record Training(TrainingGrowth Policy, CharacterInstance Recipient);
    internal async ValueTask<int> LightnessForStoryAsync(IRuntimeHost host, TrainingGrowth policy,
        CancellationToken cancellationToken)
    {
        if (host is not IMiniGameRuntimeHost trainer)
            throw new InvalidOperationException("轻功训练需要相应小游戏宿主。");
        using var request = _session.Execution.BeginRequest("train_lightness", cancellationToken);
        var training = new Training(policy, Recipient(policy));
        int seconds = Math.Max(0, await request.WaitAsync(trainer.RunLightnessTrainingAsync(request.Token)));
        if (!request.IsCurrent) throw new OperationCanceledException("训练请求已失效。");
        await ResolveGrowthAsync(host, training, true, seconds, request.Token);
        if (!request.Complete("trained")) throw new OperationCanceledException("训练请求已失效。");
        return seconds;
    }

    private CharacterInstance Recipient(TrainingGrowth policy) => policy.Leader
        ? State.Party.Members.FirstOrDefault() ?? throw new InvalidOperationException("训练缺少队首。")
        : State.Party.GetMember(Party.HeroCharacterId);

    private void CheckRecipient(Training? training)
    {
        if (training is not null && !ReferenceEquals(training.Recipient, Recipient(training.Policy)))
            throw new OperationCanceledException("训练受益人已变更。");
    }

    private async ValueTask<StoryCommandResult> RunLightnessTrainingAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken, Training? training = null)
    {
        if (host is not IMiniGameRuntimeHost miniGameHost)
        {
            throw new InvalidOperationException("Lightness training requires a mini-game runtime host.");
        }

        var state = State;
        var survivedSeconds = Math.Max(0, await miniGameHost.RunLightnessTrainingAsync(cancellationToken));
        EnsureActive(state, cancellationToken);
        CheckRecipient(training);
        await ResolveLightnessTrainingAsync(host, survivedSeconds, cancellationToken, training);
        return StoryCommandResult.None;
    }

    private async ValueTask ResolveLightnessTrainingAsync(
        IRuntimeHost host,
        int survivedSeconds,
        CancellationToken cancellationToken, Training? training = null)
    {
        await SayAsync(host, Config.LightnessTrainer, _session.Display.Ui("training.held", survivedSeconds), cancellationToken);

        var reward = ResolveLightnessTrainingReward(survivedSeconds);
        if (reward is not null)
        {
            var dialogue = _session.Display.Read(reward.Tier, "dialogue", reward.Tier.Dialogue);
            await SayAsync(host, Config.LightnessTrainer, dialogue, cancellationToken);
            CheckRecipient(training);
            _session.InventoryService.AddItem(reward.ItemId);
            await SayAsync(host, HeroSpeaker, _session.Display.Ui("training.received", RewardName(reward.ItemId), 1), cancellationToken);
            if (Config.UniqueTrainingRewardIds.Contains(reward.ItemId))
            {
                State.MiniGame.MarkUniqueRewardClaimed(reward.ItemId);
            }
        }

        await ResolveGrowthAsync(host, training, true, survivedSeconds, cancellationToken);
    }

    private async ValueTask<StoryCommandResult> RunStrengthTrainingAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken, Training? training = null)
    {
        if (host is not IMiniGameRuntimeHost miniGameHost)
        {
            throw new InvalidOperationException("Strength training requires a mini-game runtime host.");
        }

        var state = State;
        var availableItemIds = ResolveStrengthTrainingItemCandidates();
        var (score, itemCounts) = await miniGameHost.RunStrengthTrainingAsync(availableItemIds, cancellationToken);
        EnsureActive(state, cancellationToken);
        CheckRecipient(training);
        await ResolveStrengthTrainingAsync(host, score, itemCounts, cancellationToken, training);
        return StoryCommandResult.None;
    }

    private async ValueTask<StoryCommandResult> RunLevelUpTrainingAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken)
    {
        var threshold = ResolveLevelUpTrainingThreshold();
        foreach (var character in State.Party.Members)
        {
            if (character.Level < threshold)
            {
                _session.CharacterService.LevelUp(character.Id);
            }
        }

        await host.PlayEffectAsync(LevelUpEffectId, cancellationToken);
        return StoryCommandResult.None;
    }

    private int ResolveLevelUpTrainingThreshold()
    {
        var threshold = LevelUpTrainingInitialThreshold;
        if (State.Story.IsStoryCompleted(DarkShadowStoryId))
        {
            threshold = LevelUpTrainingDarkShadowThreshold;
        }

        if (State.Story.IsStoryCompleted(MysteriousSwordsmanStoryId))
        {
            threshold = LevelUpTrainingMysteriousSwordsmanThreshold;
        }

        if (State.Story.IsStoryCompleted(EmergencyStoryId))
        {
            threshold = LevelUpTrainingEmergencyThreshold;
        }

        return threshold;
    }

    private string[] ResolveStrengthTrainingItemCandidates()
    {
        var itemIds = Config.StrengthTrainingItemIds
            .Where(itemId => !Config.UniqueTrainingRewardIds.Contains(itemId) || !State.MiniGame.IsUniqueRewardClaimed(itemId))
            .ToArray();
        foreach (var itemId in itemIds)
        {
            _session.ContentRepository.GetItem(itemId);
        }

        if (itemIds.Length == 0)
        {
            throw new InvalidOperationException("Strength training has no available item candidates.");
        }

        return itemIds;
    }

    private async ValueTask ResolveStrengthTrainingAsync(
        IRuntimeHost host,
        int score,
        IReadOnlyDictionary<string, int> itemCounts,
        CancellationToken cancellationToken, Training? training = null)
    {
        ArgumentNullException.ThrowIfNull(itemCounts);

        foreach (var (itemId, quantity) in itemCounts.OrderBy(static item => item.Key, StringComparer.Ordinal))
        {
            if (quantity <= 0)
            {
                continue;
            }

            CheckRecipient(training);
            _session.InventoryService.AddItem(itemId, quantity);
            await SayAsync(host, Config.StrengthTrainer, _session.Display.Ui("training.received", RewardName(itemId), quantity), cancellationToken);
            if (Config.UniqueTrainingRewardIds.Contains(itemId))
            {
                State.MiniGame.MarkUniqueRewardClaimed(itemId);
            }
        }

        await ResolveGrowthAsync(host, training, false, score, cancellationToken);
    }

    private LightnessTrainingReward? ResolveLightnessTrainingReward(int survivedSeconds)
    {
        var tier = Config.LightnessTrainingRewards.FirstOrDefault(tier => tier.Contains(survivedSeconds));
        if (tier is null)
        {
            return null;
        }

        var candidates = tier.ItemIds
            .Where(itemId => !Config.UniqueTrainingRewardIds.Contains(itemId) || !State.MiniGame.IsUniqueRewardClaimed(itemId))
            .ToArray();
        if (candidates.Length == 0)
        {
            return null;
        }

        return new LightnessTrainingReward(tier, candidates[_session.RandomService.NextInt(0, candidates.Length)]);
    }

    private async ValueTask ResolveGrowthAsync(IRuntimeHost host, Training? training, bool lightness,
        int amount, CancellationToken cancellationToken)
    {
        CheckRecipient(training);
        var actor = training?.Recipient ?? State.Party.GetMember(Party.HeroCharacterId);
        var stat = lightness ? StatType.Shenfa : StatType.Bili;
        var key = lightness ? LightnessTrainingPracticeKey : StrengthTrainingPracticeKey;
        var current = actor.GetBaseStat(stat);
        var cap = Config.MiniGameMaxAttribute;
        var old = State.MiniGame.GetPracticePoints(key);
        int Earned() => checked(lightness ? amount * LightnessTrainingPracticeMultiplier : amount);
        if (current >= cap)
        {
            var behavior = training?.Policy.AtLimit ?? (lightness ? "keep" : "clear");
            if (behavior == "clear") State.MiniGame.SetPracticePoints(key, 0);
            if (behavior == "accumulate") State.MiniGame.SetPracticePoints(key, checked(old + Earned()));
            await SayAsync(host, actor.Id, _session.Display.Ui(lightness ? "training.light_limit" : "training.strength_limit"), cancellationToken);
            return;
        }
        var points = checked(old + Earned());
        if (points < current)
        {
            State.MiniGame.SetPracticePoints(key, points);
            await SayAsync(host, actor.Id, _session.Display.Ui(lightness ? "training.light_practice" : "training.strength_practice"), cancellationToken);
            return;
        }
        int step = lightness ? LightnessTrainingStatIncrease : StrengthTrainingStatIncrease;
        int delta = training?.Policy.Clip == false ? step : Math.Min(step, cap - current);
        int next = checked(current + delta);
        State.MiniGame.SetPracticePoints(key, 0);
        _session.CharacterService.AddBaseStat(actor.Id, lightness ? "shenfa" : "bili", delta);
        await SayAsync(host, actor.Id, _session.Display.Ui(lightness ? "training.light_up" : "training.strength_up", current, next), cancellationToken);
    }

    private StoryCommandResult ReportUnknownMiniGame()
    {
        _session.Events.Publish(new ToastRequestedEvent(_session.Display.Ui("training.missing"), ToastTone.Error));
        return StoryCommandResult.None;
    }

    private string RewardName(string id)
    {
        var item = _session.ContentRepository.GetItem(id);
        return _session.Display.Read(item, "name", id);
    }

    private async ValueTask SayAsync(
        IRuntimeHost host,
        string speaker,
        string text,
        CancellationToken cancellationToken)
    {
        var state = State;
        await host.DialogueAsync(new DialogueContext(speaker, text), cancellationToken);
        EnsureActive(state, cancellationToken);
    }

    private void EnsureActive(GameState state, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!ReferenceEquals(State, state) || _session.Execution.IsTerminal)
        {
            throw new OperationCanceledException("小游戏所属的游戏流程已结束。", cancellationToken);
        }
    }

    private sealed record LightnessTrainingReward(
        LightnessTrainingRewardTier Tier,
        string ItemId);
}

internal sealed class TrainingCommands(GameSession session, IRuntimeHost host, StoryVariableMutationService variables)
{
    [StoryCommand("train_lightness")]
    public async ValueTask Lightness(string recipient, string increment, string full, string result, CancellationToken cancellationToken)
    {
        var receipt = new Dictionary<string,ExpressionValue> { [result] = ExpressionValue.FromNumber(0) };
        variables.ValidateReceipt(receipt);
        var seconds = await session.MiniGameService.LightnessForStoryAsync(host,
            new TrainingGrowth("qinggong", recipient, increment, full), cancellationToken);
        receipt[result] = ExpressionValue.FromNumber(seconds);
        variables.PublishReceipt(receipt);
    }

    [StoryCommand("train_growth")]
    public ValueTask Train(string exercise, string recipient, string increment, string full, CancellationToken cancellationToken) =>
        session.MiniGameService.TrainAsync(host, new TrainingGrowth(exercise, recipient, increment, full), cancellationToken);
}
