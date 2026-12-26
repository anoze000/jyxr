using Game.Core.Battle;
using Game.Core.Definitions;

namespace Game.Presentation.Battle;

public static class BattleCommandFailurePresenter
{
    public static string Format(BattleCommandFailure failure, DataText display = default)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure.Reason switch
        {
            BattleCommandFailureReason.UnitAlreadyActing => display.Ui("battle.error.unit_already_acting"),
            BattleCommandFailureReason.UnitDefeated => display.Ui("battle.error.unit_defeated"),
            BattleCommandFailureReason.UnitNotReady => display.Ui("battle.error.unit_not_ready"),
            BattleCommandFailureReason.NoUnitActing => display.Ui("battle.error.no_unit_acting"),
            BattleCommandFailureReason.WrongActingUnit => display.Ui("battle.error.wrong_acting_unit"),
            BattleCommandFailureReason.MainActionCommitted => display.Ui("battle.error.main_action_committed"),
            BattleCommandFailureReason.SkillOwnerMismatch => display.Ui("battle.error.skill_owner_mismatch"),
            BattleCommandFailureReason.SkillInactive => display.Ui("battle.error.skill_inactive"),
            BattleCommandFailureReason.SkillOnCooldown => display.Ui("battle.error.skill_on_cooldown"),
            BattleCommandFailureReason.SkillDisabled => display.Ui("battle.error.skill_disabled"),
            BattleCommandFailureReason.SkillUnavailable => display.Ui("battle.error.skill_unavailable"),
            BattleCommandFailureReason.NotEnoughMp => display.Ui("battle.error.not_enough_mp"),
            BattleCommandFailureReason.NotEnoughRage => display.Ui("battle.error.not_enough_rage"),
            BattleCommandFailureReason.SkillCannotTargetSelf => display.Ui("battle.error.skill_cannot_target_self"),
            BattleCommandFailureReason.TargetOutOfCastRange => display.Ui("battle.error.target_out_of_cast_range"),
            BattleCommandFailureReason.NoItemRecipients => display.Ui("battle.error.no_item_recipients"),
            BattleCommandFailureReason.ItemUnavailable => display.Ui("battle.error.item_unavailable"),
            BattleCommandFailureReason.InvalidItemTarget => display.Ui("battle.error.invalid_item_target"),
            BattleCommandFailureReason.ItemCannotTargetEnemy => display.Ui("battle.error.item_cannot_target_enemy"),
            BattleCommandFailureReason.ItemCannotTargetAlly => display.Ui("battle.error.item_cannot_target_ally"),
            BattleCommandFailureReason.AllyItemTargetOutOfRange => display.Ui("battle.error.ally_item_target_out_of_range"),
            BattleCommandFailureReason.ItemOnCooldown =>
                display.Ui("battle.error.item_on_cooldown", failure.RemainingTurns ?? 0),
            BattleCommandFailureReason.DestinationUnreachable => display.Ui("battle.error.destination_unreachable"),
            BattleCommandFailureReason.MovementRollbackAfterMainAction => display.Ui("battle.error.movement_rollback_after_main_action"),
            BattleCommandFailureReason.BattleEnded => display.Ui("battle.error.battle_ended"),
            BattleCommandFailureReason.TimelineAdvanceLimitReached => display.Ui("battle.error.timeline_advance_limit_reached"),
            BattleCommandFailureReason.InvalidRuleState => display.Ui("battle.error.invalid_rule_state"),
            _ => throw new ArgumentOutOfRangeException(nameof(failure)),
        };
    }
}
