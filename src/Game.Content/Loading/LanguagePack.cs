using System.Collections.Frozen;
using Game.Core.Definitions;

namespace Game.Content.Loading;

// A single provider's data, before applying load order, locale fallback or UI policy.
public sealed record LanguageEntry(string Language, string Key, string Value,
    string File, int Line, string SourceSha256, bool Stale = false);

public sealed class LanguagePack
{
    public string Provider { get; }
    public string Target { get; }
    public string Version { get; }
    public string DefaultLanguage { get; }
    public string SourceFile { get; internal init; } = "language/manifest.json";
    public bool IsTranslation => Provider != Target;
    public IReadOnlyDictionary<(string Language, string Key), LanguageEntry> Entries { get; }

    internal LanguagePack(string provider, string target, string version, string language,
        Dictionary<(string Language, string Key), LanguageEntry> entries)
    {
        Provider = provider;
        Target = target;
        Version = version;
        DefaultLanguage = language;
        Entries = entries.ToFrozenDictionary();
    }

    public LanguageEntry? Exact(string language, string key) =>
        Entries.GetValueOrDefault((Normalize(language), key)) is { Stale: false } current ? current : null;

    // Package discovery precedes loadout resolution. Only the provider's own
    // translations are eligible here; keep the manifest readable on failure.
    public string Listing(string language, string? key, string original)
    {
        if (key == null || IsTranslation || Exact(DefaultLanguage, key)?.Value != original) return original;
        for (string tag = Normalize(language); tag.Length > 0; tag = LanguageTag.Parent(tag))
            if (Exact(tag, key) is { } row) return row.Value;
        return original;
    }

    public static string Normalize(string language) => LanguageTag.Normalize(language);
}
