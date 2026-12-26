using System.Text.Json.Serialization;
using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Affix;

public interface IAffixProvider
{
    ProviderKind ProviderKind { get; }

    IReadOnlyList<AffixDefinition> Affixes { get; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(StatModifierAffix), "stat_modifier")]
[JsonDerivedType(typeof(GrantTalentAffix), "grant_talent")]
[JsonDerivedType(typeof(GrantModelAffix), "grant_model")]
[JsonDerivedType(typeof(SkillBonusModifierAffix), "skill_bonus_modifier")]
[JsonDerivedType(typeof(WeaponBonusModifierAffix), "weapon_bonus_modifier")]
[JsonDerivedType(typeof(LegendSkillChanceModifierAffix), "legend_skill_chance_modifier")]
[JsonDerivedType(typeof(BuffLevelStatModifierAffix), "buff_level_stat_modifier")]
[JsonDerivedType(typeof(SkillTargetingModifierAffix), "skill_targeting_modifier")]
[JsonDerivedType(typeof(HookAffix), "hook")]
[JsonDerivedType(typeof(TraitAffix), "trait")]
public abstract record AffixDefinition
{
    [JsonIgnore]
    public ProviderKind SourceKind { get; internal init; } = ProviderKind.Other;

    [JsonIgnore]
    public string SourceId { get; internal init; } = "";

    [JsonIgnore]
    public int SourceAffixOrder { get; internal init; }

    public virtual void Resolve(IContentRepository contentRepository)
    {
    }
}

public sealed record SkillAffixDefinition(
    AffixDefinition Effect,
    int MinimumLevel = 1,
    bool RequiresEquippedInternalSkill = false);

public sealed record StatModifierAffix(StatType Stat, ModifierValue Value) : AffixDefinition;

public sealed record GrantTalentAffix(string TalentId) : AffixDefinition
{
    [JsonIgnore]
    public TalentDefinition Talent { get; private set; } = null!;

    public override void Resolve(IContentRepository contentRepository)
    {
        Talent = contentRepository.GetTalent(TalentId);
    }
}

public sealed record GrantModelAffix(string ModelId, int Priority, string Description = "") : AffixDefinition;

public sealed record SkillBonusModifierAffix(string SkillId, ModifierValue Value) : AffixDefinition;

public sealed record WeaponBonusModifierAffix(WeaponType WeaponType, ModifierValue Value) : AffixDefinition;

public sealed record LegendSkillChanceModifierAffix(string SkillId, ModifierValue Value) : AffixDefinition;

public sealed record BuffLevelStatModifierAffix(
    StatType Stat,
    double AddBase = 0d,
    double AddPerLevel = 0d,
    double MulPerLevel = 0d) : AffixDefinition;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SkillSelectorDefinition(
    string? SourceSkillId = null,
    WeaponType? WeaponType = null,
    SkillKind? SkillKind = null,
    SkillSourceKind? SourceKind = null)
{
    public bool Matches(SkillInstance skill) =>
        (SourceSkillId is null || skill.SourceSkillId == SourceSkillId) &&
        (WeaponType is null || skill.WeaponType == WeaponType) &&
        (SkillKind is null || skill.SkillKind == SkillKind) &&
        (SourceKind is null || skill.SourceKind == SourceKind);
}

public sealed record SkillTargetingModifierAffix(
    string? SourceSkillId,
    SkillTargetingField Field,
    ModifierValue Value,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    SkillSelectorDefinition? Selector = null) : AffixDefinition
{
    public bool Matches(SkillInstance skill) =>
        (SourceSkillId is null || skill.SourceSkillId == SourceSkillId) &&
        (Selector?.Matches(skill) ?? true);

    public override void Resolve(IContentRepository contentRepository)
    {
        if (!Enum.IsDefined(Field) || !Enum.IsDefined(Value.Op) || !double.IsFinite(Value.Delta) ||
            Selector?.WeaponType is { } weapon && !Enum.IsDefined(weapon) ||
            Selector?.SkillKind is { } kind && !Enum.IsDefined(kind) ||
            Selector?.SourceKind is { } source && !Enum.IsDefined(source))
            throw new InvalidOperationException("Skill targeting modifier has an invalid field, selector or value.");
        if (SourceSkillId is not null && Selector?.SourceSkillId is not null)
            throw new InvalidOperationException("Specify the source skill only once in a targeting modifier.");
        var id = SourceSkillId ?? Selector?.SourceSkillId;
        if (id is null) return;

        if (string.IsNullOrWhiteSpace(id) ||
            (!contentRepository.TryGetExternalSkill(id, out _) &&
            !contentRepository.TryGetInternalSkill(id, out _) &&
            !contentRepository.TryGetSpecialSkill(id, out _)))
        {
            throw new InvalidOperationException(
                $"Skill targeting modifier references missing source skill '{id}'.");
        }
    }
}

