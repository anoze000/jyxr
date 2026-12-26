using Game.Core.Model;

namespace Game.Core.Battle.SpecialSkills;

public sealed record DragonTailSweepBattleEffectParameters;

public sealed class DragonTailSweepBattleEffectHandler
    : CustomAbilityBattleEffectHandler<DragonTailSweepBattleEffectParameters>
{
    public override void Execute(
        IBattleAbilityEffectContext context,
        DragonTailSweepBattleEffectParameters parameters)
    {
        foreach (var target in context.Targets)
        {
            var (destination, movedCells) = FindLanding(
                context.Source.Position, target, context.IsCellAvailable);

            if (movedCells > 0)
            {
                context.TryRelocate(target, destination);
            }

            var distanceFactor = movedCells + 1;
            var damage = context.Random.NextInt(distanceFactor * 100, distanceFactor * 500 + 1);
            context.ApplyDamage(target, damage, BattleDamageSpec.Fixed);
        }
    }

    public override int? EstimateDamage(
        BattleAbilityDamageEstimateContext context,
        DragonTailSweepBattleEffectParameters parameters)
    {
        var (_, movedCells) = FindLanding(context.SourcePosition, context.Target, context.IsCellAvailable);
        return (movedCells + 1) * 300;
    }

    private static (GridPosition Destination, int Steps) FindLanding(
        GridPosition source,
        BattleUnit target,
        Func<GridPosition, BattleUnit, bool> available)
    {
        var directionX = target.Position.X - source.X;
        var directionY = target.Position.Y - source.Y;
        var destination = target.Position;
        var movedCells = 0;
        while (directionX != 0 || directionY != 0)
        {
            var next = new GridPosition(destination.X + directionX, destination.Y + directionY);
            if (!available(next, target))
            {
                break;
            }

            destination = next;
            movedCells++;
        }

        return (destination, movedCells);
    }
}
