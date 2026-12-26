using System.Collections.ObjectModel;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Affix;

public abstract record AffixOrigin
{
    public abstract int LayerOrder { get; }
}

public sealed record CharacterAffixOrigin(ProviderKind ProviderKind, string SourceId) : AffixOrigin
{
    public override int LayerOrder => 0;
}

public sealed record BuffAffixOrigin(string BuffId, long AppliedAtActionSerial) : AffixOrigin
{
    internal BattleBuffInstance? Instance { get; init; }
    public override int LayerOrder => 1;
}

public sealed record ScopedEffectAffixOrigin(string EffectId, long InstanceSequence) : AffixOrigin
{
    public override int LayerOrder => 2;
}

public sealed record ActiveAffixEntry(
    AffixDefinition Definition,
    AffixOrigin Origin,
    BattleUnit? Provider = null,
    int SourceLevel = 1,
    int AffixOrder = 0,
    long SourceSequence = 0);

public sealed record ActiveHookEntry(
    HookAffix Hook,
    AffixOrigin Origin,
    BattleUnit? Provider,
    int SourceLevel,
    int AffixOrder,
    long SourceSequence)
{
    internal BattleBuffInstance? BuffInstance { get; init; }
}

public sealed class AffixProjection
{
    public static AffixProjection Empty { get; } = new(
        new HashSet<TraitId>(),
        new ReadOnlyDictionary<HookTiming, IReadOnlyList<ActiveHookEntry>>(new Dictionary<HookTiming, IReadOnlyList<ActiveHookEntry>>()),
        new ReadOnlyDictionary<StatType, ModifierBucket>(new Dictionary<StatType, ModifierBucket>()),
        new ReadOnlyDictionary<string, ModifierBucket>(new Dictionary<string, ModifierBucket>()),
        new ReadOnlyDictionary<WeaponType, ModifierBucket>(new Dictionary<WeaponType, ModifierBucket>()),
        [],
        new ReadOnlyDictionary<string, ModifierBucket>(new Dictionary<string, ModifierBucket>()));

    public AffixProjection(
        IReadOnlySet<TraitId> traits,
        IReadOnlyDictionary<HookTiming, IReadOnlyList<ActiveHookEntry>> hooksByTiming,
        IReadOnlyDictionary<StatType, ModifierBucket> statModifierBuckets,
        IReadOnlyDictionary<string, ModifierBucket> skillModifierBuckets,
        IReadOnlyDictionary<WeaponType, ModifierBucket> weaponModifierBuckets,
        IReadOnlyList<SkillTargetingModifierAffix> targetingModifiers,
        IReadOnlyDictionary<string, ModifierBucket> legendChanceModifierBuckets,
        double legendChanceBonus = 0d)
    {
        Traits = traits;
        HooksByTiming = hooksByTiming;
        StatModifierBuckets = statModifierBuckets;
        SkillModifierBuckets = skillModifierBuckets;
        WeaponModifierBuckets = weaponModifierBuckets;
        TargetingModifiers = targetingModifiers;
        LegendChanceBonus = legendChanceBonus;
        LegendChanceModifierBuckets = legendChanceModifierBuckets;
    }

    public IReadOnlySet<TraitId> Traits { get; }
    public IReadOnlyDictionary<HookTiming, IReadOnlyList<ActiveHookEntry>> HooksByTiming { get; }
    public IReadOnlyDictionary<StatType, ModifierBucket> StatModifierBuckets { get; }
    public IReadOnlyDictionary<string, ModifierBucket> SkillModifierBuckets { get; }
    public IReadOnlyDictionary<WeaponType, ModifierBucket> WeaponModifierBuckets { get; }
    public IReadOnlyList<SkillTargetingModifierAffix> TargetingModifiers { get; }
    public double LegendChanceBonus { get; }
    public IReadOnlyDictionary<string, ModifierBucket> LegendChanceModifierBuckets { get; }

    public int ResolveTargeting(SkillInstance skill, SkillTargetingField field, int baseValue)
    {
        double value = baseValue;
        foreach (var modifier in TargetingModifiers)
        {
            if (modifier.Field != field || !modifier.Matches(skill)) continue;
            value = ModifierBucket.Empty.Apply(modifier.Value).Evaluate(value);
        }
        return (int)Math.Clamp(Math.Round(value), 0d, int.MaxValue);
    }
}

public sealed class CharacterProjection
{
    public static CharacterProjection Empty { get; } = new(
        AffixProjection.Empty,
        new HashSet<TalentDefinition>(),
        null);

    public CharacterProjection(
        AffixProjection affixes,
        IReadOnlySet<TalentDefinition> candidateTalents,
        string? resolvedModelId)
    {
        Affixes = affixes;
        CandidateTalents = candidateTalents;
        ResolvedModelId = resolvedModelId;
    }

    public AffixProjection Affixes { get; }
    public IReadOnlySet<TalentDefinition> CandidateTalents { get; }
    public string? ResolvedModelId { get; }
}