public sealed record HookContinuation
{
    public int Minimum { get; init; } = 1;
    public string Counter { get; init; } = "";
    public int? Limit { get; init; }
    public IReadOnlyList<BattleEffectDefinition> OnSuccess { get; init; } = [];
    public IReadOnlyList<BattleEffectDefinition> OnMiss { get; init; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<BattleEffectDefinition>? OnZero { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CheckOnly { get; init; }

    public string UsageKey() => $"hook:success:{Counter}";

    public int? RemainingUses(BattleUnit unit) =>
        Limit is int limit ? Math.Max(0, limit - unit.GetAbilityUsageCount(UsageKey())) : null;

    public IEnumerable<BattleEffectDefinition> FollowUps() => OnSuccess.Concat(OnMiss).Concat(OnZero ?? []);

    public void Validate(HookAffix hook)
    {
        if (Counter == null || Counter.Trim() != Counter || Limit is <= 0 || (Limit == null) != (Counter == ""))
            throw new InvalidOperationException("后继次数需要同时声明计数键和正上限。");
        if (hook.Effects is not [var main] || Minimum <= 0 || OnSuccess == null || OnMiss == null)
            throw new InvalidOperationException("分支需要一个主效果、正阈值和有效的后继列表。");
        int count = OnSuccess.Count + OnMiss.Count + (OnZero?.Count ?? 0);
        if (CheckOnly ? count != 0 || OnZero != null : count is < 1 or > 8)
            throw new InvalidOperationException("分支需要一至八个后继；checkOnly 仅判定实得，不允许后继。");
        if (hook.Timing == HookTiming.BeforeDefeated)
        {
            if (main is not (CustomBattleEffectDefinition or LethalGuardEffect) || Minimum != 1 || OnMiss.Count != 0 || OnZero != null)
                throw new InvalidOperationException("防败只能在接管成功后执行后继。");
        }
        else if (main is LethalGuardEffect && (Minimum != 1 || OnMiss.Count != 0 || OnZero != null))
            throw new InvalidOperationException("致命保护只能在成功后执行后继。");
        else if (main is InterceptHpEffect intercept)
        {
            if (hook.Timing != HookTiming.BeforeDamageApplied || Minimum != 1 ||
                intercept.Below is < 1 or > 10000 || intercept.Damage < 0 || intercept.Offset < 0 ||
                OnMiss.Any(x => x is NotifyFormEffect) || OnZero?.Any(x => x is NotifyFormEffect) == true)
                throw new InvalidOperationException("血线干预需要有效比例、伤害、偏移及成功分支。");
        }
        else if (main is not (ApplyBuffBattleEffectDefinition or RemoveBuffBattleEffectDefinition or
            AddHpBattleEffectDefinition or AddMpBattleEffectDefinition or AddRageBattleEffectDefinition or
            SettlementEffect or ReactionStrikeBattleEffectDefinition or ReviveEffect or LethalGuardEffect or CooldownEffect))
            throw new InvalidOperationException("主效果无法报告实得量。");
        foreach (var next in FollowUps())
            if (next is not (ApplyBuffBattleEffectDefinition or RemoveBuffBattleEffectDefinition or
                AddHpBattleEffectDefinition or AddMpBattleEffectDefinition or AddRageBattleEffectDefinition or
                AddActionGaugeBattleEffectDefinition or RemoveNegativeBuffsBattleEffectDefinition or
                RemovePositiveBuffsBattleEffectDefinition or NotifyFormEffect or ReactionStrikeBattleEffectDefinition) || !BattleEffectTimingPolicy.Supports(hook.Timing, next))
                throw new InvalidOperationException("当前时机不能使用该后继效果。");
    }
}

public sealed record HookAffix : AffixDefinition
{
    public required HookTiming Timing { get; init; }

    public int Priority { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WindowKey { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExclusiveGroup { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HookContinuation? Continuation { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BattleEventRule? EventRule { get; init; }

    public IReadOnlyList<BattleHookConditionDefinition> Conditions { get; init; } = [];

    public IReadOnlyList<BattleEffectDefinition> Effects { get; init; } = [];

    public BattleFloatTextDefinition? FloatText { get; init; }

    public BattleSpeechDefinition? Speech { get; init; }

    public override void Resolve(IContentRepository contentRepository)
    {
        Continuation?.Validate(this);
        foreach (var effect in Continuation is { } branch
            ? Effects.Concat(branch.FollowUps()) : Effects)
        {
            effect.Resolve(contentRepository);
        }
    }
}

public sealed record TraitAffix(
    TraitId TraitId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? LegendChanceBonus = null) : AffixDefinition
{
    public override void Resolve(IContentRepository contentRepository)
    {
        if (LegendChanceBonus is { } bonus &&
            (TraitId != TraitId.BroadLearning || !double.IsFinite(bonus) || bonus < 0d))
            throw new InvalidOperationException("legendChanceBonus requires BroadLearning and a nonnegative finite bonus.");
    }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(BattleConditionGroup), "condition_group")]
[JsonDerivedType(typeof(BattleUnitCountCondition), "unit_count")]
[JsonDerivedType(typeof(BattleSuccessCountCondition), "success_count")]
[JsonDerivedType(typeof(ChanceBattleHookConditionDefinition), "chance")]
[JsonDerivedType(typeof(UnitLevelChanceBattleHookConditionDefinition), "unit_level_chance")]
[JsonDerivedType(typeof(DamagePositiveBattleHookConditionDefinition), "damage_positive")]
[JsonDerivedType(typeof(ContextBuffIdBattleHookConditionDefinition), "context_buff_id")]
[JsonDerivedType(typeof(ContextBuffNegativeBattleHookConditionDefinition), "context_buff_negative")]
[JsonDerivedType(typeof(ContextUnitHpRatioBattleHookConditionDefinition), "context_unit_hp_ratio")]
[JsonDerivedType(typeof(ContextUnitEffectiveTalentBattleHookConditionDefinition), "context_unit_effective_talent")]
[JsonDerivedType(typeof(ContextUnitEquippedInternalSkillBattleHookConditionDefinition), "context_unit_equipped_internal_skill")]
[JsonDerivedType(typeof(ContextUnitRelationBattleHookConditionDefinition), "context_unit_relation")]
[JsonDerivedType(typeof(ContextUnitRoleBattleHookConditionDefinition), "context_unit_role")]
[JsonDerivedType(typeof(ContextUnitGenderBattleHookConditionDefinition), "context_unit_gender")]
[JsonDerivedType(typeof(ContextHitStateBattleHookConditionDefinition), "context_hit_state")]
[JsonDerivedType(typeof(ContextSkillSourceIdBattleHookConditionDefinition), "context_skill_source_id")]
[JsonDerivedType(typeof(ContextSkillNameEqualsBattleHookConditionDefinition), "context_skill_name_equals")]
[JsonDerivedType(typeof(ContextSkillNameContainsBattleHookConditionDefinition), "context_skill_name_contains")]
[JsonDerivedType(typeof(ContextSkillKindBattleHookConditionDefinition), "context_skill_kind")]
[JsonDerivedType(typeof(ContextSkillWeaponTypeBattleHookConditionDefinition), "context_skill_weapon_type")]
[JsonDerivedType(typeof(ContextRecoveryKindBattleHookConditionDefinition), "context_recovery_kind")]
public abstract record BattleHookConditionDefinition;

public sealed record ChanceBattleHookConditionDefinition(double Value) : BattleHookConditionDefinition;

public sealed record UnitLevelChanceBattleHookConditionDefinition(
    double BaseValue,
    double ValuePerLevel,
    double MaxValue = 1d) : BattleHookConditionDefinition;

public sealed record DamagePositiveBattleHookConditionDefinition : BattleHookConditionDefinition;

public sealed record ContextBuffIdBattleHookConditionDefinition(string BuffId) : BattleHookConditionDefinition
{
    public string? RemovalReason { get; init; }
}

public sealed record ContextBuffNegativeBattleHookConditionDefinition : BattleHookConditionDefinition;

public sealed record ContextUnitHpRatioBattleHookConditionDefinition(
    double? MinExclusive = null,
    double? MaxInclusive = null) : BattleHookConditionDefinition
{
    public double? MinInclusive { get; init; }

    public double? MaxExclusive { get; init; }
}

public sealed record ContextUnitEffectiveTalentBattleHookConditionDefinition(
    IReadOnlyList<string> TalentIds) : BattleHookConditionDefinition;

public sealed record ContextUnitEquippedInternalSkillBattleHookConditionDefinition(
    IReadOnlyList<string> InternalSkillIds) : BattleHookConditionDefinition;

public sealed record ContextUnitRelationBattleHookConditionDefinition(
    BattleHookContextUnitRole Role,
    BattleHookRelation Relation) : BattleHookConditionDefinition;

public sealed record ContextUnitRoleBattleHookConditionDefinition(BattleHookContextUnitRole Role) : BattleHookConditionDefinition;

public sealed record ContextUnitGenderBattleHookConditionDefinition(
    BattleHookContextUnitRole Role,
    IReadOnlyList<CharacterGender> Genders) : BattleHookConditionDefinition;

public sealed record ContextHitStateBattleHookConditionDefinition(
    BattleHitState State) : BattleHookConditionDefinition;

public sealed record ContextSkillSourceIdBattleHookConditionDefinition(
    IReadOnlyList<string> SourceSkillIds) : BattleHookConditionDefinition;

public sealed record ContextSkillNameEqualsBattleHookConditionDefinition(
    IReadOnlyList<string> Values) : BattleHookConditionDefinition;

public sealed record ContextSkillNameContainsBattleHookConditionDefinition(
    IReadOnlyList<string> Values) : BattleHookConditionDefinition;

public sealed record ContextSkillKindBattleHookConditionDefinition(
    IReadOnlyList<SkillKind> Kinds) : BattleHookConditionDefinition;

public sealed record ContextSkillWeaponTypeBattleHookConditionDefinition(
    IReadOnlyList<WeaponType> WeaponTypes) : BattleHookConditionDefinition;

public sealed record ContextRecoveryKindBattleHookConditionDefinition(
    BattleRecoveryKind Kind) : BattleHookConditionDefinition;

public enum BattleHookRounding
{
    Truncate,
    Floor,
    Ceiling,
    Round
}

public sealed record ModifyDamageBattleHookEffectDefinition(
    ModifierOp Op,
    double Delta = 0d,
    double DeltaPerBuffLevel = 0d,
    BattleHookRounding Rounding = BattleHookRounding.Truncate) : BattleEffectDefinition;

public sealed record ModifyDamageContextBattleHookEffectDefinition(
    BattleDamageContextField Field,
    ModifierOp Op,
    double Delta = 0d,
    double DeltaPerUnitLevel = 0d,
    double DeltaPerBuffLevel = 0d,
    double? DeltaPowerBasePerBuffLevel = null,
    double? DeltaMin = null,
    double? DeltaMax = null) : BattleEffectDefinition;

public sealed record ModifyMpCostBattleHookEffectDefinition(
    ModifierOp Op,
    double Delta = 0d,
    double DeltaPerBuffLevel = 0d,
    BattleHookRounding Rounding = BattleHookRounding.Ceiling) : BattleEffectDefinition;

public sealed record ModifyRecoveryBattleHookEffectDefinition(
    ModifierOp Op,
    double Delta = 0d,
    double DeltaPerBuffLevel = 0d,
    BattleHookRounding Rounding = BattleHookRounding.Truncate) : BattleEffectDefinition;

public sealed record SetHitSuccessBattleHookEffectDefinition : BattleEffectDefinition;

public sealed record StrengthenContextBuffBattleHookEffectDefinition(
    int LevelDelta = 0,
    int TurnDelta = 0) : BattleEffectDefinition;
