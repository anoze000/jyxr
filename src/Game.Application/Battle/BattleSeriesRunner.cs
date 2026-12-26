using Game.Core.Definitions;
using Game.Core.Story;
using Game.Core.Persistence;

namespace Game.Application;

internal sealed partial class ApplicationStoryRuntimeHost
{
    public async ValueTask<BattleSeriesResult> ResolveSeriesAsync(BattleContext battle, BattleStep step,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entry = ResolveBattleEntry(battle.EntryId!);
        _session.State.SetCurrentReward(null);
        var plan = entry.Series ?? throw new InvalidOperationException("入口未声明连战。");
        var variables = _commandDispatcher.VariableMutations;
        var result = step.ResultVariable;
        Dictionary<string, ExpressionValue> Receipt(string status, string key) => new()
        {
            [result!] = ExpressionValue.FromString(status),
            [result + "_ref"] = ExpressionValue.FromString(key)
        };
        if (result != null) variables.ValidateReceipt(Receipt("", ""));
        var pending = _session.State.PendingChallenge;
        SeriesCursor cursor;
        if (pending?.EntryId == entry.Id)
        {
            var progress = SeriesCursor.Progress(plan, pending);
            int choice = await SeriesMenuAsync(entry.Id, "battle_resume",
                _session.Display.Ui("challenge.resume_prompt", entry.OptionId, progress.Slot, pending.Total, progress.Attempt),
                _session.Display.Ui("challenge.resume"), _session.Display.Ui("challenge.abandon"), _session.Display.Ui("challenge.later"), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsExecutionActive || !ReferenceEquals(pending, _session.State.PendingChallenge) || choice == 2)
                return Paused;
            if (choice == 1)
            {
                _session.State.SetPendingChallenge(null);
                _session.BattleService.AbandonDisplay(pending, entry);
                if (result != null) variables.PublishReceipt(Receipt("cancel", ""));
                return new(BattleOutcome.Cancel, null);
            }
            cursor = SeriesCursor.Check(_session, pending, _session.State.Party);
        }
        else
        {
            if (pending != null && plan.Carry?.PauseAfter.Count > 0)
                throw new StoryRuntimeException($"请先继续或放弃入口 {pending.EntryId} 的挑战。");
            pending = null;
            var evaluator = new ExpressionEvaluator();
            int total = step.CountOverride == null ? plan.Count :
                evaluator.Evaluate(step.CountOverride, ExpressionEnvironment).AsInt32("battle_entry count");
            if (!plan.AcceptsCount(total)) throw new StoryRuntimeException($"入口 {entry.Id} 的 count 超出连战表范围。");
            cursor = new(plan, total);
            var first = step.FirstEntry == null ? "" :
                evaluator.Evaluate(step.FirstEntry, ExpressionEnvironment).AsString("battle_entry select");
            if (first != "")
                cursor.Selected[0] = plan.Stages[0].Entries.FirstOrDefault(x => x.Id == first) ??
                    throw new StoryRuntimeException($"入口 {entry.Id} 的首关没有候选 {first}。");
        }

        BattleSeriesResult terminal;
        using (var run = _session.BattleService.BeginChallenge(entry.Id))
        {
            if (pending != null)
            {
                run.Resume(pending);
                _session.State.SetPendingChallenge(null);
            }
            terminal = await RunSeriesAsync(run, battle, plan, cursor, cancellationToken);
            if (IsExecutionActive && !terminal.Suspended)
                _session.BattleService.EndDisplay(run, terminal.Outcome, cursor.Total);
        }
        if (IsExecutionActive && result != null && !terminal.Suspended)
            variables.PublishReceipt(Receipt(terminal.Outcome.ToString().ToLowerInvariant(), terminal.Settlement?.Key ?? ""));
        return terminal;
    }

    private static BattleSeriesResult Paused => new(BattleOutcome.Cancel, null) { Suspended = true };

