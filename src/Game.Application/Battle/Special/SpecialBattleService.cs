using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

public sealed class SpecialBattleService
{
    private const string AchievementResourceGroup = "nick";
    private const string AchievementResourcePrefix = AchievementResourceGroup + ".";
    private const string TrialBattleId = "试炼之地_战斗";
    private const string TrialLoseStoryId = "original_试炼之地.失败";
    private const string TrialWinFallbackStoryId = "霹雳堂_胜利";
    private const string HuashanTowerId = "华山论剑";
    private const string HuashanWinStoryId = "original_华山论剑分枝判断";
    private const string ZhenlongqijuBattleId = "珍珑棋局_战斗";
    private const string ZhenlongqijuWinStoryId = "珍珑棋局_胜利";
    private const string ZhenlongqijuLoseStoryId = "珍珑棋局_失败";
    private const string DefaultTowerRewardId = "黑玉断续膏";

    private string[] ArenaHardLevelNames =>
    [
        _session.Display.Ui("challenge.arena_one"),
        _session.Display.Ui("challenge.arena_two"),
        _session.Display.Ui("challenge.arena_three"),
        _session.Display.Ui("challenge.arena_four"),
        _session.Display.Ui("challenge.arena_five"),
        _session.Display.Ui("challenge.arena_six"),
    ];

    private readonly GameSession _session;
    private readonly GameConditionExpressionService _conditions;

