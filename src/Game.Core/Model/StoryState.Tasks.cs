using Game.Core.Persistence;

namespace Game.Core.Model;

public sealed record StoryTask(string Key, string Stage, int Revision, string Status, string Target,
    StoryTimeKeyState? Deadline)
{
    public StoryTaskRecord ToRecord() => new(Key, Stage, Revision, Status, Target, Deadline?.ToRecord());
}

public sealed partial class StoryState
{
    private readonly Dictionary<string, StoryTask> _tasks = new(StringComparer.Ordinal);
    public IReadOnlyCollection<StoryTask> Tasks => _tasks.Values;
    public StoryTask? FindTask(string key) => _tasks.GetValueOrDefault(key);

    private static bool Valid(string? key) => !string.IsNullOrWhiteSpace(key) && key.Trim() == key;

    private void RestoreTask(StoryTaskRecord record)
    {
        var timer = record.Deadline == null ? null : StoryTimeKeyState.Restore(record.Deadline);
        if (!Valid(record.Key) || !Valid(record.Stage) || record.Revision < 1 ||
            record.Status is not ("waiting" or "completed" or "cancelled" or "timeout") ||
            (record.Status == "waiting" ? !Valid(record.Target) : record.Target != "" || timer != null) ||
            timer != null && (timer.Key != record.Key || timer.LimitSlots == null ||
                !Valid(timer.TargetStoryId)) ||
            !_tasks.TryAdd(record.Key, new(record.Key, record.Stage, record.Revision, record.Status, record.Target, timer)))
            throw new InvalidDataException($"任务记录无效或重复：{record.Key}。");
    }

    public void WaitForTask(string key, string stage, string target, int expectedRevision,
        ClockState clock, int slots, string timeoutStory, bool expireAtDeadline = true)
    {
        if (!Valid(key) || !Valid(stage) || !Valid(target) || slots < 0 || expectedRevision < 0 ||
            (slots == 0 ? timeoutStory != "" || !expireAtDeadline : !Valid(timeoutStory)))
            throw new ArgumentException("任务需要明确的键、阶段、后继和匹配的可选期限。");
        var old = FindTask(key);
        // Re-entering the same setup must not extend a deadline or reopen a claimed reward.
        if ((old?.Revision ?? 0) != expectedRevision || old?.Status == "waiting") return;
        StoryTimeKeyState? timer = null;
        if (slots > 0)
        {
            var end = ClockState.Restore(clock.ToRecord());
            end.AdvanceTimeSlots(slots);
            timer = new StoryTimeKeyState(key, clock.ToRecord(), 0, end.ToRecord(), timeoutStory, slots, expireAtDeadline);
        }
        _tasks[key] = new(key, stage, checked(expectedRevision + 1), "waiting", target, timer);
    }

    public bool TryClaimTask(StoryTask task, string outcome)
    {
        if (outcome is not ("completed" or "cancelled" or "timeout"))
            throw new ArgumentException("未知任务结果。");
        if (task.Status != "waiting" || !ReferenceEquals(task, FindTask(task.Key))) return false;
        _tasks[task.Key] = task with { Status = outcome, Target = "", Deadline = null };
        return true;
    }
}
