using Game.Core.Definitions;
using Game.Core.Battle;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;
using Game.Application.Formatters;

namespace Game.Application;

public sealed class ItemUseService
{
    public const string ItemTargetCharacterIdVariable = "item_target";

    private readonly GameSession _session;

    public ItemUseService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    private GameState State => _session.State;
    private GameConfig Config => _session.Config;
    private SkillMaxLevelPolicy SkillMaxLevelPolicy => _session.SkillMaxLevelPolicy;
    private CharacterResourceLimitPolicy CharacterResourceLimitPolicy => _session.CharacterResourceLimitPolicy;

    public ItemUseAnalysis Analyze(InventoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var support = ResolveSupport(entry);
        if (!support.IsSupported)
        {
            return new ItemUseAnalysis(false, support.Message, []);
        }

        var targets = State.Party.Members
            .Select(character => AnalyzeTarget(entry, character))
            .ToList();
        return new ItemUseAnalysis(true, support.Message, targets);
    }

    public ItemUseTargetCandidate AnalyzeTarget(InventoryEntry entry, CharacterInstance character)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(character);

        var support = ResolveSupport(entry);
        if (!support.IsSupported)
        {
            return ItemUseTargetCandidate.Disabled(character.Id, support.Message);
        }

        var requirementFailure = ValidateRequirements(entry.Definition, character);
        if (requirementFailure is not null)
        {
            return ItemUseTargetCandidate.Disabled(character.Id, requirementFailure);
        }

        var effectAnalysis = support.Kind == ItemUseKind.Effects
            ? AnalyzeEffectTargets(support.Effects, character)
            : EffectTargetAnalysis.AllApplicable(support.Effects);
        if (effectAnalysis.Failure is not null)
        {
            return ItemUseTargetCandidate.Disabled(character.Id, effectAnalysis.Failure);
        }

