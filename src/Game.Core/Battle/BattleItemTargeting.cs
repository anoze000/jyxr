using Game.Core.Affix;
using Game.Core.Model;
using Game.Core.Definitions;

namespace Game.Core.Battle;

public static class BattleItemTargeting
{
    public static bool IsBattleItem(ItemDefinition item) =>
        item.Type == ItemType.Consumable && item.UseEffects.Count > 0;

    internal static bool UsesCooldown(BattleRuleSettings settings) =>
        !settings.EnableDifficultyItemCooldownRules || settings.Difficulty != GameDifficulty.Normal;

    public static BattleCommandFailure? Check(BattleState state, BattleUnit source, BattleUnit target,
        ItemDefinition? item = null, GridPosition? projectedPosition = null)
    {
        var failure = CheckRecipient(state, source, target, item, projectedPosition);
        if (failure != null && failure.RemainingTurns == null) return failure;
        if (item?.Access?.Area is { } area)
        {
            var origin = projectedPosition ?? source.Position;
            if (!Centers(state, source, item, origin).Any(center =>
                BattleSpace.Cells(state.Grid, origin, center, area.Shape, area.Size, source.Facing, area.Policy)
                    .Contains(target == source ? origin : target.Position)))
                return new(BattleCommandFailureReason.AllyItemTargetOutOfRange);
        }
        return failure;
    }

    internal static BattleCommandFailure? CheckRecipient(BattleState state, BattleUnit source, BattleUnit target,
        ItemDefinition? item, GridPosition? projectedPosition = null)
    {
        if (item?.Access?.Area is { } area && (area.SelfOnly && source != target ||
                area.InjuredOnly && target.Hp >= target.MaxHp))
            return new(BattleCommandFailureReason.InvalidItemTarget);
        if (!target.IsAlive || item?.Access?.User is { } rule && rule.Match(target.Character, target) == null)
            return new(BattleCommandFailureReason.InvalidItemTarget);
        if (source != target)
        {
            if (BattleState.AreEnemies(source, target))
                return new(BattleCommandFailureReason.ItemCannotTargetEnemy);
            if (!source.HasTrait(TraitId.CanUseItemOnAlly))
                return new(BattleCommandFailureReason.ItemCannotTargetAlly);
            if (item?.Access?.Area == null && (projectedPosition ?? source.Position).ManhattanDistanceTo(target.Position) > 2)
                return new(BattleCommandFailureReason.AllyItemTargetOutOfRange);
        }

        return UsesCooldown(state.RuleSettings) && target.ItemCooldown > 0 &&
               !source.HasTrait(TraitId.IgnoreItemCooldown)
            ? new(BattleCommandFailureReason.ItemOnCooldown, target.ItemCooldown)
            : null;
    }

    public static IEnumerable<GridPosition> Centers(BattleState state, BattleUnit source, ItemDefinition item,
        GridPosition? projected = null)
    {
        var origin = projected ?? source.Position;
        if (item.Access?.Area is { } area)
            return BattleSkillTargeting.CastTargets(origin, area.Range, true, state.Grid)
                .Where(p => BattleSpace.AllowsCenter(state, source, origin, p, area.Policy));
        // A ranged single-use click on an empty cell returns to item selection.
        return BattleSkillTargeting.CastTargets(origin, source.HasTrait(TraitId.CanUseItemOnAlly) ? 2 : 0,
            true, state.Grid).Where(p => (p == origin ? source : state.GetUnitAt(p, source.Id)) is not { } unit ||
                Check(state, source, unit, item, origin) == null);
    }

    internal static IReadOnlyList<GridPosition> Coverage(BattleState state, ItemDefinition item,
        GridPosition origin, GridPosition center, BattleFacing facing) =>
        item.Access?.Area is { } area
            ? BattleSpace.Cells(state.Grid, origin, center, area.Shape, area.Size, facing, area.Policy)
            : [center];

    public static BattleItemPlan Plan(BattleState state, BattleUnit source, ItemDefinition item, GridPosition center) =>
        new(state, source, item, center);

    public static BattleCommandFailure? CheckAny(BattleState state, BattleUnit source,
        IEnumerable<InventoryEntry>? inventory = null)
    {
        var self = Check(state, source, source);
        if (self is null || !source.HasTrait(TraitId.CanUseItemOnAlly)) return self;

        foreach (var candidate in state.Units)
        {
            var failure = Check(state, source, candidate);
            if (failure is null) return null;
            if (failure.RemainingTurns is int turns && turns < self.RemainingTurns)
                self = failure;
        }
        if (inventory != null)
            foreach (var entry in inventory)
            {
                if (entry.Definition.Access?.Area == null) continue;
                foreach (var candidate in state.Units)
                {
                    var failure = Check(state, source, candidate, entry.Definition);
                    if (failure == null) return null;
                    if (failure.RemainingTurns is int turns && turns < self.RemainingTurns) self = failure;
                }
            }
        return self;
    }
}
