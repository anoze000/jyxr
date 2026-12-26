using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Persistence;
using Result = Game.Core.Story.BattleOutcome;

namespace Game.Application.Formatters;

// Read-only projections. All labels, including random rewards, come from the opening,
// settled facts or a receipt on this save's branch. No callbacks are attached to rows.
public sealed class ChallengeFormatter(GameSession session)
{
    private string Field(string id) => session.ContentRepository.TryGetBattle(id, out var field) ? session.Display.Name(field) : id;
    private static string Origin(string option, string source, DataText display) => display.Ui("challenge.origin", option, source);

    public static string Opening(BattleInstance instance, DataText display = default)
    {
        var position = instance.SeriesPosition;
        var where = position == null ? display.Ui("challenge.single") :
            display.Ui("challenge.progress", position.Slot, position.Count, position.Attempt);
        return display.Ui("challenge.opening", where, instance.Stage, Origin(instance.Entry.OptionId, position?.SourceEntryId ?? instance.Entry.Id, display));
    }

    private string Outcome(Result result) => result switch
    {
        Result.Win => session.Display.Ui("challenge.win"), Result.Lose => session.Display.Ui("challenge.lose"), Result.Draw => session.Display.Ui("challenge.draw"),
        Result.Timeout => session.Display.Ui("challenge.timeout"), Result.Surrender => session.Display.Ui("challenge.surrender"), _ => session.Display.Ui("challenge.exit")
    };

    // Only a live board can resolve a unit's actual name source. Keep stored reports verbatim.
    public static BattleStatistics? CurrentStatistics(BattleState state, DataText display)
    {
        if (state.RuleSettings.Instance?.Entry.Statistics is not { Show: true } ||
            state.ReadStatistics() is not { } snapshot) return null;
        return snapshot with
        {
            Units = [.. snapshot.Units.Select(p => state.TryGetUnit(p.Unit) is { } unit
                ? p with { Name = display.Name(unit.Character) } : p)]
        };
    }

    public IReadOnlyList<InfoRow> Settlement(BattleState state, bool won)
    {
        if (session.IsRetired || !session.BattleService.OwnsBoard(state) ||
            state.RuleSettings.Instance is not { } opening) return [];
        var entry = opening.Entry;
        if (opening.SeriesPosition == null && entry.Rewards is not { Show: true } &&
            entry.Statistics is not { Show: true }) return [];

        var lines = new List<InfoRow>();
        var key = opening.ChallengeId.ToString("N");
        string reason = EndReason(state, session.Display) ?? (won ? session.Display.Ui("challenge.stage_win") : session.Display.Ui("challenge.stage_loss"));
        var text = session.Display.Ui("challenge.stage_end", Field(entry.BattleId), Opening(opening, session.Display), reason);
        if (entry.Rewards is { Show: true })
        {
            text += won ? "\n\n" + Forecast(entry.Id) : session.Display.Ui("challenge.unpaid_loss");
        }
        lines.Add(new(new("opening", key), session.Display.Ui("challenge.stage", opening.Stage, Field(entry.BattleId)), text));
        if (CurrentStatistics(state, session.Display) is { } snapshot)
        {
            var previous = session.BattleService.PreviousStages(state);
            var combined = previous == null ? snapshot.Rank() : previous.RankIncluding(snapshot);
            lines.Add(new(new("overall", key), session.Display.Ui("challenge.whole"), Ranking(combined, snapshot.PlayerTeam, snapshot)));
        }
        return lines;
    }

