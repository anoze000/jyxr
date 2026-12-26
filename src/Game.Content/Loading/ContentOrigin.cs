namespace Game.Content.Loading;

// One successful write, in assembly order. Paths are relative to the definition, not its file.
public sealed record ContentOrigin(
    string Kind, string? Id, string Path, string ModId, string FilePath, string Operation, int? OperationIndex = null)
{
    public string Description => OperationIndex is int index
        ? $"mod '{ModId}', patch '{FilePath}', operation {index} ({Operation})"
        : $"mod '{ModId}', file '{FilePath}'";
}

public sealed record ContentLoadReport(IReadOnlyList<ContentLoadWarning> Warnings)
{
    public IReadOnlyList<ContentOrigin> Origins { get; init; } = [];

    public IEnumerable<ContentOrigin> History(string kind, string? id) =>
        Origins.Where(entry => entry.Kind == kind && entry.Id == id);
}