    public SpecialBattleService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        _conditions = new GameConditionExpressionService(session);
    }

    private GameState State => _session.State;

    public async ValueTask<StoryCommandResult> RunTowerAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken = default)
    {
        using var challenge = _session.ModState.Enter("challenge");
        var tower = await ChooseTowerAsync(host, cancellationToken);
        if (tower is null)
        {
            return StoryCommandResult.None;
        }

        var stages = tower.Stages.OrderBy(static stage => stage.Index).ToArray();
        if (stages.Length == 0)
        {
            await SayAsync(host, "北丑", _session.Display.Ui("challenge.no_stages", _session.Display.Name(tower)), cancellationToken);
            return StoryCommandResult.None;
        }

        var forbiddenCharacterIds = new HashSet<string>(StringComparer.Ordinal);
        var pendingRewards = new List<PendingTowerReward>();
        for (var index = 0; index < stages.Length; index++)
        {
            var stage = stages[index];
            var selected = await SelectCombatantsAsync(host, stage.BattleId, forbiddenCharacterIds, cancellationToken);
            forbiddenCharacterIds.UnionWith(selected);

            var isWin = await RunBattleAsync(
                host,
                new OrdinaryBattleRequest(stage.BattleId, selected),
                cancellationToken);
            if (!isWin)
            {
                pendingRewards.Clear();
                await SayAsync(host, "北丑", _session.Display.Ui("challenge.tower_loss"), cancellationToken);
                await SayAsync(host, "主角", "......", cancellationToken);
                return StoryCommandResult.None;
            }

            UnlockStageAchievements(stage);
            var reward = SelectTowerReward(tower, stage);
            pendingRewards.Add(reward);
            await SayAsync(host, "北丑", _session.Display.Ui("challenge.tower_reward", reward.DisplayName), cancellationToken);

            if (index == stages.Length - 1)
            {
                await SayAsync(host, "北丑", _session.Display.Ui("challenge.tower_won", _session.Display.Name(tower)), cancellationToken);
                GrantTowerRewards(pendingRewards);
                return StoryCommandResult.None;
            }

            await SayAsync(host, "北丑", BuildPendingTowerRewardText(pendingRewards), cancellationToken);
            if (forbiddenCharacterIds.Count >= State.Party.Members.Count)
            {
                await SayAsync(host, "北丑", _session.Display.Ui("challenge.no_roster"), cancellationToken);
                GrantTowerRewards(pendingRewards);
                return StoryCommandResult.None;
            }

            var continueIndex = await ChooseAsync(
                host,
                "北丑",
                _session.Display.Ui("challenge.next_stage"),
                [
                    _session.Display.Ui("challenge.risk"),
                    _session.Display.Ui("challenge.take_now"),
                ],
                cancellationToken);
            if (continueIndex != 0)
            {
                await SayAsync(host, "北丑", _session.Display.Ui("challenge.leave"), cancellationToken);
                GrantTowerRewards(pendingRewards);
                return StoryCommandResult.None;
            }
        }

        return StoryCommandResult.None;
    }

    public async ValueTask<StoryCommandResult> RunHuashanAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken = default)
    {
        var tower = _session.ContentRepository.GetTower(HuashanTowerId);
        var forbiddenCharacterIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var stage in tower.Stages.OrderBy(static stage => stage.Index))
        {
            var selected = await SelectCombatantsAsync(host, stage.BattleId, forbiddenCharacterIds, cancellationToken);
            forbiddenCharacterIds.UnionWith(selected);
            var isWin = await RunBattleAsync(
                host,
                new OrdinaryBattleRequest(stage.BattleId, selected),
                cancellationToken);
            if (!isWin)
            {
                return await _session.SessionFlowService.EndAsync(StoryOutcome.Defeated, host, cancellationToken);
            }
        }

        return StoryCommandResult.Jump(HuashanWinStoryId);
    }

    public async ValueTask<StoryCommandResult> RunTrialAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken = default)
    {
        var forbidden = State.SpecialBattle.TrialCompletedCharacterIds.ToHashSet(StringComparer.Ordinal);
        if (!State.Party.Members.Any(member => !forbidden.Contains(member.Id)))
        {
            await SayAsync(host, "孔八拉", _session.Display.Ui("challenge.no_trial"), cancellationToken);
            return StoryCommandResult.None;
        }

        var selected = await SelectCombatantsAsync(host, TrialBattleId, forbidden, cancellationToken);
        if (selected is not [string trialCharacterId, ..])
        {
            throw new InvalidOperationException("Trial battle requires one selected character.");
        }

        var isWin = await RunBattleAsync(
            host,
            new OrdinaryBattleRequest(TrialBattleId, selected),
            cancellationToken);
        if (!isWin)
        {
            return StoryCommandResult.Jump(TrialLoseStoryId);
        }

        State.SpecialBattle.MarkTrialCompleted(trialCharacterId);
        var roleStoryId = $"霹雳堂_{trialCharacterId}";
        return StoryCommandResult.Jump(
            _session.ContentRepository.TryGetStorySegment(roleStoryId, out _)
                ? roleStoryId
                : TrialWinFallbackStoryId);
    }

    public async ValueTask<StoryCommandResult> RunArenaAsync(
        IRuntimeHost host,
        string? callbackStoryId,
        CancellationToken cancellationToken = default)
    {
        var arenaBattles = _session.ContentRepository.GetBattles()
            .Where(static battle => battle.Id.StartsWith("arena_", StringComparison.Ordinal))
            .OrderBy(static battle => battle.Id, StringComparer.Ordinal)
            .ToArray();
        if (arenaBattles.Length == 0)
        {
            await SayAsync(host, "主角", _session.Display.Ui("challenge.no_arena"), cancellationToken);
            return CreateArenaReturn(callbackStoryId);
        }

        var battleIndex = await ChooseAsync(
            host,
            "主角",
            _session.Display.Ui("challenge.arena"),
            arenaBattles.Select(battle => _session.Display.Name(battle).Replace("arena_", string.Empty, StringComparison.Ordinal)).ToArray(),
            cancellationToken);
        var hardLevelIndex = await ChooseAsync(
            host,
            "主角",
            _session.Display.Ui("challenge.difficulty"),
            ArenaHardLevelNames,
            cancellationToken);

        var selected = await SelectCombatantsAsync(host, arenaBattles[battleIndex].Id, EmptyForbiddenSet, cancellationToken);
        await RunBattleAsync(
            host,
            new ArenaBattleRequest(
                arenaBattles[battleIndex].Id,
                selected,
                hardLevelIndex + 1),
            cancellationToken);
        return CreateArenaReturn(callbackStoryId);
    }

    public async ValueTask<StoryCommandResult> RunZhenlongqijuAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken = default)
    {
        var level = _session.Profile.ZhenlongqijuLevel;
        var selected = await SelectCombatantsAsync(host, ZhenlongqijuBattleId, EmptyForbiddenSet, cancellationToken);
        var isWin = await RunBattleAsync(
            host,
            new ZhenlongqijuBattleRequest(
                ZhenlongqijuBattleId,
                selected,
                level),
            cancellationToken);
        if (!isWin)
        {
            return StoryCommandResult.Jump(ZhenlongqijuLoseStoryId);
        }

        _session.ProfileService.AdvanceZhenlongqijuLevel();
        return StoryCommandResult.Jump(ZhenlongqijuWinStoryId);
    }

    private async ValueTask<TowerDefinition?> ChooseTowerAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken)
    {
        var towers = _session.ContentRepository.GetTowers()
            .Where(IsTowerUnlocked)
            .OrderBy(static tower => tower.Id, StringComparer.Ordinal)
            .ToArray();
        if (towers.Length == 0)
        {
            await SayAsync(host, "北丑", _session.Display.Ui("challenge.no_tower"), cancellationToken);
            return null;
        }

        var index = await ChooseAsync(
            host,
            "北丑",
            _session.Display.Ui("challenge.tower"),
            towers.Select(tower => _session.Display.Name(tower)).ToArray(),
            cancellationToken);
        return towers[index];
    }

    private bool IsTowerUnlocked(TowerDefinition tower) => _conditions.Evaluate(tower.When);

    private static async ValueTask<IReadOnlyList<string>> SelectCombatantsAsync(
        IRuntimeHost host,
        string battleId,
        IReadOnlySet<string> forbiddenCharacterIds,
        CancellationToken cancellationToken)
    {
        var specialHost = GetSpecialHost(host);
        var selected = await specialHost.SelectCombatantsAsync(
            new CombatantSelectionRequest(battleId, forbiddenCharacterIds),
            cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return selected;
    }

    private async ValueTask<bool> RunBattleAsync(
        IRuntimeHost host,
        SpecialBattleRequest request,
        CancellationToken cancellationToken)
    {
        var specialHost = GetSpecialHost(host);
        using var window = _session.ModState.Enter("battle");
        var isWin = await specialHost.RunBattleAsync(request, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return isWin;
    }

    private static ISpecialBattleRuntimeHost GetSpecialHost(IRuntimeHost host) =>
        host as ISpecialBattleRuntimeHost
            ?? throw new InvalidOperationException("The active story runtime host does not support special battles.");

    private void UnlockStageAchievements(TowerStageDefinition stage)
    {
        foreach (var achievementId in stage.AchievementIds)
        {
            var resource = _session.ContentRepository.GetResource(AchievementResourcePrefix + achievementId);
            if (!string.Equals(resource.Group, AchievementResourceGroup, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Tower achievement '{achievementId}' must resolve to a '{AchievementResourceGroup}' resource.");
            }

            _session.ProfileService.UnlockAchievement(achievementId);
        }
    }

    private PendingTowerReward SelectTowerReward(TowerDefinition tower, TowerStageDefinition stage)
    {
        var candidates = stage.Rewards
            .Where(reward => reward.MaxClaims is null ||
                State.SpecialBattle.GetTowerRewardClaimCount(
                    tower.Id,
                    stage.Id,
                    reward.Id) < reward.MaxClaims.Value)
            .ToArray();
        if (candidates.Length == 0)
        {
            return new PendingTowerReward(
                tower.Id,
                stage.Id,
                new ItemRewardDefinition { ItemId = DefaultTowerRewardId },
                DefaultTowerRewardId,
                _session.Display.Name(_session.ContentRepository.GetItem(DefaultTowerRewardId)),
                IsLimited: false);
        }

        var threshold = Random.Shared.NextDouble() * candidates.Sum(static reward => reward.Weight);
        var selectedReward = candidates[^1];
        foreach (var reward in candidates)
        {
            threshold -= reward.Weight;
            if (threshold < 0d)
            {
                selectedReward = reward;
                break;
            }
        }

        return new PendingTowerReward(
            tower.Id,
            stage.Id,
            selectedReward.Reward,
            selectedReward.Id,
            _session.RewardGrantService.GetDisplayName(selectedReward.Reward),
            IsLimited: selectedReward.MaxClaims is not null);
    }

    private void GrantTowerRewards(IReadOnlyList<PendingTowerReward> rewards)
    {
        foreach (var reward in rewards)
        {
            GrantTowerReward(reward.Definition);
            AddTowerRewardClaimIfNeeded(reward);
        }
    }

    private void GrantTowerReward(RewardDefinition definition)
    {
        if (definition is ItemRewardDefinition itemReward &&
            _session.ContentRepository.GetItem(itemReward.ItemId) is EquipmentDefinition equipment)
        {
            for (var index = 0; index < itemReward.Quantity; index += 1)
            {
                var extraAffixes = EquipmentRandomAffixGenerator
                    .GenerateRolls(equipment, _session.ContentRepository, State.Adventure.Round, 4, _session.RandomService)
                    .ToArray();
                _session.RewardGrantService.Apply(new EquipmentRewardGrant(equipment, extraAffixes));
            }
            return;
        }

        _session.RewardGrantService.Apply(_session.RewardGrantService.Resolve(definition));
    }

    private void AddTowerRewardClaimIfNeeded(PendingTowerReward reward)
    {
        if (reward.IsLimited)
        {
            State.SpecialBattle.AddTowerRewardClaim(reward.TowerId, reward.StageId, reward.RewardId);
        }
    }

    private string BuildPendingTowerRewardText(IReadOnlyList<PendingTowerReward> pendingRewards) =>
        pendingRewards.Count == 0
            ? _session.Display.Ui("challenge.no_bonus")
            : _session.Display.Ui("challenge.pending", string.Join("、", pendingRewards.Select(static reward => $"【{reward.DisplayName}】")));

    private static async ValueTask<int> ChooseAsync(
        IRuntimeHost host,
        string speaker,
        string prompt,
        IReadOnlyList<string> options,
        CancellationToken cancellationToken)
    {
        var selected = await host.ChooseOptionAsync(
            new ChoiceContext(
                speaker,
                prompt,
                options.Select(static (option, index) => new ChoiceOptionView(index, option)).ToArray()),
            cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return selected;
    }

    private static async ValueTask SayAsync(
        IRuntimeHost host,
        string speaker,
        string text,
        CancellationToken cancellationToken)
    {
        await host.DialogueAsync(new DialogueContext(speaker, text), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
    }

    private static StoryCommandResult CreateArenaReturn(string? callbackStoryId) =>
        string.IsNullOrWhiteSpace(callbackStoryId)
            ? StoryCommandResult.None
            : StoryCommandResult.Jump(callbackStoryId);

    private static IReadOnlySet<string> EmptyForbiddenSet { get; } = new HashSet<string>(StringComparer.Ordinal);

    private sealed record PendingTowerReward(
        string TowerId,
        string StageId,
        RewardDefinition Definition,
        string RewardId,
        string DisplayName,
        bool IsLimited);
}
