using Game.Core.Affix;
using Game.Core.Definitions;

namespace Game.Core.Battle;

// A filter only narrows an existing selector. Candidate checks never roll or mutate a unit.
public sealed record FilteredBattleUnitSelectorDefinition(
    BattleUnitSelectorDefinition From,
    double? HpBelow = null,
    int? MinMp = null,
    bool? MissingMp = null,
    string? ForItem = null,
    RuleSource? Requires = null,
    RuleSource? Excludes = null,
    string Order = "battle",
    int? Limit = null) : BattleUnitSelectorDefinition
{
    private ItemDefinition? _item;

    public void BindItem(ItemDefinition item)
    {
        if (item.Id != ForItem) throw new InvalidOperationException("受用物品不匹配。");
        _item = item;
    }

    internal IReadOnlyList<BattleUnit> Select(BattleState state, BattleUnit owner,
        IReadOnlyList<BattleUnit> candidates, Game.Core.Model.GridPosition? projectedPosition)
    {
        IEnumerable<BattleUnit> matches = candidates.Where(unit =>
            unit.IsAlive &&
            (HpBelow == null || HpRatio(unit) < HpBelow) &&
            (MinMp == null || unit.Mp >= MinMp) &&
            (MissingMp == null || (unit.Mp < unit.MaxMp) == MissingMp) &&
            (ForItem == null || _item != null &&
                BattleItemTargeting.Check(state, owner, unit, _item, projectedPosition) == null) &&
            (Requires == null || Requires.Match(unit.Character, unit) != null) &&
            Excludes?.Match(unit.Character, unit) == null).DistinctBy(unit => unit.Id, StringComparer.Ordinal);
        // OrderBy is stable: ties keep the source selector's encounter order.
        matches = Order switch
        {
            "battle" => matches,
            "lowest_hp" => matches.OrderBy(HpRatio),
            "lowest_mp" => matches.OrderBy(u => u.MaxMp > 0 ? (double)u.Mp / u.MaxMp : 1d),
            _ => throw new InvalidOperationException($"Unknown battle target order '{Order}'."),
        };
        return (Limit is int n ? matches.Take(n) : matches).ToArray();
    }

    private static double HpRatio(BattleUnit unit) => (double)unit.Hp / unit.MaxHp;
}

public sealed record BattleConditionGroup(string Op, IReadOnlyList<BattleHookConditionDefinition> Items)
    : BattleHookConditionDefinition;

public sealed record BattleUnitCountCondition(BattleUnitSelectorDefinition Selector, int Min = 1, int? Max = null)
    : BattleHookConditionDefinition;

public sealed record BattleSuccessCountCondition(string Counter, int Min = 1, int? Max = null)
    : BattleHookConditionDefinition;

// Validate the whole structure, including alternatives that short-circuit at run time.
public static class BattleConditionTree
{
    public static IEnumerable<BattleHookConditionDefinition> Leaves(IReadOnlyList<BattleHookConditionDefinition> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        if (!roots.Any(static item => item is BattleConditionGroup or null)) return roots;
        int nodes = 0;
        return Visit(roots, 0);

        IEnumerable<BattleHookConditionDefinition> Visit(IReadOnlyList<BattleHookConditionDefinition> items, int depth)
        {
            foreach (var item in items)
            {
                if (item == null || ++nodes > 32)
                    throw new InvalidOperationException("战斗条件不能含空项，组合最多 32 个节点。");
                if (item is BattleConditionGroup group)
                {
                    if (depth >= 4 || group.Items is not { Count: > 0 } ||
                        group.Op is not ("all" or "any" or "not") || group.Op == "not" && group.Items.Count != 1)
                        throw new InvalidOperationException("战斗条件组最多四层，all/any 不能为空，not 只能有一个子项。");
                    foreach (var leaf in Visit(group.Items, depth + 1)) yield return leaf;
                }
                else
                {
                    // The two BeforeHitResolved passes are routed by a mandatory top-level predicate.
                    if (depth != 0 && item is ContextHitStateBattleHookConditionDefinition)
                        throw new InvalidOperationException("context_hit_state 必须作为顶层条件指定命中阶段。");
                    yield return item;
                }
            }
        }
    }
}
