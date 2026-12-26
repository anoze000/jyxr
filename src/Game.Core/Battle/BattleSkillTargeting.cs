using Game.Core.Affix;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public static class BattleSkillTargeting
{
    public static int ResolveEffectiveCastSize(BattleUnit source, SkillInstance skill)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(skill);

        var castSize = source.GetSkillTargetingValue(
            skill,
            SkillTargetingField.CastSize,
            skill.CastSize);
        return ApplyBlindPenalty(source, castSize);
    }

    public static int ResolveEffectiveImpactSize(BattleUnit source, SkillInstance skill)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(skill);

        var impactSize = source.GetSkillTargetingValue(
            skill,
            SkillTargetingField.ImpactSize,
            skill.ImpactSize);
        return ApplyBlindPenalty(source, impactSize);
    }

    public static IReadOnlyList<BattleUnit> ResolveEffectiveTargets(
        BattleState state,
        BattleUnit source,
        SkillInstance skill,
        IReadOnlySet<GridPosition> impactedPositions)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(impactedPositions);

        return state.Units
            .Where(targetUnit => targetUnit.IsAlive && impactedPositions.Contains(targetUnit.Position))
            .Where(targetUnit => ShouldIncludeTarget(state, source, targetUnit, skill))
            .ToList();
    }

    internal static bool ShouldIncludeTarget(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        SkillInstance skill)
    {
        if (target == source && !skill.CanImpactSelf) return false;
        if (skill is LegendSkillInstance)
        {
            return BattleState.AreEnemies(source, target);
        }

        var isOffensive = skill is ExternalSkillInstance or FormSkillInstance ||
                          skill is SpecialSkillInstance
                          {
                              Definition.Intent: SpecialSkillIntent.Offensive
                          };
        if (!isOffensive || BattleState.AreEnemies(source, target))
        {
            return true;
        }

        return state.RuleSettings.Difficulty != GameDifficulty.Normal &&
               !source.HasTrait(TraitId.AvoidFriendlyFire);
    }

    public static IReadOnlySet<GridPosition> EnumerateCastTargets(
        GridPosition sourcePosition,
        int castSize,
        bool canCastAtSelf,
        BattleGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);

        return CastTargets(sourcePosition, castSize, canCastAtSelf, grid).ToHashSet();
    }

    internal static IEnumerable<GridPosition> CastTargets(
        GridPosition sourcePosition, int castSize, bool canCastAtSelf, BattleGrid grid)
    {
        if (castSize < 0) yield break;
        var maxY = Math.Min(grid.Height - 1L, sourcePosition.Y + (long)castSize);
        for (var y = Math.Max(0, sourcePosition.Y - castSize); y <= maxY; y++)
        {
            var width = castSize - Math.Abs(sourcePosition.Y - y);
            var maxX = Math.Min(grid.Width - 1L, sourcePosition.X + (long)width);
            for (var x = Math.Max(0, sourcePosition.X - width); x <= maxX; x++)
            {
                var position = new GridPosition(x, y);
                if (canCastAtSelf || position != sourcePosition)
                {
                    yield return position;
                }
            }
        }
    }

    public static bool CanCastAt(
        GridPosition sourcePosition,
        GridPosition targetPosition,
        int castSize,
        bool canCastAtSelf,
        BattleGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return grid.Contains(targetPosition) &&
               sourcePosition.ManhattanDistanceTo(targetPosition) <= castSize &&
               (sourcePosition != targetPosition || canCastAtSelf);
    }

    private static int ApplyBlindPenalty(BattleUnit source, int originalSize)
    {
        if (originalSize <= 0 ||
            source.HasTrait(TraitId.MindEye) ||
            source.TryGetBuff(BattleContentIds.Blind) is not { } blind)
        {
            return originalSize;
        }

        var penalty = (int)(blind.Level * 1.5d);
        return Math.Max(1, originalSize - penalty);
    }

}