    private async ValueTask<BattleSeriesResult> RunSeriesAsync(BattleChallenge run, BattleContext battle,
        BattleSeries plan, SeriesCursor cursor, CancellationToken token)
    {
        var outcomes = Enum.GetValues<BattleOutcome>();
        while (IsExecutionActive)
        {
            token.ThrowIfCancellationRequested();
            // Repeated rows reuse the draw; distinct rows can roll independently.
            var round = cursor.Round;
            var choices = round.Entries;
            var source = cursor.Selected[cursor.DrawSlot] ??= choices[choices.Count == 1 ? 0 :
                _session.RandomService.NextInt(0, choices.Count)];
            var position = new BattleSeriesPosition(cursor.Index + 1, cursor.Total, ++cursor.Attempts[cursor.Index], source.Id);
            BattleOutcome outcome;
            BattleInstance opening;
            StoryRequestTicket ticket;
            using (var stage = run.OpenStage(source, position))
            {
                opening = stage.Instance;
                var field = battle with { BattleId = source.BattleId, AvailableOutcomes = outcomes };
                outcome = await ResolveStageAsync(field, stage, token);
                if (!IsExecutionActive) break;
                token.ThrowIfCancellationRequested();
                if (!Enum.IsDefined(outcome) || outcome != BattleOutcome.Cancel && !ReferenceEquals(run.CurrentStage, stage))
                    throw new InvalidOperationException("无效或已过期的场次结果。");
                ticket = stage.Ticket ?? throw new InvalidOperationException("连战缺少场次请求。");
                if (outcome == BattleOutcome.Cancel)
                {
                    ticket.Remaining = 0;
                    return new(BattleOutcome.Cancel, null);
                }
                if (round.Route(outcome) is SeriesRoute.Retry or SeriesRoute.Previous && cursor.RemainingRetries > 0)
                    run.PrepareRetry(stage.StartingHp);
                // The field expires with this stage. A later replay or retry cannot renew the budget.
                if (opening.Stage == 1 && plan.FirstCountField is { } key)
                {
                    var value = _session.ModState.WrittenBattleInt(key) ?? 0;
                    if (value != 0)
                    {
                        if (!plan.AcceptsCount(value))
                            throw new StoryRuntimeException($"入口 {run.Entry.Id} 的首次覆盖次数超出范围。");
                        cursor.Total = value;
                    }
                }
                run.CaptureCarry(stage);
            }

            var route = round.Route(outcome);
            bool repeat = route is SeriesRoute.Retry or SeriesRoute.Previous;
            bool canPause = plan.Carry?.PauseAfter.Contains(cursor.Index + 1) == true;
            bool more = cursor.Advance(source.Id, outcome);
            ticket.Remaining = more ? cursor.Total - cursor.Index : 0;
            if (!more)
            {
                var reference = new BattleSettlementReference(run.Id, opening.Stage, run.Entry.Id,
                    run.Entry.OptionId, source.BattleId, source.Id);
                if (outcome == BattleOutcome.Win && run.Entry.Rewards != null)
                    await SettleAsync(run, reference, token);
                return new(outcome, reference);
            }

            if (!plan.Confirm && !canPause) continue;
            var choice = await SeriesMenuAsync(run.Entry.Id, "battle_continue",
                _session.Display.Ui("challenge.continue_prompt", run.Entry.OptionId, cursor.Index + 1, cursor.Total, cursor.Attempts[cursor.Index]+1),
                repeat ? _session.Display.Ui("challenge.retry") : _session.Display.Ui("challenge.continue"),
                _session.Display.Ui("challenge.quit"), canPause ? _session.Display.Ui("challenge.pause") : null, token);
            token.ThrowIfCancellationRequested();
            if (!IsExecutionActive) break;
            if (choice == 2)
            {
                _session.State.SetPendingChallenge(run.Freeze(cursor.Total, cursor.History));
                return Paused;
            }
            if (choice == 1)
            {
                ticket.Remaining = 0;
                return new(BattleOutcome.Cancel, null);
            }
        }
        return new(BattleOutcome.Cancel, null);
    }

    private async ValueTask<int> SeriesMenuAsync(string entryId, string owner, string prompt,
        string proceed, string leave, string? pause, CancellationToken token)
    {
        using var request = _session.Execution.BeginRequest(owner, token);
        request.Ticket.Target = entryId;
        int cancel = owner == "battle_resume" ? 2 : 1;
        var choice = new ChoiceContext(_session.Display.Ui("challenge.narrator"), prompt, pause == null
            ? [new(0, proceed), new(1, leave)] : [new(0, proceed), new(1, leave), new(2, pause)])
            { CancelIndex = cancel };
        var selected = await request.ChooseAsync(_session, _externalHost, choice, 0);
        if (!request.CanReport || selected == null) return cancel;
        if (selected is < 0 or > 2 || selected == 2 && pause == null)
            throw new InvalidOperationException("无效的续战选项。");
        return request.Complete(selected switch { 0 => "continue", 1 => "cancelled", _ => "paused" })
            ? selected.Value : cancel;
    }
}
