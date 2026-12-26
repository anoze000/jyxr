using Game.Core.Affix;
using Game.Core.Model;

namespace Game.Core.Battle;

public sealed class BattleEffectProjectionResolver(BattleState state)
{
    public AffixProjection GetEffectiveProjection(BattleUnit unit) => GetEffectiveProjection(unit, false);

    internal AffixProjection GetEffectiveProjection(BattleUnit unit, bool returning)
    {
        var baseProjection = unit.Character.Projection.Affixes;
        if (state.ScopedEffects.Instances.Count == 0)
            return unit.ActiveBuffs.Count == 0
                ? baseProjection
                : AffixProjectionCombiner.Combine(baseProjection, unit.GetLocalBattleProjection());
        return AffixProjectionCombiner.Combine(
            baseProjection, unit.GetLocalBattleProjection(), state.ScopedEffects.ResolveProjection(state, unit, returning));
    }

    public double GetStat(BattleUnit unit, StatType stat) =>
        unit.Character.ProjectStat(stat, GetEffectiveProjection(unit), unit, null);

    public double GetWeaponBonus(BattleUnit unit, WeaponType weaponType, double baseValue) =>
        GetBucket(GetEffectiveProjection(unit).WeaponModifierBuckets, weaponType).Evaluate(baseValue);

    public bool HasTrait(BattleUnit unit, TraitId trait) => GetEffectiveProjection(unit).Traits.Contains(trait);

    // Skip merging all stat buckets for opt-in timings absent from the battle.
    internal bool HasHooks(BattleUnit unit, HookTiming timing) =>
        unit.Character.Projection.Affixes.HooksByTiming.ContainsKey(timing) ||
        unit.ActiveBuffs.Count != 0 && unit.GetLocalBattleProjection().HooksByTiming.ContainsKey(timing) ||
        state.ScopedEffects.Instances.Count != 0 &&
        state.ScopedEffects.ResolveProjection(state, unit).HooksByTiming.ContainsKey(timing);

    public IReadOnlyList<ActiveHookEntry> GetHooks(BattleUnit unit, HookTiming timing)
    {
        if (!GetEffectiveProjection(unit).HooksByTiming.TryGetValue(timing, out var hooks)) return [];
        return hooks.Select(entry =>
        {
            if (entry.Origin is not BuffAffixOrigin origin) return entry;
            var buff = origin.Instance ?? unit.Buffs.FirstOrDefault(b => b.Definition.Id == origin.BuffId &&
                b.AppliedAtActionSerial == origin.AppliedAtActionSerial);
            return entry with { Provider = state.TryGetUnit(buff?.SourceUnitId ?? unit.Id), BuffInstance = buff };
        }).ToList();
    }

    private static ModifierBucket GetBucket<TKey>(IReadOnlyDictionary<TKey, ModifierBucket> buckets, TKey key)
        where TKey : notnull => buckets.TryGetValue(key, out var bucket) ? bucket : ModifierBucket.Empty;
}

internal static class AffixProjectionCombiner
{
    public static AffixProjection Combine(params AffixProjection[] projections)
    {
        var hooks = projections.SelectMany(static value => value.HooksByTiming)
            .GroupBy(static pair => pair.Key)
            .ToDictionary(static group => group.Key, static group => (IReadOnlyList<ActiveHookEntry>)group.SelectMany(static pair => pair.Value).ToList());
        return new AffixProjection(
            projections.SelectMany(static value => value.Traits).ToHashSet(),
            hooks,
            CombineBuckets(projections.Select(static value => value.StatModifierBuckets)),
            CombineBuckets(projections.Select(static value => value.SkillModifierBuckets)),
            CombineBuckets(projections.Select(static value => value.WeaponModifierBuckets)),
            projections.SelectMany(static value => value.TargetingModifiers).ToArray(),
            CombineBuckets(projections.Select(static value => value.LegendChanceModifierBuckets)),
            projections.Max(static value => value.LegendChanceBonus));
    }

    private static Dictionary<TKey, ModifierBucket> CombineBuckets<TKey>(
        IEnumerable<IReadOnlyDictionary<TKey, ModifierBucket>> sources) where TKey : notnull
    {
        var result = new Dictionary<TKey, ModifierBucket>();
        foreach (var source in sources)
        foreach (var (key, bucket) in source)
            result[key] = result.GetValueOrDefault(key, ModifierBucket.Empty).Combine(bucket);
        return result;
    }
}
