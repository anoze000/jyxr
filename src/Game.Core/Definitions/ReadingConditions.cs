using System.Collections.Frozen;

namespace Game.Core.Definitions;

public enum ReadingContext { Title, Game, History }

public sealed record ReadingStateField(string Scope, ExpressionValueKind Kind);

[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record NpcIdentity(string Identity, string Instance, string Character);

[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record NpcMemoryDeclaration(string Key, string Scope = "round", IReadOnlyList<NpcIdentity>? Actors = null);

/// <summary>Only inputs required to validate references. State values belong to a session.</summary>
public sealed record ReadingConditionSource(
    bool Required, IReadOnlyList<string> Dependencies, IReadOnlyDictionary<string, ReadingStateField> States)
{
    public bool TaskReminders { get; init; }
    public bool ReadsMemories { get; init; }
    public bool Encounters { get; init; }
    public bool Variants { get; init; }
    public bool Typography { get; init; }
    public IReadOnlyList<NpcMemoryDeclaration> Memories { get; init; } = [];
    public bool Documents { get; init; }
    public bool StoryPreviews { get; init; }
    public bool StoryOptions { get; init; }
    public bool Inspection { get; init; }
    public bool Buttons { get; init; }
    public bool TextMotion { get; init; }
    public bool RichText { get; init; }
    public bool Languages { get; init; }
    public bool StoryLanguages { get; init; }
    public bool CanRead(string owner, string target) => owner == target || Dependencies.Contains(target, StringComparer.Ordinal);
}

public enum ReadingSource { BuiltIn, State, Input, Story, Constant, ItemCount, InTeam, Completed, Condition, Memory, Relation }

public sealed record ReadingBinding(ReadingSource Source, string Key, ExpressionValueKind Kind, bool Exists = false)
{
    public (string Event, string Actor, ReadingSource? From)? Memory { get; init; }
    public (string Source, string Kind, string Target)? Relation { get; init; }
}

public sealed record ReadingCondition(
    string Key, IReadOnlySet<ReadingContext> Contexts, ParsedExpression Expression,
    IReadOnlyDictionary<string, ReadingBinding> Bindings);

public sealed class ReadingConditionCatalog(IEnumerable<ReadingCondition> conditions)
{
    public static ReadingConditionCatalog Empty { get; } = new([]);
    public IReadOnlyDictionary<string, ReadingCondition> Entries { get; } =
        conditions.ToFrozenDictionary(c => c.Key, StringComparer.Ordinal);

    // No game command or random library participates, even in a game context.
    public static ExpressionFunctionRegistry Functions { get; } =
        new ExpressionFunctionRegistryBuilder().AddLibrary(new CoreExpressionFunctions()).Build();
}
