using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

internal sealed class EncounterQueries(GameSession session)
{
    [ExpressionFunction("encounter_result")]
    public string Result(string pool, string trigger) => session.State.Story.Encounters.Find(pool, trigger)?.Choice ?? "";

    [ExpressionFunction("encounter_count")]
    public int Count(string pool, string candidate) => session.State.Story.Encounters.Count(pool, candidate);
}

internal sealed class EncounterCommands(GameSession session, StoryVariableMutationService variables, StoryExecutionContext context)
{
    private static Dictionary<string, ExpressionValue> Receipt(string result, string status, string choice) => new()
    {
        [result] = ExpressionValue.FromString(status),
        [result + "_key"] = ExpressionValue.FromString(choice)
    };

    private EncounterPool Prepare(string pool, string trigger, string result)
    {
        if (session.Execution.IsTerminal || !session.Execution.InExecution ||
            !session.ContentRepository.Encounters.Entries.TryGetValue(pool, out var definition) ||
            !EncounterLedger.ValidTrigger(trigger))
            throw new InvalidOperationException($"见闻 {pool}/{trigger} 需要有效执行、候选池和触发编号。");
        variables.ValidateReceipt(Receipt(result, "", ""));
        return definition;
    }

    [StoryCommand("encounter_pick")]
    public void Pick(string pool, string trigger, string result)
    {
        var definition = Prepare(pool, trigger, result);
        var state = session.State;
        var ledger = state.Story.Encounters;
        if (ledger.Find(pool, trigger) is { } old)
        {
            variables.PublishReceipt(Receipt(result, "replayed", old.Choice));
            return;
        }
        long now = StoryTimeKeyExpirationService.GetTotalTimeSlots(state.Clock);
        var frame = session.Conditions.Capture(ReadingContext.Game, context.Variables);
        var candidates = ledger.Eligible(definition, now, frame.Evaluate);
        var choice = session.Sampling.Pick(session.RandomService, candidates, definition.Fallback);
        var fallback = choice == definition.Fallback;
        ledger.Record(new(pool, trigger, choice, now, fallback, false));
        variables.PublishReceipt(Receipt(result, fallback ? "fallback" : "picked", choice));
    }

    [StoryCommand("encounter_claim")]
    public void Claim(string pool, string trigger, string result)
    {
        Prepare(pool, trigger, result);
        var ledger = session.State.Story.Encounters;
        var status = ledger.Claim(pool, trigger);
        variables.PublishReceipt(Receipt(result, status, ledger.Find(pool, trigger)?.Choice ?? ""));
    }
}
