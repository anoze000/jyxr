using System.Text.Json;
using Game.Core.Definitions;

namespace Game.Content.Loading;

// A missing entry is resolved by the existing per-key chain. Only a wholly absent
// language changes the target for the entire game, including title and system text.
public sealed class GameLanguages
{
    public string? Default { get; }
    public IReadOnlyList<string> Choices { get; }

    internal GameLanguages(string primary, IReadOnlyList<LanguagePack> packs, IEnumerable<string> inline)
    {
        Default = packs.SingleOrDefault(p => !p.IsTranslation && p.Target == primary)?.DefaultLanguage;
        Choices = Array.AsReadOnly(packs.Where(p => p.Target == primary)
            .SelectMany(p => p.Entries.Values).Where(e => !e.Stale).Select(e => e.Language)
            .Concat(inline).Append(Default ?? "zh-Hans").Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToArray());
    }

    // Null is the legacy contract: host locale for content, simplified client controls.
    public string? Resolve(string? preference)
    {
        if (preference == null) return Default;
        string requested = LanguageTag.Normalize(preference);
        for (string tag = requested; tag.Length > 0; tag = LanguageTag.Parent(tag))
            if (Choices.Contains(tag)) return requested;
        return Default ?? "zh-Hans";
    }

    internal static GameLanguages FromLoaded(ModContentInput primary, IReadOnlyList<LanguagePack> packs) =>
        new(primary.ModId, packs, LanguageAvailability.Inline(primary));
}

// Preview the enabled language layers without assembling a world, mounting packs or running a story.
public sealed class LanguageAvailability
{
    public sealed record Coverage(string Target, string DefaultLanguage, int Total, int Exact, int Parent)
    {
        public int Missing => Total - Exact - Parent;
    }

    private readonly Dictionary<(string Target, string Tag), HashSet<string>> _keys = [];
    private readonly List<(string Target, string Default)> _targets = [];
    public IReadOnlyList<string> Languages { get; }
    public IReadOnlyList<string> InlineLanguages { get; }
    public GameLanguages Primary { get; }
    public int StaleCount { get; }

    public static LanguageAvailability Inspect(IReadOnlyList<ModContentInput> ordered) =>
        new(LanguagePackLoader.ReadEnabled(ordered, [], []), ordered);

    private LanguageAvailability(IReadOnlyList<LanguagePack> packs, IReadOnlyList<ModContentInput> ordered)
    {
        var tags = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pack in packs)
        {
            if (!pack.IsTranslation) _targets.Add((pack.Target, pack.DefaultLanguage));
            foreach (var entry in pack.Entries.Values)
            {
                if (entry.Stale) { StaleCount++; continue; }
                tags.Add(entry.Language);
                var id = (pack.Target, entry.Language);
                if (!_keys.TryGetValue(id, out var names)) _keys.Add(id, names = new(StringComparer.Ordinal));
                names.Add(entry.Key);
            }
        }
        var inline = ordered.Count == 0 ? new HashSet<string>(StringComparer.Ordinal) : Inline(ordered[0]);
        Primary = new(ordered.FirstOrDefault()?.ModId ?? "", packs, inline);
        foreach (var input in ordered.Skip(1).Where(m => m.TranslationDependency == null))
            inline.UnionWith(Inline(input));
        InlineLanguages = inline.Order(StringComparer.Ordinal).ToArray();
        tags.UnionWith(inline);
        Languages = tags.Order(StringComparer.Ordinal).ToArray();
    }

    // Count keys, not rows. Inline templates and fallback strings are not translations of external keys.
    public IEnumerable<Coverage> For(string language)
    {
        var requested = LanguageTag.Normalize(language);
        foreach (var (target, primary) in _targets)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            int exact = 0;
            for (var tag = requested; tag.Length > 0; tag = LanguageTag.Parent(tag))
            {
                if (!_keys.TryGetValue((target, tag), out var keys)) continue;
                names.UnionWith(keys);
                if (tag == requested) exact = names.Count;
            }
            yield return new(target, primary, _keys[(target, primary)].Count, exact, names.Count - exact);
        }
    }

    internal static HashSet<string> Inline(ModContentInput input)
    {
        var inline = new HashSet<string>(StringComparer.Ordinal);
        if (input.EnableTextTemplates) Collect(input, "text-templates.json", inline);
        if (input.EnableInfoPanels) Collect(input, "info-panels.json", inline);
        if (input.EnableBattleFeedback) Collect(input, "battle-feedback.json", inline);
        if (input.ConditionSource?.RichText == true) Collect(input, "reading-texts.json", inline);
        return inline;
    }

    private static void Collect(ModContentInput input, string file, HashSet<string> tags)
    {
        var path = Path.Combine(input.DataDirectoryPath, file);
        if (!File.Exists(path)) return;
        try
        {
            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream);
            if (document.RootElement.ValueKind != JsonValueKind.Array) throw new FormatException("需要数组。");
            foreach (var row in document.RootElement.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object) throw new FormatException("需要模板。");
                foreach (var field in row.EnumerateObject())
                    if (field.Name is "locales" or "detailLocales" && field.Value.ValueKind == JsonValueKind.Object)
                        foreach (var translation in field.Value.EnumerateObject())
                            if (LanguageTag.TryNormalize(translation.Name) is { } tag)
                                tags.Add(tag);
            }
        }
        catch (Exception error) when (error is IOException or FormatException or JsonException)
        {
            throw new ContentLoadException($"{input.ModId}/data/{file}: {error.Message}", error);
        }
    }
}
