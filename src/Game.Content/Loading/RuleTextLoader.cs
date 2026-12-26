using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;

namespace Game.Content.Loading;

internal static class RuleTextLoader
{
    private sealed record Entry(string Slot, string Id, string Text, Dictionary<string, string>? Locales = null,
        string? Guard = null, string? Counter = null, string? LanguageKey = null);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    internal static RuleTextCatalog Read(IReadOnlyList<ModContentInput> inputs, IContentRepository content,
        List<ContentOrigin> origins, List<ContentLoadWarning> warnings)
    {
        var rows = new Dictionary<string, (string Mod, RuleText Text)>(StringComparer.Ordinal);
        foreach (var input in inputs)
        {
            var file = Path.Combine(input.DataDirectoryPath, "text-templates.json");
            if (!File.Exists(file)) continue;
            var at = $"{input.ModId}/{file}";
            if (!input.EnableTextTemplates) throw new ContentLoadException($"{at} 需要本包必选 text.templates 1.0。");
            try
            {
                var entries = JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(file), Options)
                    ?? throw new FormatException("必须为数组。");
                for (int i = 0; i < entries.Length; i++)
                {
                    at = $"{input.ModId}/{file}[{i}]";
                    var row = entries[i] ?? throw new FormatException("空项。");
                    var text = Compile(content, row, input.ModId);
                    string key = $"{row.Slot}:{row.Id}";
                    if (rows.TryGetValue(key, out var old))
                    {
                        if (old.Mod == input.ModId) throw new FormatException($"同包重复 {key}。");
                        warnings.Add(new(key, old.Mod, input.ModId, $"{at} 整项替换说明 {key}（含译文）。"));
                    }
                    rows[key] = (input.ModId, text);
                    origins.Add(new("text", key, "", input.ModId, file, "template", i));
                }
            }
            catch (Exception ex) when (ex is JsonException or FormatException or IOException)
            {
                throw new ContentLoadException($"{at} {(ex as JsonException)?.Path}: {ex.Message}", ex);
            }
        }
        return rows.Count == 0 ? RuleTextCatalog.Empty : new(rows.Values.Select(v => v.Text));
    }

    private static RuleText Compile(IContentRepository content, Entry row, string owner)
    {
        if (string.IsNullOrWhiteSpace(row.Id)) throw new FormatException("缺少说明目标。");
        var slot = row.Slot switch
        {
            "talent" when content.TryGetTalent(row.Id, out _) => TextSlot.Talent,
            "external" when content.TryGetExternalSkill(row.Id, out _) => TextSlot.External,
            "internal" when content.TryGetInternalSkill(row.Id, out _) => TextSlot.Internal,
            "special" when content.TryGetSpecialSkill(row.Id, out _) => TextSlot.Special,
            "forecast" when content.TryGetExternalSkill(row.Id, out _) => TextSlot.Forecast,
            _ => throw new FormatException($"说明目标不存在：{row.Slot}:{row.Id}。")
        };
        HookAffix? hook = null;
        if (row.Guard != null || row.Counter != null)
        {
            if (slot != TextSlot.Talent || row.Guard != null && row.Counter != null ||
                string.IsNullOrWhiteSpace(row.Guard ?? row.Counter))
                throw new FormatException("仅天赋可指定 guard 或 counter，二者选一。");
            var matches = content.GetTalent(row.Id).Affixes.OfType<HookAffix>().Where(h => row.Guard != null
                ? h.Effects is [LethalGuardEffect effect] && effect.Id == row.Guard
                : h.Continuation?.Counter == row.Counter).ToArray();
            if (matches.Length != 1) throw new FormatException($"天赋 {row.Id} 的规则不存在或不唯一。");
            hook = matches[0];
        }
        RuleTextBinding? binding = null;
        if (row.LanguageKey != null)
        {
            if (content.Languages is not LoadedLanguageCatalog catalog)
                throw new FormatException("languageKey 需要本包必选 text.languages。");
            binding = catalog.Bind(owner, new("text", $"{row.Slot}:{row.Id}"), row.LanguageKey, row.Text, row.Locales);
        }
        return new(slot, row.Id, row.Text, row.Locales, hook, binding: binding);
    }
}
