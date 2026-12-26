using Game.Core.Definitions;

namespace Game.Core.Battle;

public sealed class BattleBuffInstance
{
    public const int TimelineTicksPerRound = 50;

    public BattleBuffInstance(
        BuffDefinition definition,
        int level,
        int remainingTurns,
        string sourceUnitId,
        long appliedAtActionSerial)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        ArgumentOutOfRangeException.ThrowIfLessThan(remainingTurns, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceUnitId);

        Definition = definition;
        Level = level;
        RemainingTurns = remainingTurns;
        SourceUnitId = sourceUnitId;
        AppliedAtActionSerial = appliedAtActionSerial;
        TicksUntilRound = Interval;
        _skip = definition.BuffRules?.SkipFirst == true;
    }

    public BuffDefinition Definition { get; }

    public int Level { get; private set; }

    public int RemainingTurns { get; private set; }

    public string SourceUnitId { get; }

    public long AppliedAtActionSerial { get; }

    public int TicksUntilRound { get; private set; }

    private int Interval => Definition.BuffRules?.IntervalTicks ?? TimelineTicksPerRound;
    private bool _skip;
    internal bool SkipPending => _skip;
    internal void ResumeClock(int ticks, bool skip)
    {
        TicksUntilRound = ticks;
        _skip = skip;
    }
    internal bool HasClockProgress => TicksUntilRound != Interval || !_skip && Definition.BuffRules?.SkipFirst == true;

    internal BattleBuffInstance ForecastCopy() => (BattleBuffInstance)MemberwiseClone();

    internal bool SkipEdge()
    {
        if (!_skip) return false;
        _skip = false;
        return true;
    }

    internal BattleBuffInstance Configure(BuffMerge plan, BattleBuffInstance? previous)
    {
        // Replace the object even on refresh: a queued edge must never act on its successor.
        if (previous != null && plan.Result == "refreshed")
        {
            var updated = new BattleBuffInstance(Definition, plan.Level, plan.Turns,
                previous.SourceUnitId, previous.AppliedAtActionSerial);
            if (Definition.BuffRules!.ResetClock == false)
            {
                updated.TicksUntilRound = previous.TicksUntilRound;
                updated._skip = previous._skip;
            }
            return updated;
        }
        Level = plan.Level;
        RemainingTurns = plan.Turns;
        return this;
    }

    public bool IsExpired => RemainingTurns <= 0;

    public void Strengthen(int levelDelta, int turnDelta)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(levelDelta);
        ArgumentOutOfRangeException.ThrowIfNegative(turnDelta);

        Level = (int)Math.Min(int.MaxValue, (long)Level + levelDelta);
        RemainingTurns = (int)Math.Min(int.MaxValue, (long)RemainingTurns + turnDelta);
    }

    internal void Reduce(int levelReduction, int turnReduction)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(levelReduction);
        ArgumentOutOfRangeException.ThrowIfNegative(turnReduction);

        Level = Math.Max(0, Level - levelReduction);
        RemainingTurns = Math.Max(0, RemainingTurns - turnReduction);
    }

    internal bool AdvanceTimeline()
    {
        TicksUntilRound--;
        if (TicksUntilRound > 0)
        {
            return false;
        }

        TicksUntilRound = Interval;
        return true;
    }

    internal void ConsumeRound() => RemainingTurns--;
}
