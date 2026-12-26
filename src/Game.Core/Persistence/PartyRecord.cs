namespace Game.Core.Persistence;

public sealed record PartyRecord(
    IReadOnlyList<string> MemberIds,
    IReadOnlyList<string> FollowerIds,
    IReadOnlyList<string> ReserveIds)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string>? ReserveGroups { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PartyRelation>? Relations { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CompanionRecord>? Companions { get; init; }
}

public sealed record PartyRelation(string Source, string Kind, string Target);

public sealed record CompanionRecord(string Id, string Plan, string? Master, bool Enabled, string[] Skills);
