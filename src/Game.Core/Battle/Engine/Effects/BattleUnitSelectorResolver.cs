using Game.Core.Model;

namespace Game.Core.Battle;

internal static class BattleUnitSelectorResolver
{
    public static IReadOnlyList<BattleUnit> Resolve(
        BattleState state,
        BattleUnit contextUnit,
        BattleUnit source,
        IReadOnlyList<BattleUnit> primaryTargets,
        BattleUnitSelectorDefinition selector,
        GridPosition? projectedPosition = null) =>
        selector switch
        {
            FilteredBattleUnitSelectorDefinition filter => filter.Select(state, contextUnit,
                Resolve(state, contextUnit, source, primaryTargets, filter.From, projectedPosition), projectedPosition),
            SelfBattleUnitSelectorDefinition => [contextUnit],
            SourceBattleUnitSelectorDefinition => [source],
            TargetBattleUnitSelectorDefinition => primaryTargets,
            AllUnitsBattleUnitSelectorDefinition => state.GetLivingUnits(),
            AllAlliesBattleUnitSelectorDefinition allAllies => state.GetLivingUnits()
                .Where(unit => unit.Team == contextUnit.Team)
                .Where(unit => allAllies.IncludeSelf || !string.Equals(unit.Id, contextUnit.Id, StringComparison.Ordinal))
                .ToList(),
            AllEnemiesBattleUnitSelectorDefinition => state.GetLivingUnits()
                .Where(unit => unit.Team != contextUnit.Team)
                .ToList(),
            NearbyAlliesBattleUnitSelectorDefinition nearbyAllies => state.GetLivingUnits()
                .Where(unit => unit.Team == contextUnit.Team)
                .Where(unit => nearbyAllies.IncludeSelf || !string.Equals(unit.Id, contextUnit.Id, StringComparison.Ordinal))
                .Where(unit => unit == contextUnit || unit.Position.ManhattanDistanceTo(projectedPosition ?? contextUnit.Position) <= nearbyAllies.Radius)
                .ToList(),
            NearbyEnemiesBattleUnitSelectorDefinition nearbyEnemies => state.GetLivingUnits()
                .Where(unit => unit.Team != contextUnit.Team)
                .Where(unit => unit.Position.ManhattanDistanceTo(projectedPosition ?? contextUnit.Position) <= nearbyEnemies.Radius)
                .ToList(),
            ExplicitUnitsBattleUnitSelectorDefinition => throw new InvalidOperationException(
                "Explicit unit selectors require runtime member ids."),
            _ => throw new NotSupportedException($"Unsupported battle target selector '{selector.GetType().Name}'."),
        };

    public static IReadOnlyList<BattleUnit> ResolveHook(BattleHookContext context,
        BattleUnitSelectorDefinition selector, bool legacySourceFallback = false)
    {
        // A missing event source is not the owner. Only legacy, unfiltered effect dispatch uses that fallback.
        if (context.Source == null &&
            (selector is FilteredBattleUnitSelectorDefinition { From: SourceBattleUnitSelectorDefinition } ||
             !legacySourceFallback && selector is SourceBattleUnitSelectorDefinition))
            return [];
        return Resolve(context.State, context.Unit, context.Source ?? context.Unit,
            context.Target == null ? [] : [context.Target], selector);
    }

    public static IReadOnlyList<BattleUnit> ResolveSkillEffect(
        BattleState state,
        BattleUnit source,
        IReadOnlyList<BattleUnit> primaryTargets,
        BattleEffectDefinition effect,
        GridPosition? projectedPosition = null) =>
        effect is ITargetedBattleEffectDefinition targeted
            ? Resolve(state, source, source, primaryTargets, targeted.Target, projectedPosition)
            : [];

    public static IReadOnlyList<BattleUnit> ResolveScope(
        BattleState state,
        BattleUnit? anchor,
        int team,
        BattleUnitSelectorDefinition selector,
        IReadOnlySet<string> explicitUnitIds,
        BattleUnit? returning = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(explicitUnitIds);
        IReadOnlyList<BattleUnit> Living() => returning == null ? state.GetLivingUnits() : [returning];
        return selector switch
        {
            AllUnitsBattleUnitSelectorDefinition => Living(),
            AllAlliesBattleUnitSelectorDefinition allAllies => Living()
                .Where(unit => unit.Team == team)
                .Where(unit => allAllies.IncludeSelf || anchor is null || unit.Id != anchor.Id)
                .ToList(),
            AllEnemiesBattleUnitSelectorDefinition => Living().Where(unit => unit.Team != team).ToList(),
            NearbyAlliesBattleUnitSelectorDefinition nearby when anchor is not null => Living()
                .Where(unit => unit.Team == team)
                .Where(unit => nearby.IncludeSelf || unit.Id != anchor.Id)
                .Where(unit => unit.Position.ManhattanDistanceTo(anchor.Position) <= nearby.Radius)
                .ToList(),
            NearbyEnemiesBattleUnitSelectorDefinition nearby when anchor is not null => Living()
                .Where(unit => unit.Team != team)
                .Where(unit => unit.Position.ManhattanDistanceTo(anchor.Position) <= nearby.Radius)
                .ToList(),
            ExplicitUnitsBattleUnitSelectorDefinition => (returning == null ? state.Units : Living())
                .Where(unit => explicitUnitIds.Contains(unit.Id)).ToList(),
            SelfBattleUnitSelectorDefinition or SourceBattleUnitSelectorDefinition or TargetBattleUnitSelectorDefinition =>
                throw new InvalidOperationException($"Selector '{selector.GetType().Name}' is not stable for a scoped effect."),
            _ => throw new InvalidOperationException($"Selector '{selector.GetType().Name}' requires a living anchor."),
        };
    }
}