        return ItemUseTargetCandidate.Enabled(character.Id, effectAnalysis.SkippedEffects);
    }

    public int GetMaxUseQuantity(InventoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!State.Inventory.ContainsEntry(entry))
        {
            return 0;
        }

        var support = ResolveSupport(entry);
        if (!support.IsSupported)
        {
            return 0;
        }

        return entry is StackInventoryEntry stack && entry.Definition.ConsumeOnUse &&
            support.Kind == ItemUseKind.Effects &&
            !support.Effects.Any(effect => effect is RunStoryItemUseEffectDefinition or ForgetSkillItemUseEffectDefinition)
                ? stack.Quantity
                : 1;
    }

    public ItemUseResult UseForgetSkillItem(InventoryEntry entry, SkillInstance skill)
    {
        var state = State;
        if (entry.Definition.UseEffects is not [ForgetSkillItemUseEffectDefinition] ||
            GetMaxUseQuantity(entry) != 1)
        {
            return ItemUseResult.Failed(_session.Display.Ui("bag.unavailable"));
        }
        if (!state.Party.TryGetMember(skill.Owner.Id, out var target) || !ReferenceEquals(target, skill.Owner))
        {
            return ItemUseResult.Failed(_session.Display.Ui("bag.absent_target"));
        }
        var candidate = AnalyzeTarget(entry, target);
        if (!candidate.CanUse) return ItemUseResult.Failed(candidate.Reason);
        if (!_session.CharacterService.TryForgetSkill(skill))
        {
            return ItemUseResult.Failed(_session.Display.Ui("bag.cannot_forget"));
        }
        if (ReferenceEquals(state, State)) CommitSuccessfulUse(entry);
        return ItemUseResult.Succeeded();
    }

    public async Task<ItemUseBatchResult> UseBatchAsync(
        InventoryEntry entry,
        string targetCharacterId,
        int quantity,
        bool acceptPartialEffects = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetCharacterId);
        if (quantity <= 0 || quantity > GetMaxUseQuantity(entry))
        {
            return new(0, _session.Display.Ui("bag.invalid_quantity"));
        }

        var state = State;
        var target = state.Party.Members.FirstOrDefault(character => character.Id == targetCharacterId);
        if (target is null)
        {
            return new(0, _session.Display.Ui("bag.absent_target"));
        }

        var acceptedSkippedEffects = acceptPartialEffects
            ? AnalyzeTarget(entry, target).SkippedEffects
            : [];
        var usedQuantity = 0;
        var message = string.Empty;
        while (usedQuantity < quantity)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ReferenceEquals(state, State))
            {
                message = _session.Display.Ui("bag.stale");
                break;
            }
            if (!state.Party.Members.Contains(target))
            {
                message = _session.Display.Ui("bag.absent_target");
                break;
            }

            var candidate = AnalyzeTarget(entry, target);
            if (candidate.SkippedEffects.Except(acceptedSkippedEffects).Any())
            {
                message = _session.Display.Ui("bag.reconfirm");
                break;
            }

            var result = await UseAsyncCore(entry, targetCharacterId, acceptPartialEffects, cancellationToken);
            message = result.Message;
            if (!result.Success)
            {
                break;
            }
            usedQuantity++;
        }

        return new(usedQuantity, quantity == 1 || usedQuantity == 0
            ? message
            : _session.Display.Ui("bag.batch", _session.Display.Name(target), _session.Display.Name(entry.Definition), usedQuantity, quantity)
                + (usedQuantity < quantity ? $"：{message}" : string.Empty));
    }

    public async Task<ItemUseResult> UseAsync(
        InventoryEntry entry,
        string targetCharacterId,
        CancellationToken cancellationToken = default) =>
        await UseAsyncCore(entry, targetCharacterId, false, cancellationToken);

    public async Task<ItemUseResult> UseAsync(
        InventoryEntry entry,
        string targetCharacterId,
        bool acceptPartialEffects,
        CancellationToken cancellationToken = default) =>
        await UseAsyncCore(entry, targetCharacterId, acceptPartialEffects, cancellationToken);

    private async Task<ItemUseResult> UseAsyncCore(
        InventoryEntry entry,
        string targetCharacterId,
        bool acceptPartialEffects,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetCharacterId);

        if (!State.Inventory.ContainsEntry(entry))
        {
            return ItemUseResult.Failed(_session.Display.Ui("bag.gone"));
        }

        if (!State.Party.TryGetMember(targetCharacterId, out var target))
        {
            return ItemUseResult.Failed(_session.Display.Ui("bag.absent_target"));
        }
        var candidate = AnalyzeTarget(entry, target);
        if (!candidate.CanUse)
        {
            return ItemUseResult.Failed(candidate.Reason);
        }
        if (candidate.RequiresConfirmation && !acceptPartialEffects)
        {
            return ItemUseResult.Failed(_session.Display.Ui("bag.partial_confirm"));
        }

        var support = ResolveSupport(entry);
        if (!support.IsSupported)
        {
            return ItemUseResult.Failed(support.Message);
        }

        // Equipping transfers the entry itself, even if content marks it as consumable.
        if (support.Kind == ItemUseKind.Equipment)
        {
            return UseEquipment(entry, target);
        }

        if (support.Effects is [ForgetSkillItemUseEffectDefinition])
        {
            return ItemUseResult.Failed(_session.Display.Ui("hero.choose_skill"));
        }

        if (support.Effects is [RunStoryItemUseEffectDefinition runStory])
        {
            using var execution = _session.Execution.Begin($"item '{entry.Definition.Id}'", cancellationToken);
            CommitSuccessfulUse(entry);
            var storyService = _session.StoryService;
            var context = new StoryExecutionContext(new Dictionary<string, ExpressionValue>(StringComparer.Ordinal)
            {
                [ItemTargetCharacterIdVariable] = ExpressionValue.FromString(target.Id),
            });
            var outcome = await storyService.ExecuteAsync(runStory.StoryId, context, execution.Token);
            execution.Complete();
            if (outcome != Game.Core.Story.StoryOutcome.Completed)
            {
                return ItemUseResult.Failed(_session.Display.Ui("bag.story_end"));
            }
            if (!string.IsNullOrWhiteSpace(State.Location.CurrentMapId))
            {
                _session.MapService.ReturnToMap(execution.State, $"item story '{runStory.StoryId}' completed");
            }
            return ItemUseResult.Succeeded(_session.Display.Ui("bag.used", _session.Display.Name(target), _session.Display.Name(entry.Definition)));
        }

        var applicableEffects = AnalyzeEffectTargets(support.Effects, target).ApplicableEffects;
        var result = ApplyUseEffects(entry.Definition, target, applicableEffects);

        if (result.Success)
        {
            CommitSuccessfulUse(entry);
        }

        return result;
    }

    public BattleCommandResult<BattleActionResult> UseInBattle(BattleEngine engine, BattleState battle,
        InventoryEntry entry, BattleItemPlan plan)
    {
        if (!State.Inventory.ContainsEntry(entry) || !ReferenceEquals(entry.Definition, plan.Item))
            return BattleCommandResult.Failed<BattleActionResult>(BattleCommandFailureReason.ItemUnavailable);
        var result = engine.UsePlannedItem(battle, plan);
        if (result.Success) CommitSuccessfulUse(entry);
        return result;
    }

    public void CommitSuccessfulUse(InventoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Definition.ConsumeOnUse)
        {
            _session.InventoryService.RemoveItem(entry.Definition);
        }
    }

    private ItemUseResult UseEquipment(InventoryEntry entry, CharacterInstance target)
    {
        switch (entry)
        {
            case StackInventoryEntry { Item: EquipmentDefinition equipmentDefinition }:
                _session.InventoryService.EquipFromStack(target, equipmentDefinition);
                return ItemUseResult.Succeeded(_session.Display.Ui("bag.equipped", _session.Display.Name(target), _session.Display.Name(equipmentDefinition)));

            case EquipmentInstanceInventoryEntry equipmentEntry:
                _session.InventoryService.EquipInstance(target, equipmentEntry.Equipment.Id);
                return ItemUseResult.Succeeded(_session.Display.Ui("bag.equipped", _session.Display.Name(target), _session.Display.Name(equipmentEntry.Equipment.Definition)));

            default:
                return ItemUseResult.Failed(_session.Display.Ui("bag.invalid_gear"));
        }
    }

    private ItemUseResult ApplyUseEffects(
        ItemDefinition item,
        CharacterInstance target,
        IReadOnlyList<ItemUseEffectDefinition> effects)
    {
        var resourceStatsChanged = false;
        var resultDetails = new List<string>();
        foreach (var effect in effects)
        {
            switch (effect)
            {
                case GrantExternalSkillItemUseEffectDefinition externalSkill:
                    target.SetExternalSkillState(
                        _session.ContentRepository.GetExternalSkill(externalSkill.SkillId),
                        ResolveExternalSkillBookMaxLevel(externalSkill),
                        0,
                        true);
                    break;
                case GrantInternalSkillItemUseEffectDefinition internalSkill:
                    target.SetInternalSkillState(
                        _session.ContentRepository.GetInternalSkill(internalSkill.SkillId),
                        ResolveInternalSkillBookMaxLevel(internalSkill),
                        0);
                    break;
                case GrantSpecialSkillItemUseEffectDefinition specialSkill:
                    target.LearnSpecialSkill(_session.ContentRepository.GetSpecialSkill(specialSkill.SkillId));
                    break;
                case GrantTalentItemUseEffectDefinition talent:
                    target.LearnTalent(_session.ContentRepository.GetTalent(talent.TalentId));
                    break;
                case AddStatsItemUseEffectDefinition addStats:
                    foreach (var (statType, value) in addStats.Values)
                    {
                        target.AddBaseStat(statType, value);
                        resourceStatsChanged |= CharacterResourceLimitPolicy.IsBaseResourceStat(statType);
                    }
                    break;
                case SetGenderItemUseEffectDefinition setGender:
                    target.SetGender(setGender.Gender);
                    resultDetails.Add(_session.Display.Ui("bag.changed_gender", _session.Display.Name(target), FormatterTextCn.GetGenderNameCn(setGender.Gender, _session.Display)));
                    break;
                case ReduceMaxResourceRatioItemUseEffectDefinition reduction:
                {
                    var loss = target.ReduceBaseResourceStat(reduction.StatId, reduction.Ratio);
                    resultDetails.Add($"{FormatStatName(reduction.StatId)} -{loss}");
                    resourceStatsChanged = true;
                    break;
                }
                default:
                    throw new InvalidOperationException(
                        $"Unsupported out-of-battle item effect: {effect.GetType().Name}");
            }
        }

        if (resourceStatsChanged)
        {
            CharacterResourceLimitPolicy.ClampBaseResourceStats(target);
            target.ClampBattleResources();
        }

        _session.Events.Publish(new CharacterChangedEvent(target.Id));
        var message = _session.Display.Ui("bag.used", _session.Display.Name(target), _session.Display.Name(item));
        return ItemUseResult.Succeeded(resultDetails.Count == 0
            ? message
            : $"{message}：{string.Join("，", resultDetails)}");
    }

    private ItemUseSupport ResolveSupport(InventoryEntry entry)
    {
        var item = entry.Definition;
        if (item is EquipmentDefinition)
        {
            return ItemUseSupport.Supported(ItemUseKind.Equipment, _session.Display.Ui("bag.equip_target"), item.UseEffects);
        }

        if (item.Type == ItemType.Consumable)
        {
            return ItemUseSupport.Unsupported(_session.Display.Ui("bag.battle_only"));
        }
        if (item.Type == ItemType.QuestItem && item.UseEffects is not [RunStoryItemUseEffectDefinition])
        {
            return ItemUseSupport.Unsupported(_session.Display.Ui("bag.story_only"));
        }
        if (item.UseEffects.Count == 0)
        {
            return ItemUseSupport.Unsupported(_session.Display.Ui("bag.no_effects"));
        }
        if (item.UseEffects.Any(effect => effect is ForgetSkillItemUseEffectDefinition) &&
            (item.Type != ItemType.Utility || item.UseEffects.Count != 1))
        {
            return ItemUseSupport.Unsupported(_session.Display.Ui("bag.invalid_forget"));
        }
        if (!item.UseEffects.All(IsSupportedOutOfBattleEffect))
        {
            return ItemUseSupport.Unsupported(_session.Display.Ui("bag.unsupported"));
        }

        return ItemUseSupport.Supported(ItemUseKind.Effects, _session.Display.Ui("bag.use_target"), item.UseEffects);
    }

    private static bool IsSupportedOutOfBattleEffect(ItemUseEffectDefinition effect) =>
        effect is GrantExternalSkillItemUseEffectDefinition or
            GrantInternalSkillItemUseEffectDefinition or
            GrantSpecialSkillItemUseEffectDefinition or
            GrantTalentItemUseEffectDefinition or
            AddStatsItemUseEffectDefinition or
            SetGenderItemUseEffectDefinition or
            ReduceMaxResourceRatioItemUseEffectDefinition or
            ForgetSkillItemUseEffectDefinition or
            RunStoryItemUseEffectDefinition;

    private string? ValidateRequirements(ItemDefinition item, CharacterInstance target)
    {
        if (item.Access?.User is { } source && source.Match(target, null) == null)
            return _session.Display.Ui("bag.invalid_user");
        foreach (var requirement in item.Requirements)
        {
            switch (requirement)
            {
                case StatItemRequirementDefinition stat:
                    if (ResolveRequirementStatValue(target, stat.StatId) < stat.Value)
                    {
                        return _session.Display.Ui("bag.need_stat", FormatStatName(stat.StatId), stat.Value);
                    }
                    break;
                case TalentItemRequirementDefinition talent:
                    if (!target.HasCandidateTalent(talent.TalentId))
                    {
                        return _session.Display.Ui("bag.need_talent", FormatterTextCn.ResolveTalentName(talent.TalentId, _session.ContentRepository, _session.Display));
                    }
                    break;
                case GenderItemRequirementDefinition gender:
                    if (!gender.Genders.Contains(target.Gender))
                    {
                        return _session.Display.Ui("bag.need_gender", string.Join("、", gender.Genders.Select(g => FormatterTextCn.GetGenderNameCn(g, _session.Display))));
                    }
                    break;
            }
        }

        return null;
    }

    private double ResolveRequirementStatValue(CharacterInstance target, StatType statType) =>
        Config.ItemRequirementStatSource switch
        {
            ItemRequirementStatSource.Final => target.GetStat(statType),
            ItemRequirementStatSource.Base => target.GetBaseStat(statType),
            _ => throw new InvalidOperationException(
                $"Unsupported item requirement stat source: {Config.ItemRequirementStatSource}"),
        };

    private EffectTargetAnalysis AnalyzeEffectTargets(
        IReadOnlyList<ItemUseEffectDefinition> effects,
        CharacterInstance target)
    {
        var externalSkillIds = new HashSet<string>(StringComparer.Ordinal);
        var internalSkillIds = new HashSet<string>(StringComparer.Ordinal);
        var newExternalSkillCount = 0;
        var newInternalSkillCount = 0;
        var specialSkillIds = new HashSet<string>(StringComparer.Ordinal);
        var talentIds = new HashSet<string>(StringComparer.Ordinal);
        var simulatedBaseStats = new Dictionary<StatType, long>();
        var applicableEffects = new List<ItemUseEffectDefinition>();
        var skippedEffects = new List<ItemUseEffectDefinition>();
        var requiredTalentPoints = 0;

        foreach (var effect in effects)
        {
            switch (effect)
            {
                case ForgetSkillItemUseEffectDefinition:
                    if (!_session.CharacterService.GetForgettableSkills(target).Any())
                    {
                        return EffectTargetAnalysis.Failed(_session.Display.Ui("bag.no_skill"));
                    }
                    applicableEffects.Add(effect);
                    break;
                case GrantExternalSkillItemUseEffectDefinition externalSkill:
                {
                    if (!externalSkillIds.Add(externalSkill.SkillId))
                    {
                        return EffectTargetAnalysis.Failed(_session.Display.Ui("bag.duplicate_external"));
                    }

                    var currentLevel = target.GetExternalSkillLevel(externalSkill.SkillId);
                    if (currentLevel is not null &&
                        currentLevel.Value >= ResolveExternalSkillBookMaxLevel(externalSkill))
                    {
                        skippedEffects.Add(effect);
                        break;
                    }

                    if (currentLevel is null)
                    {
                        newExternalSkillCount++;
                    }
                    applicableEffects.Add(effect);
                    break;
                }
                case GrantInternalSkillItemUseEffectDefinition internalSkill:
                {
                    if (!internalSkillIds.Add(internalSkill.SkillId))
                    {
                        return EffectTargetAnalysis.Failed(_session.Display.Ui("bag.duplicate_internal"));
                    }

                    var currentLevel = target.GetInternalSkillLevel(internalSkill.SkillId);
                    if (currentLevel is not null &&
                        currentLevel.Value >= ResolveInternalSkillBookMaxLevel(internalSkill))
                    {
                        skippedEffects.Add(effect);
                        break;
                    }

                    if (currentLevel is null)
                    {
                        newInternalSkillCount++;
                    }
                    applicableEffects.Add(effect);
                    break;
                }
                case GrantSpecialSkillItemUseEffectDefinition specialSkill:
                    if (!specialSkillIds.Add(specialSkill.SkillId))
                    {
                        return EffectTargetAnalysis.Failed(_session.Display.Ui("bag.duplicate_special"));
                    }
                    if (target.GetSpecialSkills().Any(skill =>
                            string.Equals(skill.Definition.Id, specialSkill.SkillId, StringComparison.Ordinal)))
                    {
                        skippedEffects.Add(effect);
                        break;
                    }
                    applicableEffects.Add(effect);
                    break;
                case GrantTalentItemUseEffectDefinition talent:
                    if (!talentIds.Add(talent.TalentId))
                    {
                        return EffectTargetAnalysis.Failed(_session.Display.Ui("bag.duplicate_talent"));
                    }
                    if (target.HasTalent(talent.TalentId))
                    {
                        skippedEffects.Add(effect);
                        break;
                    }
                    requiredTalentPoints = checked(
                        requiredTalentPoints + _session.ContentRepository.GetTalent(talent.TalentId).Point);
                    applicableEffects.Add(effect);
                    break;
                case AddStatsItemUseEffectDefinition addStats:
                    foreach (var (statType, value) in addStats.Values)
                    {
                        var currentValue = simulatedBaseStats.TryGetValue(statType, out var simulatedValue)
                            ? simulatedValue
                            : target.GetBaseStat(statType);
                        var result = currentValue + value;
                        if (result < 0)
                        {
                            return EffectTargetAnalysis.Failed(_session.Display.Ui("bag.stat_low", FormatStatName(statType)));
                        }
                        if (result > int.MaxValue)
                        {
                            return EffectTargetAnalysis.Failed(_session.Display.Ui("bag.stat_high", FormatStatName(statType)));
                        }

                        simulatedBaseStats[statType] = result;
                    }
                    applicableEffects.Add(effect);
                    break;
                case ReduceMaxResourceRatioItemUseEffectDefinition reduction:
                {
                    var currentValue = simulatedBaseStats.TryGetValue(reduction.StatId, out var simulatedValue)
                        ? simulatedValue
                        : target.GetBaseStat(reduction.StatId);
                    simulatedBaseStats[reduction.StatId] = currentValue - (long)(currentValue * reduction.Ratio);
                    applicableEffects.Add(effect);
                    break;
                }
                default:
                    applicableEffects.Add(effect);
                    break;
            }
        }

        if (applicableEffects.Count == 0)
        {
            return EffectTargetAnalysis.Failed(_session.Display.Ui("bag.no_new_effects"));
        }
        if (newExternalSkillCount > 0 &&
            target.GetExternalSkills().Count + newExternalSkillCount > _session.CharacterService.Capacity(target).External)
        {
            return EffectTargetAnalysis.Failed(_session.Display.Ui("bag.external_full"));
        }
        if (newInternalSkillCount > 0 &&
            target.GetInternalSkills().Count + newInternalSkillCount > _session.CharacterService.Capacity(target).Internal)
        {
            return EffectTargetAnalysis.Failed(_session.Display.Ui("bag.internal_full"));
        }
        if (requiredTalentPoints > 0)
        {
            var spentPoints = CharacterService.GetSpentTalentPoints(target);
            var capacity = _session.CharacterService.GetTalentPointCapacity(target);
            if (spentPoints + requiredTalentPoints > capacity)
            {
                return EffectTargetAnalysis.Failed(_session.Display.Ui("bag.points", requiredTalentPoints));
            }
        }

        return EffectTargetAnalysis.Succeeded(applicableEffects, skippedEffects);
    }

    private int ResolveExternalSkillBookMaxLevel(GrantExternalSkillItemUseEffectDefinition effect) =>
        ResolveSkillBookMaxLevel(effect.Level, SkillMaxLevelPolicy.GetExternalSkillMaxLevel(effect.SkillId));

    private int ResolveInternalSkillBookMaxLevel(GrantInternalSkillItemUseEffectDefinition effect) =>
        ResolveSkillBookMaxLevel(effect.Level, SkillMaxLevelPolicy.GetInternalSkillMaxLevel(effect.SkillId));

    private int ResolveSkillBookMaxLevel(int? bookLevel, int currentMaxLevel)
    {
        if (Config.IgnoreSkillBookLevelLimit || bookLevel is null)
        {
            return currentMaxLevel;
        }

        return Math.Min(bookLevel.Value, currentMaxLevel);
    }

    private string FormatStatName(StatType statType) => _session.Display.Stat(statType);

    private enum ItemUseKind
    {
        Equipment,
        Effects,
    }

    private sealed record ItemUseSupport(
        bool IsSupported,
        ItemUseKind Kind,
        string Message,
        IReadOnlyList<ItemUseEffectDefinition> Effects)
    {
        public static ItemUseSupport Supported(
            ItemUseKind kind,
            string message,
            IReadOnlyList<ItemUseEffectDefinition> effects) =>
            new(true, kind, message, effects);

        public static ItemUseSupport Unsupported(string message) =>
            new(false, default, message, []);
    }

    private sealed record EffectTargetAnalysis(
        string? Failure,
        IReadOnlyList<ItemUseEffectDefinition> ApplicableEffects,
        IReadOnlyList<ItemUseEffectDefinition> SkippedEffects)
    {
        public static EffectTargetAnalysis AllApplicable(IReadOnlyList<ItemUseEffectDefinition> effects) =>
            new(null, effects, []);

        public static EffectTargetAnalysis Succeeded(
            IReadOnlyList<ItemUseEffectDefinition> applicableEffects,
            IReadOnlyList<ItemUseEffectDefinition> skippedEffects) =>
            new(null, applicableEffects, skippedEffects);

        public static EffectTargetAnalysis Failed(string failure) =>
            new(failure, [], []);
    }
}

public sealed record ItemUseAnalysis(
    bool IsSupported,
    string Message,
    IReadOnlyList<ItemUseTargetCandidate> Targets);

public sealed record ItemUseTargetCandidate(
    string CharacterId,
    bool CanUse,
    string Reason,
    IReadOnlyList<ItemUseEffectDefinition> SkippedEffects)
{
    public bool RequiresConfirmation => CanUse && SkippedEffects.Count > 0;

    public static ItemUseTargetCandidate Enabled(
        string characterId,
        IReadOnlyList<ItemUseEffectDefinition>? skippedEffects = null) =>
        new(characterId, true, string.Empty, skippedEffects ?? []);

    public static ItemUseTargetCandidate Disabled(string characterId, string reason) =>
        new(characterId, false, reason, []);
}

public sealed record ItemUseResult(
    bool Success,
    string Message)
{
    public static ItemUseResult Succeeded(string message = "") => new(true, message);

    public static ItemUseResult Failed(string message) => new(false, message);
}

public sealed record ItemUseBatchResult(int UsedQuantity, string Message)
{
    public bool Success => UsedQuantity > 0;
}
