using Game.Core.Affix;

namespace Game.Core.Battle;

internal sealed record BattleRecoveryResult(
    int RequestedAmount,
    int ResolvedAmount,
    int ActualAmount);

internal sealed class BattleRecoveryResolver(BattleHookTrigger triggerHooks)
{
    public int ApplyAndReport(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        BattleRecoveryKind kind,
        int amount,
        HookTiming timing,
        string? abilityId = null)
    {
        var actual = Apply(state, source, target, kind, amount, abilityId ?? timing.ToString()).ActualAmount;
        if (actual > 0)
        {
            var hp = kind == BattleRecoveryKind.Hp;
            state.AddMessage(new BattleFact(
                hp ? BattleFactKind.Healed : BattleFactKind.MpRecovered,
                target.Id,
                timing,
                detail: BattleFact.FormatAmount(actual),
                resource: new BattleResourceChange(actual, hp ? target.Hp : target.Mp, abilityId)));
        }

        return actual;
    }

    public BattleRecoveryResult Apply(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        BattleRecoveryKind kind,
        int amount, string? detail = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegative(amount);

        if (target.HasFallen) return new(amount, 0, 0);
        var context = triggerHooks(
            state,
            HookTiming.BeforeRecoveryResolved,
            target,
            hookContext =>
            {
                hookContext.Source = source;
                hookContext.Target = target;
                hookContext.RecoveryKind = kind;
                hookContext.RecoveryAmount = amount;
            });
        var resolvedAmount = Math.Max(0, context.RecoveryAmount ?? amount);
        var actualAmount = kind switch
        {
            BattleRecoveryKind.Hp => target.RestoreHp(resolvedAmount),
            BattleRecoveryKind.Mp => target.RestoreMp(resolvedAmount),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
        if (kind == BattleRecoveryKind.Hp)
            state.RecordHealth(source, target, null, amount, resolvedAmount, actualAmount, detail);
        return new BattleRecoveryResult(amount, resolvedAmount, actualAmount);
    }
}