    private string Forecast(string entry)
    {
        var plan = session.BattleRewards.Preview(entry);
        string head = session.Display.Ui("challenge.tally", plan.Wins, plan.Claims);
        if (plan.Limited) return head + session.Display.Ui("challenge.max_claims");
        var lines = new List<string> { head, session.Display.Ui("challenge.forecast") };
        foreach (var grant in plan.Expected)
        {
            string label = grant.Kind switch
            {
                "experience" => grant.Id == "best" ? session.Display.Ui("challenge.best_exp") : session.Display.Ui("challenge.leader_exp"),
                "drop" => session.Display.Ui("challenge.pick_one"),
                _ => Prize(grant.Kind, grant.Id)
            };
            var amount = grant.Pool is { } pool ? "：" + string.Join("、", pool.Select(d =>
                d.Item == null ? session.Display.Ui("challenge.empty") : $"{Prize("item", d.Item)} × {d.Amount}")) : " × " + grant.Amount;
            lines.Add((grant.First ? session.Display.Ui("challenge.first") : "") + label + amount);
        }
        if (plan.Expected.IsEmpty) lines.Add(session.Display.Ui("challenge.no_rewards"));
        return string.Join("\n", lines);
    }

    private string Prize(string kind, string? id)
    {
        var content = session.ContentRepository;
        return kind switch
        {
            "silver" => session.Display.Ui("challenge.silver"),
            "item" or "drop" when id != null => content.TryGetItem(id, out var item) ? session.Display.Name(item) : id,
            "unlock" => session.Display.Ui("challenge.unlock") + id,
            "skillCap" when id != null =>
                (content.TryGetExternalSkill(id, out var external) ? session.Display.Name(external) :
                 content.TryGetInternalSkill(id, out var inner) ? session.Display.Name(inner) : id) + session.Display.Ui("challenge.skill_cap"),
            "experience" => (id == null ? session.Display.Ui("challenge.member") :
                session.State.Party.TryGetCharacter(id, out var member) ? session.Display.Name(member) : id) + session.Display.Ui("challenge.experience"),
            _ => session.Display.Ui("challenge.drop")
        };
    }

    internal string Receipt(BattleRewardRecord row, string separator)
    {
        var lines = new List<string>();
        string status = row.Limited ? session.Display.Ui("challenge.limited") : row.Counted ? session.Display.Ui("challenge.counted") : session.Display.Ui("challenge.uncounted");
        lines.Add((row.First ? session.Display.Ui("challenge.first_win") : session.Display.Ui("challenge.won")) + status);
        foreach (var line in row.Lines)
        {
            string note = line.Reason switch
            {
                "cap" => session.Display.Ui("challenge.cap"), "unlocked" => session.Display.Ui("challenge.unlocked"), "absent" => session.Display.Ui("challenge.absent"),
                "empty" => session.Display.Ui("challenge.no_item"), "noGain" => session.Display.Ui("challenge.no_gain"), _ => ""
            };
            lines.Add(session.Display.Ui("challenge.actual", Prize(line.Kind, line.Id), line.Expected, line.Actual, note));
        }
        if (!row.Limited && row.Lines.IsEmpty) lines.Add(session.Display.Ui("challenge.no_lines"));
        return string.Join(separator, lines);
    }

    private string Ranking(BattleRanking rank, int playerTeam, BattleStatistics? live = null)
    {
        // Combined ranks retain the first appearance. Only rebind a deployed party identity
        // on a live board; NPCs, absent members and journal snapshots keep their own names.
        string Name(BattleParticipant p) => live != null && p.Member
            ? live.Units.FirstOrDefault(x => x.Member && x.Character == p.Character &&
                x.Definition == p.Definition)?.Name ?? p.Name : p.Name;
        var lines = new List<string> { session.Display.Ui("challenge.best") +
            (rank.Best is { } best ? Name(best.Participant) : session.Display.Ui("challenge.none")) };
        foreach (var row in rank.Rows)
        {
            var side = row.Participant.Team == playerTeam ? session.Display.Ui("challenge.ally") : session.Display.Ui("challenge.enemy");
            lines.Add(session.Display.Ui("challenge.score", side, Name(row.Participant), $"{row.Score:0.##}") +
                session.Display.Ui("challenge.stats", row.Damage, row.Taken, row.Healing, row.Kills));
        }
        return string.Join("\n", lines);
    }

