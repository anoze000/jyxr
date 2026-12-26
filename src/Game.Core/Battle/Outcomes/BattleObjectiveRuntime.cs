using Game.Core.Definitions;

namespace Game.Core.Battle;

public enum BattleEndCause { Objective, Elimination, Surrender }

public sealed record BattleDecision(BattleOutcome Outcome, BattleEndCause Cause, string? RuleId, string Reason,
    ObjectiveCheck Check, long Tick, long CompletedActions, string? Phase);

public sealed partial class BattleState
{
    public BattleObjectives? Objectives => RuleSettings.Instance?.Entry.Parameters.Objectives;
    public BattleDecision? Decision { get; private set; }
    public long CompletedActions { get; private set; }
    private bool _stageClosed;
    internal bool CommandsClosed => Decision != null || _stageClosed;
    public bool CanSurrender => !CommandsClosed && Objectives?.Surrender != SurrenderPolicy.Disabled;

    // F40 and F41 must identify exactly the same instances, even after a phase or team change.
    internal bool MatchesCombatant(BattleUnit unit, string target) => target switch
    {
        "all" => true,
        "team:1" => unit.Team == 1,
        "team:2" => unit.Team == 2,
        "boss" => RuleSettings.EnemyOrigins.Any(o => o.Boss && o.UnitId == unit.Id),
        _ when target.StartsWith("member:", StringComparison.Ordinal) =>
            RuleSettings.DeployedMemberUnits?.Contains(unit.Id) == true && unit.Character.Id == target[7..],
        _ => unit.Character.Definition.Id == target[10..]
    };

    public void CloseStage()
    {
        if (_stageClosed || Objectives == null && Control == null && Candidates == null &&
            RuleSettings.Instance?.SeriesPosition == null && RuleSettings.Instance?.Entry.Statistics == null &&
            RuleSettings.Instance?.Entry.Rewards == null && RuleSettings.Instance?.Entry.Parameters.Exchange == null &&
            RuleSettings.Instance?.Entry.Parameters.Adaptation == null) return;
        RestoreForms();
        _stageClosed = true;
        CurrentAction = null;
    }

    public bool TrySurrender()
    {
        if ((Objectives == null && RuleSettings.Instance?.SeriesPosition == null) ||
            !CanSurrender || !HasStarted || IsForecast || _commandDepth != 0) return false;
        var result = Objectives?.Surrender == SurrenderPolicy.Draw ? BattleOutcome.Draw : Defeat();
        Finish(result, BattleEndCause.Surrender, null, "我方认输", ObjectiveCheck.Surrender);
        return true;
    }

    // Observe only coherent batches. No polling by a view or a forecast can end a live battle.
    internal void FinishBatch(ObjectiveCheck check)
    {
        if (_commandDepth != 1 || CommandsClosed || Field == null && Objectives == null) return;
        Field?.Observe(this, tick: check == ObjectiveCheck.Tick);
        if (Objectives == null || IsForecast || !HasStarted) return;
        if (check == ObjectiveCheck.ActionEnd) CompletedActions++;
        foreach (var rule in Objectives.Rules)
        {
            if (rule.At != ObjectiveCheck.Any && rule.At != check) continue;
            if (!(rule.RequireAll ? rule.Conditions.All(Met) : rule.Conditions.Any(Met))) continue;
            var outcome = rule.Result switch
            {
                ObjectiveResult.Win => new BattleOutcome(BattleOutcomeKind.Winner, RuleSettings.PlayerTeam),
                ObjectiveResult.Lose => Defeat(),
                ObjectiveResult.Draw => BattleOutcome.Draw,
                ObjectiveResult.Timeout => new BattleOutcome(BattleOutcomeKind.Timeout),
                _ => throw new InvalidOperationException("未知战斗结果。")
            };
            Finish(outcome, BattleEndCause.Objective, rule.Id, rule.Reason, check);
            return;
        }

        var natural = BattleOutcomeEvaluator.EvaluateSurvivors(this);
        if (natural.Kind != BattleOutcomeKind.Ongoing)
            Finish(natural, BattleEndCause.Elimination, null,
                natural.Kind == BattleOutcomeKind.Draw ? "双方均已退场" : "仅剩一方在场", check);
    }

    private BattleOutcome Defeat() => new(BattleOutcomeKind.Winner, RuleSettings.PlayerTeam == 1 ? 2 : 1);

    private void Finish(BattleOutcome outcome, BattleEndCause cause, string? id, string reason, ObjectiveCheck check)
    {
        Decision = new(outcome, cause, id, reason, check, Tick, CompletedActions, FieldPhase);
        CurrentAction = null;
    }

    private bool Met(ObjectiveCondition condition)
    {
        switch (condition.Kind)
        {
            case ObjectiveKind.Ticks: return Tick >= condition.Value;
            case ObjectiveKind.Rounds: return Tick / BattleBuffInstance.TimelineTicksPerRound >= condition.Value;
            case ObjectiveKind.Actions: return CompletedActions >= condition.Value;
            case ObjectiveKind.Phase: return FieldPhase == condition.Target;
        }
        var living = 0;
        foreach (var unit in _units)
        {
            if (!MatchesCombatant(unit, condition.Target!)) continue;
            if (!unit.IsAlive)
            {
                if (condition.Kind == ObjectiveKind.Defeated) return true;
                continue;
            }
            if (condition.Kind == ObjectiveKind.Alive) return true;
            if (condition.Kind == ObjectiveKind.Occupy && condition.Positions!.Contains(unit.Position)) return true;
            living++;
        }
        return condition.Kind == ObjectiveKind.Count && living >= condition.Minimum && living <= condition.Maximum;
    }
}
