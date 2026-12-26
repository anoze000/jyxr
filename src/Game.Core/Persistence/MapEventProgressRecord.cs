namespace Game.Core.Persistence;

public sealed record MapEventProgressRecord(
    IReadOnlyList<MapEventCompletionRecord>? CompletedEvents = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Shared { get; init; }
}

public sealed record MapEventCompletionRecord(
    string MapId,
    string LocationId,
    string EventId);