    public static string? EndReason(BattleState state, DataText display = default) =>
        EndReason(state.Decision, state.RuleSettings.Instance?.Entry, state.RuleSettings.PlayerTeam, display);

    private static string? EndReason(BattleDecision? decision, BattleEntry? entry, int playerTeam, DataText display) =>
        decision?.Cause switch
        {
            BattleEndCause.Surrender => display.Ui("challenge.surrendered"),
            BattleEndCause.Elimination => display.Ui(decision.Outcome.Kind == BattleOutcomeKind.Draw
                ? "challenge.empty_field" : "challenge.eliminated"),
            BattleEndCause.Objective => ObjectiveReason(entry, decision.RuleId!, playerTeam, display),
            _ => null
        };

    // Missing author prose defaults to the rule ID in the definition. Describe only
    // what was actually established; a composite condition need not identify one cause.
    private static string ObjectiveReason(BattleEntry? source, string id, int playerTeam, DataText display)
    {
        var rule = source?.Parameters.Objectives?.Rules.FirstOrDefault(r => r.Id == id);
        if (rule == null) return display.Ui("challenge.decided");
        if (rule.Reason != id) return rule.Reason;
        if (rule.Conditions is not [var condition]) return display.Ui("challenge.conditions_met");
        var target = condition.Target switch
        {
            "boss" => display.Ui("challenge.boss"),
            "team:1" or "team:2" => condition.Target == $"team:{playerTeam}" ? display.Ui("challenge.ally") : display.Ui("challenge.enemy"),
            "all" => display.Ui("challenge.field"),
            _ when condition.Target?.StartsWith("member:", StringComparison.Ordinal) == true => condition.Target[7..],
            _ => display.Ui("challenge.target")
        };
        return condition.Kind switch
        {
            ObjectiveKind.Ticks => display.Ui("challenge.ticks", condition.Value),
            ObjectiveKind.Rounds => display.Ui("challenge.rounds", condition.Value),
            ObjectiveKind.Actions => display.Ui("challenge.actions", condition.Value),
            ObjectiveKind.Alive => display.Ui("challenge.alive", target),
            ObjectiveKind.Defeated => condition.Target is "all" or "team:1" or "team:2"
                ? display.Ui("challenge.left", target) : display.Ui("challenge.defeated", target),
            ObjectiveKind.Count when condition.Maximum == 0 => display.Ui("challenge.no_survivors", target),
            ObjectiveKind.Count => display.Ui("challenge.amount", target),
            ObjectiveKind.Occupy => display.Ui("challenge.occupied", target),
            _ => display.Ui("challenge.phase")
        };
    }

    private string Reason(BattleStageReport row, BattleEntry entry)
    {
        if (row.Cause == BattleEndCause.Surrender) return session.Display.Ui("challenge.surrendered");
        if (row.Cause == BattleEndCause.Elimination) return row.Outcome == Result.Draw ? session.Display.Ui("challenge.empty_field") : session.Display.Ui("challenge.eliminated");
        if (row.Rule == null) return Outcome(row.Outcome);
        // Resolve against the exact round, since a candidate can override the parent rules.
        var stats = row.Statistics;
        var series = entry.Series;
        var source = series == null ? entry : series.Stages[series.Stages.Count == 1 ? 0 : stats.Slot - 1]
            .Entries.FirstOrDefault(e => e.Id == stats.Reference.SourceEntryId);
        return ObjectiveReason(source, row.Rule, stats.PlayerTeam, session.Display);
    }

