namespace Game.Core.Definitions;

// Player preference belongs to the host. These are immutable rules for this entry only.
public sealed record BattleControl(bool NextAction, bool Rollback, bool WaitFrame,
    IReadOnlyList<ControlOverride> Overrides, ControlGauge? Gauge);

public sealed record ControlOverride(string Target, bool Automatic, string? Buff, string? Phase);

public sealed record ControlGauge(string Target, string? Buff, IReadOnlySet<string> Unless, bool Ready);
