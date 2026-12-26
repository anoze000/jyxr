using Game.Core.Affix;
using Game.Core.Definitions;

namespace Game.Core.Battle;

public sealed partial class BattleEngine
{
    public BattleCommandResult<BattleActionContext?> BeginAction(BattleState state, string unitId)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(unitId);
        using var command = state.BeginCommand();

        if (TryGetBeginActionFailure(state, unitId) is { } failure)
        {
            return BattleCommandResult.Failed<BattleActionContext?>(failure, command.Complete());
        }

        var context = BeginActionCore(state, unitId);
        var messages = command.Commit(context == null ? ObjectiveCheck.ActionEnd : ObjectiveCheck.ActionStart);
        return BattleCommandResult.Succeeded(state.CurrentAction, messages);
    }

    private static BattleCommandFailureReason? TryGetBeginActionFailure(BattleState state, string unitId)
    {
        if (state.CommandsClosed) return BattleCommandFailureReason.BattleEnded;
        if (state.CurrentAction is not null) return BattleCommandFailureReason.UnitAlreadyActing;
        var unit = state.GetUnit(unitId);
        if (!unit.IsAlive) return BattleCommandFailureReason.UnitDefeated;
        if (unit.ActionGauge < ActionGaugeThreshold) return BattleCommandFailureReason.UnitNotReady;
        return null;
    }

    private BattleActionContext? BeginActionCore(BattleState state, string unitId)
    {

        if (state.CurrentAction is not null)
        {
            throw new InvalidOperationException("A unit is already acting.");
        }

        var unit = state.GetUnit(unitId);
        if (!unit.IsAlive)
        {
            throw new InvalidOperationException($"Unit '{unit.Id}' is defeated.");
        }

        if (unit.ActionGauge < ActionGaugeThreshold)
        {
            throw new InvalidOperationException($"Unit '{unit.Id}' is not ready to act.");
        }

        var context = new BattleActionContext(unit)
        {
            Window = (RuleWindows as IBattleEventWindows)?.EnterAction(),
        };
        state.CurrentAction = context;
        state.ActionSerial++;
        try
        {
            state.EarnEarlyCooldown(unit);
            AdvanceBuffTimelines(state, unit, "actionStart");
            TriggerHooks(state, HookTiming.BeforeActionReadiness, unit);
            if (unit.HasBuff(BattleContentIds.Stun))
            {
                SkipAction(state, unit, BattleContentIds.Stun);
                return null;
            }

            var hookContext = TriggerHooks(state, HookTiming.BeforeActionStart, unit);
            if (hookContext.IsActionSkipRequested)
            {
                SkipAction(state, unit, hookContext.ActionSkipReason, hookContext.SkipText);
                return null;
            }

            state.RefreshForAction(unit, BuffResolver);
            AddMessage(state, new BattleFact(BattleFactKind.ActionStarted, unit.Id));
            return context;
        }
        catch
        {
            state.CurrentAction = null;
            throw;
        }
    }

    public BattleCommandResult<BattleUnit> AdvanceUntilNextAction(BattleState state, int maxTicks = 100_000)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxTicks, 1);
        using var command = state.BeginCommand();

        if (state.CurrentAction is not null)
        {
            return BattleCommandResult.Failed<BattleUnit>(
                BattleCommandFailureReason.UnitAlreadyActing, command.Complete());
        }

        if (state.CommandsClosed)
            return BattleCommandResult.Failed<BattleUnit>(BattleCommandFailureReason.BattleEnded, command.Complete());

        for (var i = 0; i < maxTicks; i++)
        {
            var ready = SelectReadyUnit(state);
            if (ready is not null)
            {
                var action = BeginActionCore(state, ready.Id);
                state.FinishBatch(action == null ? ObjectiveCheck.ActionEnd : ObjectiveCheck.ActionStart);
                if (state.Decision != null) break;
                if (action != null) return BattleCommandResult.Succeeded(ready, command.Complete());
                continue;
            }

            state.Tick++;
            AdvanceTimelineTick(state);
            state.FinishBatch(ObjectiveCheck.Tick);
            if (state.Decision != null) break;
        }

        return BattleCommandResult.Failed<BattleUnit>(
            state.Decision != null ? BattleCommandFailureReason.BattleEnded :
                BattleCommandFailureReason.TimelineAdvanceLimitReached, command.Complete());
    }

    private static BattleUnit? SelectReadyUnit(BattleState state) =>
        state.GetLivingUnits()
            .Where(static unit => unit.ActionGauge >= ActionGaugeThreshold)
            .OrderByDescending(static unit => unit.ActionGauge)
            .ThenByDescending(static unit => unit.ActionSpeed)
            .ThenBy(static unit => unit.Id, StringComparer.Ordinal)
            .FirstOrDefault();

    private void SkipAction(BattleState state, BattleUnit unit, string? reason, BattleTextSource? text = null)
    {
        AdvanceBuffTimelines(state, unit, "actionEnd", skipped: true);
        unit.ActionGauge = 0d;
        state.CurrentAction = null;
        state.AddMessage(new BattleFact(BattleFactKind.ActionSkipped, unit.Id, detail: reason) { TextSource = text });
    }

    private void AdvanceTimelineTick(BattleState state)
    {
        foreach (var unit in state.GetLivingUnits())
        {
            AdvanceBuffTimelines(state, unit);
        }

        if (state.CooldownClock is { } clock)
        {
            if ((clock.ThroughTick == null || state.Tick <= clock.ThroughTick) && state.Tick % clock.Period == 0)
                state.RecoverOnClock(state.Tick / clock.Period);
        }
        else if (state.Tick % TimelineTicksPerRound == 0)
        {
            RecoverCooldowns(state);
        }

        foreach (var unit in state.GetLivingUnits())
        {
            unit.ActionGauge += unit.ActionSpeed;
        }
    }

    private static void RecoverCooldowns(BattleState state)
    {
        var round = state.Tick / TimelineTicksPerRound;
        foreach (var unit in state.Units)
        {
            foreach (var skill in unit.Character.GetExternalSkills().Concat(unit.Character.CachedLoans))
            {
                SkillBudget.Recover(skill, round);

                foreach (var formSkill in skill.GetFormSkills())
                {
                    SkillBudget.Recover(formSkill, round);
                }
            }

            foreach (var skill in unit.Character.GetInternalSkills())
            {
                SkillBudget.Recover(skill, round);

                foreach (var formSkill in skill.GetFormSkills())
                {
                    SkillBudget.Recover(formSkill, round);
                }
            }

            foreach (var skill in unit.Character.GetBattleSpecialSkills())
            {
                SkillBudget.Recover(skill, round);
            }

            unit.RecoverItemCooldown();
        }
    }
}
