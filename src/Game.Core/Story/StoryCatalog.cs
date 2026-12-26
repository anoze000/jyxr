namespace Game.Core.Story;

public sealed record StorySegmentEntry(
    string Id,
    string ScriptId,
    StoryScript Script,
    Segment Segment)
{
    public bool UsesStoryFlow { get; init; }
    public StoryLanguage? Language { get; init; }

    public string? DialogueKey(Definitions.ReadingTextCatalog texts, string source) =>
        texts.DialogueKey(ScriptId, source) is { } template ? "text:" + template :
        Language?.Find(source) is { } phrase ? $"loc:{phrase.Target}:{phrase.Key}" : null;
}

// Only authored whole slots in the winning segment are bound. Never reparse runtime strings.
public sealed record StoryPhrase(string Target, string Key, string Original);

public sealed class StoryLanguage(Definitions.ILanguageCatalog catalog,
    IReadOnlyDictionary<string, StoryPhrase> bindings)
{
    public IReadOnlyDictionary<string, StoryPhrase> Bindings => bindings;
    public StoryPhrase? Find(string source) => bindings.GetValueOrDefault(source);

    public static bool IsTextArgument(string name, int index) => (name, index) switch
    {
        ("suggest" or "intertitle" or "journal" or "log", 0) => true,
        ("input_name" or "flow_choose", 1) => true,
        ("flow_exchange", 7 or 8 or 9) => true,
        ("buy_offer", 3 or 4 or 5) => true,
        _ => false
    };

    public string Render(StoryPhrase phrase, string locale) =>
        catalog.Resolve(phrase.Target, phrase.Key, locale, phrase.Original).Value ?? phrase.Original;
}