    private void Report(List<InfoRow> rows, BattleEntry entry, BattleReport? report)
    {
        if (entry.Statistics is not { Show: true } || report == null || report.Stages.IsDefaultOrEmpty) return;
        var first = report.Stages[0].Statistics;
        rows.Add(new(new("overall", first.Reference.ChallengeId.ToString("N")), session.Display.Ui("challenge.overall", report.Stages.Length),
            session.Display.Ui("challenge.option_line", entry.OptionId) + Ranking(report.Rank(), first.PlayerTeam)));
        foreach (var row in report.Stages)
        {
            var stats = row.Statistics;
            var key = stats.Reference;
            var title = session.Display.Ui("challenge.stage_title", stats.Slot, stats.Attempt, Outcome(row.Outcome));
            rows.Add(new(new("stage", key.Key), title,
                session.Display.Ui("challenge.stage_detail", key.Stage, Field(key.BattleId), Origin(key.OptionId, key.SourceEntryId, session.Display)) +
                session.Display.Ui("challenge.end_reason", row.Tick, Reason(row, entry)) + Ranking(stats.Rank(), stats.PlayerTeam)));
        }
    }

    public IReadOnlyList<InfoRow> Journal()
    {
        if (session.IsRetired) return [];
        var rows = new List<InfoRow>();
        var state = session.State;
        var ending = session.BattleService.LastEnding;
        if (state.PendingChallenge is { } saved &&
            session.ContentRepository.BattleEntries.TryGetValue(saved.EntryId, out var entry) && entry.Series is { } plan)
        {
            var progress = SeriesCursor.Progress(plan, saved);
            string title = session.Display.Ui("challenge.paused", progress.Slot, saved.Total);
            string text = session.Display.Ui("challenge.completed", entry.OptionId, saved.History.Length) +
                session.Display.Ui("challenge.next", progress.Slot, saved.Total, progress.Attempt);
            if (entry.Rewards is { Show: true }) text += "\n\n" + Forecast(entry.Id);
            rows.Add(new(new("paused", saved.ChallengeId.ToString("N")), title, text));
            Report(rows, entry, saved.Report);
        }

        if (ending != null && !session.Payments.Issuing(ending.Id) && (ending.Entry.Series != null || ending.Entry.Statistics is { Show: true } ||
            ending.Entry.Rewards is { Show: true }))
        {
            var opening = ending.Opening;
            string text = session.Display.Ui("challenge.option", ending.Entry.OptionId);
            if (opening != null)
            {
                var final = opening.SeriesPosition is { } p
                    ? opening with { SeriesPosition = p with { Count = ending.Total } } : opening;
                text = $"{Field(opening.Entry.BattleId)}\n{Opening(final, session.Display)}";
            }
            var reason = ending.Outcome == Result.Cancel
                ? session.Display.Ui(opening == null ? "challenge.abandoned" : "challenge.cancelled")
                : EndReason(ending.Decision, opening?.Entry, ending.PlayerTeam, session.Display);
            text += session.Display.Ui("challenge.ended", reason ?? Outcome(ending.Outcome));
            if (ending.Entry.Rewards is { Show: true })
                text += state.Rewards.Find(ending.Id) == null ? session.Display.Ui("challenge.no_grant") : session.Display.Ui("challenge.see_receipt");
            rows.Add(new(new("ending", ending.Id.ToString("N")), session.Display.Ui("challenge.recent", Outcome(ending.Outcome)), text));
            Report(rows, ending.Entry, ending.Report);
        }

        if (state.Rewards.Snapshot() is { } receipts)
        {
            for (int i = receipts.Count - 1; i >= 0; i--)
            {
                var receipt = receipts[i];
                var key = receipt.Reference;
                if (session.Payments.Issuing(key.ChallengeId) ||
                    !session.ContentRepository.BattleEntries.TryGetValue(key.EntryId, out var current) ||
                    current.OptionId != key.OptionId || current.Rewards is not { Show: true }) continue;
                var title = ending?.Id == key.ChallengeId ? session.Display.Ui("challenge.current") : session.Display.Ui("challenge.historical", i+1);
                rows.Add(new(new("receipt", key.Key), $"{title} · {key.OptionId}",
                    session.Display.Ui("challenge.receipt", Field(key.BattleId), key.Stage, receipt.Round) +
                    $"{Origin(key.OptionId, key.SourceEntryId, session.Display)}\n\n{Receipt(receipt, "\n")}"));
            }
        }
        return rows;
    }
}
