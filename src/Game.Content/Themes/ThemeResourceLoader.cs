using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Content.Loading;

namespace Game.Content.Themes;

internal static class ThemeResourceLoader
{
    private sealed record Theme(string Id, string Kind, string Version, Dictionary<string, Slot> Resources);
    private sealed record Slot(string Kind, string Key, bool Required = false, int[]? Borders = null,
        bool? ContainsText = null, string? Action = null, string? Direction = null, bool? Loop = null, bool Expose = false);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 8
    };

    internal static ThemeResourceCatalog Read(IReadOnlyList<ModContentInput> inputs,
        IReadOnlyList<MediaBinding> media, InMemoryContentRepository repository,
        List<ContentOrigin> origins, List<ContentLoadWarning> warnings)
    {
        var sources = new List<ThemeSource>();
        var slots = new List<ThemeResource>();
        var latest = new Dictionary<(string Theme, string Slot), ThemeResource>();
        HashSet<(MediaAssetKind, string, string?, string?)>? declared = null;
        for (int order = 0; order < inputs.Count; order++)
        {
            var input = inputs[order];
            var path = Path.Combine(input.DataDirectoryPath, "ui-themes.json");
            if (!File.Exists(path)) continue;
            var origin = $"{input.ModId}/{path}";
            if (!input.EnableThemeResources)
                throw new ContentLoadException($"{origin} 须本包必选 ui.theme-resources 1.0。");
            declared ??= media.Select(m => (m.Kind, m.Key, m.Action, m.Direction)).ToHashSet();
            var rows = ReadFile(path, origin);
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rows.Length; i++)
            {
                var at = $"{origin}[{i}]";
                var row = rows[i];
                if (row == null || row.Kind != "advanced" || row.Version != "1.0")
                    throw new ContentLoadException($"{at} 应为 advanced 主题，version 应为 1.0。");
                if (!ThemeCatalog.ValidId(row.Id) || !names.Add(row.Id))
                    throw new ContentLoadException($"{at}.id 主题标识无效或同包重复：{row.Id}。");
                if (row.Resources.Count is < 1 or > 1024)
                    throw new ContentLoadException($"{at}.resources 需要 1～1024 个资源槽。");

                sources.Add(new(row.Id, input.ModId, input.ModVersion ?? "",
                    order == 0 ? "game" : input.IsOfficialAddon ? "dlc" : "mod", order,
                    Array.AsReadOnly(input.ThemeDependencies.ToArray()), at));
                foreach (var (name, slot) in row.Resources)
                {
                    var location = $"{at}.resources.{name}";
                    if (!ThemeCatalog.ValidId(name) || slot == null)
                        throw new ContentLoadException($"{location} 槽位标识或内容无效。");
                    var kind = Validate(slot, location);
                    if (!declared.Contains((kind, slot.Key, slot.Action, slot.Direction)))
                        throw new ContentLoadException($"{location} 未登记同用途的媒体索引：{slot.Kind} / {slot.Key} {slot.Action} {slot.Direction}。");

                    var item = new ThemeResource(row.Id, name, input.ModId, slot.Kind, slot.Key, slot.Required,
                        slot.ContainsText == true, Array.AsReadOnly(slot.Borders ?? []), slot.Action, slot.Direction,
                        slot.Loop == true, location, slot.Expose);
                    var key = (row.Id, name);
                    var target = $"{row.Id}:{name}";
                    if (latest.TryGetValue(key, out var previous))
                    {
                        if (previous.Kind != item.Kind || previous.Required && !item.Required)
                            throw new ContentLoadException($"{target} 不可改变资源类型或降低必需性：{previous.Location} → {location}。");
                        warnings.Add(new(target, previous.Owner, input.ModId,
                            $"主题槽 {target} 整项替换：{previous.Location} → {location}。"));
                    }
                    latest[key] = item;
                    slots.Add(item);
                    origins.Add(new("theme", target, "", input.ModId, path, "resource", i));
                }
            }
        }
        var pages = PageLayoutLoader.Read(inputs, latest, repository, origins, warnings);
        return sources.Count == 0 && pages.Count == 0 ? ThemeResourceCatalog.Empty : new(sources, slots, pages);
    }

    private static Theme[] ReadFile(string path, string origin)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > 2 * 1024 * 1024)
                throw new ContentLoadException($"{origin} 不能超过 2 MiB。");
            var rows = JsonSerializer.Deserialize<Theme[]>(stream, Options);
            return rows is { Length: > 0 and <= 128 } ? rows :
                throw new ContentLoadException($"{origin} 应为 1～128 个主题的数组。");
        }
        catch (JsonException ex)
        {
            throw new ContentLoadException($"{origin} {ex.Path}: {ex.Message}", ex);
        }
    }

    private static MediaAssetKind Validate(Slot slot, string at)
    {
        if (string.IsNullOrWhiteSpace(slot.Key) || slot.Key != slot.Key.Trim())
            throw new ContentLoadException($"{at}.key 媒体键不能为空或带有首尾空白。");
        if (slot.Kind == "ninePatch")
        {
            if (slot.Borders is not { Length: 4 } || slot.Borders.Any(n => n is < 0 or > 16384))
                throw new ContentLoadException($"{at}.borders 需要左、上、右、下四个 0～16384 的整数。");
        }
        else if (slot.Borders != null)
            throw new ContentLoadException($"{at}.borders 仅适用于 ninePatch。");
        if (slot.Kind == "animation")
        {
            if (string.IsNullOrWhiteSpace(slot.Action) || string.IsNullOrWhiteSpace(slot.Direction))
                throw new ContentLoadException($"{at} 动画须指定 action 和 direction。");
        }
        else if (slot.Action != null || slot.Direction != null || slot.Loop != null)
            throw new ContentLoadException($"{at} 仅动画允许 action、direction 或 loop。");
        if (slot.ContainsText != null && slot.Kind is not ("image" or "icon" or "ninePatch"))
            throw new ContentLoadException($"{at}.containsText 仅用于单张图片、图标或九宫格。");
        if (slot.Expose && (!slot.Required || slot.ContainsText == true || slot.Kind is not ("image" or "icon" or "sound")))
            throw new ContentLoadException($"{at}.expose 只可公开必需且不含文字的 image、icon 或 sound。");
        return slot.Kind switch
        {
            "image" or "ninePatch" or "tile" or "icon" or "animation" => MediaAssetKind.Texture,
            "sound" => MediaAssetKind.Audio,
            _ => throw new ContentLoadException($"{at}.kind 未知主题资源类型：{slot.Kind}。")
        };
    }
}
