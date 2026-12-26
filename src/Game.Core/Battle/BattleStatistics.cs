using System.Collections.Immutable;
using Game.Core.Definitions;
using Result = Game.Core.Story.BattleOutcome;

namespace Game.Core.Battle;

// Entry-wide weights. A share of 1 earns the full weight; each confirmed kill earns a fixed bonus.
public sealed record BattleStatisticsPolicy(int Damage = 100, int Taken = 100, int Healing = 100,
    int Kill = 1, bool SelfHealing = true, bool Show = true);

public sealed record BattleParticipant(string Unit, string Character, string Definition, string Name,
    int Team, bool Member);

public sealed record BattleContributionEvent(int Sequence, long Tick, long Action, long? Hit, long? ParentHit,
    string Source, string Target, int SourceTeam, int TargetTeam, long Generation,
    BattleDamageOrigin? Origin, string? Detail, string? Rule, BattleCastSource? Cast,
    int Requested, int Incoming, int Actual, bool Kill = false)
{
    // Secondary losses have a real recipient but no new attack budget.
    internal bool Secondary => Origin is BattleDamageOrigin.Transfer or BattleDamageOrigin.Share;
}

public sealed record BattleStatistics(BattleSettlementReference Reference, int Slot, int Attempt,
    int PlayerTeam, BattleStatisticsPolicy Policy, ImmutableArray<BattleParticipant> Units,
    ImmutableArray<BattleContributionEvent> Events)
{
    public BattleRanking Rank() => BattleRanking.Calculate([this]);
}

public sealed record BattleStageReport(BattleStatistics Statistics, Result Outcome,
    BattleEndCause? Cause, string? Rule, long Tick);

public sealed record BattleReport(ImmutableArray<BattleStageReport> Stages)
{
    public BattleRanking Rank() => BattleRanking.Calculate(Stages.Select(s => s.Statistics));

    public BattleRanking RankIncluding(BattleStatistics current)
    {
        if (Stages.IsDefaultOrEmpty || Stages[^1].Statistics is not { } last ||
            last.Reference.ChallengeId != current.Reference.ChallengeId || last.Reference.Stage + 1 != current.Reference.Stage ||
            last.Reference.EntryId != current.Reference.EntryId || last.Reference.OptionId != current.Reference.OptionId ||
            last.Policy != current.Policy || last.PlayerTeam != current.PlayerTeam)
            throw new InvalidOperationException("只能合并同一挑战紧接的下一场统计。");
        return BattleRanking.Calculate(Stages.Select(s => s.Statistics).Append(current));
    }

    public BattleStageReport? Find(BattleSettlementReference reference) =>
        Stages.FirstOrDefault(s => s.Statistics.Reference == reference);
}

public sealed partial class BattleState
{
    private List<BattleContributionEvent>? _statistics;
    private Dictionary<string,int>? _initialTeams;

    internal void RegisterParticipant(BattleUnit unit)
    {
        if (RuleSettings.Instance?.Entry.Statistics != null)
            (_initialTeams ??= new(StringComparer.Ordinal)).Add(unit.Id, unit.Team);
    }

    internal int RecordHealth(BattleUnit source, BattleUnit target, BattleDamageOrigin? origin,
        int requested, int incoming, int actual, string? detail)
    {
        if (_initialTeams == null || IsForecast || CommandsClosed) return -1;
        _statistics ??= [];
        int index = _statistics.Count;
        _statistics.Add(new(index + 1, Tick, ActionSerial, HitNumber, ParentHit, source.Id, target.Id,
            source.Team, target.Team, target.LifeGeneration, origin, detail, CurrentExecutionScope?.RuleSource,
            CastSource, requested, incoming, actual));
        return index;
    }

    internal void CreditKill(int index)
    {
        if (index < 0) return;
        var loss = _statistics![index];
        if (loss.SourceTeam != loss.TargetTeam && loss.Origin != BattleDamageOrigin.CastCost)
            _statistics[index] = loss with { Kill = true };
    }

    // Projection only: no listeners, drops, profile changes or clearing on read.
    public BattleStatistics? ReadStatistics()
    {
        if (IsForecast || RuleSettings.Instance is not { Entry.Statistics: { } policy } instance) return null;
        var entry = instance.Entry;
        var position = instance.SeriesPosition;
        var reference = new BattleSettlementReference(instance.ChallengeId, instance.Stage, entry.Id,
            entry.OptionId, entry.BattleId, position?.SourceEntryId ?? entry.Id);
        return new(reference, position?.Slot ?? 1, position?.Attempt ?? 1, RuleSettings.PlayerTeam, policy,
            Units.Select(u => new BattleParticipant(u.Id, u.Character.Id, u.Character.Definition.Id,
                u.Character.Name, _initialTeams!.GetValueOrDefault(u.Id, u.Team),
                RuleSettings.DeployedMemberUnits?.Contains(u.Id) == true)).ToImmutableArray(),
            _statistics?.ToImmutableArray() ?? []);
    }
}
