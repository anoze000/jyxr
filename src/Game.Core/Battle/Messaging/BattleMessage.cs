using System.Globalization;
using System.Text.Json.Serialization;
using Game.Core.Affix;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public abstract record BattleMessage(string UnitId, HookTiming? Timing = null);

public sealed record BattleFact : BattleMessage
{
    public BattleFact(
        BattleFactKind kind,
        string unitId,
        HookTiming? timing = null,
        string? detail = null,
        BattleSkillCastInfo? skillCast = null,
        BattleDamageEvent? damage = null,
        BattleRestRecovery? rest = null,
        BattleSkillExperienceEvent? skillExperience = null,
        BattleCharacterExperienceEvent? characterExperience = null,
        BattleLifestealEvent? lifesteal = null,
        BattleBuffReductionEvent? buffReduction = null,
        BattleResourceChange? resource = null,
        BattleAbilityUsage? abilityUsage = null,
        GridPosition? effectDestination = null)
        : base(unitId, timing)
    {
        Kind = kind;
        Detail = detail;
        SkillCast = skillCast;
        Damage = damage;
        Rest = rest;
        SkillExperience = skillExperience;
        CharacterExperience = characterExperience;
        Lifesteal = lifesteal;
        BuffReduction = buffReduction;
        Resource = resource;
        AbilityUsage = abilityUsage;
        EffectDestination = effectDestination;
    }

    public BattleFactKind Kind { get; }
    public string? Detail { get; }
    public BattleSkillCastInfo? SkillCast { get; }
    public BattleDamageEvent? Damage { get; }
    public BattleRestRecovery? Rest { get; }
    public BattleSkillExperienceEvent? SkillExperience { get; }
    public BattleCharacterExperienceEvent? CharacterExperience { get; }
    public BattleLifestealEvent? Lifesteal { get; }
    public BattleBuffReductionEvent? BuffReduction { get; }
    public BattleResourceChange? Resource { get; }
    public BattleAbilityUsage? AbilityUsage { get; }
    public GridPosition? EffectDestination { get; }

    internal static string FormatAmount(int amount, string? source = null) =>
        source is null
            ? amount.ToString(CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"{source}:{amount}");
}

public sealed record BattleCue : BattleMessage
{
    public BattleCue(
        BattleCueKind kind,
        string unitId,
        HookTiming? timing = null,
        BattleSpeechCue? speech = null,
        BattleFloatTextCue? floatText = null)
        : base(unitId, timing)
    {
        Kind = kind;
        Speech = speech;
        FloatText = floatText;
    }

    public BattleCueKind Kind { get; }
    public BattleSpeechCue? Speech { get; }
    public BattleFloatTextCue? FloatText { get; }
}

public sealed record BattleTrace : BattleMessage
{
    public BattleTrace(
        BattleTraceKind kind,
        string unitId,
        HookTiming? timing = null,
        IReadOnlyList<string>? hookLabels = null,
        BattleExecutionScope? executionScope = null)
        : base(unitId, timing)
    {
        Kind = kind;
        HookLabels = hookLabels;
        ExecutionScope = executionScope;
    }

    public BattleTraceKind Kind { get; }
    public IReadOnlyList<string>? HookLabels { get; }
    public BattleExecutionScope? ExecutionScope { get; }
}

public enum BattleFactKind
{
    ActionStarted,
    ActionSkipped,
    Moved,
    MovementRolledBack,
    SkillCast,
    SkillCooldownsReset,
    Damaged,
    ItemUsed,
    Rested,
    ActionEnded,
    BuffApplied,
    BuffResisted,
    BuffRemoved,
    BuffReduced,
    Healed,
    Lifesteal,
    MpDamaged,
    MpRecovered,
    RageChanged,
    ActionGaugeChanged,
    DefeatPrevented,
    UnitDefeated,
    ScopedEffectGranted,
    ScopedEffectRemoved,
    SkillLeveledUp,
    CharacterLeveledUp,
    MpSpent,
    AbilityUsed,
}

public enum BattleCueKind
{
    SpeechRequested,
    FloatTextRequested,
}

public enum BattleTraceKind
{
    HooksTriggered,
}

public sealed record BattleSpeechCue(string Text);
public sealed record BattleResourceChange(int Delta, int Current, string? AbilityId = null);
public sealed record BattleAbilityUsage(string AbilityId, int Count);
public sealed record BattleBuffReductionEvent(
    string BuffId,
    int LevelReduction,
    int DurationReduction,
    int RemainingLevel,
    int RemainingDuration);
public enum BattleFloatTextTarget
{
    [JsonStringEnumMemberName("owner")]
    Owner,
    [JsonStringEnumMemberName("source")]
    Source,
    [JsonStringEnumMemberName("target")]
    Target,
}
public sealed record BattleFloatTextDefinition
{
    public BattleFloatTextTarget Target { get; init; } = BattleFloatTextTarget.Owner;
    public required string Text { get; init; }
    public BattleFloatTextStyle Style { get; init; } = BattleFloatTextStyle.Normal;
}
public sealed record BattleFloatTextCue(string Text, BattleFloatTextStyle Style = BattleFloatTextStyle.Normal);
public enum BattleFloatTextStyle
{
    Normal,
    Critical,
    Recovery,
    Mana,
    Energy,
    Beneficial,
    Harmful,
    Special,
}
public sealed record BattleDamageEvent(
    int Amount,
    bool IsCritical = false,
    string? SourceUnitId = null,
    BattleDamageOrigin Origin = BattleDamageOrigin.Skill,
    string? SkillId = null);
public sealed record BattleLifestealEvent(int Amount);
public sealed record BattleSkillExperienceEvent(string SkillId, string SkillName, SkillKind SkillKind, int AddedExperience, int OldLevel, int NewLevel);
public sealed record BattleCharacterExperienceEvent(string CharacterId, string CharacterName, int AddedExperience, int OldLevel, int NewLevel);
