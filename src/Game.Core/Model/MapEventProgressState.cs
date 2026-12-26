using Game.Core.Persistence;

namespace Game.Core.Model;

public sealed class MapEventProgressState
{
    private readonly HashSet<MapEventKey> _completedEvents = [];

    private readonly HashSet<string> _shared = new(StringComparer.Ordinal);
    public bool HasShared(string key) => _shared.Contains(key);
    public void MarkShared(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _shared.Add(key);
    }

    public IReadOnlyCollection<MapEventKey> CompletedEvents => _completedEvents;

    public static MapEventProgressState Restore(MapEventProgressRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var state = new MapEventProgressState();
        foreach (var completedEvent in record.CompletedEvents ?? [])
        {
            state._completedEvents.Add(CreateKey(
                completedEvent.MapId,
                completedEvent.LocationId,
                completedEvent.EventId));
        }

        foreach (var key in record.Shared ?? [])
            if (string.IsNullOrWhiteSpace(key) || !state._shared.Add(key))
                throw new InvalidDataException($"共享事件键无效或重复：{key}。");
        return state;
    }

    public bool IsCompleted(string mapId, string locationId, string eventId)
    {
        return _completedEvents.Contains(CreateKey(mapId, locationId, eventId));
    }

    public void MarkCompleted(string mapId, string locationId, string eventId)
    {
        _completedEvents.Add(CreateKey(mapId, locationId, eventId));
    }

    public MapEventProgressRecord ToRecord() =>
        new(_completedEvents
            .OrderBy(static key => key.MapId, StringComparer.Ordinal)
            .ThenBy(static key => key.LocationId, StringComparer.Ordinal)
            .ThenBy(static key => key.EventId, StringComparer.Ordinal)
            .Select(static key => new MapEventCompletionRecord(
                key.MapId,
                key.LocationId,
                key.EventId))
            .ToArray())
        {
            Shared = _shared.Count == 0 ? null : _shared.Order(StringComparer.Ordinal).ToArray(),
        };

    private static MapEventKey CreateKey(string mapId, string locationId, string eventId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mapId);
        ArgumentException.ThrowIfNullOrWhiteSpace(locationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);
        return new MapEventKey(mapId, locationId, eventId);
    }
}

public readonly record struct MapEventKey(string MapId, string LocationId, string EventId);
