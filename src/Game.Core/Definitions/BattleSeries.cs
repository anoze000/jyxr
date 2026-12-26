using Game.Core.Story;

namespace Game.Core.Definitions;

// The schedule references resolved, non-recursive entries. A draw selects an index, not a distinct key.
public enum SeriesRoute { End, Next, Retry, Previous }

public sealed record BattleSeriesRound(IReadOnlyList<BattleEntry> Entries,
    SeriesRoute Win, SeriesRoute Lose, SeriesRoute Timeout, SeriesRoute Draw)
{
    public SeriesRoute Route(BattleOutcome outcome) => outcome switch
    {
        BattleOutcome.Win => Win,
        BattleOutcome.Lose => Lose,
        BattleOutcome.Timeout => Timeout,
        BattleOutcome.Draw => Draw,
        _ => SeriesRoute.End
    };
}

public sealed record BattleSeries(IReadOnlyList<BattleSeriesRound> Stages, int Count, int Retries, bool Confirm,
    string? FirstCountField, bool RestoreOnRetry)
{
    public SeriesCarryPolicy? Carry { get; init; }
    public const int Limit = 128;
    public bool AcceptsCount(int value) => value is > 0 and <= Limit && (Stages.Count == 1 || value <= Stages.Count);
}

public sealed record SeriesCarryPolicy(bool Hp, bool Mp, bool Rage, bool Buffs, bool Cooldowns,
    bool Uses, bool Roster, bool Limits, IReadOnlySet<int> PauseAfter, string Schedule);

// Stage is the unique opening number. Slot is the logical round; retries and fallback never reuse an opening.
public sealed record BattleSeriesPosition(int Slot, int Count, int Attempt, string SourceEntryId);

public sealed record BattleSettlementReference(Guid ChallengeId, int Stage, string EntryId,
    string OptionId, string BattleId, string SourceEntryId)
{
    public string Key => $"{ChallengeId:N}:{Stage}";
}

public sealed record BattleSeriesResult(BattleOutcome Outcome, BattleSettlementReference? Settlement)
{
    public bool Suspended { get; init; }
}
