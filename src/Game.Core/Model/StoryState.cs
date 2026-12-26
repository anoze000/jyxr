using Game.Core.Persistence;
using Game.Core.Story;

namespace Game.Core.Model;

public sealed partial class StoryState
{
    private readonly Dictionary<string, ExpressionValue> _variables = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ExchangeRecord> _exchanges = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ResourceChangeRecord> _resourceChanges = new(StringComparer.Ordinal);

    public ResourceChangeRecord? ResourceChange(string key) => _resourceChanges.GetValueOrDefault(key);

    public void RecordResourceChange(ResourceChangeRecord receipt)
    {
        if (receipt == null || string.IsNullOrWhiteSpace(receipt.Key) || receipt.Key.Trim() != receipt.Key ||
            receipt.Kind is not ("silver" or "item") ||
            (receipt.Kind == "silver" ? receipt.Target != "" : string.IsNullOrWhiteSpace(receipt.Target)) ||
            receipt.Before < 0 || receipt.Actual == 0 || (long)receipt.Before + receipt.Actual is < 0 or > int.MaxValue ||
            receipt.Actual != (receipt.AllowPartial ? Math.Max(-receipt.Before, receipt.Requested) : receipt.Requested) ||
            _exchanges.ContainsKey(receipt.Key) || !_resourceChanges.TryAdd(receipt.Key, receipt))
            throw new InvalidDataException($"无效或重复的收支凭据：{receipt?.Key}。");
    }

    public ExchangeRecord? Exchange(string key) => _exchanges.GetValueOrDefault(key);
    public void RecordExchange(ExchangeRecord receipt)
    {
        if (string.IsNullOrWhiteSpace(receipt.Key) || string.IsNullOrWhiteSpace(receipt.Table) ||
            receipt.Count <= 0 || receipt.Count > receipt.Requested || receipt.Level < 0 || receipt.Silver < 0 ||
            receipt.Cost < 0 || receipt.Yield < 0 || receipt.Hp < 0 || receipt.Mp < 0 ||
            _resourceChanges.ContainsKey(receipt.Key) || !_exchanges.TryAdd(receipt.Key, receipt))
            throw new InvalidDataException($"无效或重复的结算凭据：{receipt.Key}。");
    }

    private readonly HashSet<string> _completedStoryIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, StoryTimeKeyState> _timeKeys = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, ExpressionValue> Variables => _variables;

    public IReadOnlyCollection<string> CompletedStoryIds => _completedStoryIds;

    public IReadOnlyDictionary<string, StoryTimeKeyState> TimeKeys => _timeKeys;

    public string? LastStoryId { get; private set; }

    public static StoryState Restore(StoryStateRecord? record)
    {
        if (record is null)
        {
            return new StoryState();
        }

        var state = new StoryState();
        foreach (var (name, variable) in record.Variables)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ExpressionSymbol.Validate(name);
            state._variables.Add(name, variable.ToExpressionValue());
        }

