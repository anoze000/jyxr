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

    private async ValueTask<StoryCommandResult> RunLightnessTrainingAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken)
    {
        if (host is not IMiniGameRuntimeHost miniGameHost)
        {
            throw new InvalidOperationException("Lightness training requires a mini-game runtime host.");
        }

        var state = State;
        var survivedSeconds = Math.Max(0, await miniGameHost.RunLightnessTrainingAsync(cancellationToken));
        EnsureActive(state, cancellationToken);
        await ResolveLightnessTrainingAsync(host, survivedSeconds, cancellationToken);
        return StoryCommandResult.None;
    }

    private async ValueTask ResolveLightnessTrainingAsync(
        IRuntimeHost host,
        int survivedSeconds,
        CancellationToken cancellationToken)
    {
        await SayAsync(host, Config.LightnessTrainer, $"这次你撑了 {survivedSeconds} 秒。", cancellationToken);

        var reward = ResolveLightnessTrainingReward(survivedSeconds);
        if (reward is not null)
        {
            await SayAsync(host, Config.LightnessTrainer, reward.Tier.Dialogue, cancellationToken);
            _session.InventoryService.AddItem(reward.ItemId);
            await SayAsync(host, HeroSpeaker, $"收下了{reward.ItemId} × 1。", cancellationToken);
            if (Config.UniqueTrainingRewardIds.Contains(reward.ItemId))
            {
                State.MiniGame.MarkUniqueRewardClaimed(reward.ItemId);
            }
        }

        await ResolveLightnessTrainingGrowthAsync(host, survivedSeconds, cancellationToken);
    }

    private async ValueTask<StoryCommandResult> RunStrengthTrainingAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken)
    {
        if (host is not IMiniGameRuntimeHost miniGameHost)
        {
            throw new InvalidOperationException("Strength training requires a mini-game runtime host.");
        }

        var state = State;
        var availableItemIds = ResolveStrengthTrainingItemCandidates();
        var (score, itemCounts) = await miniGameHost.RunStrengthTrainingAsync(availableItemIds, cancellationToken);
        EnsureActive(state, cancellationToken);
        await ResolveStrengthTrainingAsync(host, score, itemCounts, cancellationToken);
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

    private IReadOnlyList<string> ResolveStrengthTrainingItemCandidates()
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
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(itemCounts);

        foreach (var (itemId, quantity) in itemCounts.OrderBy(static item => item.Key, StringComparer.Ordinal))
        {
            if (quantity <= 0)
            {
                continue;
            }

            _session.InventoryService.AddItem(itemId, quantity);
            await SayAsync(host, Config.StrengthTrainer, $"收下了{itemId} × {quantity}。", cancellationToken);
            if (Config.UniqueTrainingRewardIds.Contains(itemId))
            {
                State.MiniGame.MarkUniqueRewardClaimed(itemId);
            }
        }

        await ResolveStrengthTrainingGrowthAsync(host, score, cancellationToken);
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

        return new LightnessTrainingReward(tier, candidates[_session.RandomService.Next(0, candidates.Length)]);
    }

    private async ValueTask ResolveLightnessTrainingGrowthAsync(
        IRuntimeHost host,
        int survivedSeconds,
        CancellationToken cancellationToken)
    {
        var hero = State.Party.GetMember(Party.HeroCharacterId);
        var currentLightness = hero.GetBaseStat(StatType.Shenfa);
        if (currentLightness >= Config.MiniGameMaxAttribute)
        {
            await SayAsync(host, HeroSpeaker, "这套步法已经练熟，换一种练法吧。", cancellationToken);
            return;
        }

        var practicePoints = checked(State.MiniGame.GetPracticePoints(LightnessTrainingPracticeKey) +
            survivedSeconds * LightnessTrainingPracticeMultiplier);
        if (practicePoints >= currentLightness)
        {
            State.MiniGame.SetPracticePoints(LightnessTrainingPracticeKey, 0);
            var increase = Math.Min(
                LightnessTrainingStatIncrease,
                Config.MiniGameMaxAttribute - currentLightness);
            _session.CharacterService.AddBaseStat(Party.HeroCharacterId, "shenfa", increase);
            await SayAsync(
                host,
                HeroSpeaker,
                $"脚下轻快了些。身法：{currentLightness} → {currentLightness + increase}。",
                cancellationToken);
            return;
        }

        State.MiniGame.SetPracticePoints(LightnessTrainingPracticeKey, practicePoints);
        await SayAsync(host, HeroSpeaker, "再走几趟，落脚就更稳了。", cancellationToken);
    }

    private async ValueTask ResolveStrengthTrainingGrowthAsync(
        IRuntimeHost host,
        int score,
        CancellationToken cancellationToken)
    {
        var hero = State.Party.GetMember(Party.HeroCharacterId);
        var currentStrength = hero.GetBaseStat(StatType.Bili);
        if (currentStrength >= Config.MiniGameMaxAttribute)
        {
            State.MiniGame.SetPracticePoints(StrengthTrainingPracticeKey, 0);
            await SayAsync(host, HeroSpeaker, "这点分量已经练不出新的力气了。", cancellationToken);
            return;
        }

        var practicePoints = checked(State.MiniGame.GetPracticePoints(StrengthTrainingPracticeKey) + score);
        if (practicePoints >= currentStrength)
        {
            State.MiniGame.SetPracticePoints(StrengthTrainingPracticeKey, 0);
            var increase = Math.Min(
                StrengthTrainingStatIncrease,
                Config.MiniGameMaxAttribute - currentStrength);
            _session.CharacterService.AddBaseStat(Party.HeroCharacterId, "bili", increase);
            await SayAsync(
                host,
                HeroSpeaker,
                $"出手更有力了。臂力：{currentStrength} → {currentStrength + increase}。",
                cancellationToken);
            return;
        }

        State.MiniGame.SetPracticePoints(StrengthTrainingPracticeKey, practicePoints);
        await SayAsync(host, HeroSpeaker, "手臂有些发酸，歇一歇再练。", cancellationToken);
    }

    private StoryCommandResult ReportUnknownMiniGame()
    {
        _session.Events.Publish(new ToastRequestedEvent("game指令暂未实现", ToastTone.Error));
        return StoryCommandResult.None;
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
