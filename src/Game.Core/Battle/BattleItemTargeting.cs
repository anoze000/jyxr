using Game.Core.Affix;
using Game.Core.Model;

namespace Game.Core.Battle;

public static class BattleItemTargeting
{
    internal static bool UsesCooldown(BattleRuleSettings settings) =>
        !settings.EnableDifficultyItemCooldownRules || settings.Difficulty != GameDifficulty.Normal;

    public static BattleCommandFailure? Check(BattleState state, BattleUnit source, BattleUnit target)
    {
        if (!target.IsAlive)
            return new(BattleCommandFailureReason.InvalidItemTarget);
        if (source != target)
        {
            if (BattleState.AreEnemies(source, target))
                return new(BattleCommandFailureReason.ItemCannotTargetEnemy);
            if (!source.HasTrait(TraitId.CanUseItemOnAlly))
                return new(BattleCommandFailureReason.ItemCannotTargetAlly);
            if (source.Position.ManhattanDistanceTo(target.Position) > 2)
                return new(BattleCommandFailureReason.AllyItemTargetOutOfRange);
        }

        return UsesCooldown(state.RuleSettings) && target.ItemCooldown > 0 &&
               !source.HasTrait(TraitId.IgnoreItemCooldown)
            ? new(BattleCommandFailureReason.ItemOnCooldown, target.ItemCooldown)
            : null;
    }

    public static BattleCommandFailure? CheckAny(BattleState state, BattleUnit source)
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
        return self;
    }
}
