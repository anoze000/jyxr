using Game.Core.Definitions.Skills;
using Game.Core.Model;

namespace Game.Core.Battle;

public sealed partial class BattleEngine
{
    public static IReadOnlySet<GridPosition> GetImpactPositions(
        GridPosition source,
        GridPosition target,
        SkillImpactType impactType,
        int impactSize,
        BattleFacing facing = BattleFacing.Right,
        BattleGrid? grid = null) =>
        EnumerateImpactPositions(source, target, impactType, impactSize, facing, grid)
            .Where(position => grid is null || grid.Contains(position))
            .ToHashSet();

    // All shapes yield each affected position once. The AI can probe its position
    // index directly, without creating an intermediate set for every cast.
    internal static IEnumerable<GridPosition> EnumerateImpactPositions(
        GridPosition source,
        GridPosition target,
        SkillImpactType impactType,
        int impactSize,
        BattleFacing facing,
        BattleGrid? grid)
    {
        var size = Math.Max(0, impactSize);
        if (grid is not null)
        {
            // Ignore impossible off-board distances even for very large modifier overrides.
            var limit = grid.Width + (long)grid.Height;
            if (impactType == SkillImpactType.Ring && size > limit) yield break;
            size = (int)Math.Min(size, impactType == SkillImpactType.Square ? limit * 2 : limit);
        }
        var (dx, dy) = ResolvePrimaryDirection(source, target, facing);
        switch (impactType)
        {
            case SkillImpactType.Line:
                for (var i = 1; i <= Math.Max(1, size); i++)
                    yield return new GridPosition(source.X + i * dx, source.Y + i * dy);
                break;
            case SkillImpactType.Fan:
                for (var distance = 0; distance <= size; distance++)
                {
                    for (var offset = -distance; offset <= distance; offset++)
                        yield return new GridPosition(target.X + dx * distance + dy * offset,
                            target.Y + dy * distance + dx * offset);
                }
                break;
            case SkillImpactType.Cleave:
                if (source == target) target = new GridPosition(source.X + dx, source.Y + dy);
                for (var offset = -1; offset <= 1; offset++)
                    yield return new GridPosition(target.X + dy * offset, target.Y + dx * offset);
                break;
            case SkillImpactType.Plus:
            case SkillImpactType.Star:
            case SkillImpactType.X:
                yield return target;
                for (var i = 1; i <= size; i++)
                {
                    if (impactType != SkillImpactType.X)
                    {
                        yield return new GridPosition(target.X - i, target.Y);
                        yield return new GridPosition(target.X + i, target.Y);
                        yield return new GridPosition(target.X, target.Y - i);
                        yield return new GridPosition(target.X, target.Y + i);
                    }
                    if (impactType != SkillImpactType.Plus)
                    {
                        yield return new GridPosition(target.X - i, target.Y - i);
                        yield return new GridPosition(target.X - i, target.Y + i);
                        yield return new GridPosition(target.X + i, target.Y - i);
                        yield return new GridPosition(target.X + i, target.Y + i);
                    }
                }
                break;
            case SkillImpactType.Square:
                // Original content stores cover size, not radius (e.g. size 3 is 3 x 3).
                var radius = size / 2;
                for (var y = -radius; y <= radius; y++)
                    for (var x = -radius; x <= radius; x++)
                        yield return new GridPosition(target.X + x, target.Y + y);
                break;
            case SkillImpactType.Ring:
                for (var y = -size; y <= size; y++)
                {
                    var width = size - Math.Abs(y);
                    yield return new GridPosition(target.X - width, target.Y + y);
                    if (width != 0)
                        yield return new GridPosition(target.X + width, target.Y + y);
                }
                break;
            default:
                yield return target;
                break;
        }
    }

    internal static (int Dx, int Dy) ResolvePrimaryDirection(
        GridPosition source, GridPosition target, BattleFacing facing)
    {
        if (source == target) return ((int)facing, 0);
        var dx = target.X - source.X;
        var dy = target.Y - source.Y;
        return Math.Abs(dx) >= Math.Abs(dy) ? (Math.Sign(dx), 0) : (0, Math.Sign(dy));
    }
}
