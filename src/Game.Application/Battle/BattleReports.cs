using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Result = Game.Core.Story.BattleOutcome;

namespace Game.Application;

public sealed partial class BattleStage
{
    internal void RecordReport(Result outcome)
    {
        if (!ReferenceEquals(_owner.CurrentStage, this))
            throw new InvalidOperationException("统计场次已失效。");
        var decision = State?.Decision;
        // The story can collapse an undeclared terminal into 'lose'. Retain the observed outcome.
        var result = decision?.Cause == BattleEndCause.Surrender ? Result.Surrender : decision?.Outcome.Kind switch
        {
            BattleOutcomeKind.Draw => Result.Draw,
            BattleOutcomeKind.Timeout => Result.Timeout,
            BattleOutcomeKind.Winner => decision.Outcome.WinningTeam == State!.RuleSettings.PlayerTeam ? Result.Win : Result.Lose,
            _ => outcome
        };
        _owner.ObserveResult(Instance, result, decision, State?.RuleSettings.PlayerTeam ?? 0);
        if (Instance.Entry.Statistics == null) return;
        if (State?.ReadStatistics() is not { } statistics)
            throw new InvalidOperationException("统计场次未建场。");
        _owner.AppendReport(new(statistics, result, decision?.Cause, decision?.RuleId, State.Tick));
    }
}

public sealed partial class BattleChallenge
{
    private BattleReport? _report;

    internal void AppendReport(BattleStageReport stage)
    {
        var key = stage.Statistics.Reference;
        if (key.ChallengeId != Id || key.Stage != _stages || key.Stage != (_report?.Stages.Length ?? 0) + 1)
            throw new InvalidOperationException("连战统计重复或场序不连续。");
        _report = new(_report == null ? [stage] : _report.Stages.Add(stage));
        _session.State.SetBattleReport(_report);
    }

    // Check the original itinerary and each receipt before exposing the new slot. Totals are never trusted input.
    internal static void ValidateReport(BattleStageReport? row, BattleSettlementReference expected,
        BattleStatisticsPolicy policy, Result outcome, int slot, int attempt, int playerTeam, Party party)
    {
        static InvalidDataException Bad() => new("存档战果与挑战路径、队员或实际收支不符。");
        if (row?.Statistics is not { } field || field.Reference != expected || field.Slot != slot ||
            field.Attempt != attempt || field.PlayerTeam != playerTeam || field.Policy != policy ||
            row.Outcome != outcome || row.Tick < 0 || row.Cause is { } cause && !Enum.IsDefined(cause) ||
            field.Units.IsDefaultOrEmpty || field.Events.IsDefault) throw Bad();

        var units = new HashSet<string>(StringComparer.Ordinal);
        var members = new HashSet<string>(StringComparer.Ordinal);
        foreach (var u in field.Units)
        {
            if (u == null || string.IsNullOrWhiteSpace(u.Unit) || string.IsNullOrWhiteSpace(u.Character) ||
                string.IsNullOrWhiteSpace(u.Definition) || !units.Add(u.Unit) ||
                u.Member && (!members.Add(u.Character) || !party.TryGetCharacter(u.Character, out var actor) ||
                    u.Definition != actor.Definition.Id || u.Team != playerTeam)) throw Bad();
        }
        int sequence = 0;
        long tick = 0;
        var kills = new HashSet<(string, long)>();
        foreach (var e in field.Events)
        {
            if (e == null || e.Sequence != ++sequence || e.Tick < tick || e.Tick > row.Tick || e.Action < 0 ||
                e.Generation < 0 || !units.Contains(e.Source) || !units.Contains(e.Target) ||
                e.Cast != null && !units.Contains(e.Cast.Caster) ||
                e.Origin is { } origin && !Enum.IsDefined(origin) ||
                e.Requested < 0 || e.Incoming < 0 || e.Actual < 0 || e.Actual > e.Incoming ||
                e.Kill && (e.Origin is null or BattleDamageOrigin.CastCost || e.SourceTeam == e.TargetTeam ||
                    e.Actual == 0 || !kills.Add((e.Target, e.Generation)))) throw Bad();
            tick = e.Tick;
        }
    }
}
