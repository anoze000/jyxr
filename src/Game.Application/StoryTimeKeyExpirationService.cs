using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Story;

namespace Game.Application;

public sealed class StoryTimeKeyExpirationService
{
    private readonly GameSession _session;

    public StoryTimeKeyExpirationService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    public IReadOnlyList<ExpiredStoryTimeKey> CheckExpired()
    {
        var clock = _session.State.Clock;
        var state = _session.State;
        var expired = state.Story.TimeKeys.Values.Select(t => new ExpiredStoryTimeKey(state, t))
            .Concat(state.Story.Tasks.Where(t => t.Deadline != null)
                .Select(t => new ExpiredStoryTimeKey(state, t.Deadline!) { Task = t }))
            .Where(entry => IsDue(clock, entry.TimeKey))
            .OrderBy(static entry => GetTotalTimeSlots(entry.TimeKey.DeadlineAt))
            .ThenBy(static entry => entry.TimeKey.Key, StringComparer.Ordinal)
            .ToArray();
        if (expired.Length == 0)
        {
            return [];
        }

        var results = new List<ExpiredStoryTimeKey>(expired.Length);
        foreach (var entry in expired)
        {
            var timeKey = entry.TimeKey;
            if (!string.IsNullOrWhiteSpace(timeKey.TargetStoryId))
            {
                results.Add(entry);
            }
            else
            {
                _session.State.Story.RemoveTimeKey(timeKey.Key);
            }
        }

        if (results.Count != expired.Length) _session.Events.Publish(new StoryStateChangedEvent());
        return results;
    }

    public async Task<bool> ExecuteAsync(ExpiredStoryTimeKey expired, CancellationToken cancellationToken = default)
    {
        var state = _session.State;
        var current = expired.TimeKey;
        bool Valid() => ReferenceEquals(expired.State, _session.State) && IsDue(state.Clock, current) &&
            (expired.Task is { } task ? ReferenceEquals(task.Deadline, current) &&
                ReferenceEquals(task, state.Story.FindTask(task.Key)) :
                state.Story.TimeKeys.TryGetValue(current.Key, out var live) && ReferenceEquals(current, live));
        if (!Valid()) return false;
        using var execution = _session.Execution.Begin($"timed story '{current.TargetStoryId}'", cancellationToken);
        if (!Valid()) { execution.Complete(); return false; }
        if (expired.Task != null) state.Story.TryClaimTask(expired.Task, "timeout");
        else state.Story.RemoveTimeKey(current.Key);
        _session.Events.Publish(new StoryStateChangedEvent());
        var outcome = await _session.StoryService.ExecuteAsync(current.TargetStoryId, cancellationToken: execution.Token);
        execution.Complete();
        return outcome == StoryOutcome.Completed &&
            _session.MapService.ReturnToMap(expired.State, $"timed story '{current.TargetStoryId}' completed");
    }

    internal static bool IsDue(ClockState current, StoryTimeKeyState key) =>
        IsDue(GetTotalTimeSlots(current), key);

    internal static bool IsDue(long at, StoryTimeKeyState key) =>
        key.Inclusive ? at >= GetTotalTimeSlots(key.DeadlineAt) : at > GetTotalTimeSlots(key.DeadlineAt);

    internal static long GetTotalTimeSlots(ClockState clock) =>
        (long)clock.TotalDays * ClockState.TimeSlotsPerDay + (int)clock.TimeSlot;

    internal static long GetTotalTimeSlots(ClockRecord clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var totalDays =
            ((long)clock.Year - 1) * ClockState.DaysPerYear +
            (clock.Month - 1) * ClockState.DaysPerMonth +
            clock.Day - 1;
        return totalDays * ClockState.TimeSlotsPerDay + (int)clock.TimeSlot;
    }
}

public sealed record ExpiredStoryTimeKey(GameState State, StoryTimeKeyState TimeKey)
{
    internal StoryTask? Task { get; init; }
}
