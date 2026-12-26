using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed partial class BattleEngine
{
    public BattleCommandResult<BattleActionResult> CastSkill(BattleState state, string unitId, SkillInstance skill, GridPosition target)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(skill);
        using var command = state.BeginCommand();

        if (ValidateActingUnit(state, unitId, requireMainActionAvailable: true) is { } failure)
        {
            return BattleCommandResult<BattleActionResult>.Failed(failure, command.Messages);
        }

        var unit = state.GetUnit(unitId);
        if (!ReferenceEquals(skill.Owner, unit.Character))
        {
            return BattleCommandResult<BattleActionResult>.Failed(
                BattleCommandFailureReason.SkillOwnerMismatch,
                command.Messages);
        }

        if (!skill.IsActive)
        {
            return BattleCommandResult<BattleActionResult>.Failed(
                BattleCommandFailureReason.SkillInactive,
                command.Messages);
        }

        var availability = EvaluateSkillAvailabilityCore(state, unit, skill);
        if (!availability.IsAvailable)
        {
            return BattleCommandResult<BattleActionResult>.Failed(
                GetSkillUnavailableReason(availability),
                command.Messages);
        }

        var mpCost = ResolveSkillMpCostExecute(state, unit, skill);
        if (unit.Mp < mpCost)
        {
            return BattleCommandResult<BattleActionResult>.Failed(
                BattleCommandFailureReason.NotEnoughMp,
                command.Messages);
        }

        var resolvedSkill = _legendSkillResolver.Resolve(_legendSkillsProvider(skill.Id), skill, _random);
        var resolvedSpecialSkill = resolvedSkill as SpecialSkillInstance;
        var skillCastInfo = BattleSkillCastInfo.Create(skill, resolvedSkill);

        if (unit.Rage < resolvedSkill.RageCost)
        {
            return BattleCommandResult<BattleActionResult>.Failed(
                BattleCommandFailureReason.NotEnoughRage,
                command.Messages);
        }

        var castSize = BattleSkillTargeting.ResolveEffectiveCastSize(unit, resolvedSkill);
        var impactSize = BattleSkillTargeting.ResolveEffectiveImpactSize(unit, resolvedSkill);
        if (!BattleSkillTargeting.CanCastAt(
            unit.Position,
            target,
            castSize,
            resolvedSkill.CanCastAtSelf,
            state.Grid))
        {
            var reason = unit.Position == target && !resolvedSkill.CanCastAtSelf
                ? BattleCommandFailureReason.SkillCannotTargetSelf
                : BattleCommandFailureReason.TargetOutOfCastRange;
            return BattleCommandResult<BattleActionResult>.Failed(reason, command.Messages);
        }

        TriggerHooks(state, HookTiming.BeforeSkillCast, unit, context =>
        {
            context.Source = unit;
            context.Skill = resolvedSkill;
        });

        if (resolvedSpecialSkill is not null)
        {
            TryRequestSpecialSkillSpeech(state, unit, resolvedSpecialSkill);
        }

        unit.SpendMp(mpCost);
        unit.SpendRage(resolvedSkill.RageCost);
        resolvedSkill.CurrentCooldown = resolvedSkill.Cooldown;
        UpdateFacingByTarget(unit, target);

        var impactedPositions = GetImpactPositions(
            unit.Position, target, resolvedSkill.ImpactType, impactSize, unit.Facing, state.Grid);
        var targets = BattleSkillTargeting.ResolveEffectiveTargets(state, unit, resolvedSkill, impactedPositions);

        var battleEvent = new BattleFact(
            BattleFactKind.SkillCast,
            unit.Id,
            detail: resolvedSkill.Id,
            skillCast: skillCastInfo);
        AddMessage(state, battleEvent);
        var execution = _skillExecutor.Execute(
            state,
            unit,
            targets,
            BattleSkillExecutionPlanFactory.Create(resolvedSkill));
        TriggerHooks(state, HookTiming.AfterSkillCast, unit, context =>
        {
            context.Source = unit;
            context.Skill = resolvedSkill;
        });
        _growthResolver.ApplySkillUseGrowth(state, unit, skill);
        unit.RecordUsedSkill(skill.Id);
        EndActionCore(state, unit, committedMainAction: true);
        return BattleCommandResult<BattleActionResult>.Succeeded(
            new BattleActionResult(
                execution.TargetIds,
                impactedPositions.OrderBy(static position => position.Y).ThenBy(static position => position.X).ToList(),
                skillCastInfo),
            command.Messages);
    }

    private void TryRequestSpecialSkillSpeech(
        BattleState state,
        BattleUnit source,
        SpecialSkillInstance specialSkill)
    {
        var line = BattleSpeechRuntime.TryPickLine(specialSkill.Definition.Speech, _random);
        BattleSpeechRuntime.TryEmit(state, source, line);
    }

    private static BattleCommandFailureReason GetSkillUnavailableReason(BattleSkillAvailability availability) =>
        availability.Status switch
        {
            BattleSkillAvailabilityStatus.Cooldown => BattleCommandFailureReason.SkillOnCooldown,
            BattleSkillAvailabilityStatus.Disabled => BattleCommandFailureReason.SkillDisabled,
            BattleSkillAvailabilityStatus.NotEnoughMp => BattleCommandFailureReason.NotEnoughMp,
            BattleSkillAvailabilityStatus.NotEnoughRage => BattleCommandFailureReason.NotEnoughRage,
            _ => BattleCommandFailureReason.SkillUnavailable,
        };

    public BattleCommandResult<BattleActionResult> UseItem(
        BattleState state,
        string unitId,
        ItemDefinition item,
        string targetUnitId)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetUnitId);
        using var command = state.BeginCommand();

        if (ValidateActingUnit(state, unitId, requireMainActionAvailable: true) is { } failure)
        {
            return BattleCommandResult<BattleActionResult>.Failed(failure, command.Messages);
        }

        var unit = state.GetUnit(unitId);
        var target = state.TryGetUnit(targetUnitId);
        if (target is null)
            return BattleCommandResult<BattleActionResult>.Failed(
                BattleCommandFailureReason.InvalidItemTarget, command.Messages);
        if (BattleItemTargeting.Check(state, unit, target) is { } rejection)
        {
            return BattleCommandResult<BattleActionResult>.Failed(
                rejection.Reason, command.Messages, rejection.RemainingTurns);
        }

        TriggerHooks(state, HookTiming.BeforeItemUse, unit);
        ApplyItemEffects(state, unit, target, item.UseEffects);
        if (BattleItemTargeting.UsesCooldown(state.RuleSettings))
        {
            target.AddItemCooldown(item.Cooldown);
        }
        UpdateFacingByTarget(unit, target.Position);

        var battleEvent = new BattleFact(BattleFactKind.ItemUsed, unit.Id, detail: item.Id);
        AddMessage(state, battleEvent);
        TriggerHooks(state, HookTiming.AfterItemUse, unit);
        EndActionCore(state, unit, committedMainAction: true);
        return BattleCommandResult<BattleActionResult>.Succeeded(
            new BattleActionResult([target.Id], []), command.Messages);
    }

    public BattleCommandResult<BattleActionResult> Rest(BattleState state, string unitId)
    {
        ArgumentNullException.ThrowIfNull(state);
        using var command = state.BeginCommand();
        if (ValidateActingUnit(state, unitId, requireMainActionAvailable: true) is { } failure)
        {
            return BattleCommandResult<BattleActionResult>.Failed(failure, command.Messages);
        }

        var unit = state.GetUnit(unitId);
        TriggerHooks(state, HookTiming.BeforeRest, unit);

        var recovery = BattleRestCalculator.Roll(unit, _random);
        var restoredHp = _recoveryResolver.Apply(
            state,
            unit,
            unit,
            BattleRecoveryKind.Hp,
            recovery.Hp).ActualAmount;
        var restoredMp = _recoveryResolver.Apply(
            state,
            unit,
            unit,
            BattleRecoveryKind.Mp,
            recovery.Mp).ActualAmount;

        var battleEvent = new BattleFact(
            BattleFactKind.Rested,
            unit.Id,
            rest: new BattleRestRecovery(restoredHp, restoredMp));
        AddMessage(state, battleEvent);
        TriggerHooks(state, HookTiming.AfterRest, unit);
        EndActionCore(state, unit, committedMainAction: true);
        return BattleCommandResult<BattleActionResult>.Succeeded(
            new BattleActionResult([unit.Id], []), command.Messages);
    }

    public BattleCommandResult<BattleActionResult> EndAction(BattleState state, string unitId)
    {
        ArgumentNullException.ThrowIfNull(state);
        using var command = state.BeginCommand();
        if (ValidateActingUnit(state, unitId, requireMainActionAvailable: false) is { } failure)
        {
            return BattleCommandResult<BattleActionResult>.Failed(failure, command.Messages);
        }

        var unit = state.GetUnit(unitId);
        EndActionCore(state, unit, committedMainAction: false);
        return BattleCommandResult<BattleActionResult>.Succeeded(
            new BattleActionResult([unit.Id], []), command.Messages);
    }
}
