using System.Collections.Frozen;

namespace Game.Core.Definitions;

public enum DocumentKind { Paragraph, Quote, Illustration, Note, Action, Reminder }

public sealed record DocumentBlock(string Id, DocumentKind Kind, string? Text, string? Label,
    string? Image, string? Button, string? After, ButtonChoice<bool> Visible, string? Reminder = null);

public sealed record ReadingDocument(string Key, IReadOnlySet<ReadingContext> Contexts, string Title,
    IReadOnlyList<DocumentBlock> Blocks, IReadOnlySet<string> Exits);

public sealed class ReadingDocumentCatalog(IEnumerable<ReadingDocument> documents,
    IReadOnlyDictionary<string, ReadingConditionSource> readers)
{
    public static ReadingDocumentCatalog Empty { get; } = new([], FrozenDictionary<string, ReadingConditionSource>.Empty);
    public IReadOnlyDictionary<string, ReadingDocument> Entries { get; } =
        documents.ToFrozenDictionary(d => d.Key, StringComparer.Ordinal);

    public bool Supports(string key, ReadingContext context) =>
        Entries.TryGetValue(key, out var doc) && doc.Contexts.Contains(context);

    public bool CanOpen(string owner, string key) =>
        readers.TryGetValue(owner, out var source) && source.Documents && source.CanRead(owner, key.Split(':')[0]) &&
        Supports(key, ReadingContext.Game);
}
