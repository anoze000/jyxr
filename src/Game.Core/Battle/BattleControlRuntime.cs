using Game.Core.Definitions;

namespace Game.Core.Battle;

public enum BattleDriver { Manual, Delegated, Computer, ForcedManual, ForcedAuto }

public sealed partial class BattleState
{
    public BattleControl? Control => RuleSettings.Instance?.Entry.Parameters.Control;
    public bool AcceptsCommands => !CommandsClosed;

    public BattleDriver ResolveDriver(BattleUnit unit, bool automatic)
    {
        if (unit.Team != RuleSettings.PlayerTeam) return BattleDriver.Computer;
        if (Control is { } policy)
            foreach (var rule in policy.Overrides)
                if ((rule.Phase == null || rule.Phase == FieldPhase) &&
                    (rule.Buff == null || unit.HasBuff(rule.Buff)) && MatchesCombatant(unit, rule.Target))
                    return rule.Automatic ? BattleDriver.ForcedAuto : BattleDriver.ForcedManual;
        return automatic ? BattleDriver.Delegated : BattleDriver.Manual;
    }

    // Select the exception while the action's statuses are still present, before action-end expiry.
    internal double? ControlRemainder(BattleUnit unit, double threshold)
    {
        if (Control?.Gauge is not { } gauge || !MatchesCombatant(unit, gauge.Target)) return null;
        if (gauge.Buff == null || !unit.HasBuff(gauge.Buff) || gauge.Unless.Any(unit.HasBuff)) return 0;
        return gauge.Ready ? threshold : Math.Clamp(unit.ActionGauge - threshold, 0, threshold);
    }
}
