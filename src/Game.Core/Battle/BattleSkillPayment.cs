using Game.Core.Affix;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed record SkillCooldownChange(string SelectionKey, int Before, int After);

public sealed record SkillPaymentDecision(string Budget, string SelectionKey, SkillChargePoint ChargeAt,
    string Outcome, string? Target, int Mp, int Rage, int RemainingMp, int RemainingRage,
    int Uses, int Cooldown, int Payments, IReadOnlyList<SkillCooldownChange> Cooldowns);

// Local to a single primary command. Nested damage and reactions never receive this capability.
internal sealed class BattleSkillPayment(BattleState state, BattleUnit unit, SkillInstance selected,
    SkillBudget budget, int mp, int rage) : IDisposable
{
    internal bool NeedsSuccess => budget.ChargeAt == SkillChargePoint.Success && _held;
    private int _payments;
    private bool _held;
    private bool PaidOnce => _payments > 0 && budget.ChargeAt != SkillChargePoint.EachHit;

    public BattleCommandFailureReason? Reserve(string? target = null)
    {
        if (PaidOnce) return null;
        if (!unit.IsAlive || !state.IsCastSourceCurrent() ||
            budget.Exhausted(unit, selected, mp, rage)) return Stop(BattleCommandFailureReason.SkillDisabled);
        if (_held) return null;
        if (unit.Mp < mp) return Stop(BattleCommandFailureReason.NotEnoughMp);
        if (rage > 0) state.RequireKnownRage(unit);
        if (unit.Rage < rage) return Stop(BattleCommandFailureReason.NotEnoughRage);

        unit.HoldSkillCost(mp, rage);
        _held = true;
        if (budget.ChargeAt == SkillChargePoint.Cast) Commit(null, HookTiming.BeforeSkillCast);
        else Trace("reserved", target);
        return null;

        BattleCommandFailureReason Stop(BattleCommandFailureReason reason)
        {
            Trace(reason.ToString(), target);
            return reason;
        }
    }

    public void OnDamage(BattleUnit target, int actual)
    {
        if (budget.ChargeAt is SkillChargePoint.Hit or SkillChargePoint.EachHit)
            Commit(target.Id, HookTiming.OnHitConfirmed);
        else if (actual > 0)
            OnSuccess(target.Id);
    }

    public void OnSuccess(string? target)
    {
        if (budget.ChargeAt == SkillChargePoint.Success) Commit(target, null);
    }

    private void Commit(string? target, HookTiming? timing)
    {
        if (!_held) return;
        unit.FinishSkillCost(charge: true);
        _held = false;
        budget.Count(state, unit, selected, mp, rage, timing);
        List<SkillCooldownChange>? changes = null;
        if (++_payments == 1)
        {
            budget.ApplyCooldown(unit, selected, changes = [], state.IsForecast ? state : null);
        }
        Trace("charged", target, changes);
    }

    public void Dispose() => Release();

    public void Release()
    {
        if (!_held) return;
        unit.FinishSkillCost(charge: false);
        _held = false;
        Trace("released", null);
    }

    private void Trace(string outcome, string? target, IReadOnlyList<SkillCooldownChange>? changes = null)
    {
        state.AddMessage(new BattleTrace(BattleTraceKind.SkillPayment, unit.Id, null,
            executionScope: state.CurrentExecutionScope)
        {
            Payment = new(budget.Id, selected.SelectionKey, budget.ChargeAt, outcome, target, mp, rage,
                unit.Mp, unit.Rage, unit.GetAbilityUsageCount(budget.UsageKey(selected)),
                state.IsForecast ? state.ProjectedCooldown : selected.CurrentCooldown, _payments, changes ?? [])
        });
    }
}
