using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

internal sealed class StoryTaskQueries(GameSession session)
{
    [ExpressionFunction("task_stage")]
    public string Stage(string key) => session.State.Story.FindTask(key)?.Stage ?? "";

    [ExpressionFunction("task_status")]
    public string Status(string key) => session.State.Story.FindTask(key)?.Status ?? "missing";

    [ExpressionFunction("task_revision")]
    public int Revision(string key) => session.State.Story.FindTask(key)?.Revision ?? 0;

    [ExpressionFunction("task_ready")]
    public bool Ready(string key, string stage) =>
        session.State.Story.FindTask(key) is { Status: "waiting" } task && task.Stage == stage &&
        (task.Deadline == null || !StoryTimeKeyExpirationService.IsDue(session.State.Clock, task.Deadline));
}

internal sealed class StoryTaskCommands(GameSession session, StoryVariableMutationService variables)
{
    [StoryCommand("task_wait")]
    public StoryCommandResult Wait(string key, string stage, string target, int slots = 0,
        string timeoutStory = "", int expectedRevision = 0, bool expireAtDeadline = true)
    {
        session.ContentRepository.GetStorySegment(target);
        if (slots > 0) session.ContentRepository.GetStorySegment(timeoutStory);
        var state = session.State;
        var previous = state.Story.FindTask(key);
        state.Story.WaitForTask(key, stage, target, expectedRevision, state.Clock, slots, timeoutStory, expireAtDeadline);
        if (!ReferenceEquals(previous, state.Story.FindTask(key))) session.Events.Publish(new StoryStateChangedEvent());
        return StoryCommandResult.Suspend();
    }

    [StoryCommand("task_cancel")]
    public void Cancel(string key, string stage, string result, int revision = 0)
    {
        variables.ValidateTextResult(result);
        var status = Claim(key, stage, revision, "cancelled", out _);
        variables.Assign(result, ExpressionValue.FromString(status));
    }

    [StoryCommand("task_resume")]
    public async ValueTask<StoryCommandResult> Resume(string key, string stage, string result, int revision = 0,
        CancellationToken cancellationToken = default)
    {
        variables.ValidateTextResult(result);
        using var execution = session.Execution.Begin($"resume task '{key}'", cancellationToken);
        var state = session.State;
        var status = Claim(key, stage, revision, "completed", out var task);
        if (status == "completed")
        {
            // Claim inside the outer checkpoint before running the successor. A fault restores both.
            using var scope = session.Execution.EnterContinuation();
            var outcome = await session.StoryService.ExecuteAsync(task!.Target, cancellationToken: execution.Token);
            if (outcome != StoryOutcome.Completed)
            {
                execution.Complete();
                return StoryCommandResult.End(outcome);
            }
            if (state.Story.FindTask(key)?.Status == "waiting") status = "waiting";
        }
        if (state == session.State && !session.Execution.IsTerminal)
            variables.Assign(result, ExpressionValue.FromString(status));
        execution.Complete();
        return StoryCommandResult.None;
    }

    private string Claim(string key, string stage, int revision, string status, out StoryTask? task)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(stage);
        ArgumentOutOfRangeException.ThrowIfNegative(revision);
        var state = session.State;
        task = state.Story.FindTask(key);
        if (task == null) return "missing";
        if (task.Stage != stage || revision != 0 && revision != task.Revision) return "stale";
        if (task.Status != "waiting") return "closed";
        if (task.Deadline != null && StoryTimeKeyExpirationService.IsDue(state.Clock, task.Deadline)) return "due";
        return state.Story.TryClaimTask(task, status) ? status : "stale";
    }
}
