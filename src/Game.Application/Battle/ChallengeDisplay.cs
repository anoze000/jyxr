using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Persistence;
using Result = Game.Core.Story.BattleOutcome;

namespace Game.Application;

// A display-only ending for the last run. The last completed stage can be a win even
// when the player subsequently withdraws. Never infer the final route from that win.
internal sealed record ChallengeEnding(Guid Id, BattleEntry Entry, int Total, Result Outcome,
    BattleReport? Report, BattleInstance? Opening, BattleDecision? Decision, int PlayerTeam);

public sealed partial class BattleService
{
    internal ChallengeEnding? LastEnding { get; private set; }
    internal BattleReport? PreviousStages(BattleState state) =>
        OwnsBoard(state) ? _challenge?.CompletedReport : null;

    internal bool OwnsBoard(BattleState state) => ReferenceEquals(_challenge?.CurrentStage?.State, state);

    internal void EndDisplay(BattleChallenge run, Result outcome, int total)
    {
        if (!ReferenceEquals(_challenge, run)) return;
        var report = run.CompletedReport;
        var last = report?.Stages.LastOrDefault();
        var actual = outcome == Result.Cancel ? outcome : last?.Outcome ?? run.LastResult ?? outcome;
        LastEnding = new(run.Id, run.Entry, total, actual, report, run.LastOpening,
            actual == Result.Cancel ? null : run.LastDecision, run.LastPlayerTeam);
    }

    internal void AbandonDisplay(SeriesCheckpoint saved, BattleEntry entry) =>
        LastEnding = new(saved.ChallengeId, entry, saved.Total, Result.Cancel,
            saved.Report, null, null, 0);
}

public sealed partial class BattleChallenge
{
    internal BattleReport? CompletedReport => _report;
    internal BattleInstance? LastOpening { get; private set; }
    internal Result? LastResult { get; private set; }
    internal BattleDecision? LastDecision { get; private set; }
    internal int LastPlayerTeam { get; private set; }

    internal void ObserveResult(BattleInstance opening, Result result, BattleDecision? decision, int playerTeam)
    {
        LastOpening = opening;
        LastResult = result;
        LastDecision = decision;
        LastPlayerTeam = playerTeam;
    }
}
