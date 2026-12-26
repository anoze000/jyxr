using Game.Core.Definitions;

namespace Game.Content.Loading;

// Only embedded books provide client controls. Mod and translation IDs never enter this lookup.
public sealed class ClientText
{
    private static readonly Lazy<IReadOnlyDictionary<(string, string), LanguageEntry>> LauncherBook =
        new(LanguagePackLoader.ReadLauncher);
    private static readonly Lazy<IReadOnlyDictionary<(string, string), LanguageEntry>> SystemBook =
        new(() => LanguagePackLoader.ReadClientBook("system"));
    private readonly IReadOnlyDictionary<(string, string), LanguageEntry> _labels;
    public string Language { get; }

    private ClientText(IReadOnlyDictionary<(string, string), LanguageEntry> labels, string? tag)
    {
        _labels = labels;
        // No explicit preference preserves the default Chinese client, including on non-Chinese hosts.
        var normalized = LanguageTag.TryNormalize(tag);
        while (normalized is { Length: > 0 } and not ("zh-Hans" or "zh-Hant" or "en"))
            normalized = LanguageTag.Parent(normalized);
        Language = string.IsNullOrEmpty(normalized) ? "zh-Hans" : normalized;
    }

    public static ClientText ForLauncher(string? tag) => new(LauncherBook.Value, tag);
    public static ClientText ForSystem(string? tag) => new(SystemBook.Value, tag);

    public string this[string key, params object[] args] => LanguageLine.Format(_labels[(Language, key)].Value, args);
}
