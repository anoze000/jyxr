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
        try { return CastSkillCore(state, unitId, skill, target, command); }
        catch (GuardFieldRejected rejection)
        {
            // End this invalid command without repeatedly selecting the same ready actor.
            state.GetUnit(unitId).ActionGauge = 0;
            state.CurrentAction = null;
            state.AddMessage(new BattleTrace(BattleTraceKind.HookDecision, unitId,
                HookTiming.BeforeLethalDamage, ["invalidField", rejection.Message]));
            return BattleCommandResult.Failed<BattleActionResult>(BattleCommandFailureReason.InvalidRuleState,
                command.Complete());
        }
    }

    private BattleCommandResult<BattleActionResult> CastSkillCore(BattleState state, string unitId,
        SkillInstance skill, GridPosition target, BattleState.BattleCommandScope command)
    {
        if (ValidateActingUnit(state, unitId, requireMainActionAvailable: true) is { } failure)
        {
            return BattleCommandResult.Failed<BattleActionResult>(failure, command.Complete());
        }

        if (state.CastSource != null)
            return BattleCommandResult.Failed<BattleActionResult>(BattleCommandFailureReason.MainActionCommitted, command.Complete());

        var unit = state.GetUnit(unitId);
        if (!ReferenceEquals(skill.Owner, unit.Character))
        {
            return BattleCommandResult.Failed<BattleActionResult>(
                BattleCommandFailureReason.SkillOwnerMismatch,
                command.Complete());
        }

        if (!skill.IsActive)
        {
            return BattleCommandResult.Failed<BattleActionResult>(
                BattleCommandFailureReason.SkillInactive,
                command.Complete());
        }

        var availability = EvaluateSkillAvailabilityCore(state, unit, skill);
        if (!availability.IsAvailable)
        {
            return BattleCommandResult.Failed<BattleActionResult>(
                GetSkillUnavailableReason(availability),
                command.Complete());
        }

        using var action = RuleWindows is IBattleEventWindows ? null : RuleWindows?.EnterAction();
        var mpCost = ResolveSkillMpCostExecute(state, unit, skill);
        if (unit.Mp < mpCost)
        {
            return BattleCommandResult.Failed<BattleActionResult>(
                BattleCommandFailureReason.NotEnoughMp,
                command.Complete());
        }

        var resolvedSkill = _legendSkillResolver.Resolve(AllowedLegends(unit, skill), skill, _random);
        var resolvedSpecialSkill = resolvedSkill as SpecialSkillInstance;

        var budget = SkillBudget.For(skill);
        if (budget?.Exhausted(unit, skill, mpCost, resolvedSkill.RageCost) == true)
            return BattleCommandResult.Failed<BattleActionResult>(BattleCommandFailureReason.SkillDisabled, command.Complete());
        if (unit.Rage < resolvedSkill.RageCost)
        {
            return BattleCommandResult.Failed<BattleActionResult>(
                BattleCommandFailureReason.NotEnoughRage,
                command.Complete());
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
            return BattleCommandResult.Failed<BattleActionResult>(reason, command.Complete());
        }

        BattleTargetPlan? plan = null;
        var space = SkillSpace.For(skill);
        if (space != null)
        {
            if (!BattleSpace.AllowsCenter(state, unit, unit.Position, target, space.Policy))
                return BattleCommandResult.Failed<BattleActionResult>(
                    BattleCommandFailureReason.TargetOutOfCastRange, command.Complete());
            var cells = BattleSpace.Cells(state.Grid, unit.Position, target, resolvedSkill.ImpactType,
                impactSize, unit.Facing, space.Policy);
            plan = new(state, cells, space.Policy, candidate => unit.IsAlive && state.IsCastSourceCurrent() &&
                BattleSkillTargeting.ShouldIncludeTarget(state, unit, candidate, resolvedSkill, space));
        }

        var source = BattleCastSource.Capture(unit, skill, resolvedSkill);
        var skillCastInfo = BattleSkillCastInfo.Create(skill, resolvedSkill) with { Source = source };
        using var cast = state.EnterCast(unit, skill, source, target);
        TriggerHooks(state, HookTiming.BeforeSkillCast, unit, context =>
        {
            context.Source = unit;
            context.Skill = resolvedSkill;
        });

        if (resolvedSpecialSkill is not null)
        {
            TryRequestSpecialSkillSpeech(state, unit, resolvedSpecialSkill);
        }

        if (!state.IsCastLifeCurrent || !HasSkillSource(skill))
            return BattleCommandResult.Failed<BattleActionResult>(BattleCommandFailureReason.SkillDisabled, command.Complete());
        using var payment = budget == null ? null :
            new BattleSkillPayment(state, unit, skill, budget, mpCost, resolvedSkill.RageCost);
        if (payment != null)
        {
            if (payment.Reserve() is { } blocked)
                return BattleCommandResult.Failed<BattleActionResult>(blocked, command.Complete());
        }
        else
        {
            unit.SpendMp(mpCost);
            unit.SpendRage(resolvedSkill.RageCost);
            if (state.IsForecast) state.ProjectedCooldown = resolvedSkill.Cooldown;
            else if (skill.Loan != null) skill.CurrentCooldown = skill.Cooldown;
            else resolvedSkill.CurrentCooldown = resolvedSkill.Cooldown;
        }
        UpdateFacingByTarget(unit, target);

        var impactedPositions = plan == null ? GetImpactPositions(
            unit.Position, target, resolvedSkill.ImpactType, impactSize, unit.Facing, state.Grid) : null;
        var targets = impactedPositions == null ? [] :
            BattleSkillTargeting.ResolveEffectiveTargets(state, unit, resolvedSkill, impactedPositions);

        var damage = SkillDamagePlan.For(skill);
        if (damage != null && impactedPositions != null)
        {
            // Keep the unbound skill's unit order and geometry, including empty cells.
            plan = new(state, impactedPositions.ToArray(), new(),
                candidate => BattleSkillTargeting.ShouldIncludeTarget(state, unit, candidate, resolvedSkill), targets);
        }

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
            BattleSkillExecutionPlanFactory.Create(resolvedSkill), payment, plan, space?.Move, damage,
            skill.Owner.Definition.Rules?.Openings.GetValueOrDefault(skill.Id));
        payment?.Release();
        if (state.IsCastLifeCurrent)
        {
            TriggerHooks(state, HookTiming.AfterSkillCast, unit, context =>
            {
                context.Source = unit;
                context.Skill = resolvedSkill;
            });
        }
        if (state.IsCastLifeCurrent && state.MayMirror(unit, skill.Id))
        {
            if (state.IsForecast) throw new ForecastBoundary("external");
            state.ApplyMirror(unit, target);
        }
        if (!state.IsForecast)
        {
            if (state.IsCastLifeCurrent)
            {
                if (!state.InTemporaryForm(unit)) _growthResolver.ApplySkillUseGrowth(state, unit, skill);
                unit.RecordUsedSkill(skill.SelectionKey);
            }
            EndActionCore(state, unit, committedMainAction: true);
        }
        return BattleCommandResult.Succeeded(
            new BattleActionResult(
                execution.TargetIds,
                plan?.Cells ?? impactedPositions!.OrderBy(static position => position.Y).ThenBy(static position => position.X).ToList(),
                skillCastInfo),
            command.Commit());
    }

    private void TryRequestSpecialSkillSpeech(
        BattleState state,
        BattleUnit source,
        SpecialSkillInstance specialSkill)
    {
        var speech = specialSkill.Definition.Speech;
        var line = BattleSpeechRuntime.TryPickLine(speech, _random, out int index);
        if (line != null) BattleSpeechRuntime.Emit(state, source, line, null, new(speech!, $"lines/{index}"));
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
        if (state.TryGetUnit(unitId) is not { } unit || state.TryGetUnit(targetUnitId) is not { IsAlive: true } target)
            return BattleCommandResult.Failed<BattleActionResult>(
                ValidateActingUnit(state, unitId, requireMainActionAvailable: true) ??
                BattleCommandFailureReason.InvalidItemTarget);
        return UsePlannedItem(state, BattleItemTargeting.Plan(state, unit, item, target.Position));
    }

    public BattleCommandResult<BattleActionResult> UsePlannedItem(BattleState state, BattleItemPlan plan)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(plan);
        using var command = state.BeginCommand();
        var unit = plan.Source;
        var item = plan.Item;
        BattleCommandResult<BattleActionResult> Reject(BattleCommandFailure failure) =>
            BattleCommandResult.Failed<BattleActionResult>(failure.Reason, command.Complete(), failure.RemainingTurns);
        if (ValidateActingUnit(state, unit.Id, requireMainActionAvailable: true) is { } failure)
            return Reject(new(failure));
        if (plan.Check(state) is { } rejection) return Reject(rejection);

        using var action = RuleWindows is IBattleEventWindows ? null : RuleWindows?.EnterAction();
        TriggerHooks(state, HookTiming.BeforeItemUse, unit);
        if (item.Access?.Area != null && plan.Check(state) is { } changed) return Reject(changed);
        var applied = new List<string>();
        foreach (var target in plan.Targets())
        {
            ApplyItemEffects(state, unit, target, item.UseEffects, item.Id);
            if (BattleItemTargeting.UsesCooldown(state.RuleSettings)) target.AddItemCooldown(item.Cooldown);
            applied.Add(target.Id);
        }
        if (applied.Count == 0) return Reject(new(BattleCommandFailureReason.NoItemRecipients));
        UpdateFacingByTarget(unit, plan.Center);
        AddMessage(state, new BattleFact(BattleFactKind.ItemUsed, unit.Id, detail: item.Id));
        TriggerHooks(state, HookTiming.AfterItemUse, unit);
        EndActionCore(state, unit, committedMainAction: true);
        return BattleCommandResult.Succeeded(
            new BattleActionResult(applied, item.Access?.Area == null ? [] : plan.Cells), command.Commit());
    }

    public BattleCommandResult<BattleActionResult> Rest(BattleState state, string unitId)
    {
        ArgumentNullException.ThrowIfNull(state);
        using var command = state.BeginCommand();
        if (ValidateActingUnit(state, unitId, requireMainActionAvailable: true) is { } failure)
        {
            return BattleCommandResult.Failed<BattleActionResult>(failure, command.Complete());
        }

        var unit = state.GetUnit(unitId);
        using var action = RuleWindows is IBattleEventWindows ? null : RuleWindows?.EnterAction();
        TriggerHooks(state, HookTiming.BeforeRest, unit);

        var recovery = BattleRestCalculator.Roll(unit, _random);
        var restoredHp = _recoveryResolver.Apply(
            state,
            unit,
            unit,
            BattleRecoveryKind.Hp,
            recovery.Hp, "rest").ActualAmount;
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
        return BattleCommandResult.Succeeded(
            new BattleActionResult([unit.Id], []), command.Commit());
    }

    public BattleCommandResult<BattleActionResult> EndAction(BattleState state, string unitId)
    {
        ArgumentNullException.ThrowIfNull(state);
        using var command = state.BeginCommand();
        if (ValidateActingUnit(state, unitId, requireMainActionAvailable: false) is { } failure)
        {
            return BattleCommandResult.Failed<BattleActionResult>(failure, command.Complete());
        }

        var unit = state.GetUnit(unitId);
        using var action = RuleWindows is IBattleEventWindows ? null : RuleWindows?.EnterAction();
        EndActionCore(state, unit, committedMainAction: false);
        return BattleCommandResult.Succeeded(
            new BattleActionResult([unit.Id], []), command.Commit());
    }
}