        foreach (var storyId in record.CompletedStoryIds)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(storyId);
            state._completedStoryIds.Add(storyId);
        }

        foreach (var timeKeyRecord in record.TimeKeys ?? [])
        {
            var timeKey = StoryTimeKeyState.Restore(timeKeyRecord);
            state._timeKeys.Add(timeKey.Key, timeKey);
        }

        foreach (var task in record.Tasks ?? []) state.RestoreTask(task);
        foreach (var encounter in record.Encounters ?? []) state.Encounters.Record(encounter);
        foreach (var receipt in record.Exchanges ?? []) state.RecordExchange(receipt);
        foreach (var receipt in record.ResourceChanges ?? []) state.RecordResourceChange(receipt);
        state.LastStoryId = string.IsNullOrWhiteSpace(record.LastStoryId)
            ? null
            : record.LastStoryId;
        return state;
    }

    public bool TryGetVariable(string name, out ExpressionValue value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ExpressionSymbol.Validate(name);
        return _variables.TryGetValue(name, out value);
    }

    public void SetVariable(string name, ExpressionValue value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ExpressionSymbol.Validate(name);
        if (_variables.TryGetValue(name, out var current) && current.Kind != value.Kind)
        {
            throw new InvalidOperationException(
                $"Story variable '{name}' is {current.Kind} and cannot be changed to {value.Kind}.");
        }

        _variables[name] = value;
    }

    public bool RemoveVariable(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ExpressionSymbol.Validate(name);
        return _variables.Remove(name);
    }

    public StoryTimeKeyState SetTimeKey(
        string key,
        ClockState currentClock,
        int limitDays,
        string targetStoryId = "")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(currentClock);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limitDays);

        var startedAt = currentClock.ToRecord();
        var deadlineClock = ClockState.Restore(startedAt);
        deadlineClock.AdvanceDays(limitDays);
        var timeKey = new StoryTimeKeyState(
            key,
            startedAt,
            limitDays,
            deadlineClock.ToRecord(),
            targetStoryId);
        _timeKeys[key] = timeKey;
        return timeKey;
    }

    public void SetSlotDeadline(string key, ClockState clock, int slots, string storyId, bool inclusive)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slots);
        var start = clock.ToRecord();
        var end = ClockState.Restore(start);
        end.AdvanceTimeSlots(slots);
        _timeKeys[key] = new StoryTimeKeyState(key, start, 0, end.ToRecord(), storyId, slots, inclusive);
    }

    public bool RemoveTimeKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _timeKeys.Remove(key);
    }

    public bool HasTimeKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _timeKeys.ContainsKey(key);
    }

    public bool IsStoryCompleted(string storyId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storyId);
        return _completedStoryIds.Contains(storyId);
    }

    public void MarkCompleted(string storyId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storyId);
        _completedStoryIds.Add(storyId);
    }

    public void SetLastStory(string? storyId)
    {
        LastStoryId = string.IsNullOrWhiteSpace(storyId)
            ? null
            : storyId;
    }

    public StoryStateRecord ToRecord() =>
        new(
            _variables
                .OrderBy(static entry => entry.Key, StringComparer.Ordinal)
                .ToDictionary(
                    static entry => entry.Key,
                    static entry => StoryVariableRecord.FromExpressionValue(entry.Value),
                    StringComparer.Ordinal),
            _completedStoryIds.OrderBy(static id => id, StringComparer.Ordinal).ToArray(),
            LastStoryId,
            _timeKeys.Values
                .OrderBy(static timeKey => timeKey.Key, StringComparer.Ordinal)
                .Select(static timeKey => timeKey.ToRecord())
                .ToArray())
        {
            Encounters = Encounters.Snapshot(),
            Tasks = _tasks.Count == 0 ? null : _tasks.Values.OrderBy(t => t.Key, StringComparer.Ordinal)
                .Select(t => t.ToRecord()).ToArray(),
            ResourceChanges = _resourceChanges.Count == 0 ? null :
                _resourceChanges.Values.OrderBy(r => r.Key, StringComparer.Ordinal).ToArray(),
            Exchanges = _exchanges.Count == 0 ? null : _exchanges.Values.OrderBy(r => r.Key, StringComparer.Ordinal).ToArray(),
        };
}

public sealed class StoryTimeKeyState
{
    public StoryTimeKeyState(
        string key,
        ClockRecord startedAt,
        int limitDays,
        ClockRecord deadlineAt,
        string targetStoryId, int? limitSlots = null, bool inclusive = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(startedAt);
        if (limitSlots.HasValue)
        {
            if (limitSlots.Value <= 0 || limitDays != 0) throw new InvalidDataException("时辰期限无效。");
            var expected = ClockState.Restore(startedAt);
            expected.AdvanceTimeSlots(limitSlots.Value);
            if (expected.ToRecord() != deadlineAt) throw new InvalidDataException("时辰期限与起算点不符。");
        }
        else
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limitDays);
            if (inclusive) throw new InvalidDataException("旧按天期限不能更改端点。");
        }
        LimitSlots = limitSlots;
        Inclusive = inclusive;
        ArgumentNullException.ThrowIfNull(deadlineAt);

        Key = key;
        StartedAt = startedAt;
        LimitDays = limitDays;
        DeadlineAt = deadlineAt;
        TargetStoryId = targetStoryId;
    }

    public string Key { get; }

    public ClockRecord StartedAt { get; }

    public int LimitDays { get; }
    public int? LimitSlots { get; }
    public bool Inclusive { get; }

    public ClockRecord DeadlineAt { get; }

    public string TargetStoryId { get; }

    public static StoryTimeKeyState Restore(StoryTimeKeyRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        _ = ClockState.Restore(record.StartedAt);
        _ = ClockState.Restore(record.DeadlineAt);
        return new StoryTimeKeyState(
            record.Key,
            record.StartedAt,
            record.LimitDays,
            record.DeadlineAt,
            record.TargetStoryId, record.LimitSlots, record.Inclusive);
    }

    public StoryTimeKeyRecord ToRecord() =>
        new(Key, StartedAt, LimitDays, DeadlineAt, TargetStoryId) { LimitSlots = LimitSlots, Inclusive = Inclusive };
}
