using System.Text.Json.Serialization;
using Game.Core.Story;

namespace Game.Core.Persistence;

public sealed record StoryStateRecord(
    IReadOnlyDictionary<string, StoryVariableRecord> Variables,
    IReadOnlyList<string> CompletedStoryIds,
    string? LastStoryId,
    IReadOnlyList<StoryTimeKeyRecord>? TimeKeys = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ExchangeRecord>? Exchanges { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ResourceChangeRecord>? ResourceChanges { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<StoryTaskRecord>? Tasks { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<EncounterRecord>? Encounters { get; init; }
}

public sealed record EncounterRecord(
    [property: JsonRequired] string Pool, [property: JsonRequired] string Trigger,
    [property: JsonRequired] string Choice, [property: JsonRequired] long Slot,
    [property: JsonRequired] bool Fallback, [property: JsonRequired] bool Claimed);

public sealed record StoryTaskRecord(string Key, string Stage, int Revision, string Status,
    string Target, StoryTimeKeyRecord? Deadline);

public sealed record ResourceChangeRecord(string Key, string Kind, string Target, int Requested,
    bool AllowPartial, int Before, int Actual);

public sealed record ExchangeRecord(string Key, string Table, int Level, string Actor, int Requested,
    int Count, int Silver, int Cost, int Yield, int Hp, int Mp);

public sealed record StoryTimeKeyRecord(
    string Key,
    ClockRecord StartedAt,
    int LimitDays,
    ClockRecord DeadlineAt,
    string TargetStoryId)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LimitSlots { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Inclusive { get; init; }
}

public sealed record StoryVariableRecord(
    ExpressionValueKind Kind,
    bool Boolean,
    double Number,
    string? Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<StoryVariableRecord>? List = null)
{
    public static StoryVariableRecord FromExpressionValue(ExpressionValue value) =>
        new(
            value.Kind,
            value.Boolean,
            value.Number,
            value.Text,
            value.List?.Select(FromExpressionValue).ToList());

    public ExpressionValue ToExpressionValue() => Kind switch
    {
        ExpressionValueKind.Boolean => ExpressionValue.FromBoolean(Boolean),
        ExpressionValueKind.Number => ExpressionValue.FromNumber(Number),
        ExpressionValueKind.Text => ExpressionValue.FromString(Text ?? string.Empty),
        ExpressionValueKind.List => ExpressionValue.FromList((List ?? []).Select(static item => item.ToExpressionValue()).ToList()),
        _ => throw new InvalidOperationException($"Unsupported story variable kind '{Kind}'."),
    };
}
